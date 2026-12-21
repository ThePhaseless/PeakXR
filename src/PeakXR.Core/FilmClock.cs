using System;
using System.Globalization;

namespace PeakXR.Core;

/// <summary>
/// When the self-test's step film (<c>-peakxr-film</c>) takes its next frame: on a fixed grid at the asked rate, so a
/// fast game loop does not film every frame, and after a stall one frame and the grid again from there, never a burst
/// of catch-up frames. A frame due while earlier ones are still being read back or encoded is skipped, so a slow disk
/// cannot pile up buffers. Each frame keeps its own capture time, so the video plays in real time whatever was lost.
/// </summary>
public sealed class FilmClock
{
    public const float DefaultFps = 15f;
    public const float MaxFps = 30f;

    /// <summary>The views a film can take: the witness camera's front and side, or the left eye as rendered.</summary>
    public static readonly string[] Views = { "front", "side", "eye" };

    readonly float start;
    readonly float interval;
    readonly float length;
    float next;

    public FilmClock(float start, float fps, float maxSeconds)
    {
        this.start = start;
        interval = 1f / fps;
        length = maxSeconds;
        next = start;
    }

    public int Frames { get; private set; }

    /// <summary>Frames due while earlier ones were still in flight.</summary>
    public int Skipped { get; private set; }

    /// <summary>Set once the film reached its length; nothing is due after it.</summary>
    public bool Capped { get; private set; }

    /// <summary>Asked once per frame: whether to take this one. <paramref name="busy"/>: earlier frames still in
    /// flight.</summary>
    public bool Due(float now, bool busy)
    {
        if (Capped)
            return false;
        if (now - start >= length)
        {
            Capped = true;
            return false;
        }
        if (now < next)
            return false;
        next += interval;
        if (next <= now)
            next = now + interval;
        if (busy)
        {
            Skipped++;
            return false;
        }
        Frames++;
        return true;
    }

    public static bool TryParseView(string spec, out string view, out string error)
    {
        view = Array.IndexOf(Views, spec) >= 0 ? spec : null;
        error = view == null ? $"view '{spec}' is not one of {string.Join(", ", Views)}" : null;
        return view != null;
    }

    public static bool TryParseFps(string spec, out float fps, out string error)
    {
        if (
            float.TryParse(spec, NumberStyles.Float, CultureInfo.InvariantCulture, out fps)
            && fps >= 1f
            && fps <= MaxFps
        )
        {
            error = null;
            return true;
        }
        fps = 0f;
        error = $"'{spec}' is not a frame rate from 1 to {MaxFps:0}";
        return false;
    }
}
