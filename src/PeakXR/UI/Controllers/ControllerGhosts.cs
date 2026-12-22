using System;
using System.Collections.Generic;
using System.IO;
using PeakXR.Core;
using PeakXR.Rig;
using PeakXR.UI.Common;
using PeakXR.UI.World;
using PeakXR.VR;
using PeakXR.XRInput;
using UnityEngine;
using UnityEngine.Rendering;
using NVector3 = System.Numerics.Vector3;

namespace PeakXR.UI.Controllers;

/// <summary>
/// Draws each hand's controller model (assets/controllers, picked by device name through Core
/// <see cref="ControllerProfiles"/>) as a ghost on the rig hand while <see cref="ControllerHints"/> marks it, with the
/// marked controls' parts lit. The ghost draws on top of everything (the game's hand mesh around the grip would hide it), under
/// the labels. A model loads when the controller's profile changes, not per frame, and stays loaded with the ghost
/// off: label leaders read its button spots.
/// Where a menu takes the laser and no scout hand stands at the controllers (<see cref="StandsIn"/>), the models show
/// without a hint and solid: there is no hand to see through them, and the faint ghost is lost on bright water (#338).
/// </summary>
internal sealed class ControllerGhosts : MonoBehaviour
{
    internal static ControllerGhosts Instance { get; private set; }

    private static string modelDir;

    private readonly HandGhost leftHand = new(true);
    private readonly HandGhost rightHand = new(false);

    private HandGhost Ghost(bool left) => left ? leftHand : rightHand;

    /// <summary>The model loaded for <paramref name="left"/>'s controller, or null.</summary>
    internal ControllerGhostModel Model(bool left) => Ghost(left).Model;

    /// <summary>Where <paramref name="c"/> is on the hand's controller, in the hand's space: the loaded model's
    /// spot, or the Index table (<see cref="ControllerLabels"/>), turned back onto the physical controller
    /// (<see cref="XRInputSampler.ControllerInHand"/>, #423).</summary>
    internal static NVector3 Spot(VRControl c, bool left) =>
        (
            XRInputSampler.ControllerInHand(left)
            * ControllerLabels
                .Spot(c, left, Instance != null ? Instance.Model(left) : null)
                .ToUnity()
        ).ToNumerics();

    /// <summary>The name printed on <paramref name="left"/>'s controller for <paramref name="c"/> (#448).</summary>
    internal static string Glyph(VRControl c, bool left) =>
        ControllerLabels.Glyph(c, left, XRInputSampler.ControllerName(left));

    /// <summary>As <see cref="Glyph"/> for a text naming the button to press, null where <paramref name="left"/>'s
    /// connected controller has no printed face buttons (Vive wand, WMR) (#448). Allocates; call on a change.</summary>
    internal static string PrintedGlyph(VRControl c, bool left) =>
        ControllerLabels.PrintedGlyph(
            c,
            left,
            XRInputSampler.ControllerName(left),
            XRInputSampler.ControllerUsages(left)
        );

    /// <summary>The loaded model's own spot for <paramref name="c"/> in grip space, with no table fallback; false with
    /// no model or no node for it.</summary>
    internal static bool TryModelSpot(bool left, VRControl c, out NVector3 grip)
    {
        grip = default;
        var model = Instance != null ? Instance.Model(left) : null;
        return model != null && model.TrySpot(c, out grip);
    }

    /// <summary>Self-test: the hand's loaded key ("profile/file"), its ghost's alpha and root; false with no model.</summary>
    internal static bool TryState(
        bool left,
        out string profile,
        out float alpha,
        out Transform root
    )
    {
        profile = null;
        alpha = 0f;
        root = null;
        if (Instance == null)
            return false;
        var g = Instance.Ghost(left);
        if (g.Model == null)
            return false;
        profile = g.LoadedKey;
        alpha = g.Fade.Alpha;
        root = g.Root != null ? g.Root.transform : null;
        return true;
    }

    /// <summary>Self-test: <paramref name="c"/>'s part or marker is lit on the hand's ghost.</summary>
    internal static bool Lit(bool left, VRControl c) =>
        Instance != null && Instance.Ghost(left).IsLit(c);

    /// <summary>A menu takes the laser with no scout hand at the controllers: no character (the title, its popups, a
    /// notice over a load), or the view off the body (spectating, the chase view, a cutscene;
    /// <see cref="RigDriver.ViewOnBody"/>).</summary>
    private static bool StandsIn =>
        LaserPointer.Showing && (Character.localCharacter == null || !RigDriver.ViewOnBody);

    private void Awake() => Instance = this;

    private void LateUpdate()
    {
        var rig = VRRig.Instance;
        bool standsIn = StandsIn;
        leftHand.Tick(rig != null ? rig.LeftHand : null, standsIn);
        rightHand.Tick(rig != null ? rig.RightHand : null, standsIn);
    }

    private void OnDestroy()
    {
        leftHand.Destroy();
        rightHand.Destroy();
        if (Instance == this)
            Instance = null;
    }

    private static string ModelPath(ControllerProfile profile, bool left) =>
        Path.Combine(
            modelDir ??= Path.Combine(
                Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? ".",
                "controllers"
            ),
            profile.Id,
            profile.File(left)
        );

    /// <summary>One hand: its loaded model, meshes and materials, and the ghost under the rig hand.</summary>
    private sealed class HandGhost
    {
        private const int Controls = 8;
        private const float MarkerMeters = 0.015f;
        private const float BodyAlpha = 0.32f;
        private const float LitAlpha = 0.95f;
        private static readonly Color GhostColor = new(0.85f, 0.92f, 1f);

        // A mid tone: it stands off the title's bright water and a dark sky alike.
        private static readonly Color SolidColor = new(0.42f, 0.47f, 0.54f);

        private static Mesh markerMesh;

        private readonly bool left;
        private readonly string side;

        /// <summary>Keys that failed to load: not retried, logged once.</summary>
        private readonly HashSet<string> failed = new(StringComparer.Ordinal);
        private readonly bool[] markerOn = new bool[Controls];
        private readonly MeshRenderer[] markers = new MeshRenderer[Controls];

        private string cachedName;
        private Mesh[] meshes;
        private MeshRenderer[] parts;
        private bool[] partOn;
        private bool[] partLit;
        private Material body,
            lit;
        private float lastAlpha = -1f;
        private bool solid;

        public readonly ControllerGhostFade Fade = new();
        public ControllerGhostModel Model;
        public string LoadedKey;
        public GameObject Root;

        public HandGhost(bool left)
        {
            this.left = left;
            side = left ? "left" : "right";
        }

        public bool IsLit(VRControl c)
        {
            if (Model == null || partLit == null || Root == null || !Root.activeSelf)
                return false;
            int p = Model.PartFor(c);
            return p >= 0 ? partLit[p] : markerOn[(int)c];
        }

        /// <param name="hand">The rig hand the model sits on.</param>
        /// <param name="standsIn">The model stands in for the hand: shown without a hint, and solid.</param>
        public void Tick(Transform hand, bool standsIn)
        {
            var name = XRInputSampler.ControllerName(left);
            if (!ReferenceEquals(name, cachedName))
            {
                cachedName = name;
                // A sleeping or lost controller keeps its model.
                if (name != null)
                    Load(ControllerProfiles.For(name));
            }

            if (
                !VRSession.Active
                || !ControllerGhostFeature.Enabled.Value
                || hand == null
                || Model == null
            )
            {
                Fade.Reset();
                Hide();
                return;
            }
            bool hinted = ControllerHints.Shown(left);
            float alpha = Fade.Update(
                VRInput.Hand(left).Tracked && (hinted || standsIn),
                Time.unscaledDeltaTime
            );
            // Kept through the fade out, when neither holds any more.
            if (standsIn || hinted)
                SetSolid(standsIn);
            if (alpha <= 0f)
            {
                Hide();
                return;
            }

            if (Root == null)
                Build(hand);
            else if (Root.transform.parent != hand)
            {
                Root.transform.SetParent(hand, false);
                SetLayer(hand.gameObject.layer);
            }
            // Each tick: the hand's turn off the controller can settle after the ghost is built (#423).
            Root.transform.localRotation = XRInputSampler.ControllerInHand(left);
            if (!Root.activeSelf)
                Root.SetActive(true);
            if (Mathf.Abs(alpha - lastAlpha) >= 1f / 255f || (alpha >= 1f && lastAlpha < 1f))
            {
                lastAlpha = alpha;
                SetAlpha(body, (solid ? 1f : BodyAlpha) * alpha);
                SetAlpha(lit, LitAlpha * alpha);
            }

            Model.LitParts(ControllerHints.Marks, left, Time.frameCount, partOn, markerOn);
            for (int p = 0; p < parts.Length; p++)
            {
                if (partOn[p] == partLit[p])
                    continue;
                partLit[p] = partOn[p];
                parts[p].sharedMaterial = partOn[p] ? lit : body;
            }
            for (int c = 0; c < Controls; c++)
            {
                var m = markers[c];
                if (m != null && m.gameObject.activeSelf != markerOn[c])
                    m.gameObject.SetActive(markerOn[c]);
            }
        }

        /// <summary>The see-through ghost over the scout's hand, or a solid model in place of one, which then needs the
        /// depth test: its near side covers its far side.</summary>
        private void SetSolid(bool value)
        {
            if (solid == value)
                return;
            solid = value;
            if (body != null)
                ApplyLook();
        }

        private void ApplyLook()
        {
            body.color = solid ? SolidColor : GhostColor;
            var test = (int)(solid ? CompareFunction.LessEqual : CompareFunction.Always);
            SetDepth(body, test);
            SetDepth(lit, test);
            // The colour above is opaque: the next tick writes the fade's alpha back.
            lastAlpha = -1f;
        }

        private void SetDepth(Material m, int test)
        {
            m.SetInt("_ZTest", test);
            // Read by the fallback shader, as UIMaterials.Create sets it.
            m.SetInt("unity_GUIZTestMode", test);
            m.SetInt("_ZWrite", solid ? 1 : 0);
        }

        private void Hide()
        {
            if (Root != null && Root.activeSelf)
                Root.SetActive(false);
        }

        private void Load(ControllerProfile profile)
        {
            var key = profile.Key(left);
            if (string.Equals(key, LoadedKey, StringComparison.Ordinal) || failed.Contains(key))
                return;
            Mesh[] built = null;
            try
            {
                // shortcut: synchronous load (a few ms) at controller connect; move the parse to a worker thread if a connect hitch shows
                var model = ControllerGhostModel.Build(
                    Glb.Read(File.ReadAllBytes(ModelPath(profile, left)))
                );
                built = new Mesh[model.Parts.Length];
                int triangles = 0;
                for (int p = 0; p < built.Length; p++)
                {
                    built[p] = MakeMesh(model.Parts[p], key);
                    triangles += model.Parts[p].Triangles.Length / 3;
                }
                Unload();
                Model = model;
                meshes = built;
                LoadedKey = key;
                partOn = new bool[built.Length];
                Plugin.Log.LogInfo(
                    $"[ui.controllers] {side}: {key} ({built.Length} parts, {triangles} triangles)"
                );
            }
            catch (Exception e)
            {
                if (built != null)
                    foreach (var m in built)
                        if (m != null)
                            UnityEngine.Object.Destroy(m);
                failed.Add(key);
                // The parser's own reasons name no path; IO errors would, so only their kind is logged.
                var reason = e is FormatException ? e.Message : e.GetType().Name;
                var fallback = Model != null ? "keeps " + LoadedKey : "labels use the Index layout";
                Plugin.Log.LogWarning(
                    $"[ui.controllers] {side}: cannot load {key}: {reason}; {fallback}"
                );
            }
        }

        private static Mesh MakeMesh(ControllerGhostPart part, string key)
        {
            int n = part.Positions.Length;
            var vertices = new Vector3[n];
            var normals = new Vector3[n];
            var colors = new Color[n];
            for (int v = 0; v < n; v++)
            {
                var p = part.Positions[v];
                var nm = part.Normals[v];
                float s = part.Shade[v];
                vertices[v] = new Vector3(p.X, p.Y, p.Z);
                normals[v] = new Vector3(nm.X, nm.Y, nm.Z);
                colors[v] = new Color(s, s, s, 1f);
            }
            var mesh = new Mesh
            {
                name = "PeakXR_ControllerGhost " + key + " " + part.Node,
                hideFlags = HideFlags.HideAndDontSave,
                indexFormat = n > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16,
            };
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.colors = colors;
            mesh.triangles = part.Triangles;
            mesh.RecalculateBounds();
            return mesh;
        }

        private void Build(Transform hand)
        {
            if (body == null)
            {
                body = NewMaterial(GhostColor, 3000);
                var g = ButtonLabelStyle.GlyphColor;
                lit = NewMaterial(new Color(g.X, g.Y, g.Z, LitAlpha), 3001);
                ApplyLook();
            }
            if (markerMesh == null)
                markerMesh = UIMaterials.SphereMesh();
            lastAlpha = -1f;

            Root = new GameObject(left ? "PeakXR_ControllerGhost_L" : "PeakXR_ControllerGhost_R");
            var root = Root.transform;
            root.SetParent(hand, false);
            parts = new MeshRenderer[meshes.Length];
            partLit = new bool[meshes.Length];
            for (int p = 0; p < meshes.Length; p++)
                parts[p] = Setup(
                    UIMaterials.MeshObject(Model.Parts[p].Node, meshes[p], body, root)
                );
            for (int c = 0; c < Controls; c++)
            {
                markerOn[c] = false;
                markers[c] = null;
                if (Model.PartFor((VRControl)c) >= 0)
                    continue;
                var go = UIMaterials.MeshObject("Marker" + (VRControl)c, markerMesh, lit, root);
                go.transform.localPosition = ControllerLabels
                    .Spot((VRControl)c, left, Model)
                    .ToUnity();
                go.transform.localScale = Vector3.one * MarkerMeters;
                go.SetActive(false);
                markers[c] = Setup(go);
            }
            SetLayer(hand.gameObject.layer);
        }

        private static MeshRenderer Setup(GameObject go)
        {
            var r = go.GetComponent<MeshRenderer>();
            r.sortingOrder = DrawOrder.ControllerGhost;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return r;
        }

        private static Material NewMaterial(Color color, int queue)
        {
            var m = UIMaterials.Create(color, drawOnTop: true, renderQueue: queue);
            m.SetInt("_Cull", (int)CullMode.Back);
            m.hideFlags = HideFlags.HideAndDontSave;
            return m;
        }

        private static void SetAlpha(Material m, float a)
        {
            var c = m.color;
            c.a = a;
            m.color = c;
        }

        private void SetLayer(int layer)
        {
            foreach (var t in Root.GetComponentsInChildren<Transform>(true))
                t.gameObject.layer = layer;
        }

        /// <summary>Destroys the ghost and the meshes built from the file; the shared marker sphere is Unity's own and
        /// stays.</summary>
        public void Unload()
        {
            if (Root != null)
                UnityEngine.Object.Destroy(Root);
            Root = null;
            parts = null;
            partLit = null;
            Array.Clear(markers, 0, markers.Length);
            Array.Clear(markerOn, 0, markerOn.Length);
            if (meshes != null)
                foreach (var m in meshes)
                    if (m != null)
                        UnityEngine.Object.Destroy(m);
            meshes = null;
            Model = null;
            LoadedKey = null;
        }

        /// <summary>Also drops the materials, when the component goes.</summary>
        public void Destroy()
        {
            Unload();
            if (body != null)
                UnityEngine.Object.Destroy(body);
            if (lit != null)
                UnityEngine.Object.Destroy(lit);
            body = lit = null;
        }
    }
}
