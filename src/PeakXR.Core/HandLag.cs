using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// How far a drawn hand trails a controller moving on a steady circle (#307). It compares phase, not distance: the
/// phase difference over the angular speed is exact up to half a period and ignores radial and out-of-plane error,
/// while projecting the gap onto the velocity reads <c>sin(omega*L)/omega</c> and tops out at <c>1/omega</c>.
/// </summary>
public static class HandLag
{
    const double TwoPi = 2 * Math.PI;

    /// <summary>The point on the circle at <paramref name="seconds"/>, starting on <paramref name="right"/> and turning
    /// toward <paramref name="up"/>. The angle is reduced in double so a long-running clock keeps float precision.</summary>
    public static Vector3 OnCircle(
        Vector3 centre,
        Vector3 right,
        Vector3 up,
        float radius,
        float omega,
        double seconds
    )
    {
        float theta = (float)(omega * seconds % TwoPi);
        return centre + radius * (MathF.Cos(theta) * right + MathF.Sin(theta) * up);
    }

    /// <summary>
    /// Nearest-rank p50/p95 lag (ms) of <paramref name="drawn"/> behind <paramref name="late"/>, both in tracking
    /// space with row i of each from the same frame. Each phase is taken about its own mean, which removes the target's
    /// fixed offset; <paramref name="count"/> must cover whole revolutions so the mean lands on the circle's centre.
    /// Positive means the target is behind; valid for lags under half a period. NaN when there are no rows or the
    /// target does not follow the circle (its in-plane radius is under half the late one).
    /// </summary>
    public static (float P50, float P95) Measure(
        Vector3[] drawn,
        Vector3[] late,
        int count,
        Vector3 right,
        Vector3 up,
        float omega,
        float[] scratch
    )
    {
        if (count == 0)
            return (float.NaN, float.NaN);
        var md = Mean(drawn, count);
        var ml = Mean(late, count);
        if (MeanRadius(drawn, md, count, right, up) < 0.5f * MeanRadius(late, ml, count, right, up))
            return (float.NaN, float.NaN);
        for (int i = 0; i < count; i++)
        {
            float d = Phase(late[i] - ml, right, up) - Phase(drawn[i] - md, right, up);
            if (d > MathF.PI)
                d -= 2f * MathF.PI;
            else if (d <= -MathF.PI)
                d += 2f * MathF.PI;
            scratch[i] = d / omega * 1000f;
        }
        Array.Sort(scratch, 0, count);
        return (Rank(scratch, count, 0.5f), Rank(scratch, count, 0.95f));
    }

    static float Phase(Vector3 v, Vector3 right, Vector3 up) =>
        MathF.Atan2(Vector3.Dot(v, up), Vector3.Dot(v, right));

    static Vector3 Mean(Vector3[] points, int count)
    {
        var sum = Vector3.Zero;
        for (int i = 0; i < count; i++)
            sum += points[i];
        return sum / count;
    }

    static float MeanRadius(Vector3[] points, Vector3 mean, int count, Vector3 right, Vector3 up)
    {
        float sum = 0f;
        for (int i = 0; i < count; i++)
        {
            var v = points[i] - mean;
            float x = Vector3.Dot(v, right);
            float y = Vector3.Dot(v, up);
            sum += MathF.Sqrt(x * x + y * y);
        }
        return sum / count;
    }

    static float Rank(float[] sorted, int count, float q) =>
        sorted[Math.Clamp((int)MathF.Ceiling(q * count) - 1, 0, count - 1)];
}
