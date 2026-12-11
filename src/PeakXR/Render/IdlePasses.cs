using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using PeakXR.Core;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace PeakXR.Render;

/// <summary>
/// Render.SkipIdlePasses (#6): full-screen passes that draw nothing anyone sees stay out of the VR eyes. Today that is
/// the game's Scary pass (<c>Shader Graphs/Scary</c> on <c>M_VFX_Scary</c>, the Scoutmaster chase): an active
/// FullScreenPassRendererFeature at AfterRenderingPostProcessing with fetchColorBuffer on, so each eye copies its colour
/// and blits it back through the shader (b57 vr.474: "Copy Color Full Screen > Blit Color Full Screen"), while its
/// <c>_Strength</c> is 0 for the whole game except during and shortly after a chase (Core <see cref="IdlePass"/>).
/// The other cameras (binocular lens, desktop view) keep it.
/// </summary>
internal static class IdlePasses
{
    private const string ScaryShader = "Shader Graphs/Scary";
    private static readonly int StrengthId = Shader.PropertyToID("_Strength");

    internal static ConfigEntry<bool> Setting;

    internal static bool Available { get; private set; }

    /// <summary>Eye passes the Scary pass was kept out of, and let through, while the switch is on (vr.476).</summary>
    internal static int ScaryKept { get; private set; }

    internal static int ScaryDrawn { get; private set; }

    private static FullScreenPassRendererFeature scary;

    /// <summary>The Scary pass's material once an eye has met it (vr.476).</summary>
    internal static Material ScaryMaterial => scary != null ? scary.passMaterial : null;

    // Shader.name allocates a string per read, so each feature is classified once (as LeanPrepass.IsFog does).
    private static readonly List<FullScreenPassRendererFeature> Classified = new(4);

    private static bool IsScary(FullScreenPassRendererFeature feature)
    {
        if (scary != null && feature == scary)
            return true;
        var material = feature.passMaterial;
        if (material == null || Classified.Contains(feature))
            return false;
        Classified.Add(feature);
        if (material.shader == null || material.shader.name != ScaryShader)
            return false;
        scary = feature;
        return true;
    }

    /// <summary>FullScreenPassRendererFeature.AddRenderPasses (decompiled URP 17.3 FullScreenPassRendererFeature.cs:202):
    /// it enqueues the pass for every camera while the feature is active. Runs after <see cref="LeanPrepass.FogTrim"/>'s
    /// prefix on the same method, which only changes the fog feature.</summary>
    [HarmonyPatch(
        typeof(FullScreenPassRendererFeature),
        nameof(FullScreenPassRendererFeature.AddRenderPasses)
    )]
    internal static class ScarySkip
    {
        private static bool Prefix(
            FullScreenPassRendererFeature __instance,
            ref RenderingData renderingData
        )
        {
            if (
                !Setting.Value
                || !VRSession.Active
                || !renderingData.cameraData.xr.enabled
                || !IsScary(__instance)
            )
                return true;
            var material = __instance.passMaterial;
            if (material == null)
                return true;
            if (IdlePass.ScaryIdle(material.GetFloat(StrengthId)))
            {
                ScaryKept++;
                return false;
            }
            ScaryDrawn++;
            return true;
        }
    }

    internal static void Bind(string section)
    {
        Setting = Plugin.Settings.Bind(
            section,
            "SkipIdlePasses",
            true,
            new ConfigDescription(
                "Leave out of each eye the full-screen passes that draw nothing: the Scoutmaster chase's screen effect "
                    + "while it is off, which is all game except during a chase (#6). The picture does not change. "
                    + "Turn off only to compare."
            )
        );
    }

    internal static void Install(Action<Type> patch)
    {
        try
        {
            patch(typeof(ScarySkip));
            Available = true;
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning(
                $"[render.fixes] Render.SkipIdlePasses unavailable: {e.GetType().Name}: {e.Message}"
            );
        }
    }
}
