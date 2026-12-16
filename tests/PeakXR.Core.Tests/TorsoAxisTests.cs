namespace PeakXR.Core.Tests;

public class TorsoAxisTests
{
    /// <summary>A tracked hand at neck-relative offsets (metres) in the frame of <paramref name="frame"/>: x right,
    /// z forward, <paramref name="rise"/> over the eyes.</summary>
    internal static TorsoHand Hand(float frame, float x, float z, float rise = -0.3f)
    {
        float rad = frame * MathF.PI / 180f;
        float c = MathF.Cos(rad),
            s = MathF.Sin(rad);
        return new TorsoHand
        {
            Tracked = true,
            Level = new Vector2(x * c + z * s, -x * s + z * c),
            Rise = rise,
        };
    }

    /// <summary>A hand <paramref name="distance"/> from the neck at <paramref name="heading"/> (world yaw).</summary>
    internal static TorsoHand At(float heading, float distance, float rise = -0.3f) =>
        Hand(heading, 0f, distance, rise);

    /// <summary>A hand hanging at the side: 0.20 m lateral, 0.03 m ahead of the neck, 0.70 m under the eyes.</summary>
    internal static TorsoHand Hanging(float frame, float side) =>
        Hand(frame, 0.2f * side, 0.03f, -0.7f);

    static float Delta(float from, float to) => BodySlotLayout.DeltaAngle(from, to);

    [Fact]
    public void AnExtendedHandInFront_CountsFully()
    {
        Assert.Equal(1f, TorsoAxis.HandWeight(Hand(0f, 0.25f, 0.49f), 0f), 3);
    }

    [Fact]
    public void AnUntrackedOrBusyHand_CountsNothing()
    {
        var hand = Hand(0f, 0.25f, 0.49f);
        hand.Tracked = false;
        Assert.Equal(0f, TorsoAxis.HandWeight(hand, 0f));
        hand = Hand(0f, 0.25f, 0.49f);
        hand.Busy = true;
        Assert.Equal(0f, TorsoAxis.HandWeight(hand, 0f));
    }

    [Theory]
    [InlineData(0f, 0.15f, -0.05f)] // at the face
    [InlineData(0f, 0.30f, -0.30f)] // pointing at the chest
    [InlineData(0.20f, 0.03f, -0.70f)] // hanging at the side
    [InlineData(-0.20f, 0.03f, -0.70f)]
    public void AHandNearTheBody_CountsNothing(float x, float z, float rise)
    {
        Assert.Equal(0f, TorsoAxis.HandWeight(Hand(0f, x, z, rise), 0f));
    }

    [Fact]
    public void AHandBehindTheShoulderLine_CountsNothing()
    {
        // A reach over the shoulder to the pack, or a throw's wind-up.
        Assert.Equal(0f, TorsoAxis.HandWeight(At(120f, 0.55f), 0f));
        Assert.Equal(0f, TorsoAxis.HandWeight(At(-120f, 0.55f), 0f));
        // The shoulder line is the chest's, not the world's.
        Assert.Equal(1f, TorsoAxis.HandWeight(At(120f, 0.55f), 90f), 3);
    }

    [Fact]
    public void AHandAboveTheHead_CountsNothing()
    {
        // A climb reach.
        Assert.Equal(0f, TorsoAxis.HandWeight(Hand(0f, 0f, 0.55f, 0.25f), 0f));
        Assert.Equal(0.5f, TorsoAxis.HandWeight(Hand(0f, 0f, 0.55f, 0.125f), 0f), 3);
    }

    [Fact]
    public void TheExtension_RampsBetweenTheChestAndTheReach()
    {
        Assert.Equal(0.5f, TorsoAxis.HandWeight(Hand(0f, 0f, 0.425f), 0f), 3);
    }

    [Theory]
    [InlineData(0.10f, 0f)]
    [InlineData(0.20f, 0f)]
    [InlineData(0.30f, 0.5f)]
    [InlineData(0.40f, 1f)]
    [InlineData(0.60f, 1f)]
    public void ThePairsConfidence_RampsWithTheSpread(float spread, float pair)
    {
        // Two extended hands ahead: the pair faces ahead, the reach points ahead (inside the slack, so it holds T).
        float target = TorsoAxis.Target(
            Hand(0f, -spread / 2f, 0.5f),
            Hand(0f, spread / 2f, 0.5f),
            0f,
            0f,
            out float confidence
        );
        Assert.Equal(0f, Delta(0f, target), 3);
        Assert.Equal(pair + (1f - pair) * TorsoAxis.ReachShare, confidence, 3);
    }

    [Theory]
    [InlineData(0f, 0f)]
    [InlineData(20f, 10f)]
    [InlineData(-30f, 15f)]
    public void CrossedArms_FaceTheSameAsUncrossed(float torso, float look)
    {
        // No left or right labels: the left hand on the right gives the same chest.
        var a = Hand(torso, -0.25f, 0.49f);
        var b = Hand(torso, 0.25f, 0.49f);
        float straight = TorsoAxis.Target(a, b, torso, look, out float c1);
        float crossed = TorsoAxis.Target(b, a, torso, look, out float c2);
        Assert.Equal(0f, Delta(straight, crossed), 3);
        Assert.Equal(c1, c2, 4);
    }

    [Theory]
    [InlineData(80f, 0f)]
    [InlineData(-80f, 0f)]
    [InlineData(100f, 180f)]
    [InlineData(-100f, 180f)]
    public void TheHead_PicksTheAxisSign(float look, float facing)
    {
        // Hands straight out to the sides and level with the neck: no reach, only the pair, whose two facings are 0 and
        // 180. The head picks the one within 90 degrees of the look.
        float target = TorsoAxis.Target(
            Hand(0f, -0.45f, 0f),
            Hand(0f, 0.45f, 0f),
            0f,
            look,
            out float confidence
        );
        Assert.True(confidence > 0f);
        Assert.Equal(0f, Delta(facing, target), 2);
    }

    [Theory]
    [InlineData(100f)]
    [InlineData(-100f)]
    [InlineData(150f)]
    public void HandsInFront_DenyTheBackFacing_AHeadGlancedPast90Picks(float look)
    {
        // vr.45b's hands held ahead while the head glances 100 degrees: the head picks the back facing, which lies behind
        // both hands, so the pair says nothing and only the reach (inside its slack, holding the chest) counts. Without
        // it the chest ran to 70 degrees and the feet stepped 28 (vr.45c-glance-still).
        float target = TorsoAxis.Target(
            Hand(0f, -0.25f, 0.49f),
            Hand(0f, 0.25f, 0.49f),
            0f,
            look,
            out float c
        );
        Assert.Equal(0f, Delta(0f, target), 3);
        Assert.Equal(TorsoAxis.ReachShare, c, 3);
    }

    [Fact]
    public void AnAxisAlongTheLook_GivesNoConfidence()
    {
        TorsoAxis.Target(Hand(0f, -0.45f, 0f), Hand(0f, 0.45f, 0f), 0f, 90f, out float confidence);
        Assert.Equal(0f, confidence, 4);
    }

    [Theory]
    [InlineData(0f, 80f, 45f)]
    [InlineData(0f, -80f, -45f)]
    [InlineData(0f, 60f, 25f)]
    [InlineData(30f, 110f, 75f)]
    [InlineData(0f, 20f, 0f)] // inside the slack: no pull
    [InlineData(0f, -30f, 0f)]
    public void OneHand_PullsTheChestToWithinTheSlack(float torso, float hand, float want)
    {
        float target = TorsoAxis.Target(
            At(hand, 0.55f),
            Hanging(torso, -MathF.Sign(hand)),
            torso,
            torso,
            out float c
        );
        Assert.Equal(0f, Delta(want, target), 2);
        Assert.Equal(TorsoAxis.ReachShare, c, 3);
    }

    [Fact]
    public void OneHand_HalfCounted_HasHalfTheReachsConfidence()
    {
        TorsoAxis.Target(Hand(0f, 0f, 0.425f), Hanging(0f, 1f), 0f, 0f, out float c);
        Assert.Equal(TorsoAxis.ReachShare * 0.5f, c, 3);
    }

    [Fact]
    public void TwoHandsTogetherInFront_AreAReachOnly()
    {
        float target = TorsoAxis.Target(
            Hand(0f, -0.05f, 0.5f),
            Hand(0f, 0.05f, 0.5f),
            0f,
            0f,
            out float c
        );
        Assert.Equal(0f, Delta(0f, target), 3);
        Assert.Equal(TorsoAxis.ReachShare, c, 3);
    }

    public static TheoryData<float, float> ArmsOut()
    {
        // The hands from 0.10 m ahead of the neck to 0.15 behind it, the chest up to 10 degrees off either way, and where
        // the old pull left it (#387).
        var cases = new TheoryData<float, float>();
        foreach (float z in new[] { 0.10f, 0.05f, 0f, -0.03f, -0.05f, -0.08f, -0.10f, -0.15f })
        foreach (float off in new[] { 0f, 1f, 3f, 5f, 8f, 10f, 30f, 55f })
        {
            cases.Add(z, off);
            cases.Add(z, -off);
        }
        return cases;
    }

    [Theory]
    [MemberData(nameof(ArmsOut))]
    public void ArmsStraightOut_BringTheChestBackToTheMiddle(float z, float off)
    {
        // Each step's target is the middle, so nothing between here and there can hold the chest.
        float target = TorsoAxis.Target(
            Hand(0f, -0.7f, z, -0.2f),
            Hand(0f, 0.7f, z, -0.2f),
            off,
            0f,
            out float confidence
        );
        Assert.Equal(0f, Delta(0f, target), 1);
        Assert.True(confidence > 0.9f, $"confidence {confidence}");
    }

    [Fact]
    public void NoOtherPoseOfTheSweep_IsApartOrAcross()
    {
        // With the chest up to 30 degrees off either way: the rules for arms out to both sides say nothing about any other
        // pose, so its chest is the one it was.
        foreach (var pose in ArmPoseCatalog.All)
        {
            static TorsoHand At(ArmPoseSpec p, float side) =>
                Hand(
                    0f,
                    side * p.At.X,
                    p.At.Z - p.Lean - BodySlotLayout.NeckFromHead.Z,
                    p.At.Y + p.Stoop
                );
            var right = At(pose, 1f);
            var left = At(pose.Alone ? ArmPoseCatalog.Sides : pose, -1f);
            foreach (float torso in new[] { -30f, 0f, 30f })
            {
                float across = TorsoAxis.Across(left, right, 0f, torso, 0f);
                float apart = TorsoAxis.Apart(left, right, 0f);
                // Both arms out to the sides: out-side, and the T-pose a little back (#381).
                bool outside =
                    string.Equals(pose.Name, "out-side", StringComparison.Ordinal)
                    || string.Equals(pose.Name, "t-pose", StringComparison.Ordinal);
                Assert.True(
                    outside ? across > 0.99f && apart > 0.99f : across == 0f && apart == 0f,
                    $"{pose.Name} at {torso}: across {across}, apart {apart}"
                );
            }
        }
    }

    [Theory]
    [InlineData(0.55f, 0.1f, -0.2f, 0.03f)] // one hand out to the side, the other hanging
    [InlineData(0.7f, 0f, -0.2f, -0.2f)] // one out, the other resting behind the back (#362)
    [InlineData(0.15f, 0.65f, -0.05f, 0.35f)] // aiming: the fore hand ahead, the main hand before the face
    [InlineData(0.25f, 0.5f, -0.25f, 0.5f)] // an item in two hands
    [InlineData(0.3f, -0.4f, -0.25f, 0.55f)] // a throw's wind-up, the other hand ahead
    [InlineData(0.4f, 0.2f, -0.4f, 0.2f)] // elbows out, the hands before the shoulders
    public void AnyOtherPairOfHands_IsNotAcross(float rx, float rz, float lx, float lz)
    {
        var r = Hand(0f, rx, rz);
        var l = Hand(0f, lx, lz);
        float facing = MathF.Atan2(-(r.Level - l.Level).Y, (r.Level - l.Level).X) * 180f / MathF.PI;
        Assert.Equal(0f, TorsoAxis.Across(l, r, facing, 0f, 0f));
    }

    [Fact]
    public void ArmsOut_HaveNoSwitch_WhereTheHeadPicksTheOtherFacing()
    {
        var a = Hand(0f, -0.7f, 0.05f, -0.2f);
        var b = Hand(0f, 0.7f, 0.05f, -0.2f);
        TorsoAxis.Target(a, b, 15f, 89.9f, out float before);
        TorsoAxis.Target(a, b, 15f, 90.1f, out float after);
        Assert.Equal(before, after, 0.02f);
    }

    [Fact]
    public void AGripOnTheWorld_IsNotAcross()
    {
        var r = Hand(0f, 0.7f, 0f);
        var l = Hand(0f, -0.7f, 0f);
        Assert.Equal(1f, TorsoAxis.Across(l, r, 0f, 0f, 0f), 3);
        l.Busy = true;
        Assert.Equal(0f, TorsoAxis.Across(l, r, 0f, 0f, 0f));
    }

    [Fact]
    public void NoHandCounting_GivesNoConfidence()
    {
        TorsoAxis.Target(Hanging(0f, -1f), Hanging(0f, 1f), 0f, 0f, out float c);
        Assert.Equal(0f, c);
        var off = Hand(0f, 0.25f, 0.49f);
        off.Tracked = false;
        TorsoAxis.Target(off, off, 0f, 0f, out c);
        Assert.Equal(0f, c);
    }

    [Fact]
    public void TheBlend_IsContinuous_AsThePairOpens()
    {
        // One hand fixed ahead and to the right; the other slides away from it so the spread opens 0.15 -> 0.45 m. The
        // pair faces 53 degrees, the reach about 5: the target moves from one to the other without a jump.
        var a = new TorsoHand
        {
            Tracked = true,
            Level = new Vector2(0.5f, 0.35f),
            Rise = -0.3f,
        };
        var along = new Vector2(-0.6f, 0.8f);
        float lastTarget = float.NaN,
            lastConfidence = 0f;
        for (int cm = 15; cm <= 45; cm++)
        {
            var b = a;
            b.Level = a.Level + along * (cm / 100f);
            float target = TorsoAxis.Target(a, b, 0f, 0f, out float c);
            if (!float.IsNaN(lastTarget))
            {
                Assert.InRange(MathF.Abs(Delta(lastTarget, target)), 0f, 5f);
                Assert.True(
                    c >= lastConfidence - 1e-5f,
                    $"confidence fell at {cm} cm: {lastConfidence} -> {c}"
                );
            }
            lastTarget = target;
            lastConfidence = c;
        }
        // It really travelled from the reach to the pair.
        Assert.InRange(lastTarget, 45f, 55f);
    }
}
