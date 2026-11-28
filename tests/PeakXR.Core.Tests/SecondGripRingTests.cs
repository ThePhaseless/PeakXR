namespace PeakXR.Core.Tests;

public class SecondGripRingTests
{
    const float Frame = 1f / 90f;

    static float Run(SecondGripRing ring, bool eligible, float distance, float seconds)
    {
        float a = ring.Alpha;
        for (float t = 0f; t < seconds; t += Frame)
            a = ring.Step(eligible, distance, Frame);
        return a;
    }

    [Fact]
    public void FarHand_ShowsNothing() =>
        Assert.Equal(0f, Run(new SecondGripRing(), true, 0.6f, 1f));

    [Fact]
    public void NearHand_FadesInOverTheFadeTime()
    {
        var ring = new SecondGripRing();
        float half = Run(ring, true, 0.2f, SecondGripRing.FadeSeconds * 0.5f);
        Assert.InRange(half, 0.3f, 0.7f);
        Assert.Equal(1f, Run(ring, true, 0.2f, SecondGripRing.FadeSeconds));
    }

    [Fact]
    public void EdgeBand_KeepsWhicheverStateItHad()
    {
        float band = (SecondGripRing.ShowWithin + SecondGripRing.HideBeyond) * 0.5f;
        // From outside: a hand in the band does not bring the ring up.
        Assert.Equal(0f, Run(new SecondGripRing(), true, band, 1f));
        // From inside: a hand drifting into the band keeps it.
        var ring = new SecondGripRing();
        Run(ring, true, 0.2f, 0.5f);
        Assert.Equal(1f, Run(ring, true, band, 1f));
        // Past the far edge it fades out.
        Assert.Equal(0f, Run(ring, true, SecondGripRing.HideBeyond + 0.01f, 0.5f));
    }

    [Fact]
    public void Ineligible_FadesOutAndDoesNotLatch()
    {
        var ring = new SecondGripRing();
        Run(ring, true, 0.2f, 0.5f);
        float mid = Run(ring, false, 0.2f, SecondGripRing.FadeSeconds * 0.5f);
        Assert.InRange(mid, 0.3f, 0.7f);
        Assert.Equal(0f, Run(ring, false, 0.2f, SecondGripRing.FadeSeconds));
        // Eligible again in the band: it was hidden, so it stays hidden.
        float band = (SecondGripRing.ShowWithin + SecondGripRing.HideBeyond) * 0.5f;
        Assert.Equal(0f, Run(ring, true, band, 0.5f));
    }

    [Fact]
    public void Reset_HidesAtOnce()
    {
        var ring = new SecondGripRing();
        Run(ring, true, 0.2f, 0.5f);
        ring.Reset();
        Assert.Equal(0f, ring.Alpha);
        Assert.InRange(ring.Step(true, 0.2f, Frame), 0f, 0.1f);
    }

    [Theory]
    // The free, open hand by an item that takes a second hand: eligible.
    [InlineData(true, true, false, true)]
    // Already joined, the hand busy or a one-hand item: never.
    [InlineData(true, true, true, false)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    public void Eligible_OnlyForAFreeHandNotYetJoined(
        bool takesSecondHand,
        bool handFree,
        bool joined,
        bool eligible
    ) => Assert.Equal(eligible, SecondGripRing.Eligible(takesSecondHand, handFree, joined));

    [Fact]
    public void Spot_OnALineIsItsNearestPoint()
    {
        var a = new Vector3(0f, 0f, 0f);
        var b = new Vector3(0f, 0.5f, 0f);
        TestUtil.Near(
            new Vector3(0f, 0.3f, 0f),
            TwoHandPose.NearestOnLine(new(0.2f, 0.3f, 0f), a, b)
        );
        // Past an end: the end itself.
        TestUtil.Near(b, TwoHandPose.NearestOnLine(new(0f, 0.9f, 0.1f), a, b));
        // A point grip (a == b): the point.
        TestUtil.Near(a, TwoHandPose.NearestOnLine(new(0.3f, 0.3f, 0f), a, a));
    }
}
