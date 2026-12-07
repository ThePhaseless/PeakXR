namespace PeakXR.Core.Tests;

public class UsesRingTests
{
    static float Alpha(float u)
    {
        UsesRing.Texel(u, out _, out float alpha);
        return alpha;
    }

    static float Value(float u)
    {
        UsesRing.Texel(u, out float value, out _);
        return value;
    }

    [Fact]
    public void Band_IsOpaque_ThroughBothRims()
    {
        Assert.Equal(1f, Alpha(0.5f), 2);
        foreach (float u in new[] { UsesRing.RimShare, 1f - UsesRing.RimShare })
            Assert.True(Alpha(u) > 0.99f, $"rim edge at {u}: alpha {Alpha(u)}");
        foreach (float u in new[] { UsesRing.RimShare * 0.6f, 1f - UsesRing.RimShare * 0.6f })
            Assert.True(Alpha(u) > 0.9f, $"rim at {u}: alpha {Alpha(u)}");
    }

    [Fact]
    public void Edges_FadeOut_SoTheRingHasNoJaggedOutline()
    {
        Assert.True(Alpha(0f) < 0.05f, $"inner edge alpha {Alpha(0f)}");
        Assert.True(Alpha(1f) < 0.05f, $"outer edge alpha {Alpha(1f)}");
    }

    [Fact]
    public void Edges_AreDark_SoAPaleGameRimReadsOnSnowAndSand()
    {
        // The game's fuel bar outline and track are pale; a dark edge on both sides is what stands off bright ground
        // (WCAG 1.4.11 asks 3:1 for a UI part against what it sits on).
        foreach (float u in new[] { UsesRing.Halo * 0.5f, 1f - UsesRing.Halo * 0.5f })
        {
            Assert.True(Alpha(u) > 0.5f, $"halo at {u}: alpha {Alpha(u)}");
            float v = Value(u);
            float ratio = Contrast.Ratio(Contrast.Luminance(new(v, v, v)), 1f);
            Assert.True(ratio >= 3f, $"halo at {u}: {ratio:0.0}:1 against white");
        }
    }

    [Fact]
    public void GameColours_ShowFullStrength_InsideTheHalo()
    {
        foreach (
            float u in new[]
            {
                (UsesRing.Halo + UsesRing.RimShare) * 0.5f,
                0.5f,
                1f - (UsesRing.Halo + UsesRing.RimShare) * 0.5f,
            }
        )
            Assert.True(Value(u) > 0.95f, $"at {u}: value {Value(u)}");
        Assert.True(UsesRing.Halo < UsesRing.RimShare);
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

    /// <summary>No chord of the inner edge, at any value, passes nearer the centre than the hole.</summary>
    [Fact]
    public void Hole_IsInsideEveryInnerChord()
    {
        float r = 0.5f * UsesRing.Inner;
        float nearest = 1f;
        for (int f = 0; f <= 1000; f++)
        for (int i = 0; i < UsesRing.Boundaries - 1; i++)
        {
            float a = UsesRing.Turn(i, f / 1000f) * 2f * MathF.PI;
            float b = UsesRing.Turn(i + 1, f / 1000f) * 2f * MathF.PI;
            nearest = MathF.Min(nearest, r * MathF.Cos((b - a) * 0.5f));
        }
        Assert.True(
            UsesRing.Hole(1f) <= nearest + 1e-6f,
            $"hole {UsesRing.Hole(1f)}, nearest {nearest}"
        );
        Assert.True(
            UsesRing.Hole(1f) > nearest - 0.002f,
            $"hole {UsesRing.Hole(1f)}, nearest {nearest}"
        );
        Assert.Equal(0.9f * UsesRing.Hole(1f), UsesRing.Hole(0.9f), 5);
    }
}
