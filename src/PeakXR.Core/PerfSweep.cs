using System;
using System.Collections.Generic;

namespace PeakXR.Core;

/// <summary>One config value a perf variant sets: the entry's section and key, and the value as the config file
/// spells it.</summary>
public readonly record struct PerfSet(string Section, string Key, string Value);

/// <summary>A named change to measure against the baseline.</summary>
public sealed class PerfVariant
{
    public PerfVariant(string name, params PerfSet[] sets)
    {
        Name = name;
        Sets = sets;
    }

    public string Name { get; }
    public IReadOnlyList<PerfSet> Sets { get; }
}

/// <summary>One sampled window's frame intervals (ms). <see cref="Over"/> counts frames past the given limit,
/// <see cref="Spikes"/> those past <see cref="SpikeMs"/>, which is 1.5 times the window's own median: on a machine
/// that never reaches the headset's budget every frame is over it, and a hitch still stands out against the median.</summary>
public readonly record struct PerfStats(
    int Count,
    float P50,
    float P95,
    float P99,
    float Max,
    float Mean,
    int Over,
    int Spikes,
    float SpikeMs
);

/// <summary>
/// The pure part of the self-test's A/B perf sweep (<c>vr.506</c>, <c>vr.507</c>): window statistics, the variant list
/// given on the command line, and the baseline a variant is compared with. Baselines repeat through a sweep, so a
/// variant is read against the two around it and slow drift (heat, the encoder, the time of day) cancels.
/// </summary>
public static class PerfSweep
{
    /// <summary>A frame this many medians long is a spike.</summary>
    public const float SpikeFactor = 1.5f;

    /// <summary>Nearest-rank percentiles (as <see cref="FrameRing.Summarize"/>) of the first <paramref name="count"/>
    /// samples, which stay in order: the caller pairs them with what else happened in each frame.</summary>
    public static PerfStats Summarize(float[] ms, int count, float overMs)
    {
        if (count <= 0)
            return default;
        var sorted = new float[count];
        Array.Copy(ms, sorted, count);
        Array.Sort(sorted);
        float Rank(float q) => sorted[Math.Clamp((int)MathF.Ceiling(q * count) - 1, 0, count - 1)];
        float p50 = Rank(0.5f);
        float spikeMs = p50 * SpikeFactor;
        double sum = 0.0;
        int over = 0;
        int spikes = 0;
        foreach (float v in sorted)
        {
            sum += v;
            if (overMs > 0f && v > overMs)
                over++;
            if (v > spikeMs)
                spikes++;
        }
        return new PerfStats(
            count,
            p50,
            Rank(0.95f),
            Rank(0.99f),
            sorted[count - 1],
            (float)(sum / count),
            over,
            spikes,
            spikeMs
        );
    }

    /// <summary>Parses <c>name:Section.Key=value,Section.Key=value;name2:...</c>. A section may hold dots
    /// (<c>UI.HUD.HudMode</c>): the key is what follows the last one.</summary>
    public static bool TryParse(string spec, out PerfVariant[] variants, out string bad)
    {
        variants = Array.Empty<PerfVariant>();
        bad = null;
        var list = new List<PerfVariant>();
        foreach (var rawPart in (spec ?? "").Split(';'))
        {
            var part = rawPart.Trim();
            if (part.Length == 0)
                continue;
            int colon = part.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                bad = $"'{part}' is not name:Section.Key=value";
                return false;
            }
            var sets = new List<PerfSet>();
            foreach (var rawSet in part.Substring(colon + 1).Split(','))
            {
                var set = rawSet.Trim();
                if (set.Length == 0)
                    continue;
                int eq = set.IndexOf('=', StringComparison.Ordinal);
                int dot = eq < 0 ? -1 : set.LastIndexOf('.', eq);
                if (dot <= 0 || dot == eq - 1)
                {
                    bad = $"'{set}' is not Section.Key=value";
                    return false;
                }
                sets.Add(
                    new PerfSet(
                        set.Substring(0, dot),
                        set.Substring(dot + 1, eq - dot - 1),
                        set.Substring(eq + 1)
                    )
                );
            }
            if (sets.Count == 0)
            {
                bad = $"'{part}' sets nothing";
                return false;
            }
            list.Add(new PerfVariant(part.Substring(0, colon).Trim(), sets.ToArray()));
        }
        if (list.Count == 0)
        {
            bad = "no variant given";
            return false;
        }
        variants = list.ToArray();
        return true;
    }

    /// <summary>What window <paramref name="index"/> is compared with: the mean of the nearest baseline before it and
    /// the nearest after, or the one there is; NaN with none. Baselines that reported nothing (NaN) are passed over.</summary>
    public static float Reference(
        IReadOnlyList<float> values,
        IReadOnlyList<bool> isBaseline,
        int index
    )
    {
        float before = float.NaN;
        float after = float.NaN;
        for (int i = index - 1; i >= 0 && float.IsNaN(before); i--)
            if (isBaseline[i])
                before = values[i];
        for (int i = index + 1; i < values.Count && float.IsNaN(after); i++)
            if (isBaseline[i])
                after = values[i];
        if (float.IsNaN(before))
            return after;
        return float.IsNaN(after) ? before : (before + after) / 2f;
    }
}
