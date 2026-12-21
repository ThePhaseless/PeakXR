using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using PeakXR.Core;
using Unity.Mathematics;
using UnityEngine;
using Zorro.Core;
using Zorro.Settings;
using Zorro.Settings.DebugUI;
using SliderCellUI = Zorro.Settings.UI.FloatSettingUI; // Zorro.Settings.DebugUI (imported above) has its own FloatSettingUI.

namespace PeakXR.UI.Settings;

/// <summary>A generated settings row backed by a BepInEx config entry.</summary>
internal interface IConfigRow
{
    /// <summary>The entry changed outside the row (another row, a feature, the file): update the UI.</summary>
    void Refresh();

    /// <summary>The entry the row edits.</summary>
    ConfigEntryBase Entry { get; }
}

/// <summary>
/// Writes config entries from the settings UI without saving the file on every slider tick; the
/// file is saved once the value has been still for a moment (see <see cref="Tick"/>).
/// </summary>
internal static class ConfigWriter
{
    private const float SaveDelay = 0.5f;
    private static ConfigFile dirty;
    private static float changedAt;

    /// <summary>The entry a row is writing, null otherwise: that row's own change does not echo back into it (a
    /// dragged slider would snap), while every other open row still follows (a preset's writes).</summary>
    public static ConfigEntryBase Writing { get; private set; }

    public static void Set(ConfigEntryBase entry, object value)
    {
        var file = entry.ConfigFile;
        var save = file.SaveOnConfigSet;
        file.SaveOnConfigSet = false;
        Writing = entry;
        try
        {
            entry.BoxedValue = value;
        }
        finally
        {
            Writing = null;
            file.SaveOnConfigSet = save;
        }
        dirty = file;
        changedAt = Time.unscaledTime;
        SettingPreviews.Changed(entry);
    }

    public static void Tick(bool force)
    {
        if (dirty == null || (!force && Time.unscaledTime - changedAt < SaveDelay))
            return;
        dirty.Save();
        dirty = null;
    }
}

/// <summary>bool, enum or a list of acceptable values: the game's dropdown cell.</summary>
internal sealed class ChoiceRow
    : Setting,
        IEnumSetting,
        ICustomLocalizedEnumSetting,
        IExposedSetting,
        IConfigRow
{
    private readonly ConfigEntryBase entry;
    private readonly object[] values;
    private readonly List<string> labels;
    private readonly string nameKey;
    private readonly IReadOnlyList<SettingStep> steps;
    private int heldIndex = -1;
    private Func<string> holdCaption;

    /// <param name="steps">The catalog's named choices (<see cref="SettingCatalog"/>): the shown choice is the step
    /// nearest the value, so a hand-typed value between two steps still shows one.</param>
    public ChoiceRow(
        ConfigEntryBase entry,
        string nameKey,
        object[] values,
        List<string> labels,
        IReadOnlyList<SettingStep> steps = null
    )
    {
        this.entry = entry;
        this.nameKey = nameKey;
        this.values = values;
        this.labels = labels;
        this.steps = steps;
    }

    public override void Load(ISettingsSaveLoad loader) { }

    public override void Save(ISettingsSaveLoad saver)
    {
        // The row's BepInEx config entry is the store (ApplyValue writes it), not the game's settings file.
    }

    public override void ApplyValue() { }

    public override SettingUI GetDebugUI(ISettingHandler settingHandler) => null;

    public override GameObject GetSettingUICell() =>
        SingletonAsset<InputCellMapper>.Instance.EnumSettingCell;

    public List<string> GetUnlocalizedChoices() => labels;

    /// <summary>While held, the held choice reads the hold's caption; allocates only when the cell asks (its setup
    /// and <see cref="ShowHold"/>).</summary>
    public List<string> GetCustomLocalizedChoices()
    {
        var caption = HoldCaption;
        if (caption == null)
            return labels;
        var shown = new List<string>(labels);
        shown[heldIndex] = caption;
        return shown;
    }

    public void RegisterCustomLocalized(Action action) { }

    public void DeregisterCustomLocalized(Action action) { }

    public int GetValue()
    {
        if (Held)
            return heldIndex;
        var current = entry.BoxedValue;
        if (steps != null)
            return SettingCatalog.NearestStep(
                steps,
                Convert.ToDouble(current, CultureInfo.InvariantCulture)
            );
        for (int i = 0; i < values.Length; i++)
            if (Equals(values[i], current))
                return i;
        return 0;
    }

    public void SetValue(int v, ISettingHandler settingHandler, bool fromUI)
    {
        if (v < 0 || v >= values.Length)
            return;
        ConfigWriter.Set(entry, values[v]);
        if (!fromUI)
            OnSettingChangedExternal();
        OnSettingChanged();
    }

    public string GetDisplayName() => nameKey;

    public string GetCategory() => VRTab.CategoryName;

    public void Refresh() => OnSettingChangedExternal();

    public ConfigEntryBase Entry => entry;

    /// <summary>Shows <paramref name="value"/> (in the entry's own type) read-only while <paramref name="caption"/>
    /// returns text, the way the game shows a setting it cannot change right now (see <see cref="ShowHold"/>).</summary>
    public void HoldAt(object value, Func<string> caption)
    {
        heldIndex = Array.FindIndex(values, v => Equals(v, value));
        holdCaption = caption;
    }

    private string HoldCaption => heldIndex >= 0 ? holdCaption?.Invoke() : null;

    /// <summary>The hold applies now; the saved value is kept and shows again when it ends.</summary>
    public bool Held => HoldCaption != null;

    /// <summary>The hold state last drawn on a cell by <see cref="ShowHold"/>.</summary>
    internal bool ShownHeld { get; private set; }

    /// <summary>
    /// Draws the hold on <paramref name="cell"/> in place: the game's own disabled dropdown, as SharedSettingsMenu
    /// shows a setting it cannot change now (A/SharedSettingsMenu.cs:59-62, EnumSettingUI.cs:52-55). RefreshText
    /// asks this row for its choices again and sets the options, which redraws the caption (EnumSettingUI.cs:85-99).
    /// A dropdown that is not interactable opens no list, so <see cref="SetValue"/> needs no guard.
    /// </summary>
    public void ShowHold(SettingsUICell cell)
    {
        if (heldIndex < 0)
            return;
        var ui = cell.GetComponentInChildren<Zorro.Settings.UI.EnumSettingUI>(true);
        var dropdown = ui != null ? ui.dropdown : null;
        if (dropdown == null)
            return;
        bool held = Held;
        ui.RefreshText();
        dropdown.SetValueWithoutNotify(GetValue());
        dropdown.interactable = !held;
        ShownHeld = held;
    }
}

/// <summary>Number with an acceptable range: the game's slider cell. Integers snap to whole values.</summary>
internal sealed class SliderRow : FloatSetting, IExposedSetting, IConfigRow
{
    private readonly ConfigEntryBase entry;
    private readonly string nameKey;
    private readonly bool integral;
    private readonly float min,
        max;

    public SliderRow(ConfigEntryBase entry, string nameKey, float min, float max)
    {
        this.entry = entry;
        this.nameKey = nameKey;
        this.min = min;
        this.max = max;
        integral = SettingsRows.IsIntegral(entry.SettingType);
        MinValue = min;
        MaxValue = max;
        Value = Read();
    }

    private float Read() => Convert.ToSingle(entry.BoxedValue, CultureInfo.InvariantCulture);

    public override void Load(ISettingsSaveLoad loader) => Value = Read();

    public override void Save(ISettingsSaveLoad saver)
    {
        // The row's BepInEx config entry is the store (ApplyValue writes it), not the game's settings file.
    }

    public override void ApplyValue()
    {
        double value = integral ? Math.Round(Value) : Value;
        ConfigWriter.Set(
            entry,
            Convert.ChangeType(value, entry.SettingType, CultureInfo.InvariantCulture)
        );
    }

    protected override float GetDefaultValue() =>
        Convert.ToSingle(entry.DefaultValue, CultureInfo.InvariantCulture);

    protected override float2 GetMinMaxValue() => new(min, max);

    public override float Clamp(float value)
    {
        value = Mathf.Clamp(value, min, max);
        return integral ? Mathf.Round(value) : value;
    }

    public override string Expose(float result) => SettingsRows.Format(result, integral, min, max);

    public string GetDisplayName() => nameKey;

    public string GetCategory() => VRTab.CategoryName;

    public void Refresh()
    {
        Value = Read();
        OnSettingChangedExternal();
    }

    public ConfigEntryBase Entry => entry;
}

/// <summary>
/// Since 3.1.0 the game's slider cell writes its text through FloatSettingUI.GetFormattedString
/// (Zorro.Settings.UI, FloatSettingUI.cs:78-89, private; called at :25, :47, :55, :65, :74) instead of
/// FloatSetting.Expose, rounding every value to a whole number. A PeakXR row keeps its own format. Absent before
/// 3.1.0, where Expose still runs: Prepare skips it so ui.settings still installs there.
/// </summary>
[HarmonyPatch]
internal static class SliderTextPatch
{
    /// <summary>The patched method, or null on a game without it (read by UISettingsFeature's install log).</summary>
    internal static MethodBase Target;

    private static bool Prepare()
    {
        Target = AccessTools.Method(typeof(SliderCellUI), "GetFormattedString", [typeof(float)]);
        return Target != null;
    }

    private static MethodBase TargetMethod() => Target;

    private static void Postfix(float value, Setting ____listeningSetting, ref string __result)
    {
        if (____listeningSetting is SliderRow row)
            __result = row.Expose(value);
    }
}

/// <summary>Anything else the config can parse from text: the game's text field cell.</summary>
internal sealed class TextRow : StringSetting, IExposedSetting, IConfigRow
{
    private readonly ConfigEntryBase entry;
    private readonly string nameKey;

    public TextRow(ConfigEntryBase entry, string nameKey)
    {
        this.entry = entry;
        this.nameKey = nameKey;
        Value = Read();
    }

    private string Read() => TomlTypeConverter.ConvertToString(entry.BoxedValue, entry.SettingType);

    public override void Load(ISettingsSaveLoad loader) => Value = Read();

    public override void Save(ISettingsSaveLoad saver)
    {
        // The row's BepInEx config entry is the store (ApplyValue writes it), not the game's settings file.
    }

    /// <summary>Applied per keystroke; text that does not parse yet is ignored until it does.</summary>
    public override void ApplyValue()
    {
        object parsed;
        try
        {
            parsed = TomlTypeConverter.ConvertToValue(Value, entry.SettingType);
        }
        catch (FormatException)
        {
            return;
        }
        catch (ArgumentException)
        {
            return;
        }
        ConfigWriter.Set(entry, parsed);
    }

    protected override string GetDefaultValue() =>
        TomlTypeConverter.ConvertToString(entry.DefaultValue, entry.SettingType);

    public string GetDisplayName() => nameKey;

    public string GetCategory() => VRTab.CategoryName;

    public void Refresh() => Value = Read();

    public ConfigEntryBase Entry => entry;

    /// <summary>
    /// The game exposes no text setting, so its build may ship without a text cell; then the value shows read-only.
    /// shortcut: no VR text editing for these rows, upgrade by wiring the VR keyboard to a custom cell.
    /// </summary>
    public override GameObject GetSettingUICell()
    {
        var cell = SingletonAsset<InputCellMapper>.Instance.StringSettingCell;
        return cell != null ? cell : InfoCell.Template;
    }
}

/// <summary>Read-only row: a section header or a compatibility line.</summary>
internal sealed class InfoRow : Setting, IExposedSetting
{
    public readonly string NameKey;
    public readonly string Text;
    public readonly Color Color;
    public readonly bool IsHeader;

    public InfoRow(string nameKey, string text, Color color, bool isHeader)
    {
        NameKey = nameKey;
        Text = text;
        Color = color;
        IsHeader = isHeader;
    }

    public override void Load(ISettingsSaveLoad loader) { }

    public override void Save(ISettingsSaveLoad saver)
    {
        // Nothing to save: an info row only shows text.
    }

    public override void ApplyValue() { }

    public override SettingUI GetDebugUI(ISettingHandler settingHandler) => null;

    public override GameObject GetSettingUICell() => InfoCell.Template;

    public string GetDisplayName() => NameKey;

    public string GetCategory() => VRTab.CategoryName;
}

/// <summary>
/// The game's dropdown cell draws grey text on a cream box, about 1.7:1. On our <see cref="ChoiceRow"/> cells only,
/// the caption and the open list's item text turn black or white, whichever reaches 4.5:1 on its own box
/// (<see cref="Contrast.TextFor"/>). The list is cloned from this cell's template each time it opens, so the
/// template's item text is the one to change. Boxes are read as their tint times the normal state colour (the
/// sprites are plain white).
/// </summary>
internal static class DropdownContrast
{
    public static void Apply(SettingsUICell cell)
    {
        var ui = cell.GetComponentInChildren<Zorro.Settings.UI.EnumSettingUI>(true);
        var dropdown = ui != null ? ui.dropdown : null;
        if (dropdown == null)
            return;
        if (dropdown.captionText != null && dropdown.targetGraphic != null)
            Fit(dropdown.captionText, dropdown.targetGraphic.color * dropdown.colors.normalColor);
        if (dropdown.itemText == null)
            return;
        var item = dropdown.itemText.GetComponentInParent<UnityEngine.UI.Toggle>(true);
        if (item != null && item.targetGraphic != null)
            Fit(dropdown.itemText, item.targetGraphic.color * item.colors.normalColor);
        else if (
            dropdown.template != null
            && dropdown.template.TryGetComponent<UnityEngine.UI.Image>(out var list)
        )
            Fit(dropdown.itemText, list.color);
    }

    private static void Fit(TMPro.TMP_Text text, Color box)
    {
        var c = Contrast.TextFor(new System.Numerics.Vector3(box.r, box.g, box.b));
        text.color = new Color(c.X, c.Y, c.Z, text.color.a);
    }
}
