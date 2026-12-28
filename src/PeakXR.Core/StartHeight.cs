using System;

namespace PeakXR.Core;

public enum StartHeightPhase : byte
{
    Off,
    Waiting,
    Prompt,
    Measuring,
}

public enum StartHeightEvent : byte
{
    None,
    Measured,
    Skipped,
    Retry,
}

/// <summary>
/// The height check at each VR start. One frame's head height stood for the whole session and a VR restart kept it,
/// so a slouched first frame sized the world for a shorter player until the next recenter (#426, #456). Each VR start
/// now asks: once the player stands idle and looks level the prompt goes up and takes both triggers; the dominant
/// one's pull says "I am standing straight now" and <see cref="StandingEye"/> measures the stand that follows, the
/// other one's skips. Allocation-free.
/// </summary>
public sealed class StartHeight
{
    /// <summary>Standing still this long before the prompt goes up.</summary>
    public const float ReadySeconds = 0.75f;

    /// <summary>Busy or looking away this long while present: say so once.</summary>
    public const float WaitNoticeSeconds = 3f;

    /// <summary>After the pull without a still stand this long: back to the prompt.</summary>
    public const float MeasureSeconds = 6f;

    /// <summary>Looking ahead: a pitched head lowers the eyes, and the prompt stands ahead of a level look.</summary>
    public const float MaxPitchDegrees = 20f;

    /// <summary>A pull, as the rebind prompt reads one.</summary>
    public const float PullAt = 0.55f;

    /// <summary>Under this a trigger is at rest.</summary>
    public const float RestAt = 0.2f;

    private readonly StandingEye sampler = new();
    private float readyFor;
    private float blockedFor;
    private float measureFor;
    private bool confirmArmed;
    private bool skipArmed;
    private bool held;
    private bool noticed;

    public StartHeightPhase Phase { get; private set; }

    public bool Pending => Phase != StartHeightPhase.Off;

    /// <summary>Prompt or Measuring, and after either until both triggers rest.</summary>
    public bool TakesTriggers { get; private set; }

    public bool WaitNoticeDue { get; private set; }

    /// <summary>The prompt is up again because the last measure found no still stand.</summary>
    public bool Retrying { get; private set; }

    /// <summary>0..1 of the stand being measured.</summary>
    public float Progress { get; private set; }

    /// <summary>Median head height of the last measure; NaN before any.</summary>
    public float Value { get; private set; } = float.NaN;

    public StartHeightEvent Last { get; private set; }

    /// <summary>VR started. <see cref="Value"/> and <see cref="Last"/> stay.</summary>
    public void Arm()
    {
        Phase = StartHeightPhase.Waiting;
        readyFor = blockedFor = measureFor = 0f;
        noticed = Retrying = held = false;
        TakesTriggers = WaitNoticeDue = false;
        Progress = 0f;
        sampler.Reset();
    }

    /// <summary>VR stopped, a recenter of the player's took the height, or the setting turned off. The triggers still
    /// held stay taken until they rest.</summary>
    public void Cancel()
    {
        Phase = StartHeightPhase.Off;
        Progress = 0f;
        Retrying = false;
        WaitNoticeDue = false;
    }

    /// <summary>The waiting notice was shown.</summary>
    public void WaitNoticed()
    {
        noticed = true;
        WaitNoticeDue = false;
    }

    /// <summary>One frame.</summary>
    /// <param name="present">There is a body and the player can be told (headset on, view on the body, conscious, no
    /// menu, no training island); only such frames count toward the waiting notice.</param>
    /// <param name="ready">The player stands idle and can see and answer the prompt; false hides a prompt that is
    /// up.</param>
    /// <param name="clear">No blink is running or due; it only delays the prompt going up.</param>
    /// <param name="confirm">The dominant hand's trigger, 0..1.</param>
    /// <param name="skip">The off hand's trigger, 0..1.</param>
    /// <param name="headY">Tracking-space head height.</param>
    /// <param name="pitchDegrees">Head pitch from level, either sign.</param>
    public StartHeightEvent Update(
        bool present,
        bool ready,
        bool clear,
        float confirm,
        float skip,
        float headY,
        float pitchDegrees,
        float now,
        float dt
    )
    {
        bool rest = confirm < RestAt && skip < RestAt;
        bool level = MathF.Abs(pitchDegrees) <= MaxPitchDegrees; // false for NaN
        var e = StartHeightEvent.None;
        switch (Phase)
        {
            case StartHeightPhase.Waiting:
                // Busy or not looking level is said once. A blink on its way (clear) or a held trigger only delays: a
                // player standing still must not be told to stand still.
                if (present && (!ready || !level))
                    blockedFor += dt;
                // Level here, so a prompt never goes up outside the cone that hides it.
                readyFor = ready && clear && level && rest ? readyFor + dt : 0f;
                if (readyFor >= ReadySeconds)
                    EnterPrompt(confirm, skip);
                break;
            case StartHeightPhase.Prompt:
                if (!ready)
                    EnterWaiting();
                else if (skipArmed && skip >= PullAt)
                    e = End(StartHeightEvent.Skipped);
                else if (confirmArmed && confirm >= PullAt)
                {
                    sampler.Reset();
                    measureFor = 0f;
                    Retrying = false;
                    Phase = StartHeightPhase.Measuring;
                }
                else
                {
                    confirmArmed |= confirm < RestAt;
                    skipArmed |= skip < RestAt;
                }
                break;
            case StartHeightPhase.Measuring:
                e = Measure(ready, confirm, skip, headY, level, now, dt);
                break;
        }
        // The release latch: once taken, the triggers stay taken until both rest, whatever ended the take (a measure,
        // a skip, a hide, a cancel). The game never gets a pull that was begun against the prompt.
        bool taking = Phase is StartHeightPhase.Prompt or StartHeightPhase.Measuring;
        if (taking)
            held = true;
        else if (rest)
            held = false;
        TakesTriggers = taking || held;
        WaitNoticeDue =
            Phase == StartHeightPhase.Waiting && !noticed && blockedFor >= WaitNoticeSeconds;
        return e;
    }

    private StartHeightEvent Measure(
        bool ready,
        float confirm,
        float skip,
        float headY,
        bool level,
        float now,
        float dt
    )
    {
        if (!ready)
        {
            EnterWaiting();
            return StartHeightEvent.None;
        }
        skipArmed |= skip < RestAt;
        if (skipArmed && skip >= PullAt)
            return End(StartHeightEvent.Skipped);
        measureFor += dt;
        if (sampler.Update(level && float.IsFinite(headY), headY, now))
        {
            Value = sampler.Value;
            return End(StartHeightEvent.Measured);
        }
        if (measureFor >= MeasureSeconds)
        {
            // A confirm still held from the pull counts again only once it has been let go.
            EnterPrompt(confirm, skip);
            Retrying = true;
            return StartHeightEvent.Retry;
        }
        Progress = sampler.Progress(now);
        return StartHeightEvent.None;
    }

    /// <summary>The measured head height <paramref name="value"/> asks for another height offset than
    /// <paramref name="offsetNow"/>, by more than <see cref="StandingEye.Deadband"/>.</summary>
    public static bool Changes(
        float value,
        bool floorTracking,
        HeightMode mode,
        bool worn,
        float offsetNow
    ) =>
        MathF.Abs(RigMath.HeightOffset(floorTracking, mode, value, worn) - offsetNow)
        > StandingEye.Deadband;

    /// <summary>A trigger counts only once it has been at rest with the prompt up.</summary>
    private void EnterPrompt(float confirm, float skip)
    {
        Phase = StartHeightPhase.Prompt;
        confirmArmed = confirm < RestAt;
        skipArmed = skip < RestAt;
        Progress = 0f;
    }

    private void EnterWaiting()
    {
        Phase = StartHeightPhase.Waiting;
        readyFor = 0f;
        Progress = 0f;
        Retrying = false;
    }

    private StartHeightEvent End(StartHeightEvent e)
    {
        Phase = StartHeightPhase.Off;
        Progress = 0f;
        Retrying = false;
        Last = e;
        return e;
    }
}
