using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The level shift that keeps the body where a turn puts it, so no turn makes a debt and no snap swings the body
/// round the whole lean on idle legs. Level vectors are (x, z); yaw is Unity's (positive turns
/// +Z toward +X), as in <see cref="YawMath"/>.
/// </summary>
public static class BodyPivot
{
    /// <summary>Largest piece (m) applied in one physics step: it keeps up with a 150 deg/s turn and a 720 deg/s
    /// catch-up, and is small enough to move with collisions on.</summary>
    public const float MaxPiece = 0.05f;

    /// <summary>
    /// For the rig's turn <paramref name="turnDeg"/> about the head: <c>(R(turn) - I)·(root - head + debt - Dk)</c>
    /// with <c>Dk = ClampMagnitude(debt, start)</c>. The body turns with the room only by its eye term and the debt
    /// up to <paramref name="start"/>, so after the turn <c>D0 = R(turn)·Dk + (debt - Dk)</c>; the excess stays in
    /// the world for the walk or the lean. Also the provisional pivot: called with the turn the next step has not
    /// counted yet, from the same root, head and debt, it is what that step will queue. A non-finite angle gives
    /// zero, as in <see cref="TurnAbout"/>.
    /// </summary>
    public static Vector2 RigShift(
        float turnDeg,
        Vector2 root,
        Vector2 head,
        Vector2 debt,
        float start
    )
    {
        if (!float.IsFinite(turnDeg))
            return Vector2.Zero;
        var v = root - head + debt - ClampMagnitude(debt, start);
        return YawMath.Rotate(v, turnDeg) - v;
    }

    /// <summary>The level speed (m/s) a smooth rig turn at <paramref name="degPerSecond"/> gives the root:
    /// <see cref="RigShift"/>'s arm times the rate in rad/s. A turn about the head cannot move the root slower, so a
    /// speed limit on it starts here (vr.300, #205).</summary>
    public static float RigSpeed(
        float degPerSecond,
        Vector2 root,
        Vector2 head,
        Vector2 debt,
        float start
    ) =>
        (root - head + debt - ClampMagnitude(debt, start)).Length()
        * MathF.Abs(degPerSecond)
        * (MathF.PI / 180f);

    /// <summary>
    /// For the hips' own change <paramref name="headingDeltaDeg"/> under a still head:
    /// <c>-(R(dh) - I)·R(h)·eyeLessNeck·forward</c>, the body turning about its own neck point so the debt stays.
    /// <paramref name="headingAfterDeg"/> is h, the hips after the rig's turn this step and before this change;
    /// <paramref name="eyeLessNeck"/> is the eye model's forward term less the neck's level offset, in metres. Either
    /// angle not finite gives zero, as in <see cref="TurnAbout"/>.
    /// </summary>
    public static Vector2 BodyShift(float headingDeltaDeg, float headingAfterDeg, float eyeLessNeck)
    {
        if (!float.IsFinite(headingDeltaDeg) || !float.IsFinite(headingAfterDeg))
            return Vector2.Zero;
        var neck = YawMath.Rotate(new Vector2(0f, eyeLessNeck), headingAfterDeg);
        return neck - YawMath.Rotate(neck, headingDeltaDeg);
    }

    /// <summary>
    /// The pivot's shift for one physics step: <see cref="RigShift"/> for the rig's turn plus <see cref="BodyShift"/>
    /// for the hips' own change, <paramref name="hipsBeforeDeg"/> + <paramref name="rigTurnDeg"/> to
    /// <paramref name="hipsAfterDeg"/>. The pieces follow the hips the feet stand on: the chest turning alone moves
    /// no piece, its neck's chord is <see cref="HeldTwist"/>, so a glance leaves the feet in place. Zero with no hips.
    /// </summary>
    public static Vector2 StepShift(
        float rigTurnDeg,
        float hipsBeforeDeg,
        float hipsAfterDeg,
        Vector2 root,
        Vector2 head,
        Vector2 debt,
        float start,
        float eyeLessNeck
    )
    {
        if (!float.IsFinite(hipsBeforeDeg) || !float.IsFinite(hipsAfterDeg))
            return Vector2.Zero;
        float turned = hipsBeforeDeg + rigTurnDeg;
        return RigShift(rigTurnDeg, root, head, debt, start)
            + BodyShift(BodySlotLayout.DeltaAngle(turned, hipsAfterDeg), turned, eyeLessNeck);
    }

    /// <summary>The held item's share of <see cref="StepShift"/>: its <see cref="RigShift"/> alone, and zero where
    /// <see cref="StepShift"/> is zero for want of hips, so a first step gives the item no share the body never had
    /// (#265).</summary>
    public static Vector2 ItemStepShift(
        float rigTurnDeg,
        float hipsBeforeDeg,
        float hipsAfterDeg,
        Vector2 root,
        Vector2 head,
        Vector2 debt,
        float start
    ) =>
        float.IsFinite(hipsBeforeDeg) && float.IsFinite(hipsAfterDeg)
            ? RigShift(rigTurnDeg, root, head, debt, start)
            : Vector2.Zero;

    /// <summary>
    /// The held twist W = n(hips) - n(torso), n(a) the neck <paramref name="eyeLessNeck"/> ahead of the root at a,
    /// <c>2E·sin(twist/2)</c> long: the turn of the eye model's frame (the chest's) over still hips. The stance takes
    /// it out of its debt, so the head is owed against the hips' neck and a chest-only twist walks no step; the pieces
    /// never queued it, and a hips step onto the chest queues it then (<see cref="StepShift"/>). The drawn neck point
    /// swings further than this (it stands 0.24 m ahead of the spine, not E ahead of the root), and the lean bends it
    /// back (<see cref="BodyLean.TwistBack"/>). Closed form in the two headings, so a rig turn turns it with them. Zero
    /// with either heading not finite (the model off), as a NaN would teleport the body.
    /// </summary>
    public static Vector2 HeldTwist(float hipsDeg, float torsoDeg, float eyeLessNeck)
    {
        if (!float.IsFinite(hipsDeg) || !float.IsFinite(torsoDeg))
            return Vector2.Zero;
        var forward = new Vector2(0f, eyeLessNeck);
        return YawMath.Rotate(forward, hipsDeg) - YawMath.Rotate(forward, torsoDeg);
    }

    /// <summary>The vertical part that keeps a level <paramref name="piece"/> on the ground's plane:
    /// <c>-(n.x·p.x + n.z·p.z)/n.y</c>. 0 for a normal with no upward part, which is no ground to follow.</summary>
    public static float SlopeY(Vector2 piece, Vector3 groundNormal) =>
        groundNormal.Y < 1e-3f
            ? 0f
            : -(groundNormal.X * piece.X + groundNormal.Z * piece.Y) / groundNormal.Y;

    /// <summary>
    /// The level displacement <c>(R(deg) - I)·(point - centre)</c> of <paramref name="point"/> turned rigidly about
    /// <paramref name="centre"/>, with <see cref="RigShift"/>'s sign. Turning every part about their mass centre keeps
    /// that centre, so a snap moves no root. A non-finite angle gives zero, because a NaN shift would teleport the
    /// body; the pure rotation <see cref="YawMath.Rotate"/> passes NaN through instead.
    /// </summary>
    public static Vector2 TurnAbout(Vector2 point, Vector2 centre, float degrees)
    {
        if (!float.IsFinite(degrees))
            return Vector2.Zero;
        var v = point - centre;
        return YawMath.Rotate(v, degrees) - v;
    }

    /// <summary>
    /// A body part's move for the rigid turn: its level part from <see cref="TurnAbout"/> and, while
    /// <paramref name="grounded"/>, the <see cref="SlopeY"/> height that keeps it on the ground's plane, as pieces
    /// do; in the air the turn stays level. A non-finite angle gives zero, as in <see cref="TurnAbout"/>.
    /// </summary>
    public static Vector3 PartTurn(
        Vector3 p,
        Vector2 centre,
        float degrees,
        Vector3 groundNormal,
        bool grounded
    )
    {
        var level = TurnAbout(new Vector2(p.X, p.Z), centre, degrees);
        return new Vector3(level.X, grounded ? SlopeY(level, groundNormal) : 0f, level.Y);
    }

    /// <summary>
    /// The game's two floor lean values (right, forward) for a body heading on ground with this normal: the upward
    /// share of the ground's direction along each body axis (CharacterAnimations.cs:253-254 over
    /// <c>HelperFunctions.GroundDirection</c>, HelperFunctions.cs:213-216). Zero along an axis the normal gives no
    /// direction for.
    /// </summary>
    public static Vector2 Lean(Vector3 groundNormal, float headingDeg)
    {
        var f = YawMath.Rotate(new Vector2(0f, 1f), headingDeg);
        // GroundDirection(n, side) = -(side x n): along forward for the left side, along right for forward.
        var alongForward = -Vector3.Cross(new Vector3(-f.Y, 0f, f.X), groundNormal);
        var alongRight = -Vector3.Cross(new Vector3(f.X, 0f, f.Y), groundNormal);
        return new Vector2(UpShare(alongRight), UpShare(alongForward));
    }

    /// <summary>
    /// The floor lean values <paramref name="lean"/> (right, forward) after the body turns from
    /// <paramref name="headingBefore"/> to <paramref name="headingAfter"/>: moved by the change of what the game aims
    /// them at (<see cref="Lean"/>). The game eases them over 0.2 s; the rigid turn writes the parts at once, and the
    /// pose then held the old facing's legs and head height for that time (#195). Only the slope's share turns: what
    /// else the values hold stays where it is, the game's water term on the forward value (up to -1, eased as well)
    /// and a gap the easing has not closed yet. A non-finite heading changes nothing.
    /// </summary>
    public static Vector2 LeanTurn(
        Vector2 lean,
        Vector3 groundNormal,
        float headingBefore,
        float headingAfter
    ) =>
        float.IsFinite(headingBefore) && float.IsFinite(headingAfter)
            ? lean + Lean(groundNormal, headingAfter) - Lean(groundNormal, headingBefore)
            : lean;

    /// <summary>
    /// What the animated pose moved a part's offset from the hip by through a turn of <paramref name="degrees"/>:
    /// <paramref name="offsetNow"/> less <paramref name="offsetBefore"/> turned. Zero for a pose that only turned
    /// (level ground), and for a non-finite angle, as in <see cref="TurnAbout"/>.
    /// </summary>
    public static Vector3 PoseChange(Vector3 offsetBefore, Vector3 offsetNow, float degrees)
    {
        if (!float.IsFinite(degrees))
            return Vector3.Zero;
        var level = YawMath.Rotate(new Vector2(offsetBefore.X, offsetBefore.Z), degrees);
        return offsetNow - new Vector3(level.X, offsetBefore.Y, level.Y);
    }

    /// <summary>
    /// How far the turn's write leaves a foot from where the new facing's pose has it against the hip: the foot
    /// keeps its own height on the ground's plane (<paramref name="footHeight"/>, the hip
    /// <paramref name="hipHeight"/>), the pose moved it <paramref name="footPoseChange"/>.
    /// </summary>
    public static Vector3 FootResidual(float footHeight, float hipHeight, Vector3 footPoseChange) =>
        new Vector3(0f, footHeight - hipHeight, 0f) - footPoseChange;

    /// <summary>
    /// A leg joint's move on top of the rigid turn at the hip's height: what the pose moved it
    /// (<see cref="PoseChange"/>) plus its <paramref name="share"/> of the foot's residual (0 at the hip joint, 1 at
    /// the foot, where the sum is the foot's own height over the hip's). The parts' positions are the leg's joints
    /// (Bodypart.cs:121-124), so heights on the ground's plane for each of them, with the old facing's rotations, pull
    /// the leg out of its joints: a 180 on a 30 degree slope moved each foot 0.24 m against its hip, and the solver
    /// threw the hip up 0.05 m in one step (#195).
    /// </summary>
    public static Vector3 LegJoint(Vector3 poseChange, Vector3 footResidual, float share) =>
        poseChange + footResidual * share;

    /// <summary>Whether a physics step on which the rig turned <paramref name="rigTurn"/> degrees poses the legs
    /// (<see cref="LegJoint"/>): a snap, from the smallest setting up (<see cref="BodyLean.SwingTrail"/>, 15 degrees).
    /// The pose's change between two steps also holds the walk cycle's and the lean's leg motion, which is written
    /// with it, so only a snap takes it. The body's own turn is no rig turn: 2 degrees a step standing and 12 catching
    /// up under the stick, at the 60 Hz physics step. A smooth rig turn steps under 3 degrees at the presets' speeds (45 to 150 deg/s) and 6 at the
    /// setting's limit (360 deg/s); it reaches 15 only when a whole frame of 0.1 s or longer at 150 deg/s (0.04 s at
    /// 360) lands on one step. Half a degree under the
    /// setting: a 15 degree snap reads 14.9999 back from the rig's rotation.</summary>
    public static bool PosesLegs(float rigTurn) => MathF.Abs(rigTurn) >= BodyLean.SwingTrail - 0.5f;

    /// <summary>The level offset every part takes after the legs' pose, so the parts' mass centre stays where the
    /// turn left it: minus the level <paramref name="moment"/> the pose gave the legs (each part's mass times its
    /// mass centre's move, summed) over the
    /// parts' <paramref name="mass"/>. The hold reads that centre before the pose (#205's creep), and the drawn
    /// root is it but for a welded item's share. Zero without mass.</summary>
    public static Vector2 Recentre(Vector2 moment, float mass) =>
        mass > 0f ? -moment / mass : Vector2.Zero;

    /// <summary>The knee's share of the foot's residual: the thigh's length over the leg's, 0.5 for a leg with no
    /// length.</summary>
    public static float KneeShare(Vector3 hipJoint, Vector3 knee, Vector3 foot)
    {
        float thigh = (knee - hipJoint).Length();
        float leg = thigh + (foot - knee).Length();
        return leg > 1e-6f ? thigh / leg : 0.5f;
    }

    static float UpShare(Vector3 v)
    {
        float length = v.Length();
        return length > 1e-6f ? v.Y / length : 0f;
    }

    static Vector2 ClampMagnitude(Vector2 v, float max)
    {
        float length = v.Length();
        return length > max && length > 0f ? v * (max / length) : v;
    }
}

/// <summary>
/// The pivot's queue P: shifts wait here and land at most <see cref="BodyPivot.MaxPiece"/> a physics step. It
/// advances at most once per <c>Time.fixedTime</c>, because <c>CharacterItems.Equip</c> runs the ragdoll's
/// <c>FixedUpdate</c> by hand in a tick that already ran. All three totals are cumulative world metres (x, z).
/// </summary>
public sealed class PivotQueue
{
    float _lastTime = float.NaN;
    Vector2 _piece;

    /// <summary>Queued, not yet applied.</summary>
    public Vector2 Pending { get; private set; }

    /// <summary>Every piece applied so far.</summary>
    public Vector2 Applied { get; private set; }

    /// <summary>Every shift a closed gate, a sweep or the ledge guard refused; the stance folds it into its rest.</summary>
    public Vector2 Refused { get; private set; }

    /// <summary>The held item's share of <see cref="Pending"/>: the rig turns' shifts only. The controllers turned
    /// with the rig about the head, so the item owes them that chord; the hips' own change moves the body under a still
    /// view, which leaves the controllers and so the item where they are (#265).</summary>
    public Vector2 PendingItem { get; private set; }

    /// <summary>
    /// Adds <paramref name="shift"/> and advances one physics step, with the held item taking the body's whole piece
    /// (<see cref="Step(float, Vector2, Vector2, bool, bool, out Vector2, out Vector2)"/> with the item's share the
    /// shift).
    /// </summary>
    /// <returns>False, with nothing done, for a second call in the same <paramref name="fixedTime"/>.</returns>
    public bool Step(
        float fixedTime,
        Vector2 shift,
        bool gateOpen,
        bool holdForWalk,
        out Vector2 piece
    ) => Step(fixedTime, shift, shift, gateOpen, holdForWalk, out piece, out _);

    /// <summary>
    /// Adds <paramref name="shift"/> and advances one physics step. A closed gate refuses the shift and the queue;
    /// <paramref name="holdForWalk"/> (a stance push, not its settle: a piece moves the body without its velocity, so
    /// the settle never reads it) keeps it all queued; otherwise up to <see cref="BodyPivot.MaxPiece"/> lands as
    /// <paramref name="piece"/>. <paramref name="itemShift"/>, the rig turn's part of the shift, queues in
    /// <see cref="PendingItem"/> beside it and lands as <paramref name="itemPiece"/>, also up to
    /// <see cref="BodyPivot.MaxPiece"/>: with no hips' own change in the queue it equals <paramref name="piece"/>.
    /// </summary>
    /// <returns>False, with nothing done, for a second call in the same <paramref name="fixedTime"/>.</returns>
    public bool Step(
        float fixedTime,
        Vector2 shift,
        Vector2 itemShift,
        bool gateOpen,
        bool holdForWalk,
        out Vector2 piece,
        out Vector2 itemPiece
    )
    {
        piece = Vector2.Zero;
        itemPiece = Vector2.Zero;
        if (fixedTime == _lastTime)
            return false;
        _lastTime = fixedTime;
        _piece = Vector2.Zero;
        Pending += shift;
        PendingItem += itemShift;
        if (!gateOpen)
        {
            Refuse();
            return true;
        }
        if (holdForWalk)
            return true;

        float length = Pending.Length();
        piece = length > BodyPivot.MaxPiece ? Pending * (BodyPivot.MaxPiece / length) : Pending;
        Pending -= piece;
        Applied += piece;
        _piece = piece;
        float itemLength = PendingItem.Length();
        itemPiece =
            itemLength > BodyPivot.MaxPiece
                ? PendingItem * (BodyPivot.MaxPiece / itemLength)
                : PendingItem;
        PendingItem -= itemPiece;
        return true;
    }

    /// <summary>Drops what is queued and refuses nothing: a placement puts the view on the body where it stands, so a
    /// shift still queued would only make a debt.</summary>
    public void Clear()
    {
        Pending = Vector2.Zero;
        PendingItem = Vector2.Zero;
    }

    /// <summary>A swept hit or the ledge guard turned this step's piece down: it and the queue go to
    /// <see cref="Refused"/>, so the body keeps its place.</summary>
    public void Refuse()
    {
        Applied -= _piece;
        Refused += _piece + Pending;
        Pending = Vector2.Zero;
        PendingItem = Vector2.Zero;
        _piece = Vector2.Zero;
    }
}
