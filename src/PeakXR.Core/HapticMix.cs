using System;

namespace PeakXR.Core;

/// <summary>
/// How much a pulse matters when two want the same hand: an OpenXR impulse replaces the one playing, so without an
/// order a wind gust could cut a refusal's triple tick in half.
/// </summary>
public enum HapticPriority : byte
{
    /// <summary>The continuous environment rumble (fire, wind): under everything, even ambient beats,
    /// and resumes as soon as they end.</summary>
    Environment,

    /// <summary>Background feel: wind gusts, warmth. Ducks under everything else.</summary>
    Ambient,

    /// <summary>Feedback on what the hand did: contact, progress, a grab, a use.</summary>
    Cue,

    /// <summary>A refusal or a danger warning: never cut by anything lower.</summary>
    Alert,
}

/// <summary><c>Interaction.HapticDetail</c>: Essential keeps only what the hand did and what it must know (cues,
/// refusals, danger), for players who find constant background feel tiring or overwhelming.</summary>
public enum HapticDetail
{
    Essential,
    Full,
}

/// <summary>
/// The one strength slider (<c>Interaction.HapticStrength</c>) for every vibration. Amplitudes are felt values at
/// the default (1), as <see cref="HapticVocabulary"/> gives them, and the slider multiplies them with no hidden
/// scale.
/// </summary>
public static class HapticScale
{
    public const float DefaultStrength = 1f;
    public const float OldDefaultStrength = 0.5f;

    /// <summary>Top of the slider: twice the default, so the old maximum (1 on the old scale) stays reachable.</summary>
    public const float MaxStrength = 2f;

    /// <summary>A pulse of <paramref name="priority"/> plays at this <see cref="HapticDetail"/>: Essential drops the
    /// Ambient feel (wind gusts, warmth).</summary>
    public static bool Plays(HapticDetail detail, HapticPriority priority) =>
        detail == HapticDetail.Full || priority > HapticPriority.Ambient;

    /// <summary>The impulse amplitude sent for <paramref name="felt"/> at slider <paramref name="strength"/>.</summary>
    public static float Felt(float felt, float strength) => Math.Clamp(felt * strength, 0f, 1f);
}

/// <summary>
/// A steady background rumble (warm palms at a fire) made of overlapping impulses: each one outlasts the next
/// refresh, and an OpenXR impulse replaces the one playing, so the hand feels one even buzz with no gaps. A 0.3 s
/// impulse every 0.5 s was felt as pulsing (tester, warming hands at a campfire).
/// </summary>
public static class SteadyRumble
{
    /// <summary>Seconds between impulses.</summary>
    public const float Refresh = 0.1f;

    /// <summary>Length of each impulse: past the next refresh, with room for a late frame.</summary>
    public const float Seconds = 0.2f;
}

/// <summary>
/// One hand's haptic channel: which pulse plays now, until when, at what priority. A pulse of lower priority than
/// the one still playing is dropped; ambient feel also waits <see cref="DuckTail"/> after any cue but a hold's
/// progress ticks, so the cue reads alone. A pattern (the refusal triple) holds the channel for its whole length with <see cref="Hold"/>, gaps
/// included. Plain fields: allocation-free.
/// </summary>
public struct HapticChannel
{
    /// <summary>Seconds after a cue or alert ends during which ambient feel stays quiet.</summary>
    public const float DuckTail = 0.1f;

    private float until;
    private HapticPriority priority;
    private bool tailed;
    private float heldUntil;

    /// <summary>A pattern taken with <see cref="Hold"/> (the refusal triple) is still running at
    /// <paramref name="now"/>. A repeating pulse of the same priority (the climb stamina beat at Alert) checks it and
    /// yields, since an equal priority would otherwise cut the pattern.</summary>
    public readonly bool Held(float now) => now < heldUntil;

    /// <summary>
    /// Whether a pulse of <paramref name="p"/> lasting <paramref name="seconds"/> may go out at
    /// <paramref name="now"/>; when it may, it takes the channel.
    /// </summary>
    /// <param name="duckTail">False for a pulse that repeats faster than the tail (a hold's progress ticks): it
    /// leaves no tail, or the background would never come back between ticks.</param>
    public bool Allow(HapticPriority p, float now, float seconds, bool duckTail = true)
    {
        float tail =
            p <= HapticPriority.Ambient && priority > HapticPriority.Ambient && tailed
                ? DuckTail
                : 0f;
        if (now < until + tail && p < priority)
            return false;
        Take(p, now, seconds, duckTail);
        return true;
    }

    /// <summary>Reserves the channel for <paramref name="seconds"/> at <paramref name="p"/> (a pattern's length)
    /// without sending anything. Ignored while a higher priority is still playing.</summary>
    public void Hold(HapticPriority p, float now, float seconds)
    {
        if (now < until && p < priority)
            return;
        Take(p, now, seconds, true);
        heldUntil = now + Math.Max(seconds, 0f);
    }

    private void Take(HapticPriority p, float now, float seconds, bool tail)
    {
        float end = now + Math.Max(seconds, 0f);
        // The same priority keeps a later end (a held pattern's own pulses) and any tail it asked for; a new priority
        // or a free channel starts over.
        bool same = now < until && p == priority;
        until = same ? Math.Max(until, end) : end;
        tailed = same ? tailed || tail : tail;
        priority = p;
    }
}

/// <summary>
/// One hand's pulse for this frame: every send in a frame lands here and only the winner reaches the runtime at
/// the frame's flush, since two impulses in one frame either cut each other or queue (#172). A later pulse of equal
/// or higher priority replaces the pending one; a lower one is ignored. Either way the loser is a pulse that will
/// never reach the runtime, at any priority, and <c>Haptics.Dropped</c> counts it. A pending pulse stays due for one
/// more frame (a send after the flush goes out on the next one), then goes stale. Plain fields: allocation-free.
/// </summary>
public struct HapticFrame
{
    private bool pending;
    private int frame;
    private HapticPriority priority;
    private float amplitude;
    private float seconds;

    /// <summary>The priority of the pulse the last <see cref="Take"/> returned (or of the pending one).</summary>
    public readonly HapticPriority Priority => priority;

    /// <summary>Offers a pulse sent on <paramref name="now"/> (a frame count). Returns whether a pulse still due was
    /// lost: the pending one was replaced, or this one was lower and ignored.</summary>
    public bool Offer(HapticPriority p, float amp, float sec, int now)
    {
        bool due = Due(now);
        if (due && p < priority)
            return true;
        pending = true;
        frame = now;
        priority = p;
        amplitude = amp;
        seconds = sec;
        return due;
    }

    /// <summary>The pulse to send at <paramref name="now"/>'s flush, if one is due; empties the slot either way.</summary>
    public bool Take(int now, out float amp, out float sec)
    {
        bool due = Due(now);
        amp = amplitude;
        sec = seconds;
        pending = false;
        return due;
    }

    private readonly bool Due(int now) => pending && now - frame <= 1;
}
