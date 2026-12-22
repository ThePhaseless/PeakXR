using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.UI.Common;
using PeakXR.UI.Guide;
using PeakXR.UI.Settings;
using PeakXR.UI.World;
using PeakXR.VR;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Zorro.ControllerSupport;

namespace PeakXR.Sandbox;

/// <summary>The settings window as a whole (#463): every tab readable and uncut on every way into it, and the game's own
/// again once VR stops.</summary>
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
    /// vr.680: the settings window. Opened again from the pause menu's main page with no tab clicked, on the VR tab and on
    /// General, it keeps its smallest text at <see cref="ReadableText.MinDegrees"/> (the game fills the tab in
    /// <c>OnEnable</c>, while the canvas still has the main page's scale). So does every game tab and the first page of
    /// every VR category, top row included, with no text, tab name or button caption cut; a game tab's rows start at the
    /// window's left edge and scroll to the last one. The menu stands still: what it measures, and so its place, is the same
    /// on every tab, on the longest and the shortest pages and while BACK is grown by its hover. Then another
    /// <c>UI.MenuWidth</c> and <c>UI.TextScale</c> 1.5, each changed with the page open. Shots of every tab and category for
    /// the picture check (#178). The caller puts the settings back.
    /// </summary>
    IEnumerator SettingsTabsStep()
    {
        // The setup page marks the setup done when it is left, and its second step needs a belt.
        setupSaved.Clear();
        if (GuideFeature.SetupDone is { } done)
            setupSaved.Add((done, done.GetSerializedValue()));
        if (Bound("Inventory", "BodySlots") is { } bodySlots)
        {
            setupSaved.Add((bodySlots, bodySlots.GetSerializedValue()));
            bodySlots.BoxedValue = true;
        }

        yield return OpenVRTab();
        if (!stepOk)
            yield break;
        yield return HandsAside();
        var menu = vrTabMenu;
        var tabs = UISettingsFeature.TabsRef(menu);
        var vr = TabOf(menu, VRTab.Category);
        var check = new WindowCheck { Menu = menu };

        VRTabGrid.Select(menu, SettingCatalog.ComfortTurningPage);
        yield return Wait(FillSeconds);
        yield return ColdOpen(check, VRTab.Category);
        if (!stepOk)
            yield break;
        if (!VRTabGrid.Shown)
        {
            Fail("cold open: the VR tab fell back to plain rows (see the [ui.settings] warning)");
            yield break;
        }
        if (VRTab.Nav.Current != SettingCatalog.ComfortTurningPage)
            check.Fails.Add($"cold open shows {VRTab.Nav.Current}, want the page left open");
        if (TabOf(menu, SettingsCategory.General) is { } general)
        {
            tabs.Select(general);
            yield return Wait(FillSeconds);
            yield return ColdOpen(check, SettingsCategory.General);
            if (!stepOk)
                yield break;
        }
        else
            check.Fails.Add("no General tab");

        int judged = 0;
        foreach (var tab in tabs.buttons.ToArray())
        {
            if (tab == null || tab.category == VRTab.Category)
                continue;
            yield return JudgeGameTab(check, tab, $"vr-680-tab-{tab.category}");
            judged++;
        }

        tabs.Select(vr);
        yield return Wait(FillSeconds);
        foreach (var category in SettingCatalog.Children(SettingCatalog.MainPage))
        {
            yield return OpenRow(category.Id);
            if (SettingCatalog.CategoryOf(VRTab.OpenPage) != category.Id)
                check.Fails.Add($"{category.Title} opened {VRTab.OpenPage}");
            JudgeVRPage(check, category.Title);
            yield return ShotAt(
                $"vr-680-vr-{VRTab.Nav.Title.Replace(' ', '-')}",
                CentreOf(menu.m_settingsContentParent),
                0f,
                hideBody: true
            );
        }
        check.Notes.Add($"{judged} game tabs");
        yield return MenuStill(check);
        yield return OtherMenuSettings(check, vr);

        check.Notes.Add(F($"smallest text {check.Least:0.00} deg ({check.LeastAt})"));
        SetupRestore();
        Conclude(check.Fails, check.Notes);
    }

    /// <summary>vr.680: closes the pause menu, opens its settings again with <paramref name="selected"/> still the open tab
    /// and clicks nothing: a tab's click would lay the page out again and hide a wrong first fill.</summary>
    IEnumerator ColdOpen(WindowCheck check, SettingsCategory selected)
    {
        ClosePause();
        yield return Until(() => !GUIManager.InPauseMenu, 3f, "pause menu did not close");
        if (!stepOk)
            yield break;
        yield return OpenSettingsPage();
        if (!stepOk)
            yield break;
        yield return Wait(1f);
        var what = selected == VRTab.Category ? "VR" : selected.ToString();
        var open = UISettingsFeature.TabsRef(check.Menu).selectedButton;
        if (openedSettings != check.Menu || open == null || open.category != selected)
            check.Fails.Add($"cold open: the {what} tab is not the open one any more");
        if (ShownPage(check.Menu) == null)
            check.Fails.Add($"cold open: no page laid out on the {what} tab");
        JudgeFloor(check, $"{what} tab opened cold", check.Menu.transform);
        yield return ShotAt(
            $"vr-680-cold-{what}",
            CentreOf(check.Menu.m_settingsContentParent),
            0f,
            hideBody: true
        );
    }

    /// <summary>One of the game's tabs, selected here and left at its top: readable, uncut, across the window, scrolled to
    /// its last row, and drawn over a wall that holds the menu.</summary>
    IEnumerator JudgeGameTab(WindowCheck check, SettingsTABSButton tab, string shot)
    {
        var menu = check.Menu;
        var what = tab.category + " tab";
        UISettingsFeature.TabsRef(menu).Select(tab);
        // Past the menu's slow re-measure (0.5 s).
        yield return Wait(0.7f);
        JudgeStill(check, what);
        // The game fades its rows in one after another; a faded row is not read.
        yield return Wait(0.5f);
        var page = ShownPage(menu);
        if (page == null || page.VR || !menu.TryGetComponent<SettingsWindow>(out var window))
        {
            check.Fails.Add($"{what}: not laid out across the window");
            yield break;
        }
        JudgeFloor(check, what, menu.transform);
        TextsCut(page.Grid.transform, what, check.Fails);
        TabNamesCut(menu, what, check.Fails);
        int outside = RowsOutside(menu);
        if (outside > 0)
            check.Fails.Add($"{what}: {outside} rows outside the window");
        var topRow = menu.transform.Find("PeakXR_TopRow");
        if (
            WorldCanvases.WallOnTopOf(menu)
            && !(OnTop.AllOnTop(page.Grid.transform) && OnTop.AllOnTop(topRow))
        )
            check.Fails.Add(
                $"{what}: the menu is drawn on top of a wall but its page or top row is not"
            );
        if (page.Rows.Count == 0)
        {
            check.Fails.Add($"{what}: no rows");
            yield break;
        }
        ((RectTransform)page.Rows[0].transform).GetWorldCorners(edgeCorners);
        float left = menu.transform.InverseTransformPoint(edgeCorners[0]).x - window.Window.xMin;
        if (Mathf.Abs(left) > 5f)
            check.Fails.Add(F($"{what}: rows start {left:0} px off the window's left edge"));
        yield return ShotAt(shot, CentreOf(page.Grid.transform), 0f, hideBody: true);

        page.Scroll.verticalNormalizedPosition = 0f;
        yield return Wait(0.3f);
        var last = page.Rows[page.Rows.Count - 1];
        if (!Within((RectTransform)last.transform, page.Scroll.viewport, horizontal: false))
            check.Fails.Add($"{what}: scrolling to the end leaves the last row outside the view");
        page.Scroll.verticalNormalizedPosition = 1f;
    }

    /// <summary>The VR tab's page on show: readable with the top row, and no text or caption cut.</summary>
    static void JudgeVRPage(WindowCheck check, string name)
    {
        var page = PageOn(check.Menu);
        if (page == null || !page.VR)
        {
            check.Fails.Add($"{name}: the VR tab fell back to plain rows");
            return;
        }
        JudgeFloor(check, name, check.Menu.transform);
        TextsCut(page.Grid.transform, name, check.Fails);
        CutCaptions(check.Menu, name, "PeakXR_Nav", check.Fails);
        CutCaptions(check.Menu, name, "PeakXR_Action", check.Fails);
        TabNamesCut(check.Menu, name, check.Fails);
    }

    /// <summary>vr.680: the menu measures the same on the VR tab's longest page, on its shortest ones and while BACK is
    /// selected, which grows it as the laser does.</summary>
    static IEnumerator MenuStill(WindowCheck check)
    {
        var menu = check.Menu;
        if (LongestPage() is { } longest)
        {
            SelectWithAdvanced(menu, longest.Key);
            yield return Wait(0.7f);
            JudgeStill(check, longest.Title + " with Advanced");
        }
        var back = InfoCell.BackButton(menu);
        if (back != null && EventSystem.current != null)
        {
            EventSystem.current.SetSelectedGameObject(back.gameObject);
            yield return Wait(0.7f);
            JudgeStill(check, "BACK selected");
            EventSystem.current.SetSelectedGameObject(null);
        }
        else
            check.Fails.Add("no BACK button or event system");
        if (!GuideRows.Shown)
        {
            check.Notes.Add("comfort-first view and setup not judged: ui.guide not shown");
            yield break;
        }
        GuideRows.ComfortFirst = true;
        GuideRows.Rebuild();
        yield return Wait(0.7f);
        JudgeStill(check, "the comfort-first view");
        GuideRows.ComfortFirst = false;
        VRTabGrid.Select(menu, SettingCatalog.SetupPage);
        yield return Wait(FillSeconds);
        yield return ClickRow(SetupNav);
        EndIs(menu, SetupBeltNav, "Done", check.Fails);
        yield return Wait(0.7f);
        JudgeStill(check, "the setup's belt step");
    }

    /// <summary>vr.680: a menu of another width, then larger text, each changed while the VR tab's longest page is open, so
    /// the page must fit itself again without a fill; then the longest game tab.</summary>
    IEnumerator OtherMenuSettings(WindowCheck check, SettingsTABSButton vr)
    {
        var menu = check.Menu;
        var tabs = UISettingsFeature.TabsRef(menu);
        if (!LongestGameTab(tabs, out var longestTab, out _, out _) || longestTab == null)
        {
            check.Fails.Add("no game tab with settings");
            yield break;
        }
        var longest = LongestPage();
        foreach (var key in new[] { "MenuWidth", "TextScale" })
        {
            if (Bound("UI", key) is not { } entry || longest == null)
            {
                check.Fails.Add($"no UI.{key} or no page of settings");
                continue;
            }
            tabs.Select(vr);
            SelectWithAdvanced(menu, longest.Key);
            yield return Wait(FillSeconds);
            string was = entry.GetSerializedValue();
            setupSaved.Add((entry, was));
            // 2.4 m, or 2.2 m where 2.4 is the default this run already judged.
            float value =
                key == "TextScale" ? 1.5f
                : Mathf.Approximately((float)entry.DefaultValue, 2.4f) ? 2.2f
                : 2.4f;
            entry.BoxedValue = value;
            // Past the refit and the menu's re-measure.
            yield return Wait(1.2f);
            var what = F($"UI.{key} {value:0.0}");
            JudgeVRPage(check, $"{what}, {longest.Title}");
            foreach (var group in VRTab.BuildGroups())
                StripHolds(group, check.Fails);
            yield return ShotAt(
                $"vr-680-{key}",
                CentreOf(menu.m_settingsContentParent),
                0f,
                hideBody: true
            );

            tabs.Select(longestTab);
            yield return Wait(1.2f);
            var tabName = $"{what}, {longestTab.category} tab";
            JudgeFloor(check, tabName, menu.transform);
            if (ShownPage(menu) is { } page)
                TextsCut(page.Grid.transform, tabName, check.Fails);
            else
                check.Fails.Add($"{tabName}: not laid out");
            TabNamesCut(menu, tabName, check.Fails);
            entry.SetSerializedValue(was);
            yield return Wait(FillSeconds);
        }
    }

    bool vrStoppedHere;

    /// <summary>
    /// vr.681: once VR stops the settings page is the game's own again. Its top row's parts have the parents, rects and
    /// text settings they had before VR touched them (read on the closed menu), every tab button the game's look, the rows
    /// stand in the game's list, and nothing of the page is left: with the menu open, with it closed and opened flat, and
    /// with a VR tab that was added by a start in an open menu. Each start lays the page out again, with no tab flashing
    /// white. The caller turns VR back on (<see cref="VRBackOn"/>).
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
        var notes = new List<string>();
        bool touched = menu.TryGetComponent<SettingsWindow>(out _);
        if (touched)
        {
            VRTabGrid.Clear(menu);
            SettingsWindow.Restore(menu);
        }
        notes.Add(
            touched
                ? "compared with the menu after a first restore (an earlier step opened it)"
                : "compared with the untouched menu"
        );
        var vanilla = TopRowLook(menu);
        if (vanilla.Count < 4)
        {
            Fail($"only {vanilla.Count} parts of the game's top row found");
            yield break;
        }

        yield return OpenSettingsPage();
        if (!stepOk)
            yield break;
        yield return HandsAside();
        var tabs = UISettingsFeature.TabsRef(menu);
        var general = TabOf(menu, SettingsCategory.General);
        if (openedSettings != menu || general == null)
        {
            Fail("another settings page opened, or it has no General tab");
            yield break;
        }
        // A game tab: the VR tab keeps its page, at scale 1, after VR.
        tabs.Select(general);
        yield return Wait(0.7f);
        if (!LaidOut(menu))
            fails.Add("set-up: the General tab is not laid out for VR");

        yield return StopVR();
        VanillaMisses("stopped with the menu open", menu, vanilla, true, fails);
        yield return StartVR("started with the menu open", menu, fails);

        ClosePause();
        yield return Until(() => !GUIManager.InPauseMenu, 3f, "pause menu did not close");
        if (!stepOk)
            yield break;
        yield return StopVR();
        VanillaMisses("stopped with the menu closed", menu, vanilla, false, fails);
        yield return OpenSettingsPage();
        if (!stepOk)
            yield break;
        yield return Wait(0.5f);
        VanillaMisses("opened flat", menu, vanilla, true, fails);

        // As a menu that was open before VR ever started: no VR tab yet.
        if (TabOf(menu, VRTab.Category) is { } old)
        {
            tabs.buttons.Remove(old);
            Destroy(old.gameObject);
            yield return null;
        }
        else
            fails.Add("set-up: no VR tab to take away");
        yield return StartVR("started with no VR tab", menu, fails);
        if (TabOf(menu, VRTab.Category) == null)
            fails.Add("VR started in an open menu added no VR tab");
        yield return StopVR();
        VanillaMisses("stopped with the new VR tab", menu, vanilla, true, fails);
        yield return StartVR("started again", menu, fails);
        notes.Add($"{vanilla.Count} parts, {tabs.buttons.Count} tabs, 3 stops");
        Conclude(fails, notes);
    }

    IEnumerator StopVR()
    {
        vrStoppedHere = true;
        VRSession.SetActive(false);
        // The menu goes back in the next frame, and what is destroyed goes at its end.
        yield return Wait(0.5f);
    }

    /// <summary>VR on again; the page is laid out for it, and in the frames after that no tab is drawn lighter than its own
    /// states (a new tint fades from white otherwise).</summary>
    IEnumerator StartVR(string when, SharedSettingsMenu menu, List<string> fails)
    {
        VRSession.SetActive(true);
        vrStoppedHere = false;
        yield return WaitFor(() => LaidOut(menu), 5f);
        if (!LaidOut(menu))
        {
            fails.Add($"{when}: the page is not laid out for VR");
            yield break;
        }
        if (InputHandler.GetCurrentUsedInputScheme() == InputScheme.Unknown)
            fails.Add($"{when}: the game is on neither its keyboard nor its gamepad scheme");
        for (int frame = 1; frame <= 3; frame++)
        {
            foreach (var tab in UISettingsFeature.TabsRef(menu).buttons)
            {
                var button = tab.GetComponent<Button>();
                var states = button.colors;
                float lightest = Mathf.Max(
                    Mathf.Max(states.normalColor.grayscale, states.highlightedColor.grayscale),
                    Mathf.Max(states.pressedColor.grayscale, states.selectedColor.grayscale)
                );
                float shown = button.targetGraphic.canvasRenderer.GetColor().grayscale;
                if (shown > lightest + 0.02f)
                    fails.Add(
                        F($"{when}, frame {frame}: the {tab.category} tab flashes ({shown:0.00})")
                    );
            }
            yield return null;
        }
        yield return Wait(1f);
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

    /// <summary>What is not the game's own on <paramref name="menu"/>; <paramref name="rows"/>: its open tab must have
    /// rows.</summary>
    static void VanillaMisses(
        string when,
        SharedSettingsMenu menu,
        List<(string Part, string Look)> vanilla,
        bool rows,
        List<string> fails
    )
    {
        if (menu.TryGetComponent<SettingsWindow>(out _))
            fails.Add($"{when}: the SettingsWindow is left");
        foreach (var t in menu.GetComponentsInChildren<Transform>(true))
            if (t.name is "PeakXR_TopRow" or "PeakXR_SettingsPage")
                fails.Add($"{when}: {t.name} is left");

        var now = TopRowLook(menu);
        if (now.Count != vanilla.Count)
            fails.Add($"{when}: {now.Count} parts of the top row, want {vanilla.Count}");
        for (int i = 0; i < now.Count && i < vanilla.Count; i++)
            if (now[i] != vanilla[i])
                fails.Add(
                    $"{when}: {now[i].Part} is [{now[i].Look}], want {vanilla[i].Part} [{vanilla[i].Look}]"
                );

        foreach (
            var tab in UISettingsFeature
                .TabsRef(menu)
                .GetComponentsInChildren<SettingsTABSButton>(true)
        )
        {
            var box = tab.GetComponentInChildren<Image>(true);
            var transition = tab.GetComponent<Button>().transition;
            if (transition != Selectable.Transition.None)
                fails.Add($"{when}: the {tab.category} tab's transition is {transition}");
            if (box.color != Peak.UI.SettingsMenu.SettingsColors.BoxColor)
                fails.Add($"{when}: the {tab.category} tab's box is {box.color}");
            if (box.canvasRenderer.GetColor() != Color.white)
                fails.Add(
                    $"{when}: the {tab.category} tab's box is drawn {box.canvasRenderer.GetColor()}"
                );
            if (tab.TryGetComponent<LayoutElement>(out _))
                fails.Add($"{when}: the {tab.category} tab keeps a LayoutElement");
        }

        var cells = UISettingsFeature.CellsRef(menu);
        if (rows && cells.Count == 0)
            fails.Add($"{when}: the open tab has no rows");
        foreach (var cell in cells)
            if (cell == null || cell.transform.parent != menu.m_settingsContentParent)
            {
                fails.Add($"{when}: a row is destroyed or not in the game's list");
                break;
            }
    }

    /// <summary>Parent, rect and text settings of the header, the tab strip, BACK and every game tab's name, in the game's
    /// order. The VR tab is left out: it may not be there yet.</summary>
    static List<(string Part, string Look)> TopRowLook(SharedSettingsMenu menu)
    {
        var look = new List<(string Part, string Look)>();
        void Add(string part, RectTransform rect, TMP_Text text)
        {
            var at = F(
                $"in {(rect.parent != null ? rect.parent.name : "nothing")} at {rect.GetSiblingIndex()}, anchors {rect.anchorMin:0.00} {rect.anchorMax:0.00}, pivot {rect.pivot:0.00}, pos {rect.anchoredPosition:0.0}, size {rect.sizeDelta:0.0}, scale {rect.localScale:0.00}"
            );
            // An auto-sized text writes its font size itself, whenever it is drawn.
            var type =
                text == null
                    ? ""
                    : F(
                        $"; enabled {text.enabled}, auto {text.enableAutoSizing} {text.fontSizeMin:0.0}-{text.fontSizeMax:0.0}, font {(text.enableAutoSizing ? 0f : text.fontSize):0.0}, {text.textWrappingMode}, margin {text.margin:0.0}"
                    );
            look.Add((part, at + type));
        }
        var header = HeaderOf(menu);
        if (header != null)
            Add("the header", header.rectTransform, header);
        var tabs = UISettingsFeature.TabsRef(menu);
        Add("the tab strip", (RectTransform)tabs.transform, null);
        var back = InfoCell.BackButton(menu);
        if (back != null)
        {
            Add("BACK", (RectTransform)back.transform, null);
            var caption = back.GetComponentInChildren<TMP_Text>(true);
            Add("BACK's text", caption.rectTransform, caption);
        }
        foreach (var tab in tabs.GetComponentsInChildren<SettingsTABSButton>(true))
            if (tab.category != VRTab.Category)
                Add($"the {tab.category} tab's name", tab.text.rectTransform, tab.text);
        return look;
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>The SETTINGS title: the localised text right under the menu, or under PeakXR's top row while VR shows
    /// the page.</summary>
    static TMP_Text HeaderOf(SharedSettingsMenu menu)
    {
        var topRow = menu.transform.Find("PeakXR_TopRow");
        foreach (Transform child in topRow != null ? topRow : menu.transform)
            if (
                child.TryGetComponent<TMP_Text>(out var text)
                && child.TryGetComponent<LocalizedText>(out _)
            )
                return text;
        return null;
    }

    static SettingsTABSButton TabOf(SharedSettingsMenu menu, SettingsCategory category)
    {
        foreach (var tab in UISettingsFeature.TabsRef(menu).buttons)
            if (tab != null && tab.category == category)
                return tab;
        return null;
    }

    /// <summary>The page laid out on <paramref name="menu"/> for whichever tab is open, or null.</summary>
    static VRTabLayout ShownPage(SharedSettingsMenu menu) =>
        menu.m_settingsContentParent.TryGetComponent<VRTabLayout>(out var layout)
        && layout.Grid != null
            ? layout
            : null;

    static bool LaidOut(SharedSettingsMenu menu) =>
        menu.TryGetComponent<SettingsWindow>(out _)
        && menu.transform.Find("PeakXR_TopRow") != null
        && ShownPage(menu) != null;

    /// <summary>The VR tab's longest page of settings, Advanced included: the guide's demos and the compatibility report
    /// hold no setting rows.</summary>
    static VRGroup LongestPage()
    {
        VRGroup longest = null;
        foreach (var group in VRTab.BuildGroups())
            if (
                group.Rows.Exists(r => r is IConfigRow)
                && (longest == null || group.Rows.Count > longest.Rows.Count)
            )
                longest = group;
        return longest;
    }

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

    /// <summary>The menu measures its content as on the first page read, within a pixel: it is centred on that, so a page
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
                    $"{when}: the menu measures {size:0.0} about {centre:0.0}, on the first page {first.Size:0.0} about {first.Centre:0.0}"
                )
            );
    }

    static float OffBy(Vector2 a, Vector2 b) =>
        Mathf.Max(Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y));

    /// <summary>Tab names and BACK that are cut, on a second line or wider than their button. They overflow by the game's
    /// own setting, so <see cref="TextsCut"/> does not read them.</summary>
    static void TabNamesCut(SharedSettingsMenu menu, string when, List<string> cut)
    {
        var buttons = new List<Component>();
        foreach (var tab in UISettingsFeature.TabsRef(menu).buttons)
            if (tab != null)
                buttons.Add(tab);
        if (InfoCell.BackButton(menu) is { } back)
            buttons.Add(back);
        foreach (var button in buttons)
        {
            var text = button.GetComponentInChildren<TMP_Text>(true);
            text.ForceMeshUpdate();
            float width = ((RectTransform)button.transform).rect.width;
            float drawn = text.GetRenderedValues(true).x;
            int lines = text.textInfo.lineCount;
            if (lines != 1 || text.isTextTruncated || drawn > width)
                cut.Add(
                    F(
                        $"{when}: '{text.text}' drawn {drawn:0} px on {lines} lines in a {width:0} px button"
                    )
                );
        }
    }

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
            )
                continue;
            // Only what its scroll view shows: rows and chips scrolled away are not read.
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
