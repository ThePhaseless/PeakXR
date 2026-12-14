using System;
using System.Collections.Generic;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// What a point on a steady straight walk does beside the walk itself, for the self-test (vr.397): the level track less its
/// best straight line at a constant speed, along the walk and across it.
/// </summary>
/// <param name="Speed">The line's speed (m/s).</param>
/// <param name="Along">The along-walk rest's peak to peak (m): the speed ripple, as a distance.</param>
/// <param name="Across">The across-walk rest's peak to peak (m): off the straight path.</param>
/// <param name="FrameStep">The rest's change in one frame (m, level), the largest but for the top twentieth, which a frame
/// hitch makes.</param>
/// <param name="SwingAlong">The part of <paramref name="Along"/> at the swing's own frequency (m, peak to peak): a stride or a
/// bump is at another one.</param>
/// <param name="SwingAcross">The same of <paramref name="Across"/>.</param>
public readonly record struct WalkRipple(
    float Speed,
    float Along,
    float Across,
    float FrameStep,
    float SwingAlong,
    float SwingAcross
)
{
    /// <summary>How far a track left, from <paramref name="at"/> on, the middle of where it ran before: the largest distance
    /// after it and the largest before it (m, level), so a lurch stands out of the track's own noise. The track may end before the times do.</summary>
    public static (float Before, float After) Lurch(
        IReadOnlyList<float> times,
        IReadOnlyList<Vector2> track,
        float at
    )
    {
        var middle = Vector2.Zero;
        int n = 0;
        for (int i = 0; i < track.Count && times[i] < at; i++, n++)
            middle += track[i];
        if (n == 0 || n == track.Count)
            return (float.NaN, float.NaN);
        middle /= n;
        float before = 0f,
            after = 0f;
        for (int i = 0; i < track.Count; i++)
        {
            float off = Vector2.Distance(track[i], middle);
            if (i < n)
                before = MathF.Max(before, off);
            else
                after = MathF.Max(after, off);
        }
        return (before, after);
    }

    /// <param name="times">Seconds, one a frame; a whole number of swings, or the swing's part reads the walk's.</param>
    /// <param name="track">The level point at each (m).</param>
    /// <param name="hertz">The swing's frequency.</param>
    public static WalkRipple Read(
        IReadOnlyList<float> times,
        IReadOnlyList<Vector2> track,
        float hertz
    )
    {
        int n = Math.Min(times.Count, track.Count);
        if (n < 3)
            return new(float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN);
        float t0 = 0f;
        var p0 = Vector2.Zero;
        for (int i = 0; i < n; i++)
        {
            t0 += times[i] / n;
            p0 += track[i] / n;
        }
        float tt = 0f;
        var tp = Vector2.Zero;
        for (int i = 0; i < n; i++)
        {
            float t = times[i] - t0;
            tt += t * t;
            tp += t * (track[i] - p0);
        }
        var velocity = tp / tt;
        float speed = velocity.Length();
        var ahead = speed > 1e-4f ? velocity / speed : Vector2.UnitY;
        var side = new Vector2(ahead.Y, -ahead.X);
        Vector2 low = new(float.PositiveInfinity),
            high = new(float.NegativeInfinity),
            last = default,
            sine = default,
            cosine = default;
        var steps = new float[n - 1];
        for (int i = 0; i < n; i++)
        {
            var off = track[i] - p0 - velocity * (times[i] - t0);
            var rest = new Vector2(Vector2.Dot(off, ahead), Vector2.Dot(off, side));
            low = Vector2.Min(low, rest);
            high = Vector2.Max(high, rest);
            if (i > 0)
                steps[i - 1] = Vector2.Distance(rest, last);
            last = rest;
            float phase = 2f * MathF.PI * hertz * times[i];
            sine += rest * (2f * MathF.Sin(phase) / n);
            cosine += rest * (2f * MathF.Cos(phase) / n);
        }
        Array.Sort(steps);
        return new(
            speed,
            high.X - low.X,
            high.Y - low.Y,
            steps[(int)(0.95f * (steps.Length - 1))],
            2f * MathF.Sqrt(sine.X * sine.X + cosine.X * cosine.X),
            2f * MathF.Sqrt(sine.Y * sine.Y + cosine.Y * cosine.Y)
        );
    }
}
