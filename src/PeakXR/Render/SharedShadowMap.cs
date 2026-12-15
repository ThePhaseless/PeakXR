using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.Universal.Internal;

namespace PeakXR.Render;

/// <summary>
/// Render.SharedShadowMap (#6, on by default): the sun's shadow map drawn once a frame for both MultiPass
/// eyes. URP renders each XR pass as its own camera (UniversalRenderPipeline.RenderCameraStack loops
/// <c>xRLayout.GetActivePasses()</c> and calls RenderSingleCamera per pass), every pass culls
/// (RenderSingleCamera, <c>context.Cull</c>) and records MainLightShadowCasterPass.Render (UniversalRenderer
/// OnBeforeRendering), which draws every caster into a render-graph texture of its own
/// (<c>CreateRenderGraphTexture(..., "_MainLightShadowmapTexture", clear: true)</c>, URP source
/// MainLightShadowCasterPass.cs:482 as the shipped dll records it). Read from the shipped
/// Unity.RenderPipelines.Universal.Runtime.dll (URP 17.3) decompiled with ilspycmd.
/// With <see cref="EyeCulling"/> both eyes fit the same cascades, so the second draw repeats the first.
/// <para>Here the first eye's pass draws into a kept RTHandle imported into its graph instead of the transient texture,
/// and a later eye whose cascades, map size and camera match (Core <see cref="ShadowMapShare"/>, bit for bit) imports the same handle
/// without a clear and skips only the caster draws (ShadowUtils.RenderShadowSlice). Setup, the shadow keywords and the
/// receiver constants still run in every eye, so a camera rendering between the eyes cannot leave stale globals behind.
/// Anything that does not match, a non-XR camera or the setting off draws exactly as vanilla.</para>
/// </summary>
internal static class SharedShadowMap
{
    private const string Tag = "[render.fixes]";

    /// <summary>The texture name MainLightShadowCasterPass.Render passes (MainLightShadowCasterPass.cs:482).</summary>
    private const string MapName = "_MainLightShadowmapTexture";

    internal static readonly ShadowMapShare Share = new();

    internal static ConfigEntry<bool> Setting;

    private static readonly float[] values = new float[ShadowMapShare.MaxValues];
    private static AccessTools.FieldRef<MainLightShadowCasterPass, ShadowSliceData[]> slices;
    private static AccessTools.FieldRef<MainLightShadowCasterPass, int> cascades;
    private static AccessTools.FieldRef<MainLightShadowCasterPass, int> width;
    private static AccessTools.FieldRef<MainLightShadowCasterPass, int> height;
    private static AccessTools.FieldRef<MainLightShadowCasterPass, bool> empty;
    private static RTHandle map;
    private static bool available;

    /// <summary>All four patches installed.</summary>
    internal static bool Available => available;

    /// <summary>The mode of the shadow pass being recorded, from Render's prefix to its postfix.</summary>
    private static ShadowMapShare.Mode recording;

    /// <summary>The mode of the last recorded pass, for its render function, which runs when the graph executes.</summary>
    private static ShadowMapShare.Mode armed;

    /// <summary>True only inside a reusing pass's RenderMainLightCascadeShadowmap.</summary>
    private static bool skipSlices;

    /// <summary>Resolves the private fields; throws when URP renamed one, and the caller leaves the feature off.</summary>
    internal static void Resolve()
    {
        slices = GameMember.Field<MainLightShadowCasterPass, ShadowSliceData[]>("m_CascadeSlices");
        cascades = GameMember.Field<MainLightShadowCasterPass, int>("m_ShadowCasterCascadesCount");
        width = GameMember.Field<MainLightShadowCasterPass, int>("m_RenderTargetWidth");
        height = GameMember.Field<MainLightShadowCasterPass, int>("m_RenderTargetHeight");
        empty = GameMember.Field<MainLightShadowCasterPass, bool>("m_CreateEmptyShadowmap");
        Setting.SettingChanged += (_, _) =>
        {
            if (!Setting.Value)
                Release();
        };
        VRSession.Stopped += Release;
    }

    /// <summary>Frees the kept map: with the setting off or in flat play nothing reads it, and vanilla holds no such VRAM.</summary>
    private static void Release()
    {
        if (map == null)
            return;
        map.Release();
        map = null;
    }

    /// <summary>The window readback for vr.507: second-eye passes that reused the map since the counts given.</summary>
    internal static string Readback(int reused0, int drawn0)
    {
        if (!available || !Setting.Value)
            return available ? "per eye" : "per eye (unavailable)";
        int reused = Share.Reused - reused0;
        int drawn = Share.Drawn - drawn0;
        return drawn > 0
            ? $"shared {reused}/{reused + drawn} (last drawn: {Share.LastMiss})"
            : $"shared {reused}/{reused + drawn}";
    }

    /// <summary>Count, width, height, then per cascade (at most 4, 55 values each): offset (2), resolution, culling
    /// sphere (4), and the world-to-shadow, projection and view matrices (16 each).</summary>
    private static int Fill(MainLightShadowCasterPass pass)
    {
        var s = slices(pass);
        int count = Mathf.Min(cascades(pass), s.Length);
        values[0] = count;
        values[1] = width(pass);
        values[2] = height(pass);
        int n = 3;
        for (int c = 0; c < count; c++)
        {
            ref var slice = ref s[c];
            values[n++] = slice.offsetX;
            values[n++] = slice.offsetY;
            values[n++] = slice.resolution;
            var sphere = slice.splitData.cullingSphere;
            values[n++] = sphere.x;
            values[n++] = sphere.y;
            values[n++] = sphere.z;
            values[n++] = sphere.w;
            n = Put(slice.shadowTransform, n);
            n = Put(slice.projectionMatrix, n);
            n = Put(slice.viewMatrix, n);
        }
        return n;
    }

    private static int Put(Matrix4x4 m, int n)
    {
        for (int i = 0; i < 16; i++)
            values[n + i] = m[i];
        return n + 16;
    }

    /// <summary>
    /// MainLightShadowCasterPass.Render(RenderGraph, ContextContainer) (internal; UniversalRenderer.OnBeforeRendering
    /// calls it after Setup returns true) decides the pass's mode from the eye's cascades.
    /// </summary>
    [HarmonyPatch]
    internal static class Record
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(MainLightShadowCasterPass),
                "Render",
                [typeof(RenderGraph), typeof(ContextContainer)]
            );

        private static void Prefix(MainLightShadowCasterPass __instance, ContextContainer frameData)
        {
            recording = ShadowMapShare.Mode.Draw;
            armed = ShadowMapShare.Mode.Draw;
            if (!available || !Setting.Value || !VRSession.Active || empty(__instance))
                return;
            var cam = frameData.Get<UniversalCameraData>();
            if (
                cam == null
                || cam.camera == null
                || !cam.xr.enabled
                || cam.xr.singlePassEnabled
                || cam.renderType != CameraRenderType.Base
            )
                return;
            int n = Fill(__instance);
            recording = Share.Decide(
                cam.xr.multipassId,
                Time.frameCount,
                cam.camera.GetInstanceID(),
                new System.ReadOnlySpan<float>(values, 0, n)
            );
        }

        private static void Postfix()
        {
            armed = recording;
            recording = ShadowMapShare.Mode.Draw;
        }
    }

    /// <summary>
    /// UniversalRenderer.CreateRenderGraphTexture (the public RenderTextureDescriptor overload),
    /// which MainLightShadowCasterPass.Render calls for its map: while a writing or reusing pass records, the map is the
    /// kept handle, imported with the same clear the transient texture would get (the first eye) or none (a reusing eye).
    /// </summary>
    [HarmonyPatch]
    internal static class Redirect
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(UniversalRenderer),
                nameof(UniversalRenderer.CreateRenderGraphTexture),
                [
                    typeof(RenderGraph),
                    typeof(RenderTextureDescriptor),
                    typeof(string),
                    typeof(bool),
                    typeof(FilterMode),
                    typeof(TextureWrapMode),
                ]
            );

#pragma warning disable Harmony003 // desc is only read; the analyzer takes reading a struct parameter's fields for writes
        private static bool Prefix(
            RenderGraph renderGraph,
            RenderTextureDescriptor desc,
            string name,
            bool clear,
            ref TextureHandle __result
        )
        {
            if (recording == ShadowMapShare.Mode.Draw || name != MapName)
                return true;
            if (recording == ShadowMapShare.Mode.Write)
                ShadowUtils.ShadowRTReAllocateIfNeeded(
                    ref map,
                    desc.width,
                    desc.height,
                    desc.depthBufferBits,
                    name: MapName
                );
            else if (
                map == null
                || map.rt == null
                || map.rt.width != desc.width
                || map.rt.height != desc.height
            )
            {
                // Nothing kept to read: this eye draws its own map after all.
                recording = ShadowMapShare.Mode.Draw;
                Share.FellBack();
                return true;
            }
            __result = renderGraph.ImportTexture(
                map,
                new ImportResourceParams
                {
                    clearOnFirstUse = clear && recording == ShadowMapShare.Mode.Write,
                    discardOnLastUse = false,
                    textureUVOrigin = TextureUVOrigin.BottomLeft, // what the plain ImportTexture(RTHandle) sets
                }
            );
            return false;
        }
#pragma warning restore Harmony003
    }

    /// <summary>
    /// MainLightShadowCasterPass.RenderMainLightCascadeShadowmap (private), the pass's
    /// render function body, runs when the eye's graph executes, after its recording and before any other camera
    /// records: a writing pass marks the map drawn, a reusing one skips its slices.
    /// </summary>
    [HarmonyPatch]
    internal static class Execute
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(MainLightShadowCasterPass), "RenderMainLightCascadeShadowmap");

        private static void Prefix()
        {
            if (armed == ShadowMapShare.Mode.Write)
                Share.Written(Time.frameCount);
            skipSlices = armed == ShadowMapShare.Mode.Reuse;
            armed = ShadowMapShare.Mode.Draw;
        }

        private static void Finalizer() => skipSlices = false;
    }

    /// <summary>
    /// ShadowUtils.RenderShadowSlice (the internal RasterCommandBuffer overload): one cascade's caster
    /// draws. Skipped only inside a reusing pass; the additional lights' pass calls it too and always draws.
    /// </summary>
    [HarmonyPatch]
    internal static class SkipSlices
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(ShadowUtils),
                "RenderShadowSlice",
                [
                    typeof(RasterCommandBuffer),
                    typeof(ShadowSliceData).MakeByRefType(),
                    typeof(RendererList).MakeByRefType(),
                    typeof(Matrix4x4),
                    typeof(Matrix4x4),
                ]
            );

        private static bool Prefix() => !skipSlices;
    }

    internal static void Install(System.Action<System.Type> patch)
    {
        try
        {
            Resolve();
            patch(typeof(Record));
            patch(typeof(Redirect));
            patch(typeof(Execute));
            patch(typeof(SkipSlices));
            available = true;
        }
        catch (System.Exception e)
        {
            Plugin.Log.LogWarning(
                $"{Tag} shared shadow map unavailable: {e.GetType().Name}: {e.Message}; each eye draws its own"
            );
        }
    }
}
