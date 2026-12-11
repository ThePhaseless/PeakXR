using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using PeakXR.Core;
using PeakXR.Render;
using PeakXR.UI.Settings;
using PeakXR.UI.World;
using PeakXR.VR;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zorro.Settings.UI;

namespace PeakXR.Sandbox;

internal sealed partial class SelfTestRunner
{
    /// <summary>
    /// vr.651: one move of the VR tab's Render scale slider (the game's own Slider, so FloatSettingUI.OnSliderChanged
    /// writes the entry as a drag does) shows the restart note once, inside both eyes' view, for the card's reading
    /// time; the session keeps its render scale (#316). No hover and no repeated change hold the card up here: b52's
    /// scratch step had both, and they hid that one click showed the card for 1.8 s. While it shows, the scripted head
    /// turns 10 deg each way and the card keeps its side (b53: it jumped left of the rail at a 6 deg turn and covered
    /// the header). A second change with the head turned 20 deg left puts it left of the rail, where it must clear the
    /// header and Back too, and stay there when the head turns back.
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
        var row = (RectTransform)cell.transform;
        var header = new List<(string Name, Rect Rect)>();
        var space = HeaderRects(cell, header);
        if (space == null)
            fails.Add("no settings page header to measure the card against");
        Plugin.Log.LogInfo(
            F(
                $"[selftest] restart note {notes == 1} at 0.5 s; {view}; held {stage.ChangeShowSeconds:0.0} s; text: {text.Replace('\n', '|')}"
            )
        );
        yield return Shot("vr.651-restart-note");

        var yaw = new ScriptedYaw();
        var first = new CardSweep(stage, row, space, header, "show 1");
        var second = new CardSweep(stage, row, space, header, "show 2");
        float shown;
        bool lost;
        try
        {
            // Unity's yaw: + turns right. Ahead, left, right, ahead again, while the card shows.
            first.Look(0f, hard: true);
            yield return first.Turn(yaw, this, -10f, 10f, 0f);
            lost = first.Lost;
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] vr.651 sweep 1 done (tracked head yaw at takeover {yaw.TakenYaw:0.0}): {first.Note}"
                )
            );
            yaw.Release();

            // The card stays up for its reading time, then a change no longer holds it.
            float wait = t0 + stage.ChangeShowSeconds + 3f;
            while (stage.ShowsChange && Time.unscaledTime < wait)
            {
                lost |= stage.Card == null;
                yield return null;
            }
            shown = Time.unscaledTime - t0;

            // A second show, picked with the head turned 20 deg left: left of the rail, and it stays there.
            yield return yaw.Ease(-20f);
            ui.slider.value = start;
            yield return Wait(0.5f);
            if (second.Look(-20f, hard: true) != false)
                fails.Add(
                    "a change shown with the head turned 20 deg left did not put the card left of the rail"
                );
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] vr.651 hold show 2 at -20 deg (tracked head yaw at takeover {yaw.TakenYaw:0.0}): {second.Note}"
                )
            );
            yield return Shot("vr.651-left-yaw-20");
            yield return Wait(2.5f);
            yield return second.Turn(yaw, this, 0f, 10f, 0f);
            lost |= second.Lost;
            Plugin.Log.LogInfo("[selftest] vr.651 sweep 2 done: " + second.Note);
        }
        finally
        {
            yaw.Release();
        }
        fails.AddRange(first.Fails);
        fails.AddRange(second.Fails);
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
            $"restart note {notes == 1}; {view}; shown {shown:0.0} of {stage.ChangeShowSeconds:0.0} s; urp scale {RenderDriver.CurrentScale:0.00}, entry back to {entry.Value:0.00}; {first.Note}; {second.Note}"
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

    /// <summary>The settings page's header as drawn, each item a rect in the plane of the rows' area
    /// (<c>m_settingsContentParent</c>, returned): every text on the page outside that area (the title, the tab names,
    /// Back's caption) and every button graphic there (Back, the tabs). A graphic behind the whole area is a backdrop,
    /// not header. Null without a page.</summary>
    static Transform HeaderRects(SettingsUICell cell, List<(string Name, Rect Rect)> into)
    {
        var menu = cell != null ? cell.GetComponentInParent<SharedSettingsMenu>() : null;
        var space = menu != null ? menu.m_settingsContentParent as RectTransform : null;
        var page = menu != null ? menu.GetComponentInParent<Zorro.UI.UIPage>() : null;
        if (space == null || page == null)
            return null;
        var area = space.rect;
        var log = new StringBuilder();
        foreach (var g in page.GetComponentsInChildren<Graphic>(false))
        {
            var t = g.transform;
            if (!g.enabled || g.color.a < 0.01f || t.IsChildOf(space))
                continue;
            if (
                g is TMP_Text label
                    ? string.IsNullOrWhiteSpace(label.text)
                    : g.GetComponentInParent<Selectable>() == null
            )
                continue;
            var r = ControlsNote.LocalRect(space, g.rectTransform);
            if (r.xMin <= area.xMin && r.xMax >= area.xMax && r.yMin <= area.yMin)
                continue;
            string item = g is TMP_Text text ? $"{g.name} '{text.text}'" : g.name;
            into.Add((item, r));
            log.Append(F($"{item} x {r.xMin:0}..{r.xMax:0} y {r.yMin:0}..{r.yMax:0}; "));
        }
        Plugin.Log.LogInfo(
            F(
                $"[selftest] settings header items ({into.Count}) against the rows' area x {area.xMin:0}..{area.xMax:0} y {area.yMin:0}..{area.yMax:0}: {log}"
            )
        );
        return space;
    }

    /// <summary>The header items (<see cref="HeaderRects"/>) the card and its plate overlap by more than a unit, named;
    /// null when it covers none.</summary>
    static string CoveredHeader(
        Transform card,
        Transform space,
        List<(string Name, Rect Rect)> header
    )
    {
        if (CardBox(card, space) is not { } box)
            return null;
        Vector2 min = box.min,
            max = box.max;
        string hit = null;
        foreach (var (name, r) in header)
            if (
                r.xMin < max.x - 1f
                && r.xMax > min.x + 1f
                && r.yMin < max.y - 1f
                && r.yMax > min.y + 1f
            )
                hit =
                    (hit == null ? "" : hit + ", ")
                    + F(
                        $"{name} (y {r.yMin:0}..{r.yMax:0} under card y {min.y:0}..{max.y:0}, x {min.x:0}..{max.x:0})"
                    );
        return hit;
    }

    /// <summary>The card and its plate as a rect in <paramref name="space"/>'s plane; null with no card.</summary>
    static Rect? CardBox(Transform card, Transform space)
    {
        if (card is not RectTransform rect || space == null)
            return null;
        var points = new List<Vector3>();
        CardOutline(rect, points);
        Vector2 min = new(float.MaxValue, float.MaxValue),
            max = new(float.MinValue, float.MinValue);
        foreach (var p in points)
        {
            Vector2 local = space.InverseTransformPoint(p);
            min = Vector2.Min(min, local);
            max = Vector2.Max(max, local);
        }
        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }

    /// <summary>Where the card's plate top should be: level with its row's centre, unless header items above its own
    /// span hold it lower (their lowest bottom). Says so when the top sits more than 16 units under that: b54's right
    /// card waited under Back, 84 units below the tab row it had to clear, and its last line went behind a glove.</summary>
    static string TooLow(
        Transform card,
        RectTransform row,
        Transform space,
        List<(string Name, Rect Rect)> header
    )
    {
        if (CardBox(card, space) is not { } box || row == null)
            return null;
        float centred =
            space.InverseTransformPoint(row.TransformPoint(row.rect.center)).y + box.height * 0.5f;
        float ceiling = float.PositiveInfinity;
        foreach (var (_, r) in header)
            if (r.xMin < box.xMax - 1f && r.xMax > box.xMin + 1f)
                ceiling = Mathf.Min(ceiling, r.yMin);
        float want = Mathf.Min(centred, ceiling);
        return box.yMax < want - 16f
            ? F(
                $"card top {box.yMax:0}, want about {want:0} (level with its row {centred:0}, header above its span from {ceiling:0})"
            )
            : null;
    }

    /// <summary>The card's far edge at its row's height, in deg of yaw from the menu's centre as the eye sees it:
    /// the line the width is fitted on, held to <see cref="VRTabColumn.CardComfortDegrees"/> whatever the head did
    /// when it was picked. The menu leans back, so the plate's bottom corner reaches further (<see cref="Spread"/>);
    /// fitting that corner to 40 deg left the card too narrow to read past the glove (#316 b55 g4).</summary>
    static float FarFromMenu(Transform card, RectTransform row, Transform space)
    {
        var head = VRRig.Instance != null ? VRRig.Instance.Head : null;
        var inside = space != null ? space.GetComponentInParent<Canvas>() : null;
        if (card is not RectTransform rect || row == null || head == null || inside == null)
            return float.NaN;
        var window = (RectTransform)inside.rootCanvas.transform;
        var home = window.TransformPoint(window.rect.center) - head.position;
        float ahead = Mathf.Atan2(home.x, home.z);
        float Yaw(Vector3 p) =>
            Mathf.Abs(
                Mathf.DeltaAngle(
                    0f,
                    (Mathf.Atan2(p.x - head.position.x, p.z - head.position.z) - ahead)
                        * Mathf.Rad2Deg
                )
            );
        var corners = new Vector3[4];
        rect.GetWorldCorners(corners);
        // Corners run bottom-left, top-left, top-right, bottom-right: the far edge is the side reaching further.
        bool right = Yaw(corners[2]) > Yaw(corners[1]);
        var bottom = right ? corners[3] : corners[0];
        var edge = (right ? corners[2] : corners[1]) - bottom;
        float along = Mathf.Clamp01(
            Vector3.Dot(row.TransformPoint(row.rect.center) - bottom, edge)
                / Mathf.Max(edge.sqrMagnitude, 1e-9f)
        );
        return Yaw(bottom + edge * along);
    }

    /// <summary>The plate's far yaw at its top and bottom corners and the menu's pitch: the menu leans back, so the
    /// bottom reaches further (#316 b55: 44.4 deg there, 40.1 at the top).</summary>
    static string Spread(List<Vector3> points, Transform space)
    {
        var head = VRRig.Instance != null ? VRRig.Instance.Head : null;
        var inside = space != null ? space.GetComponentInParent<Canvas>() : null;
        if (head == null || inside == null || points.Count < 8)
            return "no spread";
        var window = (RectTransform)inside.rootCanvas.transform;
        var home = window.TransformPoint(window.rect.center) - head.position;
        float ahead = Mathf.Atan2(home.x, home.z);
        float Yaw(Vector3 p) =>
            Mathf.Abs(
                Mathf.DeltaAngle(
                    0f,
                    (Mathf.Atan2(p.x - head.position.x, p.z - head.position.z) - ahead)
                        * Mathf.Rad2Deg
                )
            );
        float top = Mathf.Max(Yaw(points[5]), Yaw(points[6]));
        float bottom = Mathf.Max(Yaw(points[4]), Yaw(points[7]));
        float pitch = Mathf.Asin(Mathf.Clamp(window.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
        return F($"plate top {top:0.0} bottom {bottom:0.0}, menu pitch {pitch:0.0}");
    }

    /// <summary>Whether the card stands right of <paramref name="row"/>'s centre; null with no card.</summary>
    static bool? SideOf(Transform card, RectTransform row) =>
        card == null || row == null
            ? null
            : Vector3.Dot(card.position - row.TransformPoint(row.rect.center), row.right) > 0f;

    /// <summary>The scripted head turned by <see cref="Degrees"/> of yaw (Unity's: + turns right) from where the
    /// tracked head looked when it took over. Anything else the self-test drives (hands) keeps running under it.</summary>
    sealed class ScriptedYaw
    {
        Action before,
            apply;
        Quaternion from;
        public float Degrees;

        /// <summary>The tracked head's yaw (tracking space) when the script last took over: the 0 of its turns.</summary>
        public float TakenYaw;

        public void Take()
        {
            if (apply != null && VRInput.TestOverride == apply)
                return;
            before = VRInput.TestOverride;
            from = VRInput.HeadRotation;
            TakenYaw = from.eulerAngles.y;
            Degrees = 0f;
            apply = () =>
            {
                before?.Invoke();
                VRInput.HeadRotation = Quaternion.Euler(0f, Degrees, 0f) * from;
            };
            VRInput.TestOverride = apply;
        }

        /// <summary>Eases to <paramref name="to"/> over 0.4 s, calling <paramref name="each"/> every frame.</summary>
        public IEnumerator Ease(float to, Action each = null)
        {
            Take();
            float from0 = Degrees,
                t0 = Time.unscaledTime;
            while (Time.unscaledTime - t0 < 0.4f)
            {
                Degrees = Mathf.Lerp(
                    from0,
                    to,
                    Mathf.SmoothStep(0f, 1f, (Time.unscaledTime - t0) / 0.4f)
                );
                each?.Invoke();
                yield return null;
            }
            Degrees = to;
        }

        public void Release()
        {
            if (apply != null && VRInput.TestOverride == apply)
                VRInput.TestOverride = before;
            apply = null;
        }
    }

    /// <summary>One card show under head turns: its side every frame (it must never change within the show, #316
    /// b53), the header it covers (never), and its eye margins (a fail only at the yaw it was shown at: a turn may
    /// carry a card that fitted the view past it).</summary>
    sealed class CardSweep(
        PreviewStage stage,
        RectTransform row,
        Transform space,
        List<(string Name, Rect Rect)> header,
        string name
    )
    {
        bool? side;
        int flips;
        float flipYaw = float.NaN;
        float yaw;
        readonly StringBuilder looks = new();
        string fit;
        public bool Lost;
        public readonly List<string> Fails = new();

        public string Note =>
            F(
                $"{name}: {(side == true ? "right" : side == false ? "left" : "no card")}, side changes {flips}{(flips > 0 ? F($" (first at {flipYaw:0} deg)") : "")}; fit {fit}; {looks}"
            );

        void Sample()
        {
            var now = SideOf(stage.Card, row);
            if (now == null)
            {
                Lost = true;
                return;
            }
            if (side != null && now != side && flips++ == 0)
            {
                flipYaw = yaw;
                Fails.Add(
                    F(
                        $"{name}: the card moved {(now == true ? "right" : "left")} at a head yaw of {yaw:0.0} deg within one show"
                    )
                );
            }
            side = now;
        }

        /// <summary>Measures the card at head yaw <paramref name="at"/>; returns its side.</summary>
        public bool? Look(float at, bool hard)
        {
            yaw = at;
            Sample();
            var card = stage.Card;
            if (card is not RectTransform rect)
            {
                looks.Append(F($"{at:0} deg no card; "));
                return null;
            }
            fit ??= stage.FitNote;
            var points = new List<Vector3>();
            CardOutline(rect, points);
            string margins = EyeMargins(points, out float l, out float r)
                ? F($"margins {l:0.00} / {r:0.00}")
                : "margins not measured";
            if (hard && (l < 0f || r < 0f))
                Fails.Add(F($"{name}: the card runs past an eye's view at {at:0} deg; {margins}"));
            string covered = space != null ? CoveredHeader(card, space, header) : null;
            if (covered != null && !Fails.Exists(f => f.Contains("covers the menu header")))
                Fails.Add(F($"{name}: the card covers the menu header at {at:0} deg: {covered}"));
            string low = space != null ? TooLow(card, row, space, header) : null;
            if (low != null && !Fails.Exists(f => f.Contains("sits lower than its side needs")))
                Fails.Add(F($"{name}: the card sits lower than its side needs: {low}"));
            float far = FarFromMenu(card, row, space);
            if (
                far > VRTabColumn.CardComfortDegrees + 1.5f
                && !Fails.Exists(f => f.Contains("from the menu's centre"))
            )
                Fails.Add(
                    F(
                        $"{name}: the card's far edge at its row reaches {far:0.0} deg from the menu's centre, past {VRTabColumn.CardComfortDegrees:0}"
                    )
                );
            looks.Append(
                F(
                    $"{at:0} deg {(side == true ? "right" : "left")} {margins}, far edge {far:0.0} deg from the menu at its row ({Spread(points, space)}){(covered != null ? ", covers header" : "")}{(low != null ? ", low" : "")}; "
                )
            );
            return side;
        }

        /// <summary>Turns through <paramref name="yaws"/> (0.4 s each, held 0.5 s), sampling the side every frame,
        /// looking at each hold and, given <paramref name="shots"/>, taking an eye shot there.</summary>
        public IEnumerator Turn(ScriptedYaw head, SelfTestRunner shots, params float[] yaws)
        {
            foreach (float to in yaws)
            {
                yield return head.Ease(
                    to,
                    () =>
                    {
                        yaw = head.Degrees;
                        Sample();
                    }
                );
                float t0 = Time.unscaledTime;
                while (Time.unscaledTime - t0 < 0.5f)
                {
                    yaw = to;
                    Sample();
                    yield return null;
                }
                // Hard at 0: back on the menu, a card picked with the head turned must be inside both eyes too.
                Look(to, hard: to == 0f);
                if (shots != null)
                    yield return shots.Shot(F($"vr.651-{name.Replace(' ', '-')}-yaw{to:+0;-0;0}"));
            }
        }
    }
}
