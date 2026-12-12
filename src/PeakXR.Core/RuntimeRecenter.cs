namespace PeakXR.Core;

/// <summary>
/// A recenter from the SteamVR or headset menu: the runtime moves its tracking space and the head pose jumps under the
/// game. <see cref="Signal"/> takes the runtime's event and <see cref="Update"/> turns it into one PeakXR recenter once
/// the jump is in the pose (one gesture raises an event per tracking space, each a frame or so before the jump). While
/// the headset is off, asleep or untracked it waits, so a recenter never measures a headset on a table.
/// </summary>
public sealed class RuntimeRecenter
{
    /// <summary>Seconds from the last event to the recenter: a few frames at any headset rate.</summary>
    public const float Settle = 0.1f;

    /// <summary>And at least this many frames, for a load's long ones.</summary>
    public const int SettleFrames = 3;

    /// <summary>The same once the headset is worn again: the head is still on its way up then.</summary>
    public const float WornSettle = 1f;

    private float due;
    private int frames;
    private bool asked;

    /// <summary>From the event until the recenter has landed (<see cref="Landed"/>): the head's offset from the body is
    /// the runtime's jump, which no body walks after.</summary>
    public bool Pending { get; private set; }

    /// <summary>Whether a change of the OpenXR reference space <paramref name="space"/> (XrReferenceSpaceType) is a
    /// recenter: LOCAL, STAGE or LOCAL_FLOOR, whichever of them the game tracks in. SteamVR always reports LOCAL and
    /// STAGE only for some sessions, and Meta's button moves LOCAL alone.</summary>
    public static bool Recenters(int space) => space is 2 or 3 or 1000426000;

    /// <summary>The runtime says its tracking space moved.</summary>
    public void Signal(float now)
    {
        Pending = true;
        asked = false;
        frames = 0;
        due = now + Settle;
    }

    /// <param name="now">Seconds, the clock of <see cref="Signal"/>.</param>
    /// <param name="ready">The head is tracked and the headset on.</param>
    /// <returns>True on the one frame to ask for a recenter.</returns>
    public bool Update(float now, bool ready)
    {
        if (!Pending || asked)
            return false;
        if (!ready)
            due = now + WornSettle;
        if (++frames < SettleFrames || now < due)
            return false;
        asked = true;
        return true;
    }

    /// <summary>A recenter was done. One from before <see cref="Update"/> asked (a scene load) may predate the jump, so
    /// it does not count.</summary>
    public void Landed()
    {
        if (asked)
            Pending = asked = false;
    }
}
