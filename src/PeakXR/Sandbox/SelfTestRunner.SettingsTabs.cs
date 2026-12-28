using System.Collections;
using System.Collections.Generic;
using System.Linq;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.UI.Common;
using PeakXR.UI.Guide;
using PeakXR.UI.Settings;
using PeakXR.UI.World;
using PeakXR.VR;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zorro.ControllerSupport;

namespace PeakXR.Sandbox;

/// <summary>The settings window as a whole (#463): every section readable and uncut on every way into it, and the game's own
/// page again once VR stops.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>What <see cref="SettingsTabsStep"/> and the title's vr.30 collect about one settings window.</summary>
    sealed class WindowCheck
    {
        public SharedSettingsMenu Menu;
        public readonly List<string> Fails = new();
        public readonly List<string> Notes = new();

        /// <summary>The smallest text judged so far, in degrees, and where.</summary>
        public float Least = float.MaxValue;
        public string LeastAt;

        /// <summary>What the menu measured on the first page read; it is centred on this, so it must not change.</summary>
        public (Vector2 Size, Vector2 Centre)? Content;
    }

    /// <summary>
    /// vr.680: the settings window. Opened again from the pause menu's main page with nothing clicked, it is where it was
    /// left and keeps its smallest text at <see cref="ReadableText.MinDegrees"/> (the game fills the page in
    /// <c>OnEnable</c>, while the canvas still has the main page's scale). So does every section, with no text, section name
    /// or caption cut. The menu stands still: what it measures, and so its place, is the same in every section, with every
    /// page's button open, before a practice and in the setup. Then a menu 2.4 m wide and <c>UI.TextScale</c> 1.5 and 2,
    /// each changed with the window open. Shots of every section for the picture check (#178). The caller puts the settings
    /// back.
    /// </summary>
    IEnumerator SettingsTabsStep()
    {
        // The setup marks itself done when it is left, and its second step needs a belt.
        setupSaved.Clear();
        if (GuideFeature.SetupDone is { } done)
            setupSaved.Add((done, done.GetSerializedValue()));
        if (Bound("Inventory", "BodySlots") is { } bodySlots)
        {
            setupSaved.Add((bodySlots, bodySlots.GetSerializedValue()));
            bodySlots.BoxedValue = true;
        }

        yield return OpenVRTab(SettingCatalog.ItemsBeltPage);
        if (!stepOk)
            yield break;
        yield return HandsAside();
        var menu = vrTabMenu;
        var check = new WindowCheck { Menu = menu };
        yield return CloseAndOpen(menu);
        if (!stepOk)
            yield break;
        yield return Wait(0.5f);
        JudgeWindow(check, "opened cold");
        if (VRTab.Place.Row != "page." + SettingCatalog.ItemsBeltPage)
            check.Fails.Add(
                $"opened again it stands at {VRTab.Place.Row}, want the page left open"
            );
        yield return ShotAt("vr-680-cold", CentreOf(menu.transform), 0f, hideBody: true);

        yield return AllBuilt(menu);
        var window = SettingsWindow.On(menu);
        foreach (var section in window.Sections.ToArray())
        {
            window.EntryOf(section.Id).onClick.Invoke();
            // Past the menu's slow re-measure (0.5 s).
            yield return Wait(0.7f);
            JudgeWindow(check, section.Title);
            yield return ShotAt(
                $"vr-680-{section.Title.Replace(' ', '-')}",
                CentreOf(menu.transform),
                0f,
                hideBody: true
            );
        }
        check.Notes.Add($"{window.Sections.Count} sections");
        yield return MenuStill(check);
        yield return OtherMenuSettings(check);

        check.Notes.Add(F($"smallest text {check.Least:0.00} deg ({check.LeastAt})"));
        SetupRestore();
        Conclude(check.Fails, check.Notes);
    }

    /// <summary>The window as it stands: readable, uncut, on top of a wall that holds the menu, and the menu as large as on
    /// the first look.</summary>
    static void JudgeWindow(WindowCheck check, string when, bool still = true)
    {
        if (SettingsWindow.On(check.Menu) is not { } window)
        {
            check.Fails.Add($"{when}: the settings window is not on show");
            return;
        }
        var root = window.Plate.transform;
        if (still)
            JudgeStill(check, when);
        JudgeFloor(check, when, root);
        TextsCut(root, when, check.Fails);
        NamesWhole(window, when, check.Fails);
        if (WorldCanvases.WallOnTopOf(check.Menu) && !OnTop.AllOnTop(root))
            check.Fails.Add($"{when}: the menu is drawn on top of a wall but the window is not");
    }

    /// <summary>vr.680: the menu measures the same with every page's button open and in the window's other views.</summary>
    static IEnumerator MenuStill(WindowCheck check)
    {
        MoreOpen(open: true);
        GuideRows.Rebuild();
        SettingsWindow.On(check.Menu).List.Bar.value = 1f;
        yield return Wait(0.7f);
        JudgeWindow(check, "every page open, at the end");
        MoreOpen(open: false);
        if (!GuideRows.Shown)
        {
            check.Notes.Add("practice view and setup not judged: ui.guide not shown");
            yield break;
        }
        GuideRows.ComfortFirst = true;
        GuideRows.Rebuild();
        yield return Wait(0.7f);
        JudgeWindow(check, "the choices before a practice");
        ViewIs(check.Menu, SettingsView.Practice, "Start", check.Fails);
        GuideRows.ComfortFirst = false;
        yield return ToBeltStep(check.Menu, check.Fails);
        yield return Wait(0.7f);
        JudgeWindow(check, "the setup's belt step");
        yield return GoToPage(check.Menu, SettingCatalog.DefaultPage);
    }

    /// <summary>vr.680: another menu width and larger text, each changed while the window is open, so it must fit itself
    /// again without a click.</summary>
    IEnumerator OtherMenuSettings(WindowCheck check)
    {
        var menu = check.Menu;
        foreach (
            var (key, value) in new[]
            {
                ("MenuWidth", 2.4f),
                ("TextScale", 1.5f),
                ("TextScale", 2f),
            }
        )
        {
            if (Bound("UI", key) is not { } entry)
            {
                check.Fails.Add($"no UI.{key}");
                continue;
            }
            string was = entry.GetSerializedValue();
            setupSaved.Add((entry, was));
            entry.BoxedValue = value;
            // Past the refit and the menu's re-measure.
            yield return Wait(1.2f);
            yield return AllBuilt(menu);
            var what = F($"UI.{key} {value:0.0}");
            if (SettingsWindow.On(menu) is not { } window)
            {
                check.Fails.Add($"{what}: the settings window is gone");
                yield break;
            }
            // Another width measures otherwise by design.
            yield return WalkRows(window, () => JudgeWindow(check, what, still: false));
            window.List.Bar.value = 0f;
            yield return Frames(2);
            yield return ShotAt(
                F($"vr-680-{key}-{value:0.0}"),
                CentreOf(menu.transform),
                0f,
                hideBody: true
            );
            entry.SetSerializedValue(was);
            yield return Wait(FillSeconds);
        }
    }

    bool vrStoppedHere;

    /// <summary>
    /// vr.681: once VR stops the settings page is the game's own again: its title, strip, tabs, Back and content area as
    /// they were before VR touched them (read on the closed menu after a <c>Restore</c>), its rows in its own list, and
    /// nothing of the mod's left but the "VR" tab. With one of the game's sections lit its tab is selected; with one of the
    /// mod's the VR tab shows the same list with only the mod's sections, and every control in it works. Each start with the
    /// menu open brings the window back with no plate flashing white, also over that form, with a VR tab taken away, and with
    /// another mod's page on show. The caller turns VR back on (<see cref="VRBackOn"/>).
    /// </summary>
    IEnumerator SettingsRestoreStep()
    {
        if (UISettingsFeature.TabsRef == null)
        {
            Fail("ui.settings inactive");
            yield break;
        }
        yield return Until(() => !GUIManager.InPauseMenu, 3f, "pause menu did not close");
        if (!stepOk)
            yield break;
        var pages = FindObjectsByType<PauseMenuSettingsMenuPage>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None
        );
        var menu = pages.Length > 0 ? pages[0].sharedSettingsMenu : null;
        if (menu == null)
        {
            Fail("no settings page in the pause menu");
            yield break;
        }
        var fails = new List<string>();
        // Closing the menu leaves the game's parts off.
        SettingsWindow.Restore(menu);
        yield return null;
        var vanilla = GameLook(menu);
        if (vanilla.Find(part => !part.On) is { Part: { } off })
        {
            Fail($"set-up: {off} is off after a restore of the closed menu");
            yield break;
        }
        if (vanilla.Count < 10)
        {
            Fail($"set-up: only {vanilla.Count} parts of the game's page found");
            yield break;
        }
        var general = SettingsSections.IdOf(SettingsCategory.General);

        // 1. Opened twice and filled once more with General lit, then VR stops.
        VRTab.Place.Open(general);
        yield return CloseAndOpen(menu);
        if (!stepOk)
            yield break;
        yield return HandsAside();
        yield return CloseAndOpen(menu);
        if (!stepOk)
            yield break;
        menu.ShowSettings(SettingsCategory.General);
        yield return Frames(2);
        if (SettingsWindow.On(menu) is not { World: true } window || !window.IsLit(general))
            fails.Add("set-up: the window does not show General in VR");
        yield return StopVR(menu);
        Vanilla("stopped at General", SettingsCategory.General);

        // 2. Started in the open menu.
        yield return StartVR("started with the menu open", menu, fails);
        if (SettingsWindow.On(menu) is not { } again || !again.IsLit(general))
            fails.Add("started with the menu open: not at General");

        // 3. Stopped with a section of the mod lit.
        yield return GoToPage(menu, SettingCatalog.ComfortPage);
        yield return StopVR(menu);
        yield return MonitorForm(menu, vanilla, fails);

        // 4. The game's tab there and back.
        var tabs = UISettingsFeature.TabsRef(menu);
        tabs.Select(SettingsSections.TabOf(menu, SettingsCategory.General));
        yield return Wait(0.3f);
        Vanilla("General on the monitor", SettingsCategory.General);
        tabs.Select(SettingsSections.TabOf(menu, VRTab.Category));
        yield return Wait(0.3f);
        if (SettingsWindow.On(menu) is not { World: false })
            fails.Add("the VR tab chosen again on the monitor shows no settings");
        // The game's page throws on this setting, and the form still leaves it.
        AddStandIn(new HomelessStandIn(SettingsCategory.General));
        try
        {
            tabs.Select(SettingsSections.TabOf(menu, SettingsCategory.General));
            fails.Add("set-up: the game's page took a setting that throws for its category");
        }
        catch (System.InvalidOperationException)
        {
            // The game's own failure, as without the mod.
        }
        finally
        {
            StandInsRestore();
        }
        yield return Frames(2);
        if (menu.TryGetComponent<SettingsWindow>(out _))
            fails.Add("General with a setting that throws leaves the mod's settings on show");
        tabs.Select(SettingsSections.TabOf(menu, VRTab.Category));
        yield return Wait(0.3f);

        // 5. Started over that form.
        yield return StartVR("started on the VR tab", menu, fails);
        if (menu.m_settingsContentParent.Find("PeakXR_Settings") != null)
            fails.Add("started on the VR tab: the monitor's page is left");

        // 6. Stopped closed, opened flat.
        window = SettingsWindow.On(menu);
        if (window != null)
            window.EntryOf(general).onClick.Invoke();
        tabs.selectedButton = SettingsSections.TabOf(menu, SettingsCategory.General);
        ClosePause();
        yield return Until(() => !GUIManager.InPauseMenu, 3f, "pause menu did not close");
        if (!stepOk)
            yield break;
        yield return StopVR(menu);
        yield return OpenSettingsPage();
        if (!stepOk)
            yield break;
        yield return PageSettled(menu);
        Vanilla("opened flat", SettingsCategory.General);

        // 7. As a menu that was open before VR ever started: no VR tab yet.
        if (SettingsSections.TabOf(menu, VRTab.Category) is { } old)
        {
            tabs.buttons.Remove(old);
            Destroy(old.gameObject);
            yield return null;
        }
        else
            fails.Add("set-up: no VR tab to take away");
        yield return StartVR("started with no VR tab", menu, fails);
        if (SettingsSections.TabOf(menu, VRTab.Category) == null)
            fails.Add("VR started in an open menu added no VR tab");
        yield return StopVR(menu);
        Vanilla("stopped with the new VR tab", SettingsCategory.General);
        yield return StartVR("started again", menu, fails);

        // 8. Stopped on the page of another mod.
        const SettingsCategory added = (SettingsCategory)77;
        AddTestTab(menu, added, "Test tab");
        GuideRows.Rebuild();
        yield return Wait(0.3f);
        if (SettingsWindow.On(menu) is { } shown)
            shown.EntryOf(SettingsSections.IdOf(added)).onClick.Invoke();
        yield return Wait(0.3f);
        yield return StopVR(menu);
        if (tabs.selectedButton != testTab || !testMarker.activeInHierarchy)
            fails.Add("stopped on another mod's page: its tab or its page is gone");
        Vanilla("stopped on another mod's page", null);
        TestTabRestore();
        yield return null;
        yield return StartVR("started last", menu, fails);
        Conclude(fails, new List<string> { $"{vanilla.Count} parts of the game's page, 5 stops" });

        void Vanilla(string when, SettingsCategory? open) =>
            VanillaMisses(when, menu, vanilla, open, fails);
    }

    /// <summary>vr.681: the mod's settings on the monitor, on the VR tab of the game's own page.</summary>
    static IEnumerator MonitorForm(
        SharedSettingsMenu menu,
        List<(string Part, bool On, string Look)> vanilla,
        List<string> fails
    )
    {
        const string when = "stopped at Comfort";
        var tabs = UISettingsFeature.TabsRef(menu);
        if (tabs.selectedButton == null || tabs.selectedButton.category != VRTab.Category)
            fails.Add($"{when}: the VR tab is not the open one");
        if (SettingsWindow.On(menu) is not { World: false } window)
        {
            fails.Add($"{when}: the VR tab shows no settings");
            yield break;
        }
        SameParts(when, menu, vanilla, fails);
        if (window.Ribbon != null)
            fails.Add($"{when}: a second Back is drawn");
        var want = SettingCatalog.Children(SettingCatalog.MainPage).Select(p => p.Id);
        if (!want.SequenceEqual(window.Sections.Select(s => s.Id), System.StringComparer.Ordinal))
            fails.Add($"{when}: the sections are not exactly the mod's");
        if (!window.IsLit(SettingCatalog.ComfortPage))
            fails.Add($"{when}: it shows {window.List.Lit}, want Comfort");
        var area = (RectTransform)menu.m_settingsContentParent;
        var corners = new Vector3[4];
        window.Plate.rectTransform.GetWorldCorners(corners);
        foreach (var corner in corners)
        {
            Vector2 at = area.InverseTransformPoint(corner);
            var room = area.rect;
            if (
                at.x < room.xMin - 2f
                || at.x > room.xMax + 2f
                || at.y < room.yMin - 2f
                || at.y > room.yMax + 2f
            )
            {
                fails.Add(F($"{when}: a corner at {at} runs out of the game's page {room}"));
                break;
            }
        }

        var turning = Bound("Comfort", "TurnMode");
        var choice = ChoicesOf(RowOf(turning)).Find(b => !IsChosen(b));
        if (choice == null)
            fails.Add($"{when}: the Turning row has no other choice");
        else
        {
            string was = turning.GetSerializedValue();
            choice.onClick.Invoke();
            yield return null;
            if (turning.GetSerializedValue() == was || !IsChosen(choice))
                fails.Add($"{when}: a click on a choice of Turning did not set it");
            turning.SetSerializedValue(was);
        }

        VRTab.Show(menu, SettingCatalog.InterfaceMenusPage);
        yield return AllBuilt(menu);
        foreach (var key in new[] { "MenuWidth", "MenuDistance", "TextScale" })
        {
            var number = NumberOf(RowOf("UI", key));
            float was = number.Value;
            number.Take(number.Scale.Step(was, up: number.Scale.AtMin(was), big: false));
            yield return Frames(2);
            // A mouse that drags the bar would lose it.
            if (NumberOf(RowOf("UI", key)) != number)
                fails.Add($"{when}: a change of UI.{key} built its row again");
            NumberOf(RowOf("UI", key)).Take(was);
            yield return Frames(2);
        }

        VRTab.Show(menu, SettingCatalog.CompatPage);
        yield return AllBuilt(menu);
        int before = window.List.Items.Count;
        ClickHeading(menu, SettingCatalog.CompatPage, fails);
        yield return Frames(2);
        if (window.List.Items.Count <= before)
            fails.Add($"{when}: Report opens no rows");
        ClickHeading(menu, SettingCatalog.CompatPage, fails);
        VRTab.Show(menu, SettingCatalog.ComfortPage);
        yield return Frames(2);
    }

    /// <summary>VR off, and the wait until the menu is the monitor's.</summary>
    IEnumerator StopVR(SharedSettingsMenu menu)
    {
        vrStoppedHere = true;
        VRSession.SetActive(false);
        // The menu goes back in the next frame, and what is destroyed goes at its end.
        yield return Wait(0.5f);
        yield return PageSettled(menu);
    }

    /// <summary>Waits until the menu's page has held its size for 20 frames. After a stop the canvas goes through several
    /// sizes, one per frame, and a frame takes long while the renderer is built again, so half a second can be three
    /// frames: a layout read then is of one size and the page of the next.</summary>
    IEnumerator PageSettled(SharedSettingsMenu menu)
    {
        const int hold = 20;
        var content = (RectTransform)menu.m_settingsContentParent;
        var strip = (RectTransform)UISettingsFeature.TabsRef(menu).transform;
        var last = (content.rect.size, strip.rect.size);
        int held = 0;
        float end = Now + 5f;
        while (held < hold && Now < end)
        {
            yield return null;
            var now = (content.rect.size, strip.rect.size);
            held = now == last ? held + 1 : 0;
            last = now;
        }
        if (held < hold)
            Fail(
                F($"the settings page never holds its size after VR stopped, last {last.Item1:0}")
            );
    }

    /// <summary>VR on again; the window is back, and in the frames after that no plate is drawn lighter than its own states
    /// (a new tint fades from white otherwise).</summary>
    IEnumerator StartVR(string when, SharedSettingsMenu menu, List<string> fails)
    {
        VRSession.SetActive(true);
        vrStoppedHere = false;
        bool InVR() => SettingsWindow.On(menu) is { World: true };
        yield return WaitFor(InVR, 5f);
        if (!InVR())
        {
            fails.Add($"{when}: the window is not shown in VR");
            yield break;
        }
        if (InputHandler.GetCurrentUsedInputScheme() == InputScheme.Unknown)
            fails.Add($"{when}: the game is on neither its keyboard nor its gamepad scheme");
        for (int frame = 1; frame <= 3; frame++)
        {
            NoFlash($"{when}, frame {frame}", SettingsWindow.On(menu), fails);
            yield return null;
        }
        yield return Wait(1f);
    }

    /// <summary>No control's plate is drawn lighter than the lightest of its own state colours.</summary>
    static void NoFlash(string when, SettingsWindow window, List<string> fails)
    {
        if (window == null)
            return;
        foreach (var control in window.Plate.GetComponentsInChildren<Selectable>(false))
        {
            var plate = control.targetGraphic;
            if (plate == null || control.transition != Selectable.Transition.ColorTint)
                continue;
            var colors = control.colors;
            var shown = plate.canvasRenderer.GetColor();
            for (int channel = 0; channel < 3; channel++)
            {
                float lightest = Mathf.Max(
                    Mathf.Max(colors.normalColor[channel], colors.highlightedColor[channel]),
                    Mathf.Max(colors.pressedColor[channel], colors.disabledColor[channel])
                );
                if (shown[channel] <= lightest + 0.02f)
                    continue;
                fails.Add(
                    F(
                        $"{when}: '{control.name}' flashes ({shown[channel]:0.00} in a channel that goes to {lightest:0.00})"
                    )
                );
                break;
            }
        }
    }

    /// <summary>VR on again after a vr.681 that ended with it off, or every later VR step would be skipped.</summary>
    IEnumerator VRBackOn()
    {
        if (!vrStoppedHere)
            yield break;
        vrStoppedHere = false;
        VRSession.SetActive(true);
        yield return Wait(1f);
    }

    /// <summary>What is not the game's own on <paramref name="menu"/>. With <paramref name="open"/> that tab is the open
    /// one and has the game's rows; null for another mod's tab, which has none.</summary>
    static void VanillaMisses(
        string when,
        SharedSettingsMenu menu,
        List<(string Part, bool On, string Look)> vanilla,
        SettingsCategory? open,
        List<string> fails
    )
    {
        if (menu.TryGetComponent<SettingsWindow>(out _))
            fails.Add($"{when}: the SettingsWindow is left");
        foreach (var t in menu.GetComponentsInChildren<Transform>(true))
            if (
                t.name.StartsWith("PeakXR_", System.StringComparison.Ordinal)
                && t.name != "PeakXR_VRTab"
            )
                fails.Add($"{when}: {t.name} is left");
        SameParts(when, menu, vanilla, fails);
        StripLaid(when, menu, fails);
        if (open is not { } category)
            return;

        var selected = UISettingsFeature.TabsRef(menu).selectedButton;
        if (selected == null || selected.category != category)
            fails.Add(
                $"{when}: the open tab is {(selected != null ? selected.category : null)}, want {category}"
            );
        // Only read here: a renamed field must not take the feature down.
        var cells = GameMember.Field<SharedSettingsMenu, List<SettingsUICell>>("m_spawnedCells")(
            menu
        );
        if (cells.Count == 0)
            fails.Add($"{when}: the open tab has no rows");
        foreach (var cell in cells)
            if (cell == null || cell.transform.parent != menu.m_settingsContentParent)
            {
                fails.Add($"{when}: a row is destroyed or not in the game's list");
                break;
            }
    }

    static void SameParts(
        string when,
        SharedSettingsMenu menu,
        List<(string Part, bool On, string Look)> vanilla,
        List<string> fails
    )
    {
        var now = GameLook(menu);
        if (now.Count != vanilla.Count)
            fails.Add($"{when}: {now.Count} parts of the game's page, want {vanilla.Count}");
        for (int i = 0; i < now.Count && i < vanilla.Count; i++)
            if (now[i] != vanilla[i])
                fails.Add(
                    $"{when}: {now[i].Part} is [{now[i].Look}] on {now[i].On}, want {vanilla[i].Part} [{vanilla[i].Look}] on {vanilla[i].On}"
                );
    }

    /// <summary>The game's tabs lie in its strip as the strip's own layout puts them now. Their places cannot be compared
    /// with a reading: they follow the size of the game's window and the number of tabs, and in a menu that was never open
    /// flat they are still what the scene was saved with.</summary>
    static void StripLaid(string when, SharedSettingsMenu menu, List<string> fails)
    {
        var strip = (RectTransform)UISettingsFeature.TabsRef(menu).transform;
        var tabs = SettingsSections.TabsOf(menu).ConvertAll(t => (RectTransform)t.transform);
        var before = tabs.ConvertAll(t => (t.anchoredPosition, t.rect.size));
        LayoutRebuilder.ForceRebuildLayoutImmediate(strip);
        for (int i = 0; i < tabs.Count; i++)
        {
            var (at, size) = before[i];
            if (size.x < 1f || size.y < 1f)
                fails.Add($"{when}: the tab {tabs[i].name} has no size");
            else if (
                OffBy(at, tabs[i].anchoredPosition) > 1f
                || OffBy(size, tabs[i].rect.size) > 1f
            )
                fails.Add(
                    F(
                        $"{when}: the tab {tabs[i].name} lies at {at:0.0}, size {size:0.0}, the strip puts it at {tabs[i].anchoredPosition:0.0}, size {tabs[i].rect.size:0.0}"
                    )
                );
        }
    }

    /// <summary>Whether they are on, and the parent, rect and text settings, of the header, the tab strip, Back, the content
    /// area and the game's five tabs with their names. Tabs a mod added are left out, and so is what the game itself moves:
    /// the place of a tab in its strip (<see cref="StripLaid"/>) and the scale of Back, whose animation grows it while the
    /// mouse is on it.</summary>
    static List<(string Part, bool On, string Look)> GameLook(SharedSettingsMenu menu)
    {
        var look = new List<(string Part, bool On, string Look)>();
        void Add(string part, RectTransform rect, TMP_Text text)
        {
            var at = F(
                $"in {(rect.parent != null ? rect.parent.name : "nothing")}, pivot {rect.pivot:0.00}"
            );
            if (rect.parent == null || !rect.parent.TryGetComponent<LayoutGroup>(out _))
                at += F(
                    $", anchors {rect.anchorMin:0.00} {rect.anchorMax:0.00}, pos {rect.anchoredPosition:0.0}, size {rect.sizeDelta:0.0}"
                );
            if (!rect.TryGetComponent<Animator>(out _))
                at += F($", scale {rect.localScale:0.00}");
            // An auto-sized text writes its font size itself, whenever it is drawn.
            var type =
                text == null
                    ? ""
                    : F(
                        $"; enabled {text.enabled}, auto {text.enableAutoSizing} {text.fontSizeMin:0.0}-{text.fontSizeMax:0.0}, font {(text.enableAutoSizing ? 0f : text.fontSize):0.0}, {text.textWrappingMode}, margin {text.margin:0.0}"
                    );
            look.Add((part, rect.gameObject.activeSelf, at + type));
        }
        // The SETTINGS title: the localised text right under the menu.
        foreach (Transform child in menu.transform)
            if (
                child.TryGetComponent<TMP_Text>(out var header)
                && child.TryGetComponent<LocalizedText>(out _)
            )
                Add("the title", header.rectTransform, header);
        var tabs = UISettingsFeature.TabsRef(menu);
        Add("the tab strip", (RectTransform)tabs.transform, null);
        Add("the content area", (RectTransform)menu.m_settingsContentParent, null);
        if (SettingsWindow.BackOf(menu) is { } back)
        {
            Add("Back", (RectTransform)back.transform, null);
            var caption = back.GetComponentInChildren<TMP_Text>(true);
            Add("Back's text", caption.rectTransform, caption);
        }
        foreach (var tab in tabs.GetComponentsInChildren<SettingsTABSButton>(true))
        {
            if (!System.Enum.IsDefined(typeof(SettingsCategory), tab.category))
                continue;
            Add($"the {tab.category} tab", (RectTransform)tab.transform, null);
            Add($"the {tab.category} tab's name", tab.text.rectTransform, tab.text);
        }
        return look;
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>The smallest text drawn under <paramref name="root"/> meets <see cref="ReadableText.MinDegrees"/>.</summary>
    static void JudgeFloor(WindowCheck check, string when, Transform root)
    {
        var rig = VRRig.Instance;
        if (rig == null || rig.Head == null)
        {
            check.Fails.Add($"{when}: no VR rig head");
            return;
        }
        float smallest = SmallestText(root, rig.Head.position, out var what);
        if (what == null)
        {
            check.Fails.Add($"{when}: no text drawn");
            return;
        }
        if (smallest < check.Least)
            (check.Least, check.LeastAt) = (smallest, $"{when}: {what}");
        if (smallest < ReadableText.MinDegrees - 0.05f)
            check.Fails.Add(
                F($"{when}: text {what} is {smallest:0.00} deg, under {ReadableText.MinDegrees}")
            );
    }

    /// <summary>The menu measures its content as on the first look, within a pixel: it is centred on that, so a section
    /// that measured otherwise would move it under the laser.</summary>
    static void JudgeStill(WindowCheck check, string when)
    {
        var tracked = TrackedOf(RootCanvasOf(check.Menu));
        if (tracked == null)
        {
            check.Fails.Add($"{when}: the menu is not placed in the world");
            return;
        }
        var (size, centre) = (tracked.ContentSize, tracked.ContentCenter);
        check.Content ??= (size, centre);
        var first = check.Content.Value;
        if (OffBy(size, first.Size) > 1f || OffBy(centre, first.Centre) > 1f)
            check.Fails.Add(
                F(
                    $"{when}: the menu measures {size:0.0} about {centre:0.0}, at first {first.Size:0.0} about {first.Centre:0.0}"
                )
            );
    }

    static float OffBy(Vector2 a, Vector2 b) =>
        Mathf.Max(Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y));

    /// <summary>The smallest em height in degrees, seen from <paramref name="eye"/>, of the text drawn under
    /// <paramref name="root"/>; <paramref name="what"/> names that text, null when none is drawn.</summary>
    static float SmallestText(Transform root, Vector3 eye, out string what)
    {
        float smallest = float.MaxValue;
        what = null;
        foreach (var text in root.GetComponentsInChildren<TMP_Text>())
        {
            // Only what is drawn: VR run 57 read a '0' at 0.19 deg that no frame shows (a template, placeholder or
            // faded part).
            var cr = text.canvasRenderer;
            if (
                !text.isActiveAndEnabled
                || string.IsNullOrWhiteSpace(text.text)
                || text.color.a * cr.GetAlpha() * cr.GetInheritedAlpha() < 0.1f
                || cr.cull
                || text.textInfo == null
                || text.textInfo.characterCount == 0
                || text.rectTransform.rect.width * text.rectTransform.rect.height < 1f
                // The letter an icon shows until the game has loaded its sprite: a picture, not text to read.
                || text.GetComponentInParent<LookIcon>() != null
            )
                continue;
            // Only what its scroll view shows: rows scrolled away are not read.
            var view = text.GetComponentInParent<RectMask2D>();
            if (
                view != null
                && !view.rectTransform.rect.Contains(
                    view.rectTransform.InverseTransformPoint(text.transform.position)
                )
            )
                continue;
            float deg = ReadableText.Degrees(
                text.fontSize * text.transform.lossyScale.y,
                Vector3.Distance(eye, text.transform.position)
            );
            if (deg >= smallest)
                continue;
            smallest = deg;
            what =
                $"'{text.text}' at {NameChain(text.transform, root)}, scale "
                + $"{text.transform.lossyScale.y:0.0000}, font {text.fontSize:0.#}";
        }
        return smallest;
    }
}
