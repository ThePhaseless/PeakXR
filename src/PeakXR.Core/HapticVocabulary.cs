using System;

namespace PeakXR.Core;

/// <summary>
/// The six haptic patterns every PeakXR vibration is built from, so each one means one thing and none relies on
/// amplitude alone (Quest Touch renders the low end poorly). Values are felt amplitudes at the default slider
/// (<c>Interaction.HapticStrength</c> 1); <c>Haptics.Play</c> multiplies them by the slider and applies
/// <see cref="Bound"/> to every pulse.
/// <list type="table">
/// <listheader><term>Pattern</term><description>Meaning, shape, default priority</description></listheader>
/// <item><term>TICK</term><description>"here", a detent, a light notice: 1 × 25 ms at 0.2. Cue.</description></item>
/// <item><term>THUNK</term><description>"got it", done, hit a stop: 1 × 50 ms at 0.4 (<see cref="EndStop"/> 0.45 ×
/// 35 ms). Cue.</description></item>
/// <item><term>DENY / SLIP</term><description>"no" / "lost hold": DENY three pulses 70 ms apart at 0.5 × 30 ms;
/// SLIP one long fading buzz, five 50 ms pulses 45 ms apart fading 0.5 to 0.22 (0.23 s); once per attempt.
/// Alert.</description></item>
/// <item><term>RAMP</term><description>"keep going": <see cref="RampTrain"/>, 25 ms ticks speeding up from 0.2 to
/// 0.1 s apart, 0.12 to 0.25. Cue, no duck tail.</description></item>
/// <item><term>ALARM</term><description>"harm soon": <see cref="AlarmTrain"/> lub-dub pairs, or one
/// <see cref="AlarmPair"/>. Alert.</description></item>
/// <item><term>RUMBLE</term><description>"the world pushes on you": continuous and eased at Environment (no floor),
/// or one onset burst of at most <see cref="MaxBurst"/> at Cue (<see cref="Rumble"/>).</description></item>
/// </list>
/// <para>Step-warning contract (stance track): <see cref="StepWarningRamp"/> gives the train; play each tick with
/// <c>Haptics.Play(VRInput.OffHandLeft, pulse, HapticPriority.Cue, duckTail: false)</c>. At Cue,
/// <c>HapticDetail</c> Essential keeps it.</para>
/// </summary>
public static class HapticVocabulary
{
    /// <summary>The weakest named one-shot pattern, felt: under about 0.15 Quest Touch often renders nothing.</summary>
    public const float Floor = 0.15f;

    /// <summary>Any nonzero pulse is lifted to this (but Environment); only RAMP ticks may start below
    /// <see cref="Floor"/>, since the train carries their meaning.</summary>
    public const float RampFloor = 0.12f;

    /// <summary>The strongest felt amplitude: a refusal. Nothing, UI ticks included, is felt harder.</summary>
    public const float Ceiling = 0.5f;

    /// <summary>The shortest pulse (but Environment): shorter ones come out differently per streaming app.</summary>
    public const float MinSeconds = 0.025f;

    /// <summary>The longest one-shot RUMBLE burst.</summary>
    public const float MaxBurst = 0.5f;

    private const float ThunkFelt = 0.4f;

    public static readonly HapticPulse Tick = new(0f, 0.2f, 0.025f);

    /// <summary>Hard and short, like a knob hitting its stop: heavier than a <see cref="Thunk"/>.</summary>
    public static readonly HapticPulse EndStop = new(0f, 0.45f, 0.035f);

    public static readonly HapticPulse[] Deny =
    {
        new(0f, 0.5f, 0.03f),
        new(0.07f, 0.5f, 0.03f),
        new(0.14f, 0.5f, 0.03f),
    };

    /// <summary>Overlapping on purpose: an OpenXR impulse replaces the one playing, so the pulses run together into
    /// one buzz that fades, unlike DENY's three knocks (#172).</summary>
    public static readonly HapticPulse[] Slip =
    {
        new(0f, 0.5f, 0.05f),
        new(0.045f, 0.43f, 0.05f),
        new(0.09f, 0.36f, 0.05f),
        new(0.135f, 0.29f, 0.05f),
        new(0.18f, 0.22f, 0.05f),
    };

    /// <summary>A THUNK at <paramref name="felt"/> (clamped to <see cref="Floor"/>..<see cref="Ceiling"/>), 50 ms.</summary>
    public static HapticPulse Thunk(float felt = ThunkFelt) =>
        new(0f, Math.Clamp(felt, Floor, Ceiling), 0.05f);

    /// <summary>A one-shot RUMBLE burst: <paramref name="felt"/> clamped to <see cref="Floor"/>..<see cref="Ceiling"/>,
    /// <paramref name="seconds"/> to <see cref="MinSeconds"/>..<see cref="MaxBurst"/>.</summary>
    public static HapticPulse Rumble(float felt, float seconds) =>
        new(0f, Math.Clamp(felt, Floor, Ceiling), Math.Clamp(seconds, MinSeconds, MaxBurst));

    /// <summary>The chute opening: a RUMBLE tug on the off hand, like the harness catching.</summary>
    public static readonly HapticPulse ChuteTug = Rumble(0.4f, 0.15f);

    /// <summary>The tug goes at Alert and holds the hand for its length: at Cue a falling alarm pulse still playing
    /// dropped it (vr.215), and a player must feel the chute open. The alarm train yields while the hand is held.</summary>
    public const HapticPriority ChuteTugPriority = HapticPriority.Alert;

    /// <summary>One ALARM lub-dub: 30 ms each, the dub <see cref="AlarmTrain.DubDelay"/> after the lub, at
    /// <see cref="AlarmTrain.Amplitude"/>. Allocates; for one-shots (a sting, a hazard grab), not per frame.</summary>
    public static HapticPulse[] AlarmPair(float urgency = 1f)
    {
        float a = AlarmTrain.Amplitude(urgency);
        return new HapticPulse[]
        {
            new(0f, a, AlarmTrain.Seconds),
            new(AlarmTrain.DubDelay, a, AlarmTrain.Seconds),
        };
    }

    /// <summary>The stance track's step warning: a RAMP from 0.12 to 0.22 felt, 30 ms ticks, 0.3 s to 0.1 s apart.</summary>
    public static RampTrain StepWarningRamp() => new(0.12f, 0.22f, 0.03f, 0.3f, 0.1f);

    /// <summary>
    /// <paramref name="pulse"/> as it may go out at <paramref name="priority"/>: capped at <see cref="Ceiling"/>; a
    /// nonzero one lifted to <see cref="RampFloor"/> and at least <see cref="MinSeconds"/> long, except Environment
    /// (the continuous rumble fades in from 0). NaN or below zero is silence.
    /// </summary>
    public static HapticPulse Bound(HapticPulse pulse, HapticPriority priority)
    {
        float a = pulse.Amplitude > 0f ? Math.Min(pulse.Amplitude, Ceiling) : 0f;
        float s = pulse.Seconds;
        if (priority != HapticPriority.Environment && a > 0f)
        {
            a = Math.Max(a, RampFloor);
            s = Math.Max(s, MinSeconds);
        }
        return new HapticPulse(pulse.At, a, s);
    }
}

/// <summary>
/// RAMP: while something fills (a hold, a pull, a countdown), a tick that comes faster and stronger toward done.
/// Called every frame; ticks at its own pace, the wait measured at the current fraction. Allocation-free.
/// </summary>
public sealed class RampTrain
{
    private readonly float from;
    private readonly float to;
    private readonly float seconds;
    private readonly float slowInterval;
    private readonly float fastInterval;
    private float last = float.NegativeInfinity;

    public RampTrain(
        float from = 0.12f,
        float to = 0.25f,
        float seconds = 0.025f,
        float slowInterval = 0.2f,
        float fastInterval = 0.1f
    )
    {
        this.from = from;
        this.to = to;
        this.seconds = seconds;
        this.slowInterval = slowInterval;
        this.fastInterval = fastInterval;
    }

    /// <summary>A tick is due at <paramref name="now"/> for <paramref name="fraction"/> done (0..1, clamped).</summary>
    public bool TryTick(float now, float fraction, out HapticPulse pulse)
    {
        float f = Math.Clamp(fraction, 0f, 1f);
        pulse = default;
        if (now - last < slowInterval + (fastInterval - slowInterval) * f)
            return false;
        last = now;
        pulse = new HapticPulse(0f, from + (to - from) * f, seconds);
        return true;
    }

    /// <summary>The next call ticks at once.</summary>
    public void Reset() => last = float.NegativeInfinity;
}

/// <summary>
/// ALARM: "harm soon" as lub-dub pairs, the dub <see cref="DubDelay"/> after the lub, pairs closer and stronger as
/// urgency (0..1) rises. A pair rhythm, so it never reads as a RAMP (single ticks) or a DENY (a triple). Called
/// every frame; returns the lub when a pair is due and the dub when it is due. Allocation-free.
/// </summary>
public sealed class AlarmTrain
{
    public const float Seconds = 0.03f;
    public const float DubDelay = 0.14f;

    private float lubAt = float.NegativeInfinity;
    private float dubAmplitude;
    private bool dubDue;

    /// <summary>Seconds between pairs: 0.8 s far off, 0.25 s imminent.</summary>
    public static float Interval(float urgency) => 0.8f - 0.55f * Math.Clamp(urgency, 0f, 1f);

    /// <summary>Felt amplitude: 0.35 far off, 0.5 imminent.</summary>
    public static float Amplitude(float urgency) => 0.35f + 0.15f * Math.Clamp(urgency, 0f, 1f);

    public bool TryTick(float now, float urgency, out HapticPulse pulse)
    {
        pulse = default;
        // A stream that stopped between lub and dub drops the dub, so the next episode opens with a clean pair.
        if (dubDue && now - lubAt > DubDelay + 0.1f)
            dubDue = false;
        if (dubDue && now - lubAt >= DubDelay)
        {
            dubDue = false;
            pulse = new HapticPulse(0f, dubAmplitude, Seconds);
            return true;
        }
        if (now - lubAt < Interval(urgency))
            return false;
        lubAt = now;
        dubAmplitude = Amplitude(urgency);
        dubDue = true;
        pulse = new HapticPulse(0f, dubAmplitude, Seconds);
        return true;
    }

    /// <summary>The next call starts a fresh pair.</summary>
    public void Reset()
    {
        lubAt = float.NegativeInfinity;
        dubDue = false;
    }
}

/// <summary>
/// True at the onset of a stream of calls only: the first call after <see cref="Quiet"/> seconds without one (or
/// ever). A cue the game repeats every frame (a grasp) is felt once per stream.
/// </summary>
public sealed class OnsetGate
{
    private float last = float.NegativeInfinity;

    public OnsetGate(float quiet) => Quiet = quiet;

    public float Quiet { get; }

    public bool Hit(float now)
    {
        bool onset = now - last >= Quiet;
        last = now;
        return onset;
    }
}

/// <summary>Which hand carries a one-hand cue for a two-hand context (climbing grips).</summary>
public static class HandPick
{
    /// <summary>The off hand if it qualifies, else the one that does; the off hand when neither does. True is left.</summary>
    public static bool One(bool leftOk, bool rightOk, bool offLeft)
    {
        bool offOk = offLeft ? leftOk : rightOk;
        bool otherOk = offLeft ? rightOk : leftOk;
        return offOk || !otherOk ? offLeft : !offLeft;
    }
}
