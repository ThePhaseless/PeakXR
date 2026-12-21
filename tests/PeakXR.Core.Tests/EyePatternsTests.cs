namespace PeakXR.Core.Tests;

public class EyePatternsTests
{
    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    [InlineData(5f)]
    public void LastMipScale_MakesAShippedScaleEven_AndDividesOutExactly(float shipped)
    {
        float scaled = shipped * EyePatterns.LastMipScale;
        Assert.False(EyePatterns.IsEven(shipped));
        Assert.True(EyePatterns.IsEven(scaled));
        Assert.Equal(shipped, scaled / EyePatterns.LastMipScale);
    }

    [Theory]
    [InlineData(0.9f, 0.1f, false)] // under the floor
    [InlineData(3f, 0.2f, true)]
    [InlineData(3f, 1f, false)] // the frame moves nearly as much by itself
    public void Reaches_NeedsTheFloorAndTheStillFrameBeaten(float probe, float still, bool reaches)
    {
        Assert.Equal(reaches, EyePatterns.Reaches(probe, still));
    }

    [Theory]
    [InlineData(0.5f, 0.1f, 0.1f, 1f)]
    [InlineData(0.5f, 0.5f, 0.1f, 0f)]
    [InlineData(0.5f, 0.3f, 0.1f, 0.5f)]
    [InlineData(0.5f, 0.05f, 0.1f, 1f)] // better than the floor
    [InlineData(0.5f, 0.9f, 0.1f, 0f)] // worse than off
    [InlineData(0.15f, 0.1f, 0.1f, -1f)] // no gap to judge
    [InlineData(float.PositiveInfinity, 0.1f, 0.1f, -1f)] // EyeImageMatch.Residual of an empty left eye
    [InlineData(0.5f, float.PositiveInfinity, 0.1f, 0f)]
    public void Closed_IsTheShareOfTheGapTheSettingCloses(
        float off,
        float on,
        float floor,
        float closed
    )
    {
        Assert.Equal(closed, EyePatterns.Closed(off, on, floor), 4);
    }

    [Fact]
    public void Spread_IsTheLargestChannelDeviation()
    {
        byte[] flat = [10, 20, 30, 255, 10, 20, 30, 255];
        byte[] halfRed = [0, 20, 30, 255, 200, 20, 30, 255];
        byte[] mostlyBlue = [0, 0, 0, 255, 10, 20, 200, 255];
        byte[] alphaOnly = [10, 20, 30, 0, 10, 20, 30, 255];
        Assert.Equal(0f, EyePatterns.Spread(flat));
        Assert.Equal(100f, EyePatterns.Spread(halfRed), 3);
        Assert.Equal(100f, EyePatterns.Spread(mostlyBlue), 3);
        Assert.Equal(0f, EyePatterns.Spread(alphaOnly));
        Assert.Equal(0f, EyePatterns.Spread(null));
        Assert.Equal(0f, EyePatterns.Spread([]));
    }

    [Theory]
    [InlineData(103, 100, 100, true)]
    [InlineData(94, 106, 100, true)] // at the tolerance, both ways
    [InlineData(107, 100, 100, false)]
    [InlineData(100, 93, 100, false)]
    [InlineData(100, 100, 107, false)]
    public void SameColour_HoldsEveryChannelToTheTolerance(int r, int g, int b, bool same)
    {
        Assert.Equal(same, EyePatterns.SameColour((100, 100, 100), (r, g, b), 6f));
    }
}
