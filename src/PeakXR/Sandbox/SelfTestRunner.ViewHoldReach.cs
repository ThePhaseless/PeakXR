using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.Rig;
using PeakXR.UI.Common;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.318-view-hold-reach</c> (#290): the view hold through what moves the mass centre the view rides with no body
/// travel. A stance step: I1, I2 and I4 run over it.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>vr.318's per-frame watch of the visible frames: the worst level artificial view step and the view
    /// hold's gate on that frame, the drawn root's largest level move from the first visible frame, the stance debt's
    /// (what a lean took of that move, so not the view hold's to carry) and the view hold's largest offset while its
    /// gate is on (capped at the deadband before #290's fix, past it after).</summary>
    sealed class ViewHoldWatch
    {
        public bool On = true;
        public bool Recording;
        public bool Seen;
        public Vector3 Root0;
        public float RootMost;
        public Vector3 Debt0;
        public float DebtMost;
        public float HeldMost;
        public float Worst;
        public string WorstWhy = "none";

        public void Begin()
        {
            Seen = false;
            RootMost = DebtMost = HeldMost = Worst = 0f;
            WorstWhy = "none";
            Recording = true;
        }
    }

    /// <summary>Feeds <paramref name="w"/> at the end of each frame, after the rig's LateUpdate has placed the view,
    /// while it records; skips the black frames (I2's).</summary>
    static IEnumerator WatchViewHold(ViewHoldWatch w)
    {
        var end = new WaitForEndOfFrame();
        while (w.On)
        {
            yield return end;
            if (!w.Recording || FadeView.Alpha >= 0.99f)
                continue;
            var root = StanceSampler.Root;
            if (!w.Seen)
            {
                w.Seen = true;
                w.Root0 = root;
                w.Debt0 = RigDriver.StanceDebt;
            }
            w.RootMost = Mathf.Max(w.RootMost, FlatDistance(root, w.Root0));
            w.DebtMost = Mathf.Max(w.DebtMost, FlatDistance(RigDriver.StanceDebt, w.Debt0));
            if (RigDriver.ViewHoldWhy == null)
                w.HeldMost = Mathf.Max(w.HeldMost, LevelOf(RigDriver.ViewHeld));
            float step = LevelOf(RigDriver.ArtificialViewStep);
            if (step > w.Worst)
            {
                w.Worst = step;
                w.WorstWhy = RigDriver.ViewHoldWhy ?? "on";
            }
        }
    }

    /// <summary>
    /// <c>vr.318-view-hold-reach</c>, on a level stand (as vr.311), empty handed. (a) The head and hands 0.12 m forward
    /// (<see cref="HeadForDebt"/>, inside the band: no walk), held 1.5 s, then both hands behind the back, so the
    /// recenter resets the hold with the arms folded back, as #285's red had the left arm (#297), then a recenter: for
    /// 1.5 s from its switch the view's largest judged step is at most <see cref="StanceJudges.I1FrameStep"/>. A
    /// recenter rode the body's settle for the hold's 0.3 s engage, through the fade-in (#290); not reproduced on the
    /// rig, so a green (a) proves nothing alone, and <c>(a) no settle seen</c> notes a drawn root that moved under
    /// 0.01 m. (b) The recentered head stays over the body (no debt, as #290's red: <c>debt 0.000 m cause hold off view
    /// hold on</c>; with the head 0.12 m forward the lean took up all the root moved past the deadband, b28); 1.5 s,
    /// then (within 4 s) the view hold's gate on and the body hold off, then the right hand from behind the back to
    /// vr.311's hold pose in one frame (the left stays behind) and an apple given to it: the same limit over the reach,
    /// the give and 1.5 s after. The step makes its case when, with the view hold on and the body hold off before the
    /// reach, the hold's offset reached <see cref="ViewHold.Deadband"/> with its gate on (less 1 mm) while the debt
    /// moved under 10 mm: past the deadband master carries the view, and a moving debt is the lean taking the reach
    /// (b28's logs: the reds' debt moved 0-5 mm, the saturated greens' 15-100 mm). b28's tuning: both hands from the sides moved the root
    /// 0.031-0.039 m (b27), under the deadband; both from behind the back over 0.25 s 0.14-0.15 m, which leans the body
    /// back until <c>BodyHold</c> gives up (<c>hold gave up view hold lean</c>, red on both builds); the right one over
    /// 0.25 s 0.085 m, which the lean took; the right one in a frame 0.068-0.077 m, red on master with #290's cause
    /// (<c>no lean view hold on</c>, 0.0024-0.0075 m) when the debt stays flat, green when the lean takes the excess,
    /// which the check reads as no case. Judging the root less the debt against the deadband past the held offset's
    /// length read two of four fixed runs as no case (the offset reached 0.060 m). Behind the back through (a)'s head-forward hold the body bowed: I1-height read
    /// 0.031-0.033 m against 0.030 m in half the runs, on both builds (b28), so the hands go back only after it. The arms and the item move the mass centre with
    /// no body travel; before #290's fix the hold carried the move past its deadband into the view (#285's run:
    /// 0.0041 m from a 0.062 m root jump). Both under <c>vr.318</c>; each names the worst visible frame and the hold's
    /// gate there. Then I4's baseline retaken with the apple held.
    /// </summary>
    /// <summary>vr.318 (b): how far under <see cref="ViewHold.Deadband"/> the hold's offset may peak and still count as
    /// saturated, and the debt move (m, level) from which the lean took the reach.</summary>
    const float ReachCaseSlack = 0.001f;
    const float ReachDebtMost = 0.010f;

    IEnumerator ViewHoldReachStep()
    {
        var notes = new List<string>();
        // Before the setup, as vr.311: its turn and baseline then stand on the level stand.
        var c0 = Character.localCharacter;
        var rig0 = VRRig.Instance;
        if (c0 != null && rig0 != null)
            yield return LevelStand(c0, rig0, "vr.318", notes);
        Character c = null;
        yield return StanceSetup(x => c = x);
        if (c == null)
            yield break;
        // The setup's restore replaces the level slab's.
        OnRestore(RemoveTestSlab);
        EmptyHotbar(c);
        var rig = VRRig.Instance;
        var home = CaseHome(rig);
        var level = LevelNow();
        var forward = level * Vector3.forward;
        ScriptHead(home, level);
        var hands = HandsNow();
        var fails = new List<string>();
        var held = forward * HeadForDebt(0.12f);
        var watch = new ViewHoldWatch();
        StartCoroutine(WatchViewHold(watch));
        OnRestore(() => watch.On = false);

        // (a) A recenter with the head off the body.
        yield return MoveHead(home, level, hands, Vector3.zero, held, 0.6f);
        yield return Wait(1.5f);
        // Then both hands behind the back (past BehindBack's full depth, above its drop's fade, rotations kept), so the
        // recenter resets the hold with the arms folded back, as #285's red had the left arm when a warp reset it
        // (#297). Only now: held through the head-forward 1.5 s the body bowed and I1-height read 0.031-0.033 m
        // against 0.030 m (b28). A second recenter before (b) instead left the body hold armed or the lean taking the
        // reach (b28).
        yield return TcHandsTo(
            (
                home + held + level * new Vector3(-0.12f, -0.70f, -0.32f),
                scriptLeft.Rotation,
                home + held + level * new Vector3(0.12f, -0.70f, -0.32f),
                scriptRight.Rotation
            ),
            0.6f
        );
        var a = StanceSampler.Open();
        bool recentered = false;
        Action onRecenter = () => recentered = true;
        rig.Recentered += onRecenter;
        rig.Recenter();
        yield return WaitFor(() => recentered, 3f);
        rig.Recentered -= onRecenter;
        watch.Begin();
        yield return Wait(1.5f);
        watch.Recording = false;
        StanceSampler.Close(a);
        StanceJudges.Judge(
            "vr.318",
            recentered
                && !float.IsNaN(a.ViewStepMost)
                && a.ViewStepMost <= StanceJudges.I1FrameStep,
            recentered
                ? F(
                    $"(a) a recenter with the head 0.12 m off the body and the hands behind the back: the view's largest judged step {a.ViewStepMost:0.0000} m over {a.FloorFrames} frames; the worst visible frame {watch.Worst:0.0000} m with the view hold {watch.WorstWhy}; the drawn root moved {watch.RootMost:0.000} m after the fade-in"
                )
                : "(a) the recenter never switched in 3 s",
            F($"{StanceJudges.I1FrameStep:0.0000} m a frame"),
            fails,
            notes,
            a
        );
        if (recentered && watch.RootMost < 0.01f)
            notes.Add("(a) no settle seen");
        // The recenter made the scripted head's spot, home + held, the new zero, with the body under it.
        home += held;

        // (b) A reach from behind the back and a grab with the head over the body: no debt, as in #290's red; with the
        // head 0.12 m forward the lean took up all past the deadband (b28: 0.050 m held, 0.068 m off the debt).
        var eye = home;
        yield return Wait(1.5f);
        // Reach once the view hold's gate is on and the body hold off, as in #290's red (`no lean view hold on`): the
        // gate flickers to lean on the slight back lean the hands leave, and a body hold armed on it lets the lean
        // take the root's move past the deadband (b28: 0.018 m into the debt, no view step on master).
        var poser = Avatar.AvatarPoseDriver.Of(c);
        yield return WaitFor(
            () => RigDriver.ViewHoldWhy == null && (poser == null || !poser.BodyHeld),
            4f
        );
        string whyBefore = RigDriver.ViewHoldWhy ?? "on";
        bool bodyHeld = poser != null && poser.BodyHeld;
        // The view hold's level offset from the root before the reach (ViewHeld less the height, which is up).
        float heldBefore = LevelOf(RigDriver.ViewHeld);
        watch.Begin();
        var b = StanceSampler.Open();
        // The right hand to about vr.311's hold pose, some 0.64 m ahead of the hip, in one frame, as #285's folded arm
        // came out at the hand-over; the left stays behind the back. Both arms lean the body back until BodyHold gives
        // up, and over 0.25 s the lean takes the excess (b28); #290's red jumped 0.056 m with no lean.
        scriptRight.Position = eye + level * new Vector3(0.18f, -0.30f, 0.50f);
        yield return null;
        yield return GiveAndHold(FindItem(SandboxActions.Items, AppleFragment));
        if (!stepOk)
        {
            watch.Recording = false;
            StanceSampler.Close(b);
            ReleaseHead();
            yield break;
        }
        yield return Wait(1.5f);
        watch.Recording = false;
        StanceSampler.Close(b);
        // The hold reached its deadband with its gate on (master carries the view from there) and the lean took
        // nothing (a moving debt is the lean taking the reach: no carry on master either).
        bool jumped =
            whyBefore == "on"
            && !bodyHeld
            && watch.HeldMost >= ViewHold.Deadband - ReachCaseSlack
            && watch.DebtMost < ReachDebtMost;
        string view = F(
            $"the view's largest judged step {b.ViewStepMost:0.0000} m over {b.FloorFrames} frames; the worst visible frame {watch.Worst:0.0000} m with the view hold {watch.WorstWhy}; the drawn root moved {watch.RootMost:0.000} m and the debt {watch.DebtMost:0.000} m; the view hold's offset reached {watch.HeldMost:0.000} m with its gate on; before the reach the view hold {whyBefore} {heldBefore:0.000} m off the root and the body hold {(bodyHeld ? "on" : "off")}"
        );
        StanceJudges.Judge(
            "vr.318",
            jumped && !float.IsNaN(b.ViewStepMost) && b.ViewStepMost <= StanceJudges.I1FrameStep,
            jumped
                ? "(b) a reach from behind the back and a grab with the head over the body: " + view
                : F(
                    $"(b) no reach jump seen (the view hold's offset under {ViewHold.Deadband - ReachCaseSlack:0.000} m with its gate on, the debt moved {ReachDebtMost:0.000} m or more, or before the reach the view hold not on or the body hold on): "
                ) + view,
            F($"{StanceJudges.I1FrameStep:0.0000} m a frame"),
            fails,
            notes,
            b
        );
        watch.On = false;

        yield return StanceSettle();
        // The setup's baseline stood empty handed: with the apple held the torso stands further over the hip (vr.311).
        yield return StanceJudges.Baseline(retake: true);
        ReleaseHead();
        Conclude(fails, notes);
    }
}
