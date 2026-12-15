using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.Rig;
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
    /// does, so a hold that armed and gave up between two frames still shows. <see cref="LetGo"/> is the reason the
    /// hold gave on the first frame it went from on to off by an outside reading: <c>kick</c>, its 1 s <c>cooldown</c>
    /// (a kick lasts one tick, so the edge frame usually reads the cooldown), or <c>offset</c>. <c>no lean</c>,
    /// <c>budget</c> and <c>gate</c> are the lean's own ends or a closed gate and do not count. Sampled once a frame
    /// (about 30 fps on the rig against 50 Hz physics): a gate that closes and reopens between two frames, or a
    /// <c>no lean</c> end followed by a kick in the same frame interval, also reads as <c>cooldown</c> on the edge
    /// frame. Before counting a red verdict as a product failure, read its <c>avatar.local</c> trace for a gate reason
    /// (<c>airborne</c>, <c>not upright</c>, <c>shove</c>, <c>outside</c>, <c>warping</c>, ...) or <c>no lean</c> just
    /// before the edge.</summary>
    sealed class BodyHoldWatch
    {
        public bool On = true;
        public bool Recording;
        public bool HeldSeen;
        public bool GaveUpSeen;
        public bool WasHeld;
        public string LetGo;
    }

    /// <summary>Feeds <paramref name="w"/> once a frame while it records.</summary>
    static IEnumerator WatchBodyHold(Avatar.AvatarPoseDriver poser, BodyHoldWatch w)
    {
        while (w.On)
        {
            yield return null;
            if (!w.Recording || poser == null)
                continue;
            bool held = poser.BodyHeld;
            w.HeldSeen |= held;
            w.GaveUpSeen |= poser.BodyGaveUp;
            // Only the on-to-off edge: a kick or cooldown while the hold is already off (its lean ended) lets nothing go.
            if (w.LetGo == null && w.WasHeld && !held)
            {
                string why = poser.BodyHoldWhy;
                if (why == "kick" || why == "cooldown" || why == "offset")
                    w.LetGo = why;
            }
            w.WasHeld = held;
        }
    }

    /// <summary>vr.319: seconds both hands take from behind the back to the hold pose, as b28's reds.</summary>
    const float SwingSeconds = 0.25f;

    /// <summary>vr.319: the drawn root's least level move (m) for a case, 12.5 times the step the view may make and 5/3 of
    /// <see cref="SwingMaxOffset"/>. Arms the trunk held back used to snap forward at the give and threw the root
    /// 0.070-0.152 m (23 launches); since they pass the own body (#362) the same swing threw it 0.022-0.083 m (16 swings,
    /// b65). The equip's snaps now always reach the bodies (#392): its first snap carries the lagging arms 0.5-0.64 m in
    /// one go, and the root moves 0.023-0.044 m (12 swings), where the snaps the next physics step undid used to add a
    /// lucky 0.05 m now and then. <see cref="BodyHold.MaxOffset"/> is out of this gesture's reach:
    /// <see cref="SwingMaxOffset"/> stands in for it.</summary>
    const float SwingRootMost = 0.025f;

    /// <summary>vr.319: <see cref="BodyHold.MaxOffset"/> (m) while the step runs, under <see cref="SwingRootMost"/>. At
    /// the player's 0.1 m the freed arms' snap stays inside it, and the step passed 3 of 3 with #299's fix taken out
    /// (b65). At 0.03 the snap's single jump of about 0.03 m (#392) made a hold without the fix give up only now and then;
    /// at 0.015 it gave up in 4 of 4 swings, and the fixed hold in none of 4.</summary>
    const float SwingMaxOffset = 0.015f;

    /// <summary>vr.319: how far back (real m) the head leans before the swing, for a bend well past the 1 degree that arms
    /// the hold. The folded arms alone bend 0.6, and the hold armed only on the jitter the lean read off the idle until
    /// #380.</summary>
    const float SwingLean = 0.03f;

    /// <summary>vr.319: swings made before one that never throws the root far enough fails as <c>no swing case</c>.</summary>
    const int SwingTries = 4;

    /// <summary>vr.319: a swing offset from the eye, given in real metres at the rig x1.031 it was tuned at, as the
    /// real offset that is as long in the world at this run's scale. The root's jump and
    /// <see cref="BodyHold.MaxOffset"/> are world metres: at a measured rig x0.911 the same real swing moved the arms
    /// 12 % less and the root 0.08-0.13 m (0.130-0.151 m at x1.031), short of the offset the hold has to live
    /// through.</summary>
    static Vector3 SwingOffset(float right, float up, float ahead) =>
        new Vector3(right, up, ahead) * RealScale.Real(MasterRigScale);

    /// <summary>
    /// <c>vr.319-two-arm-swing</c>, on a level stand (as vr.311), empty handed, the lean on (it arms the body hold).
    /// Both hands behind the back, as vr.318 (a)'s fold, for 1.6 s, then the head <see cref="SwingLean"/> back, which arms
    /// the hold (its lean is at least 1 deg). Then both hands to vr.311's hold pose over
    /// <see cref="SwingSeconds"/> and an apple given to the right: over the swing, the give and 1.5 s after, the
    /// view's largest judged step is at most <see cref="StanceJudges.I1FrameStep"/>. The grab stays in: its equip runs
    /// <c>SnapToAnimation</c>, which teleports the lagging arms onto their targets with no velocity, and b28's root
    /// jumped on the frame after the apple's first fit in every red. The hold summed the arm ends into the centre it
    /// held, read that jump as an offset and gave up, and the view rode the body (b28: 0.0247/0.0202 m on master and
    /// 0.0434/0.0030 m on #290's fix, 4 of 4 red, all <c>hold gave up view hold lean</c>). The hold gives up past <see cref="SwingMaxOffset"/> here. The step makes its case when
    /// the body hold was on (or gave up) in the window and the drawn root moved at least <see cref="SwingRootMost"/>;
    /// otherwise <c>no swing case</c> fails the judge. The step also fails when the body hold gave up in the window, or
    /// went from on to off by a <c>kick</c>, <c>cooldown</c> or <c>offset</c> (<see cref="BodyHoldWatch"/>): in b35 the
    /// view check passed on fc9b8d16 while the hold gave up (the view hold <c>on</c> masked a 0.12 m root jump), and on
    /// 5ecaca47 while the hold let go by a kick before the grab. Then I4's baseline retaken with the apple held.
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
        var fails = new List<string>();
        var poser = Avatar.AvatarPoseDriver.Of(c);
        if (poser != null)
        {
            float maxOffset = poser.BodyHoldMaxOffset;
            OnRestore(() => poser.BodyHoldMaxOffset = maxOffset);
            poser.BodyHoldMaxOffset = SwingMaxOffset;
        }
        for (int swing = 1; ; swing++)
        {
            // Both hands behind the back, as vr.318 (a), rotations kept; the setup already recentered over the body.
            yield return TcHandsTo(
                (
                    home + level * SwingOffset(-0.12f, -0.70f, -0.32f),
                    scriptLeft.Rotation,
                    home + level * SwingOffset(0.12f, -0.70f, -0.32f),
                    scriptRight.Rotation
                ),
                0.6f
            );
            yield return Wait(FoldOverBody);
            yield return MoveHead(
                home,
                level,
                HandsNow(),
                Vector3.zero,
                level * Vector3.back * SwingLean,
                0.4f
            );
            yield return Wait(0.5f);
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
            var reachL = home + level * SwingOffset(-0.18f, -0.30f, 0.50f);
            var reachR = home + level * SwingOffset(0.18f, -0.30f, 0.50f);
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
            bool clean =
                !hold.GaveUpSeen
                && hold.LetGo == null
                && !float.IsNaN(w.ViewStepMost)
                && w.ViewStepMost <= StanceJudges.I1FrameStep;
            // How far the give throws the root is the physics tick's luck (0.07-0.14 m, b64): a clean swing that threw it too
            // little proves nothing either way, so it is made again.
            if (!swung && clean && swing < SwingTries)
            {
                notes.Add(
                    F($"swing {swing} moved the root only {watch.RootMost:0.000} m, made again")
                );
                watch.On = hold.On = false;
                yield return DropHeld();
                EmptyHotbar(c);
                ScriptHead(home, level);
                yield return StanceSettle();
                continue;
            }
            string view = F(
                $"the view's largest judged step {w.ViewStepMost:0.0000} m over {w.FloorFrames} frames; the worst visible frame {watch.Worst:0.0000} m with the view hold {watch.WorstWhy}; the drawn root moved {watch.RootMost:0.000} m (at most {watch.JumpMost:0.000} m in a frame, with the view hold {watch.JumpWhy}); the body hold {(hold.HeldSeen ? "on" : "never on")} in the window and {(hold.GaveUpSeen ? "gave up" : "never gave up")}; {(hold.LetGo != null ? "let go by " + hold.LetGo + " after arming" : "no let-go after arming")}; lean gate {leanGate} before the swing; {ScaleNote()}"
            );
            StanceJudges.Judge(
                "vr.319",
                swung && clean,
                swung
                    ? "both hands from behind the back to the hold pose over 0.25 s and an apple given: "
                        + view
                    : F(
                        $"no swing case (the body hold never on nor gave up in the window, or the drawn root under {SwingRootMost:0.00} m): "
                    ) + view,
                F(
                    $"{StanceJudges.I1FrameStep:0.0000} m a frame; no give-up, no kick, cooldown or offset release"
                ),
                fails,
                notes,
                w
            );
            watch.On = hold.On = false;
            break;
        }

        ScriptHead(home, level);
        yield return StanceSettle();
        // The setup's baseline stood empty handed: with the apple held the torso stands further over the hip (vr.311).
        yield return StanceJudges.Baseline(retake: true);
        ReleaseHead();
        Conclude(fails, notes);
    }
}
