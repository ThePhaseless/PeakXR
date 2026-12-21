using System;

namespace PeakXR.Core;

/// <summary>
/// Constants and verdicts for the game effects keyed to the eye or the screen pixel (issue #5): each eye saw another
/// flame, and the paper on panels slid as the head turned. Self-tests vr.02d and vr.485 to vr.487 judge the fixes with
/// the thresholds here.
/// </summary>
public static class EyePatterns
{
    /// <summary>Times a shipped _TexScale (1, 2 or 5) this is past the last mip at any render scale: the GPU then reads
    /// the texture's mean everywhere. A power of two, so dividing gives the shipped value back exactly.</summary>
    public const float LastMipScale = 65536f;

    /// <summary>Between the largest shipped _TexScale and the smallest scaled one.</summary>
    public const float EvenFrom = 1024f;

    /// <summary>Mean of smoothstep(0.191, 0.221, FogHeightNoise), the share of a plank UI_Wood darkens.</summary>
    public const float WoodCover = 0.57f;

    /// <summary>Moves UI_Wood's smoothstep range under the noise (0 to 1), so its weight is 1 everywhere.</summary>
    public const float BlotchShift = 2f;

    /// <summary>Flame residual between the eyes, off minus floor: under this there is nothing to judge.</summary>
    public const float MinGap = 0.1f;

    /// <summary>Share of that gap the head centre must close.</summary>
    public const float SharedBar = 0.8f;

    /// <summary>RMS (of 255) a probe value must move the flame by to count as reaching the shader.</summary>
    public const float ProbeFloor = 1f;

    /// <summary>And how many times what the frame moves by itself.</summary>
    public const float ProbeOverStill = 5f;

    /// <summary>Least <see cref="Spread"/> of the ball's stripes with the setting off.</summary>
    public const float RainbowSpread = 20f;

    /// <summary>Most <see cref="Spread"/> of the flat stripes.</summary>
    public const float FlatSpread = 6f;

    /// <summary>Most the flat stripes' mean colour may differ between the eyes, per channel.</summary>
    public const int FlatStep = 6;

    /// <summary>Least red of the flat stripes: the ball's blue has 76, and they must not sink into it.</summary>
    public const int MinStripeRed = 128;

    /// <summary>Least paper residual between the eyes with the setting off.</summary>
    public const float MinGrain = 0.15f;

    /// <summary>Most paper residual between the eyes with the setting on.</summary>
    public const float EvenResidual = 0.08f;

    /// <summary>Most the even tint may differ from the patterned one's mean, per channel of 255.</summary>
    public const float TintTolerance = 15f;

    /// <summary>Whether a material's _TexScale is already scaled by <see cref="LastMipScale"/>.</summary>
    public static bool IsEven(float texScale) => texScale >= EvenFrom;

    /// <summary>Whether a probe value set on a renderer reached its shader: it moved the picture by
    /// <paramref name="probeRms"/>, against <paramref name="stillRms"/> with nothing changed.</summary>
    public static bool Reaches(float probeRms, float stillRms) =>
        probeRms >= Math.Max(ProbeFloor, ProbeOverStill * stillRms);

    /// <summary>Share (0 to 1) of the eyes' difference the setting closes, from the residuals with it off, with it on
    /// and with the effect's distortion gone (<paramref name="floor"/>); -1 when off and floor are too close to
    /// judge or off is not finite (<see cref="EyeImageMatch.Residual"/> of an empty left eye).</summary>
    public static float Closed(float off, float on, float floor)
    {
        float gap = off - floor;
        return gap is >= MinGap and <= float.MaxValue ? Math.Clamp((off - on) / gap, 0f, 1f) : -1f;
    }

    /// <summary>The largest of the R, G and B standard deviations of an RGBA8 image: 0 for one flat colour, and for no
    /// image.</summary>
    public static float Spread(byte[] rgba)
    {
        if (rgba == null || rgba.Length == 0)
            return 0f;
        int count = rgba.Length / 4;
        double largest = 0;
        for (int channel = 0; channel < 3; channel++)
        {
            long sum = 0;
            long squares = 0;
            for (int i = channel; i < rgba.Length; i += 4)
            {
                sum += rgba[i];
                squares += rgba[i] * rgba[i];
            }
            double mean = sum / (double)count;
            largest = Math.Max(largest, squares / (double)count - mean * mean);
        }
        return (float)Math.Sqrt(largest);
    }

    /// <summary>Whether every channel of the two colours is within <paramref name="tolerance"/>.</summary>
    public static bool SameColour(
        (int R, int G, int B) a,
        (int R, int G, int B) b,
        float tolerance
    ) =>
        Math.Abs(a.R - b.R) <= tolerance
        && Math.Abs(a.G - b.G) <= tolerance
        && Math.Abs(a.B - b.B) <= tolerance;
}
