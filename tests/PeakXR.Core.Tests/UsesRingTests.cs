namespace PeakXR.Core.Tests;

public class UsesRingTests
{
    [Fact]
    public void Band_IsOpaqueWhite_BetweenDarkOpaqueRims()
    {
        UsesRing.Texel(0.5f, out float value, out float alpha);
        Assert.Equal(1f, value, 2);
        Assert.Equal(1f, alpha, 2);
        foreach (float u in new[] { UsesRing.RimShare * 0.6f, 1f - UsesRing.RimShare * 0.6f })
        {
            UsesRing.Texel(u, out value, out alpha);
            Assert.True(value < 0.15f, $"rim at {u}: value {value}");
            Assert.True(alpha > 0.9f, $"rim at {u}: alpha {alpha}");
        }
    }

    [Fact]
    public void Edges_FadeOut_SoTheRingHasNoJaggedOutline()
    {
        UsesRing.Texel(0f, out _, out float inner);
        UsesRing.Texel(1f, out _, out float outer);
        Assert.True(inner < 0.05f, $"inner edge alpha {inner}");
        Assert.True(outer < 0.05f, $"outer edge alpha {outer}");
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
    [InlineData(-1f, false)]
    [InlineData(0f, true)]
    [InlineData(0.4f, true)]
    [InlineData(1f, false)]
    public void HeldRing_ShowsEmptyAndPartial_NotNothingOrFull(float fraction, bool expected) =>
        Assert.Equal(expected, UsesRing.ShowHeld(fraction));

    [Theory]
    [InlineData(-1f, 0.5f, true)]
    [InlineData(0.5f, -1f, true)]
    [InlineData(0.5f, 0.5005f, false)]
    [InlineData(0.5f, 0.51f, true)]
    [InlineData(0.001f, 0f, true)]
    public void Redraw_OnlyOnAVisibleChange(float shown, float now, bool expected) =>
        Assert.Equal(expected, UsesRing.NeedsRedraw(shown, now));
}
