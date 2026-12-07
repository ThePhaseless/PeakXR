namespace PeakXR.Core.Tests;

/// <summary>Eye gaze in the head's frame, the receiver's cone clamp, the pupil sign convention and the blink hold (#303).</summary>
public class EyeGazeTests
{
    static readonly float Rim = MathF.Sin(EyeGaze.MaxDegrees * UnityQuat.Deg2Rad);

    [Fact]
    public void TryHeadLocal_GivesTheGazeInTheHeadsFrame_XRightYUp()
    {
        var head = UnityQuat.Euler(0f, 30f, 0f);
        var gaze = UnityQuat.Mul(head, UnityQuat.Euler(-10f, 20f, 0f)); // up 10, right 20
        Assert.True(EyeGaze.TryHeadLocal(head, gaze, out var g));
        float c10 = MathF.Cos(10f * UnityQuat.Deg2Rad);
        TestUtil.Near(c10 * MathF.Sin(20f * UnityQuat.Deg2Rad), g.X, 1e-3f);
        TestUtil.Near(MathF.Sin(10f * UnityQuat.Deg2Rad), g.Y, 1e-3f);
    }

    [Fact]
    public void TryHeadLocal_LookingWhereTheHeadLooks_IsZero()
    {
        var head = UnityQuat.Euler(15f, -70f, 5f);
        Assert.True(EyeGaze.TryHeadLocal(head, head, out var g));
        Assert.True(g.Length() < 1e-4f, $"got {g}");
    }

    [Fact]
    public void TryHeadLocal_FarOffToTheSide_ClampsToTheCone()
    {
        var head = UnityQuat.Euler(0f, 10f, 0f);
        Assert.True(
            EyeGaze.TryHeadLocal(head, UnityQuat.Mul(head, UnityQuat.Euler(0f, 60f, 0f)), out var g)
        );
        TestUtil.Near(Rim, g.Length(), 1e-4f);
        Assert.True(g.X > 0f);
        TestUtil.Near(0f, g.Y, 1e-4f);
    }

    [Fact]
    public void TryHeadLocal_BehindTheHead_LandsOnTheRim()
    {
        var head = Quaternion.Identity;
        Assert.True(EyeGaze.TryHeadLocal(head, UnityQuat.Euler(0f, -150f, 0f), out var g));
        TestUtil.Near(Rim, g.Length(), 1e-4f);
        Assert.True(g.X < 0f);
    }

    [Fact]
    public void TryHeadLocal_RejectsZeroAndNaNRotations()
    {
        var nan = new Quaternion(float.NaN, 0f, 0f, 1f);
        Assert.False(EyeGaze.TryHeadLocal(Quaternion.Identity, default, out _));
        Assert.False(EyeGaze.TryHeadLocal(default, Quaternion.Identity, out _));
        Assert.False(EyeGaze.TryHeadLocal(Quaternion.Identity, nan, out _));
        Assert.False(EyeGaze.TryHeadLocal(nan, Quaternion.Identity, out _));
        var inf = new Quaternion(float.PositiveInfinity, 0f, 0f, 1f);
        Assert.False(EyeGaze.TryHeadLocal(Quaternion.Identity, inf, out _));
    }

    [Fact]
    public void PupilTarget_FollowsPlayerEyeLooksSigns()
    {
        // PlayerEyeLook.cs:89-93: x = +XMax * right, y = -YMax * up.
        var t = EyeGaze.PupilTarget(new Vector2(0.3f, 0.2f), 2f, 1f);
        TestUtil.Near(0.6f, t.X, 1e-5f);
        TestUtil.Near(-0.2f, t.Y, 1e-5f);
    }

    [Theory]
    [InlineData(float.NaN, 0f)]
    [InlineData(0f, float.PositiveInfinity)]
    [InlineData(5f, -5f)]
    [InlineData(-5f, 0f)]
    [InlineData(0f, 5f)]
    public void Clamp_KeepsAnyInputFiniteAndInsideTheCone(float x, float y)
    {
        var g = EyeGaze.Clamp(new Vector2(x, y));
        Assert.True(float.IsFinite(g.X) && float.IsFinite(g.Y), $"got {g}");
        Assert.True(g.Length() <= Rim + 1e-5f, $"got {g}");
    }

    [Fact]
    public void Clamp_LeavesAGazeInsideTheConeAlone()
    {
        var g = new Vector2(0.3f, -0.2f);
        Assert.Equal(g, EyeGaze.Clamp(g));
    }

    [Fact]
    public void PupilTarget_ClampsFirst()
    {
        var t = EyeGaze.PupilTarget(new Vector2(5f, 0f), 1f, 1f);
        TestUtil.Near(Rim, t.X, 1e-5f);
    }

    [Fact]
    public void GazeHold_IsEmptyBeforeTheFirstSet()
    {
        var h = default(GazeHold);
        Assert.False(h.TryGet(0.0, out var g));
        Assert.Equal(Vector2.Zero, g);
    }

    [Fact]
    public void GazeHold_IsFreshForHoldSeconds_ThenStale()
    {
        var h = default(GazeHold);
        var v = new Vector2(0.1f, -0.2f);
        h.Set(v, 1.0);
        Assert.True(h.TryGet(1.0, out var g));
        Assert.Equal(v, g);
        Assert.True(h.TryGet(1.0 + EyeGaze.HoldSeconds, out g));
        Assert.Equal(v, g);
        Assert.False(h.TryGet(1.0 + EyeGaze.HoldSeconds + 0.001, out _));
    }

    [Fact]
    public void GazeHold_ANewSetRefreshesTheTime()
    {
        var h = default(GazeHold);
        h.Set(new Vector2(0.1f, 0f), 1.0);
        h.Set(new Vector2(0f, 0.2f), 1.4);
        Assert.True(h.TryGet(1.8, out var g));
        Assert.Equal(new Vector2(0f, 0.2f), g);
    }
}
