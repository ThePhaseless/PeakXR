namespace PeakXR.Core.Tests;

public class ForeGripTests
{
    [Theory]
    [InlineData("AntiZooka", 0.25f, 0.60f, 0.46f)]
    [InlineData("RescueHook", 0.24f, 0.50f, 0.43f)]
    [InlineData("RescueHook_Infinite(Clone)", 0.24f, 0.50f, 0.43f)]
    [InlineData("RopeShooter", 0.12f, 0.40f, 1.05f)]
    [InlineData("ChainShooter(Clone)", 0.18f, 0.48f, 0.54f)]
    [InlineData("HealingDart Variant", 0.16f, 0.71f, 0.81f)]
    public void TryGet_FindsTheLauncher_ByPrefabOrCloneName(
        string name,
        float near,
        float far,
        float muzzle
    )
    {
        Assert.True(ForeGrip.TryGet(name, out var grip));
        Assert.Equal(near, grip.AheadNear);
        Assert.Equal(far, grip.AheadFar);
        Assert.Equal(muzzle, grip.MuzzleZ);
    }

    [Fact]
    public void TryGet_RopeShooterAnti_HasNoRecordedMuzzle()
    {
        Assert.True(ForeGrip.TryGet("RopeShooterAnti", out var grip));
        Assert.True(float.IsNaN(grip.MuzzleZ));
        foreach (var name in ForeGrip.Items)
        {
            Assert.True(ForeGrip.TryGet(name, out var g));
            Assert.Equal(name == "RopeShooterAnti", float.IsNaN(g.MuzzleZ));
            Assert.True(g.AheadFar - g.AheadNear >= TwoHandPose.LineMinLength, name);
        }
    }

    [Theory]
    [InlineData("Piton")]
    [InlineData("Glizzy")]
    [InlineData(null)]
    public void TryGet_MissesItemsThatAreNotLaunchers(string name) =>
        Assert.False(ForeGrip.TryGet(name, out _));

    [Fact]
    public void Range_IsTheAheadSpanFromTheFist_WhenNothingClips()
    {
        Assert.True(ForeGrip.Range(0.1f, 0f, 0.12f, 0.40f, 1.05f, -1f, 2f, out var lo, out var hi));
        TestUtil.Near(0.22f, lo);
        TestUtil.Near(0.50f, hi);
    }

    [Fact]
    public void Range_AntiZookaSlide_MovesTheSpanBackByTheSlide()
    {
        ForeGrip.TryGet("AntiZooka", out var g);
        const float slide = 1.17f; // gate 3(b) default
        Assert.True(
            ForeGrip.Range(
                0f,
                slide,
                g.AheadNear,
                g.AheadFar,
                g.MuzzleZ,
                -2f,
                1f,
                out var lo,
                out var hi
            )
        );
        TestUtil.Near(0.25f - slide, lo);
        TestUtil.Near(0.60f - slide, hi);
    }

    [Fact]
    public void Range_StopsShortOfTheMuzzle()
    {
        ForeGrip.TryGet("HealingDart Variant", out var g);
        Assert.True(
            ForeGrip.Range(
                0.1f,
                0f,
                g.AheadNear,
                g.AheadFar,
                g.MuzzleZ,
                -1f,
                2f,
                out var lo,
                out var hi
            )
        );
        TestUtil.Near(0.26f, lo);
        TestUtil.Near(0.81f - 0.05f, hi);
    }

    [Fact]
    public void Range_NaNMuzzle_StopsAtTheDrawnBarrelFront()
    {
        ForeGrip.TryGet("RopeShooterAnti", out var g);
        Assert.True(
            ForeGrip.Range(
                0f,
                0f,
                g.AheadNear,
                g.AheadFar,
                g.MuzzleZ,
                -0.2f,
                0.3f,
                out var lo,
                out var hi
            )
        );
        TestUtil.Near(0.12f, lo);
        TestUtil.Near(0.30f, hi);
    }

    [Fact]
    public void Range_ClipsToTheBarrelBack()
    {
        Assert.True(
            ForeGrip.Range(0f, 0.5f, 0.25f, 0.60f, 0.46f, -0.1f, 1f, out var lo, out var hi)
        );
        TestUtil.Near(-0.1f, lo);
        TestUtil.Near(0.10f, hi);
    }

    [Theory]
    [InlineData(0.30f, 0f, 0.5f)] // muzzle cap 0.41 leaves 0.55..0.41
    [InlineData(0f, 0f, 0.28f)] // barrel front 0.28 leaves 0.25..0.28
    [InlineData(0f, 2f, 1f)] // slid off the barrel's back
    public void Range_TooShortOrEmpty_IsNoLine(float fistZ, float slide, float barrelHi) =>
        Assert.False(
            ForeGrip.Range(fistZ, slide, 0.25f, 0.60f, 0.46f, -0.5f, barrelHi, out _, out _)
        );
}
