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

    internal static bool Moved(byte[] a, byte[] b, int i) =>
        Math.Abs(a[i] - b[i]) >= ChannelStep
        || Math.Abs(a[i + 1] - b[i + 1]) >= ChannelStep
        || Math.Abs(a[i + 2] - b[i + 2]) >= ChannelStep;

    /// <summary>Share of an eye's pixels a fade at its peak must leave black (issue #170 item 5): the fade sphere draws
    /// last, so only something drawn above it shows through.</summary>
    public const float FadeDark = 0.95f;

    /// <summary>Highest red (of 255) that still counts as black under a full fade. The fade sphere draws before
    /// post-processing, and with post on the game's grade lifted pure black to about (13, 0, 0): every pixel of a fully
    /// faded eye read 12-14 red and 0-1 green and blue in two scenes (runs of 2026-11-25, RGBA32 readback). Kept for
    /// the share, which must also hold under the wall cue's fade, where post stays on (#234); the mean is
    /// <see cref="MeanBlack"/>'s.</summary>
    public const int FadeDarkRed = 24;

    /// <summary>Highest mean channel (of 255) of an eye under a full fade: (0, 0, 0) with post-processing off at full
    /// black (#234), plus a few levels for dithering.</summary>
    public const int FadeBlackMean = 2;

    /// <summary>Whether an eye's mean colour (<see cref="MeanColour"/>) is black, every channel at most
    /// <paramref name="max"/>.</summary>
    public static bool MeanBlack((int R, int G, int B) mean, int max = FadeBlackMean) =>
        mean.R <= max && mean.G <= max && mean.B <= max;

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

    /// <summary>Share of a part of the stow ghost's silhouette (vr.601, #271) that hiding the ghost must change for that
    /// part to outline the item. Box shares miss a ghost as pale as the ground: the first one changed 2.3 % of its
    /// padded box (bar 1 %) while the beach sand swallowed it; its silhouette was not measured, about 9 % of that box
    /// by its projected size, so roughly a quarter of it moved, at its edges.</summary>
    public const float MinShapeShare = 0.5f;

    /// <summary>Whether a two-tone see-through thing's shape reads: its dark rim band or its fill, each judged alone,
    /// mostly changed (<see cref="MinShapeShare"/>) between <paramref name="shown"/> and <paramref name="hidden"/>,
    /// counting only pixels that had not moved since <paramref name="before"/> (the scene's own motion). The parts are
    /// the pixels <paramref name="solid"/> (all drawn opaque) and <paramref name="fillSolid"/> (only the fill opaque)
    /// change from <paramref name="hidden"/>. One part is enough: the rim reads where the ground is bright, the fill
    /// where it is dark, and some ground between matches the fill. <paramref name="rim"/> and <paramref name="fill"/>
    /// are the shares that changed, 0 for a part with no pixels.</summary>
    public static bool ShapeReads(
        byte[] before,
        byte[] shown,
        byte[] hidden,
        byte[] solid,
        byte[] fillSolid,
        out float rim,
        out float fill
    )
    {
        rim = fill = 0f;
        if (
            before == null
            || shown == null
            || hidden == null
            || solid == null
            || fillSolid == null
            || before.Length != shown.Length
            || hidden.Length != shown.Length
            || solid.Length != shown.Length
            || fillSolid.Length != shown.Length
        )
            return false;
        int band = 0,
            inner = 0,
            bandRead = 0,
            innerRead = 0;
        for (int i = 0; i + 3 < shown.Length; i += 4)
        {
            if (!Moved(solid, hidden, i))
                continue;
            bool read = Moved(shown, hidden, i) && !Moved(before, shown, i);
            if (Moved(fillSolid, hidden, i))
            {
                inner++;
                innerRead += read ? 1 : 0;
            }
            else
            {
                band++;
                bandRead += read ? 1 : 0;
            }
        }
        rim = band > 0 ? (float)bandRead / band : 0f;
        fill = inner > 0 ? (float)innerRead / inner : 0f;
        return rim >= MinShapeShare || fill >= MinShapeShare;
    }

    /// <summary>The stow ghost must only darken what it covers, by the same share in every channel (#313): its
    /// silhouette is black, which the item mesh's vertex paint cannot tint, while a pale fill took that paint (the pink
    /// apple). Highest mean spread of the per-channel ratios shown/hidden; the black rim over the cream tile measured
    /// 0.074 in the eye, the pink fill 0.188.</summary>
    public const float MaxTintSpread = 0.12f;

    /// <summary>Highest luminance of the ghost's pixels as a share of what they cover: the rim over the tile measured
    /// 0.64, and anything near 1 or above is a pale layer that lightens.</summary>
    public const float MaxGhostDarken = 0.8f;

    /// <summary>Whether the stow ghost only darkens, untinted, the pixels <paramref name="solid"/> (the ghost drawn
    /// opaque) changes from <paramref name="hidden"/>. <paramref name="spread"/> is the mean, over those pixels, of the
    /// largest minus the smallest channel ratio shown/hidden (channels under 8 in <paramref name="hidden"/> are
    /// skipped); <paramref name="darken"/> is their mean luminance shown over hidden (Rec. 709 weights on the stored
    /// values). False for mismatched images or an empty silhouette.</summary>
    public static bool GhostTone(
        byte[] shown,
        byte[] hidden,
        byte[] solid,
        out float spread,
        out float darken
    )
    {
        spread = darken = 0f;
        if (
            shown == null
            || hidden == null
            || solid == null
            || hidden.Length != shown.Length
            || solid.Length != shown.Length
        )
            return false;
        int pixels = 0,
            measured = 0;
        float spreadSum = 0f,
            lumShown = 0f,
            lumHidden = 0f;
        for (int i = 0; i + 3 < shown.Length; i += 4)
        {
            if (!Moved(solid, hidden, i))
                continue;
            pixels++;
            lumShown += Luma(shown, i);
            lumHidden += Luma(hidden, i);
            float lo = float.MaxValue,
                hi = float.MinValue;
            for (int k = 0; k < 3; k++)
            {
                if (hidden[i + k] < 8)
                    continue;
                float ratio = (float)shown[i + k] / hidden[i + k];
                lo = Math.Min(lo, ratio);
                hi = Math.Max(hi, ratio);
            }
            if (hi >= lo)
            {
                spreadSum += hi - lo;
                measured++;
            }
        }
        if (pixels == 0)
            return false;
        spread = measured > 0 ? spreadSum / measured : 0f;
        // Over black nothing can darken: count it as no darkening.
        darken = lumHidden > 0f ? lumShown / lumHidden : 1f;
        return spread <= MaxTintSpread && darken <= MaxGhostDarken;
    }

    private static float Luma(byte[] rgba, int i) =>
        0.2126f * rgba[i] + 0.7152f * rgba[i + 1] + 0.0722f * rgba[i + 2];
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
