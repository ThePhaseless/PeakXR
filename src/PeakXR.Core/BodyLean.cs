using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Upper-body lean toward the tracked head. The avatar's spine swings about a pivot low in the back so the eyes
/// move onto the line from the pivot to the head, as far as a natural bend allows. Leaning over a table then bends
/// the avatar and carries its shoulders (and the arms' reach) with the head, instead of leaving the arms short of
/// the controllers. The lean covers the head's offset while the stance walk (<see cref="StanceWalk"/>) waits out
/// its delay or is on its way; a lean held longer, or past the lean limit, is stepped under.
/// </summary>
public static class BodyLean
{
    /// <summary>Limits of the bend away from the animated pose, in degrees.</summary>
    public const float MaxForwardDeg = 40f;
    public const float MaxBackDeg = 15f;
    public const float MaxSideDeg = 25f;

    const float Rad2Deg = 180f / MathF.PI;
    const float Deg2Rad = MathF.PI / 180f;

    /// <summary>
    /// World rotation about <paramref name="pivot"/> that swings <paramref name="eye"/> toward
    /// <paramref name="head"/>: forward/back pitch and sideways roll in the body frame
    /// (<paramref name="forward"/>, <paramref name="up"/>), each clamped to its limit. Distance along the line
    /// (ducking) is left to the crouch. Identity when the head is on the eye's line. False (with identity) when the
    /// eye or the head is not above the pivot: lying down or a deep duck has no lean, and the caller fades out the
    /// last one.
    /// </summary>
    public static bool TrySwing(
        Vector3 pivot,
        Vector3 eye,
        Vector3 head,
        Vector3 forward,
        Vector3 up,
        out Quaternion swing
    )
    {
        swing = Quaternion.Identity;
        var right = Vector3.Cross(up, forward);
        var from = eye - pivot;
        var to = head - pivot;
        float fu = Vector3.Dot(from, up);
        float tu = Vector3.Dot(to, up);
        if (fu <= 1e-4f || tu <= 1e-4f)
            return false;
        float pitch0 = MathF.Atan2(Vector3.Dot(from, forward), fu) * Rad2Deg;
        float roll0 = MathF.Atan2(Vector3.Dot(from, right), fu) * Rad2Deg;
        float dp = MathF.Atan2(Vector3.Dot(to, forward), tu) * Rad2Deg - pitch0;
        float dr = MathF.Atan2(Vector3.Dot(to, right), tu) * Rad2Deg - roll0;
        // Each direction's limit bounds the whole bend toward it (an elliptic cone): clamped apart, a sideways lean
        // with the eyes ahead of the head bent 25 sideways and 9 back at once, 26.7 degrees (run 15, vr.45).
        float e = MathF.Sqrt(
            MathF.Pow(dp / (dp >= 0f ? MaxForwardDeg : MaxBackDeg), 2f)
                + MathF.Pow(dr / MaxSideDeg, 2f)
        );
        float pitch = pitch0 + (e > 1f ? dp / e : dp);
        float roll = roll0 + (e > 1f ? dr / e : dr);
        var dir = up + MathF.Tan(pitch * Deg2Rad) * forward + MathF.Tan(roll * Deg2Rad) * right;
        swing = GripMath.FromTo(from, dir);
        return true;
    }

    /// <summary>
    /// <see cref="TrySwing"/> for a head that keeps its world rotation through the bend (the neck takes it), so its
    /// <paramref name="eye"/> moves only as the head <paramref name="joint"/> does. Aimed at the eye itself, the swing
    /// moved the scout's eyes (high in a big head, about twice the joint's distance from the pivot) half of the way
    /// (run 14: 0.47-0.52). Solved instead so the joint carries the eye level onto <paramref name="head"/>, each axis
    /// within its limit; the height is left to the tracked head (ducking is the crouch's).
    /// </summary>
    public static bool TrySwingHeld(
        Vector3 pivot,
        Vector3 joint,
        Vector3 eye,
        Vector3 head,
        Vector3 forward,
        Vector3 up,
        out Quaternion swing
    )
    {
        var from = joint - pivot;
        float reach = from.Length();
        // Where the joint goes for the eye to land on the head, level only, kept on the joint's own circle.
        var want = head - (eye - joint) - pivot;
        var level = want - up * Vector3.Dot(want, up);
        float len = level.Length();
        if (len > 0.99f * reach)
            level *= 0.99f * reach / len;
        var to = level + up * MathF.Sqrt(MathF.Max(reach * reach - level.LengthSquared(), 0f));
        return TrySwing(pivot, joint, pivot + to, forward, up, out swing)
            && Vector3.Dot(head - pivot, up) > 1e-4f;
    }

    /// <summary>
    /// A bend as the wire carries it (<see cref="PosePacket.Bend"/>): degrees of <paramref name="swing"/> about the level right (x,
    /// positive bends forward) and about the level forward (y, positive bends left) of a body facing
    /// <paramref name="forward"/>. A sideways bend of a head that stands ahead of its spine also turns the chest a little
    /// about the vertical (a degree or two in a 12 degree bend); that turn is left out. Zero without a level forward.
    /// </summary>
    public static Vector2 ToBend(Quaternion swing, Vector3 forward)
    {
        if (!Level(forward, out var f, out var r))
            return Vector2.Zero;
        var q = swing.W < 0f ? -swing : swing;
        var v = new Vector3(q.X, q.Y, q.Z);
        float sin = v.Length();
        if (!(sin > 1e-6f))
            return Vector2.Zero;
        var turn = v * (2f * MathF.Atan2(sin, q.W) * Rad2Deg / sin);
        return ClampBend(new Vector2(Vector3.Dot(turn, r), Vector3.Dot(turn, f)));
    }

    /// <summary>The world rotation of a bend (<see cref="ToBend"/>) for a body facing <paramref name="forward"/>.</summary>
    public static Quaternion FromBend(Vector2 bend, Vector3 forward)
    {
        bend = ClampBend(bend);
        float deg = bend.Length();
        if (deg < 1e-4f || !Level(forward, out var f, out var r))
            return Quaternion.Identity;
        return Quaternion.CreateFromAxisAngle((r * bend.X + f * bend.Y) / deg, deg * Deg2Rad);
    }

    /// <summary>A bend off the network, kept within the deepest one a body makes (<see cref="MaxForwardDeg"/>); none for a
    /// value that is not finite.</summary>
    public static Vector2 ClampBend(Vector2 bend)
    {
        float len = bend.Length();
        if (!float.IsFinite(len))
            return Vector2.Zero;
        return len > MaxForwardDeg ? bend * (MaxForwardDeg / len) : bend;
    }

    static bool Level(Vector3 forward, out Vector3 f, out Vector3 r)
    {
        f = new Vector3(forward.X, 0f, forward.Z);
        float len = f.Length();
        f = len > 1e-4f ? f / len : Vector3.Zero;
        r = Vector3.Cross(Vector3.UnitY, f);
        return len > 1e-4f;
    }

    /// <summary>
    /// What the lean's target stands back by under a chest twist of <paramref name="degrees"/> (level x, z): against
    /// the swing of the <paramref name="neck"/> point (the eyes less the neck offset) round the vertical through the
    /// spine joint <paramref name="pivot"/>. The scout's neck point stands 0.24 m ahead
    /// of its upright spine, so a twisted chest carries the shoulders out from under a view that turned in place
    /// (0.17 m at 40 degrees, #183); the feet stay, so the spine bends back. A twist past <see cref="BodyTurn.TwistLimit"/>
    /// counts as the limit: the feet are stepping under it. Zero for a twist that is 0 or not finite.
    /// </summary>
    public static Vector2 TwistBack(Vector2 neck, Vector2 pivot, float degrees) =>
        -BodyPivot.TurnAbout(
            neck,
            pivot,
            Math.Clamp(degrees, -BodyTurn.TwistLimit, BodyTurn.TwistLimit)
        );

    /// <summary>How fast the twist's lean lets go (m/s): 0.13 m in half a second. At <see cref="TwistBackRate"/> the
    /// shoulders came back under a hand holding an item fast enough to wobble it against the hand
    /// (vr.311-walk-turn).</summary>
    public const float TwistReleaseRate = 0.25f;

    /// <summary>
    /// The twist's lean the target stands back by, <paramref name="dt"/> on: toward <paramref name="want"/>
    /// (<see cref="TwistBack"/>), taken up at <see cref="TwistBackRate"/> and let go at
    /// <see cref="TwistReleaseRate"/>. While a twist is being closed with the body not just standing
    /// (<paramref name="catchingUp"/>, <see cref="BodyTurn.ClosingTwist"/>) a lean that would shrink is kept, and let go
    /// once the twist is closed: it goes out in a few steps there, and the shoulders moving with it wobbled a held
    /// item 0.05 m against its hand.
    /// </summary>
    public static Vector2 TwistHeld(Vector2 held, Vector2 want, bool catchingUp, float dt)
    {
        // Letting go: a shorter lean to the same side. A want to the other side is a twist being made.
        bool shrinks = want.LengthSquared() < held.LengthSquared() && Vector2.Dot(want, held) >= 0f;
        if (catchingUp && shrinks)
            return held;
        float maxStep = (shrinks ? TwistReleaseRate : TwistBackRate) * dt;
        var d = want - held;
        float len = d.Length();
        return len <= maxStep ? want : held + d * (maxStep / len);
    }

    /// <summary>The most the spine tilts with a twist's lean in it (degrees): the user's pick is about 10 at the twist
    /// limit (#183). The swing alone asked 13-15 with the stance's own lean and 19 under a held item's stoop.</summary>
    public const float TwistTiltMost = 12f;

    /// <summary>The level want (m) that bends a spine <paramref name="reach"/> long (spine joint to head joint) by
    /// <see cref="TwistTiltMost"/>. The stance given to <see cref="TwistWithin"/> includes the leg shift the lean aims
    /// past (<see cref="Aim"/>), so the cap bounds the whole bend.</summary>
    public static float TwistTiltReach(float reach) => reach * MathF.Sin(TwistTiltMost * Deg2Rad);

    /// <summary>
    /// As much of <paramref name="twist"/> (<see cref="TwistBack"/>) as keeps the lean's whole want, the
    /// <paramref name="stance"/>'s own plus it, within <paramref name="most"/> (level m): shortened, never turned. A
    /// stance lean already past <paramref name="most"/> stays whole (the player leans that far), and the twist then
    /// only counts as far as it adds no tilt.
    /// </summary>
    public static Vector2 TwistWithin(Vector2 stance, Vector2 twist, float most)
    {
        float tt = twist.LengthSquared();
        if (!(tt > 1e-12f))
            return Vector2.Zero;
        float st = Vector2.Dot(stance, twist);
        float ss = stance.LengthSquared();
        float room = MathF.Max(most * most - ss, 0f);
        float k = (-st + MathF.Sqrt(st * st + tt * room)) / tt;
        return Math.Clamp(k, 0f, 1f) * twist;
    }

    /// <summary>How fast the lean's target takes <see cref="TwistBack"/> up (m/s): over a hand-led twist
    /// (25 degrees in 0.3 s is 0.105 m of want: 0.35 m/s), under a twist's jump (a model that halts, a rig turn's rebase).</summary>
    public const float TwistBackRate = 0.6f;

    /// <summary>
    /// Horizontal shift of the legs' animated pose (relative to the hip) that keeps the mass centre over the
    /// planted feet while the upper body bends. The ragdoll pulls every part toward hip + its animated offset
    /// (Bodypart.cs:193-207) and the feet grip, so a bend alone leaves the leg targets behind the feet: friction
    /// then creeps the whole body toward the lean until the hip is back over them (run 28: the mass centre 0.06 m
    /// forward, back again on standing up). With the legs shifted, the hip settles back by this much and the
    /// mass centre stays, as a person's hips go back when they bend. <paramref name="upperMoment"/> is the sum of
    /// mass times animated displacement of the bent parts; <paramref name="legMass"/> the mass that stays planted.
    /// </summary>
    public static Vector3 LegShift(Vector3 upperMoment, float totalMass, float legMass)
    {
        float carried = totalMass - legMass;
        if (carried <= 1e-4f)
            return Vector3.Zero;
        return new Vector3(upperMoment.X, 0f, upperMoment.Z) / carried;
    }

    /// <summary>A look change in one physics step (degrees) from which it can be a snap: the smallest
    /// (<c>Comfort.SnapTurnAngle</c>) is 15.</summary>
    public const float SwingTrail = 15f;

    /// <summary>Seconds the look's rate is smoothed over: at 25-40 fps one physics step carries a whole frame, reading
    /// 1.25-2x the rate and the next step 0.</summary>
    public const float SwingRateSeconds = 0.05f;

    /// <summary>A step more than this (s) of the swing's rate is a jump of the look, not its turning: a frame is at most
    /// 0.04 s at the frame rates played, so a fast swing's step stays well under it.</summary>
    public const float SnapOverSeconds = 0.1f;

    /// <summary>A look change of <paramref name="step"/> degrees in one physics step, against the swing's smoothed
    /// <paramref name="rate"/> before it, is a snap.</summary>
    public static bool IsSnap(float step, float rate) =>
        MathF.Abs(step) >= SwingTrail && MathF.Abs(step) > MathF.Abs(rate) * SnapOverSeconds;

    /// <summary>The look's smoothed rate (deg/s) after a step of <paramref name="step"/> degrees. A snap has landed by the
    /// next frame and leaves no swing: smoothed, a 45 degree step read 740 deg/s for 0.1 s under a still head.</summary>
    public static float SwingRate(float rate, float step, float dt)
    {
        if (dt <= 0f)
            return rate;
        return IsSnap(step, rate)
            ? 0f
            : rate + (step / dt - rate) * ExpSmooth.Factor(1f / SwingRateSeconds, dt);
    }

    /// <summary>
    /// The step's unbent eye (<c>StepEye</c>), where the sent head starts from: the unbent animated eye
    /// (<paramref name="eyeFromHip"/>, relative to the animated hip, taken on a physics step) carried onto the rendered
    /// frame's physical <paramref name="hip"/>, so a moving body adds nothing, and turned by <paramref name="turned"/>
    /// (degrees), the heading's change since that step: the next step stands the pose on it
    /// (<c>CharacterRagdoll.RotateCharacter</c>). Left on the old heading, a 45 degree snap read as a lean by the turn's
    /// chord: want 0.197-0.232 m, 16-22 degrees of target under a still head (vr.300, #123).
    /// </summary>
    public static Vector3 StepEye(Vector3 eyeFromHip, Vector3 hip, float turned)
    {
        var level = YawMath.Rotate(new Vector2(eyeFromHip.X, eyeFromHip.Z), turned);
        return hip + new Vector3(level.X, eyeFromHip.Y, level.Y);
    }

    /// <summary>Horizontal head offset (m) the lean ignores: the hip's own sway and frame timing read as about
    /// 0.01 m (MP run 9), and bending for it pushed the sway on (a still head, a body rocking at 0.04-0.15 m/s). Past
    /// it the want ramps in, whole from twice this (<see cref="Deadband"/>).</summary>
    public const float WantDeadband = 0.02f;

    /// <summary>Horizontal head offset (m) a twisted stand may rest at without a lean of the head's own: twice the
    /// 0.024 m that 8 launches of vr.45c-twist-lean read. A lean that ends under it spends the stand's budget.</summary>
    public const float TwistRest = 0.05f;

    /// <summary>
    /// Whether the bend is the stand's and no lean of the head's own, for <see cref="BodyHold"/>'s budget:
    /// <paramref name="headOff"/> (the head off the unbent eyes, level) within <see cref="WantDeadband"/>, or within
    /// <see cref="TwistRest"/> over a twist. With the dead band alone a twisted stand counted as a lean, so no lean
    /// over it got a budget of its own (#356).
    /// </summary>
    public static bool StandsBent(Vector2 headOff, bool twisted) =>
        headOff.Length() <= (twisted ? TwistRest : WantDeadband);

    /// <summary>
    /// <paramref name="want"/> (head minus the unbent eyes) with a soft <see cref="WantDeadband"/> on its horizontal
    /// length: sway up to 0.02 m bends nothing, the band eases out at twice its slope, and a lean from 0.04 m keeps
    /// all of its want and its direction (#293: taking the band off every lean left the eyes 0.02 m short). The
    /// vertical part (ducking, the crouch's) is kept.
    /// </summary>
    public static Vector3 Deadband(Vector3 want, Vector3 up)
    {
        var vertical = up * Vector3.Dot(want, up);
        var flat = want - vertical;
        float len = flat.Length();
        float keep = Math.Clamp(2f * (len - WantDeadband), 0f, len);
        return len <= 1e-6f ? vertical : vertical + flat * (keep / len);
    }

    /// <summary>
    /// What the swing aims the eyes at, relative to them: <paramref name="want"/> through <see cref="Deadband"/>, plus
    /// the last tick's level <paramref name="legShift"/> (<see cref="LegShift"/>). The leg shift takes the hip back by
    /// that much and the eyes with it, so aiming past it lands the physical eyes on the want (#293: they landed
    /// 0.145 of 0.228 m).
    /// </summary>
    public static Vector3 Aim(Vector3 want, Vector3 legShift, Vector3 up) =>
        Deadband(want, up) + legShift;
}
