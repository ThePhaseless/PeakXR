namespace PeakXR.Core;

/// <summary>What the plugin does for one frame of a pack carry (<see cref="PackCarry.Step"/>). Every act that ends the
/// carry has already ended it in Core: the plugin only sends, plays and cleans up its own state.</summary>
public enum CarryAct : byte
{
    None,

    /// <summary>The carry is over with nothing sent: the pack stays where the game has it.</summary>
    End,

    /// <summary>The pack goes back on with nothing sent (it never left <c>backpackSlot</c>); one THUNK. Ends.</summary>
    Wear,

    /// <summary>Worn carry let go away from the back: <c>DropItemFromSlotRPC(3, standIn + 0.25 up)</c>. Ends.</summary>
    Drop,

    /// <summary>A climb or friend carry starts in Worn with an item the game will not pocket: the pack drops at the hand
    /// (<c>DropItemFromSlotRPC(3, standIn - 0.2 up)</c>), as <c>EquipSlot</c> drops such an item. Ends.</summary>
    DropBelow,

    /// <summary>Worn carry let go away from the back with a pack the game keeps (<c>canDrop</c> off): DenyAtHand
    /// <see cref="DenyReason.CantDrop"/>; the carry stays and needs a new close before its next release.</summary>
    RefuseDrop,

    /// <summary>Hotbar 4 (<c>PressKey(3)</c>) from Held, for a pending take: the pack goes back to Worn.</summary>
    PressToWorn,

    /// <summary>Hotbar 4 (<c>PressKey(3)</c>) from Worn: the pack comes into the carrying hand
    /// (<c>ExpectItemIn(carryHand)</c>). With <see cref="PackCarry.GripSeen"/> the pack arrives in a closed grip, so the
    /// plugin arms that hand's held release: a let-go away from the back then drops it (row 6, then row 2).</summary>
    PressToHeld,
}

/// <summary>One frame of game and hand state for <see cref="PackCarry.Step"/>, filled by the plugin.</summary>
public struct CarryFrame
{
    /// <summary><c>backpackSlot</c> holds a pack.</summary>
    public bool SlotFilled;

    /// <summary>Slot 3 is selected with a <c>Backpack</c> as <c>currentItem</c> (Held).</summary>
    public bool PackSelected;

    /// <summary>No slot is selected.</summary>
    public bool SelectedNone;

    /// <summary><c>currentItem != null &amp;&amp; !PackSelected</c>: the other hand holds an item.</summary>
    public bool OtherHolds;

    /// <summary>Temp slot 250 is selected or filled: hotbar 4 would drop its item (CharacterItems.cs:498-505).</summary>
    public bool TempBusy;

    /// <summary>The carrying hand's grip, latched by grip toggle.</summary>
    public bool GripClosed;

    /// <summary>The carrying hand is where the pack goes on the back: a shoulder anchor, its belt slot, or an item
    /// position, where a pack does not fit (#464).</summary>
    public bool InZone;

    /// <summary>The other hand's laser is on the carried pack's panel.</summary>
    public bool OtherOnPanel;

    /// <summary><c>isClimbingAnything</c>.</summary>
    public bool Climbing;
    public bool CarryingFriend;

    /// <summary><c>fullyConscious</c>.</summary>
    public bool Conscious;

    /// <summary>VR is on and <c>Inventory.PackPanel</c> is on.</summary>
    public bool Gate;

    /// <summary>The switch gates (<c>BodyInventory.SwitchBlocked</c>), or the rocket lit or flying.</summary>
    public bool SwitchBlocked;

    /// <summary><c>backpackSlot.prefab.UIData.canDrop</c>.</summary>
    public bool CanDrop;

    /// <summary><c>backpackSlot.prefab.UIData.canPocket</c>.</summary>
    public bool CanPocket;

    /// <summary><c>Interaction.ReleaseToDrop</c>; off, a Worn release away from the back puts the pack back on.</summary>
    public bool ReleaseToDrop;
    public float Now;
}

/// <summary>
/// Your own pack carried in one VR hand (#257). The pack never leaves <c>backpackSlot</c>: the carry is either Held
/// (slot 3 selected, the pack in the carrying hand, the other hand empty) or Worn (the pack stays worn, the other hand
/// holds an item, PeakXR draws a stand-in at the carrying hand). <see cref="Step"/> decides each frame, top-down: what
/// ends the carry, a grip release (the carrying grip was closed in some earlier frame and is open now), then the
/// hotbar-4 switches between Held and Worn. It sends nothing itself. Allocation-free.
/// </summary>
public sealed class PackCarry
{
    /// <summary>The other hand idle this long before a Worn carry comes into the hand.</summary>
    public const float IdleSeconds = 1f;

    /// <summary>Least time between two carry presses: a key the game has not applied yet is not pressed again.</summary>
    public const float PressSpacing = 0.3f;

    /// <summary>A deselect within this of the carry's own press is the carry's doing, not the player's held X.</summary>
    public const float PutAwayWindow = 0.5f;

    /// <summary>A pass-out drop armed longer ago than this is stale.</summary>
    public const float PassOutWindow = 10f;

    /// <summary>The carrying hand: 0 left, 1 right, -1 no carry.</summary>
    public int Hand { get; private set; } = -1;

    public bool Active => Hand >= 0;
    public bool Left => Hand == 0;

    /// <summary>The carrying grip has been closed since the carry began or since its last kept release, so opening it
    /// is a release.</summary>
    public bool GripSeen { get; private set; }

    /// <summary>A take from the carried panel waits for the pack to be Worn and its item to spawn. Set and cleared by
    /// the plugin; <see cref="End"/> clears it.</summary>
    public bool TakePending { get; set; }

    /// <summary>When the carry last pressed hotbar 4.</summary>
    public float LastPress { get; private set; } = float.NegativeInfinity;

    bool wasSelected;
    float otherIdleSince;
    float passOutArmedAt = float.NegativeInfinity;

    /// <param name="gripClosed">The carrying grip now: a carry begun open (held X) needs a close before a release.</param>
    /// <param name="otherEmpty">The other hand holds nothing: the switch into the hand need not wait out the idle.</param>
    public void Begin(bool left, float now, bool gripClosed, bool otherEmpty)
    {
        Hand = left ? 0 : 1;
        GripSeen = gripClosed;
        TakePending = false;
        wasSelected = false;
        LastPress = float.NegativeInfinity;
        otherIdleSince = otherEmpty ? float.NegativeInfinity : now;
    }

    /// <summary>Stops the carry with nothing sent (a wear done by the held release, VR stop, the setting off) and
    /// drops a pending take. A pass-out arm stays: row 4 sets it as the carry ends, so cleanup after any ending act
    /// keeps it. <see cref="Disarm"/> drops it.</summary>
    public void End() => Stop();

    /// <summary>Drops a pass-out arm (VR stop, the setting off): no drop follows.</summary>
    public void Disarm() => passOutArmedAt = float.NegativeInfinity;

    /// <summary>Whether a pass-out in Worn armed the pack's drop within <see cref="PassOutWindow"/>; consumes the arm.</summary>
    public bool PassOutDrop(float now)
    {
        bool armed = now - passOutArmedAt <= PassOutWindow;
        passOutArmedAt = float.NegativeInfinity;
        return armed;
    }

    public CarryAct Step(in CarryFrame f)
    {
        if (!Active)
            return CarryAct.None;
        var act = Decide(in f);
        wasSelected = f.PackSelected;
        return act;
    }

    CarryAct Decide(in CarryFrame f)
    {
        if (!f.SlotFilled || !f.Gate)
            return Stop();
        if (!f.Conscious)
        {
            if (!f.PackSelected)
                passOutArmedAt = f.Now;
            return Stop();
        }
        if (f.Climbing || f.CarryingFriend)
        {
            var end = !f.PackSelected && !f.CanPocket ? CarryAct.DropBelow : CarryAct.End;
            Stop();
            return end;
        }

        if (f.GripClosed)
            GripSeen = true;
        if (f.OtherHolds || f.OtherOnPanel)
            otherIdleSince = f.Now;

        if (GripSeen && !f.GripClosed)
        {
            if (f.PackSelected)
            {
                // The game's held release ran this frame: a wear ends the carry there, a drop empties the slot (row 2
                // next frame), a kept pack keeps its carry and panel.
                GripSeen = false;
                return CarryAct.None;
            }
            if (f.InZone || !f.ReleaseToDrop)
            {
                Stop();
                return CarryAct.Wear;
            }
            if (!f.CanDrop)
            {
                GripSeen = false;
                return CarryAct.RefuseDrop;
            }
            Stop();
            return CarryAct.Drop;
        }

        if (
            wasSelected
            && !f.PackSelected
            && f.SelectedNone
            && !TakePending
            && f.Now - LastPress > PutAwayWindow
        )
            return Stop();

        bool canPress = !f.SwitchBlocked && !f.TempBusy && f.Now - LastPress >= PressSpacing;
        if (f.PackSelected && TakePending && canPress)
        {
            LastPress = f.Now;
            return CarryAct.PressToWorn;
        }
        if (
            !f.PackSelected
            && !f.OtherHolds
            && !TakePending
            && f.Now - otherIdleSince >= IdleSeconds
            && canPress
        )
        {
            LastPress = f.Now;
            return CarryAct.PressToHeld;
        }
        return CarryAct.None;
    }

    /// <summary>Ends the carry, keeping a pass-out arm (row 4 sets it as it ends).</summary>
    CarryAct Stop()
    {
        Hand = -1;
        GripSeen = false;
        TakePending = false;
        return CarryAct.End;
    }
}

/// <summary>The carry's start refusals (#257): a climber first, then the switch gates.</summary>
public static class PackCarryRules
{
    public static DenyReason Start(bool climbing, bool blocked, DenyReason blockReason) =>
        climbing ? DenyReason.NotWhileClimbing
        : blocked ? blockReason
        : DenyReason.None;
}
