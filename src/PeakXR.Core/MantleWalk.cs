namespace PeakXR.Core;

/// <summary>How a top-out walk step came out: keep walking, the body is on the ledge, it fell, or time is up.</summary>
public enum MantleEnd
{
    /// <summary>Keep walking.</summary>
    None,

    /// <summary>The hip is past the lip, over the top and on the ground.</summary>
    OnLedge,

    /// <summary>The walk ran its full <see cref="MantleWalk.Deadline"/> without reaching the ledge.</summary>
    Deadline,

    /// <summary>The hip dropped <see cref="MantleWalk.Drop"/> under its highest: slid back down, or off a ridge's far side.</summary>
    Fell,
}

/// <summary>
/// When the top-out walk after a mantle stops (#192). The game lifts the body only while a part touches the top,
/// so the walk has to last until the body is up there, and no longer: walking on past it overshoots the ledge.
/// </summary>
public static class MantleWalk
{
    /// <summary>Longest walk in seconds; the #192 traces that cleared late got on top by about 1 s.</summary>
    public const float Deadline = 1.5f;

    /// <summary>Hip distance past the lip in metres; every #192 trace crosses it grounded, 0.3 m overshot mantle-11.</summary>
    public const float PastLip = 0.25f;

    /// <summary>Hip height over the top in metres; keeps a slab whose face leans away from stopping below the top.</summary>
    public const float AboveTop = 0f;

    /// <summary>Seconds airborne that still count as grounded: the hip hops 0.2-0.35 s while it rises (#192).</summary>
    public const float GroundGrace = 0.25f;

    /// <summary>Hip drop under its highest in the walk (m) that ends it: walking on would push a falling body further.</summary>
    public const float Drop = 0.3f;

    /// <summary>
    /// The walk's outcome this frame. On the ledge is checked first, so a body that gets up on the last frame
    /// counts as on the ledge, and a body already on top stops at once. <paramref name="maxAbove"/> is the hip's
    /// highest <paramref name="hipAboveTop"/> so far in this walk.
    /// </summary>
    public static MantleEnd End(
        float secondsLeft,
        float hipPastLip,
        float hipAboveTop,
        bool grounded,
        float sinceGrounded,
        float maxAbove
    ) =>
        hipPastLip >= PastLip
        && hipAboveTop >= AboveTop
        && (grounded || sinceGrounded < GroundGrace)
            ? MantleEnd.OnLedge
        : hipAboveTop < maxAbove - Drop ? MantleEnd.Fell
        : secondsLeft <= 0f ? MantleEnd.Deadline
        : MantleEnd.None;
}
