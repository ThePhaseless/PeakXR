using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// One part of the body an arm must stay out of: a capsule about <see cref="A"/>-<see cref="B"/> (a sphere when they
/// coincide). <see cref="ClearsLine"/> marks the head, whose side a near-straight arm's whole line must pass, not just
/// its hand.
/// </summary>
public readonly struct BodyShape
{
    public readonly Vector3 A;
    public readonly Vector3 B;
    public readonly float Radius;
    public readonly bool ClearsLine;

    public BodyShape(Vector3 a, Vector3 b, float radius, bool clearsLine)
    {
        A = a;
        B = b;
        Radius = radius;
        ClearsLine = clearsLine;
    }

    /// <summary>This shape moved rigidly from one pose of the body it hangs on to another: the pivot's sweep reads rig
    /// capsules off transforms the game has turned about the rig root and needs them where the rigidbodies, which the
    /// physics casts against, are (#196).</summary>
    public BodyShape Carried(
        Vector3 fromPosition,
        Quaternion fromRotation,
        Vector3 toPosition,
        Quaternion toRotation
    )
    {
        var turn = toRotation * Quaternion.Conjugate(fromRotation);
        return new BodyShape(
            toPosition + Vector3.Transform(A - fromPosition, turn),
            toPosition + Vector3.Transform(B - fromPosition, turn),
            Radius,
            ClearsLine
        );
    }
}

/// <summary>
/// Arm against body geometry, shared by the elbow choice (<see cref="ArmSwivel"/>), the driver's hand deflection and
/// the self-test's in-torso/in-head judges. Nothing in the IK knows the body is there: a hand target inside the torso
/// or behind the head pulls the forearm through it (#199).
/// </summary>
public static class BodyClearance
{
    /// <summary>Arm reach share at which a hand's line starts to be pushed off a <see cref="BodyShape.ClearsLine"/>
    /// shape, and the share over which the push fades in: only a near-straight arm runs along its own line.</summary>
    const float StraightFrom = 0.85f;

    const float StraightOver = 0.10f;

    /// <summary>How deep (m) the segment <paramref name="a"/>-<paramref name="b"/> runs inside the capsule about
    /// <paramref name="c0"/>-<paramref name="c1"/> (a sphere when they coincide): the radius less the least
    /// distance between the two lines. Negative: the gap between them.</summary>
    public static float CapsuleDepth(Vector3 a, Vector3 b, Vector3 c0, Vector3 c1, float radius)
    {
        // Closest points of two segments (Ericson, Real-Time Collision Detection 5.1.9).
        var d1 = b - a;
        var d2 = c1 - c0;
        var r = a - c0;
        float aa = d1.LengthSquared();
        float e = d2.LengthSquared();
        float f = Vector3.Dot(d2, r);
        float s,
            t;
        if (aa <= 1e-12f && e <= 1e-12f)
            s = t = 0f;
        else if (aa <= 1e-12f)
        {
            s = 0f;
            t = Math.Clamp(f / e, 0f, 1f);
        }
        else
        {
            float c = Vector3.Dot(d1, r);
            if (e <= 1e-12f)
            {
                t = 0f;
                s = Math.Clamp(-c / aa, 0f, 1f);
            }
            else
            {
                float bb = Vector3.Dot(d1, d2);
                float denom = aa * e - bb * bb;
                s = denom > 1e-12f ? Math.Clamp((bb * f - c * e) / denom, 0f, 1f) : 0f;
                t = (bb * s + f) / e;
                if (t < 0f)
                {
                    t = 0f;
                    s = Math.Clamp(-c / aa, 0f, 1f);
                }
                else if (t > 1f)
                {
                    t = 1f;
                    s = Math.Clamp((bb - c) / aa, 0f, 1f);
                }
            }
        }
        return radius - Vector3.Distance(a + d1 * s, c0 + d2 * t);
    }

    /// <summary>The deepest <see cref="CapsuleDepth"/> of segment <paramref name="a"/>-<paramref name="b"/> over the
    /// first <paramref name="count"/> <paramref name="shapes"/>; <see cref="float.MinValue"/> for none.</summary>
    public static float SegmentDepth(Vector3 a, Vector3 b, BodyShape[] shapes, int count)
    {
        float worst = float.MinValue;
        for (int i = 0; i < count; i++)
        {
            var s = shapes[i];
            worst = MathF.Max(worst, CapsuleDepth(a, b, s.A, s.B, s.Radius));
        }
        return worst;
    }

    /// <summary>Shoulder depth (m) under a shape's surface over which <see cref="Deflect"/> fades from turning the
    /// target about the shoulder to pushing it straight out from the shape's axis, so a shoulder on the surface does
    /// not snap between the two.</summary>
    const float InsideBlend = 0.01f;

    /// <summary>
    /// A hand <paramref name="target"/> moved out of the first <paramref name="count"/> <paramref name="shapes"/>
    /// grown by <paramref name="margin"/>: turned about the <paramref name="shoulder"/>, at the same distance, a
    /// target inside a shape onto its surface, and a near-straight arm (of <paramref name="reach"/>) whose line
    /// crosses a <see cref="BodyShape.ClearsLine"/> shape out to its tangent. Keeping the distance keeps the drawn
    /// arm's stretch (it scales about the shoulder). The side is the one the target already leans to, or
    /// <paramref name="fallbackOut"/> (the body's outward side) when it lies on the shoulder-shape line. A shoulder
    /// inside the grown shape shrinks the margin to stay out of it. The turn clears the sphere about the axis point
    /// nearest the target, and a capsule's remainder is pushed out from its axis. A shoulder inside the shape itself, which no turn
    /// about it can clear, pushes the target straight out from the shape's axis instead. <paramref name="moved"/> is
    /// how far the target moved.
    /// </summary>
    public static Vector3 Deflect(
        Vector3 shoulder,
        Vector3 target,
        float reach,
        BodyShape[] shapes,
        int count,
        float margin,
        Vector3 fallbackOut,
        out float moved
    )
    {
        // shortcut: shapes are cleared one after another, so a target wedged between two can end inside the first; iterate if the arm-geom log shows it.
        var t = target;
        for (int i = 0; i < count; i++)
        {
            var shape = shapes[i];
            float rr = shape.Radius + margin;
            float sDist = Vector3.Distance(ClosestOnSegment(shape.A, shape.B, shoulder), shoulder);
            float turnShare = Math.Clamp((sDist - shape.Radius) / InsideBlend, 0f, 1f);
            float rrTurn = MathF.Min(rr, sDist - 1e-3f);
            // Pushed out before the blend, so the fade band's edge meets the full turn without a step.
            var turned =
                turnShare > 0f
                    ? PushOut(
                        shape,
                        Turn(shoulder, t, reach, shape, rrTurn, fallbackOut),
                        rrTurn,
                        fallbackOut
                    )
                    : t;
            if (turnShare >= 1f)
                t = turned;
            else
            {
                // The two can lie on opposite sides of the shape, so their blend still leaves the shape itself.
                t = Vector3.Lerp(PushOut(shape, t, rr, fallbackOut), turned, turnShare);
                t = PushOut(shape, t, shape.Radius + 1e-3f, fallbackOut);
            }
        }
        moved = Vector3.Distance(t, target);
        return t;
    }

    /// <summary>Cosine of the smallest angle between upper arm and forearm the target may ask for (40 degrees: a
    /// person's elbow flexes to about 140). The scout's arm folds shut at 0.16 m from the shoulder (0.375 less
    /// 0.215), and from there to about 0.2 m the forearm lies back along the upper arm, so no elbow swivel keeps the
    /// wrist's bend off a half turn, where its roll has no defined value and spun 148 degrees in a frame (#199).</summary>
    public const float MinElbowCos = 0.766f;

    /// <summary>The nearest the hand comes to the shoulder with the elbow folded to <see cref="MinElbowCos"/>, for
    /// bones of <paramref name="upper"/> and <paramref name="fore"/> (0.25 m on the scout).</summary>
    public static float MinReach(float upper, float fore) =>
        MathF.Sqrt(MathF.Max(0f, upper * upper + fore * fore - 2f * upper * fore * MinElbowCos));

    /// <summary>The nearest the IK puts the hand to the shoulder with the elbow shut, for arm parts of
    /// <paramref name="upper"/> and <paramref name="fore"/>: 0.183 m on the scout's ragdoll arm (shoulder, elbow and
    /// hand part positions), where its settled wrists sit however near the target is (#289, #288).</summary>
    public static float ShutReach(float upper, float fore) => MathF.Abs(upper - fore);

    /// <summary>How far a target <paramref name="toTarget"/> from the shoulder lies inside <see cref="ShutReach"/>: the
    /// least any hand on that arm can stay off it, traced beside a hand's drift (#289). 0 outside the fold and for
    /// NaN.</summary>
    public static float FoldShortfall(float upper, float fore, float toTarget)
    {
        float s = ShutReach(upper, fore) - toTarget;
        return s > 0f ? s : 0f;
    }

    /// <summary><paramref name="target"/> moved straight out from the <paramref name="shoulder"/> to
    /// <see cref="MinReach"/> when it is nearer; on the shoulder itself, along <paramref name="fallbackOut"/> (unit,
    /// the arm's own side). Run after <see cref="Deflect"/> and followed with it (<see cref="FollowUnfolded"/>), so a
    /// target crossing the shoulder does not pop.</summary>
    public static Vector3 Unfold(
        Vector3 shoulder,
        Vector3 target,
        float upper,
        float fore,
        Vector3 fallbackOut
    )
    {
        float min = MinReach(upper, fore);
        var off = target - shoulder;
        float d = off.Length();
        if (d >= min)
            return target;
        return d < 1e-4f ? shoulder + fallbackOut * min : shoulder + off * (min / d);
    }

    /// <summary>Fastest an applied deflection may change, m/s (2 cm a 50 Hz tick): <see cref="Deflect"/> turns a
    /// target that crosses the middle of a shape from one side to the other within a tick, 13 cm when a hand sweeps
    /// from behind the scout's back (<see cref="BehindBack"/>) past its hip to the front (#199). A hand moving
    /// faster than this through the body slides out of it instead of popping.</summary>
    public const float MaxDeflectRate = 1f;

    /// <summary>Most an arm bone's centre line keeps off the body's shapes, metres (<see cref="ArmMargin"/>). The
    /// scout's arm capsule and both contact offsets come to 0.12; at 0.07 its upper arm still touched Mid behind the
    /// back and the ragdoll arm sat 5-8 degrees off its pose; at 0.10 it stood 0.016-0.029 m clear and followed
    /// within a degree, but the hand moved that far out bent own-back's wrist to its 95 degree limit. It applies
    /// behind the back only (<see cref="MarginBehind"/>): in front, 0.08 already broke the front pose (#199).</summary>
    public const float MaxArmMargin = 0.09f;

    /// <summary>How far an arm bone's centre line keeps off the body's shapes, metres: the arm collider's world
    /// <paramref name="radius"/> plus the arm's and the body's contact offsets, where physics pushed the arm off
    /// its pose while the two collided (#199; in VR they no longer do, #289), at most <see cref="MaxArmMargin"/>. With no arm collider (radius 0),
    /// <see cref="ArmSwivel.ClearMargin"/>.</summary>
    public static float ArmMargin(float radius, float armOffset, float bodyOffset) =>
        radius > 0f
            ? MathF.Min(radius + armOffset + bodyOffset, MaxArmMargin)
            : ArmSwivel.ClearMargin;

    /// <summary>The margin an arm clears the body by at a hand's behind-the-back weight
    /// (<see cref="BehindBack"/>): the arm collider's (<paramref name="armMargin"/>) behind the back, where the ragdoll
    /// arm rested on the torso and left its pose, and <see cref="ArmSwivel.ClearMargin"/> in front, where the larger
    /// one moved cross-chest and face hands 0.05 m further off their controllers for nothing (#199).</summary>
    public static float MarginBehind(float armMargin, float backWeight) =>
        ArmSwivel.ClearMargin
        + (armMargin - ArmSwivel.ClearMargin) * Math.Clamp(backWeight, 0f, 1f);

    /// <summary>The hand's <paramref name="deflection"/> (m) that counts as a shortfall for the ghost: the
    /// <paramref name="marginExtra"/> the arm collider's own thickness deflects over <see cref="ArmSwivel.ClearMargin"/>
    /// is none, and neither is the behind-the-back shift's way round the body (<paramref name="backWeight"/>).
    /// Subtracting the margins' difference instead left cross-chest at 0.057 m, over <see cref="GhostFade.Enter"/>
    /// (#199).</summary>
    public static float GhostDeflection(float deflection, float marginExtra, float backWeight) =>
        MathF.Max(0f, deflection - marginExtra) * (1f - backWeight);

    /// <summary><paramref name="applied"/> moved toward <paramref name="wanted"/> by at most
    /// <paramref name="maxStep"/>.</summary>
    public static Vector3 Follow(Vector3 applied, Vector3 wanted, float maxStep)
    {
        var d = wanted - applied;
        float l = d.Length();
        return l <= maxStep ? wanted : applied + d * (maxStep / l);
    }

    /// <summary>Where a hand crossing from in front of the shoulder to behind it heads (<see cref="FollowUnfolded"/>), per
    /// unit out to the arm's side: this far up (or down, from under the shoulder), steep enough to pass the head...</summary>
    const float CrossHeight = 2f;

    /// <summary>...and this far past the shoulder, so it is well across before it turns to its goal: at 0.3 the
    /// wrist flipped 51 degrees in a tick on the way from the back to the front at the largest world scale.</summary>
    const float CrossDepth = 0.8f;

    /// <summary>Twist off the forearm (radians, outward) past which a hand low in front of the shoulder goes back over it
    /// (<see cref="FollowUnfolded"/>): 15 degrees, the middle between the hands that came from above (138 degrees and up
    /// there) and the rest (-110 and down), since the forearm's own roll under its clip shifts both.</summary>
    const float WoundOver = MathF.PI / 12f;

    /// <summary>
    /// <see cref="Follow"/> for a hand <paramref name="target"/> whose wanted shift ends <see cref="Unfold"/>ed,
    /// kept at <see cref="MinReach"/> from the <paramref name="shoulder"/> while the follow lags inside it, by
    /// <paramref name="weight"/>. The result is this tick's applied shift and the next tick's follow state: fed back,
    /// the floor keeps the target on the fold sphere while it slides past the shoulder, turning toward the wanted
    /// side by at most <paramref name="maxStep"/> a tick (then <paramref name="fallbackOut"/>, the arm's own side,
    /// when the wanted side is straight across). A floor applied once popped 0.06 m, a faster follow left the target
    /// 0.18-0.23 m out, and a radial floor fed back stuck on the far side (#199).
    /// <para><paramref name="back"/> (unit, level) is the way behind the body while a hand is shifted behind the back
    /// (<see cref="BehindBack"/>), zero for none. The shorter way from in front of the shoulder to behind it, or back, can
    /// lead past the neck and through the chest: a few centimetres chose it, and the arm then came round a whole turn
    /// short, which the wrist made up the long way (#351). So a hand crossing over goes round the arm's own side, over the
    /// shoulder from above it and under it from below.</para>
    /// <para><paramref name="wound"/> is the hand's twist off its forearm (radians, positive outward: the right hand's
    /// <see cref="ArmTwist.TwistState.Total"/>, the left's negated). A hand that came from above but sank in front of the
    /// shoulder before the shift took it back has its wrist wound outward, 138 to 207 degrees in the replay, where one that
    /// came in from the front, the hips or the sides reads -110 to -197 in the same place. Under the shoulder the first
    /// winds on through a whole turn, so it goes back over it (#351).</para>
    /// </summary>
    public static Vector3 FollowUnfolded(
        Vector3 applied,
        Vector3 wanted,
        float maxStep,
        Vector3 shoulder,
        Vector3 target,
        float upper,
        float fore,
        Vector3 fallbackOut,
        Vector3 back,
        float weight,
        float wound = 0f
    )
    {
        var a = Follow(applied, wanted, maxStep);
        float min = MinReach(upper, fore);
        var at = target + a;
        if (weight <= 0f || Vector3.Distance(at, shoulder) >= min)
            return a;
        // From last tick's direction, turned toward the wanted side by at most maxStep along the fold sphere: a radial
        // floor stuck a target crossing the shoulder on its far side for good (#199). The tie-break order (wanted's
        // side, then fallbackOut, then any perpendicular) is load-bearing.
        var was = target + applied - shoulder;
        var u =
            was.Length() > 1e-4f ? Vector3.Normalize(was)
            : (at - shoulder).Length() > 1e-4f ? Vector3.Normalize(at - shoulder)
            : fallbackOut;
        var goal = target + wanted - shoulder;
        var g = goal.Length() > 1e-4f ? Vector3.Normalize(goal) : u;
        float behind = Vector3.Dot(u, back);
        if (behind * Vector3.Dot(g, back) < 0f)
            g = Vector3.Normalize(
                fallbackOut
                    + Vector3.UnitY
                        * (
                            u.Y > 0f || (behind < 0f && wound > WoundOver)
                                ? CrossHeight
                                : -CrossHeight
                        )
                    - back * (MathF.Sign(behind) * CrossDepth)
            );
        float c = Math.Clamp(Vector3.Dot(u, g), -1f, 1f);
        float angle = MathF.Acos(c);
        var dir = u;
        if (angle > 1e-4f)
        {
            var t = g - u * c;
            if (t.Length() < 1e-3f)
                t = fallbackOut - u * Vector3.Dot(fallbackOut, u);
            if (t.Length() < 1e-3f)
                t = Vector3.Cross(u, MathF.Abs(u.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
            t = Vector3.Normalize(t);
            float turn = MathF.Min(angle, maxStep / min);
            dir = u * MathF.Cos(turn) + t * MathF.Sin(turn);
        }
        return a + (shoulder + dir * min - at) * weight;
    }

    /// <summary><paramref name="t"/> turned about a <paramref name="shoulder"/> outside the shape grown to
    /// <paramref name="rr"/>, at the same distance, out of it (and off its line for a near-straight arm on a
    /// <see cref="BodyShape.ClearsLine"/> shape).</summary>
    static Vector3 Turn(
        Vector3 shoulder,
        Vector3 t,
        float reach,
        BodyShape shape,
        float rr,
        Vector3 fallbackOut
    )
    {
        var q = ClosestOnSegment(shape.A, shape.B, t);
        var sq = q - shoulder;
        float dq = sq.Length();
        var st = t - shoulder;
        float d = st.Length();
        if (dq <= rr || d < 1e-6f || rr <= 0f)
            return t;
        var u = sq / dq;
        var perp = st - u * Vector3.Dot(st, u);
        if (perp.Length() < 1e-4f)
            perp = fallbackOut - u * Vector3.Dot(fallbackOut, u);
        float pl = perp.Length();
        if (pl < 1e-6f)
            return t;
        var v = perp / pl;
        float phi = MathF.Atan2(Vector3.Dot(st, v), Vector3.Dot(st, u));
        float was = phi;
        // Leave the sphere about q along the arc (radius d about the shoulder): |p - q|^2 = d^2 + dq^2 - 2 d dq cos(phi).
        // One sphere, not a walk along the capsule: the walk's first exit jumps where the arc grazes the capsule, so
        // Deflect clears what this leaves with a push out from the axis.
        float cos = (d * d + dq * dq - rr * rr) / (2f * d * dq);
        if (cos < 1f)
            phi = MathF.Max(phi, MathF.Acos(cos));
        if (shape.ClearsLine)
        {
            float straight = Math.Clamp((d / reach - StraightFrom) / StraightOver, 0f, 1f);
            float tangent = MathF.Asin(rr / dq);
            if (d >= MathF.Sqrt(dq * dq - rr * rr) && phi < tangent)
                phi += (tangent - phi) * straight;
        }
        return phi != was ? shoulder + d * (MathF.Cos(phi) * u + MathF.Sin(phi) * v) : t;
    }

    /// <summary><paramref name="t"/> pushed straight out from the shape's axis to <paramref name="rr"/>, where a turn
    /// about the shoulder cannot clear the shape.</summary>
    static Vector3 PushOut(BodyShape shape, Vector3 t, float rr, Vector3 fallbackOut)
    {
        var q = ClosestOnSegment(shape.A, shape.B, t);
        var off = t - q;
        float l = off.Length();
        if (l >= rr)
            return t;
        // shortcut: a target crossing the axis itself jumps to the other side; fine while hands rarely reach the body's middle, revisit if the arm-geom log shows it.
        if (l < 1e-4f)
        {
            var ab = shape.B - shape.A;
            off =
                ab.LengthSquared() > 1e-12f
                    ? fallbackOut
                        - Vector3.Normalize(ab) * Vector3.Dot(fallbackOut, Vector3.Normalize(ab))
                    : fallbackOut;
            l = off.Length();
            if (l < 1e-6f)
                return t;
        }
        return q + off * (rr / l);
    }

    static Vector3 ClosestOnSegment(Vector3 a, Vector3 b, Vector3 p)
    {
        var ab = b - a;
        float len2 = ab.LengthSquared();
        return len2 < 1e-12f ? a : a + ab * Math.Clamp(Vector3.Dot(p - a, ab) / len2, 0f, 1f);
    }
}
