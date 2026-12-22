using System;
using BepInEx.Configuration;
using PeakXR.Core;

namespace PeakXR.Comfort;

/// <summary>How end cutscenes and scripted camera shots are shown in the headset.</summary>
public enum CutsceneView
{
    /// <summary>A still 3D viewpoint at the cutscene camera; you look around freely; cuts become fades.</summary>
    Viewpoint,

    /// <summary>Opt-in: the viewpoint glides after the cutscene camera (motion you did not make).</summary>
    FollowCamera,

    /// <summary>ui.runflow's world-locked cinema screen for the end cutscene; scripted shots stay a viewpoint.</summary>
    Screen,
}

/// <summary>Settings of <see cref="ComfortEventsFeature"/>: one treatment per event class plus a master intensity.</summary>
internal static class ComfortEventsConfig
{
    private const string Section = "ComfortEvents";

    private static readonly ConfigEntry<ComfortTreatment>[] treatments =
        new ConfigEntry<ComfortTreatment>[Enum.GetValues(typeof(ComfortEvent)).Length];
    private static ConfigEntry<float> intensity;
    private static ConfigEntry<bool> haptics;
    private static ConfigEntry<bool> pressure;
    private static ConfigEntry<CutsceneView> cutscene;
    private static ConfigEntry<bool> mirrors;

    public static float Intensity => intensity?.Value ?? 1f;
    public static bool Haptics => haptics?.Value ?? true;
    public static bool Pressure => pressure?.Value ?? true;
    public static CutsceneView Cutscene => cutscene?.Value ?? CutsceneView.Viewpoint;
    public static bool Mirrors => mirrors?.Value ?? true;

    public static ComfortTreatment Treatment(ComfortEvent e) =>
        treatments[(int)e]?.Value ?? ComfortPolicy.Default(e);

    public static void Bind(ConfigFile file)
    {
        intensity = file.Bind(
            Section,
            "Intensity",
            1f,
            new ConfigDescription(
                "How strong the vignette pulses and rumbles are for hits, falls and other sudden motion.",
                new AcceptableValueRange<float>(0f, 1f)
            )
        );
        haptics = file.Bind(
            Section,
            "Haptics",
            true,
            new ConfigDescription(
                "Hits, launches, falls and big camera shakes also rumble the controllers."
            )
        );
        pressure = file.Bind(
            Section,
            "WindPressure",
            true,
            new ConfigDescription(
                "Strong wind and a tornado's pull rumble in the hand facing them; plays only with full vibration detail.",
                null,
                UI.Settings.VRTab.HiddenTag
            )
        );
        Bind(file, ComfortEvent.Knockback, "A blast, hit or bonk shoves your body.");
        Bind(file, ComfortEvent.Launch, "You are thrown far by a cannon, geyser or jump pad.");
        // A config still on the old chase-view default stays in the own eyes; a later choice of it stays.
        Framework.ConfigMigration.FromOldDefault(
            treatments[(int)ComfortEvent.Launch],
            ComfortTreatment.ThirdPerson
        );
        Bind(file, ComfortEvent.Ragdoll, "Your body starts tumbling.");
        // A config still on the old rumble-only default gets the vignette; a player's own choice stays.
        Framework.ConfigMigration.FromOldDefault(
            treatments[(int)ComfortEvent.Ragdoll],
            ComfortTreatment.HapticPulse
        );
        Bind(
            file,
            ComfortEvent.ForcedLook,
            "The game turns your character; your view never turns."
        );
        Bind(file, ComfortEvent.Shake, "The camera shakes; your view never shakes.");
        Bind(
            file,
            ComfortEvent.StatusFlash,
            "Damage, cold, heat or poison flashes the whole view."
        );
        Bind(file, ComfortEvent.PostEffect, "An effect blurs, warps or darkens your view.");
        Bind(file, ComfortEvent.Teleport, "Your body jumps somewhere else.");
        Bind(file, ComfortEvent.WindPush, "Wind, currents or another steady push move your body.");
        cutscene = file.Bind(
            Section,
            "CutsceneView",
            CutsceneView.Viewpoint,
            new ConfigDescription(
                "How you watch the end cutscene. Viewpoint: a still spot. FollowCamera: it glides along. Screen: on a screen."
            )
        );
        mirrors = file.Bind(
            Section,
            "Mirrors",
            true,
            new ConfigDescription(
                "Mirrors show a reflection, which looks flat, as one eye between yours would see it."
            )
        );
    }

    private static void Bind(ConfigFile file, ComfortEvent e, string what) =>
        treatments[(int)e] = file.Bind(
            Section,
            e.ToString(),
            ComfortPolicy.Default(e),
            new ConfigDescription(what + " Choose how it is softened.")
        );
}
