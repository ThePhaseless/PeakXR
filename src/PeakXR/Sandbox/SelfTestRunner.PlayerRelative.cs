using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.Rig;
using PeakXR.UI.Common;
using PeakXR.UI.Keyboard;
using PeakXR.UI.Menu;
using PeakXR.UI.World;
using PeakXR.VR;
using PeakXR.XR;
using UnityEngine;
using Zorro.Core;

namespace PeakXR.Sandbox;

/// <summary>
/// Nothing may depend on the room (#52): a recenter from the SteamVR or headset menu on the title, in a loading room
/// and in a run (#341, <c>vr.341</c>, <c>vr.341b</c>, <c>vr.341c</c>), the title following a player who stepped away
/// (#342, <c>vr.342</c>), and the title's floor without floor tracking or lying down (#343, <c>vr.343</c>). The runtime's
/// part is played here, a scripted head that jumps and the event PeakXR makes of the runtime's own
/// (<see cref="XRSessionState.Recenter"/>); docs/testing.md says how to raise the real one on a rig.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Most the stage's or the room's eye point may sit off the head once it stands in front (m).</summary>
    const float InFrontGap = 0.05f;

    /// <summary>Most its screen may sit off the head's heading then (deg).</summary>
    const float InFrontOff = 3f;

    /// <summary>The runtime's recenter as the game gets it: the head somewhere else in the tracking space and, a frame
    /// later, the event.</summary>
    IEnumerator RuntimeRecenters(Vector3 head, Quaternion level)
    {
        ScriptHead(head, level);
        yield return null;
        XRSessionState.Recenter.Signal(Time.unscaledTime);
    }

    /// <summary>Title setup for the steps here: the menu up, the hands low so the laser and the fingers are off it, and
    /// the head scripted where it is, looking level. Null <see cref="stepSkip"/> and a step still ok mean go on.</summary>
    IEnumerator TitleHead()
    {
        var stage = TitleStage.Instance;
        if (stage == null || !stage.Active || UIWorldFeature.Settings == null)
        {
            stepSkip = "UI.TitleOnBeach is off";
            yield break;
        }
        yield return TitleMenuUp();
        if (!stepOk || stepSkip != null)
            yield break;
        yield return HandsAside();
        ScriptHead(VRInput.HeadPosition, LevelNow());
    }

    /// <summary>Puts the headset and the hands back as they were, also after a failure.</summary>
    void EndJumps()
    {
        ReleaseHead();
        EndHands();
        VRRig.Instance.Recenter();
    }

    static float ScreenOff(Component screen, Transform head) =>
        Vector3.Angle(Flat(head.forward), Flat(screen.transform.position - head.position));

    /// <summary>
    /// vr.341 (#341): a recenter from the headset's menu on the title, with <c>UI.MenuFollow</c> Fixed so only the
    /// recenter can move the screen. The head jumps 1.4 m and 110 degrees; the screen must first be off it (else the
    /// step proves nothing) and then stand in front again. A wear sensor stuck at "not worn" changes nothing; with the
    /// headset taken off the event waits until it is worn.
    /// </summary>
    IEnumerator TitleRuntimeRecenterCheck()
    {
        if (SelfTestFeature.Hold)
        {
            stepSkip = "hold mode: the head is a person's";
            yield break;
        }
        yield return TitleHead();
        if (!stepOk || stepSkip != null)
            yield break;
        var rig = VRRig.Instance;
        var stage = TitleStage.Instance;
        var root = RootCanvasOf(FindAnyObjectByType<MainMenuPageHandler>());
        var follow = UIWorldFeature.Settings.MenuFollow;
        var followWas = follow.Value;
        var fails = new List<string>();
        var notes = new List<string>();
        bool InFront() =>
            Vector3.Distance(stage.Eye, rig.Head.position) <= InFrontGap
            && ScreenOff(root, rig.Head) <= InFrontOff;
        string At() =>
            F(
                $"eye point {Vector3.Distance(stage.Eye, rig.Head.position):0.00} m and screen {ScreenOff(root, rig.Head):0} deg off the head"
            );
        try
        {
            follow.Value = MenuFollowMode.Fixed;
            rig.Recenter();
            yield return Wait(0.3f);
            if (!InFront())
            {
                Fail("the title was not in front to start from: " + At());
                yield break;
            }
            var home = headAt;
            var level = headTurn;
            ScriptHead(
                home + level * new Vector3(1.2f, 0f, -0.7f),
                Quaternion.Euler(0f, 110f, 0f) * level
            );
            yield return Wait(0.3f);
            notes.Add("jumped without the event: " + At());
            if (InFront())
                fails.Add("the title moved by itself: the recenter below proves nothing");
            XRSessionState.Recenter.Signal(Time.unscaledTime);
            float t0 = Now;
            yield return WaitFor(InFront, 1f);
            notes.Add(F($"event: {At()} after {Now - t0:0.00} s"));
            if (!InFront())
                fails.Add("a recenter from the headset's menu left the title behind: " + At());
            yield return Shot("vr-341-title-recenter");

            // A sensor stuck at "not worn" never read worn, so nothing waits for it. Past a frame of "not reported",
            // or the real sensor's reading would make this a "taken off".
            bool? worn = null;
            XRBootstrapDriver.SelfTestPresence = () => worn;
            yield return Wait(0.1f);
            worn = false;
            yield return Wait(0.1f);
            yield return RuntimeRecenters(headAt + level * new Vector3(0.8f, 0f, 0f), headTurn);
            yield return WaitFor(InFront, 1f);
            notes.Add("sensor stuck at not worn: " + At());
            if (!InFront())
                fails.Add("a wear sensor stuck at \"not worn\" held the recenter: " + At());

            worn = true;
            yield return Wait(0.1f);
            worn = false;
            yield return Wait(0.1f);
            yield return RuntimeRecenters(home, level);
            yield return Wait(1.5f);
            if (InFront())
                fails.Add("the event moved the title with the headset off");
            worn = true;
            t0 = Now;
            yield return WaitFor(InFront, RuntimeRecenter.WornSettle + 0.5f);
            notes.Add(F($"worn again: {At()} after {Now - t0:0.00} s"));
            if (!InFront())
                fails.Add("the headset worn again after the event left the title behind: " + At());
            worn = null;
            yield return WaitFor(() => VRSession.HasFocus && FadeView.Alpha < 0.01f, 5f);
        }
        finally
        {
            XRBootstrapDriver.SelfTestPresence = null;
            follow.Value = followWas;
            EndJumps();
        }
        Conclude(fails, notes);
    }

    /// <summary>
    /// vr.342 (#342): the title at touch reach, <c>UI.MenuFollow</c> LazyFollow. A 0.3 m lean, swayed and then held,
    /// moves it less than 1 cm, and so do a 0.6 m step back with a trigger held and one with the keyboard up. Once the
    /// player stands still with nothing pressed, the eye point is at the head and a button within reach again.
    /// </summary>
    IEnumerator TitleStepAwayCheck()
    {
        if (SelfTestFeature.Hold)
        {
            stepSkip = "hold mode: the head is a person's";
            yield break;
        }
        if (!Plugin.Settings.TryGetEntry<float>("UI", "TitleReach", out var reach))
        {
            Fail("no UI.TitleReach setting");
            yield break;
        }
        yield return TitleHead();
        if (!stepOk || stepSkip != null)
            yield break;
        var rig = VRRig.Instance;
        var stage = TitleStage.Instance;
        var follow = UIWorldFeature.Settings.MenuFollow;
        var followWas = follow.Value;
        float reachWas = reach.Value;
        var fails = new List<string>();
        var notes = new List<string>();
        try
        {
            follow.Value = MenuFollowMode.LazyFollow;
            reach.Value = TitleLayout.TouchReach;
            rig.Recenter();
            yield return Wait(1f);
            var home = headAt;
            var level = headTurn;
            var back = level * Vector3.back;

            var eye = stage.Eye;
            for (float t0 = Now, t = 0f; t < 3f; t = Now - t0)
            {
                // Out and back twice, then held out.
                float lean = t < 2f ? 0.5f - 0.5f * Mathf.Cos(t * 2f * Mathf.PI) : 1f;
                ScriptHead(home - back * (0.3f * (t < 2f ? lean : Mathf.Clamp01(t - 2f))), level);
                yield return null;
            }
            yield return Wait(1f);
            Still("a 0.3 m lean", eye, stage.Eye, fails, notes);
            ScriptHead(home, level);
            yield return Wait(0.5f);

            Script(false).Trigger = 1f;
            yield return StepHead(home, home + back * 0.6f, level);
            yield return Wait(1.5f);
            Still("a step back with a trigger held", eye, stage.Eye, fails, notes);
            Script(false).Trigger = 0f;
            yield return Followed(stage, rig, "the trigger let go", fails, notes);
            yield return Shot("vr-342-title-step-away");

            eye = stage.Eye;
            if (VRKeyboard.TryOpenDialog("vr.342", 8, (_, _) => { }))
            {
                yield return StepHead(home + back * 0.6f, home, level);
                yield return Wait(1.5f);
                Still("a step with the keyboard up", eye, stage.Eye, fails, notes);
                VRKeyboard.CancelDialog();
                yield return Followed(stage, rig, "the keyboard closed", fails, notes);
            }
            else
                notes.Add("no keyboard to open");
        }
        finally
        {
            VRKeyboard.CancelDialog();
            follow.Value = followWas;
            reach.Value = reachWas;
            EndJumps();
        }
        Conclude(fails, notes);
    }

    /// <summary>A step in the room over half a second.</summary>
    IEnumerator StepHead(Vector3 from, Vector3 to, Quaternion level)
    {
        for (float t0 = Now; Now - t0 < 0.5f; )
        {
            ScriptHead(Vector3.Lerp(from, to, Mathf.SmoothStep(0f, 1f, (Now - t0) / 0.5f)), level);
            yield return null;
        }
        ScriptHead(to, level);
    }

    static void Still(
        string what,
        Vector3 before,
        Vector3 after,
        List<string> fails,
        List<string> notes
    )
    {
        float moved = Vector3.Distance(before, after);
        notes.Add(F($"{what}: moved {moved:0.000} m"));
        if (moved > 0.01f)
            fails.Add(F($"{what} moved the title {moved:0.000} m, want none"));
    }

    static IEnumerator Followed(
        TitleStage stage,
        VRRig rig,
        string after,
        List<string> fails,
        List<string> notes
    )
    {
        const float budget = 0.4f + LazyFollow.CatchUpBudget + CatchUpSlack;
        float Gap() => Vector3.Distance(stage.Eye, rig.Head.position);
        float t0 = Now;
        yield return WaitFor(() => Gap() <= InFrontGap, 3f);
        float took = Now - t0;
        // The buttons ride the panel's pose of the frame before.
        yield return Wait(0.1f);
        float button = stage.Depth.NearestButton(rig.Head.position);
        notes.Add(
            F(
                $"{after}: eye point {Gap():0.00} m off the head in {took:0.00} s, nearest button {button:0.00} m"
            )
        );
        if (Gap() > InFrontGap || took > budget)
            fails.Add(
                F($"{after}: the title was not back within {budget:0.0} s ({Gap():0.00} m off)")
            );
        else if (button > TitleLayout.TouchReach + 0.25f)
            fails.Add(F($"{after}: the nearest button is {button:0.00} m away, out of reach"));
    }

    /// <summary>
    /// vr.343 (#343): where the title's ground stands under the head. Without floor tracking the tracking origin is at
    /// the head's start, so a head at 0.1 m stands a standing eye height (1.65 m) over the beach. With floor tracking a
    /// head at 0.2 m known to be worn (a player lying down) has the screen at its eyes, 0.5 m up; with nothing to say it
    /// is worn the layout stays the old one, the screen at 0.5 m and the headset at its real 0.2 m.
    /// </summary>
    IEnumerator TitleFloorCheck()
    {
        if (SelfTestFeature.Hold)
        {
            stepSkip = "hold mode: the head is a person's";
            yield break;
        }
        yield return TitleHead();
        if (!stepOk || stepSkip != null)
            yield break;
        bool floorWas = XRRuntimeInfo.FloorTracking;
        var follow = UIWorldFeature.Settings.MenuFollow;
        var followWas = follow.Value;
        var fails = new List<string>();
        var notes = new List<string>();
        bool? worn = null;
        XRBootstrapDriver.SelfTestPresence = () => worn;
        try
        {
            follow.Value = MenuFollowMode.Fixed;
            yield return FloorCase("no floor tracking", false, 0.1f, 1.65f, 1.65f, fails, notes);
            yield return FloorCase(
                "lying down, not known worn",
                true,
                0.2f,
                0.2f,
                0.5f,
                fails,
                notes
            );
            worn = true;
            yield return Wait(0.1f);
            yield return FloorCase("lying down, worn", true, 0.2f, 0.5f, 0.5f, fails, notes);
            worn = null;
            yield return Wait(0.1f);
        }
        finally
        {
            XRBootstrapDriver.SelfTestPresence = null;
            XRRuntimeInfo.FloorTracking = floorWas;
            follow.Value = followWas;
            EndJumps();
        }
        Conclude(fails, notes);
    }

    IEnumerator FloorCase(
        string what,
        bool floorTracking,
        float headY,
        float wantHead,
        float wantEye,
        List<string> fails,
        List<string> notes
    )
    {
        var rig = VRRig.Instance;
        var stage = TitleStage.Instance;
        XRRuntimeInfo.FloorTracking = floorTracking;
        ScriptHead(new Vector3(headAt.x, headY, headAt.z), headTurn);
        yield return Wait(0.1f);
        rig.Recenter();
        yield return Wait(0.3f);
        float head = rig.Head.position.y - stage.Feet.y;
        float eye = stage.Eye.y - stage.Feet.y;
        var note = F(
            $"{what}, headset at {headY:0.0} m: the eyes {head:0.00} m and the screen {eye:0.00} m over the beach"
        );
        notes.Add(note);
        if (Mathf.Abs(head - wantHead) > 0.02f || Mathf.Abs(eye - wantEye) > 0.02f)
            fails.Add(F($"{note}, want {wantHead:0.00} and {wantEye:0.00}"));
    }

    /// <summary>
    /// vr.341b (#341, #343): the plain loading room through a recenter from the headset's menu. The head jumps 1.1 m,
    /// 0.45 m down and 100 degrees: the room's eye point and heading must be the head's again. Then the same without
    /// floor tracking and the head under the tracking origin, where the room used to keep its floor.
    /// </summary>
    IEnumerator LoadingRecenterCheck()
    {
        var space = FindAnyObjectByType<LoadingSpace>();
        var handler = RetrievableResourceSingleton<LoadingScreenHandler>.Instance;
        if (!Setting("UI.Loading", "LoadingSpace", true) || space == null || handler == null)
        {
            stepSkip = "UI.Loading.LoadingSpace is off";
            yield break;
        }
        yield return WaitFor(
            () => !LoadingScreenHandler.loading && FindAnyObjectByType<LoadingScreen>() == null,
            8f
        );
        yield return HandsAside();
        var home = VRInput.HeadPosition;
        var level = LevelNow();
        ScriptHead(home, level);
        bool floorWas = XRRuntimeInfo.FloorTracking;
        var fails = new List<string>();
        var notes = new List<string>();
        try
        {
            handler.LoadWithoutDisablingQueue(
                LoadingScreen.LoadingScreenType.Basic,
                null,
                HoldFor(6f)
            );
            yield return WaitFor(() => space.Shown, 5f);
            yield return Wait(1f);
            RoomInFront(space, "shown", true, fails, notes);
            ScriptHead(
                home + level * new Vector3(0.9f, 0f, 0.6f) + Vector3.down * 0.45f,
                Quaternion.Euler(0f, 100f, 0f) * level
            );
            // Two frames: the scout under the room must not start walking after the jump.
            yield return null;
            yield return null;
            RoomInFront(space, "jumped without the event", false, fails, notes);
            XRSessionState.Recenter.Signal(Time.unscaledTime);
            yield return Wait(0.5f);
            RoomInFront(space, "the headset menu's recenter", true, fails, notes);
            // The scout under the room recenters behind its blink, which the room shows too.
            yield return WaitFor(() => FadeView.Alpha < 0.05f, 2f);
            yield return Shot("vr-341b-loading-recenter");
            XRRuntimeInfo.FloorTracking = false;
            yield return RuntimeRecenters(new Vector3(home.x, -0.2f, home.z), level);
            yield return Wait(0.5f);
            RoomInFront(space, "no floor tracking, head at -0.2 m", true, fails, notes);
        }
        finally
        {
            XRRuntimeInfo.FloorTracking = floorWas;
            EndJumps();
        }
        yield return WaitFor(() => !LoadingScreenHandler.loading && !space.Shown, 15f);
        yield return Wait(1f);
        Conclude(fails, notes);
    }

    static void RoomInFront(
        LoadingSpace space,
        string when,
        bool want,
        List<string> fails,
        List<string> notes
    )
    {
        var eye = space.Camera.transform;
        float gap = Vector3.Distance(space.EyePoint, eye.position);
        float off = Vector3.Angle(Flat(eye.forward), Flat(space.Ahead));
        var note = F($"{when}: the room {gap:0.00} m and {off:0} deg off the head");
        notes.Add(note);
        bool inFront = gap <= InFrontGap && off <= InFrontOff;
        if (!space.Shown)
            fails.Add($"{when}: the loading room is gone");
        else if (inFront != want)
            fails.Add(
                want ? note : $"{when}: the room moved by itself, so the recenter proves nothing"
            );
    }

    /// <summary>
    /// vr.341c (#341): a recenter from the headset's menu in a run. The head jumps 0.8 m and 70 degrees under a standing
    /// player: one recenter, no stance push and no body travel for it, no debt left once the blink has cleared, and the
    /// player looks the way they did before (the jump turns the head in the room, not the world). Then #343's recenters
    /// lying down and without floor tracking (<see cref="RecentersAtHeights"/>).
    /// </summary>
    IEnumerator RunRuntimeRecenterStep()
    {
        Character c = null;
        yield return StanceSetup(x => c = x);
        if (c == null)
            yield break;
        var rig = VRRig.Instance;
        var home = CaseHome(rig);
        var level = LevelNow();
        var hands = HandsNow();
        ScriptHead(home, level);
        yield return Wait(0.5f);
        var body = c.Center;
        var look = Flat(rig.Head.forward);
        int pushes = StanceCounters.Pushes;
        int recentered = 0;
        Action count = () => recentered++;
        rig.Recentered += count;
        try
        {
            var move = level * new Vector3(0.6f, 0f, -0.55f);
            var turn = Quaternion.Euler(0f, 70f, 0f);
            // The tracking space moved, so the hands jump with the head.
            PlaceHands(hands, home, turn, move);
            yield return RuntimeRecenters(home + move, turn * level);
            yield return WaitFor(() => recentered > 0, 2f);
            yield return WaitFor(() => FadeView.Alpha < 0.05f, 2f);
            float debt = LevelOf(RigDriver.StanceDebt);
            // Past the stance walk's delay: a debt would be walked by now.
            yield return Wait(StanceDelay + 1f);
            float travel = LevelOf(c.Center - body);
            float off = Vector3.Angle(look, Flat(rig.Head.forward));
            pushes = StanceCounters.Pushes - pushes;
            var fails = new List<string>();
            var notes = new List<string>
            {
                F(
                    $"{recentered} recenter(s), {pushes} pushes, the body moved {travel:0.000} m, debt {debt:0.000} m after the blink, the view {off:0.0} deg off where it looked"
                ),
            };
            if (recentered != 1)
                fails.Add($"{recentered} recenters for one event, want 1");
            if (pushes != 0)
                fails.Add($"the body walked after the jump ({pushes} pushes)");
            if (travel > 0.1f)
                fails.Add(F($"the body moved {travel:0.000} m, want 0.1 at most"));
            if (debt > 0.05f)
                fails.Add(F($"the view came back {debt:0.000} m off the body, want 0.05 at most"));
            if (off > 5f)
                fails.Add(F($"the recenter turned the world {off:0} deg"));
            yield return RecentersAtHeights(c, rig, fails, notes);
            Conclude(fails, notes);
        }
        finally
        {
            rig.Recentered -= count;
        }
        ReleaseHead();
        yield return RecenterHead(rig);
    }
}
