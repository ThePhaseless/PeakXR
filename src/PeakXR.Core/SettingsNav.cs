namespace PeakXR.Core;

/// <summary>
/// Which VR tab page is on show, over <see cref="SettingCatalog"/> page ids. The navigation row shows only
/// <see cref="Title"/> and a fixed BACK, which goes up one level; no breadcrumb, so the row stays short.
/// </summary>
public sealed class SettingsNav
{
    public string Current { get; private set; } = SettingCatalog.MainPage;

    /// <summary>Whether the current page's Advanced rows are shown.</summary>
    public bool AdvancedOpen { get; private set; }

    /// <summary>The page's scroll offset, stored by the UI so a refill keeps it.</summary>
    public float Scroll { get; set; }

    public string Title => SettingCatalog.Page(Current).Title;

    /// <summary>Shows another page from its top with Advanced closed. An unknown id, or the page already on show,
    /// changes nothing: a refill that names the current page keeps the expander and the scroll offset.</summary>
    public void Open(string id)
    {
        if (id == Current || SettingCatalog.Page(id) == null)
            return;
        Current = id;
        Reset();
    }

    /// <summary>Up one level; nothing on the main page.</summary>
    public void Back()
    {
        string parent = SettingCatalog.Page(Current).Parent;
        if (parent == null)
            return;
        Current = parent;
        Reset();
    }

    public void ToggleAdvanced() => AdvancedOpen = !AdvancedOpen;

    void Reset()
    {
        AdvancedOpen = false;
        Scroll = 0f;
    }
}
