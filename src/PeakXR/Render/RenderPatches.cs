using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PeakXR.Render;

/// <summary>Harmony patches of <see cref="RenderFixesFeature"/>; each one only acts while XR renders.</summary>
internal static class RenderPatches
{
    /// <summary>EnumSetting&lt;OffOnMode&gt;.Value setter (Zorro.Settings EnumSetting.cs:12, protected).</summary>
    internal static MethodInfo OffOnValueSetter;

    public static void Resolve()
    {
        OffOnValueSetter =
            AccessTools.PropertySetter(
                typeof(Zorro.Settings.EnumSetting<Zorro.Settings.OffOnMode>),
                "Value"
            ) ?? throw new MissingMethodException("EnumSetting<OffOnMode>", "set_Value");
    }

    /// <summary>
    /// Scoutmaster.DoVisuals (A/Scoutmaster.cs:234, sets _GrainMult at :167 and :244) drives the chase's Scary full-screen
    /// grain. It samples at the same UV in both eyes, whose texture centres are 0.24 tan apart, so the grain sits past
    /// infinity and jumps 24 times a second. 0 is the game's own photosensitive state. Its Bayer dither is pixel scale and stays.
    /// </summary>
    [HarmonyPatch]
    internal static class ScoutmasterGrain
    {
        private static readonly int GrainMultId = Shader.PropertyToID("_GrainMult");

        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(Scoutmaster), "DoVisuals");

        private static void Postfix(Scoutmaster __instance)
        {
            if (VRSession.Active && __instance.mat != null)
                __instance.mat.SetFloat(GrainMultId, 0f);
        }
    }

    /// <summary>
    /// RenderScaleSetting.ApplyValue (RenderScaleSetting.cs:18) writes the shared URP asset's renderScale and
    /// switches upscaling to STP below Native. In VR the render.fixes values own the asset instead.
    /// </summary>
    [HarmonyPatch]
    internal static class RenderScaleApply
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(RenderScaleSetting), nameof(RenderScaleSetting.ApplyValue));

        private static bool Prefix() => !VRSession.Active;
    }

    /// <summary>FPSCapSetting.ApplyValue (FPSCapSetting.cs:7) sets Application.targetFrameRate: a cap below
    /// the headset's refresh rate would judder. The runtime paces frames in VR.</summary>
    [HarmonyPatch]
    internal static class FpsCapApply
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(FPSCapSetting), nameof(FPSCapSetting.ApplyValue));

        private static bool Prefix() => !VRSession.Active;
    }

    /// <summary>VSyncSetting.ApplyValue (VSyncSetting.cs:14) sets QualitySettings.vSyncCount: the desktop
    /// monitor's vsync must not throttle the headset.</summary>
    [HarmonyPatch]
    internal static class VSyncApply
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(VSyncSetting), nameof(VSyncSetting.ApplyValue));

        private static bool Prefix() => !VRSession.Active;
    }

    /// <summary>ShadowDistanceSettings.ApplyValue (ShadowDistanceSettings.cs:17) writes the shared URP asset's
    /// shadow distance and cascades; in VR render.fixes caps the distance instead. RenderDriver re-applies the
    /// game value when VR stops.</summary>
    [HarmonyPatch]
    internal static class ShadowDistanceApply
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(ShadowDistanceSettings),
                nameof(ShadowDistanceSettings.ApplyValue)
            );

        private static bool Prefix() => !VRSession.Active;
    }

    /// <summary>Volume.OnEnable (Unity.RenderPipelines.Core.Runtime, private): volumes spawned or switched on after
    /// the scene loaded, such as the warp compass VFX (WarpCompassVFX.cs:7-9, toggled at :44-45), get the same
    /// comfort pass as the scene's volumes.</summary>
    [HarmonyPatch]
    internal static class VolumeEnable
    {
        private static MethodBase TargetMethod() => GameMember.Method(typeof(Volume), "OnEnable");

        private static void Postfix(Volume __instance)
        {
            if (VRSession.Active)
                RenderDriver.OnVolumeEnabled(__instance);
        }
    }

    /// <summary>
    /// AOE.Start (AOE.cs:72), StatusEmitter.Start (StatusEmitter.cs:68) and Peak.TrickLuggage.OnEnable
    /// (Peak/TrickLuggage.cs:17) mean a hazard's smoke has just appeared, and a burst beside the player must fade from its first frame: otherwise <see cref="SmokeNearFade"/> finds
    /// new systems only at scene load, every 30 s, and every 2 s while sheets are in range.
    /// </summary>
    [HarmonyPatch]
    internal static class HazardSmokeStarts
    {
        private static MethodBase[] TargetMethods() =>
            new MethodBase[]
            {
                GameMember.Method(typeof(AOE), "Start"),
                GameMember.Method(typeof(StatusEmitter), "Start"),
                GameMember.Method(typeof(Peak.TrickLuggage), "OnEnable"),
            };

        private static void Postfix()
        {
            try
            {
                SmokeNearFade.RequestScan();
            }
            catch (Exception e)
            {
                PatchGuard.Fail<RenderFixesFeature>(e);
            }
        }
    }

    /// <summary>Peak.LimitFrameRate.Start (Peak/LimitFrameRate.cs:9) caps the game at 144 on scene start.</summary>
    [HarmonyPatch]
    internal static class LimitFrameRateStart
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(Peak.LimitFrameRate), "Start");

        private static bool Prefix() => !VRSession.Active;
    }

    /// <summary>
    /// DisableIfPhotosensitive.Start (DisableIfPhotosensitive.cs:10) switches an effect off at spawn when photosensitive
    /// mode is on. The flare's flame is one (VFX_FlareSmoke's spark child, spawned by Flare.EnableFlareVisuals,
    /// Flare.cs:60, with no stand-in), so the forced comfort setting left a lit flare with only smoke and sound. When
    /// photosensitive mode is on only because render.fixes forced it (for shake and flashes), the effect stays.
    /// </summary>
    [HarmonyPatch]
    internal static class DisableIfPhotosensitiveStart
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(DisableIfPhotosensitive), "Start");

        private static bool Prefix() => !(VRSession.Active && RenderDriver.PhotosensitiveForced);
    }

    /// <summary>
    /// PostProcessUtils.ConfigureDithering (URP PostProcessUtils.cs:28) steps its blue-noise texture index on every call
    /// (:35), and MultiPass records the post passes once per eye (PostProcessPassRenderGraph.cs:1828 final pass, :2234
    /// uber pass, both keeping the index in the pass object), so each eye dithered with a different noise texture. In VR
    /// the index follows the frame instead, so both eyes pick the same texture; the offsets already follow the frame
    /// (Random.InitState(Time.frameCount), :40). This prefix is the fix and is always installed; <see cref="DitherRecord"/>
    /// records each frame's picks for self-test vr.278.
    /// </summary>
    [HarmonyPatch]
    internal static class DitherSameInBothEyes
    {
        /// <summary>The frame last seen, its first texture index, calls in it and calls that picked another index.</summary>
        internal static int Frame = -1;
        internal static int First;
        internal static int Calls;
        internal static int Mismatches;

        /// <summary>Frames with two or more picks (both eyes), and those whose picks all matched.</summary>
        internal static int StereoFrames;
        internal static int MatchedFrames;

        internal static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(PostProcessUtils),
                nameof(PostProcessUtils.ConfigureDithering),
                [typeof(PostProcessData), typeof(int), typeof(int), typeof(int), typeof(Material)]
            );

        private static void Prefix(PostProcessData data, ref int index)
        {
            if (!VRSession.Active || data == null || data.textures == null)
                return;
            var noise = data.textures.blueNoise16LTex;
            // ConfigureDithering adds one before it picks: this lands on frameCount % length.
            if (noise != null && noise.Length > 0)
                index = Time.frameCount % noise.Length - 1;
        }
    }

    /// <summary>
    /// The same ConfigureDithering call as <see cref="DitherSameInBothEyes"/>: records each frame's picks into its
    /// counters for self-test vr.278. Record-only and run on every post pass, so it is installed only for self-tests.
    /// </summary>
    [HarmonyPatch]
    internal static class DitherRecord
    {
        private static MethodBase TargetMethod() => DitherSameInBothEyes.TargetMethod();

        private static void Postfix(int __result)
        {
            if (!VRSession.Active)
                return;
            if (Time.frameCount != DitherSameInBothEyes.Frame)
            {
                if (DitherSameInBothEyes.Calls >= 2)
                {
                    DitherSameInBothEyes.StereoFrames++;
                    if (DitherSameInBothEyes.Mismatches == 0)
                        DitherSameInBothEyes.MatchedFrames++;
                }
                DitherSameInBothEyes.Frame = Time.frameCount;
                DitherSameInBothEyes.First = __result;
                DitherSameInBothEyes.Calls = 0;
                DitherSameInBothEyes.Mismatches = 0;
            }
            DitherSameInBothEyes.Calls++;
            if (__result != DitherSameInBothEyes.First)
                DitherSameInBothEyes.Mismatches++;
        }
    }

    /// <summary>
    /// UniversalRenderPipeline.CreateShadowAtlasAndCullShadowCasters (URP UniversalRenderPipeline.cs:720, private) runs
    /// once per cull, called at :705 after the cull at :680, and is the only caller of ShadowCulling.CullShadowCasters (:732), which fits
    /// the main light's cascades (ShadowCulling.cs:50). It marks the cascades that follow as an XR eye's, for
    /// <see cref="EyeShadowCascades"/>: other cameras (binocular lens, backdrop probe) fit their own. Record-only, so
    /// installed only for self-tests.
    /// </summary>
    [HarmonyPatch]
    internal static class XRShadowCull
    {
        internal static bool Eye;

        private static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(UniversalRenderPipeline),
                "CreateShadowAtlasAndCullShadowCasters"
            );

        private static void Prefix(UniversalCameraData cameraData)
        {
            Eye = VRSession.Active && cameraData != null && cameraData.xr.enabled;
            if (Eye)
                EyeShadowCascades.Match.BeginCull(Time.frameCount);
        }

        private static void Postfix() => Eye = false;
    }

    /// <summary>
    /// ShadowUtils.ExtractDirectionalLightMatrix (URP ShadowUtils.cs:35, the UniversalShadowData overload, the one
    /// ShadowCulling.cs:50 calls) fits one main-light cascade from the cull results. The postfix records each XR eye's
    /// culling sphere and world-to-shadow matrix so self-test vr.470 can check both MultiPass eyes got the same shadows
    /// (issue #5). Records only and changes nothing, so it is installed only for self-tests.
    /// </summary>
    [HarmonyPatch]
    internal static class EyeShadowCascades
    {
        internal static readonly EyeCascadeMatch Match = new();
        private static readonly float[] values = new float[EyeCascadeMatch.Values];

        private static MethodBase TargetMethod() => Target();

        internal static MethodBase Target() =>
            GameMember.Method(
                typeof(ShadowUtils),
                nameof(ShadowUtils.ExtractDirectionalLightMatrix),
                [
                    typeof(CullingResults).MakeByRefType(),
                    typeof(UniversalShadowData),
                    typeof(int),
                    typeof(int),
                    typeof(int),
                    typeof(int),
                    typeof(int),
                    typeof(float),
                    typeof(Vector4).MakeByRefType(),
                    typeof(ShadowSliceData).MakeByRefType(),
                ]
            );

        /// <summary>vr.508 reads these while <see cref="Recording"/>: per XR cull and cascade, the frame, the cascade,
        /// its sphere's radius and where <see cref="ProbePoint"/> falls in the shadow atlas, in texels.</summary>
        internal static readonly List<(
            int Frame,
            int Cascade,
            float Radius,
            float X,
            float Y
        )> Samples = new(4096);
        internal static bool Recording;
        internal static Vector3 ProbePoint;

        private static void Postfix(
            bool __result,
            int cascadeIndex,
            int shadowmapWidth,
            int shadowmapHeight,
            ref ShadowSliceData shadowSliceData
        )
        {
            if (!XRShadowCull.Eye || !__result)
                return;
            var s = shadowSliceData.splitData.cullingSphere;
            if (Recording && Samples.Count < Samples.Capacity)
            {
                var uv = shadowSliceData.shadowTransform.MultiplyPoint3x4(ProbePoint);
                Samples.Add(
                    (
                        Time.frameCount,
                        cascadeIndex,
                        s.w,
                        uv.x * shadowmapWidth,
                        uv.y * shadowmapHeight
                    )
                );
            }
            values[0] = s.x;
            values[1] = s.y;
            values[2] = s.z;
            values[3] = s.w;
            var m = shadowSliceData.shadowTransform;
            for (int i = 0; i < 16; i++)
                values[4 + i] = m[i];
            Match.Cascade(cascadeIndex, values);
        }
    }

    /// <summary>
    /// ShadowUtils.ExtractDirectionalLightMatrix (URP ShadowUtils.cs:35; its slice is what MainLightShadowCasterPass
    /// renders with, :273, and shades with, :290). The engine lines each cascade up with whole shadow-map texels counted
    /// from the world's origin. That holds a shadow still under a moving head, but the sun turns all day (a game day
    /// lasts 10 minutes, DayNightManager.cs:53), and hundreds of metres from the origin that turn slides the texel grid
    /// over the ground: about half a metre a second where the game starts, 373 m out (self-test vr.508). Lit
    /// ground then shows a crawling pattern, which flat play smooths with TAA and VR, without it, shows. The postfix
    /// moves the cascade by under one texel so the grid is counted from a point near the head; there the same turn
    /// moves it by a centimetre a second at most and the pattern is gone. The point is kept until the head is
    /// <see cref="ReanchorMetres"/> away, and both eyes read the same one.
    /// </summary>
    [HarmonyPatch]
    internal static class SunShadowAnchor
    {
        // shortcut: a new point re-cuts the shadows once, so once a metre walked; a point that follows the head in
        // whole texels per cascade would never, upgrade if that step shows in the headset.
        private const float ReanchorMetres = 1f;
        private static Vector3 anchor;
        private static bool anchored;

        /// <summary>Self-test vr.508 puts the point at the far end of its range.</summary>
        internal static void AnchorAt(Vector3 point)
        {
            anchor = point;
            anchored = true;
        }

        private static MethodBase TargetMethod() => EyeShadowCascades.Target();

        [HarmonyPriority(Priority.First)] // before the self-test's recorder
        private static void Postfix(
            bool __result,
            int shadowmapWidth,
            int shadowmapHeight,
            ref ShadowSliceData shadowSliceData
        )
        {
            if (!__result || !VRSession.Active || !RenderFixesFeature.SteadyShadows.Value)
                return;
            var rig = VRRig.Instance;
            if (rig == null || rig.Head == null)
                return;
            var head = rig.Head.position;
            if (!anchored || (head - anchor).sqrMagnitude > ReanchorMetres * ReanchorMetres)
            {
                anchor = head;
                anchored = true;
            }
            var toAtlas = shadowSliceData.shadowTransform;
            var uv = toAtlas.MultiplyPoint3x4(anchor);
            float x = uv.x * shadowmapWidth;
            float y = uv.y * shadowmapHeight;
            float dx = Mathf.Round(x) - x;
            float dy = Mathf.Round(y) - y;
            toAtlas.m03 += dx / shadowmapWidth;
            toAtlas.m13 += dy / shadowmapHeight;
            shadowSliceData.shadowTransform = toAtlas;
            // The same shift in the slice's clip space, which spans 2 over its resolution.
            var proj = shadowSliceData.projectionMatrix;
            proj.m03 += 2f * dx / shadowSliceData.resolution;
            proj.m13 += 2f * dy / shadowSliceData.resolution;
            shadowSliceData.projectionMatrix = proj;
        }
    }

    /// <summary>
    /// PostHandler.LateUpdate (PostHandler.cs:17) re-enables the HBAO volume component from AOSetting every
    /// frame. Postfix: in VR it stays off unless Render.AmbientOcclusion is on. HBAO is found by type name
    /// because its assembly (HBAO.Universal.Runtime) is not referenced.
    /// </summary>
    [HarmonyPatch]
    internal static class PostHandlerLateUpdate
    {
        private static VolumeProfile cachedProfile;
        private static VolumeComponent cachedHbao;

        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(PostHandler), "LateUpdate");

        private static void Postfix(PostHandler __instance)
        {
            if (
                !VRSession.Active
                || RenderFixesFeature.AmbientOcclusion.Value
                || __instance.volume == null
            )
                return;
            var profile = __instance.volume.sharedProfile;
            if (profile == null)
                return;
            if (profile != cachedProfile)
            {
                cachedProfile = profile;
                cachedHbao = null;
                var list = profile.components;
                for (int i = 0; i < list.Count; i++)
                    if (list[i] != null && list[i].GetType().Name == "HBAO")
                        cachedHbao = list[i];
            }
            if (cachedHbao != null)
                cachedHbao.active = false;
        }
    }
}
