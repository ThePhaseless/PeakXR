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
        // The game's default reticle drew 0.37 deg at the hand.
        Assert.Equal(
            MarkSize.ReticleRectDegrees,
            0.37f * MarkSize.Boost(0.37f, MarkSize.ReticleRectDegrees),
            3
        );
    }

    [Fact]
    public void ReticleRect_InksAtLeastTheOldEndDot()
    {
        // The default dot's light core is 5.5 of 8.5 px of its drawn mark (vr.124 eye shot): its ink must still reach the
        // old 1.2 deg end dot.
        Assert.True(MarkSize.ReticleRectDegrees * (5.5f / 8.5f) >= MarkSize.MinDegrees);
    }

    [Theory]
    [InlineData(1.86f)]
    [InlineData(MarkSize.ReticleRectDegrees)]
    [InlineData(0f)]
    [InlineData(-1f)]
    public void Boost_LeavesABigOrUnmeasuredMarkAlone(float drawn) =>
        Assert.Equal(1f, MarkSize.Boost(drawn, MarkSize.ReticleRectDegrees), 5);
}
