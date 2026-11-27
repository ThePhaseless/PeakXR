using System.Reflection;
using HarmonyLib;
using PeakXR.Framework;
using PeakXR.VR;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PeakXR.UI.Settings;

/// <summary>
/// Shows <see cref="ControlsNote"/> each time the pause menu's Controls page opens (#209). That page
/// (A/PauseMenuControlsPage.cs:9) lists the game's keyboard and gamepad rebinds under its public
/// <c>controlsMenuButtonsParent</c> (:17). <c>OnEnable</c> (:38-44) ends in a layout rebuild (:86), so the postfix
/// sees the page laid out and rebuilds once more after adding the note.
/// </summary>
[HarmonyPatch]
internal static class ControlsNotePatch
{
    private static MethodBase TargetMethod() =>
        GameMember.Method(typeof(PauseMenuControlsPage), "OnEnable");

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
/// Placed by hand each time the page opens. <c>controlsMenuButtonsParent</c> is the page itself, which has no layout
/// group (the rows sit in list children with their own), so a note added to it kept a new rect's default place at the
/// page's centre, on top of the Crouch row (#209, vr.490).
/// </para>
/// </summary>
internal static class ControlsNote
{
    internal const string Name = "PeakXR_VRControlsNote";

    internal const string Text =
        "In VR these bindings are for keyboard and gamepad only. Your controller layout is in Settings, VR tab, VR Guide.";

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
        // The rows must be in place before the note measures the column they leave free.
        LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)page.transform);
        note.gameObject.SetActive(Place(page, (RectTransform)note));
    }

    /// <summary>Gap (page units) between the note and the Back button above it.</summary>
    private const float Gap = 12f;

    /// <summary>Puts the note under the Back and Restore buttons, as wide as they are and down to the lowest rebind
    /// row. False when the page has no such column (a layout this was not written for): the note then stays hidden
    /// instead of landing on a row.</summary>
    private static bool Place(PauseMenuControlsPage page, RectTransform note)
    {
        if (page.backButton == null || page.restoreAllButton == null)
            return false;
        var space = (RectTransform)page.transform;
        var back = LocalRect(space, (RectTransform)page.backButton.transform);
        var restore = LocalRect(space, (RectTransform)page.restoreAllButton.transform);
        float left = Mathf.Min(back.xMin, restore.xMin);
        float right = Mathf.Max(back.xMax, restore.xMax);
        float top = Mathf.Min(back.yMin, restore.yMin) - Gap;
        float bottom = top;
        foreach (var row in page.GetComponentsInChildren<PauseMenuRebindButton>())
        {
            var rect = LocalRect(space, (RectTransform)row.transform);
            bottom = Mathf.Min(bottom, rect.yMin);
            // A row under the buttons' column: no free column here.
            if (rect.xMin < right && rect.xMax > left && rect.yMin < top)
                return false;
        }
        if (right - left < 1f || top - bottom < 1f)
            return false;
        note.anchorMin = note.anchorMax = new Vector2(0.5f, 0.5f);
        note.pivot = new Vector2(0f, 1f);
        note.sizeDelta = new Vector2(right - left, top - bottom);
        note.anchoredPosition = new Vector2(left, top) - space.rect.center;
        return true;
    }

    /// <summary>A rect's bounds in <paramref name="space"/>'s local units.</summary>
    private static Rect LocalRect(Transform space, RectTransform rect)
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
        go.transform.SetAsFirstSibling();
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
