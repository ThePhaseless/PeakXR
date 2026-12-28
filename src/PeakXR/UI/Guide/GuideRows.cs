using System.Collections.Generic;
using BepInEx.Configuration;
using PeakXR.Core;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.UI.Settings;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.EventSystems;
using Zorro.Settings;

namespace PeakXR.UI.Guide;

internal enum GuideAction : byte
{
    /// <summary>Play the row's demo beside the panel.</summary>
    Demo,

    /// <summary>Open the comfort-first view, or stop a running practice.</summary>
    Practice,

    /// <summary>Comfort chosen: start the practice (Start over the comfort-first view's rows).</summary>
    Begin,

    /// <summary>Leave the comfort-first view without practising ("Not now").</summary>
    Back,

    /// <summary>A button beside a setting (<see cref="VRTab.AddButtonAfter"/>): runs <see cref="GuideRow.Run"/>.</summary>
    Run,
}

/// <summary>A row with a button: the VR Guide's, or one beside a setting. Also the settings window's action.</summary>
internal sealed class GuideRow : ButtonSetting, IExposedSetting
{
    public readonly GuideAction Action;
    public readonly GuideTopic Topic;
    private readonly string nameKey;
    private readonly string buttonText;

    /// <summary>The row on show, for placing the demo and the refusal cue; null until built.</summary>
    public RectTransform Cell;

    /// <summary><see cref="GuideAction.Run"/>: what the button does, given the row's spot and the clicking hand.</summary>
    public System.Action<Vector3, bool> Run;

    /// <summary>Frame of the last click, so a click is never handled twice.</summary>
    public int ClickFrame = -1;

    /// <summary>The window's action button, for a row that has no <see cref="Cell"/>.</summary>
    public Transform Spot;

    public GuideRow(GuideAction action, GuideTopic topic, string nameKey, string buttonText)
    {
        Action = action;
        Topic = topic;
        this.nameKey = nameKey;
        this.buttonText = buttonText;
    }

    /// <summary>Leads back or stops (Back, Stop): its button is red.</summary>
    public bool IsBack =>
        Action == GuideAction.Back || (Action == GuideAction.Practice && PracticeRun.Running);

    public override void OnClicked(ISettingHandler settingHandler) => GuideRows.Click(this);

    public override string GetButtonText() => buttonText;

    /// <summary>Never asked for: <see cref="RowControl"/> draws the row.</summary>
    public override GameObject GetSettingUICell() => null;

    public string GetDisplayName() => nameKey;

    public string GetCategory() => VRTab.CategoryName;
}

/// <summary>A laser that rests on a demo's row plays the demo.</summary>
internal sealed class GuideRowHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public GuideRow Row { get; private set; }

    /// <summary>The row's object of this fill. A rest counted for the last one ends.</summary>
    public void Follow(GuideRow row)
    {
        if (Row != null && Row != row)
            Leave();
        Row = row;
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (Row.Action == GuideAction.Demo && GuideStage.Instance != null)
            GuideStage.Instance.Hover(Row, true);
    }

    public void OnPointerExit(PointerEventData eventData) => Leave();

    // A row scrolled out of view is switched off under the laser, and an inactive object gets no exit event.
    private void OnDisable() => Leave();

    private void Leave()
    {
        if (GuideStage.Instance != null)
            GuideStage.Instance.Hover(Row, false);
    }
}

/// <summary>
/// The guide's rows in the settings' Help (VR only): Practice and one demo per mechanic, and the comfort-first view the practice starts with.
/// </summary>
internal static class GuideRows
{
    /// <summary>Loops a clicked or rested-on demo plays for.</summary>
    public const int DemoLoops = 2;

    private static readonly string[] ComfortKeys = { "TurnMode", "VignetteStrength", "SeatedMode" };

    /// <summary>The settings show only the comfort choices, with a Start button, before a practice.</summary>
    public static bool ComfortFirst
    {
        get => VRTab.Place.Practising;
        set => VRTab.Place.Practising = value;
    }

    /// <summary>The menu whose settings window was filled last.</summary>
    public static SharedSettingsMenu Menu;

    public static bool Shown => VRSession.Active && GuideStage.Instance != null;

    /// <summary>Practice, then every demo. The window shows the demos once their heading's button is on.</summary>
    public static void AppendAll(List<Setting> rows)
    {
        rows.Add(PracticeRow());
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

    /// <summary>The comfort choices with their usual previews, then "Not now". Start is the window's action
    /// (<see cref="VRTab.HeadAction"/>), so it stays in view.</summary>
    public static List<Setting> Comfort(System.Func<ConfigEntryBase, Setting> rowFor)
    {
        Plugin.Log.LogDebug("[ui.guide] settings: comfort-first practice view");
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

    /// <summary>Fills the settings window again after a change of what it shows.</summary>
    public static void Rebuild()
    {
        if (SettingsWindow.On(Menu) is { } window)
            window.Refill();
    }

    /// <summary>Where a cue about <paramref name="row"/> plays: the row or its button, else the head.</summary>
    private static Vector3 RowSpot(GuideRow row) =>
        row.Cell != null ? row.Cell.position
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
