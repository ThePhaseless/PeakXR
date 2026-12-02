using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// vr.610 (#162): with every pocket full (the three hotbar slots and the temporary slot under the held Apple,
/// decomp Player.cs:272-291), a grab that would pocket an item gets exactly one PocketsFull buzz, whichever route
/// refuses it.
/// <list type="bullet">
/// <item>Phase 1, the local refusal: the free hand grips Bandages held in the air. PhysicalInteraction.cs:1200-1222
/// (the GrabItem case, a pocketing grab with no pocket free) and :1593-1597 (the in-reach pickup, no pocket free)
/// both refuse at the hand before any pickup RPC, so the step judges the cue whichever one the grip takes.</item>
/// <item>Phase 2, the master's refusal: <c>Item.DenyPickupRPC</c> (decomp Item.cs:599-603, sent when AddItem fails,
/// Item.cs:578-641) reaches InteractPatches.cs:479-490 and PhysicalInteraction.cs:1770-1784, which cue the hand
/// nearest the item. A second handler on that RPC (#162: an Occupied cue beside PocketsFull) shows as two counts.</item>
/// </list>
/// </summary>
internal sealed partial class SelfTestRunner
{
    IEnumerator PocketsFullGrabStep()
    {
        var c = Character.localCharacter;
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        var filler = FindItem(SandboxActions.Items, "Bandages");
        if (apple == null || filler == null || !PhotonNetwork.IsMasterClient)
        {
            stepSkip =
                apple == null ? "no Apple item"
                : filler == null ? "no Bandages item"
                : "filling the pockets needs the master client";
            yield break;
        }
        // Runs after the teardown has dropped the held Apple, so the hands are empty.
        OnRestore(() =>
        {
            if (c != null)
                EmptyHotbar(c);
        });
        for (byte i = 0; i < 3; i++)
        {
            var slot = c.player.GetItemSlot(i);
            if (slot != null && slot.IsEmpty())
                c.player.AddItem(filler.itemID, null, out _);
        }
        // With the belt full the given Apple lands in the temporary slot and in the hand (Player.cs:137-141).
        yield return GiveAndHold(apple);
        if (!stepOk)
            yield break;
        if (c.player.HasEmptySlot(apple.itemID))
        {
            Fail("setup: pockets not full (slots: " + PocketsFullSlots(c.player) + ")");
            yield break;
        }
        bool b = !LocalHold.ItemInLeftHand;
        // The Apple hand holds on, as a player's does, through both phases.
        yield return GripTo(!b, 1f, 0.1f);

        // Phase 1: the free hand grips Bandages held still in the air ahead, on its own side.
        var rig = VRRig.Instance;
        HeadFrame(out var head, out var forward, out var right);
        var spot = rig.Origin.TransformPoint(
            head + forward * 0.45f + (b ? -right : right) * 0.2f + Vector3.down * 0.3f
        );
        var bandages = SpawnTestItem("Bandages", spot);
        if (bandages == null)
            yield break;
        yield return Wait(0.2f);
        yield return MoveTo(b, () => bandages != null ? bandages.Center() : spot, 0.4f);
        if (OverReach(b) is { } far)
        {
            Fail("setup: " + far);
            yield break;
        }
        yield return null;
        Affordance.ResetGate();
        int before = Affordance.Count;
        float mark = CueMark();
        yield return GripTo(b, 1f, 0.1f);
        // Count first, so a doubled cue fails with its count rather than as a missing buzz.
        yield return WaitFor(
            () => CueLog.Capture.Buzzed(b, DenyReason.PocketsFull, mark, out _),
            1.5f
        );
        int first = Affordance.Count - before;
        if (first != 1 || Affordance.LastReason != DenyReason.PocketsFull)
            Fail(
                $"phase 1: {first} cues for one refused grab (last {PocketsFullLast()}), want one PocketsFull"
            );
        yield return ExpectBuzz(b, DenyReason.PocketsFull, mark, 1.5f);
        string firstNote = cueNote;
        if (CueLog.Capture.Hand(!b).ReasonAt >= mark)
            Fail(
                $"phase 1: the Apple hand got {CueLog.Capture.Hand(!b).Reason} from the other hand's grab"
            );
        if (bandages == null || !bandages.gameObject.activeInHierarchy)
            Fail("phase 1: the refused Bandages left the world");
        else if (HeldItem() == null || HeldItem().itemID != apple.itemID)
            Fail("phase 1: the Apple is no longer held");
        if (!stepOk)
            yield break;
        yield return GripTo(b, 0f, 0.1f);
        yield return null;

        // Phase 2: the master's refusal, as the RPC arrives; its handlers run inside the call.
        Affordance.ResetGate();
        before = Affordance.Count;
        mark = CueMark();
        bandages.DenyPickupRPC();
        yield return WaitFor(
            () => CueLog.Capture.Buzzed(b, DenyReason.PocketsFull, mark, out _),
            1f
        );
        int second = Affordance.Count - before;
        if (
            second != 1
            || Affordance.LastReason != DenyReason.PocketsFull
            || Affordance.LastLeft != b
        )
            Fail(
                $"phase 2: {second} cues for one DenyPickupRPC (last {PocketsFullLast()}), want one PocketsFull (#162)"
            );
        yield return ExpectBuzz(b, DenyReason.PocketsFull, mark, 1f);
        if (CueLog.Capture.Hand(!b).ReasonAt >= mark)
            Fail(
                $"phase 2: the Apple hand got {CueLog.Capture.Hand(!b).Reason}, not the hand nearest the Bandages"
            );
        if (bandages == null || !bandages.gameObject.activeInHierarchy)
            Fail("phase 2: the Bandages are not back in the world after DenyPickupRPC");
        Note($"grab: {firstNote} ({first} cue); DenyPickupRPC: {cueNote} ({second} cue)");
    }

    static string PocketsFullLast() =>
        $"{Affordance.LastReason} on the {(Affordance.LastLeft ? "left" : "right")} hand";

    static string PocketsFullSlots(Player p)
    {
        var names = new List<string>();
        foreach (var slot in p.itemSlots)
            names.Add(slot == null || slot.IsEmpty() ? "empty" : slot.GetPrefabName());
        names.Add("temp " + (p.tempFullSlot.IsEmpty() ? "empty" : p.tempFullSlot.GetPrefabName()));
        return string.Join(", ", names);
    }
}
