using System;
using System.Collections.Generic;

namespace PeakXR.Core;

/// <summary>What the settings window shows: the whole list, one of the setup's two steps, or the comfort choices before
/// a practice.</summary>
public enum SettingsView
{
    All,
    Setup,
    SetupBelt,
    Practice,
}

/// <summary>
/// Where the player is in the settings window. It outlives the window, so a reopened menu, the other form of the window
/// or a refill comes back to the same place. The place is a row and how far it is scrolled past, not an offset: rows
/// that open above it, another width or another text size leave it on the same row.
/// </summary>
public sealed class SettingsPlace
{
    readonly HashSet<string> more = new(StringComparer.Ordinal);
    string search = "";
    float past;

    public SettingsView View { get; set; }

    /// <summary>What is typed under "Find a setting"; never null.</summary>
    public string Search
    {
        get => search;
        set => search = value ?? "";
    }

    /// <summary>The section or page the next fill goes to; null to keep the place.</summary>
    public string Target { get; private set; }

    /// <summary>The id of the row at the top of the view; null before the list was ever shown.</summary>
    public string Row { get; private set; }

    public bool IsSetup => View is SettingsView.Setup or SettingsView.SetupBelt;

    /// <summary>Whether the comfort choices before a practice are shown. Off ends only that view.</summary>
    public bool Practising
    {
        get => View == SettingsView.Practice;
        set
        {
            if (value)
                View = SettingsView.Practice;
            else if (Practising)
                View = SettingsView.All;
        }
    }

    /// <summary>Whether the page's Advanced rows are shown.</summary>
    public bool MoreOpen(string page) => more.Contains(page);

    public void ToggleMore(string page)
    {
        if (!more.Remove(page))
            more.Add(page);
    }

    /// <summary>Sends the next fill to a section or page; <see cref="SettingCatalog.MainPage"/> means
    /// <see cref="SettingCatalog.DefaultPage"/>.</summary>
    public void GoTo(string pageId) =>
        Target = pageId == SettingCatalog.MainPage ? SettingCatalog.DefaultPage : pageId;

    /// <summary>A click on a section: leaves any other view and the search.</summary>
    public void Open(string sectionOrPage)
    {
        View = SettingsView.All;
        Search = "";
        GoTo(sectionOrPage);
    }

    /// <summary>Leaves the setup. In any other view it changes nothing, so a section the player clicked to leave the
    /// setup is kept.</summary>
    public void EndSetup(bool firstRun)
    {
        if (!IsSetup)
            return;
        View = SettingsView.All;
        GoTo(firstRun ? SettingCatalog.MainPage : SettingCatalog.HelpPage);
    }

    /// <summary>Remembers the place of a list with these row <paramref name="ids"/>. The list is where it was sent, so
    /// <see cref="Target"/> ends. An empty list keeps the place it had.</summary>
    public void Keep(RowStack rows, IReadOnlyList<string> ids, float scroll)
    {
        int row = rows.At(scroll);
        if (row < 0)
            return;
        Row = ids[row];
        past = scroll - rows.Offset(row);
        Target = null;
    }

    /// <summary>The scroll that brings the place back; the top for a row that is not in the list, such as one of the
    /// game's on the monitor. The caller clamps it to the list's end.</summary>
    public float Scroll(RowStack rows, IReadOnlyList<string> ids)
    {
        for (int i = 0; i < ids.Count; i++)
        {
            if (ids[i] == Row)
                return rows.Offset(i) + Math.Clamp(past, 0f, rows.Height(i));
        }
        return 0f;
    }
}
