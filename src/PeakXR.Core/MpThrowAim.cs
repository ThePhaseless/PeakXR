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

    /// <summary>The farthest (degrees): straight away from the host, when their sides are walled in (b62, r1).</summary>
    public const float Most = 180f;

    /// <summary>How many headings <see cref="Heading"/> gives: 60 to 150 degrees, each side, and <see cref="Most"/>.</summary>
    public const int Count = 9;

    /// <summary>The <paramref name="index"/>-th heading to try, alternating sides and widening by 30 degrees.</summary>
    public static float Heading(int index, bool itemInLeftHand) =>
        (Aside + 30f * (index / 2)) * (index % 2 == 0 ? 1f : -1f) * (itemInLeftHand ? -1f : 1f);

    /// <summary>The level angle (degrees, 0 to 180) between <paramref name="a"/> and <paramref name="b"/>: yaw only,
    /// so a throw's drop under gravity does not count. 180 when either has no level part.</summary>
    public static float FlatOff(System.Numerics.Vector3 a, System.Numerics.Vector3 b)
    {
        var fa = new System.Numerics.Vector2(a.X, a.Z);
        var fb = new System.Numerics.Vector2(b.X, b.Z);
        float la = fa.Length();
        float lb = fb.Length();
        if (la < 1e-6f || lb < 1e-6f)
            return 180f;
        float cos = System.Math.Clamp(System.Numerics.Vector2.Dot(fa, fb) / (la * lb), -1f, 1f);
        return System.MathF.Acos(cos) * (180f / System.MathF.PI);
    }

    /// <summary>
    /// vr.249b (#30): a client's button throw flew along the hand's <paramref name="aim"/>, within
    /// <paramref name="maxOffAim"/>, and not toward its turning <paramref name="look"/> (at least
    /// <paramref name="minOffLook"/> off it). Before the fix the master added the charge's force along its lagging copy
    /// of the look, which bent a throw released mid-turn by several degrees.
    /// </summary>
    public static bool Judge(
        System.Numerics.Vector3 flight,
        System.Numerics.Vector3 aim,
        System.Numerics.Vector3 look,
        float maxOffAim = 8f,
        float minOffLook = 45f
    ) => FlatOff(flight, aim) <= maxOffAim && FlatOff(flight, look) >= minOffLook;
}
