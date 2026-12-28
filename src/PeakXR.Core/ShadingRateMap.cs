using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The shading rate image: a sharp disc with coarser rings round it. Its radii are constant in the eye's tangent space,
/// so one image twice the eye's size, filled once, gives every gaze by the window it is read through.
/// </summary>
public static class ShadingRateMap
{
    /// <summary>Edge of the full-rate disc and of the 2x2 ring, in tangents from the centre.</summary>
    public static (float Fine, float Middle) Radii(float level)
    {
        float t = Math.Clamp(level, 0f, 1f);
        return (Tan(42f - 24f * t), Tan(58f - 30f * t));
    }

    /// <summary>Fills 2 <paramref name="w"/> by 2 <paramref name="h"/> tiles, row-major, with the disc centred on tile
    /// corner (w, h). <paramref name="perTangent"/> is the eye's tiles per tangent, <paramref name="rates"/> the GPU's
    /// own values.</summary>
    public static void Fill(
        byte[] into,
        int w,
        int h,
        Vector2 perTangent,
        float level,
        (byte Fine, byte Middle, byte Coarse) rates
    )
    {
        var (fine, middle) = Radii(level);
        for (int y = 0; y < 2 * h; y++)
        for (int x = 0; x < 2 * w; x++)
        {
            float d = (new Vector2(x + 0.5f - w, y + 0.5f - h) / perTangent).Length();
            into[y * 2 * w + x] =
                d <= fine ? rates.Fine
                : d <= middle ? rates.Middle
                : rates.Coarse;
        }
    }

    /// <summary>First column and row of the <paramref name="w"/> by <paramref name="h"/> window that puts the disc on
    /// tangent <paramref name="at"/>, for an eye whose view starts at <paramref name="left"/> and
    /// <paramref name="bottom"/>. Row 0 is the bottom of the view.</summary>
    public static (int X, int Y) Window(
        int w,
        int h,
        Vector2 perTangent,
        float left,
        float bottom,
        Vector2 at
    ) =>
        (
            w - (int)Math.Clamp(MathF.Round((at.X - left) * perTangent.X), 0f, w),
            h - (int)Math.Clamp(MathF.Round((at.Y - bottom) * perTangent.Y), 0f, h)
        );

    private static float Tan(float degrees) => MathF.Tan(degrees * MathF.PI / 180f);
}
