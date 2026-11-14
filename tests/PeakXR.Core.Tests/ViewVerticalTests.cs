namespace PeakXR.Core.Tests;

public class ViewVerticalTests
{
    [Fact]
    public void Airborne_KeepsTheViewsRate() =>
        Assert.Equal(20f, RigMath.ViewVerticalRate(20f, false, false));

    [Fact]
    public void Grounded_CapsItAsBefore() =>
        Assert.Equal(RigMath.GroundedVerticalRate, RigMath.ViewVerticalRate(20f, true, false));

    [Fact]
    public void FollowWalk_HoldsTheViewsHeight() =>
        Assert.Equal(RigMath.FollowVerticalRate, RigMath.ViewVerticalRate(20f, true, true));

    [Fact]
    public void AfterAWalk_TheRateEasesUp()
    {
        // Run 20, vr.45 t183.74-184.05: the ground follow switched from 0.5/s to 5/s as the walk ended, 0.047 m in 0.3 s.
        Assert.Equal(RigMath.FollowVerticalRate, RigMath.ViewVerticalRate(20f, true, false, 0f), 3);
        float half = RigMath.ViewVerticalRate(20f, true, false, RigMath.WalkEaseSeconds / 2f);
        Assert.True(half > RigMath.FollowVerticalRate && half < RigMath.GroundedVerticalRate);
        Assert.Equal(
            RigMath.GroundedVerticalRate,
            RigMath.ViewVerticalRate(20f, true, false, RigMath.WalkEaseSeconds),
            3
        );
        Assert.Equal(20f, RigMath.ViewVerticalRate(20f, false, false, 0f));
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void ViewVerticalRate_HalfPerSecond_WhileTheWalkOrThePivotMovesTheFeet_ThenEasesBackOverASecond(
        float hz
    )
    {
        // D§2.2: PeakXR moves the feet under a still head while the stance walk walks or a pivot piece landed in the
        // last 0.1 s; the view's height holds at 0.5/s then, and eases back to 5/s over 1 s after.
        Assert.True(RigMath.MovesTheFeet(true, float.PositiveInfinity));
        Assert.True(RigMath.MovesTheFeet(false, 0.05f));
        Assert.False(RigMath.MovesTheFeet(false, RigMath.PieceSeconds));
        float dt = 1f / hz;
        float since = float.PositiveInfinity;
        float rate = 0f;
        // A pivot turn: a piece every physics step for 0.5 s, then none.
        for (
            float t = 0f;
            t < 0.5f + RigMath.PieceSeconds + RigMath.WalkEaseSeconds + 0.1f;
            t += dt
        )
        {
            float sincePiece = t < 0.5f ? 0f : t - 0.5f;
            bool moves = RigMath.MovesTheFeet(false, sincePiece);
            since = moves ? 0f : since + dt;
            rate = RigMath.ViewVerticalRate(20f, true, moves, since);
            if (t < 0.5f + RigMath.PieceSeconds - dt / 2f)
                Assert.Equal(RigMath.FollowVerticalRate, rate, 3);
            else if (since > dt / 2f && since < RigMath.WalkEaseSeconds - dt / 2f)
                Assert.InRange(rate, RigMath.FollowVerticalRate, RigMath.GroundedVerticalRate);
        }
        Assert.Equal(RigMath.GroundedVerticalRate, rate, 3);
    }

    /// <summary>The eye anchor's height through <see cref="RigMath.Follow"/> at 25 Hz (run 39's 40 ms frames) under a
    /// hip bobbing 3 cm at 2 Hz for a second, as a room-scale follow walks the body under a still head.</summary>
    static float Bob(float verticalRate)
    {
        var anchor = new Vector3(0f, 1.6f, 0f);
        float min = anchor.Y,
            max = anchor.Y;
        for (float t = 0f; t < 1.2f; t += 0.04f)
        {
            var goal = new Vector3(0f, 1.6f - 0.03f * MathF.Abs(MathF.Sin(t * 2f * MathF.PI)), 0f);
            anchor = RigMath.Follow(anchor, goal, 0.04f, 20f, verticalRate, 1f);
            min = MathF.Min(min, anchor.Y);
            max = MathF.Max(max, anchor.Y);
        }
        return max - min;
    }

    [Fact]
    public void FollowWalkBob_DoesNotReachTheView()
    {
        // Run 39 far lean: the view range grew 0.006 -> 0.051 m over f12861-f12871 while x/z of the origin stayed
        // put to the millimetre: it moved vertically, with the walk (input 0.9 -> 0) and its settle.
        Assert.True(Bob(RigMath.GroundedVerticalRate) > 0.015f, "the grounded rate passes the bob");
        float held = Bob(RigMath.ViewVerticalRate(20f, true, true));
        Assert.True(held < 0.01f, $"view bobbed {held:0.000} m");
    }
}
