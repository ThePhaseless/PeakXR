using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Interact;
using PeakXR.Inventory;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;
using Zorro.Core;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.671-belt-order</c> (#444): an item let go at any belt position is shown there from then on, swapped with what
/// was there. From the opening hand to the stow the target stays grey with the item's icon (#445). The move is local, so every reorder must leave the game's own hotbar slots as they were and send exactly
/// what putting the item back in its own place sends. A held pack, a key the game refuses, a new run and a hidden belt
/// never leave a changed order behind.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The belt position a lone item is let go at: its own is 0, so 1 stays a gap.</summary>
    const int BeltFar = 2;

    /// <summary>RPC names sent on the player's own views while a list is set, by <see cref="TapeRpc"/>.</summary>
    static List<string> rpcTape;

    readonly List<string> beltOrderNotes = new();

    /// <summary>Frames <see cref="WatchCells"/> read with the hand opening, and those with the key on its way.</summary>
    int cellFrames;
    int cellPending;

    IEnumerator BeltOrderStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var inv = BodyInventory.Instance;
        if (!inv.Valid || !InventoryConfig.Instance.HolsterOnRelease || !SlotGhosts.Showing)
        {
            stepSkip = "body slots, HolsterOnRelease or the slot ghosts off";
            yield break;
        }
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        var bandages = FindItem(SandboxActions.Items, "Bandages");
        var pack = PackPrefab(BackpackSlot.BackpackType.Backpack);
        var run = RunManager.Instance;
        if (
            apple == null
            || bandages == null
            || pack == null
            || run == null
            || !Plugin.Settings.TryGetEntry<float>("Inventory", "SlotHeight", out var height)
            || !Plugin.Settings.TryGetEntry<string>("Inventory", "SlotLayout", out var layout)
            || !Plugin.Settings.TryGetEntry<bool>("Inventory", "SlotGhosts", out var ghosts)
            || !Plugin.Settings.TryGetEntry<bool>("Inventory", "PackPanel", out var panel)
        )
        {
            Fail("needs an Apple, Bandages, a Backpack, a RunManager and the Inventory settings");
            yield break;
        }
        float heightWas = height.Value;
        string layoutWas = layout.Value;
        bool ghostsWas = ghosts.Value,
            panelWas = panel.Value;
        var runWas = run.RunId;
        OnRestore(() =>
        {
            height.Value = heightWas;
            layout.Value = layoutWas;
            ghosts.Value = ghostsWas;
            panel.Value = panelWas;
            if (run != null)
                run.RunId = runWas;
        });
        // The pack cases set a pack down ahead: open ground first, as vr.29.
        if (!ClearHeading(c, rig, out float turn, out string obstacle))
        {
            Fail("no open ground to drop the pack on in any heading: " + obstacle);
            yield break;
        }
        rig.RotateYaw(turn);
        yield return Wait(0.5f);
        beltOrderNotes.Clear();
        try
        {
            foreach (bool left in new[] { true, false })
            {
                yield return FreePositionCase(left, apple);
                if (!stepOk)
                    yield break;
                yield return SwapCase(left, apple, bandages);
                if (!stepOk)
                    yield break;
                yield return OrderKeptCase(left, apple, height, layout);
                if (!stepOk)
                    yield break;
                yield return HotbarStepCase(left, apple);
                if (!stepOk)
                    yield break;
                foreach (bool panelOn in new[] { true, false })
                {
                    panel.Value = panelOn;
                    foreach (bool reordered in new[] { false, true })
                    {
                        yield return PackOverPositionCase(left, apple, pack, panelOn, reordered);
                        if (!stepOk)
                            yield break;
                    }
                }
                panel.Value = panelWas;
                yield return RefusedKeyCase(left, apple);
                if (!stepOk)
                    yield break;
                yield return OrderResetCase(left, apple, run, ghosts);
                if (!stepOk)
                    yield break;
            }
        }
        finally
        {
            Note(string.Join("; ", beltOrderNotes));
        }
    }

    /// <summary>What each belt position shows, as game slots from the left.</summary>
    static string BeltOrderNow()
    {
        var inv = BodyInventory.Instance;
        return $"{inv.Slot(0).GameSlot},{inv.Slot(1).GameSlot},{inv.Slot(2).GameSlot}";
    }

    /// <summary>Fails unless the positions show these game slots, from the left.</summary>
    void ExpectOrder(string label, string want)
    {
        string now = BeltOrderNow();
        if (now != want)
            Fail($"{label}: the belt shows game slots {now}, want {want}");
    }

    /// <summary>The game's own hotbar: prefab and instance data by game slot, for <see cref="ExpectHotbar"/>.</summary>
    static (Item Prefab, ItemInstanceData Data)[] HotbarNow()
    {
        var slots = Character.localCharacter.player.itemSlots;
        var now = new (Item, ItemInstanceData)[slots.Length];
        for (int i = 0; i < now.Length; i++)
            now[i] = (slots[i].prefab, slots[i].data);
        return now;
    }

    /// <summary>Fails unless every game slot still holds the same prefab and the same instance data object.</summary>
    void ExpectHotbar(string label, (Item Prefab, ItemInstanceData Data)[] before)
    {
        var now = HotbarNow();
        for (int i = 0; i < before.Length; i++)
        {
            if (now[i].Prefab == before[i].Prefab && ReferenceEquals(now[i].Data, before[i].Data))
                continue;
            Fail(
                $"{label}: game slot {i} changed from {Name(before[i].Prefab)} to {Name(now[i].Prefab)} (same data {ReferenceEquals(now[i].Data, before[i].Data)})"
            );
            return;
        }
    }

    /// <summary>The hand goes to belt position <paramref name="to"/>, rests there and opens; <paramref name="sample"/>
    /// runs on every frame of the rest and the opening.</summary>
    IEnumerator OpenAtPosition(bool left, int to, string label, Action sample = null)
    {
        var inv = BodyInventory.Instance;
        var origin = VRRig.Instance.Origin;
        yield return MoveTo(left, () => origin.TransformPoint(inv.Anchor(to)), 0.5f);
        if (OverReach(left) is { } far)
        {
            Fail(label + ": " + far);
            yield break;
        }
        for (float start = Now; Now - start < 0.6f; )
        {
            SetHand(left, inv.Anchor(to));
            Script(left).Grip = Mathf.Clamp01((0.6f - (Now - start)) / 0.3f);
            yield return null;
            sample?.Invoke();
        }
        Script(left).Grip = 0f;
    }

    /// <summary>Lets the held item go at position <paramref name="to"/>: it leaves the hand, the belt then shows
    /// <paramref name="want"/> and the game's hotbar is what it was.</summary>
    IEnumerator StowAtPosition(bool left, int to, string want, string label, Action sample = null)
    {
        var before = HotbarNow();
        yield return OpenAtPosition(left, to, label, sample);
        if (!stepOk)
            yield break;
        yield return Until(
            () => HeldItem() == null,
            2f,
            $"{label}: the item stayed in hand at position {to}"
        );
        if (!stepOk)
            yield break;
        ExpectOrder(label, want);
        if (stepOk)
            ExpectHotbar(label, before);
    }

    /// <summary><see cref="StowAtPosition"/> with the cells read at the end of every frame from the opening hand to the
    /// stow (<see cref="WatchCells"/>).</summary>
    IEnumerator WatchedStow(bool left, int to, string want, string label, Action sample = null)
    {
        cellFrames = cellPending = 0;
        var watch = StartCoroutine(WatchCells(left, to, label));
        yield return StowAtPosition(left, to, want, label, sample);
        yield return stowEndOfFrame;
        StopCoroutine(watch);
        beltOrderNotes.Add(
            $"{label}: cells read on {cellFrames} frames, {cellPending} with the key on its way"
        );
        if (stepOk && cellFrames == 0)
            Fail($"{label}: no frame was read between the release and the stow");
    }

    /// <summary>While the hand opens and until the item is put away, the target is grey with the held item's icon and a
    /// white cell shows no other item; on the frame it is put away nothing is white (#445: the cell must not flash
    /// between the release and the stow).</summary>
    IEnumerator WatchCells(bool left, int to, string label)
    {
        var inv = BodyInventory.Instance;
        var icon = HeldItem().UIData.GetIcon();
        string order = BeltOrderNow();
        for (float end = Now + 5f; stepOk && Now < end; )
        {
            yield return stowEndOfFrame;
            if (Script(left).Grip >= 1f)
                continue;
            bool stowed = HeldItem() == null || BeltOrderNow() != order;
            for (int i = 0; i < inv.Count; i++)
                if (SlotGhosts.TileShown(i) && (stowed || SlotGhosts.IconShown(i) != icon))
                    Fail(
                        $"{label}: position {i} is white with the icon {IconNote(i)} {(stowed ? "once the item is put away" : "before the stow")} (frame {cellFrames}, key pending {inv.KeyPending})"
                    );
            if (stowed)
                yield break;
            cellFrames++;
            cellPending += inv.KeyPending ? 1 : 0;
            if (!SlotGhosts.GreyShown(to) || SlotGhosts.IconShown(to) != icon)
                Fail(
                    $"{label}: position {to} is grey {SlotGhosts.GreyShown(to)} with the icon {IconNote(to)} before the stow, want grey with {icon.name} (frame {cellFrames}, key pending {inv.KeyPending})"
                );
        }
    }

    static string IconNote(int i)
    {
        var icon = SlotGhosts.IconShown(i);
        return icon != null ? icon.name : "none";
    }

    /// <summary>A grip at position <paramref name="at"/> draws <paramref name="item"/> into that hand and moves nothing.</summary>
    IEnumerator DrawAtPosition(bool left, int at, Item item, string label)
    {
        var inv = BodyInventory.Instance;
        var origin = VRRig.Instance.Origin;
        string order = BeltOrderNow();
        var before = HotbarNow();
        yield return MoveTo(left, () => origin.TransformPoint(inv.Anchor(at)), 0.3f);
        yield return GripAtSlot(left, at);
        yield return Until(
            () => Holding(item) && LocalHold.ItemInLeftHand == left,
            2f,
            $"{label}: a grip at position {at} did not draw the {item.name} into the {Side(left)} hand"
        );
        if (!stepOk)
            yield break;
        ExpectOrder(label + " draw", order);
        if (stepOk)
            ExpectHotbar(label + " draw", before);
    }

    /// <summary>An Apple let go at the far position, then taken out of the game: the belt is left reordered (2,1,0)
    /// with empty hands and hotbar.</summary>
    IEnumerator ReorderedBelt(bool left, Item apple, string label)
    {
        yield return StowCaseStart(left);
        if (!stepOk)
            yield break;
        yield return GiveTo(left, apple);
        if (!stepOk)
            yield break;
        yield return StowAtPosition(left, BeltFar, "2,1,0", label + " setup");
        if (stepOk)
            EmptyHotbar(Character.localCharacter);
    }

    /// <summary>A free position, a gap left between: the item stays there and comes back from there. The same RPCs go out
    /// as when it is put back in its own place first.</summary>
    IEnumerator FreePositionCase(bool left, Item apple)
    {
        string label = $"{Side(left)} free position";
        yield return StowCaseStart(left);
        if (!stepOk)
            yield break;
        yield return GiveTo(left, apple);
        if (!stepOk)
            yield break;
        var own = new List<string>();
        var moved = new List<string>();
        yield return Taped(StowAtPosition(left, 0, "0,1,2", label + " (own place)"), own);
        if (!stepOk)
            yield break;
        yield return DrawAtPosition(left, 0, apple, label);
        if (!stepOk)
            yield break;
        yield return Taped(WatchedStow(left, BeltFar, "2,1,0", label), moved);
        if (!stepOk)
            yield break;
        string sentOwn = string.Join(",", own),
            sentMoved = string.Join(",", moved);
        beltOrderNotes.Add($"{label}: own place sent [{sentOwn}], another sent [{sentMoved}]");
        if (!own.Contains("EquipSlotRpc"))
            Fail($"{label}: the tape has no EquipSlotRpc, so it proves nothing: [{sentOwn}]");
        else if (sentOwn != sentMoved)
            Fail($"{label}: a move sent [{sentMoved}], the own place sent [{sentOwn}]");
        else if (moved.Contains("SyncInventoryRPC") || moved.Contains("RPCRemoveItemFromSlot"))
            Fail($"{label}: a move wrote the inventory: [{sentMoved}]");
        if (!stepOk)
            yield break;
        yield return ShotAt("vr-671-gap-" + Side(left), PositionWorld(1));
        yield return DrawAtPosition(left, BeltFar, apple, label);
    }

    static Vector3 PositionWorld(int at) =>
        VRRig.Instance.Origin.TransformPoint(BodyInventory.Instance.Anchor(at));

    /// <summary>A taken position: the two swap places, and each comes out of its new one.</summary>
    IEnumerator SwapCase(bool left, Item apple, Item bandages)
    {
        var c = Character.localCharacter;
        string label = $"{Side(left)} swap";
        yield return StowCaseStart(left);
        if (!stepOk)
            yield break;
        c.player.AddItem(bandages.itemID, null, out _);
        yield return GiveTo(left, apple);
        if (!stepOk)
            yield break;
        if (HeldBodySlot(c) != 1)
        {
            Fail($"{label}: the Apple is not in position 1 beside the Bandages");
            yield break;
        }
        yield return WatchedStow(left, 0, "1,0,2", label);
        if (!stepOk)
            yield break;
        yield return ShotAt("vr-671-swap-" + Side(left), PositionWorld(1));
        yield return DrawAtPosition(left, 0, apple, label);
        if (!stepOk)
            yield break;
        // A drawn item goes back only after the hand has left its place once.
        yield return MoveTo(left, () => ChestFront(), 0.4f);
        yield return StowAtPosition(left, 0, "1,0,2", label + " (back in its new place)");
        if (!stepOk)
            yield break;
        yield return DrawAtPosition(left, 1, bandages, label);
        if (!stepOk)
            yield break;
        yield return MoveTo(left, () => ChestFront(), 0.4f);
        yield return HeldKeySwap(left, label + " (key held back)");
    }

    /// <summary>The Bandages swap back to position 0 while a put-away still landing (<see cref="PutAwayGuard"/>) holds the
    /// key for a few frames: the cells wait with it.</summary>
    IEnumerator HeldKeySwap(bool left, string label)
    {
        var inv = BodyInventory.Instance;
        if (
            AccessTools.Field(typeof(PutAwayGuard), "Window")?.GetValue(null)
            is not PutAwayWindow window
        )
        {
            Fail(label + ": PutAwayGuard has no Window");
            yield break;
        }
        int pending = 0;
        void Hold()
        {
            pending += inv.KeyPending ? 1 : 0;
            if (pending < 4)
                window.Begin(Time.realtimeSinceStartup, PutAwayWindow.NoSlot);
            else
                window.Landed(PutAwayWindow.NoSlot);
        }
        try
        {
            yield return WatchedStow(left, 0, "0,1,2", label, Hold);
        }
        finally
        {
            window.Landed(PutAwayWindow.NoSlot);
        }
        if (stepOk && (pending < 2 || cellPending < 2))
            Fail(
                $"{label}: the key was held back for {pending} frames ({cellPending} read), so nothing was proven"
            );
    }

    /// <summary>The order outlives a moved slider, another layout and back, and a drop and pickup of the item.</summary>
    IEnumerator OrderKeptCase(
        bool left,
        Item apple,
        ConfigEntry<float> height,
        ConfigEntry<string> layout
    )
    {
        var c = Character.localCharacter;
        string label = $"{Side(left)} order kept";
        yield return ReorderedBelt(left, apple, label);
        if (!stepOk)
            yield break;
        float heightWas = height.Value;
        string layoutWas = layout.Value;
        height.Value = heightWas + (heightWas > 0f ? -0.03f : 0.03f);
        // The anchors rebuild at the next Tick (InventoryConfig.Revision).
        yield return Frames(2);
        ExpectOrder(label + ", another SlotHeight", "2,1,0");
        height.Value = heightWas;
        layout.Value =
            layoutWas == BodySlotLayout.Chest ? BodySlotLayout.Belt : BodySlotLayout.Chest;
        yield return Frames(2);
        if (stepOk)
            ExpectOrder(label + ", the other layout", "2,1,0");
        layout.Value = layoutWas;
        yield return Frames(2);
        if (stepOk)
            ExpectOrder(label + ", the layout back", "2,1,0");
        if (!stepOk)
            yield break;
        yield return GiveTo(left, apple);
        if (!stepOk)
            yield break;
        yield return DropHeld();
        if (!stepOk)
            yield break;
        Script(left).Grip = 0f;
        yield return GiveTo(left, apple);
        if (!stepOk)
            yield break;
        ExpectOrder(label + ", a drop and a pickup", "2,1,0");
        // The game's first empty slot is 0, which the far position shows.
        if (stepOk && HeldBodySlot(c) != BeltFar)
            Fail($"{label}: the picked up Apple is not shown at position {BeltFar}");
    }

    /// <summary>Hotbar next and previous (the main hand's stick) walk a reordered belt from left to right and back, the
    /// pack's key between the ends.</summary>
    IEnumerator HotbarStepCase(bool left, Item apple)
    {
        var c = Character.localCharacter;
        string label = $"{Side(left)} hotbar steps";
        yield return StowCaseStart(left);
        if (!stepOk)
            yield break;
        yield return GiveTo(left, apple);
        if (!stepOk)
            yield break;
        yield return StowAtPosition(left, BeltFar, "2,1,0", label);
        if (!stepOk)
            yield break;
        // From the Apple's slot 0, last selected, at the right end.
        var walk = new (bool Next, byte Want)[]
        {
            (true, 3),
            (true, 2),
            (true, 1),
            (true, 0),
            (false, 1),
            (false, 2),
            (false, 3),
            (false, 0),
        };
        bool hand = VRInput.LeftHanded;
        foreach (var (next, want) in walk)
        {
            var from = c.refs.items.lastSelectedSlot;
            Script(hand).Stick = new Vector2(0f, next ? 1f : -1f);
            yield return WaitFor(() => !from.Equals(c.refs.items.lastSelectedSlot), 1f);
            Script(hand).Stick = Vector2.zero;
            var got = c.refs.items.currentSelectedSlot;
            if (got.IsNone || got.Value != want)
            {
                Fail(
                    $"{label}: {(next ? "next" : "previous")} from game slot {from.Value} selected {(got.IsSome ? got.Value : -1)}, want {want} (belt {BeltOrderNow()})"
                );
                yield break;
            }
            // Past the game's longest switch cooldown, 0.25 s (CharacterItems.cs:72-84).
            yield return Wait(0.35f);
        }
        ExpectOrder(label, "2,1,0");
    }

    /// <summary>A pack in the hand let go over an item position goes on the back and moves nothing: off the ground with
    /// the panel on (<see cref="PackHold"/>'s carry), selected and gripped again with it off (no carry runs).</summary>
    IEnumerator PackOverPositionCase(
        bool left,
        Item apple,
        Backpack prefab,
        bool panelOn,
        bool reordered
    )
    {
        var c = Character.localCharacter;
        string label =
            $"{Side(left)} pack over a position (panel {(panelOn ? "on" : "off")}, {(reordered ? "reordered" : "the game's order")})";
        string order = reordered ? "2,1,0" : "0,1,2";
        ClearGroundPacks();
        yield return reordered ? ReorderedBelt(left, apple, label) : StowCaseStart(left);
        if (!stepOk)
            yield break;
        if (panelOn)
        {
            yield return ClearBack();
            Backpack ground = null;
            yield return SettledPack(prefab, PropSetOut, p => ground = p);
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
            yield return WearNew(prefab);
            if (!stepOk)
                yield break;
            PhysicalInteraction.ExpectItemIn(left);
            c.refs.items.EquipSlot(Optionable<byte>.Some(3));
            yield return UntilPack(
                () => HeldItem() is Backpack && LocalHold.ItemInLeftHand == left,
                3f,
                label + ": the selected pack is not in that hand"
            );
            if (!stepOk)
                yield break;
            yield return Wait(0.3f);
            yield return GripTo(left, 1f, 0.1f);
        }
        if (!stepOk)
            yield break;
        ExpectOrder(label + " before", order);
        if (!stepOk)
            yield break;
        yield return OpenAtPosition(left, 0, label);
        if (!stepOk)
            yield break;
        yield return UntilPack(
            () => HeldItem() == null && !PackInHand(c) && BackFilled(c),
            2f,
            label + ": the pack did not go on the back"
        );
        if (!stepOk)
            yield break;
        yield return Wait(0.3f);
        ExpectOrder(label, order);
        if (stepOk && (!BackFilled(c) || PackInHand(c)))
            Fail($"{label}: the pack did not stay on the back: {PackNote()}");
        foreach (var b in FindObjectsByType<Backpack>(FindObjectsSortMode.None))
        {
            if (
                stepOk
                && b.itemState == ItemState.Ground
                && !itemsBefore.Contains(b.GetInstanceID())
            )
                Fail(
                    $"{label}: a pack was dropped: {GroundPacksNote(VRRig.Instance.Head.position)}"
                );
        }
        yield return ClearBack();
    }

    /// <summary>The game never takes the key (its <c>DoSwitching</c> skipped from just before the release): the item stays
    /// in hand and nothing moves.</summary>
    IEnumerator RefusedKeyCase(bool left, Item apple)
    {
        var inv = BodyInventory.Instance;
        string label = $"{Side(left)} refused key";
        yield return StowCaseStart(left);
        if (!stepOk)
            yield break;
        yield return GiveTo(left, apple);
        if (!stepOk)
            yield break;
        var before = HotbarNow();
        int pending = 0;
        void Sample() => pending += inv.KeyPending ? 1 : 0;
        // CharacterItems.DoSwitching (CharacterItems.cs:724, private).
        var harmony = new Harmony(MyPluginInfo.PLUGIN_GUID + ".selftest.switching");
        try
        {
            harmony.Patch(
                GameMember.Method(typeof(CharacterItems), "DoSwitching"),
                prefix: new HarmonyMethod(
                    typeof(SelfTestRunner).GetMethod(
                        nameof(SkipSwitching),
                        BindingFlags.Static | BindingFlags.NonPublic
                    )
                )
            );
            yield return OpenAtPosition(left, BeltFar, label, Sample);
            // The key times out two frames after the release.
            for (float end = Now + 1f; stepOk && Now < end && (pending == 0 || inv.KeyPending); )
            {
                yield return null;
                Sample();
            }
        }
        finally
        {
            harmony.UnpatchSelf();
        }
        if (!stepOk)
            yield break;
        yield return Wait(0.3f);
        beltOrderNotes.Add($"{label}: the key waited {pending} frames");
        if (pending < 2)
            Fail($"{label}: the key was pending for {pending} frames, so no refusal was met");
        else if (inv.KeyPending)
            Fail($"{label}: the key is still pending");
        else if (!Holding(apple))
            Fail($"{label}: the Apple left the hand");
        if (stepOk)
            ExpectOrder(label, "0,1,2");
        if (stepOk)
            ExpectHotbar(label, before);
    }

    /// <summary>A new run's id and a hidden belt each bring the game's order back; with the belt hidden a release goes to
    /// the item's own slot.</summary>
    IEnumerator OrderResetCase(bool left, Item apple, RunManager run, ConfigEntry<bool> ghosts)
    {
        var c = Character.localCharacter;
        string label = $"{Side(left)} order reset";
        yield return ReorderedBelt(left, apple, label);
        if (!stepOk)
            yield break;
        var runWas = run.RunId;
        run.RunId = Guid.NewGuid();
        yield return Frames(2);
        ExpectOrder(label + ", a new RunId", "0,1,2");
        run.RunId = runWas;
        if (!stepOk)
            yield break;
        yield return ReorderedBelt(left, apple, label);
        if (!stepOk)
            yield break;
        ghosts.Value = false;
        yield return Frames(2);
        ExpectOrder(label + ", SlotGhosts off", "0,1,2");
        if (!stepOk)
            yield break;
        yield return GiveTo(left, apple);
        if (!stepOk)
            yield break;
        yield return StowAtPosition(left, BeltFar, "0,1,2", label + ", SlotGhosts off");
        ghosts.Value = true;
        yield return Frames(2);
        if (stepOk && !SlotHolds(c, 0, apple.itemID))
            Fail($"{label}: with SlotGhosts off the Apple did not go back to its own slot");
    }

    /// <summary>Runs <paramref name="body"/> and 0.3 s more with every RPC sent on the player's own views written to
    /// <paramref name="tape"/>.</summary>
    IEnumerator Taped(IEnumerator body, List<string> tape)
    {
        // The one method both PhotonView.RPC overloads end in: they are short enough for Mono to inline, which a
        // patch on them would miss.
        var send = AccessTools.Method(
            typeof(PhotonNetwork),
            "RPC",
            new[]
            {
                typeof(PhotonView),
                typeof(string),
                typeof(RpcTarget),
                typeof(Photon.Realtime.Player),
                typeof(bool),
                typeof(object[]),
            }
        );
        if (send == null)
        {
            Fail("no PhotonNetwork.RPC to tape");
            yield break;
        }
        var harmony = new Harmony(MyPluginInfo.PLUGIN_GUID + ".selftest.rpctape");
        try
        {
            harmony.Patch(
                send,
                prefix: new HarmonyMethod(
                    typeof(SelfTestRunner).GetMethod(
                        nameof(TapeRpc),
                        BindingFlags.Static | BindingFlags.NonPublic
                    )
                )
            );
            rpcTape = tape;
            yield return body;
            yield return Wait(0.3f);
        }
        finally
        {
            rpcTape = null;
            harmony.UnpatchSelf();
        }
    }

    /// <summary>Harmony prefix on PhotonNetwork.RPC for <see cref="Taped"/>. Left out: the status and achievement syncs,
    /// which go out on their own clock (CharacterAfflictions.cs:1107, Player.cs:86).</summary>
    static void TapeRpc(PhotonView view, string methodName)
    {
        var c = Character.localCharacter;
        if (
            rpcTape != null
            && c != null
            && (view == c.photonView || (c.player != null && view == c.player.photonView))
            && methodName is not ("SyncStatusesRPC" or "UpdateAchievementProgress")
        )
            rpcTape.Add(methodName);
    }

    /// <summary>Harmony prefix on CharacterItems.DoSwitching for <see cref="RefusedKeyCase"/>.</summary>
    static bool SkipSwitching() => false;
}
