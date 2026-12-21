using System.Collections.Generic;
using BepInEx.Configuration;
using PeakXR.Core;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PeakXR.Render;

/// <summary>
/// Draws the game effects keyed to the eye or the screen pixel the same in both eyes (<c>Render.SharedEyeEffects</c>,
/// issue #5). <c>GD/FireParticle</c>, and <c>SmokeParticle</c> with a <c>_Distortion</c>, bend their sprite with noise
/// looked up by the direction to <c>_WorldSpaceCameraPos</c>, which URP writes per MultiPass eye: each eye saw another
/// flame. Their renderers get the head centre in its place, in a property block: a pass takes the built-in value over
/// one set on the material, and changing the global would move the reflections of water and glass too.
/// The Warpsketball's stripes (<c>Screenspace</c>) show a rainbow by screen pixel, so they become its mean, one flat
/// colour, by a <c>_TexScale</c> past the last mip. The colour is not put in <c>_Tint</c>: cooking rewrites that
/// (ItemCooking.cs:131).
/// </summary>
// shortcut: a flame spawned with neither a PhotonView nor a RemoveAfterSeconds above it keeps the game's per-eye noise
// until the next 30 s scan; hook its spawn if one shows.
internal sealed class SharedEyeEffects : MonoBehaviour
{
    internal const string FireShader = "GD/FireParticle";
    private const string SmokeShader = "SmokeParticle";
    private const string StripesShader = "Screenspace";

    /// <summary>The ball's prefab, in the folder the game itself spawns items from (ItemDatabase.cs:73).</summary>
    internal const string BallPrefab = "0_Items/Warpsketball";
    private const float ScanSeconds = 30f;

    internal static readonly int CameraPosId = Shader.PropertyToID("_WorldSpaceCameraPos");
    internal static readonly int DistortionId = Shader.PropertyToID("_Distortion");
    private static readonly int TexScaleId = Shader.PropertyToID("_TexScale");

    internal static ConfigEntry<bool> Setting;

    private static SharedEyeEffects instance;
    private static bool running;
    private static bool scanWanted;
    private static bool noStripes;

    private readonly List<ParticleSystemRenderer> tracked = new(256);

    /// <summary>Every renderer looked at, by id, so each one is judged once.</summary>
    private readonly HashSet<int> seen = [];

    /// <summary>Whether a material's shader bends by the eye: Shader.name allocates, so it is read once per material.</summary>
    private readonly Dictionary<Material, bool> bends = [];
    private readonly List<ParticleSystemRenderer> scratch = [];
    private MaterialPropertyBlock block;
    private float nextScan;

    /// <summary>Renderers given the head centre, for self-test vr.485.</summary>
    internal static int TrackedCount => instance != null ? instance.tracked.Count : 0;

    /// <summary>The ball's stripe material while it is flat, for self-test vr.486; null otherwise.</summary>
    internal static Material Stripes { get; private set; }

    internal static void Bind(string section) =>
        Setting = Plugin.Settings.Bind(
            section,
            "SharedEyeEffects",
            true,
            new ConfigDescription(
                "Draws flames, spores and the Warpsketball's stripes the same in both eyes; turn off only to compare."
            )
        );

    /// <summary>Something has just spawned: its flames get the head centre now, not at the next scan.</summary>
    internal static void Track(Component root)
    {
        if (!running || instance == null)
            return;
        var found = instance.scratch;
        root.GetComponentsInChildren(true, found);
        for (int i = 0; i < found.Count; i++)
            instance.Consider(found[i]);
        found.Clear();
    }

    private void Awake()
    {
        instance = this;
        block = new MaterialPropertyBlock();
    }

    private void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;

    private void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

    /// <summary>The last scene's renderers are gone; the new scene's are found on the next VR frame.</summary>
    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        tracked.Clear();
        seen.Clear();
        bends.Clear();
        scanWanted = true;
    }

    private void LateUpdate()
    {
        var head = VRRig.Instance != null ? VRRig.Instance.Head : null;
        if (!VRSession.Active || !Setting.Value || head == null)
        {
            if (running)
                Stop();
            return;
        }
        if (!running)
        {
            running = true;
            scanWanted = true;
        }
        // Before the scan, which hands the block out.
        block.SetVector(CameraPosId, head.position);
        float now = Time.unscaledTime;
        if (scanWanted || now >= nextScan)
        {
            scanWanted = false;
            nextScan = now + ScanSeconds;
            Scan();
        }
        for (int i = tracked.Count - 1; i >= 0; i--)
        {
            var renderer = tracked[i];
            if (renderer == null)
            {
                tracked[i] = tracked[^1];
                tracked.RemoveAt(tracked.Count - 1);
            }
            else if (renderer.isVisible)
                renderer.SetPropertyBlock(block);
        }
    }

    private void Scan()
    {
        foreach (
            var renderer in FindObjectsByType<ParticleSystemRenderer>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None
            )
        )
            Consider(renderer);
        FlattenStripes();
    }

    private void Consider(ParticleSystemRenderer renderer)
    {
        if (!seen.Add(renderer.GetInstanceID()))
            return;
        var material = renderer.sharedMaterial;
        if (material == null)
            return;
        if (!bends.TryGetValue(material, out bool bend))
            bends.Add(material, bend = Bends(material));
        if (!bend)
            return;
        tracked.Add(renderer);
        // At once: isVisible is false until a renderer is drawn, so the walk alone would leave its first drawn frame on the
        // per-eye position. One that comes back into view draws one frame from an older head position, the same in both eyes.
        renderer.SetPropertyBlock(block);
    }

    private static bool Bends(Material material) =>
        material.shader != null
        && material.shader.name is FireShader or SmokeShader
        && material.HasFloat(DistortionId)
        && material.GetFloat(DistortionId) != 0f;

    private static void FlattenStripes()
    {
        if (Stripes != null || noStripes)
            return;
        var ball = Resources.Load<GameObject>(BallPrefab);
        if (ball != null)
            foreach (var renderer in ball.GetComponentsInChildren<MeshRenderer>(true))
            foreach (var material in renderer.sharedMaterials)
                if (
                    material != null
                    && material.shader != null
                    && material.shader.name == StripesShader
                )
                {
                    Stripes = material;
                    material.SetFloat(
                        TexScaleId,
                        material.GetFloat(TexScaleId) * EyePatterns.LastMipScale
                    );
                    return;
                }
        noStripes = true;
        Plugin.Log.LogWarning(
            $"[render.fixes] no {StripesShader} material on {BallPrefab}: the Warpsketball keeps its per-eye stripes"
        );
    }

    private void Stop()
    {
        foreach (var renderer in tracked)
            if (renderer != null)
                renderer.SetPropertyBlock(null);
        if (Stripes != null)
            Stripes.SetFloat(TexScaleId, Stripes.GetFloat(TexScaleId) / EyePatterns.LastMipScale);
        Stripes = null;
        tracked.Clear();
        seen.Clear();
        running = false;
    }
}
