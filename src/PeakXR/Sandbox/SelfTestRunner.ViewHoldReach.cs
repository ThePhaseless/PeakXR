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
    /// hold's gate on that frame, and the drawn root's largest level move from the first visible frame.</summary>
    sealed class ViewHoldWatch
    {
        public bool On = true;
        public bool Recording;
        public bool Seen;
        public Vector3 Root0;
        public float RootMost;
        public float Worst;
        public string WorstWhy = "none";

        public void Begin()
        {
            Seen = false;
            RootMost = Worst = 0f;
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
            }
            w.RootMost = Mathf.Max(w.RootMost, FlatDistance(root, w.Root0));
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
    /// (<see cref="HeadForDebt"/>, inside the band: no walk), held 1.5 s, then a recenter: for 1.5 s from its switch
    /// the view's largest judged step is at most <see cref="StanceJudges.I1FrameStep"/>. A recenter rode the body's
    /// settle for the hold's 0.3 s engage, through the fade-in (#290); not reproduced on the rig, so a green (a) proves
    /// nothing alone, and <c>(a) no settle seen</c> notes a drawn root that moved under 0.01 m. (b) The head 0.12 m
    /// forward again, both hands hanging 1.5 s, then a 0.25 s reach to vr.311's hold pose and an apple given to the
    /// hand: the same limit over the reach, the give and 1.5 s after, and the drawn root must have moved at least
    /// <see cref="ViewHold.Deadband"/> with the hold on before the reach, or the step did not make its case. The arms
    /// and the item move the mass centre with no body travel; before #290's fix the hold carried the move past its
    /// deadband into the view (#285's run: 0.0041 m from a 0.062 m root jump). Both under <c>vr.318</c>; each names the
    /// worst visible frame and the hold's gate there. Then the head back over the body and I4's baseline retaken with
    /// the apple held.
    /// </summary>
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
        var hands = HandsNow();
        ScriptHead(home, level);
        var fails = new List<string>();
        var held = forward * HeadForDebt(0.12f);
        var watch = new ViewHoldWatch();
        StartCoroutine(WatchViewHold(watch));
        OnRestore(() => watch.On = false);

        // (a) A recenter with the head off the body.
        yield return MoveHead(home, level, hands, Vector3.zero, held, 0.6f);
        yield return Wait(1.5f);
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
                    $"(a) a recenter with the head 0.12 m off the body: the view's largest judged step {a.ViewStepMost:0.0000} m over {a.FloorFrames} frames; the worst visible frame {watch.Worst:0.0000} m with the view hold {watch.WorstWhy}; the drawn root moved {watch.RootMost:0.000} m after the fade-in"
                )
                : "(a) the recenter never switched in 3 s",
            F($"{StanceJudges.I1FrameStep:0.0000} m a frame"),
            fails,
            notes,
            a
        );
        if (recentered && watch.RootMost < 0.01f)
            notes.Add("(a) no settle seen");
        // The recenter made the scripted head's spot, home + held, the new zero.
        home += held;
        hands = HandsNow();

        // (b) A reach and a grab with the head off the body.
        yield return MoveHead(home, level, hands, Vector3.zero, held, 0.6f);
        var eye = home + held;
        // Hanging at the sides, rotations kept.
        yield return TcHandsTo(
            (
                eye + level * new Vector3(-0.22f, -0.65f, 0f),
                scriptLeft.Rotation,
                eye + level * new Vector3(0.22f, -0.65f, 0f),
                scriptRight.Rotation
            ),
            0.4f
        );
        yield return Wait(1.5f);
        string whyBefore = RigDriver.ViewHoldWhy ?? "on";
        watch.Begin();
        var b = StanceSampler.Open();
        // About vr.311's hold pose, the hand some 0.64 m ahead of the hip, at a constant speed.
        var down = HandsNow();
        var reachL = eye + level * new Vector3(-0.18f, -0.30f, 0.50f);
        var reachR = eye + level * new Vector3(0.18f, -0.30f, 0.50f);
        float t0 = Now;
        while (Now - t0 < 0.25f)
        {
            float k = (Now - t0) / 0.25f;
            scriptLeft.Position = Vector3.Lerp(down.Left, reachL, k);
            scriptRight.Position = Vector3.Lerp(down.Right, reachR, k);
            yield return null;
        }
        scriptLeft.Position = reachL;
        scriptRight.Position = reachR;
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
        bool jumped = whyBefore == "on" && watch.RootMost >= ViewHold.Deadband;
        string view = F(
            $"the view's largest judged step {b.ViewStepMost:0.0000} m over {b.FloorFrames} frames; the worst visible frame {watch.Worst:0.0000} m with the view hold {watch.WorstWhy}; the drawn root moved {watch.RootMost:0.000} m, the view hold {whyBefore} before the reach"
        );
        StanceJudges.Judge(
            "vr.318",
            jumped && !float.IsNaN(b.ViewStepMost) && b.ViewStepMost <= StanceJudges.I1FrameStep,
            jumped
                ? "(b) a reach and a grab with the head 0.12 m off the body: " + view
                : F(
                    $"(b) no reach jump seen (the root under {ViewHold.Deadband:0.00} m or the hold not on before the reach): "
                ) + view,
            F($"{StanceJudges.I1FrameStep:0.0000} m a frame"),
            fails,
            notes,
            b
        );
        watch.On = false;

        // The head back over the body, the hands kept on it, so nothing jumps under I1.
        var reached = HandsNow();
        yield return MoveHead(
            home,
            level,
            (reached.Left - held, reached.LeftTurn, reached.Right - held, reached.RightTurn),
            held,
            Vector3.zero,
            0.6f
        );
        yield return StanceSettle();
        // The setup's baseline stood empty handed: with the apple held the torso stands further over the hip (vr.311).
        yield return StanceJudges.Baseline(retake: true);
        ReleaseHead();
        Conclude(fails, notes);
    }
}
