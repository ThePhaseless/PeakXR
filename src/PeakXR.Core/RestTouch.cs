namespace PeakXR.Core;

/// <summary>
/// When a thumb resting on a button may show that button's hint: the emote picture above the controller and the
/// ping aim preview (#438). Touch alone shows it for <see cref="Seconds"/>, then not again until the thumb lifts, so
/// a thumb parked on the button never leaves it up. On a Steam Frame touch never shows it: the Frame has no thumbrest
/// and its D-pad pads read touched under a thumb that only rests near them. A press is the caller's and always shows.
/// </summary>
public sealed class RestTouch
{
    /// <summary>How long one continuous touch shows the hint.</summary>
    public const float Seconds = 1.5f;

    private float touchedFor;

    /// <param name="touched">The button's raw touch sensor this frame, read before any visibility gate.</param>
    /// <param name="pressOnly">The controller's touch cannot tell a resting thumb (a Steam Frame,
    /// <see cref="ControllerProfiles.IsSteamFrame"/>).</param>
    /// <param name="dt">Seconds since the last call.</param>
    /// <returns>The touch shows the hint this frame.</returns>
    public bool Update(bool touched, bool pressOnly, float dt)
    {
        bool shows = touched && !pressOnly && touchedFor < Seconds;
        touchedFor = touched ? touchedFor + dt : 0f;
        return shows;
    }
}
