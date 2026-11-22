namespace PeakXR.Core.Tests;

public class ArmPoseJudgeTests
{
    static readonly Vector3 Shoulder = Vector3.Zero;
    static readonly Vector3 Hand = new(0f, 0f, 0.5f);

    [Fact]
    public void BendSide_ElbowTowardTheHint_IsPositive()
    {
        var elbow = new Vector3(0f, -0.15f, 0.25f);
        var hint = new Vector3(0f, -0.5f, 0.25f);
        float side = ArmPoseJudge.BendSide(
            Shoulder,
            elbow,
            Hand,
            hint,
            out float bend,
            out float pole
        );
        TestUtil.Near(1f, side, 1e-4f);
        TestUtil.Near(0.15f, bend, 1e-4f);
        TestUtil.Near(1f, pole, 1e-4f);
        Assert.True(ArmPoseJudge.BendSideJudged(bend, pole));
    }

    [Fact]
    public void BendSide_ElbowAwayFromTheHint_IsNegative()
    {
        var elbow = new Vector3(0f, 0.15f, 0.25f);
        var hint = new Vector3(0f, -0.5f, 0.25f);
        Assert.True(ArmPoseJudge.BendSide(Shoulder, elbow, Hand, hint, out _, out _) < -0.99f);
    }

    [Fact]
    public void BendSide_StraightArmOrHintAlongTheArm_IsNotJudged()
    {
        var hint = new Vector3(0f, -0.5f, 0.25f);
        ArmPoseJudge.BendSide(
            Shoulder,
            new Vector3(0f, -0.01f, 0.25f),
            Hand,
            hint,
            out float bend,
            out float pole
        );
        Assert.False(ArmPoseJudge.BendSideJudged(bend, pole));
        // The hint nearly on the shoulder-hand line: StableHint holds history there, so the side means nothing.
        ArmPoseJudge.BendSide(
            Shoulder,
            new Vector3(0f, -0.15f, 0.25f),
            Hand,
            new Vector3(0f, -0.05f, 0.75f),
            out bend,
            out pole
        );
        Assert.True(pole < ArmMath.FreeSin);
        Assert.False(ArmPoseJudge.BendSideJudged(bend, pole));
    }

    [Fact]
    public void FlipExcess_ElbowFlippedUnderAStillHand_IsOverTheLimit()
    {
        var down = new Vector3(0f, -0.15f, 0.25f);
        var up = new Vector3(0f, 0.15f, 0.25f);
        float excess = ArmPoseJudge.FlipExcess(Shoulder, down, Hand, Shoulder, up, Hand);
        TestUtil.Near(180f, excess, 0.1f);
        Assert.True(excess > ArmPoseJudge.MaxFlipDegrees);
    }

    [Fact]
    public void FlipExcess_ArmTurnedAsAWhole_IsExcused()
    {
        // The whole arm raised 15 degrees about the shoulder: the bend direction turns with it.
        var elbow = new Vector3(0f, -0.15f, 0.25f);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 15f * MathF.PI / 180f);
        float excess = ArmPoseJudge.FlipExcess(
            Shoulder,
            elbow,
            Hand,
            Shoulder,
            Vector3.Transform(elbow, turn),
            Vector3.Transform(Hand, turn)
        );
        Assert.True(excess <= 0f);
    }

    [Fact]
    public void FlipExcess_AStraightArm_IsNotJudged()
    {
        var straight = new Vector3(0f, -0.005f, 0.25f);
        var up = new Vector3(0f, 0.15f, 0.25f);
        Assert.Equal(0f, ArmPoseJudge.FlipExcess(Shoulder, straight, Hand, Shoulder, up, Hand));
    }

    [Fact]
    public void SwingDegrees_LeavesTheTwistOut()
    {
        float deg = MathF.PI / 180f;
        var swing = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 40f * deg);
        var twist = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 80f * deg);
        TestUtil.Near(
            40f,
            ArmPoseJudge.SwingDegrees(Quaternion.Multiply(swing, twist), Vector3.UnitY),
            0.05f
        );
        TestUtil.Near(0f, ArmPoseJudge.SwingDegrees(twist, Vector3.UnitY), 0.05f);
    }

    [Fact]
    public void HandReached_OnTheTargetInsideTheReach()
    {
        var target = new Vector3(0f, 0f, 0.5f);
        Assert.True(
            ArmPoseJudge.HandReached(
                Shoulder,
                new Vector3(0f, 0.03f, 0.5f),
                target,
                0.9f,
                out float gap,
                out _,
                out bool clamped
            )
        );
        TestUtil.Near(0.03f, gap, 1e-4f);
        Assert.False(clamped);
        Assert.False(
            ArmPoseJudge.HandReached(
                Shoulder,
                new Vector3(0f, 0.1f, 0.5f),
                target,
                0.9f,
                out _,
                out _,
                out _
            )
        );
    }

    [Fact]
    public void HandReached_PastTheReach_ACleanClampPasses()
    {
        var target = new Vector3(0f, 0f, 1.2f);
        // On the line to the target, at the reach: a clean clamp.
        Assert.True(
            ArmPoseJudge.HandReached(
                Shoulder,
                new Vector3(0f, 0f, 0.9f),
                target,
                0.9f,
                out _,
                out _,
                out bool clamped
            )
        );
        Assert.True(clamped);
        // Short of the reach, or off the line: not clean.
        Assert.False(
            ArmPoseJudge.HandReached(
                Shoulder,
                new Vector3(0f, 0f, 0.6f),
                target,
                0.9f,
                out _,
                out _,
                out _
            )
        );
        Assert.False(
            ArmPoseJudge.HandReached(
                Shoulder,
                new Vector3(0f, 0.6f, 0.67f),
                target,
                0.9f,
                out _,
                out float off,
                out _
            )
        );
        Assert.True(off > ArmPoseJudge.MaxOffLineDegrees);
    }

    [Fact]
    public void CapsuleDepth_SegmentThroughTheCapsule_IsTheRadiusAtTheAxis()
    {
        var c0 = new Vector3(0f, 0f, 0f);
        var c1 = new Vector3(0f, 1f, 0f);
        // Crosses the axis: as deep as the radius.
        TestUtil.Near(
            0.2f,
            ArmPoseJudge.CapsuleDepth(
                new Vector3(-1f, 0.5f, 0f),
                new Vector3(1f, 0.5f, 0f),
                c0,
                c1,
                0.2f
            ),
            1e-4f
        );
        // Passes 0.15 m beside it: 0.05 m inside.
        TestUtil.Near(
            0.05f,
            ArmPoseJudge.CapsuleDepth(
                new Vector3(-1f, 0.5f, 0.15f),
                new Vector3(1f, 0.5f, 0.15f),
                c0,
                c1,
                0.2f
            ),
            1e-4f
        );
        // Clear of it: negative, the gap.
        TestUtil.Near(
            -0.3f,
            ArmPoseJudge.CapsuleDepth(
                new Vector3(-1f, 1.5f, 0f),
                new Vector3(1f, 1.5f, 0f),
                c0,
                c1,
                0.2f
            ),
            1e-4f
        );
    }

    [Fact]
    public void CapsuleDepth_ASphereAndParallelSegments()
    {
        var c = new Vector3(0f, 1f, 0f);
        // A zero-length capsule is a sphere; the segment ends 0.1 m from its centre.
        TestUtil.Near(
            0.1f,
            ArmPoseJudge.CapsuleDepth(
                new Vector3(0f, 1f, 1f),
                new Vector3(0f, 1f, 0.1f),
                c,
                c,
                0.2f
            ),
            1e-4f
        );
        // Parallel to the axis, 0.3 m away.
        TestUtil.Near(
            -0.1f,
            ArmPoseJudge.CapsuleDepth(
                new Vector3(0.3f, 0f, 0f),
                new Vector3(0.3f, 2f, 0f),
                Vector3.Zero,
                c,
                0.2f
            ),
            1e-4f
        );
    }

    [Fact]
    public void MirrorError_MirroredPointsAgree_AndAShiftShows()
    {
        var origin = new Vector3(1f, 2f, 3f);
        var right = Vector3.UnitX;
        var l = origin + new Vector3(-0.3f, -0.2f, 0.1f);
        var r = origin + new Vector3(0.3f, -0.2f, 0.1f);
        TestUtil.Near(0f, ArmPoseJudge.MirrorError(l, r, origin, right), 1e-5f);
        TestUtil.Near(
            0.1f,
            ArmPoseJudge.MirrorError(l + new Vector3(0f, 0.1f, 0f), r, origin, right),
            1e-5f
        );
        // A shift along the mirror axis counts too: the left elbow further out than the right.
        TestUtil.Near(
            0.05f,
            ArmPoseJudge.MirrorError(l - new Vector3(0.05f, 0f, 0f), r, origin, right),
            1e-5f
        );
    }
}
