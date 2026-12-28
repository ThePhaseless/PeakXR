using System;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Inventory;
using UnityEngine;

namespace PeakXR.UI.Guide;

/// <summary>Grabbing, setting down, throwing, the belt and the backpack, with apples off a table and an empty
/// pack.</summary>
internal sealed class LessonHands : LessonStation
{
    internal const string AppleName = "Apple Berry Red";
    internal const string PackName = "Backpack";

    /// <summary>From the table's middle to each of its two apples.</summary>
    private const float AppleSide = 0.215f;

    /// <summary>How far a new apple on the sand stays off the player's own feet.</summary>
    private const float FeetRoom = 0.6f;

    /// <summary>How long after the hand let go the item may take to turn up in the world. Under the second after which
    /// <see cref="LessonStation.Keep"/> puts out a new one, which nobody set down.</summary>
    private const float LetGoSeconds = 0.5f;

    /// <summary>From this charge on the game plays its throw for the drop button (CharacterItems.cs:282).</summary>
    private const float ThrowCharge = 0.1f;

    private Item apple;
    private Item pack;
    private Vector3 appleSpot;
    private Vector3 packSpot;
    private string step;

    /// <summary>The hand was seen empty (picking up), or holding something (letting go).</summary>
    private bool seen;
    private int throws;

    /// <summary>The drop button had charged a throw when the item was last seen in the hand.</summary>
    private bool charged;
    private ushort kind;
    private int looseBefore;
    private float letGo;
    private byte slot;
    private int filledBefore;

    public LessonHands()
        : base(LessonId.Hands) { }

    private static Item Held => Body.data.currentItem;

    protected override void Enter(string step)
    {
        this.step = step;
        if (step == "grab")
            SetOut();
        seen = false;
        throws = PhysicalInteraction.ThrowCount;
        if (step == "from-sand" && Nearest(apple, onSand: true) == null)
        {
            var spot = Ahead(0.75f, 12f);
            var off = Body.Center - spot;
            off.y = 0f;
            Put(apple, off.magnitude > FeetRoom ? spot : Ahead(2f, 12f));
        }
        // Thrown apples lie anywhere: the next one is at the table.
        else if (step is "throw" or "belt" && Held == null && !OnTable(apple))
            Put(apple, appleSpot);
        else if (step == "backpack")
        {
            filledBefore = Filled();
            // The only apple may be in the pack already.
            if (filledBefore > 0)
                Put(apple, appleSpot);
        }
    }

    /// <summary>The lesson's first step: everything it uses.</summary>
    private void SetOut()
    {
        apple = Kind(AppleName);
        pack = Kind(PackName);
        var ground = Ahead(1.3f, -15f);
        var away = Vector3.ProjectOnPlane(ground - Stand, Vector3.up).normalized;
        var side = Vector3.Cross(Vector3.up, away) * AppleSide;
        // Off the table's middle toward the player, in reach over its edge.
        var near = Table(ground) - away * 0.05f;
        appleSpot = near + side;
        Put(apple, appleSpot);
        Put(apple, near - side);
        packSpot = Ahead(2.3f, -12f);
        Put(pack, packSpot);
    }

    internal override bool Done(string step, float dt)
    {
        Keep(apple, appleSpot, dt);
        Keep(pack, packSpot, dt);
        var held = Held;
        switch (step)
        {
            case "grab":
            case "from-sand":
                seen |= held == null;
                return seen && held != null && apple != null && held.itemID == apple.itemID;
            case "set-down":
                return LetGo(held, dt, thrown: false);
            case "throw":
                return PhysicalInteraction.ThrowCount != throws || LetGo(held, dt, thrown: true);
            case "belt":
                if (held != null)
                {
                    // Whatever is held counts (#402). It fills its slot already, so the slot alone proves nothing.
                    var selected = Body.refs.items.currentSelectedSlot;
                    seen = selected.IsSome && selected.Value < Body.player.itemSlots.Length;
                    slot = seen ? selected.Value : (byte)0;
                    kind = held.itemID;
                    return false;
                }
                return seen && Is(Body.player.GetItemSlot(slot), kind);
            case "backpack":
                return !Body.player.backpackSlot.IsEmpty() && Filled() > filledBefore;
            default:
                throw new ArgumentOutOfRangeException(nameof(step), step, null);
        }
    }

    /// <summary>One more item of the kind lies in the world than while it was held (put away or eaten, it adds none), and it
    /// was <paramref name="thrown"/>, by hand or with the drop button, or not.</summary>
    private bool LetGo(Item held, float dt, bool thrown)
    {
        if (held != null)
        {
            // Read once per hold: a throw is counted a frame before the item leaves the hand.
            if (!seen)
                throws = PhysicalInteraction.ThrowCount;
            seen = true;
            letGo = 0f;
            charged = Body.refs.items.throwChargeLevel > ThrowCharge;
            kind = held.itemID;
            looseBefore = CountLoose(kind);
            return false;
        }
        if (!seen)
            return false;
        bool wasThrown = charged || PhysicalInteraction.ThrowCount != throws;
        if (wasThrown == thrown && CountLoose(kind) > looseBefore)
            return true;
        letGo += dt;
        seen = letGo < LetGoSeconds;
        return false;
    }

    internal override LessonTarget? Target
    {
        get
        {
            var held = Held;
            switch (step)
            {
                case "grab":
                    return At(Nearest(apple), 0.2f);
                case "from-sand" when held == null:
                    var lying = Nearest(apple, onSand: true);
                    return At(lying != null ? lying : Nearest(apple), 0.2f);
                case "throw" or "belt" when held == null:
                    return At(Nearest(apple), 0.2f);
                case "belt"
                    when held != null && seen && BodyInventory.Instance.SlotWorld(slot, out var at):
                    return new LessonTarget(at, 0.1f, Hint);
                case "backpack" when Body.player.backpackSlot.IsEmpty():
                    return At(Nearest(pack), 0.45f);
                default:
                    return null;
            }
        }
    }

    /// <summary>One of the <paramref name="kind"/> lies at the station, and not on the sand.</summary>
    private bool OnTable(Item kind)
    {
        foreach (var item in Item.ALL_ITEMS)
            if (kind != null && Loose(item) && item.itemID == kind.itemID && !OnSand(item))
                return true;
        return false;
    }

    private int CountLoose(ushort id)
    {
        int count = 0;
        foreach (var item in Item.ALL_ITEMS)
            if (Loose(item) && item.itemID == id)
                count++;
        return count;
    }

    /// <summary>Filled pockets of the pack: the worn one, else the one lying there, so putting on a pack that was filled
    /// before proves nothing.</summary>
    private int Filled()
    {
        var worn = Body.player.backpackSlot;
        var data = worn.IsEmpty() ? null : worn.data;
        if (worn.IsEmpty())
        {
            var lying = Nearest(pack);
            data = lying != null ? lying.data : null;
        }
        return Pockets(data)?.FilledSlotCount() ?? 0;
    }
}
