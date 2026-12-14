namespace PeakXR.Core.Tests;

public class PackStrapTests
{
    private static readonly Vector3 Bone = new(0.01f, -0.02f, -0.07f);
    private static readonly Vector3 Top = new(0.02f, 0.6f, -0.1f);

    // The Backpack's front leans up and a little to the side here, so a wrong-sign or transposed yaw fails.
    private static readonly Vector3 Front = new(0.3f, 0.233f, -0.92f);

    private static void Hold(
        bool left,
        Vector3 front,
        out Vector3 pos,
        out Quaternion rot,
        out Vector3 top
    )
    {
        PackStrap.InController(Bone, Top, front, out pos, out rot);
        // The left hold is the right one reflected: its strap is the reflected top.
        top = PackStrap.StrapOf(left, Top);
        if (left)
            GripMath.MirrorX(ref pos, ref rot);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TopHangsStrapDropUnderTheBone(bool left)
    {
        Hold(left, Front, out var pos, out var rot, out var top);
        var bone = left ? new Vector3(-Bone.X, Bone.Y, Bone.Z) : Bone;
        TestUtil.Near(
            bone - new Vector3(0f, PackStrap.StrapDrop, 0f),
            pos + UnityQuat.Rotate(rot, top)
        );
        Assert.Equal(0.03f, PackStrap.StrapDrop, 4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ItemUpIsControllerUp(bool left)
    {
        Hold(left, Front, out _, out var rot, out _);
        TestUtil.Near(Vector3.UnitY, UnityQuat.Rotate(rot, Vector3.UnitY));
    }

    [Theory]
    [InlineData(false, 1f)]
    [InlineData(true, -1f)]
    public void FrontFacesOutward(bool left, float side)
    {
        Hold(left, Front, out _, out var rot, out _);
        // The left hold is the mirror image, so the mirrored front faces out (the real fronts have x = 0).
        var flat = Vector3.Normalize(new Vector3(side * Front.X, 0f, Front.Z));
        TestUtil.Near(new Vector3(side, 0f, 0f), UnityQuat.Rotate(rot, flat));
    }

    [Theory]
    [InlineData(0f, 0f, 0f)]
    [InlineData(0f, 1f, 0f)]
    [InlineData(0f, -0.5f, 0f)]
    public void ZeroOrVerticalFront_FallsBackToMinusZ(float x, float y, float z)
    {
        PackStrap.InController(Bone, Top, new Vector3(x, y, z), out _, out var rot);
        TestUtil.Near(Vector3.UnitX, UnityQuat.Rotate(rot, new Vector3(0f, 0f, -1f)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RotationIsNormalized(bool left)
    {
        Hold(left, new Vector3(-0.7f, 0.1f, 0.2f), out _, out var rot, out _);
        Assert.Equal(1f, rot.Length(), 4);
    }

    [Fact]
    public void TheLeftStrapIsMirroredExactlyOnce()
    {
        // ItemHoldInfo draws a left pack's strap at StrapOf(true, top) (HoldLocal) and gets the game's top back with the
        // same call (GameLocal); the driver builds the right pose on that unmirrored top and mirrors it once (MirrorX).
        Assert.NotEqual(0f, Top.X);
        var held = PackStrap.StrapOf(true, Top);
        TestUtil.Near(Top, PackStrap.StrapOf(true, held));
        TestUtil.Near(Top, PackStrap.StrapOf(false, Top));
        PackStrap.InController(
            Bone,
            PackStrap.StrapOf(true, held),
            Front,
            out var pos,
            out var rot
        );
        GripMath.MirrorX(ref pos, ref rot);
        var fist = new Vector3(-Bone.X, Bone.Y, Bone.Z) - new Vector3(0f, PackStrap.StrapDrop, 0f);
        TestUtil.Near(fist, pos + UnityQuat.Rotate(rot, held));
        // Mirrored a second time, the strap would miss the left fist by twice the top's offset off the plane.
        TestUtil.Near(
            2f * MathF.Abs(Top.X),
            Vector3.Distance(fist, pos + UnityQuat.Rotate(rot, Top))
        );
    }

    // The strap pose is lifted until no corner of the pack's colliders lies under the ground (#257): each corner is
    // probed straight down from the height of the pack's highest corner.

    [Fact]
    public void ACornerInTheGroundLiftsThePackByItsDepth()
    {
        // The probe starts 1 m over the corner and meets the ground after 0.78 m: the corner is 0.22 m under it.
        Assert.Equal(0.22f, PackStrap.GroundLift(0f, top: 2f, cornerY: 1f, hit: 0.78f), 4);
    }

    [Fact]
    public void ACornerWithNoGroundOverItLiftsNothing()
    {
        Assert.Equal(0f, PackStrap.GroundLift(0f, top: 2f, cornerY: 1f, hit: -1f));
    }

    [Fact]
    public void ACornerRestingOnTheGroundLiftsNothing()
    {
        Assert.Equal(0f, PackStrap.GroundLift(0f, top: 2f, cornerY: 1f, hit: 1f), 4);
    }

    [Fact]
    public void TheDeepestCornerDecidesTheLift()
    {
        float lift = 0f;
        foreach (float hit in new[] { 0.9f, 0.6f, -1f, 0.85f })
            lift = PackStrap.GroundLift(lift, top: 2f, cornerY: 1f, hit);
        Assert.Equal(0.4f, lift, 4);
    }

    // The lift ends where the pack's top reaches the fist: the strap cannot push the pack up (#257).

    [Fact]
    public void ATargetDeepInTheGroundLiftsOnlyUntilTheTopReachesTheFist()
    {
        // A hand at the ground: the ground asks for the pack's whole height, the strap has 0.03 m of slack.
        Assert.Equal(0.03f, PackStrap.CappedLift(0.9f, fistY: 1f, topY: 0.97f), 4);
    }

    [Fact]
    public void ALiftWithinTheStrapsSlackIsKeptWhole()
    {
        Assert.Equal(0.01f, PackStrap.CappedLift(0.01f, fistY: 1f, topY: 0.97f), 4);
    }

    [Fact]
    public void ATopAlreadyOverTheFistIsNotLiftedAtAll()
    {
        // A hand turned over: the pack's top stands above it, and the lift never pulls a pose down either.
        Assert.Equal(0f, PackStrap.CappedLift(0.4f, fistY: 1f, topY: 1.05f));
    }

    // A pack held by its top strap hangs like a bag: where the ground is in its way it swings about the strap toward
    // plumb, only as far as the ground asks, its top staying at the fist (#257).

    private const float Deg = MathF.PI / 180f;

    // A hand that tilts the pack 50 degrees forward and rolls it a little, as a controller is held.
    private static readonly Quaternion Tilt =
        Quaternion.CreateFromAxisAngle(Vector3.UnitX, 50f * Deg)
        * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 12f * Deg);

    private static void WorldHold(bool left, out Vector3 pos, out Quaternion rot, out Vector3 top)
    {
        Hold(left, Front, out var p, out var r, out top);
        var ctrl = left ? new Quaternion(Tilt.X, -Tilt.Y, -Tilt.Z, Tilt.W) : Tilt;
        rot = Quaternion.Normalize(ctrl * r);
        pos = UnityQuat.Rotate(ctrl, p);
    }

    private static float Lean(Quaternion rot) =>
        MathF.Acos(Math.Clamp(UnityQuat.Rotate(rot, Vector3.UnitY).Y, -1f, 1f));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASwingKeepsTheStrapAtTheFist(bool left)
    {
        WorldHold(left, out var pos, out var rot, out var top);
        float toPlumb = PackStrap.ToPlumb(rot, out var axis);
        PackStrap.Swing(pos, rot, top, axis, 0.6f * toPlumb, out var p, out var r);
        Assert.NotEqual(rot, r);
        TestUtil.Near(pos + UnityQuat.Rotate(rot, top), p + UnityQuat.Rotate(r, top));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFullSwingHangsThePackPlumb(bool left)
    {
        WorldHold(left, out var pos, out var rot, out var top);
        float toPlumb = PackStrap.ToPlumb(rot, out var axis);
        Assert.Equal(Lean(rot), toPlumb, 3);
        Assert.True(toPlumb > 40f * Deg);
        PackStrap.Swing(pos, rot, top, axis, toPlumb, out _, out var r);
        TestUtil.Near(Vector3.UnitY, UnityQuat.Rotate(r, Vector3.UnitY));
    }

    [Fact]
    public void APartSwingLeansThePackThatMuchLess()
    {
        WorldHold(false, out var pos, out var rot, out var top);
        float toPlumb = PackStrap.ToPlumb(rot, out var axis);
        PackStrap.Swing(pos, rot, top, axis, 20f * Deg, out _, out var r);
        Assert.Equal(toPlumb - 20f * Deg, Lean(r), 3);
    }

    [Fact]
    public void TheLeftHandSwingsAsTheRightMirrored()
    {
        WorldHold(false, out var posR, out var rotR, out var topR);
        WorldHold(true, out var posL, out var rotL, out var topL);
        float plumbR = PackStrap.ToPlumb(rotR, out var axisR);
        float plumbL = PackStrap.ToPlumb(rotL, out var axisL);
        Assert.Equal(plumbR, plumbL, 4);
        PackStrap.Swing(posR, rotR, topR, axisR, 0.4f, out var pR, out var rR);
        PackStrap.Swing(posL, rotL, topL, axisL, 0.4f, out var pL, out var rL);
        Assert.NotEqual(posR, pR);
        TestUtil.Near(new Vector3(-pR.X, pR.Y, pR.Z), pL);
        var mirrored = rR;
        var unused = Vector3.Zero;
        GripMath.MirrorX(ref unused, ref mirrored);
        foreach (var v in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
            TestUtil.Near(UnityQuat.Rotate(mirrored, v), UnityQuat.Rotate(rL, v));
    }

    [Fact]
    public void AnUprightPackHasNoSwingLeft()
    {
        Assert.Equal(0f, PackStrap.ToPlumb(Quaternion.Identity, out _), 4);
    }

    /// <summary>Runs the search against <paramref name="depth"/>: how deep the deepest corner lies at a swing angle.</summary>
    private static PackStrap.SwingSolve Solve(
        float toPlumb,
        Func<float, float> depth,
        out int probes,
        int corners = 8
    )
    {
        var solve = new PackStrap.SwingSolve(toPlumb, corners);
        probes = 0;
        while (!solve.Done && probes < 100)
        {
            probes++;
            solve.Feed(depth(solve.Angle));
        }
        return solve;
    }

    [Fact]
    public void APackClearOfTheGroundIsNotSwung()
    {
        var solve = Solve(50f * Deg, _ => 0f, out int probes);
        Assert.Equal(0f, solve.Best);
        Assert.Equal(1, probes);
    }

    [Fact]
    public void ThePackSwingsOnlyAsFarAsTheGroundAsks()
    {
        // vr.594: 0.22 m in the upslope as the hand tilts it; here the corner comes out of the ground 20 degrees on.
        var solve = Solve(
            50f * Deg,
            a => MathF.Max(0f, 0.22f * (1f - a / (20f * Deg))),
            out int probes
        );
        Assert.InRange(solve.Best, 20f * Deg, 21f * Deg);
        Assert.InRange(solve.BestDepth, 0f, 0.001f);
        Assert.InRange(probes, 2, 9);
    }

    [Fact]
    public void GroundTheSwingOnlyDeepensLeavesThePackAsItHangs()
    {
        // Level ground under a low hand: a plumb pack reaches lower than a tilted one.
        var solve = Solve(50f * Deg, a => 0.3f + 0.1f * a, out _);
        Assert.Equal(0f, solve.Best);
        Assert.Equal(0.3f, solve.BestDepth, 4);
    }

    [Fact]
    public void GroundNoSwingClearsLeavesTheLeastDepthForTheLift()
    {
        var solve = Solve(50f * Deg, a => 0.3f - 0.2f * a / (50f * Deg), out int probes);
        Assert.Equal(50f * Deg, solve.Best, 4);
        Assert.Equal(0.1f, solve.BestDepth, 4);
        Assert.InRange(probes, 2, 9);
    }

    [Fact]
    public void AnUprightPackInTheGroundIsLeftToTheLift()
    {
        var solve = Solve(0f, _ => 0.2f, out int probes);
        Assert.Equal(0f, solve.Best);
        Assert.Equal(0.2f, solve.BestDepth, 4);
        Assert.Equal(1, probes);
    }

    // The pose is asked for two or three times a physics tick, and a pack in the ground costs up to 72 raycasts to
    // solve: one solve serves every ask of its tick (#257).

    private static readonly object Pack = new();
    private static readonly Vector3 AskPos = new(1f, 2f, 3f);
    private static readonly Quaternion AskRot = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.5f);

    private static PackStrap.Solved Kept()
    {
        var kept = new PackStrap.Solved();
        kept.Keep(
            frame: 7,
            tick: 1.24f,
            Pack,
            AskPos,
            AskRot,
            fistY: 2.9f,
            new Vector3(1f, 2.1f, 2.8f),
            Quaternion.Identity,
            swing: 21f,
            lift: 0.01f,
            asked: 0.01f
        );
        return kept;
    }

    [Fact]
    public void ASecondAskInTheSameTickReusesTheSolve()
    {
        var kept = Kept();
        Assert.True(kept.Holds(7, 1.24f, Pack, AskPos, AskRot, 2.9f));
        Assert.Equal(21f, kept.Swing);
        Assert.Equal(0.01f, kept.Lift);
        TestUtil.Near(new Vector3(1f, 2.1f, 2.8f), kept.Pos);
    }

    [Fact]
    public void NothingIsReusedBeforeAFirstSolve()
    {
        Assert.False(new PackStrap.Solved().Holds(0, 0f, null, default, default, 0f));
    }

    [Fact]
    public void TheNextPhysicsTickSolvesAgain()
    {
        // Two ticks can share a frame: the ground under the pack may have moved between them.
        Assert.False(Kept().Holds(7, 1.26f, Pack, AskPos, AskRot, 2.9f));
    }

    [Fact]
    public void AnUpdateTimeAskInALaterFrameSolvesAgain()
    {
        // No physics tick ran in between, so the tick's time alone still reads the same.
        Assert.False(Kept().Holds(8, 1.24f, Pack, AskPos, AskRot, 2.9f));
    }

    [Fact]
    public void AnotherPackSolvesForItself()
    {
        Assert.False(Kept().Holds(7, 1.24f, new object(), AskPos, AskRot, 2.9f));
    }

    [Fact]
    public void AnAskFromAnotherHandPoseIsNeverGivenTheOldAnswer()
    {
        Assert.False(
            Kept().Holds(7, 1.24f, Pack, AskPos + new Vector3(0f, 0.01f, 0f), AskRot, 2.9f)
        );
        Assert.False(Kept().Holds(7, 1.24f, Pack, AskPos, Quaternion.Identity, 2.9f));
        Assert.False(Kept().Holds(7, 1.24f, Pack, AskPos, AskRot, 2.8f));
    }

    // A solve costs one raycast a corner at every angle it probes: more colliders, fewer angles (#257).

    [Theory]
    [InlineData(8, 9)]
    [InlineData(16, 4)]
    [InlineData(24, 3)]
    [InlineData(72, 1)]
    [InlineData(200, 1)]
    public void ASolveNeverCastsMoreThanItsBudget(int corners, int most)
    {
        // Ground that clears only just short of plumb: the longest search there is.
        Solve(50f * Deg, a => a > 49f * Deg ? 0f : 0.2f, out int probes, corners);
        Assert.InRange(probes, 1, most);
        Assert.True(probes * corners <= Math.Max(PackStrap.SwingSolve.RayBudget, corners));
    }

    [Fact]
    public void AOneColliderPackGetsTheWholeSearch()
    {
        // Every even step and every halving: the budget never shortens a one-collider pack's search.
        Solve(50f * Deg, a => a > 49f * Deg ? 0f : 0.2f, out int probes, corners: 8);
        Assert.Equal(1 + PackStrap.SwingSolve.Steps + PackStrap.SwingSolve.Halvings, probes);
        Assert.Equal(
            (1 + PackStrap.SwingSolve.Steps + PackStrap.SwingSolve.Halvings) * 8,
            PackStrap.SwingSolve.RayBudget
        );
    }

    [Fact]
    public void AShortBudgetStillReachesPlumb()
    {
        // Three colliders: two steps after the first probe, the last of them plumb, no halvings.
        var solve = Solve(50f * Deg, a => a > 49f * Deg ? 0f : 0.2f, out _, corners: 24);
        Assert.Equal(50f * Deg, solve.Best, 4);
        Assert.InRange(solve.BestDepth, 0f, 0.001f);
    }

    // A Worn stand-in (or a peer's copy) has no body: past the strap's cap its place lies in the ground, where the real
    // pack would rest on it. It lays over about its strap instead, the strap kept at the fist (#257, vr.594 review).

    /// <summary>A plane, y = <see cref="Y0"/> + <see cref="Grade"/> z, under a box pack: the deepest corner's depth,
    /// as the driver's probe reads it.</summary>
    private readonly struct Plane : PackStrap.IGroundProbe
    {
        public Plane(float y0, float grade, float gradeX = 0f)
        {
            Y0 = y0;
            Grade = grade;
            GradeX = gradeX;
        }

        public float Y0 { get; }
        public float Grade { get; }
        public float GradeX { get; }

        private float At(Vector3 c) => Y0 + (Grade * c.Z) + (GradeX * c.X);

        public float Depth(Vector3 pos, Quaternion rot)
        {
            float d = 0f;
            foreach (var f in Box)
            {
                var c = pos + UnityQuat.Rotate(rot, f);
                d = MathF.Max(d, At(c) - c.Y);
            }
            return d;
        }

        /// <summary>The lowest corner over the ground, metres (negative in it).</summary>
        public float Clearance(Vector3 pos, Quaternion rot)
        {
            float least = float.PositiveInfinity;
            foreach (var f in Box)
            {
                var c = pos + UnityQuat.Rotate(rot, f);
                least = MathF.Min(least, c.Y - At(c));
            }
            return least;
        }
    }

    // A pack 0.4 wide, 0.6 tall and 0.3 deep, its strap at the top of its back.
    private static readonly Vector3 PackTop = new(0f, 0.6f, 0f);
    private static readonly Vector3[] Box = BoxCorners();

    private static Vector3[] BoxCorners()
    {
        var corners = new Vector3[8];
        for (int i = 0; i < 8; i++)
            corners[i] = new Vector3(
                (i & 1) == 0 ? -0.2f : 0.2f,
                (i & 2) == 0 ? 0f : 0.6f,
                (i & 4) == 0 ? -0.3f : 0f
            );
        return corners;
    }

    /// <summary>The strap pose for a fist at <paramref name="fist"/>, the pack leaning <paramref name="lean"/> degrees
    /// about x, then taken out of <paramref name="ground"/> with no memory of an earlier solve.</summary>
    private static void OutOf(
        Plane ground,
        Vector3 fist,
        float lean,
        out Vector3 pos,
        out Quaternion rot,
        out float lift,
        out float asked,
        float yaw = 0f
    )
    {
        var memory = default(PackStrap.GroundMemory);
        rot =
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * Deg)
            * Quaternion.CreateFromAxisAngle(Vector3.UnitX, lean * Deg);
        OutOfWith(ground, fist, rot, ref memory, 0f, out pos, out rot, out lift, out asked);
    }

    /// <summary>The strap pose for a fist at <paramref name="fist"/> turned by <paramref name="hang"/>, taken out of
    /// <paramref name="ground"/> at <paramref name="now"/> with <paramref name="memory"/>.</summary>
    private static void OutOfWith(
        Plane ground,
        Vector3 fist,
        Quaternion hang,
        ref PackStrap.GroundMemory memory,
        float now,
        out Vector3 pos,
        out Quaternion rot,
        out float lift,
        out float asked
    )
    {
        rot = hang;
        pos = fist - new Vector3(0f, PackStrap.StrapDrop, 0f) - UnityQuat.Rotate(rot, PackTop);
        PackStrap.OutOfGround(
            ref ground,
            8,
            PackTop,
            fist.Y,
            ref pos,
            ref rot,
            ref memory,
            now,
            out _,
            out lift,
            out asked
        );
    }

    /// <summary>The middle of the box pack at a pose.</summary>
    private static Vector3 BoxCentre(Vector3 pos, Quaternion rot) =>
        pos + UnityQuat.Rotate(rot, new Vector3(0f, 0.3f, -0.15f));

    private static float StrapY(Vector3 pos, Quaternion rot) =>
        (pos + UnityQuat.Rotate(rot, PackTop)).Y;

    // Held and Worn alike (#257, decision 7): the real pack's place past the cap lay in the sand, 0.085 m deep with
    // the fist 0.03 m off the strap, so the drive now aims at the same reachable, laid pose as the stand-in.

    [Fact]
    public void APackOnASlopeRestsOnItWithItsStrapAtTheFist_AndAfterTheHandRisesTooHigh()
    {
        // Uphill ahead, the hand low: the place lies deep in the slope past the cap.
        var slope = new Plane(0.55f, 0.6f);
        var fist = new Vector3(0f, 0.8f, 0.3f);
        foreach (float raise in new[] { 0f, 0.12f })
        {
            var at = fist + new Vector3(0f, raise, 0f);
            OutOf(slope, at, 30f, out var pos, out var rot, out float lift, out float asked);
            // The case: still capped, the capped place (before the lay) well in the ground.
            Assert.True(
                asked - lift > PackStrap.RestDepth + 0.03f,
                $"raise {raise}: not capped deep"
            );
            Assert.True(
                StrapY(pos, rot) <= at.Y + 1e-4f,
                $"raise {raise}: strap {StrapY(pos, rot)} over the fist {at.Y}"
            );
            Assert.InRange(slope.Depth(pos, rot), 0f, PackStrap.RestDepth + 1e-4f);
            // Resting on the slope, not floating over it.
            Assert.True(
                slope.Clearance(pos, rot) <= 0.03f,
                $"raise {raise}: {slope.Clearance(pos, rot)} m over the ground"
            );
        }
    }

    [Fact]
    public void APlumbPackOnLevelGroundLaysOverToo()
    {
        var level = new Plane(0.6f, 0f);
        var fist = new Vector3(0f, 1.05f, 0.3f);
        OutOf(level, fist, 0f, out var pos, out var rot, out float lift, out float asked);
        Assert.True(asked - lift > PackStrap.RestDepth);
        Assert.True(StrapY(pos, rot) <= fist.Y + 1e-4f);
        Assert.InRange(level.Depth(pos, rot), 0f, PackStrap.RestDepth + 1e-4f);
    }

    [Fact]
    public void APackClearOfTheGroundIsNotLaidOver()
    {
        var low = new Plane(-1f, 0f);
        var fist = new Vector3(0f, 1.05f, 0.3f);
        OutOf(low, fist, 30f, out var pos, out var rot, out float lift, out _);
        Assert.Equal(0f, lift);
        TestUtil.Near(30f * Deg, PackStrap.ToPlumb(rot, out _), 1e-4f);
        TestUtil.Near(fist.Y - PackStrap.StrapDrop, StrapY(pos, rot));
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(90f)]
    [InlineData(180f)]
    [InlineData(270f)]
    public void APlumbPackOnASlopeLaysOverWhicheverWayItFaces(float yaw)
    {
        // Review r6: turned 180 degrees, the one way searched laid it to 90 degrees still 0.09 m in the slope.
        var slope = new Plane(0.55f, 0.6f);
        var fist = new Vector3(0f, 1.05f, 0.3f);
        OutOf(slope, fist, 0f, out var pos, out var rot, out float lift, out float asked, yaw);
        Assert.True(
            asked - lift > PackStrap.RestDepth + 0.02f,
            $"yaw {yaw}: the place is not in the slope"
        );
        Assert.True(StrapY(pos, rot) <= fist.Y + 1e-4f, $"yaw {yaw}: strap over the fist");
        Assert.InRange(slope.Depth(pos, rot), 0f, PackStrap.RestDepth + 1e-4f);
    }

    // A pack dropped from a carry (a release, a pass-out) spawns upright, the game's way (DropItemFromSlotRPC,
    // CharacterItems.cs:358, Quaternion.identity): at a laid pose's root it filled another place, in the ground or the
    // body. It goes where it was drawn instead, its centre on the drawn centre, lifted clear of the ground.

    [Fact]
    public void ADroppedPackKeepsTheCentreItWasDrawnAt()
    {
        var centre = new Vector3(0f, 0.3f, -0.15f);
        var drawnPos = new Vector3(1f, 2f, 3f);
        var drawnRot = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 87f * Deg);
        var drawnCentre = drawnPos + UnityQuat.Rotate(drawnRot, centre);
        var root = PackStrap.DropRoot(drawnPos, drawnRot, centre, 0f, float.NegativeInfinity);
        TestUtil.Near(drawnCentre, root + centre);
    }

    [Fact]
    public void ADroppedPackComesUpOutOfTheGround()
    {
        var centre = new Vector3(0f, 0.3f, -0.15f);
        var drawnPos = new Vector3(0f, 0.1f, 0f);
        // The ground at 0.2 m under the drawn centre's column: the upright pack's bottom (root, lowest y 0) is put
        // on it, plus the margin.
        var root = PackStrap.DropRoot(drawnPos, Quaternion.Identity, centre, 0f, 0.2f);
        TestUtil.Near(0.2f + PackStrap.DropClear, root.Y);
        TestUtil.Near(drawnPos.X, root.X);
        TestUtil.Near(drawnPos.Z, root.Z);
    }

    [Fact]
    public void AKnownStartIsNotProbedAgain()
    {
        // The lay starts from a pose already known to be too deep: it costs no probe and is not asked for again.
        var solve = new PackStrap.SwingSolve(MathF.PI / 2f, 8, PackStrap.RestDepth);
        solve.Known(0.2f);
        int probes = 0;
        while (!solve.Done)
        {
            Assert.True(solve.Angle > 0f);
            probes++;
            solve.Feed(solve.Angle > 80f * Deg ? 0f : 0.2f);
        }
        Assert.InRange(probes, 1, PackStrap.SwingSolve.Steps + PackStrap.SwingSolve.Halvings);
        Assert.InRange(solve.Best, 80f * Deg, 90f * Deg);
    }

    // Review r8: the lay side came from the lean's sign, so a capped pack near plumb on level ground jumped 50-70
    // degrees across its strap on tracking jitter, and the 50 kg pack snapped side to side. The side is kept until the
    // other clears at least SideMargin deeper ground, and the ground's turn of the pose is rate limited.

    /// <summary>The angle between two rotations, radians.</summary>
    private static float TurnBetween(Quaternion a, Quaternion b) =>
        2f * MathF.Acos(MathF.Min(1f, MathF.Abs(Quaternion.Dot(a, b))));

    // A pack near plumb, tipped about x by the hand's jitter.
    private static Quaternion Tip(float degrees) =>
        Quaternion.CreateFromAxisAngle(Vector3.UnitX, degrees * Deg);

    [Fact]
    public void JitterAroundPlumbDoesNotFlipTheLaySide()
    {
        // A gentle downslope behind the hand, the fist low: capped, and the two sides lay it down about alike.
        var slope = new Plane(0.6f, -0.3f);
        var fist = new Vector3(0f, 0.95f, 0.3f);
        // Without memory the side follows the lean's sign: a degree of jitter threw the pack across its strap.
        var none = default(PackStrap.GroundMemory);
        OutOfWith(slope, fist, Tip(1f), ref none, 0f, out var pa, out var ra, out _, out _);
        none = default;
        OutOfWith(slope, fist, Tip(-1f), ref none, 0f, out var pb, out var rb, out _, out _);
        Assert.True(
            Vector3.Distance(BoxCentre(pa, ra), BoxCentre(pb, rb)) > 0.3f,
            "the fresh solves do not flip: the case is not exercised"
        );
        // With memory, a second apart (past any turn limit), the side holds through the jitter.
        var memory = default(PackStrap.GroundMemory);
        OutOfWith(slope, fist, Tip(1f), ref memory, 0f, out var p0, out var r0, out _, out _);
        var first = BoxCentre(p0, r0);
        for (int i = 1; i <= 6; i++)
        {
            OutOfWith(
                slope,
                fist,
                Tip(i % 2 == 0 ? 1f : -1f),
                ref memory,
                i,
                out var p,
                out var r,
                out _,
                out _
            );
            Assert.True(Vector3.Distance(first, BoxCentre(p, r)) < 0.1f, $"tick {i}: flipped");
            Assert.InRange(slope.Depth(p, r), 0f, PackStrap.RestDepth + PackStrap.SideMargin);
        }
    }

    [Fact]
    public void JitterWhereThePackBeginsToLayOverDoesNotStandItUpAndDown()
    {
        // #317: a Jetpack held 41 degrees off plumb stood swung 30.9 degrees, and 5 mm lower lay at 81.
        var ground = new Plane(0f, 0f);
        static Vector3 Fist(float y) => new(0f, y, 0.3f);
        bool Lays(float y)
        {
            var fresh = default(PackStrap.GroundMemory);
            OutOfWith(ground, Fist(y), Tip(41f), ref fresh, 0f, out _, out _, out _, out _);
            return fresh.Laid;
        }
        float edge = 1.5f;
        while (!Lays(edge))
            edge -= 0.001f;
        Assert.True(edge > 0.3f, "no height lays it over: the case is not exercised");
        var memory = default(PackStrap.GroundMemory);
        OutOfWith(ground, Fist(edge), Tip(41f), ref memory, 0f, out _, out var laid, out _, out _);
        for (int i = 1; i <= 6; i++)
        {
            float y = edge + (i % 2 == 0 ? -0.002f : 0.003f);
            OutOfWith(ground, Fist(y), Tip(41f), ref memory, i, out var p, out var r, out _, out _);
            Assert.True(memory.Laid, $"tick {i}: stood up");
            Assert.True(
                TurnBetween(laid, r) < 10f * Deg,
                $"tick {i}: turned {TurnBetween(laid, r) / Deg:0}"
            );
            Assert.InRange(ground.Depth(p, r), 0f, PackStrap.RestDepth + 1e-4f);
        }
        // Raised clear of it, it stands.
        OutOfWith(ground, Fist(edge + 0.02f), Tip(41f), ref memory, 9f, out _, out _, out _, out _);
        Assert.False(memory.Laid);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(-1f)]
    public void AClearlyBetterSideIsTaken(float sign)
    {
        var fist = new Vector3(0f, 1.05f, 0.3f);
        var memory = default(PackStrap.GroundMemory);
        OutOfWith(new Plane(0.6f, 0f), fist, Tip(0.1f), ref memory, 0f, out _, out _, out _, out _);
        // A steep slope across the lay: one side runs into it, the other down it. Whichever side was kept, the pack
        // ends resting.
        var slope = new Plane(0.6f, 0f, sign * 1.2f);
        OutOfWith(slope, fist, Tip(0.1f), ref memory, 1f, out var pos, out var rot, out _, out _);
        Assert.InRange(slope.Depth(pos, rot), 0f, PackStrap.RestDepth + 1e-4f);
        Assert.True(StrapY(pos, rot) <= fist.Y + 1e-4f);
    }

    // Review r9: the memory belongs to the pack, not to the object solved, so Held and Worn share it; the limit works in
    // the hand's frame (the hand's own turn passes) and never leaves the pose in the ground.

    const float Tick = 0.02f;

    [Fact]
    public void HeldToWornAndBackKeepsTheSideAndTurnsNoFasterThanTheLimit()
    {
        var slope = new Plane(0.6f, -0.3f);
        var fist = new Vector3(0f, 0.95f, 0.3f);
        var memory = default(PackStrap.GroundMemory);
        // Held picks a side.
        OutOfWith(slope, fist, Tip(1f), ref memory, 0f, out var ph, out var rh, out _, out _);
        var side = BoxCentre(ph, rh);
        // Worn, a tick later, the hand a degree the other way: a fresh solve takes the other side, the pack's memory
        // does not.
        OutOfWith(slope, fist, Tip(-1f), ref memory, Tick, out var pw, out var rw, out _, out _);
        Assert.True(
            Vector3.Distance(side, BoxCentre(pw, rw)) < 0.1f,
            "the stand-in took the other side"
        );
        // Held again: the same side, turned no more than the limit allows in a tick.
        OutOfWith(
            slope,
            fist,
            Tip(1f),
            ref memory,
            2f * Tick,
            out var p2,
            out var r2,
            out _,
            out _
        );
        Assert.True(
            Vector3.Distance(side, BoxCentre(p2, r2)) < 0.1f,
            "Held again took the other side"
        );
        Assert.True(TurnBetween(r2, rw) / Deg <= (PackStrap.MaxGroundTurn * Tick) + 2f + 0.01f);
    }

    [Fact]
    public void AFastHandDropOntoLevelGroundStaysOutOfIt()
    {
        var level = new Plane(0.6f, 0f);
        var memory = default(PackStrap.GroundMemory);
        var hang = Tip(5f);
        // High and clear, then dropped low in one tick, then held there.
        for (int i = 0; i < 20; i++)
        {
            var fist = new Vector3(0f, i == 0 ? 2f : 1.05f, 0.3f);
            OutOfWith(
                level,
                fist,
                hang,
                ref memory,
                i * Tick,
                out var pos,
                out var rot,
                out _,
                out _
            );
            Assert.InRange(level.Depth(pos, rot), 0f, PackStrap.RestDepth + 1e-4f);
            Assert.True(StrapY(pos, rot) <= fist.Y + 1e-4f, $"tick {i}: strap over the fist");
        }
    }

    [Fact]
    public void ASnapTurnOfTheHandIsFollowedAtOnce()
    {
        var level = new Plane(0.6f, 0f);
        var fist = new Vector3(0f, 1.05f, 0.3f);
        var memory = default(PackStrap.GroundMemory);
        var hang = Tip(5f);
        Quaternion rot = default;
        for (int i = 0; i < 10; i++)
            OutOfWith(level, fist, hang, ref memory, i * Tick, out _, out rot, out _, out _);
        // A 45 degree snap turn about the vertical through the strap: the laid pack turns with the hand that tick.
        var snap = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 45f * Deg);
        OutOfWith(
            level,
            fist,
            snap * hang,
            ref memory,
            10 * Tick,
            out var p,
            out var r,
            out _,
            out _
        );
        Assert.True(
            TurnBetween(r, snap * rot) / Deg < 1f,
            $"{TurnBetween(r, snap * rot) / Deg} deg off the turned pose"
        );
        Assert.InRange(level.Depth(p, r), 0f, PackStrap.RestDepth + 1e-4f);
    }

    [Fact]
    public void AHandRaisedOffTheGroundLetsThePackHangAtTheLimit()
    {
        var level = new Plane(0.6f, 0f);
        var memory = default(PackStrap.GroundMemory);
        var hang = Tip(5f);
        Quaternion last = default;
        for (int i = 0; i < 10; i++)
            OutOfWith(
                level,
                new Vector3(0f, 1.05f, 0.3f),
                hang,
                ref memory,
                i * Tick,
                out _,
                out last,
                out _,
                out _
            );
        Assert.True(
            TurnBetween(last, hang) / Deg > 30f,
            "not laid over: the case is not exercised"
        );
        // The hand comes up clear in one tick: the pack swings back toward hanging, a tick's share at a time.
        var high = new Vector3(0f, 2f, 0.3f);
        for (int i = 10; i < 80; i++)
        {
            OutOfWith(
                level,
                high,
                hang,
                ref memory,
                i * Tick,
                out var pos,
                out var rot,
                out _,
                out _
            );
            Assert.True(
                TurnBetween(rot, last) / Deg <= (PackStrap.MaxGroundTurn * Tick) + 0.01f,
                $"tick {i}"
            );
            Assert.InRange(level.Depth(pos, rot), 0f, PackStrap.RestDepth + 1e-4f);
            last = rot;
        }
        Assert.True(TurnBetween(last, hang) / Deg < 0.1f, "never came back to hanging");
    }

    [Fact]
    public void APackTakenFromTheGameWeldEasesFromWhereTheWeldHeldIt()
    {
        // vr.594b: at a get-up the game's weld holds the pack where it chose; the free carry then drove it straight to
        // its laid place and the hip spiked to 3.1 m/s. Seeded with the welded pose, the ground's turn eases from it.
        var high = new Vector3(0f, 2f, 0.3f);
        var hang = Tip(5f);
        var welded = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 80f * Deg) * hang;
        var memory = default(PackStrap.GroundMemory);
        memory.Seed(hang, welded, 0f);
        OutOfWith(
            new Plane(-1f, 0f),
            high,
            hang,
            ref memory,
            Tick,
            out _,
            out var rot,
            out _,
            out _
        );
        float turned = TurnBetween(rot, welded) / Deg;
        Assert.InRange(turned, 1f, (PackStrap.MaxGroundTurn * Tick) + 0.01f);
    }
}
