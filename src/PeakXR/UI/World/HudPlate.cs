using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using UnityEngine;
using UnityEngine.UI;

namespace PeakXR.UI.World;

/// <summary>
/// Layout and dark plate of HUD parts lifted into a <see cref="HudBox"/> (the wrist display, the top-of-view stamina
/// meter). The stamina bar is translucent: over the forearm's sleeve or bright sky it read as sunk into what is behind.
/// The layout follows the stamina bar's frame, the plate hugs the graphics drawn now.
/// </summary>
internal sealed class HudPlate
{
    /// <summary>Plate margin round the parts, in HUD pixels.</summary>
    internal const float Pad = 14f;
    private const float Opacity = 0.85f;
    private static readonly Vector3[] corners = new Vector3[4];

    /// <summary>Every graphic under the box, shown or not, refilled when a group shows or hides: the plate hugs the
    /// ones drawn now. The groups' own rects reserve room for parts that are mostly hidden (extra stamina, affliction
    /// segments, the morale text, the numb mushrooms at alpha 0), which left the plate far wider and taller than the
    /// bar. Stencil-only masks are left out (<see cref="PointerHitRule.MaskOnly"/>).</summary>
    private readonly List<Graphic> graphics = new();
    private int signature;

    /// <summary>How often <see cref="Fit"/> reads the graphics again on a polled plate.</summary>
    private const float PollSeconds = 0.05f;
    private readonly bool polled;
    private float pollAt;
    private int measuredMask;

    /// <summary>Children of the box when <see cref="graphics"/> was filled: a part added later refills it.</summary>
    private int measuredChildren;

    /// <param name="polled">Read the graphics every <see cref="PollSeconds"/> instead of every frame: the top meter,
    /// whose 81 graphics cost 0.2 ms a frame (#6). The wrist plate reads them every frame.</param>
    public HudPlate(bool polled = false) => this.polled = polled;

    public Image Plate { get; private set; }

    /// <summary>Layout centre and width in box pixels: the stamina bar's frame, else the groups' bounds. Until
    /// something is measured, about the width of the stamina bar, never 1 px (a screen-sized panel).</summary>
    public Vector2 Center;
    public float Span = 400f;

    /// <summary>Size of the moved groups' rects (self-test).</summary>
    public Vector2 GroupsSize;

    /// <summary>Puts the plate first in <paramref name="box"/> (a new box after a scene change gets a new plate);
    /// <see cref="Measure"/> fits it. Drawn on top with the box, under the parts.</summary>
    public void Ensure(RectTransform box)
    {
        if (Plate == null || Plate.transform.parent != box)
        {
            var go = new GameObject(
                box.name + "Plate",
                typeof(RectTransform),
                typeof(CanvasRenderer),
                typeof(Image),
                typeof(PanelPart)
            );
            go.layer = box.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(box, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            Plate = go.GetComponent<Image>();
            Plate.sprite = PlateSprite();
            Plate.type = Image.Type.Sliced;
            Plate.raycastTarget = false;
            var c = MenuBackplate.Color;
            Plate.color = new Color(c.X, c.Y, c.Z, Opacity);
        }
        Plate.transform.SetAsFirstSibling();
    }

    private static bool spriteFallbackLogged;

    /// <summary>The stamina bar's own track sprite (<c>StaminaBar.backing</c>, A/StaminaBar.cs:10), so the plate's edge
    /// matches the bar's shape; PeakXR's rounded square when it is missing or has no 9-slice border (it would
    /// stretch).</summary>
    private static Sprite PlateSprite()
    {
        var gui = GUIManager.instance;
        var backing = gui != null && gui.bar != null ? gui.bar.backing : null;
        var sprite = backing != null ? backing.sprite : null;
        if (sprite != null && sprite.border != Vector4.zero)
            return sprite;
        if (!spriteFallbackLogged)
        {
            spriteFallbackLogged = true;
            Plugin.Log.LogInfo(
                "[ui.world] StaminaBar.backing missing or not 9-sliced: HUD plates use PeakXR's plate"
            );
        }
        return BackplateView.PlateSprite();
    }

    /// <summary>A group showed or hid, or a part was added since the last <see cref="Measure"/>.</summary>
    public bool Stale(RectTransform box) =>
        ShownMask(box) != measuredMask || box.childCount != measuredChildren;

    /// <summary>Measures the moved groups that are shown: the box itself is HUD-sized and would make the span the
    /// whole HUD. Runs on apply and when a group shows or hides (the dying bar), not every frame.
    /// <paramref name="restWidth"/> is the frame's sizeDelta width with no affliction overflow, 0 for as drawn.</summary>
    public void Measure(RectTransform box, RectTransform frame, float restWidth)
    {
        measuredMask = ShownMask(box);
        bool any = false;
        var bounds = default(Bounds);
        var plate = Plate != null ? Plate.transform : null;
        for (int i = 0; i < box.childCount; i++)
        {
            var child = box.GetChild(i);
            if (!child.gameObject.activeSelf || child == plate)
                continue;
            var b = RectTransformUtility.CalculateRelativeRectTransformBounds(box, child);
            if (any)
                bounds.Encapsulate(b);
            else
                bounds = b;
            any = true;
        }
        if (any)
            GroupsSize = bounds.size;
        layoutFrame = frame;
        if (!Layout(box, restWidth) && any)
        {
            // No bar in the box (spectating moves it to the friend's nameplate): the hotbar groups set the layout.
            Center = bounds.center;
            Span = Mathf.Max(1f, bounds.size.x);
        }
        box.GetComponentsInChildren(true, graphics);
        // The bar's OutlineMask (Image + Mask, showMaskGraphic off) spans 1214 px round the 614 px frame it clips and
        // drew the plate twice the bar's length. The game never toggles these masks, so they are dropped here, once.
        graphics.RemoveAll(PointerHitRule.MaskOnly);
        measuredChildren = box.childCount;
        signature = 0;
        pollAt = 0f;
        Fit(box);
    }

    /// <summary>The stamina bar's frame (A/StaminaBar.cs:135) that <see cref="Layout"/> follows.</summary>
    private RectTransform layoutFrame;

    /// <summary>Sets <see cref="Center"/> and <see cref="Span"/> from the stamina bar's frame, the bar the player
    /// reads, so the width setting is its width and the anchor its centre, and nothing jumps when a part shows. Call
    /// it every frame: the game's BarGroup is a VerticalLayoutGroup (LowerLeft, spacing 7) that lifts the bar 52 px
    /// while ExtraStaminaBar shows (A/StaminaBar.cs:146) and drops it when that bar hides (:176-177, :197). That is
    /// no group of the box showing or hiding, so a centre kept from <see cref="Measure"/> left the bar 9 mm under
    /// the wrist anchor (ui.05). The groups' rects also hold the frame's 1214 px stencil mask (Bar/OutlineMask),
    /// which drew the bar half as wide and off-centre, so the frame alone sets the layout. Measured at rest:
    /// afflictions past full (statusSum &gt; 1) widen the frame (A/StaminaBar.cs:135), which kept the bar short and
    /// off the anchor once they ebbed (VR run 7). <paramref name="restWidth"/> is the frame's sizeDelta width with
    /// no affliction overflow, 0 for as drawn. False, leaving the layout as it was, when the frame is not shown in
    /// the box.</summary>
    public bool Layout(RectTransform box, float restWidth)
    {
        var frame = layoutFrame;
        if (frame == null || !frame.gameObject.activeInHierarchy || !frame.IsChildOf(box))
            return false;
        var r = frame.rect;
        var (lo, hi) = WristHud.FrameAtRest(
            r.xMin,
            r.xMax,
            frame.pivot.x,
            restWidth > 0f ? frame.sizeDelta.x - restWidth : 0f
        );
        Vector2 a = box.InverseTransformPoint(frame.TransformPoint(new Vector3(lo, r.yMin)));
        Vector2 b = box.InverseTransformPoint(frame.TransformPoint(new Vector3(hi, r.yMax)));
        Center = (a + b) * 0.5f;
        Span = Mathf.Max(1f, Mathf.Abs(b.x - a.x));
        return true;
    }

    /// <summary>Fits the plate to the graphics drawn now. Each frame folds their visibility, size and local position
    /// into a signature (no allocation, no world corners), in <see cref="MenuBackplate.FoldPixels"/> steps: the
    /// stamina fill's per-frame lerp (A/StaminaBar.cs:126) re-measures once per step, not every frame.
    /// shortcut: a parent moving with no graphic under it changing is missed until the next change; fold parent
    /// positions in if a part ever slides that way.</summary>
    public void Fit(RectTransform box)
    {
        if (Plate == null)
            return;
        // Reading 81 graphics' state took 0.2 ms a frame on the top meter (#6): a plate 50 ms behind a bar that
        // grows is not seen, and a part that shows or hides is measured at once (Stale).
        if (polled)
        {
            float now = Time.unscaledTime;
            if (now < pollAt)
                return;
            pollAt = now + PollSeconds;
        }
        int sig = MenuBackplate.FoldStart;
        for (int i = 0; i < graphics.Count; i++)
        {
            var g = graphics[i];
            bool drawn = Drawn(g);
            var r = drawn ? g.rectTransform.rect : default;
            var at = drawn ? g.rectTransform.localPosition : default;
            sig = MenuBackplate.Fold(sig, drawn, at.x + r.x, at.y + r.y, r.width, r.height);
        }
        if (sig == signature)
            return;
        signature = sig;

        var min = new System.Numerics.Vector2(float.MaxValue);
        var max = new System.Numerics.Vector2(float.MinValue);
        for (int i = 0; i < graphics.Count; i++)
        {
            var g = graphics[i];
            if (!Drawn(g) || !Visible(box, g, out var lo, out var hi))
                continue;
            min = System.Numerics.Vector2.Min(min, lo);
            max = System.Numerics.Vector2.Max(max, hi);
        }
        bool any = MenuBackplate.Fit(min, max, Pad, out var center, out var size);
        if (any)
        {
            var rt = Plate.rectTransform;
            rt.anchoredPosition = new Vector2(center.X, center.Y);
            rt.sizeDelta = new Vector2(size.X, size.Y);
        }
        if (Plate.gameObject.activeSelf != any)
            Plate.gameObject.SetActive(any);
    }

    /// <summary>A graphic of the parts that reaches the screen: shown, enabled, not faded out by its colour or a
    /// canvas group, and not empty. The plate never counts.</summary>
    private bool Drawn(Graphic g) =>
        g != null
        && g != Plate
        && g.isActiveAndEnabled
        && g.color.a >= 0.01f
        && g.canvasRenderer.GetAlpha() * g.canvasRenderer.GetInheritedAlpha() > 0.01f
        && g.rectTransform.rect.width > 0.5f
        && g.rectTransform.rect.height > 0.5f;

    /// <summary>Box-space bounds of what <paramref name="g"/> can draw: its rect cut to every Mask and RectMask2D above
    /// it. While stamina is infinite (god mode, a sugar rush) it keeps climbing past 1 (CharacterData.cs:449 refuses
    /// the clamp), the fill's rect with it (A/StaminaBar.cs:112,126), and the plate ran several bar lengths past the
    /// frame though the bar's back (MaxStamina/Back, a Mask) shows none of it. Menu measuring uses the same rule
    /// (<see cref="WorldCanvases.Clip"/>): rows scrolled out of a list's viewport draw nothing. As in UGUI's
    /// MaskUtilities, masks above a canvas that sorts on its own (an open dropdown list) do not cut it. False when
    /// nothing is left.</summary>
    internal static bool Visible(
        RectTransform box,
        Graphic g,
        out System.Numerics.Vector2 min,
        out System.Numerics.Vector2 max
    )
    {
        BoxRect(box, g.rectTransform, out min, out max);
        for (var p = g.rectTransform.parent; p != null && p != box; p = p.parent)
        {
            if (p is RectTransform clip && Clips(clip))
            {
                BoxRect(box, clip, out var lo, out var hi);
                if (!MenuBackplate.ClipTo(ref min, ref max, lo, hi))
                    return false;
            }
            if (
                p.TryGetComponent<Canvas>(out var own)
                && own.isActiveAndEnabled
                && own.overrideSorting
            )
                break;
        }
        return true;
    }

    private static bool Clips(RectTransform t) =>
        (t.TryGetComponent<Mask>(out var mask) && mask.MaskEnabled())
        || (t.TryGetComponent<RectMask2D>(out var rect) && rect.isActiveAndEnabled);

    private static void BoxRect(
        RectTransform box,
        RectTransform rt,
        out System.Numerics.Vector2 min,
        out System.Numerics.Vector2 max
    )
    {
        rt.GetWorldCorners(corners);
        Vector2 a = box.InverseTransformPoint(corners[0]);
        Vector2 b = box.InverseTransformPoint(corners[2]);
        min = Vector2.Min(a, b).N();
        max = Vector2.Max(a, b).N();
    }

    private int ShownMask(RectTransform box)
    {
        int mask = 0;
        int n = Mathf.Min(box.childCount, 31);
        var plate = Plate != null ? Plate.transform : null;
        for (int i = 0; i < n; i++)
        {
            var child = box.GetChild(i);
            if (child != plate && child.gameObject.activeSelf)
                mask |= 1 << i;
        }
        return mask;
    }
}

/// <summary>Marks a graphic of ours that <see cref="BackdropStrip"/> must leave alone: a plate, or a scroll
/// viewport's invisible hit area.</summary>
internal sealed class PanelPart : MonoBehaviour { }
