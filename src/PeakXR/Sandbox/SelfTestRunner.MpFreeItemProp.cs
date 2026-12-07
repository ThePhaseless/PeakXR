using System;
using System.Collections;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// vr.509b (#295 gap 4): vr.509's hollow prop on both clients, so a peer's copy of A's held item meets the same
/// prop A's own does. A peer's copy rides free (no weld on peers, MP run 17), so only the guards keep it out.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>How long (s) vr.509b waits after opening a peer window before the hand moves: B opens it on its next
    /// request poll, and a move before that goes unsampled.</summary>
    const float PropWindowLead = 0.5f;

    /// <summary>
    /// <c>vr.509b-mp-free-item-prop</c>: a Torch B spawns, held in the right hand at vr.504's neutral pose, with
    /// vr.509's hollow box 0.03 m past it, built by A and, through <see cref="MpRequest.TestProp"/>, by B at the same
    /// world point and facing. Two peer windows, each moving the hand 0.5 s after it opens: <c>prop-snap</c> puts the controller at the box's centre in one frame
    /// for 1 s, <c>prop-carry</c> moves it there in 0.1 s and holds it 0.9 s; each then rests 2 s. A never lets its
    /// own weld go: B's copy is the subject, and B's copy sampler logs how deep the copy's item went into B's box
    /// (<c>propIn</c>, <c>propInMax</c>), which mp-check judges (<c>vr.509b-peer-prop</c>). SKIP when no torch is
    /// reached or the observer has no <c>test-prop</c>.
    /// </summary>
    IEnumerator MpFreeItemProp()
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        if (AvatarPoseDriver.Of(c) == null || !AvatarConfig.Instance.RetargetItems)
        {
            SetupSkip("no pose driver, or Avatar.RetargetItems off (the game's own hold)");
            yield break;
        }
        yield return GrabReachable(
            x => x.name.StartsWith("Torch", StringComparison.Ordinal),
            spawn: "Torch"
        );
        if (!stepOk || stepSkip != null)
            yield break;
        var item = HeldItem();
        if (item == null || LocalHold.ItemInLeftHand)
        {
            SetupSkip("no torch reached in the right hand");
            yield break;
        }
        HeadFrame(out var head, out var forward, out var right);
        GameObject box = null;
        bool propOnB = false;
        // Any end, a timeout too, frees the hand's turn and takes the prop down on both clients for the steps after.
        bodyRestore = () =>
        {
            Remove(box);
            FreeTurn(false);
            if (propOnB)
                SendRequest(MpRequest.Line(++mpRequestId, MpRequest.TestPropOff, Unix), out _);
        };
        HoldTurn(false, HandLook(forward, Vector3.up));
        var rest = head + forward * 0.35f + Vector3.down * 0.35f + right * 0.18f;
        yield return MoveTrack(false, rest, 0.4f);
        // Past the equip's attach and the weld gate's own wait (AvatarPoseDriver.AttachSettle).
        yield return Wait(1.2f);
        if (item == null || HeldItem() != item)
        {
            Fail("the torch left the hand before the prop went up");
            yield break;
        }

        // vr.509's placement: the near face 0.03 m past the torch at rest, once 0.1 m farther when a character is in it.
        var origin = VRRig.Instance.Origin;
        var ahead = Flat(origin.TransformDirection(forward));
        var facing = Quaternion.LookRotation(ahead);
        var restWorld = origin.TransformPoint(rest);
        float reach = 0f;
        foreach (var col in SolidColliders(item))
            reach = Mathf.Max(
                reach,
                Vector3.Dot(col.bounds.center - restWorld, ahead) + Reach(col.bounds, ahead)
            );
        var centre = Vector3.zero;
        bool clear = false;
        for (int i = 0; i < 2 && !clear; i++)
        {
            centre = restWorld + ahead * (reach + 0.03f + 0.1f * i + 0.5f * PropEdge);
            clear = !Physics.CheckBox(
                centre,
                0.5f * PropEdge * Vector3.one,
                facing,
                HelperFunctions.CharacterMask,
                QueryTriggerInteraction.Ignore
            );
        }
        if (!clear)
        {
            SetupSkip("the test box would overlap a character (the host in front of A?)");
            yield break;
        }
        var centreTracking = origin.InverseTransformPoint(centre);
        box = MakeHollowProp(centre, facing);
        // Set before the ask: an answer later than its wait still leaves B's box up.
        propOnB = true;
        yield return Ask(MpRequest.TestProp, 5f, ahead, from: centre, optional: true);
        if (AskFailed)
        {
            SetupSkip("observer has no test-prop (rebuild it): " + askNote);
            yield break;
        }

        PeerBegin(c, "vr.509b-mp-free-item-prop");
        // The snap: the controller inside the box in one frame.
        PeerOpen("prop-snap");
        // B opens the window on its next request poll (0.25 s): the move waits for it.
        yield return Wait(PropWindowLead);
        SetHand(false, centreTracking);
        yield return Wait(1f);
        SetHand(false, rest);
        yield return Wait(2f);
        PeerClose();
        // The carry: 0.1 s into the box (about 4 m/s, #206's carry), 0.9 s at its centre.
        PeerOpen("prop-carry");
        yield return Wait(PropWindowLead);
        var from = Script(false).Position;
        float start = Now;
        while (Now - start < 1f)
        {
            SetHand(
                false,
                HandScript.Along(from.N(), centreTracking.N(), (Now - start) / 0.1f).U()
            );
            yield return null;
        }
        SetHand(false, rest);
        yield return Wait(2f);
        PeerClose();

        bool held = item != null && HeldItem() == item;
        yield return Ask(MpRequest.TestPropOff, optional: true);
        propOnB = AskFailed;
        Remove(box);
        if (!held)
        {
            Fail("the torch left the hand during the prop windows");
            yield break;
        }
        yield return MpDropHeld();
    }
}
