namespace PeakXR.Core;

/// <summary>
/// How strongly tracked hands drive a character's arm IK: 0 leaves the game's own arms, 1 is fully tracked. While
/// the game ragdolls the body (falls, knock-downs, passing out) its arm joints still chase the animated pose at
/// full spring, so tracked IK kept the limp body's arms held out, and with the view detached behind the body it
/// pointed them back at the camera. The weight drops while the body ragdolls, so the arms go limp with it, and
/// blends back in once the game hands control back. Both directions ease, so arms never snap. A worn rocket releases
/// them too, from the light to the burn-out, so where the hands are never shapes its flight (#250).
/// </summary>
public sealed class ArmBlend
{
    /// <summary>Ragdoll control below which the body counts as ragdolled; the camera feature uses the same value
    /// to take the view.</summary>
    public const float ControlThreshold = 0.5f;

    /// <summary>Seconds to let go when the body starts to ragdoll. Shorter than the camera's enter delay plus its
    /// fade, so the arms are released before a detached view moves the hands away from the body.</summary>
    public const float ReleaseSeconds = 0.25f;

    /// <summary>Seconds to take the arms back once the body is under control again.</summary>
    public const float ReturnSeconds = 0.5f;

    float _raw;

    /// <summary>Eased blend weight, 0..1.</summary>
    public float Weight => _raw * _raw * (3f - 2f * _raw);

    /// <summary>Whether tracked hands may drive the arms: the game is not ragdolling the body and no worn rocket is
    /// lit or firing.</summary>
    /// <param name="down">Passed out, fully passed out, dead or carried.</param>
    /// <param name="rocket">Riding a worn rocket, lit or firing.</param>
    public static bool Tracked(bool down, float fallSeconds, float ragdollControl, bool rocket) =>
        !down && !rocket && fallSeconds <= 0f && ragdollControl >= ControlThreshold;

    /// <summary>Longest a worn rocket's fuse burns (3 s, a re-worn pack's rest is shorter), plus a second for the
    /// fire RPC to arrive.</summary>
    public const float RocketFuseSeconds = 4f;

    /// <summary>Whether a worn rocket holds the arms released: firing, or lit no longer than a fuse burns. The game
    /// clears the lit flag only when the rocket fires, so a fire that never comes would otherwise hold it for good.</summary>
    /// <param name="litSeconds">Seconds the lit flag has been seen set.</param>
    public static bool RocketRide(bool lit, bool firing, float litSeconds) =>
        firing || (lit && litSeconds <= RocketFuseSeconds);

    public void Update(bool tracked, float dt)
    {
        float seconds = tracked ? ReturnSeconds : ReleaseSeconds;
        float step = dt / seconds;
        _raw = tracked ? System.Math.Min(1f, _raw + step) : System.Math.Max(0f, _raw - step);
    }

    /// <summary>Back to the game's arms at once (the pose went stale), so the next pose blends in.</summary>
    public void Reset() => _raw = 0f;
}
