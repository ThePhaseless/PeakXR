using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Locomotion;
using PeakXR.UI.Common;
using PeakXR.UI.Guide;
using PeakXR.UI.Menu;
using PeakXR.UI.Settings;
using PeakXR.VR;
using PeakXR.XR;
using Photon.Pun;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zorro.Core;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>
/// The <c>-peakxr-selftest</c> script. Each step runs under <see cref="Guard"/> with its own timeout, so a step
/// that throws or hangs is logged FAIL and the script moves on; errors and exceptions the game logs meanwhile
/// are attributed to the running step, and PeakXR's own errors fail it. Results go to
/// <c>BepInEx/PeakXR-selftest.log</c>, JPEG screenshots and their <c>shots.jsonl</c> manifest to
/// <c>BepInEx/PeakXR-selftest/</c> (SelfTestRunner.Shots.cs). Correctness matters more than frame cost here: it
/// runs once, unattended.
/// </summary>
internal sealed partial class SelfTestRunner : MonoBehaviour
{
    const int RowSize = 8;

    // A hung run's backstop, past a full VR run (about 128 min on 2026-12-02, plus about 9 min of the dummy block,
    // whose step budgets sum to about 32 min when its steps time out).
    const float ScriptMinutes = 170f;
    const float HoldMinutes = 20f;

    // One name fragment per category to give to the hand and use: food, tools, rope, lights, launchers.
    static readonly string[] UseItems =
    {
        "Granola",
        "Apple",
        "Compass",
        "Pirate Compass",
        "Binoculars",
        "RopeSpool",
        "Lantern",
        "Flare",
        "Torch",
        "RopeShooter",
        "ChainShooter",
    };

    static readonly float[] Times = { 6f, 12f, 21f };

    readonly SelfTestReport report = new();
    readonly List<GameObject> spawned = new();
    readonly List<MobEntry> mobs = new();
    string shotDir;
    string logPath;
    bool stepOk;
    string stepNote;

    /// <summary>The step's first failure; it leads the recorded note, so a success note written earlier cannot hide it.</summary>
    string failNote;

    /// <summary>Set by a step that cannot run because the level lacks what it needs; recorded as SKIP, not FAIL.</summary>
    string stepSkip;

    /// <summary>SKIP as could not set up: the step applies but its fixture could not be arranged (see also SetupFailed,
    /// which FAILs offline).</summary>
    void SetupSkip(string why) => stepSkip = SelfTestReport.CouldNotSetUp(why);

    /// <summary>Set with <see cref="stepSkip"/> by a stance step that ran most of its parts before one could not:
    /// its whole-step judges still run, and a failure there wins over the skip.</summary>
    bool stepSkipJudged;

    bool finished;

    /// <summary>Puts back the player's settings that <see cref="PinScriptedInput"/> changed for the run.</summary>
    Action runRestore;

    static float Now => Time.realtimeSinceStartup;

    // Offline only: the script never drives a character in an online room.
    static bool Ready =>
        !LoadingScreenHandler.loading
        && Character.localCharacter != null
        && PhotonNetwork.InRoom
        && PhotonNetwork.OfflineMode;

    void Awake()
    {
        Application.logMessageReceived += OnLog;
        PatchGuard.Caught += OnGuarded;
        BepInEx.Logging.Logger.Listeners.Add(bootstrapTail);
        BepInEx.Logging.Logger.Listeners.Add(modLog);
        XRInput.XRInputSampler.AfterSample += AimScriptedHands;
    }

    void OnDestroy()
    {
        VR.VRInput.TestOverride = null;
        ClosePulseLog();
        SandboxActions.Forced = false;
        SelfTestEndGamePatch.Hold = false;
        SelfTestCampfirePatch.Hold = false;
        SelfTestStartGamePatch.Stub = false;
        SelfTestInputPatch.HoldPrimary = false;
        SelfTestInputPatch.BlockUse = false;
        LocomotionInput.BodyFollows = true;
        Avatar.ItemHoldInfo.LogDrawnPlanes = false;
        SelfTestInputPatch.DropOnce = false;
        Interact.Binoculars.BinocularsConfig.ForceHold = false;
        StopCoverage();
        RestoreScriptedInput();
        Application.logMessageReceived -= OnLog;
        PatchGuard.Caught -= OnGuarded;
        BepInEx.Logging.Logger.Listeners.Remove(bootstrapTail);
        BepInEx.Logging.Logger.Listeners.Remove(modLog);
        XRInput.XRInputSampler.AfterSample -= AimScriptedHands;
        DisposeShots();
    }

    void Start()
    {
        StartCoroutine(ReadProfileAtStart());
        if (MpDirectory != null)
        {
            StartMp();
            return;
        }
        shotDir = Path.Combine(Paths.BepInExRootPath, "PeakXR-selftest");
        logPath = Path.Combine(Paths.BepInExRootPath, "PeakXR-selftest.log");
        try
        {
            Directory.CreateDirectory(shotDir);
            foreach (
                var pattern in new[]
                {
                    "*.png",
                    "*.jpg",
                    PulseLog,
                    ElbowCsv,
                    ShotManifest.SinglePlayer,
                }
            )
            foreach (var old in Directory.GetFiles(shotDir, pattern))
                File.Delete(old);
            // The step films of an earlier run (-peakxr-film), so tools/film.sh never encodes a stale one.
            foreach (var old in Directory.GetDirectories(shotDir, "film-*"))
                Directory.Delete(old, true);
            File.WriteAllText(logPath, Header() + "\n");
        }
        catch (Exception e)
        {
            Plugin.Log.LogError(UserPath.Redact($"[selftest] cannot prepare output: {e.Message}"));
        }
        Plugin.Log.LogInfo(UserPath.Redact($"[selftest] started, results in {logPath}"));
        if (SelfTestFeature.OnlySpec is { } only)
        {
            // A filter that cannot match fails now, not after a two-hour run.
            if (!StepFilter.TryParse(only, out var parsed, out var bad))
            {
                Abort($"{SelfTestFeature.OnlyFlag}: {bad}");
                return;
            }
            var none = parsed.MatchingNothing(SelfTestIds.Known, SelfTestIds.DynamicPrefixes);
            if (none.Length > 0)
            {
                Abort(
                    $"{SelfTestFeature.OnlyFlag}: matches no step: {string.Join(", ", none)} (filter '{only}')"
                );
                return;
            }
            // A launch that Auto started flat runs no VR-only step and would end green on the setup alone.
            if (!VRRun && !VRSession.CompatProbe && FirstVROnly(parsed) is { } vrOnly)
            {
                Abort(
                    $"{SelfTestFeature.OnlyFlag}: filter names VR steps ({vrOnly}) but this launch started flat (start {VRSession.Start}); start SteamVR first or add -peakxr-openxr"
                );
                return;
            }
            filter = parsed;
            Plugin.Log.LogInfo(
                $"[selftest] only {string.Join(", ", parsed.Patterns)}, setup still runs"
            );
        }
        if (SelfTestFeature.HeldScaleSpec is { } heldSpec)
        {
            if (!SelfTestHeldScale.TryParse(heldSpec, out float scale, out var bad))
            {
                Abort($"{SelfTestFeature.HeldScaleFlag}: {bad}");
                return;
            }
            heldScale = scale;
        }
        if (!ParseFilm())
            return;
        // The boot splash is over before the script's first step: vr.05c watches it from here.
        if (VRRun && !Filtered("vr.05c-splash"))
            StartSplashWatch();
        StartCoroutine(
            Guard(
                Script(),
                Now + ScriptMinutes * 60f,
                e => Abort(e == null ? "timeout" : e.ToString())
            )
        );
    }

    // ---------------------------------------------------------------- script

    IEnumerator Script()
    {
        PinScriptedInput();
        StartCoverage();
        bool hold = SelfTestFeature.Hold;
        // Hold mode keeps the real controllers; otherwise idle hands stay in view until a hand step drives them.
        if (VRRun && !hold)
            VR.VRInput.TestOverride = IdleHands;
        yield return Run("00-title", 180f, Title());
        if (FlatRun)
            yield return Run("00b-flat-vanilla", 10f, FlatVanillaCheck());
        else if (VRSession.CompatProbe)
            Skip("00b-flat-vanilla", CompatFlatSkip);
        if (VRRun)
            yield return Run("vr.00-session", 60f, Session());
        yield return VRStep("vr.01-rig", 20f, RigCheck());
        yield return VRStep("vr.05c-splash", 2f, SplashCheck());
        // Past their own wait for the title's buttons (TitleButtonsSeconds), twice when they answer the popup first.
        yield return VRStep("vr.02-title-stage", 60f, TitleStageCheck());
        yield return VRStep("vr.02c-title-drawn", 65f, TitleDrawnCheck());
        yield return EyeStep("vr.02d-title-paper", 90f, TitlePaperCheck());
        yield return VRStep("vr.134-title-credits", 45f, TitleCreditsCheck());
        yield return VRStep("vr.137-beam-on-panel", 70f, BeamOnPanelCheck());
        yield return VRStep("vr.137b-controller-look", 70f, ControllerLookCheck());
        // vr.138's poke-wait clause sets EnteringRoom; a timed-out step skips its finally.
        bool entering = Peak.Network.NetworkingUtilities.EnteringRoom;
        yield return VRStep("vr.138-title-touch", 90f, TitleTouchCheck());
        Peak.Network.NetworkingUtilities.EnteringRoom = entering;
        yield return VRStep("vr.341-title-recenter", 45f, TitleRuntimeRecenterCheck());
        yield return VRStep("vr.342-title-step-away", 60f, TitleStepAwayCheck());
        yield return VRStep("vr.343-title-floor", 45f, TitleFloorCheck());
        if (!hold)
            yield return TutorialSteps();
        yield return Run("01-airport", 180f, Airport());
        if (!Ready)
        {
            Finish();
            yield break;
        }
        if (FlatRun)
            yield return Run("01d-flat-idle", 10f, FlatIdleCheck());
        else if (VRSession.CompatProbe)
            Skip("01d-flat-idle", CompatFlatSkip);
        SandboxActions.SetGodMode(true);
        yield return VRStep("vr.03-canvases", 20f, CanvasCheck());
        yield return VRStep("vr.666-airport-rope-first", 40f, WallRope());
        yield return Run("01b-item-room-props", 15f, RoomPropsCheck());
        EndRoomProps();
        yield return Run("01c-item-room-layout", 120f, RoomLayoutCheck());
        // #220: the start orbs by hand, in the room 01c built (or its own in a filtered run); scripted hands only.
        if (VRRun && !hold)
            yield return ScreenHandStep("vr.617-touch-orbs", 90f, OrbPressStep());
        yield return EndRoomLayout();
        // Early, so a filtered run ends in the airport; the real controllers stand in for the scripted hands here.
        // Not in hold mode: a person holding the controllers would fail its rest check.
        if (!hold)
            yield return VRStep("vr.505-controller-sampling", 600f, ControllerSamplingCheck());
        // #423: the drawn hand against the real aim ray; drives like vr.505, so not in hold mode either.
        if (!hold)
            yield return VRStep("vr.505b-drawn-hand-aim", 180f, DrawnHandAimCheck());
        yield return VRStep(
            "vr.506-perf-ab-airport",
            900f + PerfLongSeconds(),
            PerfSweepStep(PerfAirportId, "airport", true)
        );

        if (!hold)
        {
            yield return Run("02-settings-vr", 45f, SettingsVR());
            ClosePause();
            yield return VRStep("vr.04-settings-panel", 70f, SettingsPanel());
            ClosePause();
            yield return VRStep("vr.222-menu-backplate", 45f, MenuSizeCheck());
            ClosePause();
            yield return VRStep("vr.651-restart-note", 70f, RestartNoteStep());
            ClosePause();
            yield return VRStep("vr.266-menu-plate-masks", 30f, PlateMaskCheck());
            ClosePause();
            yield return VRStep("vr.224-quit-confirm", 20f, QuitConfirmCheck());
            ClosePause();
            yield return VRStep("vr.223-vr-tab-layout", 60f, VRTabLayoutCheck());
            // Its shots hold the hands aside (HandsAside), also on a failed or timed-out step.
            if (VRRun)
                EndHands();
            ClosePause();
            yield return VRStep("vr.176-slider-decimals", 30f, SliderDecimalsCheck());
            ClosePause();
            // Their shots hold the hands aside (HandsAside), also on a failed or timed-out step.
            yield return VRStep("vr.660-settings-nav", 90f, SettingsNavStep());
            if (VRRun)
                EndHands();
            ClosePause();
            yield return VRStep("vr.661-settings-advanced", 30f, SettingsAdvancedStep());
            if (VRRun)
                EndHands();
            ClosePause();
            yield return VRStep("vr.662-settings-setup", 40f, SettingsSetupStep());
            // A timed-out or thrown step skips its own restore.
            SetupRestore();
            if (VRRun)
                EndHands();
            ClosePause();
            yield return VRStep("vr.664-belt-sliders", 120f, BeltSlidersStep());
            SetupRestore();
            if (VRRun)
                EndHands();
            ClosePause();
            yield return VRStep("vr.680-settings-tabs", 150f, SettingsTabsStep());
            SetupRestore();
            GuideRows.ComfortFirst = false;
            if (VRRun)
                EndHands();
            ClosePause();
            yield return VRStep("vr.681-settings-restore", 40f, SettingsRestoreStep());
            yield return VRBackOn();
            if (VRRun)
                EndHands();
            ClosePause();
            yield return AirportScreenSteps();
        }

        if (!hold)
            yield return Items();

        StartLoadWatch();
        yield return Run("04-beach", 300f, Level());
        yield return VRStep("vr.05-loading-space", 5f, LoadingCheck());
        yield return VRStep("vr.561-beach-wakeup", 35f, BeachWakeupCheck());
        if (Ready)
        {
            yield return VRStep("vr.05b-loading-looks", 120f, LoadingLooksCheck());
            if (!hold)
                yield return VRStep("vr.341b-loading-recenter", 45f, LoadingRecenterCheck());
        }
        if (Ready && Singleton<MapHandler>.Instance != null)
        {
            if (VRSession.Active && VRRig.Instance != null && VRRig.Instance.Head != null)
                levelFacing = Flat(VRRig.Instance.Head.forward);
            SandboxActions.SetGodMode(true);
            if (!VRSession.Active)
                yield return Run("vr.390-walk-legs-flat", 15f, WalkLegsFlatStep());
            yield return VRStep("vr.06-features", 15f, FeaturesCheck());
            // On the beach, not in the airport hall: the menu 4.2 world units out is several metres across, and the hall's
            // walls and roof pulled it to 1.0-3.1 (rel runs).
            yield return VRStep("vr.222b-menu-far-scale", 20f, MenuFarScaleStep());
            ClosePause();
            yield return VRStep("vr.231-frame-budget", 15f, FrameBudgetCheck());
            yield return VRStep("vr.277-shared-eye-culling", 5f, SharedCullingCheck());
            yield return VRStep("vr.278-eye-dither", 5f, EyeDitherCheck());
            yield return VRStep("vr.470-eye-shadow-cascades", 5f, EyeShadowCheck());
            yield return VRStep("vr.474-frame-census", 20f, FrameCensusStep());
            if (!hold)
            {
                yield return EyeStep("vr.472-shared-shadow-map", 50f, SharedShadowMapStep());
                yield return EyeStep("vr.473-lean-prepass", 60f, LeanPrepassStep());
                yield return EyeStep("vr.476-idle-passes", 50f, IdlePassesStep());
                yield return EyeStep("vr.477-hidden-area", 60f, HiddenAreaStep());
                yield return EyeStep("vr.480-eye-overlays", 70f, EyeOverlaysStep());
                yield return EyeStep("vr.481-eye-mono-diff", 65f, EyeMonoDiffStep());
                yield return EyeStep("vr.482-eye-effects", 140f, EyeEffectsStep());
                yield return VRStep("vr.483-eye-state", 30f, EyeStateStep());
                yield return EyeStep("vr.485-eye-noise", 90f, EyeNoiseStep());
                yield return EyeStep("vr.486-ball-stripes", 60f, BallStripesStep());
                yield return EyeStep("vr.487-even-paper", 60f, EvenPaperStep());
                yield return EyeStep("vr.611-post-effects-off", 80f, PostFxOffStep());
            }
            yield return VRStep("vr.471-fallback-exclusive", 8f, FallbackExclusiveCheck());
            yield return VRStep("vr.530-foveation-state", 10f, FoveationStateCheck());
            if (!hold)
                yield return EyeStep("vr.531-foveation-picture", 60f, FoveationPictureStep());
            yield return VRStep("vr.663-msaa-lock", 40f, MsaaLockStep());
            // A timed-out or thrown step skips its own end: the live machine and the saved MSAA come back here.
            MsaaLockRestore();
            if (VRRun)
                EndHands();
            ClosePause();
            yield return VRStep("vr.279-perf-line", 65f, PerfProbeCheck());
            yield return VRStep(
                "vr.507-perf-ab-beach",
                2400f + PerfLongSeconds(),
                PerfSweepStep(PerfBeachId, "beach", false)
            );
            yield return EyeStep("vr.508-shadow-shimmer", 240f, ShadowShimmerStep());
            // #436: the amulet glow (and a statue, where the level has one) read in both eyes; chosen by name only.
            yield return EyeStep("vr.508b-amulet-glow-shimmer", 300f, AmuletGlowStep());
            yield return Run("04b-bug-report", 35f, BugReportCheck());
            if (FlatRun)
            {
                yield return Run("04c-flat-pack-wheel", 30f, FlatPackWheelStep());
                // A timed-out step leaves the wheel open with interact held: closed first, so no Choose runs.
                Safe("04c.despawn", EndFlatPackWheel);
            }
            else if (VRSession.CompatProbe)
                Skip("04c-flat-pack-wheel", CompatFlatSkip);
            yield return VRStep("vr.08-arm-reach", 15f, ArmReachCheck());
            yield return VRStep("vr.08b-hand-scale", 15f, HandScaleCheck());
            yield return VRStep("vr.281-finger-limits", 15f, FingerLimitsCheck(skeletal: false));
            yield return VRStep("vr.282-finger-skeletal", 20f, FingerLimitsCheck(skeletal: true));
            yield return VRStep("vr.09-belt-view", 10f, BeltViewCheck());
            yield return VRStep("vr.600-pose-ride", 15f, PoseRideCheck());
            yield return VRStep("vr.632-eye-gaze", 60f, EyeGazeCheck());
            yield return VRStep("vr.33-ragdoll-arms", 20f, RagdollArmsCheck());
            yield return VRStep("vr.247-own-head-mirror", 10f, OwnHeadCheck());
            if (hold)
            {
                Finish();
                yield break;
            }
            // Flat too (-peakxr-novr): the own head stays the game's.
            yield return Run("vr.274-own-head-hidden", 45f, OwnHeadHiddenStep());
            // Live (chosen by name) it waits up to 120 s for the headset off and 600 s for it back on.
            yield return VRStep("vr.260-headset-off", 760f, HeadsetOffCheck());
            yield return VRStep("vr.262-wear-sensor-off", 20f, WearSensorCheck());
            yield return VRStep("vr.360-headset-off-flat-view", 15f, FlatViewCheck());
            // A real mouse click on the flat view, not only its event camera (#132).
            yield return ScreenHandStep(
                "vr.360b-headset-off-mouse-click",
                20f,
                MouseClickFlatStep()
            );
            yield return VRStep("vr.489-xr-state-isolated", 10f, XRStateIsolatedCheck());
            yield return VRStep("vr.490-rebind-prompt-exit", 20f, RebindPromptExitCheck());
            // Use steps need run-only systems (achievements, item render features), so they run in the level.
            yield return Uses();
            yield return ItemHandUses();
            yield return Mobs();
            yield return VRStep("vr.07-comfort", 100f, ComfortCheck());
            yield return VRStep("vr.235-ragdoll-vignette", 15f, RagdollVignetteCheck());
            yield return VRStep("vr.34-blind", 30f, BlindCheck());
            yield return Restoring("vr.560-warp-fade", 30f, WarpFadeStep());
            yield return VRStep("vr.560b-warp-hitch-arms", 45f, WarpHitchArmsStep());
            yield return VRStep("vr.560c-short-warp", 50f, ShortWarpStep());
            yield return WarpBack();
            yield return Restoring("vr.562-portal-fade", 25f, PortalFadeStep());
            yield return HandSteps();
            // After every step that assumes a solo player, none after it.
            yield return DummySteps();
            yield return EmotePlaySteps();
            yield return SpatialSteps();
            yield return SettingsSweep();
            var warp = WarpCompass(out var warpTo);
            foreach (var segment in SandboxActions.Segments)
            {
                // The summit spawn looks level over the cloud sea with no ground in frame, so the time-of-day and
                // death (spectate) frames are taken a segment lower, where ground and props show the view.
                if (segment == Segment.Peak)
                    continue;
                // The warp compass's hold stands in for the jump to its segment; when it fails the jump below runs.
                if (warp != null && segment == warpTo)
                    yield return WarpStep(warp, segment);
                if (Singleton<MapHandler>.Instance.GetCurrentSegment() == segment)
                    yield return Run("06-segment-" + segment, 5f, AlreadyIn(segment));
                else
                    yield return Run("06-segment-" + segment, 120f, Jump(segment));
                yield return TornadoIfHere();
                if (segment == Segment.Tropics)
                {
                    yield return VineSteps();
                    yield return TropicsBodySteps();
                }
                // Open desert with sky (TheKiln's spawn is indoors, so its frames all looked the same).
                if (segment == Segment.Caldera)
                    yield return TimeSteps();
                if (segment == Segment.Alpine)
                {
                    yield return SnowSteps();
                    yield return AstronomySteps();
                }
            }
            // Each kills the solo player and revives them, so nothing after can trip over a death.
            yield return DeathSteps();
            if (System.Array.IndexOf(SandboxActions.Segments, Segment.Peak) >= 0)
                yield return Run("06-segment-Peak", 120f, Jump(Segment.Peak));
            // Each loads another level when this one lacked what its steps need (snow, a tornado spawner), so they
            // go last.
            yield return SnowTrip();
            yield return TornadoTrip();
            yield return AstronomyTrip();
            // End-of-run slot (WP5): steps that advance the segment or end the run, ending at the airport.
            yield return EndOfRunSteps();
            yield return AirportRopeAfterRun();
        }
        // A real leave to the title, last: nothing after it needs the level.
        if (!hold)
        {
            yield return VRStep("vr.541-leave-void", 40f, LeaveVoidCheck());
            // Asked before the step: once it has run, a filter that ends with it leaves everything out.
            bool beltAtTitle = VRRun && !Filtered("vr.669-belt-title-after-run");
            yield return VRStep("vr.669-belt-title-after-run", 40f, BeltTitleAfterRunStep());
            if (beltAtTitle)
            {
                yield return Guard(TutorialCleanup(), Now + 100f, TutorialCleanupFailed);
                SetupRestore();
            }
        }
        yield return Run("99-save-untouched", 5f, SaveUntouched());
        Finish();
    }

    /// <summary>Title ready: the menu scene is up and no load is running (MainMenu.cs:18 <c>SceneName</c>).</summary>
    IEnumerator Title()
    {
        yield return Until(
            () =>
                InScene(MainMenu.SceneName)
                && !LoadingScreenHandler.loading
                && FindAnyObjectByType<MainMenu>() != null,
            170f,
            "title not ready"
        );
        if (!stepOk)
            yield break;
        yield return Wait(3f);
        yield return Shot("00-title");
    }

    /// <summary>
    /// The Play Solo button: MainMenu.cs:45 wires it to <c>PlaySoloClicked</c> -> <c>StartSoloSession</c> (:133),
    /// which goes offline (<c>DisconnectForOfflineMode</c>, :139) and loads "Airport" (:156).
    /// </summary>
    IEnumerator Airport()
    {
        var menu = FindAnyObjectByType<MainMenu>();
        if (menu == null || menu.playSoloButton == null)
        {
            Fail("no MainMenu.playSoloButton");
            yield break;
        }
        menu.playSoloButton.onClick.Invoke();
        yield return Until(() => InScene("Airport") && Ready, 170f, "airport not ready");
        if (!stepOk)
            yield break;
        yield return Wait(4f);
        if (SelfTestFeature.MeasuredScale && VRSession.Active)
            yield return MeasuredScaleStart();
        yield return Shot("01-airport");
    }

    /// <summary>
    /// Pause menu through <c>GUIManager.UpdatePaused</c> (GUIManager.cs:446, the Esc path), then its settings page
    /// (PauseMenuSettingsMenuPage.cs:10 <c>sharedSettingsMenu</c>) and the ui.settings VR tab via <c>TABS.Select</c>.
    /// While no tab is due (flat, or VR neither active nor forced) it checks the tab is absent instead.
    /// </summary>
    IEnumerator SettingsVR()
    {
        if (!UISettingsFeature.ShowsTab)
        {
            yield return SettingsNoVRTab();
            if (!stepOk)
                yield break;
            ClosePause();
            yield return Until(() => !GUIManager.InPauseMenu, 3f, "pause menu did not close");
            yield break;
        }
        // The default page, whatever page an earlier step left on show.
        VRTab.Group = SettingCatalog.DefaultPage;
        yield return OpenVRTab();
        if (!stepOk)
            yield break;
        var menu = RootCanvasOf(FindAnyObjectByType<PauseMenuHandler>());
        yield return menu != null
            ? ShotAt("02-settings-vr", CentreOf(menu.transform))
            : Shot("02-settings-vr");
        if (VRSession.Active && vrTabMenu != null)
            yield return VRTabPages(vrTabMenu);

        ClosePause();
        yield return Until(() => !GUIManager.InPauseMenu, 3f, "pause menu did not close");
    }

    /// <summary>Opens the pause menu and its settings page into <see cref="openedSettings"/>; leaves it open.</summary>
    IEnumerator OpenSettingsPage()
    {
        openedSettings = null;
        var gui = GUIManager.instance;
        var c = Character.localCharacter;
        if (gui == null || c == null)
        {
            Fail("no GUIManager or character");
            yield break;
        }
        c.input.pauseWasPressed = true;
        gui.UpdatePaused();
        yield return Until(
            () => GUIManager.InPauseMenu && FindAnyObjectByType<PauseMenuHandler>() != null,
            5f,
            "pause menu did not open"
        );
        if (!stepOk)
            yield break;
        yield return Wait(0.5f);

        var page = FindAnyObjectByType<PauseMenuHandler>()
            .TransistionToPage<PauseMenuSettingsMenuPage>();
        openedSettings = page != null ? page.sharedSettingsMenu : null;
        if (openedSettings == null)
        {
            Fail("no settings menu");
            yield break;
        }
        yield return Wait(0.5f);
    }

    /// <summary>The settings window <see cref="OpenSettingsPage"/> opened last.</summary>
    SharedSettingsMenu openedSettings;

    /// <summary>Opens the pause menu, its settings page and the VR tab; leaves it open.</summary>
    IEnumerator OpenVRTab()
    {
        if (UISettingsFeature.TabsRef == null)
        {
            Fail("ui.settings inactive");
            yield break;
        }
        yield return OpenSettingsPage();
        if (!stepOk)
            yield break;
        var settings = openedSettings;
        var tabs = UISettingsFeature.TabsRef(settings);
        SettingsTABSButton vr = null;
        if (tabs != null)
        {
            foreach (var b in tabs.buttons)
            {
                if (b != null && b.category == VRTab.Category)
                    vr = b;
            }
        }
        if (vr == null)
        {
            Fail("no VR tab");
            yield break;
        }
        vrTabMenu = settings;
        tabs.Select(vr);
        yield return Wait(1f);
    }

    /// <summary>The settings window <see cref="OpenVRTab"/> opened last.</summary>
    SharedSettingsMenu vrTabMenu;

    /// <summary>
    /// 02-settings-vr in VR: every page of the VR tab stays inside the settings window (rows past the page's viewport
    /// are scrolled away, not hanging below it), no text on it is cut or blank, and the description strip holds every
    /// row's description whole, restart note included. Aimed shots of the Comfort / Turning page and of a row's
    /// description in the strip.
    /// </summary>
    IEnumerator VRTabPages(SharedSettingsMenu settings)
    {
        var outside = new List<string>();
        var cut = new List<string>();
        var longText = new List<string>();
        string longest = null;
        int most = 0;
        var groups = VRTab.BuildGroups();
        foreach (var group in groups)
        {
            SelectWithAdvanced(settings, group.Key);
            yield return Wait(0.3f);
            RecordOnly("VRTabGrid.Shown");
            if (!VRTabGrid.Shown)
            {
                Fail("the VR tab fell back to plain rows (see the [ui.settings] warning)");
                yield break;
            }
            int n = RowsOutside(settings);
            if (n > 0)
                outside.Add($"{group.Title} {n}");
            CutCaptions(settings, group.Title, "PeakXR_Action", cut);
            if (PageOn(settings) is { } shownPage)
                TextsCut(shownPage.Grid.transform, group.Title, cut);
            StripHolds(group, cut);
            LongDescriptions(group, longText);
            if (group.Rows.Count > most)
            {
                most = group.Rows.Count;
                longest = group.Title;
            }
        }
        VRTabGrid.Select(settings, SettingCatalog.ComfortTurningPage);
        yield return Wait(0.8f);
        yield return ShotAt("02-settings-vr-comfort", CentreOf(settings.transform));
        // The plate behind the whole window: pulled to a wall, the menu once lost it (judged spread past 70 deg).
        string plateMiss = null;
        var settingsRoot = RootCanvasOf(settings);
        if (settingsRoot != null && UI.World.UIWorldFeature.Settings?.MenuBackplate.Value == true)
        {
            var rootRect = (RectTransform)settingsRoot.transform;
            if (
                !UI.World.WorldCanvases.TryBackplate(
                    settingsRoot,
                    out var core,
                    out _,
                    out _,
                    out _,
                    out _,
                    out _
                )
            )
                plateMiss = "no menu plate behind the Turning page";
            else if (
                NavButtonsOf(settings)
                    .Find(b => !OnPlate((RectTransform)b.transform, rootRect, core)) is
                { } bare
            )
                plateMiss = $"the menu plate leaves the button '{Caption(bare)}' bare";
            else if (
                VRTabGrid.Footer != null
                && !OnPlate(VRTabGrid.Footer.rectTransform, rootRect, core)
            )
                plateMiss = "the menu plate leaves the description strip bare";
        }

        // A Comfort row rested on: its description in the strip.
        ConfigEntryBase hovered = null;
        string cardView = null;
        foreach (var pair in Plugin.Settings)
        {
            if (
                pair.Key.Section == "Comfort"
                && SettingPreviews.CellOf(pair.Value) is { } cell
                && cell.gameObject.activeInHierarchy
            )
            {
                hovered = pair.Value;
                break;
            }
        }
        if (hovered != null && PreviewStage.Instance != null)
        {
            PreviewStage.Instance.HoverEnter(hovered);
            yield return Wait(1.2f);
            var row = SettingPreviews.CellOf(hovered);
            if (row != null)
            {
                var footer = VRTabGrid.Footer;
                cardView =
                    PreviewStage.Instance.ShowsText && footer != null
                        ? $"strip text '{footer.text.Replace('\n', '|')}'"
                        : "no description in the strip";
                // The whole settings window, its strip inside it.
                var frame = new List<Vector3>();
                var canvas = row.GetComponentInParent<Canvas>();
                if (canvas != null)
                    VisibleCorners((RectTransform)canvas.rootCanvas.transform, frame);
                yield return ShotFraming("02-settings-vr-preview", frame);
            }
            PreviewStage.Instance.HoverExit(hovered);
        }

        var note =
            $"{groups.Count} pages, longest {longest} ({most} rows), preview row {hovered?.Definition.Key ?? "none"}, {cardView ?? "strip not read"}";
        if (plateMiss != null)
            Fail($"{plateMiss}; {note}");
        else if (outside.Count > 0)
            Fail($"rows outside the settings window: {string.Join(", ", outside)}; {note}");
        else if (cut.Count > 0)
            Fail($"texts cut, blank or wider than their button: {string.Join(", ", cut)}; {note}");
        else if (longText.Count > 0)
            Fail(
                $"descriptions over {MaxDescription} characters: {string.Join(", ", longText)}; {note}"
            );
        else
            stepNote = note;
    }

    /// <summary>The description strip's budget: one sentence of at most this many characters.</summary>
    const int MaxDescription = 110;

    /// <summary>Settings of <paramref name="group"/> whose description is longer than the strip's budget. Internal
    /// entries never show, so they are not read.</summary>
    static void LongDescriptions(VRGroup group, List<string> into)
    {
        foreach (var row in group.Rows)
        {
            if (
                row is not IConfigRow { Entry: { } entry }
                || entry.Description?.Description is not { Length: > MaxDescription } text
            )
                continue;
            var line = $"{entry.Definition.Section}.{entry.Definition.Key} ({text.Length})";
            // A setup key shows on its own page and on the setup page.
            if (!into.Contains(line))
                into.Add(line);
        }
    }

    /// <summary>
    /// Texts under <paramref name="root"/> that can be cut (mode Ellipsis or Truncate) and are: truncated, or drawn with
    /// no character at all, which TextMeshPro does when the first line misses its box. Rows scrolled away are read too. A
    /// dropdown may cut a value wider than its box where the value is not ours or <c>UI.TextScale</c> grows it: a long
    /// device name does not fit the game's own control either. On the VR tab at scale 1 every choice is a short catalog
    /// one, so nothing is let off.
    /// </summary>
    static void TextsCut(Transform root, string page, List<string> cut)
    {
        var layout = root.GetComponentInParent<VRTabLayout>(true);
        if (layout == null)
            layout = root.GetComponentInChildren<VRTabLayout>(true);
        bool ours =
            layout != null
            && layout.VR
            && (UI.World.UIWorldFeature.Settings?.TextScale.Value ?? 1f) <= 1f;
        foreach (var text in root.GetComponentsInChildren<TMPro.TMP_Text>(false))
        {
            if (
                !text.isActiveAndEnabled
                || string.IsNullOrWhiteSpace(text.text)
                || text.overflowMode
                    is not (TMPro.TextOverflowModes.Ellipsis or TMPro.TextOverflowModes.Truncate)
            )
                continue;
            text.ForceMeshUpdate();
            bool drawn = false;
            for (int i = 0; i < text.textInfo.characterCount && !drawn; i++)
                drawn = text.textInfo.characterInfo[i].isVisible;
            var box = text.rectTransform.rect;
            if (!drawn)
                cut.Add(F($"{page} \"{text.text}\" blank in {box.width:0}x{box.height:0}"));
            else if (text.isTextTruncated)
            {
                float wide = text.GetPreferredValues(text.text).x;
                var dropdown = text.GetComponentInParent<TMPro.TMP_Dropdown>();
                if (!ours && dropdown != null && dropdown.captionText == text && wide > box.width)
                    continue;
                cut.Add(
                    F(
                        $"{page} \"{text.text}\" cut (needs {wide:0} px, has {box.width:0}x{box.height:0})"
                    )
                );
            }
        }
    }

    /// <summary>The description strip holds the description of every row of <paramref name="group"/> whole, with the note
    /// that runs before it.</summary>
    static void StripHolds(VRGroup group, List<string> cut)
    {
        var footer = VRTabGrid.Footer;
        if (footer == null)
        {
            cut.Add($"{group.Title}: no description strip");
            return;
        }
        var box = footer.rectTransform.rect;
        foreach (var row in group.Rows)
        {
            if (row is not IConfigRow { Entry: { } entry })
                continue;
            var def = entry.Definition;
            string text = entry.Description?.Description ?? "";
            if (SettingPreviewTable.ApplyNote(def.Section, def.Key) is { } note)
                text = note + " " + text;
            float room = box.width - footer.margin.x - footer.margin.z;
            float height = footer.GetPreferredValues(text, room, float.PositiveInfinity).y;
            if (height > box.height)
                cut.Add(
                    F(
                        $"{group.Title} description of {def.Key} ({height:0} px in a {box.height:0} px strip)"
                    )
                );
        }
        // Measuring replaced the strip's parsed text.
        if (PreviewStage.Instance != null)
            PreviewStage.Instance.FillFooter();
        footer.ForceMeshUpdate();
    }

    /// <summary>Buttons of the window on show whose name starts with <paramref name="namePrefix"/> ("PeakXR_Action"
    /// for <c>InfoCell</c> clones) whose caption ends in an ellipsis or is drawn wider than the button: the Sandbox
    /// page's Item room button read "ENTE~" in the headset (#19).</summary>
    static void CutCaptions(
        SharedSettingsMenu settings,
        string page,
        string namePrefix,
        List<string> cut
    )
    {
        foreach (
            var button in settings.m_settingsContentParent.GetComponentsInChildren<UnityEngine.UI.Button>(
                false
            )
        )
        {
            if (!button.name.StartsWith(namePrefix, StringComparison.Ordinal))
                continue;
            var text = button.GetComponentInChildren<TMPro.TMP_Text>(false);
            if (text == null)
                continue;
            text.ForceMeshUpdate();
            float scale = button.transform.lossyScale.x;
            float buttonWidth = ((RectTransform)button.transform).rect.width;
            // The drawn caption in pixels of the button's own rect.
            float drawn =
                text.GetRenderedValues(true).x
                * text.transform.lossyScale.x
                / (scale > 0f ? scale : 1f);
            if (text.isTextTruncated || drawn - buttonWidth > 1f)
                // Which side cut it: the caption's own width, its text rect, or the button (the control area).
                cut.Add(
                    F(
                        $"{page} \"{text.text}\" (needs {text.preferredWidth:0} px, drawn {drawn:0} px, text {text.rectTransform.rect.width:0}, button {buttonWidth:0}{(text.isTextOverflowing ? ", overflowing" : "")})"
                    )
                );
        }
    }

    /// <summary>Spawned rows of <paramref name="settings"/> a player cannot see whole. A row of the game's list must
    /// sit inside the window's row area. A row in the VR tab's scrolling column (VR run 56: below its view by design)
    /// must instead lie inside the scrolled rows, so scrolling reaches it, and within the view's width, with the view
    /// itself on the canvas.</summary>
    int RowsOutside(SharedSettingsMenu settings)
    {
        var content = settings.m_settingsContentParent as RectTransform;
        var cells =
            UISettingsFeature.CellsRef != null ? UISettingsFeature.CellsRef(settings) : null;
        var canvas = settings.GetComponentInParent<Canvas>();
        if (content == null || cells == null || canvas == null)
            return 0;
        var root = (RectTransform)canvas.rootCanvas.transform;
        var area = content.rect;
        int count = 0;
        foreach (var cell in cells)
        {
            if (cell == null || !cell.gameObject.activeInHierarchy)
                continue;
            var row = (RectTransform)cell.transform;
            var mask = cell.GetComponentInParent<UnityEngine.UI.RectMask2D>();
            if (mask == null)
            {
                row.GetWorldCorners(edgeCorners);
                var lo = content.InverseTransformPoint(edgeCorners[0]);
                var hi = content.InverseTransformPoint(edgeCorners[2]);
                if (lo.y < area.yMin - 2f || hi.x > area.xMax + 2f)
                    count++;
                continue;
            }
            var view = mask.rectTransform;
            var rows = (RectTransform)row.parent;
            if (
                !Within(row, view, horizontal: true)
                || !Within(row, rows, horizontal: false)
                || !Within(view, root, horizontal: true)
                || !Within(view, root, horizontal: false)
            )
                count++;
        }
        return count;
    }

    /// <summary><paramref name="inner"/> lies inside <paramref name="outer"/>'s rect along one axis, within 2 units of
    /// <paramref name="outer"/>.</summary>
    bool Within(RectTransform inner, RectTransform outer, bool horizontal)
    {
        inner.GetWorldCorners(edgeCorners);
        var a = outer.InverseTransformPoint(edgeCorners[0]);
        var b = outer.InverseTransformPoint(edgeCorners[2]);
        var r = outer.rect;
        return horizontal
            ? Mathf.Min(a.x, b.x) >= r.xMin - 2f && Mathf.Max(a.x, b.x) <= r.xMax + 2f
            : Mathf.Min(a.y, b.y) >= r.yMin - 2f && Mathf.Max(a.y, b.y) <= r.yMax + 2f;
    }

    /// <summary>Spawn every item in rows, one step each.</summary>
    IEnumerator Items()
    {
        var all = new List<Item>(SandboxActions.Items);
        var positions = new System.Numerics.Vector3[RowSize];
        for (int start = 0, row = 0; start < all.Count; start += RowSize, row++)
        {
            // A filtered run places no row none of whose items it runs (and shoots none).
            if (filter != null)
            {
                bool any = false;
                for (int i = 0; i < RowSize && start + i < all.Count; i++)
                    any |= !Filtered("item." + all[start + i].name);
                if (!any)
                    continue;
            }
            Safe("items.place", () => PlaceRow(positions));
            for (int i = 0; i < RowSize && start + i < all.Count; i++)
            {
                var item = all[start + i];
                var p = new Vector3(positions[i].X, positions[i].Y, positions[i].Z);
                yield return Run("item." + item.name, 10f, SpawnItem(item, p));
            }
            yield return Wait(1.5f);
            yield return Shot("03-items-" + row.ToString("000", CultureInfo.InvariantCulture));
            Safe("items.despawn", Despawn);
        }
    }

    /// <summary>Hand-use one item per category, then despawn it so a dropped item does not keep logging.</summary>
    IEnumerator Uses()
    {
        var all = new List<Item>(SandboxActions.Items);
        foreach (var fragment in UseItems)
        {
            var item = FindItem(all, fragment);
            if (item == null)
            {
                Skip("use." + fragment, "no item name contains it");
                continue;
            }
            if (Filtered("use." + item.name))
                continue;
            // Setup (drop, give, settle) plus the item's own use time; a spool also aims twice and ties off.
            var tier = item.GetComponent<RopeTier>();
            linesBefore = LineIds();
            yield return Run(
                "use." + item.name,
                10f
                    + GameTiming.Budget(GameTiming.UseSeconds(item))
                    + (tier != null ? 10f + GameTiming.Budget(tier.castTime) : 0f),
                UseItem(item)
            );
            SelfTestInputPatch.HoldPrimary = false;
            SelfTestInputPatch.BlockUse = false;
            Avatar.ItemHoldInfo.LogDrawnPlanes = false;
            // SpoolUse scripts the hands; a failed or timed-out step leaves them scripted.
            if (VRRun)
            {
                EndHands();
                // Let interact.physical see the scripted grip open while the hand is empty: run 48 gave the next item
                // in the same frame, so the release edge landed on it ("drop release: Apple Berry Green(Clone)"),
                // dropped it, and every other use.* step read a destroyed item 0.5 s in.
                yield return Wait(0.3f);
            }
            Interact.Binoculars.BinocularsConfig.ForceHold = false;
            Safe("use.despawn", Despawn);
            Safe("use.lines", () => ClearFreshLines("use." + item.name));
        }
    }

    IEnumerator SpawnItem(Item item, Vector3 position)
    {
        if (!SandboxActions.SpawnItemAt(item, position))
        {
            Fail(SandboxActions.LastMessage);
            yield break;
        }
        var go = SandboxActions.LastSpawned;
        spawned.Add(go);
        yield return null;
        yield return null;
        // A hand grabs what its grip sphere overlaps (PhysicalInteraction.FindCandidate): an item with no enabled
        // collider spawns but can never be picked up.
        if (go == null)
            Fail("destroyed right after spawning");
        else if (go.GetComponent<Item>() == null)
            Fail("spawned without an Item component");
        else if (!HasEnabledCollider(go))
            Fail("no enabled collider: a hand could never grab it");
    }

    static bool HasEnabledCollider(GameObject go)
    {
        foreach (var col in go.GetComponentsInChildren<Collider>())
        {
            if (col.enabled)
                return true;
        }
        return false;
    }

    /// <summary>What <c>CharacterItems.DoDropping</c> needs before it drops (CharacterItems.cs:254-296), for a drop
    /// that never comes.</summary>
    static string DropGates(Item item)
    {
        var c = Character.localCharacter;
        if (c == null)
            return "no character";
        var selected = c.refs.items.currentSelectedSlot;
        var slot =
            selected.IsSome && c.player != null ? c.player.GetItemSlot(selected.Value) : null;
        return F(
            $"progress {item.progress:0.00}, can drop {item.UIData.canDrop}, selected slot {(selected.IsSome ? selected.Value : -1)}, its slot {(slot == null ? "missing" : slot.IsEmpty() ? "empty" : "filled")}, struggling {c.refs.afflictions.isStruggling}"
        );
    }

    /// <summary>The last <see cref="DropHeld"/> took an undroppable item out of the game instead of dropping it.</summary>
    bool heldRemoved;

    IEnumerator DropHeld()
    {
        float end = Now + 3f;
        heldRemoved = false;
        // The game never drops an item with canDrop off, for a player either (CharacterItems.cs:259;
        // RescueHook_Infinite, #235). Removed quietly instead: the slot emptied and re-equipped as Item.Consume does
        // (Item.cs:1109-1117), without its RPC, which would count an eaten item (lastConsumedItem, TriggerItemConsumed,
        // the "Consumed Item" animator bool) and leave an inactive networked copy behind.
        var kept = HeldItem();
        if (kept != null && !kept.UIData.canDrop)
        {
            var holder = kept.holderCharacter;
            var view = kept.photonView;
            if (holder == null || holder.player == null)
            {
                Fail($"could not remove {kept.name} (canDrop off): it has no holder character");
                yield break;
            }
            if (view == null || !(view.IsMine || PhotonNetwork.IsMasterClient))
            {
                Fail($"could not remove {kept.name} (canDrop off): its PhotonView is not ours");
                yield break;
            }
            var slot = holder.refs.items.currentSelectedSlot;
            holder.player.EmptySlot(slot);
            Plugin.Log.LogInfo(
                $"[selftest] removed {kept.name} from the hand: canDrop is off, so no drop"
            );
            PhotonNetwork.Destroy(kept.gameObject);
            // A frame later the destroyed item reads null, so the equip neither drops it nor respawns the slot.
            yield return null;
            holder.refs.items.EquipSlot(slot);
            heldRemoved = true;
        }
        while (HeldItem() != null)
        {
            if (Now > end)
            {
                var body = Character.localCharacter;
                Fail(
                    $"could not drop {HeldItem().name} (grounded {body != null && body.data.isGrounded}, climbing {body != null && body.data.isClimbing}, item state {HeldItem().itemState}, using {HeldItem().isUsingPrimary}; the game's drop gates: {DropGates(HeldItem())})"
                );
                yield break;
            }
            // An MP run installs MpTestFeature, not the input patch (#309): there A presses the VR drop button.
            if (MpDirectory != null)
                yield return TapDrop();
            else
                SelfTestInputPatch.DropOnce = true;
            yield return Wait(0.3f);
        }
    }

    /// <summary>
    /// Board the plane: <c>AirportCheckInKiosk.StartGame(int)</c> (AirportCheckInKiosk.cs:117), which the boarding
    /// pass calls (BoardingPass.cs:228); it RPCs <c>LoadIslandMaster</c> (:135) to the master (us, offline), which
    /// picks the level from <c>MapBaker</c> and loads it through <c>BeginIslandLoadRPC</c> (:152).
    /// </summary>
    IEnumerator Level(string shot = "04-beach")
    {
        var kiosk = FindAnyObjectByType<AirportCheckInKiosk>();
        if (kiosk == null)
        {
            Fail("no AirportCheckInKiosk");
            yield break;
        }
        kiosk.StartGame(0);
        yield return Until(() => LoadingScreenHandler.loading, 20f, "level load did not start");
        if (!stepOk)
            yield break;
        yield return Until(
            () => !InScene("Airport") && Singleton<MapHandler>.Instance != null && Ready,
            280f,
            "level not ready"
        );
        if (!stepOk)
            yield break;
        yield return Wait(8f);
        yield return ShotWhenClear(shot, 15f);
    }

    IEnumerator Mobs()
    {
        yield return Run("05-mob-scan", 120f, ScanMobs());
        var self = Character.localCharacter;
        Vector3? home = self != null && self.data.isGrounded ? Feet(self) : null;
        foreach (var entry in mobs)
        {
            if (Filtered("mob." + entry.Name))
                continue;
            if (home is { } spot)
                yield return BackOnMobGround(self, spot);
            // That warp's fade outlasts the landing, and the next mob's first frames were shot under it (#340).
            yield return WaitFor(() => FadeClear || !VRSession.HasFocus, FadeClearSeconds);
            if (entry.Style == SpawnStyle.Unsupported)
            {
                if (Deferred(entry))
                    continue;
                var body = ContextStep(entry);
                if (body == null)
                {
                    Skip("mob." + entry.Name, entry.Note);
                    continue;
                }
                yield return Run("mob." + entry.Name, 30f, Isolated(body));
                SelfTestInputPatch.HoldPrimary = false;
                SelfTestInputPatch.BlockUse = false;
                Avatar.ItemHoldInfo.LogDrawnPlanes = false;
            }
            else
                yield return Run("mob." + entry.Name, 20f, Isolated(Mob(entry)));
            Safe("mob.despawn", Despawn);
            Safe("mob.leftovers", ClearLeftovers);
            Safe("mob.recover", Recover);
            yield return Wait(1f);
        }
    }

    IEnumerator ScanMobs()
    {
        MobCatalog.Refresh(deep: true);
        mobs.Clear();
        mobs.AddRange(MobCatalog.Entries);
        stepNote = mobs.Count.ToString(CultureInfo.InvariantCulture) + " entities";
        // Each entity is its own mob.* step: a scan that comes back short makes those steps vanish, not fail.
        if (mobs.Count < MinMobEntities)
            Fail($"only {mobs.Count} entities, expected at least {MinMobEntities}");
        yield break;
    }

    /// <summary>
    /// Back on the ground the mob steps started on, grounded, before the next one: a blast throws the body (run 18:
    /// AntiSphere_CookingExplosion put it 3 m up, then in the sea), and the next steps found no ground ahead and no
    /// chain spot from there.
    /// </summary>
    static IEnumerator BackOnMobGround(Character c, Vector3 home)
    {
        if (
            c == null
            || c.data.isGrounded
                && FlatDistance(Feet(c), home) <= MobHomeRadius
                && Mathf.Abs(Feet(c).y - home.y) <= MobHomeRadius
        )
            yield break;
        Recover();
        yield return SettleWarp(c, home);
        yield return WaitFor(() => c.data.isGrounded, 3f);
    }

    /// <summary>How far (m) the body may end a mob step from where the mob steps started before the next is warped back.</summary>
    const float MobHomeRadius = 1.5f;

    /// <summary>Fewest entities the deep scan may find: the VR run of 2026-10-28 found 43; the floor leaves room for a
    /// game update that drops a few, while a broken scan (nothing from Photon's cache or Resources) fails.</summary>
    const int MinMobEntities = 35;

    /// <summary>Mobs spawned at a fixed distance straight ahead, so the start does not depend on where the spawn rule
    /// lands. The bubble lifts what is in it (<see cref="MobBehaviour"/>); out here that is not the player.</summary>
    static readonly string[] ApproachMobs = { "AntiSphere_Projectile" };

    /// <summary>Where an approach mob starts: this far ahead of the player, over open ground.</summary>
    const float ApproachStart = 15f;

    /// <summary>Headings round the player an approach mob's start is looked for in.</summary>
    const int ApproachHeadings = 12;

    /// <summary>Straight ahead first, then round the player both ways.</summary>
    static float ApproachYaw(int i) =>
        (i + 1) / 2 * (360f / ApproachHeadings) * (i % 2 == 0 ? 1f : -1f);

    IEnumerator Mob(MobEntry entry)
    {
        if (Array.IndexOf(ApproachMobs, entry.Name) >= 0)
        {
            var c = Character.localCharacter;
            var forward =
                c.data.lookDirection_Flat.sqrMagnitude > 1e-4f
                    ? c.data.lookDirection_Flat.normalized
                    : Vector3.forward;
            var eye = c.Head;
            // Straight ahead first, then round the player both ways: run 18 faced a slope that hid the ground ahead.
            RaycastHit ground = default;
            bool open = false;
            for (int i = 0; i < ApproachHeadings && !open; i++)
            {
                float yaw = ApproachYaw(i);
                var dir = Quaternion.Euler(0f, yaw, 0f) * forward;
                open =
                    Terrain(
                        c.Center + dir * ApproachStart + Vector3.up * 10f,
                        Vector3.down,
                        30f,
                        out ground
                    )
                    && !Physics.Linecast(
                        eye,
                        ground.point + Vector3.up * 1.5f,
                        HelperFunctions.terrainMapMask,
                        QueryTriggerInteraction.Ignore
                    );
                if (open)
                    forward = dir;
            }
            if (!open)
            {
                SetupSkip(
                    F(
                        $"no open ground {ApproachStart:0} m off in any of {ApproachHeadings} headings with a clear line from the player"
                    )
                );
                yield break;
            }
            if (
                !SandboxActions.SpawnMobAt(
                    entry,
                    ground.point + Vector3.up * 1.5f,
                    Quaternion.LookRotation(-forward)
                )
            )
            {
                Fail(SandboxActions.LastMessage);
                yield break;
            }
            Note(
                F(
                    $"started {Vector3.Distance(c.Center, ground.point):0.0} m off, {Vector3.SignedAngle(c.data.lookDirection_Flat, forward, Vector3.up):0} deg from the look"
                )
            );
        }
        else if (!SandboxActions.SpawnMob(entry))
        {
            Fail(SandboxActions.LastMessage);
            yield break;
        }
        var go = SandboxActions.LastSpawned;
        spawned.Add(go);
        yield return MobBehaviour(entry, go);
    }

    /// <summary>The level's BLIND overlay quad (Misc/BlindPost, IllegalScreenEffect.cs:20), found without the patch
    /// under test; null when the scene has none.</summary>
    static MeshRenderer BlindWashRenderer()
    {
        var effect = UnityEngine.Object.FindAnyObjectByType<IllegalScreenEffect>();
        return effect != null ? effect.GetComponent<MeshRenderer>() : null;
    }

    static readonly MaterialPropertyBlock washProbe = new();

    /// <summary>Read after this frame's Updates, so it is what renders: the haze went over
    /// <see cref="ComfortPolicy.MaxWashAlpha"/>, or the game's quad draws without the capped white property block
    /// (the game's HDR cyan) or with a block over the cap or brighter than white.</summary>
    static bool BlindWashedOut(MeshRenderer wash)
    {
        if (Comfort.ComfortEventsRuntime.HazeAlpha > ComfortPolicy.MaxWashAlpha + 0.001f)
            return true;
        if (wash == null || !wash.enabled || wash.forceRenderingOff)
            return false;
        if (!wash.HasPropertyBlock())
            return true; // drawn with the game's HDR cyan
        wash.GetPropertyBlock(washProbe);
        return washProbe.GetFloat("_Alpha") > ComfortPolicy.MaxWashAlpha + 0.001f
            || MaxChannel(washProbe.GetColor("_Color1")) > 1f
            || MaxChannel(washProbe.GetColor("_Color2")) > 1f;
    }

    static float MaxChannel(Color c) => Mathf.Max(c.r, Mathf.Max(c.g, c.b));

    /// <summary>
    /// vr.34: BLIND (Character.illegalStatusAction, Character.cs:191, handled by IllegalScreenEffect.AddStatus
    /// IllegalScreenEffect.cs:65) reads as blindness without washing the view out: the game's quad draws white and
    /// capped, or the haze replaces it, and what shows peaks above zero but at most at the cap. A second pass with
    /// <c>UI.StatusOverlays</c> Off (the run pins it to its default, so the step sets it) must take the haze path:
    /// no game quad, and the haze alone shows the blindness.
    /// </summary>
    IEnumerator BlindCheck()
    {
        var overlays = UI.World.UIWorldFeature.Settings.StatusOverlays;
        var was = overlays.Value;
        try
        {
            yield return BlindPass("vr-34-blind", gameQuadAllowed: true);
            if (!stepOk || was == UI.World.StatusOverlayMode.Off)
                yield break;
            string first = stepNote;
            overlays.Value = UI.World.StatusOverlayMode.Off;
            yield return null;
            yield return BlindPass("vr-34-blind-overlays-off", gameQuadAllowed: false);
            stepNote = first + "; StatusOverlays Off: " + stepNote;
        }
        finally
        {
            overlays.Value = was;
        }
    }

    /// <summary>One BLIND of <see cref="BlindCheck"/>; <paramref name="gameQuadAllowed"/> false fails a frame that
    /// draws the game's quad.</summary>
    IEnumerator BlindPass(string shot, bool gameQuadAllowed)
    {
        // What shows of blindness: the haze, or the game's capped quad drawing in its place.
        static float BlindShown() =>
            Mathf.Max(
                Comfort.ComfortEventsRuntime.HazeAlpha,
                Comfort.ComfortEventsPatches.BlindWash.ShownAlpha
            );

        var c = Character.localCharacter;
        if (c == null || c.illegalStatusAction == null)
        {
            Fail("no local character with an IllegalScreenEffect bound");
            yield break;
        }
        var wash = BlindWashRenderer();
        if (wash == null)
        {
            Fail("no BLIND overlay (IllegalScreenEffect) in the scene");
            yield break;
        }
        const float blindFor = 5f;
        float blindAt = Now;
        c.illegalStatusAction("BLIND", blindFor);
        float peak = 0f;
        float strength = 0f;
        bool washed = false;
        bool quadSeen = false;
        for (float until = Now + 3f; Now < until; )
        {
            peak = Mathf.Max(peak, BlindShown());
            strength = Mathf.Max(strength, Comfort.ComfortEventsPatches.BlindWash.Strength);
            washed |= BlindWashedOut(wash);
            quadSeen |= Comfort.ComfortEventsPatches.BlindWash.GameQuad;
            yield return null;
        }
        bool blind = c.data.isBlind;
        yield return Shot(shot);
        stepNote = F(
            $"blind {blind}, game wash {strength:0.00}, haze peak {peak:0.00} (cap {ComfortPolicy.MaxWashAlpha:0.00}), game quad {Comfort.ComfortEventsPatches.BlindWash.GameQuad}"
        );
        if (!blind)
            Fail("BLIND did not apply");
        else if (quadSeen && !gameQuadAllowed)
            Fail("the game's quad drew with UI.StatusOverlays Off");
        else if (washed)
            Fail("the view was washed out");
        else if (peak < 0.1f)
            Fail("no haze: blindness does not show");
        // The status runs the duration given above; wait out what is left of it.
        yield return WaitFor(() => !c.data.isBlind, GameTiming.Budget(blindFor - (Now - blindAt)));
        // #170 item 11: the wait above was never judged; blindness, its haze and the game's wash must all be gone.
        yield return WaitFor(
            () =>
                !c.data.isBlind
                && BlindShown() <= 0.01f
                && Comfort.ComfortEventsPatches.BlindWash.Strength <= 0.01f,
            1f
        );
        var left = new List<string>();
        if (c.data.isBlind)
            left.Add("still blind");
        float shown = BlindShown();
        if (shown > 0.01f)
            left.Add(F($"haze {shown:0.00}"));
        if (Comfort.ComfortEventsPatches.BlindWash.Strength > 0.01f)
            left.Add(F($"game wash {Comfort.ComfortEventsPatches.BlindWash.Strength:0.00}"));
        if (left.Count > 0)
            Fail("blindness never cleared: " + string.Join(", ", left));
    }

    IEnumerator Jump(Segment segment, string shot = null)
    {
        if (!SandboxActions.JumpToSegment(segment))
        {
            Fail(SandboxActions.LastMessage);
            yield break;
        }
        yield return Wait(3f);
        yield return Until(() => Ready, 100f, "not ready after the jump");
        if (!stepOk)
            yield break;
        yield return Wait(3f);
        Recover();
        var now = Singleton<MapHandler>.Instance.GetCurrentSegment();
        // The game keeps the Peak in TheKiln's segment slot: JumpToSegmentLogic drops the index by one for Peak
        // (MapHandler.cs:1005-1008) and warps to respawnThePeak (MapHandler.cs:1074), so GetCurrentSegment says TheKiln.
        var expected = segment == Segment.Peak ? Segment.TheKiln : segment;
        if (now != expected)
            Fail("in " + now + " after the jump");
        if (segment == Segment.Peak)
            yield return PeakGround();
        // After the clear: the Peak jump lands in the void inside the volcano and PeakGround warps 360 m up through
        // it, so the eye guard held black as the shot was taken (every Peak shot a flat 13,0,0 in run 17 and the
        // Peak run).
        yield return ShotWhenClear(shot ?? "06-segment-" + segment, 4f);
        yield return Landing();
    }

    /// <summary>The segment the loop would jump to is the current one: assert it instead of jumping.</summary>
    IEnumerator AlreadyIn(Segment segment)
    {
        var current = Singleton<MapHandler>.Instance.GetCurrentSegment();
        if (current != segment)
        {
            Fail("in " + current);
            yield break;
        }
        yield return Shot("06-segment-" + segment);
        yield return Landing();
        if (stepOk)
            stepNote = "already here; " + stepNote;
    }

    IEnumerator TimeSteps()
    {
        lastEarth = null;
        foreach (var hours in Times)
        {
            var id = "07-time-" + ((int)hours).ToString("00", CultureInfo.InvariantCulture);
            yield return Run(id, 15f, TimeOfDay(hours, id));
        }
    }

    Quaternion? lastEarth;

    /// <summary>07-time-*: <c>setTimeOfDay</c> (DayNightManager.cs:277) moves the clock, and <c>UpdateCycle</c>
    /// (:382) turns the sun's <c>earth</c> pivot (:400) and sets sun and moon light. Each time must land near its
    /// hour and turn the pivot away from the previous step's.</summary>
    IEnumerator TimeOfDay(float hours, string shot)
    {
        if (!SandboxActions.SetTimeOfDay(hours))
        {
            Fail(SandboxActions.LastMessage);
            yield break;
        }
        yield return Wait(2f);
        // Level ahead and 20 degrees up: horizon and sky in frame.
        var cam = ViewCamera();
        if (cam != null)
        {
            var ahead = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
            yield return ShotAt(shot, cam.transform.position + ahead * 10f + Vector3.up * 3.6f);
        }
        else
            yield return Shot(shot);
        var dn = DayNightManager.instance;
        var earth = dn.earth.rotation;
        float turned = lastEarth.HasValue ? Quaternion.Angle(lastEarth.Value, earth) : -1f;
        lastEarth = earth;
        var note =
            $"time {dn.timeOfDay:0.00} h, sun turned {turned:0} deg from the last step, "
            + $"sun {(dn.sun.enabled ? "on" : "off")} {dn.sun.intensity:0.00}, moon {(dn.moon.enabled ? "on" : "off")} {dn.moon.intensity:0.00}";
        // The clock runs a day per dayLengthInMinutes (10 min): 2 s is about 0.1 h.
        if (Mathf.Abs(Mathf.DeltaAngle(dn.timeOfDay * 15f, hours * 15f)) > 0.5f * 15f)
            Fail("clock not at the set hour: " + note);
        else if (turned >= 0f && turned < 10f)
            Fail("sun did not move from the last time step: " + note);
        else
            stepNote = note;
    }

    // ---------------------------------------------------------------- step machinery

    /// <summary>The <c>-peakxr-selftest-only</c> filter, or null for a full run.</summary>
    StepFilter filter;

    /// <summary>The <c>-peakxr-selftest-held-scale</c> size, or null for the default (#254).</summary>
    float? heldScale;

    /// <summary>Steps a filtered run left out, for the summary.</summary>
    readonly HashSet<string> filteredIds = new(StringComparer.Ordinal);

    /// <summary>
    /// Steps that only mean something after another: a filtered run that selects the first runs the second too.
    /// vr.93b's countdown needs vr.93's helicopter summon; vr.25b cooks over the fire vr.25 lights; vr.86b judges the
    /// screens the end-of-run slot showed; vr.667 looks at the airport a run comes back to; vr.669 stands on the title the run left for. vr.309d leaves the body off the head against its wall, and vr.309e's setup
    /// (turn, recenter, walk) steps it off before the next stance step's I1 (#285).
    /// </summary>
    readonly Dictionary<string, string[]> Needs = new(StringComparer.Ordinal)
    {
        ["vr.93b-summit-countdown"] = new[] { "vr.93-summit-flare" },
        ["vr.25b-cook-danger"] = new[] { "vr.25-cook-over-fire" },
        ["vr.309d-stick-wall"] = new[] { "vr.309e-stick-hand" },
        ["vr.86b-no-flat-screens"] = EndOfRunIds,
        ["vr.580-snowball-roll"] = SnowTripIds,
        ["vr.580b-grip-ring-shots-snow"] = SnowTripIds,
        ["vr.580c-menu-panels-snow"] = SnowTripIds,
        ["vr.90-soul-pillar"] = NadirTripIds,
        ["vr.91-portal"] = NadirTripIds,
        [CinemaEndId] = CinemaTripIds,
        [DefeatEndId] = DefeatTripIds,
        ["vr.656-astronomy-lens"] = MesaTripIds,
        [RopeBackId] = RopeTripIds,
        ["vr.669-belt-title-after-run"] = new[] { "vr.541-leave-void" },
    };

    HashSet<string> neededByFilter;

    /// <summary>
    /// True when a filtered run leaves step <paramref name="id"/> out: it is neither selected, nor setup
    /// (<see cref="SelfTestIds.Setup"/>), nor needed by a selected step; or every selected step has already run, so
    /// the rest of the script, setup included, is skipped through to the summary.
    /// </summary>
    bool Filtered(string id)
    {
        if (filter == null)
            return false;
        if (neededByFilter == null)
        {
            neededByFilter = new HashSet<string>(StringComparer.Ordinal);
            foreach (var pair in Needs)
            {
                if (filter.Matches(pair.Key))
                    neededByFilter.UnionWith(pair.Value);
            }
        }
        bool setup = IsSetup(id);
        bool keep =
            !filter.Complete
            && (
                setup
                || filter.Matches(id)
                || neededByFilter.Contains(id)
                // The mob list comes from the scan: needed whenever a mob step is.
                || (id == "05-mob-scan" && filter.MayMatchUnder("mob."))
            );
        if (!keep && !setup)
            filteredIds.Add(id);
        return !keep;
    }

    static bool IsSetup(string id)
    {
        foreach (var s in SelfTestIds.Setup)
        {
            if (
                s.EndsWith('*')
                    ? id.StartsWith(s.Substring(0, s.Length - 1), StringComparison.Ordinal)
                    : id == s
            )
                return true;
        }
        return false;
    }

    IEnumerator Run(string id, float timeout, IEnumerator body)
    {
        if (Filtered(id))
            yield break;
        yield return EarlierShots();
        stepSerial++;
        stepOk = true;
        stepNote = null;
        failNote = null;
        stepSkip = null;
        stepSkipJudged = false;
        recordOnly.Clear();
        stepExtras.Clear();
        // PeakXR lines logged since the last step belong to none.
        DrainModLog();
        report.Begin(id, Now);
        stepScale = WorldScaleNow;
        // The stance steps' whole-step judges (StanceJudges): started here so a step's own setup is sampled.
        bool stance = StanceJudges.Judged(id);
        if (stance)
            StanceJudges.Begin(id);
        Render.FrameClock.Step.Reset();
        bool god = SandboxActions.GodMode;
        // Each step names the code behind its first pulses (an unexpected step-start tick, #172).
        Interact.PulseTrace.On = VRSession.Active;
        OpenPulseLog(id);
        float pulseFrom = Time.unscaledTime;
        int pulseMark = Interact.PulseTrace.Mark;
        int resizeMark = Render.RenderDriver.UnplannedEyeResizes;
        BeginElbows(id);
        BeginFilm(id);
        yield return Guard(body, Now + timeout, OnStepFailure);
        EndElbows();
        if (EndFilm())
            yield return DrainFilm();
        // A VR session keeps its eye size (#316); only the perf sweep's live render scale may change it.
        if (Render.RenderDriver.UnplannedEyeResizes != resizeMark)
            Fail(
                $"eye textures resized {Render.RenderDriver.UnplannedEyeResizes - resizeMark} time(s) mid-session: a smaller size shows in a corner of the eye on SteamVR under Proton (#316)"
            );
        // vr.504 blocks every use while it runs; a sweep that failed or ran out of time must not leave it on.
        SelfTestInputPatch.BlockUse = false;
        Avatar.ItemHoldInfo.LogDrawnPlanes = false;
        // Before the verdict, so a step that timed out or threw still gets its whole-step verdicts and stops the
        // sampler; a skipped step writes none unless it set stepSkipJudged.
        if (stance)
        {
            var v = StanceJudges.End(stepSkip == null || !stepOk || stepSkipJudged);
            if (v.Fails != null)
            {
                if (stepOk)
                    Fail(v.Fails);
                else
                    failNote += "; " + v.Fails;
            }
            if (v.Notes != null)
            {
                stepNote = stepNote == null ? v.Notes : stepNote + "; " + v.Notes;
                // A judged skip records only stepSkip, so it carries the verdicts' notes too.
                if (stepSkipJudged && stepSkip != null)
                    stepSkip += "; " + v.Notes;
            }
        }
        LogStepFrames(id);
        if (
            Interact.PulseTrace.On
            && Interact.PulseTrace.Since(pulseMark, pulseFrom) is { Length: > 0 } pulses
        )
            Plugin.Log.LogInfo($"[selftest] {id} first pulses: {pulses}");
        yield return Guard(
            CheckAntiVeil(),
            Now + 2f,
            e =>
                Plugin.Log.LogWarning(
                    $"[selftest] {id} anti veil check: {(e == null ? "timeout" : e.Message)}"
                )
        );
        DrainModLog();
        // A step that lifts god mode or holds a campfire light (vr.12, vr.26) and ends early leaves both as they were.
        if (god && !SandboxActions.GodMode)
            SandboxActions.SetGodMode(true);
        SelfTestCampfirePatch.Hold = false;
        // Name the one cause a step cannot see: no runtime focus pauses input and holds the fade (vr.00).
        if (VRSession.Active && !VRSession.HasFocus && (!stepOk || stepSkip != null))
        {
            var cause = $"runtime focus lost ({XRBootstrapDriver.FocusSource})";
            if (stepOk)
                stepSkip += "; " + cause;
            else
                failNote += "; " + cause;
        }
        if (stepOk && stepSkip != null)
            report.Skip(id, WithExtras(stepSkip));
        else if (stepOk)
            report.End(true, Now, WithExtras(stepNote));
        else
            report.End(
                false,
                Now,
                WithExtras(
                    stepNote == null || stepNote == failNote ? failNote : failNote + "; " + stepNote
                )
            );
        int index = report.Steps.Count - 1;
        Record(index);
        filter?.MarkRun(id);
        yield return Guard(EndShots(index, id), Now + 6f, _ => { });
    }

    /// <summary>Names the step in the pulse log, which the first VR step opens next to the shots (deleted with them
    /// when a run starts). It stays open between steps, so a late pulse counts for the step before.</summary>
    void OpenPulseLog(string id)
    {
        Interact.PulseTrace.Step = id;
        if (pulseLogTried || !VRSession.Active || shotDir == null)
            return;
        pulseLogTried = true;
        try
        {
            // Flushed per line, so a crash still leaves the pulses so far.
            Interact.PulseTrace.Out = new StreamWriter(
                Path.Combine(shotDir, (MpDirectory != null ? "a-" : "") + PulseLog)
            )
            {
                AutoFlush = true,
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Plugin.Log.LogWarning(UserPath.Redact($"[selftest] no pulse log: {e.Message}"));
        }
    }

    static void ClosePulseLog()
    {
        Interact.PulseTrace.On = false;
        Interact.PulseTrace.Out?.Dispose();
        Interact.PulseTrace.Out = null;
    }

    const string PulseLog = "pulses.jsonl";

    bool pulseLogTried;

    /// <summary>What a step proved only from PeakXR's own records (<see cref="RecordOnly"/>).</summary>
    readonly List<string> recordOnly = new();

    /// <summary>Notes the step itself did not write (shot problems, pixel proofs), appended to its note.</summary>
    readonly List<string> stepExtras = new();

    /// <summary>
    /// Marks the running step as judged from what PeakXR writes about itself (a cue capture, a widget's own state)
    /// rather than from pixels or the game: the note says <c>record-only: ...</c>, so a reviewer weighs it.
    /// </summary>
    void RecordOnly(string what)
    {
        if (!recordOnly.Contains(what))
            recordOnly.Add(what);
    }

    string WithExtras(string note)
    {
        if (recordOnly.Count == 0 && stepExtras.Count == 0)
            return note;
        var sb = new StringBuilder(note ?? "");
        if (recordOnly.Count > 0)
            sb.Append(sb.Length > 0 ? "; " : "")
                .Append("record-only: ")
                .Append(string.Join(", ", recordOnly));
        foreach (var extra in stepExtras)
            sb.Append(sb.Length > 0 ? "; " : "").Append(extra);
        return sb.ToString();
    }

    static readonly ModLogTap modLog = new();

    /// <summary>
    /// Hands PeakXR's queued warnings and errors to the report: a running step owns them (an error fails it), between
    /// steps they only count. Main thread.
    /// </summary>
    void DrainModLog()
    {
        while (modLog.Lines.TryDequeue(out var e))
        {
            if ((e.Level & (LogLevel.Error | LogLevel.Fatal)) != 0)
                report.ModError(e.Text);
            else
                report.ModWarning(e.Text);
        }
    }

    /// <summary>
    /// PeakXR's own warnings and errors (<see cref="SelfTestReport.IsModLine"/>), queued for <see cref="DrainModLog"/>:
    /// BepInEx calls listeners on whatever thread logs. Left out: the harness's own lines, DebugLog's
    /// <c>[debug] uncaught exception</c> copies (<see cref="OnLog"/> already gave each exception to
    /// <c>report.Exception</c>, which excuses a vanilla one and fails the rest) and the <c>[xr.bootstrap]</c> start
    /// errors, which vr.00-session judges and notes (<see cref="Session"/>).
    /// </summary>
    sealed class ModLogTap : ILogListener
    {
        public readonly ConcurrentQueue<(LogLevel Level, string Text)> Lines = new();

        public void LogEvent(object sender, LogEventArgs eventArgs)
        {
            if ((eventArgs.Level & (LogLevel.Error | LogLevel.Fatal | LogLevel.Warning)) == 0)
                return;
            var text = eventArgs.Data?.ToString();
            bool error = (eventArgs.Level & (LogLevel.Error | LogLevel.Fatal)) != 0;
            if (SelfTestReport.IsModLine(eventArgs.Source?.SourceName, text, error))
                Lines.Enqueue((eventArgs.Level, text));
        }

        public void Dispose() { }
    }

    void OnStepFailure(Exception e)
    {
        if (e == null)
        {
            Fail("timeout");
            return;
        }
        Fail("threw");
        // A reflected game call wraps the real failure.
        if (e is System.Reflection.TargetInvocationException { InnerException: { } inner })
            e = inner;
        // The whole trace, inner exceptions included, goes to LogOutput.log; the step line names the first frame
        // that is not Unity's own throw helper (run 48 kept only ThrowHelper.ThrowNullReferenceException).
        Plugin.Log.LogWarning($"[selftest] {report.CurrentId} threw: {e}");
        report.Exception(
            $"{e.GetType().Name}: {e.Message} @ {SelfTestReport.ThrowSite(e.StackTrace)}"
        );
    }

    /// <summary>
    /// Steps a coroutine tree by hand, so an exception or a deadline ends only this tree; Unity would stop
    /// the whole script. <paramref name="fail"/> gets the exception, or null for the timeout.
    /// </summary>
    static IEnumerator Guard(IEnumerator root, float deadline, Action<Exception> fail)
    {
        var stack = new Stack<IEnumerator>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            if (Now > deadline)
            {
                fail(null);
                Unwind(stack);
                yield break;
            }
            var top = stack.Peek();
            bool more;
            object current = null;
            try
            {
                more = top.MoveNext();
                if (more)
                    current = top.Current;
            }
            catch (Exception e)
            {
                fail(e);
                Unwind(stack);
                yield break;
            }
            if (!more)
                stack.Pop();
            else if (current is IEnumerator nested)
                stack.Push(nested);
            else
                yield return current;
        }
    }

    /// <summary>Runs <paramref name="body"/>, nested coroutines included, calling <paramref name="sample"/> on every frame
    /// it waits for: a caller's own MoveNext sees only the top level, and not a body that waits inside a nested walk.</summary>
    static IEnumerator Sampled(IEnumerator body, Action sample)
    {
        var stack = new Stack<IEnumerator>();
        stack.Push(body);
        try
        {
            while (stack.Count > 0)
            {
                var top = stack.Peek();
                if (!top.MoveNext())
                    stack.Pop();
                else if (top.Current is IEnumerator nested)
                    stack.Push(nested);
                else
                {
                    sample();
                    yield return top.Current;
                }
            }
        }
        finally
        {
            Unwind(stack);
        }
    }

    /// <summary>
    /// Disposes a cut-off tree innermost first, so the steps' <c>finally</c> blocks still restore the settings
    /// and body state they changed; a timed-out step would otherwise leak them into every later step.
    /// </summary>
    static void Unwind(Stack<IEnumerator> stack)
    {
        while (stack.Count > 0)
        {
            try
            {
                (stack.Pop() as IDisposable)?.Dispose();
            }
            catch (Exception e)
            {
                // The step has already failed; a second report would overwrite its cause (or abort twice).
                Plugin.Log.LogWarning(
                    $"[selftest] cleanup after a cut-off step threw: {e.Message}"
                );
            }
        }
    }

    IEnumerator Until(Func<bool> condition, float seconds, string what)
    {
        float end = Now + seconds;
        while (!condition())
        {
            if (Now > end)
            {
                Fail(what);
                yield break;
            }
            yield return null;
        }
    }

    // Realtime: the offline pause menu sets timeScale to 0 (PauseMenuHandler.cs:21).
    static WaitForSecondsRealtime Wait(float seconds) => new(seconds);

    /// <summary>Shoots once no fade is drawn and no loading room is up, so a frame never shows a transition's
    /// black (a warp, a takeover blink, the room's hand-off) instead of the scene. Notes it when the view never
    /// cleared.</summary>
    IEnumerator ShotWhenClear(string name, float seconds)
    {
        yield return WaitFor(() => !VRSession.Active || ViewClear, seconds);
        if (VRSession.Active && !ViewClear)
            Note(
                $"view still faded ({FadeView.Alpha:0.00}, loading room {LoadingSpace.RoomUp}, eye guard black {Rig.RigDriver.EyeGuardBlack}) at the shot"
            );
        yield return Shot(name);
    }

    static bool ViewClear => FadeView.Alpha < 0.01f && !LoadingSpace.RoomUp;

    /// <summary>Counts the steps run, so a check that outlives its step (<see cref="EquipWeldCheck"/>) fails no other.</summary>
    int stepSerial;

    void Fail(string note)
    {
        if (stepOk)
            failNote = note;
        stepOk = false;
    }

    /// <summary>Housekeeping between steps: an exception here becomes a failed step instead of aborting the run.</summary>
    void Safe(string id, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            // Lines queued before the step opens belong between steps, not to this one.
            DrainModLog();
            report.Begin(id, Now);
            report.Exception($"{e.GetType().Name}: {e.Message} @ {FirstLine(e.StackTrace)}");
            report.End(false, Now, "threw");
            Record(report.Steps.Count - 1);
            EnqueueEndShot(report.Steps.Count - 1, id);
        }
    }

    void Skip(string id, string note)
    {
        DrainModLog();
        if (Filtered(id))
            return;
        report.Skip(id, note);
        filter?.MarkRun(id);
        Record(report.Steps.Count - 1);
        EnqueueEndShot(report.Steps.Count - 1, id);
    }

    void OnLog(string condition, string stackTrace, LogType type)
    {
        if (type == LogType.Exception)
            report.Exception(FirstLine(condition) + " @ " + FirstLine(stackTrace), stackTrace);
        else if (type is LogType.Error or LogType.Assert)
            report.Error(condition);
    }

    /// <summary>A patch error the guard caught never reaches Unity's log, so it fails the running step here. Between
    /// steps the guard's own error line already counts in mod-errors-between-steps.</summary>
    void OnGuarded(string site, Exception e)
    {
        if (report.CurrentId == null)
            return;
        report.Exception(
            $"guarded at {site}: {e.GetType().Name}: {e.Message} @ {SelfTestReport.ThrowSite(e.StackTrace)}",
            e.StackTrace
        );
    }

    /// <summary>A feature a guarded patch error degraded fails the run once, at its end, even when no step was
    /// running to catch the error (scene loads, between steps); so does one whose install failed (#170 item 8),
    /// unless it is VR-only and vr.06-features already reported it.</summary>
    void ReportDegraded()
    {
        if (degradedReported)
            return;
        degradedReported = true;
        bool featuresStep = false;
        foreach (var s in report.Steps)
            featuresStep |= s.Id == "vr.06-features" && !s.Skipped;
        foreach (var f in FeatureManager.Features)
        {
            string note;
            if (f.State == FeatureState.Active && f.FailureReason != null)
                note = f.FailureReason;
            else if (f.State == FeatureState.Failed && !(f.VROnly && featuresStep))
                note = "install failed: " + f.FailureReason;
            else
                continue;
            report.Begin("compat." + f.Id, Now);
            report.End(false, Now, note);
        }
    }

    bool degradedReported;

    void Record(int index)
    {
        float scale = WorldScaleNow;
        report.Steps[index].Scale = SelfTestReport.ScaleNote(stepScale, scale);
        // A step recorded without a run of its own (a skip) starts where the last one ended.
        stepScale = scale;
        // A note may carry a path under the home folder (#155): the account name never reaches either log.
        var line = UserPath.Redact(report.Line(index));
        Plugin.Log.LogInfo("[selftest] " + line);
        try
        {
            File.AppendAllText(logPath, line + "\n");
        }
        catch (IOException)
        {
            // The line is already in the BepInEx log; a locked report file must not stop the run.
        }
    }

    void Abort(string reason)
    {
        Plugin.Log.LogError("[selftest] script aborted: " + reason);
        Safe("dummy.despawn", DummyFriend.Despawn);
        report.Begin("script", Now);
        report.Exception(reason);
        report.End(false, Now, "aborted");
        Finish();
    }

    /// <summary>
    /// The scripted hands assume these defaults, which no step pins or skips on: a player's Toggle grip latches every
    /// scripted release, hand-relative walking steers by wherever a step left the hand, and the Panel binoculars have
    /// no eyepiece lens for vr.250. Every other setting goes to its default too (<see cref="PinDefaults"/>, not in hold
    /// mode, where a person uses the settings). All of it is put back at the run's end from one snapshot taken before
    /// any pin (run 10: ui.05 read a player's StaminaView, #18).
    /// </summary>
    void PinScriptedInput()
    {
        // Steps change settings in memory only: a run that crashes or is killed never leaves them in the player's file.
        bool save = Plugin.Settings.SaveOnConfigSet;
        Plugin.Settings.SaveOnConfigSet = false;
        var runSnapshot = TakeSnapshot();
        var cfgBytes = ReadCfg();
        // Registered before any pin, so a throw in one still puts saving and the earlier pins back.
        runRestore += () => RestoreRun(runSnapshot, save, cfgBytes);
        Pin("Interaction", "GripMode", GripMode.Hold);
        Pin("Locomotion", "MoveRelativeTo", "Head");
        Pin("Interaction.Binoculars", "Mode", "Lens");
        // Nobody pulls the trigger in a run; vr.456 turns it on for itself.
        Pin("Camera", "CalibrateHeightOnStart", false);
        if (!SelfTestFeature.Hold)
            PinDefaults();
        // After PinDefaults, which would put it back to the default.
        if (heldScale is { } scale)
            Pin("Interaction", "HeldItemScale", scale);
    }

    static void Pin<T>(string section, string key, T value)
    {
        if (!Plugin.Settings.TryGetEntry<T>(section, key, out var entry))
            return;
        var was = entry.Value;
        if (EqualityComparer<T>.Default.Equals(was, value))
            return;
        Plugin.Log.LogInfo($"[selftest] {section}.{key} {was} -> {value} for the run");
        // The run snapshot puts it back (RestoreRun).
        entry.Value = value;
    }

    void RestoreScriptedInput()
    {
        var restore = runRestore;
        runRestore = null;
        // One action (RestoreRun): the snapshot goes back with saving off, then the save switch, then one save.
        restore?.Invoke();
    }

    /// <summary>Rewrite the log with every step, the totals and the <c>[compat]</c> states, then quit.</summary>
    void Finish()
    {
        if (finished)
            return;
        finished = true;
        Safe("dummy.despawn", DummyFriend.Despawn);
        ClosePulseLog();
        // Before the put-back, which would otherwise count as changes.
        StopCoverage();
        RestoreScriptedInput();
        SelfTestInputPatch.HoldPrimary = false;
        SelfTestInputPatch.BlockUse = false;
        LocomotionInput.BodyFollows = true;
        // A deadline abort mid vr.623/vr.624 skips their own reset; a held game must still board.
        SelfTestStartGamePatch.Stub = false;
        Avatar.ItemHoldInfo.LogDrawnPlanes = false;
        // Hold mode keeps the offline sandbox for live-input tests; SandboxActions drops it once online.
        if (!SelfTestFeature.Hold)
            SandboxActions.Forced = false;
        VR.VRInput.TestOverride = null;

        ReportDegraded();
        DrainModLog();
        string totals = report.Totals();
        var sb = new StringBuilder(Header()).Append('\n');
        for (int i = 0; i < report.Steps.Count; i++)
            sb.Append(report.Line(i)).Append('\n');
        sb.Append(
            $"summary: {totals}, {(filter != null ? $"{filteredIds.Count} filtered, " : "")}{Now:0}s\n"
        );
        // Which stance keys still only record (StanceJudges.Asserting); the pre-push matrix wants "none".
        string notAsserting = StanceJudges.NotAssertingLine();
        sb.Append(notAsserting).Append('\n');
        sb.Append(FramesSummary()).Append('\n');
        if (coverage != null)
        {
            string covered = coverage.Summary();
            sb.Append(covered).Append('\n');
            Plugin.Log.LogInfo("[selftest] " + covered);
        }
        foreach (var f in FeatureManager.Features)
        {
            var reason = f.FailureReason == null ? "" : $" ({f.FailureReason})";
            sb.Append($"[compat] {f.Id, -24} {f.State}{reason}\n");
        }
        try
        {
            File.WriteAllText(logPath, sb.ToString());
        }
        catch (IOException e)
        {
            Plugin.Log.LogError("[selftest] cannot write the log: " + e.Message);
        }
        Plugin.Log.LogInfo(notAsserting);
        Plugin.Log.LogInfo($"[selftest] done: {totals}; quitting");
        StartCoroutine(Guard(AfterLog(), Now + 30f, _ => HoldOrQuit()));
    }

    /// <summary>
    /// After the log: waits for the shots on their way to disk, gives the queued ones that never ran a manifest line,
    /// rewrites the manifest with the verdicts, appends the shot and PeakXR-log totals, then holds or quits.
    /// </summary>
    IEnumerator AfterLog()
    {
        yield return DrainShots(10f);
        var shotLine = FinishShots();
        DrainModLog();
        try
        {
            // After the drain, so exceptions logged while the shots finished are in the count.
            File.AppendAllText(
                logPath,
                $"{shotLine}\n{report.SummaryModLine()}\nvanilla-exceptions: {report.VanillaExceptions}\noffline-ticket-exceptions: {report.OfflineTicketExceptions}\n"
            );
        }
        catch (IOException e)
        {
            Plugin.Log.LogError("[selftest] cannot append to the log: " + e.Message);
        }
        Plugin.Log.LogInfo("[selftest] " + shotLine + "; " + report.SummaryModLine());
        HoldOrQuit();
    }

    bool quitting;

    void HoldOrQuit()
    {
        if (quitting)
            return;
        quitting = true;
        if (SelfTestFeature.Hold)
        {
            Plugin.Log.LogInfo($"[selftest] hold: game stays up, quits in {HoldMinutes:0} min");
            StartCoroutine(HoldQuit());
            return;
        }
        Quit();
    }

    static IEnumerator HoldQuit()
    {
        yield return new WaitForSecondsRealtime(HoldMinutes * 60f);
        Quit();
    }

    static void Quit()
    {
        Application.Quit();
        // Quit can hang under Proton after the summary is written; a plain thread still runs then.
        new System.Threading.Thread(() =>
        {
            System.Threading.Thread.Sleep(5000);
            System.Diagnostics.Process.GetCurrentProcess().Kill();
        })
        {
            IsBackground = true,
        }.Start();
    }

    // ---------------------------------------------------------------- helpers

    static string Header() =>
        $"PeakXR self-test {MyPluginInfo.PLUGIN_VERSION}, game {Application.version}, "
        + $"VR {VR.VRSession.Active}, start {VR.VRSession.Start}, {DateTime.UtcNow.ToString("u", CultureInfo.InvariantCulture)}";

    /// <summary>The <c>vr.*</c> steps that also run flat (<see cref="VRRun"/> false).</summary>
    static readonly string[] FlatVRSteps =
    [
        "vr.274-own-head-hidden",
        "vr.390-walk-legs-flat",
        "vr.631-rocket-flight-flat",
    ];

    /// <summary>The first known VR-only step <paramref name="parsed"/> selects, or null.</summary>
    static string FirstVROnly(StepFilter parsed)
    {
        foreach (var id in SelfTestIds.Known)
            if (
                (
                    id.StartsWith("vr.", StringComparison.Ordinal)
                    || id.StartsWith(MpSteps.DummyPrefix, StringComparison.Ordinal)
                )
                && Array.IndexOf(FlatVRSteps, id) < 0
                && parsed.Matches(id)
            )
                return id;
        return null;
    }

    static bool InScene(string name) =>
        SceneManager.GetActiveScene().name.Contains(name, StringComparison.Ordinal);

    static string FirstLine(string text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        int nl = text.IndexOf('\n', StringComparison.Ordinal);
        return (nl >= 0 ? text.Substring(0, nl) : text).Trim();
    }

    /// <summary>A ray against terrain and map colliders, triggers ignored: the cast the game's climbing uses.</summary>
    static bool Terrain(Vector3 from, Vector3 dir, float range, out RaycastHit hit) =>
        Physics.Raycast(
            from,
            dir,
            out hit,
            range,
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        );

    /// <summary>Spawns the item named <paramref name="fragment"/> at <paramref name="at"/>, held still (kinematic) and
    /// cleaned up after the step; null after a <see cref="Fail"/>.</summary>
    Item SpawnTestItem(string fragment, Vector3 at)
    {
        var prefab = FindItem(SandboxActions.Items, fragment);
        if (prefab == null || !SandboxActions.SpawnItemAt(prefab, at))
        {
            Fail(prefab == null ? $"no {fragment} item" : SandboxActions.LastMessage);
            return null;
        }
        spawned.Add(SandboxActions.LastSpawned);
        var world =
            SandboxActions.LastSpawned != null
                ? SandboxActions.LastSpawned.GetComponent<Item>()
                : null;
        if (world == null)
        {
            Fail($"spawned {fragment} has no Item");
            return null;
        }
        if (world.rig != null)
            world.rig.isKinematic = true;
        return world;
    }

    static Item HeldItem()
    {
        var c = Character.localCharacter;
        return c != null && c.data != null ? c.data.currentItem : null;
    }

    static bool Holding(Item item)
    {
        var held = HeldItem();
        return held != null && held.itemID == item.itemID;
    }

    /// <summary>The item named exactly <paramref name="fragment"/>, else the first whose name contains it. "Compass"
    /// matched "Cheat Compass" first, whose use warps to Caldera (Action_WarpToBiome.cs:33) and shut the beach
    /// segment for the rest of VR run 27.</summary>
    static Item FindItem(IReadOnlyList<Item> items, string fragment)
    {
        foreach (var item in items)
        {
            if (string.Equals(item.name, fragment, StringComparison.OrdinalIgnoreCase))
                return item;
        }
        var terms = NameFilter.Parse(fragment);
        foreach (var item in items)
        {
            if (NameFilter.Matches(item.name, terms))
                return item;
        }
        return null;
    }

    /// <summary>A row of slots 2.5 m ahead of the player, across the view.</summary>
    static void PlaceRow(System.Numerics.Vector3[] positions)
    {
        if (Character.localCharacter == null)
            return;
        var o = SandboxActions.FrontPoint(2.5f) + Vector3.up * 0.5f;
        var f =
            MainCamera.instance != null ? MainCamera.instance.transform.forward : Vector3.forward;
        SpawnLayout.Grid(
            positions,
            new System.Numerics.Vector3(o.x, o.y, o.z),
            new System.Numerics.Vector3(f.x, 0f, f.z),
            0.8f,
            RowSize
        );
    }

    void Despawn()
    {
        // The sandbox test wall a climb or piton step stood up (FindWall offline, 5e25a82) goes with the step: left
        // 3 m ahead of the home spot it blocked a projectile mob, left a body ungrounded and stalled a crouch (run 61).
        SandboxActions.RemoveWall();
        foreach (var go in spawned)
            DespawnOne(go);
        spawned.Clear();
    }

    /// <summary>Removes one spawned object; an AntiSphere that holds the local player ends its anti effect first.</summary>
    static void DespawnOne(GameObject go)
    {
        if (go == null)
            return;
        try
        {
            // Destroying a bubble skips AntiSphere.Delete (Peak/AntiSphere.cs:159-169), the only path that ends the
            // effect for everyone inside: vr.350's bubble, torn down by hands.despawn (Hands.cs:127), left its veil on.
            var me = Character.localCharacter;
            if (me != null)
                foreach (var sphere in go.GetComponentsInChildren<global::Peak.AntiSphere>(true))
                {
                    var held = AntiHeld(sphere);
                    var gui = GUIManager.instance;
                    if (held != null && held.Remove(me) && gui != null)
                        gui.EndAnti();
                }
            var view = go.GetComponent<PhotonView>();
            if (view != null && (view.IsMine || PhotonNetwork.IsMasterClient))
                PhotonNetwork.Destroy(go);
            else
                Destroy(go);
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"[selftest] despawn {go.name}: {e.Message}");
        }
    }

    static HarmonyLib.AccessTools.FieldRef<global::Peak.AntiSphere, List<Character>> antiHeld;

    /// <summary>The characters a bubble holds in its anti effect (private <c>ACTIVE_CHARACTERS</c>,
    /// Peak/AntiSphere.cs:11); null when the field moved.</summary>
    static List<Character> AntiHeld(global::Peak.AntiSphere sphere)
    {
        try
        {
            antiHeld ??= GameMember.Field<global::Peak.AntiSphere, List<Character>>(
                "ACTIVE_CHARACTERS"
            );
            return antiHeld(sphere);
        }
        catch (MissingFieldException)
        {
            return null;
        }
    }

    /// <summary>
    /// Ends an anti-gravity veil that outlived every bubble holding the player, and says so in the step's note: a
    /// bubble destroyed without <c>AntiSphere.Delete</c> leaves <c>GUIManager.antiSVFX</c> on for every later step
    /// (130 steps after vr.350 in the 2026-11-13 run). Waits up to 1.2 s first, so a fade already ending
    /// (<c>ScreenVFX.duration</c> 0.5 s, 1 s with photosensitivity, ScreenVFX.cs:29-31) is not reported. Never fails.
    /// </summary>
    IEnumerator CheckAntiVeil()
    {
        var gui = GUIManager.instance;
        if (gui == null || !AntiVeilOn(gui.antiSVFX))
            yield break;
        var me = Character.localCharacter;
        foreach (var sphere in FindObjectsByType<global::Peak.AntiSphere>(FindObjectsSortMode.None))
        {
            var held = AntiHeld(sphere);
            if (held != null && me != null && held.Contains(me))
                yield break;
        }
        yield return WaitFor(() => gui == null || !AntiVeilOn(gui.antiSVFX), 1.2f);
        if (gui == null || !AntiVeilOn(gui.antiSVFX))
            yield break;
        float i = gui.antiSVFX.renderer.sharedMaterial.GetFloat(PoisonIntensityId);
        var text = F(
            $"anti-gravity veil on with no bubble around the player (antiSVFX {i:0.00}), left by this step or the previous step's teardown; ended it"
        );
        stepExtras.Add(text);
        Plugin.Log.LogWarning("[selftest] " + text);
        gui.EndAnti();
    }

    /// <summary>The anti veil quad is active and drawn at 0.05 or more. <c>sharedMaterial</c> is the instance
    /// <c>ScreenVFX</c> tweens once it has used <c>renderer.material</c>, and reading it makes no copy.</summary>
    static bool AntiVeilOn(ScreenVFX fx) =>
        fx != null
        && fx.gameObject.activeInHierarchy
        && fx.renderer != null
        && fx.renderer.sharedMaterial != null
        && fx.renderer.sharedMaterial.GetFloat(PoisonIntensityId) >= 0.05f;

    /// <summary>Mobs can still kill or knock out through god mode (falls into the void, scripted grabs).</summary>
    static void Recover()
    {
        var c = Character.localCharacter;
        if (c != null && c.data != null && (c.data.dead || c.data.fullyPassedOut))
            SandboxActions.Revive();
    }

    static void ClosePause() => GamePause.ClosePause();
}
