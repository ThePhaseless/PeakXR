namespace PeakXR.Core.Tests;

/// <summary><see cref="ArmSwivel.Target"/> as it stood before its inner loop was rewritten for speed (#6), kept word
/// for word but for the weights of an arm out to the side (#199) or folded in front of the body (#424), which
/// <c>poseWeights</c> leaves out: the rewrite must return the same bits, and any other arm the bits it had before those
/// weights.</summary>
static class ArmSwivelReference
{
    const int Candidates = ArmSwivel.Candidates;
    const float WBody = ArmSwivel.WBody;
    const float BehindWeight = ArmSwivel.BehindWeight;
    const float WWrist = ArmSwivel.WWrist;
    const float WristEase = ArmSwivel.WristEase;
    const float WClear = ArmSwivel.WClear;
    const float WHold = ArmSwivel.WHold;
    const float MinCircle = ArmSwivel.MinCircle;

    static Vector3 ElbowAt(Vector3 s, Vector3 h, float u, float f, Vector3 d, out float o) =>
        ArmSwivel.ElbowAt(s, h, u, f, d, out o);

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
        out float sideGap,
        bool poseWeights = true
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
        float aside = poseWeights ? ArmSwivel.Aside(side * Vector3.Dot(u, right)) : 0f;
        float wHold = WHold + (ArmSwivel.WHoldAside - WHold) * aside;
        float share = len / (upper + fore);
        float weighed = poseWeights
            ? aside * ArmSwivel.AsideReach(share)
                + (1f - aside)
                    * ArmSwivel.FoldedAhead
                    * ArmSwivel.Folded(share, Vector3.Dot(u, forward))
            : 0f;

        ElbowAt(shoulder, hand, upper, fore, Vector3.Zero, out float h);
        bool wrist = wristLine.LengthSquared() > 1e-8f;
        bool hold = current.LengthSquared() > 1e-8f;
        Span<float> cost = stackalloc float[Candidates];
        int best = 0;
        for (int k = 0; k < Candidates; k++)
        {
            float theta = k * (2f * MathF.PI / Candidates);
            var dir = MathF.Cos(theta) * e1 + MathF.Sin(theta) * e2;
            float c = WBody * pl * (1f - Vector3.Dot(dir, pHat));
            float past = MathF.Max(0f, ArmSwivel.AsideFree - Vector3.Dot(dir, pHat));
            c += ArmSwivel.WAside * pl * weighed * past * past;
            if (hold)
                c += wHold * (1f - Vector3.Dot(dir, current));
            if (h >= MinCircle)
            {
                var elbow = ElbowAt(shoulder, hand, upper, fore, dir, out _);
                if (wrist)
                {
                    float strain = MathF.Max(0f, Angle(hand - elbow, wristLine) - WristEase);
                    c += WWrist * strain * strain;
                }
                var from = shoulder + 0.3f * (elbow - shoulder);
                for (int i = 0; i < count; i++)
                {
                    var s = shapes[i];
                    float fd = MathF.Max(
                        0f,
                        CapsuleDepth(elbow, hand, s.A, s.B, s.Radius) + margin
                    );
                    float ud = MathF.Max(
                        0f,
                        CapsuleDepth(from, elbow, s.A, s.B, s.Radius) + margin
                    );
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
        {
            float theta = k * (2f * MathF.PI / Candidates);
            // Past a quarter turn by a margin: the swivel exactly square to the choice belongs to neither side.
            if (Vector3.Dot(MathF.Cos(theta) * e1 + MathF.Sin(theta) * e2, chosen) < -1e-3f)
                other = MathF.Min(other, cost[k]);
        }
        sideGap = MathF.Max(0f, other - cost[best]);
        return chosen;
    }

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

    static Vector3 Square(Vector3 v, Vector3 u) => v - u * Vector3.Dot(v, u);

    static float Angle(Vector3 a, Vector3 b)
    {
        float n = a.Length() * b.Length();
        return n < 1e-12f ? 0f : MathF.Acos(Math.Clamp(Vector3.Dot(a, b) / n, -1f, 1f));
    }
}
