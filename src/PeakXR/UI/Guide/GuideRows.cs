using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.UI.Settings;
using PeakXR.VR;
using UnityEngine;
using Zorro.Settings;

namespace PeakXR.UI.Guide;

internal enum GuideAction : byte
{
    /// <summary>Start the training island, with <see cref="GuideRow.Lesson"/> when the row has one, or leave it.</summary>
    Island,

    /// <summary>A button beside a setting (<see cref="VRTab.AddButtonAfter"/>): runs <see cref="GuideRow.Run"/>.</summary>
    Run,
}

/// <summary>A row with a button: the training island's, or one beside a setting. Also the settings window's action.</summary>
internal sealed class GuideRow : ButtonSetting, IExposedSetting
{
    public readonly GuideAction Action;

    /// <summary><see cref="GuideAction.Island"/>: the lesson to start; null for the island itself.</summary>
    public readonly LessonId? Lesson;
    private readonly string nameKey;
    private readonly string buttonText;

    /// <summary>The row on show, for placing the refusal cue; null until built.</summary>
    public RectTransform Cell;

    /// <summary><see cref="GuideAction.Run"/>: what the button does, given the row's spot and the clicking hand.</summary>
    public System.Action<Vector3, bool> Run;

    /// <summary>Frame of the last click, so a click is never handled twice.</summary>
    public int ClickFrame = -1;

    /// <summary>The window's action button, for a row that has no <see cref="Cell"/>.</summary>
    public Transform Spot;

    public GuideRow(GuideAction action, string nameKey, string buttonText, LessonId? lesson = null)
    {
        Action = action;
        Lesson = lesson;
        this.nameKey = nameKey;
        this.buttonText = buttonText;
    }

    /// <summary>Leaves the island: its button is red.</summary>
    public bool IsBack => Action == GuideAction.Island && Lesson == null && TrainingRun.Running;

    public override void OnClicked(ISettingHandler settingHandler) => GuideRows.Click(this);

    public override string GetButtonText() => buttonText;

    /// <summary>Never asked for: <see cref="RowControl"/> draws the row.</summary>
    public override GameObject GetSettingUICell() => null;

    public string GetDisplayName() => nameKey;

    public string GetCategory() => VRTab.CategoryName;
}

/// <summary>The guide's rows in the settings' Help (VR only): the training island, then its lessons.</summary>
internal static class GuideRows
{
    /// <summary>The menu whose settings window was filled last.</summary>
    public static SharedSettingsMenu Menu;

    public static bool Shown => VRSession.Active && GuideStage.Instance != null;

    /// <summary>The island, then its lessons.</summary>
    public static void AppendAll(List<Setting> rows)
    {
        rows.Add(IslandRow());
        foreach (var lesson in LessonStation.Existing)
            rows.Add(LessonRow(LessonTable.Get(lesson)));
    }

    private static GuideRow IslandRow() =>
        new(
            GuideAction.Island,
            Loc.Set("PEAKXR_TRAINING_ISLAND", LessonTable.Island),
            TrainingRun.Running ? Loc.Text("PEAKXR_TRAINING_LEAVE", LessonTable.Leave) : "Start"
        );

    private static GuideRow LessonRow(Lesson lesson) =>
        new(
            GuideAction.Island,
            Loc.Set("PEAKXR_TRAINING_" + lesson.Id, lesson.Name),
            "Start",
            lesson.Id
        );

    public static void Click(GuideRow row)
    {
        // One click is one action, however many handlers the event reaches in a frame.
        if (row.ClickFrame == Time.frameCount)
            return;
        row.ClickFrame = Time.frameCount;
        Plugin.Log.LogDebug(
            $"[ui.guide] row clicked: {row.Action} {row.Lesson?.ToString() ?? row.GetDisplayName()}"
        );
        switch (row.Action)
        {
            case GuideAction.Island:
                if (row.Lesson == null && TrainingRun.Running)
                    TrainingRun.Current.Leave();
                else if (!TrainingRun.Begin(row.Lesson))
                    Refuse(row);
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
    /// The island cannot start here (online, in a run, loading, beside the item room): the refusal cue at the row, never a
    /// silent click. With action hints off, the falling note and a tick still play.
    /// </summary>
    public static void Refuse(GuideRow row)
    {
        var at = RowSpot(row);
        bool left = VRInput.Left.Trigger > VRInput.Right.Trigger;
        Plugin.Log.LogInfo(
            $"[ui.guide] {row.Action} refused: it runs offline, from the title or the solo airport, one at a time"
        );
        if (!Affordance.Deny(left, at, DenyReason.NotHere))
        {
            CueAudio.Play(CueSound.Refused, at, 1f);
            UIHaptics.Play(left, HapticVocabulary.Tick);
        }
    }
}
