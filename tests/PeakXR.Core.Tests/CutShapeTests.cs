namespace PeakXR.Core.Tests;

public class CutShapeTests
{
    private const int Seeds = 200;

    public static readonly TheoryData<float, float> Sizes = new()
    {
        { 36f, 36f },
        { 160f, 48f },
        { 300f, 48f },
        { 500f, 48f },
        { 500f, 120f },
        { 280f, 770f },
        { 1027f, 770f },
    };

    public static readonly TheoryData<float> BarWidths = new() { 90f, 160f, 300f };

    private static Vector2[] Plate(int seed, float w, float h)
    {
        var into = new Vector2[CutShape.MaxPoints];
        return into[..CutShape.Plate(seed, w, h, into)];
    }

    private static Vector2[] Bar(int seed, float w, float h)
    {
        var into = new Vector2[CutShape.MaxPoints];
        return into[..CutShape.Bar(seed, w, h, into)];
    }

    private static Vector2[] Inset(Vector2[] outline, float by)
    {
        var into = new Vector2[CutShape.MaxPoints];
        return into[..CutShape.Inset(outline, outline.Length, by, into)];
    }

    [Theory]
    [MemberData(nameof(Sizes))]
    public void SameSeedAndSize_SameShape_OtherSeed_OtherShape(float w, float h)
    {
        for (int seed = 1; seed <= Seeds; seed++)
        {
            Assert.Equal(Plate(seed, w, h), Plate(seed, w, h));
            Assert.NotEqual(Plate(seed, w, h), Plate(seed + 1, w, h));
        }
    }

    [Fact]
    public void Seed_IsStableAndNeverZero()
    {
        Assert.NotEqual(0, CutShape.Seed(""));
        Assert.Equal(CutShape.Seed("back"), CutShape.Seed("back"));
        Assert.NotEqual(CutShape.Seed("back"), CutShape.Seed("help"));
    }

    [Theory]
    [MemberData(nameof(Sizes))]
    public void Plate_StaysInItsRectAndFansFromTheCentre(float w, float h)
    {
        for (int seed = 0; seed < Seeds; seed++)
            AssertFan(Plate(seed, w, h), w, h);
    }

    [Fact]
    public void RibbonAndLine_StayInTheirRectAndFanFromTheCentre()
    {
        var into = new Vector2[CutShape.MaxPoints];
        for (int seed = 0; seed < Seeds; seed++)
        {
            AssertFan(into[..CutShape.Ribbon(seed, 160f, 48f, into)], 160f, 48f);
            AssertFan(into[..CutShape.Line(seed, 700f, 3f, into)], 700f, 3f);
        }
    }

    [Fact]
    public void Ribbon_HasANotchAtEachEnd()
    {
        var into = new Vector2[CutShape.MaxPoints];
        var ribbon = into[..CutShape.Ribbon(5, 200f, 48f, into)];
        Assert.Contains(new Vector2(24f, 24f), ribbon);
        Assert.Contains(new Vector2(176f, 24f), ribbon);
    }

    [Fact]
    public void Window_KeepsTwelveUnitsToContentThirtyIn()
    {
        const float w = 1027f,
            h = 770f;
        for (int seed = 0; seed < Seeds; seed++)
        {
            var plate = Plate(seed, w, h);
            foreach (
                var corner in new[]
                {
                    new Vector2(30f, 30f),
                    new Vector2(w - 30f, 30f),
                    new Vector2(w - 30f, h - 30f),
                    new Vector2(30f, h - 30f),
                }
            )
                Assert.True(InsideBy(plate, corner) >= 12f, $"seed {seed} at {corner}");
        }
    }

    [Theory]
    [InlineData(36f, 36f)]
    [InlineData(160f, 48f)]
    [InlineData(300f, 48f)]
    [InlineData(500f, 48f)]
    public void Control_IsNeverCutDeeperThanAFifthOfItsHeight(float w, float h)
    {
        for (int seed = 0; seed < Seeds; seed++)
            foreach (var p in Plate(seed, w, h))
            {
                float deep = MathF.Min(MathF.Min(p.X, w - p.X), MathF.Min(p.Y, h - p.Y));
                Assert.True(deep <= 0.2f * h, $"seed {seed}: {p}");
            }
    }

    [Theory]
    [MemberData(nameof(Sizes))]
    public void ContentInsetByTheMargin_LiesInsideEveryOutline(float w, float h)
    {
        float m = CutShape.Margin(w, h);
        for (int seed = 0; seed < Seeds; seed++)
        {
            var plate = Plate(seed, w, h);
            // Every point of the outline is outside the content or on its edge, and every corner of the content inside
            // the outline: no edge of one crosses the other.
            Assert.All(
                plate,
                p =>
                    Assert.False(
                        p.X > m + 0.01f
                            && p.X < w - m - 0.01f
                            && p.Y > m + 0.01f
                            && p.Y < h - m - 0.01f
                    )
            );
            foreach (float x in new[] { m, w - m })
            foreach (float y in new[] { m, h - m })
                Assert.True(InsideBy(plate, new Vector2(x, y)) >= -0.01f, $"seed {seed}");
        }
    }

    [Fact]
    public void Margin_StaysSmall()
    {
        Assert.InRange(CutShape.Margin(1027f, 770f), 10f, 24f);
        Assert.InRange(CutShape.Margin(160f, 48f), 2.6f, 8f);
    }

    [Theory]
    [InlineData(250f, -20f)]
    [InlineData(250f, 140f)]
    [InlineData(-20f, 60f)]
    [InlineData(520f, 60f)]
    [InlineData(520f, 150f)]
    [InlineData(40f, -60f)]
    public void Pointer_ReachesItsSpotInOneOutline(float x, float y)
    {
        const float w = 500f,
            h = 120f;
        var tip = new Vector2(x, y);
        var into = new Vector2[CutShape.MaxPoints];
        for (int seed = 0; seed < Seeds; seed++)
        {
            int count = CutShape.Plate(seed, w, h, into);
            count = CutShape.PointTo(into, count, new Vector2(w, h) / 2f, tip, 42f);
            var plate = into[..count];
            int at = Array.IndexOf(plate, tip);
            Assert.True(at >= 0);
            AssertAngleGrows(plate, w, h);
            var before = plate[(at + count - 1) % count];
            var after = plate[(at + 1) % count];
            Assert.All(new[] { before, after }, p => Assert.InRange(p.X, 0f, w));
            // Square to a side the foot is as wide as asked; a slanted one stands wider on it.
            if (x is 250f or -20f || y == 60f)
                Assert.InRange(Vector2.Distance(before, after), 38f, 48f);
        }
    }

    [Fact]
    public void Pointer_ToASpotOnThePlate_ChangesNothing()
    {
        var into = new Vector2[CutShape.MaxPoints];
        int count = CutShape.Plate(3, 500f, 120f, into);
        var plain = into[..count];
        var centre = new Vector2(250f, 60f);
        Assert.Equal(count, CutShape.PointTo(into, count, centre, new Vector2(260f, 80f), 42f));
        Assert.Equal(count, CutShape.PointTo(into, count, centre, centre, 42f));
        Assert.Equal(plain, into[..count]);
    }

    [Theory]
    [InlineData(160f, 30f, 3f)]
    [InlineData(300f, 20f, 3f)]
    [InlineData(400f, 36f, 5f)]
    public void Bar_FrameIsEvenOnAllSides(float w, float h, float frame)
    {
        for (int seed = 0; seed < Seeds; seed++)
        {
            var outline = Bar(seed, w, h);
            AssertFan(outline, w, h);
            var inner = Inset(outline, frame);
            Assert.Equal(outline.Length, inner.Length);
            // Along each side, away from its rounded ends.
            foreach (float along in new[] { 0.2f, 0.5f, 0.8f })
            {
                AssertFrame(outline, inner, new Vector2(w * along, h / 2f), Vector2.UnitY, frame);
                AssertFrame(outline, inner, new Vector2(w * along, h / 2f), -Vector2.UnitY, frame);
            }
            AssertFrame(outline, inner, new Vector2(w, h) / 2f, Vector2.UnitX, frame);
            AssertFrame(outline, inner, new Vector2(w, h) / 2f, -Vector2.UnitX, frame);
        }
    }

    [Theory]
    [MemberData(nameof(BarWidths))]
    public void Fill_EndsWhereFillXSays(float w)
    {
        const float h = 30f;
        var into = new Vector2[CutShape.MaxPoints];
        for (int seed = 0; seed < Seeds; seed++)
        {
            var inside = Inset(Bar(seed, w, h), CutShape.BarFill);
            Assert.Equal(0, CutShape.CutRight(inside, inside.Length, w, h, 0f, into));
            Assert.Equal(0, CutShape.CutRight(inside, inside.Length, w, h, float.NaN, into));
            Assert.Equal(inside.Length, CutShape.CutRight(inside, inside.Length, w, h, 1f, into));
            for (float f = 0.1f; f <= 1.01f; f += 0.1f)
            {
                var fill = into[..CutShape.CutRight(inside, inside.Length, w, h, f, into)];
                float right = Reach(fill, new Vector2(0f, h / 2f), Vector2.UnitX, far: true);
                Assert.Equal(CutShape.FillX(w, MathF.Min(f, 1f)), right, 0.1f);
                float left = Reach(fill, new Vector2(0f, h / 2f), Vector2.UnitX, far: false);
                Assert.Equal(CutShape.BarInset, left, 0.1f);
            }
        }
    }

    [Fact]
    public void NoSize_DrawsNothing()
    {
        var into = new Vector2[CutShape.MaxPoints];
        Assert.Equal(0, CutShape.Plate(1, 0f, 40f, into));
        Assert.Equal(0, CutShape.Ribbon(1, 40f, 0f, into));
        Assert.Equal(0, CutShape.Line(1, 0f, 0f, into));
        Assert.Equal(0, CutShape.Bar(1, 5f, 5f, into));
    }

    private static void AssertFan(Vector2[] points, float w, float h)
    {
        Assert.All(
            points,
            p =>
            {
                Assert.InRange(p.X, 0f, w);
                Assert.InRange(p.Y, 0f, h);
            }
        );
        AssertAngleGrows(points, w, h);
    }

    private static void AssertAngleGrows(Vector2[] points, float w, float h)
    {
        var centre = new Vector2(w, h) / 2f;
        float turn = 0f;
        for (int i = 0; i < points.Length; i++)
        {
            var a = points[i] - centre;
            var b = points[(i + 1) % points.Length] - centre;
            float step = MathF.Atan2(Cross(a, b), Vector2.Dot(a, b));
            Assert.True(step > 0f, $"point {i} of {points.Length}: {points[i]}");
            turn += step;
        }
        Assert.Equal(MathF.Tau, turn, 0.001f);
    }

    private static void AssertFrame(
        Vector2[] outline,
        Vector2[] inner,
        Vector2 from,
        Vector2 way,
        float frame
    )
    {
        var hit = from + way * Reach(inner, from, way, far: true);
        Assert.Equal(frame, InsideBy(outline, hit), 0.1f);
    }

    /// <summary>How far inside the outline a point lies: the distance to its nearest edge, negative outside.</summary>
    private static float InsideBy(Vector2[] outline, Vector2 p)
    {
        float nearest = float.MaxValue;
        bool inside = false;
        for (int i = 0; i < outline.Length; i++)
        {
            var a = outline[i];
            var b = outline[(i + 1) % outline.Length];
            var ab = b - a;
            float t = Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0f, 1f);
            nearest = MathF.Min(nearest, Vector2.Distance(p, a + ab * t));
            if (a.Y > p.Y != b.Y > p.Y && p.X < a.X + (p.Y - a.Y) / (b.Y - a.Y) * ab.X)
                inside = !inside;
        }
        return inside ? nearest : -nearest;
    }

    /// <summary>Distance along <paramref name="way"/> to the farthest or nearest crossing of the outline.</summary>
    private static float Reach(Vector2[] outline, Vector2 from, Vector2 way, bool far)
    {
        float best = float.NaN;
        for (int i = 0; i < outline.Length; i++)
        {
            var a = outline[i] - from;
            var b = outline[(i + 1) % outline.Length] - from;
            float ca = Cross(way, a),
                cb = Cross(way, b);
            if (ca > 0f == cb > 0f)
                continue;
            float at = Vector2.Dot(way, Vector2.Lerp(a, b, ca / (ca - cb)));
            if (float.IsNaN(best) || (far ? at > best : at < best))
                best = at;
        }
        return best;
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
}
