using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Interact.Aim;
using PeakXR.Interact.Binoculars;
using PeakXR.Interact.Lights;
using PeakXR.Interact.Physical;
using PeakXR.Interact.Tools;
using PeakXR.Locomotion;
using PeakXR.Rig;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using PeakXR.XR;
using Photon.Pun;
using UnityEngine;
using STATUS = CharacterAfflictions.STATUSTYPE;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>Scripted-hand steps for <c>interact.items</c> gestures: bugle at the mouth, a healing item on the chest,
/// the parasol runner, and at level props found at test time (beach luggage, the nearest campfire) the lid lift,
/// flame lighting, cooking and warm hands. Prop steps warp next to the prop and back to spawn.</summary>
internal sealed partial class SelfTestRunner
{
    IEnumerator ItemGestureSteps()
    {
        yield return ItemStep("vr.21-bugle", "Bugle", 25f, BugleStep);
        yield return ItemStep("vr.400-bugle-turned", "Bugle", 25f, BugleTurnedStep);
        yield return ItemStep("vr.22-bandage", "Bandage", 36f, BandageStep);
        yield return ItemStep("vr.22b-bandage-forearm", "Bandage", 30f, ForearmBandageStep);
        yield return ItemStep("vr.22c-bandage-body-steps", "Bandage", 30f, BandageBodyStepsStep);
        yield return ItemStep("vr.495-bandage-past-body", "Bandage", 90f, BandagePastBodyStep);
        yield return ItemStep("vr.495b-kit-past-body", "FirstAidKit", 90f, BandagePastBodyStep);
        yield return ItemStep("vr.495c-bandage-to-pack", "Bandage", 90f, BandageToPackStep);
        yield return ItemStep("vr.23-parasol", "Parasol", 25f, ParasolStep);
        // A bandage: food is eaten at the mouth, not on the trigger (Interaction.TriggerEats off).
        yield return ItemStep("vr.28-use-while-pointing", "Bandage", 25f, UsePointingStep);
        // The walk moves the body; the warp back puts vr.24 at spawn again.
        yield return ItemStep(
            "vr.570-basketball-no-dribble",
            "Basketball",
            25f,
            BasketballWalkStep
        );
        yield return WarpBack();
        yield return HandStep("vr.24-lift-lid", 40f, LiftLidStep());
        yield return WarpBack();
        yield return ItemStep("vr.26b-torch-approach", "Torch", 40f, TorchApproachStep);
        yield return WarpBack();
        // Light first: it needs the campfire unlit. Cooking then uses the fire it lit (or lights it when vr.26 failed).
        yield return ItemStep("vr.252-flare-cap-pull", "Flare", 25f, FlareCapPullStep);
        yield return ItemStep("vr.26-light-with-flame", "Torch", 40f, LightStep);
        yield return WarpBack();
        // The game has no way to put a campfire out again short of Extinguish_Rpc, which leaves it spent; and
        // Light_Rpc is buffered. So the fire stays lit for the rest of the run (vr.27 uses it).
        yield return ItemStep("vr.25-cook-over-fire", AppleFragment, 40f, CookStep);
        yield return WarpBack();
        yield return ItemStep("vr.25b-cook-danger", AppleFragment, 40f, CookDangerStep);
        yield return WarpBack();
        yield return HandStep("vr.27-warm-hands", 30f, WarmStep());
        yield return WarpBack();
        yield return HandStep("vr.160-use-routes", 40f, UseRoutesStep());
        // Restoring: a timeout mid-step must not leave Avatar.ArmIK off (DaggerArmIkOff).
        yield return Restoring("vr.595-dagger-both-hands", 45f, DaggerBothHandsStep());
        yield return ItemStep("vr.161-drink", "Antidote", 200f, DrinkStep);
        yield return ItemStep("vr.162-build-not-at-mouth", "Checkpoint Flag", 20f, NotAtMouthStep);
        yield return ItemStep("vr.163-build", "Checkpoint Flag", 30f, BuildStep);
        yield return ItemStep("vr.164-commune-guard", "Cursed Skull", 25f, CommuneGuardStep);
        yield return Restoring("vr.164b-amulet-petrify", 60f, AmuletPetrifyStep());
        yield return WarpBack();
        yield return ItemStep("vr.165-read-cancel", "Book of Bones", 45f, ReadCancelStep);
        yield return ItemStep("vr.166-eat-cancel", AppleFragment, 30f, EatCancelStep);
        yield return HandStep("vr.167-secondary-deny", 20f, SecondaryDenyStep());
        yield return ItemStep("vr.168-shoot-hand", "RopeShooter", 30f, ShootHandStep);
        yield return HoldAimSteps();
        yield return ItemStep("vr.169-zoom-endstop", "Binoculars", 40f, ZoomEndStopStep);
        yield return ItemStep("vr.250-binocular-near-eye", "Binoculars", 20f, NearEyeLensStep);
        // vr.169 and vr.248 raise the binoculars in Hold mode; a failed or timed-out step leaves it forced.
        BinocularsConfig.ForceHold = false;
        // A bandage's trigger cast (4 s): food no longer casts on the trigger.
        yield return ItemStep("vr.170-throw-mid-cast", "Bandage", 25f, ThrowMidCastStep);
        yield return HandStep("vr.171-vine-no-path", 30f, VineNoPathStep());
        yield return HandStep("vr.172-warp-refund", 25f, WarpRefundStep());
        yield return HandStep("vr.173-reach-ghost", 50f, ReachGhostStep());
        yield return HandStep("vr.243-grab-drawn-shape", 25f, DrawnShapeGrabStep());
        yield return HandStep("vr.244-left-hold", 180f, LeftHoldStep());
        yield return HandStep("vr.245-item-front", 90f, ItemFrontStep());
    }

    /// <summary>
    /// vr.243: grab reach follows what is drawn where the game's collider does not (ItemGrabShape; the audit in
    /// docs/research/item-grab-shapes.csv). A Rescue Hook's claw lies outside its only collider: a hand on the claw
    /// grabs it, one <see cref="DrawnMargin"/> past the grab radius beyond the claw does not. A Glow Mushroom's
    /// collider stands 0.17 m over its caps: a hand on the collider's top does not grab it, one on the caps does.
    /// Both float kinematic 0.7 m ahead at chest height, so only the hand decides.
    /// </summary>
    IEnumerator DrawnShapeGrabStep()
    {
        var cfg = InteractConfig.Instance;
        if (!cfg.PhysicalGrab)
        {
            stepSkip = "Interaction.PhysicalGrab off";
            yield break;
        }
        var all = new List<Item>(SandboxActions.Items);
        var hookPrefab = FindItem(all, "RescueHook");
        var glowPrefab = FindItem(all, "Mushroom Glow");
        if (hookPrefab == null || glowPrefab == null)
        {
            Fail("no RescueHook or Mushroom Glow in the item database");
            yield break;
        }
        var rig = VRRig.Instance;
        HeadFrame(out var head, out var forward, out var right);
        var ahead = rig.Origin.TransformPoint(head + forward * 0.7f + Vector3.down * 0.35f);
        var side = rig.Origin.TransformDirection(right);
        float radius = cfg.GrabRadius;
        var notes = new List<string>();

        yield return SpawnItem(hookPrefab, ahead - side * 0.4f);
        if (!stepOk)
            yield break;
        var hook = Floating(spawned[spawned.Count - 1]);
        yield return SpawnItem(glowPrefab, ahead + side * 0.4f);
        if (!stepOk)
            yield break;
        var glow = Floating(spawned[spawned.Count - 1]);
        yield return Wait(0.3f);

        var claw = Drawn(hook, "RescueClaw");
        var caps = Drawn(glow, null);
        if (claw == null || caps == null)
        {
            Fail("the hook's claw or the mushroom's mesh is missing");
            yield break;
        }
        // The claw's centre, then outward from the body until the hand is past the grab radius by the margin.
        var clawCenter = claw.transform.TransformPoint(
            claw.GetComponent<MeshFilter>().sharedMesh.bounds.center
        );
        var outward = (clawCenter - SolidPoint(hook, clawCenter)).normalized;
        var past = clawCenter;
        for (int i = 0; i < 200 && DrawnGap(claw, past) < radius + DrawnMargin; i++)
            past += outward * 0.01f;
        var high = glow.transform.position + glow.transform.up * 2f;
        var colliderTop = SolidPoint(glow, high);
        var capTop = DrawnPoint(caps, high);

        yield return Probe(hook, claw, clawCenter, true, "on the claw");
        yield return Probe(hook, claw, past, false, "past the claw");
        yield return Probe(glow, caps, colliderTop, false, "on the collider's top");
        yield return Probe(glow, caps, capTop, true, "on the caps");
        if (stepOk)
            stepNote = string.Join("; ", notes);

        IEnumerator Probe(Item item, Renderer drawn, Vector3 at, bool grabs, string where)
        {
            if (!stepOk)
                yield break;
            SetHand(false, rig.Origin.InverseTransformPoint(at));
            yield return Wait(0.2f);
            var hand = rig.Hand(false).position;
            // A pointed pick past the hand is the aim's glow, not a grab from empty air (#270).
            var taken = PhysicalInteraction.PreviewPointed(false)
                ? null
                : PhysicalInteraction.GripPreview(false);
            string note = F(
                $"{item.name} {where}: drawn {DrawnGap(drawn, hand):0.00} m, collider {SolidGap(item, hand):0.00} m, hand off target {Vector3.Distance(hand, at):0.00} m, preview {Label(taken)}"
            );
            notes.Add(note);
            if (Vector3.Distance(hand, at) > 0.03f)
                Fail("the scripted hand missed its point: " + note);
            else if (ReferenceEquals(taken, item) != grabs)
                Fail((grabs ? "no grab on what is drawn: " : "a grab from empty air: ") + note);
        }
    }

    /// <summary>vr.244: lopsided items the plain x mirror put 2-14 cm off the left hand (docs/research/item-grab-shapes.md
    /// "Left-hand holds"), BingBong (turned half round for the left hand, its face to the back), then three symmetric
    /// controls.</summary>
    static readonly string[] LeftHoldItems =
    {
        "Shell Big",
        "Flag_Plantable_Checkpoint",
        "FireWood",
        "Glizzy",
        "Glizzy_CattailVariant",
        "Marshmallow",
        "CactusBall",
        "Amulet_Healing",
        "Parasol",
        "BingBong",
        "Sports Drink",
        "Warpsketball",
        "Bandages",
    };

    /// <summary>vr.244 screenshots one hold per hand of these, the hand raised in front of the face.</summary>
    static readonly string[] LeftHoldShots = { "Shell Big", "Glizzy", "BingBong" };

    /// <summary>How much farther than the right hold's a left hold may put a fist from the item, metres (the fist: the
    /// controller origin with the hand bone on the hold's grip, ItemHoldInfo.HoldGap). A relative bound: the game's own
    /// grips stand off some items' drawn surface in its right hold, so no fixed distance works. The absolute anchor is
    /// <see cref="GameGripTolerance"/>: the right hold must be the game's own.</summary>
    const float LeftHoldSlack = 0.02f;

    /// <summary>Most the welded right hand may sit off the item's own <c>Hand_R</c> (where vanilla puts the hand,
    /// CharacterItems.cs:861) plus its close-in shift (ItemHoldInfo.RightShift), metres: a break that moved both hands'
    /// holds alike passes the left-against-right checks, never this one. The shift is checked on its own, against the
    /// item's drawn surface (the table, the colliders without a matching entry): only a <see cref="GripFit"/> item has one, and it brings the fist nearer the item by no more
    /// than the game fist's gap less <see cref="GripFit.CloseInGap"/>.</summary>
    const float GameGripTolerance = 0.04f;

    /// <summary>vr.244: measuring slack on the close-in shift's bound, metres.</summary>
    const float CloseInSlack = 0.005f;

    /// <summary>vr.244: the drawn hand this near its grip (m) is on it.</summary>
    const float LeftHoldOnGrip = 0.04f;

    /// <summary>vr.244: seconds past the settle the hand has to land on its grip, past the longest swing a give gave
    /// (under 0.5 s in run 19); one that stays off fails.</summary>
    const float LeftHoldLand = 2f;

    /// <summary>The local player's <paramref name="left"/> hand bone as drawn (the <see cref="DrawnHands"/> proxy) at the
    /// game's hand size: the proxy is scaled about the controller's point in the palm (DrawnHands.Pose), so only a
    /// drawn proxy is moved back. Without the proxies, the ragdoll hand itself.</summary>
    static Vector3 DrawnHandBone(Character c, bool left)
    {
        var body = c.refs.ragdoll.partDict[left ? BodypartType.Hand_L : BodypartType.Hand_R].Rig;
        var drawn = DrawnHands.DrawnBone(body.transform);
        var driver = AvatarPoseDriver.Of(c);
        var palmRig = DrawnHands.Drawn && driver != null ? driver.HandRigOf(left) : null;
        var bone = drawn.position;
        if (palmRig != null)
        {
            palmRig.ControllerToBone(out var lp, out var lr);
            bone += drawn.rotation * (Quaternion.Inverse(lr) * lp) * (1f - DrawnHands.Factor);
        }
        return bone;
    }

    /// <summary>Where the held item puts the <paramref name="left"/> hand bone, world space: the driver's own grip
    /// (AvatarPoseDriver.HeldGripBone), which a front item turns about the fist and so off <c>Hand_R</c>, else the
    /// hold's grip on the item (<paramref name="info"/> bound to <paramref name="item"/>): on a book its chosen live
    /// edge or tray for that hand (<c>ItemHoldInfo.HoldPivot</c>), which no mirror of a corner grip gives.</summary>
    internal static Vector3 HeldGripPoint(Character c, Item item, ItemHoldInfo info, bool left)
    {
        var driver = AvatarPoseDriver.Of(c);
        if (driver != null && driver.HeldGripBone(left, out var bone))
            return bone;
        return item.transform.TransformPoint(
            info.IsBook
                ? info.HoldPivot(left)
                : info.HoldLocal(info.GripLocal, left, primaryGrip: true)
        );
    }

    /// <summary>
    /// vr.244: each item in the left hand, then the right (ItemHoldInfo.HoldLocal, Core LeftHold). The holding fist and
    /// the second hand's fist (each the controller origin with its hand bone on the hold's grip) are as near the item's
    /// drawn surface (ItemHoldInfo.HoldGap) on the left as on the right, within <see cref="LeftHoldSlack"/>; the welded hand sits on the hold's
    /// grip; and the item's middle and far end lie on the same side of the hand toward the face, inward and up, in
    /// both.
    /// </summary>
    IEnumerator LeftHoldStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var all = new List<Item>(SandboxActions.Items);
        var notes = new List<string>();
        // Every item is held and judged; the step fails at the end with all that failed, so one cannot hide the rest.
        var failures = new List<string>();
        var info = new ItemHoldInfo();
        foreach (var itemName in LeftHoldItems)
        {
            var prefab = FindItem(all, itemName);
            if (prefab == null || !string.Equals(prefab.name, itemName, StringComparison.Ordinal))
            {
                failures.Add(itemName + " not in the database");
                continue;
            }
            var side = new Hold[2];
            string lost = null;
            for (int h = 0; h < 2 && lost == null; h++)
            {
                bool left = h == 0;
                yield return GiveAndHold(prefab);
                if (!stepOk)
                {
                    // The give itself failed: say so with what was judged before it.
                    if (failures.Count > 0)
                        failNote += "; before it: " + string.Join("; ", failures);
                    yield break;
                }
                LocalHold.ItemInLeftHand = left;
                LocalHold.TwoHand = false;
                // The weld moves to the new hand once the attach has settled (AvatarPoseDriver.ReconcileWeld).
                yield return Wait(0.8f);
                var item = HeldItem();
                if (item == null || !info.Bind(item))
                {
                    lost = $"{itemName} left the {(left ? "left" : "right")} hand";
                    break;
                }
                // The give jolts the body and the arm arrives through it, so the hand gets time to land before it is
                // judged. Read at the end of the frame: DrawnHands poses the hand in LateUpdate, and from Update the
                // pose is a frame behind the item (run 19: 0.1-0.2 m on a body still swinging at 13 fps, #121).
                var endOfFrame = new WaitForEndOfFrame();
                float landFrom = Now;
                do yield return endOfFrame;
                while (
                    item != null
                    && Now - landFrom < LeftHoldLand
                    && Vector3.Distance(DrawnHandBone(c, left), HeldGripPoint(c, item, info, left))
                        > LeftHoldOnGrip
                );
                float landed = Now - landFrom;
                if (item == null)
                {
                    lost = $"{itemName} left the {(left ? "left" : "right")} hand";
                    break;
                }
                var hand = rig.Hand(left);
                var head = rig.Head;
                var middle = info.Middle(left);
                // The far end on the drawn surface, as the left hold's fit reads it (ItemHoldInfo.FarEndLocal, #261).
                var far = info.FarEndLocal(info.GripLocal);
                HeldItemPoints.World(item, hand, left, middle, out var mid);
                HeldItemPoints.World(item, hand, left, far, out var end);
                // The item's +Z as drawn, against the way to the eyes: which of its sides faces the player.
                HeldItemPoints.World(
                    item,
                    hand,
                    left,
                    middle + Vector3.forward * 0.1f,
                    out var ahead
                );
                // Toward the body's midline from this hand, along the face's right.
                float inward = left ? 1f : -1f;
                var driver = AvatarPoseDriver.Of(c);
                var grip = HeldGripPoint(c, item, info, left);
                // The game's own grip, read from the item itself (not ItemHoldInfo), for the right hand only.
                var gameGrip = left ? null : item.transform.Find("Hand_R");
                bool welded = driver != null && !driver.HeldReleased;
                // The hand as the player sees it, which reaches past an arm too short for the hold's controller onto
                // the item the weld carries out there (HeldShift, #66).
                var drawnBone = DrawnHandBone(c, left);
                // The game fist's gap, from the item's own Hand_R and the right rig only (not ItemHoldInfo's grips),
                // on the drawn surface the hold reads (ItemHoldInfo.SurfaceGapWorld): the close-in shift is judged
                // against it.
                var rightRig = HandRig.Built(false);
                float gameFistGap = float.NaN;
                if (gameGrip != null && rightRig != null)
                {
                    rightRig.ControllerToBone(out var glp, out var glr);
                    var gameRot = Quaternion.Inverse(item.transform.rotation) * gameGrip.rotation;
                    gameFistGap = info.SurfaceGapWorld(
                        item.transform.TransformPoint(
                            gameGrip.localPosition + gameRot * (Quaternion.Inverse(glr) * -glp)
                        ),
                        out _,
                        out _
                    );
                }
                side[h] = new Hold
                {
                    Palm = info.HoldGap(left, true),
                    Second = info.HoldGap(left, false),
                    // Welded, the drawn hand is on the grip; free of the weld it follows the controller instead.
                    HandOff = welded ? Vector3.Distance(drawnBone, grip) : float.NaN,
                    GameGripOff =
                        welded && gameGrip != null
                            ? Vector3.Distance(drawnBone, gameGrip.position)
                            : float.NaN,
                    Shift = left ? 0f : info.RightShift.magnitude,
                    GameFistGap = gameFistGap,
                    MidIn = Vector3.Dot(mid - hand.position, head.right) * inward,
                    EndIn = Vector3.Dot(end - hand.position, head.right) * inward,
                    EndUp = Vector3.Dot(end - hand.position, head.up),
                    Plane = info.LeftPlaneUsed,
                    KeepsFront = info.LeftKeepsFront,
                    EvenEnds = info.LeftTurnsEnd,
                    Front = info.LeftHasFront,
                    TurnsToEyes = info.HasFront,
                    Facing = Vector3.Dot(
                        (ahead - mid).normalized,
                        (head.position - mid).normalized
                    ),
                };
                var held = side[h];
                // Every hold's numbers, passing or not.
                Plugin.Log.LogInfo(
                    F(
                        $"[selftest] vr.244 {itemName} {(left ? "left" : "right")}: plane {held.Plane}{(held.EvenEnds ? " (even ends)" : "")}, fist gap {held.Palm:0.000} m, second {held.Second:0.000} m, hand on grip {held.HandOff:0.000} m ({landed:0.00} s past the settle), middle in {held.MidIn:0.00}, far end in {held.EndIn:0.00} up {held.EndUp:0.00}, +Z to the eyes {held.Facing:0.00}{(held.Front ? " (has a front)" : "")}"
                    )
                );
                if (Array.IndexOf(LeftHoldShots, itemName) >= 0)
                {
                    var rest = Script(left).Position;
                    yield return RaiseHeld(item, left, middle);
                    yield return ShotAt(
                        $"vr-244-{itemName.Replace(' ', '-')}-{(left ? "left" : "right")}",
                        raisedMiddle,
                        FrameDistance(item, info)
                    );
                    yield return MoveTrack(left, rest, 0.3f);
                }
                yield return ReleaseHeld();
                if (!heldReleased)
                    lost =
                        $"{itemName} stayed in the {(left ? "left" : "right")} hand: {heldReleaseNote}";
            }
            if (lost != null)
            {
                failures.Add(lost);
                if (HeldItem() != null)
                    yield return ReleaseHeld();
                continue;
            }
            var l = side[0];
            var r = side[1];
            string note = F(
                $"{itemName} ({l.Plane}{(l.EvenEnds ? ", even ends" : "")}): fist gap L {l.Palm:0.000} R {r.Palm:0.000}, second L {l.Second:0.000} R {r.Second:0.000}, hand on grip L {l.HandOff:0.000} R {r.HandOff:0.000} (R on the game's Hand_R {r.GameGripOff:0.000}, close-in shift {r.Shift:0.000} from a game fist gap of {r.GameFistGap:0.000}), middle in L {l.MidIn:0.00} R {r.MidIn:0.00}, end in L {l.EndIn:0.00} R {r.EndIn:0.00} up L {l.EndUp:0.00} R {r.EndUp:0.00}, +Z to the eyes L {l.Facing:0.00} R {r.Facing:0.00}{(l.Front ? " (has a front)" : "")}"
            );
            notes.Add(note);
            string verdict =
                float.IsNaN(l.Palm) || float.IsNaN(r.Palm) ? "nothing to measure the fist against"
                : float.IsNaN(l.HandOff) || float.IsNaN(r.HandOff)
                    ? "the hand on the grip was not measured (the weld let the item go)"
                : l.Palm > r.Palm + LeftHoldSlack
                    ? F(
                        $"the left fist is off the item: {l.Palm:0.000} m against the game's right hold's {r.Palm:0.000} m"
                    )
                // The surface's closest point reads 0 inside: a fist sunk into the item (the CactusBall's plain mirror).
                : l.Palm < r.Palm - LeftHold.DeepTolerance ? "the left fist sinks into the item"
                : !float.IsNaN(l.Second) && l.Second > r.Second + LeftHoldSlack
                    ? "the left hold's second grip is off the item"
                : l.HandOff > LeftHoldOnGrip || r.HandOff > LeftHoldOnGrip
                    ? "the welded hand is off its grip"
                // NaN too: an item without Hand_R, or one the weld let go, is not the game's own hold. A front item
                // turns about the fist, so its hand leaves Hand_R by design; the log line still shows how far.
                : !r.TurnsToEyes && !(r.GameGripOff <= GameGripTolerance + r.Shift)
                    ? F(
                        $"the right hold is not the game's own: the welded right hand is {r.GameGripOff:0.000} m off the item's Hand_R, its close-in shift {r.Shift:0.000} m"
                    )
                // The close-in shift, judged without ItemHoldInfo: only on a table item, toward the item, and no
                // closer than GripFit.CloseInGap.
                : r.Shift > 0f && !GripFit.CloseIn(itemName)
                    ? "the right grip moved on an item outside the close-in table"
                : r.Shift > 0f && !(r.Shift <= r.GameFistGap - GripFit.CloseInGap + CloseInSlack)
                    ? "the close-in shift runs past the game fist's gap"
                : r.Shift > 0f && !(r.Palm < r.GameFistGap)
                    ? "the close-in shift moved the fist away from the item"
                : Flipped(l.MidIn, r.MidIn)
                || (!l.EvenEnds && (Flipped(l.EndIn, r.EndIn) || Flipped(l.EndUp, r.EndUp)))
                    ? "the item turns the other way in the left hand"
                // Only a plane that turns the item round (the z plane, or one leaning like it: the flag's, #254) shows its
                // other side; on any other the side facing the player must stay so.
                : l.KeepsFront && Flipped(l.Facing, r.Facing, 0.3f)
                    ? "the item shows the player its other side in the left hand"
                : null;
            if (verdict != null)
                failures.Add(verdict + ": " + note);
        }
        if (failures.Count > 0)
            Fail(
                $"{failures.Count} of {LeftHoldItems.Length} items: " + string.Join("; ", failures)
            );
        else
            stepNote = string.Join("; ", notes);

        // Opposite sides, each clear of the hand by more than a hand's half width.
        static bool Flipped(float a, float b, float clear = 0.03f) =>
            a * b < 0f && Mathf.Abs(a) > clear && Mathf.Abs(b) > clear;
    }

    /// <summary>Where <see cref="RaiseHeld"/> left the held item's middle, world space.</summary>
    Vector3 raisedMiddle;

    /// <summary>
    /// Holds the item up in front of the face, its middle (<paramref name="middle"/>, item frame) centred 0.45 m from
    /// the eyes: the scripted hand goes where that puts the middle (tracking space), then once more to settle. The
    /// hand keeps its rest rotation, a fist held up with the forearm toward the eyes.
    /// </summary>
    IEnumerator RaiseHeld(Item item, bool left, Vector3 middle)
    {
        var rig = VRRig.Instance;
        HeadFrame(out var eyes, out var forward, out _);
        var goal = eyes + forward * 0.45f;
        for (int pass = 0; pass < 2; pass++)
        {
            HeldItemPoints.World(item, rig.Hand(left), left, middle, out raisedMiddle);
            var offset =
                rig.Origin.InverseTransformPoint(raisedMiddle)
                - rig.Origin.InverseTransformPoint(rig.Hand(left).position);
            yield return MoveTrack(left, goal - offset, 0.4f);
            yield return Wait(0.3f);
        }
        HeldItemPoints.World(item, rig.Hand(left), left, middle, out raisedMiddle);
    }

    /// <summary>How far back along the eye's line a shot of the held item stands so all of it is in frame: from the
    /// eyes, or farther for a big item (BingBong is over a metre wide as drawn, and the 0.45 m view of it showed only
    /// cloth).</summary>
    static float FrameDistance(Item item, ItemHoldInfo info) =>
        Mathf.Max(
            0.45f,
            0.75f * (info.BoundsMax - info.BoundsMin).magnitude * HeldItemScale.Factor(item)
        );

    /// <summary>vr.245: items whose front matters (Core ItemFront, docs/research/item-fronts.csv): a face, a dial, a
    /// cover, a packaged food, a medallion.</summary>
    static readonly string[] FrontItems =
    {
        "BingBong",
        "Compass",
        "Passport",
        "Granola Bar",
        "Amulet_Healing",
    };

    /// <summary>vr.245 screenshots these in each hand.</summary>
    static readonly string[] FrontShots = { "BingBong", "Compass" };

    /// <summary>vr.245: the least dot between a held item's front and the way from its middle to the eyes.</summary>
    const float FrontMinFacing = 0.9f;

    /// <summary>
    /// The natural hold of Core <see cref="ItemFront"/>: the fist 0.45 m (<see cref="ItemFront.ViewDistance"/>) before
    /// the eyes, a little low and to its own side, turned so <see cref="ItemFront.EyeInGrip"/> runs from it to the
    /// eyes with the thumb end up (<see cref="ItemFront.NaturalGrip"/>). MoveTrack aims the scripted hand away from the
    /// head as it goes (SetHand), so the rotation is set once it arrives.
    /// </summary>
    IEnumerator HoldNaturally(bool left)
    {
        HeadFrame(out var eyes, out var forward, out var right);
        float side = left ? -1f : 1f;
        var toEyes = (-0.9f * forward + 0.33f * Vector3.up - 0.2f * side * right).normalized;
        yield return MoveTrack(left, eyes - toEyes * ItemFront.ViewDistance, 0.4f);
        Script(left).Rotation = ItemFront.NaturalGrip(toEyes.N(), Vector3.up.N(), left).U();
        yield return Wait(0.4f);
    }

    /// <summary>
    /// vr.245: each front item, held in the natural hold in the left hand and then the right (<see cref="HoldNaturally"/>),
    /// shows its front to the eyes: the front (Core <see cref="ItemFront"/>, turned in AvatarPoseDriver.ItemInController)
    /// as drawn has a dot of at least <see cref="FrontMinFacing"/> with the way from the item's middle to the eyes. One
    /// log line per item and hand; the step fails at the end with every item that failed.
    /// </summary>
    IEnumerator ItemFrontStep()
    {
        var rig = VRRig.Instance;
        var all = new List<Item>(SandboxActions.Items);
        var notes = new List<string>();
        var failures = new List<string>();
        var info = new ItemHoldInfo();
        foreach (var itemName in FrontItems)
        {
            var prefab = FindItem(all, itemName);
            if (prefab == null || !string.Equals(prefab.name, itemName, StringComparison.Ordinal))
            {
                failures.Add(itemName + " not in the database");
                continue;
            }
            for (int h = 0; h < 2; h++)
            {
                bool left = h == 0;
                string hand = left ? "left" : "right";
                yield return GiveAndHold(prefab);
                if (!stepOk)
                {
                    if (failures.Count > 0)
                        failNote += "; before it: " + string.Join("; ", failures);
                    yield break;
                }
                LocalHold.ItemInLeftHand = left;
                LocalHold.TwoHand = false;
                // The weld moves to the new hand once the attach has settled (AvatarPoseDriver.ReconcileWeld).
                yield return Wait(0.8f);
                var item = HeldItem();
                if (item == null || !info.Bind(item))
                {
                    failures.Add($"{itemName} left the {hand} hand");
                    continue;
                }
                if (!info.HasFront)
                {
                    failures.Add($"{itemName} has no front in the table");
                    yield return ReleaseHeld();
                    continue;
                }
                var rest = Script(left).Position;
                var middle = (info.BoundsMin + info.BoundsMax) * 0.5f;
                yield return HoldNaturally(left);
                HeldItemPoints.World(item, rig.Hand(left), left, middle, out var mid);
                HeldItemPoints.World(
                    item,
                    rig.Hand(left),
                    left,
                    middle + info.Front * 0.1f,
                    out var ahead
                );
                var eyes = rig.Head.position;
                float facing = Vector3.Dot((ahead - mid).normalized, (eyes - mid).normalized);
                string line = F(
                    $"{itemName} {hand}: front to the eyes {facing:0.00}, middle {Vector3.Distance(mid, eyes):0.00} m from the eyes"
                );
                Plugin.Log.LogInfo("[selftest] vr.245 " + line);
                notes.Add(line);
                if (facing < FrontMinFacing)
                    failures.Add($"{itemName} does not face the eyes: {line}");
                if (Array.IndexOf(FrontShots, itemName) >= 0)
                    yield return ShotAt(
                        $"vr-245-{itemName.Replace(' ', '-')}-{hand}",
                        mid,
                        FrameDistance(item, info)
                    );
                yield return MoveTrack(left, rest, 0.3f);
                yield return ReleaseHeld();
                if (!heldReleased)
                    failures.Add($"{itemName} stayed in the {hand} hand: {heldReleaseNote}");
            }
        }
        if (failures.Count > 0)
            Fail(
                $"{failures.Count} failed: "
                    + string.Join("; ", failures)
                    + "; all: "
                    + string.Join("; ", notes)
            );
        else
            stepNote = string.Join("; ", notes);
    }

    bool heldReleased;
    string heldReleaseNote;

    /// <summary>
    /// Lets go of the held item within a few seconds, whatever it is, and says whether it went
    /// (<see cref="heldReleased"/>), never failing the step. A drop tap first; a sticky item (the cactus ball) aborts a
    /// drop below its throw charge (CharacterItems.cs:277-289), so it, or anything else still held, goes through the
    /// game's own put-away, <c>EquipSlot(None)</c> (CharacterItems.cs:482-505, as climbing stows it:
    /// CharacterClimbing.cs:584), which pockets or drops it. The hotbar is emptied after so the next give finds a free slot.
    /// </summary>
    IEnumerator ReleaseHeld()
    {
        var c = Character.localCharacter;
        var held = HeldItem();
        heldReleaseNote = "";
        // Read now: a drop destroys the held item and spawns a copy on the ground (CharacterItems.cs:397-415).
        bool had = held != null;
        ushort heldId = had ? held.itemID : (ushort)0;
        var heldAt = had ? held.transform.position : Vector3.zero;
        // The ground copies there already: a pocketing release spawns none, and a staged one must stay.
        var groundBefore = new HashSet<int>();
        if (had)
            foreach (var it in Item.ALL_ITEMS)
                if (it != null && it.itemID == heldId && it.itemState == ItemState.Ground)
                    groundBefore.Add(it.GetInstanceID());
        if (held != null && !held.TryGetComponent<StickyItemComponent>(out _))
        {
            float end = Now + 1.5f;
            while (HeldItem() != null && Now < end)
            {
                SelfTestInputPatch.DropOnce = true;
                yield return Wait(0.3f);
            }
        }
        if (HeldItem() != null)
        {
            heldReleaseNote = "a drop tap left it in hand; ";
            var items = c.refs.items;
            items.EquipSlot(Zorro.Core.Optionable<byte>.None);
            yield return WaitFor(() => HeldItem() == null, 2f);
            // An item that cannot be pocketed leaves the hand at once, but the put-away's EquipSlotRpc(-1) follows
            // 0.15 s later (CharacterItems.cs:500-538) and stashes and destroys whatever is in the hand by then
            // (:568-572): run 12 gave the next cactus inside that window and lost it ("left the right hand").
            yield return WaitFor(() => items.currentSelectedSlot.IsNone, 1f);
            yield return null;
        }
        heldReleased = HeldItem() == null;
        // What the release dropped stays in the world: a CactusBall cannot be pocketed (UIData.canPocket false), so
        // EquipSlot(None) drops it at the hand (CharacterItems.cs:497-502), where it sticks to its holder
        // (CactusBall.cs:15-20) and stays the hovered interactible, its "CACTUS" name prompt (GUIManager.cs:1045-1057)
        // floating in every later shot. Remove it so the next hold starts clean. Not the held item: the drop destroyed
        // that, and the copy stayed at the hand, in the next give's place (vr.244: the next CactusBall's weld rode
        // 0.3 m off the hand, or slipped 4.65 m/s against it).
        if (heldReleased && had && DroppedCopy(heldId, heldAt, groundBefore) is { } dropped)
        {
            var view = dropped.GetComponent<PhotonView>();
            if (view != null && (view.IsMine || PhotonNetwork.IsMasterClient))
                PhotonNetwork.Destroy(dropped.gameObject);
        }
        if (heldReleased)
            EmptyHotbar(c);
        else
            heldReleaseNote += "EquipSlot(None) left it in hand too";
    }

    /// <summary>The ground item with <paramref name="id"/> nearest <paramref name="at"/>, within 1.5 m, not in
    /// <paramref name="before"/>, else null: the copy a drop spawned there (Item.cs:103 ALL_ITEMS).</summary>
    static Item DroppedCopy(ushort id, Vector3 at, HashSet<int> before)
    {
        Item best = null;
        float bestDist = 1.5f;
        foreach (var it in Item.ALL_ITEMS)
        {
            if (
                it == null
                || it.itemID != id
                || it.itemState != ItemState.Ground
                || before.Contains(it.GetInstanceID())
            )
                continue;
            float d = Vector3.Distance(it.transform.position, at);
            if (d < bestDist)
            {
                best = it;
                bestDist = d;
            }
        }
        return best;
    }

    struct Hold
    {
        /// <summary>The holding hand's fist gap to the item (ItemHoldInfo.HoldGap); named Palm for log
        /// compatibility.</summary>
        public float Palm;
        public float Second;
        public float HandOff;

        /// <summary>Right hand only: the welded hand body to the item's own <c>Hand_R</c>, metres.</summary>
        public float GameGripOff;

        /// <summary>Right hand only: the length of the close-in shift (ItemHoldInfo.RightShift), metres.</summary>
        public float Shift;

        /// <summary>Right hand only: the game fist's gap to the item's drawn surface (the controller origin with the right
        /// hand bone on the item's own <c>Hand_R</c>), metres.</summary>
        public float GameFistGap;

        /// <summary>The item turns its front to the eyes about the fist (ItemHoldInfo.HasFront), its hand off
        /// <c>Hand_R</c> by design.</summary>
        public bool TurnsToEyes;
        public float MidIn;
        public float EndIn;
        public float EndUp;
        public LeftPlane Plane;

        /// <summary>The left plane keeps the side facing the player (ItemHoldInfo.LeftKeepsFront).</summary>
        public bool KeepsFront;

        /// <summary>The left hold turns the item round across a plane it is even about: its ends look alike.</summary>
        public bool EvenEnds;

        /// <summary>The item's front and back differ (ItemHoldInfo.LeftHasFront).</summary>
        public bool Front;

        /// <summary>Cosine between the item's +Z as drawn and the way from it to the eyes.</summary>
        public float Facing;
    }

    /// <summary>How far past the grab radius the vr.243 miss probe stands, metres.</summary>
    const float DrawnMargin = 0.05f;

    static Item Floating(GameObject go)
    {
        var item = go.GetComponent<Item>();
        if (item.rig != null)
            item.rig.isKinematic = true;
        return item;
    }

    /// <summary>The item's enabled mesh renderer named <paramref name="name"/> (any when null).</summary>
    static MeshRenderer Drawn(Item item, string name)
    {
        foreach (var r in item.GetComponentsInChildren<MeshRenderer>())
        {
            if (
                r.enabled
                && r.GetComponent<MeshFilter>() != null
                && (name == null || r.name == name)
            )
                return r;
        }
        return null;
    }

    /// <summary>The point of the renderer's mesh box (its own frame) nearest <paramref name="p"/>.</summary>
    static Vector3 DrawnPoint(Renderer r, Vector3 p)
    {
        var b = r.GetComponent<MeshFilter>().sharedMesh.bounds;
        var local = r.transform.InverseTransformPoint(p);
        return r.transform.TransformPoint(
            new Vector3(
                Mathf.Clamp(local.x, b.min.x, b.max.x),
                Mathf.Clamp(local.y, b.min.y, b.max.y),
                Mathf.Clamp(local.z, b.min.z, b.max.z)
            )
        );
    }

    static float DrawnGap(Renderer r, Vector3 p) => Vector3.Distance(DrawnPoint(r, p), p);

    /// <summary>The nearest point of the item's enabled solid colliders (every item's is convex, per the audit).</summary>
    static Vector3 SolidPoint(Item item, Vector3 p)
    {
        var best = item.Center();
        float d = float.MaxValue;
        foreach (var col in item.colliders)
        {
            if (col == null || !col.enabled || col.isTrigger || !col.gameObject.activeInHierarchy)
                continue;
            var q = col.ClosestPoint(p);
            if ((q - p).sqrMagnitude < d)
            {
                d = (q - p).sqrMagnitude;
                best = q;
            }
        }
        return best;
    }

    static float SolidGap(Item item, Vector3 p) => Vector3.Distance(SolidPoint(item, p), p);

    /// <summary>
    /// vr.173: the ghost hand (avatar.local <see cref="ReachGhost"/>) shows where the real hand is when the character's
    /// arm cannot get there, and only then, for the right hand and then the left: none with the hand at rest; with the
    /// controller held out ahead at shoulder height 0.35 m past the arm's reach, fingers up, it fades in; back at rest
    /// it fades out. While it shows (<see cref="GhostShownChecks"/>): the ghost hand bone sits within 1 cm and 2 deg of
    /// where the drawn hand would at the controller, every finger joint is on its real joint's pose and mapped to the
    /// body mesh's bone slot, a fist of skeletal curls bends a ghost joint at least 30 deg (skipped with Avatar.Fingers
    /// off), and the hand's joints are inside the eye camera's view, above the ground and not behind terrain; close
    /// eye shot vr.173-ghost-hand and witness vr.173-ghost (with -left for the left hand). Run 1 held the controller 5
    /// cm over the tracking floor: the ghost sat in the beach's sand, while the renderer's isVisible (any camera, no
    /// depth) passed.
    /// </summary>
    IEnumerator ReachGhostStep()
    {
        if (!AvatarConfig.Instance.ReachGhostHand)
        {
            stepSkip = "Avatar.ReachGhostHand off";
            yield break;
        }
        var fails = new List<string>();
        var notes = new List<string>();
        yield return GhostReach(false, fails, notes);
        yield return GhostReach(true, fails, notes);
        if (fails.Count > 0)
            Fail(string.Join("; ", fails) + " | " + string.Join("; ", notes));
        else
            stepNote = string.Join("; ", notes);
    }

    /// <summary>vr.173 for one hand: rest, out past the arm's reach, back.</summary>
    IEnumerator GhostReach(bool left, List<string> fails, List<string> notes)
    {
        string side = left ? "left" : "right";
        var rig = VRRig.Instance;
        // Fade time from the rule (GhostFade.Rate) plus the arm's settling.
        float settle = 1f / GhostFade.Rate + 0.6f;
        var rest = Script(left).Position;
        yield return Wait(settle);
        float atRest = ReachGhost.Alpha(left);
        var c = Character.localCharacter;
        var drv = c != null ? AvatarPoseDriver.Of(c) : null;
        if (
            drv == null
            || rig.Head == null
            || !drv.ReachGap(left, out _, out var shoulder, out _, out var arm)
        )
        {
            fails.Add($"{side}: no reach to measure");
            yield break;
        }
        // Ahead of the shoulder at its height, 0.35 m past the reach (full fade by 0.15 m), in the eye's view and far
        // from the ground; fingers up and the thumb inward, so the eye sees the hand broadside.
        var ahead = Flat(rig.Head.forward);
        var outWorld = shoulder + ahead * (arm + 0.35f);
        var reach = rig.Origin.InverseTransformPoint(outWorld);
        HeadFrame(out _, out _, out var trackRight);
        HoldTurn(left, HandLook(Vector3.up, left ? trackRight : -trackRight));
        yield return MoveTrack(left, reach, 0.5f);
        yield return Wait(settle);
        float reaching = ReachGhost.Alpha(left);
        drv.ReachGap(left, out float gap, out _, out _, out _);
        var ghostFails = new List<string>();
        var ghostNotes = new List<string>();
        if (reaching >= 0.5f)
            yield return GhostShownChecks(left, ghostFails, ghostNotes);
        yield return MoveTrack(left, rest, 0.5f);
        FreeTurn(left);
        // Poll the fade-out from the moment the hand is back (frames run ~28 ms in the VR runs).
        float start = Now;
        while (Now - start < 1f && ReachGhost.Alpha(left) > 0f)
            yield return null;
        float fadeOut = Now - start;
        float back = ReachGhost.Alpha(left);
        notes.Add(
            F(
                $"{side}: ghost alpha at rest {atRest:0.00}, controller {arm + 0.35f:0.00} m ahead of the shoulder (short {gap:0.00} m) {reaching:0.00}, back at rest {back:0.00} after {fadeOut:0.00} s"
            )
        );
        if (atRest > 0f)
            fails.Add($"{side}: ghost hand shown with the hand at rest");
        else if (reaching < 0.5f)
            fails.Add($"{side}: no ghost hand at a controller the arm cannot reach");
        else if (back > 0f)
            fails.Add($"{side}: ghost hand stayed after the hand came back");
        if (ghostNotes.Count > 0)
            notes.Add($"{side}: " + string.Join(", ", ghostNotes));
        foreach (var f in ghostFails)
            fails.Add($"{side} ghost hand: {f}");
    }

    /// <summary>The ghost as the eye sees it: its hand bone and finger joints inside the eye camera's view, each above
    /// the ground under it, and no terrain between the eye and the hand. The renderer's isVisible counts any camera
    /// and no depth: run 1's ghost sat in the sand and passed it.</summary>
    static void Seen(bool left, Transform hand, List<string> fails, List<string> notes)
    {
        var rig = VRRig.Instance;
        var cam = rig != null ? rig.HeadCamera : null;
        if (cam == null)
        {
            fails.Add("no eye camera");
            return;
        }
        ReachGhost.Parts(left, out _, out _, out _, out var joints);
        var centre = hand.position;
        float clear = float.MaxValue;
        int outside = 0;
        void Point(Vector3 p)
        {
            var v = cam.WorldToViewportPoint(p);
            if (v.z <= 0f || v.x < 0.05f || v.x > 0.95f || v.y < 0.05f || v.y > 0.95f)
                outside++;
            // From just above, so a palm or rock overhead is not taken for the ground; deep burial fails the linecast.
            if (Terrain(p + Vector3.up * 0.5f, Vector3.down, 2.5f, out var hit))
                clear = Mathf.Min(clear, p.y - hit.point.y);
        }
        Point(hand.position);
        foreach (var j in joints)
        {
            if (j == null)
                continue;
            Point(j.position);
            centre += j.position;
        }
        centre /= joints.Length + 1;
        var view = cam.WorldToViewportPoint(centre);
        bool hidden = Physics.Linecast(
            cam.transform.position,
            centre,
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        );
        notes.Add(
            F(
                $"seen at viewport ({view.x:0.00}, {view.y:0.00}) {view.z:0.00} m, {outside} of {joints.Length + 1} joints outside the view, lowest joint {(clear < float.MaxValue ? clear.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " m over the ground" : "over no ground within 2 m")}{(hidden ? ", terrain between eye and hand" : "")}"
            )
        );
        if (outside > 0)
            fails.Add("ghost hand not inside the eye's view");
        if (clear < 0.02f)
            fails.Add("ghost hand in the ground");
        if (hidden)
            fails.Add("terrain between the eye and the ghost hand");
    }

    /// <summary>vr.173's colour read, from the eye's own pixels, logged and never failed (its noise is as large as
    /// its signal): how many pixels hiding the shown ghost uncovers that
    /// differ clearly from it (<see cref="DrawnPixels.Uncovered"/>). The first see-through hand was a pale tan 20 to 30
    /// a channel off the sand behind it and all but invisible (run ghost-3); the placement checks passed it. Time
    /// stands still for the reads (the ghost shows and hides without it), and what still moved in the frame before the
    /// hide is taken off the count. It cannot tell a solid hand from a see-through one: the close shot shows that.</summary>
    static IEnumerator GhostInEye(List<string> notes)
    {
        var rig = VRRig.Instance;
        var display = XRRuntimeInfo.Display;
        var cam = rig != null ? rig.HeadCamera : null;
        if (cam == null || display == null || display.GetRenderPassCount() == 0)
        {
            notes.Add("ghost colour not read: no head camera or XR display");
            yield break;
        }
        int passes = display.GetRenderPassCount();
        var before = new EyeImages(passes);
        var shown = new EyeImages(passes);
        var hidden = new EyeImages(passes);
        float timeScale = Time.timeScale;
        // Guard's Unwind only disposes a cut-off step, so the restores must sit in finally.
        try
        {
            // Smoke, fronds and water would count as uncovered; Wait and ReadEyes run on real time.
            Time.timeScale = 0f;
            yield return null;
            yield return ReadEyes(cam, display, before);
            // Hiding the ghost below spends one more frame; the same here, so both windows hold as much motion.
            yield return null;
            yield return ReadEyes(cam, display, shown);
            ReachGhost.HiddenForTest = true;
            yield return null;
            yield return ReadEyes(cam, display, hidden);
        }
        finally
        {
            ReachGhost.HiddenForTest = false;
            Time.timeScale = timeScale;
        }
        string problem = before.Problem ?? shown.Problem ?? hidden.Problem;
        if (problem != null)
        {
            notes.Add($"ghost colour not read: {problem}");
            yield break;
        }
        int count = DrawnPixels.Uncovered(
            before.Pixels[0],
            shown.Pixels[0],
            hidden.Pixels[0],
            out int drawn,
            out int behind
        );
        // What moved in the frame before the hide, with time held: about as much again moved during the hide.
        int noise = Mathf.RoundToInt(
            DrawnPixels.ChangedShare(before.Pixels[0], shown.Pixels[0]) * shown.Width * shown.Height
        );
        // A note, never a fail: a frame's own motion is as large as the ghost (run ghost-4: 987 px uncovered, 1168
        // moved anyway, with the ghost plain in the shots), and a rim covers fewer pixels still.
        notes.Add(
            F(
                $"hiding the ghost uncovered {count} px of the left eye's {shown.Width}x{shown.Height} by {DrawnPixels.ChannelStep} a channel (a frame moved {noise}, {(count - noise < DrawnPixels.MinUncovered ? "under" : "over")} the {DrawnPixels.MinUncovered} px mark), mean colour {drawn:X6} over {behind:X6} behind"
            )
        );
    }

    static readonly float[] CurlsOpen = { 0f, 0f, 0f, 0f, 0f };
    static readonly float[] CurlsFist = { 1f, 1f, 1f, 1f, 1f };

    /// <summary>vr.173 while a ghost shows, with the scripted hand held still. The step runs between Update and
    /// LateUpdate, so the ghost root and its joints hold the previous frame's LateUpdate pose; with the hand static
    /// that equals this frame's.</summary>
    IEnumerator GhostShownChecks(bool left, List<string> fails, List<string> notes)
    {
        var c = Character.localCharacter;
        var drv = c != null ? AvatarPoseDriver.Of(c) : null;
        var hr = drv != null ? drv.HandRigOf(left) : null;
        var grip = VRRig.Instance != null ? VRRig.Instance.Hand(left) : null;
        bool rigged = hr != null && grip != null;
        if (!rigged)
            fails.Add("no hand rig");
        if (!ReachGhost.Parts(left, out var hand, out _, out _, out _))
        {
            fails.Add("ghost hand not built");
            yield break;
        }
        if (rigged)
        {
            hr.BoneFromController(grip.position, grip.rotation, out var wantBone, out var wantRot);
            var want = GhostHand.HandBone(grip.position.N(), wantBone.N(), DrawnHands.Factor).U();
            float off = Vector3.Distance(hand.position, want);
            float turn = Quaternion.Angle(hand.rotation, wantRot);
            notes.Add(
                F($"ghost hand bone {off * 100f:0.00} cm, {turn:0.00} deg off the controller's")
            );
            if (off > 0.01f || turn > 2f)
                fails.Add("ghost hand away from the controller");
        }
        Attached("held");
        if (!AvatarConfig.Instance.Fingers)
            notes.Add("curl skipped: Avatar.Fingers off");
        else if (rigged && ReachGhost.Parts(left, out _, out _, out _, out var joints))
        {
            var open = new Quaternion[joints.Length];
            float bend = 0f;
            try
            {
                Script(left).SkeletalCurls = CurlsOpen;
                yield return Wait(0.5f); // curls ease at 20/s
                for (int i = 0; i < joints.Length; i++)
                    open[i] = joints[i] != null ? joints[i].localRotation : Quaternion.identity;
                Attached("open");
                Script(left).SkeletalCurls = CurlsFist;
                yield return Wait(0.5f);
                for (int i = 0; i < joints.Length; i++)
                    if (joints[i] != null)
                        bend = Mathf.Max(bend, Quaternion.Angle(open[i], joints[i].localRotation));
                Attached("fist");
            }
            finally
            {
                Script(left).SkeletalCurls = null;
            }
            notes.Add(F($"open to fist bends a ghost joint {bend:0.0} deg"));
            if (bend < 30f)
                fails.Add("ghost fingers do not follow the skeletal curls");
            if (ReachGhost.Alpha(left) < 0.5f)
                fails.Add(F($"ghost faded during the curls ({ReachGhost.Alpha(left):0.00})"));
        }
        if (!ReachGhost.Parts(left, out hand, out _, out _, out _))
        {
            fails.Add("ghost hand hidden before the shots");
            yield break;
        }
        string suffix = left ? "-left" : "";
        Seen(left, hand, fails, notes);
        // Close up along the eye's line: from the eye a hand-sized ghost is ~30 px.
        yield return ShotAt("vr.173-ghost-hand" + suffix, hand.position, 0.3f);
        yield return Witness("vr.173-ghost" + suffix);
        notes.Add(
            F(
                $"ghost alpha after the shots {ReachGhost.Alpha(left):0.00}, shader {ReachGhost.ShaderName}"
            )
        );
        yield return GhostInEye(notes);

        // Each finger joint copies its real joint's local pose, sits where its real joint does relative to the hand
        // (a mirror under the wrong parent or a skipped ancestor moves it), and fills the body mesh's bone slot of that
        // joint (one left on the collapse transform folds the finger onto the wrist); every other slot is collapsed.
        void Attached(string when)
        {
            var realHand = ReachGhost.RealHand(left);
            if (
                !ReachGhost.Parts(
                    left,
                    out var root,
                    out var ghostSkin,
                    out var real,
                    out var mirror
                )
                || realHand == null
                || c == null
                || c.refs.mainRenderer == null
            )
            {
                fails.Add($"ghost hand gone ({when})");
                return;
            }
            float worstPos = 0f,
                worstRot = 0f,
                worstRel = 0f;
            for (int i = 0; i < real.Length; i++)
            {
                if (real[i] == null || mirror[i] == null)
                {
                    fails.Add($"a finger joint or its copy destroyed ({when})");
                    return;
                }
                worstPos = Mathf.Max(
                    worstPos,
                    Vector3.Distance(mirror[i].localPosition, real[i].localPosition)
                );
                worstRot = Mathf.Max(
                    worstRot,
                    Quaternion.Angle(mirror[i].localRotation, real[i].localRotation)
                );
                // The ghost joint carried into the real hand's frame, in metres at the real hand's size.
                var carried = realHand.TransformPoint(
                    root.InverseTransformPoint(mirror[i].position)
                );
                worstRel = Mathf.Max(worstRel, Vector3.Distance(carried, real[i].position));
            }
            var bodyBones = DrawnHands.Bones(c.refs.mainRenderer);
            var ghostBones = ghostSkin.bones;
            int under = 0,
                misplaced = 0;
            for (int j = 0; j < bodyBones.Length; j++)
            {
                var b = bodyBones[j];
                if (b == null || (b != realHand && !b.IsChildOf(realHand)))
                {
                    // Any other bone must sit on the collapse transform, or it draws body triangles at the hand.
                    if (
                        j < ghostBones.Length
                        && (ghostBones[j] == root || Array.IndexOf(mirror, ghostBones[j]) >= 0)
                    )
                        misplaced++;
                    continue;
                }
                int k = Array.IndexOf(real, b);
                var expect =
                    b == realHand ? root
                    : k >= 0 ? mirror[k]
                    : null;
                if (b != realHand)
                    under++;
                if (j >= ghostBones.Length || expect == null || ghostBones[j] != expect)
                    misplaced++;
            }
            notes.Add(
                F(
                    $"{when}: {real.Length} joints, {under} skinned under the hand, {misplaced} slots off, worst copy {worstPos * 1000f:0.0} mm {worstRot:0.0} deg, worst hand-relative {worstRel * 1000f:0.0} mm"
                )
            );
            if (real.Length < 9)
                fails.Add($"only {real.Length} finger joints copied ({when})");
            if (misplaced > 0 || ghostBones.Length != bodyBones.Length)
                fails.Add(
                    $"{misplaced} bone slots off (hand joints not on their copy, or body bones on the hand) ({when})"
                );
            if (worstPos > 0.001f || worstRot > 1f || worstRel > 0.001f)
                fails.Add($"a ghost finger joint off its real joint ({when})");
        }
    }

    IEnumerator ItemStep(string id, string fragment, float timeout, Func<Item, IEnumerator> body)
    {
        // A filtered run skips the wrapper's setup and teardown too, not only the step.
        if (Filtered(id))
            yield break;
        var item = FindItem(SandboxActions.Items, fragment);
        if (item == null)
        {
            // The item database is the offline fixture: a named item gone from it (a game update renamed or cut it)
            // fails the step instead of skipping it unseen.
            yield return HandStep(id, 5f, MissingItem(fragment));
            yield break;
        }
        // The scripted setup's budget plus the item's own use time.
        yield return HandStep(
            id,
            timeout + GameTiming.Budget(GameTiming.UseSeconds(item)),
            body(item)
        );
    }

    IEnumerator MissingItem(string fragment)
    {
        Fail($"no item matching '{fragment}' in the item database");
        yield break;
    }

    /// <summary>Farthest the bugle's mouthpiece may be from the mouth when the toot starts: HeldGestures' mouth exit
    /// radius (0.22 m) plus the scripted approach's last frame.</summary>
    const float BugleMouthExit = 0.25f;

    /// <summary>vr.400: vr.21 with the view turned 90 degrees off the home heading, so tracking and world axes
    /// differ: the scripted approach must steer the mouthpiece to the mouth at any rig turn (#62).</summary>
    IEnumerator BugleTurnedStep(Item prefab)
    {
        VRRig.Instance.RotateYaw(90f);
        yield return Wait(0.5f);
        yield return BugleStep(prefab);
    }

    /// <summary>vr.21: the bugle's mouthpiece (<see cref="HeldGestures.BuglePoint"/>) brought to the mouth, tilted 30
    /// degrees up, starts the toot
    /// (<c>BugleSFX.hold</c>, BugleSFX.cs:76) with the bell's pitch (<c>currentPitch</c>, BugleSFX.cs:74);
    /// moving away ends it.</summary>
    IEnumerator BugleStep(Item prefab)
    {
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        var item = HeldItem();
        var sfx = item.GetComponent<BugleSFX>();
        if (sfx == null)
        {
            Fail(item.name + " has no BugleSFX");
            yield break;
        }
        var rig = VRRig.Instance;
        bool left = LocalHold.ItemInLeftHand;
        yield return GripTo(left, 1f, 0.1f);
        HeadFrame(out _, out var forward, out _);
        var tilt = HandLook(
            Quaternion.AngleAxis(-30f, Vector3.Cross(Vector3.up, forward)) * forward,
            Vector3.up
        );
        float end = Now + 5f;
        while (!sfx.hold && Now < end)
        {
            // Steer the hand so the mouthpiece, not the hand, comes to the mouth. MouthGoal takes the world lead into
            // tracking space: added as is, it was off by the rig's turn (#62: 0.22-0.43 m off with the view turned).
            var mouthpiece = HeldGestures.BuglePoint;
            ApproachHand(
                left,
                mouthpiece != Vector3.zero ? MouthGoal(left, mouthpiece) : MouthGoal()
            );
            Script(left).Rotation = tilt;
            yield return null;
        }
        bool started = sfx.hold;
        // Where the toot began: a bugle that toots anywhere would also pass the loop above on its first frame.
        float gap = Vector3.Distance(
            MouthGesture
                .MouthPoint(
                    rig.Head.position.N(),
                    rig.Head.rotation.N(),
                    MouthGesture.DefaultOffset
                )
                .U(),
            HeldGestures.BuglePoint
        );
        float pitch = sfx.currentPitch;
        var aim = rig.Aim(left);
        float expected = aim != null ? (Vector3.Dot(aim.forward, Vector3.up) + 1f) / 2f : -1f;
        if (started)
            yield return Shot("vr-21-bugle");
        HeadFrame(out var head, out var fwd, out var right);
        yield return MoveTrack(
            left,
            head + (left ? -right : right) * 0.25f + Vector3.down * 0.35f + fwd * 0.4f,
            0.4f
        );
        yield return WaitFor(() => !sfx.hold, 2f);
        var note =
            $"{item.name}: toot {started} with the mouthpiece {gap:0.00} m from the mouth, pitch {pitch:0.00} (bell {expected:0.00}), stopped {!sfx.hold}";
        if (!started)
            Fail("no toot at the mouth: " + note);
        else if (gap > BugleMouthExit)
            Fail("the toot started away from the mouth: " + note);
        else if (Mathf.Abs(pitch - expected) > 0.1f)
            Fail("pitch not from the bell: " + note);
        else if (sfx.hold)
            Fail("toot did not stop: " + note);
        else
            stepNote = note;
    }

    /// <summary>vr.22: a healing item pressed to the chest holds its primary use (<c>Item.castProgress</c>,
    /// Item.cs:344) until the cast finishes (<c>lastFinishedCast</c>, Item.cs:272) or the item is used up.</summary>
    IEnumerator BandageStep(Item prefab) => Bandage(prefab, false);

    /// <summary>vr.22b: the same use from the other route HeldGestures takes (HeldGestures.cs:182-196), the item
    /// pressed to the free arm's forearm held out in front, well clear of the chest: the torso stays farther than
    /// the press's exit distance, so only the forearm can have made the contact.</summary>
    IEnumerator ForearmBandageStep(Item prefab) => Bandage(prefab, true);

    /// <summary>HeldGestures' torso radius (HeldGestures.cs:41, private); a hand farther than <see cref="BandageChestExit"/>
    /// from that torso is no chest press.</summary>
    const float BandageTorsoRadius = 0.22f;

    /// <summary>The chest press's exit distance (HeldGestures' Body dwell, HeldGestures.cs:33-38; it starts only at
    /// 0).</summary>
    const float BandageChestExit = 0.05f;

    IEnumerator Bandage(Item prefab, bool forearm)
    {
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        yield return BandageHeld(
            prefab,
            forearm,
            forearm ? "vr-22b-bandage-forearm" : "vr-22-bandage",
            hintsOffFirst: !forearm
        );
    }

    /// <summary>With <c>UI.ActionHints</c> off (put back after) the item rested at <paramref name="chest"/> starts its use
    /// as ever, and the holding hand's coaching plate never shows. The hand then goes out until the cast is called off.
    /// The held item's own plate is another setting's and is not judged.</summary>
    IEnumerator PressWithHintsOff(Item item, bool left, Vector3 chest, Vector3 forward)
    {
        var hints = AffordanceFeature.ActionHints;
        if (hints == null)
            yield break;
        bool was = hints.Value;
        string shown = null;
        bool started = false;
        try
        {
            hints.Value = false;
            var press = MoveTrack(left, chest, 0.6f);
            bool moving = true;
            for (float end = Now + 2.6f; Now < end && !started; )
            {
                moving = moving && press.MoveNext();
                yield return null;
                if (CoachPlate(left, out var plate))
                    shown = plate.Text;
                started = item != null && item.castProgress > 0f;
            }
            yield return MoveTrack(left, chest + forward * 0.4f, 0.3f);
            yield return WaitFor(() => item == null || item.castProgress <= 0f, 1f);
        }
        finally
        {
            hints.Value = was;
        }
        if (shown != null)
            Fail($"UI.ActionHints off, yet a plate reads '{shown.Replace('\n', '/')}'");
        else if (!started)
            Fail("UI.ActionHints off, and the item at rest on the chest started no use");
        else if (item == null || item.castProgress > 0f)
            Fail("setup: the use did not end with the hand 0.4 m out");
    }

    /// <summary>The <paramref name="left"/> hand's coaching plate or notice while it is drawn.</summary>
    static bool CoachPlate(bool left, out HintView view) =>
        HintPlates.TryView(left ? HintSlot.CoachLeft : HintSlot.CoachRight, out view);

    /// <summary>The body of vr.22 for the item already in hand: while it rests before the cast, a plate over it says to hold
    /// still. <paramref name="hintsOffFirst"/>: <see cref="PressWithHintsOff"/> before that.</summary>
    IEnumerator BandageHeld(Item prefab, bool forearm, string shotName, bool hintsOffFirst = false)
    {
        var c = Character.localCharacter;
        // It may be the held item itself, which the use takes away.
        string what = prefab.name;
        var item = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        yield return GripTo(left, 1f, 0.1f);
        float finishedBefore = item.lastFinishedCast;
        float consumedBefore = c.data.lastConsumedItem;
        // Room for the status the item lowers (Bandages: Injury -0.3 on cast finished); AddStatus lifts god mode.
        bool measured = StatusEffect(item, out var status, out float change) && change < 0f;
        if (measured)
            SandboxActions.AddStatus(status, Mathf.Min(0.5f, -change));
        var afflictions = c.refs.afflictions;
        float statusBefore = measured ? afflictions.GetCurrentStatus(status) : 0f;
        HeadFrame(out var head, out var forward, out var right);
        var chest = head + Vector3.down * 0.45f + forward * 0.08f + (left ? -right : right) * 0.05f;
        if (forearm)
        {
            // The free hand out in front pointing ahead, its forearm 0.05-0.3 m behind the grip
            // (BodyZones.ForearmStart/End); the item goes to the forearm's middle.
            var arm = head + forward * 0.6f + Vector3.down * 0.35f;
            yield return MoveTrack(!left, arm, 0.4f);
            Script(!left).Rotation = HandLook(forward, Vector3.up);
            chest = arm - forward * 0.17f;
        }
        if (hintsOffFirst)
        {
            yield return PressWithHintsOff(item, left, chest, forward);
            if (!stepOk)
                yield break;
        }
        string asked = HeldGestures.Coaching(
            LocalizedText.GetText(item.UIData.mainInteractPrompt),
            HintText.HoldStill
        );
        bool told = !Affordance.Hints;
        yield return MoveTrack(left, chest, 0.6f);
        var rig = VRRig.Instance;
        float nearestTorso = float.MaxValue;
        float progress = 0f;
        float useTime = GameTiming.UseSeconds(item);
        float rested = Now;
        float startedAfter = float.NaN;
        // The drift runs beside the cast, one step per frame (#324).
        var drift =
            !forearm && useTime >= DriftMinUse ? DriftInThePress(left, chest, forward) : null;
        bool drifting = false;
        string stopped = null;
        float end = Now + GameTiming.Budget(useTime, 2f);
        bool used = false;
        bool shot = false;
        while (Now < end)
        {
            // Used means the cast finished or the item was consumed; a drop also leaves the hand and is no use.
            if (
                item == null
                || item.lastFinishedCast > finishedBefore
                || c.data.lastConsumedItem != consumedBefore
            )
            {
                used = true;
                break;
            }
            if (c.data.currentItem != item)
                break;
            if (float.IsNaN(startedAfter) && item.castProgress > 0f)
                startedAfter = Now - rested;
            told |=
                CoachPlate(left, out var plate)
                && plate.Text == asked
                && Vector3.Distance(plate.Anchor, item.transform.position) <= 0.1f;
            if (drifting && item.castProgress < progress - 0.02f)
                stopped ??= F($"the cast fell from {progress:0.00} to {item.castProgress:0.00}");
            progress = Mathf.Max(progress, item.castProgress);
            if (drift != null && progress > 0.02f)
                drifting = drift.MoveNext() || drifting;
            // The product's torso: its heading and its hang from the neck (HeldGestures.UpdateBody).
            var heading = BodyZones.FlatForward(rig.Head.forward.N(), rig.Head.up.N());
            nearestTorso = Mathf.Min(
                nearestTorso,
                BodyZones.TorsoDistance(
                    rig.Hand(left).position.N(),
                    BodyZones.LevelEyes(
                        rig.Head.position.N(),
                        rig.Head.rotation.N(),
                        heading,
                        HeadNeck.Offset
                    ),
                    heading,
                    BandageTorsoRadius
                )
            );
            if (!shot && progress > 0.3f)
            {
                // The hold ring sits above the acting hand, which is at the chest, under the view.
                shot = true;
                yield return ShotAt(shotName, VRRig.Instance.Hand(left).position);
                continue;
            }
            yield return null;
        }
        yield return Wait(0.5f);
        float statusAfter = measured ? afflictions.GetCurrentStatus(status) : 0f;
        var note =
            $"{what} on the {(forearm ? "forearm" : "chest")}: cast progress {progress:0.00} of {useTime:0.0} s, used {used}"
            + F($", begun {startedAfter:0.00} s after the hand stopped");
        if (drift != null)
        {
            FreeTurn(left);
            ReleaseHead();
            note += $"; {driftNote}";
        }
        if (forearm)
            note += F($", hand at least {nearestTorso:0.00} m from the torso");
        if (measured)
            note +=
                $", {status} {statusBefore:0.00} -> {statusAfter:0.00} (item changes it by {change:+0.00;-0.00})";
        if (stopped != null)
            Fail($"a 4 cm drift or a look down stopped the press ({stopped}): " + note);
        else if (!used)
            Fail($"no use on the {(forearm ? "forearm" : "chest")}: " + note);
        else if (!forearm && !(startedAfter <= SlowestPressStart))
            Fail(F($"the press took over {SlowestPressStart:0.0} s to begin: ") + note);
        else if (!told)
            Fail(
                $"no plate over the item said '{asked.Replace('\n', '/')}' before the use: " + note
            );
        else if (drift != null && driftVoid != null)
            Fail("setup: " + driftVoid + "; " + note);
        else if (forearm && nearestTorso <= BandageChestExit)
            Fail(
                "the hand came near enough the chest to press there, so the forearm route is unproven: "
                    + note
            );
        // Half the amount: statuses creep between the reads, and the start value caps a large change.
        else if (measured && statusBefore - statusAfter < Mathf.Min(-change, statusBefore) * 0.5f)
            Fail($"used but {status} did not fall: " + note);
        else
            stepNote = note;
    }

    /// <summary>vr.23: the free hand grips the held parasol, slides up to open it and down to close it, each through
    /// the parasol's own toggle (<c>Parasol.isOpen</c>, Parasol.cs:21, set by <c>ToggleOpenRPC</c>, Parasol.cs:56).</summary>
    IEnumerator ParasolStep(Item prefab)
    {
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        var item = HeldItem();
        var parasol = item.GetComponent<Parasol>();
        if (parasol == null)
        {
            Fail(item.name + " has no Parasol");
            yield break;
        }
        bool holdLeft = LocalHold.ItemInLeftHand;
        bool free = !holdLeft;
        yield return GripTo(holdLeft, 1f, 0.1f);
        bool before = parasol.isOpen;
        // Each stroke is one primary use of the parasol (Action_Parasol), so it takes the item's use time.
        float toggleTime = GameTiming.Budget(GameTiming.UseSeconds(item), 1f);
        var last = item.Center();
        yield return MoveTo(
            free,
            () =>
            {
                if (item != null)
                    last = item.Center();
                return last;
            },
            0.5f
        );
        yield return GripTo(free, 1f, 0.1f);
        var at = Script(free).Position;
        yield return MoveTrack(free, at + Vector3.up * 0.25f, 0.5f);
        yield return WaitFor(() => parasol.isOpen != before, toggleTime);
        bool toggled = parasol.isOpen != before;
        if (toggled)
            yield return Shot("vr-23-parasol");
        yield return MoveTrack(free, at - Vector3.up * 0.05f, 0.5f);
        yield return WaitFor(() => parasol.isOpen == before, toggleTime);
        bool back = parasol.isOpen == before;
        yield return GripTo(free, 0f, 0.1f);
        var note = $"{item.name}: open {before} -> push up {toggled} -> pull down back {back}";
        if (!toggled || !back)
            Fail("runner did not toggle: " + note);
        else
            stepNote = note;
    }

    /// <summary>vr.28: the hand holding an item with a trigger use (a bandage) points (grip closed, index off the
    /// trigger) at an Apple, then squeezes the trigger. That is the item's use (<c>Item.isUsingPrimary</c>), never a ping: a holding hand's
    /// squeeze fired interact.ping's old finger gun and swallowed the use (vr14, a held torch never lit).</summary>
    IEnumerator UsePointingStep(Item prefab)
    {
        var c = Character.localCharacter;
        var head = VRRig.Instance.Head;
        var spot = head.position + Flat(head.forward) * 0.8f + Vector3.down * 0.2f;
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        if (apple == null)
            apple = prefab;
        if (!SandboxActions.SpawnItemAt(apple, spot) || SandboxActions.LastSpawned == null)
        {
            Fail(SandboxActions.LastMessage);
            yield break;
        }
        spawned.Add(SandboxActions.LastSpawned);
        var target = SandboxActions.LastSpawned.GetComponent<Item>();
        if (target != null && target.rig != null)
            target.rig.isKinematic = true;
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        var item = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        yield return GripTo(left, 1f, 0.1f);
        // Point the holding hand at the other Apple: index straight, off the trigger.
        HeadFrame(out var eye, out var forward, out var right);
        SetHand(
            left,
            eye + (left ? -right : right) * 0.15f + Vector3.down * 0.25f + forward * 0.3f
        );
        Script(left).TriggerTouch = false;
        float end = Now + 0.4f;
        while (Now < end)
        {
            if (target != null)
                Script(left).Rotation = HandLook(
                    VRRig.Instance.Origin.InverseTransformDirection(
                        target.Center() - VRRig.Instance.Hand(left).position
                    ),
                    Vector3.up
                );
            yield return null;
        }
        var interaction = Interaction.instance;
        bool hovered =
            interaction != null
            && target != null
            && ReferenceEquals(interaction.currentHovered, target);
        int pings = 0;
        bool used = false;
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        end = Now + 0.8f;
        while (Now < end && !used)
        {
            if (c.input.pingWasPressed)
                pings++;
            used = item == null || item.isUsingPrimary || item.castProgress > 0f;
            yield return null;
        }
        Script(left).Trigger = 0f;
        yield return Wait(0.3f);
        var note =
            $"{prefab.name} in hand, pointed at {(hovered ? "the hovered" : "an unhovered")} Apple: used {used}, pings {pings}";
        if (pings > 0)
            Fail("the holding hand's trigger pinged: " + note);
        else if (!used)
            Fail("the holding hand's trigger did not use the item: " + note);
        else
            stepNote = note;
    }

    // ---------------------------------------------------------------- level props

    bool warpedForProp;

    /// <summary>Teardown after a prop step's <see cref="HandStep"/>, outside its guarded run, so a pass, fail, throw
    /// or timeout all end with the player back at spawn.</summary>
    IEnumerator WarpBack()
    {
        if (!warpedForProp)
            yield break;
        warpedForProp = false;
        WarpToSpawn(Character.localCharacter);
        yield return Wait(2f);
    }

    static T Nearest<T>(Vector3 from, Func<T, bool> ok)
        where T : Component
    {
        T best = null;
        float bestSq = float.MaxValue;
        foreach (var it in UnityEngine.Object.FindObjectsByType<T>(FindObjectsSortMode.None))
        {
            if (it == null || !ok(it))
                continue;
            float d = (it.transform.position - from).sqrMagnitude;
            if (d < bestSq)
            {
                bestSq = d;
                best = it;
            }
        }
        return best;
    }

    /// <summary>Warps onto the ground <paramref name="distance"/> from <paramref name="target"/>, on the side the
    /// player came from, and turns the rig to face it (<c>Character.WarpPlayerRPC</c>, Character.cs:1867).</summary>
    IEnumerator WarpFacing(Vector3 target, float distance)
    {
        var c = Character.localCharacter;
        yield return WarpTo(target + Flat(c.Center - target) * distance);
        yield return TurnToward(target, "warp facing");
    }

    static IEnumerator TurnToward(Vector3 target, string what) =>
        TurnRigAndSettle(
            Vector3.SignedAngle(
                Flat(VRRig.Instance.Head.forward),
                Flat(target - Character.localCharacter.Center),
                Vector3.up
            ),
            what
        );

    /// <summary>Turns the rig by <paramref name="degrees"/> and waits for the stance walk to step the body under the
    /// view (#52, #69); logs a timeout as <paramref name="what"/>.</summary>
    static IEnumerator TurnRigAndSettle(float degrees, string what)
    {
        VRRig.Instance.RotateYaw(degrees);
        yield return Wait(0.6f);
        // The turn leaves the body off the view until the stance walk steps under it after its delay (#52); a step
        // that measured the hold then, mid-walk, read a lead off by the turn's offset (#69: vr.83c, 0.26-0.40 m).
        yield return WaitFor(() => !RigDriver.StanceWalking && !LocomotionInput.StanceOwed, 5f);
        if (RigDriver.StanceWalking || LocomotionInput.StanceOwed)
            LogStanceTimeout(what);
    }

    /// <summary>Warps onto the ground under <paramref name="stand"/> and waits for the body to settle. Sets
    /// <see cref="warpedForProp"/>, so the step's <see cref="WarpBack"/> returns to spawn.</summary>
    IEnumerator WarpTo(Vector3 stand)
    {
        var c = Character.localCharacter;
        string on = "no ground hit";
        if (Terrain(stand + Vector3.up * 3f, Vector3.down, 8f, out var ground))
        {
            stand = ground.point + Vector3.up * 0.1f;
            on = "on " + ground.collider.name;
        }
        warpedForProp = true;
        // The warp moves the body's centre, not its feet: a centre at the feet sinks and pops up off the spot (run 10,
        // vr.82b: onto a ledge 1 m over the case beside it).
        SandboxActions.Warp(c, CentreOver(c, stand));
        yield return Wait(0.5f);
        yield return WaitFor(() => !c.warping, 3f);
        yield return Wait(1.5f);
        Plugin.Log.LogDebug(
            $"[selftest] warp to {stand} ({on}): body settled {FlatDistance(c.Center, stand):0.00} m away"
        );
    }

    /// <summary>Farthest the scripted hand may lead the item point it carries. The held item hangs off the ragdoll
    /// arm (0.6 m reach), so past that the item has stopped and the hand would chase it forever (4 m out in vr9).</summary>
    const float MaxCarryLead = 0.8f;

    /// <summary>Seconds without the item point getting closer to the goal that count as a stall.</summary>
    const float CarryStallSeconds = 0.4f;

    float carryBest;

    /// <summary>The last carry's closest approach, for a note; carryBest keeps its start value if none ran.</summary>
    string CarryNote =>
        carryBest < float.MaxValue
            ? F($"closest {carryBest:0.00} m to the carry goal")
            : "no carry on the last leg";

    float carryBestAt;
    Vector3 carryLead;

    /// <summary>Starts a <see cref="CarryToward"/> run.</summary>
    void BeginCarry()
    {
        carryBest = float.MaxValue;
        carryBestAt = Now;
        carryLead = Vector3.zero;
    }

    /// <summary>Moves the scripted hand toward the point where <paramref name="part"/> (an item point the hand
    /// carries) reaches <paramref name="goal"/>; one frame of a 1.5 m/s approach. Once the item stops getting closer
    /// (out of reach or blocked) the hand goes back to where it held the item then and stays, as a player stops
    /// pushing; a hand that kept pushing shoved the body back from the fire (vr11, 0.95 to 1.12 m).</summary>
    void CarryToward(bool left, Vector3 part, Vector3 goal, float stall = CarryStallSeconds)
    {
        var rig = VRRig.Instance;
        var hand = rig.Hand(left).position;
        float d = Vector3.Distance(part, goal);
        if (d < carryBest - 0.01f)
        {
            carryBest = d;
            carryBestAt = Now;
            carryLead = hand - part;
        }
        else if (Now - carryBestAt > stall)
        {
            // Once: re-placing it relative to a sagging item every frame would walk the hand down.
            if (carryLead != Vector3.zero)
                SetHand(left, rig.Origin.InverseTransformPoint(part + carryLead));
            carryLead = Vector3.zero;
            return;
        }
        if ((hand - part).sqrMagnitude > MaxCarryLead * MaxCarryLead)
            return;
        var target = goal + (hand - part);
        SetHand(
            left,
            rig.Origin.InverseTransformPoint(
                Vector3.MoveTowards(hand, target, 1.5f * Time.unscaledDeltaTime)
            )
        );
    }

    /// <summary>One frame of steering a carried item point that drifted out of its zone back toward
    /// <paramref name="goal"/>, at 1.5 m/s and only while the hand leads the item by at most
    /// <see cref="MaxCarryLead"/>. Unlike <see cref="CarryToward"/> it never jumps the hand to a remembered lead: that
    /// stall reset re-armed on every swing of the torch and left it 1.25 m out, behind the body (vr25, light hold
    /// 0.38 of 2 s).</summary>
    void SteerBack(bool left, Vector3 part, Vector3 goal)
    {
        var rig = VRRig.Instance;
        var hand = rig.Hand(left).position;
        if ((hand - part).sqrMagnitude > MaxCarryLead * MaxCarryLead)
            return;
        SetHand(
            left,
            rig.Origin.InverseTransformPoint(
                Vector3.MoveTowards(hand, goal + (hand - part), 1.5f * Time.unscaledDeltaTime)
            )
        );
    }

    /// <summary>vr.24: a grip on the top of the nearest closed suitcase holds the open timer at the lid
    /// (<c>Interaction.constantInteractableProgress</c>, Interaction.cs:57) while the hand stays still, and lifting
    /// it opens the case (<c>Luggage.IsOpen</c>, Luggage.cs:37). The still hand is told to lift, the rising one is not.
    /// The nearest closed case anywhere in the active
    /// segment: the daily map puts them anywhere, and the warp reaches any of them.</summary>
    IEnumerator LiftLidStep()
    {
        var c = Character.localCharacter;
        var lug = Nearest<Luggage>(c.Center, l => !l.IsOpen && l is not RespawnChest);
        if (lug == null)
        {
            stepSkip = "no closed suitcase in the active segment";
            yield break;
        }
        if (!Setting("Interaction", "LiftLidToOpen", true))
        {
            stepSkip = "Interaction.LiftLidToOpen is off";
            yield break;
        }
        yield return WarpFacing(lug.Center(), 0.8f);
        yield return LiftLid(lug);
    }

    /// <summary>The body of vr.24 once the character stands at <paramref name="lug"/>.</summary>
    IEnumerator LiftLid(Luggage lug)
    {
        var top = LidPoint(lug);
        bool left = VRInput.LeftHanded;
        yield return MoveTo(left, () => top, 0.5f);
        yield return GripTo(left, 1f, 0.1f);
        var interaction = Interaction.instance;
        if (interaction == null)
        {
            Fail("no Interaction instance");
            yield break;
        }
        yield return WaitFor(() => ReferenceEquals(interaction.currentHeldInteractible, lug), 2f);
        if (!ReferenceEquals(interaction.currentHeldInteractible, lug))
        {
            var hand = VRRig.Instance.Hand(left).position;
            Fail(
                $"grip did not hold the suitcase: grip {PhysicalInteraction.HandAction(left)} on "
                    + $"{Label(PhysicalInteraction.HandTarget(left))}, hand {Gap(hand, lug):0.00} m from "
                    + $"{lug.name} (lid point {top - lug.Center()} from its centre), hovered "
                    + $"{Label(interaction.currentHovered)}, held {Label(interaction.currentHeldInteractible)}"
            );
            yield break;
        }
        // The lid's own open time (timeToOpen, Luggage.cs:214). Still long enough that a timer running without the
        // lift would pass the 0.15 progress limit below twice over.
        float openTime = GameTiming.InteractSeconds(lug, Character.localCharacter);
        bool hints = Affordance.Hints;
        bool told = false;
        yield return Sampled(
            Wait(Mathf.Max(1f, 0.3f * openTime)),
            () => told |= LiftPlate(left, out _)
        );
        float still = interaction.constantInteractableProgress;
        yield return Shot("vr-24-lift-lid");
        var at = Script(left).Position;
        float rate = LidGesture.LiftHeight * 1.4f / Mathf.Max(0.5f, openTime);
        float end = Now + GameTiming.Budget(openTime, 1f);
        float lifted = 0f;
        float risen = float.PositiveInfinity;
        int late = 0;
        while (!lug.IsOpen && Now < end)
        {
            lifted = Mathf.Min(
                LidGesture.LiftHeight + 0.1f,
                lifted + rate * Time.unscaledDeltaTime
            );
            SetHand(left, at + Vector3.up * lifted);
            if (lifted >= LidCoach.EndRise && float.IsInfinity(risen))
                risen = Now;
            yield return null;
            if (Now - risen > PlateFadeOut && LiftPlate(left, out _))
                late++;
        }
        yield return GripTo(left, 0f, 0.1f);
        var note =
            $"{lug.name}: timeToOpen {openTime:0.0} s, progress with the hand still {still:0.00}, lifted {lifted:0.00} m, open {lug.IsOpen}, told to lift {told}";
        if (still > 0.15f)
            Fail("timer ran without a lift: " + note);
        else if (hints && !told)
            Fail("no \"Lift\" on the lid while the hand held it still: " + note);
        else if (late > 0)
            Fail($"\"Lift\" still showed on {late} frames of the lift: " + note);
        else if (!lug.IsOpen)
            Fail("lifting did not open it: " + note);
        else
            stepNote = note;
    }

    /// <summary>A plate nobody asks for any more is gone by then: its 0.15 s fade and a few frames.</summary>
    const float PlateFadeOut = 0.3f;

    /// <summary>"Lift" is drawn at the <paramref name="left"/> hand (<see cref="LidGesture.Coaching"/>).</summary>
    static bool LiftPlate(bool left, out HintView view) =>
        CoachPlate(left, out view) && view.Text == HintText.Lift;

    /// <summary>The lid surface straight above the suitcase's centre (<c>Luggage.Center</c>, its renderers,
    /// Luggage.cs:147), just under it, from the case's own solid colliders. The bounds of all its colliders put the
    /// hand 0.1 m above the eye and 1.27 m out in vr9 (a trigger or extra collider widens them), out of grab reach.</summary>
    static Vector3 LidPoint(Luggage lug)
    {
        var center = lug.Center();
        var down = new Ray(center + Vector3.up * 2f, Vector3.down);
        float best = float.MaxValue;
        foreach (var col in lug.GetComponentsInChildren<Collider>())
        {
            if (!col.isTrigger && col.Raycast(down, out var hit, 2f) && hit.distance < best)
                best = hit.distance;
        }
        return best < float.MaxValue
            ? down.GetPoint(best) + Vector3.down * 0.03f
            : center + Vector3.up * 0.1f;
    }

    /// <summary>Distance from <paramref name="point"/> to the nearest solid collider of <paramref name="lug"/>.</summary>
    static float Gap(Vector3 point, Luggage lug)
    {
        float best = float.MaxValue;
        foreach (var col in lug.GetComponentsInChildren<Collider>())
        {
            // A concave mesh has no closest-point query (ClosestPoint returns the point itself, a false 0 m in run 75):
            // its bounds stand in.
            if (!col.isTrigger)
                best = Mathf.Min(
                    best,
                    Vector3.Distance(
                        col is MeshCollider { convex: false }
                            ? col.bounds.ClosestPoint(point)
                            : col.ClosestPoint(point),
                        point
                    )
                );
        }
        return best;
    }

    static string Label(IInteractible it) =>
        it is Component comp && comp != null ? comp.name
        : it == null ? "nothing"
        : it.GetType().Name;

    /// <summary>
    /// vr.26b: a torch by an unlit campfire is told what it does there only while it comes closer (Core
    /// <see cref="ApproachHint"/>). Brought in unlit, a plate on the fire says to light it first; lit there and rested 0.25 m
    /// from the fire's light zone for 3 s, no plate and nothing red; brought closer, the plate says to hold the flame to it;
    /// taken away, it goes. The flame never enters the zone, so the fire stays unlit.
    /// </summary>
    IEnumerator TorchApproachStep(Item torchPrefab)
    {
        if (!Affordance.Hints || !Setting("Interaction", "LightWithFlame", true))
        {
            stepSkip = "UI.ActionHints or Interaction.LightWithFlame is off";
            yield break;
        }
        var fire = UnlitCampfire(_ => true, out var was);
        if (fire == null)
        {
            stepSkip = "no campfire loaded";
            yield break;
        }
        try
        {
            yield return TorchApproach(torchPrefab, fire);
            if (stepOk && fire.state != Campfire.FireState.Off)
                Fail($"{fire.name} changed to {fire.state}");
        }
        finally
        {
            RestoreFire(fire, was);
        }
    }

    IEnumerator TorchApproach(Item torchPrefab, Campfire fire)
    {
        var c = Character.localCharacter;
        var fireBase = ItemGestures.FireBase(fire);
        // Room between the body and the zone for a torch that rests outside it.
        yield return ApproachFire(fireBase, 1.5f);
        yield return GiveAndHold(torchPrefab);
        if (!stepOk)
            yield break;
        var torch = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        yield return GripForUse(left);
        if (HandLights.IsLit(torch))
        {
            Fail($"setup: {torch.name} was handed over lit");
            yield break;
        }
        var flame = FireGestures.FlamePoint(torch);
        if (flame == null)
            flame = torch.transform;
        var outward = Flat(c.Center - fireBase);
        Vector3 Outside(float metres) =>
            fireBase + outward * (FireGestures.CampfireLightRadius + metres) + Vector3.up * 0.4f;
        float Zone() => FireGestures.LightZoneDistance(fire, flame.position);
        yield return StoopOver(Outside(0.15f), 0.6f);
        LookAtPoint(fire.Center());
        var notes = new List<string>();
        string action = fire.GetInteractionText();

        // The flame carried evenly to that far outside the zone, for as long as the plate is not up at full strength.
        IEnumerator Bring(float metres, string want)
        {
            var from = flame.position;
            string text = null;
            bool told = false;
            for (float start = Now; Now - start < 2f && !told; )
            {
                SteerBack(
                    left,
                    flame.position,
                    Vector3.Lerp(from, Outside(metres), (Now - start) / 1.2f)
                );
                HoldInReach(left);
                yield return null;
                if (!CoachPlate(left, out var plate))
                    continue;
                text = plate.Text;
                told =
                    text == want
                    && plate.Alpha > 0.5f
                    && Vector3.Distance(plate.Anchor, fire.Center()) <= 0.1f;
            }
            string seen = F(
                $"flame brought to {Zone():0.00} m from the zone: '{text?.Replace('\n', '/') ?? "no plate"}'"
            );
            notes.Add(seen);
            if (!told)
                Fail($"{seen}, not '{want.Replace('\n', '/')}' on the fire; {ReachNote()}");
        }

        IEnumerator Take(float metres)
        {
            var from = flame.position;
            for (float start = Now; Now - start < 1f; )
            {
                SteerBack(
                    left,
                    flame.position,
                    Vector3.Lerp(from, Outside(metres), (Now - start) / 0.7f)
                );
                HoldInReach(left);
                yield return null;
            }
        }

        yield return Take(0.45f);
        yield return Bring(0.15f, HeldGestures.Coaching(action, HintText.LightFirst));
        if (!stepOk)
            yield break;
        yield return Take(0.25f);
        Script(left).Trigger = 1f;
        yield return WaitFor(
            () => HandLights.IsLit(torch),
            GameTiming.Budget(GameTiming.UseSeconds(torch))
        );
        Script(left).Trigger = 0f;
        yield return Wait(0.5f);
        if (!HandLights.IsLit(torch))
        {
            Fail($"setup: {torch.name} did not light on its use");
            yield break;
        }
        yield return WaitFor(() => !CoachPlate(left, out _), ApproachHint.StaySeconds + 0.3f);
        float nearest = Zone(),
            farthest = nearest;
        string shown = null;
        for (float end = Now + 3f; Now < end; )
        {
            yield return null;
            nearest = Mathf.Min(nearest, Zone());
            farthest = Mathf.Max(farthest, Zone());
            if (CoachPlate(left, out var plate))
                shown ??= $"plate '{plate.Text.Replace('\n', '/')}'";
            else if (RefusalUp())
                shown ??= "a red plate";
            else if (
                AffordanceRuntime.HoverDrawn(left, out var reason)
                && reason != DenyReason.Coach
            )
                shown ??= $"a red {reason} ring";
        }
        string rest = F($"lit, at rest {nearest:0.00}-{farthest:0.00} m from the zone for 3 s");
        notes.Add($"{rest}: {shown ?? "nothing"}");
        if (nearest < 0.15f || farthest > 0.39f || farthest - nearest >= ApproachHint.Step)
        {
            Fail($"setup: the flame did not rest beside the fire: {notes[^1]}; {ReachNote()}");
            yield break;
        }
        if (shown != null)
        {
            Fail(notes[^1]);
            yield break;
        }
        yield return Bring(0.14f, HeldGestures.Coaching(action, HintText.HoldFlame));
        if (!stepOk)
            yield break;
        yield return Take(0.45f);
        yield return WaitFor(() => !CoachPlate(left, out _), PlateFadeOut);
        if (CoachPlate(left, out _))
            Fail(F($"the plate stays with the flame taken {Zone():0.00} m from the zone"));
        else
            stepNote = string.Join("; ", notes) + "; taken away, it went";
    }

    /// <summary>vr.26: a held torch, lit with its trigger, held to an unlit campfire runs the game's light hold on it
    /// (<c>Interaction.currentHeldInteractible</c>, Interaction.cs:121) for its <c>GetInteractTime</c> (Campfire.cs:441)
    /// until the fire is lit. <see cref="SelfTestCampfirePatch"/> lights it without the segment advance.</summary>
    IEnumerator LightStep(Item torchPrefab)
    {
        var c = Character.localCharacter;
        var fire = Nearest<Campfire>(c.Center, f => f.state == Campfire.FireState.Off);
        if (fire == null)
        {
            stepSkip = "no unlit campfire loaded";
            yield break;
        }
        if (!Setting("Interaction", "LightWithFlame", true))
        {
            stepSkip = "Interaction.LightWithFlame is off";
            yield break;
        }
        var fireBase = ItemGestures.FireBase(fire);
        yield return ApproachFire(fireBase);
        yield return GiveAndHold(torchPrefab);
        if (!stepOk)
            yield break;
        var torch = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        yield return GripForUse(left);
        // A torch is handed over unlit (a Lantern, FlareActive false; vr13): light it as a player does, with the
        // holding hand's trigger (its primary use, Lantern.cs:193).
        float lightUse = GameTiming.Budget(GameTiming.UseSeconds(torch));
        if (!HandLights.IsLit(torch))
        {
            Script(left).Trigger = 1f;
            yield return WaitFor(() => HandLights.IsLit(torch), lightUse);
            Script(left).Trigger = 0f;
            yield return Wait(0.3f);
        }
        if (!HandLights.IsLit(torch))
        {
            Fail($"{torch.name} did not light on its use (trigger held {lightUse:0.0} s)");
            yield break;
        }
        var flame = FireGestures.FlamePoint(torch);
        if (flame == null)
            flame = torch.transform;
        // The near side of the light zone (FireGestures: 0.6 m around the base, -0.1 to 0.6 m up), in arm's reach.
        var goal = fireBase + Flat(c.Center - fireBase) * 0.2f + Vector3.up * 0.2f;
        // Squat to the low zone as a player does, so the arm reaches it.
        yield return StoopOver(goal, 0.6f);
        var interaction = Interaction.instance;
        float progress = 0f;
        // The fire's own hold (GetInteractTime, Campfire.cs:441), after up to 3 s carrying the flame in.
        float holdTime = GameTiming.InteractSeconds(fire, c);
        float end = Now + GameTiming.Budget(holdTime, 3f);
        bool shot = false;
        string state = "";
        bool entered = false;
        int drifts = 0;
        float worst = 0f;
        bool wasOut = false;
        SelfTestCampfirePatch.Hold = true;
        BeginCarry();
        while (Now < end && !fire.Lit)
        {
            // Carry the flame in; from then on hold it there for the whole hold, steering back only on a drift.
            float zone = FireGestures.LightZoneDistance(fire, flame.position);
            entered |= zone <= 0f;
            if (!entered)
                CarryToward(left, flame.position, goal);
            else
            {
                bool outNow = zone > 0f;
                if (outNow && !wasOut)
                    drifts++;
                wasOut = outNow;
                worst = Mathf.Max(worst, zone);
                if (outNow)
                    SteerBack(left, flame.position, goal);
            }
            HoldInReach(left);
            state = FireTrace("vr.26", flame.position, fireBase, left);
            if (interaction != null && ReferenceEquals(interaction.currentHeldInteractible, fire))
                progress = Mathf.Max(progress, interaction.constantInteractableProgress);
            if (!shot && progress > 0.5f)
            {
                shot = true;
                // Between the flame and the fire base, backed off to frame torch, hand and logs.
                yield return ShotAt(
                    "vr-26-light",
                    Vector3.Lerp(flame.position, fireBase, 0.5f),
                    1.2f
                );
                continue;
            }
            yield return null;
        }
        SelfTestCampfirePatch.Hold = false;
        bool lit = fire.Lit;
        if (lit)
            yield return ShotAt("vr-26-lit", fireBase + Vector3.up * 0.3f, 1.5f);
        var note =
            $"{torch.name} at {fire.name}: light hold progress {progress:0.00} of {holdTime:0.0} s, fire {fire.state}; "
            + $"flame reached the light zone {entered}, drifted out {drifts} times (worst {worst:0.00} m out); {ReachNote()}; at the end {state}";
        if (progress <= 0f)
            Fail("flame did not start the light hold: " + note);
        else if (!lit)
            Fail("hold did not light the fire: " + note);
        else
            stepNote = note;
    }

    /// <summary>vr.25: a cookable item held in the heat column over a lit campfire cooks through the game's hold
    /// (<c>DataEntryKey.CookedAmount</c> +1, ItemCooking.cs:264), the player squatting and the hand within reach.
    /// vr.26 lights the fire with the flame gesture; when it failed, this lights the fire with
    /// <c>Campfire.LightWithoutReveal</c> (Campfire.cs:468: no segment advance) and names that shortcut in the note
    /// (vr.26 then fails on its own).</summary>
    IEnumerator CookStep(Item foodPrefab)
    {
        var c = Character.localCharacter;
        var fire = Nearest<Campfire>(c.Center, f => f.state != Campfire.FireState.Spent);
        if (fire == null)
        {
            stepSkip = "no campfire loaded";
            yield break;
        }
        if (!Setting("Interaction", "CookOverFire", true))
        {
            stepSkip = "Interaction.CookOverFire is off";
            yield break;
        }
        var fireBase = ItemGestures.FireBase(fire);
        yield return ApproachFire(fireBase);
        bool litHere = !fire.Lit;
        if (litHere)
        {
            fire.LightWithoutReveal();
            yield return Until(() => fire.Lit, 3f, "campfire did not light");
            if (!stepOk)
                yield break;
        }
        yield return GiveAndHold(foodPrefab);
        if (!stepOk)
            yield break;
        var food = HeldItem();
        if (food.cooking == null || !food.cooking.canBeCooked)
        {
            stepSkip = food.name + " cannot be cooked";
            yield break;
        }
        bool left = LocalHold.ItemInLeftHand;
        yield return GripTo(left, 1f, 0.1f);
        int before = Cooked(food);
        // The near side of the heat column (FireGestures: 0.6 m around the base, 0.2 to 1 m up), in arm's reach.
        var goal = fireBase + Flat(c.Center - fireBase) * 0.35f + Vector3.up * 0.55f;
        yield return StoopOver(goal, 0.6f);
        var interaction = Interaction.instance;
        float progress = 0f;
        bool shot = false;
        string state = "";
        // The fire's interact hold, cookTime (Campfire.cs:441), after up to 3 s carrying the food into the heat.
        float cookTime = GameTiming.InteractSeconds(fire, c);
        float end = Now + GameTiming.Budget(cookTime, 3f);
        BeginCarry();
        while (Now < end && food != null && Cooked(food) == before)
        {
            CarryToward(left, food.Center(), goal);
            HoldInReach(left);
            state = FireTrace("vr.25", food.Center(), fireBase, left);
            if (interaction != null && ReferenceEquals(interaction.currentHeldInteractible, fire))
                progress = Mathf.Max(progress, interaction.constantInteractableProgress);
            if (!shot && progress > 0.3f)
            {
                shot = true;
                yield return ShotAt("vr-25-cook", food.Center());
                continue;
            }
            yield return null;
        }
        int after = food != null ? Cooked(food) : before;
        var note =
            (
                litHere
                    ? "shortcut: the fire was lit by Campfire.LightWithoutReveal, as vr.26 left it unlit; "
                    : "fire lit by vr.26's flame; "
            )
            + $"{NameOf(food)} over {fire.name}: cook hold progress {progress:0.00} of {cookTime:0.0} s, cooked {before} -> {after}; {ReachNote()}; at the end {state}";
        if (after <= before)
            Fail("not cooked: " + note);
        // Cooked by the fire's own hold (Interaction.constantInteractableProgress on the campfire), not by any other
        // path: a cook that skipped the hold would pass on the count alone.
        else if (progress < 0.5f)
            Fail("cooked without the fire's cook hold running: " + note);
        else
            stepNote = note;

        static string NameOf(Item it) => it != null ? it.name : "item (gone)";
    }

    /// <summary>vr.25b: food already cooked twice (CookedAmount 2, so one more burns it: CookRisk, ItemCooking.cs:174-257)
    /// held over the fire lit by vr.25/26. The game's cook hold runs to half way with no PeakXR Danger feel on the
    /// food hand (the cook warning is cut by the cue audit: the game shows the cooking); the hand then pulls back out of
    /// the heat before the hold ends, so the food stays unburnt.</summary>
    IEnumerator CookDangerStep(Item foodPrefab)
    {
        var c = Character.localCharacter;
        var fire = Nearest<Campfire>(c.Center, f => f.Lit);
        if (fire == null || !Affordance.Enabled || !Setting("Interaction", "CookOverFire", true))
        {
            stepSkip =
                fire == null ? SelfTestReport.CouldNotSetUp("no lit campfire (vr.25/26 light it)")
                : !Affordance.Enabled ? "ui.affordance not installed"
                : "Interaction.CookOverFire is off";
            yield break;
        }
        var fireBase = ItemGestures.FireBase(fire);
        yield return ApproachFire(fireBase);
        yield return GiveAndHold(foodPrefab);
        if (!stepOk)
            yield break;
        var food = HeldItem();
        if (food.cooking == null || !food.cooking.canBeCooked)
        {
            stepSkip = food.name + " cannot be cooked";
            yield break;
        }
        bool left = LocalHold.ItemInLeftHand;
        yield return GripTo(left, 1f, 0.1f);
        food.GetData<IntItemData>(DataEntryKey.CookedAmount).Value = 2;
        var goal = fireBase + Flat(c.Center - fireBase) * 0.35f + Vector3.up * 0.55f;
        yield return StoopOver(goal, 0.6f);
        float cookTime = GameTiming.InteractSeconds(fire, c);
        float mark = CueMark();
        float end = Now + GameTiming.Budget(cookTime * 0.8f, 3f);
        var interaction = Interaction.instance;
        // Half the game's cook hold is where the old warning had long played; past that the food would burn.
        bool holding = false;
        float progress = 0f;
        BeginCarry();
        while (Now < end && food != null && Cooked(food) == 2 && progress < 0.5f)
        {
            CarryToward(left, food.Center(), goal);
            HoldInReach(left);
            yield return null;
            bool onFire =
                interaction != null && ReferenceEquals(interaction.currentHeldInteractible, fire);
            holding |= onFire;
            if (onFire)
                progress = Mathf.Max(progress, interaction.constantInteractableProgress);
        }
        var back = c.Center + Flat(c.Center - fireBase) * 0.3f + Vector3.up * 0.3f;
        yield return MoveTo(left, () => back, 0.3f);
        bool danger = CueLog.Capture.Felt(left, CueFeel.Danger, mark, out _);
        int after = food != null ? Cooked(food) : -1;
        var note = F(
            $"{foodPrefab.name} at cook level 2 over {fire.name}: game cook hold seen {holding} to {progress:0.00}; Danger felt {danger}; cooked after {after}; {ReachNote()}"
        );
        if (!holding)
            Fail("the game's cook hold never ran on the fire: " + note);
        else if (danger)
            Fail("a Danger feel came with the cook hold: " + note);
        else if (after != 2)
            Fail("the food burnt before the hand pulled back: " + note);
        else
            Note(note);
    }

    /// <summary>Frames <see cref="HoldInReach"/> held the hand back since the last <see cref="StoopOver"/>.</summary>
    int reachHeld;

    /// <summary>
    /// The fire steps' squat: the head lowers (which also crouches the character, as <see cref="ReachDown"/> does)
    /// until it is at most <see cref="StoopReach"/> over <paramref name="world"/>, leaving the hands where they are.
    /// Resets <see cref="reachHeld"/>. The step's teardown stands back up.
    /// </summary>
    IEnumerator StoopOver(Vector3 world, float seconds)
    {
        reachHeld = 0;
        var rig = VRRig.Instance;
        if (headDrop <= 0f)
            stoopFrom = VRInput.HeadPosition.y;
        float from = headDrop;
        float low = Mathf.Max(
            0f,
            stoopFrom - rig.Origin.InverseTransformPoint(world).y - StoopReach
        );
        float start = Now;
        while (true)
        {
            float t = (Now - start) / seconds;
            headDrop = Mathf.SmoothStep(from, low, t);
            if (t >= 1f)
                yield break;
            yield return null;
        }
    }

    /// <summary>Keeps the scripted hand within <see cref="MaxHandFromEye"/> of the eye: a carry that would stretch
    /// past a player's arm stops at it instead, so the step passes only from a reachable pose.</summary>
    void HoldInReach(bool left)
    {
        ref var s = ref Script(left);
        var off = s.Position - VRInput.HeadPosition;
        if (off.magnitude <= MaxHandFromEye)
            return;
        s.Position = VRInput.HeadPosition + off.normalized * MaxHandFromEye;
        reachHeld++;
    }

    string ReachNote() =>
        F(
            $"stooped {headDrop:0.00} m, hand held back at the {MaxHandFromEye:0.0} m reach for {reachHeld} frames"
        );

    /// <summary>How close the fire steps' body gets to the fire base. The item hangs off a 0.6 m ragdoll arm: from
    /// 1.1-1.2 m (vr9) or 1.8 m (vr10, warped to 0.95 m but ended there) it never reached the zone.</summary>
    const float FireStand = 0.95f;

    /// <summary>Warps a step back from the fire, faces it, and walks in (move stick at half tilt) until the body
    /// is <paramref name="stand"/> out (<see cref="FireStand"/> by default) or stops getting closer: logs, stones or a
    /// bench in the way stop it, as they stop a player. A warp straight to the stand can land on the fire's props and
    /// be pushed off.</summary>
    IEnumerator ApproachFire(Vector3 fireBase, float stand = FireStand)
    {
        yield return WarpFacing(fireBase, stand + 0.8f);
        var c = Character.localCharacter;
        bool hand = !VRInput.LeftHanded;
        float start = FlatDistance(c.Center, fireBase);
        float best = start;
        float bestAt = Now;
        float end = Now + 4f;
        Script(hand).Stick = new Vector2(0f, 0.5f);
        while (Now < end && best > stand && Now - bestAt < 0.5f)
        {
            yield return null;
            float d = FlatDistance(c.Center, fireBase);
            if (d < best - 0.02f)
            {
                best = d;
                bestAt = Now;
            }
        }
        Script(hand).Stick = Vector2.zero;
        yield return Wait(0.5f);
        Plugin.Log.LogDebug(
            $"[selftest.fire] warped {start:0.00} m out from the fire base, walked in to {FlatDistance(c.Center, fireBase):0.00} m"
        );
    }

    static float FlatDistance(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

    float nextFireTrace;
    string fireTraceText = "";

    /// <summary>A fire step's state: the item in hand, where its carried point is against the fire base, how far the
    /// scripted hand leads it, what it rests against, the body's distance, and the game's interact hold. Logged at
    /// Debug twice a second.</summary>
    string FireTrace(string id, Vector3 part, Vector3 fireBase, bool left)
    {
        if (Now < nextFireTrace)
            return fireTraceText;
        nextFireTrace = Now + 0.5f;
        var c = Character.localCharacter;
        var interaction = Interaction.instance;
        var held = c.data.currentItem;
        var off = part - fireBase;
        var hand = VRRig.Instance.Hand(left).position;
        float lead = Vector3.Distance(hand, part);
        // Arm's reach is about 0.6-0.75 m from the shoulder, some 0.8 m from the eye: past that the pose is no player's.
        float reach = Vector3.Distance(VRRig.Instance.Head.position, hand);
        var touching = new List<string>();
        foreach (
            var col in Physics.OverlapSphere(
                part,
                0.15f,
                HelperFunctions.AllPhysicalExceptCharacter,
                QueryTriggerInteraction.Ignore
            )
        )
        {
            if (held == null || col.GetComponentInParent<Item>() != held)
                touching.Add(col.name);
        }
        fireTraceText =
            $"in hand {(held != null ? held.name : "nothing")}, item point {new Vector2(off.x, off.z).magnitude:0.00} m "
            + $"out and {off.y:0.00} m up from the fire base, hand {lead:0.00} m ahead of it and {reach:0.00} m from the eye, near "
            + $"[{string.Join(", ", touching)}], body {FlatDistance(c.Center, fireBase):0.00} m out; interact "
            + $"{c.input.interactIsPressed}, hovered {Label(interaction != null ? interaction.currentHovered : null)}, "
            + $"interact hold on {Label(interaction != null ? interaction.currentHeldInteractible : null)}";
        Plugin.Log.LogDebug($"[selftest.fire] {id}: {fireTraceText}");
        return fireTraceText;
    }

    /// <summary>vr.27's away hand stands at least this far outside the flames (m): <c>FlameOnset</c> (0.3 m, no
    /// rumble) plus 0.15 m of room for the ragdoll hand's sway.</summary>
    const float WarmAwayGap = EnvironmentFeel.FlameOnset + 0.15f;

    static int Cooked(Item item) => item.GetData<IntItemData>(DataEntryKey.CookedAmount).Value;

    /// <summary>vr.27: a hand in a lit campfire's flames feels the fire rumble at full strength
    /// (<c>EnvironmentRumble.Level(Fire)</c>, fed by interact.items), while the other hand, held low at the body
    /// past <c>EnvironmentFeel.FlameOnset</c> from the flames, feels none; then the hands swap. Uses the campfire
    /// vr.25 lit; skips when none is lit. The away hand's place is set by its gap from the flames
    /// (<see cref="WarmAwayGap"/>), not by where the body stands against the head: placed from the head alone it sat
    /// 0.20-0.39 m out on the body-under-head branch against
    /// master's 0.45-0.48 m, where a 0.26 m gap rumbles as designed. An away hand the reach cap keeps near the flames
    /// is reported "not posed" and its quiet clause skipped.</summary>
    IEnumerator WarmStep()
    {
        var c = Character.localCharacter;
        var fire = Nearest<Campfire>(c.Center, f => f.Lit);
        if (fire == null)
        {
            stepSkip = "no lit campfire loaded";
            yield break;
        }
        if (!Setting("Interaction", "WarmHandsAtFire", true))
        {
            stepSkip = "Interaction.WarmHandsAtFire is off";
            yield break;
        }
        yield return ApproachFire(ItemGestures.FireBase(fire));
        var rig = VRRig.Instance;
        float headOff = FlatDistance(rig.Head.position, c.Center);
        float inLeft = 0f,
            outRight = 0f,
            inRight = 0f,
            outLeft = 0f;
        string far = null;
        var gaps = new string[2];
        // How far a world point is outside the measured flame surface (negative inside).
        static float FlameGapAt(Vector3 world) =>
            EnvironmentFeel.FlameGap(
                world.N(),
                FireGestures.FlameCentre.N(),
                FireGestures.FlameExtents.N()
            );
        float Gap(bool l) => FlameGapAt(rig.Hand(l).position);
        // Per away hand: placed clear of the flames, so its quiet clause applies.
        bool rightPosed = true,
            leftPosed = true;
        for (int pass = 0; pass < 2 && far == null; pass++)
        {
            bool left = pass == 0;
            // The flames as interact.items measures them (their particle bounds' centre), a world point: reached
            // stooping, as the flames sit low and ahead (a tracking-space move put the hand 362 m off).
            yield return ReachDown(left, () => FireGestures.FlameCentre, 0.5f);
            // The away hand low at the body, from the head as it stoops now; then out along the level line from the
            // flames until it is WarmAwayGap clear of them, within a player's reach. HeadFrame and MoveTrack are
            // tracking space; the flames are world.
            HeadFrame(out var head, out var forward, out var right);
            var away = head - forward * 0.1f + Vector3.down * 0.6f + (left ? right : -right) * 0.2f;
            var awayWorld = rig.Origin.TransformPoint(away);
            for (int i = 0; i < 10 && FlameGapAt(awayWorld) < WarmAwayGap; i++)
                awayWorld += Flat(awayWorld - FireGestures.FlameCentre) * 0.05f;
            away = rig.Origin.InverseTransformPoint(awayWorld);
            away = head + Vector3.ClampMagnitude(away - head, MaxHandFromEye);
            yield return MoveTrack(!left, away, 0.5f);
            far = OverReach(left);
            yield return Wait(0.8f);
            float hot = EnvironmentRumble.Level(EnvSource.Fire, left);
            float cold = EnvironmentRumble.Level(EnvSource.Fire, !left);
            float awayGap = Gap(!left);
            bool posed = awayGap >= EnvironmentFeel.FlameOnset + 0.05f;
            gaps[pass] = F(
                $"{(left ? "left" : "right")} in at {Gap(left):0.00} m, other at {awayGap:0.00} m{(posed ? "" : " (away hand not posed)")}"
            );
            if (left)
            {
                inLeft = hot;
                outRight = cold;
                rightPosed = posed;
                // On the flames with the hand in them: the stooped head looks level, over the fire.
                yield return ShotAt("vr-27-warm-hands", FireGestures.FlameCentre);
            }
            else
            {
                inRight = hot;
                outLeft = cold;
                leftPosed = posed;
            }
        }
        var size = FireGestures.FlameExtents * 2f;
        var note = F(
            $"{fire.name}: fire rumble left in the flames {inLeft:0.00} (right away {outRight:0.00}), right in the flames {inRight:0.00} (left away {outLeft:0.00}); flames {size.x:0.00} x {size.y:0.00} x {size.z:0.00} m; surface gaps {gaps[0]}; {gaps[1]}; head {headOff:0.00} m level from the body centre"
        );
        if (!(leftPosed && rightPosed))
            note = "away hand not posed (its quiet clause skipped): " + note;
        if (far != null)
            Fail(far);
        else if (inLeft < 0.85f || inRight < 0.85f)
            Fail("a hand in the flames is not at full rumble: " + note);
        else if ((leftPosed && outLeft > 0.02f) || (rightPosed && outRight > 0.02f))
            Fail("a hand away from the fire rumbles: " + note);
        else
            stepNote = note;
    }

    // ---------------------------------------------------------------- use.* (one item per category)

    /// <summary>
    /// use.*: give to the hand (<c>GameUtils.InstantiateAndGrab</c>), hold primary use through the item's own use
    /// time (<c>Item.StartUsePrimary</c>/<c>ContinueUsePrimary</c>, Item.cs:849-901), release, and prove what the use
    /// did in the game, in VR and flat. The use is the player's (<see cref="UseWay"/>): in VR the holding hand's
    /// trigger, or a mouth item raised to the mouth, so interact.physical's bindings and gates run; flat play's use
    /// button otherwise.
    /// <list type="bullet">
    /// <item>food: eaten (<c>CharacterData.lastConsumedItem</c>, CharacterData.cs:170) and Hunger down, after
    /// <c>AddStatus</c> (CharacterAfflictions.cs:712) gave it room;</item>
    /// <item>lantern and torch: lit (<c>FlareActive</c>, Lantern.cs:207-208) and burning fuel
    /// (<c>DataEntryKey.Fuel</c>, Lantern.cs:162-171);</item>
    /// <item>flare: lit (Flare.cs:57) with its flame spawned (<c>TrackableNetworkObject.hasTracker</c>,
    /// Flare.cs:32-34);</item>
    /// <item>rope cannon and chain launcher: aimed where their own <c>WillAttach</c> accepts (RopeShooter.cs:122-138,
    /// VineShooter.cs:71-92, read through <c>Item.CanUsePrimary</c>, Item.cs:797-801), a new rope anchor
    /// (RopeShooter.cs:104) with its rope spawned and anchored to it (<see cref="KeepRope"/>), or a vine
    /// (VineShooter.cs:61);</item>
    /// <item>spool (<see cref="SpoolUse"/>), compass (<see cref="CompassHeading"/>) and binoculars (Hold mode in VR)
    /// get checks of their own.</item>
    /// </list>
    /// </summary>
    IEnumerator UseItem(Item item)
    {
        yield return DropHeld();
        yield return GiveAndHold(item);
        if (!stepOk)
            yield break;
        var held = HeldItem();
        yield return Wait(0.5f);
        if (held == null || !ReferenceEquals(HeldItem(), held))
        {
            Fail(
                $"the given {item.name} left the hand before any use (now holding {(HeldItem() != null ? HeldItem().name : "nothing")})"
            );
            yield break;
        }
        // A rope spool's use is the tie-off, which needs an anchor in aim (RopeTier.Update).
        if (held.TryGetComponent<RopeTier>(out var tier))
        {
            yield return SpoolUse(held, tier);
            yield return DropHeld();
            yield break;
        }
        // An item with no primary use (Item.CanUsePrimary, Item.cs:797-805) gets a check of its own mechanic.
        var compass = held.GetComponentInChildren<CompassPointer>();
        if (compass != null && !held.CanUsePrimary())
        {
            yield return CompassHeading(compass);
            yield return DropHeld();
            yield break;
        }
        if (!held.UIData.hasMainInteract)
        {
            Fail(
                "no primary use (UIData.hasMainInteract off, Item.cs:803) and no check of its own mechanic"
            );
            yield return DropHeld();
            yield break;
        }
        var c = Character.localCharacter;
        var afflictions = c.refs.afflictions;
        bool vr = VRSession.Active && VRRig.Instance != null;
        bool left = LocalHold.ItemInLeftHand;
        // The player's own use: the holding hand's trigger, or for a mouth item the hand at the mouth (VR); flat
        // play's use button otherwise.
        var way = WayOf(held);
        if (vr)
            yield return ReadyHand(left);

        // Food gets room to lower Hunger (god mode keeps it at 0; Run restores god mode after the step).
        bool food =
            StatusEffect(held, out var status, out float change)
            && status == STATUS.Hunger
            && change < 0f;
        if (food)
            SandboxActions.AddStatus(status, Mathf.Min(0.5f, -change));
        float hungerBefore = food ? afflictions.GetCurrentStatus(status) : 0f;
        float consumedBefore = c.data.lastConsumedItem;
        int usesBefore = UsesLeft(held);
        int deniedBefore = Affordance.Count;
        var lantern = held.GetComponent<Lantern>();
        var flare = held.GetComponent<Flare>();
        var ropeShooter = held.GetComponent<RopeShooter>();
        var vineShooter = held.GetComponent<VineShooter>();
        bool shooter = ropeShooter != null || vineShooter != null;
        HashSet<int> shotsBefore = null;
        if (shooter)
        {
            shotsBefore = ropeShooter != null ? Ids<RopeAnchorProjectile>() : Ids<JungleVine>();
            yield return AimHeld(
                c,
                left,
                ShooterPitches,
                AllYaws,
                () => held.CanUsePrimary() && (vineShooter == null || VinePathClear(vineShooter))
            );
            if (!aimFound)
            {
                float range = ropeShooter != null ? ropeShooter.maxLength : vineShooter.maxLength;
                Fail(
                    $"no terrain within {range:0} m that {held.name} would attach to (its WillAttach refused every aim{(vineShooter != null ? ", or terrain blocked the vine's path" : "")}; grounded {c.data.isGrounded})"
                );
                ResetFlatLook(c, vr);
                yield return DropHeld();
                yield break;
            }
        }

        // Item.StartUsePrimary sets isUsingPrimary (Item.cs:849-855); an eaten or spent item leaves the hand.
        // Held through the item's own use time, so a slow cast gets to finish (finishedCast, Item.cs:883).
        bool started = false;
        bool leftHand = false;
        float progress = 0f;
        float useTime = GameTiming.UseSeconds(held);
        // Binoculars in VR run in Hold mode: raised while use is held, lowered by the release alone.
        var binoculars = vr ? held.GetComponentInChildren<Action_ShowBinocularOverlay>() : null;
        BinocularsConfig.ForceHold = binoculars != null;
        // A mouth item first travels up to the mouth (about 0.4 m at 1.5 m/s) and dwells there.
        float end = Now + GameTiming.Budget(useTime, way == UseWay.Mouth ? 1.5f : 0f);
        while (Now < end && !held.finishedCast)
        {
            if (held == null || HeldItem() != held)
            {
                leftHand = true;
                break;
            }
            HoldUse(way, left);
            started |= held.isUsingPrimary || held.finishedCast;
            progress = Mathf.Max(progress, held.castProgress);
            yield return null;
        }
        // A use with no cast time starts and finishes in one frame (Item.cs:893-898), which ends the loop unsampled.
        if (held != null && held.finishedCast)
        {
            started = true;
            progress = Mathf.Max(progress, held.castProgress);
        }
        bool raisedWhileHeld = false;
        if (binoculars != null)
        {
            yield return Wait(0.3f);
            raisedWhileHeld = binoculars != null && binoculars.binocularsActive;
        }
        ReleaseUse(way, left);
        ResetFlatLook(c, vr);
        bool lit = held != null && (lantern != null || flare != null) && HandLights.IsLit(held);
        float fuelBefore = Fuel(held);
        yield return Wait(1f);
        float fuelAfter = Fuel(held);
        bool flame =
            flare != null
            && held != null
            && held.TryGetComponent<TrackableNetworkObject>(out var track)
            && track.hasTracker;
        Component shot = null;
        if (shooter)
        {
            shot =
                ropeShooter != null
                    ? Fresh<RopeAnchorProjectile>(shotsBefore)
                    : Fresh<JungleVine>(shotsBefore);
            if (shot != null)
                spawned.Add(shot.gameObject);
            yield return KeepRope(shot);
        }
        bool gone = held == null || HeldItem() != held;
        bool consumed = Bitten(c, held, consumedBefore, usesBefore);
        // Leaving the hand is a use only when the use spent the item: destroyed (eaten, used up, turned into another
        // item) or logged as consumed. A drop or a slip leaves it whole in the world.
        bool destroyed = held == null;
        if (leftHand && !started)
            started = destroyed || consumed;
        var note =
            $"used by {UseWayText(way)}: primary use started {started}, cast progress {progress:0.00} of {useTime:0.0} s, left the hand {gone}{(leftHand ? $" (destroyed {destroyed}, consumed {consumed})" : "")}";
        BinocularsConfig.ForceHold = false;
        if (binoculars != null)
        {
            note +=
                $", Hold mode: raised while held {raisedWhileHeld}, raised after release {binoculars != null && binoculars.binocularsActive}; {BinocularGiveNre}";
        }
        float hungerAfter = food ? afflictions.GetCurrentStatus(status) : 0f;
        if (food)
            note +=
                $", eaten {consumed}, Hunger {hungerBefore:0.00} -> {hungerAfter:0.00} (item changes it by {change:+0.00;-0.00})";
        if (lantern != null || flare != null)
            note += $", lit {lit}";
        if (lantern != null)
            note += $", fuel {fuelBefore:0.0} -> {fuelAfter:0.0} in 1 s";
        if (flare != null)
            note += $", flame {flame}";
        if (shooter)
            note +=
                $", {(ropeShooter != null ? "rope anchor" : "vine")} spawned {shot != null}, refused {(Affordance.Count != deniedBefore ? Affordance.LastReason.ToString() : "never")}";
        if (ropeShooter != null && shot != null)
            note += $", rope {ropeMissing ?? "spawned anchored to it"}";
        if (!started)
            Fail(
                (leftHand ? "left the hand without being used: " : "primary use never started: ")
                    + note
            );
        else if (binoculars != null && (!raisedWhileHeld || binoculars.binocularsActive))
            Fail("binoculars Hold mode: " + note);
        else if (food && !consumed)
            Fail("not eaten: " + note);
        // Half the amount: statuses creep between the reads, and the start value caps a large change.
        else if (food && hungerBefore - hungerAfter < Mathf.Min(-change, hungerBefore) * 0.5f)
            Fail("eaten but Hunger did not fall: " + note);
        else if ((lantern != null || flare != null) && !lit)
            Fail("not lit: " + note);
        else if (lantern != null && !(fuelAfter < fuelBefore))
            Fail("lit but burns no fuel: " + note);
        else if (flare != null && !flame)
            Fail("flare lit but no flame spawned: " + note);
        else if (shooter && shot == null)
            Fail("nothing fired where it was aimed: " + note);
        else if (ropeShooter != null && ropeMissing != null)
            Fail("the anchor brought no rope: " + note);
        else
            stepNote = note;
        // Eaten or spent items leave the hand on their own.
        yield return DropHeld();
    }

    /// <summary>
    /// The vine shooter's aim is one its shot builds on: <c>WillAttach</c> says nothing of the path, and all ten
    /// <c>CheckVinePath</c> tries can fail (VineShooter.cs:47-58, NoPath; #143: 17 m out, downhill, over a rise). The
    /// last try hangs 0, so this straight line is that try, from where the game starts it.
    /// </summary>
    static bool VinePathClear(VineShooter shooter)
    {
        var cam = MainCamera.instance.transform;
        if (!Interact.HandAim.TryHeld(out var origin, out var rotation))
        {
            origin = cam.position;
            rotation = cam.rotation;
        }
        var forward = rotation * Vector3.forward;
        var mask = HelperFunctions.GetMask(HelperFunctions.LayerType.TerrainMap);
        if (!Physics.Raycast(origin, forward, out var hit, shooter.maxLength, mask))
            return false;
        var start = Physics.Raycast(origin + forward, Vector3.down, out var ground, 4f, mask)
            ? ground.point + Vector3.up * 1.5f
            : origin - Vector3.up * 0.2f;
        return JungleVine.CheckVinePath(start, hit.point, 0f, out _);
    }

    /// <summary>Why the give logs a vanilla NullReferenceException in <c>ItemRenderFeatureManager.setFeatureActive</c>
    /// (VR run 46): <c>GameUtils.InstantiateAndGrabRPC</c> (GameUtils.cs:270) instantiates the binoculars and picks
    /// them up in the same call, and the pickup deactivates the new world object before its <c>Start</c> has looked
    /// up the renderer feature (ItemRenderFeatureManager.cs:17-28), so <c>OnDisable</c> (:49-52) dereferences a null
    /// feature (:42-47). The only PeakXR frame is the Harmony wrapper of Item.Interact (ItemGestures.BeforePickup, a
    /// prefix that deactivates nothing); the SetActive is the game's own. Vanilla gives through the same call
    /// (Action_ConsumeAndSpawn, Action_SpawnGuidebookPage).</summary>
    const string BinocularGiveNre =
        "the give's ItemRenderFeatureManager NullReferenceException is vanilla (InstantiateAndGrab disables the new item before its Start)";

    /// <summary>Set by <see cref="KeepRope"/>: null when the rope anchor spawned its rope tied to it, else what is
    /// missing.</summary>
    string ropeMissing;

    /// <summary>A rope cannon's anchor flies to the hit (distance x 0.01 s, RopeShooter.cs:105), then spawns its rope
    /// and ties it to itself (<c>SpawnRope</c>, <c>AttachToAnchor_Rpc</c>; RopeAnchorProjectile.cs:40-68,
    /// RopeAnchorWithRope.cs:26-37): waits for that rope, hands it to teardown with the anchor and sets
    /// <see cref="ropeMissing"/>.</summary>
    IEnumerator KeepRope(Component shot)
    {
        ropeMissing = null;
        if (shot is not RopeAnchorProjectile)
            yield break;
        var withRope = shot.GetComponent<RopeAnchorWithRope>();
        if (withRope == null)
        {
            ropeMissing = "missing: the anchor has no RopeAnchorWithRope";
            yield break;
        }
        bool Tied() =>
            withRope.rope != null && withRope.rope.attachmenState == Rope.ATTACHMENT.anchored;
        yield return WaitFor(() => withRope == null || Tied(), 2f);
        if (withRope != null && withRope.ropeInstance != null)
            spawned.Add(withRope.ropeInstance);
        ropeMissing =
            withRope == null ? "missing: the anchor was destroyed"
            : withRope.ropeInstance == null ? "missing: none spawned on the anchor within 2 s"
            : !Tied()
                ? $"spawned but {(withRope.rope != null ? withRope.rope.attachmenState.ToString() : "with no Rope")}, not anchored"
            : null;
    }

    /// <summary>How the step gives the held item's use.</summary>
    enum UseWay
    {
        /// <summary>Flat play's use button (<see cref="SelfTestInputPatch.HoldPrimary"/>, the player's input there).</summary>
        Button,

        /// <summary>VR: the holding hand's trigger through the scripted controller, so interact.physical's use path
        /// and its gates run (PhysicalInteraction.Inject).</summary>
        Trigger,

        /// <summary>VR, a mouth item with <c>Interaction.EatAtMouth</c> on: the holding hand raised to the mouth, as
        /// vr.12 eats (interact.physical's mouth route).</summary>
        Mouth,

        /// <summary>VR, an item whose bare trigger interact.items refuses (commune or read,
        /// <c>ItemGestures.TriggerRefused</c>): held at its face spot (<see cref="FaceSpot"/>) for the cast.</summary>
        Face,
    }

    static UseWay WayOf(Item held) =>
        !(VRSession.Active && VRRig.Instance != null) ? UseWay.Button
        : ItemGestures.TriggerRefused(held) ? UseWay.Face
        : InteractConfig.Instance.EatAtMouth && ItemGestures.AtMouth(held) ? UseWay.Mouth
        : UseWay.Trigger;

    static string UseWayText(UseWay way) =>
        way switch
        {
            UseWay.Trigger => "the holding hand's trigger",
            UseWay.Mouth => "the hand at the mouth",
            UseWay.Face => "the item held at the face",
            _ => "the use button",
        };

    /// <summary>VR: scripted hands, the holding hand closed on the item in front of the chest, and a moment for the
    /// grip and trigger edges to see it.</summary>
    IEnumerator ReadyHand(bool left)
    {
        BeginHands();
        HeadFrame(out var head, out var forward, out _);
        SetHand(left, head + forward * 0.3f + Vector3.down * 0.2f);
        yield return GripForUse(left);
    }

    /// <summary>One frame of giving the held item's use <paramref name="way"/>.</summary>
    void HoldUse(UseWay way, bool left)
    {
        if (way == UseWay.Button)
            SelfTestInputPatch.HoldPrimary = true;
        else if (way == UseWay.Trigger)
        {
            Script(left).TriggerTouch = true;
            Script(left).Trigger = 1f;
        }
        else if (way == UseWay.Mouth)
        {
            // A drink counts only by its opening (HeldItemPoints.Opening), so that goes to the mouth, not the hand.
            var item = HeldItem();
            bool drink = item != null && ItemGestures.UseOf(item) == UseGesture.Drink;
            // Tipped to the lips once and kept, as vr.161 drinks: re-aimed from the head every frame, the hand spun
            // at the face and swung the opening about the mouth, 0.33-0.49 m off it (#235, Cure-All and FortifiedMilk).
            if (drink && heldTurn[left ? 0 : 1] == null)
            {
                EndGlance();
                TipOpeningToMouth(item, left);
            }
            ApproachHand(
                left,
                drink
                    ? MouthGoal(left, HeldItemPoints.Opening(item, VRRig.Instance.Hand(left), left))
                    : MouthGoal()
            );
        }
        else
        {
            bool read = ItemGestures.Use == UseGesture.Read;
            // The raised read (#229): the head looks ahead and the hand takes the read's turn once, as in FaceCastUntil.
            if (read && heldTurn[left ? 0 : 1] == null)
            {
                EndGlance();
                HoldTurn(left, ReadTurn(ItemGestures.Held, left));
            }
            ApproachHand(left, FaceGoal(ItemGestures.Held, left, read));
        }
    }

    /// <summary>Stops giving the use: button up, trigger released, or the hand back from the mouth or face.</summary>
    void ReleaseUse(UseWay way, bool left)
    {
        SelfTestInputPatch.HoldPrimary = false;
        if (way == UseWay.Trigger)
            Script(left).Trigger = 0f;
        else if (way != UseWay.Button)
        {
            // The read and a drink hold a turn here; freed on every such use, as a cast may have changed the item.
            FreeTurn(left);
            PullAway(left, lower: way == UseWay.Face && ItemGestures.Use == UseGesture.Read);
        }
    }

    /// <summary>A lantern's fuel entry (<c>DataEntryKey.Fuel</c>, Lantern.cs:171); -1 when it has none.</summary>
    static float Fuel(Item item) =>
        item != null
        && item.data != null
        && item.data.TryGetDataEntry<FloatItemData>(DataEntryKey.Fuel, out var entry)
            ? entry.Value
            : -1f;

    /// <summary>Flat play aims with the look; a use step leaves it level again.</summary>
    static void ResetFlatLook(Character c, bool vr)
    {
        if (!vr)
            c.data.lookValues.y = 0f;
    }

    // ---------------------------------------------------------------- aiming the held item

    /// <summary>Pitches below level (negative: above) and yaws off the head's forward that the aim search tries.</summary>
    static readonly float[] GroundPitches = { 45f, 60f, 30f, 75f };

    // A player aims an item "at the sky" about 35-60 deg above the horizon; straight up (-90 first, as before run 67)
    // is a last resort, for a spot where every shallower aim meets terrain.
    static readonly float[] SkyPitches = { -35f, -45f, -60f, -90f };

    /// <summary>A launcher shoots far: shallow first, inside the vine's elevation window (VineShooter.cs:82-90).</summary>
    static readonly float[] ShooterPitches = { 15f, 25f, 35f, 45f };

    /// <summary>A build goes on the ground 1.5-2.5 m ahead of a hand at chest height.</summary>
    static readonly float[] BuildPitches = { 30f, 40f, 20f, 50f };

    /// <summary>Level at the test wall straight ahead.</summary>
    static readonly float[] WallPitches = { 0f, 10f, -10f };
    static readonly float[] AllYaws = { 0f, 90f, -90f, 180f };
    static readonly float[] SkyYaws = { 0f, 90f, -90f };
    static readonly float[] AheadYaw = { 0f };

    /// <summary>Set by <see cref="AimHeld"/>: an aim met its condition.</summary>
    bool aimFound;

    /// <summary>Turns the held item's aim (in VR the ray interact.aim gives the game camera, <see cref="HeldRay"/>; the
    /// look in flat play) through <paramref name="yaws"/> by <paramref name="pitches"/> until <paramref name="ok"/>
    /// holds once the item has settled on the turn. Sets <see cref="aimFound"/>.</summary>
    IEnumerator AimHeld(Character c, bool left, float[] pitches, float[] yaws, Func<bool> ok)
    {
        aimFound = false;
        var rig = VRRig.Instance;
        bool vr = VRSession.Active && rig != null;
        // The equip's attach welds the item to both hands until it settles, then the holding hand's own weld replaces
        // it (CharacterItems.cs:600-651, AvatarPoseDriver.ReconcileWeld at 0.5 s): an aim found before that moved
        // when the weld changed (run 3: vr.251's press landed on the swap and was refused, so the hook never cast).
        if (vr)
            yield return WaitFor(() => c.data.sinceItemAttach > 0.6f, 1f);
        HeadFrame(out _, out var forward, out _);
        float lookYaw = c.data.lookValues.x;
        foreach (float yaw in yaws)
        {
            foreach (float down in pitches)
            {
                // Pitched below level (negative: above) from forward turned by the yaw.
                var heading = Quaternion.AngleAxis(yaw, Vector3.up) * forward;
                var axis = Vector3.Cross(Vector3.up, heading);
                var dir = Quaternion.AngleAxis(down, axis) * heading;
                if (vr)
                    yield return AimHeldAlong(rig, left, dir, Vector3.Cross(dir, axis));
                else
                {
                    c.data.lookValues = new Vector2(lookYaw + yaw, -down);
                    yield return Wait(0.15f);
                }
                if (ok())
                {
                    aimFound = true;
                    if (vr)
                        CheckBarrelOnAim(rig, left, "aim found");
                    yield break;
                }
            }
        }
    }

    /// <summary>Holds the held item's own ray (<see cref="HeldRay"/>) along the tracking-space <paramref name="dir"/>,
    /// its roll from <paramref name="thumb"/>, re-aimed every frame: at least 0.15 s and until that ray is within
    /// 2 deg of it (with <c>Interaction.AimHoldAlignment</c> off the ray is the physics item's, which trails its hand),
    /// at most 0.6 s. Not the fingers: with
    /// <c>Interaction.AimHoldAlignment</c> off a launcher's barrel and a piton's blade (HandAim.TryBarrel) sit tens of
    /// degrees off them (run 1: vr.44d's piton blade 43 deg off the aim pose).</summary>
    IEnumerator AimHeldAlong(VRRig rig, bool left, Vector3 dir, Vector3 thumb)
    {
        var along = rig.Origin.TransformDirection(dir);
        var up = rig.Origin.TransformDirection(thumb);
        float from = Now;
        while (true)
        {
            bool held = HeldRay(rig, left, out var start, out var ray);
            if (held)
                AimHeldAt(rig, left, start + along * 10f, up);
            float t = Now - from;
            if (t >= 0.6f || (t >= 0.15f && held && Vector3.Angle(ray, along) < 2f))
                yield break;
            yield return null;
        }
    }

    /// <summary>How far a held barrel may sit off its hand's aim pose with <c>Interaction.AimHoldAlignment</c> on,
    /// degrees: the physics item trails its controller-held pose a little.</summary>
    const float BarrelOnAimDegrees = 5f;

    /// <summary>With <c>Interaction.AimHoldAlignment</c> on, the hold lays a held launcher's barrel or a piton's blade
    /// (the item's +Z) along the holding hand's aim pose, and the game's casts go along that hold's barrel
    /// (HandAim.TryBarrel), so a shot goes where the controller points on any runtime: fails the step when that ray
    /// (<see cref="HeldRay"/>) is past <see cref="BarrelOnAimDegrees"/> off the aim. Logs the angle, how far the grip
    /// leaves the fist, the hold's own barrel against the aim and the physics item against its hold (an item the
    /// world or a short arm keeps off it, which the ray no longer follows). Nothing for an item without a
    /// barrel.</summary>
    void CheckBarrelOnAim(VRRig rig, bool left, string when)
    {
        var item = HeldItem();
        var aim = rig.Aim(left);
        var hand = rig.Hand(left);
        var driver = AvatarPoseDriver.Of(Character.localCharacter);
        if (
            item == null
            || aim == null
            || hand == null
            || driver == null
            || !driver.BarrelInController(left, out var held, out float tilt)
            || !HeldRay(rig, left, out _, out var ray)
        )
            return;
        bool on = AvatarConfig.Instance.AimHoldAlignment;
        float off = Vector3.Angle(ray, aim.forward);
        var place = hand.rotation * held;
        string line = F(
            $"{when}: {item.name} aim ray {off:0.0} deg off the {(left ? "left" : "right")} aim pose (Interaction.AimHoldAlignment {on}), grip {tilt:0} deg out of the fist; the hold lays its barrel {Vector3.Angle(place * Vector3.forward, aim.forward):0.0} deg off the aim, the item sits {Quaternion.Angle(item.transform.rotation, place):0.0} deg off its hold"
        );
        Plugin.Log.LogInfo("[selftest] " + line);
        if (on && off > BarrelOnAimDegrees)
            Fail(line);
        else if (on && tilt > MaxGripTilt)
            Fail("the grip sticks out of the fist: " + line);
    }

    /// <summary>Most a barrel hold may turn the grip out of the fist, degrees (#25): the least turn onto the aim, the
    /// item held either way round, leaves it at most the aim pose's own angle off the fist's tube (40-60 degrees on
    /// real controllers).</summary>
    const float MaxGripTilt = 60f;

    /// <summary>The held item's aim meets no terrain within 60 m (farther than any launcher or build reaches).</summary>
    static bool OpenSky(bool vr) =>
        SpoolRay(vr, out var origin, out var dir)
        && !Physics.Raycast(
            origin,
            dir,
            60f,
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        );

    /// <summary>The ray the held item's game code casts: the camera, which interact.aim moves to the held hand.</summary>
    static bool SpoolRay(bool vr, out Vector3 origin, out Vector3 dir)
    {
        if (vr && HandAim.TryHeld(out origin, out var rotation))
        {
            dir = rotation * Vector3.forward;
            return true;
        }
        var cam = MainCamera.instance;
        origin = cam != null ? cam.transform.position : default;
        dir = cam != null ? cam.transform.forward : default;
        return cam != null;
    }

    // ---------------------------------------------------------------- rope spool

    /// <summary>
    /// use.RopeSpool. In VR first the spool's own mechanic (<see cref="SpoolPayout"/>): the wrist-twist knob pays
    /// rope out and gives an end stop at the minimum. Flat play skips it: the self-test input patch has no scroll
    /// field. Then the tie-off: a spool ties only where its aim (the holding hand in VR, interact.aim; the camera in
    /// flat play) meets terrain within <c>maxAnchorGhostDistance</c> lying within <c>maxAnchorDistance</c> of the
    /// body, after use is held there for <c>castTime</c> (RopeTier.cs:97-128). In VR the spool is first aimed at open
    /// sky, where the trigger press must get interact.physical's NoWall refusal cue; then at ground in reach, where
    /// holding use must tie the rope (<c>Rope.AttachToAnchor_Rpc</c>, Rope.cs:259-269).
    /// </summary>
    IEnumerator SpoolUse(Item held, RopeTier tier)
    {
        var c = Character.localCharacter;
        var spool = held.GetComponent<RopeSpool>();
        bool vr = VRSession.Active && VRRig.Instance != null;
        bool left = LocalHold.ItemInLeftHand;
        string refusal = vr ? "refusal cue off (UI.ActionHints)" : "refusal not checked (flat)";
        string payout = "payout not checked (flat: the self-test input patch has no scroll field)";
        if (vr)
        {
            BeginHands();
            HeadFrame(out var head, out var forward, out _);
            SetHand(left, head + forward * 0.3f + Vector3.down * 0.2f);
            yield return SpoolPayout(spool, left);
            payout = $"{(left ? "left" : "right")} {spoolNote}";
            // The same wrist motion pays out in the other hand too (#254); then back for the tie-off.
            if (stepOk && held != null)
            {
                LocalHold.ItemInLeftHand = !left;
                yield return Wait(0.8f);
                SetHand(!left, head + forward * 0.3f + Vector3.down * 0.2f);
                yield return SpoolPayout(spool, !left);
                payout += $"; {(!left ? "left" : "right")} {spoolNote}";
                LocalHold.ItemInLeftHand = left;
                yield return Wait(0.8f);
            }
            if (Affordance.Enabled)
            {
                yield return AimSpool(c, tier, left, valid: false);
                if (!aimFound)
                    refusal = "no aim free of terrain for the refusal";
                else
                {
                    yield return PressAndExpect(left, DenyReason.NoWall);
                    refusal = "aimed at nothing: " + stepNote;
                    stepNote = null;
                }
            }
        }
        yield return AimSpool(c, tier, left, valid: true);
        if (!aimFound)
        {
            Fail(
                $"no terrain within {tier.maxAnchorDistance:0.0} m of the body to aim the spool at; {payout}; {refusal}"
            );
            yield break;
        }
        var rope = spool.rope;
        var anchors = Ids<RopeAnchor>();
        float quietFrom = CueMark();
        if (vr)
        {
            Script(left).TriggerTouch = true;
            Script(left).Trigger = 1f;
        }
        else
            SelfTestInputPatch.HoldPrimary = true;
        float progress = 0f;
        float end = Now + GameTiming.Budget(tier.castTime);
        bool Tied() => rope != null && rope.attachmenState == Rope.ATTACHMENT.anchored;
        while (Now < end && !Tied() && held != null)
        {
            progress = Mathf.Max(progress, held.progress);
            yield return null;
        }
        bool tied = Tied();
        // A tie that works gets no refusal cue on the spool's hand.
        if (vr && tied)
            yield return ExpectNoCue(left, quietFrom, 0f);
        yield return Shot("use-RopeSpool");
        if (vr)
        {
            Script(left).Trigger = 0f;
            Script(left).TriggerTouch = false;
        }
        else
        {
            SelfTestInputPatch.HoldPrimary = false;
            c.data.lookValues.y = 0f;
        }
        if (rope != null)
            spawned.Add(rope.gameObject);
        var anchor = Fresh<RopeAnchor>(anchors);
        if (anchor != null)
            spawned.Add(anchor.gameObject);
        yield return Wait(0.3f);
        if (vr)
            EndHands();
        var note =
            $"tied {tied}, tie progress {progress:0.00} of {tier.castTime:0.0} s, anchor {(anchor != null ? Vector3.Distance(anchor.transform.position, c.Center).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " m from the body" : "none")}; {payout}; {refusal}";
        if (!tied)
            Fail("the rope was not tied: " + note);
        else
            Note(note);
    }

    /// <summary>What <see cref="SpoolPayout"/> measured, for the spool step's note.</summary>
    string spoolNote;

    /// <summary>
    /// The spool's knob in VR: the holding hand's twist about its forward (interact.tools, one scroll step per
    /// <see cref="ToolsConfig.TwistStepDegrees"/>) holds the game's scroll buttons (RopeSpool.cs:113-120). Twisted
    /// inward with the rope at <c>minSegments</c> (RopeSpool.cs:9, clamped at :140) it must give one end-stop thunk
    /// (<see cref="Affordance.EndStop"/>); twisted outward it must pay rope out (<c>Segments</c>, RopeSpool.cs:58,
    /// grown at :139). Twisted faster than the knob's hold rate (<c>TwistKnob.HoldRate</c>, 90 deg/s) so the scroll
    /// button stays held. Sets <see cref="spoolNote"/>.
    /// </summary>
    IEnumerator SpoolPayout(RopeSpool spool, bool left)
    {
        // The rope spawns on the spool's first held Update (RopeSpool.cs:102-111) and is clamped to minSegments on
        // the next FixedUpdate (RopeSpool.cs:140).
        yield return WaitFor(() => spool.rope != null, 1f);
        yield return Wait(0.2f);
        float rate = Mathf.Max(180f, ToolsConfig.Instance.TwistStepDegrees * 6f);
        float start = spool.Segments;
        // Out first: the twist then turns round and runs the rope back into the minimum, a fresh push into the
        // limit. (A push already held against it when the hands were scripted, or the knob's own 0.3 s repeat
        // window, would rightly stay quiet.)
        yield return TwistHand(left, rate, () => spool.Segments > spool.minSegments + 1f, 1.5f);
        float paid = spool.Segments;
        // Let the knob's twist rate fall back to rest before turning the other way.
        yield return Wait(0.4f);
        string stop = "end stop not checked (ui.affordance off)";
        if (Affordance.Enabled && paid > spool.minSegments + 0.5f)
        {
            float mark = CueMark();
            yield return TwistHand(
                left,
                -rate,
                () => CueLog.Capture.Felt(left, CueFeel.EndStop, mark, out _),
                2f
            );
            yield return ExpectFeel(left, CueFeel.EndStop, mark, 0f);
            stop = CueLog.Capture.Felt(left, CueFeel.EndStop, mark, out _)
                ? $"wound back to {spool.Segments:0.0}: end stop at the minimum"
                : $"wound back to {spool.Segments:0.0}: no end stop at the minimum";
        }
        spoolNote =
            $"twist payout {start:0.0} -> {paid:0.0} segments (min {spool.minSegments:0.0}); {stop}";
        if (paid <= spool.minSegments + 0.5f)
            Fail("twisting the spool paid out no rope: " + spoolNote);
    }

    /// <summary>Turns the scripted hand about its fingers at <paramref name="degreesPerSecond"/> until
    /// <paramref name="done"/> or <paramref name="seconds"/> pass. The knobs read that twist
    /// (<c>TwistKnob.WristTwist</c> about <see cref="Core.GripFrame.Fingers"/>): positive pays rope out and zooms
    /// out, the same wrist motion in either hand.</summary>
    IEnumerator TwistHand(bool left, float degreesPerSecond, Func<bool> done, float seconds)
    {
        float end = Now + seconds;
        // The left wrist's same motion is the mirror image: the other way about its fingers (#254).
        float handed = left ? -degreesPerSecond : degreesPerSecond;
        while (Now < end && !done())
        {
            // A wrist turn: about the fingers (GripFrame), the axis ToolInput reads.
            Script(left).Rotation *= Quaternion.AngleAxis(
                handed * Time.unscaledDeltaTime,
                FingersLocal
            );
            yield return null;
        }
    }

    /// <summary>Turns the spool's aim until the game's own ray (RopeTier.cs:99-111) would take the anchor
    /// (<paramref name="valid"/>), or until it meets no terrain within 60 m. Sets <see cref="aimFound"/>.</summary>
    IEnumerator AimSpool(Character c, RopeTier tier, bool left, bool valid)
    {
        bool vr = VRSession.Active && VRRig.Instance != null;
        if (!valid)
            return AimHeld(c, left, SkyPitches, SkyYaws, () => OpenSky(vr));
        return AimHeld(
            c,
            left,
            GroundPitches,
            AllYaws,
            () =>
                SpoolRay(vr, out var origin, out var aim)
                && Terrain(origin, aim, tier.maxAnchorGhostDistance, out var at)
                && Vector3.Distance(at.point, c.Center) < tier.maxAnchorDistance - 0.3f
        );
    }

    // ---------------------------------------------------------------- use routes (interact.items)

    /// <summary>One item per use route, by name (the first one found), and the route it must get.</summary>
    static readonly (string[] Names, UseGesture Route)[] Routes =
    {
        (new[] { "Granola", AppleFragment }, UseGesture.Eat),
        (new[] { "Antidote" }, UseGesture.Drink),
        (new[] { "Bandage" }, UseGesture.Apply),
        (new[] { "Heat Pack" }, UseGesture.Apply),
        (new[] { "Book of Bones" }, UseGesture.Read),
        (new[] { "Cursed Skull" }, UseGesture.Commune),
        (new[] { "Checkpoint Flag" }, UseGesture.Build),
        (new[] { "RopeShooter" }, UseGesture.Aim),
        // 3.1.0 gives it no main interact: the button route, the game refuses its primary.
        (new[] { "RitualDagger" }, UseGesture.Button),
    };

    /// <summary>Route items whose use kills whoever holds them: each must read as Lethal, independent of the classifier.</summary>
    static readonly string[] LethalRouteItems = { "Cursed Skull", "RitualDagger" };

    /// <summary>Lethal route items the game lets you use on a friend: each must be squeeze-only, so the hand-over proof
    /// below always runs for them.</summary>
    static readonly string[] LethalFeedItems = { "RitualDagger" };

    /// <summary>A cast shorter than this cannot be stopped part way with margin: the cancel steps skip it rather
    /// than risk finishing a lethal or skeleton cast.</summary>
    const float MinCancelSeconds = 0.5f;

    /// <summary>vr.160: each route's item, given to the hand, gets that route from <see cref="ItemGestures.UseOf"/>,
    /// which reads the game's own data (<c>UIData.hasMainInteract</c>/<c>mainInteractPrompt</c>, Item.cs:39-75;
    /// <c>ItemUseFeedback.useAnimation</c>, ItemUseFeedback.cs:5; the item's actions and components). Items missing
    /// from this game version are listed, not failed. The lethal checks (<see cref="LethalBreach"/>): the
    /// <see cref="LethalRouteItems"/> read Lethal (<see cref="ItemGestures.Lethal"/>), a lethal item with a main use
    /// (<c>Item.CanUsePrimary</c>, Item.cs:797-817, the game's own gate at CharacterItems.cs:197-212) routes to Commune,
    /// only the <see cref="LethalFeedItems"/> are squeeze-only on a friend (<see cref="Social.SocialHands.KillsWhenFed"/>,
    /// run through a real <see cref="HandOver"/>), and no holder-killing action fires on the holder's own secondary.
    /// Offline there is no friend, so the cast on a friend is not run (a two-client step is a follow-up).</summary>
    IEnumerator UseRoutesStep()
    {
        var all = new List<Item>(SandboxActions.Items);
        var right = new List<string>();
        var wrong = new List<string>();
        var missing = new List<string>();
        foreach (var (names, route) in Routes)
        {
            Item prefab = null;
            foreach (var fragment in names)
                if (prefab == null)
                    prefab = FindItem(all, fragment);
            if (prefab == null)
            {
                missing.Add(names[0]);
                continue;
            }
            yield return GiveAndHold(prefab);
            if (!stepOk)
                yield break;
            var held = HeldItem();
            var got = ItemGestures.UseOf(held);
            // The bare trigger: refused for food and drink (they go to the mouth, unless TriggerEats) and for the
            // dangerous gesture items, kept for every other use.
            bool refused = ItemGestures.TriggerRefused(held);
            bool expectRefused =
                ItemUse.Trigger(route, ItemGesturesConfig.Instance.TriggerEats) != TriggerUse.Use
                && (
                    route is not (UseGesture.Eat or UseGesture.Drink)
                    || InteractConfig.Instance.EatAtMouth
                );
            bool lethal = ItemGestures.Lethal(held);
            bool mainUse = held.CanUsePrimary();
            bool squeezeOnly = Social.SocialHands.KillsWhenFed(held);
            string bad = LethalBreach(held, names[0], got, lethal, mainUse, squeezeOnly);
            if (got == route && refused == expectRefused && bad == null)
                right.Add(
                    $"{held.name} {got}{(refused ? " (trigger refused)" : "")}"
                        + (
                            lethal
                                ? (
                                    mainUse
                                        ? ", lethal: face gesture only"
                                        : ", lethal: no primary use, the game refuses it"
                                )
                                : ""
                        )
                        + (squeezeOnly ? "; a friend only on a squeeze" : "")
                );
            else
                wrong.Add(
                    $"{held.name} {got}, trigger refused {refused} (expected {route}, trigger refused {expectRefused})"
                        + (bad != null ? ", " + bad : "")
                );
            yield return DropHeld();
            if (!stepOk)
                yield break;
        }
        var note =
            $"right [{string.Join(", ", right)}], wrong [{string.Join(", ", wrong)}], not in the game [{string.Join(", ", missing)}]";
        if (wrong.Count > 0)
            Fail("wrong use route: " + note);
        else if (right.Count == 0)
            stepSkip = "none of the route items exist: " + note;
        else
            stepNote = note;
    }

    /// <summary>vr.595: the ritual dagger (<c>rightHandOnly</c>, Item.cs:115) in each hand as the holding hand. The game
    /// joins only its right hand to it (CharacterItems.cs:648, CharacterAnimations.cs:353); PeakXR's weld takes the
    /// holding hand whichever it is. In each hand: a first-person shot of the hold for the side-by-side check, then the
    /// bare trigger of that hand refused with the CantUse buzz (CantUse is haptic-only, CueBudget.HapticOnly) on that
    /// hand (3.1.0 gives the dagger no main use, <c>Item.CanUsePrimary</c>, Item.cs:797-817), the dagger kept with
    /// nothing spent.</summary>
    IEnumerator DaggerBothHandsStep()
    {
        var prefab = FindItem(new List<Item>(SandboxActions.Items), "RitualDagger");
        if (prefab == null)
        {
            stepSkip = "no RitualDagger in this game version";
            yield break;
        }
        var notes = new List<string>();
        for (int h = 0; h < 2; h++)
        {
            bool left = h == 1;
            yield return GiveAndHold(prefab);
            if (!stepOk)
                yield break;
            LocalHold.ItemInLeftHand = left;
            LocalHold.TwoHand = false;
            // The weld moves to the new hand once the attach has settled (AvatarPoseDriver.ReconcileWeld), as vr.244.
            yield return Wait(0.8f);
            if (HeldItem() == null || LocalHold.ItemInLeftHand != left)
            {
                Fail($"the dagger is not in the {(left ? "left" : "right")} hand");
                yield break;
            }
            LookAtHand(left);
            yield return GlanceSettled(1f);
            yield return ShotNow($"vr-595-dagger-{(left ? "left" : "right")}");
            yield return PressAndExpect(left, DenyReason.CantUse, buzz: true);
            if (!stepOk)
            {
                failNote = $"{(left ? "left" : "right")} hand: {failNote}";
                yield break;
            }
            string press = stepNote;
            yield return DaggerArmIkOff(left);
            if (!stepOk)
            {
                failNote = $"{(left ? "left" : "right")} hand, Avatar.ArmIK off: {failNote}";
                yield break;
            }
            notes.Add($"{(left ? "left" : "right")}: {press}; {daggerIkNote}");
            yield return DropHeld();
            if (!stepOk)
                yield break;
        }
        stepNote = string.Join("; ", notes);
    }

    /// <summary>What <see cref="DaggerArmIkOff"/> read, for vr.595's note.</summary>
    string daggerIkNote;

    /// <summary>vr.595 with <c>Avatar.ArmIK</c> off, the game's IK moving the arms: the arm holding the dagger keeps
    /// the game's holding weight (1) and the free one its off weight (0), whichever side holds it
    /// (CharacterAnimations.cs:352-353 mirrored by <c>AvatarPoseDriver.OnHandleIK</c>), and the holding hand stays on
    /// its grip (<see cref="HoldSweep.MaxHandOff"/>). Sets <see cref="daggerIkNote"/>.</summary>
    IEnumerator DaggerArmIkOff(bool left)
    {
        var c = Character.localCharacter;
        var entry = AvatarConfig.Instance.ArmIKEntry;
        if (entry == null)
        {
            daggerIkNote = "ArmIK off not checked (no setting)";
            yield break;
        }
        bool was = entry.Value;
        entry.Value = false;
        OnRestore(() => entry.Value = was);
        yield return Wait(0.6f);
        yield return new WaitForEndOfFrame();
        var item = HeldItem();
        var info = new ItemHoldInfo();
        float holding = left ? c.refs.ikLeft.weight : c.refs.ikRight.weight;
        float free = left ? c.refs.ikRight.weight : c.refs.ikLeft.weight;
        float off =
            item != null && info.Bind(item)
                ? Vector3.Distance(DrawnHandBone(c, left), HeldGripPoint(c, item, info, left))
                : float.NaN;
        entry.Value = was;
        yield return Wait(0.3f);
        daggerIkNote = F(
            $"ArmIK off: holding arm IK {holding:0.00}, free arm {free:0.00}, hand {off:0.000} m off its grip"
        );
        if (holding < 0.99f || free > 0.01f)
            Fail("the arm IK weights do not follow the holding hand: " + daggerIkNote);
        else if (!(off <= HoldSweep.MaxHandOff))
            Fail("the holding hand is off its grip: " + daggerIkNote);
    }

    /// <summary>vr.160's lethal checks on <paramref name="held"/> (route item <paramref name="name"/>): the first breach,
    /// or null. Each canUseOnFriend item runs through the hand-over decision <c>SocialHands.UpdateFeed</c> takes, offline
    /// with this item's classification: the cast itself needs a friend, and a squeeze on one would kill them.</summary>
    static string LethalBreach(
        Item held,
        string name,
        UseGesture got,
        bool lethal,
        bool mainUse,
        bool squeezeOnly
    )
    {
        bool named = Array.IndexOf(LethalRouteItems, name) >= 0;
        bool feedNamed = Array.IndexOf(LethalFeedItems, name) >= 0;
        bool dwellApplies = false;
        bool squeezeApplies = false;
        if (held.canUseOnFriend)
        {
            var over = new HandOver { SqueezeOnly = squeezeOnly };
            // 2 s resting in the zone with the trigger up, then a squeeze.
            for (int i = 0; i < 20; i++)
                dwellApplies |= over.Update(true, false, true, false, 0.1f) == HandOverState.Apply;
            squeezeApplies = over.Update(true, true, true, false, 0.1f) == HandOverState.Apply;
        }
        if (named && !lethal)
            return "not classified lethal";
        if (lethal && mainUse && got != UseGesture.Commune)
            return "a lethal use off the face gesture";
        // Not gated on canUseOnFriend: a dagger that stops reading as usable on a friend fails, not skips the proof.
        if (feedNamed && !squeezeOnly)
            return $"a lethal friend item is not squeeze-only (canUseOnFriend {held.canUseOnFriend})";
        // The expectation comes from the named list, not the classifier; the food and healing items are the controls.
        if (held.canUseOnFriend && dwellApplies == named)
            return named
                ? "a lethal item starts on a friend from the hand-over dwell"
                : "a harmless item waits for a squeeze on a friend";
        if (held.canUseOnFriend && !squeezeApplies)
            return "a squeeze does not use it on a friend";
        foreach (var a in held.GetComponents<ItemAction>())
            if (
                ItemGestures.KillsHolder(a)
                && (
                    a.OnSecondaryPressed
                    || a.OnSecondaryHeld
                    || a.OnSecondaryCastFinished
                    || a.OnSecondaryCancelled
                )
            )
                return "kills on the holder's own secondary use";
        return null;
    }

    /// <summary>What <see cref="TriggerAwayFromMouth"/> found, for the step's note.</summary>
    string mouthTriggerNote;

    /// <summary>
    /// Food or drink held at rest, away from the mouth, and the trigger squeezed: with <c>Interaction.TriggerEats</c>
    /// off (the default) it is not eaten (no cast: <c>Item.isUsingPrimary</c>, Item.cs:849-855), the hand gets one tick and
    /// the item's own plate comes back and says to hold it at the mouth (HeldGestures.MouthHint); nothing is drawn at the
    /// mouth. With the setting on, nothing is checked here. Sets <see cref="mouthTriggerNote"/>.
    /// </summary>
    IEnumerator TriggerAwayFromMouth(Item item, bool left)
    {
        if (!ItemGestures.TriggerRefused(item))
        {
            mouthTriggerNote = "trigger eats (Interaction.TriggerEats on, or no mouth route)";
            yield break;
        }
        // A player looks at the hand they squeeze (vr56: the ring drew 41 degrees off a level view).
        LookAtHand(left);
        yield return GlanceSettled(1f);
        // The plate the item came with goes first, or it would pass for this one.
        yield return WaitFor(() => !HeldPlate(out _), HeldHint.GiveUpSeconds + 0.5f);
        if (HeldPlate(out _))
        {
            Fail("setup: the held item's plate never went");
            yield break;
        }
        Affordance.ResetGate();
        float mark = CueMark();
        bool cast = false;
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        string reads = null;
        bool over = false;
        string atMouth = null;
        float end = Now + 0.6f;
        while (Now < end)
        {
            cast |= item != null && (item.isUsingPrimary || item.castProgress > 0f);
            yield return null;
            if (item != null && HeldPlate(out var plate))
            {
                reads = plate.Text;
                over |=
                    Array.IndexOf(reads.Split('\n'), "hold it at your mouth") > 0
                    && Vector3.Distance(plate.Anchor, item.Center()) <= 0.1f;
            }
            atMouth ??= DrawnAtMouth();
        }
        bool tick = CueLog.Capture.Hand(left).PulseAt >= mark;
        Script(left).Trigger = 0f;
        Script(left).TriggerTouch = false;
        yield return Wait(0.3f);
        Affordance.ResetGate();
        mouthTriggerNote =
            $"trigger away from the mouth: cast {cast}, tick {tick}, plate over the item '{reads?.Replace('\n', '/') ?? "none"}'";
        if (cast)
            Fail("the trigger ate it away from the mouth: " + mouthTriggerNote);
        else if (atMouth != null)
            Fail($"{atMouth} is drawn at the mouth: " + mouthTriggerNote);
        else if (!over || !tick)
            Fail("the item did not say to hold it at the mouth: " + mouthTriggerNote);
    }

    /// <summary>What stands within 0.2 m of the player's mouth, a plate, what it is about or a hover's ring; or null.</summary>
    static string DrawnAtMouth()
    {
        var mouth = HeldGestures.OwnMouth(VRRig.Instance.Head);
        for (var slot = HintSlot.RefusalLeft; slot <= HintSlot.Held; slot++)
            if (
                HintPlates.TryView(slot, out var view)
                && (
                    Vector3.Distance(view.Centre, mouth) < 0.2f
                    || Vector3.Distance(view.Anchor, mouth) < 0.2f
                )
            )
                return $"the {slot} plate";
        for (int h = 0; h < 2; h++)
            if (
                AffordanceRuntime.HoverDrawn(h == 0, out var reason, out var ring)
                && Vector3.Distance(ring, mouth) < 0.2f
            )
                return $"a {reason} ring";
        return null;
    }

    /// <summary>The mouth point interact.physical routes eating to, in tracking space (<see cref="MouthGesture"/>).</summary>
    static Vector3 MouthGoal() =>
        MouthGesture
            .MouthPoint(
                VRInput.HeadPosition.N(),
                VRInput.HeadRotation.N(),
                MouthGesture.DefaultOffset
            )
            .U();

    /// <summary>One frame of the scripted hand's 1.5 m/s approach to a tracking-space point.</summary>
    void ApproachHand(bool left, Vector3 tracking) =>
        SetHand(
            left,
            HandScript
                .Approach(Script(left).Position.N(), tracking.N(), 1.5f, Time.unscaledDeltaTime)
                .U()
        );

    /// <summary>The hand straight back to its rest beside the body, in one frame; <paramref name="lower"/> takes it
    /// a further <see cref="ReadLower"/> down to the waist.</summary>
    void PullAway(bool left, bool lower = false)
    {
        HeadFrame(out var head, out var forward, out var right);
        SetHand(
            left,
            Rest(head, forward, left ? -right : right).Position
                + Vector3.down * (lower ? ReadLower : 0f)
        );
    }

    /// <summary>How far below the rest a lowered book goes, metres. The read is judged on the book's middle, about
    /// 0.4 m up and in from the hand on the Book of Bones: with the hand only back at the rest the middle stayed within
    /// the read's 0.22 m exit, the read went on and no Cancel came (vr.165, run 18).</summary>
    const float ReadLower = 0.3f;

    /// <summary>interact.items' face spots in world space (HeldGestures: a book 0.35 m ahead of the eyes and 0.12 m
    /// below, a commune item 0.12 m ahead).</summary>
    static Vector3 FaceSpot(Transform head, bool read) => HeldGestures.FaceSpot(head, read);

    /// <summary>Tracking-space hand goal that puts the held item where HeldGestures measures it: a read by the book's
    /// middle (<see cref="HeldGestures.ItemMiddle"/>), aimed at <see cref="BookReadAim"/> (inside the read radius), so
    /// the hand lands one lead short of it, re-read each frame, within <see cref="HeadUseReach.Enter"/> as the read
    /// measures it (#229). A commune item by its nearest point, so the hand goes to the spot itself.</summary>
    static Vector3 FaceGoal(Item item, bool left, bool read)
    {
        var rig = VRRig.Instance;
        var hand = rig.Hand(left);
        if (read && item != null && hand != null)
        {
            // Placed as HeldGestures.FaceSpot places the read spot, so the aim is measured as the gesture measures it.
            var head = rig.Head.position;
            var aim = RealScale.World(BookReadAim(item, head, rig.Head.forward).U(), head);
            return rig.Origin.InverseTransformPoint(
                aim - (HeldGestures.ItemMiddle(item, hand, left) - hand.position)
            );
        }
        return rig.Origin.InverseTransformPoint(FaceSpot(rig.Head, read));
    }

    /// <summary>Where the read aims the held book's middle, real metres from the tracked <paramref name="eyes"/>. A book
    /// with book grips (ItemHoldInfo.IsBook) held by its edge has its middle at the open spread's centre, rigid to the
    /// hand: either hand half a spread (about 0.36 m drawn on the Book of Bones) beside it, the left as the right's
    /// mirror. Aimed <see cref="BookReadBack"/> short of the read spot and <see cref="BookReadUp"/>
    /// above it (0.072 m off, inside its 0.16 radius) with the width level along the head's right
    /// (<see cref="ReadTurn"/>), the read's reach (eye to the middle less its part along the book's width,
    /// HeldGestures.ReadHandToEyes) is about 0.30 m in either hand, inside <see cref="HeadUseReach.Enter"/>.
    /// Any other read: <see cref="RaisedRead.Aim"/>, above and beyond the spot.</summary>
    static System.Numerics.Vector3 BookReadAim(Item item, Vector3 eyes, Vector3 forward)
    {
        var info = HeldItemPoints.Info(item);
        if (info == null || !info.IsBook || info.Choice != 0)
            return RaisedRead.Aim(eyes.N(), forward.N());
        return ReadZone.Spot(eyes.N(), forward.N())
            - forward.N() * BookReadBack
            + System.Numerics.Vector3.UnitY * BookReadUp;
    }

    /// <summary>An edge-held book's middle aimed this far short of the read spot along the head's forward, metres.</summary>
    const float BookReadBack = 0.06f;

    /// <summary>... and this far above it, metres.</summary>
    const float BookReadUp = 0.04f;

    /// <summary>The scripted hand's turn for the read: an edge-held book (<see cref="BookReadAim"/>) turned so its
    /// drawn width axis runs level along the head's right in either hand, so each hand sits beside the page on its own
    /// side (#221); any other read lays the drawn middle's lead along
    /// <see cref="RaisedRead.Lead"/>, tilted up and across (#229). The hand has been still since it closed on the book,
    /// so the drawn points belong to the present turn.</summary>
    Quaternion ReadTurn(Item item, bool left)
    {
        var rig = VRRig.Instance;
        var hand = rig.Hand(left);
        if (item == null || hand == null)
            return Script(left).Rotation;
        HeadFrame(out _, out var forward, out var right);
        var info = HeldItemPoints.Info(item);
        if (info != null && info.IsBook && info.Choice == 0)
        {
            var p = info.HoldPivot(left);
            if (
                BookGrip.TryGet(item.name, out var entry)
                && HeldItemPoints.World(item, hand, left, p, out var a)
                && HeldItemPoints.World(item, hand, left, p + entry.U.U(), out var b)
            )
                return Quaternion.FromToRotation(rig.Origin.InverseTransformVector(b - a), right)
                    * Script(left).Rotation;
            return Script(left).Rotation;
        }
        var lead = rig.Origin.InverseTransformVector(
            HeldGestures.ItemMiddle(item, hand, left) - hand.position
        );
        var outward = left ? -right : right;
        return lead.sqrMagnitude > 1e-6f
            ? Quaternion.FromToRotation(lead, RaisedRead.Lead(forward.N(), outward.N()).U())
                * Script(left).Rotation
            : Script(left).Rotation;
    }

    /// <summary>Highest cast progress <see cref="FaceCastUntil"/> saw.</summary>
    float faceProgress;

    /// <summary><see cref="HeldGestures.AtFace"/> was on during <see cref="FaceCastUntil"/>.</summary>
    bool faceSeen;

    /// <summary>The danger warning (<see cref="CueFeel.Danger"/>) came as the face hold started.</summary>
    bool faceDanger;

    /// <summary>What <see cref="FaceCastUntil"/>'s hold saw, so a missed cast names its cause (#198): the closest
    /// <see cref="HeldGestures.FaceDistance"/>, whether <see cref="HeldGestures.FaceContact"/> came, the highest
    /// <see cref="HeldGestures.FaceDwellFraction"/> and whether <see cref="HeldGestures.FacePutAway"/> came.</summary>
    float faceClosest;

    /// <inheritdoc cref="faceClosest"/>
    bool faceContactSeen;

    /// <inheritdoc cref="faceClosest"/>
    float faceDwellPeak;

    /// <inheritdoc cref="faceClosest"/>
    bool facePutAwaySeen;

    /// <summary>Holding hand to eyes during <see cref="FaceCastUntil"/>, tracking metres (<see cref="HeadUseReach"/>,
    /// #229): the closest, and the farthest while <see cref="HeldGestures.AtFace"/> was on (0 if never).</summary>
    float faceHandClosest;

    /// <inheritdoc cref="faceHandClosest"/>
    float faceHandOn;

    /// <summary><see cref="faceHandClosest"/> is the read's own reach (HeldGestures.ReadHandToEyes: an edge-held
    /// book's eye to its middle less its part along the book's width), not the bare distance.</summary>
    bool faceReadReach;

    /// <summary>The hand-to-eyes part of the vr.164 and vr.165 notes: for a read, the read reach (the bare distance
    /// for any but an edge-held book).</summary>
    string FaceHandNote =>
        F(
            $"hand {faceHandOn:0.000} m from the eyes {(faceReadReach ? "(read reach) " : "")}while on, closest {faceHandClosest:0.000} (reach {HeadUseReach.Enter:0.00}/{HeadUseReach.Exit:0.00})"
        );

    /// <summary>How long the read's open window is sampled (<see cref="FaceCastUntil"/>'s openFor), seconds:
    /// BookOfBonesOpen runs 1.98 s.</summary>
    const float ReadOpenSeconds = 2f;

    /// <summary>BookOfBonesOpen's length, seconds (docs/research/book-grips.md), for the note's unsampled tail.</summary>
    const float BookOfBonesClip = 1.98f;

    /// <summary>The cast the read is pulled away at, at the latest, to sample the open window: a finished Book of
    /// Bones makes a skeleton (Action_BecomeSkeleton.cs:7).</summary>
    const float ReadOpenSafe = 0.85f;

    /// <summary>How far past <see cref="ReadZone.Radius"/> the read's contact holds, metres (HeldGestures.ReadExit).</summary>
    const float ReadOpenExit = 0.06f;

    /// <summary>Seconds of the open window <see cref="FaceCastUntil"/> sampled, the largest
    /// <see cref="HeldGestures.FaceDistance"/> in them, whether the read stayed under way (<c>isUsingPrimary</c>)
    /// through every one of them, and whether the cast's safety stop cut the window short.</summary>
    float faceOpenSeconds;

    /// <inheritdoc cref="faceOpenSeconds"/>
    float faceOpenMax;

    /// <inheritdoc cref="faceOpenSeconds"/>
    bool faceOpenHeld;

    /// <inheritdoc cref="faceOpenSeconds"/>
    bool faceOpenCut;

    /// <summary>Carries the held item to its face spot and holds it there until the cast (<c>Item.castProgress</c>,
    /// Item.cs:344) passes <paramref name="stopAt"/>, then pulls the hand away in that same frame, long before the
    /// cast could finish (a finished Cursed Skull kills, Action_Die.cs:7; a finished Book of Bones makes a skeleton,
    /// Action_BecomeSkeleton.cs:7). Sets <see cref="faceProgress"/> and <see cref="faceSeen"/>. With
    /// <paramref name="openFor"/>, it holds on past <paramref name="stopAt"/> until that many seconds have passed since
    /// the use got under way (the read opens the Book of Bones, Action_BookOfBonesAnim.cs:16-26), sampling
    /// <see cref="faceOpenSeconds"/> and its kin every frame, but never past <see cref="ReadOpenSafe"/>.</summary>
    IEnumerator FaceCastUntil(
        Item item,
        bool left,
        bool read,
        float stopAt,
        bool trace = false,
        float openFor = 0f
    )
    {
        var c = Character.localCharacter;
        faceProgress = 0f;
        faceSeen = false;
        faceDanger = false;
        faceHandClosest = float.PositiveInfinity;
        faceHandOn = 0f;
        faceReadReach = read && HeldItemPoints.Info(item) is { IsBook: true };
        faceOpenSeconds = 0f;
        faceOpenMax = 0f;
        faceOpenHeld = true;
        faceOpenCut = false;
        float openFrom = -1f;
        var rig = VRRig.Instance;
        float dangerMark = CueMark();
        faceClosest = float.PositiveInfinity;
        faceContactSeen = false;
        faceDwellPeak = 0f;
        facePutAwaySeen = false;
        float end = Now + GameTiming.Budget(GameTiming.UseSeconds(item) * stopAt, 2f) + openFor;
        // #198: the read's goal leads the hand by the book (hand.rotation times a game-sized offset), and SetHand
        // re-aims the hand from the head each frame. At rig x0.91 that put the hand almost under the eyes, where the
        // aim is near-degenerate, so the goal chased itself and the 0.05 m dwell never held. As the drink does: the
        // head looks ahead and the hand keeps the turn it starts with.
        // #229: that turn lays the lead along RaisedRead.Lead, so the hand sits out to its side within reach.
        if (read)
        {
            EndGlance();
            HoldTurn(left, ReadTurn(item, left));
        }
        bool KeepHolding() =>
            item.castProgress < stopAt
            || (
                openFor > 0f
                && item.castProgress < ReadOpenSafe
                && (openFrom < 0f || Now - openFrom < openFor)
            );
        while (Now < end && item != null && c.data.currentItem == item && KeepHolding())
        {
            ApproachHand(left, FaceGoal(item, left, read));
            if (openFor > 0f)
            {
                if (openFrom < 0f && item.isUsingPrimary)
                    openFrom = Now;
                if (openFrom >= 0f && Now - openFrom < openFor)
                {
                    faceOpenSeconds = Now - openFrom;
                    faceOpenMax = Mathf.Max(faceOpenMax, HeldGestures.FaceDistance);
                    faceOpenHeld &= item.isUsingPrimary;
                }
            }
            faceSeen |= HeldGestures.AtFace;
            faceProgress = Mathf.Max(faceProgress, item.castProgress);
            faceClosest = Mathf.Min(faceClosest, HeldGestures.FaceDistance);
            faceContactSeen |= HeldGestures.FaceContact;
            faceDwellPeak = Mathf.Max(faceDwellPeak, HeldGestures.FaceDwellFraction);
            facePutAwaySeen |= HeldGestures.FacePutAway;
            // As the read measures it (HeldGestures.ReadHandToEyes): an edge-held book's reach runs to its middle.
            float handEyes = read
                ? HeldGestures.ReadHandToEyes(rig, left, item)
                : HeldGestures.HandToEyes(left);
            faceHandClosest = Mathf.Min(faceHandClosest, handEyes);
            if (HeldGestures.AtFace)
                faceHandOn = Mathf.Max(faceHandOn, handEyes);
            yield return null;
        }
        // The pull-away lowers the book as before, aimed from the head.
        if (read)
            FreeTurn(left);
        if (item != null)
            faceProgress = Mathf.Max(faceProgress, item.castProgress);
        faceOpenCut = openFor > 0f && item != null && item.castProgress >= ReadOpenSafe;
        faceDanger = CueLog.Capture.Felt(left, CueFeel.Danger, dangerMark, out _);
        facePullMark = CueMark();
        PullAway(left, lower: read);
        faceCastAfter = faceProgress;
        if (trace)
            StartCoroutine(TraceFaceRelease(item));
        yield return PullClear(item, left, read);
    }

    /// <summary>The cue clock at the pull-away: the Cancel is judged from here, not from the end of
    /// <see cref="PullClear"/>.</summary>
    float facePullMark;

    /// <summary>The held item to face spot distance once <see cref="PullClear"/> ended, real metres.</summary>
    float facePulledTo;

    /// <summary>
    /// #198: the hand back at the rest left a Cursed Skull 0.178 m from the face spot at rig x0.91 (contact ends past
    /// 0.200) against 0.209 m at x1.03. The rest and the spot are real metres, the item is game-sized: as the world
    /// scale grows it reaches farther toward the eyes in real metres. So the hand goes on, level and straight out from
    /// the spot (never down into the hips, where a lowered book's read ends for other reasons), until
    /// <see cref="HeldGestures.FaceDistance"/> is <see cref="PullMargin"/> past contact's end, or fails after
    /// <see cref="PullSeconds"/>. Sets <see cref="facePulledTo"/>.
    /// </summary>
    IEnumerator PullClear(Item item, bool left, bool read)
    {
        var c = Character.localCharacter;
        float end = Now + PullSeconds;
        int moved = Time.frameCount;
        facePulledTo = HeldGestures.FaceDistance;
        while (item != null && c.data.currentItem == item)
        {
            // HeldGestures sees a scripted move two frames on (#198 trace: the rest showed at +2): judge and push on
            // a reading taken after the last move only.
            if (Time.frameCount - moved >= 2)
            {
                facePulledTo = HeldGestures.FaceDistance;
                float want = HeldGestures.FaceReach + PullMargin;
                if (facePulledTo > want)
                    yield break;
                if (Now >= end)
                {
                    Fail(
                        F(
                            $"the pull-away left {item.name} {facePulledTo:0.000} m from the face spot after {PullSeconds:0.0} s, short of {want:0.000} (contact ends past {HeldGestures.FaceReach:0.000})"
                        )
                    );
                    yield break;
                }
                var rig = VRRig.Instance;
                var spot = rig.Origin.InverseTransformPoint(FaceSpot(rig.Head, read));
                var hand = Script(left).Position;
                SetHand(left, hand + Flat(hand - spot) * (want - facePulledTo + 0.02f));
                moved = Time.frameCount;
            }
            yield return null;
        }
    }

    /// <summary>How far past the face contact's end <see cref="PullClear"/> takes the item, real metres.</summary>
    const float PullMargin = 0.1f;

    /// <summary>Longest <see cref="PullClear"/> pulls, well inside the Cancel's 1.0 s window.</summary>
    const float PullSeconds = 0.5f;

    /// <summary>Highest cast progress seen from the pull-away on (<see cref="TraceFaceRelease"/>).</summary>
    float faceCastAfter;

    /// <summary>#198: once the cast hand pulls away, one line per frame until the game's primary is let go (or
    /// <see cref="FaceTraceSeconds"/>), naming every writer that could still hold it: the face hold and its dwell,
    /// the trigger, the mouth, GestureRequests and the primary edge they feed.</summary>
    IEnumerator TraceFaceRelease(Item item)
    {
        var c = Character.localCharacter;
        float t0 = Now;
        int f0 = Time.frameCount;
        while (true)
        {
            float cast = item != null ? item.castProgress : -1f;
            faceCastAfter = Mathf.Max(faceCastAfter, cast);
            bool pressed = c.input.usePrimaryIsPressed;
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] face release f{Time.frameCount} (+{Time.frameCount - f0}) t+{Now - t0:0.000} s: cast {cast:0.000}, item {HeldGestures.FaceDistance:0.000} m from the spot (contact ends past {HeldGestures.FaceReach:0.000}), contact {HeldGestures.FaceContact}, AtFace {HeldGestures.AtFace}, dwell {HeldGestures.FaceDwellFraction:0.00}, TakesHeld {HeldGestures.FacePutAway}, GestureRequests.PrimaryHeld {GestureRequests.PrimaryHeld}, PrimaryEdge.Held {PhysicalInteraction.PrimaryEdgeHeld}, primaryDown {PhysicalInteraction.PrimaryDown}, atMouth {PhysicalInteraction.PrimaryAtMouth}, usePrimaryIsPressed {pressed}"
                )
            );
            if (
                item == null
                || (!pressed && !PhysicalInteraction.PrimaryEdgeHeld)
                || Now - t0 >= FaceTraceSeconds
            )
                yield break;
            yield return null;
        }
    }

    const float FaceTraceSeconds = 1.5f;

    /// <summary>Skips a face step when a feature it needs is off. True when it can run.</summary>
    bool FaceReady(bool read)
    {
        if (!Affordance.Enabled)
            stepSkip = "ui.affordance not installed";
        else if (!ItemGestures.Installed)
            stepSkip = "interact.items not installed";
        else if (
            read
                ? !ItemGesturesConfig.Instance.ReadAtFace
                : !ItemGesturesConfig.Instance.CommuneAtFace
        )
            stepSkip = (read ? "ReadAtFace" : "CommuneAtFace") + " is off";
        return stepSkip == null;
    }

    /// <summary>interact.physical's mouth zone sizes (<see cref="MouthGesture"/> defaults), real metres.</summary>
    static readonly MouthGesture MouthZone = new();

    /// <summary>Tracking-space hand goal that puts <paramref name="itemPoint"/> (a world point on the held item, read
    /// each frame) on the mouth interact.physical measures, in real metres below the eyes.</summary>
    static Vector3 MouthGoal(bool left, Vector3 itemPoint)
    {
        var rig = VRRig.Instance;
        return rig.Origin.InverseTransformPoint(
            WorldMouth() - (itemPoint - rig.Hand(left).position)
        );
    }

    /// <summary>The mouth interact.physical routes to, in the world.</summary>
    static Vector3 WorldMouth()
    {
        var head = VRRig.Instance.Head;
        return RealScale.World(
            MouthGesture
                .MouthPoint(head.position.N(), head.rotation.N(), MouthGesture.DefaultOffset)
                .U(),
            head.position
        );
    }

    /// <summary>A held drink's base: the middle of its drawn bounds' bottom, opposite its opening.</summary>
    static Vector3 DrinkBase(Item item, Transform hand, bool left)
    {
        var info = HeldItemPoints.Info(item);
        if (info == null)
            return hand.position;
        var b = (info.BoundsMin + info.BoundsMax) * 0.5f;
        b.y = info.BoundsMin.y;
        return HeldItemPoints.World(item, hand, left, b, out var p) ? p : hand.position;
    }

    /// <summary>vr.161: a drink raised to the mouth by its base, its opening a bottle's length away, is not drunk
    /// (the whole-item rule drank here); raised by its opening (<see cref="HeldItemPoints.Opening"/>) it is drunk
    /// through its cast (<c>lastFinishedCast</c>, Item.cs:272): the status it cures (Poison for the Antidote,
    /// <c>Action_ModifyStatus</c>, Action_ModifyStatus.cs:21, set up with <c>AddStatus</c>,
    /// CharacterAfflictions.cs:712) falls, and no refusal cue fires. The Antidote, then the Cure-All (both held by
    /// the neck), each in the right hand, then the left.</summary>
    IEnumerator DrinkStep(Item prefab)
    {
        if (!InteractConfig.Instance.EatAtMouth)
        {
            stepSkip = "EatAtMouth is off";
            yield break;
        }
        var cureAll = FindItem(SandboxActions.Items, "Cure-All");
        if (cureAll == null)
        {
            Fail("no item matching 'Cure-All' in the item database");
            yield break;
        }
        var notes = new List<string>();
        foreach (var drink in new[] { prefab, cureAll })
        {
            for (int h = 0; h < 2; h++)
            {
                if (notes.Count > 0)
                {
                    // The last pass's drink (or its empty bottle) goes, and the hands start again from the rest.
                    yield return ReleaseHeld();
                    BeginHands();
                    yield return Wait(0.3f);
                }
                yield return DrinkPass(drink, h == 1, notes);
                if (!stepOk)
                {
                    if (notes.Count > 0)
                        failNote += "; passed before: " + string.Join("; ", notes);
                    yield break;
                }
            }
        }
        Note(string.Join("; ", notes));
    }

    /// <summary>One <see cref="DrinkStep"/> pass: <paramref name="prefab"/> given and moved to the asked hand.</summary>
    IEnumerator DrinkPass(Item prefab, bool left, List<string> notes)
    {
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        if (LocalHold.ItemInLeftHand != left)
        {
            // The hand change moves no hand, as vr.504's does: an arrival there, like the give.
            LocalHold.ItemInLeftHand = left;
            PhysicalInteraction.ItemArrived(left);
            yield return Wait(0.8f);
        }
        var c = Character.localCharacter;
        var item = HeldItem();
        string who = $"{prefab.name} {(left ? "left" : "right")}";
        if (item == null)
        {
            Fail($"{who}: the drink left the hand before the pass");
            yield break;
        }
        if (!StatusEffect(item, out var status, out float change) || change >= 0f)
        {
            Fail($"{who} lowers no status (Action_ModifyStatus), nothing to measure");
            yield break;
        }
        if (!ItemGestures.AtMouth(item))
        {
            Fail($"{who} routes to {ItemGestures.UseOf(item)}, not to the mouth");
            yield break;
        }
        yield return GripForUse(left);
        yield return TriggerAwayFromMouth(item, left);
        if (!stepOk)
            yield break;
        string triggerNote = mouthTriggerNote;
        var rig = VRRig.Instance;

        // The base at the mouth for the mouth dwell and a whole cast: no cast while the opening stays clear.
        float baseGap = float.MaxValue;
        float openingGap = float.MaxValue;
        bool baseCast = false;
        float baseEnd = Now + GameTiming.UseSeconds(item) + 1f;
        // The base at the mouth puts the hand at the eyes, where the glance toward it and SetHand's turn away from the
        // head flip frame to frame and swing the base and the mouth about (run 7: 0.14 m at best, hand 5 cm over the
        // eyes): the head looks ahead and the hand keeps the turn it starts with, so the goal holds still.
        EndGlance();
        HoldTurn(left, Script(left).Rotation);
        while (Now < baseEnd && item != null && c.data.currentItem == item)
        {
            var hand = rig.Hand(left);
            var mouth = WorldMouth();
            var bottom = DrinkBase(item, hand, left);
            ApproachHand(left, MouthGoal(left, bottom));
            float opening = RealScale.Real(
                Vector3.Distance(HeldItemPoints.Opening(item, hand, left), mouth)
            );
            openingGap = Mathf.Min(openingGap, opening);
            baseGap = Mathf.Min(baseGap, RealScale.Real(Vector3.Distance(bottom, mouth)));
            // A cast with the opening inside the exit radius is a right drink on the way in, not the base's.
            baseCast |=
                opening > MouthZone.ExitRadius && (item.isUsingPrimary || item.castProgress > 0f);
            yield return null;
        }
        FreeTurn(left);
        PullAway(left);
        yield return Wait(0.5f);
        var baseNote =
            $"base at the mouth: nearest {baseGap:0.00} m, opening nearest {openingGap:0.00} m, cast {baseCast}";
        if (baseCast)
        {
            Fail($"{who} drunk by its base: " + baseNote);
            yield break;
        }
        if (baseGap > MouthZone.Radius)
        {
            Fail($"{who}: the base never reached the mouth, nothing judged: " + baseNote);
            yield break;
        }
        if (item == null || c.data.currentItem != item)
        {
            Fail($"{who} left the hand with its base at the mouth: " + baseNote);
            yield break;
        }

        var afflictions = c.refs.afflictions;
        SandboxActions.AddStatus(status, Mathf.Min(0.5f, -change));
        float before = afflictions.GetCurrentStatus(status);
        float finishedBefore = item.lastFinishedCast;
        float useTime = GameTiming.UseSeconds(item);
        float quietFrom = CueMark();
        float progress = 0f;
        bool drunk = false;
        float consumedBefore = c.data.lastConsumedItem;
        float drinkHand = float.PositiveInfinity;
        // The opening at the lips as a player drinks: the bottle tipped so its opening points back and up at the
        // mouth, the hand ahead of and under it, head level. Re-aimed from the head every frame, the opening swung
        // about the mouth and never rested there (issue #16: cast False).
        TipOpeningToMouth(item, left);
        // The item's own use time after up to 3 s bringing it to the mouth.
        float end = Now + GameTiming.Budget(useTime, 3f);
        while (Now < end)
        {
            // Drunk is the game's own finish: the cast completing or the consume stamp (CharacterData.cs:170). An
            // item that merely left the hand (dropped, thrown) is not drunk.
            if (
                (item != null && item.lastFinishedCast > finishedBefore)
                || c.data.lastConsumedItem != consumedBefore
            )
            {
                drunk = true;
                break;
            }
            if (item == null || c.data.currentItem != item)
                break;
            ApproachHand(left, MouthGoal(left, HeldItemPoints.Opening(item, rig.Hand(left), left)));
            progress = Mathf.Max(progress, item.castProgress);
            drinkHand = Mathf.Min(drinkHand, HeldGestures.HandToEyes(left));
            yield return null;
        }
        FreeTurn(left);
        PullAway(left);
        yield return ExpectNoCue(left, quietFrom, 0f);
        yield return Wait(0.5f);
        float after = afflictions.GetCurrentStatus(status);
        var note =
            $"{who}: {triggerNote}; {baseNote}; by the opening drunk {drunk}, cast progress {progress:0.00} of {useTime:0.0} s, {status} {before:0.00} -> {after:0.00} (item changes it by {change:+0.00;-0.00}), hand {drinkHand:0.000} m from the eyes (a drink has no hand rule)";
        if (!drunk)
            Fail(
                (
                    c.data.currentItem == null
                        ? "the drink left the hand without being drunk: "
                        : "not drunk at the mouth: "
                ) + note
            );
        // Half the amount: statuses creep between the reads, and the start value caps a large change.
        else if (before - after < Mathf.Min(-change, before) * 0.5f)
            Fail($"drunk but {status} did not fall: " + note);
        else
            notes.Add(note);
    }

    /// <summary>Holds the drink hand turned so the held drink's opening (<see cref="HeldItemPoints.Opening"/>) points
    /// from the hand back and up toward the face: the world turn that takes the opening's present direction there,
    /// applied on top of the hand's turn.</summary>
    void TipOpeningToMouth(Item item, bool left)
    {
        var rig = VRRig.Instance;
        var hand = rig.Hand(left);
        var lead = HeldItemPoints.Opening(item, hand, left) - hand.position;
        HeadFrame(out _, out var ahead, out _);
        var toLips = (Vector3.up * 0.5f - ahead).normalized;
        var origin = rig.Origin.rotation;
        var tip =
            lead.sqrMagnitude > 1e-6f
                ? Quaternion.FromToRotation(lead, toLips)
                : Quaternion.identity;
        HoldTurn(left, Quaternion.Inverse(origin) * tip * origin * Script(left).Rotation);
    }

    /// <summary>vr.162: a build item (Checkpoint Flag) held at the mouth for longer than its use time starts no cast
    /// (<c>Item.isUsingPrimary</c>, Item.cs:301; <c>castProgress</c>, Item.cs:344) and stays in hand: builds go to
    /// the hand-aimed preview, never the mouth.</summary>
    IEnumerator NotAtMouthStep(Item prefab)
    {
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        var item = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        var route = ItemGestures.UseOf(item);
        yield return GripTo(left, 1f, 0.1f);
        // Bringing it up, the mouth dwell, then a whole cast and more.
        float hold = GameTiming.UseSeconds(item) + 1f;
        bool used = false;
        float progress = 0f;
        float end = Now + hold;
        while (Now < end && item != null && c.data.currentItem == item)
        {
            ApproachHand(left, MouthGoal());
            used |= item.isUsingPrimary;
            progress = Mathf.Max(progress, item.castProgress);
            yield return null;
        }
        bool kept = item != null && c.data.currentItem == item;
        PullAway(left);
        var note =
            $"{prefab.name} ({route}) at the mouth {hold:0.0} s: use started {used}, cast progress {progress:0.00}, still held {kept}";
        if (used || progress > 0f)
            Fail("a build started at the mouth: " + note);
        else if (!kept)
            Fail("left the hand at the mouth: " + note);
        else
            Note(note);
    }

    /// <summary>vr.163: a Checkpoint Flag aimed with the holding hand at open sky is refused on the trigger
    /// (OutOfReach, ring only: <c>Constructable.CurrentHitIsValid</c>, Constructable.cs:137-148,
    /// measured along the hand aim); aimed at ground in reach, where the game's preview check passes
    /// (<c>overrideUsability</c>, Constructable.cs:62-69), holding the trigger through its use time builds a flag
    /// (<c>FinishConstruction</c>, Constructable.cs:158-191; <c>CheckpointFlag.Initialize</c>,
    /// CheckpointConstructable.cs:7-10) and the item leaves the hand (Constructable.cs:185-190).</summary>
    IEnumerator BuildStep(Item prefab)
    {
        if (!Affordance.Enabled)
        {
            stepSkip = "ui.affordance not installed";
            yield break;
        }
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        var item = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        var build = item.GetComponent<Constructable>();
        if (build == null)
        {
            Fail(item.name + " has no Constructable");
            yield break;
        }
        yield return GripTo(left, 1f, 0.1f);
        HeadFrame(out var head, out var forward, out _);
        // Held out as a player aims, 0.45 m ahead: nearer, the plate over the item reads too far off the hand
        // (CueLayout.MaxOffDegrees).
        SetHand(left, head + forward * 0.45f + Vector3.down * 0.15f);
        yield return AimHeld(c, left, SkyPitches, SkyYaws, () => OpenSky(true));
        if (!aimFound)
        {
            Fail("no aim free of terrain for the refusal");
            yield break;
        }
        yield return PressAndExpect(left, DenyReason.OutOfReach);
        string refusal = "aimed at the sky: " + stepNote;
        stepNote = null;
        yield return AimHeld(
            c,
            left,
            BuildPitches,
            AllYaws,
            () => item != null && item.CanUsePrimary() && build.currentPreview != null
        );
        if (!aimFound)
        {
            Fail(
                $"no ground within {build.maxConstructDistance:0.0} m that the build would take; {refusal}"
            );
            yield break;
        }
        var flags = Ids<CheckpointFlag>();
        float quietFrom = CueMark();
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        float useTime = GameTiming.UseSeconds(item);
        float progress = 0f;
        CheckpointFlag flag = null;
        float end = Now + GameTiming.Budget(useTime, 1f);
        while (Now < end && (flag = Fresh<CheckpointFlag>(flags)) == null)
        {
            if (item != null)
                progress = Mathf.Max(progress, item.castProgress);
            yield return null;
        }
        if (flag != null)
            spawned.Add(flag.gameObject);
        yield return ExpectNoCue(left, quietFrom, 0f);
        Script(left).Trigger = 0f;
        Script(left).TriggerTouch = false;
        yield return Wait(0.3f);
        bool gone = item == null || HeldItem() != item;
        var note =
            $"{prefab.name}: build progress {progress:0.00} of {useTime:0.0} s, flag {(flag != null ? Vector3.Distance(flag.transform.position, c.Center).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " m from the body" : "none")}, item left the hand {gone}; {refusal}";
        if (flag == null)
            Fail("no checkpoint flag built: " + note);
        else if (!gone)
            Fail("built but the item stayed in hand: " + note);
        else
            Note(note);
    }

    /// <summary>
    /// vr.164: a Cursed Skull (Commune: <c>Action_Die</c>, Action_Die.cs:7) refuses the bare trigger with the danger
    /// cue and starts no cast (<c>Item.isUsingPrimary</c>, Item.cs:301); held eye to eye its cast runs
    /// (<c>castProgress</c>, Item.cs:344) with the progress feel and <see cref="HeldGestures.AtFace"/>; pulled away
    /// at 0.4 it is called off (<c>CancelUsePrimary</c> on release, CharacterItems.cs:209-211, Item.cs:918) with the
    /// cancel feel, the player alive (<c>CharacterData.dead</c>, CharacterData.cs:336) and the skull still held.
    /// The cast is never let near 1.
    /// </summary>
    IEnumerator CommuneGuardStep(Item prefab)
    {
        if (!FaceReady(read: false))
            yield break;
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        var item = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        float useTime = GameTiming.UseSeconds(item);
        var route = ItemGestures.UseOf(item);
        if (route != UseGesture.Commune)
        {
            Fail($"{item.name} routes to {route}, not Commune");
            yield break;
        }
        if (useTime < MinCancelSeconds)
        {
            stepSkip = $"{item.name}'s cast ({useTime:0.00} s) is too short to stop safely";
            yield break;
        }
        yield return GripForUse(left);

        // The bare trigger: refused at the hand, and released at once should a cast start anyway.
        Affordance.ResetGate();
        float mark = CueMark();
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        bool Casting() => item.isUsingPrimary || item.castProgress > 0f;
        float until = Now + 1f;
        while (
            Now < until
            && !Casting()
            && !CueLog.Capture.Fired(left, DenyReason.DangerSoon, mark, out _)
        )
            yield return null;
        // A moment longer: the refused press must still start nothing.
        until = Now + 0.3f;
        while (Now < until && !Casting())
            yield return null;
        bool castOnTrigger = Casting();
        Script(left).Trigger = 0f;
        yield return ExpectCue(left, DenyReason.DangerSoon, mark, within: 0f);
        string triggerCue = cueNote ?? "no cue";
        yield return Wait(0.3f);
        if (castOnTrigger)
        {
            Fail($"the bare trigger started {item.name}'s cast; trigger cue: {triggerCue}");
            yield break;
        }

        // Eye to eye: the cast runs; pulled away at 0.4 it is called off.
        float faceMark = CueMark();
        yield return FaceCastUntil(item, left, read: false, 0.4f, trace: true);
        yield return ExpectFeel(left, CueFeel.Cancel, facePullMark, 1f);
        yield return ExpectFeel(left, CueFeel.Progress, faceMark, 0f);
        yield return Wait(0.3f);
        bool kept = item != null && c.data.currentItem == item;
        var note =
            $"{prefab.name}: trigger refused ({triggerCue}); eye to eye AtFace {faceSeen}, cast {faceProgress:0.00} of {useTime:0.0} s, {faceCastAfter:0.00} at most after the pull-away, pulled to {facePulledTo:0.000} m from the face spot (contact ends past {HeldGestures.FaceReach:0.000}), {FaceHandNote}: alive {!c.data.dead}, still held {kept}";
        // A missed cancel feel failed the step already: its note carries the cast too (#198).
        if (!stepOk)
            Note(note);
        else if (faceProgress < 0.4f)
            Fail("the cast did not run eye to eye: " + note);
        else if (Affordance.Enabled && !faceDanger)
            Fail("no danger warning as the face hold started: " + note);
        else if (!faceSeen)
            Fail("HeldGestures.AtFace never set: " + note);
        else if (c.data.dead)
            Fail("died: " + note);
        else if (!kept)
            Fail("the skull left the hand: " + note);
        else
            Note(note);
    }

    /// <summary>vr.165: a Book of Bones (<c>ItemTags.BookOfBones</c>, Item.cs:31) held by its edge in front of the eyes
    /// runs its cast (<c>castProgress</c>, Item.cs:344) with <see cref="HeldGestures.AtFace"/>; the read opens the book
    /// (Action_BookOfBonesAnim.cs:16-26), and through the first <see cref="ReadOpenSeconds"/> of it (cut to
    /// <see cref="ReadOpenSafe"/> of the cast, the hold's safety stop) the read point
    /// stays within the read's contact (<see cref="HeldGestures.FaceDistance"/> under <c>ReadZone.Radius</c> +
    /// <see cref="ReadOpenExit"/> every frame) and the read stays under way, since the open centre is rigid to the
    /// hand (ItemHoldInfo.Middle). Lowered after that (at 0.3 at the earliest) it is called off
    /// (<c>CancelUsePrimary</c>, Item.cs:918) with the cancel feel, the player not a skeleton
    /// (<c>CharacterData.isSkeleton</c>, CharacterData.cs:308, set by Action_BecomeSkeleton.cs:7) and the book
    /// still held. In the right hand, then the left, the same clauses each, one note per hand: the left holds the book
    /// as the right hand's mirror and reads at the same reach (#221, #185).</summary>
    IEnumerator ReadCancelStep(Item prefab)
    {
        if (!FaceReady(read: true))
            yield break;
        var notes = new List<string>();
        for (int h = 0; h < 2; h++)
        {
            bool left = h == 1;
            if (h > 0)
            {
                // The right pass's book goes, and the hands start again from the rest.
                yield return ReleaseHeld();
                BeginHands();
                yield return Wait(0.3f);
            }
            stepNote = null;
            yield return ReadCancelIn(prefab, left);
            if (!stepOk)
            {
                failNote =
                    $"{Side(left)} hand: {failNote}"
                    + (notes.Count > 0 ? "; passed before: " + string.Join("; ", notes) : "");
                yield break;
            }
            if (stepSkip != null)
            {
                stepSkip = $"{Side(left)} hand: {stepSkip}";
                yield break;
            }
            notes.Add($"{Side(left)}: {stepNote}");
        }
        stepNote = string.Join("; ", notes);
    }

    /// <summary>One <see cref="ReadCancelStep"/> pass: the book given and moved to the <paramref name="left"/> hand,
    /// as vr.161's drink pass does.</summary>
    IEnumerator ReadCancelIn(Item prefab, bool left)
    {
        var c = Character.localCharacter;
        if (c.data.isSkeleton)
        {
            SetupSkip("the player is already a skeleton");
            yield break;
        }
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        if (LocalHold.ItemInLeftHand != left)
        {
            LocalHold.ItemInLeftHand = left;
            PhysicalInteraction.ItemArrived(left);
            yield return Wait(0.8f);
        }
        var item = HeldItem();
        if (item == null)
        {
            Fail("the book left the hand before the pass");
            yield break;
        }
        // An edge-held book reads by its own reach; a tray hold would measure the bare distance and prove nothing.
        var info = HeldItemPoints.Info(item);
        if (info != null && info.IsBook && info.Choice != 0)
        {
            Fail($"{item.name} is held on its tray (choice {info.Choice}), not by its edge");
            yield break;
        }
        float useTime = GameTiming.UseSeconds(item);
        if (useTime < MinCancelSeconds)
        {
            stepSkip = $"{item.name}'s cast ({useTime:0.00} s) is too short to stop safely";
            yield break;
        }
        bool canUse = item.CanUsePrimary();
        yield return GripTo(left, 1f, 0.1f);
        yield return FaceCastUntil(item, left, read: true, 0.3f, openFor: ReadOpenSeconds);
        // No cast, nothing to cancel: let the checks below name why (run 17 reported only the missing Cancel).
        if (faceSeen)
            yield return ExpectFeel(left, CueFeel.Cancel, facePullMark, 1f);
        yield return Wait(0.3f);
        bool kept = item != null && c.data.currentItem == item;
        // Run 18: the read went on after the hand came back to the rest, 1.3 s short of a skeleton.
        bool reading = item != null && item.isUsingPrimary;
        var note =
            $"{prefab.name} ({ItemGestures.UseOf(item)}, usable {canUse}): AtFace {faceSeen}, cast {faceProgress:0.00} of {useTime:0.0} s, hold closest {faceClosest:0.000} m, contact {faceContactSeen}, dwell peak {faceDwellPeak:0.00}, put away {facePutAwaySeen}, lowered to {facePulledTo:0.000} m from the read spot (contact ends past {HeldGestures.FaceReach:0.000}), {FaceHandNote}, open window {faceOpenSeconds:0.00} s with the read point at most {faceOpenMax:0.000} m from the spot (under way throughout {faceOpenHeld}{(faceOpenCut ? ", cut at the cast's safety stop" : "")}): still reading {reading} (face hold {HeldGestures.AtFace}), skeleton {c.data.isSkeleton}, still held {kept}";
        // The window actually sampled: the safety stop (ReadOpenSafe of the cast) ends a 2 s cast at 1.7 s, so the
        // clip's last BookOfBonesClip - window seconds go unsampled; a stop there is judged over that span.
        float openWindow = Mathf.Min(ReadOpenSeconds, ReadOpenSafe * useTime);
        note += F(
            $"; open window judged over {openWindow:0.00} s, the clip's last {Mathf.Max(0f, BookOfBonesClip - openWindow):0.00} s unsampled"
        );
        bool openKept =
            faceOpenSeconds >= openWindow - 0.1f
            && faceOpenHeld
            && faceOpenMax < ReadZone.Radius + ReadOpenExit;
        if (reading)
            Fail("the read went on after the book was lowered: " + note);
        else if (faceProgress < 0.3f)
            Fail("the cast did not run in front of the eyes: " + note);
        else if (faceSeen && faceOpenSeconds <= 0f)
            Fail("the read's open window was never sampled: " + note);
        else if (faceSeen && !openKept)
            Fail("the read did not hold through the book's open: " + note);
        else if (Affordance.Enabled && !faceDanger)
            Fail("no danger warning as the face hold started: " + note);
        else if (!faceSeen)
            Fail("HeldGestures.AtFace never set: " + note);
        else if (c.data.isSkeleton)
            Fail("became a skeleton: " + note);
        else if (!kept)
            Fail("the book left the hand: " + note);
        else
            Note(note);
    }

    /// <summary>vr.166: food at the mouth runs its cast (<c>castProgress</c>, Item.cs:344); pulled away at half it is
    /// called off (<c>CancelUsePrimary</c>, Item.cs:918) with the cancel feel: not eaten
    /// (<c>CharacterData.lastConsumedItem</c>, CharacterData.cs:170), still held, Hunger not lowered. With
    /// comfort.events on, no shake rumble across the cast. The eating buzz (<c>ItemVFX.Shake</c> every frame,
    /// ItemVFX.cs:26-37) comes only from an item whose prefab carries an enabled <c>ItemVFX</c> (it turns itself off
    /// at Start when nobody holds the item, ItemVFX.cs:17-23); when its Shake ran (it copies <c>castProgress</c>,
    /// ItemVFX.cs:46), the shakes must have reached the hook and been ignored there. Without one, the note says no
    /// eating shake was raised.</summary>
    IEnumerator EatCancelStep(Item prefab)
    {
        if (!Affordance.Enabled)
        {
            stepSkip = "ui.affordance not installed";
            yield break;
        }
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        var item = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        float useTime = GameTiming.UseSeconds(item);
        if (useTime < MinCancelSeconds)
        {
            stepSkip = $"{item.name}'s cast ({useTime:0.00} s) is too short to stop part way";
            yield break;
        }
        yield return GripForUse(left);
        yield return TriggerAwayFromMouth(item, left);
        if (!stepOk)
            yield break;
        var afflictions = c.refs.afflictions;
        SandboxActions.AddStatus(STATUS.Hunger, 0.3f);
        float before = afflictions.GetCurrentStatus(STATUS.Hunger);
        float consumedBefore = c.data.lastConsumedItem;
        int usesBefore = UsesLeft(item);
        bool comfort = PeakXR.Comfort.ComfortEventsRuntime.Running;
        int ignoredBefore = PeakXR.Comfort.ComfortEventsRuntime.ShakesIgnored;
        int rumblesBefore = PeakXR.Comfort.ComfortEventsRuntime.ShakeRumbles;
        var vfx = item.GetComponent<ItemVFX>();
        float shook = 0f;
        float progress = 0f;
        float end = Now + GameTiming.Budget(useTime * 0.5f, 3f);
        while (Now < end && item != null && c.data.currentItem == item && item.castProgress < 0.5f)
        {
            ApproachHand(left, MouthGoal());
            progress = Mathf.Max(progress, item.castProgress);
            if (vfx != null)
                shook = Mathf.Max(shook, vfx.castProgress);
            yield return null;
        }
        if (item != null)
            progress = Mathf.Max(progress, item.castProgress);
        int ignored = PeakXR.Comfort.ComfortEventsRuntime.ShakesIgnored - ignoredBefore;
        int rumbles = PeakXR.Comfort.ComfortEventsRuntime.ShakeRumbles - rumblesBefore;
        PullAway(left);
        float cancelMark = CueMark();
        yield return ExpectFeel(left, CueFeel.Cancel, cancelMark, 1f);
        yield return Wait(0.5f);
        float after = afflictions.GetCurrentStatus(STATUS.Hunger);
        bool eaten = Bitten(c, item, consumedBefore, usesBefore);
        bool kept = item != null && c.data.currentItem == item;
        // Shake runs only while the ItemVFX is enabled, and sets its castProgress from the item's every time.
        bool raised = shook > 0f;
        string source =
            vfx == null ? "no ItemVFX on the item"
            : raised ? "ItemVFX.Shake ran"
            : $"ItemVFX enabled {vfx.enabled}, its Shake never ran";
        string buzz = comfort
            ? $"{source}; eating shakes ignored {ignored}, shake rumbles {rumbles}"
                + (raised ? "" : "; no eating shake was raised")
            : "comfort.events not installed, eating buzz unchecked";
        var note =
            $"{prefab.name}: cast {progress:0.00} of {useTime:0.0} s at the mouth, pulled away: eaten {eaten}, still held {kept}, Hunger {before:0.00} -> {after:0.00}; {buzz}";
        if (progress < 0.5f)
            Fail("the cast did not reach half at the mouth: " + note);
        else if (comfort && raised && ignored == 0)
            Fail("the eating shake was raised but comfort.events did not ignore it: " + note);
        else if (comfort && rumbles > 0)
            Fail("a shake rumble played while eating: " + note);
        else if (eaten)
            Fail("eaten although pulled away: " + note);
        else if (!kept)
            Fail("left the hand: " + note);
        else if (after < before - 0.02f)
            Fail("Hunger fell although not eaten: " + note);
        else
            Note(note);
    }

    /// <summary>vr.167: food that must be fed to a friend (<c>canUseOnFriend</c> and <c>mustUseOnFriend</c>,
    /// Item.cs:260-262) held with nobody in front (<c>Interaction.hasValidTargetCharacter</c>, Interaction.cs:71):
    /// the off-hand trigger (the game's secondary use, refused by <c>Item.CanUseSecondary</c>, Item.cs:819-845)
    /// gets the NeedsFriend buzz on the off hand (no ring, no tint), and starts no cast.</summary>
    IEnumerator SecondaryDenyStep()
    {
        if (!Affordance.Enabled)
        {
            stepSkip = "ui.affordance not installed";
            yield break;
        }
        var prefab = FirstItem(i =>
            i.canUseOnFriend && i.mustUseOnFriend && i.GetComponent<Action_RestoreHunger>() != null
        );
        if (prefab == null)
            prefab = FirstItem(i => i.canUseOnFriend && i.mustUseOnFriend);
        if (prefab == null)
        {
            stepSkip = "no item that must be used on a friend";
            yield break;
        }
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        var item = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        bool off = !left;
        yield return GripTo(left, 1f, 0.1f);
        Affordance.ResetGate();
        LookAtHand(off);
        float mark = CueMark();
        Script(off).TriggerTouch = true;
        Script(off).Trigger = 1f;
        yield return ExpectBuzz(off, DenyReason.NeedsFriend, mark);
        // A moment longer with the trigger held: the refused press must still start nothing.
        bool cast = false;
        float until = Now + 0.3f;
        do
        {
            cast |=
                item != null
                && (item.isUsingSecondary || item.isUsingPrimary || item.castProgress > 0f);
            yield return null;
        } while (Now < until && !cast);
        Script(off).Trigger = 0f;
        yield return Wait(0.3f);
        var note =
            $"{prefab.name}: off-hand trigger with nobody in front, cast started {cast}; {cueNote ?? "no cue"}";
        if (cast)
            Fail("the refused secondary started a cast: " + note);
        else
            Note(note);
    }

    /// <summary>vr.168: the rope cannon aimed with the holding hand at open sky is refused on the trigger (NoWall:
    /// <c>RopeShooter.WillAttach</c>, RopeShooter.cs:122-138, along the hand aim); aimed at terrain (or the test
    /// wall) within <c>maxLength</c> (RopeShooter.cs:29), holding the trigger through its use time fires a rope
    /// anchor (<c>OnPrimaryFinishedCast</c>, RopeShooter.cs:72-120) with no refusal cue.</summary>
    IEnumerator ShootHandStep(Item prefab)
    {
        if (!Affordance.Enabled)
        {
            stepSkip = "ui.affordance not installed";
            yield break;
        }
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        var item = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        var shooter = item.GetComponent<RopeShooter>();
        if (shooter == null)
        {
            Fail(item.name + " has no RopeShooter");
            yield break;
        }
        yield return GripTo(left, 1f, 0.1f);
        HeadFrame(out var head, out var forward, out _);
        // Held out as a player aims (see vr.163).
        SetHand(left, head + forward * 0.45f + Vector3.down * 0.15f);
        yield return AimHeld(c, left, SkyPitches, SkyYaws, () => OpenSky(true));
        if (!aimFound)
        {
            Fail("no aim free of terrain for the refusal");
            yield break;
        }
        yield return PressAndExpect(left, DenyReason.NoWall);
        string refusal = "aimed at the sky: " + stepNote;
        stepNote = null;
        yield return AimHeld(c, left, ShooterPitches, AllYaws, () => item.CanUsePrimary());
        string target = "terrain";
        if (!aimFound)
        {
            // No terrain in reach: the sandbox's test wall ahead (SandboxActions.PlaceWall).
            var wall = SandboxActions.PlaceWall();
            if (wall != null)
                spawned.Add(wall);
            target = "the test wall";
            yield return AimHeld(c, left, WallPitches, AheadYaw, () => item.CanUsePrimary());
        }
        if (!aimFound)
        {
            Fail(
                $"no terrain or test wall within {shooter.maxLength:0} m that the cannon would attach to (grounded {c.data.isGrounded}); {refusal}"
            );
            yield break;
        }
        var anchors = Ids<RopeAnchorProjectile>();
        float quietFrom = CueMark();
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        float useTime = GameTiming.UseSeconds(item);
        RopeAnchorProjectile anchor = null;
        float end = Now + GameTiming.Budget(useTime, 1f);
        while (Now < end && (anchor = Fresh<RopeAnchorProjectile>(anchors)) == null)
            yield return null;
        yield return ExpectNoCue(left, quietFrom, 0f);
        Script(left).Trigger = 0f;
        Script(left).TriggerTouch = false;
        if (anchor != null)
            spawned.Add(anchor.gameObject);
        yield return KeepRope(anchor);
        var note =
            $"{prefab.name} at {target}: anchor {(anchor != null ? Vector3.Distance(anchor.transform.position, c.Center).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " m from the body" : "none")} within {GameTiming.Budget(useTime, 1f):0.0} s; {refusal}";
        if (anchor == null)
            Fail("no rope anchor fired: " + note);
        else
            Note(note);
    }

    /// <summary>vr.169: binoculars raised in Hold mode (the trigger held, <c>binocularsActive</c>,
    /// Action_ShowBinocularOverlay.cs:7, :23-25) and the holding hand twisted outward: the zoom runs to
    /// <c>maxFov</c> (<c>AdjustFOV</c> clamps <c>lerpedFOV</c>, CameraOverride_Binoculars.cs:27-31) and twisting on
    /// past it gives one end-stop thunk. In each hand in turn, the same wrist motion (#254).</summary>
    IEnumerator ZoomEndStopStep(Item prefab)
    {
        if (!Affordance.Enabled)
        {
            stepSkip = "ui.affordance not installed";
            yield break;
        }
        if (!BinocularsConfig.TwistZoom)
        {
            stepSkip = "TwistZoom is off";
            yield break;
        }
        var notes = new List<string>();
        for (int h = 0; h < 2; h++)
        {
            bool left = h == 1;
            yield return GiveAndHold(prefab);
            if (!stepOk)
                yield break;
            LocalHold.ItemInLeftHand = left;
            LocalHold.TwoHand = false;
            // The weld moves to the new hand once the attach has settled (AvatarPoseDriver.ReconcileWeld), as vr.244.
            yield return Wait(0.8f);
            stepNote = null;
            yield return ZoomEndStopIn(prefab, left);
            if (!stepOk)
            {
                failNote = $"{(left ? "left" : "right")} hand: {failNote}";
                yield break;
            }
            notes.Add($"{(left ? "left" : "right")}: {stepNote}");
            yield return DropHeld();
            if (!stepOk)
                yield break;
        }
        stepNote = string.Join("; ", notes);
    }

    /// <summary>vr.169 in the <paramref name="left"/> hand, the binoculars already in it.</summary>
    IEnumerator ZoomEndStopIn(Item prefab, bool left)
    {
        var item = HeldItem();
        var binoculars = item.GetComponentInChildren<Action_ShowBinocularOverlay>();
        var zoom =
            binoculars != null ? binoculars.cameraOverride as CameraOverride_Binoculars : null;
        if (zoom == null)
        {
            Fail(item.name + " has no binocular zoom (CameraOverride_Binoculars)");
            yield break;
        }
        yield return GripForUse(left);
        HeadFrame(out var head, out var forward, out _);
        SetHand(left, head + forward * 0.25f + Vector3.down * 0.05f);
        BinocularsConfig.ForceHold = true;
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        yield return WaitFor(
            () => binoculars.binocularsActive,
            GameTiming.Budget(GameTiming.UseSeconds(item), 1f)
        );
        if (!binoculars.binocularsActive)
        {
            Script(left).Trigger = 0f;
            BinocularsConfig.ForceHold = false;
            Fail("binoculars did not raise with the trigger held (Hold mode)");
            yield break;
        }
        yield return Wait(0.3f);
        float fovBefore = zoom.lerpedFOV;
        float mark = CueMark();
        // 270 deg/s: past the knob's hold rate, and the whole range (8 steps of 30 deg) in about a second.
        yield return TwistHand(
            left,
            270f,
            () => CueLog.Capture.Felt(left, CueFeel.EndStop, mark, out _),
            4f
        );
        float fovAt = zoom.lerpedFOV;
        yield return ExpectFeel(left, CueFeel.EndStop, mark, 0f);
        Script(left).Trigger = 0f;
        Script(left).TriggerTouch = false;
        yield return Wait(0.3f);
        BinocularsConfig.ForceHold = false;
        var note =
            $"{prefab.name}: zoom {fovBefore:0.0} -> {fovAt:0.0} deg (range {zoom.minFov:0.0}-{zoom.maxFov:0.0}); {BinocularGiveNre}";
        if (fovAt < zoom.maxFov - 0.01f)
            Fail("the end stop came before the widest zoom: " + note);
        else
            Note(note);
    }

    /// <summary>vr.248: binoculars raised (Hold mode, the trigger held) and their eye end brought to the eyes: the
    /// zoomed image shows in front of the eyes and is drawn over everything nearer (<c>BinocularLens.NearEyeOnTop</c>).
    /// v0.1.1 drew it with URP's Unlit shader, which has no depth test switch, so the binoculars' own model hid the
    /// image just when they were raised to the face (tester: "the binoculars don't work").</summary>
    IEnumerator NearEyeLensStep(Item prefab)
    {
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        var item = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        var binoculars = item.GetComponentInChildren<Action_ShowBinocularOverlay>();
        if (binoculars == null)
        {
            Fail(item.name + " has no Action_ShowBinocularOverlay");
            yield break;
        }
        yield return GripForUse(left);
        HeadFrame(out var head, out var forward, out _);
        SetHand(left, head + forward * 0.25f + Vector3.down * 0.05f);
        BinocularsConfig.ForceHold = true;
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        yield return WaitFor(
            () => binoculars.binocularsActive,
            GameTiming.Budget(GameTiming.UseSeconds(item), 1f)
        );
        // Steer the hand until the eye end sits 5 cm in front of the eyes; the held item follows the hand with a lag.
        var rig = VRRig.Instance;
        float distance = float.PositiveInfinity;
        for (int i = 0; i < 8 && binoculars.binocularsActive; i++)
        {
            if (BinocularLens.EyeEndWorld is not { } eyeEnd)
                break;
            var goal = rig.Head.position + rig.Head.forward * 0.05f;
            distance = Vector3.Distance(rig.Head.position, eyeEnd);
            Script(left).Position +=
                rig.Origin.InverseTransformPoint(goal) - rig.Origin.InverseTransformPoint(eyeEnd);
            yield return Wait(0.2f);
        }
        yield return WaitFor(() => BinocularLens.NearEyeOnTop, 1f);
        bool onTop = BinocularLens.NearEyeOnTop;
        string placement = BinocularLens.PlacementName;
        Script(left).Trigger = 0f;
        Script(left).TriggerTouch = false;
        yield return Wait(0.3f);
        BinocularsConfig.ForceHold = false;
        var note =
            $"{prefab.name}: raised {binoculars.binocularsActive || onTop}, lens {placement}, eye end {distance:0.00} m from the eyes (near-eye under {BinocularsConfig.EyeDistance:0.00} m); {BinocularGiveNre}";
        if (!onTop)
            Fail("the zoomed image is not drawn on top in front of the eyes: " + note);
        else
            Note(note);
    }

    /// <summary>vr.171: a vine or chain shooter aimed where the game's aim check passes (WillAttach,
    /// VineShooter.cs:71-92) but every path try fails (:49-69). The body turns round looking for terrain that refuses
    /// every hang itself (<see cref="NoVinePath"/>); only when none is in view are the tries forced to fail
    /// (<c>AimPatches.SelfTestNoPath</c>), a shortcut the note names. The vanilla cast ends with nothing built; VR gets
    /// the NoPath buzz (no ring, no tint), and no vine appears.</summary>
    IEnumerator VineNoPathStep()
    {
        if (!Affordance.Enabled)
        {
            stepSkip = "ui.affordance not installed";
            yield break;
        }
        var prefab = FirstItem(i => i.GetComponent<VineShooter>() != null);
        if (prefab == null)
        {
            stepSkip = "no vine or chain shooter item";
            yield break;
        }
        var c = Character.localCharacter;
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        var item = HeldItem();
        var shooter = item.GetComponent<VineShooter>();
        bool left = LocalHold.ItemInLeftHand;
        yield return GripTo(left, 1f, 0.1f);
        yield return WaitFor(() => c.data.isGrounded, 3f);
        // A full turn for terrain that refuses every path; failing that, back to an aim WillAttach takes.
        bool natural = false;
        bool attachable = false;
        for (int i = 0; i < 24 && !natural; i++)
        {
            Turn(c, i == 0 ? 0f : 15f, 0f);
            yield return null;
            yield return null;
            if (shooter.WillAttach(out var hit))
            {
                attachable = true;
                natural = NoVinePath(shooter, hit.point);
            }
        }
        bool aimed = natural;
        for (int i = 0; i < 24 && attachable && !aimed; i++)
        {
            Turn(c, 15f, 0f);
            yield return null;
            yield return null;
            aimed = shooter.WillAttach(out _);
        }
        if (!aimed)
        {
            SetupSkip(
                $"no terrain within the shooter's {shooter.maxLength:0} m and elevation window here"
            );
            yield break;
        }
        var before = Ids<JungleVine>();
        AimPatches.SelfTestNoPath = !natural;
        Affordance.ResetGate();
        float mark = CueMark();
        // The holding hand's trigger, as a player fires it (the input patch would skip interact.physical's use path).
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        float end = Now + GameTiming.Budget(GameTiming.UseSeconds(item), 1f);
        while (Now < end && !CueLog.Capture.Buzzed(left, DenyReason.NoPath, mark, out _))
            yield return null;
        Script(left).Trigger = 0f;
        Script(left).TriggerTouch = false;
        AimPatches.SelfTestNoPath = false;
        yield return ExpectBuzz(left, DenyReason.NoPath, mark, 0.5f);
        var cue = cueNote;
        var vine = Fresh<JungleVine>(before);
        if (vine != null)
            spawned.Add(vine.gameObject);
        if (!stepOk)
            yield break;
        string how = natural
            ? "terrain here refuses every hang"
            : "shortcut: every path try forced to fail (AimPatches.SelfTestNoPath); no aim in a full turn met terrain that refuses a path";
        if (vine != null)
            Fail($"a vine was built although every path try failed ({how})");
        else
            Note($"{prefab.name}, {how}: {cue}");
    }

    /// <summary>True when no hang the shot tries (0 to <c>maxDown</c> below the straight line, VineShooter.cs:47-50)
    /// clears the terrain from the vine start the shot takes (1 m ahead of the aim, 1.5 m over the ground there,
    /// :52-57) to <paramref name="to"/> (<c>JungleVine.CheckVinePath</c>, JungleVine.cs:234-248).</summary>
    static bool NoVinePath(VineShooter shooter, Vector3 to)
    {
        var vine =
            shooter.vinePrefab != null ? shooter.vinePrefab.GetComponent<JungleVine>() : null;
        if (
            vine == null
            || !SpoolRay(VRSession.Active && VRRig.Instance != null, out var origin, out var dir)
        )
            return false;
        var start = origin - Vector3.up * 0.2f;
        if (
            Physics.Raycast(
                origin + dir,
                Vector3.down,
                out var ground,
                4f,
                HelperFunctions.GetMask(HelperFunctions.LayerType.TerrainMap)
            )
        )
            start = ground.point + Vector3.up * 1.5f;
        // The game draws each hang at random inside a narrowing window; 21 even steps cover it.
        for (int i = 0; i <= 20; i++)
        {
            if (JungleVine.CheckVinePath(start, to, -vine.maxDown * i / 20f, out _))
                return false;
        }
        return true;
    }

    /// <summary>vr.172: the warp compass (Action_WarpToRandomPlayer) used with nobody alive farther than its
    /// <c>minimumDistance</c>: RunAction gives the use back (IncreaseUsesRPC, Action_WarpToRandomPlayer.cs:27-31)
    /// after its warp sound. VR gets the NeedsFriend buzz at the hand (no ring, no tint); the player does not move.
    /// SKIP when someone is far enough to warp to.</summary>
    IEnumerator WarpRefundStep()
    {
        if (!Affordance.Enabled)
        {
            stepSkip = "ui.affordance not installed";
            yield break;
        }
        var prefab = FirstItem(i => i.GetComponent<Action_WarpToRandomPlayer>() != null);
        if (prefab == null)
        {
            stepSkip = "no warp compass item";
            yield break;
        }
        var c = Character.localCharacter;
        float min = prefab.GetComponent<Action_WarpToRandomPlayer>().minimumDistance;
        foreach (var other in Character.AllCharacters)
        {
            if (other != c && !other.data.dead && Vector3.Distance(c.Center, other.Center) > min)
            {
                stepSkip =
                    $"{BugReportText.PlayerLabel(other.photonView.OwnerActorNr)} is a warp target";
                yield break;
            }
        }
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        var item = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        yield return GripForUse(left);
        var from = c.Center;
        int usesBefore = UsesLeft(item);
        Affordance.ResetGate();
        LookAtHand(left);
        float mark = CueMark();
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        float end = Now + GameTiming.Budget(GameTiming.UseSeconds(item), 1f);
        while (Now < end && !CueLog.Capture.Buzzed(left, DenyReason.NeedsFriend, mark, out _))
            yield return null;
        Script(left).Trigger = 0f;
        Script(left).TriggerTouch = false;
        yield return ExpectBuzz(left, DenyReason.NeedsFriend, mark, 0.5f);
        var cue = cueNote;
        float moved = Vector3.Distance(from, c.Center);
        if (!stepOk)
            yield break;
        // The game gives the use back (IncreaseUsesRPC, Action_WarpToRandomPlayer.cs:27-31) a moment after the try.
        var now = HeldItem();
        yield return WaitFor(() => now != null && UsesLeft(now) == usesBefore, 1f);
        int usesAfter = now != null ? UsesLeft(now) : -2;
        if (moved > 2f)
            Fail($"warped {moved:0.0} m with nobody to warp to");
        else if (usesAfter != usesBefore)
            Fail($"the use was not given back: uses {usesBefore} -> {usesAfter}; {cue}");
        else
            Note($"{prefab.name}: moved {moved:0.0} m, uses {usesBefore} -> {usesAfter}; {cue}");
    }
}
