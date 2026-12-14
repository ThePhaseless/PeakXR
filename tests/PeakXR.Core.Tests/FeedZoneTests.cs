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

    /// <summary>A level point <paramref name="off"/> degrees off <see cref="Look"/>, at <paramref name="distance"/>.</summary>
    private static Vector3 Around(float off, float distance, float y = 0f)
    {
        float r = off * MathF.PI / 180f;
        return new Vector3(MathF.Sin(r) * distance, y, MathF.Cos(r) * distance);
    }

    [Theory]
    [InlineData(0f, false)]
    [InlineData(58f, false)]
    [InlineData(90f, false)]
    [InlineData(137f, true)]
    [InlineData(180f, true)]
    public void AFeederBehindThem_IsTold_WhereverTheFoodLies(float round, bool behind)
    {
        // b66: the player at the host's back, 137 degrees or more round, with the food at rest before the host's face.
        var off = FeedZone.OffFront(Vector3.Zero, Look, Around(round, 0.8f));
        Assert.Equal(behind, FeedZone.FeederBehind(off));
    }

    /// <summary>A feeder in front of them unless <paramref name="feeder"/> (degrees off their front) says otherwise, the
    /// hand where the food's place is unless <paramref name="hand"/> does.</summary>
    private static bool Kept(
        Vector3 item,
        Vector3 place,
        float degrees = FeedZone.FrontDegrees,
        float feeder = 20f,
        Vector3? hand = null
    ) =>
        FeedZone.KeptFromFront(
            Vector3.Zero,
            Look,
            item,
            place,
            hand ?? place,
            Around(feeder, 0.7f),
            degrees
        );

    [Theory]
    [InlineData(5f, 112f, 106f)]
    [InlineData(23f, 72f, 0f)]
    [InlineData(-14f, -112f, -106f)]
    [InlineData(-23f, 88f, 175f)]
    public void InFrontWithTheHandAtTheirMouth_Feeds_WhereverTheFoodHangs(
        float feeder,
        float food,
        float place
    )
    {
        // #119, b66 r1e: the bag on the host's shoulder, its place at the mouth, for 10 s and not a word.
        Assert.True(Kept(Around(food, 0.35f), Around(place, 0.1f), feeder: feeder));
        // The fist before their face, the bag and its place off to either side.
        Assert.True(
            Kept(
                Around(food, 0.35f),
                Around(food, 0.3f),
                feeder: feeder,
                hand: Around(feeder, 0.25f)
            )
        );
    }

    [Theory]
    [InlineData(61f, FeedZone.FrontDegrees, false)]
    [InlineData(70f, FeedZone.FrontKeepDegrees, true)]
    [InlineData(76f, FeedZone.FrontKeepDegrees, false)]
    [InlineData(59f, FeedZone.FrontDegrees, true)]
    public void AnOffer_EndsWhereTheirFrontDoes(float feeder, float degrees, bool feeds)
    {
        Assert.Equal(feeds, Kept(Around(100f, 0.35f), Around(0f, 0.1f), degrees, feeder));
        Assert.Equal(feeds, Kept(Around(100f, 0.35f), Around(0f, 0.1f), degrees, -feeder));
    }

    [Fact]
    public void FoodPassingTheirFace_WithTheHandPastThem_IsNoOffer()
    {
        // Wherever the food trails, its place in the head included.
        for (float off = 90f; off <= 270f; off += 15f)
        for (float d = 0f; d < 0.4f; d += 0.05f)
        for (float food = 75f; food <= 285f; food += 15f)
            Assert.False(
                Kept(Around(food, 0.35f), Around(off, d), hand: Around(off, d + 0.25f)),
                $"hand {off} deg, place {d} m, food {food} deg"
            );
    }

    [Fact]
    public void FoodKeptOffTheFace_FeedsWhereverItsPlaceSitsInTheHead()
    {
        // #119: with the controller at the mouth, the angle of the place is noise (0 to 180 degrees a few cm apart).
        for (float off = -180f; off < 180f; off += 15f)
        for (float d = 0f; d < FeedZone.HeadLevelRadius; d += 0.02f)
            Assert.True(Kept(Around(10f, 0.4f), Around(off, d)), $"{off} deg, {d} m");
    }

    [Theory]
    [InlineData(90f)]
    [InlineData(-90f)]
    [InlineData(135f)]
    [InlineData(180f)]
    public void FoodBroughtFromBehindOrBeside_NeverFeeds_WhereverItsPlaceIs(float side)
    {
        // The same places as a feed from the front: only where the player stands tells the two apart.
        foreach (float feeder in new[] { 80f, 90f, 135f, 180f, -80f, -135f })
            for (float off = -180f; off < 180f; off += 15f)
            for (float d = 0f; d < 0.4f; d += 0.02f)
                Assert.False(
                    Kept(Around(side, 0.4f), Around(off, d), FeedZone.FrontKeepDegrees, feeder),
                    $"{off} deg, {d} m, the player {feeder} deg"
                );
    }

    [Fact]
    public void AHandReachingPastTheHead_IsStillJudgedByThePlace()
    {
        // The food caught on their chest, the controller on its way past them to the pack.
        Assert.False(Kept(Around(0f, 0.4f), Around(180f, 0.25f)));
        Assert.False(Kept(Around(0f, 0.4f), Around(90f, 0.25f)));
        Assert.True(Kept(Around(0f, 0.4f), Around(45f, 0.25f)));
    }

    [Fact]
    public void B60Round1_FromBehindTheirShoulder_StaysRefused()
    {
        // The player had walked past the host and stood 119 degrees off their front, the bag on the host's flank
        // (its drop, from the host's own record), its place in the head at 149 degrees.
        Assert.False(Kept(Around(65f, 0.29f, -0.3f), Around(149f, 0.1f), feeder: 119f));
        // Nor with the bag a little further forward, or a feed under way.
        Assert.False(Kept(Around(40f, 0.29f, -0.3f), Around(149f, 0.1f), feeder: 119f));
        Assert.False(
            Kept(
                Around(65f, 0.29f, -0.3f),
                Around(149f, 0.1f),
                FeedZone.FrontKeepDegrees,
                feeder: 119f
            )
        );
    }

    [Fact]
    public void B60Round2_FromInFront_Feeds()
    {
        // The player 37 degrees off the host's front, the bag 0.93 m ahead of them, its place in the head at 96 degrees.
        Assert.True(Kept(Around(4f, 0.93f, -0.2f), Around(96f, 0.1f), feeder: 37f));
    }

    [Fact]
    public void BesideThem_TheFoodAtTheirFace_StillFeeds()
    {
        Assert.True(Kept(Around(40f, 0.4f), Around(120f, 0.1f), feeder: 80f));
    }

    [Fact]
    public void AKeptFeedUnderWay_KeepsToTheWiderCone()
    {
        // For a player beside them, who feeds only with the food itself at their face.
        Assert.False(Kept(Around(70f, 0.4f), Around(0f, 0.1f), feeder: 80f));
        Assert.True(
            Kept(Around(70f, 0.4f), Around(0f, 0.1f), FeedZone.FrontKeepDegrees, feeder: 80f)
        );
        Assert.True(
            Kept(Around(0f, 0.4f), Around(70f, 0.25f), FeedZone.FrontKeepDegrees, feeder: 80f)
        );
    }
}
