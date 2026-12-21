using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.VR;
using Photon.Pun;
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

    /// <summary>
    /// Flames and spores that spawn get the head centre at once (<see cref="SharedEyeEffects"/>): a 2 s burst would be
    /// over before a scan finds it. PhotonView.Awake (PUN's PhotonUnityNetworking.dll, protected internal, not kept in
    /// decomp/) is on every item, placed object and character and runs before their first frame. RemoveAfterSeconds.Start
    /// (RemoveAfterSeconds.cs:14) is on every short burst and can run one frame after it spawned.
    /// </summary>
    [HarmonyPatch]
    internal static class EffectSpawns
    {
        private static MethodBase[] TargetMethods() =>
            new MethodBase[]
            {
                GameMember.Method(typeof(PhotonView), "Awake"),
                GameMember.Method(typeof(RemoveAfterSeconds), "Start"),
            };

        private static void Postfix(MonoBehaviour __instance)
        {
            try
            {
                SharedEyeEffects.Track(__instance);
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
    /// <see cref="EyeShadowCascades"/> and <see cref="SunShadowAnchor"/>: other cameras (binocular lens, backdrop
    /// probe) fit their own.
    /// </summary>
    [HarmonyPatch]
    internal static class XRShadowCull
    {
        internal static bool Eye;

        /// <summary>The culling eye's multipassId (0 or 1), while <see cref="Eye"/>.</summary>
        internal static int EyeIndex;

        private static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(UniversalRenderPipeline),
                "CreateShadowAtlasAndCullShadowCasters"
            );

        private static void Prefix(UniversalCameraData cameraData)
        {
            Eye = VRSession.Active && cameraData != null && cameraData.xr.enabled;
            if (!Eye)
                return;
            EyeIndex = cameraData.xr.multipassId & 1;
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
    /// lasts 10 minutes, DayNightManager.cs:53), and the turn slides the texel grid over ground d metres from where it is
    /// counted by about d x 1.34e-3 m/s: half a metre a second where the game starts, 373 m out (self-test vr.508). Lit
    /// ground then shows a crawling pattern, which flat play smooths with TAA and VR, without it, shows. The postfix
    /// moves each cascade by under one texel so its grid is counted from a point that follows the head in whole texels
    /// of that cascade (Core <see cref="ShadowTexelAnchor"/>): walking, sprinting or falling never re-cuts a shadow edge,
    /// and both eyes read the same point.
    /// </summary>
    /// <remarks>
    /// #232: the pattern is gone near the head. Ground d metres away still crawls with the sun at about d x 1.34e-3 m/s,
    /// far slower than vanilla's crawl but not zero. The culling sphere is not shifted with the slice, so casters in a
    /// one-texel band at a cascade's edge can be culled; the soft-shadow filter hides it.
    /// </remarks>
    [HarmonyPatch]
    internal static class SunShadowAnchor
    {
        private const int Cascades = 4; // URP fits at most 4

        // One point per eye and cascade, since a whole texel of one cascade is a part of a texel of another: with each
        // eye culling on its own their cascades differ, and one shared point would re-cut the other eye at every step.
        // While the eyes cull as one (EyeCulling.Active) they fit the same cascades and both read the left eye's point:
        // one frame culled apart (the first VR frame of a restart, before RenderDriver.Update chains the culling again)
        // moved each eye's own point by whole texels of a different size, so the right eye's grid stayed a part of a
        // texel off the left's for good and the second eye never reused the shadow map again (#404, vr.588 then vr.261).
        private static readonly ShadowTexelAnchor[] anchors = NewAnchors();

        private static ShadowTexelAnchor[] NewAnchors()
        {
            var a = new ShadowTexelAnchor[2 * Cascades];
            for (int i = 0; i < a.Length; i++)
                a[i] = new ShadowTexelAnchor();
            return a;
        }

        /// <summary>Counts every cascade's grid from <paramref name="point"/> (self-test vr.508).</summary>
        internal static void AnchorAt(Vector3 point)
        {
            foreach (var a in anchors)
#pragma warning disable Harmony003 // not a patch method; the analyzer takes every method of a patch class for one
                a.Reset(point.N());
#pragma warning restore Harmony003
        }

        private static MethodBase TargetMethod() => EyeShadowCascades.Target();

        [HarmonyPriority(Priority.First)] // before the self-test's recorder
        private static void Postfix(
            bool __result,
            int cascadeIndex,
            int shadowmapWidth,
            int shadowmapHeight,
            ref ShadowSliceData shadowSliceData
        )
        {
            if (
                !__result
                || (uint)cascadeIndex >= Cascades
                || !VRSession.Active
                || !RenderFixesFeature.SteadyShadows.Value
            )
                return;
            // Other cameras (binocular lens, backdrop probe) read the left eye's points.
            var anchor = anchors[
                (XRShadowCull.Eye && !EyeCulling.Active ? XRShadowCull.EyeIndex : 0) * Cascades
                    + cascadeIndex
            ];
            var toAtlas = shadowSliceData.shadowTransform;
            var r0 = toAtlas.GetRow(0);
            var r1 = toAtlas.GetRow(1);
            var row0 = new System.Numerics.Vector4(r0.x, r0.y, r0.z, r0.w);
            var row1 = new System.Numerics.Vector4(r1.x, r1.y, r1.z, r1.w);
            // Only an eye's cull moves the point: the binocular lens and the backdrop probe fit cascades of their own
            // texel size, whose whole texels are parts of the eye's.
            var rig = VRRig.Instance;
            if (XRShadowCull.Eye && rig != null && rig.Head != null)
                anchor.Follow(rig.Head.position.N(), row0, row1, shadowmapWidth, shadowmapHeight);
            if (
                !anchor.TryShift(
                    row0,
                    row1,
                    shadowmapWidth,
                    shadowmapHeight,
                    out float dx,
                    out float dy
                )
            )
                return;
            toAtlas.m03 += ShadowTexelAnchor.UvOffset(dx, shadowmapWidth);
            toAtlas.m13 += ShadowTexelAnchor.UvOffset(dy, shadowmapHeight);
            shadowSliceData.shadowTransform = toAtlas;
            var proj = shadowSliceData.projectionMatrix;
            proj.m03 += ShadowTexelAnchor.ClipOffset(dx, shadowSliceData.resolution);
            proj.m13 += ShadowTexelAnchor.ClipOffset(dy, shadowSliceData.resolution);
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

    /// <summary>
    /// CharacterAnimations.SetAnimatorController (CharacterAnimations.cs:140-144): a new controller rebinds the animator,
    /// which writes its default pose into every bone, the ragdoll parts included, around the animation root. A warp
    /// moves only the bodies (Character.cs:1954-1961) and the game only turns that root (:1573-1585), so it can sit
    /// metres from the body; until the next CharacterRagdoll.FixedUpdate writes the bodies' pose back
    /// (CharacterRagdoll.cs:178-181) the parts, and Character.Center (:274) with them, read there. The HeadBobSetting that ForceComfortSettings and
    /// RestoreSettings flip on each VR start and stop swaps the local controller in the next CharacterAnimations.Update
    /// (:163-167, :156): after a move made while flat, the first VR frame read that as a teleport and the comfort fade
    /// rose (#404 F4, vr.261). The local parts keep the pose they had before the swap.
    /// A new controller binds at its first evaluation and from then on writes each bone's offset from its parent as it
    /// found it there. Left to CharacterRagdoll.FixedUpdate, that first evaluation came after a physics step had
    /// stretched the ragdoll's joints (a spawn's first step evaluates nothing, :161-165), and the animated arms kept those
    /// lengths for the session: up to 10 mm short in the upper arm and 21 in the forearm, the arm solve's hand 2-5 cm off
    /// its target (vr.598). So the graph evaluates once here, at no time step, while the rebind's default pose is in the
    /// bones, as the game does on start (CharacterRagdoll.cs:58-61).
    /// </summary>
    [HarmonyPatch]
    internal static class ControllerSwapKeepsPose
    {
        private static readonly List<(Vector3 Position, Quaternion Rotation)> poses = [];

        private static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(CharacterAnimations),
                nameof(CharacterAnimations.SetAnimatorController)
            );

        private static List<Bodypart> LocalParts(CharacterAnimations animations)
        {
            var c = Character.localCharacter;
            return c != null && c.refs.animations == animations && c.refs.ragdoll != null
                ? c.refs.ragdoll.partList
                : null;
        }

        private static void Prefix(CharacterAnimations __instance, out List<Bodypart> __state)
        {
            __state = LocalParts(__instance);
            if (__state == null)
                return;
            poses.Clear();
            foreach (var part in __state)
                poses.Add(
                    part != null ? (part.transform.position, part.transform.rotation) : default
                );
        }

        private static void Postfix(List<Bodypart> __state)
        {
            if (__state == null || __state.Count != poses.Count)
                return;
            var graph = Character.localCharacter.refs.animator.playableGraph;
            if (graph.IsValid())
                graph.Evaluate(0f);
            for (int i = 0; i < __state.Count; i++)
                if (__state[i] != null)
                    __state[i]
                        .transform.SetPositionAndRotation(poses[i].Position, poses[i].Rotation);
        }
    }
}
