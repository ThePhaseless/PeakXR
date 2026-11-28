namespace PeakXR.Core.Tests;

public class PickPastTests
{
    [Fact]
    public void TakerBehindALooseItem_IsPicked()
    {
        // The Strange Gem 0.5 m out, the statue's socket behind it (#251). Hits come in no order.
        float[] d = [1.4f, 0.5f];
        PastHit[] k = [PastHit.Taker, PastHit.Item];
        Assert.Equal(0, PickPast.Taker(d, k));
    }

    [Fact]
    public void WallBeforeTheTaker_PicksNothing()
    {
        float[] d = [0.5f, 0.9f, 1.4f];
        PastHit[] k = [PastHit.Item, PastHit.Other, PastHit.Taker];
        Assert.Equal(-1, PickPast.Taker(d, k));
    }

    [Fact]
    public void OnlyItems_PicksNothing()
    {
        float[] d = [0.5f, 0.8f];
        PastHit[] k = [PastHit.Item, PastHit.Item];
        Assert.Equal(-1, PickPast.Taker(d, k));
    }

    [Fact]
    public void SkippedHits_NeitherBlockNorPick()
    {
        // Your own arm and held item, where the hand's ray starts.
        float[] d = [0.05f, 0.1f, 0.5f, 1.2f];
        PastHit[] k = [PastHit.Skip, PastHit.Skip, PastHit.Item, PastHit.Taker];
        Assert.Equal(3, PickPast.Taker(d, k));
    }

    [Fact]
    public void NearestTaker_WinsOverAFartherOne()
    {
        float[] d = [2f, 1.2f, 0.4f];
        PastHit[] k = [PastHit.Taker, PastHit.Taker, PastHit.Item];
        Assert.Equal(1, PickPast.Taker(d, k));
    }

    [Fact]
    public void TakerLevelWithAWall_IsPicked()
    {
        // A taker's collider flush with untagged rock of its own base.
        float[] d = [1f, 1f];
        PastHit[] k = [PastHit.Other, PastHit.Taker];
        Assert.Equal(1, PickPast.Taker(d, k));
    }

    [Fact]
    public void NoHits_PicksNothing() => Assert.Equal(-1, PickPast.Taker([], []));
}
