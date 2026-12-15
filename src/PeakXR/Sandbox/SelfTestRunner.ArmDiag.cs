using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Locomotion;
using PeakXR.VR;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>
/// Readouts that split the arm sweep's open failures into their stages (#199): where a held item sits against the
/// fist before and after its front is turned to the eyes (<c>[selftest] item-hold</c>), each stage from the IK
/// target to the drawn fist (<c>[selftest] arm-chain</c>), and <c>vr.502-arm-transitions</c>, which measures the
/// two moves vr.500 never makes: a hand raised from behind the back to behind the head, and an item grabbed behind
/// the back.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Most a hand's IK target may move in one physics tick while its controller stands still, metres:
    /// <see cref="BehindBack"/>'s own bound is 1.1 m/s and the deflection's 1 m/s, 0.035 m together at the game's
    /// 60 Hz.</summary>
    const float MaxTargetStep = 0.05f;

    /// <summary>vr.502: most the own-back grab's drawn fist may move in one rendered frame, metres. Over 53 saved
    /// launches it read 0.03-0.15 m; the one-tick shift drop read 0.32-0.35 m (#199), and a drawn hand leaping after an
    /// item the equip still held at the other hand 0.15-0.26 m over 23 launches (#351).</summary>
    const float MaxOwnBackFistStep = 0.16f;

    /// <summary>vr.502: most the drawn fist may end off its controller a second after the own-back grab, metres. Over 40
    /// saved launches it read 0.07 or less in 35, and 0.24-0.29 in the five (all at world scale 1.10) where the hand stayed
    /// behind the back while its controller was before the chest (#199, as #362).</summary>
    const float MaxOwnBackFistGap = 0.15f;

    /// <summary>
    /// One <c>[selftest] item-hold</c> line: the held item against the fist (the controller's origin) as the hold
    /// places it, and as it would lie with the front's turn (<see cref="ItemFront.Turn"/>) left out. The turn pivots
    /// on the controller origin, the fist (it pivoted on <c>Hand_R</c>, the wrist bone's place, before #199), so a gap
    /// that only the turned pose has is the turn's; one both have is the grip's own. The right hold only: the left one
    /// is its mirror. Returns how much farther from the item's colliders the turn leaves the fist, metres; NaN when
    /// the hold could not be read (a left hold, no rig).
    /// </summary>
    static float LogItemHold(
        string id,
        string label,
        Character c,
        AvatarPoseDriver driver,
        bool left,
        Item held,
        ItemHoldInfo info
    )
    {
        var rig = driver.HandRigOf(false);
        var grip = info.GripRight != null ? info.GripRight : info.GripLeft;
        if (
            left
            || rig == null
            || grip == null
            || !driver.HeldItemInController(false, out var postPos, out var postRot)
            || !c.refs.ragdoll.partDict.TryGetValue(BodypartType.Hand_R, out var hand)
        )
            return float.NaN;
        var t = held.transform;
        rig.ControllerToBone(out var lp, out var lr);
        // The hold before the turn, as AvatarPoseDriver.ItemInController builds it.
        GripMath.ItemInHand(
            grip.localPosition.N(),
            (Quaternion.Inverse(t.rotation) * grip.rotation).N(),
            lp.N(),
            lr.N(),
            out var prePosN,
            out var preRotN
        );
        Vector3 prePos = prePosN.U();
        Quaternion preRot = preRotN.U();
        // The controller's origin in the item's frame for each hold, and where that is in the world now.
        var originPre = Quaternion.Inverse(preRot) * -prePos;
        var originPost = Quaternion.Inverse(postRot) * -postPos;
        var worldPre = t.position + t.rotation * originPre;
        var worldPost = t.position + t.rotation * originPost;
        var tip = DrawnHands.DrawnBone(hand.transform);
        var fist = tip.position - tip.rotation * (Quaternion.Inverse(lr) * lp) * DrawnHands.Factor;
        var pose = driver.Pose;
        float scale = HeldItemScale.Factor(held);
        var main = held.mainRenderer;
        var colliders = new System.Text.StringBuilder();
        if (held.colliders != null)
            foreach (var col in held.colliders)
                if (col != null)
                    colliders
                        .Append(colliders.Length > 0 ? ", " : "")
                        .Append(col.GetType().Name)
                        .Append(col.enabled && !col.isTrigger ? " " : " (off or trigger) ")
                        .Append(
                            F(
                                $"{col.bounds.size.x:0.00}x{col.bounds.size.y:0.00}x{col.bounds.size.z:0.00}"
                            )
                        );
        Plugin.Log.LogInfo(
            F(
                $"[selftest] item-hold {id} {label} {held.name}: front {info.HasFront} turn {Quaternion.Angle(preRot, postRot):0.0} deg; gap to colliders: fist {ItemSolidGap(held, fist, out _):0.000} m, controller origin turned {ItemSolidGap(held, worldPost, out _):0.000} m, origin unturned (the turn about the fist) {ItemSolidGap(held, worldPre, out _):0.000} m, Hand_R {ItemSolidGap(held, grip.position, out _):0.000} m, fist on the hold's grip {info.HoldGap(false, true):0.000} m; drawn x{scale:0.00}: fist to the drawn item {ItemSolidGap(held, HeldItemScale.FromVisual(held, fist), out _) * scale:0.000} m, unturned {ItemSolidGap(held, HeldItemScale.FromVisual(held, worldPre), out _) * scale:0.000} m; fist {Vector3.Distance(fist, worldPost):0.000} m off the item's controller origin, {Vector3.Distance(fist, pose.RightHandPosition):0.000} m off the tracked controller, {Vector3.Distance(fist, grip.position):0.000} m off Hand_R; Hand_R {Vector3.Distance(grip.position, worldPre):0.000} m from the unturned origin; origin in item unturned {originPre} turned {originPost}; Hand_R local {grip.localPosition} bounds {info.BoundsMin}..{info.BoundsMax} front {info.Front}; item scale {t.lossyScale}; Center() {(main != null ? main.name : "no mainRenderer")} bounds {(main != null ? main.bounds.size : Vector3.zero)} {Vector3.Distance(held.Center(), fist):0.000} m off the fist, item origin {Vector3.Distance(t.position, fist):0.000} m off; colliders {colliders}"
            )
        );
        return ItemSolidGap(held, worldPost, out _) - ItemSolidGap(held, worldPre, out _);
    }

    /// <summary>
    /// One <c>[selftest] arm-chain</c> line for an empty hand: the fist (the grip point) at each stage, as the miss
    /// each stage adds in the body's axes (right, up, forward): the judge's expected place against the driver's
    /// target, the IK-solved animated wrist against the target, the ragdoll hand against the animated one, and the
    /// drawn hand against the ragdoll's. Also how much of the drawn forearm lies inside the head shape. Returns the
    /// forearm's contact with Mid and Hip and the arm's angles off its animated pose (<see cref="ArmContact"/>),
    /// unread when the arm could not be read.
    /// </summary>
    ArmContact LogArmChain(string id, string label, Character c, AvatarPoseDriver driver, bool left)
    {
        var contact = new ArmContact { ForearmGap = float.PositiveInfinity };
        var rig = driver.HandRigOf(left);
        var refs = c.refs;
        if (rig == null || !DrawnArm(c, left, out var upper, out var fore, out var hand))
            return contact;
        LogArmColliders(c);
        bool upperAnimated = AnimatedRotation(upper, out var upperAnim);
        contact.Animated = AnimatedRotation(fore, out var foreAnim) && upperAnimated;
        contact.UpperOff = Quaternion.Angle(upper.transform.rotation, upperAnim);
        contact.ForeOff = Quaternion.Angle(fore.transform.rotation, foreAnim);
        ForearmContact(refs.ragdoll.partDict, fore, ref contact);
        var toBody = Quaternion.Inverse(TickFacing(c));
        string B(Vector3 v)
        {
            var b = toBody * v;
            return F(
                $"({b.x:+0.000;-0.000}, {b.y:+0.000;-0.000}, {b.z:+0.000;-0.000}) {b.magnitude:0.000}"
            );
        }
        rig.ControllerToBone(out var lp, out var lr);
        var k = -(Quaternion.Inverse(lr) * lp);
        var drawn = DrawnHands.DrawnBone(hand.transform);
        var mid = DrawnHands.DrawnBone(fore.transform);
        var pose = driver.Pose;
        var controller = left ? pose.LeftHandPosition : pose.RightHandPosition;
        var chain = new System.Text.StringBuilder();
        if (driver.HandTarget(left, out var aimed, out var aimedRot))
        {
            // The bones are the ragdoll's own transforms, in the animated pose only inside the fixed step
            // (CharacterRagdoll.cs:155-181): the IK's result survives as each part's saved rotation
            // (Bodypart.SaveAnimationData, Bodypart.cs:126-136), which the ragdoll is driven toward. The animated arm
            // is rebuilt from those on the ragdoll's own shoulder and bone offsets.
            var animUpper = AnimatedRotation(upper);
            var animFore = AnimatedRotation(fore);
            var animHand = AnimatedRotation(hand);
            var wristAnim =
                upper.transform.position
                + animUpper
                    * (
                        Quaternion.Inverse(upper.transform.rotation)
                        * (fore.transform.position - upper.transform.position)
                    )
                + animFore
                    * (
                        Quaternion.Inverse(fore.transform.rotation)
                        * (hand.transform.position - fore.transform.position)
                    );
            var fistTarget = aimed + aimedRot * k;
            var fistAnim = wristAnim + animHand * k;
            var fistRag = hand.transform.position + hand.transform.rotation * k;
            var fistDrawn = drawn.position + drawn.rotation * k * DrawnHands.Factor;
            float ragdollReach = Vector3.Distance(
                upper.transform.position,
                hand.transform.position
            );
            float drawnScale =
                ragdollReach > 1e-4f
                    ? Vector3.Distance(
                        DrawnHands.DrawnBone(upper.transform).position,
                        drawn.position
                    ) / ragdollReach
                    : 1f;
            var expected =
                controller
                + drawnScale
                    * (
                        driver.DeflectionShift(left)
                        + driver.BackShift(left)
                        + driver.BackWeight(left) * driver.ReachMapShift(left)
                    );
            chain
                .Append(
                    "fist misses (body right, up, forward; m): target off the judge's expected "
                )
                .Append(B(fistTarget - expected))
                .Append(", animated arm off target ")
                .Append(B(fistAnim - fistTarget))
                .Append(
                    F(
                        $" (wrist {Vector3.Distance(wristAnim, aimed):0.000} m, {Quaternion.Angle(animHand, aimedRot):0} deg)"
                    )
                )
                .Append(", ragdoll off animated ")
                .Append(B(fistRag - fistAnim))
                .Append(
                    F(
                        $" (wrist {Vector3.Distance(hand.transform.position, wristAnim):0.000} m; ragdoll bones off their animated rotation: torso {(refs.ragdoll.partDict.TryGetValue(BodypartType.Torso, out var torsoPart) ? Quaternion.Angle(torsoPart.transform.rotation, AnimatedRotation(torsoPart)) : -1f):0}, upper arm {Quaternion.Angle(upper.transform.rotation, animUpper):0}, forearm {Quaternion.Angle(fore.transform.rotation, animFore):0}, hand {Quaternion.Angle(hand.transform.rotation, animHand):0} deg)"
                    )
                )
                .Append(", drawn off ragdoll ")
                .Append(B(fistDrawn - fistRag))
                .Append(F($" ({Quaternion.Angle(drawn.rotation, hand.transform.rotation):0} deg)"))
                .Append(", drawn off expected ")
                .Append(B(fistDrawn - expected))
                .Append(
                    F(
                        $"; shoulder to target {Vector3.Distance(upper.transform.position, aimed):0.000} m, to the ragdoll wrist {ragdollReach:0.000} m, arm {Vector3.Distance(upper.transform.position, fore.transform.position) + Vector3.Distance(fore.transform.position, hand.transform.position):0.000} m, drawn x{drawnScale:0.00}"
                    )
                );
            // What holds a ragdoll-led arm off its animated pose (#288, #289 D3): the elbow's bend, each joint's miss
            // in its own space (the follow torque has no axis near 180, Bodypart.cs:183-191), the elbow's live limits
            // and every joint on the hand's rigidbody (the game's weld sits there, CharacterItems.cs:647-650).
            var elbowAnim =
                upper.transform.position
                + animUpper
                    * (
                        Quaternion.Inverse(upper.transform.rotation)
                        * (fore.transform.position - upper.transform.position)
                    );
            var shoulderJoint = upper.GetComponent<ConfigurableJoint>();
            var parent =
                shoulderJoint != null && shoulderJoint.connectedBody != null
                    ? shoulderJoint.connectedBody.GetComponent<Bodypart>()
                    : null;
            var elbowJoint = fore.GetComponent<ConfigurableJoint>();
            chain
                .Append(
                    F(
                        $"; elbow interior animated {Vector3.Angle(upper.transform.position - elbowAnim, wristAnim - elbowAnim):0} ragdoll {Vector3.Angle(upper.transform.position - fore.transform.position, hand.transform.position - fore.transform.position):0} deg; joint-space off: elbow {JointSpaceOff(upper, animUpper, fore, animFore):0}, shoulder {(parent != null ? JointSpaceOff(parent, AnimatedRotation(parent), upper, animUpper) : -1f):0} deg; elbow limits "
                    )
                )
                .Append(
                    elbowJoint != null
                        ? F(
                            $"{elbowJoint.angularXMotion} X {elbowJoint.lowAngularXLimit.limit:0}..{elbowJoint.highAngularXLimit.limit:0} Y {elbowJoint.angularYLimit.limit:0} Z {elbowJoint.angularZLimit.limit:0}"
                        )
                        : "none"
                )
                .Append("; off the joint's rest: shoulder ")
                .Append(JointSeam(upper))
                .Append(", elbow ")
                .Append(JointSeam(fore))
                .Append(", hand ")
                .Append(JointSeam(hand))
                .Append("; hand joints: ");
            hand.GetComponents(handJoints);
            for (int j = 0; j < handJoints.Count; j++)
            {
                var body = handJoints[j].connectedBody;
                chain
                    .Append(j > 0 ? ", " : "")
                    .Append(handJoints[j].GetType().Name)
                    .Append("->")
                    .Append(body != null ? body.name : "world");
            }
            if (handJoints.Count == 0)
                chain.Append("none");
            handJoints.Clear();
        }
        // The drawn forearm against the head: how far from the elbow it stays inside, and the ragdoll's own depth.
        float inside = 0f,
            deepest = float.NegativeInfinity,
            ragdoll = float.NegativeInfinity;
        for (int s = 0; s < armShapeCount; s++)
        {
            var shape = armShapeBuf[s];
            if (!shape.ClearsLine)
                continue;
            ragdoll = Mathf.Max(
                ragdoll,
                BodyClearance.CapsuleDepth(
                    fore.transform.position.N(),
                    hand.transform.position.N(),
                    shape.A,
                    shape.B,
                    shape.Radius
                )
            );
            for (int i = 0; i <= 20; i++)
            {
                var p = Vector3.Lerp(mid.position, drawn.position, i / 20f).N();
                float depth = BodyClearance.CapsuleDepth(p, p, shape.A, shape.B, shape.Radius);
                deepest = Mathf.Max(deepest, depth);
                if (depth > ArmPoseJudge.MaxDepth)
                    inside = Mathf.Max(inside, i / 20f);
            }
        }
        // What the arm's colliders rest on: the ragdoll follows rotations only, so a body part or the held item in the
        // way holds the arm off its animated pose.
        var touching = new System.Text.StringBuilder();
        void Touch(Bodypart part, Collider own, Collider col, string on)
        {
            bool overlap = Physics.ComputePenetration(
                own,
                own.transform.position,
                own.transform.rotation,
                col,
                col.transform.position,
                col.transform.rotation,
                out _,
                out float depth
            );
            var near = own.ClosestPoint(col.bounds.center);
            float gap = Vector3.Distance(col.ClosestPoint(near), near);
            if (!overlap && gap > 0.03f)
                return;
            bool ignored =
                Physics.GetIgnoreCollision(own, col)
                || Physics.GetIgnoreLayerCollision(own.gameObject.layer, col.gameObject.layer);
            touching
                .Append(touching.Length > 0 ? ", " : "")
                .Append(
                    F(
                        $"{part.partType} on {on} {(overlap ? F($"overlapping {depth:0.000} m") : F($"{gap:0.000} m apart"))} ({(ignored ? "collision ignored" : "colliding")})"
                    )
                );
        }
        var item = c.data.currentItem;
        foreach (var part in new[] { upper, fore, hand })
        foreach (var own in part.GetComponentsInChildren<Collider>())
        {
            if (!own.enabled || own.isTrigger || own.attachedRigidbody != part.Rig)
                continue;
            if (item != null)
                foreach (var col in item.GetComponentsInChildren<Collider>())
                    if (col.enabled && !col.isTrigger && col is not MeshCollider { convex: false })
                        Touch(part, own, col, item.name);
            foreach (var other in refs.ragdoll.partList)
            {
                // The hand and its own upper arm share no joint and meet in a deep fold (#288).
                if (
                    (other == upper || other == fore || other == hand)
                    && !(part == hand && other == upper)
                )
                    continue;
                foreach (var col in other.GetComponentsInChildren<Collider>())
                {
                    if (!col.enabled || col.isTrigger || col.attachedRigidbody != other.Rig)
                        continue;
                    Touch(part, own, col, other.partType.ToString());
                }
            }
        }
        Plugin.Log.LogInfo(
            F(
                $"[selftest] arm-chain {id} {label} {chain}; touching: {(touching.Length > 0 ? touching.ToString() : "nothing within 0.03 m")}; head: drawn forearm deepest {deepest:0.000} m, over the limit up to {inside:0.00} of its length from the elbow, ragdoll forearm {ragdoll:0.000} m, drawn wrist {BodyClearanceWrist(drawn.position):0.000} m"
            )
        );
        return contact;
    }

    static readonly List<Joint> handJoints = [];
    static bool armCollidersLogged;

    /// <summary>A child part's rotation off its parent's, ragdoll against animated: a joint's own miss, which the
    /// part's world angles mix with every joint above it.</summary>
    static float JointSpaceOff(
        Bodypart parent,
        Quaternion parentAnim,
        Bodypart child,
        Quaternion childAnim
    ) =>
        Quaternion.Angle(
            Quaternion.Inverse(parent.transform.rotation) * child.transform.rotation,
            Quaternion.Inverse(parentAnim) * childAnim
        );

    /// <summary>A joint's twist about its axis and its swing off the rotation it was made at, ragdoll then animated,
    /// degrees (the game limits both to 177, RigCreator.cs:168-192). In b62's bookf3 the main forearm sat folded past
    /// flat, on the far side of its upper arm: its elbow was off by the animated and the ragdoll interior angle together
    /// (32 + 31, read 62), for seconds and with no body part touching it. Those limits held it (#289); the driver takes
    /// them off a tracked arm, and <see cref="OverFold"/> proves it.</summary>
    static string JointSeam(Bodypart child)
    {
        var joint = child.GetComponent<ConfigurableJoint>();
        if (joint == null || animRest == null || animLocal == null)
            return "unread";
        var rest = Quaternion.Inverse(animRest(child));
        var axis = joint.axis.normalized;
        string Off(Quaternion local)
        {
            var q = rest * local;
            float along = Vector3.Dot(new Vector3(q.x, q.y, q.z), axis);
            float twist = Mathf.DeltaAngle(0f, 2f * Mathf.Atan2(along, q.w) * Mathf.Rad2Deg);
            float swing =
                2f
                * Mathf.Acos(Mathf.Min(1f, Mathf.Sqrt(along * along + q.w * q.w)))
                * Mathf.Rad2Deg;
            return F($"twist {twist:0} swing {swing:0}");
        }
        return F($"{Off(child.transform.localRotation)} (animated {Off(animLocal(child))})");
    }

    /// <summary>Once per launch, each arm's colliders (<c>[selftest] arm colliders L|R</c>) with the rigidbody
    /// physics gives each: <see cref="LogArmChain"/>'s contact read sees only a part's colliders on that part's own
    /// rigidbody, so a hand collider on another one would be blind there (#288, #289 D3).</summary>
    static void LogArmColliders(Character c)
    {
        if (armCollidersLogged)
            return;
        armCollidersLogged = true;
        foreach (bool left in new[] { true, false })
        {
            if (!DrawnArm(c, left, out var upper, out var fore, out var hand))
                continue;
            var list = new System.Text.StringBuilder();
            foreach (var part in new[] { upper, fore, hand })
            foreach (var col in part.GetComponentsInChildren<Collider>())
            {
                // Each collider once, under the part whose transform holds it.
                if (col.GetComponentInParent<Bodypart>() != part)
                    continue;
                list.Append(list.Length > 0 ? ", " : "")
                    .Append(
                        F(
                            $"{part.partType}/{col.name} enabled {col.enabled} trigger {col.isTrigger} on {(col.attachedRigidbody != null ? col.attachedRigidbody.name : "none")}"
                        )
                    );
            }
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] arm colliders {(left ? "L" : "R")}: {(list.Length > 0 ? list.ToString() : "none")}"
                )
            );
        }
    }

    /// <summary>An arm's contact with the body as <see cref="LogArmChain"/> read it: the forearm's least collider gap
    /// to Mid and Hip (m, 0 overlapping), whether physics finds them overlapping and how deep, that pair's contact
    /// distance (both <see cref="Collider.contactOffset"/>s), and the upper arm's and forearm's angles off their
    /// animated rotation (degrees). Unread (no collider, not animated) by default, so a clause on it fails.</summary>
    internal struct ArmContact
    {
        public int Colliders;
        public float ForearmGap;
        public bool Overlap;
        public float OverlapDepth;
        public float ContactDistance;
        public bool Animated;
        public float UpperOff;
        public float ForeOff;
    }

    static readonly BodypartType[] ArmRestParts = { BodypartType.Mid, BodypartType.Hip };

    /// <summary>A part's own enabled, solid colliders (not a nested part's).</summary>
    static IEnumerable<Collider> OwnSolid(Bodypart part)
    {
        foreach (var col in part.GetComponentsInChildren<Collider>())
            if (col.enabled && !col.isTrigger && col.attachedRigidbody == part.Rig)
                yield return col;
    }

    /// <summary>The <paramref name="fore"/>arm's colliders against Mid's and Hip's into <paramref name="contact"/>.</summary>
    static void ForearmContact(
        Dictionary<BodypartType, Bodypart> parts,
        Bodypart fore,
        ref ArmContact contact
    )
    {
        foreach (var type in ArmRestParts)
        {
            if (!parts.TryGetValue(type, out var body) || body == null)
                continue;
            foreach (var own in OwnSolid(fore))
            foreach (var col in OwnSolid(body))
            {
                contact.Colliders++;
                bool overlap = Physics.ComputePenetration(
                    own,
                    own.transform.position,
                    own.transform.rotation,
                    col,
                    col.transform.position,
                    col.transform.rotation,
                    out _,
                    out float depth
                );
                // The least gap between two convex shapes: alternate projections from the body's centre, so a
                // forearm lying along Mid or Hip does not read the clearance along one line only.
                var p = own.ClosestPoint(col.bounds.center);
                var q = col.ClosestPoint(p);
                for (int i = 0; i < 4; i++)
                {
                    p = own.ClosestPoint(q);
                    q = col.ClosestPoint(p);
                }
                float gap = overlap ? 0f : Vector3.Distance(p, q);
                if (overlap)
                {
                    contact.Overlap = true;
                    contact.OverlapDepth = Mathf.Max(contact.OverlapDepth, depth);
                }
                if (gap < contact.ForearmGap)
                {
                    contact.ForearmGap = gap;
                    contact.ContactDistance = own.contactOffset + col.contactOffset;
                }
            }
        }
    }

    static HarmonyLib.AccessTools.FieldRef<Bodypart, Vector3> animForward;
    static HarmonyLib.AccessTools.FieldRef<Bodypart, Vector3> animUp;

    /// <summary>A part's local rotation when its joint was made, and the animated one its drive aims at
    /// (Bodypart.cs:25, :31, :179).</summary>
    static HarmonyLib.AccessTools.FieldRef<Bodypart, Quaternion> animRest,
        animLocal;
    static bool animResolved;

    /// <summary>The world rotation the animation (with the IK) last gave a ragdoll part (Bodypart.cs:133-135); the
    /// part's own before any was saved, or when a game update renamed the fields (resolved on first use, so that
    /// costs this readout only).</summary>
    static Quaternion AnimatedRotation(Bodypart part)
    {
        _ = AnimatedRotation(part, out var rot);
        return rot;
    }

    /// <inheritdoc cref="AnimatedRotation(Bodypart)"/>
    /// <returns>False when it is the part's own rotation, not an animated one.</returns>
    static bool AnimatedRotation(Bodypart part, out Quaternion rotation)
    {
        if (!animResolved)
        {
            animResolved = true;
            try
            {
                animForward = GameMember.Field<Bodypart, Vector3>("targetForward");
                animUp = GameMember.Field<Bodypart, Vector3>("targetUp");
                animRest = GameMember.Field<Bodypart, Quaternion>("startLocal");
                animLocal = GameMember.Field<Bodypart, Quaternion>("targetRotation");
            }
            catch (System.Exception e)
            {
                animForward = animUp = null;
                animRest = animLocal = null;
                Plugin.Log.LogWarning(
                    "[selftest] arm-chain: Bodypart.targetForward/targetUp/startLocal/targetRotation not found, the animated arm reads as the ragdoll's: "
                        + e.Message
                );
            }
        }
        rotation = part.transform.rotation;
        if (animForward == null || animUp == null)
            return false;
        var f = animForward(part);
        var u = animUp(part);
        if (f == Vector3.zero || u == Vector3.zero)
            return false;
        rotation = Quaternion.LookRotation(f, u);
        return true;
    }

    /// <summary>How deep a point sits in the head shape collected this frame (negative: clear).</summary>
    float BodyClearanceWrist(Vector3 p)
    {
        float depth = float.NegativeInfinity;
        for (int s = 0; s < armShapeCount; s++)
            if (armShapeBuf[s].ClearsLine)
                depth = Mathf.Max(
                    depth,
                    BodyClearance.CapsuleDepth(
                        p.N(),
                        p.N(),
                        armShapeBuf[s].A,
                        armShapeBuf[s].B,
                        armShapeBuf[s].Radius
                    )
                );
        return depth;
    }

    /// <summary>What <see cref="ArmTicks"/> gathered for one hand.</summary>
    struct TickWatch
    {
        public bool Seen;
        public Vector3 Target;
        public Vector3 Ragdoll;
        public float Roll;
        public float RollFirst;
        public float RollTravel;
        public float TargetStep;
        public float RagdollStep;
        public float RollStep;
        public float RollStepAt;
    }

    readonly TickWatch[] armTicks = new TickWatch[2];
    string armTickTag;
    float armTickStart;

    /// <summary>Samples both hands after every physics tick while <see cref="armTickTag"/> is set: the IK target and
    /// the ragdoll hand in the body's frame and the ragdoll wrist's roll, keeping each one's largest step in a tick
    /// (a rendered frame at the virtual headset's 13 fps spans about four), and one <c>[selftest] arm-tick</c> line
    /// a tick.</summary>
    IEnumerator ArmTicks(Character c, AvatarPoseDriver driver)
    {
        var wait = new WaitForFixedUpdate();
        var frame = c.refs.rigCreator != null ? c.refs.rigCreator.transform : c.transform;
        while (c != null)
        {
            yield return wait;
            if (armTickTag == null)
                continue;
            var toBody = Quaternion.Inverse(TickFacing(c));
            var line = new System.Text.StringBuilder();
            for (int i = 0; i < 2; i++)
            {
                bool left = i == 0;
                if (
                    !DrawnArm(c, left, out var upper, out var fore, out var hand)
                    || !driver.HandTarget(left, out var aimed, out _)
                )
                    continue;
                ref var w = ref armTicks[i];
                var target = toBody * (aimed - frame.position);
                var ragdoll = toBody * (hand.transform.position - frame.position);
                driver.JointAngles(
                    left,
                    false,
                    fore.transform,
                    hand.transform,
                    out float roll,
                    out float bend
                );
                float targetStep = w.Seen ? Vector3.Distance(target, w.Target) : 0f;
                float ragdollStep = w.Seen ? Vector3.Distance(ragdoll, w.Ragdoll) : 0f;
                float rollStep = w.Seen ? Mathf.Abs(Mathf.DeltaAngle(w.Roll, roll)) : 0f;
                w.TargetStep = Mathf.Max(w.TargetStep, targetStep);
                w.RagdollStep = Mathf.Max(w.RagdollStep, ragdollStep);
                w.RollTravel += rollStep;
                if (!w.Seen)
                    w.RollFirst = roll;
                if (rollStep > w.RollStep)
                {
                    w.RollStep = rollStep;
                    w.RollStepAt = Now - armTickStart;
                }
                w.Seen = true;
                w.Target = target;
                w.Ragdoll = ragdoll;
                w.Roll = roll;
                line.Append(
                    F(
                        $" {(left ? "L" : "R")} target step {targetStep:0.000} ragdoll step {ragdollStep:0.000} m, back {driver.BackShift(left).magnitude:0.000} w {driver.BackWeight(left):0.00} deflect {driver.Deflection(left):0.000}, shoulder-target {Vector3.Distance(upper.transform.position, aimed):0.000} m, wrist roll {roll:0} bend {bend:0} step {rollStep:0} deg;"
                    )
                );
            }
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] arm-tick {armTickTag} t={Now - armTickStart:0.000} fixed {Time.fixedTime:0.000} frame {Time.frameCount} reach calls {driver.ReachCalls} shift L {driver.ShiftWeight(true):0.000} R {driver.ShiftWeight(false):0.000} held {HeldItem() != null} eye off head {(driver.EyeOffHead is { } off ? Vector3.Dot(off, Vector3.ProjectOnPlane(frame.forward, Vector3.up).normalized) : float.NaN):0.000} wound L {-driver.TwistOf(true).Total * Mathf.Rad2Deg:0} R {driver.TwistOf(false).Total * Mathf.Rad2Deg:0}{line}"
                )
            );
        }
    }

    void ArmTicksBegin(string tag)
    {
        armTicks[0] = armTicks[1] = default;
        armTickStart = Now;
        armTickTag = tag;
    }

    /// <summary>Both scripted hands eased from <paramref name="from"/> to <paramref name="to"/> as
    /// <see cref="ArmSweepTo"/> eases them, stopping at <paramref name="stopAt"/> of the way, with a
    /// <c>[selftest] arm-frame</c> line a rendered frame; returns in <see cref="sweepWorstAt"/> the share of the way
    /// at which either wrist's roll stepped most in a frame.</summary>
    IEnumerator ArmSweepTraced(
        string tag,
        Character c,
        AvatarPoseDriver driver,
        Vector3 eye,
        Vector3 forward,
        Vector3 right,
        ArmPoseSpec from,
        ArmPoseSpec to,
        float stopAt
    )
    {
        PoseGrip(eye, forward, right, from, true, out var l0, out var lr0);
        PoseGrip(eye, forward, right, from, false, out var r0, out var rr0);
        PoseGrip(eye, forward, right, to, true, out var l1, out var lr1);
        PoseGrip(eye, forward, right, to, false, out var r1, out var rr1);
        var endOfFrame = new WaitForEndOfFrame();
        float swept = 0f,
            last = Now,
            worst = 0f;
        var lastRoll = new float[2];
        bool seen = false;
        sweepWorstAt = stopAt;
        sweepLeast[0] = sweepLeast[1] = float.PositiveInfinity;
        while (true)
        {
            float t = Mathf.Min(Mathf.SmoothStep(0f, 1f, swept / ArmPoseSweep), stopAt);
            scriptLeft.Position = Vector3.Lerp(l0, l1, t);
            scriptLeft.Rotation = Quaternion.Slerp(lr0, lr1, t);
            scriptRight.Position = Vector3.Lerp(r0, r1, t);
            scriptRight.Rotation = Quaternion.Slerp(rr0, rr1, t);
            yield return endOfFrame;
            swept += SweepFrame();
            TrackFlip(c, driver, true);
            TrackFlip(c, driver, false);
            var line = new System.Text.StringBuilder();
            for (int i = 0; i < 2; i++)
            {
                bool left = i == 0;
                if (!DrawnArm(c, left, out var upper, out var fore, out var hand))
                    continue;
                var up = DrawnHands.DrawnBone(upper.transform);
                var mid = DrawnHands.DrawnBone(fore.transform);
                var tip = DrawnHands.DrawnBone(hand.transform);
                driver.JointAngles(left, false, mid, tip, out float roll, out float bend);
                driver.JointAngles(left, true, up, mid, out float elbowRoll, out _);
                float step = seen ? Mathf.Abs(Mathf.DeltaAngle(lastRoll[i], roll)) : 0f;
                lastRoll[i] = roll;
                if (step > worst)
                {
                    worst = step;
                    sweepWorstAt = t;
                }
                float toTarget = driver.HandTarget(left, out var aimed, out _)
                    ? Vector3.Distance(upper.transform.position, aimed)
                    : -1f;
                if (toTarget >= 0f)
                    sweepLeast[i] = Mathf.Min(sweepLeast[i], toTarget);
                line.Append(
                    F(
                        $" {(left ? "L" : "R")} wrist roll {roll:0} (step {step:0}) bend {bend:0}, elbow roll {elbowRoll:0}, elbow angle {Vector3.Angle(up.position - mid.position, tip.position - mid.position):0} deg, shoulder-target {toTarget:0.000} m, back w {driver.BackWeight(left):0.00} {driver.BackShift(left).magnitude:0.000} m, deflect {driver.Deflection(left):0.000} m;"
                    )
                );
            }
            seen = true;
            Plugin.Log.LogInfo(
                F($"[selftest] arm-frame {tag} t={t:0.000} dt={(Now - last) * 1000f:0} ms{line}")
            );
            last = Now;
            if (t >= stopAt)
                yield break;
        }
    }

    /// <summary>How long the given item's first frame is held (ms): past four physics ticks, so the equip's attach (the
    /// fourth, CharacterItems.cs:610-637) comes before that frame's Update.</summary>
    const int SlowGiveMs = 80;

    /// <summary>Physics ticks the last held frame ran, and the least that brings the attach into it.</summary>
    int slowGiveTicks;
    const int MinSlowGiveTicks = 4;

    /// <summary>Holds the frame an item arrives in hand for <see cref="SlowGiveMs"/>, as a player under 20 fps has it.</summary>
    IEnumerator SlowFrameAtGive()
    {
        slowGiveTicks = 0;
        var frameEnd = new WaitForEndOfFrame();
        for (float until = Now + 5f; HeldItem() == null; )
        {
            if (Now > until)
                yield break;
            yield return frameEnd;
        }
        float ticked = Time.fixedTime;
        System.Threading.Thread.Sleep(SlowGiveMs);
        yield return null;
        slowGiveTicks = Mathf.RoundToInt((Time.fixedTime - ticked) / Time.fixedDeltaTime);
    }

    float sweepWorstAt;

    /// <summary>The nearest each hand's IK target came to its shoulder in the last traced sweep, metres.</summary>
    readonly float[] sweepLeast = new float[2];

    /// <summary>Nearest an empty hand's IK target may come to its shoulder, metres: <see cref="BodyClearance.Unfold"/>
    /// keeps it 0.25 m out on the scout, and under about 0.18 m (the upper arm less the forearm) the arm cannot fold
    /// to it at all, so the wrist bends a half turn and its roll spins.</summary>
    const float MinSweepReach = 0.2f;

    static ArmPoseSpec ArmPoseNamed(string name)
    {
        foreach (var pose in ArmPoseCatalog.All)
            if (pose.Name == name)
                return pose;
        return ArmPoseCatalog.Sides;
    }

    /// <summary>
    /// <c>vr.502-arm-transitions</c>: the two moves the pose sweep leaves out (#199). A hand raised from behind the
    /// back (<c>own-back</c>) to behind the head and back passes the shoulder where the arm folds shut: judged on the
    /// roll and elbow watch of vr.500 and on the wrist taking the short way round
    /// (<see cref="ArmPoseJudge.MaxRollDetour"/>), traced a frame and a tick, with a witness pair held at the frame the wrist
    /// rolled most. An item given to a hand resting behind the back ends that hand's behind-the-back shift: the IK
    /// target's largest step in one tick is judged against <see cref="MaxTargetStep"/>, with the same grab in front
    /// of the chest as the control. The own-back grab's drawn fist is judged on its largest frame step against
    /// <see cref="MaxOwnBackFistStep"/> (logged with its swing beside the control's) and on reaching its controller
    /// (<see cref="MaxOwnBackFistGap"/>), in each hand. Before the grabs both elbows are thrown past flat
    /// (<see cref="OverFold"/>).
    /// </summary>
    IEnumerator ArmTransitionsStep(Item prefab)
    {
        const string id = "vr.502-arm-transitions";
        var c = Character.localCharacter;
        var driver = c != null ? AvatarPoseDriver.Of(c) : null;
        if (!VRSession.Active || driver == null || c.refs.ragdoll == null)
        {
            stepSkip = "flat play, or no pose driver or ragdoll";
            yield break;
        }
        var fails = new List<string>();
        var notes = new List<string>();
        yield return WaitFor(() => driver.ArmWeight >= 1f, ArmTrackedWait);
        HeadFrame(out var eye, out var forward, out var right);
        bool gestures = Emotes.EmotesFeature.Gestures.Value;
        Emotes.EmotesFeature.Gestures.Value = false;
        var walk = LocomotionInput.StanceWalkForTrace;
        float savedWalkDelay = walk.Delay;
        walk.Delay = float.PositiveInfinity;
        armShapes = new BodyShapes(c);
        var ticks = StartCoroutine(ArmTicks(c, driver));
        var ownBack = ArmPoseNamed("own-back");
        var behindHead = ArmPoseNamed("behind-head");
        var front = ArmPoseNamed("forward");
        try
        {
            // Forward first: the reach map learns the player's reach there, as in vr.500.
            yield return ArmSweepTo(c, driver, eye, forward, right, front, front, 0f, 0f);
            yield return Wait(ArmPoseSettle);
            yield return ArmSweepTo(c, driver, eye, forward, right, ownBack, ownBack, 0f, 0f);
            yield return Wait(ArmPoseSettle);
            yield return Witness("own-back");
            var up = new TickWatch[2];
            for (int leg = 0; leg < 2; leg++)
            {
                string legTag = leg == 0 ? "own-back>behind-head" : "behind-head>own-back";
                armFlip[0] = armFlip[1] = 0f;
                rollFlip[0] = rollFlip[1] = 0f;
                rollSeen[0] = rollSeen[1] = false;
                armLast[0] = armLast[1] = default;
                ArmTicksBegin(legTag);
                yield return ArmSweepTraced(
                    legTag,
                    c,
                    driver,
                    eye,
                    forward,
                    right,
                    leg == 0 ? ownBack : behindHead,
                    leg == 0 ? behindHead : ownBack,
                    1f
                );
                float worstAt = sweepWorstAt;
                float settle = Now + ArmPoseSettle;
                var endOfFrame = new WaitForEndOfFrame();
                while (Now < settle)
                {
                    yield return endOfFrame;
                    TrackFlip(c, driver, true);
                    TrackFlip(c, driver, false);
                }
                armTickTag = null;
                for (int i = 0; i < 2; i++)
                {
                    string clause = legTag + (i == 0 ? ".L" : ".R");
                    ArmClause(
                        id,
                        clause + ".roll-flip",
                        // The tick too: a hitch frame's scaled turn can hide a quarter turn made in one tick.
                        rollFlip[i] <= ArmPoseJudge.MaxFlipDegrees
                            && armTicks[i].RollStep <= ArmPoseJudge.MaxFlipDegrees,
                        F(
                            $"{rollFlip[i]:0} deg a frame ({(rollFlipWrist[i] ? "wrist" : "elbow")}); the ragdoll wrist's roll stepped {armTicks[i].RollStep:0} deg in one tick at {armTicks[i].RollStepAt:0.00} s, the frame's worst at {worstAt:0.00} of the way"
                        ),
                        F($"{ArmPoseJudge.MaxFlipDegrees:0} deg a frame or a tick"),
                        fails
                    );
                    // Each way ends where the other began, so the way up is judged once the way down has started.
                    if (leg == 0)
                        up[i] = armTicks[i];
                    else
                    {
                        string hand = i == 0 ? ".L" : ".R";
                        RollTravelClause(
                            id,
                            "own-back>behind-head" + hand,
                            up[i],
                            armTicks[i].RollFirst,
                            fails
                        );
                        RollTravelClause(id, clause, armTicks[i], up[i].RollFirst, fails);
                    }
                    ArmClause(
                        id,
                        clause + ".fold-reach",
                        sweepLeast[i] >= MinSweepReach,
                        F($"IK target {sweepLeast[i]:0.000} m from the shoulder at its nearest"),
                        F($">= {MinSweepReach:0.00} m"),
                        fails
                    );
                    ArmClause(
                        id,
                        clause + ".elbow-flip",
                        armFlip[i] <= ArmPoseJudge.MaxFlipDegrees,
                        F($"{armFlip[i]:0} deg"),
                        F($"{ArmPoseJudge.MaxFlipDegrees:0} deg a frame over the arm's own turn"),
                        fails
                    );
                }
                if (leg == 0)
                {
                    // Held where the wrist rolled most, for the pictures: settled there, so the transient is gone and
                    // what shows is the fold itself.
                    yield return ArmSweepTo(
                        c,
                        driver,
                        eye,
                        forward,
                        right,
                        ownBack,
                        ownBack,
                        0f,
                        0f
                    );
                    yield return ArmSweepTraced(
                        "to-worst",
                        c,
                        driver,
                        eye,
                        forward,
                        right,
                        ownBack,
                        behindHead,
                        worstAt
                    );
                    yield return Wait(ArmPoseSettle);
                    armShapeCount = armShapes.Collect(
                        armShapeBuf,
                        Rig.RigDriver.TryEyeRenderers(c, out var eyeAt) ? eyeAt : null
                    );
                    LogArmChain(id, "worst-roll.L", c, driver, true);
                    LogArmChain(id, "worst-roll.R", c, driver, false);
                    yield return Witness("worst-roll");
                    yield return ArmSweepTo(
                        c,
                        driver,
                        eye,
                        forward,
                        right,
                        behindHead,
                        behindHead,
                        0f,
                        0f
                    );
                    yield return Wait(ArmPoseSettle);
                }
            }

            yield return OverFold(id, c, driver, forward, fails);

            // The grab: behind the back, then in front of the chest as the control. The own-back grab's drawn fist's
            // largest frame step is judged on its own; it and the swing (path less net move) are logged beside the
            // control's, #199.
            float ownStep = 0f,
                ownSwing = 0f,
                ownNet = 0f,
                ownPath = 0f;
            string ownTag = "";
            for (int round = 0; round < 5; round++)
            {
                // Behind the back with the left hand, then the right one, both again in a slow frame, then the control.
                bool own = round < 4;
                bool slow = own && round >= 2;
                bool giveLeft = own && round % 2 == 0;
                var at = own ? ownBack : front;
                string grabTag =
                    slow ? "grab-own-back-slow"
                    : own ? "grab-own-back"
                    : "grab-forward";
                yield return ArmSweepTo(c, driver, eye, forward, right, at, at, 0f, 0f);
                yield return Wait(ArmPoseSettle + 0.5f);
                if (round is 0 or 4)
                    yield return Witness(grabTag + "-before");
                var before = new Vector3[2];
                for (int i = 0; i < 2; i++)
                    before[i] = DrawnFist(c, driver, i == 0);
                ArmTicksBegin(grabTag);
                yield return Wait(0.2f);
                // The rest pose's own noise, before the grab.
                float restL = armTicks[0].TargetStep,
                    restR = armTicks[1].TargetStep;
                if (slow)
                    StartCoroutine(SlowFrameAtGive());
                yield return GiveAndHold(prefab, giveLeft);
                if (!stepOk)
                    yield break;
                bool heldLeft = LocalHold.ItemInLeftHand;
                if (heldLeft != giveLeft)
                    fails.Add($"{grabTag}: the Compass came to the {Side(heldLeft)} hand");
                Script(heldLeft).Grip = 1f;
                int h = heldLeft ? 0 : 1;
                // The drawn fist a rendered frame, in the body's axes: what the player and a mirror see of the jump.
                var bodyFrame =
                    c.refs.rigCreator != null ? c.refs.rigCreator.transform : c.transform;
                var lastFist = Quaternion.Inverse(TickFacing(c)) * (before[h] - bodyFrame.position);
                float fistStep = 0f,
                    fistPath = 0f;
                int loose = 0;
                var frameEnd = new WaitForEndOfFrame();
                if (slow)
                {
                    // The held frame's own way is no leap: what follows it is judged.
                    yield return frameEnd;
                    lastFist =
                        Quaternion.Inverse(TickFacing(c))
                        * (DrawnFist(c, driver, heldLeft) - bodyFrame.position);
                }
                for (float until = Now + 1f; Now < until; )
                {
                    yield return frameEnd;
                    var fistNow =
                        Quaternion.Inverse(TickFacing(c))
                        * (DrawnFist(c, driver, heldLeft) - bodyFrame.position);
                    float step = Vector3.Distance(fistNow, lastFist);
                    fistStep = Mathf.Max(fistStep, step);
                    fistPath += step;
                    lastFist = fistNow;
                    if (driver.HeldReleased)
                        loose++;
                }
                armTickTag = null;
                var after = DrawnFist(c, driver, heldLeft);
                var controller = heldLeft
                    ? driver.Pose.LeftHandPosition
                    : driver.Pose.RightHandPosition;
                float gap = Vector3.Distance(after, controller);
                string grabValue = F(
                    $"IK target {armTicks[h].TargetStep:0.000} m in one tick (at rest before the grab {(heldLeft ? restL : restR):0.000}), ragdoll hand {armTicks[h].RagdollStep:0.000} m in one tick, drawn fist moved {Vector3.Distance(before[h], after):0.000} m in all ({fistStep:0.000} m in its largest frame, {fistPath:0.000} m of path in the second after) and ends {gap:0.000} m off its controller; wrist roll stepped {armTicks[h].RollStep:0} deg in one tick"
                );
                // The grab in front is the control: its target moves as far (the reach map's weight drops, #199 item 7),
                // and the drawn stretch covers it, so only its numbers are logged.
                if (own)
                    ArmClause(
                        id,
                        grabTag + (heldLeft ? ".L" : ".R") + ".target-step",
                        armTicks[h].TargetStep <= MaxTargetStep,
                        grabValue,
                        F($"{MaxTargetStep:0.00} m a tick with the controller still"),
                        fails
                    );
                else
                    Plugin.Log.LogInfo(
                        $"[selftest] judge {id} {grabTag}{(heldLeft ? ".L" : ".R")}.target-step CONTROL {grabValue}"
                    );
                float net = Vector3.Distance(before[h], after);
                if (own)
                {
                    // What holds a hand that did not come round.
                    LogArmChain(id, grabTag + (heldLeft ? ".L" : ".R"), c, driver, heldLeft);
                    ownTag = heldLeft ? ".L" : ".R";
                    if (!slow)
                        (ownStep, ownNet, ownPath, ownSwing) = (
                            fistStep,
                            net,
                            fistPath,
                            fistPath - net
                        );
                    ArmClause(
                        id,
                        grabTag + ownTag + ".fist-step",
                        fistStep <= MaxOwnBackFistStep,
                        F($"{fistStep:0.000} m in the drawn fist's largest frame after the grab"),
                        F($"{MaxOwnBackFistStep:0.00} m"),
                        fails
                    );
                    ArmClause(
                        id,
                        grabTag + ownTag + ".fist-end",
                        gap <= MaxOwnBackFistGap,
                        F($"{gap:0.000} m off its controller a second after the grab"),
                        F($"{MaxOwnBackFistGap:0.00} m"),
                        fails
                    );
                    if (slow)
                    {
                        var given = HeldItem();
                        bool ours =
                            given != null
                            && driver.Welds(given.rig)
                            && driver.HandWelded(heldLeft, given);
                        ArmClause(
                            id,
                            grabTag + ownTag + ".welded",
                            loose == 0 && ours && slowGiveTicks >= MinSlowGiveTicks,
                            $"{slowGiveTicks} physics ticks in the item's first frame; the item loose from the hand on {loose} frames of the second after, on our weld to that hand at its end {ours}",
                            $"at least {MinSlowGiveTicks} ticks, 0 frames, True",
                            fails
                        );
                    }
                }
                else
                {
                    // Logged, not judged against the control: over six runs the control's own largest frame read
                    // 0.033-0.271 m and its swing 0.038-0.810 m, so a limit set off it passed or failed on the
                    // control's noise (the own-back step has its absolute limit above, the swing none). The grab
                    // behind the back read 0.10-0.20 m and 0.50-0.72 m in all of them, before and after its target
                    // stopped stepping: the game snaps the ragdoll onto the animated pose at an equip
                    // (CharacterItems.cs:606-620), and the held hand ends nearer the shoulder than the arm folds (#199).
                    Plugin.Log.LogInfo(
                        F(
                            $"[selftest] judge {id} grab-own-back{ownTag}.fist NOTE {ownStep:0.000} m in the largest frame, path {ownPath:0.000} m less net move {ownNet:0.000} m = {ownSwing:0.000} m of swing; control (grab-forward) {fistStep:0.000} m, {fistPath:0.000} - {net:0.000} = {fistPath - net:0.000} m"
                        )
                    );
                }
                if (!slow)
                    yield return Witness(grabTag + (round == 0 ? "-left-after" : "-after"));
                yield return DropHeld();
                yield return Wait(0.5f);
            }
            yield return ArmSweepTo(
                c,
                driver,
                eye,
                forward,
                right,
                ArmPoseCatalog.Sides,
                ArmPoseCatalog.Sides,
                0f,
                0f
            );
        }
        finally
        {
            armTickTag = null;
            driver.KeepArmLimits = false;
            StopCoroutine(ticks);
            Emotes.EmotesFeature.Gestures.Value = gestures;
            walk.Delay = savedWalkDelay;
        }
        notes.Add(
            "every clause is a [selftest] judge vr.502-arm-transitions line; arm-frame and arm-tick lines trace both sweeps and the grabs"
        );
        Conclude(fails, notes);
    }

    /// <summary>vr.502: most a hand may be off its target <see cref="OverFoldSeconds"/> after its elbow was thrown past
    /// flat, metres (vr.500's limit for a hand at rest). The joint limits held it 0.13-0.15 m off in the replay.</summary>
    const float MaxOverFoldGap = 0.05f;
    const float OverFoldSeconds = 0.7f;

    /// <summary>
    /// vr.502's <c>over-fold</c> (#289): with both hands close under the front of their shoulders, fingers up, each elbow
    /// is thrown just past its joint's limit, as a fast move beside the shoulder leaves one now and then, and must bring
    /// its hand back. The same throw with the game's limits on is the control, logged only. In the replay they hold the
    /// arm in this pose under each of five idles, whose elbows bend about different axes.
    /// </summary>
    IEnumerator OverFold(
        string id,
        Character c,
        AvatarPoseDriver driver,
        Vector3 forward,
        List<string> fails
    )
    {
        var body = TickFacing(c);
        var origin = VRRig.Instance.Origin;
        for (int i = 0; i < 2; i++)
        {
            bool left = i == 0;
            if (!DrawnArm(c, left, out var upper, out _, out _))
                continue;
            // The wrist 0.27 m from the shoulder, where an empty hand's elbow folds most (BodyClearance.Unfold), the
            // grip a wrist's 0.07 m above it.
            var grip =
                upper.transform.position
                + body * new Vector3(0f, -0.19f, 0.19f)
                + Vector3.up * 0.07f;
            Script(left).Position = origin.InverseTransformPoint(grip);
            Script(left).Rotation = HandLook(Vector3.up, -forward);
        }
        yield return Wait(ArmPoseSettle);
        var fixedStep = new WaitForFixedUpdate();
        var before = new float[2];
        var thrown = new float[2];
        for (int round = 0; round < 2; round++)
        {
            bool limits = round == 0;
            driver.KeepArmLimits = limits;
            // The driver takes it up in its next LateUpdate, and an arm the control left over there comes back first.
            yield return Wait(OverFoldSeconds);
            yield return fixedStep;
            for (int i = 0; i < 2; i++)
            {
                before[i] = HandMiss(c, driver, i == 0);
                thrown[i] = ThrowPastFlat(c, i == 0);
            }
            yield return Wait(OverFoldSeconds);
            for (int i = 0; i < 2; i++)
            {
                bool left = i == 0;
                string clause = "over-fold" + (left ? ".L" : ".R");
                float gap = HandMiss(c, driver, left);
                // Read from the joint: a driver that no longer frees it must fail here, held or not.
                bool free =
                    DrawnArm(c, left, out _, out var fore, out _)
                    && fore.TryGetComponent<ConfigurableJoint>(out var elbow)
                    && elbow.angularXMotion == ConfigurableJointMotion.Free;
                string value = F(
                    $"the ragdoll hand {gap:0.000} m off its target {OverFoldSeconds:0.0} s after the elbow was thrown past flat, {before[i]:0.000} m before it, moved {thrown[i]:0.000} m by it; elbow limits {(free ? "off" : "on")}"
                );
                LogArmChain(id, clause + (limits ? ".control" : ""), c, driver, left);
                if (limits)
                    Plugin.Log.LogInfo(
                        $"[selftest] judge {id} {clause} CONTROL {(free ? "void, the limits did not come back" : gap > MaxOverFoldGap ? "held by the limits" : "not held")}: {value}"
                    );
                else
                    ArmClause(
                        id,
                        clause,
                        free
                            && before[i] <= MaxOverFoldGap
                            && thrown[i] > 2f * MaxOverFoldGap
                            && gap <= MaxOverFoldGap,
                        value,
                        F(
                            $"{MaxOverFoldGap:0.00} m before and after a throw over {2f * MaxOverFoldGap:0.00} m, limits off"
                        ),
                        fails
                    );
            }
        }
    }

    /// <summary>How far the <paramref name="left"/> ragdoll hand is off where its controller asks for it, metres;
    /// infinite when it cannot be read.</summary>
    static float HandMiss(Character c, AvatarPoseDriver driver, bool left) =>
        DrawnArm(c, left, out _, out _, out var hand) && driver.HandTarget(left, out var aimed)
            ? Vector3.Distance(hand.transform.position, aimed)
            : float.PositiveInfinity;

    /// <summary>Degrees off its rest a thrown elbow is put at: 10 past the half turn its joint's limits shut.</summary>
    const float PastFlat = 190f;

    /// <summary>Turns the <paramref name="left"/> ragdoll forearm on about its elbow, the way it is turned off the
    /// joint's rest already, to <see cref="PastFlat"/>, and takes the hand along, not turned. Call in a physics step.
    /// Returns how far the hand moved, metres.</summary>
    static float ThrowPastFlat(Character c, bool left)
    {
        if (!DrawnArm(c, left, out var upper, out var fore, out var hand))
            return 0f;
        var elbow = fore.Rig.position;
        var was = fore.Rig.rotation;
        // The elbow rests straight: its prefab has no local rotation (Elbow_L, Elbow_R).
        (Quaternion.Inverse(upper.Rig.rotation) * was).ToAngleAxis(out float angle, out var axis);
        if (angle > 180f)
            axis = -axis;
        var now = upper.Rig.rotation * Quaternion.AngleAxis(PastFlat, axis);
        var along = hand.Rig.position - elbow;
        var turned = now * Quaternion.Inverse(was) * along;
        fore.Rig.rotation = now;
        hand.Rig.position = elbow + turned;
        fore.Rig.linearVelocity = fore.Rig.angularVelocity = Vector3.zero;
        hand.Rig.linearVelocity = hand.Rig.angularVelocity = Vector3.zero;
        return Vector3.Distance(along, turned);
    }

    /// <summary>vr.502's <c>roll-travel</c>: the ragdoll wrist of one sweep took the short way to where its pose rests
    /// (<paramref name="rest"/>, degrees). Small steps the long way round pass <c>roll-flip</c> (#351).</summary>
    static void RollTravelClause(
        string id,
        string clause,
        TickWatch ticks,
        float rest,
        List<string> fails
    )
    {
        float detour = ArmPoseJudge.RollDetour(ticks.RollTravel, ticks.RollFirst, ticks.Roll, rest);
        ArmClause(
            id,
            clause + ".roll-travel",
            ticks.Seen && detour <= ArmPoseJudge.MaxRollDetour,
            ticks.Seen
                ? F(
                    $"the ragdoll wrist's roll travelled {ticks.RollTravel:0} deg from {ticks.RollFirst:0} to {ticks.Roll:0}, {detour:0} further than the shortest way to its rest at {rest:0}"
                )
                : "no physics tick saw the arm",
            F($"{ArmPoseJudge.MaxRollDetour:0} deg over the shortest way"),
            fails
        );
    }

    /// <summary>Where the drawn <paramref name="left"/> hand closes on its controller's grip.</summary>
    static Vector3 DrawnFist(Character c, AvatarPoseDriver driver, bool left)
    {
        var rig = driver.HandRigOf(left);
        if (rig == null || !DrawnArm(c, left, out _, out _, out var hand))
            return Vector3.zero;
        rig.ControllerToBone(out var lp, out var lr);
        var tip = DrawnHands.DrawnBone(hand.transform);
        return tip.position - tip.rotation * (Quaternion.Inverse(lr) * lp) * DrawnHands.Factor;
    }
}
