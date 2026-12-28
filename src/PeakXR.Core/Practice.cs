using System;

namespace PeakXR.Core;

public enum PracticeEntry : byte
{
    /// <summary>Go offline with Play Solo first.</summary>
    FromTitle,

    /// <summary>Already in the offline solo airport.</summary>
    InPlace,

    /// <summary>Online, in a run, or loading: never start here.</summary>
    Refused,
}

/// <summary>Where a solo visit (the training island, the item room) may start: never in an online room, and never in a solo
/// run, which leaving would end.</summary>
public static class PracticeStart
{
    /// <summary><paramref name="enteringRoom"/> (<c>NetworkingUtilities.EnteringRoom</c>) counts only at the title:
    /// Play Solo sets it and only the title clears it again, so in the solo airport it is always stale.</summary>
    public static PracticeEntry Decide(
        bool inRoom,
        bool offline,
        bool atTitle,
        bool inAirport,
        bool loading,
        bool enteringRoom
    )
    {
        if (loading || (inRoom && !offline))
            return PracticeEntry.Refused;
        if (atTitle)
            return enteringRoom ? PracticeEntry.Refused : PracticeEntry.FromTitle;
        return inAirport && inRoom ? PracticeEntry.InPlace : PracticeEntry.Refused;
    }
}

/// <summary>A touch target that fires after the hand has stayed in it for <see cref="Seconds"/>, once per visit.</summary>
public sealed class DwellButton
{
    public readonly float Seconds;
    float held;
    bool fired;

    public DwellButton(float seconds) => Seconds = seconds;

    /// <summary>0..1 fill while the hand stays; 0 after leaving.</summary>
    public float Progress => Seconds > 0f ? MathF.Min(1f, held / Seconds) : 1f;

    public bool Tick(bool inside, float dt)
    {
        if (!inside)
        {
            held = 0f;
            fired = false;
            return false;
        }
        if (fired)
            return false;
        held += dt;
        if (held < Seconds)
            return false;
        fired = true;
        return true;
    }

    /// <summary>Counts the present visit as used: it fires again only after the hand or player has left.</summary>
    public void Spend()
    {
        held = Seconds;
        fired = true;
    }

    public void Reset()
    {
        held = 0f;
        fired = false;
    }
}

/// <summary>Degrees turned in total, either way, from a series of yaw readings.</summary>
public sealed class TurnTracker
{
    float last;

    public float Total { get; private set; }

    public void Reset(float yaw)
    {
        last = yaw;
        Total = 0f;
    }

    public void Update(float yaw)
    {
        Total += MathF.Abs(SelfTestChecks.YawDelta(last, yaw));
        last = yaw;
    }
}
