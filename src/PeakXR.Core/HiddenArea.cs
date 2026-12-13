using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The lens corners an eye never shows (#6, <c>Render.HiddenAreaMask</c>). The XR runtime gives each eye a mesh of
/// them in viewport space, u and v from 0 to 1 with v up (URP's XROcclusionMesh.shader, which this build stripped).
/// PeakXR draws it at the near plane before the opaques so they skip those pixels, and the self-test (vr.477) judges
/// the picture only where the lens shows it.
/// </summary>
public static class HiddenArea
{
    /// <summary>Slack, in viewport units, for a sample on a triangle's edge: the mesh's corners meet cell corners
    /// exactly.</summary>
    private const float Edge = 1e-5f;

    /// <summary>Cells (4 px) past the mask the self-test leaves out too: the edge pixels are part mask, and FXAA and the
    /// render scale's filter read across it. The game's bloom, which loses the mask's light over about 100 px, is off
    /// for the step.</summary>
    public const int SpillCells = 2;

    /// <summary>Viewport point (<paramref name="u"/>, <paramref name="v"/>) in eye space at
    /// <paramref name="depth"/> metres ahead (-Z), on an eye whose edges sit at these tangents
    /// (<see cref="StereoCull.Tangents"/>).</summary>
    public static Vector3 EyePoint(
        float u,
        float v,
        float left,
        float right,
        float bottom,
        float top,
        float depth
    ) => new(depth * (left + u * (right - left)), depth * (bottom + v * (top - bottom)), -depth);

    /// <summary>
    /// Which boxed luma cells (<paramref name="step"/> px square, <paramref name="cellsW"/> by
    /// <paramref name="cellsH"/>, row-major) the mask reaches. The eye draws into the viewport (px, rows from the
    /// target's bottom) of a target <paramref name="targetH"/> px high; <paramref name="rowsFromTop"/> says the read's
    /// first row is the target's top. Each cell is sampled on a 3 by 3 grid: <paramref name="touched"/> when any
    /// sample is inside a triangle, <paramref name="covered"/> when all are. Samples outside the viewport count as
    /// shown.
    /// </summary>
    public static void Cells(
        float[] u,
        float[] v,
        int[] triangles,
        int cellsW,
        int cellsH,
        int step,
        float viewX,
        float viewY,
        float viewW,
        float viewH,
        int targetH,
        bool rowsFromTop,
        bool[] touched,
        bool[] covered
    )
    {
        // Each cell reads the samples at 0, 1/2 and 1 of its side, shared with its neighbours: a lattice at half a
        // cell. Each triangle marks only the lattice points in its bounding box.
        int lw = 2 * cellsW + 1;
        int lh = 2 * cellsH + 1;
        var inside = new bool[lw * lh];
        float half = step * 0.5f;
        for (int t = 0; t + 2 < triangles.Length; t += 3)
        {
            int a = triangles[t];
            int b = triangles[t + 1];
            int c = triangles[t + 2];
            float minU = Math.Max(0f, Math.Min(u[a], Math.Min(u[b], u[c])));
            float maxU = Math.Min(1f, Math.Max(u[a], Math.Max(u[b], u[c])));
            float minV = Math.Max(0f, Math.Min(v[a], Math.Min(v[b], v[c])));
            float maxV = Math.Min(1f, Math.Max(v[a], Math.Max(v[b], v[c])));
            if (minU > maxU || minV > maxV)
                continue;
            float low = viewY + minV * viewH;
            float high = viewY + maxV * viewH;
            int i0 = Math.Max(0, (int)Math.Floor((viewX + minU * viewW) / half) - 1);
            int i1 = Math.Min(lw - 1, (int)Math.Ceiling((viewX + maxU * viewW) / half) + 1);
            int j0 = Math.Max(0, (int)Math.Floor((rowsFromTop ? targetH - high : low) / half) - 1);
            int j1 = Math.Min(
                lh - 1,
                (int)Math.Ceiling((rowsFromTop ? targetH - low : high) / half) + 1
            );
            for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
            {
                int k = j * lw + i;
                if (inside[k])
                    continue;
                float py = rowsFromTop ? targetH - j * half : j * half;
                float su = (i * half - viewX) / viewW;
                float sv = (py - viewY) / viewH;
                inside[k] =
                    su >= 0f
                    && su <= 1f
                    && sv >= 0f
                    && sv <= 1f
                    && Inside(su, sv, u[a], v[a], u[b], v[b], u[c], v[c]);
            }
        }
        for (int cy = 0; cy < cellsH; cy++)
        for (int cx = 0; cx < cellsW; cx++)
        {
            int count = 0;
            for (int sy = 0; sy < 3; sy++)
            for (int sx = 0; sx < 3; sx++)
                if (inside[(2 * cy + sy) * lw + 2 * cx + sx])
                    count++;
            int cell = cy * cellsW + cx;
            touched[cell] = count > 0;
            covered[cell] = count == 9;
        }
    }

    /// <summary>Puts the off read's value into the switch's read and the off read after it wherever
    /// <paramref name="hidden"/> is set, so a same-picture judge (<see cref="SamePicture"/>) sees no change there. The
    /// whole-eye RMS then averages over the hidden cells too, which lowers it by about the square root of the shown
    /// share; tiles are judged as before.</summary>
    public static void Neutralize(float[] on, float[] after, float[] off, bool[] hidden)
    {
        for (int i = 0; i < hidden.Length; i++)
            if (hidden[i])
            {
                on[i] = off[i];
                after[i] = off[i];
            }
    }

    /// <summary>Mean absolute difference of two fields over the cells <paramref name="cells"/> marks; 0 for none.</summary>
    public static float MeanChange(float[] a, float[] b, bool[] cells)
    {
        double sum = 0;
        int n = 0;
        for (int i = 0; i < cells.Length; i++)
            if (cells[i])
            {
                sum += Math.Abs(a[i] - b[i]);
                n++;
            }
        return n == 0 ? 0f : (float)(sum / n);
    }

    /// <summary>Mean of a field over the cells <paramref name="cells"/> marks; 0 for none.</summary>
    public static float Mean(float[] field, bool[] cells)
    {
        double sum = 0;
        int n = 0;
        for (int i = 0; i < cells.Length; i++)
            if (cells[i])
            {
                sum += field[i];
                n++;
            }
        return n == 0 ? 0f : (float)(sum / n);
    }

    /// <summary>Whether the mask covers viewport point (<paramref name="pu"/>, <paramref name="pv"/>).</summary>
    public static bool Covers(float[] u, float[] v, int[] triangles, float pu, float pv) =>
        InsideAny(u, v, triangles, pu, pv);

    /// <summary>Where the eye's forward axis lands in the viewport: tangent 0 between the edges.</summary>
    public static (float U, float V) PrincipalPoint(
        float left,
        float right,
        float bottom,
        float top
    ) => (-left / (right - left), -bottom / (top - bottom));

    /// <summary>The mask over an <paramref name="n"/> by <paramref name="n"/> grid of the viewport: the share of
    /// points it covers (what it can save at most, since the full-screen passes still shade every pixel) and the mean
    /// of the points it leaves shown, the lens hole's centre (0.5, 0.5 when it covers all).</summary>
    public static (float Hidden, float HoleU, float HoleV) Scan(
        float[] u,
        float[] v,
        int[] triangles,
        int n
    )
    {
        double su = 0;
        double sv = 0;
        int shown = 0;
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float pu = (x + 0.5f) / n;
            float pv = (y + 0.5f) / n;
            if (InsideAny(u, v, triangles, pu, pv))
                continue;
            su += pu;
            sv += pv;
            shown++;
        }
        float hidden = 1f - (float)shown / (n * n);
        return shown == 0
            ? (hidden, 0.5f, 0.5f)
            : (hidden, (float)(su / shown), (float)(sv / shown));
    }

    /// <summary>
    /// The share of the mask (on an <paramref name="n"/> by <paramref name="n"/> grid) with shown picture farther out on
    /// the same ray from the eye's axis. A lens hides the rim, so what lies past a hidden point is hidden too and this
    /// is about 0. A mesh cut for a narrower view than the eye draws reads about 1: it would black out pieces in the
    /// middle of the picture. A strip of half a grid step along the view's edge counts as hidden.
    /// </summary>
    public static float ShownOutside(
        float[] u,
        float[] v,
        int[] triangles,
        float axisU,
        float axisV,
        int n
    )
    {
        float inset = 0.5f / n;
        int hidden = 0;
        int open = 0;
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float pu = (x + 0.5f) / n;
            float pv = (y + 0.5f) / n;
            if (!InsideAny(u, v, triangles, pu, pv))
                continue;
            hidden++;
            float k = MathF.Min(ToEdge(axisU, pu, inset), ToEdge(axisV, pv, inset));
            if (
                k > 1f
                && !InsideAny(
                    u,
                    v,
                    triangles,
                    axisU + (k * (pu - axisU)),
                    axisV + (k * (pv - axisV))
                )
            )
                open++;
        }
        return hidden == 0 ? 0f : (float)open / hidden;

        // How many times the way from the axis to the point reaches the view's edge, along one side.
        static float ToEdge(float axis, float at, float inset)
        {
            float way = at - axis;
            if (way > 0f)
                return (1f - inset - axis) / way;
            return way < 0f ? (inset - axis) / way : float.PositiveInfinity;
        }
    }

    /// <summary><paramref name="cells"/> (<paramref name="w"/> by <paramref name="h"/>, row-major) grown by
    /// <paramref name="by"/> cells on every side, as a new field.</summary>
    public static bool[] Grow(bool[] cells, int w, int h, int by)
    {
        var grown = new bool[cells.Length];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            if (!cells[y * w + x])
                continue;
            for (int gy = Math.Max(0, y - by); gy <= Math.Min(h - 1, y + by); gy++)
            for (int gx = Math.Max(0, x - by); gx <= Math.Min(w - 1, x + by); gx++)
                grown[gy * w + gx] = true;
        }
        return grown;
    }

    private static bool InsideAny(float[] u, float[] v, int[] triangles, float pu, float pv)
    {
        for (int i = 0; i + 2 < triangles.Length; i += 3)
            if (
                Inside(
                    pu,
                    pv,
                    u[triangles[i]],
                    v[triangles[i]],
                    u[triangles[i + 1]],
                    v[triangles[i + 1]],
                    u[triangles[i + 2]],
                    v[triangles[i + 2]]
                )
            )
                return true;
        return false;
    }

    /// <summary>Point in triangle, either winding, edges included (<see cref="Edge"/>); a triangle with no area
    /// contains nothing.</summary>
    private static bool Inside(
        float px,
        float py,
        float ax,
        float ay,
        float bx,
        float by,
        float cx,
        float cy
    )
    {
        if (Math.Abs((bx - ax) * (cy - ay) - (cx - ax) * (by - ay)) <= Edge * Edge)
            return false;
        // Each cross product is the distance from its edge times the edge's length: the slack stays a distance,
        // so a tiny triangle does not reach far past its edges.
        float d1 = (px - bx) * (ay - by) - (ax - bx) * (py - by);
        float d2 = (px - cx) * (by - cy) - (bx - cx) * (py - cy);
        float d3 = (px - ax) * (cy - ay) - (cx - ax) * (py - ay);
        float e1 = Edge * MathF.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by));
        float e2 = Edge * MathF.Sqrt((bx - cx) * (bx - cx) + (by - cy) * (by - cy));
        float e3 = Edge * MathF.Sqrt((cx - ax) * (cx - ax) + (cy - ay) * (cy - ay));
        bool negative = d1 < -e1 || d2 < -e2 || d3 < -e3;
        bool positive = d1 > e1 || d2 > e2 || d3 > e3;
        return !(negative && positive);
    }
}
