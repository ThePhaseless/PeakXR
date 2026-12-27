using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Rig;
using PeakXR.Social;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace PeakXR.UI.World;

/// <summary>Every canvas the game authors has a CanvasScaler, so its OnEnable is a generic
/// "canvas became active" hook. UnityEngine.UI CanvasScaler.OnEnable (protected override).</summary>
[HarmonyPatch(typeof(CanvasScaler), "OnEnable")]
internal static class CanvasScalerEnablePatch
{
    private static void Postfix(CanvasScaler __instance) =>
        WorldCanvases.Track(__instance.GetComponent<Canvas>());
}

/// <summary>Windows inside an always-active canvas (passport, boarding pass) re-spawn in front of the
/// head when opened. A/MenuWindow.cs:80 <c>internal virtual void Open()</c>.</summary>
[HarmonyPatch]
internal static class MenuWindowOpenPatch
{
    private static MethodBase TargetMethod() => GameMember.Method(typeof(MenuWindow), "Open");

    // The window may sit on a parent of its canvas (PassportManager) or inside it (EndScreen).
    private static void Postfix(MenuWindow __instance)
    {
        var canvas = __instance.GetComponentInParent<Canvas>();
        if (canvas == null)
            canvas = __instance.GetComponentInChildren<Canvas>(true);
        WorldCanvases.Reopen(canvas);
    }
}

/// <summary>Nested canvases spawned at runtime (dropdown lists and their blockers) must raycast through
/// the laser camera too. With the headset off the head camera draws the window instead
/// (<see cref="DesktopMirror.Flat"/>) and the laser is hidden, so a mouse click lands under the cursor (#132).
/// UnityEngine.UI GraphicRaycaster.eventCamera getter.</summary>
[HarmonyPatch(typeof(GraphicRaycaster), nameof(GraphicRaycaster.eventCamera), MethodType.Getter)]
internal static class EventCameraPatch
{
    // m_Canvas: the raycaster's own cached canvas, filled by the getter before this postfix runs.
    private static void Postfix(Canvas ___m_Canvas, ref Camera __result)
    {
        var flat = DesktopMirror.Flat;
        var camera = flat != null ? flat : LaserPointer.EventCamera;
        if (!UIWorldRuntime.Ready || __result == camera)
            return;
        if (___m_Canvas != null && WorldCanvases.IsConverted(___m_Canvas.rootCanvas))
            __result = camera;
    }
}

/// <summary>A world panel in the headset takes only the laser: a mouse has nothing to aim at, and through the laser's
/// 1 degree camera its click would land where the laser rests (#132). UnityEngine.UI GraphicRaycaster.Raycast.</summary>
[HarmonyPatch(
    typeof(GraphicRaycaster),
    nameof(GraphicRaycaster.Raycast),
    typeof(PointerEventData),
    typeof(List<RaycastResult>)
)]
internal static class LaserOnlyRaycastPatch
{
    private static bool mouseIgnoredLogged;

    private static bool Prefix(
        GraphicRaycaster __instance,
        PointerEventData eventData,
        Canvas ___m_Canvas
    )
    {
        if (
            !UIWorldRuntime.Ready
            || eventData.pointerId == LaserPointer.PointerId
            || DesktopMirror.Flat != null
        )
            return true;
        // m_Canvas is the raycaster's own cache of this same lookup, filled by its canvas getter (#6).
        var canvas = ___m_Canvas != null ? ___m_Canvas : __instance.GetComponent<Canvas>();
        if (canvas == null || !WorldCanvases.IsConverted(canvas.rootCanvas))
            return true;
        // A click that does nothing on a panel in view says why, once: a press with no panel up is just a press.
        if (
            !mouseIgnoredLogged
            && LaserPointer.Showing
            && Mouse.current is { } mouse
            && mouse.leftButton.wasPressedThisFrame
        )
        {
            mouseIgnoredLogged = true;
            Plugin.Log.LogInfo(
                "[ui.world] mouse ignored on a world panel with the headset on: use the laser"
            );
        }
        return false;
    }
}

/// <summary>Status-effect quads, made head-locked; <see cref="StatusOverlays"/> then poses them per eye.
/// A/CameraQuad.cs:11 <c>private void LateUpdate()</c>.</summary>
[HarmonyPatch]
internal static class CameraQuadPatch
{
    private static MethodBase TargetMethod() => GameMember.Method(typeof(CameraQuad), "LateUpdate");

    private static bool Prefix(CameraQuad __instance)
    {
        // The rig's head can be gone for a frame around a scene load: vanilla places the quad then.
        var rig = VRRig.Instance;
        if (!UIWorldRuntime.Ready || rig == null || rig.Head == null)
            return true;
        try
        {
            StatusOverlays.Place(
                __instance.transform,
                rig,
                UIWorldFeature.Settings.StatusOverlays.Value
            );
            return false;
        }
        catch (System.Exception e)
        {
            PatchGuard.Fail<UIWorldFeature>(e);
            return true;
        }
    }
}

/// <summary>Name tags are placed by WorldToScreenPoint, meaningless in stereo; put each tag at the
/// player's head in the world instead. A/UIPlayerNames.cs:46 <c>UpdateName</c> (screen projection at L57), called from
/// A/IsLookedAt.cs:35-49 <c>Update</c>.</summary>
[HarmonyPatch]
internal static class PlayerNamePatch
{
    private static MethodBase TargetMethod() =>
        GameMember.Method(typeof(UIPlayerNames), nameof(UIPlayerNames.UpdateName));

    private static void Postfix(UIPlayerNames __instance, int index, Vector3 position)
    {
        if (!UIWorldRuntime.Ready || Character.localCharacter == null)
            return;
        var names = __instance.playerNameText;
        if (index < 0 || index >= names.Length || names[index] == null)
            return;

        // IsLookedAt.Update calls this before UIWorldRuntime refreshes Ready in LateUpdate; VR may have stopped since.
        var rig = VRRig.Instance;
        var head = rig != null ? rig.Head : null;
        if (head == null)
            return;
        var tag = names[index].transform;
        var toTag = position - head.position;
        var distance = toTag.magnitude;
        if (distance < 0.01f)
            return;
        tag.SetPositionAndRotation(position, Quaternion.LookRotation(toTag, Vector3.up));

        // Roughly constant angular size: grows with distance beyond a metre.
        var size = UIWorldFeature.Settings.NameTagScale.Value * 0.0006f * Mathf.Max(1f, distance);
        var parent = tag.parent != null ? tag.parent.lossyScale.x : 1f;
        var s = Mathf.Abs(parent) > 1e-6f ? size / parent : size;
        tag.localScale = new Vector3(s, s, s);
    }
}

/// <summary>A landing squashes the default reticle to a 40x10 px bar for 0.33 s. At the hand, where the reticle is
/// enlarged, that read as a bar over 7 degrees wide (#431), so it is left out there; the flat game and the other
/// reticle modes keep it. A/GUIManager.cs:773 <c>public void ReticleLand()</c>.</summary>
[HarmonyPatch]
internal static class ReticleLandPatch
{
    private static MethodBase TargetMethod() =>
        GameMember.Method(typeof(GUIManager), nameof(GUIManager.ReticleLand));

    private static bool Prefix() => !HandReticle.Takes;
}

/// <summary>In VR no keyboard key glyph shows: the game keeps its KeyboardMouse scheme under VR
/// (ZC/InputHandler.cs:36, default InputScheme.cs:5), so every <c>InputIcon</c> draws a keycap sprite, and only the HUD
/// parts ui.spatial moves hid theirs (SpatialBox). The dying bar's give-up "E", the hotbar's 1-4 and the guidebook's
/// [INTERACT] tags still drew. The one exception is the dying bar's give-up key, which names the VR chord
/// (<c>GiveUpHold.Prompt</c>, #437; the grip alone with <c>Social.GiveUpGuard</c> off) so a passed-out player is told
/// what to hold; GUIManager.cs:118 <c>dyingBarObject</c>,
/// toggled at :606. A/InputIcon.cs:103 <c>SetText</c> (on enable and every scheme change through OnDeviceChange :54;
/// since game 3.2.0 GUIManager.RefreshInventoryInputIcons also calls it for the hotbar),
/// A/InLineInputPrompts.cs:45 <c>UpdateText</c> (writes sprite tags into the text, :67).</summary>
[HarmonyPatch]
internal static class InputGlyphPatch
{
    private static MethodInfo iconChange;
    private static MethodInfo inlineText;

    /// <summary>The give-up text and its own layout, put back for the monitor: its box is one keycap wide, so the
    /// chord's words broke after every letter or two and ran down over the stamina bar's icons.</summary>
    private static TMPro.TMP_Text giveUpText;
    private static TMPro.TextWrappingModes keyWrapping;
    private static TMPro.TextAlignmentOptions keyAlignment;
    private static Vector2 keySize;
    private static Vector2 keyPlace;
    private static Color keyColor;
    private static TMPro.TMP_FontAsset keyFont;
    private static Material keyMaterial;
    private static float keyFontSize;
    private static bool keyAutoSize;

    /// <summary>The chord's letters (HUD px): over <c>ReadableText.MinDegrees</c> on the wrist.</summary>
    private const float ChordSize = 28f;

    /// <summary>Space (HUD px) between the game's "give up" and the chord: a keycap brings its own, letters do not.</summary>
    private const float ChordGap = 14f;

    private static System.Collections.Generic.IEnumerable<MethodBase> TargetMethods()
    {
        yield return iconChange = GameMember.Method(typeof(InputIcon), "SetText");
        yield return inlineText = GameMember.Method(typeof(InLineInputPrompts), "UpdateText");
    }

    private static void Postfix(MonoBehaviour __instance)
    {
        if (!__instance.TryGetComponent(out TMPro.TMP_Text text))
            return;
        if (!UIWorldRuntime.Ready)
        {
            if (giveUpText != null && text == giveUpText)
                RestoreKey();
            return;
        }
        if (__instance is InputIcon)
        {
            // The dying bar's give-up key (holding interact, Character.cs:1219) names the VR chord instead (#437);
            // with Social.GiveUpGuard off a single grip is interact again, so it names the grip.
            var gui = GUIManager.instance;
            bool giveUp =
                gui != null
                && gui.dyingBarObject != null
                && __instance.transform.IsChildOf(gui.dyingBarObject.transform);
            if (giveUp)
                WriteChord(
                    text,
                    SocialConfig.Instance.GiveUpGuard
                        ? GiveUpHold.Prompt
                        : ControllerLabels.Glyph(VRControl.Grip)
                );
            text.enabled = giveUp;
            return;
        }
        var s = text.text;
        if (s == null)
            return;
        int at;
        bool cut = false;
        while ((at = s.IndexOf("<sprite", System.StringComparison.Ordinal)) >= 0)
        {
            int end = s.IndexOf('>', at);
            s = end < 0 ? s.Remove(at) : s.Remove(at, end - at + 1);
            cut = true;
        }
        if (cut)
            text.text = s;
    }

    /// <summary>The chord in the keycap's place, in a box as wide as its words, so the plate behind the bar covers it.</summary>
    private static void WriteChord(TMPro.TMP_Text text, string chord)
    {
        var box = text.rectTransform;
        if (text != giveUpText)
        {
            giveUpText = text;
            keyWrapping = text.textWrappingMode;
            keyAlignment = text.alignment;
            keySize = box.sizeDelta;
            keyPlace = box.anchoredPosition;
            keyColor = text.color;
            keyFont = text.font;
            keyMaterial = text.fontSharedMaterial;
            keyFontSize = text.fontSize;
            keyAutoSize = text.enableAutoSizing;
        }
        // The keycap's font only carries glyphs of keys; the words take the one of the "give up" beside them.
        foreach (var label in box.parent.GetComponentsInChildren<TMPro.TMP_Text>(true))
        {
            if (label == text)
                continue;
            text.font = label.font;
            text.fontSharedMaterial = label.fontSharedMaterial;
            break;
        }
        text.enableAutoSizing = false;
        text.fontSize = ChordSize;
        text.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
        text.alignment = TMPro.TextAlignmentOptions.MidlineLeft;
        text.color = Color.white;
        text.text = chord;
        var size = text.GetPreferredValues(chord);
        var grown = size - keySize;
        box.sizeDelta = size;
        box.anchoredPosition =
            keyPlace
            + new Vector2(grown.x * box.pivot.x + ChordGap, grown.y * (box.pivot.y - 0.5f));
    }

    private static void RestoreKey()
    {
        var box = giveUpText.rectTransform;
        giveUpText.textWrappingMode = keyWrapping;
        giveUpText.alignment = keyAlignment;
        giveUpText.color = keyColor;
        giveUpText.font = keyFont;
        giveUpText.fontSharedMaterial = keyMaterial;
        giveUpText.enableAutoSizing = keyAutoSize;
        giveUpText.fontSize = keyFontSize;
        box.sizeDelta = keySize;
        box.anchoredPosition = keyPlace;
        giveUpText = null;
    }

    /// <summary>Runs every active glyph's own update again when the VR UI starts or stops: hidden for the headset,
    /// the game's own keycaps back for the monitor.</summary>
    internal static void Refresh()
    {
        if (iconChange == null || inlineText == null)
            return;
        var scheme = new object[]
        {
            Zorro.ControllerSupport.InputHandler.GetCurrentUsedInputScheme(),
        };
        foreach (var icon in Object.FindObjectsByType<InputIcon>(FindObjectsSortMode.None))
            iconChange.Invoke(icon, scheme);
        foreach (
            var inline in Object.FindObjectsByType<InLineInputPrompts>(FindObjectsSortMode.None)
        )
            inlineText.Invoke(inline, scheme);
    }
}
