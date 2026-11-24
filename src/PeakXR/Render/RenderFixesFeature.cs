using BepInEx.Configuration;
using PeakXR.Core;
using PeakXR.Framework;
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
/// photosensitive mode (half shake, dimmer flashes) is on. Quality and pacing: linear upscaling instead of STP
/// (temporal, needs TAA), no TAA, MSAA and render scale from our settings, a dynamic
/// <c>XRSettings.renderViewportScale</c> on OpenVR and an adaptive render scale on OpenXR, frame-time logging and a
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
/// Foveated rendering is on by default (<c>Render.Foveation</c> 0.5) where the graphics API and runtime allow it: see
/// <see cref="FoveationDriver"/>.
/// </summary>
public sealed class RenderFixesFeature : Feature
{
    internal static ConfigEntry<float> RenderScale;
    internal static ConfigEntry<int> Msaa;
    internal static ConfigEntry<string> GcBudgetMb;
    internal static ConfigEntry<VRAntialiasing> Antialiasing;
    internal static ConfigEntry<bool> DynamicResolution;
    internal static ConfigEntry<float> DynamicResolutionMin;
    internal static ConfigEntry<bool> AdaptiveQuality;
    internal static ConfigEntry<float> AdaptiveQualityMin;
    internal static ConfigEntry<float> AdaptiveQualityTarget;
    internal static ConfigEntry<float> AdaptiveQualityBlinkSeconds;
    internal static ConfigEntry<float> FrameTimingLogSeconds;
    internal static ConfigEntry<bool> AmbientOcclusion;
    internal static ConfigEntry<bool> EdgeDetection;
    internal static ConfigEntry<float> ShadowDistance;
    internal static ConfigEntry<bool> SteadyShadows;
    internal static ConfigEntry<bool> ComfortSettings;
    internal static ConfigEntry<bool> LensFlare;
    internal static ConfigEntry<bool> SharedEyeCulling;
    internal static ConfigEntry<bool> EyeLockedOverlays;
    internal static ConfigEntry<bool> NearSmokeFade;
    internal static ConfigEntry<float> PerfLogSeconds;
    internal static ConfigEntry<float> Foveation;
    internal static ConfigEntry<bool> FoveationEyeTracked;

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
                "Eye buffer resolution multiplier in VR (on top of SteamVR's own resolution setting). Changing it "
                    + "reallocates the eye buffers, so it is applied once, not per frame.",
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
                "Hardware anti-aliasing samples on the eye buffers in VR. 2 with the FXAA below is the default: 4 "
                    + "smooths edges a little more for about a tenth of the GPU's frame, 1 is the cheapest. Has no "
                    + "effect while the game's renderer is in Deferred mode (URP cannot use MSAA there, so it is "
                    + "forced to 1); then Antialiasing below is what smooths edges. The log line "
                    + "'[render.fixes] Applied' shows the effective count.",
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
        // Read before Bind: a value off the list comes back from BepInEx as Auto, the list's first entry.
        string savedGc = ConfigMigration.SavedText(Plugin.Settings, section, "GCBudgetMB");
        GcBudgetMb = Plugin.Settings.Bind(
            section,
            "GCBudgetMB",
            "Auto",
            new ConfigDescription(
                "The game frees unused memory in one go, and each time one frame stalls (about once a minute). "
                    + "Auto holds that back in VR until nobody can see the stall (a black or loading screen, a "
                    + "menu, a cutscene), and otherwise until a ceiling set by the machine's memory: 256 MB with 12 "
                    + "or 16 GB, 512 MB with 24 GB or more. With 8 GB or less, or when the game runs with "
                    + "incremental collection, Auto leaves the game's own timing. The game uses up to the ceiling "
                    + "more memory. A number is a fixed ceiling in megabytes; 0 leaves the game's own timing.",
                new AcceptableValueList<string>("Auto", "0", "128", "256", "512", "1024")
            )
        );
        MigrateGcBudget(savedGc);
        // Bound here for the settings tab and the file; PeakXR.Preloader reads it before the game starts. Read
        // before Bind, which would reset a hand-typed "off" to Auto, the list's first entry.
        string savedIncGc = ConfigMigration.SavedText(Plugin.Settings, section, "IncrementalGC");
        var incrementalGc = Plugin.Settings.Bind(
            section,
            "IncrementalGC",
            "Auto",
            new ConfigDescription(
                "Unity's incremental collector frees memory a little every frame, so no frame stalls for it. The "
                    + "game ships with it off, and it can only be switched on before the game starts. Auto adds the "
                    + "line gc-max-time-slice=3 to PEAK_Data/boot.config and, the one time it does, starts the "
                    + "game again right away so it applies at once (also after a game update or a Steam file "
                    + "check removed the line). NoRestart adds the line only; it applies from the next launch. Off "
                    + "removes that line again and changes nothing else; the launch option -gc-max-time-slice 3 "
                    + "then gives the same without a file change. Read when the game starts, in VR launches only "
                    + "(Off also in flat ones).",
                new AcceptableValueList<string>("Auto", "NoRestart", "Off")
            )
        );
        MigrateIncrementalGc(incrementalGc, savedIncGc);
        Antialiasing = Plugin.Settings.Bind(
            section,
            "Antialiasing",
            VRAntialiasing.FXAA,
            new ConfigDescription(
                "Post-process anti-aliasing on the headset camera, replacing the game's TAA (temporal smearing and "
                    + "it blocks dynamic resolution in XR). Choose None if edges flicker or the image looks wrong."
            )
        );
        DynamicResolution = Plugin.Settings.Bind(
            section,
            "DynamicResolution",
            true,
            new ConfigDescription(
                "Lower the rendered part of the eye buffers when the GPU misses the headset's frame time, and raise "
                    + "it again slowly when there is headroom (XRSettings.renderViewportScale). OpenVR only: under OpenXR it stays off, "
                    + "because the runtime would show the unscaled frame; AdaptiveQuality does this job there."
            )
        );
        DynamicResolutionMin = Plugin.Settings.Bind(
            section,
            "DynamicResolutionMin",
            0.7f,
            new ConfigDescription(
                "Lowest viewport scale dynamic resolution may use.",
                new AcceptableValueRange<float>(0.5f, 1f)
            )
        );
        AdaptiveQuality = Plugin.Settings.Bind(
            section,
            "AdaptiveQuality",
            true,
            new ConfigDescription(
                "OpenXR: lower the render scale when the GPU keeps missing the headset's frame time, and raise it again "
                    + "after a long spell with room to spare. A change reallocates the eye buffers, so it waits for the "
                    + "next fade to black (a segment change, a death, a recenter) or a scene load, or for a lower scale behind "
                    + "a short blink after AdaptiveQualityBlinkSeconds; you get a notice when it lands. The lowered scale stays across scenes and VR restarts until there is room to raise it or you change RenderScale. Nothing changes while the headset reports no refresh rate of its own."
            )
        );
        AdaptiveQualityMin = Plugin.Settings.Bind(
            section,
            "AdaptiveQualityMin",
            0.7f,
            new ConfigDescription(
                "Lowest fraction of RenderScale adaptive quality may drop to.",
                new AcceptableValueRange<float>(0.5f, 1f)
            )
        );
        AdaptiveQualityTarget = Plugin.Settings.Bind(
            section,
            "AdaptiveQualityTarget",
            0.85f,
            new ConfigDescription(
                "Share of the headset's frame time the GPU may use before adaptive quality steps down. Lower keeps "
                    + "more headroom for busy moments; higher keeps more detail.",
                new AcceptableValueRange<float>(0.6f, 0.95f)
            )
        );
        AdaptiveQualityBlinkSeconds = Plugin.Settings.Bind(
            section,
            "AdaptiveQualityBlinkSeconds",
            15f,
            new ConfigDescription(
                "When adaptive quality wants a lower render scale and no fade to black comes within this many seconds, "
                    + "a short blink (a quick fade to black and back) applies it, so a slow GPU does not stay at half the "
                    + "frame rate until the next segment. 0 waits for a natural fade.",
                new AcceptableValueRange<float>(0f, 120f)
            )
        );
        FrameTimingLogSeconds = Plugin.Settings.Bind(
            section,
            "FrameTimingLogSeconds",
            10f,
            new ConfigDescription(
                "In VR, write frame-time percentiles, GPU time and dropped frames to the log this often (seconds). "
                    + "0 turns the log line off.",
                new AcceptableValueRange<float>(0f, 120f)
            )
        );
        AmbientOcclusion = Plugin.Settings.Bind(
            section,
            "AmbientOcclusion",
            false,
            new ConfigDescription(
                "Keep the game's HBAO ambient occlusion in VR. Off by default: it is screen-space and runs once per "
                    + "eye, roughly doubling its cost, and its halo differs between the eyes at depth edges."
            )
        );
        EdgeDetection = Plugin.Settings.Bind(
            section,
            "EdgeDetection",
            false,
            new ConfigDescription(
                "Keep the game's outline (edge detection) pass in VR. Off by default: it runs full screen once per "
                    + "eye. It works per eye in MultiPass; turn it on for the game's outlined look."
            )
        );
        ShadowDistance = Plugin.Settings.Bind(
            section,
            "ShadowDistance",
            60f,
            new ConfigDescription(
                "Furthest distance (m) that casts shadows in VR, capping the game's Shadow Distance setting (150 m on "
                    + "Medium). Shadow maps render once per eye, so a shorter distance saves GPU time.",
                new AcceptableValueRange<float>(0f, 200f)
            )
        );
        ComfortSettings = Plugin.Settings.Bind(
            section,
            "ForceComfortSettings",
            true,
            new ConfigDescription(
                "While in VR, turn on the game's 'Reduce Camera Bobbing' and photosensitive mode (halved shake, "
                    + "softer screen flashes). Your saved game settings are restored when VR stops."
            )
        );

        LensFlare = Plugin.Settings.Bind(
            section,
            "LensFlare",
            false,
            new ConfigDescription(
                "Keep the sun's lens flare in VR. Off by default: a lens flare is a camera artifact eyes do not see, and "
                    + "URP draws it from the mono camera in each MultiPass eye, so it lands in a different place per eye "
                    + "or in one eye only, which strains the eyes. The sun itself still shines in the sky."
            )
        );

        SharedEyeCulling = Plugin.Settings.Bind(
            section,
            "SharedEyeCulling",
            true,
            new ConfigDescription(
                "Cull both eyes with one frustum that holds them both, so shadows, level of detail and lights are the "
                    + "same in each eye. The eyes are drawn in two passes (MultiPass), and culled one by one each eye fits "
                    + "the sun's shadow cascades to itself, so shadow edges and detail differ between the eyes. Turn off "
                    + "only to compare."
            )
        );
        SteadyShadows = Plugin.Settings.Bind(
            section,
            "SteadyShadows",
            true,
            new ConfigDescription(
                "Line the sun's shadow map up with a point near your head instead of the world's origin, so the "
                    + "turning sun does not drag a crawling pattern over lit ground. Turn off only to compare."
            )
        );
        EyeLockedOverlays = Plugin.Settings.Bind(
            section,
            "EyeLockedOverlays",
            true,
            new ConfigDescription(
                "Draw head-locked effects (storm, rain, status flashes) once per eye so their pattern has no stereo "
                    + "offset. Turn off only to compare."
            )
        );
        NearSmokeFade = Plugin.Settings.Bind(
            section,
            "NearSmokeFade",
            true,
            new ConfigDescription(
                "Fade big sheets of hazard smoke (poison, spores, gas) within about a metre of your eyes and show a "
                    + "haze instead. A flat sheet that close looks different in each eye. Campfire and flare smoke stay "
                    + "as they are. Only your own view changes."
            )
        );
        PerfLogSeconds = Plugin.Settings.Bind(
            section,
            "PerfLogSeconds",
            1f,
            new ConfigDescription(
                "In VR, write a line this often (seconds) that shows where each frame's time goes: frame rate, main "
                    + "thread work and waits, render thread, GPU and compositor times, draw calls, frame cap and VSync. "
                    + "Send it with a performance report. 0 turns it off.",
                new AcceptableValueRange<float>(0f, 60f)
            )
        );
        Foveation = Plugin.Settings.Bind(
            section,
            "Foveation",
            0.5f,
            new ConfigDescription(
                "Foveated rendering in VR: draws the edges of each eye at a lower shading rate to save GPU time. 0 is "
                    + "off, 0.5 the default, 1 the strongest. Needs "
                    + "Direct3D12 or Vulkan (not Direct3D11), an RTX 20 / RX 6000 or newer GPU and the OpenXR runtime. "
                    + "Turning it on from 0 takes effect after a game restart; other changes apply at once. The log line "
                    + "'[render.fixes] foveation' says whether it runs and why not.",
                new AcceptableValueRange<float>(0f, 1f)
            )
        );
        FoveationEyeTracked = Plugin.Settings.Bind(
            section,
            "FoveationEyeTracked",
            true,
            new ConfigDescription(
                "On headsets with eye tracking (Steam Frame), keep the sharp area where you look. Only acts when "
                    + "Foveation is above 0, the game runs on Vulkan (-force-vulkan) and the runtime offers eye-tracked "
                    + "foveation; otherwise the sharp area stays in the middle."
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
        // Record-only bookkeeping for vr.278/vr.470 that runs every frame: self-test launches only.
        if (
            System.Array.IndexOf(
                System.Environment.GetCommandLineArgs(),
                Sandbox.SelfTestFeature.LaunchFlag
            ) >= 0
        )
        {
            Patch(typeof(RenderPatches.DitherRecord));
            Patch(typeof(RenderPatches.EyeShadowCascades));
        }
        Patch(typeof(RenderPatches.ScoutmasterGrain));
        Patch(typeof(RenderPatches.HazardSmokeStarts));
        // Optional: without them a scene load or a segment swap would run with the collector off, so pacing stops.
        try
        {
            Patch(typeof(RenderPatches.GcSceneLoad));
            Patch(typeof(RenderPatches.GcSegmentActivate));
        }
        catch (System.Exception e)
        {
            GcPacing.Stop($"a scene-load hook is missing ({e.GetType().Name}: {e.Message})");
        }

        var go = new GameObject("PeakXR.RenderFixes") { hideFlags = HideFlags.HideAndDontSave };
        Object.DontDestroyOnLoad(go);
        go.AddComponent<RenderDriver>();
        go.AddComponent<SmokeNearFade>();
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

    /// <summary>The setting was free text until it became a list: a saved value moves to its nearest choice.</summary>
    private static void MigrateGcBudget(string saved)
    {
        // Auto took over from 0 as the default (#6): a saved 0 was that default, written by every earlier run. Once
        // comes first, so a 0 chosen later is kept.
        bool firstAuto = ConfigMigration.Once("Render.GCBudgetMB.0toAuto");
        if (saved == null)
            return;
        string choice;
        if (firstAuto && saved.Trim() == "0")
        {
            choice = "Auto";
            Plugin.Log.LogInfo("[config] Render.GCBudgetMB: old default 0 moved to Auto");
        }
        else
        {
            choice = GcPacer.Choice(saved, out bool readable);
            if (!readable)
                Plugin.Log.LogWarning(
                    $"[config] Render.GCBudgetMB: saved value '{saved}' is not Auto, off or a number; set to Auto"
                );
            else if (choice != saved.Trim())
                Plugin.Log.LogInfo($"[config] Render.GCBudgetMB: saved {saved} moved to {choice}");
        }
        if (GcBudgetMb.Value != choice)
            GcBudgetMb.Value = choice;
    }
}
