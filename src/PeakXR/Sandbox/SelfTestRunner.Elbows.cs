using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.VR;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>
/// The elbow watch: where both drawn elbows go on every rendered frame of the steps that move the body
/// (<see cref="ElbowSteps"/>), which vr.500 cannot say: it judges poses held still, and its <c>elbow-side</c> clause
/// compares the arm with the driver's own choice, not with where an elbow belongs. Each frame of each arm is a line of
/// <c>elbows.csv</c> beside the screenshots, in the body's frame so a turning body is not a turning elbow, and each
/// phase of a step one <c>[selftest] elbow</c> line with its worst numbers. With
/// <see cref="SelfTestFeature.ElbowShotsFlag"/> the witness camera also follows the body through every movement.
/// <c>vr.655-elbow-moves</c> adds the movements no other step makes.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The steps watched: stick walk, room walk, sprint with arm swings, the sprint jump, crouch walk, jump,
    /// landing, fall and catch, wall, rope, throw, smooth turn, the book in both hands on a room step, the pose sweep
    /// and the movements of its own.</summary>
    static readonly HashSet<string> ElbowSteps = new(StringComparer.Ordinal)
    {
        "vr.13-throw",
        "vr.15-climb",
        "vr.16b-smooth-turn",
        "vr.41-arm-swing-sprint",
        "vr.42-rope-hand-over-hand",
        "vr.51b-falling-catch",
        "vr.143-crouch-walk",
        "vr.144-jump",
        "vr.145-landing",
        "vr.257-arm-swing-jump",
        "vr.395-walk-forward-stick",
        "vr.396-walk-forward-room",
        "vr.500-arm-poses",
        "vr.628-step-hands",
        ElbowMovesId,
    };

    const string ElbowMovesId = "vr.655-elbow-moves";

    /// <summary>The table of every watched frame, next to the shots (a run's collector takes the folder).</summary>
    const string ElbowCsv = "elbows.csv";

    /// <summary>Seconds between two pictures of a movement: 15 a second gives a sprint's 0.6 s swing nine.</summary>
    const float ElbowShotEvery = 1f / 15f;

    /// <summary>Body or hand speed (m/s) over which a movement is being made, and how long it is filmed after.</summary>
    const float ElbowMoving = 0.3f;
    const float ElbowShotTail = 0.3f;

    /// <summary>One arm's joints as drawn in one frame, in the body's frame from the shoulders' middle.</summary>
    struct ElbowRead
    {
        public bool Ok;
        public Vector3 Shoulder;
        public Vector3 Elbow;
        public Vector3 Hand;
    }

    /// <summary>What one phase of a step adds up to for one arm.</summary>
    sealed class ElbowWorst
    {
        public int Frames;
        public int Straight;
        public int Sided;
        public int Over;
        public float SwivelLeast = float.PositiveInfinity;
        public float SwivelMost = float.NegativeInfinity;
        public float Trunk = float.NegativeInfinity;
        public float Head = float.NegativeInfinity;
        public float Excess = float.NegativeInfinity;
        public float ExcessStep;
        public int ExcessFrame;
        public int TrunkFrame;
        public float OffDriver;
        public float OffPose;
        public float FoldMost;

        /// <summary>The most the two elbows missed each other's mirror image by, past the hands' own miss (m).</summary>
        public float Mirror = float.NegativeInfinity;
        public float MirrorEnd;
    }

    /// <summary>The step watched now, null outside one.</summary>
    string elbowWatch;

    /// <summary>The movement a step says it is making; without one the body's own state names the phase.</summary>
    string elbowPhase;
    readonly Dictionary<string, ElbowWorst> elbowWorst = new(StringComparer.Ordinal);
    readonly ElbowRead[] elbowReads = new ElbowRead[2];
    readonly StringBuilder elbowCsv = new();
    readonly BodyShape[] elbowShapeBuf = new BodyShape[16];
    BodyShapes elbowShapes;
    Character elbowOf;
    float elbowTick;
    float elbowShotAt;
    float elbowMoveAt;
    int elbowShots;
    int elbowFrames;

    /// <summary>What the watch itself took, pictures left out: it runs inside other steps' timings.</summary>
    readonly System.Diagnostics.Stopwatch elbowCost = new();
    Vector3 elbowForward;

    void BeginElbows(string id)
    {
        if (!ElbowSteps.Contains(id) || !VRSession.Active || shotDir == null)
            return;
        elbowWatch = id;
        elbowPhase = null;
        elbowWorst.Clear();
        elbowReads[0] = elbowReads[1] = default;
        elbowCsv.Clear();
        elbowOf = null;
        elbowMoveAt = float.NegativeInfinity;
        elbowShotAt = 0f;
        elbowShots = elbowFrames = 0;
        elbowCost.Reset();
        // Pictures by daylight: the clock runs on through the steps, and half a run's were at night.
        if (SelfTestFeature.ElbowShots && DayNightManager.instance != null)
            DayNightManager.instance.setTimeOfDay(PerfHour);
        StartCoroutine(WatchElbows(id));
    }

    /// <summary>Ends the watch with its lines and table: before the verdict, so a step that failed still leaves them.</summary>
    void EndElbows()
    {
        if (elbowWatch == null)
            return;
        if (elbowFrames > 0)
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] elbow {elbowWatch} watched {elbowFrames} frames at {elbowCost.Elapsed.TotalMilliseconds / elbowFrames:0.00} ms each"
                )
            );
        foreach (var pair in elbowWorst)
        {
            var w = pair.Value;
            string swivel =
                w.Sided > 0
                    ? F(
                        $"hangs {w.SwivelLeast:0}..{w.SwivelMost:0} deg round the arm (0 under it, 90 out, 180 over), over it in {100f * w.Over / w.Sided:0} % of {w.Sided} frames"
                    )
                    : "never had a side";
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] elbow {elbowWatch} {pair.Key}: {w.Frames} frames, {100f * w.Straight / w.Frames:0} % straight, folds up to {w.FoldMost:0} deg; {swivel}; depth in the trunk {w.Trunk:0.000} m (frame {w.TrunkFrame}), in the head {w.Head:0.000} m; worst turn {w.ExcessStep:0} deg in a frame, {w.Excess:0} over the follower's rate (frame {w.ExcessFrame}); {w.OffDriver:0} deg off the driver's side, upper arm {w.OffPose:0} deg off its pose"
                )
            );
        }
        try
        {
            var path = Path.Combine(shotDir, ElbowCsv);
            if (!File.Exists(path))
                File.WriteAllText(
                    path,
                    "step,phase,state,frame,t,dt,ticks,arm,speed,hand_speed,swivel,fold,trunk,head,turn,excess,off_driver,off_pose,sx,sy,sz,ex,ey,ez,hx,hy,hz,tx,ty,tz,body_behind\n"
                );
            File.AppendAllText(path, elbowCsv.ToString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Plugin.Log.LogWarning(UserPath.Redact($"[selftest] no elbow table: {e.Message}"));
        }
        elbowWatch = null;
        elbowPhase = null;
    }

    /// <summary>At the end of each frame, once <see cref="DrawnHands"/> posed the arms the eyes were drawn with.</summary>
    IEnumerator WatchElbows(string id)
    {
        var endOfFrame = new WaitForEndOfFrame();
        while (elbowWatch == id)
        {
            yield return endOfFrame;
            var c = Character.localCharacter;
            var driver = c != null ? AvatarPoseDriver.Of(c) : null;
            if (
                elbowWatch != id
                || driver == null
                || c.refs.ragdoll == null
                || driver.ArmWeight < 1f
                || driver.ArmsSuspended
                || c.warping
            )
            {
                elbowReads[0] = elbowReads[1] = default;
                continue;
            }
            elbowCost.Start();
            elbowFrames++;
            if (elbowOf != c)
            {
                elbowOf = c;
                elbowShapes = new BodyShapes(c);
            }
            string state = ElbowState(c, out float speed);
            int count = elbowShapes.Collect(
                elbowShapeBuf,
                Rig.RigDriver.TryEyeRenderers(c, out var eye) ? eye : null
            );
            // Physics ticks since the last sample: the follower turns the elbow once a tick.
            int ticks = Mathf.RoundToInt((Time.fixedTime - elbowTick) / Time.fixedDeltaTime);
            elbowTick = Time.fixedTime;
            float hands = Mathf.Max(
                SampleElbow(c, driver, true, state, speed, count, ticks),
                SampleElbow(c, driver, false, state, speed, count, ticks)
            );
            SampleElbowMirror(state);
            if (speed > ElbowMoving || hands > ElbowMoving || state is "air" or "wall" or "rope")
            {
                if (Now - elbowMoveAt > ElbowShotTail)
                    elbowForward = Flat(VRRig.Instance.Head.forward);
                elbowMoveAt = Now;
            }
            elbowCost.Stop();
            // vr.500 takes its own pictures of every pose.
            if (
                SelfTestFeature.ElbowShots
                && id != "vr.500-arm-poses"
                && Now - elbowMoveAt <= ElbowShotTail
                && Now >= elbowShotAt
            )
            {
                elbowShotAt = Now + ElbowShotEvery;
                ShootElbows(c, state);
            }
        }
    }

    /// <summary>What the body is doing, and its level speed (m/s).</summary>
    static string ElbowState(Character c, out float speed)
    {
        var d = c.data;
        var v = c.refs.hip != null ? c.refs.hip.Rig.linearVelocity : Vector3.zero;
        speed = FlatSpeed(v);
        return d.isClimbing ? "wall"
            : d.isRopeClimbing || d.isVineClimbing ? "rope"
            : !d.isGrounded ? "air"
            : d.isCrouching ? "crouch"
            : d.isSprinting ? "sprint"
            : speed > ElbowMoving ? "walk"
            : "stand";
    }

    /// <summary>One frame of one arm into the table and the phase's worst; returns the hand's speed in the body's frame
    /// (m/s).</summary>
    float SampleElbow(
        Character c,
        AvatarPoseDriver driver,
        bool left,
        string state,
        float speed,
        int shapes,
        int ticks
    )
    {
        ref var last = ref elbowReads[left ? 0 : 1];
        var parts = c.refs.ragdoll.partDict;
        if (
            !(left ? driver.Pose.HasLeftHand : driver.Pose.HasRightHand)
            || !DrawnArm(c, left, out var upper, out var fore, out var hand)
            || !parts.TryGetValue(BodypartType.Arm_L, out var armL)
            || !parts.TryGetValue(BodypartType.Arm_R, out var armR)
        )
        {
            last = default;
            return 0f;
        }
        var s = DrawnHands.DrawnBone(upper.transform).position;
        var e = DrawnHands.DrawnBone(fore.transform).position;
        var h = DrawnHands.DrawnBone(hand.transform).position;
        // The shoulders' own line, level: rigCreator faces as the body does only inside the physics tick (TickFacing).
        var across = Flat(armR.transform.position - armL.transform.position);
        var body = Quaternion.Inverse(
            Quaternion.LookRotation(Vector3.Cross(across, Vector3.up), Vector3.up)
        );
        var between = 0.5f * (armL.transform.position + armR.transform.position);
        var now = new ElbowRead
        {
            Ok = true,
            Shoulder = body * (s - between),
            Elbow = body * (e - between),
            Hand = body * (h - between),
        };
        float swivel = ArmPoseJudge.SwivelDegrees(
            now.Shoulder.N(),
            now.Elbow.N(),
            now.Hand.N(),
            System.Numerics.Vector3.UnitX,
            System.Numerics.Vector3.UnitY,
            left
        );
        float fold = Vector3.Angle(e - s, h - e);
        bool straight = ArmMath.BendOffset(s.N(), e.N(), h.N()).Length() < ArmPoseJudge.MinBend;

        // As vr.500's in-torso and in-head: the forearm and the upper arm from 30% out; the head judges the forearm.
        float trunk = float.NegativeInfinity;
        float head = float.NegativeInfinity;
        var outer = s + 0.3f * (e - s);
        for (int i = 0; i < shapes; i++)
        {
            var b = elbowShapeBuf[i];
            float deep = BodyClearance.CapsuleDepth(e.N(), h.N(), b.A, b.B, b.Radius);
            if (b.ClearsLine)
                head = Mathf.Max(head, deep);
            else
                trunk = Mathf.Max(
                    trunk,
                    deep,
                    BodyClearance.CapsuleDepth(outer.N(), e.N(), b.A, b.B, b.Radius)
                );
        }

        float turn = 0f;
        float excess = 0f;
        float handSpeed = 0f;
        float dt = Mathf.Max(Time.deltaTime, 1e-4f);
        if (last.Ok)
        {
            turn = ArmPoseJudge.SwivelStep(
                last.Shoulder.N(),
                last.Elbow.N(),
                last.Hand.N(),
                now.Shoulder.N(),
                now.Elbow.N(),
                now.Hand.N()
            );
            // One tick more than passed: the drawn bodies are interpolated between ticks.
            excess =
                turn - (ticks + 1) * Time.fixedDeltaTime * ArmSwivel.MaxSwivelRate * Mathf.Rad2Deg;
            handSpeed = Vector3.Distance(last.Hand, now.Hand) / dt;
        }
        last = now;

        float offDriver = float.NaN;
        if (!straight && driver.SwivelInBody(left, out var dir))
            offDriver = Vector3.Angle(
                Vector3.ProjectOnPlane(e - s, h - s),
                Vector3.ProjectOnPlane(TickFacing(c) * dir, h - s)
            );
        float offPose = Quaternion.Angle(upper.transform.rotation, AnimatedRotation(upper));

        string phase = elbowPhase ?? state;
        string key = phase + (left ? ".L" : ".R");
        if (!elbowWorst.TryGetValue(key, out var w))
            elbowWorst[key] = w = new ElbowWorst();
        w.Frames++;
        if (straight)
            w.Straight++;
        if (!float.IsNaN(swivel))
        {
            w.Sided++;
            if (Mathf.Abs(swivel) > ElbowOver)
                w.Over++;
            w.SwivelLeast = Mathf.Min(w.SwivelLeast, swivel);
            w.SwivelMost = Mathf.Max(w.SwivelMost, swivel);
        }
        w.FoldMost = Mathf.Max(w.FoldMost, fold);
        w.Head = Mathf.Max(w.Head, head);
        if (trunk > w.Trunk)
        {
            w.Trunk = trunk;
            w.TrunkFrame = Time.frameCount;
        }
        if (excess > w.Excess)
        {
            w.Excess = excess;
            w.ExcessStep = turn;
            w.ExcessFrame = Time.frameCount;
        }
        if (!float.IsNaN(offDriver))
            w.OffDriver = Mathf.Max(w.OffDriver, offDriver);
        w.OffPose = Mathf.Max(w.OffPose, offPose);

        // What a quick turn throws the arm with (vr.655's half turn left the upper arm 100-178 degrees off its pose): where
        // the hand is pulled to, and how far the hips trail the head.
        var aim = driver.HandTarget(left, out var aimed)
            ? body * (aimed - between)
            : new Vector3(float.NaN, float.NaN, float.NaN);
        float behind = Mathf.DeltaAngle(
            TickFacing(c).eulerAngles.y,
            driver.Pose.HeadRotation.eulerAngles.y
        );

        elbowCsv.Append(
            F(
                $"{elbowWatch},{phase},{state},{Time.frameCount},{Now:0.000},{dt:0.0000},{ticks},{(left ? "L" : "R")},{speed:0.00},{handSpeed:0.00},{swivel:0.0},{fold:0.0},{trunk:0.000},{head:0.000},{turn:0.0},{excess:0.0},{offDriver:0.0},{offPose:0.0},{now.Shoulder.x:0.000},{now.Shoulder.y:0.000},{now.Shoulder.z:0.000},{now.Elbow.x:0.000},{now.Elbow.y:0.000},{now.Elbow.z:0.000},{now.Hand.x:0.000},{now.Hand.y:0.000},{now.Hand.z:0.000},{aim.x:0.000},{aim.y:0.000},{aim.z:0.000},{behind:0}\n"
            )
        );
        return handSpeed;
    }

    /// <summary>This frame's miss of the elbows' mirror image, less the hands', into the left arm's phase.</summary>
    void SampleElbowMirror(string state)
    {
        var l = elbowReads[0];
        var r = elbowReads[1];
        if (!l.Ok || !r.Ok || !elbowWorst.TryGetValue((elbowPhase ?? state) + ".L", out var w))
            return;
        static float Miss(Vector3 left, Vector3 right) =>
            ArmPoseJudge.MirrorError(left.N(), right.N(), default, System.Numerics.Vector3.UnitX);
        w.MirrorEnd = Miss(l.Elbow, r.Elbow) - Miss(l.Hand, r.Hand);
        w.Mirror = Mathf.Max(w.Mirror, w.MirrorEnd);
    }

    /// <summary>
    /// vr.655's clauses, each phase on its worst frame, with vr.500's limits (Core <see cref="ArmPoseJudge"/>): the elbow
    /// never flips (<see cref="ArmPoseJudge.MaxFlipDegrees"/> over the follower's own rate; 5 was the most two runs at
    /// world scales 0.97 and 1.10 read), no forearm in the head (<see cref="ArmPoseJudge.MaxDepth"/>; -0.06 m read), and
    /// where both hands mirror so do the elbows: by the end of a held pose (<see cref="ArmPoseJudge.MaxMirror"/>), and on
    /// the way neither goes the other way round (<see cref="MaxMirrorOnTheWay"/>). With both
    /// hands held out to the sides no elbow may stay over the arm (<see cref="ElbowOver"/>): the two arms can lock on
    /// different sides or on the same wrong one, and the mirror clause alone sees only the first. An arm that trails into
    /// the trunk at the back of a walking swing, and an elbow over the arm on the way, are recorded.
    /// </summary>
    void JudgeElbows(List<string> fails)
    {
        foreach (var pair in elbowWorst)
        {
            string phase = pair.Key;
            var w = pair.Value;
            if (
                phase.StartsWith("warp", StringComparison.Ordinal)
                || phase.StartsWith("settle", StringComparison.Ordinal)
            )
                continue;
            ArmClause(
                ElbowMovesId,
                phase + ".flip",
                w.Excess <= ArmPoseJudge.MaxFlipDegrees,
                F($"{w.Excess:0} deg over the follower's rate in a frame"),
                F($"{ArmPoseJudge.MaxFlipDegrees:0} deg"),
                fails
            );
            ArmClause(
                ElbowMovesId,
                phase + ".in-head",
                w.Head <= ArmPoseJudge.MaxDepth,
                F($"{w.Head:0.000} m"),
                F($"{ArmPoseJudge.MaxDepth:0.00} m"),
                fails
            );
            if (
                phase.EndsWith(".L", StringComparison.Ordinal)
                && (
                    phase.StartsWith("up", StringComparison.Ordinal)
                    || phase.StartsWith("down", StringComparison.Ordinal)
                )
            )
            {
                ArmClause(
                    ElbowMovesId,
                    phase + ".mirror",
                    w.Mirror <= MaxMirrorOnTheWay,
                    F($"{w.Mirror:0.000} m past the hands' own miss at worst"),
                    F($"{MaxMirrorOnTheWay:0.00} m"),
                    fails
                );
                if (phase.Contains("-at-", StringComparison.Ordinal))
                    ArmClause(
                        ElbowMovesId,
                        phase + ".mirror-end",
                        w.MirrorEnd <= ArmPoseJudge.MaxMirror,
                        F($"{w.MirrorEnd:0.000} m past the hands' own miss at the pose's end"),
                        F($"{ArmPoseJudge.MaxMirror:0.00} m"),
                        fails
                    );
            }
            if (w.Trunk > ArmPoseJudge.MaxDepth)
                Plugin.Log.LogInfo(
                    F(
                        $"[selftest] judge {ElbowMovesId} {phase}.in-trunk RECORD {w.Trunk:0.000} m limit {ArmPoseJudge.MaxDepth:0.00} m"
                    )
                );
            if (phase.Contains("-at-out-side", StringComparison.Ordinal))
                ArmClause(
                    ElbowMovesId,
                    phase + ".over",
                    2 * w.Over <= w.Sided,
                    F($"over the arm in {w.Over} of {w.Sided} frames"),
                    "half of them",
                    fails
                );
            else if (w.Over > 0)
                Plugin.Log.LogInfo(
                    F(
                        $"[selftest] judge {ElbowMovesId} {phase}.over RECORD over the arm in {w.Over} of {w.Sided} frames"
                    )
                );
        }
    }

    /// <summary>How <c>rigCreator</c> stands while the driver poses the arms. The game turns it for the ragdoll's tick and
    /// puts it back at its end (CharacterRagdoll.cs:181, :200-210), so between ticks it faces the world, not the body: as
    /// Character.SetRotation (Character.cs:1569-1586), with the VR body's hips for the look.</summary>
    static Quaternion TickFacing(Character c)
    {
        var d = c.data;
        if (d.isRopeClimbing)
            return Quaternion.LookRotation(-d.ropeClimbWorldNormal, d.ropeClimbWorldUp);
        if (d.isClimbing)
            return Quaternion.LookRotation(-d.climbNormal);
        float hips = AvatarPatches.BodyFacing.StepHips;
        return float.IsNaN(hips)
            ? Quaternion.LookRotation(d.lookDirection_Flat)
            : Quaternion.Euler(0f, hips, 0f);
    }

    /// <summary>Round the arm's line from straight under it, degrees, past which the elbow counts as over the line: 30
    /// past straight out, where an elbow lifted for a hand bent down (vr.500 pitch-down) still is not.</summary>
    const float ElbowOver = 120f;

    /// <summary>Most an elbow may be off the other's mirror image while both arms move, metres past the hands' own miss.
    /// Both swing the same way, but a swing starts at a threshold: with the body 3 cm beside the head the hands are 7 cm off
    /// each other's mirror image, and one elbow starts 2-3 ticks late, 0.08-0.14 m. Elbows that go opposite ways round
    /// their arms read 0.26-0.35, and still 0.24-0.31 at the pose's end (five runs of 14 December).</summary>
    const float MaxMirrorOnTheWay = 0.2f;

    /// <summary>The witness pair of this frame. On a wall the front is rock, so the second view is the back.</summary>
    void ShootElbows(Character c, string state)
    {
        if (!EnsureShots() || hiddenBody.Count > 0)
            return;
        int index = report.Steps.Count;
        var rig = VRRig.Instance;
        var main = MainCamera.instance != null ? MainCamera.instance.GetComponent<Camera>() : null;
        try
        {
            witness ??= new WitnessCamera(rig.HeadCamera);
            witness.Match(rig.HeadCamera, main);
            string moment = F($"elbow-{elbowPhase ?? state}-{++elbowShots:0000}");
            foreach (string view in state == "wall" ? ElbowWallViews : WitnessViews)
            {
                var meta = ShotWriter.Meta(index, elbowWatch, moment, view);
                witness.Place(
                    c,
                    elbowForward,
                    view == "side" ? 90f
                        : view == "back" ? 180f
                        : 0f,
                    meta
                );
                AddFrameState(meta);
                _ = witness.Shoot(shots, ShotFile(index, elbowWatch, moment, view), index, meta);
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Plugin.Log.LogWarning($"[selftest] elbow shot: {e.Message}");
        }
    }

    static readonly string[] ElbowWallViews = { "side", "back" };

    // ---------------------------------------------------------------- vr.655

    /// <summary>Hand swings a second: a walk's stride, and the sprint swing the other steps play.</summary>
    const float ElbowWalkHertz = 1f;
    const float RunSwingHertz = 1.6f;

    /// <summary>One hand of a walker whose arms hang and swing, <paramref name="s"/> from -1 (back) to 1 (ahead): the
    /// hand rises a little at both ends and the fingers follow the arm.</summary>
    static ArmPoseSpec WalkHand(float s) =>
        new(
            "walk",
            new(0.25f, -0.72f + 0.05f * s * s, 0.02f + 0.22f * s),
            new(0f, -1f, 0.4f * s),
            new(0f, 0.4f * s, 1f)
        );

    /// <summary>One hand of a runner with bent arms: from beside the ribs to before the chest.</summary>
    static ArmPoseSpec RunHand(float s) =>
        new(
            "run",
            new(0.22f - 0.04f * s, -0.42f + 0.12f * s, 0.16f + 0.22f * s),
            new(-0.15f, 0.25f + 0.4f * s, 1f),
            new(0f, 1f, -0.25f - 0.4f * s)
        );

    /// <summary>Both scripted hands on their poses round the eye.</summary>
    void PoseHands(Vector3 eye, Quaternion level, ArmPoseSpec l, ArmPoseSpec r)
    {
        var forward = level * Vector3.forward;
        var right = level * Vector3.right;
        PoseGrip(eye, forward, right, l, true, out scriptLeft.Position, out scriptLeft.Rotation);
        PoseGrip(eye, forward, right, r, false, out scriptRight.Position, out scriptRight.Rotation);
    }

    /// <summary>Both hands eased to the mirrored pose <paramref name="to"/> over <paramref name="seconds"/>.</summary>
    IEnumerator EaseHands(Vector3 eye, Quaternion level, ArmPoseSpec to, float seconds) =>
        EaseHands(eye, level, to, to, seconds);

    IEnumerator EaseHands(
        Vector3 eye,
        Quaternion level,
        ArmPoseSpec l,
        ArmPoseSpec r,
        float seconds
    )
    {
        var from = HandsNow();
        PoseHands(eye, level, l, r);
        var goal = HandsNow();
        for (float t = 0f; ; t += SweepFrame() / seconds)
        {
            float k = Mathf.SmoothStep(0f, 1f, t);
            scriptLeft.Position = Vector3.Lerp(from.Left, goal.Left, k);
            scriptLeft.Rotation = Quaternion.Slerp(from.LeftTurn, goal.LeftTurn, k);
            scriptRight.Position = Vector3.Lerp(from.Right, goal.Right, k);
            scriptRight.Rotation = Quaternion.Slerp(from.RightTurn, goal.RightTurn, k);
            if (t >= 1f)
                yield break;
            yield return null;
        }
    }

    /// <summary>The player walks by stick, <paramref name="hand"/> swinging each arm opposite the other.</summary>
    IEnumerator StickWithArms(
        Vector3 eye,
        Quaternion level,
        Func<float, ArmPoseSpec> hand,
        float hertz,
        float seconds
    )
    {
        yield return EaseHands(eye, level, hand(0f), 0.5f);
        Script(OffLeft).Stick = new Vector2(0f, 1f);
        for (float start = Now; Now - start < seconds; )
        {
            float s = Mathf.Sin(2f * Mathf.PI * hertz * (Now - start));
            PoseHands(eye, level, hand(s), hand(-s));
            yield return null;
        }
        Script(OffLeft).Stick = Vector2.zero;
        yield return Wait(0.4f);
    }

    /// <summary>
    /// <c>vr.655-elbow-moves</c>: the everyday movements no other step makes, for <see cref="WatchElbows"/>: a stick walk
    /// with hanging arms that swing, a sprint with bent arms that pump, the arms raised out to the sides, over the head
    /// and down the front (slowly, then at a real gesture's pace and the other way round), both arms crossed, and a half
    /// turn on the spot. Judged by <see cref="JudgeElbows"/>.
    /// </summary>
    IEnumerator ElbowMovesStep()
    {
        Character c = null;
        yield return CaseSetup(x => c = x);
        if (c == null)
            yield break;
        var rig = VRRig.Instance;
        bool gestures = Emotes.EmotesFeature.Gestures.Value;
        Emotes.EmotesFeature.Gestures.Value = false;
        OnRestore(() =>
        {
            Emotes.EmotesFeature.Gestures.Value = gestures;
            Script(OffLeft).Stick = Vector2.zero;
        });
        SetForStep("Locomotion", "ArmSwingSprint", true);
        float turn = RunwayTurn(c, rig, out float runway);
        if (turn != 0f)
        {
            rig.RotateYaw(turn);
            yield return Wait(0.6f);
        }
        yield return RecenterHead(rig);
        var start = Feet(c);
        var eye = CaseHome(rig);
        var level = LevelNow();
        ScriptHead(eye, level);

        elbowPhase = "walk-swing";
        yield return StickWithArms(eye, level, WalkHand, ElbowWalkHertz, 3f);
        elbowPhase = "warp";
        yield return WarpStand(c, start);
        yield return Wait(1f);
        elbowPhase = "sprint-swing";
        SandboxActions.SetStamina(1f, 0f);
        yield return StickWithArms(eye, level, RunHand, RunSwingHertz, 2.5f);
        elbowPhase = "warp";
        yield return WarpStand(c, start);
        yield return Wait(1f);

        // Over the sides and down the front, then the other way round: the same poses reached from both sides.
        string[] round = { "out-side", "overhead", "forward", "sides" };
        elbowPhase = "settle";
        yield return EaseHands(eye, level, ArmPoseCatalog.Sides, 0.8f);
        yield return Wait(0.5f);
        foreach (float seconds in new[] { 1.2f, 0.5f })
        foreach (bool back in new[] { false, true })
        {
            for (int i = 0; i < round.Length; i++)
            {
                string pose = back ? round[(2 * round.Length - 2 - i) % round.Length] : round[i];
                elbowPhase = F(
                    $"{(back ? "down" : "up")}{(seconds < 1f ? "-fast" : "")}-to-{pose}"
                );
                yield return EaseHands(eye, level, ArmPoseOf(pose), seconds);
                elbowPhase = F(
                    $"{(back ? "down" : "up")}{(seconds < 1f ? "-fast" : "")}-at-{pose}"
                );
                yield return Wait(0.5f);
            }
        }

        elbowPhase = "arms-crossed";
        yield return EaseHands(eye, level, ArmPoseOf("cross-chest"), 0.8f);
        yield return Wait(0.6f);
        yield return EaseHands(eye, level, ArmPoseOf("front"), 0.8f);

        elbowPhase = "half-turn";
        var hands = HandsNow();
        foreach (var (from, to) in new[] { (0f, 180f), (180f, 0f) })
        {
            for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / 0.6f)
            {
                var q = Quaternion.AngleAxis(
                    Mathf.Lerp(from, to, Mathf.SmoothStep(0f, 1f, t)),
                    Vector3.up
                );
                ScriptHead(eye, level, q * level);
                PlaceHands(hands, eye - level * EyeOnNeck, q, Vector3.zero);
                yield return null;
            }
            yield return Wait(1f);
        }
        ReleaseHead();
        var fails = new List<string>();
        JudgeElbows(fails);
        Conclude(
            fails,
            new List<string>
            {
                F(
                    $"run-up {runway:0.0} m; every phase is a [selftest] elbow {ElbowMovesId} line, every frame a row of {ElbowCsv}"
                ),
            }
        );
    }

    static ArmPoseSpec ArmPoseOf(string name) =>
        Array.Find(ArmPoseCatalog.All, p => p.Name == name);
}
