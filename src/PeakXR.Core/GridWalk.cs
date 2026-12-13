using System;
using System.Collections.Generic;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// A walking route on level ground round what stands in the way, for the two-client test's walk to the kiosk (#96): the
/// airport's chess set lies across the straight line, and a walk that only turned off what it had just hit went in
/// between the pieces and stayed there.
/// </summary>
public static class GridWalk
{
    static readonly (int X, int Y)[] Steps =
    {
        (1, 0),
        (-1, 0),
        (0, 1),
        (0, -1),
        (1, 1),
        (1, -1),
        (-1, 1),
        (-1, -1),
    };

    /// <summary>
    /// The corners of the shortest way from <paramref name="from"/> to within <paramref name="stop"/> of
    /// <paramref name="to"/> over <paramref name="cell"/> m squares (A*), each leg free all along it; null when there is
    /// none within <paramref name="maxCells"/> squares. <paramref name="free"/> says whether a body can stand at a point.
    /// The start counts as free: a body already pressed on something must still get off it.
    /// </summary>
    public static IReadOnlyList<Vector2> Route(
        Vector2 from,
        Vector2 to,
        float stop,
        float cell,
        int maxCells,
        Func<Vector2, bool> free
    )
    {
        // The nearest square's middle can lie half a diagonal off the goal.
        stop = MathF.Max(stop, cell * 0.71f);
        var known = new Dictionary<(int, int), bool>();
        var cost = new Dictionary<(int, int), float> { [(0, 0)] = 0f };
        var came = new Dictionary<(int, int), (int, int)>();
        var done = new HashSet<(int, int)>();
        var open = new SortedSet<(float F, int X, int Y)> { (0f, 0, 0) };
        Vector2 At((int X, int Y) c) => from + new Vector2(c.X, c.Y) * cell;
        bool Free((int X, int Y) c)
        {
            if (c == (0, 0))
                return true;
            if (!known.TryGetValue(c, out bool ok))
                known[c] = ok = free(At(c));
            return ok;
        }
        while (open.Count > 0 && done.Count < maxCells)
        {
            var min = open.Min;
            open.Remove(min);
            var at = (min.X, min.Y);
            if (!done.Add(at))
                continue;
            if (Vector2.Distance(At(at), to) <= stop)
                return Corners(from, at, came, At, free, cell);
            foreach (var (dx, dy) in Steps)
            {
                var next = (at.X + dx, at.Y + dy);
                // No corner cut: a body is as wide on the diagonal.
                if (
                    done.Contains(next)
                    || !Free(next)
                    || (dx != 0 && dy != 0 && !(Free((at.X + dx, at.Y)) && Free((at.X, at.Y + dy))))
                )
                    continue;
                float g = cost[at] + cell * MathF.Sqrt(dx * dx + dy * dy);
                if (cost.TryGetValue(next, out float old) && old <= g)
                    continue;
                cost[next] = g;
                came[next] = at;
                open.Add((g + Vector2.Distance(At(next), to), next.Item1, next.Item2));
            }
        }
        return null;
    }

    /// <summary>
    /// Whether a route from <paramref name="from"/> may pass <paramref name="at"/> with something in the way at
    /// <paramref name="other"/>: <paramref name="room"/> m off it. A walker already nearer than that only has to leave it,
    /// so every metre it goes must put most of a metre between the two.
    /// </summary>
    public static bool Passes(Vector2 at, Vector2 from, Vector2 other, float room) =>
        Vector2.Distance(at, other)
        >= MathF.Min(room, Vector2.Distance(from, other) + 0.7f * Vector2.Distance(at, from));

    static IReadOnlyList<Vector2> Corners(
        Vector2 from,
        (int, int) end,
        Dictionary<(int, int), (int, int)> came,
        Func<(int, int), Vector2> at,
        Func<Vector2, bool> free,
        float cell
    )
    {
        var path = new List<Vector2> { at(end) };
        for (var c = end; came.TryGetValue(c, out var before); c = before)
            path.Add(at(before));
        path.Reverse();
        var corners = new List<Vector2>();
        var leg = from;
        for (int i = 1; i < path.Count; i++)
        {
            // The last point still in a straight free line from the leg's start ends the leg.
            if (i + 1 < path.Count && ClearLine(leg, path[i + 1], free, cell))
                continue;
            corners.Add(path[i]);
            leg = path[i];
        }
        if (corners.Count == 0)
            corners.Add(path[path.Count - 1]);
        return corners;
    }

    static bool ClearLine(Vector2 a, Vector2 b, Func<Vector2, bool> free, float cell)
    {
        int n = (int)MathF.Ceiling(Vector2.Distance(a, b) / (cell * 0.25f));
        // From the first sample past the start: the start itself counts as free.
        for (int i = 1; i <= n; i++)
        {
            if (!free(Vector2.Lerp(a, b, i / (float)n)))
                return false;
        }
        return true;
    }
}
