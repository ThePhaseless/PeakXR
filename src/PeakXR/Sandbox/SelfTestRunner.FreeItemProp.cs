using System.Collections;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// vr.509: a free held torch pushed into a hollow concave prop never ends with its centre inside it, and with the
/// controller back at rest it comes back to its pose and weld (#206: a free torch snapped or carried into the scout
/// cannon's concave mesh stayed there).
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The hollow test box's edge, metres.</summary>
    const float PropEdge = 0.6f;

    /// <summary>How far the torch's centre may go inside the box, metres, before it counts as inside.</summary>
    const float PropInside = 0.02f;

    /// <summary>
    /// vr.509: a Torch in the right hand at vr.504's neutral pose, with a hollow 0.6 m box (a concave MeshCollider on
    /// Map, as both of the scout cannon's colliders are) whose near face is 0.03 m past the torch. Case 1: the weld is
    /// let go once with the controller put at the box's centre in one frame (the snap). Case 2: the controller moves
    /// there in 0.1 s (about 4 m/s, #206's 4.7 m/s carry) and stays 0.9 s while the weld is let go every fixed tick, so
    /// the torch rides the free velocity carry throughout. Each time the torch's centre never goes more than 0.02 m
    /// inside the box, and with the controller back at rest it is on its pose (0.05 m) and in its weld within 2 s.
    /// </summary>
    IEnumerator FreeItemPropStep()
    {
        var c = Character.localCharacter;
        var driver = AvatarPoseDriver.Of(c);
        if (!VRSession.Active || driver == null)
        {
            stepSkip = "flat play or no pose driver";
            yield break;
        }
        if (!AvatarConfig.Instance.RetargetItems)
        {
            stepSkip = "Avatar.RetargetItems off: the game's own hold, not PeakXR's";
            yield break;
        }
        // vr.504's neutral right hand: fist low before the chest, fingers ahead, thumb up.
        HeadFrame(out var head, out var forward, out var right);
        HoldTurn(false, HandLook(forward, Vector3.up));
        var rest = head + forward * 0.35f + Vector3.down * 0.35f + right * 0.18f;
        yield return MoveTrack(false, rest, 0.4f);

        var torch = FindItem(SandboxActions.Items, "Torch");
        if (torch == null || !SandboxActions.GiveItem(torch, false))
        {
            Fail("no torch to hold");
            yield break;
        }
        LocalHold.ItemInLeftHand = false;
        LocalHold.TwoHand = false;
        yield return WaitFor(() => c.data.currentItem != null, 3f);
        var item = c.data.currentItem;
        if (item == null)
        {
            Fail("the torch never reached the hand");
            yield break;
        }
        // Past the equip's attach and the weld gate's own wait (AvatarPoseDriver.AttachSettle).
        yield return Wait(1.2f);

        // A static concave mesh on Map, like the cannon's Mesh_InnerWalls.
        var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = "PeakXR_TestHollowProp";
        box.layer = LayerMask.NameToLayer("Map");
        bodyRestore = () =>
        {
            if (box != null)
                Object.Destroy(box);
            FreeTurn(false);
            var held = HeldItem();
            var view = held != null ? held.GetComponent<PhotonView>() : null;
            if (view != null && (view.IsMine || PhotonNetwork.IsMasterClient))
                PhotonNetwork.Destroy(held.gameObject);
        };
        Object.DestroyImmediate(box.GetComponent<BoxCollider>());
        var mesh = box.AddComponent<MeshCollider>();
        mesh.sharedMesh = box.GetComponent<MeshFilter>().sharedMesh;
        mesh.convex = false;
        box.transform.localScale = Vector3.one * PropEdge;
        var origin = VRRig.Instance.Origin;
        // The near face 0.03 m clear of the torch as it lies at rest: a face put through the torch starts it inside
        // the wall, which no guard can undo (the first runs put the face 0.04 m into it).
        float reach = 0f;
        var ahead = origin.TransformDirection(forward).normalized;
        var restWorld = origin.TransformPoint(rest);
        foreach (var col in item.GetComponentsInChildren<Collider>())
        {
            if (col.isTrigger || !col.enabled)
                continue;
            var b = col.bounds;
            reach = Mathf.Max(
                reach,
                Vector3.Dot(b.center - restWorld, ahead)
                    + Mathf.Abs(ahead.x) * b.extents.x
                    + Mathf.Abs(ahead.y) * b.extents.y
                    + Mathf.Abs(ahead.z) * b.extents.z
            );
        }
        // Measured in world metres, so placed there: the rig's scale is not 1.
        var centreTracking = origin.InverseTransformPoint(
            restWorld + ahead * (reach + 0.03f + 0.5f * PropEdge)
        );
        bool PlaceBox()
        {
            box.transform.SetPositionAndRotation(
                origin.TransformPoint(centreTracking),
                origin.rotation * Quaternion.LookRotation(forward)
            );
            Physics.SyncTransforms();
            return !Physics.CheckBox(
                box.transform.position,
                0.5f * PropEdge * Vector3.one,
                box.transform.rotation,
                HelperFunctions.CharacterMask,
                QueryTriggerInteraction.Ignore
            );
        }
        if (!PlaceBox())
        {
            // Once 0.1 m farther: still past ItemFollow.SnapGap from rest.
            centreTracking += forward * (0.1f / origin.lossyScale.x);
            if (!PlaceBox())
            {
                Fail("the test box overlaps the holder (a harness problem, not a #206 result)");
                yield break;
            }
        }

        // Positive inside the box: how far the point is from its nearest face, metres.
        float InsideDepth(Vector3 world)
        {
            var p = box.transform.InverseTransformPoint(world);
            return (0.5f - Mathf.Max(Mathf.Abs(p.x), Mathf.Max(Mathf.Abs(p.y), Mathf.Abs(p.z))))
                * PropEdge;
        }
        bool Back() =>
            item != null
            && !driver.HeldReleased
            && driver.HeldTarget(out var pose, out _)
            && Vector3.Distance(item.transform.position, pose) <= 0.05f
            && InsideDepth(item.Center()) <= PropInside;

        // Case 1, the snap: the controller put inside the box and the weld let go in the same frame.
        SetHand(false, centreTracking);
        driver.LetGoForSelfTest();
        Plugin.Log.LogInfo(
            "[selftest] vr.509 case 1: the weld let go, the controller put inside the box"
        );
        float maxIn1 = float.NegativeInfinity;
        float start = Now;
        while (Now - start < 1f && item != null)
        {
            maxIn1 = Mathf.Max(maxIn1, InsideDepth(item.Center()));
            yield return null;
        }
        string why1 = driver.WeldWhy();
        SetHand(false, rest);
        start = Now;
        yield return WaitFor(Back, 2f);
        string back1 = Back() ? F($"{Now - start:0.00} s") : "never";
        Plugin.Log.LogInfo(
            F(
                $"[selftest] vr.509 case 1: centre up to {maxIn1:0.000} m inside, back {back1}; {why1}"
            )
        );

        // Case 2, the velocity carry held free: 0.1 s into the box, then 0.9 s at its centre, let go every fixed tick
        // (once a frame, a long frame outlasts the gate's 0.08 s rejoin and welds it).
        var tick = new WaitForFixedUpdate();
        Plugin.Log.LogInfo(
            "[selftest] vr.509 case 2: the weld held let go each fixed tick through a 0.1 s push into the box and 0.9 s at its centre"
        );
        bool everWelded = false;
        float maxIn2 = float.NegativeInfinity;
        var from = Script(false).Position;
        start = Now;
        bool first = true;
        while (Now - start < 1f && item != null)
        {
            SetHand(
                false,
                HandScript.Along(from.N(), centreTracking.N(), (Now - start) / 0.1f).U()
            );
            if (!first)
                everWelded |= !driver.HeldReleased;
            first = false;
            driver.LetGoForSelfTest();
            maxIn2 = Mathf.Max(maxIn2, InsideDepth(item.Center()));
            yield return tick;
        }
        string why2 = driver.WeldWhy();
        SetHand(false, rest);
        start = Now;
        yield return WaitFor(Back, 2f);
        string back2 = Back() ? F($"{Now - start:0.00} s") : "never";
        Plugin.Log.LogInfo(
            F(
                $"[selftest] vr.509 case 2: centre up to {maxIn2:0.000} m inside, ever welded {everWelded}, back {back2}; {why2}"
            )
        );

        var note = F(
            $"snap: centre up to {maxIn1:0.000} m inside, back {back1} ({why1}); carry: centre up to {maxIn2:0.000} m inside, back {back2} ({why2})"
        );
        if (HeldItem() == null)
            Fail("the torch left the hand: " + note);
        else if (everWelded)
            Fail("the torch was not free during the carry: " + note);
        else if (maxIn1 > PropInside || maxIn2 > PropInside)
            Fail("the free torch went inside the concave prop: " + note);
        else if (back1 == "never" || back2 == "never")
            Fail("the torch stayed in the prop or off its pose and weld: " + note);
        else
            stepNote = note;
    }
}
