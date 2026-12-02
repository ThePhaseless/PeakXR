using System;

namespace PeakXR.Core;

/// <summary>
/// The belt slot drawn as the game's hotbar cell: its cream outline over its own dark backing (the cell's unreferenced
/// <c>Shadow</c> child, UI_InventoryItem/Shadow: black at 0.345, a rounded square 60 of the cell's 70 px, corner radius
/// 24.43). The outline alone at the old ring's resting opacity faded into the patterned sleeve and bright sand; the
/// stroke now reads against the darkened backing at least as well as the old white ring did against its dark band.
/// </summary>
public static class SlotCell
{
    /// <summary>The backing's opacity: a little over the game's 0.345, which leaves the stroke under the old ring's
    /// contrast on bright sand.</summary>
    public const float BackingAlpha = 0.5f;

    /// <summary>The outline's opacity at rest; a hand in the slot raises it to full.</summary>
    public const float RestAlpha = 0.75f;

    /// <summary>The backing's side as a share of the cell's (60 of 70 px).</summary>
    public const float BackingShare = 60f / 70f;

    /// <summary>The backing's corner radius as a share of its side (24.43 of 60 px).</summary>
    private const float CornerShare = 24.43f / 60f;

    /// <summary>Width of the backing's soft edge, as a share of its side.</summary>
    private const float Soft = 0.02f;

    /// <summary>Contrast of the outline stroke (luminance <paramref name="frame"/> at <paramref name="frameAlpha"/>)
    /// against the backing beside it (black at <paramref name="backingAlpha"/>), both over ground of luminance
    /// <paramref name="ground"/>. Blends in luminance, as the linear-space eye buffer does.</summary>
    public static float StrokeContrast(
        float frame,
        float frameAlpha,
        float backingAlpha,
        float ground
    )
    {
        float under = ground * (1f - backingAlpha);
        float stroke = frame * frameAlpha + under * (1f - frameAlpha);
        return Contrast.Ratio(stroke, under);
    }

    /// <summary>The ground the contrast checks hold on: bright beach sand and snow, where the pale cell faded.</summary>
    public const float BrightGround = 0.85f;

    /// <summary>The generated belt ring this cell replaced, at rest (its material alpha 0.3): its white stroke against its
    /// dark band, over ground of luminance <paramref name="ground"/>. The cell must read at least this well.</summary>
    public static float OldRingContrast(float ground)
    {
        SlotRing.Texel(SlotRing.RingRadius, out float rv, out float ra);
        SlotRing.Texel(SlotRing.OutlineRadius, out float bv, out float ba);
        ra *= 0.3f;
        ba *= 0.3f;
        float ring = Contrast.Luminance(new(rv, rv, rv)) * ra + ground * (1f - ra);
        float band = Contrast.Luminance(new(bv, bv, bv)) * ba + ground * (1f - ba);
        return Contrast.Ratio(ring, band);
    }

    /// <summary>The backing's alpha at (<paramref name="x"/>, <paramref name="y"/>), 0..1 across its own square: a
    /// rounded square with a soft edge.</summary>
    public static float BackingTexel(float x, float y)
    {
        const float inner = 0.5f - CornerShare;
        float qx = MathF.Max(MathF.Abs(x - 0.5f) - inner, 0f);
        float qy = MathF.Max(MathF.Abs(y - 0.5f) - inner, 0f);
        float d = MathF.Sqrt(qx * qx + qy * qy) - CornerShare;
        return Math.Clamp(0.5f - d / Soft, 0f, 1f);
    }
}
