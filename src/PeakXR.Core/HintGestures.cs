using System;

namespace PeakXR.Core;

/// <summary>
/// When the plate over a held item shows: once per item taken, for <see cref="ViewSeconds"/> that count only while the
/// item is in view, so it is not spent behind your back. Call <see cref="Update"/> once per frame.
/// </summary>
public sealed class HeldHint
{
    public const float ViewSeconds = 4f;

    /// <summary>The item is in view within this many degrees of the look.</summary>
    public const float ViewDegrees = 35f;

    /// <summary>It ends this long after the item was taken, seen or not.</summary>
    public const float GiveUpSeconds = 10f;

    private float seen;
    private float shown;

    public bool Visible { get; private set; }

    /// <param name="taken">A new item came into the hand this frame, or the hint is asked for again.</param>
    /// <param name="inView">The item is within <see cref="ViewDegrees"/> of the look.</param>
    /// <param name="used">The item is in use: the player knows.</param>
    public bool Update(bool taken, bool inView, bool used, float dt)
    {
        if (taken)
        {
            Visible = true;
            seen = shown = 0f;
        }
        else if (Visible)
        {
            shown += dt;
            seen += inView ? dt : 0f;
        }
        Visible = Visible && !used && seen < ViewSeconds && shown < GiveUpSeconds;
        return Visible;
    }

    public void Reset() => Visible = false;
}

/// <summary>
/// When a hand on a suitcase's lid is told to lift: once it has stopped rising while the game's timer waits for it
/// (<see cref="LidLift.Waits"/>). A bar that still fills is left alone. Call <see cref="Update"/> once per frame.
/// </summary>
public sealed class LidCoach
{
    /// <summary>The hand has stopped after this long without a <see cref="Rise"/>.</summary>
    public const float StillSeconds = 0.5f;

    /// <summary>Metres that count as rising, over the hand's tremor.</summary>
    public const float Rise = 0.01f;

    /// <summary>Metres that end the hint: enough to see the lid follow.</summary>
    public const float EndRise = 0.03f;

    private float low = float.MaxValue;
    private float still;

    public bool On { get; private set; }

    /// <param name="lifting">A hand is on the lid and not fully up yet.</param>
    /// <param name="rise">The hand's rise since the grab, metres.</param>
    public bool Update(bool lifting, bool waits, float rise, float dt)
    {
        if (!lifting)
        {
            Reset();
            return false;
        }
        low = MathF.Min(low, rise);
        if (rise - low >= (On ? EndRise : Rise))
        {
            On = false;
            low = rise;
            still = 0f;
        }
        else
            still += dt;
        if (still >= StillSeconds && waits)
            On = true;
        return On;
    }

    public void Reset()
    {
        On = false;
        low = float.MaxValue;
        still = 0f;
    }
}

/// <summary>
/// When a thing brought toward another says what it would do there (a flame and a campfire): while it comes closer, so
/// one at rest beside it stays silent however near. Call <see cref="Update"/> once per frame.
/// </summary>
public sealed class ApproachHint
{
    /// <summary>Metres closer than the farthest point that start it, and metres back from the nearest that end it.</summary>
    public const float Step = 0.05f;

    /// <summary>It ends after this long without coming closer.</summary>
    public const float StaySeconds = 1.5f;

    private float farthest;
    private float nearest;
    private float since;

    public bool On { get; private set; }

    /// <param name="inRange">There is something to come closer to, near enough to say so.</param>
    public bool Update(float distance, bool inRange, float dt)
    {
        if (!inRange)
        {
            Reset();
            return false;
        }
        if (!On)
        {
            farthest = MathF.Max(farthest, distance);
            On = farthest - distance >= Step;
            nearest = distance;
            since = 0f;
            return On;
        }
        since = distance < nearest ? 0f : since + dt;
        nearest = MathF.Min(nearest, distance);
        if (distance - nearest >= Step || since >= StaySeconds)
        {
            // The next approach counts from here.
            On = false;
            farthest = distance;
        }
        return On;
    }

    public void Reset()
    {
        On = false;
        farthest = 0f;
    }
}

/// <summary>When a friend's plate shows for the item in your hand.</summary>
public static class FriendHint
{
    /// <param name="offered">The item is held out to them, not at rest beside them (<see cref="HandOver.HeldOut"/>).</param>
    /// <param name="ownTrigger">The trigger would otherwise use the item on yourself, so it has to be clear who gets
    /// it.</param>
    public static bool Shows(HandOverState state, bool offered, bool ownTrigger) =>
        state == HandOverState.Apply || (state == HandOverState.Hint && (offered || ownTrigger));
}
