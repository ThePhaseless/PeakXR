namespace PeakXR.Core.Tests;

public class SettingsNavTests
{
    const string Turning = SettingCatalog.ComfortTurningPage;

    [Fact]
    public void StartsOnTheDefaultPage()
    {
        var nav = new SettingsNav();
        Assert.Equal(SettingCatalog.DefaultPage, nav.Current);
        Assert.False(nav.AdvancedOpen);
        Assert.Equal(0f, nav.Scroll);
        Assert.Equal("Turning", nav.Title);
    }

    [Theory]
    [InlineData(SettingCatalog.MainPage, Turning)]
    [InlineData(SettingCatalog.ComfortPage, Turning)]
    [InlineData(SettingCatalog.HelpPage, SettingCatalog.GuidePage)]
    [InlineData(SettingCatalog.GraphicsPage, SettingCatalog.GraphicsPage)]
    [InlineData(SettingCatalog.SetupPage, SettingCatalog.SetupPage)]
    public void Open_APageWithChildren_ShowsItsFirstLeaf(string id, string shown)
    {
        var nav = new SettingsNav();
        nav.Open(SettingCatalog.ItemsBeltPage);

        nav.Open(id);

        Assert.Equal(shown, nav.Current);
    }

    [Fact]
    public void Open_AnyPage_EndsOnALeaf()
    {
        var nav = new SettingsNav();
        foreach (var page in SettingCatalog.Pages)
        {
            nav.Open(page.Id);
            Assert.Empty(SettingCatalog.Children(nav.Current));
        }
    }

    [Theory]
    [InlineData("PEAKXR_PAGE_NOPE")]
    [InlineData(null)]
    // A refill that names the page on show, or its category's button, must not close Advanced or jump to the top.
    [InlineData(Turning)]
    [InlineData(SettingCatalog.ComfortPage)]
    public void Open_UnknownOrCurrentPage_KeepsAdvancedAndScroll(string id)
    {
        var nav = new SettingsNav();
        nav.Open(Turning);
        nav.ToggleAdvanced();
        nav.Scroll = 300f;

        nav.Open(id);

        Assert.Equal(Turning, nav.Current);
        Assert.True(nav.AdvancedOpen);
        Assert.Equal(300f, nav.Scroll);
    }

    [Fact]
    public void Open_AnotherPage_ResetsAdvancedAndScroll()
    {
        var nav = new SettingsNav();
        nav.Open(Turning);
        nav.ToggleAdvanced();
        nav.Scroll = 300f;

        nav.Open(SettingCatalog.GraphicsPage);

        Assert.Equal(SettingCatalog.GraphicsPage, nav.Current);
        Assert.False(nav.AdvancedOpen);
        Assert.Equal(0f, nav.Scroll);
    }

    [Fact]
    public void ToggleAdvanced_FlipsAndKeepsScroll()
    {
        var nav = new SettingsNav();
        nav.Open(Turning);
        nav.Scroll = 80f;

        nav.ToggleAdvanced();
        Assert.True(nav.AdvancedOpen);
        Assert.Equal(80f, nav.Scroll);

        nav.ToggleAdvanced();
        Assert.False(nav.AdvancedOpen);
        Assert.Equal(80f, nav.Scroll);
    }
}
