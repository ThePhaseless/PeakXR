using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using PeakXR.Framework;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.XR;

public enum DepthSubmission
{
    None,
    Depth16Bit,
    Depth24Bit,
}

/// <summary>
/// Feature <c>xr.bootstrap</c>: loads the managed XR assemblies from RuntimeDeps, creates the XR
/// Management settings and the OpenXR (or OpenVR) loader in code, starts the subsystems and sets
/// <see cref="VRSession.Active"/> once a display subsystem runs. OpenXR falls back to OpenVR when the
/// preloader registered it, and anything else falls back to flat play. While running it watches for
/// the runtime shutting down and for focus loss (dashboard open), which pauses the game's input and
/// dims the view.
/// </summary>
public sealed class BootstrapFeature : Feature
{
    internal static ConfigEntry<DepthSubmission> DepthSubmissionEntry;
    internal static ConfigEntry<float> StartTimeout;
    internal static ConfigEntry<bool> FallbackToOpenVR;
    internal static ConfigEntry<bool> PauseOnFocusLoss;

    public override string Id => "xr.bootstrap";

    /// <summary>Very early: every other VR feature reacts to <see cref="VRSession.Started"/>.</summary>
    public override int Order => -1000;

    protected internal override void Install()
    {
        DepthSubmissionEntry = Plugin.Settings.Bind(
            "XR",
            "DepthSubmission",
            DepthSubmission.None,
            new ConfigDescription(
                "Depth sent to the runtime for reprojection. None is safest under Proton; try Depth24Bit if it wobbles."
            )
        );
        StartTimeout = Plugin.Settings.Bind(
            "XR",
            "StartTimeoutSeconds",
            20f,
            new ConfigDescription(
                "How long to wait for the headset to show the game before trying the next VR runtime.",
                new AcceptableValueRange<float>(5f, 120f)
            )
        );
        FallbackToOpenVR = Plugin.Settings.Bind(
            "XR",
            "FallbackToOpenVR",
            true,
            new ConfigDescription(
                "When OpenXR does not start, tries SteamVR's OpenVR before playing flat."
            )
        );
        PauseOnFocusLoss = Plugin.Settings.Bind(
            "XR",
            "PauseInputOnFocusLoss",
            true,
            new ConfigDescription(
                "Ignores input for your character while the SteamVR dashboard is open or the headset is off."
            )
        );
        // Fixed values now (#455): Unity predicts the display time (set in XRBootstrapDriver.TryInitialize, so an
        // OpenXR package update cannot flip it), and the XR device list is always logged.
        string predicted = ConfigMigration.Removed(Plugin.Settings, "XR", "RuntimePredictedTime");
        if (predicted != null && !IsBool(predicted, false))
            Plugin.Log.LogInfo("[config] XR.RuntimePredictedTime is removed: PeakXR uses false");
        string devices = ConfigMigration.Removed(Plugin.Settings, "XR", "LogInputDevices");
        if (devices != null && !IsBool(devices, true))
            Plugin.Log.LogInfo("[config] XR.LogInputDevices is removed: PeakXR uses true");

        // Missing XR Management means no backend can work: fail this feature, keep the game flat.
        if (!XRAssemblyLoader.TryLoad(XRAssemblyLoader.Management))
            throw new System.IO.FileNotFoundException(
                $"{XRAssemblyLoader.Management}.dll is missing from {XRAssemblyLoader.DepsDir}"
            );

        // Optional: without it focus loss only dims the view.
        try
        {
            FocusInputPatch.CanDoInput = GameMember.Method(
                typeof(Character),
                "CanDoInput",
                System.Type.EmptyTypes
            );
            Patch(typeof(FocusInputPatch));
        }
        catch (System.Exception e)
        {
            Plugin.Log.LogWarning(
                $"[xr.bootstrap] Focus-loss input pause unavailable: {e.GetBaseException().Message}"
            );
        }

        if (VRSession.CompatProbe)
            return;

        var go = new GameObject("PeakXR.XR") { hideFlags = HideFlags.HideAndDontSave };
        Object.DontDestroyOnLoad(go);
        go.AddComponent<XRBootstrapDriver>();
    }

    /// <summary>Whether a saved config text reads as <paramref name="value"/> (trimmed, any case).</summary>
    private static bool IsBool(string text, bool value) =>
        bool.TryParse(text.Trim(), out bool read) && read == value;
}

/// <summary>
/// Blocks the local character's input while the runtime has focus (dashboard open) or the headset is off.
/// Target: <c>Character.CanDoInput()</c> (internal, bool), decomp Assembly-CSharp/Character.cs:1754;
/// it gates <c>character.input.Sample(...)</c> at CharacterMovement.cs:198.
/// </summary>
[HarmonyPatch]
static class FocusInputPatch
{
    internal static MethodInfo CanDoInput;

    static MethodBase TargetMethod() => CanDoInput;

    static void Postfix(Character __instance, ref bool __result)
    {
        if (
            __result
            && VRSession.Active
            && !VRSession.HasFocus
            && BootstrapFeature.PauseOnFocusLoss.Value
            && __instance.IsLocal
        )
            __result = false;
    }
}
