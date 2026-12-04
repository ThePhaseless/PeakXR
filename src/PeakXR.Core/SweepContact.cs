using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>Which contacts of the pivot's piece sweep refuse the piece (#196). Every rig capsule is swept, since limbs
/// reach a wall before the head, so the ground under the feet and any walkable slope must never refuse, and neither
/// must a far hit off the swept shape (a cast from the wrong frame once reported luggage and the beach metres off,
/// #196). Only a contact on the shape, above the capsule's own sole, on a surface too steep to walk and facing
/// against the move refuses.</summary>
public static class SweepContact
{
    /// <summary>How far the contact normal must face against the move (dot with the move direction) to refuse.</summary>
    public const float Into = 0.3f;

    /// <summary>Height (m) over the capsule's own lowest point under which a contact counts as under the part.</summary>
    public const float SoleBand = 0.03f;

    /// <summary>Slack (m) past the radius within which a hit point still lies on the swept shape.</summary>
    public const float StrayGap = 0.02f;

    /// <summary>Null when the hit refuses the piece, else why it is ignored: "stray", "ground", "low" or "grazing",
    /// checked in that order. <paramref name="a"/> and <paramref name="b"/> are the shape's ends at the hit
    /// pose.</summary>
    public static string Ignored(
        Vector3 a,
        Vector3 b,
        float radius,
        Vector3 point,
        Vector3 normal,
        Vector3 dir,
        float maxAngleDeg
    )
    {
        // Negated so a NaN pose or point (a degenerate cast) reads stray, never refuses.
        if (!(BodyZones.SegmentDistance(point, a, b) <= radius + StrayGap))
            return "stray";
        if (normal.Y >= MathF.Cos(maxAngleDeg * MathF.PI / 180f))
            return "ground";
        if (point.Y - (MathF.Min(a.Y, b.Y) - radius) < SoleBand)
            return "low";
        if (Vector3.Dot(normal, dir) >= -Into)
            return "grazing";
        return null;
    }
}
