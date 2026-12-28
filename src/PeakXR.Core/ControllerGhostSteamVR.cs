using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace PeakXR.Core;

public sealed partial class ControllerGhostModel
{
    /// <summary>A vertex further than this from the grip, in metres, means the file is not what this reads.</summary>
    const float Reach = 0.3f;

    /// <summary>Where the pad's arms go, with the names <see cref="ControllerGhostPart.Node"/> gets.</summary>
    static readonly (string Name, GhostControl Control)[] DPadArms =
    {
        ("dpad_up", GhostControl.North),
        ("dpad_down", GhostControl.Primary),
        ("dpad_left", GhostControl.West),
        ("dpad_right", GhostControl.East),
    };

    /// <summary>
    /// A Steam Frame controller as SteamVR describes it (#467): one JSON for the hand and one OBJ per part, read from the
    /// player's own install. Vertices stand in the controller's raw space (metres, OpenVR's axes), so only the
    /// <c>openxr_grip</c> pose places them. Anything unexpected throws <see cref="FormatException"/>, so a changed file
    /// leaves the stand-in instead of half a controller.
    /// </summary>
    /// <param name="json">The hand's model JSON; null when it could not be read.</param>
    /// <param name="readFile">The text of a file the JSON names, or null when it cannot be read.</param>
    public static ControllerGhostModel FromSteamVR(string json, Func<string, string> readFile)
    {
        if (json == null)
            throw Bad("no readable model file");
        var components = Obj(Obj(MiniJson.Parse(json), "document"), "components");
        if (!Matrix4x4.Invert(PoseOf(Obj(components, "openxr_grip")), out var toGrip))
            throw Bad("openxr_grip has no usable pose");

        var body = new PartBuilder();
        var parts = new List<ControllerGhostPart>();
        foreach (var (name, value) in components)
        {
            var component = Obj(value, name);
            // Without a file it is a pose. SteamVR hides the status light by default.
            if (
                !component.TryGetValue("filename", out var file)
                || (
                    component.TryGetValue("visibility", out var visibility)
                    && Obj(visibility, name).TryGetValue("default", out var shown)
                    && shown is false
                )
            )
                continue;
            var mesh = ObjMesh.Read(
                (file is string path ? readFile(path) : null)
                    ?? throw Bad(name + " has no readable mesh")
            );
            if (name == "dpad")
            {
                var motion = Obj(component, "motion");
                foreach (var (arm, control) in DPadArms)
                    parts.Add(Moving(arm, control, ArmOf(mesh, motion, control), motion, toGrip));
            }
            else if (SteamVRControl(name) is var control && control != GhostControl.Body)
                parts.Add(Moving(name, control, mesh, Obj(component, "motion"), toGrip));
            else
                body.Add(new[] { mesh }, toGrip);
        }
        if (body.Empty)
            throw Bad("no body");
        parts.Insert(0, body.Part("body"));
        foreach (var part in parts)
        foreach (var p in part.Positions)
            // Not "greater than", which NaN never is.
            if (!(p.Length() <= Reach))
                throw Bad(part.Node + " is not on the controller");

        var g = new ControllerGhostModel { Parts = parts.ToArray() };
        int Find(GhostControl c)
        {
            int i = parts.FindIndex(p => p.Control == c);
            return i >= 0 ? i : throw Bad("no " + c);
        }
        int west = Find(GhostControl.West),
            north = Find(GhostControl.North),
            east = Find(GhostControl.East);
        Find(GhostControl.Bumper);
        // The hint lights what its label names: "D-PAD UP" the up arm, "B/X/Y" all three.
        bool pad = components.ContainsKey("dpad");
        if (!pad)
            g.twins = new[] { (west, east), (north, east) };
        for (int c = 0; c < Controls; c++)
        {
            int part =
                (VRControl)c != VRControl.Secondary ? Find(ControlOf((VRControl)c))
                : pad ? north
                : east;
            g.partFor[c] = part;
            g.hasSpot[c] = true;
            g.spots[c] = parts[part].Centre;
        }
        var stick = Turned(Obj(Obj(components, "thumbstick"), "motion"));
        var forward = StickFlick * Direction(Vector3.Transform(-Vector3.UnitZ, stick), toGrip);
        g.spots[(int)VRControl.StickUp] += forward;
        g.spots[(int)VRControl.StickDown] -= forward;
        return g;
    }

    /// <summary>What a component is; the body for one with no control. The system button is one: SteamVR takes its press
    /// for the dashboard. These are the names in SteamVR's own models, which its OpenXR runtime hands out too: a control
    /// that another runtime names differently shows as a dot.</summary>
    static GhostControl SteamVRControl(string component) =>
        component switch
        {
            "trigger" => GhostControl.Trigger,
            "button_grip" or "squeeze" or "grip" or "lgrip" or "rgrip" => GhostControl.Grip,
            "thumbstick" or "joystick" => GhostControl.Stick,
            "trackpad" => GhostControl.Pad,
            "button_a" or "a_button" => GhostControl.Primary,
            "button_b" or "b_button" => GhostControl.East,
            "button_x" or "x_button" => GhostControl.West,
            "button_y" or "y_button" => GhostControl.North,
            "button_view" or "button_menu" or "button_enter" or "enter_button" => GhostControl.Menu,
            "bumper" => GhostControl.Bumper,
            _ => GhostControl.Body,
        };

    /// <summary>A part with the end poses its <paramref name="motion"/> describes.</summary>
    static ControllerGhostPart Moving(
        string name,
        GhostControl control,
        GlbPrimitive mesh,
        Dictionary<string, object> motion,
        Matrix4x4 toGrip
    )
    {
        var builder = new PartBuilder();
        builder.Add(new[] { mesh }, toGrip);
        var part = builder.Part(name);
        part.Control = control;
        switch (motion.GetValueOrDefault("type") as string)
        {
            case "rotate":
                part.Press = Turning(
                    Axis(motion),
                    Numbers(motion, "value_mapping", 2)[1],
                    Vector(motion, "pivot"),
                    Vector3.Zero
                );
                break;
            case "translate":
                part.Press = Sliding(Axis(motion) * Numbers(motion, "value_mapping", 2)[1]);
                break;
            case "joystick":
                Tilts(Vector3.Zero);
                part.Press = Sliding(PressShift());
                break;
            case "dpad":
                // One rocker under four arms: a click is a tilt of all of it, and Press only says which arm it is.
                Tilts(PressShift());
                break;
            default:
                throw Bad(name + " moves in an unknown way");
        }
        return part;

        Vector3 PressShift() =>
            Vector3.Transform(Vector(motion, "press_translate"), Turned(motion));

        // The angles are listed for the axis at -1, then at +1.
        void Tilts(Vector3 shift)
        {
            var centre = Vector(motion, "center");
            var turn = Turned(motion);
            var right = Vector3.Transform(Vector3.UnitX, turn);
            var back = Vector3.Transform(Vector3.UnitZ, turn);
            var x = Numbers(motion, "joystick_rotation_x", 2);
            var y = Numbers(motion, "joystick_rotation_y", 2);
            part.Left = Turning(back, x[0], centre, shift);
            part.Right = Turning(back, x[1], centre, shift);
            part.Down = Turning(right, y[0], centre, shift);
            part.Up = Turning(right, y[1], centre, shift);
        }

        GhostMove Turning(Vector3 axis, float degrees, Vector3 pivot, Vector3 shift)
        {
            var from = ToGrip(Vector3.Transform(pivot, toGrip));
            return new GhostMove
            {
                Has = true,
                From = from,
                To = from + Direction(shift, toGrip),
                // The Z flip mirrors, and a mirror turns an angle into its opposite.
                Turn = Quaternion.CreateFromAxisAngle(
                    Vector3.Normalize(Direction(axis, toGrip)),
                    -degrees * UnityQuat.Deg2Rad
                ),
            };
        }

        GhostMove Sliding(Vector3 by) =>
            new()
            {
                Has = true,
                To = Direction(by, toGrip),
                Turn = Quaternion.Identity,
            };
    }

    /// <summary>One arm of the D-pad's single mesh, cut along the diagonals of its own frame so that each arm can light
    /// alone.</summary>
    static GlbPrimitive ArmOf(GlbPrimitive pad, Dictionary<string, object> motion, GhostControl arm)
    {
        var centre = Vector(motion, "center");
        var turn = Turned(motion);
        var right = Vector3.Transform(Vector3.UnitX, turn);
        var back = Vector3.Transform(Vector3.UnitZ, turn);
        var cut = Cut(pad, OnArm);
        return cut.Indices.Length > 0 ? cut : throw Bad("dpad has an empty arm");

        bool OnArm(Vector3 middle)
        {
            float x = Vector3.Dot(middle - centre, right),
                z = Vector3.Dot(middle - centre, back);
            var on =
                MathF.Abs(x) > MathF.Abs(z) ? (x > 0f ? GhostControl.East : GhostControl.West)
                : z < 0f ? GhostControl.North
                : GhostControl.Primary;
            return on == arm;
        }
    }

    /// <summary>The triangles of <paramref name="mesh"/> whose middle <paramref name="takes"/> takes, with only their own
    /// vertices.</summary>
    static GlbPrimitive Cut(GlbPrimitive mesh, Func<Vector3, bool> takes)
    {
        var moved = new Dictionary<int, int>();
        var indices = new List<int>();
        for (int t = 0; t < mesh.Indices.Length; t += 3)
        {
            var middle =
                (
                    mesh.Positions[mesh.Indices[t]]
                    + mesh.Positions[mesh.Indices[t + 1]]
                    + mesh.Positions[mesh.Indices[t + 2]]
                ) / 3f;
            if (!takes(middle))
                continue;
            for (int i = t; i < t + 3; i++)
            {
                if (!moved.TryGetValue(mesh.Indices[i], out int to))
                    moved.Add(mesh.Indices[i], to = moved.Count);
                indices.Add(to);
            }
        }
        var from = moved.OrderBy(m => m.Value).Select(m => m.Key).ToArray();
        return new GlbPrimitive
        {
            Positions = Array.ConvertAll(from, i => mesh.Positions[i]),
            Normals = mesh.Normals == null ? null : Array.ConvertAll(from, i => mesh.Normals[i]),
            UVs = mesh.UVs == null ? null : Array.ConvertAll(from, i => mesh.UVs[i]),
            Indices = indices.ToArray(),
        };
    }

    static Vector3 Direction(Vector3 d, Matrix4x4 toGrip) =>
        ToGrip(Vector3.TransformNormal(d, toGrip));

    static Matrix4x4 PoseOf(Dictionary<string, object> component)
    {
        var local = Obj(component, "component_local");
        return Matrix4x4.CreateFromQuaternion(Turned(local))
            * Matrix4x4.CreateTranslation(Vector(local, "origin"));
    }

    /// <summary><c>rotate_xyz</c>, in degrees: about X first, then Y, then Z, each about the fixed axis.</summary>
    static Quaternion Turned(Dictionary<string, object> o)
    {
        var angles = Vector(o, "rotate_xyz") * UnityQuat.Deg2Rad;
        return UnityQuat.Mul(
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angles.Z),
            UnityQuat.Mul(
                Quaternion.CreateFromAxisAngle(Vector3.UnitY, angles.Y),
                Quaternion.CreateFromAxisAngle(Vector3.UnitX, angles.X)
            )
        );
    }

    static Vector3 Axis(Dictionary<string, object> motion)
    {
        var axis = Vector(motion, "axis");
        return axis.Length() >= 0.5f ? axis : throw Bad("axis is not a direction");
    }

    static Dictionary<string, object> Obj(object value, string name) =>
        value as Dictionary<string, object> ?? throw Bad(name + " is not an object");

    static Dictionary<string, object> Obj(Dictionary<string, object> o, string key) =>
        Obj(o.GetValueOrDefault(key), key);

    static Vector3 Vector(Dictionary<string, object> o, string key)
    {
        var n = Numbers(o, key, 3);
        return new Vector3(n[0], n[1], n[2]);
    }

    static float[] Numbers(Dictionary<string, object> o, string key, int count)
    {
        if (o.GetValueOrDefault(key) is not List<object> list || list.Count != count)
            throw Bad(key + " is not " + count + " numbers");
        return list.ConvertAll(n =>
                n is double d && float.IsFinite((float)d)
                    ? (float)d
                    : throw Bad(key + " holds a bad number")
            )
            .ToArray();
    }

    static FormatException Bad(string what) => new("SteamVR model: " + what);
}
