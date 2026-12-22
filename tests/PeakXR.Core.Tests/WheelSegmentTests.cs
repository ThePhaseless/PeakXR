using System.Collections.Generic;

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
    [InlineData(1f, 1f)]
    [InlineData(1.1f, 1f)] // the game grows a hovered slice to 1.1
    [InlineData(1f, 1.1f)]
    public void Rings_NeverOverlap(float innerScale, float outerScale)
    {
        // One wedge of each ring against every slice of its own ring and the one inside it; the wheel turns onto
        // itself every 45 degrees. A hovered slice is the only one grown.
        for (int ring = 1; ring < 3; ring++)
        {
            foreach (var p in Wedge())
            {
                var outer = p * outerScale + WheelSegment.RingOffset(ring, Width);
                for (int slot = 0; slot < 8; slot++)
                {
                    Assert.False(
                        InSlice(outer, ring - 1, slot, innerScale),
                        $"ring {ring} at {p} lies on slice {slot} of the ring inside it"
                    );
                    if (slot != 0)
                        Assert.False(
                            InSlice(outer, ring, slot, 1f),
                            $"ring {ring} at {p} lies on its neighbour {slot}"
                        );
                }
            }
        }
    }

    private static IEnumerable<Vector2> Wedge()
    {
        const int Steps = 24;
        for (int a = 0; a <= Steps; a++)
        {
            for (int r = 0; r <= Steps; r++)
            {
                var (x, y) = Polar(
                    float.Lerp(
                        WheelSegment.StartDegrees,
                        WheelSegment.EndDegrees,
                        a / (float)Steps
                    ),
                    float.Lerp(
                        WheelSegment.InnerFraction,
                        WheelSegment.OuterFraction,
                        r / (float)Steps
                    )
                );
                yield return new Vector2(x, y);
            }
        }
    }

    /// <summary>Whether a point in the wheel's plane lies on a slice's drawn wedge.</summary>
    private static bool InSlice(Vector2 point, int ring, int slot, float scale)
    {
        var local = Vector2.Transform(point, Matrix3x2.CreateRotation(-slot * MathF.PI / 4f));
        local = (local - WheelSegment.RingOffset(ring, Width)) / scale;
        return WheelSegment.Contains(local.X, local.Y, Width);
    }

    [Fact]
    public void Contains_ZeroWidth_IsFalse()
    {
        Assert.False(WheelSegment.Contains(1f, 1f, 0f));
    }
}
