namespace PeakXR.Core.Tests;

public class SettingsPlaceTests
{
    static readonly string[] Ids = ["section.a", "a.1", "a.2", "section.b", "b.1"];

    static SettingsPlace In(SettingsView view) => new() { View = view };

    static RowStack Stack(params float[] heights)
    {
        var stack = new RowStack(heights.Length);
        for (int i = 0; i < heights.Length; i++)
            stack.SetHeight(i, heights[i]);
        return stack;
    }

    [Fact]
    public void Starts_WithTheWholeListAndNoPlace()
    {
        var place = new SettingsPlace();
        Assert.Equal(SettingsView.All, place.View);
        Assert.Equal("", place.Search);
        Assert.Null(place.Target);
        Assert.Null(place.Row);
    }

    [Theory]
    [InlineData(SettingsView.All, false)]
    [InlineData(SettingsView.Setup, true)]
    [InlineData(SettingsView.SetupBelt, true)]
    [InlineData(SettingsView.Practice, false)]
    public void IsSetup_IsBothSteps(SettingsView view, bool expected) =>
        Assert.Equal(expected, In(view).IsSetup);

    [Theory]
    [InlineData(SettingsView.All, SettingsView.All)]
    [InlineData(SettingsView.Setup, SettingsView.Setup)]
    [InlineData(SettingsView.SetupBelt, SettingsView.SetupBelt)]
    [InlineData(SettingsView.Practice, SettingsView.All)]
    public void Practising_EndsOnlyThePracticeView(SettingsView from, SettingsView off)
    {
        var place = In(from);
        Assert.Equal(from == SettingsView.Practice, place.Practising);
        place.Practising = false;
        Assert.Equal(off, place.View);
        place = In(from);
        place.Practising = true;
        Assert.Equal(SettingsView.Practice, place.View);
        Assert.True(place.Practising);
    }

    [Theory]
    [InlineData(SettingsView.All)]
    [InlineData(SettingsView.Setup)]
    [InlineData(SettingsView.SetupBelt)]
    [InlineData(SettingsView.Practice)]
    public void Open_LeavesAnyViewForTheSection(SettingsView from)
    {
        var place = In(from);
        place.Search = "belt";
        place.Open(SettingCatalog.ItemsPage);
        Assert.Equal(SettingsView.All, place.View);
        Assert.Equal("", place.Search);
        Assert.Equal(SettingCatalog.ItemsPage, place.Target);
    }

    [Theory]
    [InlineData(SettingsView.Setup, true, SettingCatalog.ComfortTurningPage)]
    [InlineData(SettingsView.Setup, false, SettingCatalog.HelpPage)]
    [InlineData(SettingsView.SetupBelt, true, SettingCatalog.ComfortTurningPage)]
    [InlineData(SettingsView.SetupBelt, false, SettingCatalog.HelpPage)]
    [InlineData(SettingsView.All, true, null)]
    [InlineData(SettingsView.All, false, null)]
    [InlineData(SettingsView.Practice, true, null)]
    [InlineData(SettingsView.Practice, false, null)]
    public void EndSetup_LeavesOnlyTheSetup(SettingsView from, bool firstRun, string target)
    {
        var place = In(from);
        place.EndSetup(firstRun);
        Assert.Equal(target == null ? from : SettingsView.All, place.View);
        Assert.Equal(target, place.Target);
    }

    [Fact]
    public void EndSetup_AfterAClickOnASection_KeepsThatSection()
    {
        var place = In(SettingsView.Setup);
        place.Open(SettingCatalog.ItemsPage);
        place.EndSetup(true);
        Assert.Equal(SettingCatalog.ItemsPage, place.Target);
    }

    [Fact]
    public void EndSetup_ASecondTime_ChangesNothing()
    {
        var place = In(SettingsView.SetupBelt);
        place.EndSetup(false);
        place.GoTo(SettingCatalog.ControlsPage);
        place.EndSetup(true);
        Assert.Equal(SettingCatalog.ControlsPage, place.Target);
        Assert.Equal(SettingsView.All, place.View);
    }

    [Fact]
    public void GoTo_TheMainPage_MeansTheDefaultPage()
    {
        var place = new SettingsPlace();
        place.GoTo(SettingCatalog.MainPage);
        Assert.Equal(SettingCatalog.DefaultPage, place.Target);
    }

    [Fact]
    public void ToggleMore_IsKeptPerPage()
    {
        var place = new SettingsPlace();
        place.ToggleMore(SettingCatalog.ItemsBeltPage);
        Assert.True(place.MoreOpen(SettingCatalog.ItemsBeltPage));
        Assert.False(place.MoreOpen(SettingCatalog.ItemsGrabPage));
        place.Open(SettingCatalog.ItemsPage);
        Assert.True(place.MoreOpen(SettingCatalog.ItemsBeltPage));
        place.ToggleMore(SettingCatalog.ItemsBeltPage);
        Assert.False(place.MoreOpen(SettingCatalog.ItemsBeltPage));
    }

    [Fact]
    public void Search_IsNeverNull() =>
        Assert.Equal("", new SettingsPlace { Search = null }.Search);

    [Fact]
    public void ThePlace_SurvivesRowsThatOpenAboveAndOtherHeights()
    {
        var place = new SettingsPlace();
        place.Keep(Stack(60f, 80f, 80f, 60f, 80f), Ids, 150f);
        Assert.Equal("a.2", place.Row);
        Assert.Equal(150f, place.Scroll(Stack(60f, 80f, 80f, 60f, 80f), Ids));
        string[] more = ["section.a", "a.1", "a.more", "a.2", "section.b", "b.1"];
        Assert.Equal(270f, place.Scroll(Stack(60f, 100f, 100f, 120f, 60f, 80f), more));
    }

    [Fact]
    public void ThePlace_StaysOnItsRowWhenTheRowGetsShorter()
    {
        var place = new SettingsPlace();
        place.Keep(Stack(60f, 80f, 80f, 60f, 80f), Ids, 210f);
        Assert.Equal(180f, place.Scroll(Stack(60f, 80f, 40f, 60f, 80f), Ids));
    }

    [Fact]
    public void APlaceThatIsNotInTheList_IsItsTop()
    {
        var place = new SettingsPlace();
        Assert.Equal(0f, place.Scroll(Stack(60f, 80f, 80f, 60f, 80f), Ids));
        place.Keep(Stack(60f, 80f, 80f, 60f, 80f), Ids, 150f);
        Assert.Equal(0f, place.Scroll(Stack(60f, 80f), ["section.b", "b.1"]));
    }

    [Fact]
    public void Keep_EndsTheJump()
    {
        var place = new SettingsPlace();
        place.GoTo(SettingCatalog.ItemsPage);
        place.Keep(Stack(60f, 80f, 80f, 60f, 80f), Ids, 200f);
        Assert.Null(place.Target);
    }

    [Fact]
    public void Keep_OnAnEmptyList_KeepsTheRowItHad()
    {
        var place = new SettingsPlace();
        place.Keep(Stack(60f, 80f, 80f, 60f, 80f), Ids, 150f);
        place.Keep(new RowStack(0), [], 0f);
        Assert.Equal("a.2", place.Row);
    }
}
