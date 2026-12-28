using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using PeakXR.Core;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.UI.Guide;
using PeakXR.UI.World;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Zorro.Core;
using Zorro.Settings;
using Zorro.Settings.UI;

namespace PeakXR.UI.Settings;

/// <summary>
/// The control of a row, on the rect at its right (or under its label). It reads <see cref="SettingItem.Setting"/> when
/// it acts, because a kept row gets the object of the last fill. Only the listener for changes from elsewhere hangs on
/// the object it was built with, which is why another one rebuilds the row.
/// </summary>
internal abstract class RowControl : MonoBehaviour
{
    private const float ActionPad = 24f;
    private const float ActionMin = 140f;

    private Setting heard;

    protected SettingItem Item { get; private set; }

    protected RowStyle Style { get; private set; }

    protected bool Locked => Item.Drawn.Locked;

    protected static ISettingHandler Handler => GameHandler.Instance.SettingsHandler;

    /// <summary>Draws the setting's value as it is now.</summary>
    internal abstract void Show();

    /// <summary>Builds the parts into this object's rect, <paramref name="size"/> large.</summary>
    protected abstract void Fill(Vector2 size);

    /// <summary>A setting none of our controls draws: it gets the cell it brings along.</summary>
    internal static bool IsForeign(Setting setting) =>
        setting is not (IEnumSetting or FloatSetting or TextRow or GuideRow or InfoRow);

    /// <summary>Adds the control of <paramref name="item"/> at <paramref name="area"/>, from the row's top left corner,
    /// y down.</summary>
    internal static RowControl Add(SettingItem item, Transform row, RowStyle style, Rect area)
    {
        var go = new GameObject("Control", typeof(RectTransform));
        go.transform.SetParent(row, false);
        SettingRow.Put((RectTransform)go.transform, area.x, area.y, area.width, area.height);
        RowControl control = item.Setting switch
        {
            IEnumSetting when ButtonsControl.Fits(item, row, style, area.width) =>
                go.AddComponent<ButtonsControl>(),
            IEnumSetting => go.AddComponent<ListControl>(),
            FloatSetting => go.AddComponent<NumberControl>(),
            TextRow => go.AddComponent<TextControl>(),
            GuideRow => go.AddComponent<ActionControl>(),
            _ => go.AddComponent<OwnCell>(),
        };
        control.Item = item;
        control.Style = style;
        control.Fill(area.size);
        control.Show();
        return control;
    }

    /// <summary>A button with a caption at <see cref="SettingsWindowLayout.Small"/>, not yet placed or tinted.</summary>
    internal static (LookButton Button, CutPlate Plate, TextMeshProUGUI Caption) TextButton(
        Transform parent,
        string name,
        string id,
        string caption,
        RowStyle style,
        UnityAction click
    )
    {
        var (button, plate) = PlateButton(parent, name, id, click);
        var text = LookKit.Text(
            plate.transform,
            "Caption",
            style.Font,
            SettingsWindowLayout.Small,
            LookKit.Cream,
            TextAlignmentOptions.Center
        );
        UIBuild.Stretch(text.rectTransform);
        text.text = caption;
        return (button, plate, text);
    }

    internal static (LookButton Button, CutPlate Plate) PlateButton(
        Transform parent,
        string name,
        string id,
        UnityAction click
    )
    {
        var plate = LookKit.Plate(parent, name, LookKit.Key, id);
        plate.raycastTarget = true;
        var button = plate.gameObject.AddComponent<LookButton>();
        button.onClick.AddListener(click);
        return (button, plate);
    }

    /// <summary>The refusal cue at <paramref name="at"/>, in the hand that clicked.</summary>
    internal static void Refuse(Transform at)
    {
        bool left =
            MenuPoke.ClickFrame == Time.frameCount ? MenuPoke.LastLeft : LaserPointer.PressLeft;
        Affordance.Deny(left, at.position, DenyReason.Locked);
    }

    protected (LookButton Button, CutPlate Plate, TextMeshProUGUI Caption) Action(
        string caption,
        bool back,
        Vector2 size,
        UnityAction click
    )
    {
        var made = TextButton(transform, "Action", Item.Id + "/action", caption, Style, click);
        made.Caption.overflowMode = TextOverflowModes.Ellipsis;
        float width = Mathf.Clamp(made.Caption.preferredWidth + 2f * ActionPad, ActionMin, size.x);
        SettingRow.Put(made.Plate.rectTransform, size.x - width, 0f, width, size.y);
        LookKit.Tint(
            made.Button,
            made.Plate,
            back ? LookKit.Ribbon : LookKit.Go,
            back ? Color.white : LookKit.Cream,
            made.Caption
        );
        return made;
    }

    /// <summary>Follows changes made elsewhere: another row, a preset, the game.</summary>
    protected void Listen()
    {
        heard = Item.Setting;
        heard.RegisterExternalListener(OnChangedElsewhere);
    }

    /// <summary><see cref="Show"/> outside the list's own guard: a setting that throws gets its plain row on the next
    /// frame.</summary>
    protected void ShowGuarded()
    {
        try
        {
            Show();
        }
        catch (Exception e)
        {
            Item.Fail(e.GetBaseException().Message);
            Item.Stale = true;
        }
    }

    protected virtual void OnDestroy()
    {
        if (heard != null)
            heard.UnregisterExternalListener(OnChangedElsewhere);
    }

    private void OnChangedElsewhere(Setting setting) => ShowGuarded();
}

/// <summary>Reads, captions and writes the choices of an <see cref="IEnumSetting"/>. The lists of the game change while
/// a row is on show and raise no event (microphones, resolutions), so they are read again before each write.</summary>
internal static class EnumChoices
{
    /// <summary>The captions exactly as the setting returns them.</summary>
    internal static List<string> Read(IEnumSetting setting) =>
        setting is ICustomLocalizedEnumSetting custom
            ? custom.GetCustomLocalizedChoices()
            : setting.GetUnlocalizedChoices();

    internal static string Join(List<string> raw) => string.Join("\n", raw);

    /// <summary>What is drawn for a raw caption. The only place that converts one: nothing compares the result.</summary>
    internal static string Caption(IEnumSetting setting, string raw, RowStyle style)
    {
        // The mod's own on/off rows take the game's words; its other choices are its own and already in sentence case.
        bool fromGame = setting is IConfigRow row
            ? row.Entry.SettingType == typeof(bool)
            : setting is ICustomLocalizedEnumSetting;
        return fromGame ? SettingText.Sentence(raw, style.KeepCapitals) : raw;
    }

    /// <summary>Writes a choice the player picked from the captions on show. When the setting has others by now, it
    /// writes nothing, refuses with the cue and has the row drawn again.</summary>
    internal static void TrySet(SettingItem item, int index, ISettingHandler handler)
    {
        var setting = (IEnumSetting)item.Setting;
        bool same = false;
        try
        {
            var raw = Read(setting);
            same = index < raw.Count && Join(raw) == item.Drawn.Choices;
        }
        catch (Exception e)
        {
            item.Fail(e.GetBaseException().Message);
        }
        if (same)
        {
            setting.SetValue(index, handler, fromUI: true);
            return;
        }
        RowControl.Refuse(item.View.transform);
        item.Stale = true;
    }
}

/// <summary>Two or three choices side by side, the chosen one cream.</summary>
internal sealed class ButtonsControl : RowControl
{
    private (LookButton Button, CutPlate Plate, TextMeshProUGUI Caption)[] buttons;

    /// <summary>Whether every caption fits its button on one line; a dropdown never cuts one.</summary>
    internal static bool Fits(SettingItem item, Transform row, RowStyle style, float room)
    {
        // Null for choices only the game's own cell can read.
        if (item.Drawn.Choices == null)
            return false;
        var setting = (IEnumSetting)item.Setting;
        var raw = EnumChoices.Read(setting);
        if (raw.Count is not (2 or 3))
            return false;
        // The row's label measures; it wants the same font and only its size differs.
        var ruler = row.GetComponentInChildren<TMP_Text>();
        float size = ruler.fontSize,
            widest = 0f;
        ruler.fontSize = SettingsWindowLayout.Small;
        foreach (var caption in raw)
            widest = Mathf.Max(
                widest,
                ruler.GetPreferredValues(EnumChoices.Caption(setting, caption, style)).x
            );
        ruler.fontSize = size;
        return SettingsWindowLayout.AsButtons(raw.Count, widest, room);
    }

    protected override void Fill(Vector2 size)
    {
        var setting = (IEnumSetting)Item.Setting;
        var raw = EnumChoices.Read(setting);
        buttons = new (LookButton, CutPlate, TextMeshProUGUI)[raw.Count];
        const float gap = SettingsWindowLayout.StepGap;
        float width = (size.x - (raw.Count - 1) * gap) / raw.Count;
        for (int i = 0; i < buttons.Length; i++)
        {
            int index = i;
            buttons[i] = TextButton(
                transform,
                "Choice " + i,
                Item.Id + "/" + i,
                EnumChoices.Caption(setting, raw[i], Style),
                Style,
                () => Pick(index)
            );
            SettingRow.Put(buttons[i].Plate.rectTransform, i * (width + gap), 0f, width, size.y);
        }
        Listen();
    }

    /// <summary>None is chosen for a value that is no longer among the choices: an unplugged microphone.</summary>
    internal override void Show()
    {
        int value = ((IEnumSetting)Item.Setting).GetValue();
        for (int i = 0; i < buttons.Length; i++)
        {
            var (button, plate, caption) = buttons[i];
            bool chosen = i == value;
            LookKit.Tint(
                button,
                plate,
                chosen ? LookKit.Cream : LookKit.KeyDim,
                chosen ? LookKit.Window : LookKit.Cream,
                caption
            );
            LookKit.Enable(button, !Locked, chosen ? null : caption);
            // On a locked row the value stays readable, also when it moved here from another button.
            if (chosen)
                caption.alpha = 1f;
        }
    }

    private void Pick(int index)
    {
        EnumChoices.TrySet(Item, index, Handler);
        ShowGuarded();
    }
}

/// <summary>More choices, or long ones: the game's own dropdown cell in our colours.</summary>
internal sealed class ListControl : RowControl
{
    private const float CaptionPad = 14f;
    private const float ArrowWidth = 20f;

    // A line of the tallest font the game uses, and what the laser needs.
    private const float ItemHeight = 42f;

    private EnumSettingUI cell;
    private TMP_Dropdown dropdown;
    private Sign arrow;

    // Its captions come from an assembly the plugin does not reference: only the game's cell writes them.
    private bool Localised => Item.Drawn.Choices == null;

    protected override void Fill(Vector2 size)
    {
        var go = Instantiate(SingletonAsset<InputCellMapper>.Instance.EnumSettingCell, transform);
        cell = go.GetComponent<EnumSettingUI>();
        cell.Setup(Item.Setting, Handler);
        dropdown = cell.dropdown;
        // The game's listener writes unchecked.
        dropdown.onValueChanged.RemoveAllListeners();
        dropdown.onValueChanged.AddListener(Pick);
        for (var part = dropdown.transform; part != transform; part = part.parent)
            UIBuild.Stretch((RectTransform)part);
        Recolour();
    }

    /// <summary>Also takes the captions again: the cell writes raw ones after a change of language.</summary>
    internal override void Show()
    {
        var setting = (IEnumSetting)Item.Setting;
        if (Localised)
            cell.RefreshText();
        else
            WriteCaptions(setting);
        dropdown.SetValueWithoutNotify(setting.GetValue());
        LookKit.Enable(dropdown, !Locked, dropdown.captionText);
        LookKit.Enable(dropdown, !Locked, arrow);
    }

    private void WriteCaptions(IEnumSetting setting)
    {
        var options = new List<TMP_Dropdown.OptionData>();
        foreach (var raw in EnumChoices.Read(setting))
            options.Add(new TMP_Dropdown.OptionData(EnumChoices.Caption(setting, raw, Style)));
        dropdown.options = options;
    }

    private void Pick(int index)
    {
        if (Localised)
            PickLocalised(index);
        else
            EnumChoices.TrySet(Item, index, Handler);
        ShowGuarded();
    }

    private void PickLocalised(int index)
    {
        var before = Shown();
        cell.RefreshText();
        if (Shown() == before)
            ((IEnumSetting)Item.Setting).SetValue(index, Handler, fromUI: true);
        else
            Refuse(transform);
    }

    private string Shown() => EnumChoices.Join(dropdown.options.ConvertAll(option => option.text));

    private void Recolour()
    {
        var template = dropdown.template;
        // The game's box, whatever lies behind it, and its arrow give way to ours.
        foreach (var image in cell.GetComponentsInChildren<Image>(true))
            if (!image.transform.IsChildOf(template))
                image.enabled = false;
        var plate = LookKit.Plate(dropdown.transform, "Box", LookKit.KeyDim, Item.Id + "/list");
        plate.raycastTarget = true;
        plate.transform.SetAsFirstSibling();
        UIBuild.Stretch(plate.rectTransform);
        LookKit.Tint(dropdown, plate, LookKit.KeyDim);

        arrow = Sign.Add(dropdown.transform, SignKind.Down, LookKit.Cream);
        var side = arrow.rectTransform;
        side.anchorMin = side.anchorMax = side.pivot = new Vector2(1f, 0.5f);
        side.anchoredPosition = new Vector2(-CaptionPad, 0f);
        side.sizeDelta = new Vector2(ArrowWidth, ArrowWidth);

        var caption = dropdown.captionText;
        Restyle(caption);
        UIBuild.Stretch(caption.rectTransform);
        caption.rectTransform.offsetMin = new Vector2(CaptionPad, 0f);
        caption.rectTransform.offsetMax = new Vector2(-2f * CaptionPad - ArrowWidth, 0f);
        RecolourList(template);
    }

    private void RecolourList(RectTransform template)
    {
        if (template.TryGetComponent<Image>(out var box))
            box.color = LookKit.KeyDim;
        foreach (var bar in template.GetComponentsInChildren<Scrollbar>(true))
        {
            if (bar.TryGetComponent<Image>(out var track))
                track.color = LookKit.BarInside;
            if (bar.targetGraphic != null)
                LookKit.Tint(bar, bar.targetGraphic, LookKit.Yellow);
        }

        var text = dropdown.itemText;
        Restyle(text);
        var item = text.GetComponentInParent<Toggle>(true);
        if (item.targetGraphic != null)
            LookKit.Tint(item, item.targetGraphic, LookKit.KeyDim);
        if (item.graphic != null)
        {
            // The mark of the chosen item: a sign beside the text, or a box behind it.
            var mark = item.graphic.rectTransform;
            item.graphic.color =
                mark.anchorMin.x < mark.anchorMax.x ? LookKit.PadKey : LookKit.Cream;
        }
        // The list takes its row height from this item, and its margins from how the item lies in its parent.
        var line = (RectTransform)item.transform;
        float more = ItemHeight - line.rect.height;
        if (more > 0f)
        {
            Grow((RectTransform)line.parent, more);
            if (Mathf.Approximately(line.anchorMin.y, line.anchorMax.y))
                Grow(line, more);
        }
        // The list on show is a copy of this template, made long after the row.
        template.gameObject.AddComponent<WallMark>();
    }

    private static void Grow(RectTransform rect, float by) => rect.sizeDelta += new Vector2(0f, by);

    private void Restyle(TMP_Text text)
    {
        text.font = Style.Font;
        text.enableAutoSizing = false;
        text.fontSize = SettingsWindowLayout.Small;
        text.fontStyle = FontStyles.Normal;
        text.color = LookKit.Cream;
        text.alignment = TextAlignmentOptions.Left;
        text.margin = Vector4.zero;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.richText = false;
        text.parseCtrlCharacters = false;
    }
}

/// <summary>On the template of a dropdown's list, which is switched off: <c>Start</c> runs only on the copy that opens,
/// after its items were made. The mark for a menu in front of a wall does not survive a copy.</summary>
internal sealed class WallMark : MonoBehaviour
{
    private void Start() => LookKit.FollowWall(transform);
}

/// <summary>A number: big and small step down, a bar, small and big step up, and a box that opens the number
/// pad.</summary>
internal sealed class NumberControl : RowControl
{
    private const float TrackHeight = 36f;
    private const float SignSize = 0.58f;

    private readonly (LookButton Button, Sign Sign, bool Up)[] steps = new (LookButton, Sign, bool)[
        4
    ];
    private BarSlider slider;
    private LookBar bar;
    private LookButton box;
    private CutPlate boxPlate;
    private TextMeshProUGUI number;

    internal NumberScale Scale { get; private set; }

    /// <summary>The value on show.</summary>
    internal float Value { get; private set; }

    internal LookButton Box => box;

    internal TMP_FontAsset Font => Style.Font;

    private FloatSetting Setting => (FloatSetting)Item.Setting;

    protected override void Fill(Vector2 size)
    {
        var setting = Setting;
        Scale = setting is SliderRow row
            ? NumberScale.Plain(
                setting.MinValue,
                setting.MaxValue,
                SettingsRows.IsIntegral(row.Entry.SettingType)
            )
            : NumberScale.Game(setting.MinValue, setting.MaxValue, FactorOf(setting));

        const float gap = SettingsWindowLayout.StepGap,
            big = SettingsWindowLayout.BigStep,
            small = SettingsWindowLayout.SmallStep,
            boxWidth = SettingsWindowLayout.NumberBox;
        float x = 0f;
        AddStep(0, up: false, big: true, ref x, size.y);
        AddStep(1, up: false, big: false, ref x, size.y);
        float track = size.x - 2f * (big + small) - boxWidth - 5f * gap;
        AddBar(new Rect(x, (size.y - TrackHeight) / 2f, track, TrackHeight));
        x += track + gap;
        AddStep(2, up: true, big: false, ref x, size.y);
        AddStep(3, up: true, big: true, ref x, size.y);

        (box, boxPlate, number) = TextButton(
            transform,
            "Number",
            Item.Id + "/number",
            "",
            Style,
            OpenPad
        );
        number.fontSize = SettingsWindowLayout.Number;
        SettingRow.Put(boxPlate.rectTransform, x, 0f, boxWidth, size.y);
        SetPadOpen(false);
        Listen();
    }

    internal override void Show()
    {
        Show(Setting.Value);
        LookKit.Enable(slider, !Locked);
        LookKit.Enable(box, !Locked);
    }

    /// <summary>The number box is yellow while its pad is open; the number stays navy.</summary>
    internal void SetPadOpen(bool open) =>
        LookKit.Tint(box, boxPlate, open ? LookKit.Yellow : LookKit.Cream, LookKit.Window, number);

    /// <summary>Shows <paramref name="value"/> and writes it when it is a new one.</summary>
    internal void Take(float value)
    {
        if (value == Value)
        {
            // A drag inside one step: the slider goes back to the value.
            slider.SetValueWithoutNotify(value);
            return;
        }
        Show(value);
        Setting.SetValue(value, Handler, fromUI: true);
    }

    /// <summary>The one place that sets slider, bar, number and dead ends, always together.</summary>
    private void Show(float value)
    {
        Value = value;
        slider.SetValueWithoutNotify(value);
        bar.Set(Mathf.InverseLerp(Scale.Min, Scale.Max, value));
        number.text = Scale.Text(value);
        bool canDown = !Locked && !Scale.AtMin(value),
            canUp = !Locked && !Scale.AtMax(value);
        var events = EventSystem.current;
        var selected = events != null ? events.currentSelectedGameObject : null;
        foreach (var (button, sign, up) in steps)
        {
            bool on = up ? canUp : canDown;
            // Unity drops the selection of a button that goes off, and a gamepad would lose its place.
            if (!on && !Locked && selected == button.gameObject)
                events.SetSelectedGameObject(slider.gameObject);
            LookKit.Enable(button, on, sign);
        }
    }

    private void Step(bool up, bool big) => Take(Scale.Step(Value, up, big));

    private void OpenPad()
    {
        var pad = GetComponentInParent<NumberPad>();
        if (pad != null)
            pad.Toggle(this);
    }

    private void AddStep(int index, bool up, bool big, ref float x, float height)
    {
        float size = big ? SettingsWindowLayout.BigStep : SettingsWindowLayout.SmallStep;
        var (button, plate) = PlateButton(
            transform,
            (big ? "Big " : "Small ") + (up ? "up" : "down"),
            Item.Id + "/step" + index,
            () => Step(up, big)
        );
        SettingRow.Put(plate.rectTransform, x, (height - size) / 2f, size, size);
        var sign = Sign.Add(plate.transform, up ? SignKind.Plus : SignKind.Minus, LookKit.Cream);
        sign.rectTransform.sizeDelta = new Vector2(size, size) * SignSize;
        LookKit.Tint(button, plate, LookKit.Key, LookKit.Cream, sign);
        steps[index] = (button, sign, up);
        x += size + SettingsWindowLayout.StepGap;
    }

    private void AddBar(Rect place)
    {
        bar = UIBuild.Child<LookBar>(transform, "Bar");
        bar.Seed = CutShape.Seed(Item.Id + "/bar");
        bar.raycastTarget = true;
        SettingRow.Put(bar.rectTransform, place.x, place.y, place.width, place.height);

        // A Slider turns a press into a value through the parent of its fill and ignores it without one. So it gets an
        // unseen fill, whose parent covers just what the yellow fill can reach.
        var area = (RectTransform)new GameObject("Area", typeof(RectTransform)).transform;
        area.SetParent(bar.transform, false);
        UIBuild.Stretch(area);
        area.offsetMin = new Vector2(CutShape.BarInset, 0f);
        area.offsetMax = new Vector2(-CutShape.BarInset, 0f);
        var fill = (RectTransform)new GameObject("Fill", typeof(RectTransform)).transform;
        fill.SetParent(area, false);
        fill.sizeDelta = Vector2.zero;

        slider = bar.gameObject.AddComponent<BarSlider>();
        slider.fillRect = fill;
        slider.minValue = Scale.Min;
        slider.maxValue = Scale.Max;
        slider.Stepped = Step;
        slider.onValueChanged.AddListener(value => Take(Scale.Snap(value)));
        // White times the disabled colour dims the frame and the fill as one.
        LookKit.Tint(slider, bar, Color.white);
    }

    private static float FactorOf(FloatSetting setting)
    {
        try
        {
            return DisplayFactor(setting);
        }
        catch (Exception e) when (e is MissingMethodException or TypeLoadException)
        {
            // A game before 3.1.0 has no display types: plain numbers.
            return 1f;
        }
    }

    /// <summary>What <c>FloatSettingUI.GetFormattedString</c> multiplies by. Never inlined: a missing method throws where
    /// the method that calls it is compiled, which must be inside the caller's try.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float DisplayFactor(FloatSetting setting) =>
        setting.GetDisplayType() switch
        {
            FloatSetting.DisplayType.Percentage => 100f,
            FloatSetting.DisplayType.HalfPercentage => 50f,
            _ => 1f,
        };
}

/// <summary>A slider that a gamepad moves by the row's own steps: left and right take the small one, and the big one
/// from the sixth move on when the direction is held. Unity's own takes a tenth of the range, which skips values, and
/// never lets the focus out sideways to the step buttons.</summary>
internal sealed class BarSlider : Slider
{
    private const float RunGap = 0.25f;
    private const int SmallMoves = 5;

    private MoveDirection last = MoveDirection.None;
    private float lastAt;
    private int run;

    /// <summary>Up or down, and whether by the big step.</summary>
    internal Action<bool, bool> Stepped;

    public override void OnMove(AxisEventData eventData)
    {
        var way = eventData.moveDir;
        if (
            !IsActive()
            || !IsInteractable()
            || way is not (MoveDirection.Left or MoveDirection.Right)
        )
        {
            base.OnMove(eventData);
            return;
        }
        float now = Time.unscaledTime;
        run = way == last && now - lastAt < RunGap ? run + 1 : 1;
        last = way;
        lastAt = now;
        Stepped(way == MoveDirection.Right, run > SmallMoves);
    }
}

/// <summary>Text the config can parse. Each keystroke is written; what does not parse yet waits.</summary>
internal sealed class TextControl : RowControl
{
    private TMP_InputField field;

    private TextRow Row => (TextRow)Item.Setting;

    protected override void Fill(Vector2 size)
    {
        field = LookKit.Input(transform, "Text", Style.Font, Item.Drawn.Label, Item.Id + "/text");
        UIBuild.Stretch((RectTransform)field.transform);
        field.onValueChanged.AddListener(text => Row.SetValue(text, Handler));
        field.onEndEdit.AddListener(_ => EndEdit());
        Listen();
    }

    /// <summary>Leaves alone what the player is typing.</summary>
    internal override void Show()
    {
        if (!field.isFocused)
            field.SetTextWithoutNotify(Row.Value);
        LookKit.Enable(field, !Locked);
    }

    /// <summary>Text that did not parse, or a change from elsewhere meanwhile: the box shows what is saved.</summary>
    private void EndEdit()
    {
        Row.Refresh();
        field.SetTextWithoutNotify(Row.Value);
    }
}

/// <summary>The button of a <see cref="GuideRow"/>.</summary>
internal sealed class ActionControl : RowControl
{
    protected override void Fill(Vector2 size) =>
        Action(
            Item.Drawn.Button,
            Item.Drawn.Back,
            size,
            () => GuideRows.Click((GuideRow)Item.Setting)
        );

    internal override void Show()
    {
        // The caption and colour are part of the row's face: a new one rebuilds the row.
    }
}

/// <summary>Any other kind of setting, from another mod: its own cell, as the game shows it.</summary>
internal sealed class OwnCell : RowControl
{
    protected override void Fill(Vector2 size)
    {
        var prefab = Item.Setting.GetSettingUICell();
        // The game's mapper has cells for choices and numbers only.
        if (prefab == null)
            throw new InvalidOperationException("the game has no control for this kind of setting");
        var cell = Instantiate(prefab, transform).GetComponent<SettingInputUICell>();
        cell.disable = Locked;
        cell.Setup(Item.Setting, Handler);
        if (!Locked)
            return;
        foreach (var part in cell.GetComponentsInChildren<Selectable>(true))
            LookKit.Enable(part, false);
    }

    internal override void Show()
    {
        // The cell listens to its setting by itself.
    }
}

internal enum SignKind
{
    Minus,
    Plus,
    PlusMinus,

    /// <summary>A dropdown's arrow.</summary>
    Down,

    /// <summary>Takes the last digit back.</summary>
    Delete,
}

/// <summary>The signs the game has no sprite for, drawn with a brush of one width: every font has another minus.</summary>
internal sealed class Sign : MaskableGraphic
{
    // Strokes on a 20 x 20 field, y up, that fill the rect.
    private const float Field = 20f;
    private const float Brush = 4f;
    private const float Rim = 1f;

    private static readonly System.Numerics.Vector2[] Quad = new System.Numerics.Vector2[
        CutShape.MaxPoints
    ];
    private static readonly Vector4[] Minus = { new(3f, 10f, 17f, 10f) };

    // In three parts that do not overlap: a dimmed sign would show the crossing.
    private static readonly Vector4[] Plus =
    {
        new(3f, 10f, 17f, 10f),
        new(10f, 3f, 10f, 8f),
        new(10f, 12f, 10f, 17f),
    };
    private static readonly Vector4[] PlusMinus =
    {
        new(4f, 13f, 16f, 13f),
        new(10f, 7f, 10f, 11f),
        new(10f, 15f, 10f, 19f),
        new(4f, 2f, 16f, 2f),
    };
    private static readonly Vector4[] Down = { new(2f, 14f, 10f, 6f), new(10f, 6f, 18f, 14f) };
    private static readonly Vector4[] Delete =
    {
        new(1f, 10f, 9f, 17f),
        new(1f, 10f, 9f, 3f),
        new(3f, 10f, 19f, 10f),
    };

    private SignKind kind;

    /// <summary>In the middle of <paramref name="parent"/>, for the caller to size.</summary>
    internal static Sign Add(Transform parent, SignKind kind, Color color)
    {
        var sign = UIBuild.Child<Sign>(parent, "Sign");
        sign.color = color;
        sign.kind = kind;
        return sign;
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        var rect = rectTransform.rect;
        float scale = Mathf.Min(rect.width, rect.height) / Field;
        var strokes = kind switch
        {
            SignKind.Plus => Plus,
            SignKind.PlusMinus => PlusMinus,
            SignKind.Down => Down,
            SignKind.Delete => Delete,
            _ => Minus,
        };
        var origin = rect.center - scale * Field / 2f * Vector2.one;
        foreach (var stroke in strokes)
        {
            var from = new System.Numerics.Vector2(stroke.x, stroke.y) * scale;
            var to = new System.Numerics.Vector2(stroke.z, stroke.w) * scale;
            var along = System.Numerics.Vector2.Normalize(to - from);
            var side = new System.Numerics.Vector2(-along.Y, along.X) * (Brush * scale / 2f);
            // Counter-clockwise, as the rim expects.
            Quad[0] = from - side;
            Quad[1] = to - side;
            Quad[2] = to + side;
            Quad[3] = from + side;
            var middle = (from + to) / 2f;
            CutPlate.Fill(vh, Quad, 4, new Vector2(middle.X, middle.Y), origin, color, Rim);
        }
    }
}
