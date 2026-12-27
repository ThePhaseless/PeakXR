using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.Interact;
using UnityEngine;

namespace PeakXR.Avatar;

/// <summary>
/// Held-item side of the driver: the item's frame from the tracked hand (between both hands while two hold it), the
/// single-hand weld, the free carry that follows the controller when the ragdoll arm cannot, and the item passing
/// through its holder's body. Local physics only on every client; nothing here is sent.
/// </summary>
public partial class AvatarPoseDriver
{
    /// <summary>
    /// After <c>CharacterRagdoll.SaveAdditionalTransformPositions</c>: replace the look-based held-item frame with
    /// one carried by the holding hand. Both the hand IK targets and the item hold force derive from this frame,
    /// so the item follows the real hand on this client. Vanilla peers keep computing it from look values.
    /// </summary>
    internal void OnSaveAdditional()
    {
        ItemFrameOverridden = false;
        TrackHandoff();
        ReconcileWeld();
        float w = armBlend.Weight;
        if (w <= 0f || !TryGetItemWorldPose(out var itemPos, out var itemRot))
            return;
        var refs = Owner.refs;
        var offset = refs.animationHipTransform.position - hip.Rig.position;
        BlendTarget(refs.animationItemTransform, itemPos + offset, itemRot, w);
        ItemFrameOverridden = true;
    }

    /// <summary>
    /// Replaces vanilla's two-hand weld (<c>CharacterItems.AttachItem</c>) with a weld to the holding hand only,
    /// so the other hand stays free. Returns false to let vanilla attach. <paramref name="rideOut"/>: how far (world
    /// m) past the hand the weld may take the item as it lies, for an arm too short for it (<see cref="HeldShift"/>): the
    /// hand put on its grip would spring back to its reach and take the item along.
    /// </summary>
    internal bool AttachToHoldingHand(
        Item item,
        float rideOut = 0f,
        string caller = "weld",
        bool turnHand = true
    )
    {
        if (!WeldAllowed(item))
            return false;
        bool left = Pose.ItemInLeftHand;
        if (!HandBoneOnItem(item, left, out var bonePos, out var boneRot))
            return false;
        var handBody = HandBody(left);
        var ride = Vector3.ClampMagnitude(bonePos - handBody.position, rideOut);
        float moved = Vector3.Distance(handBody.position, bonePos - ride);
        // Not turned, the weld holds the item as it lies about the hand: its locked rotation cannot ease (#393 review).
        var handRot = turnHand ? boneRot : handBody.rotation;
        // What this weld moves and turns the hand's rigidbody by in one write, which its arm then takes up.
        weldGap = moved;
        weldTurn = Quaternion.Angle(handBody.rotation, handRot);
        weldRide = ride.magnitude;
        if (weldGap > WeldMaxGap || weldTurn > WeldMaxTurn)
            WeldMaxCaller = caller;
        WeldMaxGap = Mathf.Max(WeldMaxGap, weldGap);
        WeldMaxTurn = Mathf.Max(WeldMaxTurn, weldTurn);
        // Every weld's one-write move, per caller: the equip's never moves the hand, the others may (#393).
        if (Owner.IsLocal)
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[avatar.local] {item.name} weld ({caller}): hand moved {moved:0.000} m and turned {weldTurn:0.0} deg in one write, the item rides {ride.magnitude:0.000} m off it"
                )
            );
        handBody.transform.SetPositionAndRotation(bonePos - ride, handRot);
        // The rigidbody too: the ragdoll's next step writes every transform back from it (CharacterRagdoll.cs:178-181,
        // Bodypart.cs:138-141), and the joint made here holds the hand as the transform says (#230, #393).
        handBody.position = bonePos - ride;
        handBody.rotation = handRot;
        // A hand that lagged its controller jumps here as the pose did in the equip's snaps: 0.41 m moved the mass centre
        // 0.012 m, and a walking view with it (vr.397).
        if (Owner.IsLocal && moved > 0.01f)
            PoseSnapped();
        // At once: a joint left to the end of the frame still holds the item through this tick's physics step, against
        // the new one (#393 review).
        DestroyItemJoint(now: true);
        DestroyHandJoint(BodypartType.Hand_L, item.rig);
        DestroyHandJoint(BodypartType.Hand_R, item.rig);
        // A weld whose anchor can move: the item rides out past an arm too short for its controller (HeldShift).
        var joint = handBody.gameObject.AddComponent<ConfigurableJoint>();
        joint.autoConfigureConnectedAnchor = false;
        joint.connectedBody = item.rig;
        joint.anchor = handBody.transform.InverseTransformVector(ride);
        // Every new weld rides its shift out one step a tick (#295).
        anchorRide.Begin();
        var connected = item.rig.transform.InverseTransformPoint(bonePos);
        joint.connectedAnchor = connected;
        // The pivot the weld was made on, for the book follow in ReconcileWeld.
        weldPivot = hold.HoldPivot(left);
        weldAnchor = weldWritten = connected;
        joint.xMotion = joint.yMotion = joint.zMotion = ConfigurableJointMotion.Locked;
        joint.angularXMotion =
            joint.angularYMotion =
            joint.angularZMotion =
                ConfigurableJointMotion.Locked;
        itemJoint = joint;
        itemJointLeft = left;
        weldChoice = hold.Choice;
        // Every caller runs after the equip has turned the colliders back on (CharacterItems.cs:626-633, then AttachItem
        // :634-637), so the pass need not wait 0.5 s with a 2 m Glider wing in its holder's body. What threw the
        // Glider's holder was the weld made a metre off its arm (AttachAtEquip, #230), not that overlap.
        if (!ReferenceEquals(passItem, item))
        {
            PassBody(item);
            if (Owner.IsLocal)
                Plugin.Log.LogInfo(
                    System.FormattableString.Invariant(
                        $"[avatar.local] {item.name} held: passes the body from its weld, hand moved {moved:0.00} m onto the grip, {Owner.data.sinceItemAttach:0.00} s after its attach"
                    )
                );
        }
        return true;
    }

    /// <summary>What <see cref="AttachToHoldingHand"/> asks before it welds: the weld puts the hand body on the tracked
    /// pose, never while the arms are (partly) released.</summary>
    private bool WeldAllowed(Item item) =>
        HasFreshPose
        // The holding hand tracked: welded to an untracked hand's last pose, the item stayed at its gap rigidly, since
        // the anchor eases only on ticks with a hand-carried pose (FollowHeld, #393 review).
        && (Pose.ItemInLeftHand ? Pose.HasLeftHand : Pose.HasRightHand)
        && !ArmsSuspended
        && armBlend.Weight >= 1f
        && AvatarConfig.Instance.RetargetItems
        && EnsureRig()
        && hold.Bind(item)
        // The local player's pack on its strap is no hand's to weld (Core ItemFollow.RidesFree, #257): a caller that
        // falls back to the game's own attach gets its two-hand weld, as with the arms released. A peer's copy welds
        // here as any item and FollowHeld frees it on its next tick.
        && !(Owner.IsLocal && hold.Strap)
        && !RocketLit(item);

    /// <summary>An item that came since the last frame's input gets its hand before this tick poses the arms
    /// (<see cref="PhysicalInteraction.PickArrived"/>). The pose was built for the last item's hand; the next one is
    /// built from <see cref="LocalHold"/>.</summary>
    private void PickArrivedItem()
    {
        if (!PhysicalInteraction.PickArrived(Owner))
            return;
        var pose = Pose;
        pose.ItemInLeftHand = LocalHold.ItemInLeftHand;
        pose.TwoHandHold = LocalHold.TwoHand;
        pose.GripChoice = LocalHold.GripChoice;
        Pose = pose;
        hold.SetPoseChoice(pose.GripChoice);
    }

    /// <summary>
    /// The equip's own attach (the <c>CharacterItems.AttachItem</c> prefix, CharacterItems.cs:634-637). The holding hand
    /// is picked after <c>currentItem</c> is set (<see cref="PickArrivedItem"/>), so the equip can place
    /// the item for the hand the last item was in (<c>item.Move</c>, CharacterItems.cs:605, :618) and the pick then looks
    /// like a hand-over: the weld put the new hand on a Glider lying 1.03 m away, a metre off its arm, and that threw
    /// the body into the glide (#230). The pick is no hand-over: no ease, and the item's grip is put on the picked hand's
    /// body first, where that body is, only when that place is open: a hand change the place check refuses rides the gap
    /// from the other hand's spot, as a plain equip's refusal does (#393). Not on its controller's pose: the weld's move of the hand onto the grip writes
    /// the transform only, and the ragdoll's next step sets it back from the rigidbody (CharacterRagdoll.cs:178-181,
    /// Bodypart.cs:138-141), so the locked joint closed the whole gap in one solve. A hand turned 145 degrees off its
    /// new grip spun the 5 kg RopeShooter about it at 127-473 m/s and threw the hip up 0.37 m (vr.321, #230).
    /// </summary>
    internal bool AttachAtEquip(Item item)
    {
        // A pick seen only now starts its ease in TrackHandoff: ended here, after it.
        TrackHandoff();
        handoffAt = -10f;
        bool picked = equipPick && !EquipSettled;
        equipPick = false;
        rideHeld = false;
        turnOwed = false;
        // Only where the weld below will take it (AttachToHoldingHand declines while the arms blend back, and the
        // game's own attach would then pull both hands to the moved item) and with nothing of the map on the centre's
        // lines: the equip's own placement pushes off terrain (CharacterItems.cs:618), this move must not undo that
        // (#206). A move left undone says why (local, once per equip): the place check refused it silently (#295).
        // The item goes onto the hand only into the open: the equip put it short of a wall (pushOffTerrain), and the
        // weld below rides the gap instead (#393). A pick too: put in the wall at its new hand's body, a hand change's
        // RopeShooter was pushed out through the hand, which went 14.75 m/s and ended 0.87 m off its controller (vr.393).
        bool plain = !picked && !StrapCarried(item);
        // Self-test (vr.393): the place's own reading, taken before the move and whether or not the place check below
        // runs, so a pick that skips the check reads apart from a staging miss. Off outside that step.
        bool placeBlocked =
            RecordEquipPlace
            && picked
            && item != null
            && item.rig != null
            && GripOnHandBody(item, out var recordPos, out var recordRot)
            && PlaceBlocker(item, recordPos, recordRot) != null;
        bool mapRefusedAt = false;
        bool placeRefused = false;
        bool turnedToHand = true;
        if ((picked || plain) && item != null && item.rig != null)
        {
            string why;
            if (armBlend.Weight < 1f)
                why = System.FormattableString.Invariant(
                    $"the arms are still blending back (weight {armBlend.Weight:0.00})"
                );
            else if (!GripOnHandBody(item, out var pos, out var rot))
                why = "no hand pose";
            else if (!EquipMoveClear(item, pos, rot, out why))
                mapRefusedAt = true;
            else if (!PlaceOpenAt(item, pos, rot, out why))
                mapRefusedAt = placeRefused = true;
            else
            {
                float moved = Vector3.Distance(item.transform.position, pos);
                float turned = Quaternion.Angle(item.transform.rotation, rot);
                item.transform.SetPositionAndRotation(pos, rot);
                item.rig.position = pos;
                item.rig.rotation = rot;
                item.rig.linearVelocity = Vector3.zero;
                item.rig.angularVelocity = Vector3.zero;
                if (Owner.IsLocal)
                    Plugin.Log.LogInfo(
                        System.FormattableString.Invariant(
                            $"[avatar.local] {item.name} attach: put on the {(Pose.ItemInLeftHand ? "left" : "right")} hand's body first ({moved:0.00} m, {turned:0} deg), {(picked ? "the equip had placed it for the other hand" : "where the equip put it")}, concave collider {AnyConcave(item)}"
                        )
                    );
            }
            // Arms blending or no pose is every plain equip outside VR play: only a pick's, or a refusal by the map, says why.
            if (why != null && Owner.IsLocal && (picked || mapRefusedAt))
                Plugin.Log.LogInfo(
                    $"[avatar.local] {item.name} attach: not put on the hand, the weld rides the gap: {why}"
                );
            if (mapRefusedAt && !StrapCarried(item))
            {
                bool outMoved = OutOfMapAtAttach(item, out var outWhat);
                bool inMap = !outMoved && outWhat != null;
                // The item turns to the hand about its grip, not the hand to it: the weld's rotation is locked, and a
                // hand change's hand turned up to 145 degrees in one write (#230, #393 review).
                turnedToHand = TurnToHand(item, inMap, out float offGrip);
                // No open spot (a body 0.12 m from a wall, a 0.66 m blade): it passes what it is in until it is out.
                int passing = inMap ? PassMapAtAttach(item) : 0;
                if (Owner.IsLocal)
                    Plugin.Log.LogInfo(
                        System.FormattableString.Invariant(
                            $"[avatar.local] {item.name} attach: {(outWhat == null ? "not in the map" : (outMoved ? "moved " : "left ") + outWhat)}{(passing > 0 ? $", passes {passing} map collider(s) until its box is clear" : "")}; {(turnedToHand ? "turned" : "not turned, its box would meet the map;")} {offGrip:0} deg to the hand's turn about its grip"
                        )
                    );
            }
        }
        if (StrapCarried(item) || (armBlend.Weight >= 1f && RidesGameHold(item)))
        {
            // No weld, ours or the game's: FollowHeld carries the pack free from its next tick, on its strap pose or,
            // with its hand out of tracking, on the game's hold. It passes the body from here, as a welded item does
            // from its weld (the equip has just turned its colliders back on).
            DestroyItemJoint();
            weldGate.LetGo();
            if (!ReferenceEquals(passItem, item))
                PassBody(item);
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[avatar.local] {item.name} held by its strap: carried free of the hand weld (mass {item.rig.mass:0.#} kg), passes the body"
                )
            );
            return true;
        }
        // A gap the move left (refused, or no pose) is ridden: the weld holds the item where it lies off the hand and its
        // anchor eases in one skin a tick (AnchorRideOut). Closed in one solve, 0.38 m threw the body (#393).
        if (AttachToHoldingHand(item, float.PositiveInfinity, "equip", turnedToHand))
        {
            // The map refused the move: the anchor rides no farther out, into it, before the held-back probe can run.
            rideHeld = mapRefusedAt;
            EquipWeldGap = weldGap;
            EquipWeldTurn = weldTurn;
            EquipWeldPicked = picked;
            EquipWeldPlaceRefused = placeRefused;
            EquipWeldMapRefused = mapRefusedAt;
            EquipWeldPlaceBlocked = placeBlocked;
            EquipWelds++;
            // Self-test: the hand's and item's fastest over the next ticks, which a joint closing a gap shows (#393).
            WatchEquipWeld();
            // Welded as it lay about the hand (its turn met the map): turned once it can be (TurnOwed).
            turnOwed = !turnedToHand;
            return true;
        }
        // The game's two-hand weld follows this decline (arms still blending, a stale pose). A pack already riding
        // free starts its gate over, so FollowHeld takes that weld off on its first hand-carried tick.
        bool localPack = Owner.IsLocal && item is Backpack;
        if (localPack)
        {
            weldGate.Reset();
            if (!handingBack)
                GameWeldEquips++;
        }
        // That tick can come inside the equip's settle, which the pass otherwise waits for: the pack rode free in its
        // holder's legs for up to 0.5 s (Core ItemFollow.PassesBodyAtAttach, #257).
        if (
            ItemFollow.PassesBodyAtAttach(
                localPack,
                localPack && HandCarries(item, out _, out _, out _, out _),
                handingBack
            ) && !ReferenceEquals(passItem, item)
        )
        {
            PassBody(item);
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[avatar.local] {item.name} left to the game's weld at its attach (arms {armBlend.Weight:0.00}): passes the body until the free carry takes it"
                )
            );
        }
        return false;
    }

    /// <summary>
    /// The equip left the item in the map: its box where it lies meets it, and the equip turns its colliders on right
    /// before this attach (CharacterItems.cs:626-633), so the map pushed the welded spike out through the hand into the
    /// body, 1300-1800 N·s a tick (vr.44d, vr.267, #393). It goes to the first open spot from there back toward the
    /// shoulder, on its place's turn (Core <see cref="ItemFollow.OutOfTheMap{TProbe}"/>, <see cref="BackAlong"/>). True
    /// when moved; <paramref name="what"/> says what it was in, null when it was in nothing.
    /// </summary>
    private bool OutOfMapAtAttach(Item item, out string what)
    {
        what = null;
        var blocker = PlaceBlocker(item, item.rig.position, item.rig.rotation);
        if (blocker == null)
            return false;
        bool left = Pose.ItemInLeftHand;
        what = "in " + ColliderPath(blocker) + ", no open spot toward the shoulder";
        if (
            !TryGetItemWorldPose(out var target, out var targetRot)
            || !PhysicsShoulder(left, out var shoulder, out _)
        )
            return false;
        var place = PlaceCentre(item, target, targetRot);
        var way = shoulder - place;
        float dist = way.magnitude;
        if (dist < 1e-3f)
            return false;
        var dir = way / dist;
        var probe = new BackAlong(this, item, target, targetRot, shoulder, place, dir);
        float back = ItemFollow.OutOfTheMap(
            Vector3.Dot(PlaceCentre(item, item.rig.position, item.rig.rotation) - place, dir),
            dist,
            ref probe
        );
        if (back < 0f)
            return false;
        var spot = probe.Spot(back);
        item.transform.SetPositionAndRotation(spot, targetRot);
        item.rig.position = spot;
        item.rig.rotation = targetRot;
        item.rig.linearVelocity = Vector3.zero;
        item.rig.angularVelocity = Vector3.zero;
        what = System.FormattableString.Invariant(
            $"out of {ColliderPath(blocker)} to {back:0.00} m short of its place toward the shoulder"
        );
        return true;
    }

    /// <summary>Map colliders the held item was left in at its attach with no open spot to go to, which it passes until its
    /// box is clear of the map (<see cref="PassMapAtAttach"/>): pushed out of a wall 0.12 m before the body, the welded
    /// spike threw the hip up 0.7 m (vr.267, #393).</summary>
    private readonly List<Collider> passMap = new();
    private Item passMapItem;
    private Collider[] passMapColliders;

    /// <summary>The item passes the map colliders its box is in where it lies; how many.</summary>
    private int PassMapAtAttach(Item item)
    {
        EndMapPass();
        var pos = item.rig.position;
        var rot = item.rig.rotation;
        ProbeBox(item, pos, rot, out var centre, out var half);
        int n = Physics.OverlapBoxNonAlloc(
            centre,
            half,
            ProbeOverlaps,
            rot,
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        );
        for (int i = 0; i < n; i++)
        {
            var map = ProbeOverlaps[i];
            if (!map.transform.IsChildOf(item.transform) && RealShapeIn(item, map, pos, rot))
                passMap.Add(map);
        }
        if (passMap.Count == 0)
            return 0;
        passMapItem = item;
        passMapColliders = item.GetComponentsInChildren<Collider>(true);
        SetMapPass(true);
        return passMap.Count;
    }

    /// <summary>Each physics tick while it passes the map: back to colliding once its box is clear of it, or at once for
    /// any other item.</summary>
    private void KeepMapPass(Item item)
    {
        if (passMapItem == null && passMapColliders == null)
            return;
        if (
            item == null
            || !ReferenceEquals(item, passMapItem)
            || item.rig == null
            || PlaceBlocker(item, item.rig.position, item.rig.rotation) == null
        )
        {
            EndMapPass();
            return;
        }
        // Unity drops a pair's ignore when either collider is turned off and on: set it again.
        foreach (var col in passMapColliders)
        {
            if (!Live(col))
                continue;
            foreach (var map in passMap)
            {
                if (Live(map) && !Physics.GetIgnoreCollision(col, map))
                    Physics.IgnoreCollision(col, map, true);
            }
        }
    }

    /// <summary>The held item's equip state ends (an unequip, the driver torn down): its anchor hold, an owed turn and
    /// its map pass. Not when its box merely clears the map, which is when an owed turn can run (#393 review).</summary>
    internal void EndEquipState()
    {
        rideHeld = false;
        turnOwed = false;
        EndMapPass();
    }

    /// <summary>The held item collides with the map it passed again (an unequip, a clear box, another item).</summary>
    internal void EndMapPass()
    {
        if (passMapColliders != null)
            SetMapPass(false);
        passMap.Clear();
        passMapItem = null;
        passMapColliders = null;
    }

    private void SetMapPass(bool ignore)
    {
        foreach (var col in passMapColliders)
        {
            if (!Live(col))
                continue;
            foreach (var map in passMap)
            {
                if (Live(map))
                    Physics.IgnoreCollision(col, map, ignore);
            }
        }
    }

    /// <summary>A solid collider Unity can pair: <c>IgnoreCollision</c> logs an error for an inactive one, and a
    /// driver torn down with its character met only those (#393 review).</summary>
    private static bool Live(Collider col) =>
        col != null && !col.isTrigger && col.enabled && col.gameObject.activeInHierarchy;

    /// <summary>The equip's weld rides a gap the map refused to close (<see cref="AttachAtEquip"/>).</summary>
    private bool rideHeld;

    /// <summary>
    /// Turns the item about its grip to the holding hand's turn, the grip where it lies, so the weld turns no hand: its
    /// locked rotation closes any turn in one write (<see cref="AttachToHoldingHand"/>). Not where its box would meet the
    /// map, unless <paramref name="inMap"/> (it is in it already, and passes it); then the weld keeps the item as it lies
    /// about the hand. <paramref name="offGrip"/>: degrees between the grip and the hand's turn.
    /// </summary>
    private bool TurnToHand(Item item, bool inMap, out float offGrip)
    {
        if (!TurnPose(item, out var pos, out var rot, out offGrip))
            return false;
        if (offGrip < 0.5f)
            return true;
        if (!inMap && PlaceBlocker(item, pos, rot) != null)
            return false;
        PutItem(item, pos, rot);
        return true;
    }

    /// <summary>The item's pose turned about its grip to the holding hand's turn, the grip where it lies, and the
    /// degrees between them (<see cref="TurnToHand"/>).</summary>
    private bool TurnPose(Item item, out Vector3 pos, out Quaternion rot, out float offGrip)
    {
        pos = item.transform.position;
        rot = item.transform.rotation;
        offGrip = 0f;
        bool left = Pose.ItemInLeftHand;
        if (!HandBoneOnItem(item, left, out var gripPos, out var gripRot))
            return false;
        var handRot = HandBody(left).rotation;
        offGrip = Quaternion.Angle(gripRot, handRot);
        GripMath.OntoHand(
            pos.N(),
            rot.N(),
            gripPos.N(),
            gripRot.N(),
            gripPos.N(),
            handRot.N(),
            out var p,
            out var r
        );
        pos = p.U();
        rot = r.U();
        return true;
    }

    /// <summary>The item on (<paramref name="pos"/>, <paramref name="rot"/>), transform and rigidbody, at rest.</summary>
    private static void PutItem(Item item, Vector3 pos, Quaternion rot)
    {
        item.transform.SetPositionAndRotation(pos, rot);
        item.rig.position = pos;
        item.rig.rotation = rot;
        item.rig.linearVelocity = Vector3.zero;
        item.rig.angularVelocity = Vector3.zero;
    }

    /// <summary>The equip welded the item as it lay about the hand, its turn to the hand meeting the map
    /// (<see cref="TurnToHand"/>): up to a hand change's whole grip mismatch, held for the hold (#393 review).</summary>
    private bool turnOwed;

    /// <summary>Self-test (#393 review): the held item's grip from its welded hand's turn, degrees; -1 with no weld of ours.
    /// </summary>
    internal float HeldGripOff()
    {
        var item = Owner.data.currentItem;
        if (item == null || item.rig == null || itemJoint == null)
            return -1f;
        return HandBoneOnItem(item, itemJointLeft, out _, out var gripRot)
            ? Quaternion.Angle(gripRot, HandBody(itemJointLeft).rotation)
            : -1f;
    }

    /// <summary>Self-test (#393 review): a turn is still owed, the map keeping the item off it.</summary>
    internal bool TurnStillOwed => turnOwed;

    /// <summary>Self-test (#393 review): degrees the last owed turn was, when it was done, -1 before one.</summary>
    internal float TurnOwedDone { get; private set; } = -1f;

    /// <summary>
    /// Each physics tick while a turn is owed: once the item's box clears the map at its turned pose, it turns about its
    /// grip to the hand and the weld is made again, so nothing turns the hand in one write (<see cref="AttachToHoldingHand"/>)
    /// nor the game's hold torque against the locked weld for the rest of the hold. Ended by another item, a weld of
    /// another kind, or an unequip.
    /// </summary>
    private void TurnOwed(Item item)
    {
        if (
            item == null
            || item.rig == null
            || itemJoint == null
            || !ReferenceEquals(item, Owner.data.currentItem)
        )
        {
            turnOwed = false;
            return;
        }
        // Nothing moves unless the weld will take it: turned against the old locked joint, the item snapped back in
        // one solve (#393 review). A stale pose or arms blending back keep the turn owed.
        if (!WeldAllowed(item) || !TurnPose(item, out var pos, out var rot, out float off))
            return;
        if (off >= OwedTurnFree && PlaceBlocker(item, pos, rot) != null)
            return;
        // The old joint goes before the item turns, not at the end of the frame.
        DestroyItemJoint(now: true);
        PutItem(item, pos, rot);
        if (!AttachToHoldingHand(item, float.PositiveInfinity, "turned once clear of the map"))
            return;
        turnOwed = false;
        TurnOwedDone = off;
        WatchOtherWeld("turned once clear of the map");
        if (Owner.IsLocal)
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[avatar.local] {item.name} turned {off:0} deg to the hand about its grip once its box was clear of the map"
                )
            );
    }

    /// <summary>Self-test (#393): what keeps an owed turn from running now, as <see cref="TurnOwed"/> asks it; logs only.</summary>
    internal string TurnOwedWhy()
    {
        var item = Owner.data.currentItem;
        if (!turnOwed)
            return "no turn owed";
        if (item == null || item.rig == null || itemJoint == null)
            return "no item or no joint of ours";
        if (!WeldAllowed(item))
            return "the weld is not allowed now";
        if (!TurnPose(item, out var pos, out var rot, out float off))
            return "no grip pose";
        if (off < OwedTurnFree)
            return System.FormattableString.Invariant(
                $"turned {off:0.0} deg about its grip, under {OwedTurnFree} deg: it turns whatever its box meets"
            );
        var shut = PlaceBlocker(item, pos, rot);
        return System.FormattableString.Invariant(
            $"turned {off:0} deg about its grip, its box at {pos} {(shut == null ? "is clear" : "meets " + ColliderPath(shut))}"
        );
    }

    /// <summary>An owed turn this small, degrees, runs without the place check (<see cref="TurnOwed"/>).</summary>
    private const float OwedTurnFree = 0.5f;

    /// <summary>Self-test (#393): the holding hand's fastest, and the item's fastest against it
    /// (<see cref="GripMath.WeldSlip"/>), m/s, in the <see cref="EquipWatch"/> seconds after an equip's weld
    /// (<see cref="FollowHeld"/>). A hand catching up with its item reads fast but slips nothing.</summary>
    internal float EquipWeldPeakHand { get; private set; }

    internal float EquipWeldPeakSlip { get; private set; }

    private const float EquipWatch = 0.25f;
    private float equipWatchAt = float.NegativeInfinity;
    private float otherWatchAt = float.NegativeInfinity;

    /// <summary>Self-test (#393 review): the fastest slip of the welds other than the equip's (an owed turn, a rejoin, a
    /// retry, a grip change, a hand-back) since <see cref="ResetWeldMax"/>, each watched as the equip's is, and its caller.
    /// </summary>
    internal float OtherWeldPeakSlip { get; private set; }

    internal string OtherWeldSlipCaller { get; private set; } = "";

    private string otherWatchCaller = "";

    /// <summary>Starts reading <see cref="EquipWeldPeakHand"/> and <see cref="EquipWeldPeakSlip"/> afresh for the equip's
    /// weld, made after its tick's physics step.</summary>
    private void WatchEquipWeld()
    {
        equipWatchAt = Time.fixedTime;
        EquipWeldPeakHand = EquipWeldPeakSlip = 0f;
    }

    /// <summary>Watches a weld other than the equip's, made before its tick's step, into <see cref="OtherWeldPeakSlip"/>;
    /// apart from the equip's watch, which an owed turn the tick after it must not reset.</summary>
    private void WatchOtherWeld(string caller)
    {
        otherWatchAt = Time.fixedTime;
        otherWatchCaller = caller;
    }

    /// <summary>Nothing of the map in the item's box on (<paramref name="pos"/>, <paramref name="rot"/>)
    /// (<see cref="PlaceBlocker"/>); <paramref name="why"/> names what is.</summary>
    private bool PlaceOpenAt(Item item, Vector3 pos, Quaternion rot, out string why)
    {
        var blocker = PlaceBlocker(item, pos, rot);
        why = blocker == null ? null : "its box at the hand's body meets " + ColliderPath(blocker);
        return blocker == null;
    }

    /// <summary>The item's pose with the holding hand's grip on that hand's body as the body is now
    /// (<see cref="GripMath.OntoHand"/>), for <see cref="AttachAtEquip"/>'s pick. The local pack on its strap keeps its
    /// strap pose, lifted clear of the ground (<see cref="TryGetItemWorldPose"/>): no weld takes it (#257).</summary>
    private bool GripOnHandBody(Item item, out Vector3 pos, out Quaternion rot)
    {
        pos = default;
        rot = Quaternion.identity;
        bool left = Pose.ItemInLeftHand;
        if (!HandCarries(item, out _, out _, out _, out _))
            return false;
        if (Owner.IsLocal && hold.Strap)
            return TryGetItemWorldPose(out pos, out rot);
        if (!HandBoneOnItem(item, left, out var gripPos, out var gripRot))
            return false;
        var hand = HandBody(left);
        GripMath.OntoHand(
            item.transform.position.N(),
            item.transform.rotation.N(),
            gripPos.N(),
            gripRot.N(),
            hand.position.N(),
            hand.rotation.N(),
            out var p,
            out var r
        );
        pos = p.U();
        rot = r.U();
        return true;
    }

    /// <summary>How far the last weld moved and turned the hand's rigidbody in one write, metres and degrees
    /// (<see cref="AttachToHoldingHand"/>). Before #393 its transform alone took that move, and the locked joint
    /// closed it in one solve when the ragdoll's next step wrote the transform back.</summary>
    private float weldGap;

    private float weldTurn;

    /// <summary>Self-test (#393 review): the largest one-write hand move (m) and turn (degrees) of any weld since
    /// <see cref="ResetWeldMax"/>, and the caller of the latest weld that raised either.</summary>
    internal float WeldMaxGap { get; private set; }

    internal float WeldMaxTurn { get; private set; }

    internal string WeldMaxCaller { get; private set; } = "";

    internal void ResetWeldMax()
    {
        WeldMaxGap = WeldMaxTurn = OtherWeldPeakSlip = 0f;
        WeldMaxCaller = OtherWeldSlipCaller = otherWatchCaller = "";
        otherWatchAt = float.NegativeInfinity;
    }

    /// <summary>Self-test (#393 review): our single-hand weld holds the held item.</summary>
    internal bool OurWeldHolds => itemJoint != null;

    /// <summary>Self-test (#393 review): the game's own FixedJoint on either hand holds the held item.</summary>
    internal bool GameWeldHolds()
    {
        var item = Owner.data.currentItem;
        return item != null
            && item.rig != null
            && (
                GameWeld(BodypartType.Hand_R, item.rig, false)
                || GameWeld(BodypartType.Hand_L, item.rig, false)
            );
    }

    /// <summary>Self-test (#393 review): the weld gate has let the held item go into the free carry.</summary>
    internal bool CarriedFree => weldGate.Released;

    /// <summary>
    /// A weld other than the equip's, made as the equip's is (#393): nothing moves unless the weld will take it, the gap
    /// is ridden, and the item turns about its grip to the hand. Held by a joint already (ours or the game's), it is not
    /// turned under it: the turn is owed and <see cref="TurnOwed"/> does it with that joint gone. Moved and turned in one
    /// write, a ClimbingSpike's rejoin took the hand 0.41 m and 79 degrees (vr.393), a re-weld 0.41 m (vr.397).
    /// </summary>
    private bool WeldEased(Item item, string caller, bool jointHolds)
    {
        if (!WeldAllowed(item))
            return false;
        float off;
        bool turned = jointHolds
            ? TurnPose(item, out _, out _, out off) && off < 0.5f
            : TurnToHand(item, false, out off);
        if (!AttachToHoldingHand(item, float.PositiveInfinity, caller, turned))
            return false;
        turnOwed = !turned;
        WatchOtherWeld(caller);
        // The item's own turn is one write (no jolt: the weld comes after it); said, so a run shows how far.
        if (Owner.IsLocal && off >= 0.5f)
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[avatar.local] {item.name} {caller}: the item {(turned ? "turned" : "owes a turn of")} {off:0} deg about its grip to the hand"
                )
            );
        return true;
    }

    /// <summary>World metres the last weld's anchor held the item off the hand, which it then eases closed.</summary>
    private float weldRide;

    /// <summary>Self-test (#230, #393): equips our weld took.</summary>
    internal int EquipWelds { get; private set; }

    /// <summary>Self-test (#230, #393): on the last of those, <see cref="weldGap"/> and <see cref="weldTurn"/>, and
    /// whether the equip picked its hand.</summary>
    internal float EquipWeldGap { get; private set; } = -1f;

    internal float EquipWeldTurn { get; private set; } = -1f;

    internal bool EquipWeldPicked { get; private set; }

    /// <summary>Self-test (vr.393): on that weld, the place check (<see cref="PlaceOpenAt"/>) refused the move onto the
    /// hand's body, so the weld rode the gap.</summary>
    internal bool EquipWeldPlaceRefused { get; private set; }

    /// <summary>Self-test (vr.393): on that weld, the line check or the place check refused the move onto the hand's
    /// body.</summary>
    internal bool EquipWeldMapRefused { get; private set; }

    /// <summary>Self-test (vr.393): set by the step for its gives. Off, the equip takes no extra reading.</summary>
    internal static bool RecordEquipPlace;

    /// <summary>Self-test (vr.393): on that weld, a hand change's place on the hand's body was blocked, read before the
    /// move whether or not the place check ran (<see cref="RecordEquipPlace"/>).</summary>
    internal bool EquipWeldPlaceBlocked { get; private set; }

    /// <summary>The game's attach runs for <see cref="HandBack"/>, not for an equip.</summary>
    private bool handingBack;

    /// <summary>Self-test (vr.594b): how often a free item went back to the game's weld, and how far it hung from
    /// where the game holds it when it did, before a pack is moved there (m; -1 before the first).</summary>
    internal int HandBacks { get; private set; }
    internal float HandBackGap { get; private set; } = -1f;

    /// <summary>Self-test (vr.594b): how often an equip left the local pack to the game's weld (our attach declined:
    /// the arms blending back, the hand out of tracking).</summary>
    internal int GameWeldEquips { get; private set; }

    /// <summary>Self-test (vr.594b): <paramref name="item"/> passes its holder's body now.</summary>
    internal bool BodyPassOn(Item item) => item != null && ReferenceEquals(passItem, item);

    /// <summary>
    /// A free item goes back to the game's own two-hand weld (CharacterItems.AttachItem, CharacterItems.cs:641; its
    /// prefix falls through to vanilla while our attach declines). That attach puts both ragdoll hands on the item's
    /// grips wherever it lies (:643-646). A pack rides free on every tick, so each fall, pass-out and emote comes here
    /// with it hanging at its strap pose, in its holder's legs: it first goes where the game holds it, as the equip
    /// places it (:618), or the 50 kg weld made off the arms throws the body (#230, #257). A rocket rider's item goes
    /// there too: it hangs about 0.5 m off the hold on the tracked hand's last pose (#250). A hand lost with the arms
    /// still driven never comes here (<see cref="CarryOnGameHold"/>). A rocket rider in control with its arms let go is
    /// first seated on its animation, as the game's equip seats it (CharacterRagdoll.cs:184-190); the log line says
    /// whether the seat ran, what it moved and how far the attach then moved the hands.
    /// </summary>
    private void HandBack(Item item)
    {
        var items = Owner.refs.items;
        bool ride = RocketRide(Owner);
        var move = Owner.refs.movement;
        // The body in control as ArmsTracked reads it, without the rocket term.
        bool controlled = BodyInControl(Owner, rocket: false);
        // The game's equip seats the body before its weld (Core ItemFollow.SeatsBodyOnGameHold): the hands go onto the
        // grips with their arms, not half a metre off their forearms, which threw the hip at up to 6.9 m/s (#250, b15).
        bool seat = ItemFollow.SeatsBodyOnGameHold(
            ride,
            armBlend.Weight,
            move != null && move.rocketActive,
            controlled
        );
        // PivotKeepsPose (AvatarPatches.cs:2219-2242) vetoes the local VR body's snap on a step that carries a rig turn
        // or while pivot pieces are queued; read the same condition so the log says whether the seat ran.
        bool seated =
            seat
            && (
                !PeakXR.VR.VRSession.Active
                || (
                    AvatarPatches.BodyFacing.StepRigTurn == 0f
                    && AvatarPatches.BodyFacing.Pending == Vector3.zero
                )
            );
        var parts = Owner.refs.ragdoll.partDict;
        Bodypart snapTorsoPart = null;
        Bodypart snapHeadPart = null;
        bool snapRead =
            seat
            && Owner.IsLocal
            && parts.TryGetValue(BodypartType.Torso, out snapTorsoPart)
            && parts.TryGetValue(BodypartType.Head, out snapHeadPart);
        var torsoAt = snapRead ? snapTorsoPart.transform.position : Vector3.zero;
        var torsoRot = snapRead ? snapTorsoPart.transform.rotation : Quaternion.identity;
        var headAt = snapRead ? snapHeadPart.transform.position : Vector3.zero;
        if (seat)
            Owner.refs.ragdoll.SnapToAnimation();
        // SnapToAnim leaves the hip where it is (its offset stays zero, Bodypart.cs:128-131, :209-212); the torso and
        // head show what the seat moved. SnapToAnim writes the transform (:159), so read that, not the rig.
        float snapTorso = snapRead
            ? Vector3.Distance(torsoAt, snapTorsoPart.transform.position)
            : -1f;
        float snapHead = snapRead ? Vector3.Distance(headAt, snapHeadPart.transform.position) : -1f;
        float snapTurn = snapRead
            ? Quaternion.Angle(torsoRot, snapTorsoPart.transform.rotation)
            : -1f;
        var pos = GameHoldPos();
        HandBacks++;
        HandBackGap = Vector3.Distance(item.rig.position, pos);
        if (item is Backpack || ride)
        {
            var rot = Quaternion.LookRotation(
                Owner.data.lookDirection,
                Owner.data.lookDirection_Up
            );
            item.transform.SetPositionAndRotation(pos, rot);
            item.rig.position = pos;
            item.rig.rotation = rot;
            item.rig.linearVelocity = Vector3.zero;
            item.rig.angularVelocity = Vector3.zero;
            if (Owner.IsLocal)
            {
                // Before the attach: AttachItem sets both hands onto the grips (CharacterItems.cs:643-646), so this is
                // the teleport that moves the arms (GetItemPosRight/LeftWorld, :859-867). One Find per hand-back.
                float gripR = GripGap(parts, BodypartType.Hand_R, item, "Hand_R");
                float gripL = item.rightHandOnly
                    ? -1f
                    : GripGap(parts, BodypartType.Hand_L, item, "Hand_L");
                Plugin.Log.LogInfo(
                    System.FormattableString.Invariant(
                        $"[avatar.local] {item.name} back to the game's weld: put on the game's hold first, {HandBackGap:0.00} m from where it hung; seat {(seat ? (seated ? "on" : "vetoed by a rig turn") : "off")}, snap moved torso {snapTorso:0.00} m head {snapHead:0.00} m and turned the torso {snapTurn:0} deg, hands {gripR:0.00}/{gripL:0.00} m off the grips before the attach"
                    )
                );
            }
        }
        handingBack = true;
        try
        {
            VanillaAttach?.Invoke(items, new object[] { item });
        }
        finally
        {
            handingBack = false;
        }
        // The game's weld is swapped for ours again once the arms are back (ReconcileWeld), after each hand-back: a
        // second flight or fall with the same item left both tracked hands on it.
        vanillaWeldChecked = null;
    }

    /// <summary>How far the ragdoll's <paramref name="hand"/> is from the item's <paramref name="grip"/> child, the
    /// point the game's attach puts it on (m; -1 without either).</summary>
    private static float GripGap(
        Dictionary<BodypartType, Bodypart> parts,
        BodypartType hand,
        Item item,
        string grip
    )
    {
        var g = item.transform.Find(grip);
        return g != null && parts.TryGetValue(hand, out var part)
            ? Vector3.Distance(part.transform.position, g.position)
            : -1f;
    }

    /// <summary>The tracked hand carries <paramref name="item"/> this tick: every "no" of the hand-carried pose in one
    /// place, so the item's frame, the free carry and the strap carry cannot disagree. A holding hand out of tracking
    /// that only the frame knew of sent a strap pack between the carry and the game's attach on every physics tick
    /// (#257). Not a lit Rocketpack either: it fires an impulse of 100 a tick for 3 s (Rocketpack.cs:49-57), which a
    /// velocity written each tick would hold still, so the game holds it and drags its holder, as vanilla peers see.</summary>
    private bool HandCarries(
        Item item,
        out bool left,
        out HandRig rig,
        out Vector3 xPos,
        out Quaternion xRot
    )
    {
        left = false;
        rig = null;
        xPos = default;
        xRot = Quaternion.identity;
        if (!ArmsCarry(item))
            return false;
        var pose = Pose;
        left = pose.ItemInLeftHand;
        if (left ? !pose.HasLeftHand : !pose.HasRightHand)
            return false;
        rig = left ? leftRig : rightRig;
        return ItemInController(rig, out xPos, out xRot);
    }

    /// <summary><see cref="HandCarries"/> but for the holding hand's own tracking: the arms are driven and may carry
    /// <paramref name="item"/>.</summary>
    private bool ArmsCarry(Item item) =>
        HasFreshPose
        && !ArmsSuspended
        && item != null
        && AvatarConfig.Instance.RetargetItems
        && EnsureRig()
        && hold.Bind(item)
        && !RocketLit(item);

    private Item rocketOf;
    private Rocketpack rocket;

    /// <summary><paramref name="item"/> is a Rocketpack with its fuse lit or firing (<c>Rocketpack.lit</c>,
    /// Rocketpack.cs:41-58); its component is looked up once per item.</summary>
    private bool RocketLit(Item item)
    {
        if (!ReferenceEquals(item, rocketOf))
        {
            rocketOf = item;
            rocket = item is Backpack ? item.GetComponent<Rocketpack>() : null;
        }
        return rocket != null && rocket.lit;
    }

    /// <summary>The local player's <paramref name="item"/> is a pack this driver hand-carries by its strap, under the
    /// weld's own conditions (<see cref="AttachToHoldingHand"/>) and with the hand that holds it tracked
    /// (<see cref="HandCarries"/>, as <see cref="FollowHeld"/> asks): it rides the free carry, never a weld
    /// (Core <see cref="ItemFollow.RidesFree"/>, #257).</summary>
    private bool StrapCarried(Item item) =>
        Owner.IsLocal
        && item != null
        && item.rig != null
        && armBlend.Weight >= 1f
        && HandCarries(item, out _, out _, out _, out _)
        && hold.Strap;

    /// <summary>This driver's own weld holds <paramref name="item"/> (the game's are FixedJoints on the hands).</summary>
    internal bool Welds(Rigidbody item) => itemJoint != null && itemJoint.connectedBody == item;

    /// <summary>A weld ties the <paramref name="left"/> hand to <paramref name="item"/> now: this driver's own (the
    /// holding hand's, whichever it is) or the game's FixedJoint (CharacterItems.cs:647-651, the left one skipped for a
    /// <c>rightHandOnly</c> item). Read from the joints, not from the hand's side, so a left-held dagger is welded to
    /// its left hand (#254).</summary>
    internal bool HandWelded(bool left, Item item) =>
        item != null
        && item.rig != null
        && (
            (Welds(item.rig) && itemJointLeft == left)
            || GameWeld(left ? BodypartType.Hand_L : BodypartType.Hand_R, item.rig, false)
        );

    /// <summary>Self-test (vr.504): the ragdoll hand off where its controller puts the hand bone, past the arm's
    /// shortfall, as the weld gate read it on its last tick.</summary>
    internal float HeldHandLag => weldLag;

    /// <summary>Self-test (vr.509): frees the held item at will, as a probe gap did in #206. Called every frame by the
    /// step, which logs for itself.</summary>
    internal void LetGoForSelfTest() => weldGate.LetGo();

    /// <summary>Self-test (vr.509): snaps of the free carry so far.</summary>
    internal int SnapCount { get; private set; }

    /// <summary>The weld's anchor on the <paramref name="left"/> hand body: the item's grip out along the shoulder
    /// to <paramref name="bone"/> line by what the arm cannot reach (Core <see cref="ArmReach.HeldShift"/>, #23), so the
    /// item sits on its controller and the drawn arm stretched to it holds it (<see cref="DrawnHands"/>). Eased out
    /// while both hands hold it (it sits between them) and back in when one lets go (Core
    /// <see cref="ArmReach.HeldShiftWeight"/>), and eased out while the local item hand grips the world (a handle,
    /// piton, rope or vine: ClimbHands.Adopt), where it is drawn on its ragdoll hand.</summary>
    private Vector3 HeldShift(bool left, Vector3 bone)
    {
        // shortcut: a peer's grip on the world is not sent, so its item keeps the shift; send a pose flag if one shows.
        // tickDt is this tick's: CharacterRagdoll (order -99, CharacterRagdoll.cs:6) runs ConfigureIK (:170) before
        // CharacterItems.FixedUpdate calls HoldItem (CharacterItems.cs:162-166), once per tick (#199).
        anchoredWeight = Mathf.MoveTowards(
            anchoredWeight,
            Owner.IsLocal && Interact.PhysicalInteraction.WorldGripHolds(left) ? 1f : 0f,
            tickDt / HoldHands.EaseSeconds
        );
        float weight = ArmReach.HeldShiftWeight(
            twoHandOn,
            twoWeight,
            Pose.TwoHandHold,
            HoldHands.Ease(Time.time - handoffAt, HoldHands.EaseSeconds),
            anchoredWeight
        );
        heldShiftOn = weight > 0f;
        return weight > 0f && PhysicsShoulder(left, out var shoulder, out float arm)
            ? HandBody(left)
                .transform.InverseTransformVector(
                    ArmReach.HeldShift(shoulder.N(), bone.N(), arm).U() * weight
                )
            : Vector3.zero;
    }

    /// <summary>The last <see cref="HeldShift"/> moved the weld's anchor at all (its weight was above 0).</summary>
    private bool heldShiftOn;

    /// <summary>The weld anchor's ease after a weld or a held-back read (#295).</summary>
    private readonly AnchorRideOut anchorRide = new();

    /// <summary>A warp moved the held item with its colliders off and no probe after the warp window has seen it
    /// clear since (Core <see cref="ItemFollow.WarpLanded"/>): its only way out is its place (#295).</summary>
    // shortcut: an item that never reads clear (behind a thin map collider it never went into, in ground at its own
    // pose, a Glider, or one whose box corners graze a face beside it, vr.87's torch at the cannon) stays latched until
    // ItemFollow.WarpLandedFor runs out; shorten it if such an item is seen to hang or to leave through its place late.
    private bool warpLanded;

    /// <summary>Where the held item, as it lies now, puts the <paramref name="left"/> hand bone on its grip, while that
    /// hand holds it alone: the drawn hand stretches to it (<see cref="DrawnHands"/>). False for the other hand, a
    /// two-hand hold or no item, and while the hand does not carry the item (<see cref="ItemFrameOverridden"/> false:
    /// <c>Avatar.RetargetItems</c> off, the arms released), its grip then lying where the game's own hold puts it. False
    /// too until the attach of an item picked by the other hand than the last one: the equip has it lying at the last
    /// hand's pose meanwhile (<see cref="AttachAtEquip"/>), and the drawn hand leapt 0.25 m after it and back.</summary>
    internal bool HeldGripBone(bool left, out Vector3 bone)
    {
        bone = default;
        var item = Owner.data.currentItem;
        var pose = Pose;
        return ItemFrameOverridden
            && item != null
            && !pose.TwoHandHold
            && pose.ItemInLeftHand == left
            // handoffLeft: picked this frame, no physics tick has noted it yet.
            && (EquipSettled || (!equipPick && handoffLeft == left))
            && EnsureRig()
            && hold.Bind(item)
            && HandBoneOnItem(item, left, out bone, out _);
    }

    /// <summary>Where the <paramref name="left"/> hand bone sits on <paramref name="item"/> as it lies now: the
    /// controller-held grip, mapped back (bone = item * X^-1 * T).</summary>
    private bool HandBoneOnItem(Item item, bool left, out Vector3 bonePos, out Quaternion boneRot)
    {
        bonePos = default;
        boneRot = Quaternion.identity;
        var rig = left ? leftRig : rightRig;
        if (!ItemInController(rig, out var xPos, out var xRot))
            return false;
        var invRot = Quaternion.Inverse(xRot);
        var itemToCtrlPos = invRot * -xPos;
        var ctrlPos = item.transform.position + item.transform.rotation * itemToCtrlPos;
        var ctrlRot = item.transform.rotation * invRot;
        rig.BoneFromController(ctrlPos, ctrlRot, out bonePos, out boneRot);
        return true;
    }

    /// <summary>Seconds after an equip's attach before the local weld gate judges the arm (the attach settles in 0.5 s,
    /// CharacterItems.cs:617 and ReconcileWeld).</summary>
    private const float AttachSettle = 0.5f;

    /// <summary>Arm shortfall (m) past which vanilla's hold spring stops pulling a welded item toward its controller
    /// (<see cref="FollowHeld"/>): the ghost hand's own fade-in start.</summary>
    private const float SpringReachSlack = 0.05f;

    /// <summary>CharacterItems.AttachItem (CharacterItems.cs:641, private), resolved by
    /// <see cref="AvatarPatches.Resolve"/> at install so a renamed member fails the feature, not a physics tick.</summary>
    internal static System.Reflection.MethodBase VanillaAttach;

    /// <summary>How far the <paramref name="left"/> arm (shoulder to wrist of its IK chain) cannot reach
    /// <paramref name="bone"/> right now, metres.</summary>
    internal float ArmShortfall(bool left, Vector3 bone) =>
        PhysicsShoulder(left, out var shoulder, out float arm)
            ? WeldGate.Shortfall(shoulder.N(), bone.N(), arm)
            : 0f;

    /// <summary>The <paramref name="left"/> shoulder of the IK chain moved into the physics body's frame (the chain
    /// is animated, the controller bone is in the world: <see cref="AnimatedOffset"/> apart), and that chain's arm
    /// length.</summary>
    private bool PhysicsShoulder(bool left, out Vector3 shoulder, out float arm)
    {
        shoulder = default;
        arm = 0f;
        var ik = left ? Owner.refs.ikLeft : Owner.refs.ikRight;
        if (ik == null || ik.data.root == null || ik.data.mid == null || ik.data.tip == null)
            return false;
        var root = ik.data.root.position;
        var mid = ik.data.mid.position;
        arm = Vector3.Distance(root, mid) + Vector3.Distance(mid, ik.data.tip.position);
        shoulder = root - AnimatedOffset();
        return true;
    }

    /// <summary>Terrain between the <paramref name="left"/> shoulder and <paramref name="bone"/>, never
    /// <paramref name="item"/>'s own colliders (the Scout Cannon item carries one on Map, #295): the hand is stuck
    /// against it. Cast only while the hand lags past the release distance.</summary>
    private bool ReachBlocked(bool left, Vector3 bone, Item item) =>
        PhysicsShoulder(left, out var shoulder, out _) && MapOnLine(item, shoulder, bone, out _);

    /// <summary>The item's <paramref name="place"/> is shut off from the <paramref name="left"/> shoulder: terrain on
    /// the line either way, so a face turned away from the shoulder counts too and the <c>Place</c> exit never puts
    /// the item through a fence, a rock fin or a one-sided face (#124, #295).</summary>
    private bool PlaceBlocked(bool left, Vector3 place, Item item) =>
        PhysicsShoulder(left, out var shoulder, out _)
        && (MapOnLine(item, shoulder, place, out _) || MapOnLine(item, place, shoulder, out _));

    /// <summary>The nearest map collider on the line <paramref name="from"/> to <paramref name="to"/> that is not
    /// <paramref name="item"/>'s own (front faces only, as any raycast). Fills <see cref="BodyHits"/>: never call it
    /// while reading that buffer.</summary>
    private static bool MapOnLine(Item item, Vector3 from, Vector3 to, out RaycastHit hit)
    {
        hit = default;
        var d = to - from;
        float dist = d.magnitude;
        if (dist < 1e-4f)
            return false;
        int n = Physics.RaycastNonAlloc(
            from,
            d / dist,
            BodyHits,
            dist,
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        );
        bool found = false;
        for (int i = 0; i < n; i++)
        {
            if (
                (!found || BodyHits[i].distance < hit.distance)
                && !BodyHits[i].collider.transform.IsChildOf(item.transform)
            )
            {
                hit = BodyHits[i];
                found = true;
            }
        }
        return found;
    }

    /// <summary>The map collider, not <paramref name="item"/>'s own, that the probe box (<paramref name="centre"/>,
    /// <paramref name="half"/>, <paramref name="rot"/>) starts on and moves into along <paramref name="dir"/>, else null.
    /// A sweep that starts in contact reports distance 0 and no face, so the graze rule judged such a face only by the
    /// centre's line, which misses a face the item's far end presses on: a Way snap put a torch past a slab (b32 d5,
    /// #295). Backed off along the way and swept again, no farther than <paramref name="dist"/> past the start, the box
    /// meets a face ahead of it at a distance; one it only slides along, or one behind it, it still starts in. A face
    /// met from inside a closed mesh is a back face, which casts skip, so an item inside a prop keeps its inside
    /// verdict. A box sunk deeper than its back-off still starts in the face: for the free carry,
    /// <see cref="ShapeRoom"/> samples the item's own shape there. Fills <see cref="BodyHits"/>: never call it while
    /// reading that buffer.</summary>
    private static Collider FaceAhead(
        Item item,
        Vector3 centre,
        Vector3 half,
        Quaternion rot,
        Vector3 dir,
        float dist
    )
    {
        const float back = 2f * ItemFollow.ProbeSkin;
        int n = Physics.BoxCastNonAlloc(
            centre - dir * back,
            half,
            dir,
            BodyHits,
            rot,
            back + Mathf.Min(ItemFollow.ProbeSkin, dist),
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        );
        for (int i = 0; i < n; i++)
        {
            if (
                BodyHits[i].distance > 0f
                && !BodyHits[i].collider.transform.IsChildOf(item.transform)
            )
                return BodyHits[i].collider;
        }
        return null;
    }

    /// <summary>The world holds <paramref name="item"/> back from moving onto its controller-held pose
    /// (<paramref name="target"/>, <paramref name="targetRot"/>): its collider box (<see cref="ProbeBox"/>) is in terrain
    /// or a map prop, or swept toward its place meets one, or a map face turned toward the place lies between (the item
    /// is inside a closed mesh, where neither sees a triangle, #295), or, with <paramref name="bodies"/>, the sweep meets
    /// another character's body. Held items collide with all of these (Item.cs:726), so a free carry would stop there
    /// too, and a snap would jump inside what stopped it (#17, #119, #206).</summary>
    private bool ItemHeldBack(Item item, Vector3 target, Quaternion targetRot, bool bodies)
    {
        var pos = item.rig.position;
        var rot = item.rig.rotation;
        ProbeBox(item, pos, rot, out var centre, out var half);
        ProbeBox(item, target, targetRot, out var place, out _);
        var toPlace = place - centre;
        float dist = toPlace.magnitude;
        heldBackBy = null;
        heldBackBody = null;
        heldBackRoom = float.PositiveInfinity;
        heldByBody = false;
        heldBackInside = false;
        heldBackGrazed = null;
        if (dist < 1e-3f)
            return false;
        var dir = toPlace / dist;
        // The body first: a prop behind a friend must not hide them, or an item pressed on them past the limit could
        // let go and snap inside them (#119, #124); ReachBlocked sees no characters. Local only: a peer's copy passes
        // this client's body (PassBody).
        heldByBody = bodies && OtherBodyInTheWay(centre, half, rot, dir, dist);
        if (heldByBody)
            return true;
        // In the map already: the item itself skin-deep in what its box overlaps (RealShapeIn: a round item's box
        // corners reach a face it does not touch). Never the item's own colliders: the Scout Cannon item carries one on
        // Map and read as held back by itself at every probe (#206).
        int n = Physics.OverlapBoxNonAlloc(
            centre,
            half,
            ProbeOverlaps,
            rot,
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        );
        for (int i = 0; i < n; i++)
        {
            if (
                !ProbeOverlaps[i].transform.IsChildOf(item.transform)
                && RealShapeIn(item, ProbeOverlaps[i], pos, rot)
            )
            {
                heldBackRoom = 0f;
                // In a closed shape, pressed on its inner face, when a face shuts the centre in from its place (gap 1);
                // a centre in front of the face (the weld sinks an apple into a wall, vr.246) is only pressed.
                if (
                    !MapOnLine(item, centre, place, out _)
                    && MapOnLine(item, place, centre, out var shut)
                )
                {
                    heldBackInside = true;
                    heldBackBy = shut.collider;
                }
                return true;
            }
        }
        // shortcut: the sweep translates the box at its current rotation; a far end that turns into a face is left to
        // physics (the carry turns by angular velocity under speculative CCD). Upgrade if a turn is seen to pass one.
        n = Physics.BoxCastNonAlloc(
            centre,
            half,
            dir,
            BodyHits,
            rot,
            dist,
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        );
        float nearest = float.PositiveInfinity;
        Collider by = null;
        bool grazed = false;
        Collider pressed = null;
        Collider firstGrazed = null;
        for (int i = 0; i < n; i++)
        {
            var hit = BodyHits[i];
            if (hit.collider.transform.IsChildOf(item.transform))
                continue;
            // Only the box starts in it (the overlap above found the item clear of it): read below, not as room 0.
            if (hit.distance <= 0f)
            {
                grazed = true;
                if (firstGrazed == null)
                    firstGrazed = hit.collider;
                if (pressed == null && RealShapeIn(item, hit.collider, target, targetRot))
                    pressed = hit.collider;
                continue;
            }
            if (hit.distance < nearest)
            {
                nearest = hit.distance;
                by = hit.collider;
            }
        }
        // A face the box grazes that the item sinks into at its place, or with the centre's way to the place through
        // it, or that the box backed off along its way meets ahead (FaceAhead: one only the far end presses on, b32 d5):
        // pressed on it, a contact's worth of room, so physics holds it there and it is not read as in the map
        // (room 0 would open the Place exit, which puts it through; a hand pushed into a wall slides along it).
        // shortcut: the slide along such a face is capped at ProbeSkin/dt, and while the box starts in a collider its
        // other faces are seen only by the centre's lines and PlaceClear (terrain is often one mesh). The free carry
        // samples the item's own shape along its way (ShapeRoom); upgrade the weld's read to it if a welded item is seen
        // to pass a terrain face (round 4 kept such reads off the weld: vr.87 stays kept at the cannon).
        if (grazed && nearest > ItemFollow.ProbeSkin)
        {
            // Nearer than the sweep's own hit only on a grazed collider: the box holds the centre, so it meets any
            // other no later than the line does.
            if (
                pressed == null
                && MapOnLine(item, centre, place, out var ahead)
                && ahead.distance < nearest
            )
                pressed = ahead.collider;
            if (pressed == null)
                pressed = FaceAhead(item, centre, half, rot, dir, dist);
            if (pressed != null)
            {
                nearest = ItemFollow.ProbeSkin;
                by = pressed;
            }
        }
        if (pressed == null)
            heldBackGrazed = firstGrazed;
        if (by != null)
        {
            heldBackBy = by;
            heldBackRoom = nearest;
            return true;
        }
        // Inside a closed mesh the overlap and the sweep meet nothing, and the carry pressed on its inner face for good
        // (#295 gap 1): a face turned toward the place between it and the item means in the map, room 0.
        if (MapOnLine(item, place, centre, out var inside))
        {
            heldBackBy = inside.collider;
            heldBackRoom = 0f;
            heldBackInside = true;
            return true;
        }
        return false;
    }

    /// <summary>How far the last <see cref="ItemHeldBack"/> found the way clear of the map, metres: 0 with the item
    /// in it, unbounded for a body or a clear way. The free carry moves the item no farther in a tick.</summary>
    private float heldBackRoom;

    /// <summary>The last <see cref="ItemHeldBack"/> found the item inside a closed shape, by the inside line or by an
    /// overlap whose centre a face shuts in from its place: its only way out is its place (#295 gap 1).</summary>
    private bool heldBackInside;

    /// <summary><see cref="ItemHeldBack"/> ran this tick, for <see cref="WeldWhy"/>.</summary>
    private bool heldBackProbed;

    /// <summary>The first collider the last <see cref="ItemHeldBack"/>'s box started in that the graze rule did not
    /// count, for <see cref="WeldWhy"/>.</summary>
    private Collider heldBackGrazed;

    /// <summary>Room for the map colliders around a held item's probe box, its own among them.</summary>
    private static readonly Collider[] ProbeOverlaps = new Collider[16];

    /// <summary>The item <see cref="ProbeBox"/> last read, and its collider box in the item's frame (unscaled).</summary>
    private Item probeItem;
    private bool probeHasBox;
    private Vector3 probeCentre;
    private Vector3 probeHalf;

    /// <summary>The probe every held-item guard casts: the item's own solid colliders' box at the pose
    /// (<paramref name="pos"/>, <paramref name="rot"/>), shrunk by Core <see cref="ItemFollow.ProbeHalf"/>. The
    /// renderer-bounds sphere it replaces missed a long item's far end and read a wall a turned thin one only grazed
    /// (#295 gaps 2 and 5). Read once per item; with no solid collider yet (an equip turns them off) a
    /// <see cref="ItemFollow.ProbeMin"/> cube at its centre (Item.Center, Item.cs:666), read again next time. The
    /// colliders are Item.colliders (Item.cs:530), on and solid once the equip settles (Item.cs:761).</summary>
    private void ProbeBox(
        Item item,
        Vector3 pos,
        Quaternion rot,
        out Vector3 centre,
        out Vector3 half
    )
    {
        if (!ReferenceEquals(item, probeItem) || !probeHasBox)
        {
            probeItem = item;
            probeHasBox = ItemGrabShape.ColliderBox(
                item,
                item.transform.worldToLocalMatrix,
                out var min,
                out var max
            );
            probeCentre = probeHasBox
                ? ((min + max) * 0.5f).U()
                : item.transform.InverseTransformPoint(item.Center());
            probeHalf = probeHasBox ? ((max - min) * 0.5f).U() : Vector3.zero;
        }
        var s = item.transform.lossyScale;
        var scale = new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
        centre = pos + rot * Vector3.Scale(probeCentre, s);
        half = ItemFollow.ProbeHalf(Vector3.Scale(probeHalf, scale).N()).U();
    }

    /// <summary>The item's own solid colliders, put on the pose (<paramref name="pos"/>, <paramref name="rot"/>), sink
    /// into <paramref name="other"/> deeper than <see cref="ItemFollow.ProbeSkin"/>: the narrow phase behind the probe
    /// box, whose corners reach past a round item (a SphereCollider, a convex mesh berry: item-grab-shapes.csv) to a
    /// face it does not touch, which froze the free carry there (#295). True, as the box read, with no solid collider
    /// (an equip) or one PhysX cannot test against a mesh (a concave MeshCollider). Allocation-free.</summary>
    private static bool RealShapeIn(Item item, Collider other, Vector3 pos, Quaternion rot)
    {
        var frame = item.transform;
        var toPose = rot * Quaternion.Inverse(frame.rotation);
        var otherAt = other.transform;
        bool any = false;
        foreach (var col in item.colliders)
        {
            if (col == null || !col.enabled || col.isTrigger || !col.gameObject.activeInHierarchy)
                continue;
            if (col is MeshCollider { convex: false })
                return true;
            any = true;
            var at = col.transform;
            if (
                Physics.ComputePenetration(
                    col,
                    pos + toPose * (at.position - frame.position),
                    toPose * at.rotation,
                    other,
                    otherAt.position,
                    otherAt.rotation,
                    out _,
                    out float depth
                )
                && depth > ItemFollow.ProbeSkin
            )
                return true;
        }
        return !any;
    }

    /// <summary><see cref="RealShapeIn"/> for Core's <see cref="ItemFollow.RoomAlong{TProbe}"/>: the item's own colliders
    /// moved along <c>dir</c> from (<c>pos</c>, <c>rot</c>), against one collider. A struct, so the call allocates nothing.</summary>
    private readonly struct ShapeAlong : ItemFollow.IShapeProbe
    {
        private readonly Item item;
        private readonly Collider other;
        private readonly Vector3 pos;
        private readonly Quaternion rot;
        private readonly Vector3 dir;

        public ShapeAlong(Item item, Collider other, Vector3 pos, Quaternion rot, Vector3 dir)
        {
            this.item = item;
            this.other = other;
            this.pos = pos;
            this.rot = rot;
            this.dir = dir;
        }

        public bool SinksAt(float along) => RealShapeIn(item, other, pos + dir * along, rot);
    }

    /// <summary>How far <paramref name="item"/>'s probe box may move toward its place (<paramref name="target"/>,
    /// <paramref name="targetRot"/>) before the item's own shape sinks into a map collider the box starts in, metres;
    /// infinity if it never does (Core <see cref="ItemFollow.RoomAlong{TProbe}"/>). A sweep from inside a collider sees no
    /// face, and <see cref="FaceAhead"/>'s backed-off box still starts in a slab its corner sits deeper in, while the
    /// item's shape is at most a skin in: from there a Way snap or an unclamped chase put a free torch past a 0.03 m slab
    /// (b37, #295). A collider the shape already sinks into is skipped: <see cref="ItemHeldBack"/> reads that as in the
    /// map, and a pack lying in the ground keeps its snap. The free carry only: the weld's read stays as round 4 left it,
    /// or vr.87's torch would stay kept at the cannon. Fills <see cref="ProbeOverlaps"/>, never <see cref="BodyHits"/>.</summary>
    // shortcut: the room is sampled along the straight way to the place, not along the chase's velocity (the hand's
    // own motion added), as the sweep's room is; sample along v·dt if a free item is seen to pass a face it slides
    // along while the hand sweeps across.
    private float ShapeRoom(Item item, Vector3 target, Quaternion targetRot)
    {
        var pos = item.rig.position;
        var rot = item.rig.rotation;
        ProbeBox(item, pos, rot, out var from, out var half);
        var way = PlaceCentre(item, target, targetRot) - from;
        float dist = way.magnitude;
        float room = float.PositiveInfinity;
        if (dist < 1e-3f)
            return room;
        int n = Physics.OverlapBoxNonAlloc(
            from,
            half,
            ProbeOverlaps,
            rot,
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        );
        for (int i = 0; i < n; i++)
        {
            var other = ProbeOverlaps[i];
            if (other.transform.IsChildOf(item.transform) || RealShapeIn(item, other, pos, rot))
                continue;
            var probe = new ShapeAlong(item, other, pos, rot, way / dist);
            room = Mathf.Min(room, ItemFollow.RoomAlong(dist, ref probe));
        }
        return room;
    }

    /// <summary>This tick's weld gate inputs, kept for <see cref="WeldWhy"/> (#193).</summary>
    private bool weldItemBlocked;
    private bool weldArmBlocked;
    private bool weldPlaceBlocked;
    private bool weldLeft;
    private float weldLag;
    private Vector3 weldCtrlBone;
    private Vector3 weldTarget;
    private Quaternion weldTargetRot = Quaternion.identity;

    /// <summary>Why the weld keeps or lets go of the held item now, naming what each probe meets (#193). Logs and the
    /// self-test only: it casts again and allocates.</summary>
    internal string WeldWhy()
    {
        var item = followItem;
        if (item == null || item.rig == null)
            return "no hand-carried item";
        var body = item.rig;
        var place = PlaceCentre(item, weldTarget, weldTargetRot);
        ProbeBox(item, body.position, body.rotation, out var at, out var half);
        int n = Physics.OverlapBoxNonAlloc(
            at,
            half,
            ProbeOverlaps,
            body.rotation,
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        );
        var centre = new System.Text.StringBuilder();
        for (int i = 0; i < n; i++)
        {
            if (
                !ProbeOverlaps[i].transform.IsChildOf(item.transform)
                && RealShapeIn(item, ProbeOverlaps[i], body.position, body.rotation)
            )
                centre.Append(centre.Length > 0 ? ", " : "").Append(ColliderPath(ProbeOverlaps[i]));
        }
        return System.FormattableString.Invariant(
            $"gate: item held back {weldItemBlocked} (sweep {(!heldBackProbed ? "not cast" : heldBackInside ? "inside " + ColliderPath(heldBackBy) : ColliderPath(heldBackBy))}, body {heldByBody}, grazed [{ColliderPath(heldBackGrazed)}], centre in [{centre}]), arm path blocked {weldArmBlocked} ({LineHit(weldLeft, weldCtrlBone, item, false)}), place blocked {weldPlaceBlocked} ({LineHit(weldLeft, place, item, true)}), lag {weldLag:0.00} m past the arm's shortfall (keep limit {weldGate.KeepLag:0.00}), released {weldGate.Released}, landed by a warp {warpLanded}, item box centre {at}, place {place}"
        );
    }

    /// <summary>What a line from the <paramref name="left"/> shoulder to <paramref name="to"/> meets, skipping
    /// <paramref name="item"/>'s own colliders, and with <paramref name="back"/> the line back too (as
    /// <see cref="PlaceBlocked"/> casts it), for <see cref="WeldWhy"/>.</summary>
    private string LineHit(bool left, Vector3 to, Item item, bool back)
    {
        if (!PhysicsShoulder(left, out var shoulder, out _))
            return "no shoulder";
        float dist = Vector3.Distance(shoulder, to);
        if (MapOnLine(item, shoulder, to, out var hit))
            return System.FormattableString.Invariant(
                $"{ColliderPath(hit.collider)} {hit.distance:0.00} of {dist:0.00} m from shoulder {shoulder} at {hit.point}"
            );
        if (back && MapOnLine(item, to, shoulder, out hit))
            return System.FormattableString.Invariant(
                $"{ColliderPath(hit.collider)} {hit.distance:0.00} of {dist:0.00} m back from the place to shoulder {shoulder} at {hit.point}"
            );
        return System.FormattableString.Invariant($"clear {dist:0.00} m from shoulder {shoulder}");
    }

    /// <summary>A collider's place in the scene for the log: its object, two parents and its root.</summary>
    private static string ColliderPath(Collider c)
    {
        if (c == null)
            return "none";
        var t = c.transform;
        string path = t.name;
        for (int i = 0; i < 2 && t.parent != null; i++)
        {
            t = t.parent;
            path = t.name + "/" + path;
        }
        return $"{path} (root {c.transform.root.name}, layer {LayerMask.LayerToName(c.gameObject.layer)})";
    }

    /// <summary>What the last <see cref="ItemHeldBack"/> sweep or inside line met, for the log; null when the item's
    /// box sits in terrain, which an overlap check cannot name.</summary>
    private Collider heldBackBy;

    /// <summary>The last <see cref="ItemHeldBack"/> met another player's body.</summary>
    private bool heldByBody;

    private Character heldBackBody;

    /// <summary>The other player whose body keeps the local held item in the hand now (the arm's limit reads the same
    /// <see cref="HeldBlockedFresh"/>), else null. The hand-over reads it (#112).</summary>
    internal Character HeldBackBody =>
        Time.fixedTime - heldBlockedAt <= HeldBlockedFresh ? heldBackBody : null;

    /// <summary>The world, not another player's body, holds the local held item off its pose now
    /// (<see cref="ItemHeldBack"/> within <see cref="HeldBlockedFresh"/>): vr.504 excuses the pose error that leaves
    /// (#230).</summary>
    internal bool HeldBackByWorld =>
        Time.fixedTime - heldBlockedAt <= HeldBlockedFresh && !heldByBody;

    /// <summary>The reasons this keep has printed past the limit (<see cref="LogKeptWeld"/>); -1 before its first line.</summary>
    private int keptPastWhy = -1;

    /// <summary>A kept weld's start has been logged and its end not yet (<see cref="LogKeptWeld"/>).</summary>
    private bool keptWeldLogged;

    /// <summary>Rare edges, kept in the log: when a weld keeps an item held back and when it stops, ended only once
    /// the arm's limit has lapsed (<see cref="HeldBlockedFresh"/>), so a probe flickering along a wall logs once. The
    /// numbers tell a real wall from a probe that read a settling item as held back (#121). A keep past the limit
    /// (<see cref="WeldGate.KeepLag"/>) prints why it keeps, since it usually starts under it (#124).</summary>
    private void LogKeptWeld(
        Item item,
        bool kept,
        float toController,
        float shortfall,
        float toItem,
        bool armBlocked,
        bool placeBlocked
    )
    {
        bool holding = kept || Time.fixedTime - heldBlockedAt <= HeldBlockedFresh;
        if (holding != keptWeldLogged)
        {
            keptWeldLogged = holding;
            if (!holding)
                keptPastWhy = -1;
            string state = holding
                ? "kept in the hand, held back by "
                    + (heldBackBy != null ? heldBackBy.name : "the map around it")
                : "no longer held back";
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[avatar.local] {item.name} {state}: hand {toController:0.00} m from its controller (arm {shortfall:0.00} m short), {toItem:0.00} m from the item's grip, item {HeldItemGap:0.00} m from its place, {Owner.data.sinceItemAttach:0.00} s after its attach; {WeldWhy()}"
                )
            );
        }
        if (kept && toController - shortfall > weldGate.KeepLag)
        {
            int why = (armBlocked ? 1 : 0) | (placeBlocked ? 2 : 0) | (heldByBody ? 4 : 0);
            // At most four lines a keep: its first tick past the limit, then each reason the first time it shows.
            if (keptPastWhy < 0 || (why & ~keptPastWhy) != 0)
            {
                keptPastWhy = Mathf.Max(keptPastWhy, 0) | why;
                Plugin.Log.LogInfo(
                    System.FormattableString.Invariant(
                        $"[avatar.local] {item.name} kept past the limit: hand {toController:0.00} m from its controller (arm {shortfall:0.00} m short), arm path blocked {armBlocked}, place blocked {placeBlocked}, by a body {heldByBody}; {WeldWhy()}"
                    )
                );
            }
        }
    }

    /// <summary>The sweep meets a body <see cref="ItemFollow.BodyHoldsItemBack"/> counts. It also lists colliders it
    /// starts inside; the holder's own body is nearly always among them.</summary>
    private bool OtherBodyInTheWay(
        Vector3 centre,
        Vector3 half,
        Quaternion rot,
        Vector3 direction,
        float dist
    )
    {
        int hits = Physics.BoxCastNonAlloc(
            centre,
            half,
            direction,
            BodyHits,
            rot,
            dist,
            HelperFunctions.CharacterMask,
            QueryTriggerInteraction.Ignore
        );
        for (int i = 0; i < hits; i++)
        {
            var body = BodyHits[i].collider.GetComponentInParent<Character>();
            if (
                body != null
                && ItemFollow.BodyHoldsItemBack(
                    body,
                    Owner,
                    Owner.data.carriedPlayer,
                    Owner.data.carrier
                )
            )
            {
                heldBackBy = BodyHits[i].collider;
                heldBackBody = body;
                return true;
            }
        }
        return false;
    }

    /// <summary>Room for the parts of a few bodies around a held item.</summary>
    private static readonly RaycastHit[] BodyHits = new RaycastHit[32];

    /// <summary>How far the world holds the welded item's hand off its controller past the arm's reach, which hand, and
    /// when (physics time) it last did: <see cref="ReachGap(bool, out float)"/> ghosts that hand for it.</summary>
    private float heldBlockedLag;
    private bool heldBlockedLeft;
    private float heldBlockedAt = float.NegativeInfinity;

    /// <summary>Where that hand's ragdoll body was then (physics frame): its arm reaches no further past it
    /// (<see cref="HeldBackReach"/>).</summary>
    private Vector3 heldBlockedHand;

    /// <summary><paramref name="bone"/> (the controller's hand bone, physics frame) held to
    /// <see cref="ItemFollow.HeldBackReach"/> while the weld keeps this hand's item against the world.</summary>
    private Vector3 HeldBackReach(bool left, Vector3 bone) =>
        left == heldBlockedLeft && Time.fixedTime - heldBlockedAt <= HeldBlockedFresh
            ? ItemFollow.HeldBackReach(heldBlockedHand.N(), bone.N()).U()
            : bone;

    /// <summary>Seconds a held-back item stays kept after the last physics tick that saw it, for the arm's limit, the
    /// ghost and the log: past the probe's gaps along a surface (run 21, vr.87: 0.10-0.16 s, the arm pressing again in
    /// each and 5 lines in 0.45 s, #121).</summary>
    private const float HeldBlockedFresh = 0.3f;

    private Rigidbody HandBody(bool left) =>
        Owner.refs.ragdoll.partDict[left ? BodypartType.Hand_L : BodypartType.Hand_R].Rig;

    /// <summary>
    /// Before <c>CharacterItems.HoldItem</c> (CharacterItems.cs:170-179, every physics tick): vanilla pulls the item
    /// toward <c>GetItemHoldPos</c> (:707-717), which <see cref="OnSaveAdditional"/> already points at the controller,
    /// while the weld ties it to the ragdoll hand. That hand only reaches as far as the arm from a shoulder at standing
    /// height, so a stooped controller left the item up to 1.2 m behind (vr50, vr.87). Past that reach the weld lets
    /// go and the item's own velocity carries it onto the controller-held pose; it rejoins the hand when the arm
    /// catches up. Every tracked character, not only the local one: a held item is simulated on each client
    /// (ItemPhysicsSyncer syncs only ground items, ItemPhysicsSyncer.cs:55), so a peer that kept vanilla's weld and
    /// spring for it held the VR player's item and hand where vanilla puts them, 0.3-0.5 m off the hand the VR player's
    /// own client shows (MP run 16: grab, pickup, holster). Local physics only, nothing sent. True skips vanilla's spring.
    /// </summary>
    /// <summary>A peer's copy of a tracked holder carries the held item free of the hand (<see cref="FollowHeld"/>).</summary>
    private bool remoteFree;

    /// <summary>The holding hand's ragdoll body from where its controller puts the hand bone this physics tick, metres;
    /// -1 when the item is not hand-carried or a strap pack waits on the game's weld. Read by the self-test's walk-turn
    /// trace (#265).</summary>
    internal float HeldHandToController { get; private set; } = -1f;

    /// <summary>The holding hand's ragdoll body from its grip on the item this physics tick, metres; -1 when the item is
    /// not hand-carried, infinite with no grip on it. Read by the self-test's walk-turn trace (#265).</summary>
    internal float HeldHandToItem { get; private set; } = -1f;

    internal bool FollowHeld(Item item)
    {
        HeldItemGap = -1f;
        HeldHandToController = -1f;
        HeldHandToItem = -1f;
        OnGameHold = false;
        KeepPass();
        KeepMapPass(item);
        bool equipWatch = GripMath.InWeldWatch(
            Time.fixedTime,
            equipWatchAt,
            Time.fixedDeltaTime,
            EquipWatch
        );
        bool otherWatch = GripMath.InWeldWatch(
            Time.fixedTime,
            otherWatchAt,
            Time.fixedDeltaTime,
            EquipWatch,
            0.5f
        );
        if ((equipWatch || otherWatch) && item != null && item.rig != null && itemJoint != null)
        {
            var weldHand = HandBody(itemJointLeft);
            float slip = GripMath.WeldSlip(
                item.rig.linearVelocity.N(),
                item.rig.worldCenterOfMass.N(),
                weldHand.linearVelocity.N(),
                weldHand.angularVelocity.N(),
                weldHand.worldCenterOfMass.N()
            );
            if (equipWatch)
            {
                EquipWeldPeakHand = Mathf.Max(EquipWeldPeakHand, weldHand.linearVelocity.magnitude);
                EquipWeldPeakSlip = Mathf.Max(EquipWeldPeakSlip, slip);
            }
            if (otherWatch && slip > OtherWeldPeakSlip)
            {
                OtherWeldPeakSlip = slip;
                OtherWeldSlipCaller = otherWatchCaller;
            }
        }
        if (turnOwed)
            TurnOwed(item);
        if (
            item == null
            || item.rig == null
            || armBlend.Weight <= 0f
            || !TryGetItemWorldPose(out var target, out var targetRot)
        )
        {
            // Only the holding hand is missing, the arms still driven: a local strap pack keeps riding free.
            if (RidesGameHold(item))
                return CarryOnGameHold(item);
            // A worn rocket's ride starts from the game's own two-hand hold, both hands on its grips, as flat play flies
            // it: whatever holds the item once the arms are let go (Core ItemFollow.RideGoesToGameHold, #250).
            bool ride =
                item != null
                && item.rig != null
                && ReferenceEquals(item, followItem)
                && RocketRide(Owner)
                && ItemFollow.RideGoesToGameHold(
                    armBlend.Weight,
                    GameWeld(BodypartType.Hand_R, item.rig, false)
                );
            // No hand-carried pose (arms ragdolled, no tracking): back to vanilla's weld, body collisions restored.
            haveLastTarget = false;
            if (weldGate.Released || remoteFree || ride)
            {
                if (ride && Owner.IsLocal)
                    Plugin.Log.LogInfo(
                        $"[avatar.local] {item.name} to the game's hold for the rocket ride, from {(itemJoint != null ? "our weld" : weldGate.Released ? "the free carry" : "no joint")}"
                    );
                weldGate.Reset();
                remoteFree = false;
                // Only the item the carry had free: a gate the last item left released must not weld or hand back
                // the next one in the middle of its equip (Core ItemFollow.GoesBackToAWeld, #257).
                if (
                    item != null
                    && item.rig != null
                    && ItemFollow.GoesBackToAWeld(true, ReferenceEquals(item, followItem))
                )
                {
                    EndPassBody();
                    // Ours goes now: the hand-back puts both hands on the game's grips this tick
                    // (CharacterItems.cs:643-651), and a joint left to the end of the frame held the item for the
                    // physics steps between.
                    DestroyItemJoint(now: true);
                    // Ours when the pose allows it, else the game's own two-hand weld, which ReconcileWeld replaces with
                    // ours once the holding hand is tracked again.
                    if (!WeldEased(item, "back from the free carry", false))
                        HandBack(item);
                }
            }
            return false;
        }
        if (!ReferenceEquals(item, followItem))
        {
            followItem = item;
            weldGate.Reset();
            remoteFree = false;
            warpLanded = false;
            // A peer's copy follows its holder's pose, whatever holds the holder's own item.
            if (Owner.IsLocal)
                taken.Taken();
            // A pass made at the attach (AttachToHoldingHand) stays.
            if (!ReferenceEquals(passItem, item))
                EndPassBody();
            haveLastTarget = false;
        }
        float dt = Time.fixedDeltaTime;
        var body = item.rig;
        HeldItemGap = Vector3.Distance(body.position, target);
        HeldItemPlace = target;
        bool left = Pose.ItemInLeftHand;
        // The arm, not the item: the ragdoll hand against where its controller puts the hand bone, and against where
        // the item's grip puts it.
        var hand = HandBody(left).position;
        var rig = left ? leftRig : rightRig;
        rig.BoneFromController(
            left ? Pose.LeftHandPosition : Pose.RightHandPosition,
            left ? Pose.LeftHandRotation : Pose.RightHandRotation,
            out var ctrlBone,
            out var ctrlBoneRot
        );
        // Both hands on it: the arm reaches for the hand's grip on the item between them.
        TwoHandGrip(left, ref ctrlBone, ref ctrlBoneRot);
        // The item rides the hand's shift while it eases out, so vanilla's spring and the weld pull the same way.
        if (!Pose.TwoHandHold)
            ctrlBone += HeldEaseShift(left);
        float toItem = HandBoneOnItem(item, left, out var itemBone, out _)
            ? Vector3.Distance(hand, itemBone)
            : float.PositiveInfinity;
        HeldHandToItem = toItem;
        // A pack on its strap never rides the weld (Core ItemFollow.RidesFree, #257): the gate stays let go, so
        // neither its rejoin nor ReconcileWeld welds it, and a weld that predates the carry (the game's two-hand one,
        // made with no fresh pose) goes on this tick.
        bool strap = Owner.IsLocal && hold.Strap;
        // On the game's weld while the arms blend back (an equip at a get-up): taken mid-blend, both joints broke under
        // a half-driven arm and kicked the hip to 2.2 m/s (vr.594b). The free carry takes it at the blend's end.
        if (ItemFollow.StrapWaitsOnWeld(strap, weldGate.Released, armBlend.Weight))
            return false;
        bool strapLetGo = strap && !weldGate.Released;
        if (strapLetGo)
            weldGate.LetGo();
        bool wasFree = Owner.IsLocal ? weldGate.Released : remoteFree;
        float toController = Vector3.Distance(hand, ctrlBone);
        HeldHandToController = toController;
        float shortfall = ArmShortfall(left, ctrlBone);
        // A peer always carries the item free of the hand on the holder's controller pose, its hand on the arm IK:
        // judging the weld by its own lagging copy of the arm welded it when the holder's client had let go, and the
        // weld dragged the hand 0.3 m under where the holder shows it (MP run 17, pickup). Its copy is guarded all the
        // same, always and without bodies (it passes this client's body): it went into props unguarded (#295 gap 4).
        // The local gate waits for the equip's own attach to settle (CharacterItems.cs:600-618, sinceItemAttach): at
        // spawn the arm is still on its way and was 0.71 m off, which let the passport go (MP run 20).
        // Cast only while the hand lags or the item is free. Walking or not, as vanilla keeps a held item against a
        // wall: run 18 let the apple go as the controller rose with the stick idle (vr.246, #17). Kept, the arm stops
        // pressing for the controller (heldBlockedHand, OnConfigureIK), so the item's contact never lifts the body:
        // the torch held on the cannon pushed the body up onto it (vr.87, #116). Not on a freshly given item, as the
        // gate below waits: a hit would stop an arm still on its way to it (vr.244, #121). Past WeldGate.KeepLag the
        // weld keeps only with the way shut (armBlocked, placeBlocked), else a reach past a prop leaves the item up to
        // 1.3 m off its controller (#124). The arm's limit and the spring still read the probe's hit, so the arm does
        // not press during the hold and the hand cannot close under the limit and reset it. The probe is the item's
        // own collider box, its far end and its thin side alike (#295). Landed by a warp, probed with the hand on its
        // controller too: the warp moved both, so no lag asks (#295).
        bool probes =
            !Owner.IsLocal
            || weldGate.ProbesHeldBack(
                toController - shortfall,
                EquipSettled,
                heldShiftOn && shortfall > SpringReachSlack,
                warpLanded && !Warped
            );
        heldBackProbed = probes;
        // Landed by a warp, past its window: its box in the map holds it back however its own shape and the sweep read
        // it (Core ItemFollow.WarpHeldBack), so placeBlocked below still asks the shoulder line (#124). Through both
        // faces of the thin shell they read a graze only, and nothing took the torch out (b48 rc3, #295).
        bool landedProbe = warpLanded && !Warped && probes;
        bool landedInMap = landedProbe && MapInBox(item, body.position, body.rotation) != null;
        bool itemBlocked = ItemFollow.WarpHeldBack(
            probes && ItemHeldBack(item, target, targetRot, Owner.IsLocal),
            landedProbe,
            landedInMap
        );
        bool armBlocked =
            Owner.IsLocal && toController > weldGate.Release && ReachBlocked(left, ctrlBone, item);
        // Where the item's box goes: its pivot can sit far from it (the spike's collider runs 0.08-0.70 m ahead of its
        // pivot, the apple's pivot is at its top). A line from the shoulder hits a wall whether the point is in it or
        // behind it, and the line back sees a face turned away from the shoulder.
        bool placeBlocked =
            itemBlocked
            && (heldByBody || PlaceBlocked(left, PlaceCentre(item, target, targetRot), item));
        // Judged on the item: free, only its own gap tells it rests far off while the hand is back (#295 gap 6).
        bool pastKeep = HeldItemGap - shortfall > weldGate.KeepLag;
        // A warp drops the item wherever it lands, colliders back on (Character.cs:1934-1940, 1966-1975,
        // 1994-2000): sunk in the cannon's hull, vr.87's torch was kept until the hand pulled 0.5 m away for 0.9 s
        // (b41 g1). Landed, it counts as shut in, as an item inside a closed shape. Read after the warp window only:
        // its colliders are off for part of it and its place is stale until the view follows. Seen clear only free
        // of the map (Core ItemFollow.WarpSeenClear): a held-back read with room left (b46 w6), or one whose own-shape
        // test missed a face its box starts in (b47 rc2/rc3), let the latch go with the torch still through the shell.
        // The box test also covers the item on its place, where ItemHeldBack reads nothing (dist < 1e-3).
        bool wasLanded = warpLanded;
        warpLanded = ItemFollow.WarpLanded(
            warpLanded,
            Warped,
            landedProbe
                && ItemFollow.WarpSeenClear(itemBlocked, landedInMap)
                && !PlaceBlocked(left, PlaceCentre(item, body.position, body.rotation), item),
            Time.time - Owner.timeLastWarped
        );
        bool shutIn = itemBlocked && (heldBackInside || warpLanded);
        weldItemBlocked = itemBlocked;
        weldArmBlocked = armBlocked;
        weldPlaceBlocked = placeBlocked;
        weldLeft = left;
        weldLag = toController - shortfall;
        weldCtrlBone = ctrlBone;
        weldTarget = target;
        weldTargetRot = targetRot;
        // Once per warp: what the probe read when the latch let go, so a rig run shows the clearing tick (#295 b47 rc3).
        if (wasLanded && !warpLanded && Owner.IsLocal)
        {
            float since = Time.time - Owner.timeLastWarped;
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[avatar.local] {item.name} no longer landed by a warp {since:0.00} s after it ({(since >= ItemFollow.WarpLandedFor ? "time cap" : "seen clear")}), room {heldBackRoom:0.000}, item {HeldItemGap:0.00} m from its place; {WeldWhy()}"
                )
            );
        }
        // A welded item inside a closed shape, or one a warp left in or behind a prop, goes to its clear place by the
        // free carry's Place exit this tick (#295 gap 1); the keep stays when that place is shut (#124). Only inside:
        // one the weld presses into a wall reads as in the map too, and letting it go jumped vr.246's apple off its
        // weld and case 4's torch across a slab (b29). Its gate keeps it (#17) and lets go past the keep limit.
        if (
            Owner.IsLocal
            && !weldGate.Released
            && shutIn
            && ItemFollow.SnapAsks(HeldItemGap, Warped, true, true, placeBlocked, false)
                == ItemFollow.SnapProbe.Place
            && PlaceOpen(item, target, targetRot)
        )
            weldGate.LetGo();
        // Just taken and caught on its way to the hand, in the case it lay in or between that and the next thing: the
        // keep is for an item the player presses on a wall, and nobody has pressed this one anywhere (#383).
        float back = -1f;
        var exit = target;
        if (
            taken.Update(
                EquipSettled && !Warped && !warpLanded,
                itemBlocked,
                heldByBody,
                HeldItemGap,
                dt
            )
            && Time.fixedTime - caughtTriedAt >= CaughtRetry
        )
        {
            caughtTriedAt = Time.fixedTime;
            back = OpenBack(item, left, target, targetRot, out exit);
            if (back >= 0f)
                weldGate.LetGo(TakenItem.HandComes);
        }
        // A hand change stays free until its ease ends; the rejoin then judges the arrival (#230).
        // A free item inside a closed prop stays free until its place opens: a rejoin there welded the hand onto its
        // grip inside the box and dragged it out through a face (b32 d3, #295).
        bool free =
            ItemFollow.RidesFree(Owner.IsLocal, strap)
            || (HandingOff && weldGate.Released)
            || (
                (Owner.data.sinceItemAttach > AttachSettle || weldGate.Released)
                && weldGate.Update(
                    toController,
                    toItem,
                    dt,
                    shortfall,
                    armBlocked,
                    itemBlocked,
                    placeBlocked,
                    shutIn
                )
            );
        remoteFree = !Owner.IsLocal;
        bool heldBack = ItemFollow.ArmHeldBack(itemBlocked, free, strap);
        if (heldBack)
        {
            // The weld keeps the item on a hand the world holds back: the ghost shows where the controller is.
            // A strap pack rides free of the hand, so its hand stays at its strap: the pack's own lag is shown, and
            // the arm reaches no further than where the pack hangs (#257).
            bool onStrap = free && toItem < float.PositiveInfinity;
            heldBlockedLag =
                (onStrap ? Vector3.Distance(itemBone, ctrlBone) : toController) - shortfall;
            heldBlockedLeft = left;
            heldBlockedAt = Time.fixedTime;
            heldBlockedHand = onStrap ? itemBone : hand;
        }
        if (Owner.IsLocal)
            LogKeptWeld(item, heldBack, toController, shortfall, toItem, armBlocked, placeBlocked);
        if (free != wasFree && Owner.IsLocal)
        {
            // Rare edges, kept in the log: why a held item left or rejoined the hand.
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[avatar.local] {item.name} {(free ? "left" : "rejoined")} the hand weld: hand {toController:0.00} m from its controller (arm {shortfall:0.00} m short), {toItem:0.00} m from the item's grip, crouching {Owner.data.isCrouching}, held back by the world or a body {itemBlocked}; {WeldWhy()}"
                )
            );
        }
        if (!free)
        {
            // A declined weld (arms still blending, a stale pose) is retried by ReconcileWeld, or the item would ride
            // vanilla's spring alone after a hand change (#230).
            if (wasFree)
            {
                // The whole gap is ridden, so an item put short of its place keeps it too: welded on the hand, on a short arm
                // it went from 0.17 m back to 0.50 m off its place and took 1.3 s to return (#383).
                // As the equip welds (#393): the item turns to the hand about its grip (or owes the turn while that
                // meets the map), and the weld rides the whole gap, eased closed by its anchor. Moved and turned in one
                // write, a ClimbingSpike's rejoin took the hand 0.41 m and 79 degrees (vr.393).
                if (!WeldEased(item, "rejoin", false))
                    handoffReweld = true;
                // A clear rejoin at its place returns the item where the free carry held it, unlike a slab's false
                // clear (#295), unless the weld rode a gap. Its gap is read after the turn moved it.
                else
                    anchorRide.Rejoined(
                        itemBlocked,
                        Vector3.Distance(body.position, target),
                        weldGate.Rejoin,
                        weldRide
                    );
            }
            // Only on a real move: a write may rebuild the joint's frame from the bodies' poses now (#23).
            if (itemJoint != null && itemJointLeft == left)
            {
                var want = HeldShift(left, ctrlBone);
                var current = itemJoint.anchor;
                var move = want - current;
                // Held back, the item rides no farther out: the shift carried a welded torch 0.15 m into a prop its
                // short arm's controller was put in (#206). It may still come back in, along the way it went out.
                // After a weld or that, it rides one ProbeSkin a tick (Core AnchorRideOut): written in one step, 0 to
                // 0.26 m, it threw a welded torch through a 0.03 m slab (#295).
                var anchor = anchorRide
                    .Next(
                        current.N(),
                        want.N(),
                        // A gap ridden from a wall counts as held back until the probes judge the settled equip.
                        itemBlocked || (rideHeld && !EquipSettled),
                        move.sqrMagnitude > 0f
                            ? HandBody(left).transform.TransformVector(move).magnitude
                                / move.magnitude
                            : 1f,
                        dt
                    )
                    .U();
                if (ArmReach.AnchorMoved(current.N(), anchor.N()))
                    itemJoint.anchor = anchor;
            }
            // Welded or free, the held item passes through its holder's body: crouched at a stoop, a welded apple
            // met the knees and held the hand 0.31 m off its controller while the free one, already passing the
            // body, let the same arm reach 0.12 m (vr65-66 vr.230).
            if (!ReferenceEquals(passItem, item) && EquipSettled)
            {
                PassBody(item);
                Plugin.Log.LogInfo(
                    $"[avatar.local] {item.name} held: passes the body, kinematic now {body.isKinematic} (its weight is cancelled each tick it is not), weld {(itemJoint != null ? "ours" : "the game's")}"
                );
            }
            // Welded, the item hangs its whole weight (prefab mass 5, against a hand part far lighter) on the arm's
            // muscles: the hand sat 0.2-0.25 m under its controller while the empty hand reached it (MP run 23).
            // Cancel the item's gravity so the arm carries only its own; vanilla's spring and torque still place it.
            // Local physics only, as the weld itself. Whoever welded it: right after an equip or a draw from a slot,
            // before ReconcileWeld swaps it for ours, the game's two-hand weld hangs it on both arms (MP run 24, holster).
            if (body.useGravity && !body.isKinematic)
                body.AddForce(-Physics.gravity, ForceMode.Acceleration);
            lastTarget = target;
            haveLastTarget = true;
            // Vanilla's spring is an outside force on the item (CharacterItems.cs:172). Toward a controller the arm
            // cannot reach, the weld hands it to the arm and the whole body: a held item lifted its holder toward the
            // raised hand, taller than standing (tester, OpenXR Touch). Out of reach the arm alone carries the item.
            // Held back by the world, nothing presses it on what holds it (#116).
            return Owner.IsLocal && (shortfall > SpringReachSlack || itemBlocked);
        }
        // Free: no joint may hold it, whoever made it.
        bool gameLeft = false,
            gameRight = false;
        if (!wasFree || itemJoint != null || strapLetGo)
        {
            // Both at once, not at the end of the frame as Destroy leaves them. Ours pulled a rope shooter put 0.2 m off
            // its place back into the case it came from, 0.57 m off a tick later (#383).
            DestroyItemJoint(now: true);
            // The game's: the snap below puts the pack up to half a metre off, and with both hands still jointed to its
            // 50 kg for the physics steps left in the frame that threw the body at 2 m/s, 0.44 m (vr.594b: a lost hand's
            // return, a get-up; #230).
            gameLeft = GameWeld(BodypartType.Hand_L, body, true, true);
            gameRight = GameWeld(BodypartType.Hand_R, body, true, true);
        }
        if (
            !ReferenceEquals(passItem, item)
            && ItemFollow.PassesBodyFree(EquipSettled, gameLeft || gameRight, hold.Strap)
        )
            PassBody(item);
        var handVelocity = haveLastTarget && dt > 0f ? (target - lastTarget) / dt : Vector3.zero;
        lastTarget = target;
        haveLastTarget = true;
        // The game sets Discrete on held items every Update (Item.cs:563-575), so the free carry at 4.7 m/s passed a
        // concave mesh's triangles (#206); once welded again, the game's Update restores Discrete. Local and peer alike.
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        // Local or a peer's copy alike (#295 gap 4): an item nothing holds back snaps along a clear way, and one the
        // world holds back leaves through its place once that is clear and reachable, stuck (inside a closed prop, gap
        // 1, or in the map with no gate: a strap pack #257, a peer's copy gap 4) or past the keep limit (gap 6). That
        // exit undoes a refused snap, so a peer needs no gate (Core ItemFollow.SnapAsks). Held back means the sweep's
        // face, or the item's own shape meeting a face its box starts in, which the sweep reads as clear (ShapeRoom: a
        // Way snap or the chase put a free torch through case 4's slab, b37).
        // ItemHeldBack's reads, fresh only when it ran and found the item held back (an unprobed strap pack keeps old
        // ones).
        bool stuck =
            itemBlocked
            && ItemFollow.Stuck(shutIn, ItemFollow.RidesFree(Owner.IsLocal, strap), heldBackRoom);
        // Pinned by the sweep already (in the map, or pressed at a skin), the shape can give no less room.
        // shortcut: ArmHeldBack above reads the sweep alone, so a strap pack only its shape holds lets its hand go on to the
        // controller (the strap split #257 guards); read shapeHeld there too if a strap pack is seen to split so.
        float shapeRoom =
            itemBlocked && heldBackRoom <= ItemFollow.ProbeSkin
                ? float.PositiveInfinity
                : ShapeRoom(item, target, targetRot);
        bool shapeHeld = !itemBlocked && shapeRoom < float.PositiveInfinity;
        // Its place shut off from the shoulder, as placeBlocked is for a sweep wall; cast only when the exit is asked.
        bool placeShut =
            placeBlocked
            || (
                shapeHeld
                && pastKeep
                && PlaceBlocked(left, PlaceCentre(item, target, targetRot), item)
            );
        var probe = ItemFollow.SnapAsks(
            HeldItemGap,
            Warped,
            itemBlocked || shapeHeld,
            stuck,
            placeShut,
            pastKeep
        );
        if (
            back >= 0f
            || probe == ItemFollow.SnapProbe.Unguarded
            || (probe == ItemFollow.SnapProbe.Way && SnapClear(item, target, targetRot))
            || (probe == ItemFollow.SnapProbe.Place && PlaceOpen(item, target, targetRot))
        )
        {
            if (back >= 0f)
            {
                taken.Done();
                heldBlockedAt = float.NegativeInfinity;
                string where =
                    back > 0f
                        ? System.FormattableString.Invariant(
                            $"{back:0.00} m short of its place, the nearest open spot"
                        )
                        : "there, its place is clear";
                Plugin.Log.LogInfo(
                    System.FormattableString.Invariant(
                        $"[avatar.local] {item.name} was caught on its way to the hand {Owner.data.sinceItemAttach:0.00} s after its attach, {HeldItemGap:0.00} m from its place, by {ColliderPath(heldBackBy)}: put {where}"
                    )
                );
            }
            else if (probe == ItemFollow.SnapProbe.Place)
            {
                // The hand follows at once: its limit would hold it at the old place for HeldBlockedFresh.
                heldBlockedAt = float.NegativeInfinity;
                // At most once a second: an item in the map can take this exit at any gap, once per contact.
                if (Owner.IsLocal && Time.time - placeLoggedAt >= 1f)
                {
                    placeLoggedAt = Time.time;
                    Plugin.Log.LogInfo(
                        System.FormattableString.Invariant(
                            $"[avatar.local] {item.name} was {(itemBlocked && heldBackInside ? "inside a closed prop" : shutIn ? "put in or behind a prop by a warp" : stuck ? "stuck in the map" : "held back past the keep limit")} {HeldItemGap:0.00} m from its place: put there, its place is clear"
                        )
                    );
                }
            }
            // Too far to chase: put it in its place (a caught item as near as the world lets it), moving with the hand.
            SnapCount++;
            body.position = exit;
            body.rotation = targetRot;
            body.linearVelocity = ItemFollow.SnapVelocity(handVelocity.N(), dt).U();
            body.angularVelocity = Vector3.zero;
        }
        else
        {
            // Held back by the map, no farther than the sweep found clear: a refused snap otherwise chased a jumped
            // target at MaxSpeed and pressed the torch through a prop's face in two ticks (#206).
            // In the map it does not move at all (room 0): a way out read from the colliders is unreliable on a
            // concave mesh. The Place exit above takes it out once stuck or past the keep limit, its place clear and
            // reachable (#295).
            // Nor past a face its box starts in that its own shape moves into (shapeRoom, b37).
            body.linearVelocity = Vector3.ClampMagnitude(
                ItemFollow.Velocity(body.position.N(), target.N(), handVelocity.N(), dt).U(),
                dt > 0f
                    ? Mathf.Min(itemBlocked ? heldBackRoom : float.PositiveInfinity, shapeRoom) / dt
                    : float.PositiveInfinity
            );
            body.angularVelocity = ItemFollow.Spin(body.rotation.N(), targetRot.N(), dt).U();
        }
        // Diagnostics only while the lean trace runs (rig.camera's trace window), and only when something changed: a
        // free item that sits still logged the same line 84 times.
        if (Rig.RigDriver.LeanTraceDue(ref freeLogAt))
        {
            // Whether a free item that lags sits against the world: its target inside terrain or props.
            bool blocked = Physics.CheckSphere(
                target,
                0.03f,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            );
            float lag = toController - shortfall;
            if (
                !wasFree
                || blocked != freeLoggedBlocked
                || Mathf.Abs(HeldItemGap - freeLoggedGap) >= FreeLogStep
                || Mathf.Abs(lag - freeLoggedLag) >= FreeLogStep
            )
            {
                freeLoggedBlocked = blocked;
                freeLoggedGap = HeldItemGap;
                freeLoggedLag = lag;
                Plugin.Log.LogInfo(
                    System.FormattableString.Invariant(
                        $"[avatar.local] {item.name} free of the hand: {HeldItemGap:0.00} m from its place, speed {body.linearVelocity.magnitude:0.0} m/s, target in geometry {blocked}, held back by the world {itemBlocked}, shape room {shapeRoom:0.00} m, hand {toController:0.00} m from its controller (arm {shortfall:0.00} m short)"
                    )
                );
            }
        }
        return true;
    }

    /// <summary>Self-test (vr.594b): the last physics tick carried the local pack free on the game's hold
    /// (<see cref="CarryOnGameHold"/>).</summary>
    internal bool OnGameHold { get; private set; }

    /// <summary>The local strap pack <paramref name="item"/> has its holding hand out of tracking while the arms are
    /// driven at all (Core <see cref="ItemFollow.RidesGameHold"/>).</summary>
    private bool RidesGameHold(Item item)
    {
        bool arms = item != null && item.rig != null && armBlend.Weight > 0f && ArmsCarry(item);
        var pose = Pose;
        return ItemFollow.RidesGameHold(
            arms && Owner.IsLocal && hold.Strap,
            arms,
            pose.ItemInLeftHand ? pose.HasLeftHand : pose.HasRightHand
        );
    }

    /// <summary>
    /// The local strap pack with its holding hand out of tracking and the arms still driven (Core
    /// <see cref="ItemFollow.RidesGameHold"/>): it rides free on the game's own hold (CharacterItems.cs:707-717, the
    /// look rotation), where the game's arm animation puts that hand, and keeps passing its holder's body until the
    /// hand is back. Any game weld on it goes at once (an equip made with the hand lost), each tick it is looked
    /// for, since the equip's attach can come at any tick. True skips vanilla's spring.
    /// </summary>
    private bool CarryOnGameHold(Item item)
    {
        // On the game's weld while the arms blend back, as FollowHeld's own path: a get-up with the holding hand out of
        // tracking broke both joints mid-blend the same way (Core ItemFollow.StrapWaitsOnWeld, vr.594b).
        if (ItemFollow.StrapWaitsOnWeld(true, weldGate.Released, armBlend.Weight))
            return false;
        var body = item.rig;
        var target = GameHoldPos();
        var rot = Quaternion.LookRotation(Owner.data.lookDirection, Owner.data.lookDirection_Up);
        OnGameHold = true;
        haveLastTarget = false;
        // The carry has this item now, as FollowHeld's own path notes it: a hand-back later is this item's.
        if (!ReferenceEquals(item, followItem))
        {
            followItem = item;
            remoteFree = false;
            warpLanded = false;
            taken.Taken();
            if (!ReferenceEquals(passItem, item))
                EndPassBody();
        }
        if (!weldGate.Released)
            weldGate.LetGo();
        DestroyItemJoint();
        GameWeld(BodypartType.Hand_L, body, true, true);
        GameWeld(BodypartType.Hand_R, body, true, true);
        if (!ReferenceEquals(passItem, item))
            PassBody(item);
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        // The body's own motion stands in for the hand's: the hold moves with the hip.
        var carried = hip.Rig.linearVelocity;
        // A warp moves the hold past whatever lies between: unguarded then, as on the strap pose (SnapAsks).
        var probe = ItemFollow.SnapAsks(
            Vector3.Distance(body.position, target),
            Warped,
            false,
            false,
            false,
            false
        );
        if (
            probe == ItemFollow.SnapProbe.Unguarded
            // Nor into a face its box starts in that its shape moves into (ShapeRoom), which SnapClear's sweep reads as
            // clear (#295).
            || (
                probe == ItemFollow.SnapProbe.Way
                && SnapClear(item, target, rot)
                && float.IsPositiveInfinity(ShapeRoom(item, target, rot))
            )
        )
        {
            body.position = target;
            body.rotation = rot;
            body.linearVelocity = carried;
            body.angularVelocity = Vector3.zero;
        }
        else
        {
            float dt = Time.fixedDeltaTime;
            body.linearVelocity = ItemFollow
                .Velocity(body.position.N(), target.N(), carried.N(), dt)
                .U();
            body.angularVelocity = ItemFollow.Spin(body.rotation.N(), rot.N(), dt).U();
        }
        return true;
    }

    /// <summary>Where the game holds an item, pushed off terrain: <c>CharacterItems.GetItemHoldPos(item, true)</c>
    /// (CharacterItems.cs:707-717) with the game's own cached Terrain and Map mask. The game's method builds that
    /// mask with <c>LayerMask.GetMask</c> on every call (:711), a params array each physics tick of a lost hand.</summary>
    private Vector3 GameHoldPos()
    {
        var refs = Owner.refs;
        var at = refs.hip.transform.position;
        var reach = refs.animationItemTransform.position - refs.animationHipTransform.position;
        float length = reach.magnitude;
        if (length < 1e-4f)
            return at + reach;
        var along = reach / length;
        return at
            + (
                Physics.Raycast(
                    at - 0.2f * along,
                    along,
                    out var hit,
                    length + 0.2f,
                    HelperFunctions.terrainMapMask
                )
                    ? ItemFollow.GameHoldReach(hit.distance) * along
                    : reach
            );
    }

    /// <summary>After <c>CharacterItems.UnAttachItem</c> (dropped, thrown, switched): the weld gate starts over, so
    /// what the last item left in it (a pack riding free with its hand lost keeps it released for as long) never
    /// reaches the next item's equip (#257).</summary>
    internal void ResetWeldGate() => weldGate.Reset();

    /// <summary>The equip has re-enabled the item's colliders (CharacterItems.cs:612-631, sinceItemAttach reset at
    /// :617): ignore pairs set while they are disabled are dropped by the physics engine. Our weld passes the body at
    /// once (<see cref="AttachToHoldingHand"/>); this is the fallback for the game's own weld.</summary>
    private bool EquipSettled => Owner.data.sinceItemAttach > AttachSettle;

    /// <summary>Where the item's probe box centre goes on its controller-held pose: its pivot can sit far from it.</summary>
    private Vector3 PlaceCentre(Item item, Vector3 target, Quaternion targetRot)
    {
        ProbeBox(item, target, targetRot, out var centre, out _);
        return centre;
    }

    /// <summary>A warp turns the held item's colliders off (Character.cs:1934-1941, back on at :1995-2000) and moves the
    /// item with the ragdoll each step (:1961-1976); FollowHeld's velocity writes meanwhile fight that move, so a free
    /// item's target jumps by the warp vector and the snap must cross whatever lies between, unguarded (the case
    /// SnapGap is for). The same 1 s window as AvatarPatches' warp check (warping Character.cs:284, timeLastWarped
    /// :282, set at :1948).</summary>
    private bool Warped => Owner.warping || Time.time - Owner.timeLastWarped < 1f;

    /// <summary>Nothing of the map, the item's own colliders aside, between the item's probe box and where it goes
    /// on (<paramref name="target"/>, <paramref name="targetRot"/>), nor there: a snap past a wall put a free torch inside
    /// the scout cannon's concave mesh, where the weld then kept it (#206), and a long item's far end crossed a face its
    /// centre missed (#295 gap 2), or one only its far end pressed on (b32 d5). The line back sees faces turned away
    /// from the item, which casts skip (queriesHitBackfaces is off); the item's own colliders kept the Scout Cannon
    /// item from ever snapping (gap 3).</summary>
    private bool SnapClear(Item item, Vector3 target, Quaternion targetRot)
    {
        var rot = item.rig.rotation;
        ProbeBox(item, item.rig.position, rot, out var from, out var half);
        var place = PlaceCentre(item, target, targetRot);
        var d = place - from;
        float dist = d.magnitude;
        if (dist >= 1e-3f)
        {
            // shortcut: the box sweeps at the item's current rotation; a far end crossing a face only while turning is
            // missed, the place itself is checked at targetRot. Upgrade if a snap is seen to put an end through one.
            int n = Physics.BoxCastNonAlloc(
                from,
                half,
                d / dist,
                BodyHits,
                rot,
                dist,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            );
            bool grazed = false;
            for (int i = 0; i < n; i++)
            {
                var hit = BodyHits[i];
                if (hit.collider.transform.IsChildOf(item.transform))
                    continue;
                // One the box only starts in (see ItemHeldBack) is passed if the item clears it at its place, the
                // centre's line below does not cross it, and the box backed off does not meet it ahead (FaceAhead).
                if (hit.distance > 0f || RealShapeIn(item, hit.collider, target, targetRot))
                    return false;
                grazed = true;
            }
            if (
                grazed
                && (
                    MapOnLine(item, from, place, out _)
                    || FaceAhead(item, from, half, rot, d / dist, dist) != null
                )
            )
                return false;
            if (MapOnLine(item, place, from, out _))
                return false;
        }
        return PlaceClear(item, target, targetRot);
    }

    /// <summary>What <see cref="AttachAtEquip"/> asks before it moves the just-equipped item onto the picked hand:
    /// nothing of the map on the centre's line either way, the item's own colliders skipped (#295 gap 3), and
    /// <paramref name="why"/> names the line that refused. Not <see cref="SnapClear"/>'s box sweep: a Glider's
    /// 3.1 x 2.0 m box swept up to a metre met any rock beside the holder and left the hand welded to a glider a metre
    /// off its arm (#230). The place check is <see cref="PlaceOpenAt"/>'s: once a refusal welded the hand onto the Glider's
    /// hull in the beach ground 1.03 m away (#230, b29), now the weld rides that gap. The game's own push off terrain is one
    /// ray (CharacterItems.cs:707-713), so lines both ways keep that push (#206).</summary>
    private bool EquipMoveClear(Item item, Vector3 target, Quaternion targetRot, out string why)
    {
        why = null;
        ProbeBox(item, item.rig.position, item.rig.rotation, out var from, out _);
        var place = PlaceCentre(item, target, targetRot);
        if (MapOnLine(item, from, place, out var hit))
        {
            why = "the line to the hand's pose meets " + ColliderPath(hit.collider);
            return false;
        }
        if (MapOnLine(item, place, from, out hit))
        {
            why = "the line back from the hand's pose meets " + ColliderPath(hit.collider);
            return false;
        }
        return true;
    }

    /// <summary>Nothing of the map but the item's own colliders in the item on (<paramref name="target"/>,
    /// <paramref name="targetRot"/>), its probe box as the broad phase and <see cref="RealShapeIn"/> as the narrow one:
    /// where a held-back item may be put (#257, #295).</summary>
    private bool PlaceClear(Item item, Vector3 target, Quaternion targetRot) =>
        PlaceBlocker(item, target, targetRot) == null;

    /// <summary>The first map collider, not the item's own, the item sinks into on (<paramref name="target"/>,
    /// <paramref name="targetRot"/>), else null: <see cref="PlaceClear"/>'s test, naming what shuts the place.</summary>
    private Collider PlaceBlocker(Item item, Vector3 target, Quaternion targetRot)
    {
        ProbeBox(item, target, targetRot, out var centre, out var half);
        int n = Physics.OverlapBoxNonAlloc(
            centre,
            half,
            ProbeOverlaps,
            targetRot,
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        );
        for (int i = 0; i < n; i++)
        {
            if (
                !ProbeOverlaps[i].transform.IsChildOf(item.transform)
                && RealShapeIn(item, ProbeOverlaps[i], target, targetRot)
            )
                return ProbeOverlaps[i];
        }
        return null;
    }

    /// <summary>The first map collider, not <paramref name="item"/>'s own, its probe box on (<paramref name="pos"/>,
    /// <paramref name="rot"/>) overlaps, else null. No <see cref="RealShapeIn"/> narrow phase: ComputePenetration read a
    /// torch through both faces of a thin concave shell out of it from tick to tick (b47 rc2 and rc4, #295), so the warp
    /// latch and a warp-landed item's place ask this.</summary>
    private Collider MapInBox(Item item, Vector3 pos, Quaternion rot)
    {
        ProbeBox(item, pos, rot, out var centre, out var half);
        int n = Physics.OverlapBoxNonAlloc(
            centre,
            half,
            ProbeOverlaps,
            rot,
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        );
        for (int i = 0; i < n; i++)
        {
            if (!ProbeOverlaps[i].transform.IsChildOf(item.transform))
                return ProbeOverlaps[i];
        }
        return null;
    }

    /// <summary><see cref="PlaceClear"/> for the Place exits, naming what shuts the place at most once a second
    /// (local): that refusal was silent (#295).</summary>
    private bool PlaceOpen(Item item, Vector3 target, Quaternion targetRot)
    {
        // Landed by a warp, its place's box too: the own-shape test read a place through the shell as clear a tick
        // after it read it in, and the exit put the torch there, still through the shell (b47 rc2 9922, rc4 10047).
        var shut = warpLanded ? MapInBox(item, target, targetRot) : null;
        if (shut == null)
            shut = PlaceBlocker(item, target, targetRot);
        if (shut == null)
            return true;
        if (Owner.IsLocal && Time.time - placeShutLoggedAt >= 1f)
        {
            placeShutLoggedAt = Time.time;
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[avatar.local] {item.name} stays: its place is in [{ColliderPath(shut)}], {HeldItemGap:0.00} m off"
                )
            );
        }
        return false;
    }

    /// <summary>Self-test (vr.509c): <paramref name="item"/> would sink into the map at its place now.</summary>
    internal bool PlaceShut(Item item) =>
        haveItemTarget && !PlaceClear(item, itemTargetPos, itemTargetRot);

    /// <summary>The held item just taken and not yet at the hand (#383).</summary>
    private readonly TakenItem taken = new();

    /// <summary>When <see cref="OpenBack"/> last looked (physics time), and how often (s) it may while none is open.</summary>
    private float caughtTriedAt = float.NegativeInfinity;
    private const float CaughtRetry = 0.1f;

    /// <summary>Where a caught item goes, <paramref name="spot"/> its pivot: Core
    /// <see cref="ItemFollow.OpenBack{TProbe}"/> on the line from its place to the <paramref name="left"/> shoulder.</summary>
    private float OpenBack(
        Item item,
        bool left,
        Vector3 target,
        Quaternion targetRot,
        out Vector3 spot
    )
    {
        spot = target;
        if (!PhysicsShoulder(left, out var shoulder, out _))
            return -1f;
        var place = PlaceCentre(item, target, targetRot);
        var way = shoulder - place;
        float dist = way.magnitude;
        var probe = new BackAlong(
            this,
            item,
            target,
            targetRot,
            shoulder,
            place,
            dist > 1e-3f ? way / dist : Vector3.zero
        );
        float back = ItemFollow.OpenBack(HeldItemGap, dist, ref probe);
        if (back > 0f)
            spot = probe.Spot(back);
        return back;
    }

    /// <summary>The spots of <see cref="OpenBack"/>. A struct, so the call allocates nothing.</summary>
    private readonly struct BackAlong(
        AvatarPoseDriver driver,
        Item item,
        Vector3 target,
        Quaternion targetRot,
        Vector3 shoulder,
        Vector3 place,
        Vector3 dir
    ) : ItemFollow.IBackProbe
    {
        public Vector3 Spot(float back) => target + dir * back;

        public bool OpenAt(float back) =>
            !MapOnLine(item, shoulder, place + dir * back, out _)
            && !MapOnLine(item, place + dir * back, shoulder, out _)
            && driver.PlaceClear(item, Spot(back), targetRot);
    }

    /// <summary>Any of the item's colliders is a concave mesh, where <see cref="RealShapeIn"/> cannot test and reads
    /// the item in whatever its box overlaps. Logs only.</summary>
    private static bool AnyConcave(Item item)
    {
        foreach (var col in item.colliders)
        {
            // Unity's null: a destroyed collider still passes the C# type test, and reading it throws.
            if (col == null)
                continue;
            if (col is MeshCollider { convex: false })
                return true;
        }
        return false;
    }

    /// <summary>When the Place exit last logged (game time).</summary>
    private float placeLoggedAt = float.NegativeInfinity;

    /// <summary>When <see cref="PlaceOpen"/> last logged a shut place (game time): its own, so it never swallows a Place
    /// exit's line.</summary>
    private float placeShutLoggedAt = float.NegativeInfinity;

    /// <summary>A free item's trace line repeats only once its gap or the hand's lag moved this far (m).</summary>
    private const float FreeLogStep = 0.05f;
    private float freeLoggedGap;
    private float freeLoggedLag;
    private bool freeLoggedBlocked;

    /// <summary>
    /// A held item, welded or free, passes through its holder's own body, as a real hand carries a torch past its own
    /// hip: the scout's colliders are far larger than a person (the 0.38 m head sphere, a wide torso), so a free torch
    /// held low beside the body was pinned 0.2-0.35 m off its hand (vr52, vr.88) and a welded apple at a crouched
    /// stoop met the knees (vr66, vr.230). Local physics only; undone when the item leaves the hand
    /// (<see cref="EndPassBody"/>). A peer's copy passes this client's own character too: it is carried by its
    /// velocity onto the holder's pose with no probe for what is in its way (those run on the holder's client only),
    /// so it shoved the local player's body, which this client simulates (#257).
    /// </summary>
    private void PassBody(Item item)
    {
        EndPassBody();
        bodyColliders ??= BodyColliders(Owner);
        var me = Character.localCharacter;
        if (Owner.IsLocal || me == null || me.refs == null || me.refs.ragdoll == null)
            passLocalBody = null;
        else
        {
            if (!ReferenceEquals(me, localBodyOf))
            {
                localBodyOf = me;
                localBody = BodyColliders(me);
            }
            passLocalBody = localBody;
        }
        passItem = item;
        // The inactive ones too: a pack's held mesh comes on an Update after the equip, its collider with it (KeepPass).
        passItemColliders = item.GetComponentsInChildren<Collider>(true);
        KeepPass();
    }

    /// <summary>Each physics tick, before its step: an item collider that meets the body is ignored again. One can come on
    /// after the pass (the Jetpack's was solid in its holder for the whole hold and threw the body 2.5 m at 15 fps, #317),
    /// the equip turns the item's off and on, and a warp the body's too (Character.cs:1933, :1992).</summary>
    private void KeepPass()
    {
        if (passItemColliders == null)
            return;
        foreach (var col in passItemColliders)
        {
            if (
                col != null
                && col.enabled
                && !col.isTrigger
                && col.gameObject.activeInHierarchy
                && (Meets(col, bodyColliders) || Meets(col, passLocalBody))
            )
                SetPass(col, true);
        }
    }

    /// <summary><paramref name="item"/> collides with <paramref name="body"/>, read off its first collider: they are ignored
    /// and turned on together.</summary>
    private static bool Meets(Collider item, Collider[] body) =>
        body != null
        && body.Length > 0
        && body[0] != null
        && !Physics.GetIgnoreCollision(item, body[0]);

    /// <summary>The solid colliders of <paramref name="c"/>'s ragdoll.</summary>
    private static Collider[] BodyColliders(Character c)
    {
        var all = new System.Collections.Generic.List<Collider>();
        foreach (var part in c.refs.ragdoll.partList)
        {
            if (part == null)
                continue;
            foreach (var col in part.GetComponentsInChildren<Collider>())
            {
                if (!col.isTrigger)
                    all.Add(col);
            }
        }
        return all.ToArray();
    }

    /// <summary>This client's own character's colliders, read once per character and shared by every peer's driver.</summary>
    private static Character localBodyOf;
    private static Collider[] localBody;

    /// <summary>The local character's colliders this pass ignores too (a peer's copy), so the end undoes the same pairs.</summary>
    private Collider[] passLocalBody;

    /// <summary>Restores collisions between the last free item and the body. Also run when the item is unattached
    /// (dropped, thrown, switched), from the UnAttachItem patch.</summary>
    internal void EndPassBody()
    {
        if (passItem != null)
        {
            foreach (var col in passItemColliders)
                SetPass(col, false);
        }
        passItem = null;
        passItemColliders = null;
        passLocalBody = null;
    }

    private void SetPass(Collider item, bool ignore)
    {
        if (!Live(item))
            return;
        foreach (var b in bodyColliders)
        {
            if (Live(b))
                Physics.IgnoreCollision(item, b, ignore);
        }
        if (passLocalBody == null)
            return;
        foreach (var b in passLocalBody)
        {
            if (Live(b))
                Physics.IgnoreCollision(item, b, ignore);
        }
    }

    /// <summary>
    /// The weld is chosen once at attach (about four physics ticks after the equip RPC), from a pose that for a
    /// remote player is ~100 ms old, so it can pick the wrong hand; vanilla's two-hand weld can also predate a fresh
    /// pose (late join, entering VR while holding, an equip during a full-body emote). Re-weld when they disagree.
    /// </summary>
    private void ReconcileWeld()
    {
        var item = Owner.data.currentItem;
        // An item destroyed in the hand never passes UnAttachItem (CharacterItems.cs:665, called only from :720; an
        // exploding cooked item or dynamite leaves currentItem as the destroyed reference): its weld is not ours on
        // anything any more, and read as one it let the next item go before its own attach (#230).
        if (itemJoint != null && (item == null || itemJoint.connectedBody != item.rig))
            DestroyItemJoint();
        // The flag stays until a weld is back: a re-weld declined now (arms released, a stale pose) is retried, or
        // the item would stay with no joint at all.
        if (
            handoffReweld
            && (
                itemJoint != null
                || (
                    item != null
                    && !HandingOff
                    && !remoteFree
                    && !weldGate.Released
                    && WeldEased(item, "retry", true)
                )
            )
        )
            handoffReweld = false;
        if (HandingOff)
            return;
        // A peer carries the item free of the hand, and a local item the gate let go is FollowHeld's: no weld to
        // reconcile. Re-welding a free local item here left it welded while FollowHeld still drove it by velocity,
        // dragging the body so both arms hung 0.2-0.6 m under the tracked hands (MP run 20, the passport).
        if (
            item == null
            || ArmsSuspended
            || armBlend.Weight < 1f
            || remoteFree
            || weldGate.Released
        )
            return;
        if (itemJoint != null)
        {
            // A chosen grip (a pickup choke-up, a hand change, a peer's late byte) moves the grip the weld holds.
            if (
                itemJointLeft != Pose.ItemInLeftHand
                || (hold.Bind(item) && weldChoice != hold.Choice)
            )
                WeldEased(item, "grip or hand change", true);
            FollowBookPivot(item);
            return;
        }
        // No weld of ours: vanilla's, once its attach has settled (CharacterItems.cs:617, then :632).
        // The equip steps the ragdoll itself (CharacterItems.cs:606, which runs this) with currentItem already set
        // (:594) and sinceItemAttach still the last item's (reset at :617): without the joint test this welded the hand
        // the last item was in to a just-given item 0.4-1.2 m away, on every equip, and the pick of its hand then read
        // as a hand-over (#230).
        // Latched only once ours is on: a swap declined while the holding hand is out of tracking (WeldAllowed) is
        // tried again each tick, or both hands stayed on the game's joints for the rest of the hold (#393 review).
        if (
            vanillaWeldChecked != item
            && Owner.data.sinceItemAttach > 0.5f
            && GameWeld(BodypartType.Hand_R, item.rig, false)
            && WeldEased(item, "over the game's weld", true)
        )
            vanillaWeldChecked = item;
    }

    /// <summary>The chosen grip (<see cref="ItemHoldInfo.Choice"/>) the weld was made on.</summary>
    private sbyte weldChoice;

    /// <summary>The hold pivot the weld was made on (item frame, game size), the <c>connectedAnchor</c> it set, and the
    /// last one written (<see cref="FollowBookPivot"/>).</summary>
    private Vector3 weldPivot;
    private Vector3 weldAnchor;
    private Vector3 weldWritten;

    /// <summary>
    /// A book's pivot rides its covers while it opens (ItemHoldInfo.BookPoint, plan assumption 13): the weld's item
    /// side follows it, so the hand stays on the live edge without a snap or a new weld. The pivot is all that moves:
    /// the book's front-turn share is kept for the whole hold (Core ShareHold, #221 round 6). Only on a real move, measured
    /// from the last written value (ArmReach.AnchorMoved), as HeldShift gates the hand side at Held.cs:716: a write may
    /// rebuild the joint's frame from the bodies' poses now (#23). Float noise on a still book writes nothing, and a
    /// book that closes again lands within 2 mm of its pivot. HeldShift keeps writing <c>anchor</c>, so the two never
    /// fight. Non-book pivots move only with the choice, which re-welds.
    /// </summary>
    private void FollowBookPivot(Item item)
    {
        // A choice change is the re-weld's, never the follow's: a declined re-weld must not jump the old weld.
        if (itemJoint == null || !hold.Bind(item) || !hold.IsBook || weldChoice != hold.Choice)
            return;
        var target =
            weldAnchor
            + item.rig.transform.InverseTransformVector(
                item.transform.TransformVector(hold.HoldPivot(itemJointLeft) - weldPivot)
            );
        if (!ArmReach.AnchorMoved(weldWritten.N(), target.N()))
            return;
        itemJoint.connectedAnchor = target;
        weldWritten = target;
    }

    /// <summary>The holding hand changed before this item's equip attached it (<see cref="AttachAtEquip"/>).</summary>
    private bool equipPick;

    /// <summary>The item is easing into a new primary hand after a handoff.</summary>
    private bool HandingOff => HoldHands.Ease(Time.time - handoffAt, HoldHands.EaseSeconds) < 1f;

    /// <summary>
    /// The primary hand changed under the same item (the local player's handoff, or a peer's arriving in its pose
    /// flags): keep the item where it is in the new primary's frame and ease it onto the new grip, and let go of the
    /// old primary's weld at once, so the hand that opened does not drag the item away.
    /// </summary>
    private void TrackHandoff()
    {
        var item = Owner.data.currentItem;
        var pose = Pose;
        bool left = pose.ItemInLeftHand;
        bool same = ReferenceEquals(item, handoffItem);
        // A stale pose cannot ease the item over: the handoff waits for a fresh one, so handoffLeft keeps the old hand.
        bool fresh = HasFreshPose && (left ? pose.HasLeftHand : pose.HasRightHand);
        if (item != null && same && left != handoffLeft && fresh)
        {
            var inv = Quaternion.Inverse(left ? pose.LeftHandRotation : pose.RightHandRotation);
            // From both hands' pose when they held it, in the old hand's frame: its world pose stays behind while a
            // ragdolled body is carried off. Else where the item is.
            bool fromTwo =
                twoHandOn && haveItemTarget && (handoffLeft ? pose.HasLeftHand : pose.HasRightHand);
            var oldRot = handoffLeft ? pose.LeftHandRotation : pose.RightHandRotation;
            var oldPos = handoffLeft ? pose.LeftHandPosition : pose.RightHandPosition;
            twoHandOn = false;
            twoWeight = 0f;
            twoReleased = false;
            handoffPos =
                inv
                * (
                    (fromTwo ? oldPos + oldRot * aimInCtrlPos : item.transform.position)
                    - (left ? pose.LeftHandPosition : pose.RightHandPosition)
                );
            handoffRot = inv * (fromTwo ? oldRot * aimInCtrlRot : item.transform.rotation);
            handoffAt = Time.time;
            equipPick = !Welds(item.rig) && !EquipSettled;
            // Our weld on this item, not a joint left by an item destroyed in the hand (no UnAttachItem then): that
            // one let a just-given item go before its own attach (#230).
            if (Welds(item.rig))
            {
                DestroyItemJoint();
                // The ease used to move the item by the game's spring alone, whose torque vanishes at a half turn
                // (CharacterItems.cs:170-179), and ReconcileWeld then put the hand on the item wherever it lay, 0.8-1 m
                // off its arm (#230). The local item rides the free carry instead; the gate welds it once it arrives.
                if (Owner.IsLocal)
                {
                    weldGate.LetGo();
                    Plugin.Log.LogInfo(
                        $"[avatar.local] {item.name} hand change: carried free onto the {(left ? "left" : "right")} hand, welded once it arrives"
                    );
                }
                else
                    handoffReweld = true;
            }
        }
        else if (!same)
        {
            // Another item: no ease, weld, two-hand hold or kept front-turn share left over from the last one.
            hold.ForgetGuards();
            otherWatchAt = float.NegativeInfinity;
            otherWatchCaller = "";
            equipPick = false;
            handoffAt = -10f;
            handoffReweld = false;
            twoHandOn = false;
            twoWeight = 0f;
            twoReleased = false;
            haveItemTarget = false;
        }
        handoffItem = item;
        if (fresh || !same)
            handoffLeft = left;
    }

    /// <summary>At once, as <see cref="DestroyItemJoint"/> in the weld: an owed turn can move the item in the same tick,
    /// and a joint left to the end of the frame still holds it through that tick's step (#393 review).</summary>
    private void DestroyHandJoint(BodypartType part, Rigidbody itemRig) =>
        GameWeld(part, itemRig, true, now: true);

    private static readonly System.Collections.Generic.List<FixedJoint> HandJoints = new();

    /// <summary>The game's weld (a FixedJoint, CharacterItems.cs:649-652) ties this hand to <paramref name="itemRig"/>;
    /// optionally removed, <paramref name="now"/> for a caller that moves the item in the same physics tick. Every
    /// FixedJoint on the hand is read, not only its first.</summary>
    private bool GameWeld(BodypartType part, Rigidbody itemRig, bool destroy, bool now = false)
    {
        Owner.refs.ragdoll.partDict[part].Rig.GetComponents(HandJoints);
        bool found = false;
        foreach (var joint in HandJoints)
        {
            if (joint.connectedBody != itemRig)
                continue;
            found = true;
            if (destroy && now)
                DestroyImmediate(joint);
            else if (destroy)
                Destroy(joint);
        }
        HandJoints.Clear();
        return found;
    }

    /// <summary>After <c>CharacterItems.UnAttachItem</c>: vanilla only removes the right-hand joint when a
    /// left one existed, so remove ours explicitly. <paramref name="now"/> for a caller that moves the item in the same
    /// physics tick.</summary>
    internal void DestroyItemJoint(bool now = false)
    {
        if (itemJoint != null)
        {
            if (now)
                DestroyImmediate(itemJoint);
            else
                Destroy(itemJoint);
        }
        itemJoint = null;
    }

    private bool TryGetItemWorldPose(out Vector3 pos, out Quaternion rot)
    {
        pos = default;
        rot = Quaternion.identity;
        // Whichever runs first in a tick (FollowHeld or OnSaveAdditional) sees a handoff.
        TrackHandoff();
        var item = Owner.data.currentItem;
        if (!HandCarries(item, out bool left, out var rig, out var xPos, out var xRot))
            return false;
        var pose = Pose;

        var ctrlPos = left ? pose.LeftHandPosition : pose.RightHandPosition;
        var ctrlRot = left ? pose.LeftHandRotation : pose.RightHandRotation;
        float handoff = HoldHands.Ease(Time.time - handoffAt, HoldHands.EaseSeconds);
        if (handoff < 1f)
        {
            xPos = Vector3.Lerp(handoffPos, xPos, handoff);
            xRot = Quaternion.Slerp(handoffRot, xRot, handoff);
        }
        rot = ctrlRot * xRot;
        pos = ctrlPos + ctrlRot * xPos;

        TwoHand(item, pose, left, rig, ctrlPos, ctrlRot, ref pos, ref rot);
        var toCtrl = Quaternion.Inverse(ctrlRot);
        aimInCtrlPos = toCtrl * (pos - ctrlPos);
        aimInCtrlRot = toCtrl * rot;
        // The item rides the hand's shift while it eases out, so vanilla's spring and the weld pull the same way.
        if (!pose.TwoHandHold)
            pos += HeldEaseShift(left);
        // A pack's place hangs clear of the ground, on every client alike (the map is the same on each).
        StrapSwing = StrapLift = StrapLiftAsked = 0f;
        if (hold.Strap)
        {
            rig.BoneFromController(ctrlPos, ctrlRot, out var fist, out _);
            StrapOffGround(
                item,
                item.data != null ? item.data.guid : System.Guid.Empty,
                hold.StrapFeet,
                PackStrap.StrapOf(left, hold.GripLocal.N()).U(),
                fist.y,
                ref pos,
                ref rot,
                out float swing,
                out float lift,
                out float asked,
                // While the game's weld holds it (an equip as the arms blend back), the ground's turn eases from where
                // the weld put it once the carry takes it, instead of jumping to its laid place (vr.594b).
                item.rig
            );
            StrapSwing = swing;
            StrapLift = lift;
            StrapLiftAsked = asked;
        }
        haveItemTarget = true;
        itemTargetPos = pos;
        itemTargetRot = rot;
        return true;
    }

    /// <summary>How far the held pack's strap pose was last swung about its strap toward plumb to clear the ground,
    /// degrees (0: not at all, or no pack). Read by the self-test (vr.594).</summary>
    internal float StrapSwing { get; private set; }

    /// <summary>How far it was then lifted, metres: the last resort, capped where the pack's top reaches the fist.</summary>
    internal float StrapLift { get; private set; }

    /// <summary>How deep the swing left the pack's deepest corner in the ground, metres: what the lift was asked for,
    /// before its cap (Core <see cref="PackStrap.CappedLift"/>).</summary>
    internal float StrapLiftAsked { get; private set; }

    /// <summary>The swing and the lift of the last <see cref="PackWorldPose"/> (a stand-in's pose); the swing is negative
    /// when the stand-in was laid over, away from plumb, to rest on the ground.</summary>
    internal float PackPoseSwing { get; private set; }
    internal float PackPoseLift { get; private set; }

    /// <summary>Self-test (vr.594, #317): what the last <see cref="PackWorldPose"/> solved from, the strap pose in world
    /// before the ground took it and the fist's height, so two reads seconds apart can be solved again side by side
    /// (<see cref="StrapSolveFresh"/>).</summary>
    internal Vector3 PackPoseHangPos { get; private set; }
    internal Quaternion PackPoseHangRot { get; private set; } = Quaternion.identity;
    internal float PackPoseFistY { get; private set; }

    /// <summary>Self-test (vr.594, #317): the last fresh strap solve started from an empty ground memory (another pack,
    /// a warp or a pause in the solves).</summary>
    internal bool StrapMemoryFresh { get; private set; }

    /// <summary>Self-test (vr.594, #317): a copy of the ground memory as the last strap solve left it.</summary>
    internal PackStrap.GroundMemory StrapMemory => groundMemory;

    /// <summary>
    /// Self-test (vr.594, #317): the strap solve of one hanging pose (<paramref name="pos"/>, <paramref name="rot"/>,
    /// left where the ground puts the pack) from a copy of <paramref name="memory"/> (default: an empty one) with its
    /// turn eased out, touching none of the kept state (<see cref="strapSolved"/>, <see cref="groundMemory"/>,
    /// <see cref="PackPoseSwing"/>). Degrees toward plumb, with the lay; <paramref name="strap"/> is the item-frame strap
    /// point (Core <see cref="PackStrap.StrapOf"/>).
    /// </summary>
    internal static float StrapSolve(
        Vector3[] feet,
        Vector3 strap,
        float fistY,
        PackStrap.GroundMemory memory,
        ref Vector3 pos,
        ref Quaternion rot,
        out float lift,
        out float asked
    )
    {
        lift = asked = 0f;
        if (feet == null || feet.Length == 0)
            return 0f;
        var probe = new FeetProbe(feet);
        var p = pos.N();
        var r = rot.N();
        PackStrap.OutOfGround(
            ref probe,
            feet.Length,
            strap.N(),
            fistY,
            ref p,
            ref r,
            ref memory,
            float.PositiveInfinity,
            out float swing,
            out lift,
            out asked
        );
        pos = p.U();
        rot = r.U();
        return swing * Mathf.Rad2Deg;
    }

    /// <summary><see cref="StrapSolve"/> from an empty ground memory, for its degrees alone.</summary>
    internal static float StrapSolveFresh(
        Vector3[] feet,
        Vector3 strap,
        float fistY,
        Vector3 pos,
        Quaternion rot,
        out float lift,
        out float asked
    ) => StrapSolve(feet, strap, fistY, default, ref pos, ref rot, out lift, out asked);

    /// <summary>
    /// Takes the strap pose <paramref name="pos"/>, <paramref name="rot"/> of a pack out of the ground as a bag held
    /// by its strap comes out of it (#257): swung about the strap, its item-frame <paramref name="top"/>, toward plumb
    /// by the least angle that clears every collider corner (Core <see cref="PackStrap.SwingSolve"/>, each angle
    /// probed by <see cref="StrapDepth"/>), then lifted by what is left, no further than its top reaching the fist
    /// (<paramref name="fistY"/>, Core <see cref="PackStrap.CappedLift"/>). The hand's tilt swings the pack out, and
    /// with the hand low its far corner lay 0.22 m in the upslope; the carry pressed 50 kg on the terrain and the
    /// pack sat 0.09 m and 24.5 degrees off its place (vr.594). One probe of the corners when the pack hangs clear,
    /// more while the ground is in its way, at most <see cref="PackStrap.SwingSolve.RayBudget"/> raycasts whatever
    /// the pack's collider count, each a single-hit cast per corner with nothing allocated; solved
    /// once a physics tick for <paramref name="pack"/> (the held item, a stand-in's prefab) and reused by every later
    /// ask of that tick from the same pose. A place past the cap is laid over about the strap until no corner lies
    /// deeper than <see cref="PackStrap.RestDepth"/>, the strap kept at the fist (Core
    /// <see cref="PackStrap.OutOfGround{TProbe}"/>): the held pack is driven there and a stand-in drawn there, so both
    /// rest on the ground where the player can see them, alike (the capped place left the held pack 0.085 m in the
    /// sand, vr.594).
    /// </summary>
    private void StrapOffGround(
        object pack,
        System.Guid packId,
        Vector3[] feet,
        Vector3 top,
        float fistY,
        ref Vector3 pos,
        ref Quaternion rot,
        out float swing,
        out float lift,
        out float asked,
        Rigidbody weldedBody = null
    )
    {
        swing = lift = asked = 0f;
        if (feet == null || feet.Length == 0)
            return;
        var p = pos.N();
        var r = rot.N();
        StrapAsks++;
        // One solve a physics tick for a pack, however often its pose is asked for (Core PackStrap.Solved).
        int frame = Time.frameCount;
        float tick = Time.fixedTime;
        if (!strapSolved.Holds(frame, tick, pack, p, r, fistY))
        {
            StrapSolves++;
            long solveStart = System.Diagnostics.Stopwatch.GetTimestamp();
            // The lay side and the ground's last turn belong to the pack (its instance data's guid), not to the object
            // solved, so the Held pack and its Worn stand-in share them across a switch. A new pack, a warp or a
            // pause in the solves past GroundMemoryGap (the carry ended) start fresh.
            float now = Time.time;
            bool same =
                packId != System.Guid.Empty
                    ? packId == groundMemoryId
                    : ReferenceEquals(groundMemoryPack, pack);
            StrapMemoryFresh = !same || Warped || now - groundMemoryAt > GroundMemoryGap;
            if (StrapMemoryFresh)
                groundMemory = default;
            groundMemoryId = packId;
            groundMemoryPack = pack;
            groundMemoryAt = now;
            // The weld test only matters for a fresh solve: a hit reuses what this tick's solve seeded (#6).
            if (
                weldedBody != null
                && (
                    GameWeld(BodypartType.Hand_L, weldedBody, false)
                    || GameWeld(BodypartType.Hand_R, weldedBody, false)
                )
            )
                groundMemory.Seed(r, weldedBody.rotation.N(), now);
            var probe = new FeetProbe(feet);
            var outPos = p;
            var outRot = r;
            PackStrap.OutOfGround(
                ref probe,
                feet.Length,
                top.N(),
                fistY,
                ref outPos,
                ref outRot,
                ref groundMemory,
                now,
                out float swung,
                out float up,
                out float rest
            );
            strapSolved.Keep(
                frame,
                tick,
                pack,
                p,
                r,
                fistY,
                outPos,
                outRot,
                swung * Mathf.Rad2Deg,
                up,
                rest
            );
            double ms =
                (System.Diagnostics.Stopwatch.GetTimestamp() - solveStart)
                * 1000.0
                / System.Diagnostics.Stopwatch.Frequency;
            StrapSolveMsLast = ms;
            if (ms > StrapSolveMsMax)
                StrapSolveMsMax = ms;
        }
        pos = strapSolved.Pos.U();
        rot = strapSolved.Rot.U();
        swing = strapSolved.Swing;
        lift = strapSolved.Lift;
        asked = strapSolved.Asked;
    }

    /// <summary><see cref="StrapDepth"/> for Core's solve: a struct, so the generic call allocates nothing. Also the
    /// drop's ground probe (Inventory.PackHold, #257).</summary>
    internal readonly struct FeetProbe : PackStrap.IGroundProbe
    {
        private readonly Vector3[] feet;

        public FeetProbe(Vector3[] feet) => this.feet = feet;

        public float Depth(System.Numerics.Vector3 pos, System.Numerics.Quaternion rot) =>
            StrapDepth(feet, pos.U(), rot.U());
    }

    /// <summary>Wall time of the last strap solve and the most since <see cref="ResetStrapSolveTime"/>, in ms:
    /// a capped stand-in may cast up to three ray budgets in one solve (self-test readout).</summary>
    internal double StrapSolveMsLast { get; private set; }

    /// <inheritdoc cref="StrapSolveMsLast"/>
    internal double StrapSolveMsMax { get; private set; }

    internal void ResetStrapSolveTime() => StrapSolveMsMax = 0;

    /// <summary>What the strap solve keeps between solves of one pack (Core
    /// <see cref="PackStrap.GroundMemory"/>): the lay side, held through tracking jitter, and the ground's last turn of
    /// the pose, rate limited so the 50 kg pack is never thrown across its strap.</summary>
    private PackStrap.GroundMemory groundMemory;

    private System.Guid groundMemoryId;
    private object groundMemoryPack;
    private float groundMemoryAt = float.NegativeInfinity;

    /// <summary>Solves further apart than this (s) start the ground memory fresh: the carry ended in between. A Held to
    /// Worn switch leaves a frame or a few.</summary>
    private const float GroundMemoryGap = 1f;

    /// <summary>The carry ended (PackHold): the next solve starts the ground memory fresh.</summary>
    internal void ForgetGround() => groundMemory = default;

    /// <summary>The last solve of <see cref="StrapOffGround"/>, reused within its physics tick.</summary>
    private readonly PackStrap.Solved strapSolved = new();

    /// <summary>Self-test (vr.594): how often a strap pose was asked to be taken out of the ground, and how often
    /// that was solved anew.</summary>
    internal int StrapAsks { get; private set; }
    internal int StrapSolves { get; private set; }

    /// <summary>How deep the deepest of a pack's collider corners (<paramref name="feet"/>, item frame) lies under
    /// the ground with the pack at <paramref name="pos"/>, <paramref name="rot"/>, metres; 0 when all are clear (Core
    /// <see cref="PackStrap.GroundLift"/>).</summary>
    private static float StrapDepth(Vector3[] feet, Vector3 pos, Quaternion rot)
    {
        float top = float.NegativeInfinity;
        for (int i = 0; i < feet.Length; i++)
            top = Mathf.Max(top, (pos + rot * feet[i]).y);
        float lift = 0f;
        for (int i = 0; i < feet.Length; i++)
        {
            var p = pos + rot * feet[i];
            float reach = top - p.y;
            lift = PackStrap.GroundLift(
                lift,
                top,
                p.y,
                reach > 1e-3f
                && Physics.Raycast(
                    new Vector3(p.x, top, p.z),
                    Vector3.down,
                    out var hit,
                    reach,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                )
                    ? hit.distance
                    : -1f
            );
        }
        return lift;
    }

    /// <summary>
    /// The held hand's back shift and deflection while they ease out after a grab (Reach), for its item to ride.
    /// Zero unless this tick's Reach ran with the hand holding: OnConfigureIK (Reach) runs in CharacterRagdoll's
    /// FixedUpdate (order -99) before OnSaveAdditional (CharacterRagdoll.cs:170-176) and CharacterItems.HoldItem
    /// (CharacterItems.cs:162-170); an empty-hand Reach also carries the reach map's 0.4 m pull-in.
    /// </summary>
    private Vector3 HeldEaseShift(bool left) =>
        (left ? haveReachL && reachHeldL : haveReachR && reachHeldR)
            ? (left ? backL + deflectL : backR + deflectR)
            : Vector3.zero;

    /// <summary>How far the item hand's grip on the world has eased the weld's shift out (<see cref="HeldShift"/>).</summary>
    private float anchoredWeight;

    // The two-hand hold (Core TwoHandPose), set at the join from the one-hand pose and kept while both hands grip.
    private bool twoHandOn;
    private float twoHandAt = -10f;
    private float twoWeight;

    /// <summary>The second hand let go of a two-hand hold: the main hand eases off its two-hand grip (<see
    /// cref="twoMainOff"/>, <see cref="twoMainOffRot"/>, in its controller bone's frame) with the item's release ease
    /// (<see cref="handoffAt"/>), as the weld turns the item with that hand (#288).</summary>
    private bool twoReleased;
    private Vector3 twoMainOff;
    private Quaternion twoMainOffRot = Quaternion.identity;

    /// <summary>The main hand bone's place in the item frame at the join: off <c>Hand_R</c> for a front item, which
    /// turns about the fist (<see cref="ItemFront"/>), so the item stays where the one-hand hold had it (#199).</summary>
    private Vector3 twoGrip1;

    /// <summary>The second hand's grip in the item frame, as drawn (HeldItemScale about the main grip).</summary>
    private Vector3 twoGrip2;

    /// <summary>At the join: the main grip the drawn shrink was about, the shrink, and the second hand bone it was
    /// placed from (item frame, game size), for <see cref="SecondGripItemLocal"/>.</summary>
    private Vector3 twoPivot;
    private float twoScale = 1f;
    private Vector3 twoQuery;

    /// <summary>A book's two-hand join (<see cref="FollowBookGrips"/>): the pivot and main bone at the join, the book
    /// point the second hand took, and whether it snapped there.</summary>
    private Vector3 twoPivot0;
    private Vector3 twoMain0;
    private BookHold twoBookHold;
    private bool twoSnapped;
    private Vector3 twoUpLocal;
    private Vector3 twoUp1;
    private Vector3 twoUp2;
    private Vector3 twoAxis;
    private Vector3 twoUp;

    /// <summary>The second hand bone's rotation in the item frame at the join.</summary>
    private Quaternion twoHand2Rot = Quaternion.identity;

    /// <summary>#452: how far off <see cref="twoGrip2"/> the second hand bone is drawn (item frame, as drawn) so its
    /// fist rests on the item's surface; the grip the item is held and solved by stays.</summary>
    private Vector3 twoOut;

    /// <summary>The last item pose <see cref="TryGetItemWorldPose"/> gave, in the world.</summary>
    private bool haveItemTarget;
    private Vector3 itemTargetPos;
    private Quaternion itemTargetRot = Quaternion.identity;

    /// <summary>The held launcher's two-hand aim (Core <see cref="AimMath.LauncherAim"/>). Only this driver steps it:
    /// the shot reads the pose it gave (<see cref="LauncherInController"/>).</summary>
    private readonly AimMath.LauncherAim launcherAim = new();

    /// <summary>The last hold target in its controller's frame, before the hand's shift and the ground move it: where a
    /// release or a hand change eases from.</summary>
    private Vector3 aimInCtrlPos;
    private Quaternion aimInCtrlRot = Quaternion.identity;

    /// <summary>
    /// Both hands on the item: the item sits between them (Core <see cref="TwoHandPose"/>), its grips'
    /// middle on the hands' middle, its grip axis along theirs and its roll from both hands, eased in from the one-hand pose. The second hand's grip is the item's <c>Hand_L</c> (as
    /// this hold has it) when it closed near there, else where it closed on the body. The second hand letting go eases
    /// the item back onto the main hand's grip, and the main hand off its two-hand grip with it (<see
    /// cref="TwoHandGrip"/>). Local physics only, as the one-hand pose. A launcher turns about the main hand instead
    /// (<see cref="TurnLauncher"/>): its vanilla grips sit side by side at the stock, and aligned with the hands they
    /// swung a crossbow 60-90 degrees off; its second hand stays where it closed.
    /// </summary>
    private void TwoHand(
        Item item,
        AvatarPose pose,
        bool left,
        HandRig rig,
        Vector3 ctrlPos,
        Quaternion ctrlRot,
        ref Vector3 pos,
        ref Quaternion rot
    )
    {
        if (!pose.TwoHandHold || (left ? !pose.HasRightHand : !pose.HasLeftHand))
        {
            twoWeight = 0f;
            if (!twoHandOn)
                return;
            twoHandOn = false;
            if (!haveItemTarget)
                return;
            // The second hand let go: from where both hands had it onto the main hand's grip, no jump. Read in the
            // controller's frame: nothing poses the item while the arms are released, and a rescue hook's pull carries
            // the body metres from its last world pose.
            handoffPos = aimInCtrlPos;
            handoffRot = aimInCtrlRot;
            handoffAt = Time.time;
            twoReleased = true;
            pos = ctrlPos + ctrlRot * handoffPos;
            rot = ctrlRot * handoffRot;
            return;
        }
        var other = left ? rightRig : leftRig;
        var otherPos = left ? pose.RightHandPosition : pose.LeftHandPosition;
        var otherRot = left ? pose.RightHandRotation : pose.LeftHandRotation;
        rig.BoneFromController(ctrlPos, ctrlRot, out var b1, out _);
        other.BoneFromController(otherPos, otherRot, out var b2, out var b2Rot);
        var joinPos = pos;
        var joinRot = rot;
        if (!twoHandOn && hold.Aimed)
        {
            // The second hand is seated on the pose the hold settles in, a hand change or a release still easing
            // included: start the turn from the one-hand hold now, then read its end. The live turn below starts anew.
            if (!ItemInController(rig, out var endPos, out var endRot))
                return;
            endPos = joinPos = ctrlPos + ctrlRot * endPos;
            endRot = joinRot = ctrlRot * endRot;
            launcherAim.Reset();
            TurnLauncher(ctrlPos, otherPos, Time.time, ref endPos, ref endRot);
            TurnLauncher(
                ctrlPos,
                otherPos,
                Time.time + HoldHands.EaseSeconds,
                ref joinPos,
                ref joinRot
            );
            launcherAim.Reset();
        }
        if (
            !twoHandOn
            && !JoinTwoHand(
                item,
                left,
                hold.HoldPivot(left),
                b1,
                b2,
                b2Rot,
                ctrlRot,
                otherRot,
                joinPos,
                joinRot
            )
        )
            return;
        twoWeight = TwoHandPose.Weight(Time.time - twoHandAt);
        if (hold.Aimed)
        {
            TurnLauncher(ctrlPos, otherPos, Time.time, ref pos, ref rot);
            return;
        }
        if (hold.IsBook)
            FollowBookGrips(item, left);
        var axis = twoAxis.N();
        var up = twoUp.N();
        TwoHandPose.Solve(
            b1.N(),
            b2.N(),
            (ctrlRot * twoUp1).N(),
            (otherRot * twoUp2).N(),
            twoGrip1.N(),
            twoGrip2.N(),
            twoUpLocal.N(),
            ref axis,
            ref up,
            out var tp,
            out var tr,
            // A book's main hand stays on its live point while the spread grows: the free hand takes the slide.
            holdFirst: hold.IsBook
        );
        twoAxis = axis.U();
        twoUp = up.U();
        TwoHandPose.Blend(pos.N(), rot.N(), tp, tr, twoWeight, out var bp, out var br);
        pos = bp.U();
        rot = br.U();
    }

    /// <summary>Turns a launcher's one-hand pose about the main hand to its two-hand aim at <paramref name="now"/>:
    /// along the hands while the support hand is ahead, else where the main hand points, eased between them.</summary>
    private void TurnLauncher(
        Vector3 ctrlPos,
        Vector3 support,
        float now,
        ref Vector3 pos,
        ref Quaternion rot
    )
    {
        var turned = launcherAim
            .Turn(
                rot.N(),
                ctrlPos.N(),
                support.N(),
                Interact.HandAim.TwoHandMinSeparation,
                now
            )
            .U();
        pos = ctrlPos + turned * Quaternion.Inverse(rot) * (pos - ctrlPos);
        rot = turned;
    }

    /// <summary>The second hand has just closed on the item held in one hand at <paramref name="pos"/>/
    /// <paramref name="rot"/> (a launcher: as the two hands will hold it): where it holds it, the up
    /// each hand carries (an item's front stays where the one-hand hold showed it, toward the eyes) and the hand's turn on the item. False when it closed on the main grip itself,
    /// which gives no axis: the hold stays in one hand. <paramref name="grip1"/> (<c>Hand_R</c>) is only the pivot
    /// the second grip shrinks about, as the drawn item does.</summary>
    private bool JoinTwoHand(
        Item item,
        bool left,
        Vector3 grip1,
        Vector3 b1,
        Vector3 b2,
        Quaternion b2Rot,
        Quaternion ctrlRot,
        Quaternion otherRot,
        Vector3 pos,
        Quaternion rot
    )
    {
        var inv = Quaternion.Inverse(rot);
        var handLocal = inv * (b2 - pos);
        var main = inv * (b1 - pos);
        // Where the hand closes (ItemHoldInfo.SecondSpotHold, the rule the ring and AtSecondGrip read), asked at game
        // size and drawn about the main grip, the shrink being linear; a hand beyond reach of it stays where it closed.
        float f = HeldItemScale.Factor(item);
        var query = grip1 + (handLocal - grip1) / f;
        // A launcher only turns about the main hand, it does not move to meet the second one: snapped, that hand would be
        // drawn up to the reach off its controller for the whole hold.
        bool hasGrip = hold.SecondSpotHold(left, query, out var spot) && !hold.Aimed;
        var drawnSpot = grip1 + (spot - grip1) * f;
        twoGrip2 = TwoHandPose
            .SecondGrip(handLocal.N(), hasGrip, drawnSpot.N(), TwoHandPose.SecondGripReach)
            .U();
        // TwoHandPose.SecondGrip's own test: a hand that closed beyond reach keeps where it closed, on a peer too.
        twoSnapped = hasGrip && (handLocal - drawnSpot).magnitude <= TwoHandPose.SecondGripReach;
        twoBookHold = hold.IsBook ? hold.BookSecondHold(query, left) : BookHold.Edge;
        twoPivot0 = grip1;
        twoMain0 = main;
        if ((twoGrip2 - main).magnitude < TwoHandPose.MinSpacing)
            return false;
        Seat();
        // #452: a hand whose own turn puts its fist in the item, or nearer its drawn surface than TwoHandPose.FistClear,
        // is drawn out of it (TwoHandGrip) with its turn kept. Only the drawn hand moves: the grips, the axis and the
        // ups stand, so the item does not turn under the hands and the ring, MinSpacing and a hand change read the grip.
        twoOut = hold.SecondFistOut(
            left ? rightRig : leftRig,
            twoGrip2,
            twoHand2Rot,
            grip1,
            f,
            out float ownGap,
            out float seated,
            out string how
        );
        // One line per join the hold takes, moved or not, so a rig run names any join the rule left alone.
        if (Owner.IsLocal)
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[avatar.local] second hand on {item.name}: fist {ownGap:0.000} m off as it closed ({(twoSnapped ? "on the grip" : "on the body")}); {how}, drawn {twoOut.magnitude:0.000} m off its grip with the fist {seated:0.0000} m off (#452)"
                )
            );
        twoHandOn = true;
        twoHandAt = Time.time;
        // At weight 0 the main hand sits on its bone: a release before TwoHandGrip captures eases from there.
        twoMainOff = Vector3.zero;
        twoMainOffRot = Quaternion.identity;
        twoPivot = grip1;
        twoScale = f;
        twoQuery = query;
        return true;

        // The axis, the ups each hand carries and the second hand's turn, for the grips as they stand.
        void Seat()
        {
            var a = twoGrip2 - main;
            twoGrip1 = main;
            twoUpLocal = TwoHandPose
                .UpLocal(a.normalized.N(), (hold.HasFront ? hold.Front : Vector3.up).N())
                .U();
            var span = b2 - b1;
            twoAxis =
                span.magnitude >= TwoHandPose.MinSpacing ? span.normalized : (rot * a).normalized;
            TwoHandPose.Capture(
                rot.N(),
                twoUpLocal.N(),
                twoAxis.N(),
                ctrlRot.N(),
                otherRot.N(),
                out var v1,
                out var v2,
                out var up0
            );
            twoUp1 = v1.U();
            twoUp2 = v2.U();
            twoUp = up0.U();
            // The second hand keeps the turn it closed with, on the item where the two hands will hold it.
            var axis = twoAxis.N();
            var up = twoUp.N();
            TwoHandPose.Solve(
                b1.N(),
                b2.N(),
                (ctrlRot * twoUp1).N(),
                (otherRot * twoUp2).N(),
                twoGrip1.N(),
                twoGrip2.N(),
                twoUpLocal.N(),
                ref axis,
                ref up,
                out _,
                out var r0
            );
            twoHand2Rot = Quaternion.Inverse(hold.Aimed ? rot : r0.U()) * b2Rot;
        }
    }

    /// <summary>
    /// Both hands on a book follow their live points while it opens (plan assumption 14): the main bone rides the
    /// pivot, the drawn shrink's fixed point, so its delta is not scaled; a second hand that snapped rides its book
    /// point drawn about the pivot at <see cref="HeldItemScale.Factor"/>; one that did not keeps where it closed.
    /// </summary>
    private void FollowBookGrips(Item item, bool left)
    {
        var pivotNow = hold.HoldPivot(left);
        float f = HeldItemScale.Factor(item);
        twoGrip1 = twoMain0 + (pivotNow - twoPivot0);
        if (twoSnapped)
            twoGrip2 = pivotNow + (hold.BookPoint(twoBookHold, !left) - pivotNow) * f;
        twoPivot = pivotNow;
        twoScale = f;
    }

    /// <summary>While both hands hold the item: where the second hand holds it (<paramref name="grip"/>) and the hand
    /// bone that was placed from (<paramref name="query"/>), both in the item frame of the hold at the join, at game
    /// size. A hand change measures the new main grip from it; self-test vr.596. False when not joined.</summary>
    public bool SecondGripItemLocal(out Vector3 grip, out Vector3 query)
    {
        grip = twoPivot + (twoGrip2 - twoPivot) / twoScale;
        query = twoQuery;
        return twoHandOn;
    }

    /// <summary>While both hands hold a book: where <see cref="TwoHandGrip"/> puts the main hand bone (physics space, its
    /// live point <see cref="twoGrip1"/>), so self-test vr.598 can judge the drawn bone's seat apart from its own
    /// reference. False when not joined or not a book.</summary>
    internal bool MainBookGrip(out Vector3 bone)
    {
        bone = default;
        if (!twoHandOn || !hold.IsBook || !TryGetItemWorldPose(out var itemPos, out var itemRot))
            return false;
        bone = itemPos + itemRot * twoGrip1;
        return true;
    }

    /// <summary>While both hands hold the item: where the hold seats the second hand's bone and its turn on the hold
    /// target (HeldTarget), so self-tests vr.14e and vr.14f can set the drawn hand against its seat (#452). False when
    /// not joined, or when the hold refused the join.</summary>
    internal bool SecondHandSeat(out Vector3 bone, out Quaternion rot)
    {
        SecondSeat(itemTargetPos, itemTargetRot, out bone, out rot);
        return twoHandOn && haveItemTarget;
    }

    /// <summary>The second hand's bone and turn for the item at <paramref name="itemPos"/>, <paramref name="itemRot"/>:
    /// on <see cref="twoGrip2"/>, drawn <see cref="twoOut"/> off it (#452). The one source of the seat.</summary>
    private void SecondSeat(
        Vector3 itemPos,
        Quaternion itemRot,
        out Vector3 bone,
        out Quaternion rot
    )
    {
        bone = itemPos + itemRot * (twoGrip2 + twoOut);
        rot = itemRot * twoHand2Rot;
    }

    /// <summary>
    /// Where a two-hand hold puts the <paramref name="left"/> hand bone (physics space): on its grip of the item
    /// between the hands, the main hand where its one-hand grip is, the second hand on <see cref="twoGrip2"/>, drawn
    /// <see cref="twoOut"/> off it; eased in with the hold, and the main hand eased back out with the item when the
    /// second hand lets go. Left alone otherwise, so the arm IK, the weld gate and the drawn hands all meet the item.
    /// </summary>
    internal void TwoHandGrip(bool left, ref Vector3 bone, ref Quaternion boneRot)
    {
        bool main = left == Pose.ItemInLeftHand;
        // The cheap gate first: TryGetItemWorldPose runs TrackHandoff and TwoHand, which may release the hold. A
        // launcher's main hand is on it from the join on (below).
        if (
            !twoHandOn
            || (twoWeight <= 0f && !(main && hold.Aimed))
            || !TryGetItemWorldPose(out var itemPos, out var itemRot)
            || !twoHandOn
        )
        {
            // The second hand let go: the weld turns the item with this hand, so the hand leaves its two-hand grip on
            // the item's own release ease; dropped in one tick it turned a held book 4-8 mm in a frame (#288).
            if (main && twoReleased && !twoHandOn)
            {
                TwoHandPose.ReleaseGrip(
                    bone.N(),
                    boneRot.N(),
                    twoMainOff.N(),
                    twoMainOffRot.N(),
                    HoldHands.Ease(Time.time - handoffAt, HoldHands.EaseSeconds),
                    out var bp,
                    out var br
                );
                bone = bp.U();
                boneRot = br.U();
            }
            return;
        }
        Vector3 p;
        Quaternion r;
        float weight = twoWeight;
        if (main)
        {
            var rig = left ? leftRig : rightRig;
            if (!ItemInController(rig, out var xPos, out var xRot))
                return;
            var ctrlRot = itemRot * Quaternion.Inverse(xRot);
            rig.BoneFromController(itemPos - ctrlRot * xPos, ctrlRot, out p, out r);
            // A book's main bone on the grip the solve and the weld hold (its live point), not the one-hand pose's,
            // whose front turn can move as the covers settle.
            if (hold.IsBook)
                p = itemPos + itemRot * twoGrip1;
            // A launcher's turn is eased already: eased twice, the welded barrel would lag its shot. Only a hand change
            // still running holds the hand back from an item on its way to it; a release still easing (twoReleased)
            // left the hand on the item.
            if (hold.Aimed)
                weight = twoReleased
                    ? 1f
                    : Mathf.Max(
                        weight,
                        HoldHands.Ease(Time.time - handoffAt, HoldHands.EaseSeconds)
                    );
        }
        else
        {
            SecondSeat(itemPos, itemRot, out p, out r);
        }
        var from = bone;
        var fromRot = boneRot;
        bone = Vector3.Lerp(bone, p, weight);
        boneRot = Quaternion.Slerp(boneRot, r, weight);
        if (main)
        {
            TwoHandPose.GripOff(
                from.N(),
                fromRot.N(),
                bone.N(),
                boneRot.N(),
                out var off,
                out var offRot
            );
            twoMainOff = off.U();
            twoMainOffRot = offRot.U();
        }
    }

    /// <summary>The pose the hold last gave the held item (between both hands while two hold it), before physics carries
    /// it there; false without one. Read by the light on the wearer's own fuse (#352) and the self-test (vr.14b).</summary>
    internal bool HeldTarget(out Vector3 pos, out Quaternion rot)
    {
        pos = itemTargetPos;
        rot = itemTargetRot;
        return haveItemTarget;
    }

    /// <summary>Where the hold puts the held launcher in the <paramref name="left"/> controller's frame, its two-hand turn
    /// and every ease of it included, so the shot (HandAim) leaves along the barrel the hold draws. Its one-hand pose
    /// until the hold has posed this item in this hand.</summary>
    internal bool LauncherInController(bool left, out Vector3 pos, out Quaternion rot)
    {
        pos = aimInCtrlPos;
        rot = aimInCtrlRot;
        return (
                haveItemTarget
                && handoffLeft == left
                && ReferenceEquals(handoffItem, Owner.data.currentItem)
            ) || HeldItemInController(left, out pos, out rot);
    }

    /// <summary>The held item's one-hand pose in the <paramref name="left"/> controller's frame, so gestures test the
    /// part of the item that touches (a mouthpiece, the food) on the tracked hand rather than the controller.</summary>
    internal bool HeldItemInController(bool left, out Vector3 pos, out Quaternion rot)
    {
        pos = default;
        rot = Quaternion.identity;
        return EnsureRig()
            && hold.Bind(Owner.data.currentItem)
            && ItemInController(left ? leftRig : rightRig, out pos, out rot);
    }

    /// <summary>
    /// Item pose in a controller's frame: the right hand puts the item's <c>Hand_R</c> grip on its hand bone;
    /// the left hand holds the mirror image of that about the item's left-hold plane (vanilla clients keep showing it
    /// in the right hand). An item with a front then turns about the controller origin (ItemFront.Turn). A pack hangs
    /// by its strap instead (<see cref="StrapInController"/>).
    /// </summary>
    private bool ItemInController(HandRig rig, out Vector3 pos, out Quaternion rot)
    {
        pos = default;
        rot = Quaternion.identity;
        var item = Owner.data.currentItem;
        if (item == null)
            return false;
        lastAimTilt = 0f;
        if (hold.Strap)
        {
            // A pack hangs from the fist by its top (#257): no left-hold plane, front turn or barrel.
            StrapInController(rig.IsLeft, hold.GripLocal, hold.Front, out pos, out rot);
            return true;
        }

        // Same convention as CharacterItems.GetItemPosRight/GetItemRotRight (CharacterItems.cs:879-894), on the
        // effective grip: the game's Hand_R plus its close-in shift on the few items whose grip is off (Core GripFit),
        // or its move, or the grip the player chose, as the right hold the left one mirrors (ItemHoldInfo.GripLocalFor).
        var gripPos = hold.GripLocalFor(rig.IsLeft);
        var gripRot = hold.GripRotLocal;

        rightRig.ControllerToBone(out var tPos, out var tRot);
        GripMath.ItemInHand(gripPos.N(), gripRot.N(), tPos.N(), tRot.N(), out var xp, out var xr);
        pos = xp.U();
        rot = xr.U();
        if (rig.IsLeft)
        {
            // The mirror image of the right hold about the item's own left-hold plane, its fist kept on the item
            // (ItemHoldInfo.LeftCorrection): a rigid item mirrored at x = 0 left the hand up to 14 cm off a lopsided
            // model (Shell Big, the checkpoint flag).
            GripMath.MirrorX(ref xp, ref xr);
            hold.LeftCorrection(out var cPos, out var cRot);
            pos = xp.U() + xr.U() * cPos;
            rot = xr.U() * cRot;
        }
        if (hold.HasFront)
        {
            // Its face, dial or cover turned toward the eyes of a hand held up to look at it: a spin about the
            // grip-to-middle line, then a bounded tilt about the grip, the hand staying on the grip (Core ItemFront).
            // Fixed per item and hand: no swimming as the wrist turns. Aimed from where the middle is drawn
            // (HeldItemScale shrinks only the local player's own item), so peers' holds differ by a few degrees at most.
            // It turns about the controller origin, the fist: an 85 degree turn about Hand_R, the wrist bone's place
            // 0.07 m from the fist, carried the Compass 0.09 m off the fist (#199). The shrink stays about Hand_R.
            var pos0 = pos;
            var rot0 = rot;
            var fist = Quaternion.Inverse(rot) * -pos;
            ItemFront.Turn(
                pos.N(),
                rot.N(),
                fist.N(),
                hold.HoldPivot(rig.IsLeft).N(),
                hold.Middle(rig.IsLeft).N(),
                HeldItemScale.Factor(item),
                hold.Front.N(),
                ItemFront.EyePoint(rig.IsLeft),
                ItemFront.MaxTilt,
                out var tp,
                out var tr
            );
            pos = tp.U();
            rot = tr.U();
            // Only as much of the turn as keeps the item out of the drawn forearm (Core HoldGuard, #221).
            hold.LimitFrontTurn(rig, HeldItemScale.Factor(item), pos0, rot0, ref pos, ref rot);
        }
        float slide = 0f;
        if (hold.Barrel && AvatarConfig.Instance.AimHoldAlignment)
        {
            // Its barrel or blade along the hand's aim, turned about the fist (Core GripMath.AlongAim): the game's
            // Hand_R puts it 54-109 degrees off a real controller's aim pose (offline, from the prefabs), and shots go
            // along it (HandAim.TryBarrel), not where the controller points. The turn moves the fist's tube least,
            // the item held the other way round when that is less (the blowgun's barrel leaves the bottom of the fist).
            var p = pos.N();
            var r = rot.N();
            var aim = AimInGrip(rig.IsLeft);
            var turn = GripMath.AlongAim(aim.N(), ref p, ref r);
            pos = p.U();
            rot = r.U();
            lastAimTilt = GripMath.FistTilt(turn);
            // Then forward along the aim, the fist kept on the item, as far as clears the drawn forearm (#221).
            hold.SlideBarrel(rig, HeldItemScale.Factor(item), aim, ref pos, ref rot);
            hold.Guard(rig.IsLeft, out _, out slide, out _);
        }
        // Every other instance's fore-grip line on the local player's item follows the slide drawn here.
        if (hold.Barrel && Owner.IsLocal)
            ItemHoldInfo.PublishLocalSlide(item, rig.IsLeft, slide);
        return true;
    }

    /// <summary>A pack's strap hold in the <paramref name="left"/> controller's frame (Core PackStrap): its item-frame
    /// <paramref name="top"/> under the right hand bone, front outward; the left hand the plain mirror.</summary>
    private void StrapInController(
        bool left,
        Vector3 top,
        Vector3 front,
        out Vector3 pos,
        out Quaternion rot
    )
    {
        rightRig.ControllerToBone(out var bone, out _);
        PackStrap.InController(bone.N(), top.N(), front.N(), out var p, out var r);
        if (left)
            GripMath.MirrorX(ref p, ref r);
        pos = p.U();
        rot = r.U();
    }

    private Backpack strapPrefab;
    private Vector3 strapPrefabTop;
    private Vector3 strapPrefabFront;
    private Vector3[] strapPrefabFeet;

    /// <summary>
    /// Where the <paramref name="left"/> hand of this driver's pose holds a pack like <paramref name="prefab"/> by its
    /// strap, in world: the pose the held pack takes (<see cref="ItemInController"/>), so a stand-in drawn there (the
    /// local Worn carry, a modded peer's) matches it. False without that hand's pose or the rig.
    /// </summary>
    internal bool PackWorldPose(bool left, Backpack prefab, out Vector3 pos, out Quaternion rot)
    {
        pos = default;
        rot = Quaternion.identity;
        var pose = Pose;
        if (prefab == null || (left ? !pose.HasLeftHand : !pose.HasRightHand) || !EnsureRig())
            return false;
        if (prefab != strapPrefab)
        {
            // Unity's name getter allocates: read the prefab's top and front once per prefab, not per frame.
            ItemFront.TryGet(prefab.name, out var front);
            strapPrefab = prefab;
            strapPrefabTop = ItemHoldInfo.PackTop(prefab);
            strapPrefabFront = front.U();
            strapPrefabFeet = ItemHoldInfo.PackFeet(prefab);
        }
        StrapInController(left, strapPrefabTop, strapPrefabFront, out var xPos, out var xRot);
        var ctrlRot = left ? pose.LeftHandRotation : pose.RightHandRotation;
        var ctrlPos = left ? pose.LeftHandPosition : pose.RightHandPosition;
        rot = ctrlRot * xRot;
        pos = ctrlPos + ctrlRot * xPos;
        // Swung and lifted clear of the ground as the held pack is (TryGetItemWorldPose), so the two agree.
        (left ? leftRig : rightRig).BoneFromController(ctrlPos, ctrlRot, out var fist, out _);
        PackPoseHangPos = pos;
        PackPoseHangRot = rot;
        PackPoseFistY = fist.y;
        // The pack this stand-in draws is the one in the back slot: its memory is the Held pack's.
        var slotData =
            Owner.player != null && Owner.player.backpackSlot != null
                ? Owner.player.backpackSlot.data
                : null;
        StrapOffGround(
            prefab,
            slotData != null ? slotData.guid : System.Guid.Empty,
            strapPrefabFeet,
            PackStrap.StrapOf(left, strapPrefabTop.N()).U(),
            fist.y,
            ref pos,
            ref rot,
            out float swing,
            out float lift,
            out _
        );
        PackPoseSwing = swing;
        PackPoseLift = lift;
        return true;
    }

    /// <summary>A peer whose pose carries no aim (a build before the aim offsets, #26): its aim is taken as the grip
    /// turned by GripFrame.AimFromGrip, within about 15 degrees of a real controller's (40-60 degrees off the grip's
    /// +Z).</summary>
    private static readonly Vector3 PeerAimInGrip = GripFrame.AimFromGrip.U() * Vector3.forward;

    /// <summary>Degrees the last <see cref="ItemInController"/> turned the grip out of the fist (its +Z, the fist's
    /// tube) to lay the barrel along the aim; 0 when it did not.</summary>
    private float lastAimTilt;

    /// <summary>The <paramref name="left"/> hand's aim direction in its grip frame, from the pose: the tracked aim pose
    /// against its grip (<see cref="AvatarPose.HasAim"/>, the local player's and a modded peer's alike), else
    /// <see cref="PeerAimInGrip"/>.</summary>
    private Vector3 AimInGrip(bool left)
    {
        var pose = Pose;
        return pose.HasAim
            ? (left ? pose.LeftAimInGrip : pose.RightAimInGrip) * Vector3.forward
            : PeerAimInGrip;
    }

    /// <summary>Self-test (vr.504): the <paramref name="left"/> hand's forearm guard results on the held item: the
    /// share of the front turn kept, the barrel slide and the guard's model forearm depth. False when no guard has
    /// measured it.</summary>
    internal bool HeldGuard(bool left, out float share, out float slide, out float modelDepth) =>
        hold.Guard(left, out share, out slide, out modelDepth);

    /// <summary>How much of a holding arm's bend the <paramref name="left"/> hand's hold takes (<see cref="DrawnHands"/>,
    /// <see cref="ItemHoldInfo.BendShare"/>).</summary>
    internal float HeldBendShare(bool left) => hold.BendShare(left);

    /// <summary>Self-test (vr.598): the held book's covers move as the hold reads them, the window in which its
    /// front-turn share is kept (ItemHoldInfo.Keep); another info's read can run a latch apart.</summary>
    internal bool HeldBookMoving => hold.BookMoving;

    /// <summary>Self-test: the held barrel item's one-hand rotation in the <paramref name="left"/> controller's frame
    /// (its barrel or blade along +Z) and how far that hold turns its grip out of the fist, degrees (0 with
    /// <c>Interaction.AimHoldAlignment</c> off). False when the held item has no barrel.</summary>
    internal bool BarrelInController(bool left, out Quaternion rot, out float tilt)
    {
        tilt = 0f;
        if (!HeldItemInController(left, out _, out rot) || !hold.Barrel)
            return false;
        tilt = lastAimTilt;
        return true;
    }
}
