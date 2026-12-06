using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.319-two-arm-swing</c> (#299): the body hold through both arms swung forward from behind the back into a grab,
/// with the lean on. A stance step: I1, I2 and I4 run over it.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>vr.319's per-frame watch of the body hold: whether it was on, and whether it gave up, on any frame
    /// while it records. A give-up needs the hold on (<see cref="BodyHold.GaveUp"/>), and it lasts while the lean
    /// does, so a hold that armed and gave up between two frames still shows.</summary>
    sealed class BodyHoldWatch
    {
        public bool On = true;
        public bool Recording;
        public bool HeldSeen;
        public bool GaveUpSeen;
    }

    /// <summary>Feeds <paramref name="w"/> once a frame while it records.</summary>
    static IEnumerator WatchBodyHold(Avatar.AvatarPoseDriver poser, BodyHoldWatch w)
    {
        while (w.On)
        {
            yield return null;
            if (!w.Recording || poser == null)
                continue;
            w.HeldSeen |= poser.BodyHeld;
            w.GaveUpSeen |= poser.BodyGaveUp;
        }
    }

    /// <summary>vr.319: seconds both hands take from behind the back to the hold pose, as b28's reds.</summary>
    const float SwingSeconds = 0.25f;

    /// <summary>vr.319: the drawn root's least level move (m) for a case, <see cref="BodyHold.MaxOffset"/>'s
    /// default; b28's reds moved it 0.141-0.155 m.</summary>
    const float SwingRootMost = 0.10f;

    /// <summary>
    /// <c>vr.319-two-arm-swing</c>, on a level stand (as vr.311), empty handed, the lean on (it arms the body hold).
    /// Both hands behind the back, as vr.318 (a)'s fold, for 1.6 s: the folded arms leave a 0.6-1.0 deg back bend at
    /// the hold's 1 deg, so the hold re-arms for about 3 s at a time. Then both hands to vr.311's hold pose over
    /// <see cref="SwingSeconds"/> and an apple given to the right: over the swing, the give and 1.5 s after, the
    /// view's largest judged step is at most <see cref="StanceJudges.I1FrameStep"/>. The grab stays in: its equip runs
    /// <c>SnapToAnimation</c>, which teleports the lagging arms onto their targets with no velocity, and b28's root
    /// jumped on the frame after the apple's first fit in every red. The hold summed the arm ends into the centre it
    /// held, read that jump as an offset and gave up, and the view rode the body (b28: 0.0247/0.0202 m on master and
    /// 0.0434/0.0030 m on #290's fix, 4 of 4 red, all <c>hold gave up view hold lean</c>). The step makes its case when
    /// the body hold was on (or gave up) in the window and the drawn root moved at least <see cref="SwingRootMost"/>;
    /// otherwise <c>no swing case</c> fails the judge. Then I4's baseline retaken with the apple held.
    /// </summary>
    IEnumerator TwoArmSwingStep()
    {
        var notes = new List<string>();
        // Before the setup, as vr.311: its turn and baseline then stand on the level stand.
        var c0 = Character.localCharacter;
        var rig0 = VRRig.Instance;
        if (c0 != null && rig0 != null)
            yield return LevelStand(c0, rig0, "vr.319", notes);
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
        ScriptHead(home, level);
        // Both hands behind the back, as vr.318 (a), rotations kept; the setup already recentered over the body.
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
        var fails = new List<string>();
        var poser = Avatar.AvatarPoseDriver.Of(c);
        string leanGate = poser != null ? poser.LeanGate ?? "open" : "no driver";
        var watch = new ViewHoldWatch();
        StartCoroutine(WatchViewHold(watch));
        OnRestore(() => watch.On = false);
        var hold = new BodyHoldWatch();
        StartCoroutine(WatchBodyHold(poser, hold));
        OnRestore(() => hold.On = false);

        watch.Begin();
        hold.Recording = true;
        var w = StanceSampler.Open();
        // Both hands to about vr.311's hold pose, some 0.64 m ahead of the hip, at a constant speed.
        var down = HandsNow();
        var reachL = home + level * new Vector3(-0.18f, -0.30f, 0.50f);
        var reachR = home + level * new Vector3(0.18f, -0.30f, 0.50f);
        float t0 = Now;
        while (Now - t0 < SwingSeconds)
        {
            float k = (Now - t0) / SwingSeconds;
            scriptLeft.Position = Vector3.Lerp(down.Left, reachL, k);
            scriptRight.Position = Vector3.Lerp(down.Right, reachR, k);
            yield return null;
        }
        scriptLeft.Position = reachL;
        scriptRight.Position = reachR;
        yield return GiveAndHold(FindItem(SandboxActions.Items, AppleFragment));
        if (!stepOk)
        {
            watch.Recording = hold.Recording = false;
            StanceSampler.Close(w);
            ReleaseHead();
            yield break;
        }
        yield return Wait(1.5f);
        watch.Recording = hold.Recording = false;
        StanceSampler.Close(w);
        bool swung = (hold.HeldSeen || hold.GaveUpSeen) && watch.RootMost >= SwingRootMost;
        string view = F(
            $"the view's largest judged step {w.ViewStepMost:0.0000} m over {w.FloorFrames} frames; the worst visible frame {watch.Worst:0.0000} m with the view hold {watch.WorstWhy}; the drawn root moved {watch.RootMost:0.000} m (at most {watch.JumpMost:0.000} m in a frame, with the view hold {watch.JumpWhy}); the body hold {(hold.HeldSeen ? "on" : "never on")} in the window and {(hold.GaveUpSeen ? "gave up" : "never gave up")}; lean gate {leanGate} before the swing"
        );
        StanceJudges.Judge(
            "vr.319",
            swung && !float.IsNaN(w.ViewStepMost) && w.ViewStepMost <= StanceJudges.I1FrameStep,
            swung
                ? "both hands from behind the back to the hold pose over 0.25 s and an apple given: "
                    + view
                : F(
                    $"no swing case (the body hold never on nor gave up in the window, or the drawn root under {SwingRootMost:0.00} m): "
                ) + view,
            F($"{StanceJudges.I1FrameStep:0.0000} m a frame"),
            fails,
            notes,
            w
        );
        watch.On = hold.On = false;

        yield return StanceSettle();
        // The setup's baseline stood empty handed: with the apple held the torso stands further over the hip (vr.311).
        yield return StanceJudges.Baseline(retake: true);
        ReleaseHead();
        Conclude(fails, notes);
    }
}
