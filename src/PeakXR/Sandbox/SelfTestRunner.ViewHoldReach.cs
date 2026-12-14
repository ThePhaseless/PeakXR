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
    /// gate is on (capped at the deadband before #290's fix, past it after), and the largest frame-to-frame root move
    /// (the reach's) with the gate on that frame.</summary>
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
        public Vector3 RootLast;
        public float JumpMost;
        public string JumpWhy = "none";

        public void Begin()
        {
            Seen = false;
            RootMost = DebtMost = HeldMost = Worst = JumpMost = 0f;
            WorstWhy = JumpWhy = "none";
            Recording = true;
        }
    }

    /// <summary>The view's offset from the mass centre's anchor: the view hold's, and the arms' shift the view leaves
    /// out.</summary>
    static Vector3 OffTheRoot() => RigDriver.ViewHeld - RigDriver.ViewArmsOff;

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
                w.RootLast = root;
            }
            float jump = FlatDistance(root, w.RootLast);
            w.RootLast = root;
            if (jump > w.JumpMost)
            {
                w.JumpMost = jump;
                w.JumpWhy = RigDriver.ViewHoldWhy ?? "on";
            }
            w.RootMost = Mathf.Max(w.RootMost, FlatDistance(root, w.Root0));
            w.DebtMost = Mathf.Max(w.DebtMost, FlatDistance(RigDriver.StanceDebt, w.Debt0));
            if (RigDriver.ViewHoldWhy == null)
                w.HeldMost = Mathf.Max(w.HeldMost, LevelOf(OffTheRoot()));
            float step = LevelOf(RigDriver.ArtificialViewStep);
            if (step > w.Worst)
            {
                w.Worst = step;
                w.WorstWhy = RigDriver.ViewHoldWhy ?? "on";
            }
        }
    }

    /// <summary>
    /// <c>vr.318-view-hold-reach</c>, on a level stand (as vr.311), empty handed. (a) Both hands behind the back, 1.6 s, so
    /// the recenter resets the hold with the arms folded back, as #285's red had the left arm (#297); then the head and
    /// hands 0.05 m forward over 1 s (<see cref="HeadForDebt"/>, inside the band: no walk), held 0.5 s, then a recenter: for
    /// 1.5 s from its switch the view's largest judged step is at most <see cref="StanceJudges.I1FrameStep"/>. A
    /// recenter rode the body's settle for the hold's 0.3 s engage, through the fade-in (#290); not reproduced on the
    /// rig, so a green (a) proves nothing alone, and <c>(a) no settle seen</c> notes a drawn root that moved under
    /// 0.01 m. (b) The recentered head stays over the body (no debt, as #290's red: <c>debt 0.000 m cause hold off view
    /// hold on</c>; with the head 0.12 m forward the lean took up all the root moved past the deadband, b28); 1.5 s,
    /// then the lean off (as vr.314: it armed BodyHold and turned the view hold's gate to lean through the reach, b30), then (within 8 s) the view hold's gate on and the body hold off for 1 s (a
    /// one-frame wait reached as the hold dropped, b29), then the right hand from behind the back to
    /// vr.311's hold pose in one frame (the left stays behind) and an apple given to it: the same limit over the reach,
    /// the give and 1.5 s after. The step makes its case when, with the view hold on and the body hold off before the
    /// reach and the gate on in the root's largest frame, the hold's offset reached <see cref="ViewHold.Deadband"/> with its gate on (less 1 mm) while the debt
    /// moved under 10 mm: past the deadband master carries the view, and a moving debt is the lean taking the reach
    /// (b28's logs: the reds' debt moved 0-5 mm, the saturated greens' 15-100 mm). b28's tuning: both hands from the sides moved the root
    /// 0.031-0.039 m (b27), under the deadband; both from behind the back over 0.25 s 0.14-0.15 m, which leans the body
    /// back until <c>BodyHold</c> gives up (<c>hold gave up view hold lean</c>, red on both builds); the right one over
    /// 0.25 s 0.085 m, which the lean took; the right one in a frame 0.068-0.077 m, red on master with #290's cause
    /// (<c>no lean view hold on</c>, 0.0024-0.0075 m) when the debt stays flat, green when the lean takes the excess,
    /// which the check reads as no case. Judging the root less the debt against the deadband past the held offset's
    /// length read two of four fixed runs as no case (the offset reached 0.060 m). Behind the back through (a)'s 1.5 s head-forward hold the body bowed: I1-height read
    /// 0.031-0.033 m against 0.030 m in half the runs, on both builds (b28), so that hold is 0.5 s. The arms and the item move the mass centre with
    /// no body travel; before #290's fix the hold carried the move past its deadband into the view (#285's run:
    /// 0.0041 m from a 0.062 m root jump). Both under <c>vr.318</c>; each names the worst visible frame and the hold's
    /// gate there. Then I4's baseline retaken with the apple held.
    /// </summary>
    /// <summary>vr.318 (b): how far under <see cref="ViewHold.Deadband"/> the hold's offset may peak and still count as
    /// saturated, and the debt move (m, level) from which the lean took the reach.</summary>
    const float ReachCaseSlack = 0.001f;
    const float ReachDebtMost = 0.010f;

    /// <summary>vr.318 (b): seconds the view hold's gate must stay on and the body hold off before the reach, and the
    /// longest wait for that: a hold armed before the lean went off runs out within 3 s
    /// (<see cref="BodyHold.MaxAfterLean"/>).</summary>
    const float ReachQuiet = 1f;
    const float ReachQuietMost = 8f;

    /// <summary>vr.318 (a): seconds the folded arms wait with the head over the body, then with the head forward,
    /// before the recenter: less of it bowed forward than b28's 2.1 s, which read I1-height 0.031-0.033 m.</summary>
    const float FoldOverBody = 1.6f;
    const float FoldForward = 0.5f;

    /// <summary>vr.318 (a): the head's forward offset, as debt, and the seconds it moves over. With the arms folded
    /// 0.08-0.12 m in 0.6 s bowed the body: the view-height hold went from the fold's 0.010-0.018 m to 0.028 m in the
    /// move, and I1-height read 0.029-0.033 m against 0.030 m (b28, b30).</summary>
    const float FoldForwardDebt = 0.05f;
    const float FoldForwardMove = 1f;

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
        // Both hands behind the back (past BehindBack's full depth, above its drop's fade, rotations kept), so (a)'s
        // recenter resets the hold with the arms folded back, as #285's red had the left arm when a warp reset it
        // (#297). Before the head goes forward, as in b28. Folded after the head-forward hold instead (b29), the hold
        // ran from the 8.5 deg bow until 3 s past the recenter, which is where (b)'s one-frame wait reached. A second
        // recenter before (b) left the body hold armed or the lean taking the reach (b28).
        yield return TcHandsTo(
            (
                home + level * new Vector3(-0.12f, -0.70f, -0.32f),
                scriptLeft.Rotation,
                home + level * new Vector3(0.12f, -0.70f, -0.32f),
                scriptRight.Rotation
            ),
            0.6f
        );
        yield return Wait(FoldOverBody);
        var hands = HandsNow();
        var fails = new List<string>();
        var held = forward * HeadForDebt(FoldForwardDebt);
        var watch = new ViewHoldWatch();
        StartCoroutine(WatchViewHold(watch));
        OnRestore(() => watch.On = false);

        // (a) A recenter with the head off the body.
        yield return MoveHead(home, level, hands, Vector3.zero, held, FoldForwardMove);
        yield return Wait(FoldForward);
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
                    $"(a) a recenter with the head 0.05 m off the body and the hands behind the back: the view's largest judged step {a.ViewStepMost:0.0000} m over {a.FloorFrames} frames; the worst visible frame {watch.Worst:0.0000} m with the view hold {watch.WorstWhy}; the drawn root moved {watch.RootMost:0.000} m after the fade-in"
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
        // The lean off for (b) (ClosedGate "setting off", as vr.314): the view hold's band is the lean's no more than
        // the body's, and the lean is what kept #290's path from showing. The folded arms leave the head 0.026-0.030 m
        // behind the eyes, a 0.6-1.0 deg back bend at the hold's 1 deg: it arms BodyHold for 3 s at a time, which lets
        // the lean take the reach (no case), and a bend moving through the reach's frames turns the view hold's gate
        // to lean, which carries them unjudged (b30: 0.0003 m on master). No forward offset kept that bend under 0.6
        // deg with I1-height in its limit (0.05 m: 0.9 deg, 0.021-0.023 m; 0.12 m: 0.5-0.6 deg, 0.029-0.031 m), nor
        // a shallower fold (b30).
        var poser = Avatar.AvatarPoseDriver.Of(c);
        var leanBack = SetForStep("Avatar", "BodyLean", false);
        yield return WaitFor(() => poser == null || poser.LeanWeight <= 0f, 2f);
        if (leanBack == null || poser != null && poser.LeanWeight > 0f)
            notes.Add(
                F(
                    $"(b) the lean did not go off (setting {(leanBack == null ? "missing" : "off")}, weight {(poser != null ? poser.LeanWeight : 0f):0.00})"
                )
            );
        yield return Wait(1.5f);
        // Reach once the view hold's gate has stayed on and the body hold off for ReachQuiet, as in #290's red (`no
        // lean view hold on`): a body hold armed at the reach lets the lean take the root's move past the deadband
        // (b28: 0.018 m into the debt, no view step on master). A single-frame wait passed as the hold dropped, and
        // the release and the reach fell on the same frames: the lean took 11-14 mm (b29, 5 of 5).
        float quietFrom = Now;
        float quietEnd = Now + ReachQuietMost;
        while (Now - quietFrom < ReachQuiet && Now <= quietEnd)
        {
            yield return null;
            if (RigDriver.ViewHoldWhy != null || (poser != null && poser.BodyHeld))
                quietFrom = Now;
        }
        float quiet = Now - quietFrom;
        string whyBefore = RigDriver.ViewHoldWhy ?? "on";
        bool bodyHeld = poser != null && poser.BodyHeld;
        // The view hold's level offset from the root before the reach (ViewHeld less the height, which is up).
        float heldBefore = LevelOf(OffTheRoot());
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
        // The hold reached its deadband with its gate on (master carries the view from there), after the quiet stretch,
        // with the gate on in the reach's frame (a lean moving through it carries the frame unjudged, b30 c1: 0.0003 m
        // on master; b28's reds all read on), and the lean took nothing (a moving debt is the lean taking the reach: no carry on master either).
        bool jumped =
            whyBefore == "on"
            && !bodyHeld
            && quiet >= ReachQuiet
            && watch.JumpWhy == "on"
            && watch.HeldMost >= ViewHold.Deadband - ReachCaseSlack
            && watch.DebtMost < ReachDebtMost;
        string view = F(
            $"the view's largest judged step {b.ViewStepMost:0.0000} m over {b.FloorFrames} frames; the worst visible frame {watch.Worst:0.0000} m with the view hold {watch.WorstWhy}; the drawn root moved {watch.RootMost:0.000} m (at most {watch.JumpMost:0.000} m in a frame, with the view hold {watch.JumpWhy}) and the debt {watch.DebtMost:0.000} m; the view hold's offset reached {watch.HeldMost:0.000} m with its gate on; before the reach the view hold {whyBefore} {heldBefore:0.000} m off the root and the body hold {(bodyHeld ? "on" : "off")}, both for {quiet:0.0} s"
        );
        StanceJudges.Judge(
            "vr.318",
            jumped && !float.IsNaN(b.ViewStepMost) && b.ViewStepMost <= StanceJudges.I1FrameStep,
            jumped
                ? "(b) a reach from behind the back and a grab with the head over the body: " + view
                : F(
                    $"(b) no reach jump seen (the view hold's offset under {ViewHold.Deadband - ReachCaseSlack:0.000} m with its gate on, the debt moved {ReachDebtMost:0.000} m or more, the view hold not on in the root's largest frame, or before the reach the view hold not on or the body hold on for {ReachQuiet:0.0} s): "
                ) + view,
            F($"{StanceJudges.I1FrameStep:0.0000} m a frame"),
            fails,
            notes,
            b
        );
        watch.On = false;
        // The lean back on before the settle and I4's baseline, which the rest of the run stands on.
        leanBack?.Invoke();

        yield return StanceSettle();
        // The setup's baseline stood empty handed: with the apple held the torso stands further over the hip (vr.311).
        yield return StanceJudges.Baseline(retake: true);
        ReleaseHead();
        Conclude(fails, notes);
    }
}
