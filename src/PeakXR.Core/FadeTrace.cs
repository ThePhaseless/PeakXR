using System;
using System.Collections.Generic;
using System.Globalization;

namespace PeakXR.Core;

/// <summary>
/// Per-frame record of a fade as the self-test saw it (issue #216): the target asked for and the alpha drawn, plus
/// whether the frame was one the fade must hide (busy) or a view jump. Steps used to read only a peak, which passes a
/// fade that went black a second late or opened while the body still lay on the sand. Times are on the caller's clock
/// (the runner uses <c>Time.unscaledTime</c>, the clock the product's fades advance on); -1 means never.
/// </summary>
public sealed class FadeTrace
{
    /// <summary>The drawn fade at or above this is black (as <see cref="FadeCut.BlackLevel"/>).</summary>
    public const float Black = 0.99f;

    /// <summary>The drawn fade and its target at or below this are clear.</summary>
    public const float Clear = 0.01f;

    private float prevTime;
    private bool prevBusy;
    private bool inRun;
    private bool runIsLongest;
    private bool runIsFirst;
    private float runStart;
    private float runSlack;

    public int Count { get; private set; }

    /// <summary>The first time the drawn fade rose above <see cref="Clear"/>.</summary>
    public float FirstRiseAt { get; private set; } = -1f;

    /// <summary>The first time the drawn fade was black.</summary>
    public float BlackAt { get; private set; } = -1f;

    /// <summary>The longest black run, end-exclusive: from its first black sample to the first sample after it that
    /// is not black, or to its last sample when the trace ends black.</summary>
    public float LongestBlack { get; private set; }

    /// <summary>The widest gap between samples in the <see cref="LongestBlack"/> run, the closing one included: how
    /// far the run's measured length can fall short of the product's hold.</summary>
    public float HoldSlack { get; private set; }

    /// <summary>The time of the last busy to not-busy edge.</summary>
    public float BusyEndAt { get; private set; } = -1f;

    /// <summary>The first time after the last black sample with both target and drawn clear; -1 when the view was
    /// never black or has not opened since.</summary>
    public float OpenAt { get; private set; } = -1f;

    /// <summary>The first time after the first black sample with both target and drawn clear; -1 when there was
    /// none. A later black does not reset it: that one may be another owner's (vr.86: rig.camera blinks at a cutscene
    /// camera cut 6 s after the run-end fade has opened).</summary>
    public float FirstOpenAt { get; private set; } = -1f;

    /// <summary>The first black run, measured as <see cref="LongestBlack"/>: the hold of the fade the trace was
    /// started for, when later blacks may be other owners' (<see cref="FadeLimits.FirstOpen"/>).</summary>
    public float FirstBlack { get; private set; }

    /// <summary>The widest gap between samples in the <see cref="FirstBlack"/> run, as <see cref="HoldSlack"/>.</summary>
    public float FirstHoldSlack { get; private set; }

    public float Peak { get; private set; }

    public float PeakTarget { get; private set; }

    public int Jumps { get; private set; }

    /// <summary>Jump frames whose drawn fade was not black.</summary>
    public int JumpsUncovered { get; private set; }

    public int BusyFrames { get; private set; }

    /// <summary>Busy frames whose drawn fade was not black.</summary>
    public int BusyUncovered { get; private set; }

    /// <summary>The lowest drawn fade on a busy frame; 1 when there was none.</summary>
    public float MinBusyDrawn { get; private set; } = 1f;

    public float EndTarget { get; private set; }

    public float EndDrawn { get; private set; }

    /// <summary>Takes one frame. Frames before the first busy one are recorded but never judged as busy.</summary>
    public void Sample(float time, float target, float drawn, bool busy, bool jump)
    {
        Peak = Math.Max(Peak, drawn);
        PeakTarget = Math.Max(PeakTarget, target);
        if (FirstRiseAt < 0f && drawn > Clear)
            FirstRiseAt = time;
        bool black = drawn >= Black;
        if (black)
        {
            if (BlackAt < 0f)
                BlackAt = time;
            if (inRun)
                runSlack = Math.Max(runSlack, time - prevTime);
            else
            {
                inRun = true;
                runIsLongest = false;
                runIsFirst = BlackAt == time;
                runStart = time;
                runSlack = 0f;
            }
            UpdateLongest(time);
            OpenAt = -1f;
        }
        else
        {
            if (inRun)
            {
                runSlack = Math.Max(runSlack, time - prevTime);
                UpdateLongest(time);
                inRun = false;
            }
            if (OpenAt < 0f && BlackAt >= 0f && target <= Clear && drawn <= Clear)
            {
                OpenAt = time;
                if (FirstOpenAt < 0f)
                    FirstOpenAt = time;
            }
        }
        if (busy)
        {
            BusyFrames++;
            MinBusyDrawn = Math.Min(MinBusyDrawn, drawn);
            if (!black)
                BusyUncovered++;
        }
        else if (prevBusy)
            BusyEndAt = time;
        if (jump)
        {
            Jumps++;
            if (!black)
                JumpsUncovered++;
        }
        EndTarget = target;
        EndDrawn = drawn;
        prevTime = time;
        prevBusy = busy;
        Count++;
    }

    private void UpdateLongest(float end)
    {
        float length = end - runStart;
        if (runIsFirst)
        {
            FirstBlack = length;
            FirstHoldSlack = runSlack;
        }
        if (!runIsLongest && length <= LongestBlack)
            return;
        runIsLongest = true;
        LongestBlack = length;
        HoldSlack = runSlack;
    }
}

/// <summary>What a fade must do after its trigger, in seconds on the trace's clock.</summary>
public struct FadeLimits
{
    /// <summary>False: the fade is off, and the view must stay (nearly) clear.</summary>
    public bool Expected;

    /// <summary>Longest from the trigger to the first black sample.</summary>
    public float CloseWithin;

    /// <summary>Shortest black hold.</summary>
    public float MinHold;

    /// <summary>Longest from the later of the busy end and the hold's end to the view open.</summary>
    public float OpenWithin;

    /// <summary>Judge <see cref="OpenWithin"/> on the first opening (<see cref="FadeTrace.FirstOpenAt"/>) and
    /// <see cref="MinHold"/> on the first black run (<see cref="FadeTrace.FirstBlack"/>), which must not open before
    /// it: for a fade whose trace runs on into other owners' fades. The view must still end open.</summary>
    public bool FirstOpen;

    /// <summary>Every jump frame must be black, and there must be one.</summary>
    public bool CoverJumps;

    /// <summary>Every busy frame must be black.</summary>
    public bool CoverBusy;
}

/// <summary>Verdict on a <see cref="FadeTrace"/> against its <see cref="FadeLimits"/>.</summary>
public static class FadeJudge
{
    /// <summary>A fade that is off may still rise this far (a vignette edge, a blink of another channel).</summary>
    public const float OffPeak = 0.05f;

    /// <summary>Null on a pass, else every failure joined by "; ". <paramref name="note"/> gives the measured numbers
    /// either way.</summary>
    public static string Judge(FadeTrace t, float triggerAt, FadeLimits lim, out string note)
    {
        note = Note(t, triggerAt);
        if (!lim.Expected)
            return t.Peak > OffPeak ? F("peak {0:0.00} with the fade off", t.Peak) : null;
        if (t.BlackAt < 0f)
            return F("never went black (peak {0:0.00})", t.Peak);
        var fails = new List<string>();
        if (t.BlackAt - triggerAt > lim.CloseWithin)
            fails.Add(
                F(
                    "black {0:0.00} s after the trigger (limit {1:0.00})",
                    t.BlackAt - triggerAt,
                    lim.CloseWithin
                )
            );
        // With FirstOpen the trace runs on into other owners' blacks: the hold is the first run's, not a later blink's.
        float held = lim.FirstOpen ? t.FirstBlack : t.LongestBlack;
        float slack = lim.FirstOpen ? t.FirstHoldSlack : t.HoldSlack;
        if (held + slack < lim.MinHold)
            fails.Add(
                F(
                    "held black {0:0.00} s (+{1:0.00} slack), under {2:0.00}",
                    held,
                    slack,
                    lim.MinHold
                )
            );
        if (lim.CoverJumps && t.Jumps == 0)
            fails.Add("no jump seen");
        else if (lim.CoverJumps && t.JumpsUncovered > 0)
            fails.Add(F("{0} of {1} jumps not black", t.JumpsUncovered, t.Jumps));
        if (lim.CoverBusy && t.BusyUncovered > 0)
            fails.Add(
                F(
                    "{0} of {1} busy frames not black (min drawn {2:0.00})",
                    t.BusyUncovered,
                    t.BusyFrames,
                    t.MinBusyDrawn
                )
            );
        if (t.OpenAt < 0f)
            fails.Add(
                F("never opened (last drawn {0:0.00}, target {1:0.00})", t.EndDrawn, t.EndTarget)
            );
        else
        {
            float from = Math.Max(t.BusyEndAt, t.BlackAt + lim.MinHold);
            float openAt = lim.FirstOpen ? t.FirstOpenAt : t.OpenAt;
            if (lim.FirstOpen && openAt < t.BlackAt + lim.MinHold - slack)
                fails.Add(
                    F("opened {0:0.00} s before the hold's end", t.BlackAt + lim.MinHold - openAt)
                );
            if (openAt - from > lim.OpenWithin)
                fails.Add(
                    F(
                        "opened {0:0.00} s after the hold and busy end (limit {1:0.00})",
                        openAt - from,
                        lim.OpenWithin
                    )
                );
        }
        return fails.Count == 0 ? null : string.Join("; ", fails);
    }

    private static string Note(FadeTrace t, float triggerAt)
    {
        var note = F("peak {0:0.00}", t.Peak);
        if (t.BlackAt >= 0f)
            note += F(
                ", black at {0:0.00} s, held {1:0.00} s (+{2:0.00})",
                t.BlackAt - triggerAt,
                t.LongestBlack,
                t.HoldSlack
            );
        if (t.BlackAt >= 0f && t.FirstBlack < t.LongestBlack)
            note += F(", first hold {0:0.00} s (+{1:0.00})", t.FirstBlack, t.FirstHoldSlack);
        if (t.FirstOpenAt >= 0f && t.FirstOpenAt < t.OpenAt)
            note += F(", first open at {0:0.00} s", t.FirstOpenAt - triggerAt);
        if (t.OpenAt >= 0f)
            note += F(", open at {0:0.00} s", t.OpenAt - triggerAt);
        if (t.Jumps > 0)
            note += F(", jumps {0} ({1} not black)", t.Jumps, t.JumpsUncovered);
        if (t.BusyFrames > 0)
            note += F(
                ", busy {0} ({1} not black, min {2:0.00})",
                t.BusyFrames,
                t.BusyUncovered,
                t.MinBusyDrawn
            );
        return note;
    }

    private static string F(string format, params object[] args) =>
        string.Format(CultureInfo.InvariantCulture, format, args);
}
