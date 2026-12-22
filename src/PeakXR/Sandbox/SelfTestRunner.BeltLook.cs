using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Inventory;
using PeakXR.VR;
using UnityEngine;
using Zorro.Core;

namespace PeakXR.Sandbox;

/// <summary>vr.634 (#313, #445): the belt while something is held. At rest a cell has no fill. A selected slot keeps the
/// game's selected cell (the icon at full colour on the light tile, 1.2x), one an empty hand reaches into is grey, and since the cells skip the depth test, a cell fades where a hand, arm or
/// held item lies between the eye and it. The slot a hand is in stays drawn. The scene: three items on the belt, the head
/// 60 degrees down.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Share of the eye-to-slot line where the hand or held item is put to cover a slot.</summary>
    const float BeltCoverAt = 0.45f;

    /// <summary>Highest cover (and alpha) a covered cell may keep.</summary>
    const float BeltCoveredMax = 0.05f;

    readonly List<string> beltLookNotes = new();

    /// <summary>The world point the head looks at: 1 m out, <see cref="BeltViewPitch"/> down.</summary>
    Vector3 beltPoint;

    IEnumerator BeltLookStep()
    {
        var c = Character.localCharacter;
        var inv = BodyInventory.Instance;
        if (!inv.Valid || !SlotGhosts.Showing)
        {
            stepSkip = "body slots or slot ghosts off";
            yield break;
        }
        beltLookNotes.Clear();
        try
        {
            // Body slot per hotbar slot.
            var body = new[] { -1, -1, -1 };
            for (int i = 0; i < inv.Count; i++)
            {
                if (inv.Slot(i).GameSlot < BodySlotLayout.MaxHotbar)
                    body[inv.Slot(i).GameSlot] = i;
            }
            for (int g = 0; g < body.Length; g++)
            {
                if (body[g] < 0)
                {
                    Fail($"no body slot for hotbar slot {g}");
                    yield break;
                }
            }
            EmptyHotbar(c);
            var fragments = new[] { AppleFragment, "Bandages", "Lantern" };
            var games = new byte[fragments.Length];
            for (int k = 0; k < fragments.Length; k++)
            {
                var item = FindItem(SandboxActions.Items, fragments[k]);
                if (
                    item == null
                    || !c.player.AddItem(item.itemID, null, out var slot)
                    || slot == null
                )
                {
                    Fail($"could not put a {fragments[k]} on the belt");
                    yield break;
                }
                games[k] = slot.itemSlotID;
            }
            yield return HandsAside();
            HeadFrame(out var head, out var level, out var side);
            beltPoint = VRRig.Instance.Origin.TransformPoint(
                head + Quaternion.AngleAxis(BeltViewPitch, side) * level
            );
            LookAtPoint(beltPoint, exact: true);
            yield return GlanceSettled(2f);
            yield return Wait(1f);

            BeltRest(body);
            if (!stepOk)
                yield break;
            yield return ShotAt("vr-634-belt-hold-look-rest", beltPoint);

            yield return BeltSelected(c, body[games[0]], body[games[2]], games[0], games[2]);
            if (!stepOk)
                yield break;

            yield return BeltHandCover(body[1]);
            if (!stepOk)
                yield break;

            yield return BeltItemCover(body[2]);
            if (!stepOk)
                yield break;

            yield return BeltReach(head, side, body[0]);
            if (!stepOk)
                yield break;

            yield return HandsAside();
        }
        finally
        {
            // A red case may leave a belt item drawn; the Compass (not a hotbar slot) drops in the step's teardown.
            var selected = c.refs.items.currentSelectedSlot;
            if (selected.IsSome && selected.Value < BodySlotLayout.MaxHotbar)
                c.refs.items.EquipSlot(Optionable<byte>.None);
            EmptyHotbar(c);
            Note(string.Join("; ", beltLookNotes));
        }
    }

    /// <summary>Hands aside, the head back on the belt: <see cref="HandsAside"/> ends the glance.</summary>
    IEnumerator BeltLookAside()
    {
        yield return HandsAside();
        LookAtPoint(beltPoint, exact: true);
        // The glance starts on the level heading and aims at the point from the next frame on.
        yield return null;
        yield return GlanceSettled(2f);
        yield return Wait(0.5f);
    }

    static Vector3 BeltSlotWorld(int i) =>
        VRRig.Instance.Origin.TransformPoint(BodyInventory.Instance.Anchor(i));

    /// <summary>A slot's drawn size over its catch diameter (1 at rest), or -1 while it is hidden.</summary>
    static float BeltGrow(int i)
    {
        var drawn = SlotGhosts.Drawn(i);
        return drawn != null
            ? drawn.localScale.x / (BodyInventory.Instance.Slot(i).Radius * 2f)
            : -1f;
    }

    /// <summary>Hands aside: every hotbar slot drawn whole, at rest size, with no fill. A fade here would empty the
    /// belt.</summary>
    void BeltRest(int[] body)
    {
        var parts = new List<string>();
        foreach (int i in body)
        {
            float grow = BeltGrow(i);
            float cover = SlotGhosts.Cover(i);
            parts.Add(F($"{i} cover {cover:0.00} x{grow:0.00}"));
            if (grow < 0f)
                Fail($"rest: slot {i} not drawn");
            else if (cover < 1f)
                Fail(F($"rest: slot {i} faded to {cover:0.00} with the hands aside"));
            else if (Mathf.Abs(grow - 1f) > 0.02f)
                Fail(F($"rest: slot {i} drawn at x{grow:0.00} of its catch size, want x1"));
            else if (SlotGhosts.TileShown(i) || SlotGhosts.GreyShown(i))
                Fail(
                    $"rest: slot {i} has a fill (white {SlotGhosts.TileShown(i)}, grey {SlotGhosts.GreyShown(i)}) with its item put away"
                );
            if (!stepOk)
                break;
        }
        beltLookNotes.Add("rest " + string.Join(", ", parts));
    }

    /// <summary>The game's selected cell: the Apple drawn into a hand keeps its icon at full colour on the light tile,
    /// grown <see cref="SlotCell.SelectedScale"/>; the Lantern's slot, framed by its uses ring, does not grow.</summary>
    IEnumerator BeltSelected(Character c, int apple, int lantern, byte appleGame, byte lanternGame)
    {
        c.refs.items.EquipSlot(Optionable<byte>.Some(appleGame));
        yield return Wait(1f);
        // The Apple in hand must not cover its own slot.
        yield return BeltLookAside();
        var inv = BodyInventory.Instance;
        float alpha = SlotGhosts.IconTint(apple).a;
        float grow = BeltGrow(apple);
        float cover = SlotGhosts.Cover(apple);
        beltLookNotes.Add(
            F($"selected {apple} icon a {alpha:0.00} x{grow:0.00} cover {cover:0.00}")
        );
        if (alpha < 0.9f)
            Fail(F($"selected: the selected slot's icon faded to a {alpha:0.00}"));
        else if (!SlotGhosts.TileShown(apple) || SlotGhosts.GreyShown(apple))
            Fail(
                $"selected: slot {apple} white {SlotGhosts.TileShown(apple)}, grey {SlotGhosts.GreyShown(apple)}, want white alone"
            );
        else if (!inv.Hovered(apple) && Mathf.Abs(grow - SlotCell.SelectedScale) > 0.02f)
            Fail(
                F(
                    $"selected: slot {apple} drawn at x{grow:0.00}, want x{SlotCell.SelectedScale:0.00}"
                )
            );
        else if (cover < 1f)
            Fail(F($"selected: slot {apple} faded to {cover:0.00} with the hands aside"));
        if (!stepOk)
            yield break;
        yield return ShotAt("vr-634-belt-hold-look-selected", beltPoint);

        c.refs.items.EquipSlot(Optionable<byte>.Some(lanternGame));
        yield return Wait(1f);
        yield return BeltLookAside();
        alpha = SlotGhosts.IconTint(lantern).a;
        grow = BeltGrow(lantern);
        bool ringed = SlotGhosts.UsesDrawn(lantern, out _) != null;
        beltLookNotes.Add(
            F($"selected lantern {lantern} icon a {alpha:0.00} x{grow:0.00} uses ring {ringed}")
        );
        if (alpha < 0.9f)
            Fail(F($"selected: the selected Lantern's icon faded to a {alpha:0.00}"));
        else if (!SlotGhosts.TileShown(lantern) || SlotGhosts.GreyShown(lantern))
            Fail(
                $"selected: the Lantern's slot white {SlotGhosts.TileShown(lantern)}, grey {SlotGhosts.GreyShown(lantern)}, want white alone"
            );
        else if (ringed && !inv.Hovered(lantern) && Mathf.Abs(grow - 1f) > 0.02f)
            Fail(
                F(
                    $"selected: the Lantern's slot inside its uses ring drawn at x{grow:0.00}, want x1"
                )
            );
        c.refs.items.EquipSlot(Optionable<byte>.None);
        yield return Wait(0.5f);
    }

    /// <summary>The open left hand between the eye and the middle slot fades that cell out: its frame, backing and
    /// icon.</summary>
    IEnumerator BeltHandCover(int middle)
    {
        var rig = VRRig.Instance;
        yield return GripTo(true, 0f, 0.1f);
        yield return MoveTo(
            true,
            () =>
                Vector3.Lerp(rig.HeadCamera.transform.position, BeltSlotWorld(middle), BeltCoverAt),
            0.6f
        );
        yield return Wait(0.5f);
        var inv = BodyInventory.Instance;
        float cover = SlotGhosts.Cover(middle);
        bool cell = SlotGhosts.CellDrawn(middle, out var frame, out var backing);
        float icon = SlotGhosts.IconTint(middle).a;
        var others = new List<string>();
        for (int i = 0; i < inv.Count; i++)
        {
            if (i != middle && inv.Slot(i).GameSlot < BodySlotLayout.MaxHotbar)
                others.Add(F($"{i} {SlotGhosts.Cover(i):0.00}"));
        }
        beltLookNotes.Add(
            F(
                $"hand over {middle} cover {cover:0.00} frame a {frame.a:0.00} backing a {backing.a:0.00} icon a {icon:0.00} (others {string.Join(", ", others)})"
            )
        );
        if (inv.Hovered(middle))
            Fail($"hand: slot {middle} hovered with the hand halfway to it");
        else if (cover > BeltCoveredMax)
            Fail(F($"hand: slot {middle} kept cover {cover:0.00} with the hand in front of it"));
        else if (!cell)
            Fail($"hand: slot {middle} not drawn as the game cell");
        else if (frame.a > BeltCoveredMax || backing.a > BeltCoveredMax || icon > BeltCoveredMax)
            Fail(
                F(
                    $"hand: slot {middle} drawn over the hand (frame a {frame.a:0.00}, backing a {backing.a:0.00}, icon a {icon:0.00})"
                )
            );
        if (!stepOk)
            yield break;
        yield return ShotAt("vr-634-belt-hold-look-hand", beltPoint);
    }

    /// <summary>A held Compass between the eye and a slot fades that cell out, and the item alone does it: the hand
    /// holding it sits outboard, off the line.</summary>
    IEnumerator BeltItemCover(int target)
    {
        yield return BeltLookAside();
        yield return GiveAndHold(FindItem(SandboxActions.Items, "Compass"));
        if (!stepOk)
            yield break;
        var rig = VRRig.Instance;
        var held = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        var hand = rig.Hand(left);
        if (!BeltHoldCentre(held, hand, left, out _))
        {
            Fail($"item: no hold pose for {Name(held)} in the hand");
            yield break;
        }
        yield return Wait(0.5f);
        // Hands aside, the item at the hip (the b50 diag pose, where cells drew over a held Compass and rope spool):
        // noted per slot only, to tell an occluder off the line from one rejected by the depth margin.
        beltLookNotes.Add(
            F($"{Name(held)} aside ({BeltCentreGap(held, hand, left)}): {BeltItemCovers()}")
        );
        // A free scripted hand is re-aimed from the head on every move (SetHand), which swings the Compass's 0.34 m
        // grip-to-centre lever: b51 landed it on the right share of the line but 0.34-0.37 m off it. The front turn is
        // fixed in the hand (AvatarPoseDriver.ItemInController), so a held turn makes the lever rigid. It is laid level
        // and inward, the hand outboard on its own side, off the line and clear of slot 2's catch sphere.
        if (!BeltHoldCentre(held, hand, left, out var start))
        {
            Fail($"item: {Name(held)} left the hand before the aim");
            yield break;
        }
        var lever = start - hand.position;
        var level = Vector3.ProjectOnPlane(rig.HeadCamera.transform.right, Vector3.up).normalized;
        var swing = Quaternion.FromToRotation(lever, (left ? level : -level) * lever.magnitude);
        var toTrack = Quaternion.Inverse(rig.Origin.rotation);
        HoldTurn(left, toTrack * swing * rig.Origin.rotation * Script(left).Rotation);
        yield return null;
        // The hand goes where its hold pose puts the item's centre on the line, re-read each frame. The checks read the
        // drawn item (the occluder), which a weld held back would leave off the line: a missed aim.
        yield return MoveTo(
            left,
            () =>
            {
                var point = Vector3.Lerp(
                    rig.HeadCamera.transform.position,
                    BeltSlotWorld(target),
                    BeltCoverAt
                );
                return BeltHoldCentre(held, hand, left, out var centre)
                    ? point - (centre - hand.position)
                    : point;
            },
            0.6f
        );
        yield return Wait(0.5f);
        FreeTurn(left);
        var inv = BodyInventory.Instance;
        float cover = SlotGhosts.Cover(target);
        float byItem = SlotGhosts.ItemCover(target);
        bool on = BeltOccluderOn(target, out float share, out float off, out string where);
        beltLookNotes.Add(
            F(
                $"{Name(held)} over {target} cover {cover:0.00} (item alone {byItem:0.00}); {where}; {BeltCentreGap(held, hand, left)}; hand {Vector3.Distance(hand.position, BeltSlotWorld(target)):0.000} m from the slot"
            )
        );
        if (!on)
            Fail($"item: no held-item occluder gathered ({where})");
        else if (Mathf.Abs(share - BeltCoverAt) > BeltAimShare || off > BeltAimOff)
            Fail(
                F(
                    $"item: aim missed, the drawn item is not on the line to {target} ({where}; {BeltCentreGap(held, hand, left)})"
                )
            );
        else if (inv.Hovered(target))
            Fail($"item: slot {target} hovered with the item 45 % of the way to it");
        else if (inv.StowTarget == target)
            Fail($"item: slot {target} is the stow target with the item 45 % of the way to it");
        else if (cover > BeltCoveredMax)
            Fail(
                F($"item: slot {target} kept cover {cover:0.00} with the held item in front of it")
            );
        else if (byItem > BeltCoveredMax)
            Fail(
                F(
                    $"item: the held item alone leaves slot {target} at cover {byItem:0.00}; only its hand covers it"
                )
            );
        if (!stepOk)
            yield break;
        yield return ShotAt("vr-634-belt-hold-look-item", beltPoint);
        yield return DropHeld();
    }

    /// <summary>How far the aimed item may land from <see cref="BeltCoverAt"/> along the line (share) and off it (m)
    /// before the case reports a missed aim rather than a cover fault.</summary>
    const float BeltAimShare = 0.1f;

    const float BeltAimOff = 0.05f;

    /// <summary>The held item's bounds centre in the controller's hold pose, at its drawn size and turn
    /// (<see cref="HeldItemPoints.World"/>): where the weld carries it while nothing holds it back.</summary>
    static bool BeltHoldCentre(Item held, Transform hand, bool left, out Vector3 centre)
    {
        centre = default;
        var info = held != null ? HeldItemPoints.Info(held) : null;
        return info != null
            && info.BoundsMax != info.BoundsMin
            && HeldItemPoints.World(
                held,
                hand,
                left,
                (info.BoundsMin + info.BoundsMax) * 0.5f,
                out centre
            );
    }

    /// <summary>How far the drawn item (the occluder's centre) is from its centre in the hand's hold pose: near 0
    /// while welded, larger while the world holds it back.</summary>
    static string BeltCentreGap(Item held, Transform hand, bool left) =>
        BeltHoldCentre(held, hand, left, out var hold)
        && SlotGhosts.HeldOccluder(out var a, out var b, out _, out _)
            ? F($"drawn item {Vector3.Distance((a + b) * 0.5f, hold):0.000} m off its hold pose")
            : "no hold pose or occluder";

    /// <summary>Every hotbar slot's cover against the held item alone, with where the item's occluder sits on the
    /// line to it.</summary>
    static string BeltItemCovers()
    {
        var inv = BodyInventory.Instance;
        var parts = new List<string>();
        for (int i = 0; i < inv.Count; i++)
        {
            if (inv.Slot(i).GameSlot < BodySlotLayout.MaxHotbar)
            {
                BeltOccluderOn(i, out _, out _, out string where);
                parts.Add(F($"{i} item {SlotGhosts.ItemCover(i):0.00} ({where})"));
            }
        }
        return string.Join(", ", parts);
    }

    /// <summary>Where the held item's occluder sits against the eye-to-slot line: its centre's share of the line and
    /// distance off it, the share of its axis point nearest the line, and the share past which the depth margin (one catch radius, as SlotGhosts.CellCover) rejects
    /// it; false while there is none.</summary>
    static bool BeltOccluderOn(int slot, out float share, out float off, out string note)
    {
        share = off = 0f;
        if (!SlotGhosts.HeldOccluder(out var a, out var b, out float radius, out var eye))
        {
            note = "no item occluder";
            return false;
        }
        var line = BeltSlotWorld(slot) - eye;
        float dc = line.magnitude;
        if (dc < 1e-4f)
        {
            note = "slot at the eye";
            return false;
        }
        var u = line / dc;
        var mid = (a + b) * 0.5f;
        float t = Vector3.Dot(mid - eye, u);
        share = t / dc;
        off = Vector3.Distance(mid, eye + u * t);
        // The depth test reads the axis point nearest the line, as Core SlotCover does.
        var v = b - a;
        float vv = Vector3.Dot(v, v);
        float vu = Vector3.Dot(v, u);
        float den = vv - vu * vu;
        var w0 = a - eye;
        float at =
            den > 1e-8f ? Mathf.Clamp01((vu * Vector3.Dot(u, w0) - Vector3.Dot(v, w0)) / den) : 0f;
        float near = Vector3.Dot(w0 + at * v, u) / dc;
        float margin =
            BodyInventory.Instance.Slot(slot).Radius * VRRig.Instance.Origin.lossyScale.x;
        note = F(
            $"occluder r {radius:0.000} m, {Vector3.Distance(a, b):0.000} m long, centre at {share:0.00} of the {dc:0.00} m line to {slot}, {off:0.000} m off it, nearest point at {near:0.00}, depth reject past {(dc - margin) / dc:0.00}"
        );
        return true;
    }

    /// <summary>An empty hand reaching into a filled slot turns it grey, since its grip would draw the item, and keeps it
    /// drawn: the cue is about that hand.</summary>
    IEnumerator BeltReach(Vector3 head, Vector3 side, int slot)
    {
        var inv = BodyInventory.Instance;
        yield return BeltLookAside();
        // The hand on the slot's own side.
        bool left = Vector3.Dot(inv.Anchor(slot) - head, side) < 0f;
        yield return GripTo(left, 0f, 0.1f);
        yield return MoveTo(left, () => BeltSlotWorld(slot), 0.6f);
        yield return Wait(0.5f);
        float cover = SlotGhosts.Cover(slot);
        bool hovered = inv.Hovered(slot);
        bool grey = SlotGhosts.GreyShown(slot);
        beltLookNotes.Add(F($"reach {slot} hovered {hovered} cover {cover:0.00} grey {grey}"));
        if (!hovered)
            Fail($"reach: slot {slot} not hovered with the {Side(left)} hand in it");
        else if (cover < 1f)
            Fail(F($"reach: slot {slot} faded to {cover:0.00} with the hand in it"));
        else if (!grey || SlotGhosts.TileShown(slot))
            Fail(
                $"reach: slot {slot} grey {grey}, white {SlotGhosts.TileShown(slot)} under an empty hand that would draw from it, want grey ({PhysicalInteraction.PreviewNote(left)})"
            );
        if (!stepOk)
            yield break;
        yield return ShotAt("vr-634-belt-hold-look-reach", beltPoint);
    }
}
