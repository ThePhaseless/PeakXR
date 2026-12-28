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
/// Which shipped model a controller gets from its device name (OpenXR interaction profile names).
/// Unknown names get the generic trigger/squeeze/thumbstick model, so every controller shows something.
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
        if (Has(deviceName, "Index"))
            return Index;
        if (Has(deviceName, "Oculus") || Has(deviceName, "Quest") || Has(deviceName, "Touch"))
            return TouchV3;
        if (Has(deviceName, "Vive"))
            return Vive;
        if (Has(deviceName, "Reverb"))
            return Reverb;
        // Steam Frame on OpenXR ("Steam Frame Controller OpenXR") lands here: no webxr-input-profiles model yet
        // (immersive-web/webxr-input-profiles#283). The generic one stands in until SteamVR's own model is loaded
        // (ControllerGhostModel.FromSteamVR), or when it cannot be.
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
    /// <summary>"body", or what the file calls the control: its glTF node, its SteamVR component, or "dpad_up" and so on for
    /// the arms cut from one D-pad.</summary>
    public string Node;
    public Vector3[] Positions;

    /// <summary>Zero where the file has none.</summary>
    public Vector3[] Normals;

    /// <summary>Null when the file has none; glTF's, so V runs down from the image's first row.</summary>
    public Vector2[] UVs;
    public float[] Shade;
    public int[] Triangles;

    /// <summary>Index into the file's materials, or -1. Set only on a runtime's model.</summary>
    public int Material = -1;

    /// <summary>Which of the runtime's moving nodes carries it (<see cref="RuntimeNodes"/>), or -1.</summary>
    public int Moved = -1;

    /// <summary>Centre of its bounds at rest.</summary>
    public Vector3 Centre;

    /// <summary>The physical control this mesh is.</summary>
    public GhostControl Control;

    /// <summary>Its end poses: fully pressed and, for a stick, tilted all the way each way.</summary>
    public GhostMove Press;
    public GhostMove Right;
    public GhostMove Left;
    public GhostMove Up;
    public GhostMove Down;

    /// <summary>Where the part stands for <paramref name="i"/>, as a move of its baked mesh: zero and identity at
    /// rest. Allocation-free.</summary>
    public void Pose(in GhostInput i, out Vector3 pos, out Quaternion rot)
    {
        pos = Vector3.Zero;
        rot = Quaternion.Identity;
        // Outermost first, as the models nest a stick: press, then sideways, then forward.
        Press.Apply(i.Press, ref pos, ref rot);
        (i.Axes.X > 0f ? Right : Left).Apply(MathF.Abs(i.Axes.X), ref pos, ref rot);
        (i.Axes.Y > 0f ? Up : Down).Apply(MathF.Abs(i.Axes.Y), ref pos, ref rot);
    }
}

/// <summary>
/// A controller model split for hints: a body plus one part per physical control, and where each
/// <see cref="VRControl"/> sits, all in Unity grip space. Built once per loaded file, so the renderer only
/// moves parts and swaps materials, and button labels can point their leaders at the real button.
/// </summary>
public sealed partial class ControllerGhostModel
{
    /// <summary>How far StickUp and StickDown sit from the stick's centre, toward the fingers and away.</summary>
    public const float StickFlick = 0.0075f;

    const int Controls = 8;
    const string Squeeze = "xr_standard_squeeze_pressed_value";
    const string SqueezeMirror = "xr_standard_squeeze_pressed_mirror_value";
    const string Touchpad = "xr_standard_touchpad_pressed_value";
    const string TouchpadFinger = "xr_standard_touchpad_axes_touched_value";
    const string TouchpadX = "xr_standard_touchpad_xaxis_touched_";
    const string TouchpadY = "xr_standard_touchpad_yaxis_touched_";
    const string Thumbstick = "xr_standard_thumbstick_pressed_value";
    const string ThumbstickX = "xr_standard_thumbstick_xaxis_pressed_";
    const string ThumbstickY = "xr_standard_thumbstick_yaxis_pressed_";
    const string ThumbrestNode = "thumbrest_pressed_value";

    /// <summary>The Touch Pro's stylus tip replaces the strap at the end of the handle: the body within this of its lowest
    /// point.</summary>
    const float StylusEnd = 0.003f;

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

    // VALUE.002 and VALUE.004 are the Reverb's menu button (left, right); no other shipped file has a VALUE node.
    static readonly string[] MenuNodes =
    {
        "menu_pressed_value",
        "VALUE.002",
        "VALUE.004",
        Touchpad,
    };

    public ControllerGhostPart[] Parts;
    readonly int[] partFor = new int[Controls];
    readonly Vector3[] spots = new Vector3[Controls];
    readonly bool[] hasSpot = new bool[Controls];

    /// <summary>Parts lit together with another: the Vive's second squeeze button, a Steam Frame's X and Y with its
    /// B.</summary>
    (int Part, int With)[] twins = Array.Empty<(int, int)>();
    Vector3? thumbrest;
    Vector3? stylus;

    /// <summary>The model says where a finger on its pad is: at rest and at each edge.</summary>
    bool hasPad;
    Vector3 padRest,
        padRight,
        padLeft,
        padUp,
        padDown;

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

    /// <summary>The physical control <paramref name="c"/> is on a controller that has it.</summary>
    public static GhostControl ControlOf(VRControl c) =>
        c switch
        {
            VRControl.Trigger => GhostControl.Trigger,
            VRControl.Grip => GhostControl.Grip,
            VRControl.Primary => GhostControl.Primary,
            VRControl.Secondary => GhostControl.Secondary,
            VRControl.Menu => GhostControl.Menu,
            _ => GhostControl.Stick,
        };

    /// <summary>The part <paramref name="c"/> lights is <paramref name="c"/> itself, or <paramref name="c"/> has no part
    /// and stands as its own dot; false where it borrows the touchpad, whose finger is the Pad's to show.</summary>
    public bool Owns(VRControl c) => PartFor(c) < 0 || Parts[PartFor(c)].Control == ControlOf(c);

    /// <summary>Where a control no hint names is, in grip space. The thumbrest: false where the model has none. The stylus
    /// tip: the handle's end on every shipped model, since no file marks it; only a controller that reports a stylus force
    /// (Touch Pro) ever shows it. East, West, North and Bumper: their part's centre, on a model that has them (Steam
    /// Frame). False for the rest.</summary>
    public bool TrySpot(GhostControl c, out Vector3 grip)
    {
        var spot = c switch
        {
            GhostControl.Thumbrest => thumbrest,
            GhostControl.Stylus => stylus,
            GhostControl.East or GhostControl.West or GhostControl.North or GhostControl.Bumper =>
                CentreOf(c),
            _ => null,
        };
        grip = spot.GetValueOrDefault();
        return spot.HasValue;
    }

    Vector3? CentreOf(GhostControl c)
    {
        foreach (var part in Parts)
            if (part.Control == c)
                return part.Centre;
        return null;
    }

    /// <summary>Where the finger on <paramref name="c"/> is, in grip space with the control at rest: its true place on a
    /// pad and on a trigger that senses it, the control's own spot elsewhere. Allocation-free.</summary>
    public Vector3 FingerAt(GhostControl c, in GhostInput i, bool left)
    {
        switch (c)
        {
            case GhostControl.Pad when hasPad:
                return padRest
                    + ((i.Axes.X > 0f ? padRight : padLeft) - padRest) * MathF.Abs(i.Axes.X)
                    + ((i.Axes.Y > 0f ? padUp : padDown) - padRest) * MathF.Abs(i.Axes.Y);
            case GhostControl.Pad:
                // A WMR controller on the generic model: forward ends on the Secondary dot, back on Primary, which are
                // what a click there presses.
                var back = ControllerLabels.Spot(VRControl.Primary, left, this);
                var forward = ControllerLabels.Spot(VRControl.Secondary, left, this);
                return (back + forward) * 0.5f
                    + (forward - back) * (0.5f * i.Axes.Y)
                    + new Vector3(0.008f * i.Axes.X, 0f, 0f);
            case GhostControl.Trigger:
                // Axes are curl and slide. The fingertip crosses the trigger toward the palm side (-X on the right hand),
                // comes back as it is drawn in, and a pointed finger lifts off toward -Y.
                float tip = left ? 1f : -1f;
                return ControllerLabels.Spot(VRControl.Trigger, left, this)
                    + new Vector3(tip * (0.5f - i.Axes.Y) * 0.016f, -0.010f * (1f - i.Axes.X), 0f);
            case GhostControl.Grip:
                return ControllerLabels.Spot(VRControl.Grip, left, this);
            case GhostControl.Primary:
                return ControllerLabels.Spot(VRControl.Primary, left, this);
            case GhostControl.Secondary:
                return ControllerLabels.Spot(VRControl.Secondary, left, this);
            case GhostControl.Stick:
                return ControllerLabels.Spot(VRControl.StickClick, left, this);
            case GhostControl.Menu:
                return ControllerLabels.Spot(VRControl.Menu, left, this);
            default:
                TrySpot(c, out var spot);
                return spot;
        }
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
        foreach (var (part, with) in twins)
            partOn[part] = partOn[with];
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
        var groupControls = new List<GhostControl>();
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
                groupControls.Add(
                    model.Nodes[chosen[c]].Name == Touchpad
                        ? GhostControl.Pad
                        : ControlOf((VRControl)c)
                );
            }
        }
        // The Vive has a squeeze button on each side; both are the grip, and each moves its own way.
        int grip = chosen[(int)VRControl.Grip];
        int mirror = model.Find(SqueezeMirror);
        if (grip >= 0 && mirror >= 0 && !groupOf.ContainsKey(mirror))
        {
            groupOf[mirror] = groupNodes.Count;
            groupNodes.Add(mirror);
            groupControls.Add(GhostControl.Grip);
        }
        else
            mirror = -1;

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
            if (builders[i].Empty)
                continue;
            var part = builders[i].Part(i == 0 ? "body" : model.Nodes[groupNodes[i - 1]].Name);
            if (i > 0)
                SetMoves(part, model, groupNodes[i - 1], groupControls[i - 1]);
            parts.Add(part);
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
        if (mirror >= 0 && g.PartFor(VRControl.Grip) >= 0)
        {
            var half = builders[1 + groupOf[mirror]];
            if (!half.Empty)
            {
                g.twins = new[] { (partOfBuilder[1 + groupOf[mirror]], g.PartFor(VRControl.Grip)) };
                g.spots[(int)VRControl.Grip] = builders[1 + groupOf[grip]].CentreWith(half);
            }
        }
        g.thumbrest = At(model, ThumbrestNode);
        if (!builders[0].Empty)
            g.stylus = builders[0].LowEnd(StylusEnd);
        g.FindPad(model);
        g.spots[(int)VRControl.StickUp] += new Vector3(0f, -StickFlick, 0f);
        g.spots[(int)VRControl.StickDown] += new Vector3(0f, StickFlick, 0f);
        return g;
    }

    /// <summary>A node's place in grip space, or null when the model has no such node.</summary>
    static Vector3? At(GlbModel model, string node)
    {
        int n = model.Find(node);
        return n < 0 ? null : ToGrip(model.World(n).Translation);
    }

    /// <summary>The pad's finger places. Forward is the y axis's min end, as on the sticks.</summary>
    void FindPad(GlbModel model)
    {
        if (
            At(model, TouchpadFinger) is not { } rest
            || At(model, TouchpadX + "max") is not { } right
            || At(model, TouchpadX + "min") is not { } left
            || At(model, TouchpadY + "min") is not { } up
            || At(model, TouchpadY + "max") is not { } down
        )
            return;
        hasPad = true;
        padRest = rest;
        padRight = right;
        padLeft = left;
        padUp = up;
        padDown = down;
    }

    /// <summary>Gives a part its control and the end poses the file names for its node.</summary>
    static void SetMoves(ControllerGhostPart part, GlbModel model, int node, GhostControl control)
    {
        part.Control = control;
        part.Press = Move(
            model,
            node,
            part.Node.Replace("VALUE.", "PRESSED.", StringComparison.Ordinal)
                .Replace("_value", "_max", StringComparison.Ordinal)
        );
        if (control != GhostControl.Stick)
            return;
        int x = model.Find(ThumbstickX + "value"),
            y = model.Find(ThumbstickY + "value");
        part.Right = Move(model, x, ThumbstickX + "max");
        part.Left = Move(model, x, ThumbstickX + "min");
        // Forward, toward the fingers, is the y axis's min end in every shipped file.
        part.Up = Move(model, y, ThumbstickY + "min");
        part.Down = Move(model, y, ThumbstickY + "max");
    }

    /// <summary>The move that takes <paramref name="node"/> to where <paramref name="end"/> stands; none when either is
    /// missing or they stand in the same place.</summary>
    static GhostMove Move(GlbModel model, int node, string end)
    {
        int e = model.Find(end);
        if (node < 0 || e < 0)
            return default;
        var rest = model.World(node);
        var full = model.World(e);
        if (!Matrix4x4.Invert(rest, out var inverse))
            return default;
        // The move in the file's axes, seen through the Z flip (ToGrip).
        var flip = Matrix4x4.CreateScale(1f, 1f, -1f);
        if (!Matrix4x4.Decompose(flip * inverse * full * flip, out _, out var turn, out _))
            return default;
        var from = ToGrip(rest.Translation);
        var to = ToGrip(full.Translation);
        // Twice the vector part's length is the angle in radians, for one this small.
        bool still =
            Vector3.Distance(from, to) < 1e-5f
            && 2f * new Vector3(turn.X, turn.Y, turn.Z).Length() < 0.01f * UnityQuat.Deg2Rad;
        return new GhostMove
        {
            Has = !still,
            From = from,
            To = to,
            Turn = turn,
        };
    }

    /// <summary>Collects one part's triangles in grip space.</summary>
    sealed class PartBuilder
    {
        readonly List<Vector3> positions = new();
        readonly List<Vector3> normals = new();
        readonly List<Vector2> uvs = new();
        readonly List<float> shade = new();
        readonly List<int> triangles = new();
        Vector3 min = new(float.MaxValue);
        Vector3 max = new(float.MinValue);
        bool hasUVs;

        public bool Empty => positions.Count == 0;

        /// <summary>Centre of the bounds.</summary>
        public Vector3 Centre => (min + max) * 0.5f;

        /// <summary>Centre of the bounds of both.</summary>
        public Vector3 CentreWith(PartBuilder o) =>
            (Vector3.Min(min, o.min) + Vector3.Max(max, o.max)) * 0.5f;

        /// <summary>Bounds centre of the vertices within <paramref name="depth"/> of the lowest Z.</summary>
        public Vector3 LowEnd(float depth)
        {
            Vector3 low = new(float.MaxValue),
                high = new(float.MinValue);
            foreach (var p in positions)
            {
                if (p.Z > min.Z + depth)
                    continue;
                low = Vector3.Min(low, p);
                high = Vector3.Max(high, p);
            }
            return (low + high) * 0.5f;
        }

        public void Add(GlbPrimitive[] primitives, Matrix4x4 world)
        {
            // The Z flip reverses the winding; a mirrored node (negative determinant) reverses it back (glTF draws
            // its faces clockwise).
            bool reverse = world.GetDeterminant() >= 0f;
            foreach (var p in primitives)
            {
                int first = positions.Count;
                hasUVs |= p.UVs != null;
                for (int v = 0; v < p.Positions.Length; v++)
                {
                    var pos = ToGrip(Vector3.Transform(p.Positions[v], world));
                    positions.Add(pos);
                    uvs.Add(p.UVs == null ? Vector2.Zero : p.UVs[v]);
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
                UVs = hasUVs ? uvs.ToArray() : null,
                Shade = shade.ToArray(),
                Triangles = triangles.ToArray(),
                Centre = Centre,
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
