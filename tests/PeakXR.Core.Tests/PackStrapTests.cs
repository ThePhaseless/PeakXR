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

    // A capped lift leaves the place in the ground and the world holds the real pack back where it rests: the Worn
    // stand-in keeps that rest, not the place, so it is never drawn in the sand (#257, vr.594).

    [Theory]
    [InlineData(0.1f, 0.1f, false)]
    [InlineData(0.139f, 0.023f, true)]
    [InlineData(0.0105f, 0.01f, false)]
    public void ALiftIsCappedOnlyWhenTheGroundAskedForMore(float asked, float lift, bool capped) =>
        Assert.Equal(capped, PackStrap.Capped(asked, lift));

    [Fact]
    public void TheRestRidesThePlaceAsTheHandMoves()
    {
        var place = new Vector3(0.2f, 0.5f, 1f);
        var placeRot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.4f);
        // vr.594: the real pack 0.072 m and 16 degrees off its capped place.
        var real = place + new Vector3(0.03f, 0.06f, -0.025f);
        var realRot = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 16f * Deg) * placeRot;
        var rest = PackStrap.Rest.Of(place, placeRot, real, realRot);
        Assert.True(rest.Kept);

        var p = place;
        var r = placeRot;
        rest.Apply(ref p, ref r);
        TestUtil.Near(real, p);
        Assert.True(MathF.Abs(Quaternion.Dot(realRot, r)) > 0.99999f);

        // The hand moved and turned: the pack keeps its rest in the place's frame.
        var moved = new Vector3(-0.3f, 0.4f, 0.8f);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.7f);
        var movedRot = turn * placeRot;
        p = moved;
        r = movedRot;
        rest.Apply(ref p, ref r);
        TestUtil.Near(moved + UnityQuat.Rotate(turn, real - place), p);
        Assert.True(MathF.Abs(Quaternion.Dot(turn * realRot, r)) > 0.99999f);
    }

    [Fact]
    public void NoRestLeavesThePlace()
    {
        var p = new Vector3(1f, 2f, 3f);
        var r = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.3f);
        var (p0, r0) = (p, r);
        Assert.False(PackStrap.Rest.None.Kept);
        PackStrap.Rest.None.Apply(ref p, ref r);
        Assert.Equal(p0, p);
        Assert.Equal(r0, r);
    }
}
