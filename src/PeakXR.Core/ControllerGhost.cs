using System;
using System.Collections.Generic;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>One shipped controller model (a webxr-input-profiles profile): its folder and per-hand file names.</summary>
public readonly struct ControllerProfile
{
    public readonly string Id;
    public readonly string LeftFile;
    public readonly string RightFile;

    public ControllerProfile(string id, string leftFile, string rightFile)
    {
        Id = id;
        LeftFile = leftFile;
        RightFile = rightFile;
    }

    public string File(bool left) => left ? LeftFile : RightFile;

    /// <summary>"profile/file": what a hand has loaded. Allocates; called only when the device name changes.</summary>
    public string Key(bool left) => Id + "/" + File(left);
}

/// <summary>
/// Which shipped model a controller gets from its device name (OpenXR interaction profile names, or OpenVR names
/// on the fallback path). Unknown names get the generic trigger/squeeze/thumbstick model, so every controller
/// shows something.
/// </summary>
public static class ControllerProfiles
{
    public static readonly ControllerProfile Index = new("valve-index", "left.glb", "right.glb");
    public static readonly ControllerProfile TouchV3 = new(
        "oculus-touch-v3",
        "left.glb",
        "right.glb"
    );
    public static readonly ControllerProfile TouchPlus = new(
        "meta-quest-touch-plus",
        "left.glb",
        "right.glb"
    );
    public static readonly ControllerProfile TouchPro = new(
        "meta-quest-touch-pro",
        "left.glb",
        "right.glb"
    );
    public static readonly ControllerProfile Vive = new("htc-vive", "none.glb", "none.glb");
    public static readonly ControllerProfile Reverb = new(
        "hp-mixed-reality",
        "left.glb",
        "right.glb"
    );
    public static readonly ControllerProfile Generic = new(
        "generic-trigger-squeeze-thumbstick",
        "left.glb",
        "right.glb"
    );

    public static readonly ControllerProfile[] Shipped =
    {
        Index,
        TouchV3,
        TouchPlus,
        TouchPro,
        Vive,
        Reverb,
        Generic,
    };

    /// <summary>The profile for <paramref name="deviceName"/>; rules run in order, case-insensitive.</summary>
    public static ControllerProfile For(string deviceName)
    {
        if (
            string.IsNullOrEmpty(deviceName)
            || Has(deviceName, "Cosmos")
            || Has(deviceName, "Focus")
        )
            return Generic;
        if (Has(deviceName, "Touch Plus"))
            return TouchPlus;
        if (Has(deviceName, "Pro Touch") || Has(deviceName, "Touch Pro"))
            return TouchPro;
        if (Has(deviceName, "Index") || Has(deviceName, "Knuckles"))
            return Index;
        if (Has(deviceName, "Oculus") || Has(deviceName, "Quest") || Has(deviceName, "Touch"))
            return TouchV3;
        if (Has(deviceName, "Vive"))
            return Vive;
        if (Has(deviceName, "Reverb"))
            return Reverb;
        // Steam Frame (OpenXR "Steam Frame Controller OpenXR", OpenVR "frame_controller") lands here: no
        // webxr-input-profiles model yet (immersive-web/webxr-input-profiles#283).
        return Generic;
    }

    /// <summary>A Steam Frame controller, which <see cref="For"/> sends to the generic model: its face buttons get
    /// their own names (#448).</summary>
    public static bool IsSteamFrame(string deviceName) =>
        !string.IsNullOrEmpty(deviceName) && Has(deviceName, "Frame");

    /// <summary>A controller whose left face buttons are printed X and Y (Touch, Reverb, Cosmos, Focus), for button
    /// names (#448). Cosmos and Focus are read by name: <see cref="For"/> sends them to the generic model.</summary>
    public static bool LeftXY(string deviceName)
    {
        string id = For(deviceName).Id;
        return id == TouchV3.Id
            || id == TouchPlus.Id
            || id == TouchPro.Id
            || id == Reverb.Id
            || (
                !string.IsNullOrEmpty(deviceName)
                && (Has(deviceName, "Cosmos") || Has(deviceName, "Focus"))
            );
    }

    static bool Has(string name, string part) =>
        name.Contains(part, StringComparison.OrdinalIgnoreCase);
}

/// <summary>A drawable piece of a ghost model: the body, or the mesh of one physical control. Unity grip space,
/// Unity winding (front faces clockwise); <see cref="Shade"/> is the baked light per vertex.</summary>
public sealed class ControllerGhostPart
{
    /// <summary>"body", or the glTF node the control was found at.</summary>
    public string Node;
    public Vector3[] Positions;
    public Vector3[] Normals;
    public float[] Shade;
    public int[] Triangles;
}

/// <summary>
/// A controller model split for hints: a body plus one part per physical control, and where each
/// <see cref="VRControl"/> sits, all in Unity grip space. Built once per loaded file, so the hint renderer only
/// swaps materials and button labels can point their leaders at the real button.
/// </summary>
public sealed class ControllerGhostModel
{
    /// <summary>How far StickUp and StickDown sit from the stick's centre, toward the fingers and away.</summary>
    public const float StickFlick = 0.0075f;

    const int Controls = 8;
    const string Squeeze = "xr_standard_squeeze_pressed_value";
    const string SqueezeMirror = "xr_standard_squeeze_pressed_mirror_value";
    const string Touchpad = "xr_standard_touchpad_pressed_value";
    const string Thumbstick = "xr_standard_thumbstick_pressed_value";

    static readonly Vector3 Light = Vector3.Normalize(new Vector3(0.3f, 0.4f, 0.87f));
    static readonly string[] TriggerNodes = { "xr_standard_trigger_pressed_value" };
    static readonly string[] GripNodes = { Squeeze };
    static readonly string[] PrimaryNodes =
    {
        "a_button_pressed_value",
        "x_button_pressed_value",
        Touchpad,
    };
    static readonly string[] SecondaryNodes =
    {
        "b_button_pressed_value",
        "y_button_pressed_value",
        Touchpad,
    };
    static readonly string[] StickNodes = { Thumbstick, Touchpad };
    static readonly string[] MenuNodes = { "menu_pressed_value", Touchpad };

    public ControllerGhostPart[] Parts;
    readonly int[] partFor = new int[Controls];
    readonly Vector3[] spots = new Vector3[Controls];
    readonly bool[] hasSpot = new bool[Controls];

    /// <summary>Index into <see cref="Parts"/> of the mesh that is <paramref name="c"/>, or -1 (no mesh, or
    /// no node).</summary>
    public int PartFor(VRControl c) => partFor[(int)c];

    /// <summary>Where <paramref name="c"/> is on this model, in grip space; false when the model has no node
    /// for it.</summary>
    public bool TrySpot(VRControl c, out Vector3 grip)
    {
        grip = spots[(int)c];
        return hasSpot[(int)c];
    }

    /// <summary>
    /// Which parts and markers light this frame: a part is lit when any control it serves is marked (the stick
    /// serves three controls, the Vive touchpad six), a control with no part lights its marker. Allocation-free.
    /// </summary>
    /// <param name="partOn">Length <see cref="Parts"/>.Length.</param>
    /// <param name="markerOn">Length 8, by <c>(int)VRControl</c>.</param>
    public void LitParts(
        ControllerHintMarks marks,
        bool left,
        int frame,
        bool[] partOn,
        bool[] markerOn
    )
    {
        Array.Clear(partOn, 0, partOn.Length);
        Array.Clear(markerOn, 0, markerOn.Length);
        for (int c = 0; c < Controls; c++)
        {
            if (!marks.Lit(left, (VRControl)c, frame))
                continue;
            if (partFor[c] >= 0)
                partOn[partFor[c]] = true;
            else
                markerOn[c] = true;
        }
    }

    /// <summary>Baked light for a grip-space normal: 0.55 facing away, 1 facing the light.</summary>
    public static float Shade(Vector3 gripNormal) =>
        0.55f + 0.45f * MathF.Max(0f, Vector3.Dot(gripNormal, Light));

    /// <summary>The control a VR Guide demo button means; false for <see cref="GuideButton.None"/>.</summary>
    public static bool ControlFor(GuideButton b, out VRControl c)
    {
        c = b switch
        {
            GuideButton.Grip => VRControl.Grip,
            GuideButton.Trigger => VRControl.Trigger,
            GuideButton.Lower => VRControl.Primary,
            GuideButton.Upper => VRControl.Secondary,
            GuideButton.Menu => VRControl.Menu,
            _ => VRControl.StickClick,
        };
        return b != GuideButton.None;
    }

    /// <summary>webxr-input-profiles node names that can stand for <paramref name="c"/>, best first.</summary>
    internal static string[] NodeCandidates(VRControl c) =>
        c switch
        {
            VRControl.Trigger => TriggerNodes,
            VRControl.Grip => GripNodes,
            VRControl.Primary => PrimaryNodes,
            VRControl.Secondary => SecondaryNodes,
            VRControl.Menu => MenuNodes,
            _ => StickNodes,
        };

    /// <summary>The model's glTF coordinates in Unity grip space. WebXR grip space is the OpenXR grip pose and Unity
    /// flips OpenXR's Z (<see cref="GripFrame"/>), so Z flips; an in-game alignment fix belongs here.</summary>
    static Vector3 ToGrip(Vector3 v) => new(v.X, v.Y, -v.Z);

    public static ControllerGhostModel Build(GlbModel model)
    {
        var g = new ControllerGhostModel();
        var chosen = new int[Controls];
        var groupOf = new Dictionary<int, int>();
        var groupNodes = new List<int>();
        for (int c = 0; c < Controls; c++)
        {
            chosen[c] = -1;
            foreach (var name in NodeCandidates((VRControl)c))
            {
                chosen[c] = model.Find(name);
                if (chosen[c] >= 0)
                    break;
            }
            if (chosen[c] >= 0 && !groupOf.ContainsKey(chosen[c]))
            {
                groupOf[chosen[c]] = groupNodes.Count;
                groupNodes.Add(chosen[c]);
            }
        }
        // The Vive has a squeeze button on each side; both are the grip.
        int grip = chosen[(int)VRControl.Grip];
        int mirror = model.Find(SqueezeMirror);
        if (grip >= 0 && mirror >= 0 && !groupOf.ContainsKey(mirror))
            groupOf[mirror] = groupOf[grip];

        // builders[0] is the body, builders[1 + group] a control's part.
        var builders = new PartBuilder[groupNodes.Count + 1];
        for (int i = 0; i < builders.Length; i++)
            builders[i] = new PartBuilder();
        var stack = new Stack<(int node, int owner)>();
        foreach (int r in model.Roots)
            stack.Push((r, 0));
        while (stack.Count > 0)
        {
            var (node, owner) = stack.Pop();
            if (groupOf.TryGetValue(node, out int group))
                owner = group + 1; // the nearest chosen ancestor wins
            var n = model.Nodes[node];
            if (n.Mesh >= 0)
                builders[owner].Add(model.Meshes[n.Mesh], model.World(node));
            foreach (int child in n.Children)
                stack.Push((child, owner));
        }

        var parts = new List<ControllerGhostPart>();
        var partOfBuilder = new int[builders.Length];
        for (int i = 0; i < builders.Length; i++)
        {
            partOfBuilder[i] = builders[i].Empty ? -1 : parts.Count;
            if (!builders[i].Empty)
                parts.Add(builders[i].Part(i == 0 ? "body" : model.Nodes[groupNodes[i - 1]].Name));
        }
        g.Parts = parts.ToArray();

        for (int c = 0; c < Controls; c++)
        {
            if (chosen[c] < 0)
            {
                g.partFor[c] = -1;
                continue;
            }
            var b = 1 + groupOf[chosen[c]];
            g.partFor[c] = partOfBuilder[b];
            g.hasSpot[c] = true;
            g.spots[c] = builders[b].Empty
                ? ToGrip(model.World(chosen[c]).Translation)
                : builders[b].Centre;
        }
        g.spots[(int)VRControl.StickUp] += new Vector3(0f, -StickFlick, 0f);
        g.spots[(int)VRControl.StickDown] += new Vector3(0f, StickFlick, 0f);
        return g;
    }

    /// <summary>Collects one part's triangles in grip space.</summary>
    sealed class PartBuilder
    {
        readonly List<Vector3> positions = new();
        readonly List<Vector3> normals = new();
        readonly List<float> shade = new();
        readonly List<int> triangles = new();
        Vector3 min = new(float.MaxValue);
        Vector3 max = new(float.MinValue);

        public bool Empty => positions.Count == 0;

        /// <summary>Centre of the bounds.</summary>
        public Vector3 Centre => (min + max) * 0.5f;

        public void Add(GlbPrimitive[] primitives, Matrix4x4 world)
        {
            // The Z flip reverses the winding; a mirrored node (negative determinant) reverses it back (glTF draws
            // its faces clockwise).
            bool reverse = world.GetDeterminant() >= 0f;
            foreach (var p in primitives)
            {
                int first = positions.Count;
                for (int v = 0; v < p.Positions.Length; v++)
                {
                    var pos = ToGrip(Vector3.Transform(p.Positions[v], world));
                    positions.Add(pos);
                    min = Vector3.Min(min, pos);
                    max = Vector3.Max(max, pos);
                    if (p.Normals == null)
                    {
                        // No normals in the file: unshaded.
                        normals.Add(Vector3.Zero);
                        shade.Add(1f);
                        continue;
                    }
                    var n = ToGrip(Vector3.TransformNormal(p.Normals[v], world));
                    if (n.LengthSquared() > 0f)
                        n = Vector3.Normalize(n);
                    normals.Add(n);
                    shade.Add(Shade(n));
                }
                for (int t = 0; t + 2 < p.Indices.Length; t += 3)
                {
                    triangles.Add(first + p.Indices[t]);
                    triangles.Add(first + p.Indices[reverse ? t + 2 : t + 1]);
                    triangles.Add(first + p.Indices[reverse ? t + 1 : t + 2]);
                }
            }
        }

        public ControllerGhostPart Part(string node) =>
            new()
            {
                Node = node,
                Positions = positions.ToArray(),
                Normals = normals.ToArray(),
                Shade = shade.ToArray(),
                Triangles = triangles.ToArray(),
            };
    }
}

/// <summary>
/// Fades a ghost model in while hints show and out after them. It lingers a moment after the last hint, so a hint
/// that blinks (a guide demo between loops) does not make the model pop.
/// </summary>
public sealed class ControllerGhostFade
{
    public float Linger = 0.5f;
    public float InSeconds = 0.15f;
    public float OutSeconds = 0.3f;

    float sinceHint = float.MaxValue;

    public float Alpha { get; private set; }

    public float Update(bool hinted, float dt)
    {
        sinceHint = hinted ? 0f : sinceHint + dt;
        Alpha =
            hinted || sinceHint < Linger
                ? MathF.Min(1f, Alpha + dt / InSeconds)
                : MathF.Max(0f, Alpha - dt / OutSeconds);
        return Alpha;
    }

    public void Reset()
    {
        sinceHint = float.MaxValue;
        Alpha = 0f;
    }
}

/// <summary>
/// Which hands and controls hint sources marked, by frame. Sources mark every frame they show; a mark counts on its
/// own frame and the next, so a renderer that runs before a source in the frame still sees it.
/// </summary>
public sealed class ControllerHintMarks
{
    const int Never = int.MinValue / 2;
    const int Controls = 8;

    readonly int[] shown = { Never, Never };
    readonly int[] lit = new int[2 * Controls];

    public ControllerHintMarks()
    {
        Array.Fill(lit, Never);
    }

    /// <summary>A hint shows on this hand: the model shows, nothing lights.</summary>
    public void Show(bool left, int frame) => shown[left ? 0 : 1] = frame;

    /// <summary>A hint means <paramref name="c"/> on this hand: the model shows and the control lights.</summary>
    public void Mark(bool left, VRControl c, int frame)
    {
        Show(left, frame);
        lit[(left ? 0 : Controls) + (int)c] = frame;
    }

    public bool Shown(bool left, int frame) => Recent(shown[left ? 0 : 1], frame);

    public bool Lit(bool left, VRControl c, int frame) =>
        Recent(lit[(left ? 0 : Controls) + (int)c], frame);

    static bool Recent(int at, int frame) => unchecked((uint)(frame - at)) <= 1u;
}
