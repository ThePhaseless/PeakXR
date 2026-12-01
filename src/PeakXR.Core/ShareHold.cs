using System;

namespace PeakXR.Core;

/// <summary>
/// The front-turn share a held book shows (#221): kept as measured before an open while its covers move, then eased
/// to the share measured once they settle over <see cref="EaseSeconds"/>. A re-measure the moment the covers stopped
/// swung the open spread's middle, about 0.5 m from the fist, up to 0.18 m in the hand in one frame. A pure function
/// of time, so a pose read several times a frame shows the same share each time.
/// </summary>
public struct ShareHold
{
    /// <summary>How long a new share takes to show in full, seconds.</summary>
    public const float EaseSeconds = 0.3f;

    float from;
    float to;
    float since;

    /// <summary>A share was set since the last <see cref="Reset"/>.</summary>
    public bool Has { readonly get; private set; }

    /// <summary>The share being eased to (the last one set).</summary>
    public readonly float Target => to;

    /// <summary>Whether to measure a share now: none yet, or the measured inputs changed while the covers are
    /// still. While they move the share measured before stands.</summary>
    public readonly bool Remeasure(bool moving, bool changed) => !Has || (changed && !moving);

    /// <summary>A share measured at <paramref name="now"/>: the first one shows at once, a later one eases in from the
    /// share shown at <paramref name="now"/>, linearly over <see cref="EaseSeconds"/>.</summary>
    public void Set(float measured, float now)
    {
        from = Has ? At(now) : measured;
        to = measured;
        since = now;
        Has = true;
    }

    /// <summary>A share measured at <paramref name="now"/>, eased in from the share shown then even when it is the first
    /// (the whole turn, 1): a book's first measure can come after its weld, and showing it at once moved the weld's
    /// bone by the chord in one write.</summary>
    public void EaseIn(float measured, float now)
    {
        from = At(now);
        to = measured;
        since = now;
        Has = true;
    }

    /// <summary>The share shown at <paramref name="now"/>; the whole turn (1) before any is set.</summary>
    public readonly float At(float now)
    {
        if (!Has)
            return 1f;
        float k = Math.Clamp((now - since) / EaseSeconds, 0f, 1f);
        return from + (to - from) * k;
    }

    /// <summary>Forgets the share: the next one set shows at once.</summary>
    public void Reset() => this = default;
}
