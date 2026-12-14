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
/// bent a half turn whatever the elbow did; a hand reaching down past the back toward the ground loses the drop
/// (<see cref="DropFade"/>), so it never goes into the terrain. Behind the head is not behind the back: from a
/// person's shoulders up to the chin the shift fades out, since the scout's head is where the player's is. Heights
/// are taken from the scout's unleaned eye (<see cref="Rise"/>), so a bow does not lift the hands on the back. Out to
/// the side is not behind the back either (<see cref="Aside"/>). The
/// weight is continuous in the controller's place and followed at a bounded rate (<see cref="Step"/>), so it never
/// pops.
/// </summary>
public static class BehindBack
{
    /// <summary>A person's eye to shoulder-joint depth, real metres: the part of the scout's depth that a player's own
    /// body already has.</summary>
    public const float HumanEyeToShoulder = 0.10f;

    /// <summary>A person's eye above the shoulder joint, real metres.</summary>
    public const float HumanEyeAboveShoulder = 0.25f;

    /// <summary>Real metres the controller sits above the unleaned eye (negative: under it, <see cref="Rise"/>) up to
    /// which the shift is whole: a person's shoulder height. Their shoulder maps onto the scout's there.</summary>
    public const float FullRise = -HumanEyeAboveShoulder;

    /// <summary>Real metres above the head (negative: under it) from which there is no shift: a person's chin. A hand
    /// from there up is behind the head, which the scout's head already matches.</summary>
    public const float NoRise = -0.10f;

    /// <summary>Real metres above the unleaned eye down to which the drop is whole: under a person's hands clasped
    /// behind the back (behind-back's grip, 0.77 m under the eye) and their hip joint (about 0.75 m on a 1.75 m
    /// person). Below it a hand behind is reaching down, not resting on the back.</summary>
    public const float FullDropRise = -0.80f;

    /// <summary>Real metres above the unleaned eye from which there is no drop: about a person's knee (1.1 m under the
    /// eye on 1.75 m), so a hand reaching back to the ground stays on its controller. The 0.35 m band is 1.5 times
    /// (smoothstep's steepest slope) the scout's largest measured drop (0.47 m eye rise less a person's 0.25) plus
    /// slack, so the drawn hand never rises while its controller goes down.</summary>
    public const float NoDropRise = -1.15f;

    /// <summary>Real metres behind the eye, along the body, where the shift starts: a person's shoulder line plus
    /// 2 cm, so hands hanging at the sides (0-0.10 m behind the eye) and anything in front of the real body stay
    /// put.</summary>
    public const float FromDepth = 0.12f;

    /// <summary>Real metres behind the eye where the shift is whole: a person's back (about 0.22 m behind the eye) less
    /// 4 cm. The pose's head rides the ragdoll's hip, which hangs 3-6 cm (world) behind the body while the hands are
    /// behind the head, so hands that met at the back read that much nearer: at 0.24 the weight stuck at 0.4-0.8 there,
    /// more often at a world scale over 1, whose real metres are fewer world ones (#351).</summary>
    public const float FullDepth = 0.18f;

    /// <summary>Cosine of the angle off the head's view within which a hand counts as seen (70 degrees: past a
    /// headset's half field of view of 50-65 degrees), so no shift there.</summary>
    public const float SeenCos = 0.342f;

    /// <summary>Cosine past which a hand is out of view (90 degrees: behind the eyes' plane), so the depth alone
    /// decides.</summary>
    public const float UnseenCos = 0f;

    /// <summary>Real metres out from the body's middle up to which a hand can be on the back: a person's shoulder
    /// (0.20) and their hand past it.</summary>
    public const float FullAside = 0.35f;

    /// <summary>Real metres out from the body's middle from which no hand is on the back: an arm held out to the side,
    /// which a person's own shoulders carry 0.10 m behind their eyes, in reach of <see cref="FromDepth"/>, took the whole
    /// shift on one side and none on the other (#381).</summary>
    public const float NoAside = 0.55f;

    /// <summary>Seconds the weight takes from 0 to 1: a 0.27 m shift back with 0.20 m down (0.34 m) moves the hand at
    /// most 1.1 m/s, 2.2 cm a 50 Hz tick.</summary>
    public const float RampSeconds = 0.3f;

    /// <summary>
    /// The weight the shift heads for: <paramref name="behind"/> is how far the controller lies behind the player's
    /// body (<see cref="Depth"/>), real metres; <paramref name="viewCos"/> the cosine between the head's
    /// view and the head-to-controller line; <paramref name="rise"/> how far the controller is above the scout's
    /// unleaned eye, real metres (<see cref="Rise"/>, <see cref="FullRise"/>, <see cref="NoRise"/>);
    /// <paramref name="aside"/> how far out to a side it is, real metres (<see cref="Aside"/>). 0 while
    /// <paramref name="blocked"/> (climbing, gripping a hold).
    /// </summary>
    public static float Target(
        float behind,
        float viewCos,
        float rise,
        float aside,
        bool blocked
    ) =>
        blocked
            ? 0f
            : Smooth(FromDepth, FullDepth, behind)
                * (1f - Smooth(UnseenCos, SeenCos, viewCos))
                * (1f - Smooth(FullRise, NoRise, rise))
                * (1f - Smooth(FullAside, NoAside, aside));

    /// <summary>
    /// How far behind the player's body (real metres, along the body's level <paramref name="forward"/>) the
    /// controller lies, for <see cref="Target"/>: behind the head (<paramref name="toHand"/>, controller less head,
    /// world) less how far the head leans ahead of the body (<paramref name="headOffBody"/>, the head less the scout's
    /// unleaned eye). Leaning or bowing moves the head 0.3 m ahead of hands at the sides, which are no further behind
    /// the body for it. A head behind the body (leaning back, a lag) adds nothing, erring toward no shift.
    /// </summary>
    public static float Depth(Vector3 toHand, Vector3 headOffBody, Vector3 forward, float scale) =>
        (-Vector3.Dot(toHand, forward) - MathF.Max(0f, Vector3.Dot(headOffBody, forward))) / scale;

    /// <summary>How far above the scout's unleaned eye (real metres; negative: under it) the controller is, for
    /// <see cref="Target"/> and <see cref="DropFade"/>: <paramref name="toHand"/> (controller less head, world) plus
    /// <paramref name="headOffBody"/> (head less the unleaned eye). A 45 degree bow drops the head 0.2 m, which would
    /// put hands on the upper back at chin height and fade their shift out.</summary>
    public static float Rise(Vector3 toHand, Vector3 headOffBody, float scale) =>
        (toHand.Y + headOffBody.Y) / scale;

    /// <summary>How far out to either side of the scout's unleaned eye (real metres, level, across the body's
    /// <paramref name="forward"/>) the controller is, for <see cref="Target"/>: as <see cref="Rise"/> takes
    /// <paramref name="toHand"/> and <paramref name="headOffBody"/>.</summary>
    public static float Aside(Vector3 toHand, Vector3 headOffBody, Vector3 forward, float scale) =>
        MathF.Abs(
            Vector3.Dot(
                toHand + headOffBody,
                Vector3.Normalize(Vector3.Cross(Vector3.UnitY, forward))
            )
        ) / scale;

    /// <summary>The share of <see cref="Drop"/> a controller <paramref name="rise"/> above the unleaned eye (real
    /// metres, <see cref="Rise"/>) gets: whole down to <see cref="FullDropRise"/>, none from
    /// <see cref="NoDropRise"/> down. The shift back stays: only the drop could take the hand into the
    /// ground.</summary>
    public static float DropFade(float rise) => 1f - Smooth(FullDropRise, NoDropRise, rise);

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
