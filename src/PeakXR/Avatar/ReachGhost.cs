using System;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Rendering;

namespace PeakXR.Avatar;

/// <summary>
/// A faint ghost hand at each controller the local character's arm cannot reach (a deep stoop, a reach past the
/// arm): the held item stays on the character's hand, and the ghost shows where the real hand is. It fades in once
/// the hand is 5 cm past its reach for 0.15 s (the arm, or the player's own reach while the reach map carries an empty
/// hand, <see cref="ArmReach.GhostReach"/>; an empty hand's drawn arm stretches to its controller first, so its ghost
/// waits for <see cref="ArmReach.DrawnReach"/>) and is full by 15 cm (<see cref="GhostFade"/>; geometry, so a fast swing's lag
/// never shows it).
/// The ghost is the character's own hand: a second skinned renderer on the body mesh (<c>refs.mainRenderer</c>,
/// decomp Character.cs:76) whose hand bone is a private transform and whose finger bones are private mirrors; every
/// other bone collapses onto the wrist, so the body draws nothing. It is placed from the controller like the drawn
/// hand (<see cref="HandRig.BoneFromController"/>, drawn <see cref="DrawnHands.Factor"/> times about the grip,
/// <see cref="GhostHand.HandBone"/>), its fingers copy the drawn hand's joints, and it rebuilds when the outfit swaps
/// the mesh (CharacterCustomization.cs:288-289). A refused build warns once per character and mesh and stays hidden.
/// It looks like a hologram of the hand: a grey-blue rim around a clear middle. The game's own <c>W/Peak_Glass</c>
/// draws it (visors, the lantern, the plane's windows; PEAK 3.1.0 data): its forward pass blends SrcAlpha /
/// OneMinusSrcAlpha without writing depth, and its opacity runs from <c>_MinTransparency</c> face-on to
/// <c>_MaxTransparency</c> at grazing angles by <c>_FresnelPower</c> and <c>_FresnelScale</c>. That reading comes from
/// the property names and the shipped materials (Plane Glass 0.13 to 1 against Plane Glass Solid 1 to 1), not from
/// the bytecode. Blended, so the rim keeps its colour on bright sand where an additive one (the game's
/// <c>GhostHands</c>) would go white. The shader culls nothing, so a depth-only twin (URP/Unlit, one queue earlier)
/// leaves only the nearest surface: no back face fills the hand in, and no finger shows through the palm. The body's
/// own materials at a dithered half read as a solid glove (run ghost-4), URP/Lit washed out on sand (ghost-3), flat
/// URP/Unlit was a featureless silhouette (#199).
/// Local only: a renderer on the rig side, never sent. LateUpdate allocates nothing and poses only what shows.
/// </summary>
internal sealed class ReachGhost : MonoBehaviour
{
    // After every depth-tested transparent of the mod (3200 at most) and the game: the twin writes depth over the
    // hand's clear middle, and anything behind it drawn later would get a hand-shaped hole.
    private const int RenderQueue = 3990;

    /// <summary>Grey-blue; the glass shader lights it, so it brightens in the sun.</summary>
    private static readonly Color Tint = new(0.5f, 0.65f, 0.85f, 1f);

    /// <summary>Opacity where the hand faces the eye: a trace, so the hand still reads as one thing.</summary>
    private const float FaceAlpha = 0.05f;

    private static readonly int MinTransparencyId = Shader.PropertyToID("_MinTransparency");
    private static readonly int MaxTransparencyId = Shader.PropertyToID("_MaxTransparency");

    /// <summary>The self-test hides the ghosts to read what is behind them.</summary>
    internal static bool HiddenForTest { get; set; }

    private sealed class Hand
    {
        public readonly GhostFade Fade = new();
        public Transform Root;

        /// <summary>One material on every submesh: the hand's triangles sit in slot 0, 1 or both by outfit.</summary>
        public Material Material;
        public SkinnedMeshRenderer Skin;

        /// <summary>Depth-only twin of <see cref="Skin"/>, drawn just before it.</summary>
        public SkinnedMeshRenderer Depth;
        public Transform RealHand;

        /// <summary>Every bone that is not the hand's lands here: scale zero at the wrist pivot.</summary>
        public Transform Collapse;

        /// <summary>Real bones under the hand and their copies, a parent before its children.</summary>
        public Transform[] Real = Array.Empty<Transform>();
        public Transform[] Mirror = Array.Empty<Transform>();
        public float ShownAlpha = -1f;

        /// <summary>Gap of the last log line, metres; negative before the first.</summary>
        public float LoggedGap = -1f;
    }

    // A logged ghost logs again only once its gap has moved this far (a hand parked at the eye flickered the fade at
    // its threshold and logged the same 0.05 m 26 times).
    private const float LogStep = 0.05f;

    private static ReachGhost instance;
    private readonly Hand left = new();
    private readonly Hand right = new();

    /// <summary>The character and mesh the ghosts were built for, and the pair the last build refused.</summary>
    private Character builtFor;
    private Mesh builtMesh;
    private Character failedFor;
    private Mesh failedMesh;
    private Material depthMaterial;

    /// <summary>The glass shader was found; without it the ghost is a flat see-through grey-blue.</summary>
    private bool rim;

    /// <summary>Ghost strength (0..1) of a hand; read by the self-test.</summary>
    internal static float Alpha(bool isLeft) =>
        instance == null ? 0f : (isLeft ? instance.left : instance.right).Fade.Alpha;

    /// <summary>A shown ghost hand's parts, for the self-test: its hand bone, renderer, and the real finger joints
    /// with their copies (same order).</summary>
    internal static bool Parts(
        bool isLeft,
        out Transform hand,
        out SkinnedMeshRenderer skin,
        out Transform[] real,
        out Transform[] mirror
    )
    {
        var h =
            instance == null ? null
            : isLeft ? instance.left
            : instance.right;
        bool shown = h != null && h.Root != null && h.Root.gameObject.activeSelf;
        hand = shown ? h.Root : null;
        skin = shown ? h.Skin : null;
        real = shown ? h.Real : Array.Empty<Transform>();
        mirror = shown ? h.Mirror : Array.Empty<Transform>();
        return shown;
    }

    /// <summary>The character's hand bone a ghost copies, for the self-test; null before the first build.</summary>
    internal static Transform RealHand(bool isLeft) =>
        instance == null ? null : (isLeft ? instance.left : instance.right).RealHand;

    /// <summary>The ghost material's shader, for the self-test; null before the first build.</summary>
    internal static string ShaderName =>
        instance != null && instance.right.Material != null
            ? instance.right.Material.shader.name
            : null;

    internal static void Create()
    {
        if (instance != null)
            return;
        var host = new GameObject("PeakXR.ReachGhost") { hideFlags = HideFlags.HideAndDontSave };
        DontDestroyOnLoad(host);
        instance = host.AddComponent<ReachGhost>();
    }

    private void LateUpdate()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var driver =
            VRSession.Active && AvatarConfig.Instance.ReachGhostHand && c != null
                ? AvatarPoseDriver.Of(c)
                : null;
        float dt = Time.deltaTime;
        Tick(left, true, driver, rig, dt);
        Tick(right, false, driver, rig, dt);
    }

    private void Tick(Hand h, bool isLeft, AvatarPoseDriver driver, VRRig rig, float dt)
    {
        float gap = 0f;
        var controller = rig != null ? rig.Hand(isLeft) : null;
        Vector3 shoulder = default,
            bone = default;
        float arm = 0f;
        bool on =
            driver != null
            && controller != null
            && VRInput.Hand(isLeft).Tracked
            && driver.ReachGap(isLeft, out gap, out shoulder, out bone, out arm);
        float alpha = on ? h.Fade.Update(gap, dt) : h.Fade.Update(0f, dt);
        if (on && h.Fade.Visible && (h.LoggedGap < 0f || Mathf.Abs(gap - h.LoggedGap) >= LogStep))
        {
            h.LoggedGap = gap;
            // Rare edge: why it showed.
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[avatar.local] ghost {(isLeft ? "left" : "right")} hand: short {gap:0.00} m, shoulder {shoulder}, controller bone {bone}, reach {arm:0.00} m, body to head {driver.BodyToHead()}"
                )
            );
        }
        if (!h.Fade.Visible || HiddenForTest)
        {
            if (h.Root != null && h.Root.gameObject.activeSelf)
                h.Root.gameObject.SetActive(false);
            return;
        }
        if (!Built() || controller == null || driver == null || driver.HandRigOf(isLeft) == null)
        {
            Hide(h);
            return;
        }
        if (!h.Root.gameObject.activeSelf)
            h.Root.gameObject.SetActive(true);
        driver
            .HandRigOf(isLeft)
            .BoneFromController(
                controller.position,
                controller.rotation,
                out var handBone,
                out var handRot
            );
        // As big as the avatar's drawn hand (Avatar.HandScale), scaled about the grip like it.
        float s = DrawnHands.Factor;
        h.Root.SetPositionAndRotation(
            GhostHand.HandBone(controller.position.N(), handBone.N(), s).U(),
            handRot
        );
        // The host is at identity, so local scale is world scale.
        var size = h.RealHand.lossyScale * s;
        if (h.Root.localScale != size)
            h.Root.localScale = size;
        if (!Mathf.Approximately(alpha, h.ShownAlpha))
        {
            h.ShownAlpha = alpha;
            if (rim)
            {
                h.Material.SetFloat(MinTransparencyId, FaceAlpha * alpha);
                h.Material.SetFloat(MaxTransparencyId, GhostHand.Alpha * alpha);
            }
            else
                h.Material.color = new Color(Tint.r, Tint.g, Tint.b, FlatAlpha * alpha);
        }
        // The real joints hold the drawn curls by now (the driver curls them in ConfigureIK and its LateUpdate).
        for (int i = 0; i < h.Real.Length; i++)
            h.Mirror[i]
                .SetLocalPositionAndRotation(h.Real[i].localPosition, h.Real[i].localRotation);
    }

    /// <summary>The ghosts match the local character's current body mesh; builds them when it changed. A refused
    /// character and mesh are remembered: one warning, no retry until either changes.</summary>
    private bool Built()
    {
        var c = Character.localCharacter;
        var skin = c != null ? c.refs.mainRenderer : null;
        var mesh = skin != null ? skin.sharedMesh : null;
        if (mesh != null && c == builtFor && mesh == builtMesh)
            return true;
        if (c == null || mesh == null || c.refs.ragdoll == null)
            return false;
        if (c == failedFor && mesh == failedMesh)
            return false;
        var parts = c.refs.ragdoll.partDict;
        string reason = null;
        Transform[] bones = null;
        Transform handL = null,
            handR = null;
        if (
            !parts.TryGetValue(BodypartType.Hand_L, out var pl)
            || pl == null
            || !parts.TryGetValue(BodypartType.Hand_R, out var pr)
            || pr == null
        )
            reason = "no hand bodyparts";
        else
        {
            handL = pl.transform;
            handR = pr.transform;
            // The real bones: DrawnHands swaps the skin's own for proxies while VR runs.
            bones = DrawnHands.Bones(skin);
            if (bones.Length != mesh.bindposeCount)
                reason = System.FormattableString.Invariant(
                    $"{bones.Length} bones for {mesh.bindposeCount} bindposes"
                );
            else if (!HasFingers(bones, handL) || !HasFingers(bones, handR))
                reason = "no skinned bone under a hand";
        }
        if (reason != null)
        {
            failedFor = c;
            failedMesh = mesh;
            builtFor = null;
            builtMesh = null;
            Hide(left);
            Hide(right);
            Plugin.Log.LogWarning(
                $"[avatar.local] ghost hands not built: {reason}, mesh {mesh.name}"
            );
            return false;
        }
        int nl = BuildHand(left, true, handL, bones, mesh);
        int nr = BuildHand(right, false, handR, bones, mesh);
        builtFor = c;
        builtMesh = mesh;
        failedFor = null;
        failedMesh = null;
        Plugin.Log.LogInfo(
            System.FormattableString.Invariant(
                $"[avatar.local] ghost hands: mesh {mesh.name}, {nl} + {nr} bones under the hands of {bones.Length}, {mesh.subMeshCount} submeshes, shader {ShaderName}, {(rim ? "rim" : "no W/Peak_Glass: flat")}, depth twin {(depthMaterial != null ? depthMaterial.shader.name : "none")}"
            )
        );
        return true;
    }

    private static void Hide(Hand h)
    {
        if (h.Root != null && h.Root.gameObject.activeSelf)
            h.Root.gameObject.SetActive(false);
    }

    private static bool HasFingers(Transform[] bones, Transform hand)
    {
        foreach (var b in bones)
        {
            if (b != null && b != hand && b.IsChildOf(hand))
                return true;
        }
        return false;
    }

    /// <summary>Points <paramref name="h"/>'s renderer at <paramref name="mesh"/>: <paramref name="realHand"/> maps
    /// to the ghost root, every bone under it to a mirror, the rest to the collapse. Returns how many skinned bones
    /// sit under the hand.</summary>
    private int BuildHand(Hand h, bool isLeft, Transform realHand, Transform[] bones, Mesh mesh)
    {
        if (h.Root == null)
        {
            // Under the host, never the character, so DrawnHands never takes it for a body skin.
            var root = new GameObject(isLeft ? "GhostHandL" : "GhostHandR").transform;
            root.SetParent(transform, false);
            root.gameObject.SetActive(false);
            h.Root = root;
            h.Collapse = new GameObject("Collapse").transform;
            h.Collapse.SetParent(root, false);
            h.Collapse.localScale = Vector3.zero;
            h.Skin = Renderer(root.gameObject, root);
            var depth = new GameObject("Depth");
            depth.transform.SetParent(root, false);
            h.Depth = Renderer(depth, root);
            h.Material = GhostMaterial();
            if (depthMaterial == null)
                depthMaterial = DepthMaterial();
            // Without a depth shader the rim draws alone.
            h.Depth.enabled = depthMaterial != null;
        }
        foreach (var m in h.Mirror)
        {
            if (m != null)
                Destroy(m.gameObject);
        }
        var mirrorOf = new Dictionary<Transform, Transform> { [realHand] = h.Root };
        var real = new List<Transform>();
        var mirror = new List<Transform>();
        var mapped = new Transform[bones.Length];
        int skinned = 0;
        for (int i = 0; i < bones.Length; i++)
        {
            var b = bones[i];
            if (b != null && b != realHand && b.IsChildOf(realHand))
            {
                mapped[i] = MirrorOf(b, mirrorOf, real, mirror);
                skinned++;
            }
            else
                mapped[i] = b != null && b == realHand ? h.Root : h.Collapse;
        }
        h.Real = real.ToArray();
        h.Mirror = mirror.ToArray();
        // Fixed in the root's space (about 0.5 m in the world at full size), so the body's bounds never cull it.
        var bounds = new Bounds(
            Vector3.zero,
            Vector3.one * (0.5f / Mathf.Max(1e-4f, Mathf.Abs(realHand.lossyScale.x)))
        );
        var materials = new Material[mesh.subMeshCount];
        var depthMaterials = new Material[mesh.subMeshCount];
        for (int i = 0; i < materials.Length; i++)
        {
            materials[i] = h.Material;
            depthMaterials[i] = depthMaterial;
        }
        h.Skin.sharedMaterials = materials;
        h.Depth.sharedMaterials = depthMaterials;
        h.Skin.sharedMesh = mesh;
        h.Skin.bones = mapped;
        h.Skin.localBounds = bounds;
        h.Depth.sharedMesh = mesh;
        h.Depth.bones = mapped;
        h.Depth.localBounds = bounds;
        h.RealHand = realHand;
        h.ShownAlpha = -1f;
        return skinned;
    }

    /// <summary>The mirror of <paramref name="bone"/>, creating it and any missing ancestor up to the hand, parent
    /// first.</summary>
    private static Transform MirrorOf(
        Transform bone,
        Dictionary<Transform, Transform> mirrorOf,
        List<Transform> real,
        List<Transform> mirror
    )
    {
        if (mirrorOf.TryGetValue(bone, out var m))
            return m;
        var parent = MirrorOf(bone.parent, mirrorOf, real, mirror);
        m = new GameObject(bone.name).transform;
        m.SetParent(parent, false);
        m.localScale = bone.localScale;
        m.SetLocalPositionAndRotation(bone.localPosition, bone.localRotation);
        mirrorOf[bone] = m;
        real.Add(bone);
        mirror.Add(m);
        return m;
    }

    private static SkinnedMeshRenderer Renderer(GameObject on, Transform root)
    {
        var r = on.AddComponent<SkinnedMeshRenderer>();
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.rootBone = root;
        return r;
    }

    /// <summary>The rim material: W/Peak_Glass with every property that shapes the look set here (a new material
    /// starts from the shader's defaults, where <c>_BaseColor</c>'s alpha is 0), after the shipped visor and lantern
    /// glass: no keywords, specular, inner glow and distortion off. Sets <see cref="rim"/>. Without the shader, a
    /// flat blended grey-blue.</summary>
    private Material GhostMaterial()
    {
        var shader = Shader.Find("W/Peak_Glass");
        rim = shader != null;
        if (!rim)
        {
            var flat = Unlit(depthOnly: false);
            flat.color = new Color(Tint.r, Tint.g, Tint.b, FlatAlpha);
            return flat;
        }
        var m = new Material(shader)
        {
            renderQueue = RenderQueue,
            hideFlags = HideFlags.HideAndDontSave,
        };
        var layer = new Color(Tint.r, Tint.g, Tint.b, 0f);
        m.SetColor("_BaseColor", Tint);
        m.SetColor("_Tint", Color.white);
        // The three paint layers: alpha 0 as on the shipped visors, and the same colour should one show anyway.
        m.SetColor("_Color1", layer);
        m.SetColor("_Color21", layer);
        m.SetColor("_Color3", layer);
        // Power 3 at scale 2: about 0.05 of the rim's opacity 45 degrees off the eye's line, half at 68, all by 78.
        m.SetFloat("_FresnelPower", 3f);
        m.SetFloat("_FresnelScale", 2f);
        m.SetFloat("_SphereFrenel", 0f);
        m.SetFloat(MinTransparencyId, FaceAlpha);
        m.SetFloat(MaxTransparencyId, GhostHand.Alpha);
        m.SetFloat("_Opacity", 1f);
        m.SetFloat("_VertexGhost", 0f);
        m.SetFloat("_Interactable", 0f);
        m.SetFloat("_InnerGlowIntensity", 0f);
        m.SetFloat("_SpecularIntensity", 0f);
        m.SetFloat("_AddSpecular", 0f);
        m.SetFloat("_TransparencyDistortion", 0f);
        m.SetFloat("_BaseSmooth", 0f);
        m.SetFloat("_BaseMetallic", 1f);
        return m;
    }

    /// <summary>Opacity of the flat fallback at full fade.</summary>
    private const float FlatAlpha = 0.3f;

    /// <summary>The twin's material: writes depth and no colour. Null without URP/Unlit (the UI shaders have no
    /// depth write to switch on).</summary>
    private static Material DepthMaterial() =>
        Shader.Find("Universal Render Pipeline/Unlit") != null ? Unlit(depthOnly: true) : null;

    /// <summary>URP/Unlit as transparent with culling off (its transparent variant ships in
    /// globalgamemanagers.assets), else the UI material. <paramref name="depthOnly"/> blends Zero/One and writes
    /// depth, one queue earlier.</summary>
    private static Material Unlit(bool depthOnly)
    {
        var shader = Shader.Find("Universal Render Pipeline/Unlit");
        int queue = depthOnly ? RenderQueue - 1 : RenderQueue;
        var m =
            shader != null
                ? new Material(shader) { renderQueue = queue }
                : UI.Common.UIMaterials.Create(Color.white, drawOnTop: false, renderQueue: queue);
        m.hideFlags = HideFlags.HideAndDontSave;
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 0f);
        m.SetFloat("_AlphaClip", 0f);
        m.SetFloat("_SrcBlend", (float)(depthOnly ? BlendMode.Zero : BlendMode.SrcAlpha));
        m.SetFloat("_DstBlend", (float)(depthOnly ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
        m.SetFloat("_SrcBlendAlpha", (float)(depthOnly ? BlendMode.Zero : BlendMode.One));
        m.SetFloat(
            "_DstBlendAlpha",
            (float)(depthOnly ? BlendMode.One : BlendMode.OneMinusSrcAlpha)
        );
        m.SetFloat("_ZWrite", depthOnly ? 1f : 0f);
        m.SetFloat("_Cull", (float)CullMode.Off);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.SetOverrideTag("RenderType", "Transparent");
        return m;
    }
}
