namespace PeakXR.Core.Tests;

public class CueEdgeTests
{
    static readonly Vector3 Eye = new(0f, 1.6f, 0f);
    static readonly Vector3 Forward = Vector3.UnitZ;

    static float Angle(Vector3 a, Vector3 b) =>
        MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1f, 1f))
        * 180f
        / MathF.PI;

    [Theory]
    [InlineData(0f, 3f, -1f)] // overhead and a little behind (a hand on a rope)
    [InlineData(1f, 0f, 0f)] // beside, right
    [InlineData(-0.5f, -0.2f, -1f)] // behind, left
    public void Spot_SitsOnTheConeEdge_TowardTheRealSpot_AtTheDepthAskedFor(
        float x,
        float y,
        float z
    )
    {
        var target = Eye + new Vector3(x, y, z);
        float edge = CueEdge.EdgeDegrees(CueEdge.HalfAngle, CueLayout.DenyDegrees);
        var spot = CueEdge.Spot(Eye, Forward, target, edge, 1f, out var outward);
        Assert.Equal(1f, Vector3.Distance(Eye, spot), 3);
        Assert.Equal(edge, Angle(Forward, spot - Eye), 1);
        // Toward the real spot: the edge spot lies in the plane of forward and the target, on the target's side.
        var toTarget = target - Eye;
        var side = toTarget - Forward * Vector3.Dot(toTarget, Forward);
        Assert.True(Vector3.Dot(spot - Eye, side) > 0f);
        Assert.True(Vector3.Dot(outward, side) > 0.99f * side.Length());
        Assert.Equal(1f, outward.Length(), 3);
    }

    [Fact]
    public void Spot_StraightBehind_StillLandsOnTheEdge()
    {
        var spot = CueEdge.Spot(Eye, Forward, Eye - Forward * 2f, 40f, 1f, out var outward);
        Assert.Equal(40f, Angle(Forward, spot - Eye), 1);
        Assert.Equal(1f, outward.Length(), 3);
    }

    [Fact]
    public void EdgeRing_IsWhollyInsideTheCone()
    {
        float edge = CueEdge.EdgeDegrees(CueEdge.HalfAngle, CueLayout.DenyDegrees);
        Assert.True(edge + CueLayout.DenyDegrees * 0.5f < CueEdge.HalfAngle);
        Assert.True(
            edge > CueEdge.HalfAngle - 10f,
            "close to the edge, not in the middle of the view"
        );
    }

    [Fact]
    public void Cone_FollowsANarrowDisplay_CapsAtTheComfortAngle()
    {
        Assert.Equal(CueEdge.HalfAngle, CueEdge.ConeHalf(110f));
        Assert.True(CueEdge.ConeHalf(60f) < 30f);
        Assert.Equal(CueEdge.HalfAngle, CueEdge.ConeHalf(0f));
    }
}
