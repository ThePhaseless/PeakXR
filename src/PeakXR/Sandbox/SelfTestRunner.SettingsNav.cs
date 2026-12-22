using System;
using System.Collections;
using System.Collections.Generic;
using BepInEx.Configuration;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Render;
using PeakXR.UI.Guide;
using PeakXR.UI.Settings;
using PeakXR.VR;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PeakXR.Sandbox;

/// <summary>
/// The VR tab's pages (#455): the category list and the back row (vr.660), the Advanced expander and the catalog
/// against the bound settings (vr.661), and the first-run setup page (vr.662). Each starts from the main page:
/// <see cref="VRTab.Nav"/> keeps the page of the step before.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>A fill of the VR tab, past the frame's end where the old cells are destroyed.</summary>
    const float FillSeconds = 0.4f;

    /// <summary>
    /// vr.660: the main page lists the seven categories in catalog order with no back row and no strip; a category
    /// page names itself beside BACK and its strip rests on the category's hint; a subcategory keeps its back row in
    /// view while its rows scroll, and the expander keeps the scroll offset; BACK goes up one level and a page opened
    /// again starts at its top; Graphics opens its settings straight from the main page. A row's hint shown under the
    /// laser goes with the page it was on (the cell is destroyed without a pointer-exit event).
    /// </summary>
    IEnumerator SettingsNavStep()
    {
        yield return OpenVRTab();
        if (!stepOk)
            yield break;
        var menu = vrTabMenu;
        var fails = new List<string>();
        var notes = new List<string>();
        // The idle hands rest in front of the face; their laser would rest on a row and show its hint.
        yield return HandsAside();
        VRTabGrid.Select(menu, SettingCatalog.MainPage);
        yield return Wait(FillSeconds);

        var categories = SettingCatalog.Children(SettingCatalog.MainPage);
        var labels = PageLabels(menu);
        var want = new List<string>();
        foreach (var page in categories)
            want.Add(page.Title);
        if (categories.Count != 7 || !SameLabels(labels, want))
            fails.Add(
                $"main page lists [{string.Join(", ", labels)}], want [{string.Join(", ", want)}]"
            );
        foreach (var label in labels)
            if (
                label.Equals("Debug", StringComparison.OrdinalIgnoreCase)
                || label.Equals("Sandbox", StringComparison.OrdinalIgnoreCase)
                || label.Equals("XR", StringComparison.OrdinalIgnoreCase)
            )
                fails.Add($"main page has a '{label}' row");
        if (NavCell(menu) != null || VRTabGrid.Footer != null)
            fails.Add("the main page has a back row or a description strip");
        yield return ShotAt("vr-660-main", CentreOf(menu.transform));

        // A category: its title beside BACK, its hint in the strip at rest.
        yield return OpenRow(SettingCatalog.ComfortPage);
        NavRowIs(menu, SettingCatalog.Page(SettingCatalog.ComfortPage).Title, "Back", fails);
        yield return WaitFor(
            () => PreviewStage.Instance == null || !PreviewStage.Instance.ShowsText,
            3f
        );
        StripIs("Comfort at rest", SettingCatalog.Page(SettingCatalog.ComfortPage).Hint, fails);
        yield return ShotAt("vr-660-category", CentreOf(menu.transform));

        // Stale hint: the laser enters the subcategory row, the row opens, BACK returns.
        var turningHint = SettingCatalog.Page(SettingCatalog.ComfortTurningPage).Hint;
        var turningRow = PageRowOf(SettingCatalog.ComfortTurningPage);
        if (turningRow == null || turningRow.Cell == null)
            fails.Add("no 'Turning and vignette' row on the Comfort page");
        else
        {
            var hover = turningRow.Cell.GetComponentInChildren<GuideRowHover>(true);
            if (hover != null)
                hover.OnPointerEnter(null);
            StripIs("Turning and vignette row rested on", turningHint, fails);
            yield return OpenRow(SettingCatalog.ComfortTurningPage);
            yield return ClickBack();
            if (VRTab.Nav.Current != SettingCatalog.ComfortPage)
                fails.Add($"BACK from Turning and vignette shows {VRTab.Nav.Current}");
            StripIs(
                "Comfort after BACK",
                SettingCatalog.Page(SettingCatalog.ComfortPage).Hint,
                fails
            );
        }

        // A subcategory: the back row stays while the rows scroll, and the expander keeps the offset.
        yield return OpenRow(SettingCatalog.ComfortTurningPage);
        NavRowIs(menu, SettingCatalog.Page(SettingCatalog.ComfortTurningPage).Title, "Back", fails);
        var nav = NavCell(menu);
        if (nav != null && GuideRowOfCell(nav) is { } back && !back.IsBack)
            fails.Add("the back row's button lacks the game's Back look");
        var scroll = PageScroll(menu);
        if (nav != null && scroll != null)
        {
            var navAt = nav.transform.position;
            scroll.verticalNormalizedPosition = 0f;
            // The offset reaches Nav.Scroll from the ScrollRect's change event, a frame later.
            yield return Wait(0.3f);
            if ((nav.transform.position - navAt).sqrMagnitude > 1e-6f)
                fails.Add("the back row moved when the rows scrolled");
            float offset = scroll.content.anchoredPosition.y;
            notes.Add($"Turning and vignette scrolled {offset:0} px");
            yield return ClickRow("PEAKXR_ADVANCED");
            scroll = PageScroll(menu);
            float kept = scroll != null ? scroll.content.anchoredPosition.y : -1f;
            if (!VRTab.Nav.AdvancedOpen)
                fails.Add("the expander did not open the Advanced rows");
            if (Mathf.Abs(kept - offset) > 2f)
                fails.Add($"the expander moved the rows from {offset:0} to {kept:0} px");
        }
        else
            fails.Add("no back row or scroll view on Turning and vignette");
        yield return ShotAt("vr-660-subcategory", CentreOf(menu.transform));

        // Back twice to the main page; the subcategory opened again starts at its top, Advanced closed.
        yield return ClickBack();
        yield return ClickBack();
        if (VRTab.Nav.Current != SettingCatalog.MainPage || NavCell(menu) != null)
            fails.Add($"BACK twice shows {VRTab.Nav.Current}, want the main page");
        yield return OpenRow(SettingCatalog.ComfortPage);
        yield return OpenRow(SettingCatalog.ComfortTurningPage);
        scroll = PageScroll(menu);
        if (
            VRTab.Nav.AdvancedOpen
            || Mathf.Abs(VRTab.Nav.Scroll) > 1f
            || (scroll != null && Mathf.Abs(scroll.content.anchoredPosition.y) > 1f)
        )
            fails.Add("Turning and vignette opened again keeps its old offset or Advanced rows");

        // Graphics is a category and a page of settings at once.
        VRTabGrid.Select(menu, SettingCatalog.MainPage);
        yield return Wait(FillSeconds);
        yield return OpenRow(SettingCatalog.GraphicsPage);
        var scale = SettingPreviews.CellOf(RenderFixesFeature.RenderScale);
        if (VRTab.Nav.Current != SettingCatalog.GraphicsPage || scale == null)
            fails.Add(
                $"Graphics from the main page shows {VRTab.Nav.Current} without its settings"
            );
        yield return ClickBack();
        if (VRTab.Nav.Current != SettingCatalog.MainPage)
            fails.Add($"BACK from Graphics shows {VRTab.Nav.Current}, want the main page");
        Conclude(fails, notes);
    }

    /// <summary>
    /// vr.661: Controls / Hands and vibration hides its Advanced rows until the expander opens them and hides them
    /// again on a second click; no Hidden entry has a row on any page. The catalog against the bound settings: a row
    /// whose setting carries the Hidden tag could never show (fails by name), a row with no bound setting is a
    /// mistyped key when its section is bound (fails) and a feature not installed when it is not (a note); settings
    /// the catalog does not know show under Advanced and are noted.
    /// </summary>
    IEnumerator SettingsAdvancedStep()
    {
        yield return OpenVRTab();
        if (!stepOk)
            yield break;
        var menu = vrTabMenu;
        var fails = new List<string>();
        var notes = new List<string>();
        yield return HandsAside();

        var advanced = new List<ConfigEntryBase>();
        foreach (var placement in SettingCatalog.Rows)
            if (
                placement.Page == SettingCatalog.ControlsHandsPage
                && placement.Tier == SettingTier.Advanced
                && Bound(placement.Section, placement.Key) is { } entry
            )
                advanced.Add(entry);
        // Through the main page, so the page opens with its expander closed.
        VRTabGrid.Select(menu, SettingCatalog.MainPage);
        yield return Wait(FillSeconds);
        VRTabGrid.Select(menu, SettingCatalog.ControlsHandsPage);
        yield return Wait(FillSeconds);
        int shown = RowsShown(advanced);
        if (shown > 0)
            fails.Add($"{shown} of {advanced.Count} Advanced rows show before the expander opens");
        yield return ShotAt("vr-661-closed", CentreOf(menu.transform));
        yield return ClickRow("PEAKXR_ADVANCED");
        shown = RowsShown(advanced);
        if (shown != advanced.Count)
            fails.Add($"{shown} of {advanced.Count} Advanced rows show after the expander opens");
        yield return ShotAt("vr-661-open", CentreOf(menu.transform));
        yield return ClickRow("PEAKXR_ADVANCED");
        shown = RowsShown(advanced);
        if (shown > 0)
            fails.Add($"{shown} Advanced rows still show after the expander closes");
        notes.Add($"{advanced.Count} Advanced rows on Hands and vibration");

        // No hidden entry on any page.
        foreach (var group in VRTab.BuildGroups())
        foreach (var row in group.Rows)
            if (row is IConfigRow { Entry: { } entry })
            {
                var def = entry.Definition;
                if (
                    VRTab.IsHidden(entry)
                    || SettingCatalog.Of(def.Section, def.Key).Tier == SettingTier.Hidden
                )
                    fails.Add($"hidden {def.Section}.{def.Key} has a row on '{group.Title}'");
            }

        // The catalog against what this launch binds.
        var boundSections = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in Plugin.Settings)
            boundSections.Add(pair.Key.Section);
        var unbound = new List<string>();
        foreach (var placement in SettingCatalog.Rows)
        {
            string key = placement.Section + "." + placement.Key;
            var entry = Bound(placement.Section, placement.Key);
            if (entry != null)
            {
                if (VRTab.IsHidden(entry))
                    fails.Add($"catalog row {key} carries the Hidden tag and can never show");
            }
            else if (boundSections.Contains(placement.Section))
                fails.Add($"catalog row {key} is bound by nothing (a mistyped key?)");
            else
                unbound.Add(key);
        }
        if (unbound.Count > 0)
            notes.Add($"not bound in this launch: {string.Join(", ", unbound)}");
        var unknown = new List<string>();
        foreach (var pair in Plugin.Settings)
            if (
                !VRTab.IsHidden(pair.Value)
                && !SettingCatalog.Of(pair.Key.Section, pair.Key.Key).IsKnown
            )
                unknown.Add(pair.Key.Section + "." + pair.Key.Key);
        if (unknown.Count > 0)
            notes.Add($"not in the catalog, under Advanced: {string.Join(", ", unknown)}");
        Conclude(fails, notes);
    }

    /// <summary>Settings vr.662 and the belt steps (vr.664, vr.665, vr.669) change, as the config file spells them;
    /// <see cref="SetupRestore"/> puts them back.</summary>
    readonly List<(ConfigEntryBase Entry, string Was)> setupSaved = new();

    /// <summary>
    /// vr.662: the setup page from the Help page lists the catalog's setup keys in order under "VR setup" and NEXT; a
    /// preset picked there moves the Turning row beside it; NEXT shows the three belt sliders under "VR setup: item
    /// belt" and DONE (#462); leaving either step for the game's Graphics tab marks the setup done with the menu still
    /// open and the VR tab back on the Help page, and opening it again starts at the first step; DONE marks it and shows
    /// the Help page; a test launch gets no first-run step. The settings it changes are put back after.
    /// </summary>
    IEnumerator SettingsSetupStep()
    {
        var done = GuideFeature.SetupDone;
        var presetEntry = Bound("Comfort", "Preset");
        var turnEntry = Bound("Comfort", "TurnMode");
        if (done == null || presetEntry == null || turnEntry == null || !GuideRows.Shown)
        {
            stepSkip = "ui.guide or comfort settings not active";
            yield break;
        }
        setupSaved.Clear();
        foreach (var pair in Plugin.Settings)
            if (pair.Key.Section == "Comfort" && pair.Value != presetEntry)
                setupSaved.Add((pair.Value, pair.Value.GetSerializedValue()));
        if (Bound("Camera", "ThirdPersonFollow") is { } follow)
            setupSaved.Add((follow, follow.GetSerializedValue()));
        // The belt step shows only with a belt.
        if (Bound("Inventory", "BodySlots") is { } bodySlots)
        {
            setupSaved.Add((bodySlots, bodySlots.GetSerializedValue()));
            bodySlots.BoxedValue = true;
        }
        // Last: a preset put back applies its own values over the ones before it.
        setupSaved.Add((presetEntry, presetEntry.GetSerializedValue()));
        setupSaved.Add((done, done.GetSerializedValue()));

        yield return OpenVRTab();
        if (!stepOk)
            yield break;
        var menu = vrTabMenu;
        var fails = new List<string>();
        var notes = new List<string>();
        yield return HandsAside();
        done.Value = false;
        VRTabGrid.Select(menu, SettingCatalog.MainPage);
        yield return Wait(FillSeconds);
        VRTabGrid.Select(menu, SettingCatalog.HelpPage);
        yield return Wait(FillSeconds);
        yield return OpenRow(SettingCatalog.SetupPage);
        if (VRTab.Nav.Current != SettingCatalog.SetupPage)
        {
            Fail($"no VR setup row on the Help page (shows {VRTab.Nav.Current})");
            yield break;
        }
        NavRowIs(menu, SetupTitle, "Next", fails);

        // Its rows: the setup keys in order, Foveated rendering only where it is offered.
        bool render = FeatureManager.IsActive<RenderFixesFeature>();
        var expected = new List<ConfigEntryBase>();
        foreach (var (section, key) in SettingCatalog.SetupKeys)
            if (
                (
                    section != "Render"
                    || (render && (key != "Foveation" || RenderFixesFeature.FoveationOffered))
                ) && Bound(section, key) is { } entry
            )
                expected.Add(entry);
        notes.Add($"setup rows {RowsInOrder(menu, "setup page", expected, true, fails)}");
        yield return ShotAt("vr-662-setup", CentreOf(menu.transform));

        // A preset picked here moves the Turning row beside it.
        var intense =
            ComfortPresets.Get(ComfortPreset.Intense).Turn == TurnMode.Smooth ? "Smooth" : "Snap";
        turnEntry.SetSerializedValue(intense == "Smooth" ? "Snap" : "Smooth");
        yield return null;
        var presetDropdown = DropdownOf(SettingPreviews.CellOf(presetEntry));
        int pick =
            presetDropdown != null
                ? presetDropdown.options.FindIndex(o => o.text == nameof(ComfortPreset.Intense))
                : -1;
        if (pick < 0)
            fails.Add("no Intense choice in the Preset row");
        else
        {
            presetDropdown.value = pick;
            yield return Frames(2);
            var turn = DropdownOf(SettingPreviews.CellOf(turnEntry));
            string shownTurn =
                turn != null && turn.value >= 0 && turn.value < turn.options.Count
                    ? turn.options[turn.value].text
                    : "";
            if (!shownTurn.Equals(intense, StringComparison.OrdinalIgnoreCase))
                fails.Add(
                    $"after the Intense preset the Turning row shows '{shownTurn}', want '{intense}'"
                );
        }

        // Another tab: the setup counts as done, the menu stays, the VR tab comes back on the Help page.
        var tabs = UISettingsFeature.TabsRef(menu);
        SettingsTABSButton graphics = null,
            vr = null;
        if (tabs != null)
            foreach (var b in tabs.buttons)
                if (b != null && b.category == SettingsCategory.Graphics)
                    graphics = b;
                else if (b != null && b.category == VRTab.Category)
                    vr = b;
        if (graphics == null || vr == null)
            fails.Add("no Graphics or VR tab button");
        IEnumerator LeaveByTab(string from)
        {
            if (graphics == null || vr == null)
                yield break;
            tabs.Select(graphics);
            yield return Frames(2);
            if (!done.Value)
                fails.Add($"leaving {from} for the Graphics tab did not mark the setup done");
            if (!menu.isActiveAndEnabled)
                fails.Add($"the settings menu closed when the tab changed on {from}");
            tabs.Select(vr);
            yield return Wait(FillSeconds);
            if (VRTab.Nav.Current != SettingCatalog.HelpPage)
                fails.Add(
                    $"the VR tab came back from {from} on {VRTab.Nav.Current}, want the Help page"
                );
        }
        yield return LeaveByTab("the setup's first step");

        // NEXT: the belt step, not done yet; left by the tab too.
        done.Value = false;
        yield return OpenRow(SettingCatalog.SetupPage);
        yield return ClickRow(SetupNav);
        NavRowIs(menu, SetupBeltTitle, "Done", fails);
        var belt = BeltEntries(fails);
        notes.Add($"belt rows {RowsInOrder(menu, "the belt step", belt, true, fails)}");
        if (done.Value)
            fails.Add("NEXT marked the setup done");
        yield return ShotAt("vr-662-setup-belt", CentreOf(menu.transform));
        yield return LeaveByTab("the setup's belt step");

        // Opened again it starts at the first step. DONE on the second marks it and shows the Help page.
        done.Value = false;
        yield return OpenRow(SettingCatalog.SetupPage);
        NavRowIs(menu, SetupTitle, "Next", fails);
        yield return ClickRow(SetupNav);
        yield return ClickRow(SetupBeltNav);
        yield return Frames(2);
        if (!done.Value || VRTab.Nav.Current != SettingCatalog.HelpPage)
            fails.Add(
                $"DONE left SetupDone {done.Value} on {VRTab.Nav.Current}, want true on the Help page"
            );

        // A test launch never opens the setup or the offer by itself, wherever the title stands.
        var step = FirstRun.Next(
            VRSession.Active,
            FeatureManager.IsActive<SelfTestFeature>() || FeatureManager.IsActive<MpTestFeature>(),
            true,
            done.Value,
            GuideFeature.Offered == null || GuideFeature.Offered.Value
        );
        if (step != FirstRunStep.None)
            fails.Add($"FirstRun.Next gives {step} in a test launch");
        SetupRestore();
        Conclude(fails, notes);
    }

    /// <summary>Puts back what vr.662 or a belt step changed, in its saved order; also after a timed-out or thrown step
    /// (its caller runs it). Does nothing the second time.</summary>
    void SetupRestore()
    {
        foreach (var (entry, was) in setupSaved)
            entry.SetSerializedValue(was);
        setupSaved.Clear();
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>The setup's two steps: the first row's title and its label key, by which <see cref="ClickRow"/> presses
    /// NEXT and DONE.</summary>
    const string SetupTitle = "VR setup",
        SetupNav = "PEAKXR_NAV_SETUP",
        SetupBeltTitle = "VR setup: item belt",
        SetupBeltNav = "PEAKXR_NAV_SETUP_BELT";

    /// <summary>The page on show has a row for each of <paramref name="entries"/>, top to bottom in that order and, with
    /// <paramref name="only"/>, no other row. Returns their keys for the note.</summary>
    static string RowsInOrder(
        SharedSettingsMenu menu,
        string page,
        List<ConfigEntryBase> entries,
        bool only,
        List<string> fails
    )
    {
        float above = float.MaxValue;
        var order = new List<string>();
        foreach (var entry in entries)
        {
            var cell = SettingPreviews.CellOf(entry);
            float y = cell != null ? cell.transform.position.y : float.MinValue;
            order.Add(entry.Definition.Key);
            if (cell == null || !cell.gameObject.activeInHierarchy)
                fails.Add($"{page} has no {entry.Definition.Section}.{entry.Definition.Key} row");
            else if (y >= above)
                fails.Add($"{page}: row {entry.Definition.Key} is out of order");
            above = Mathf.Min(above, y);
        }
        var keys = string.Join(", ", order);
        var scroll = PageScroll(menu);
        int rowCount = scroll != null ? scroll.content.childCount : -1;
        if (only && rowCount != entries.Count)
            fails.Add($"{page} has {rowCount} rows, want {entries.Count} ({keys})");
        return keys;
    }

    static ConfigEntryBase Bound(string section, string key)
    {
        var def = new ConfigDefinition(section, key);
        return Plugin.Settings.ContainsKey(def) ? Plugin.Settings[def] : null;
    }

    /// <summary>How many of <paramref name="entries"/> have a row on show.</summary>
    static int RowsShown(List<ConfigEntryBase> entries)
    {
        int n = 0;
        foreach (var entry in entries)
        {
            var cell = SettingPreviews.CellOf(entry);
            if (cell != null && cell.gameObject.activeInHierarchy)
                n++;
        }
        return n;
    }

    /// <summary>The page row (on a category or the main page) that opens <paramref name="pageId"/>, or null.</summary>
    static GuideRow PageRowOf(string pageId) => ShownGuideRow("PEAKXR_ROW_" + pageId);

    /// <summary>The guide row on show whose label key is <paramref name="nameKey"/> (as <c>Loc.Set</c> spells it).</summary>
    static GuideRow ShownGuideRow(string nameKey)
    {
        foreach (var hover in FindObjectsByType<GuideRowHover>(FindObjectsSortMode.None))
            if (
                hover != null
                && hover.isActiveAndEnabled
                && hover.Row != null
                && hover.Row.GetDisplayName() == nameKey
            )
                return hover.Row;
        return null;
    }

    /// <summary>Clicks the page row that opens <paramref name="pageId"/> and waits for the fill.</summary>
    static IEnumerator OpenRow(string pageId) => ClickRow("PEAKXR_ROW_" + pageId);

    /// <summary>Clicks the guide row on show labelled <paramref name="nameKey"/>, as its button does, and waits for
    /// the fill.</summary>
    static IEnumerator ClickRow(string nameKey)
    {
        var row = ShownGuideRow(nameKey);
        if (row == null)
            Plugin.Log.LogInfo($"[selftest] no VR tab row {nameKey} on show");
        else
            GuideRows.Click(row);
        yield return Wait(FillSeconds);
    }

    /// <summary>Clicks the fixed first row's BACK and waits for the fill.</summary>
    static IEnumerator ClickBack()
    {
        var row = GuideRowOf(GuideAction.Back, GuideTopic.Count);
        if (row != null)
            GuideRows.Click(row);
        yield return Wait(FillSeconds);
    }

    /// <summary>The fixed first row's cell of the page on show, or null (the main page, the fallback).</summary>
    static SettingsUICell NavCell(SharedSettingsMenu menu)
    {
        var layout = menu != null ? menu.m_settingsContentParent.GetComponent<VRTabLayout>() : null;
        if (layout == null || layout.Grid == null)
            return null;
        foreach (Transform child in layout.Grid.transform)
            if (child.TryGetComponent<SettingsUICell>(out var cell))
                return cell;
        return null;
    }

    /// <summary>The page's scroll view, or null.</summary>
    static ScrollRect PageScroll(SharedSettingsMenu menu)
    {
        var layout = menu != null ? menu.m_settingsContentParent.GetComponent<VRTabLayout>() : null;
        return layout != null ? layout.Scroll : null;
    }

    static GuideRow GuideRowOfCell(SettingsUICell cell)
    {
        var hover = cell.GetComponentInChildren<GuideRowHover>(true);
        return hover != null ? hover.Row : null;
    }

    /// <summary>The labels of the rows the page scrolls, top to bottom.</summary>
    static List<string> PageLabels(SharedSettingsMenu menu)
    {
        var labels = new List<string>();
        var scroll = PageScroll(menu);
        if (scroll == null)
            return labels;
        foreach (Transform row in scroll.content)
            if (row.gameObject.activeSelf && row.TryGetComponent<SettingsUICell>(out var cell))
                labels.Add(cell.m_text != null ? cell.m_text.text : "");
        return labels;
    }

    /// <summary>The game's cells may set their labels in capitals.</summary>
    static bool SameLabels(List<string> shown, List<string> want)
    {
        if (shown.Count != want.Count)
            return false;
        for (int i = 0; i < shown.Count; i++)
            if (!shown[i].Equals(want[i], StringComparison.OrdinalIgnoreCase))
                return false;
        return true;
    }

    /// <summary>The fixed first row reads <paramref name="want"/> and its button <paramref name="button"/>.</summary>
    static void NavRowIs(SharedSettingsMenu menu, string want, string button, List<string> fails)
    {
        var nav = NavCell(menu);
        string title = nav != null && nav.m_text != null ? nav.m_text.text : null;
        var caption = nav != null ? nav.GetComponentInChildren<Button>(true) : null;
        var text = caption != null ? caption.GetComponentInChildren<TMP_Text>(true) : null;
        if (title == null || !title.Equals(want, StringComparison.OrdinalIgnoreCase))
            fails.Add($"the first row reads '{title}', want '{want}'");
        if (text == null || !text.text.Equals(button, StringComparison.OrdinalIgnoreCase))
            fails.Add(
                $"the first row's button on '{want}' reads '{(text != null ? text.text : null)}', want '{button}'"
            );
    }

    /// <summary>The description strip reads <paramref name="want"/>.</summary>
    static void StripIs(string when, string want, List<string> fails)
    {
        var footer = VRTabGrid.Footer;
        string text = footer != null ? footer.text : null;
        if (text != want)
            fails.Add($"{when}: the strip reads '{text}', want '{want}'");
    }
}
