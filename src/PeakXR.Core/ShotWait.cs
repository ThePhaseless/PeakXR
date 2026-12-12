namespace PeakXR.Core;

/// <summary>
/// When a queued self-test shot is due. It waits for a clear view (no fade, no loading room) until a deadline and is
/// then taken as it is. In VR the headset's own render serves it; the screen steps in only when a due shot has gone
/// unserved for a while, counted from the first frame it was due, so a long fade does not use up the eye's turn.
/// </summary>
public sealed class ShotWait
{
    readonly float clearUntil;
    float dueSince = float.PositiveInfinity;

    public ShotWait(float clearUntil) => this.clearUntil = clearUntil;

    public bool Ready(bool clear, float now) => clear || now >= clearUntil;

    /// <summary>Asked once per frame: whether the shot has been due for over <paramref name="grace"/> seconds.</summary>
    public bool EyeLate(bool clear, float now, float grace)
    {
        if (!Ready(clear, now))
            dueSince = float.PositiveInfinity;
        else if (float.IsPositiveInfinity(dueSince))
            dueSince = now;
        return now > dueSince + grace;
    }
}
