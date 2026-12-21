using BepInEx.Configuration;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.VR;
using PeakXR.XR;
using UnityEngine;

namespace PeakXR.Render;

/// <summary>Post-process anti-aliasing for the headset camera (TAA is off in VR, see <see cref="RenderFixesFeature"/>).</summary>
public enum VRAntialiasing
{
    None,
    FXAA,
    SMAA,
}

/// <summary>
/// Feature <c>render.fixes</c>: makes the game's URP setup headset-safe while XR runs, and puts everything
/// back when it stops. Comfort: motion blur, lens distortion, chromatic aberration, depth of field, film grain
/// and the fixed vignette are switched off in every Volume (found by component type), head bob is removed and
/// photosensitive mode (half shake, dimmer flashes) is on. Bloom is off only while the title is up, where it washed
/// out the world-space menu (#435). Quality and pacing: linear upscaling instead of STP
/// (temporal, needs TAA), no TAA, MSAA from our settings, a render scale the player sets (<c>Render.RenderScale</c>,
/// 0.5 to 2; nothing scales it automatically, #305), frame-time logging and a
/// per-second perf line (<see cref="PerfProbe"/>), and the game's FPS cap and VSync are ignored (the runtime paces
/// frames). Screen-space passes are kept: MultiPass renders each eye as an ordinary camera pass with that
/// eye's matrices, so HBAO, edge detection, the fog pass and the full-screen passes see a normal mono view.
/// What MultiPass would still do per eye is made the same for both: culling, and with it the shadow cascades
/// (<see cref="EyeCulling"/>, checked by <see cref="RenderPatches.EyeShadowCascades"/>), and the post dither
/// noise (<see cref="RenderPatches.DitherSameInBothEyes"/>). The record-only patches behind self-tests vr.278 and vr.470
/// run every frame, so they are installed only under <c>-peakxr-selftest</c>.
/// The <c>CameraQuad</c> status overlays, sized from the mono frustum, are placed head-locked by ui.world and moved ahead
/// of each eye by <see cref="EyeMatrixFeature"/> (<c>Render.EyeLockedOverlays</c>). Big sheets of hazard smoke fade near
/// the eyes, with a haze in their place (<see cref="SmokeNearFade"/>, <c>Render.NearSmokeFade</c>).
/// Flames, spores and the Warpsketball's stripes, which the game shapes per eye or screen pixel, are drawn the same in
/// both eyes (<see cref="SharedEyeEffects"/>, <c>Render.SharedEyeEffects</c>).
/// Foveated rendering is on by default (<c>Render.Foveation</c> 0.5) where the graphics API and runtime allow it: see
/// <see cref="FoveationDriver"/>. While foveation is on and can run here, MSAA is held at 1 at runtime
/// (<see cref="EffectiveMsaa"/>): Unity refuses foveation on Direct3D12 with MSAA above 1, and the saved
/// <c>Render.MSAA</c> is kept, so turning foveation off gives it back.
/// </summary>
public sealed class RenderFixesFeature : Feature
{
    internal static ConfigEntry<float> RenderScale;
    internal static ConfigEntry<int> Msaa;
    internal static ConfigEntry<VRAntialiasing> Antialiasing;
    internal static ConfigEntry<float> FrameTimingLogSeconds;
    internal static ConfigEntry<bool> AmbientOcclusion;
    internal static ConfigEntry<bool> EdgeDetection;
    internal static ConfigEntry<float> ShadowDistance;
    internal static ConfigEntry<int> ShadowCascades;
    internal static ConfigEntry<int> ShadowResolution;
    internal static ConfigEntry<int> ShadowSoftness;
    internal static ConfigEntry<bool> SteadyShadows;
    internal static ConfigEntry<bool> ComfortSettings;
    internal static ConfigEntry<bool> LensFlare;
    internal static ConfigEntry<bool> SharedEyeCulling;
    internal static ConfigEntry<bool> EyeLockedOverlays;
    internal static ConfigEntry<bool> NearSmokeFade;
    internal static ConfigEntry<float> PerfLogSeconds;
    internal static ConfigEntry<float> Foveation;
    internal static ConfigEntry<bool> FoveationEyeTracked;

    /// <summary>Self-test seam (vr.663): the machine <see cref="Facts"/> reports instead of the live one; null for live.</summary>
    internal static (
        string Api,
        int Caps,
        bool FbFoveation,
        bool OpenXR
    )? ForcedMachine { get; set; }

    /// <summary>The graphics API name, read once: the lock is checked on every setting change.</summary>
    private static string liveApi;

    /// <summary>The settings and this machine, for the <see cref="FoveationPolicy"/> rules. Safe before
    /// <see cref="Install"/>; <paramref name="openXr"/> is the running runtime, else the requested one.</summary>
    internal static FoveationFacts Facts(out bool openXr)
    {
        var f = new FoveationFacts
        {
            Level = Foveation?.Value ?? 0f,
            EyeTracked = FoveationEyeTracked?.Value ?? false,
            Msaa = Msaa?.Value ?? 1,
            FeatureOn = XRRuntimeInfo.FoveationFeature,
            GazeExtension = XRRuntimeInfo.GazeExtension,
        };
        if (ForcedMachine is { } m)
        {
            (f.Api, f.Caps, f.FbFoveation, openXr) = m;
            return f;
        }
        f.Api = liveApi ??= SystemInfo.graphicsDeviceType.ToString();
        f.Caps = (int)SystemInfo.foveatedRenderingCaps;
        f.FbFoveation = XRRuntimeInfo.FbFoveation;
        var runtime =
            VRSession.Running != VRRuntime.Disabled ? VRSession.Running : VRSession.Requested;
        openXr = runtime == VRRuntime.OpenXR;
        return f;
    }

    /// <summary>Whether the setup page offers foveated rendering here (<see cref="FoveationPolicy.Offered"/>).</summary>
    internal static bool FoveationOffered =>
        FoveationPolicy.Offered(Facts(out bool openXr), openXr);

    /// <summary>Whether MSAA is held at 1 because foveation is on and can run (<see cref="FoveationPolicy.MsaaLocked"/>).</summary>
    internal static bool MsaaLocked => FoveationPolicy.MsaaLocked(Facts(out bool openXr), openXr);

    /// <summary>The MSAA count to render with: 1 while <see cref="MsaaLocked"/>, else the saved <c>Render.MSAA</c>.</summary>
    internal static int EffectiveMsaa =>
        FoveationPolicy.EffectiveMsaa(Facts(out bool openXr), openXr, Msaa?.Value ?? 1);

    /// <summary>The automatic render scale's keys (#305), dropped from the saved file.</summary>
    private static readonly string[] RemovedAutoScaleKeys =
    [
        "DynamicResolution",
        "DynamicResolutionMin",
        "AdaptiveQuality",
        "AdaptiveQualityMin",
        "AdaptiveQualityTarget",
        "AdaptiveQualityBlinkSeconds",
    ];

    public override string Id => "render.fixes";

    public override int Order => -800;

    protected internal override void Install()
    {
        const string section = "Render";
        RenderScale = Plugin.Settings.Bind(
            section,
            "RenderScale",
            1f,
            new ConfigDescription(
                "How sharp the headset picture is; higher is sharper and costs frame rate.",
                new AcceptableValueRange<float>(0.5f, 2f)
            )
        );
        // Read before Bind: a value that left the list comes back from BepInEx as the list's first entry.
        string savedMsaa = ConfigMigration.SavedText(Plugin.Settings, section, "MSAA");
        Msaa = Plugin.Settings.Bind(
            section,
            "MSAA",
            2,
            new ConfigDescription(
                "Smooths edges with extra samples. Held at off while foveated rendering is on.",
                new AcceptableValueList<int>(1, 2, 4)
            )
        );
        // 4 was the default until 0.3.x: it cost 3 to 4 ms of a 42 ms frame over 2 where it was measured (#6).
        ConfigMigration.FromOldDefault(Msaa, 4);
        // 8 left the list (a quarter more GPU time than 4, #6): a saved 8 was a choice of the most, so it gets 4.
        if (
            savedMsaa != null
            && savedMsaa.Trim() == "8"
            && ConfigMigration.Once("Render.MSAA.8to4")
        )
            Msaa.Value = 4;
        // Render.GCBudgetMB is gone (#6): PeakXR never holds off or forces a collection, and Render.IncrementalGC below is
        // the only GC setting. The key and its migration marker leave the file.
        ConfigMigration.Removed(Plugin.Settings, "Migrations", "Render.GCBudgetMB.0toAuto");
        if (ConfigMigration.Removed(Plugin.Settings, section, "GCBudgetMB") != null)
            Plugin.Log.LogInfo(
                "[config] Render.GCBudgetMB is removed: PeakXR no longer paces the garbage collector; Render.IncrementalGC is the GC setting"
            );
        // The automatic render scale is gone (#305): Render.RenderScale is the player's own and nothing moves it. The
        // old OpenVR viewport and OpenXR adaptive keys leave the file; |= so every key is removed, no short-circuit.
        bool hadAutoScale = false;
        foreach (string key in RemovedAutoScaleKeys)
            hadAutoScale |= ConfigMigration.Removed(Plugin.Settings, section, key) != null;
        if (hadAutoScale)
            Plugin.Log.LogInfo(
                "[config] Render.DynamicResolution and Render.AdaptiveQuality (with their Min, Target and BlinkSeconds keys) are removed: nothing changes the render scale on its own; set Render.RenderScale (0.5 to 2) in the VR settings tab"
            );
        // Bound here for the settings tab and the file; PeakXR.Preloader reads it before the game starts. Read
        // before Bind, which would reset a hand-typed "off" to Auto, the list's first entry.
        string savedIncGc = ConfigMigration.SavedText(Plugin.Settings, section, "IncrementalGC");
        var incrementalGc = Plugin.Settings.Bind(
            section,
            "IncrementalGC",
            "Auto",
            new ConfigDescription(
                "Frees memory a bit every frame so no frame stalls. Auto restarts the game once; NoRestart waits a launch.",
                new AcceptableValueList<string>("Auto", "NoRestart", "Off")
            )
        );
        MigrateIncrementalGc(incrementalGc, savedIncGc);
        Antialiasing = Plugin.Settings.Bind(
            section,
            "Antialiasing",
            VRAntialiasing.FXAA,
            new ConfigDescription(
                "Smooths jagged edges in the headset; choose None if edges flicker or the picture looks wrong."
            )
        );
        FrameTimingLogSeconds = Plugin.Settings.Bind(
            section,
            "FrameTimingLogSeconds",
            10f,
            new ConfigDescription(
                "How often frame times go to the log for a performance report; 0 turns it off.",
                new AcceptableValueRange<float>(0f, 120f)
            )
        );
        AmbientOcclusion = Plugin.Settings.Bind(
            section,
            "AmbientOcclusion",
            false,
            new ConfigDescription(
                "Soft shading in corners and creases; costly in VR, as it is drawn once per eye."
            )
        );
        EdgeDetection = Plugin.Settings.Bind(
            section,
            "EdgeDetection",
            false,
            new ConfigDescription(
                "The game's outlined look; costs GPU time, as it is drawn once per eye."
            )
        );
        ShadowDistance = Plugin.Settings.Bind(
            section,
            "ShadowDistance",
            60f,
            new ConfigDescription(
                "How far away things still cast shadows; shorter saves GPU time.",
                new AcceptableValueRange<float>(0f, 200f)
            )
        );
        ShadowCascades = Plugin.Settings.Bind(
            section,
            "ShadowCascades",
            0,
            new ConfigDescription(
                "Shadow detail steps; fewer is faster, with blurrier shadows up close, and 0 keeps the game's.",
                new AcceptableValueRange<int>(0, 4)
            )
        );
        ShadowResolution = Plugin.Settings.Bind(
            section,
            "ShadowResolution",
            0,
            new ConfigDescription(
                "Sun shadow detail; smaller is faster, with softer, blockier shadow edges, and 0 keeps the game's.",
                new AcceptableValueList<int>(0, 512, 1024, 2048, 4096)
            )
        );
        ShadowSoftness = Plugin.Settings.Bind(
            section,
            "ShadowSoftness",
            0,
            new ConfigDescription(
                "Soft-shadow filtering from low to high; lower is faster, with harder edges, and 0 keeps the game's.",
                new AcceptableValueRange<int>(0, 3)
            )
        );
        ComfortSettings = Plugin.Settings.Bind(
            section,
            "ForceComfortSettings",
            true,
            new ConfigDescription(
                "In VR, turns on the game's reduced camera bobbing and photosensitive mode; restored when VR stops."
            )
        );

        LensFlare = Plugin.Settings.Bind(
            section,
            "LensFlare",
            false,
            new ConfigDescription(
                "Shows the sun's lens flare, which lands in a different place in each eye and strains them."
            )
        );

        SharedEyeCulling = Plugin.Settings.Bind(
            section,
            "SharedEyeCulling",
            true,
            new ConfigDescription(
                "Makes shadows, detail and lights match in both eyes; turn off only to compare."
            )
        );
        SteadyShadows = Plugin.Settings.Bind(
            section,
            "SteadyShadows",
            true,
            new ConfigDescription(
                "Stops a crawling pattern on lit ground as the sun turns; turn off only to compare."
            )
        );
        SharedShadowMap.Setting = Plugin.Settings.Bind(
            section,
            "SharedShadowMap",
            true,
            new ConfigDescription(
                "Draws the sun's shadows once for both eyes: a little faster, same picture; turn off only to compare."
            )
        );
        // Off was the default while #6's rig A/B was pending; it showed a gain with the same picture.
        ConfigMigration.FromOldDefault(SharedShadowMap.Setting, false);
        LeanPrepass.Setting = Plugin.Settings.Bind(
            section,
            "LeanPrepass",
            LeanPrepass.Mode.DepthOnly,
            new ConfigDescription(
                "A lighter pass before each eye's scene. DepthOnly is faster with the same look, NoPrepass faster still."
            )
        );
        // Off was the default while #6's rig A/B was pending; it showed a gain with the same picture.
        ConfigMigration.FromOldDefault(LeanPrepass.Setting, LeanPrepass.Mode.Off);
        IdlePasses.Bind(section);
        HiddenAreaMask.Bind(section);
        SharedEyeEffects.Bind(section);
        EyeLockedOverlays = Plugin.Settings.Bind(
            section,
            "EyeLockedOverlays",
            true,
            new ConfigDescription(
                "Draws storm, rain and status flashes once per eye so they look the same in both; off only to compare."
            )
        );
        NearSmokeFade = Plugin.Settings.Bind(
            section,
            "NearSmokeFade",
            true,
            new ConfigDescription(
                "Fades hazard smoke right at your eyes and shows a haze instead, so both eyes see the same."
            )
        );
        PerfLogSeconds = Plugin.Settings.Bind(
            section,
            "PerfLogSeconds",
            1f,
            new ConfigDescription(
                "How often a line on where each frame's time goes is written to the log; 0 turns it off.",
                new AcceptableValueRange<float>(0f, 60f)
            )
        );
        Foveation = Plugin.Settings.Bind(
            section,
            "Foveation",
            0.5f,
            new ConfigDescription(
                "Draws the edges of your view in less detail to save GPU time. Turning it on needs a restart.",
                new AcceptableValueRange<float>(0f, 1f)
            )
        );
        FoveationEyeTracked = Plugin.Settings.Bind(
            section,
            "FoveationEyeTracked",
            true,
            new ConfigDescription(
                "On headsets with eye tracking, keeps the sharp area where you look."
            )
        );

        RenderPatches.Resolve();
        EyeCulling.Resolve();
        Patch(typeof(RenderPatches.RenderScaleApply));
        Patch(typeof(RenderPatches.FpsCapApply));
        Patch(typeof(RenderPatches.VSyncApply));
        Patch(typeof(RenderPatches.ShadowDistanceApply));
        Patch(typeof(RenderPatches.VolumeEnable));
        Patch(typeof(RenderPatches.LimitFrameRateStart));
        Patch(typeof(RenderPatches.PostHandlerLateUpdate));
        Patch(typeof(RenderPatches.DisableIfPhotosensitiveStart));
        Patch(typeof(RenderPatches.DitherSameInBothEyes));
        Patch(typeof(RenderPatches.ControllerSwapKeepsPose));
        // Optional: a URP signature change costs steady shadows, not the rest of render.fixes.
        try
        {
            Patch(typeof(RenderPatches.XRShadowCull));
            Patch(typeof(RenderPatches.SunShadowAnchor));
        }
        catch (System.Exception e)
        {
            Plugin.Log.LogWarning(
                $"[render.fixes] steady shadows off: {e.GetType().Name}: {e.Message}; the sun's shadows are vanilla"
            );
        }
        SharedShadowMap.Install(Patch);
        bool selfTest =
            System.Array.IndexOf(
                System.Environment.GetCommandLineArgs(),
                Sandbox.SelfTestFeature.LaunchFlag
            ) >= 0;
        LeanPrepass.Install(Patch, selfTest);
        IdlePasses.Install(Patch);
        // Record-only bookkeeping for vr.278/vr.470 that runs every frame: self-test launches only.
        if (selfTest)
        {
            Patch(typeof(RenderPatches.DitherRecord));
            Patch(typeof(RenderPatches.EyeShadowCascades));
            FrameCensus.Install(Patch);
        }
        Patch(typeof(RenderPatches.ScoutmasterGrain));
        Patch(typeof(RenderPatches.HazardSmokeStarts));
        Patch(typeof(RenderPatches.EffectSpawns));
        var go = new GameObject("PeakXR.RenderFixes") { hideFlags = HideFlags.HideAndDontSave };
        Object.DontDestroyOnLoad(go);
        go.AddComponent<RenderDriver>();
        go.AddComponent<SmokeNearFade>();
        go.AddComponent<SharedEyeEffects>();
        go.AddComponent<FoveationDriver>();
    }

    /// <summary>A hand-typed value read as the preloader reads it (<see cref="IncrementalGc.Choice"/>): case and off
    /// words fixed, and an unknown value saved as Off, the choice that never adds the line or restarts.</summary>
    private static void MigrateIncrementalGc(ConfigEntry<string> entry, string saved)
    {
        if (saved == null)
            return;
        string choice = IncrementalGc.Choice(saved);
        if (choice == null)
        {
            choice = "Off";
            Plugin.Log.LogWarning(
                $"[config] Render.IncrementalGC: saved value '{saved}' is not Auto, NoRestart or Off; set to Off"
            );
        }
        else if (choice != saved.Trim())
            Plugin.Log.LogInfo($"[config] Render.IncrementalGC: saved {saved} read as {choice}");
        if (entry.Value != choice)
            entry.Value = choice;
    }
}
