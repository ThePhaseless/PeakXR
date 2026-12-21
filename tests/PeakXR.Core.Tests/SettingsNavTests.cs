namespace PeakXR.Core.Tests;

public class SettingsNavTests
{
    const string Turning = "PEAKXR_PAGE_COMFORT_TURNING";

    [Fact]
    public void StartsOnTheMainPage()
    {
        var nav = new SettingsNav();
        Assert.Equal(SettingCatalog.MainPage, nav.Current);
        Assert.False(nav.AdvancedOpen);
        Assert.Equal(0f, nav.Scroll);
        Assert.Equal(SettingCatalog.Page(SettingCatalog.MainPage).Title, nav.Title);
    }

    [Fact]
    public void Open_CategoryThenSubcategory_BackGoesUpOneLevelEach()
    {
        var nav = new SettingsNav();
        nav.Open(SettingCatalog.ComfortPage);
        Assert.Equal(SettingCatalog.ComfortPage, nav.Current);
        Assert.Equal("Comfort", nav.Title);

        nav.Open(Turning);
        Assert.Equal(Turning, nav.Current);
        Assert.Equal("Turning and vignette", nav.Title);

        nav.Back();
        Assert.Equal(SettingCatalog.ComfortPage, nav.Current);
        nav.Back();
        Assert.Equal(SettingCatalog.MainPage, nav.Current);
    }

    [Fact]
    public void Open_UnknownId_StaysPut()
    {
        var nav = new SettingsNav();
        nav.Open(Turning);
        nav.ToggleAdvanced();
        nav.Scroll = 120f;

        nav.Open("PEAKXR_PAGE_NOPE");
        nav.Open(null);

        Assert.Equal(Turning, nav.Current);
        Assert.True(nav.AdvancedOpen);
        Assert.Equal(120f, nav.Scroll);
    }

    [Fact]
    public void Open_CurrentPage_KeepsAdvancedAndScroll()
    {
        // A refill that names the page on show must not close the expander or jump to the top.
        var nav = new SettingsNav();
        nav.Open(Turning);
        nav.ToggleAdvanced();
        nav.Scroll = 300f;

        nav.Open(Turning);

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
    public void Back_ResetsAdvancedAndScroll()
    {
        var nav = new SettingsNav();
        nav.Open(Turning);
        nav.ToggleAdvanced();
        nav.Scroll = 300f;

        nav.Back();

        Assert.Equal(SettingCatalog.ComfortPage, nav.Current);
        Assert.False(nav.AdvancedOpen);
        Assert.Equal(0f, nav.Scroll);
    }

    [Fact]
    public void Back_OnMain_DoesNothing()
    {
        var nav = new SettingsNav { Scroll = 50f };
        nav.ToggleAdvanced();

        nav.Back();

        Assert.Equal(SettingCatalog.MainPage, nav.Current);
        Assert.True(nav.AdvancedOpen);
        Assert.Equal(50f, nav.Scroll);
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

    [Fact]
    public void Graphics_IsALeafCategory_OpenFromMainAndBackToMain()
    {
        var nav = new SettingsNav();
        nav.Open(SettingCatalog.GraphicsPage);
        Assert.Equal("Graphics", nav.Title);
        Assert.Empty(SettingCatalog.Children(SettingCatalog.GraphicsPage));

        nav.Back();
        Assert.Equal(SettingCatalog.MainPage, nav.Current);
    }

    [Fact]
    public void SetupPage_BackGoesToHelp()
    {
        var nav = new SettingsNav();
        nav.Open(SettingCatalog.SetupPage);
        nav.Back();
        Assert.Equal(SettingCatalog.HelpPage, nav.Current);
    }
}
