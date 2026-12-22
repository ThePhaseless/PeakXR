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
/// <see cref="ControllerProfiles"/>; a Steam Frame's comes from the player's own SteamVR, <see cref="SteamFrameModels"/>,
/// and one of the others stands in until it is read, #467) as a ghost on the rig hand while <see cref="ControllerHints"/>
/// marks it, with the marked controls' parts lit. It mirrors the real controller while it shows (#466): a part moves
/// and changes colour with its control (<see cref="GhostLooks"/>), a dot stands for a control the model has no mesh
/// of, and a small finger dot lies where a finger rests. The ghost draws on top of everything (the game's hand mesh
/// around the grip would hide it), under the labels. A model loads when the controller's profile changes, not per
/// frame, and stays loaded with the ghost off: label leaders read its button spots.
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

    /// <summary>Self-test: <paramref name="c"/>'s part or dot is lit on the hand's ghost.</summary>
    internal static bool Lit(bool left, VRControl c) =>
        Instance != null && Instance.Ghost(left).IsLit(c);

    /// <summary>Self-test: both models show as this device with these inputs, instead of the real controllers, which
    /// scripted hands do not move. Null gives the real ones back.</summary>
    internal static (
        string Device,
        ControllerLayout Layout,
        ControllerSample Sample
    )? Test { get; set; }

    /// <summary>Self-test: the part that is <paramref name="c"/> on the hand's shown ghost (the first of the Vive's two
    /// grip halves); false with none.</summary>
    internal static bool TryPart(
        bool left,
        GhostControl c,
        out ControllerGhostPart part,
        out Transform at,
        out GhostLook look
    )
    {
        part = null;
        at = null;
        look = GhostLook.Rest;
        return Instance != null && Instance.Ghost(left).TryPart(c, out part, out at, out look);
    }

    /// <summary>Self-test: the dot that stands for <paramref name="c"/> on the hand's ghost; false while it is
    /// hidden.</summary>
    internal static bool TryDot(bool left, GhostControl c, out Transform at, out GhostLook look)
    {
        at = null;
        look = GhostLook.Rest;
        return Instance != null && Instance.Ghost(left).TryDot(c, finger: false, out at, out look);
    }

    /// <summary>Self-test: the finger dot on <paramref name="c"/> on the hand's ghost; false while it is
    /// hidden.</summary>
    internal static bool TryFinger(bool left, GhostControl c, out Transform at)
    {
        at = null;
        return Instance != null && Instance.Ghost(left).TryDot(c, finger: true, out at, out _);
    }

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

    /// <summary>A sphere on the ghost: a control the model has no mesh of, or a finger on a control.</summary>
    private sealed class Dot
    {
        public GhostControl Control;

        /// <summary>The <see cref="VRControl"/> whose hint lights it, or -1.</summary>
        public int Hint = -1;
        public bool Finger;

        /// <summary>The part a finger dot lies on, or -1.</summary>
        public int Part = -1;
        public MeshRenderer Renderer;

        // What it was last drawn from: a dot starts hidden, as nothing pressed, touched or hinted leaves it.
        public GhostInput Input;
        public bool Hinted;
        public GhostLook Look;
    }

    /// <summary>One hand: its loaded model, meshes and materials, and the ghost under the rig hand.</summary>
    private sealed class HandGhost
    {
        private const int Controls = 8;
        private const int Looks = 4;

        // The queue orders the ghost: any control over the resting ones, dots over parts, a finger over both.
        private const int Queue = 3000;

        private static Mesh sphere;

        /// <summary>The frame a hand last built a Steam Frame model in: one hand's meshes a frame.</summary>
        private static int builtFrame = -1;

        private readonly bool left;
        private readonly string side;

        /// <summary>Keys that failed to load: not retried, logged once.</summary>
        private readonly HashSet<string> failed = new(StringComparer.Ordinal);
        private readonly bool[] markerOn = new bool[Controls];

        // By GhostLook.
        private readonly Material[] partLooks = new Material[Looks];
        private readonly Material[] dotLooks = new Material[Looks];

        private string cachedName;

        /// <summary>The controller is a Steam Frame, and its own model has not been taken yet.</summary>
        private bool wantsReal;
        private Mesh[] meshes;
        private MeshRenderer[] parts;
        private bool[] partOn;
        private GhostInput[] partInput;
        private GhostLook[] partLook;
        private Dot[] dots;
        private Material fingerRim,
            fingerCore;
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

        private bool Showing => Root != null && Root.activeSelf;

        public bool IsLit(VRControl c)
        {
            if (!Showing)
                return false;
            int p = Model.PartFor(c);
            if (p >= 0)
                return partLook[p] >= GhostLook.Hint;
            foreach (var d in dots)
                if (d.Hint == (int)c)
                    return d.Look >= GhostLook.Hint && d.Renderer.gameObject.activeSelf;
            return false;
        }

        public bool TryPart(
            GhostControl c,
            out ControllerGhostPart part,
            out Transform at,
            out GhostLook look
        )
        {
            int p = Showing ? PartOf(c) : -1;
            part = p >= 0 ? Model.Parts[p] : null;
            at = p >= 0 ? parts[p].transform : null;
            look = p >= 0 ? partLook[p] : GhostLook.Rest;
            return p >= 0;
        }

        public bool TryDot(GhostControl c, bool finger, out Transform at, out GhostLook look)
        {
            at = null;
            look = GhostLook.Rest;
            if (!Showing)
                return false;
            foreach (var d in dots)
            {
                if (d.Control != c || d.Finger != finger || !d.Renderer.gameObject.activeSelf)
                    continue;
                at = d.Renderer.transform;
                look = d.Look;
                return true;
            }
            return false;
        }

        /// <summary>The first part that is <paramref name="c"/>, or -1.</summary>
        private int PartOf(GhostControl c)
        {
            for (int p = 0; p < Model.Parts.Length; p++)
                if (Model.Parts[p].Control == c)
                    return p;
            return -1;
        }

        /// <param name="hand">The rig hand the model sits on.</param>
        /// <param name="standsIn">The model stands in for the hand: shown without a hint, and solid.</param>
        public void Tick(Transform hand, bool standsIn)
        {
            var test = Test;
            var name = test.HasValue ? test.Value.Device : XRInputSampler.ControllerName(left);
            if (!ReferenceEquals(name, cachedName))
            {
                cachedName = name;
                // A sleeping or lost controller keeps its model.
                if (name != null)
                {
                    wantsReal = ControllerProfiles.IsSteamFrame(name);
                    if (!wantsReal || SteamFrameModels.Get(left) == null)
                        LoadStandIn(ControllerProfiles.For(name));
                }
            }
            if (wantsReal && builtFrame != Time.frameCount)
                TakeReal();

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
            bool hinted = test.HasValue || ControllerHints.Shown(left);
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
                for (int i = 0; i < Looks; i++)
                {
                    SetAlpha(partLooks[i], GhostLooks.Alpha((GhostLook)i, solid) * alpha);
                    SetAlpha(dotLooks[i], GhostLooks.Alpha(DotLook(i), solid) * alpha);
                }
                SetAlpha(fingerRim, GhostLooks.LitAlpha * alpha);
                SetAlpha(fingerCore, GhostLooks.LitAlpha * alpha);
            }

            Model.LitParts(ControllerHints.Marks, left, Time.frameCount, partOn, markerOn);
            XRInputSampler.Inputs(left, out var layout, out var sample);
            if (test.HasValue)
                (_, layout, sample) = test.Value;
            for (int p = 0; p < parts.Length; p++)
                MovePart(p, layout, sample);
            for (int d = 0; d < dots.Length; d++)
                MoveDot(dots[d], layout, sample);
        }

        private void MovePart(int p, in ControllerLayout layout, in ControllerSample sample)
        {
            var part = Model.Parts[p];
            if (part.Control == GhostControl.Body)
                return;
            var input = GhostInput.Of(part.Control, layout, sample);
            if (input.Differs(partInput[p]))
            {
                partInput[p] = input;
                part.Pose(input, out var pos, out var rot);
                parts[p]
                    .transform.SetLocalPositionAndRotation(
                        pos.ToUnity(),
                        new Quaternion(rot.X, rot.Y, rot.Z, rot.W)
                    );
            }
            var look = GhostLooks.Of(input, partOn[p], partLook[p]);
            if (look == partLook[p])
                return;
            partLook[p] = look;
            parts[p].sharedMaterial = partLooks[(int)look];
        }

        private void MoveDot(Dot d, in ControllerLayout layout, in ControllerSample sample)
        {
            var input = GhostInput.Of(d.Control, layout, sample);
            // A finger dot asks the part under it instead, which MovePart has just coloured.
            bool hinted = d.Finger
                ? d.Part >= 0 && partLook[d.Part] != GhostLook.Rest
                : d.Hint >= 0 && markerOn[d.Hint];
            if (!d.Finger)
            {
                var look = GhostLooks.Of(input, hinted, d.Look);
                if (look != d.Look)
                {
                    d.Look = look;
                    d.Renderer.sharedMaterial = dotLooks[(int)look];
                }
            }
            if (hinted == d.Hinted && !input.Differs(d.Input))
                return;
            d.Hinted = hinted;
            d.Input = input;
            float size = d.Finger
                ? GhostLooks.FingerMeters(input, hinted)
                : GhostLooks.DotMeters(d.Control, input, hinted);
            var go = d.Renderer.gameObject;
            if (size > 0f)
            {
                go.transform.localScale = Vector3.one * size;
                if (d.Finger)
                    go.transform.localPosition = Model.FingerAt(d.Control, input, left).ToUnity();
            }
            if (go.activeSelf != size > 0f)
                go.SetActive(size > 0f);
        }

        /// <summary>A dot at Rest only shows while its control is part pulled, so it takes the pressed look.</summary>
        private static GhostLook DotLook(int look) =>
            look == (int)GhostLook.Rest ? GhostLook.Press : (GhostLook)look;

        /// <summary>The see-through ghost over the scout's hand, or a solid model in place of one, which then needs the
        /// depth test: its near side covers its far side. The dots draw over it either way: a stand-in model's own shell
        /// can bury them (the Steam Frame's buttons sit inside the generic one).</summary>
        private void SetSolid(bool value)
        {
            if (solid == value)
                return;
            solid = value;
            if (fingerRim != null)
                ApplyLook();
        }

        private void ApplyLook()
        {
            var test = (int)(solid ? CompareFunction.LessEqual : CompareFunction.Always);
            for (int i = 0; i < Looks; i++)
            {
                partLooks[i].color = ToColor(GhostLooks.Color((GhostLook)i, solid));
                dotLooks[i].color = ToColor(GhostLooks.Color(DotLook(i), solid));
                SetDepth(partLooks[i], test);
            }
            // The colours above are opaque: the next tick writes the fade's alpha back.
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

        /// <summary>The shipped model. Its own method, as <see cref="TakeReal"/>: a lambda in <see cref="Tick"/> would
        /// allocate each frame.</summary>
        private void LoadStandIn(ControllerProfile profile) =>
            // shortcut: synchronous load (a few ms) at controller connect; move the parse to a worker thread if a connect hitch shows
            Load(
                profile.Key(left),
                () =>
                    ControllerGhostModel.Build(
                        Glb.Read(File.ReadAllBytes(ModelPath(profile, left)))
                    )
            );

        /// <summary>Puts the Steam Frame's own model in place of the stand-in once it is read.</summary>
        private void TakeReal()
        {
            if (SteamFrameModels.Get(left) == null)
                return;
            wantsReal = false;
            builtFrame = Time.frameCount;
            Load(SteamFrameModels.Key(left), () => SteamFrameModels.Get(left));
        }

        private void Load(string key, Func<ControllerGhostModel> read)
        {
            if (string.Equals(key, LoadedKey, StringComparison.Ordinal) || failed.Contains(key))
                return;
            Mesh[] built = null;
            try
            {
                var model = read();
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
            if (fingerRim == null)
            {
                for (int i = 0; i < Looks; i++)
                {
                    partLooks[i] = NewMaterial(Queue + (i == (int)GhostLook.Rest ? 0 : 1));
                    dotLooks[i] = NewMaterial(Queue + 2);
                }
                fingerRim = NewMaterial(Queue + 3);
                fingerRim.color = ToColor(GhostLooks.FingerRim);
                fingerCore = NewMaterial(Queue + 4);
                fingerCore.color = ToColor(GhostLooks.Finger);
                ApplyLook();
            }
            if (sphere == null)
                sphere = UIMaterials.SphereMesh();
            lastAlpha = -1f;

            Root = new GameObject(left ? "PeakXR_ControllerGhost_L" : "PeakXR_ControllerGhost_R");
            var root = Root.transform;
            root.SetParent(hand, false);
            parts = new MeshRenderer[meshes.Length];
            partInput = new GhostInput[meshes.Length];
            partLook = new GhostLook[meshes.Length];
            for (int p = 0; p < meshes.Length; p++)
                parts[p] = Setup(
                    UIMaterials.MeshObject(
                        Model.Parts[p].Node,
                        meshes[p],
                        partLooks[(int)GhostLook.Rest],
                        root
                    )
                );
            BuildDots(root);
            SetLayer(hand.gameObject.layer);
        }

        private void BuildDots(Transform root)
        {
            var built = new List<Dot>();
            for (int c = 0; c < Controls; c++)
            {
                var control = (VRControl)c;
                if (Model.PartFor(control) < 0)
                    built.Add(
                        ControlDot(
                            ControllerGhostModel.ControlOf(control),
                            c,
                            ControllerLabels.Spot(control, left, Model),
                            root
                        )
                    );
                // One finger for the stick's three controls, and none for the grip, which the fingers always wrap.
                if (
                    control is not (VRControl.Grip or VRControl.StickUp or VRControl.StickDown)
                    && Model.Owns(control)
                )
                    built.Add(FingerDot(ControllerGhostModel.ControlOf(control), root));
            }
            for (var c = GhostControl.East; c <= GhostControl.Bumper; c++)
                if (PartOf(c) >= 0)
                    built.Add(FingerDot(c, root));
            if (PartOf(GhostControl.Pad) < 0)
                built.Add(
                    ControlDot(
                        GhostControl.Pad,
                        -1,
                        Model.FingerAt(GhostControl.Pad, default, left),
                        root
                    )
                );
            if (Model.TrySpot(GhostControl.Stylus, out var tip))
                built.Add(ControlDot(GhostControl.Stylus, -1, tip, root));
            built.Add(FingerDot(GhostControl.Pad, root));
            if (Model.TrySpot(GhostControl.Thumbrest, out _))
                built.Add(FingerDot(GhostControl.Thumbrest, root));
            dots = built.ToArray();
        }

        private Dot ControlDot(GhostControl control, int hint, NVector3 at, Transform root)
        {
            var go = UIMaterials.MeshObject(
                hint >= 0 ? "Dot" + (VRControl)hint : "Dot" + control,
                sphere,
                dotLooks[(int)GhostLook.Rest],
                root
            );
            go.transform.localPosition = at.ToUnity();
            go.SetActive(false);
            return new Dot
            {
                Control = control,
                Hint = hint,
                Renderer = Setup(go),
            };
        }

        /// <summary>A finger on <paramref name="control"/>: a dark ball with a white one inside, drawn over it. It hangs
        /// under the control's part, which carries it along.</summary>
        private Dot FingerDot(GhostControl control, Transform root)
        {
            int p = PartOf(control);
            var go = UIMaterials.MeshObject(
                "Finger" + control,
                sphere,
                fingerRim,
                p >= 0 ? parts[p].transform : root
            );
            var core = UIMaterials.MeshObject("Core", sphere, fingerCore, go.transform);
            core.transform.localScale = Vector3.one * GhostLooks.FingerCore;
            Setup(core);
            go.SetActive(false);
            return new Dot
            {
                Control = control,
                Finger = true,
                Part = p,
                Renderer = Setup(go),
            };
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

        private static Material NewMaterial(int queue)
        {
            var m = UIMaterials.Create(Color.white, drawOnTop: true, renderQueue: queue);
            m.SetInt("_Cull", (int)CullMode.Back);
            m.hideFlags = HideFlags.HideAndDontSave;
            return m;
        }

        private static Color ToColor(NVector3 c) => new(c.X, c.Y, c.Z);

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

        /// <summary>Destroys the ghost and the meshes built from the file; the shared dot sphere is Unity's own and
        /// stays.</summary>
        public void Unload()
        {
            if (Root != null)
                UnityEngine.Object.Destroy(Root);
            Root = null;
            parts = null;
            partInput = null;
            partLook = null;
            dots = null;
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
            for (int i = 0; i < Looks; i++)
            {
                Drop(ref partLooks[i]);
                Drop(ref dotLooks[i]);
            }
            Drop(ref fingerRim);
            Drop(ref fingerCore);
        }

        private static void Drop(ref Material m)
        {
            if (m != null)
                UnityEngine.Object.Destroy(m);
            m = null;
        }
    }
}
