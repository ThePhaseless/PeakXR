using PeakXR.UI.Guide;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zorro.ControllerSupport;

namespace PeakXR.UI.Settings;

/// <summary>
/// The settings page's navigation buttons, clones of the game's own tab button so they follow its look, and the
/// colours that show what the laser is on. The game's tabs, dropdowns and number boxes show no hover or press a
/// player can see in a headset, where nothing else tells which control the laser rests on.
/// </summary>
internal static class SettingsNavButtons
{
    /// <summary>The settings menu's own accent (#EFBB39: a selected dropdown, the slider handle).</summary>
    public static readonly Color Accent = new(0.937f, 0.733f, 0.224f, 1f);

    /// <summary>Unity's selection is a gamepad's focus. Under the keyboard and mouse scheme it is also what the laser
    /// clicked last, so there it means nothing.</summary>
    public static bool GamepadFocus =>
        InputHandler.GetCurrentUsedInputScheme() == InputScheme.Gamepad;

    /// <summary>A button for <paramref name="row"/>, cloned from the game's tab <paramref name="source"/>:
    /// <paramref name="box"/> behind light text, or <paramref name="openBox"/> behind dark text when
    /// <paramref name="open"/>. The caller places it.</summary>
    public static Button Build(
        RectTransform parent,
        SettingsTABSButton source,
        GuideRow row,
        bool open,
        Color box,
        Color openBox,
        float fontSize
    )
    {
        var tab = Object.Instantiate(source, parent, false);
        var go = tab.gameObject;
        go.name = "PeakXR_Nav";
        var button = go.GetComponent<Button>();
        var text = tab.text;
        var selected = tab.SelectedGraphic;
        // First: a selected tab's sound has already started a coroutine that plays at the end of the frame, and only
        // switching its object off stops it.
        selected.SetActive(false);
        var sound = selected.GetComponent<SFX_PlayOneShot>();
        if (sound != null)
        {
            sound.playOnEnable = false;
            // The click rebuilds the page under the sound.
            sound.followTransform = false;
        }
        selected.SetActive(open);
        // Inside the tab strip it would switch the game's tab, outside it its click throws.
        Object.DestroyImmediate(tab);
        if (go.TryGetComponent<LayoutElement>(out var element))
            Object.DestroyImmediate(element);
        InfoCell.Unlocalize(text);

        text.enableAutoSizing = false;
        text.fontSize = fontSize;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.margin = Vector4.zero;
        text.color = open
            ? Peak.UI.SettingsMenu.SettingsColors.TextSelectedColor
            : Peak.UI.SettingsMenu.SettingsColors.TextDefaultColor;
        text.text = row.GetButtonText().ToUpperInvariant();
        // As wide as the button, so the padding the layout gives is the real margin.
        var rect = text.rectTransform;
        rect.sizeDelta = new Vector2(0f, rect.sizeDelta.y);

        // Under the open box; white when the tab it was cloned from is tinted.
        var back = go.GetComponentInChildren<Image>(true);
        back.color = box;
        // Cloned from a tab that already has the colours, the block would match while the new renderer is still white.
        button.transition = Selectable.Transition.None;
        Tint(button, open ? selected.GetComponent<Image>() : back, open ? openBox : box);
        button.navigation = new Navigation { mode = Navigation.Mode.Automatic };
        button.onClick = new Button.ButtonClickedEvent();
        button.onClick.AddListener(() =>
        {
            if (sound != null)
                sound.Play();
            GuideRows.Click(row);
        });
        var hover = go.AddComponent<GuideRowHover>();
        hover.Row = row;
        row.Spot = go.transform;
        return button;
    }

    /// <summary>Colours <paramref name="s"/> by its state on <paramref name="g"/>, whose resting colour is
    /// <paramref name="box"/>, without a flash: every <see cref="Selectable"/> setter replays the state as a fade from
    /// the renderer's colour, which is white on a new clone.</summary>
    public static void Tint(Selectable s, Graphic g, Color box)
    {
        if (g == null)
            return;
        var colors = States(box);
        // The colour block carries the box colour; a tab's late Awake writes it into the graphic again.
        g.color = Color.white;
        if (
            s.transition == Selectable.Transition.ColorTint
            && s.targetGraphic == g
            && s.colors == colors
        )
            return;
        // With no transition the setters start no fade; the last one finds its colour already on screen.
        s.transition = Selectable.Transition.None;
        s.colors = colors;
        s.targetGraphic = g;
        g.canvasRenderer.SetColor(colors.normalColor);
        s.transition = Selectable.Transition.ColorTint;
    }

    /// <summary>A dark box brightens toward the accent under the laser, a light one darkens.</summary>
    private static ColorBlock States(Color box)
    {
        bool light = box.grayscale > 0.5f;
        var over = light ? Shade(box, 0.85f) : Color.Lerp(box, Accent, 0.35f);
        var down = light ? Shade(box, 0.7f) : Color.Lerp(box, Accent, 0.6f);
        over.a = Mathf.Max(over.a, 0.9f);
        down.a = Mathf.Max(down.a, 0.9f);
        return new ColorBlock
        {
            normalColor = box,
            highlightedColor = over,
            selectedColor = over,
            pressedColor = down,
            disabledColor = box,
            colorMultiplier = 1f,
            fadeDuration = 0.1f,
        };
    }

    private static Color Shade(Color c, float by) => new(c.r * by, c.g * by, c.b * by, c.a);

    /// <summary>States a player can see for a row's dropdown, its open list and its number box, which the game tints by
    /// four percent. Sliders and ribbon buttons show theirs by animation. Resting and disabled stay the game's, so
    /// nothing fades when a row appears. Never undone: rows are spawned anew on every fill.</summary>
    public static void TintRow(SettingsUICell cell)
    {
        foreach (var s in cell.GetComponentsInChildren<Selectable>(true))
        {
            if (s.transition != Selectable.Transition.ColorTint)
                continue;
            var colors = s.colors;
            colors.highlightedColor = Color.Lerp(Color.white, Accent, 0.6f);
            colors.pressedColor = Shade(Accent, 0.8f);
            colors.selectedColor = Accent;
            if (s.colors != colors)
                s.colors = colors;
        }
    }
}
