namespace PeakXR.Core.Tests;

public class PracticeTests
{
    [Theory]
    // inRoom, offline, atTitle, inAirport, loading, enteringRoom
    [InlineData(false, false, true, false, false, false, PracticeEntry.FromTitle)]
    [InlineData(false, true, true, false, false, false, PracticeEntry.FromTitle)]
    [InlineData(true, true, false, true, false, false, PracticeEntry.InPlace)]
    // Play Solo (and the title's PLAY OFFLINE path into it) sets EnteringRoom and nothing clears it until the title
    // shows again (MainMenu.cs:135, MainMenuMainPage.cs:55): in the airport it is stale, not a join in progress.
    [InlineData(true, true, false, true, false, true, PracticeEntry.InPlace)]
    [InlineData(false, true, true, false, false, true, PracticeEntry.Refused)] // title: a join is on its way
    [InlineData(true, false, false, true, false, false, PracticeEntry.Refused)] // online lobby
    [InlineData(true, false, true, false, false, false, PracticeEntry.Refused)] // online, whatever the scene
    [InlineData(true, true, false, false, false, false, PracticeEntry.Refused)] // offline run in a level
    [InlineData(false, false, true, false, true, false, PracticeEntry.Refused)] // still loading
    public void Start_OnlyOffline_FromTheTitleOrTheSoloAirport(
        bool inRoom,
        bool offline,
        bool atTitle,
        bool inAirport,
        bool loading,
        bool enteringRoom,
        PracticeEntry expected
    ) =>
        Assert.Equal(
            expected,
            PracticeStart.Decide(inRoom, offline, atTitle, inAirport, loading, enteringRoom)
        );

    [Fact]
    public void Dwell_FiresOnceAfterHolding_AndRearmsOnExit()
    {
        var b = new DwellButton(0.5f);
        Assert.False(b.Tick(true, 0.3f));
        TestUtil.Near(0.6f, b.Progress);
        Assert.True(b.Tick(true, 0.3f));
        Assert.False(b.Tick(true, 0.3f));
        Assert.False(b.Tick(false, 0.1f));
        Assert.Equal(0f, b.Progress);
        Assert.False(b.Tick(true, 0.3f));
        Assert.True(b.Tick(true, 0.3f));
    }

    [Fact]
    public void Dwell_LeavingEarly_Resets()
    {
        var b = new DwellButton(0.5f);
        b.Tick(true, 0.4f);
        b.Tick(false, 0.01f);
        Assert.False(b.Tick(true, 0.2f));
    }

    [Fact]
    public void Dwell_Spent_StaysQuietUntilLeftAndEnteredAgain()
    {
        var b = new DwellButton(0.5f);
        b.Spend();
        for (int i = 0; i < 100; i++)
            Assert.False(b.Tick(true, 0.1f));
        Assert.False(b.Tick(false, 0.1f));
        Assert.False(b.Tick(true, 0.3f));
        Assert.True(b.Tick(true, 0.3f));
    }

    [Fact]
    public void Dwell_SpentInTheMiddleOfAFill_CancelsIt()
    {
        var b = new DwellButton(0.5f);
        b.Tick(true, 0.4f);
        b.Spend();
        Assert.False(b.Tick(true, 0.2f));
        Assert.False(b.Tick(true, 1f));
    }

    [Fact]
    public void Dwell_WithNoTimePassing_KeepsTheFillAndTheFiredState()
    {
        // A signpost pauses like this while the player walks or is in the air.
        var b = new DwellButton(0.5f);
        b.Tick(true, 0.3f);
        Assert.False(b.Tick(true, 0f));
        TestUtil.Near(0.6f, b.Progress);
        Assert.True(b.Tick(true, 0.3f));
        Assert.False(b.Tick(true, 0f));
        Assert.False(b.Tick(true, 1f));
    }

    [Fact]
    public void TurnTracker_AddsTurnsBothWays_AcrossTheWrap()
    {
        var t = new TurnTracker();
        t.Reset(350f);
        t.Update(20f);
        TestUtil.Near(30f, t.Total);
        t.Update(350f);
        TestUtil.Near(60f, t.Total);
    }

    [Fact]
    public void RefusedStart_SaysWhereItWorks()
    {
        Assert.Equal("Not here", DenyText.Label(DenyReason.NotHere));
        Assert.Equal("Start it from the title", DenyText.Hint(DenyReason.NotHere));
        Assert.Equal(CueGlyph.Padlock, DenyGlyph.For(DenyReason.NotHere));
    }
}
