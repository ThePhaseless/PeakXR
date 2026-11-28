using System;

namespace PeakXR.Core;

/// <summary>Climb-only sounds the cue set has no word for: the lunge's rush of air and a vine slide's whirr.</summary>
public enum ClimbSound
{
    Whoosh,
    Whirr,
}

/// <summary>How a climb feels in the hand beyond the grab itself.</summary>
public static class ClimbFeel
{
    /// <summary>Fall speed (m/s, down) below which a grab is clean: a step or a hop, not a fall.</summary>
    public const float CleanCatch = 1.5f;

    /// <summary>
    /// A falling catch: the game turns the fall into a slide down the wall (CharacterClimbing.cs:386-389), so the
    /// hold pulse grows into a RUMBLE burst with the fall speed, felt 0.3 to 0.5 over 80 to 500 ms. No pulse
    /// (amplitude 0) for a clean grab, which keeps its grab feel.
    /// </summary>
    public static HapticPulse Catch(float fallSpeed)
    {
        if (fallSpeed < CleanCatch)
            return default;
        return HapticVocabulary.Rumble(0.3f + 0.03f * fallSpeed, 0.08f + 0.04f * fallSpeed);
    }
}

/// <summary>Synthesised <see cref="ClimbSound"/> clips, as quiet as the cue tones (<see cref="CueTones.Peak"/>).</summary>
public static class ClimbTones
{
    public static float[] Make(ClimbSound sound, int sampleRate) =>
        sound == ClimbSound.Whirr ? Whirr(sampleRate) : Whoosh(sampleRate);

    /// <summary>0.28 s of noise whose brightness rises and falls under a raised-cosine envelope: air rushing past.</summary>
    private static float[] Whoosh(int rate)
    {
        int n = (int)(rate * 0.28f);
        var samples = new float[n];
        uint seed = 0x2545F491u;
        float low = 0f;
        for (int i = 0; i < n; i++)
        {
            float u = (float)i / (n - 1);
            float env = 0.5f - 0.5f * MathF.Cos(2f * MathF.PI * u);
            // One-pole low-pass whose cutoff sweeps up then down: the rush passes by.
            float cutoff = 0.02f + 0.25f * MathF.Sin(MathF.PI * u);
            seed = seed * 1664525u + 1013904223u;
            float white = (seed >> 8) / 8388608f - 1f;
            low += cutoff * (white - low);
            samples[i] = CueTones.Peak * env * Clamp(low * 2.5f);
        }
        return samples;
    }

    /// <summary>0.16 s grain of a low 110 Hz buzz fluttering at 40 Hz: a line running fast through the hands.</summary>
    private static float[] Whirr(int rate)
    {
        int n = (int)(rate * 0.16f);
        var samples = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / rate;
            float env = 0.5f - 0.5f * MathF.Cos(2f * MathF.PI * i / (n - 1));
            float flutter = 0.6f + 0.4f * MathF.Sin(2f * MathF.PI * 40f * t);
            float s =
                MathF.Sin(2f * MathF.PI * 110f * t) + 0.35f * MathF.Sin(2f * MathF.PI * 220f * t);
            samples[i] = CueTones.Peak * env * flutter * s / 1.35f;
        }
        return samples;
    }

    private static float Clamp(float v) =>
        v > 1f ? 1f
        : v < -1f ? -1f
        : v;
}
