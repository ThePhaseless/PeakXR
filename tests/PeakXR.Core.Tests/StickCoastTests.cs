namespace PeakXR.Core.Tests;

public class StickCoastTests
{
    const float Dt = 1f / 50f;

    static void Run(StickCoast c, float stick, float speed, float seconds)
    {
        int ticks = (int)MathF.Round(seconds / Dt);
        for (int i = 0; i < ticks; i++)
            c.Update(stick, speed, Dt);
    }

    static StickCoast Walked()
    {
        var c = new StickCoast();
        Run(c, 0.5f, 2f, 0.2f);
        return c;
    }

    [Fact]
    public void HeldStick_Walks_AndReleaseCoasts()
    {
        var c = Walked();
        Assert.True(c.Walking);
        Assert.False(c.Coasting);
        Assert.True(c.Active);

        c.Update(0f, 1f, Dt);
        Assert.True(c.Coasting);
        Assert.False(c.Walking);
        Assert.True(c.Active);
    }

    [Fact]
    public void TheCoast_EndsAfterStillSeconds()
    {
        var c = Walked();
        Run(c, 0f, 0.02f, 0.28f);
        Assert.True(c.Coasting);
        Run(c, 0f, 0.02f, 0.04f);
        Assert.False(c.Coasting);
        Assert.False(c.Active);
    }

    [Fact]
    public void TheCoast_EndsByMaxCoastSeconds()
    {
        var c = Walked();
        Run(c, 0f, 1f, 0.9f);
        Assert.True(c.Coasting);
        Run(c, 0f, 1f, 0.12f);
        Assert.False(c.Coasting);
    }

    [Fact]
    public void AStickUnderWalkMove_NeitherWalksNorStartsACoast()
    {
        var c = new StickCoast();
        Run(c, 0.08f, 1f, 0.5f);
        Assert.False(c.Walking);
        Assert.False(c.Coasting);
    }

    [Fact]
    public void AReturnToTheStick_EndsTheCoastAtOnce()
    {
        var c = Walked();
        Run(c, 0f, 0.02f, 0.2f);
        Assert.True(c.Coasting);

        c.Update(0.5f, 2f, Dt);
        Assert.True(c.Walking);
        Assert.False(c.Coasting);

        // The next release coasts afresh: the earlier still time is gone.
        Run(c, 0f, 0.02f, 0.2f);
        Assert.True(c.Coasting);
    }

    [Fact]
    public void Reset_ClearsAll()
    {
        var c = Walked();
        c.Update(0f, 1f, Dt);
        c.Reset();
        Assert.False(c.Walking);
        Assert.False(c.Coasting);
        Assert.False(c.Active);

        // No coast starts from a walk the reset cleared.
        c.Update(0f, 1f, Dt);
        Assert.False(c.Coasting);
    }

    [Fact]
    public void NonFiniteInputs_ReadAsZero()
    {
        var c = Walked();
        c.Update(float.NaN, float.NaN, Dt);
        Assert.False(c.Walking);
        Assert.True(c.Coasting);

        // A NaN speed reads as still; a NaN dt adds no time.
        Run(c, 0f, float.NaN, 0.32f);
        Assert.False(c.Coasting);

        c = Walked();
        for (int i = 0; i < 100; i++)
            c.Update(0f, 1f, float.PositiveInfinity);
        Assert.True(c.Coasting);
    }

    [Theory]
    [InlineData(true, false, true, true, false, false, false, null)]
    [InlineData(false, false, true, true, false, false, false, "stick idle")]
    [InlineData(true, true, true, true, false, false, false, "stance walk")]
    [InlineData(true, false, false, true, false, false, false, "not upright")]
    [InlineData(true, false, true, false, false, false, false, "airborne")]
    [InlineData(true, false, true, true, true, false, false, "carried")]
    [InlineData(true, false, true, true, false, true, false, "outside")]
    [InlineData(true, false, true, true, false, false, true, "slide or ground")]
    [InlineData(true, false, false, false, false, false, false, "not upright")]
    [InlineData(false, false, true, true, false, false, true, "stick idle")]
    [InlineData(true, false, true, true, true, false, true, "carried")]
    public void TheGate_NamesTheFirstClosedTerm(
        bool stickActive,
        bool stanceWalking,
        bool upright,
        bool grounded,
        bool carried,
        bool pivotHeldOff,
        bool slideOrGround,
        string expected
    ) =>
        Assert.Equal(
            expected,
            StickShareGate.Why(
                stickActive,
                stanceWalking,
                upright,
                grounded,
                carried,
                pivotHeldOff,
                slideOrGround
            )
        );
}
