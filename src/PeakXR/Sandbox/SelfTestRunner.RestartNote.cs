using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.Render;
using PeakXR.UI.Common;
using PeakXR.UI.Settings;
using UnityEngine;

namespace PeakXR.Sandbox;

internal sealed partial class SelfTestRunner
{
    /// <summary>
    /// vr.651: the Render scale row says in red, whole and above its description, that it applies after a restart; one step
    /// on it writes the entry, and the session keeps its render scale (#316).
    /// </summary>
    IEnumerator RestartNoteStep()
    {
        var entry = RenderFixesFeature.RenderScale;
        float start = entry.Value;
        float scale = RenderDriver.CurrentScale;
        int unplanned = RenderDriver.UnplannedEyeResizes;
        yield return OpenVRTab(
            SettingCatalog.Of(entry.Definition.Section, entry.Definition.Key).Page
        );
        if (!stepOk)
            yield break;
        var item = RowOf(entry);
        if (NumberOf(item) is not { } number)
        {
            Fail("no Render scale row in the settings");
            yield break;
        }
        SettingsWindow.On(vrTabMenu).List.ScrollTo(item);
        yield return Frames(2);
        var fails = new List<string>();
        var want = SettingPreviewTable.ApplyNote("Render", "RenderScale");
        var red = TextOf(item, "Red");
        if (red == null || red.text != want || red.color != LookKit.Warn)
            fails.Add(
                $"the row's red line reads '{(red != null ? red.text : null)}', want '{want}'"
            );
        else
        {
            TextsCut(item.View.transform, "Render scale", fails);
            var note = TextOf(item, "Note");
            if (note == null || note.transform.position.y >= red.transform.position.y)
                fails.Add("the red line does not stand above the description");
        }
        yield return ShotAt("vr.651-restart-note", CentreOf(item.View.transform));

        bool up = !number.Scale.AtMax(number.Value);
        StepButton(number, up ? "Small up" : "Small down").onClick.Invoke();
        yield return Wait(0.5f);
        float stepped = entry.Value;
        if (Mathf.Approximately(stepped, start))
            fails.Add(F($"one step left Render scale at {start:0.00}"));
        entry.Value = start;
        if (
            Mathf.Abs(RenderDriver.CurrentScale - scale) > 0.001f
            || RenderDriver.UnplannedEyeResizes != unplanned
        )
            fails.Add(
                F(
                    $"the session scale changed mid-session: {scale:0.00} -> {RenderDriver.CurrentScale:0.00}, unplanned resizes {RenderDriver.UnplannedEyeResizes - unplanned}"
                )
            );
        Conclude(
            fails,
            new List<string>
            {
                F(
                    $"one step {start:0.00} -> {stepped:0.00}; urp scale {RenderDriver.CurrentScale:0.00}, entry back to {entry.Value:0.00}"
                ),
            }
        );
    }
}
