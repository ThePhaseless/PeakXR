using System;

namespace PeakXR.Core;

/// <summary>
/// A round gauge for an item's remaining fuel or uses, the value the flat hotbar's fuel bar shows
/// (<c>InventoryItemUI.TrySetFuel</c>): a coloured arc clockwise from the top for what is left, a dim track for what is
/// spent, so an empty item still shows an empty ring, and a dark rim on both edges so it reads on snow, sky and a dark
/// sleeve alike. The ring is a fixed strip of <see cref="Segments"/> quads with two boundaries at the split; only the
/// split moves, so a redraw rewrites vertices and never reallocates.
/// </summary>
public static class UsesRing
{
    /// <summary>Quads round the ring, the split's zero-width quad not counted.</summary>
    public const int Segments = 48;

    /// <summary>Boundaries (inner and outer vertex pairs): one per segment edge, plus the split's twin.</summary>
    public const int Boundaries = Segments + 2;

    /// <summary>Inner radius as a share of the outer: a thick band, so tripling a thin ring's size is not just a
    /// longer sliver.</summary>
    public const float Inner = 0.6f;

    /// <summary>Each dark rim's share of the band's width, as the second-grip ring's rim is a stroke wide each side.</summary>
    public const float RimShare = 0.24f;

    /// <summary>Darkness of the rims (0 black).</summary>
    public const float Dark = 0.06f;

    /// <summary>Band width share over which each outer edge fades out: a soft outline at any distance.</summary>
    private const float EdgeFade = 0.07f;

    /// <summary>Band width share over which a rim blends into the band.</summary>
    private const float RimBlend = 0.06f;

    /// <summary>A shown value moves less than this: no redraw (a hundredth of a segment).</summary>
    public const float RedrawStep = 0.002f;

    /// <summary>At or above this, the held item counts as full.</summary>
    public const float FullAt = 0.999f;

    /// <summary>Grey <paramref name="value"/> and <paramref name="alpha"/> across the band, <paramref name="u"/> 0 at the
    /// inner edge and 1 at the outer. Vertex colour tints it: the band takes the colour, the rims stay dark.</summary>
    public static void Texel(float u, out float value, out float alpha)
    {
        u = Math.Clamp(u, 0f, 1f);
        alpha = Smooth(0f, EdgeFade, u) * Smooth(0f, EdgeFade, 1f - u);
        float band =
            Smooth(RimShare - RimBlend * 0.5f, RimShare + RimBlend * 0.5f, u)
            * Smooth(RimShare - RimBlend * 0.5f, RimShare + RimBlend * 0.5f, 1f - u);
        value = Dark + (1f - Dark) * band;
    }

    /// <summary>Segments for the filled arc: in proportion, but at least one each side, so the topology never
    /// changes (an empty or full side is a zero-length arc).</summary>
    public static int FillSegments(float fraction) =>
        Math.Clamp((int)MathF.Round(Math.Clamp(fraction, 0f, 1f) * Segments), 1, Segments - 1);

    /// <summary>Boundary <paramref name="i"/> (0 to <see cref="Boundaries"/> - 1) as a share of a turn clockwise from
    /// the top. Boundaries up to <see cref="FillSegments"/> span the arc, the rest the track; the two at the split meet.</summary>
    public static float Turn(int i, float fraction)
    {
        fraction = Math.Clamp(fraction, 0f, 1f);
        int k = FillSegments(fraction);
        if (i <= k)
            return fraction * i / k;
        return fraction + (1f - fraction) * (i - k - 1) / (Segments - k);
    }

    /// <summary>Boundary <paramref name="i"/> belongs to the filled arc.</summary>
    public static bool IsFill(int i, float fraction) => i <= FillSegments(fraction);

    /// <summary>The value to show, or -1 for no ring: as the hotbar bar, only an item with the entry that does not
    /// hide its fuel (<c>UIData.hideFuel</c>).</summary>
    public static float Shown(bool hasEntry, bool hideFuel, float value) =>
        hasEntry && !hideFuel ? Math.Clamp(value, 0f, 1f) : -1f;

    /// <summary>By the holding hand the ring shows only once something is spent: every item that carries the value
    /// starts full, and a full ring would sit in the busiest spot of the view (button labels, progress ring, second
    /// grip) telling nothing new; the belt still shows it, as the hotbar does.</summary>
    public static bool ShowHeld(float fraction) => fraction >= 0f && fraction < FullAt;

    /// <summary>The drawn ring is out of date: shown or hidden changed, the value moved visibly, or it just reached
    /// empty or full, which must read exactly.</summary>
    public static bool NeedsRedraw(float shown, float now) =>
        (shown < 0f) != (now < 0f)
        || MathF.Abs(now - shown) > RedrawStep
        || (MathF.Abs(now - shown) > 1e-6f && (now <= 0f || now >= 1f));

    private static float Smooth(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
