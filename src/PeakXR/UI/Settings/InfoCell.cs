using PeakXR.Core;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Zorro.Settings;

namespace PeakXR.UI.Settings;

/// <summary>
/// Value cell for the VR tab's rows the game ships no cell for: its <c>InputCellMapper</c> asset assigns only the
/// enum and float cells (Zorro.Settings/InputCellMapper.cs:5; Button, String, Int and KeyCode are null in
/// resources.assets). Everything is taken from what the page already holds, so it looks like the game's own pages
/// and follows their restyles: section headers in the game's section header style (white, 32, no row strip, as the
/// settings page's Blocklist headers), read-only lines (the compatibility report, a text value) in the row prefab's
/// own "main menu only" note, and actions as clones of the settings page's Back button
/// (MainMenuSettingsPage.cs:9, PauseMenuSettingsMenuPage.cs:9), so they read as the game's buttons, not values.
/// </summary>
internal sealed class InfoCell : SettingInputUICell
{
    /// <summary>The game's settings text: row labels, headers, tabs.</summary>
    public static readonly Color Normal = Color.white;

    /// <summary>The game's warning line, #FF7575 (the row prefab's OnlyOnMainMenu note).</summary>
    public static readonly Color Warning = new(1f, 0.459f, 0.459f, 1f);

    /// <summary>Not in use: the game's disabled look, its colour blocks' half alpha.</summary>
    public static readonly Color Muted = new(1f, 1f, 1f, 0.5f);

    // The settings page's section headers (Blocklist "Blocked Players") are white upper case at 32 on no strip.
    private const float HeaderSize = 32f;

    // Forward actions wear the pause menu's green button (Invite friends: panel #244B1E, border #0D6F1D); back, stop
    // and previous keep the Back button's own red, as the game's Back and Leave game do.
    internal static readonly Color GoPanel = new(0.141f, 0.294f, 0.118f, 1f);
    private static readonly Color GoBorder = new(0.051f, 0.435f, 0.114f, 1f);

    private static GameObject template;

    private Button button;
    private RectTransform buttonRect;
    private float buttonWidth;
    private TextMeshProUGUI value;

    /// <summary>The row is a section header: its label keeps the header size.</summary>
    public bool IsHeader { get; private set; }

    /// <summary>Width the action button wants (caption plus padding, at least the game's Back button); 0 without one.
    /// The VR page reads it to size a narrowed control area (<see cref="SettingsRows.ControlWidth"/>).</summary>
    public float ButtonWidth => buttonRect != null ? buttonWidth : 0f;

    /// <summary>Inactive prefab the game's SettingsUICell instantiates for these rows.</summary>
    public static GameObject Template
    {
        get
        {
            if (template == null)
            {
                template = new GameObject("PeakXR_InfoCell", typeof(RectTransform));
                template.SetActive(false);
                template.AddComponent<InfoCell>();
                var layout = template.AddComponent<LayoutElement>();
                layout.flexibleWidth = 1f;
                layout.minHeight = 30f;
                DontDestroyOnLoad(template);
            }
            return template;
        }
    }

    public override void Setup(Setting setting, ISettingHandler settingHandler)
    {
        gameObject.SetActive(true);
        // Fills the control area like the game's own value cells (a new RectTransform is a 100 px centred square).
        var rect = (RectTransform)transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        var cell = GetComponentInParent<SettingsUICell>(true);
        switch (setting)
        {
            case InfoRow { IsHeader: true }:
                IsHeader = true;
                Header(cell);
                break;
            case InfoRow row:
                Line(cell, row.Text, row.Color, upper: true);
                break;
            case TextRow textRow:
                Line(cell, textRow.Value, Normal, upper: false);
                break;
            case Guide.GuideRow guideRow:
                if (!Action(guideRow))
                    Line(cell, guideRow.GetButtonText(), Normal, upper: true);
                break;
        }
    }

    /// <summary>A section header: the row's label at the game's header size, without the row strip.</summary>
    private static void Header(SettingsUICell cell)
    {
        if (cell == null)
            return;
        var label = cell.m_text;
        if (label != null)
        {
            label.enableAutoSizing = false;
            label.fontSize = HeaderSize;
        }
        foreach (Transform child in cell.transform)
            if (
                child != cell.m_settingsContentParent
                && child.TryGetComponent<Image>(out var strip)
            )
                strip.enabled = false;
    }

    /// <summary>Read-only text in the row's own note style (the game's font, size and case), else the label's font.</summary>
    private void Line(SettingsUICell cell, string line, Color color, bool upper)
    {
        if (string.IsNullOrEmpty(line))
            return;
        var note =
            cell != null && cell.onlyOnMainMenu != null
                ? cell.onlyOnMainMenu.GetComponentInChildren<TextMeshProUGUI>(true)
                : null;
        TextMeshProUGUI text;
        if (note != null)
        {
            text = Instantiate(note, transform, false);
            text.gameObject.name = "Value";
            Unlocalize(text);
            text.gameObject.SetActive(true);
        }
        else
        {
            var go = new GameObject("Value", typeof(RectTransform));
            go.transform.SetParent(transform, false);
            text = go.AddComponent<TextMeshProUGUI>();
            var label = cell != null ? cell.m_text : null;
            if (label != null)
            {
                text.font = label.font;
                text.fontSize = label.fontSize * 0.8f;
            }
            text.alignment = TextAlignmentOptions.MidlineRight;
        }
        var rt = text.rectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        rt.localScale = Vector3.one;
        rt.localRotation = Quaternion.identity;
        FixSize(text);
        if (upper)
            text.fontStyle |= FontStyles.UpperCase;
        else
            text.fontStyle &= ~FontStyles.UpperCase;
        text.margin = Vector4.zero;
        text.text = line;
        text.color = color;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.raycastTarget = false;
        value = text;
    }

    /// <summary>Height the read-only text needs in a control area <paramref name="width"/> wide; 0 without one.</summary>
    public float ValueHeight(float width) =>
        value != null ? value.GetPreferredValues(value.text, width, float.PositiveInfinity).y : 0f;

    /// <summary>
    /// The settings page's Back button, cloned into the control area with the row's action: the game's button
    /// sprite, borders, font, hover animation and sounds. False when the page has none (the caller shows text).
    /// </summary>
    private bool Action(Guide.GuideRow row)
    {
        var source = BackButton(this);
        if (source == null)
            return false;
        button = Instantiate(source, transform, false);
        button.gameObject.name = "PeakXR_Action";
        // The page's own listeners (going back) must not come along; sounds wired to the button's children stay.
        for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
        {
            var target = button.onClick.GetPersistentTarget(i);
            var at =
                target is Component c ? c.transform
                : target is GameObject g ? g.transform
                : null;
            if (at != null && !at.IsChildOf(button.transform))
                button.onClick.SetPersistentListenerState(i, UnityEventCallState.Off);
        }
        button.onClick.AddListener(() => Guide.GuideRows.Click(row));
        button.interactable = true;
        button.navigation = new Navigation { mode = Navigation.Mode.Automatic };
        if (!row.IsBack)
            Recolour(button);

        var caption = row.GetButtonText().ToUpperInvariant();
        var text = button.GetComponentInChildren<TextMeshProUGUI>(true);
        float textWidth = 0f,
            inset = 0f;
        if (text != null)
        {
            Unlocalize(text);
            FixSize(text);
            text.text = caption;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Ellipsis;
            textWidth = text.GetPreferredValues(caption).x;
            inset = Mathf.Max(0f, -text.rectTransform.sizeDelta.x);
        }

        var rt = (RectTransform)button.transform;
        float height = rt.rect.height;
        buttonRect = rt;
        buttonWidth = Mathf.Max(textWidth + inset, rt.rect.width);
        FitButton();
        rt.anchorMax = new Vector2(1f, 0.5f);
        rt.pivot = new Vector2(1f, 0.5f);
        rt.sizeDelta = new Vector2(0f, height);
        rt.anchoredPosition = Vector2.zero;
        rt.localScale = Vector3.one;
        rt.localRotation = Quaternion.identity;
        button.gameObject.SetActive(true);
        return true;
    }

    /// <summary>Sizes the action button for the control area as it is now. Again after the VR page narrows the row:
    /// an anchor measured against the game's wide area shrank with it and cut the caption ("ENTE~").</summary>
    public void FitButton()
    {
        if (buttonRect == null)
            return;
        float area = ((RectTransform)transform).rect.width;
        buttonRect.anchorMin = new Vector2(
            SettingsRows.ButtonLeftAnchor(buttonWidth, 0f, 0f, area),
            0.5f
        );
    }

    /// <summary><see cref="FitButton()"/>, its panel <paramref name="height"/> tall.</summary>
    public void FitButton(float height)
    {
        if (button == null)
            return;
        FitRibbon(button, height);
        FitButton();
    }

    /// <summary>The Back button, or a clone of it, with a panel <paramref name="height"/> tall: the caption gets the
    /// button's full height and the dotted borders stay just inside the panel's edges.</summary>
    public static void FitRibbon(Button ribbon, float height)
    {
        // The panel and its shadow are drawn 10 taller than the button (level1, UI_MainMenuButton_LeaveGame).
        var rt = (RectTransform)ribbon.transform;
        rt.sizeDelta = new Vector2(rt.sizeDelta.x, height - 10f);
        var text = ribbon.GetComponentInChildren<TMP_Text>(true);
        if (text != null)
            text.rectTransform.sizeDelta = new Vector2(-RibbonPadding, 0f);
        foreach (var image in ribbon.GetComponentsInChildren<Image>(true))
            if (image.type == Image.Type.Tiled)
            {
                var border = image.rectTransform;
                border.anchoredPosition = new Vector2(
                    border.anchoredPosition.x,
                    border.anchorMin.y > 0.5f ? 0.5f : -0.5f
                );
            }
    }

    /// <summary>Room at both sides of a ribbon's caption together.</summary>
    internal const float RibbonPadding = 36f;

    /// <summary>The Back button of the settings page <paramref name="part"/> is on (title or pause); null for
    /// none.</summary>
    internal static Button BackButton(Component part)
    {
        var title = part.GetComponentInParent<MainMenuSettingsPage>(true);
        if (title != null && title.backButton != null)
            return title.backButton;
        var pause = part.GetComponentInParent<PauseMenuSettingsMenuPage>(true);
        return pause != null ? pause.backButton : null;
    }

    /// <summary>Panel (the button's target graphic) and dotted borders (its tiled images) in the green button's colours.</summary>
    private static void Recolour(Button button)
    {
        if (button.targetGraphic != null)
            button.targetGraphic.color = Tint(button.targetGraphic.color, GoPanel);
        foreach (var image in button.GetComponentsInChildren<Image>(true))
            if (image.type == Image.Type.Tiled)
                image.color = Tint(image.color, GoBorder);
    }

    private static Color Tint(Color old, Color rgb) => new(rgb.r, rgb.g, rgb.b, old.a);

    /// <summary>The game's localisation would put its own string back on a cloned text.</summary>
    internal static void Unlocalize(TMP_Text text)
    {
        foreach (var localized in text.GetComponents<LocalizedText>())
            DestroyImmediate(localized);
    }

    /// <summary>At the size the prefab was authored for, and never under <see cref="VRTabGrid.SmallTextSize"/>: the VR
    /// page is scaled for its smallest text, so it must not shrink after that, and every page gets the same scale.</summary>
    private static void FixSize(TMP_Text text)
    {
        if (text.enableAutoSizing)
        {
            text.fontSize = Mathf.Max(text.fontSize, text.fontSizeMax);
            text.enableAutoSizing = false;
        }
        text.fontSize = Mathf.Max(text.fontSize, VRTabGrid.SmallTextSize);
    }
}
