using System.Collections;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Inventory;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// Issue #14 steps: letting a held item go into a backpack on the ground (vr.284). vr.283 (feed a friend) and vr.285
/// (stash into a friend's pack) are retired: the single-player script runs offline only and has no second player;
/// the two-client checkpoints <c>feed</c> and <c>vr.330-pack-stash</c> cover them.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>
    /// vr.284: an Apple in hand, the hand brought into a backpack lying ahead, shows the would-go-in pin
    /// (<see cref="PackStash.Over"/>, verdict None); opening the grip there stashes it (Backpack.Stash, Backpack.cs:119)
    /// and the Apple is in the pack's pockets, not in hand nor on the ground.
    /// </summary>
    IEnumerator GroundPackStashStep()
    {
        var c = Character.localCharacter;
        Item packPrefab = null;
        foreach (var it in SandboxActions.Items)
        {
            if (it is Backpack b && b.backpackType == BackpackSlot.BackpackType.Backpack)
                packPrefab = it;
        }
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        if (packPrefab == null || apple == null)
        {
            Fail("needs a Backpack and an Apple item");
            yield break;
        }
        var rig = VRRig.Instance;
        if (!ClearHeading(c, rig, out float turn, out string obstacle))
        {
            Fail("no open ground to drop the pack on in any heading: " + obstacle);
            yield break;
        }
        rig.RotateYaw(turn);
        yield return Wait(0.5f);
        if (!SandboxActions.SpawnItemAt(packPrefab, GroundAhead(PropSetOut)))
        {
            Fail(SandboxActions.LastMessage);
            yield break;
        }
        spawned.Add(SandboxActions.LastSpawned);
        var pack = SandboxActions.LastSpawned.GetComponent<Backpack>();
        yield return Wait(0.8f);
        yield return GiveAndHold(apple);
        if (!stepOk)
            yield break;
        bool left = LocalHold.ItemInLeftHand;
        yield return GripTo(left, 1f, 0.1f);
        yield return ReachDown(left, () => pack.Center(), 0.6f);
        if (OverReach(left) is { } far)
        {
            Fail(far);
            yield break;
        }
        var stash = PackStash.Instance;
        yield return Until(
            () => stash.Over && stash.Verdict == DenyReason.None,
            1f,
            "no would-go-in cue with the Apple in the pack"
        );
        if (!stepOk)
        {
            stepNote = F(
                $"over {stash.Over}, verdict {stash.Verdict}, hand {Vector3.Distance(rig.Hand(left).position, pack.Center()):0.00} m from the pack"
            );
            yield break;
        }
        yield return ShotAt("vr-284-ground-pack-stash", pack.Center(), 1f);
        // The pocket the pin shows, which the release must use (#105).
        int shown = stash.Pocket;
        yield return GripTo(left, 0f, 0.3f);
        yield return Until(() => HeldItem() == null, 2f, "the Apple stayed in hand on release");
        if (!stepOk)
            yield break;
        yield return Wait(0.3f);
        int at = -1;
        var slots = pack.GetData<BackpackData>(DataEntryKey.BackpackData).itemSlots;
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i] != null && !slots[i].IsEmpty() && slots[i].prefab.itemID == apple.itemID)
                at = i;
        }
        var dropped = NewItem(apple.itemID);
        yield return StandUp(left);
        if (at < 0)
            Fail(
                dropped != null
                    ? "the Apple fell to the ground instead"
                    : "the Apple is not in the pack"
            );
        else if (at != shown)
            Fail($"the pin showed pocket {shown} and the Apple went into pocket {at}");
        else
            stepNote = $"stashed into pocket {at} of the ground pack, the one the pin showed";
    }
}
