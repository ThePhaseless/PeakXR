using System;

namespace PeakXR.Core;

public enum HeightMode
{
    Standing,
    Seated,
}

/// <summary>Vertical tracking-space offset that puts the player's eyes at the avatar's eye height.</summary>
public static class HeightCalibration
{
    public const float DefaultStandingEyeHeight = 1.65f;
    public const float DefaultSeatedEyeHeight = 1.2f;
    public const float MinPlausibleEyeHeight = 0.5f;
    public const float MaxPlausibleEyeHeight = 2.5f;

    /// <summary>Lowest eye height a worn headset can have: a head lying on the floor. Under it the pose is not set yet
    /// or the runtime's floor is wrong.</summary>
    public const float MinWornEyeHeight = 0.05f;

    /// <summary>
    /// Offset (metres) to add to tracking-space Y. <paramref name="measuredEyeHeight"/> is the real eye height
    /// above the floor in the chosen mode: standing eye height when standing, seated head height when seated.
    /// Either way it maps to the avatar's standing <paramref name="avatarEyeHeight"/>. A measurement outside
    /// [0.5, 2.5] m (or NaN, e.g. headset not tracked yet) falls back to the mode's default: a headset on the floor
    /// while the game loads. One known to be <paramref name="worn"/> down there is a player lying down, measured as is.
    /// </summary>
    public static float YOffset(
        HeightMode mode,
        float measuredEyeHeight,
        float avatarEyeHeight,
        bool worn = false
    )
    {
        float eye = measuredEyeHeight;
        if (
            !(eye >= MinPlausibleEyeHeight && eye <= MaxPlausibleEyeHeight)
            && !(worn && LyingDown(eye))
        )
            eye = mode == HeightMode.Seated ? DefaultSeatedEyeHeight : DefaultStandingEyeHeight;
        return avatarEyeHeight - eye;
    }

    private static bool LyingDown(float eye) =>
        eye >= MinWornEyeHeight && eye < MinPlausibleEyeHeight;

    /// <summary>
    /// Tracking-space height of the floor such a room stands on (<see cref="LayoutEye"/> takes the head's height over
    /// it): the real floor, or a standing adult's eye height under the head where the runtime tracks none. Under a
    /// <paramref name="worn"/> head lower than the lowest layout it goes down with the head.
    /// </summary>
    public static float LayoutFloor(bool floorTracking, float headY, bool worn)
    {
        if (!float.IsFinite(headY))
            return 0f;
        if (!floorTracking)
            return headY - DefaultStandingEyeHeight;
        return worn && LyingDown(headY) ? headY - MinPlausibleEyeHeight : 0f;
    }

    /// <summary>
    /// The eye height (metres over the room's floor) to lay out a room with no body in it for (the title stage, the
    /// loading space): the tracked head's, so a seated or short player's screen stands at their own eyes. Kept to
    /// [0.5, 2.2] m; <paramref name="untracked"/> for a <paramref name="headY"/> that is not a number (no head yet).
    /// </summary>
    public static float LayoutEye(float headY, float untracked) =>
        float.IsFinite(headY) ? Math.Clamp(headY, MinPlausibleEyeHeight, 2.2f) : untracked;
}

/// <summary>
/// Downward reach gain for seated play: a seated player's hands bottom out at the real floor, about 0.45 m above
/// the virtual one, so ground pick-ups and floor gestures are out of reach. Below the seated hip level the hand's
/// drop is scaled, so a hand lowered to the real floor reaches the virtual floor; above it nothing changes.
/// </summary>
public static class SeatedReach
{
    /// <summary>Seated hips (the pivot) under the calibrated eye, metres: about where the hands rest on the lap.</summary>
    public const float HipBelowEye = 0.7f;

    /// <summary>
    /// Tracking-space hand Y for a controller at <paramref name="handY"/>, with the calibrated eye at
    /// <paramref name="eyeY"/> and the virtual floor at <paramref name="floorY"/>. Identity unless
    /// <paramref name="seated"/> with a <paramref name="gain"/> above 1; continuous at the pivot, monotonic, and
    /// never pushed below the virtual floor.
    /// </summary>
    public static float Y(float handY, float eyeY, float floorY, float gain, bool seated)
    {
        float pivot = eyeY - HipBelowEye;
        if (!seated || !(gain > 1f) || !(handY < pivot))
            return handY;
        return MathF.Max(pivot - (pivot - handY) * gain, MathF.Min(handY, floorY));
    }
}

/// <summary>Why rig.camera is placing the view again.</summary>
public enum HeightCause
{
    /// <summary>A new scene or respawned character: the view is re-placed and re-yawed.</summary>
    SceneLoad,

    /// <summary>The player asked (long menu press, the settings' recenter).</summary>
    Recenter,
}

/// <summary>
/// When the player's height is measured: once per session, on an explicit recenter, and
/// never again by a scene load. A player seated, kneeling or leaning at a load keeps the height they had. The
/// one exception: a head that stays well above the measured height while standing (measured kneeling, then
/// stood up) asks for a new measure, taken at the next load, behind its loading screen, not mid-level.
/// </summary>
public sealed class HeightSession
{
    /// <summary>How much taller (m) than the measured head counts as a wrong measure.</summary>
    public const float TallerBy = 0.15f;

    /// <summary>For how long (s) without a break, so standing on tiptoe or a stretch never counts.</summary>
    public const float SustainSeconds = 10f;

    private bool measured;
    private float measuredY;
    private float tallerFor;
    private bool wanted;

    /// <summary>The standing eye height (m) the Auto world scale goes by: the last one measured, a standing adult's until
    /// then. A player lying down keeps it: their eyes are 0.3 m up, but they have not shrunk (#343).</summary>
    public float StandingEye { get; private set; } = HeightCalibration.DefaultStandingEyeHeight;

    /// <summary>A measure in standing mode over a tracked floor, with the head at <paramref name="eye"/>; one no standing
    /// player has (lying down, a headset put down) is no measure of them.</summary>
    public void Stood(float eye)
    {
        if (
            eye >= HeightCalibration.MinPlausibleEyeHeight
            && eye <= HeightCalibration.MaxPlausibleEyeHeight
        )
            StandingEye = eye;
    }

    public bool ShouldMeasure(HeightCause cause) =>
        !measured || cause != HeightCause.SceneLoad || wanted;

    /// <summary>The height was just taken at tracking-space head Y <paramref name="headY"/>.</summary>
    public void Measured(float headY)
    {
        measured = true;
        measuredY = headY;
        tallerFor = 0f;
        wanted = false;
    }

    /// <summary>The runtime moved a tracking space without a floor, so the measured height no longer means anything: the
    /// next placement takes it again.</summary>
    public void Moved() => wanted = true;

    /// <summary>Every frame with a tracked head.</summary>
    public void Watch(float headY, bool seated, float dt)
    {
        if (!measured || seated || !(headY > measuredY + TallerBy))
        {
            tallerFor = 0f;
            return;
        }
        tallerFor += dt;
        if (tallerFor >= SustainSeconds)
            wanted = true;
    }
}
