namespace PeakXR.Core.Tests;

public class FreshResetTests
{
    [Fact]
    public void ASpawn_WhoseClockStartsAtZero_IsNoEvent()
    {
        var reset = new FreshReset();
        var scout = new object();
        Assert.False(reset.Update(scout, 0f));
        Assert.False(reset.Update(scout, 0.02f));
        Assert.False(reset.Update(scout, 5f));
    }

    [Fact]
    public void AReset_FiresOnce()
    {
        var reset = new FreshReset();
        var scout = new object();
        reset.Update(scout, 5f);
        Assert.True(reset.Update(scout, 0.01f));
        Assert.False(reset.Update(scout, 0.03f));
        Assert.False(reset.Update(scout, 0.3f));
        Assert.True(reset.Update(scout, 0f));
    }

    [Fact]
    public void ARespawn_AfterALongLife_IsNoEvent_AndItsOwnResetIs()
    {
        var reset = new FreshReset();
        reset.Update(new object(), 300f);
        var next = new object();
        Assert.False(reset.Update(next, 0f));
        Assert.False(reset.Update(next, 1f));
        Assert.True(reset.Update(next, 0f));
    }
}
