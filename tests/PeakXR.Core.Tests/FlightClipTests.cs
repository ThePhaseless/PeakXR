namespace PeakXR.Core.Tests;

public class FlightClipTests
{
    [Theory]
    // The plane still flies, then the marks pop: the scene waits.
    [InlineData(FlightPart.In, 2.1f, true)]
    [InlineData(FlightPart.In, 6.5f, true)]
    // The marks stand: let it go, and never hold a later part of the clip.
    [InlineData(FlightPart.In, FlightClip.MarksUp, false)]
    [InlineData(FlightPart.Loop, 0.2f, false)]
    [InlineData(FlightPart.Out, 0.2f, false)]
    // No flight screen (gone, killed, another look).
    [InlineData(FlightPart.None, 0f, false)]
    public void HoldsScene_UntilTheMarksStand(FlightPart part, float clip, bool holds) =>
        Assert.Equal(holds, FlightClip.HoldsScene(true, false, part, clip, 1f));

    [Fact]
    public void HoldsScene_NotWithoutTheRoom() =>
        Assert.False(FlightClip.HoldsScene(false, false, FlightPart.In, 3f, 1f));

    [Fact]
    public void HoldsScene_NotWhileOthersWaitForThisPlayer() =>
        Assert.False(FlightClip.HoldsScene(true, true, FlightPart.In, 3f, 1f));

    [Fact]
    public void HoldsScene_LetsGoAtItsLimitWhereverTheClipStands()
    {
        Assert.True(FlightClip.HoldsScene(true, false, FlightPart.In, 3f, 5.9f));
        Assert.False(FlightClip.HoldsScene(true, false, FlightPart.In, 3f, FlightClip.HoldLimit));
    }

    [Fact]
    public void HoldLimit_CoversTheClipFromTheGamesFirstLoad() =>
        // The game starts the scene load 2 s after the screen (LoadingScreen.loadStartYieldTime).
        Assert.True(FlightClip.HoldLimit > FlightClip.MarksUp - 2f);

    [Theory]
    [InlineData(FlightPart.In, 5.1f, true)]
    [InlineData(FlightPart.Loop, 0.5f, true)]
    [InlineData(FlightPart.Out, 0.9f, true)]
    // The clip's own fade is black.
    [InlineData(FlightPart.Out, FlightClip.OutBlack, false)]
    [InlineData(FlightPart.None, 0f, false)]
    public void RoomStays_UntilTheClipIsBlack(FlightPart part, float clip, bool stays) =>
        Assert.Equal(stays, FlightClip.RoomStays(part, clip, 1f));

    [Fact]
    public void RoomStays_NoLongerThanTheFlatScreen()
    {
        Assert.True(FlightClip.RoomStays(FlightPart.In, 5f, 5.9f));
        Assert.False(FlightClip.RoomStays(FlightPart.In, 5f, FlightClip.RoomLimit));
    }

    [Fact]
    public void Dim_FollowsTheClipsFade()
    {
        Assert.Equal(0f, FlightClip.Dim(FlightPart.In, 7f));
        Assert.Equal(0f, FlightClip.Dim(FlightPart.Loop, 0.9f));
        Assert.Equal(0.25f, FlightClip.Dim(FlightPart.Out, 0.25f), 1e-4f);
        Assert.Equal(1f, FlightClip.Dim(FlightPart.Out, 3f));
    }
}
