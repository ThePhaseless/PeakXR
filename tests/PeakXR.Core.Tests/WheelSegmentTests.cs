namespace PeakXR.Core.Tests;

public class WheelSegmentTests
{
    private const float Width = 900f;

    private static (float x, float y) Polar(float degreesFromUp, float fraction)
    {
        float a = degreesFromUp * MathF.PI / 180f;
        // Counter-clockwise from up: x = -sin, y = cos.
        return (-MathF.Sin(a) * fraction * Width, MathF.Cos(a) * fraction * Width);
    }

    [Fact]
    public void Contains_MiddleOfDrawnWedge()
    {
        var (x, y) = Polar(WheelSegment.MidDegrees, WheelSegment.MidFraction);
        Assert.True(WheelSegment.Contains(x, y, Width));
    }

    [Fact]
    public void Contains_RejectsCentreHole()
    {
        Assert.False(WheelSegment.Contains(0f, 0f, Width));
        var (x, y) = Polar(WheelSegment.MidDegrees, WheelSegment.InnerFraction * 0.9f);
        Assert.False(WheelSegment.Contains(x, y, Width));
    }

    [Fact]
    public void Contains_RejectsBeyondOuterEdgeAndRectCorner()
    {
        var (x, y) = Polar(WheelSegment.MidDegrees, WheelSegment.OuterFraction * 1.1f);
        Assert.False(WheelSegment.Contains(x, y, Width));
        Assert.False(WheelSegment.Contains(-Width * 0.5f, Width * 0.5f, Width));
    }

    [Fact]
    public void Contains_RejectsGapsAndOtherSlicesAngles()
    {
        // Just clockwise of the wedge start (gap to the next slice) and opposite side.
        var (x, y) = Polar(-2f, WheelSegment.MidFraction);
        Assert.False(WheelSegment.Contains(x, y, Width));
        (x, y) = Polar(WheelSegment.EndDegrees + 2f, WheelSegment.MidFraction);
        Assert.False(WheelSegment.Contains(x, y, Width));
        (x, y) = Polar(WheelSegment.MidDegrees + 180f, WheelSegment.MidFraction);
        Assert.False(WheelSegment.Contains(x, y, Width));
    }

    [Fact]
    public void PickStart_RunsFromInnerEdgeAcrossTheRing()
    {
        float outer = 0.15f;
        float inner = outer * WheelSegment.InnerFraction / WheelSegment.OuterFraction;
        TestUtil.Near(inner, WheelSegment.PickStart(outer, 0f));
        TestUtil.Near((inner + outer) * 0.5f, WheelSegment.PickStart(outer, 0.5f));
        // Clamped: never inside the hole, never past the outer edge.
        TestUtil.Near(inner, WheelSegment.PickStart(outer, -1f));
        TestUtil.Near(outer, WheelSegment.PickStart(outer, 3f));
    }

    [Fact]
    public void Reach_IsTheHandTravelToEachRingsMiddle()
    {
        TestUtil.Near(0.0956f, WheelSegment.RingStep(0.15f));
        TestUtil.Near(0.1114f, WheelSegment.Reach(0.15f, 0));
        TestUtil.Near(0.2070f, WheelSegment.Reach(0.15f, 1));
    }

    [Fact]
    public void RingOffset_PutsTheWedgesMiddleAtTheRingsReach()
    {
        Assert.Equal(Vector2.Zero, WheelSegment.RingOffset(0, Width));
        var (x, y) = Polar(WheelSegment.MidDegrees, WheelSegment.MidFraction);
        var middle = new Vector2(x, y);
        for (int ring = 0; ring < 3; ring++)
        {
            var moved = middle + WheelSegment.RingOffset(ring, Width);
            TestUtil.Near(
                WheelSegment.Reach(Width * WheelSegment.OuterFraction, ring),
                moved.Length(),
                0.01f
            );
            // Straight out: the hand's direction still names the same slice.
            TestUtil.Near(1f, Vector2.Dot(Vector2.Normalize(middle), Vector2.Normalize(moved)));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Rings_CloseWithTheSameNarrowGap(int ring)
    {
        // Straight across the border between two neighbours, at three depths of the ring.
        foreach (float fraction in new[] { 0.25f, WheelSegment.MidFraction, 0.43f })
        {
            float y = (fraction + ring * WheelSegment.RingStepFraction) * Width;
            int open = 0;
            for (float x = -60f; x <= 60f; x += 0.25f)
                if (!InSlice(new Vector2(x, y), ring, 0) && !InSlice(new Vector2(x, y), ring, 7))
                    open++;
            Assert.InRange(open * 0.25f, 20f, 22f);
        }
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.1f)] // the game grows a hovered slice to 1.1
    public void Rings_NeverOverlap(float scale)
    {
        // The wheel turns onto itself every 45 degrees, so one slice of each ring stands for all; a hovered slice is the
        // only one grown.
        for (int ring = 0; ring < 3; ring++)
        for (float x = -0.62f; x < 0.62f; x += 0.002f)
        for (float y = -0.62f; y < 0.62f; y += 0.002f)
        {
            if (!WheelSegment.Contains(x, y, 1f, ring))
                continue;
            var drawn = new Vector2(x, y) * (scale * Width) + WheelSegment.RingOffset(ring, Width);
            for (int other = 0; other < 3; other++)
            for (int slot = 0; slot < 8; slot++)
                if ((other != ring || slot != 0) && InSlice(drawn, other, slot))
                    Assert.Fail($"ring {ring} at ({x}, {y}) lies on slice {slot} of ring {other}");
        }
    }

    [Fact]
    public void OnRing_InnerRing_IsTheArtItself()
    {
        for (float degrees = -6f; degrees <= 48f; degrees += 1.5f)
        {
            var (x, y) = Polar(degrees, WheelSegment.MidFraction);
            var spot = WheelSegment.OnRing(WheelSegment.MidFraction, degrees, 0) * Width;
            TestUtil.Near(x, spot.X, 0.01f);
            TestUtil.Near(y, spot.Y, 0.01f);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void OnRing_KeepsHeightAndSides_AndMeetsTheHitShape(int ring)
    {
        foreach (float fraction in new[] { 0.19f, 0.225f, 0.338f, 0.45f, 0.49f })
        {
            float last = float.NegativeInfinity;
            for (float degrees = -6f; degrees <= 48f; degrees += 0.5f)
            {
                var spot = WheelSegment.OnRing(fraction, degrees, ring);
                var p = spot + WheelSegment.RingOffset(ring, 1f);
                TestUtil.Near(fraction + ring * WheelSegment.RingStepFraction, p.Length(), 1e-4f);
                float at = MathF.Atan2(-p.X, p.Y);
                Assert.True(at > last, $"folds at {degrees} degrees");
                last = at;
                var art = WheelSegment.OnRing(fraction, degrees, 0);
                // As far from the nearer border as in the art, so corners and gap keep their shape.
                if (degrees <= 12f)
                    TestUtil.Near(art.X, p.X, 1e-4f);
                if (degrees >= 33f)
                    TestUtil.Near(art.X + art.Y, p.X + p.Y, 1e-4f);
                Assert.Equal(
                    WheelSegment.Contains(art.X, art.Y, 1f),
                    WheelSegment.Contains(spot.X, spot.Y, 1f, ring)
                );
            }
        }
    }

    /// <summary>Whether a point in the wheel's plane lies on a slice's drawn wedge.</summary>
    private static bool InSlice(Vector2 point, int ring, int slot)
    {
        var local =
            Vector2.Transform(point, Matrix3x2.CreateRotation(-slot * MathF.PI / 4f))
            - WheelSegment.RingOffset(ring, Width);
        return WheelSegment.Contains(local.X, local.Y, Width, ring);
    }

    [Fact]
    public void Contains_ZeroWidth_IsFalse()
    {
        Assert.False(WheelSegment.Contains(1f, 1f, 0f));
    }
}
