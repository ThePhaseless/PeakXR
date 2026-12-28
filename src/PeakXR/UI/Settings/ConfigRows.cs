using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using PeakXR.Core;
using Unity.Mathematics;
using UnityEngine;
using Zorro.Settings;
using Zorro.Settings.DebugUI;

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

/// <summary>bool, enum or a list of acceptable values: buttons or a dropdown.</summary>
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

    /// <param name="labels">The captions; null for an on/off row. Those words are the game's own, so they are read each
    /// time they are asked for: the row lives as long as the launch and the language can change.</param>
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

    /// <summary>Never asked for: <see cref="RowControl"/> draws the row.</summary>
    public override GameObject GetSettingUICell() => null;

    public List<string> GetUnlocalizedChoices() => labels ?? VRTab.OnOffCaptions();

    public List<string> GetCustomLocalizedChoices() => GetUnlocalizedChoices();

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
    /// returns text, the red line on the locked row.</summary>
    public void HoldAt(object value, Func<string> caption)
    {
        heldIndex = Array.FindIndex(values, v => Equals(v, value));
        holdCaption = caption;
    }

    /// <summary>Why the choice is held now; null when it is not.</summary>
    internal string HoldCaption => heldIndex >= 0 ? holdCaption?.Invoke() : null;

    /// <summary>The hold applies now; the saved value is kept and shows again when it ends.</summary>
    public bool Held => HoldCaption != null;
}

/// <summary>Number with an acceptable range: a bar with steps. Integers snap to whole values.</summary>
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

/// <summary>Anything else the config can parse from text: a text box.</summary>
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

    public void Refresh()
    {
        Value = Read();
        OnSettingChangedExternal();
    }

    public ConfigEntryBase Entry => entry;

    public override GameObject GetSettingUICell() => null;
}

/// <summary>Read-only row: a line of the compatibility report.</summary>
internal sealed class InfoRow : Setting, IExposedSetting
{
    public readonly string NameKey;
    public readonly string Text;
    public readonly Color Color;

    public InfoRow(string nameKey, string text, Color color)
    {
        NameKey = nameKey;
        Text = text;
        Color = color;
    }

    public override void Load(ISettingsSaveLoad loader) { }

    public override void Save(ISettingsSaveLoad saver)
    {
        // Nothing to save: an info row only shows text.
    }

    public override void ApplyValue() { }

    public override SettingUI GetDebugUI(ISettingHandler settingHandler) => null;

    public override GameObject GetSettingUICell() => null;

    public string GetDisplayName() => NameKey;

    public string GetCategory() => VRTab.CategoryName;
}
