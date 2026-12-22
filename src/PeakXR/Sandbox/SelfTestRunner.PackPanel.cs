using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Interact.Physical;
using PeakXR.Inventory;
using PeakXR.VR;
using UnityEngine;
using Zorro.Core;
using Object = UnityEngine.Object;

namespace PeakXR.Sandbox;

/// <summary>
/// The pack carry and the backpack wheels in the world (#257), in each hand: a ground pack gripped comes into that hand (Held: slot 3
/// selected, the game's held pack), a grip over the shoulder takes your own pack off, and letting go behind the back
/// puts it on (hotbar 4) or elsewhere drops it. Beside an item in the other hand the pack stays worn and a stand-in is
/// drawn at the hand (Worn). Every pack in a hand shows its wheel, a copy of the game's own; a hand's laser on a slice
/// takes with a grip and puts with a slow release (<see cref="Inventory.PackPanel"/>, <see cref="Inventory.PackHold"/>). Steps vr.29, vr.32 and
/// vr.588-vr.591, vr.594, vr.594b; vr.284 is in SelfTestRunner.Packs.cs and the two-client ones in SelfTestRunner.MpTest.cs.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The local stand-in's object (<see cref="PackStandIn"/>, named by PackHold).</summary>
    const string StandInName = "PeakXR_PackStandIn";

    /// <summary>vr.594: the drawn fist this near the pack's top strap (m), capped or not: the strap hangs
    /// <c>PackStrap.StrapDrop</c> (0.03 m) under the fist and a capped lift only closes that. And the Held pose and the
    /// Worn stand-in this near each other for the same controller pose (m, degrees).</summary>
    const float FistOnStrap = 0.03f;

    const float StrapPoseGap = 0.02f;
    const float StrapPoseTurn = 5f;

    /// <summary>vr.594: the held pack's place may read this far in the ground (m) and still count as clear of it: the
    /// lift and the check probe the same collider boxes, a few frames apart.</summary>
    const float StrapInGround = 0.02f;

    /// <summary>vr.594, capped: the Worn stand-in is laid over by the same solve as the Held pack (Core
    /// <c>PackStrap.OutOfGround</c>) and is judged by what the player sees as well as against the Held pack. Its strap
    /// may read this much over the drawn fist (m; the drawn hand bone against the solve's), and its lowest corner
    /// this far over the ground (m) and still rest on it.</summary>
    const float StrapOverFist = 0.01f;

    const float StandInRestGap = 0.03f;

    static PackHold Carrier => PackHold.Instance;
    static Inventory.PackPanel Panels => Inventory.PackPanel.Instance;

    /// <summary>What the carry and the panels read now, for a failure note.</summary>
    static string PackNote()
    {
        var c = Character.localCharacter;
        if (c == null || c.player == null)
            return "no character";
        var held = HeldItem();
        static string Hand(bool left) =>
            F(
                $"{(left ? "L" : "R")} panel {Panels.HandPanel(left)} row {Panels.HandRow(left)} {Panels.HandAct(left)}/{Panels.HandVerdict(left)} grip {PhysicalInteraction.HandAction(left)}"
            );
        var pointedPack = Panels.PointedPack;
        return F(
            $"carry {Carrier.CarryHand}, last act {Carrier.LastAct}, refusal {Carrier.LastRefusal}, presses {Carrier.Presses}, slot 3 selected {PackInHand(c)}, back {(c.player.backpackSlot.IsEmpty() ? "empty" : c.player.backpackSlot.prefab.name)}, held {(held != null ? held.name : "nothing")} in {(LocalHold.ItemInLeftHand ? "L" : "R")}{HeldToHands(held)}, packHand {LocalHold.PackHand}; carried panel {Panels.Panel(Inventory.PackPanel.CarriedPanel).Open}, pointed {Panels.Panel(Inventory.PackPanel.PointedPanel).Open} ({(pointedPack != null ? pointedPack.name + " #" + pointedPack.GetInstanceID() : "none")}, point hand {Panels.PointHand}); {Hand(true)}; {Hand(false)}; queued take {Panels.TakeQueued}, panel refusal {Panels.LastRefusal}, last put {Panels.LastPut}; last {PhysicalInteraction.LastGripNote}"
        );
    }

    /// <summary>Where the held item is against the hands (#253: a grip that joined it as a second hand).</summary>
    static string HeldToHands(Item held)
    {
        var rig = VRRig.Instance;
        if (held == null || rig == null || rig.LeftHand == null || rig.RightHand == null)
            return "";
        var at = held.Center();
        return F(
            $" ({Vector3.Distance(at, rig.LeftHand.position):0.00} m from L, {Vector3.Distance(at, rig.RightHand.position):0.00} m from R, hands {Vector3.Distance(rig.LeftHand.position, rig.RightHand.position):0.00} m apart)"
        );
    }

    /// <summary><see cref="Until"/> whose failure carries <see cref="PackNote"/> as it was at the timeout.</summary>
    IEnumerator UntilPack(Func<bool> condition, float seconds, string what)
    {
        float end = Now + seconds;
        while (!condition())
        {
            if (Now > end)
            {
                Fail(what + ": " + PackNote());
                yield break;
            }
            yield return null;
        }
    }

    static bool BackFilled(Character c) => c.player != null && !c.player.backpackSlot.IsEmpty();

    /// <summary>A Held carry in <paramref name="left"/>: slot 3 selected, the pack the held item in that hand.</summary>
    static bool HeldCarry(Character c, bool left) =>
        Carrier.Carrying(left)
        && PackInHand(c)
        && c.data.currentItem is Backpack
        && LocalHold.ItemInLeftHand == left;

    /// <summary>A Worn carry in <paramref name="left"/>: the pack on the back, drawn at that hand.</summary>
    static bool WornCarry(Character c, bool left) =>
        Carrier.Carrying(left) && !PackInHand(c) && BackFilled(c);

    /// <summary>The last pack of <paramref name="type"/> in the item database, or null.</summary>
    static Backpack PackPrefab(BackpackSlot.BackpackType type)
    {
        Backpack found = null;
        foreach (var it in SandboxActions.Items)
        {
            if (it is Backpack b && b.backpackType == type)
                found = b;
        }
        return found;
    }

    /// <summary>The first body slot of the back (game slot 3): always the left shoulder, whichever hand asks; -1 without
    /// body slots. For a hand's own side <see cref="ShoulderSlot"/>.</summary>
    static int PackBodySlot()
    {
        var inv = BodyInventory.Instance;
        for (int i = 0; inv.Valid && i < inv.Count; i++)
        {
            if (inv.Slot(i).GameSlot == 3)
                return i;
        }
        return -1;
    }

    /// <summary>The shoulder anchor on that side, or -1 without body slots.</summary>
    static int ShoulderSlot(bool left)
    {
        var inv = BodyInventory.Instance;
        for (int i = 0; inv.Valid && i < inv.Count; i++)
        {
            if (inv.Slot(i).Back && inv.Slot(i).Offset.X < 0f == left)
                return i;
        }
        return -1;
    }

    /// <summary>The shoulder pack anchor in world (behind the shoulder), where a grip takes the pack off and a
    /// release puts it on.</summary>
    static Vector3 ShoulderWorld() =>
        VRRig.Instance.Origin.TransformPoint(BodyInventory.Instance.Anchor(PackBodySlot()));

    /// <summary>Half a metre ahead of the eye at chest height, in world: away from the back, a drop's place.</summary>
    static Vector3 ChestFront(float outward = 0.5f)
    {
        HeadFrame(out var head, out var forward, out _);
        return VRRig.Instance.Origin.TransformPoint(head + forward * outward + Vector3.down * 0.4f);
    }

    static float Weight(Character c) =>
        c.refs.afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Weight);

    /// <summary>The worn (or carried) pack's pockets.</summary>
    static BackpackData WornData(Character c) =>
        BackpackReference.GetFromEquippedBackpack(c).GetData();

    /// <summary>The pocket holding an item <paramref name="id"/>, or -1.</summary>
    static int PocketOf(BackpackData data, ushort id)
    {
        if (data == null)
            return -1;
        for (int i = 0; i < data.itemSlots.Length; i++)
        {
            var s = data.itemSlots[i];
            if (s != null && !s.IsEmpty() && s.prefab.itemID == id)
                return i;
        }
        return -1;
    }

    /// <summary>The first empty pocket of the pack's first <paramref name="count"/> other than
    /// <paramref name="not"/>, or -1.</summary>
    static int EmptyPocket(BackpackData data, int count, int not = -1)
    {
        for (int i = 0; data != null && i < Mathf.Min(count, data.itemSlots.Length); i++)
        {
            if (i != not && data.itemSlots[i] != null && data.itemSlots[i].IsEmpty())
                return i;
        }
        return -1;
    }

    /// <summary>Every Backpack in the scene with its state and distance from <paramref name="near"/> (flat, and up),
    /// for a drop that landed nowhere near: whether it spawned far off, fell through, or never spawned.</summary>
    static string GroundPacksNote(Vector3 near)
    {
        var parts = new List<string>();
        foreach (var b in Object.FindObjectsByType<Backpack>(FindObjectsSortMode.None))
        {
            if (b == null)
                continue;
            var at = b.Center();
            parts.Add(
                F(
                    $"{b.name} #{b.GetInstanceID()} {b.itemState} {FlatDistance(at, near):0.00} m flat, {at.y - near.y:0.00} m up"
                )
            );
        }
        return parts.Count == 0 ? "no Backpack in the scene" : string.Join(", ", parts);
    }

    /// <summary>The ground pack nearest <paramref name="near"/> within <paramref name="within"/> m, or null.</summary>
    static Backpack GroundPackNear(Vector3 near, float within)
    {
        Backpack best = null;
        float bestD = within;
        foreach (var b in Object.FindObjectsByType<Backpack>(FindObjectsSortMode.None))
        {
            if (b == null || b.itemState != ItemState.Ground)
                continue;
            float d = FlatDistance(b.Center(), near);
            if (d <= bestD)
            {
                bestD = d;
                best = b;
            }
        }
        return best;
    }

    /// <summary>Ends any carry and takes the pack off (a slot-3 pack put away first), then opens both scripted hands:
    /// the next part starts with the back empty and every grip ready for a fresh press. <c>Player.EmptySlot</c>,
    /// Player.cs:216.</summary>
    IEnumerator ClearBack()
    {
        var c = Character.localCharacter;
        if (c == null || c.player == null)
            yield break;
        if (PackInHand(c))
        {
            c.refs.items.EquipSlot(Optionable<byte>.None);
            yield return Wait(0.3f);
        }
        Carrier.End();
        if (BackFilled(c))
            c.player.EmptySlot(Optionable<byte>.Some(3));
        yield return Wait(0.3f);
        yield return OpenHands();
    }

    /// <summary>Both scripted grips open (a grip left closed by an earlier part gives the next close no press).</summary>
    IEnumerator OpenHands()
    {
        if (Script(true).Grip <= 0f && Script(false).Grip <= 0f)
            yield break;
        Script(true).Grip = 0f;
        Script(false).Grip = 0f;
        yield return Wait(0.3f);
    }

    /// <summary>This scripted grip open first, so its next close is a press.</summary>
    IEnumerator OpenFirst(bool left)
    {
        if (Script(left).Grip <= 0f)
            yield break;
        Script(left).Grip = 0f;
        yield return Wait(0.3f);
    }

    /// <summary>Every pack this step left on the ground removed (a pass starts with none lying near): those not there
    /// when the step began (<see cref="SnapshotItems"/> in the hand setup).</summary>
    void ClearGroundPacks() => ClearGround<Backpack>();

    /// <summary>Every <typeparamref name="T"/> this step left on the ground removed, as <see cref="ClearGroundPacks"/>.</summary>
    void ClearGround<T>()
        where T : Item
    {
        foreach (var b in Object.FindObjectsByType<T>(FindObjectsSortMode.None))
        {
            if (
                b == null
                || b.itemState != ItemState.Ground
                || itemsBefore.Contains(b.GetInstanceID())
            )
                continue;
            var view = b.GetComponent<Photon.Pun.PhotonView>();
            if (view != null && (view.IsMine || Photon.Pun.PhotonNetwork.IsMasterClient))
                Photon.Pun.PhotonNetwork.Destroy(b.gameObject);
        }
    }

    /// <summary>The carrying hand in front of the chest on its own side, in world: where a player holds a pack while
    /// the other hand points at its panel.</summary>
    static Vector3 HandFront(bool left)
    {
        HeadFrame(out var head, out var forward, out var right);
        var side = left ? -right : right;
        return VRRig.Instance.Origin.TransformPoint(
            head + forward * 0.35f + side * 0.2f + Vector3.down * 0.35f
        );
    }

    /// <summary>Spawns <paramref name="prefab"/> <paramref name="outward"/> m ahead on the ground, or fails.</summary>
    Backpack SpawnPack(Backpack prefab, float outward)
    {
        if (!SandboxActions.SpawnItemAt(prefab, GroundAhead(outward)))
        {
            Fail(SandboxActions.LastMessage);
            return null;
        }
        spawned.Add(SandboxActions.LastSpawned);
        var pack = SandboxActions.LastSpawned.GetComponent<Backpack>();
        if (pack == null)
            Fail("the spawned pack has no Backpack");
        return pack;
    }

    /// <summary>
    /// vr.590's Worn wall part: how much farther out than <see cref="ToWall"/>'s 0.6 m the body stands. At the stand
    /// the eye read 0.18-0.43 m from the face (0.43 where the body came to rest 0.18 m behind the stand, cause not
    /// traced) and a resting hand sits 0.41 m ahead of the eye, inside the wall, where the close on the given Apple is a
    /// climb by design (a holding hand climbs on a confirmed hold, <c>GripIntent.OnPress</c>). 0.55 m more puts that
    /// hand 0.32-0.57 m out, past <see cref="GiveClear"/>, and keeps <see cref="WornHoldUp"/>'s grip in reach (#276).
    /// </summary>
    const float WornBack = 0.55f;

    /// <summary>The least distance (m, along the wall's normal) from the face to vr.590's resting give hand. The grip's
    /// hold probe reaches ClimbRadius 0.1 m plus 0.21 m of allowance along the eye-to-hand ray, which tilts down from
    /// the rest pose: a hand 0.22 m out read Approach, one inside the face Grab (#276).</summary>
    const float GiveClear = 0.3f;

    /// <summary>The Worn part's wall hold this far above the body centre (m), about at eye height (the eye is 0.54 m
    /// up): from <see cref="WornBack"/>'s eye 0.73-0.98 m out, the hold reads 0.69-0.94 m from the eye, inside a
    /// player's 1 m reach (<see cref="MaxHandFromEye"/>).</summary>
    const float WornHoldUp = 0.5f;

    /// <summary>A fresh <paramref name="prefab"/> on the back by the script (<c>Backpack.Wear</c>, Backpack.cs:51),
    /// no carry running.</summary>
    IEnumerator WearNew(Backpack prefab)
    {
        yield return ClearBack();
        var pack = SpawnPack(prefab, PropSetOut);
        if (pack == null)
            yield break;
        yield return Wait(0.4f);
        pack.Wear(Character.localCharacter);
        yield return UntilPack(
            () => BackFilled(Character.localCharacter),
            3f,
            prefab.name + " was not worn"
        );
        yield return Wait(0.3f);
    }

    /// <summary>An item given into <paramref name="left"/> and gripped there (during a carry the arrival hand is the
    /// other one whatever is asked, so ask for the free hand).</summary>
    IEnumerator GiveTo(bool left, Item prefab)
    {
        if (!SandboxActions.GiveItem(prefab, left))
        {
            Fail(SandboxActions.LastMessage);
            yield break;
        }
        yield return UntilPack(
            () => Holding(prefab) && LocalHold.ItemInLeftHand == left,
            5f,
            $"{prefab.name} not in the {Side(left)} hand"
        );
        if (!stepOk)
            yield break;
        yield return null;
        spawned.Add(HeldItem().gameObject);
        yield return GripTo(left, 1f, 0.1f);
    }

    /// <summary>The free hand grips over the shoulder: the carry starts in it (Held when the other hand is empty).</summary>
    IEnumerator ShoulderGrip(bool left)
    {
        if (PackBodySlot() < 0)
        {
            Fail("no body slot for the backpack");
            yield break;
        }
        yield return OpenFirst(left);
        yield return MoveTo(left, ShoulderWorld, 0.5f);
        yield return GripTo(left, 1f, 0.1f);
        yield return UntilPack(
            () => Carrier.Carrying(left),
            2f,
            $"the {Side(left)} grip over the shoulder did not take the pack"
        );
    }

    /// <summary>Where a hand grips <paramref name="pack"/> as a player would: the point of its colliders nearest the
    /// eye (their surface, <see cref="SurfacePoint"/>), 2 cm in toward its centre. A dropped pack lay 1.12 m out (vr.29,
    /// after8): its centre was past a player's 1.0 m reach while its near side was not. A box corner was in the air
    /// beside a turned pack and the grip fell back to the interact (vr.591, after9).</summary>
    static Vector3 NearSide(Item pack)
    {
        var eye = VRRig.Instance.Head.position;
        var centre = pack.Center();
        var best = centre;
        float nearest = float.MaxValue;
        foreach (var col in pack.GetComponentsInChildren<Collider>())
        {
            if (!col.enabled || col.isTrigger)
                continue;
            var p = SurfacePoint(col, eye);
            float d = Vector3.Distance(p, eye);
            if (d < nearest)
            {
                nearest = d;
                best = p;
            }
        }
        return Vector3.MoveTowards(best, centre, 0.02f);
    }

    /// <summary>
    /// A pack spawned on the ground for a hand to reach (<paramref name="outward"/> m ahead): once it has settled it
    /// must lie within a player's reach and the pointed panel's 2 m. On a slope it rolled 2 m off in 0.8 s and the
    /// panel never opened for the hand pointed at it (vr.590, after8, the scripted grip 1.97 m from the eye), so it is
    /// put back where it was spawned, stilled, up to twice. Null after a setup failure.
    /// </summary>
    IEnumerator SettledPack(Backpack prefab, float outward, Action<Backpack> got)
    {
        var pack = SpawnPack(prefab, outward);
        got(null);
        if (pack == null)
            yield break;
        var spot = pack.transform.position;
        for (int tries = 0; ; tries++)
        {
            yield return Wait(0.8f);
            if (pack == null)
            {
                Fail("the spawned ground pack is gone");
                yield break;
            }
            float off = FlatDistance(pack.Center(), VRRig.Instance.Head.position);
            if (off <= MaxHandFromEye * 0.9f)
            {
                got(pack);
                yield break;
            }
            if (tries == 2)
            {
                SetupFailed(
                    F(
                        $"the ground pack spawned {outward:0.00} m ahead rolled to {off:0.00} m (flat) from the eye, three times"
                    )
                );
                yield break;
            }
            pack.rig.linearVelocity = Vector3.zero;
            pack.rig.angularVelocity = Vector3.zero;
            pack.rig.position = spot;
            pack.transform.position = spot;
        }
    }

    /// <summary>What <see cref="KeepInReach"/> moved this step, for its note.</summary>
    readonly List<string> reachMoves = new();

    /// <summary>
    /// <paramref name="pack"/> left on the ground within a player's reach of the eye for the <paramref name="left"/>
    /// hand (its near side, <see cref="NearSide"/>, within 0.9 m flat): one knocked or rolled further is put back
    /// 0.55 m out at 45 degrees toward that hand's side, off the step's other props ahead, and stilled, up to twice.
    /// </summary>
    IEnumerator KeepInReach(Item pack, bool left)
    {
        for (int tries = 0; ; tries++)
        {
            if (pack == null)
            {
                Fail("the ground pack is gone");
                yield break;
            }
            var eye = VRRig.Instance.Head.position;
            float off = FlatDistance(NearSide(pack), eye);
            if (off <= MaxHandFromEye * 0.9f)
                yield break;
            if (tries == 2)
            {
                SetupFailed(
                    F($"the {pack.name} on the ground stayed {off:0.00} m (flat) from the eye")
                );
                yield break;
            }
            // Noted every time: a drop that starts kicking the pack away stays visible though the step passes.
            reachMoves.Add(F($"{pack.name} put back from {off:0.00} m out"));
            var ahead =
                Quaternion.Euler(0f, left ? -45f : 45f, 0f) * Flat(VRRig.Instance.Head.forward);
            var spot = eye + (ahead * PropSetOut);
            spot.y = TrackedFloorY() + 0.15f;
            pack.rig.linearVelocity = Vector3.zero;
            pack.rig.angularVelocity = Vector3.zero;
            pack.rig.position = spot;
            pack.transform.position = spot;
            yield return Wait(0.8f);
        }
    }

    /// <summary>The hand moves to <paramref name="at"/>, stops (no throw) and opens slowly.</summary>
    IEnumerator SlowOpenAt(bool left, Func<Vector3> at)
    {
        yield return MoveTo(left, at, 0.5f);
        yield return Wait(0.3f);
        yield return GripTo(left, 0f, 0.4f);
        yield return Wait(0.2f);
    }

    /// <summary>A ground pack gripped by <paramref name="left"/> (the game's pickup into the back slot), on its side
    /// nearest the eye (<see cref="NearSide"/>), or farther in when the hand glows on another target there: waits for the slot and stands up again with the grip still
    /// closed.</summary>
    IEnumerator GroundGrip(bool left, Item pack)
    {
        yield return OpenFirst(left);
        var at = NearSide(pack);
        yield return ReachDown(left, () => pack != null ? at = NearSide(pack) : at, 0.6f);
        if (OverReach(left) is { } far)
        {
            Fail(far);
            yield break;
        }
        // With another pack lying against this one the hand can glow on that one: a player moves the hand on until this
        // one glows, and at its middle it must (vr.591 closed on the neighbour and wore it). A hand that glows on nothing
        // stays and closes here, so a pack that cannot be taken at its near side still fails below.
        IInteractible Neighbour()
        {
            var glow = PhysicalInteraction.PreviewPointed(left)
                ? null
                : PhysicalInteraction.GripPreview(left);
            return glow == null || ReferenceEquals(glow, pack) ? null : glow;
        }
        yield return Frames(2);
        var reached = Script(left).Position;
        var beside = Neighbour();
        for (float end = Now + 1f; pack != null && Neighbour() != null && Now < end; )
        {
            SetHand(
                left,
                TowardInReach(
                    Vector3.MoveTowards(
                        Script(left).Position,
                        VRRig.Instance.Origin.InverseTransformPoint(pack.Center()),
                        0.5f * Time.unscaledDeltaTime
                    )
                )
            );
            yield return null;
        }
        if (pack == null)
        {
            Fail("the ground pack is gone");
            yield break;
        }
        if (beside != null)
        {
            var moved = F(
                $"the {Side(left)} hand glowed on {WorldHolds.Name(beside)} beside the {pack.name}, moved {Vector3.Distance(reached, Script(left).Position):0.00} m on"
            );
            reachMoves.Add(moved);
            Plugin.Log.LogInfo("[selftest] " + moved);
        }
        if (Neighbour() is { } still)
        {
            var hand = VRRig.Instance.Hand(left).position;
            Fail(
                F(
                    $"the {Side(left)} hand {DistanceToColliders(pack, hand):0.00} m from the {pack.name}'s colliders and {Vector3.Distance(hand, pack.Center()):0.00} m from its middle still glows on {WorldHolds.Name(still)}: "
                ) + PackNote()
            );
            yield break;
        }
        yield return GripTo(left, 1f, 0.1f);
        // The hand's own grab, not the interact fallback (the head's hover), must take it: a grip beside the pack
        // fell back to the interact and picked nothing (vr.591, after9). The ramp ends in the frame that writes the full
        // grip and the hand reads it in the next: read at once, a ramp that jumped from under GripLatch.PressThreshold
        // to 1 still said None (#354).
        yield return WaitFor(
            () => PhysicalInteraction.HandAction(left) != GripPressAction.None,
            0.5f
        );
        var action = PhysicalInteraction.HandAction(left);
        if (action != GripPressAction.GrabItem)
        {
            Fail(
                F(
                    $"the {Side(left)} grip on the ground pack was {action}, not its own grab: the hand {DistanceToColliders(pack, VRRig.Instance.Hand(left).position):0.00} m from the pack's colliders: "
                ) + PackNote()
            );
            yield break;
        }
        yield return UntilPack(
            () => BackFilled(Character.localCharacter),
            3f,
            $"the {Side(left)} grip on the ground pack did not pick it up"
        );
        if (!stepOk)
            yield break;
        var got = Character.localCharacter.player.backpackSlot.prefab;
        if (got != null && pack is Backpack wanted && got.itemID != wanted.itemID)
        {
            Fail($"the {Side(left)} grip on the {wanted.name} took the {got.name}: " + PackNote());
            yield break;
        }
        yield return StandUp(left);
    }

    /// <summary>How far <paramref name="world"/> lies from the nearest of <paramref name="item"/>'s solid colliders
    /// (0 inside one).</summary>
    static float DistanceToColliders(Item item, Vector3 world)
    {
        float best = float.MaxValue;
        foreach (var col in item.GetComponentsInChildren<Collider>())
        {
            if (!col.enabled || col.isTrigger)
                continue;
            best = Mathf.Min(best, Vector3.Distance(world, SurfacePoint(col, world)));
        }
        return best;
    }

    /// <summary>The point of <paramref name="col"/> nearest <paramref name="world"/>: its surface for the shapes
    /// physics can measure (a pack's convex mesh), its box for a concave mesh.</summary>
    static Vector3 SurfacePoint(Collider col, Vector3 world) =>
        col is MeshCollider { convex: false }
            ? col.ClosestPointOnBounds(world)
            : col.ClosestPoint(world);

    /// <summary>The fallback interact (#253): the head on <paramref name="target"/>, the hand out to the side in open
    /// air, away from any grab target, and its grip closed (left open with <paramref name="close"/> false, for a caller
    /// that marks the cue log first). Both hands, and what they hold, are parked out on their own sides, their aim on
    /// open sky, and the pointed panel must close on its own within 1.5 s (its grace and a margin) before the hover is
    /// asked: rig runs had a hand's laser on the target's panel. They stay parked for the caller's grip. Fails
    /// unless the game hovers <paramref name="target"/>: the interact picks what it hovers, and a rig run's vr.589
    /// picked up the Apple an earlier part left on the ground instead.</summary>
    IEnumerator FallbackGrip(bool left, Item target, bool close = true)
    {
        yield return OpenFirst(left);
        // Straight at the pack's colliders, what the game's ray hits: a glance that leaves the last part to the eyes
        // put the head ray over a pack 1.35 m off and onto the ground 2 m out (after7).
        var aimAt = ColliderCentre(target);
        LookAtPoint(aimAt, exact: true);
        HeadFrame(out var head, out var forward, out var right);
        var side = left ? -right : right;
        // Both hands parked out on their own sides, aimed (along the eye's line through each) at open sky: the
        // gripping hand low and out aimed at the pack and opened its panel itself (after8, point hand 1).
        yield return MoveTrack(
            left,
            head + side * 0.4f + forward * 0.1f + Vector3.up * 0.05f,
            0.4f
        );
        yield return MoveTrack(
            !left,
            head - side * 0.4f + forward * 0.1f + Vector3.up * 0.25f,
            0.3f
        );
        // With both hands on open sky the pointed panel must close on its own, within its grace (ReachOut.Grace) and
        // a margin: one that lingers is a product fault, named by its owner, not one to clear by hand.
        yield return UntilPack(
            () => !Panels.Panel(Inventory.PackPanel.PointedPanel).Open,
            1.5f,
            F(
                $"the pointed panel stayed open 1.5 s with both hands parked on open sky (grace {ReachOut.Grace:0.00} s), owned by the {(Panels.PointHand == 0 ? "left" : Panels.PointHand == 1 ? "right" : "no")} hand, before the head's hover"
            )
        );
        if (!stepOk)
        {
            EndGlance();
            yield break;
        }
        // The head ray's first hit must be the pack before the hover is waited for: a miss there is the aim's, not
        // the game's pick.
        bool RayOnTarget()
        {
            var mc = MainCamera.instance;
            var me = Character.localCharacter;
            if (mc == null || me == null)
                return false;
            // The game's pick skips the player's own ragdoll and held item (Interaction.cs:224): so does this (its
            // ragdoll list is private; the player's own colliders sit under its Character).
            var hits = Physics.RaycastAll(
                mc.transform.position,
                mc.transform.forward,
                Interaction.instance != null ? Interaction.instance.distance : 2f,
                HelperFunctions.GetMask(HelperFunctions.LayerType.AllPhysical),
                QueryTriggerInteraction.Collide
            );
            Collider nearest = null;
            float best = float.MaxValue;
            foreach (var h in hits)
            {
                if (
                    h.distance >= best
                    || h.collider.GetComponentInParent<Character>() == me
                    || (
                        Item.TryGetItemFromCollider(h.collider, out var own)
                        && own != null
                        && own == me.data.currentItem
                    )
                )
                    continue;
                best = h.distance;
                nearest = h.collider;
            }
            return nearest != null && nearest.GetComponentInParent<Item>() == target;
        }
        yield return WaitFor(RayOnTarget, 1f);
        if (!RayOnTarget())
        {
            Fail(
                F(
                    $"the head aimed at the {target.name}'s colliders ({Vector3.Distance(VRRig.Instance.Head.position, aimAt):0.00} m) does not hit it first: "
                ) + HoverFrame(target)
            );
            EndGlance();
            yield break;
        }
        bool Hovered() =>
            Interaction.instance != null
            && ReferenceEquals(Interaction.instance.currentHovered, target);
        // What the head sees each frame of the wait, kept only when it changes: the hovered target, the game's head
        // ray's first hit (MainCamera, as DoInteractableRaycasts casts while no hand aims) and the open panels.
        var seen = new List<string>();
        string last = null;
        for (float end = Now + 1.5f; ; )
        {
            string now = HoverFrame(target);
            if (now != last)
                seen.Add(F($"{Now - end + 1.5f:0.00}s {now}"));
            last = now;
            if (Hovered() || Now > end)
                break;
            yield return null;
        }
        string trace = string.Join(" | ", seen);
        Plugin.Log.LogInfo($"[selftest] fallback hover on {target.name}: {trace}");
        if (!Hovered())
        {
            // A same-named label alone ("hovers Backpack(Clone)") hid that it was another pack: name the instance.
            var hovered = Interaction.instance != null ? Interaction.instance.currentHovered : null;
            string what =
                hovered is Component h && h != null
                    ? $"another {h.GetType().Name} on {h.name} (id {h.GetInstanceID()}, {Vector3.Distance(h.transform.position, target.transform.position):0.00} m from it)"
                    : Label(hovered);
            Fail(
                F(
                    $"the head on the {target.name} (id {target.GetInstanceID()}, {Vector3.Distance(VRRig.Instance.Head.position, target.Center()):0.00} m) did not hover it within 1.5 s: it hovers {what} (aim hand {PhysicalInteraction.AimHand}); the wait, as it changed: {trace}: "
                ) + PackNote()
            );
            EndGlance();
            yield break;
        }
        if (close)
            yield return GripTo(left, 1f, 0.1f);
    }

    /// <summary>The centre of <paramref name="item"/>'s enabled solid colliders' world box (its position without
    /// any): where the game's interact ray finds it.</summary>
    static Vector3 ColliderCentre(Item item)
    {
        bool any = false;
        var box = default(Bounds);
        foreach (var col in item.GetComponentsInChildren<Collider>())
        {
            if (!col.enabled || col.isTrigger)
                continue;
            if (!any)
                box = col.bounds;
            else
                box.Encapsulate(col.bounds);
            any = true;
        }
        return any ? box.center : item.transform.position;
    }

    /// <summary>One frame of <see cref="FallbackGrip"/>'s hover wait: the hovered target (name, instance id, distance
    /// from the head), the head ray's first hit within the game's 2 m (collider, its interactible, distance), the aim
    /// hand and the open panels with the hand on each.</summary>
    static string HoverFrame(Item target)
    {
        var hovered = Interaction.instance != null ? Interaction.instance.currentHovered : null;
        var mc = MainCamera.instance;
        var eye = mc != null ? mc.transform.position : VRRig.Instance.Head.position;
        string hover =
            hovered is Component h && h != null
                ? F(
                    $"{h.name} #{h.GetInstanceID()} {Vector3.Distance(eye, h.transform.position):0.00} m{(ReferenceEquals(hovered, target) ? " (the target)" : "")}"
                )
                : Label(hovered);
        string ray = "no ray";
        if (mc != null)
        {
            var t = mc.transform;
            ray = Physics.Raycast(
                t.position,
                t.forward,
                out var hit,
                Interaction.instance != null ? Interaction.instance.distance : 2f,
                HelperFunctions.GetMask(HelperFunctions.LayerType.AllPhysical),
                QueryTriggerInteraction.Collide
            )
                ? F(
                    $"{hit.collider.name} ({(hit.collider.GetComponentInParent<IInteractible>() is Component owner && owner != null ? owner.name : "no interactible")}) {hit.distance:0.00} m"
                )
                : "nothing";
        }
        const int pointed = Inventory.PackPanel.PointedPanel;
        var pack = Panels.PointedPack;
        return F(
            $"hovers {hover}; head ray hits {ray}; aim hand {PhysicalInteraction.AimHand}; carried panel {Panels.Panel(Inventory.PackPanel.CarriedPanel).Open}, pointed {Panels.Panel(pointed).Open} ({(pack != null ? pack.name + " #" + pack.GetInstanceID() : "none")}, point hand {Panels.PointHand}); L on panel {Panels.HandPanel(true)} row {Panels.HandRow(true)}, R on panel {Panels.HandPanel(false)} row {Panels.HandRow(false)}"
        );
    }

    /// <summary>Aims <paramref name="left"/>'s laser at <paramref name="row"/> of a panel, re-aimed every frame (the
    /// panel follows the hand or the pack), until the row is under it and would do <paramref name="act"/>.</summary>
    IEnumerator AimRow(bool left, int panel, int row, RowAct act, float seconds = 1.5f)
    {
        float end = Now + seconds;
        while (true)
        {
            var p = Panels.Panel(panel);
            if (p.Open)
            {
                var at = p.RowWorld(row);
                float d = Vector3.Distance(VRRig.Instance.Head.position, at);
                PointAt(left, at, 0f, Mathf.Clamp(d - 0.12f, 0.15f, 0.55f));
            }
            yield return null;
            if (
                Panels.HandPanel(left) == panel
                && Panels.HandRow(left) == row
                && Panels.HandAct(left) == act
            )
                yield break;
            if (Now > end)
            {
                Fail(
                    F($"the {Side(left)} laser did not reach row {row} of panel {panel} ({act}): ")
                        + PackNote()
                );
                yield break;
            }
        }
    }

    /// <summary>Points <paramref name="left"/> at a pack until its panel opens on it, owned by that hand. With
    /// <paramref name="park"/> the other hand, unless it carries, is parked up and ahead meanwhile so it arms on no
    /// pack, and put back after; its grip and any item in it stay. Without it the other hand stays where it is, armed
    /// on the pack or not: the pointing hand must take the panel as the newest to arm (vr.284). Put back where it armed on the pack, it
    /// may arm again and take the panel's ownership back (the newest arming hand owns it): only the rows, per hand,
    /// are read after this returns.</summary>
    IEnumerator PointAtPack(
        bool left,
        Func<Vector3> at,
        Object pack,
        float seconds = 2f,
        bool park = true
    )
    {
        bool other = !left;
        park &= !Carrier.Carrying(other);
        var wasPosition = Script(other).Position;
        var wasRotation = Script(other).Rotation;
        float end = Now + seconds;
        while (!ReferenceEquals(Panels.PointedPack, pack) || Panels.PointHand != (left ? 0 : 1))
        {
            if (park)
            {
                HeadFrame(out var head, out var forward, out _);
                SetHand(other, head + (forward * 0.3f) + (Vector3.up * 0.3f));
            }
            PointAt(left, at());
            if (Now > end)
            {
                Fail(
                    $"pointing the {Side(left)} hand at the pack opened no panel it owns (the target open {ReferenceEquals(Panels.PointedPack, pack)}): "
                        + PackNote()
                );
                break;
            }
            yield return null;
        }
        if (park)
        {
            Script(other).Position = wasPosition;
            Script(other).Rotation = wasRotation;
        }
    }

    /// <summary>The other hand's laser taken off the carried panel after a put (stood back at its rest): the Worn carry
    /// waits for that before its 1 s idle runs (PackCarry, <see cref="PackHold.OtherOnPanel"/>).</summary>
    IEnumerator LaserOffCarried(bool left)
    {
        yield return StandUp(left);
        yield return UntilPack(
            () => Panels.HandPanel(left) != Inventory.PackPanel.CarriedPanel,
            1f,
            $"the {Side(left)} laser stayed on the carried panel after the put"
        );
    }

    /// <summary>The hand opens slowly with its laser kept on <paramref name="row"/>, a put or a refused one.</summary>
    IEnumerator ReleaseOnRow(bool left, int panel, int row)
    {
        for (float until = Now + 0.4f; Now < until; )
        {
            var p = Panels.Panel(panel);
            if (p.Open)
            {
                var at = p.RowWorld(row);
                float d = Vector3.Distance(VRRig.Instance.Head.position, at);
                PointAt(left, at, 0f, Mathf.Clamp(d - 0.12f, 0.15f, 0.55f));
            }
            Script(left).Grip = Mathf.Max(0f, Script(left).Grip - Time.unscaledDeltaTime / 0.4f);
            yield return null;
        }
        Script(left).Grip = 0f;
        yield return Wait(0.2f);
    }

    // ---------------------------------------------------------------- vr.29

    /// <summary>vr.29: the body is watched this long (s) after the drop, past vanilla's 0.5 s collision ignore.</summary>
    const float DropWatch = 1.2f;

    /// <summary>vr.29: the hip may rise this far (m) after the drop. In 102 launches before #354's fix it stayed within
    /// 0.03 m on every drop without a kick and rose 0.13 m or more on every one that threw the pack too far.</summary>
    const float DropHipRise = 0.1f;

    /// <summary>
    /// vr.29, in each hand: a ground Backpack glows for the open hand, and its grip picks it up into that hand (Held,
    /// slot 3 selected) with the carried panel open. Opened behind the shoulder it goes on, and no carry starts again
    /// within 1 s. A grip over the shoulder takes it off (the hand's action stays the shoulder claim), and opened in
    /// the zone after a move out and back it goes on through <c>PackHold.EndPress</c> (B1); taken off again and opened
    /// in front it drops within 0.6 m and does not shove the body (#354). With <c>Interaction.ReleaseToDrop</c> off the
    /// release in front keeps it, carry and panel. An open hand at the shoulder with a pack worn gets the shoulder's preview answer. In Toggle grip mode
    /// the carry holds through the first tap and drops on the next.
    /// </summary>
    IEnumerator GroundBackpackStep()
    {
        var c = Character.localCharacter;
        var prefab = PackPrefab(BackpackSlot.BackpackType.Backpack);
        var drop = InteractConfig.Instance.ReleaseToDropEntry;
        var mode = InteractConfig.Instance.GripModeEntry;
        if (prefab == null || PackBodySlot() < 0)
        {
            Fail($"needs a Backpack item and body slots (valid {BodyInventory.Instance.Valid})");
            yield break;
        }
        if (!PackHold.PanelOn)
        {
            stepSkip = "Inventory.PackPanel off";
            yield break;
        }
        var rig = VRRig.Instance;
        // Run 29: the view faced the crashed plane and the pack landed 2.4 m up. Face open ground first.
        if (!ClearHeading(c, rig, out float turn, out string obstacle))
        {
            Fail("no open ground to drop the pack on in any heading: " + obstacle);
            yield break;
        }
        rig.RotateYaw(turn);
        yield return Wait(0.5f);
        var notes = new List<string>();
        foreach (bool left in new[] { true, false })
        {
            ClearGroundPacks();
            yield return ClearBack();
            var pack = SpawnPack(prefab, PropSetOut);
            if (pack == null)
                yield break;
            yield return Wait(0.6f);
            // The open hand over the pack glows it: the grip is the game's pickup.
            var at = pack.Center();
            yield return ReachDown(left, () => at, 0.6f);
            yield return WaitFor(
                () => ReferenceEquals(PhysicalInteraction.GripPreview(left), pack),
                1f
            );
            if (!ReferenceEquals(PhysicalInteraction.GripPreview(left), pack))
            {
                Fail(
                    $"the open {Side(left)} hand over the pack did not glow it (preview {Label(PhysicalInteraction.GripPreview(left))})"
                );
                yield break;
            }
            yield return GripTo(left, 1f, 0.1f);
            yield return UntilPack(
                () => HeldCarry(c, left) && Panels.Panel(Inventory.PackPanel.CarriedPanel).Open,
                3f,
                $"the {Side(left)} grip did not pick the pack up into that hand with its panel"
            );
            if (!stepOk)
                yield break;
            yield return StandUp(left);
            yield return ShotAt($"vr-29-held-{Side(left)}", rig.Hand(left).position);
            // Behind the shoulder, then open: on the back.
            yield return SlowOpenAt(left, ShoulderWorld);
            yield return UntilPack(
                () => !PackInHand(c) && BackFilled(c),
                2f,
                "the release behind the shoulder did not put the pack on"
            );
            if (!stepOk)
                yield break;
            bool restarted = false;
            for (float until = Now + 1f; Now < until; )
            {
                restarted |= Carrier.Active;
                yield return null;
            }
            if (restarted)
            {
                Fail("a carry started again within 1 s of the wear: " + PackNote());
                yield break;
            }

            // B1: taken off over the shoulder (the claim's own release), out and back with the grip closed, opened.
            yield return ShoulderGrip(left);
            yield return UntilPack(() => HeldCarry(c, left), 2f, "the take-off is not Held");
            if (!stepOk)
                yield break;
            yield return MoveTo(left, () => ChestFront(0.4f), 0.5f);
            yield return Wait(0.3f);
            yield return SlowOpenAt(left, ShoulderWorld);
            yield return UntilPack(
                () => !PackInHand(c) && BackFilled(c) && !Carrier.Active,
                2f,
                "the shoulder-started Held carry opened in the zone did not go back on"
            );
            if (!stepOk)
                yield break;

            // Off again and opened in front: it drops there.
            yield return ShoulderGrip(left);
            yield return UntilPack(() => HeldCarry(c, left), 2f, "the second take-off is not Held");
            if (!stepOk)
                yield break;
            yield return MoveTo(left, () => ChestFront(), 0.6f);
            yield return Wait(0.3f);
            // The game spawns a dropped pack at the held item's own origin (0.25 m up, which the level distance below
            // ignores; CharacterItems.cs:265-272): the let-go point is that origin's last pose before the slot empties,
            // not the hand.
            var released = rig.Hand(left).position;
            // The carry's last velocity and tilt on the held pack: the game spawns a dropped pack with no velocity
            // (CharacterItems.cs:268-272) at the held pose (:295), so a drift past that is the pose's, not a push.
            var releaseVel = Vector3.zero;
            float releaseTilt = 0f;
            for (float until = Now + 2.4f; Now < until && BackFilled(c); )
            {
                if (c.data.currentItem is Backpack inHand && inHand != null)
                {
                    released = inHand.transform.position;
                    releaseVel = inHand.rig.linearVelocity;
                    releaseTilt = Vector3.Angle(inHand.transform.up, Vector3.up);
                }
                Script(left).Grip = Mathf.Max(
                    0f,
                    Script(left).Grip - (Time.unscaledDeltaTime / 0.4f)
                );
                yield return null;
            }
            Script(left).Grip = 0f;
            if (BackFilled(c))
            {
                Fail("the Held pack opened in front did not drop: " + PackNote());
                yield break;
            }
            // Measured once the pack lies still (0.3 s under 5 cm/s), at most 3 s: it falls and tips over first. Watched
            // for DropWatch at least: the pack used to kick the body 0.5 s after the drop, as vanilla's ignore ended (#354).
            Backpack dropped = null;
            bool rested = false;
            var hip = c.refs.hip.Rig;
            float hipFrom = hip.position.y,
                hipRise = 0f,
                seen = 0f;
            float spawnSpeed = -1f,
                peakSpeed = 0f;
            for (float until = Now + 3f, still = Now; Now < until; )
            {
                hipRise = Mathf.Max(hipRise, hip.position.y - hipFrom);
                if (dropped != null && dropped.rig != null)
                    peakSpeed = Mathf.Max(peakSpeed, dropped.rig.linearVelocity.magnitude);
                if (dropped == null)
                {
                    dropped = GroundPackNear(released, 1.5f);
                    still = seen = Now;
                    if (dropped != null && dropped.rig != null)
                        spawnSpeed = dropped.rig.linearVelocity.magnitude;
                }
                else if (
                    dropped.rig != null
                    && (
                        dropped.rig.linearVelocity.sqrMagnitude > 0.0025f
                        || dropped.rig.angularVelocity.sqrMagnitude > 0.04f
                    )
                )
                    still = Now;
                else if (Now - still >= 0.3f && Now - seen >= DropWatch)
                {
                    rested = true;
                    break;
                }
                yield return null;
            }
            // Where a pack in the body is proved: it lies in the legs and neither it nor the body was thrown.
            bool inBody = dropped != null && AvatarPoseDriver.DropPassing(dropped);
            float landed = dropped != null ? FlatDistance(dropped.Center(), released) : -1f;
            string landNote =
                dropped == null
                    ? "no pack on the ground after the drop"
                    : F(
                        $"the pack landed {landed:0.00} m from where it let go (its pivot {FlatDistance(dropped.transform.position, released):0.00} m, at rest {rested}); the carry's last velocity on it {releaseVel.magnitude:0.00} m/s, tilted {releaseTilt:0} deg off upright, the dropped pack {spawnSpeed:0.00} m/s when first seen and up to {peakSpeed:0.00} m/s as it fell; the hip rose {hipRise:0.00} m, the pack in the body {inBody}"
                    );
            if (dropped == null || landed > 0.6f || hipRise > DropHipRise)
            {
                Fail(landNote);
                yield break;
            }
            spawned.Add(dropped.gameObject);

            // ReleaseToDrop off: the Held release in front keeps the pack, its carry and its panel.
            if (drop != null)
            {
                bool saved = drop.Value;
                drop.Value = false;
                OnRestore(() => drop.Value = saved);
                yield return GroundGrip(left, dropped);
                yield return UntilPack(() => HeldCarry(c, left), 2f, "the regrip is not Held");
                if (!stepOk)
                    yield break;
                yield return SlowOpenAt(left, () => ChestFront());
                yield return Wait(0.8f);
                bool kept =
                    HeldCarry(c, left) && Panels.Panel(Inventory.PackPanel.CarriedPanel).Open;
                drop.Value = saved;
                if (!kept)
                {
                    Fail(
                        "with ReleaseToDrop off the Held release in front did not keep the pack: "
                            + PackNote()
                    );
                    yield break;
                }
                // Regripped and opened behind the shoulder: on the back.
                yield return GripTo(left, 1f, 0.1f);
                yield return SlowOpenAt(left, ShoulderWorld);
                yield return UntilPack(
                    () => !PackInHand(c) && BackFilled(c),
                    2f,
                    "the kept pack did not go on behind the shoulder"
                );
                if (!stepOk)
                    yield break;
            }
            else
                yield return ShoulderWearFrom(left, dropped);
            if (!stepOk)
                yield break;

            // The open hand at the shoulder with a pack worn: the carry answers the glow's preview there.
            yield return MoveTo(left, ShoulderWorld, 0.5f);
            yield return Wait(0.2f);
            var hand = rig.Hand(left);
            bool preview =
                hand != null
                && Carrier.ClaimPress(
                    new GripHookContext(c, left, hand.position, null, false, preview: true)
                );
            bool busy = PhysicalInteraction.HandBusy(c, left, out _);
            if (!preview || !busy)
            {
                Fail(
                    $"the open hand at the shoulder got no preview answer (claim {preview}, hand busy {busy})"
                );
                yield break;
            }

            // Toggle: the carry holds through the first tap and drops on the next one, away from the back.
            if (mode != null)
            {
                var savedMode = mode.Value;
                mode.Value = GripMode.Toggle;
                OnRestore(() => mode.Value = savedMode);
                yield return ShoulderGrip(left);
                yield return GripTo(left, 0f, 0.2f);
                yield return Wait(0.6f);
                bool latched = Carrier.Carrying(left) && PackInHand(c);
                yield return MoveTo(left, () => ChestFront(), 0.6f);
                yield return Wait(0.3f);
                yield return GripTo(left, 1f, 0.1f);
                yield return Wait(0.25f);
                yield return GripTo(left, 0f, 0.4f);
                yield return Wait(1f);
                bool fell = !BackFilled(c);
                mode.Value = savedMode;
                if (!latched || !fell)
                {
                    Fail(
                        $"Toggle grip: latched after the first tap {latched}, dropped on the next {fell}: "
                            + PackNote()
                    );
                    yield break;
                }
            }
            yield return StandUp(left);
            notes.Add(
                F(
                    $"{Side(left)}: picked up into the hand, worn behind the shoulder, taken off and worn again, dropped in front ({landed:0.00} m from the let-go, at rest {rested}, the hip rose {hipRise:0.00} m, the pack in the body {inBody}), kept with ReleaseToDrop off, shoulder preview, Toggle latch"
                )
            );
        }
        yield return ClearBack();
        stepNote = string.Join("; ", notes);
    }

    /// <summary>The ground <paramref name="pack"/> gripped by <paramref name="left"/> and opened behind the shoulder:
    /// on the back.</summary>
    IEnumerator ShoulderWearFrom(bool left, Item pack)
    {
        yield return GroundGrip(left, pack);
        if (!stepOk)
            yield break;
        yield return SlowOpenAt(left, ShoulderWorld);
        yield return UntilPack(
            () => !PackInHand(Character.localCharacter) && BackFilled(Character.localCharacter),
            2f,
            "the pack did not go on behind the shoulder"
        );
    }

    // ---------------------------------------------------------------- vr.32

    /// <summary>
    /// vr.32, in each hand: a Backpack worn and an Apple in hand B; hand A's grip over the shoulder carries the pack
    /// Worn (slot 3 not selected, the Apple still held, <see cref="LocalHold.PackHand"/> on A). B's laser on an empty
    /// pocket and a slow release put the Apple there; within 2 s the carry is Held. Opened in the zone, the pack is on
    /// with the Apple in its pocket. With <c>Interaction.ReleaseToDrop</c> off, a Worn release in front puts the pack
    /// back on (nothing dropped).
    /// </summary>
    IEnumerator ShoulderStashStep()
    {
        var c = Character.localCharacter;
        var prefab = PackPrefab(BackpackSlot.BackpackType.Backpack);
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        var drop = InteractConfig.Instance.ReleaseToDropEntry;
        if (prefab == null || apple == null || PackBodySlot() < 0)
        {
            Fail(
                $"needs a Backpack and an Apple item and body slots (valid {BodyInventory.Instance.Valid})"
            );
            yield break;
        }
        if (!PackHold.PanelOn)
        {
            stepSkip = "Inventory.PackPanel off";
            yield break;
        }
        var notes = new List<string>();
        foreach (bool a in new[] { true, false })
        {
            bool b = !a;
            ClearGroundPacks();
            yield return WearNew(prefab);
            yield return GiveTo(b, apple);
            if (!stepOk)
                yield break;
            yield return ShoulderGrip(a);
            yield return UntilPack(
                () => WornCarry(c, a) && Holding(apple) && LocalHold.PackHand == (a ? 1 : 2),
                2f,
                "the shoulder grip beside the Apple did not carry the pack Worn"
            );
            if (!stepOk)
                yield break;
            // The carrying hand in front, where a player holds the pack while the other points at its panel.
            yield return MoveTo(a, () => HandFront(a), 0.5f);
            int row = EmptyPocket(
                WornData(c),
                Panels.Panel(Inventory.PackPanel.CarriedPanel).Pockets
            );
            if (row < 0)
            {
                Fail("the fresh pack has no empty pocket");
                yield break;
            }
            yield return AimRow(b, Inventory.PackPanel.CarriedPanel, row, RowAct.Put);
            if (!stepOk)
                yield break;
            var wheelFails = new List<string>();
            string wheel = WheelShows(Inventory.PackPanel.CarriedPanel, wheelFails);
            if (wheelFails.Count > 0)
            {
                Fail(string.Join("; ", wheelFails));
                yield break;
            }
            yield return ShotAt(
                $"vr-32-worn-{Side(a)}",
                Panels.Panel(Inventory.PackPanel.CarriedPanel).Position
            );
            yield return ReleaseOnRow(b, Inventory.PackPanel.CarriedPanel, row);
            yield return UntilPack(
                () => HeldItem() == null || HeldItem() is Backpack,
                2f,
                "the Apple stayed in hand over the empty pocket"
            );
            if (!stepOk)
                yield break;
            if (PocketOf(WornData(c), apple.itemID) != row)
            {
                Fail(
                    F(
                        $"the Apple went to pocket {PocketOf(WornData(c), apple.itemID)}, the laser was on {row}"
                    )
                );
                yield break;
            }
            // The pack stays Worn while B's laser is on its panel (several puts in a row): B stands back first.
            yield return LaserOffCarried(b);
            if (!stepOk)
                yield break;
            yield return UntilPack(
                () => HeldCarry(c, a),
                2.5f,
                "the carry did not go Held within 2.5 s of the laser leaving the panel after the put"
            );
            if (!stepOk)
                yield break;
            // Back behind the shoulder, the grip opens and the pack goes on.
            yield return SlowOpenAt(a, ShoulderWorld);
            yield return UntilPack(
                () => !Carrier.Active && !PackInHand(c) && BackFilled(c),
                2f,
                "the Held carry opened in the zone did not go on"
            );
            if (!stepOk)
                yield break;
            if (PocketOf(WornData(c), apple.itemID) != row)
            {
                Fail("the Apple left its pocket when the pack went on");
                yield break;
            }

            // ReleaseToDrop off: a Worn release in front puts the pack back on, nothing dropped.
            if (drop != null)
            {
                bool saved = drop.Value;
                drop.Value = false;
                OnRestore(() => drop.Value = saved);
                yield return GiveTo(b, apple);
                yield return ShoulderGrip(a);
                yield return UntilPack(
                    () => WornCarry(c, a),
                    2f,
                    "the second take-off is not Worn"
                );
                if (!stepOk)
                    yield break;
                yield return SlowOpenAt(a, () => ChestFront());
                yield return Wait(0.5f);
                var wore = Carrier.LastAct;
                bool ok =
                    !Carrier.Active
                    && BackFilled(c)
                    && GroundPackNear(VRRig.Instance.Hand(a).position, 2f) == null;
                drop.Value = saved;
                if (!ok || wore != CarryAct.Wear)
                {
                    Fail(
                        $"with ReleaseToDrop off the Worn release in front did not put the pack back on (last act {wore}): "
                            + PackNote()
                    );
                    yield break;
                }
                yield return DropHeld();
            }
            yield return StandUp(a);
            notes.Add(
                F(
                    $"{Side(a)} carried Worn beside the Apple, put it into pocket {row}, Held again and worn; {wheel}"
                )
            );
        }
        yield return ClearBack();
        stepNote = string.Join("; ", notes);
    }

    // ---------------------------------------------------------------- vr.588

    /// <summary>
    /// vr.588's free-hand grab beside the Held carry in hand <paramref name="a"/>: the other hand grabs a Glizzy choked
    /// up off the ground. The carry sends it to that hand (PackHold.ArrivalHand), and its grip choice is the one
    /// measured in that hand's hold (vr.596's <see cref="ChokeUpPass"/>, PhysicalInteraction.ApplyGrabChoice: the
    /// choice follows the item to the hand it lands in). Dropped, the carry is Held again within 2.5 s.
    /// </summary>
    IEnumerator GrabBesideCarry(Character c, bool a, List<string> notes)
    {
        bool b = !a;
        var skewer = FindItem(SandboxActions.Items, "Glizzy");
        if (skewer == null || !string.Equals(skewer.name, "Glizzy", StringComparison.Ordinal))
        {
            Fail("needs the Glizzy for the grab beside the carry");
            yield break;
        }
        // No bite or other use while the skewer is in hand.
        bool wasBlock = SelfTestInputPatch.BlockUse;
        OnRestore(() => SelfTestInputPatch.BlockUse = wasBlock);
        SelfTestInputPatch.BlockUse = true;
        var fails = new List<string>();
        var passNotes = new List<string>();
        SnapshotItems();
        yield return ChokeUpPass(skewer, b, false, passNotes, fails);
        SweepNewItems();
        SelfTestInputPatch.BlockUse = wasBlock;
        if (!stepOk)
            yield break;
        if (fails.Count > 0)
        {
            Fail("the grab beside the carry: " + string.Join("; ", fails));
            yield break;
        }
        yield return UntilPack(
            () => HeldCarry(c, a),
            2.5f,
            "the carry did not go Held within 2.5 s of the skewer leaving the other hand"
        );
        if (stepOk)
            notes.Add(
                $"{Side(a)} carrying, the other hand's grab: " + string.Join("; ", passNotes)
            );
    }

    /// <summary>
    /// vr.588, with each hand carrying: an Apple pre-stashed; the carry Held with the other hand empty. The other
    /// hand's grab of a Glizzy keeps its grip choice in the hand it lands in (<see cref="GrabBesideCarry"/>). Its grip
    /// on the Apple's row switches the carry Worn and the Apple arrives in that hand; the weight is the
    /// same before the take-off, in Held and in Worn (it never leaves <c>backpackSlot</c>). The carried panel's box in
    /// the view is noted and shot with the carrying hand at rest, at the chest and raised; the free hand (empty, then
    /// with the Apple) at rest and in front sits outside it, its rest laser off it. Put back, the carry goes
    /// Held within 2 s. The carried wheel is drawn as vanilla's (<see cref="WheelShows"/>); the other hand's laser on
    /// the Apple's slice hovers it with vanilla's TAKEITEM text, which reads, and the wheel and its text floor are
    /// large enough (<see cref="WheelSize"/>). The carried wheel hangs from the carrying hand's grip (#296, <see
    /// cref="WheelAtHand"/>): in front, at rest, at the chest and raised, half a diameter toward the free hand, half
    /// plus 0.1 m up and in line with the grip out from the eye (exact where no clamp acts, the clamps' own limits
    /// where one does), and over the Apple no lower than that; these misses fail after both passes, as the box
    /// misses do. With every hotbar slot full a take lands in slot 250, at the same
    /// weight, sends no carry press while 250 is filled, and the put back empties 250. The Jetpack's carried wheel,
    /// shown again after it hid with the pack worn, is as vanilla's with its fuel gauge at Fuel / 100, and its Fuel
    /// slice fuels from 250 and from a hotbar slot. VR stopping ends a Worn carry.
    /// </summary>
    IEnumerator CarriedPanelStep()
    {
        var c = Character.localCharacter;
        var prefab = PackPrefab(BackpackSlot.BackpackType.Backpack);
        var jet = PackPrefab(BackpackSlot.BackpackType.Jetpack);
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        var filler = FindItem(SandboxActions.Items, "Bandages");
        Item uses = null;
        foreach (var it in SandboxActions.Items)
        {
            if (
                it is not Backpack
                && it.totalUses > 1
                && it.UIData.canBackpack
                && !it.UIData.hideFuel
            )
                uses = it;
        }
        if (prefab == null || apple == null || filler == null || PackBodySlot() < 0)
        {
            Fail("needs a Backpack, an Apple, Bandages and body slots");
            yield break;
        }
        if (!PackHold.PanelOn)
        {
            stepSkip = "Inventory.PackPanel off";
            yield break;
        }
        OnRestore(() => VRSession.SetActive(true));
        const int carried = Inventory.PackPanel.CarriedPanel;
        var notes = new List<string>();
        // The free hand's misses against the carried panel fail the step after both passes, so each pass's shots
        // and boxes are taken; the boxes go into the note as they are measured.
        var viewFails = new List<string>();
        // The carried wheel's misses against the carrying hand's grip (#296) fail the same way, after both passes.
        var handFails = new List<string>();
        string allBoxes = "";
        foreach (bool a in new[] { true, false })
        {
            bool b = !a;
            int missesBefore = viewFails.Count;
            ClearGroundPacks();
            EmptyHotbar(c);
            yield return WearNew(prefab);
            // Pre-stashed by the game's own call from the hand (CharacterBackpackHandler.StashInBackpack, :127).
            yield return GiveTo(b, apple);
            if (!stepOk)
                yield break;
            c.refs.backpackHandler.StashInBackpack(c, 0);
            yield return UntilPack(
                () => HeldItem() == null && PocketOf(WornData(c), apple.itemID) == 0,
                2f,
                "the Apple was not pre-stashed"
            );
            if (uses != null)
            {
                yield return GiveTo(b, uses);
                if (!stepOk)
                    yield break;
                SetUses(HeldItem().data, 0.5f, 0f);
                c.refs.backpackHandler.StashInBackpack(c, 1);
                yield return UntilPack(
                    () => HeldItem() == null,
                    2f,
                    $"the {uses.name} was not pre-stashed"
                );
            }
            Script(b).Grip = 0f;
            yield return Wait(0.5f);
            float w0 = Weight(c);

            yield return ShoulderGrip(a);
            yield return UntilPack(
                () => HeldCarry(c, a),
                2f,
                "the take-off with the other hand empty is not Held"
            );
            if (!stepOk)
                yield break;
            // The carrying hand in front, where a player holds the pack while the other points at its panel.
            yield return MoveTo(a, () => HandFront(a), 0.5f);
            yield return Wait(0.5f);
            float wHeld = Weight(c);
            // The wheel as vanilla's; B's laser on pocket 0 hovers it with vanilla's TAKEITEM text, which reads.
            var fails = new List<string>();
            string read = WheelShows(carried, fails);
            if (fails.Count > 0)
            {
                Fail(string.Join("; ", fails));
                yield break;
            }
            yield return AimRow(b, carried, 0, RowAct.Take);
            if (!stepOk)
                yield break;
            yield return WheelHover(
                carried,
                1,
                TakeText(WornData(c), 0),
                "B's laser on the Apple's slice"
            );
            if (!stepOk)
                yield break;
            read +=
                "; "
                + CentreTextShown(carried, TakeText(WornData(c), 0), "carried wheel before", fails);
            yield return ShotAt($"vr-588-carried-wheel-{Side(a)}", Panels.Panel(carried).Position);
            read +=
                "; " + CentreTextShown(carried, TakeText(WornData(c), 0), "carried wheel", fails);
            var centreText = PackWheelView.Wheel(carried).chosenItemText;
            read +=
                "; "
                + Readable(
                    "carried wheel text",
                    centreText,
                    (centreText.transform.position - VRRig.Instance.Head.position).normalized,
                    fails
                );
            read += "; " + WheelSize(carried, "carried wheel", fails);
            if (fails.Count > 0)
            {
                Fail("the carried wheel does not read: " + string.Join("; ", fails));
                yield break;
            }
            // B off the wheel again: the boxes and FreeHandClear judge its rest.
            yield return LaserOffCarried(b);
            if (!stepOk)
                yield break;
            // A frame with B's pick off, so the wheel's item floor is worked out again with no item (FreeItemFloor).
            yield return Wait(0.1f);
            read += "; " + WheelAtHand(a, false, "carried wheel at the front", handFails);

            // The always-open panel's box in the view with the carrying hand at rest, at the chest and raised, each
            // shot along the level view (the lead judges its size from these).
            string boxes = "";
            for (int pose = 0; pose < 3; pose++)
            {
                string poseName = pose switch
                {
                    0 => "rest",
                    1 => "chest",
                    _ => "raised",
                };
                if (pose == 0)
                    yield return StandUp(a);
                else if (pose == 1)
                    yield return MoveTo(a, () => ChestFront(0.3f), 0.5f);
                else
                    yield return MoveTo(a, () => RaisedFront(a), 0.5f);
                yield return Wait(0.5f);
                boxes +=
                    $"{poseName} {BoxText(ViewBox(carried))}, {WheelAtHand(a, false, "carried wheel " + poseName, handFails)}; ";
                yield return ShotAt($"vr-588-panel-{poseName}-{Side(a)}", LevelAhead());
            }
            allBoxes += $"{Side(a)} carrying: {boxes}";
            stepNote = "panel boxes " + allBoxes.TrimEnd(' ', ';');
            yield return MoveTo(a, () => HandFront(a), 0.5f);
            yield return Wait(0.5f);
            yield return FreeHandClear(b, "empty", viewFails);
            yield return GrabBesideCarry(c, a, notes);
            if (!stepOk)
                yield break;
            yield return MoveTo(a, () => HandFront(a), 0.5f);

            yield return AimRow(b, carried, 0, RowAct.Take);
            if (!stepOk)
                yield break;
            yield return GripTo(b, 1f, 0.1f);
            yield return UntilPack(
                () => Holding(apple) && LocalHold.ItemInLeftHand == b && WornCarry(c, a),
                4f,
                "the grip on the Apple's row did not bring it into that hand with the carry Worn"
            );
            if (!stepOk)
                yield break;
            yield return Wait(0.5f);
            float wWorn = Weight(c);
            if (Mathf.Abs(wHeld - w0) > 0.001f || Mathf.Abs(wWorn - w0) > 0.001f)
            {
                Fail(
                    F(
                        $"the weight moved: {w0:0.0000} worn, {wHeld:0.0000} Held, {wWorn:0.0000} Worn with the Apple out"
                    )
                );
                yield break;
            }
            yield return FreeHandClear(b, "Apple-holding", viewFails);
            read += "; " + WheelAtHand(a, true, "carried wheel over the Apple", handFails);
            // Into another pocket: a release on the row it came from keeps the item in hand (PackPanel.EndPress).
            int back = EmptyPocket(WornData(c), Panels.Panel(carried).Pockets, 0);
            if (back < 0)
            {
                Fail("no second empty pocket to put the Apple back into");
                yield break;
            }
            yield return AimRow(b, carried, back, RowAct.Put);
            if (!stepOk)
                yield break;
            yield return ReleaseOnRow(b, carried, back);
            yield return UntilPack(
                () => PocketOf(WornData(c), apple.itemID) == back,
                2f,
                F($"the Apple did not go back into pocket {back}")
            );
            if (!stepOk)
                yield break;
            yield return LaserOffCarried(b);
            if (!stepOk)
                yield break;
            yield return UntilPack(
                () => HeldCarry(c, a),
                2.5f,
                "the carry did not go Held within 2.5 s of the laser leaving the panel after the put"
            );
            if (!stepOk)
                yield break;

            // Slot 250: the belt full, a take lands in the temporary slot, at the same weight.
            for (int i = 0; i < 3; i++)
            {
                var s = c.player.GetItemSlot((byte)i);
                if (s != null && s.IsEmpty())
                    c.player.AddItem(filler.itemID, null, out _);
            }
            // Vanilla counts pack contents and slot 250 at full weight (CharacterAfflictions.UpdateWeight,
            // CharacterAfflictions.cs:427-446), so the take keeps the weight. On the master Player.AddItem never
            // refreshes it (Player.cs:91-115; its sync, :114, goes to others only), so the Bandages count only from the
            // next refresh: the game's own (CharacterItems.cs:473-479) before reading, as the take's EquipSlot does (:540).
            c.refs.items.RefreshAllCharacterCarryWeightRPC();
            yield return Wait(0.5f);
            float wFull = Weight(c);
            yield return AimRow(b, carried, back, RowAct.Take);
            if (!stepOk)
                yield break;
            yield return GripTo(b, 1f, 0.1f);
            yield return UntilPack(
                () => Holding(apple) && !c.player.GetItemSlot(250).IsEmpty(),
                4f,
                "with the belt full the take did not land in slot 250"
            );
            if (!stepOk)
                yield break;
            int presses = Carrier.Presses;
            yield return Wait(1.5f);
            float wTemp = Weight(c);
            if (Carrier.Presses != presses)
            {
                Fail(
                    F(
                        $"the carry pressed hotbar 4 {Carrier.Presses - presses} time(s) while slot 250 held the Apple"
                    )
                );
                yield break;
            }
            if (Mathf.Abs(wTemp - wFull) > 0.001f)
            {
                Fail(
                    F(
                        $"the weight with the Apple in slot 250 is {wTemp:0.0000}, {wFull:0.0000} with it in the pack (vanilla counts both in full)"
                    )
                );
                yield break;
            }
            yield return AimRow(b, carried, 0, RowAct.Put);
            if (!stepOk)
                yield break;
            yield return ReleaseOnRow(b, carried, 0);
            yield return UntilPack(
                () =>
                    c.player.GetItemSlot(250).IsEmpty() && PocketOf(WornData(c), apple.itemID) == 0,
                2f,
                "the put from slot 250 did not empty it into the pocket"
            );
            if (!stepOk)
                yield break;

            // The Jetpack's Fuel row: from slot 250, then from a hotbar slot.
            string fuelNote = "no Jetpack item";
            if (jet != null)
            {
                yield return ClearBack();
                yield return WearNew(jet);
                if (!stepOk)
                    yield break;
                // The reopen check: the carried wheel hid with no carry, and must come back as vanilla's.
                var carriedRoot = PackWheelView.Root(carried);
                if (carriedRoot != null && carriedRoot.activeSelf)
                {
                    Fail("the carried wheel is still drawn with the pack worn and no carry");
                    yield break;
                }
                var fuelData = c.player.backpackSlot.data;
                if (!fuelData.TryGetDataEntry<FloatItemData>(DataEntryKey.Fuel, out var start))
                    start = fuelData.RegisterNewEntry<FloatItemData>(DataEntryKey.Fuel);
                start.Value = 20f;
                yield return ShoulderGrip(a);
                yield return UntilPack(
                    () => HeldCarry(c, a),
                    2f,
                    "the Jetpack take-off is not Held"
                );
                if (!stepOk)
                    yield break;
                // The carrying hand in front, where a player holds the pack while the other points at its panel.
                yield return MoveTo(a, () => HandFront(a), 0.5f);
                int fuelRow = Panels.Panel(carried).Pockets;
                yield return Wait(0.3f);
                // Shown again after it hid: as vanilla's (the gauge at Fuel / 100) and on top, its masks rebuilt.
                var jetFails = new List<string>();
                string jetWheel = WheelShows(carried, jetFails);
                if (jetFails.Count > 0)
                {
                    Fail("the reopened Jetpack wheel: " + string.Join("; ", jetFails));
                    yield break;
                }
                // Its box with the fuel gauge standing above the ring.
                string jetBox = BoxText(ViewBox(carried));
                string from250 = "";
                foreach (bool temp in new[] { true, false })
                {
                    if (!temp)
                        c.player.EmptySlot(Optionable<byte>.Some(0));
                    float before = JetFuel(c);
                    yield return GiveTo(b, filler);
                    if (!stepOk)
                        yield break;
                    if (temp && c.player.GetItemSlot(250).IsEmpty())
                    {
                        Fail("with the belt full the given item is not in slot 250");
                        yield break;
                    }
                    yield return AimRow(b, carried, fuelRow, RowAct.Fuel);
                    if (!stepOk)
                        yield break;
                    yield return ReleaseOnRow(b, carried, fuelRow);
                    yield return UntilPack(
                        () => JetFuel(c) > before && (HeldItem() == null || HeldItem() is Backpack),
                        2f,
                        temp
                            ? "the Fuel row did not fuel from slot 250"
                            : "the Fuel row did not fuel from a hotbar slot"
                    );
                    if (!stepOk)
                        yield break;
                    if (temp && !c.player.GetItemSlot(250).IsEmpty())
                    {
                        Fail("fuel from slot 250 left it filled");
                        yield break;
                    }
                    from250 += F($"{(temp ? "250" : "hotbar")} {before:0}->{JetFuel(c):0} ");
                }
                fuelNote = "fuel " + from250.Trim() + "; reopened " + jetWheel + ", box " + jetBox;
            }

            // VR stops with a Worn carry: it ends.
            yield return GiveTo(b, apple);
            yield return UntilPack(
                () => WornCarry(c, a),
                2f,
                "the carry is not Worn beside the Apple"
            );
            if (!stepOk)
                yield break;
            VRSession.SetActive(false);
            yield return Wait(0.5f);
            bool ended =
                LocalHold.PackHand == 0 && !Carrier.Carrying(true) && !Carrier.Carrying(false);
            VRSession.SetActive(true);
            yield return Wait(1.5f);
            if (!ended)
            {
                Fail("VR stopped and the Worn carry did not end: " + PackNote());
                yield break;
            }
            yield return DropHeld();
            yield return ClearBack();
            EmptyHotbar(c);
            notes.Add(
                F(
                    $"{Side(a)} carrying: weight {w0:0.000} worn, Held and Worn; take into 250 and back; {fuelNote}; {read}; panel box {boxes}free hand and its Apple {(viewFails.Count == missesBefore ? "clear of it, its rest laser off it" : "NOT clear of it")} (item radius from {freeItemSource}); VR stop ended the carry"
                )
            );
        }
        stepNote = string.Join("; ", notes);
        if (handFails.Count > 0)
            Fail(
                $"the carried wheel is not where it hangs from the carrying hand (#296): {string.Join("; ", handFails)}"
                    + (
                        viewFails.Count > 0
                            ? $"; also the carried panel covers the free hand: {string.Join("; ", viewFails)}"
                            : ""
                    )
                    + $"; panel boxes {allBoxes.TrimEnd(' ', ';')}"
            );
        else if (viewFails.Count > 0)
            Fail(
                $"the carried panel covers the free hand: {string.Join("; ", viewFails)}; panel boxes {allBoxes.TrimEnd(' ', ';')}"
            );
    }

    static readonly Vector3[] PanelCorners = new Vector3[4];

    /// <summary>A world point's place in the view, degrees: x to the right of the head's level heading, y above the
    /// horizon, from the eye.</summary>
    static Vector2 ViewAngles(Vector3 world)
    {
        var head = VRRig.Instance.Head;
        var to = world - head.position;
        var forward = Flat(head.forward);
        float x = Vector3.Dot(to, Vector3.Cross(Vector3.up, forward));
        float z = Vector3.Dot(to, forward);
        return new Vector2(
            Mathf.Atan2(x, z) * Mathf.Rad2Deg,
            Mathf.Atan2(to.y, Mathf.Sqrt((x * x) + (z * z))) * Mathf.Rad2Deg
        );
    }

    /// <summary>The drawn wheel's box in the view (<see cref="ViewAngles"/> of its ring's corners and, for a Jetpack,
    /// its fuel gauge's), or an empty rect when it is not drawn.</summary>
    static Rect ViewBox(int panel)
    {
        var root = PackWheelView.Root(panel);
        if (root == null || !root.activeInHierarchy)
            return Rect.zero;
        ((RectTransform)root.transform).GetWorldCorners(PanelCorners);
        var min = ViewAngles(PanelCorners[0]);
        var max = min;
        void Add(RectTransform rt)
        {
            rt.GetWorldCorners(PanelCorners);
            for (int i = 0; i < 4; i++)
            {
                var at = ViewAngles(PanelCorners[i]);
                min = Vector2.Min(min, at);
                max = Vector2.Max(max, at);
            }
        }
        Add((RectTransform)root.transform);
        // A Jetpack's fuel gauge stands above the ring, outside the root's square: its gauge and arrow count too.
        var w = PackWheelView.Wheel(panel);
        if (w != null && w.fuelGauge != null && w.fuelGauge.activeInHierarchy)
        {
            foreach (var rt in w.fuelGauge.GetComponentsInChildren<RectTransform>())
                Add(rt);
        }
        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }

    static string BoxText(Rect box) =>
        box.width <= 0f
            ? "not drawn"
            : F(
                $"{box.width:0} x {box.height:0} deg, {box.xMin:0} to {box.xMax:0} across, {box.yMin:0} to {box.yMax:0} up"
            );

    /// <summary>The eye's level view 2 m out, in world: a shot aimed there frames what the player sees ahead.</summary>
    static Vector3 LevelAhead()
    {
        var head = VRRig.Instance.Head;
        return head.position + (Flat(head.forward) * 2f);
    }

    /// <summary>The carrying hand raised in front on its own side, just under the eyes, in world: a player lifting the
    /// pack toward the view (ahead of the neck, out of the shoulder catch zone).</summary>
    static Vector3 RaisedFront(bool left)
    {
        HeadFrame(out var head, out var forward, out var right);
        var side = left ? -right : right;
        return VRRig.Instance.Origin.TransformPoint(
            head + (forward * 0.4f) + (side * 0.15f) + (Vector3.down * 0.1f)
        );
    }

    /// <summary>Where <see cref="FreeHandClear"/>'s last item radius came from: renderer, drawn size, scale.</summary>
    string freeItemSource;

    /// <summary>A held <paramref name="item"/>'s box as drawn (shrunk about the grip by <see cref="HeldItemScale"/>):
    /// the shared-mesh bounds of its own enabled, visible mesh renderers (MeshRenderer or SkinnedMeshRenderer, not
    /// shadow-only, not under a nested item; particles, lines and trails skipped), carried through each renderer's
    /// transform. Its enabled solid colliders bound it: a mesh box over 1.5x the colliders' largest side is not the
    /// item's own shape, and the colliders' box stands in. <paramref name="note"/> names the renderers and gives both
    /// sizes and which was used.</summary>
    static Bounds ItemDrawnBox(Item item, out string note)
    {
        var mesh = default(Bounds);
        var cols = default(Bounds);
        bool anyMesh = false,
            anyCol = false;
        var names = new List<string>();
        foreach (var r in item.GetComponentsInChildren<Renderer>())
        {
            if (
                !r.enabled
                || !r.gameObject.activeInHierarchy
                || r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly
                || r.GetComponentInParent<Item>() != item
            )
                continue;
            Mesh m =
                r is SkinnedMeshRenderer skin ? skin.sharedMesh
                : r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var filter)
                    ? filter.sharedMesh
                : null;
            if (m == null)
                continue;
            var b = m.bounds;
            var toWorld = r.transform.localToWorldMatrix;
            for (int i = 0; i < 8; i++)
            {
                var p = toWorld.MultiplyPoint3x4(
                    b.center
                        + new Vector3(
                            (i & 1) == 0 ? -b.extents.x : b.extents.x,
                            (i & 2) == 0 ? -b.extents.y : b.extents.y,
                            (i & 4) == 0 ? -b.extents.z : b.extents.z
                        )
                );
                if (!anyMesh)
                    mesh = new Bounds(p, Vector3.zero);
                else
                    mesh.Encapsulate(p);
                anyMesh = true;
            }
            names.Add(r.name);
        }
        foreach (var col in item.GetComponentsInChildren<Collider>())
        {
            if (!col.enabled || col.isTrigger || col.GetComponentInParent<Item>() != item)
                continue;
            if (!anyCol)
                cols = col.bounds;
            else
                cols.Encapsulate(col.bounds);
            anyCol = true;
        }
        static float Largest(Bounds b) => Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
        bool bounded = anyCol && (!anyMesh || Largest(mesh) > 1.5f * Largest(cols));
        var box = bounded ? cols : mesh;
        float f = HeldItemScale.Factor(item);
        static string Size(Bounds b, float f) =>
            $"{b.size.x * f:0.00} x {b.size.y * f:0.00} x {b.size.z * f:0.00} m";
        note = F(
            $"mesh {(anyMesh ? string.Join("+", names) + " " + Size(mesh, f) : "none")}, colliders {(anyCol ? Size(cols, f) : "none")}, drawn x{f:0.00}, {(bounded ? "colliders used" : "mesh used")}"
        );
        return new Bounds(HeldItemScale.ToVisual(item, box.center), box.size * f);
    }

    /// <summary>
    /// The free hand <paramref name="left"/> at its rest and in front (<see cref="HandFront"/>), and the item it
    /// holds (widened by its drawn radius), outside the carried panel's box in the view, and its laser at rest off
    /// the panel: the always-open panel, drawn over everything, must not hide the hand or what it holds, nor catch
    /// its resting aim and keep the carry Worn (#257). Adds a reason to <paramref name="fails"/> for each miss.
    /// </summary>
    IEnumerator FreeHandClear(bool left, string what, List<string> fails)
    {
        freeItemSource = "no item";
        const int carried = Inventory.PackPanel.CarriedPanel;
        var held = HeldItem();
        var item =
            held != null && held is not Backpack && LocalHold.ItemInLeftHand == left ? held : null;
        var eye = VRRig.Instance.Head;
        for (int pose = 0; pose < 2; pose++)
        {
            string where = pose == 0 ? "at rest" : "in front";
            if (pose == 0)
                yield return StandUp(left);
            else
                yield return MoveTo(left, () => HandFront(left), 0.5f);
            yield return Wait(0.3f);
            var box = ViewBox(carried);
            var hand = ViewAngles(VRRig.Instance.Hand(left).position);
            if (box.Contains(hand))
                fails.Add(
                    F(
                        $"the {what} {Side(left)} hand {where} sits at {hand.x:0}, {hand.y:0} deg, inside {BoxText(box)}"
                    )
                );
            if (item != null)
            {
                // The item as drawn (ItemDrawnBox): its largest half side about its drawn centre. The mainRenderer's
                // world box read an Apple 0.45 x 0.50 m drawn while the shot showed it a fist across.
                var drawn = ItemDrawnBox(item, out freeItemSource);
                var centre = drawn.center;
                float half = Mathf.Max(drawn.size.x, Mathf.Max(drawn.size.y, drawn.size.z)) * 0.5f;
                float radius =
                    Mathf.Atan2(half, Vector3.Distance(centre, eye.position)) * Mathf.Rad2Deg;
                var at = ViewAngles(centre);
                if (
                    at.x + radius > box.xMin
                    && at.x - radius < box.xMax
                    && at.y + radius > box.yMin
                    && at.y - radius < box.yMax
                )
                    fails.Add(
                        F(
                            $"the {item.name} in the {Side(left)} hand {where} ({at.x:0}, {at.y:0} deg, {radius:0.0} deg radius from {freeItemSource}) overlaps {BoxText(box)}"
                        )
                    );
            }
            if (pose == 0 && Panels.HandPanel(left) == carried)
                fails.Add($"the {what} {Side(left)} hand's laser at rest is on the carried panel");
        }
    }

    /// <summary>
    /// A posed wheel's size as the eye sees it, measured on what is drawn: its centre text's smallest em (the copy's
    /// autosize floor, <c>fontSizeMin</c>, times its world scale, from its rect's farthest corner) at least <see
    /// cref="ReadableText.PromptDegrees"/>, and the drawn ring at least <see cref="PackWheelLayout.WheelDegrees"/>
    /// across (0.1 degree slack for the pose's distance passes). Adds a reason to <paramref name="fails"/> for each
    /// miss.
    /// </summary>
    static string WheelSize(int panel, string what, List<string> fails)
    {
        var root = PackWheelView.Root(panel);
        var w = PackWheelView.Wheel(panel);
        if (root == null || w == null || !root.activeInHierarchy)
        {
            fails.Add(what + " not drawn");
            return what + " not drawn";
        }
        var eye = VRRig.Instance.Head.position;
        var rect = (RectTransform)root.transform;
        float distance = Vector3.Distance(rect.position, eye);
        float across = ReadableText.Degrees(rect.rect.width * rect.lossyScale.x, distance);
        var t = w.chosenItemText;
        t.rectTransform.GetWorldCorners(PanelCorners);
        float far = 0f;
        foreach (var p in PanelCorners)
            far = Mathf.Max(far, Vector3.Distance(p, eye));
        float em = ReadableText.Degrees(t.fontSizeMin * t.transform.lossyScale.y, far);
        if (em < ReadableText.PromptDegrees)
            fails.Add(
                F(
                    $"{what} centre text {em:0.00} deg em at its floor ({t.fontSizeMin:0} pt), under {ReadableText.PromptDegrees:0.0}"
                )
            );
        if (across < PackWheelLayout.WheelDegrees - 0.1f)
            fails.Add(
                F(
                    $"{what} {across:0.0} deg across, under the wheel's {PackWheelLayout.WheelDegrees:0.0}"
                )
            );
        return F(
            $"{what} {across:0.0} deg across at {distance:0.00} m, centre text floor {em:0.00} deg em ({t.fontSizeMin:0} pt)"
        );
    }

    /// <summary>
    /// The pointed wheel over <paramref name="pack"/> as the eye sees it, in front of it and clear of the ground
    /// (#257): on the eye's line to the pack's centre within 1 degree, nearer the eye than the pack's nearest solid
    /// collider, and the eye's line to its lower rim meeting no terrain; and (#296)
    /// <see cref="PackPanelPose.PackFraction"/> of the way from the eye to the pack's centre (within 0.01). Adds a
    /// reason to <paramref name="fails"/> for each miss. The opening hand is judged by <see cref="OpenerReach"/>.
    /// </summary>
    static string WheelOverPack(Item pack, List<string> fails)
    {
        var p = Panels.Panel(Inventory.PackPanel.PointedPanel);
        var eye = VRRig.Instance.Head.position;
        float off = Vector3.Angle(p.Position - eye, pack.Center() - eye);
        float wheelAt = Vector3.Distance(p.Position, eye);
        float packAt = DistanceToColliders(pack, eye);
        var rim = p.Position - p.Rotation * Vector3.up * (p.Diameter * 0.5f);
        bool clear =
            HelperFunctions
                .LineCheck(
                    eye,
                    rim,
                    HelperFunctions.LayerType.TerrainMap,
                    0f,
                    QueryTriggerInteraction.Ignore
                )
                .collider == null;
        if (off > 1f)
            fails.Add(F($"pointed wheel {off:0.0} deg off the eye's line to the pack's centre"));
        if (wheelAt >= packAt)
            fails.Add(
                F(
                    $"pointed wheel {wheelAt:0.00} m from the eye, not in front of the pack's {packAt:0.00} m"
                )
            );
        if (!clear)
            fails.Add("the eye's line to the pointed wheel's lower rim meets the ground");
        float frac = wheelAt / Vector3.Distance(pack.Center(), eye);
        if (Mathf.Abs(frac - PackPanelPose.PackFraction) > 0.01f)
            fails.Add(
                F(
                    $"pointed wheel {frac:0.000} of the way to the pack's centre, placed at {PackPanelPose.PackFraction:0.00}"
                )
            );
        return F(
            $"pointed wheel over the pack ({off:0.0} deg off), {wheelAt:0.00} m against the pack's {packAt:0.00} m, {frac:0.00} of the way out, rim {(clear ? "clear" : "in the ground")}"
        );
    }

    /// <summary>
    /// The hand that just opened the pointed wheel by pointing, <paramref name="opener"/>, still pointing (#296): its
    /// aim origin must lie before the wheel's plane on the eye's side, as its laser must start to pick a slice (Core
    /// <c>PackWheelLayout.Pick</c>). The note gives that hand's distance and direction to the wheel. Judged against
    /// the drawn wheel: the panel opens in Update but is posed in LateUpdate, so read before that it still holds its
    /// last pose (the origin before the first). Adds a reason to <paramref name="fails"/> on a miss, and an unposed
    /// wheel is one.
    /// </summary>
    static string OpenerReach(bool opener, List<string> fails)
    {
        var root = PackWheelView.Root(Inventory.PackPanel.PointedPanel);
        if (
            !Panels.Panel(Inventory.PackPanel.PointedPanel).Open
            || root == null
            || !root.activeInHierarchy
        )
        {
            fails.Add(
                $"the pointed wheel the {Side(opener)} hand opened is not posed and drawn yet, so its aim cannot be judged"
            );
            return "wheel unposed";
        }
        var wheel = root.transform;
        // The wheel's forward points from the eye (AtPack); a laser starting on the eye's side of its plane can hit it.
        var aim = VRRig.Instance.Aim(opener);
        float gap = Vector3.Dot(wheel.forward, wheel.position - aim.position);
        if (gap <= 0f)
            fails.Add(
                F(
                    $"the {Side(opener)} hand that opened the pointed wheel aims from {-gap:0.00} m past its plane"
                )
            );
        return F(
            $"the {Side(opener)} opener's aim {Vector3.Distance(aim.position, wheel.position):0.00} m from the pointed wheel's centre, {gap:0.00} m before its plane, {Vector3.Angle(aim.forward, wheel.position - aim.position):0} deg off its ray"
        );
    }

    // ---------------------------------------------------------------- vr.589

    /// <summary>
    /// vr.589's handoff part (#257): with the wheel closed, B opens it on <paramref name="pack"/> while A is parked,
    /// then A goes straight to pocket 0's Take slice, never pointed at the pack. The wheel hangs well in front of the
    /// pack, so A's aim must be more than <see cref="PackDrop.PointAcquire"/> off the pack's centre. With B parked
    /// away, A's laser alone must keep the wheel open past both graces, A owning and holding it, still on the slice. B
    /// goes back where it was after.
    /// </summary>
    IEnumerator StraightToSlicePart(bool a, Item pack, List<string> notes)
    {
        const int pointed = Inventory.PackPanel.PointedPanel;
        bool b = !a;
        int ha = a ? 0 : 1;
        var bPosition = Script(b).Position;
        var bRotation = Script(b).Rotation;
        // Both hands up and ahead, armed on no pack, until the wheel closes: A must not be engaged from before.
        void Park(bool hand)
        {
            HeadFrame(out var head, out var forward, out var right);
            SetHand(
                hand,
                head + (forward * 0.3f) + (Vector3.up * 0.3f) + (right * (hand ? -0.15f : 0.15f))
            );
        }
        Park(a);
        Park(b);
        yield return UntilPack(
            () => Panels.PointedPack == null,
            1f,
            "the pointed wheel stayed open with both hands parked up and ahead"
        );
        if (!stepOk)
            yield break;
        yield return PointAtPack(b, () => pack.Center(), pack);
        if (!stepOk)
            yield break;
        // Judged now, while B still points: B goes back to its rest before the wheel's other judges. PointAtPack returns
        // on the frame the wheel opens, before LateUpdate poses and draws it; the end of the frame has both.
        yield return new WaitForEndOfFrame();
        var reachFails = new List<string>();
        string reach = OpenerReach(b, reachFails);
        if (reachFails.Count > 0)
        {
            Fail(string.Join("; ", reachFails));
            yield break;
        }
        yield return AimRow(a, pointed, 0, RowAct.Take);
        if (!stepOk)
            yield break;
        // The pack arms a hand at its centre's angle or when the hand's ray hits it (PackPanel.Offer): neither may hold.
        var aim = VRRig.Instance.Aim(a);
        float off = Vector3.Angle(aim.forward, pack.Center() - aim.position);
        bool rayHits =
            HandAim.FirstHit(
                Character.localCharacter,
                aim.position,
                aim.forward,
                PackDrop.PointSearch + 1f,
                out var hit,
                QueryTriggerInteraction.Ignore
            ) && ReferenceEquals(hit.collider.GetComponentInParent<Item>(), pack);
        if (off <= PackDrop.PointAcquire || rayHits)
        {
            Fail(
                F(
                    $"setup failed: A's aim on the slice is {off:0.0} deg off the pack's centre (a pack arms within {PackDrop.PointAcquire:0}), its ray on the pack {rayHits}, so the pass shows nothing"
                )
            );
            yield break;
        }
        Park(b);
        // Past B's pick grace and the wheel's (ReachOut.Grace each) and A's dwell.
        yield return Wait(1f);
        bool open = ReferenceEquals(Panels.PointedPack, pack);
        int owner = Panels.PointHand;
        bool holds = Panels.HoldsPointed(ha);
        int row = Panels.HandRow(a);
        Script(b).Position = bPosition;
        Script(b).Rotation = bRotation;
        if (!open || owner != ha || !holds || row != 0)
        {
            Fail(
                F(
                    $"B opened the wheel and left; A's laser on slice 0 ({off:0.0} deg off the pack's centre) did not keep it: open {open}, owner {owner}, A holds {holds}, A's row {row}: "
                ) + PackNote()
            );
            yield break;
        }
        notes.Add(
            F(
                $"{Side(a)}: B opened the wheel ({reach}), A straight to its slice {off:0.0} deg off the pack's centre kept it after B left"
            )
        );
    }

    /// <summary>
    /// vr.589's prompt part: with the panel on, a ground pack on the head's interact ray reads the game's PICKUP
    /// (InventoryPatches.PickupText) and, as any plain pickup (vr.121), that text hides with <c>UI.TargetNames</c> off
    /// (TargetPrompt) and shows with it on.
    /// </summary>
    IEnumerator GroundPackPromptPart(Backpack prefab, List<string> notes)
    {
        // Nothing carried or held from an earlier step: the hover is the head's, on the ground pack alone.
        yield return ClearBack();
        yield return DropHeld();
        ClearGroundPacks();
        // The game's pick is the head's only while no hand aims it (InteractPatches.Raycasts moves the cast to a
        // pointing hand, PhysicalInteraction.AimHand): an earlier step's hands left there aimed it at open air.
        yield return StandUp(true);
        yield return StandUp(false);
        yield return UntilPack(
            () => PhysicalInteraction.AimHand < 0,
            1f,
            "a hand still aims the interact ray with both hands open at rest"
        );
        if (!stepOk)
            yield break;
        var head = VRRig.Instance.Head;
        var pack = SpawnPack(prefab, 0.8f);
        if (pack == null)
            yield break;
        var verbText = GUIManager.instance.interactPromptText;
        var names = UI.Spatial.SpatialFeature.Settings.TargetNames;
        bool namesWas = names.Value;
        // Put back after the step, a timeout too (Restoring): Guard never runs a dropped step's finally.
        names.Value = false;
        bodyRestore += () => names.Value = namesWas;
        bool Hovered() => ReferenceEquals(Interaction.instance.currentHovered, pack);
        bool Active() => verbText.gameObject.activeInHierarchy;
        float Alpha() => verbText.canvasRenderer.GetAlpha();
        string Terms() =>
            F(
                $"hovered {Label(Interaction.instance.currentHovered)} (the pack {Hovered()}), text active {Active()}, alpha {Alpha():0.00}, '{verbText.text}'; aim hand {PhysicalInteraction.AimHand}, grab target {Label(PhysicalInteraction.GrabTarget)}, {(pack != null ? $"pack centre {Vector3.Distance(pack.Center(), head.position):0.00} m from the head" : "the pack destroyed")}"
            );
        // Each sample polled with the pack held on the head's ray: the hover must be the pack's for the text's state
        // to say anything (an inactive text reads hidden whatever hovers). Hidden must hold 0.4 s of hover, so the
        // frame the hover lands, before the game shows the prompt, does not count; up to 5 s, the hover included.
        // Frames the pack was hovered, and hovered with the text drawn: a failure tells a hover that never landed
        // from one that flickered or held with the text shown.
        bool hidden = false;
        int frames = 0,
            hoveredFrames = 0,
            drawnFrames = 0;
        for (float until = Now + 5f, since = Now; Now < until && !hidden; )
        {
            HoldOnHeadRay(pack, head);
            yield return null;
            frames++;
            bool drawn = Active() && Alpha() > 0.001f;
            if (Hovered())
            {
                hoveredFrames++;
                if (drawn)
                    drawnFrames++;
            }
            if (!Hovered() || drawn)
                since = Now;
            hidden = Now - since >= 0.4f;
        }
        if (!hidden)
        {
            names.Value = namesWas;
            Fail(
                "a ground pack's PICKUP text is not hidden with UI.TargetNames off and the panel on: "
                    + Terms()
                    + F(
                        $"; the pack hovered {hoveredFrames} of {frames} frames, {drawnFrames} with the text drawn"
                    )
            );
            yield break;
        }
        names.Value = true;
        // Active too: a CanvasRenderer of a prompt the game never showed still reads alpha 1.
        bool shown = false;
        for (float until = Now + 2f; Now < until && !shown; )
        {
            HoldOnHeadRay(pack, head);
            yield return null;
            shown = Hovered() && Active() && Alpha() >= 0.99f;
        }
        string text = verbText.text;
        string terms = Terms();
        names.Value = namesWas;
        notes.Add(
            $"ground pack prompt: names off hidden {hidden}, names on shown {shown} '{text}'"
        );
        if (
            !shown
            || !string.Equals(text, LocalizedText.GetText("PICKUP"), StringComparison.Ordinal)
        )
            Fail(
                $"a ground pack's prompt with UI.TargetNames on is not the shown PICKUP ('{LocalizedText.GetText("PICKUP")}'): "
                    + terms
            );
        ClearGroundPacks();
    }

    /// <summary>
    /// vr.589, in each hand: a ground Backpack with an Apple pointed at from 1.5 m opens its wheel; an empty hand
    /// takes into itself, and with the other hand holding an item the take goes to the belt. At 3 m no panel opens.
    /// A fallback interact on a ground pack with both hands empty picks it up and never opens the wheel. #253: with an
    /// Apple in the other hand and the back empty, the fallback interact carries the pack Worn in the gripping hand;
    /// the Apple dropped, the carry goes Held with the grip still closed, and a release in front drops the pack. With a
    /// pack already worn the fallback interact refuses with the whole BackTaken cue (#400) and the ground pack stays. The
    /// pointed wheel is drawn as vanilla's, with its Wear slice, and the laser on pocket 0 shows vanilla's TAKEITEM
    /// text. Last, <see cref="WearSlicePart"/>. First, <see cref="GroundPackPromptPart"/>.
    /// </summary>
    IEnumerator GroundPanelStep()
    {
        var c = Character.localCharacter;
        var prefab = PackPrefab(BackpackSlot.BackpackType.Backpack);
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        var other = FindItem(SandboxActions.Items, "Bandages");
        if (prefab == null || apple == null || other == null)
        {
            Fail("needs a Backpack, an Apple and Bandages");
            yield break;
        }
        if (!PackHold.PanelOn)
        {
            stepSkip = "Inventory.PackPanel off";
            yield break;
        }
        const int pointed = Inventory.PackPanel.PointedPanel;
        var rig = VRRig.Instance;
        var notes = new List<string>();
        yield return GroundPackPromptPart(prefab, notes);
        if (!stepOk)
            yield break;
        foreach (bool a in new[] { true, false })
        {
            bool b = !a;
            ClearGroundPacks();
            yield return ClearBack();
            EmptyHotbar(c);
            var pack = SpawnPack(prefab, 1.5f);
            if (pack == null)
                yield break;
            yield return Wait(0.8f);
            yield return GiveTo(a, apple);
            if (!stepOk)
                yield break;
            pack.Stash(c, 0);
            yield return UntilPack(
                () => HeldItem() == null,
                2f,
                "the Apple was not stashed in the ground pack"
            );
            Script(a).Grip = 0f;
            yield return Wait(0.8f);

            // An empty hand takes into itself, after B opened the wheel and A went straight to the slice.
            yield return StraightToSlicePart(a, pack, notes);
            if (!stepOk)
                yield break;
            // As vanilla's: the Wear slice with the Backpack's icon, pocket 0 the Apple; A's laser there hovers it
            // with vanilla's TAKEITEM text. The same scene and hover as the flat reference shot 04c-flat-pack-wheel.
            var sizeFails = new List<string>();
            string size = WheelShows(pointed, sizeFails);
            if (sizeFails.Count > 0)
            {
                Fail(string.Join("; ", sizeFails));
                yield break;
            }
            yield return WheelHover(
                pointed,
                1,
                TakeText(pack.GetData<BackpackData>(DataEntryKey.BackpackData), 0),
                "A's laser on the Apple's slice"
            );
            if (!stepOk)
                yield break;
            string groundText = TakeText(pack.GetData<BackpackData>(DataEntryKey.BackpackData), 0);
            size += "; " + CentreTextShown(pointed, groundText, "pointed wheel before", sizeFails);
            yield return ShotAt($"vr-589-ground-wheel-{Side(a)}", Panels.Panel(pointed).Position);
            size += "; " + CentreTextShown(pointed, groundText, "pointed wheel", sizeFails);
            var groundCentre = PackWheelView.Wheel(pointed).chosenItemText;
            size +=
                "; "
                + Readable(
                    "pointed wheel text",
                    groundCentre,
                    (groundCentre.transform.position - VRRig.Instance.Head.position).normalized,
                    sizeFails
                );
            size += "; " + WheelSize(pointed, "pointed wheel", sizeFails);
            size += "; " + WheelOverPack(pack, sizeFails);
            if (sizeFails.Count > 0)
            {
                Fail(string.Join("; ", sizeFails));
                yield break;
            }
            yield return GripTo(a, 1f, 0.1f);
            yield return UntilPack(
                () => Holding(apple) && LocalHold.ItemInLeftHand == a,
                4f,
                "the take from the ground pack did not bring the Apple into the gripping hand"
            );
            if (!stepOk)
                yield break;
            // Put back, into pocket 1: a release on the row it came from keeps it in hand (PackPanel.EndPress).
            yield return AimRow(a, pointed, 1, RowAct.Put);
            if (!stepOk)
                yield break;
            yield return ReleaseOnRow(a, pointed, 1);
            yield return UntilPack(
                () => HeldItem() == null,
                2f,
                "the Apple did not go back into the ground pack"
            );
            if (!stepOk)
                yield break;
            yield return Wait(0.8f);

            // The other hand holds an item: the take goes to the belt.
            yield return GiveTo(b, other);
            if (!stepOk)
                yield break;
            // The wheel is still open, so at 72 fps the grip came 0.12 s after the give, inside the game's pickup cooldown
            // after a switch (0.25 s, Item.cs:580), and the take was rightly refused as too soon (b64).
            yield return Wait(0.3f);
            yield return PointAtPack(a, () => pack.Center(), pack);
            yield return AimRow(a, pointed, 1, RowAct.Take);
            if (!stepOk)
                yield break;
            yield return GripTo(a, 1f, 0.1f);
            bool Belted()
            {
                foreach (var s in c.player.itemSlots)
                {
                    if (s != null && !s.IsEmpty() && s.prefab.itemID == apple.itemID)
                        return true;
                }
                return false;
            }
            yield return UntilPack(
                () => Belted() && Holding(other) && LocalHold.ItemInLeftHand == b,
                4f,
                "with the other hand holding Bandages the take did not go to the belt"
            );
            if (!stepOk)
                yield break;
            Script(a).Grip = 0f;
            yield return DropHeld();
            EmptyHotbar(c);

            // 3 m: no panel.
            rig.RotateYaw(90f);
            yield return Wait(0.5f);
            var far = SpawnPack(prefab, 3f);
            if (far == null)
                yield break;
            yield return Wait(0.8f);
            bool farOpened = false;
            for (float until = Now + 1.2f; Now < until; )
            {
                PointAt(a, far.Center());
                farOpened |= ReferenceEquals(Panels.PointedPack, far);
                yield return null;
            }
            if (farOpened)
            {
                Fail(
                    F(
                        $"a pack {Vector3.Distance(c.Head, far.Center()):0.00} m away opened its panel"
                    )
                );
                yield break;
            }
            rig.RotateYaw(-90f);
            yield return StandUp(a);
            yield return Wait(0.5f);

            // The fallback interact with both hands empty: picked up, never the wheel.
            bool wheel = false;
            yield return FallbackGrip(a, pack);
            if (!stepOk)
                yield break;
            for (float until = Now + 3f; Now < until && !BackFilled(c); )
            {
                wheel |= c.data.usingBackpackWheel;
                yield return null;
            }
            wheel |= c.data.usingBackpackWheel;
            EndGlance();
            if (!BackFilled(c) || wheel)
            {
                Fail(
                    $"the fallback interact on the ground pack: back filled {BackFilled(c)}, wheel opened {wheel}: "
                        + PackNote()
                );
                yield break;
            }
            Script(a).Grip = 0f;
            yield return Wait(0.5f);

            // #253: an Apple in B, the back empty, A's fallback interact carries it Worn.
            yield return ClearBack();
            // The 3 m pack and the dropped Bandages still lie about: a rig run's head hovered another Backpack(Clone)
            // here, never this one. Only this part's pack on the ground, so the hover can only land on it.
            SweepNewItems();
            yield return Wait(0.3f);
            var pack2 = SpawnPack(prefab, PropSetOut + 0.3f);
            if (pack2 == null)
                yield break;
            yield return Wait(0.8f);
            yield return GiveTo(b, apple);
            if (!stepOk)
                yield break;
            // B's Apple kept away from A's grip: within 0.2 m of A's hand (0.25 m of its second grip) A's grip joins
            // the Apple before the interact fallback is asked (GripIntent.OnPress; an earlier rig run read R grip
            // SecondHand here). It goes out wide on B's side here, then FallbackGrip parks B up and out on that side
            // for the hover and the grip, and leaves it there: a later part that wants B at rest moves it.
            LookAtPoint(pack2.Center());
            yield return Wait(0.4f);
            HeadFrame(out var turnedHead, out var turnedForward, out var turnedRight);
            yield return MoveTrack(
                b,
                turnedHead
                    + ((b ? -turnedRight : turnedRight) * 0.45f)
                    + (turnedForward * 0.2f)
                    + (Vector3.down * 0.3f),
                0.4f
            );
            yield return FallbackGrip(a, pack2);
            if (!stepOk)
                yield break;
            string appleAtGrip = "the Apple at the grip" + HeldToHands(HeldItem());
            yield return UntilPack(
                () => WornCarry(c, a) && Holding(apple) && LocalHold.ItemInLeftHand == b,
                3f,
                $"#253: the fallback interact beside the Apple did not carry the pack Worn in that hand ({appleAtGrip})"
            );
            EndGlance();
            if (!stepOk)
                yield break;
            // The Apple dropped, the carry goes Held with A's grip still closed: a release in front drops it.
            yield return DropHeld();
            yield return UntilPack(
                () => HeldCarry(c, a),
                2.5f,
                "the carry did not go Held after the Apple left"
            );
            if (!stepOk)
                yield break;
            yield return SlowOpenAt(a, () => ChestFront());
            yield return UntilPack(
                () => !BackFilled(c),
                2f,
                "the Held pack (switched with the grip closed) did not drop on a release in front"
            );
            if (!stepOk)
                yield break;
            yield return Wait(0.8f);

            // A pack worn: the fallback interact refuses with BackTaken (#400) and the ground pack stays. The #253 part's
            // pack and Apple lie in front first: removed, or the interact picks the Apple up.
            SweepNewItems();
            yield return WearNew(prefab);
            var pack3 = SpawnPack(prefab, PropSetOut + 0.3f);
            if (pack3 == null)
                yield break;
            yield return Wait(0.8f);
            yield return FallbackGrip(a, pack3, close: false);
            if (!stepOk)
                yield break;
            float mark = CueMark();
            yield return GripTo(a, 1f, 0.1f);
            // BackTaken is no haptic-only reason (CueBudget.HapticOnly): the whole cue, as the Wear slice's.
            yield return ExpectCue(a, DenyReason.BackTaken, mark, 1.5f, seen: false);
            EndGlance();
            Script(a).Grip = 0f;
            if (!stepOk)
                yield break;
            if (pack3 == null || pack3.itemState != ItemState.Ground)
            {
                Fail("the refused fallback interact took the ground pack");
                yield break;
            }
            yield return StandUp(a);
            yield return WearSlicePart(a, prefab);
            if (!stepOk)
                yield break;
            notes.Add(
                $"{Side(a)}: {size}; took into the hand and to the belt, no panel at 3 m, fallback picks up without the wheel, #253 carry Worn ({appleAtGrip}) then Held and dropped, BackTaken with a pack worn; the Wear slice wore a ground pack with no carry, and refused BackTaken with one worn"
            );
        }
        // Last, after both hands' panel-on parts, so they run as before: #253 with the panel off.
        foreach (bool a in new[] { true, false })
        {
            yield return PanelOffFallbackPart(a, prefab, apple, notes);
            if (!stepOk)
                yield break;
        }
        yield return ClearBack();
        stepNote = string.Join("; ", notes);
    }

    /// <summary>
    /// vr.589's panel-off part for hand <paramref name="a"/> (#253, d533764a): with <c>Inventory.PackPanel</c> off
    /// (put back after the part, and after a timeout through <see cref="bodyRestore"/>), the back empty, an Apple in
    /// B and a Backpack on the ground, A's fallback grip on it must open the game's own backpack wheel within 1.5 s
    /// (<c>usingBackpackWheel</c>; Interaction.cs:111-124 calls Backpack.Interact, Backpack.cs:34-36), with no cue
    /// at A, the pack still on the ground and the Apple still in B. Opening the grip must close the wheel within 1.5 s
    /// (BackpackWheel.cs:96-100) with the Apple still in B: no slice was aimed at.
    /// </summary>
    IEnumerator PanelOffFallbackPart(bool a, Backpack prefab, Item apple, List<string> notes)
    {
        bool b = !a;
        var c = Character.localCharacter;
        if (!Plugin.Settings.TryGetEntry<bool>("Inventory", "PackPanel", out var panel))
        {
            Fail("no Inventory.PackPanel setting");
            yield break;
        }
        bool was = panel.Value;
        // Put back at the part's end, and after a failed or timed-out step (Restoring): Guard never runs its finally.
        bodyRestore += () => panel.Value = was;
        yield return ClearBack();
        SweepNewItems();
        EmptyHotbar(c);
        panel.Value = false;
        yield return null;
        var pack = SpawnPack(prefab, PropSetOut + 0.3f);
        if (pack == null)
            yield break;
        yield return Wait(0.8f);
        yield return GiveTo(b, apple);
        if (!stepOk)
            yield break;
        // B out wide on its own side, as for the #253 carry part: near A's grip it would join the Apple instead.
        LookAtPoint(pack.Center());
        yield return Wait(0.4f);
        HeadFrame(out var head, out var forward, out var right);
        yield return MoveTrack(
            b,
            head + ((b ? -right : right) * 0.45f) + (forward * 0.2f) + (Vector3.down * 0.3f),
            0.4f
        );
        yield return FallbackGrip(a, pack, close: false);
        if (!stepOk)
            yield break;
        float mark = CueMark();
        yield return GripTo(a, 1f, 0.1f);
        string State() =>
            F(
                $"panel off, wheel in use {c.data.usingBackpackWheel}, the pack {(pack != null ? pack.itemState.ToString() : "gone")}, the Apple held {Holding(apple)} in the {(LocalHold.ItemInLeftHand ? "left" : "right")} hand, back filled {BackFilled(c)}"
            );
        yield return WaitFor(() => c.data.usingBackpackWheel, 1.5f);
        if (!c.data.usingBackpackWheel)
            Fail(
                "#253 panel off: the fallback grip on a ground pack did not open the game's backpack wheel within 1.5 s ("
                    + State()
                    + "): "
                    + PackNote()
            );
        else
            yield return ExpectNoCue(a, mark, 0f);
        EndGlance();
        string opened = State();
        bool KeptApart() =>
            pack != null
            && pack.itemState == ItemState.Ground
            && Holding(apple)
            && LocalHold.ItemInLeftHand == b;
        if (stepOk && !KeptApart())
            Fail("#253 panel off: the wheel's grip moved the pack or the Apple (" + opened + ")");
        Script(a).Grip = 0f;
        if (stepOk)
        {
            yield return WaitFor(() => !c.data.usingBackpackWheel, 1.5f);
            if (c.data.usingBackpackWheel)
                Fail(
                    "#253 panel off: the game's wheel did not close within 1.5 s of the grip opening ("
                        + State()
                        + ")"
                );
        }
        if (stepOk && !KeptApart())
            Fail("#253 panel off: the wheel's close moved the pack or the Apple (" + State() + ")");
        if (!stepOk)
            yield break;
        panel.Value = was;
        yield return null;
        yield return DropHeld();
        SweepNewItems();
        yield return StandUp(a);
        notes.Add(
            $"{Side(a)} panel off: the fallback grip opened the game's wheel with no cue ({opened}), closed on release"
        );
    }

    /// <summary>
    /// vr.589's Wear part for hand <paramref name="a"/>: the back emptied, both hands empty and a Backpack 1.5 m
    /// ahead, A's laser on its Wear slice reads vanilla's WEAR text; A's grip puts it on the back within 3 s through
    /// the game's pickup (D3): the ground pack gone, no carry, nothing in either hand, the pointed wheel closed. With
    /// that pack worn, a second ground Backpack's Wear grip gets the BackTaken cue at A (new since the grip) and
    /// leaves the back slot and that pack as they were.
    /// </summary>
    IEnumerator WearSlicePart(bool a, Backpack prefab)
    {
        var c = Character.localCharacter;
        const int pointed = Inventory.PackPanel.PointedPanel;
        SweepNewItems();
        yield return ClearBack();
        yield return DropHeld();
        Script(true).Grip = Script(false).Grip = 0f;
        yield return StandUp(true);
        yield return StandUp(false);
        var pack = SpawnPack(prefab, 1.5f);
        if (pack == null)
            yield break;
        yield return Wait(0.8f);
        yield return PointAtPack(a, () => pack.Center(), pack);
        if (!stepOk)
            yield break;
        yield return AimRow(a, pointed, Panels.Panel(pointed).Rows - 1, RowAct.Wear);
        if (!stepOk)
            yield break;
        yield return WheelHover(
            pointed,
            PackWheelView.WearSlice,
            WearText(pack.backpackType),
            "A's laser on the Wear slice"
        );
        if (!stepOk)
            yield break;
        yield return GripTo(a, 1f, 0.1f);
        yield return UntilPack(
            () =>
                BackFilled(c)
                && c.player.backpackSlot.prefab is Backpack worn
                && worn.backpackType == BackpackSlot.BackpackType.Backpack
                && (pack == null || !pack.gameObject.activeInHierarchy)
                && !Carrier.Active
                && HeldItem() == null
                && !Panels.Panel(pointed).Open,
            3f,
            "the Wear slice's grip did not put the pack on the back with no carry and the wheel closed"
        );
        if (stepOk)
        {
            // Still no carry 0.5 s on, the grip held: none started late.
            yield return Wait(0.5f);
            if (!BackFilled(c) || Carrier.Active || HeldItem() != null)
                Fail("a carry or held item came after the Wear slice's grip: " + PackNote());
        }
        Script(a).Grip = 0f;
        if (!stepOk)
            yield break;
        yield return Wait(0.5f);

        // Worn: a second pack's Wear slice refuses with BackTaken, nothing moved.
        var backData = c.player.backpackSlot.data;
        var second = SpawnPack(prefab, 1.5f);
        if (second == null)
            yield break;
        yield return Wait(0.8f);
        yield return PointAtPack(a, () => second.Center(), second);
        if (!stepOk)
            yield break;
        yield return AimRow(a, pointed, Panels.Panel(pointed).Rows - 1, RowAct.Wear);
        if (!stepOk)
            yield break;
        yield return WaitFor(() => Panels.HandVerdict(a) == DenyReason.BackTaken, 0.5f);
        if (Panels.HandVerdict(a) != DenyReason.BackTaken)
        {
            Fail($"the Wear slice with a pack worn reads {Panels.HandVerdict(a)}, not BackTaken");
            yield break;
        }
        float mark = CueMark();
        yield return GripTo(a, 1f, 0.1f);
        yield return Wait(0.5f);
        Script(a).Grip = 0f;
        yield return ExpectCue(a, DenyReason.BackTaken, mark, 1.5f, seen: false);
        if (!stepOk)
            yield break;
        if (
            Panels.LastRefusal != DenyReason.BackTaken
            || !ReferenceEquals(c.player.backpackSlot.data, backData)
            || second == null
            || !second.gameObject.activeInHierarchy
            || second.itemState != ItemState.Ground
        )
        {
            Fail(
                $"the refused Wear grip: refusal {Panels.LastRefusal}, back slot kept {ReferenceEquals(c.player.backpackSlot.data, backData)}, second pack on the ground {second != null && second.gameObject.activeInHierarchy && second.itemState == ItemState.Ground}: "
                    + PackNote()
            );
            yield break;
        }
        yield return StandUp(a);
        ClearGroundPacks();
    }

    // ---------------------------------------------------------------- vr.590

    /// <summary>
    /// vr.590's Occupied part: a friend's pack this client draws in their hand (its worn view hidden, PackPeerView)
    /// opens no panel when the social hold's cast finishes (<see cref="Inventory.PackPanel.OpenFor"/>), and that hand
    /// gets the whole Occupied cue, kept although the budget lists Occupied (the finished cast opened nothing). A solo
    /// run has no friend: the local worn pack stands in, its view hidden for the call, with an inactive stand-in
    /// character as the one whose cast finished.
    /// </summary>
    IEnumerator OccupiedPart(Backpack prefab, List<string> notes)
    {
        var c = Character.localCharacter;
        yield return DropHeld();
        yield return WearNew(prefab);
        var worn =
            c.refs.backpackHandler != null ? c.refs.backpackHandler.activeBackpackVisuals : null;
        if (worn == null || worn.view == null)
        {
            Fail("Occupied: no worn pack visuals");
            yield break;
        }
        var fake = new GameObject("PeakXR_TestInteractor");
        fake.SetActive(false);
        var other = fake.AddComponent<Character>();
        bool viewWas = worn.view.activeSelf;
        OnRestore(() =>
        {
            if (worn != null && worn.view != null)
                worn.view.SetActive(viewWas);
            Object.Destroy(fake);
        });
        // No pointed panel left from WearNew's ground pack or an earlier part: what opens after the call is OpenFor's.
        ClearGroundPacks();
        yield return StandUp(true);
        yield return StandUp(false);
        var p = Panels.Panel(Inventory.PackPanel.PointedPanel);
        yield return UntilPack(
            () => !p.Open,
            1f,
            "Occupied: the pointed panel stayed open with no ground pack and both hands at rest"
        );
        if (!stepOk)
            yield break;
        UI.Affordances.Affordance.ResetGate();
        float mark = CueMark();
        int before = UI.Affordances.Affordance.Count;
        // In one frame: the game's LateUpdate shows the view again (CharacterBackpackHandler.cs:77).
        worn.view.SetActive(false);
        Panels.OpenFor(worn, other);
        worn.view.SetActive(viewWas);
        // An accepted cast only queues the pick (PackPanel.OpenFor's forcedPick), which TickPoint opens on a later
        // frame and keeps 1.5 s: watched for a while, on this wearer's pack only.
        bool OnWearer() =>
            p.Open && (ReferenceEquals(p.Wearer, c) || ReferenceEquals(p.Visuals, worn));
        bool opened = OnWearer();
        for (float until = Now + 0.3f; Now < until && !opened; )
        {
            yield return null;
            opened = OnWearer();
        }
        if (UI.Affordances.Affordance.Count == before)
        {
            Fail("Occupied: the hidden pack's finished cast gave no refusal");
            yield break;
        }
        bool hand = UI.Affordances.Affordance.LastLeft;
        yield return ExpectCue(hand, DenyReason.Occupied, mark, 1f, seen: false);
        if (stepOk && opened)
            Fail("Occupied: a panel opened on a pack drawn in a friend's hand");
        if (stepOk)
            notes.Add($"Occupied at the {Side(hand)} hand: {cueNote}");
        yield return ClearBack();
    }

    /// <summary>
    /// vr.590, in each hand: the refusals of the panel and the carry, each with nothing moved and the laser's dot red
    /// on the row (<see cref="Inventory.PackPanel.HandVerdict"/>): PocketFull, CantHolster and PackFull on the carried
    /// panel; BackTaken for a ground grip with the back full (#400) and PocketsFull for a take with the belt full beside
    /// a held item.
    /// The arrival hand: an item lands in the hand that does not carry, the pack in the one that does. Held X
    /// (<see cref="VRAction.Backpack"/>) starts a Held carry with its panel, which a release in front drops; Held X
    /// again while Held puts it away and ends the carry. A pass-out in Worn drops the pack within 1 m of the stand-in.
    /// A climb ends a Held carry, and a shoulder grip while climbing is NotWhileClimbing. A climb ends a Worn carry
    /// too: the item hand puts its item into the carried panel and grips the wall inside the 1 s idle
    /// (<see cref="PackCarry.IdleSeconds"/>), before the pack would come into the carrying hand; a pocketable pack stays
    /// worn with slot 3 not selected, any other drops (<see cref="CarryAct.DropBelow"/>). Then
    /// <see cref="OccupiedPart"/>.
    /// </summary>
    IEnumerator PanelRefusalsStep()
    {
        var c = Character.localCharacter;
        var prefab = PackPrefab(BackpackSlot.BackpackType.Backpack);
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        var filler = FindItem(SandboxActions.Items, "Bandages");
        if (prefab == null || apple == null || filler == null || PackBodySlot() < 0)
        {
            Fail("needs a Backpack, an Apple, Bandages and body slots");
            yield break;
        }
        if (!PackHold.PanelOn)
        {
            stepSkip = "Inventory.PackPanel off";
            yield break;
        }
        const int carried = Inventory.PackPanel.CarriedPanel;
        const int pointed = Inventory.PackPanel.PointedPanel;
        var notes = new List<string>();
        // Open ground ahead and on both sides: an item given into a hand beside a climbable wall was a climb, not a
        // grip on the item (after11, master's spot).
        if (
            !ClearHeading(c, VRRig.Instance, out float clearTurn, out string walls, bothSides: true)
        )
        {
            SetupFailed("no heading with open ground ahead and on both sides: " + walls);
            yield break;
        }
        VRRig.Instance.RotateYaw(clearTurn);
        yield return Wait(0.5f);
        // The pass note's take from the pointed ground pack: the hand's reach to it, and whether the grip skipped it.
        float takeReach = -1f;
        bool takeSkipped = false;

        IEnumerator Refused(bool left, int panel, int row, RowAct act, DenyReason want, string what)
        {
            yield return AimRow(left, panel, row, act);
            if (!stepOk)
                yield break;
            yield return WaitFor(() => Panels.HandVerdict(left) == want, 0.5f);
            if (Panels.HandVerdict(left) != want)
            {
                Fail($"{what}: the row reads {Panels.HandVerdict(left)}, not {want} (no red dot)");
                yield break;
            }
            var heldBefore = HeldItem();
            float mark = CueMark();
            if (act == RowAct.Take)
            {
                if (panel == pointed && Panels.PointedPack is Item pk)
                    takeReach = DistanceToColliders(pk, VRRig.Instance.Hand(left).position);
                yield return GripTo(left, 1f, 0.1f);
                if (panel == pointed)
                    takeSkipped = PhysicalInteraction.LastGripSkippedPack;
                yield return Wait(0.5f);
                Script(left).Grip = 0f;
            }
            else
                yield return ReleaseOnRow(left, panel, row);
            yield return ExpectCue(left, want, mark, 1.5f, seen: false);
            if (stepOk && HeldItem() != heldBefore)
                Fail(
                    $"{what}: the refused {act} moved {(heldBefore != null ? heldBefore.name : "nothing")}"
                );
            // The refused put leaves the item in the open hand: closed on it again.
            if (act != RowAct.Take)
                yield return GripTo(left, 1f, 0.1f);
        }

        foreach (bool a in new[] { true, false })
        {
            takeReach = -1f;
            takeSkipped = false;
            bool b = !a;
            ClearGroundPacks();
            EmptyHotbar(c);
            // The carried panel: pocket 0 filled, the Apple in B, A carrying Worn.
            yield return WearNew(prefab);
            yield return GiveTo(b, filler);
            if (!stepOk)
                yield break;
            c.refs.backpackHandler.StashInBackpack(c, 0);
            yield return UntilPack(() => HeldItem() == null, 2f, "Bandages not pre-stashed");
            // Arrival hand: Held in A, an item asked for A lands in B; the pack back in A.
            Script(b).Grip = 0f;
            yield return ShoulderGrip(a);
            yield return UntilPack(() => HeldCarry(c, a), 2f, "the take-off is not Held");
            if (!stepOk)
                yield break;
            // The carrying hand in front, where a player holds the pack while the other points at its panel.
            yield return MoveTo(a, () => HandFront(a), 0.5f);
            SandboxActions.GiveItem(apple, a);
            yield return UntilPack(
                () => Holding(apple) && LocalHold.ItemInLeftHand == b && WornCarry(c, a),
                5f,
                "an item asked for the carrying hand did not land in the other one"
            );
            if (!stepOk)
                yield break;
            spawned.Add(HeldItem().gameObject);
            yield return GripTo(b, 1f, 0.1f);

            yield return Refused(
                b,
                carried,
                0,
                RowAct.Put,
                DenyReason.PocketFull,
                "a filled pocket"
            );
            if (!stepOk)
                yield break;
            var held = HeldItem();
            bool canBackpack = held.UIData.canBackpack;
            held.UIData.canBackpack = false;
            OnRestore(() =>
            {
                if (held != null)
                    held.UIData.canBackpack = canBackpack;
            });
            yield return Refused(
                b,
                carried,
                1,
                RowAct.Put,
                DenyReason.CantHolster,
                "an item packs refuse"
            );
            held.UIData.canBackpack = canBackpack;
            if (!stepOk)
                yield break;
            // Every pocket filled by the game's own stash, then the Apple refused: PackFull.
            int pockets = Panels.Panel(carried).Pockets;
            yield return DropHeld();
            for (int i = 1; i < pockets; i++)
            {
                yield return GiveTo(b, filler);
                if (!stepOk)
                    yield break;
                c.refs.backpackHandler.StashInBackpack(c, (byte)i);
                yield return UntilPack(
                    () => HeldItem() == null || HeldItem() is Backpack,
                    2f,
                    F($"pocket {i} not filled")
                );
            }
            yield return GiveTo(b, apple);
            if (!stepOk)
                yield break;
            yield return UntilPack(
                () => WornCarry(c, a),
                2f,
                "the carry is not Worn beside the Apple"
            );
            yield return Refused(b, carried, 0, RowAct.Put, DenyReason.PackFull, "a full pack");
            if (!stepOk)
                yield break;
            yield return DropHeld();
            yield return LaserOffCarried(b);
            if (!stepOk)
                yield break;
            // The pack back in the carrying hand once the other hand is empty and its laser off the panel.
            yield return UntilPack(
                () => HeldCarry(c, a),
                2.5f,
                "the pack did not come back into the carrying hand within 2.5 s of the other hand emptying with its laser off the panel"
            );
            if (!stepOk)
                yield break;
            yield return SlowOpenAt(a, ShoulderWorld);
            yield return UntilPack(
                () => !Carrier.Active && BackFilled(c),
                2f,
                "the pack did not go on"
            );
            if (!stepOk)
                yield break;

            // BackTaken (#400): a ground grip with the back full, on a pack that stayed in reach.
            Backpack ground = null;
            yield return SettledPack(prefab, PropSetOut, settled => ground = settled);
            if (ground == null || !stepOk)
                yield break;
            float mark = CueMark();
            var at = ground.Center();
            yield return ReachDown(a, () => at, 0.6f);
            yield return GripTo(a, 1f, 0.1f);
            yield return ExpectCue(a, DenyReason.BackTaken, mark, 1.5f, seen: false);
            Script(a).Grip = 0f;
            if (!stepOk)
                yield break;
            if (ground.itemState != ItemState.Ground)
            {
                Fail("the refused ground grip took the pack");
                yield break;
            }
            yield return StandUp(a);
            // PocketsFull: the belt full and B holding an item, A's take from the ground pack.
            yield return ClearBack();
            yield return GiveTo(a, apple);
            if (!stepOk)
                yield break;
            ground.Stash(c, 0);
            yield return UntilPack(
                () => HeldItem() == null,
                2f,
                "the Apple was not stashed in the ground pack"
            );
            Script(a).Grip = 0f;
            yield return GiveTo(b, filler);
            if (!stepOk)
                yield break;
            for (int i = 0; i < 3; i++)
            {
                var s = c.player.GetItemSlot((byte)i);
                if (s != null && s.IsEmpty())
                    c.player.AddItem(filler.itemID, null, out _);
            }
            yield return Wait(0.6f);
            yield return PointAtPack(a, () => ground.Center(), ground);
            if (!stepOk)
                yield break;
            yield return Refused(
                a,
                pointed,
                0,
                RowAct.Take,
                DenyReason.PocketsFull,
                "a take with the belt full"
            );
            if (!stepOk)
                yield break;
            Script(a).Grip = 0f;
            yield return DropHeld();
            EmptyHotbar(c);

            // Held X: the binding starts a Held carry with its panel; a release in front drops it.
            yield return WearNew(prefab);
            if (
                !ControllerLabels.ForAction(
                    VRAction.Backpack,
                    VRInput.LeftHanded,
                    LocalHold.ItemInLeftHand,
                    out bool xLeft,
                    out var xControl
                )
                || xControl != VRControl.Primary
            )
            {
                Fail("no Backpack binding on a primary button");
                yield break;
            }
            yield return HeldX(xLeft);
            yield return UntilPack(
                () => Carrier.Active && PackInHand(c) && Panels.Panel(carried).Open,
                2f,
                "held X did not start a Held carry with its panel"
            );
            if (!stepOk)
                yield break;
            bool xHand = Carrier.CarryLeft;
            yield return MoveTo(xHand, () => ChestFront(), 0.5f);
            yield return GripTo(xHand, 1f, 0.1f);
            yield return Wait(0.3f);
            yield return GripTo(xHand, 0f, 0.4f);
            yield return UntilPack(
                () => !BackFilled(c),
                2f,
                "the held-X pack did not drop on a release in front"
            );
            if (!stepOk)
                yield break;
            yield return Wait(0.5f);
            // Held X again while Held: put away, the carry ends.
            yield return WearNew(prefab);
            yield return HeldX(xLeft);
            yield return UntilPack(
                () => Carrier.Active && PackInHand(c),
                2f,
                "held X did not start a carry"
            );
            yield return Wait(0.6f);
            yield return HeldX(xLeft);
            yield return UntilPack(
                () => !Carrier.Active && !PackInHand(c) && BackFilled(c),
                2f,
                "held X again did not put the pack away and end the carry"
            );
            if (!stepOk)
                yield break;

            // Pass-out in Worn, and a Worn release in front: the pack drops by the stand-in (solo only), clear of the
            // body and the ground, and rests near where it was let go (#257). The held-X drop's pack still lies where
            // these drop, and a pack spawned into it was thrown out at 2.9-4.5 m/s: it goes first. So do the Apples
            // the earlier drops left: a pass-out drops its Apple too, and one lay 0.7-1.1 m from each later spawn.
            ClearGround<Item>();
            string passNote = "pass-out skipped (not solo)";
            string passWhy = null;
            if (Photon.Pun.PhotonNetwork.PlayerList.Length <= 1)
            {
                yield return GiveTo(b, apple);
                yield return ShoulderGrip(a);
                yield return UntilPack(
                    () => WornCarry(c, a),
                    2f,
                    "the carry is not Worn beside the Apple"
                );
                if (!stepOk)
                    yield break;
                // The carrying hand in front, where a player holds the pack while the other points at its panel.
                yield return MoveTo(a, () => HandFront(a), 0.5f);
                yield return Wait(0.3f);
                // A full belt, so the pass-out also drops belt items the pack must spawn clear of (#257).
                SelfTestPassOutDrop.Reading = null;
                for (int i = 0; i < 3; i++)
                {
                    var s = c.player.GetItemSlot((byte)i);
                    if (s != null && s.IsEmpty())
                        c.player.AddItem(filler.itemID, null, out _);
                }
                OnRestore(() =>
                {
                    if (c != null && c.data.fullyPassedOut)
                        SandboxActions.Revive();
                });
                var passTrack = new DropTrack();
                SandboxFeature.Driver.StartCoroutine(TrackDrop(PackIds(), passTrack, 6f));
                if (!SandboxActions.PassOut())
                {
                    passNote = "pass-out unavailable";
                    // The release part starts with only the Apple, as before the fill.
                    var selected = c.refs.items.currentSelectedSlot;
                    for (byte i = 0; i < 3; i++)
                        if (!selected.IsSome || selected.Value != i)
                            c.player.EmptySlot(Optionable<byte>.Some(i));
                }
                else
                {
                    yield return UntilPack(
                        () => !BackFilled(c),
                        5f,
                        "the pass-out in Worn did not drop the pack"
                    );
                    yield return WaitFor(() => passTrack.Done, 6f);
                    var passFrom = Carrier.LastDropFrom;
                    SandboxActions.Revive();
                    yield return WaitFor(() => !c.data.passedOut && !c.data.fullyPassedOut, 6f);
                    if (!stepOk)
                        yield break;
                    passWhy = DropVerdict(passTrack, passFrom, "pass-out", out passNote);
                    // Before any physics step the pack sits in none of the items the same pass-out dropped (#257):
                    // not in DropVerdict, since the release drop rightly spawns into the still-held Apple.
                    var r = SelfTestPassOutDrop.Reading;
                    var contact =
                        passTrack.Pack != null
                            ? passTrack.Pack.GetComponent<PackFirstContact>()
                            : null;
                    string spawnNote =
                        r == null || !r.Pack
                            ? "no pre-step reading of the pass-out drop"
                            : F(
                                $"in the {r.Items} other dropped items {r.Overlap:0.000} m at spawn{(r.Overlap > 0f ? " (" + r.With + ")" : "")}"
                            );
                    spawnNote += F(
                        $", first touch {(contact != null && contact.First.Length > 0 ? contact.First : "none")}, first body or item {(contact != null && contact.FirstMoving.Length > 0 ? contact.FirstMoving : "none")}"
                    );
                    passNote += "; " + spawnNote;
                    if (r == null || !r.Pack || r.Overlap > 0f)
                        passWhy =
                            (passWhy ?? passNote)
                            + F(
                                $"; the pack must spawn clear of the items the pass-out dropped ({spawnNote})"
                            );
                    else if (passWhy != null)
                        passWhy += "; " + spawnNote;
                    Plugin.Log.LogInfo($"[selftest] vr.590 drop {passNote}");
                }
                yield return ClearBack();
                ClearGround<Item>();
                yield return StandUp(a);

                // The normal release: a Worn carry let go in front of the chest drops the pack (CarryAct.Drop).
                yield return WearNew(prefab);
                if (!stepOk)
                    yield break;
                yield return GiveTo(b, apple);
                yield return ShoulderGrip(a);
                yield return UntilPack(
                    () => WornCarry(c, a),
                    2f,
                    "the carry for the release is not Worn beside the Apple"
                );
                if (!stepOk)
                    yield break;
                var dropTrack = new DropTrack();
                SandboxFeature.Driver.StartCoroutine(TrackDrop(PackIds(), dropTrack, 4f));
                yield return SlowOpenAt(a, () => ChestFront());
                yield return WaitFor(() => dropTrack.Done, 6f);
                var dropWhy = DropVerdict(
                    dropTrack,
                    Carrier.LastDropFrom,
                    "release in front",
                    out var dropNote
                );
                Plugin.Log.LogInfo(
                    $"[selftest] vr.590 drop {dropNote} (last act {Carrier.LastAct})"
                );
                passNote += "; " + dropNote;
                if (Carrier.LastAct != CarryAct.Drop)
                {
                    Fail(
                        $"the Worn release in front did not drop the pack (last act {Carrier.LastAct}): {PackNote()}{(passWhy != null ? "; " + passWhy : "")}"
                    );
                    yield break;
                }
                yield return DropHeld();
                ClearGround<Item>();
                // Both hands open and at rest, as the pass-out part leaves them: the Apple's hand was still closed and
                // the carrying one at the chest.
                yield return OpenHands();
                yield return StandUp(true);
                yield return StandUp(false);
                // Both drops judged once both ran, so a red pass-out still shows the release's reading.
                if (passWhy != null || dropWhy != null)
                {
                    Fail(
                        passWhy != null && dropWhy != null
                            ? passWhy + "; " + dropWhy
                            : passWhy ?? dropWhy
                    );
                    yield break;
                }
            }

            yield return ClearBack();
            notes.Add(
                F(
                    $"{Side(a)}: PocketFull, CantHolster, PackFull, BackTaken (ground grip), PocketsFull (full belt: the take's hand {takeReach:0.00} m from the pack, the pack behind the slice {(takeSkipped ? "skipped" : "not a grab target")}), arrival hands, held X carry, drop and put away, {passNote}"
                )
            );
        }

        yield return OccupiedPart(prefab, notes);
        if (!stepOk)
            yield break;

        // At the wall, once both hands' other parts are done: a climb ends a Held carry, and a shoulder grip while
        // climbing is NotWhileClimbing; then a climb ends a Worn carry. LetGoAll warps back to spawn, so each part
        // goes to the wall again.
        // LetGoAll opens the grips but leaves the scripted hands where they were, in tracking space: back at the same
        // wall, the hand that gripped it is on the hold again, and GiveTo's close there climbed (the Apple fell, and
        // the shoulder take-off read NotWhileClimbing). Both hands go to rest, and the body must not be climbing. The
        // rest pose at ToWall's stand still lies 0.09-0.23 m inside the face, so the Worn part, which closes a resting
        // hand on the given Apple, stands farther out (WornBack).
        // The pack goes on before the wall goes up: WearNew spawns it 0.55 m ahead of the eye (GroundAhead), which at
        // the wall lay 0.23-0.29 m inside the test wall's face. PhysX pushed it out into the body, which slid back
        // 0.14-0.62 m from the stand, a different amount each time (#276). LetGoAll comes back to spawn, where the
        // last part's wall can still stand ahead (PlaceWall keeps one until the next), so that wall goes first.
        IEnumerator WearAwayFromWall()
        {
            SandboxActions.RemoveWall();
            yield return WearNew(prefab);
        }

        IEnumerator OffTheWall()
        {
            yield return OpenHands();
            yield return StandUp(true);
            yield return StandUp(false);
            yield return UntilPack(
                () => !c.data.isClimbing,
                2f,
                "still climbing at the wall with both hands open at rest"
            );
        }

        foreach (bool a in new[] { true, false })
        {
            bool b = !a;
            yield return DropHeld();
            yield return WearAwayFromWall();
            yield return ToWall();
            if (!wallReady)
                yield break;
            yield return OffTheWall();
            if (!stepOk)
                yield break;
            yield return ShoulderGrip(a);
            yield return UntilPack(() => HeldCarry(c, a), 2f, "the take-off is not Held");
            if (!stepOk)
                yield break;
            yield return GripWall(b);
            if (!stepOk)
                yield break;
            yield return UntilPack(
                () => !Carrier.Active && BackFilled(c) && !PackInHand(c),
                2f,
                "the climb did not end the Held carry with the pack worn"
            );
            if (!stepOk)
                yield break;
            Script(a).Grip = 0f;
            yield return Wait(0.3f);
            float climbMark = CueMark();
            yield return MoveTo(a, ShoulderWorld, 0.5f);
            yield return GripTo(a, 1f, 0.1f);
            yield return ExpectBuzz(a, DenyReason.NotWhileClimbing, climbMark, 1.5f);
            Script(a).Grip = 0f;
            yield return LetGoAll(c);
            if (!stepOk)
                yield break;
            yield return ClearBack();

            // Worn: B's Apple goes into a pocket of the carried panel, then B grips the wall within the idle.
            yield return WearAwayFromWall();
            yield return ToWall(back: WornBack);
            if (!wallReady)
                yield break;
            yield return OffTheWall();
            if (!stepOk)
                yield break;
            float giveOff = Vector3.Dot(
                VRRig.Instance.Hand(b).position - wallFace.point,
                Flat(wallFace.normal)
            );
            if (giveOff < GiveClear)
            {
                SetupFailed(
                    F(
                        $"the {Side(b)} hand at rest is {giveOff:0.00} m from the wall, under {GiveClear:0.00} m: its close on the given Apple would be a climb (eye {Vector3.Dot(EyeNow() - wallFace.point, Flat(wallFace.normal)):0.00} m, body {Vector3.Dot(c.Center - wallFace.point, Flat(wallFace.normal)):0.00} m from it)"
                    )
                );
                yield break;
            }
            yield return GiveTo(b, apple);
            if (!stepOk)
                yield break;
            if (c.data.isClimbing)
            {
                Fail($"the {Side(b)} grip on the given Apple climbed: " + PackNote());
                yield break;
            }
            yield return ShoulderGrip(a);
            yield return UntilPack(
                () => WornCarry(c, a),
                2f,
                "at the wall the take-off beside the Apple is not Worn"
            );
            if (!stepOk)
                yield break;
            // No carry press from here on: a switch to Held before the climb would pass through the Held path.
            int presses = Carrier.Presses;
            yield return MoveTo(a, () => HandFront(a), 0.5f);
            int pocket = EmptyPocket(WornData(c), Panels.Panel(carried).Pockets);
            if (pocket < 0)
            {
                Fail("the fresh pack has no empty pocket");
                yield break;
            }
            yield return AimRow(b, carried, pocket, RowAct.Put);
            if (!stepOk)
                yield break;
            yield return ReleaseOnRow(b, carried, pocket);
            yield return UntilPack(
                () => HeldItem() == null && WornCarry(c, a),
                1f,
                "the Apple did not go into the carried pack with the carry still Worn"
            );
            if (!stepOk)
                yield break;
            bool pocketable = prefab.UIData.canPocket;
            yield return GripWall(b, WornHoldUp);
            if (!stepOk)
                yield break;
            if (Carrier.Presses != presses)
            {
                Fail(
                    "the Worn carry switched to Held before the climb (the idle ran out first): "
                        + PackNote()
                );
                yield break;
            }
            yield return UntilPack(
                () =>
                    !Carrier.Active
                    && !PackInHand(c)
                    && (pocketable ? BackFilled(c) : !BackFilled(c)),
                2f,
                pocketable
                    ? "the climb did not end the Worn carry with the pack worn and slot 3 not selected"
                    : "the climb did not drop the Worn non-pocketable pack"
            );
            Script(a).Grip = 0f;
            yield return LetGoAll(c);
            if (!stepOk)
                yield break;
            yield return ClearBack();
            notes.Add(
                $"{Side(a)}: climb ends Held, NotWhileClimbing, climb ends Worn ({(pocketable ? "worn on" : "dropped")})"
            );
        }
        stepNote = string.Join("; ", notes);
    }

    /// <summary>A long press of the Backpack binding (held X, <see cref="VRAction.Backpack"/>, past the 0.5 s
    /// long press).</summary>
    IEnumerator HeldX(bool left)
    {
        Script(left).Primary = true;
        yield return Wait(0.7f);
        Script(left).Primary = false;
        yield return Wait(0.3f);
    }

    // ---------------------------------------------------------------- vr.591

    /// <summary>
    /// vr.591, in each hand: a Backpack worn and a Fannypack ahead. The grip on the Fannypack refuses with
    /// BackTaken (#400); the Backpack taken off and dropped in front, the Fannypack picked up (Held) and opened behind the
    /// shoulder is the one on the back.
    /// </summary>
    IEnumerator PackSwapStep()
    {
        var c = Character.localCharacter;
        var first = PackPrefab(BackpackSlot.BackpackType.Backpack);
        var second = PackPrefab(BackpackSlot.BackpackType.Fannypack);
        if (first == null || second == null || PackBodySlot() < 0)
        {
            Fail("needs a Backpack, a Fannypack and body slots");
            yield break;
        }
        if (!PackHold.PanelOn)
        {
            stepSkip = "Inventory.PackPanel off";
            yield break;
        }
        var notes = new List<string>();
        foreach (bool a in new[] { true, false })
        {
            ClearGroundPacks();
            reachMoves.Clear();
            yield return WearNew(first);
            var other = SpawnPack(second, PropSetOut + 0.2f);
            if (other == null)
                yield break;
            yield return Wait(0.8f);
            float mark = CueMark();
            var at = other.Center();
            yield return ReachDown(a, () => at, 0.6f);
            yield return GripTo(a, 1f, 0.1f);
            yield return ExpectCue(a, DenyReason.BackTaken, mark, 1.5f, seen: false);
            Script(a).Grip = 0f;
            if (!stepOk)
                yield break;
            yield return StandUp(a);
            yield return ShoulderGrip(a);
            yield return UntilPack(() => HeldCarry(c, a), 2f, "the take-off is not Held");
            if (!stepOk)
                yield break;
            yield return SlowOpenAt(a, () => ChestFront());
            yield return UntilPack(() => !BackFilled(c), 2f, "the Backpack did not drop in front");
            if (!stepOk)
                yield break;
            yield return Wait(0.8f);
            // The dropped Backpack can knock the Fannypack past a player's reach (after11: its near side 1.03 m out).
            yield return KeepInReach(other, a);
            if (!stepOk)
                yield break;
            yield return GroundGrip(a, other);
            yield return UntilPack(() => HeldCarry(c, a), 2f, "the Fannypack pickup is not Held");
            if (!stepOk)
                yield break;
            yield return SlowOpenAt(a, ShoulderWorld);
            yield return UntilPack(
                () =>
                    !Carrier.Active
                    && BackFilled(c)
                    && c.player.backpackSlot.prefab.itemID == second.itemID,
                2f,
                "the Fannypack is not the pack on the back"
            );
            if (!stepOk)
                yield break;
            yield return StandUp(a);
            notes.Add(
                $"{Side(a)}: BackTaken, Backpack dropped, Fannypack worn{(reachMoves.Count > 0 ? " (" + string.Join(", ", reachMoves) + ")" : "")}"
            );
            reachMoves.Clear();
        }
        yield return ClearBack();
        stepNote = string.Join("; ", notes);
    }

    // ---------------------------------------------------------------- vr.594

    /// <summary>
    /// vr.594: for the Backpack, Fannypack and Jetpack, in each hand, Held then Worn: the pack taken off
    /// meets no body part (#317), the drawn fist lies within <see cref="FistOnStrap"/> of the pack's top
    /// (<see cref="ItemHoldInfo.PackTop"/>), the drawn pack's centre below the fist; the Held pack and the Worn stand-in take the same pose for the same controller pose over the same ground (0.02 m,
    /// 5 degrees; the rig moves between the two reads, so the Held input is solved again where it stands now), and it
    /// turns at most one step of the strap's search off the Held pack itself; the free
    /// hand's grip beside the Held pack joins no second hand, and the pack draws at game size
    /// (<see cref="HeldItemScale"/>). The strap pose is swung about the strap toward plumb until it clears the ground
    /// (<see cref="AvatarPoseDriver.StrapSwing"/>), then lifted no further than the pack's top reaching the fist
    /// (<see cref="AvatarPoseDriver.StrapLift"/>, <see cref="AvatarPoseDriver.StrapLiftAsked"/>): the Held pack must
    /// lie on that swung place (0.02 m, 5 degrees), the place's colliders must not read in the ground unless the
    /// lift was capped, and the fist and the centre are allowed the lift. Capped, the Held pack and the Worn stand-in
    /// are each judged by what the player sees (<see cref="FistOnStrap"/>, <see cref="StrapOverFist"/>,
    /// <see cref="StandInRestGap"/>), must still match each other (they share one solve), and are shot from the side.
    /// </summary>
    IEnumerator StrapHoldStep()
    {
        var c = Character.localCharacter;
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        if (apple == null || PackBodySlot() < 0)
        {
            Fail("needs an Apple and body slots");
            yield break;
        }
        if (!PackHold.PanelOn)
        {
            stepSkip = "Inventory.PackPanel off";
            yield break;
        }
        var notes = new List<string>();
        // Compared with vr.598's end line: vr.594 failed only right after it (#269, #257).
        Plugin.Log.LogInfo("[selftest] vr.594 body at the start: " + BodyCarryOver(c));
        var timed = AvatarPoseDriver.Of(c);
        if (timed != null)
            timed.ResetStrapSolveTime();
        // Recorded, not judged: the strap solve's worst wall time (past the cap it casts up to three ray budgets), in
        // a pass's note and in every failure.
        string SolveTime() =>
            timed != null
                ? F(
                    $"strap solve at most {timed.StrapSolveMsMax:0.000} ms (last {timed.StrapSolveMsLast:0.000} ms)"
                )
                : "no driver to time the strap solve";
        // A Worn mismatch is noted and the next hand still runs: whether it is one hand or both says where it comes from.
        var poseFails = new List<string>();
        foreach (
            var type in new[]
            {
                BackpackSlot.BackpackType.Backpack,
                BackpackSlot.BackpackType.Fannypack,
                BackpackSlot.BackpackType.Jetpack,
            }
        )
        {
            var prefab = PackPrefab(type);
            if (prefab == null)
            {
                notes.Add($"no {type}");
                continue;
            }
            foreach (bool a in new[] { true, false })
            {
                bool b = !a;
                yield return WearNew(prefab);
                // The pack comes out of the body it was worn on, and passes it (#317): what it meets, from the frame it is
                // held on, and how fast the hip went.
                float shove = 0f;
                PackFirstContact contact = null;
                void Body()
                {
                    shove = Mathf.Max(shove, c.refs.hip.Rig.linearVelocity.magnitude);
                    if (contact == null && HeldItem() is Backpack taken)
                    {
                        contact = taken.gameObject.AddComponent<PackFirstContact>();
                        contact.Born = Time.fixedTime;
                    }
                }
                yield return Sampled(ShoulderGrip(a), Body);
                yield return Sampled(
                    UntilPack(() => HeldCarry(c, a), 2f, $"the {type} take-off is not Held"),
                    Body
                );
                if (!stepOk)
                    yield break;
                yield return Sampled(MoveTo(a, () => ChestFront(0.35f), 0.5f), Body);
                // The strap pose is taken out of the ground once a physics tick, however often it is asked for.
                var solver = AvatarPoseDriver.Of(c);
                int asks = solver != null ? solver.StrapAsks : 0;
                int solves = solver != null ? solver.StrapSolves : 0;
                int frames = Time.frameCount;
                float tick = Time.fixedTime;
                yield return Sampled(Wait(0.8f), Body);
                if (contact == null || contact.FirstMoving.Length > 0)
                {
                    Fail(
                        F(
                            $"{type} taken off with the {Side(a)} hand: {(contact == null ? "no pack seen in the hand" : "it met a body, " + contact.FirstMoving)}, the hip at up to {shove:0.00} m/s"
                        )
                    );
                    yield break;
                }
                asks = (solver != null ? solver.StrapAsks : 0) - asks;
                solves = (solver != null ? solver.StrapSolves : 0) - solves;
                frames = Time.frameCount - frames;
                int ticks = Mathf.RoundToInt((Time.fixedTime - tick) / Time.fixedDeltaTime);
                if (asks == 0 || solves > ticks + frames + 2)
                {
                    Fail(
                        F(
                            $"{type} Held in the {Side(a)} hand: its strap pose was solved {solves} times for {asks} asks in {ticks} physics ticks and {frames} frames (some asks, and at most one solve a tick and one a frame); "
                        ) + SolveTime()
                    );
                    yield break;
                }
                var held = HeldItem();
                var top = ItemHoldInfo.PackTop(prefab);
                var fist = DrawnHandBone(c, a);
                var heldTop = held.transform.TransformPoint(top);
                var heldPos = held.transform.position;
                var heldRot = held.transform.rotation;
                // What the hold aimed the pack at (before the weld's physics) and the controller then: the stand-in is
                // posed from the same strap math (AvatarPoseDriver.PackWorldPose and ItemInController share
                // StrapInController), so a gap to the Held pack shows here as the weld's or the hand's.
                var driver = AvatarPoseDriver.Of(c);
                var targetPos = Vector3.zero;
                var targetRot = Quaternion.identity;
                bool haveTarget = driver != null && driver.HeldTarget(out targetPos, out targetRot);
                // The hold lifts the strap pose until the pack clears the ground: the target is the lifted one.
                // No further than the pack's top reaching the fist: past that the place stays in the ground.
                float swing = driver != null ? driver.StrapSwing : 0f;
                float lift = driver != null ? driver.StrapLift : 0f;
                float asked = driver != null ? driver.StrapLiftAsked : 0f;
                bool capped = asked > lift + 0.001f;
                float offTarget = haveTarget ? Vector3.Distance(heldPos, targetPos) : float.NaN;
                float turnTarget = haveTarget ? Quaternion.Angle(heldRot, targetRot) : float.NaN;
                float atTarget = haveTarget
                    ? GroundClearance(
                        held.gameObject,
                        Matrix4x4.TRS(targetPos, targetRot, held.transform.lossyScale)
                            * held.transform.worldToLocalMatrix
                    )
                    : float.NaN;
                float asLies = GroundClearance(held.gameObject, Matrix4x4.identity);
                var ctrlPos = Script(a).Position;
                var ctrlRot = Script(a).Rotation;
                var scale = held.transform.lossyScale;
                // What tells a hold that is off from a measure that is: the pose the stand-in would take in this very
                // frame against the hold's target (an easing shift shows here) and against the pack, whether a weld
                // or the free carry holds it (Core ItemFollow.RidesFree) and why, how far its colliders hang over the
                // ground as it lies and at its target (a pack pressed on the ground cannot reach it), and where the
                // rig stood (the stand-in is read seconds later).
                string heldWhy = "no driver";
                // #317: the Held read's input to the strap solve, solved again beside the Worn one's at the Worn read.
                var heldHangPos = Vector3.zero;
                var heldHangRot = Quaternion.identity;
                float heldFistY = float.NaN;
                bool heldFresh = false;
                float heldThen = float.NaN;
                // The strap's solve at the Held read and what it knew of the ground then, for the Worn read's judge.
                bool heldPose = false;
                var heldSolvePos = Vector3.zero;
                var heldSolveRot = Quaternion.identity;
                var heldMemory = default(PackStrap.GroundMemory);
                if (driver != null)
                {
                    bool havePose = driver.PackWorldPose(a, prefab, out var nowPos, out var nowRot);
                    // Without a pose the solve's inputs are the last pack's or hand's: leave them NaN.
                    if (havePose)
                    {
                        heldPose = true;
                        heldSolvePos = nowPos;
                        heldSolveRot = nowRot;
                        heldMemory = driver.StrapMemory;
                        heldHangPos = driver.PackPoseHangPos;
                        heldHangRot = driver.PackPoseHangRot;
                        heldFistY = driver.PackPoseFistY;
                        heldFresh = driver.StrapMemoryFresh;
                        heldThen = AvatarPoseDriver.StrapSolveFresh(
                            ItemHoldInfo.PackFeet(prefab),
                            PackStrap.StrapOf(a, top.N()).U(),
                            heldFistY,
                            heldHangPos,
                            heldHangRot,
                            out _,
                            out _
                        );
                    }
                    heldWhy = F(
                        $"in the Held frame: pack {(havePose ? Vector3.Distance(heldPos, nowPos) : float.NaN):0.000} m {(havePose ? Quaternion.Angle(heldRot, nowRot) : float.NaN):0.0} deg and target {(havePose && haveTarget ? Vector3.Distance(targetPos, nowPos) : float.NaN):0.000} m from the stand-in's pose, weld {driver.HandWelded(true, held) || driver.HandWelded(false, held)}, free carry {driver.HeldReleased}, mass {held.rig.mass:0.#} kg, colliders {asLies:0.000} m over the ground ({atTarget:0.00} m at the target, the stand-in's pose swung {driver.PackPoseSwing:0.0} deg and lifted {driver.PackPoseLift:0.000} m); {driver.WeldWhy()}"
                    );
                }
                var rigAt = VRRig.Instance.Origin.position;
                var rigRotAt = VRRig.Instance.Origin.rotation;
                bool below =
                    DrawnCentre(held.gameObject, out var centre) && centre.y < fist.y + lift;
                float onFist = Vector3.Distance(fist, heldTop);
                bool unscaled =
                    !HeldItemScale.Scaled(held)
                    && Mathf.Approximately(HeldItemScale.Factor(held), 1f);
                // Capped, the Held pack lies where physics puts it and the stand-in lays over on its own: the lead
                // compares the two from the side, at the same controller pose.
                string typeName = type.ToString().ToLowerInvariant();
                if (capped)
                    yield return ShotAt($"vr-594-capped-held-{typeName}-{Side(a)}", heldPos, 1f);
                // The free hand grips beside the pack: no second hand joins.
                yield return MoveTo(
                    b,
                    () =>
                        held.transform.position + VRRig.Instance.Head.right * (a ? 0.12f : -0.12f),
                    0.4f
                );
                yield return GripTo(b, 1f, 0.1f);
                yield return Wait(0.4f);
                bool joined = LocalHold.TwoHand || PoseOf(c).TwoHandHold;
                yield return GripTo(b, 0f, 0.1f);
                yield return StandUp(b);
                // NaN (no hold target, no ground under the pack) fails the first and passes the second.
                // Only a pack the free carry holds: under a lingering weld the target is seeded with the pack's own
                // pose (GroundMemory.Seed) and would match it trivially.
                bool welded =
                    driver != null
                    && (driver.HandWelded(true, held) || driver.HandWelded(false, held));
                bool onTarget = !welded && offTarget <= StrapPoseGap && turnTarget <= StrapPoseTurn;
                // Capped, the place lies in the ground where the pack cannot go: its distance is noted, not judged. Read a
                // millimetre wide, as the fist is: PackStrap leaves a pack exactly RestDepth (= StrapInGround) deep unlaid,
                // and read a few frames later the Jetpack lay 0.0205 m deep (rel run at 1.10, 1 of 4).
                bool placed = capped
                    ? !(asLies < -StrapInGround - 0.001f)
                    : onTarget && !(atTarget < -StrapInGround - 0.001f);
                // A millimetre over: the drawn hand bone against the solve's, and float.
                if (onFist > FistOnStrap + 0.001f || !below || joined || !unscaled || !placed)
                {
                    Fail(
                        F(
                            $"{type} Held in the {Side(a)} hand: strap pose swung {swing:0.0} deg about the strap toward plumb to clear the ground, then lifted {lift:0.000} m of the {asked:0.000} m the ground still asks{(capped ? F($" (capped where the pack's top reaches the fist, then laid over about the strap to rest on the ground: judged the fist on the strap as uncapped, and the pack's colliders as it lies, {asLies:0.000} m over the ground, at least -{StrapInGround:0.00})") : "")}, the pack {offTarget:0.000} m {turnTarget:0.0} deg from that place (a weld on it {welded}; limits {StrapPoseGap:0.00} m, {StrapPoseTurn:0} deg{(capped ? ", not judged" : "")}), the place's colliders {atTarget:0.00} m over the ground (at least -{StrapInGround:0.00} unless capped), fist {onFist:0.000} m from the top strap (limit {FistOnStrap:0.00}, capped or not), centre below the fist {below}, second hand joined {joined}, unscaled {unscaled} ({heldWhy}); "
                        ) + SolveTime()
                    );
                    yield break;
                }
                // Worn: an item in the other hand, the stand-in at the same controller pose.
                yield return GiveTo(b, apple);
                if (!stepOk)
                    yield break;
                yield return UntilPack(
                    () => WornCarry(c, a),
                    2f,
                    $"the {type} carry is not Worn beside the Apple"
                );
                if (!stepOk)
                    yield break;
                yield return Wait(0.5f);
                var standIn = GameObject.Find(StandInName);
                if (standIn == null)
                {
                    Fail($"no stand-in drawn for the Worn {type}");
                    yield break;
                }
                var sPos = standIn.transform.position;
                var sRot = standIn.transform.rotation;
                var sTop = Matrix4x4.TRS(sPos, sRot, scale).MultiplyPoint3x4(top);
                var sFist = DrawnHandBone(c, a);
                float sSwing = driver != null ? driver.PackPoseSwing : 0f;
                float sLift = driver != null ? driver.PackPoseLift : 0f;
                bool sBelow = DrawnCentre(standIn, out var sCentre) && sCentre.y < sFist.y + sLift;
                // Against the Held pack carried with the rig: the controller holds still, but the body and rig model
                // can move the origin between the Held read and the Worn one (0.317 m in after11), carrying the hand
                // and the stand-in over other ground.
                var carriedPos = CarryWithRig(heldPos, rigAt, rigRotAt);
                var carriedRot = CarryWithRig(heldRot, rigRotAt);
                float carriedSwing = swing;
                if (heldPose)
                {
                    // Over other ground the strap's solve lands on another of its steps (4 mm moved it 1.6 degrees,
                    // #317), so the Held input is solved again there, from the memory the Held read had: a Worn carry
                    // that lost the memory still shows. The Held pack keeps its offset from its own solve.
                    var solvePos = CarryWithRig(heldHangPos, rigAt, rigRotAt);
                    var solveRot = CarryWithRig(heldHangRot, rigRotAt);
                    // #317: the Worn read laid the pack over where the Held read had not (the ground there fell inside
                    // the laid pack's StandMargin band, PackStrap.Solve): solved again from the Worn memory, as the
                    // product did. A Worn memory that is not laid (lost) keeps the Held one, so a loss still shows.
                    var carriedMemory =
                        driver != null && driver.StrapMemory.Laid && !heldMemory.Laid
                            ? driver.StrapMemory
                            : heldMemory;
                    carriedSwing = AvatarPoseDriver.StrapSolve(
                        ItemHoldInfo.PackFeet(prefab),
                        PackStrap.StrapOf(a, top.N()).U(),
                        heldFistY + (solvePos.y - heldHangPos.y),
                        carriedMemory,
                        ref solvePos,
                        ref solveRot,
                        out _,
                        out _
                    );
                    var moved = solveRot * Quaternion.Inverse(heldSolveRot);
                    carriedPos = solvePos + moved * (heldPos - heldSolvePos);
                    carriedRot = moved * heldRot;
                }
                float gap = Vector3.Distance(sPos, carriedPos);
                float carriedTurn = Quaternion.Angle(sRot, carriedRot);
                // The turn is judged against the Held pack itself too: a step of the solve's search fits, a pack that
                // flips over a few millimetres of ground does not. The search tries even steps to plumb, 10.3 degrees
                // each for a pack that hangs 41.2 off it: where the ground stops one step from clearing, the answer goes
                // from between two steps onto one (25.7 to 30.9 degrees, its lift 0.000 to 0.003 m, b62).
                float turn = Quaternion.Angle(sRot, CarryWithRig(heldRot, rigRotAt));
                float turnLimit = StrapPoseTurn;
                if (!capped && heldPose)
                    turnLimit = Mathf.Max(
                        turnLimit,
                        PackStrap.ToPlumb(heldHangRot.N(), out _)
                            * Mathf.Rad2Deg
                            / PackStrap.SwingSolve.Steps
                    );
                // The rig sank or rose past the height where the pack begins to lie over, 50 degrees in one go (30.9 to 81.0
                // over 5 mm): the two reads are right to differ, and the pose solved again there is the judge alone.
                if (heldPose && driver != null && heldMemory.Laid != driver.StrapMemory.Laid)
                    turnLimit = 180f;
                float sOnFist = Vector3.Distance(sFist, sTop);
                // Capped, judged by what the player sees: the strap no higher than the fist, and resting on the ground
                // (its held colliders' corners, what the strap solve probes, neither deeper than StrapInGround nor
                // all of them more than StandInRestGap over it).
                float sOverFist = sTop.y - sFist.y;
                float sClear = FeetClearance(ItemHoldInfo.PackFeet(prefab), sPos, sRot);
                string why = haveTarget
                    ? F(
                        $"Held pack {Vector3.Distance(heldPos, targetPos):0.000} m {Quaternion.Angle(heldRot, targetRot):0.0} deg from its hold target, stand-in {Vector3.Distance(sPos, targetPos):0.000} m {Quaternion.Angle(sRot, targetRot):0.0} deg from it"
                    )
                    : "no Held hold target";
                why += F(
                    $"; controller moved {Vector3.Distance(Script(a).Position, ctrlPos):0.000} m {Quaternion.Angle(Script(a).Rotation, ctrlRot):0.0} deg, rig {Vector3.Distance(VRRig.Instance.Origin.position, rigAt):0.000} m, drawn fist {Vector3.Distance(sFist, fist):0.000} m; {heldWhy}"
                );
                if (driver != null)
                {
                    string inputs = StrapInputs(
                        driver,
                        a,
                        prefab,
                        heldHangPos,
                        heldHangRot,
                        heldFistY,
                        heldFresh,
                        heldThen,
                        rigAt,
                        rigRotAt,
                        swing,
                        sSwing
                    );
                    Plugin.Log.LogInfo(
                        F($"[selftest] vr.594 {type} {Side(a)} strap inputs: {inputs}")
                    );
                    why += "; " + inputs;
                }
                yield return ShotAt($"vr-594-{typeName}-{Side(a)}", sPos);
                if (capped)
                    yield return ShotAt($"vr-594-capped-worn-{typeName}-{Side(a)}", sPos, 1f);
                yield return DropHeld();
                yield return ClearBack();
                // Held and Worn share one solve, capped too: over the same ground they match either way (0.02 m,
                // 5 degrees).
                bool matched =
                    gap <= StrapPoseGap && carriedTurn <= StrapPoseTurn && turn <= turnLimit;
                bool sOk = capped
                    // A NaN clearance means no ground under any corner: not a pass.
                    ? matched
                        && sOverFist <= StrapOverFist
                        && !float.IsNaN(sClear)
                        && !(sClear < -StrapInGround)
                        && !(sClear > StandInRestGap)
                    : matched && sOnFist <= FistOnStrap + 0.001f && sBelow;
                if (!sOk)
                {
                    poseFails.Add(
                        F(
                            $"{type} Worn in the {Side(a)} hand: {(capped ? F($"capped, judged as seen: strap {sOverFist:0.000} m over the fist (limit {StrapOverFist:0.00}), lowest corner {sClear:0.000} m over the ground (from -{StrapInGround:0.00} to {StandInRestGap:0.00}); ") : "")}stand-in {gap:0.000} m and {carriedTurn:0.0} deg from the Held pose solved again where the rig carried it (limits {StrapPoseGap:0.00} m, {StrapPoseTurn:0} deg), {turn:0.0} deg from the Held pack itself (limit {turnLimit:0.0}), swung {sSwing:0.0} deg and lifted {sLift:0.000} m to clear the ground (the Held pose {swing:0.0} deg, {carriedSwing:0.0} carried, {lift:0.000} m), fist {sOnFist:0.000} m from its top (limit {FistOnStrap:0.00}), centre below the fist {sBelow} ({why})"
                        )
                    );
                    continue;
                }
                notes.Add(
                    F(
                        $"{type} {Side(a)}: taken off with the hip at up to {shove:0.00} m/s, {solves} solves for {asks} asks of the strap pose in {ticks} ticks, fist {onFist:0.000}/{sOnFist:0.000} m from the strap, strap pose swung {swing:0.0}/{sSwing:0.0} deg ({carriedSwing:0.0} carried with the rig) toward plumb and lifted {lift:0.000}/{sLift:0.000} m off the ground ({asked:0.000} m asked{(capped ? ", capped at the fist and laid over" : "")}), Held {offTarget:0.000} m {turnTarget:0.0} deg from its place{(capped ? F($" (not judged, capped; colliders {asLies:0.000} m over the ground as it lies)") : "")}, Held vs stand-in {gap:0.000} m {carriedTurn:0.0} deg ({turn:0.0} from the Held pack itself, limit {turnLimit:0.0}){(capped ? F($" (capped; stand-in strap {sOverFist:0.000} m over the fist, lowest corner {sClear:0.000} m over the ground)") : "")}"
                    )
                );
            }
        }
        notes.Add(SolveTime());
        if (poseFails.Count > 0)
        {
            Fail(string.Join("; ", poseFails) + "; passed: " + string.Join("; ", notes));
            yield break;
        }
        stepNote = string.Join("; ", notes);
    }

    /// <summary>A world point read when the rig stood at <paramref name="rigAt"/>, <paramref name="rigRotAt"/>, where the
    /// rig carries it now.</summary>
    static Vector3 CarryWithRig(Vector3 point, Vector3 rigAt, Quaternion rigRotAt)
    {
        var origin = VRRig.Instance.Origin;
        return origin.position + origin.rotation * (Quaternion.Inverse(rigRotAt) * (point - rigAt));
    }

    /// <inheritdoc cref="CarryWithRig(Vector3, Vector3, Quaternion)"/>
    static Quaternion CarryWithRig(Quaternion rotation, Quaternion rigRotAt) =>
        VRRig.Instance.Origin.rotation * Quaternion.Inverse(rigRotAt) * rotation;

    /// <summary>
    /// vr.594 (#317): why the Worn stand-in's strap solve lands off the Held one. Reads the Worn input the stand-in's last
    /// draw solved from (the hanging pose and fist height <see cref="AvatarPoseDriver.PackWorldPose"/> keeps) against the Held read's, in the
    /// rig's frame and in world, and solves again from an empty ground memory (<see cref="AvatarPoseDriver.StrapSolveFresh"/>):
    /// the Held input as read, the Held input carried with the rig to where it stands now, and the Worn input. The
    /// Held input solved now off its fresh solve at the Held read (<paramref name="heldThen"/>) says the ground changed;
    /// that fresh solve off the kept swing, the memory; carried off the Held input, the
    /// rig's move over the ground alone; the Worn input off the carried one, a hand pose that moved in the rig's frame;
    /// the Worn input off its kept swing, the memory (an eased turn, a kept lay side).
    /// </summary>
    static string StrapInputs(
        AvatarPoseDriver driver,
        bool left,
        Backpack prefab,
        Vector3 heldHangPos,
        Quaternion heldHangRot,
        float heldFistY,
        bool heldFresh,
        float heldThen,
        Vector3 rigAt,
        Quaternion rigRotAt,
        float heldSwing,
        float wornSwing
    )
    {
        // The stand-in's own draw (PackHold) solved last, as sSwing reads: a solve here would move its memory.
        if (float.IsNaN(heldFistY))
            return "no Held strap pose to compare";
        var wornHangPos = driver.PackPoseHangPos;
        var wornHangRot = driver.PackPoseHangRot;
        float wornFistY = driver.PackPoseFistY;
        bool wornFresh = driver.StrapMemoryFresh;
        var origin = VRRig.Instance.Origin;
        var fromHeldRig = Quaternion.Inverse(rigRotAt);
        var heldLocal = fromHeldRig * (heldHangPos - rigAt);
        var heldLocalRot = fromHeldRig * heldHangRot;
        var wornLocal = Quaternion.Inverse(origin.rotation) * (wornHangPos - origin.position);
        var wornLocalRot = Quaternion.Inverse(origin.rotation) * wornHangRot;
        // The Held input where the rig stands now: the hand and fist ride the rig, so only the ground under them moves.
        var carriedPos = CarryWithRig(heldHangPos, rigAt, rigRotAt);
        var carriedRot = CarryWithRig(heldHangRot, rigRotAt);
        float carriedFistY = heldFistY + (carriedPos.y - heldHangPos.y);
        var feet = ItemHoldInfo.PackFeet(prefab);
        var strap = PackStrap.StrapOf(left, ItemHoldInfo.PackTop(prefab).N()).U();
        float asRead = AvatarPoseDriver.StrapSolveFresh(
            feet,
            strap,
            heldFistY,
            heldHangPos,
            heldHangRot,
            out float readLift,
            out float readAsked
        );
        float carried = AvatarPoseDriver.StrapSolveFresh(
            feet,
            strap,
            carriedFistY,
            carriedPos,
            carriedRot,
            out float carriedLift,
            out float carriedAsked
        );
        float worn = AvatarPoseDriver.StrapSolveFresh(
            feet,
            strap,
            wornFistY,
            wornHangPos,
            wornHangRot,
            out float wornLift,
            out float wornAsked
        );
        float toPlumb = PackStrap.ToPlumb(heldHangRot.N(), out _) * Mathf.Rad2Deg;
        return F(
            $"hang {Vector3.Distance(heldLocal, wornLocal):0.000} m {Quaternion.Angle(heldLocalRot, wornLocalRot):0.0} deg apart in the rig's frame ({Vector3.Distance(heldHangPos, wornHangPos):0.000} m in world, fist height {wornFistY - heldFistY:+0.000;-0.000} m, rig {Vector3.Distance(origin.position, rigAt):0.000} m yaw {Quaternion.Angle(rigRotAt, origin.rotation):0.00} deg), {toPlumb:0.0} deg from plumb as it hangs; solved again from an empty memory: the Held input {asRead:0.0} deg (lift {readLift:0.000} of {readAsked:0.000} m; {heldThen:0.0} solved so at the Held read, kept {heldSwing:0.0}), carried with the rig {carried:0.0} deg (lift {carriedLift:0.000} of {carriedAsked:0.000} m), the Worn input {worn:0.0} deg (lift {wornLift:0.000} of {wornAsked:0.000} m; kept {wornSwing:0.0}); memory fresh at the Held / Worn read {heldFresh}/{wornFresh}"
        );
    }

    // ---------------------------------------------------------------- vr.594b

    /// <summary>vr.594b: the ragdolled hip's speed in the 0.5 s after the game's weld takes the pack back (m/s; a
    /// collapse from standing stays near 4, a body thrown by a weld made off its arms goes well past it), the pack
    /// this near its place once the carry has it again or holds it on the game's hold (m), the dropped pack this near
    /// the body (m), and how much farther and faster the hip may go level in the 1.5 s of an event (the carry taking
    /// the pack back at a get-up, a lost hand, an equip while the arms blend back) than in the same 1.5 s without it,
    /// measured in the same step (m, m/s).</summary>
    const float HandBackHipSpeed = 6f;
    const float CarryBackGap = 0.15f;
    const float PassOutDropNear = 2f;
    const float StandingShove = 0.3f;
    const float ShoveSpeed = 1f;

    /// <summary>The held pack rides free of every weld with a solid collider on and without passing its holder's
    /// body: a velocity-driven 50 kg body in its holder's legs.</summary>
    static bool RidesInBody(AvatarPoseDriver d, Item held)
    {
        if (
            held == null
            || held.colliders == null
            || !d.HeldReleased
            || d.HandWelded(true, held)
            || d.HandWelded(false, held)
            || d.BodyPassOn(held)
        )
            return false;
        foreach (var col in held.colliders)
        {
            if (col != null && col.enabled && !col.isTrigger)
                return true;
        }
        return false;
    }

    static float LevelSpeed(Rigidbody body)
    {
        var v = body.linearVelocity;
        return new Vector2(v.x, v.z).magnitude;
    }

    /// <summary>A fresh <paramref name="prefab"/> worn, taken off over the shoulder into <paramref name="left"/> (Held)
    /// and held in front.</summary>
    IEnumerator TakeOffHeld(Backpack prefab, bool left)
    {
        var c = Character.localCharacter;
        yield return WearNew(prefab);
        yield return ShoulderGrip(left);
        yield return UntilPack(
            () => HeldCarry(c, left),
            2f,
            $"the {prefab.name} take-off is not Held"
        );
        if (!stepOk)
            yield break;
        yield return MoveTo(left, () => HandFront(left), 0.5f);
        yield return Wait(0.8f);
    }

    /// <summary>
    /// vr.594b: what ends and restarts the Held Backpack's free carry (#257). First a 2 s fall with the pack left on
    /// the back: how far and how fast the hip goes level in the 1.5 s after the arms start to come back, the measure
    /// every later get-up is held against. In each hand, a 2 s fall: the pack goes back to the game's weld once
    /// without throwing the body (the hip's speed in the 0.5 s after), the carry taking it back at the get-up moves
    /// the hip little more than the get-up alone, and the carry then has it at its strap pose. With the hip at rest,
    /// the same 1.5 s twice, the hand tracked and then out of tracking for 0.5 s: the lost hand must never weld the
    /// pack, which rides free on the game's hold (<see cref="AvatarPoseDriver.OnGameHold"/>), and the hip goes little
    /// more than with the hand tracked. Once: slot 3 selected as the arms blend back after a fall, where the game
    /// must weld the pack first (<see cref="AvatarPoseDriver.GameWeldEquips"/>) and the hip goes little more than in
    /// the get-up alone. Solo: a pass-out drops it by the body. In every part no frame has the pack free in its holder
    /// without the body pass.
    /// </summary>
    IEnumerator PackCarryFallStep()
    {
        var c = Character.localCharacter;
        var prefab = PackPrefab(BackpackSlot.BackpackType.Backpack);
        var driver = AvatarPoseDriver.Of(c);
        if (prefab == null || driver == null || PackBodySlot() < 0)
        {
            Fail("needs a Backpack, the avatar driver and body slots");
            yield break;
        }
        if (!PackHold.PanelOn)
        {
            stepSkip = "Inventory.PackPanel off";
            yield break;
        }
        OnRestore(() =>
        {
            scriptLeft.Tracked = true;
            scriptRight.Tracked = true;
            if (c != null && (c.data.passedOut || c.data.fullyPassedOut))
                SandboxActions.Revive();
        });
        var notes = new List<string>();
        var hip = c.refs.hip.Rig;
        int backs,
            inBody;
        float end;

        // The get-up alone, the pack on the back and both hands empty.
        yield return WearNew(prefab);
        if (!stepOk)
            yield break;
        c.photonView.RPC("RPCA_Fall", Photon.Pun.RpcTarget.All, 2f, 0f);
        yield return WaitFor(() => !AvatarPoseDriver.ArmsTracked(c), 2f);
        yield return WaitFor(() => AvatarPoseDriver.ArmsTracked(c), 8f);
        if (!AvatarPoseDriver.ArmsTracked(c))
        {
            Fail("the body did not get up within 8 s of a 2 s fall with the pack on the back");
            yield break;
        }
        var alone = hip.position;
        float getUp = 0f,
            getUpSpeed = 0f;
        end = Now + 1.5f;
        while (Now < end)
        {
            getUp = Mathf.Max(getUp, FlatDistance(hip.position, alone));
            getUpSpeed = Mathf.Max(getUpSpeed, LevelSpeed(hip));
            yield return null;
        }
        string aloneNote = F(
            $"{getUp:0.00} m and up to {getUpSpeed:0.0} m/s in a get-up with the pack on the back"
        );
        notes.Add("get-up alone: hip " + aloneNote);

        foreach (bool a in new[] { true, false })
        {
            yield return TakeOffHeld(prefab, a);
            if (!stepOk)
                yield break;
            var held = HeldItem();
            backs = driver.HandBacks;
            inBody = 0;
            bool down = false,
                welded = false;
            float backAt = -1f,
                thrown = 0f,
                upAt = -1f,
                upTravel = 0f,
                upSpeed = 0f;
            var upFrom = hip.position;
            c.photonView.RPC("RPCA_Fall", Photon.Pun.RpcTarget.All, 2f, 0f);
            end = Now + 10f;
            // Until 1.5 s after the arms start to come back: the carry takes the pack from the game's weld then.
            while (Now < end && !(upAt >= 0f && Now - upAt >= 1.5f))
            {
                down |= driver.ArmWeight <= 0f;
                welded |=
                    held != null
                    && (driver.HandWelded(true, held) || driver.HandWelded(false, held));
                if (RidesInBody(driver, HeldItem()))
                    inBody++;
                if (driver.HandBacks > backs)
                {
                    if (backAt < 0f)
                        backAt = Now;
                    if (Now - backAt <= 0.5f)
                        thrown = Mathf.Max(thrown, hip.linearVelocity.magnitude);
                }
                if (down && upAt < 0f && AvatarPoseDriver.ArmsTracked(c))
                {
                    upAt = Now;
                    upFrom = hip.position;
                }
                if (upAt >= 0f)
                {
                    upTravel = Mathf.Max(upTravel, FlatDistance(hip.position, upFrom));
                    upSpeed = Mathf.Max(upSpeed, LevelSpeed(hip));
                }
                yield return null;
            }
            int fell = driver.HandBacks - backs;
            float fromAfar = driver.HandBackGap;
            string up = F(
                $"as the carry took it back the hip went {upTravel:0.00} m level and up to {upSpeed:0.0} m/s in 1.5 s, against {aloneNote}"
            );
            if (
                !down
                || upAt < 0f
                || fell != 1
                || thrown > HandBackHipSpeed
                || upTravel > getUp + StandingShove
                || upSpeed > getUpSpeed + ShoveSpeed
                || inBody > 0
            )
            {
                Fail(
                    F(
                        $"a fall with the pack Held in the {Side(a)} hand: arms let go {down} and came back {upAt >= 0f}, handed back to the game's weld {fell} times (1 expected) from {fromAfar:0.00} m off the game's hold, the hip then at up to {thrown:0.0} m/s within 0.5 s (limit {HandBackHipSpeed:0.0}); {up} (at most {StandingShove:0.0} m and {ShoveSpeed:0.0} m/s more); game weld seen {welded}, {inBody} frames free in its holder without the body pass; {driver.WeldWhy()}"
                    )
                );
                yield break;
            }
            // The carry takes the pack back onto its strap pose.
            bool still = held != null && HeldItem() == held;
            float gap = -1f;
            string lost = "the fall ended the carry: no get-up or hand-loss check";
            if (still)
            {
                end = Now + 3f;
                while (
                    Now < end
                    && !(
                        driver.HeldReleased
                        && driver.HeldItemGap >= 0f
                        && driver.HeldItemGap <= CarryBackGap
                    )
                )
                {
                    if (RidesInBody(driver, held))
                        inBody++;
                    yield return null;
                }
                gap = driver.HeldItemGap;
                if (!driver.HeldReleased || gap < 0f || gap > CarryBackGap || inBody > 0)
                {
                    Fail(
                        F(
                            $"after the get-up the pack in the {Side(a)} hand is not carried again: free carry {driver.HeldReleased}, {gap:0.000} m from its strap pose (limit {CarryBackGap:0.00}, -1 not hand-carried), {inBody} frames free in its holder without the body pass; {driver.WeldWhy()}"
                        )
                    );
                    yield break;
                }
                // The hip at rest first, or what is left of the get-up reads as the lost hand's doing. And the view
                // back on the body: detached, the pose keeps the hands it remembered on the body
                // (LocalAvatar.HoldHandsOnBody), so on e96a2764 the lost hand reached the carry 0.3-0.5 s late.
                float calm = Now;
                end = Now + 5f;
                while (Now < end && Now - calm < 0.5f)
                {
                    if (LevelSpeed(hip) > 0.15f || !Rig.RigDriver.ViewOnBody)
                        calm = Now;
                    yield return null;
                }
                bool atRest = Now - calm >= 0.5f;
                // The same 1.5 s twice: the hand tracked, then out of tracking for the first 0.5 s.
                backs = driver.HandBacks;
                float rest = 0f,
                    restSpeed = 0f,
                    shoved = 0f,
                    shovedSpeed = 0f,
                    onHold = -1f;
                int gameHold = 0,
                    weldFrames = 0;
                for (int pass = 0; pass < 2; pass++)
                {
                    var stood = hip.position;
                    float moved = 0f,
                        speed = 0f;
                    Script(a).Tracked = pass == 0;
                    end = Now + 1.5f;
                    while (Now < end)
                    {
                        if (pass == 1 && !Script(a).Tracked)
                        {
                            // Read while the hand is lost, the last read just before it comes back.
                            if (driver.OnGameHold)
                                gameHold++;
                            onHold = Vector3.Distance(
                                held.rig.position,
                                c.refs.items.GetItemHoldPos(held, true)
                            );
                        }
                        if (Now > end - 1f)
                            Script(a).Tracked = true;
                        if (driver.HandWelded(true, held) || driver.HandWelded(false, held))
                            weldFrames++;
                        if (RidesInBody(driver, held))
                            inBody++;
                        moved = Mathf.Max(moved, FlatDistance(hip.position, stood));
                        speed = Mathf.Max(speed, LevelSpeed(hip));
                        yield return null;
                    }
                    Script(a).Tracked = true;
                    if (pass == 0)
                        (rest, restSpeed) = (moved, speed);
                    else
                        (shoved, shovedSpeed) = (moved, speed);
                }
                int n = driver.HandBacks - backs;
                float backOn = driver.HeldItemGap;
                string travel = F(
                    $"the hip went {shoved:0.00} m level and up to {shovedSpeed:0.0} m/s in 1.5 s, against {rest:0.00} m and {restSpeed:0.0} m/s in the 1.5 s before with the hand tracked (hip at rest and the view on the body before both {atRest})"
                );
                if (
                    n != 0
                    || weldFrames > 0
                    || gameHold == 0
                    || !(onHold <= CarryBackGap)
                    || shoved > rest + StandingShove
                    || shovedSpeed > restSpeed + ShoveSpeed
                    || backOn < 0f
                    || backOn > CarryBackGap
                    || inBody > 0
                )
                {
                    Fail(
                        F(
                            $"the {Side(a)} hand out of tracking for 0.5 s with the pack Held: handed back to the game's weld {n} times (never, with the other arm tracked), a weld on it in {weldFrames} frames (none expected), carried on the game's hold in {gameHold} frames (some expected), {onHold:0.00} m from that hold as the hand came back (limit {CarryBackGap:0.00}), {travel} (at most {StandingShove:0.0} m and {ShoveSpeed:0.0} m/s more), {backOn:0.00} m from its strap pose 1 s after (limit {CarryBackGap:0.00}), {inBody} frames free in its holder without the body pass"
                        )
                    );
                    yield break;
                }
                lost = F(
                    $"hand lost 0.5 s: on the game's hold in {gameHold} frames, {onHold:0.00} m from it, no weld; {travel}; then {backOn:0.00} m from its strap pose"
                );
            }
            yield return ClearBack();
            yield return GripTo(a, 0f, 0.1f);
            yield return StandUp(a);
            notes.Add(
                F(
                    $"{Side(a)}: fall handed back {fell}x from {fromAfar:0.00} m off the game's hold, hip then up to {thrown:0.0} m/s (game weld seen {welded}); {up}; carried again {gap:0.00} m from its strap pose; {lost}"
                )
            );
        }

        // Slot 3 selected as the arms blend back: the game welds the pack (our attach declines) and the carry frees
        // it a tick later, inside the equip's settle.
        yield return WearNew(prefab);
        if (!stepOk)
            yield break;
        c.photonView.RPC("RPCA_Fall", Photon.Pun.RpcTarget.All, 2f, 0f);
        yield return WaitFor(() => !AvatarPoseDriver.ArmsTracked(c), 2f);
        yield return WaitFor(() => AvatarPoseDriver.ArmsTracked(c), 8f);
        int declines = driver.GameWeldEquips;
        float armsThen = driver.ArmWeight;
        c.refs.items.EquipSlot(Optionable<byte>.Some(3));
        var from = hip.position;
        float equipped = 0f,
            equippedSpeed = 0f,
            armAt = -1f;
        int free = 0;
        bool gameWeld = false;
        inBody = 0;
        // Each frame of the equip, for a spike: the hip's level speed, the arms, the welds, whether the carry has it,
        // and the pack against its hold target (where the free carry drives it) with its own speed.
        var trace = new List<string>();
        int peakFrame = -1;
        float peakSpeed = -1f;
        float pressAt = Now;
        end = Now + 1.5f;
        while (Now < end)
        {
            var it = HeldItem();
            string packNote = "no pack held";
            if (it is Backpack)
            {
                if (armAt < 0f)
                    armAt = driver.ArmWeight;
                bool wl = driver.HandWelded(true, it),
                    wr = driver.HandWelded(false, it);
                gameWeld |= wl || wr;
                if (driver.HeldReleased)
                    free++;
                if (RidesInBody(driver, it))
                    inBody++;
                packNote = driver.HeldTarget(out var tp, out var tr)
                    ? F(
                        $"weld L {wl} R {wr}, free {driver.HeldReleased}, pass {driver.BodyPassOn(it)}, pack {Vector3.Distance(it.rig.position, tp):0.00} m {Quaternion.Angle(it.rig.rotation, tr):0} deg off its target at {it.rig.linearVelocity.magnitude:0.0} m/s, swing {driver.StrapSwing:0} lift {driver.StrapLift:0.000}"
                    )
                    : F($"weld L {wl} R {wr}, free {driver.HeldReleased}, no target");
            }
            float hipSpeed = LevelSpeed(hip);
            if (hipSpeed > peakSpeed)
            {
                peakSpeed = hipSpeed;
                peakFrame = trace.Count;
            }
            trace.Add(
                F(
                    $"{Now - pressAt:0.000}s hip {hipSpeed:0.0} m/s arms {driver.ArmWeight:0.00}: {packNote}"
                )
            );
            equipped = Mathf.Max(equipped, FlatDistance(hip.position, from));
            equippedSpeed = Mathf.Max(equippedSpeed, hipSpeed);
            yield return null;
        }
        Plugin.Log.LogInfo(
            "[selftest] vr.594b equip at the get-up, per frame: " + string.Join(" | ", trace)
        );
        // The frames around the hip's peak, for the note.
        int from0 = Mathf.Max(0, peakFrame - 4);
        string around = string.Join(
            " | ",
            trace.GetRange(from0, Mathf.Min(trace.Count, peakFrame + 5) - from0)
        );
        // The part tests nothing unless the game welded the pack first and the carry then took it.
        declines = driver.GameWeldEquips - declines;
        string equipTravel = F(
            $"the hip went {equipped:0.00} m level and up to {equippedSpeed:0.0} m/s in 1.5 s, against {aloneNote}"
        );
        if (
            declines != 1
            || free == 0
            || inBody > 0
            || equipped > getUp + StandingShove
            || equippedSpeed > getUpSpeed + ShoveSpeed
        )
        {
            Fail(
                F(
                    $"slot 3 selected as the arms blend back (arms {armsThen:0.00} at the press, {armAt:0.00} when the pack was first held): the game welded it at the equip {declines} times (1 expected), {free} frames carried free after (some expected), {inBody} frames free in its holder without the body pass, {equipTravel} (at most {StandingShove:0.0} m and {ShoveSpeed:0.0} m/s more), game weld seen {gameWeld}; {driver.WeldWhy()}; around the hip's peak: {around}"
                )
            );
            yield break;
        }
        notes.Add(
            F(
                $"equip at the get-up: arms {armAt:0.00} when first held, the game welded it first, {free} frames carried free, {equipTravel}; around the hip's peak: {around}"
            )
        );
        yield return ClearBack();

        // A pass-out drops the Held pack by the body (solo only, as vr.590's).
        string passNote = "pass-out skipped (not solo)";
        if (Photon.Pun.PhotonNetwork.PlayerList.Length <= 1)
        {
            yield return TakeOffHeld(prefab, false);
            if (!stepOk)
                yield break;
            var before = new HashSet<Backpack>(
                Object.FindObjectsByType<Backpack>(FindObjectsSortMode.None)
            );
            backs = driver.HandBacks;
            inBody = 0;
            if (!SandboxActions.PassOut())
                passNote = "pass-out unavailable";
            else
            {
                var hipAt = hip.position;
                float backAt = -1f,
                    thrown = 0f;
                end = Now + 8f;
                while (Now < end && BackFilled(c))
                {
                    if (RidesInBody(driver, HeldItem()))
                        inBody++;
                    if (driver.HandBacks > backs)
                    {
                        if (backAt < 0f)
                            backAt = Now;
                        if (Now - backAt <= 0.5f)
                            thrown = Mathf.Max(thrown, hip.linearVelocity.magnitude);
                    }
                    hipAt = hip.position;
                    yield return null;
                }
                bool dropped = !BackFilled(c);
                yield return Wait(1f);
                Backpack lying = null;
                foreach (var b in Object.FindObjectsByType<Backpack>(FindObjectsSortMode.None))
                {
                    if (b != null && b.itemState == ItemState.Ground && !before.Contains(b))
                        lying = b;
                }
                float far = lying != null ? FlatDistance(lying.Center(), hipAt) : -1f;
                int fell = driver.HandBacks - backs;
                SandboxActions.Revive();
                yield return WaitFor(() => !c.data.passedOut && !c.data.fullyPassedOut, 6f);
                if (
                    !dropped
                    || lying == null
                    || far > PassOutDropNear
                    || fell > 1
                    || thrown > HandBackHipSpeed
                    || inBody > 0
                )
                {
                    Fail(
                        F(
                            $"a pass-out with the pack Held: dropped {dropped}, the pack lies {far:0.00} m from the body (limit {PassOutDropNear:0.0}, -1 none found), handed back to the game's weld {fell} times (at most 1) from {driver.HandBackGap:0.00} m off the game's hold, the hip then at up to {thrown:0.0} m/s within 0.5 s (limit {HandBackHipSpeed:0.0}), {inBody} frames free in its holder without the body pass"
                        )
                    );
                    yield break;
                }
                passNote = F(
                    $"pass-out handed back {fell}x, hip then up to {thrown:0.0} m/s, and dropped it {far:0.00} m from the body"
                );
            }
        }
        notes.Add(passNote);
        yield return ClearBack();
        yield return GripTo(false, 0f, 0.1f);
        yield return StandUp(false);
        stepNote = string.Join("; ", notes);
    }

    /// <summary>How far the corner of <paramref name="root"/>'s solid mesh and box colliders that sits deepest lies
    /// over the terrain or map under it (their own boxes, so a little under a rounded hull), with the item moved by
    /// <paramref name="move"/> (identity: as it lies). Negative in the ground; every corner is probed, since on a slope
    /// the lowest one need not be the deepest. NaN with no such collider or no ground within 1 m over and 2 m under
    /// any corner.</summary>
    static float GroundClearance(GameObject root, Matrix4x4 move)
    {
        float least = float.NaN;
        foreach (var col in root.GetComponentsInChildren<Collider>())
        {
            if (!col.enabled || col.isTrigger)
                continue;
            Bounds box;
            if (col is MeshCollider mesh && mesh.sharedMesh != null)
                box = mesh.sharedMesh.bounds;
            else if (col is BoxCollider b)
                box = new Bounds(b.center, b.size);
            else
                continue;
            var toWorld = move * col.transform.localToWorldMatrix;
            for (int i = 0; i < 8; i++)
            {
                var e = box.extents;
                var p = toWorld.MultiplyPoint3x4(
                    box.center
                        + new Vector3(
                            (i & 1) == 0 ? -e.x : e.x,
                            (i & 2) == 0 ? -e.y : e.y,
                            (i & 4) == 0 ? -e.z : e.z
                        )
                );
                if (
                    Physics.Raycast(
                        p + Vector3.up,
                        Vector3.down,
                        out var hit,
                        3f,
                        HelperFunctions.terrainMapMask,
                        QueryTriggerInteraction.Ignore
                    ) && !(hit.distance - 1f >= least)
                )
                    least = hit.distance - 1f;
            }
        }
        return least;
    }

    /// <summary>How far the lowest of a pack's held collider corners (<see cref="ItemHoldInfo.PackFeet"/>, in its item
    /// frame, as the strap solve probes them) lies over the terrain or map with the pack at <paramref name="pos"/>,
    /// <paramref name="rot"/>: negative in the ground, NaN with no ground within 1 m over and 2 m under any corner.
    /// For a stand-in, which has no colliders of its own.</summary>
    static float FeetClearance(Vector3[] feet, Vector3 pos, Quaternion rot)
    {
        float least = float.NaN;
        foreach (var f in feet)
        {
            var p = pos + (rot * f);
            if (
                Physics.Raycast(
                    p + Vector3.up,
                    Vector3.down,
                    out var hit,
                    3f,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                ) && !(hit.distance - 1f >= least)
            )
                least = hit.distance - 1f;
        }
        return least;
    }

    /// <summary>The worn Jetpack's fuel (0-100), read fresh: the slot's data entry (CharacterBackpackHandler.cs:138).</summary>
    static float JetFuel(Character c) =>
        c.player.backpackSlot.data != null
        && c.player.backpackSlot.data.TryGetDataEntry<FloatItemData>(DataEntryKey.Fuel, out var f)
            ? f.Value
            : 0f;

    /// <summary>vr.590's carry drops (#257): over the first <see cref="DropFirstSteps"/> physics steps after it
    /// spawns, the dropped pack moves no faster than <see cref="DropFirstSpeed"/> m/s (a pack spawned clear starts at
    /// rest and falls, 0.33 m/s faster each step: 0.98 m/s by the third in every clean drop, and 2.3-3.3 m/s by steps
    /// 7-10 when let go high, so only the first steps are judged; one spawned inside the body or the ground was thrown
    /// out at 2.85-5.7 m/s on its first step). Its spawn box is cleared within <see cref="PackSpawn.MaxPush"/>, flat,
    /// of the box where it was let go (the push out of the body, <see cref="Inventory.PackHold.LastDropFrom"/>), and
    /// comes to rest within <see cref="DropSettle"/> of where it spawned.</summary>
    const int DropFirstSteps = 3;
    const float DropFirstSpeed = 1.5f;

    /// <summary>How far, flat, the live pack's collider bounds may sit from the cleared box one physics step after the
    /// spawn: a step at <see cref="DropFirstSpeed"/>, plus 0.03 m, the offset between the live bounds and the cached box
    /// on every clean drop (0.020-0.030 m; a pack shoved on spawn read 0.105-0.132 m). Checks that the pack spawned
    /// where the drop cleared, not only what the drop logged.</summary>
    static float DropAtCleared => (DropFirstSpeed * Time.fixedDeltaTime) + 0.03f;

    /// <summary>Half a pack's height (about 1 m): how far its centre moves, flat, when it tips over from upright
    /// onto a side. Farther is a pack that slid or was thrown.</summary>
    const float DropSettle = 0.5f;

    /// <summary>A pack let go from the carry, followed from its spawn until it rests (<see cref="TrackDrop"/>).</summary>
    sealed class DropTrack
    {
        public Backpack Pack;
        public Vector3 Spawn;
        public Vector3 Cleared;
        public Vector3 Live;
        public bool AnyLive;
        public Vector3 Rest;
        public float FirstSpeed;
        public bool Rested;
        public bool Done;
        public readonly System.Text.StringBuilder Speeds = new();

        /// <summary>#399: physics steps in which a collider of the local body touched the pack while it was tracked,
        /// and the hip's flat distance to the pack's colliders at the end: a body that slid into the pack shows here.
        /// Logged, not judged: the rest clause still counts that movement.</summary>
        public int TouchSteps;
        public float HipToBox = float.NaN;
    }

    /// <summary>Every Backpack in the scene now, by instance id: a drop's new pack is the one not in it.</summary>
    static HashSet<int> PackIds()
    {
        var ids = new HashSet<int>();
        foreach (var b in Object.FindObjectsByType<Backpack>(FindObjectsSortMode.None))
            if (b != null)
                ids.Add(b.GetInstanceID());
        return ids;
    }

    /// <summary>Run beside the step (started before the drop): every physics step, the first new ground Backpack
    /// not in <paramref name="before"/>; then its speed each step until it is still for 0.3 s (4 s at most).</summary>
    static IEnumerator TrackDrop(HashSet<int> before, DropTrack t, float wait)
    {
        var tick = new WaitForFixedUpdate();
        float end = Now + wait;
        while (t.Pack == null && Now < end)
        {
            yield return tick;
            foreach (var b in Object.FindObjectsByType<Backpack>(FindObjectsSortMode.None))
                if (
                    b != null
                    && b.itemState == ItemState.Ground
                    && !before.Contains(b.GetInstanceID())
                )
                    t.Pack = b;
        }
        if (t.Pack == null || t.Pack.rig == null)
        {
            t.Done = true;
            yield break;
        }
        t.Spawn = t.Pack.Center();
        // The live pack's solid colliders against the box the drop cleared (ItemHoldInfo.PackDropFeet).
        bool anyCol = false;
        var live = default(Bounds);
        foreach (var col in t.Pack.GetComponentsInChildren<Collider>())
        {
            if (col.isTrigger || !col.enabled)
                continue;
            if (!anyCol)
                live = col.bounds;
            else
                live.Encapsulate(col.bounds);
            anyCol = true;
        }
        var box = Inventory.PackHold.LastDropBox;
        t.Cleared = box.center;
        t.Live = live.center;
        t.AnyLive = anyCol;
        Plugin.Log.LogInfo(
            F(
                $"[selftest] vr.590 drop spawn: root {t.Pack.transform.position} after the first step, live colliders {(anyCol ? F($"{live.min} to {live.max}") : "none")}, cleared box {box.min} to {box.max}; overlapping:{DropOverlaps(t.Pack)}"
            )
        );
        float still = 0f;
        int steps = 0;
        float stop = Now + 4f;
        while (t.Pack != null && Now < stop)
        {
            float v = t.Pack.rig.linearVelocity.magnitude;
            if (steps < DropFirstSteps)
                t.FirstSpeed = Mathf.Max(t.FirstSpeed, v);
            if (steps < 12)
                t.Speeds.Append(t.Speeds.Length > 0 ? " " : "").Append(F($"{v:0.00}"));
            steps++;
            still = v < 0.05f ? still + Time.fixedDeltaTime : 0f;
            if (BodyTouches(t.Pack))
                t.TouchSteps++;
            if (still >= 0.3f)
            {
                t.Rested = true;
                break;
            }
            yield return tick;
        }
        if (t.Pack != null)
        {
            t.Rest = t.Pack.Center();
            var hip = Character.localCharacter != null ? Character.localCharacter.refs.hip : null;
            if (hip != null && PackBounds(t.Pack, out var rested))
            {
                var at = hip.transform.position;
                var near = rested.ClosestPoint(at);
                t.HipToBox = FlatDistance(at, near);
            }
        }
        t.Done = true;
    }

    /// <summary>The pack's solid colliders' world bounds together; false for none.</summary>
    static bool PackBounds(Backpack pack, out Bounds bounds)
    {
        bounds = default;
        bool any = false;
        foreach (var col in pack.GetComponentsInChildren<Collider>())
        {
            if (col.isTrigger || !col.enabled)
                continue;
            if (!any)
                bounds = col.bounds;
            else
                bounds.Encapsulate(col.bounds);
            any = true;
        }
        return any;
    }

    /// <summary>A solid collider of the local character within 0.02 m of one of the pack's solid colliders' bounds
    /// (#399: the passed-out body sliding into the pack). Test-only, per physics step of a tracked drop.</summary>
    static bool BodyTouches(Backpack pack)
    {
        var me = Character.localCharacter;
        if (me == null)
            return false;
        foreach (var own in pack.GetComponentsInChildren<Collider>())
        {
            if (own.isTrigger || !own.enabled)
                continue;
            var b = own.bounds;
            foreach (var other in Physics.OverlapBox(b.center, b.extents + (Vector3.one * 0.02f)))
                if (!other.isTrigger && other.transform.IsChildOf(me.transform))
                    return true;
        }
        return false;
    }

    /// <summary>Every collider outside <paramref name="pack"/> that one of its solid colliders sits in, with the depth
    /// and whether it is the local character's: what shoved a drop that starts fast (#257).</summary>
    static string DropOverlaps(Backpack pack)
    {
        var sb = new System.Text.StringBuilder();
        var me = Character.localCharacter;
        foreach (var own in pack.GetComponentsInChildren<Collider>())
        {
            if (own.isTrigger || !own.enabled)
                continue;
            foreach (var other in Physics.OverlapBox(own.bounds.center, own.bounds.extents))
            {
                if (other.isTrigger || other.transform.IsChildOf(pack.transform))
                    continue;
                if (
                    !Physics.ComputePenetration(
                        own,
                        own.transform.position,
                        own.transform.rotation,
                        other,
                        other.transform.position,
                        other.transform.rotation,
                        out _,
                        out float depth
                    )
                )
                    continue;
                bool body = me != null && other.transform.IsChildOf(me.transform);
                sb.Append(
                    F(
                        $" {other.name}<{other.transform.root.name}>{(body ? " body" : "")} {depth:0.000} m;"
                    )
                );
            }
        }
        return sb.Length > 0 ? sb.ToString() : " none";
    }

    /// <summary>A drop's judge line: null when it passes, else why. <paramref name="from"/> is the box's centre where
    /// it was let go (<see cref="Inventory.PackHold.LastDropFrom"/>).</summary>
    static string DropVerdict(DropTrack t, Vector3 from, string what, out string note)
    {
        note =
            t.Pack == null
                ? F($"{what}: no new pack")
                : F(
                    $"{what}: cleared {FlatDistance(t.Cleared, from):0.00} m flat from where it was let go, live {FlatDistance(t.Live, t.Cleared):0.000} m from the cleared box after the first step, first {DropFirstSteps} steps at most {t.FirstSpeed:0.00} m/s (speeds {t.Speeds}), rests {FlatDistance(t.Rest, t.Spawn):0.00} m flat from its spawn{(t.Rested ? "" : " (still moving after 4 s)")}, the body touched it in {t.TouchSteps} steps, hip {t.HipToBox:0.00} m flat from its colliders at the end"
                );
        if (t.Pack == null)
            return note + ": " + GroundPacksNote(from);
        bool ok =
            t.FirstSpeed <= DropFirstSpeed
            && t.Rested
            && FlatDistance(t.Cleared, from) <= PackSpawn.MaxPush + PackSpawn.PushStep
            && t.AnyLive
            && FlatDistance(t.Live, t.Cleared) <= DropAtCleared
            && FlatDistance(t.Rest, t.Spawn) <= DropSettle;
        return ok
            ? null
            : F(
                $"{note} (limits {DropFirstSpeed:0.0} m/s, cleared within {PackSpawn.MaxPush:0.00} m, live within {DropAtCleared:0.000} m of it, at rest within {DropSettle:0.00} m of the spawn)"
            );
    }

    /// <summary>The centre of <paramref name="root"/>'s enabled renderers' world bounds.</summary>
    static bool DrawnCentre(GameObject root, out Vector3 centre)
    {
        centre = default;
        bool any = false;
        var bounds = default(Bounds);
        foreach (var r in root.GetComponentsInChildren<Renderer>())
        {
            if (!r.enabled || !r.gameObject.activeInHierarchy || r is ParticleSystemRenderer)
                continue;
            if (!any)
                bounds = r.bounds;
            else
                bounds.Encapsulate(r.bounds);
            any = true;
        }
        if (any)
            centre = bounds.center;
        return any;
    }
}
