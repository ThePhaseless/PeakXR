using System;

namespace PeakXR.Core;

/// <summary>
/// Layout maths for the VR tab in a headset: one full-width page scaled so its smallest text stays readable at the
/// distance the menu stands, and scrolled vertically. Sizes are in the settings window's local units, converted with
/// its metres per unit.
/// </summary>
public static class VRTabColumn
{
    /// <summary>Scale for a panel whose smallest text is <paramref name="fontUnits"/> tall, so it meets
    /// <see cref="ReadableText.MinDegrees"/> at <paramref name="distance"/>; never below 1, at most 4.</summary>
    public static float TextScale(float fontUnits, float distance, float metersPerUnit) =>
        ReadableText.Grow(fontUnits * metersPerUnit, distance, 4f);

    /// <summary>Distance from the eye to the corner of a panel <paramref name="width"/> by <paramref name="height"/>
    /// metres centred <paramref name="distance"/> ahead: the farthest text on it, so a panel scaled for this distance
    /// meets the floor all over (VR run 56: the far end of a tall rail read 1.09 deg).</summary>
    public static float FarDistance(float distance, float width, float height) =>
        MathF.Sqrt(distance * distance + 0.25f * (width * width + height * height));

    /// <summary>A scroll offset (down from the top of the rows) kept between the first and the last row.</summary>
    public static float ClampScroll(float offset, float content, float viewport) =>
        Math.Clamp(offset, 0f, MathF.Max(0f, content - viewport));

    /// <summary>A row spanning <paramref name="top"/>..<paramref name="bottom"/> (down from the top of the rows) lies
    /// wholly inside the viewport at <paramref name="scroll"/>.</summary>
    public static bool Shows(float top, float bottom, float scroll, float viewport) =>
        top >= scroll - 0.5f && bottom <= scroll + viewport + 0.5f;
}
