using System;
using System.Globalization;

namespace PeakXR.Core;

/// <summary>
/// The shared minimum size for world-space text. What decides readability in a headset is the angle a glyph
/// spans, not its size in metres, so a label far away must be bigger than one at the hand. Text drawn for a
/// monitor (title-stage timer, speech bubbles, kiosk passes, loading text) grows until its em height meets
/// <see cref="MinDegrees"/> at the distance it is seen from, and never shrinks.
/// </summary>
public static class ReadableText
{
    /// <summary>Smallest em height (TMP font size) in degrees: about 0.65 degrees of x-height, the usual
    /// legibility floor for headset text.</summary>
    public const float MinDegrees = 1.3f;

    /// <summary>Em height in degrees of the game's interact prompt text in VR (OPEN, the campfire's friends-missing
    /// line), the size the target name already has. PEAK's prompt font is all lowercase, so at
    /// <see cref="MinDegrees"/> its x-height is only about 0.6 degrees: legible, not readable at a glance.</summary>
    public const float PromptDegrees = 2f;

    /// <summary>Smallest em height in degrees of a game menu's regular text (settings rows, buttons), the low end of
    /// published VR reading sizes: in distance-independent mm (1 dmm = 1 mm at 1 m, 17.5 dmm a degree) Google's
    /// Daydream guidelines size titles at 32 dmm and Dingler et al. 2018 found 41 +- 14 dmm preferred, both as cited
    /// by Kojic et al., QoMEX 2020 (arXiv:2004.01545), whose readers chose body text a little under Google's; Microsoft's HoloLens study puts comfortable reading at 0.6-0.75 degrees on a much sharper
    /// display (learn.microsoft.com/windows/mixed-reality/design/typography). The boarding card in the hand is held to
    /// it.</summary>
    public const float MinMenuDegrees = 1f;

    /// <summary>Largest <c>UI.TextScale</c>.</summary>
    public const float MaxTextScale = 2f;

    /// <summary><c>UI.TextScale</c> as applied: 1 to <see cref="MaxTextScale"/>. It only ever grows text on top of
    /// the floor, so anything under 1 (or NaN from a hand-edited config) is 1.</summary>
    public static float Scale(float textScale) =>
        float.IsNaN(textScale) ? 1f : Math.Clamp(textScale, 1f, MaxTextScale);

    /// <summary>A text size (degrees, or degrees per pixel) raised to <paramref name="floor"/>, then grown by the
    /// player's <paramref name="textScale"/>: never below the floor, linear above it.</summary>
    public static float Scaled(float size, float floor, float textScale) =>
        MathF.Max(size, floor) * Scale(textScale);

    /// <summary>Smallest whole font size, in pixels of <paramref name="degreesPerPixel"/>, that meets
    /// <see cref="MinDegrees"/>.</summary>
    public static int MinPixels(float degreesPerPixel) => Pixels(MinDegrees, degreesPerPixel);

    /// <summary>Smallest whole font size, in pixels of <paramref name="degreesPerPixel"/>, whose em spans
    /// <paramref name="degrees"/>.</summary>
    public static int Pixels(float degrees, float degreesPerPixel) =>
        (int)MathF.Ceiling(degrees / MathF.Max(degreesPerPixel, 1e-4f) - 1e-4f);

    /// <summary>Rich text whose percent size tags (<c>&lt;size=72%&gt;</c>) are raised until their text meets
    /// <see cref="MinDegrees"/> in a label whose full size spans <paramref name="emDegrees"/>. The same instance when
    /// nothing is too small; only whole percents are read.</summary>
    public static string LiftSmall(string text, float emDegrees)
    {
        const string tag = "<size=";
        int least = Pixels(MinDegrees, emDegrees * 0.01f);
        int at = 0;
        while ((at = text.IndexOf(tag, at, StringComparison.Ordinal)) >= 0)
        {
            at += tag.Length;
            int end = text.IndexOf("%>", at, StringComparison.Ordinal);
            if (end < 0)
                break;
            if (
                int.TryParse(
                    text.AsSpan(at, end - at),
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out int percent
                )
                && percent < least
            )
                text = text[..at] + least.ToString(CultureInfo.InvariantCulture) + text[end..];
        }
        return text;
    }

    /// <summary>Angle in degrees that <paramref name="height"/> metres spans at <paramref name="distance"/>;
    /// 180 when the eye is on it.</summary>
    public static float Degrees(float height, float distance) =>
        distance > 1e-4f ? 2f * MathF.Atan(height * 0.5f / distance) * UnityQuat.Rad2Deg : 180f;

    /// <summary>Scale (1 to <paramref name="maxScale"/>) that brings text <paramref name="height"/> metres tall
    /// at <paramref name="distance"/> up to <see cref="MinDegrees"/>. 1 for empty or degenerate input.</summary>
    public static float Grow(float height, float distance, float maxScale)
    {
        if (height <= 1e-6f || distance <= 1e-4f)
            return 1f;
        float needed = 2f * distance * MathF.Tan(MinDegrees * 0.5f * UnityQuat.Deg2Rad);
        return Math.Clamp(needed / height, 1f, MathF.Max(1f, maxScale));
    }

    /// <summary>Font size, in canvas pixels of <paramref name="metersPerPixel"/>, whose em spans
    /// <see cref="MinDegrees"/> at <paramref name="distance"/> metres; 0 for a degenerate scale. A menu a wall pulls in
    /// shrinks with its distance, so it needs the same pixels.</summary>
    public static float FloorPixels(float distance, float metersPerPixel) =>
        metersPerPixel > 1e-9f
            ? 2f * distance * MathF.Tan(MinDegrees * 0.5f * UnityQuat.Deg2Rad) / metersPerPixel
            : 0f;

    /// <summary>Size of an auto-sized text raised from its <paramref name="own"/> toward <paramref name="target"/> as
    /// far as its box holds one line (<paramref name="lineHeight"/> in em); never below its own.</summary>
    public static float FitLine(float own, float target, float boxHeight, float lineHeight) =>
        MathF.Max(own, MathF.Min(target, boxHeight / lineHeight));

    /// <summary>What each of two opposite margins gives up so the <paramref name="room"/> between them becomes
    /// <paramref name="needed"/>; 0 when it already is that much.</summary>
    public static float MarginCut(float room, float needed) =>
        MathF.Max(0f, (needed - room) * 0.5f);

    /// <summary>Median of the first <paramref name="count"/> values, the body text size of a group so one
    /// footnote or heading does not decide it. Sorts that part of the array in place; 0 when empty.</summary>
    public static float Median(float[] values, int count)
    {
        if (values == null || count <= 0)
            return 0f;
        count = Math.Min(count, values.Length);
        Array.Sort(values, 0, count);
        int mid = count / 2;
        return count % 2 == 1 ? values[mid] : (values[mid - 1] + values[mid]) * 0.5f;
    }
}
