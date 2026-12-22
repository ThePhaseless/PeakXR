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
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PeakXR.Sandbox;

/// <summary>
/// The VR tab's pages (#455, #463): the category column, the page buttons and what every control shows under the laser
/// (vr.660), the Advanced rows and the catalog against the bound settings (vr.661), and the first-run setup page
/// (vr.662).
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>A fill of the VR tab, past the frame's end where the old cells are destroyed.</summary>
    const float FillSeconds = 0.4f;

    /// <summary>
    /// vr.660: the column lists the seven categories in catalog order on every page, and a category's click opens its
    /// first page with that page's button marked, so any page is two clicks away. Column and page buttons stay put while
    /// the rows scroll; Advanced keeps the scroll offset; a page opened again starts at its top with Advanced closed. A
    /// button's hint goes with the page it was shown on, and after a laser's click the strip rests on the page's hint.
    /// No button flashes white when a click builds it anew (#463), none plays the game's tab sound by appearing, and
    /// every kind of control shows the laser on it, a press and the selection.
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
        VRTabGrid.Select(menu, SettingCatalog.GraphicsPage);
        yield return Wait(FillSeconds);
        if (PageOn(menu) == null)
        {
            Fail("the VR tab fell back to plain rows (see the [ui.settings] warning)");
            yield break;
        }

        var categories = SettingCatalog.Children(SettingCatalog.MainPage);
        var column = new List<string>();
        foreach (var category in categories)
            column.Add(category.Title);
        if (categories.Count != 7)
            fails.Add($"{categories.Count} categories, want 7");
        foreach (var category in categories)
        {
            var pages = new List<VRGroup>();
            foreach (var group in VRTab.BuildGroups())
                if (SettingCatalog.CategoryOf(group.Key) == category.Id)
                    pages.Add(group);
            if (pages.Count == 0)
            {
                fails.Add($"{category.Title} has no page");
                continue;
            }
            yield return OpenRow(category.Id);
            NavState(menu, category.Id, pages[0].Key, fails);
            CaptionsAre(menu, category.Title + " column", column: true, column, fails);
            var chips = new List<string>();
            foreach (var group in pages)
                if (group.Key != category.Id)
                    chips.Add(group.Title);
            CaptionsAre(menu, category.Title + " pages", column: false, chips, fails);
            if (pages.Count > 1)
            {
                yield return OpenRow(pages[pages.Count - 1].Key);
                NavState(menu, category.Id, pages[pages.Count - 1].Key, fails);
            }
            if (
                category.Id == SettingCatalog.GraphicsPage
                && SettingPreviews.CellOf(RenderFixesFeature.RenderScale) == null
            )
                fails.Add("Graphics opens without its settings");
        }
        yield return ShotAt("vr-660-main", CentreOf(menu.transform));

        yield return NavScroll(menu, fails, notes);

        // A hint shown under the laser goes with its page: the button is destroyed without a pointer-exit event.
        yield return OpenRow(SettingCatalog.ComfortPage);
        yield return WaitFor(
            () => PreviewStage.Instance == null || !PreviewStage.Instance.ShowsText,
            3f
        );
        StripIs(
            "Turning at rest",
            SettingCatalog.Page(SettingCatalog.ComfortTurningPage).Hint,
            fails
        );
        var seat = NavButton("PEAKXR_ROW_" + SettingCatalog.ComfortSeatedPage);
        if (seat == null)
            fails.Add("no button for the page 'Seat and height'");
        else
        {
            var pointer = new PointerEventData(EventSystem.current);
            ExecuteEvents.Execute(seat.gameObject, pointer, ExecuteEvents.pointerEnterHandler);
            StripIs(
                "'Seat and height' under the laser",
                SettingCatalog.Page(SettingCatalog.ComfortSeatedPage).Hint,
                fails
            );
            yield return OpenRow(SettingCatalog.ControlsPage);
            StripIs(
                "Hands opened from under that hint",
                SettingCatalog.Page(SettingCatalog.ControlsHandsPage).Hint,
                fails
            );
        }

        // As the laser clicks: enter, press (which selects), release, click.
        var climbing = NavButton("PEAKXR_ROW_" + SettingCatalog.ControlsClimbingPage);
        if (climbing != null)
        {
            var pointer = new PointerEventData(EventSystem.current);
            var go = climbing.gameObject;
            ExecuteEvents.Execute(go, pointer, ExecuteEvents.pointerEnterHandler);
            ExecuteEvents.Execute(go, pointer, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(go, pointer, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(go, pointer, ExecuteEvents.pointerClickHandler);
            yield return Wait(FillSeconds);
        }
        NavState(menu, SettingCatalog.ControlsPage, SettingCatalog.ControlsClimbingPage, fails);
        StripIs(
            "Climbing after a laser's click",
            SettingCatalog.Page(SettingCatalog.ControlsClimbingPage).Hint,
            fails
        );

        foreach (
            var key in new[]
            {
                "PEAKXR_ROW_" + SettingCatalog.ComfortPage,
                "PEAKXR_ROW_" + SettingCatalog.ComfortFallsPage,
                "PEAKXR_ROW_" + SettingCatalog.ComfortTurningPage,
                AdvancedKey,
                AdvancedKey,
            }
        )
        {
            var row = ShownGuideRow(key);
            if (row == null)
            {
                fails.Add($"no {key} button");
                continue;
            }
            GuideRows.Click(row);
            for (int frame = 1; frame <= 3; frame++)
            {
                yield return null;
                NoFlash($"frame {frame} after {key}", menu, fails);
            }
            yield return Wait(FillSeconds);
        }
        foreach (var button in NavButtonsOf(menu))
        foreach (var sound in button.GetComponentsInChildren<SFX_PlayOneShot>(true))
            if (sound.playOnEnable)
                fails.Add($"the button '{Caption(button)}' plays its sound when it appears");

        yield return ControlStates(menu, fails, notes);
        Conclude(fails, notes);
    }

    /// <summary>vr.660: the longest page with Advanced rows, scrolled to its end.</summary>
    IEnumerator NavScroll(SharedSettingsMenu menu, List<string> fails, List<string> notes)
    {
        VRGroup longest = null;
        foreach (var group in VRTab.BuildGroups())
            if (group.HasAdvanced && (longest == null || group.Rows.Count > longest.Rows.Count))
                longest = group;
        if (longest == null)
        {
            fails.Add("no page has Advanced rows");
            yield break;
        }
        yield return OpenRow(SettingCatalog.CategoryOf(longest.Key));
        yield return OpenRow(longest.Key);
        EndIs(menu, AdvancedKey, "Advanced", fails);
        yield return ClickRow(AdvancedKey);
        if (!VRTab.Nav.AdvancedOpen)
            fails.Add("the Advanced button did not open the Advanced rows");
        var scroll = PageScroll(menu);
        if (scroll == null)
        {
            fails.Add($"no scroll view on '{longest.Title}'");
            yield break;
        }
        var before = new List<Vector3>();
        foreach (var button in NavButtonsOf(menu))
            before.Add(button.transform.position);
        scroll.verticalNormalizedPosition = 0f;
        // The offset reaches Nav.Scroll from the ScrollRect's change event, a frame later.
        yield return Wait(0.3f);
        var after = NavButtonsOf(menu);
        for (int i = 0; i < before.Count && i < after.Count; i++)
            if ((after[i].transform.position - before[i]).sqrMagnitude > 1e-6f)
                fails.Add($"the button '{Caption(after[i])}' moved when the rows scrolled");
        float offset = scroll.content.anchoredPosition.y;
        notes.Add($"'{longest.Title}' with Advanced scrolled {offset:0} px");
        if (offset < 1f)
            fails.Add($"'{longest.Title}' with Advanced rows does not scroll");
        yield return ShotAt("vr-660-advanced", CentreOf(menu.transform));
        yield return ClickRow(AdvancedKey);
        scroll = PageScroll(menu);
        float kept = scroll != null ? scroll.content.anchoredPosition.y : -1f;
        // Fewer rows: the old offset, or the new end when that comes first.
        float want =
            scroll != null
                ? VRTabColumn.ClampScroll(
                    offset,
                    scroll.content.rect.height,
                    scroll.viewport.rect.height
                )
                : 0f;
        if (VRTab.Nav.AdvancedOpen || Mathf.Abs(kept - want) > 2f)
            fails.Add($"closing Advanced moved the rows from {offset:0} to {kept:0} px");

        yield return ClickRow(AdvancedKey);
        scroll = PageScroll(menu);
        if (scroll != null)
            scroll.verticalNormalizedPosition = 0f;
        yield return Wait(0.3f);
        GuideRows.Rebuild();
        yield return Wait(FillSeconds);
        if (Mathf.Abs(VRTab.Nav.Scroll - offset) > 2f)
            fails.Add($"a refill moved the rows from {offset:0} to {VRTab.Nav.Scroll:0} px");
        // Another page and back.
        yield return OpenRow(SettingCatalog.GraphicsPage);
        if (longest.Key == SettingCatalog.GraphicsPage)
            yield return OpenRow(SettingCatalog.ComfortPage);
        yield return OpenRow(SettingCatalog.CategoryOf(longest.Key));
        yield return OpenRow(longest.Key);
        scroll = PageScroll(menu);
        if (
            VRTab.Nav.AdvancedOpen
            || Mathf.Abs(VRTab.Nav.Scroll) > 1f
            || (scroll != null && Mathf.Abs(scroll.content.anchoredPosition.y) > 1f)
        )
            fails.Add($"'{longest.Title}' opened again keeps its old offset or Advanced rows");
    }

    /// <summary>vr.660: on Comfort / Turning, one control of each kind against its resting look. Only events that change
    /// nothing are sent: no click, and no press on the slider, which would write its setting.</summary>
    static IEnumerator ControlStates(
        SharedSettingsMenu menu,
        List<string> fails,
        List<string> notes
    )
    {
        yield return OpenRow(SettingCatalog.ComfortPage);
        yield return OpenRow(SettingCatalog.ComfortTurningPage);
        var layout = PageOn(menu);
        if (layout == null)
        {
            fails.Add("the VR tab fell back to plain rows");
            yield break;
        }
        var controls = new List<(string Name, Selectable Control)>();
        void Add(string name, Selectable control)
        {
            if (control != null)
                controls.Add((name, control));
            else
                fails.Add($"no {name} to judge");
        }
        Add("closed category", layout.Column.Find(b => !Marked(b)));
        Add("open category", layout.Column.Find(Marked));
        Add("page button", layout.Chips.Find(b => !Marked(b)));
        Add("Advanced", layout.End);
        Button tab = null;
        foreach (var b in UISettingsFeature.TabsRef(menu).buttons)
            if (tab == null && b != null && b.category != VRTab.Category)
                tab = b.GetComponent<Button>();
        Add("game tab", tab);
        Add("BACK", InfoCell.BackButton(menu));
        var dropdown = Bound("Comfort", "TurnMode") is { } turn
            ? DropdownOf(SettingPreviews.CellOf(turn))
            : null;
        Add("dropdown", dropdown);
        var strength = Bound("Comfort", "VignetteStrength") is { } vignette
            ? SettingPreviews.CellOf(vignette)
            : null;
        var number =
            strength != null
                ? strength.GetComponentInChildren<Zorro.Settings.UI.FloatSettingUI>(true)
                : null;
        Add("number box", number != null ? number.inputField : null);
        foreach (var (name, control) in controls)
            yield return ShowsStates(name, control, press: true, fails);
        if (number != null)
            yield return ShowsStates("slider", number.slider, press: false, fails);
        else
            fails.Add("no slider to judge");
        if (dropdown != null)
        {
            dropdown.Show();
            yield return Wait(0.4f);
            // The list is a copy of the template: its first toggle is the first choice.
            var item = dropdown.GetComponentInChildren<Toggle>(false);
            if (item != null)
                yield return ShowsStates("dropdown list item", item, press: true, fails);
            else
                fails.Add("the open dropdown has no list item");
            dropdown.Hide();
        }
        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(null);
        // The number box opened the keyboard, which holds every menu's layout while it is up.
        yield return WaitFor(() => !UI.Keyboard.VRKeyboard.IsOpen, 3f);
        if (UI.Keyboard.VRKeyboard.IsOpen)
            fails.Add("the keyboard stayed open after the number box lost its focus");
        notes.Add($"{controls.Count + 2} kinds of control judged");
    }

    /// <summary>The control looks different from its rest under the laser, pressed and selected.</summary>
    static IEnumerator ShowsStates(string name, Selectable control, bool press, List<string> fails)
    {
        const float settle = 0.3f;
        var events = EventSystem.current;
        if (events == null)
        {
            fails.Add("no event system");
            yield break;
        }
        events.SetSelectedGameObject(null);
        yield return Wait(settle);
        var rest = Look(control);
        var pointer = new PointerEventData(events);
        var go = control.gameObject;

        ExecuteEvents.Execute(go, pointer, ExecuteEvents.pointerEnterHandler);
        yield return Wait(settle);
        if (control == null)
        {
            fails.Add($"{name} went away while it was judged");
            yield break;
        }
        if (SameLook(rest, Look(control)))
            fails.Add($"{name} looks the same under the laser");
        if (press)
        {
            ExecuteEvents.Execute(go, pointer, ExecuteEvents.pointerDownHandler);
            yield return Wait(settle);
            if (SameLook(rest, Look(control)))
                fails.Add($"{name} looks the same pressed");
            ExecuteEvents.Execute(go, pointer, ExecuteEvents.pointerUpHandler);
        }
        ExecuteEvents.Execute(go, pointer, ExecuteEvents.pointerExitHandler);
        events.SetSelectedGameObject(null);
        yield return Wait(settle);
        // The game keeps a selection only on a gamepad (NavigationContainerHandler.Update), so the colours are read
        // instead of the look.
        if (control.transition == Selectable.Transition.ColorTint)
        {
            var colors = control.colors;
            var change = colors.selectedColor - colors.normalColor;
            if (Mathf.Max(Mathf.Abs(change.r), Mathf.Abs(change.g), Mathf.Abs(change.b)) < 0.1f)
                fails.Add($"{name} has the same colour selected");
            yield break;
        }
        events.SetSelectedGameObject(go);
        yield return Wait(settle);
        if (SameLook(rest, Look(control)))
            fails.Add($"{name} looks the same selected");
        events.SetSelectedGameObject(null);
        yield return Wait(settle);
    }

    /// <summary>What a control shows: the drawn colour and size of each of its images.</summary>
    static List<(Color Colour, float Size)> Look(Selectable control)
    {
        var look = new List<(Color, float)>();
        foreach (var image in control.GetComponentsInChildren<Image>(true))
        {
            var cr = image.canvasRenderer;
            var colour = image.color * cr.GetColor();
            colour.a *= image.isActiveAndEnabled ? 1f : 0f;
            look.Add((colour, image.transform.lossyScale.x));
        }
        return look;
    }

    /// <summary>No image differs by 0.1 in a colour channel or 5 % in size.</summary>
    static bool SameLook(List<(Color Colour, float Size)> a, List<(Color Colour, float Size)> b)
    {
        for (int i = 0; i < a.Count && i < b.Count; i++)
        {
            for (int channel = 0; channel < 4; channel++)
                if (Mathf.Abs(a[i].Colour[channel] - b[i].Colour[channel]) >= 0.1f)
                    return false;
            if (Mathf.Abs(b[i].Size - a[i].Size) > 0.05f * a[i].Size)
                return false;
        }
        return true;
    }

    /// <summary>No navigation button is drawn lighter than the lightest of its own state colours: a button built by the
    /// click fades from white otherwise.</summary>
    static void NoFlash(string when, SharedSettingsMenu menu, List<string> fails)
    {
        foreach (var button in NavButtonsOf(menu))
        {
            var colors = button.colors;
            var shown = button.targetGraphic.canvasRenderer.GetColor();
            for (int channel = 0; channel < 3; channel++)
            {
                float lightest = Mathf.Max(
                    Mathf.Max(colors.normalColor[channel], colors.highlightedColor[channel]),
                    Mathf.Max(colors.pressedColor[channel], colors.selectedColor[channel])
                );
                if (shown[channel] <= lightest + 0.02f)
                    continue;
                fails.Add(
                    F(
                        $"{when}: the button '{Caption(button)}' flashes ({shown[channel]:0.00} in a channel that goes to {lightest:0.00})"
                    )
                );
                break;
            }
        }
    }

    /// <summary>
    /// vr.661: Controls / Hands hides its Advanced rows until the Advanced button opens them and hides them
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
        // From another page, so the page opens with Advanced closed.
        VRTabGrid.Select(menu, SettingCatalog.GraphicsPage);
        yield return Wait(FillSeconds);
        VRTabGrid.Select(menu, SettingCatalog.ControlsHandsPage);
        yield return Wait(FillSeconds);
        int shown = RowsShown(advanced);
        if (shown > 0)
            fails.Add($"{shown} of {advanced.Count} Advanced rows show before Advanced opens");
        yield return ShotAt("vr-661-closed", CentreOf(menu.transform));
        yield return ClickRow(AdvancedKey);
        shown = RowsShown(advanced);
        if (shown != advanced.Count)
            fails.Add($"{shown} of {advanced.Count} Advanced rows show after Advanced opens");
        yield return ShotAt("vr-661-open", CentreOf(menu.transform));
        yield return ClickRow(AdvancedKey);
        shown = RowsShown(advanced);
        if (shown > 0)
            fails.Add($"{shown} Advanced rows still show after Advanced closes");
        notes.Add($"{advanced.Count} Advanced rows on Hands");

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
    /// vr.662: Help / VR setup lists the catalog's setup keys in order, with NEXT at the end of the page buttons; a preset
    /// picked there moves the Turning row beside it; NEXT shows the three belt sliders and DONE (#462); leaving either
    /// step for the game's Graphics tab marks the setup done with the menu still open and the VR tab back on Help's first
    /// page, and opening it again starts at the first step; DONE marks it and shows Help's first page; a test launch gets
    /// no first-run step. The settings it changes are put back after.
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
        VRTabGrid.Select(menu, SettingCatalog.DefaultPage);
        yield return Wait(FillSeconds);
        yield return OpenRow(SettingCatalog.HelpPage);
        yield return OpenRow(SettingCatalog.SetupPage);
        if (VRTab.Nav.Current != SettingCatalog.SetupPage)
        {
            Fail($"no VR setup button under Help (shows {VRTab.Nav.Current})");
            yield break;
        }
        NavState(menu, SettingCatalog.HelpPage, SettingCatalog.SetupPage, fails);
        EndIs(menu, SetupNav, "Next", fails);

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

        // Another tab: the setup counts as done, the menu stays, the VR tab comes back on Help's first page.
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
            NavState(menu, SettingCatalog.HelpPage, SettingCatalog.GuidePage, fails);
        }
        yield return LeaveByTab("the setup's first step");

        // NEXT: the belt step, not done yet; left by the tab too.
        done.Value = false;
        yield return OpenRow(SettingCatalog.SetupPage);
        yield return ClickRow(SetupNav);
        NavState(menu, SettingCatalog.HelpPage, SettingCatalog.SetupPage, fails);
        EndIs(menu, SetupBeltNav, "Done", fails);
        var belt = BeltEntries(fails);
        notes.Add($"belt rows {RowsInOrder(menu, "the belt step", belt, true, fails)}");
        if (done.Value)
            fails.Add("NEXT marked the setup done");
        yield return ShotAt("vr-662-setup-belt", CentreOf(menu.transform));
        yield return LeaveByTab("the setup's belt step");

        // Opened again it starts at the first step. DONE on the second marks it and shows Help's first page.
        done.Value = false;
        yield return OpenRow(SettingCatalog.SetupPage);
        EndIs(menu, SetupNav, "Next", fails);
        yield return ClickRow(SetupNav);
        yield return ClickRow(SetupBeltNav);
        yield return Frames(2);
        if (!done.Value)
            fails.Add("DONE did not mark the setup done");
        NavState(menu, SettingCatalog.HelpPage, SettingCatalog.GuidePage, fails);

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

    /// <summary>Label keys of the action beside the page buttons, by which <see cref="ClickRow"/> presses it: NEXT and
    /// DONE of the setup's two steps, and Advanced.</summary>
    const string SetupNav = "PEAKXR_NAV_SETUP",
        SetupBeltNav = "PEAKXR_NAV_SETUP_BELT",
        AdvancedKey = "PEAKXR_ADVANCED";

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

    /// <summary>The navigation button on show whose label key is <paramref name="key"/>, or null.</summary>
    static Button NavButton(string key) =>
        ShownGuideRow(key) is { } row && row.Spot != null ? row.Spot.GetComponent<Button>() : null;

    /// <summary>The page on show in <paramref name="menu"/>, or null on the plain-rows fallback.</summary>
    static VRTabLayout PageOn(SharedSettingsMenu menu)
    {
        var layout = menu != null ? menu.m_settingsContentParent.GetComponent<VRTabLayout>() : null;
        return VRTabGrid.Shown && layout != null && layout.Grid != null ? layout : null;
    }

    /// <summary>Every category, page and action button of the page on show.</summary>
    static List<Button> NavButtonsOf(SharedSettingsMenu menu)
    {
        var buttons = new List<Button>();
        var layout = PageOn(menu);
        if (layout == null)
            return buttons;
        buttons.AddRange(layout.Column);
        buttons.AddRange(layout.Chips);
        if (layout.End != null)
            buttons.Add(layout.End);
        return buttons;
    }

    static string Caption(Button button) => button.GetComponentInChildren<TMP_Text>(true).text;

    /// <summary>The button is drawn as the open one: its colours go to the game's selected box, not the plain one.</summary>
    static bool Marked(Button button) =>
        button.targetGraphic != button.GetComponentInChildren<Image>(true);

    static void CaptionsAre(
        SharedSettingsMenu menu,
        string what,
        bool column,
        List<string> want,
        List<string> fails
    )
    {
        var layout = PageOn(menu);
        var shown =
            layout == null
                ? new List<string>()
                : (column ? layout.Column : layout.Chips).ConvertAll(Caption);
        bool same = shown.Count == want.Count;
        for (int i = 0; same && i < want.Count; i++)
            same = shown[i].Equals(want[i], StringComparison.OrdinalIgnoreCase);
        if (!same)
            fails.Add($"{what}: [{string.Join(", ", shown)}], want [{string.Join(", ", want)}]");
    }

    /// <summary>The page on show is <paramref name="page"/>, with its category's and its own button marked and no other;
    /// Graphics is a category and a page at once and has no page button.</summary>
    static void NavState(SharedSettingsMenu menu, string category, string page, List<string> fails)
    {
        if (VRTab.OpenPage != page)
            fails.Add($"the VR tab shows {VRTab.OpenPage}, want {page}");
        var marked = new List<string>();
        foreach (var button in NavButtonsOf(menu))
        {
            var key = button.GetComponent<GuideRowHover>().Row.GetDisplayName();
            if (key.StartsWith("PEAKXR_ROW_", StringComparison.Ordinal) && Marked(button))
                marked.Add(key.Substring("PEAKXR_ROW_".Length));
        }
        var want = category == page ? page : $"{category}, {page}";
        var shown = string.Join(", ", marked);
        if (shown != want)
            fails.Add($"marked buttons [{shown}], want [{want}]");
    }

    /// <summary>The action beside the page buttons is <paramref name="key"/> and reads
    /// <paramref name="caption"/>.</summary>
    static void EndIs(SharedSettingsMenu menu, string key, string caption, List<string> fails)
    {
        var layout = PageOn(menu);
        var end = layout != null ? layout.End : null;
        string shownKey =
            end != null ? end.GetComponent<GuideRowHover>().Row.GetDisplayName() : null;
        string shown = end != null ? Caption(end) : null;
        if (shownKey != key || !caption.Equals(shown, StringComparison.OrdinalIgnoreCase))
            fails.Add(
                $"the action on {VRTab.OpenPage} is '{shown}' ({shownKey}), want '{caption}' ({key})"
            );
    }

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

    /// <summary>Clicks the category or page button that opens <paramref name="pageId"/> and waits for the fill.</summary>
    static IEnumerator OpenRow(string pageId) => ClickRow("PEAKXR_ROW_" + pageId);

    /// <summary>Clicks the guide row or navigation button on show labelled <paramref name="nameKey"/>, as its button
    /// does, and waits for the fill.</summary>
    static IEnumerator ClickRow(string nameKey)
    {
        var row = ShownGuideRow(nameKey);
        if (row == null)
            Plugin.Log.LogInfo($"[selftest] no VR tab row or button {nameKey} on show");
        else
            GuideRows.Click(row);
        yield return Wait(FillSeconds);
    }

    /// <summary>The page's scroll view, or null.</summary>
    static ScrollRect PageScroll(SharedSettingsMenu menu)
    {
        var layout = menu != null ? menu.m_settingsContentParent.GetComponent<VRTabLayout>() : null;
        return layout != null ? layout.Scroll : null;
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
