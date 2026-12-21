using System;
using System.Collections.Generic;
using Peak.UI.SettingsMenu;
using PeakXR.Core;
using PeakXR.UI.Common;
using PeakXR.VR;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace PeakXR.UI.Settings;

/// <summary>
/// The VR tab laid out as one page across the settings window: a fixed first row (the page's title and BACK, or the
/// comfort-first view's START), the page's rows scrolled vertically under it (thumbstick or laser drag, through a plain
/// <see cref="ScrollRect"/>, with a slim scrollbar when they do not fit), and a description strip under them. The page is
/// scaled so its smallest text meets <see cref="ReadableText.MinDegrees"/> at its far corner, and sits on the menu's own
/// canvas plate as the game's tabs do. Rows are the game's own cells, so a game update restyles them. Anything missing
/// falls back to plain rows. Built once per fill; nothing here runs per frame.
/// </summary>
internal static class VRTabGrid
{
    /// <summary>The game's dropdown and tab text, the smallest regular text on the page: the strip, the read-only
    /// lines and button captions use at least this, so every page gets the same scale.</summary>
    internal const float SmallTextSize = 24f;

    /// <summary>A narrowed row gives its control at most this share of the row.</summary>
    private const float ControlShare = 0.5f;

    /// <summary>An action button's share: its caption cannot wrap or shrink (the text floor), the label beside it
    /// wraps. Half a 502 px column cut "SAVE BUG REPORT" (VR run 7); 0.65 holds about 19 capitals.</summary>
    private const float ActionShare = 0.65f;
    private const float LabelGap = 16f;

    /// <summary>The description strip's height in row heights: three lines of <see cref="SmallTextSize"/>.</summary>
    private const float StripRows = 1.2f;
    private const float StripMargin = 16f;
    private const float ScrollbarWidth = 12f;
    private const float ScrollbarGap = 4f;

    // The settings menu's own accent (#EFBB39: a selected dropdown, the slider handle).
    private static readonly Color Accent = new(0.937f, 0.733f, 0.224f, 1f);

    private static readonly List<TMP_Text> texts = new();
    private static readonly List<RectTransform> spawned = new();
    private static string lastFallback;

    /// <summary>The last fill used this layout (false: the plain-rows fallback); for the self-test.</summary>
    public static bool Shown { get; private set; }

    /// <summary>The description strip of the page on show: null on the main page, on the fallback and after
    /// <see cref="Clear"/>. A scene object, so readers test it with <c>!= null</c>.</summary>
    public static TMP_Text Footer { get; private set; }

    /// <summary>Removes the page of the last fill; every tab switch calls it before filling.</summary>
    public static void Clear(SharedSettingsMenu menu)
    {
        Footer = null;
        // The row the laser was on goes without a pointer-exit event: its hint must not reach the next page's strip.
        if (PreviewStage.Instance != null)
            PreviewStage.Instance.Hint(null);
        var parent = menu != null ? menu.m_settingsContentParent : null;
        if (parent != null && parent.TryGetComponent<VRTabLayout>(out var layout))
            layout.Clear();
    }

    /// <summary>Fills the VR tab as one page; false (nothing spawned) when the window lacks what it needs.</summary>
    public static bool TryShow(SharedSettingsMenu menu)
    {
        var content = menu.m_settingsContentParent as RectTransform;
        if (!Measure(menu, content, out float cellHeight, out float spacing))
            return Fallback("no content parent or row prefab");
        var area = content.rect;
        float mpu = Mathf.Abs(content.lossyScale.x);
        if (area.height < 2f * cellHeight || mpu < 1e-6f)
            return Fallback($"window {area.width:0}x{area.height:0} for {cellHeight:0} px rows");
        // A forced start that is not rendering shows the page at scale 1 on the monitor: no head, and ui.world's
        // settings may not exist.
        bool vr = VRSession.Active;
        float distance = 0f;
        if (vr)
        {
            // Angles are judged where the menu stands now; a wall that pulls it closer shrinks it to the same angles.
            var head = VR.VRRig.Instance != null ? VR.VRRig.Instance.Head : null;
            distance =
                head != null
                    ? Vector3.Distance(head.position, content.TransformPoint(area.center))
                    : World.UIWorldFeature.Settings?.MenuDistanceWorld ?? 1.6f;
        }

        var pageRows = VRTab.ShownRows();
        // After ShownRows: it may have moved the page on show to the main page.
#pragma warning disable CA2000 // the spawned cell holds the row, as it holds every other generated row
        var navRow = VRTab.NavRow();
#pragma warning restore CA2000
        bool comfort = Guide.GuideRows.ComfortFirst && Guide.GuideRows.Shown;
        string title = comfort ? "comfort first" : VRTab.Nav.Title;

        var layout = content.GetComponent<VRTabLayout>();
        if (layout == null)
            layout = content.gameObject.AddComponent<VRTabLayout>();
        var cells = UISettingsFeature.CellsRef(menu);
        int before = cells.Count;
        float scale = 1f,
            rowWidth,
            viewHeight,
            rowsHeight;
        try
        {
            var page = NewRect("PeakXR_VRPage", content);
            page.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            layout.Grid = page.gameObject;

            bool first = true;
            float minFont = float.MaxValue;
            TMP_Text labelFont = null;
            RectTransform nav = null;
            if (navRow != null)
            {
                var cell = ShowSettingsPatch.Spawn(menu, navRow, ref first);
                if (cell != null)
                {
                    nav = (RectTransform)cell.transform;
                    nav.SetParent(page, false);
                    MinFont(cell, ref minFont);
                    labelFont = cell.m_text;
                }
            }
            var scroll = Scroller(page, out var viewport, out var rows);
            layout.Scroll = scroll;
            spawned.Clear();
            foreach (var row in pageRows)
            {
                var cell = ShowSettingsPatch.Spawn(menu, row, ref first);
                if (cell == null)
                    continue;
                var rt = (RectTransform)cell.transform;
                rt.SetParent(rows, false);
                spawned.Add(rt);
                MinFont(cell, ref minFont);
                if (labelFont == null)
                    labelFont = cell.m_text;
            }
            // Never measured above the smallest regular text, so a page of headers and buttons (the main page) gets
            // the same scale as a page of dropdowns.
            minFont = Mathf.Min(minFont, SmallTextSize);

            if (vr)
            {
                // UI.TextScale on top of the floor: the page keeps the window's width, so its rows narrow and wrap.
                float userScale = ReadableText.Scale(
                    World.UIWorldFeature.Settings?.TextScale.Value ?? 1f
                );
                float far = VRTabColumn.FarDistance(distance, area.width * mpu, area.height * mpu);
                scale = VRTabColumn.TextScale(minFont, far, mpu) * userScale;
            }
            float width = area.width / scale;
            float height = area.height / scale;
            Place(page, area, area.xMin, area.yMax, width, height);
            page.localScale = new Vector3(scale, scale, scale);

            float pitch = cellHeight + spacing;
            float top = 0f;
            if (nav != null)
            {
                SetRow(nav, width, cellHeight, 0f);
                Narrow(nav.GetComponent<SettingsUICell>(), width);
                top = pitch;
            }
            bool strip = navRow != null;
            float stripHeight = StripRows * cellHeight;
            float available = height - top - (strip ? stripHeight + spacing : 0f);
            rowsHeight = Mathf.Max(0f, spawned.Count * pitch - spacing);
            bool overflow = rowsHeight > available + 0.5f;
            // Sized after the rows' height is known, so the scrollbar never covers a dropdown or a slider.
            rowWidth = overflow ? width - ScrollbarWidth - ScrollbarGap : width;
            for (int i = 0; i < spawned.Count; i++)
            {
                SetRow(spawned[i], rowWidth, cellHeight, -i * pitch);
                Narrow(spawned[i].GetComponent<SettingsUICell>(), rowWidth);
            }
            spawned.Clear();
            viewHeight = Mathf.Max(0f, Mathf.Min(available, rowsHeight));
            SetRect(viewport, 0f, -top, rowWidth, viewHeight);
            rows.sizeDelta = new Vector2(0f, rowsHeight);
            if (overflow)
                AddScrollbar(page, scroll, width - ScrollbarWidth, -top, viewHeight);

            if (strip)
                Footer = Strip(page, labelFont, -(top + viewHeight + spacing), width, stripHeight);

            // A refill of the same page (the expander, VR starting) keeps its place; a new page starts at its top
            // (SettingsNav resets the offset). Saved as the rows move, never at clear time: that runs after Nav.Open.
            rows.anchoredPosition = new Vector2(
                0f,
                comfort ? 0f : VRTabColumn.ClampScroll(VRTab.Nav.Scroll, rowsHeight, viewHeight)
            );
            if (!comfort)
                scroll.onValueChanged.AddListener(_ => VRTab.Nav.Scroll = rows.anchoredPosition.y);
        }
        catch (Exception e)
        {
            spawned.Clear();
            for (int i = cells.Count - 1; i >= before; i--)
            {
                if (cells[i] != null)
                    Object.Destroy(cells[i].gameObject);
                cells.RemoveAt(i);
            }
            layout.Clear();
            Footer = null;
            return Fallback($"layout failed: {e.GetBaseException().Message}");
        }

        lastFallback = null;
        Shown = true;
        if (PreviewStage.Instance != null)
            PreviewStage.Instance.FillFooter();
        World.WorldCanvases.MarkOnTop(content);
        Plugin.Log.LogInfo(
            $"[ui.settings] VR tab: '{title}', {pageRows.Count} rows, {viewHeight / (cellHeight + spacing):0.0} "
                + $"on show, {rowWidth:0} px wide at x{scale:0.00}, {distance:0.00} m away"
        );
        return true;
    }

    private static void MinFont(SettingsUICell cell, ref float minFont)
    {
        cell.GetComponentsInChildren(false, texts);
        foreach (var t in texts)
            if (t.fontSize > 1f)
                minFont = Mathf.Min(minFont, t.fontSize);
        texts.Clear();
    }

    /// <summary>A row anchored to its parent's top-left, <paramref name="y"/> down from it.</summary>
    private static void SetRow(RectTransform rt, float width, float height, float y) =>
        SetRect(rt, 0f, y, width, height);

    private static void SetRect(RectTransform rt, float x, float y, float width, float height)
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
    /// built only when the rows are taller than the view.</summary>
    private static void AddScrollbar(
        RectTransform page,
        ScrollRect scroll,
        float x,
        float y,
        float height
    )
    {
        var track = NewRect("PeakXR_VRScrollbar", page);
        SetRect(track, x, y, ScrollbarWidth, height);
        var trackImage = track.gameObject.AddComponent<Image>();
        trackImage.color = SettingsColors.BoxColor;
        // Ours: the backdrop rules must not hide it as a panel.
        track.gameObject.AddComponent<World.PanelPart>();
        var area = NewRect("Sliding Area", track);
        UIBuild.Stretch(area);
        var handle = NewRect("Handle", area);
        UIBuild.Stretch(handle);
        var handleImage = handle.gameObject.AddComponent<Image>();
        handleImage.color = Accent;
        handle.gameObject.AddComponent<World.PanelPart>();
        var bar = track.gameObject.AddComponent<UnityEngine.UI.Scrollbar>();
        bar.handleRect = handle;
        bar.targetGraphic = handleImage;
        bar.direction = UnityEngine.UI.Scrollbar.Direction.BottomToTop;
        scroll.verticalScrollbar = bar;
        scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
    }

    /// <summary>The description strip: one text in the row label's font, three lines at most. Its rect spans the whole
    /// strip (the side space is the text's margin), so the canvas plate covers the strip also while it is empty.</summary>
    private static TMP_Text Strip(
        RectTransform page,
        TMP_Text font,
        float y,
        float width,
        float height
    )
    {
        var rt = NewRect("PeakXR_VRStrip", page);
        SetRect(rt, 0f, y, width, height);
        var text = rt.gameObject.AddComponent<TextMeshProUGUI>();
        if (font != null)
            text.font = font.font;
        text.enableAutoSizing = false;
        text.fontSize = SmallTextSize;
        text.color = Color.white;
        text.alignment = TextAlignmentOptions.TopLeft;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.maxVisibleLines = 3;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.margin = new Vector4(StripMargin, 0f, StripMargin, 0f);
        text.raycastTarget = false;
        text.text = "";
        return text;
    }

    /// <summary>Row height from the game's row prefab, and the gap its list leaves between rows.</summary>
    private static bool Measure(
        SharedSettingsMenu menu,
        RectTransform content,
        out float cellHeight,
        out float spacing
    )
    {
        cellHeight = spacing = 0f;
        var prefab =
            menu.m_settingsCellPrefab != null
                ? menu.m_settingsCellPrefab.transform as RectTransform
                : null;
        if (content == null || prefab == null)
            return false;
        cellHeight = prefab.rect.height > 1f ? prefab.rect.height : prefab.sizeDelta.y;
        var list = content.GetComponent<HorizontalOrVerticalLayoutGroup>();
        spacing = list != null ? Mathf.Max(0f, list.spacing) : 0f;
        return cellHeight >= 1f;
    }

    private static bool Fallback(string reason)
    {
        Shown = false;
        if (!string.Equals(reason, lastFallback, StringComparison.Ordinal))
            Plugin.Log.LogWarning(
                $"[ui.settings] VR tab as plain rows, rows past the window cannot be reached: {reason}"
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

    /// <summary>Puts <paramref name="rt"/> at a top-left corner given in the content's space.</summary>
    private static void Place(
        RectTransform rt,
        Rect area,
        float left,
        float top,
        float width,
        float height
    )
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.sizeDelta = new Vector2(width, height);
        rt.anchoredPosition = new Vector2(left - area.xMin, top - area.yMax);
    }

    /// <summary>
    /// A row narrower than the game drew it for: the control keeps at most half the row (an action button, as wide as
    /// its caption, <see cref="ActionShare"/>), the label takes the rest and wraps. Only rects anchored to one edge are touched.
    /// </summary>
    private static void Narrow(SettingsUICell cell, float width)
    {
        var input = cell.m_settingsContentParent as RectTransform;
        var text = cell.m_text;
        var label = text != null ? text.rectTransform : null;
        if (input == null || label == null || !OneEdge(input) || !OneEdge(label))
            return;
        var info = input.GetComponentInChildren<InfoCell>(true);
        float wanted = info != null ? info.ButtonWidth : 0f;
        // A button's control is as wide as the button, so the label (a page title) keeps the rest of the row.
        float control = SettingsRows.ControlWidth(
            wanted > 0f ? wanted : input.sizeDelta.x,
            wanted,
            width,
            wanted > 0f ? ActionShare : ControlShare
        );
        float room = width - control - LabelGap;
        if (Mathf.Approximately(control, input.sizeDelta.x) && label.sizeDelta.x <= room)
            return;
        SetWidth(input, control, keepLeft: false);
        SetWidth(label, room, keepLeft: true);
        text.textWrappingMode = TextWrappingModes.Normal;
        // Never shrinks: the page's scale holds the text at the size floor; a label too long ends in an ellipsis.
        text.overflowMode = TextOverflowModes.Ellipsis;
        if (info != null)
            info.FitButton();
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

/// <summary>The VR layout's objects on a settings window, so the next fill removes them.</summary>
internal sealed class VRTabLayout : MonoBehaviour
{
    /// <summary>The page root (fixed row, scrolled viewport and rows, scrollbar, strip).</summary>
    public GameObject Grid;

    /// <summary>The page's scroll view; its offset listener goes with the page.</summary>
    public ScrollRect Scroll;

    public void Clear()
    {
        // Destroy waits for the frame's end: a flick still moving the old rows must not write over the new page's offset.
        if (Scroll != null)
            Scroll.onValueChanged.RemoveAllListeners();
        if (Grid != null)
            Destroy(Grid);
        Grid = null;
        Scroll = null;
    }
}
