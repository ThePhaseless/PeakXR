using System.Collections.Generic;
using PeakXR.Core;
using UnityEngine;

namespace PeakXR.Avatar;

/// <summary>
/// Wrist roll of tracked hands (<see cref="ArmTwist"/>). The arm IK gives the hand bone the controller's full rotation
/// and leaves the forearm at the animation's roll, and the scout has no twist bone, so a rolled wrist twisted the
/// skin at one joint and, near a half turn, the ragdoll's wrist drive (<c>Bodypart.FollowRotation_Joint</c>,
/// Bodypart.cs:175-181, joint limits RigCreator.cs:171-185) and its axis-alignment torque (Bodypart.cs:183-191, whose
/// cross product has no direction at 180 degrees) wound the arm one way and back around the hand. Here the roll is
/// shared with the forearm in the animated pose, before <c>SaveAnimationData</c> (CharacterRagdoll.cs:170-174)
/// hands it to the ragdoll. The hand keeps the controller's rotation; the forearm takes the roll until the elbow's skin
/// is full (<see cref="ArmTwist.MaxElbow"/>), moved at a capped rate, and the wrist the rest.
/// </summary>
public partial class AvatarPoseDriver
{
    private Transform upperL;
    private Transform upperR;
    private Transform forearmL;
    private Transform forearmR;
    private Transform wristL;
    private Transform wristR;

    /// <summary>The hand's bind-pose rotation in its forearm's frame: the untwisted wrist.</summary>
    private Quaternion wristRestL = Quaternion.identity;
    private Quaternion wristRestR = Quaternion.identity;

    /// <summary>The forearm's bind-pose rotation in its upper arm's frame: the unrolled elbow.</summary>
    private Quaternion elbowRestL = Quaternion.identity;
    private Quaternion elbowRestR = Quaternion.identity;

    /// <summary>Per hand: last tick's unwrapped wrist twist, so the roll keeps its side past a half turn, and the
    /// forearm's applied roll, which <see cref="ArmTwist.Spread"/> rate-limits.</summary>
    private ArmTwist.TwistState twistL;
    private ArmTwist.TwistState twistR;

    /// <summary>Per arm bone: the roll off the arm's plane it shows, behind its clip's (<see cref="ArmTwist.FollowRoll"/>).</summary>
    private ArmTwist.RollState upperRollL;
    private ArmTwist.RollState upperRollR;
    private ArmTwist.RollState foreRollL;
    private ArmTwist.RollState foreRollR;

    private void InitTwist(
        Dictionary<BodypartType, Bodypart> parts,
        Transform handL,
        Transform handR,
        SkinnedMeshRenderer skin
    )
    {
        wristL = handL;
        wristR = handR;
        forearmL = parts.TryGetValue(BodypartType.Elbow_L, out var el) ? el.transform : null;
        forearmR = parts.TryGetValue(BodypartType.Elbow_R, out var er) ? er.transform : null;
        wristRestL = RestWrist(forearmL, handL, skin);
        wristRestR = RestWrist(forearmR, handR, skin);
        upperL = parts.TryGetValue(BodypartType.Arm_L, out var al) ? al.transform : null;
        upperR = parts.TryGetValue(BodypartType.Arm_R, out var ar) ? ar.transform : null;
        if (upperL != null && forearmL != null)
            elbowRestL = RestWrist(upperL, forearmL, skin);
        if (upperR != null && forearmR != null)
            elbowRestR = RestWrist(upperR, forearmR, skin);
    }

    /// <summary>The hand's rotation in the forearm's frame from the skin's bind pose, else as the prefab has it now.</summary>
    private static Quaternion RestWrist(Transform forearm, Transform hand, SkinnedMeshRenderer skin)
    {
        if (forearm == null)
            return Quaternion.identity;
        if (skin != null && skin.sharedMesh != null)
        {
            var bones = skin.bones;
            var poses = skin.sharedMesh.bindposes;
            int f = System.Array.IndexOf(bones, forearm);
            int h = System.Array.IndexOf(bones, hand);
            if (f >= 0 && h >= 0 && f < poses.Length && h < poses.Length)
                return (poses[f] * poses[h].inverse).rotation;
        }
        return Quaternion.Inverse(forearm.rotation) * hand.rotation;
    }

    /// <summary>Keeps a tracked arm's bones from rolling over when the animation under the IK changes
    /// (<see cref="ArmTwist.FollowRoll"/>): turns the upper arm and the forearm about their own axes, so the shoulder,
    /// elbow and hand stay where the IK put them. A straight arm has no plane to read a roll off and starts over. Runs
    /// in the fixed step after the last solve, before <see cref="SpreadTwist"/> takes the forearm's roll from here.</summary>
    private void SteadyRoll(bool left, bool on)
    {
        ref var upperRoll = ref left ? ref upperRollL : ref upperRollR;
        ref var foreRoll = ref left ? ref foreRollL : ref foreRollR;
        var upper = left ? upperL : upperR;
        var forearm = left ? forearmL : forearmR;
        var hand = left ? wristL : wristR;
        bool read = on && upper != null && forearm != null && hand != null;
        var along = read ? (forearm.position - upper.position).normalized : Vector3.zero;
        var beyond = read ? (hand.position - forearm.position).normalized : Vector3.zero;
        var plane = Vector3.Cross(along, beyond);
        // Within 5 degrees of straight.
        if (plane.sqrMagnitude < 0.0076f)
        {
            upperRoll = foreRoll = default;
            return;
        }
        // The scout's arm bones run along their +Y, so their own right lies across them.
        float Turn(ref ArmTwist.RollState state, Transform bone, Vector3 axis) =>
            ArmTwist.FollowRoll(
                ref state,
                Vector3.SignedAngle(plane, bone.right, axis) * Mathf.Deg2Rad,
                tickDt
            ) * Mathf.Rad2Deg;
        float upperTurn = Turn(ref upperRoll, upper, along);
        float foreTurn = Turn(ref foreRoll, forearm, beyond);
        var elbow = forearm.position;
        var wrist = hand.position;
        var foreRotation = Quaternion.AngleAxis(foreTurn, beyond) * forearm.rotation;
        var handRotation = hand.rotation;
        upper.rotation = Quaternion.AngleAxis(upperTurn, along) * upper.rotation;
        forearm.SetPositionAndRotation(elbow, foreRotation);
        hand.SetPositionAndRotation(wrist, handRotation);
    }

    /// <summary>Shares one tracked hand's roll with its forearm in the animated pose: the forearm turns about its own
    /// axis (elbow and hand stay put), until the elbow is <see cref="ArmTwist.MaxElbow"/> off its bind pose, rate-limited to
    /// <see cref="ArmTwist.MaxRollRate"/>; the hand keeps its full rotation. Runs in the fixed step (from
    /// <c>OnConfigureIK</c>). <paramref name="on"/> false forgets the twist history.</summary>
    private void SpreadTwist(bool left, bool on)
    {
        ref ArmTwist.TwistState twist = ref left ? ref twistL : ref twistR;
        var forearm = left ? forearmL : forearmR;
        var hand = left ? wristL : wristR;
        if (!on || forearm == null || hand == null)
        {
            twist = default;
            return;
        }
        var turn = forearm.rotation;
        var inv = Quaternion.Inverse(turn);
        var axis = inv * (hand.position - forearm.position);
        if (axis.sqrMagnitude < 1e-8f)
            return;
        var rest = left ? wristRestL : wristRestR;
        var relative = inv * hand.rotation * Quaternion.Inverse(rest);
        // The elbow as the IK left it this tick, before the forearm's roll: the scout's animation keeps it 31 degrees
        // off its bind pose, so the forearm has more room one way than the other.
        JointAngles(left, true, left ? upperL : upperR, forearm, out float elbow, out _);
        var wrist = ArmTwist
            .Spread(
                relative.N(),
                axis.normalized.N(),
                elbow * Mathf.Deg2Rad,
                ref twist,
                tickDt,
                out var roll
            )
            .U();
        turn *= roll.U();
        forearm.rotation = turn;
        hand.rotation = turn * wrist * rest;
    }

    /// <summary>The <paramref name="left"/> hand's roll state: its whole twist off the forearm's animated roll and
    /// the share the forearm took. Read by the self-test (vr.503).</summary>
    internal ArmTwist.TwistState TwistOf(bool left) => left ? twistL : twistR;

    /// <summary>The ragdoll wrist's twist off its rest pose about the forearm (physics bodies), degrees in
    /// [-180, 180]; false before the rig is set up. Read by the self-test (vr.08).</summary>
    internal bool WristTwist(bool left, out float degrees)
    {
        degrees = 0f;
        var forearm = left ? forearmL : forearmR;
        var hand = left ? wristL : wristR;
        if (!rigReady || forearm == null || hand == null)
            return false;
        var f = forearm.GetComponent<Rigidbody>();
        var h = hand.GetComponent<Rigidbody>();
        if (f == null || h == null)
            return false;
        var inv = Quaternion.Inverse(f.rotation);
        var axis = (inv * (h.position - f.position)).normalized;
        var relative = inv * h.rotation * Quaternion.Inverse(left ? wristRestL : wristRestR);
        degrees = ArmTwist.TwistAngle(relative.N(), axis.N()) * Mathf.Rad2Deg;
        return true;
    }

    /// <summary>The <paramref name="left"/> hand's straight-wrist line (Core <see cref="ArmSwivel.WristLine"/>) in the
    /// world for a controller turned by <paramref name="grip"/>: what the wrist's bend is read off
    /// (<see cref="JointAngles"/>), so what the elbow choice and vr.500 weigh it against. The grip's fingers before the
    /// rig is set up.</summary>
    internal Vector3 WristLine(bool left, Quaternion grip)
    {
        var forearm = left ? forearmL : forearmR;
        var hand = left ? wristL : wristR;
        var rig = left ? leftRig : rightRig;
        var axis =
            forearm != null && hand != null
                ? Quaternion.Inverse(forearm.rotation) * (hand.position - forearm.position)
                : Vector3.zero;
        if (!rigReady || rig == null || axis.sqrMagnitude < 1e-8f)
            return grip * GripFrame.Fingers.U();
        rig.ControllerToBone(out _, out var boneInGrip);
        return grip
            * ArmSwivel
                .WristLine(boneInGrip.N(), (left ? wristRestL : wristRestR).N(), axis.N())
                .U();
    }

    /// <summary>
    /// One arm joint as drawn: <paramref name="child"/>'s turn off its bind pose in <paramref name="parent"/>'s frame
    /// (the elbow: upper arm and forearm; else the wrist: forearm and hand), split about the parent's long axis into
    /// roll (<paramref name="twist"/>, degrees in [-180, 180]) and bend (<paramref name="swing"/>, degrees). Takes the
    /// transforms so the self-test's arm pose sweep can read the drawn proxies (<see cref="DrawnHands.DrawnBone"/>);
    /// false before the rig is set up.
    /// </summary>
    internal bool JointAngles(
        bool left,
        bool elbow,
        Transform parent,
        Transform child,
        out float twist,
        out float swing
    )
    {
        twist = swing = 0f;
        if (!rigReady || parent == null || child == null)
            return false;
        var inv = Quaternion.Inverse(parent.rotation);
        var axis = inv * (child.position - parent.position);
        if (axis.sqrMagnitude < 1e-8f)
            return false;
        var rest =
            elbow ? (left ? elbowRestL : elbowRestR)
            : left ? wristRestL
            : wristRestR;
        var relative = (inv * child.rotation * Quaternion.Inverse(rest)).N();
        var a = axis.normalized.N();
        ArmTwist.Decompose(relative, a, out _, out var roll);
        twist = ArmTwist.TwistAngle(roll, a) * Mathf.Rad2Deg;
        swing = ArmPoseJudge.SwingDegrees(relative, a);
        return true;
    }
}
