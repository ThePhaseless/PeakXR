using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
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
    const int FootDropTries = 3;

    /// <summary>vr.321: times one fallen item is rolled across the feet before the drop is made again.</summary>
    const int FootRolls = 5;

    /// <summary>
    /// <c>vr.321-drop-on-foot</c>, on a level stand (as vr.311), with each hand: the RopeShooter let go over the feet, as
    /// vr.45c's aim did, and the fallen one rolled across them (<see cref="RollUnderFeet"/>; left to itself it came under
    /// them in 1 drop of 5), then 1.5 s. The ground under the feet never reads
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
                var over =
                    rig.Origin.InverseTransformPoint(c.data.groundPos)
                    + Vector3.up * RealScale.Real(1f)
                    + level * new Vector3(left ? -0.1f : 0.1f, 0f, 0.3f);
                void Aim() => AimHand(rig, left, c.data.groundPos);
                yield return Sampled(MoveTrack(left, over, 0.4f), Aim);
                yield return Sampled(Wait(0.6f), Aim);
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
                yield return Sampled(DropHeld(), Look);
                for (int roll = 0; roll < FootRolls; roll++)
                {
                    RollUnderFeet(c, shooter, level * Vector3.right * (left ? 1f : -1f));
                    yield return Sampled(Wait(0.3f), Look);
                    if (LocomotionInput.LooseUnderfoot > under0 || let > 0)
                        break;
                }
                yield return Sampled(Wait(1.2f), Look);
                StanceSampler.Close(w);
                int under = LocomotionInput.LooseUnderfoot - under0;
                made = under > 0 || let > 0;
                string seen = F(
                    $"{HandName(left)}, drop {drop}: the item was seen moving under the feet {under} times, the ground read as moving or steep on {let} frames, the view hold let go: {why ?? "never"}; the view's largest judged step {w.ViewStepMost:0.0000} m over {w.FloorFrames} frames"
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
                // The drop is a new item (CharacterItems.cs:400-415), so the sweep takes it, not Despawn.
                Despawn();
                SweepNewItems();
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

    /// <summary>Sends the nearest dropped <paramref name="kind"/> across the ground point under the feet, from 0.3 m to
    /// their side along <paramref name="way"/> (tracking space, level) at 2 m/s. It passes its dropper's body from here as
    /// from the drop (<see cref="AvatarPoseDriver.BeginDropPass"/>), so it pushes no foot.</summary>
    static void RollUnderFeet(Character c, Item kind, Vector3 way)
    {
        var near = NearestGround(item => item.itemID == kind.itemID);
        if (near == null || near.rig == null)
            return;
        var along = Flat(VRRig.Instance.Origin.rotation * way);
        // By its mass centre: the grip end, its origin, rolled past beside the feet in half the launches.
        near.rig.position +=
            c.data.groundPos - along * 0.3f + Vector3.up * 0.1f - near.rig.worldCenterOfMass;
        near.rig.linearVelocity = along * 2f;
        near.rig.angularVelocity = Vector3.zero;
        AvatarPoseDriver.BeginDropPass(near, c);
    }
}
