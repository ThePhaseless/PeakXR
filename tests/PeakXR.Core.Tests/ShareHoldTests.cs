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
                Assert.Equal(0.7f, hold.Shown, 6);
            }
        }
    }

    [Theory]
    [InlineData(true, false, false, false, true)] // unchanged inputs: any item keeps its slot
    [InlineData(true, false, true, true, true)]
    [InlineData(true, true, true, true, true)] // a moved wrist: a book with a share still keeps it
    [InlineData(true, true, true, false, false)] // ... a book with none measures
    [InlineData(true, true, false, true, false)] // ... another item measures afresh
    [InlineData(false, false, true, true, false)] // a new key is a new hold, book or not
    [InlineData(false, true, true, true, false)]
    public void KeepsSlot_OnlyABookWithAShareOutlastsAMovedGrip(
        bool sameKey,
        bool changed,
        bool isBook,
        bool hasShare,
        bool expected
    )
    {
        var hold = default(ShareHold);
        if (hasShare)
            hold.Set(0.7f);
        Assert.Equal(expected, hold.KeepsSlot(sameKey, changed, isBook));
    }
}
