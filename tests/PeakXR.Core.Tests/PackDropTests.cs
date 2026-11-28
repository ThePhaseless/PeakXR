namespace PeakXR.Core.Tests;

public class PackDropTests
{
    [Fact]
    public void AFreePocket_TakesTheItem() =>
        Assert.Equal(
            DenyReason.None,
            PackDrop.Refusal(false, DenyReason.CantSwitch, true, 2, fromBehind: true)
        );

    [Fact]
    public void NoFreePocket_IsPackFull() =>
        Assert.Equal(
            DenyReason.PackFull,
            PackDrop.Refusal(false, DenyReason.CantSwitch, true, -1, fromBehind: true)
        );

    [Fact]
    public void AnItemTheWheelRefuses_CantGoIn() =>
        Assert.Equal(
            DenyReason.CantHolster,
            PackDrop.Refusal(false, DenyReason.CantSwitch, false, 0, fromBehind: true)
        );

    [Fact]
    public void ABusyHand_SaysWhyFirst() =>
        Assert.Equal(
            DenyReason.TooSoon,
            PackDrop.Refusal(true, DenyReason.TooSoon, false, -1, fromBehind: false)
        );

    [Fact]
    public void AWornPackReachedFromTheFront_IsTheWrongAngle() =>
        Assert.Equal(
            DenyReason.WrongAngle,
            PackDrop.Refusal(false, DenyReason.CantSwitch, true, 0, fromBehind: false)
        );

    [Theory]
    // The pack faces +Z, its wearer's way. Standing behind, the eye looks along it at the pack.
    [InlineData(0f, -1f, true)]
    // Beside the wearer, 90 degrees round: the game's wheel still opens (under 110, BackpackOnBackVisuals.cs:103).
    [InlineData(1f, 0f, true)]
    // In front of the wearer, looking back at their chest.
    [InlineData(0f, 1f, false)]
    // 120 degrees round: past the game's 110.
    [InlineData(0.866f, 0.5f, false)]
    public void FromBehind_FollowsTheGamesAngleFromWhereTheEyeIs(float x, float z, bool behind)
    {
        var pack = new Vector3(0f, 1.2f, 0f);
        var eye = pack + new Vector3(x, 0.4f, z);
        Assert.Equal(behind, PackDrop.FromBehind(eye, pack, Vector3.UnitZ));
    }

    [Theory]
    [InlineData(DenyReason.PackFull)]
    [InlineData(DenyReason.WrongAngle)]
    [InlineData(DenyReason.None)]
    public void APackAimedPastReach_IsOutOfReachFirst(DenyReason inReach) =>
        Assert.Equal(DenyReason.OutOfReach, PackDrop.PointRefusal(2.01f, inReach));

    [Theory]
    [InlineData(DenyReason.None)]
    [InlineData(DenyReason.WrongAngle)]
    [InlineData(DenyReason.PackFull)]
    [InlineData(DenyReason.CantHolster)]
    public void APackAimedWithinReach_KeepsItsOwnVerdict(DenyReason inReach)
    {
        Assert.Equal(inReach, PackDrop.PointRefusal(1.99f, inReach));
        // The game's interact distance itself is in reach (Interaction.distance, 2 m).
        Assert.Equal(inReach, PackDrop.PointRefusal(PackDrop.PointReach, inReach));
    }

    [Fact]
    public void APackBehindRockSaysSo_ReachStillFirst()
    {
        // #144: a near-miss aim at a pack with terrain before its pivot got nothing at all.
        Assert.Equal(
            DenyReason.NoPath,
            PackDrop.PointRefusal(1.5f, DenyReason.None, occluded: true)
        );
        Assert.Equal(
            DenyReason.OutOfReach,
            PackDrop.PointRefusal(3f, DenyReason.None, occluded: true)
        );
        Assert.Equal(
            DenyReason.None,
            PackDrop.PointRefusal(1.5f, DenyReason.None, occluded: false)
        );
    }
}
