using System;

namespace PeakXR.Core;

/// <summary>Sizes of the section list: an entry's height, the "VR" heading's, the gap between entries and whether the
/// list scrolls.</summary>
public readonly record struct SectionSizes(float Entry, float Heading, float Gap, bool Scrolls);

/// <summary>
/// Sizes and placement rules of the settings window in units of its own page. In a headset the page is scaled so its
/// smallest text meets <see cref="ReadableText.MinDegrees"/> at the window's far corner; on the monitor it keeps scale 1.
/// </summary>
public static class SettingsWindowLayout
{
    /// <summary>The smallest text, the one <see cref="Scale"/> brings to the floor.</summary>
    public const float Small = 24f;
    public const float Label = 28f;

    /// <summary>A section's heading in the rows.</summary>
    public const float Heading = 40f;
    public const float PageHead = 26f;
    public const float Number = 26f;

    /// <summary>Free room along the inside of the section list and of the rows.</summary>
    public const float Edge = 30f;

    /// <summary>The row over the list with the search field and BACK.</summary>
    public const float Head = 64f;
    public const float Control = 48f;
    public const float BigStep = 44f;

    /// <summary>1.95 degrees at the far corner: the smallest thing a finger or the laser has to hit.</summary>
    public const float SmallStep = 36f;
    public const float StepGap = 5f;
    public const float TrackMin = 90f;

    /// <summary>The bar beside a label: over three big buttons, clearly the longest part of the control.</summary>
    public const float TrackWide = 150f;
    public const float NumberBox = 84f;
    public const float ScrollBar = 20f;
    public const float ScrollGap = 14f;
    public const float SideMax = 360f;
    public const float SideEntryMin = 36f;

    /// <summary>The largest section entry, its gap included.</summary>
    public const float SideEntryMax = 52f;
    public const float SideGap = 4f;
    public const float MinLabel = 200f;

    /// <summary>What a label keeps before the bar grows over <see cref="TrackMin"/>: the names take two lines, and no
    /// English word is longer.</summary>
    public const float RoomyLabel = 230f;

    /// <summary>Between a label and the control beside it.</summary>
    public const float LabelGap = 14f;

    /// <summary>The narrowest page the section list and the rows fit on.</summary>
    public const float MinPageWidth = 880f;

    /// <summary>The narrowest row: four step buttons, the shortest bar, the number box and the gaps between.</summary>
    public const float MinRows = 2f * (BigStep + SmallStep) + TrackMin + NumberBox + 5f * StepGap;

    // Of the canvas on each side of the window.
    const float Margin = 20f;

    // Beside the caption of a choice button, both sides together.
    const float ButtonPad = 16f;

    /// <summary>The window in canvas pixels. A menu sized by <c>UI.MenuWidth</c> gets the tallest shape
    /// <see cref="PanelMath.MenuHeightRatio"/> allows; the title's canvas has a fixed size, so its window takes the
    /// width instead.</summary>
    public static (float Width, float Height) Window(
        float canvasWidth,
        float canvasHeight,
        bool sizedByWidth
    )
    {
        float width = canvasWidth - 2f * Margin,
            height = canvasHeight - 2f * Margin;
        return (
            sizedByWidth ? MathF.Min(width, height / PanelMath.MenuHeightRatio) : width,
            height
        );
    }

    /// <summary>Canvas pixels per page unit for a window <paramref name="width"/> pixels wide whose far corner is
    /// <paramref name="far"/> metres from the eye. Capped so the page keeps <see cref="MinPageWidth"/>: a small
    /// <c>UI.MenuWidth</c> or a far <c>UI.MenuDistance</c> loses text size, not layout.</summary>
    public static float Scale(float width, float metersPerPixel, float far) =>
        MathF.Min(
            VRTabColumn.TextScale(Small, far, metersPerPixel),
            MathF.Max(1f, width / MinPageWidth)
        );

    /// <summary>The page's scale inside the game's own settings page on the monitor.</summary>
    public static float MonitorScale(float width) => MathF.Min(1f, width / MinPageWidth);

    /// <summary>The rows' width beside a section list this wide.</summary>
    public static float RowsWidth(float pageWidth, float side) =>
        pageWidth - side - 2f * Edge - ScrollGap - ScrollBar;

    /// <summary><c>UI.TextScale</c> as the rows can take it: a control always keeps <see cref="MinRows"/>.</summary>
    public static float RowsScale(float textScale, float rowsWidth) =>
        MathF.Max(1f, MathF.Min(ReadableText.Scale(textScale), rowsWidth / MinRows));

    /// <summary>Whether the control goes under the label, because beside it the label would get less than
    /// <see cref="MinLabel"/>. The width is in the rows' own units, after <see cref="RowsScale"/>.</summary>
    public static bool Stacked(float rowsWidth) => rowsWidth - LabelGap - MinRows < MinLabel;

    /// <summary>The width of a row's control: the whole row when stacked, else what the bar of
    /// <see cref="TrackWide"/> needs, less where the label would get under <see cref="RoomyLabel"/>.</summary>
    public static float ControlWidth(float rowsWidth) =>
        Stacked(rowsWidth)
            ? rowsWidth
            : Math.Clamp(
                rowsWidth - LabelGap - RoomyLabel,
                MinRows,
                MinRows - TrackMin + TrackWide
            );

    public static float LabelWidth(float rowsWidth) =>
        Stacked(rowsWidth) ? rowsWidth : rowsWidth - LabelGap - ControlWidth(rowsWidth);

    /// <summary>Whether a choice is shown as buttons side by side: two or three, each with its caption on one line.
    /// <paramref name="widest"/> is the widest caption alone, <paramref name="room"/> the control's width.</summary>
    public static bool AsButtons(int count, float widest, float room) =>
        count is 2 or 3 && widest + ButtonPad <= (room - (count - 1) * StepGap) / count;

    /// <summary>The section list for a page this tall. The entries share the room; when they do not fit at the smallest
    /// size, the list scrolls and the view ends in the middle of an entry, which shows there is more.</summary>
    /// <param name="count">Entries, without the "VR" heading.</param>
    /// <param name="pageHeight">The whole page, edges included.</param>
    /// <param name="lineHeight">The tallest name at <see cref="Small"/> in the font on show. One unit is added
    /// everywhere, because TextMeshPro draws nothing when a first line misses its box.</param>
    /// <param name="heading">Whether the "VR" heading stands between the entries.</param>
    public static SectionSizes Sections(int count, float pageHeight, float lineHeight, bool heading)
    {
        float line = lineHeight + 1f,
            head = heading ? line : 0f,
            left = MathF.Max(0f, pageHeight - 2f * Edge - head),
            min = MathF.Max(SideEntryMin, line),
            share = MathF.Min(SideEntryMax, left / Math.Max(count, 1));
        if (share >= min)
        {
            float gap = MathF.Min(SideGap, share - min);
            return new(share - gap, head, gap, false);
        }
        // Under one and a half entries of room the smallest entry is all that is left.
        float inView = MathF.Floor(left / min - 0.5f) + 0.5f;
        return new(inView >= 1f ? left / inView : min, head, 0f, true);
    }
}
