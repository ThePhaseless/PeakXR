using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.Render;
using PeakXR.UI.Settings;
using UnityEngine;
using Zorro.Settings.UI;

namespace PeakXR.Sandbox;

internal sealed partial class SelfTestRunner
{
    /// <summary>
    /// vr.651: one move of the VR tab's Render scale slider (the game's own Slider, so FloatSettingUI.OnSliderChanged
    /// writes the entry as a drag does) shows the restart note once in the description strip, as its first line and
    /// inside the window, for its reading time; the session keeps its render scale (#316). No hover and no repeated
    /// change hold the text up here: b52's scratch step had both, and they hid that one click showed it for 1.8 s.
    /// </summary>
    IEnumerator RestartNoteStep()
    {
        var entry = RenderFixesFeature.RenderScale;
        float start = entry.Value;
        float scale = RenderDriver.CurrentScale;
        int unplanned = RenderDriver.UnplannedEyeResizes;
        yield return OpenVRTab();
        if (!stepOk)
            yield break;
        VRTabGrid.Select(
            vrTabMenu,
            SettingCatalog.Of(entry.Definition.Section, entry.Definition.Key).Page
        );
        yield return Wait(1f);
        var cell = SettingPreviews.CellOf(entry);
        var ui = cell != null ? cell.GetComponentInChildren<FloatSettingUI>(true) : null;
        var stage = PreviewStage.Instance;
        if (ui == null || ui.slider == null || stage == null)
        {
            Fail("no Render scale slider or preview stage in the VR tab");
            yield break;
        }
        // Wait out any hover preview so the change starts its own.
        yield return WaitFor(() => !stage.ShowsText, 3f);
        float target = Mathf.Abs(start - 1f) < 0.01f ? 0.9f : 1f;
        ui.slider.value = target;
        float t0 = Time.unscaledTime;
        yield return Wait(0.5f);

        var fails = new List<string>();
        var footer = VRTabGrid.Footer;
        string text = stage.ShowsText && footer != null ? footer.text : "";
        string note = SettingPreviewTable.ApplyNote("Render", "RenderScale");
        int notes = Occurrences(text, "restarting the game");
        if (!stage.ShowsText)
            fails.Add("no description in the strip 0.5 s after the change");
        else if (!text.Contains(note, StringComparison.Ordinal) || notes != 1)
            fails.Add($"the restart sentence shows {notes} time(s), want 1 in the red note");
        else if (!text.Split('\n')[0].Contains(note, StringComparison.Ordinal))
            fails.Add("the restart note is not the strip's first line");
        var canvas = footer != null ? footer.GetComponentInParent<Canvas>() : null;
        if (
            canvas != null
            && !(
                Within(footer.rectTransform, (RectTransform)canvas.rootCanvas.transform, true)
                && Within(footer.rectTransform, (RectTransform)canvas.rootCanvas.transform, false)
            )
        )
            fails.Add("the description strip runs past the settings window");
        Plugin.Log.LogInfo(
            F(
                $"[selftest] restart note {notes == 1} at 0.5 s; held {stage.ChangeShowSeconds:0.0} s; text: {text.Replace('\n', '|')}"
            )
        );
        yield return Shot("vr.651-restart-note");

        // The text stays up for its reading time, then a change no longer holds it.
        bool lost = false;
        float wait = t0 + stage.ChangeShowSeconds + 3f;
        while (stage.ShowsChange && Time.unscaledTime < wait)
        {
            lost |= !stage.ShowsText;
            yield return null;
        }
        float shown = Time.unscaledTime - t0;
        if (stage.ChangeShowSeconds <= PreviewClock.ChangeSeconds)
            fails.Add(
                F($"a restart note is held only {stage.ChangeShowSeconds:0.0} s, as a plain change")
            );
        if (lost)
            fails.Add("the strip lost the text while its change was still on show");
        if (shown < stage.ChangeShowSeconds - 0.1f || shown > stage.ChangeShowSeconds + 0.5f)
            fails.Add(F($"the change showed {shown:0.0} s, want {stage.ChangeShowSeconds:0.0} s"));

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
        stepNote = F(
            $"restart note {notes == 1}; shown {shown:0.0} of {stage.ChangeShowSeconds:0.0} s; urp scale {RenderDriver.CurrentScale:0.00}, entry back to {entry.Value:0.00}"
        );
        if (fails.Count > 0)
            Fail(string.Join("; ", fails) + "; " + stepNote);
    }

    static int Occurrences(string text, string part)
    {
        int n = 0;
        for (
            int i = text.IndexOf(part, StringComparison.Ordinal);
            i >= 0;
            i = text.IndexOf(part, i + part.Length, StringComparison.Ordinal)
        )
            n++;
        return n;
    }
}
