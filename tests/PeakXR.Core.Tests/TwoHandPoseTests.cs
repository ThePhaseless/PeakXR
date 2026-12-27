using System.Collections.Generic;

namespace PeakXR.Core.Tests;

public class TwoHandPoseTests
{
    static readonly Vector3 Up = new(0f, 1f, 0f);

    // A box held at its ends: grips 0.4 m apart along item +X, its up item +Y.
    static readonly Vector3 GripA = new(-0.2f, 0f, 0f);
    static readonly Vector3 GripB = new(0.2f, 0f, 0f);

    static void Solve(
        Vector3 hand1,
        Vector3 hand2,
        Vector3 grip1,
        Vector3 grip2,
        out Vector3 pos,
        out Quaternion rot
    )
    {
        var axis = Vector3.Normalize(hand2 - hand1);
        var up = Up;
        TwoHandPose.Solve(
            hand1,
            hand2,
            Up,
            Up,
            grip1,
            grip2,
            Up,
            ref axis,
            ref up,
            out pos,
            out rot
        );
    }

    [Fact]
    public void Item_SitsAtTheMidpoint_AlongTheHandToHandAxis()
    {
        var h1 = new Vector3(1f, 1f, 0f);
        var h2 = new Vector3(1f, 1f, 0.4f);
        Solve(h1, h2, GripA, GripB, out var pos, out var rot);
        // Grips land on the hands, the grip axis runs from hand 1 to hand 2, the item's up stays up.
        TestUtil.Near(h1, pos + UnityQuat.Rotate(rot, GripA));
        TestUtil.Near(h2, pos + UnityQuat.Rotate(rot, GripB));
        TestUtil.Near(Up, UnityQuat.Rotate(rot, Up));
    }

    [Fact]
    public void SpacingMismatch_IsSplitEvenly()
    {
        // The hands 0.6 m apart on grips 0.4 m apart: each grip is 0.1 m inside its hand, none exact.
        var h1 = new Vector3(0f, 1f, 0f);
        var h2 = new Vector3(0.6f, 1f, 0f);
        Solve(h1, h2, GripA, GripB, out var pos, out var rot);
        var g1 = pos + UnityQuat.Rotate(rot, GripA);
        var g2 = pos + UnityQuat.Rotate(rot, GripB);
        TestUtil.Near(0.1f, Vector3.Distance(h1, g1));
        TestUtil.Near(0.1f, Vector3.Distance(h2, g2));
        TestUtil.Near((h1 + h2) * 0.5f, (g1 + g2) * 0.5f);
    }

    [Theory]
    [InlineData(0.6f)]
    [InlineData(0.3f)]
    public void HoldFirst_KeepsTheFirstGripOnItsHand_TheSecondTakesTheMismatch(float spacing)
    {
        // A book opening between still hands: its grips spread 0.4 m apart against hands `spacing` apart.
        var h1 = new Vector3(0f, 1f, 0f);
        var h2 = new Vector3(spacing, 1f, 0f);
        Solve(h1, h2, GripA, GripB, out _, out var split);
        var axis = Vector3.Normalize(h2 - h1);
        var up = Up;
        TwoHandPose.Solve(
            h1,
            h2,
            Up,
            Up,
            GripA,
            GripB,
            Up,
            ref axis,
            ref up,
            out var pos,
            out var rot,
            holdFirst: true
        );
        TestUtil.Near(h1, pos + UnityQuat.Rotate(rot, GripA));
        TestUtil.Near(
            MathF.Abs(spacing - 0.4f),
            Vector3.Distance(h2, pos + UnityQuat.Rotate(rot, GripB))
        );
        // The turn is the split solve's: only where the item sits along the hands changes.
        TestUtil.Near(1f, MathF.Abs(Quaternion.Dot(split, rot)), 1e-5f);
    }

    [Fact]
    public void BothHandsRoll_TheItemRollsWithThem_OneHandRolls_Half()
    {
        var h1 = new Vector3(-0.2f, 1f, 0.4f);
        var h2 = new Vector3(0.2f, 1f, 0.4f);
        var tilt = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 40f * UnityQuat.Deg2Rad);
        var rolled = UnityQuat.Rotate(tilt, Up);
        var axis = Vector3.UnitX;
        var up = Up;
        TwoHandPose.Solve(
            h1,
            h2,
            rolled,
            rolled,
            GripA,
            GripB,
            Up,
            ref axis,
            ref up,
            out _,
            out var both
        );
        TestUtil.Near(rolled, UnityQuat.Rotate(both, Up));
        TwoHandPose.Solve(
            h1,
            h2,
            rolled,
            Up,
            GripA,
            GripB,
            Up,
            ref axis,
            ref up,
            out _,
            out var one
        );
        var half = UnityQuat.Rotate(
            Quaternion.CreateFromAxisAngle(Vector3.UnitX, 20f * UnityQuat.Deg2Rad),
            Up
        );
        TestUtil.Near(half, UnityQuat.Rotate(one, Up));
    }

    [Fact]
    public void HandsTogether_KeepTheLastAxis()
    {
        // The hands meet (1 cm apart, any direction): the axis is noise, so the last one holds.
        var axis = Vector3.UnitX;
        var up = Up;
        var h = new Vector3(0f, 1f, 0.4f);
        TwoHandPose.Solve(
            h,
            h + new Vector3(0f, 0f, 0.01f),
            Up,
            Up,
            GripA,
            GripB,
            Up,
            ref axis,
            ref up,
            out var pos,
            out var rot
        );
        TestUtil.Near(Vector3.UnitX, axis);
        TestUtil.Near(Vector3.UnitX, Vector3.Normalize(UnityQuat.Rotate(rot, GripB - GripA)));
        TestUtil.Near(
            h + new Vector3(0f, 0f, 0.005f),
            pos + UnityQuat.Rotate(rot, (GripA + GripB) * 0.5f)
        );
    }

    [Fact]
    public void UpAlongTheAxis_KeepsTheLastUp()
    {
        // Both hands' up runs along the hand-to-hand axis: no roll can be read, the last up holds.
        var axis = Vector3.UnitX;
        var up = Up;
        TwoHandPose.Solve(
            new Vector3(-0.2f, 1f, 0f),
            new Vector3(0.2f, 1f, 0f),
            Vector3.UnitX,
            Vector3.UnitX,
            GripA,
            GripB,
            Up,
            ref axis,
            ref up,
            out _,
            out var rot
        );
        TestUtil.Near(Up, up);
        TestUtil.Near(Up, UnityQuat.Rotate(rot, Up));
    }

    [Fact]
    public void Capture_KeepsTheFrontWhereTheOneHandHoldShowedIt()
    {
        // One hand shows the front (item -Z) to the eyes at world -Z. The second hand closes behind and to the side,
        // so the grip axis must swing about 150 degrees: turning the shortest way about the first hand carried the
        // front round to face away (the old rule); the captured up keeps it facing the eyes.
        var front = new Vector3(0f, 0f, -1f);
        var axisLocal = Vector3.Normalize(GripA - GripB); // grips: hand 1 on B, hand 2 on A (item -X)
        var upLocal = TwoHandPose.UpLocal(axisLocal, front);
        var oneHand = Quaternion.Identity;
        var a0 = Vector3.Normalize(new Vector3(0.9f, 0f, 0.44f));
        var hand1 = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.3f);
        var hand2 = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -0.5f);
        TwoHandPose.Capture(
            oneHand,
            upLocal,
            a0,
            hand1,
            hand2,
            out var v1,
            out var v2,
            out var up0
        );
        var axis = a0;
        var up = up0;
        var h1 = new Vector3(0f, 1f, 0.4f);
        TwoHandPose.Solve(
            h1,
            h1 + a0 * 0.4f,
            UnityQuat.Rotate(hand1, v1),
            UnityQuat.Rotate(hand2, v2),
            GripB,
            GripA,
            upLocal,
            ref axis,
            ref up,
            out _,
            out var rot
        );
        Assert.True(Vector3.Dot(UnityQuat.Rotate(rot, front), -Vector3.UnitZ) > 0.85f);
        var oldRule = GripMath.AlignAxis(oneHand, axisLocal, a0);
        Assert.True(Vector3.Dot(UnityQuat.Rotate(oldRule, front), -Vector3.UnitZ) < 0f);
    }

    [Fact]
    public void Capture_HandsUpAreTheItemUpInEachHand()
    {
        // At the join each hand's up (in its own frame) turns back into the same world up: no roll jump.
        var h1 = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1f);
        var h2 = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -0.7f);
        TwoHandPose.Capture(
            Quaternion.Identity,
            Up,
            Vector3.UnitX,
            h1,
            h2,
            out var v1,
            out var v2,
            out var up0
        );
        TestUtil.Near(Up, up0);
        TestUtil.Near(Up, UnityQuat.Rotate(h1, v1));
        TestUtil.Near(Up, UnityQuat.Rotate(h2, v2));
    }

    [Fact]
    public void UpLocal_IsThePreferredSideAcrossTheAxis_ElseAnyAcross()
    {
        TestUtil.Near(
            Up,
            TwoHandPose.UpLocal(Vector3.UnitX, Vector3.Normalize(new Vector3(0.5f, 1f, 0f)))
        );
        var any = TwoHandPose.UpLocal(Vector3.UnitY, Up);
        TestUtil.Near(1f, any.Length());
        TestUtil.Near(0f, Vector3.Dot(any, Vector3.UnitY));
    }

    [Theory]
    // Near Hand_L (within reach): the palm snaps onto it. On the body farther off: it stays where it closed.
    [InlineData(0.1f, true, true)]
    [InlineData(0.4f, true, false)]
    [InlineData(0.1f, false, false)]
    public void SecondGrip_SnapsOntoTheGripOnlyNearIt(float off, bool hasGrip, bool snaps)
    {
        var grip = new Vector3(-0.3f, 0f, 0f);
        var hand = grip + new Vector3(0f, off, 0f);
        var got = TwoHandPose.SecondGrip(hand, hasGrip, grip, 0.25f);
        TestUtil.Near(snaps ? grip : hand, got);
    }

    [Fact]
    public void Blend_StartsAtTheOneHandPoseAndEndsBetweenTheHands()
    {
        var aPos = new Vector3(0f, 1f, 0f);
        var aRot = Quaternion.Identity;
        var bPos = new Vector3(0.2f, 1f, 0f);
        var bRot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1f);
        TwoHandPose.Blend(aPos, aRot, bPos, bRot, TwoHandPose.Weight(0f), out var p0, out var r0);
        TestUtil.Near(aPos, p0);
        TestUtil.SameRotation(aRot, r0);
        TwoHandPose.Blend(
            aPos,
            aRot,
            bPos,
            bRot,
            TwoHandPose.Weight(HoldHands.EaseSeconds),
            out var p1,
            out var r1
        );
        TestUtil.Near(bPos, p1);
        TestUtil.SameRotation(bRot, r1);
        // Eased: barely moved after the first frame at 90 Hz, so a join or release never jumps.
        TwoHandPose.Blend(aPos, aRot, bPos, bRot, TwoHandPose.Weight(1f / 90f), out var pf, out _);
        Assert.True(Vector3.Distance(aPos, pf) < 0.01f);
        Assert.True(TwoHandPose.Weight(-1f) == 0f && TwoHandPose.Weight(10f) == 1f);
    }

    [Theory]
    // a == b is today's single grip.
    [InlineData(0.1f, true, true)]
    [InlineData(0.4f, true, false)]
    [InlineData(0.1f, false, false)]
    public void SecondGripOnLine_WithOnePointMatchesSecondGrip(float off, bool hasGrip, bool snaps)
    {
        var grip = new Vector3(-0.3f, 0f, 0f);
        var hand = grip + new Vector3(0f, off, 0f);
        var got = TwoHandPose.SecondGripOnLine(hand, hasGrip, grip, grip, 0.25f);
        TestUtil.Near(TwoHandPose.SecondGrip(hand, hasGrip, grip, 0.25f), got);
        TestUtil.Near(snaps ? grip : hand, got);
    }

    [Fact]
    public void SecondGripOnLine_ProjectsOntoTheSegmentAndClampsAtItsEnds()
    {
        var a = new Vector3(0f, -0.2f, 0f);
        var b = new Vector3(0f, 0.2f, 0f);
        // Beside the middle: its projection.
        TestUtil.Near(
            new Vector3(0f, 0.05f, 0f),
            TwoHandPose.SecondGripOnLine(new Vector3(0.1f, 0.05f, 0f), true, a, b, 0.25f)
        );
        // Past an end: that end.
        TestUtil.Near(
            b,
            TwoHandPose.SecondGripOnLine(new Vector3(0.05f, 0.3f, 0f), true, a, b, 0.25f)
        );
        // Out of reach of the whole segment: where the hand closed.
        var far = new Vector3(0.4f, 0f, 0f);
        TestUtil.Near(far, TwoHandPose.SecondGripOnLine(far, true, a, b, 0.25f));
    }

    // #452 FistOut surfaces: a face (the item fills y < 0), a ball and a stick along z.
    static float Face(Vector3 p) => MathF.Max(0f, p.Y);

    static Func<Vector3, float> Ball(float r) => p => MathF.Max(0f, p.Length() - r);

    static Func<Vector3, float> Stick(float r) =>
        p => MathF.Max(0f, MathF.Sqrt(p.X * p.X + p.Y * p.Y) - r);

    static void AssertSeated(Func<Vector3, float> gapAt, Vector3 fist, Vector3 shift)
    {
        var gap = gapAt(fist + shift);
        Assert.True(
            gap >= TwoHandPose.FistClear
                && gap <= TwoHandPose.FistClear + TwoHandPose.OutStep + 1e-4f,
            $"fist {gap} m off after a shift of {shift}"
        );
    }

    static void AssertAlong(Vector3 dir, Vector3 shift) =>
        TestUtil.Near(Vector3.Normalize(dir), Vector3.Normalize(shift), 1e-5f);

    [Theory]
    // Bone gaps judged by vr.14f (run sweep-14f) with the fist 0.07 m straight into the item.
    [InlineData("AncientIdol R", 0.031f)]
    [InlineData("AncientIdol L", 0.051f)]
    [InlineData("C_Rook_f R", 0.022f)]
    [InlineData("C_Rook_f L", 0.036f)]
    [InlineData("C_Rook_m R", 0.026f)]
    [InlineData("C_Rook_m L", 0.038f)]
    [InlineData("PortableStovetopItem R", 0.025f)]
    [InlineData("PortableStovetopItem L", 0.040f)]
    [InlineData("Shell Big L", 0.048f)]
    [InlineData("Warpsketball R", 0.046f)]
    [InlineData("Warpsketball L", 0.032f)]
    public void FistOut_FistSunkIntoAFace_GoesOutTheWristsWay(string item, float boneGap)
    {
        var bone = new Vector3(0f, boneGap, 0f);
        var fist = new Vector3(0f, boneGap - 0.07f, 0f);
        // Inside, the fist is its own nearest point: way 0 is zero. Ways 1 and 2 tie: the earlier one wins.
        Vector3[] ways = [Vector3.Zero, new Vector3(0f, boneGap, 0f), bone - fist];
        var shift = TwoHandPose.FistOut(fist, ways, Face, out int way);
        Assert.True(way == 1, $"{item}: way {way}");
        AssertAlong(Up, shift);
        AssertSeated(Face, fist, shift);
    }

    [Theory]
    // Fists outside the item but under the clearance, as judged by vr.14f; 0.030 is inside the 1 mm margin.
    [InlineData("Glizzy R", 0.007f)]
    [InlineData("BingBong R", 0.008f)]
    [InlineData("C_Knight L", 0.010f)]
    [InlineData("C_Bishop_f R", 0.017f)]
    [InlineData("BingBong L", 0.017f)]
    [InlineData("C_King R", 0.020f)]
    [InlineData("C_Knight R", 0.022f)]
    [InlineData("margin", 0.030f)]
    public void FistOut_FistNearTheFace_GoesOutItsOwnWay(string item, float gap)
    {
        var fist = new Vector3(0f, gap, 0f);
        var bone = new Vector3(0f, gap + 0.07f, 0f);
        Vector3[] ways = [new Vector3(0f, gap, 0f), bone, bone - fist];
        var shift = TwoHandPose.FistOut(fist, ways, Face, out int way);
        Assert.True(way == 0, $"{item}: way {way}");
        AssertAlong(Up, shift);
        AssertSeated(Face, fist, shift);
    }

    [Fact]
    public void FistOut_WarpsketballBall_GoesOutTheWristsWay()
    {
        var ball = Ball(0.2445f);
        var bone = new Vector3(0.2445f + 0.046f, 0f, 0f);
        var fist = bone - new Vector3(0.07f, 0f, 0f);
        Vector3[] ways = [Vector3.Zero, new Vector3(0.046f, 0f, 0f), bone - fist];
        var shift = TwoHandPose.FistOut(fist, ways, ball, out int way);
        Assert.Equal(1, way);
        AssertAlong(new Vector3(1f, 0f, 0f), shift);
        AssertSeated(ball, fist, shift);
    }

    [Fact]
    public void FistOut_GlizzyStick_GoesOutItsOwnWay()
    {
        var stick = Stick(0.02f);
        var fist = new Vector3(0.027f, 0f, 0f);
        var bone = new Vector3(0.097f, 0f, 0f);
        Vector3[] ways = [new Vector3(0.007f, 0f, 0f), new Vector3(0.077f, 0f, 0f), bone - fist];
        var shift = TwoHandPose.FistOut(fist, ways, stick, out int way);
        Assert.Equal(0, way);
        AssertAlong(new Vector3(1f, 0f, 0f), shift);
        AssertSeated(stick, fist, shift);
    }

    [Fact]
    public void FistOut_HandReachingInFromTheSide_TakesTheShorterWay()
    {
        // The Apple: straight up takes 9 steps, back along the slanted hand 11.
        var bone = new Vector3(0f, 0.06f, 0f);
        var fist = new Vector3(0.06f, -0.01f, 0f);
        Vector3[] ways = [Vector3.Zero, new Vector3(0f, 0.06f, 0f), bone - fist];
        var shift = TwoHandPose.FistOut(fist, ways, Face, out int way);
        Assert.Equal(1, way);
        Assert.Equal(0f, shift.X);
        Assert.InRange(shift.Y, 0.041f, 0.041f + TwoHandPose.OutStep + 1e-4f);
        AssertSeated(Face, fist, shift);
    }

    [Theory]
    [InlineData(TwoHandPose.FistClear)]
    [InlineData(0.034f)]
    [InlineData(0.055f)]
    public void FistOut_FistClear_StaysAsItClosed(float gap)
    {
        var fist = new Vector3(0f, gap, 0f);
        Vector3[] ways = [Up, Up, Up];
        Assert.Equal(Vector3.Zero, TwoHandPose.FistOut(fist, ways, Face, out int way));
        Assert.Equal(-1, way);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void FistOut_NothingMeasured_StaysAsItClosed(float reading)
    {
        Vector3[] ways = [Up, Up, Up];
        Assert.Equal(
            Vector3.Zero,
            TwoHandPose.FistOut(Vector3.Zero, ways, _ => reading, out int way)
        );
        Assert.Equal(-1, way);
    }

    [Theory]
    // The wrist is inside too, so only the way back along the hand is left, and it is longer than a fist sunk to the wrist.
    [InlineData("straight in", 0f)]
    [InlineData("slanted right", 0.03f)]
    [InlineData("slanted left", -0.03f)]
    public void FistOut_WristInsideToo_GoesBackAlongTheHand(string hand, float side)
    {
        var bone = new Vector3(0f, -0.054f, 0f);
        var fist = bone + 0.07f * Vector3.Normalize(new Vector3(side, -0.07f, 0f));
        Vector3[] ways = [Vector3.Zero, Vector3.Zero, bone - fist];
        var shift = TwoHandPose.FistOut(fist, ways, Face, out int way);
        Assert.True(way == 2, $"{hand}: way {way}");
        AssertAlong(bone - fist, shift);
        AssertSeated(Face, fist, shift);
    }

    [Fact]
    public void FistOut_NoWayClears_StaysAsItClosed()
    {
        // Deep in a large item: OutMaxRun along every way is still inside.
        var fist = new Vector3(0.5f, 0f, 0f);
        var bone = new Vector3(0.57f, 0f, 0f);
        Vector3[] ways = [Vector3.Zero, Vector3.Zero, bone - fist];
        Assert.Equal(Vector3.Zero, TwoHandPose.FistOut(fist, ways, Ball(1f), out int way));
        Assert.Equal(-1, way);
    }

    [Fact]
    public void FistOut_WayShorterThanWayMin_IsSkipped()
    {
        var fist = new Vector3(0f, -0.01f, 0f);
        var tiny = new Vector3(0f, TwoHandPose.WayMin * 0.9f, 0f);
        Assert.Equal(Vector3.Zero, TwoHandPose.FistOut(fist, [tiny], Face, out int alone));
        Assert.Equal(-1, alone);
        // The skipped way would have won; the slanted one is taken instead.
        var shift = TwoHandPose.FistOut(
            fist,
            [tiny, new Vector3(-0.06f, 0.07f, 0f)],
            Face,
            out int way
        );
        Assert.Equal(1, way);
        AssertSeated(Face, fist, shift);
    }

    [Fact]
    public void FistOut_WayLength_DoesNotMatter()
    {
        var fist = new Vector3(0.06f, -0.01f, 0f);
        var slant = new Vector3(-0.06f, 0.07f, 0f);
        var once = TwoHandPose.FistOut(fist, [slant], Face, out int wayOnce);
        var twice = TwoHandPose.FistOut(fist, [slant * 2f], Face, out int wayTwice);
        Assert.Equal(0, wayOnce);
        Assert.Equal(wayOnce, wayTwice);
        TestUtil.Near(once, twice, 1e-6f);
    }

    [Fact]
    public void FistOut_MirrorsForTheOtherHand()
    {
        static Vector3 Mirror(Vector3 v) => new(-v.X, v.Y, v.Z);
        // Only the slanted way back along the hand: the shift has an X to mirror.
        var fist = new Vector3(0.06f, -0.01f, 0.02f);
        var bone = new Vector3(0f, 0.06f, 0.01f);
        var right = TwoHandPose.FistOut(fist, [Vector3.Zero, bone - fist], Face, out int wayR);
        var left = TwoHandPose.FistOut(
            Mirror(fist),
            [Vector3.Zero, Mirror(bone - fist)],
            Face,
            out int wayL
        );
        Assert.Equal(1, wayR);
        Assert.Equal(wayR, wayL);
        Assert.NotEqual(0f, right.X);
        TestUtil.Near(Mirror(right), left, 1e-6f);
    }

    [Theory]
    // Torch: the game grip sits 0.037 off, so a fist sliding into the item (gap 0) is refused.
    [InlineData(0f, 0.037f, false)]
    // Parasol: the game grip is already inside, so inside stays allowed.
    [InlineData(0f, 0f, true)]
    [InlineData(0.04f, 0.037f, true)]
    [InlineData(0.048f, 0.037f, false)]
    // The game grip's own fist is off the item (the Glider's, 0.270 m off its collider): nothing to slide along.
    [InlineData(0.27f, 0.27f, false)]
    [InlineData(0.10f, 0.10f, true)]
    public void LineFistOk_KeepsTheFistOnTheItemNoFartherOff(float gap, float gap0, bool ok) =>
        Assert.Equal(ok, TwoHandPose.LineFistOk(gap, gap0));

    [Theory]
    [InlineData(-0.09f, -0.086f, true)]
    [InlineData(-0.08f, -0.086f, false)]
    // Past LineMainClear the fist only has to stay 0.10 from the main one.
    [InlineData(0.10f, 0.3f, true)]
    [InlineData(0.09f, 0.3f, false)]
    // No side of the main hand to stay on.
    [InlineData(0.2f, 0f, false)]
    [InlineData(-0.2f, 0f, false)]
    [InlineData(0f, 0f, false)]
    public void LineClearOfMain_KeepsTheFistOnItsSideOfTheMainHand(
        float along,
        float along0,
        bool ok
    ) => Assert.Equal(ok, TwoHandPose.LineClearOfMain(along, along0));

    [Fact]
    public void LineExtent_WalksBothWaysToTheFirstFailingStep()
    {
        TwoHandPose.LineExtent(s => s >= -0.13f && s <= 0.01f, out var lo, out var hi);
        TestUtil.Near(-0.12f, lo);
        TestUtil.Near(0f, hi);

        // A gap in the run stops the walk there, even if later steps pass again.
        TwoHandPose.LineExtent(s => s < 0.05f || s > 0.07f, out _, out hi);
        TestUtil.Near(0.04f, hi);

        // Nothing passes at the grip itself: no line.
        TwoHandPose.LineExtent(s => MathF.Abs(s) > 0.001f, out lo, out hi);
        Assert.Equal(0f, lo);
        Assert.Equal(0f, hi);
    }

    [Fact]
    public void LineExtent_StopsAtLineMaxRun()
    {
        var calls = 0;
        TwoHandPose.LineExtent(
            _ =>
            {
                calls++;
                return true;
            },
            out var lo,
            out var hi
        );
        TestUtil.Near(-TwoHandPose.LineMaxRun, lo);
        TestUtil.Near(TwoHandPose.LineMaxRun, hi);
        Assert.Equal(61, calls);
    }

    public static TheoryData<int> StepCases => new() { 0, 1, 2, 3, 4, 5 };

    static Func<float, bool> StepCase(int i) =>
        i switch
        {
            0 => _ => true,
            1 => s => MathF.Abs(s) > 0.001f,
            2 => s => s >= -0.13f && s <= 0.01f,
            3 => s => s < 0.05f || s > 0.07f,
            4 => s => s > -0.01f && s < 0.33f,
            _ => s => MathF.Abs(s) < 0.01f,
        };

    [Theory]
    [MemberData(nameof(StepCases))]
    public void LineExtentSteps_ProbesAndEndsAsLineExtent(int i)
    {
        var ok = StepCase(i);
        var probed = new List<float>();
        TwoHandPose.LineExtent(
            t =>
            {
                probed.Add(t);
                return ok(t);
            },
            out var lo,
            out var hi
        );
        var stepped = new List<float>();
        var run = new TwoHandPose.LineRun();
        var steps = TwoHandPose.LineExtentSteps(
            t =>
            {
                stepped.Add(t);
                return ok(t);
            },
            run
        );
        int yields = 0;
        while (steps.MoveNext())
        {
            yields++;
            // One probe per step: the time-sliced walk stops after the probe that crosses its budget.
            Assert.Equal(yields, stepped.Count);
        }
        Assert.Equal(probed, stepped);
        Assert.Equal(lo, run.Lo);
        Assert.Equal(hi, run.Hi);
    }

    [Fact]
    public void LineExtent_TorchRowWalksDownTheShaftOnly()
    {
        // Torch from hold-points.csv: a stick along item y, the main hand above Hand_L.
        var min = new Vector3(-0.067f, -0.126f, -0.059f);
        var max = new Vector3(0.060f, 0.522f, 0.077f);
        var handR = new Vector3(0.077f, 0.113f, -0.113f);
        var handL = new Vector3(-0.118f, 0.018f, -0.108f);
        var u = Vector3.UnitY;
        var fistR = handR + new Vector3(-0.07f, 0.003f, 0.06f);
        Vector3 FistL(float s) => handL + s * u + new Vector3(0.07f, 0f, 0.06f);
        // The shaft as a cylinder of radius 0.06 on the bounds' centre line, flat-ended.
        var cx = (min.X + max.X) * 0.5f;
        var cz = (min.Z + max.Z) * 0.5f;
        float Gap(Vector3 p)
        {
            var radial = MathF.Max(
                0f,
                MathF.Sqrt((p.X - cx) * (p.X - cx) + (p.Z - cz) * (p.Z - cz)) - 0.06f
            );
            var axial = MathF.Max(0f, MathF.Max(min.Y - p.Y, p.Y - max.Y));
            return MathF.Sqrt(radial * radial + axial * axial);
        }
        var gap0 = Gap(FistL(0f));
        var along0 = Vector3.Dot(FistL(0f) - fistR, u);
        TwoHandPose.LineExtent(
            s =>
                TwoHandPose.LineFistOk(Gap(FistL(s)), gap0)
                && TwoHandPose.LineClearOfMain(Vector3.Dot(FistL(s) - fistR, u), along0),
            out var lo,
            out var hi
        );
        Assert.Equal(0f, hi);
        Assert.True(lo < 0f);
        Assert.True(hi - lo >= TwoHandPose.LineMinLength);
        // It stops near the shaft's foot, not out in the air below it.
        Assert.True(handL.Y + lo > min.Y - 0.03f);
    }

    // A main hand's two-hand grip: 2 mm off its controller bone, rolled 8 degrees about the bone's forward.
    static readonly Vector3 ReleaseOff = new(0.002f, 0f, 0f);
    static readonly Quaternion ReleaseRoll = UnityQuat.Euler(0f, 0f, 8f);

    [Fact]
    public void ReleaseGrip_StartsOnTheTwoHandGripAndEndsOnTheBone()
    {
        var bone = new Vector3(0f, 1f, 0.3f);
        var boneRot = UnityQuat.Euler(0f, 20f, 0f);
        var grip = bone + UnityQuat.Rotate(boneRot, ReleaseOff);
        var gripRot = UnityQuat.Mul(boneRot, ReleaseRoll);
        TwoHandPose.GripOff(bone, boneRot, grip, gripRot, out var off, out var offRot);

        // Released where it was captured: still on the grip.
        TwoHandPose.ReleaseGrip(bone, boneRot, off, offRot, 0f, out var p0, out var r0);
        TestUtil.Near(grip, p0, 1e-5f);
        TestUtil.SameRotation(gripRot, r0);

        // The controller moved and turned since: the grip rides it at 0 and the hand is on the bone at 1.
        var moved = new Vector3(0.1f, 1.05f, 0.25f);
        var movedRot = UnityQuat.Mul(UnityQuat.Euler(0f, 35f, 0f), UnityQuat.Euler(5f, 0f, 0f));
        TwoHandPose.ReleaseGrip(moved, movedRot, off, offRot, 0f, out var m0, out var mr0);
        TestUtil.Near(moved + UnityQuat.Rotate(movedRot, ReleaseOff), m0, 1e-5f);
        TestUtil.SameRotation(UnityQuat.Mul(movedRot, ReleaseRoll), mr0);
        TwoHandPose.ReleaseGrip(moved, movedRot, off, offRot, 1f, out var m1, out var mr1);
        TestUtil.Near(moved, m1, 1e-5f);
        TestUtil.SameRotation(movedRot, mr1);
    }

    [Theory]
    [InlineData(45)]
    [InlineData(90)]
    public void ReleaseGrip_TurnsAFarPointNoFasterThanTheItemsEase(int hz)
    {
        // A still bone; the point a book's origin sits at, 0.15 m off the grip across the roll axis.
        var bone = new Vector3(0f, 1f, 0.3f);
        var boneRot = UnityQuat.Euler(0f, 20f, 0f);
        var far = new Vector3(0f, 0.15f, 0f);
        TwoHandPose.GripOff(
            bone,
            boneRot,
            bone + UnityQuat.Rotate(boneRot, ReleaseOff),
            UnityQuat.Mul(boneRot, ReleaseRoll),
            out var off,
            out var offRot
        );
        Vector3 FarAt(float h)
        {
            TwoHandPose.ReleaseGrip(bone, boneRot, off, offRot, h, out var p, out var r);
            return p + UnityQuat.Rotate(r, far);
        }
        var net = Vector3.Distance(FarAt(0f), FarAt(1f));
        Assert.True(net > 0.015f, $"net {net}");

        var dt = 1f / hz;
        var last = FarAt(0f);
        for (var i = 1; i * dt <= 0.3f; i++)
        {
            var now = FarAt(HoldHands.Ease(i * dt, HoldHands.EaseSeconds));
            var step = Vector3.Distance(last, now);
            Assert.False(
                HoldHands.ReleaseJumped(step, dt, net, 1e-4f),
                $"step {step} at frame {i}"
            );
            last = now;
        }
        // The old early return dropped the whole grip in one tick: a jump even with the book's margin.
        Assert.True(HoldHands.ReleaseJumped(net, dt, net, 0.005f));
    }
}
