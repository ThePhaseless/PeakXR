using System.Collections.Generic;
using Peak.UI.SettingsMenu;
using PeakXR.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PeakXR.UI.Settings;

/// <summary>
/// The settings window while VR shows it: the SETTINGS title, the game's tab strip and BACK moved into one row across
/// the window's top, scaled so their text can be read in a headset. A scaled holder around the three, because BACK's
/// Animator writes the button's own scale. Everything it moves or resizes is noted first and put back by
/// <see cref="Restore"/> when VR stops, so a flat menu is the game's own again.
/// </summary>
internal sealed class SettingsWindow : MonoBehaviour
{
    /// <summary>The window's top edge under the menu's: where the game's tab strip starts.</summary>
    private const float TopInset = 40f;

    /// <summary>The title grows up to this where the tabs leave room.</summary>
    private const float TitleMax = 28f;

    private readonly record struct Pose(
        RectTransform Rect,
        Transform Parent,
        int Index,
        Vector2 AnchorMin,
        Vector2 AnchorMax,
        Vector2 Pivot,
        Vector3 Position,
        Vector2 Size,
        Vector3 Scale
    );

    private readonly record struct TextLook(
        TMP_Text Text,
        bool Enabled,
        bool AutoSize,
        float Size,
        float Min,
        float Max,
        TextWrappingModes Wrapping,
        Vector4 Margin
    );

    private readonly record struct TabLook(
        SettingsTABSButton Tab,
        Button Button,
        Image Box,
        Selectable.Transition Transition,
        Graphic Target,
        ColorBlock Colors,
        LayoutElement Element
    );

    private readonly List<Pose> poses = new();
    private readonly List<TextLook> looks = new();
    private readonly List<TabLook> tabs = new();
    private RectTransform holder;
    private RectTransform strip;
    private TMP_Text header;
    private Button back;
    private TMP_Text backText;
    private HorizontalOrVerticalLayoutGroup group;
    private float groupSpacing;
    private static bool shrunkLogged;
    private static bool missingLogged;

    /// <summary>The window the game draws, in the menu's local space: from the SETTINGS title's left edge to the rows'
    /// right and bottom edges. The menu is sized by its width, so the page must span exactly this.</summary>
    public Rect Window { get; private set; }

    /// <summary>The settings window of <paramref name="menu"/> with its top row taken over; false, once with a warning,
    /// when a part is missing (a game update): the top row then stays the game's.</summary>
    public static bool TryAdopt(SharedSettingsMenu menu, out SettingsWindow window)
    {
        if (menu.TryGetComponent(out window))
            return true;
        TMP_Text title = null;
        foreach (Transform child in menu.transform)
            if (
                title == null
                && child.TryGetComponent<TMP_Text>(out var text)
                && child.TryGetComponent<LocalizedText>(out _)
            )
                title = text;
        var tabStrip = UISettingsFeature.TabsRef(menu);
        var backButton = InfoCell.BackButton(menu);
        var caption = backButton != null ? backButton.GetComponentInChildren<TMP_Text>(true) : null;
        if (title == null || tabStrip == null || caption == null)
        {
            if (!missingLogged)
                Plugin.Log.LogWarning(
                    $"[ui.settings] top row left as the game has it: title {title != null}, tabs {tabStrip != null}, back {caption != null}"
                );
            missingLogged = true;
            return false;
        }
        // A menu that was open when VR started has no VR tab yet. Added now, it is cloned from a tab nothing has tinted.
        SettingsMenuEnablePatch.AddTab(menu);
        window = menu.gameObject.AddComponent<SettingsWindow>();
        try
        {
            window.Adopt(menu, title, tabStrip, backButton, caption);
        }
        catch
        {
            window.PutBack();
            throw;
        }
        return true;
    }

    private void Adopt(
        SharedSettingsMenu menu,
        TMP_Text title,
        SettingsTABS tabStrip,
        Button backButton,
        TMP_Text caption
    )
    {
        header = title;
        back = backButton;
        backText = caption;
        strip = (RectTransform)tabStrip.transform;
        var root = (RectTransform)menu.transform;
        Note(header.rectTransform);
        Note(strip);
        Note((RectTransform)back.transform);
        Note(backText.rectTransform);
        foreach (var image in back.GetComponentsInChildren<Image>(true))
            if (image.type == Image.Type.Tiled)
                Note(image.rectTransform);
        Note(header);
        Note(backText);
        group = strip.GetComponent<HorizontalOrVerticalLayoutGroup>();
        groupSpacing = group != null ? group.spacing : 0f;
        foreach (var tab in strip.GetComponentsInChildren<SettingsTABSButton>(true))
        {
            if (tab.text == null || !tab.TryGetComponent<Button>(out var button))
                continue;
            Note(tab.text.rectTransform);
            Note(tab.text);
            tabs.Add(
                new TabLook(
                    tab,
                    button,
                    tab.GetComponentInChildren<Image>(true),
                    button.transition,
                    button.targetGraphic,
                    button.colors,
                    tab.gameObject.AddComponent<LayoutElement>()
                )
            );
        }

        var titleRect = LocalRect(root, header.rectTransform);
        var content = LocalRect(
            root,
            strip.parent is RectTransform area && area != root
                ? area
                : (RectTransform)menu.m_settingsContentParent
        );
        Window = Rect.MinMaxRect(
            titleRect.xMin,
            content.yMin,
            content.xMax,
            root.rect.yMax - TopInset
        );

        holder = new GameObject(
            "PeakXR_TopRow",
            typeof(RectTransform)
        ).GetComponent<RectTransform>();
        holder.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        holder.SetParent(root, false);
        holder.SetSiblingIndex(header.transform.GetSiblingIndex());
        header.transform.SetParent(holder, false);
        strip.SetParent(holder, false);
        back.transform.SetParent(holder, false);
    }

    /// <summary>A child's or deeper rect in <paramref name="root"/>'s local space, from local poses only: a page still
    /// scaling in from nothing has no world inverse.</summary>
    internal static Rect LocalRect(Transform root, RectTransform rect)
    {
        var r = rect.rect;
        for (Transform t = rect; t != null && t != root; t = t.parent)
        {
            Vector2 at = t.localPosition;
            Vector2 scale = t.localScale;
            r = new Rect(at + Vector2.Scale(r.position, scale), Vector2.Scale(r.size, scale));
        }
        return r;
    }

    private void Note(RectTransform rect) =>
        poses.Add(
            new Pose(
                rect,
                rect.parent,
                rect.GetSiblingIndex(),
                rect.anchorMin,
                rect.anchorMax,
                rect.pivot,
                rect.anchoredPosition3D,
                rect.sizeDelta,
                rect.localScale
            )
        );

    private void Note(TMP_Text text) =>
        looks.Add(
            new TextLook(
                text,
                text.enabled,
                text.enableAutoSizing,
                text.fontSize,
                text.fontSizeMin,
                text.fontSizeMax,
                text.textWrappingMode,
                text.margin
            )
        );

    /// <summary>Lays the top row out at <paramref name="scale"/>, in page units from the window's top-left corner.
    /// Writes every value on every call, so a changed menu size or language only needs another call.</summary>
    public void Layout(float scale)
    {
        const float bar = SettingsPageLayout.Bar;
        const float gap = SettingsPageLayout.Gap;
        const float small = SettingsPageLayout.Small;
        var root = ((RectTransform)transform).rect;
        VRTabGrid.SetRect(
            holder,
            Window.xMin - root.xMin,
            Window.yMax - root.yMax,
            Window.width / scale,
            bar
        );
        holder.localScale = new Vector3(scale, scale, scale);
        float width = Window.width / scale;

        float backWidth = OneLine(backText, small) + InfoCell.RibbonPadding;
        var button = (RectTransform)back.transform;
        // Its centre, which its hover grows about.
        button.anchorMin = button.anchorMax = new Vector2(0f, 1f);
        button.pivot = new Vector2(0.5f, 0.5f);
        button.sizeDelta = new Vector2(backWidth, button.sizeDelta.y);
        // Grown by a tenth it still fits the bar.
        InfoCell.FitRibbon(back, bar - 6f);
        float inset = SettingsPageLayout.BackInset(backWidth);
        button.anchoredPosition = new Vector2(width - inset - 0.5f * backWidth, -0.5f * bar);

        float texts = 0f;
        int count = 0;
        foreach (var tab in tabs)
        {
            if (tab.Tab == null || !tab.Tab.gameObject.activeSelf)
                continue;
            texts += OneLine(tab.Tab.text, small);
            count++;
        }
        // Enabled before it is measured: hidden here it still followed a language change.
        header.enabled = true;
        header.margin = Vector4.zero;
        float titleWidth = OneLine(header, small);
        float titleWide = OneLine(header, TitleMax);
        float room = width - inset - backWidth - gap;
        var top = SettingsPageLayout.FitTop(texts, count, titleWidth + gap, room);
        float left = 0f;
        // The component, not its object: the game's language change only reaches active objects.
        header.enabled = top.Title;
        if (top.Title)
        {
            float need =
                texts
                + top.Padding * count
                + SettingsPageLayout.TabGap * (count - 1)
                + titleWidth
                + gap;
            float box = Mathf.Min(titleWide, titleWidth + 0.5f * Mathf.Max(0f, room - need));
            header.enableAutoSizing = true;
            header.fontSizeMin = small;
            header.fontSizeMax = TitleMax;
            VRTabGrid.SetRect(header.rectTransform, 0f, 0f, box, bar);
            left = box + gap;
        }
        VRTabGrid.SetRect(strip, left, 0f, room - left, bar);
        if (group != null)
            group.spacing = SettingsPageLayout.TabGap;
        foreach (var tab in tabs)
        {
            if (tab.Tab == null)
                continue;
            var text = tab.Tab.text;
            tab.Element.preferredWidth = OneLine(text, top.TabSize) + top.Padding;
            var rect = text.rectTransform;
            rect.sizeDelta = new Vector2(0f, rect.sizeDelta.y);
            SettingsNavButtons.Tint(tab.Button, tab.Box, SettingsColors.BoxColor);
        }
        if (top.TabSize < small && !shrunkLogged)
        {
            shrunkLogged = true;
            Plugin.Log.LogInfo(
                $"[ui.settings] tab names at {top.TabSize:0.0} of {small:0} units: they are too long for the window in this language"
            );
        }
    }

    /// <summary>Sets a one-line text to <paramref name="size"/> and returns its width.</summary>
    private static float OneLine(TMP_Text text, float size)
    {
        text.enableAutoSizing = false;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.fontSize = size;
        return text.GetPreferredValues(text.text).x;
    }

    /// <summary>Puts the game's own top row back; nothing without <see cref="TryAdopt"/>.</summary>
    public static void Restore(SharedSettingsMenu menu)
    {
        if (menu.TryGetComponent<SettingsWindow>(out var window))
            window.PutBack();
    }

    private void PutBack()
    {
        // Out of the holder first, which stands among their siblings; then from the first sibling up, so each index is
        // the one it had.
        foreach (var p in poses)
            if (p.Rect != null && p.Parent != null)
                p.Rect.SetParent(p.Parent, false);
        if (holder != null)
            DestroyImmediate(holder.gameObject);
        poses.Sort((a, b) => a.Index.CompareTo(b.Index));
        foreach (var p in poses)
        {
            if (p.Rect == null)
                continue;
            p.Rect.SetSiblingIndex(p.Index);
            p.Rect.anchorMin = p.AnchorMin;
            p.Rect.anchorMax = p.AnchorMax;
            p.Rect.pivot = p.Pivot;
            p.Rect.sizeDelta = p.Size;
            p.Rect.anchoredPosition3D = p.Position;
            p.Rect.localScale = p.Scale;
        }
        foreach (var l in looks)
        {
            if (l.Text == null)
                continue;
            l.Text.enabled = l.Enabled;
            l.Text.enableAutoSizing = l.AutoSize;
            l.Text.fontSizeMin = l.Min;
            l.Text.fontSizeMax = l.Max;
            l.Text.fontSize = l.Size;
            l.Text.textWrappingMode = l.Wrapping;
            l.Text.margin = l.Margin;
        }
        if (group != null)
            group.spacing = groupSpacing;
        foreach (var t in tabs)
        {
            if (t.Tab == null)
                continue;
            // The transition first: with the game's None the other setters start no fade.
            t.Button.transition = t.Transition;
            t.Button.targetGraphic = t.Target;
            t.Button.colors = t.Colors;
            if (t.Box != null)
            {
                // Not read when adopted: a tab writes its box colour in Awake, which may come later.
                t.Box.color = SettingsColors.BoxColor;
                // Over 0 s: it also ends a hover fade still running.
                t.Box.CrossFadeColor(Color.white, 0f, true, true);
            }
            DestroyImmediate(t.Element);
        }
        DestroyImmediate(this);
    }
}
