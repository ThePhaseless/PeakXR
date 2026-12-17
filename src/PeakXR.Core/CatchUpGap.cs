using System;
using System.Collections.Generic;

namespace PeakXR.Core;

/// <summary>
/// A held item's gap from its controller-held pose, one value per physics step, through vr.311-walk-turn's catch-up
/// (the hips turning under a twisted chest). Only steps with a new rendered frame are read: the gap's target is the
/// controller's pose, new once a frame, so a step between two frames reads the item against a stale target (0.004-0.013 m
/// off its neighbours) that the player never sees. A step with no gap (negative) is no read. The swing that twisted the
/// chest leaves the item lagging when the catch-up starts (0.02-0.12 m inward), and that lag closing before the
/// catch-up's own hump rises is neither a reversal nor part of the hump (#169, #265).
/// </summary>
public static class CatchUpGap
{
    /// <summary>The read step the gap last stood on before it first rose by <paramref name="least"/> or more over steps
    /// <paramref name="from"/> to <paramref name="count"/> (exclusive): where the catch-up's hump starts, past the swing's
    /// lag closing. The last read step when it never rises; <paramref name="count"/> with none read.</summary>
    public static int RiseStart(
        IReadOnlyList<float> gaps,
        IReadOnlyList<bool> fresh,
        int from,
        int count,
        float least
    )
    {
        int last = -1;
        for (int i = from; i < count; i++)
        {
            if (gaps[i] < 0f || !fresh[i])
                continue;
            if (last >= 0 && gaps[i] - gaps[last] >= least)
                return last;
            last = i;
        }
        return last >= 0 ? last : count;
    }

    /// <summary>How often the read steps <paramref name="from"/> to <paramref name="count"/> (exclusive) flip
    /// direction, counting only changes of <paramref name="least"/> or more.</summary>
    public static int Reversals(
        IReadOnlyList<float> gaps,
        IReadOnlyList<bool> fresh,
        int from,
        int count,
        float least
    )
    {
        int flips = 0;
        int sign = 0;
        float last = float.NaN;
        for (int i = from; i < count; i++)
        {
            float g = gaps[i];
            if (g < 0f || !fresh[i])
                continue;
            float d = g - last;
            if (MathF.Abs(d) >= least)
            {
                int now = d > 0f ? 1 : -1;
                if (sign != 0 && now != sign)
                    flips++;
                sign = now;
            }
            last = g;
        }
        return flips;
    }

    /// <summary>The largest read gap over steps <paramref name="from"/> to <paramref name="count"/> (exclusive), 0 with
    /// none read.</summary>
    public static float Peak(
        IReadOnlyList<float> gaps,
        IReadOnlyList<bool> fresh,
        int from,
        int count
    )
    {
        float peak = 0f;
        for (int i = Math.Max(from, 0); i < count; i++)
            if (fresh[i])
                peak = MathF.Max(peak, gaps[i]);
        return peak;
    }
}
