using System.Collections.Generic;
using System.Text;
using PeakXR.Core;
using PeakXR.UI.Common;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PeakXR.UI.World;

/// <summary>A part of a menu hidden under an opaque popup dimmer (<see cref="BackdropStrip.UpdateCover"/>): its canvas
/// group, whether the mod added it, and the alpha it had.</summary>
internal readonly record struct CoveredPart(CanvasGroup Group, bool Added, float Alpha);

/// <summary>One graphic hidden as a backdrop, with what it takes to show it again.</summary>
internal struct HiddenBackdrop
{
    public Graphic Graphic;

    /// <summary>The renderer alpha it had; negative for a mask graphic, hidden through <c>showMaskGraphic</c>.</summary>
    public float Alpha;

    /// <summary>Its renderer's <c>cullTransparentMesh</c> before it was hidden.</summary>
    public bool Cull;
    public bool Panel;

    /// <summary>A list row's strip: hidden with its row, never a card whose overlapping fills go with it.</summary>
    public bool Row;

    /// <summary>The zero-area mesh this hide added (null for a mask or one it already had).</summary>
    public HiddenMesh Mesh;
}

/// <summary>
/// Takes the flat-screen backdrops off a world-space menu, so its buttons, text and icons float in the scene with
/// depth: full-canvas dimmers become hard slabs on a world panel, and the panels behind content only framed it on a
/// monitor. Which graphic is which is decided by <see cref="BackdropRules"/> from its role in the canvas, never from
/// names or paths. Hidden through the canvas renderer alpha (or <c>showMaskGraphic</c> for a mask), so layout, masks
/// and the game's colour writes behave as before. Runs when a page opens or changes, not per frame.
/// </summary>
/// <remarks>
/// Raycasts stay vanilla: GraphicRaycaster skips a graphic whose <c>depth</c> is -1 (UnityEngine.UI
/// GraphicRaycaster.Raycast), and a renderer with <c>cullTransparentMesh</c> drops its alpha-0 mesh from the batch,
/// so a hidden graphic keeps its mesh in the batch (fully transparent) for as long as it is hidden, shrunk to a
/// zero-area triangle (<see cref="HiddenMesh"/>) so it costs no fill.
/// </remarks>
internal static class BackdropStrip
{
    private static readonly List<Graphic> graphics = new();
    private static readonly List<Rect> rects = new();
    private static readonly List<Rect> panelRects = new();
    private static readonly List<Transform> panelGroups = new();
    private static readonly List<TMP_Text> texts = new();
    private static readonly Vector3[] corners = new Vector3[4];
    private static readonly StringBuilder log = new();

    /// <summary>Hides every backdrop on the canvas not hidden yet, closed pages included so they never flash
    /// when they open. Panels and the text halo only when <paramref name="panels"/> is set. Two passes: dimmers and
    /// panels first, then the fills that belonged to a hidden panel (header bands, frames, card shadows, a tooltip
    /// card), wherever they sit in the hierarchy. <paramref name="scope"/> limits it to one subtree (a scrolled list's
    /// content); null scans the whole canvas.</summary>
    public static void Scan(TrackedCanvas t, bool panels, Transform scope = null)
    {
        Component root = scope != null ? scope : t.Canvas;
        Prune(t);
        var bounds = t.Rect.rect;
        if (bounds.width < 1f || bounds.height < 1f)
            return;
        root.GetComponentsInChildren(true, graphics);
        for (int i = 0; i < graphics.Count; i++)
            rects.Add(CanvasRect(t, graphics[i]));

        log.Clear();
        Pass(t, bounds, panels, parts: false);
        if (panels)
        {
            foreach (var h in t.Hidden)
            {
                // Row strips are no cards: as panels they hid whichever new rows happened to overlap them (the
                // last page's rows until their deferred Destroy), so a page kept the strips of rows that did not.
                if (!h.Panel || h.Row || h.Graphic == null)
                    continue;
                var pr = CanvasRect(t, h.Graphic);
                if (pr.width > 0f && pr.height > 0f)
                    panelRects.Add(pr);
                // The panel's parent groups its card; the canvas root would group everything.
                var group = h.Graphic.transform.parent;
                if (group != null && group != t.Rect && !panelGroups.Contains(group))
                    panelGroups.Add(group);
            }
            if (panelRects.Count > 0 || panelGroups.Count > 0)
                Pass(t, bounds, panels, parts: true);
            panelRects.Clear();
            panelGroups.Clear();
        }
        graphics.Clear();
        rects.Clear();

        var halos = panels && t.Hidden.Count > 0 ? Halo(t, root) : 0;
        if (log.Length > 0 || halos > 0)
            Plugin.Log.LogInfo(
                $"[ui.world] canvas '{t.Canvas.name}': hid {(log.Length > 0 ? log.ToString() : "nothing new")}; text halo on {halos} more"
            );
    }

    /// <summary>
    /// Called by the slow re-measure (0.5 s), never a hierarchy scan: keeps hidden graphics hidden when the game's own
    /// tweens reset their renderer alpha, and hides a dimmer that was off at scan time once it switches itself on.
    /// </summary>
    public static void Reassert(TrackedCanvas t)
    {
        foreach (var h in t.Hidden)
        {
            if (h.Graphic == null)
                continue;
            if (h.Alpha < 0f)
            {
                if (h.Graphic.TryGetComponent<Mask>(out var mask) && mask.showMaskGraphic)
                    mask.showMaskGraphic = false;
            }
            else if (h.Graphic.canvasRenderer.GetAlpha() > 0f)
                h.Graphic.canvasRenderer.SetAlpha(0f);
        }
        for (int i = t.PendingDimmers.Count - 1; i >= 0; i--)
        {
            var g = t.PendingDimmers[i];
            if (g == null)
                t.PendingDimmers.RemoveAt(i);
            else if (g.isActiveAndEnabled && g.canvasRenderer.GetAlpha() > 0f)
            {
                t.PendingDimmers.RemoveAt(i);
                if (IndexOf(t, g) < 0 && Hide(t, g, panel: false))
                    Plugin.Log.LogInfo(
                        $"[ui.world] canvas '{t.Canvas.name}': hid Dimmer '{g.name}' (switched on)"
                    );
            }
        }
    }

    /// <summary>
    /// A hidden dimmer that blacks out what is drawn before it on a monitor hides that in VR too: the quit confirm
    /// (PauseMenuMainPage.cs:169 opens ConfirmPage, whose Background (1)/BG is black at 0.96, over the ribbons) drew
    /// its X and OK over BACK and ACCOLADES, which still looked live while the invisible BG took their clicks. Each
    /// earlier sibling along the dimmer's parents gets a canvas group at alpha 0; raycasts are untouched, so clicks
    /// go where they went on a monitor. Per frame for a menu, allocation-free until the cover changes.
    /// </summary>
    /// <returns>True when what is covered changed (the plate needs a refit).</returns>
    public static bool UpdateCover(TrackedCanvas t)
    {
        Graphic cover = null;
        if (t.IsOpen)
            foreach (var h in t.Hidden)
            {
                var g = h.Graphic;
                // The last one wins: a popup's dimmer is scanned after the page it opens on.
                if (
                    !h.Panel
                    && h.Alpha >= 0f
                    && g != null
                    && g.isActiveAndEnabled
                    && BackdropRules.Covers(g.color.a * g.canvasRenderer.GetInheritedAlpha())
                )
                    cover = g;
            }
        if (cover == t.Cover)
            return false;
        Uncover(t);
        if (cover == null)
            return true;
        t.Cover = cover;
        var plate = t.Plate != null ? t.Plate.transform : null;
        for (var node = cover.transform; node != t.Rect && node.parent != null; node = node.parent)
        {
            var parent = node.parent;
            int index = node.GetSiblingIndex();
            for (int i = 0; i < index; i++)
            {
                var earlier = parent.GetChild(i);
                if (earlier == plate || !earlier.gameObject.activeSelf)
                    continue;
                bool added = !earlier.TryGetComponent<CanvasGroup>(out var group);
                if (added)
                    group = earlier.gameObject.AddComponent<CanvasGroup>();
                t.Covered.Add(new CoveredPart(group, added, group.alpha));
                group.alpha = 0f;
            }
        }
        Plugin.Log.LogInfo(
            $"[ui.world] canvas '{t.Canvas.name}': '{cover.name}' covers {t.Covered.Count} part(s) drawn before it"
        );
        return true;
    }

    /// <summary>Shows what <see cref="UpdateCover"/> hid.</summary>
    private static void Uncover(TrackedCanvas t)
    {
        foreach (var c in t.Covered)
        {
            if (c.Group == null)
                continue;
            c.Group.alpha = c.Added ? 1f : c.Alpha;
            if (c.Added)
                Object.Destroy(c.Group);
        }
        t.Covered.Clear();
        t.Cover = null;
    }

    /// <summary>Shows hidden graphics again (all, or only panels) and puts the text materials back. A value
    /// another system changed since (its own hide or show) is left as that system set it.</summary>
    public static void Restore(TrackedCanvas t, bool panelsOnly)
    {
        if (!panelsOnly)
            Uncover(t);
        for (int i = t.Hidden.Count - 1; i >= 0; i--)
        {
            var h = t.Hidden[i];
            if (panelsOnly && !h.Panel)
                continue;
            var g = h.Graphic;
            if (g != null)
            {
                if (h.Alpha < 0f)
                {
                    if (g.TryGetComponent<Mask>(out var mask) && !mask.showMaskGraphic)
                        mask.showMaskGraphic = true;
                }
                else
                {
                    if (g.canvasRenderer.GetAlpha() <= 0f)
                        g.canvasRenderer.SetAlpha(h.Alpha);
                    g.canvasRenderer.cullTransparentMesh = h.Cull;
                    HiddenMesh.Remove(h.Mesh);
                }
            }
            t.Hidden.RemoveAt(i);
        }
        // Rescanned under the new UI.MenuPanels (or on the next conversion).
        t.KeptPanels.Clear();
        if (!panelsOnly)
            t.PendingDimmers.Clear();
        for (int i = 0; i < t.HaloTexts.Count; i++)
            if (t.HaloTexts[i] != null)
                t.HaloTexts[i].fontSharedMaterial = t.HaloOriginals[i];
        t.HaloTexts.Clear();
        t.HaloOriginals.Clear();
    }

    private static void Pass(TrackedCanvas t, Rect bounds, bool panels, bool parts)
    {
        for (int i = 0; i < graphics.Count; i++)
        {
            var g = graphics[i];
            // Our own plate is a large flat fill under content, exactly what the rules hide: never judge it.
            if (g == t.Plate || g.TryGetComponent<PanelPart>(out _) || IndexOf(t, g) >= 0)
                continue;
            if (rects[i].width <= 0f)
            {
                RowStripReport.Judged(g, BackdropRole.Content, "no area", "kept", parts);
                continue;
            }
            var traits = Traits(i, bounds);
            if (parts)
            {
                traits.PanelShare = PanelShare(rects[i]);
                traits.InPanelGroup = InPanelGroup(g.transform);
            }
            var role = BackdropRules.Classify(traits, out var rule);
            if (role == BackdropRole.Content || (role == BackdropRole.Panel && !panels))
            {
                if (role == BackdropRole.Panel && !traits.RowBacking && !t.KeptPanels.Contains(g))
                    t.KeptPanels.Add(g);
                RowStripReport.Judged(g, role, rule, panels ? "kept" : "kept, panels shown", parts);
                continue;
            }
            // Switched off on its own (a selection highlight), or already hidden by another system: state, not ours.
            // A dimmer is watched instead, and hidden once it shows (Reassert).
            if (!g.enabled || !g.gameObject.activeSelf || g.canvasRenderer.GetAlpha() <= 0f)
            {
                RowStripReport.Judged(g, role, rule, "skipped, off or alpha 0", parts);
                if (role == BackdropRole.Dimmer && !t.PendingDimmers.Contains(g))
                    t.PendingDimmers.Add(g);
                continue;
            }
            bool hid = Hide(t, g, role == BackdropRole.Panel, traits.RowBacking);
            RowStripReport.Judged(g, role, rule, hid ? "hidden" : "skipped, already hidden", parts);
            if (!hid)
                continue;
            log.Append(log.Length == 0 ? "" : ", ")
                .Append(role)
                .Append(" '")
                .Append(g.name)
                .Append('\'');
        }
    }

    /// <summary>A graphic's rect in canvas pixels, not clipped to the canvas: a scroll list's viewport can reach past
    /// the canvas edge (the pause menu's settings list), and rows drawn there were skipped as "nothing left" and
    /// kept their strips. Zero for a graphic with no area.</summary>
    private static Rect CanvasRect(TrackedCanvas t, Graphic g)
    {
        g.rectTransform.GetWorldCorners(corners);
        Vector2 a = t.Rect.InverseTransformPoint(corners[0]);
        Vector2 b = t.Rect.InverseTransformPoint(corners[2]);
        var r = Rect.MinMaxRect(
            Mathf.Min(a.x, b.x),
            Mathf.Min(a.y, b.y),
            Mathf.Max(a.x, b.x),
            Mathf.Max(a.y, b.y)
        );
        return r.width > 0f && r.height > 0f ? r : Rect.zero;
    }

    private static BackdropTraits Traits(int i, Rect bounds)
    {
        var g = graphics[i];
        var r = rects[i];
        // Size on the canvas only (BackdropTraits): a graphic off the canvas is never a dimmer or a panel of its
        // own, but still goes with a hidden panel's group.
        var traits = new BackdropTraits
        {
            IsImage = g is Image or RawImage,
            WidthFraction =
                Mathf.Max(0f, Mathf.Min(r.xMax, bounds.xMax) - Mathf.Max(r.xMin, bounds.xMin))
                / bounds.width,
            HeightFraction =
                Mathf.Max(0f, Mathf.Min(r.yMax, bounds.yMax) - Mathf.Max(r.yMin, bounds.yMin))
                / bounds.height,
        };
        if (!traits.IsImage)
            return traits;
        traits.Interactive = g.GetComponentInParent<Selectable>(true) != null;
        traits.LiveTexture = g is RawImage raw && raw.texture is RenderTexture;
        traits.Gauge = g is Image { type: Image.Type.Filled };
        if (traits.Interactive || traits.LiveTexture || traits.Gauge)
            return traits;
        // A plain fill: no picture, or a 9-sliced or tiled panel sprite (ProceduralImage draws without one).
        traits.Flat = g is Image img
            ? img.sprite == null || img.type is Image.Type.Sliced or Image.Type.Tiled
            : ((RawImage)g).texture == null;
        traits.RowBacking = FillsRow(g.rectTransform);
        for (int j = i + 1; j < graphics.Count; j++)
            // Hierarchy order is draw order within one canvas: later graphics sit on top.
            if (rects[j].width > 0f && r.Contains(rects[j].center))
                traits.ContentAbove++;
        return traits;
    }

    /// <summary>Spans the settings row it sits in (SettingsCell's "Image": the row's strip). Measured in the row's own
    /// space, so a row the layout has not placed yet, or one off the canvas, is judged the same.</summary>
    private static bool FillsRow(RectTransform rt)
    {
        if (rt.parent is not RectTransform row || !row.TryGetComponent<SettingsUICell>(out _))
            return false;
        var r = rt.rect;
        var p = row.rect;
        return r.width >= 0.9f * p.width && r.height >= 0.9f * p.height;
    }

    /// <summary>Largest share of a hidden panel's area that <paramref name="r"/> covers, counting only panels it
    /// lies mostly inside.</summary>
    private static float PanelShare(Rect r)
    {
        float best = 0f;
        float area = r.width * r.height;
        foreach (var p in panelRects)
        {
            float w = Mathf.Min(r.xMax, p.xMax) - Mathf.Max(r.xMin, p.xMin);
            float h = Mathf.Min(r.yMax, p.yMax) - Mathf.Max(r.yMin, p.yMin);
            if (w <= 0f || h <= 0f || w * h < 0.5f * area)
                continue;
            best = Mathf.Max(best, w * h / (p.width * p.height));
        }
        return best;
    }

    private static bool InPanelGroup(Transform tr)
    {
        if (panelGroups.Count == 0)
            return false;
        for (var p = tr.parent; p != null; p = p.parent)
            if (panelGroups.Contains(p))
                return true;
        return false;
    }

    /// <summary>Hides one graphic. False when it was already hidden by someone else (nothing recorded).</summary>
    private static bool Hide(TrackedCanvas t, Graphic g, bool panel, bool row = false)
    {
        var h = new HiddenBackdrop
        {
            Graphic = g,
            Panel = panel,
            Row = row,
        };
        // A mask graphic at alpha 0 stops writing its stencil and would hide everything it masks.
        if (g.TryGetComponent<Mask>(out var mask))
        {
            if (!mask.showMaskGraphic)
                return false;
            h.Alpha = -1f;
            mask.showMaskGraphic = false;
        }
        else
        {
            var cr = g.canvasRenderer;
            h.Alpha = cr.GetAlpha();
            if (h.Alpha <= 0f)
                return false;
            h.Cull = cr.cullTransparentMesh;
            // Keeps the invisible mesh batched, so it keeps its depth and blocks or catches raycasts as before; the
            // mesh itself shrinks to nothing, so the GPU no longer blends a transparent quad over the view.
            cr.cullTransparentMesh = false;
            cr.SetAlpha(0f);
            h.Mesh = HiddenMesh.Add(g);
        }
        t.Hidden.Add(h);
        return true;
    }

    /// <summary>Text that sat on a panel now sits on the world: give it a halo. Text on a backing that stays (a
    /// button's ribbon, a row's plate) reads as it did and is left alone. Returns how many changed.</summary>
    private static int Halo(TrackedCanvas t, Component root)
    {
        int count = 0;
        root.GetComponentsInChildren(true, texts);
        foreach (var text in texts)
        {
            if (t.HaloTexts.Contains(text) || OnKeptBacking(t, text))
                continue;
            var original = TextHalo.Apply(text);
            if (original == null)
                continue;
            t.HaloTexts.Add(text);
            t.HaloOriginals.Add(original);
            count++;
        }
        texts.Clear();
        return count;
    }

    /// <summary>An image under the text (an ancestor, or the button's target graphic) is drawn and covers the text's
    /// centre. Structural, so a closed page is judged the same as an open one. A <see cref="CutPlate"/> of ours backs
    /// every text under it, wherever the text lies now: a row scrolled out of view is past the window's edge, but
    /// masked there, and on the plate whenever it can be seen.</summary>
    private static bool OnKeptBacking(TrackedCanvas t, TMP_Text text)
    {
        var rt = text.rectTransform;
        var centre = rt.TransformPoint(rt.rect.center);
        for (var p = rt.parent; p != null && p != t.Rect; p = p.parent)
        {
            if (
                p.TryGetComponent<CutPlate>(out var plate)
                && plate.enabled
                && plate.color.a >= 0.5f
                && plate.canvasRenderer.GetAlpha() >= 0.5f
            )
                return true;
            if (p.TryGetComponent<Image>(out var image) && Backs(image, centre))
                return true;
            if (
                p.TryGetComponent<Selectable>(out var selectable)
                && selectable.targetGraphic is Image target
                && Backs(target, centre)
            )
                return true;
        }
        return false;
    }

    private static bool Backs(Image image, Vector3 centre)
    {
        if (!image.enabled || image.color.a < 0.5f || image.canvasRenderer.GetAlpha() < 0.5f)
            return false;
        if (image.TryGetComponent<Mask>(out var mask) && !mask.showMaskGraphic)
            return false;
        var r = image.rectTransform;
        return r.rect.Contains(r.InverseTransformPoint(centre));
    }

    private static int IndexOf(TrackedCanvas t, Graphic g)
    {
        for (int i = 0; i < t.Hidden.Count; i++)
            if (t.Hidden[i].Graphic == g)
                return i;
        return -1;
    }

    /// <summary>Hidden graphics on shown pages that GraphicRaycaster would now skip (self-test: should be none).</summary>
    public static int Unraycastable(TrackedCanvas t)
    {
        int count = 0;
        foreach (var h in t.Hidden)
        {
            var g = h.Graphic;
            if (
                g != null
                && h.Alpha >= 0f
                && g.raycastTarget
                && g.isActiveAndEnabled
                && (g.canvasRenderer.cull || g.depth == -1)
                // Culled by a scroll view's mask (the VR tab's rows past its viewport): out of view, nothing to block.
                && !(g.canvasRenderer.cull && g.GetComponentInParent<RectMask2D>() != null)
            )
                count++;
        }
        return count;
    }

    /// <summary>Forgets graphics and texts destroyed with their page.</summary>
    private static void Prune(TrackedCanvas t)
    {
        t.Hidden.RemoveAll(h => h.Graphic == null);
        t.KeptPanels.RemoveAll(g => g == null);
        for (int i = t.HaloTexts.Count - 1; i >= 0; i--)
            if (t.HaloTexts[i] == null)
            {
                t.HaloTexts.RemoveAt(i);
                t.HaloOriginals.RemoveAt(i);
            }
    }
}
