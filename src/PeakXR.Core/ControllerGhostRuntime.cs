using System;
using System.Collections.Generic;
using System.Numerics;

namespace PeakXR.Core;

public sealed partial class ControllerGhostModel
{
    /// <summary>The message when a runtime's model has no part that is a control. Nothing is broken then: SteamVR gives a
    /// bare hand such a model.</summary>
    public const string NoControl = "runtime model: no part is a control";

    /// <summary>
    /// The player's controller as the OpenXR runtime draws it (XR_EXT_interaction_render_model). Its nodes are moved by
    /// the runtime (<paramref name="nodes"/>), so the parts carry no end poses; the names only say which part a hint or a
    /// press colours. Anything unexpected throws <see cref="FormatException"/>, so the stand-in stays instead of half a
    /// controller.
    /// </summary>
    /// <param name="glb">Belongs to <paramref name="nodes"/> from here on, which writes the runtime's poses into it.</param>
    /// <param name="moving">The nodes the runtime moves, in its order.</param>
    /// <param name="toGrip">Model space to the OpenXR grip pose (row vectors, glTF axes).</param>
    /// <param name="standIn">The hand's own model, for the places of controls this one does not name; may be null.</param>
    public static ControllerGhostModel FromRuntime(
        GlbModel glb,
        string[] moving,
        Matrix4x4 toGrip,
        ControllerGhostModel standIn,
        out RuntimeNodes nodes
    )
    {
        var moved = new int[moving.Length];
        var ownerOf = new Dictionary<int, int>();
        for (int i = 0; i < moving.Length; i++)
        {
            int n = moved[i] = glb.Find(moving[i]);
            if (n < 0)
                throw BadRuntime("no node " + moving[i]);
            ownerOf.TryAdd(n, i);
            // The runtime's pose replaces the node's whole transform, so its scale never shows.
            if (!Matrix4x4.Decompose(glb.Nodes[n].Local, out _, out var turn, out var at))
                throw BadRuntime(moving[i] + " has no usable pose");
            glb.Nodes[n].Local = RuntimeNodes.Pose(at, turn);
        }
        nodes = new RuntimeNodes(glb, moved, toGrip);

        var arms = ArmsOf(standIn);
        // Sorted: the body (owner -1) comes first, then the moving nodes in the runtime's order.
        var builders = new SortedDictionary<(int Owner, int Arm, int Material), PartBuilder>();
        void Add(GlbPrimitive p, Matrix4x4 world, int owner, int arm)
        {
            var key = (owner, arm, p.Material);
            if (!builders.TryGetValue(key, out var builder))
                builders.Add(key, builder = new PartBuilder());
            builder.Add(new[] { p }, world);
        }
        var stack = new Stack<(int Node, int Owner)>();
        foreach (int r in glb.Roots)
            stack.Push((r, -1));
        while (stack.Count > 0)
        {
            var (node, owner) = stack.Pop();
            if (ownerOf.TryGetValue(node, out int own))
                owner = own; // the nearest moving ancestor wins
            var n = glb.Nodes[node];
            foreach (int child in n.Children)
                stack.Push((child, owner));
            if (n.Mesh < 0)
                continue;
            var world = glb.World(node) * toGrip;
            foreach (var p in glb.Meshes[n.Mesh])
            {
                if (arms == null || owner < 0 || moving[owner] != "dpad")
                {
                    Add(p, world, owner, -1);
                    continue;
                }
                for (int a = 0; a < arms.Length; a++)
                {
                    int arm = a;
                    var cut = Cut(
                        p,
                        middle => Nearest(arms, ToGrip(Vector3.Transform(middle, world))) == arm
                    );
                    cut.Material = p.Material;
                    Add(cut, world, owner, arm);
                }
            }
        }

        var controls = ControlsOf(moving);
        var parts = new List<ControllerGhostPart>();
        foreach (var ((owner, arm, material), builder) in builders)
        {
            if (builder.Empty)
                continue;
            var part = builder.Part(
                arm >= 0 ? DPadArms[arm].Name
                : owner >= 0 ? moving[owner]
                : "body"
            );
            part.Material = material;
            part.Moved = owner;
            if (owner >= 0)
                part.Control = arm >= 0 ? DPadArms[arm].Control : controls[owner];
            foreach (var p in part.Positions)
                // Not "greater than", which NaN never is.
                if (!(p.Length() <= Reach))
                    throw BadRuntime(part.Node + " is not on the controller");
            parts.Add(part);
        }
        if (parts.TrueForAll(p => p.Control == GhostControl.Body))
            throw new FormatException(NoControl);
        var g = new ControllerGhostModel { Parts = parts.ToArray() };
        g.Assign(standIn, arms != null && Array.IndexOf(moving, "dpad") >= 0);
        return g;
    }

    /// <summary>Each node's control. SteamVR names the letters on the buttons, so which of them is the lower and which the
    /// upper button depends on what else the controller has.</summary>
    static GhostControl[] ControlsOf(string[] moving)
    {
        var controls = Array.ConvertAll(moving, SteamVRControl);
        bool Has(GhostControl c) => Array.IndexOf(controls, c) >= 0;
        void Turn(GhostControl from, GhostControl to)
        {
            for (int i = 0; i < controls.Length; i++)
                if (controls[i] == from)
                    controls[i] = to;
        }
        bool a = Has(GhostControl.Primary),
            x = Has(GhostControl.West);
        if (a && !x)
            Turn(GhostControl.East, GhostControl.Secondary); // A and B: Index, right Touch
        else if (x && !a)
        {
            Turn(GhostControl.West, GhostControl.Primary); // X and Y: left Touch
            Turn(GhostControl.North, GhostControl.Secondary);
        }
        // The Vive wand's menu button has no better name; elsewhere "button" could be any.
        int button = Array.IndexOf(moving, "button");
        if (
            button >= 0
            && Array.IndexOf(moving, "lgrip") >= 0
            && Array.IndexOf(moving, "rgrip") >= 0
        )
            controls[button] = GhostControl.Menu;
        return controls;
    }

    /// <summary>Where the stand-in has the D-pad's arms, in the order of <see cref="DPadArms"/>; null without all
    /// four.</summary>
    static Vector3[] ArmsOf(ControllerGhostModel standIn)
    {
        if (standIn == null)
            return null;
        var arms = new Vector3[DPadArms.Length];
        for (int a = 0; a < arms.Length; a++)
        {
            if (standIn.CentreOf(DPadArms[a].Control) is not { } centre)
                return null;
            arms[a] = centre;
        }
        return arms;
    }

    static int Nearest(Vector3[] places, Vector3 to)
    {
        int best = 0;
        for (int i = 1; i < places.Length; i++)
            if (Vector3.DistanceSquared(places[i], to) < Vector3.DistanceSquared(places[best], to))
                best = i;
        return best;
    }

    /// <summary>Which part serves each <see cref="VRControl"/>, what lights with it, and where it is.</summary>
    void Assign(ControllerGhostModel standIn, bool armsCut)
    {
        var together = new List<(int, int)>();
        for (int c = 0; c < Controls; c++)
        {
            var control = (VRControl)c;
            int part = control switch
            {
                VRControl.Trigger => First(GhostControl.Trigger),
                VRControl.Grip => First(GhostControl.Grip),
                VRControl.Primary => First(GhostControl.Primary, GhostControl.Pad),
                VRControl.Secondary when armsCut => First(
                    GhostControl.Secondary,
                    GhostControl.North,
                    GhostControl.East,
                    GhostControl.Pad
                ),
                VRControl.Secondary => First(
                    GhostControl.Secondary,
                    GhostControl.East,
                    GhostControl.Pad
                ),
                VRControl.Menu => First(GhostControl.Menu, GhostControl.Pad),
                _ => First(GhostControl.Stick, GhostControl.Pad),
            };
            partFor[c] = part;
            if (part < 0)
            {
                if (standIn != null)
                {
                    hasSpot[c] = standIn.hasSpot[c];
                    spots[c] = standIn.spots[c];
                }
                continue;
            }
            hasSpot[c] = true;
            spots[c] =
                Middle(Parts[part].Control)
                + control switch
                {
                    VRControl.StickUp => new Vector3(0f, -StickFlick, 0f),
                    VRControl.StickDown => new Vector3(0f, StickFlick, 0f),
                    _ => Vector3.Zero,
                };
            for (int p = 0; p < Parts.Length; p++)
            {
                bool with =
                    Parts[p].Control == Parts[part].Control
                    || (
                        Parts[part].Control == GhostControl.East
                        && Parts[p].Control is GhostControl.West or GhostControl.North
                    );
                if (with && p != part && !together.Contains((p, part)))
                    together.Add((p, part));
            }
        }
        twins = together.ToArray();
        if (standIn == null)
            return;
        thumbrest = standIn.thumbrest;
        stylus = standIn.stylus;
        hasPad = standIn.hasPad;
        padRest = standIn.padRest;
        padRight = standIn.padRight;
        padLeft = standIn.padLeft;
        padUp = standIn.padUp;
        padDown = standIn.padDown;

        int First(params GhostControl[] any)
        {
            foreach (var c in any)
            {
                int p = Array.FindIndex(Parts, x => x.Control == c);
                if (p >= 0)
                    return p;
            }
            return -1;
        }

        // Of all its parts: a wand's grip has two halves, and a second material makes a second part.
        Vector3 Middle(GhostControl c)
        {
            Vector3 low = new(float.MaxValue),
                high = new(float.MinValue);
            foreach (var part in Parts)
            {
                if (part.Control != c)
                    continue;
                foreach (var p in part.Positions)
                {
                    low = Vector3.Min(low, p);
                    high = Vector3.Max(high, p);
                }
            }
            return (low + high) * 0.5f;
        }
    }

    internal static FormatException BadRuntime(string what) => new("runtime model: " + what);
}

/// <summary>
/// The moving nodes of a runtime's controller model: takes the poses the runtime reports and says how far each part's
/// mesh, baked at rest in Unity grip space, has moved. Allocation-free once made, since it runs every frame.
/// </summary>
public sealed class RuntimeNodes
{
    // Unity's Z is the file's -Z.
    static readonly Matrix4x4 Flip = Matrix4x4.CreateScale(1f, 1f, -1f);

    readonly GlbModel glb;
    readonly int[] nodes;

    /// <summary>Baked mesh to the node's own space, per node.</summary>
    readonly Matrix4x4[] fromRest;

    /// <summary>Model space to Unity grip space.</summary>
    readonly Matrix4x4 toGrip;

    internal RuntimeNodes(GlbModel glb, int[] nodes, Matrix4x4 toGrip)
    {
        this.glb = glb;
        this.nodes = nodes;
        this.toGrip = toGrip * Flip;
        fromRest = new Matrix4x4[nodes.Length];
        for (int i = 0; i < nodes.Length; i++)
            if (!Matrix4x4.Invert(glb.World(nodes[i]) * this.toGrip, out fromRest[i]))
                throw ControllerGhostModel.BadRuntime(glb.Nodes[nodes[i]].Name + " is flat");
    }

    /// <summary>The pose the runtime gives moving node <paramref name="i"/> in its parent (glTF axes).</summary>
    public void Set(int i, Vector3 position, Quaternion rotation) =>
        glb.Nodes[nodes[i]].Local = Pose(position, rotation);

    /// <summary>Where the parts of moving node <paramref name="i"/> stand, as a move of their baked mesh: zero and identity
    /// at rest. Set a node's parents first.</summary>
    public void Move(int i, out Vector3 pos, out Quaternion rot) =>
        Matrix4x4.Decompose(fromRest[i] * glb.World(nodes[i]) * toGrip, out _, out rot, out pos);

    internal static Matrix4x4 Pose(Vector3 position, Quaternion rotation) =>
        Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position);
}
