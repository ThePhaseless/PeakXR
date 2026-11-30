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
        top = Top;
        if (left)
        {
            GripMath.MirrorX(ref pos, ref rot);
            // The left hold is the right one reflected: its strap is the reflected top.
            top = new Vector3(-Top.X, Top.Y, Top.Z);
        }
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
}
