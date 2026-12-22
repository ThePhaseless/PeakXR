using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Where the elbow goes, chosen afresh every tick: the swivel of the elbow about the shoulder-hand line. A pole fixed
/// in the body (<see cref="ArmMath.ElbowHint"/>) is right in front and at the sides but lies along the arm behind the
/// back and overhead, where it put the forearm through the belly and along the face (#199). Here 24 swivels are
/// scored on the body's preference, the wrist's strain against the hand's straight-wrist line, clearance of the body's
/// shapes and a small bonus for staying put, an arm out to the side or folded in front of the body kept nearer the
/// body's preference (<see cref="WAside"/>, scaled by <see cref="AsideReach"/> and <see cref="FoldedAhead"/>); the best
/// is refined and followed at <see cref="MaxSwivelRate"/>
/// (<see cref="Step"/>), so a near-tie between two sides turns the elbow round instead of flipping it.
/// </summary>
public static class ArmSwivel
{
    /// <summary>Swivels scored per tick: 15 degrees apart, refined between neighbours.</summary>
    public const int Candidates = 24;

    /// <summary>Weight of the body's preference (the pole, unit cost for the elbow opposite it on an arm square to
    /// it): the scale the other weights are set against.</summary>
    public const float WBody = 1f;

    /// <summary>Weight of the out-and-back pull for a hand behind the shoulder, per unit of the arm's backward lean:
    /// an arm reaching behind the back opens its elbow out and back, as a person's does.</summary>
    public const float BehindWeight = 1f;

    /// <summary>Wrist strain weight per square radian past <see cref="WristEase"/>: 30 degrees of extra bend costs
    /// about the body's whole preference. It was half that while the strain was read off the grip's fingers, which
    /// mostly read less than the wrist really bends (<see cref="WristLine"/>, #199); on the real line own-back, with
    /// the hand behind the scout's back, needs it to stay within 5 degrees of the least bend.</summary>
    public const float WWrist = 4f;

    /// <summary>Hand bend off the forearm (radians, 60 degrees) a wrist takes at no cost, so idle, sides and front keep
    /// the body's elbow.</summary>
    public const float WristEase = MathF.PI / 3f;

    /// <summary>Clearance weight per square metre of depth: 5 cm into a shape (plus the margin) outweighs the body's
    /// whole preference.</summary>
    public const float WClear = 400f;

    /// <summary>Distance (m) an arm bone's centre line keeps from a shape's surface: about the scout arm's half
    /// thickness, so the skin, not the bone, meets the body. The driver clears the arm collider's own radius instead
    /// (<see cref="BodyClearance.ArmMargin"/>); this is the fallback without one, and the base the ghost measures a
    /// deflection from (<see cref="BodyClearance.GhostDeflection"/>, #199).</summary>
    public const float ClearMargin = 0.04f;

    /// <summary>Bonus for the last tick's swivel (cost for turning it a half turn away is twice this): a near-tie
    /// does not dither between two sides.</summary>
    public const float WHold = 0.3f;

    /// <summary>How far the arm points to its own side (the sine of its angle off the body's fore-and-aft plane) where an
    /// arm starts to count as held out to the side, and where it does (<see cref="Aside"/>). In game out-side reads
    /// 0.57-0.69 and no other pose of the sweep over 0.31 (behind-head), so only that arm is changed.</summary>
    public const float AsideFrom = 0.34f;

    /// <inheritdoc cref="AsideFrom"/>
    public const float AsideFull = 0.38f;

    /// <summary>Weight that keeps the elbow of an arm out to the side by the body's preference (under the arm, a little
    /// out and back), per square of the cosine past <see cref="AsideFree"/>. The scout's shoulders sit 0.27 m further
    /// behind its eyes than a person's, so its arm comes to a hand straight out from half behind it and the wrist bends
    /// most just where the elbow belongs: the strain alone left one elbow over the arm and one in front of it in a near
    /// tie, and the way in picked (#199).</summary>
    public const float WAside = 8f;

    /// <summary>Cosine of the swivel off the body's preference that costs nothing more (41 degrees): within it the wrist
    /// still has its say.</summary>
    public const float AsideFree = 0.75f;

    /// <summary>Share of <see cref="WAside"/> an arm out to the side keeps once folded to <see cref="FoldedReach"/>: a
    /// hand that near the shoulder (the t-pose at world scale 1.10, 0.68 of the arm) bent the wrist 97 degrees under the
    /// whole weight where its elbow, risen level with the hand, bends it 86 (#199). Without the weight the elbow rose over
    /// the hand (wrist 69); under 0.3 a hand 3 cm off on the way down from the sides took its elbow the other way round.</summary>
    public const float FoldedAside = 0.3f;

    /// <summary>Reach, as a share of the arm's length, at and under which an arm out to the side keeps only
    /// <see cref="FoldedAside"/> of its weight, and from which it keeps it all (<see cref="AsideReach"/>). out-side
    /// reads 0.91-0.94 in the replay, the t-pose 0.68 at world scale 1.10 and 0.73 at 0.97.</summary>
    public const float FoldedReach = 0.7f;

    /// <inheritdoc cref="FoldedReach"/>
    public const float OpenReach = 0.82f;

    /// <summary>Share of <see cref="WAside"/> an arm folded in front of the body gets (<see cref="Folded"/>), so its elbow
    /// hangs instead of rising for the wrist. The scout's eyes sit 0.27 m further ahead of its shoulders than a person's and
    /// its upper arm is nearly twice its forearm, so a hand by the player's ribs folds this arm until the forearm runs back to
    /// it: every swivel bends the wrist 84 degrees and more there, least with the elbow up, and the strain drew it 0.13 m over
    /// the hand (#424). At half the weight it stands 0.02-0.04 m over with the wrist at 102-107, and the hands at the sides of
    /// a leaning body read 87-91; at the whole of it one of those passes
    /// <see cref="ArmPoseJudge.MaxWristSwingDegrees"/>, and at 0.3 some elbows near the ribs rise too far
    /// (<see cref="ArmPoseJudge.MaxElbowOver"/>).</summary>
    public const float FoldedAhead = 0.5f;

    /// <summary><see cref="WHold"/> for an arm out to the side: enough for a trembling hand not to turn the elbow, not to
    /// hold it on the wrong side of the arm as the hand comes down.</summary>
    public const float WHoldAside = 0.02f;

    /// <summary>Fastest the elbow swivels about the arm, radians per second (360 degrees/s): 7.2 degrees per 50 Hz
    /// tick, about 28 per frame at the virtual headset's 13 fps, under <see cref="ArmPoseJudge.MaxFlipDegrees"/>.</summary>
    public const float MaxSwivelRate = 2f * MathF.PI;

    /// <summary>Elbow offset (m) off the shoulder-hand line under which the arm is straight: the elbow barely moves
    /// with the swivel, so only the body's preference and the hold choose it.</summary>
    public const float MinCircle = 0.02f;

    /// <summary>
    /// The elbow of a two-bone arm (<paramref name="upper"/>, <paramref name="fore"/> long) from
    /// <paramref name="shoulder"/> to <paramref name="hand"/>, swivelled toward unit <paramref name="dir"/> (square to
    /// the arm). <paramref name="offset"/> is its distance off the shoulder-hand line. The reach is held within what
    /// the bones can span.
    /// </summary>
    public static Vector3 ElbowAt(
        Vector3 shoulder,
        Vector3 hand,
        float upper,
        float fore,
        Vector3 dir,
        out float offset
    )
    {
        var axis = hand - shoulder;
        float len = axis.Length();
        var u = len > 1e-6f ? axis / len : Vector3.Zero;
        float d = Math.Clamp(len, MathF.Abs(upper - fore) + 1e-4f, upper + fore - 1e-4f);
        float x = (upper * upper - fore * fore + d * d) / (2f * d);
        offset = MathF.Sqrt(MathF.Max(0f, upper * upper - x * x));
        return shoulder + u * x + dir * offset;
    }

    /// <summary>
    /// The best elbow swivel for this tick: a unit direction square to the shoulder-hand line, zero for an arm with no
    /// length (<paramref name="sideGap"/> 0). <paramref name="wristLine"/> is the hand's straight-wrist line in the
    /// same space (the controller's rotation times <see cref="WristLine"/>; zero leaves the wrist out);
    /// <paramref name="right"/>, <paramref name="up"/> and <paramref name="forward"/> are the body's axes. The first
    /// <paramref name="count"/> <paramref name="shapes"/> are the body to clear, by <paramref name="margin"/> (m, the arm
    /// bones' centre line off their surface, <see cref="BodyClearance.ArmMargin"/>). <paramref name="current"/> is the
    /// swivel being followed (zero for none). <paramref name="sideGap"/> is the cost margin by which the chosen side
    /// beats the best swivel on the other side: near 0, the two sides tie.
    /// </summary>
    public static Vector3 Target(
        Vector3 shoulder,
        Vector3 hand,
        float upper,
        float fore,
        Vector3 wristLine,
        Vector3 right,
        Vector3 up,
        Vector3 forward,
        bool left,
        BodyShape[] shapes,
        int count,
        float margin,
        Vector3 current,
        out float sideGap
    )
    {
        sideGap = 0f;
        var axis = hand - shoulder;
        float len = axis.Length();
        if (len < 1e-5f)
            return Vector3.Zero;
        var u = axis / len;
        var g1 = Vector3.Normalize(
            ArmMath.ElbowHint(shoulder, hand, right, up, forward, left) - (shoulder + hand) * 0.5f
        );
        float side = left ? -1f : 1f;
        var g2 =
            (side * right - forward) * (BehindWeight * MathF.Max(0f, -Vector3.Dot(u, forward)));
        // Unnormalized: the preference fades where the arm lies along it.
        var p = Square(g1 + g2, u);
        float pl = p.Length();
        var pHat = pl > 1e-6f ? p / pl : Vector3.Zero;
        var e1 = pl >= 1e-3f ? pHat : Square(-up, u);
        if (e1.LengthSquared() < 1e-6f)
            e1 = Square(forward, u);
        e1 = Vector3.Normalize(e1);
        var e2 = Vector3.Cross(u, e1);
        float aside = Aside(side * Vector3.Dot(u, right));
        float wHold = WHold + (WHoldAside - WHold) * aside;
        float share = len / (upper + fore);
        float wAside =
            WAside
            * pl
            * (
                aside * AsideReach(share)
                + (1f - aside) * FoldedAhead * Folded(share, Vector3.Dot(u, forward))
            );

        // Everything below is the same arithmetic in the same order as the plain Vector3 form it replaced (the tests
        // hold it to the same bits), spelled out in floats with what does not change per candidate taken out of the
        // loop: on the game's Mono every Vector3 operator is a call, and this ran 192 capsule tests a hand a physics
        // tick, a third of the mod's main-thread time (#6).
        var onLine = ElbowAt(shoulder, hand, upper, fore, Vector3.Zero, out float h);
        bool wrist = wristLine.LengthSquared() > 1e-8f;
        float wristLen = wristLine.Length();
        bool hold = current.LengthSquared() > 1e-8f;
        bool circle = h >= MinCircle;
        Span<float> shape = circle ? stackalloc float[count * ShapeFloats] : default;
        if (circle)
            for (int i = 0; i < count; i++)
            {
                var s = shapes[i];
                var d2 = s.B - s.A;
                int o = i * ShapeFloats;
                shape[o] = s.A.X;
                shape[o + 1] = s.A.Y;
                shape[o + 2] = s.A.Z;
                shape[o + 3] = d2.X;
                shape[o + 4] = d2.Y;
                shape[o + 5] = d2.Z;
                shape[o + 6] = d2.LengthSquared();
                shape[o + 7] = s.Radius;
            }
        Span<float> cost = stackalloc float[Candidates];
        Span<float> dirs = stackalloc float[Candidates * 3];
        int best = 0;
        for (int k = 0; k < Candidates; k++)
        {
            float cos = Cos[k];
            float sin = Sin[k];
            float dx = cos * e1.X + sin * e2.X;
            float dy = cos * e1.Y + sin * e2.Y;
            float dz = cos * e1.Z + sin * e2.Z;
            dirs[k * 3] = dx;
            dirs[k * 3 + 1] = dy;
            dirs[k * 3 + 2] = dz;
            float toBody = dx * pHat.X + dy * pHat.Y + dz * pHat.Z;
            float c = WBody * pl * (1f - toBody);
            if (wAside > 0f)
            {
                float past = MathF.Max(0f, AsideFree - toBody);
                c += wAside * past * past;
            }
            if (hold)
                c += wHold * (1f - (dx * current.X + dy * current.Y + dz * current.Z));
            if (circle)
            {
                float ex = onLine.X + dx * h;
                float ey = onLine.Y + dy * h;
                float ez = onLine.Z + dz * h;
                if (wrist)
                {
                    float fx = hand.X - ex;
                    float fy = hand.Y - ey;
                    float fz = hand.Z - ez;
                    float n = MathF.Sqrt(fx * fx + fy * fy + fz * fz) * wristLen;
                    float angle =
                        n < 1e-12f
                            ? 0f
                            : MathF.Acos(
                                Math.Clamp(
                                    (fx * wristLine.X + fy * wristLine.Y + fz * wristLine.Z) / n,
                                    -1f,
                                    1f
                                )
                            );
                    float strain = MathF.Max(0f, angle - WristEase);
                    c += WWrist * strain * strain;
                }
                float ux = shoulder.X + 0.3f * (ex - shoulder.X);
                float uy = shoulder.Y + 0.3f * (ey - shoulder.Y);
                float uz = shoulder.Z + 0.3f * (ez - shoulder.Z);
                for (int o = 0; o < shape.Length; o += ShapeFloats)
                {
                    float fd = MathF.Max(
                        0f,
                        Depth(ex, ey, ez, hand.X, hand.Y, hand.Z, shape, o) + margin
                    );
                    float ud = MathF.Max(0f, Depth(ux, uy, uz, ex, ey, ez, shape, o) + margin);
                    c += WClear * (fd * fd + ud * ud);
                }
            }
            cost[k] = c;
            if (c < cost[best])
                best = k;
        }

        // A parabola through the best and its two neighbours.
        float cm = cost[(best + Candidates - 1) % Candidates];
        float cp = cost[(best + 1) % Candidates];
        float curve = cm - 2f * cost[best] + cp;
        float shift = curve > 1e-9f ? Math.Clamp(0.5f * (cm - cp) / curve, -0.5f, 0.5f) : 0f;
        float at = (best + shift) * (2f * MathF.PI / Candidates);
        var chosen = MathF.Cos(at) * e1 + MathF.Sin(at) * e2;

        float other = float.MaxValue;
        for (int k = 0; k < Candidates; k++)
            // Past a quarter turn by a margin: the swivel exactly square to the choice belongs to neither side.
            if (
                dirs[k * 3] * chosen.X + dirs[k * 3 + 1] * chosen.Y + dirs[k * 3 + 2] * chosen.Z
                < -1e-3f
            )
                other = MathF.Min(other, cost[k]);
        sideGap = MathF.Max(0f, other - cost[best]);
        return chosen;
    }

    /// <summary>How much an arm pointing <paramref name="outward"/> to its own side (-1 to 1) counts as held out to the
    /// side: 0 up to <see cref="AsideFrom"/>, 1 from <see cref="AsideFull"/>, smooth between.</summary>
    public static float Aside(float outward)
    {
        float t = Math.Clamp((outward - AsideFrom) / (AsideFull - AsideFrom), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>Share of <see cref="WAside"/> an arm reaching <paramref name="share"/> of its length keeps:
    /// <see cref="FoldedAside"/> up to <see cref="FoldedReach"/>, all of it from <see cref="OpenReach"/>, smooth
    /// between.</summary>
    public static float AsideReach(float share) => FoldedAside + (1f - FoldedAside) * Open(share);

    /// <summary>How much an arm reaching <paramref name="share"/> of its length counts as folded in front of the body: 1 up
    /// to <see cref="FoldedReach"/>, 0 from <see cref="OpenReach"/>; all of it pointing 30 degrees and more ahead of the
    /// shoulders (<paramref name="ahead"/>, the sine of that angle), none at or behind them, where own-back needs its
    /// wrist.</summary>
    public static float Folded(float share, float ahead) =>
        (1f - Open(share)) * Math.Clamp(2f * ahead, 0f, 1f);

    /// <summary>0 for an arm folded to <see cref="FoldedReach"/> of its length, 1 from <see cref="OpenReach"/>, smooth
    /// between.</summary>
    static float Open(float share)
    {
        float t = Math.Clamp((share - FoldedReach) / (OpenReach - FoldedReach), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>Floats a shape takes in <see cref="Target"/>'s table: A, B - A, its squared length, the radius.</summary>
    const int ShapeFloats = 8;

    static readonly float[] Cos = Circle(MathF.Cos);
    static readonly float[] Sin = Circle(MathF.Sin);

    static float[] Circle(Func<float, float> f)
    {
        var table = new float[Candidates];
        for (int k = 0; k < Candidates; k++)
            table[k] = f(k * (2f * MathF.PI / Candidates));
        return table;
    }

    /// <summary><see cref="BodyClearance.CapsuleDepth"/> of segment a-b against the shape at <paramref name="o"/> in
    /// <see cref="Target"/>'s table, in floats.</summary>
    static float Depth(
        float ax,
        float ay,
        float az,
        float bx,
        float by,
        float bz,
        ReadOnlySpan<float> shape,
        int o
    )
    {
        float d1x = bx - ax;
        float d1y = by - ay;
        float d1z = bz - az;
        float d2x = shape[o + 3];
        float d2y = shape[o + 4];
        float d2z = shape[o + 5];
        float rx = ax - shape[o];
        float ry = ay - shape[o + 1];
        float rz = az - shape[o + 2];
        float aa = d1x * d1x + d1y * d1y + d1z * d1z;
        float e = shape[o + 6];
        float f = d2x * rx + d2y * ry + d2z * rz;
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
            float c = d1x * rx + d1y * ry + d1z * rz;
            if (e <= 1e-12f)
            {
                t = 0f;
                s = Math.Clamp(-c / aa, 0f, 1f);
            }
            else
            {
                float bb = d1x * d2x + d1y * d2y + d1z * d2z;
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
        float gx = ax + d1x * s - (shape[o] + d2x * t);
        float gy = ay + d1y * s - (shape[o + 1] + d2y * t);
        float gz = az + d1z * s - (shape[o + 2] + d2z * t);
        return shape[o + 7] - MathF.Sqrt(gx * gx + gy * gy + gz * gz);
    }

    /// <summary>
    /// <paramref name="current"/> (updated and returned) turned about <paramref name="axis"/> (the shoulder-hand line)
    /// toward <paramref name="target"/> by at most <paramref name="maxStep"/> radians, and kept square to the axis. A
    /// zero or along-the-axis current takes the target at once; a zero target keeps the current.
    /// </summary>
    public static Vector3 Step(ref Vector3 current, Vector3 target, Vector3 axis, float maxStep)
    {
        if (target.LengthSquared() < 1e-8f)
            return current;
        float len = axis.Length();
        if (len < 1e-6f)
            return current = target;
        var a = axis / len;
        var c = Square(current, a);
        var t = Square(target, a);
        if (c.Length() < 1e-3f || t.Length() < 1e-3f)
            return current = target;
        c = Vector3.Normalize(c);
        t = Vector3.Normalize(t);
        float angle = MathF.Atan2(Vector3.Dot(Vector3.Cross(c, t), a), Vector3.Dot(c, t));
        if (MathF.Abs(angle) <= maxStep)
            return current = t;
        float step = MathF.Sign(angle) * maxStep;
        return current = MathF.Cos(step) * c + MathF.Sin(step) * Vector3.Cross(a, c);
    }

    /// <summary>
    /// The hand's straight-wrist line in its controller's grip frame: the hand-fixed direction that lies along the
    /// forearm when the hand sits at its rest pose on it (<paramref name="wristRest"/>, the hand in the forearm's
    /// frame; <paramref name="foreAxis"/>, the forearm's own axis toward the hand in its frame), carried into the grip
    /// by <paramref name="boneInGrip"/> (the hand bone in the controller's frame). The wrist's bend is read off that
    /// rest pose, so <see cref="Target"/> weighs the forearm against this line, not the grip's fingers: on the scout
    /// it lies 28 degrees off them toward the palm, and out-side read 97-99 while the fingers said 72 (#199).
    /// </summary>
    public static Vector3 WristLine(
        Quaternion boneInGrip,
        Quaternion wristRest,
        Vector3 foreAxis
    ) =>
        Vector3.Transform(
            Vector3.Normalize(foreAxis),
            Quaternion.Multiply(boneInGrip, Quaternion.Inverse(wristRest))
        );

    /// <summary>The part of <paramref name="v"/> square to unit <paramref name="u"/>.</summary>
    static Vector3 Square(Vector3 v, Vector3 u) => v - u * Vector3.Dot(v, u);

    static float Angle(Vector3 a, Vector3 b)
    {
        float n = a.Length() * b.Length();
        return n < 1e-12f ? 0f : MathF.Acos(Math.Clamp(Vector3.Dot(a, b) / n, -1f, 1f));
    }
}
