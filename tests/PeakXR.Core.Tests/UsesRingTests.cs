namespace PeakXR.Core.Tests;

public class UsesRingTests
{
    [Fact]
    public void Band_IsOpaque_ThroughBothRims()
    {
        Assert.Equal(1f, UsesRing.Texel(0.5f), 2);
        foreach (float u in new[] { UsesRing.RimShare, 1f - UsesRing.RimShare })
            Assert.True(UsesRing.Texel(u) > 0.99f, $"rim edge at {u}: alpha {UsesRing.Texel(u)}");
        foreach (float u in new[] { UsesRing.RimShare * 0.6f, 1f - UsesRing.RimShare * 0.6f })
            Assert.True(UsesRing.Texel(u) > 0.9f, $"rim at {u}: alpha {UsesRing.Texel(u)}");
    }

    [Fact]
    public void Edges_FadeOut_SoTheRingHasNoJaggedOutline()
    {
        Assert.True(UsesRing.Texel(0f) < 0.05f, $"inner edge alpha {UsesRing.Texel(0f)}");
        Assert.True(UsesRing.Texel(1f) < 0.05f, $"outer edge alpha {UsesRing.Texel(1f)}");
    }

    [Fact]
    public void Rims_AreEqualStrips_OnEitherSideOfTheBand()
    {
        Assert.True(UsesRing.Inner < UsesRing.BandInner);
        Assert.True(UsesRing.BandInner < UsesRing.BandOuter);
        Assert.True(UsesRing.BandOuter < 1f);
        Assert.Equal(UsesRing.BandInner - UsesRing.Inner, 1f - UsesRing.BandOuter, 5);
        Assert.Equal(
            UsesRing.RimShare * (1f - UsesRing.Inner),
            UsesRing.BandInner - UsesRing.Inner,
            5
        );
    }

    [Theory]
    [InlineData(0f, 1)]
    [InlineData(1f, UsesRing.Segments - 1)]
    [InlineData(0.5f, UsesRing.Segments / 2)]
    [InlineData(0.001f, 1)]
    [InlineData(0.999f, UsesRing.Segments - 1)]
    public void FillSegments_KeepAtLeastOneOnEachSide(float fraction, int expected) =>
        Assert.Equal(expected, UsesRing.FillSegments(fraction));

    [Theory]
    [InlineData(0f)]
    [InlineData(0.003f)]
    [InlineData(0.4f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void Turns_RunOnceRoundClockwise_SplitExactlyAtTheFraction(float fraction)
    {
        int k = UsesRing.FillSegments(fraction);
        Assert.Equal(0f, UsesRing.Turn(0, fraction), 5);
        Assert.Equal(fraction, UsesRing.Turn(k, fraction), 5);
        Assert.Equal(fraction, UsesRing.Turn(k + 1, fraction), 5);
        Assert.Equal(1f, UsesRing.Turn(UsesRing.Boundaries - 1, fraction), 5);
        for (int i = 1; i < UsesRing.Boundaries; i++)
            Assert.True(UsesRing.Turn(i, fraction) >= UsesRing.Turn(i - 1, fraction));
        Assert.True(UsesRing.IsFill(k, fraction));
        Assert.False(UsesRing.IsFill(k + 1, fraction));
    }

    [Fact]
    public void Empty_IsAWholeTrack_AndNothingFilled()
    {
        int k = UsesRing.FillSegments(0f);
        Assert.Equal(0f, UsesRing.Turn(k, 0f), 5);
        Assert.Equal(0f, UsesRing.Turn(k + 1, 0f), 5);
    }

    [Theory]
    [InlineData(true, false, 0.4f, 0.4f)]
    [InlineData(true, false, 0f, 0f)]
    [InlineData(true, false, 1.3f, 1f)]
    [InlineData(true, false, -0.2f, 0f)]
    [InlineData(true, true, 0.4f, -1f)]
    [InlineData(false, false, 0.4f, -1f)]
    public void Shown_FollowsTheHotbarFuelBar(
        bool hasEntry,
        bool hideFuel,
        float value,
        float expected
    ) => Assert.Equal(expected, UsesRing.Shown(hasEntry, hideFuel, value), 5);

    [Theory]
    [InlineData(-1f, 0.5f, true)]
    [InlineData(0.5f, -1f, true)]
    [InlineData(0.5f, 0.5005f, false)]
    [InlineData(0.5f, 0.51f, true)]
    [InlineData(0.001f, 0f, true)]
    public void Redraw_OnlyOnAVisibleChange(float shown, float now, bool expected) =>
        Assert.Equal(expected, UsesRing.NeedsRedraw(shown, now));
}
