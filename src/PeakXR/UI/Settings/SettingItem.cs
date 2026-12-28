using System;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.UI.Common;
using PeakXR.UI.Guide;
using TMPro;
using UnityEngine;
using Zorro.Settings;

namespace PeakXR.UI.Settings;

/// <summary>What one line of the settings list is.</summary>
internal enum ItemKind
{
    /// <summary>A section's heading.</summary>
    Section,

    /// <summary>A page's small heading inside a section.</summary>
    Page,
    Setting,

    /// <summary>A <see cref="GuideRow"/>: a label and a button.</summary>
    Action,

    /// <summary>An <see cref="InfoRow"/>: text only.</summary>
    Info,
}

/// <summary>
/// Everything a row draws except the live value. Rows are kept over openings, so each remembers the face it was drawn
/// from; a different one now means the row has to be measured and built again.
/// </summary>
/// <param name="Red">A lock, a restart note or a failure, above <paramref name="Note"/>.</param>
/// <param name="Choices">The captions as the setting returns them, one per line; null when it has none.</param>
/// <param name="Text">An info row's text, in <paramref name="TextColor"/>.</param>
/// <param name="Button">Caption of an action's or a heading's button; null for none.</param>
/// <param name="Back">The button leads back or stops: red instead of green.</param>
/// <param name="On">The button is lit: what it opens is open.</param>
internal readonly record struct RowFace(
    string Label,
    string Note,
    string Red,
    bool Locked,
    string Choices,
    string Text,
    Color TextColor,
    string Button,
    bool Back,
    bool On
);

/// <summary>What all rows of a list share. A changed style makes every view and height stale. It says nothing about a
/// wall in front of the menu, which can come after the rows (<see cref="LookKit.FollowWall"/>).</summary>
/// <param name="Width">A row's width, in the rows' own units.</param>
/// <param name="Stacked">The control goes under the label.</param>
/// <param name="KeepCapitals">The language keeps the game's capitals (<see cref="SettingText.Sentence"/>).</param>
/// <param name="LockNote">The game's own line on a setting that only the main menu can change.</param>
internal readonly record struct RowStyle(
    TMP_FontAsset Font,
    float Width,
    bool Stacked,
    bool KeepCapitals,
    string LockNote
)
{
    /// <summary>German nouns need their capitals and Turkish has its own i, so their texts stay as the game has
    /// them.</summary>
    public static bool CapitalsKept =>
        LocalizedText.CURRENT_LANGUAGE
            is LocalizedText.Language.German
                or LocalizedText.Language.Turkish;

    /// <summary>The style of rows this wide in <paramref name="menu"/>, in the language the game has now.</summary>
    public static RowStyle Of(SharedSettingsMenu menu, float width)
    {
        bool capitals = CapitalsKept;
        var cell = menu.m_settingsCellPrefab.GetComponent<SettingsUICell>();
        var note =
            cell.onlyOnMainMenu != null
                ? cell.onlyOnMainMenu.GetComponentInChildren<TMP_Text>(true)
                : null;
        return new RowStyle(
            cell.m_text.font,
            width,
            SettingsWindowLayout.Stacked(width),
            capitals,
            note != null ? SettingText.Sentence(LookKit.GameText(note), capitals) : ""
        );
    }
}

/// <summary>One line of the settings list. It outlives its view and the menu's openings.</summary>
internal sealed class SettingItem
{
    // Rows already logged as failed in this launch.
    private static readonly HashSet<string> Logged = new(StringComparer.Ordinal);

    public SettingItem(string id, ItemKind kind, string section, string page)
    {
        Id = id;
        Kind = kind;
        Section = section;
        Page = page;
    }

    /// <summary>The same line on every fill, and the seed of its shapes.</summary>
    public string Id { get; }

    public ItemKind Kind { get; }

    /// <summary>Id of the section it is in.</summary>
    public string Section { get; }

    /// <summary>Id of the page it is on; null in a section without pages.</summary>
    public string Page { get; }

    /// <summary>One of the rows a page's button opens.</summary>
    public bool Advanced { get; init; }

    /// <summary>First under a heading: no line above it.</summary>
    public bool First { get; set; }

    /// <summary>The object of the last fill; null for a heading.</summary>
    public Setting Setting { get; set; }

    /// <summary>A heading's text, the line under it (null for none), its button's caption (null for none), whether that
    /// is lit, and what it does.</summary>
    public string Title { get; set; }
    public string Note { get; set; }
    public string Button { get; set; }
    public bool ButtonOn { get; set; }
    public Action Clicked { get; set; }

    /// <summary>In the rows' units; 0 until <see cref="SettingRow.Measure"/>. A build that fails changes it.</summary>
    public float Height { get; set; }

    /// <summary>Null until built.</summary>
    public SettingRow View { get; set; }

    /// <summary>The face that <see cref="Height"/> and <see cref="View"/> come from.</summary>
    public RowFace Drawn { get; set; }

    /// <summary>Compare the row with its setting again on the next frame.</summary>
    public bool Stale { get; set; }

    /// <summary>It has a control that can be used, so a gamepad stops here (<see cref="RowStack.SetStop"/>).</summary>
    public bool Stop { get; set; }

    /// <summary>Why this row cannot be drawn; null when it can. Cleared to try again.</summary>
    public string Failure { get; set; }

    /// <summary>From now on this is a plain row. Logged once per launch.</summary>
    public void Fail(string reason)
    {
        Failure = reason;
        if (Logged.Add(Id))
            Plugin.Log.LogWarning(
                $"[ui.settings] Row {(Setting != null ? Setting.GetType().Name : Id)} failed: {reason}"
            );
    }

    /// <summary>The id of a setting's line. <paramref name="used"/> holds the ids of this fill: a mod can register
    /// several settings of one class, and the second and later get "#2", "#3".</summary>
    public static string IdOf(Setting setting, HashSet<string> used, bool setup = false)
    {
        var id = setting switch
        {
            IConfigRow row => (setup ? "setup." : "")
                + row.Entry.Definition.Section
                + "."
                + row.Entry.Definition.Key,
            GuideRow { Action: GuideAction.Run } guide => "button." + guide.GetDisplayName(),
            GuideRow { Action: GuideAction.Demo } guide => "guide." + guide.Topic,
            GuideRow guide => "guide." + guide.Action,
            InfoRow info => "info." + info.NameKey,
            _ => "game." + setting.GetType().FullName,
        };
        var free = id;
        for (int n = 2; !used.Add(free); n++)
            free = id + "#" + n;
        return free;
    }
}
