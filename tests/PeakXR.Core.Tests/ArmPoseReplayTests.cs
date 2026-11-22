using System.Collections.Generic;
using System.Globalization;

namespace PeakXR.Core.Tests;

/// <summary>
/// The scout's right arm and body in its eye frame (x out to the right, y up, z forward), the left mirrored, as
/// vr.500's arm-geom lines measured them in game (#199): the shoulders 0.26 m out, 0.45 m under and 0.37 m behind
/// the eye (the eye sits on the face of a head 0.38 m in radius), an upper arm of 0.375 m and a forearm of 0.215 m,
/// and the ragdoll's hip, mid and torso capsules lying across the body. A hand 0.25 m behind the eye is therefore
/// still in front of this chest.
/// </summary>
internal static class Scout
{
    public const float Upper = 0.375f;
    public const float Fore = 0.215f;
    public const float Arm = Upper + Fore;

    /// <summary>The learned player reach the replay maps with, metres.</summary>
    public const float PlayerReach = 0.9f;

    /// <summary>The middle of the shoulders from the eye.</summary>
    public static readonly Vector3 Chest = new(0f, -0.45f, -0.37f);

    public static Vector3 Shoulder(bool left) =>
        Chest + new Vector3(left ? -0.261f : 0.261f, 0f, 0f);

    /// <summary>The hip, mid and torso capsules, then the head sphere (the only shape a straight arm's line must
    /// clear).</summary>
    public static readonly BodyShape[] Shapes =
    [
        Across(0.16f, -0.367f, 0.010f, 0.100f),
        Across(0.15f, -0.262f, 0.003f, 0.122f),
        Across(0.116f, -0.012f, -0.007f, 0.125f),
        new(
            Chest + new Vector3(0f, 0.449f, 0.047f),
            Chest + new Vector3(0f, 0.449f, 0.047f),
            0.38f,
            true
        ),
    ];

    /// <summary>The last torso shape's index + 1: the head follows.</summary>
    public const int Head = 3;

    static BodyShape Across(float half, float y, float z, float radius) =>
        new(Chest + new Vector3(-half, y, z), Chest + new Vector3(half, y, z), radius, false);

    public static Vector3 Mirror(Vector3 v, bool left) => left ? new Vector3(-v.X, v.Y, v.Z) : v;

    /// <summary>The hand's straight-wrist line in the right grip's frame (x mirrored on the left): the hand-fixed
    /// direction vr.500's wrist-bend judge measures the forearm against (its rest pose on the forearm), 28 degrees off
    /// <see cref="GripFrame.Fingers"/> toward the palm. Fitted to every vr.500 wrist-bend reading of the arms-4 run
    /// (rms 0.5 degrees; the arms-3 run, not fitted, 0.7).</summary>
    public static readonly Vector3 WristLine = Vector3.Normalize(new(-0.468f, -0.883f, -0.033f));

    /// <summary><see cref="WristLine"/> in the eye frame for a grip turned by <paramref name="grip"/>.</summary>
    public static Vector3 WristLineOf(Quaternion grip, bool left) =>
        Vector3.Transform(Mirror(WristLine, left), grip);
}

/// <summary>
/// The arm sweep of vr.500/vr.501 (<see cref="ArmPoseCatalog"/>) replayed on the <see cref="Scout"/> model: each
/// hand's target (for an empty hand the <see cref="BehindBack"/> shift with the player's head at the eye, the reach
/// map, then <see cref="BodyClearance.Deflect"/> followed at <see cref="BodyClearance.MaxDeflectRate"/>), the wrist
/// weighed on <see cref="Scout.WristLine"/>, the elbow from
/// <see cref="ArmSwivel.Target"/> and <see cref="ArmSwivel.Step"/> at 50 Hz, as <c>AvatarPoseDriver.SetHint</c>
/// does. The empty run must keep both bones out of the body and the wrist within 95 degrees; the held run (no
/// deflection: a held item is welded to the hand at its controller) asserts the wrist and the continuity and records
/// how deep the arm goes into the body.
/// <para><c>feet</c> is left out: its 0.55 m stoop crouches the body, which a static body model cannot show. It is
/// judged in game only.</para>
/// <para>Held run (<see cref="Held_RecordsTheClearanceWithoutDeflection"/>), recorded on the measured model: held
/// overhead runs 0.09 m inside the head (vr.501 read the upper arm 0.088 m and the forearm 0.048 m in) and held
/// cross-chest touches the torso (0.001 m); the other held poses clear. Held hands are not deflected yet (#199).</para>
/// <para>Empty run, own-back: the hand sits high on the scout's back (its shoulders are 0.45 m under the eye, a
/// person's about 0.25), so no swivel brings the forearm within 95 degrees of the straight-wrist line, and the wrist
/// is judged against that floor plus <see cref="ArmPoseJudge.WristFloorSlack"/> (#199). Behind-back and behind-head
/// are behind the player's back too, so they are shifted as own-back is; behind the head the shifted hand is still
/// turned 0.19 m out of the head.</para>
/// <para>The model agrees with the game where both were read before the behind-the-back shift: the deflection is
/// 0.041 m at cross-chest (0.040 and 0.046 in game), 0.20 m overhead (0.22) and was 0.24 m behind the head (0.20
/// and 0.21).</para>
/// </summary>
public class ArmPoseReplayTests(ITestOutputHelper output)
{
    const int Hz = 50;
    const float Dt = 1f / Hz;
    const int SweepTicks = (int)(1.5f * Hz);
    const int SettleTicks = Hz;

    /// <summary>Ticks between two rendered frames at the virtual headset's 13 fps.</summary>
    const int FrameTicks = 4;

    const float MaxPathSplit = 20f;

    /// <summary>Most a hand may move in a 50 Hz tick past its controller's and the behind-the-back shift's own steps,
    /// metres: no pop.</summary>
    const float MaxHandStep = BodyClearance.MaxDeflectRate * Dt + 1e-3f;
    const float MaxFrontOff = 10f;

    static readonly Vector3 Right = Vector3.UnitX;
    static readonly Vector3 Up = Vector3.UnitY;
    static readonly Vector3 Forward = Vector3.UnitZ;

    /// <summary>A pose's grip for one hand as the self-test scripts it (<c>SelfTestRunner.PoseGrip</c>): mirrored
    /// on the left, the roll turning the other way.</summary>
    static void Grip(ArmPoseSpec pose, bool left, out Vector3 position, out Quaternion rotation)
    {
        float side = left ? -1f : 1f;
        Vector3 World(Vector3 v) => new(side * v.X, v.Y, v.Z);
        position = World(pose.At);
        rotation = UnityQuat.Mul(
            UnityQuat.Mul(
                UnityQuat.LookRotation(World(pose.Fingers), World(pose.Thumb)),
                Quaternion.Inverse(GripFrame.FromHand)
            ),
            Quaternion.CreateFromAxisAngle(GripFrame.Fingers, side * pose.Roll * UnityQuat.Deg2Rad)
        );
    }

    /// <summary>One arm of the driver, ticked at 50 Hz.</summary>
    sealed class ArmSim(bool left, bool held)
    {
        public readonly bool Left = left;
        public Vector3 Controller;
        public Quaternion Rotation = Quaternion.Identity;
        public Vector3 Swivel;
        public Vector3 Hand;
        public Vector3 Elbow;
        public Vector3 Fingers;
        public Vector3 Line;
        public float Moved;
        public float SideGap;

        /// <summary>The behind-the-back weight (<see cref="BehindBack"/>) and the shift it gave this tick.</summary>
        public float BackWeight;
        public Vector3 Back;

        /// <summary>The deflection applied, following Deflect's at
        /// <see cref="BodyClearance.MaxDeflectRate"/>.</summary>
        public Vector3 Deflection;

        /// <summary>The player's head off the scout's unleaned eye (a lean, <see cref="ArmPoseSpec.Lean"/>).</summary>
        public Vector3 HeadOff;

        public Vector3 Shoulder => Scout.Shoulder(Left);

        public void Tick()
        {
            var s = Shoulder;
            var hand = Controller;
            Moved = 0f;
            Back = Vector3.Zero;
            if (!held)
            {
                // The player's head is the eye plus any lean, level, at real scale: depth along the body's forward.
                var toHand = Controller - HeadOff;
                BackWeight = BehindBack.Step(
                    BackWeight,
                    BehindBack.Target(
                        BehindBack.Depth(toHand, HeadOff, Forward, 1f),
                        Vector3.Normalize(toHand).Z,
                        false
                    ),
                    Dt
                );
                Back = -Forward * (BackWeight * BehindBack.Amount(-Scout.Chest.Z, 1f));
                var mapped = ArmReach.Target(s, Controller + Back, Scout.Arm, Scout.PlayerReach);
                var wanted =
                    BodyClearance.Deflect(
                        s,
                        mapped,
                        Scout.Arm,
                        Scout.Shapes,
                        Scout.Shapes.Length,
                        ArmSwivel.ClearMargin,
                        Left ? -Right : Right,
                        out _
                    ) - mapped;
                Deflection = BodyClearance.Follow(
                    Deflection,
                    wanted,
                    BodyClearance.MaxDeflectRate * Dt
                );
                Moved = Deflection.Length();
                hand = mapped + Deflection;
            }
            Fingers = Vector3.Transform(GripFrame.Fingers, Rotation);
            Line = Scout.WristLineOf(Rotation, Left);
            var target = ArmSwivel.Target(
                s,
                hand,
                Scout.Upper,
                Scout.Fore,
                Line,
                Right,
                Up,
                Forward,
                Left,
                Scout.Shapes,
                Scout.Shapes.Length,
                Swivel,
                out SideGap
            );
            ArmSwivel.Step(ref Swivel, target, hand - s, ArmSwivel.MaxSwivelRate * Dt);
            // The IK hand: a held controller past the arm's reach leaves it at full stretch on that line.
            var off = hand - s;
            float d = off.Length();
            Hand = d > Scout.Arm - 1e-4f ? s + off * ((Scout.Arm - 1e-4f) / d) : hand;
            Elbow = ArmSwivel.ElbowAt(s, Hand, Scout.Upper, Scout.Fore, Swivel, out _);
        }
    }

    /// <summary>What one arm looked like once settled on a pose.</summary>
    readonly record struct Settled(
        Vector3 Shoulder,
        Vector3 Elbow,
        Vector3 Hand,
        Vector3 Controller,
        Vector3 Fingers,
        Vector3 Line,
        Vector3 Swivel,
        float Moved,
        float SideGap,
        Vector3 Back
    )
    {
        public Vector3 UpperFrom => Shoulder + 0.3f * (Elbow - Shoulder);

        /// <summary>The wrist's bend as vr.500 reads it: the forearm against the hand's straight-wrist line.</summary>
        public float WristSwing => Deg(Hand - Elbow, Line);

        /// <summary>The least <see cref="WristSwing"/> any swivel could give this hand: over it, no elbow choice
        /// can keep the wrist in range.</summary>
        public float LeastWristSwing =>
            ArmPoseJudge.LeastWristSwing(Shoulder, Hand, Scout.Upper, Scout.Fore, Line);

        /// <summary>The deepest of the forearm and the outer upper arm in the torso (0), the head (1) or both (-1).</summary>
        public float Depth(int shape) => Depth(shape, 1f);

        /// <summary><see cref="Depth(int)"/> on the arm stretched about the shoulder by <paramref name="k"/>.</summary>
        public float Depth(int shape, float k)
        {
            var e = Shoulder + k * (Elbow - Shoulder);
            var h = Shoulder + k * (Hand - Shoulder);
            var u = Shoulder + 0.3f * (e - Shoulder);
            float worst = float.MinValue;
            for (int i = 0; i < Scout.Shapes.Length; i++)
            {
                if (shape >= 0 && (i >= Scout.Head) != (shape == 1))
                    continue;
                var c = Scout.Shapes[i];
                worst = MathF.Max(
                    worst,
                    MathF.Max(
                        BodyClearance.CapsuleDepth(e, h, c.A, c.B, c.Radius),
                        BodyClearance.CapsuleDepth(u, e, c.A, c.B, c.Radius)
                    )
                );
            }
            return worst;
        }

        /// <summary>The drawn arm's stretch toward its controller (<see cref="ArmReach.DrawnStretch"/>).</summary>
        public float Stretch =>
            ArmReach.DrawnStretch(
                Vector3.Distance(Shoulder, Hand),
                Vector3.Distance(Shoulder, Controller),
                Scout.Arm,
                1f
            );
    }

    /// <summary>A whole route's result: the settled arm per pose and the worst continuity numbers.</summary>
    sealed class Run
    {
        public readonly Dictionary<string, Settled> Poses = new(StringComparer.Ordinal);
        public float WorstTickExcess = float.MinValue;
        public string WorstTickAt = "";
        public float WorstFlip = float.MinValue;
        public string WorstFlipAt = "";

        /// <summary>The most the hand moved in a tick past what its controller and the behind-the-back shift's own
        /// bounded step moved (m): a pop from the shift's interplay with the reach map and the deflection.</summary>
        public float WorstHandStep = float.MinValue;
        public string WorstHandStepAt = "";
    }

    /// <summary>The route one hand takes through the catalog, as the self-test moves it: a pose across the body
    /// takes the right hand first, then the left, the other hand at its side meanwhile (null name: not recorded).</summary>
    static List<(string Name, ArmPoseSpec Pose)> Route(bool left, bool held)
    {
        var route = new List<(string, ArmPoseSpec)>();
        foreach (var pose in ArmPoseCatalog.All)
        {
            // The stoop crouches the body, which a static body model cannot show: judged in game only.
            if (pose.Name == "feet" || (held && !pose.Held))
                continue;
            if (!held && pose.Alone)
            {
                if (left)
                    route.Add((null, ArmPoseCatalog.Sides));
                route.Add((pose.Name, pose));
                if (!left)
                    route.Add((null, ArmPoseCatalog.Sides));
            }
            else
                route.Add((pose.Name, pose));
        }
        return route;
    }

    static readonly Dictionary<(bool, bool), Run> Runs = new();

    static Run RunOf(bool left, bool held)
    {
        lock (Runs)
        {
            if (!Runs.TryGetValue((left, held), out var run))
                Runs[(left, held)] = run = Replay(
                    left,
                    held,
                    ArmPoseCatalog.Sides,
                    Route(left, held)
                );
            return run;
        }
    }

    /// <summary>Settles on <paramref name="start"/>, then sweeps through <paramref name="route"/> (1.5 s smoothstep,
    /// 1 s settle each), checking every tick and every 13 fps frame.</summary>
    static Run Replay(
        bool left,
        bool held,
        ArmPoseSpec start,
        List<(string Name, ArmPoseSpec Pose)> route
    )
    {
        var run = new Run();
        var arm = new ArmSim(left, held);
        Grip(start, left, out arm.Controller, out arm.Rotation);
        for (int i = 0; i < SettleTicks; i++)
            arm.Tick();
        Vector3 lastSwivel = arm.Swivel,
            lastArm = arm.Hand - arm.Shoulder,
            frameElbow = arm.Elbow,
            frameHand = arm.Hand;
        int tick = 0;
        foreach (var (name, pose) in route)
        {
            var fromP = arm.Controller;
            var fromR = arm.Rotation;
            var fromHead = arm.HeadOff;
            Grip(pose, left, out var toP, out var toR);
            for (int i = 1; i <= SweepTicks + SettleTicks; i++)
            {
                float t = MathF.Min(1f, (float)i / SweepTicks);
                t = t * t * (3f - 2f * t);
                var wasController = arm.Controller;
                var wasHand = arm.Hand;
                var wasBack = arm.Back;
                arm.Controller = Vector3.Lerp(fromP, toP, t);
                arm.Rotation = Quaternion.Slerp(fromR, toR, t);
                arm.HeadOff = Vector3.Lerp(fromHead, Forward * pose.Lean, t);
                arm.Tick();
                tick++;
                float handStep =
                    Vector3.Distance(wasHand, arm.Hand)
                    - Vector3.Distance(wasController, arm.Controller)
                    - Vector3.Distance(wasBack, arm.Back);
                if (handStep > run.WorstHandStep)
                {
                    run.WorstHandStep = handStep;
                    run.WorstHandStepAt = $"{name ?? "sides"} tick {i}";
                }
                var line = arm.Hand - arm.Shoulder;
                float excess =
                    Deg(lastSwivel, arm.Swivel)
                    - (ArmSwivel.MaxSwivelRate * Dt * 180f / MathF.PI)
                    - 2f * Deg(lastArm, line);
                if (excess > run.WorstTickExcess)
                {
                    run.WorstTickExcess = excess;
                    run.WorstTickAt = $"{name ?? "sides"} tick {i}";
                }
                lastSwivel = arm.Swivel;
                lastArm = line;
                if (tick % FrameTicks == 0)
                {
                    float flip = ArmPoseJudge.FlipExcess(
                        arm.Shoulder,
                        frameElbow,
                        frameHand,
                        arm.Shoulder,
                        arm.Elbow,
                        arm.Hand
                    );
                    if (flip > run.WorstFlip)
                    {
                        run.WorstFlip = flip;
                        run.WorstFlipAt = $"{name ?? "sides"} tick {i}";
                    }
                    frameElbow = arm.Elbow;
                    frameHand = arm.Hand;
                }
            }
            if (name != null)
                run.Poses[name] = new Settled(
                    arm.Shoulder,
                    arm.Elbow,
                    arm.Hand,
                    arm.Controller,
                    arm.Fingers,
                    arm.Line,
                    arm.Swivel,
                    arm.Moved,
                    arm.SideGap,
                    arm.Back
                );
        }
        return run;
    }

    public static TheoryData<string> EmptyPoses()
    {
        var data = new TheoryData<string>();
        foreach (var (name, _) in Route(false, false))
            if (name != null)
                data.Add(name);
        return data;
    }

    public static TheoryData<string> HeldPoses()
    {
        var data = new TheoryData<string>();
        foreach (var (name, _) in Route(false, true))
            data.Add(name);
        return data;
    }

    void Print(string run, string pose, bool left, Settled a)
    {
        var s = a.Shoulder;
        float side = left ? -1f : 1f;
        output.WriteLine(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{run} {pose}.{(left ? "L" : "R")} elbow {a.Elbow - s:F3} hand {a.Hand - s:F3} dir {a.Swivel:F2} out {side * a.Swivel.X:F2} wrist {a.WristSwing:F0} torso {a.Depth(0):F3} head {a.Depth(1):F3} drawn x{a.Stretch:F2} torso {a.Depth(0, a.Stretch):F3} head {a.Depth(1, a.Stretch):F3} deflect {a.Moved:F3} sideGap {a.SideGap:F2}"
            )
        );
    }

    [Fact]
    public void Grip_PointsTheFingersWhereThePoseSays()
    {
        foreach (var pose in ArmPoseCatalog.All)
        foreach (bool left in new[] { false, true })
        {
            Grip(pose, left, out _, out var rotation);
            TestUtil.Near(
                Vector3.Normalize(Scout.Mirror(pose.Fingers, left)),
                Vector3.Transform(GripFrame.Fingers, rotation),
                1e-4f
            );
        }
    }

    /// <summary>The scout's eye sits 0.37 m ahead of its shoulders, so "behind the back" has to be scripted behind
    /// the scout's back, not just behind the eye: 0.25 m behind the eye was in front of its chest (#199).</summary>
    [Fact]
    public void BehindBack_IsScriptedBehindTheScoutsBack()
    {
        foreach (var pose in ArmPoseCatalog.All)
            if (pose.Name == "behind-back")
                Assert.True(
                    pose.At.Z < Scout.Chest.Z - Scout.Shapes[2].Radius,
                    $"behind-back grip z {pose.At.Z} is ahead of the back at {Scout.Chest.Z - Scout.Shapes[2].Radius}"
                );
    }

    [Theory]
    [MemberData(nameof(EmptyPoses))]
    public void Empty_SettledPose_ClearsTheBodyAndKeepsTheWrist(string pose)
    {
        foreach (bool left in new[] { false, true })
        {
            var a = RunOf(left, false).Poses[pose];
            Print("empty", pose, left, a);
            string arm = pose + (left ? ".L" : ".R");
            Assert.True(a.Depth(-1) <= 0f, $"{arm}: arm {a.Depth(-1):0.000} m inside the body");
            // Where the scout's geometry puts the floor over the limit (behind-head), the elbow choice must come
            // within WristFloorSlack of the best any swivel can give instead.
            float wristLimit = ArmPoseJudge.WristLimit(a.LeastWristSwing);
            Assert.True(
                a.WristSwing <= wristLimit,
                $"{arm}: wrist bent {a.WristSwing:0} deg, limit {wristLimit:0.0} (no swivel gives under {a.LeastWristSwing:0.0})"
            );
            var s = a.Shoulder;
            float side = left ? -1f : 1f;
            switch (pose)
            {
                case "behind-back":
                    Assert.True(a.Elbow.Z < s.Z, $"{arm}: elbow {a.Elbow} ahead of the shoulder");
                    Assert.True(side * (a.Elbow.X - s.X) > 0f, $"{arm}: elbow {a.Elbow} in");
                    break;
                case "own-back":
                    // The player's hands behind their own back: drawn behind the scout's, the elbow out and back,
                    // and no ghost for the shift (#199).
                    float backPlane = float.MaxValue;
                    for (int i = 0; i < Scout.Head; i++)
                        backPlane = MathF.Min(
                            backPlane,
                            MathF.Min(Scout.Shapes[i].A.Z, Scout.Shapes[i].B.Z)
                                - Scout.Shapes[i].Radius
                        );
                    Assert.True(
                        a.Hand.Z < backPlane,
                        $"{arm}: hand z {a.Hand.Z:0.000} ahead of the back {backPlane:0.000}"
                    );
                    Assert.True(a.Elbow.Z < s.Z, $"{arm}: elbow {a.Elbow} ahead of the shoulder");
                    Assert.True(side * (a.Elbow.X - s.X) > 0f, $"{arm}: elbow {a.Elbow} in");
                    Assert.True(
                        a.Moved < GhostFade.Enter,
                        $"{arm}: deflected {a.Moved:0.000} m, the ghost shows"
                    );
                    TestUtil.Near(BehindBack.Amount(-Scout.Chest.Z, 1f), -a.Back.Z, 1e-4f);
                    break;
                case "sides-lean":
                    // Leaning 0.3 m forward, view level, hands at the sides: not behind the back (#199).
                    Assert.True(
                        a.Back.Length() < 1e-4f,
                        $"{arm}: shifted back {a.Back.Length():0.000} m"
                    );
                    break;
                case "overhead":
                case "behind-head":
                    Assert.True(side * a.Swivel.X >= 0.5f, $"{arm}: elbow not out, dir {a.Swivel}");
                    break;
                case "front":
                case "forward":
                    var hint = ArmMath.BendDirection(
                        s,
                        ArmMath.ElbowHint(s, a.Hand, Right, Up, Forward, left),
                        a.Hand
                    );
                    Assert.True(
                        Deg(a.Swivel, hint) <= MaxFrontOff,
                        $"{arm}: {Deg(a.Swivel, hint):0.0} deg off the body pole"
                    );
                    break;
            }
        }
    }

    /// <summary>vr.500 out-side in the arms-4 run: the drawn right arm as its arm-geom line measured it (from the
    /// shoulder: elbow (0.380, 0.047, 0.282), hand (0.459, 0.263, 0.392)) read wrist-bend 97 and 99 against 95, with
    /// the elbow where the choice wanted it. The choice weighed the forearm against the grip's fingers, 72 degrees
    /// off and costing little, while the wrist bends off the hand's straight-wrist line, 28 degrees further round
    /// (at the old <see cref="ArmSwivel.WWrist"/> of 2 that choice reads 97.9 here). Weighed on that line, it keeps
    /// the wrist in range.</summary>
    [Fact]
    public void OutSide_Arms4_ElbowWeighsTheWristOnItsStraightLine()
    {
        var s = Scout.Shoulder(false);
        var hand = s + new Vector3(0.459f, 0.263f, 0.392f);
        float upper = new Vector3(0.380f, 0.047f, 0.282f).Length();
        float fore = Vector3.Distance(new(0.380f, 0.047f, 0.282f), new(0.459f, 0.263f, 0.392f));
        var spec = Array.Find(ArmPoseCatalog.All, p => p.Name == "out-side");
        Grip(spec, false, out _, out var rotation);
        var line = Scout.WristLineOf(rotation, false);
        float Bend(Vector3 weighed)
        {
            var dir = ArmSwivel.Target(
                s,
                hand,
                upper,
                fore,
                weighed,
                Right,
                Up,
                Forward,
                false,
                Scout.Shapes,
                Scout.Shapes.Length,
                default,
                out _
            );
            return Deg(hand - ArmSwivel.ElbowAt(s, hand, upper, fore, dir, out _), line);
        }
        float onFingers = Bend(Vector3.Transform(GripFrame.Fingers, rotation));
        float onLine = Bend(line);
        output.WriteLine(
            string.Create(
                CultureInfo.InvariantCulture,
                $"out-side arms-4: wrist {onFingers:F1} deg weighed on the fingers, {onLine:F1} on the straight-wrist line"
            )
        );
        Assert.True(onLine <= ArmPoseJudge.MaxWristSwingDegrees, $"line {onLine:0.0}");
        Assert.True(onLine < onFingers - 5f, $"line {onLine:0.0}, fingers {onFingers:0.0}");
    }

    [Theory]
    [MemberData(nameof(EmptyPoses))]
    public void Empty_SettledPose_DoesNotDependOnTheWayIn(string pose)
    {
        ArmPoseSpec spec = default;
        foreach (var p in ArmPoseCatalog.All)
            if (p.Name == pose)
                spec = p;
        ArmPoseSpec front = default;
        foreach (var p in ArmPoseCatalog.All)
            if (p.Name == "front")
                front = p;
        foreach (bool left in new[] { false, true })
        {
            var swept = RunOf(left, false).Poses[pose].Swivel;
            var fromFront = Replay(left, false, front, [(pose, spec)]).Poses[pose].Swivel;
            float split = Deg(swept, fromFront);
            output.WriteLine(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{pose}.{(left ? "L" : "R")} from its neighbour vs from front: {split:F1} deg"
                )
            );
            Assert.True(split <= MaxPathSplit, $"{pose}: {split:0.0} deg apart by the way in");
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Sweep_NeverFlipsTheElbow(bool left, bool held)
    {
        var run = RunOf(left, held);
        output.WriteLine(
            string.Create(
                CultureInfo.InvariantCulture,
                $"worst tick excess {run.WorstTickExcess:F2} deg at {run.WorstTickAt}; worst 13 fps flip {run.WorstFlip:F1} at {run.WorstFlipAt}"
            )
        );
        Assert.True(
            run.WorstTickExcess <= 0.01f,
            $"tick excess {run.WorstTickExcess} at {run.WorstTickAt}"
        );
        Assert.True(
            run.WorstFlip <= ArmPoseJudge.MaxFlipDegrees,
            $"flip {run.WorstFlip} at {run.WorstFlipAt}"
        );
        output.WriteLine(
            string.Create(
                CultureInfo.InvariantCulture,
                $"worst hand step past the controller's and the shift's {run.WorstHandStep:F4} m at {run.WorstHandStepAt}"
            )
        );
        Assert.True(
            run.WorstHandStep <= MaxHandStep,
            $"hand step {run.WorstHandStep} at {run.WorstHandStepAt}"
        );
    }

    [Theory]
    [MemberData(nameof(HeldPoses))]
    public void Held_KeepsTheWrist(string pose)
    {
        foreach (bool left in new[] { false, true })
        {
            var a = RunOf(left, true).Poses[pose];
            Assert.True(
                a.WristSwing <= ArmPoseJudge.MaxWristSwingDegrees,
                $"{pose}.{(left ? "L" : "R")}: wrist bent {a.WristSwing:0} deg"
            );
        }
    }

    /// <summary>Recorded, not asserted: held hands are not deflected (a #199 follow-up decides whether they should
    /// be), so this is the list of held poses that clear the body without help.</summary>
    [Theory]
    [MemberData(nameof(HeldPoses))]
    public void Held_RecordsTheClearanceWithoutDeflection(string pose)
    {
        foreach (bool left in new[] { false, true })
        {
            var a = RunOf(left, true).Poses[pose];
            Print("held", pose, left, a);
            Assert.InRange(a.Depth(-1), -1f, 1f);
        }
    }

    static float Deg(Vector3 a, Vector3 b)
    {
        float n = a.Length() * b.Length();
        return n < 1e-12f
            ? 0f
            : MathF.Acos(Math.Clamp(Vector3.Dot(a, b) / n, -1f, 1f)) * 180f / MathF.PI;
    }
}
