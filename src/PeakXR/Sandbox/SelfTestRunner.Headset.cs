using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Comfort;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Interact.Climb;
using PeakXR.Render;
using PeakXR.Rig;
using PeakXR.UI.Common;
using PeakXR.VR;
using PeakXR.XR;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.XR;
using UnityEngine.Rendering.Universal;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.260-headset-off</c>: the headset taken off and put back on. Chosen by name (<c>-peakxr-selftest-only</c>) it
/// waits for a real one from outside (SteamVrMcp's <c>set_proximity</c>, or a person): a focus loss, a session state
/// other than FOCUSED, or the wear sensor reading off, then for all three back. In a full run nobody is there to do it,
/// so it writes the states a runtime reports for it (VISIBLE, SYNCHRONIZED, STOPPING, IDLE, READY and back to FOCUSED)
/// into <see cref="XRSessionState"/>, where the backend writes them. Either way, while off the local player's input
/// pauses under the focus fade, and once back on VR is still active, the fade and input are back and the head
/// camera renders in stereo.
/// </summary>
internal sealed partial class SelfTestRunner
{
    const string HeadsetOffId = "vr.260-headset-off";

    /// <summary>The OpenXR states of a headset taken off (Meta's runtime: Khronos forum, "Resuming application after
    /// removing headset") and put back on, as XrSessionState numbers.</summary>
    static readonly int[] HeadsetOffStates = { 4, 3, 6, 1 };
    static readonly int[] HeadsetOnStates = { 2, 3, 4, 5 };

    /// <summary>Live mode: the step was chosen by name, so someone outside drives the headset.</summary>
    bool HeadsetOffLive => filter != null && filter.Matches(HeadsetOffId);

    /// <summary>
    /// After the wait for focus and a clear view: false, with the step's SKIP or failure set, when there is nothing to
    /// start from (#170 item 11: the wait used to be judged on focus alone). No focus, or a headset not worn whose
    /// focus fade holds, is not applicable; a worn headset with focus whose view never cleared is a setup failure.
    /// </summary>
    bool ClearToStart()
    {
        if (!VRSession.HasFocus)
        {
            stepSkip = $"no runtime focus to start from ({XRBootstrapDriver.FocusSource})";
            return false;
        }
        if (FadeView.Alpha < 0.01f)
            return true;
        if (XRBootstrapDriver.UserPresent == false || XRBootstrapDriver.TakenOff)
            stepSkip = $"headset not worn to start from ({XRBootstrapDriver.FocusSource})";
        else
            SetupFailed(
                F(
                    $"view never cleared to start from (drawn {FadeView.Alpha:0.00}, target {VRFade.Target:0.00})"
                )
            );
        return false;
    }

    IEnumerator HeadsetOffCheck()
    {
        var fails = new List<string>();
        var notes = new List<string>();
        var seen = new List<string>();
        bool stopped = false;
        void Watch()
        {
            string now = $"{XRBootstrapDriver.FocusSource}, wear sensor {Worn()}";
            if (seen.Count == 0 || seen[seen.Count - 1] != now)
                seen.Add(now);
            stopped |= !VRSession.Active;
        }
        // Focus covers every OpenXR state but FOCUSED (XRFocus.Focused).
        static bool Off() => !VRSession.HasFocus || XRBootstrapDriver.UserPresent == false;

        yield return WaitFor(() => VRSession.HasFocus && FadeView.Alpha < 0.01f, 10f);
        if (!ClearToStart())
            yield break;

        int savedState = XRSessionState.OpenXRState;
        bool savedLost = XRSessionState.OpenVRFocusLost;
        bool savedIdle = XRSessionState.OpenVRIdle;
        bool live = HeadsetOffLive;
        try
        {
            var before = HandGaps();
            notes.Add(BeforeNote(before));
            if (live)
            {
                Plugin.Log.LogInfo($"[selftest] {HeadsetOffId}: take the headset off now");
                float end = Now + 120f;
                while (!Off() && Now < end)
                {
                    Watch();
                    yield return null;
                }
                if (!Off())
                {
                    Fail(
                        $"nothing changed within 120 s of the prompt: focus, session state and wear sensor all still on ({XRBootstrapDriver.FocusSource}, wear sensor {Worn()})"
                    );
                    yield break;
                }
                Plugin.Log.LogInfo(
                    $"[selftest] {HeadsetOffId}: headset off seen ({XRBootstrapDriver.FocusSource}, wear sensor {Worn()})"
                );
                // Judged while still off (a runtime that reports only the wear sensor loses focus once the sensor has
                // read worn, XRBootstrapDriver.TakenOff), and only then asked back on: asked at once, the rig driver
                // (tools/rig2-remote.py) put it back on during the off shot at 25 fps, before the pause was read.
                yield return JudgeOff(fails, notes, Watch, "vr-260-off");
                Plugin.Log.LogInfo($"[selftest] {HeadsetOffId}: put it back on");
                yield return DrainShots(2f);
                yield return JudgePacing(fails, notes);
                end = Now + 600f;
                while (Off() && Now < end)
                {
                    Watch();
                    yield return null;
                }
                if (Off())
                {
                    Fail($"headset not back on within 600 s ({XRBootstrapDriver.FocusSource})");
                    yield break;
                }
            }
            else
            {
                foreach (int state in HeadsetOffStates)
                {
                    Play(state);
                    Watch();
                    yield return Wait(0.3f);
                }
                yield return JudgeOff(fails, notes, Watch, "vr-260-off");
                yield return DrainShots(2f);
                yield return JudgePacing(fails, notes);
                foreach (int state in HeadsetOnStates)
                {
                    Play(state);
                    Watch();
                    yield return Wait(0.3f);
                }
            }
            Watch();
            yield return JudgeBack(fails, notes, Watch, live, before);
            yield return JudgePacing(fails, notes);
        }
        finally
        {
            if (!live)
            {
                XRSessionState.OpenXRState = savedState;
                XRSessionState.OpenVRFocusLost = savedLost;
                XRSessionState.OpenVRIdle = savedIdle;
            }
            ClosePause();
        }

        if (stopped)
            fails.Add("VR stopped while the headset was off (the game went flat)");
        notes.Insert(0, (live ? "live: " : "simulated: ") + string.Join(" > ", seen));
        Conclude(fails, notes);
    }

    static string Worn() =>
        XRBootstrapDriver.UserPresent switch
        {
            true => "worn",
            false => "off",
            null => "not reported",
        };

    /// <summary>Simulated mode: the state the backend would write for this XrSessionState (OpenVR has two flags: focus,
    /// and the headset idle for the states the headset does not show).</summary>
    static void Play(int state)
    {
        if (VRSession.Running == VRRuntime.OpenVR)
        {
            XRSessionState.OpenVRFocusLost = state != 5;
            XRSessionState.OpenVRIdle = !XRFocus.Shown(state);
        }
        else
            XRSessionState.OpenXRState = state;
    }

    /// <summary>While off: input paused under the focus fade (<c>XR.PauseInputOnFocusLoss</c>), when the runtime took
    /// focus at all, and <paramref name="shot"/> of the view then: the flat window while the headset is hidden, the
    /// faded eye otherwise (a wear sensor alone keeps OpenXR FOCUSED, so no window). <paramref name="watch"/> runs on
    /// every frame the shot waits.</summary>
    IEnumerator JudgeOff(List<string> fails, List<string> notes, System.Action watch, string shot)
    {
        float end = Now + 2f;
        while (VRSession.HasFocus && Now < end)
        {
            watch();
            yield return null;
        }
        if (VRSession.HasFocus)
        {
            notes.Add(
                $"focus kept while off ({XRBootstrapDriver.FocusSource}, wear sensor {Worn()}): input not paused"
            );
            yield break;
        }
        // The pause menu the focus loss opens blocks input by itself; closed, only the focus pause is left to hold it.
        yield return null;
        bool paused = GUIManager.InPauseMenu;
        // RigDriver sets the window only while HeadsetHidden, a frame or more after the focus loss.
        if (XRBootstrapDriver.HeadsetHidden && CameraFeature.Mirror.Value != MirrorEye.Off)
        {
            float until = Now + 1f;
            while (Rig.DesktopMirror.Flat == null && Now < until)
            {
                watch();
                yield return null;
            }
        }
        notes.Add(
            Rig.DesktopMirror.Flat != null
                ? "off shot: window"
                : $"off shot: eye (no flat window: mirror {CameraFeature.Mirror.Value}, headset hidden {XRBootstrapDriver.HeadsetHidden})"
        );
        yield return Sampled(Shot(shot), watch);
        watch();
        ClosePause();
        yield return null;
        var c = Character.localCharacter;
        if (
            c != null
            && FocusInputPatch.CanDoInput != null
            && BootstrapFeature.PauseOnFocusLoss.Value
            && (bool)FocusInputPatch.CanDoInput.Invoke(c, null)
        )
            fails.Add("input not paused while off");
        if (VRFade.Target < 0.6f - 0.001f)
            fails.Add($"focus fade not held while off (target {VRFade.Target:0.00})");
        notes.Add(
            $"off: fade target {VRFade.Target:0.00}, pause menu {(paused ? "opened" : "not opened")}"
        );
    }

    /// <summary>Back on: VR active, focus back, the fade gone, the head tracked and drawn in stereo, the player's
    /// input back once the pause menu the focus loss opened is closed, and both controllers tracked again with the
    /// drawn hands on them as <paramref name="before"/> the off phase (vr.260's end shot of 2026-11-13 showed the
    /// game's own arm pose, the look of untracked hands). A real headset's controllers may sleep through a long off,
    /// so <paramref name="live"/> only notes how long they took.</summary>
    static IEnumerator JudgeBack(
        List<string> fails,
        List<string> notes,
        System.Action watch,
        bool live,
        (float left, float right, bool shown) before
    )
    {
        float end = Now + 3f;
        while (
            (!VRSession.HasFocus || FadeView.Alpha >= 0.01f || !VRInput.HeadTracked) && Now < end
        )
        {
            watch();
            yield return null;
        }
        if (!VRSession.Active)
        {
            fails.Add($"VR not active after the headset came back (running {VRSession.Running})");
            yield break;
        }
        if (!VRSession.HasFocus)
            fails.Add($"focus not back ({XRBootstrapDriver.FocusSource})");
        if (FadeView.Alpha >= 0.01f)
            fails.Add(
                $"view still faded 3 s after (drawn {FadeView.Alpha:0.00}, target {VRFade.Target:0.00}, eye guard black {Rig.RigDriver.EyeGuardBlack})"
            );
        if (!VRInput.HeadTracked)
            fails.Add("head not tracked after the headset came back");
        var rig = VRRig.Instance;
        var cam = rig != null ? rig.HeadCamera : null;
        if (
            cam == null
            || !cam.isActiveAndEnabled
            || cam.stereoTargetEye != StereoTargetEyeMask.Both
        )
            fails.Add(
                cam == null
                    ? "no head camera after the headset came back"
                    : $"head camera '{cam.name}' enabled {cam.isActiveAndEnabled}, eyes {cam.stereoTargetEye}"
            );
        var display = XRRuntimeInfo.Display;
        int passes = display != null && display.running ? display.GetRenderPassCount() : 0;
        if (passes == 0)
            fails.Add("the headset gets no render pass after it came back");
        ClosePause();
        yield return null;
        var c = Character.localCharacter;
        bool input =
            c == null
            || FocusInputPatch.CanDoInput == null
            || (bool)FocusInputPatch.CanDoInput.Invoke(c, null);
        if (!input)
            fails.Add("player input still blocked after the pause menu closed");
        notes.Add(
            $"back: fade {FadeView.Alpha:0.00}, {passes} render pass(es), wear sensor {Worn()}"
        );

        float limit = live ? 10f : 3f;
        float start = Now;
        while (!(VRInput.Hand(true).Tracked && VRInput.Hand(false).Tracked) && Now - start < limit)
        {
            watch();
            yield return null;
        }
        if (!(VRInput.Hand(true).Tracked && VRInput.Hand(false).Tracked))
        {
            if (live)
                notes.Add(
                    "controllers not tracked 10 s after the headset came back (real headset; not judged)"
                );
            else
                fails.Add("controllers not tracked 3 s after the headset came back");
            yield break;
        }
        notes.Add(F($"hands tracked after {Now - start:0.00} s"));
        var now = HandGaps();
        notes.Add(
            F(
                $"after: hands {now.left:0.00}/{now.right:0.00} m from the controllers (before {before.left:0.00}/{before.right:0.00}), drawn {now.shown} (proxies {DrawnHands.Drawn})"
            )
        );
        JudgeHandGap(fails, "left", now.left, before.left);
        JudgeHandGap(fails, "right", now.right, before.right);
        if (before.shown && !now.shown)
            fails.Add(
                $"hands drawn before the headset went off and not after (proxies {DrawnHands.Drawn}, body mesh shown {BodyMeshShown(Character.localCharacter)})"
            );
    }

    /// <summary>A drawn hand more than 0.15 m further from its controller than before the off phase; untracked (-1)
    /// on either side is not judged.</summary>
    static void JudgeHandGap(List<string> fails, string side, float now, float before)
    {
        if (now >= 0f && before >= 0f && now - before > 0.15f)
            fails.Add(
                F(
                    $"drawn {side} hand {now:0.00} m from its controller after the headset came back, {before:0.00} m before"
                )
            );
    }

    /// <summary>vr.260/vr.262's hands baseline: each drawn hand's distance from its controller's grip (-1 untracked)
    /// and whether the drawn hands show (the proxies on, the body mesh that skins the arms drawn).</summary>
    static (float left, float right, bool shown) HandGaps()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (c == null || rig == null || c.refs.ragdoll == null)
            return (-1f, -1f, false);
        return (Gap(true), Gap(false), DrawnHands.Drawn && BodyMeshShown(c));

        float Gap(bool left)
        {
            var grip = rig.Hand(left);
            return VRInput.Hand(left).Tracked && grip != null
                ? Vector3.Distance(DrawnHandBone(c, left), grip.position)
                : -1f;
        }
    }

    static bool BodyMeshShown(Character c)
    {
        var mr = c != null ? c.refs.mainRenderer : null;
        return mr != null && mr.enabled && !mr.forceRenderingOff && mr.gameObject.activeInHierarchy;
    }

    static string BeforeNote((float left, float right, bool shown) before) =>
        F(
            $"before: hands {before.left:0.00}/{before.right:0.00} m from the controllers, drawn {before.shown}"
        );

    /// <summary>The game paces itself (<see cref="RenderDriver.IdlePacing"/>, at most <see cref="XRFocus.IdleHz"/> fps
    /// over 0.5 s) exactly while the headset shows none of its frames (<see cref="XRBootstrapDriver.HeadsetHidden"/>:
    /// OpenXR state, OpenVR idle), and leaves pacing to the runtime otherwise.</summary>
    static IEnumerator JudgePacing(List<string> fails, List<string> notes)
    {
        bool hidden = XRBootstrapDriver.HeadsetHidden;
        yield return null;
        int frames = 0;
        float start = Now;
        while (Now - start < 0.5f)
        {
            frames++;
            yield return null;
        }
        float fps = frames / (Now - start);
        if (RenderDriver.IdlePacing != hidden)
            fails.Add(
                $"idle pacing {(RenderDriver.IdlePacing ? "on" : "off")} while the headset {(hidden ? "shows nothing" : "shows frames")} ({XRBootstrapDriver.FocusSource})"
            );
        else if (hidden && fps > XRFocus.IdleHz * 1.25f)
            fails.Add(
                $"{fps:0} fps while the headset shows nothing, past the {XRFocus.IdleHz} fps idle pace"
            );
        notes.Add($"{(hidden ? "hidden" : "shown")}: {fps:0} fps");
    }

    /// <summary>
    /// vr.261: VR stops while the player hangs from a rope, the hands open while flat, and VR comes back the way
    /// XRBootstrapDriver.Update brings a restarted runtime back (session IDLE and stopped, then READY to FOCUSED). The
    /// player is still on the rope after twice the regrip grace (ClimbHands forgets its anchors while VR is off, so the
    /// open hands are not a let-go), no pause menu opened (a restart is not the dashboard: DashboardPause.Reset), and
    /// a headset mic the session switched to was put back while flat (HeadsetMic.Restore).
    /// </summary>
    IEnumerator VRRestartHangStep()
    {
        var c = Character.localCharacter;
        if (!ClimbHands.RopeHands)
        {
            stepSkip = "Interaction.RopeHandOverHand off";
            yield break;
        }
        yield return HangRope();
        if (testRope == null)
            yield break;
        bool left = VRInput.LeftHanded;
        yield return GrabRope(left);
        if (!stepOk)
        {
            yield return LetGoAll(c);
            yield break;
        }
        yield return Wait(0.8f);
        int savedState = XRSessionState.OpenXRState;
        bool savedLost = XRSessionState.OpenVRFocusLost;
        OnRestore(() =>
        {
            XRSessionState.OpenXRState = savedState;
            XRSessionState.OpenVRFocusLost = savedLost;
            VRSession.SetActive(true);
        });
        string chosen = PeakXR.Voice.VoiceRuntime.Mic?.Chosen;
        var fails = new List<string>();
        var notes = new List<string>();
        int idles = AvatarPatches.FixedIdle.Sends;
        // #404 F43: the kept shadow map goes with the session. Judged only when one was held before the stop.
        bool judgeMap =
            SharedShadowMap.Available && SharedShadowMap.Setting.Value && KeptShadowMap() != null;

        // Stop: the session ends (IDLE) and the display stops; focus stays as it was, as the driver leaves it.
        Play(1);
        VRSession.SetActive(false);
        Script(left).Grip = 0f;
        yield return Wait(1f);
        bool flatHeld = c.data.isRopeClimbing;
        bool mapFlat = KeptShadowMap() != null;
        var mic =
            SettingsHandler.Instance != null
                ? SettingsHandler.Instance.GetSetting<MicrophoneSetting>()
                : null;
        string micFlat = mic != null ? mic.Value.id : null;

        // Back: as the driver does in one Update, VR on with the session's focus (READY: none) before the UI ticks.
        bool paused = false;
        var share = SharedShadowMap.Share;
        int reused0 = share.Reused;
        int drawn0 = share.Drawn;
        yield return BackOn(() => paused |= GUIManager.InPauseMenu);
        float grace = Interact.InteractConfig.Instance.ClimbRegripGrace;
        for (float end = Now + grace * 2f + 0.5f; Now < end && c.data.isRopeClimbing; )
        {
            paused |= GUIManager.InPauseMenu;
            yield return null;
        }
        bool kept = c.data.isRopeClimbing;
        int idlesAfter = AvatarPatches.FixedIdle.Sends;
        int reused = share.Reused - reused0;
        int drawn = share.Drawn - drawn0;
        notes.Add(
            $"on the rope while flat {flatHeld}, after the restart with open hands {kept}, pause menu {(paused ? "opened" : "not opened")}, "
                + (
                    chosen == null
                        ? "no headset mic switch to undo"
                        : $"mic while flat '{micFlat}' (headset '{chosen}')"
                )
        );
        notes.Add($"fixed idle sends {idles} before the stop, {idlesAfter} after the restart");
        notes.Add(
            judgeMap
                ? $"kept shadow map while flat {(mapFlat ? "held" : "released")}, "
                    + (
                        reused + drawn > 0
                            ? $"after the restart {reused} of {reused + drawn} second-eye passes reused it{(drawn > 0 ? $" (last drawn: {share.LastMiss})" : "")}"
                            : "reuse after the restart not judged (no second-eye sun shadow pass)"
                    )
                : "kept shadow map not judged (Render.SharedShadowMap off, unavailable or no map held before the stop)"
        );
        if (!flatHeld)
            fails.Add("the player left the rope while VR was off");
        else if (!kept)
            fails.Add("the restart dropped the player off the rope");
        if (paused)
            fails.Add("the restart opened the pause menu");
        if (chosen != null && micFlat == chosen)
            fails.Add("the headset mic stayed selected while flat");
        // #395: the buffered idle goes out once per character, not again on each VRSession.Started.
        if (idles < 1)
            fails.Add(
                "no fixed idle was sent before the restart, so the repeat send is not judged"
            );
        else if (idlesAfter > idles)
            fails.Add("the restart sent the buffered fixed idle again");
        if (judgeMap && mapFlat)
            fails.Add("the kept shadow map stayed allocated while flat");
        else if (judgeMap && drawn > 0 && reused == 0)
            fails.Add("the second eye did not reuse the shadow map after the restart");
        ClosePause();
        yield return LetGoAll(c);
        yield return FlatMoveRestart(c, fails, notes);
        ClosePause();
        Conclude(fails, notes);
    }

    /// <summary>The <see cref="SharedShadowMap"/> map kept between eyes (private there); null when none is held.</summary>
    static UnityEngine.Rendering.RTHandle KeptShadowMap() =>
        HarmonyLib.AccessTools.StaticFieldRefAccess<UnityEngine.Rendering.RTHandle>(
            typeof(SharedShadowMap),
            "map"
        );

    /// <summary>VR on again as <see cref="XRBootstrapDriver"/> brings a restarted runtime back in one Update: READY
    /// with no focus before the UI ticks, then SYNCHRONIZED, VISIBLE and FOCUSED, 0.3 s each.</summary>
    static IEnumerator BackOn(System.Action perFrame)
    {
        Play(2);
        VRSession.SetActive(true);
        VRSession.HasFocus = false;
        foreach (int state in HeadsetOnStates)
        {
            Play(state);
            for (float end = Now + 0.3f; Now < end; )
            {
                perFrame();
                yield return null;
            }
        }
    }

    /// <summary>
    /// #404 F4: the body moves on in flat play, so the first VR frame after a restart must not read the way it went as
    /// a teleport (ComfortEventsRuntime.ClearOutputs forgets the tracked body). A second stop warps the body over
    /// <see cref="ComfortEventsRuntime"/>'s 4 m teleport jump while flat; back in VR, the comfort pulse fade
    /// (Teleport's FadeHoldFade, black at once for 0.15 s, so named by <see cref="VRFade.Holder"/> even beside the
    /// focus fade) must not rise in the restart or the second after it.
    /// </summary>
    IEnumerator FlatMoveRestart(Character c, List<string> fails, List<string> notes)
    {
        if (
            ComfortEventsConfig.Treatment(ComfortEvent.Teleport) != ComfortTreatment.FadeHoldFade
            || ComfortEventsConfig.Intensity <= 0f
            || !ComfortEventsRuntime.Running
        )
        {
            notes.Add(
                "flat move not judged: the Teleport comfort fade is off or comfort.events is not running"
            );
            yield break;
        }
        var rig = VRRig.Instance;
        var from = c.Center;
        var ahead = Flat(rig.Head.forward).normalized;
        Vector3 dest = default;
        bool found = false;
        foreach (var turn in new[] { 0f, 180f, 90f, -90f })
            if (WarpSpot(c, rig, Quaternion.Euler(0f, turn, 0f) * ahead, 7f, 5f, out dest, out _))
            {
                found = true;
                break;
            }
        if (!found)
        {
            fails.Add("setup failed: no ground 5-7 m away for the flat move");
            yield break;
        }
        Play(1);
        VRSession.SetActive(false);
        warpedForProp = true;
        if (!SandboxActions.Warp(c, CentreOver(c, dest)))
        {
            fails.Add("setup failed: the warp was refused (not the master client)");
            yield return BackOn(static () => { });
            yield break;
        }
        yield return Wait(0.3f);
        yield return WaitFor(() => !c.warping && c.data.isGrounded, 3f);
        // Still warping, the first VR frame would skip the jump test (ComfortEventsRuntime.Poll) and prove nothing.
        bool settled = !c.warping && c.data.isGrounded;
        // Level metres: Flat gives a unit direction, so the distance of two Flats read 0.0 m for a 7 m move (rel runs).
        float moved = FlatDistance(c.Center, from);
        bool pulse = false;
        void Watch() =>
            pulse |= VRFade.Holder.Contains(
                "comfort.events pulse",
                System.StringComparison.Ordinal
            );
        yield return BackOn(Watch);
        for (float end = Now + 1f; Now < end; )
        {
            Watch();
            yield return null;
        }
        notes.Add(
            $"moved {moved:0.0} m while flat, comfort pulse fade after the restart {(pulse ? "rose" : "none")}"
        );
        if (!settled)
            fails.Add("setup failed: the body was still warping or in the air when VR came back");
        else if (moved <= 4.5f)
            fails.Add(
                $"setup failed: the flat move went only {moved:0.0} m, under the 4 m teleport jump"
            );
        else if (pulse)
            fails.Add(
                "the move made while flat read as a teleport: the comfort fade rose after the restart"
            );
    }

    /// <summary>
    /// vr.262: a runtime that reports the headset taken off only through the wear sensor (XRBootstrapDriver.TakenOff,
    /// through <see cref="XRBootstrapDriver.SelfTestPresence"/>). A sensor that reads "not worn" without ever having
    /// read worn changes nothing (a stuck driver must not freeze play); worn, then not worn, pauses input under the
    /// focus fade (<see cref="JudgeOff"/>); worn again brings everything back (<see cref="JudgeBack"/>).
    /// </summary>
    IEnumerator WearSensorCheck()
    {
        yield return WaitFor(() => VRSession.HasFocus && FadeView.Alpha < 0.01f, 10f);
        if (!ClearToStart())
            yield break;
        var fails = new List<string>();
        var notes = new List<string>();
        var seen = new List<string>();
        void Watch()
        {
            string now = $"{XRBootstrapDriver.FocusSource}, wear sensor {Worn()}";
            if (seen.Count == 0 || seen[seen.Count - 1] != now)
                seen.Add(now);
        }
        bool? reading = null;
        XRBootstrapDriver.SelfTestPresence = () => reading;
        try
        {
            yield return Wait(0.2f);
            var before = HandGaps();
            notes.Add(BeforeNote(before));
            reading = false;
            yield return Wait(0.5f);
            if (!VRSession.HasFocus || XRBootstrapDriver.TakenOff)
                fails.Add("a sensor that never read worn paused play on \"not worn\"");
            reading = true;
            yield return Wait(0.3f);
            reading = false;
            yield return JudgeOff(fails, notes, Watch, "vr-262-off");
            yield return DrainShots(2f);
            if (VRSession.HasFocus)
                fails.Add("worn then not worn kept focus: input not paused");
            reading = true;
            yield return JudgeBack(fails, notes, Watch, false, before);
        }
        finally
        {
            // Back to "not reported" before the real sensor: its own reading must not count as a transition.
            reading = null;
            ClosePause();
        }
        yield return null;
        yield return null;
        XRBootstrapDriver.SelfTestPresence = null;
        notes.Insert(0, string.Join(" > ", seen));
        Conclude(fails, notes);
    }

    /// <summary>
    /// vr.489: a controller's state does not reach the game's actions. A trigger value queued on the real Input System
    /// device, as the runtime would send it, must leave the control as it was: the game's UI module would otherwise
    /// take every pull as a second click (#133, #134). The game's rebinding prompt still reads that event, so it must not
    /// take the control either, and a rebind made past the patched entry point must, or the probe proved nothing. Both
    /// then listen for a moment: no XR device's own stream, the headset's and the eye gaze's above all, may land on the
    /// prompt. The note lists what came from XR devices that are not tracked devices (the OpenXR eye gaze), and says
    /// when one is connected but sent nothing to read. A self-test's hands never pass through there, so no other step
    /// can see this.
    /// </summary>
    IEnumerator XRStateIsolatedCheck()
    {
        AxisControl trigger = null;
        foreach (var device in InputSystem.devices)
            if (device is XRController && trigger == null)
                trigger = device.TryGetChildControl<AxisControl>("trigger");
        if (trigger == null)
        {
            stepSkip = "no XR controller with a trigger among the Input System's devices";
            yield break;
        }
        float before = trigger.ReadValue();
        float probe = before > 0.5f ? 0.1f : 0.9f;
        // Throwaway action, so nothing can land on a real binding. The long wait keeps a match from completing.
        using var action = new InputAction("selftest-rebind", binding: "<Keyboard>/f12");
        using var bare = new InputActionRebindingExtensions.RebindingOperation();
        bare.WithAction(action).OnMatchWaitForAnother(5f).Start();
        using var prompt = action.PerformInteractiveRebinding().OnMatchWaitForAnother(5f).Start();
        InputSystem.QueueDeltaStateEvent(trigger, probe);
        InputSystem.Update();
        float read = trigger.ReadValue();
        bool bareTook = bare.candidates.Contains(trigger);
        yield return Wait(0.3f);
        string bareSaw = CandidatePaths(
            bare.candidates,
            out _,
            out int bareOff,
            out string bareOffSaw
        );
        string promptSaw = CandidatePaths(prompt.candidates, out bool promptTook, out _, out _);
        bare.Cancel();
        prompt.Cancel();
        var offDevices = new List<string>();
        foreach (var device in InputSystem.devices)
            if (FromXR(device) && device is not TrackedDevice)
                offDevices.Add(device.name);
        string offNote =
            offDevices.Count == 0 ? "untracked XR devices: none"
            : bareOff == 0
                ? $"untracked XR devices {string.Join(", ", offDevices)}: not checked, they sent nothing in 0.3 s"
            : $"untracked XR devices {string.Join(", ", offDevices)}: bare took {bareOffSaw}";
        var note =
            $"{trigger.path}: {before:0.00}, queued {probe:0.00}, read {read:0.00}; "
            + $"rebind took it: bare {bareTook}, prompt {promptTook}; "
            + $"in 0.3 s bare took {bareSaw}; prompt took {promptSaw}; {offNote}";
        InputSystem.QueueDeltaStateEvent(trigger, before);
        InputSystem.Update();
        if (Mathf.Abs(read - before) > 0.01f)
            Fail("the game's actions still read the controller: " + note);
        else if (promptTook)
            Fail("the game's rebinding prompt takes an XR device: " + note);
        else if (!bareTook)
            Fail("the probe reached no rebind, so the prompt's result says nothing: " + note);
        else
            Note(note);
    }

    /// <summary>The first few of a rebind's candidates and how many; <paramref name="xr"/> when any is on an XR device
    /// (<see cref="FromXR"/>); <paramref name="untracked"/> counts those on an XR device that is not a tracked device,
    /// the first few of them in <paramref name="untrackedPaths"/>.</summary>
    static string CandidatePaths(
        InputControlList<InputControl> controls,
        out bool xr,
        out int untracked,
        out string untrackedPaths
    )
    {
        xr = false;
        untracked = 0;
        var paths = new List<string>();
        var off = new List<string>();
        foreach (var control in controls)
        {
            bool fromXR = FromXR(control.device);
            xr |= fromXR;
            if (fromXR && control.device is not TrackedDevice && untracked++ < 3)
                off.Add(control.path);
            if (paths.Count < 5)
                paths.Add(control.path);
        }
        untrackedPaths = $"{untracked} ({string.Join(", ", off)})";
        return $"{controls.Count} ({string.Join(", ", paths)})";
    }

    /// <summary>Whether a device comes from the XR runtime: a tracked device, or any device the XR input subsystem made,
    /// whose description carries the XRInput interface (the OpenXR and XR SDK layouts all match on
    /// XRUtilities.InterfaceMatchAnyVersion). A different test from the rebinding patch's layout exclusions, so a
    /// device those miss still shows here (#133: the eye gaze is an OpenXRDevice, not a TrackedDevice).</summary>
    static bool FromXR(InputDevice device) =>
        device is TrackedDevice
        || (
            device.description.interfaceName?.StartsWith("XRInput", System.StringComparison.Ordinal)
            ?? false
        );

    /// <summary>
    /// vr.490: first the pause menu's Controls page shows the VR note (#209) at its top, clear of every rebind button.
    /// Then the game's rebinding prompt, opened in the pause menu on a throwaway action. A controller press leaves it
    /// up and gets the refusal on that hand with the text saying why and how out; the headset coming off and back on,
    /// through the session state or the wear sensor alone, leaves it up, a player reaching for the keyboard; a Menu tap and the dashboard each end it through the page's own cancel, the
    /// action enabled again and the pause menu still open on the Controls page.
    /// </summary>
    IEnumerator RebindPromptExitCheck()
    {
        var gui = GUIManager.instance;
        var c = Character.localCharacter;
        if (gui == null || c == null)
        {
            Fail("no GUIManager or character");
            yield break;
        }
        yield return HandsAside();
        c.input.pauseWasPressed = true;
        gui.UpdatePaused();
        yield return Until(
            () => GUIManager.InPauseMenu && FindAnyObjectByType<PauseMenuHandler>() != null,
            5f,
            "pause menu did not open"
        );
        if (!stepOk)
            yield break;
        var handler = FindAnyObjectByType<PauseMenuHandler>();
        // Each level has its own menu, and its pages are known only after its Start (Zorro.UI/UIPageHandler.cs:15-22).
        yield return Until(
            () => handler.GetPage<PauseMenuRebindKeyPage>() != null,
            2f,
            "the pause menu has no rebinding prompt"
        );
        if (!stepOk)
            yield break;
        // The game's loop needs a binding group (A/PauseMenuRebindKeyPage.cs:54-65); the key is one nobody presses.
        // A button: a rebind of an action with no control type takes any control's state (RebindingOperation.WithAction),
        // so any device's own stream could end the prompt before a press reaches it.
        using var action = new InputAction("selftest-rebind", InputActionType.Button);
        action.AddBinding("<Keyboard>/f12", groups: "Keyboard&Mouse");
        var savedTarget = RebindPromptTarget(
            (action, "PROMPT_REBIND", Zorro.ControllerSupport.InputScheme.KeyboardMouse)
        );
        int savedState = XRSessionState.OpenXRState;
        bool savedLost = XRSessionState.OpenVRFocusLost;
        bool savedIdle = XRSessionState.OpenVRIdle;
        action.Enable();
        var notes = new List<string>();
        // Reported in finally, so a note regression does not hide the prompt checks below.
        string noteProblem = null;
        try
        {
            handler.TransistionToPage<PauseMenuControlsPage>();
            yield return Wait(0.3f);
            noteProblem = ControlsNoteProblem(
                handler.GetPage<PauseMenuControlsPage>() as PauseMenuControlsPage
            );
            if (noteProblem == null)
                notes.Add("Controls page VR note shown");
            // On a FAIL too: the picture shows where the note landed.
            yield return Shot("vr-490-controls-note");

            handler.TransistionToPage<PauseMenuRebindKeyPage>();
            yield return Wait(0.2f);
            if (PromptEnded(handler, action) is { } first)
            {
                Fail(first);
                yield break;
            }

            float mark = CueMark();
            Script(false).Primary = true;
            yield return ExpectCue(false, DenyReason.Locked, mark, within: 1f, seen: false);
            Script(false).Primary = false;
            if (!stepOk)
                yield break;
            notes.Add(cueNote);
            var label = UI.Affordances.AffordanceRuntime.LabelText;
            if (label == null || !label.Contains("Keyboard or gamepad"))
            {
                Fail($"the refusal does not say why: '{label}'");
                yield break;
            }
            // Past the sound's 0.12 s cooldown: sooner, the first hand's note stands for both.
            yield return Wait(0.2f);
            mark = CueMark();
            Script(true).Trigger = 1f;
            yield return ExpectCue(true, DenyReason.Locked, mark, within: 1f, seen: false);
            Script(true).Trigger = 0f;
            if (!stepOk)
                yield break;
            if (handler.currentPage is not PauseMenuRebindKeyPage || action.enabled)
            {
                Fail("a controller press changed the prompt");
                yield break;
            }

            Play(3);
            yield return Wait(RebindPromptInput.DashboardSeconds + 0.5f);
            Play(4);
            yield return Wait(RebindPromptInput.DashboardSeconds + 0.5f);
            Play(5);
            yield return Wait(0.3f);
            if (handler.currentPage is not PauseMenuRebindKeyPage || action.enabled)
            {
                Fail("the headset coming off or back on (a long VISIBLE) ended the prompt");
                yield break;
            }

            yield return RebindPromptWearSensor(handler, action);
            if (!stepOk)
                yield break;

            Script(true).Menu = true;
            yield return Wait(0.15f);
            Script(true).Menu = false;
            yield return Until(
                () => handler.currentPage is PauseMenuControlsPage,
                2f,
                "a Menu tap did not end the prompt"
            );
            if (!stepOk)
                yield break;
            if (!action.enabled || !GUIManager.InPauseMenu)
            {
                Fail(
                    $"Menu tap: action enabled {action.enabled}, in pause menu {GUIManager.InPauseMenu}"
                );
                yield break;
            }
            notes.Add("Menu tap: back on Controls, action enabled");

            handler.TransistionToPage<PauseMenuRebindKeyPage>();
            yield return Wait(0.2f);
            if (PromptEnded(handler, action) is { } second)
            {
                Fail(second);
                yield break;
            }
            Play(4);
            yield return Until(
                () => handler.currentPage is PauseMenuControlsPage,
                RebindPromptInput.DashboardSeconds + 2f,
                "the dashboard did not end the prompt"
            );
            Play(5);
            if (!stepOk)
                yield break;
            if (!action.enabled || !GUIManager.InPauseMenu)
            {
                Fail(
                    $"dashboard: action enabled {action.enabled}, in pause menu {GUIManager.InPauseMenu}"
                );
                yield break;
            }
            notes.Add("dashboard: back on Controls, action enabled");
            Note(string.Join("; ", notes));
        }
        finally
        {
            if (noteProblem != null)
            {
                if (stepOk)
                    Fail(noteProblem);
                else
                    failNote += "; " + noteProblem;
            }
            XRSessionState.OpenXRState = savedState;
            XRSessionState.OpenVRFocusLost = savedLost;
            XRSessionState.OpenVRIdle = savedIdle;
            // A failed step leaves no live rebind for the action's dispose or the next step.
            if (handler != null && handler.currentPage is PauseMenuRebindKeyPage page)
                page.OnPageExit();
            ClosePause();
            RebindPromptTarget(savedTarget);
            EndHands();
        }
    }

    /// <summary>vr.490 (#209): null when the Controls page shows the VR note under its Back button, active, saying
    /// what its bindings are for and where the controller layout is, inside the page's visible rect, its text fitting,
    /// and clear of every other shown graphic (a backdrop under the whole note drawn before it); else what is
    /// wrong.</summary>
    static string ControlsNoteProblem(PauseMenuControlsPage page)
    {
        var note = page != null ? page.transform.Find(UI.Settings.ControlsNote.Name) : null;
        if (note == null || !note.gameObject.activeInHierarchy)
            return "the Controls page shows no VR note";
        var text = note.GetComponent<TMPro.TMP_Text>();
        if (
            text == null
            || !text.text.Contains("keyboard and gamepad")
            || !text.text.Contains("VR Guide")
        )
            return $"the Controls page note does not say what it should: '{(text != null ? text.text : null)}'";
        var space = page.transform;
        var noteRect = LocalRect(space, (RectTransform)note);
        if (noteRect.height <= 0f)
            return "the Controls page note has no height";
        // Inset half a unit so buttons laid out flush against the note do not count.
        var inner = new Rect(
            noteRect.x + 0.5f,
            noteRect.y + 0.5f,
            noteRect.width - 1f,
            noteRect.height - 1f
        );
        foreach (var b in new[] { page.backButton, page.restoreAllButton })
        {
            if (b != null && LocalRect(space, (RectTransform)b.transform).Overlaps(inner))
                return F(
                    $"the Controls page note overlaps the {b.name} button: note {noteRect}, button {LocalRect(space, (RectTransform)b.transform)}"
                );
        }
        var visible = UI.Settings.ControlsNote.VisibleRect((RectTransform)space);
        if (
            noteRect.xMin < visible.xMin - 0.5f
            || noteRect.xMax > visible.xMax + 0.5f
            || noteRect.yMin < visible.yMin - 0.5f
            || noteRect.yMax > visible.yMax + 0.5f
        )
            return F(
                $"the Controls page note runs out of the page's visible rect: note {noteRect}, visible {visible}"
            );
        text.ForceMeshUpdate(true);
        if (text.isTextOverflowing)
            return F(
                $"the Controls page note's text overflows its rect at {text.fontSize:0.0} pt: note {noteRect}"
            );
        var buttons = page.GetComponentsInChildren<PauseMenuRebindButton>();
        for (int i = 0; i < buttons.Length; i++)
        {
            var button = buttons[i];
            var buttonRect = LocalRect(space, (RectTransform)button.transform);
            if (buttonRect.Overlaps(inner))
                return F(
                    $"the Controls page note overlaps the rebind button {button.name} ({i + 1} of {buttons.Length} shown): note {noteRect} up through {Layout(note, space)}; button {buttonRect} up through {Layout(button.transform, space)}; in {space.name}'s space"
                );
        }
        // Any other shown graphic (keyboard- or gamepad-only objects, labels): in hierarchy order, the order a canvas
        // draws them, so a backdrop under the whole note must come before it.
        bool noteDrawn = false;
        foreach (var g in page.GetComponentsInChildren<UnityEngine.UI.Graphic>())
        {
            if (g.transform.IsChildOf(note))
            {
                noteDrawn = true;
                continue;
            }
            if (!g.enabled || g.color.a < 0.01f || g.transform == space)
                continue;
            var r = LocalRect(space, g.rectTransform);
            if (!r.Overlaps(inner))
                continue;
            bool under =
                r.xMin <= noteRect.xMin
                && r.xMax >= noteRect.xMax
                && r.yMin <= noteRect.yMin
                && r.yMax >= noteRect.yMax;
            if (under && !noteDrawn)
                continue;
            return F(
                $"the Controls page note {(under ? "is drawn under" : "overlaps")} {g.GetType().Name} '{g.name}': note {noteRect}, it {r} up through {Layout(g.transform, space)}"
            );
        }
        return null;
    }

    /// <summary>vr.490's diagnosis: each level from <paramref name="t"/> up to <paramref name="top"/>, with its sibling
    /// index and the layout components that place its children.</summary>
    static string Layout(Transform t, Transform top)
    {
        var levels = new List<string>();
        for (; t != null; t = t.parent)
        {
            var group = t.GetComponent<UnityEngine.UI.HorizontalOrVerticalLayoutGroup>();
            var other = t.GetComponent<UnityEngine.UI.LayoutGroup>();
            string layout =
                group != null
                    ? F(
                        $"{group.GetType().Name}{(group.enabled ? "" : " off")} control w {group.childControlWidth} h {group.childControlHeight}"
                    )
                : other != null ? other.GetType().Name + (other.enabled ? "" : " off")
                : "no group";
            if (t.GetComponent<UnityEngine.UI.ContentSizeFitter>() != null)
                layout += ", fitter";
            levels.Add($"'{t.name}' #{t.GetSiblingIndex()} ({layout}, {t.childCount} children)");
            if (t == top)
                break;
        }
        return string.Join(" < ", levels);
    }

    /// <summary>The rect's world corners in <paramref name="space"/>'s local space, as one axis-aligned rect.</summary>
    static Rect LocalRect(Transform space, RectTransform rect)
    {
        var corners = new Vector3[4];
        rect.GetWorldCorners(corners);
        Vector2 min = space.InverseTransformPoint(corners[0]),
            max = min;
        for (int i = 1; i < 4; i++)
        {
            Vector2 p = space.InverseTransformPoint(corners[i]);
            min = Vector2.Min(min, p);
            max = Vector2.Max(max, p);
        }
        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }

    /// <summary>Null while the prompt is up, else what ended it before anything pressed: a completed rebind leaves its
    /// control as the action's override (A/PauseMenuRebindKeyPage.cs:103-114).</summary>
    static string PromptEnded(PauseMenuHandler handler, InputAction action) =>
        handler.currentPage is PauseMenuRebindKeyPage && !action.enabled
            ? null
            : $"the prompt ended by itself: on {handler.currentPage.name}, action enabled {action.enabled}, took '{action.bindings[0].overridePath}'";

    /// <summary>vr.490: a headset taken off that only the wear sensor reports (OpenXR's session stays FOCUSED, so focus
    /// is lost but <see cref="XRBootstrapDriver.HeadsetHidden"/> stays false) leaves the prompt up past the dashboard
    /// wait. As in vr.262, the sensor goes back to "not reported" before the real one.</summary>
    IEnumerator RebindPromptWearSensor(PauseMenuHandler handler, InputAction action)
    {
        bool? reading = true;
        XRBootstrapDriver.SelfTestPresence = () => reading;
        try
        {
            yield return Wait(0.3f);
            reading = false;
            yield return Wait(RebindPromptInput.DashboardSeconds + 0.5f);
            if (!XRBootstrapDriver.TakenOff || VRSession.HasFocus)
                Fail(
                    $"worn then not worn did not read as off: {XRBootstrapDriver.FocusSource}, focus {VRSession.HasFocus}"
                );
            reading = true;
            yield return Wait(0.3f);
            if (handler.currentPage is not PauseMenuRebindKeyPage || action.enabled)
                Fail("the wear sensor reading off ended the prompt");
        }
        finally
        {
            reading = null;
        }
        yield return null;
        yield return null;
        XRBootstrapDriver.SelfTestPresence = null;
    }

    /// <summary>Sets what the game's rebinding prompt rebinds, as a rebind button does (A/PauseMenuRebindButton.cs:72-74);
    /// returns what it was.</summary>
    static (
        InputAction action,
        string index,
        Zorro.ControllerSupport.InputScheme scheme
    ) RebindPromptTarget(
        (InputAction action, string index, Zorro.ControllerSupport.InputScheme scheme) target
    )
    {
        var action = GameMember.StaticField<PauseMenuRebindKeyPage, InputAction>("inputAction");
        var index = GameMember.StaticField<PauseMenuRebindKeyPage, string>("inputLocIndex");
        var scheme = GameMember.StaticField<
            PauseMenuRebindKeyPage,
            Zorro.ControllerSupport.InputScheme
        >("forcedInputScheme");
        var was = (action(), index(), scheme());
        action() = target.action;
        index() = target.index;
        scheme() = target.scheme;
        return was;
    }

    /// <summary>A raycaster on a canvas ui.world converted, for vr.360.</summary>
    static UnityEngine.UI.GraphicRaycaster ConvertedRaycaster()
    {
        foreach (
            var raycaster in FindObjectsByType<UnityEngine.UI.GraphicRaycaster>(
                FindObjectsSortMode.None
            )
        )
            if (
                raycaster.TryGetComponent<Canvas>(out var canvas)
                && UI.World.WorldCanvases.IsConverted(canvas.rootCanvas)
            )
                return raycaster;
        return null;
    }

    /// <summary>
    /// vr.360: while the headset shows none of the game's frames (OpenXR SYNCHRONIZED; OpenVR headset idle, written
    /// into <see cref="XRSessionState"/> as the backend would), the desktop gets a flat view: the rig's head camera
    /// renders as a plain camera (<see cref="Rig.DesktopMirror.Flat"/>, eye mask None, URP XR rendering off) and the
    /// game paces itself at the idle rate on either runtime. Shown again, the same camera is back in stereo with XR
    /// rendering on and pacing off. Screenshot <c>vr-360-flat-view</c> is the window while off. While off the converted
    /// canvases' event camera is that head camera, so a mouse click lands under the cursor; back on, it is the laser's
    /// (#132). The laser is judged with the menu the focus loss opens up, hidden while off and showing back on: without
    /// a menu it hides either way, so that is only noted.
    /// </summary>
    IEnumerator FlatViewCheck()
    {
        var rig = VRRig.Instance;
        var cam = rig != null ? rig.HeadCamera : null;
        if (cam == null)
        {
            stepSkip = "no head camera";
            yield break;
        }
        if (CameraFeature.Mirror.Value == MirrorEye.Off)
        {
            stepSkip = "Camera.DesktopMirror Off";
            yield break;
        }
        var fails = new List<string>();
        var notes = new List<string>();
        int savedState = XRSessionState.OpenXRState;
        bool savedLost = XRSessionState.OpenVRFocusLost;
        bool savedIdle = XRSessionState.OpenVRIdle;
        try
        {
            Play(3);
            yield return Wait(0.3f);
            var raycaster = ConvertedRaycaster();
            if (raycaster == null)
                fails.Add("no converted canvas to read the event camera from");
            var flat = Rig.DesktopMirror.Flat;
            if (raycaster != null && raycaster.eventCamera != cam)
                fails.Add($"event camera '{raycaster.eventCamera}' while off, not the head camera");
            if (!GUIManager.InPauseMenu)
                notes.Add("no menu up while off: laser not judged");
            else if (UI.World.LaserPointer.Showing)
                fails.Add("the laser shows while the head camera draws the window");
            var data = cam.GetUniversalAdditionalCameraData();
            if (!XRBootstrapDriver.HeadsetHidden)
                fails.Add($"not hidden after the state change ({XRBootstrapDriver.FocusSource})");
            if (flat != cam)
                fails.Add(
                    $"flat view on '{(flat != null ? flat.name : "nothing")}', not the head camera '{cam.name}'"
                );
            if (cam.stereoTargetEye != StereoTargetEyeMask.None || data.allowXRRendering)
                fails.Add(
                    $"head camera still stereo while off (eyes {cam.stereoTargetEye}, XR rendering {data.allowXRRendering})"
                );
            yield return Shot("vr-360-flat-view");
            yield return JudgePacing(fails, notes);
            Play(5);
            yield return Wait(0.3f);
            if (Rig.DesktopMirror.Flat != null)
                fails.Add("flat view kept after the headset shows frames again");
            if (raycaster != null && raycaster.eventCamera != UI.World.LaserPointer.EventCamera)
                fails.Add($"event camera '{raycaster.eventCamera}' back on, not the laser's");
            if (!GUIManager.InPauseMenu)
                notes.Add("no menu up back on: laser not judged");
            else if (!UI.World.LaserPointer.Showing)
                fails.Add("the laser stays hidden after the headset shows frames again");
            if (cam.stereoTargetEye != StereoTargetEyeMask.Both || !data.allowXRRendering)
                fails.Add(
                    $"head camera not back in stereo (eyes {cam.stereoTargetEye}, XR rendering {data.allowXRRendering})"
                );
            yield return JudgePacing(fails, notes);
        }
        finally
        {
            XRSessionState.OpenXRState = savedState;
            XRSessionState.OpenVRFocusLost = savedLost;
            XRSessionState.OpenVRIdle = savedIdle;
            ClosePause();
        }
        notes.Insert(0, $"{VRSession.Running}, head camera '{cam.name}'");
        Conclude(fails, notes);
    }

    /// <summary>
    /// vr.360b: with the headset off and the flat view on the desktop, a real mouse click lands on the pause menu
    /// button under the cursor (#132). The laser stays parked on Resume while the cursor clicks Settings, so a click
    /// routed through the laser's camera hits Resume, and a click the laser-only raycast blocks hits nothing. vr.360
    /// checks the event camera (WorldPatches.cs:51); only a real click proves the raycast lets the mouse through
    /// (LaserOnlyRaycastPatch's flat-view pass-through, WorldPatches.cs:76).
    /// </summary>
    IEnumerator MouseClickFlatStep()
    {
        var rig = VRRig.Instance;
        var cam = rig != null ? rig.HeadCamera : null;
        if (cam == null)
        {
            stepSkip = "no head camera";
            yield break;
        }
        if (CameraFeature.Mirror.Value == MirrorEye.Off)
        {
            stepSkip = "Camera.DesktopMirror Off";
            yield break;
        }
        var mouse = Mouse.current;
        if (mouse == null)
        {
            SetupSkip("no mouse device");
            yield break;
        }
        var c = Character.localCharacter;
        var gui = GUIManager.instance;
        int savedState = XRSessionState.OpenXRState;
        bool savedLost = XRSessionState.OpenVRFocusLost;
        bool savedIdle = XRSessionState.OpenVRIdle;
        var savedBackground = InputSystem.settings.backgroundBehavior;
        bool enabledMouse = false;
        int resumed = 0;
        int opened = 0;
        UnityEngine.Events.UnityAction onResume = () => resumed++;
        UnityEngine.Events.UnityAction onSettings = () => opened++;
        UnityEngine.UI.Button resume = null;
        UnityEngine.UI.Button settings = null;
        try
        {
            // The pause menu opened as LaserPull does (Hands.cs).
            c.input.pauseWasPressed = true;
            gui.UpdatePaused();
            yield return Until(
                () => GUIManager.InPauseMenu && FindAnyObjectByType<PauseMenuHandler>() != null,
                5f,
                "pause menu did not open"
            );
            if (!stepOk)
                yield break;
            var page = gui.pauseMenuMainPage;
            if (page == null || !page.gameObject.activeInHierarchy)
                page = FindAnyObjectByType<PauseMenuHandler>()
                    .TransistionToPage<PauseMenuMainPage>();
            // ui.world places the panel; let it settle before aiming.
            yield return Wait(0.8f);
            resume = page != null ? page.resumeButton : null;
            if (resume == null)
            {
                Fail("no PauseMenuMainPage.resumeButton");
                yield break;
            }
            // Its click only opens the settings page (PauseMenuMainPage.cs:159-162), which ClosePause undoes.
            settings = GameMember.Field<PauseMenuMainPage, UnityEngine.UI.Button>(
                "m_settingsButton"
            )(page);
            if (settings == null || !settings.isActiveAndEnabled || !settings.interactable)
            {
                SetupSkip("no Settings button on the pause menu");
                yield break;
            }
            // Both lasers on Resume, so whichever hand UI.Pointer.PointerHand makes active parks the laser camera there.
            AimLasers(CentreOf(resume.transform));
            yield return WaitFor(() => LaserOn(resume), 1f);
            if (!LaserOn(resume))
            {
                var over = UI.World.LaserPointer.Over;
                Fail(
                    $"staging: laser not on Resume (over '{(over != null ? over.name : "nothing")}')"
                );
                yield break;
            }

            Play(3);
            yield return Wait(0.3f);
            var flat = Rig.DesktopMirror.Flat;
            if (flat == null)
            {
                Fail("staging: no flat view");
                yield break;
            }
            resume.onClick.AddListener(onResume);
            settings.onClick.AddListener(onSettings);

            var system = UnityEngine.EventSystems.EventSystem.current;
            bool systemFocused = system != null && system.isFocused;
            string focus =
                $"app focused {Application.isFocused}, event system focused {systemFocused}, run in background {Application.runInBackground}, background {InputSystem.settings.backgroundBehavior}";
            // The UI module drops pointer input while unfocused unless focus is ignored (InputSystemUIInputModule.Process).
            if (
                !systemFocused
                && !Application.runInBackground
                && InputSystem.settings.backgroundBehavior
                    != InputSettings.BackgroundBehavior.IgnoreFocus
            )
            {
                InputSystem.settings.backgroundBehavior = InputSettings
                    .BackgroundBehavior
                    .IgnoreFocus;
                focus += " (set IgnoreFocus)";
            }
            if (!mouse.enabled)
            {
                InputSystem.EnableDevice(mouse);
                enabledMouse = true;
                focus += " (mouse enabled)";
            }

            var target = CentreOf(settings.transform);
            var p = flat.WorldToScreenPoint(target);
            // Off screen, the click would read "reached no button", the blocked raycast's signature.
            if (
                p.z <= 0f
                || p.x < 0f
                || p.x >= flat.pixelWidth
                || p.y < 0f
                || p.y >= flat.pixelHeight
            )
            {
                Fail(
                    F(
                        $"staging: the Settings button is off the flat view ({p}, view {flat.pixelWidth}x{flat.pixelHeight})"
                    )
                );
                yield break;
            }
            var point = new Vector2(p.x, p.y);
            InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
            yield return Frames(2);
            InputSystem.QueueStateEvent(
                mouse,
                new MouseState { position = point }.WithButton(MouseButton.Left)
            );
            yield return Frames(2);
            bool pressed = mouse.leftButton.isPressed;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
            yield return Frames(2);
            var read = mouse.position.ReadValue();
            // The headset shown again before the next step, as vr.360 ends.
            Play(5);
            yield return Wait(0.3f);
            if (Vector2.Distance(read, point) > 2f || !pressed)
            {
                stepSkip = SelfTestReport.CouldNotSetUp(
                    F(
                        $"the mouse event did not reach the Input System (queued {point}, read {read}, pressed {pressed}; {focus})"
                    )
                );
                yield break;
            }
            string where = F($"cursor {point} on Settings; {focus}");
            if (resumed > 0)
                Fail(
                    $"the click landed at the laser, not the cursor (Resume fired {resumed}, Settings {opened}; {where})"
                );
            else if (opened == 0)
                Fail($"the click reached no button ({where})");
            else if (opened > 1)
                Fail($"one click fired Settings {opened} times ({where})");
            else
                stepNote = $"the headset-off click opened Settings under the cursor; {where}";
        }
        finally
        {
            XRSessionState.OpenXRState = savedState;
            XRSessionState.OpenVRFocusLost = savedLost;
            XRSessionState.OpenVRIdle = savedIdle;
            if (resume != null)
                resume.onClick.RemoveListener(onResume);
            if (settings != null)
                settings.onClick.RemoveListener(onSettings);
            InputSystem.settings.backgroundBehavior = savedBackground;
            if (enabledMouse)
                InputSystem.DisableDevice(mouse);
            ClosePause();
        }
    }

    /// <summary>The laser is over <paramref name="button"/> (<c>Over</c> is the hit graphic, usually a child).</summary>
    static bool LaserOn(UnityEngine.UI.Button button)
    {
        var over = UI.World.LaserPointer.Over;
        return over != null && over.GetComponentInParent<UnityEngine.UI.Button>() == button;
    }
}
