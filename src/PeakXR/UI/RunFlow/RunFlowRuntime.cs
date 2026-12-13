using System;
using System.Collections;
using PeakXR.Comfort;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Interact;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.UI.Menu;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zorro.Core;

namespace PeakXR.UI.RunFlow;

/// <summary>
/// Drives every scripted run transition as fade-out, stable black hold, fade-in (one
/// <see cref="RunFlowFade"/> per transition kind, each its own <see cref="VRFade"/> owner), the
/// summit portal fade ramp, shake-replacing controller rumble and the "any button" check for the
/// credits. Patches only report events here; all timing lives in this object.
/// </summary>
internal sealed class RunFlowRuntime : MonoBehaviour
{
    private const float MinWarpDistance = 1.5f;
    private const float PortalRumble = 0.4f;

    /// <summary>Seconds the world rumble must stay at 0 before the next rise plays a burst again.</summary>
    private const float RumbleRearm = 1f;

    /// <summary>One transition kind; the instance itself is the <see cref="VRFade"/> owner.</summary>
    private sealed class Channel
    {
        public readonly string Name;
        public readonly RunFlowFade Fade;
        public readonly Func<bool> Busy;
        public bool LoggedTimeout;

        public Channel(string name, RunFlowFade fade, Func<bool> busy)
        {
            Name = name;
            Fade = fade;
            Busy = busy;
        }

        public override string ToString() => "ui.runflow " + Name;
    }

    private static RunFlowRuntime instance;

    private readonly object portalOwner = new FadeOwner("ui.runflow portal");
    private readonly RunFlowRumble rumble = new();
    private readonly AnalogButton leftTrigger = new();
    private readonly AnalogButton rightTrigger = new();
    private readonly ButtonEdge leftPrimary = new();
    private readonly ButtonEdge rightPrimary = new();
    private readonly ButtonEdge leftSecondary = new();
    private readonly ButtonEdge rightSecondary = new();

    private RunFlowSettings cfg;
    private Channel warp;
    private Channel segment;
    private Channel runEnd;
    private Channel credits;
    private Channel beach;
    private Channel[] channels;
    private CinemaScreen cinema;
    private bool cinemaRunning;

    private readonly SegmentSwapGate segmentGate = new();
    private bool segmentBusy;
    private PeakHandler peak;
    private bool creditsBlack;
    private Character beachCharacter;
    private bool beachPending;
    private readonly BeachWake wake = new();
    private bool portalFading;
    private bool rumbleArmed = true;
    private float rumbleQuiet;
    private int anyButtonFrame = -1;
    private bool wasActive;

    /// <summary>True while the win credits wait for a key press (PeakHandler.cs:228-257).</summary>
    public static bool CreditsWaiting { get; private set; }

    /// <summary>Unscaled seconds since the credits started (PeakHandler.cs:229-231 ignores keys for 20 s).</summary>
    internal static float CreditsAge { get; private set; }

    /// <summary>The cinema screen shows a camera feed now; the self-test checks it stays off unless chosen.</summary>
    internal static bool CinemaShowing =>
        instance != null && instance.cinemaRunning && instance.cinema.Showing;

    /// <summary>A campfire segment swap is armed or holding its fade; the self-test watches the fade through it.</summary>
    internal static bool SegmentPending =>
        instance != null && (instance.segmentGate.Armed || instance.segmentBusy);

    /// <summary>Frame of the last <see cref="OnSegmentSwap"/>, or -1 (self-test: the swap's view jump).</summary>
    internal static int LastSegmentSwapFrame { get; private set; } = -1;

    /// <summary>World-shake rumbles played (self-test).</summary>
    internal static int WorldRumbles { get; private set; }

    /// <summary>Unscaled time the last beach wake-up started, or -1 (self-test: seeds its copy of the wake rule).</summary>
    internal static float WakeStartedAt { get; private set; } = -1f;

    private static bool? comfortViewpoint;

    /// <summary>
    /// The VR view is already in the cutscene's 3D scene, so no cinema screen or black hold. comfort.events reports
    /// it during the cutscene (<see cref="RunFlowFeature.CutsceneViewHandled"/>) but not while the credits roll, and
    /// rig.camera keeps the view at the credits camera then too: the cinema screen showed the same shot inside the
    /// view (a flat screen over the world, user report). So with comfort.events' CutsceneView other than Screen the
    /// credits and the airport load after them stay in the scene (ui.menu's loading room takes the load).
    /// </summary>
    private static bool ViewInScene
    {
        get
        {
            if (RunFlowFeature.CutsceneViewHandled)
                return true;
            // Resolved once: comfort.events installs after ui.runflow (Order 60 vs 54).
            comfortViewpoint ??= FeatureManager.IsActive<PeakXR.Comfort.ComfortEventsFeature>();
            return comfortViewpoint.Value
                && PeakXR.Comfort.ComfortEventsConfig.Cutscene
                    != PeakXR.Comfort.CutsceneView.Screen;
        }
    }

    /// <summary>True on a frame where any VR trigger, primary or secondary button went down.</summary>
    public static bool AnyButtonPressedThisFrame =>
        instance != null && instance.anyButtonFrame == Time.frameCount;

    public static void Create(RunFlowSettings cfg)
    {
        var go = new GameObject("PeakXR_RunFlow");
        DontDestroyOnLoad(go);
        var runtime = go.AddComponent<RunFlowRuntime>();
        runtime.Init(cfg);
        instance = runtime;
    }

    private void Init(RunFlowSettings settings)
    {
        cfg = settings;
        warp = new Channel(
            "warp",
            new RunFlowFade
            {
                FadeOutSeconds = 0f,
                MinHoldSeconds = 0.25f,
                MaxHoldSeconds = 4f,
                FadeInSeconds = 0.35f,
            },
            LocalWarping
        );
        segment = new Channel(
            "segment",
            new RunFlowFade
            {
                FadeOutSeconds = 0.5f,
                MinHoldSeconds = 0.3f,
                MaxHoldSeconds = 12f,
                FadeInSeconds = 0.8f,
            },
            () => segmentBusy
        );
        runEnd = new Channel(
            "run end",
            new RunFlowFade
            {
                FadeOutSeconds = 0f,
                MinHoldSeconds = 0.6f,
                MaxHoldSeconds = 45f,
                FadeInSeconds = 0.8f,
            },
            CutsceneBusy
        );
        credits = new Channel(
            "credits",
            new RunFlowFade
            {
                FadeOutSeconds = 0.6f,
                MinHoldSeconds = 1f,
                MaxHoldSeconds = 90f,
                FadeInSeconds = 0.5f,
            },
            () => creditsBlack && !LoadingScreenHandler.loading && !cinema.Showing
        );
        beach = new Channel(
            "beach",
            new RunFlowFade
            {
                FadeOutSeconds = 0f,
                MinHoldSeconds = 0.5f,
                MaxHoldSeconds = 10f,
                FadeInSeconds = 1.5f,
            },
            () => wake.Active
        );
        channels = new[] { warp, segment, runEnd, credits, beach };
        cinema = new CinemaScreen(cfg);
    }

    private void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
        LoadingScreenHandler.OnLoadingStart += OnLoadingStart;
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        LoadingScreenHandler.OnLoadingStart -= OnLoadingStart;
        cinema?.Disable();
        ClearAll();
    }

    private void Update()
    {
        if (!VRSession.Active)
        {
            if (wasActive)
                ClearAll();
            wasActive = false;
            return;
        }
        wasActive = true;
        var dt = Time.unscaledDeltaTime;
        UpdateButtons(dt);
        UpdateSegmentWatch();
        UpdateWake(dt);
        UpdateBeach();
        UpdateCinema();
        foreach (var channel in channels)
            Tick(channel, dt);
        UpdateRumble(dt);
    }

    /// <summary>The run-start wake-up waits to be shown (Fade mode) and the body still lies on the sand. ui.menu
    /// keeps its loading room up meanwhile, so the room hands over straight to the scene instead of to black.</summary>
    public static bool BeachWaking =>
        instance != null && instance.beachPending && instance.wake.Active;

    // ---- events reported by the patches ----

    /// <summary>Character.WarpPlayer on the local character (Character.cs:1899).</summary>
    public static void OnLocalWarp(Character character, Vector3 target)
    {
        if (instance == null || !VRSession.Active || !instance.cfg.FadeOnWarp.Value)
            return;
        // Warps inside a loading screen (void trip, spawn) are already covered by ui.menu's loading space.
        if (LoadingScreenHandler.loading)
            return;
        if ((target - character.Center).sqrMagnitude < MinWarpDistance * MinWarpDistance)
            return;
        Request(instance.warp, snap: true);
    }

    /// <summary>MapHandler.GoToSegment advancing (MapHandler.cs:680-684).</summary>
    public static void OnSegmentAdvance()
    {
        if (instance == null || !VRSession.Active || !instance.cfg.FadeOnSegmentChange.Value)
            return;
        instance.segmentGate.Arm(Time.unscaledTime);
    }

    /// <summary>OrbFogHandler.WaitForFogCatchUp ended (OrbFogHandler.cs:145): the segment swap waits on it and
    /// follows 1 s later (MapHandler.cs:705-714), so the fade starts now, however long the fog took.</summary>
    public static void OnFogCaughtUp()
    {
        if (instance != null && instance.segmentGate.FogCaughtUp())
            instance.StartSegmentHold(snap: false);
    }

    /// <summary>MapHandler.ActivateCurrentSegment, the segment swap itself (MapHandler.cs:712-714): an armed swap
    /// whose fade has not started goes black at once, so it never shows.</summary>
    public static void OnSegmentSwap()
    {
        LastSegmentSwapFrame = Time.frameCount;
        if (instance != null && instance.segmentGate.Swap())
            instance.StartSegmentHold(snap: true);
    }

    private void StartSegmentHold(bool snap)
    {
        segmentBusy = true;
        Request(segment, snap);
    }

    /// <summary>MountainProgressHandler.SetSegmentComplete, the title-card trigger (MapHandler.cs:830).</summary>
    public static void OnSegmentTitle()
    {
        if (instance != null)
            instance.segmentBusy = false;
    }

    /// <summary>Character.RPCEndGame (Character.cs:933), before windows close and the mode switches.</summary>
    public static void OnRunEnd()
    {
        if (instance == null || !VRSession.Active || !instance.cfg.FadeOnRunEnd.Value)
            return;
        instance.peak = Singleton<PeakHandler>.Instance;
        Request(instance.runEnd, snap: true);
    }

    /// <summary>PeakHandler.EndScreenComplete (PeakHandler.cs:223): the end screen closes and the credits start.</summary>
    public static void OnCreditsStart(PeakHandler handler)
    {
        CreditsWaiting = true;
        CreditsAge = 0f;
        if (
            instance == null
            || !VRSession.Active
            || !instance.cfg.BlackDuringCutscene.Value
            || ViewInScene
            || !handler.isPlayingCinematic
            || instance.cinema.Showing
        )
            return;
        instance.creditsBlack = true;
        Request(instance.credits, snap: false);
    }

    /// <summary>Character.StartPassedOutOnTheBeach (Character.cs:2080) in Fade mode: hold black once loading ends.</summary>
    public static void OnBeachWakeup(Character character)
    {
        if (instance == null || !VRSession.Active)
            return;
        instance.beachCharacter = character;
        // One budget from the spawn for the room and the black hold together.
        instance.wake.Start();
        WakeStartedAt = Time.unscaledTime;
        instance.beach.Fade.MaxHoldSeconds = BeachWake.Budget;
        // Inside a loading screen ui.menu's loading room is showing: it stays up while the body lies there.
        if (LoadingScreenHandler.loading)
            instance.beachPending = true;
        else
            Request(instance.beach, snap: true);
    }

    /// <summary>A world event that adds a Perlin camera shake in flat play.</summary>
    public static void Rumble(float shakeAmount, float seconds)
    {
        if (instance == null || !VRSession.Active)
            return;
        instance.rumble.Add(RunFlowRumble.FromShake(shakeAmount, 1f), seconds);
    }

    /// <summary>Same as <see cref="Rumble"/>, after a scaled-time delay matching the game's coroutine.</summary>
    public static void RumbleAfter(float delay, float shakeAmount, float seconds)
    {
        if (instance == null || !VRSession.Active)
            return;
        instance.StartCoroutine(DelayedRumble(delay, shakeAmount, seconds));
    }

    /// <summary>Summit portal hold (PeakGatePortal.cs:95-121): fade follows the hold progress.
    /// Returns whether the VR replacement is active, so the caller mutes the warp volumes.</summary>
    public static bool PortalProgress(float progress, bool finished)
    {
        if (instance == null)
            return false;
        if (!VRSession.Active || !instance.cfg.PortalFade.Value)
        {
            instance.ClearPortal();
            return false;
        }
        // After the cast the run-end fade (snapped black inside RPCEndGame) owns the screen.
        if (finished || progress <= 0.001f)
            instance.ClearPortal();
        else
        {
            VRFade.Set(instance.portalOwner, progress);
            instance.portalFading = true;
            instance.rumble.Add(progress * PortalRumble, 0.2f);
        }
        return true;
    }

    // ---- per-frame work ----

    private static void Request(Channel channel, bool snap)
    {
        channel.LoggedTimeout = false;
        channel.Fade.Request(snap ? 1f : 0f);
        if (snap)
            FadeView.Snap(1f);
        VRFade.Set(channel, channel.Fade.Alpha);
    }

    private static void Tick(Channel channel, float dt)
    {
        if (!channel.Fade.Active)
            return;
        var alpha = channel.Fade.Update(dt, channel.Busy());
        if (channel.Fade.TimedOut && !channel.LoggedTimeout)
        {
            channel.LoggedTimeout = true;
            Plugin.Log.LogWarning($"[ui.runflow] {channel.Name} fade hold timed out; fading in");
        }
        if (channel.Fade.Active)
            VRFade.Set(channel, alpha);
        else
            VRFade.Clear(channel);
    }

    private void UpdateSegmentWatch()
    {
        // Only an advance whose swap never comes is dropped; a slow fog keeps it armed.
        if (segmentGate.Expired(Time.unscaledTime))
            Plugin.Log.LogInfo("[ui.runflow] segment advance armed but no swap came: disarmed");
    }

    private void UpdateBeach()
    {
        if (!beachPending || LoadingScreenHandler.loading || LoadingSpace.RoomUp)
            return;
        beachPending = false;
        // The room waited for the wake-up (BeachWaking): black only for what is left of the shared budget, if
        // anything. ui.menu has just faded out of the room, so no snap is needed.
        if (!wake.Active)
            return;
        beach.Fade.MaxHoldSeconds = wake.Remaining;
        Request(beach, snap: false);
    }

    private void UpdateWake(float dt)
    {
        var c = beachCharacter;
        if (c == null)
        {
            wake.Stop();
            return;
        }
        var hip = c.refs.hip != null ? c.refs.hip.Rig : null;
        var speed = hip != null ? hip.linearVelocity.magnitude : 0f;
        wake.Update(dt, BeachFalling(), c.data.isGrounded, speed);
    }

    private void UpdateButtons(float dt)
    {
        leftTrigger.Update(VRInput.Left.Trigger, dt);
        rightTrigger.Update(VRInput.Right.Trigger, dt);
        leftPrimary.Update(VRInput.Left.Primary, dt);
        rightPrimary.Update(VRInput.Right.Primary, dt);
        leftSecondary.Update(VRInput.Left.Secondary, dt);
        rightSecondary.Update(VRInput.Right.Secondary, dt);
        if (
            leftTrigger.Pressed
            || rightTrigger.Pressed
            || leftPrimary.Pressed
            || rightPrimary.Pressed
            || leftSecondary.Pressed
            || rightSecondary.Pressed
        )
            anyButtonFrame = Time.frameCount;
        if (CreditsWaiting)
            UpdateCreditsSkip(dt);
    }

    /// <summary>
    /// WS-R14: a press in the credits' first 20 s does nothing (TooSoon at that hand); the moment skipping starts to
    /// work, the off hand gets a contact tick and the notice note sounds at the head.
    /// </summary>
    private void UpdateCreditsSkip(float dt)
    {
        float before = CreditsAge;
        CreditsAge += dt;
        if (CreditsSkip.BecameReady(before, CreditsAge))
        {
            Affordance.Contact(VRInput.OffHandLeft);
            // The rig's head: the game's camera is off during the cutscene (PeakHandler.cs:77), Camera.main its camera.
            var rig = VRRig.Instance;
            if (rig != null && rig.Head != null)
                Affordance.Play(CueSound.Notice, rig.Head.position);
            return;
        }
        if (!AnyButtonPressedThisFrame || !CreditsSkip.TooSoon(CreditsAge))
            return;
        bool left = leftTrigger.Pressed || leftPrimary.Pressed || leftSecondary.Pressed;
        Affordance.DenyAtHand(left, DenyReason.TooSoon);
    }

    /// <summary>A world shake (rising lava or gloom, freed soul, portal) is felt as one RUMBLE burst on the off hand
    /// when the rumble rises from 0, re-armed after <see cref="RumbleRearm"/> at 0. The hidden ShakeHaptics only
    /// gates it (0 = off); the menu-tick switch does not.</summary>
    private void UpdateRumble(float dt)
    {
        // A world shake is a comfort-events Shake: the same Intensity and Haptics/treatment gate scale it
        // (ComfortPolicy.Resolve at full magnitude is that gate times Intensity).
        var gate = ComfortPolicy
            .Resolve(
                ComfortEvent.Shake,
                ComfortEventsConfig.Treatment(ComfortEvent.Shake),
                1f,
                ComfortEventsConfig.Intensity,
                ComfortEventsConfig.Haptics
            )
            .Haptic;
        var amplitude = rumble.Update(dt) * gate;
        if (amplitude < 0.01f)
        {
            rumbleQuiet += dt;
            if (rumbleQuiet >= RumbleRearm)
                rumbleArmed = true;
            return;
        }
        rumbleQuiet = 0f;
        if (!rumbleArmed)
            return;
        rumbleArmed = false;
        if (cfg.ShakeHaptics.Value > 0f)
        {
            WorldRumbles++;
            Haptics.Play(
                VRInput.OffHandLeft,
                HapticVocabulary.Rumble(ComfortPulses.Felt * amplitude, HapticVocabulary.MaxBurst)
            );
        }
    }

    private static IEnumerator DelayedRumble(float delay, float shakeAmount, float seconds)
    {
        yield return new WaitForSeconds(delay);
        Rumble(shakeAmount, seconds);
    }

    /// <summary>Cutscene cameras on the cinema screen while the win cutscene or the credits run
    /// (PeakHandler.isPlayingCinematic, set in PrepareEndCutscene L66 and never cleared before the
    /// scene unloads). Kept through the airport loading screen so the restored scene camera never
    /// renders to the headset; stopped on scene load.</summary>
    private void UpdateCinema()
    {
        var handler = Singleton<PeakHandler>.Instance;
        var wanted =
            cfg.CutsceneScreen.Value
            && !ViewInScene
            && ((handler != null && handler.isPlayingCinematic) || CreditsWaiting);
        if (wanted)
        {
            cinemaRunning = true;
            cinema.Tick(VRRig.Instance);
        }
        else
            StopCinema();
    }

    private void StopCinema()
    {
        if (!cinemaRunning)
            return;
        cinemaRunning = false;
        cinema.Stop();
    }

    // ---- hold conditions ----

    private static bool LocalWarping()
    {
        var character = Character.localCharacter;
        return character != null && character.warping;
    }

    /// <summary>Black while the win cutscene's scene cameras run, until the end screen opens
    /// (PeakHandler.cs:64-131) or the cinema screen shows the cutscene. Losses open the end screen at
    /// once, so this is false for them.</summary>
    private bool CutsceneBusy()
    {
        if (
            !cfg.BlackDuringCutscene.Value
            || ViewInScene
            || cinema.Showing
            || peak == null
            || !peak.isPlayingCinematic
        )
            return false;
        var gui = GUIManager.instance;
        return gui == null || gui.endScreen == null || !gui.endScreen.isOpen;
    }

    /// <summary>Character lies on the sand: passedOutOnTheBeach (3 s) and the Fall(7) ragdoll (Character.cs:2084-2085).</summary>
    private bool BeachFalling() =>
        beachCharacter != null
        && (beachCharacter.data.passedOutOnTheBeach > 0f || beachCharacter.data.fallSeconds > 0f);

    // ---- resets ----

    private void OnLoadingStart(string sceneName) => EndTransitions();

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        EndTransitions();
        CreditsWaiting = false;
        beachPending = false;
        beachCharacter = null;
        wake.Stop();
        rumble.Reset();
        StopCinema();
    }

    /// <summary>A level switch takes over (ui.menu fades into its loading space): end every hold.</summary>
    private void EndTransitions()
    {
        segmentGate.Reset();
        segmentBusy = false;
        creditsBlack = false;
        peak = null;
        if (channels != null)
            foreach (var channel in channels)
                channel.Fade.Release();
        ClearPortal();
    }

    private void ClearAll()
    {
        if (channels == null)
            return;
        foreach (var channel in channels)
        {
            channel.Fade.Reset();
            VRFade.Clear(channel);
        }
        ClearPortal();
        rumble.Reset();
        StopCinema();
    }

    private void ClearPortal()
    {
        if (!portalFading)
            return;
        portalFading = false;
        VRFade.Clear(portalOwner);
    }
}
