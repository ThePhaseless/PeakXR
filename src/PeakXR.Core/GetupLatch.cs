namespace PeakXR.Core;

/// <summary>
/// The stance judges' getup latch (#239): after a ragdoll the game pulls the hip back over the feet for a while, and
/// the view, back in first person, rides that slide. The owner kept that return, so the slide is the game's move and
/// not PeakXR's. The latch arms while the body is down (the view's own ragdoll rule) and, once the body is up and the
/// view is back on it, ends on the first frame the body moves slower than <see cref="SettleSpeed"/> or
/// <see cref="Seconds"/> after the view came back. The game has no getup-end signal: past 0.5 its ragdoll control
/// climbs to full in 0.5 s (Character.cs:1131-1144) and the hip slides on after that, so the end is read off the
/// body like a warp's landing.
/// </summary>
public sealed class GetupLatch
{
    /// <summary>The latch ends this long after the view came back (s): #239's diag saw the slide within 3 s of the
    /// fade-in.</summary>
    public const float Seconds = 3f;

    /// <summary>Below this level speed (m/s) the getup has settled, as for a warp's landing.</summary>
    public const float SettleSpeed = 0.02f;

    /// <summary>The getup is still the game's: the body is down, or up and not yet settled.</summary>
    public bool Active { get; private set; }

    /// <summary>When the view came back on the body after this getup (the caller's clock), NaN until then.</summary>
    public float BackAt { get; private set; } = float.NaN;

    /// <summary>Why the last latch ended ("slow" or "3 s"), null while one runs or none has.</summary>
    public string Ended { get; private set; }

    /// <summary>Frames held after the view came back: the frames the latch takes from the judges.</summary>
    public int HeldFrames { get; private set; }

    /// <summary>One frame. <paramref name="down"/>: the body is ragdolled or passed out. <paramref name="viewBack"/>:
    /// the view is on the body and drawn. <paramref name="speed"/>: the body's level speed (m/s).</summary>
    /// <returns>True on the frame the latch ends.</returns>
    public bool Update(bool down, bool viewBack, float speed, float now)
    {
        if (down)
        {
            Active = true;
            BackAt = float.NaN;
            Ended = null;
            HeldFrames = 0;
            return false;
        }
        if (!Active)
            return false;
        // A body lying still reads slow too: the clock and the speed test start only once the view is back.
        if (float.IsNaN(BackAt))
        {
            if (!viewBack)
                return false;
            BackAt = now;
        }
        if (now - BackAt >= Seconds)
            Ended = "3 s";
        else if (speed < SettleSpeed)
            Ended = "slow";
        else
        {
            HeldFrames++;
            return false;
        }
        Active = false;
        return true;
    }

    /// <summary>Forgets any getup (a new step).</summary>
    public void Reset()
    {
        Active = false;
        BackAt = float.NaN;
        Ended = null;
        HeldFrames = 0;
    }
}
