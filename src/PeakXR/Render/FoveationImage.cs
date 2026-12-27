using System;
using System.Reflection;
using HarmonyLib;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.Universal.Internal;
using NVector2 = System.Numerics.Vector2;

namespace PeakXR.Render;

/// <summary>
/// Foveated rendering on Direct3D12 and Vulkan: one shading rate image per eye, sharp in the middle or where the eyes look
/// and 2x2, then 4x4 blocks further out, on the opaque draws only. Sky, transparents (menus, labels, all world text) and
/// post effects keep the full rate. Unity's own path is not used: on Direct3D12 it changed nothing in the picture and
/// logged an error in every pass (UUM-111783), and on Vulkan it needs VK_EXT_fragment_density_map, which desktop GPUs lack.
/// <para>The image is set round <c>DrawObjectsPass.ExecutePass</c> (internal; decompiled URP 17.3 DrawObjectsPass.cs:114,
/// its <c>PassData</c> :9), on the command buffer behind URP's wrapper (Core RP
/// <c>BaseCommandBuffer.m_WrappedCommandBuffer</c>). Unity says this is not supported (Core RP NativePassCompiler.cs,
/// around :2102): "VRS ShadingRate(Image) cannot be set inside a render pass (cmdBuf)". It is done anyway because it was
/// measured to work on Direct3D12 and Vulkan (RTX 4070), and self-test vr.531 guards the set and the reset.
/// <c>SetShadingRateImageAttachment</c> on the pass's builder is the supported route if an API or a driver refuses.</para>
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

    private static AccessTools.FieldRef<BaseCommandBuffer, CommandBuffer> wrapped;
    private static AccessTools.FieldRef<object, UniversalCameraData> cameraOf;
    private static AccessTools.FieldRef<object, bool> isOpaque;

    internal static void Install(Action<Type> patch)
    {
        if (
            !FoveationPolicy.ApiCanFoveate(SystemInfo.graphicsDeviceType.ToString())
            || !ShadingRateInfo.supportsPerImageTile
        )
            return;
        try
        {
            wrapped = GameMember.Field<BaseCommandBuffer, CommandBuffer>("m_WrappedCommandBuffer");
            // BHA0001: the analyzer cannot resolve this URP-internal class by name (it ships in URP 17.3).
#pragma warning disable BHA0001
            var data =
                AccessTools.Inner(typeof(DrawObjectsPass), "PassData")
                ?? throw new MissingMemberException(nameof(DrawObjectsPass), "PassData");
            cameraOf = AccessTools.FieldRefAccess<object, UniversalCameraData>(
                AccessTools.Field(data, "cameraData")
                    ?? throw new MissingFieldException("DrawObjectsPass.PassData", "cameraData")
            );
            isOpaque = AccessTools.FieldRefAccess<object, bool>(
                AccessTools.Field(data, "isOpaque")
                    ?? throw new MissingFieldException("DrawObjectsPass.PassData", "isOpaque")
            );
#pragma warning restore BHA0001
            patch(typeof(OpaqueRates));
            Available = true;
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning(
                $"{Tag} foveated rendering unavailable: {e.GetType().Name}: {e.Message}"
            );
        }
    }

    /// <summary>Chooses this frame's window for the eye being recorded, building its image first when its size, view or
    /// the level changed. Null when the eye draws at the full rate; else the caller runs <see cref="Eye.Upload"/>.</summary>
    internal static Eye Prepare(UniversalCameraData camera, bool backBuffer)
    {
        var xr = camera.xr;
        var eye = Eyes[xr.multipassId & 1];
        eye.Frame = -1;
        if (Level <= 0f || backBuffer || xr.singlePassEnabled || xr.viewCount != 1)
            return null;
        var target = camera.cameraTargetDescriptor;
        var p = xr.GetProjMatrix(0);
        var (left, right, bottom, top) = StereoCull.Tangents(p.m00, p.m02, p.m11, p.m12);
        var tile = ShadingRateInfo.imageTileSize;
        var perTangent = new NVector2(
            target.width / (right - left) / tile.x,
            target.height / (top - bottom) / tile.y
        );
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
        eye.Image.Create();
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

    /// <summary>The image on for one eye's opaque draw and off right after it. <c>ExecutePass</c> is shared with the
    /// transparents and with every other camera, which keep the full rate.</summary>
    [HarmonyPatch]
    internal static class OpaqueRates
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(DrawObjectsPass), "ExecutePass");

        private static void Prefix(RasterCommandBuffer cmd, object data, out bool __state)
        {
            __state = false;
            if (Level <= 0f || !isOpaque(data))
                return;
            var xr = cameraOf(data).xr;
            if (!xr.enabled)
                return;
            var eye = Eyes[xr.multipassId & 1];
            if (eye.Frame != Time.frameCount)
                return;
            var raw = wrapped(cmd);
            raw.SetShadingRateImage(eye.ImageId);
            raw.SetShadingRateCombiner(
                ShadingRateCombinerStage.Primitive,
                ShadingRateCombiner.Keep
            );
            raw.SetShadingRateCombiner(
                ShadingRateCombinerStage.Fragment,
                ShadingRateCombiner.Override
            );
            Draws++;
            __state = true;
        }

        private static void Postfix(RasterCommandBuffer cmd, bool __state)
        {
            if (__state)
                wrapped(cmd).ResetShadingRate();
        }
    }
}
