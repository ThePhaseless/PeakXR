namespace PeakXR.Core.Tests;

public class AirportRopeTests
{
    [Theory]
    [InlineData("back from a run", true, true, true, false, true)]
    [InlineData("first join still coming", false, true, true, false, false)]
    [InlineData("left the room", true, false, true, false, false)]
    [InlineData("vanilla host or second VR player", true, true, false, false, false)]
    [InlineData("rope already there", true, true, true, true, false)]
    public void Due_OnlyForTheOwnerBackInTheSameRoomWithoutARope(
        string situation,
        bool inRoomAtLoad,
        bool inRoom,
        bool owner,
        bool hasRope,
        bool due
    )
    {
        bool actual = AirportRope.Due(inRoomAtLoad, inRoom, owner, hasRope);
        Assert.True(due == actual, $"{situation}: expected {due}, got {actual}");
    }
}
