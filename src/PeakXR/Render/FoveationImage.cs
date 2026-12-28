using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.Universal.Internal;
using NVector2 = System.Numerics.Vector2;

namespace PeakXR.Render;

/// <summary>
/// Foveated rendering on Direct3D12 and Vulkan: one shading rate image per eye, sharp in the middle or where the eyes look
/// and 2x2, then 4x4 blocks further out, on the opaque draws only. Sky, transparents (menus, labels, all world text) and
/// post effects keep the full rate. Unity's own path is not used: on Direct3D12 it changed nothing in the picture and
/// logged an error in every pass (UUM-111783), and on Vulkan it needs VK_EXT_fragment_density_map, which desktop GPUs lack.
/// <para>The render graph sets the image: <c>SetShadingRateImageAttachment</c> on the opaque pass's own builder, which
/// puts it on before that native pass begins and off after it ends. The builder is a local of URP's internal
/// <c>DrawObjectsPass.Render</c> (decompiled URP 17.3 DrawObjectsPass.cs:208), so <see cref="OpaquePass"/> marks the call
/// and <see cref="OpaqueBuilder"/> takes it at <c>EnableFoveatedRasterization</c> (:264). Setting it on the command buffer
/// inside the pass did nothing on Vulkan (vr.531, 2026-12-27).</para>
/// <para>The sharp area moves by a copy of another window of a source built once (<see cref="ShadingRateMap"/>). Neither
/// API allows a copy inside a render pass, so <see cref="EyeMatrixFeature"/>'s unsafe pass does it before the opaques.
/// Tile row 0 is the bottom of the view: URP draws into its intermediate target upside down on both APIs
/// (<c>UniversalCameraData.IsHandleYFlipped</c>). An eye drawn straight into the headset's texture is not flipped and
/// keeps the full rate.</para>
/// </summary>
internal static class FoveationImage
{
    private const string Tag = "[render.fixes]";

    /// <summary>Relative field of view change below which the built image is kept: a runtime's projection may differ in
    /// its last bits every frame, and a rebuild makes two textures. Moves the outer ring under a quarter tile.</summary>
    private const float Same = 1e-3f;

    /// <summary>One eye's image and what it was built for.</summary>
    internal sealed class Eye
    {
        /// <summary><c>Time.frameCount</c> this eye was prepared in.</summary>
        public int Frame = -1;
        public int Width;
        public int Height;
        public float Level;

        /// <summary>Tiles per tangent of the view.</summary>
        public NVector2 PerTangent;
        public int Columns;
        public int Rows;

        /// <summary>First column and row of this frame's window in <see cref="Source"/>.</summary>
        public (int X, int Y) From;
        public Texture2D Source;
        public RenderTexture Image;
        public RTHandle Handle;
        public RenderTargetIdentifier SourceId;
        public RenderTargetIdentifier ImageId;

        /// <summary>Copies this frame's window. Outside any render pass: neither API allows a copy inside one.</summary>
        internal void Upload(CommandBuffer cmd) =>
            cmd.CopyTexture(SourceId, 0, 0, From.X, From.Y, Columns, Rows, ImageId, 0, 0, 0, 0);
    }

    /// <summary>By multipass id: left, right.</summary>
    private static readonly Eye[] Eyes = [new(), new()];

    /// <summary>The GPU has a per-tile shading rate on this graphics API and the patch is in.</summary>
    internal static bool Available { get; private set; }

    /// <summary>The foveation level drawn with, 0 for the full rate. Written by <see cref="FoveationDriver"/>.</summary>
    internal static float Level { get; set; }

    /// <summary>Opaque draws that got the image, for self-test vr.530.</summary>
    internal static int Draws { get; private set; }

    /// <summary>The last gaze, held through a blink.</summary>
#pragma warning disable S3459 // set in place through GazeHold.Set, which Sonar does not count as an assignment
    private static GazeHold gaze;
#pragma warning restore S3459

    private static AccessTools.FieldRef<DrawObjectsPass, bool> isOpaque;

    /// <summary>The eye whose opaque pass is being recorded, until its builder takes the image.</summary>
    private static Eye recording;

    private static RenderGraph graph;

    internal static void Install(Action<Type> patch)
    {
        if (
            !FoveationPolicy.ApiCanFoveate(SystemInfo.graphicsDeviceType.ToString())
            || !ShadingRateInfo.supportsPerImageTile
        )
            return;
        try
        {
            isOpaque = GameMember.Field<DrawObjectsPass, bool>("m_IsOpaque");
            patch(typeof(OpaquePass));
            patch(typeof(OpaqueBuilder));
            Available = true;
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning(
                $"{Tag} foveated rendering unavailable: {e.GetType().Name}: {e.Message}"
            );
        }
    }

    /// <summary>Foveation off for good, with one warning. An exception while URP records drops the whole eye's graph, and
    /// the eye would stay black for as long as it repeats.</summary>
    private static void Stop(Exception e)
    {
        Available = false;
        Level = 0f;
        recording = null;
        Plugin.Log.LogWarning($"{Tag} foveated rendering stopped: {e.GetType().Name}: {e.Message}");
    }

    /// <summary>Chooses this frame's window for the eye being recorded, building its image first when its size, view or
    /// the level changed. Null when the eye draws at the full rate; else the caller runs <see cref="Eye.Upload"/>.</summary>
    internal static Eye Prepare(UniversalCameraData camera, bool backBuffer)
    {
        try
        {
            return Choose(camera, backBuffer);
        }
        catch (Exception e)
        {
            Stop(e);
            return null;
        }
    }

    private static Eye Choose(UniversalCameraData camera, bool backBuffer)
    {
        var xr = camera.xr;
        var eye = Eyes[xr.multipassId & 1];
        eye.Frame = -1;
        if (Level <= 0f || backBuffer || xr.singlePassEnabled || xr.viewCount != 1)
            return null;
        var target = camera.cameraTargetDescriptor;
        var p = xr.GetProjMatrix(0);
        if (p.m00 == 0f || p.m11 == 0f)
            return null;
        var (left, right, bottom, top) = StereoCull.Tangents(p.m00, p.m02, p.m11, p.m12);
        var tile = ShadingRateInfo.imageTileSize;
        var perTangent = new NVector2(
            target.width / (right - left) / tile.x,
            target.height / (top - bottom) / tile.y
        );
        // Also false for a NaN projection, which would build an image coarse everywhere and keep it.
        if (perTangent.X is not (> 0f and < 1e6f) || perTangent.Y is not (> 0f and < 1e6f))
            return null;
        if (
            eye.Width != target.width
            || eye.Height != target.height
            || eye.Level != Level
            || (eye.PerTangent - perTangent).Length() > Same * perTangent.Length()
            || eye.Source == null
            || eye.Image == null
            || !eye.Image.IsCreated()
        )
            Build(eye, xr.multipassId & 1, target.width, target.height, perTangent);
        // This frame's field of view, not the built one: the centre stays exact.
        eye.From = ShadingRateMap.Window(
            eye.Columns,
            eye.Rows,
            perTangent,
            left,
            bottom,
            LookedAt(camera.camera, xr.GetViewMatrix(0))
        );
        eye.Frame = Time.frameCount;
        return eye;
    }

    /// <summary>Tangent of the gaze in the eye's view, or 0 (its lens axis) for the fixed kind and a lost gaze.</summary>
    private static NVector2 LookedAt(Camera head, Matrix4x4 view)
    {
        if (!RenderFixesFeature.FoveationEyeTracked.Value)
            return NVector2.Zero;
        double now = Time.unscaledTimeAsDouble;
        if (
            VRInput.GazeTracked
            && EyeGaze.TryHeadLocal(VRInput.HeadRotation.N(), VRInput.GazeRotation.N(), out var g)
        )
            gaze.Set(g, now);
        if (!gaze.TryGet(now, out var held))
            return NVector2.Zero;
        var local = new Vector3(held.X, held.Y, Mathf.Sqrt(1f - held.LengthSquared()));
        // The head camera's rotation at render time, so a late head pose is in; the view matrix looks along -Z.
        var d = view.MultiplyVector(head.transform.rotation * local);
        return d.z < -0.1f ? new NVector2(d.x / -d.z, d.y / -d.z) : NVector2.Zero;
    }

    private static void Build(Eye eye, int index, int width, int height, NVector2 perTangent)
    {
        Drop(eye);
        var tiles = ShadingRateImage.GetAllocTileSize(width, height);
        eye.Width = width;
        eye.Height = height;
        eye.Level = Level;
        eye.PerTangent = perTangent;
        eye.Columns = tiles.x;
        eye.Rows = tiles.y;

        bool fours =
            Array.IndexOf(
                ShadingRateInfo.availableFragmentSizes,
                ShadingRateFragmentSize.FragmentSize4x4
            ) >= 0;
        byte middle = ShadingRateInfo.QueryNativeValue(ShadingRateFragmentSize.FragmentSize2x2);
        var data = new byte[4 * tiles.x * tiles.y];
        ShadingRateMap.Fill(
            data,
            tiles.x,
            tiles.y,
            perTangent,
            Level,
            (
                ShadingRateInfo.QueryNativeValue(ShadingRateFragmentSize.FragmentSize1x1),
                middle,
                fours
                    ? ShadingRateInfo.QueryNativeValue(ShadingRateFragmentSize.FragmentSize4x4)
                    : middle
            )
        );
        // R8_UNorm: a Texture2D in the image's own R8_UInt cannot be created, and a copy keeps the bytes.
        eye.Source = new Texture2D(
            2 * tiles.x,
            2 * tiles.y,
            GraphicsFormat.R8_UNorm,
            TextureCreationFlags.None
        )
        {
            name = "PeakXR shading rate source",
            hideFlags = HideFlags.HideAndDontSave,
        };
        eye.Source.SetPixelData(data, 0);
        eye.Source.Apply(false);
        eye.Image = new RenderTexture(ShadingRateImage.GetRenderTextureDescriptor(tiles.x, tiles.y))
        {
            name = "PeakXR shading rate image",
            hideFlags = HideFlags.HideAndDontSave,
        };
        if (!eye.Image.Create())
            throw new InvalidOperationException("the shading rate image was not created");
        eye.Handle = RTHandles.Alloc(eye.Image);
        eye.SourceId = new RenderTargetIdentifier(eye.Source);
        eye.ImageId = new RenderTargetIdentifier(eye.Image);
        Plugin.Log.LogInfo(
            FormattableString.Invariant(
                $"{Tag} foveation image for the {(index == 0 ? "left" : "right")} eye: {width}x{height} px, {tiles.x}x{tiles.y} tiles of {ShadingRateInfo.imageTileSize.x}x{ShadingRateInfo.imageTileSize.y} px, level {Level:0.00}, 4x4 blocks {(fours ? "available" : "not available, 2x2 instead")}"
            )
        );
    }

    private static void Drop(Eye eye)
    {
        eye.Handle?.Release();
        eye.Handle = null;
        if (eye.Image != null)
        {
            eye.Image.Release();
            UnityEngine.Object.Destroy(eye.Image);
        }
        if (eye.Source != null)
            UnityEngine.Object.Destroy(eye.Source);
        eye.Image = null;
        eye.Source = null;
    }

    /// <summary>Marks the recording of one eye's opaque pass. The transparents share the method and keep the full rate, as
    /// does every camera whose eye was not prepared in this frame.</summary>
    [HarmonyPatch]
    internal static class OpaquePass
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return GameMember.Method(typeof(DrawObjectsPass), "Render");
            // BHA0001: the analyzer cannot resolve this URP-internal class by name (it ships in URP 17.3).
#pragma warning disable BHA0001
            var layers = AccessTools.TypeByName(
                "UnityEngine.Rendering.Universal.Internal.DrawObjectsWithRenderingLayersPass"
            );
#pragma warning restore BHA0001
            // Its own Render: a plain lookup is ambiguous with the inherited one.
            if (layers != null)
                yield return AccessTools.DeclaredMethod(layers, "Render")
                    ?? throw new MissingMethodException(layers.FullName, "Render");
        }

        private static void Prefix(
            DrawObjectsPass __instance,
            RenderGraph renderGraph,
            ContextContainer frameData
        )
        {
            recording = null;
            try
            {
                if (Level <= 0f || !isOpaque(__instance))
                    return;
                var xr = frameData.Get<UniversalCameraData>().xr;
                if (!xr.enabled)
                    return;
                var eye = Eyes[xr.multipassId & 1];
                if (eye.Frame != Time.frameCount)
                    return;
                graph = renderGraph;
                recording = eye;
            }
            catch (Exception e)
            {
                Stop(e);
            }
        }

        private static void Finalizer() => recording = null;
    }

    /// <summary>Puts the image on the marked pass's builder.</summary>
    [HarmonyPatch]
    internal static class OpaqueBuilder
    {
        // BHA0001: as above, Core RP's internal builder.
#pragma warning disable BHA0001
        private static MethodBase TargetMethod() =>
            GameMember.Method(
                AccessTools.TypeByName(
                    "UnityEngine.Rendering.RenderGraphModule.RenderGraphBuilders"
                ) ?? throw new TypeLoadException("RenderGraphBuilders"),
                "EnableFoveatedRasterization"
            );
#pragma warning restore BHA0001

        private static void Prefix(object __instance)
        {
            if (recording == null)
                return;
            var eye = recording;
            recording = null;
            try
            {
                var builder = (IRasterRenderGraphBuilder)__instance;
                builder.SetShadingRateImageAttachment(graph.ImportTexture(eye.Handle));
                builder.SetShadingRateCombiner(
                    ShadingRateCombinerStage.Primitive,
                    ShadingRateCombiner.Keep
                );
                builder.SetShadingRateCombiner(
                    ShadingRateCombinerStage.Fragment,
                    ShadingRateCombiner.Override
                );
                Draws++;
            }
            catch (Exception e)
            {
                Stop(e);
            }
        }
    }
}
