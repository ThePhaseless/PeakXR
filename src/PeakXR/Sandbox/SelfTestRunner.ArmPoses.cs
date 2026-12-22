using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Locomotion;
using PeakXR.VR;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.500-arm-poses</c> and <c>vr.501-arm-poses-held</c>: the drawn arms across the poses players reach. vr.08
/// judges the idle pose, two reaches and a roll of 120 degrees; nothing looked at the arms across the chest, behind
/// the head or back, at the hips or feet, at a half turn of roll or with the wrist bent. Both scripted hands sweep
/// slowly through <see cref="ArmPoseCatalog.All"/> (mirrored; a pose that crosses the body one hand at a time) and each pose is
/// judged on the arm as drawn (the <see cref="DrawnHands"/> proxies, read at the end of the frame) by Core
/// <see cref="ArmPoseJudge"/>, whose constants are the limits. Every clause writes a
/// <c>[selftest] judge &lt;step&gt; &lt;pose&gt;.&lt;L|R&gt;.&lt;clause&gt;</c> line. Each pose logs
/// <c>[selftest] arm-pose ready</c> and takes a <see cref="Witness"/> pair (side and front); chosen by name the step
/// then holds the pose <see cref="ArmPoseLiveDwell"/> seconds for a shot from outside. The held variant gives a
/// Compass and moves only the holding hand. The body is the ragdoll's own capsules (<see cref="BodyShapes"/>), and
/// every judged arm also writes a <c>[selftest] arm-geom</c> line: the arm in the body frame, the elbow choices, the
/// shapes and how many capsules each body part gave (#199).
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Seconds a hand takes from one pose to the next: slow enough that the elbow's honest swing stays
    /// under <see cref="ArmPoseJudge.MaxFlipDegrees"/> a frame at the virtual headset's 13 fps.</summary>
    const float ArmPoseSweep = 1.5f;

    /// <summary>The most of <see cref="ArmPoseSweep"/> one frame may play, s: the longest median frame a valid step has.
    /// The sweeps turn a wrist at 600-730 degrees a second at their fastest, so a hitch of 70 ms in a sweep that ran on
    /// the clock moved the hand by 46-54 degrees in one frame, past <see cref="ArmPoseJudge.MaxFlipDegrees"/> with no
    /// arm flipped. The three runs that read so (b46, b62) each lost frames in that second: 72 to 60 fps, 68 to 55 and
    /// 44 to 40.</summary>
    const float SweepFrameMost = 0.05f;

    /// <summary>How far a sweep goes on in this frame, s.</summary>
    static float SweepFrame() => Mathf.Min(Time.unscaledDeltaTime, SweepFrameMost);

    /// <summary>Seconds the arms settle on a pose before it is judged (vr.08 waits 1 s after a jump; here they
    /// arrive eased).</summary>
    const float ArmPoseSettle = 0.7f;

    /// <summary>Most a hand at the sides may be shifted behind the back while the head leans (m): none, less
    /// noise.</summary>
    const float MaxLeanBackShift = 0.01f;

    /// <summary>Most the reach map's shift may pass the pull-in <see cref="ArmReach.Map"/> gives its own input (m):
    /// float noise only, since both come from the same tick.</summary>
    const float MaxMapExcess = 0.002f;

    /// <summary>Most the turn of a held item's front to the eyes (<see cref="ItemFront.Turn"/>) may move the item's
    /// colliders away from the fist, metres: the hold turns about the fist (AvatarPoseDriver.ItemInController), which
    /// moves them none.</summary>
    const float MaxTurnGap = 0.02f;

    /// <summary>Most the own-back upper arm and forearm may turn off their animated rotation, degrees: past it the
    /// ragdoll arm does not follow its pose (#199).</summary>
    const float MaxRagdollOff = 3f;

    /// <summary>Rendered frames a pose is judged over; each clause takes its worst.</summary>
    const int ArmPoseFrames = 8;

    /// <summary>Seconds a pose is held after its judgment when the step was chosen by name, for a screenshot from
    /// outside (the SteamVR MCP's, the desktop mirror).</summary>
    const float ArmPoseLiveDwell = 4f;

    /// <summary>Most the ragdoll shoulder may move against the torso it is locked to, metres (RigCreator.cs:182-184
    /// locks the joint's position): more is a shoulder pulled out of its socket.</summary>
    const float MaxShoulderPop = 0.05f;

    /// <summary>Least curl the fingers (index to pinky) of a hand holding an item are drawn with: an open hand on
    /// a held item is the free hand's pose, not a grip (the loosest preset, FlatPalm, is 0.15; under it for the
    /// curl smoother and the wrap).</summary>
    const float MinHeldCurl = 0.1f;

    /// <summary>One arm as drawn in one frame, and what a pose's frames add up to.</summary>
    struct ArmRead
    {
        public bool Ok;
        public Vector3 Shoulder;
        public Vector3 Elbow;
        public Vector3 Hand;
        public int Count;
        public float Side;
        public bool SideJudged;

        /// <summary>The real elbow's roll, degrees: the mirror clause compares it, since the drawn one is
        /// capped.</summary>
        public float ElbowTwist;

        /// <summary>The drawn elbow's roll over its limit (<see cref="ArmPoseJudge.ElbowTwistLimit"/>) in the worst
        /// frame, with that frame's roll and bend, degrees.</summary>
        public float ElbowOver;
        public float ElbowOverTwist;
        public float ElbowOverBend;
        public float WristTwist;
        public float WristSwing;
        public float Gap;
        public float OffLine;
        public bool Reached;
        public bool Clamped;
        public float Torso;
        public float Head;
        public float HeadUpper;
        public float HeadWrist;

        /// <summary>A frame found no torso capsule, or no head capsule: the clause fails instead of passing.</summary>
        public bool NoTorso;
        public bool NoHead;

        /// <summary>Frames the driver's elbow hint was on (<see cref="AvatarPoseDriver.SwivelInBody"/>).</summary>
        public int HintCount;

        /// <summary>The last frame's stateless elbow choice and the driver's swivel (world), the angle between them
        /// square to the arm (degrees) and how far the chosen side won (<see cref="ArmSwivel.Target"/>).</summary>
        public Vector3 Stateless;
        public Vector3 Swivel;
        public float SwivelAngle;
        public float SideGap;

        /// <summary>The least wrist bend any swivel could give (<see cref="ArmPoseJudge.LeastWristSwing"/>).</summary>
        public float WristFloor;

        /// <summary>Held: the fist point off the item's solid colliders, whether it had any, how far it may be
        /// (<see cref="ArmPoseJudge.ItemGapLimit"/>, 0 until read), whether the item has a front, the drawn hand's
        /// controller against the item's (degrees) and the item's centre off the fist.</summary>
        public float ItemGap;
        public float ItemGapLimit;
        public bool NoItemSolid;
        public bool HasFront;
        public float ItemAngle;
        public float ItemCentre;

        /// <summary>The last frame in the body frame from the shoulders' middle (arm-geom), and the driver's
        /// deflection of the empty hand.</summary>
        public Vector3 GeomShoulder;
        public Vector3 GeomElbow;
        public Vector3 GeomHand;
        public Vector3 GeomStateless;
        public Vector3 GeomSwivel;

        /// <summary>The body frame's inverse rotation and origin that frame, for the shapes' ends in arm-geom.</summary>
        public Quaternion GeomInverse;
        public Vector3 GeomOrigin;
        public float Deflect;

        /// <summary>The worst <see cref="AvatarPoseDriver.ReachGap(bool, out float)"/> over the frames, what the ghost
        /// fades on, and whether a frame had none.</summary>
        public float Ghost;
        public bool NoReachGap;

        /// <summary>The most the driver cleared the body by over the frames
        /// (<see cref="AvatarPoseDriver.ArmMarginOf"/>).</summary>
        public float Margin;
        public float Stretch;
        public float Drawn;
        public float Pop;

        /// <summary>The drawn hand ahead of the torso's back surface along the body, m (worst frame); the last
        /// frame's behind-the-back shift (m) and weight, and the straight-wrist line's angle off the grip's
        /// fingers.</summary>
        public float BackAhead;
        public float Back;
        public float BackWeight;

        /// <summary>The judge's reach-map term (back weight times <see cref="AvatarPoseDriver.ReachMapShift"/>), the
        /// pull-in <see cref="ArmReach.Map"/> gives the map's input, and how far the shift passed that pull-in: the
        /// most over the frames.</summary>
        public float MapTerm;
        public float MapPullIn;
        public float MapExcess;
        public float LineOff;

        /// <summary>Empty hand: the drawn wrist bone off the driver's own IK target
        /// (<see cref="AvatarPoseDriver.HandTarget(bool, out Vector3, out Quaternion)"/>), m, and its rotation off
        /// the target's, degrees (worst frame): a hand gap with a small wrist gap is the fist turned about the wrist,
        /// a large one the IK or the ragdoll not reaching its target.</summary>
        public float WristTargetGap;
        public float WristTargetAngle;
        public Vector3 ElbowLocal;
        public Vector3 HandLocal;
    }

    /// <summary>The worst flip seen on one arm since the last pose's judgment.</summary>
    readonly float[] armFlip = new float[2];

    /// <summary>The most either joint's roll changed in one rendered frame since the last judgment, degrees: a
    /// forearm roll moves no joint, so <see cref="armFlip"/> cannot see the roll changing side
    /// (<see cref="ArmTwist.Unwrap"/>). The elbow's is the forearm's spin about its own axis
    /// (<see cref="ArmPoseJudge.SpinDegrees"/>, from <see cref="elbowLast"/>): the roll split off about the upper arm
    /// blows up on a folded elbow and read 91 degrees leaving one (#199). The wrist's is its roll's change
    /// (<see cref="rollLast"/>).</summary>
    readonly float[] rollFlip = new float[2];

    /// <summary>Whether the wrist (not the elbow) set <see cref="rollFlip"/>.</summary>
    readonly bool[] rollFlipWrist = new bool[2];
    readonly float[] rollLast = new float[2];
    readonly Quaternion[] elbowLast = new Quaternion[2];
    readonly bool[] rollSeen = new bool[2];
    readonly ArmRead[] armLast = new ArmRead[2];
    readonly float[] shoulderRest = { -1f, -1f };

    /// <summary>The ragdoll's torso and head capsules, read for every judged frame.</summary>
    BodyShapes armShapes;
    readonly BodyShape[] armShapeBuf = new BodyShape[16];
    int armShapeCount;

    IEnumerator ArmPosesStep(string id, Item prefab)
    {
        var c = Character.localCharacter;
        var driver = c != null ? AvatarPoseDriver.Of(c) : null;
        if (!VRSession.Active || driver == null || c.refs.ragdoll == null)
        {
            stepSkip = "flat play, or no pose driver or ragdoll";
            yield break;
        }
        var fails = new List<string>();
        var notes = new List<string>();
        if (!DrawnHands.Drawn)
            fails.Add("hands not drawn in VR: the ragdoll arms are judged instead");
        bool heldLeft = false;
        Item item = null;
        var info = new ItemHoldInfo();
        if (prefab != null)
        {
            yield return GiveAndHold(prefab);
            if (!stepOk)
                yield break;
            item = HeldItem();
            heldLeft = LocalHold.ItemInLeftHand;
            yield return GripTo(heldLeft, 1f, 0.1f);
            if (item == null || !info.Bind(item))
            {
                Fail(
                    "no hold info for the given item: the drawn hand on its grip cannot be judged"
                );
                yield break;
            }
        }
        yield return WaitFor(() => driver.ArmWeight >= 1f, ArmTrackedWait);
        HeadFrame(out var eye, out var forward, out var right);
        // Only the mirrored step centres its grips: vr.501's one-handed forward reach turns the chest 20 degrees after
        // the hand (BodyTurn) and leans it 8 cm aside for the rest of the step, so its single hand keeps the eye's frame.
        armCentred = prefab == null;
        armAside = Vector3.zero;
        bool live = filter != null && filter.Matches(id);
        bool gestures = Emotes.EmotesFeature.Gestures.Value;
        // Raised open hands can wave and a fist can play the thumbs-up (GestureEmotes), and a full-body emote
        // suspends the arms.
        Emotes.EmotesFeature.Gestures.Value = false;
        // sides-lean leans 0.3 m: a lean limit set under that would walk the body under the head at once, and a
        // lean held still past the walk's delay (1.5 s) walks it there too, through the judge, the witness pair or the
        // 4 s dwell, leaving the next poses on a moved body. The scripted hands never move the head otherwise.
        var leanLimit = LocomotionConfig.LeanRadiusSetting;
        float savedLeanLimit = leanLimit?.Value ?? 0f;
        if (leanLimit != null)
            leanLimit.Value = (float)leanLimit.DefaultValue;
        var walk = LocomotionInput.StanceWalkForTrace;
        float savedWalkDelay = walk.Delay;
        walk.Delay = float.PositiveInfinity;
        armFlip[0] = armFlip[1] = 0f;
        rollFlip[0] = rollFlip[1] = 0f;
        rollFlipWrist[0] = rollFlipWrist[1] = false;
        rollSeen[0] = rollSeen[1] = false;
        armShapes = new BodyShapes(c);
        armLast[0] = armLast[1] = default;
        shoulderRest[0] = shoulderRest[1] = -1f;
        var worstFingers = new FingerWorst();
        int judged = 0;
        try
        {
            foreach (var pose in ArmPoseCatalog.All)
            {
                if (prefab != null && !pose.Held)
                    continue;
                if (pose.At.Length() > MaxHandFromEye)
                {
                    fails.Add(pose.Name + ": scripted past a player's reach, not judged");
                    continue;
                }
                var alone = default(ArmRead);
                // Held: the holding hand only. A pose across the body: the right hand, then the left.
                for (int pass = 0; pass < (prefab == null && pose.Alone ? 2 : 1); pass++)
                {
                    bool moveLeft = prefab != null ? heldLeft : !pose.Alone || pass == 1;
                    bool moveRight = prefab != null ? !heldLeft : !pose.Alone || pass == 0;
                    string label =
                        moveLeft && moveRight ? pose.Name : pose.Name + (moveLeft ? "-L" : "-R");
                    yield return ArmSweepTo(
                        c,
                        driver,
                        eye,
                        forward,
                        right,
                        moveLeft ? pose : ArmPoseCatalog.Sides,
                        moveRight ? pose : ArmPoseCatalog.Sides,
                        pose.Stoop,
                        pose.Lean
                    );
                    float settle = Now + ArmPoseSettle;
                    var endOfFrame = new WaitForEndOfFrame();
                    var hip = c.refs.hip != null ? c.refs.hip.Rig : null;
                    // A stoop crouches the body: judged once it stands still, 2 s at most.
                    while (
                        Now < settle
                        || (
                            hip != null
                            && hip.linearVelocity.sqrMagnitude > 0.09f
                            && Now < settle + 2f
                        )
                    )
                    {
                        yield return endOfFrame;
                        TrackFlip(c, driver, true);
                        TrackFlip(c, driver, false);
                    }
                    var l = default(ArmRead);
                    var r = default(ArmRead);
                    for (int i = 0; i < ArmPoseFrames; i++)
                    {
                        yield return endOfFrame;
                        TrackFlip(c, driver, true);
                        TrackFlip(c, driver, false);
                        if (moveLeft)
                            ReadArmPose(c, driver, true, prefab != null ? item : null, info, ref l);
                        if (moveRight)
                            ReadArmPose(
                                c,
                                driver,
                                false,
                                prefab != null ? item : null,
                                info,
                                ref r
                            );
                    }
                    if (moveLeft)
                        LogArmGeom(id, label + ".L", l);
                    if (moveRight)
                        LogArmGeom(id, label + ".R", r);
                    LogArmFrame(id, label, c, eye, forward);
                    var contactL = moveLeft
                        ? LogArmChain(id, label + ".L", c, driver, true)
                        : default;
                    var contactR = moveRight
                        ? LogArmChain(id, label + ".R", c, driver, false)
                        : default;
                    // Turning a front item to the eyes must not carry it off the fist (#199): judged with the pose below.
                    float turnGap =
                        prefab != null
                            ? LogItemHold(id, label, c, driver, heldLeft, item, info)
                            : 0f;
                    bool tracked = driver.ArmWeight >= 1f && !driver.ArmsSuspended;
                    bool still =
                        c.data.isGrounded
                        && (hip == null || hip.linearVelocity.sqrMagnitude <= 0.09f);
                    if (!still)
                        fails.Add(
                            label
                                + ": body moving or off the ground after 2 s, not judged (its elbows would read as flips)"
                        );
                    else if (!tracked)
                        fails.Add(
                            F(
                                $"{label}: arms not tracked (weight {driver.ArmWeight:0.00}, suspended {driver.ArmsSuspended}), not judged"
                            )
                        );
                    else
                    {
                        if (moveLeft)
                            JudgeArmPose(
                                id,
                                label + ".L",
                                l,
                                armFlip[0],
                                rollFlip[0],
                                rollFlipWrist[0],
                                prefab != null,
                                fails,
                                notes
                            );
                        if (moveRight)
                            JudgeArmPose(
                                id,
                                label + ".R",
                                r,
                                armFlip[1],
                                rollFlip[1],
                                rollFlipWrist[1],
                                prefab != null,
                                fails,
                                notes
                            );
                        if (pose.Hangs && moveLeft)
                            JudgeElbowHang(id, label + ".L", l, true, fails);
                        if (pose.Hangs && moveRight)
                            JudgeElbowHang(id, label + ".R", r, false, fails);
                        if (prefab == null && pose.Name == "own-back")
                        {
                            JudgeArmContact(id, label + ".L", contactL, fails);
                            JudgeArmContact(id, label + ".R", contactR, fails);
                        }
                        // Overhead and behind-head deflect past the head and ghost at the base margin already
                        // (#199), so they are left out.
                        if (
                            prefab == null
                            && pose.Name
                                is "face"
                                    or "chest"
                                    or "stomach"
                                    or "tucked"
                                    or "cross-chest"
                                    or "front"
                                    or "hips"
                        )
                        {
                            if (moveLeft)
                                JudgeFrontMargin(id, label + ".L", l, fails);
                            if (moveRight)
                                JudgeFrontMargin(id, label + ".R", r, fails);
                            // Cross-chest stays logged only: whether its ghost may show is a feel call (#199).
                            // The hands close in front of the body ghosting is #424's elbow fold or unfold.
                            if (pose.Name is "face" or "chest" or "stomach" or "tucked")
                            {
                                if (moveLeft)
                                    JudgeFaceGhost(id, label + ".L", l, fails);
                                if (moveRight)
                                    JudgeFaceGhost(id, label + ".R", r, fails);
                            }
                        }
                        if (moveLeft && moveRight)
                            JudgeMirror(id, label, l, r, fails);
                        else if (prefab == null && pass == 1)
                            JudgeMirror(id, pose.Name, l, alone, fails);
                        else
                            alone = r;
                        JudgeFingers(driver.HandRigOf(true), label + " L", fails, ref worstFingers);
                        JudgeFingers(
                            driver.HandRigOf(false),
                            label + " R",
                            fails,
                            ref worstFingers
                        );
                        if (prefab != null)
                        {
                            JudgeHeldCurl(id, label, driver, heldLeft, fails);
                            if (float.IsNaN(turnGap))
                                Plugin.Log.LogInfo(
                                    $"[selftest] judge {id} {label}.item-turn SKIP the hold could not be read (a left hold, or no rig)"
                                );
                            else
                                ArmClause(
                                    id,
                                    label + ".item-turn",
                                    turnGap <= MaxTurnGap,
                                    F(
                                        $"{turnGap:+0.000;-0.000} m farther from the fist than the hold before the front's turn"
                                    ),
                                    F($"{MaxTurnGap:0.00} m"),
                                    fails
                                );
                        }
                        judged++;
                    }
                    armFlip[0] = armFlip[1] = 0f;
                    rollFlip[0] = rollFlip[1] = 0f;
                    rollFlipWrist[0] = rollFlipWrist[1] = false;
                    if (prefab != null && (HeldItem() == null || driver.HeldReleased))
                    {
                        fails.Add(label + ": the item left its hand weld");
                        Conclude(fails, notes);
                        yield break;
                    }
                    Plugin.Log.LogInfo(
                        F(
                            $"[selftest] arm-pose ready {id} {label} (shots {label}-side, {label}-front{(live ? F($", held {ArmPoseLiveDwell:0} s") : "")})"
                        )
                    );
                    yield return Witness(label);
                    // Watched through the dwell: the next sweep's first frame is then one frame after the last read,
                    // not four seconds, and an arm that will not hold still shows on its own pose.
                    for (float until = Now + ArmPoseLiveDwell; live && Now < until; )
                    {
                        yield return endOfFrame;
                        TrackFlip(c, driver, true);
                        TrackFlip(c, driver, false);
                    }
                }
            }
            // Stand up and bring the hands down before the teardown's own rest pose.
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
            Emotes.EmotesFeature.Gestures.Value = gestures;
            if (leanLimit != null)
                leanLimit.Value = savedLeanLimit;
            walk.Delay = savedWalkDelay;
            if (armLeanHead)
                ReleaseHead();
            armLeanHead = false;
            armLean = 0f;
            // The other steps that sweep (WristSkin, ArmDiag) keep the eye's frame.
            armCentred = false;
            armAside = Vector3.zero;
        }
        notes.Add(
            F(
                $"{judged} poses judged{(prefab != null ? " holding " + prefab.name + (heldLeft ? " (left)" : " (right)") : "")}, {fails.Count} clauses failed; fingers' worst turn off a bend axis {worstFingers.Off:0.0} deg; every clause is a [selftest] judge {id} line, every pose a witness pair"
            )
        );
        Conclude(fails, notes);
    }

    /// <summary>Whether the arm sweep scripts the head for a lean (<see cref="ArmPoseSpec.Lean"/>), and how far it
    /// leans now (m).</summary>
    bool armLeanHead;
    float armLean;

    /// <summary>How far the current sweep's grips stand off the eye toward the shoulders' middle, tracking space:
    /// <see cref="ShouldersAside"/> at the sweep's start when <see cref="armCentred"/>. Per sweep: the body can step
    /// 2 cm aside as the lean of sides-lean comes back, and stays there for the poses after it.</summary>
    Vector3 armAside;
    bool armCentred;

    /// <summary>Both scripted hands eased from where they are onto their poses (left mirrored) and the head onto
    /// <paramref name="stoop"/> and <paramref name="lean"/> (forward, the view level, lowered by the bend's own drop),
    /// the elbows watched every frame (<see cref="TrackFlip"/>).</summary>
    IEnumerator ArmSweepTo(
        Character c,
        AvatarPoseDriver driver,
        Vector3 eye,
        Vector3 forward,
        Vector3 right,
        ArmPoseSpec left,
        ArmPoseSpec rightPose,
        float stoop,
        float lean
    )
    {
        float fromLean = armLean;
        var fromL = scriptLeft;
        var fromR = scriptRight;
        float fromStoop = headDrop;
        if (stoop > 0f && headDrop <= 0f)
            stoopFrom = VRInput.HeadPosition.y;
        var endOfFrame = new WaitForEndOfFrame();
        float swept = 0f;
        if (armCentred)
            armAside = ShouldersAside(c, eye, right);
        while (true)
        {
            float t = Mathf.SmoothStep(0f, 1f, swept / ArmPoseSweep);
            float drop = Mathf.Lerp(fromStoop, stoop, t);
            headDrop = drop;
            var at = eye + Vector3.down * drop;
            armLean = Mathf.Lerp(fromLean, lean, t);
            if (armLean > 0f || armLeanHead)
            {
                armLeanHead = true;
                ScriptHead(
                    at + forward * armLean + Vector3.down * LeanDrop(armLean),
                    Quaternion.LookRotation(forward)
                );
            }
            if (t >= 1f && armLean <= 0f && armLeanHead)
            {
                armLeanHead = false;
                ReleaseHead();
            }
            PoseGrip(at + armAside, forward, right, left, true, out var lp, out var lr);
            PoseGrip(at + armAside, forward, right, rightPose, false, out var rp, out var rr);
            scriptLeft.Position = Vector3.Lerp(fromL.Position, lp, t);
            scriptLeft.Rotation = Quaternion.Slerp(fromL.Rotation, lr, t);
            scriptRight.Position = Vector3.Lerp(fromR.Position, rp, t);
            scriptRight.Rotation = Quaternion.Slerp(fromR.Rotation, rr, t);
            yield return endOfFrame;
            swept += SweepFrame();
            TrackFlip(c, driver, true);
            TrackFlip(c, driver, false);
            if (t >= 1f)
                yield break;
        }
    }

    /// <summary>The shoulders' middle off <paramref name="eye"/> along <paramref name="right"/>, tracking space. The eye
    /// stands 1-2.5 cm right of the shoulders in vr.500 (and moves 2 cm in some launches as sides-lean's lean comes
    /// back), so poses mirrored about the eye put the left hand nearer the spine: behind the back it bent its wrist
    /// 8-10 degrees over the best swivel against 3-5 on the right, at a limit of 10 (#199). Zero without a rig or
    /// shoulders.</summary>
    static Vector3 ShouldersAside(Character c, Vector3 eye, Vector3 right)
    {
        var parts = c.refs.ragdoll.partDict;
        var rig = VRRig.Instance;
        if (
            rig == null
            || !parts.TryGetValue(BodypartType.Arm_L, out var armL)
            || !parts.TryGetValue(BodypartType.Arm_R, out var armR)
        )
            return Vector3.zero;
        var between = rig.Origin.InverseTransformPoint(
            0.5f * (armL.transform.position + armR.transform.position)
        );
        return right * Vector3.Dot(between - eye, right);
    }

    /// <summary>arm-frame: the scripted eye in the body frame from the shoulders' middle (as arm-geom), the body's
    /// facing off the poses' forward, the sweep's shift (<see cref="armAside"/>) and what is left of the offset after it,
    /// so a pose read off a body that stands to one side of the head or turned from it shows why.</summary>
    void LogArmFrame(string id, string label, Character c, Vector3 eye, Vector3 forward)
    {
        var parts = c.refs.ragdoll.partDict;
        var rig = VRRig.Instance;
        if (
            rig == null
            || !parts.TryGetValue(BodypartType.Arm_L, out var armL)
            || !parts.TryGetValue(BodypartType.Arm_R, out var armR)
        )
            return;
        var frame = TickFacing(c);
        var between = 0.5f * (armL.transform.position + armR.transform.position);
        var eyeBody = Quaternion.Inverse(frame) * (rig.Origin.TransformPoint(eye) - between);
        float yaw = Vector3.SignedAngle(
            Flat(frame * Vector3.forward),
            Flat(rig.Origin.TransformDirection(forward)),
            Vector3.up
        );
        var right = Vector3.Cross(Vector3.up, forward);
        float off = Vector3.Dot(rig.Origin.InverseTransformPoint(between) - eye - armAside, right);
        Plugin.Log.LogInfo(
            F(
                $"[selftest] arm-frame {id} {label} eye {eyeBody:F3} (body frame, m) poses' forward {yaw:+0.0;-0.0} deg off the body's, grips shifted {Vector3.Dot(armAside, right):+0.000;-0.000} m right of the eye, shoulders' middle {off:+0.000;-0.000} m right of the grips' (tracking)"
            )
        );
    }

    /// <summary>A pose's grip in tracking space for one hand: the left hand mirrors the right across
    /// <paramref name="eye"/> (in vr.500 shifted onto the shoulders' middle, <see cref="ShouldersAside"/>), the roll
    /// turning the other way (as vr.08's wrist rolls).</summary>
    static void PoseGrip(
        Vector3 eye,
        Vector3 forward,
        Vector3 right,
        ArmPoseSpec pose,
        bool left,
        out Vector3 position,
        out Quaternion rotation
    )
    {
        float side = left ? -1f : 1f;
        Vector3 World(Vector3 v) => right * (side * v.x) + Vector3.up * v.y + forward * v.z;
        position = eye + World(pose.At.U());
        rotation =
            HandLook(World(pose.Fingers.U()), World(pose.Thumb.U()))
            * Quaternion.AngleAxis(side * pose.Roll, FingersLocal);
    }

    /// <summary>The <paramref name="left"/> arm as drawn now: the proxies of its shoulder, elbow and wrist.</summary>
    static bool DrawnArm(
        Character c,
        bool left,
        out Bodypart upper,
        out Bodypart fore,
        out Bodypart hand
    )
    {
        var parts = c.refs.ragdoll.partDict;
        fore = hand = null;
        return parts.TryGetValue(left ? BodypartType.Arm_L : BodypartType.Arm_R, out upper)
            && parts.TryGetValue(left ? BodypartType.Elbow_L : BodypartType.Elbow_R, out fore)
            && parts.TryGetValue(left ? BodypartType.Hand_L : BodypartType.Hand_R, out hand);
    }

    /// <summary>One rendered frame of the elbow watch: the worst <see cref="ArmPoseJudge.FlipExcess"/> since the
    /// last judgment. Call at the end of the frame, after <see cref="DrawnHands"/> posed the arm.</summary>
    void TrackFlip(Character c, AvatarPoseDriver driver, bool left)
    {
        int i = left ? 0 : 1;
        var now = default(ArmRead);
        if (DrawnArm(c, left, out var upper, out var fore, out var hand))
        {
            var up = DrawnHands.DrawnBone(upper.transform);
            var mid = DrawnHands.DrawnBone(fore.transform);
            var tip = DrawnHands.DrawnBone(hand.transform);
            now.Ok = true;
            now.Shoulder = up.position;
            now.Elbow = mid.position;
            now.Hand = tip.position;
            var elbow = Quaternion.Inverse(up.rotation) * mid.rotation;
            var along = Quaternion.Inverse(mid.rotation) * (tip.position - mid.position);
            if (
                along.sqrMagnitude > 1e-8f
                && driver.JointAngles(left, false, mid, tip, out float wristRoll, out _)
            )
            {
                if (rollSeen[i])
                {
                    float elbowStep = ArmPoseJudge.SpinDegrees(
                        elbowLast[i].N(),
                        elbow.N(),
                        along.normalized.N()
                    );
                    float wristStep = Mathf.Abs(Mathf.DeltaAngle(rollLast[i], wristRoll));
                    // deltaTime: what this frame's physics ticks simulated, a hitch included.
                    float step = ArmPoseJudge.PerFrame(
                        Mathf.Max(elbowStep, wristStep),
                        Time.deltaTime
                    );
                    if (step > rollFlip[i])
                    {
                        rollFlip[i] = step;
                        rollFlipWrist[i] = wristStep > elbowStep;
                        if (step > ArmPoseJudge.MaxFlipDegrees)
                            Plugin.Log.LogInfo(
                                F(
                                    $"[selftest] roll flip {(left ? "L" : "R")}: wrist {wristStep:0} deg, elbow {elbowStep:0} deg in frame {Time.frameCount} of {Time.deltaTime * 1000f:0} ms"
                                )
                            );
                    }
                }
                elbowLast[i] = elbow;
                rollLast[i] = wristRoll;
                rollSeen[i] = true;
            }
        }
        var was = armLast[i];
        if (was.Ok && now.Ok)
            armFlip[i] = Mathf.Max(
                armFlip[i],
                ArmPoseJudge.FlipExcess(
                    was.Shoulder.N(),
                    was.Elbow.N(),
                    was.Hand.N(),
                    now.Shoulder.N(),
                    now.Elbow.N(),
                    now.Hand.N()
                )
            );
        armLast[i] = now;
    }

    /// <summary>Adds one rendered frame of one arm to <paramref name="s"/>, each clause keeping its worst.</summary>
    void ReadArmPose(
        Character c,
        AvatarPoseDriver driver,
        bool left,
        Item held,
        ItemHoldInfo info,
        ref ArmRead s
    )
    {
        var rig = driver.HandRigOf(left);
        var pose = driver.Pose;
        var parts = c.refs.ragdoll.partDict;
        if (
            rig == null
            || !(left ? pose.HasLeftHand : pose.HasRightHand)
            || !DrawnArm(c, left, out var upper, out var fore, out var hand)
            || !parts.TryGetValue(BodypartType.Arm_L, out var armL)
            || !parts.TryGetValue(BodypartType.Arm_R, out var armR)
        )
            return;
        var up = DrawnHands.DrawnBone(upper.transform);
        var mid = DrawnHands.DrawnBone(fore.transform);
        var tip = DrawnHands.DrawnBone(hand.transform);
        Vector3 shoulder = up.position,
            elbow = mid.position,
            wrist = tip.position;
        var frame = TickFacing(c);
        var toBody = Quaternion.Inverse(frame);
        bool first = s.Count == 0;
        var between = 0.5f * (armL.transform.position + armR.transform.position);
        float upperLength = Vector3.Distance(shoulder, elbow);
        float foreLength = Vector3.Distance(elbow, wrist);
        // The hand's straight-wrist line, what the wrist's bend is read off (the driver weighs the elbow on it too).
        var gripRot = left ? pose.LeftHandRotation : pose.RightHandRotation;
        var fingers = driver.WristLine(left, gripRot);

        // The body's own shapes this frame: the ragdoll's torso capsules, then its head sized to reach the eye.
        armShapeCount = armShapes.Collect(
            armShapeBuf,
            Rig.RigDriver.TryEyeRenderers(c, out var eyeAt) ? eyeAt : null
        );

        // The elbow against the swivel the driver gave the IK (its hint): a FAIL is the IK or ragdoll ignoring it. The
        // stateless choice beside it shows path dependence: a large angle with a small side gap is a near-tie, which the
        // offline replay judges (ArmPoseReplayTests).
        var stateless = ArmSwivel
            .Target(
                shoulder.N(),
                wrist.N(),
                upperLength,
                foreLength,
                fingers.N(),
                (frame * Vector3.right).N(),
                (frame * Vector3.up).N(),
                (frame * Vector3.forward).N(),
                left,
                armShapeBuf,
                armShapeCount,
                driver.ArmMarginOf(left),
                default,
                out float sideGap
            )
            .U();
        s.Stateless = stateless;
        s.SideGap = sideGap;
        if (driver.SwivelInBody(left, out var swivelLocal))
        {
            var swivel = frame * swivelLocal;
            float side = ArmPoseJudge.BendSide(
                shoulder.N(),
                elbow.N(),
                wrist.N(),
                (0.5f * (shoulder + wrist) + swivel * 0.5f).N(),
                out float bend,
                out float poleSin
            );
            bool sideJudged = ArmPoseJudge.BendSideJudged(bend, poleSin);
            s.SideJudged = s.HintCount == 0 ? sideJudged : s.SideJudged && sideJudged;
            s.Side = s.HintCount == 0 ? side : Mathf.Min(s.Side, side);
            s.HintCount++;
            s.Swivel = swivel;
            s.SwivelAngle = Vector3.Angle(
                stateless,
                Vector3.ProjectOnPlane(swivel, wrist - shoulder)
            );
        }
        else
            s.Swivel = Vector3.zero;

        if (driver.JointAngles(left, true, up, mid, out float elbowTwist, out float elbowBend))
        {
            float over = Mathf.Abs(elbowTwist) - ArmPoseJudge.ElbowTwistLimit(elbowBend);
            if (first || over > s.ElbowOver)
            {
                s.ElbowOver = over;
                s.ElbowOverTwist = Mathf.Abs(elbowTwist);
                s.ElbowOverBend = elbowBend;
            }
        }
        else
            s.ElbowOver = float.PositiveInfinity;
        if (driver.JointAngles(left, true, upper.transform, fore.transform, out float real, out _))
            s.ElbowTwist = Mathf.Max(s.ElbowTwist, Mathf.Abs(real));
        if (driver.JointAngles(left, false, mid, tip, out float wristTwist, out float wristSwing))
        {
            s.WristTwist = Mathf.Max(s.WristTwist, Mathf.Abs(wristTwist));
            s.WristSwing = Mathf.Max(s.WristSwing, wristSwing);
        }
        s.WristFloor = Mathf.Max(
            s.WristFloor,
            ArmPoseJudge.LeastWristSwing(
                shoulder.N(),
                wrist.N(),
                upperLength,
                foreLength,
                fingers.N()
            )
        );

        // The hand where the player sees it against where it belongs: an empty hand's grip on its controller (as
        // vr.08's JudgeDrawnHand), a holding hand's bone on the item's grip (as vr.244 and vr.352). The held clause
        // measures, by construction, the point DrawnHands aims the drawn bone at; item-gap judges the item itself.
        float arm =
            Vector3.Distance(upper.transform.position, fore.transform.position)
            + Vector3.Distance(fore.transform.position, hand.transform.position);
        float reach = ArmReach.DrawnReach(arm);
        rig.ControllerToBone(out var lp, out var lr);
        // Where the drawn hand closes on its controller's grip (DrawnHands.Pose's grip at the drawn scale).
        // shortcut: uniform DrawnHands.Factor; switch to DrawnHands.Shrink (per-axis) once fix/hand-proportions merges.
        var fist = tip.position - tip.rotation * (Quaternion.Inverse(lr) * lp) * DrawnHands.Factor;
        bool reached;
        float gap,
            offLine;
        bool clamped = false;
        if (held != null)
        {
            gap = Vector3.Distance(DrawnHandBone(c, left), HeldGripPoint(c, held, info, left));
            offLine = 0f;
            reached = gap <= DrawnGripTolerance;
            float itemGap = ItemSolidGap(held, fist, out int solid);
            s.NoItemSolid |= solid == 0;
            if (solid > 0)
            {
                s.ItemGap = Mathf.Max(s.ItemGap, itemGap);
                // The game's own hold, its hand on Hand_R, off the same colliders: the fist may sit that far.
                float gameGap = ItemSolidGap(
                    held,
                    held.transform.TransformPoint(info.HoldPivot(left)),
                    out _
                );
                s.ItemGapLimit = Mathf.Max(s.ItemGapLimit, ArmPoseJudge.ItemGapLimit(gameGap));
            }
            s.HasFront = info.HasFront;
            if (driver.HeldItemInController(left, out _, out var itemInController))
                s.ItemAngle = Mathf.Max(
                    s.ItemAngle,
                    Quaternion.Angle(
                        tip.rotation * Quaternion.Inverse(lr),
                        held.transform.rotation * Quaternion.Inverse(itemInController)
                    )
                );
            s.ItemCentre = Mathf.Max(s.ItemCentre, Vector3.Distance(held.Center(), fist));
        }
        else
        {
            // An empty hand the driver moved out of the body (BodyClearance.Deflect) or behind the back (BehindBack)
            // belongs where that put it, not on the controller inside the head: the IK target's shift, as the drawn
            // arm's stretch about the shoulder scales it. in-torso and in-head judge where it ended. A hand behind the
            // back also keeps what the reach map took off (behind-back's shifted target is 0.62 m from the shoulder,
            // mapped to 0.54): the drawn arm stretches toward the controller's distance, which is short of the shifted
            // hand's, so it does not undo the map there as it does in front.
            float ragdollReach = Vector3.Distance(
                upper.transform.position,
                hand.transform.position
            );
            float drawnScale =
                ragdollReach > 1e-4f ? Vector3.Distance(shoulder, wrist) / ragdollReach : 1f;
            // The term below makes the expected hand the driver's own target, so bound it on its own: never more than
            // the pull-in ArmReach.Map gives the map's input (arms-6: about 0.08 m at behind-back).
            var mapShift = driver.ReachMapShift(left);
            driver.ReachMapInput(
                left,
                out float mapDistance,
                out float mapArm,
                out float playerReach
            );
            float pullIn = mapDistance - ArmReach.Map(mapDistance, mapArm, playerReach);
            s.MapTerm = Mathf.Max(
                first ? 0f : s.MapTerm,
                driver.BackWeight(left) * mapShift.magnitude
            );
            s.MapPullIn = Mathf.Max(first ? 0f : s.MapPullIn, pullIn);
            s.MapExcess = Mathf.Max(
                first ? float.NegativeInfinity : s.MapExcess,
                mapShift.magnitude - pullIn
            );
            reached = ArmPoseJudge.HandReached(
                shoulder.N(),
                fist.N(),
                (
                    (left ? pose.LeftHandPosition : pose.RightHandPosition)
                    + drawnScale
                        * (
                            driver.DeflectionShift(left)
                            + driver.BackShift(left)
                            + driver.BackWeight(left) * mapShift
                        )
                ).N(),
                reach,
                out gap,
                out offLine,
                out clamped
            );
            if (driver.HandTarget(left, out var aimed, out var aimedRot))
            {
                s.WristTargetGap = Mathf.Max(s.WristTargetGap, Vector3.Distance(wrist, aimed));
                s.WristTargetAngle = Mathf.Max(
                    s.WristTargetAngle,
                    Quaternion.Angle(tip.rotation, aimedRot)
                );
            }
        }
        s.Reached = first ? reached : s.Reached && reached;
        s.Clamped |= clamped;
        s.Gap = Mathf.Max(s.Gap, gap);
        s.OffLine = Mathf.Max(s.OffLine, offLine);

        // The body's own capsules: the forearm and the upper arm from 30% out (the shoulder joint sits in the torso).
        // The head judges the forearm only: the upper arm passes the scout's oversized head by design (ArmsPastBody).
        var outer = shoulder + 0.3f * (elbow - shoulder);
        float torsoDepth = float.NegativeInfinity;
        float headFore = float.NegativeInfinity;
        float headUpper = float.NegativeInfinity;
        float headWrist = float.NegativeInfinity;
        int torsoShapes = 0;
        bool headShape = false;
        for (int k = 0; k < armShapeCount; k++)
        {
            var shape = armShapeBuf[k];
            float foreDepth = BodyClearance.CapsuleDepth(
                elbow.N(),
                wrist.N(),
                shape.A,
                shape.B,
                shape.Radius
            );
            float upperDepth = BodyClearance.CapsuleDepth(
                outer.N(),
                elbow.N(),
                shape.A,
                shape.B,
                shape.Radius
            );
            if (shape.ClearsLine)
            {
                headShape = true;
                headFore = Mathf.Max(headFore, foreDepth);
                headUpper = Mathf.Max(headUpper, upperDepth);
                headWrist = Mathf.Max(
                    headWrist,
                    BodyClearance.CapsuleDepth(wrist.N(), wrist.N(), shape.A, shape.B, shape.Radius)
                );
            }
            else
            {
                torsoShapes++;
                torsoDepth = Mathf.Max(torsoDepth, Mathf.Max(foreDepth, upperDepth));
            }
        }
        s.NoTorso |= torsoShapes == 0;
        // The drawn fist (the grip point; the wrist bone sits 0.07 m up its forearm, ahead with the fingers down and
        // back) against the torso shapes' back surface along the body: behind it (negative) for own-back.
        var level = Vector3.ProjectOnPlane(frame * Vector3.forward, Vector3.up).normalized;
        float backPlane = float.PositiveInfinity;
        for (int k = 0; k < armShapeCount; k++)
        {
            var shape = armShapeBuf[k];
            if (!shape.ClearsLine)
                backPlane = Mathf.Min(
                    backPlane,
                    Mathf.Min(Vector3.Dot(shape.A.U(), level), Vector3.Dot(shape.B.U(), level))
                        - shape.Radius
                );
        }
        float ahead = Vector3.Dot(fist, level) - backPlane;
        s.BackAhead = first ? ahead : Mathf.Max(s.BackAhead, ahead);
        s.Back = driver.BackShift(left).magnitude;
        s.BackWeight = driver.BackWeight(left);
        s.LineOff = Vector3.Angle(fingers, gripRot * GripFrame.Fingers.U());
        s.NoHead |= !headShape;
        s.Torso = Mathf.Max(first ? float.NegativeInfinity : s.Torso, torsoDepth);
        s.Head = Mathf.Max(first ? float.NegativeInfinity : s.Head, headFore);
        s.HeadUpper = Mathf.Max(first ? float.NegativeInfinity : s.HeadUpper, headUpper);
        s.HeadWrist = Mathf.Max(first ? float.NegativeInfinity : s.HeadWrist, headWrist);

        // arm-geom: the last frame in the body's axes from the shoulders' middle.
        s.GeomShoulder = toBody * (shoulder - between);
        s.GeomElbow = toBody * (elbow - between);
        s.GeomHand = toBody * (wrist - between);
        s.GeomStateless = toBody * stateless;
        s.GeomSwivel = toBody * s.Swivel;
        s.GeomInverse = toBody;
        s.GeomOrigin = between;
        s.Deflect = driver.Deflection(left);
        s.Margin = Mathf.Max(s.Margin, driver.ArmMarginOf(left));
        if (driver.ReachGap(left, out float ghost))
            s.Ghost = Mathf.Max(s.Ghost, ghost);
        else
            s.NoReachGap = true;

        // The ragdoll under the drawing: bones torn longer than their rest length, a shoulder off its torso.
        var rest = RestLengths(c, upper, fore, hand);
        float stretch = Mathf.Max(
            Vector3.Distance(fore.transform.position, hand.transform.position) / rest.x,
            Vector3.Distance(upper.transform.position, fore.transform.position) / rest.y
        );
        if (!float.IsNaN(stretch))
            s.Stretch = Mathf.Max(s.Stretch, stretch);
        float ragdoll = Vector3.Distance(upper.transform.position, hand.transform.position);
        if (ragdoll > 1e-4f)
            s.Drawn = Mathf.Max(s.Drawn, Vector3.Distance(shoulder, wrist) / ragdoll);
        if (parts.TryGetValue(BodypartType.Torso, out var torso))
        {
            float off = Vector3.Distance(upper.transform.position, torso.transform.position);
            ref float was = ref shoulderRest[left ? 0 : 1];
            if (was < 0f)
                was = off;
            s.Pop = Mathf.Max(s.Pop, Mathf.Abs(off - was));
        }

        // For the mirror: in the shoulders' own frame (x out to the right shoulder), so a body turned under the
        // head does not read as an asymmetry.
        var across = armR.transform.position - armL.transform.position;
        across.y = 0f;
        if (across.sqrMagnitude > 1e-6f)
        {
            var x = across.normalized;
            var z = Vector3.Cross(x, Vector3.up);
            Vector3 Local(Vector3 p) =>
                new(Vector3.Dot(p - between, x), p.y - between.y, Vector3.Dot(p - between, z));
            s.ElbowLocal = Local(elbow);
            s.HandLocal = Local(wrist);
        }
        s.Count++;
    }

    static void ArmClause(
        string id,
        string key,
        bool ok,
        string value,
        string limit,
        List<string> fails
    )
    {
        Plugin.Log.LogInfo(
            $"[selftest] judge {id} {key} {(ok ? "PASS" : "FAIL")} {value} limit {limit}"
        );
        if (!ok)
            fails.Add($"{key} {value} limit {limit}");
    }

    /// <summary>Whether the drawn arm's forearm runs back to its hand (<see cref="ArmPoseJudge.FoldedBack"/>).</summary>
    static bool FoldedBack(ArmRead s) =>
        ArmPoseJudge.FoldedBack(
            Vector3.Distance(s.GeomShoulder, s.GeomElbow),
            Vector3.Distance(s.GeomElbow, s.GeomHand),
            Vector3.Distance(s.GeomShoulder, s.GeomHand)
        );

    /// <summary>With the hands near the body the elbow hangs (<see cref="ArmPoseSpec.Hangs"/>, #424): not over both its
    /// hand and its shoulder, and not swung out to the side of an arm open enough to let it hang.</summary>
    static void JudgeElbowHang(string id, string name, ArmRead s, bool left, List<string> fails)
    {
        if (s.Count == 0)
            return;
        System.Numerics.Vector3 shoulder = s.GeomShoulder.N(),
            elbow = s.GeomElbow.N(),
            hand = s.GeomHand.N();
        var up = System.Numerics.Vector3.UnitY;
        float over = ArmPoseJudge.ElbowOver(shoulder, elbow, hand, up);
        float hang = ArmPoseJudge.SwivelDegrees(
            shoulder,
            elbow,
            hand,
            System.Numerics.Vector3.UnitX,
            up,
            left
        );
        bool folded = FoldedBack(s);
        ArmClause(
            id,
            name + ".elbow-hang",
            over <= ArmPoseJudge.MaxElbowOver
                && (folded || !(Mathf.Abs(hang) > ArmPoseJudge.MaxHangDegrees)),
            F(
                $"{over:+0.000;-0.000} m over the higher of hand and shoulder, {hang:0} deg round from straight under the arm{(folded ? " (not judged: the forearm runs back to the hand)" : "")}"
            ),
            F($"{ArmPoseJudge.MaxElbowOver:0.00} m and {ArmPoseJudge.MaxHangDegrees:0} deg"),
            fails
        );
    }

    static void JudgeArmPose(
        string id,
        string name,
        ArmRead s,
        float flip,
        float roll,
        bool rollWrist,
        bool held,
        List<string> fails,
        List<string> notes
    )
    {
        if (s.Count == 0)
        {
            fails.Add(name + ": arm not read (no tracked hand, hand rig or arm bodyparts)");
            return;
        }
        // The elbow on the side of the driver's swivel (the hint the IK got); where that lies along the arm only the
        // flip clause judges it.
        string choice = F(
            $"stateless choice {s.SwivelAngle:0} deg off the driver's, sideGap {s.SideGap:0.00}"
        );
        if (s.HintCount == 0)
            ArmClause(
                id,
                name + ".elbow-side",
                false,
                "the driver's elbow hint was never on while the arm was tracked",
                "on",
                fails
            );
        else if (s.HintCount < s.Count)
        {
            notes.Add(name + ".elbow-side not judged: the driver's elbow hint was off");
            Plugin.Log.LogInfo(
                $"[selftest] judge {id} {name}.elbow-side SKIP the driver's elbow hint was off"
            );
        }
        else if (s.SideJudged)
            ArmClause(
                id,
                name + ".elbow-side",
                s.Side >= 0f,
                F($"{s.Side:0.00} against the driver's swivel ({choice})"),
                ">= 0",
                fails
            );
        else
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] judge {id} {name}.elbow-side SKIP {s.Side:0.00} straight arm or swivel along the arm ({choice})"
                )
            );
        ArmClause(
            id,
            name + ".elbow-flip",
            flip <= ArmPoseJudge.MaxFlipDegrees,
            F($"{flip:0} deg"),
            F($"{ArmPoseJudge.MaxFlipDegrees:0} deg a frame over the arm's own turn"),
            fails
        );
        // A roll that changes side winds the arm round in one frame; the sweep's own roll is under 10 degrees a frame.
        ArmClause(
            id,
            name + ".roll-flip",
            roll <= ArmPoseJudge.MaxFlipDegrees,
            F($"{roll:0} deg ({(rollWrist ? "wrist" : "elbow")})"),
            F($"{ArmPoseJudge.MaxFlipDegrees:0} deg a frame"),
            fails
        );
        ArmClause(
            id,
            name + ".elbow-twist",
            s.ElbowOver <= 0f,
            F($"{s.ElbowOverTwist:0} deg at a bend of {s.ElbowOverBend:0}"),
            F($"{ArmPoseJudge.ElbowTwistLimit(s.ElbowOverBend):0} deg"),
            fails
        );
        ArmClause(
            id,
            name + ".wrist-twist",
            s.WristTwist <= ArmPoseJudge.MaxTwistDegrees,
            F($"{s.WristTwist:0} deg"),
            F($"{ArmPoseJudge.MaxTwistDegrees:0} deg"),
            fails
        );
        // Where no swivel brings the wrist under the limit (behind-head on the scout), the floor plus its slack.
        float slack = ArmPoseJudge.WristFloorSlack;
        // The larger margin is only on behind the back (BodyClearance.MarginBehind).
        if (s.Margin > ArmSwivel.ClearMargin + 1e-3f)
            slack = ArmPoseJudge.HeldWristFloorSlack;
        else if (FoldedBack(s))
            slack = ArmPoseJudge.FoldedWristFloorSlack;
        else if (held)
            slack = ArmPoseJudge.HeldWristFloorSlack;
        float wristLimit = ArmPoseJudge.WristLimit(s.WristFloor, slack);
        ArmClause(
            id,
            name + ".wrist-bend",
            s.WristSwing <= wristLimit,
            F($"{s.WristSwing:0} deg (least any swivel gives {s.WristFloor:0})"),
            F($"{wristLimit:0} deg"),
            fails
        );
        ArmClause(
            id,
            name + ".hand",
            s.Reached,
            held
                ? F($"{s.Gap:0.000} m off the item's grip")
                : F(
                    $"{s.Gap:0.000} m off its controller as moved out of the body (deflected {s.Deflect:0.000} m, drawn arm x{s.Drawn:0.00}), {s.OffLine:0} deg off its line, past the drawn reach {s.Clamped}; wrist bone {s.WristTargetGap:0.000} m and {s.WristTargetAngle:0} deg off the driver's IK target"
                ),
            held
                ? F($"{DrawnGripTolerance:0.00} m")
                : F(
                    $"{ArmPoseJudge.MaxHandGap:0.00} m, or past the reach within {ArmPoseJudge.MaxOffLineDegrees:0} deg and {ArmPoseJudge.ClampShare:0.0} of it"
                ),
            fails
        );
        // A missing shape fails: an arm judged against no body would always pass.
        ArmClause(
            id,
            name + ".in-torso",
            !s.NoTorso && s.Torso <= ArmPoseJudge.MaxDepth,
            s.NoTorso ? "no rig capsule found under Hip, Mid or Torso" : F($"{s.Torso:0.000} m"),
            F($"{ArmPoseJudge.MaxDepth:0.00} m"),
            fails
        );
        // The forearm only: the upper arm passes the scout's oversized head by design (ArmsPastBody) and is logged.
        // An item held overhead stays on its controller, so its straight arm passes the head too (the maintainer's
        // choice, #199): there only the wrist has to come out clear.
        bool pastHead = held && name.StartsWith("overhead", System.StringComparison.Ordinal);
        ArmClause(
            id,
            name + ".in-head",
            !s.NoHead && (pastHead ? s.HeadWrist : s.Head) <= ArmPoseJudge.MaxDepth,
            s.NoHead ? "no rig capsule found under Head"
                : pastHead
                    ? F(
                        $"wrist {s.HeadWrist:0.000} m (forearm {s.Head:0.000} m, upper arm {s.HeadUpper:0.000} m, not judged)"
                    )
                : F($"forearm {s.Head:0.000} m (upper arm {s.HeadUpper:0.000} m, not judged)"),
            F($"{ArmPoseJudge.MaxDepth:0.00} m"),
            fails
        );
        // The item in the fist, not the bone DrawnHands aims at the grip: an item that swung off the palm (a front
        // turned about the wrist bone did, #199) leaves the hand clause green. Judged against the game's own hold, so
        // an item whose Hand_R sits off its body (the Compass, 0.139 m) is not held to a tighter fist than the game's.
        if (held)
            ArmClause(
                id,
                name + ".item-gap",
                !s.NoItemSolid && s.ItemGap <= s.ItemGapLimit,
                s.NoItemSolid
                    ? "no enabled solid collider on the held item"
                    : F(
                        $"{s.ItemGap:0.000} m fist to the item's colliders (drawn bone {s.Gap:0.000} m off its grip (HeldGripBone), front {s.HasFront}, hand and item {s.ItemAngle:0} deg apart in their controller, item centre {s.ItemCentre:0.000} m off the fist)"
                    ),
                F($"{s.ItemGapLimit:0.000} m, the game's own hold"),
                fails
            );
        // Leaning forward with the hands at the sides: 0.3 m behind the head and out of view, yet not behind the
        // back, so not shifted (BehindBack.Depth, #199). The T-pose a little back: out past the shoulder, so not
        // shifted either (BehindBack.Aside, #381; without it 0.25 m at weight 0.74 in the Core replay).
        if (
            name.StartsWith("sides-lean.", System.StringComparison.Ordinal)
            || name.StartsWith("t-pose.", System.StringComparison.Ordinal)
        )
            ArmClause(
                id,
                name + ".no-back-shift",
                s.Back <= MaxLeanBackShift,
                F($"shifted back and down {s.Back:0.000} m (weight {s.BackWeight:0.00})"),
                F($"{MaxLeanBackShift:0.00} m"),
                fails
            );
        // The player's hands behind their own back are drawn behind the scout's (BehindBack, #199).
        if (name.StartsWith("own-back.", System.StringComparison.Ordinal))
            ArmClause(
                id,
                name + ".behind-back",
                s.BackAhead < 0f,
                F(
                    $"hand {s.BackAhead:0.000} m ahead of the torso's back (shifted back and down {s.Back:0.000} m, weight {s.BackWeight:0.00})"
                ),
                "< 0 m",
                fails
            );
        // The hand clause expects the reach map's pull-in behind the back (above): a term past what the map gives
        // would hide a hand drawn off its place.
        if (
            !held
            && (
                name.StartsWith("own-back.", System.StringComparison.Ordinal)
                || name.StartsWith("behind-back.", System.StringComparison.Ordinal)
            )
        )
            ArmClause(
                id,
                name + ".reach-map",
                s.MapExcess <= MaxMapExcess,
                F(
                    $"term {s.MapTerm:0.000} m in the hand's expected place, map shift {s.MapExcess:+0.000;-0.000} m past ArmReach.Map's pull-in {s.MapPullIn:0.000} m"
                ),
                F($"{MaxMapExcess:0.000} m past the pull-in"),
                fails
            );
        ArmClause(
            id,
            name + ".stretch",
            s.Stretch <= MaxArmStretch,
            F($"ragdoll bones x{s.Stretch:0.00} (drawn arm x{s.Drawn:0.00})"),
            F($"x{MaxArmStretch:0.00}"),
            fails
        );
        ArmClause(
            id,
            name + ".shoulder",
            s.Pop <= MaxShoulderPop,
            F($"{s.Pop:0.000} m off its place on the torso"),
            F($"{MaxShoulderPop:0.00} m"),
            fails
        );
    }

    /// <summary>The own-back arm against the body (#199): the forearm's colliders off Mid and Hip with no overlap, and
    /// both bones on their animated rotation. The contact distance and the design clearance are printed, not judged:
    /// a resting arm that only touches shows in the log, and <c>ragdoll-follow</c> proves the arm follows.</summary>
    void JudgeArmContact(string id, string name, ArmContact a, List<string> fails)
    {
        ArmClause(
            id,
            name + ".forearm-gap",
            a.Colliders > 0 && !a.Overlap && a.ForearmGap > 0f,
            a.Colliders == 0
                ? "no collider pair between the forearm and Mid or Hip, or the arm was not read"
                : F(
                    $"{a.ForearmGap:0.000} m off Mid/Hip, overlap {a.Overlap} ({a.OverlapDepth:0.000} m), contact distance {a.ContactDistance:0.000} m, design clearance {armShapes.ArmMargin - armShapes.ArmRadius:0.000} m"
                ),
            "no overlap, gap > 0 m",
            fails
        );
        ArmClause(
            id,
            name + ".ragdoll-follow",
            a.Animated && a.UpperOff <= MaxRagdollOff && a.ForeOff <= MaxRagdollOff,
            a.Animated
                ? F(
                    $"upper arm {a.UpperOff:0.0} deg, forearm {a.ForeOff:0.0} deg off their animated rotation"
                )
                : "no animated rotation read (arm unread, or Bodypart.targetForward/targetUp missing)",
            F($"{MaxRagdollOff:0} deg"),
            fails
        );
    }

    /// <summary>An empty hand at a chest or face pose gets no ghost from the arm's own thickness: the driver clears
    /// the body there by <see cref="ArmSwivel.ClearMargin"/> alone (<see cref="BodyClearance.MarginBehind"/>), as
    /// before the arm collider's margin moved cross-chest and face hands 0.05 m further out (#199). The value gives
    /// the reach gap the ghost fades on, judged for face alone (<see cref="JudgeFaceGhost"/>): a hand the base margin
    /// itself moves <see cref="GhostFade.Enter"/> off its controller shows its ghost by design, and cross-chest read
    /// 0.04-0.08 m run to run before that margin.</summary>
    static void JudgeFrontMargin(string id, string name, ArmRead s, List<string> fails) =>
        ArmClause(
            id,
            name + ".front-margin",
            !s.NoReachGap && s.Count > 0 && s.Margin <= ArmSwivel.ClearMargin + 1e-4f,
            s.NoReachGap || s.Count == 0
                ? "no reach gap"
                : F(
                    $"arm margin {s.Margin:0.000} m; reach gap {s.Ghost:0.000} m (deflected {s.Deflect:0.000} m), the ghost {(s.Ghost < GhostFade.Enter ? "hidden" : "shows the hand off its controller")}"
                ),
            F($"the base margin, {ArmSwivel.ClearMargin:0.00} m"),
            fails
        );

    /// <summary>vr.500: most an empty face hand's reach gap may peak at, metres. The base margin should never deflect
    /// it into a ghost, but its peak read 0.031-0.050 m against <see cref="GhostFade.Enter"/>'s 0.05, so the limit
    /// adds about half that 0.019 m spread: a peak just past Enter is tolerated (the ghost also needs the
    /// gap to last), the 0.08-0.13 m deflection of the arm collider's margin in front is not (#199).</summary>
    const float MaxFaceReachGap = GhostFade.Enter + 0.01f;

    /// <summary>An empty hand at <c>face</c>, or close in front of the body (<c>chest</c>, <c>stomach</c>, <c>tucked</c>, #424), shows no ghost: its peak <see cref="AvatarPoseDriver.ReachGap(bool,
    /// out float)"/> over the judged frames stays within <see cref="MaxFaceReachGap"/> (#199).</summary>
    static void JudgeFaceGhost(string id, string name, ArmRead s, List<string> fails) =>
        ArmClause(
            id,
            name + ".no-ghost",
            !s.NoReachGap && s.Count > 0 && s.Ghost <= MaxFaceReachGap,
            s.NoReachGap || s.Count == 0
                ? "no reach gap"
                : F(
                    $"reach gap {s.Ghost:0.000} m (deflected {s.Deflect:0.000} m), {GhostCause(s)}"
                ),
            F($"{MaxFaceReachGap:0.00} m (the ghost's {GhostFade.Enter:0.00} m and 0.01 m)"),
            fails
        );

    /// <summary>The drawn arm's fold and reach against the shut fold, and what a ghost there points at (#424): the
    /// unfold pushing a hand nearer the shoulder than the elbow folds, or the torso deflection.</summary>
    static string GhostCause(ArmRead s)
    {
        float upper = (s.GeomElbow - s.GeomShoulder).magnitude;
        float fore = (s.GeomHand - s.GeomElbow).magnitude;
        float reach = (s.GeomHand - s.GeomShoulder).magnitude;
        float least = BodyClearance.MinReach(upper, fore);
        float fold = 180f - Vector3.Angle(s.GeomShoulder - s.GeomElbow, s.GeomHand - s.GeomElbow);
        string cause =
            fold >= 135f || reach <= least + 0.01f ? "the unfold (BodyClearance.Unfold)"
            : s.Deflect > 0.05f ? "the torso deflection (BodyClearance.Deflect)"
            : "neither the unfold nor the deflection";
        return F(
            $"fold {fold:0} deg, reach {reach:0.000} m against MinReach {least:0.000} m: {cause}"
        );
    }

    /// <summary>Least distance (m) from <paramref name="p"/> to the item's enabled solid colliders (0 inside one), and
    /// how many there were: none reads as a failure, not as a gap of 0. A held item keeps its colliders enabled and
    /// solid (Item.cs:780, <c>SetColliders(enabled: true, isTrigger: false, excludeLayer: true)</c>).</summary>
    static float ItemSolidGap(Item item, Vector3 p, out int solid) =>
        ItemSolidGap(item, p, out solid, out _);

    /// <summary>As above, with the nearest point of those colliders (<paramref name="p"/> when there are none).</summary>
    static float ItemSolidGap(Item item, Vector3 p, out int solid, out Vector3 nearest)
    {
        float best = float.PositiveInfinity;
        solid = 0;
        nearest = p;
        if (item.colliders == null)
            return best;
        foreach (var col in item.colliders)
        {
            if (col == null || !col.enabled || col.isTrigger || !col.gameObject.activeInHierarchy)
                continue;
            solid++;
            // A concave mesh has no closest-point query (ClosestPoint returns the point itself, a false 0): its bounds
            // stand in.
            var q = col is MeshCollider { convex: false }
                ? col.bounds.ClosestPoint(p)
                : col.ClosestPoint(p);
            float d = Vector3.Distance(q, p);
            if (d < best)
            {
                best = d;
                nearest = q;
            }
        }
        return best;
    }

    /// <summary>One <c>[selftest] arm-geom</c> line for an arm's pose: shoulder, elbow and hand in the body frame from
    /// the shoulders' middle, the stateless and the driver's elbow directions, the angle and side gap between them, the
    /// empty hand's deflection, the shapes' radii and ends in the same frame (whether the shoulder sits inside the
    /// torso decides how <see cref="BodyClearance.Deflect"/> clears it) and the rig capsules each body part gave (one or
    /// two each; many more means the collection took a nested limb's).</summary>
    void LogArmGeom(string id, string name, ArmRead s)
    {
        if (s.Count == 0)
            return;
        var radii = new System.Text.StringBuilder();
        float head = 0f;
        for (int k = 0; k < armShapeCount; k++)
        {
            if (armShapeBuf[k].ClearsLine)
                head = armShapeBuf[k].Radius;
            else
                radii
                    .Append(radii.Length > 0 ? "," : "")
                    .Append(F($"{armShapeBuf[k].Radius:0.000}"));
        }
        var ends = new System.Text.StringBuilder();
        for (int k = 0; k < armShapeCount; k++)
        {
            var shape = armShapeBuf[k];
            ends.Append(ends.Length > 0 ? " " : "")
                .Append(
                    F(
                        $"{s.GeomInverse * (shape.A.U() - s.GeomOrigin):F3}-{s.GeomInverse * (shape.B.U() - s.GeomOrigin):F3}"
                    )
                );
        }
        Plugin.Log.LogInfo(
            F(
                $"[selftest] arm-geom {id} {name} shoulder {s.GeomShoulder:F3} elbow {s.GeomElbow:F3} hand {s.GeomHand:F3} (body frame, m) reach {(s.GeomHand - s.GeomShoulder).magnitude:0.000} m fold {180f - Vector3.Angle(s.GeomShoulder - s.GeomElbow, s.GeomHand - s.GeomElbow):0} deg stateless-dir {s.GeomStateless:F2} driver-dir {s.GeomSwivel:F2} angle {s.SwivelAngle:0} deg sideGap {s.SideGap:0.00} deflect {s.Deflect:0.000} m back {s.Back:0.000} m weight {s.BackWeight:0.00} wrist-line {s.LineOff:0} deg off the fingers torso-radii {(radii.Length > 0 ? radii.ToString() : "none")} head-radius {head:0.000} shape-ends {(ends.Length > 0 ? ends.ToString() : "none")} parts hip={armShapes.Count(BodypartType.Hip)} mid={armShapes.Count(BodypartType.Mid)} torso={armShapes.Count(BodypartType.Torso)} head={armShapes.Count(BodypartType.Head)} arm-radius {armShapes.ArmRadius:0.000} arm-offset {armShapes.ArmOffset:0.000} body-offset {armShapes.BodyOffset:0.000} arm-margin-raw {armShapes.ArmRadius + armShapes.ArmOffset + armShapes.BodyOffset:0.000} arm-margin {armShapes.ArmMargin:0.000} arm-margin-here {s.Margin:0.000}"
            )
        );
    }

    /// <summary>The two arms of a mirrored pose against each other: the elbows once mirrored (over the hands' own
    /// difference, which is the script's or the body's turn, not the arm's) and each joint's roll.</summary>
    static void JudgeMirror(string id, string name, ArmRead l, ArmRead r, List<string> fails)
    {
        if (l.Count == 0 || r.Count == 0)
            return;
        var x = System.Numerics.Vector3.UnitX;
        float hands = ArmPoseJudge.MirrorError(l.HandLocal.N(), r.HandLocal.N(), default, x);
        float elbows = ArmPoseJudge.MirrorError(l.ElbowLocal.N(), r.ElbowLocal.N(), default, x);
        ArmClause(
            id,
            name + ".mirror-elbow",
            elbows <= ArmPoseJudge.MaxMirror + hands,
            F($"{elbows:0.000} m (hands {hands:0.000} m)"),
            F($"{ArmPoseJudge.MaxMirror:0.00} m over the hands'"),
            fails
        );
        float twist = Mathf.Max(
            Mathf.Abs(l.ElbowTwist - r.ElbowTwist),
            Mathf.Abs(l.WristTwist - r.WristTwist)
        );
        // On the shorter arm: the same error turns it further.
        float twistLimit = ArmPoseJudge.MirrorTwistLimit(
            hands,
            Mathf.Min(
                (l.GeomHand - l.GeomShoulder).magnitude,
                (r.GeomHand - r.GeomShoulder).magnitude
            )
        );
        ArmClause(
            id,
            name + ".mirror-twist",
            twist <= twistLimit,
            F($"{twist:0} deg"),
            F(
                $"{twistLimit:0} deg ({ArmPoseJudge.MaxMirrorTwist:0} over the angle the hands' {hands:0.000} m spans at the shoulder)"
            ),
            fails
        );
    }

    /// <summary>The holding hand's fingers are drawn closed on the item, not in the free hand's open pose.</summary>
    static void JudgeHeldCurl(
        string id,
        string name,
        AvatarPoseDriver driver,
        bool left,
        List<string> fails
    )
    {
        var rig = driver.HandRigOf(left);
        if (rig == null || !rig.HasFingers)
            return;
        var drawn = rig.Drawn;
        float least = 1f;
        for (int f = 1; f < FingerCurls.Count; f++)
            least = Mathf.Min(least, drawn[f]);
        ArmClause(
            id,
            name + (left ? ".L" : ".R") + ".held-curl",
            least >= MinHeldCurl,
            F($"{least:0.00}"),
            F($">= {MinHeldCurl:0.00}"),
            fails
        );
    }
}
