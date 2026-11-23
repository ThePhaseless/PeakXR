using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Tells a steady outside force from an impulse and measures the steady one's baseline velocity w, so the stance walk
/// and the pivot keep running in wind or under a friend's lean and correct only the player's own share.
/// Wind marks every physics step (<c>decomp: WindChillZone.cs:250</c>): if each mark stopped the stance for
/// 3 s, a storm would switch it off for good. Outside travel is never walked back or held back: the absorb takes only
/// the own travel along the push's heading.
/// </summary>
public sealed class OutsideShare
{
    /// <summary>Largest gap (s) between marks that still chains them into one force.</summary>
    public float SteadyGap = 0.1f;

    /// <summary>Seconds of chained marks that make a steady force.</summary>
    public float SteadySeconds = 0.5f;

    /// <summary>Seconds a mark stops the walk and the pivot when it is not a measured steady force.</summary>
    public float ImpulseSeconds = 3f;

    /// <summary>Seconds of travel with PeakXR moving nothing that w averages over.</summary>
    public float BaselineSeconds = 0.5f;

    // 0.5 s of samples at up to 1000 Hz.
    const int Capacity = 512;

    readonly float[] dts = new float[Capacity];
    readonly Vector2[] travels = new Vector2[Capacity];
    int first;
    int count;
    float lastMark = float.NegativeInfinity;
    float runStart = float.NegativeInfinity;

    /// <summary>True once w has <see cref="BaselineSeconds"/> of samples since the current force began.</summary>
    public bool HasBaseline { get; private set; }

    /// <summary>The force's baseline level velocity (m/s). Read it only while <see cref="Acting"/> (as
    /// <see cref="Drift"/>) or <see cref="Steady"/> (the baseline): it belongs to the current run of marks and is
    /// cleared when a new one begins.</summary>
    public Vector2 W { get; private set; }

    /// <summary>An outside force acted on the body at <paramref name="now"/>. A gap past
    /// <see cref="SteadyGap"/> starts a new force, with a new baseline.</summary>
    public void Mark(float now)
    {
        if (now - lastMark > SteadyGap)
        {
            runStart = now;
            count = 0;
            HasBaseline = false;
            W = Vector2.Zero;
        }
        lastMark = now;
    }

    /// <summary>Marks at least every <see cref="SteadyGap"/> for <see cref="SteadySeconds"/>, the last one still
    /// within <see cref="SteadyGap"/>.</summary>
    public bool Steady(float now) => Acting(now) && lastMark - runStart >= SteadySeconds;

    /// <summary>A marked force acts now: its last mark lies within <see cref="SteadyGap"/>.</summary>
    public bool Acting(float now) => now - lastMark <= SteadyGap;

    /// <summary>The level drift of the force acting now (<see cref="W"/>, its travel so far even before the baseline),
    /// zero with none: the <see cref="ShoveTail"/> leaves speed along it to the force.</summary>
    public Vector2 Drift(float now) => Acting(now) ? W : Vector2.Zero;

    /// <summary>A marked force acts and its w has no baseline yet: <see cref="ImpulseRule"/> already stops the walk, the
    /// pivot and the holds, and w may still lag the body, so the <see cref="ShoveTail"/> starts no shove.</summary>
    public bool Unmeasured(float now) => Acting(now) && !HasBaseline;

    /// <summary>The impulse rule (the walk and the pivot stop): within <see cref="ImpulseSeconds"/> of a mark, unless
    /// the force is steady and its baseline measured. So the first 0.5 s of a force and the 3 s after one ends count.</summary>
    public bool ImpulseRule(float now) =>
        now - lastMark <= ImpulseSeconds && !(Steady(now) && HasBaseline);

    /// <summary>Feeds one frame's level body travel (m, rigid shifts excluded). Frames in which PeakXR moves the body
    /// (a push, its coast, a pivot piece) or the stick is held freeze w; it is measured again after.</summary>
    public void Sample(float dt, Vector2 bodyTravel, bool peakXRMoving, bool stickIdle)
    {
        if (peakXRMoving || !stickIdle || dt <= 0f)
            return;
        if (count == Capacity)
        {
            first = (first + 1) % Capacity;
            count--;
        }
        int at = (first + count) % Capacity;
        dts[at] = dt;
        travels[at] = bodyTravel;
        count++;

        // Sum newest first and drop what lies past the window, so no running sum drifts.
        float time = 0f;
        Vector2 sum = Vector2.Zero;
        int kept = 0;
        while (kept < count && time < BaselineSeconds)
        {
            int i = (first + count - 1 - kept + Capacity) % Capacity;
            time += dts[i];
            sum += travels[i];
            kept++;
        }
        first = (first + count - kept) % Capacity;
        count = kept;
        // A float sum of 25 steps of 0.02 s can fall a hair short of 0.5.
        HasBaseline = time >= BaselineSeconds - 1e-4f;
        W = sum / time;
    }

    /// <summary>The player's own share of <paramref name="travel"/> for the absorb: the travel less w·dt, along
    /// <paramref name="pushHeading"/> only and never negative, so outside travel across or against the push stays in
    /// the view.</summary>
    public Vector2 OwnTravel(Vector2 travel, float dt, Vector2 pushHeading)
    {
        float length = pushHeading.Length();
        if (length < 1e-6f)
            return Vector2.Zero;
        Vector2 heading = pushHeading / length;
        return heading * MathF.Max(0f, Vector2.Dot(travel - (W * dt), heading));
    }
}

/// <summary>
/// A shove: the body's level speed less w over <see cref="Start"/> with the stick idle and PeakXR moving
/// nothing counts as outside until it stays under <see cref="Stop"/> for <see cref="SlowSeconds"/>, at most
/// <see cref="MaxSeconds"/>. A friend's shove gives one contact mark; this keeps the walk and the holds off while the
/// body still flies from it.
/// </summary>
public sealed class ShoveTail
{
    /// <summary>Speed (m/s, less w) that starts a shove.</summary>
    public float Start = 0.6f;

    /// <summary>Speed (m/s, less w) under which the body counts as slow.</summary>
    public float Stop = 0.1f;

    /// <summary>Seconds under <see cref="Stop"/> that end the shove.</summary>
    public float SlowSeconds = 0.25f;

    /// <summary>Longest shove (s). A new one needs the speed under <see cref="Start"/> first, so a long fast slide is
    /// not outside for good.</summary>
    public float MaxSeconds = 1.5f;

    bool active;
    bool armed = true;
    float startedAt;
    float slowSince = float.NaN;

    /// <summary>Steps the tail; true while the shove counts as outside. <paramref name="drift"/> is
    /// <see cref="OutsideShare.Drift"/>: speed less w along a marked force's drift is that force's own build-up, since
    /// w lags a ramping wind by over 0.6 m/s and a shove there froze w for 1.5 s (vr.305, run2-rig: steady at
    /// 2.11 s); a shove across or against it still counts. <paramref name="forceUnmeasured"/> is
    /// <see cref="OutsideShare.Unmeasured"/>: no shove starts then, since w can still lag the body under
    /// <see cref="Stop"/> and mask nothing (vr.305-wind-step: a shove at 0.6 m/s mid-ramp, steady at 2.17 s).</summary>
    public bool Update(
        float now,
        Vector2 velocity,
        Vector2 w,
        bool stickIdleHalfSecond,
        bool pushOrCoast,
        bool pieceWithinTenth,
        Vector2 drift = default,
        bool forceUnmeasured = false
    )
    {
        var excess = velocity - w;
        // shortcut: a shove along the drift is not caught while the force acts; tell it from the force's own ramp
        // (w's trend) if downwind shoves turn out to matter.
        // A drift under Stop is idle sway with no real heading, so it masks nothing.
        float driftLength = drift.Length();
        if (driftLength >= Stop)
        {
            var heading = drift / driftLength;
            excess -= heading * MathF.Max(0f, Vector2.Dot(excess, heading));
        }
        float speed = excess.Length();
        if (active)
        {
            if (speed >= Stop)
                slowSince = float.NaN;
            else if (float.IsNaN(slowSince))
                slowSince = now;
            if (now - startedAt > MaxSeconds || now - slowSince >= SlowSeconds)
                active = false;
            return active;
        }
        if (speed <= Start)
        {
            armed = true;
            return false;
        }
        // shortcut: a shove in a force's first 0.5 s is read into w if it still flies once w is measured; tell the two
        // apart if friends' shoves into a rising wind turn out to matter.
        if (armed && stickIdleHalfSecond && !pushOrCoast && !pieceWithinTenth && !forceUnmeasured)
        {
            active = true;
            armed = false;
            startedAt = now;
            slowSince = float.NaN;
        }
        return active;
    }
}
