using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Hands behind the player's back drawn behind the scout's back (#199, the owner's decision). The scout's shoulders
/// sit about 0.37 m behind its eyes and a person's about 0.10, so a controller behind the player's real back is
/// still in front of the scout's shoulder line, and peers saw the hands in front of its chest. Where the player cannot
/// see the hand, it moves back along the body by the difference (<see cref="Amount"/>); where they can (in front of
/// their real body, or in view), it stays on its controller. The scout's shoulders also sit about 0.45 m under its eyes
/// and a person's about 0.25, so the same hand moves down by that difference too (<see cref="Drop"/>): moved back
/// alone it landed 0.15 m under the scout's shoulder, at its shoulder blade, with the arm folded shut and the wrist
/// bent a half turn whatever the elbow did. Behind the head is not behind the back: from a person's shoulders up to
/// the chin the shift fades out, since the scout's head is where the player's is. The weight is continuous in the controller's place and
/// followed at a bounded rate (<see cref="Step"/>), so it never pops.
/// </summary>
public static class BehindBack
{
    /// <summary>A person's eye to shoulder-joint depth, real metres: the part of the scout's depth that a player's own
    /// body already has.</summary>
    public const float HumanEyeToShoulder = 0.10f;

    /// <summary>A person's eye above the shoulder joint, real metres.</summary>
    public const float HumanEyeAboveShoulder = 0.25f;

    /// <summary>Real metres the controller sits above the head (negative: under it) up to which the shift is whole: a
    /// person's shoulder height. Their shoulder maps onto the scout's there.</summary>
    public const float FullRise = -HumanEyeAboveShoulder;

    /// <summary>Real metres above the head (negative: under it) from which there is no shift: a person's chin. A hand
    /// from there up is behind the head, which the scout's head already matches.</summary>
    public const float NoRise = -0.10f;

    /// <summary>Real metres behind the eye, along the body, where the shift starts: a person's shoulder line plus
    /// 2 cm, so hands hanging at the sides (0-0.10 m behind the eye) and anything in front of the real body stay
    /// put.</summary>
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

    /// <summary>Seconds the weight takes from 0 to 1: a 0.27 m shift back with 0.20 m down (0.34 m) moves the hand at
    /// most 0.7 m/s, 1.4 cm a 50 Hz tick. At 0.3 s a hand brought from behind the back to the hips passed the scout's
    /// shoulder within 0.2 m so fast that the forearm swung round it and the wrist rolled over 45 degrees in a 13 fps
    /// frame (the offline replay: 52 at 0.3 s, 47 at 0.4, 37 at 0.5).</summary>
    public const float RampSeconds = 0.5f;

    /// <summary>
    /// The weight the shift heads for: <paramref name="behind"/> is how far the controller lies behind the player's
    /// body (<see cref="Depth"/>), real metres; <paramref name="viewCos"/> the cosine between the head's
    /// view and the head-to-controller line; <paramref name="rise"/> how far the controller is above the head, real metres
    /// (<see cref="FullRise"/>, <see cref="NoRise"/>). 0 while <paramref name="blocked"/> (climbing, gripping a
    /// hold).
    /// </summary>
    public static float Target(float behind, float viewCos, float rise, bool blocked) =>
        blocked
            ? 0f
            : Smooth(FromDepth, FullDepth, behind)
                * (1f - Smooth(UnseenCos, SeenCos, viewCos))
                * (1f - Smooth(FullRise, NoRise, rise));

    /// <summary>
    /// How far behind the player's body (real metres, along the body's level <paramref name="forward"/>) the
    /// controller lies, for <see cref="Target"/>: behind the head (<paramref name="toHand"/>, controller less head,
    /// world) less how far the head leans ahead of the body (<paramref name="headOffBody"/>, the head less the scout's
    /// unleaned eye). Leaning or bowing moves the head 0.3 m ahead of hands at the sides, which are no further behind
    /// the body for it. A head behind the body (leaning back, a lag) adds nothing, erring toward no shift.
    /// </summary>
    public static float Depth(Vector3 toHand, Vector3 headOffBody, Vector3 forward, float scale) =>
        (-Vector3.Dot(toHand, forward) - MathF.Max(0f, Vector3.Dot(headOffBody, forward))) / scale;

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
    /// (<see cref="HumanEyeToShoulder"/> at <paramref name="scale"/> world units per real metre); never
    /// forward.</summary>
    public static float Amount(float scoutEyeToShoulder, float scale) =>
        MathF.Max(0f, scoutEyeToShoulder - HumanEyeToShoulder * scale);

    /// <summary>How far (world) a whole shift moves the hand down: the scout's eye above its shoulders
    /// <paramref name="scoutEyeAboveShoulder"/> (world, measured on the rig) less a person's
    /// (<see cref="HumanEyeAboveShoulder"/> at <paramref name="scale"/>); never up.</summary>
    public static float Drop(float scoutEyeAboveShoulder, float scale) =>
        MathF.Max(0f, scoutEyeAboveShoulder - HumanEyeAboveShoulder * scale);

    static float Smooth(float from, float to, float x)
    {
        float t = Math.Clamp((x - from) / (to - from), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
