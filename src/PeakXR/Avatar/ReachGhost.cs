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
/// It looks like a hologram of the hand: grey-blue glass with a stronger grey-blue line around its silhouette.
/// The glass is the game's own <c>W/Peak_Glass</c> (visors, the lantern, the plane's windows; PEAK 3.1.0 data): its
/// forward pass blends SrcAlpha / OneMinusSrcAlpha without writing depth. Its pixel program (all 64 forward
/// variants of the D3D11 bytecode) ends in alpha = lerp(F, 1, <c>_MaxTransparency</c>) * <c>_Opacity</c>, with
/// F = saturate((1 - N.V)^<c>_FresnelPower</c> * <c>_FresnelScale</c>) and 1 - F on back faces: Max is the opacity
/// of the middle, the edge always reaches 1, and Opacity scales both. <c>_MinTransparency</c> never reaches alpha;
/// it only mixes into the colour, against a screen-space texture sample that is probably the scene behind (the
/// slot is unnamed in the data). Run ghost-5 set Max 0.9 for a rim and got an evenly filled hand.
/// The shader culls nothing, so a depth-only twin (URP/Unlit) draws first and leaves only the nearest surface: no
/// back face fills the hand in, and no finger shows through the palm. The line is an inverted hull: a third
/// renderer on a copy of the hand's triangles pushed <see cref="HullWidth"/> out along their normals
/// (<see cref="BuildHull"/>), back faces only, drawn between the twin and the glass. The shell's far side is behind
/// the hand, so the twin's depth hides it everywhere but the ring outside the silhouette, where it peeks out; the
/// glass covers only the silhouette's inside and cannot hide the ring. The body's own materials at a dithered half
/// read as a solid glove (run ghost-4), URP/Lit washed out on sand (ghost-3), flat URP/Unlit was a featureless
/// silhouette (#199).
/// Local only: a renderer on the rig side, never sent. LateUpdate allocates nothing and poses only what shows.
/// </summary>
internal sealed class ReachGhost : MonoBehaviour
{
    // The twin, then the hull one queue later, then the glass. After every depth-tested transparent of the mod (3200
    // at most) and the game: the twin writes depth over the hand's clear middle, and anything behind it drawn later
    // would get a hand-shaped hole.
    private const int RenderQueue = 3989;

    /// <summary>Grey-blue; the glass shader lights it, so it brightens in the sun.</summary>
    private static readonly Color Tint = new(0.5f, 0.65f, 0.85f, 1f);

    /// <summary>The outline: a stronger grey-blue, unlit, so it reads the same in sun, shade and at night.</summary>
    private static readonly Color HullTint = new(0.25f, 0.4f, 0.7f, 1f);

    /// <summary>The glass's opacity where the hand faces the eye (<c>_MaxTransparency</c>); it rises to 1 at grazing
    /// angles. Run ghost-5 had 0.9.</summary>
    private const float MiddleAlpha = 0.35f;

    /// <summary>How far the outline's shell stands off the hand, metres at a drawn hand factor of 1.</summary>
    private const float HullWidth = 0.005f;

    /// <summary>A vertex belongs to a hand from this much weight on the hand's bones.</summary>
    private const float MinHandWeight = 0.01f;

    private static readonly int OpacityId = Shader.PropertyToID("_Opacity");

    /// <summary>The self-test hides the ghosts to read what is behind them.</summary>
    internal static bool HiddenForTest { get; set; }

    private sealed class Hand
    {
        public readonly GhostFade Fade = new();
        public Transform Root;

        /// <summary>One material on every submesh: the hand's triangles sit in slot 0, 1 or both by outfit.</summary>
        public Material Material;
        public SkinnedMeshRenderer Skin;

        /// <summary>Depth-only twin of <see cref="Skin"/>, drawn first.</summary>
        public SkinnedMeshRenderer Depth;

        /// <summary>The outline's shell, drawn between the twin and <see cref="Skin"/>; off without a hull mesh.</summary>
        public SkinnedMeshRenderer Hull;
        public Material HullMaterial;
        public Transform RealHand;

        /// <summary>Every bone that is not the hand's lands here: scale zero at the wrist pivot.</summary>
        public Transform Collapse;

        /// <summary>Real bones under the hand and their copies, a parent before its children.</summary>
        public Transform[] Real = Array.Empty<Transform>();
        public Transform[] Mirror = Array.Empty<Transform>();
        public float ShownAlpha = -1f;

        /// <summary>Gap of the last log line, metres; negative before the first.</summary>
        public float LoggedGap = -1f;

        /// <summary>Real time the next log line may come at.</summary>
        public float NextLogAt;
    }

    // A logged ghost logs again only once its gap has moved this far (a hand parked at the eye flickered the fade at
    // its threshold and logged the same 0.05 m 26 times).
    private const float LogStep = 0.05f;

    // And at most this often, seconds: a hand moving past its reach changed the gap by LogStep 20 times a second.
    private const float LogEvery = 1f;

    private static ReachGhost instance;
    private readonly Hand left = new();
    private readonly Hand right = new();

    /// <summary>The character and mesh the ghosts were built for, and the pair the last build refused.</summary>
    private Character builtFor;
    private Mesh builtMesh;
    private Character failedFor;
    private Mesh failedMesh;
    private Material depthMaterial;

    /// <summary>The outline's shell for <see cref="builtMesh"/>, shared by both hands; null when it was refused.</summary>
    private Mesh hullMesh;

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
        if (
            on
            && h.Fade.Visible
            && Time.unscaledTime >= h.NextLogAt
            && (h.LoggedGap < 0f || Mathf.Abs(gap - h.LoggedGap) >= LogStep)
        )
        {
            h.LoggedGap = gap;
            h.NextLogAt = Time.unscaledTime + LogEvery;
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
                h.Material.SetFloat(OpacityId, alpha);
            else
                h.Material.color = new Color(Tint.r, Tint.g, Tint.b, FlatAlpha * alpha);
            h.HullMaterial.color = new Color(HullTint.r, HullTint.g, HullTint.b, alpha);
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
            if (hullMesh != null)
                Destroy(hullMesh);
            hullMesh = null;
            Plugin.Log.LogWarning(
                $"[avatar.local] ghost hands not built: {reason}, mesh {mesh.name}"
            );
            return false;
        }
        if (depthMaterial == null)
            depthMaterial = DepthMaterial();
        var oldHull = hullMesh;
        // Without the twin's depth the shell's far side would show through the middle of the hand.
        string outline = "needs the depth twin";
        hullMesh = depthMaterial != null ? BuildHull(mesh, bones, handL, handR, out outline) : null;
        int nl = BuildHand(left, true, handL, bones, mesh);
        int nr = BuildHand(right, false, handR, bones, mesh);
        if (oldHull != null)
            Destroy(oldHull);
        if (hullMesh == null)
            Plugin.Log.LogWarning(
                $"[avatar.local] ghost hands have no outline: {outline}, mesh {mesh.name}"
            );
        builtFor = c;
        builtMesh = mesh;
        failedFor = null;
        failedMesh = null;
        Plugin.Log.LogInfo(
            System.FormattableString.Invariant(
                $"[avatar.local] ghost hands: mesh {mesh.name}, {nl} + {nr} bones under the hands of {bones.Length}, {mesh.subMeshCount} submeshes, shader {ShaderName}, {(rim ? "rim" : "no W/Peak_Glass: flat")}, depth twin {(depthMaterial != null ? depthMaterial.shader.name : "none")}, outline {outline}"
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
            var hull = new GameObject("Hull");
            hull.transform.SetParent(root, false);
            h.Hull = Renderer(hull, root);
            h.Material = GhostMaterial();
            h.HullMaterial = Unlit(RenderQueue + 1, depthOnly: false, CullMode.Front);
            h.Hull.sharedMaterial = h.HullMaterial;
            // Without a depth shader the glass draws alone.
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
        h.Hull.sharedMesh = hullMesh;
        h.Hull.bones = mapped;
        h.Hull.localBounds = bounds;
        h.Hull.enabled = hullMesh != null;
        h.RealHand = realHand;
        h.ShownAlpha = -1f;
        return skinned;
    }

    /// <summary>The outline's shell for <paramref name="mesh"/>: the triangles that touch a hand, pushed
    /// <see cref="HullWidth"/> out, skinned to the same bone slots as the ghost. The game's body meshes are not
    /// readable (PEAK 3.1.0 data: every skinned mesh), so nothing is read from the mesh but its bind poses: a probe
    /// renderer bakes it with every bone on its bind pose, which gives the vertices, normals and triangles, and
    /// again with hand bones moved one metre, where a vertex moves by its weight on the moved bone. All weight off
    /// the hands goes to one bone outside them, which the ghost collapses like the rest. Null with the reason in
    /// <paramref name="note"/> when a step does not hold; otherwise the note is the shell's size.</summary>
    private static Mesh BuildHull(
        Mesh mesh,
        Transform[] bones,
        Transform handL,
        Transform handR,
        out string note
    )
    {
        var bind = mesh.bindposes;
        var probe = new GameObject("PeakXR.GhostHullProbe")
        {
            hideFlags = HideFlags.HideAndDontSave,
        };
        var baked = new Mesh { hideFlags = HideFlags.HideAndDontSave };
        try
        {
            var probes = new Transform[bind.Length];
            var hand = new List<int>();
            int rest = -1;
            float meshToWorld = 0f;
            for (int i = 0; i < bind.Length; i++)
            {
                var t = new GameObject("Bone").transform;
                t.SetParent(probe.transform, false);
                var pose = bind[i].inverse;
                t.SetPositionAndRotation(pose.GetColumn(3), pose.rotation);
                t.localScale = pose.lossyScale;
                if (!NearIdentity(t.localToWorldMatrix * bind[i]))
                {
                    note = $"bind pose {i} is no position, rotation and scale";
                    return null;
                }
                probes[i] = t;
                var b = bones[i];
                if (b != null && (b.IsChildOf(handL) || b.IsChildOf(handR)))
                    hand.Add(i);
                else if (rest < 0)
                    rest = i;
                if (b == handR)
                    meshToWorld = Mathf.Abs(bind[i].lossyScale.x * handR.lossyScale.x);
            }
            if (rest < 0 || meshToWorld < 1e-6f)
            {
                note = "no bone off the hands, or no hand bone slot";
                return null;
            }
            var skin = probe.AddComponent<SkinnedMeshRenderer>();
            // Baked only: it lives until the end of this frame and must not draw the body in its bind pose.
            skin.forceRenderingOff = true;
            skin.sharedMesh = mesh;
            skin.bones = probes;
            skin.BakeMesh(baked, false);
            var at = new List<Vector3>();
            var normals = new List<Vector3>();
            baked.GetVertices(at);
            baked.GetNormals(normals);
            var triangles = baked.triangles;
            if (at.Count == 0 || normals.Count != at.Count || triangles.Length == 0)
            {
                note = System.FormattableString.Invariant(
                    $"the bake gave {at.Count} vertices, {normals.Count} normals, {triangles.Length / 3} triangles"
                );
                return null;
            }
            // Three bones a bake, one along each axis.
            var skins = new Skin4[at.Count];
            var moved = new List<Vector3>(at.Count);
            for (int k = 0; k < hand.Count; k += 3)
            {
                int n = Mathf.Min(3, hand.Count - k);
                for (int a = 0; a < n; a++)
                    probes[hand[k + a]].position += Axis(a);
                skin.BakeMesh(baked, false);
                baked.GetVertices(moved);
                for (int a = 0; a < n; a++)
                    probes[hand[k + a]].position -= Axis(a);
                if (moved.Count != at.Count)
                {
                    note = "a bake changed the vertex count";
                    return null;
                }
                for (int v = 0; v < moved.Count; v++)
                {
                    var d = moved[v] - at[v];
                    for (int a = 0; a < n; a++)
                    {
                        if (d[a] >= MinHandWeight)
                            skins[v].Add(hand[k + a], d[a]);
                    }
                }
            }
            var slot = new int[at.Count];
            var points = new List<System.Numerics.Vector3>();
            var outward = new List<System.Numerics.Vector3>();
            var weights = new List<BoneWeight>();
            var indices = new List<int>();
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                if (
                    skins[triangles[t]].Total < MinHandWeight
                    && skins[triangles[t + 1]].Total < MinHandWeight
                    && skins[triangles[t + 2]].Total < MinHandWeight
                )
                    continue;
                for (int c = 0; c < 3; c++)
                {
                    int v = triangles[t + c];
                    // Slots are stored one up, so a fresh array reads "not taken".
                    if (slot[v] == 0)
                    {
                        points.Add(at[v].N());
                        outward.Add(normals[v].N());
                        var s = skins[v];
                        s.Close(rest);
                        weights.Add(
                            new BoneWeight
                            {
                                boneIndex0 = s.Bone0,
                                boneIndex1 = s.Bone1,
                                boneIndex2 = s.Bone2,
                                boneIndex3 = s.Bone3,
                                weight0 = s.Weight0,
                                weight1 = s.Weight1,
                                weight2 = s.Weight2,
                                weight3 = s.Weight3,
                            }
                        );
                        slot[v] = points.Count;
                    }
                    indices.Add(slot[v] - 1);
                }
            }
            if (indices.Count == 0)
            {
                note = "no triangle is weighted to a hand";
                return null;
            }
            // The ghost's root carries the hand's scale and the drawn factor, so the push is fixed in mesh units.
            var pushed = new System.Numerics.Vector3[points.Count];
            OutlineHull.Inflate(points, outward, HullWidth / meshToWorld, pushed);
            var vertices = new Vector3[pushed.Length];
            for (int i = 0; i < pushed.Length; i++)
                vertices[i] = pushed[i].U();
            var hull = new Mesh
            {
                name = "PeakXR.GhostHull",
                hideFlags = HideFlags.HideAndDontSave,
                vertices = vertices,
                boneWeights = weights.ToArray(),
                bindposes = bind,
                triangles = indices.ToArray(),
            };
            note = System.FormattableString.Invariant(
                $"{vertices.Length} vertices, {indices.Count / 3} triangles, pushed {HullWidth / meshToWorld:0.####} in the mesh for {HullWidth * 1000f:0.#} mm at a mesh-to-world scale of {meshToWorld:0.####}, {hand.Count} hand bones, the rest on slot {rest}"
            );
            return hull;
        }
        finally
        {
            Destroy(probe);
            Destroy(baked);
        }
    }

    private static Vector3 Axis(int a) =>
        a == 0 ? Vector3.right
        : a == 1 ? Vector3.up
        : Vector3.forward;

    private static bool NearIdentity(Matrix4x4 m)
    {
        var identity = Matrix4x4.identity;
        for (int i = 0; i < 16; i++)
        {
            if (Mathf.Abs(m[i] - identity[i]) > 2e-3f)
                return false;
        }
        return true;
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

    /// <summary>The glass material: W/Peak_Glass with every property that shapes the look set here (a new material
    /// starts from the shader's defaults, where <c>_BaseColor</c>'s alpha is 0), after the shipped visor and lantern
    /// glass: no keywords, specular, inner glow and distortion off. Sets <see cref="rim"/>. Without the shader, a
    /// flat blended grey-blue.</summary>
    private Material GhostMaterial()
    {
        var shader = Shader.Find("W/Peak_Glass");
        rim = shader != null;
        if (!rim)
        {
            var flat = Unlit(RenderQueue + 2, depthOnly: false, CullMode.Off);
            flat.color = new Color(Tint.r, Tint.g, Tint.b, FlatAlpha);
            return flat;
        }
        var m = new Material(shader)
        {
            renderQueue = RenderQueue + 2,
            hideFlags = HideFlags.HideAndDontSave,
        };
        var layer = new Color(Tint.r, Tint.g, Tint.b, 0f);
        m.SetColor("_BaseColor", Tint);
        m.SetColor("_Tint", Color.white);
        // The three paint layers: alpha 0 as on the shipped visors, and the same colour should one show anyway.
        m.SetColor("_Color1", layer);
        m.SetColor("_Color21", layer);
        m.SetColor("_Color3", layer);
        // Power 3 at scale 2: the middle's opacity holds until about 45 degrees off the eye's line, is halfway to
        // solid at 68 and solid by 78.
        m.SetFloat("_FresnelPower", 3f);
        m.SetFloat("_FresnelScale", 2f);
        m.SetFloat("_SphereFrenel", 0f);
        // Colour only (see the class comment); the value run ghost-5's look was judged with.
        m.SetFloat("_MinTransparency", 0.05f);
        m.SetFloat("_MaxTransparency", MiddleAlpha);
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
    /// depth write to switch on). Also Render.HiddenAreaMask's.</summary>
    internal static Material DepthMaterial() =>
        Shader.Find("Universal Render Pipeline/Unlit") != null
            ? Unlit(RenderQueue, depthOnly: true, CullMode.Off)
            : null;

    /// <summary>URP/Unlit as transparent (its transparent variant ships in globalgamemanagers.assets, and every pass
    /// takes its culling from <c>_Cull</c>), else the UI material. <paramref name="depthOnly"/> blends Zero/One and
    /// writes depth.</summary>
    private static Material Unlit(int queue, bool depthOnly, CullMode cull)
    {
        var shader = Shader.Find("Universal Render Pipeline/Unlit");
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
        m.SetFloat("_Cull", (float)cull);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.SetOverrideTag("RenderType", "Transparent");
        return m;
    }
}
