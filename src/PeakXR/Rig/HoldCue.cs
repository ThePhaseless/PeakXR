using PeakXR.UI.Common;
using PeakXR.UI.Menu;
using PeakXR.UI.Spatial;
using UnityEngine;
using UnityEngine.UI;

namespace PeakXR.Rig;

/// <summary>
/// Small radial progress ring shown while the menu button is held toward a recenter, so the player sees that letting
/// go now pauses and holding on recenters. It sits just above the controller whose button is held, facing the eye
/// (no head-locked UI), and draws on top at the hand-UI order like the other rings at the hands. It wears the game's
/// own hold ring (the HUD's <c>UI_UseItemProgress</c> track and fill, A/UI_UseItemProgress.cs:7-9); before the HUD
/// exists (the title) the game's <c>UI_Ring_Thin</c>, else a generated ring, and it takes the HUD look once in game.
/// </summary>
internal sealed class HoldCue
{
    /// <summary>Above the controller, clear of the hand as you see it.</summary>
    private const float Above = 0.08f;

    /// <summary>Outer diameter in metres.</summary>
    private const float Size = 0.062f;

    private const float CanvasPixels = 100f;

    /// <summary>Hidden for the first part of a press so a quick tap (pause) shows nothing.</summary>
    private const float ShowAfter = 0.15f;

    private static readonly Color TrackColor = new(1f, 1f, 1f, 0.35f);
    private static readonly Color FillColor = new(1f, 0.93f, 0.78f, 0.9f);
    private static bool warned;

    private GameObject go;
    private Image track;
    private Image fill;
    private Transform parent;
    private GUIManager pickedFor;
    private bool fromHud;

    /// <summary>The ring is drawn (self-test vr.185).</summary>
    public bool Visible => go != null && go.activeSelf;

    /// <summary>Where the ring is (self-test vr.185).</summary>
    public Vector3 Position => go != null ? go.transform.position : default;

    /// <summary>The HUD's hold ring, the lookup <c>HandWidgetsRuntime</c> makes; null before the HUD exists.</summary>
    internal static UI_UseItemProgress HudRing()
    {
        var gui = GUIManager.instance;
        return gui != null && gui.hudCanvas != null
            ? gui.hudCanvas.GetComponentInChildren<UI_UseItemProgress>(true)
            : null;
    }

    /// <summary>Without the HUD's ring: the game's <c>UI_Ring_Thin</c>, else the generated ring.</summary>
    internal static Sprite FallbackRing()
    {
        var game = LoadingSpace.GameRingSprite();
        return game != null ? game : LoadingSpace.RingSprite();
    }

    /// <param name="hand">The controller whose menu button is held.</param>
    /// <param name="head">The eye the ring faces.</param>
    /// <param name="heldSeconds">Seconds the button has been down.</param>
    /// <param name="progress">0..1 toward the recenter.</param>
    public void Show(Transform hand, Transform head, float heldSeconds, float progress)
    {
        bool visible = hand != null && head != null && heldSeconds >= ShowAfter && progress < 1f;
        if (!visible)
        {
            if (go != null && go.activeSelf)
                go.SetActive(false);
            return;
        }
        if (go == null || parent != hand)
            Attach(hand);
        // One static read: a cue built at the title takes the HUD look in game.
        if (!fromHud && GUIManager.instance != pickedFor)
            Pick();
        if (!go.activeSelf)
            go.SetActive(true);
        var at = hand.position + Vector3.up * Above;
        go.transform.SetPositionAndRotation(at, SpatialRuntime.FaceEye(at, head.position));
        // Image re-meshes only when the value changes.
        fill.fillAmount = progress;
    }

    public void Destroy()
    {
        if (go != null)
            Object.Destroy(go);
    }

    private void Attach(Transform hand)
    {
        parent = hand;
        if (go == null)
            Build(hand);
        else
            go.transform.SetParent(hand, false);
        go.layer = hand.gameObject.layer;
    }

    private void Build(Transform hand)
    {
        go = new GameObject("PeakXR.RecenterCue", typeof(RectTransform));
        go.transform.SetParent(hand, false);
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        // Hand-UI order: over smoke and the player's own hand, under the comfort overlays.
        canvas.sortingOrder = PeakXR.Core.DrawOrder.HandUi;
        var rect = (RectTransform)go.transform;
        rect.sizeDelta = new Vector2(CanvasPixels, CanvasPixels);
        rect.localScale = Vector3.one * (Size / CanvasPixels);
        track = UIBuild.Child<Image>(rect, "Track");
        UIBuild.Stretch(track.rectTransform);
        fill = UIBuild.Child<Image>(rect, "Fill");
        UIBuild.Stretch(fill.rectTransform);
        fill.type = Image.Type.Filled;
        fill.fillMethod = Image.FillMethod.Radial360;
        fill.fillOrigin = (int)Image.Origin360.Top;
        fill.fillClockwise = true;
        fill.fillAmount = 0f;
        OnTop.Set(rect, true);
        Pick();
    }

    /// <summary>The HUD ring's sprites and colours, else <see cref="FallbackRing"/> in white and cream.</summary>
    private void Pick()
    {
        pickedFor = GUIManager.instance;
        var hud = HudRing();
        fromHud = hud != null && hud.empty != null && hud.fill != null;
        if (fromHud)
        {
            track.sprite = hud.empty.sprite;
            track.color = hud.empty.color;
            fill.sprite = hud.fill.sprite;
            fill.color = hud.fill.color;
        }
        else
        {
            track.sprite = fill.sprite = FallbackRing();
            track.color = TrackColor;
            fill.color = FillColor;
            // At the title there is no HUD yet; in game a miss means the HUD changed.
            if (pickedFor != null && !warned)
            {
                warned = true;
                Plugin.Log.LogWarning(
                    "[rig] the HUD has no UI_UseItemProgress; the hold rings use the fallback ring"
                );
            }
        }
        // The generated ring has no name.
        var source = fromHud ? "HUD UI_UseItemProgress" : track.sprite.name;
        Plugin.Log.LogInfo($"[rig] hold ring sprite: {(source.Length > 0 ? source : "generated")}");
    }
}
