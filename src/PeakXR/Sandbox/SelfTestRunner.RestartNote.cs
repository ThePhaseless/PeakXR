using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.Render;
using PeakXR.UI.Settings;
using PeakXR.UI.World;
using PeakXR.VR;
using UnityEngine;
using Zorro.Settings.UI;

namespace PeakXR.Sandbox;

internal sealed partial class SelfTestRunner
{
    /// <summary>
    /// vr.651: one move of the VR tab's Render scale slider (the game's own Slider, so FloatSettingUI.OnSliderChanged
    /// writes the entry as a drag does) shows the restart note once, inside both eyes' view, for the card's reading
    /// time; the session keeps its render scale (#316). No hover and no repeated change hold the card up here: b52's
    /// scratch step had both, and they hid that one click showed the card for 1.8 s.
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
            "PEAKXR_GROUP_" + SettingsGrid.GroupOf(entry.Definition.Section)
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
        // Wait out any hover card so the change starts its own.
        yield return WaitFor(() => stage.Card == null, 3f);
        float target = Mathf.Abs(start - 1f) < 0.01f ? 0.9f : 1f;
        ui.slider.value = target;
        float t0 = Time.unscaledTime;
        yield return Wait(0.5f);

        var fails = new List<string>();
        var label = stage.CardLabel;
        string text = stage.Card != null && label != null ? label.text : "";
        string note = SettingPreviewTable.ApplyNote("Render", "RenderScale");
        int notes = Occurrences(text, "restarting the game");
        if (stage.Card == null)
            fails.Add("no card 0.5 s after the change");
        else if (!text.Contains(note, StringComparison.Ordinal) || notes != 1)
            fails.Add($"the restart sentence shows {notes} time(s), want 1 in the red note");
        var outline = new List<Vector3>();
        if (stage.Card is RectTransform card)
            CardOutline(card, outline);
        string view = "card view not measured";
        if (EyeMargins(outline, out float left, out float right))
        {
            view = F($"card margin left eye {left:0.00}, right eye {right:0.00}");
            if (left < 0f || right < 0f)
                fails.Add("the card runs past an eye's view; " + view);
        }
        else
            fails.Add("could not measure the card in the eyes (no card or no stereo head camera)");
        Plugin.Log.LogInfo(
            F(
                $"[selftest] restart note {notes == 1} at 0.5 s; {view}; held {stage.ChangeShowSeconds:0.0} s; text: {text.Replace('\n', '|')}"
            )
        );
        yield return Shot("vr.651-restart-note");

        // The card stays up for its reading time, then a change no longer holds it.
        float wait = t0 + stage.ChangeShowSeconds + 3f;
        bool lost = false;
        while (stage.ShowsChange && Time.unscaledTime < wait)
        {
            lost |= stage.Card == null;
            yield return null;
        }
        float shown = Time.unscaledTime - t0;
        if (stage.ChangeShowSeconds <= PreviewClock.ChangeSeconds)
            fails.Add(
                F($"a restart note is held only {stage.ChangeShowSeconds:0.0} s, as a plain change")
            );
        if (lost)
            fails.Add("the card hid while its change was still on show");
        if (shown < stage.ChangeShowSeconds - 0.1f || shown > stage.ChangeShowSeconds + 0.5f)
            fails.Add(
                F($"the change card showed {shown:0.0} s, want {stage.ChangeShowSeconds:0.0} s")
            );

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
            $"restart note {notes == 1}; {view}; shown {shown:0.0} of {stage.ChangeShowSeconds:0.0} s; urp scale {RenderDriver.CurrentScale:0.00}, entry back to {entry.Value:0.00}"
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

    /// <summary>The card's own rect and its plate, which reaches past it by the plate's margin: <see cref="VisibleCorners"/>
    /// leaves out graphics that fill their root, so it can drop both and measure nothing.</summary>
    static void CardOutline(RectTransform card, List<Vector3> into)
    {
        var corners = new Vector3[4];
        card.GetWorldCorners(corners);
        into.AddRange(corners);
        var plate = card.GetComponent<PanelPlate>();
        if (plate != null && plate.Image != null)
        {
            plate.Image.rectTransform.GetWorldCorners(corners);
            into.AddRange(corners);
        }
    }

    /// <summary>The least margin of <paramref name="points"/> in each eye's view as the headset shows it, in that eye's
    /// NDC (1 at its centre, 0 at its edge, below 0 past it). A framed shot re-aims, so it can never show a cut.
    /// False without a stereo head camera.</summary>
    static bool EyeMargins(List<Vector3> points, out float left, out float right)
    {
        left = right = float.NaN;
        var cam = VRRig.Instance != null ? VRRig.Instance.HeadCamera : null;
        if (cam == null || !cam.stereoEnabled || points.Count == 0)
            return false;
        left = EyeMargin(cam, Camera.StereoscopicEye.Left, points);
        right = EyeMargin(cam, Camera.StereoscopicEye.Right, points);
        return true;
    }

    static float EyeMargin(Camera cam, Camera.StereoscopicEye eye, List<Vector3> points)
    {
        var viewProj = cam.GetStereoProjectionMatrix(eye) * cam.GetStereoViewMatrix(eye);
        float margin = 1f;
        foreach (var p in points)
        {
            var c = viewProj * new Vector4(p.x, p.y, p.z, 1f);
            if (c.w <= 1e-4f)
                return -1f;
            margin = Mathf.Min(margin, 1f - Mathf.Max(Mathf.Abs(c.x / c.w), Mathf.Abs(c.y / c.w)));
        }
        return margin;
    }
}
