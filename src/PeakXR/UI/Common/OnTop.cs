using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace PeakXR.UI.Common;

/// <summary>
/// The rule for UI at the player's own hands (wheels, wrist display, friend feed): draw it without the depth test, so
/// the hand, forearm and held item it belongs to never cover or cut it, and sort it at <see cref="DrawOrder.HandUi"/>,
/// after smoke but under the comfort overlays. Small hand UI showing through a wall the hand is pressed against is
/// the accepted cost. A material modifier rather than a swapped material: the game keeps owning the graphic's
/// material, the mask stencil (applied before this) is kept, and TMP text runs it too
/// (TMP_MaterialManager.GetMaterialForRendering calls every IMaterialModifier). UI shaders read their ZTest from
/// unity_GUIZTestMode: https://support.unity.com/hc/en-us/articles/115000531226-What-is-the-value-of-shader-ZTest-mode-unity-GUIZTestMode
/// </summary>
internal sealed class OnTop : MonoBehaviour, IMaterialModifier
{
    private static readonly Dictionary<(Material, CompareFunction), Material> Clones = new();
    private static readonly List<Graphic> Scratch = new();

    private Graphic graphic;
    private bool on,
        wall,
        covered;

    /// <summary>Why a graphic's depth test is set.</summary>
    private enum Reason
    {
        HandUi,
        Wall,
        Covered,
    }

    /// <summary>The depth test this graphic draws with, null for its material's own. An open guidebook in front wins: its
    /// pages write depth, so the test lets them hide exactly what is behind them.</summary>
    private CompareFunction? Test =>
        covered ? CompareFunction.LessEqual
        : on || wall ? CompareFunction.Always
        : null;

    /// <summary>Turns drawing on top on or off for every graphic under <paramref name="root"/>, inactive ones
    /// included. Call again after the game adds children (a new feed row).</summary>
    public static void Set(Transform root, bool onTop)
    {
        Mark(root, onTop, Reason.HandUi);
        // Off means back to the game, which gets no depth test of ours either.
        if (!onTop)
            Cover(root, false);
        // Graphics added behind the open guidebook join the rest there.
        else if (root != null && root.TryGetComponent<OnTop>(out var box) && box.covered)
            Mark(root, true, Reason.Covered);
    }

    /// <summary>Like <see cref="Set"/>, for a whole panel held in front of rock nearer than the comfort floor
    /// (<see cref="PanelMath.FitBeforeWall"/>). A flag of its own, so clearing it never puts hand UI inside that
    /// panel (the wrist box under the HUD) back to depth tested.</summary>
    public static void SetWall(Transform root, bool onTop) => Mark(root, onTop, Reason.Wall);

    private static void Mark(Transform root, bool onTop, Reason reason)
    {
        if (root == null)
            return;
        if (onTop)
            PruneClones();
        Scratch.Clear();
        root.GetComponentsInChildren(true, Scratch);
        foreach (var g in Scratch)
        {
            if (!g.TryGetComponent<OnTop>(out var m))
            {
                if (!onTop)
                    continue;
                m = g.gameObject.AddComponent<OnTop>();
            }
            m.graphic = g;
            var was = m.Test;
            if (reason == Reason.Wall)
                m.wall = onTop;
            else if (reason == Reason.Covered)
                m.covered = onTop;
            else
                m.on = onTop;
            if (was != m.Test)
                g.SetMaterialDirty();
        }
        Scratch.Clear();
    }

    /// <summary>Gives <paramref name="box"/>'s own (nested) canvas the hand-UI sorting order.</summary>
    public static void Sort(Component box)
    {
        if (box == null || !box.TryGetComponent<Canvas>(out var canvas))
            return;
        canvas.overrideSorting = true;
        canvas.sortingOrder = DrawOrder.HandUi;
    }

    /// <summary>Lets the page a hand holds up cover <paramref name="box"/>, posed <paramref name="at"/> and reaching
    /// <paramref name="halfWidth"/> metres to either side (<see cref="HeldPage"/>): under a canvas page it sorts, behind
    /// the open guidebook it takes the depth test. With nothing in front it is hand UI. Call it each frame.</summary>
    public static void CoverAt(Component box, Vector3 at, float halfWidth)
    {
        if (box == null || !box.TryGetComponent<Canvas>(out var canvas))
            return;
        var page = HeldPage.Rect;
        int order =
            page != null
                ? DrawOrder.HandUiAt(at.N(), page.position.N(), page.forward.N())
                : DrawOrder.HandUi;
        if (canvas.sortingOrder != order)
            canvas.sortingOrder = order;
        Cover(box.transform, HeldPage.BookMayHide(at, halfWidth));
    }

    /// <summary>The box carries a modifier of its own, with no graphic, that remembers its state: the graphics are walked
    /// only on a change.</summary>
    private static void Cover(Transform root, bool covered)
    {
        if (root == null)
            return;
        if (!root.TryGetComponent<OnTop>(out var box))
        {
            if (!covered)
                return;
            box = root.gameObject.AddComponent<OnTop>();
        }
        if (box.covered == covered)
            return;
        Mark(root, covered, Reason.Covered);
        box.covered = covered;
    }

    /// <summary>Destroys every clone (VR stopped); graphics still on top build fresh ones on their next rebuild.</summary>
    public static void DestroyClones()
    {
        foreach (var clone in Clones.Values)
            if (clone != null)
                Destroy(clone);
        Clones.Clear();
    }

    // Mask stencil materials are rebuilt per open, so their clones go once the stencil material is destroyed.
    private static void PruneClones()
    {
        List<(Material, CompareFunction)> dead = null;
        foreach (var pair in Clones)
            if (pair.Key.Item1 == null)
                (dead ??= new List<(Material, CompareFunction)>()).Add(pair.Key);
        if (dead == null)
            return;
        foreach (var key in dead)
        {
            if (Clones[key] != null)
                Destroy(Clones[key]);
            Clones.Remove(key);
        }
    }

    /// <summary>Self-test: <paramref name="g"/> currently renders with the depth test off, and a mask clears its stencil
    /// the same way.</summary>
    public static bool IsOnTop(Graphic g)
    {
        if (g == null || !SkipsDepth(g.materialForRendering))
            return false;
        var drawn = g.canvasRenderer;
        return drawn == null || drawn.popMaterialCount == 0 || SkipsDepth(drawn.GetPopMaterial(0));
    }

    private static bool SkipsDepth(Material m) =>
        m != null && m.GetInt("unity_GUIZTestMode") == (int)CompareFunction.Always;

    /// <summary>Self-test: every active graphic under <paramref name="root"/> skips the depth test (false when
    /// there is none).</summary>
    public static bool AllOnTop(Transform root)
    {
        if (root == null)
            return false;
        Scratch.Clear();
        root.GetComponentsInChildren(false, Scratch);
        bool any = false,
            all = true;
        foreach (var g in Scratch)
        {
            if (!g.enabled)
                continue;
            any = true;
            all &= IsOnTop(g);
        }
        Scratch.Clear();
        return any && all;
    }

    public Material GetModifiedMaterial(Material baseMaterial)
    {
        if (Test is not { } test || baseMaterial == null)
            return baseMaterial;
        // A Mask, which runs before this, clears its stencil with a material of its own. Left depth tested, that one
        // fails behind a nearer page or hand, the stencil stays set there, and the next masked part of the bar was drawn
        // over the page past the bar's end (#375).
        var drawn = graphic != null ? graphic.canvasRenderer : null;
        if (
            drawn != null
            && drawn.popMaterialCount > 0
            && drawn.GetPopMaterial(0) is var pop
            && pop != null
        )
            drawn.SetPopMaterial(Clone(pop, test), 0);
        return Clone(baseMaterial, test);
    }

    private static Material Clone(Material baseMaterial, CompareFunction test)
    {
        var key = (baseMaterial, test);
        if (!Clones.TryGetValue(key, out var clone) || clone == null)
        {
            clone = new Material(baseMaterial) { name = $"{baseMaterial.name} (PeakXR {test})" };
            clone.SetInt("unity_GUIZTestMode", (int)test);
            Clones[key] = clone;
        }
        return clone;
    }

    private void OnDestroy()
    {
        if (Test != null && graphic != null)
            graphic.SetMaterialDirty();
    }
}
