using System;

namespace PeakXR.Core;

/// <summary>
/// When the last picture is due in the headset again: Unity's next frame is later than twice its usual interval, and
/// the frame it is drawing now has had a usual interval of its own. Without the second rule a runtime that itself holds
/// frames back (SteamVR's dashboard, a few a second) would make every frame count as late. Times in ms.
/// </summary>
public sealed class FrameWatch
{
    /// <summary>The lowest factor that left ordinary late frames alone (1.5 failed vr.231). SteamVR starts its own fade
    /// after 2.5 frames (openvr.h, Compositor_CumulativeStats), so a stall can still begin with a trace of it.</summary>
    public const double LateFactor = 2;

    public const double LongestTypicalMs = 50;

    double _typical;
    double _last;
    double _started;

    public FrameWatch() => Reset();

    public void Reset()
    {
        _typical = LongestTypicalMs;
        _last = _started = double.PositiveInfinity;
    }

    /// <summary>The runtime let Unity begin a frame.</summary>
    public void Started(double nowMs) => _started = nowMs;

    /// <summary>Unity's own frame went out.</summary>
    public void Submitted(double nowMs)
    {
        if (!double.IsInfinity(_last))
            _typical += (Math.Min(LongestTypicalMs, nowMs - _last) - _typical) / 16;
        _last = _started = nowMs;
    }

    /// <summary>Not positive once the picture is due; infinite before Unity's first frame.</summary>
    public double DueInMs(double nowMs) =>
        Math.Max(_last + LateFactor * _typical, _started + _typical) - nowMs;
}
