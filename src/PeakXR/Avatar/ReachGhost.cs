using System;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.UI.Common;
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
/// It looks like the drawn hand, see-through (<see cref="GhostHand.Alpha"/>): each submesh wears its own material's
/// colour (the skin colour, or the outfit's texture and tint for gloves and sleeves), lit by URP/Lit as transparent.
/// Only the always-loaded copy of URP/Lit (globalgamemanagers.assets) has the transparent variant; the scenes'
/// copies lack it, so a ghost that draws opaque means Shader.Find returned one of those. A depth-only twin draws first, so only the nearest
/// surface shows: no finger doubles up over the palm, and with culling off the mirrored left hand cannot draw
/// inside out.
/// Local only: a renderer on the rig side, never sent. LateUpdate allocates nothing and poses only what shows.
/// </summary>
internal sealed class ReachGhost : MonoBehaviour
{
    private const int RenderQueue = 3100;

    private static readonly int SkinColorId = Shader.PropertyToID("_SkinColor");
    private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    /// <summary>Where a source material may keep its colour texture: the game's W/ shaders, URP, built-in.</summary>
    private static readonly int[] TextureIds =
    {
        Shader.PropertyToID("_BaseTexture"),
        BaseMapId,
        Shader.PropertyToID("_MainTex"),
    };

    private sealed class Hand
    {
        public readonly GhostFade Fade = new();
        public Transform Root;

        /// <summary>One see-through material per submesh, and the colour each wears at full strength.</summary>
        public Material[] Materials = Array.Empty<Material>();
        public Color[] Tints = Array.Empty<Color>();
        public SkinnedMeshRenderer Skin;

        /// <summary>Depth-only twin of <see cref="Skin"/>, drawn just before it.</summary>
        public SkinnedMeshRenderer Depth;
        public Material DepthMaterial;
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
    private readonly List<Material> sourceMaterials = new();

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
        instance != null
        && instance.right.Materials.Length > 0
        && instance.right.Materials[0] != null
            ? instance.right.Materials[0].shader.name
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
        if (!h.Fade.Visible)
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
        {
            Dress(h, null);
            h.Root.gameObject.SetActive(true);
        }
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
            for (int i = 0; i < h.Materials.Length; i++)
            {
                var col = h.Tints[i];
                col.a = GhostHand.Alpha * alpha;
                h.Materials[i].color = col;
            }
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
        var slots = new System.Text.StringBuilder();
        Dress(left, null);
        Dress(right, slots);
        Plugin.Log.LogInfo(
            System.FormattableString.Invariant(
                $"[avatar.local] ghost hands: mesh {mesh.name}, {nl} + {nr} bones under the hands of {bones.Length}, {mesh.subMeshCount} submeshes, shader {ShaderName}, slots {slots}"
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
            h.DepthMaterial = GhostMaterial(depthOnly: true);
        }
        if (h.Materials.Length != mesh.subMeshCount)
        {
            foreach (var m in h.Materials)
                Destroy(m);
            h.Materials = new Material[mesh.subMeshCount];
            h.Tints = new Color[mesh.subMeshCount];
            for (int i = 0; i < h.Materials.Length; i++)
                h.Materials[i] = GhostMaterial(depthOnly: false);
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
        h.Skin.sharedMaterials = h.Materials;
        var depthMaterials = new Material[mesh.subMeshCount];
        for (int i = 0; i < depthMaterials.Length; i++)
            depthMaterials[i] = h.DepthMaterial;
        h.Depth.sharedMaterials = depthMaterials;
        // Fixed in the root's space (about 0.5 m in the world at full size), so the body's bounds never cull it.
        var bounds = new Bounds(
            Vector3.zero,
            Vector3.one * (0.5f / Mathf.Max(1e-4f, Mathf.Abs(realHand.lossyScale.x)))
        );
        foreach (var r in new[] { h.Skin, h.Depth })
        {
            r.sharedMesh = mesh;
            r.bones = mapped;
            r.localBounds = bounds;
        }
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

    /// <summary>Gives each submesh of <paramref name="h"/> the look of the character's own material in that slot: the
    /// skin colour on the skin slot (slot 0, the one the game tints with <c>_SkinColor</c>, CharacterCustomization.cs:280,
    /// 291), the colour texture and _BaseColor on the outfit's slots (gloves, sleeves; same mesh, so same UVs). Read again on every
    /// show, since the skin colour changes without a mesh swap. Allocates nothing unless <paramref name="log"/> is
    /// given.</summary>
    private void Dress(Hand h, System.Text.StringBuilder log)
    {
        var skin = builtFor != null ? builtFor.refs.mainRenderer : null;
        if (skin == null)
            return;
        skin.GetSharedMaterials(sourceMaterials);
        for (int i = 0; i < h.Materials.Length; i++)
        {
            var src = i < sourceMaterials.Count ? sourceMaterials[i] : null;
            var tint = Color.white;
            Texture texture = null;
            if (src != null && i == 0 && src.HasColor(SkinColorId))
                tint = src.GetColor(SkinColorId);
            else if (src != null)
            {
                // The game's W/ outfit materials tint their texture with _BaseColor (an aviator suit is brown).
                if (src.HasColor(BaseColorId))
                    tint = src.GetColor(BaseColorId);
                foreach (int id in TextureIds)
                {
                    if (src.HasTexture(id) && src.GetTexture(id) != null)
                    {
                        texture = src.GetTexture(id);
                        break;
                    }
                }
            }
            h.Tints[i] = tint;
            if (h.Materials[i].HasTexture(BaseMapId))
                h.Materials[i].SetTexture(BaseMapId, texture);
            log?.Append(
                System.FormattableString.Invariant(
                    $"{(i > 0 ? ", " : "")}{i}: {(texture != null ? "texture " + texture.name : "colour " + ColorUtility.ToHtmlStringRGB(tint))}"
                )
            );
        }
        h.ShownAlpha = -1f;
    }

    /// <summary>A see-through lit material: URP/Lit as transparent, else URP/Unlit, else the UI material. Not
    /// Internal-Colored first: the body mesh's vertex colours mark the outfit (BodyGhost), and it multiplies by them;
    /// URP Lit and Unlit ignore vertex colours. <paramref name="depthOnly"/> makes the twin that writes depth and no
    /// colour, one queue earlier. Culling is off on both: the depth pass leaves only the nearest face.</summary>
    private static Material GhostMaterial(bool depthOnly)
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null || !shader.isSupported)
            shader = Shader.Find("Universal Render Pipeline/Unlit");
        int queue = depthOnly ? RenderQueue - 1 : RenderQueue;
        var material =
            shader != null
                ? new Material(shader) { renderQueue = queue }
                : UIMaterials.Create(Color.white, drawOnTop: false, renderQueue: queue);
        material.SetFloat("_Surface", 1f);
        material.SetFloat("_Blend", 0f);
        material.SetFloat("_AlphaClip", 0f);
        material.SetFloat("_SrcBlend", (float)(depthOnly ? BlendMode.Zero : BlendMode.SrcAlpha));
        material.SetFloat(
            "_DstBlend",
            (float)(depthOnly ? BlendMode.One : BlendMode.OneMinusSrcAlpha)
        );
        material.SetFloat("_SrcBlendAlpha", (float)(depthOnly ? BlendMode.Zero : BlendMode.One));
        material.SetFloat(
            "_DstBlendAlpha",
            (float)(depthOnly ? BlendMode.One : BlendMode.OneMinusSrcAlpha)
        );
        material.SetFloat("_ZWrite", depthOnly ? 1f : 0f);
        material.SetFloat("_Cull", (float)CullMode.Off);
        // A soft sheen: the environment's Fresnel reflection brightens the silhouette's edge against the sand.
        material.SetFloat("_Metallic", 0f);
        material.SetFloat("_Smoothness", 0.5f);
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.SetOverrideTag("RenderType", "Transparent");
        material.color = new Color(1f, 1f, 1f, GhostHand.Alpha);
        return material;
    }
}
