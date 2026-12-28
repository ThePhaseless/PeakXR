using System;
using PeakXR.Core;
using PeakXR.UI.Common;
using PeakXR.UI.Guide;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zorro.Settings;

namespace PeakXR.UI.Settings;

/// <summary>
/// The view of one <see cref="SettingItem"/>: label, notes and control on the window's plate. <see cref="Face"/>,
/// <see cref="Measure"/>, <see cref="Build"/> and <see cref="Refresh"/> are the only way the list touches a setting,
/// and none lets an exception of a setting out: one that throws or has no control gets a plain row that says so, and
/// the other rows of the list do not notice. What still comes out of them is a failure of the window itself.
/// </summary>
internal sealed class SettingRow : MonoBehaviour
{
    private const string CannotShow = "Can't be shown here.";
    private const float PadTop = 12f;
    private const float PadBottom = 10f;
    private const float LineGap = 3f;
    private const float DividerHeight = 3f;

    // Above and under a heading; the space above parts it from the rows before it.
    private const float SectionTop = 20f;
    private const float PageTop = 14f;
    private const float HeadBottom = 6f;
    private const float ButtonPad = 16f;

    private GameObject divider;
    private RowControl control;
    private GuideRowHover hover;

    /// <summary>Heights of a row's parts; <see cref="Text"/> is an info row's, beside its label.</summary>
    private readonly record struct Sizes(
        float Label,
        float Red,
        float Note,
        float Text,
        float Button,
        float ButtonWidth,
        float LabelWidth
    );

    /// <summary>What the row would draw now.</summary>
    internal static RowFace Face(SettingItem item, RowStyle style)
    {
        if (item.Failure == null)
        {
            try
            {
                return Read(item, style);
            }
            catch (Exception e)
            {
                item.Fail(e.GetBaseException().Message);
            }
        }
        return new RowFace { Label = PlainName(item, style), Red = CannotShow };
    }

    /// <summary>Takes the row's face and the height it needs. <paramref name="ruler"/> is any text that is not on show;
    /// its style is overwritten.</summary>
    internal static void Measure(SettingItem item, RowStyle style, TMP_Text ruler)
    {
        item.Drawn = Face(item, style);
        item.Height = HeightOf(item, style, SizesOf(item, style, ruler));
        item.Stop = StopOf(item);
    }

    /// <summary>Builds the view of a measured row. <paramref name="parent"/> is active and so is the new row. The caller
    /// places it and reads <see cref="SettingItem.Height"/> again: a control that throws leaves a plain row.</summary>
    internal static void Build(SettingItem item, Transform parent, RowStyle style)
    {
        var row = Create(item, parent, style);
        try
        {
            row.Fill(item, style);
        }
        // A heading or a plain row that cannot be built is a fault of the window: up to the caller.
        catch (Exception e) when (item.Failure == null && item.Setting != null)
        {
            row.gameObject.SetActive(false);
            Destroy(row.gameObject);
            item.Fail(e.GetBaseException().Message);
            item.Drawn = Face(item, style);
            row = Create(item, parent, style);
            row.Fill(item, style);
        }
        item.View = row;
        item.Stop = StopOf(item);
        row.Connect(item);
        LookKit.FollowWall(row.transform);
    }

    /// <summary>Takes the setting of a new fill and brings a kept row up to date. False when the row has to be measured
    /// and built again. For a heading, set its title and button first.</summary>
    internal static bool Refresh(SettingItem item, Setting now, RowStyle style)
    {
        item.Stale = false;
        // The control listens to the object it was built with; a plain row to none.
        bool other =
            item.Kind == ItemKind.Setting
            && item.Failure == null
            && !ReferenceEquals(now, item.Setting);
        // Practice gets a new object on every fill, also on the one that its own click asked for.
        if (now is GuideRow action && item.Setting is GuideRow last && action != last)
            action.ClickFrame = last.ClickFrame;
        item.Setting = now;
        if (other || Face(item, style) != item.Drawn)
            return false;
        var view = item.View;
        if (view == null)
            return true;
        view.Connect(item);
        view.divider.SetActive(HasDivider(item));
        if (view.control != null)
        {
            try
            {
                view.control.Show();
            }
            catch (Exception e)
            {
                item.Fail(e.GetBaseException().Message);
                return false;
            }
        }
        item.Stop = StopOf(item);
        return true;
    }

    /// <summary>Tells the previews and the guide where the row stands, and them when the laser rests on it. Again for the
    /// object of a new fill.</summary>
    private void Connect(SettingItem item)
    {
        var rect = (RectTransform)transform;
        switch (item.Setting)
        {
            case IConfigRow row when item.Failure == null:
                SettingPreviews.Track(row.Entry, rect);
                break;
            case GuideRow action:
                action.Cell = rect;
                if (hover == null)
                    hover = gameObject.AddComponent<GuideRowHover>();
                hover.Follow(action);
                break;
        }
    }

    /// <summary>A rect at <paramref name="x"/>, <paramref name="y"/> from its parent's top left corner, y down.</summary>
    internal static void Put(RectTransform rect, float x, float y, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
    }

    private static RowFace Read(SettingItem item, RowStyle style)
    {
        if (item.Kind is ItemKind.Section or ItemKind.Page)
            return new RowFace
            {
                Label = item.Title,
                Note = item.Note,
                Button = item.Button,
                On = item.ButtonOn,
            };
        var setting = item.Setting;
        var label = NameOf(setting, style);
        switch (setting)
        {
            case GuideRow action:
                return new RowFace
                {
                    Label = label,
                    Button = action.GetButtonText(),
                    Back = action.IsBack,
                };
            case InfoRow info:
                return new RowFace
                {
                    Label = label,
                    Text = info.Text,
                    TextColor = info.Color,
                };
        }
        string note = null,
            red = null;
        bool locked = setting is IConditionalSetting conditional && !conditional.ShouldShow();
        if (locked)
            red = style.LockNote;
        var hold = (setting as ChoiceRow)?.HoldCaption;
        red ??= hold;
        if (setting is IConfigRow row)
        {
            var def = row.Entry.Definition;
            note = row.Entry.Description?.Description;
            red ??= SettingPreviewTable.ApplyNote(def.Section, def.Key);
        }
        return new RowFace
        {
            Label = label,
            Note = note,
            Red = red,
            Locked = locked || hold != null,
            // Localised by an assembly the plugin does not reference: the game's own cell reads those.
            Choices = setting is IEnumSetting choices and not ILocalizedEnumSetting
                ? EnumChoices.Join(EnumChoices.Read(choices))
                : null,
        };
    }

    /// <summary>The name the game shows for a setting: its display name is a key of the string table. The mod's own are
    /// already written as meant.</summary>
    private static string NameOf(Setting setting, RowStyle style)
    {
        if (setting is not IExposedSetting exposed)
            return setting.GetType().Name;
        var key = exposed.GetDisplayName();
        var shown = LocalizedText.GetText(key);
        // Another mod's plain name is no key.
        if (string.IsNullOrEmpty(shown) || shown.StartsWith("LOC: ", StringComparison.Ordinal))
            shown = key;
        return setting is IConfigRow or GuideRow or InfoRow
            ? shown
            : SettingText.Sentence(shown, style.KeepCapitals);
    }

    private static string PlainName(SettingItem item, RowStyle style)
    {
        try
        {
            return NameOf(item.Setting, style);
        }
        catch (Exception)
        {
            // The name is what failed; the reason is in the log.
            return item.Setting.GetType().Name;
        }
    }

    private static bool HasControl(SettingItem item) =>
        item.Failure == null && item.Kind is ItemKind.Setting or ItemKind.Action;

    private static bool HasDivider(SettingItem item) =>
        !item.First && item.Kind is not (ItemKind.Section or ItemKind.Page);

    private static bool StopOf(SettingItem item)
    {
        if (item.Failure != null || item.Kind == ItemKind.Info)
            return false;
        if (item.Kind != ItemKind.Setting)
            return item.Drawn.Button != null;
        if (!RowControl.IsForeign(item.Setting))
            return !item.Drawn.Locked;
        // Only the built cell can tell. Until then no: that makes the list reach further, never too short.
        if (item.View == null)
            return false;
        foreach (var part in item.View.GetComponentsInChildren<Selectable>(true))
            if (part.interactable)
                return true;
        return false;
    }

    private static Sizes SizesOf(SettingItem item, RowStyle style, TMP_Text ruler)
    {
        var face = item.Drawn;
        ruler.font = style.Font;
        ruler.richText = false;
        ruler.parseCtrlCharacters = false;
        ruler.enableAutoSizing = false;
        ruler.textWrappingMode = TextWrappingModes.Normal;
        float full = style.Width,
            size = SizeOf(item.Kind);
        if (item.Kind is ItemKind.Section or ItemKind.Page)
        {
            float button = 0f,
                buttonWidth = 0f;
            if (!string.IsNullOrEmpty(face.Button))
            {
                var caption = Preferred(ruler, face.Button, SettingsWindowLayout.Small, full);
                button = Mathf.Max(SettingsWindowLayout.SmallStep, caption.y);
                buttonWidth = caption.x + 2f * ButtonPad;
            }
            float head = button > 0f ? full - buttonWidth - SettingsWindowLayout.LabelGap : full;
            return new Sizes
            {
                Label = Preferred(ruler, face.Label, size, head).y,
                Note = Preferred(ruler, face.Note, SettingsWindowLayout.Small, full).y,
                Button = button,
                ButtonWidth = buttonWidth,
                LabelWidth = head,
            };
        }
        bool beside = HasControl(item) || !string.IsNullOrEmpty(face.Text);
        float label = beside ? SettingsWindowLayout.LabelWidth(full) : full;
        const float small = SettingsWindowLayout.Small;
        return new Sizes
        {
            Label = Preferred(ruler, face.Label, size, label).y,
            Red = Preferred(ruler, face.Red, small, full).y,
            Note = Preferred(ruler, face.Note, small, full).y,
            Text = Preferred(ruler, face.Text, small, SettingsWindowLayout.ControlWidth(full)).y,
            LabelWidth = label,
        };
    }

    private static float SizeOf(ItemKind kind) =>
        kind switch
        {
            ItemKind.Section => SettingsWindowLayout.Heading,
            ItemKind.Page => SettingsWindowLayout.PageHead,
            _ => SettingsWindowLayout.Label,
        };

    /// <summary>One unit is added to the height: a taller fallback font fills its line to the last bit.</summary>
    private static Vector2 Preferred(TMP_Text ruler, string text, float size, float width)
    {
        if (string.IsNullOrEmpty(text))
            return Vector2.zero;
        ruler.fontSize = size;
        var wanted = ruler.GetPreferredValues(text, width, float.PositiveInfinity);
        return new Vector2(Mathf.Ceil(wanted.x), Mathf.Ceil(wanted.y) + 1f);
    }

    private static float HeightOf(SettingItem item, RowStyle style, Sizes s)
    {
        if (item.Kind is ItemKind.Section or ItemKind.Page)
            return HeadTop(item)
                + Mathf.Max(s.Label, s.Button)
                + (s.Note > 0f ? LineGap + s.Note : 0f)
                + HeadBottom;
        float height = PadTop + TopHeight(item, style, s) + PadBottom;
        if (s.Red > 0f)
            height += LineGap + s.Red;
        if (s.Note > 0f)
            height += LineGap + s.Note;
        return height;
    }

    private static float HeadTop(SettingItem item) =>
        item.Kind == ItemKind.Section ? SectionTop : PageTop;

    private static float ControlHeight(SettingItem item, Sizes s) =>
        HasControl(item) ? SettingsWindowLayout.Control : s.Text;

    /// <summary>The label and the control, beside or under it.</summary>
    private static float TopHeight(SettingItem item, RowStyle style, Sizes s)
    {
        float tall = ControlHeight(item, s);
        return style.Stacked && tall > 0f ? s.Label + LineGap + tall : Mathf.Max(s.Label, tall);
    }

    private static SettingRow Create(SettingItem item, Transform parent, RowStyle style)
    {
        var go = new GameObject("Row " + item.Id, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        Put((RectTransform)go.transform, 0f, 0f, style.Width, item.Height);
        return go.AddComponent<SettingRow>();
    }

    private void Fill(SettingItem item, RowStyle style)
    {
        // First, so it lies under every control: the laser rests on the row, and drags the list, between them.
        LookKit.HitArea(gameObject);
        var face = item.Drawn;
        bool head = item.Kind is ItemKind.Section or ItemKind.Page;
        var label = LookKit.Text(
            transform,
            "Label",
            style.Font,
            SettingsWindowLayout.Label,
            item.Kind == ItemKind.Section ? LookKit.Yellow
                : head ? LookKit.Soft
                : LookKit.Cream,
            TextAlignmentOptions.Left
        );
        var s = SizesOf(item, style, label);
        item.Height = HeightOf(item, style, s);
        ((RectTransform)transform).sizeDelta = new Vector2(style.Width, item.Height);
        label.fontSize = SizeOf(item.Kind);
        label.text = face.Label;

        var line = LookKit.Plate(transform, "Divider", LookKit.Divider, item.Id + "/line");
        line.Kind = CutKind.Line;
        Put(line.rectTransform, 0f, 0f, style.Width, DividerHeight);
        divider = line.gameObject;
        divider.SetActive(HasDivider(item));

        if (head)
        {
            FillHead(item, style, s, label);
            return;
        }

        float tall = ControlHeight(item, s),
            top = TopHeight(item, style, s);
        bool stacked = style.Stacked && tall > 0f;
        Put(
            label.rectTransform,
            0f,
            PadTop + (stacked ? 0f : (top - s.Label) / 2f),
            s.LabelWidth,
            s.Label
        );
        float width = SettingsWindowLayout.ControlWidth(style.Width),
            controlY = PadTop + (stacked ? top - tall : (top - tall) / 2f);
        if (HasControl(item))
            control = RowControl.Add(
                item,
                transform,
                style,
                new Rect(style.Width - width, controlY, width, tall)
            );
        else if (s.Text > 0f)
            Lines(
                "Text",
                face.Text,
                face.TextColor,
                style,
                style.Width - width,
                controlY,
                width,
                s.Text
            );

        float y = PadTop + top;
        if (s.Red > 0f)
        {
            y += LineGap;
            Lines("Red", face.Red, LookKit.Warn, style, 0f, y, style.Width, s.Red);
            y += s.Red;
        }
        if (s.Note > 0f)
            Lines("Note", face.Note, LookKit.Soft, style, 0f, y + LineGap, style.Width, s.Note);
    }

    private void FillHead(SettingItem item, RowStyle style, Sizes s, TMP_Text label)
    {
        float top = HeadTop(item),
            tall = Mathf.Max(s.Label, s.Button);
        Put(label.rectTransform, 0f, top + (tall - s.Label) / 2f, s.LabelWidth, s.Label);
        if (s.Note > 0f)
            Lines(
                "Note",
                item.Drawn.Note,
                LookKit.Soft,
                style,
                0f,
                top + tall + LineGap,
                style.Width,
                s.Note
            );
        if (s.Button <= 0f)
            return;
        var (button, plate, caption) = RowControl.TextButton(
            transform,
            "Button",
            item.Id + "/button",
            item.Drawn.Button,
            style,
            // Read on the click: a kept heading gets a new action on every fill.
            () => item.Clicked?.Invoke()
        );
        Put(
            plate.rectTransform,
            style.Width - s.ButtonWidth,
            top + (tall - s.Button) / 2f,
            s.ButtonWidth,
            s.Button
        );
        bool on = item.Drawn.On;
        LookKit.Tint(
            button,
            plate,
            on ? LookKit.Cream : LookKit.Key,
            on ? LookKit.Window : LookKit.Cream,
            caption
        );
    }

    private void Lines(
        string part,
        string text,
        Color color,
        RowStyle style,
        float x,
        float y,
        float width,
        float height
    )
    {
        var lines = LookKit.Text(
            transform,
            part,
            style.Font,
            SettingsWindowLayout.Small,
            color,
            TextAlignmentOptions.TopLeft
        );
        lines.textWrappingMode = TextWrappingModes.Normal;
        lines.text = text;
        Put(lines.rectTransform, x, y, width, height);
    }
}
