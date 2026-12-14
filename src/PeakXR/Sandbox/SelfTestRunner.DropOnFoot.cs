using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.Locomotion;
using PeakXR.Rig;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.321-drop-on-foot</c> (#382): an item let go over the scout's own feet leaves the view where it is. A stance
/// step: I1, I2 and I4 run over it.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>vr.321: drops made in one hand before one that never rolls under the feet fails as <c>no case</c>.</summary>
    const int FootDropTries = 5;

    /// <summary>
    /// <c>vr.321-drop-on-foot</c>, on a level stand (as vr.311), with each hand: the RopeShooter held 0.7 m over the
    /// ground between the feet, swept 0.3 m aside and let go on the way, then 1.5 s. The ground under the feet never reads
    /// as moving or steep (<see cref="LocomotionInput.SlideOrGround"/>, which lets go of the body and the view hold), and
    /// the view's largest judged step is at most <see cref="StanceJudges.I1FrameStep"/>. The step makes its case when the
    /// item moved under the feet (<see cref="LocomotionInput.LooseUnderfoot"/>); a drop that rolled away is made again.
    /// </summary>
    IEnumerator DropOnFootStep()
    {
        var notes = new List<string>();
        var shooter = FindItem(SandboxActions.Items, "RopeShooter");
        if (shooter == null)
        {
            stepSkip = "no RopeShooter item";
            yield break;
        }
        // Before the setup, as vr.311: its turn and baseline then stand on the level stand.
        var c0 = Character.localCharacter;
        var rig0 = VRRig.Instance;
        if (c0 != null && rig0 != null)
            yield return LevelStand(c0, rig0, "vr.321", notes);
        Character c = null;
        yield return StanceSetup(x => c = x);
        if (c == null)
            yield break;
        OnRestore(RemoveTestSlab);
        EmptyHotbar(c);
        var rig = VRRig.Instance;
        var level = LevelNow();
        ScriptHead(CaseHome(rig), level);
        var rest = HandsNow();
        var fails = new List<string>();
        foreach (bool left in BothHands)
        {
            bool made = false;
            for (int drop = 1; drop <= FootDropTries && !made; drop++)
            {
                yield return GiveAndHold(shooter, left);
                if (!stepOk)
                {
                    ReleaseHead();
                    yield break;
                }
                // Tracking space; the slab or the beach under it, not the item the last try left.
                var over =
                    rig.Origin.InverseTransformPoint(c.data.groundPos)
                    + Vector3.up * RealScale.Real(0.7f);
                var aside = level * Vector3.right * (left ? 0.15f : -0.15f);
                yield return MoveTrack(left, over + aside, 0.4f);
                yield return Wait(0.6f);
                int under0 = LocomotionInput.LooseUnderfoot;
                int let = 0;
                string why = null;
                void Look()
                {
                    if (LocomotionInput.SlideOrGround)
                        let++;
                    if (RigDriver.ViewHoldWhy is { } now && now != ViewHoldGate.LeanReason)
                        why ??= now;
                }
                var w = StanceSampler.Open();
                StartCoroutine(MoveTrack(left, over - aside, 0.3f));
                yield return Sampled(DropHeld(), Look);
                yield return Sampled(Wait(1.5f), Look);
                StanceSampler.Close(w);
                int under = LocomotionInput.LooseUnderfoot - under0;
                made = under > 0 || let > 0;
                string seen = F(
                    $"{HandName(left)}, drop {drop}: the item moved under the feet on {under} updates, the ground read as moving or steep on {let} frames, the view hold let go: {why ?? "never"}; the view's largest judged step {w.ViewStepMost:0.0000} m over {w.FloorFrames} frames"
                );
                if (made)
                    StanceJudges.Judge(
                        "vr.321",
                        let == 0 && w.ViewStepMost <= StanceJudges.I1FrameStep,
                        seen,
                        F($"0 frames, {StanceJudges.I1FrameStep:0.0000} m a frame"),
                        fails,
                        notes,
                        w
                    );
                else
                    notes.Add(seen + ", made again");
                yield return TcHandsTo(rest, 0.4f);
                Despawn();
                yield return StanceSettle();
            }
            if (!made)
                fails.Add(
                    F(
                        $"vr.321 no case: the item never moved under the feet in {FootDropTries} drops with the {HandName(left)}"
                    )
                );
        }
        ReleaseHead();
        Conclude(fails, notes);
    }
}
