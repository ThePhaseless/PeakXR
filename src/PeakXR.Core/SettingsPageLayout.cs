using System;

namespace PeakXR.Core;

/// <summary>How the game's tab names share the top row with the SETTINGS title: <see cref="Padding"/> is the total
/// per tab, both sides together, <see cref="Title"/> whether the title still has room, and <see cref="TabSize"/> the
/// names' font size.</summary>
public readonly record struct TopRow(float Padding, bool Title, float TabSize);

/// <summary>
/// Sizes and placement rules of the settings page in a headset, in the page's own units. The page covers the game's
/// settings window and is scaled so its smallest text meets <see cref="ReadableText.MinDegrees"/> at the window's far
/// corner; these rules then make the top row, chips, rows and description strip fit what is left. The maths is here
/// because text that misses its box by a fraction disappears instead of being cut.
/// </summary>
public static class SettingsPageLayout
{
    /// <summary>Height of the top row and of the chip row.</summary>
    public const float Bar = 40f;

    /// <summary>Space between the page's parts.</summary>
    public const float Gap = 6f;

    /// <summary>Space between the game's tabs.</summary>
    public const float TabGap = 4f;

    /// <summary>The smallest font size on the page, the one <see cref="PageScale"/> brings to the floor.</summary>
    public const float Small = 24f;

    public const float RowMin = 51f;
    public const float RowMax = 90f;

    /// <summary>The game's own row label size, and the size labels are measured at.</summary>
    public const float LabelMax = 34f;

    /// <summary>The narrowest page the column, chips and top row fit on.</summary>
    public const float MinPageWidth = 880f;

    /// <summary>Width at <see cref="Small"/> of the longest text on the strip: the apply note of
    /// <c>UI.TitleOnBeach</c> and its description. A 110-character description alone is about 1170.</summary>
    public const float LongestText = 1400f;

    /// <summary>Rows the page shows without scrolling at <c>UI.TextScale</c> 1.</summary>
    public const int PageRows = 7;

    // A text whose box is short by a rounding error wraps, or draws nothing at all: nothing uses the last half unit.
    const float Spare = 0.5f;

    // The game's font at 34 points: ascent 39.44, descent 9.79, line height 40. TMP needs the whole first line and one
    // line height per further line, and draws nothing at all when the first line does not fit.
    const float FirstLine = 49.24f / 34f;
    const float NextLine = 40f / 34f;

    // Under this a tab name is cut rather than shrunk further: the game's own smallest tab text.
    const float MinTabSize = 12f;

    /// <summary>Height TextMeshPro needs for this many lines of the game's font.</summary>
    public static float TextHeight(int lines, float size) =>
        (FirstLine + NextLine * (lines - 1)) * size;

    /// <summary>The page's scale for a window <paramref name="width"/> canvas pixels wide whose far corner is
    /// <paramref name="far"/> metres from the eye. Capped so the page keeps <see cref="MinPageWidth"/>: a small
    /// <c>UI.MenuWidth</c> or a far <c>UI.MenuDistance</c> loses text size, not layout.</summary>
    public static float PageScale(float width, float metersPerPixel, float far) =>
        MathF.Min(
            VRTabColumn.TextScale(Small, far, metersPerPixel),
            MathF.Max(1f, width / MinPageWidth)
        );

    /// <summary>The rows' room under the top row and the chips and over the strip.</summary>
    public static float RowsView(float height, float strip) =>
        height - 2f * (Bar + Gap) - strip - Gap;

    /// <summary>One row's height when <paramref name="rows"/> share the view. <paramref name="minRow"/> is what a
    /// label wrapped at <see cref="Small"/> needs, <see cref="RowMin"/> for one line; it may be over
    /// <see cref="RowMax"/>.</summary>
    public static float RowHeight(float view, float rows, float minRow) =>
        MathF.Max(MathF.Max(minRow, RowMin), MathF.Min(view / MathF.Max(rows, 1f), RowMax));

    /// <summary>The label size for a one-line label. <paramref name="widest"/> and <paramref name="tallest"/> are
    /// measured at <see cref="LabelMax"/>, so a language with a taller font gets the size its line fits at.</summary>
    public static float LabelSize(float widest, float tallest, float room, float row) =>
        Math.Clamp(
            LabelMax
                * MathF.Min(
                    (room - Spare) / MathF.Max(widest, 1f),
                    (row - Spare) / MathF.Max(tallest, 1f)
                ),
            Small,
            LabelMax
        );

    /// <summary>Share (0 to 1) of a label's own top and bottom margins that the row has room for.</summary>
    public static float MarginShare(float row, float text, float margins) =>
        margins > 0f ? Math.Clamp((row - text - Spare) / margins, 0f, 1f) : 0f;

    /// <summary>Lines the description strip reserves on a page this wide, with a tenth more than
    /// <see cref="LongestText"/> for word wrap and 32 for the strip's side margins.</summary>
    public static int StripLines(float width) =>
        Math.Clamp((int)MathF.Ceiling(LongestText * 1.1f / MathF.Max(width - 32f, 1f)), 2, 4);

    public static float StripHeight(int lines) => MathF.Ceiling(TextHeight(lines, Small) + Spare);

    /// <summary>Margin on each side of a chip's name when <paramref name="count"/> chips share
    /// <paramref name="room"/>.</summary>
    public static float ChipPadding(float texts, int count, float room) =>
        Math.Clamp((room - texts - Gap * (count - 1)) / (2f * MathF.Max(count, 1)), 4f, 16f);

    /// <summary>Room at BACK's right for its 1.1 hover growth: outside the window it would move the menu.</summary>
    public static float BackInset(float width) => MathF.Max(Gap, 0.05f * width + 1f);

    /// <summary>Fits <paramref name="tabs"/> names, <paramref name="texts"/> wide together at <see cref="Small"/>, and
    /// the SETTINGS title into <paramref name="room"/>. Tab names matter most: padding goes first, then the title, and
    /// only then the names' size.</summary>
    public static TopRow FitTop(float texts, int tabs, float title, float room)
    {
        const float wide = 10f;
        const float narrow = 6f;
        float names = room - TabGap * (tabs - 1);
        if (texts + wide * tabs + title <= names)
            return new TopRow(wide, true, Small);
        if (texts + narrow * tabs + title <= names)
            return new TopRow(narrow, true, Small);
        if (texts + wide * tabs <= names)
            return new TopRow(wide, false, Small);
        float size = Small * (names - narrow * tabs) / MathF.Max(texts, 1f);
        return new TopRow(narrow, false, Math.Clamp(size, MinTabSize, Small));
    }
}
