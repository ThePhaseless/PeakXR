using System;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.UI.Common;
using Zorro.Settings;

namespace PeakXR.UI.Settings;

/// <summary>One entry of the section list.</summary>
internal sealed class SettingsSection
{
    /// <summary>A catalog category's id, or <see cref="SettingsSections.IdOf"/> for a tab of the game's strip.</summary>
    public string Id { get; init; }

    public string Title { get; init; }

    /// <summary>The game's sprite; null for another mod's tab, which shows a letter.</summary>
    public string Icon { get; init; }

    public string IconFallback { get; init; }

    /// <summary>The strip's button; null for one of the mod's own sections.</summary>
    public SettingsTABSButton Tab { get; init; }

    /// <summary>Another mod's tab that fills the game's page by itself: the entry leads there and has no rows.</summary>
    public bool OwnPage { get; init; }
}

/// <summary>
/// What the settings window lists: the tabs of the game's own strip with the settings the game would show on each, then
/// the mod's sections. Names are read again on every gather, in the language the game has now.
/// </summary>
internal sealed class SettingsSections
{
    private const string PlayersFallback = "ScoutHiker";

    private static readonly HashSet<string> Warned = new(StringComparer.Ordinal);
    private readonly HashSet<string> used = new(StringComparer.Ordinal);

    public List<SettingsSection> Sections { get; } = new();

    /// <summary>The lines of the list, headings included.</summary>
    public List<SettingItem> Items { get; } = new();

    /// <summary>The strip's name of a section, as <see cref="SettingsPlace.Target"/> takes it.</summary>
    internal static string IdOf(SettingsCategory category) => "tab." + category;

    /// <summary>Every sprite the window can show, to be picked up when the scene that has it loads.</summary>
    internal static void WantIcons()
    {
        var names = new List<string> { PlayersFallback };
        foreach (SettingsCategory category in Enum.GetValues(typeof(SettingsCategory)))
            names.Add(IconOf(category));
        foreach (var page in SettingCatalog.Children(SettingCatalog.MainPage))
            names.Add(page.Icon);
        GameSprites.Want(names.ToArray());
    }

    /// <summary>The tab of <paramref name="category"/> that the flat menu would show; null for none.</summary>
    internal static SettingsTABSButton TabOf(SharedSettingsMenu menu, SettingsCategory category)
    {
        foreach (var tab in TabsOf(menu))
            if (tab.category == category)
                return tab;
        return null;
    }

    /// <summary>The strip's tabs in its own order, without those the game or a mod has switched off. Their own state,
    /// not the hierarchy's: the strip itself is off while the window shows. And not the strip's own list, which is
    /// empty until its first <c>Start</c>.</summary>
    internal static List<SettingsTABSButton> TabsOf(SharedSettingsMenu menu)
    {
        var tabs = new List<SettingsTABSButton>();
        var strip = UISettingsFeature.TabsRef(menu);
        if (strip == null)
            return tabs;
        strip.GetComponentsInChildren(true, tabs);
        tabs.RemoveAll(tab => !tab.gameObject.activeSelf);
        return tabs;
    }

    /// <summary>A mod's tab with no setting of its own: the mod fills the game's page itself.</summary>
    internal static bool HasOwnPage(SettingsCategory category)
    {
        if (category == VRTab.Category)
            return false;
        var name = category.ToString();
        foreach (var setting in GameHandler.Instance.SettingsHandler.GetAllSettings())
            if (CategoryOf(setting) == name)
                return false;
        return true;
    }

    /// <summary>The game's comparison is by name. Null for a setting that is not shown or that throws: nobody can say
    /// where that one belongs.</summary>
    internal static string CategoryOf(Setting setting)
    {
        if (setting is not IExposedSetting exposed)
            return null;
        try
        {
            return exposed.GetCategory();
        }
        catch (Exception e)
        {
            var type = setting.GetType().Name;
            if (Warned.Add(type))
                Plugin.Log.LogWarning(
                    $"[ui.settings] {type} has no category and is left out: {e.GetBaseException().Message}"
                );
            return null;
        }
    }

    /// <summary>Reads everything again. On the monitor (<paramref name="world"/> false) only the mod's sections, always
    /// the whole list: the game's tabs are the game's own there.</summary>
    internal void Gather(SharedSettingsMenu menu, bool world)
    {
        Sections.Clear();
        Items.Clear();
        used.Clear();
        var view = world ? VRTab.Place.View : SettingsView.All;
        if (world)
            GatherTabs(menu, view == SettingsView.All);
        var groups = VRTab.BuildGroups();
        foreach (var category in SettingCatalog.Children(SettingCatalog.MainPage))
        {
            var pages = groups.FindAll(g => SettingCatalog.CategoryOf(g.Key) == category.Id);
            if (pages.Count == 0)
                continue;
            Sections.Add(
                new SettingsSection
                {
                    Id = category.Id,
                    Title = category.Title,
                    Icon = category.Icon,
                    IconFallback = category.Id == SettingCatalog.BodyPage ? PlayersFallback : null,
                }
            );
            if (view == SettingsView.All)
                GatherPages(category, pages);
        }
        if (view != SettingsView.All)
            GatherView(view);
    }

    private void GatherTabs(SharedSettingsMenu menu, bool rows)
    {
        bool capitals = RowStyle.CapitalsKept;
        var settings = new List<(string Category, Setting Setting)>();
        foreach (var setting in GameHandler.Instance.SettingsHandler.GetAllSettings())
            if (CategoryOf(setting) is { } category)
                settings.Add((category, setting));
        var seen = new HashSet<SettingsCategory> { VRTab.Category };
        foreach (var tab in TabsOf(menu))
        {
            if (!seen.Add(tab.category))
                continue;
            var name = tab.category.ToString();
            var own = settings.FindAll(s => s.Category == name);
            var section = new SettingsSection
            {
                Id = IdOf(tab.category),
                Title = SettingText.Sentence(
                    tab.text != null ? LookKit.GameText(tab.text) : name,
                    capitals
                ),
                Icon = IconOf(tab.category),
                Tab = tab,
                OwnPage = own.Count == 0,
            };
            Sections.Add(section);
            if (!rows || section.OwnPage)
                continue;
            Head(ItemKind.Section, section.Id, null, section.Title);
            foreach (var (_, setting) in own)
                Row(setting, section.Id, null);
        }
    }

    /// <summary>A category with several pages has a small heading over each; a category that is a page itself carries
    /// the button on its own heading.</summary>
    private void GatherPages(SettingPage category, List<VRGroup> pages)
    {
        var top = Head(ItemKind.Section, category.Id, null, category.Title);
        foreach (var group in pages)
        {
            var head = top;
            if (!group.Bare && group.Key != category.Id)
            {
                head = Head(ItemKind.Page, category.Id, group.Key, group.Title);
                head.Note = SettingCatalog.Page(group.Key).Hint;
            }
            foreach (var row in group.Rows)
                Row(row, category.Id, group.Key);
            if (group.More.Count == 0)
                continue;
            var key = group.Key;
            bool open = VRTab.Place.MoreOpen(key);
            head.Button = group.MoreText;
            head.ButtonOn = open;
            head.Clicked = () =>
            {
                VRTab.Place.ToggleMore(key);
                Guide.GuideRows.Rebuild();
            };
            if (open)
                foreach (var row in group.More)
                    Row(row, category.Id, key, advanced: true);
        }
    }

    /// <summary>The setup's steps and the choices before a practice are parts of Help, which stays lit.</summary>
    private void GatherView(SettingsView view)
    {
        var (title, hint, rows) = VRTab.ViewRows(view);
        var head = new SettingItem("view." + view, ItemKind.Section, SettingCatalog.HelpPage, null)
        {
            Title = title,
            Note = hint,
        };
        Items.Add(head);
        foreach (var row in rows)
            Row(row, SettingCatalog.HelpPage, null, setup: true);
    }

    private SettingItem Head(ItemKind kind, string section, string page, string title)
    {
        var item = new SettingItem(
            kind == ItemKind.Section ? "section." + section : "page." + page,
            kind,
            section,
            page
        )
        {
            Title = title,
        };
        Items.Add(item);
        return item;
    }

    private void Row(
        Setting setting,
        string section,
        string page,
        bool advanced = false,
        bool setup = false
    )
    {
        var kind = setting switch
        {
            Guide.GuideRow => ItemKind.Action,
            InfoRow => ItemKind.Info,
            _ => ItemKind.Setting,
        };
        Items.Add(
            new SettingItem(SettingItem.IdOf(setting, used, setup), kind, section, page)
            {
                Advanced = advanced,
                First = Items[Items.Count - 1].Kind is ItemKind.Section or ItemKind.Page,
                Setting = setting,
            }
        );
    }

    private static string IconOf(SettingsCategory category) =>
        category switch
        {
            SettingsCategory.General => "ScoutCampfire",
            SettingsCategory.Controls => "Reticle_Hand",
            SettingsCategory.Accessibility => "Revive",
            SettingsCategory.Graphics => "PeakIcon",
            SettingsCategory.Audio => "AudioIcon3",
            _ => null,
        };
}
