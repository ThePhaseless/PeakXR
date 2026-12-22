using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.Rig;
using PeakXR.UI.World;
using PeakXR.VR;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using STATUS = CharacterAfflictions.STATUSTYPE;

namespace PeakXR.Sandbox;

/// <summary>
/// The dying bar beside the stamina bar (#437): the flat game keeps them at opposite ends of the screen, and moved to
/// the wrist like that they sat 0.2 m apart on one large dark sheet.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>How far the affliction icons and the numb mushrooms reach over the stamina frame (HUD px), from
    /// Canvas_HUD in the game's scene level3; the row starts 8 px above them.</summary>
    const float IconsOverFrame = 32f;
    const float MushroomsOverFrame = 75f;

    /// <summary>Slack (HUD px) on the dying row's height over the stamina frame.</summary>
    const float DyingRowSlack = 6f;

    /// <summary>Width of the dying bar's row at scale 1 (HUD px): the circle at its left to the end of its prompt.</summary>
    const float DyingRowWidth = 870f;

    /// <summary>
    /// vr.105d: passed out with two afflictions, the dying bar sits right above the stamina bar and its icons, on one
    /// plate no larger than the two need, with its give-up prompt readable, in every <c>UI.HUD.StaminaView</c> and in
    /// <c>HudMode</c> Body, with the numb mushrooms up and after them; in Both the copy at the top does too. The
    /// passed-out view stays detached throughout, and awake again the bar goes back to its flat place. One shot per
    /// mode. The death timer is held at 0: alone, the game fills it in 10 s (Character.cs:1224-1227).
    /// </summary>
    IEnumerator DyingBarByStaminaStep()
    {
        var c = Character.localCharacter;
        var cfg = UIWorldFeature.Settings;
        var gui = GUIManager.instance;
        if (
            cfg == null
            || gui == null
            || gui.dyingBarObject == null
            || gui.bar == null
            || gui.mushroomsCanvasGroup == null
        )
        {
            Fail("no settings, dying bar, stamina bar or numb mushrooms");
            yield break;
        }
        var row = (RectTransform)gui.dyingBarObject.transform;
        var wasHud = cfg.Hud.Value;
        var wasView = cfg.StaminaView.Value;
        var notes = new List<string>();
        var faults = new List<string>();
        try
        {
            // The HUD laid out anew while awake: the bar is at its flat place again, whatever the steps before left.
            cfg.Hud.Value = HudMode.Wrist;
            cfg.StaminaView.Value = StaminaView.TopOfView;
            yield return Frames(3);
            var flat = row.anchoredPosition3D;
            float flatScale = row.localScale.x;
            if (!SandboxActions.PassOut())
            {
                SetupFailed(SandboxActions.LastMessage);
                yield break;
            }
            yield return Until(() => c.data.fullyPassedOut, 6f, "never fully passed out");
            if (!stepOk)
                yield break;
            // Passing out fills Hunger; a second status shows a second icon.
            if (!SandboxActions.AddStatus(STATUS.Injury, 0.2f))
            {
                SetupFailed("game refused Injury: " + BodyState(c));
                yield break;
            }
            c.data.deathTimer = 0f;
            yield return WaitFor(() => VRFade.Target < 0.01f, 3f);
            yield return RaiseWatch(cfg.WristLeft);

            foreach (
                var (name, hud, view) in new[]
                {
                    ("wrist", HudMode.Wrist, StaminaView.Wrist),
                    ("top", HudMode.Wrist, StaminaView.TopOfView),
                    ("both", HudMode.Wrist, StaminaView.Both),
                    ("body", HudMode.Body, StaminaView.Wrist),
                }
            )
            {
                cfg.Hud.Value = hud;
                cfg.StaminaView.Value = view;
                c.data.deathTimer = 0f;
                // Past the icons' 0.5 s pop-in (BarAffliction.cs:32), the wrist's turn and the top plate's poll.
                yield return Wait(1f);
                var fault = DyingRowFault(name, IconsOverFrame, out var note);
                notes.Add($"{name}: {note}");
                yield return ShotAt("vr-105d-" + name, row.TransformPoint(row.rect.center));
                if (fault != null)
                    faults.Add($"{name}: {fault}");
            }

            cfg.Hud.Value = HudMode.Wrist;
            gui.StartNumb();
            c.data.deathTimer = 0f;
            yield return Wait(1.3f);
            var numbFault = DyingRowFault("wrist", MushroomsOverFrame, out var numbNote);
            notes.Add("numb: " + numbNote);
            yield return ShotAt("vr-105d-numb", row.TransformPoint(row.rect.center));
            // The mushrooms fade for a second and then switch off (GUIManager.StopNumb, :1282).
            gui.StopNumb();
            c.data.deathTimer = 0f;
            yield return Wait(1.3f);
            var afterFault = DyingRowFault("wrist", IconsOverFrame, out var afterNote);
            notes.Add("after numb: " + afterNote);
            if (numbFault != null)
                faults.Add("numb: " + numbFault);
            if (afterFault != null)
                faults.Add("after numb: " + afterFault);

            var placed = row.anchoredPosition3D;
            SandboxActions.Revive();
            yield return Until(
                () => !gui.dyingBarObject.activeInHierarchy,
                5f,
                "the dying bar stayed up after the revive"
            );
            if (!stepOk)
                yield break;
            cfg.StaminaView.Value = StaminaView.TopOfView;
            yield return Frames(3);
            var back = row.anchoredPosition3D;
            notes.Add(
                F($"flat place {back} scale {row.localScale.x:0.00}, was over the bar at {placed}")
            );
            // 0.75 is the bar's own scale in the game's scene (level3), so a place never put back cannot pass as flat.
            if (
                Vector3.Distance(back, flat) > 0.5f
                || Vector3.Distance(back, placed) < 100f
                || Mathf.Abs(row.localScale.x - flatScale) > 0.01f
                || Mathf.Abs(flatScale - 0.75f) > 0.01f
            )
                faults.Add(F($"not back at its flat place {flat} scale {flatScale:0.00}"));
            // Every mode is judged before the step fails, so one run shows them all.
            if (faults.Count > 0)
                Fail(string.Join("; ", faults) + " | " + string.Join("; ", notes));
            else
                stepNote = string.Join("; ", notes);
        }
        finally
        {
            // Cut off while numb.
            if (gui.mushroomsCanvasGroup.gameObject.activeSelf)
                gui.StopNumb();
            cfg.Hud.Value = wasHud;
            cfg.StaminaView.Value = wasView;
        }
    }

    /// <summary>The wrist raised like a watch, as in ui.05: a little above eye level, fingers up, the back of the hand to
    /// the eye.</summary>
    IEnumerator RaiseWatch(bool left)
    {
        var head = VRRig.Instance.Head;
        yield return MoveTo(
            left,
            () => head.position + Flat(head.forward) * 0.35f + Vector3.up * 0.05f,
            0.5f
        );
        var away = Flat(Script(left).Position - VRInput.HeadPosition);
        Script(left).Rotation = HandLook(
            Vector3.up,
            Vector3.Cross(away * (left ? -1f : 1f), Vector3.up)
        );
    }

    /// <summary>What is wrong with the dying bar's place in <paramref name="mode"/> (vr.105d), or null.
    /// <paramref name="above"/>: how far over the frame what sits on the bar reaches, icons or numb mushrooms.</summary>
    static string DyingRowFault(string mode, float above, out string note)
    {
        var gui = GUIManager.instance;
        var c = Character.localCharacter;
        var row = (RectTransform)gui.dyingBarObject.transform;
        var frame = gui.bar.staminaBarOutline;
        bool top = mode == "top";
        var box =
            top ? HudSplit.TopRoot
            : mode == "body" ? (RectTransform)gui.hudCanvas.transform
            : HudSplit.WristRoot;
        note = "";
        if (c.data.dead || !c.data.fullyPassedOut)
            return "staging: no longer passed out: " + BodyState(c);
        if (!RigDriver.ViewDetached)
            return "the passed-out view is not detached";
        if (!row.gameObject.activeInHierarchy || !frame.gameObject.activeInHierarchy)
            return $"dying bar shown {row.gameObject.activeInHierarchy}, stamina frame shown {frame.gameObject.activeInHierarchy}";
        if (box == null || !row.IsChildOf(box) || !frame.IsChildOf(box))
            return $"the dying bar ('{ScenePath(row)}') and the stamina bar ('{ScenePath(frame)}') are not both in this mode's box";
        var icons = new List<RectTransform>();
        foreach (var a in gui.bar.afflictions)
            if (a != null && a.icon != null && a.icon.isActiveAndEnabled)
                icons.Add(a.icon.rectTransform);
        if (icons.Count < 2)
            return $"staging: {icons.Count} affliction icon(s) shown, need 2";
        if (gui.dyingBarFlag.activeInHierarchy)
            note += "checkpoint flag up, ";
        if (ExtraBarShown())
            note += "extra stamina bar up, ";

        float scale = top ? 1.5f : 1f;
        var plate =
            top ? HudSplit.TopPlate
            : mode == "body" ? null
            : HudSplit.WristPlate;
        var fault = RowOverBarFault(box, frame, row, icons, plate, above, scale, ref note);
        if (fault != null)
            return fault;

        if (GiveUpPromptFault(out var promptNote, out var prompt) is { } promptFault)
            return promptFault;
        var eye = VRRig.Instance.Head.position;
        var promptAt = prompt.transform.TransformPoint(prompt.textBounds.center);
        float em = ReadableText.Degrees(
            prompt.transform.TransformVector(0f, prompt.fontSize, 0f).magnitude,
            Vector3.Distance(eye, promptAt)
        );
        note += F($", {promptNote}, em {em:0.00} deg");
        float least = top ? ReadableText.MinMenuDegrees : ReadableText.MinDegrees;
        if (em < least)
            return F($"the give-up prompt is {em:0.00} deg tall, under {least:0.0}");

        if (box == HudSplit.WristRoot && mode != "body")
        {
            float facing = Vector3.Angle(
                HudSplit.WristRotation * Vector3.forward,
                HudSplit.WristPosition - eye
            );
            note += F($", {facing:0} deg off facing the eye");
            if (facing > 25f)
                return "the wrist display does not face the eye";
        }

        if (mode != "both")
            return null;
        var copyBox = HudSplit.TopRoot;
        var copyRow = CopyUnder(copyBox, row);
        var copyFrame = CopyUnder(copyBox, frame);
        if (copyRow == null || copyFrame == null)
            return "no copy of the dying bar and the stamina bar at the top";
        var copyIcons = new List<RectTransform>();
        foreach (var icon in icons)
            if (CopyUnder(copyBox, icon) is RectTransform copy)
                copyIcons.Add(copy);
        if (copyIcons.Count != icons.Count)
            return $"{copyIcons.Count} of {icons.Count} affliction icons copied to the top";
        note += "; copy ";
        fault = RowOverBarFault(
            copyBox,
            copyFrame,
            copyRow,
            copyIcons,
            HudSplit.TopPlate,
            above,
            scale,
            ref note
        );
        return fault != null ? "the copy at the top: " + fault : null;
    }

    /// <summary>The drawn dying row against the stamina frame, the icons and the numb mushrooms, and the plate round
    /// them, all in <paramref name="box"/> pixels. The plate may be as wide as the wider of the row and the frame, which
    /// grows with afflictions past full (A/StaminaBar.cs:135).</summary>
    static string RowOverBarFault(
        RectTransform box,
        RectTransform frame,
        RectTransform row,
        List<RectTransform> icons,
        Graphic plate,
        float above,
        float scale,
        ref string note
    )
    {
        if (!DrawnBox(box, row, out var drawn))
            return "the dying bar draws nothing";
        var bar = LocalRect(box, frame);
        var gui = GUIManager.instance;
        float rest = 14f + gui.bar.fullBar.sizeDelta.x;
        float gap = drawn.yMin - bar.yMax;
        float wanted = above + 8f;
        float left = drawn.xMin - bar.xMin;
        note += F(
            $"row {gap:0.0} px over the frame (wants {wanted:0}), left edges {left:0.0} px apart, row {drawn.width:0}x{drawn.height:0}, frame {bar.width:0}x{bar.height:0}"
        );
        foreach (var icon in icons)
            if (drawn.Overlaps(LocalRect(box, icon)))
                return $"the dying bar covers the icon '{ScenePath(icon)}'";
        // Only the original's mushrooms are looked up; their copy keeps the same layout.
        var mushrooms = gui.mushroomsCanvasGroup;
        if (
            mushrooms != null
            && mushrooms.gameObject.activeInHierarchy
            && mushrooms.transform.IsChildOf(box)
            && DrawnBox(box, (RectTransform)mushrooms.transform, out var caps)
            && drawn.Overlaps(caps)
        )
            return F($"the dying bar covers the numb mushrooms by {caps.yMax - drawn.yMin:0.0} px");
        if (Mathf.Abs(gap - wanted) > DyingRowSlack)
            return F($"the dying bar is {gap:0.0} px over the stamina frame, not {wanted:0}");
        if (Mathf.Abs(left) > 0.1f * rest)
            return F($"the dying bar starts {left:0.0} px from the stamina frame's left edge");
        if (plate == null)
            return null;
        var size = LocalRect(box, plate.rectTransform).size;
        float most = Mathf.Max(DyingRowWidth * scale, bar.width) + 2f * HudPlate.Pad + 0.05f * rest;
        note += F($", plate {size.x / rest:0.00} x {size.y / rest:0.00} bar widths");
        if (!plate.isActiveAndEnabled)
            return "no plate behind the bars";
        // The plate has to hold both bars, or a stale one would pass for a small one.
        var held = LocalRect(box, plate.rectTransform);
        if (
            held.yMax < drawn.yMax - MenuBackplate.FoldPixels
            || held.xMax < drawn.xMax - MenuBackplate.FoldPixels
            || held.yMin > bar.yMin + MenuBackplate.FoldPixels
        )
            return $"the plate {held} does not hold the dying bar {drawn} and the stamina bar {bar}";
        if (size.x > most || size.y > 0.5f * rest)
            return F($"the plate is {size.x:0}x{size.y:0} px, over {most:0}x{0.5f * rest:0}");
        return null;
    }

    /// <summary>Bounds in <paramref name="box"/> pixels of what <paramref name="part"/> draws: letters for a text (its
    /// rect is mostly empty), the rect cut to its masks for the rest.</summary>
    static bool DrawnBox(RectTransform box, RectTransform part, out Rect drawn)
    {
        var min = new Vector2(float.MaxValue, float.MaxValue);
        var max = new Vector2(float.MinValue, float.MinValue);
        foreach (var g in part.GetComponentsInChildren<Graphic>(false))
        {
            if (!g.enabled || Alpha(g) <= 0.01f || PointerHitRule.MaskOnly(g))
                continue;
            if (g is TMP_Text text)
            {
                var b = text.textBounds;
                if (string.IsNullOrWhiteSpace(text.GetParsedText()) || b.size.x <= 0f)
                    continue;
                for (int i = 0; i < 4; i++)
                {
                    var corner = new Vector3(
                        (i & 1) == 0 ? b.min.x : b.max.x,
                        (i & 2) == 0 ? b.min.y : b.max.y
                    );
                    Vector2 p = box.InverseTransformPoint(text.transform.TransformPoint(corner));
                    min = Vector2.Min(min, p);
                    max = Vector2.Max(max, p);
                }
                continue;
            }
            if (
                !HudPlate.Visible(box, g, out var lo, out var hi)
                || hi.X - lo.X < 0.5f
                || hi.Y - lo.Y < 0.5f
            )
                continue;
            min = Vector2.Min(min, new Vector2(lo.X, lo.Y));
            max = Vector2.Max(max, new Vector2(hi.X, hi.Y));
        }
        drawn = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        return max.x > min.x && max.y > min.y;
    }

    /// <summary>The copy <see cref="HudMirror"/> made of <paramref name="part"/> under <paramref name="top"/>: its
    /// group's clone, then the same children down.</summary>
    static RectTransform CopyUnder(RectTransform top, Transform part)
    {
        if (top == null)
            return null;
        var path = new Stack<int>();
        for (var p = part; p != null; p = p.parent)
        {
            var copy = top.Find(p.name + "(Clone)");
            if (copy != null)
            {
                foreach (int child in path)
                    copy = copy.GetChild(child);
                return copy as RectTransform;
            }
            path.Push(p.GetSiblingIndex());
        }
        return null;
    }
}
