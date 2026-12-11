using System;

namespace PeakXR.Core;

/// <summary>
/// The stance judges' <c>I1-view-ground</c> clause (#107): while the player stands still, the view's artificial
/// vertical step less the step of the ground under a probe pinned at the baseline sums to a range that stays within
/// <c>limit</c>. A probe that stays put cannot jump as the feet shift, so a range here is the view moving over flat
/// ground (the view still riding the hip) or the ground under the stand changing, not the mid-feet ray's noise.
/// Frames while walking (a stance walk walks, is owed, or its reached ground is still being followed) and frames with the feet past <see cref="MaxFeetFromPin"/> from the
/// pin are skipped: those move the view on purpose or measure another patch of ground.
/// </summary>
public sealed class StillViewGround
{
    /// <summary>Feet farther than this (m, level) from the pin read another patch of ground: past vr.273's 0.30 m step
    /// back with margin.</summary>
    public const float MaxFeetFromPin = 0.5f;

    float sum;
    float min;
    float max;

    /// <summary>The pin is set: frames count from <see cref="Pin"/> until <see cref="Clear"/>.</summary>
    public bool Pinned { get; private set; }

    /// <summary>Frames summed since the pin.</summary>
    public int Frames { get; private set; }

    /// <summary>The running sum's range since the pin (m).</summary>
    public float Range => max - min;

    /// <summary>Starts counting at this frame: the sum, its range and the frames restart.</summary>
    public void Pin()
    {
        sum = min = max = 0f;
        Frames = 0;
        Pinned = true;
    }

    /// <summary>Forgets the pin (a new session): nothing counts until the next <see cref="Pin"/>.</summary>
    public void Clear()
    {
        Pin();
        Pinned = false;
    }

    /// <summary>One frame: <paramref name="viewStepY"/> is the view's artificial vertical step, <paramref
    /// name="fixedGroundStepY"/> the pinned probe's ground step and <paramref name="feetFromPin"/> the feet's level
    /// distance from the pin (m).</summary>
    public void Add(float viewStepY, float fixedGroundStepY, bool walking, float feetFromPin)
    {
        if (!Pinned || walking || !(feetFromPin <= MaxFeetFromPin))
            return;
        sum += viewStepY - fixedGroundStepY;
        min = MathF.Min(min, sum);
        max = MathF.Max(max, sum);
        Frames++;
    }

    /// <summary>Passes when at least <paramref name="minFrames"/> still frames were measured and their range stays
    /// within <paramref name="limit"/> (m); fewer frames fail as not measured.</summary>
    public static bool Judge(float range, int frames, float limit = 0.03f, int minFrames = 60) =>
        frames >= minFrames && range <= limit;
}
