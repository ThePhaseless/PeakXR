namespace PeakXR.Core.Tests;

public class FeedZoneTests
{
    [Fact]
    public void ALongItem_CountsFromItsNearEnd_NotItsCentre()
    {
        // A lollipop 0.5 m long, its centre 0.25 m from the mouth while its candy end touches it.
        var centre = new Vector3(0f, 0f, 0.25f);
        var extents = new Vector3(0.05f, 0.05f, 0.25f);
        Assert.Equal(0f, FeedZone.Gap(centre, extents, Vector3.Zero), 4);
    }

    [Fact]
    public void Outside_IsTheDistanceToTheNearestFace()
    {
        var gap = FeedZone.Gap(
            new Vector3(0f, 0f, 1f),
            new Vector3(0.1f, 0.1f, 0.1f),
            Vector3.Zero
        );
        Assert.Equal(0.9f, gap, 4);
    }

    [Fact]
    public void Corner_IsEuclidean()
    {
        var gap = FeedZone.Gap(
            new Vector3(1f, 1f, 0f),
            new Vector3(0.5f, 0.5f, 0.5f),
            Vector3.Zero
        );
        Assert.Equal(MathF.Sqrt(0.5f), gap, 4);
    }

    [Fact]
    public void Inside_IsZero()
    {
        Assert.Equal(0f, FeedZone.Gap(Vector3.Zero, Vector3.One, new Vector3(0.2f, -0.3f, 0.5f)));
    }

    private static readonly Vector3 Look = new(0f, 0f, 1f);

    [Theory]
    [InlineData(0f, 0.2f, 0f)]
    [InlineData(0f, -0.2f, 180f)]
    [InlineData(0.2f, 0f, 90f)]
    [InlineData(-0.2f, 0f, 90f)]
    [InlineData(0.15f, 0.15f, 45f)]
    public void OffFront_IsTheLevelAngleFromTheirLook(float x, float z, float degrees)
    {
        Assert.Equal(degrees, FeedZone.OffFront(Vector3.Zero, Look, new Vector3(x, 0f, z)), 2);
    }

    [Fact]
    public void FromFront_AheadAndTheCheek_NotBesideOrBehind()
    {
        // #119: a hand passing behind or beside a friend on its way to their pack never feeds.
        Assert.True(
            FeedZone.FromFront(Vector3.Zero, Look, new Vector3(0f, 0f, 0.2f), FeedZone.FrontDegrees)
        );
        Assert.True(
            FeedZone.FromFront(
                Vector3.Zero,
                Look,
                new Vector3(0.15f, 0f, 0.15f),
                FeedZone.FrontDegrees
            )
        );
        Assert.False(
            FeedZone.FromFront(Vector3.Zero, Look, new Vector3(0.2f, 0f, 0f), FeedZone.FrontDegrees)
        );
        Assert.False(
            FeedZone.FromFront(
                Vector3.Zero,
                Look,
                new Vector3(0f, 0f, -0.2f),
                FeedZone.FrontDegrees
            )
        );
    }

    [Fact]
    public void NoLevelOffsetOrNoLook_CountsAsFront()
    {
        // Straight below the chin there is no side to be on, and a friend with no look has no front to miss.
        Assert.Equal(0f, FeedZone.OffFront(Vector3.Zero, Look, new Vector3(0.02f, -0.15f, -0.02f)));
        Assert.Equal(0f, FeedZone.OffFront(Vector3.Zero, Vector3.Zero, new Vector3(0f, 0f, -0.2f)));
    }

    [Fact]
    public void OffFront_IgnoresHeightAndTheLooksPitch()
    {
        Assert.Equal(0f, FeedZone.OffFront(Vector3.Zero, Look, new Vector3(0f, 0.5f, 0.2f)), 2);
        Assert.Equal(
            0f,
            FeedZone.OffFront(
                Vector3.Zero,
                new Vector3(0f, -0.9f, 0.4f),
                new Vector3(0f, 0f, 0.2f)
            ),
            2
        );
        Assert.Equal(
            90f,
            FeedZone.OffFront(new Vector3(1f, 2f, 3f), Look, new Vector3(1.2f, 1.5f, 3f)),
            2
        );
    }

    [Fact]
    public void AFeedUnderWay_KeepsToTheWiderCone()
    {
        float r = 70f * MathF.PI / 180f;
        var p = new Vector3(0.2f * MathF.Sin(r), 0f, 0.2f * MathF.Cos(r));
        Assert.False(FeedZone.FromFront(Vector3.Zero, Look, p, FeedZone.FrontDegrees));
        Assert.True(FeedZone.FromFront(Vector3.Zero, Look, p, FeedZone.FrontKeepDegrees));
    }
}
