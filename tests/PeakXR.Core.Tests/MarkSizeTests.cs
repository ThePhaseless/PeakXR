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

    [Theory]
    [InlineData(0f, 1f)]
    [InlineData(3f, 1f)]
    [InlineData(8f, 1f)]
    [InlineData(20f, 0.4f)]
    [InlineData(30f, 0.4f)]
    [InlineData(40f, 0.4f)]
    public void FarShare_IsFullNear_AndKeepsALeastShareFar(float distance, float share) =>
        Assert.Equal(share, MarkSize.FarShare(distance), 4);

    [Theory]
    [InlineData(12f)]
    [InlineData(20f)]
    public void FarShare_KeepsTheMetresOfAMarkPastTheNearRange(float distance)
    {
        // #446: a fixed angle made the hand reticle 1.3 m wide at 40 m, an object in stereo.
        static float Metres(float d) =>
            SpatialMath.SpanMeters(d, MarkSize.ReticleRectDegrees * MarkSize.FarShare(d));
        float near = Metres(8f);
        Assert.InRange(Metres(distance), near * 0.99f, near * 1.01f);
    }

    [Fact]
    public void FarShare_KeepsARefusalRingAtTheLeastSizeThatIsSeen() =>
        // Under 2 degrees such a ring went unseen (CueLayout).
        Assert.True(CueLayout.DenyDegrees * MarkSize.FarShare(1000f) >= 2f);

    [Fact]
    public void ReticleRect_InksAtLeastTheOldEndDot()
    {
        // The default dot's light core is 5.5 of 8.5 px of its drawn mark (vr.124 eye shot): its ink must still reach the
        // old 1.2 deg end dot.
        Assert.True(MarkSize.ReticleRectDegrees * (5.5f / 8.5f) >= MarkSize.MinDegrees);
    }

    [Theory]
    [InlineData(5f)]
    [InlineData(MarkSize.ReticleRectDegrees)]
    [InlineData(0f)]
    [InlineData(-1f)]
    public void Boost_LeavesABigOrUnmeasuredMarkAlone(float drawn) =>
        Assert.Equal(1f, MarkSize.Boost(drawn, MarkSize.ReticleRectDegrees), 5);
}
