namespace PeakXR.Core.Tests;

public class MarkSizeTests
{
    [Fact]
    public void Degrees_IsTheAngleAMarkCoversFromTheEye()
    {
        Assert.Equal(1.2f, MarkSize.Degrees(VoiceIndicator.WorldSize(3f, 1.2f), 3f), 3);
        Assert.Equal(0f, MarkSize.Degrees(0.1f, 0f), 3);
    }

    [Fact]
    public void Boost_GrowsASmallMarkToTheFloor()
    {
        // The game's default reticle drew 0.37 deg at the hand: grown to the old 1.2 deg end dot.
        Assert.Equal(MarkSize.MinDegrees / 0.37f, MarkSize.Boost(0.37f), 3);
        Assert.Equal(MarkSize.MinDegrees, 0.37f * MarkSize.Boost(0.37f), 3);
    }

    [Theory]
    [InlineData(1.86f)]
    [InlineData(MarkSize.MinDegrees)]
    [InlineData(0f)]
    [InlineData(-1f)]
    public void Boost_LeavesABigOrUnmeasuredMarkAlone(float drawn) =>
        Assert.Equal(1f, MarkSize.Boost(drawn), 5);
}
