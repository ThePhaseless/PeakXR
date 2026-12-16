using System.Collections.Generic;
using PeakXR.Core;
using UnityEngine;
using UnityEngine.Animations.Rigging;

namespace PeakXR.Avatar;

/// <summary>
/// Apply side of the driver. Runs from Harmony postfixes on the character's own animation pass
/// (see <see cref="AvatarPatches"/>), so it works the same for the local VR player and for remote
/// characters fed by the network. Nothing here assumes local-only components.
///
/// Spaces: the game animates a hidden copy of the skeleton and pulls the ragdoll toward it. IK targets live in
/// that animated space, which is the physical world shifted by (animated hip - physical hip); rotations are
/// shared (doc 6.3).
/// </summary>
public partial class AvatarPoseDriver
{
    /// <summary>Scout rig finger chains: thumb, index, middle, ring (absent on the scout), pinky;
    /// three joints each. The right thumb uses a different naming pattern.</summary>
    private static readonly string[][] FingerNamesLeft =
    {
        new[] { "Thumb_1_L", "Thumb_2_L", "Thumb_3_L" },
        new[] { "Index_1_L", "Index_2_L", "Index_3_L" },
        new[] { "Middle_1_L", "Middle_2_L", "Middle_3_L" },
        new[] { "Ring_1_L", "Ring_2_L", "Ring_3_L" },
        new[] { "Pinky_1_L", "Pinky_2_L", "Pinky_3_L" },
    };

    private static readonly string[][] FingerNamesRight =
    {
        new[] { "Thumb_R_1", "Thumb_R_2", "Thumb_R_3" },
        new[] { "Index_1_R", "Index_2_R", "Index_3_R" },
        new[] { "Middle_1_R", "Middle_2_R", "Middle_3_R" },
        new[] { "Ring_1_R", "Ring_2_R", "Ring_3_R" },
        new[] { "Pinky_1_R", "Pinky_2_R", "Pinky_3_R" },
    };

    private bool rigTried;
    private bool rigReady;
    private Bodypart hip;
    private Bodypart head;
    private Bodypart shoulderL;
    private Bodypart shoulderR;
    private Bodypart spine;
    private Bodypart torso;
    private Transform bodyFrame;

    /// <summary>The eyes (CustomizationRefs.EyeRenderers) in the head bone's frame, learned from the rendered pose;
    /// the lean aims this point at the tracked head.</summary>
    private Vector3 eyeInHead;
    private bool haveEyeInHead;
    private float eyeLearnedFor;

    /// <summary>Seconds the lean takes to fade in or out whenever a gate opens or closes, so the body never snaps.</summary>
    private const float LeanFadeSeconds = 0.3f;

    private float leanWeight;

    /// <summary>How much of the lean is on (eased 0..1); rig.camera samples the eyes only at 0.</summary>
    internal float LeanWeight => leanWeight;
    private Quaternion lastSwing = Quaternion.identity;

    /// <summary>How far this tick's lean moved the avatar's eyes (world metres, animated target). rig.camera only
    /// calibrates the eye height while this is small, so a lean never enters the calibration.</summary>
    internal Vector3 EyeLeanShift { get; private set; }

    /// <summary>Seconds of rendered frames <see cref="eyeInHead"/> is averaged over; the eyes are fixed on the head,
    /// so it stops reading renderer bounds after that.</summary>
    private const float EyeLearnSeconds = 3f;

    /// <summary>The prefab's elbow hint weights (0 on the scout), put back when a hand stops being tracked.</summary>
    private float hintWeightL;
    private float hintWeightR;
    private bool hintOnL;
    private bool hintOnR;

    /// <summary>The elbow swivel each arm follows (<see cref="ArmSwivel"/>), in <see cref="bodyFrame"/>'s local
    /// axes so a snap turn does not swing the elbow; zero when the hint is off.</summary>
    private System.Numerics.Vector3 swivelL;
    private System.Numerics.Vector3 swivelR;

    /// <summary>The rig capsules the arms keep out of (<see cref="BodyShapes"/>), and this tick's shapes.</summary>
    private BodyShapes bodyShapes;
    private readonly BodyShape[] shapeBuf = new BodyShape[16];
    private int shapeCount;
    private HandRig leftRig;
    private HandRig rightRig;
    private readonly ItemHoldInfo hold = new();
    private readonly ArmBlend armBlend = new();
    private ConfigurableJoint itemJoint;
    private bool itemJointLeft;

    /// <summary>The item whose vanilla two-hand weld was last checked for replacement; one try per item, and again
    /// after each HandBack.</summary>
    private Item vanillaWeldChecked;

    /// <summary>The held item and its primary side last tick, to see a handoff (the primary hand changed under the
    /// same item, HoldHands.HandOff).</summary>
    private Item handoffItem;
    private bool handoffLeft;

    /// <summary>When the last handoff began, and the item's pose then in the new primary controller's frame: the
    /// item eases from it onto the new grip over <see cref="HoldHands.EaseSeconds"/> instead of popping.</summary>
    private float handoffAt = -10f;
    private Vector3 handoffPos;
    private Quaternion handoffRot = Quaternion.identity;

    /// <summary>The handoff took the old primary's weld away: the new primary welds once the ease ends.</summary>
    private bool handoffReweld;

    /// <summary>True while this tick's held-item frame comes from the tracked hand; read by the hold torque patch.</summary>
    internal bool ItemFrameOverridden { get; private set; }

    /// <summary>Lets the local held item leave a ragdoll hand that cannot reach the controller (<see cref="WeldGate"/>).</summary>
    private readonly WeldGate weldGate = new();

    /// <summary>The held item has left its hand weld to follow the controller (self-test).</summary>
    internal bool HeldReleased => weldGate.Released;
    private Item followItem;
    private Vector3 lastTarget;
    private bool haveLastTarget;

    /// <summary>Self-test only (#145): MpObserver turns it on inside its <c>hands</c> copy window, and each hand's target is
    /// kept at every stage of this tick's arm pass (<see cref="HandTraceJson"/>). Off, a tick pays one bool test.</summary>
    internal static bool TraceHands { get; set; }

    /// <summary>Per hand (left first): the bone from the controller, after the held keep, after the reach map, the
    /// shoulder lag taken off, the IK target as blended; and the arm weight.</summary>
    private readonly Vector3[] handTrace = new Vector3[10];
    private float handTraceWeight;

    private void TraceHand(
        bool left,
        Vector3 bone,
        Vector3 held,
        Vector3 reached,
        Vector3 lag,
        Vector3 target,
        float weight
    )
    {
        int o = left ? 0 : 5;
        handTrace[o] = bone;
        handTrace[o + 1] = held;
        handTrace[o + 2] = reached;
        handTrace[o + 3] = lag;
        handTrace[o + 4] = target;
        handTraceWeight = weight;
    }

    /// <summary>The last traced tick (<see cref="TraceHands"/>) as one JSON object, for MpObserver's copy sampler: the
    /// pose's hands, each stage of each hand's target, the arm weight, the pose's age and the held item's keep.</summary>
    internal string HandTraceJson()
    {
        var j = new JsonLine();
        void Put(string key, Vector3 v) => j.Vec(key, v.x, v.y, v.z);
        Put("poseL", Pose.LeftHandPosition);
        Put("poseR", Pose.RightHandPosition);
        string[] names = { "bone", "held", "reach", "lag", "target" };
        for (int i = 0; i < 5; i++)
        {
            Put(names[i] + "L", handTrace[i]);
            Put(names[i] + "R", handTrace[i + 5]);
        }
        var item = Owner != null ? Owner.data.currentItem : null;
        if (item != null)
            Put("item", item.Center());
        return j.Num("w", handTraceWeight)
            .Num("poseAge", Time.time - LastPoseTime)
            .Bool("kept", HeldBackBody != null)
            .Num("heldGap", HeldItemGap)
            .Bool("inLeft", Pose.ItemInLeftHand)
            .ToString();
    }

    /// <summary>The local held item's distance from its controller-held pose this physics tick, metres; -1 when it is
    /// not hand-carried. Read by the self-test (vr.87).</summary>
    internal float HeldItemGap { get; private set; } = -1f;

    /// <summary>Where the controller holds the item this physics tick; valid while <see cref="HeldItemGap"/> is not
    /// negative. Read by the hand-over (#119): the item itself can rest on a friend with the controller elsewhere.</summary>
    internal Vector3 HeldItemPlace { get; private set; }

    /// <summary>The free item whose colliders ignore this body's, and those colliders (local physics only).</summary>
    private Item passItem;
    private Collider[] passItemColliders;
    private Collider[] bodyColliders;
    private float freeLogAt;

    /// <summary>How much the tracked hands drive the arms now (0 while the game ragdolls the body, eased back in).
    /// Read by the self-test.</summary>
    internal float ArmWeight => armBlend.Weight;

    /// <summary>Whether tracked hands may drive <paramref name="c"/>'s arms: the game is not ragdolling the body and no
    /// worn rocket is lit or firing (<see cref="ArmBlend.Tracked"/>, #250). net.pose also stops streaming poses while
    /// this is false.</summary>
    internal static bool ArmsTracked(Character c) => BodyInControl(c, RocketRide(c));

    /// <summary><see cref="ArmBlend.Tracked"/> over <paramref name="c"/>'s down, fall and ragdoll state with the rocket
    /// term given: one reading for <see cref="ArmsTracked"/> and HandBack's seat gate, which leaves the rocket out.</summary>
    private static bool BodyInControl(Character c, bool rocket)
    {
        var d = c.data;
        return d != null
            && ArmBlend.Tracked(
                d.passedOut || d.fullyPassedOut || d.dead || d.isCarried,
                d.fallSeconds,
                d.currentRagdollControll,
                rocket
            );
    }

    /// <summary>When each character was first seen with its worn rocket lit (<c>Time.time</c>); dropped once it is not.</summary>
    private static readonly Dictionary<Character, float> RocketLitSince = new();

    /// <summary>Whether <paramref name="c"/>'s worn Rocketpack is firing, or lit for no longer than a fuse burns
    /// (CharacterMovement.cs:87-90, <see cref="ArmBlend.RocketRide"/>): its flight must start from the game's arms and
    /// hold, not from where the hands were (#250). rocketLit clears only in RPCA_Fire (CharacterBackpackHandler.cs:233),
    /// which never comes when TryRocket refuses an empty slot or a struggling body (CharacterMovement.cs:470-482), and
    /// nothing else resets it, so the lit flag alone would release the arms and net.pose for good.</summary>
    // shortcut: the lit time counts from the first call that sees rocketLit, so a friend relighting a latched fuse
    // (BackpackOnBackVisuals.cs:162-166) releases the arms only from its ignition; patch RPCA_Light if that is ever seen.
    internal static bool RocketRide(Character c)
    {
        var m = c.refs.movement;
        if (m == null)
            return false;
        float litFor = 0f;
        if (!m.rocketLit)
            RocketLitSince.Remove(c);
        else if (RocketLitSince.TryGetValue(c, out float since))
            litFor = Time.time - since;
        else
            RocketLitSince[c] = Time.time;
        return ArmBlend.RocketRide(m.rocketLit, m.rocketActive, litFor);
    }

    private Character Owner =>
        Character != null ? Character : (Character = GetComponent<Character>());

    /// <summary>The character for a log line: its GameObject name carries the owner's Steam nickname.</summary>
    private static string Who(Character c) =>
        BugReportText.PlayerLabel(c.photonView != null ? c.photonView.OwnerActorNr : 0);

    private bool EnsureRig()
    {
        if (rigTried)
            return rigReady;
        var c = Owner;
        if (c == null || c.refs?.ragdoll == null || c.refs.ragdoll.partDict.Count == 0)
            return false;
        rigTried = true;

        var parts = c.refs.ragdoll.partDict;
        if (
            !parts.TryGetValue(BodypartType.Hip, out hip)
            || !parts.TryGetValue(BodypartType.Hand_L, out var handL)
            || !parts.TryGetValue(BodypartType.Hand_R, out var handR)
        )
        {
            Plugin.Log.LogWarning(
                $"[avatar] {Who(c)}: no hip or hand bodyparts, pose driver disabled for it"
            );
            return false;
        }
        parts.TryGetValue(BodypartType.Head, out head);
        parts.TryGetValue(BodypartType.Arm_L, out shoulderL);
        parts.TryGetValue(BodypartType.Arm_R, out shoulderR);
        parts.TryGetValue(BodypartType.Torso, out torso);
        // Bend low in the back so the shoulders travel with the head; the scout's spine is Hip > Mid > Torso.
        if (!parts.TryGetValue(BodypartType.Mid, out spine))
            spine = torso;
        if (c.IsLocal)
            Plugin.Log.LogInfo(
                $"[avatar.local] {Who(c)}: {parts.Count} bodyparts, lean bends {(spine != null ? spine.partType.ToString() : "nothing")}, physics step {Time.fixedDeltaTime * 1000f:0.0} ms"
            );
        SplitForLegShift(c.refs.ragdoll.partList);
        ArmsPastBody(parts);
        foreach (var part in parts.Values)
            if (
                part != null
                && (
                    part.partType is BodypartType.Arm_L or BodypartType.Arm_R
                    || IsArmEnd(part.partType)
                )
                && part.TryGetComponent<ConfigurableJoint>(out var joint)
            )
                armJoints.Add(joint);
        bodyFrame = c.refs.rigCreator != null ? c.refs.rigCreator.transform : c.transform;
        bodyShapes = new BodyShapes(c);
        if (c.refs.ikLeft != null)
            hintWeightL = c.refs.ikLeft.data.hintWeight;
        if (c.refs.ikRight != null)
            hintWeightR = c.refs.ikRight.data.hintWeight;

        var smr = c.refs.mainRenderer;
        leftRig = new HandRig(handL.transform, true, FingerNamesLeft, smr);
        rightRig = new HandRig(handR.transform, false, FingerNamesRight, smr);
        InitTwist(parts, handL.transform, handR.transform, smr);
        if (!leftRig.HasFingers && !rightRig.HasFingers)
            Plugin.Log.LogInfo($"[avatar] {Who(c)}: no finger bones found, finger curls skipped");
        rigReady = true;
        return true;
    }

    /// <summary>
    /// A VR player's arms, theirs or their copy's, pass the rest of the scout's body instead of bumping it. A controller
    /// raised overhead puts the upper arm about 16 cm from the head's centre, inside the scout's head collider, so the
    /// ragdoll arm was shoved 12-15 degrees off its target and the hand landed 15 cm short (run 48, vr.08), though a
    /// person's head never blocks that reach. The trunk is the same: its capsules are 0.10-0.125 m thick and the arm's
    /// 0.10 m. A stance step's chest pushed a folded forearm ahead of it and kept it there (#289), and a held hand taken
    /// to close behind the back stopped in front of the chest, 0.46-0.57 m off its controller (#362: in an offline
    /// replay on the game's own follow gains the contact alone holds it there, and without it the hand is back in 0.5 s).
    /// At the feet the left upper arm rested on the thigh 0.046 m off its pose, the right one, whose thigh capsule the
    /// prefab has off, 0.025 m (vr.500, medians of 59 readings, #199).
    /// A standing player's empty hands are still moved out of the body (<see cref="Reach"/>); a held item's hand goes where
    /// its controller is, and a limp arm may sink in. A friend's copy's arms pass its body too: looking
    /// down, its 0.38 m head came to rest on its own forearms, 6 to 9 degrees short, and the chest pitched up to 4
    /// degrees past the player's (#346). Only while VR runs, or while the copy's pose is fresh
    /// (<see cref="LateUpdate"/>).
    /// </summary>
    private void ArmsPastBody(Dictionary<BodypartType, Bodypart> parts)
    {
        var arms = new List<Collider>();
        var body = new List<Collider>();
        foreach (var part in parts.Values)
        {
            if (part == null)
                continue;
            bool arm =
                part.partType is BodypartType.Arm_L or BodypartType.Arm_R
                || IsArmEnd(part.partType);
            // Its own capsule only: the limbs are nested. Disabled ones too, a warp has them off.
            foreach (var rig in part.GetComponentsInChildren<RigCreatorCollider>())
            {
                if (
                    rig.transform.parent == part.transform
                    && rig.TryGetComponent<Collider>(out var col)
                )
                    (arm ? arms : body).Add(col);
            }
        }
        foreach (var a in arms)
        foreach (var b in body)
            bodyPairs.Add((a, b));
        if (Owner.IsLocal)
            Plugin.Log.LogInfo(
                $"[avatar.local] arms pass the rest of the body while in VR: {bodyPairs.Count} collider pairs"
            );
    }

    /// <summary>The arm and body collider pairs <see cref="ArmsPastBody"/> ignores: the arms bump the body again
    /// once VR stops or the copy's pose goes stale.</summary>
    private readonly System.Collections.Generic.List<(Collider arm, Collider body)> bodyPairs =
        new();
    private bool armsPastBodyOn;

    private void SetArmsPastBody(bool ignore)
    {
        armsPastBodyOn = ignore;
        foreach (var (a, b) in bodyPairs)
        {
            if (a != null && b != null)
                Physics.IgnoreCollision(a, b, ignore);
        }
    }

    /// <summary>The shoulder, elbow and wrist joints of both arms (the first on each body: an item's weld comes after).
    /// </summary>
    private readonly List<ConfigurableJoint> armJoints = new();
    private bool armJointsFree;

    /// <summary>Leaves the arm joints their game limits, for the self-test's control (vr.502).</summary>
    internal bool KeepArmLimits;

    /// <summary>
    /// Takes the 177 degree limits off the arm joints while a tracked player's pose reaches the body, theirs or their
    /// copy's, and gives them back after.
    /// The game limits them all round (RigCreator.cs:168-192), which only shuts the last 3 degrees before a half turn.
    /// A hand drawn close to its shoulder folds the elbow flat, right at that limit, and an arm that swung past flat was
    /// held there from the far side: the joint's drive and the follow torque (Bodypart.cs:175-191) both turn it the short
    /// way, back through the limit. In a replay on PhysX's own joints 240 of 6000 arms started anywhere stayed there for
    /// good, up to 0.15 m off a target in reach, and none without the limits (#289, 0.23 m in the game).
    /// </summary>
    private void FreeArmJoints(bool free)
    {
        armJointsFree = free;
        var motion = free ? ConfigurableJointMotion.Free : ConfigurableJointMotion.Limited;
        foreach (var joint in armJoints)
            if (joint != null)
                joint.angularXMotion = joint.angularYMotion = joint.angularZMotion = motion;
    }

    /// <summary>From the pose's world frame to the animated one: the animated hip less the physical hip the pose was
    /// built on (<see cref="PoseHip"/>), or this step's when the writer gave none.</summary>
    private Vector3 AnimatedOffset() => hip.transform.position - (PoseHip ?? hip.Rig.position);

    /// <summary>How much of <see cref="ShoulderLag"/> is on: eased, since a resting shoulder still sits about 1 cm
    /// off its animated place and a release must not drop that in one tick (vr.598).</summary>
    private float shoulderLagWeight;

    /// <summary>How far the ragdoll <paramref name="shoulder"/> is off its animated place (Core
    /// <see cref="ArmReach.ShoulderLag"/>), for the local player's two-hand hold: those hands are drawn on the ragdoll
    /// hands (<see cref="DrawnHands"/>), so they show the miss, where any other hand is drawn on its controller (#289).
    /// Read after the lean, while the bones are in the animated pose.</summary>
    private Vector3 ShoulderLag(Bodypart shoulder) =>
        shoulder == null
            ? Vector3.zero
            : ArmReach
                .ShoulderLag(
                    (shoulder.transform.position - hip.transform.position).N(),
                    (shoulder.Rig.position - hip.Rig.position).N(),
                    shoulderLagWeight
                )
                .U();

    /// <summary>The parts the lean carries (under <see cref="spine"/>, minus the controller-driven elbows and hands),
    /// their masses, and their animated positions before this tick's bend.</summary>
    private Transform[] bentParts = System.Array.Empty<Transform>();
    private float[] bentMass = System.Array.Empty<float>();
    private Vector3[] bentBefore = System.Array.Empty<Vector3>();

    /// <summary>The topmost leg bones (neither the hip nor under the spine): shifting them moves the whole legs'
    /// animated pose relative to the hip.</summary>
    private Transform[] legRoots = System.Array.Empty<Transform>();

    /// <summary>The leg roots' local positions without a shift. The shift is set from these each tick rather than
    /// added: an animation that only rotates a bone never writes its position back.</summary>
    private Vector3[] legRest = System.Array.Empty<Vector3>();
    private float bodyMass;
    private float legMass;

    /// <summary>This tick's <see cref="BodyLean.LegShift"/> (world, animated pose): the next tick's lean aims past it.
    /// Traced.</summary>
    internal Vector3 LegShiftNow { get; private set; }

    private void SplitForLegShift(System.Collections.Generic.List<Bodypart> parts)
    {
        var bent = new System.Collections.Generic.List<Bodypart>();
        var legs = new System.Collections.Generic.List<Transform>();
        bodyMass = legMass = 0f;
        foreach (var part in parts)
        {
            if (part == null || part.Rig == null)
                continue;
            float mass = part.Rig.mass;
            bodyMass += mass;
            if (part == hip)
                continue;
            if (spine != null && part.transform.IsChildOf(spine.transform))
            {
                if (!IsArmEnd(part.partType))
                    bent.Add(part);
                continue;
            }
            legMass += mass;
            legs.Add(part.transform);
        }
        bentParts = new Transform[bent.Count];
        bentMass = new float[bent.Count];
        bentBefore = new Vector3[bent.Count];
        for (int i = 0; i < bent.Count; i++)
        {
            bentParts[i] = bent[i].transform;
            bentMass[i] = bent[i].Rig.mass;
        }
        legRoots = legs.FindAll(t => !legs.Exists(o => o != t && t.IsChildOf(o))).ToArray();
        legRest = System.Array.ConvertAll(legRoots, t => t.localPosition);
    }

    /// <summary>Puts the leg roots at their rest offset plus <paramref name="shift"/> (world).</summary>
    private void ShiftLegs(Vector3 shift)
    {
        // Unshifted and staying so: leave the animator's leg roots alone rather than write the init capture.
        if (shift == Vector3.zero && LegShiftNow == Vector3.zero)
            return;
        LegShiftNow = shift;
        for (int i = 0; i < legRoots.Length; i++)
        {
            var leg = legRoots[i];
            leg.localPosition =
                legRest[i]
                + (leg.parent != null ? leg.parent.InverseTransformVector(shift) : shift);
        }
    }

    private readonly BodyHold bodyHold = new();

    /// <summary>The lean's <see cref="BodyHold"/> is holding the body this tick. Traced.</summary>
    internal bool BodyHeld => bodyHold.Holding;

    /// <summary><see cref="BodyHold.GaveUp"/>: something pushed the held body past its <see cref="BodyHold.MaxOffset"/>
    /// this lean, so its travel is not PeakXR's own (<see cref="OwnMotion"/>).</summary>
    internal bool BodyGaveUp => bodyHold.GaveUp;

    /// <summary><see cref="BodyHold.MaxOffset"/>: vr.319 narrows it for its swing.</summary>
    internal float BodyHoldMaxOffset
    {
        get => bodyHold.MaxOffset;
        set => bodyHold.MaxOffset = value;
    }

    /// <summary><see cref="BodyHold.Why"/>: why the hold is off this tick, null while it holds. vr.319 reads it.</summary>
    internal string BodyHoldWhy => bodyHold.Why;

    /// <summary><see cref="BodyHold.Spent"/>: read by vr.45c's lean over a held twist.</summary>
    internal float BodyHoldSpent => bodyHold.Spent;

    /// <summary>The game snapped this body's pose onto its animation (<c>AvatarPatches.PivotKeepsPose</c>): the hold
    /// takes it as a teleport (<see cref="BodyHold.Snapped"/>, #299).</summary>
    internal void PoseSnapped()
    {
        bodyHold.Snapped();
        PoseSnappedAt = Time.time;
    }

    /// <summary><c>Time.time</c> the game last put the pose on its animation, or a weld the hand onto its grip: the arms
    /// jumped, the trunk did not.</summary>
    internal float PoseSnappedAt { get; private set; } = float.NegativeInfinity;

    /// <summary>The animator's water blend (<c>CharacterAnimations.AN_INWATER</c>, CharacterAnimations.cs:111).</summary>
    private static readonly int InWaterParam = Animator.StringToHash("InWater");

    /// <summary>This tick's closed <see cref="HoldGate"/>, or null. Traced.</summary>
    private string holdGateWhy;
    private float lastLeanDegrees;
    private float lastHoldYaw;
    private float peakLookRate;

    /// <summary>The pivot's landed pieces (<see cref="AvatarPatches.BodyFacing.Landed"/>) at the last hold step.</summary>
    private System.Numerics.Vector2 holdLanded;
    private bool haveHoldLanded;

    /// <summary>The mass centre and its velocity as <see cref="HoldBody"/> last read them, for the trace, which runs
    /// before the hold in a step: its hold fields are the step before's.</summary>
    private Vector3 holdCentre;
    private Vector3 holdVelocity;

    /// <summary>What the still world pushed the body with through its arms in the last physics step (m/s^2, level), for the
    /// hold and the trace.</summary>
    internal Vector3 ArmsPush { get; private set; }

    /// <summary>The body heading's smoothed rate (deg/s) as <see cref="HoldBody"/> reads it (<see cref="BodyLean.SwingRate"/>):
    /// a body turning past <see cref="BodyHold.SwingSpeed"/> arms the hold.</summary>
    internal float SwingRate { get; private set; }

    /// <summary>A tick the hold doesn't read still counts the heading: the next it reads would take the whole gap (from 0
    /// on the first, at any heading) for one step's turn and arm the hold under a still head.</summary>
    private void SeedHoldLook()
    {
        lastHoldYaw = Rig.RigDriver.BodyHeading(Owner, lastHoldYaw);
        SwingRate = 0f;
    }

    /// <summary>What the game says about <paramref name="c"/>'s body this tick, for <see cref="HoldGate"/> (the lean's
    /// body hold here, rig.camera's view hold and view height, <see cref="AvatarPatches.BodyFacing"/>'s turn): one
    /// grounded test for all of them, with <see cref="HoldGate.GroundGrace"/> over a one-step drop (#169 F8).</summary>
    internal static HoldInputs GateInputs(Character c)
    {
        var d = c.data;
        var movement = c.refs.movement;
        var animator = c.refs.animator;
        return new HoldInputs
        {
            Grounded = d.isGrounded,
            SinceGrounded = d.sinceGrounded,
            Upright = Rig.RigDriver.Upright(c),
            MoveInput = c.input == null || c.input.movementInput.sqrMagnitude >= 1e-4f,
            Carried = d.isCarried || d.carrier != null || d.carrierCondor != null,
            // The animator keeps the blend WaterZone wrote; data.inWater is back at 1 once
            // CharacterAnimations fed it (CharacterAnimations.cs:283-284).
            WaterBlend = animator != null ? animator.GetFloat(InWaterParam) : d.inWater,
            Warping = c.warping,
            SinceFallSlide = d.sinceFallSlide,
            SinceBounce = Time.time - d.lastBouncedTime,
            SlopeDeg = Vector3.Angle(d.groundNormal, Vector3.up),
            MaxSlopeDeg =
                movement != null && AvatarPatches.MaxAngle != null
                    ? AvatarPatches.MaxAngle(movement)
                    : 50f,
            Outside = Locomotion.LocomotionInput.OutsideNow,
            Shove = Locomotion.LocomotionInput.ShoveNow,
        };
    }

    /// <summary>
    /// Local player only (a remote body follows the network): while the lean bends the avatar, or the body's heading
    /// turns past <see cref="BodyHold.SwingSpeed"/> (a body turn or a snap), on free ground (<see cref="HoldGate"/>),
    /// <see cref="BodyHold"/> pulls the ragdoll's mass centre back to where the lean or turn started, with the same
    /// acceleration on every part (<c>Bodypart.AddForce</c>, Bodypart.cs:262, applied in the movement loop,
    /// Bodypart.cs:286), so the pose is untouched. Once per <c>Time.fixedTime</c>: the <c>ConfigureIK</c> postfix also
    /// runs inside <c>CharacterItems.Equip</c>'s manual <c>CharacterRagdoll.FixedUpdate</c> (CharacterItems.cs:606, :619;
    /// CharacterRagdoll.cs:170), which would step the spring twice in one tick. The anchor moves by the pivot pieces that
    /// landed since the last step (<see cref="BodyHold.Shift"/>), so the hold pulls none back.
    /// </summary>
    private void HoldBody()
    {
        if (!bodyHold.TryStep(Time.fixedTime))
            return;
        StanceCounters.CountHoldStep(Time.fixedTime);
        var landed = AvatarPatches.BodyFacing.Landed;
        if (haveHoldLanded)
            bodyHold.Shift(landed - holdLanded);
        holdLanded = landed;
        haveHoldLanded = true;
        var c = Owner;
        var parts = c.refs.ragdoll.partList;
        holdGateWhy = HoldGate.Why(GateInputs(c));
        bool free = holdGateWhy == null;
        var sum = Vector3.zero;
        var momentum = Vector3.zero;
        float mass = 0f;
        for (int i = 0; i < parts.Count; i++)
        {
            var body = parts[i] != null ? parts[i].Rig : null;
            if (body == null)
                continue;
            sum += body.worldCenterOfMass * body.mass;
            momentum += body.linearVelocity * body.mass;
            mass += body.mass;
        }
        if (mass <= 0f)
        {
            // The push did not act this step, so the next jolt must not subtract it.
            bodyHold.Skip();
            return;
        }
        var centre = sum / mass;
        var velocity = momentum / mass;
        holdCentre = centre;
        holdVelocity = velocity;
        float dt = Time.fixedDeltaTime;
        float bendRate = dt > 0f ? (LeanDegrees - lastLeanDegrees) / dt : 0f;
        lastLeanDegrees = LeanDegrees;
        float yaw = Rig.RigDriver.BodyHeading(c, lastHoldYaw);
        float step = Mathf.DeltaAngle(lastHoldYaw, yaw);
        lastHoldYaw = yaw;
        // A snap arms the hold on its own step, though it leaves no swing for the eye to trail.
        bool snap = BodyLean.IsSnap(step, SwingRate);
        SwingRate = BodyLean.SwingRate(SwingRate, step, dt);
        ArmsPush = dt > 0f ? AvatarPatches.ArmGround.Push / (mass * dt) : Vector3.zero;
        float lookRate = snap && dt > 0f ? step / dt : SwingRate;
        peakLookRate = Mathf.Max(peakLookRate, Mathf.Abs(lookRate));
        var a = bodyHold.Update(
            new System.Numerics.Vector2(centre.x, centre.z),
            new System.Numerics.Vector2(velocity.x, velocity.z),
            LeanDegrees >= 1f,
            free,
            dt,
            bendRate,
            lookRate,
            twistOnly: BodyLean.StandsBent(
                new System.Numerics.Vector2(headOffBody.x, headOffBody.z),
                twistBack != Vector3.zero
            ),
            arms: new System.Numerics.Vector2(ArmsPush.x, ArmsPush.z),
            walking: holdGateWhy == HoldGate.MoveInputReason,
            crouchRate: CrouchRate(c, dt),
            handSpeed: Mathf.Max(
                PeakXR.VR.VRInput.Left.Tracked ? PeakXR.VR.VRInput.Left.Velocity.magnitude : 0f,
                PeakXR.VR.VRInput.Right.Tracked ? PeakXR.VR.VRInput.Right.Velocity.magnitude : 0f
            )
        );
        // The hold away after a shut gate, the arms' wall push alone is answered (#378).
        if (a == System.Numerics.Vector2.Zero && PeakXR.VR.VRSession.Active)
            a = HoldGate.ArmsCounter(
                holdGateWhy,
                bodyHold.Why,
                new System.Numerics.Vector2(ArmsPush.x, ArmsPush.z)
            );
        if (a == System.Numerics.Vector2.Zero)
            return;
        var accel = new Vector3(a.X, 0f, a.Y);
        for (int i = 0; i < parts.Count; i++)
            if (parts[i] != null)
                parts[i].AddForce(accel, ForceMode.Acceleration);
    }

    private float lastHeadTarget = float.NaN;
    private float lastHeadTargetAt = float.NegativeInfinity;

    /// <summary>How fast the game's standing head height moves this physics step (m/s, CharacterData.targetHeadHeight,
    /// CharacterRagdoll.cs:218): a crouch or a stand-up under way (<see cref="BodyHold.CrouchSpeed"/>).</summary>
    private float CrouchRate(Character c, float dt)
    {
        float target = c.data.targetHeadHeight;
        float rate =
            dt > 0f && Time.fixedTime - lastHeadTargetAt < 1.5f * dt
                ? (target - lastHeadTarget) / dt
                : float.NaN;
        // After steps the hold skipped, the change is no one step's: no reading, and the hold's average starts again.
        lastHeadTarget = target;
        lastHeadTargetAt = Time.fixedTime;
        return rate;
    }

    private static bool IsArmEnd(BodypartType t) =>
        t
            is BodypartType.Elbow_L
                or BodypartType.Elbow_R
                or BodypartType.Hand_L
                or BodypartType.Hand_R;

    private void LateUpdate()
    {
        var c = Owner;
        HoldOwnIdle();
        bool vr = c != null && c.IsLocal ? PeakXR.VR.VRSession.Active : HasFreshPose;
        // Once a warp has the colliders back on: pairs set on disabled ones are dropped (see EquipSettled).
        if (
            bodyPairs.Count > 0
            && armsPastBodyOn != vr
            && bodyPairs.Exists(static p => p.body != null && p.body.enabled)
        )
            SetArmsPastBody(vr);
        if (armJoints.Count > 0 && armJointsFree != (HasFreshPose && !KeepArmLimits))
            FreeArmJoints(!armJointsFree);
        if (HasFreshPose && c != null)
            armBlend.Update(ArmsTracked(c), Time.deltaTime);
        else
            armBlend.Reset();
        LearnEyes(c);
        HoldCullBoxes(c);
        DrawFriendArms(c);
        // Animation only runs in FixedUpdate; refresh fingers every rendered frame so curls stay smooth at 90 Hz+.
        if (rigReady && HasFreshPose)
            ApplyFingers();
        else if (rigReady)
            RestoreFingers();
        if (
            (hintOnL || hintOnR)
            && (
                !HasFreshPose
                || ArmsSuspended
                || !AvatarConfig.Instance.ArmIK
                || armBlend.Weight <= 0f
            )
        )
        {
            SetHint(true, false, default, Quaternion.identity, 0f);
            SetHint(false, false, default, Quaternion.identity, 0f);
        }
    }

    /// <summary>Whether <see cref="AvatarPatches.LevelLook"/> zeroed this character's <c>Look Y</c> in the last
    /// <c>CharacterAnimations.Update</c>: its animated head is then level on the look.</summary>
    internal bool LookLevelled { get; set; }

    /// <summary>The time this run of <see cref="OnConfigureIK"/> eases its rates over: the physics step, or 0 for a
    /// second run in the same step.</summary>
    private float tickDt;
    private double tickAt = double.NaN;

    /// <summary>Whether <see cref="OnConfigureIK"/> can give a levelled look its pitch back through the head bone; a
    /// copy whose rig never builds must keep the game's <c>Look Y</c>.</summary>
    internal bool HeadReady => rigReady && head != null;

    /// <summary>After <c>CharacterAnimations.ConfigureIK</c>: bones are in the animated pose and IK targets were
    /// just written by vanilla. Blend the hand targets toward the tracked hands by <see cref="ArmWeight"/>, add head
    /// look, curl fingers.</summary>
    internal void OnConfigureIK()
    {
        PickArrivedItem();
        // CharacterItems.Equip runs CharacterRagdoll.FixedUpdate by hand, twice on the grab's tick and once on each of
        // the next two (CharacterItems.cs:606, :619): only a tick's first run moves what eases over time, or a grab
        // behind the back took 0.087 m of its shift and deflection in one tick (#199).
        tickDt = Time.fixedTimeAsDouble != tickAt ? Time.fixedDeltaTime : 0f;
        tickAt = Time.fixedTimeAsDouble;
        // Stepped with the arms off too, so a hold that ended meanwhile leaves none of it for their return.
        shoulderLagWeight = Mathf.MoveTowards(
            shoulderLagWeight,
            Owner.IsLocal && Pose.TwoHandHold ? 1f : 0f,
            tickDt / HoldHands.EaseSeconds
        );
        ClearReach();
        if (!HasFreshPose)
        {
            // Vanilla animation takes the whole body back (the arms snap back too), so the lean ends with it.
            EyeLeanShift = Vector3.zero;
            UnleanedEye = null;
            Bend = default;
            ShiftLegs(Vector3.zero);
            leanWeight = 0f;
            torsoTwist = 0f;
            twistBack = twistSwing = TwistSwingLeft = Vector3.zero;
            LeanGate = "stale pose";
            SteadyRoll(true, false);
            SteadyRoll(false, false);
            SpreadTwist(true, false);
            SpreadTwist(false, false);
            FadeUnreached();
            SeedHoldLook();
            if (rigReady)
                RestoreFingers();
            // The push did not act this step, so the next jolt must not subtract it.
            if (bodyHold.TryStep(Time.fixedTime))
                bodyHold.Skip();
            return;
        }
        if (!EnsureRig())
        {
            FadeUnreached();
            SeedHoldLook();
            // The push did not act this step, so the next jolt must not subtract it.
            if (bodyHold.TryStep(Time.fixedTime))
                bodyHold.Skip();
            return;
        }
        var refs = Owner.refs;
        var cfg = AvatarConfig.Instance;

        float w = armBlend.Weight;
        var tipL = TipRotation(refs.ikLeft);
        var tipR = TipRotation(refs.ikRight);
        // Before the lean: the scout's own eye-to-shoulder depth, not the bend's; not while the arms are off (an
        // emote's bow would linger in the low-pass).
        if (cfg.ArmIK && !ArmsSuspended && w > 0f)
            MeasureEyeDepth();
        ApplyTorsoTwist();
        bool leaned = ApplyLean(w);
        if (Owner.IsLocal)
            HoldBody();
        MirrorItemTargets();
        if (
            cfg.ArmIK
            && !ArmsSuspended
            && w > 0f
            && refs.IKHandTargetLeft != null
            && refs.IKHandTargetRight != null
        )
        {
            // Walked under the player's head the body moves alone: the view, and the hands with it, stay where they are. So
            // these are put off the hip as it is now. The hip the pose was built on is 1-2 ticks old, which is right for
            // hands that ride along and took these 0.03 m with the body (#289).
            var offset =
                Owner.IsLocal && Rig.RigDriver.StanceWalking
                    ? hip.transform.position - hip.Rig.position
                    : AnimatedOffset();
            var pose = Pose;
            // After the lean: the shapes stand where the shoulders the arms reach from are.
            shapeCount = bodyShapes.Collect(
                shapeBuf,
                haveEyeInHead && head != null ? head.transform.TransformPoint(eyeInHead) : null
            );
            Vector3 lagL = ShoulderLag(shoulderL),
                lagR = ShoulderLag(shoulderR);
            if (pose.HasLeftHand)
            {
                leftRig.BoneFromController(
                    pose.LeftHandPosition,
                    pose.LeftHandRotation,
                    out var p,
                    out var r
                );
                var bone = p;
                TwoHandGrip(true, ref p, ref r);
                p = HeldBackReach(true, p);
                var reached = Reach(true, refs.ikLeft, p + offset);
                BlendTarget(refs.IKHandTargetLeft, reached - lagL, r, w);
                if (TraceHands)
                    TraceHand(true, bone, p, reached, lagL, refs.IKHandTargetLeft.position, w);
            }
            SetHint(
                true,
                pose.HasLeftHand,
                refs.IKHandTargetLeft.position,
                pose.LeftHandRotation,
                w
            );
            if (pose.HasRightHand)
            {
                rightRig.BoneFromController(
                    pose.RightHandPosition,
                    pose.RightHandRotation,
                    out var p,
                    out var r
                );
                var bone = p;
                TwoHandGrip(false, ref p, ref r);
                p = HeldBackReach(false, p);
                var reached = Reach(false, refs.ikRight, p + offset);
                BlendTarget(refs.IKHandTargetRight, reached - lagR, r, w);
                if (TraceHands)
                    TraceHand(false, bone, p, reached, lagR, refs.IKHandTargetRight.position, w);
            }
            SetHint(
                false,
                pose.HasRightHand,
                refs.IKHandTargetRight.position,
                pose.RightHandRotation,
                w
            );
            // The IK solved this tick's arms on the unleaned shoulders; reach again from where the lean put them.
            if (leaned && pose.HasLeftHand)
                ReachAfterLean(refs.ikLeft, refs.IKHandTargetLeft, tipL, w);
            if (leaned && pose.HasRightHand)
                ReachAfterLean(refs.ikRight, refs.IKHandTargetRight, tipR, w);
            SteadyRoll(true, pose.HasLeftHand);
            SteadyRoll(false, pose.HasRightHand);
            SpreadTwist(true, pose.HasLeftHand);
            SpreadTwist(false, pose.HasRightHand);
            // The game also pulls the elbow and the hand to their solved places (Bodypart.FollowRotation_Position), now
            // the lag short of the real arm's: moved back before SaveAnimationData reads them. ResetTransform puts the
            // bones back after it (CharacterRagdoll.cs:166-181).
            if (pose.HasLeftHand && forearmL != null)
                forearmL.position += lagL * w;
            if (pose.HasRightHand && forearmR != null)
                forearmR.position += lagR * w;
        }
        else
        {
            SteadyRoll(true, false);
            SteadyRoll(false, false);
            SpreadTwist(true, false);
            SpreadTwist(false, false);
        }
        FadeUnreached();

        if (cfg.HeadLook && head != null && Pose.HasHead)
        {
            if (Owner.IsLocal)
            {
                // The local head is hidden from the eyes, so it takes only what the body's own heading (BodyFacing) leaves
                // out, for the mirror, the photobooth, shadows and the game's head-forward readers
                // (MushroomZombie.cs:516, AntiSphere.cs:199). Within the eye sample's band nothing moves the eye model.
                float neck = BodyTurn.HeadOnNeck(
                    AvatarPatches.BodyFacing.Heading,
                    Rig.RigDriver.LookHeading(Owner, AvatarPatches.BodyFacing.Heading)
                );
                if (neck != 0f)
                    head.transform.rotation =
                        Quaternion.AngleAxis(neck, Vector3.up) * head.transform.rotation;
            }
            else
            {
                // A copy LevelLook kept level has a level animated head, so it takes the pose's whole pitch (#169 F5);
                // one that is not upright bows with the game and takes only what the synced pitch leaves.
                var look = Owner.data.lookValues;
                float pitch = LookLevelled ? 0f : look.y;
                var delta = GripMath.HeadDelta(Pose.HeadRotation.N(), look.x, pitch, 70f).U();
                head.transform.rotation = delta * head.transform.rotation;
            }
        }

        ApplyFingers();
    }

    /// <summary>
    /// Bends the animated spine (<see cref="spine"/>, about its own joint) so the avatar's eyes swing toward the
    /// tracked head within <see cref="BodyLean"/>'s limits; the head keeps its world rotation (the neck takes it).
    /// Runs in the animated pose before <c>SaveAnimationData</c> (CharacterRagdoll.cs:170-174), so the ragdoll is
    /// driven into the lean like any animation, for remote characters as well. Every gate fades the lean over
    /// <see cref="LeanFadeSeconds"/> (the last swing is held while it fades): climbing, a piton or rope hang
    /// (<c>currentClimbHandle</c>, set by <c>StartHang</c>), gliding, a full-body emote, the setting, the head below
    /// the pivot, for the local player an uncalibrated eye (rig.camera samples the unleaned eyes first), and for a copy
    /// its synced move input ("walking"; the local lean fades through rig.camera's walk fade instead).
    /// <para>A copy whose player sends its bend (<see cref="AvatarPose.Bend"/>) judges none of that: it bends as the player's
    /// avatar does, over its own facing. Judged here from the sent head, the copy missed the twist's lean (12 degrees in a
    /// held turn) and bent up to 18 degrees for another idle's eyes (#346). Only this viewer's own setting still closes it.</para>
    /// </summary>
    private bool ApplyLean(float w)
    {
        // The last step's leg shift (world), turned with the heading since: this step stands the pose on the new one
        // (CharacterRagdoll.RotateCharacter, CharacterRagdoll.cs:201-205), as BodyLean.StepEye turns the eye.
        var legShiftBefore =
            Quaternion.AngleAxis(
                Mathf.DeltaAngle(UnleanedYaw, Rig.RigDriver.BodyHeading(Owner, UnleanedYaw)),
                Vector3.up
            ) * LegShiftNow;
        EyeLeanShift = Vector3.zero;
        LeanDegrees = 0f;
        Bend = default;
        LeanAimGap = 0f;
        LeanShoulderShift = Vector3.zero;
        // Until the bend below takes some of it: a closed lean leaves the whole swing.
        TwistSwingLeft = twistSwing;
        ShiftLegs(Vector3.zero);
        UnleanedEye = null;
        headOffBody = Vector3.zero;
        var sent = Owner.IsLocal ? null : Pose.Bend;
        if (spine == null || torso == null || head == null || (!haveEyeInHead && sent == null))
        {
            LeanGate =
                head == null || torso == null ? "no head or torso bodypart" : "eyes not learned";
            TraceLean(Vector3.zero, Vector3.zero);
            return false;
        }
        var c = Owner;
        // The chest's forward: the hips' frame turned by the twist the spine just took (T for the local VR body).
        var forward = Quaternion.AngleAxis(torsoTwist, Vector3.up) * bodyFrame.forward;
        forward.y = 0f;
        var eye = head.transform.TransformPoint(eyeInHead);
        UnleanedEye = eye - hip.transform.position;
        UnleanedYaw = Rig.RigDriver.BodyHeading(c, 0f);
        // The player's own lean is what rig.camera owes, over this step's eye. Taken back out of the pose's head, which
        // stands on the eye of the step before the frame, it also carried how far the gait had moved the eye since: the
        // bend flipped between 0 and 12 degrees through every stick walk, here and on the friends' copies (#380). With
        // the view off the body rig.camera owes nothing and avatar.local holds the pose where it was.
        var target =
            c.IsLocal && Rig.RigDriver.ViewOnBody
                ? eye + Rig.RigDriver.LeanOffset + Vector3.up * Rig.RigDriver.LeanRise
                : Pose.HeadPosition + AnimatedOffset();
        headOffBody = target - eye;
        // Back by the twist's swing of the neck point, so a chest turned over still hips keeps under the view, as far
        // as the whole bend stays within BodyLean.TwistTiltMost.
        // The bend covers the leg shift too, so the cap counts it.
        var stance = new System.Numerics.Vector2(
            headOffBody.x + legShiftBefore.x,
            headOffBody.z + legShiftBefore.z
        );
        float tiltReach = BodyLean.TwistTiltReach(
            (head.transform.position - spine.transform.position).magnitude
        );
        var back = BodyLean.TwistWithin(
            stance,
            new System.Numerics.Vector2(twistBack.x, twistBack.z),
            tiltReach
        );
        var twistKept = new Vector3(back.X, 0f, back.Y);
        TwistStance = stance.Length();
        TwistReach = tiltReach;
        TwistKeptLength = twistKept.magnitude;
        target += twistKept;
        // A still head bends nothing (BodyLean.WantDeadband), or the hip's own sway feeds back (MP run 9); the aim goes
        // past the hip that the last tick's leg shift took back (#293).
        var aim = BodyLean.Aim((target - eye).N(), legShiftBefore.N(), Vector3.up.N());
        LeanGate =
            sent == null ? ClosedGate(c, w, forward)
            : AvatarConfig.Instance.BodyLean ? null
            : "setting off";
        bool allowed = false;
        if (sent is { } own)
        {
            // Already eased by the sender, so no fade of its own.
            lastSwing = BodyLean.FromBend(own, forward.N()).U();
            allowed = LeanGate == null;
            leanWeight = allowed ? 1f : 0f;
        }
        else if (
            LeanGate == null
            // Solved for the head joint: the head keeps its world rotation below, so the eyes move only as it does.
            && BodyLean.TrySwingHeld(
                spine.transform.position.N(),
                head.transform.position.N(),
                eye.N(),
                eye.N() + aim,
                forward.normalized.N(),
                Vector3.up.N(),
                out var swing
            )
        )
        {
            lastSwing = swing.U();
            allowed = true;
            // Unclamped, the head joint (and so the eyes) moves level onto the aim; a bend limit leaves a gap (vr.45-reach).
            var reach = head.transform.position - spine.transform.position;
            var aimGap = aim.U() - (lastSwing * reach - reach);
            aimGap.y = 0f;
            LeanAimGap = aimGap.magnitude;
        }
        else
            LeanGate ??= "eye or head not above the spine";
        leanWeight = Mathf.MoveTowards(leanWeight, allowed ? 1f : 0f, tickDt / LeanFadeSeconds);
        float amount = leanWeight * w;
        LeanAmount = amount;
        if (amount <= 0f)
        {
            TraceLean(target - eye, forward);
            return false;
        }
        var q = Quaternion.Slerp(Quaternion.identity, lastSwing, amount);
        var headRot = head.transform.rotation;
        var shoulders = ShoulderMid();
        for (int i = 0; i < bentParts.Length; i++)
            bentBefore[i] = bentParts[i].position;
        spine.transform.rotation = q * spine.transform.rotation;
        head.transform.rotation = headRot;
        // Keep the mass centre over the planted feet (BodyLean.LegShift): the hip goes back instead of the whole
        // body creeping toward the lean and back on standing up.
        var moment = Vector3.zero;
        for (int i = 0; i < bentParts.Length; i++)
            moment += bentMass[i] * (bentParts[i].position - bentBefore[i]);
        ShiftLegs(BodyLean.LegShift(moment.N(), bodyMass, legMass).U());
        EyeLeanShift = head.transform.TransformPoint(eyeInHead) - eye;
        // The lean lands what it kept whole, at its weight.
        TwistSwingLeft = twistSwing + twistKept * amount;
        LeanShoulderShift = ShoulderMid() - shoulders;
        LeanDegrees = Quaternion.Angle(Quaternion.identity, q);
        Bend = BodyLean.ToBend(q.N(), forward.N());
        TraceLean(target - eye, forward);
        return true;
    }

    /// <summary>The first lean gate that is closed, or null when all are open (logged and read by vr.45).</summary>
    private string ClosedGate(Character c, float w, Vector3 forward)
    {
        if (!AvatarConfig.Instance.BodyLean)
            return "setting off";
        if (!Pose.HasHead)
            return "no head pose";
        if (ArmsSuspended)
            return "arms suspended";
        if (w <= 0f)
            return "arms not tracked";
        if (forward.sqrMagnitude <= 1e-4f)
            return "no body forward";
        if (!Rig.RigDriver.Upright(c))
            return "not upright";
        if (c.IsLocal && !Rig.RigDriver.EyeCalibrated)
            return "eyes not calibrated";
        // A walker is upright, not bent (vr.395: the head trailing the physics step read as a 0.12 m lean, 10.6
        // degrees). The local target already fades through rig.camera's walk fade (RigDriver.LeanOffset); a copy closes on
        // its synced move input (CharacterSyncer.cs:38, :106), a guard for senders that predate the fade.
        if (!c.IsLocal && c.input != null && c.input.movementInput.sqrMagnitude >= 1e-4f)
            return "walking";
        return null;
    }

    private Vector3 ShoulderMid() =>
        shoulderL != null && shoulderR != null
            ? (shoulderL.transform.position + shoulderR.transform.position) * 0.5f
            : torso.transform.position;

    /// <summary>Why the lean is off this tick, or null while it may run. Read by the self-test.</summary>
    internal string LeanGate { get; private set; } = "not run";

    /// <summary>The twist's lean this tick (vr.45c, #318): the stance's own want with the leg shift (level m), the cap
    /// the whole bend stays within (<see cref="BodyLean.TwistTiltReach"/>), and how much of the twist's lean
    /// (<see cref="TwistLean"/>) that left room for (<see cref="BodyLean.TwistWithin"/>). Read by the self-test.</summary>
    internal float TwistStance { get; private set; }

    internal float TwistReach { get; private set; }
    internal float TwistKeptLength { get; private set; }

    /// <summary>The share of the bend this tick lands (the lean's fade times its weight; 0 with a gate shut).</summary>
    internal float LeanAmount { get; private set; }

    /// <summary>Degrees of spine bend applied this tick (weighted), and how far it moved the animated shoulders
    /// (world metres). Read by the self-test, which compares them with what the ragdoll does.</summary>
    internal float LeanDegrees { get; private set; }

    /// <summary>The bend applied this tick over the chest's facing (<see cref="BodyLean.ToBend"/>), zero while upright. net.pose
    /// sends the local one, so friends' copies bend the same way.</summary>
    internal System.Numerics.Vector2 Bend { get; private set; }

    /// <summary>How far (level world metres) this tick's full swing stopped short of its aim: 0 within the bend
    /// limits, the stopped part where the elliptic cone or the reach held it. Read by the self-test (vr.45-reach),
    /// which takes a limit's share off a side or back lean.</summary>
    internal float LeanAimGap { get; private set; }

    internal Vector3 LeanShoulderShift { get; private set; }

    /// <summary>This tick's animated eyes before the bend, relative to the animated hip: where the lean starts from.
    /// avatar.local carries it onto the rendered frame's hip (<see cref="BodyLean.StepEye"/>) and sends the head as that
    /// eye plus what the lean bends for, so a head over the body is upright.</summary>
    internal Vector3? UnleanedEye { get; private set; }

    /// <summary>The body's heading (degrees) on the step that read <see cref="UnleanedEye"/>.</summary>
    internal float UnleanedYaw { get; private set; }

    private float nextLeanTrace;

    /// <summary>Lean trace, avatar side (local player only): the gate, the eased weight, what the head asks of the
    /// animated eye (forward, right), the bend applied and how far it moved the animated eye and shoulders, and the
    /// physical torso and shoulders against the physical hip. Proves whether the bend is made and whether the
    /// ragdoll follows it. The tail (physics time, queued pieces, L, the lean offset, the bend P would have asked, the
    /// held item's gap and the feet's height) shows per step through a snap whether the bend follows the lean offset
    /// alone, and tells a foot lift from the bend snapping back apart from one from the item's weld. The last fields
    /// (the mass centre with a welded item, which the rigid turn keeps, the parts-only centre the hold holds, and the
    /// pivot's cumulative applied pieces, turn shift and landed sum, all world level) read against lean-view's drawn
    /// root locate where the root drifts from the centre through a turn.</summary>
    private void TraceLean(Vector3 want, Vector3 forward)
    {
        var c = Owner;
        if (!c.IsLocal || hip == null || !Rig.RigDriver.LeanTraceDue(ref nextLeanTrace))
            return;
        var f = forward.sqrMagnitude > 1e-4f ? forward.normalized : Vector3.forward;
        var r = new Vector3(f.z, 0f, -f.x);
        var hipPos = hip.Rig.position;
        var torsoPhys = torso != null ? torso.Rig.position - hipPos : Vector3.zero;
        var shoulderPhys =
            shoulderL != null && shoulderR != null
                ? (shoulderL.Rig.position + shoulderR.Rig.position) * 0.5f - hipPos
                : torsoPhys;
        // L: the pivot's applied pieces the drawn body has not shown yet; old-want: what the bend would ask if the sent
        // head still carried P. Read here only, so nothing runs unless tracing.
        var drawnLag = AvatarPatches.BodyFacing.Applied - Rig.RigDriver.PivotDrawn;
        var leanOffset = Rig.RigDriver.LeanOffset;
        var oldWant = want + Rig.RigDriver.PivotOwed;
        var parts = c.refs.ragdoll != null ? c.refs.ragdoll.partDict : null;
        float footLY =
            parts != null && parts.TryGetValue(BodypartType.Foot_L, out var footL) && footL != null
                ? footL.Rig.position.y
                : float.NaN;
        float footRY =
            parts != null && parts.TryGetValue(BodypartType.Foot_R, out var footR) && footR != null
                ? footR.Rig.position.y
                : float.NaN;
        // Mass centres as HoldBody sums them. RigDriver.ViewRoot is not read here: its cache is keyed on the frame,
        // so a physics-step call would hand that frame's later readers a stale pose.
        var centreSum = Vector3.zero;
        float centreMass = 0f;
        var partList = c.refs.ragdoll != null ? c.refs.ragdoll.partList : null;
        for (int i = 0; partList != null && i < partList.Count; i++)
        {
            var body = partList[i] != null ? partList[i].Rig : null;
            if (body == null)
                continue;
            centreSum += body.worldCenterOfMass * body.mass;
            centreMass += body.mass;
        }
        var partsCentre = centreMass > 0f ? centreSum / centreMass : Vector3.zero;
        var welded = Rig.RigDriver.WeldedItem(c);
        if (welded != null)
        {
            centreSum += welded.worldCenterOfMass * welded.mass;
            centreMass += welded.mass;
        }
        var allCentre = centreMass > 0f ? centreSum / centreMass : Vector3.zero;
        var applied = AvatarPatches.BodyFacing.Applied;
        var turnShift = AvatarPatches.Pivot.TurnShift;
        var landed = AvatarPatches.BodyFacing.Landed;
        Plugin.Log.LogInfo(
            System.FormattableString.Invariant(
                $"[avatar.local] lean t{Time.unscaledTime:0.00} gate {LeanGate ?? "open"} weight {leanWeight:0.00} spine {(spine != null ? spine.partType.ToString() : "none")} want f{Vector3.Dot(want, f):0.000} r{Vector3.Dot(want, r):0.000} u{want.y:0.000} bend {LeanDegrees:0.0} eye-shift f{Vector3.Dot(EyeLeanShift, f):0.000} shoulder-shift f{Vector3.Dot(LeanShoulderShift, f):0.000} r{Vector3.Dot(LeanShoulderShift, r):0.000} leg-shift f{Vector3.Dot(LegShiftNow, f):0.000} r{Vector3.Dot(LegShiftNow, r):0.000} hold {(bodyHold.Holding ? "1" : "0 (" + (holdGateWhy ?? bodyHold.Why) + ")")} hold-off {bodyHold.AnchorOffset:0.000} | phys torso-hip f{Vector3.Dot(torsoPhys, f):0.000} shoulders-hip f{Vector3.Dot(shoulderPhys, f):0.000} r{Vector3.Dot(shoulderPhys, r):0.000} hip ({hipPos.x:0.000},{hipPos.y:0.000},{hipPos.z:0.000}) head-height {c.data.currentHeadHeight:0.000} target {c.data.targetHeadHeight:0.000} crouching {bodyHold.Crouching} anim-offset {AnimatedOffset().magnitude:0.000} frame {Time.frameCount} jolt {bodyHold.TakeJolt():0.0} look {peakLookRate:0} arms-push ({ArmsPush.x:0.0},{ArmsPush.z:0.0}) spent {bodyHold.Spent:0.00} facing-off {Mathf.DeltaAngle(Rig.RigDriver.BodyHeading(Owner, 0f), Rig.RigDriver.LookHeading(Owner, 0f)):0} fixed {Time.fixedTime:0.000} pending {AvatarPatches.BodyFacing.Pending.magnitude:0.000} L f{Vector3.Dot(drawnLag, f):0.000} r{Vector3.Dot(drawnLag, r):0.000} lean-offset f{Vector3.Dot(leanOffset, f):0.000} r{Vector3.Dot(leanOffset, r):0.000} old-want f{Vector3.Dot(oldWant, f):0.000} r{Vector3.Dot(oldWant, r):0.000} item-gap {HeldItemGap:0.000} feet-y {footLY:0.000} {footRY:0.000} centre ({allCentre.x:0.000},{allCentre.z:0.000}) parts-centre ({partsCentre.x:0.000},{partsCentre.z:0.000}) applied ({applied.x:0.000},{applied.z:0.000}) turn-shift ({turnShift.X:0.000},{turnShift.Y:0.000}) landed ({landed.X:0.000},{landed.Y:0.000}) hold-anchor ({bodyHold.Anchor.X:0.000},{bodyHold.Anchor.Y:0.000}) hold-centre ({holdCentre.x:0.000},{holdCentre.z:0.000}) hold-v ({holdVelocity.x:0.000},{holdVelocity.z:0.000})"
            )
        );
        peakLookRate = 0f;
    }

    private static Quaternion TipRotation(TwoBoneIKConstraint ik) =>
        ik != null && ik.data.tip != null ? ik.data.tip.rotation : Quaternion.identity;

    /// <summary>Re-solves one arm (the constraint's own root, mid and tip) onto its IK target after the lean moved
    /// the shoulder, in the bend plane the IK left (<see cref="ArmMath.SolveTwoBone"/>), and puts the hand back to
    /// its pre-lean world rotation.</summary>
    private static void ReachAfterLean(
        TwoBoneIKConstraint ik,
        Transform target,
        Quaternion tipRotation,
        float w
    )
    {
        if (ik == null)
            return;
        var root = ik.data.root;
        var mid = ik.data.mid;
        var tip = ik.data.tip;
        if (root == null || mid == null || tip == null)
            return;
        var hint = ik.data.hint != null ? ik.data.hint.position : mid.position;
        ArmMath.SolveTwoBone(
            root.position.N(),
            mid.position.N(),
            tip.position.N(),
            target.position.N(),
            hint.N(),
            out var upper,
            out var lower
        );
        var midRot = mid.rotation;
        root.rotation = Quaternion.Slerp(Quaternion.identity, upper.U(), w) * root.rotation;
        mid.rotation = Quaternion.Slerp(Quaternion.identity, lower.U(), w) * midRot;
        tip.rotation = tipRotation;
    }

    /// <summary>Learns <see cref="eyeInHead"/> as a slow average over rendered frames (the head and eyes are posed
    /// from physics here, so both sides of the measurement agree).</summary>
    private void LearnEyes(Character c)
    {
        if (
            eyeLearnedFor >= EyeLearnSeconds
            || !rigReady
            || head == null
            || c == null
            || !Rig.RigDriver.TryEyeRenderers(c, out var eye)
        )
            return;
        var local = head.transform.InverseTransformPoint(eye);
        eyeInHead = haveEyeInHead
            ? Vector3.Lerp(eyeInHead, local, 1f - Mathf.Exp(-Time.deltaTime))
            : local;
        haveEyeInHead = true;
        eyeLearnedFor += Time.deltaTime;
    }

    /// <summary>Moves an IK target <paramref name="w"/> of the way from where vanilla (or the last tick) left it to
    /// the tracked pose; at 1 it is the tracked pose.</summary>
    private static void BlendTarget(Transform target, Vector3 pos, Quaternion rot, float w) =>
        target.SetPositionAndRotation(
            Vector3.Lerp(target.position, pos, w),
            Quaternion.Slerp(target.rotation, rot, w)
        );

    /// <summary>
    /// Turns one arm's elbow hint on toward <paramref name="hand"/> (animated space) or back to the prefab weight. The
    /// scout's <c>IK_Arm_Left/Right</c> constraints carry an <c>Elbow</c> hint at weight 0, so without this the solver
    /// keeps the idle animation's bend plane (<c>AnimationRuntimeUtils.SolveTwoBoneIK</c>) and raised hands get
    /// sideways elbows. The elbow follows <see cref="ArmSwivel"/>'s choice, rate-limited: the body's preference
    /// (down, out and back), the wrist's strain against the hand's straight-wrist line (<see cref="WristLine"/> of
    /// <paramref name="grip"/>, the controller's rotation, the same in animated and physics space), clearance of
    /// <see cref="bodyShapes"/> and a hold on the last swivel, not a pole fixed in the body (#199).
    /// </summary>
    private void SetHint(bool left, bool on, Vector3 hand, Quaternion grip, float w)
    {
        var ik = left ? Owner.refs.ikLeft : Owner.refs.ikRight;
        var shoulder = left ? shoulderL : shoulderR;
        if (
            ik == null
            || shoulder == null
            || ik.data.hint == null
            || ik.data.root == null
            || ik.data.mid == null
            || ik.data.tip == null
        )
            return;
        ref var data = ref ik.data;
        ref var swivel = ref left ? ref swivelL : ref swivelR;
        if (on)
        {
            var s = shoulder.transform.position.N();
            var h = hand.N();
            var mid = data.mid.position;
            float upper = Vector3.Distance(data.root.position, mid);
            float fore = Vector3.Distance(mid, data.tip.position);
            var current = bodyFrame.TransformDirection(swivel.U()).N();
            var target = ArmSwivel.Target(
                s,
                h,
                upper,
                fore,
                WristLine(left, grip).N(),
                bodyFrame.right.N(),
                bodyFrame.up.N(),
                bodyFrame.forward.N(),
                left,
                shapeBuf,
                shapeCount,
                ArmMarginOf(left),
                current,
                out _
            );
            ArmSwivel.Step(ref current, target, h - s, ArmSwivel.MaxSwivelRate * tickDt);
            data.hint.position = ((s + h) * 0.5f + current * ArmMath.HintDistance).U();
            swivel = bodyFrame.InverseTransformDirection(current.U()).N();
            swivelFrame = bodyFrame.rotation;
            data.hintWeight = Mathf.Lerp(left ? hintWeightL : hintWeightR, 1f, w);
        }
        else
        {
            swivel = default;
            if (left ? hintOnL : hintOnR)
                data.hintWeight = left ? hintWeightL : hintWeightR;
        }
        if (left)
            hintOnL = on;
        else
            hintOnR = on;
    }

    /// <summary>How far this tick moved the <paramref name="left"/> hand's target out of the body (m, weighted by the
    /// reach map), 0 for a tick that skipped <see cref="Reach"/>. A held hand's deflection eases out after the grab at
    /// <see cref="BodyClearance.MaxDeflectRate"/>, its item riding it (<see cref="HeldEaseShift"/>).</summary>
    internal float Deflection(bool left) => DeflectionShift(left).magnitude;

    /// <summary><see cref="Deflection"/> as the world offset it moved the hand's IK target by.</summary>
    internal Vector3 DeflectionShift(bool left) => left ? deflectL : deflectR;

    /// <summary>The direction the <paramref name="left"/> elbow's hint points off the shoulder-hand line (the driver's
    /// swivel), in the axes the body has inside the physics tick; false while the hint is off or not yet set.</summary>
    internal bool SwivelInBody(bool left, out Vector3 dir)
    {
        var swivel = left ? swivelL : swivelR;
        dir = swivel.U();
        return swivel.LengthSquared() >= 1e-8f;
    }

    /// <summary>Where the <paramref name="left"/> elbow's hint points in the world, between ticks too: as the last tick
    /// had it, which is how the ragdoll is drawn. Zero without one. For the local player's drawn arm
    /// (<see cref="DrawnHands"/>).</summary>
    internal Vector3 SwivelInWorld(bool left) =>
        SwivelInBody(left, out var dir) ? swivelFrame * dir : Vector3.zero;

    /// <summary><see cref="bodyFrame"/>'s turn at the last tick that set a swivel: it faces the world between ticks
    /// (#376).</summary>
    private Quaternion swivelFrame = Quaternion.identity;

    /// <summary>The wrist bone pose a tracked hand asks for, in physics (world) space; false when the hand is not
    /// tracked. The self-test compares it with where the ragdoll hand really is.</summary>
    internal bool HandTarget(bool left, out Vector3 pos) => HandTarget(left, out pos, out _);

    /// <summary>How far the <paramref name="left"/> arm falls short of where its controller puts the hand bone
    /// (<see cref="ArmShortfall"/>: geometry, not lag), what <see cref="ReachGhost"/> fades on. False without a fresh
    /// pose for that hand or while the arms are let go.</summary>
    internal bool ReachGap(bool left, out float gap) =>
        ReachGap(left, out gap, out _, out _, out _);

    /// <inheritdoc cref="ReachGap(bool, out float)"/>
    /// <param name="shoulder">The shoulder in the physics frame, before the body-to-head shift.</param>
    /// <param name="bone">Where the controller puts the hand bone.</param>
    /// <param name="arm">The reach the hand is judged on: the arm, or the player's reach while the reach map carries
    /// the hand (<see cref="ArmReach.GhostReach"/>).</param>
    internal bool ReachGap(
        bool left,
        out float gap,
        out Vector3 shoulder,
        out Vector3 bone,
        out float arm
    )
    {
        gap = 0f;
        shoulder = bone = default;
        arm = 0f;
        var pose = Pose;
        if (
            !HasFreshPose
            || ArmsSuspended
            || armBlend.Weight < 1f
            || !EnsureRig()
            || (left ? !pose.HasLeftHand : !pose.HasRightHand)
        )
            return false;
        (left ? leftRig : rightRig).BoneFromController(
            left ? pose.LeftHandPosition : pose.RightHandPosition,
            left ? pose.LeftHandRotation : pose.RightHandRotation,
            out bone,
            out _
        );
        // Reach past the arm from where the shoulder belongs under the tracked head, never the body's lag (vr72).
        if (!PhysicsShoulder(left, out shoulder, out arm))
            return false;
        // An empty standing hand is mapped onto the arm out to the player's own reach (Reach): only past that is it
        // out of reach. The bare arm alone showed the ghost at rest under a rig above x1 (vr.173, run 17). An arm
        // drawn stretched to its controller (DrawnHands) is out of reach only past the drawn reach.
        float player = Mathf.Max(reachL.Reach, reachR.Reach);
        float mapWeight = left ? reachWeightL : reachWeightR;
        arm = DrawnHands.Stretches(Owner, left)
            ? ArmReach.DrawnGhostReach(arm, player, mapWeight)
            : ArmReach.GhostReach(arm, player, mapWeight);
        // A drawn hand left off the item it holds alone shows the ghost too: never a silent miss (#23).
        gap = Mathf.Max(
            GhostFade.Shortfall(shoulder.N(), BodyToHead().N(), bone.N(), arm),
            DrawnHands.Miss(Owner, left)
        );
        // A welded item the world holds back holds its hand off a controller within reach: ghost that too (#17).
        if (left == heldBlockedLeft && Time.fixedTime - heldBlockedAt <= HeldBlockedFresh)
            gap = Mathf.Max(gap, heldBlockedLag);
        // A hand moved out of the body shows its ghost, past what its own thickness and the back shift's route take
        // (ArmSwivel.ClearMargin, BehindBack); a held hand's easing deflection rides its item and is no miss (#199).
        if (Owner.data.currentItem == null || (!pose.TwoHandHold && pose.ItemInLeftHand != left))
            gap = Mathf.Max(
                gap,
                BodyClearance.GhostDeflection(
                    Deflection(left),
                    left ? marginExtraL : marginExtraR,
                    left ? backWeightL : backWeightR
                )
            );
        return true;
    }

    /// <inheritdoc cref="HandTarget(bool, out Vector3)"/>
    internal bool HandTarget(bool left, out Vector3 pos, out Quaternion rot)
    {
        pos = default;
        rot = Quaternion.identity;
        var pose = Pose;
        if (!HasFreshPose || !EnsureRig() || (left ? !pose.HasLeftHand : !pose.HasRightHand))
            return false;
        (left ? leftRig : rightRig).BoneFromController(
            left ? pose.LeftHandPosition : pose.RightHandPosition,
            left ? pose.LeftHandRotation : pose.RightHandRotation,
            out pos,
            out rot
        );
        if (left ? haveReachL : haveReachR)
            pos += left ? reachShiftL : reachShiftR;
        return true;
    }

    /// <summary>The player's reach, learned per arm (<see cref="ReachLearner"/>); the map uses the longer.</summary>
    private readonly ReachLearner reachL = new();
    private readonly ReachLearner reachR = new();

    /// <summary>The world scale (<see cref="Rig.RealScale.Of"/>) the local reach was learned under.</summary>
    private float reachScale = 1f;
    private float reachWeightL;
    private float reachWeightR;
    private bool haveReachL;
    private bool haveReachR;
    private Vector3 reachShiftL;
    private Vector3 reachShiftR;
    private Vector3 deflectL;
    private Vector3 deflectR;

    /// <summary>This tick's reach map input per hand (<see cref="ReachMapInput"/>): distance from the shoulder, arm.</summary>
    private Vector2 mapInL;
    private Vector2 mapInR;

    /// <summary>The deflection each empty hand follows (<see cref="BodyClearance.FollowUnfolded"/>), kept across
    /// ticks in <see cref="bodyFrame"/>'s local axes so a snap turn carries it round with the body.</summary>
    private Vector3 followDeflectL;
    private Vector3 followDeflectR;

    /// <summary>How much further this tick's <see cref="BodyClearance.Deflect"/> moved each empty hand at
    /// <see cref="BodyShapes.ArmMargin"/> than at <see cref="ArmSwivel.ClearMargin"/> (m, weighted by the reach map):
    /// the arm clearing its own thickness, which <see cref="ReachGap(bool, out float)"/> does not ghost (#199).</summary>
    private float marginExtraL;
    private float marginExtraR;

    /// <summary>Each hand's behind-the-back weight (<see cref="BehindBack"/>), kept across ticks, and this tick's
    /// shift of its IK target (world).</summary>
    private float backWeightL;
    private float backWeightR;
    private Vector3 backL;
    private Vector3 backR;

    /// <summary>Each hand's share of the behind-the-back shift (<see cref="ArmReach.StepShiftWeight"/>), kept across
    /// ticks: unlike the reach map's weight it eases out over a grab, the held item riding the hand.</summary>
    private float shiftWeightL;
    private float shiftWeightR;

    /// <summary>Times <see cref="Reach"/> ran, both hands (self-test trace).</summary>
    internal int ReachCalls;

    /// <summary>The <paramref name="left"/> hand's share of the behind-the-back shift (self-test trace).</summary>
    internal float ShiftWeight(bool left) => left ? shiftWeightL : shiftWeightR;

    /// <summary>This tick's <see cref="Reach"/> ran with that hand holding (<see cref="HeldEaseShift"/>).</summary>
    private bool reachHeldL;
    private bool reachHeldR;

    /// <summary>The scout's eye ahead of its shoulders along the body (world m), low-passed over
    /// <see cref="EyeDepthSeconds"/>; negative until measured.</summary>
    private float eyeDepth = -1f;
    private const float EyeDepthSeconds = 0.5f;

    /// <summary>The scout's eye above its shoulders (world m), measured and low-passed with
    /// <see cref="eyeDepth"/>.</summary>
    private float eyeRise;

    /// <summary>The tracked head less the scout's unleaned eye this tick (animated space, from <see cref="ApplyLean"/>;
    /// zero when it did not measure): the lean <see cref="BehindBack.Depth"/> takes out of a hand's depth.</summary>
    private Vector3 headOffBody;

    /// <summary>The last whole <see cref="BehindBack"/> shift back and down (world m) and its direction back, kept so
    /// a tick that cannot measure them eases the weight out instead of dropping the shift at once.</summary>
    private float backAmount;
    private float dropAmount;
    private Vector3 backDir;

    /// <summary>Each hand's share of <see cref="dropAmount"/> (<see cref="BehindBack.DropFade"/>), kept from the last
    /// tick that could measure it.</summary>
    private float dropFadeL = 1f;
    private float dropFadeR = 1f;

    /// <summary>How far the <paramref name="left"/> arm's centre line keeps off the body's shapes this tick
    /// (<see cref="BodyClearance.MarginBehind"/>): the arm collider's thickness by the share of the behind-the-back
    /// shift actually applied (its weight times <see cref="ShiftWeight"/>), so a held hand drawn at its controller
    /// plans its elbow at the base margin, as the replay does (#199).</summary>
    internal float ArmMarginOf(bool left) =>
        BodyClearance.MarginBehind(
            bodyShapes.ArmMargin,
            left ? backWeightL * shiftWeightL : backWeightR * shiftWeightR
        );

    /// <summary>Drops this tick's reach shifts, so <see cref="HandTarget"/> never adds one from a tick that skipped
    /// <see cref="Reach"/>.</summary>
    private void ClearReach()
    {
        haveReachL = haveReachR = false;
        reachHeldL = reachHeldR = false;
        reachShiftL = reachShiftR = Vector3.zero;
        deflectL = deflectR = Vector3.zero;
        marginExtraL = marginExtraR = 0f;
        backL = backR = Vector3.zero;
    }

    /// <summary>Fades out the map of a hand <see cref="Reach"/> did not run for this tick.</summary>
    private void FadeUnreached()
    {
        float dt = tickDt;
        if (!haveReachL)
        {
            reachWeightL = ArmReach.StepWeight(reachWeightL, false, false, dt);
            backWeightL = BehindBack.Step(backWeightL, 0f, dt);
            shiftWeightL = ArmReach.StepShiftWeight(shiftWeightL, false, false, dt);
            followDeflectL = Vector3.zero;
        }
        if (!haveReachR)
        {
            reachWeightR = ArmReach.StepWeight(reachWeightR, false, false, dt);
            backWeightR = BehindBack.Step(backWeightR, 0f, dt);
            shiftWeightR = ArmReach.StepShiftWeight(shiftWeightR, false, false, dt);
            followDeflectR = Vector3.zero;
        }
    }

    /// <summary>
    /// <paramref name="target"/> (the controller's hand bone, animated space) mapped onto the avatar's reach from the
    /// arm's shoulder (<see cref="ArmReach"/>), while standing with that hand empty. A hand holding an item leaves the
    /// map on the grab's first tick (<see cref="ArmReach.StepWeight"/>), while its behind-the-back shift and deflection
    /// ease out over <see cref="ArmReach.FadeSeconds"/> (<see cref="ArmReach.StepShiftWeight"/>) with the item riding
    /// the hand (<see cref="HeldEaseShift"/>); a two-hand hold drops both at once. Climbing, hanging and gliding fade
    /// back to the raw controller. Also learns the player's reach while the body is at rest and, for the local player,
    /// the view is not settling after a warp, spawn or takeover.
    /// </summary>
    private Vector3 Reach(bool left, TwoBoneIKConstraint ik, Vector3 target)
    {
        ReachCalls++;
        var c = Owner;
        // The reach is learned in world units: a world-scale change (Manual, or Auto's recenter, seated or standing
        // eye measure) carries it into the new units instead of starting over at every small Auto rescale.
        if (c.IsLocal && !Mathf.Approximately(Rig.RealScale.Of, reachScale))
        {
            float factor = Rig.RealScale.Of / reachScale;
            reachScale = Rig.RealScale.Of;
            reachL.Rescale(factor);
            reachR.Rescale(factor);
        }
        var item = c.data.currentItem;
        bool holding = item != null && (Pose.TwoHandHold || Pose.ItemInLeftHand == left);
        // A two-hand hold drops the shift and deflection at once, as its item does (HeldEaseShift skips it).
        bool dropNow = holding && Pose.TwoHandHold;
        bool upright = Rig.RigDriver.Upright(c);
        float dt = tickDt;
        ref float weight = ref left ? ref reachWeightL : ref reachWeightR;
        weight = ArmReach.StepWeight(weight, holding, upright, dt);
        var result = target;
        if (ik != null && ik.data.root != null && ik.data.mid != null && ik.data.tip != null)
        {
            var shoulder = ik.data.root.position;
            var mid = ik.data.mid.position;
            float arm =
                Vector3.Distance(shoulder, mid) + Vector3.Distance(mid, ik.data.tip.position);
            bool learn =
                upright
                && !holding
                && !c.warping
                && hip.Rig.linearVelocity.sqrMagnitude < 0.25f
                && !(c.IsLocal && Rig.RigDriver.ViewSettling);
            (left ? reachL : reachR).Sample(
                Vector3.Distance(shoulder, target),
                target.y - shoulder.y,
                arm,
                learn,
                dt
            );
            // Behind the player's back, behind the scout's (BehindBack); the reach map and the deflection act on it.
            // A grab behind the back (the backpack over the shoulder, a back belt slot) eases the shift out over
            // FadeSeconds instead of dropping it 0.34 m in one tick; the held item rides the hand meanwhile
            // (HeldEaseShift), so the weld and the hold spring pull the same way (#199).
            // shortcut: a held hand gets no Unfold, so its wrist still folds 73-93 degrees behind the back; give held
            // hands their own remap if that shows (#199).
            ref float shift = ref left ? ref shiftWeightL : ref shiftWeightR;
            shift = dropNow ? 0f : ArmReach.StepShiftWeight(shift, holding, upright, dt);
            result = target + StepBehindBack(left, shift, dt);
            (left ? ref mapInL : ref mapInR) = new Vector2(Vector3.Distance(shoulder, result), arm);
            if (weight > 0f)
                result = Vector3.Lerp(
                    result,
                    ArmReach
                        .Target(
                            shoulder.N(),
                            result.N(),
                            arm,
                            Mathf.Max(reachL.Reach, reachR.Reach)
                        )
                        .U(),
                    weight
                );
            // An empty hand turns out of the torso and past the head about the shoulder, at the same distance; out of a
            // shape the shoulder itself sits in, straight out from its axis. Followed at a bounded rate: a target that
            // crosses a shape's middle turns to its other side within a tick.
            ref var follow = ref left ? ref followDeflectL : ref followDeflectR;
            if (!holding && weight > 0f)
            {
                var side = (bodyFrame.right * (left ? -1f : 1f)).N();
                float upperLen = Vector3.Distance(shoulder, mid);
                // Behind the back, clear of the body by the arm collider's own radius, not the bone's centre line (#199).
                float margin = ArmMarginOf(left);
                var cleared = BodyClearance.Deflect(
                    shoulder.N(),
                    result.N(),
                    arm,
                    shapeBuf,
                    shapeCount,
                    margin,
                    side,
                    out float moved
                );
                float baseMoved = moved;
                // Only the local ReachGhost reads marginExtra: a remote arm skips the second deflect.
                if (margin > ArmSwivel.ClearMargin && c.IsLocal)
                    BodyClearance.Deflect(
                        shoulder.N(),
                        result.N(),
                        arm,
                        shapeBuf,
                        shapeCount,
                        ArmSwivel.ClearMargin,
                        side,
                        out baseMoved
                    );
                // The arm clearing its own thickness is no shortfall: ReachGap ghosts only what ClearMargin would
                // deflect (#199).
                (left ? ref marginExtraL : ref marginExtraR) =
                    Mathf.Max(0f, moved - baseMoved) * weight;
                // Then out to where the elbow still folds: nearer the shoulder the wrist bends a half turn and spins.
                var deflected = BodyClearance
                    .Unfold(shoulder.N(), cleared, upperLen, arm - upperLen, side)
                    .U();
                // Kept on the fold sphere while the follow lags: the shift ramping in on the way down from behind
                // the head ran the target through the shoulder, where the wrist rolled 178 degrees in a frame (#199).
                var applied = BodyClearance
                    .FollowUnfolded(
                        bodyFrame.TransformDirection(follow).N(),
                        ((deflected - result) * weight).N(),
                        BodyClearance.MaxDeflectRate * dt,
                        shoulder.N(),
                        result.N(),
                        upperLen,
                        arm - upperLen,
                        side,
                        // Only a hand shifted behind the back goes round the shoulder; in front, the shorter way.
                        (
                            shift * (left ? backWeightL : backWeightR) > 0f ? backDir : Vector3.zero
                        ).N(),
                        weight,
                        left ? -twistL.Total : twistR.Total
                    )
                    .U();
                follow = bodyFrame.InverseTransformDirection(applied);
                (left ? ref deflectL : ref deflectR) = applied;
                result += applied;
            }
            else
            {
                (left ? ref marginExtraL : ref marginExtraR) = 0f;
                // A grab eases the deflection out at the follower's own rate instead of dropping 0.02-0.08 m in a
                // tick (#199).
                var eased = dropNow
                    ? Vector3.zero
                    : BodyClearance
                        .Follow(
                            bodyFrame.TransformDirection(follow).N(),
                            System.Numerics.Vector3.Zero,
                            BodyClearance.MaxDeflectRate * dt
                        )
                        .U();
                follow = bodyFrame.InverseTransformDirection(eased);
                (left ? ref deflectL : ref deflectR) = eased;
                result += eased;
            }
        }
        if (left)
        {
            haveReachL = true;
            reachHeldL = holding;
            reachShiftL = result - target;
        }
        else
        {
            haveReachR = true;
            reachHeldR = holding;
            reachShiftR = result - target;
        }
        return result;
    }

    /// <summary>Low-passes how far the scout's eye sits ahead of its shoulders along the body (<see cref="eyeDepth"/>)
    /// and above them (<see cref="eyeRise"/>), from the bones as posed this tick: the <see cref="BehindBack"/> shift
    /// is those less a person's.</summary>
    private void MeasureEyeDepth()
    {
        if (!haveEyeInHead || head == null || shoulderL == null || shoulderR == null)
            return;
        var fwd = Vector3.ProjectOnPlane(bodyFrame.forward, Vector3.up);
        if (fwd.sqrMagnitude < 1e-6f)
            return;
        var off =
            head.transform.TransformPoint(eyeInHead)
            - 0.5f * (shoulderL.transform.position + shoulderR.transform.position);
        float depth = Vector3.Dot(off, fwd.normalized);
        float t = eyeDepth < 0f ? 1f : 1f - Mathf.Exp(-tickDt / EyeDepthSeconds);
        eyeDepth = Mathf.Lerp(eyeDepth, depth, t);
        eyeRise = Mathf.Lerp(eyeRise, off.y, t);
    }

    /// <summary>
    /// This tick's shift of the <paramref name="left"/> hand's IK target back along the body and down
    /// (<see cref="BehindBack"/>): a controller behind the player's back, under their head and out of their view is
    /// drawn behind the scout's back, whose shoulders sit <see cref="eyeDepth"/> behind its eyes and
    /// <see cref="eyeRise"/> under them, not a person's 0.10 and 0.25 m. The depth and height are taken from the
    /// body the head leans off (<see cref="headOffBody"/>), so a bow neither counts hands at the sides nor lifts hands
    /// on the back to the chin; the drop fades out below the hips, so a hand reaching to the ground stays out of it. Scaled by the
    /// hand's share of the shift, <paramref name="shiftWeight"/> (<see cref="ArmReach.StepShiftWeight"/>): it eases out
    /// over a grab with the held item riding the hand (<see cref="HeldEaseShift"/>), then none on a hand holding an
    /// item, and none while climbing, hanging or gliding; none while the local hand grips a hold or a
    /// peer carries a friend. A tick that cannot measure keeps the last amount and direction and eases the weight
    /// out.
    /// </summary>
    private Vector3 StepBehindBack(bool left, float shiftWeight, float dt)
    {
        var c = Owner;
        var pose = Pose;
        var fwd = Vector3.ProjectOnPlane(bodyFrame.forward, Vector3.up);
        // shortcut: a peer's world scale is not sent, so its real metres are taken as world metres (scale 1, within
        // about 20% for most players); send the scale if the shift reads wrong on peers.
        float scale = c.IsLocal ? Rig.RealScale.Of : 1f;
        if (eyeDepth >= 0f)
        {
            backAmount = BehindBack.Amount(eyeDepth, scale);
            dropAmount = BehindBack.Drop(eyeRise, scale);
        }
        float target = 0f;
        // Kept from the last tick with a head, so a tick without one cannot pop the drop.
        ref float dropFade = ref left ? ref dropFadeL : ref dropFadeR;
        if (fwd.sqrMagnitude > 1e-6f)
        {
            fwd.Normalize();
            backDir = -fwd;
            if (pose.HasHead && eyeDepth >= 0f)
            {
                var toHand =
                    (left ? pose.LeftHandPosition : pose.RightHandPosition) - pose.HeadPosition;
                float rise = BehindBack.Rise(toHand.N(), headOffBody.N(), scale);
                dropFade = BehindBack.DropFade(rise);
                target = BehindBack.Target(
                    // The local player's hands are read off their own eye and what it leads the body by, not off the
                    // scout's head on its sagging hip: that took 0.085 m off the depth once in 17 launches, the shift
                    // stopped halfway and the hand went round the shoulder the wrong way (#351).
                    EyeOffHead is { } off
                        ? BehindBack.Depth(
                            (toHand - off).N(),
                            Rig.RigDriver.HeadOffBody.N(),
                            fwd.N(),
                            scale
                        )
                        : BehindBack.Depth(toHand.N(), headOffBody.N(), fwd.N(), scale),
                    toHand.sqrMagnitude > 1e-8f
                        ? Vector3.Dot(toHand.normalized, pose.HeadRotation * Vector3.forward)
                        : 1f,
                    rise,
                    BehindBack.Aside(toHand.N(), headOffBody.N(), fwd.N(), scale),
                    // A peer's hand grip on a hold is not sent: carrying a friend, its hands hold them (erring toward
                    // no shift); climbing, hanging and gliding fade the reach map on every client.
                    c.IsLocal
                        ? Interact.PhysicalInteraction.WorldGripHolds(left)
                        : c.data.IsCarryingCharacter
                );
            }
        }
        ref float w = ref left ? ref backWeightL : ref backWeightR;
        w = BehindBack.Step(w, target, dt);
        var shift =
            (backDir * backAmount + Vector3.down * (dropAmount * dropFade)) * (w * shiftWeight);
        (left ? ref backL : ref backR) = shift;
        return shift;
    }

    /// <summary>How far this tick moved the <paramref name="left"/> hand's IK target back and down to draw it behind
    /// the scout's back (<see cref="BehindBack"/>, world); zero in front of the player, easing out over a grab
    /// (<see cref="ArmReach.StepShiftWeight"/>) and zero for a hand held longer.</summary>
    internal Vector3 BackShift(bool left) => left ? backL : backR;

    /// <summary>How far the reach map alone (<see cref="ArmReach.Target"/>) moved the <paramref name="left"/> hand's
    /// IK target this tick (world): the tick's whole shift less the behind-the-back shift and the deflection.</summary>
    internal Vector3 ReachMapShift(bool left) =>
        left ? reachShiftL - backL - deflectL : reachShiftR - backR - deflectR;

    /// <summary>What the reach map was given this tick for the <paramref name="left"/> hand: the shifted target's
    /// distance from the shoulder, the arm, and the player's reach. The self-test bounds
    /// <see cref="ReachMapShift"/> by the pull-in <see cref="ArmReach.Map"/> gives these.</summary>
    internal void ReachMapInput(bool left, out float distance, out float arm, out float playerReach)
    {
        var input = left ? mapInL : mapInR;
        distance = input.x;
        arm = input.y;
        playerReach = Mathf.Max(reachL.Reach, reachR.Reach);
    }

    /// <summary>The <paramref name="left"/> hand's behind-the-back weight now (0-1, before the reach map's).</summary>
    internal float BackWeight(bool left) => left ? backWeightL : backWeightR;

    /// <summary>
    /// The game aims the arm IK at the item's <c>Hand_R</c> and <c>Hand_L</c> for a right-hand hold
    /// (CharacterAnimations.ConfigureIK, CharacterAnimations.cs:390-401). In a one-hand left-primary hold the hand
    /// carries, the left arm reaches for where the left hold puts its hand (position and rotation) and the right arm for
    /// the mirrored second grip (position only: it keeps the game's right-hand rotation on <c>Hand_R</c>), so the arms
    /// the game's IK still moves (blending in, or <c>Avatar.ArmIK</c> off) never cross to the right-hand targets (#254).
    /// A <c>rightHandOnly</c> item has no second grip; its free arm's weight is 0 (<see cref="OnHandleIK"/>). A two-hand
    /// hold keeps the game's targets: with ArmIK on, its own grips drive both arms (<see cref="TwoHandGrip"/>); with
    /// ArmIK off, a two-hand hold held left is not mirrored (a known gap, #254).
    /// </summary>
    private void MirrorItemTargets()
    {
        var refs = Owner.refs;
        var item = Owner.data.currentItem;
        if (
            !ItemFrameOverridden
            || !Pose.ItemInLeftHand
            || Pose.TwoHandHold
            || item == null
            || refs.IKHandTargetLeft == null
            || refs.IKHandTargetRight == null
            || !hold.Bind(item)
        )
            return;
        var offset = AnimatedOffset();
        if (HandBoneOnItem(item, true, out var p, out var r))
            refs.IKHandTargetLeft.SetPositionAndRotation(p + offset, r);
        if (hold.SecondGrip(true, out var second))
            refs.IKHandTargetRight.position = second + offset;
    }

    /// <summary>After <c>CharacterAnimations.HandleIK</c>: arms follow their own controllers, blended with vanilla's
    /// weights by <see cref="ArmWeight"/> so they go limp while the game ragdolls the body.</summary>
    internal void OnHandleIK()
    {
        float w = armBlend.Weight;
        if (!HasFreshPose || ArmsSuspended || w <= 0f)
            return;
        var refs = Owner.refs;
        if (refs.ikRig == null || refs.ikLeft == null || refs.ikRight == null)
            return;
        // The game set its item weights for a right-hand hold (CharacterAnimations.cs:350-353: the left arm off on a
        // rightHandOnly item). A left-primary hold the hand carries mirrors them, so the holding arm keeps its IK while
        // the mod's arms blend in, and with Avatar.ArmIK off (#254). Not while the game reaches for a friend (:344-348).
        var data = Owner.data;
        if (
            ItemFrameOverridden
            && Pose.ItemInLeftHand
            && !Pose.TwoHandHold
            && data.currentItem != null
            && data.overrideIKForSeconds <= 0f
            && !(data.isReaching && !data.isCrouching && data.sinceGrabFriend > 0.5f)
            && refs.ikRig.weight > 0f
        )
        {
            HoldHands.ArmIk(
                refs.ikLeft.weight,
                refs.ikRight.weight,
                itemInLeft: true,
                out float l,
                out float r
            );
            refs.ikLeft.weight = l;
            refs.ikRight.weight = r;
        }
        if (!AvatarConfig.Instance.ArmIK)
            return;
        bool vanillaOff = refs.ikRig.weight <= 0f;
        if (vanillaOff)
        {
            // Vanilla had IK off: the constraint weights are leftovers from the last held item. The rig weight
            // carries the blend instead.
            refs.ikLeft.weight = 0f;
            refs.ikRight.weight = 0f;
        }
        refs.ikRig.weight = Mathf.Lerp(refs.ikRig.weight, 1f, w);
        if (Pose.HasLeftHand)
            refs.ikLeft.weight = vanillaOff ? 1f : Mathf.Lerp(refs.ikLeft.weight, 1f, w);
        if (Pose.HasRightHand)
            refs.ikRight.weight = vanillaOff ? 1f : Mathf.Lerp(refs.ikRight.weight, 1f, w);
    }

    /// <summary>Tracked head minus the avatar's eyes (zero until the eyes are learned): how far the body lags the
    /// head. For the local player the pivot's pieces still to land (<c>RigDriver.PivotOwed</c>) count as lag too, so
    /// the reach ghost excuses them as it did while the sent head carried them.</summary>
    internal Vector3 BodyToHead() =>
        haveEyeInHead && head != null
            ? Pose.HeadPosition
                - head.transform.TransformPoint(eyeInHead)
                + (Owner.IsLocal ? Rig.RigDriver.PivotOwed : Vector3.zero)
            : Vector3.zero;

    private void ApplyFingers()
    {
        if (!rigReady)
            return;
        if (!AvatarConfig.Instance.Fingers)
        {
            RestoreFingers();
            return;
        }
        var pose = Pose;
        // The local VR player's smaller drawn fingers stop on the item sooner; the pose (and peers) keep the
        // game-size curls.
        if (pose.HasLeftHand)
            leftRig.Curl(DrawnHands.Curls(Owner, true, pose.LeftFingers));
        if (pose.HasRightHand)
            rightRig.Curl(DrawnHands.Curls(Owner, false, pose.RightFingers));
    }

    /// <summary>A hand's rig once calibrated, else null.</summary>
    internal HandRig HandRigOf(bool left) => rigReady ? (left ? leftRig : rightRig) : null;

    private void RestoreFingers()
    {
        leftRig?.Restore();
        rightRig?.Restore();
    }
}
