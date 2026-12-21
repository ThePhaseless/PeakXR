using System;

namespace PeakXR.Core;

/// <summary>
/// The small teal ring at a held item's second grip with its one-line label, no line, chevron or sound: it
/// marks where the free hand would join only once that hand is near, so a hand at rest or busy elsewhere sees no
/// clutter. Two radii (metres from the free hand to the nearest point of the grip) keep it from flickering at the edge,
/// and it fades in and out.
/// </summary>
public sealed class SecondGripRing
{
    /// <summary>The ring comes up inside this distance: 0.10 m past where the grip takes the item
    /// (<see cref="TwoHandPose.SecondGripReach"/>), so it shows on the way in, not with the hand at rest.</summary>
    public const float ShowWithin = 0.35f;

    /// <summary>Once up, the ring stays until the hand is farther than this.</summary>
    public const float HideBeyond = 0.40f;

    /// <summary>Seconds from hidden to full and back, as long as a hover cue's fade.</summary>
    public const float FadeSeconds = 0.15f;

    /// <summary>What the ring is for, shown with it: alone it read as an unexplained mark (#447).</summary>
    public const string Label = "Grip to hold with both hands";

    private bool on;

    /// <summary>Opacity now, 0 to 1.</summary>
    public float Alpha { get; private set; }

    /// <summary>The ring may show at all: the item takes a second hand, the other hand is open and doing nothing
    /// (not gripping, climbing or claimed), and it has not joined yet.</summary>
    public static bool Eligible(bool takesSecondHand, bool handFree, bool joined) =>
        takesSecondHand && handFree && !joined;

    /// <summary>One frame of <paramref name="dt"/> seconds with the free hand <paramref name="distance"/> metres from
    /// the grip; returns the opacity.</summary>
    public float Step(bool eligible, float distance, float dt)
    {
        on = eligible && (distance <= ShowWithin || (on && distance <= HideBeyond));
        Alpha = Math.Clamp(Alpha + (on ? dt : -dt) / FadeSeconds, 0f, 1f);
        return Alpha;
    }

    /// <summary>Hidden at once: the hold ended or changed hands, so the next ring fades in from nothing.</summary>
    public void Reset()
    {
        on = false;
        Alpha = 0f;
    }
}
