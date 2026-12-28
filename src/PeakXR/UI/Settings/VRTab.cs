using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BepInEx.Configuration;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Render;
using PeakXR.UI.Common;
using PeakXR.VR;
using UnityEngine;
using Zorro.Settings;

namespace PeakXR.UI.Settings;

/// <summary>
/// The mod's part of the settings, generated from <see cref="Plugin.Settings"/> on every fill, so a feature only binds
/// config entries and never touches UI code. Sections and pages come from <see cref="SettingCatalog"/>; a page's Advanced
/// rows show only while the button on its heading is on. An entry the catalog does not list still shows, under Advanced
/// of a page picked by its section. Help holds the practice, the VR setup (opened once by ui.guide on the first VR
/// launch) and a read-only compatibility report. In a headset <see cref="SettingsWindow"/> lists it all beside the
/// game's own settings; on the monitor the game's strip gets a "VR" tab with only these.
/// </summary>
internal static class VRTab
{
    /// <summary>The settings menu compares categories by <c>ToString()</c>, so an unnamed enum value is a
    /// new tab without touching the enum (A/SharedSettingsMenu.cs:52).</summary>
    public const SettingsCategory Category = (SettingsCategory)100;

    public static readonly string CategoryName = Category.ToString();

    public const string TabKey = "PEAKXR_TAB";

    /// <summary>Description tag that keeps an entry out of the settings (internal state, calibration data).</summary>
    public const string HiddenTag = "Hidden";

    private const string CannotShow = "Can't be shown here.";

    // The report: working, failed, off.
    private static readonly Color Active = LookKit.Cream;
    private static readonly Color Failed = LookKit.Warn;
    private static readonly Color Muted = LookKit.Soft;

    private static readonly HashSet<ConfigEntryBase> badEntries = new();
    private static readonly Dictionary<ConfigEntryBase, Setting> rows = new();

    /// <summary>Rows shown read-only while their caption function returns text (<see cref="LockWhen"/>).</summary>
    private static readonly Dictionary<
        ConfigEntryBase,
        (object Value, Func<string> Caption)
    > holds = new();

    private sealed class Button
    {
        public string Key,
            Title,
            Text;
        public Action<Vector3, bool> Run;
        public Guide.GuideRow Row;
    }

    private static readonly Dictionary<ConfigEntryBase, Button> buttons = new();

    private static bool catalogLogged;

    /// <summary>The setup's rows were filled and it was not marked done since: "shown" means really filled, not only
    /// that <see cref="Place"/> says so.</summary>
    internal static bool SetupFilled { get; private set; }

    /// <summary>The first run opened the setup (ui.guide): leaving it returns to the default page, and Done to the
    /// title's main page.</summary>
    internal static bool SetupFirstRun;

    /// <summary>The setup was shown and closed in this launch: the practice need not ask the comfort choices
    /// again.</summary>
    internal static bool SetupSeenThisLaunch { get; private set; }

    /// <summary>Where the player is in the settings, in either form of the window; kept for the session, so the menu
    /// reopens where you left it.</summary>
    public static readonly SettingsPlace Place = new();

    /// <summary>A button row right after <paramref name="entry"/>'s row (a reset beside its switch). The action gets
    /// the row's position and whether the left hand clicked, for its cue.</summary>
    public static void AddButtonAfter(
        ConfigEntryBase entry,
        string key,
        string title,
        string text,
        Action<Vector3, bool> run
    ) =>
        buttons[entry] = new Button
        {
            Key = key,
            Title = title,
            Text = text,
            Run = run,
        };

    /// <summary>Adds <paramref name="entry"/>'s row and the button that follows it, if any.</summary>
    private static void AddRows(List<Setting> list, ConfigEntryBase entry)
    {
#pragma warning disable CA2000 // the window's list holds the row, as it holds every other
        if (Guarded(entry) is not { } row)
            return;
#pragma warning restore CA2000
        list.Add(row);
        if (!buttons.TryGetValue(entry, out var b))
            return;
        // Built on first show: the localisation table is only ready once the game runs.
        b.Row ??= new Guide.GuideRow(
            Guide.GuideAction.Run,
            GuideTopic.Count,
            Loc.Set(b.Key, b.Title),
            b.Text
        )
        {
            Run = b.Run,
        };
        list.Add(b.Row);
    }

    /// <summary>One entry whose row cannot be made costs one row, not the page.</summary>
    private static Setting Guarded(ConfigEntryBase entry)
    {
        try
        {
            return RowFor(entry);
        }
        catch (Exception e)
        {
            var def = entry.Definition;
            if (badEntries.Add(entry))
                Plugin.Log.LogWarning(
                    $"[ui.settings] Row {def.Section}.{def.Key} failed: {e.GetBaseException().Message}"
                );
            return new InfoRow(
                Loc.Set($"PEAKXR_CFG_{def.Section}_{def.Key}", SettingsRows.Prettify(def.Key)),
                CannotShow,
                LookKit.Warn
            );
        }
    }

    /// <summary>Keeps open rows in sync when an entry changes elsewhere, also while another row writes (a preset
    /// moves the rows beside it). Only the writing row's own entry is not echoed back into it: it shows
    /// the value already. Our controls refresh without an event of their own, so no second write starts.</summary>
    public static void OnSettingChanged(object sender, SettingChangedEventArgs e)
    {
        // Before the guard: the write that flips a hold comes from another row.
        ShowHolds();
        var def = e.ChangedSetting.Definition;
        // The menu's own size decides the window's scale and row heights.
        if (def.Section == "UI" && def.Key is "MenuWidth" or "MenuDistance" or "TextScale")
            SettingsWindow.RefitSoon();
        if (
            e.ChangedSetting != ConfigWriter.Writing
            && rows.TryGetValue(e.ChangedSetting, out var row)
            && row is IConfigRow configRow
        )
            configRow.Refresh();
    }

    /// <summary>Our window in the menu it was filled in last, while it is on show; else null.</summary>
    private static SettingsWindow OnShow() => SettingsWindow.On(Guide.GuideRows.Menu);

    /// <summary>Shows our settings at <paramref name="pageId"/> in <paramref name="menu"/>, an open one, from whatever it
    /// shows now. False when it has no such tab. Always fills: the caller may have changed the view.</summary>
    internal static bool Show(SharedSettingsMenu menu, string pageId)
    {
        if (menu == null || UISettingsFeature.TabsRef == null || SettingsWindow.Broken)
            return false;
        var tab = SettingsSections.TabOf(menu, Category);
        if (tab == null)
            return false;
        Place.GoTo(pageId);
        if (SettingsWindow.On(menu) is { } window)
            window.Refill();
        else
            UISettingsFeature.TabsRef(menu).Select(tab);
        return true;
    }

    /// <summary>Shows an open settings page in the form it has now (ui.world calls this once the menu is placed in, or put
    /// back from, the world). Without VR every settings menu, a closed one included, gets the game's own page back
    /// first, on the tab that was lit.</summary>
    public static void RelayIfShown()
    {
        if (UISettingsFeature.TabsRef == null)
            return;
        foreach (
            var menu in UnityEngine.Object.FindObjectsByType<SharedSettingsMenu>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None
            )
        )
        {
            var lit = VRSession.Active ? null : SettingsWindow.Restore(menu);
            var tabs = UISettingsFeature.TabsRef(menu);
            if (!menu.isActiveAndEnabled || tabs == null)
                continue;
            // A menu that was open when VR started has no VR tab yet.
            if (VRSession.Active)
                SettingsMenuEnablePatch.AddTab(menu);
            var tab = lit != null ? lit : tabs.selectedButton;
            if (
                SettingsWindow.On(menu) is { } window
                && window.World == SettingsWindow.InWorld(menu)
            )
                window.Refill();
            else if (tab != null)
                tabs.Select(tab);
        }
    }

    /// <summary>A step of the setup is on show in an open menu.</summary>
    internal static bool SetupOnShow => Place.IsSetup && OnShow() is { World: true };

    /// <summary>The belt sliders are in view, so the body slots are drawn whatever else hides them.</summary>
    internal static bool BeltOnShow =>
        OnShow() is { } window
        && (Place.View == SettingsView.SetupBelt && window.World || window.List.BeltInView);

    /// <summary>
    /// The setup was left (Done, Back, a section, the menu closing, VR stopping): its choices applied as they were
    /// made, so it counts as done. Sets <c>Guide.SetupDone</c> (the file saves itself, SaveOnConfigSet) and moves
    /// <see cref="Place"/> off it, unless the player already went elsewhere; never touches the menu. Does nothing unless it was really filled, so a
    /// second call does nothing.
    /// </summary>
    internal static void MarkSetupDone()
    {
        if (!SetupFilled)
            return;
        SetupFilled = false;
        var done = Guide.GuideFeature.SetupDone;
        if (done != null && !done.Value)
            done.Value = true;
        Place.EndSetup(SetupFirstRun);
        SetupFirstRun = false;
        SetupSeenThisLaunch = true;
    }

    /// <summary>The Done button: marks the setup done, then leaves it. After the first run the title's settings page
    /// goes back to the title's main page through its own Back button (A/MainMenuSettingsPage.cs:10,17-20); otherwise
    /// the window shows Help.</summary>
    internal static void FinishSetup()
    {
        bool firstRun = SetupFirstRun;
        MarkSetupDone();
        var menu = Guide.GuideRows.Menu;
        var page =
            firstRun && menu != null ? menu.GetComponentInParent<MainMenuSettingsPage>(true) : null;
        if (page != null && page.backButton != null)
            page.backButton.onClick.Invoke();
        else
            Guide.GuideRows.Rebuild();
    }

    /// <summary>Heading, hint and rows of a view other than the whole list.</summary>
    internal static (string Title, string Hint, List<Setting> Rows) ViewRows(SettingsView view)
    {
        if (view == SettingsView.Practice)
            return ("VR practice", null, Guide.GuideRows.Comfort(RowFor));
        bool belt = view == SettingsView.SetupBelt;
        return belt
            ? (
                "VR setup: item belt",
                "Hold the trigger on a slider and look down, and your belt moves as you drag.",
                SetupRows(SettingCatalog.SetupBeltKeys)
            )
            : (
                "VR setup",
                SettingCatalog.Page(SettingCatalog.SetupPage).Hint,
                SetupRows(SettingCatalog.SetupKeys)
            );
    }

    /// <summary>The one action of the view on show, beside Back: Start before a practice, Next and Done in the setup;
    /// null for the whole list. Built anew on each call.</summary>
    internal static Guide.GuideRow HeadAction()
    {
        if (Place.Practising)
            return new Guide.GuideRow(
                Guide.GuideAction.Begin,
                GuideTopic.Count,
                Loc.Set("PEAKXR_NAV_PRACTICE", "VR practice"),
                "Start"
            );
        if (!Place.IsSetup)
            return null;
        bool next = Place.View == SettingsView.Setup && HasBeltStep();
        return new Guide.GuideRow(
            Guide.GuideAction.Run,
            GuideTopic.Count,
            Loc.Set("PEAKXR_NAV_SETUP", "VR setup"),
            next ? "Next" : "Done"
        )
        {
            Run = (_, _) =>
            {
                if (next)
                    ShowBeltStep();
                else
                    FinishSetup();
            },
        };
    }

    /// <summary>After every fill of the window: notes that the setup was shown, which only the headset's form can. Once per
    /// launch, when every feature has installed, logs the settings the catalog does not know (they show under Advanced
    /// of a page picked by their section).</summary>
    public static void Filled(bool world)
    {
        if (world && Place.IsSetup)
            SetupFilled = true;
        if (!catalogLogged)
        {
            catalogLogged = true;
            var unknown = new List<string>();
            foreach (var pair in Plugin.Settings)
                if (
                    !IsHidden(pair.Value)
                    && !SettingCatalog.Of(pair.Key.Section, pair.Key.Key).IsKnown
                )
                    unknown.Add(pair.Key.Section + "." + pair.Key.Key);
            if (unknown.Count > 0)
                Plugin.Log.LogInfo(
                    "[ui.settings] not in the catalog (shown under Advanced): "
                        + string.Join(", ", unknown)
                );
        }
    }

    /// <summary>One group per catalog page that has rows in this launch, in catalog order: its rows, and those its
    /// heading's button opens.</summary>
    public static List<VRGroup> BuildGroups()
    {
        Loc.Set(TabKey, "VR");
        var main = new Dictionary<string, List<ConfigEntryBase>>(StringComparer.Ordinal);
        var more = new Dictionary<string, List<ConfigEntryBase>>(StringComparer.Ordinal);
        foreach (var placement in SettingCatalog.Rows)
        {
            var def = new ConfigDefinition(placement.Section, placement.Key);
            if (
                Plugin.Settings.ContainsKey(def)
                && Plugin.Settings[def] is { } entry
                && !IsHidden(entry)
            )
                Put(placement.Tier == SettingTier.Main ? main : more, placement.Page, entry);
        }
        // Bind order for what the catalog does not know: a new feature's settings still reach the player.
        foreach (var pair in Plugin.Settings)
            if (!IsHidden(pair.Value))
            {
                var placement = SettingCatalog.Of(pair.Key.Section, pair.Key.Key);
                if (!placement.IsKnown)
                    Put(more, placement.Page, pair.Value);
            }

        var groups = new List<VRGroup>();
        foreach (var page in SettingCatalog.Pages)
        {
            if (SettingCatalog.Children(page.Id).Count > 0)
                continue;
            var group = new VRGroup(page.Id, page.Title);
            if (page.Id == SettingCatalog.GuidePage)
            {
                if (Guide.GuideRows.Shown)
                {
                    Guide.GuideRows.AppendAll(group.Rows);
                    group.Split(
                        "Demos",
                        row => row is Guide.GuideRow { Action: Guide.GuideAction.Demo }
                    );
                }
            }
            else if (page.Id == SettingCatalog.SetupPage)
            {
                if (Guide.GuideRows.Shown)
                {
                    group.Bare = true;
                    group.Rows.Add(SetupRow());
                }
            }
            else if (page.Id == SettingCatalog.CompatPage)
            {
                int failed = AppendCompat(group.Rows);
                group.Split(
                    "Report",
                    row => row is InfoRow info && info.Color != Failed && !IsRuntime(info)
                );
                if (failed > 0)
                    group.Title = $"{page.Title} ({failed})";
            }
            else
            {
                if (main.TryGetValue(page.Id, out var list))
                    foreach (var entry in list)
                        AddRows(group.Rows, entry);
                if (more.TryGetValue(page.Id, out var extra))
                {
                    group.MoreText = "Advanced";
                    foreach (var entry in extra)
                        AddRows(group.More, entry);
                }
            }
            if (group.Rows.Count > 0 || group.More.Count > 0)
                groups.Add(group);
        }
        return groups;
    }

    /// <summary>The setup has a belt step: the sliders exist and there is a belt to set.</summary>
    private static bool HasBeltStep() =>
        Inventory.InventoryConfig.Instance.BodySlots
        && SettingCatalog.SetupBeltKeys.Any(k =>
            Plugin.Settings.ContainsKey(new ConfigDefinition(k.Section, k.Key))
        );

    private static void ShowBeltStep()
    {
        Place.View = SettingsView.SetupBelt;
        Guide.GuideRows.Rebuild();
    }

    /// <summary>The row in Help that opens the setup again.</summary>
    private static Guide.GuideRow SetupRow() =>
        new(
            Guide.GuideAction.Run,
            GuideTopic.Count,
            Loc.Set("PEAKXR_NAV_SETUP", "VR setup"),
            "Open"
        )
        {
            Run = (_, _) =>
            {
                Place.View = SettingsView.Setup;
                Guide.GuideRows.Rebuild();
            },
        };

    /// <summary>One step of the setup through the usual rows. Foveated rendering only where it is offered (the GPU has a
    /// per-tile shading rate), the graphics rows only with render.fixes.</summary>
    private static List<Setting> SetupRows(IReadOnlyList<(string Section, string Key)> keys)
    {
        var list = new List<Setting>();
        bool render = FeatureManager.IsActive<RenderFixesFeature>();
        foreach (var (section, key) in keys)
        {
            if (
                section == "Render"
                && (!render || (key == "Foveation" && !RenderFixesFeature.FoveationOffered))
            )
                continue;
            var def = new ConfigDefinition(section, key);
            if (
                Plugin.Settings.ContainsKey(def)
                && Plugin.Settings[def] is { } entry
                && !IsHidden(entry)
            )
                AddRows(list, entry);
        }
        return list;
    }

    private static void Put(
        Dictionary<string, List<ConfigEntryBase>> into,
        string page,
        ConfigEntryBase entry
    )
    {
        if (!into.TryGetValue(page, out var list))
            into[page] = list = new List<ConfigEntryBase>();
        list.Add(entry);
    }

    private const string RuntimeKey = "PEAKXR_RUNTIME";

    private static bool IsRuntime(InfoRow row) =>
        string.Equals(row.NameKey, RuntimeKey, StringComparison.Ordinal);

    /// <summary>The runtime, then every feature with failed ones first; returns how many failed.</summary>
    private static int AppendCompat(List<Setting> result)
    {
        result.Add(
            new InfoRow(
                Loc.Set(RuntimeKey, "Runtime"),
                RuntimeText(),
                VRSession.Active ? Active : Muted
            )
        );
        int failed = 0;
        // Failed features first, so a broken install is visible without scrolling.
        foreach (
            var feature in FeatureManager
                .Features.OrderBy(f => f.State == FeatureState.Failed ? 0 : 1)
                .ThenBy(f => f.Order)
                .ThenBy(f => f.Id, StringComparer.Ordinal)
        )
        {
            var text =
                feature.FailureReason == null
                    ? feature.State.ToString()
                    : $"{feature.State}: {feature.FailureReason}";
            var color = feature.State switch
            {
                // Active with a reason: degraded by patch errors (PatchGuard).
                FeatureState.Active => feature.FailureReason == null ? Active : Failed,
                FeatureState.Failed => Failed,
                _ => Muted,
            };
            if (feature.State == FeatureState.Failed)
                failed++;
            result.Add(
                new InfoRow(Loc.Set("PEAKXR_FEATURE_" + feature.Id, feature.Id), text, color)
            );
        }
        return failed;
    }

    /// <summary>Requested runtime, whether it is rendering, the XR device name when there is one, and why the preloader
    /// started it (detected or forced, #260).</summary>
    private static string RuntimeText()
    {
        var requested = VRSession.Requested;
        if (requested == VRRuntime.Disabled)
            return "Flat (VR disabled)";
        var device = UnityEngine.XR.XRSettings.loadedDeviceName;
        var state =
            (VRSession.Active ? "rendering" : "not rendering")
            + $" ({VRSession.Start.ToString().ToLowerInvariant()})";
        return string.IsNullOrEmpty(device)
            ? $"{requested}, {state}"
            : $"{requested} ({device}), {state}";
    }

    internal static bool IsHidden(ConfigEntryBase entry)
    {
        var tags = entry.Description?.Tags;
        if (tags == null)
            return false;
        foreach (var tag in tags)
            if (tag is string s && string.Equals(s, HiddenTag, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    /// <summary>Shows <paramref name="entry"/>'s row read-only at <paramref name="heldValue"/> while
    /// <paramref name="caption"/> returns text, the red line on that row (the MSAA row while foveation holds it at
    /// 1). The setting itself is never written.</summary>
    public static void LockWhen(ConfigEntryBase entry, object heldValue, Func<string> caption) =>
        holds[entry] = (heldValue, caption);

    /// <summary>Has every built row whose hold began or ended drawn again. One comparison per hold per setting change,
    /// nothing per frame.</summary>
    private static void ShowHolds()
    {
        if (holds.Count == 0 || OnShow() is not { } window)
            return;
        foreach (var entry in holds.Keys)
            if (rows.TryGetValue(entry, out var row) && row is ChoiceRow choice)
                window.List.HoldChanged(choice);
    }

    internal static Setting RowFor(ConfigEntryBase entry)
    {
        if (rows.TryGetValue(entry, out var cached))
            return cached;

        var type = entry.SettingType;
        var acceptable = entry.Description?.AcceptableValues;
        var acceptableType = acceptable?.GetType();
        var generic = acceptableType is { IsGenericType: true }
            ? acceptableType.GetGenericTypeDefinition()
            : null;
        var hasRange = generic == typeof(AcceptableValueRange<>);
        var hasList = generic == typeof(AcceptableValueList<>);
        var placement = SettingCatalog.Of(entry.Definition.Section, entry.Definition.Key);
        var nameKey = Loc.Set(
            $"PEAKXR_CFG_{entry.Definition.Section}_{entry.Definition.Key}",
            placement.Label ?? SettingsRows.Prettify(entry.Definition.Key)
        );

        Setting row = placement.Steps is { } steps
            ? StepRow(entry, nameKey, steps)
            : SettingsRows.Classify(
                type,
                hasRange,
                hasList,
                TomlTypeConverter.CanConvert(type)
            ) switch
            {
                RowKind.Toggle => new ChoiceRow(entry, nameKey, new object[] { false, true }, null),
                RowKind.Choice when hasList => ListRow(
                    entry,
                    nameKey,
                    acceptableType.GetProperty("AcceptableValues")?.GetValue(acceptable) as Array
                ),
                RowKind.Choice => EnumRow(entry, nameKey),
                RowKind.Slider => new SliderRow(
                    entry,
                    nameKey,
                    Convert.ToSingle(
                        acceptableType.GetProperty("MinValue")?.GetValue(acceptable),
                        CultureInfo.InvariantCulture
                    ),
                    Convert.ToSingle(
                        acceptableType.GetProperty("MaxValue")?.GetValue(acceptable),
                        CultureInfo.InvariantCulture
                    )
                ),
                RowKind.Text => new TextRow(entry, nameKey),
                _ => null,
            };
        if (row != null)
            rows[entry] = row;
        // The entry's one cached row, so the hold is the same on every page it shows on.
        if (row is ChoiceRow choice && holds.TryGetValue(entry, out var hold))
            choice.HoldAt(hold.Value, hold.Caption);
        return row;
    }

    /// <summary>The catalog's named choices, each value in the entry's own type: the row writes it straight into
    /// <see cref="ConfigEntryBase.BoxedValue"/>, which takes no other.</summary>
    private static Setting StepRow(
        ConfigEntryBase entry,
        string nameKey,
        IReadOnlyList<SettingStep> steps
    )
    {
        var values = new object[steps.Count];
        var labels = new List<string>(steps.Count);
        for (int i = 0; i < steps.Count; i++)
        {
            values[i] = Convert.ChangeType(
                steps[i].Value,
                entry.SettingType,
                CultureInfo.InvariantCulture
            );
            labels.Add(steps[i].Label);
        }
        return new ChoiceRow(entry, nameKey, values, labels, steps);
    }

    private static Setting EnumRow(ConfigEntryBase entry, string nameKey)
    {
        var values = Enum.GetValues(entry.SettingType);
        var boxed = new object[values.Length];
        var labels = new List<string>(values.Length);
        for (int i = 0; i < values.Length; i++)
        {
            boxed[i] = values.GetValue(i);
            labels.Add(SettingsRows.Prettify(boxed[i].ToString()));
        }
        return new ChoiceRow(entry, nameKey, boxed, labels);
    }

    private static Setting ListRow(ConfigEntryBase entry, string nameKey, Array values)
    {
        if (values == null || values.Length == 0)
            return new TextRow(entry, nameKey);
        var boxed = new object[values.Length];
        var labels = new List<string>(values.Length);
        for (int i = 0; i < values.Length; i++)
        {
            boxed[i] = values.GetValue(i);
            labels.Add(TomlTypeConverter.ConvertToString(boxed[i], entry.SettingType));
        }
        return new ChoiceRow(entry, nameKey, boxed, labels);
    }

    /// <summary>An on/off row's captions in the language the game has now.</summary>
    internal static List<string> OnOffCaptions() =>
        new() { OnOff("OFF", "Off"), OnOff("ON", "On") };

    /// <summary>The game's own Off/On strings when it has them, so these rows match the game's.</summary>
    private static string OnOff(string id, string fallback) =>
        LocalizedText.mainTable.ContainsKey(id) ? LocalizedText.GetText(id) : fallback;
}

/// <summary>One page of the mod's settings and its rows.</summary>
internal sealed class VRGroup
{
    public readonly string Key;
    public string Title;
    public readonly List<Setting> Rows = new();

    /// <summary>The rows that the button on the page's heading opens, and its caption.</summary>
    public readonly List<Setting> More = new();
    public string MoreText;

    /// <summary>A single row that says it all: the page gets no heading.</summary>
    public bool Bare;

    /// <summary>Every row, opened or not.</summary>
    public IEnumerable<Setting> All => Rows.Concat(More);

    /// <summary>Moves the rows that <paramref name="extra"/> picks behind a button.</summary>
    public void Split(string text, Predicate<Setting> extra)
    {
        MoreText = text;
        More.AddRange(Rows.FindAll(extra));
        Rows.RemoveAll(extra);
    }

    public VRGroup(string key, string title)
    {
        Key = key;
        Title = title;
    }
}

/// <summary>
/// Injects display strings into the game's localisation table. Setting labels are LocalizedText keys
/// (A/SettingsUICell.cs:33); an unknown key would show as "LOC: key". The table is rebuilt on language
/// change (<c>LocalizedText.LoadMainTable</c>, A/LocalizedText.cs:206), so every key is re-injected then.
/// </summary>
internal static class Loc
{
    private static readonly Dictionary<string, string> keys = new(StringComparer.Ordinal);

    public static string Set(string id, string text)
    {
        id = id.ToUpperInvariant().Replace(' ', '_');
        keys[id] = text;
        Inject(id, text);
        return id;
    }

    public static void Reinject()
    {
        foreach (var pair in keys)
            Inject(pair.Key, pair.Value);
    }

    private static void Inject(string id, string text)
    {
        var count =
            Math.Max(
                LocalizedText.LANGUAGE_COUNT,
                Enum.GetValues(typeof(LocalizedText.Language)).Length
            ) + 1;
        LocalizedText.mainTable[id] = Enumerable.Repeat(text, count).ToList();
    }
}
