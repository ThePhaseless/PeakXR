namespace PeakXR.Core.Tests;

public class ShadowTexelAnchorTests
{
    const int Atlas = 2048;

    // A sun some way up and round, its frame as the engine's light view: x and y across the light, z along it.
    static readonly Quaternion Sun =
        Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.7f)
        * Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.9f);
    static readonly Vector3 Ex = Vector3.Transform(Vector3.UnitX, Sun);
    static readonly Vector3 Ey = Vector3.Transform(Vector3.UnitY, Sun);
    static readonly Vector3 Ez = Vector3.Transform(Vector3.UnitZ, Sun);

    /// <summary>One cascade as the engine fits it: <paramref name="size"/> metres across on <paramref name="res"/>
    /// texels at (<paramref name="ox"/>, <paramref name="oy"/>) in the atlas, centred on the head in whole texels
    /// counted from the origin. Rows 0 and 1 of world-to-atlas, in floats as the engine hands them over.</summary>
    static (Vector4 Row0, Vector4 Row1) Cascade(Vector3 head, float size, int res, int ox, int oy)
    {
        double texel = size / (double)res;
        double cx = Math.Round(Vector3.Dot(Ex, head) / texel) * texel;
        double cy = Math.Round(Vector3.Dot(Ey, head) / texel) * texel;
        double sx = res / (size * (double)Atlas);
        var r0 = Ex * (float)sx;
        var r1 = Ey * (float)sx;
        return (
            new Vector4(r0, (float)((ox + res * 0.5 - cx / texel) / Atlas)),
            new Vector4(r1, (float)((oy + res * 0.5 - cy / texel) / Atlas))
        );
    }

    /// <summary>Where <paramref name="p"/> falls on the shifted grid, in atlas texels, in doubles.</summary>
    static (double X, double Y) Texel(Vector3 p, Vector4 r0, Vector4 r1, float sx, float sy) =>
        (
            ((double)r0.X * p.X + (double)r0.Y * p.Y + (double)r0.Z * p.Z + r0.W) * Atlas + sx,
            ((double)r1.X * p.X + (double)r1.Y * p.Y + (double)r1.Z * p.Z + r1.W) * Atlas + sy
        );

    static double Frac(double a, double b)
    {
        double d = a - b;
        return Math.Abs(d - Math.Round(d));
    }

    /// <summary>Walks the head 50 m in steps of a few millimetres along <paramref name="dir"/> (plus a little side
    /// wobble) with <paramref name="count"/> cascades, and checks every cascade's grid holds a point fixed in the
    /// world to the same part of a texel all the way, and the anchor stays within 0.71 texel of the head.</summary>
    static void Walk(Vector3 start, Vector3 dir, int count)
    {
        float[] sizes = [8f, 20f, 45f, 100f];
        int res = count == 1 ? Atlas : Atlas / 2;
        var anchors = new ShadowTexelAnchor[count];
        var first = new (double X, double Y)[count];
        var probe = start + new Vector3(3f, -1.6f, 2f);
        var head = start;
        int steps = 0;
        for (double walked = 0; walked < 50.0; steps++)
        {
            float step = 0.004f + 0.003f * (steps % 7) / 7f;
            var wobble = 0.002f * MathF.Sin(steps * 0.37f) * Vector3.Cross(dir, Vector3.UnitY);
            head += dir * step + wobble;
            walked += step;
            for (int c = 0; c < count; c++)
            {
                var (r0, r1) = Cascade(head, sizes[c], res, (c % 2) * res, (c / 2) * res);
                anchors[c] ??= new ShadowTexelAnchor();
                anchors[c].Follow(head, r0, r1, Atlas, Atlas);
                Assert.True(anchors[c].TryShift(r0, r1, Atlas, Atlas, out float sx, out float sy));
                Assert.InRange(sx, -0.5f, 0.5f);
                Assert.InRange(sy, -0.5f, 0.5f);
                var t = Texel(probe, r0, r1, sx, sy);
                if (steps == 0)
                    first[c] = t;
                Assert.True(
                    Frac(t.X, first[c].X) < 1e-4 && Frac(t.Y, first[c].Y) < 1e-4,
                    $"cascade {c} of {count} re-cut at step {steps}: {t.X - first[c].X}, {t.Y - first[c].Y}"
                );
                double texel = sizes[c] / res;
                double gap = Vector3.Distance(anchors[c].Point, head);
                Assert.True(
                    gap <= 0.71 * texel + 1e-3 * texel + 5e-4,
                    $"cascade {c}: anchor {gap / texel:0.000} texel from the head"
                );
            }
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void WalkingNeverShiftsTheGridByAFraction(int cascades) =>
        Walk(new Vector3(12f, 3f, -7f), Vector3.Normalize(new Vector3(1f, 0f, 0.3f)), cascades);

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void HoldsFourKilometresOut(int cascades) =>
        Walk(
            new Vector3(4000f, 310f, -3800f),
            Vector3.Normalize(new Vector3(-0.4f, 0.1f, 1f)),
            cascades
        );

    [Fact]
    public void FollowsAlongTheLightWithoutTouchingTheGrid() =>
        Walk(new Vector3(-50f, 20f, 9f), Ez, 4);

    [Fact]
    public void ReversedDepthChangesNothingAcross()
    {
        // Rows 0 and 1 of the matrix are the same whichever way its depth row runs; only they go in.
        var head = new Vector3(373f, 12f, -40f);
        var (r0, r1) = Cascade(head, 20f, 1024, 1024, 0);
        var forward = new Matrix4x4(
            r0.X,
            r0.Y,
            r0.Z,
            r0.W,
            r1.X,
            r1.Y,
            r1.Z,
            r1.W,
            Ez.X,
            Ez.Y,
            Ez.Z,
            0.25f,
            0f,
            0f,
            0f,
            1f
        );
        var reversed = forward with { M31 = -Ez.X, M32 = -Ez.Y, M33 = -Ez.Z, M34 = 0.75f };
        float[] got = new float[4];
        int i = 0;
        foreach (var m in new[] { forward, reversed })
        {
            var a = new ShadowTexelAnchor();
            a.Reset(head - Ex * 0.3f);
            var row0 = new Vector4(m.M11, m.M12, m.M13, m.M14);
            var row1 = new Vector4(m.M21, m.M22, m.M23, m.M24);
            a.Follow(head + Ez * 2f, row0, row1, Atlas, Atlas);
            Assert.True(a.TryShift(row0, row1, Atlas, Atlas, out got[i], out got[i + 1]));
            i += 2;
        }
        Assert.Equal(got[0], got[2]);
        Assert.Equal(got[1], got[3]);
    }

    [Fact]
    public void KeepsTheGridOfAPointItWasSetTo()
    {
        var head = new Vector3(40f, 2f, 40f);
        var (r0, r1) = Cascade(head, 8f, 1024, 0, 0);
        var far = head + Ex * 0.9f + Ey * 0.37f;
        var a = new ShadowTexelAnchor();
        a.Reset(far);
        Assert.True(a.TryShift(r0, r1, Atlas, Atlas, out float sx0, out float sy0));
        a.Follow(head, r0, r1, Atlas, Atlas);
        Assert.True(a.TryShift(r0, r1, Atlas, Atlas, out float sx, out float sy));
        Assert.True(Frac(sx, sx0) < 1e-4 && Frac(sy, sy0) < 1e-4);
        Assert.True(Vector3.Distance(a.Point, head) < 0.71f * 8f / 1024f + 1e-4f);
    }

    [Fact]
    public void NotFiniteHeadLeavesTheAnchor()
    {
        var head = new Vector3(5f, 1f, 5f);
        var (r0, r1) = Cascade(head, 8f, 1024, 0, 0);
        var a = new ShadowTexelAnchor();
        a.Follow(new Vector3(float.NaN, 0f, 0f), r0, r1, Atlas, Atlas);
        Assert.False(a.TryShift(r0, r1, Atlas, Atlas, out _, out _));
        a.Follow(head, r0, r1, Atlas, Atlas);
        Assert.True(a.TryShift(r0, r1, Atlas, Atlas, out float sx, out float sy));
        a.Follow(new Vector3(float.PositiveInfinity, 1f, 1f), r0, r1, Atlas, Atlas);
        a.Follow(new Vector3(1f, float.NaN, 1f), r0, r1, Atlas, Atlas);
        Assert.Equal(head, a.Point);
        Assert.True(a.TryShift(r0, r1, Atlas, Atlas, out float sx2, out float sy2));
        Assert.Equal(sx, sx2);
        Assert.Equal(sy, sy2);
    }

    [Fact]
    public void NotFiniteResetLeavesItUnset()
    {
        var a = new ShadowTexelAnchor();
        a.Reset(new Vector3(float.NaN, 0f, 0f));
        var (r0, r1) = Cascade(Vector3.Zero, 8f, 1024, 0, 0);
        Assert.False(a.TryShift(r0, r1, Atlas, Atlas, out _, out _));
    }

    [Fact]
    public void FlatOrBrokenRowsDoNotMoveOrShift()
    {
        var head = new Vector3(5f, 1f, 5f);
        var (r0, r1) = Cascade(head, 8f, 1024, 0, 0);
        var a = new ShadowTexelAnchor();
        a.Reset(head);
        a.Follow(head + Vector3.UnitX, r0, Vector4.Zero, Atlas, Atlas);
        Assert.Equal(head, a.Point);
        a.Follow(head + Vector3.UnitX, r0, r0, Atlas, Atlas);
        Assert.Equal(head, a.Point);
        Assert.False(
            a.TryShift(new Vector4(r0.X, r0.Y, r0.Z, float.NaN), r1, Atlas, Atlas, out _, out _)
        );
    }

    [Theory]
    [InlineData(0.5f, 2048, 1024, 0.5f / 2048f, 1f / 1024f)]
    [InlineData(-0.25f, 4096, 2048, -0.25f / 4096f, -0.5f / 2048f)]
    public void TexelsToUvAndClip(float texels, int atlas, int slice, float uv, float clip)
    {
        Assert.Equal(uv, ShadowTexelAnchor.UvOffset(texels, atlas), 9);
        Assert.Equal(clip, ShadowTexelAnchor.ClipOffset(texels, slice), 9);
    }
}
