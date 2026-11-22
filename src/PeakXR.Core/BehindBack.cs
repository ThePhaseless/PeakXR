using System;

namespace PeakXR.Core;

/// <summary>
/// Hands behind the player's back drawn behind the scout's back (#199, the owner's decision). The scout's shoulders
/// sit about 0.37 m behind its eyes and a person's about 0.10, so a controller behind the player's real back is
/// still in front of the scout's shoulder line, and peers saw the hands in front of its chest. Where the player cannot
/// see the hand, it moves back along the body by the difference (<see cref="Amount"/>); where they can (in front of
/// their real body, or in view), it stays on its controller. The weight is continuous in the controller's place and
/// followed at a bounded rate (<see cref="Step"/>), so it never pops.
/// </summary>
public static class BehindBack
{
    /// <summary>A person's eye to shoulder-joint depth, real metres: the part of the scout's depth that a player's own
    /// body already has.</summary>
    public const float HumanEyeToShoulder = 0.10f;

    /// <summary>Real metres behind the eye, along the body, where the shift starts: a person's shoulder line plus 2 cm,
    /// so hands hanging at the sides (0-0.10 m behind the eye) and anything in front of the real body stay put.</summary>
    public const float FromDepth = 0.12f;

    /// <summary>Real metres behind the eye where the shift is whole: a person's back (about 0.22 m behind the eye)
    /// plus 2 cm, where hands meet behind the back.</summary>
    public const float FullDepth = 0.24f;

    /// <summary>Cosine of the angle off the head's view within which a hand counts as seen (70 degrees: past a
    /// headset's half field of view of 50-65 degrees), so no shift there.</summary>
    public const float SeenCos = 0.342f;

    /// <summary>Cosine past which a hand is out of view (90 degrees: behind the eyes' plane), so the depth alone
    /// decides.</summary>
    public const float UnseenCos = 0f;

    /// <summary>Seconds the weight takes from 0 to 1: a 0.27 m shift moves the hand at most 0.9 m/s, 1.8 cm a 50 Hz
    /// tick.</summary>
    public const float RampSeconds = 0.3f;

    /// <summary>
    /// The weight the shift heads for: <paramref name="behind"/> is how far the controller lies behind the player's
    /// head along the body's level forward, real metres; <paramref name="viewCos"/> the cosine between the head's
    /// view and the head-to-controller line. 0 while <paramref name="blocked"/> (climbing, gripping a hold).
    /// </summary>
    public static float Target(float behind, float viewCos, bool blocked) =>
        blocked
            ? 0f
            : Smooth(FromDepth, FullDepth, behind) * (1f - Smooth(UnseenCos, SeenCos, viewCos));

    /// <summary><paramref name="weight"/> moved toward <paramref name="target"/> by at most
    /// <paramref name="dt"/> / <see cref="RampSeconds"/>.</summary>
    public static float Step(float weight, float target, float dt)
    {
        float step = dt / RampSeconds;
        return MathF.Abs(target - weight) <= step
            ? target
            : weight + MathF.Sign(target - weight) * step;
    }

    /// <summary>How far (world) a whole shift moves the hand back: the scout's eye-to-shoulder depth
    /// <paramref name="scoutEyeToShoulder"/> (world, measured on the rig) less a person's
    /// (<see cref="HumanEyeToShoulder"/> at <paramref name="scale"/> world units per real metre); never forward.</summary>
    public static float Amount(float scoutEyeToShoulder, float scale) =>
        MathF.Max(0f, scoutEyeToShoulder - HumanEyeToShoulder * scale);

    static float Smooth(float from, float to, float x)
    {
        float t = Math.Clamp((x - from) / (to - from), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
