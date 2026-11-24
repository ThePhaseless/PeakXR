namespace PeakXR.Core.Tests;

public class MirrorViewTests
{
    static readonly Vector3 Head = new(0f, 1.6f, 0f);
    static readonly Vector3 Forward = Vector3.UnitZ;

    // A 2 m wide, 2 m tall wall mirror.
    static readonly Vector3 Extents = new(1f, 1f, 0.05f);

    static bool Seen(Vector3 centre, Vector3? forward = null) =>
        MirrorView.InView(Head, forward ?? Forward, centre, Extents);

    [Fact]
    public void StraightAhead_IsInView() => Assert.True(Seen(new Vector3(0f, 1.6f, 4f)));

    [Fact]
    public void RightBehind_IsNotInView() => Assert.False(Seen(new Vector3(0f, 1.6f, -4f)));

    [Fact]
    public void AtTheEdgeOfTheEye_IsInView() =>
        // 70 degrees off the nose: past most lenses' half field, inside the margin for a late head turn.
        Assert.True(Seen(new Vector3(4f * MathF.Sin(1.2217f), 1.6f, 4f * MathF.Cos(1.2217f))));

    [Fact]
    public void BesideTheHead_ReachingIntoTheCone_IsInView() =>
        // The centre is 90 degrees off, but the glass is 2 m wide and 1.2 m away: its near half is in the eye.
        Assert.True(Seen(new Vector3(1.2f, 1.6f, 0f)));

    [Fact]
    public void BesideTheHead_FarOff_IsNotInView() =>
        Assert.False(Seen(new Vector3(12f, 1.6f, -1f)));

    [Fact]
    public void HeadInsideTheBounds_IsInView() => Assert.True(Seen(Head, -Vector3.UnitZ));

    [Fact]
    public void TooSmallToSee_IsNotInView() =>
        // The 2 m glass 100 m off is under two degrees across.
        Assert.False(Seen(new Vector3(0f, 1.6f, 100f)));

    [Fact]
    public void FarButStillLarge_IsInView() => Assert.True(Seen(new Vector3(0f, 1.6f, 60f)));

    [Fact]
    public void AirportGlassFromTheSpawn_IsInView() =>
        // vr.506's spot: the 15 m by 7 m glass 37 m off, 20 degrees left of the view.
        Assert.True(
            MirrorView.InView(
                new Vector3(-9.63f, 2.32f, 50.85f),
                Vector3.UnitZ,
                new Vector3(-22.42f, 3.92f, 85.8f),
                new Vector3(0f, 3.5f, 7.5f)
            )
        );

    [Fact]
    public void TurningTheHead_BringsItBack() =>
        Assert.True(Seen(new Vector3(0f, 1.6f, -4f), -Vector3.UnitZ));

    [Fact]
    public void NoForward_IsInView() =>
        // A head with no direction yet: draw rather than freeze the glass.
        Assert.True(Seen(new Vector3(0f, 1.6f, -4f), Vector3.Zero));
}
