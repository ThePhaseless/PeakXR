using System;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.VR;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PeakXR.UI.World;

/// <summary>
/// One finger-poke path for every interactive converted canvas within arm's reach, next to the laser (#208):
/// the title buttons, the pause menu and its settings pages (A/PauseMenuHandler.cs:7, dropdowns per
/// A/SettingsUICell.cs:78), the end screen (A/EndScreen.cs:11), the check-in kiosk (A/AirportCheckInKiosk.cs:6),
/// badges (A/PauseBadgesMenu.cs:6), cosmetics (A/CosmeticUnlockWindow.cs:3) and modals. Extracted from the title
/// menu's poke: arm in front, press through (<see cref="PokeButton"/>), then a vanilla pointer click. Picks
/// controls the way GraphicRaycaster would for the laser: drawn, inside every scroll viewport that clips them, and
/// a cover drawn over a control takes the click. Panels with their own poke (keyboard, hand-held passport) opt out
/// through <see cref="OwnPoke"/>; the hand holding the boarding pass card never pokes it (<see cref="HeldBy"/>).
/// </summary>
internal sealed class MenuPoke
{
    private static readonly HashSet<int> ownPoke = new();

    // The canvas held in a hand (the boarding pass card) and that hand, 0 left, 1 right, -1 none.
    private static int heldRoot;
    private static int heldHand = -1;

    /// <summary>A hand has a poke target this frame: lazily following menus stay put (<see cref="LaserPointer.HoldsPanels"/>).</summary>
    public static bool Engaged { get; private set; }

    /// <summary>Poke clicks so far, the last clicked object and its hand, for self-test vr.208.</summary>
    public static int Clicks { get; private set; }

    public static GameObject LastClicked { get; private set; }

    public static bool LastLeft { get; private set; }

    /// <summary>The frame of the last poke click and the control it poked, set before the click runs: a press the
    /// game refuses inside it (<c>MenuWait</c>) cues this hand and tints this control, not the laser's.</summary>
    public static int ClickFrame { get; private set; } = -1;

    public static Selectable ClickedControl { get; private set; }

    private sealed class Hand
    {
        public readonly PokeButton Poke = new();
        public bool Allowed;
        public Canvas Root;
        public Selectable Hover;

        public void Reset()
        {
            Poke.Reset();
            Hover = null;
            Root = null;
            Allowed = false;
        }
    }

    private readonly Hand[] hands = { new(), new() };
    private readonly List<RectMask2D> rectMasks = new();
    private readonly List<Mask> masks = new();
    private readonly List<Canvas> canvases = new();
    private readonly List<Graphic> graphics = new();
    private readonly List<CanvasGroup> groups = new();
    private Selectable[] buffer = new Selectable[256];
    private PointerEventData data;
    private EventSystem dataSystem;

    /// <summary>Panels with their own poke (keyboard, hand-held passport): the shared poke leaves them alone.</summary>
    internal static void OwnPoke(Canvas root)
    {
        if (root != null)
            ownPoke.Add(root.rootCanvas.GetInstanceID());
    }

    /// <summary>The hand holding <paramref name="root"/> (0 left, 1 right; -1 or a null root for none) does not poke it,
    /// so the fist by its edge cannot press what it holds; the other hand's fingertip still does.</summary>
    internal static void HeldBy(Canvas root, int hand)
    {
        heldRoot = root != null ? root.rootCanvas.GetInstanceID() : 0;
        heldHand = root != null ? hand : -1;
    }

    /// <summary>Called every frame after <see cref="WorldCanvases.Update"/>; <paramref name="show"/> is false with no
    /// interactive panel open.</summary>
    public void Tick(bool show, UIWorldSettings cfg, VRRig rig)
    {
        if (!show || !cfg.PokeMenus.Value || rig.Head == null)
        {
            Reset();
            return;
        }
        // shortcut: grows only when a scene has more controls than ever before, the one allocation
        if (Selectable.allSelectableCount > buffer.Length)
            buffer = new Selectable[Mathf.NextPowerOfTwo(Selectable.allSelectableCount)];
        int count = Selectable.AllSelectablesNoAlloc(buffer);
        var eye = rig.Head.position;
        Step(rig, eye, count, cfg, true);
        Step(rig, eye, count, cfg, false);
        Engaged = hands[0].Hover != null || hands[1].Hover != null;
        Array.Clear(buffer, 0, count);
    }

    /// <summary>Drops both hands' targets and presses.</summary>
    public void Reset()
    {
        hands[0].Reset();
        hands[1].Reset();
        Engaged = false;
    }

    private void Step(VRRig rig, Vector3 eye, int count, UIWorldSettings cfg, bool left)
    {
        var h = hands[left ? 0 : 1];
        if (rig.Aim(left) == null || !VRInput.Hand(left).Tracked)
        {
            h.Reset();
            return;
        }
        var tip = Avatar.DrawnHands.PokeTip(rig, left);
        Selectable best = null;
        float bestFront = float.PositiveInfinity;
        int bestOrder = 0,
            bestDepth = 0;
        for (int i = 0; i < count; i++)
        {
            var s = buffer[i];
            if (s == null || s.transform is not RectTransform rect)
                continue;
            var local = rect.InverseTransformPoint(tip);
            bool inside = rect.rect.Contains((Vector2)local);
            // The canvas faces away from the player, so "in front" is toward -Z.
            var front = -local.z * Mathf.Abs(rect.lossyScale.z);
            if (!PokeRules.Over(front, inside, h.Poke.BehindLimit))
                continue;
            // Not drawn: a ribbon hidden under the quit confirm, a row a RectMask2D culled, the dropdown's clear blocker.
            var g = Drawn(s);
            if (g == null)
                continue;
            // Before ranking: a row scrolled out of a stencil Mask keeps full alpha and would outrank the tab beside it.
            if (!TipInViewports(s, tip) || !BlocksRaycasts(s))
                continue;
            int order = g.canvas != null ? g.canvas.sortingOrder : 0;
            if (PokeRules.Wins(front, order, g.depth, bestFront, bestOrder, bestDepth))
            {
                best = s;
                bestFront = front;
                bestOrder = order;
                bestDepth = g.depth;
            }
        }

        // Ranked before the canvas filter on purpose: an excluded panel nearer the fingertip (the keyboard over a settings field) shadows the menu behind it.
        // Every frame: a canvas can start taking the poke while the finger rests on the same control.
        h.Allowed =
            best != null
            && Allowed(best, out h.Root)
            && !(heldHand == (left ? 0 : 1) && h.Root.GetInstanceID() == heldRoot);
        var target = h.Allowed ? best : null;

        if (target != h.Hover)
        {
            h.Hover = target;
            if (
                target != null
                && target.IsInteractable()
                && cfg.HoverHaptics.Value > 0f
                && !LaserOnSame(target, left)
            )
                UIHaptics.Play(left, HapticVocabulary.Tick);
        }
        if (!PokeRules.Step(h.Poke, bestFront, target != null))
            return;
        Press(target, h.Root, tip, eye, left);
    }

    private void Press(Selectable target, Canvas root, Vector3 tip, Vector3 eye, bool left)
    {
        // The laser owns this press and clicks on release.
        if (!PokeRules.MayPress(VRInput.Hand(left).Trigger, LaserPointer.PressedControl == target))
            return;
        if (!target.IsInteractable())
        {
            Affordance.Deny(left, tip, DenyReason.Locked);
            return;
        }
        var cover = Blocker(target, root, tip, eye, out bool coverVisible);
        if (cover != null)
        {
            // Where GraphicRaycaster sends the laser's click: an open dropdown's click-outside blocker closes the list.
            var coverClick = ExecuteEvents.GetEventHandler<IPointerClickHandler>(cover);
            if (coverClick != null)
                Click(coverClick, null, null, left);
            else if (coverVisible)
                Affordance.DenyKept(
                    left,
                    tip,
                    DenyReason.CantUse,
                    default,
                    "Touch the button itself"
                );
            else
                Affordance.DenyKept(left, tip, DenyReason.Blocked);
            return;
        }
        // Before the click-handler lookup, which walks up the parents and could find a clickable one.
        if (target is Slider or Scrollbar)
        {
            Affordance.DenyKept(left, tip, DenyReason.CantUse, default, "Drag it with the laser");
            return;
        }
        var click = ExecuteEvents.GetEventHandler<IPointerClickHandler>(target.gameObject);
        if (click == null)
        {
            Affordance.DenyKept(left, tip, DenyReason.CantUse, default, "Drag it with the laser");
            return;
        }
        Click(click, click == target.gameObject ? target : null, target, left);
    }

    /// <summary>A vanilla pointer click on <paramref name="click"/>; <paramref name="control"/> is the poked control
    /// when the click is its own, so an input field gets selected first and the VR keyboard opens as on a laser press.
    /// <paramref name="poked"/> is the control the fingertip touched, null for a cover.</summary>
    private void Click(GameObject click, Selectable control, Selectable poked, bool left)
    {
        var system = EventSystem.current;
        if (system == null)
            return;
        if (data == null || dataSystem != system)
        {
            data = new PointerEventData(system);
            dataSystem = system;
        }
        data.Reset();
        data.button = PointerEventData.InputButton.Left;
        if (control is TMP_InputField)
            system.SetSelectedGameObject(control.gameObject, data);
        LastLeft = left;
        ClickedControl = poked;
        ClickFrame = Time.frameCount;
        ExecuteEvents.Execute(click, data, ExecuteEvents.pointerClickHandler);
        UIHaptics.Play(left, HapticVocabulary.Thunk());
        Clicks++;
        LastClicked = click;
        Plugin.Log.LogInfo(
            $"[ui.world] poke click on '{click.name}' ({(left ? "left" : "right")} hand)"
        );
    }

    private static bool LaserOnSame(Selectable target, bool left) =>
        LaserPointer.Over != null
        && LaserPointer.OverLeft == left
        && LaserPointer.Over.transform.IsChildOf(target.transform);

    private static bool Allowed(Selectable s, out Canvas root)
    {
        var c = s.GetComponentInParent<Canvas>();
        root = c != null ? c.rootCanvas : null;
        return root != null
            && !ownPoke.Contains(root.GetInstanceID())
            && WorldCanvases.TakesPoke(root);
    }

    /// <summary>
    /// The graphic to rank a control by, or null when nothing of it is drawn. A text-only button with an alpha-0 hit
    /// image still counts when a child is visible, as the laser clicks it. Runs only for controls under the fingertip.
    /// </summary>
    private Graphic Drawn(Selectable s)
    {
        var g = s.targetGraphic != null ? s.targetGraphic : s.GetComponent<Graphic>();
        if (g != null && g.canvasRenderer.cull)
            return null;
        if (g != null && PointerHitRule.Visible(g))
            return g;
        s.GetComponentsInChildren(false, graphics);
        Graphic shown = null;
        foreach (var c in graphics)
            if (!c.canvasRenderer.cull && PointerHitRule.Visible(c))
            {
                shown = c;
                break;
            }
        graphics.Clear();
        return shown == null ? null
            : g != null ? g
            : shown;
    }

    /// <summary>
    /// GraphicRaycaster skips a control under a CanvasGroup that does not block raycasts (the title dimmed behind a
    /// modal), so the laser reaches what lies behind it; the poke does the same.
    /// </summary>
    private bool BlocksRaycasts(Selectable s)
    {
        s.GetComponentsInParent(false, groups);
        bool blocks = true;
        foreach (var group in groups)
        {
            if (!group.enabled)
                continue;
            if (!group.blocksRaycasts)
            {
                blocks = false;
                break;
            }
            if (group.ignoreParentGroups)
                break;
        }
        groups.Clear();
        return blocks;
    }

    /// <summary>
    /// The fingertip inside every scroll viewport that clips this control, as GraphicRaycaster's clipping filter would
    /// ask for the laser. Runs every frame because scrolling moves rows under a fixed viewport.
    /// </summary>
    private bool TipInViewports(Selectable s, Vector3 tip)
    {
        s.GetComponentsInParent(false, rectMasks);
        foreach (var m in rectMasks)
            if (m.enabled && !Contains(m.rectTransform, tip))
                return false;
        // Stencil Mask viewports neither cull nor fade the rows they hide.
        s.GetComponentsInParent(false, masks);
        foreach (var m in masks)
            if (m.enabled && !Contains(m.rectTransform, tip))
                return false;
        return true;
    }

    private static bool Contains(RectTransform rect, Vector3 point) =>
        rect.rect.Contains((Vector2)rect.InverseTransformPoint(point));

    /// <summary>
    /// Vanilla blocking for a poke: what GraphicRaycaster would hand the laser's click instead of this control. On
    /// the control's own canvas: a raycast target drawn after it that is not part of another control. On any nested
    /// canvas sorted above it: any raycast target, a control or not (an open dropdown's click-outside blocker).
    /// Returns the covering graphic's GameObject, or null; <paramref name="visible"/> says whether the player can see
    /// it (<see cref="PointerHitRule.Visible"/>). Runs only on a press.
    /// </summary>
    private GameObject Blocker(
        Selectable button,
        Canvas root,
        Vector3 tip,
        Vector3 eye,
        out bool visible
    )
    {
        visible = false;
        var target = button.targetGraphic;
        if (target == null || target.canvas == null || root == null)
            return null;
        var ray = new Ray(eye, tip - eye);
        var list = GraphicRegistry.GetRaycastableGraphicsForCanvas(target.canvas);
        for (int i = 0; i < list.Count; i++)
        {
            var g = list[i];
            if (
                g.depth <= target.depth
                || !g.raycastTarget
                || g.canvasRenderer.cull
                || !g.isActiveAndEnabled
                || g.transform.IsChildOf(button.transform)
                // Another control drawn over it is a neighbour, not an invisible blocker.
                || g.GetComponentInParent<Selectable>() != null
                || !Hits(g, ray)
            )
                continue;
            visible = PointerHitRule.Visible(g);
            return g.gameObject;
        }

        // A nested canvas without overrideSorting reports its parent's order, so it is skipped as equal.
        root.GetComponentsInChildren(false, canvases);
        foreach (var c in canvases)
        {
            if (
                c == target.canvas
                || !c.isActiveAndEnabled
                || c.sortingOrder <= target.canvas.sortingOrder
            )
                continue;
            var others = GraphicRegistry.GetRaycastableGraphicsForCanvas(c);
            for (int i = 0; i < others.Count; i++)
            {
                var g = others[i];
                if (
                    !g.raycastTarget
                    || g.canvasRenderer.cull
                    || !g.isActiveAndEnabled
                    || g.transform.IsChildOf(button.transform)
                    || !Hits(g, ray)
                )
                    continue;
                visible = PointerHitRule.Visible(g);
                canvases.Clear();
                return g.gameObject;
            }
        }
        canvases.Clear();
        return null;
    }

    /// <summary>The eye-to-fingertip sight line crosses the graphic's rect.</summary>
    private static bool Hits(Graphic g, Ray ray)
    {
        var rect = g.rectTransform;
        var plane = new Plane(rect.forward, rect.position);
        return plane.Raycast(ray, out var enter)
            && rect.rect.Contains((Vector2)rect.InverseTransformPoint(ray.GetPoint(enter)));
    }
}
