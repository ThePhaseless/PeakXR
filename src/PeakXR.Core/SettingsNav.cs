namespace PeakXR.Core;

/// <summary>
/// Which VR tab page is on show, over <see cref="SettingCatalog"/> page ids. Always a page with rows of its own: a
/// category's button opens its first page, so the page never shows a bare list of links.
/// </summary>
public sealed class SettingsNav
{
    public string Current { get; private set; } = SettingCatalog.DefaultPage;

    /// <summary>Whether the current page's Advanced rows are shown.</summary>
    public bool AdvancedOpen { get; private set; }

    /// <summary>The page's scroll offset, stored by the UI so a refill keeps it.</summary>
    public float Scroll { get; set; }

    public string Title => SettingCatalog.Page(Current).Title;

    /// <summary>Shows another page from its top with Advanced closed; a page with children gives its first leaf. An
    /// unknown id, or the page already on show, changes nothing: a refill that names the current page keeps the
    /// Advanced rows and the scroll offset.</summary>
    public void Open(string id)
    {
        while (SettingCatalog.Children(id) is { Count: > 0 } children)
            id = children[0].Id;
        if (id == Current || SettingCatalog.Page(id) == null)
            return;
        Current = id;
        AdvancedOpen = false;
        Scroll = 0f;
    }

    public void ToggleAdvanced() => AdvancedOpen = !AdvancedOpen;
}
