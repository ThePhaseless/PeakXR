using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace PeakXR.Core.Tests;

/// <summary>SteamVR's controller model files as a <see cref="ControllerGhostModel"/> (#467), on made-up hands: small boxes
/// at round numbers. File axes are OpenVR's (right-handed, -Z forward), the grip sits 0.1 behind the origin.</summary>
public class SteamVRControllerModelTests
{
    const float Slide = 0.001f;

    // The stick and the pad lean forward, as on the real controller: forward and a press both go toward -Y.
    static readonly Quaternion Lean = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 6f);
    static readonly Vector3 PadCentre = new(0f, 0f, 0.05f);

    static readonly GhostControl[] Arms =
    {
        GhostControl.North,
        GhostControl.Primary,
        GhostControl.West,
        GhostControl.East,
    };

    sealed class Hand
    {
        public readonly Dictionary<string, string> Components = new();
        public readonly Dictionary<string, string> Files = new();

        public string Json =>
            "{\"thumbnail\": \"t.png\", \"components\": {"
            + string.Join(",", Components.Select(c => $"\"{c.Key}\": {{{c.Value}}}"))
            + "}}";

        public ControllerGhostModel Build() =>
            ControllerGhostModel.FromSteamVR(Json, f => Files.GetValueOrDefault(f));

        public void Add(string name, string mesh, string rest = null)
        {
            Files[name + ".obj"] = mesh;
            Components[name] = $"\"filename\": \"{name}.obj\"" + (rest == null ? "" : ", " + rest);
        }

        public void Grip(string origin, string angles) =>
            Components["openxr_grip"] =
                $"\"component_local\": {{\"origin\": {origin}, \"rotate_xyz\": {angles}}}";
    }

    static string Box(Vector3 centre, float half = 0.003f) =>
        Boxes((centre, half, Quaternion.Identity));

    static string Boxes(params (Vector3 centre, float half, Quaternion turn)[] boxes)
    {
        var s = new StringBuilder();
        int corner = 0,
            face = 0;
        foreach (var (centre, half, turn) in boxes)
        foreach (var axis in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
        foreach (float side in new[] { 1f, -1f })
        {
            var n = axis * side;
            var u = new Vector3(axis.Z, axis.X, axis.Y);
            var v = Vector3.Cross(n, u);
            foreach (var p in new[] { n - u - v, n + u - v, n + u + v, n - u + v })
            {
                var at = centre + Vector3.Transform(p * half, turn);
                s.Append(string.Create(CultureInfo.InvariantCulture, $"v {at.X} {at.Y} {at.Z}\n"));
            }
            var o = Vector3.Transform(n, turn);
            s.Append(string.Create(CultureInfo.InvariantCulture, $"vn {o.X} {o.Y} {o.Z}\n"));
            face++;
            s.Append(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"f {corner + 1}//{face} {corner + 2}//{face} {corner + 3}//{face} {corner + 4}//{face}\n"
                )
            );
            corner += 4;
        }
        return s.ToString();
    }

    /// <summary>One triangle through three points, facing +Y.</summary>
    static string Triangle(Vector3 a, Vector3 b, Vector3 c) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"v {a.X} {a.Y} {a.Z}\nv {b.X} {b.Y} {b.Z}\nv {c.X} {c.Y} {c.Z}\nvn 0 1 0\nf 1//1 2//1 3//1"
        );

    static string Slides() =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"\"motion\": {{\"type\": \"translate\", \"value_mapping\": [0.0, {Slide}], \"axis\": [0, -1, 0]}}"
        );

    static string Turns(string axis, float degrees, string pivot) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"\"motion\": {{\"type\": \"rotate\", \"value_mapping\": [0, {degrees}], \"axis\": {axis}, \"pivot\": {pivot}, \"pressed_value_override\": -40}}"
        );

    static Hand Common()
    {
        var h = new Hand();
        h.Grip("[0, 0, 0.1]", "[0, 0, 0]");
        h.Components["tip"] =
            "\"component_local\": {\"origin\": [0, 0, 0], \"rotate_xyz\": [0, 0, 0]}";
        h.Add("body", Box(new Vector3(0f, 0f, 0.1f), 0.02f));
        // component_local says where the part's own axes are; its vertices already stand in the controller's space.
        h.Add(
            "trigger",
            Box(new Vector3(0f, -0.03f, 0.06f)),
            "\"component_local\": {\"origin\": [0.1, 0.1, 0.1], \"rotate_xyz\": [40, 50, 60]}, "
                + Turns("[1, 0, 0]", -10f, "[0, -0.03, 0.04]")
        );
        h.Add(
            "button_grip",
            Box(new Vector3(0.02f, 0f, 0.09f)),
            Turns("[0, 1, 0]", -8f, "[0.02, 0, 0.06]")
        );
        h.Add(
            "bumper",
            Box(new Vector3(0f, -0.03f, 0.04f)),
            Turns("[0, -1, 0]", -2f, "[0.03, 0, 0.04]")
        );
        h.Add(
            "thumbstick",
            Box(new Vector3(-0.02f, 0f, 0.06f) + Vector3.Transform(new(0f, 0.01f, 0f), Lean)),
            "\"motion\": {\"type\": \"joystick\", \"center\": [-0.02, 0, 0.06], \"rotate_xyz\": [-30, 0, 0], "
                + "\"joystick_rotation_x\": [15, -10], \"joystick_rotation_y\": [15, -10], \"press_translate\": [0, -0.002, 0]}"
        );
        h.Add("status", Box(new Vector3(0f, 0.02f, 0.11f)), "\"visibility\": {\"default\": false}");
        return h;
    }

    static Hand Right()
    {
        var h = Common();
        h.Add("button_a", Box(new Vector3(0f, 0.006f, 0.05f)), Slides());
        h.Add("button_b", Box(new Vector3(0.01f, 0f, 0.045f)), Slides());
        h.Add("button_x", Box(new Vector3(-0.01f, 0f, 0.045f)), Slides());
        h.Add("button_y", Box(new Vector3(0f, -0.006f, 0.04f)), Slides());
        h.Add("button_menu", Box(new Vector3(-0.01f, 0f, 0.03f)), Slides());
        return h;
    }

    static Hand Left()
    {
        var h = Common();
        static (Vector3, float, Quaternion) Arm(float x, float z) =>
            (PadCentre + Vector3.Transform(new Vector3(x, 0f, z), Lean), 0.002f, Lean);
        h.Add(
            "dpad",
            Boxes(Arm(0f, -0.006f), Arm(0f, 0.006f), Arm(-0.006f, 0f), Arm(0.006f, 0f)),
            "\"motion\": {\"type\": \"dpad\", \"center\": [0, 0, 0.05], \"rotate_xyz\": [-30, 0, 0], "
                + "\"joystick_rotation_x\": [9, -8], \"joystick_rotation_y\": [9, -8], \"press_translate\": [0, -0.001, 0]}"
        );
        h.Add("button_view", Box(new Vector3(0.01f, 0f, 0.03f)), Slides());
        return h;
    }

    /// <summary>A file point in Unity grip space, for the fixtures' grip.</summary>
    static Vector3 Unity(float x, float y, float z) => new(x, y, 0.1f - z);

    static ControllerGhostPart Part(ControllerGhostModel m, GhostControl c) =>
        Assert.Single(m.Parts, p => p.Control == c);

    static Vector3 Posed(ControllerGhostPart p, in GhostInput i)
    {
        p.Pose(i, out var pos, out var rot);
        return pos + UnityQuat.Rotate(rot, p.Centre);
    }

    static Vector3 Moved(ControllerGhostPart p, in GhostInput i) => Posed(p, i) - p.Centre;

    static GhostInput Pressed(float amount = 1f) => new() { Press = amount };

    static GhostInput Tilted(float x, float y) => new() { Axes = new Vector2(x, y) };

    /// <summary>What the profile reports with one of the pad's arms pressed.</summary>
    static ControllerSample Press(GhostControl arm) =>
        new()
        {
            Primary = arm == GhostControl.Primary,
            Secondary = arm != GhostControl.Primary,
            North = arm == GhostControl.North,
            West = arm == GhostControl.West,
            East = arm == GhostControl.East,
        };

    [Fact]
    public void Parts_AreTheBodyAndOneForEachControl()
    {
        var right = Right().Build();
        Assert.Equal(GhostControl.Body, right.Parts[0].Control);
        Assert.Equal("body", right.Parts[0].Node);
        Assert.Equal(
            new[]
            {
                "body",
                "bumper",
                "button_a",
                "button_b",
                "button_grip",
                "button_menu",
                "button_x",
                "button_y",
                "thumbstick",
                "trigger",
            },
            right.Parts.Select(p => p.Node).Order(StringComparer.Ordinal)
        );
        Assert.Equal("button_a", Part(right, GhostControl.Primary).Node);
        Assert.Equal("button_b", Part(right, GhostControl.East).Node);
        Assert.Equal("button_x", Part(right, GhostControl.West).Node);
        Assert.Equal("button_y", Part(right, GhostControl.North).Node);

        var left = Left().Build();
        Assert.Equal("body", left.Parts[0].Node);
        Assert.Equal("dpad_down", Part(left, GhostControl.Primary).Node);
        Assert.Equal("dpad_right", Part(left, GhostControl.East).Node);
        Assert.Equal("dpad_left", Part(left, GhostControl.West).Node);
        Assert.Equal("dpad_up", Part(left, GhostControl.North).Node);
        Assert.Equal("button_view", Part(left, GhostControl.Menu).Node);
        foreach (var m in new[] { left, right })
        foreach (var c in Enum.GetValues<VRControl>())
            Assert.True(m.PartFor(c) > 0, c.ToString());
    }

    [Fact]
    public void Parts_StandWhereTheirVerticesSayInGripSpace()
    {
        var m = Right().Build();
        TestUtil.Near(Vector3.Zero, m.Parts[0].Centre, 1e-6f);
        TestUtil.Near(Unity(0f, -0.03f, 0.06f), Part(m, GhostControl.Trigger).Centre, 1e-6f);
        TestUtil.Near(Unity(0.01f, 0f, 0.045f), Part(m, GhostControl.East).Centre, 1e-6f);
    }

    [Fact]
    public void Grip_ItsOriginIsZeroAndItsTurnIsUndone()
    {
        var h = Right();
        h.Grip("[0, 0, 0.1]", "[90, 0, 0]");
        var origin = new Vector3(0f, 0f, 0.1f);
        h.Add(
            "body",
            Triangle(origin, origin + 0.1f * Vector3.UnitY, origin + 0.1f * Vector3.UnitX)
        );
        var p = h.Build().Parts[0].Positions;
        TestUtil.Near(Vector3.Zero, p[0], 1e-6f);
        TestUtil.Near(new Vector3(0f, 0f, 0.1f), p[1], 1e-6f);
        TestUtil.Near(new Vector3(0.1f, 0f, 0f), p[2], 1e-6f);
    }

    [Fact]
    public void Grip_AnglesTurnAboutXThenYThenZ()
    {
        // Rz(90) * Ry(30) * Rx(90), by hand: its columns are where the grip's own axes point.
        const float C = 0.8660254f;
        var x = new Vector3(0f, C, -0.5f);
        var y = new Vector3(0f, 0.5f, C);
        var z = new Vector3(1f, 0f, 0f);
        var h = Right();
        h.Grip("[0, 0, 0.1]", "[90, 30, 90]");
        var origin = new Vector3(0f, 0f, 0.1f);
        h.Add("body", Triangle(origin + 0.1f * x, origin + 0.1f * y, origin + 0.1f * z));
        var p = h.Build().Parts[0].Positions;
        TestUtil.Near(new Vector3(0.1f, 0f, 0f), p[0], 1e-6f);
        TestUtil.Near(new Vector3(0f, 0.1f, 0f), p[1], 1e-6f);
        TestUtil.Near(new Vector3(0f, 0f, -0.1f), p[2], 1e-6f);
    }

    [Fact]
    public void Faces_LookOut()
    {
        var turned = Right();
        turned.Grip("[0, 0, 0.1]", "[20, 30, 40]");
        foreach (var m in new[] { Right().Build(), Left().Build(), turned.Build() })
        foreach (var p in m.Parts)
        {
            Assert.Equal(p.Positions.Length, p.Shade.Length);
            for (int t = 0; t < p.Triangles.Length; t += 3)
            {
                var a = p.Positions[p.Triangles[t]];
                var b = p.Positions[p.Triangles[t + 1]];
                var c = p.Positions[p.Triangles[t + 2]];
                var n = p.Normals[p.Triangles[t]];
                Assert.True(Vector3.Dot(Vector3.Cross(b - a, c - a), n) > 0f, p.Node);
                Assert.True(Vector3.Dot((a + b + c) / 3f - p.Centre, n) > 0f, p.Node);
            }
        }
    }

    [Fact]
    public void Pose_TheTriggerTurnsTowardTheHandInProportion()
    {
        var p = Part(Right().Build(), GhostControl.Trigger);
        p.Pose(Pressed(), out _, out var full);
        p.Pose(Pressed(0.5f), out _, out var half);
        TestUtil.Near(10f, TestUtil.AngleDeg(Quaternion.Identity, full), 0.05f);
        TestUtil.Near(5f, TestUtil.AngleDeg(Quaternion.Identity, half), 0.05f);
        // 0.02 from the pivot.
        TestUtil.Near(0.02f * MathF.Sin(10f * UnityQuat.Deg2Rad), Moved(p, Pressed()).Y, 1e-6f);
        TestUtil.Near(Vector3.Zero, Moved(p, default), 1e-9f);
    }

    [Fact]
    public void Pose_ButtonsSinkByTheFilesDistance()
    {
        var right = Right().Build();
        foreach (var c in Arms.Append(GhostControl.Menu))
            TestUtil.Near(new Vector3(0f, -Slide, 0f), Moved(Part(right, c), Pressed()), 1e-6f);
    }

    [Fact]
    public void Pose_TheStickLeansWhereItIsPushed()
    {
        var p = Part(Right().Build(), GhostControl.Stick);
        // The file lists the angle at -1 first: 15 degrees to the left, 10 to the right.
        static float Lean(float degrees) => 0.01f * MathF.Sin(degrees * UnityQuat.Deg2Rad);
        TestUtil.Near(Lean(10f), Moved(p, Tilted(1f, 0f)).X, 1e-5f);
        TestUtil.Near(-Lean(15f), Moved(p, Tilted(-1f, 0f)).X, 1e-5f);
        Assert.True(Moved(p, Tilted(0f, 1f)).Y < -0.0005f);
        Assert.True(Moved(p, Tilted(0f, 1f)).Z > 0.001f);
        Assert.True(Moved(p, Tilted(0f, -1f)).Z < -0.001f);
        // Straight along its own stem.
        TestUtil.Near(0.002f, Moved(p, Pressed()).Length(), 1e-6f);
        Assert.True(Moved(p, Pressed()).Y < -0.001f);
    }

    [Fact]
    public void DPad_IsCutIntoFourArmsWithEveryTriangleOnce()
    {
        var m = Left().Build();
        var arms = Arms.Select(a => Part(m, a)).ToArray();
        Assert.All(arms, a => Assert.Equal(3 * 12, a.Triangles.Length));
        // Only the arm's own vertices: six faces of four corners.
        Assert.All(arms, a => Assert.Equal(24, a.Positions.Length));
        var corners = arms.SelectMany(a =>
            a.Triangles.Chunk(3)
                .Select(t => a.Positions[t[0]] + a.Positions[t[1]] + a.Positions[t[2]])
        );
        Assert.Equal(48, corners.Distinct().Count());
    }

    [Fact]
    public void DPad_ArmsLieAsTheirNamesSayAndTheirOwnGoesDown()
    {
        var m = Left().Build();
        var up = Part(m, GhostControl.North);
        var down = Part(m, GhostControl.Primary);
        var left = Part(m, GhostControl.West);
        var right = Part(m, GhostControl.East);
        Assert.True(up.Centre.Y < down.Centre.Y - 0.003f);
        Assert.True(up.Centre.Z > down.Centre.Z + 0.003f);
        Assert.True(right.Centre.X > left.Centre.X + 0.006f);
        foreach (
            var (own, opposite) in new[] { (up, down), (down, up), (left, right), (right, left) }
        )
        {
            var i = GhostInput.Of(own.Control, default, Press(own.Control));
            Assert.Equal(1f, i.Press);
            Assert.True(Moved(own, i).Y < Moved(opposite, i).Y - 0.0005f, own.Node);
            // One rocker: whichever part is asked, the pad leans the same way.
            foreach (var arm in new[] { up, down, left, right })
            {
                var other = GhostInput.Of(arm.Control, default, Press(own.Control));
                own.Pose(i, out var pos, out var rot);
                arm.Pose(other, out var otherPos, out var otherRot);
                Assert.Equal(pos, otherPos);
                Assert.Equal(rot, otherRot);
                Assert.Equal(arm == own ? 1f : 0f, other.Press);
            }
        }
    }

    static string[] Lit(ControllerGhostModel m, bool left, VRControl c)
    {
        var marks = new ControllerHintMarks();
        marks.Mark(left, c, 1);
        var on = new bool[m.Parts.Length];
        var markers = new bool[8];
        m.LitParts(marks, left, 1, on, markers);
        Assert.DoesNotContain(true, markers);
        return m
            .Parts.Where((_, i) => on[i])
            .Select(p => p.Node)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    [Fact]
    public void Hints_SecondaryLightsWhatItsLabelNames()
    {
        var right = Right().Build();
        var left = Left().Build();
        Assert.Equal(
            new[] { "button_b", "button_x", "button_y" },
            Lit(right, false, VRControl.Secondary)
        );
        Assert.Equal(new[] { "dpad_up" }, Lit(left, true, VRControl.Secondary));
        Assert.Equal(new[] { "button_a" }, Lit(right, false, VRControl.Primary));
        Assert.Equal(new[] { "dpad_down" }, Lit(left, true, VRControl.Primary));
        Assert.Equal(new[] { "thumbstick" }, Lit(left, true, VRControl.StickUp));
        foreach (var m in new[] { left, right })
        {
            // Its parts are East, West and North, so no dot of its own.
            Assert.False(m.Owns(VRControl.Secondary));
            Assert.True(m.Owns(VRControl.Primary));
        }
    }

    [Fact]
    public void Spots_AreThePartsCentres()
    {
        foreach (var m in new[] { Right().Build(), Left().Build() })
        {
            foreach (var c in Enum.GetValues<VRControl>())
            {
                Assert.True(m.TrySpot(c, out var spot));
                if (c is not (VRControl.StickUp or VRControl.StickDown))
                    Assert.Equal(m.Parts[m.PartFor(c)].Centre, spot);
            }
            var forward = ControllerGhostModel.StickFlick * new Vector3(0f, -0.5f, 0.8660254f);
            m.TrySpot(VRControl.StickClick, out var stick);
            m.TrySpot(VRControl.StickUp, out var up);
            m.TrySpot(VRControl.StickDown, out var down);
            TestUtil.Near(stick + forward, up, 1e-6f);
            TestUtil.Near(stick - forward, down, 1e-6f);

            foreach (
                var c in new[]
                {
                    GhostControl.East,
                    GhostControl.West,
                    GhostControl.North,
                    GhostControl.Bumper,
                }
            )
            {
                Assert.True(m.TrySpot(c, out var own));
                Assert.Equal(Part(m, c).Centre, own);
                Assert.Equal(own, m.FingerAt(c, default, false));
            }
            Assert.False(m.TrySpot(GhostControl.Trigger, out _));
            Assert.False(m.TrySpot(GhostControl.Body, out _));
            Assert.False(m.TrySpot(GhostControl.Secondary, out _));
            Assert.False(m.TrySpot(GhostControl.Thumbrest, out _));
        }
    }

    [Fact]
    public void Body_TakesWhatHasNoControlAndLeavesOutTheHidden()
    {
        var h = Right();
        int box = h.Build().Parts[0].Triangles.Length;
        h.Add("something_new", Box(new Vector3(0f, 0.02f, 0.12f)));
        h.Add("button_system", Box(new Vector3(0f, 0.02f, 0.14f)), Slides());
        var m = h.Build();
        Assert.Equal(3 * box, m.Parts[0].Triangles.Length);
        Assert.Equal(10, m.Parts.Length);
        // The hidden part is not even read.
        h.Files.Remove("status.obj");
        h.Build();
    }

    static string Fails(Action<Hand> change, Func<Hand> hand = null)
    {
        var h = (hand ?? Right)();
        change(h);
        return Assert.Throws<FormatException>(() => h.Build()).Message;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{\"components\": ")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"components\": []}")]
    [InlineData("{\"components\": {}}")]
    [InlineData("{\"components\": {\"body\": 1}}")]
    public void Bad_Json(string json) =>
        Assert.Throws<FormatException>(() => ControllerGhostModel.FromSteamVR(json, _ => null));

    [Theory]
    [InlineData("body")]
    [InlineData("openxr_grip")]
    [InlineData("trigger")]
    [InlineData("button_grip")]
    [InlineData("thumbstick")]
    [InlineData("button_a")]
    [InlineData("button_b")]
    [InlineData("button_x")]
    [InlineData("button_y")]
    [InlineData("button_menu")]
    [InlineData("bumper")]
    public void Bad_AMissingComponent(string name) => Fails(h => h.Components.Remove(name));

    [Theory]
    [InlineData("body")]
    [InlineData("trigger")]
    public void Bad_AnUnreadableMeshNamesItsComponent(string name) =>
        Assert.Contains(name, Fails(h => h.Files.Remove(name + ".obj")), StringComparison.Ordinal);

    [Fact]
    public void Bad_AnEmptyDPadArm() =>
        Fails(
            h => h.Files["dpad.obj"] = Box(PadCentre + new Vector3(0.006f, 0f, 0f), 0.001f),
            Left
        );

    [Theory]
    [InlineData("\"motion\": {\"type\": \"wobble\"}")]
    [InlineData("\"motion\": {}")]
    [InlineData("\"motion\": 1")]
    [InlineData("\"visibility\": {}")]
    [InlineData(
        "\"motion\": {\"type\": \"translate\", \"value_mapping\": [0, 0.001], \"axis\": [0, 0.4, 0]}"
    )]
    [InlineData(
        "\"motion\": {\"type\": \"translate\", \"value_mapping\": [0, 0.001], \"axis\": [0, 1]}"
    )]
    [InlineData(
        "\"motion\": {\"type\": \"translate\", \"value_mapping\": [0], \"axis\": [0, 1, 0]}"
    )]
    [InlineData(
        "\"motion\": {\"type\": \"translate\", \"value_mapping\": [0, true], \"axis\": [0, 1, 0]}"
    )]
    [InlineData(
        "\"motion\": {\"type\": \"translate\", \"value_mapping\": [0, 1e99], \"axis\": [0, 1, 0]}"
    )]
    [InlineData(
        "\"motion\": {\"type\": \"rotate\", \"value_mapping\": [0, 5], \"axis\": [0, 1, 0]}"
    )]
    [InlineData("\"motion\": {\"type\": \"dpad\"}")]
    public void Bad_Motion(string motion) =>
        Fails(h => h.Add("button_a", Box(new Vector3(0f, 0.006f, 0.05f)), motion));

    [Fact]
    public void Bad_AVertexOffTheController()
    {
        Fails(h => h.Add("body", Box(new Vector3(0f, 1f, 0.1f))));
        Fails(h => h.Add("body", Triangle(new(float.NaN, 0f, 0f), Vector3.UnitX, Vector3.UnitZ)));
        Fails(h => h.Grip("[0, 0, 1]", "[0, 0, 0]"));
    }
}
