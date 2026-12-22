using System.Collections.Generic;
using BepInEx.Configuration;
using PeakXR.Core;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.UI.Settings;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.EventSystems;
using Zorro.Core;
using Zorro.Settings;

namespace PeakXR.UI.Guide;

internal enum GuideAction : byte
{
    /// <summary>Play the row's demo beside the panel.</summary>
    Demo,

    /// <summary>Open the comfort-first view, or stop a running practice.</summary>
    Practice,

    /// <summary>Comfort chosen: start the practice (START above the comfort-first view's rows).</summary>
    Begin,

    /// <summary>Leave the comfort-first view without practising ("Not now").</summary>
    Back,

    /// <summary>A button beside a setting (<see cref="VRTab.AddButtonAfter"/>): runs <see cref="GuideRow.Run"/>.</summary>
    Run,
}

/// <summary>A button row of the VR Guide section; the game's own button cell when this build has one.</summary>
internal sealed class GuideRow : ButtonSetting, IExposedSetting
{
    public readonly GuideAction Action;
    public readonly GuideTopic Topic;
    private readonly string nameKey;
    private readonly string buttonText;

    /// <summary>The spawned row, for placing the demo and the refusal cue; null until shown.</summary>
    public SettingsUICell Cell;

    /// <summary><see cref="GuideAction.Run"/>: what the button does, given the row's spot and the clicking hand.</summary>
    public System.Action<Vector3, bool> Run;

    /// <summary>Frame of the last click, so a click is never handled twice.</summary>
    public int ClickFrame = -1;

    /// <summary>The navigation button showing this row, when it has no <see cref="Cell"/>.</summary>
    public Transform Spot;

    /// <summary>Shown in the description strip while the laser is on the row; null for none.</summary>
    public string Hint;

    public GuideRow(GuideAction action, GuideTopic topic, string nameKey, string buttonText)
    {
        Action = action;
        Topic = topic;
        this.nameKey = nameKey;
        this.buttonText = buttonText;
    }

    /// <summary>Leads back or stops (Back, Stop): its button keeps the game's red Back look.</summary>
    public bool IsBack =>
        Action == GuideAction.Back || (Action == GuideAction.Practice && PracticeRun.Running);

    public override void OnClicked(ISettingHandler settingHandler) => GuideRows.Click(this);

    public override string GetButtonText() => buttonText;

    /// <summary>The game ships no button setting and its build has no button cell (InputCellMapper asset): then the
    /// info cell clones the settings page's Back button for it (<see cref="InfoCell"/>). Without one, the row shows
    /// the text and a click anywhere on it (<see cref="GuideRowHover"/>) does the same.</summary>
    public override GameObject GetSettingUICell()
    {
        var cell = SingletonAsset<InputCellMapper>.Instance.ButtonSettingCell;
        return cell != null ? cell : InfoCell.Template;
    }

    public string GetDisplayName() => nameKey;

    public string GetCategory() => VRTab.CategoryName;
}

/// <summary>Laser rest plays a demo row or shows the row's hint, as gamepad focus does; a click on a row without a button
/// acts like one.</summary>
internal sealed class GuideRowHover
    : MonoBehaviour,
        IPointerEnterHandler,
        IPointerExitHandler,
        IPointerClickHandler,
        ISelectHandler,
        IDeselectHandler
{
    public GuideRow Row;

    /// <summary>A row without a button in its cell (the info-cell fallback).</summary>
    public bool ClicksRow;

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (Row.Action == GuideAction.Demo && GuideStage.Instance != null)
            GuideStage.Instance.Hover(Row, true);
        ShowHint(true);
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (GuideStage.Instance != null)
            GuideStage.Instance.Hover(Row, false);
        ShowHint(false);
    }

    // Only a gamepad: a laser press selects its button too, and the hint must go when the laser leaves.
    public void OnSelect(BaseEventData eventData)
    {
        if (SettingsNavButtons.GamepadFocus)
            ShowHint(true);
    }

    public void OnDeselect(BaseEventData eventData)
    {
        if (SettingsNavButtons.GamepadFocus)
            ShowHint(false);
    }

    private void ShowHint(bool on)
    {
        if (Row.Hint != null && PreviewStage.Instance != null)
            PreviewStage.Instance.Hint(on ? Row.Hint : null);
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (ClicksRow)
            GuideRows.Click(Row);
    }
}

/// <summary>
/// The guide's rows of the VR tab (VR only; flat play keeps the tab as it was): the Practice page (a Practice
/// row and one row per mechanic) and the comfort-first view the practice starts with.
/// </summary>
internal static class GuideRows
{
    /// <summary>Loops a clicked or rested-on demo plays for.</summary>
    public const int DemoLoops = 2;

    private static readonly string[] ComfortKeys = { "TurnMode", "VignetteStrength", "SeatedMode" };

    /// <summary>The tab shows only the comfort choices under a START button before a practice.</summary>
    public static bool ComfortFirst;

    /// <summary>The settings menu the VR tab was last filled into.</summary>
    public static SharedSettingsMenu Menu;

    public static bool Shown => VRSession.Active && GuideStage.Instance != null;

    /// <summary>The Practice page: Practice, then every demo.</summary>
    public static void AppendAll(List<Setting> rows)
    {
        rows.Add(PracticeRow());
        rows.Add(Header("PEAKXR_SECTION_DEMOS", "Demos"));
        for (int i = 0; i < (int)GuideTopic.Count; i++)
            rows.Add(DemoRow((GuideTopic)i));
    }

    private static GuideRow PracticeRow() =>
        new(
            GuideAction.Practice,
            GuideTopic.Count,
            Loc.Set("PEAKXR_GUIDE_PRACTICE", "Practice"),
            PracticeRun.Running ? "Stop" : "Start"
        );

    private static GuideRow DemoRow(GuideTopic topic) =>
        new(
            GuideAction.Demo,
            topic,
            Loc.Set("PEAKXR_GUIDE_" + topic, GuideTable.Get(topic).Name),
            "Play"
        );

    /// <summary>The comfort choices with their usual previews, then "Not now". Start sits above the rows
    /// (<see cref="VRTab.EndRow"/>), so it stays in view.</summary>
    public static List<Setting> Comfort(System.Func<ConfigEntryBase, Setting> rowFor)
    {
        Plugin.Log.LogDebug("[ui.guide] VR tab: comfort-first practice view");
        var rows = new List<Setting>();
        foreach (var key in ComfortKeys)
        {
            var def = new ConfigDefinition("Comfort", key);
            if (Plugin.Settings.ContainsKey(def) && rowFor(Plugin.Settings[def]) is { } row)
                rows.Add(row);
            else
                Plugin.Log.LogWarning($"[ui.guide] no Comfort.{key} row for the practice");
        }
        rows.Add(
            new GuideRow(
                GuideAction.Back,
                GuideTopic.Count,
                Loc.Set("PEAKXR_GUIDE_BACK", "Not now"),
                "Back"
            )
        );
        return rows;
    }

    private static InfoRow Header(string key, string title) =>
        new(Loc.Set(key, title.ToUpperInvariant()), null, Color.white, true);

    /// <summary>A guide row was spawned into <paramref name="cell"/>.</summary>
    public static void Spawned(GuideRow row, SettingsUICell cell)
    {
        row.Cell = cell;
        var hover = cell.gameObject.AddComponent<GuideRowHover>();
        hover.Row = row;
        hover.ClicksRow = cell.GetComponentInChildren<UnityEngine.UI.Button>(true) == null;
    }

    public static void Click(GuideRow row)
    {
        // One click is one action, however many handlers the event reaches in a frame.
        if (row.ClickFrame == Time.frameCount)
            return;
        row.ClickFrame = Time.frameCount;
        Plugin.Log.LogDebug($"[ui.guide] row clicked: {row.Action} {row.Topic}");
        switch (row.Action)
        {
            case GuideAction.Demo:
                if (GuideStage.Instance != null)
                    GuideStage.Instance.Play(row, DemoLoops);
                break;
            case GuideAction.Practice:
                if (PracticeRun.Running)
                {
                    PracticeRun.Current.Stop();
                    Rebuild();
                }
                else if (PracticeRun.Entry() == PracticeEntry.Refused)
                    Refuse(row);
                else
                {
                    ComfortFirst = true;
                    Rebuild();
                }
                break;
            case GuideAction.Begin:
                var entry = PracticeRun.Entry();
                if (entry == PracticeEntry.Refused || !PracticeRun.Begin(entry))
                {
                    Refuse(row);
                    break;
                }
                ComfortFirst = false;
                if (entry == PracticeEntry.InPlace)
                    Rebuild();
                break;
            case GuideAction.Back:
                ComfortFirst = false;
                Rebuild();
                break;
            case GuideAction.Run:
                row.Run?.Invoke(RowSpot(row), VRInput.Left.Trigger > VRInput.Right.Trigger);
                break;
        }
    }

    /// <summary>Re-fills the VR tab after a change of view.</summary>
    public static void Rebuild()
    {
        if (Menu != null && Menu.isActiveAndEnabled)
            Menu.ShowSettings(VRTab.Category);
    }

    /// <summary>Where a cue about <paramref name="row"/> plays: the row or its button, else the head.</summary>
    private static Vector3 RowSpot(GuideRow row) =>
        row.Cell != null ? row.Cell.transform.position
        : row.Spot != null ? row.Spot.position
        : VRRig.Instance != null && VRRig.Instance.Head != null ? VRRig.Instance.Head.position
        : Vector3.zero;

    /// <summary>
    /// Practice cannot start here (online, in a run, loading): the refusal cue at the row, never a silent click.
    /// With action hints off, the falling note and a tick still play.
    /// </summary>
    public static void Refuse(GuideRow row)
    {
        var at = RowSpot(row);
        bool left = VRInput.Left.Trigger > VRInput.Right.Trigger;
        Plugin.Log.LogInfo(
            "[ui.guide] practice refused: it runs offline, from the title or the solo airport"
        );
        if (!Affordance.Deny(left, at, DenyReason.NotHere))
        {
            CueAudio.Play(CueSound.Refused, at, 1f);
            UIHaptics.Play(left, HapticVocabulary.Tick);
        }
    }
}
