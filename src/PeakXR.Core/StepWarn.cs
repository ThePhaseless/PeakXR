namespace PeakXR.Core;

/// <summary>
/// The step warning: a faint tick train on the off-hand controller in the last stretch before the lean's debt reaches
/// the distance that starts a step, rising toward it, so the player can pull back before a step they did not want.
/// Silent through most of the band; stops the moment the walk pushes, the debt drops back, or the caller suppresses it.
/// Every constant lives here so the haptics audit retunes one class. Called every frame; ticks at its own pace, like
/// <see cref="RampTrain"/> with much softer constants. Allocation-free.
/// </summary>
public sealed class StepWarn
{
    /// <summary>The stretch before the step that may tick (m): the walk's own band for a still head, wider than a still
    /// head's noise and the neck model's glance error.</summary>
    public const float Stretch = 0.05f;

    /// <summary>Seconds the distance must stay inside the stretch before the first tick, so a quick glance's error
    /// never starts it. Alone it let a glance held longer than this start the warning (vr.302, design 2.3 item 15), so
    /// a glance also moves the start in by <see cref="GlanceMargin"/>.</summary>
    public const float Dwell = 0.2f;

    /// <summary>How much later the warning starts while the head is turned on its neck (m): I16's allowance for a real
    /// head's glance error after H1, so the warning then starts only in the last <c>Stretch - GlanceMargin</c>.</summary>
    public const float GlanceMargin = 0.03f;

    /// <summary>How far past the stretch's start the distance must drop back before it stops (m), so a head wavering
    /// at the start does not flicker.</summary>
    public const float OffMargin = 0.02f;

    /// <summary>Length of one tick (s): the shortest pulse a controller reliably plays.</summary>
    public const float TickSeconds = 0.02f;

    /// <summary>The caller suppresses the warning while the stick moved within this many seconds: a stick walk closes
    /// the offset itself.</summary>
    public const float StickQuiet = 0.3f;

    /// <summary>The caller suppresses the warning while the neck's level room speed is over this (m/s): a room walk or
    /// a fast duck, the lean limit's walking test.</summary>
    public const float NeckWalkSpeed = 0.3f;

    /// <summary>Time the distance entered the stretch; NaN while outside it.</summary>
    private float inSince = float.NaN;
    private float last = float.NegativeInfinity;

    /// <summary>The warning is on and ticking at its own pace.</summary>
    public bool Active { get; private set; }

    /// <summary>Times it turned on (counted here, copied into the product counters by the Unity side).</summary>
    public int On { get; private set; }

    /// <summary>Times it turned off.</summary>
    public int Off { get; private set; }

    /// <summary>Ticks sent.</summary>
    public int Ticks { get; private set; }

    /// <summary>Urgency 0..1 at <paramref name="toStep"/> metres from the step: squared, so it starts barely felt and
    /// rises near the end; 1 at and past the step.</summary>
    public static float Urgency(float toStep)
    {
        float k = System.Math.Clamp(1f - toStep / Stretch, 0f, 1f);
        return k * k;
    }

    /// <summary>Seconds between ticks: 0.3 s at the stretch's start, 0.1 s at the step.</summary>
    public static float Interval(float urgency) => 0.3f - 0.2f * System.Math.Clamp(urgency, 0f, 1f);

    /// <summary>Built-in amplitude: 0.06 to 0.14 (0.03 to 0.07 felt at the default slider), under the vocabulary's
    /// RAMP floor; the reworked train for this cue is <see cref="HapticVocabulary.StepWarningRamp"/>.</summary>
    public static float Amplitude(float urgency) =>
        0.06f + 0.08f * System.Math.Clamp(urgency, 0f, 1f);

    /// <summary>The hand that feels it: the off hand, so it never competes with the dominant hand's item cues.</summary>
    public static bool HandLeft(bool leftHanded) => !leftHanded;

    /// <summary>
    /// One frame at <paramref name="now"/> with the walk <paramref name="toStep"/> metres from its next step (zero or
    /// less while it waits out its delay). <paramref name="suppressed"/> covers the stick moved within
    /// <see cref="StickQuiet"/>, the neck faster than <see cref="NeckWalkSpeed"/>, the walk blocked, suppressed or
    /// waiting out tracking loss, room-scale walking off and the setting off. While <paramref name="glancing"/> (the
    /// head turned on its neck) the warning starts only within the last <c>Stretch - GlanceMargin</c>: the dwell alone
    /// let a glance held longer than it start the warning (vr.302, design 2.3 item 15), so a glance's error cannot
    /// start it, and a real lean still warns before its step. A warning already on stops by the usual rule. True on
    /// the frame a tick goes out, with its <paramref name="amplitude"/>.
    /// </summary>
    public bool Update(
        float now,
        float toStep,
        bool suppressed,
        bool pushing,
        out float amplitude,
        bool glancing = false
    )
    {
        amplitude = 0f;
        bool quiet = suppressed || pushing;
        float startAt = glancing ? Stretch - GlanceMargin : Stretch;
        // A NaN distance reads as outside the stretch.
        if (quiet || !(toStep <= startAt))
            inSince = float.NaN;
        else if (float.IsNaN(inSince))
            inSince = now;

        if (Active && (quiet || !(toStep <= Stretch + OffMargin)))
            Stop();
        else if (!Active && now - inSince >= Dwell)
        {
            Active = true;
            On++;
            last = float.NegativeInfinity;
        }
        if (!Active)
            return false;

        // The wait is measured at the current urgency, so a rise shortens a wait already running.
        float urgency = Urgency(toStep);
        if (now - last < Interval(urgency))
            return false;
        last = now;
        Ticks++;
        amplitude = Amplitude(urgency);
        return true;
    }

    /// <summary>Stops the warning (counted as an off when it was on) and starts the dwell over.</summary>
    public void Reset()
    {
        if (Active)
            Stop();
        inSince = float.NaN;
    }

    private void Stop()
    {
        Active = false;
        Off++;
    }
}
