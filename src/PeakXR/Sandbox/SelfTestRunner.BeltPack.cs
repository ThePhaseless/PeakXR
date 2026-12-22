using System.Collections;
using System.Collections.Generic;
using BepInEx.Configuration;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Inventory;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.672-belt-pack-slot</c> (#464): the pack's own belt slot, there only while a pack is worn, beside the item slots
/// on the main hand's side. Its grip takes the pack, a pack let go there or over an item slot goes on the back, an item
/// let go there goes into a pocket, and the cell shows each of these before the hand acts. Every case runs with either
/// hand as the main one, so the slot is met on both sides.
/// </summary>
internal sealed partial class SelfTestRunner
{
    readonly List<string> beltPackNotes = new();

    /// <summary><see cref="BodyInventory.StowTicks"/> and the hand's entry ticks before the last <see cref="EnterSlot"/>.</summary>
    int packStowTicks;
    int packEntryTicks;

    /// <summary>What a step's settings start from, put back after each case that changes one.</summary>
    ConfigEntry<bool> beltPackSetting,
        overShoulderSetting,
        packPanelSetting,
        holsterSetting;

    IEnumerator BeltPackSlotStep()
    {
        var inv = BodyInventory.Instance;
        if (!inv.Valid || !SlotGhosts.Showing || !PackHold.PanelOn)
        {
            stepSkip = "body slots, the slot ghosts or Inventory.PackPanel off";
            yield break;
        }
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        var filler = FindItem(SandboxActions.Items, "Bandages");
        var pack = PackPrefab(BackpackSlot.BackpackType.Backpack);
        if (
            apple == null
            || filler == null
            || pack == null
            || !Plugin.Settings.TryGetEntry("Inventory", "BackpackSlot", out beltPackSetting)
            || !Plugin.Settings.TryGetEntry(
                "Inventory",
                "BackpackOverShoulder",
                out overShoulderSetting
            )
            || !Plugin.Settings.TryGetEntry("Inventory", "PackPanel", out packPanelSetting)
            || !Plugin.Settings.TryGetEntry("Inventory", "HolsterOnRelease", out holsterSetting)
            || !Plugin.Settings.TryGetEntry<string>("Input", "DominantHand", out var dominant)
        )
        {
            Fail(
                "needs an Apple, Bandages, a Backpack and the Inventory and DominantHand settings"
            );
            yield break;
        }
        string handWas = dominant.Value;
        OnRestore(() => dominant.Value = handWas);
        foreach (var setting in new[] { beltPackSetting, overShoulderSetting, holsterSetting })
        {
            bool was = setting.Value;
            OnRestore(() => setting.Value = was);
            setting.Value = true;
        }
        OnRestore(() => packPanelSetting.Value = true);
        // The dropped and thrown packs land ahead: open ground first, as vr.29.
        if (!ClearHeading(Character.localCharacter, VRRig.Instance, out float turn, out string why))
        {
            Fail("no open ground to drop the pack on in any heading: " + why);
            yield break;
        }
        VRRig.Instance.RotateYaw(turn);
        yield return Wait(0.5f);
        beltPackNotes.Clear();
        try
        {
            foreach (bool left in new[] { false, true })
            {
                dominant.Value = left ? "Left" : "Right";
                yield return Frames(3);
                if (VRInput.LeftHanded != left)
                {
                    Fail($"Input.DominantHand {dominant.Value} did not make that the main hand");
                    yield break;
                }
                var cases = new[]
                {
                    NoPackCase(left),
                    WornPackCase(left, pack),
                    TakeAndWearCase(left, pack, "take and wear"),
                    BesideItemCase(left, pack, apple),
                    StashCase(left, pack, apple, filler),
                    PackOverItemCase(left, pack, apple, PackFrom.Ground, true),
                    PackOverItemCase(left, pack, apple, PackFrom.Slot, true),
                    PackOverItemCase(left, pack, apple, PackFrom.BesideItem, true),
                    PackOverItemCase(left, pack, apple, PackFrom.Ground, false),
                    ThrownPackCase(left, pack, null),
                    ThrownPackCase(left, pack, apple),
                    ThrownItemCase(left, pack, apple),
                    HolsterOffCase(left, pack),
                    ItemOverPackCase(left, pack, apple),
                    ItemOverPositionCase(left, pack, apple),
                    BothActCase(left, pack, apple),
                    PackTypeCase(left, apple, BackpackSlot.BackpackType.Fannypack),
                    PackTypeCase(left, apple, BackpackSlot.BackpackType.Jetpack),
                    PackTypeCase(left, apple, BackpackSlot.BackpackType.Rocketpack),
                    PanelOffCase(left, pack, apple),
                    ShoulderOffCase(left, pack),
                    SlotYieldsCase(left, pack),
                };
                foreach (var body in cases)
                {
                    yield return body;
                    if (!stepOk)
                        yield break;
                }
            }
            yield return ClearBack();
        }
        finally
        {
            Note(string.Join("; ", beltPackNotes));
        }
    }

    // ---------------------------------------------------------------- shared

    /// <summary>The pack's belt slot, or -1 while it is not there.</summary>
    static int BeltPackSlot()
    {
        var inv = BodyInventory.Instance;
        for (int i = 0; inv.Valid && i < inv.Count; i++)
            if (inv.Slot(i).GameSlot == 3 && !inv.Slot(i).Back)
                return i;
        return -1;
    }

    /// <summary>The item position nearest the pack's slot, on the main hand's side.</summary>
    static int NearPosition(bool left) => left ? 0 : BodySlotLayout.MaxHotbar - 1;

    /// <summary>Empty hands, hotbar and ground, the game's order, and <paramref name="worn"/> on the back (null: none).</summary>
    IEnumerator PackCaseStart(bool left, Backpack worn, string label)
    {
        yield return ClearBack();
        yield return StowCaseStart(left);
        if (!stepOk)
            yield break;
        yield return MoveTo(!left, () => HandFront(!left), 0.3f);
        ClearGroundPacks();
        if (worn == null)
            yield break;
        yield return WearNew(worn);
        if (stepOk && BeltPackSlot() < 0)
            Fail($"{label}: no belt slot for the worn {worn.name}");
    }

    /// <summary>The hand goes straight in to slot <paramref name="slot"/> and rests there; the ticks are counted from
    /// outside every slot.</summary>
    IEnumerator EnterSlot(bool left, int slot, string label)
    {
        var inv = BodyInventory.Instance;
        yield return MoveTo(left, () => VRRig.Instance.Origin.TransformPoint(Approach(slot)), 0.4f);
        yield return Frames(2);
        if (inv.HandInSlot(left))
        {
            Fail($"{label}: the {Side(left)} hand is in a slot before it goes to slot {slot}");
            yield break;
        }
        packStowTicks = inv.StowTicks;
        packEntryTicks = inv.EntryTicks(left);
        yield return RestInSlot(left, slot, label);
    }

    IEnumerator RestInSlot(bool left, int slot, string label)
    {
        var inv = BodyInventory.Instance;
        yield return MoveTo(left, () => PositionWorld(slot), 0.5f);
        if (OverReach(left) is { } far)
        {
            Fail(label + ": " + far);
            yield break;
        }
        for (float end = Now + 0.3f; Now < end; )
        {
            SetHand(left, inv.Anchor(slot));
            yield return null;
        }
        yield return stowEndOfFrame;
    }

    /// <summary>The hand stays in slot <paramref name="slot"/> and opens there.</summary>
    IEnumerator OpenInSlot(bool left, int slot)
    {
        for (float start = Now; Now - start < 0.3f; )
        {
            SetHand(left, BodyInventory.Instance.Anchor(slot));
            Script(left).Grip = Mathf.Clamp01((0.3f - (Now - start)) / 0.3f);
            yield return null;
        }
        Script(left).Grip = 0f;
    }

    /// <summary>A free hand takes the pack at its belt slot: into the hand, or beside the other hand's item.</summary>
    IEnumerator TakeAtBelt(bool left, string label)
    {
        var c = Character.localCharacter;
        yield return OpenFirst(left);
        yield return EnterSlot(left, BeltPackSlot(), label);
        if (!stepOk)
            yield break;
        yield return GripAtSlot(left, BeltPackSlot());
        bool beside = HeldItem() != null && HeldItem() is not Backpack;
        yield return UntilPack(
            () => beside ? WornCarry(c, left) : HeldCarry(c, left),
            2f,
            $"{label}: the {Side(left)} grip at the belt slot did not take the pack"
        );
    }

    /// <summary>Fails unless the pack's cell has this fill, and the badge or the red frame only when told.</summary>
    void ExpectPackCell(string label, CellFill fill, Item badge = null, bool red = false)
    {
        int i = BeltPackSlot();
        if (i < 0 || SlotGhosts.Drawn(i) == null)
        {
            Fail($"{label}: the pack's cell is not drawn (slot {i}): {PackNote()}");
            return;
        }
        bool grey = SlotGhosts.GreyShown(i),
            white = SlotGhosts.TileShown(i),
            isRed = SlotGhosts.RedShown(i);
        if (grey != (fill == CellFill.Acts) || white != (fill == CellFill.Out) || isRed != red)
            Fail(
                $"{label}: the pack's cell is grey {grey}, white {white}, red {isRed}, want fill {fill}, red {red}: {PackNote()}"
            );
        ExpectIcon(label, i, Character.localCharacter.player.backpackSlot.prefab);
        var shown = SlotGhosts.BadgeShown(out int at);
        if (badge == null ? shown != null : at != i || shown != badge.UIData.GetIcon())
            Fail(
                $"{label}: badge {(shown != null ? shown.name : "none")} on slot {at}, want {(badge != null ? badge.name + " on " + i : "none")}"
            );
    }

    /// <summary>Fails unless exactly item position <paramref name="grey"/> is grey and <paramref name="white"/> white
    /// (-1: none).</summary>
    void ExpectPositions(string label, int grey, int white)
    {
        for (int i = 0; i < BodySlotLayout.MaxHotbar; i++)
            if (SlotGhosts.GreyShown(i) != (i == grey) || SlotGhosts.TileShown(i) != (i == white))
                Fail(
                    $"{label}: position {i} is grey {SlotGhosts.GreyShown(i)}, white {SlotGhosts.TileShown(i)}, want grey at {grey} and white at {white}"
                );
    }

    void ExpectStowTicks(string label, int want)
    {
        int ticks = BodyInventory.Instance.StowTicks - packStowTicks;
        if (ticks != want)
            Fail($"{label}: {ticks} stow ticks, want {want}");
    }

    /// <summary>The pack ends on the back with no carry, and none lies on the ground.</summary>
    IEnumerator ExpectWorn(string label)
    {
        var c = Character.localCharacter;
        yield return UntilPack(
            () => !Carrier.Active && !PackInHand(c) && BackFilled(c),
            2f,
            label + ": the pack did not go on the back"
        );
        if (!stepOk)
            yield break;
        yield return Wait(0.3f);
        if (!BackFilled(c) || PackInHand(c))
            Fail($"{label}: the pack did not stay on the back: {PackNote()}");
        if (NewGroundPack() is { } dropped)
            Fail($"{label}: {dropped.name} was dropped: {PackNote()}");
    }

    /// <summary>A pack on the ground that was not there when the step began, or null.</summary>
    Backpack NewGroundPack()
    {
        foreach (var b in FindObjectsByType<Backpack>(FindObjectsSortMode.None))
            if (b.itemState == ItemState.Ground && !itemsBefore.Contains(b.GetInstanceID()))
                return b;
        return null;
    }

    // ---------------------------------------------------------------- the slot itself

    /// <summary>No pack: nothing is drawn at the place, and a hand there is in no slot.</summary>
    IEnumerator NoPackCase(bool left)
    {
        string label = $"{Side(left)} no pack";
        var inv = BodyInventory.Instance;
        yield return PackCaseStart(left, null, label);
        if (!stepOk)
            yield break;
        // The hidden slot is still laid out, one past the count.
        int hidden = inv.Count;
        if (BeltPackSlot() >= 0 || SlotGhosts.Drawn(hidden) != null)
        {
            Fail($"{label}: the pack's slot is there with an empty back");
            yield break;
        }
        yield return RestInSlot(left, hidden, label);
        if (stepOk && inv.HandInSlot(left))
            Fail($"{label}: a hand at the hidden slot's place is in a slot");
    }

    /// <summary>Worn: the pack's icon with no fill, on the main hand's side, in view of a look down. With the setting off
    /// it is gone, the item slots stand where they did, and the shoulder still takes and wears.</summary>
    IEnumerator WornPackCase(bool left, Backpack pack)
    {
        string label = $"{Side(left)} worn";
        var c = Character.localCharacter;
        var inv = BodyInventory.Instance;
        yield return PackCaseStart(left, pack, label);
        if (!stepOk)
            yield break;
        yield return stowEndOfFrame;
        int slot = BeltPackSlot();
        ExpectPackCell(label, CellFill.None);
        if (inv.Slot(slot).Offset.X < 0f != left)
            Fail($"{label}: the slot is not on the main hand's side ({inv.Slot(slot).Offset})");
        HeadFrame(out var head, out var forward, out var right);
        var look = Quaternion.AngleAxis(BeltViewPitch, right) * forward;
        float off = Vector3.Angle(look, inv.Anchor(slot) - head);
        beltPackNotes.Add(F($"{label}: {off:0} deg off a look down"));
        if (off > 50f)
            Fail(
                F($"{label}: the slot is {off:0} degrees off a {BeltViewPitch:0} degree look down")
            );
        if (!stepOk)
            yield break;
        yield return ShotAt("vr-672-worn-" + Side(left), PositionWorld(slot));
        if (left)
            yield return ShotAt("vr-672-left-handed", PositionWorld(NearPosition(left)));

        var with = new System.Numerics.Vector3[BodySlotLayout.MaxHotbar];
        for (int i = 0; i < with.Length; i++)
            with[i] = inv.Slot(i).Offset;
        beltPackSetting.Value = false;
        yield return Frames(2);
        yield return stowEndOfFrame;
        if (BeltPackSlot() >= 0 || SlotGhosts.Drawn(slot) != null)
            Fail($"{label}: the slot is there with Inventory.BackpackSlot off");
        for (int i = 0; i < with.Length; i++)
            if (inv.Slot(i).Offset != with[i])
                Fail($"{label}: position {i} moved from {with[i]} to {inv.Slot(i).Offset}");
        if (!stepOk)
            yield break;
        yield return ShoulderGrip(left);
        yield return UntilPack(
            () => HeldCarry(c, left),
            2f,
            label + ": with the belt slot off the shoulder did not give the pack"
        );
        if (!stepOk)
            yield break;
        yield return SlowOpenAt(left, ShoulderWorld);
        yield return ExpectWorn(label + ", over the shoulder");
        beltPackSetting.Value = true;
    }

    /// <summary>An empty hand at the slot turns it grey and ticks once; its grip takes the pack, the cell is white while
    /// the pack is away and grey over the slot again, where the release wears it.</summary>
    IEnumerator TakeAndWearCase(bool left, Backpack pack, string what)
    {
        string label = $"{Side(left)} {what}";
        var inv = BodyInventory.Instance;
        yield return PackCaseStart(left, pack, label);
        if (!stepOk)
            yield break;
        int slot = BeltPackSlot();
        yield return EnterSlot(left, slot, label);
        if (!stepOk)
            yield break;
        ExpectPackCell(label + ", hand at it", CellFill.Acts);
        int ticks = inv.EntryTicks(left) - packEntryTicks;
        if (ticks != 1)
            Fail($"{label}: {ticks} entry ticks, want 1");
        if (!stepOk)
            yield break;
        yield return ShotAt("vr-672-hover-" + Side(left), PositionWorld(slot));
        yield return TakeAtBelt(left, label);
        if (!stepOk)
            yield break;
        yield return MoveTo(left, () => ChestFront(), 0.5f);
        yield return Wait(0.3f);
        yield return stowEndOfFrame;
        ExpectPackCell(label + ", pack in hand", CellFill.Out);
        if (!stepOk)
            yield break;
        yield return ShotAt("vr-672-out-" + Side(left), PositionWorld(slot));
        yield return EnterSlot(left, slot, label);
        if (!stepOk)
            yield break;
        ExpectPackCell(label + ", pack over it", CellFill.Acts);
        ExpectStowTicks(label, 1);
        if (!stepOk)
            yield break;
        yield return ShotAt("vr-672-wear-" + Side(left), PositionWorld(slot));
        yield return OpenInSlot(left, slot);
        yield return ExpectWorn(label);
    }

    /// <summary>An Apple in the other hand: the pack comes beside it, and goes back on over its slot with the Apple still
    /// held.</summary>
    IEnumerator BesideItemCase(bool left, Backpack pack, Item apple)
    {
        string label = $"{Side(left)} beside an item";
        yield return PackCaseStart(left, pack, label);
        if (!stepOk)
            yield break;
        yield return GiveTo(!left, apple);
        if (!stepOk)
            yield break;
        yield return TakeAtBelt(left, label);
        if (!stepOk)
            yield break;
        int slot = BeltPackSlot();
        yield return MoveTo(left, () => HandFront(left), 0.5f);
        yield return stowEndOfFrame;
        ExpectPackCell(label + ", both out", CellFill.Out);
        ExpectPositions(label + ", both out", -1, 0);
        if (!stepOk)
            yield break;
        yield return EnterSlot(left, slot, label);
        if (!stepOk)
            yield break;
        ExpectPackCell(label + ", pack over it", CellFill.Acts);
        ExpectPositions(label + ", pack over it", -1, 0);
        ExpectStowTicks(label, 1);
        if (!stepOk)
            yield break;
        yield return OpenInSlot(left, slot);
        yield return ExpectWorn(label);
        if (stepOk && !Holding(apple))
            Fail($"{label}: the Apple left the other hand: {PackNote()}");
    }

    /// <summary>An Apple over the worn pack's slot shows as a badge and goes into a pocket; one the pack refuses, and one
    /// with every pocket full, get a red frame and stay in hand.</summary>
    IEnumerator StashCase(bool left, Backpack pack, Item apple, Item filler)
    {
        string label = $"{Side(left)} stash";
        var c = Character.localCharacter;
        yield return PackCaseStart(left, pack, label);
        if (!stepOk)
            yield break;
        int slot = BeltPackSlot();
        yield return GiveTo(left, apple);
        if (!stepOk)
            yield break;
        // The held instance's copy of the data, which goes with it.
        HeldItem().UIData.canBackpack = false;
        yield return RefusedAtPack(left, slot, label + ", an item packs refuse");
        if (!stepOk)
            yield break;
        yield return DropHeld();
        if (!stepOk)
            yield break;
        Script(left).Grip = 0f;
        yield return GiveTo(left, apple);
        if (!stepOk)
            yield break;
        yield return StashAtBelt(left, slot, apple, label, "vr-672-stash-" + Side(left));
        if (!stepOk)
            yield break;
        // The rest filled by the game's own stash.
        int pockets = c.refs.backpackHandler.activeBackpackVisuals.slotCount;
        for (int p; (p = EmptyPocket(WornData(c), pockets)) >= 0; )
        {
            yield return MoveTo(left, () => ChestFront(), 0.2f);
            yield return OpenFirst(left);
            yield return GiveTo(left, filler);
            if (!stepOk)
                yield break;
            c.refs.backpackHandler.StashInBackpack(c, (byte)p);
            int filled = p;
            yield return UntilPack(
                () => HeldItem() == null && EmptyPocket(WornData(c), pockets) != filled,
                2f,
                $"{label}: pocket {p} not filled"
            );
            if (!stepOk)
                yield break;
        }
        yield return OpenFirst(left);
        yield return GiveTo(left, apple);
        if (!stepOk)
            yield break;
        yield return RefusedAtPack(
            left,
            slot,
            label + ", pockets full",
            "vr-672-full-" + Side(left)
        );
    }

    /// <summary>The held item over the pack's slot: grey with its badge, one tick, and the release puts it into a
    /// pocket.</summary>
    IEnumerator StashAtBelt(bool left, int slot, Item item, string label, string shot = null)
    {
        var c = Character.localCharacter;
        yield return EnterSlot(left, slot, label);
        if (!stepOk)
            yield break;
        ExpectPackCell(label, CellFill.Acts, item);
        ExpectStowTicks(label, 1);
        if (!stepOk)
            yield break;
        if (shot != null)
            yield return ShotAt(shot, PositionWorld(slot));
        yield return OpenInSlot(left, slot);
        yield return UntilPack(
            () => !Holding(item) && PocketOf(WornData(c), item.itemID) >= 0,
            2f,
            $"{label}: the {item.name} did not go into a pocket"
        );
    }

    /// <summary>The held item over the pack's slot is refused: red, no fill, no tick, and it stays in hand.</summary>
    IEnumerator RefusedAtPack(bool left, int slot, string label, string shot = null)
    {
        var held = HeldItem();
        yield return EnterSlot(left, slot, label);
        if (!stepOk)
            yield break;
        ExpectPackCell(label, CellFill.None, red: true);
        ExpectRed(label, false);
        ExpectStowTicks(label, 0);
        if (!stepOk)
            yield break;
        if (shot != null)
            yield return ShotAt(shot, PositionWorld(slot));
        yield return OpenInSlot(left, slot);
        yield return Wait(0.5f);
        if (held == null || HeldItem() != held)
            Fail($"{label}: the refused item left the hand: {PackNote()}");
    }

    // ---------------------------------------------------------------- a pack over the item positions

    enum PackFrom
    {
        Ground,
        Slot,
        BesideItem,
    }

    /// <summary>A carried pack does not fit an item position: its own cell turns grey (with that cell off, the tick alone
    /// tells), sliding on ticks no second time, and the release puts it on the back with the belt as it was.</summary>
    IEnumerator PackOverItemCase(bool left, Backpack pack, Item apple, PackFrom from, bool slotOn)
    {
        string label =
            $"{Side(left)} pack over an item slot ({from}{(slotOn ? "" : ", belt slot off")})";
        var c = Character.localCharacter;
        yield return PackCaseStart(left, from == PackFrom.Ground ? null : pack, label);
        if (!stepOk)
            yield break;
        bool beside = from == PackFrom.BesideItem;
        if (from == PackFrom.Ground)
        {
            Backpack ground = null;
            yield return SettledPack(pack, PropSetOut, p => ground = p);
            if (!stepOk || ground == null)
                yield break;
            yield return GroundGrip(left, ground);
            if (!stepOk)
                yield break;
            yield return UntilPack(
                () => HeldCarry(c, left),
                2f,
                label + ": the ground pack is not carried in that hand"
            );
        }
        else
        {
            if (beside)
            {
                yield return GiveTo(!left, apple);
                if (!stepOk)
                    yield break;
            }
            yield return TakeAtBelt(left, label);
        }
        if (!stepOk)
            yield break;
        beltPackSetting.Value = slotOn;
        yield return Frames(2);
        yield return EnterSlot(left, NearPosition(left), label);
        for (int leg = 0; leg < 2; leg++)
        {
            if (!stepOk)
                yield break;
            if (leg == 1)
            {
                yield return RestInSlot(left, 1, label);
                if (!stepOk)
                    yield break;
            }
            string at = label + (leg == 0 ? "" : ", slid on");
            if (slotOn)
                ExpectPackCell(at, CellFill.Acts);
            ExpectPositions(at, -1, beside ? 0 : -1);
            ExpectStowTicks(at, 1);
        }
        if (!stepOk)
            yield break;
        if (slotOn)
            yield return ShotAt(
                $"vr-672-pack-over-item-{from}-{Side(left)}",
                PositionWorld(NearPosition(left))
            );
        yield return OpenInSlot(left, 1);
        yield return ExpectWorn(label);
        beltPackSetting.Value = true;
        if (!stepOk)
            yield break;
        ExpectOrder(label, "0,1,2");
        if (beside && !Holding(apple))
            Fail($"{label}: the Apple left the other hand: {PackNote()}");
    }

    /// <summary>The pack taken from its slot and swung forward through an item slot is thrown: a throw passes the
    /// belt. Beside an <paramref name="apple"/> in the other hand (null: none) it drops there instead of going on.</summary>
    IEnumerator ThrownPackCase(bool left, Backpack pack, Item apple)
    {
        bool beside = apple != null;
        string label =
            $"{Side(left)} pack thrown through the belt{(beside ? " beside an item" : "")}";
        var c = Character.localCharacter;
        yield return PackCaseStart(left, pack, label);
        if (!stepOk)
            yield break;
        if (beside)
        {
            yield return GiveTo(!left, apple);
            if (!stepOk)
                yield break;
        }
        yield return TakeAtBelt(left, label);
        if (!stepOk)
            yield break;
        yield return SwingThrough(left, NearPosition(left), label, beside);
        if (!stepOk)
            yield break;
        yield return UntilPack(
            () => !BackFilled(c) && NewGroundPack() != null,
            2f,
            label + ": the pack did not leave the hand"
        );
        if (stepOk && beside && !Holding(apple))
            Fail($"{label}: the Apple left the other hand: {PackNote()}");
    }

    /// <summary>An Apple drawn from the belt and swung through the pack's slot is thrown, not stashed (#83).</summary>
    IEnumerator ThrownItemCase(bool left, Backpack pack, Item apple)
    {
        string label = $"{Side(left)} item thrown through the pack slot";
        var c = Character.localCharacter;
        yield return PackCaseStart(left, pack, label);
        if (!stepOk)
            yield break;
        c.player.AddItem(apple.itemID, null, out _);
        yield return DrawAtPosition(left, 0, apple, label);
        if (!stepOk)
            yield break;
        yield return SwingThrough(left, BeltPackSlot(), label);
        if (!stepOk)
            yield break;
        yield return UntilPack(() => HeldItem() == null, 2f, label + ": the Apple stayed in hand");
        if (stepOk && (SlotHolds(c, 0, apple.itemID) || PocketOf(WornData(c), apple.itemID) >= 0))
            Fail($"{label}: the thrown Apple was put away");
    }

    /// <summary>vr.601's swing: the grip opens in slot <paramref name="slot"/> at 6 m/s. No grey cell, no predicted stow and
    /// no tick on the way, and one throw; a pack carried <paramref name="beside"/> an item is no held item, so it ends its
    /// carry with none.</summary>
    IEnumerator SwingThrough(bool left, int slot, string label, bool beside = false)
    {
        var inv = BodyInventory.Instance;
        HeadFrame(out _, out var forward, out _);
        var windup = inv.Anchor(slot) - forward * 0.63f;
        var release = windup + forward * 0.9f;
        yield return MoveTo(left, () => ChestFront(), 0.3f);
        yield return MoveTo(left, () => VRRig.Instance.Origin.TransformPoint(windup), 0.4f);
        yield return Wait(0.2f);
        StartClear(left, label + " windup");
        if (!stepOk)
            yield break;
        int ticks = inv.StowTicks;
        int throws = PhysicalInteraction.ThrowCount;
        for (float start = Now; ; )
        {
            float t = Mathf.Clamp01((Now - start) / 0.15f);
            SetHand(left, Vector3.Lerp(windup, release, t));
            if (t >= 0.7f)
                Script(left).Grip = 0f;
            yield return stowEndOfFrame;
            bool grey = false;
            for (int i = 0; i < inv.Count; i++)
                grey |= SlotGhosts.GreyShown(i);
            if (inv.StowTarget >= 0 || (grey && (beside ? Carrier.Active : HeldItem() != null)))
            {
                Fail(
                    F(
                        $"{label}: grey {grey} or a stow predicted at slot {inv.StowTarget} at t {t:0.00} of the swing"
                    )
                );
                yield break;
            }
            if (t >= 1f)
                break;
        }
        yield return WaitFor(
            () => beside ? !Carrier.Active : PhysicalInteraction.ThrowCount > throws,
            1f
        );
        int want = beside ? 0 : 1;
        if (PhysicalInteraction.ThrowCount != throws + want)
            Fail(
                $"{label}: {PhysicalInteraction.ThrowCount - throws} throws, want {want}: {PackNote()}"
            );
        else if (inv.StowTicks != ticks)
            Fail($"{label}: {inv.StowTicks - ticks} stow ticks on a throw");
    }

    /// <summary>With <c>Inventory.HolsterOnRelease</c> off the item slots take no pack: it drops there, and still goes on
    /// over its own slot.</summary>
    IEnumerator HolsterOffCase(bool left, Backpack pack)
    {
        string label = $"{Side(left)} HolsterOnRelease off";
        var c = Character.localCharacter;
        yield return PackCaseStart(left, pack, label);
        if (!stepOk)
            yield break;
        yield return TakeAtBelt(left, label);
        if (!stepOk)
            yield break;
        holsterSetting.Value = false;
        // Over its own slot first: worn, so the same pack is there for the drop.
        yield return MoveTo(left, () => ChestFront(), 0.4f);
        yield return EnterSlot(left, BeltPackSlot(), label);
        if (!stepOk)
            yield break;
        yield return OpenInSlot(left, BeltPackSlot());
        yield return ExpectWorn(label + ", over the pack slot");
        if (!stepOk)
            yield break;
        // Past the guard that keeps a wear from starting a carry again.
        yield return Wait(0.5f);
        yield return TakeAtBelt(left, label);
        if (!stepOk)
            yield break;
        yield return MoveTo(left, () => ChestFront(), 0.4f);
        yield return EnterSlot(left, NearPosition(left), label);
        if (!stepOk)
            yield break;
        ExpectPackCell(label + ", over an item slot", CellFill.Out);
        ExpectStowTicks(label, 0);
        if (!stepOk)
            yield break;
        yield return OpenInSlot(left, NearPosition(left));
        yield return UntilPack(
            () => !BackFilled(c) && NewGroundPack() != null,
            2f,
            label + ": the pack let go over an item slot was not dropped"
        );
        holsterSetting.Value = true;
    }

    // ---------------------------------------------------------------- the pack in one hand, an item in the other

    /// <summary>The Apple in the main hand, the pack carried by the other in front of the chest.</summary>
    IEnumerator BothHeldStart(bool left, Backpack pack, Item apple, string label)
    {
        var c = Character.localCharacter;
        yield return PackCaseStart(left, pack, label);
        if (!stepOk)
            yield break;
        yield return GiveTo(left, apple);
        if (!stepOk)
            yield break;
        yield return ShoulderGrip(!left);
        yield return UntilPack(
            () => WornCarry(c, !left) && Holding(apple),
            2f,
            label + ": the pack is not carried beside the Apple"
        );
        if (!stepOk)
            yield break;
        yield return MoveTo(!left, () => HandFront(!left), 0.5f);
    }

    /// <summary>The Apple over the pack's slot goes into the pack the other hand carries, which then comes into that
    /// hand.</summary>
    IEnumerator ItemOverPackCase(bool left, Backpack pack, Item apple)
    {
        string label = $"{Side(left)} item over the carried pack's slot";
        var c = Character.localCharacter;
        yield return BothHeldStart(left, pack, apple, label);
        if (!stepOk)
            yield break;
        int slot = BeltPackSlot();
        yield return EnterSlot(left, slot, label);
        if (!stepOk)
            yield break;
        ExpectPositions(label, -1, 0);
        yield return StashAtBelt(left, slot, apple, label);
        if (!stepOk)
            yield break;
        if (!Carrier.Carrying(!left))
            Fail($"{label}: the stash ended the carry: {PackNote()}");
        yield return MoveTo(left, () => ChestFront(), 0.4f);
        yield return UntilPack(
            () => HeldCarry(c, !left),
            2.5f,
            label + ": the pack did not come into the hand that carries it"
        );
    }

    /// <summary>The Apple over a free item slot is put there and the pack stays carried.</summary>
    IEnumerator ItemOverPositionCase(bool left, Backpack pack, Item apple)
    {
        string label = $"{Side(left)} item over a free slot beside a carried pack";
        yield return BothHeldStart(left, pack, apple, label);
        if (!stepOk)
            yield break;
        yield return EnterSlot(left, BeltFar, label);
        if (!stepOk)
            yield break;
        ExpectPackCell(label, CellFill.Out);
        ExpectPositions(label, BeltFar, 0);
        ExpectStowTicks(label, 1);
        if (!stepOk)
            yield break;
        yield return OpenInSlot(left, BeltFar);
        yield return StowedBesidePack(apple, !left, label, "2,1,0");
    }

    IEnumerator StowedBesidePack(Item apple, bool packHand, string label, string order)
    {
        var c = Character.localCharacter;
        yield return UntilPack(
            () => !Holding(apple) && SlotHolds(c, 0, apple.itemID),
            2f,
            label + ": the Apple was not put away"
        );
        if (!stepOk)
            yield break;
        ExpectOrder(label, order);
        if (!Carrier.Carrying(packHand) || !BackFilled(c))
            Fail($"{label}: the pack is no longer carried: {PackNote()}");
    }

    /// <summary>Both at once: the pack over its slot in the main hand, the Apple over a free item slot in the other. Two
    /// greys, and each hand's opening acts for that hand alone.</summary>
    IEnumerator BothActCase(bool left, Backpack pack, Item apple)
    {
        string label = $"{Side(left)} both hands acting";
        yield return PackCaseStart(left, pack, label);
        if (!stepOk)
            yield break;
        yield return GiveTo(!left, apple);
        if (!stepOk)
            yield break;
        yield return TakeAtBelt(left, label);
        if (!stepOk)
            yield break;
        int slot = BeltPackSlot();
        // A free position the other hand reaches: the Apple's own is 0.
        int free = left ? 2 : 1;
        yield return RestInSlot(!left, free, label);
        if (!stepOk)
            yield break;
        yield return RestInSlot(left, slot, label);
        if (!stepOk)
            yield break;
        ExpectPackCell(label, CellFill.Acts);
        ExpectPositions(label, free, 0);
        if (!stepOk)
            yield break;
        yield return ShotAt("vr-672-two-greys-" + Side(left), PositionWorld(NearPosition(left)));
        yield return OpenInSlot(!left, free);
        yield return StowedBesidePack(apple, left, label, left ? "2,1,0" : "1,0,2");
        if (!stepOk)
            yield break;
        yield return MoveTo(!left, () => HandFront(!left), 0.4f);
        // The pack comes into its hand once the other one has been empty for a second.
        yield return UntilPack(
            () => HeldCarry(Character.localCharacter, left),
            2.5f,
            label + ": the pack did not come into its hand"
        );
        if (!stepOk)
            yield break;
        yield return RestInSlot(left, slot, label);
        if (!stepOk)
            yield break;
        ExpectPackCell(label + ", the pack alone", CellFill.Acts);
        yield return OpenInSlot(left, slot);
        yield return ExpectWorn(label);
    }

    // ---------------------------------------------------------------- other packs and settings

    /// <summary>Every kind of pack is taken and worn there; an item goes in where the release's own rule says so
    /// (<see cref="SlotStow"/>), never into a Rocketpack.</summary>
    IEnumerator PackTypeCase(bool left, Item apple, BackpackSlot.BackpackType type)
    {
        string label = $"{Side(left)} {type}";
        var c = Character.localCharacter;
        var inv = BodyInventory.Instance;
        var pack = PackPrefab(type);
        if (pack == null)
        {
            beltPackNotes.Add($"no {type} in the item database");
            yield break;
        }
        yield return PackCaseStart(left, pack, label);
        if (!stepOk)
            yield break;
        int slot = BeltPackSlot();
        yield return TakeAtBelt(left, label);
        if (!stepOk)
            yield break;
        yield return MoveTo(left, () => ChestFront(), 0.4f);
        yield return EnterSlot(left, slot, label);
        if (!stepOk)
            yield break;
        ExpectPackCell(label + " over its slot", CellFill.Acts);
        if (!stepOk)
            yield break;
        yield return OpenInSlot(left, slot);
        yield return ExpectWorn(label);
        if (!stepOk)
            yield break;
        yield return MoveTo(left, () => ChestFront(), 0.4f);
        yield return GiveTo(left, apple);
        if (!stepOk)
            yield break;
        // A draw's short lock would read as a refusal here.
        yield return Wait(0.5f);
        var why = inv.StowRefusal(c, slot);
        beltPackNotes.Add($"{label}: an Apple is {(why == DenyReason.None ? "stashed" : why)}");
        if (type == BackpackSlot.BackpackType.Rocketpack && why == DenyReason.None)
            Fail($"{label}: the slot would stash an item in a Rocketpack");
        if (!stepOk)
            yield break;
        yield return why == DenyReason.None
            ? StashAtBelt(left, slot, apple, label)
            : RefusedAtPack(left, slot, label);
    }

    /// <summary><c>Inventory.PackPanel</c> off: the cell is grey for a free hand, whose grip opens the game's wheel and
    /// whose release closes it; an item is stashed as with the panel on.</summary>
    IEnumerator PanelOffCase(bool left, Backpack pack, Item apple)
    {
        string label = $"{Side(left)} PackPanel off";
        var c = Character.localCharacter;
        yield return PackCaseStart(left, pack, label);
        if (!stepOk)
            yield break;
        packPanelSetting.Value = false;
        yield return Frames(2);
        int slot = BeltPackSlot();
        yield return EnterSlot(left, slot, label);
        if (!stepOk)
            yield break;
        ExpectPackCell(label, CellFill.Acts);
        if (!stepOk)
            yield break;
        yield return GripAtSlot(left, slot);
        yield return UntilPack(
            () => c.data.usingBackpackWheel,
            1.5f,
            label + ": the grip did not open the game's wheel"
        );
        if (!stepOk)
            yield break;
        yield return OpenInSlot(left, slot);
        yield return UntilPack(
            () => !c.data.usingBackpackWheel,
            1.5f,
            label + ": the release did not close the wheel"
        );
        if (!stepOk)
            yield break;
        yield return MoveTo(left, () => ChestFront(), 0.4f);
        yield return GiveTo(left, apple);
        if (!stepOk)
            yield break;
        yield return StashAtBelt(left, slot, apple, label);
        packPanelSetting.Value = true;
    }

    /// <summary><c>Inventory.BackpackOverShoulder</c> off switches the shoulders only.</summary>
    IEnumerator ShoulderOffCase(bool left, Backpack pack)
    {
        overShoulderSetting.Value = false;
        yield return TakeAndWearCase(left, pack, "BackpackOverShoulder off");
        overShoulderSetting.Value = true;
    }

    /// <summary>As vr.451 at an item slot: an Apple right at the hand wins the grip over the pack, and the cell promises
    /// nothing.</summary>
    IEnumerator SlotYieldsCase(bool left, Backpack pack)
    {
        string label = $"{Side(left)} an item at the pack slot";
        yield return PackCaseStart(left, pack, label);
        if (!stepOk)
            yield break;
        int slot = BeltPackSlot();
        // The belt turns with the body as the hand comes: the Apple goes where the slot is once the hand rests in it.
        yield return RestInSlot(left, slot, label);
        if (!stepOk)
            yield break;
        var world = SpawnTestItem(AppleFragment, PositionWorld(slot));
        if (world == null)
            yield break;
        ushort id = world.itemID;
        yield return RestInSlot(left, slot, label);
        if (!stepOk)
            yield break;
        if (!ReferenceEquals(PhysicalInteraction.GripPreview(left), world))
            Fail(
                $"{label}: the Apple at the hand does not glow ({Label(PhysicalInteraction.GripPreview(left))})"
            );
        ExpectPackCell(label, CellFill.None);
        if (!stepOk)
            yield break;
        yield return GripAtSlot(left, slot);
        yield return UntilPack(() => HeldItem() != null, 2f, label + ": the grip took nothing");
        if (stepOk && (HeldItem().itemID != id || Carrier.Active))
            Fail($"{label}: the grip took the {HeldItem().name}, want the Apple: {PackNote()}");
    }
}
