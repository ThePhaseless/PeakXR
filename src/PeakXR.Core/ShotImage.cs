using System;
using System.Collections.Generic;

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
    /// Returns <paramref name="rgba"/> itself for a factor of 1, else <paramref name="into"/> (its length exactly the
    /// result's) or a new array.</summary>
    public static byte[] Downscale(
        byte[] rgba,
        int width,
        int height,
        int factor,
        out int outWidth,
        out int outHeight,
        byte[] into = null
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
        var dst = into ?? new byte[outWidth * outHeight * 4];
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

/// <summary>
/// The shots' pixel buffers, used again: a full eye is 10 MB and a run takes about a thousand shots, which as new
/// arrays each time would churn gigabytes through the game's heap. Keeps the last few returned (a size that stops
/// coming, such as an old dynamic-resolution crop, drops out). Any thread.
/// </summary>
public sealed class ShotBuffers
{
    readonly List<byte[]> free = new List<byte[]>();
    readonly int keep;

    public ShotBuffers(int keep) => this.keep = keep;

    /// <summary>A kept buffer of exactly <paramref name="length"/> bytes, or a new one.</summary>
    public byte[] Rent(int length)
    {
        lock (free)
        {
            for (int i = free.Count - 1; i >= 0; i--)
            {
                if (free[i].Length != length)
                    continue;
                var buffer = free[i];
                free.RemoveAt(i);
                return buffer;
            }
        }
        return new byte[length];
    }

    /// <summary>Gives <paramref name="buffer"/> back (null is ignored); the oldest kept one goes when full.</summary>
    public void Return(byte[] buffer)
    {
        if (buffer == null)
            return;
        lock (free)
        {
            if (free.Count >= keep)
                free.RemoveAt(0);
            free.Add(buffer);
        }
    }
}
