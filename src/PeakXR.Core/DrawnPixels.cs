using System;

namespace PeakXR.Core;

/// <summary>
/// Verdict of self-test vr.02c and vr.04's pixel check: a panel reaches the eye when hiding it changes clearly more of
/// the eye's RGBA8 image than one more frame of the moving scene does. Placement checks compute where a panel would be
/// and cannot see that nothing was drawn there (issue #131).
/// </summary>
public static class DrawnPixels
{
    /// <summary>How far (0-255) a colour channel must move for the pixel to count as changed; past video noise,
    /// water shimmer and dither.</summary>
    public const int ChannelStep = 40;

    /// <summary>Share of an eye's pixels that hiding the panel must change beyond the scene's own change. The smallest
    /// panel, the title's connection popup, covers about 7 % of an eye; a laser dot well under 1 %.</summary>
    public const float MinShare = 0.01f;

    /// <summary>Frames in a row a panel must look the same before its pixels are read. In the logged runs a popup's plate
    /// came about 60 ms after it opened, two or three frames.</summary>
    public const int SettledFrames = 6;

    /// <summary>How long a panel may keep changing before the check says so by name.</summary>
    public const float SettleSeconds = 3f;

    /// <summary>Share of pixels whose red, green or blue moved by at least <see cref="ChannelStep"/>; 0 for empty or
    /// differently sized images.</summary>
    public static float ChangedShare(byte[] a, byte[] b)
    {
        if (a == null || b == null || a.Length != b.Length || a.Length < 4)
            return 0f;
        int changed = 0;
        for (int i = 0; i + 3 < a.Length; i += 4)
        {
            if (
                Math.Abs(a[i] - b[i]) >= ChannelStep
                || Math.Abs(a[i + 1] - b[i + 1]) >= ChannelStep
                || Math.Abs(a[i + 2] - b[i + 2]) >= ChannelStep
            )
                changed++;
        }
        return changed / (a.Length / 4f);
    }

    /// <summary>Fewest uncovered pixels for a hand-sized see-through thing to count as standing out in an eye; a
    /// ghost hand 1.2 m off covers a few thousand.</summary>
    public const int MinUncovered = 50;

    /// <summary>What hiding a small thing uncovered (vr.173's ghost hand): how many pixels moved by
    /// <see cref="ChannelStep"/> between <paramref name="shown"/> and <paramref name="hidden"/> without having moved
    /// between <paramref name="before"/> and <paramref name="shown"/> (the scene's own motion), with their mean colour
    /// (0xRRGGBB) shown and hidden. A thing as pale as what is behind it uncovers nothing: the first ghost hand moved
    /// sand by 20 to 30 a channel.</summary>
    public static int Uncovered(
        byte[] before,
        byte[] shown,
        byte[] hidden,
        out int drawn,
        out int behind
    )
    {
        drawn = behind = 0;
        if (
            before == null
            || shown == null
            || hidden == null
            || before.Length != shown.Length
            || hidden.Length != shown.Length
        )
            return 0;
        int count = 0;
        Span<long> sum = stackalloc long[6];
        for (int i = 0; i + 3 < shown.Length; i += 4)
        {
            if (!Moved(shown, hidden, i) || Moved(before, shown, i))
                continue;
            count++;
            for (int k = 0; k < 3; k++)
            {
                sum[k] += shown[i + k];
                sum[k + 3] += hidden[i + k];
            }
        }
        if (count > 0)
        {
            drawn = (int)((sum[0] / count << 16) | (sum[1] / count << 8) | (sum[2] / count));
            behind = (int)((sum[3] / count << 16) | (sum[4] / count << 8) | (sum[5] / count));
        }
        return count;
    }

    private static bool Moved(byte[] a, byte[] b, int i) =>
        Math.Abs(a[i] - b[i]) >= ChannelStep
        || Math.Abs(a[i + 1] - b[i + 1]) >= ChannelStep
        || Math.Abs(a[i + 2] - b[i + 2]) >= ChannelStep;

    /// <summary>Share of an eye's pixels a fade at its peak must leave black (issue #170 item 5): the fade sphere draws
    /// last, so only something drawn above it shows through.</summary>
    public const float FadeDark = 0.95f;

    /// <summary>Highest red (of 255) that still counts as black under a full fade. The fade sphere draws before
    /// post-processing, and the game's grade then lifts pure black to about (13, 0, 0): every pixel of a fully faded
    /// eye read 12-14 red and 0-1 green and blue in two scenes (runs of 2026-11-25, RGBA32 readback). Twice that floor
    /// still sits far under anything drawn over the fade.</summary>
    public const int FadeDarkRed = 24;

    /// <summary>Highest green and blue (of 255) that still count as black: the grade lifts red only, so a dim grey
    /// under the red floor is something showing.</summary>
    public const int FadeDarkOther = 4;

    /// <summary>Share of pixels whose red is at most <paramref name="maxRed"/> and green and blue at most
    /// <paramref name="maxOther"/> (bytes in RGBA order); 0 for an empty image.</summary>
    public static float DarkShare(
        byte[] rgba,
        int maxRed = FadeDarkRed,
        int maxOther = FadeDarkOther
    )
    {
        if (rgba == null || rgba.Length < 4)
            return 0f;
        int dark = 0;
        for (int i = 0; i + 3 < rgba.Length; i += 4)
            if (rgba[i] <= maxRed && rgba[i + 1] <= maxOther && rgba[i + 2] <= maxOther)
                dark++;
        return dark / (rgba.Length / 4f);
    }

    /// <summary>Mean red, green and blue of an image, for a note that says what colour a dark eye was; zeros for an
    /// empty image.</summary>
    public static (int R, int G, int B) MeanColour(byte[] rgba)
    {
        if (rgba == null || rgba.Length < 4)
            return (0, 0, 0);
        long r = 0,
            g = 0,
            b = 0;
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            r += rgba[i];
            g += rgba[i + 1];
            b += rgba[i + 2];
        }
        int count = rgba.Length / 4;
        return ((int)(r / count), (int)(g / count), (int)(b / count));
    }

    /// <summary>Whether a panel is in the eye: <paramref name="signal"/> is the share changed by hiding it,
    /// <paramref name="noise"/> the share changed by one more frame with it shown.</summary>
    public static bool PanelDrawn(float noise, float signal) => signal - noise >= MinShare;

    /// <summary>Share of a see-through thing's own silhouette that hiding it must change for its shape to read
    /// (vr.601's stow ghost, #271). Box shares miss a thing as pale as the ground: the first stow ghost changed 2.3 %
    /// of its box against <see cref="MinShare"/>'s 1 % while the sand swallowed it, about a quarter of its silhouette
    /// (edges). Its dark rim and pale fill each move a channel by <see cref="ChannelStep"/> on sand and in shadow, so a
    /// drawn ghost scores near 1; the rim band alone is about a quarter.</summary>
    public const float MinShapeShare = 0.5f;

    /// <summary>The share of a thing's silhouette that hiding it changed: <paramref name="signal"/> (hiding it) less
    /// <paramref name="noise"/> (one more frame shown) over <paramref name="silhouette"/> (drawing it opaque instead),
    /// all <see cref="ChangedShare"/>s of one image; 0 with no silhouette.</summary>
    public static float ShapeShare(float noise, float signal, float silhouette) =>
        silhouette > 0f ? (signal - noise) / silhouette : 0f;
}

/// <summary>Frames since a panel's look last changed; the look is any number that differs when the panel does.</summary>
public sealed class SteadyFrames
{
    private int last;
    private int frames = -1;

    /// <summary>Takes this frame's look; returns how many frames in a row it has now matched the one before.</summary>
    public int Feed(int look)
    {
        frames = frames >= 0 && look == last ? frames + 1 : 0;
        last = look;
        return frames;
    }
}
