using System;
using System.Collections.Generic;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The left-hold mirror plane of items whose colliders pick the wrong one, by name (<see cref="LeftHold"/>). The fit
/// reads symmetry from collider probes, which cannot see a blade's lean or a knight's muzzle. Most planes were
/// measured from collider probes over every plane normal in the vr.504 sweeps (#254, run 5) and kept only where the
/// right shot and the flipped left shot match; the knights take an x plane through their middle. The rest come from
/// the drawn meshes (UnityPy, docs/research/item-left-meshes.csv): the plane the mesh is even about, where the
/// collider plane put the hand on another part or showed the item turned. Item frame, game size; the same for every
/// drawn scale. An item not listed keeps the collider rule, with no search at runtime.
/// </summary>
public static class ItemMirror
{
    /// <summary>The plain knight's x plane, through its drawn middle (box collider).</summary>
    private static readonly MirrorPlane Knight = new(Vector3.UnitX, 0.035f);

    /// <summary>The other knights' x plane, through their own drawn middle: the plain knight's put their left forearm
    /// 0.087 m into them (run 7), this one 0.060-0.061 (run 5), with the muzzle mirrored in both.</summary>
    private static readonly MirrorPlane KnightMesh = new(Vector3.UnitX, 0.018f);

    /// <summary>The parasol's plane, through its stem and hook (mesh): the plain mirror curled the hook the other way.</summary>
    private static readonly MirrorPlane Parasol = new(new Vector3(-0.056f, 0.297f, 0.953f), 0.040f);

    private static readonly Dictionary<string, MirrorPlane> Planes = new(StringComparer.Ordinal)
    {
        ["RitualDagger"] = new(new Vector3(0.779268f, -0.061321f, -0.623684f), -0.035f),
        ["Flag_Plantable_Checkpoint"] = new(new Vector3(-0.167255f, 0.207111f, 0.963914f), 0.020f),
        ["FireWood"] = new(new Vector3(0.230780f, 0.049068f, -0.971768f), 0.037f),
        ["Berrynana Blue"] = new(new Vector3(-0.122374f, 0.024541f, 0.992181f), 0.009f),
        ["Berrynana Brown"] = new(new Vector3(-0.122374f, 0.024541f, 0.992181f), 0.009f),
        ["Berrynana Pink"] = new(new Vector3(-0.122374f, 0.024541f, 0.992181f), 0.009f),
        ["Berrynana Yellow"] = new(new Vector3(-0.122374f, 0.024541f, 0.992181f), 0.009f),
        ["Amulet_Healing"] = new(new Vector3(0.132779f, 0.732654f, 0.667524f), 0.178f),
        ["MagicBean"] = new(new Vector3(0.446872f, 0.110222f, 0.887782f), -0.002f),
        ["Mushroom Lace"] = new(new Vector3(0.863908f, -0.012272f, 0.503501f), -0.003f),
        ["Mushroom Lace Poison"] = new(new Vector3(0.863908f, -0.012272f, 0.503501f), -0.003f),
        ["C_Knight"] = Knight,
        ["C_Knight B"] = KnightMesh,
        ["C_Knight W"] = KnightMesh,
        ["C_Knight Variant"] = KnightMesh,
        // From the drawn mesh (item-left-meshes.csv). Amulet_Clone: the plain mirror put the wrist 0.06 m off the
        // medallion against 0.006 in the right hand; its face's normal lies in this plane.
        ["Amulet_Clone"] = new(new Vector3(0.699f, 0.460f, 0.547f), 0.156f),
        // The plain mirror sank the fist into the pepper and turned its curve round.
        ["Pepper Berry"] = new(new Vector3(0.142f, -0.263f, 0.954f), 0.013f),
        ["Parasol"] = Parasol,
        ["Parasol_Roots Variant"] = Parasol,
        // The half turn showed the cluster from behind and brought the forearm 0.03 m nearer the caps.
        ["Mushroom Glow"] = new(new Vector3(-0.838f, -0.086f, 0.539f), 0.024f),
        // A spiral shell has no mirror plane: this one keeps its point the way it faces in the right hand, the x plane
        // pointed it back.
        ["Shell Big"] = new(new Vector3(-0.170f, 0.859f, 0.482f), 0.146f),
    };

    /// <summary>The prefab names that have a listed plane.</summary>
    public static IReadOnlyCollection<string> Names => Planes.Keys;

    /// <summary>The listed plane of the item named <paramref name="name"/> (an instance or prefab name).</summary>
    public static bool TryGet(string name, out MirrorPlane plane)
    {
        var key = ItemFront.Key(name);
        plane = default;
        return key != null && Planes.TryGetValue(key, out plane);
    }
}
