using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The point one sun shadow cascade's texel grid is counted from. The engine counts it from the world's origin, so
/// the turning sun slides the grid over ground far from there (#232). Counted from a point at the head the turn
/// barely moves it, but a point that jumps to a new place re-cuts every shadow edge by a random part of a texel. This
/// one follows the head in whole texels of its cascade across the light and freely along it, so it stays within
/// 0.71 texel of the head and the grid it pins never shifts by a part of a texel. Kept in doubles: a float point 4 km
/// out rounds each move by a few percent of a near-cascade texel. Rows are those of the cascade's world-to-atlas
/// matrix (u = row0 · (p, 1)); only rows 0 and 1 go in, so the depth row's direction (reversed Z) cannot matter.
/// </summary>
public sealed class ShadowTexelAnchor
{
    private double x,
        y,
        z;
    private bool set;

    /// <summary>The point, for tests and logs.</summary>
    public Vector3 Point => new((float)x, (float)y, (float)z);

    /// <summary>Counts the grid from <paramref name="point"/>; a point that is not finite leaves it unset.</summary>
    public void Reset(Vector3 point)
    {
        set = Finite(point);
        x = point.X;
        y = point.Y;
        z = point.Z;
    }

    /// <summary>Moves the point to within 0.71 texel of <paramref name="head"/> by whole texels of this cascade.
    /// A head that is not finite, or rows that span no plane, leave it where it is.</summary>
    public void Follow(Vector3 head, Vector4 row0, Vector4 row1, int width, int height)
    {
        if (!Finite(head))
            return;
        if (!set || !double.IsFinite(x + y + z))
        {
            Reset(head);
            return;
        }
        // a and b: one texel of u and of v per their own length, as world vectors.
        double ax = row0.X * (double)width,
            ay = row0.Y * (double)width,
            az = row0.Z * (double)width;
        double bx = row1.X * (double)height,
            by = row1.Y * (double)height,
            bz = row1.Z * (double)height;
        double aa = ax * ax + ay * ay + az * az;
        double bb = bx * bx + by * by + bz * bz;
        double ab = ax * bx + ay * by + az * bz;
        double det = aa * bb - ab * ab;
        if (!(det > 1e-9 * aa * bb))
            return;
        double hx = head.X - x,
            hy = head.Y - y,
            hz = head.Z - z;
        double tu = ax * hx + ay * hy + az * hz;
        double tv = bx * hx + by * hy + bz * hz;
        // The head less the part of a texel it is off the whole-texel steps; that remainder is undone across the
        // light only, so the point lands at the head's depth along it.
        double ru = tu - Math.Round(tu);
        double rv = tv - Math.Round(tv);
        double alpha = (ru * bb - rv * ab) / det;
        double beta = (rv * aa - ru * ab) / det;
        x = head.X - alpha * ax - beta * bx;
        y = head.Y - alpha * ay - beta * by;
        z = head.Z - alpha * az - beta * bz;
    }

    /// <summary>The shift in atlas texels, each within half a texel, that puts the point on a texel corner of this
    /// cascade's grid. False while unset or when the rows give no finite answer: leave the cascade as it is.</summary>
    public bool TryShift(
        Vector4 row0,
        Vector4 row1,
        int width,
        int height,
        out float texelsX,
        out float texelsY
    )
    {
        double u = (row0.X * x + row0.Y * y + row0.Z * z + row0.W) * width;
        double v = (row1.X * x + row1.Y * y + row1.Z * z + row1.W) * height;
        texelsX = (float)(Math.Round(u) - u);
        texelsY = (float)(Math.Round(v) - v);
        return set && double.IsFinite(u) && double.IsFinite(v);
    }

    /// <summary>A shift of <paramref name="texels"/> in the atlas' uv, which spans 1 over its size.</summary>
    public static float UvOffset(float texels, int atlasSize) => texels / atlasSize;

    /// <summary>A shift of <paramref name="texels"/> in the slice's clip space, which spans 2 over its resolution.</summary>
    public static float ClipOffset(float texels, int sliceResolution) =>
        2f * texels / sliceResolution;

    private static bool Finite(Vector3 p) => float.IsFinite(p.X + p.Y + p.Z);
}
