using System;
using System.Collections.Generic;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The arithmetic of the reproduction steps for tester reports (vr.505b's drawn hand against the aim, vr.508b's glow
/// trace, vr.447b's emote starts), kept here so the thresholds the notes quote are tested, not only run in the game.
/// </summary>
public static class ReproMeasures
{
    /// <summary>Degrees <paramref name="line"/> points above (+) or below (-) <paramref name="aimForward"/>, measured
    /// in the aim's vertical plane: the part along <paramref name="aimRight"/> is dropped first, so a hand turned
    /// sideways does not read as bent down.</summary>
    public static float PitchOffAim(Vector3 line, Vector3 aimForward, Vector3 aimRight)
    {
        var right = Vector3.Normalize(aimRight);
        var fwd = Vector3.Normalize(aimForward);
        var up = Vector3.Cross(fwd, right);
        var inPlane = line - Vector3.Dot(line, right) * right;
        return MathF.Atan2(Vector3.Dot(inPlane, up), Vector3.Dot(inPlane, fwd)) * 180f / MathF.PI;
    }

    /// <summary>Dips of a luma trace under <paramref name="share"/> of its median that come back above it within
    /// <paramref name="back"/> frames: a glow switching off and on, not one fading out for good.</summary>
    public static int Dropouts(IReadOnlyList<float> trace, float share, int back)
    {
        if (trace.Count == 0)
            return 0;
        var sorted = new float[trace.Count];
        for (int i = 0; i < sorted.Length; i++)
            sorted[i] = trace[i];
        Array.Sort(sorted);
        float limit = share * sorted[sorted.Length / 2];
        if (limit <= 0f)
            return 0;
        int count = 0;
        int under = 0;
        for (int i = 0; i < trace.Count; i++)
        {
            if (trace[i] < limit)
            {
                under++;
                continue;
            }
            if (under > 0 && under <= back)
                count++;
            under = 0;
        }
        return count;
    }

    /// <summary>Frames whose left-over-right ratio leaves [<paramref name="low"/>, <paramref name="high"/>]; a frame
    /// where both eyes read under <paramref name="floor"/> has no glow to compare and is skipped.</summary>
    public static int RatioOutside(
        IReadOnlyList<float> left,
        IReadOnlyList<float> right,
        float low,
        float high,
        float floor
    )
    {
        int count = 0;
        for (int i = 0; i < Math.Min(left.Count, right.Count); i++)
        {
            float l = left[i];
            float r = right[i];
            if (l < floor && r < floor)
                continue;
            if (r < floor || l / r < low || l / r > high)
                count++;
        }
        return count;
    }

    /// <summary>How many times a sampled flag turned on.</summary>
    public static int RisingEdges(IReadOnlyList<bool> samples)
    {
        int count = 0;
        for (int i = 1; i < samples.Count; i++)
            if (samples[i] && !samples[i - 1])
                count++;
        return count;
    }
}
