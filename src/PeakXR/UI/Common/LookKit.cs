using System;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.UI.World;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PeakXR.UI.Common;

/// <summary>
/// The one look of PeakXR's own UI (settings, keyboard, hints): the colours of <see cref="UiLook"/>, crooked plates,
/// icons, and how a control shows that the laser is on it or that it is off.
/// </summary>
internal static class LookKit
{
    internal static readonly Color Window = ToColor(UiLook.Window);
    internal static readonly Color Side = ToColor(UiLook.Side);
    internal static readonly Color Key = ToColor(UiLook.Key);
    internal static readonly Color KeyDim = ToColor(UiLook.KeyDim);
    internal static readonly Color PadKey = ToColor(UiLook.PadKey);
    internal static readonly Color Cream = ToColor(UiLook.Cream);
    internal static readonly Color Yellow = ToColor(UiLook.Yellow);
    internal static readonly Color Ribbon = ToColor(UiLook.Ribbon);
    internal static readonly Color Go = ToColor(UiLook.Go);
    internal static readonly Color BarInside = ToColor(UiLook.BarInside);
    internal static readonly Color Divider = ToColor(UiLook.Divider);
    internal static readonly Color Soft = ToColor(UiLook.Soft);
    internal static readonly Color Muted = ToColor(UiLook.Muted);
    internal static readonly Color Warn = ToColor(UiLook.Warn);

    private static readonly Dictionary<Material, Material> Heavy = new();

    /// <summary>A crooked plate, out of the raycast until the caller sets <c>raycastTarget</c>. <paramref name="id"/>
    /// names the control for good: it decides the shape.</summary>
    internal static CutPlate Plate(Transform parent, string name, Color color, string id)
    {
        var plate = UIBuild.Child<CutPlate>(parent, name);
        plate.color = color;
        plate.Seed = CutShape.Seed(id);
        return plate;
    }

    /// <summary>One line of text, drawn as written: a setting or a microphone may be called <c>&lt;b&gt;</c>. A caption
    /// never covers its control from the laser or a fingertip.</summary>
    internal static TextMeshProUGUI Text(
        Transform parent,
        string name,
        TMP_FontAsset font,
        float size,
        Color color,
        TextAlignmentOptions alignment
    )
    {
        var text = UIBuild.Child<TextMeshProUGUI>(parent, name);
        if (font != null)
            text.font = font;
        text.fontSize = size;
        text.color = color;
        text.alignment = alignment;
        text.richText = false;
        // Or a backslash and an n in a name would break the line.
        text.parseCtrlCharacters = false;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Overflow;
        return text;
    }

    /// <summary>One of the game's sprites, now or once the game has loaded it. Until then our own drawing of it
    /// (<see cref="IconShape"/>), else a tile with the first letter of <paramref name="letterFrom"/>, else (null)
    /// nothing.</summary>
    internal static LookIcon Icon(
        Transform parent,
        string spriteName,
        string letterFrom,
        Color color,
        TMP_FontAsset font
    )
    {
        var icon = UIBuild.Child<LookIcon>(parent, "Icon");
        icon.color = color;
        // A letter tile is a small flat fill, what BackdropStrip hides along with a menu's panel.
        icon.gameObject.AddComponent<PanelPart>();
        icon.Set(spriteName, letterFrom, font);
        return icon;
    }

    /// <summary>A box to type in, which fills no more than the rect the caller gives it. In a headset the keyboard opens
    /// when it gets the focus and takes <paramref name="placeholder"/> as its heading.</summary>
    internal static TMP_InputField Input(
        Transform parent,
        string name,
        TMP_FontAsset font,
        string placeholder,
        string id
    )
    {
        const float pad = 14f;
        var plate = Plate(parent, name, KeyDim, id);
        plate.raycastTarget = true;
        // The field makes its caret when it is enabled, which needs the text in place.
        plate.gameObject.SetActive(false);
        var area = new GameObject("Area", typeof(RectTransform), typeof(RectMask2D));
        area.transform.SetParent(plate.transform, false);
        var rect = (RectTransform)area.transform;
        UIBuild.Stretch(rect);
        rect.offsetMin = new Vector2(pad, 0f);
        rect.offsetMax = new Vector2(-pad, 0f);
        const float size = SettingsWindowLayout.Small;
        var hint = Text(rect, "Placeholder", font, size, Soft, TextAlignmentOptions.Left);
        UIBuild.Stretch(hint.rectTransform);
        hint.text = placeholder;
        var text = Text(rect, "Text", font, size, Cream, TextAlignmentOptions.Left);
        UIBuild.Stretch(text.rectTransform);

        var field = plate.gameObject.AddComponent<TMP_InputField>();
        field.textViewport = rect;
        field.textComponent = text;
        field.placeholder = hint;
        field.lineType = TMP_InputField.LineType.SingleLine;
        field.richText = false;
        field.customCaretColor = true;
        field.caretColor = Yellow;
        field.selectionColor = PadKey;
        Tint(field, plate, KeyDim);
        plate.gameObject.SetActive(true);
        return field;
    }

    /// <summary>What the game would write into this text now. A switched-off text keeps the language it had, because
    /// the game translates only active ones.</summary>
    internal static string GameText(TMP_Text source)
    {
        if (
            source.TryGetComponent<LocalizedText>(out var loc)
            && loc.autoSet
            && !string.IsNullOrEmpty(loc.index)
        )
        {
            var text = loc.GetText();
            // The game's answer for a key its table lacks.
            if (text.Length > 0 && !text.StartsWith("LOC: ", StringComparison.Ordinal))
                return text + loc.addendum;
        }
        return source.text;
    }

    /// <summary>Whoever builds something in a menu calls this last: in a menu that a wall holds, new content is drawn on
    /// top like the rest of it. It asks for the wall every time, because one can come or go after the menu was filled.
    /// <paramref name="built"/> has to be active in the hierarchy, or its canvas is not found. It only ever sets the
    /// mark; <see cref="WorldCanvases"/> clears it on the whole canvas, inactive objects included.</summary>
    internal static void FollowWall(Transform built)
    {
        if (!WorldCanvases.WallOnTopOf(built))
            return;
        // Letters of a fallback font are child graphics that TextMeshPro makes with the first mesh: make them first.
        foreach (var text in built.GetComponentsInChildren<TMP_Text>(true))
            text.ForceMeshUpdate(true);
        OnTop.SetWall(built, true);
    }

    /// <summary>
    /// Makes the whole rect of <paramref name="target"/> take the laser without drawing anything, for a control or a
    /// list that shows no plate at rest.
    /// <para>Laser: the raycast target of a control is either a graphic drawn at rest or a hit area.</para>
    /// <para>Fingertip: a control's <c>targetGraphic</c> always keeps its depth. <see cref="MenuPoke"/> compares every
    /// raycast target with it, and a plate that dropped out of the batch has depth -1, so the hit area of the list
    /// behind it counts as a cover and the poke is refused. <see cref="Tint(Selectable, Graphic, Color)"/> sees to
    /// that.</para>
    /// </summary>
    internal static Image HitArea(GameObject target)
    {
        var hit = target.AddComponent<Image>();
        hit.color = Color.clear;
        // GraphicRaycaster skips a graphic with no mesh in the batch; one zero-area triangle keeps it there for no fill.
        hit.canvasRenderer.cullTransparentMesh = false;
        HiddenMesh.Add(hit);
        target.AddComponent<PanelPart>();
        return hit;
    }

    /// <summary>States for a control whose text keeps its colour (a list entry, a dropdown, a text box, a bar):
    /// <paramref name="plate"/> rests at <paramref name="box"/>, clear for one that shows only under the laser.
    /// </summary>
    internal static void Tint(Selectable s, Graphic plate, Color box)
    {
        var rgb = Rgb(box);
        bool light = box.a > 0f && UiLook.IsLight(rgb);
        States(
            s,
            plate,
            box,
            light ? UiLook.Over(rgb) : UiLook.PadKey,
            light ? UiLook.Down(rgb) : UiLook.PadKey
        );
    }

    /// <summary>States for a button: its plate turns yellow (a light one darkens) and its <paramref name="marks"/>,
    /// captions and signs that rest at <paramref name="rest"/>, turn navy. Call it again to change either.</summary>
    internal static void Tint(
        LookButton b,
        Graphic plate,
        Color box,
        Color rest,
        params Graphic[] marks
    )
    {
        var rgb = Rgb(box);
        States(b, plate, box, UiLook.Over(rgb), UiLook.Down(rgb));
        b.Mark(rest, marks);
    }

    /// <summary>Switches a control on or off, the one way they all look off: the plate sinks into the window and
    /// <paramref name="mark"/>, its caption or sign, fades. Pass no mark where the text is the value that is set. The
    /// control still takes the laser and the fingertip, which refuse it with a cue.</summary>
    internal static void Enable(Selectable s, bool on, Graphic mark = null)
    {
        s.interactable = on;
        if (mark == null)
            return;
        float off = mark is TMP_Text ? UiLook.CaptionOff : UiLook.GlyphOff;
        var color = mark.color;
        float alpha = on ? 1f : off;
        if (Mathf.Approximately(color.a, alpha))
            return;
        color.a = alpha;
        mark.color = color;
    }

    /// <summary>The colour of a caption or sign that can be navy on a light plate. Navy letters also get the heavier
    /// face of <see cref="UiLook.DarkInkDilate"/>, by a material: a bold style would change the widths and move the text
    /// under the laser.</summary>
    internal static void Ink(Graphic mark, Color ink)
    {
        mark.color = ink;
        if (mark is not TMP_Text text || text.font == null)
            return;
        var plain = text.font.material;
        if (!UiLook.IsLight(Rgb(ink)))
            text.fontSharedMaterial = Heavier(plain);
        // Only our own is taken back; a halo stays.
        else if (Heavy.TryGetValue(plain, out var ours) && text.fontSharedMaterial == ours)
            text.fontSharedMaterial = plain;
    }

    /// <summary>One shared copy per font. A font that stands in for missing letters takes its face weight over.</summary>
    private static Material Heavier(Material plain)
    {
        if (Heavy.TryGetValue(plain, out var heavy) && heavy != null)
            return heavy;
        heavy = new Material(plain) { name = plain.name + " (PeakXR dark ink)" };
        heavy.SetFloat(
            ShaderUtilities.ID_FaceDilate,
            plain.GetFloat(ShaderUtilities.ID_FaceDilate) + UiLook.DarkInkDilate
        );
        ShaderUtilities.UpdateShaderRatios(heavy);
        Heavy[plain] = heavy;
        return heavy;
    }

    internal static System.Numerics.Vector3 Rgb(Color c) => new(c.r, c.g, c.b);

    private static Color ToColor(System.Numerics.Vector3 c) => new(c.X, c.Y, c.Z, 1f);

    private static void States(
        Selectable s,
        Graphic plate,
        Color box,
        System.Numerics.Vector3 over,
        System.Numerics.Vector3 down
    )
    {
        if (box.a <= 0f)
            plate.canvasRenderer.cullTransparentMesh = false;
        var off = ToColor(UiLook.Disabled(Rgb(box)));
        off.a = box.a;
        var lit = ToColor(over);
        var colors = new ColorBlock
        {
            normalColor = box,
            highlightedColor = lit,
            selectedColor = lit,
            pressedColor = ToColor(down),
            disabledColor = off,
            colorMultiplier = 1f,
            fadeDuration = 0.1f,
        };
        // The block carries the box colour; the renderer multiplies it with this one.
        plate.color = Color.white;
        if (
            s.transition == Selectable.Transition.ColorTint
            && s.targetGraphic == plate
            && s.colors == colors
        )
            return;
        // Every setter replays the state as a fade from the renderer's colour, white on a new graphic. With no
        // transition they start none; then the state it is in (the laser may be on it) lands at once with no fade time,
        // and the last setter finds that colour already on screen. An inactive control lands when it is enabled.
        var instant = colors;
        instant.fadeDuration = 0f;
        s.transition = Selectable.Transition.None;
        s.colors = instant;
        s.targetGraphic = plate;
        s.transition = Selectable.Transition.ColorTint;
        s.colors = colors;
    }
}

/// <summary>A button whose captions and signs turn navy while its plate is yellow under the laser, where cream would
/// not read. Set up with <see cref="LookKit.Tint(LookButton, Graphic, Color, Color, Graphic[])"/>.</summary>
internal sealed class LookButton : Button
{
    private Color rest;
    private Graphic[] marks;

    internal void Mark(Color restColor, Graphic[] graphics)
    {
        rest = restColor;
        marks = graphics;
        Paint(currentSelectionState);
    }

    protected override void DoStateTransition(SelectionState state, bool instant)
    {
        base.DoStateTransition(state, instant);
        Paint(state);
    }

    private void Paint(SelectionState state)
    {
        // Unity makes the first transition while the component is being added.
        if (marks == null)
            return;
        var ink = state is SelectionState.Normal or SelectionState.Disabled ? rest : LookKit.Window;
        foreach (var mark in marks)
        {
            // The alpha says whether the control is on (LookKit.Enable).
            ink.a = mark.color.a;
            LookKit.Ink(mark, ink);
        }
    }
}
