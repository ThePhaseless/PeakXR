namespace PeakXR.Core.Tests;

public class TwistKnobTests
{
    static readonly Vector3 Axis = new(0, 0, 1);

    [Fact]
    public void TwistAngle_RollAboutAxis_IsSignedDegrees()
    {
        var from = Quaternion.Identity;
        var to = Quaternion.CreateFromAxisAngle(Axis, 20f * UnityQuat.Deg2Rad);
        TestUtil.Near(20f, TwistKnob.TwistAngle(from, to, Axis), 1e-3f);
        TestUtil.Near(-20f, TwistKnob.TwistAngle(to, from, Axis), 1e-3f);
    }

    [Fact]
    public void TwistAngle_IgnoresSwingAboutOtherAxes()
    {
        var from = Quaternion.Identity;
        var to = Quaternion.CreateFromAxisAngle(new Vector3(1, 0, 0), 40f * UnityQuat.Deg2Rad);
        TestUtil.Near(0f, TwistKnob.TwistAngle(from, to, Axis), 1e-3f);
    }

    [Fact]
    public void TwistAngle_UsesTheAxisInTheStartFrame()
    {
        // Hand pointing along +X (yawed 90), rolling about its own forward.
        var from = Quaternion.CreateFromAxisAngle(new Vector3(0, 1, 0), MathF.PI / 2f);
        var roll = Quaternion.CreateFromAxisAngle(Axis, 15f * UnityQuat.Deg2Rad);
        var to = UnityQuat.Mul(from, roll);
        TestUtil.Near(15f, TwistKnob.TwistAngle(from, to, Axis), 1e-3f);
    }

    [Fact]
    public void Steps_EmittedPerStepAngle_BothWays()
    {
        var k = new TwistKnob { StepDegrees = 30f };
        Assert.Equal(0, k.Update(20f, 0.1f));
        Assert.Equal(1, k.Update(20f, 0.1f));
        Assert.Equal(0, k.Update(-15f, 0.1f));
        Assert.Equal(-1, k.Update(-30f, 0.1f));
    }

    [Fact]
    public void FastTurn_EmitsSeveralSteps()
    {
        var k = new TwistKnob { StepDegrees = 30f };
        Assert.Equal(3, k.Update(95f, 0.1f));
    }

    [Fact]
    public void Direction_FollowsSustainedTwistRate()
    {
        var k = new TwistKnob { HoldRate = 90f };
        k.Update(1f, 0.1f);
        Assert.Equal(0, k.Direction);
        for (int i = 0; i < 10; i++)
            k.Update(-20f, 0.1f);
        Assert.Equal(-1, k.Direction);
        for (int i = 0; i < 20; i++)
            k.Update(0f, 0.1f);
        Assert.Equal(0, k.Direction);
    }

    [Fact]
    public void Reset_ClearsPartialStep()
    {
        var k = new TwistKnob { StepDegrees = 30f };
        k.Update(25f, 0.1f);
        k.Reset();
        Assert.Equal(0, k.Update(10f, 0.1f));
    }
}

public class TwistKnobHandTests
{
    static readonly Vector3 Forward = Vector3.UnitZ;

    [Fact]
    public void WristTwist_TheMirroredMotionInTheLeftHand_TurnsTheKnobTheSameWay()
    {
        // The same wrist turn in either hand (#254): in the left hand it is the mirror image, a turn the other way
        // about the hand's forward axis.
        var start = Quaternion.Identity;
        var right = Quaternion.CreateFromAxisAngle(Forward, 30f * MathF.PI / 180f);
        var left = Quaternion.CreateFromAxisAngle(Forward, -30f * MathF.PI / 180f);
        float r = TwistKnob.WristTwist(start, right, Forward, left: false);
        float l = TwistKnob.WristTwist(start, left, Forward, left: true);
        Assert.Equal(30f, r, 0.01f);
        Assert.Equal(r, l, 0.01f);
    }
}

public class TwistKnobMirrorTests
{
    [Theory]
    [InlineData(30f)]
    [InlineData(-45f)]
    public void TheLeftHandsMirrorImage_OfARightTwist_ReadsTheSame(float degrees)
    {
        // The left wrist's motion is the right one's mirror image (GripMath.MirrorX, the same mirror the left hold
        // uses), whatever sign the self-test's scripted hand gives it: the knob must read the same value (#254).
        var p = Vector3.Zero;
        var start = UnityQuat.Euler(10f, 20f, 5f);
        var right = UnityQuat.Mul(
            start,
            Quaternion.CreateFromAxisAngle(GripFrame.Fingers, degrees * MathF.PI / 180f)
        );
        var leftStart = start;
        var left = right;
        GripMath.MirrorX(ref p, ref leftStart);
        GripMath.MirrorX(ref p, ref left);
        float r = TwistKnob.WristTwist(start, right, GripFrame.Fingers, left: false);
        float l = TwistKnob.WristTwist(leftStart, left, GripFrame.Fingers, left: true);
        Assert.Equal(degrees, r, 0.05f);
        Assert.Equal(r, l, 0.05f);
    }
}
