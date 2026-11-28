using System;
using System.Collections.Generic;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The left-hold mirror plane of items whose colliders pick the wrong one, by name (<see cref="LeftHold"/>). The fit
/// reads symmetry from collider probes, which cannot see a blade's lean or a knight's muzzle. These planes were
/// measured from collider probes over every plane normal in the vr.504 sweeps (#254, run 5) and kept only where the
/// right shot and the flipped left shot match; the knights take the plain knight's plane. Item frame, game size; the
/// same for every drawn scale. An item not listed keeps the collider rule, with no search at runtime.
/// </summary>
public static class ItemMirror
{
    private static readonly MirrorPlane Knight = new(Vector3.UnitX, 0.035f);

    private static readonly Dictionary<string, MirrorPlane> Planes = new(StringComparer.Ordinal)
    {
        ["RitualDagger"] = new(new Vector3(0.779268f, -0.061321f, -0.623684f), -0.035f),
        ["Flag_Plantable_Checkpoint"] = new(new Vector3(-0.167255f, 0.207111f, 0.963914f), 0.020f),
        ["FireWood"] = new(new Vector3(0.230780f, 0.049068f, -0.971768f), 0.037f),
        ["Berrynana Blue"] = new(new Vector3(-0.122374f, 0.024541f, 0.992181f), 0.009f),
        ["Berrynana Brown"] = new(new Vector3(-0.122374f, 0.024541f, 0.992181f), 0.009f),
        ["Berrynana Pink"] = new(new Vector3(-0.122374f, 0.024541f, 0.992181f), 0.009f),
        ["Berrynana Yellow"] = new(new Vector3(-0.122374f, 0.024541f, 0.992181f), 0.009f),
        ["MagicBean"] = new(new Vector3(0.446872f, 0.110222f, 0.887782f), -0.002f),
        ["Mushroom Lace"] = new(new Vector3(0.863908f, -0.012272f, 0.503501f), -0.003f),
        ["Mushroom Lace Poison"] = new(new Vector3(0.863908f, -0.012272f, 0.503501f), -0.003f),
        ["C_Knight"] = Knight,
        ["C_Knight B"] = Knight,
        ["C_Knight W"] = Knight,
        ["C_Knight Variant"] = Knight,
    };

    /// <summary>The listed plane of the item named <paramref name="name"/> (an instance or prefab name).</summary>
    public static bool TryGet(string name, out MirrorPlane plane)
    {
        var key = ItemFront.Key(name);
        plane = default;
        return key != null && Planes.TryGetValue(key, out plane);
    }
}
