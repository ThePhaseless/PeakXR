using System;
using System.Collections.Generic;

namespace PeakXR.Core;

/// <summary>
/// Tells a shimmer from a real move in a row of eye reads (self-test vr.508): the sun turns all day, so a shadow edge
/// changes between any two reads, and a plain difference cannot say whether it crept or jumped back and forth.
/// </summary>
public static class ShimmerScore
{
    /// <summary>Pixels within <paramref name="radius"/> of a shadow's border: a pixel counts as shadowed when the read
    /// with shadows <paramref name="on"/> is more than <paramref name="threshold"/> darker than the one with them off.</summary>
    public static bool[] EdgeMask(
        float[] on,
        float[] off,
        int w,
        int h,
        float threshold,
        int radius
    )
    {
        var edge = new bool[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            bool lit = false;
            bool dark = false;
            for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                int px = x + dx;
                int py = y + dy;
                if (px < 0 || py < 0 || px >= w || py >= h)
                    continue;
                int i = py * w + px;
                if (off[i] - on[i] > threshold)
                    dark = true;
                else
                    lit = true;
            }
            edge[y * w + x] = lit && dark;
        }
        return edge;
    }

    /// <summary>Per pixel, the luma it moved per read without getting anywhere: its total variation less its net
    /// change, over the steps. A steady drift scores 0.</summary>
    public static float[] Wasted(IReadOnlyList<float[]> frames)
    {
        var wasted = new float[frames.Count > 0 ? frames[0].Length : 0];
        if (frames.Count < 2)
            return wasted;
        for (int i = 0; i < wasted.Length; i++)
        {
            float total = 0f;
            for (int k = 1; k < frames.Count; k++)
                total += Math.Abs(frames[k][i] - frames[k - 1][i]);
            wasted[i] =
                (total - Math.Abs(frames[frames.Count - 1][i] - frames[0][i])) / (frames.Count - 1);
        }
        return wasted;
    }

    /// <summary>The mean of <paramref name="wasted"/> on the <paramref name="edge"/> pixels and on the rest.</summary>
    public static (float OnEdge, float Elsewhere) Flicker(float[] wasted, bool[] edge)
    {
        double onEdge = 0;
        double rest = 0;
        int edges = 0;
        for (int i = 0; i < edge.Length; i++)
        {
            if (edge[i])
            {
                onEdge += wasted[i];
                edges++;
            }
            else
                rest += wasted[i];
        }
        return (
            edges > 0 ? (float)(onEdge / edges) : 0f,
            edge.Length > edges ? (float)(rest / (edge.Length - edges)) : 0f
        );
    }
}
