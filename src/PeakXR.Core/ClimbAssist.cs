using System;

namespace PeakXR.Core;

/// <summary>
/// Hand-over-hand grace: a grip climb survives a short moment with no hand on the wall, so letting go with
/// one hand just before the other grabs does not drop the player. A lunge extends the window so the hands
/// can catch the wall after the leap.
/// </summary>
public sealed class ClimbGrace
{
    /// <summary>Seconds without any gripping hand before the climb ends.</summary>
    public float Grace = 0.25f;

    float _timer;
    float _window = -1f;

    /// <returns>True while the climb should continue.</returns>
    public bool Update(bool anyGrip, float dt)
    {
        if (anyGrip)
        {
            _timer = 0f;
            _window = -1f;
            return true;
        }
        _timer += dt;
        return _timer <= (_window > Grace ? _window : Grace);
    }

    /// <summary>Lengthens the current no-grip window to at least <paramref name="seconds"/>.</summary>
    public void Extend(float seconds)
    {
        if (seconds > _window)
            _window = seconds;
    }

    public void Reset()
    {
        _timer = 0f;
        _window = -1f;
    }
}

/// <summary>What a climbing hand feels at its hold, from the surface's climb modifier.</summary>
public enum HoldKind
{
    Normal,

    /// <summary>Cheap to hold: the game shows the ladder reticle.</summary>
    Easy,

    /// <summary>Only slides down.</summary>
    Slippery,

    /// <summary>Applies a status (damage, poison, petrify) while climbed.</summary>
    Hazard,
}

/// <summary>The game's wall-grab rules, mirrored for hand-hold feedback before a grab.</summary>
public static class ClimbRules
{
    /// <summary><c>CharacterClimbing.AcceptableGrabAngle</c>: surfaces 50 to 170 degrees from up.</summary>
    public static bool GrabAngleOk(float angleFromUpDeg)
    {
        float d = angleFromUpDeg - 90f;
        return d > 0f ? d <= 80f : -d <= 40f;
    }

    /// <summary>Ladder reticle threshold from <c>GUIManager</c> (staminaUsageMultiplier at most 0.34).</summary>
    public const float EasyStaminaMultiplier = 0.34f;

    public static HoldKind Kind(
        bool hasModifier,
        bool onlySlideDown,
        bool appliesStatus,
        float staminaUsageMultiplier
    )
    {
        if (!hasModifier)
            return HoldKind.Normal;
        if (appliesStatus)
            return HoldKind.Hazard;
        if (onlySlideDown)
            return HoldKind.Slippery;
        return staminaUsageMultiplier <= EasyStaminaMultiplier ? HoldKind.Easy : HoldKind.Normal;
    }

    /// <summary>
    /// <c>CharacterClimbing.SampleWall</c> (CharacterClimbing.cs:485) lets go of a surface flatter than 50
    /// degrees from up while the stick is pushed: that is how a climber tops out onto a ledge.
    /// </summary>
    public static bool IsLedgeTop(float angleFromUpDeg) => angleFromUpDeg < 50f;

    /// <summary>
    /// Downward slide speed along the wall in m/s, from <c>CharacterClimbing.GetRequestedPostition</c>
    /// (CharacterClimbing.cs:312, :327, :329): a slide-only surface always pulls 3 units down, plus the climber's
    /// downward <c>playerSlide</c> scaled by the surface speed, plus 0.5 x <c>slippy</c>. Only 0.4/1.4 of each
    /// requested step lands on a flat wall (<see cref="ClimbInput.WallSpeed"/>).
    /// </summary>
    /// <param name="playerSlideY">Vertical <c>playerSlide</c>; negative slides down.</param>
    /// <param name="climbSpeed">Climb speed times its modifier (m/s per unit).</param>
    /// <param name="slippy"><c>CharacterData.slippy</c>, clamped to 0..1 as the game does.</param>
    public static float SlideSpeed(
        float playerSlideY,
        bool onlySlideDown,
        float speedMultiplier,
        float climbSpeed,
        float slippy = 0f
    )
    {
        float units =
            (onlySlideDown ? 3f : 0f)
            + MathF.Max(0f, -playerSlideY) * speedMultiplier
            + 0.5f * Math.Clamp(slippy, 0f, 1f);
        return ClimbInput.WallSpeed(climbSpeed, units);
    }
}

/// <summary>What a grip at the hand would do on the rock found along the reach.</summary>
public enum HoldVerdict
{
    /// <summary>No rock near the hand, or ground that is walked on, not climbed.</summary>
    None,

    /// <summary>The grip catches: the game's climb start takes this hold.</summary>
    Grab,

    /// <summary>Climbable rock just past the grab reach: reach on, or a grip gets "too far".</summary>
    Approach,
    TooFlat,
    Overhang,

    /// <summary>Under the hand, but past the game's reach from the camera.</summary>
    OutOfReach,
}

/// <summary>
/// One verdict for the hover ring, the grip and the refusal cues, mirroring the game's climb start
/// (<c>TryToStartWallClimb</c>, CharacterClimbing.cs:549-577), so a ring that says "grab" is a grip that catches.
/// An outstretched arm gets a short reach allowance along the reach: inclined faces recede from the body, and the
/// flat game grabs them up to 1.25 m from the camera, so a hand-only check made players lean in.
/// </summary>
public static class ClimbReach
{
    /// <summary>Eye to hand (metres) at or below which the arm is bent and gets no allowance.</summary>
    public const float BentArm = 0.35f;

    /// <summary>Faces flatter than this (degrees from up) are ground, not a refused climb.</summary>
    public const float GroundBelow = 30f;

    /// <summary>Extra reach past the grab radius: none for a bent arm, all of <paramref name="assist"/> once the
    /// arm is held out (<see cref="TraversalRefusal.FullReach"/>), linear between.</summary>
    public static float Allowance(float eyeToHand, float assist)
    {
        float t = (eyeToHand - BentArm) / (TraversalRefusal.FullReach - BentArm);
        return assist * MathF.Max(0f, MathF.Min(1f, t));
    }

    /// <param name="beyond">Distance along the reach from the hand to the surface; negative when the hand went
    /// into the rock.</param>
    /// <param name="angleFromUp">Surface normal from up, after a climb modifier's override.</param>
    /// <param name="climbing">Already climbing: a grip only anchors the hand, so any rock in reach holds.</param>
    public static HoldVerdict Judge(
        float beyond,
        float grabRadius,
        float allowance,
        float eyeToRock,
        float angleFromUp,
        bool climbing
    )
    {
        float reach = grabRadius + allowance;
        bool angleOk = climbing || ClimbRules.GrabAngleOk(angleFromUp);
        if (beyond > reach)
            return
                beyond <= reach + TraversalRefusal.ReachProbe
                && angleOk
                && eyeToRock <= TraversalRefusal.GameWallReach
                ? HoldVerdict.Approach
                : HoldVerdict.None;
        if (eyeToRock > TraversalRefusal.GameWallReach)
            return HoldVerdict.OutOfReach;
        if (angleOk)
            return HoldVerdict.Grab;
        if (angleFromUp > 90f)
            return HoldVerdict.Overhang;
        return angleFromUp >= GroundBelow ? HoldVerdict.TooFlat : HoldVerdict.None;
    }
}

/// <summary>What the climb stamina feel plays this frame (<see cref="StaminaHaptics.Update"/>).</summary>
public enum StaminaCue : byte
{
    None,

    /// <summary>An ALARM lub or dub: stamina is low or gone.</summary>
    Alarm,

    /// <summary>A slide down the wall just started: the SLIP pattern ("losing the hold").</summary>
    SlipStart,

    /// <summary>The slide goes on: one TICK.</summary>
    SlideTick,
}

/// <summary>
/// Climb stamina felt in one gripping hand, only past a degree: an ALARM that starts below
/// <see cref="AlarmBelow"/> and stops above <see cref="AlarmAbove"/>, pairs closer and stronger as stamina runs out
/// (out of stamina: full urgency); and a slide down the wall as one SLIP at its start, then a TICK every
/// <see cref="SlideTickSeconds"/>. Call once per frame; the returned cue and <c>pulse</c> are what to play now, at
/// <see cref="Priority"/>. Allocation-free.
/// </summary>
public sealed class StaminaHaptics
{
    /// <summary>Stamina fraction under which the alarm starts.</summary>
    public const float AlarmBelow = 0.15f;

    /// <summary>Stamina fraction over which a running alarm stops (hysteresis).</summary>
    public const float AlarmAbove = 0.25f;

    /// <summary>Slide speed (m/s) above which a slide is felt.</summary>
    public const float SlideSpeed = 1f;

    /// <summary>Seconds between the ticks of a slide that goes on.</summary>
    public const float SlideTickSeconds = 0.3f;

    private readonly AlarmTrain alarm = new();
    private bool alarming;
    private bool sliding;
    private float slideTickAt;

    /// <summary>The last cue's priority: the alarm and the slip warn (Alert, so a shake rumble cannot cut them); a
    /// slide tick is a cue. Both play at <c>HapticDetail.Essential</c>.</summary>
    public HapticPriority Priority { get; private set; } = HapticPriority.Alert;

    public StaminaCue Update(
        float staminaFraction,
        bool outOfStamina,
        float slideSpeed,
        float now,
        out HapticPulse pulse
    )
    {
        pulse = default;
        if (outOfStamina || staminaFraction < AlarmBelow)
            alarming = true;
        else if (alarming && staminaFraction > AlarmAbove)
        {
            alarming = false;
            alarm.Reset();
        }

        if (slideSpeed > SlideSpeed)
        {
            Priority = HapticPriority.Alert;
            if (!sliding)
            {
                sliding = true;
                slideTickAt = now;
                pulse = HapticVocabulary.Slip[0];
                return StaminaCue.SlipStart;
            }
            if (now - slideTickAt < SlideTickSeconds)
                return StaminaCue.None;
            slideTickAt = now;
            Priority = HapticPriority.Cue;
            pulse = HapticVocabulary.Tick;
            return StaminaCue.SlideTick;
        }
        sliding = false;

        if (!alarming)
            return StaminaCue.None;
        float urgency = outOfStamina ? 1f : 1f - MathF.Max(0f, staminaFraction) / AlarmBelow;
        Priority = HapticPriority.Alert;
        return alarm.TryTick(now, urgency, out pulse) ? StaminaCue.Alarm : StaminaCue.None;
    }

    public void Reset()
    {
        alarm.Reset();
        alarming = false;
        sliding = false;
    }
}
