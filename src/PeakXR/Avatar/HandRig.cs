using System.Collections.Generic;
using PeakXR.Core;
using UnityEngine;

namespace PeakXR.Avatar;

/// <summary>
/// One hand of a character rig: where the hand bone sits relative to a tracked controller, and the finger
/// chains with their bend axes. Calibrated once from the skinned mesh's bind pose (falling back to the current
/// bone transforms), so it works without hard-coded bone axes:
/// - hand forward = wrist to middle-finger knuckle, hand up = pinky to index knuckle; these map to the grip
///   pose's fingers (-Y) and thumb side (+Z) (<see cref="GripFrame"/>: OpenXR's grip runs +Z along the handle, so
///   mapping the fingers onto +Z stood every hand up along the handle with its wrist below the fist);
/// - every finger joint turns from its own bind rotation about its own bend axis (<see cref="FingerJoints"/>: the
///   knuckle line for the fingers, opposition then flexion for the thumb), so curl 0 is the bind pose. Writing the
///   outer joints from identity and bending every joint about one axis per finger, taken in the first joint's frame,
///   splayed the scout's index and pinky 45 degrees apart at rest and bent them sideways through each other.
/// Scout rig facts (from the prefab): bones point along +Y, fingers are Thumb/Index/Middle/Pinky with 3 joints,
/// no ring finger, no Bodypart on fingers (plain skinned bones, free to rotate); the index, middle and pinky fan out
/// of one point in the palm, and every clip that moves them (the idle fist among them) turns them about the knuckle
/// line.
/// </summary>
internal sealed class HandRig
{
    private const int Joints = HandPose.JointsPerFinger;

    public readonly bool IsLeft;
    public readonly bool HasFingers;

    /// <summary>The index fingertip pointing straight (its rest pose), in the hand bone's frame at world size, for the
    /// poke that follows the drawn fingertip (<see cref="DrawnHands.PokeTip"/>). Null without an index tip bone.</summary>
    public readonly Vector3? IndexTip;

    private readonly Transform[] joints = new Transform[FingerCurls.Count * Joints];
    private readonly Quaternion[] initialLocal = new Quaternion[FingerCurls.Count * Joints];
    private readonly Quaternion[] restLocal = new Quaternion[FingerCurls.Count * Joints];
    private readonly Vector3[] bendAxis = new Vector3[FingerCurls.Count * Joints];
    private readonly Quaternion handFromController;
    private bool curled;

    /// <summary>Unit direction from the hand bone toward the elbow, in the bone's frame: the straight forearm the
    /// hold guards measure (Core HoldGuard).</summary>
    public readonly Vector3 ForearmInBone;

    private static HandRig builtRight;
    private static HandRig builtLeft;

    /// <summary>The last rig built for that hand. Every character shares the scout bind pose, so item data with no
    /// rig of its own (ItemHoldInfo's grip fit) reads the hand from it; null before any avatar is built.</summary>
    internal static HandRig Built(bool left) => left ? builtLeft : builtRight;

    /// <summary>The curls last drawn (<see cref="Curl"/>), for the self-test.</summary>
    public FingerCurls Drawn { get; private set; }

    public HandRig(Transform hand, bool isLeft, string[][] fingerNames, SkinnedMeshRenderer skin)
    {
        IsLeft = isLeft;
        for (int f = 0; f < FingerCurls.Count; f++)
        {
            for (int j = 0; j < Joints; j++)
            {
                var t = FindDeep(hand, fingerNames[f][j]);
                joints[f * Joints + j] = t;
                if (t != null)
                    initialLocal[f * Joints + j] = t.localRotation;
            }
        }

        var space = new BoneSpace(hand, skin, joints);
        var forward = Vector3.up;
        var up = Vector3.forward;
        var middle = Joint(2, 1);
        if (middle == null)
            middle = Joint(1, 1);
        if (middle != null)
            forward = space.PointInHand(middle).normalized;
        var index = Joint(1, 1);
        var pinky = Joint(4, 1);
        if (pinky == null)
            pinky = Joint(3, 1);
        if (index != null && pinky != null)
            up = space.PointInHand(index) - space.PointInHand(pinky);
        var knuckles = up;
        up = Vector3.ProjectOnPlane(up, forward);
        if (up.sqrMagnitude < 1e-8f)
            up = Vector3.ProjectOnPlane(Vector3.forward, forward);

        var outer = Joint(1, 2);
        if (outer != null)
        {
            // Index_3_R_end, the tip bone the prefab hangs off the last joint.
            var end = outer.childCount > 0 ? outer.GetChild(0).localPosition : Vector3.zero;
            IndexTip =
                hand.lossyScale.x * (space.PointInHand(outer) + space.RotationInHand(outer) * end);
        }

        var look = Quaternion.LookRotation(forward, up);
        handFromController = Quaternion.Inverse(look);
        ForearmInBone = -forward.normalized;

        // Where the fingers point past the knuckles at rest (the middle finger's outer bone).
        var fingers = forward;
        int along = Joint(2, 2) != null ? 2 : 1;
        if (Joint(along, 1) != null && Joint(along, 2) != null)
            fingers = space.PointInHand(Joint(along, 2)) - space.PointInHand(Joint(along, 1));
        var frame = FingerJoints.HandFrame(fingers.N(), knuckles.N());

        for (int f = 0; f < FingerCurls.Count; f++)
        {
            if (Joint(f, 0) == null)
                continue;
            HasFingers = true;
            for (int j = 0; j < Joints; j++)
            {
                var t = Joint(f, j);
                if (t == null)
                    continue;
                restLocal[f * Joints + j] = space.LocalRotation(t);
                bendAxis[f * Joints + j] = FingerJoints
                    .LocalAxis(frame, space.RotationInHand(t).N(), f, j, IsLeft)
                    .U();
            }
        }
        if (IsLeft)
            builtLeft = this;
        else
            builtRight = this;
    }

    /// <summary>The real finger bone (finger 0 thumb, 1 index, 2 middle, 3 ring, 4 pinky; joint 0 knuckle to 2 tip), or null; the self-test reads the
    /// drawn fingers through <see cref="DrawnHands.DrawnBone"/>.</summary>
    internal Transform Joint(int finger, int joint) => joints[finger * Joints + joint];

    /// <summary>Hand bone pose relative to the controller grip pose (position, rotation), with user tweaks. The
    /// offsets and tweaks are in the hand's frame (back = toward the forearm, up = toward the thumb), turned into the
    /// grip's by <see cref="GripFrame.FromHand"/>.</summary>
    public void ControllerToBone(out Vector3 pos, out Quaternion rot)
    {
        var cfg = AvatarConfig.Instance;
        float side = IsLeft ? -1f : 1f;
        pos = GripFromHand * new Vector3(side * cfg.WristSide, cfg.WristUp, -cfg.WristBack);
        var tweak = Quaternion.Euler(cfg.HandPitch, side * cfg.HandYaw, side * cfg.HandRoll);
        rot = GripFromHand * tweak * handFromController;
    }

    private static readonly Quaternion GripFromHand = GripFrame.FromHand.U();

    public void BoneFromController(
        Vector3 ctrlPos,
        Quaternion ctrlRot,
        out Vector3 pos,
        out Quaternion rot
    )
    {
        ControllerToBone(out var lp, out var lr);
        pos = ctrlPos + ctrlRot * lp;
        rot = ctrlRot * lr;
    }

    /// <summary>Writes absolute joint rotations: each joint turns from its bind rotation about its bend axis, so the
    /// game's animated finger pose underneath never adds in.</summary>
    public void Curl(in FingerCurls curls)
    {
        if (!HasFingers)
            return;
        for (int f = 0; f < FingerCurls.Count; f++)
        {
            float c = curls[f];
            for (int j = 0; j < Joints; j++)
            {
                int i = f * Joints + j;
                if (joints[i] != null)
                    joints[i].localRotation =
                        restLocal[i]
                        * Quaternion.AngleAxis(HandPose.JointAngle(f, j, c), bendAxis[i]);
            }
        }
        Drawn = curls;
        curled = true;
    }

    /// <summary>A finger joint's turn from rest as it stands now, split about its bend axis
    /// (<see cref="FingerJoints.Measure"/>); false without that bone.</summary>
    public bool Measure(int finger, int joint, out float flex, out float off)
    {
        int i = finger * Joints + joint;
        flex = off = 0f;
        if (joints[i] == null)
            return false;
        FingerJoints.Measure(
            (Quaternion.Inverse(restLocal[i]) * joints[i].localRotation).N(),
            bendAxis[i].N(),
            out flex,
            out off
        );
        return true;
    }

    /// <summary>Puts the fingers back the way the prefab had them when the pose goes stale.</summary>
    public void Restore()
    {
        if (!curled)
            return;
        for (int i = 0; i < joints.Length; i++)
        {
            if (joints[i] != null)
                joints[i].localRotation = initialLocal[i];
        }
        curled = false;
    }

    private static Transform FindDeep(Transform root, string name)
    {
        if (string.Equals(root.name, name, System.StringComparison.Ordinal))
            return root;
        for (int i = 0; i < root.childCount; i++)
        {
            var found = FindDeep(root.GetChild(i), name);
            if (found != null)
                return found;
        }
        return null;
    }

    /// <summary>
    /// Bone matrices from the mesh bind pose when every needed bone is skinned (a pose independent of whatever
    /// animation is playing), otherwise from the live transforms.
    /// </summary>
    private readonly struct BoneSpace
    {
        private readonly Dictionary<Transform, Matrix4x4> bind;
        private readonly Matrix4x4 handInv;

        public BoneSpace(Transform hand, SkinnedMeshRenderer skin, Transform[] needed)
        {
            bind = null;
            if (skin != null && skin.sharedMesh != null)
            {
                var bones = skin.bones;
                var poses = skin.sharedMesh.bindposes;
                var map = new Dictionary<Transform, Matrix4x4>();
                for (int i = 0; i < bones.Length && i < poses.Length; i++)
                {
                    if (bones[i] != null)
                        map[bones[i]] = poses[i].inverse;
                }
                bool complete = map.ContainsKey(hand);
                foreach (var t in needed)
                {
                    for (var p = t; complete && p != null && p != hand; p = p.parent)
                        complete = map.ContainsKey(p);
                }
                if (complete)
                    bind = map;
            }
            handInv = Matrix(bind, hand).inverse;
        }

        private static Matrix4x4 Matrix(Dictionary<Transform, Matrix4x4> bind, Transform t) =>
            bind != null && bind.TryGetValue(t, out var m) ? m : t.localToWorldMatrix;

        public Vector3 PointInHand(Transform t) =>
            handInv.MultiplyPoint3x4(Matrix(bind, t).GetColumn(3));

        public Quaternion RotationInHand(Transform t) => (handInv * Matrix(bind, t)).rotation;

        public Quaternion LocalRotation(Transform t) =>
            t.parent == null
                ? t.localRotation
                : (Matrix(bind, t.parent).inverse * Matrix(bind, t)).rotation;
    }
}
