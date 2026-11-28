using System;
using System.Collections.Generic;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The left-hold mirror plane of items whose colliders pick the wrong one (<see cref="LeftHold"/>). The fit reads
/// symmetry from collider probes, and on these items the colliders look even across z where the drawn mesh is not:
/// the half turn then showed the player a different item in the left hand (vr.504 shots, #254: a knight's muzzle on the
/// other side, the checkpoint flag's cloth edge-on, a Glizzy curled the other way). Decided per name from those shots;
/// an item not listed keeps the collider rule.
/// </summary>
public static class ItemMirror
{
    /// <summary>Plane by prefab name, and whether it runs through the grip (the stick of an item on a stick) rather
    /// than the drawn middle.</summary>
    private static readonly Dictionary<string, (LeftPlane Plane, bool ThroughGrip)> Planes = new(
        StringComparer.Ordinal
    )
    {
        ["C_Knight"] = (LeftPlane.CentreX, false),
        ["C_Knight B"] = (LeftPlane.CentreX, false),
        ["C_Knight W"] = (LeftPlane.CentreX, false),
        ["C_Knight Variant"] = (LeftPlane.CentreX, false),
        ["Flag_Plantable_Checkpoint"] = (LeftPlane.CentreX, true),
        ["Glizzy"] = (LeftPlane.CentreX, true),
        ["Glizzy_CattailVariant"] = (LeftPlane.CentreX, true),
    };

    /// <summary>The listed plane of the item named <paramref name="name"/> (an instance or prefab name).</summary>
    public static bool TryGet(string name, out LeftPlane plane, out bool throughGrip)
    {
        var key = ItemFront.Key(name);
        if (key != null && Planes.TryGetValue(key, out var entry))
        {
            (plane, throughGrip) = entry;
            return true;
        }
        (plane, throughGrip) = (LeftPlane.Origin, false);
        return false;
    }

    /// <summary>The point the plane passes through: the drawn middle, or with <paramref name="throughGrip"/> the
    /// middle moved onto the grip's x, so a stick held in the fist stays where it is and what hangs off it changes
    /// side.</summary>
    public static Vector3 Centre(Vector3 centre, Vector3 grip, bool throughGrip) =>
        throughGrip ? new Vector3(grip.X, centre.Y, centre.Z) : centre;
}
