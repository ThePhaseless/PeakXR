namespace PeakXR.Core.Tests;

public class ArmPoseJudgeTests
{
    static readonly Vector3 Shoulder = Vector3.Zero;
    static readonly Vector3 Hand = new(0f, 0f, 0.5f);

    [Fact]
    public void BendSide_ElbowTowardTheHint_IsPositive()
    {
        var elbow = new Vector3(0f, -0.15f, 0.25f);
        var hint = new Vector3(0f, -0.5f, 0.25f);
        float side = ArmPoseJudge.BendSide(
            Shoulder,
            elbow,
            Hand,
            hint,
            out float bend,
            out float pole
        );
        TestUtil.Near(1f, side, 1e-4f);
        TestUtil.Near(0.15f, bend, 1e-4f);
        TestUtil.Near(1f, pole, 1e-4f);
        Assert.True(ArmPoseJudge.BendSideJudged(bend, pole));
    }

    [Fact]
    public void BendSide_ElbowAwayFromTheHint_IsNegative()
    {
        var elbow = new Vector3(0f, 0.15f, 0.25f);
        var hint = new Vector3(0f, -0.5f, 0.25f);
        Assert.True(ArmPoseJudge.BendSide(Shoulder, elbow, Hand, hint, out _, out _) < -0.99f);
    }

    [Fact]
    public void BendSide_StraightArmOrHintAlongTheArm_IsNotJudged()
    {
        var hint = new Vector3(0f, -0.5f, 0.25f);
        ArmPoseJudge.BendSide(
            Shoulder,
            new Vector3(0f, -0.01f, 0.25f),
            Hand,
            hint,
            out float bend,
            out float pole
        );
        Assert.False(ArmPoseJudge.BendSideJudged(bend, pole));
        // The expected direction nearly along the shoulder-hand line: the side means nothing there.
        ArmPoseJudge.BendSide(
            Shoulder,
            new Vector3(0f, -0.15f, 0.25f),
            Hand,
            new Vector3(0f, -0.05f, 0.75f),
            out bend,
            out pole
        );
        Assert.True(pole < ArmPoseJudge.MinPoleSin);
        Assert.False(ArmPoseJudge.BendSideJudged(bend, pole));
    }

    [Fact]
    public void FlipExcess_ElbowFlippedUnderAStillHand_IsOverTheLimit()
    {
        var down = new Vector3(0f, -0.15f, 0.25f);
        var up = new Vector3(0f, 0.15f, 0.25f);
        float excess = ArmPoseJudge.FlipExcess(Shoulder, down, Hand, Shoulder, up, Hand);
        TestUtil.Near(180f, excess, 0.1f);
        Assert.True(excess > ArmPoseJudge.MaxFlipDegrees);
    }

    [Fact]
    public void FlipExcess_ArmTurnedAsAWhole_IsExcused()
    {
        // The whole arm raised 15 degrees about the shoulder: the bend direction turns with it.
        var elbow = new Vector3(0f, -0.15f, 0.25f);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 15f * MathF.PI / 180f);
        float excess = ArmPoseJudge.FlipExcess(
            Shoulder,
            elbow,
            Hand,
            Shoulder,
            Vector3.Transform(elbow, turn),
            Vector3.Transform(Hand, turn)
        );
        Assert.True(excess <= 0f);
    }

    [Fact]
    public void FlipExcess_AStraightArm_IsNotJudged()
    {
        var straight = new Vector3(0f, -0.005f, 0.25f);
        var up = new Vector3(0f, 0.15f, 0.25f);
        Assert.Equal(0f, ArmPoseJudge.FlipExcess(Shoulder, straight, Hand, Shoulder, up, Hand));
    }

    [Fact]
    public void SwingDegrees_LeavesTheTwistOut()
    {
        float deg = MathF.PI / 180f;
        var swing = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 40f * deg);
        var twist = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 80f * deg);
        TestUtil.Near(
            40f,
            ArmPoseJudge.SwingDegrees(Quaternion.Multiply(swing, twist), Vector3.UnitY),
            0.05f
        );
        TestUtil.Near(0f, ArmPoseJudge.SwingDegrees(twist, Vector3.UnitY), 0.05f);
    }

    [Fact]
    public void HandReached_OnTheTargetInsideTheReach()
    {
        var target = new Vector3(0f, 0f, 0.5f);
        Assert.True(
            ArmPoseJudge.HandReached(
                Shoulder,
                new Vector3(0f, 0.03f, 0.5f),
                target,
                0.9f,
                out float gap,
                out _,
                out bool clamped
            )
        );
        TestUtil.Near(0.03f, gap, 1e-4f);
        Assert.False(clamped);
        Assert.False(
            ArmPoseJudge.HandReached(
                Shoulder,
                new Vector3(0f, 0.1f, 0.5f),
                target,
                0.9f,
                out _,
                out _,
                out _
            )
        );
    }

    [Fact]
    public void HandReached_PastTheReach_ACleanClampPasses()
    {
        var target = new Vector3(0f, 0f, 1.2f);
        // On the line to the target, at the reach: a clean clamp.
        Assert.True(
            ArmPoseJudge.HandReached(
                Shoulder,
                new Vector3(0f, 0f, 0.9f),
                target,
                0.9f,
                out _,
                out _,
                out bool clamped
            )
        );
        Assert.True(clamped);
        // Short of the reach, or off the line: not clean.
        Assert.False(
            ArmPoseJudge.HandReached(
                Shoulder,
                new Vector3(0f, 0f, 0.6f),
                target,
                0.9f,
                out _,
                out _,
                out _
            )
        );
        Assert.False(
            ArmPoseJudge.HandReached(
                Shoulder,
                new Vector3(0f, 0.6f, 0.67f),
                target,
                0.9f,
                out _,
                out float off,
                out _
            )
        );
        Assert.True(off > ArmPoseJudge.MaxOffLineDegrees);
    }

    [Fact]
    public void MirrorError_MirroredPointsAgree_AndAShiftShows()
    {
        var origin = new Vector3(1f, 2f, 3f);
        var right = Vector3.UnitX;
        var l = origin + new Vector3(-0.3f, -0.2f, 0.1f);
        var r = origin + new Vector3(0.3f, -0.2f, 0.1f);
        TestUtil.Near(0f, ArmPoseJudge.MirrorError(l, r, origin, right), 1e-5f);
        TestUtil.Near(
            0.1f,
            ArmPoseJudge.MirrorError(l + new Vector3(0f, 0.1f, 0f), r, origin, right),
            1e-5f
        );
        // A shift along the mirror axis counts too: the left elbow further out than the right.
        TestUtil.Near(
            0.05f,
            ArmPoseJudge.MirrorError(l - new Vector3(0.05f, 0f, 0f), r, origin, right),
            1e-5f
        );
    }

    [Fact]
    public void LeastWristSwing_FingersAlongAStraightArm_IsNone()
    {
        // Full reach: the elbow sits on the line whatever the swivel, so the forearm points at the hand (ElbowAt
        // keeps 0.1 mm of bend, about a degree).
        var hand = new Vector3(0f, 0f, 0.6f);
        TestUtil.Near(
            0f,
            ArmPoseJudge.LeastWristSwing(Shoulder, hand, 0.3f, 0.3f, Vector3.UnitZ),
            1.5f
        );
        TestUtil.Near(
            90f,
            ArmPoseJudge.LeastWristSwing(Shoulder, hand, 0.3f, 0.3f, Vector3.UnitY),
            1.5f
        );
    }

    [Fact]
    public void LeastWristSwing_ABentArm_FindsTheBestSwivel()
    {
        // Bent to 0.5 m: the forearm runs about 34 degrees off the arm line. Fingers square to the line are met
        // best by the elbow on the far side, the forearm leaning toward them (90 - 34).
        float least = ArmPoseJudge.LeastWristSwing(Shoulder, Hand, 0.3f, 0.3f, Vector3.UnitY);
        float lean = MathF.Acos(0.25f / 0.3f) * (180f / MathF.PI);
        TestUtil.Near(90f - lean, least, 1f);
        // Fingers pointing back at the shoulder: no swivel brings the forearm round, the floor is over the limit.
        Assert.True(
            ArmPoseJudge.LeastWristSwing(Shoulder, Hand, 0.3f, 0.3f, -Vector3.UnitZ)
                > ArmPoseJudge.MaxWristSwingDegrees
        );
    }

    [Fact]
    public void WristLimit_RisesOnlyOverTheFloor()
    {
        TestUtil.Near(ArmPoseJudge.MaxWristSwingDegrees, ArmPoseJudge.WristLimit(60f), 1e-4f);
        TestUtil.Near(
            ArmPoseJudge.MaxWristSwingDegrees,
            ArmPoseJudge.WristLimit(
                ArmPoseJudge.MaxWristSwingDegrees - ArmPoseJudge.WristFloorSlack
            ),
            1e-4f
        );
        TestUtil.Near(96.4f + ArmPoseJudge.WristFloorSlack, ArmPoseJudge.WristLimit(96.4f), 1e-4f);
    }

    [Theory]
    [InlineData(71f, 95f)] // cross-chest, far under the limit
    [InlineData(88f, 98f)] // hips-R at its highest floor: 95 drawn passes, an elbow 10 off the best still fails
    [InlineData(96.4f, 106.4f)]
    [InlineData(91f, 101f)] // own-back at 1.10: 98 drawn passes
    public void WristLimit_GivesAHeldItemTheElbowsClearance(float least, float limit) =>
        TestUtil.Near(
            limit,
            ArmPoseJudge.WristLimit(least, ArmPoseJudge.HeldWristFloorSlack),
            1e-4f
        );

    /// <summary>vr.500's right arm in tucked and sides at world scale 1.10 (#424): the raised elbow stands over both ends of
    /// its arm, the flared one level with the hand and far round it.</summary>
    [Fact]
    public void HangingElbow_FailsTheRaisedAndTheFlaredOne()
    {
        Vector3 s = new(0.261f, 0f, 0.015f),
            raised = new(0.283f, 0.233f, 0.333f),
            ribs = new(0.146f, 0.106f, 0.234f),
            flared = new(0.432f, -0.156f, 0.327f),
            side = new(0.220f, -0.149f, 0.348f);
        TestUtil.Near(0.127f, ArmPoseJudge.ElbowOver(s, raised, ribs, Vector3.UnitY), 1e-3f);
        Assert.True(0.127f > ArmPoseJudge.MaxElbowOver);
        Assert.True(ArmPoseJudge.ElbowOver(s, flared, side, Vector3.UnitY) < 0f);
        Assert.True(
            ArmPoseJudge.SwivelDegrees(s, flared, side, Vector3.UnitX, Vector3.UnitY, false)
                > ArmPoseJudge.MaxHangDegrees
        );
    }

    /// <summary>The forearm runs back to fists at the ribs (0.27 m from the shoulder), not to hands at the sides (0.38), on
    /// the drawn arm's 0.395 and 0.211 m.</summary>
    [Theory]
    [InlineData(0.27f, true)]
    [InlineData(0.33f, true)]
    [InlineData(0.38f, false)]
    public void FoldedBack_IsWhereTheElbowLiesPastTheHand(float reach, bool folded)
    {
        Assert.Equal(folded, ArmPoseJudge.FoldedBack(0.395f, 0.211f, reach));
        var hand = new Vector3(0f, 0f, reach);
        var elbow = ArmSwivel.ElbowAt(Vector3.Zero, hand, 0.395f, 0.211f, Vector3.UnitY, out _);
        Assert.Equal(folded, elbow.Z > hand.Z);
    }

    [Fact]
    public void SpinDegrees_ReadsARollAboutTheBonesOwnAxis()
    {
        float deg = MathF.PI / 180f;
        var bent = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 100f * deg);
        var rolled = Quaternion.Multiply(
            bent,
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, 30f * deg)
        );
        TestUtil.Near(30f, ArmPoseJudge.SpinDegrees(bent, rolled, Vector3.UnitY), 0.05f);
        TestUtil.Near(0f, ArmPoseJudge.SpinDegrees(bent, bent, Vector3.UnitY), 0.05f);
    }

    /// <summary>vr.500's hips roll-flip of 91 degrees (#199): the sweep left an elbow folded 160 degrees, where the
    /// roll split off about the upper arm multiplies a sideways tilt of the forearm by tan(80 degrees).</summary>
    [Fact]
    public void SpinDegrees_OnAFoldedElbow_DoesNotBlowUpATilt()
    {
        float deg = MathF.PI / 180f;
        var folded = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 160f * deg);
        var tilted = Quaternion.Multiply(
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 15f * deg),
            folded
        );
        ArmTwist.Decompose(tilted, Vector3.UnitY, out _, out var roll);
        float split = MathF.Abs(ArmTwist.TwistAngle(roll, Vector3.UnitY)) / deg;
        Assert.True(split > ArmPoseJudge.MaxFlipDegrees, $"the split reads {split} deg");
        float spin = ArmPoseJudge.SpinDegrees(folded, tilted, Vector3.UnitY);
        Assert.True(spin <= 15f, $"spin {spin} deg for a 15 degree tilt");
    }

    /// <summary>The full run's own-back and feet (#199): the body swayed or crouched off its middle, so the two hands
    /// sat 0.081 and 0.436 m off each other's mirror image on arms 0.246 and 0.598 m out, and the rolls differed 26 and
    /// 32 degrees against a flat 25. The arms' own lines differ by the angle that error spans at the shoulder, which
    /// the limit excuses; hands that mirror get none.</summary>
    [Fact]
    public void MirrorTwistLimit_ExcusesTheAngleTheHandsAreApartBy()
    {
        TestUtil.Near(ArmPoseJudge.MaxMirrorTwist, ArmPoseJudge.MirrorTwistLimit(0f, 0.4f), 1e-4f);
        TestUtil.Near(
            ArmPoseJudge.MaxMirrorTwist + 45f,
            ArmPoseJudge.MirrorTwistLimit(0.3f, 0.3f),
            1e-3f
        );
        Assert.True(26f <= ArmPoseJudge.MirrorTwistLimit(0.081f, 0.246f));
        Assert.True(32f <= ArmPoseJudge.MirrorTwistLimit(0.436f, 0.598f));
        // A hand 3 cm off on a bent arm: still about the flat limit.
        Assert.True(ArmPoseJudge.MirrorTwistLimit(0.03f, 0.4f) < ArmPoseJudge.MaxMirrorTwist + 5f);
        // The forearm takes the whole roll (#207), so the elbow alone shows the difference the two joints shared:
        // feet read 59 and 62 degrees with the hands 0.449 and 0.420 m off each other's mirror image.
        Assert.True(62f + 5f <= ArmPoseJudge.MirrorTwistLimit(0.42f, 0.598f));
    }

    [Theory]
    [InlineData(0f, 0.06f)]
    [InlineData(0.139f, 0.139f)]
    [InlineData(0.03f, 0.06f)]
    public void ItemGapLimit_IsTheGamesOwnHold_NeverUnderTheFist(float gameHoldGap, float limit) =>
        Assert.Equal(limit, ArmPoseJudge.ItemGapLimit(gameHoldGap), 1e-6f);

    [Fact]
    public void AHitchFrame_IsJudgedAsTheTicksItHolds_ARealFlipStillFails()
    {
        // b60's vr.502: nine 60 Hz ticks of 7-8 degrees in one frame read 68 (#350).
        Assert.True(ArmPoseJudge.PerFrame(68f, 9f / 60f) < ArmPoseJudge.MaxFlipDegrees);
        Assert.True(ArmPoseJudge.PerFrame(180f, 9f / 60f) > ArmPoseJudge.MaxFlipDegrees);
        // Up to 13 fps the limit is as it was.
        Assert.Equal(68f, ArmPoseJudge.PerFrame(68f, 0.038f));
        Assert.Equal(68f, ArmPoseJudge.PerFrame(68f, ArmPoseJudge.LongestFrame), 3);
    }

    /// <summary>The saved vr.502 sweeps from behind the head to the own back (#351): travel, first and last roll by the
    /// ragdoll wrist's ticks, and the roll own-back rested at before the way up.</summary>
    [Theory]
    [InlineData(71f, -36f, -1f, -1f, 36f)] // alone, world scale 0.97, left
    [InlineData(83f, -34f, -1f, -1f, 50f)] // the longest short turn down
    [InlineData(318f, -37f, 29f, -1f, 312f)] // b60's full run, 1.10, left
    [InlineData(339f, 38f, 1f, 0f, 302f)] // its right hand, steps under 10 degrees throughout
    [InlineData(208f, -35f, 149f, -1f, 324f)] // still on its way round when the step stopped reading
    public void RollDetour_OfTheSavedSweeps(
        float travel,
        float first,
        float last,
        float rest,
        float detour
    ) => Assert.Equal(detour, ArmPoseJudge.RollDetour(travel, first, last, rest), 1);

    /// <summary>The way up at its longest in b58 (78 degrees further than it had to) clears the limit and the least a
    /// long turn can read fails it: from 38 degrees, the furthest apart the two poses rest, the long way is 322.</summary>
    [Fact]
    public void MaxRollDetour_SitsBetweenTheShortWayAndTheLong()
    {
        Assert.True(ArmPoseJudge.RollDetour(112f, -1f, -35f, -35f) < ArmPoseJudge.MaxRollDetour);
        Assert.True(ArmPoseJudge.RollDetour(322f, 38f, 0f, 0f) > ArmPoseJudge.MaxRollDetour);
    }

    /// <summary>A right arm reaching ahead: the elbow under the line, out, over it and in.</summary>
    [Theory]
    [InlineData(0f, -0.15f, 0f)]
    [InlineData(0.15f, 0f, 90f)]
    [InlineData(0f, 0.15f, 180f)]
    [InlineData(-0.15f, 0f, -90f)]
    public void SwivelDegrees_ReadsWhereTheElbowHangs(float x, float y, float degrees)
    {
        var elbow = new Vector3(x, y, 0.25f);
        float right = ArmPoseJudge.SwivelDegrees(
            Shoulder,
            elbow,
            Hand,
            Vector3.UnitX,
            Vector3.UnitY,
            false
        );
        float left = ArmPoseJudge.SwivelDegrees(
            Shoulder,
            elbow with
            {
                X = -x,
            },
            Hand,
            Vector3.UnitX,
            Vector3.UnitY,
            true
        );
        TestUtil.Near(degrees, MathF.Abs(right) > 179.9f ? 180f : right, 0.01f);
        TestUtil.Near(degrees, MathF.Abs(left) > 179.9f ? 180f : left, 0.01f);
    }

    /// <summary>vr.500's out-side (arm66-4, world scale 1.10): the elbow drawn over and behind the arm, and the lower
    /// one the choice with no memory takes.</summary>
    [Fact]
    public void SwivelDegrees_OfTheRaisedOutSideElbow()
    {
        var s = new Vector3(0.261f, 0f, 0f);
        var h = new Vector3(0.609f, 0.285f, 0.385f);
        float drawn = ArmPoseJudge.SwivelDegrees(
            s,
            new Vector3(0.521f, 0.309f, 0.170f),
            h,
            Vector3.UnitX,
            Vector3.UnitY,
            false
        );
        var lower = ArmSwivel.ElbowAt(
            s,
            h,
            0.437f,
            0.234f,
            Vector3.Normalize(new Vector3(-0.46f, -0.46f, 0.76f)),
            out _
        );
        float natural = ArmPoseJudge.SwivelDegrees(
            s,
            lower,
            h,
            Vector3.UnitX,
            Vector3.UnitY,
            false
        );
        Assert.True(MathF.Abs(drawn) > 120f, $"drawn {drawn:0}");
        Assert.True(MathF.Abs(natural) < 90f, $"lower {natural:0}");
    }

    [Fact]
    public void SwivelDegrees_HasNoSideOnAStraightOrUprightArm()
    {
        Assert.True(
            float.IsNaN(
                ArmPoseJudge.SwivelDegrees(
                    Shoulder,
                    new Vector3(0f, -0.01f, 0.25f),
                    Hand,
                    Vector3.UnitX,
                    Vector3.UnitY,
                    false
                )
            )
        );
        Assert.True(
            float.IsNaN(
                ArmPoseJudge.SwivelDegrees(
                    Shoulder,
                    new Vector3(0.15f, -0.25f, 0f),
                    new Vector3(0f, -0.5f, 0.05f),
                    Vector3.UnitX,
                    Vector3.UnitY,
                    false
                )
            )
        );
    }

    /// <summary>An arm swung whole about the shoulder keeps its elbow; one turned about its own line reads that turn.</summary>
    [Fact]
    public void SwivelStep_LeavesTheSwingOutAndReadsTheTurn()
    {
        var elbow = new Vector3(0f, -0.15f, 0.25f);
        var swing = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.5f);
        TestUtil.Near(
            0f,
            ArmPoseJudge.SwivelStep(
                Shoulder,
                elbow,
                Hand,
                Shoulder,
                Vector3.Transform(elbow, swing),
                Vector3.Transform(Hand, swing)
            ),
            0.1f
        );
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.5f);
        TestUtil.Near(
            0.5f * 180f / MathF.PI,
            ArmPoseJudge.SwivelStep(
                Shoulder,
                elbow,
                Hand,
                Shoulder,
                Vector3.Transform(elbow, turn),
                Hand
            ),
            0.1f
        );
    }

    /// <summary>The elbow's limit fails the rolls that were drawn as a waist (#388), and an elbow rolled as far as the
    /// forearm ever takes it passes at every bend once the upper arm is drawn after it.</summary>
    [Fact]
    public void ElbowTwistLimit_FailsThePinch_AndPassesTheDrawnArm()
    {
        foreach (float pinched in new[] { 57f, 67f, 88f, 110f })
            Assert.True(pinched > ArmPoseJudge.ElbowTwistLimit(112f));
        Assert.True(31f < ArmPoseJudge.ElbowTwistLimit(54f));
        for (int bend = 0; bend <= 180; bend++)
        {
            float drawn =
                ArmTwist.MaxElbow - ArmTwist.UpperRoll(ArmTwist.MaxElbow, bend * MathF.PI / 180f);
            Assert.True(
                drawn * 180f / MathF.PI < ArmPoseJudge.ElbowTwistLimit(bend),
                $"bend {bend}"
            );
        }
    }
}
