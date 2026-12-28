using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Interact.Physical;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.UI.Controllers;
using PeakXR.UI.HandWidgets;
using PeakXR.VR;
using PeakXR.XRInput;
using TMPro;
using UnityEngine;

namespace PeakXR.UI.Spatial;

/// <summary>
/// U2: what the item in your hand does and how, as a plate over it (<see cref="HintSlot.Held"/>): once per item taken, for
/// the few seconds of <see cref="HeldHint"/>. The actions are the game's own words: it writes
/// <c>itemPromptMain/Secondary/Scroll</c> (A/GUIManager.cs:102-110) in <c>UpdateItemPrompts</c> (:1196) and shows and hides
/// all five there; <see cref="HintText.Held"/> adds the button or the gesture. Both hands are asked for exactly when the
/// use would be refused without them (<see cref="ItemHoldTable.CanUse"/>).
/// While the item is used the plate is the use's progress bar, and while a button-held throw charges
/// (<c>CharacterItems.throwChargeLevel</c>) the charge's. A hand at the face parks it low in view, out of the eyes' way.
/// While the plate stands in for the game's prompts and throw bar (<see cref="SpatialRuntime.HeldPlates"/>) they wait in a
/// box at alpha 0, still active, so the game and its localisation keep writing them.
/// </summary>
internal sealed class HeldHints
{
    private static bool again;

    private readonly SpatialBox box = new("PeakXR_HeldPrompts");
    private readonly HeldHint hint = new();
    private readonly ItemHoldInfo hold = new();
    private Item item;
    private float radius;

    // What the plate reads, and what it was made of: a new string only when one of them changes.
    private HeldPrompt prompt;
    private string words,
        itemName;

    private (bool Left, VRControl Control, bool ItemInLeft)? keyFor;
    private string keyDevice,
        dropKey;

    /// <summary>What shows this frame, null for nothing, and its bar.</summary>
    private string shown;
    private float bar;

    /// <summary>Shows the held item's hint once more: the player tried something it answers.</summary>
    public static void Again() => again = true;

    /// <summary>Puts the game's widgets back on the HUD. The plate fades once nobody asks for it.</summary>
    public void Release()
    {
        box.Restore();
        Clear();
    }

    public void Forget()
    {
        box.Forget();
        Clear();
    }

    private void Clear()
    {
        hint.Reset();
        item = null;
        shown = null;
        again = false;
    }

    public void Tick(GUIManager gui, RectTransform hudRoot, VRRig rig, float dt)
    {
        shown = null;
        if (!box.Holding)
        {
            Grab(gui, hudRoot);
            if (!box.Holding)
                return;
        }
        var c = Character.localCharacter;
        var held = c != null ? c.data.currentItem : null;
        if (held == null)
        {
            Clear();
            return;
        }
        bool taken = held != item;
        if (taken)
        {
            item = held;
            itemName = null;
            hold.Bind(held);
            radius = HintPlates.Radius(held);
        }
        Read(gui);

        // The friend's plate says it for both, and has the bar of a use on them.
        bool friend = HintPlates.Drawn(HintSlot.Friend, out _, out _, out _, out _);
        bool quiet = friend || UsesRingView.MenuOpen;
        var head = rig.Head;
        bool inView =
            Vector3.Angle(head.forward, held.Center() - head.position) <= HeldHint.ViewDegrees;
        bool visible = hint.Update(
            taken || again,
            inView && !quiet,
            held.isUsingPrimary || held.isUsingSecondary || held.progress > 0f,
            dt
        );
        again = false;

        bar = -1f;
        float charge = c.refs.items.throwChargeLevel;
        if (charge > 0f)
        {
            shown = Title(prompt.Throw);
            bar = charge;
        }
        else if (
            HandWidgetsRuntime.BarInPlate
            && HandWidgetsRuntime.Progress(out var source, out float fraction)
            && source == ProgressSource.Item
        )
        {
            if (!friend || !held.isUsingSecondary)
            {
                shown = Title(held.isUsingSecondary ? prompt.Secondary : prompt.Main);
                bar = Mathf.Clamp01(fraction);
            }
        }
        else if (visible && !quiet)
            shown = words;
        Pose(rig);
    }

    /// <summary>Again right before rendering: the plate goes with the hand.</summary>
    public void Pose(VRRig rig)
    {
        if (shown == null || item == null)
            return;
        var at = item.Center();
        float clear = radius;
        bool left = LocalHold.ItemInLeftHand;
        var hand = rig.Hand(left);
        if (hand != null)
        {
            var head = rig.Head;
            at = HandWidgetPlace
                .ClearOfFace(
                    at.N(),
                    hand.position.N(),
                    head.position.N(),
                    head.rotation.N(),
                    HandWidgetPlace.RingParked,
                    left
                )
                .U();
            // The parked spot has no item to keep clear of.
            clear = Mathf.Lerp(
                HintPlates.SpotRadius,
                radius,
                Mathf.InverseLerp(
                    HandWidgetPlace.NearFace,
                    HandWidgetPlace.ClearFace,
                    Vector3.Distance(hand.position, head.position)
                )
            );
        }
        HintPlates.Show(HintSlot.Held, shown, at, clear, bar);
    }

    /// <summary>A bar's title: the action, or the item's name when the game has no words for it, or only ones that still
    /// want a friend's name (<c>#</c>).</summary>
    private string Title(string action) =>
        string.IsNullOrWhiteSpace(action) || action.Contains('#')
            ? itemName ??= item.GetItemName()
            : action;

    private void Read(GUIManager gui)
    {
        var cfg = InteractConfig.Instance;
        bool releaseDrops = cfg.ReleaseToDrop;
        bool left = LocalHold.ItemInLeftHand;
        var next = new HeldPrompt
        {
            Main = Words(gui.itemPromptMain) ?? WaitingForAim(gui),
            Secondary = Words(gui.itemPromptSecondary),
            Scroll = Words(gui.itemPromptScroll),
            Drop = Words(gui.itemPromptDrop),
            Throw = Words(gui.itemPromptThrow),
            Route = MainRoute(item),
            Use = ItemGestures.UseOf(item),
            Hold = item.usingTimePrimary > 0f,
            CanUse = ItemHoldTable.CanUse(
                hold.Profile.Handedness,
                LocalHold.TwoHand,
                cfg.RequireTwoHands
            ),
            ItemInLeft = left,
            ReleaseToDrop = releaseDrops,
            DropKey = releaseDrops ? null : DropKey(cfg.DropButton, left),
        };
        if (Same(next, prompt))
            return;
        prompt = next;
        words = HintText.Held(next);
    }

    private static bool Same(in HeldPrompt a, in HeldPrompt b) =>
        (a.Main, a.Secondary, a.Scroll, a.Drop, a.Throw, a.DropKey)
            == (b.Main, b.Secondary, b.Scroll, b.Drop, b.Throw, b.DropKey)
        && (a.Route, a.Use, a.Hold, a.CanUse, a.ItemInLeft, a.ReleaseToDrop)
            == (b.Route, b.Use, b.Hold, b.CanUse, b.ItemInLeft, b.ReleaseToDrop);

    /// <summary>The main action of a launcher or a thing to build while its aim meets nothing it can use: the game takes the
    /// prompt away for that moment (Item.CanUsePrimary, A/GUIManager.cs:1205; A/RescueHook.cs:113-114, range 5 to 40 m), and
    /// a rescue hook taken with a level hand said nothing at all. What it does and how stays true, and a pull there is
    /// refused with the reason. The game still writes the words into the hidden text (A/GUIManager.cs:1202).</summary>
    private string WaitingForAim(GUIManager gui) =>
        ItemGestures.UseOf(item) is UseGesture.Aim or UseGesture.Build
        && item.UIData.hasMainInteract
        && !UseDenial.UsedUp(item)
            ? gui.itemPromptMain.text
            : null;

    /// <summary>What the game says there now, or null while it shows nothing.</summary>
    private static string Words(TMP_Text text) =>
        text != null && text.gameObject.activeSelf ? text.text : null;

    /// <summary>Where the held item's trigger goes: its mouth or face route when the bare trigger is refused for it,
    /// else <see cref="TriggerUse.Use"/>. A petrify refusal keeps the trigger: its own cue says why.</summary>
    private static TriggerUse MainRoute(Item item)
    {
        if (
            !ItemGestures.TriggerRefused(item)
            || (ItemGestures.WouldPetrify && ReferenceEquals(item, ItemGestures.Held))
        )
            return TriggerUse.Use;
        return ItemUse.Trigger(ItemGestures.UseOf(item), ItemGesturesConfig.Instance.TriggerEats);
    }

    /// <summary>The drop button as printed on the controller, with its hand when that is not the item's. Null without
    /// one.</summary>
    private string DropKey(string button, bool itemInLeft)
    {
        if (!ButtonName.TryParse(button, VRInput.LeftHanded, out bool left, out var control))
            return null;
        // One name instance per device, so a reference compare spots a new controller.
        string device = XRInputSampler.ControllerName(left);
        if (keyFor != (left, control, itemInLeft) || !ReferenceEquals(device, keyDevice))
        {
            keyFor = (left, control, itemInLeft);
            keyDevice = device;
            dropKey = ControllerLabels.KeyCap(
                ControllerGhosts.PrintedGlyph(control, left),
                left == itemInLeft ? null : left
            );
        }
        return dropKey;
    }

    /// <summary>Takes the game's item prompts and throw bar off the HUD, by alpha and never inactive, as
    /// <see cref="TargetPrompt"/> does its own.</summary>
    private void Grab(GUIManager gui, RectTransform hudRoot)
    {
        Move(gui.itemPromptMain);
        Move(gui.itemPromptSecondary);
        Move(gui.itemPromptScroll);
        Move(gui.itemPromptDrop);
        Move(gui.itemPromptThrow);
        if (gui.throwGO != null)
            Move(gui.throwGO.transform);
        box.SetVisible(true);
        box.SetAlpha(0f);

        void Move(Component part)
        {
            if (part != null)
                box.Move(hudRoot, part.transform, Vector2.zero);
        }
    }
}
