using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Where a radial-wheel slice is actually drawn. Every emote and backpack slice draws the same wedge sprite
/// (UI_Radial_Segment, 1024 px) stretched over its square rect, rotated about the wheel centre; the rect's
/// corners, the hole in the middle and the gaps between slices are transparent. Its raycast graphic is a
/// 3000 px invisible mask, so without this test a pointer anywhere in a 45-degree sector, far outside the
/// wheel, would pick the slice. Measured from the sprite's alpha (&gt; 0.5, where the game's UI shader draws it solid):
/// radius 0.221-0.455 of the width, 0.7-42.4 degrees counter-clockwise from the slice's up at its middle. Its sides are
/// straight and run beside the borders of its 45 degrees, so the gap to the next slice is as wide at the hole as at the
/// rim. A further ring's slices (#439) keep the wedge's height, corners and gap and are widened to close the ring
/// (<see cref="OnRing"/>).
/// </summary>
public static class WheelSegment
{
    private const float Radians = MathF.PI / 180f;

    public const float InnerFraction = 0.221f;
    public const float OuterFraction = 0.455f;
    public const float StartDegrees = 0.7f;
    public const float EndDegrees = 42.4f;

    /// <summary>How far the drawn sides run inside the borders of the slice's 45 degrees (its up, and 45 degrees
    /// counter-clockwise), as shares of the width: together the gap between two slices.</summary>
    public const float StartMargin = 0.0038f;
    public const float EndMargin = 0.0197f;

    /// <summary>A point in the middle of the drawn wedge.</summary>
    public const float MidDegrees = (StartDegrees + EndDegrees) * 0.5f;
    public const float MidFraction = (InnerFraction + OuterFraction) * 0.5f;

    /// <summary>How much farther out each further ring's slices sit, as a share of their width. The owner's choice
    /// (#439); a hovered slice, which the game grows to 1.1, clears the ring outside it.</summary>
    public const float RingStepFraction = 0.29f;

    /// <summary>The same step as hand travel, on a wheel whose inner ring is drawn out to
    /// <paramref name="outerRadius"/>.</summary>
    public static float RingStep(float outerRadius) =>
        outerRadius * (RingStepFraction / OuterFraction);

    /// <summary>Hand travel to the middle of a ring's slices, ring 0 the inner one.</summary>
    public static float Reach(float outerRadius, int ring) =>
        outerRadius * ((MidFraction + ring * RingStepFraction) / OuterFraction);

    /// <summary>Where a slice of <paramref name="ring"/> sits from its place in the inner ring, in the slice's own axes:
    /// straight out along the middle of its wedge.</summary>
    public static Vector2 RingOffset(int ring, float width)
    {
        const float Mid = MidDegrees * Radians;
        return new Vector2(-MathF.Sin(Mid), MathF.Cos(Mid)) * (ring * RingStepFraction * width);
    }

    /// <summary>
    /// Hand travel that starts a pick on a wheel whose drawn outer radius is <paramref name="outerRadius"/>:
    /// <paramref name="depth"/> 0 is the ring's inner edge, 1 its outer edge (clamped), so the hand never picks
    /// from the empty hole in the middle.
    /// </summary>
    public static float PickStart(float outerRadius, float depth)
    {
        float inner = outerRadius * (InnerFraction / OuterFraction);
        float t = MathF.Min(MathF.Max(depth, 0f), 1f);
        return inner + t * (outerRadius - inner);
    }

    // How much of the wedge beside each border keeps its shape on a further ring: its corner and soft edge.
    private const float SideDegrees = 12f;
    private const float SlotDegrees = 45f;

    /// <summary>
    /// Where a point of the wedge's art (<paramref name="fraction"/> of the width out, <paramref name="degrees"/> round
    /// from the slice's up) is drawn by a slice of <paramref name="ring"/>, from the slice's own centre in shares of its
    /// width. The art moves straight out by the ring's step; beside each border it keeps its distance to that border, so
    /// corners, soft edges and the gap stay the inner ring's, and the plain middle stretches to fill the rest.
    /// </summary>
    public static Vector2 OnRing(float fraction, float degrees, int ring)
    {
        float r = fraction + ring * RingStepFraction;
        float Beside(float fromBorder) =>
            MathF.Asin(fraction * MathF.Sin(fromBorder * Radians) / r) / Radians;
        float side = Beside(SideDegrees);
        float at =
            degrees <= SideDegrees ? Beside(degrees)
            : degrees >= SlotDegrees - SideDegrees ? SlotDegrees - Beside(SlotDegrees - degrees)
            : side
                + (degrees - SideDegrees)
                    / (SlotDegrees - 2f * SideDegrees)
                    * (SlotDegrees - 2f * side);
        return new Vector2(-MathF.Sin(at * Radians), MathF.Cos(at * Radians)) * r
            - RingOffset(ring, 1f);
    }

    /// <summary>True when (<paramref name="x"/>, <paramref name="y"/>), in the local space of a slice of
    /// <paramref name="ring"/> (origin at its rect's centre, y along its up), lies on the wedge drawn by a slice
    /// <paramref name="width"/> wide.</summary>
    public static bool Contains(float x, float y, float width, int ring = 0)
    {
        if (width <= 0f)
            return false;
        var fromCentre = new Vector2(x, y) / width + RingOffset(ring, 1f);
        float r = fromCentre.Length() - ring * RingStepFraction;
        if (r < InnerFraction || r > OuterFraction)
            return false;
        return -fromCentre.X >= StartMargin
            && (fromCentre.X + fromCentre.Y) * MathF.Sqrt(0.5f) >= EndMargin;
    }
}
