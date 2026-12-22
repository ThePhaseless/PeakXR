using System;
using System.Collections.Generic;
using Peak.UI.SettingsMenu;
using PeakXR.Core;
using PeakXR.UI.Common;
using PeakXR.UI.Menu;
using PeakXR.VR;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace PeakXR.UI.Settings;

/// <summary>
/// A settings tab laid out as one page across the settings window, for the VR tab and the game's own tabs alike: rows
/// scrolled vertically (thumbstick or laser drag, through a plain <see cref="ScrollRect"/>, with a slim scrollbar when
/// they do not fit). The VR tab adds a column of categories, a row with the open category's pages and the view's one
/// action, and a description strip. The page is scaled so its smallest text meets
/// <see cref="ReadableText.MinDegrees"/> at the window's far corner (<see cref="SettingsPageLayout"/>). Rows are the
/// game's own cells, so a game update restyles them. Anything missing falls back to plain rows. Built once per fill;
/// a refit moves what is there and never spawns a row again.
/// </summary>
internal static class VRTabGrid
{
    /// <summary>The game's dropdown and tab text, the smallest regular text on the page: the strip, the read-only
    /// lines and button captions use at least this, so every page gets the same scale.</summary>
    internal const float SmallTextSize = SettingsPageLayout.Small;

    private const float CategoryTextSize = 28f;

    /// <summary>The most of a row its control gets. A dropdown caption then has 370 units on a game tab at the title,
    /// where it had 368, and 264 beside the category column, enough for the longest catalog choice.</summary>
    private const float GameControlShare = 0.5f;
    private const float VRControlShare = 0.47f;

    /// <summary>An action button's share: its caption cannot wrap or shrink (the text floor), the label beside it
    /// wraps. Half a 502 px column cut "SAVE BUG REPORT" (VR run 7); 0.65 holds about 19 capitals.</summary>
    private const float ActionShare = 0.65f;
    private const float LabelGap = 16f;
    private const float StripMargin = 16f;
    private const float ScrollbarWidth = 12f;
    private const float ScrollbarGap = 4f;

    private static readonly List<RowFit> fits = new();
    private static string lastFallback;
    private static string lastLog;
    private static bool gameTabWarned;

    /// <summary>Label key of the navigation button a gamepad was on when the page went, to give it back.</summary>
    private static string focusKey;

    /// <summary>The last fill of the VR tab used this layout (false: the plain-rows fallback); for the
    /// self-test.</summary>
    public static bool Shown { get; private set; }

    /// <summary>The description strip of the VR tab's page on show: null on a game tab, on the fallback and after
    /// <see cref="Clear"/>. A scene object, so readers test it with <c>!= null</c>.</summary>
    public static TMP_Text Footer { get; private set; }

    /// <summary>Counts the changes that need a new layout of the page on show (<see cref="RefitSoon"/>).</summary>
    internal static int Refits { get; private set; }

    /// <summary>Lays the page on show out again on the next frame with no press held: the menu's size, the text scale
    /// or the language changed.</summary>
    public static void RefitSoon() => Refits++;

    /// <summary>Removes the page of the last fill; every tab switch calls it before filling.</summary>
    public static void Clear(SharedSettingsMenu menu)
    {
        Footer = null;
        // The row the laser was on goes without a pointer-exit event: its hint must not reach the next page's strip.
        if (PreviewStage.Instance != null)
            PreviewStage.Instance.Hint(null);
        focusKey = null;
        var parent = menu != null ? menu.m_settingsContentParent : null;
        if (
            parent == null
            || !parent.TryGetComponent<VRTabLayout>(out var layout)
            || layout.Grid == null
        )
            return;
        if (SettingsNavButtons.GamepadFocus && EventSystem.current != null)
        {
            var focused = EventSystem.current.currentSelectedGameObject;
            if (
                focused != null
                && focused.transform.IsChildOf(layout.Grid.transform)
                && focused.TryGetComponent<Guide.GuideRowHover>(out var hover)
            )
                focusKey = hover.Row.GetDisplayName();
        }
        // When VR stops on a closed menu the game still lists these rows, and its next fill would throw on destroyed
        // ones (SharedSettingsMenu.cs:46-49). During a fill the list holds only the new rows, so nothing goes.
        var page = layout.Grid.transform;
        UISettingsFeature.CellsRef(menu).RemoveAll(c => c != null && c.transform.IsChildOf(page));
        layout.Clear();
    }

    /// <summary>Fills the VR tab as one page; false (nothing spawned) when the window lacks what it needs.</summary>
    public static bool TryShow(SharedSettingsMenu menu)
    {
        if (
            menu.m_settingsContentParent is not RectTransform content
            || menu.m_settingsCellPrefab == null
        )
            return Fallback("no content parent or row prefab");
        var cells = UISettingsFeature.CellsRef(menu);
        int before = cells.Count;
        var layout = LayoutOn(menu, content);
        try
        {
            // The top row first: an action button is a clone of BACK, so BACK must have its final size.
            Measure(menu, content);
            var pageRows = VRTab.ShownRows(out var groups);
            layout.VR = true;
            layout.Title = VRTab.ComfortView ? "comfort first" : VRTab.Nav.Title;
            var page = Page(layout, content);
            Navigation(menu, layout, page, groups);
            layout.Scroll = Scroller(page, out _, out var rows);
            bool first = true;
            foreach (var row in pageRows)
            {
                var cell = ShowSettingsPatch.Spawn(menu, row, ref first);
                if (cell == null)
                    continue;
                cell.transform.SetParent(rows, false);
                layout.Rows.Add(cell);
            }
            layout.Strip = Strip(page, Font(menu));
            // A refill of the same page (Advanced, VR starting) keeps its place; a new page starts at its top
            // (SettingsNav resets the offset). Saved as the rows move, never at clear time: that runs after Nav.Open.
            bool comfort = VRTab.ComfortView;
            rows.anchoredPosition = new Vector2(0f, comfort ? 0f : VRTab.Nav.Scroll);
            Layout(layout);
            if (!comfort)
                layout.Scroll.onValueChanged.AddListener(_ =>
                    VRTab.Nav.Scroll = rows.anchoredPosition.y
                );
        }
        catch (Exception e)
        {
            for (int i = cells.Count - 1; i >= before; i--)
            {
                if (cells[i] != null)
                    Object.Destroy(cells[i].gameObject);
                cells.RemoveAt(i);
            }
            layout.Clear();
            // The plain rows' buttons are clones of BACK: at the top row's height their captions would draw nothing.
            SettingsWindow.Restore(menu);
            return Fallback($"layout failed: {e.GetBaseException().Message}");
        }

        lastFallback = null;
        Shown = true;
        Footer = layout.Strip;
        if (PreviewStage.Instance != null)
            PreviewStage.Instance.FillFooter();
        Refocus(layout);
        return true;
    }

    /// <summary>Lays the rows the game just spawned for one of its own tabs out as a page of the same size. Left as the
    /// game has it when ui.world has not placed the menu in the world.</summary>
    public static void TryShowGameTab(SharedSettingsMenu menu)
    {
        if (
            menu.m_settingsContentParent is not RectTransform content
            || menu.m_settingsCellPrefab == null
            || Tracked(menu) == null
        )
            return;
        // The game's list and its order stay as they are: its fade-in is still walking it (SharedSettingsMenu.cs:71).
        var cells = UISettingsFeature.CellsRef(menu);
        var layout = LayoutOn(menu, content);
        try
        {
            layout.VR = false;
            var selected = UISettingsFeature.TabsRef(menu).selectedButton;
            layout.Title = selected != null ? selected.category.ToString() : "";
            var page = Page(layout, content);
            layout.Scroll = Scroller(page, out _, out var rows);
            foreach (var cell in cells)
            {
                if (cell == null || !cell.gameObject.activeSelf)
                    continue;
                cell.transform.SetParent(rows, false);
                layout.Rows.Add(cell);
                DropdownContrast.Apply(cell);
            }
            // An empty text still counts as drawn content, so a tab with few rows is measured as tall as the others and
            // the menu stands still between tabs.
            layout.Bounds = UIBuild.Child<TextMeshProUGUI>(page, "PeakXR_PageBounds").rectTransform;
            Layout(layout);
        }
        catch (Exception e)
        {
            foreach (var cell in cells)
                if (cell != null)
                    cell.transform.SetParent(content, false);
            layout.Clear();
            if (!gameTabWarned)
                Plugin.Log.LogWarning(
                    $"[ui.settings] game tab left as the game has it: {e.GetBaseException().Message}"
                );
            gameTabWarned = true;
        }
    }

    private static VRTabLayout LayoutOn(SharedSettingsMenu menu, RectTransform content)
    {
        if (!content.TryGetComponent<VRTabLayout>(out var layout))
            layout = content.gameObject.AddComponent<VRTabLayout>();
        layout.Menu = menu;
        layout.RefitPending();
        return layout;
    }

    private static RectTransform Page(VRTabLayout layout, RectTransform content)
    {
        var page = NewRect("PeakXR_SettingsPage", content);
        page.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        layout.Grid = page.gameObject;
        return page;
    }

    private static TMP_FontAsset Font(SharedSettingsMenu menu)
    {
        var label = menu.m_settingsCellPrefab.GetComponent<SettingsUICell>().m_text;
        return label != null ? label.font : null;
    }

    /// <summary>The category column, the open category's pages and the view's one action. Graphics is a category and a
    /// page at once, so it has no page button.</summary>
    private static void Navigation(
        SharedSettingsMenu menu,
        VRTabLayout layout,
        RectTransform page,
        List<VRGroup> groups
    )
    {
        var source = UISettingsFeature
            .TabsRef(menu)
            .GetComponentInChildren<SettingsTABSButton>(true);
        var box = SettingsColors.BoxColor;
        var cream = source.SelectedGraphic.GetComponent<Image>().color;
        var open = VRTab.OpenPage;
        var openCategory = SettingCatalog.CategoryOf(open);
#pragma warning disable CA2000 // the button's click listener holds the row
        foreach (var category in SettingCatalog.Children(SettingCatalog.MainPage))
            if (groups.Exists(g => SettingCatalog.CategoryOf(g.Key) == category.Id))
                layout.Column.Add(
                    SettingsNavButtons.Build(
                        page,
                        source,
                        VRTab.PageRow(category.Id, category.Title),
                        category.Id == openCategory,
                        box,
                        cream,
                        CategoryTextSize
                    )
                );
        foreach (var group in groups)
            if (group.Key != openCategory && SettingCatalog.CategoryOf(group.Key) == openCategory)
                layout.Chips.Add(
                    SettingsNavButtons.Build(
                        page,
                        source,
                        VRTab.PageRow(group.Key, group.Title),
                        group.Key == open,
                        box,
                        SettingsNavButtons.Accent,
                        SmallTextSize
                    )
                );
        if (VRTab.EndRow(groups) is { } end)
            layout.End = SettingsNavButtons.Build(
                page,
                source,
                end,
                VRTab.Nav.AdvancedOpen && !VRTab.ComfortView,
                InfoCell.GoPanel,
                SettingsNavButtons.Accent,
                SmallTextSize
            );
#pragma warning restore CA2000
    }

    /// <summary>Where the page goes: its area in the content parent's space, its scale, whether the top row was taken
    /// over, the extra scale of the rows and the strip (<c>UI.TextScale</c>), and from where it is read.</summary>
    private readonly record struct Frame(
        Rect Area,
        float Scale,
        bool TopRow,
        float TextScale,
        float MetersPerPixel,
        float Far
    );

    /// <summary>Works the page's frame out from where the menu stands and lays the top row out to match. On the
    /// monitor (a forced start that is not rendering, or the VR tab left open after VR) and without ui.world, the
    /// game's own content area at scale 1.</summary>
    private static Frame Measure(SharedSettingsMenu menu, RectTransform content)
    {
        var cfg = World.UIWorldFeature.Settings;
        // On the monitor ui.world's settings may not exist.
        float text = VRSession.Active && cfg != null ? ReadableText.Scale(cfg.TextScale.Value) : 1f;
        var tracked = VRSession.Active && cfg != null ? Tracked(menu) : null;
        if (tracked == null)
            return new Frame(content.rect, 1f, false, text, 0f, 0f);

        var area = content.rect;
        // Without the window's own size, the whole canvas: at worst the text comes out larger than it must be.
        var size = tracked.Size;
        bool top = SettingsWindow.TryAdopt(menu, out var window);
        if (top)
        {
            var at = SettingsWindow.LocalRect(menu.transform, content).position - area.position;
            area = new Rect(window.Window.position - at, window.Window.size);
            size = area.size;
        }
        // Chosen by who places the canvas. The title stage sizes it whole. Any other menu is sized from what it draws,
        // and its live scale is not to be trusted here: opened cold, it is still the page's before this one, which left
        // the text at 1.0 degrees until a tab was clicked (#463). A wall that pulls the menu in keeps the angles.
        float mpp = 0f,
            distance = cfg.MenuDistanceWorld;
        if (tracked.Placement is TitleStage { Active: true })
        {
            mpp = Mathf.Abs(tracked.Rect.lossyScale.x);
            var head = VRRig.Instance != null ? VRRig.Instance.Head : null;
            if (head != null && mpp > 1e-6f)
                distance = Vector3.Distance(
                    head.position,
                    tracked.Rect.TransformPoint(tracked.Rect.rect.center)
                );
        }
        if (mpp < 1e-6f)
            mpp = PanelMath.MenuMetersPerPixel(size.x, size.y, cfg.MenuWidthWorld, distance);
        float far = VRTabColumn.FarDistance(distance, size.x * mpp, size.y * mpp);
        float scale = SettingsPageLayout.PageScale(area.width, mpp, far);
        if (top)
            window.Layout(scale);
        return new Frame(area, scale, top, text, mpp, far);
    }

    /// <summary>The menu's canvas as ui.world placed it in the world; null while it is not there.</summary>
    private static World.TrackedCanvas Tracked(SharedSettingsMenu menu)
    {
        var canvas = menu.GetComponentInParent<Canvas>(true);
        if (canvas == null)
            return null;
        int id = canvas.rootCanvas.GetInstanceID();
        foreach (var t in World.WorldCanvases.Tracked)
            if (t.Id == id && t.Converted)
                return t;
        return null;
    }

    /// <summary>Places everything on the page. Again on every refit: nothing is spawned, and every size starts from the
    /// row prefab, never from the last layout.</summary>
    private static void Layout(VRTabLayout l)
    {
        const float bar = SettingsPageLayout.Bar;
        const float gap = SettingsPageLayout.Gap;
        var content = (RectTransform)l.transform;
        var f = Measure(l.Menu, content);
        float width = f.Area.width / f.Scale,
            height = f.Area.height / f.Scale;
        var page = (RectTransform)l.Grid.transform;
        SetRect(
            page,
            f.Area.xMin - content.rect.xMin,
            f.Area.yMax - content.rect.yMax,
            width,
            height
        );
        page.localScale = new Vector3(f.Scale, f.Scale, f.Scale);

        float top = f.TopRow ? bar + gap : 0f;
        float left = 0f;
        float view = height - top;
        var grown = new Vector3(f.TextScale, f.TextScale, f.TextScale);
        if (l.VR)
        {
            float stripWidth = width / f.TextScale;
            int lines = SettingsPageLayout.StripLines(stripWidth);
            float stripHeight = SettingsPageLayout.StripHeight(lines);
            var strip = l.Strip.rectTransform;
            SetRect(strip, 0f, stripHeight * f.TextScale - height, stripWidth, stripHeight);
            strip.localScale = grown;
            l.Strip.maxVisibleLines = lines;
            // The rule counts the top row; without one its room goes to the rows.
            view = SettingsPageLayout.RowsView(
                height + (f.TopRow ? 0f : bar + gap),
                stripHeight * f.TextScale
            );
            left = PlaceNavigation(l, top, bar + gap + view, width);
            top += bar + gap;
        }

        float rowWidth = (width - left) / f.TextScale;
        float viewHeight = view / f.TextScale;
        float rowsHeight = FitRows(l, rowWidth, viewHeight, out float row);
        bool overflow = rowsHeight > viewHeight + 0.5f;
        if (overflow)
        {
            // Narrower for the scrollbar, so it never covers a dropdown or a slider.
            rowWidth = (width - left - ScrollbarWidth - ScrollbarGap) / f.TextScale;
            rowsHeight = FitRows(l, rowWidth, viewHeight, out row);
        }
        var rows = l.Scroll.content;
        SetRect(l.Scroll.viewport, left, -top, rowWidth, viewHeight);
        l.Scroll.viewport.localScale = grown;
        rows.sizeDelta = new Vector2(0f, rowsHeight);
        rows.anchoredPosition = new Vector2(
            0f,
            VRTabColumn.ClampScroll(rows.anchoredPosition.y, rowsHeight, viewHeight)
        );
        if (overflow && l.Scroll.verticalScrollbar == null)
            AddScrollbar(page, l.Scroll);
        if (l.Scroll.verticalScrollbar != null)
        {
            var track = l.Scroll.verticalScrollbar;
            track.gameObject.SetActive(overflow);
            SetRect(
                (RectTransform)track.transform,
                width - ScrollbarWidth,
                -top,
                ScrollbarWidth,
                view
            );
        }
        if (l.Bounds != null)
            SetRect(l.Bounds, 0f, -top, width, view);
        // The page is newer than the last mark on a menu a wall holds: unmarked it stays behind that wall.
        World.WorldCanvases.MarkOnTop(content);

        float degrees = ReadableText.Degrees(SmallTextSize * f.Scale * f.MetersPerPixel, f.Far);
        var log =
            $"[ui.settings] {(l.VR ? "VR tab" : "game tab")}: '{l.Title}', {l.Rows.Count} rows, "
            + $"{viewHeight / row:0.0} on show, {rowWidth:0} px wide at x{f.Scale:0.00}"
            + (
                f.MetersPerPixel <= 0f ? ""
                : degrees >= ReadableText.MinDegrees - 0.01f
                    ? $", smallest text {degrees:0.00} deg at the far corner"
                : $", smallest text only {degrees:0.00} deg at the far corner: the page width is at its limit"
            );
        if (log != lastLog)
            Plugin.Log.LogInfo(log);
        lastLog = log;
    }

    /// <summary>Lays the open page out again in place; a failure leaves it as it is.</summary>
    internal static void Refit(VRTabLayout l)
    {
        try
        {
            Layout(l);
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning(
                $"[ui.settings] settings page not laid out again: {e.GetBaseException().Message}"
            );
        }
    }

    /// <summary>The column from <paramref name="top"/> down over <paramref name="height"/>, the page buttons beside its
    /// top and the action at the right end; returns where the rows start.</summary>
    private static float PlaceNavigation(VRTabLayout l, float top, float height, float width)
    {
        const float bar = SettingsPageLayout.Bar;
        const float gap = SettingsPageLayout.Gap;
        float column = 0f;
        foreach (var b in l.Column)
            column = Mathf.Max(column, CaptionWidth(b));
        column += 20f;
        int n = Mathf.Max(l.Column.Count, 1);
        float each = (height - gap * (n - 1)) / n;
        for (int i = 0; i < l.Column.Count; i++)
            SetRect(
                (RectTransform)l.Column[i].transform,
                0f,
                -top - i * (each + gap),
                column,
                each
            );

        float left = column + gap;
        float texts = l.End != null ? CaptionWidth(l.End) : 0f;
        foreach (var b in l.Chips)
            texts += CaptionWidth(b);
        float padding = SettingsPageLayout.ChipPadding(
            texts,
            l.Chips.Count + (l.End != null ? 1 : 0),
            width - left
        );
        float x = left;
        foreach (var b in l.Chips)
        {
            float w = CaptionWidth(b) + 2f * padding;
            SetRect((RectTransform)b.transform, x, -top, w, bar);
            x += w + gap;
        }
        if (l.End != null)
        {
            float w = CaptionWidth(l.End) + 2f * padding;
            SetRect((RectTransform)l.End.transform, width - w, -top, w, bar);
        }
        return left;
    }

    private static float CaptionWidth(Button b)
    {
        var text = b.GetComponentInChildren<TMP_Text>(true);
        return text.GetPreferredValues(text.text).x;
    }

    /// <summary>One row while the page is laid out: its control's and label's widths and the room its "main menu only"
    /// note takes under them.</summary>
    private readonly record struct RowFit(
        SettingsUICell Cell,
        InfoCell Info,
        float Control,
        float Room,
        float Note
    );

    /// <summary>
    /// Sizes and stacks the rows for a view <paramref name="view"/> high; returns their height together and, in
    /// <paramref name="row"/>, one plain row's. Every label gets one size, the largest at which all of them fit on one
    /// line, or the smallest one on two lines when they do not. The text is measured, not computed: Cyrillic, Chinese,
    /// Japanese and Korean use taller fallback fonts, and TextMeshPro draws nothing at all when a first line misses its
    /// box.
    /// </summary>
    private static float FitRows(VRTabLayout l, float width, float view, out float row)
    {
        var prefab = l.Menu.m_settingsCellPrefab.GetComponent<SettingsUICell>();
        var margin = prefab.m_text.margin;
        float labelHeight = prefab.m_text.rectTransform.sizeDelta.y;
        var control0 = (RectTransform)prefab.m_settingsContentParent;

        fits.Clear();
        float ratio = float.PositiveInfinity,
            widest = 0f,
            widestRoom = 0f,
            tallest = 0f,
            notes = 0f;
        foreach (var cell in l.Rows)
        {
            var info = cell.GetComponentInChildren<InfoCell>(true);
            float control = Narrow(cell, info, control0.sizeDelta.x, width, l.VR);
            float room = width - control - LabelGap - margin.x - margin.z;
            var text = cell.m_text;
            // GetPreferredValues adds the margins to its answer.
            text.margin = Vector4.zero;
            if (info == null || !info.IsHeader)
            {
                text.enableAutoSizing = false;
                text.fontSize = SettingsPageLayout.LabelMax;
                text.textWrappingMode = TextWrappingModes.NoWrap;
                var size = text.GetPreferredValues(text.text);
                tallest = Mathf.Max(tallest, size.y);
                // Rows differ: an action button takes more of its row than a dropdown.
                float r = (room - 0.5f) / Mathf.Max(size.x, 1f);
                if (r < ratio)
                    (ratio, widest, widestRoom) = (r, size.x, room);
            }
            float note = MainMenuNote(cell, room);
            notes += note;
            fits.Add(new RowFit(cell, info, control, room, note));
        }

        bool oneLine = ratio * SettingsPageLayout.LabelMax >= SettingsPageLayout.Small;
        float minRow = SettingsPageLayout.RowMin;
        if (!oneLine)
            foreach (var fit in fits)
                if (fit.Info == null || !fit.Info.IsHeader)
                    minRow = Mathf.Max(
                        minRow,
                        LabelHeight(fit, SettingsPageLayout.Small, TextWrappingModes.Normal) + 1f
                    );
        // The VR tab's rows keep one height, so nothing jumps between its pages.
        row = l.VR
            ? SettingsPageLayout.RowHeight(view, SettingsPageLayout.PageRows, minRow)
            : SettingsPageLayout.RowHeight(view - notes, fits.Count, minRow);
        float labelSize = oneLine
            ? SettingsPageLayout.LabelSize(widest, tallest, widestRoom, row)
            : SettingsPageLayout.Small;

        float y = 0f;
        foreach (var fit in fits)
        {
            var cell = fit.Cell;
            bool header = fit.Info != null && fit.Info.IsHeader;
            float height = LabelHeight(
                fit,
                header ? cell.m_text.fontSize : labelSize,
                oneLine || header ? TextWrappingModes.NoWrap : TextWrappingModes.Normal
            );
            float share = SettingsPageLayout.MarginShare(row, height, margin.y + margin.w);
            cell.m_text.margin = new Vector4(
                margin.x,
                margin.y * share,
                margin.z,
                margin.w * share
            );
            // Never shrinks: the page's scale holds the text at the size floor; a label too long ends in an ellipsis.
            cell.m_text.overflowMode = TextOverflowModes.Ellipsis;

            float whole = row + fit.Note;
            if (fit.Info != null)
                whole = Mathf.Max(whole, fit.Info.ValueHeight(fit.Control) + 4f);
            SetRect((RectTransform)cell.transform, 0f, -y, width, whole);
            y += whole;
            Raise(cell.m_text.rectTransform, labelHeight, fit.Note);
            Raise((RectTransform)cell.m_settingsContentParent, control0.sizeDelta.y, fit.Note);
            if (fit.Note > 0f)
                SetRect(
                    (RectTransform)cell.onlyOnMainMenu.transform,
                    margin.x,
                    -row,
                    fit.Room,
                    fit.Note
                );
            FitControl(cell, fit.Info, row);
        }
        fits.Clear();
        return y;
    }

    private static float LabelHeight(in RowFit fit, float size, TextWrappingModes wrapping)
    {
        var text = fit.Cell.m_text;
        text.margin = Vector4.zero;
        text.fontSize = size;
        text.textWrappingMode = wrapping;
        return text.GetPreferredValues(text.text, fit.Room, float.PositiveInfinity).y;
    }

    /// <summary>Height of the game's "main menu only" note on a row it locked, wrapped in <paramref name="room"/>; 0
    /// when the row is not locked.</summary>
    private static float MainMenuNote(SettingsUICell cell, float room)
    {
        var note =
            cell.onlyOnMainMenu != null && cell.onlyOnMainMenu.activeSelf
                ? cell.onlyOnMainMenu.GetComponent<TMP_Text>()
                : null;
        if (note == null)
            return 0f;
        note.enableAutoSizing = false;
        note.fontSize = SmallTextSize;
        note.textWrappingMode = TextWrappingModes.Normal;
        note.margin = Vector4.zero;
        return note.GetPreferredValues(note.text, room, float.PositiveInfinity).y + 1f;
    }

    /// <summary>Keeps a part that stretches over the row's height above the <paramref name="note"/> under it.</summary>
    private static void Raise(RectTransform rt, float height, float note)
    {
        rt.sizeDelta = new Vector2(rt.sizeDelta.x, height - note);
        rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, 0.5f * note);
    }

    /// <summary>The control as tall as the row allows: a caption's box is then the whole button, which holds one line of
    /// every font the game uses.</summary>
    private static void FitControl(SettingsUICell cell, InfoCell info, float row)
    {
        if (info != null)
            info.FitButton(row - 4f);
        var choice = cell.GetComponentInChildren<Zorro.Settings.UI.EnumSettingUI>(true);
        if (choice != null && choice.dropdown != null)
        {
            ((RectTransform)choice.dropdown.transform).sizeDelta = new Vector2(-16f, -8f);
            if (choice.dropdown.captionText != null)
            {
                var caption = choice.dropdown.captionText.rectTransform;
                caption.sizeDelta = new Vector2(caption.sizeDelta.x, 0f);
            }
        }
        var number = cell.GetComponentInChildren<Zorro.Settings.UI.FloatSettingUI>(true);
        if (number != null && number.inputField != null)
        {
            var box = (RectTransform)number.inputField.transform;
            box.sizeDelta = new Vector2(box.sizeDelta.x, Mathf.Min(50f, row - 8f));
            number.inputField.textComponent.fontSizeMin = SmallTextSize;
        }
        SettingsNavButtons.TintRow(cell);
    }

    /// <summary>A top-left anchored rect, <paramref name="y"/> up from its parent's top edge.</summary>
    internal static void SetRect(RectTransform rt, float x, float y, float width, float height)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.sizeDelta = new Vector2(width, height);
        rt.anchoredPosition = new Vector2(x, y);
    }

    /// <summary>A masked viewport on <paramref name="page"/> that scrolls vertically (stick or laser drag), and the
    /// rows' parent, anchored to its top; the caller sizes both.</summary>
    private static ScrollRect Scroller(
        RectTransform page,
        out RectTransform viewport,
        out RectTransform content
    )
    {
        viewport = NewRect("PeakXR_VRRowsView", page);
        // Invisible, but it takes the laser between items, so a drag or the stick scrolls there too.
        var hit = viewport.gameObject.AddComponent<Image>();
        hit.color = new Color(0f, 0f, 0f, 0f);
        // A page-sized quad drawn at alpha 0 would cost fill in both eyes: hit-tested by rect, drawn as nothing.
        World.HiddenMesh.Add(hit);
        viewport.gameObject.AddComponent<World.PanelPart>();
        viewport.gameObject.AddComponent<RectMask2D>();
        content = NewRect("PeakXR_VRRows", viewport);
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = Vector2.one;
        content.pivot = new Vector2(0.5f, 1f);
        content.anchoredPosition = Vector2.zero;
        var scroll = viewport.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        return scroll;
    }

    /// <summary>A slim scrollbar beside the viewport, in the game's row box colour with the menu's accent handle;
    /// built when the rows are first taller than the view.</summary>
    private static void AddScrollbar(RectTransform page, ScrollRect scroll)
    {
        var track = NewRect("PeakXR_VRScrollbar", page);
        var trackImage = track.gameObject.AddComponent<Image>();
        trackImage.color = SettingsColors.BoxColor;
        // Ours: the backdrop rules must not hide it as a panel.
        track.gameObject.AddComponent<World.PanelPart>();
        var area = NewRect("Sliding Area", track);
        UIBuild.Stretch(area);
        var handle = NewRect("Handle", area);
        UIBuild.Stretch(handle);
        var handleImage = handle.gameObject.AddComponent<Image>();
        handle.gameObject.AddComponent<World.PanelPart>();
        var bar = track.gameObject.AddComponent<UnityEngine.UI.Scrollbar>();
        bar.handleRect = handle;
        SettingsNavButtons.Tint(bar, handleImage, SettingsNavButtons.Accent);
        bar.direction = UnityEngine.UI.Scrollbar.Direction.BottomToTop;
        scroll.verticalScrollbar = bar;
        scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
    }

    /// <summary>The description strip: one text in the row label's font. Its rect spans the whole strip (the side space
    /// is the text's margin), so the canvas plate covers the strip also while it is empty.</summary>
    private static TextMeshProUGUI Strip(RectTransform page, TMP_FontAsset font)
    {
        var text = UIBuild.Child<TextMeshProUGUI>(page, "PeakXR_VRStrip");
        if (font != null)
            text.font = font;
        text.enableAutoSizing = false;
        text.fontSize = SmallTextSize;
        text.color = Color.white;
        text.alignment = TextAlignmentOptions.TopLeft;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.margin = new Vector4(StripMargin, 0f, StripMargin, 0f);
        text.text = "";
        return text;
    }

    /// <summary>Gives a gamepad's focus back to the navigation button it was on before the page was filled again. The
    /// laser gets nothing selected, so no highlight sticks.</summary>
    private static void Refocus(VRTabLayout l)
    {
        if (focusKey == null || EventSystem.current == null)
            return;
        foreach (var hover in l.Grid.GetComponentsInChildren<Guide.GuideRowHover>())
            if (hover.Row.Cell == null && hover.Row.GetDisplayName() == focusKey)
            {
                EventSystem.current.SetSelectedGameObject(hover.gameObject);
                break;
            }
        focusKey = null;
    }

    private static bool Fallback(string reason)
    {
        Shown = false;
        if (!string.Equals(reason, lastFallback, StringComparison.Ordinal))
            Plugin.Log.LogWarning(
                $"[ui.settings] VR tab as plain rows, without its other pages (the config file has every setting): {reason}"
            );
        lastFallback = reason;
        return false;
    }

    private static RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        return rt;
    }

    /// <summary>
    /// Splits a row <paramref name="width"/> wide between its label and its control, and returns the control's width: the
    /// game's own <paramref name="control"/> up to a share of the row (an action button, as wide as its caption,
    /// <see cref="ActionShare"/>). Only rects anchored to one edge are touched.
    /// </summary>
    private static float Narrow(
        SettingsUICell cell,
        InfoCell info,
        float control,
        float width,
        bool vr
    )
    {
        var input = (RectTransform)cell.m_settingsContentParent;
        var label = cell.m_text.rectTransform;
        float wanted = info != null ? info.ButtonWidth : 0f;
        // A button's control is as wide as the button, so the label keeps the rest of the row.
        control = SettingsRows.ControlWidth(
            wanted > 0f ? wanted : control,
            wanted,
            width,
            wanted > 0f ? ActionShare
                : vr ? VRControlShare
                : GameControlShare
        );
        if (OneEdge(input) && OneEdge(label))
        {
            SetWidth(input, control, keepLeft: false);
            SetWidth(label, width - control - LabelGap, keepLeft: true);
        }
        return control;
    }

    private static bool OneEdge(RectTransform rt) =>
        Mathf.Approximately(rt.anchorMin.x, rt.anchorMax.x);

    private static void SetWidth(RectTransform rt, float width, bool keepLeft)
    {
        float old = rt.sizeDelta.x;
        var pos = rt.anchoredPosition;
        // The kept edge stays put whatever the pivot.
        pos.x += keepLeft ? rt.pivot.x * (width - old) : -(1f - rt.pivot.x) * (width - old);
        rt.sizeDelta = new Vector2(width, rt.sizeDelta.y);
        rt.anchoredPosition = pos;
    }

    /// <summary>Shows the page <paramref name="key"/> (a catalog page id) and fills the tab again (the self-test).</summary>
    internal static void Select(SharedSettingsMenu menu, string key)
    {
        VRTab.Nav.Open(key);
        if (menu != null && menu.isActiveAndEnabled)
            menu.ShowSettings(VRTab.Category);
    }

    /// <summary>Middle of the row's right edge and the direction away from the page there: guide demos stand beside
    /// the row they belong to.</summary>
    internal static void RowOuterEdge(
        RectTransform row,
        Vector3[] scratch,
        out Vector3 edge,
        out Vector3 outward
    )
    {
        row.GetWorldCorners(scratch);
        outward = (scratch[3] - scratch[0]).normalized;
        edge = (scratch[2] + scratch[3]) * 0.5f;
    }
}

/// <summary>The settings page on a settings window: its parts, so a refit can place them again and the next fill can
/// remove them.</summary>
internal sealed class VRTabLayout : MonoBehaviour
{
    /// <summary>The page root (navigation, scrolled viewport and rows, scrollbar, strip).</summary>
    public GameObject Grid;

    /// <summary>The page's scroll view; its offset listener goes with the page.</summary>
    public ScrollRect Scroll;

    public SharedSettingsMenu Menu;

    /// <summary>The VR tab's page, not one of the game's tabs.</summary>
    public bool VR;
    public string Title;
    public readonly List<SettingsUICell> Rows = new();
    public readonly List<Button> Column = new();
    public readonly List<Button> Chips = new();

    /// <summary>The view's one action at the right end of the page buttons; null for none.</summary>
    public Button End;
    public TMP_Text Strip;

    /// <summary>A game tab's empty text over the whole rows view.</summary>
    public RectTransform Bounds;

    private int refits;
    private int filledFrame;
    private GameObject focused;

    /// <summary>One refit the frame after a fill: a menu opened cold is filled before its parts have woken, and a tab
    /// writes its box colour when it does.</summary>
    public void RefitPending()
    {
        refits = VRTabGrid.Refits - 1;
        filledFrame = Time.frameCount;
    }

    private void LateUpdate()
    {
        if (Grid == null || Scroll == null)
            return;
        // Never under a press: the row the laser drags would move away from it.
        if (
            refits != VRTabGrid.Refits
            && Time.frameCount > filledFrame
            && !World.LaserPointer.HoldsPanels
        )
        {
            refits = VRTabGrid.Refits;
            VRTabGrid.Refit(this);
        }
        FollowFocus();
    }

    /// <summary>Scrolls the row a gamepad moved to into view; once per move, so the stick can still scroll away.</summary>
    private void FollowFocus()
    {
        var now =
            EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        if (now == focused)
            return;
        focused = now;
        if (now == null || !SettingsNavButtons.GamepadFocus)
            return;
        var rows = Scroll.content;
        var row = now.transform;
        while (row != null && row.parent != rows)
            row = row.parent;
        if (row is not RectTransform rect)
            return;
        float top = -rect.anchoredPosition.y,
            bottom = top + rect.rect.height,
            offset = rows.anchoredPosition.y,
            view = Scroll.viewport.rect.height;
        if (!VRTabColumn.Shows(top, bottom, offset, view))
            rows.anchoredPosition = new Vector2(0f, top < offset ? top : bottom - view);
    }

    public void Clear()
    {
        // Destroy waits for the frame's end: a flick still moving the old rows must not write over the new page's offset.
        if (Scroll != null)
            Scroll.onValueChanged.RemoveAllListeners();
        if (Grid != null)
            Destroy(Grid);
        Grid = null;
        Scroll = null;
        End = null;
        Strip = null;
        Bounds = null;
        Rows.Clear();
        Column.Clear();
        Chips.Clear();
    }
}
