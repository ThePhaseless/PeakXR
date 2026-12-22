using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The belt slot drawn as the game's hotbar cell, from math rather than copies of its sprites: copied unsliced and
/// magnified onto the belt, the blurred outline sprite came out twice too thick and soft, and the selected fill's
/// 4x4 placeholder became a hard square. The shapes are measured from level3's <c>UI_InventoryItem</c> (70 units)
/// and its <c>UI_Blur_Outlne</c> sprite (9-sliced, 7.91 sprite px per unit): the stroke is the band between the
/// sprite's half-max contours, the fill is the <c>Fill</c> ProceduralImage. The dark backing keeps the cell's
/// <c>Shadow</c> colour (black at 0.345, raised to <see cref="BackingAlpha"/>) but spans to the stroke's outer edge,
/// because the game's Shadow reaches under the stroke only through its 28.7-unit falloff; the stroke must read
/// against it at least as well as the old white ring did against its dark band.
/// </summary>
public static class SlotCell
{
    /// <summary>The backing's opacity: a little over the game's 0.345, which leaves the stroke under the old ring's
    /// contrast on bright sand.</summary>
    public const float BackingAlpha = 0.5f;

    /// <summary>The outline's opacity at rest; a hand in the slot raises it to full.</summary>
    public const float RestAlpha = 0.75f;

    /// <summary>The belt cell's side (and its backing and frame) as a fraction of the slot's catch diameter: smaller
    /// than the catch area, so neighbours keep a clear gap between them.</summary>
    public const float RingSize = 0.65f;

    /// <summary>A uses ring's outer diameter as a fraction of the catch diameter. It stops short of the catch circle,
    /// so neighbours one catch diameter apart keep a gap even with one of them hovered (<see cref="HoverScale"/>).</summary>
    public const float UsesSize = 0.9f;

    /// <summary>A hovered slot's drawn scale.</summary>
    public const float HoverScale = 1.15f;

    /// <summary>The game's selected hotbar cell grows 1.2x (InventoryItemUI.SetSelected, InventoryItemUI.cs:255).</summary>
    public const float SelectedScale = 1.2f;

    /// <summary>A slot's drawn scale: the larger of hover and selection, never their product, and no selection growth
    /// for a slot with a uses ring (its ring frames it, its disc must stay inside the hole), so neighbours keep a gap.</summary>
    public static float Grow(bool hovered, bool selected, bool ringed) =>
        MathF.Max(hovered ? HoverScale : 1f, selected && !ringed ? SelectedScale : 1f);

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

    /// <summary>The grey of a cell a hand is about to act on: this share of the fill colour's sRGB channels, drawn opaque.
    /// Darker than the owner's drawing (#445), whose grey falls under <see cref="Contrast.MinPart"/> against the
    /// see-through white tile; at 0.46 this one still did on the beach at dusk (vr.601: 2.94:1).</summary>
    public const float GreyShade = 0.44f;

    /// <summary>Contrast of a white cell (the fill colour <paramref name="fill"/>, sRGB, at <see cref="RestAlpha"/> over the
    /// backing, over ground of luminance <paramref name="ground"/>) against the opaque grey one. Takes the colour, not
    /// its luminance, because the shade scales sRGB channels.</summary>
    public static float FillContrast(Vector3 fill, float ground)
    {
        float under = ground * (1f - BackingAlpha);
        float white = Contrast.Luminance(fill) * RestAlpha + under * (1f - RestAlpha);
        return Contrast.Ratio(white, Contrast.Luminance(fill * GreyShade));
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

    // UI_InventoryItem's side, in canvas units (level3).
    private const float Cell = 70f;

    // One UI_Blur_Outlne px in canvas units: 9-sliced, canvas ppu 100, pixelsPerUnitMultiplier 7.91.
    private const float SpritePx = 1f / 7.91f;

    /// <summary>The stroke's centre line inset, as a share of the cell: UI_Blur_Outlne's half-max band lies 11..29 px
    /// from its edge.</summary>
    public const float StrokeInset = 20f * SpritePx / Cell;

    /// <summary>Half the stroke's width (9 of UI_Blur_Outlne's px), as a share of the cell.</summary>
    public const float StrokeHalf = 9f * SpritePx / Cell;

    /// <summary>The stroke's centre-line corner radius (86 px), fitted on UI_Blur_Outlne's diagonals.</summary>
    public const float StrokeRadius = 86f * SpritePx / Cell;

    /// <summary>The selected fill's inset: UI_InventoryItem/Fill, a ProceduralImage 64 of the cell's 70 units.</summary>
    public const float FillInset = 3f / Cell;

    /// <summary>The selected fill's corner radius: the Fill's UniformModifier, 11.4 units.</summary>
    public const float FillRadius = 11.4f / Cell;

    /// <summary>Exact signed distance from (<paramref name="x"/>, <paramref name="y"/>), 0..1 across the cell, to a
    /// rounded square inset <paramref name="inset"/> with corner <paramref name="radius"/>; negative inside.</summary>
    public static float RoundedSquare(float x, float y, float inset, float radius)
    {
        float h = 0.5f - inset - radius;
        float qx = MathF.Abs(x - 0.5f) - h;
        float qy = MathF.Abs(y - 0.5f) - h;
        float ox = MathF.Max(qx, 0f);
        float oy = MathF.Max(qy, 0f);
        return MathF.Sqrt(ox * ox + oy * oy) + MathF.Min(MathF.Max(qx, qy), 0f) - radius;
    }

    /// <summary>Coverage of a shape at signed <paramref name="distance"/>: an anti-aliased edge one
    /// <paramref name="texel"/> wide, so it stays crisp at any texture size.</summary>
    public static float Edge(float distance, float texel) =>
        Math.Clamp(0.5f - distance / texel, 0f, 1f);

    /// <summary>The outline's alpha at (<paramref name="x"/>, <paramref name="y"/>): the stroke band.</summary>
    public static float FrameTexel(float x, float y, float texel) =>
        Edge(MathF.Abs(RoundedSquare(x, y, StrokeInset, StrokeRadius)) - StrokeHalf, texel);

    /// <summary>The selected cell's alpha: the game's Fill united with the stroke, both in the fill colour, as the
    /// selected hotbar cell reads.</summary>
    public static float FillTexel(float x, float y, float texel) =>
        MathF.Max(Edge(RoundedSquare(x, y, FillInset, FillRadius), texel), FrameTexel(x, y, texel));

    /// <summary>The backing's alpha: a rounded square out to the stroke's outer contour, so the whole stroke sits on
    /// it.</summary>
    public static float BackingTexel(float x, float y, float texel) =>
        Edge(RoundedSquare(x, y, StrokeInset - StrokeHalf, StrokeRadius + StrokeHalf), texel);

    /// <summary>The farthest any layer reaches from the cell's centre, as a share of its side: the backing's corner arc
    /// (the outermost contour of all three) plus half its anti-aliased edge of <paramref name="texel"/>.</summary>
    public static float Reach(float texel)
    {
        float inset = StrokeInset - StrokeHalf;
        float radius = StrokeRadius + StrokeHalf;
        return (0.5f - inset - radius) * MathF.Sqrt(2f) + radius + texel * 0.5f;
    }

    /// <summary>The largest cell side whose every layer stays within <paramref name="radius"/> of its centre, as inside
    /// a uses ring's hole, so no corner crosses the band.</summary>
    public static float FitSide(float radius, float texel) => radius / Reach(texel);

    /// <summary>A ring cell's backing and selected tile: a disc filling the texture, inset one <paramref name="texel"/>
    /// so its anti-aliased edge stays on it. Round, so it fits a uses ring's hole and still spans the icon.</summary>
    public static float DiscTexel(float x, float y, float texel) =>
        Edge(RoundedSquare(x, y, texel, 0.5f - texel), texel);

    /// <summary>A ring cell's edge: a stroke <paramref name="half"/> wide each side of its centre line, its outer edge on
    /// the disc's, as the frame's outer edge lies on the backing's.</summary>
    public static float DiscEdgeTexel(float x, float y, float texel, float half) =>
        Edge(MathF.Abs(RoundedSquare(x, y, texel + half, 0.5f - texel - half)) - half, texel);

    /// <summary>The farthest the disc layers reach from the centre, as a share of their side.</summary>
    public static float DiscReach(float texel) => 0.5f - texel * 0.5f;

    /// <summary>The largest disc side that stays within <paramref name="radius"/> of its centre.</summary>
    public static float FitDiscSide(float radius, float texel) => radius / DiscReach(texel);
}
