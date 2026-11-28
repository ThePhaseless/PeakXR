using System;
using System.Collections.Generic;

namespace PeakXR.Core;

/// <summary>
/// The left-hold mirror plane of items whose colliders pick the wrong one (<see cref="LeftHold"/>). The fit reads
/// symmetry from collider probes, and the knights' coarse colliders read nearly even every way, so the half turn showed
/// the knight's muzzle on the other side in the left hand (vr.504 shots, #254). Decided per name from those shots; an
/// item not listed keeps the collider rule.
/// </summary>
public static class ItemMirror
{
    /// <summary>Plane by prefab name.</summary>
    private static readonly Dictionary<string, LeftPlane> Planes = new(StringComparer.Ordinal)
    {
        ["C_Knight"] = LeftPlane.CentreX,
        ["C_Knight B"] = LeftPlane.CentreX,
        ["C_Knight W"] = LeftPlane.CentreX,
        ["C_Knight Variant"] = LeftPlane.CentreX,
    };

    /// <summary>The listed plane of the item named <paramref name="name"/> (an instance or prefab name).</summary>
    public static bool TryGet(string name, out LeftPlane plane)
    {
        var key = ItemFront.Key(name);
        plane = LeftPlane.Origin;
        return key != null && Planes.TryGetValue(key, out plane);
    }
}
