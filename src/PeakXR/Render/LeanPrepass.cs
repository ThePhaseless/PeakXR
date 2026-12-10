using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using BepInEx.Configuration;
using HarmonyLib;
using PeakXR.Framework;
using PeakXR.VR;
using UnityEngine.Rendering.Universal;

namespace PeakXR.Render;

/// <summary>
/// Render.LeanPrepass (#6, experimental, off by default). Each eye draws every opaque object twice, once in a
/// depth-normal prepass, because two of the game's renderer features ask for a normals texture
/// (UniversalRenderer.GetRenderPassInputs, then RequirePrepassForTextures). The shipped URP_Renderer has the decal feature
/// on the DBuffer technique, whose DBufferRenderPass asks for <c>Depth | Normal</c>, and a full-screen feature drawing
/// <c>Shader Graphs/FogFeature</c> with <c>requirements</c> set to every input, so it asks for normals and motion
/// vectors too. The fog shader reads only <c>_CameraDepthTexture</c> and <c>_BlitTexture</c>, and in the shipped
/// shaders only HBAO, SC Edge Detection and SC 3D Hue Shift read the normals texture and only HBAO and motion blur read
/// motion vectors (2026-12-10 scan of all 228 shaders). The only decal projectors in the game are the SpiderDropper
/// shadow. The HBAO feature ships switched off (<c>m_Active</c> 0), so it never asks for anything.
/// With the switch on, in VR eyes only, the fog pass loses the inputs it never reads and the decal feature sits out while
/// no <see cref="DecalProjector"/> is enabled (a spider's shadow brings it back the frame it appears, #308).
/// <see cref="Mode.DepthOnly"/> then has <see cref="EyeMatrixFeature"/> ask for depth at AfterRenderingPrePasses, so URP
/// draws a depth-only prepass instead (UniversalRenderer.GetRenderPassInputs :745, RequirePrepassForTextures :1954):
/// the depth texture keeps the prepass layer mask, its timing before the opaques and the GPU occlusion culling's
/// occluders (:1590-1621), and only the normals target, the motion vectors and the DBuffer passes go.
/// <see cref="Mode.NoPrepass"/> asks for depth at AfterRenderingSkybox instead, so no prepass runs and URP copies each
/// eye's depth after its skybox (CalculateDepthCopySchedule :1494-1500; #5). Rig b51 measured that one at +5.6 fps
/// with half the draws, but it changed the far sky, hills, clouds and foliage (vr.473: 5.7 of 255 per eye). Its depth
/// texture differs from vanilla's in when and what: the opaque shaders that sample <c>_CameraDepthTexture</c>
/// (W/Peak_*, GD/FoliageGD) draw before the copy, and the copy resolves the 2x MSAA depth attachment
/// (UniversalRenderer :534) where the prepass wrote a separate depth. It stays a measurement.
/// </summary>
internal static class LeanPrepass
{
    private const string Tag = "[render.fixes]";
    private const string FogShader = "Shader Graphs/FogFeature";
    private const ScriptableRenderPassInput Unread =
        ScriptableRenderPassInput.Normal | ScriptableRenderPassInput.Motion;

    /// <summary>Off: vanilla. DepthOnly: a depth-only prepass, the picture as vanilla. NoPrepass: no prepass at all.</summary>
    internal enum Mode
    {
        Off,
        DepthOnly,
        NoPrepass,
    }

    internal static ConfigEntry<Mode> Setting;

    internal static bool Available { get; private set; }

    internal static bool Engaged => Available && Setting.Value != Mode.Off && VRSession.Active;

    /// <summary>Enabled decal projectors, from their OnEnable/OnDisable.</summary>
    internal static int LiveDecals { get; private set; }

    /// <summary>Decal feature calls kept out and let through while engaged, and fog passes trimmed (vr.473).</summary>
    internal static int DecalsKept { get; private set; }

    internal static int DecalsDrawn { get; private set; }

    internal static int FogTrimmed { get; private set; }

    /// <summary>Prepasses and motion-vector passes recorded, all cameras (self-test launches only).</summary>
    internal static int NormalPrepasses { get; private set; }

    internal static int DepthPrepasses { get; private set; }

    internal static int MotionPasses { get; private set; }

    /// <summary>Set by a self-test: the next XR eye lists its passes that ask for normals or motion vectors into
    /// <see cref="Requesters"/>.</summary>
    internal static bool ListRequesters;

    internal static string Requesters { get; private set; } = "not listed";

    private static FullScreenPassRendererFeature fog;
    private static readonly List<FullScreenPassRendererFeature> Classified = new(4);

    private static bool IsFog(FullScreenPassRendererFeature feature)
    {
        if (fog != null && feature == fog)
            return true;
        var material = feature.passMaterial;
        if (material == null || Classified.Contains(feature))
            return false;
        Classified.Add(feature);
        if (material.shader == null || material.shader.name != FogShader)
            return false;
        fog = feature;
        return true;
    }

    /// <summary>DecalRendererFeature.AddRenderPasses (decompiled URP 17.3 DecalRendererFeature.cs:285): enqueues its
    /// DBuffer passes for every camera, decals or not. Only XR eyes are trimmed: other cameras (the binocular lens, the
    /// desktop view) get no early depth reader, so they keep their prepass.</summary>
    [HarmonyPatch(typeof(DecalRendererFeature), nameof(DecalRendererFeature.AddRenderPasses))]
    internal static class DecalSkip
    {
        private static bool Prefix(ref RenderingData renderingData)
        {
            if (!Engaged || !renderingData.cameraData.xr.enabled)
                return true;
            if (LiveDecals > 0)
            {
                DecalsDrawn++;
                return true;
            }
            DecalsKept++;
            return false;
        }
    }

    /// <summary>DecalProjector.OnEnable/OnDisable (private; decompiled URP 17.3 DecalProjector.cs:281, :288): they
    /// register the projector with the decal system.</summary>
    [HarmonyPatch]
    internal static class DecalOn
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(DecalProjector), "OnEnable");

        private static void Postfix() => LiveDecals++;
    }

    [HarmonyPatch]
    internal static class DecalOff
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(DecalProjector), "OnDisable");

        private static void Postfix() => LiveDecals = Math.Max(0, LiveDecals - 1);
    }

    /// <summary>FullScreenPassRendererFeature.AddRenderPasses (decompiled URP 17.3 FullScreenPassRendererFeature.cs:202,
    /// ConfigureInput at :212) passes <c>requirements</c> to its pass; the fog feature's is trimmed for that call only,
    /// in XR eyes only (see <see cref="DecalSkip"/>), and a finalizer puts it back even if the call throws.</summary>
    [HarmonyPatch(
        typeof(FullScreenPassRendererFeature),
        nameof(FullScreenPassRendererFeature.AddRenderPasses)
    )]
    internal static class FogTrim
    {
        private static void Prefix(
            FullScreenPassRendererFeature __instance,
            ref RenderingData renderingData,
            out ScriptableRenderPassInput? __state
        )
        {
            __state = null;
            var requirements = __instance.requirements;
            if (
                !Engaged
                || !renderingData.cameraData.xr.enabled
                || (requirements & Unread) == 0
                || !IsFog(__instance)
            )
                return;
            __state = requirements;
            __instance.requirements = requirements & ~Unread;
            FogTrimmed++;
        }

        // Only a call this prefix trimmed is put back: another mod's prefix throwing first leaves __state null.
        private static void Finalizer(
            FullScreenPassRendererFeature __instance,
            ScriptableRenderPassInput? __state
        )
        {
            if (__state is { } kept)
                __instance.requirements = kept;
        }
    }

    // BHA0003: the analyzer cannot resolve these URP-internal members by name (they ship in URP 17.3). BHA0006: it compares the field type against
    // the open List`1 and flags the matching closed List<ScriptableRenderPass>.
#pragma warning disable BHA0003, BHA0006
    [HarmonyPatch]
    internal static class CountNormalPrepass
    {
        // Decompiled URP 17.3 DepthNormalOnlyPass.cs:118, called from UniversalRenderer.cs:2232.
        private static MethodBase TargetMethod() =>
            AccessTools.Method(
                "UnityEngine.Rendering.Universal.Internal.DepthNormalOnlyPass:Render"
            ) ?? throw new MissingMethodException("DepthNormalOnlyPass", "Render");

        private static void Postfix() => NormalPrepasses++;
    }

    [HarmonyPatch]
    internal static class CountDepthPrepass
    {
        // Decompiled URP 17.3 DepthOnlyPass.cs:60, called from UniversalRenderer.cs:1614.
        private static MethodBase TargetMethod() =>
            AccessTools.Method("UnityEngine.Rendering.Universal.Internal.DepthOnlyPass:Render")
            ?? throw new MissingMethodException("DepthOnlyPass", "Render");

        private static void Postfix() => DepthPrepasses++;
    }

    [HarmonyPatch]
    internal static class CountMotionPass
    {
        // Decompiled URP 17.3 MotionVectorRenderPass.cs:147, called from UniversalRenderer.cs:1530.
        private static MethodBase TargetMethod() =>
            AccessTools.Method("UnityEngine.Rendering.Universal.MotionVectorRenderPass:Render")
            ?? throw new MissingMethodException("MotionVectorRenderPass", "Render");

        private static void Postfix() => MotionPasses++;
    }

    /// <summary>ScriptableRenderer.AddRenderPasses (internal; decompiled URP 17.3 ScriptableRenderer.cs:902): after it the queue holds every pass this camera
    /// records.</summary>
    [HarmonyPatch]
    internal static class ListInputs
    {
        private static readonly AccessTools.FieldRef<
            ScriptableRenderer,
            List<ScriptableRenderPass>
        > Queue = AccessTools.FieldRefAccess<ScriptableRenderer, List<ScriptableRenderPass>>(
            "m_ActiveRenderPassQueue"
        );

        private static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(ScriptableRenderer), "AddRenderPasses")
            ?? throw new MissingMethodException("ScriptableRenderer", "AddRenderPasses");

        private static void Postfix(ScriptableRenderer __instance, ref RenderingData renderingData)
        {
            if (!ListRequesters || !renderingData.cameraData.xr.enabled)
                return;
            ListRequesters = false;
            var normals = new StringBuilder();
            var motion = new StringBuilder();
            foreach (var pass in Queue(__instance))
            {
                if (pass == null)
                    continue;
                if ((pass.input & ScriptableRenderPassInput.Normal) != 0)
                    normals.Append(normals.Length > 0 ? ", " : "").Append(pass.GetType().Name);
                if ((pass.input & ScriptableRenderPassInput.Motion) != 0)
                    motion.Append(motion.Length > 0 ? ", " : "").Append(pass.GetType().Name);
            }
            Requesters = $"normals from [{normals}], motion vectors from [{motion}]";
        }
    }
#pragma warning restore BHA0003, BHA0006

    internal static void Install(Action<Type> patch, bool selfTest)
    {
        try
        {
            patch(typeof(DecalOn));
            patch(typeof(DecalOff));
            patch(typeof(DecalSkip));
            patch(typeof(FogTrim));
            Available = true;
            if (!selfTest)
                return;
            patch(typeof(CountNormalPrepass));
            patch(typeof(CountDepthPrepass));
            patch(typeof(CountMotionPass));
            patch(typeof(ListInputs));
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning(
                $"{Tag} Render.LeanPrepass{(Available ? " readback" : "")} unavailable: {e.GetType().Name}: {e.Message}"
            );
        }
    }

    /// <summary>The perf window's prepass readback: per frame, from the passes that ran.</summary>
    internal static string Readback(int normal0, int depth0, int motion0, int frames) =>
        frames <= 0
            ? "no frames"
            : FormattableString.Invariant(
                $"depth-normal {(NormalPrepasses - normal0) / (float)frames:0.0}/frame, depth {(DepthPrepasses - depth0) / (float)frames:0.0}, motion {(MotionPasses - motion0) / (float)frames:0.0}{(Engaged ? $", lean {Setting.Value} (decals live {LiveDecals})" : "")}"
            );
}
