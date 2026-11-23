namespace PeakXR.Core.Tests;

public class ArmSwivelTests
{
    static readonly Vector3 Right = Vector3.UnitX;
    static readonly Vector3 Up = Vector3.UnitY;
    static readonly Vector3 Forward = Vector3.UnitZ;

    /// <summary>The avatar's hand for a right controller at eye-frame <paramref name="at"/>, mirrored for the left.</summary>
    static Vector3 Hand(bool left, Vector3 at) =>
        ArmReach.Target(Scout.Shoulder(left), Scout.Mirror(at, left), Scout.Arm, Scout.PlayerReach);

    /// <summary>The margins the driver can run at: the fallback with no arm collider, and the cap (#199).</summary>
    static readonly float[] Margins = [ArmSwivel.ClearMargin, BodyClearance.MaxArmMargin];

    static Vector3 Choose(
        bool left,
        Vector3 hand,
        Vector3 fingers,
        BodyShape[] shapes,
        out float sideGap,
        Vector3 current = default,
        float margin = ArmSwivel.ClearMargin
    ) =>
        ArmSwivel.Target(
            Scout.Shoulder(left),
            hand,
            Scout.Upper,
            Scout.Fore,
            fingers,
            Right,
            Up,
            Forward,
            left,
            shapes,
            shapes?.Length ?? 0,
            margin,
            current,
            out sideGap
        );

    static Vector3 HintDir(bool left, Vector3 hand)
    {
        var s = Scout.Shoulder(left);
        return ArmMath.BendDirection(s, ArmMath.ElbowHint(s, hand, Right, Up, Forward, left), hand);
    }

    /// <summary>The right arm direction along which the body has no preferred elbow side: the hint's pole (down,
    /// out, back) plus the out-and-back pull of a hand behind the shoulder, which itself depends on the arm.</summary>
    static Vector3 BodyPole()
    {
        var hint = Vector3.Normalize(-Up + 0.5f * Right - 0.3f * Forward);
        var u = hint;
        for (int i = 0; i < 100; i++)
            u = Vector3.Normalize(
                hint + (Right - Forward) * ArmSwivel.BehindWeight * MathF.Max(0f, -u.Z)
            );
        return u;
    }

    static Vector3 Elbow(bool left, Vector3 hand, Vector3 dir) =>
        ArmSwivel.ElbowAt(Scout.Shoulder(left), hand, Scout.Upper, Scout.Fore, dir, out _);

    [Fact]
    public void ElbowAt_KeepsBothBoneLengths()
    {
        var s = new Vector3(0.2f, -0.47f, -0.2f);
        var h = s + new Vector3(0.1f, -0.2f, 0.3f);
        var dir = Vector3.Normalize(new Vector3(1f, -1f, 0f) - Vector3.Normalize(h - s) * 0.1f);
        dir = Vector3.Normalize(
            dir - Vector3.Normalize(h - s) * Vector3.Dot(dir, Vector3.Normalize(h - s))
        );
        var e = ArmSwivel.ElbowAt(s, h, 0.3f, 0.305f, dir, out float off);
        TestUtil.Near(0.3f, Vector3.Distance(s, e), 1e-4f);
        TestUtil.Near(0.305f, Vector3.Distance(e, h), 1e-4f);
        TestUtil.Near(off, ArmMath.BendOffset(s, e, h).Length(), 1e-4f);
        Assert.True(Vector3.Dot(ArmMath.BendOffset(s, e, h), dir) > 0f);
    }

    [Theory]
    [InlineData(0.2f, -0.3f, 0.4f, 0f, 0f, 1f)] // front: fingers ahead
    [InlineData(0.18f, -0.25f, 0.35f, 0f, 0f, 1f)] // vr.08's idle hands: fingers ahead
    [InlineData(0.18f, -0.2f, 0.7f, 0f, 0f, 1f)] // forward: full reach
    public void FrontAndIdleHands_StayNearTheBodyPole(
        float x,
        float y,
        float z,
        float fx,
        float fy,
        float fz
    )
    {
        // In front of the body the driver clears by the base margin alone (BodyClearance.MarginBehind, #199).
        float margin = ArmSwivel.ClearMargin;
        foreach (bool left in new[] { false, true })
        {
            var hand = Hand(left, new Vector3(x, y, z));
            var dir = Choose(
                left,
                hand,
                Scout.Mirror(new Vector3(fx, fy, fz), left),
                Scout.Shapes,
                out _,
                margin: margin
            );
            float off = Deg(dir, HintDir(left, hand));
            Assert.True(
                off <= 10f,
                $"{(left ? "L" : "R")} at margin {margin}: {off:0.0} deg off the pole"
            );
        }
    }

    [Fact]
    public void Overhead_ElbowGoesOut()
    {
        var hand = Hand(false, new Vector3(0.2f, 0.6f, 0.15f));
        foreach (float margin in Margins)
        {
            var dir = Choose(false, hand, Up, Scout.Shapes, out _, margin: margin);
            Assert.True(Vector3.Dot(dir, Right) > 0.5f, $"margin {margin}: dir {dir}");
        }
    }

    [Fact]
    public void BehindTheBack_ElbowGoesBackAndOut()
    {
        var hand = Hand(false, new Vector3(0.2f, -0.77f, -0.55f));
        var s = Scout.Shoulder(false);
        foreach (float margin in Margins)
        {
            var dir = Choose(
                false,
                hand,
                Vector3.Normalize(new Vector3(0f, -0.8f, -0.6f)),
                Scout.Shapes,
                out _,
                margin: margin
            );
            var e = Elbow(false, hand, dir);
            Assert.True(e.Z < s.Z, $"margin {margin}: elbow {e} ahead of the shoulder {s}");
            Assert.True(e.X > s.X, $"margin {margin}: elbow {e} inside the shoulder {s}");
        }
    }

    [Fact]
    public void WristTerm_RaisesTheElbowForAHandPitchedDown()
    {
        var hand = Hand(false, new Vector3(0.2f, -0.3f, 0.4f));
        var fingers = Vector3.Normalize(new Vector3(0f, -0.94f, 0.342f));
        foreach (float margin in Margins)
        {
            var bodyOnly = Elbow(
                false,
                hand,
                Choose(false, hand, Vector3.Zero, Scout.Shapes, out _, margin: margin)
            );
            var withWrist = Elbow(
                false,
                hand,
                Choose(false, hand, fingers, Scout.Shapes, out _, margin: margin)
            );
            Assert.True(
                withWrist.Y > bodyOnly.Y + 0.01f,
                $"margin {margin}: elbow {withWrist} not above the body's choice {bodyOnly}"
            );
        }
    }

    [Fact]
    public void ShapeOnThePreferredElbow_PushesTheChoiceOff()
    {
        var hand = Hand(false, new Vector3(0.2f, -0.3f, 0.4f));
        var fingers = Forward;
        var free = Choose(false, hand, fingers, null, out _);
        var e = Elbow(false, hand, free);
        BodyShape[] block = [new(e - 0.1f * Up, e + 0.1f * Up, 0.06f, false)];
        var pushed = Choose(false, hand, fingers, block, out _);
        var s = Scout.Shoulder(false);
        float before = MathF.Max(
            BodyClearance.SegmentDepth(e, hand, block, 1),
            BodyClearance.SegmentDepth(s + 0.3f * (e - s), e, block, 1)
        );
        var e2 = Elbow(false, hand, pushed);
        float after = MathF.Max(
            BodyClearance.SegmentDepth(e2, hand, block, 1),
            BodyClearance.SegmentDepth(s + 0.3f * (e2 - s), e2, block, 1)
        );
        Assert.True(Deg(free, pushed) > 20f, $"moved only {Deg(free, pushed):0.0} deg");
        Assert.True(after < before, $"depth {after} not under {before}");
    }

    [Theory]
    [InlineData(0.2f, -0.3f, 0.4f, 0f, 0f, 1f)]
    [InlineData(0.2f, -0.6f, -0.25f, 0f, -0.8f, -0.6f)]
    [InlineData(0.2f, 0.6f, 0.15f, 0f, 1f, 0f)]
    [InlineData(-0.2f, -0.22f, 0.15f, -1f, 0f, 0.2f)]
    [InlineData(0.18f, 0.1f, -0.25f, -0.5f, -0.6f, -0.6f)]
    public void LeftArm_MirrorsTheRight(float x, float y, float z, float fx, float fy, float fz)
    {
        var fingers = Vector3.Normalize(new Vector3(fx, fy, fz));
        var at = new Vector3(x, y, z);
        foreach (float margin in Margins)
        {
            var right = Choose(
                false,
                Hand(false, at),
                fingers,
                Scout.Shapes,
                out float gapR,
                margin: margin
            );
            var left = Choose(
                true,
                Hand(true, at),
                Scout.Mirror(fingers, true),
                Scout.Shapes,
                out float gapL,
                margin: margin
            );
            TestUtil.Near(Scout.Mirror(right, true), left, 1e-4f);
            TestUtil.Near(gapR, gapL, 1e-4f);
        }
    }

    [Fact]
    public void SideGap_LargeInFront_NoneForAnArmAlongThePole()
    {
        var hand = Hand(false, new Vector3(0.2f, -0.3f, 0.4f));
        foreach (float margin in Margins)
        {
            Choose(false, hand, Forward, Scout.Shapes, out float front, margin: margin);
            Assert.True(front > 0.1f, $"margin {margin}: front gap {front}");
        }

        var s = Scout.Shoulder(false);
        var pole = BodyPole();
        var along = s + 0.45f * pole;
        var dir = Choose(false, along, pole, null, out float gap);
        Assert.True(gap < 1e-3f, $"gap {gap} along the pole");
        TestUtil.Near(1f, dir.Length(), 1e-4f);
    }

    [Fact]
    public void Target_DegenerateArm_IsZero()
    {
        var s = Scout.Shoulder(false);
        var dir = Choose(false, s, Forward, Scout.Shapes, out float gap);
        Assert.Equal(Vector3.Zero, dir);
        Assert.Equal(0f, gap);
    }

    [Fact]
    public void Step_NeverTurnsMoreThanMaxStep_AndReachesANearTarget()
    {
        var axis = Vector3.Normalize(new Vector3(0.2f, -1f, 0.3f));
        var a = Vector3.Normalize(Vector3.Cross(axis, Right));
        var b = Vector3.Cross(axis, a);
        const float MaxStep = 0.1f;
        for (int i = 0; i < 36; i++)
        {
            float t = i * MathF.PI / 18f;
            var target = MathF.Cos(t) * a + MathF.Sin(t) * b;
            var current = a;
            var result = ArmSwivel.Step(ref current, target, axis, MaxStep);
            Assert.Equal(result, current);
            float turned = Deg(a, result) * MathF.PI / 180f;
            Assert.True(turned <= MaxStep + 1e-4f, $"turned {turned} rad toward {t}");
            if (t <= MaxStep || t >= 2f * MathF.PI - MaxStep)
                TestUtil.Near(target, result, 1e-4f);
            else
                TestUtil.Near(MaxStep, turned, 1e-3f);
        }
    }

    [Fact]
    public void Step_FromNothing_TakesTheTarget()
    {
        var current = Vector3.Zero;
        var target = Right;
        ArmSwivel.Step(ref current, target, Up, 0.01f);
        Assert.Equal(target, current);
    }

    [Fact]
    public void HandSweptAcrossTheBodyPole_TurnsTheElbowAtMostOneStepATick()
    {
        // The arm passes along the body pole (down, out, back), where the body's preferred side reverses: the
        // follower turns the elbow round at its rate instead of flipping it.
        var s = Scout.Shoulder(false);
        var pole = BodyPole();
        var across = Vector3.Normalize(Vector3.Cross(pole, Right));
        const float Dt = 1f / 50f;
        float maxStep = ArmSwivel.MaxSwivelRate * Dt;
        var current = Vector3.Zero;
        Vector3 lastDir = default,
            lastArm = default;
        for (int i = 0; i <= 50; i++)
        {
            float t = i / 50f - 0.5f;
            var hand = s + 0.45f * Vector3.Normalize(pole + 0.6f * t * across);
            var arm = hand - s;
            var target = Choose(false, hand, Vector3.Normalize(arm), null, out _, current);
            ArmSwivel.Step(ref current, target, arm, maxStep);
            if (i > 0)
            {
                float turn = Deg(lastDir, current);
                float allowed = (maxStep * 180f / MathF.PI) + 2f * Deg(lastArm, arm) + 0.01f;
                Assert.True(turn <= allowed, $"tick {i}: {turn:0.00} deg against {allowed:0.00}");
            }
            lastDir = current;
            lastArm = arm;
        }
    }

    /// <summary>The wrist's bend is read off the hand's rest pose on its forearm (the driver's <c>JointAngles</c>),
    /// so a hand posed at rest reads its straight-wrist line along the forearm, whatever its grip (#199,
    /// arms-4).</summary>
    [Fact]
    public void WristLine_OfAHandAtRest_LiesAlongItsForearm()
    {
        var foreRot = Quaternion.Normalize(new Quaternion(0.2f, -0.5f, 0.3f, 0.8f));
        var rest = Quaternion.Normalize(new Quaternion(0.1f, 0.4f, -0.2f, 0.9f));
        var boneInGrip = Quaternion.Normalize(new Quaternion(-0.3f, 0.1f, 0.6f, 0.7f));
        var axis = new Vector3(0.02f, 0.21f, -0.01f);
        var hand = foreRot * rest;
        var grip = hand * Quaternion.Inverse(boneInGrip);
        TestUtil.Near(
            Vector3.Normalize(Vector3.Transform(axis, foreRot)),
            Vector3.Transform(ArmSwivel.WristLine(boneInGrip, rest, axis), grip)
        );
    }

    static float Deg(Vector3 a, Vector3 b)
    {
        float n = a.Length() * b.Length();
        return n < 1e-12f
            ? 0f
            : MathF.Acos(Math.Clamp(Vector3.Dot(a, b) / n, -1f, 1f)) * 180f / MathF.PI;
    }
}
