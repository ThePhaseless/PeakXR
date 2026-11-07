using System;

namespace PeakXR.Core;

/// <summary>
/// Pixel work for the self-test's JPEG shots, done on a worker thread before encoding: a full eye image is
/// 1536x1720 and a run takes about a thousand shots, so each is box-filtered down to a long side a reviewer still
/// reads (about 1280 px). RGBA32 rows, as AsyncGPUReadback returns them. Shared as a source file by the observer.
/// </summary>
public static class ShotImage
{
    /// <summary>The smallest whole factor that brings the long side to <paramref name="maxSide"/> or less.</summary>
    public static int Factor(int width, int height, int maxSide) =>
        Math.Max(1, (Math.Max(width, height) + maxSide - 1) / maxSide);

    /// <summary>The mean of each <paramref name="factor"/>-square box; edge pixels past a whole box are dropped.
    /// Returns <paramref name="rgba"/> itself for a factor of 1.</summary>
    public static byte[] Downscale(
        byte[] rgba,
        int width,
        int height,
        int factor,
        out int outWidth,
        out int outHeight
    )
    {
        if (factor <= 1)
        {
            outWidth = width;
            outHeight = height;
            return rgba;
        }
        outWidth = width / factor;
        outHeight = height / factor;
        var dst = new byte[outWidth * outHeight * 4];
        int area = factor * factor;
        for (int y = 0; y < outHeight; y++)
        {
            for (int x = 0; x < outWidth; x++)
            {
                int r = 0,
                    g = 0,
                    b = 0,
                    a = 0;
                for (int dy = 0; dy < factor; dy++)
                {
                    int row = ((y * factor + dy) * width + x * factor) * 4;
                    for (int dx = 0; dx < factor; dx++)
                    {
                        int i = row + dx * 4;
                        r += rgba[i];
                        g += rgba[i + 1];
                        b += rgba[i + 2];
                        a += rgba[i + 3];
                    }
                }
                int o = (y * outWidth + x) * 4;
                dst[o] = (byte)(r / area);
                dst[o + 1] = (byte)(g / area);
                dst[o + 2] = (byte)(b / area);
                dst[o + 3] = (byte)(a / area);
            }
        }
        return dst;
    }

    /// <summary>Turns the image upside down in place (screen captures on APIs whose UV origin is the top).</summary>
    public static void FlipRows(byte[] rgba, int width, int height)
    {
        int stride = width * 4;
        var tmp = new byte[stride];
        for (int top = 0, bottom = height - 1; top < bottom; top++, bottom--)
        {
            Buffer.BlockCopy(rgba, top * stride, tmp, 0, stride);
            Buffer.BlockCopy(rgba, bottom * stride, rgba, top * stride, stride);
            Buffer.BlockCopy(tmp, 0, rgba, bottom * stride, stride);
        }
    }
}
