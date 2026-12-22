using System.Reflection;
using HarmonyLib;
using PeakXR.Framework;
using PeakXR.VR;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PeakXR.UI.Settings;

/// <summary>
/// Shows <see cref="ControlsNote"/> each time the pause menu's Controls page (A/PauseMenuControlsPage.cs:9) lays out
/// its rows: the private <c>OnDeviceChange</c> (:52-87) swaps <c>keyboardOnlyObjects</c> and
/// <c>controllerOnlyObjects</c> (:21-23) and ends in a layout rebuild (:86). It runs from <c>OnEnable</c> (:43) and on
/// every input-scheme change while the page is open (:42), so the postfix sees each layout and places the note again.
/// </summary>
[HarmonyPatch]
internal static class ControlsNotePatch
{
    private static MethodBase TargetMethod() =>
        GameMember.Method(typeof(PauseMenuControlsPage), "OnDeviceChange");

    private static void Postfix(PauseMenuControlsPage __instance)
    {
        // Flat players too: a throw here would leave the game's Controls page half set up.
        try
        {
            ControlsNote.Show(__instance);
        }
        catch (System.Exception e)
        {
            PatchGuard.Fail<UISettingsFeature>(e);
        }
    }
}

/// <summary>
/// A VR-only note in the Controls page's left column, under its Back button: its bindings do nothing on the
/// controllers, and the controller layout lives in the VR Guide. No button and no <see cref="Selectable"/>, so the
/// page's first selection (PauseMenuControlsPage.cs:126-139) and its rebind list stay the game's own.
/// <para>
/// Placed by hand each time the page lays out (on open and on an input-scheme change). <c>controlsMenuButtonsParent</c> is the page itself, which has no layout
/// group (the rows sit in list children with their own), so a note added to it kept a new rect's default place at the
/// page's centre, on top of the Crouch row (#209, vr.490).
/// </para>
/// </summary>
internal static class ControlsNote
{
    internal const string Name = "PeakXR_VRControlsNote";

    internal const string Text =
        "In VR these bindings are for keyboard and gamepad only. Your controller layout is in the VR Guide: Settings, VR, Help.";

    internal static void Show(PauseMenuControlsPage page)
    {
        var parent = page.transform;
        var note = parent.Find(Name);
        if (!VRSession.Active)
        {
            if (note != null)
                note.gameObject.SetActive(false);
            return;
        }
        if (note == null)
            note = Build(page, parent);
        // Active while placed, so the text's mesh update measures it.
        note.gameObject.SetActive(true);
        note.gameObject.SetActive(Place(page, (RectTransform)note));
    }

    /// <summary>Gap (page units) between the note and the Back button above it, or anything drawn below it.</summary>
    private const float Gap = 12f;

    /// <summary>Puts the note under the Back and Restore buttons, as wide as they are and down to the lowest rebind
    /// row, ending above anything else drawn in that column and inside the page's visible rect. False when there is no
    /// such room (a layout this was not written for) or the text does not fit it at its smallest size: the note then
    /// stays hidden instead of landing on a row or running off the page.</summary>
    private static bool Place(PauseMenuControlsPage page, RectTransform note)
    {
        if (page.backButton == null || page.restoreAllButton == null)
            return false;
        var space = (RectTransform)page.transform;
        var visible = VisibleRect(space);
        var back = LocalRect(space, (RectTransform)page.backButton.transform);
        var restore = LocalRect(space, (RectTransform)page.restoreAllButton.transform);
        float left = Mathf.Max(Mathf.Min(back.xMin, restore.xMin), visible.xMin);
        float right = Mathf.Min(Mathf.Max(back.xMax, restore.xMax), visible.xMax);
        float top = Mathf.Min(Mathf.Min(back.yMin, restore.yMin) - Gap, visible.yMax);
        float bottom = top;
        foreach (var row in page.GetComponentsInChildren<PauseMenuRebindButton>())
            bottom = Mathf.Min(bottom, LocalRect(space, (RectTransform)row.transform).yMin);
        bottom = Mathf.Max(bottom, visible.yMin);
        var column = Rect.MinMaxRect(left, bottom, right, top);
        // Every shown graphic in the column, rows and the scheme's keyboard- or gamepad-only objects alike: the note
        // ends above it. One reaching the column's top leaves no room. A backdrop under the whole column is drawn
        // first (the note is the page's last child).
        foreach (var g in page.GetComponentsInChildren<Graphic>())
        {
            var t = g.transform;
            if (
                !g.enabled
                || g.color.a < 0.01f
                || t == space
                || t.IsChildOf(note)
                || t.IsChildOf(page.backButton.transform)
                || t.IsChildOf(page.restoreAllButton.transform)
            )
                continue;
            var r = LocalRect(space, g.rectTransform);
            if (!r.Overlaps(column))
                continue;
            if (
                r.xMin <= column.xMin
                && r.xMax >= column.xMax
                && r.yMin <= column.yMin
                && r.yMax >= column.yMax
            )
                continue;
            if (r.yMax >= top)
                return false;
            bottom = Mathf.Max(bottom, r.yMax + Gap);
        }
        if (right - left < 1f || top - bottom < 1f)
            return false;
        note.anchorMin = note.anchorMax = new Vector2(0.5f, 0.5f);
        note.pivot = new Vector2(0f, 1f);
        note.sizeDelta = new Vector2(right - left, top - bottom);
        note.anchoredPosition = new Vector2(left, top) - space.rect.center;
        // Auto-size runs on the mesh update: still overflowing at the smallest size means the column is too short.
        var text = note.GetComponent<TMP_Text>();
        text.ForceMeshUpdate(true);
        return !text.isTextOverflowing;
    }

    /// <summary>The part of <paramref name="space"/>'s rect left visible by every mask above it and by the root
    /// canvas, in its own units; empty (negative size) when none is.</summary>
    internal static Rect VisibleRect(RectTransform space)
    {
        var r = space.rect;
        for (var t = space; t != null; t = t.parent as RectTransform)
        {
            var canvas = t.GetComponent<Canvas>();
            bool root = canvas != null && canvas.isRootCanvas;
            if (!root && t.GetComponent<RectMask2D>() == null && t.GetComponent<Mask>() == null)
                continue;
            var m = LocalRect(space, t);
            r = Rect.MinMaxRect(
                Mathf.Max(r.xMin, m.xMin),
                Mathf.Max(r.yMin, m.yMin),
                Mathf.Min(r.xMax, m.xMax),
                Mathf.Min(r.yMax, m.yMax)
            );
            if (root)
                break;
        }
        return r;
    }

    /// <summary>A rect's bounds in <paramref name="space"/>'s local units.</summary>
    internal static Rect LocalRect(Transform space, RectTransform rect)
    {
        rect.GetWorldCorners(Corners);
        Vector2 min = space.InverseTransformPoint(Corners[0]),
            max = min;
        for (int i = 1; i < 4; i++)
        {
            Vector2 p = space.InverseTransformPoint(Corners[i]);
            min = Vector2.Min(min, p);
            max = Vector2.Max(max, p);
        }
        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }

    private static readonly Vector3[] Corners = new Vector3[4];

    /// <summary>Runs only when the page opens, so the child search is fine here.</summary>
    private static Transform Build(PauseMenuControlsPage page, Transform parent)
    {
        // A rebind row's font and size, as InfoCell takes the row's (InfoCell.cs:134-139); found before the note
        // exists so it cannot match itself. The page's (header-sized) text only when the list has no rows yet.
        var row = page.GetComponentInChildren<PauseMenuRebindButton>(true);
        var source = row != null ? FirstFont(row.transform) : null;
        if (source == null)
            source = FirstFont(page.transform);
        var go = new GameObject(Name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        // Last: drawn over any backdrop the page has.
        go.transform.SetAsLastSibling();
        var text = go.AddComponent<TextMeshProUGUI>();
        if (source != null)
        {
            text.font = source.font;
            text.fontSize = source.fontSize;
            // The column is narrow: shrink to fit it rather than run past the page's edge.
            text.enableAutoSizing = true;
            text.fontSizeMax = source.fontSize;
            text.fontSizeMin = source.fontSize * 0.4f;
        }
        text.text = Text;
        text.color = InfoCell.Normal;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.alignment = TextAlignmentOptions.TopLeft;
        text.raycastTarget = false;
        return go.transform;
    }

    private static TMP_Text FirstFont(Transform root)
    {
        foreach (var t in root.GetComponentsInChildren<TMP_Text>(true))
            if (t.font != null)
                return t;
        return null;
    }
}
