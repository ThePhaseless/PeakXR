namespace PeakXR.Core.Tests;

public class ShotWaitTests
{
    [Fact]
    public void Ready_OnAClearView_OrOnceTheWaitIsOver()
    {
        var w = new ShotWait(clearUntil: 12f);

        Assert.True(w.Ready(clear: true, now: 10f));
        Assert.False(w.Ready(clear: false, now: 11.9f));
        Assert.True(w.Ready(clear: false, now: 12f));
    }

    [Fact]
    public void EyeLate_CountsFromTheFirstReadyFrame_NotFromTheAsking()
    {
        // Asked at 10 under a fade that clears at 11.5: the eye gets its whole second from there.
        var w = new ShotWait(clearUntil: 12f);

        Assert.False(w.EyeLate(clear: false, now: 11.4f, grace: 1f));
        Assert.False(w.EyeLate(clear: true, now: 11.5f, grace: 1f));
        Assert.False(w.EyeLate(clear: true, now: 12.5f, grace: 1f));
        Assert.True(w.EyeLate(clear: true, now: 12.6f, grace: 1f));
    }

    [Fact]
    public void EyeLate_NeverOnTheFrameTheWaitRunsOut()
    {
        // The eye is served during the render and the screen at the end of the same frame: when the wait runs out
        // between the two, the next frame's eye must still get the shot.
        var w = new ShotWait(clearUntil: 12f);

        Assert.False(w.Ready(clear: false, now: 11.999f));
        Assert.False(w.EyeLate(clear: false, now: 12.001f, grace: 1f));
        Assert.True(w.EyeLate(clear: false, now: 13.1f, grace: 1f));
    }

    [Fact]
    public void EyeLate_StartsOverWhenTheViewFadesAgain()
    {
        var w = new ShotWait(clearUntil: 20f);

        Assert.False(w.EyeLate(clear: true, now: 10f, grace: 1f));
        Assert.False(w.EyeLate(clear: false, now: 10.5f, grace: 1f));
        Assert.False(w.EyeLate(clear: true, now: 11.5f, grace: 1f));
        Assert.True(w.EyeLate(clear: true, now: 12.6f, grace: 1f));
    }
}
