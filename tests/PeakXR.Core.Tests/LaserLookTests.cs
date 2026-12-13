namespace PeakXR.Core.Tests;

public class LaserLookTests
{
    static readonly Vector3 Eye = Vector3.Zero;

    [Theory]
    // #137: the title's panels stand past the miss length, so a beam between controls ended in the air.
    [InlineData(2.9f, 2.9f)]
    // A blocker or a big canvas rect nearer than that leaves the beam at its full length.
    [InlineData(0.95f, LaserLook.MissLength)]
    // No panel on the ray.
    [InlineData(-1f, LaserLook.MissLength)]
    public void BeamWithNoHitThatCounts_RunsToThePanelItCrosses(float crossing, float length)
    {
        Assert.Equal(length, LaserLook.MissBeam(crossing));
    }

    [Fact]
    public void RayFromTheMouth_CrossesTheFace()
    {
        // vr.21: the bugle hand at the mouth, tilted up, drew its ray up through the view.
        var mouth = new Vector3(0.03f, -0.07f, 0.08f);
        Assert.True(LaserLook.CrossesFace(mouth, mouth + new Vector3(0f, 0.5f, 0.87f), Eye));
    }

    [Fact]
    public void RayFromTheChest_IsClear()
    {
        var chest = new Vector3(0.15f, -0.4f, 0.25f);
        Assert.False(LaserLook.CrossesFace(chest, chest + new Vector3(0f, 0.1f, 1.5f), Eye));
    }

    [Fact]
    public void RaySweptAcrossInFrontOfTheEyes_CrossesTheFace()
    {
        Assert.True(
            LaserLook.CrossesFace(new Vector3(0.3f, 0f, 0.1f), new Vector3(-0.5f, 0f, 0.1f), Eye)
        );
    }

    [Fact]
    public void RayPointingAwayPastTheHead_IsClear()
    {
        // A hand raised beside the head pointing up and out.
        var hand = new Vector3(0.25f, 0.05f, 0.1f);
        Assert.False(LaserLook.CrossesFace(hand, hand + new Vector3(0.3f, 0.8f, 0.5f), Eye));
    }

    /// <summary>#338: over bright water and white glints, from the hand to past the title's panel, the edge is at least
    /// two pixels wide and dark enough for a UI part before the bloom.</summary>
    [Theory]
    [InlineData(0.4f)]
    [InlineData(1.5f)]
    [InlineData(2.9f)]
    [InlineData(6f)]
    public void BeamEdge_ReadsOverBrightWater(float distance)
    {
        // 11 px a degree is the 1536 px wide eye of the test rigs, less than any headset's own.
        float pixels = MathF.Atan(LaserLook.EdgeWidth(distance) / distance) * 180f / MathF.PI * 11f;
        Assert.True(pixels >= 2f, $"{pixels:0.00} px at {distance} m");
        // The last is sunlit water before the tonemap: what is over 1 shows as white.
        foreach (float water in new[] { SlotCell.BrightGround, 1f, 6f })
            Assert.True(
                Contrast.Ratio(
                    MathF.Min(1f, water),
                    MathF.Min(1f, water * (1f - LaserLook.EdgeAlpha))
                ) >= Contrast.MinPart
            );
    }

    [Fact]
    public void LineRatio_IsTheBestDarkenedPixelNearTheLine()
    {
        const int width = 8;
        var off = new byte[width * 4 * 4];
        Array.Fill(off, (byte)255);
        var on = (byte[])off.Clone();
        Assert.Equal(1f, WidgetPixels.LineRatio(on, off, width, 3, 1, 2, out float ground));
        Assert.Equal(1f, ground, 3);
        // A black pixel two off reads 21:1, one past the reach does not count.
        int i = (1 * width + 5) * 4;
        on[i] = on[i + 1] = on[i + 2] = 0;
        Assert.Equal(21f, WidgetPixels.LineRatio(on, off, width, 3, 1, 2, out _), 2);
        Assert.Equal(1f, WidgetPixels.LineRatio(on, off, width, 2, 1, 2, out _));
        // A pixel the line lightens is no dark edge.
        Assert.Equal(1f, WidgetPixels.LineRatio(off, on, width, 3, 1, 2, out _));
    }

    [Fact]
    public void ZeroLengthRay_UsesItsOrigin()
    {
        Assert.True(
            LaserLook.CrossesFace(new Vector3(0f, 0f, 0.1f), new Vector3(0f, 0f, 0.1f), Eye)
        );
        Assert.False(LaserLook.CrossesFace(new Vector3(0f, 0f, 1f), new Vector3(0f, 0f, 1f), Eye));
    }

    [Fact]
    public void Cursor_KeepsItsAngularSize()
    {
        float near = LaserLook.CursorDiameter(1f, false);
        float far = LaserLook.CursorDiameter(3f, false);
        TestUtil.Near(3f * near, far, 1e-5f);
        // The old 8 mm dot at 1.5 m was 0.3 degrees: lost on white text.
        Assert.True(LaserLook.CursorDiameter(1.5f, false) >= 0.014f);
    }

    [Fact]
    public void Cursor_HasAFloorUpClose()
    {
        Assert.Equal(LaserLook.MinCursor, LaserLook.CursorDiameter(0.05f, false));
    }

    [Fact]
    public void Cursor_GrowsOnHover()
    {
        Assert.True(
            LaserLook.CursorDiameter(1.5f, true) > 1.3f * LaserLook.CursorDiameter(1.5f, false)
        );
    }
}
