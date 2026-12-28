using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The hand-cut outlines of PeakXR's UI: slightly crooked plates, ribbons, lines and bars, like the game's own paper
/// shapes. The same seed and size always give the same outline, so nothing wobbles between frames or openings.
/// </summary>
/// <remarks>
/// Points run counter-clockwise from the lower left corner of a rect at (0, 0), y up, into an array the caller owns
/// with room for <see cref="MaxPoints"/>; each method returns how many it wrote, 0 for a rect with no size. No point
/// leaves the rect, and seen from its centre the angle only grows, so a fan of triangles from there fills the shape.
/// </remarks>
public static class CutShape
{
    /// <summary>Room for the longest outline: four corners, the bends between them and a pointer.</summary>
    public const int MaxPoints = 48;

    /// <summary>Where a bar's fill begins, from the bar's left edge, and ends short of its right one.</summary>
    public const float BarInset = 6.5f;

    /// <summary>How far a bar's fill lies inside the bar's outline.</summary>
    public const float BarFill = BarInset - BarSide;

    /// <summary>Depth of a ribbon's notches as a share of its width; its text stands between them.</summary>
    public const float Notch = 0.12f;

    // A corner is a curve of this many chords; an edge longer than LongEdge bends three times, else once.
    private const int CornerSteps = 5;
    private const float LongEdge = 400f;

    // The largest corner the generator draws: RadiusMax times the nominal radius along one edge, RadiusSkew times that
    // along the other.
    private const float RadiusMin = 0.45f;
    private const float RadiusMax = 1.55f;
    private const float SkewMin = 0.7f;
    private const float SkewMax = 1.4f;

    // A bar's outline from its rect's edge: the sides, and the play of the top and bottom around their middle line.
    private const float BarSide = 0.5f;
    private const float BarPlay = 1.3f;
    private const float BarSlant = 1.2f;

    /// <summary>A seed from a control's stable id, the same in every launch (<c>string.GetHashCode</c> is not).
    /// </summary>
    public static int Seed(string id)
    {
        uint hash = 2166136261;
        foreach (char c in id)
            hash = unchecked((hash ^ c) * 16777619);
        return (int)(hash % (Modulus - 1)) + 1;
    }

    /// <summary>A plate: corners a little off square, each rounded differently, edges slightly bent.</summary>
    public static int Plate(int seed, float width, float height, Vector2[] into)
    {
        if (!HasArea(width, height))
            return 0;
        long s = Start(seed);
        float play = Play(width, height);
        float radius = Radius(width, height);
        Span<Vector2> corners = stackalloc Vector2[4];
        corners[0] = new Vector2(Next(ref s) * play, Next(ref s) * play);
        corners[1] = new Vector2(width - Next(ref s) * play, Next(ref s) * play);
        corners[2] = new Vector2(width - Next(ref s) * play, height - Next(ref s) * play);
        corners[3] = new Vector2(Next(ref s) * play, height - Next(ref s) * play);
        int count = 0;
        for (int i = 0; i < 4; i++)
        {
            var corner = corners[i];
            var next = corners[(i + 1) % 4];
            float along = radius * (RadiusMin + Next(ref s) * (RadiusMax - RadiusMin));
            float skew = SkewMin + Next(ref s) * (SkewMax - SkewMin);
            count = Round(corner, corners[(i + 3) % 4], next, along, along * skew, into, count);
            var edge = next - corner;
            float length = edge.Length();
            var inward = new Vector2(-edge.Y, edge.X) / length;
            int bends = length > LongEdge ? 3 : 1;
            for (int b = 1; b <= bends; b++)
            {
                float at = (float)b / (bends + 1) + (Next(ref s) - 0.5f) * 0.12f;
                into[count++] = corner + edge * at + inward * ((Next(ref s) - 0.2f) * play * 0.8f);
            }
        }
        Clamp(into, count, width, height);
        return count;
    }

    /// <summary>A ribbon: sharp corners and a notch in each end.</summary>
    public static int Ribbon(int seed, float width, float height, Vector2[] into)
    {
        if (!HasArea(width, height))
            return 0;
        long s = Start(seed);
        float x = 0.02f * width,
            y = 0.06f * height;
        into[0] = new Vector2(Next(ref s) * x, Next(ref s) * y);
        into[1] = new Vector2(width - Next(ref s) * x, Next(ref s) * y);
        into[2] = new Vector2(width - width * Notch, height / 2f);
        into[3] = new Vector2(width - Next(ref s) * x, height - Next(ref s) * y);
        into[4] = new Vector2(Next(ref s) * x, height - Next(ref s) * y);
        into[5] = new Vector2(width * Notch, height / 2f);
        return 6;
    }

    /// <summary>A divider: a strip of uneven thickness.</summary>
    public static int Line(int seed, float width, float height, Vector2[] into)
    {
        if (!HasArea(width, height))
            return 0;
        long s = Start(seed);
        // The bends stand near the middle and stay shallow, so the centre still sees every corner.
        float play = 0.3f * height;
        into[0] = new Vector2(0f, Next(ref s) * play);
        into[1] = new Vector2(width * (0.34f + 0.06f * Next(ref s)), Next(ref s) * play);
        into[2] = new Vector2(width * (0.6f + 0.06f * Next(ref s)), Next(ref s) * play);
        into[3] = new Vector2(width, Next(ref s) * play);
        into[4] = new Vector2(width, height - Next(ref s) * play);
        into[5] = new Vector2(width * (0.6f + 0.06f * Next(ref s)), height - Next(ref s) * play);
        into[6] = new Vector2(width * (0.34f + 0.06f * Next(ref s)), height - Next(ref s) * play);
        into[7] = new Vector2(0f, height - Next(ref s) * play);
        return 8;
    }

    /// <summary>The outer edge of a bar's frame, for bars from 20 units tall. The frame's inner edge and the fill are
    /// <see cref="Inset"/>s of it, so the frame is as thick on every side.</summary>
    public static int Bar(int seed, float width, float height, Vector2[] into)
    {
        if (width <= 2f * BarInset || height <= 2f * (BarFill + BarPlay))
            return 0;
        long s = Start(seed);
        // The sides lean around their middle, which keeps the fill's ends exact at half height.
        float left = (Next(ref s) - 0.5f) * 0.8f,
            right = (Next(ref s) - 0.5f) * 0.8f;
        Span<Vector2> corners = stackalloc Vector2[4];
        corners[0] = new Vector2(BarSide - left, Side(ref s));
        corners[1] = new Vector2(width - BarSide + right, Side(ref s));
        corners[2] = new Vector2(width - BarSide - right, height - Side(ref s));
        corners[3] = new Vector2(BarSide + left, height - Side(ref s));
        float radius = MathF.Min(9f, 0.4f * height);
        int count = 0;
        for (int i = 0; i < 4; i++)
        {
            var corner = corners[i];
            var next = corners[(i + 1) % 4];
            count = Round(corner, corners[(i + 3) % 4], next, radius, radius, into, count);
            if (i % 2 == 0)
            {
                float bend = BarPlay + (Next(ref s) - 0.5f) * BarPlay;
                into[count++] = new Vector2(width * 0.5f, i == 0 ? bend : height - bend);
            }
        }
        return count;

        static float Side(ref long s) => Next(ref s) * 2f * BarPlay;
    }

    /// <summary>The outline moved inward by <paramref name="by"/>, or outward when it is negative: one point for each,
    /// in the same order, every edge parallel to its own. A sharp corner is moved at most twice as far.</summary>
    public static int Inset(Vector2[] points, int count, float by, Vector2[] into)
    {
        for (int i = 0; i < count; i++)
        {
            var before = Inward(points[(i + count - 1) % count], points[i]);
            var after = Inward(points[i], points[(i + 1) % count]);
            float spread = MathF.Max(1f + Vector2.Dot(before, after), 0.5f);
            into[i] = points[i] + (before + after) * (by / spread);
        }
        return count;
    }

    /// <summary>The part of a bar's fill shape that <paramref name="fraction"/> fills, cut with a slightly slanted
    /// right edge that crosses half height at <see cref="FillX"/>. Nothing at 0, all of it at 1.</summary>
    public static int CutRight(
        Vector2[] points,
        int count,
        float width,
        float height,
        float fraction,
        Vector2[] into
    )
    {
        // Written so that a value that is no number is empty as well.
        if (!(fraction > 0f))
            return 0;
        if (fraction >= 1f)
        {
            Array.Copy(points, into, count);
            return count;
        }
        float cut = FillX(width, fraction);
        int kept = 0;
        for (int i = 0; i < count; i++)
        {
            var a = points[i];
            var b = points[(i + 1) % count];
            float pastA = Past(a),
                pastB = Past(b);
            if (pastA <= 0f)
                into[kept++] = a;
            if (pastA <= 0f != pastB <= 0f)
                into[kept++] = Vector2.Lerp(a, b, pastA / (pastA - pastB));
        }
        return kept;

        float Past(Vector2 p) => p.X - cut - BarSlant * (2f * p.Y / height - 1f);
    }

    /// <summary>Where the fill of a bar this wide ends at half height.</summary>
    public static float FillX(float width, float fraction) =>
        BarInset + (width - 2f * BarInset) * fraction;

    /// <summary>How far content must stand in from a plate's rect, on every side, to lie inside its outline whatever
    /// the seed.</summary>
    public static float Margin(float width, float height)
    {
        // The deepest corner stands off by the whole play and cuts its square along the middle chord of the largest
        // curve, x / r + y / r2 = 0.6^2 + 0.4^2, which crosses the diagonal here.
        float r = RadiusMax * Radius(width, height);
        return Play(width, height) + 0.52f * r * SkewMax / (1f + SkewMax);
    }

    /// <summary>
    /// Gives an outline a pointer to <paramref name="tip"/>, as part of the same outline: a foot
    /// <paramref name="footWidth"/> wide where the line from <paramref name="centre"/> to the tip leaves the plate, on
    /// whichever side or corner that is. The outline stays as it was when the tip is not outside it.
    /// </summary>
    public static int PointTo(
        Vector2[] points,
        int count,
        Vector2 centre,
        Vector2 tip,
        float footWidth
    )
    {
        var way = tip - centre;
        if (count == 0 || way == Vector2.Zero)
            return count;
        Cross(points, count, centre, way, out var edge);
        if ((edge - centre).LengthSquared() >= way.LengthSquared())
            return count;
        var half = Vector2.Normalize(new Vector2(-way.Y, way.X)) * (footWidth / 2f);
        int first = Cross(points, count, centre, edge - half - centre, out var before);
        int last = Cross(points, count, centre, edge + half - centre, out var after);
        // The points between the feet go; the rest follow the second foot around to the first.
        Span<Vector2> old = stackalloc Vector2[count];
        points.AsSpan(0, count).CopyTo(old);
        int kept = 0;
        points[kept++] = tip;
        points[kept++] = after;
        // All of them when both feet stand on one edge.
        int rest = (first - last + count - 1) % count + 1;
        for (int i = 1; i <= rest; i++)
            points[kept++] = old[(last + i) % count];
        points[kept++] = before;
        return kept;
    }

    /// <summary>The edge that a ray from the centre crosses (the index of its first point), and where.</summary>
    private static int Cross(
        Vector2[] points,
        int count,
        Vector2 centre,
        Vector2 way,
        out Vector2 at
    )
    {
        for (int i = 0; i < count; i++)
        {
            var a = points[i] - centre;
            var b = points[(i + 1) % count] - centre;
            float sideA = way.X * a.Y - way.Y * a.X,
                sideB = way.X * b.Y - way.Y * b.X;
            if (sideA > 0f || sideB <= 0f)
                continue;
            at = Vector2.Lerp(a, b, sideA / (sideA - sideB)) + centre;
            return i;
        }
        // Not reached for an outline that goes once around the centre.
        at = points[0];
        return 0;
    }

    /// <summary>A rounded corner that starts <paramref name="r"/> back toward the last corner and ends
    /// <paramref name="r2"/> on toward the next, each at most two fifths of its edge so it never meets the bend in the
    /// middle.</summary>
    private static int Round(
        Vector2 corner,
        Vector2 last,
        Vector2 next,
        float r,
        float r2,
        Vector2[] into,
        int count
    )
    {
        var back = last - corner;
        var on = next - corner;
        back *= MathF.Min(r / back.Length(), 0.4f);
        on *= MathF.Min(r2 / on.Length(), 0.4f);
        for (int step = 0; step <= CornerSteps; step++)
        {
            float t = (float)step / CornerSteps;
            into[count++] = corner + back * ((1f - t) * (1f - t)) + on * (t * t);
        }
        return count;
    }

    private static Vector2 Inward(Vector2 a, Vector2 b)
    {
        var edge = b - a;
        float length = edge.Length();
        return length > 0f ? new Vector2(-edge.Y, edge.X) / length : Vector2.Zero;
    }

    private static void Clamp(Vector2[] points, int count, float width, float height)
    {
        var max = new Vector2(width, height);
        for (int i = 0; i < count; i++)
            points[i] = Vector2.Clamp(points[i], Vector2.Zero, max);
    }

    private static bool HasArea(float width, float height) => width > 0f && height > 0f;

    // A window's edges play more than a control's. Both stay in proportion to the short side, so a wide but flat plate
    // (a search field, the space key) is cut like any other control.
    private static float Play(float width, float height) =>
        MathF.Min(width > LongEdge ? 10f : 2.6f, 0.07f * MathF.Min(width, height));

    private static float Radius(float width, float height) =>
        MathF.Min(width > LongEdge ? 26f : 8f, 0.2f * MathF.Min(width, height));

    private const uint Modulus = 2147483647;

    /// <summary>The generator's first state, never 0, and a few draws on: neighbouring seeds begin alike.</summary>
    private static long Start(int seed)
    {
        long s = unchecked((uint)seed) % (Modulus - 1) + 1;
        for (int i = 0; i < 3; i++)
            Next(ref s);
        return s;
    }

    private static float Next(ref long s)
    {
        s = s * 16807 % Modulus;
        return (float)s / Modulus;
    }
}
