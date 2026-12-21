using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>A block of pixels in an eye read, in the read's own row order.</summary>
public readonly record struct PixelBox(int X, int Y, int Width, int Height)
{
    public int Area => Width * Height;
}

/// <summary>
/// Verdict of the UI placement steps' pixel proof (#328): a widget reaches the eye when hiding it changes its own patch
/// of the eye's RGBA8 image and showing it again brings the patch back. <see cref="DrawnPixels"/> weighs a change
/// against the whole eye, where a 2 degree label is lost in the water's shimmer.
/// </summary>
public static class WidgetPixels
{
    /// <summary>Share of its box a widget must change beyond the scene's own change. The box is cut to what the widget
    /// draws, and thin text still inks several times this; vr.173's read had 0.2 % of the eye moving on its own with time
    /// held.</summary>
    public const float MinShare = 0.02f;

    /// <summary>Fainter than this, a widget may move no channel by <see cref="DrawnPixels.ChannelStep"/> on ground near
    /// its own colour.</summary>
    public const float MinAlpha = 0.5f;

    /// <summary>Share of its box a widget needs inside the eye's view.</summary>
    public const float MinInside = 0.5f;

    /// <summary>Fewest pixels a box may hold: 2 % of it is then four pixels.</summary>
    public const int MinArea = 200;

    /// <summary>The box round <paramref name="points"/> (-1 to 1 across the eye's view, y up) in a read
    /// <paramref name="width"/> by <paramref name="height"/> px whose view is drawn into the given viewport (px, from the
    /// target's bottom), cut to that view. <paramref name="rowsFromTop"/> says the read's first row is the target's top.
    /// <paramref name="inside"/> is the share of the uncut box in the view.</summary>
    public static PixelBox Box(
        IReadOnlyList<Vector2> points,
        float viewX,
        float viewY,
        float viewW,
        float viewH,
        int width,
        int height,
        bool rowsFromTop,
        out float inside
    )
    {
        inside = 0f;
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        foreach (var p in points)
        {
            min = Vector2.Min(min, p);
            max = Vector2.Max(max, p);
        }
        var whole = max - min;
        var lo = Vector2.Max(min, -Vector2.One);
        var hi = Vector2.Min(max, Vector2.One);
        var cut = hi - lo;
        if (points.Count == 0 || cut.X <= 0f || cut.Y <= 0f)
            return default;
        inside = cut.X * cut.Y / (whole.X * whole.Y);
        float low = viewY + (lo.Y + 1f) * 0.5f * viewH;
        float high = viewY + (hi.Y + 1f) * 0.5f * viewH;
        int x0 = Math.Max(0, (int)MathF.Floor(viewX + (lo.X + 1f) * 0.5f * viewW));
        int x1 = Math.Min(width, (int)MathF.Ceiling(viewX + (hi.X + 1f) * 0.5f * viewW));
        int y0 = Math.Max(0, (int)MathF.Floor(rowsFromTop ? height - high : low));
        int y1 = Math.Min(height, (int)MathF.Ceiling(rowsFromTop ? height - low : high));
        return x1 > x0 && y1 > y0 ? new PixelBox(x0, y0, x1 - x0, y1 - y0) : default;
    }

    /// <summary>Whether the widget in <paramref name="box"/> is drawn. <paramref name="signal"/> is the share of its
    /// pixels that changed when it was hidden (<paramref name="on"/> to <paramref name="off"/>) and changed again when it
    /// came back (<paramref name="again"/>); <paramref name="noise"/> the share that differs between the two images with
    /// it on, which lie farther apart than either pair around the hide.</summary>
    public static bool Drawn(
        byte[] on,
        byte[] off,
        byte[] again,
        int width,
        PixelBox box,
        out float signal,
        out float noise
    )
    {
        signal = noise = 0f;
        if (
            on == null
            || off == null
            || again == null
            || on.Length != off.Length
            || on.Length != again.Length
            || !Holds(on, width, box)
        )
            return false;
        int hidden = 0,
            moved = 0;
        for (int y = box.Y; y < box.Y + box.Height; y++)
        {
            int end = (y * width + box.X + box.Width) * 4;
            for (int i = (y * width + box.X) * 4; i < end; i += 4)
            {
                if (DrawnPixels.Moved(on, off, i) && DrawnPixels.Moved(again, off, i))
                    hidden++;
                if (DrawnPixels.Moved(on, again, i))
                    moved++;
            }
        }
        signal = hidden / (float)box.Area;
        noise = moved / (float)box.Area;
        return signal - noise >= MinShare;
    }

    /// <summary>The pixels of <paramref name="box"/> alone, row by row, from a read <paramref name="width"/> px wide: a
    /// read of both eyes is 10 MB or more, so one kept per part of a widget keeps only this. Null without a read, or
    /// with a box outside it.</summary>
    public static byte[] Cut(byte[] pixels, int width, PixelBox box)
    {
        if (!Holds(pixels, width, box))
            return null;
        var cut = new byte[box.Area * 4];
        for (int y = 0; y < box.Height; y++)
            Array.Copy(
                pixels,
                ((box.Y + y) * width + box.X) * 4,
                cut,
                y * box.Width * 4,
                box.Width * 4
            );
        return cut;
    }

    /// <summary>Share of the pixels a dark part covers that it must darken (vr.137's beam edge).</summary>
    public const float MinDarker = 0.9f;

    /// <summary>Of the pixels in <paramref name="box"/> that hiding a widget changed (as <see cref="Drawn"/> counts
    /// them), the share that is darker with it on; 0 when none changed. A pale edge lightens them.</summary>
    public static float DarkerShare(byte[] on, byte[] off, byte[] again, int width, PixelBox box)
    {
        int changed = 0,
            darker = 0;
        for (int y = box.Y; y < box.Y + box.Height; y++)
        {
            int end = (y * width + box.X + box.Width) * 4;
            for (int i = (y * width + box.X) * 4; i < end; i += 4)
            {
                if (!DrawnPixels.Moved(on, off, i) || !DrawnPixels.Moved(again, off, i))
                    continue;
                changed++;
                if (on[i] + on[i + 1] + on[i + 2] < off[i] + off[i + 1] + off[i + 2])
                    darker++;
            }
        }
        return changed > 0 ? darker / (float)changed : 0f;
    }

    /// <summary>How well a thin dark line reads where it passes pixel (<paramref name="x"/>, <paramref name="y"/>): the
    /// best contrast, within <paramref name="reach"/> px, of a pixel it darkens (<paramref name="on"/>) against the same
    /// pixel without it (<paramref name="off"/>), and that pixel's luminance without it. 1 where it darkens none.</summary>
    public static float LineRatio(
        byte[] on,
        byte[] off,
        int width,
        int x,
        int y,
        int reach,
        out float ground
    )
    {
        float best = 1f;
        ground = At(off, (y * width + x) * 4);
        int height = on.Length / 4 / width;
        for (int v = Math.Max(0, y - reach); v <= Math.Min(height - 1, y + reach); v++)
        for (int u = Math.Max(0, x - reach); u <= Math.Min(width - 1, x + reach); u++)
        {
            int i = (v * width + u) * 4;
            float with = At(on, i),
                without = At(off, i);
            float ratio = Contrast.Ratio(with, without);
            if (with < without && ratio > best)
            {
                best = ratio;
                ground = without;
            }
        }
        return best;
    }

    /// <summary>Least contrast, in the eye's own pixels, of each part of the title's main page (#435): a label against its
    /// plank, the logo against its rim. Under the game's bloom SETTINGS, CREDITS and QUIT read 1.2-1.4:1 and the logo
    /// 1.1:1; the labels the owner found readable read 1.7:1 and up. Under WCAG's 3:1: strokes three pixels wide never
    /// reach their full colour.</summary>
    public const float MinReadable = 1.5f;

    /// <summary>Contrast of a text or mark, its own edge included, with what it covers: the 95th percentile over
    /// <paramref name="box"/> of each pixel's ratio with it on against hidden, so thin strokes count and a stray pixel does
    /// not. 1 when nothing shows.</summary>
    public static float InkRatio(byte[] on, byte[] off, int width, PixelBox box)
    {
        if (!Pair(on, off, width, box))
            return 1f;
        var ratios = new List<float>(box.Area);
        for (int y = box.Y; y < box.Y + box.Height; y++)
        for (int x = box.X; x < box.X + box.Width; x++)
        {
            int i = (y * width + x) * 4;
            ratios.Add(Contrast.Ratio(At(on, i), At(off, i)));
        }
        ratios.Sort();
        return ratios[ratios.Count * 19 / 20];
    }

    /// <summary>Contrast of a mark with what stands round it: the median, over the pixels within <paramref name="reach"/>
    /// px of it, against the mark's own median luminance. <paramref name="marked"/> is the same view with the mark black:
    /// a pixel under half its luminance there is the mark, one that kept at least 0.9 may be rim, and the half-covered
    /// edge between counts as neither. 1 without a mark or a rim.</summary>
    public static float RimRatio(byte[] on, byte[] marked, int width, PixelBox box, int reach)
    {
        if (!Pair(on, marked, width, box))
            return 1f;
        // The rim of a mark that touches its box lies outside it.
        int x0 = Math.Max(0, box.X - reach),
            y0 = Math.Max(0, box.Y - reach),
            x1 = Math.Min(width, box.X + box.Width + reach),
            y1 = Math.Min(on.Length / 4 / width, box.Y + box.Height + reach);
        var near = new bool[(x1 - x0) * (y1 - y0)];
        var mark = new List<float>();
        for (int y = box.Y; y < box.Y + box.Height; y++)
        for (int x = box.X; x < box.X + box.Width; x++)
        {
            int i = (y * width + x) * 4;
            float lit = At(on, i);
            if (At(marked, i) >= 0.5f * lit)
                continue;
            mark.Add(lit);
            for (int v = Math.Max(y0, y - reach); v <= Math.Min(y1 - 1, y + reach); v++)
            for (int u = Math.Max(x0, x - reach); u <= Math.Min(x1 - 1, x + reach); u++)
                near[(v - y0) * (x1 - x0) + u - x0] = true;
        }
        if (mark.Count == 0)
            return 1f;
        mark.Sort();
        float own = mark[mark.Count / 2];
        var ratios = new List<float>();
        for (int y = y0; y < y1; y++)
        for (int x = x0; x < x1; x++)
        {
            int i = (y * width + x) * 4;
            float lit = At(on, i);
            if (near[(y - y0) * (x1 - x0) + x - x0] && At(marked, i) >= 0.9f * lit)
                ratios.Add(Contrast.Ratio(lit, own));
        }
        ratios.Sort();
        return ratios.Count > 0 ? ratios[ratios.Count / 2] : 1f;
    }

    private static float At(byte[] image, int i) =>
        Contrast.Luminance(new Vector3(image[i], image[i + 1], image[i + 2]) / 255f);

    private static bool Holds(byte[] pixels, int width, PixelBox box) =>
        pixels != null
        && box.Area > 0
        && box.X + box.Width <= width
        && (box.Y + box.Height) * width * 4 <= pixels.Length;

    private static bool Pair(byte[] a, byte[] b, int width, PixelBox box) =>
        Holds(a, width, box) && b != null && a.Length == b.Length;

    /// <summary>Why a widget's pixels cannot prove it, with what was measured, or null when they can:
    /// <paramref name="strongest"/> names its most opaque graphic, at <paramref name="alpha"/>.</summary>
    public static string Refusal(string strongest, float alpha, float inside, int area)
    {
        static string P(float share) =>
            MathF.Round(share * 100f).ToString(CultureInfo.InvariantCulture) + " %";
        return alpha < MinAlpha
                ? $"its strongest graphic '{strongest}' is at {P(alpha)} alpha, under {P(MinAlpha)}"
            : inside < MinInside
                ? $"{P(inside)} of it is inside the eye's view, under {P(MinInside)}"
            : area < MinArea
                ? FormattableString.Invariant($"it covers {area} px of the eye, under {MinArea}")
            : null;
    }
}
