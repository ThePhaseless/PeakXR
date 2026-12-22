namespace PeakXR.Core.Tests;

public class ReticleGateTests
{
    private const float Miss = float.PositiveInfinity;

    private static ReticleStand Hand(
        bool target = false,
        bool aimed = false,
        bool on = false,
        bool climb = false,
        float gap = Miss
    ) => ReticleGate.Decide(false, false, target, aimed, on, climb, gap);

    [Theory]
    [InlineData(Miss)]
    [InlineData(0.1f)]
    public void NothingToActOn_Hides(float gap) =>
        Assert.Equal(ReticleStand.Hidden, Hand(gap: gap));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FedEnd_WinsOverEverything(bool rest) =>
        Assert.Equal(
            ReticleStand.Fed,
            ReticleGate.Decide(true, rest, rest, rest, rest, rest, rest ? 0f : Miss)
        );

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AimedTool_StaysOnItsRay(bool aimedPickBesideIt) =>
        Assert.Equal(
            ReticleStand.Ray,
            ReticleGate.Decide(
                false,
                true,
                aimedPickBesideIt,
                aimedPickBesideIt,
                false,
                false,
                Miss
            )
        );

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RayOnTheTarget_MarksWhereItMeetsIt(bool aimed) =>
        Assert.Equal(ReticleStand.Ray, Hand(target: true, aimed: aimed, on: true));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AimedPickBesideTheRay_MarksItsCentre(bool climb) =>
        Assert.Equal(
            ReticleStand.Target,
            Hand(target: true, aimed: true, climb: climb, gap: climb ? 0.1f : Miss)
        );

    // A thing in the hand's pinch while the ray goes elsewhere: its glow marks it.
    [Fact]
    public void TargetAtTheHandOffTheRay_Hides() =>
        Assert.Equal(ReticleStand.Hidden, Hand(target: true));

    [Theory]
    [InlineData(true, 0f, ReticleStand.Ray)]
    [InlineData(true, ReticleGate.HoldNear, ReticleStand.Ray)]
    [InlineData(true, 0.51f, ReticleStand.Hidden)]
    [InlineData(true, Miss, ReticleStand.Hidden)]
    [InlineData(false, 0f, ReticleStand.Hidden)]
    public void HoldInReach_ShowsNearIt(bool climb, float gap, ReticleStand want) =>
        Assert.Equal(want, Hand(climb: climb, gap: gap));
}
