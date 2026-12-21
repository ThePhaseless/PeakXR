namespace PeakXR.Core.Tests;

public class FilmClockTests
{
    [Fact]
    public void Due_KeepsTheRateOnAFasterGameLoop()
    {
        // 90 Hz frames filmed at 15 fps: 15 frames a second, the first one at once.
        var clock = new FilmClock(start: 10f, fps: 15f, maxSeconds: 90f);
        int taken = 0;
        for (int i = 0; i < 90; i++)
        {
            if (clock.Due(10f + i / 90f, busy: false))
                taken++;
        }

        Assert.Equal(15, taken);
        Assert.Equal(15, clock.Frames);
    }

    [Fact]
    public void Due_AStallTakesOneFrame_NotABurst()
    {
        var clock = new FilmClock(start: 0f, fps: 15f, maxSeconds: 90f);
        Assert.True(clock.Due(0f, busy: false));

        // A 1 s hitch: one frame when it ends, then the rate again from there.
        Assert.True(clock.Due(1f, busy: false));
        Assert.False(clock.Due(1.011f, busy: false));
        Assert.False(clock.Due(1.022f, busy: false));
        Assert.True(clock.Due(1f + 1f / 15f, busy: false));
    }

    [Fact]
    public void Due_SkipsAFrameWhileEarlierOnesAreInFlight()
    {
        var clock = new FilmClock(start: 0f, fps: 10f, maxSeconds: 90f);

        Assert.False(clock.Due(0f, busy: true));
        Assert.True(clock.Due(0.1f, busy: false));
        Assert.Equal(1, clock.Skipped);
        Assert.Equal(1, clock.Frames);
    }

    [Fact]
    public void Due_StopsAtTheCap()
    {
        var clock = new FilmClock(start: 0f, fps: 15f, maxSeconds: 2f);

        Assert.True(clock.Due(1.99f, busy: false));
        Assert.False(clock.Capped);
        Assert.False(clock.Due(2f, busy: false));
        Assert.True(clock.Capped);
        Assert.False(clock.Due(5f, busy: false));
    }

    [Theory]
    [InlineData("front", true)]
    [InlineData("side", true)]
    [InlineData("eye", true)]
    [InlineData("back", false)]
    [InlineData("", false)]
    public void TryParseView_KnowsTheThreeViews(string spec, bool ok)
    {
        Assert.Equal(ok, FilmClock.TryParseView(spec, out var view, out var error));
        Assert.Equal(ok ? spec : null, view);
        Assert.Equal(ok, error == null);
    }

    [Theory]
    [InlineData("15", true, 15f)]
    [InlineData("1", true, 1f)]
    [InlineData("30", true, 30f)]
    [InlineData("0", false, 0f)]
    [InlineData("31", false, 0f)]
    [InlineData("fast", false, 0f)]
    public void TryParseFps_TakesOneToThirty(string spec, bool ok, float fps)
    {
        Assert.Equal(ok, FilmClock.TryParseFps(spec, out float parsed, out var error));
        Assert.Equal(fps, parsed);
        Assert.Equal(ok, error == null);
    }
}
