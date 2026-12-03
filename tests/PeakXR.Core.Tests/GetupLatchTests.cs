namespace PeakXR.Core.Tests;

public class GetupLatchTests
{
    [Fact]
    public void Down_Latches_AndASlowBodyDoesNotReleaseIt()
    {
        // A body lying still reads under the settle speed: only the getup's end may start the release.
        var l = new GetupLatch();
        l.Update(down: true, viewBack: false, speed: 0f, now: 0f);
        Assert.True(l.Active);
        l.Update(down: true, viewBack: true, speed: 0f, now: 1f);
        Assert.True(l.Active);
        Assert.True(float.IsNaN(l.BackAt));
    }

    [Fact]
    public void UpButTheViewNotBack_StaysLatched_AndTheClockWaits()
    {
        var l = new GetupLatch();
        l.Update(true, false, 0f, 0f);
        l.Update(false, false, 0f, 1f);
        l.Update(false, false, 0f, 5f);
        Assert.True(l.Active);
        Assert.True(float.IsNaN(l.BackAt));
    }

    [Fact]
    public void ViewBack_ASlidingBodyStaysLatched_UntilItSlows()
    {
        var l = new GetupLatch();
        l.Update(true, false, 0f, 0f);
        Assert.False(l.Update(false, true, 0.2f, 2f));
        Assert.True(l.Active);
        Assert.Equal(2f, l.BackAt);
        Assert.False(l.Update(false, true, 0.1f, 2.5f));
        Assert.True(l.Update(false, true, 0.01f, 3f));
        Assert.False(l.Active);
        Assert.Equal("slow", l.Ended);
        Assert.Equal(2, l.HeldFrames);
    }

    [Fact]
    public void ViewBack_ReleasesAfterThreeSeconds_WhileStillSliding()
    {
        var l = new GetupLatch();
        l.Update(true, false, 0f, 0f);
        l.Update(false, true, 0.3f, 1f);
        l.Update(false, true, 0.3f, 3.9f);
        Assert.True(l.Active);
        Assert.True(l.Update(false, true, 0.3f, 4f));
        Assert.False(l.Active);
        Assert.Equal("3 s", l.Ended);
    }

    [Fact]
    public void TheClockRunsOnceBack_EvenIfTheViewLeavesAgain()
    {
        // A black frame or a placement after the return is skipped by I1 anyway; the 3 s count from the fade-in.
        var l = new GetupLatch();
        l.Update(true, false, 0f, 0f);
        l.Update(false, true, 0.3f, 1f);
        l.Update(false, false, 0.3f, 2f);
        Assert.True(l.Update(false, false, 0.3f, 4f));
    }

    [Fact]
    public void ASecondFall_ReArms_AndRestartsTheClock()
    {
        var l = new GetupLatch();
        l.Update(true, false, 0f, 0f);
        l.Update(false, true, 0.3f, 1f);
        l.Update(true, false, 0f, 2f);
        Assert.True(l.Active);
        Assert.True(float.IsNaN(l.BackAt));
        Assert.Null(l.Ended);
        l.Update(false, true, 0.3f, 5f);
        Assert.Equal(5f, l.BackAt);
        Assert.True(l.Active);
    }

    [Fact]
    public void NeverDown_NeverLatches()
    {
        var l = new GetupLatch();
        Assert.False(l.Update(false, true, 0f, 0f));
        Assert.False(l.Active);
        Assert.Null(l.Ended);
    }

    [Fact]
    public void Reset_ClearsTheLatch()
    {
        var l = new GetupLatch();
        l.Update(true, false, 0f, 0f);
        l.Reset();
        Assert.False(l.Active);
        Assert.Equal(0, l.HeldFrames);
    }
}
