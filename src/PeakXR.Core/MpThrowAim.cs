namespace PeakXR.Core;

/// <summary>
/// The headings the two-client test's throw tries, beside the host and never at them (#310): thrown at a host
/// 1.4 m away, the item stopped on their body and fell at their feet. Each is a yaw (degrees, positive to the
/// right) from the level line to the host, at least <see cref="Aside"/> off it. The first turns toward the holding
/// hand's side, which leaves the host on the other side of the body from the release point.
/// </summary>
public static class MpThrowAim
{
    /// <summary>The nearest a heading comes to the line to the host (degrees).</summary>
    public const float Aside = 60f;

    /// <summary>How many headings <see cref="Heading"/> gives: 60, 90 and 120 degrees, each side.</summary>
    public const int Count = 6;

    /// <summary>The <paramref name="index"/>-th heading to try, alternating sides and widening by 30 degrees.</summary>
    public static float Heading(int index, bool itemInLeftHand) =>
        (Aside + 30f * (index / 2)) * (index % 2 == 0 ? 1f : -1f) * (itemInLeftHand ? -1f : 1f);
}
