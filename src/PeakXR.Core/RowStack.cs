using System;

namespace PeakXR.Core;

/// <summary>
/// Rows of different heights under each other: where each one lies, which must be active around the view and how far
/// to scroll for a gamepad. Offsets run down from the top of the first row. A stop is a row with at least one
/// interactable control. A heading without a button, an info row, a locked or held row and the plain row of a failed
/// setting are none: uGUI navigation skips controls that are not interactable, so the next stop can lie many rows away
/// and has to be active before the selection can move there.
/// </summary>
public sealed class RowStack
{
    // A scroll that went through a layout can come back a rounding error short of the row it was set to.
    const float Slack = 0.5f;

    readonly float[] heights;
    readonly float[] offsets;
    readonly bool[] stops;
    int clean;

    public RowStack(int count)
    {
        heights = new float[count];
        offsets = new float[count + 1];
        stops = new bool[count];
    }

    public int Count => heights.Length;

    /// <summary>All rows together, without the <see cref="Tail"/>.</summary>
    public float Total => Offset(Count);

    public float Height(int row) => heights[row];

    /// <summary>The row's top; for <see cref="Count"/> the end of the last row.</summary>
    public float Offset(int row)
    {
        for (; clean < row; clean++)
            offsets[clean + 1] = offsets[clean] + heights[clean];
        return offsets[row];
    }

    public void SetHeight(int row, float height)
    {
        heights[row] = height;
        clean = Math.Min(clean, row);
    }

    /// <summary>May change at any time: a lock or a hold begins or ends while the row is on show.</summary>
    public void SetStop(int row, bool on) => stops[row] = on;

    /// <summary>The next stop after <paramref name="row"/>, down for a <paramref name="direction"/> of 1 and up for -1;
    /// -1 when there is none.</summary>
    public int NextStop(int row, int direction)
    {
        for (int i = row + direction; i >= 0 && i < Count; i += direction)
        {
            if (stops[i])
                return i;
        }
        return -1;
    }

    /// <summary>The row under this offset, the nearest one beyond the ends; -1 without rows.</summary>
    public int At(float offset)
    {
        int row = Count - 1;
        while (row > 0 && Offset(row) > offset + Slack)
            row--;
        return row;
    }

    /// <summary>The first and last row to keep active: one beyond the view on each side, and on to the next stop there.
    /// Without rows the last lies before the first.</summary>
    public (int First, int Last) Shown(float scroll, float view)
    {
        if (Count == 0)
            return (0, -1);
        int first = Math.Max(At(scroll) - 1, 0);
        int last = Math.Min(At(scroll + view) + 1, Count - 1);
        int above = stops[first] ? first : NextStop(first, -1);
        int below = stops[last] ? last : NextStop(last, 1);
        return (above < 0 ? first : above, below < 0 ? last : below);
    }

    /// <summary>The empty room under the last section that lets its heading reach the top of the view.</summary>
    public float Tail(float view, int lastHead) => MathF.Max(0f, view - (Total - Offset(lastHead)));

    /// <summary>The smallest scroll that shows the row and the next stop on each side, or only the row when the three do
    /// not fit. Give the list's <paramref name="tail"/>, or a list scrolled into it is pulled back.</summary>
    public float Follow(int row, float scroll, float view, float tail = 0f)
    {
        int above = NextStop(row, -1),
            below = NextStop(row, 1);
        float top = Offset(above < 0 ? row : above),
            bottom = Offset((below < 0 ? row : below) + 1);
        if (bottom - top > view)
        {
            top = Offset(row);
            bottom = Offset(row + 1);
        }
        return VRTabColumn.ClampScroll(
            MathF.Min(MathF.Max(scroll, bottom - view), top),
            Total + tail,
            view
        );
    }
}
