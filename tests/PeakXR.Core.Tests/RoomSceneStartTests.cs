namespace PeakXR.Core.Tests;

public class RoomSceneStartTests
{
    static RoomSceneStart Started()
    {
        var start = new RoomSceneStart();
        Assert.True(start.Begin(master: true, online: true, synced: true, started: true, 10.0));
        return start;
    }

    [Theory]
    [InlineData(false, true, true, true)] // a friend: the scene is the host's to write
    [InlineData(true, false, true, true)] // Play Solo
    [InlineData(true, true, false, true)] // PUN does not sync scenes
    [InlineData(true, true, true, false)] // the game refused the load
    public void OnlyTheHostOfALoadThatStartsWrites(
        bool master,
        bool online,
        bool synced,
        bool started
    )
    {
        var start = new RoomSceneStart();
        Assert.False(start.Begin(master, online, synced, started, 10.0));
        Assert.Null(start.Written("other", false, 11.0));
    }

    [Fact]
    public void NamesEveryWriteUpToTheGamesOwn()
    {
        var start = Started();
        Assert.Equal(
            "room properties 'a, b' written 1.50 s into the island start, before the game's scene write",
            start.Written("a, b", false, 11.5)
        );
        Assert.Equal(
            "the game wrote the room's scene 3.00 s into the island start, after 1 other room write(s)",
            start.Written(RoomSceneStart.SceneKey, true, 13.0)
        );
        Assert.Null(start.Written("a, b", false, 14.0));
    }

    [Fact]
    public void ASecondStartCountsAfresh()
    {
        var start = Started();
        start.Written("a", false, 11.0);
        start.Begin(true, true, true, true, 20.0);
        Assert.EndsWith(
            "after 0 other room write(s)",
            start.Written(RoomSceneStart.SceneKey, true, 21.0),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void AStartWithNoSceneWriteGoesQuiet()
    {
        var start = Started();
        Assert.Null(start.Written("a", false, 71.0));
        Assert.Null(start.Written(RoomSceneStart.SceneKey, true, 72.0));
    }
}
