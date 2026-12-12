namespace PeakXR.Core.Tests;

public class RuntimeRecenterTests
{
    const float Dt = 1f / 90f;

    /// <summary>Runs <paramref name="r"/> for <paramref name="seconds"/> from <paramref name="now"/>; how many
    /// recenters it asked for and when the first came (NaN: none).</summary>
    static (int Asked, float First) Run(
        RuntimeRecenter r,
        ref float now,
        float seconds,
        bool ready = true
    )
    {
        int asked = 0;
        float first = float.NaN;
        for (float end = now + seconds; now < end; now += Dt)
            if (r.Update(now, ready) && asked++ == 0)
                first = now;
        return (asked, first);
    }

    [Fact]
    public void NoSignal_NeverRecenters()
    {
        float now = 0f;
        var r = new RuntimeRecenter();
        Assert.Equal(0, Run(r, ref now, 5f).Asked);
        Assert.False(r.Pending);
    }

    [Fact]
    public void OneGesture_OfSeveralEvents_RecentersOnce_OnceThePoseHasJumped()
    {
        // SteamVR raises LOCAL, LOCAL_FLOOR and STAGE for one recenter, over a frame or two.
        float now = 10f;
        var r = new RuntimeRecenter();
        r.Signal(now);
        r.Signal(now);
        r.Signal(now + Dt);
        var (asked, first) = Run(r, ref now, 3f);
        Assert.Equal(1, asked);
        Assert.InRange(
            first - 10f,
            RuntimeRecenter.Settle,
            RuntimeRecenter.Settle + 3f * Dt + 1e-3f
        );
    }

    [Fact]
    public void ALongFrame_StillWaitsForTheJump()
    {
        // A load's 0.3 s frame: past the settle time on the first frame after the event, with the pose still old.
        var r = new RuntimeRecenter();
        r.Signal(0f);
        Assert.False(r.Update(0.3f, true));
        Assert.False(r.Update(0.6f, true));
        Assert.True(r.Update(0.9f, true));
    }

    [Fact]
    public void Pending_UntilTheRecenterLands()
    {
        // The body must not walk after the jump while the blink is still on its way to black.
        float now = 0f;
        var r = new RuntimeRecenter();
        r.Signal(now);
        Assert.True(r.Pending);
        Run(r, ref now, 1f);
        Assert.True(r.Pending);
        r.Landed();
        Assert.False(r.Pending);
        Assert.Equal(0, Run(r, ref now, 1f).Asked);
    }

    [Fact]
    public void ARecenterBeforeItsOwn_DoesNotStandInForIt()
    {
        // A scene load's placement in the frame of the event: the pose may not have jumped yet.
        float now = 0f;
        var r = new RuntimeRecenter();
        r.Signal(now);
        r.Landed();
        Assert.Equal(1, Run(r, ref now, 1f).Asked);
    }

    [Fact]
    public void HeadsetOffOrAsleep_WaitsUntilItIsWornAndSettled()
    {
        float now = 0f;
        var r = new RuntimeRecenter();
        r.Signal(now);
        Assert.Equal(0, Run(r, ref now, 20f, ready: false).Asked);
        Assert.True(r.Pending);
        float worn = now;
        var (asked, first) = Run(r, ref now, 5f);
        Assert.Equal(1, asked);
        Assert.InRange(
            first - worn,
            RuntimeRecenter.WornSettle - 2f * Dt,
            RuntimeRecenter.WornSettle + 2f * Dt
        );
    }

    [Fact]
    public void ANewEventBeforeTheBlinkLands_AsksAgain()
    {
        float now = 0f;
        var r = new RuntimeRecenter();
        r.Signal(now);
        Assert.Equal(1, Run(r, ref now, 0.3f).Asked);
        r.Signal(now);
        r.Landed();
        Assert.True(r.Pending);
        Assert.Equal(1, Run(r, ref now, 1f).Asked);
    }

    [Theory]
    [InlineData(1, false)] // VIEW: the head itself
    [InlineData(2, true)] // LOCAL: the headset's recenter button, the only one Floor tracking does not jump with
    [InlineData(3, true)] // STAGE
    [InlineData(1000426000, true)] // LOCAL_FLOOR
    [InlineData(1000038000, false)] // UNBOUNDED_MSFT
    public void OnlyTheRecenteredSpacesCount(int space, bool counts) =>
        Assert.Equal(counts, RuntimeRecenter.Recenters(space));
}
