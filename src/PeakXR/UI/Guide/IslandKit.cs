using System;
using System.Collections.Generic;
using UnityEngine;

namespace PeakXR.UI.Guide;

/// <summary>
/// Pieces of the title's beach for the training island, copied while the title is loaded and kept through the change to the
/// airport, where the game has none of them. Nothing of the game is shipped: a piece a game update renamed is logged and
/// missing, and <see cref="IslandBuild"/> stands in a plain shape or leaves it out.
/// </summary>
internal sealed class IslandKit
{
    internal const string ThickPalm = "Jungle_PalmTree_Thick";
    internal const string CrookedPalm = "Jungle_PalmTree_Crook";
    internal const string ThinPalm = "Jungle_PalmTree_Thin";
    internal const string Driftwood = "Driftwood";
    internal const string SmallGrass = "Jungle_Weed_Small";
    internal const string BigGrass = "Jungle_Weed_Big";
    internal const string Bush = "berrybush Beach";
    internal const string Rock = "Rock_Round12";
    internal const string Basalt = "Basalt Column Fixed Variant";
    internal const string Wing = "Wings.003";
    internal const string Logs = "Logs";
    private const string WingFire = "Campfire_Flame";

    private readonly Dictionary<string, GameObject> pieces = new(StringComparer.Ordinal);
    private readonly GameObject holder;

    /// <summary>Everything looked for and not found, for the self-test.</summary>
    internal List<string> Missing { get; } = new();

    internal Material Sand { get; private set; }
    internal Material Sea { get; private set; }
    internal AudioSource Waves { get; private set; }

    private IslandKit()
    {
        holder = new GameObject("PeakXR_TrainingKit");
        // Inactive first, so no copy under it ever wakes.
        holder.SetActive(false);
        UnityEngine.Object.DontDestroyOnLoad(holder);
    }

    /// <summary>Copies the pieces; call it on the title, right before the airport loads.</summary>
    internal static IslandKit Capture()
    {
        var kit = new IslandKit();
        var root = GameObject.Find("/Beach");
        var beach = root != null ? root.transform : null;
        var props = Under(beach, "Beach_Segment/Default/PlateauProps");
        kit.Copy(ThickPalm, Under(props, "Palms/" + ThickPalm));
        kit.Copy(CrookedPalm, Under(props, "Palms/" + CrookedPalm));
        kit.Copy(ThinPalm, Under(props, "Palms/" + ThinPalm));
        kit.Copy(Driftwood, Under(props, "Driftwood/" + Driftwood));
        kit.Copy(SmallGrass, Under(props, "BeachGrass/" + SmallGrass));
        kit.Copy(BigGrass, Under(props, "BeachGrass/" + BigGrass));
        kit.Copy(Bush, Under(props, "Bushes/" + Bush));
        kit.Copy(Rock, Under(beach, "Beach_Segment/Default/PlateauRocks/RocksBig/" + Rock));
        kit.Copy(Basalt, Column(Under(beach, "Beach_Segment/Default/WallRocks")));

        // The log stack lies unused in the wreck's fire; the wing itself comes without that fire.
        var wing = Under(beach, "Beach_Segment/crashed plane/" + Wing);
        if (kit.Copy(Logs, Under(wing, WingFire + "/" + Logs)) is { } logs)
        {
            // They would keep a hand and a pan off the fire.
            foreach (var collider in logs.GetComponentsInChildren<Collider>(true))
                UnityEngine.Object.DestroyImmediate(collider);
        }
        if (kit.Copy(Wing, wing) is { } copy)
        {
            // It lies in the sand as it does at the title.
            copy.transform.localRotation = wing.rotation;
            var fire = copy.transform.Find(WingFire);
            if (fire != null)
                UnityEngine.Object.DestroyImmediate(fire.gameObject);
        }

        kit.Sand = kit.MaterialOf(Under(beach, "Beach_Segment/Ground"), "sand");
        kit.Sea = kit.MaterialOf(Under(beach, "Water/Collision"), "sea");
        if (kit.Copy("Ambience Beach", Under(beach, "Ambience Beach")) is { } waves)
            kit.Waves = waves.GetComponent<AudioSource>();
        if (kit.Missing.Count > 0)
            Plugin.Log.LogWarning(
                "[ui.guide] the title's beach lacks pieces for the training island: "
                    + string.Join(", ", kit.Missing)
            );
        return kit;
    }

    /// <summary>A copy of the piece under <paramref name="parent"/>, awake; null when the title had none.</summary>
    internal Transform Make(string piece, Transform parent)
    {
        if (!pieces.TryGetValue(piece, out var template))
            return null;
        var made = UnityEngine.Object.Instantiate(template, parent);
        made.name = "PeakXR_Training " + piece;
        return made.transform;
    }

    internal void Destroy() => UnityEngine.Object.Destroy(holder);

    private static Transform Under(Transform root, string path) =>
        root != null ? root.Find(path) : null;

    /// <summary>A basalt column: the game's own name of the group is misspelt and numbered.</summary>
    private static Transform Column(Transform rocks)
    {
        if (rocks == null)
            return null;
        foreach (Transform group in rocks)
            if (
                group.name.StartsWith("Bassalt", StringComparison.Ordinal)
                && group.Find(Basalt) is { } column
                && column != null
            )
                return column;
        return null;
    }

    /// <summary>The object with its size in the world, upright, without any of the game's scripts.</summary>
    private GameObject Copy(string name, Transform source)
    {
        if (source == null)
        {
            Missing.Add(name);
            return null;
        }
        var copy = UnityEngine.Object.Instantiate(source.gameObject, holder.transform);
        copy.name = name;
        // The log stack is switched off at the title.
        copy.SetActive(true);
        copy.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        // One scale for all three axes: the colliders of meshes that cannot be read take no other.
        copy.transform.localScale = Vector3.one * source.lossyScale.x;
        // From the last: a script that needs another one stands after it.
        var scripts = copy.GetComponentsInChildren<MonoBehaviour>(true);
        for (int i = scripts.Length - 1; i >= 0; i--)
            if (scripts[i] != null)
                UnityEngine.Object.DestroyImmediate(scripts[i]);
        pieces[name] = copy;
        return copy;
    }

    private Material MaterialOf(Transform source, string name)
    {
        var material =
            source != null && source.TryGetComponent<Renderer>(out var renderer)
                ? renderer.sharedMaterial
                : null;
        if (material == null)
            Missing.Add(name);
        return material;
    }
}
