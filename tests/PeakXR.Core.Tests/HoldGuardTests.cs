namespace PeakXR.Core.Tests;

public class HoldGuardTests
{
    // An analytic barrel: a capsule along the item's +Z from z = -0.045 to 0.3, radius 0.03. The fist sits 0.04
    // off its axis (gap 0.01) and the forearm runs straight back along -Z from it.
    static readonly Vector3 BarrelBack = new(0f, 0f, -0.045f);
    static readonly Vector3 BarrelFront = new(0f, 0f, 0.3f);
    const float BarrelRadius = 0.03f;
    static readonly Vector3 Fist = new(0f, 0.04f, 0f);

    static float BarrelGap(Vector3 p)
    {
        float z = Math.Clamp(p.Z, BarrelBack.Z, BarrelFront.Z);
        return Vector3.Distance(p, new Vector3(0f, 0f, z)) - BarrelRadius;
    }

    // Sliding the item forward by d moves the fist and forearm back by d in the item frame.
    static Vector3 FistAt(float d) => Fist - new Vector3(0f, 0f, d);

    static float GapAt(float d) => BarrelGap(FistAt(d));

    static float DepthAt(float d)
    {
        var points = new Vector3[HoldGuard.ForearmSamples];
        HoldGuard.ForearmPoints(FistAt(d), -Vector3.UnitZ, points);
        float least = float.PositiveInfinity;
        foreach (var p in points)
            least = MathF.Min(least, BarrelGap(p));
        return HoldGuard.ForearmRadius - least;
    }

    [Fact]
    public void ForearmPoints_RunFromTheElbowToFourFifthsTowardTheWrist()
    {
        var wrist = new Vector3(0.1f, -0.2f, 0.3f);
        var dir = Vector3.Normalize(new Vector3(1f, 2f, -2f));
        var points = new Vector3[9];
        HoldGuard.ForearmPoints(wrist, dir, points);
        TestUtil.Near(wrist + 0.211f * dir, points[0], 1e-6f);
        TestUtil.Near(wrist + 0.211f * 0.2f * dir, points[8], 1e-6f);
        for (int i = 0; i < 9; i++)
            TestUtil.Near(wrist + 0.211f * (1f - 0.1f * i) * dir, points[i], 1e-6f);
    }

    /// <summary>The bend a holding arm is drawn with (<see cref="ArmReach.HeldBones"/>) on the scout's bones, thumb up:
    /// the elbow drops under the straight forearm and goes out from the palm, by the sine of the angle the forearm turns
    /// about the wrist.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BentForearm_DropsTheElbowAndTakesItOut(bool left)
    {
        var straight = GripFrame.Forearm;
        TestUtil.Near(straight, HoldGuard.BentForearm(straight, left, 0f), 1e-5f);
        var bent = HoldGuard.BentForearm(straight, left, 1f);
        TestUtil.Near(1f, bent.Length(), 1e-5f);
        // The elbow stands off the shoulder-hand line by this much on an arm drawn at the bent reach.
        const float Upper = 0.394f;
        float reach = Upper + HoldGuard.ForearmLength;
        ArmSwivel.ElbowAt(
            Vector3.Zero,
            new Vector3(0f, 0f, reach),
            Upper * ArmReach.HeldBones(1f, 1f),
            HoldGuard.ForearmLength * ArmReach.HeldBones(1f, 1f),
            Vector3.UnitY,
            out float off
        );
        float sin = off / (HoldGuard.ForearmLength * ArmReach.HeldBones(1f, 1f));
        TestUtil.Near(sin, MathF.Sin(MathF.Acos(Vector3.Dot(bent, straight))), 0.01f);
        Assert.True(Vector3.Dot(bent, GripFrame.ThumbSide) < -0.2f);
        Assert.True(Vector3.Dot(bent, GripFrame.BackOfHand(left)) > 0.1f);
    }

    /// <summary>The bend may not push the item deeper into the forearm than the straight arm has it, once it is in as far
    /// as the judge lets any item be.</summary>
    [Fact]
    public void BendShare_StopsAtTheStraightArmsDepth()
    {
        // Clear of the arm, or made shallower by the bend: whole.
        Assert.Equal(1f, HoldGuard.BendShare(t => -0.05f + 0.03f * t));
        Assert.Equal(1f, HoldGuard.BendShare(t => 0.05f - 0.01f * t));
        // In already and pushed deeper: none. On its way in: as far as the judge's depth.
        Assert.Equal(0f, HoldGuard.BendShare(t => 0.03f + 0.01f * t));
        TestUtil.Near(0.5f, HoldGuard.BendShare(t => 0.01f + 0.02f * t), 0.01f);
        Assert.Equal(1f, HoldGuard.BendShare(_ => float.NaN));
    }

    [Fact]
    public void ForearmPoints_TakeTheDirectionOnly()
    {
        var a = new Vector3[9];
        var b = new Vector3[9];
        HoldGuard.ForearmPoints(Vector3.Zero, Vector3.UnitY, a);
        HoldGuard.ForearmPoints(Vector3.Zero, 5f * Vector3.UnitY, b);
        for (int i = 0; i < 9; i++)
            TestUtil.Near(a[i], b[i], 1e-6f);
    }

    [Theory]
    [InlineData(-0.043f, 0.01f)]
    [InlineData(0f, 0.01f)]
    [InlineData(0.05f, 0.06f)]
    [InlineData(float.NaN, 0.01f)]
    public void Limit_StaysOneCentimetreInsideTheJudge(float game, float expected) =>
        TestUtil.Near(expected, HoldGuard.Limit(game), 1e-6f);

    [Fact]
    public void TurnPart_ScalesTheTurnAboutTheFist()
    {
        var pos0 = new Vector3(0.05f, -0.02f, 0.12f);
        var rot0 = UnityQuat.Euler(10f, -30f, 5f);
        var turn = UnityQuat.Euler(0f, 80f, 20f);
        var rot1 = UnityQuat.Mul(turn, rot0);
        var pos1 = UnityQuat.Rotate(turn, pos0);
        // The fist (controller origin) in the item frame.
        var fist0 = -UnityQuat.Rotate(UnityQuat.Inverse(rot0), pos0);

        HoldGuard.TurnPart(pos0, rot0, rot1, 0f, out var p, out var r);
        TestUtil.Near(pos0, p, 1e-5f);
        TestUtil.SameRotation(rot0, r);

        HoldGuard.TurnPart(pos0, rot0, rot1, 1f, out p, out r);
        TestUtil.Near(pos1, p, 1e-5f);
        TestUtil.SameRotation(rot1, r);

        for (float t = 0f; t <= 1f; t += 0.125f)
        {
            HoldGuard.TurnPart(pos0, rot0, rot1, t, out p, out r);
            TestUtil.Near(fist0, -UnityQuat.Rotate(UnityQuat.Inverse(r), p), 1e-5f);
        }
    }

    [Fact]
    public void LargestShare_IsTheWholeTurn_WhenItPasses() =>
        Assert.Equal(1f, HoldGuard.LargestShare(t => 0.05f - 0.1f * t, 0.01f));

    [Fact]
    public void LargestShare_IsNone_WhenEvenNoTurnFails() =>
        Assert.Equal(0f, HoldGuard.LargestShare(t => 0.05f + 0.01f * t, 0.01f));

    [Fact]
    public void LargestShare_FindsTheCrossing_OfAMonotoneDepth()
    {
        static float Depth(float t) => 0.1f * t;
        float t = HoldGuard.LargestShare(Depth, 0.0437f);
        Assert.InRange(t, 0.437f - 0.02f, 0.437f);
        Assert.True(Depth(t) <= 0.0437f);
    }

    [Theory]
    [InlineData(0.2f, 0.6f, 0.7f)]
    [InlineData(0.1f, 0.45f, 0.5f)]
    [InlineData(0.3f, 0.9f, 0.95f)]
    public void LargestShare_NeverReturnsAFailingShare_WhenTheDepthDipsAndRises(
        float low,
        float dipFrom,
        float dipTo
    )
    {
        // Passes on [0, low] and on [dipFrom, dipTo], fails everywhere else.
        float Depth(float t) => t <= low || (t >= dipFrom && t <= dipTo) ? 0f : 0.05f;
        float t = HoldGuard.LargestShare(Depth, 0.01f);
        Assert.True(Depth(t) <= 0.01f, $"share {t} fails");
    }

    [Fact]
    public void LargestShare_LetsAnUnmeasurableDepthPass() =>
        Assert.Equal(1f, HoldGuard.LargestShare(_ => float.NaN, 0.01f));

    [Fact]
    public void SmallestSlide_TakesTheFirstPassingStep()
    {
        float d = HoldGuard.SmallestSlide(DepthAt, GapAt, GapAt(0f), 0.065f, 0.3f, out bool met);
        Assert.True(met);
        TestUtil.Near(0.06f, d, 1e-6f);
        Assert.True(DepthAt(0.05f) > 0.065f);
    }

    [Fact]
    public void SmallestSlide_IsNone_WhenTheHoldAlreadyPasses()
    {
        float d = HoldGuard.SmallestSlide(DepthAt, GapAt, GapAt(0f), 0.095f, 0.3f, out bool met);
        Assert.True(met);
        Assert.Equal(0f, d);
    }

    [Fact]
    public void SmallestSlide_StaysWithinTheMaximum()
    {
        float d = HoldGuard.SmallestSlide(DepthAt, GapAt, GapAt(0f), 0.065f, 0.045f, out bool met);
        Assert.False(met);
        TestUtil.Near(0.04f, d, 1e-6f);
    }

    [Fact]
    public void SmallestSlide_RefusesAStepThatTakesTheFistOffTheItem()
    {
        // The depth passes only from 0.10, where the fist's gap has grown by more than 0.01: the least-depth step
        // that keeps the fist (0.07) stands, unmet.
        Assert.True(GapAt(0.1f) > GapAt(0f) + 0.01f);
        float d = HoldGuard.SmallestSlide(DepthAt, GapAt, GapAt(0f), 0.03f, 0.3f, out bool met);
        Assert.False(met);
        TestUtil.Near(0.07f, d, 1e-6f);
    }

    [Fact]
    public void SmallestSlide_StaysPut_WhenTheMaximumIsNotANumber()
    {
        float d = HoldGuard.SmallestSlide(
            DepthAt,
            GapAt,
            GapAt(0f),
            0.03f,
            float.NaN,
            out bool met
        );
        Assert.False(met);
        Assert.Equal(0f, d);
    }
}
