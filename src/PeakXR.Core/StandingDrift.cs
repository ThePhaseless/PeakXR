using System;

namespace PeakXR.Core;

/// <summary>
/// How far the view's height over the standing body drifts through a step (m): the range of its means over each stand.
/// A hop past <see cref="ViewHeight.Deadband"/> once left the view up to 0.021 m too high until the next stick walk
/// (#356). A single stand's height does not show that: the hold locks on up to
/// <see cref="ViewHeight.SettleBand"/> off a body that still settles, and the body sways 0.002 m.
/// </summary>
public sealed class StandingDrift
{
    /// <summary>The most drift that passes (m): 117 logged launches of vr.45-lean stay within 0.0123 m, and the
    /// seven whose view kept a hop's height read 0.0147-0.0276 m.</summary>
    public const float Most = 0.0135f;

    /// <summary>A shorter stand (s) is a part of a sway, not a height.</summary>
    const float StandSeconds = 0.3f;

    float sum;
    float seconds;
    float min = float.PositiveInfinity;
    float max = float.NegativeInfinity;
    int ended;

    /// <summary>The stands read so far, the running one included: a range needs two.</summary>
    public int Stands => ended + (seconds >= StandSeconds ? 1 : 0);

    /// <summary>The range of the stands' mean heights so far, the running one included; 0 before the second.</summary>
    public float Range
    {
        get
        {
            float low = min;
            float high = max;
            if (seconds >= StandSeconds)
            {
                low = MathF.Min(low, sum / seconds);
                high = MathF.Max(high, sum / seconds);
            }
            return high > low ? high - low : 0f;
        }
    }

    public void Reset()
    {
        sum = seconds = 0f;
        ended = 0;
        min = float.PositiveInfinity;
        max = float.NegativeInfinity;
    }

    /// <summary>One frame: the view's height less the body's (<paramref name="gap"/>, m); a frame not
    /// <paramref name="standing"/> ends the stand.</summary>
    public void Add(float gap, bool standing, float dt)
    {
        if (standing)
        {
            sum += gap * dt;
            seconds += dt;
            return;
        }
        if (seconds >= StandSeconds)
        {
            min = MathF.Min(min, sum / seconds);
            max = MathF.Max(max, sum / seconds);
            ended++;
        }
        sum = seconds = 0f;
    }
}
