using System.Collections;
using PeakXR.Inventory;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;

namespace PeakXR.Sandbox;

internal sealed partial class SelfTestRunner
{
    /// <summary>How long a hand rests in the filled slot before its ticks are counted (s).</summary>
    const float BeltTickWait = 0.5f;

    /// <summary>
    /// vr.398-belt-tick-climbing (#398): a wall climb refuses a belt draw (ClaimPress), so the free hand entering a
    /// filled belt slot gets no TICK: the grip there catches the wall, not the item (BodyInventory.UpdateHand,
    /// <c>climbRefuses</c>). An Apple in a pocket; standing at the climb steps' wall, the free hand goes from open air
    /// into that slot and must tick once (the control); then one hand climbs and the free hand does the same and must
    /// not tick, and its grip closed and opened there must draw nothing and leave the Apple in its pocket. Counted by <see cref="BodyInventory.EntryTicks"/>.
    /// Without the climb gate the climbing entry ticks as the standing one does.
    /// </summary>
    IEnumerator BeltTickClimbingStep()
    {
        var c = Character.localCharacter;
        var inv = BodyInventory.Instance;
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        if (!inv.Valid || apple == null || !PhotonNetwork.IsMasterClient)
        {
            stepSkip =
                !inv.Valid ? "body slots off"
                : apple == null ? "no Apple item"
                : "filling a pocket needs the master client";
            yield break;
        }
        EmptyHotbar(c);
        OnRestore(() => EmptyHotbar(c));
        if (!c.player.AddItem(apple.itemID, null, out var pocket) || pocket == null)
        {
            Fail("no free pocket for the Apple");
            yield break;
        }
        int slot = -1;
        for (int i = 0; i < inv.Count; i++)
        {
            if (inv.Slot(i).GameSlot == pocket.itemSlotID)
                slot = i;
        }
        if (slot < 0)
        {
            Fail($"no body slot for pocket {pocket.itemSlotID}");
            yield break;
        }
        yield return ToWall();
        if (!wallReady)
            yield break;
        bool climbing = VRInput.LeftHanded;
        bool free = !climbing;
        int standTicks = -1;
        string standWhy = null;
        yield return EnterBeltSlot(
            free,
            slot,
            (ticks, why) => (standTicks, standWhy) = (ticks, why)
        );
        if (standWhy != null || standTicks != 1)
        {
            Fail(
                F(
                    $"control: standing, the free hand into the Apple's slot {slot}: {standWhy ?? $"{standTicks} entry ticks, want 1"}"
                )
            );
            yield return LetGoAll(c);
            yield break;
        }
        yield return GripWall(climbing);
        if (!c.data.isClimbing)
        {
            Fail(
                $"no case: the wall grip did not climb ({PeakXR.Interact.PhysicalInteraction.LastGripNote})"
            );
            yield return LetGoAll(c);
            yield break;
        }
        int climbTicks = -1;
        string climbWhy = null;
        yield return EnterBeltSlot(
            free,
            slot,
            (ticks, why) => (climbTicks, climbWhy) = (ticks, why),
            whileClimbing: true
        );
        // The grip there catches the wall, not the item (ClaimPress refuses a belt draw while climbing).
        if (climbWhy == null)
        {
            yield return GripAtSlot(free, slot);
            yield return Wait(0.3f);
            Script(free).Grip = 0f;
            yield return Wait(0.3f);
        }
        var held = c.data.currentItem;
        var kept = c.player.GetItemSlot(pocket.itemSlotID);
        bool stillPocketed = kept != null && !kept.IsEmpty();
        string note = F(
            $"slot {slot} (pocket {pocket.itemSlotID}): standing {standTicks} entry tick, climbing {climbTicks}; held {(held != null ? held.name : "nothing")}, the Apple still pocketed {stillPocketed}, still climbing {c.data.isClimbing}"
        );
        if (climbWhy != null)
            Fail($"no case: {climbWhy}; {note}");
        else if (climbTicks != 0)
            Fail("the free hand ticked on a filled belt slot while climbing: " + note);
        else if (held != null || !stillPocketed)
            Fail("the belt slot drew while climbing: " + note);
        else
            Note(note);
        yield return LetGoAll(c);
    }

    /// <summary>
    /// The <paramref name="left"/> hand from open air (out to its side and ahead, in no slot) into body slot
    /// <paramref name="slot"/>, resting there <see cref="BeltTickWait"/> s; then <paramref name="done"/> gets that
    /// hand's entry ticks counted from the start of the move, and why it is no case (null when it is): the hand began
    /// in a slot, never got into this one, or (with <paramref name="whileClimbing"/>) the climb ended on the way.
    /// </summary>
    IEnumerator EnterBeltSlot(
        bool left,
        int slot,
        System.Action<int, string> done,
        bool whileClimbing = false
    )
    {
        var inv = BodyInventory.Instance;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        HeadFrame(out var head, out var forward, out var right);
        yield return MoveTrack(
            left,
            head + forward * 0.35f + (left ? -right : right) * 0.45f + Vector3.down * 0.2f,
            0.4f
        );
        yield return Wait(0.2f);
        if (inv.HandInSlot(left))
        {
            done(-1, "the hand began in a slot");
            yield break;
        }
        int before = inv.EntryTicks(left);
        bool entered = false,
            climbed = true;
        yield return MoveTo(left, () => rig.Origin.TransformPoint(inv.Anchor(slot)), 0.4f);
        for (float start = Now; Now - start < BeltTickWait; )
        {
            SetHand(left, inv.Anchor(slot));
            yield return null;
            entered |= inv.HandInSlot(left);
            climbed &= c.data.isClimbing;
        }
        int ticks = inv.EntryTicks(left) - before;
        yield return MoveTrack(
            left,
            head + forward * 0.35f + (left ? -right : right) * 0.45f + Vector3.down * 0.2f,
            0.4f
        );
        done(
            ticks,
            !entered ? F($"the hand never got into slot {slot}")
                : whileClimbing && !climbed ? "the climb ended while the hand was in the slot"
                : null
        );
    }
}
