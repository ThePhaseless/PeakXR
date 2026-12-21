using System;

namespace PeakXR.Core;

/// <summary>
/// The hand reticle's depth along its aiming ray. A ray that slips off an edge has nothing to rest on but the far
/// range, and a jump there and back threw the reticle across the view (#430). A miss keeps the last depth for
/// <see cref="Hold"/>, so a hand trembling on a silhouette leaves the reticle where it was, then eases out to the
/// range; the first hit after an ease-out eases back in. That ease-in closes the gap it started with at
/// <see cref="Rate"/> whatever the target does meanwhile, so it lands within about 0.5 s (at 30 fps and up) on a
/// surface that moves too, and a target that jumps pulls the depth toward it, never past it. A hit after a hit lands
/// at once, so a real far target never lags. Only the depth is eased: the reticle stays on the ray.
/// </summary>
public sealed class ReticleDepth
{
    /// <summary>Seconds a miss keeps the last depth before it eases out: longer than a tremble across an edge.</summary>
    public const float Hold = 0.12f;

    /// <summary>Share of the gap (the log of depth over target) closed per second (<see cref="ExpSmooth"/>): with the
    /// hold, 4 m to 39 m in about 0.5 s at 90 Hz.</summary>
    public const float Rate = 12f;

    /// <summary>Longest frame the ease counts, seconds, so a hitch cannot carry the depth across in one step.</summary>
    public const float MaxStep = 1f / 30f;

    /// <summary>The ease ends once the gap is this small: the depth is within 1 % of the target.</summary>
    private const float Landed = 0.01f;

    private bool easing;
    private bool easedHit;
    private float missed;
    private float gap;

    /// <summary>Metres along the ray; 0 before the first update and after a reset.</summary>
    public float Depth { get; private set; }

    /// <summary>The reticle was hidden or fed its point: the next update starts at its own depth.</summary>
    public void Reset() => Depth = 0f;

    /// <summary>One frame: <paramref name="target"/> is the hit's distance, or the far range on a miss.</summary>
    public float Update(bool hit, float target, float dt)
    {
        // No depth yet, or none to ease to (a hit at the ray's own origin): start over at the target.
        if (Depth <= 0f || target <= 0f)
        {
            easing = !hit;
            easedHit = false;
            missed = hit ? 0f : Hold;
            return Depth = target;
        }
        if (hit)
        {
            missed = 0f;
            if (!easing)
                return Depth = target;
        }
        else
        {
            missed = MathF.Min(missed + dt, Hold);
            if (missed < Hold)
                return Depth;
            easing = true;
        }
        // The reticle is posed twice a frame, the second time with no time passed: nothing eases.
        if (dt <= 0f)
            return Depth;
        float off = MathF.Log(Depth / target);
        // A miss, and the first hit after one, measure the gap from where the depth stands. Later hits only shrink the
        // gap they were handed, so a target that keeps moving cannot keep the ease alive.
        if (!hit || !easedHit)
            gap = MathF.Abs(off);
        easedHit = hit;
        gap *= 1f - ExpSmooth.Factor(Rate, MathF.Min(dt, MaxStep));
        if (gap <= Landed)
        {
            easing = !hit;
            easedHit = false;
            return Depth = target;
        }
        return Depth = target * MathF.Exp(Math.Clamp(off, -gap, gap));
    }
}
