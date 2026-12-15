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

    /// <summary>vr.321: how fast the fallen item is driven across the feet (m/s).</summary>
    const float FootRollSpeed = 1.5f;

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
                    rig.Origin.InverseTransformPoint(FeetMid(c))
                    + Vector3.up * RealScale.Real(1f)
                    + level * new Vector3(left ? -0.1f : 0.1f, 0f, 0.3f);
                void Aim() => AimHand(rig, left, FeetMid(c));
                yield return Sampled(MoveTrack(left, over, 0.4f), Aim);
                yield return Sampled(Wait(0.6f), Aim);
                int under0 = LocomotionInput.LooseUnderfoot;
                int let = 0;
                string why = null;
                float nearest = float.MaxValue;
                string passed = "never rolled";
                void Look()
                {
                    if (LocomotionInput.SlideOrGround)
                        let++;
                    if (RigDriver.ViewHoldWhy is { } now && now != ViewHoldGate.LeanReason)
                        why ??= now;
                }
                var w = StanceSampler.Open();
                yield return Sampled(DropHeld(), Look);
                var way = level * Vector3.right * (left ? 1f : -1f);
                yield return Sampled(OffTheBody(c, shooter, way), Look);
                for (int roll = 0; roll < FootRolls; roll++)
                {
                    var rolled = RollUnderFeet(c, shooter, way);
                    void Follow()
                    {
                        Look();
                        if (rolled == null)
                            return;
                        // Driven, not thrown: its friction stopped a 2 m/s roll 0.14-0.17 m short of the spot.
                        var v = Flat(rig.Origin.rotation * way) * FootRollSpeed;
                        rolled.linearVelocity = new Vector3(v.x, rolled.linearVelocity.y, v.z);
                        var at = rolled.worldCenterOfMass - FeetMid(c);
                        if (LevelOf(at) < nearest)
                        {
                            nearest = LevelOf(at);
                            passed = F(
                                $"{at.y:0.00} m up at {LevelOf(rolled.linearVelocity):0.0} m/s, {HeightOf(rolled.GetComponentsInChildren<Collider>()):0.00} m high"
                            );
                        }
                    }
                    // 1.05 m from 0.5 m on one side: the ground contacts the check reads lie up to 0.34 m off the feet's middle.
                    yield return Sampled(Wait(0.7f), Follow);
                    if (LocomotionInput.LooseUnderfoot > under0 || let > 0)
                        break;
                }
                yield return Sampled(Wait(0.8f), Look);
                StanceSampler.Close(w);
                int under = LocomotionInput.LooseUnderfoot - under0;
                made = under > 0 || let > 0;
                string seen = F(
                    $"{HandName(left)}, drop {drop}: the item was seen moving under the feet {under} times (its mass centre {nearest:0.00} m off the spot at the nearest, {passed}), the ground read as moving or steep on {let} frames, the view hold let go: {why ?? "never"}; the view's largest judged step {w.ViewStepMost:0.0000} m over {w.FloorFrames} frames"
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

    /// <summary>Puts the nearest dropped <paramref name="kind"/> 0.7 m to the feet's side and, once its drop's own pass is
    /// over, keeps it off the body for good: rolled with the pass still running, it kicked the foot as that ended.</summary>
    static IEnumerator OffTheBody(Character c, Item kind, Vector3 way)
    {
        var near = NearestGround(item => item.itemID == kind.itemID);
        if (near == null || near.rig == null)
            yield break;
        float from = Time.time;
        var along = Flat(VRRig.Instance.Origin.rotation * way);
        // By its mass centre, as RollUnderFeet: placed by its origin (the grip's end) the 0.5 m item could lie across
        // a foot, its pass ran on into the rolls and ended in one, and the rolled item hit the foot (22-41 m/s^2).
        near.rig.transform.position +=
            FeetMid(c) - along * 0.7f + Vector3.up * 0.3f - near.rig.worldCenterOfMass;
        Physics.SyncTransforms();
        near.rig.linearVelocity = near.rig.angularVelocity = Vector3.zero;
        yield return Wait(0.1f);
        yield return WaitFor(() => near == null || !AvatarPoseDriver.DropPassing(near), 2f);
        if (near == null)
            yield break;
        int pairs = 0;
        foreach (var mine in near.GetComponentsInChildren<Collider>())
        foreach (var part in c.GetComponentsInChildren<Collider>())
        {
            Physics.IgnoreCollision(mine, part, true);
            pairs++;
        }
        Plugin.Log.LogInfo(
            F(
                $"[selftest] vr.321 off the body: {near.GetInstanceID()} at {near.rig.worldCenterOfMass - FeetMid(c)} from the feet, its pass on {AvatarPoseDriver.DropPassing(near)} after {Time.time - from:0.00} s, {pairs} pairs ignored"
            )
        );
    }

    /// <summary>Sends the nearest dropped <paramref name="kind"/> across the ground point under the feet, from 0.5 m to
    /// their side along <paramref name="way"/> (tracking space, level) at <see cref="FootRollSpeed"/>, by its mass centre (its
    /// origin is the grip's end) and on its flattest side.</summary>
    static Rigidbody RollUnderFeet(Character c, Item kind, Vector3 way)
    {
        var near = NearestGround(item => item.itemID == kind.itemID);
        if (near == null || near.rig == null)
            return null;
        var body = near.rig.transform;
        var colliders = near.GetComponentsInChildren<Collider>();
        var flat = Quaternion.identity;
        float least = float.MaxValue;
        foreach (
            var side in new[]
            {
                Quaternion.identity,
                Quaternion.Euler(90f, 0f, 0f),
                Quaternion.Euler(0f, 0f, 90f),
            }
        )
        {
            body.rotation = side;
            Physics.SyncTransforms();
            float height = HeightOf(colliders);
            if (height >= least)
                continue;
            least = height;
            flat = side;
        }
        body.rotation = flat;
        Physics.SyncTransforms();
        var along = Flat(VRRig.Instance.Origin.rotation * way);
        body.position +=
            FeetMid(c)
            - along * 0.5f
            + Vector3.up * (0.5f * least + 0.01f)
            - near.rig.worldCenterOfMass;
        Physics.SyncTransforms();
        near.rig.linearVelocity = along * FootRollSpeed;
        near.rig.angularVelocity = Vector3.zero;
        int kept = 0;
        int all = 0;
        foreach (var mine in colliders)
        foreach (var part in c.GetComponentsInChildren<Collider>())
        {
            all++;
            if (Physics.GetIgnoreCollision(mine, part))
                kept++;
        }
        Plugin.Log.LogInfo(
            F(
                $"[selftest] vr.321 roll: {near.GetInstanceID()}, its pass on {AvatarPoseDriver.DropPassing(near)}, {kept} of {all} body pairs ignored"
            )
        );
        return near.rig;
    }

    /// <summary>The ground point midway between the feet. CharacterData.groundPos is the highest of the step's ground
    /// contacts (CharacterMovement.cs:724-752): on the level stand it jumped between contacts 0.34 m to one side of the
    /// body's centre and 0.28 m to the other from one physics step to the next, and a placement measured from it with it.</summary>
    static Vector3 FeetMid(Character c)
    {
        var l = CameraPatches.GetBodypart?.Invoke(c, BodypartType.Foot_L);
        var r = CameraPatches.GetBodypart?.Invoke(c, BodypartType.Foot_R);
        if (l == null || r == null)
            return c.data.groundPos;
        var mid = (l.transform.position + r.transform.position) * 0.5f;
        return new Vector3(mid.x, c.data.groundPos.y, mid.z);
    }

    /// <summary>How high solid <paramref name="colliders"/> stand together (m).</summary>
    static float HeightOf(Collider[] colliders)
    {
        float low = float.MaxValue;
        float high = float.MinValue;
        foreach (var part in colliders)
        {
            if (part.isTrigger || !part.enabled)
                continue;
            low = Mathf.Min(low, part.bounds.min.y);
            high = Mathf.Max(high, part.bounds.max.y);
        }
        return high - low;
    }
}
