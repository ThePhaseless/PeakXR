using System;

namespace PeakXR.Core;

/// <summary>
/// Tells whether a noisy picture was shaded in 2x2 or 4x4 blocks (self-test vr.531): inside a block neighbouring pixels
/// are equal, so the differences between neighbours gather in the columns where blocks meet.
/// </summary>
public static class ShadingBlocks
{
    /// <summary>
    /// The mean RGB difference between a pixel and its right neighbour, per column modulo 4: the smallest of the four
    /// means over the largest. Near 1 means no blocks (a flat picture reads 1 too), near 0 means blocks. Reads columns
    /// <paramref name="x0"/> to <paramref name="x1"/> and rows <paramref name="y0"/> to <paramref name="y1"/> (ends
    /// excluded) of an RGBA32 picture <paramref name="w"/> px wide.
    /// </summary>
    public static float Contrast(byte[] rgba, int w, int x0, int y0, int x1, int y1)
    {
        var sums = new long[4];
        var counts = new int[4];
        for (int y = y0; y < y1; y++)
        for (int x = x0; x < x1 - 1; x++)
        {
            int i = 4 * (y * w + x);
            for (int c = i; c < i + 3; c++)
                sums[x & 3] += Math.Abs(rgba[c] - rgba[c + 4]);
            counts[x & 3]++;
        }
        float min = float.MaxValue;
        float max = 0f;
        for (int k = 0; k < 4; k++)
        {
            float mean = (float)sums[k] / Math.Max(counts[k], 1);
            min = Math.Min(min, mean);
            max = Math.Max(max, mean);
        }
        return max > 0f ? min / max : 1f;
    }
}
