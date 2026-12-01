namespace PeakXR.Core.Tests;

public class ShareHoldTests
{
    [Fact]
    public void FirstShare_ShowsAtOnce()
    {
        var hold = default(ShareHold);
        Assert.False(hold.Has);
        Assert.True(hold.Remeasure);
        Assert.Equal(1f, hold.Shown, 6);
        hold.Set(0.7f);
        Assert.True(hold.Has);
        Assert.False(hold.Remeasure);
        Assert.Equal(0.7f, hold.Shown, 6);
    }

    [Fact]
    public void ABooksShare_NeverChangesAfterItsFirstMeasure_WhileHeld()
    {
        // #221 round 6: measured once at the hold's start and kept: an open, its settle, a close and its settle each
        // offer a new measure, none of which may change the share shown.
        var hold = default(ShareHold);
        hold.Set(0.7f);
        foreach (float measured in new[] { 0.1f, 0.3f, 1f, 0.55f })
        {
            for (int frame = 0; frame < 90; frame++)
            {
                if (hold.Remeasure)
                    hold.Set(measured);
                hold.Set(measured);
                Assert.Equal(0.7f, hold.Shown, 6);
            }
        }
    }
}
