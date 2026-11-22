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
/// It looks like the drawn hand, see-through: each submesh wears a clone of the body's own material in that slot, so
/// the game's W/Character shader draws the glove or skin exactly as on the body. That shader is opaque only (every
/// pass blends One/Zero and writes depth, PEAK 3.1.0 data), so the see-through is its own <c>_Opacity</c> at
/// <see cref="GhostHand.Alpha"/>, the fade the game tweens at CharacterCustomization.cs:609-638. An opaque pass can
/// only fade by dropping pixels, and its programs carry an 8x8 Bayer table, so a screen-door is expected; that
/// <c>_Opacity</c> drives it is not read from the bytecode (needs an in-game look). A copy lit by URP/Lit as transparent was tried first: the knight glove's dark brown
/// came out a pale tan that vanished on sand (run ghost-3, #199). The dither is per screen pixel and depth-tested, so
/// no finger doubles up over the palm, and the shader culls nothing, so the mirrored left hand cannot draw inside out.
/// Local only: a renderer on the rig side, never sent. LateUpdate allocates nothing and poses only what shows.
/// </summary>
internal sealed class ReachGhost : MonoBehaviour
{
    /// <summary>W/Character's dithered fade, 1 solid (CharacterCustomization.cs:33).</summary>
    private static readonly int OpacityId = Shader.PropertyToID("_Opacity");

    /// <summary>W/Character's first-person hiding of the outfit near the camera (HideTheBody.cs:31).</summary>
    private static readonly int VertexGhostId = Shader.PropertyToID("_VertexGhost");

    /// <summary>W/Character's status flash (CharacterCustomization.cs:31); a clone would keep it mid-tween.</summary>
    private static readonly int StatusGlowId = Shader.PropertyToID("_StatusGlow");

    /// <summary>The self-test hides the ghosts to read what is behind them.</summary>
    internal static bool HiddenForTest { get; set; }

    private sealed class Hand
    {
        public readonly GhostFade Fade = new();
        public Transform Root;

        /// <summary>One clone of the body's material per submesh; null until the body has one for the slot.</summary>
        public Material[] Materials = Array.Empty<Material>();
        public SkinnedMeshRenderer Skin;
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
            foreach (var m in h.Materials)
            {
                if (m != null)
                    m.SetFloat(OpacityId, GhostHand.Alpha * alpha);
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
                $"[avatar.local] ghost hands: mesh {mesh.name}, {nl} + {nr} bones under the hands of {bones.Length}, {mesh.subMeshCount} submeshes, see-through by _Opacity {GhostHand.Alpha:0.00} dither, slots {slots}"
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
            h.Skin = root.gameObject.AddComponent<SkinnedMeshRenderer>();
            h.Skin.shadowCastingMode = ShadowCastingMode.Off;
            h.Skin.receiveShadows = false;
            h.Skin.rootBone = root;
        }
        if (h.Materials.Length != mesh.subMeshCount)
        {
            foreach (var m in h.Materials)
            {
                if (m != null)
                    Destroy(m);
            }
            // Dress fills them from the body's materials.
            h.Materials = new Material[mesh.subMeshCount];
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
        h.Skin.sharedMesh = mesh;
        h.Skin.bones = mapped;
        h.Skin.localBounds = bounds;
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

    /// <summary>Gives each submesh of <paramref name="h"/> a clone of the character's own material in that slot, as
    /// it is now: skin colour, outfit textures and layers (CharacterCustomization.cs:280-294), with the first-person
    /// hiding and the status flash off. Read again on every show, since the skin colour and an outfit with as many
    /// submeshes change without a rebuild. Allocates nothing once the clones exist, unless <paramref name="log"/> is
    /// given.</summary>
    private void Dress(Hand h, System.Text.StringBuilder log)
    {
        var skin = builtFor != null ? builtFor.refs.mainRenderer : null;
        if (skin == null)
            return;
        skin.GetSharedMaterials(sourceMaterials);
        bool created = false;
        for (int i = 0; i < h.Materials.Length; i++)
        {
            // A mesh with more submeshes than the body has materials draws the rest with the last one, like Unity.
            var src =
                sourceMaterials.Count > 0
                    ? sourceMaterials[Mathf.Min(i, sourceMaterials.Count - 1)]
                    : null;
            var m = h.Materials[i];
            if (src != null && m == null)
            {
                m = new Material(src) { hideFlags = HideFlags.HideAndDontSave };
                h.Materials[i] = m;
                created = true;
            }
            else if (src != null)
            {
                if (m.shader != src.shader)
                    m.shader = src.shader;
                m.CopyPropertiesFromMaterial(src);
            }
            if (m != null)
            {
                m.SetFloat(VertexGhostId, 0f);
                m.SetFloat(StatusGlowId, 0f);
            }
            if (log != null)
            {
                log.Append(i > 0 ? ", " : "").Append(i).Append(": ");
                // Without _Opacity the slot cannot fade: it draws solid.
                log.Append(
                    m == null ? "no material"
                    : src == null ? "kept " + m.name
                    : $"{src.name} ({m.shader.name}{(m.HasFloat(OpacityId) ? "" : ", no _Opacity, solid")})"
                );
            }
        }
        if (created)
            h.Skin.sharedMaterials = h.Materials;
        h.ShownAlpha = -1f;
    }
}
