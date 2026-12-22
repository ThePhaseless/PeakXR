using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Size and tilt of the wrist status display (stamina, afflictions). Lying flat on the forearm it is seen edge-on,
/// a sliver; so it keeps a fixed angular size at any reading distance and turns toward the eye when looked at or
/// when an alert pulses.
/// </summary>
public static class WristHud
{
    /// <summary>Eye distance at which the configured width applies (a forearm raised to read a watch).</summary>
    public const float ReadDistance = 0.4f;

    const float MinDistance = 0.2f;
    const float MaxDistance = 0.7f;

    /// <summary>Widest the display grows for <c>UI.TextScale</c>: the largest <c>UI.HUD.WristWidth</c>, about a
    /// forearm across, so the bar never spreads over the hand or the item prompts beside it.</summary>
    public const float MaxWidth = 0.35f;

    /// <summary>The configured <paramref name="baseWidth"/> grown by <paramref name="textScale"/>
    /// (<see cref="ReadableText.Scale"/>), at most <see cref="MaxWidth"/> and never below the setting.</summary>
    public static float ScaledWidth(float baseWidth, float textScale) =>
        MathF.Max(baseWidth, MathF.Min(baseWidth * ReadableText.Scale(textScale), MaxWidth));

    /// <summary>A frame's local x span <paramref name="min"/>..<paramref name="max"/> without the
    /// <paramref name="grown"/> px it was widened by (a size change keeps the pivot put): the stamina frame grows
    /// as afflictions overflow, and a layout scaled on the grown frame drew the bar short once they ebbed.</summary>
    public static (float Min, float Max) FrameAtRest(float min, float max, float pivot, float grown)
    {
        grown = MathF.Max(0f, grown);
        return (min + grown * pivot, max - grown * (1f - pivot));
    }

    /// <summary>Extra width at the peak of an alert pulse.</summary>
    public const float PulseGrow = 0.2f;

    /// <summary>Gaze within this many degrees of the display: it faces the eye fully.</summary>
    public const float LookDegrees = 20f;

    /// <summary>Gaze beyond this many degrees: it rests at <see cref="RestFacing"/>.</summary>
    public const float AwayDegrees = 45f;

    /// <summary>Share of the turn toward the eye while not looked at: still readable from the corner of the eye.</summary>
    public const float RestFacing = 0.5f;

    /// <summary>Out of the back of the wrist (<see cref="GripFrame.BackOfHand"/>), metres: clear of the game's chunky
    /// forearm, so its sleeve never fills the bar.</summary>
    public const float DorsalOffset = 0.08f;

    /// <summary>From the grip back toward the elbow (<see cref="GripFrame.Forearm"/>), metres: over the wrist, not
    /// the hand.</summary>
    public const float WristBack = 0.12f;

    /// <summary>
    /// Centre of the display in the world: on the back of the wrist, the side that faces the eye when the wrist
    /// is raised to read a watch, in the grip frame (<see cref="GripFrame"/>).
    /// </summary>
    public static Vector3 Anchor(Vector3 hand, Quaternion handRotation, bool left) =>
        hand
        + UnityQuat.Rotate(
            handRotation,
            GripFrame.BackOfHand(left) * DorsalOffset + GripFrame.Forearm * WristBack
        );

    /// <summary>
    /// Rotation of the display lying on the back of the wrist like a watch face: seen from outside the wrist, text
    /// up toward the fingers, so the bar runs across the wrist and reads left to right on either hand raised to the
    /// eye.
    /// </summary>
    public static Quaternion Rest(Quaternion handRotation, bool left) =>
        UnityQuat.Mul(
            handRotation,
            UnityQuat.LookRotation(GripFrame.Palm(left), GripFrame.Fingers)
        );

    /// <summary>Width in metres: <paramref name="baseWidth"/> at <see cref="ReadDistance"/>, the same angle nearer
    /// or farther (within a forearm's reach), grown by an alert <paramref name="pulse"/> 0..1.</summary>
    public static float Width(float baseWidth, float eyeDistance, float pulse)
    {
        float d = Math.Clamp(eyeDistance, MinDistance, MaxDistance);
        return baseWidth * d / ReadDistance * (1f + PulseGrow * Math.Clamp(pulse, 0f, 1f));
    }

    /// <summary>How far (0..1) the display turns from lying on the arm toward facing the eye, from the angle
    /// between the gaze and the display and the alert pulse 0..1.</summary>
    public static float Facing(float gazeDegrees, float pulse)
    {
        float t = Math.Clamp((AwayDegrees - gazeDegrees) / (AwayDegrees - LookDegrees), 0f, 1f);
        float look = t * t * (3f - 2f * t);
        return Math.Max(
            Math.Max(RestFacing, RestFacing + (1f - RestFacing) * look),
            Math.Clamp(pulse, 0f, 1f)
        );
    }

    // The dying bar's place, measured from Canvas_HUD in the game's scene level3, in HUD pixels over the stamina bar's
    // 44 px frame (its top is 22 over the bar's centre).

    /// <summary>Top of the affliction icons over the frame's top: each segment's 34x30 icon sits 39 px over the bar's
    /// centre.</summary>
    public const float IconsAbove = 32f;

    /// <summary>Top of the numb mushrooms over the frame's top: their group ends at 59, but the caps swell past it.</summary>
    public const float MushroomsAbove = 75f;

    /// <summary>Space between what already sits above the bar and the dying bar's row.</summary>
    public const float DyingGap = 8f;

    /// <summary>From the dying bar's centre to the left edge of the circle at its left end.</summary>
    public const float DyingLeft = 245f;

    /// <summary>From the dying bar's centre down to the lower edge of its two-line give-up prompt.</summary>
    public const float DyingBelow = 44.5f;

    /// <summary>From the dying bar's centre down to the lower edge of the ghost message, shown once dead.</summary>
    public const float DeadBelow = 122f;

    /// <summary>Centre of the dying bar drawn at <paramref name="scale"/>: its row starts at the stamina frame's left
    /// edge and <see cref="DyingGap"/> over what reaches <paramref name="above"/> the frame
    /// (<see cref="IconsAbove"/>, or <see cref="MushroomsAbove"/> while numb), so it covers neither.</summary>
    public static Vector2 DyingBarCentre(
        Vector2 frameTopLeft,
        float above,
        float scale,
        bool dead
    ) =>
        frameTopLeft
        + new Vector2(
            DyingLeft * scale,
            above + DyingGap + (dead ? DeadBelow : DyingBelow) * scale
        );
}
