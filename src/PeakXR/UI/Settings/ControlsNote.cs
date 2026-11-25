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
/// A VR-only line at the top of the Controls page: its bindings do nothing on the controllers, and the controller
/// layout lives in the VR Guide. No button and no <see cref="Selectable"/>, so the page's first selection
/// (PauseMenuControlsPage.cs:126-139) and its rebind list stay the game's own.
/// </summary>
internal static class ControlsNote
{
    internal const string Name = "PeakXR_VRControlsNote";

    internal const string Text =
        "In VR these bindings are for keyboard and gamepad only. Your controller layout is in Settings, VR tab, VR Guide.";

    internal static void Show(PauseMenuControlsPage page)
    {
        var parent = page.controlsMenuButtonsParent;
        if (parent == null)
            return;
        var note = parent.Find(Name);
        if (!VRSession.Active)
        {
            if (note != null)
                note.gameObject.SetActive(false);
            return;
        }
        if (note == null)
            note = Build(page, parent);
        note.gameObject.SetActive(true);
        LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)page.transform);
    }

    /// <summary>Runs only when the page opens, so the child search is fine here.</summary>
    private static Transform Build(PauseMenuControlsPage page, Transform parent)
    {
        // A rebind row's font and size, as InfoCell takes the row's (InfoCell.cs:134-139); found before the note
        // exists so it cannot match itself. The page's (header-sized) text only when the list has no rows yet.
        var source = FirstFont(parent);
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
        }
        text.text = Text;
        text.color = InfoCell.Normal;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.alignment = TextAlignmentOptions.TopLeft;
        text.raycastTarget = false;
        var layout = go.AddComponent<LayoutElement>();
        layout.flexibleWidth = 1f;
        layout.minHeight = text.fontSize * 2.5f;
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
