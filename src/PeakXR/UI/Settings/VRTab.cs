using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BepInEx.Configuration;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Render;
using PeakXR.VR;
using UnityEngine;
using Zorro.Settings;

namespace PeakXR.UI.Settings;

/// <summary>
/// Content of the "VR" settings tab, generated from <see cref="Plugin.Settings"/> every time the tab is
/// shown, so a feature only binds config entries and never touches UI code. Pages come from
/// <see cref="SettingCatalog"/>: categories, each with its pages of settings, whose Advanced rows show only while the
/// page's Advanced button is on. An entry the catalog does not list still shows, under Advanced of a page picked by its
/// section. Help holds the VR setup page (opened once by ui.guide on the first VR launch) and ends with a read-only
/// compatibility report.
/// </summary>
internal static class VRTab
{
    /// <summary>The settings menu compares categories by <c>ToString()</c>, so an unnamed enum value is a
    /// new tab without touching the enum (A/SharedSettingsMenu.cs:52).</summary>
    public const SettingsCategory Category = (SettingsCategory)100;

    public static readonly string CategoryName = Category.ToString();

    public const string TabKey = "PEAKXR_TAB";

    /// <summary>Description tag that keeps an entry out of the tab (internal state, calibration data).</summary>
    public const string HiddenTag = "Hidden";

    // The game's own text colours (InfoCell): white for working, its warning red for failed, half alpha for off.
    private static readonly Color Active = InfoCell.Normal;
    private static readonly Color Failed = InfoCell.Warning;
    private static readonly Color Muted = InfoCell.Muted;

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

    /// <summary>The setup page's rows were spawned and it was not marked done since: "shown" means really filled,
    /// not only that <see cref="Nav"/> points at it.</summary>
    internal static bool SetupFilled { get; private set; }

    /// <summary>The first run opened the setup page (ui.guide): leaving it returns to the default page, and DONE to
    /// the title's main page.</summary>
    internal static bool SetupFirstRun;

    /// <summary>The setup page is on its second step, the belt sliders. A step and not a page of its own, because
    /// leaving <see cref="SettingCatalog.SetupPage"/> marks the setup done.</summary>
    private static bool setupBelt;

    /// <summary>The setup page was shown and closed in this launch: the practice need not ask the comfort choices
    /// again.</summary>
    internal static bool SetupSeenThisLaunch { get; private set; }

    /// <summary>The page on show, its Advanced state and scroll offset; kept for the session, so the menu reopens where
    /// you left it.</summary>
    public static readonly SettingsNav Nav = new();

    /// <summary>The page on show, by catalog page id (self-tests and <see cref="VRTabGrid.Select"/>).</summary>
    public static string Group
    {
        get => Nav.Current;
        set => Nav.Open(value);
    }

    /// <summary>Page key of the guide's practice and demos.</summary>
    public const string GuideGroup = SettingCatalog.GuidePage;

    /// <summary>Page key of the compatibility report.</summary>
    public const string CompatGroup = SettingCatalog.CompatPage;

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
        if (RowFor(entry) is not { } row)
            return;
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

    /// <summary>Keeps open rows in sync when an entry changes elsewhere, also while another row writes (a preset
    /// moves the rows beside it). Only the writing row's own entry is not echoed back into it: a dragged slider would
    /// snap to the rounded value. Both game cells refresh with SetValueWithoutNotify, so no second write starts.</summary>
    public static void OnSettingChanged(object sender, SettingChangedEventArgs e)
    {
        // Before the guard: the write that flips a hold comes from another row.
        ShowHolds();
        var def = e.ChangedSetting.Definition;
        // The menu's own size decides the page's scale and row heights.
        if (def.Section == "UI" && def.Key is "MenuWidth" or "MenuDistance" or "TextScale")
            VRTabGrid.RefitSoon();
        if (
            e.ChangedSetting != ConfigWriter.Writing
            && rows.TryGetValue(e.ChangedSetting, out var row)
            && row is IConfigRow configRow
        )
            configRow.Refresh();
    }

    /// <summary>The settings menu showing the VR tab, or null when the tab is not on show in an open menu.</summary>
    private static SharedSettingsMenu MenuShowingTab()
    {
        var menu = Guide.GuideRows.Menu;
        if (menu == null || !menu.isActiveAndEnabled)
            return null;
        var tabs = UISettingsFeature.TabsRef(menu);
        return
            tabs != null && tabs.selectedButton != null && tabs.selectedButton.category == Category
            ? menu
            : null;
    }

    /// <summary>Fills the open settings tab again, the game's tabs too, so starting or stopping VR with it open lays it
    /// out for the headset or the monitor (ui.world calls this once the menu is placed in, or put back from, the world).
    /// Without VR every settings menu, a closed one included, gets the game's own layout back first.</summary>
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
            if (!VRSession.Active)
            {
                VRTabGrid.Clear(menu);
                SettingsWindow.Restore(menu);
            }
            var tabs = UISettingsFeature.TabsRef(menu);
            if (menu.isActiveAndEnabled && tabs != null && tabs.selectedButton != null)
                menu.ShowSettings(tabs.selectedButton.category);
        }
    }

    /// <summary>The setup page is the page on show in an open menu's VR tab.</summary>
    internal static bool SetupOnShow =>
        string.Equals(Nav.Current, SettingCatalog.SetupPage, StringComparison.Ordinal)
        && MenuShowingTab() != null;

    /// <summary>A page with the belt sliders is on show, so the body slots are drawn whatever else hides them.</summary>
    internal static bool BeltOnShow =>
        (
            string.Equals(Nav.Current, SettingCatalog.ItemsBeltPage, StringComparison.Ordinal)
            || (
                setupBelt
                && string.Equals(Nav.Current, SettingCatalog.SetupPage, StringComparison.Ordinal)
            )
        )
        && !ComfortView
        && MenuShowingTab() != null;

    /// <summary>What the description strip says while nothing more specific is pointed at.</summary>
    internal static string PageHint =>
        setupBelt && string.Equals(Nav.Current, SettingCatalog.SetupPage, StringComparison.Ordinal)
            ? "Item belt: hold the trigger on a slider and look down, and your belt moves as you drag."
            : SettingCatalog.Page(Nav.Current)?.Hint;

    /// <summary>
    /// The setup page was left (DONE, the game's Back, another tab, the menu closing): its choices applied as they
    /// were made, so it counts as done. Sets <c>Guide.SetupDone</c> (the file saves itself, SaveOnConfigSet) and moves
    /// <see cref="Nav"/> off the page; never touches the menu. Does nothing unless the page was really filled, so a
    /// second call does nothing.
    /// </summary>
    internal static void MarkSetupDone()
    {
        if (!SetupFilled)
            return;
        SetupFilled = false;
        setupBelt = false;
        var done = Guide.GuideFeature.SetupDone;
        if (done != null && !done.Value)
            done.Value = true;
        if (string.Equals(Nav.Current, SettingCatalog.SetupPage, StringComparison.Ordinal))
            Nav.Open(SetupFirstRun ? SettingCatalog.MainPage : SettingCatalog.HelpPage);
        SetupFirstRun = false;
        SetupSeenThisLaunch = true;
    }

    /// <summary>The DONE button: marks the setup done, then leaves it. After the first run the title's settings page
    /// goes back to the title's main page through its own Back button (A/MainMenuSettingsPage.cs:10,17-20); otherwise
    /// the tab shows Help's first page.</summary>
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

    /// <summary>The comfort-first practice view is on show instead of <see cref="Nav"/>'s page.</summary>
    internal static bool ComfortView => Guide.GuideRows.ComfortFirst && Guide.GuideRows.Shown;

    /// <summary>The page whose category and button are marked as open.</summary>
    internal static string OpenPage => ComfortView ? SettingCatalog.GuidePage : Nav.Current;

    /// <summary>The rows of the view on show: the comfort-first practice view, else the current page. A page with no
    /// rows in this launch (the guide's page while the guide is not shown) gives way to the first page of its category
    /// that has some. <paramref name="groups"/> is every page with rows, for the navigation buttons.</summary>
    public static List<Setting> ShownRows(out List<VRGroup> groups)
    {
        groups = BuildGroups(Nav.AdvancedOpen);
        if (ComfortView)
            return Guide.GuideRows.Comfort(RowFor);
        var group = groups.Find(g => g.Key == Nav.Current);
        if (group == null && groups.Count > 0)
        {
            var category = SettingCatalog.CategoryOf(Nav.Current);
            group = groups.Find(g => SettingCatalog.CategoryOf(g.Key) == category) ?? groups[0];
            Nav.Open(group.Key);
        }
        return group != null ? group.Rows : new List<Setting>();
    }

    /// <summary>The one action of the view on show, in the last slot above its rows: START of the comfort-first view,
    /// NEXT and DONE of the setup, Advanced of a page that has such rows; null for none. Built anew on each
    /// call.</summary>
    public static Guide.GuideRow EndRow(List<VRGroup> groups)
    {
        if (ComfortView)
            return new Guide.GuideRow(
                Guide.GuideAction.Begin,
                GuideTopic.Count,
                Loc.Set("PEAKXR_NAV_PRACTICE", "VR practice"),
                "Start"
            );
        if (string.Equals(Nav.Current, SettingCatalog.SetupPage, StringComparison.Ordinal))
        {
            bool next = !setupBelt && HasBeltStep();
            return new Guide.GuideRow(
                Guide.GuideAction.Run,
                GuideTopic.Count,
                setupBelt
                    ? Loc.Set("PEAKXR_NAV_SETUP_BELT", "VR setup: item belt")
                    : Loc.Set("PEAKXR_NAV_SETUP", "VR setup"),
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
        if (!groups.Exists(g => g.HasAdvanced && g.Key == Nav.Current))
            return null;
        return new Guide.GuideRow(
            Guide.GuideAction.Run,
            GuideTopic.Count,
            Loc.Set("PEAKXR_ADVANCED", "Advanced"),
            "Advanced"
        )
        {
            Run = (_, _) =>
            {
                Nav.ToggleAdvanced();
                Guide.GuideRows.Rebuild();
            },
        };
    }

    /// <summary>The button that opens page or category <paramref name="id"/>; resting on it shows the page's hint in
    /// the description strip.</summary>
    internal static Guide.GuideRow PageRow(string id, string title) =>
        new(Guide.GuideAction.Run, GuideTopic.Count, "PEAKXR_ROW_" + id, title)
        {
            Hint = SettingCatalog.Page(id)?.Hint,
            Run = (_, _) =>
            {
                Guide.GuideRows.ComfortFirst = false;
                Nav.Open(id);
                Guide.GuideRows.Rebuild();
            },
        };

    /// <summary>After every fill of the VR tab: notes that the setup page's rows were spawned. Once per launch, when
    /// every feature has installed, logs the settings the catalog does not know (they show under Advanced of a page
    /// picked by their section).</summary>
    public static void Filled()
    {
        if (
            string.Equals(Nav.Current, SettingCatalog.SetupPage, StringComparison.Ordinal)
            && !ComfortView
        )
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

    /// <summary>
    /// One group per catalog page of settings that has rows in this launch, in catalog order: its Main rows and, when
    /// <paramref name="advanced"/>, its Advanced rows. <paramref name="advanced"/> true (the self-tests) includes them
    /// whatever the Advanced button shows; the layout passes <see cref="SettingsNav.AdvancedOpen"/>.
    /// </summary>
    public static List<VRGroup> BuildGroups(bool advanced = true)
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
                Place(placement.Tier == SettingTier.Main ? main : more, placement.Page, entry);
        }
        // Bind order for what the catalog does not know: a new feature's settings still reach the player.
        foreach (var pair in Plugin.Settings)
            if (!IsHidden(pair.Value))
            {
                var placement = SettingCatalog.Of(pair.Key.Section, pair.Key.Key);
                if (!placement.IsKnown)
                    Place(more, placement.Page, pair.Value);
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
                    Guide.GuideRows.AppendAll(group.Rows);
            }
            else if (page.Id == SettingCatalog.SetupPage)
            {
                if (Guide.GuideRows.Shown)
                    AppendSetup(group.Rows);
            }
            else if (page.Id == SettingCatalog.CompatPage)
            {
                int failed = AppendCompat(group.Rows);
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
                    group.HasAdvanced = true;
                    if (advanced)
                        foreach (var entry in extra)
                            AddRows(group.Rows, entry);
                }
            }
            if (group.Rows.Count > 0 || group.HasAdvanced)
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
        setupBelt = true;
        Nav.Scroll = 0f;
        Guide.GuideRows.Rebuild();
    }

    /// <summary>The first-run page: the setup keys of the step on show through the usual rows. Foveated rendering
    /// only where it is offered (it shows on Vulkan before XR_FB_foveation is known), the graphics rows only with
    /// render.fixes.</summary>
    private static void AppendSetup(List<Setting> list)
    {
        bool render = FeatureManager.IsActive<RenderFixesFeature>();
        foreach (
            var (section, key) in setupBelt
                ? SettingCatalog.SetupBeltKeys
                : SettingCatalog.SetupKeys
        )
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
    }

    private static void Place(
        Dictionary<string, List<ConfigEntryBase>> into,
        string page,
        ConfigEntryBase entry
    )
    {
        if (!into.TryGetValue(page, out var list))
            into[page] = list = new List<ConfigEntryBase>();
        list.Add(entry);
    }

    /// <summary>The runtime, then every feature with failed ones first; returns how many failed.</summary>
    private static int AppendCompat(List<Setting> result)
    {
        result.Add(
            new InfoRow(
                Loc.Set("PEAKXR_RUNTIME", "Runtime"),
                RuntimeText(),
                VRSession.Active ? Active : Muted,
                false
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
                new InfoRow(Loc.Set("PEAKXR_FEATURE_" + feature.Id, feature.Id), text, color, false)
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
    /// <paramref name="caption"/> returns text, the caption replacing that choice's label (the MSAA row while
    /// foveation holds it at 1). The setting itself is never written.</summary>
    public static void LockWhen(ConfigEntryBase entry, object heldValue, Func<string> caption) =>
        holds[entry] = (heldValue, caption);

    /// <summary>Redraws in place every held row on show whose hold changed; a row not on show is drawn at its next
    /// spawn. One comparison per hold per setting change, nothing per frame.</summary>
    private static void ShowHolds()
    {
        foreach (var pair in holds)
        {
            if (
                !rows.TryGetValue(pair.Key, out var row)
                || row is not ChoiceRow choice
                || choice.Held == choice.ShownHeld
            )
                continue;
            var cell = SettingPreviews.CellOf(pair.Key);
            if (cell != null)
                choice.ShowHold(cell);
        }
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
                RowKind.Toggle => new ChoiceRow(
                    entry,
                    nameKey,
                    new object[] { false, true },
                    new List<string> { OnOff("OFF", "Off"), OnOff("ON", "On") }
                ),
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

    /// <summary>The game's own Off/On strings when it has them, so the tab matches the other tabs.</summary>
    private static string OnOff(string id, string fallback) =>
        LocalizedText.mainTable.ContainsKey(id) ? LocalizedText.GetText(id) : fallback;
}

/// <summary>One page of the VR tab and its rows.</summary>
internal sealed class VRGroup
{
    public readonly string Key;
    public string Title;
    public readonly List<Setting> Rows = new();

    /// <summary>The page has Advanced rows, shown or not.</summary>
    public bool HasAdvanced;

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
