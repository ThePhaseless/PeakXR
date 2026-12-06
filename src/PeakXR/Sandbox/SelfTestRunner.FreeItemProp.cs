using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// vr.509: a free held torch pushed into a hollow concave prop never ends with its centre inside it, and with the
/// controller back at rest it comes back to its pose and weld (#206: a free torch snapped or carried into the scout
/// cannon's concave mesh stayed there). Cases 3-7 cover the guard gaps #206 left (#295), case 8 the narrow phase
/// behind the probe box.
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
    /// Then, one per #295 gap, each failing on its own line: case 3 (gap 1) the torch put inside the box comes out
    /// through its place by a snap, never the far side and never through a face; case 4 (gap 2) an upright torch's top
    /// does not cross a slab its centre clears; case 5 (gap 5) a diagonal torch beside a wall it does not touch still
    /// follows its controller; case 6 (gap 6) a free torch 0.8 m out behind a panel goes to its clear place by a snap,
    /// with no far rejoin and no release loop after; case 7 (gap 3) the Scout Cannon item
    /// snaps (<see cref="AvatarPoseDriver.SnapCount"/>); case 8 an Apple Berry follows its controller along a slab its
    /// probe box's corner reaches but its own collider clears, and stays out of it when pushed in.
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

        // Every prop the step builds; the step's end removes them and the held item.
        var made = new List<GameObject>();
        bodyRestore = () =>
        {
            foreach (var prop in made)
                Remove(prop);
            FreeTurn(false);
            var held = HeldItem();
            var view = held != null ? held.GetComponent<PhotonView>() : null;
            if (view != null && (view.IsMine || PhotonNetwork.IsMasterClient))
                PhotonNetwork.Destroy(held.gameObject);
        };
        var origin = VRRig.Instance.Origin;
        // The near face 0.03 m clear of the torch as it lies at rest: a face put through the torch starts it inside
        // the wall, which no guard can undo (the first runs put the face 0.04 m into it).
        float reach = 0f;
        var ahead = origin.TransformDirection(forward).normalized;
        var rightW = origin.TransformDirection(right).normalized;
        var restWorld = origin.TransformPoint(rest);
        foreach (var col in SolidColliders(item))
            reach = Mathf.Max(
                reach,
                Vector3.Dot(col.bounds.center - restWorld, ahead) + Reach(col.bounds, ahead)
            );
        // Measured in world metres, so placed there: the rig's scale is not 1.
        var centreTracking = origin.InverseTransformPoint(
            restWorld + ahead * (reach + 0.03f + 0.5f * PropEdge)
        );
        // A static concave mesh on Map, like the cannon's Mesh_InnerWalls.
        var box = MakeHollowProp(
            origin.TransformPoint(centreTracking),
            origin.rotation * Quaternion.LookRotation(forward)
        );
        made.Add(box);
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
        // On its pose (0.05 m) and in its weld: the item is read when called, so case 7's cannon counts too.
        bool OnPose() =>
            item != null
            && !driver.HeldReleased
            && driver.HeldTarget(out var pose, out _)
            && Vector3.Distance(item.transform.position, pose) <= 0.05f;
        bool Back(System.Func<bool> outside) => OnPose() && outside();
        bool OutOfBox() => InsideDepth(item.Center()) <= PropInside;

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
        yield return WaitFor(() => Back(OutOfBox), 2f);
        string back1 = Back(OutOfBox) ? F($"{Now - start:0.00} s") : "never";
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
        yield return WaitFor(() => Back(OutOfBox), 2f);
        string back2 = Back(OutOfBox) ? F($"{Now - start:0.00} s") : "never";
        Plugin.Log.LogInfo(
            F(
                $"[selftest] vr.509 case 2: centre up to {maxIn2:0.000} m inside, ever welded {everWelded}, back {back2}; {why2}"
            )
        );

        var fails = new List<string>();
        var notes = new List<string>
        {
            F(
                $"case 1 snap: centre up to {maxIn1:0.000} m inside, back {back1} ({why1}); case 2 carry: centre up to {maxIn2:0.000} m inside, back {back2} ({why2})"
            ),
        };
        if (HeldItem() == null)
        {
            Fail("the torch left the hand: " + notes[0]);
            yield break;
        }
        if (everWelded)
            fails.Add("case 2: the torch was not free during the carry");
        if (maxIn1 > PropInside || maxIn2 > PropInside)
            fails.Add("cases 1-2: the free torch went inside the concave prop");
        if (back1 == "never" || back2 == "never")
            fails.Add("cases 1-2: the torch stayed in the prop or off its pose and weld");

        // Puts the free torch's centre at a point in one physics tick, past the weld. The weld is let go each tick until
        // it is gone (a let-go within the gate's rejoin hold welds it again), then a frame for the hand to move. A weld
        // formed in that frame is destroyed at once: a let-go leaves the joint to the next tick's deferred Destroy, and
        // it dragged the put torch back to the hand (b29 g1r/g3/g4, #295).
        IEnumerator PutTorch(Vector3 centre)
        {
            float until = Now + 0.5f;
            while (item != null && driver.Welds(item.rig) && Now < until)
            {
                driver.LetGoForSelfTest();
                yield return tick;
            }
            yield return null;
            yield return tick;
            if (item == null)
                yield break;
            driver.LetGoForSelfTest();
            driver.DestroyItemJoint(now: true);
            var body = item.rig;
            var pos = body.position + (centre - item.Center());
            body.position = pos;
            item.transform.SetPositionAndRotation(pos, body.rotation);
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            Physics.SyncTransforms();
        }

        // Case 3 (#295 gap 1): the torch put inside the box with its controller past the far face, so it must not
        // leave that way; with the controller back at rest it must come out through its clear place.
        var boxCentre = box.transform.position;
        SetHand(false, origin.InverseTransformPoint(boxCentre + ahead * (0.5f * PropEdge + 0.15f)));
        yield return PutTorch(boxCentre);
        string back3 = "never";
        string why3 = "";
        string face3 = null;
        float far3 = float.NegativeInfinity;
        if (item == null || Penetrates(item, box.GetComponent<MeshCollider>()))
            fails.Add("case 3: harness, the torch put in the box overlaps its walls");
        else
        {
            Plugin.Log.LogInfo(
                "[selftest] vr.509 case 3: the free torch put inside the box, the controller past its far face"
            );
            // The 10f63112 driver never snaps an item whose centre is inside the box (its reverse linecast meets the
            // face), and a welded item never snaps: so every exit on that driver is snapless (b29 g1: the weld carried
            // the torch out through the near face).
            int snaps3 = driver.SnapCount;
            bool in3 = !OutOfBox();
            void Track3()
            {
                if (item == null)
                    return;
                bool inNow = !OutOfBox();
                int s = driver.SnapCount;
                if (in3 && !inNow && s == snaps3 && face3 == null)
                    face3 = F(
                        $"the centre went {-InsideDepth(item.Center()):0.000} m out with no snap"
                    );
                in3 = inNow;
                snaps3 = s;
            }
            start = Now;
            while (Now - start < 1f && item != null)
            {
                Track3();
                far3 = Mathf.Max(
                    far3,
                    (box.transform.InverseTransformPoint(item.Center()).z - 0.5f) * PropEdge
                );
                yield return null;
            }
            why3 = driver.WeldWhy();
            SetHand(false, rest);
            start = Now;
            while (Now - start < 2f)
            {
                Track3();
                if (Back(OutOfBox))
                    break;
                yield return null;
            }
            if (Back(OutOfBox))
                back3 = F($"{Now - start:0.00} s");
            if (far3 > PropInside)
                fails.Add(F($"case 3: left through the far side ({far3:0.000} m past it)"));
            if (back3 == "never")
                fails.Add("case 3: never freed from inside the prop");
            if (face3 != null)
                fails.Add(
                    $"case 3: left the prop through its face, not by a snap to its place ({face3})"
                );
        }
        notes.Add(
            F(
                $"case 3 inside: up to {far3:0.000} m past the far face, back {back3} ({why3}), {face3 ?? "no face crossing"}"
            )
        );
        Plugin.Log.LogInfo("[selftest] vr.509 " + notes[^1]);
        Remove(box);
        SetHand(false, rest);

        // Case 4 (#295 gap 2): the torch upright, a slab beside it above the old centre probe but below the torch's top.
        // The controller jumps past the slab: the torch's far end must not cross it.
        var torchBox = item != null ? SoleBox(item) : null;
        string why4 = "";
        string back4 = "not run";
        float past4 = float.NegativeInfinity;
        if (torchBox == null)
            fails.Add(
                "cases 4-5: harness, the torch is not one solid BoxCollider or convex MeshCollider"
            );
        else
        {
            yield return TurnLong(Vector3.up);
            string harness = TurnHarness(Vector3.up);
            var ctr = item.Center();
            float oldR = OldProbeRadius(item);
            float top = float.NegativeInfinity;
            foreach (var col in SolidColliders(item))
                top = Mathf.Max(top, col.bounds.max.y);
            float lower = ctr.y + oldR + 0.03f;
            float upper = top + 0.1f;
            var slabCentre = ctr + rightW * 0.2f;
            slabCentre.y = 0.5f * (lower + upper);
            var slab = MakeSlab(
                slabCentre,
                Quaternion.LookRotation(ahead, Vector3.up),
                new Vector3(0.03f, upper - lower, 0.4f)
            );
            made.Add(slab);
            float nearFace = 0.2f - 0.015f;
            if (harness == null && lower > top - 0.05f)
                harness = F(
                    $"the torch's top is {top - ctr.y:0.000} m above its centre, under the old probe's {oldR:0.000} m"
                );
            if (harness == null && Touches(slab, HelperFunctions.CharacterMask))
                harness = "the slab touches the holder";
            if (harness != null)
                fails.Add("case 4: harness, " + harness);
            else
            {
                Plugin.Log.LogInfo(
                    F(
                        $"[selftest] vr.509 case 4: slab {lower - ctr.y:0.000}-{upper - ctr.y:0.000} m above the torch's centre (old probe {oldR:0.000} m, top {top - ctr.y:0.000} m), the controller jumps 0.4 m across"
                    )
                );
                SetHand(false, origin.InverseTransformPoint(restWorld + rightW * 0.4f));
                driver.LetGoForSelfTest();
                start = Now;
                while (Now - start < 1f && item != null)
                {
                    past4 = Mathf.Max(past4, Vector3.Dot(item.Center() - ctr, rightW) - nearFace);
                    yield return null;
                }
                why4 = driver.WeldWhy();
                SetHand(false, rest);
                start = Now;
                yield return WaitFor(OnPose, 2f);
                back4 = OnPose() ? F($"{Now - start:0.00} s") : "never";
                if (past4 > 0f)
                    fails.Add(
                        F(
                            $"case 4: the torch's centre crossed the slab ({past4:0.000} m past its face)"
                        )
                    );
                if (back4 == "never")
                    fails.Add("case 4: the torch stayed off its pose and weld");
            }
            Remove(slab);
        }
        notes.Add(
            F($"case 4 far end: centre up to {past4:0.000} m past the slab, back {back4} ({why4})")
        );
        Plugin.Log.LogInfo("[selftest] vr.509 " + notes[^1]);

        // Case 5 (#295 gap 5): the torch turned diagonal to the world axes, so its world box is far fatter than the
        // torch, beside a wall it does not touch but the old probe sphere reached. Moved along its length, it must follow.
        float end5 = float.NaN;
        string why5 = "";
        if (torchBox != null && item != null)
        {
            var diagonal = (forward + right + Vector3.up).normalized;
            yield return TurnLong(diagonal);
            string harness = TurnHarness(diagonal);
            var ctr = item.Center();
            float oldR = OldProbeRadius(item);
            var thin = BoxAxis(torchBox.Value, false);
            float reach5 = float.NaN;
            GameObject wall = null;
            string sideWhy = "";
            for (int side = 0; harness == null && side < 2 && wall == null; side++)
            {
                var n = side == 0 ? thin : -thin;
                float reachN = BoxReach(torchBox.Value, ctr, n);
                if (oldR - reachN < 0.04f)
                {
                    sideWhy = F(
                        $"the pose does not separate the two probes (old {oldR:0.000} m, torch {reachN:0.000} m)"
                    );
                    continue;
                }
                // The near face halfway between the torch and the old sphere: the torch clears it by 0.02 m or more.
                wall = MakeSlab(
                    ctr + n * (0.5f * (reachN + oldR) + 0.015f),
                    Quaternion.LookRotation(n),
                    new Vector3(0.6f, 0.6f, 0.03f)
                );
                if (Touches(wall, HelperFunctions.CharacterMask))
                {
                    Remove(wall);
                    wall = null;
                    sideWhy = "the wall touches the holder";
                }
                else
                {
                    made.Add(wall);
                    reach5 = reachN;
                }
            }
            if (harness == null && wall == null)
                harness = sideWhy;
            if (harness != null)
                fails.Add("case 5: harness, " + harness);
            else
            {
                var along = BoxAxis(torchBox.Value, true);
                if (along.y < 0f)
                    along = -along;
                Plugin.Log.LogInfo(
                    F(
                        $"[selftest] vr.509 case 5: torch {reach5:0.000} m thick to the wall's side, old probe {oldR:0.000} m; the controller moves 0.15 m along the torch, let go each fixed tick"
                    )
                );
                var from5 = Script(false).Position;
                var goal5 = origin.InverseTransformPoint(restWorld + along * 0.15f);
                start = Now;
                while (Now - start < 0.6f && item != null)
                {
                    SetHand(
                        false,
                        HandScript.Along(from5.N(), goal5.N(), (Now - start) / 0.2f).U()
                    );
                    driver.LetGoForSelfTest();
                    yield return tick;
                }
                why5 = driver.WeldWhy();
                end5 =
                    item != null && driver.HeldTarget(out var pose5, out _)
                        ? Vector3.Distance(item.transform.position, pose5)
                        : float.PositiveInfinity;
                if (end5 > 0.03f)
                    fails.Add(
                        F(
                            $"case 5: the torch froze at a wall it does not touch ({end5:0.000} m off its pose)"
                        )
                    );
            }
            Remove(wall);
            SetHand(false, rest);
        }
        notes.Add(F($"case 5 graze: ended {end5:0.000} m off its pose ({why5})"));
        Plugin.Log.LogInfo("[selftest] vr.509 " + notes[^1]);

        // Case 6 (#295 gap 6): the free torch put 0.8 m out, past the keep limit, with a panel between it and its place
        // and the way from the shoulder to that place clear: it must go to its place, not rest at the panel.
        HoldTurn(false, HandLook(forward, Vector3.up));
        SetHand(false, rest);
        // On its pose reads the position only: the turn needs its own time.
        yield return Wait(0.3f);
        yield return WaitFor(OnPose, 2f);
        string back6 = "not run";
        string why6 = "";
        int snaps6 = 0;
        float farWeld = 0f;
        if (!OnPose())
            fails.Add("case 6: harness, the torch is not on its pose and weld before the case");
        else
        {
            var ctr = item.Center();
            var bounds = new Bounds(ctr, Vector3.zero);
            float back = 0f;
            foreach (var col in SolidColliders(item))
            {
                bounds.Encapsulate(col.bounds);
                back = Mathf.Max(
                    back,
                    -Vector3.Dot(col.bounds.center - ctr, rightW) + Reach(col.bounds, rightW)
                );
            }
            var panel = MakeSlab(
                ctr + rightW * (0.8f - back - 0.03f - 0.015f),
                Quaternion.LookRotation(rightW),
                new Vector3(0.3f, 0.3f, 0.03f)
            );
            made.Add(panel);
            var ik = c.refs.ikRight;
            string harness =
                ik == null || ik.data.root == null ? "no right shoulder"
                : Physics.Linecast(
                    ik.data.root.position,
                    ctr,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                )
                    ? "the map lies between the shoulder and the torch's place"
                : !MapBetween(item, ctr + rightW * 0.8f, ctr)
                    ? "the panel is not across the line from the torch to its place"
                : Physics.CheckBox(
                    bounds.center + rightW * 0.8f,
                    bounds.extents,
                    Quaternion.identity,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                )
                    ? "the torch 0.8 m out would touch the panel or the map"
                : Touches(panel, HelperFunctions.CharacterMask) ? "the panel touches the holder"
                : null;
            if (harness != null)
                fails.Add("case 6: harness, " + harness);
            else
            {
                Plugin.Log.LogInfo(
                    "[selftest] vr.509 case 6: the free torch put 0.8 m out beyond a panel, the controller at rest"
                );
                yield return PutTorch(ctr + rightW * 0.8f);
                // The 10f63112 driver never brings the torch back by a snap while it is beyond the panel (the panel
                // lies on its centre line), and its free carry cannot pass the panel: so with the put free, its only
                // way back is a far rejoin and weld drag (b29 g1).
                int before6 = driver.SnapCount;
                start = Now;
                while (Now - start < 2f && !OnPose())
                {
                    if (
                        item != null
                        && !driver.HeldReleased
                        && driver.HeldTarget(out var p6, out _)
                    )
                    {
                        float off = Vector3.Distance(item.transform.position, p6);
                        if (off > ItemFollow.SnapGap)
                            farWeld = Mathf.Max(farWeld, off);
                    }
                    yield return null;
                }
                back6 = OnPose() ? F($"{Now - start:0.00} s") : "never";
                why6 = driver.WeldWhy();
                snaps6 = driver.SnapCount - before6;
                bool loop6 = false;
                if (back6 != "never")
                {
                    float watch = Now;
                    while (Now - watch < 1.5f && !loop6)
                    {
                        loop6 = driver.HeldReleased;
                        yield return null;
                    }
                }
                if (back6 == "never")
                    fails.Add("case 6: the torch rested at the wall past the keep limit");
                if (farWeld > 0f)
                    fails.Add(
                        F(
                            $"case 6: the weld took the torch {farWeld:0.00} m off its pose (the hand put on it out there), not the torch put on its place"
                        )
                    );
                if (back6 != "never" && snaps6 == 0)
                    fails.Add("case 6: came back without a snap from past the keep limit");
                if (loop6)
                    fails.Add("case 6: let go again after it came back (a rejoin-release loop)");
            }
            Remove(panel);
        }
        notes.Add(
            F(
                $"case 6 past the keep limit: back {back6} ({why6}), snaps {snaps6}, far weld {farWeld:0.00} m"
            )
        );
        Plugin.Log.LogInfo("[selftest] vr.509 " + notes[^1]);

        // Case 7 (#295 gap 3): the Scout Cannon item, which carries a collider of its own on Map (Cannon/Rend, #206),
        // must snap when its controller jumps past SnapGap with the way clear.
        int snaps7 = -1;
        string back7 = "not run";
        var torchView = item != null ? item.GetComponent<PhotonView>() : null;
        if (torchView != null && (torchView.IsMine || PhotonNetwork.IsMasterClient))
            PhotonNetwork.Destroy(item.gameObject);
        yield return WaitFor(() => HeldItem() == null, 2f);
        EmptyHotbar(c);
        var cannon = FindItem(SandboxActions.Items, "ScoutCannonItem");
        if (HeldItem() != null || cannon == null || !SandboxActions.GiveItem(cannon, false))
            fails.Add("case 7: harness, the torch would not go or no Scout Cannon item to give");
        else
        {
            LocalHold.ItemInLeftHand = false;
            LocalHold.TwoHand = false;
            yield return WaitFor(() => Holding(cannon), 5f);
            item = HeldItem();
            yield return Wait(1.2f);
            var ctr = item != null ? item.Center() : Vector3.zero;
            string harness =
                item == null || !Holding(cannon) ? "the Scout Cannon never reached the hand"
                : !OnPose() ? "the Scout Cannon is not on its pose and weld"
                : MapBetween(item, ctr, ctr + rightW * 0.5f) ? "the map lies 0.5 m to its right"
                : null;
            if (harness != null)
                fails.Add("case 7: harness, " + harness);
            else
            {
                int snaps = driver.SnapCount;
                Plugin.Log.LogInfo(
                    "[selftest] vr.509 case 7: the Scout Cannon let go, the controller jumped 0.45 m right"
                );
                SetHand(false, origin.InverseTransformPoint(restWorld + rightW * 0.45f));
                driver.LetGoForSelfTest();
                yield return Wait(0.3f);
                snaps7 = driver.SnapCount - snaps;
                SetHand(false, rest);
                start = Now;
                yield return WaitFor(OnPose, 2f);
                back7 = OnPose() ? F($"{Now - start:0.00} s") : "never";
                if (snaps7 == 0)
                    fails.Add("case 7: the Scout Cannon never snaps");
                if (back7 == "never")
                    fails.Add("case 7: the Scout Cannon stayed off its pose and weld");
            }
        }
        notes.Add(F($"case 7 Scout Cannon: {snaps7} snaps (-1: not run), back {back7}"));
        Plugin.Log.LogInfo("[selftest] vr.509 " + notes[^1]);

        // Case 8 (#295, the narrow phase behind the probe box): a round Apple Berry with a slab across one corner of
        // its probe box, which reaches the slab while the berry's own collider clears it. Moved along the slab, the
        // free berry must follow its pose (a box read froze it there); pushed into it, the control, it must stay out.
        float end8 = float.NaN;
        float in8 = float.NaN;
        string back8 = "not run";
        string why8 = "";
        var cannonView = item != null ? item.GetComponent<PhotonView>() : null;
        if (cannonView != null && (cannonView.IsMine || PhotonNetwork.IsMasterClient))
            PhotonNetwork.Destroy(item.gameObject);
        yield return WaitFor(() => HeldItem() == null, 2f);
        EmptyHotbar(c);
        var berry = FindItem(SandboxActions.Items, "Apple Berry Red");
        if (HeldItem() != null || berry == null || !SandboxActions.GiveItem(berry, false))
            fails.Add("case 8: harness, the cannon would not go or no Apple Berry to give");
        else
        {
            LocalHold.ItemInLeftHand = false;
            LocalHold.TwoHand = false;
            yield return WaitFor(() => Holding(berry), 5f);
            item = HeldItem();
            yield return Wait(1.2f);
            string harness = CornerSlab(out var slab8, out var n8, out var c8, out var clear8);
            if (harness != null)
                fails.Add("case 8: harness, " + harness);
            else
            {
                made.Add(slab8);
                // The probe box's centre in the berry's frame, to follow it through the control push.
                var frame8 = item.transform;
                var local8 = frame8.InverseTransformPoint(c8);
                var along = Vector3.ProjectOnPlane(Vector3.up, n8);
                if (along.sqrMagnitude < 0.01f)
                    along = Vector3.ProjectOnPlane(rightW, n8);
                along.Normalize();
                Plugin.Log.LogInfo(
                    F(
                        $"[selftest] vr.509 case 8: slab {clear8:0.000} m clear of the berry across its probe box's corner; the controller moves 0.15 m along it, let go each fixed tick"
                    )
                );
                yield return MoveFree(origin.InverseTransformPoint(restWorld + along * 0.15f));
                why8 = driver.WeldWhy();
                end8 =
                    item != null && driver.HeldTarget(out var pose8, out _)
                        ? Vector3.Distance(item.transform.position, pose8)
                        : float.PositiveInfinity;
                if (end8 > 0.03f)
                    fails.Add(
                        F(
                            $"case 8: the berry froze at a slab only its probe box reaches ({end8:0.000} m off its pose)"
                        )
                    );
                SetHand(false, rest);
                yield return WaitFor(OnPose, 2f);
                // The control: the controller pushed 0.15 m into the slab; the berry's shape must stop at its face.
                in8 = float.NegativeInfinity;
                void Depth8()
                {
                    if (item != null)
                        in8 = Mathf.Max(
                            in8,
                            Vector3.Dot(frame8.TransformPoint(local8) - c8, n8) - clear8
                        );
                }
                yield return MoveFree(origin.InverseTransformPoint(restWorld + n8 * 0.15f), Depth8);
                // The last tick's result too: a berry creeping in peaks at the end.
                Depth8();
                if (in8 > PropInside)
                    fails.Add(
                        F($"case 8: pushed into the slab, the berry went {in8:0.000} m into it")
                    );
                SetHand(false, rest);
                start = Now;
                yield return WaitFor(OnPose, 2f);
                back8 = OnPose() ? F($"{Now - start:0.00} s") : "never";
                if (back8 == "never")
                    fails.Add("case 8: the berry stayed off its pose and weld");
            }
            Remove(slab8);
        }
        notes.Add(
            F(
                $"case 8 corner graze: ended {end8:0.000} m off its pose ({why8}), pushed up to {in8:0.000} m into the slab, back {back8}"
            )
        );
        Plugin.Log.LogInfo("[selftest] vr.509 " + notes[^1]);

        var note = string.Join("; ", notes);
        if (fails.Count > 0)
            Fail(string.Join("; ", fails) + ": " + note);
        else
            stepNote = note;

        // Turns the held torch's long axis onto a tracking-space direction: the item turns with its controller.
        IEnumerator TurnLong(Vector3 wanted)
        {
            // Back on its pose first: a torch left off it by the case before turns by the wrong axis.
            yield return WaitFor(OnPose, 2f);
            var now = origin.InverseTransformDirection(BoxAxis(torchBox.Value, true)).normalized;
            if (Vector3.Dot(now, wanted) < 0f)
                now = -now;
            HoldTurn(false, Quaternion.FromToRotation(now, wanted) * Script(false).Rotation);
            SetHand(false, rest);
            yield return Wait(0.3f);
            yield return WaitFor(OnPose, 2f);
        }

        // Moves the controller to a tracking-space goal in 0.2 s and holds it 0.4 s, the weld let go each fixed tick.
        IEnumerator MoveFree(Vector3 goal, System.Action onTick = null)
        {
            var start0 = Script(false).Position;
            float t0 = Now;
            while (Now - t0 < 0.6f && item != null)
            {
                onTick?.Invoke();
                SetHand(false, HandScript.Along(start0.N(), goal.N(), (Now - t0) / 0.2f).U());
                driver.LetGoForSelfTest();
                yield return tick;
            }
        }

        // Case 8's slab across the held berry's probe box corner farthest right (away from the body) that works, its
        // face halfway between the berry's own collider and that corner. Why none can be built, or null.
        string CornerSlab(out GameObject slab, out Vector3 n, out Vector3 centre, out float clear)
        {
            slab = null;
            n = Vector3.zero;
            centre = Vector3.zero;
            clear = 0f;
            if (item == null || !Holding(berry))
                return "the Apple Berry never reached the hand";
            if (!OnPose())
                return "the Apple Berry is not on its pose and weld";
            foreach (var col in SolidColliders(item))
            {
                if (col is MeshCollider { convex: false })
                    return "the Apple Berry's collider is a concave mesh";
            }
            var frame = item.transform;
            if (!ItemGrabShape.ColliderBox(item, frame.worldToLocalMatrix, out var lo, out var hi))
                return "the Apple Berry has no collider box";
            // AvatarPoseDriver.ProbeBox's box: the collider box less ProbeSkin.
            centre = frame.TransformPoint(((lo + hi) * 0.5f).U());
            var s = frame.lossyScale;
            var half = ItemFollow
                .ProbeHalf(
                    Vector3
                        .Scale(
                            ((hi - lo) * 0.5f).U(),
                            new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z))
                        )
                        .N()
                )
                .U();
            var corners = new Vector3[8];
            for (int i = 0; i < 8; i++)
            {
                corners[i] =
                    frame.rotation
                    * new Vector3(
                        (i & 1) == 0 ? -half.x : half.x,
                        (i & 2) == 0 ? -half.y : half.y,
                        (i & 4) == 0 ? -half.z : half.z
                    );
            }
            // Farthest right first; the next when a slab there touches the holder or misses the box, as case 5 does.
            System.Array.Sort(
                corners,
                (a, b) => Vector3.Dot(b, rightW).CompareTo(Vector3.Dot(a, rightW))
            );
            string why = null;
            foreach (var corner in corners)
            {
                Remove(slab);
                // Along its own corner's direction the box reaches exactly to that corner.
                n = corner.normalized;
                float boxReach = corner.magnitude;
                slab = MakeSlab(
                    centre + n * (boxReach + 0.015f),
                    Quaternion.LookRotation(n),
                    new Vector3(0.4f, 0.4f, 0.03f)
                );
                var slabCol = slab.GetComponent<Collider>();
                // The berry's own reach that way: the slab stepped in until the berry's collider meets it.
                float real = boxReach;
                while (real > 0f && !Penetrates(item, slabCol))
                {
                    real -= 0.002f;
                    slab.transform.position = centre + n * (real + 0.015f);
                }
                float shapeReach = real + 0.002f;
                if (real <= 0f)
                {
                    why = "the berry's collider never met the slab";
                    continue;
                }
                if (boxReach - shapeReach < 0.02f)
                {
                    why = F(
                        $"its probe box's corner reaches only {boxReach - shapeReach:0.000} m past it"
                    );
                    continue;
                }
                float face = 0.5f * (shapeReach + boxReach);
                clear = face - shapeReach;
                slab.transform.position = centre + n * (face + 0.015f);
                Physics.SyncTransforms();
                var overlaps = Physics.OverlapBox(
                    centre,
                    half,
                    frame.rotation,
                    1 << slab.layer,
                    QueryTriggerInteraction.Ignore
                );
                why =
                    Penetrates(item, slabCol) ? "the slab touches the berry"
                    : System.Array.IndexOf(overlaps, slabCol) < 0 ? "the probe box misses the slab"
                    : Touches(slab, HelperFunctions.CharacterMask) ? "the slab touches the holder"
                    : null;
                if (why == null)
                    return null;
            }
            Remove(slab);
            slab = null;
            return "every corner: " + why;
        }

        // Why the turned torch is no use for its case, or null.
        string TurnHarness(Vector3 wanted)
        {
            if (!OnPose())
                return "the turned torch is not on its pose and weld";
            float off = Vector3.Angle(
                BoxAxis(torchBox.Value, true),
                origin.TransformDirection(wanted)
            );
            off = Mathf.Min(off, 180f - off);
            return off > 15f ? F($"the torch turned only to {off:0} deg off its axis") : null;
        }
    }

    /// <summary>The hollow test box (a static concave MeshCollider on Map, as both of the scout cannon's colliders are)
    /// at <paramref name="centre"/>; shared with the MP step (vr.509b).</summary>
    static GameObject MakeHollowProp(Vector3 centre, Quaternion rotation)
    {
        var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = "PeakXR_TestHollowProp";
        box.layer = LayerMask.NameToLayer("Map");
        Object.DestroyImmediate(box.GetComponent<BoxCollider>());
        var mesh = box.AddComponent<MeshCollider>();
        mesh.sharedMesh = box.GetComponent<MeshFilter>().sharedMesh;
        mesh.convex = false;
        box.transform.localScale = Vector3.one * PropEdge;
        box.transform.SetPositionAndRotation(centre, rotation);
        Physics.SyncTransforms();
        return box;
    }

    /// <summary>A solid test slab on Map, <paramref name="size"/> metres along its own axes.</summary>
    static GameObject MakeSlab(Vector3 centre, Quaternion rotation, Vector3 size)
    {
        var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
        slab.name = "PeakXR_TestSlab";
        slab.layer = LayerMask.NameToLayer("Map");
        slab.transform.localScale = size;
        slab.transform.SetPositionAndRotation(centre, rotation);
        Physics.SyncTransforms();
        return slab;
    }

    /// <summary>Takes a test prop out of physics at once (Destroy waits for the frame's end).</summary>
    static void Remove(GameObject prop)
    {
        if (prop == null)
            return;
        prop.SetActive(false);
        Object.Destroy(prop);
    }

    /// <summary>A test prop's box touches something on <paramref name="mask"/>.</summary>
    static bool Touches(GameObject prop, int mask) =>
        Physics.CheckBox(
            prop.transform.position,
            0.5f * prop.transform.lossyScale,
            prop.transform.rotation,
            mask,
            QueryTriggerInteraction.Ignore
        );

    /// <summary>The item's enabled, solid colliders.</summary>
    static List<Collider> SolidColliders(Item item)
    {
        var solid = new List<Collider>();
        foreach (var col in item.GetComponentsInChildren<Collider>())
        {
            if (col.enabled && !col.isTrigger)
                solid.Add(col);
        }
        return solid;
    }

    /// <summary>How far a world box reaches along a unit direction from its centre.</summary>
    static float Reach(Bounds b, Vector3 dir) =>
        Mathf.Abs(dir.x) * b.extents.x
        + Mathf.Abs(dir.y) * b.extents.y
        + Mathf.Abs(dir.z) * b.extents.z;

    /// <summary>The item's one solid collider's local box, a BoxCollider's or a convex MeshCollider's mesh bounds (the
    /// Torch's is a convex MeshCollider, item-grab-shapes.csv), with the transform it is in; else null.</summary>
    static (Transform Frame, Bounds Box)? SoleBox(Item item)
    {
        var solid = SolidColliders(item);
        if (solid.Count != 1)
            return null;
        return solid[0] switch
        {
            BoxCollider bc => (bc.transform, new Bounds(bc.center, bc.size)),
            MeshCollider mc when mc.convex && mc.sharedMesh != null => (
                mc.transform,
                mc.sharedMesh.bounds
            ),
            _ => null,
        };
    }

    /// <summary>The box's longest (<paramref name="longest"/>) or thinnest axis in the world, a unit vector.</summary>
    static Vector3 BoxAxis((Transform Frame, Bounds Box) box, bool longest)
    {
        var size = Vector3.Scale(box.Box.size, box.Frame.lossyScale);
        size = new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z));
        int axis = 0;
        for (int i = 1; i < 3; i++)
        {
            if (longest ? size[i] > size[axis] : size[i] < size[axis])
                axis = i;
        }
        var local = Vector3.zero;
        local[axis] = 1f;
        return box.Frame.TransformDirection(local).normalized;
    }

    /// <summary>How far the box's corners reach from <paramref name="from"/> along a unit direction.</summary>
    static float BoxReach((Transform Frame, Bounds Box) box, Vector3 from, Vector3 dir)
    {
        float reach = float.NegativeInfinity;
        for (int i = 0; i < 8; i++)
        {
            var corner =
                box.Box.center
                + Vector3.Scale(
                    box.Box.extents,
                    new Vector3(
                        (i & 1) == 0 ? -1f : 1f,
                        (i & 2) == 0 ? -1f : 1f,
                        (i & 4) == 0 ? -1f : 1f
                    )
                );
            reach = Mathf.Max(reach, Vector3.Dot(box.Frame.TransformPoint(corner) - from, dir));
        }
        return reach;
    }

    /// <summary>The probe radius #206 used (0.9 of the renderer's world box's narrowest half-width, 0.02-0.15 m), kept
    /// only to build geometry that splits it from the item's own shape.</summary>
    static float OldProbeRadius(Item item)
    {
        var size = item.mainRenderer != null ? item.mainRenderer.bounds.extents : Vector3.zero;
        return Mathf.Clamp(0.9f * Mathf.Min(size.x, Mathf.Min(size.y, size.z)), 0.02f, 0.15f);
    }

    /// <summary>Any of the item's solid colliders penetrates <paramref name="mesh"/>.</summary>
    static bool Penetrates(Item item, Collider mesh)
    {
        foreach (var col in SolidColliders(item))
        {
            // ComputePenetration needs one convex side.
            if (col is MeshCollider { convex: false })
                continue;
            if (
                Physics.ComputePenetration(
                    col,
                    col.transform.position,
                    col.transform.rotation,
                    mesh,
                    mesh.transform.position,
                    mesh.transform.rotation,
                    out _,
                    out _
                )
            )
                return true;
        }
        return false;
    }

    /// <summary>A map collider not the item's own lies on the line between <paramref name="a"/> and
    /// <paramref name="b"/>, read both ways (raycasts skip back faces).</summary>
    static bool MapBetween(Item item, Vector3 a, Vector3 b)
    {
        float dist = Vector3.Distance(a, b);
        foreach (var (from, to) in new[] { (a, b), (b, a) })
        {
            foreach (
                var hit in Physics.RaycastAll(
                    from,
                    to - from,
                    dist,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                )
            )
            {
                if (!hit.collider.transform.IsChildOf(item.transform))
                    return true;
            }
        }
        return false;
    }
}
