namespace PeakXR.Core.Tests;

public class FeedZoneTests
{
    /// <summary>How far a box (its middle, its half size) is from a point.</summary>
    private static float Gap(Vector3 middle, Vector3 half, Vector3 to) =>
        Vector3.Max(Vector3.Abs(to - middle) - half, Vector3.Zero).Length();

    /// <summary>An apple as drawn in the hand, half its size.</summary>
    private static readonly Vector3 Apple = new(0.158f, 0.133f, 0.16f);

    [Theory]
    [InlineData(0f)]
    [InlineData(0.05f)]
    [InlineData(0.35f)]
    public void FoodJustBeforeTheDrawnMouth_IsInTheZone(float before)
    {
        // #415: measured from the head bone, an apple touching the drawn lips was 0.38 m off a 0.22 m zone.
        var lips = new Vector3(0f, 0.19f, 0.38f);
        var spot = new Vector3(0f, FeedZone.MouthUp, FeedZone.MouthAhead);
        TestUtil.Near(lips, spot);
        float gap = Gap(lips + new Vector3(0f, 0f, before + Apple.Z), Apple, spot);
        TestUtil.Near(before, gap);
        Assert.True(gap <= HandOver.Radius);
    }

    [Theory]
    [InlineData(0.39f, false, true)]
    [InlineData(0.41f, false, false)]
    [InlineData(0.47f, true, true)]
    [InlineData(0.49f, true, false)]
    public void TheZone_IsWiderToStayInThanToEnter(float gap, bool was, bool inside) =>
        Assert.Equal(inside, gap <= (was ? HandOver.ExitRadius : HandOver.Radius));

    [Fact]
    public void TheChestSpot_IsOnTheirShirt() => Assert.InRange(FeedZone.ChestAhead, 0.24f, 0.28f);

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
}
