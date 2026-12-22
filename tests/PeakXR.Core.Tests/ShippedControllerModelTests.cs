using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PeakXR.Core.Tests;

/// <summary>
/// Every controller model the package ships (assets/controllers) loads, splits into the parts the hints light and
/// sits the way <see cref="GripFrame"/> says a controller does: trigger under the fingers at the thumb end, the grip
/// down the handle, face buttons on top. Pins the axis signs of the glTF-to-grip conversion, not millimetres.
/// </summary>
public class ShippedControllerModelTests
{
    static readonly VRControl[] Index =
    {
        VRControl.Trigger,
        VRControl.Primary,
        VRControl.Secondary,
        VRControl.StickClick,
        VRControl.Menu,
    };
    static readonly VRControl[] Touch =
    {
        VRControl.Trigger,
        VRControl.Grip,
        VRControl.Primary,
        VRControl.Secondary,
        VRControl.StickClick,
    };
    static readonly VRControl[] Reverb =
    {
        VRControl.Trigger,
        VRControl.Grip,
        VRControl.Primary,
        VRControl.Secondary,
        VRControl.StickClick,
        VRControl.Menu,
    };
    static readonly VRControl[] Vive =
    {
        VRControl.Trigger,
        VRControl.Grip,
        VRControl.Menu,
        VRControl.StickClick,
        VRControl.Primary,
        VRControl.Secondary,
    };
    static readonly VRControl[] Generic =
    {
        VRControl.Trigger,
        VRControl.Grip,
        VRControl.StickClick,
    };

    static string Root()
    {
        var dir = new DirectoryInfo(System.AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "PeakXR.sln")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir.FullName, "assets", "controllers");
    }

    public static IEnumerable<object[]> Files() =>
        ControllerProfiles
            .Shipped.SelectMany(p => new[] { (p, true), (p, false) })
            .Select(x => new object[] { x.p.Id, x.Item2 });

    static ControllerProfile Profile(string id) =>
        ControllerProfiles.Shipped.Single(p => p.Id == id);

    static ControllerGhostModel Load(string id, bool left)
    {
        return ControllerGhostModel.Build(Read(id, left));
    }

    static GlbModel Read(string id, bool left)
    {
        var path = Path.Combine(Root(), id, Profile(id).File(left));
        Assert.True(File.Exists(path), path);
        return Glb.Read(File.ReadAllBytes(path));
    }

    /// <summary>Controls that have a mesh part on <paramref name="id"/>; the rest of the eight are listed per case.</summary>
    static VRControl[] WithParts(string id) =>
        id switch
        {
            "valve-index" => Index,
            "htc-vive" => Vive,
            "generic-trigger-squeeze-thumbstick" => Generic,
            "hp-mixed-reality" => Reverb,
            _ => Touch,
        };

    [Theory]
    [MemberData(nameof(Files))]
    public void Loads_WithItsGeometryNearTheGrip(string id, bool left)
    {
        var m = Load(id, left);
        Assert.True(m.Parts.Sum(p => p.Triangles.Length / 3) > 100);
        foreach (var part in m.Parts)
        {
            Assert.Equal(part.Positions.Length, part.Shade.Length);
            Assert.All(part.Positions, v => Assert.True(v.Length() < 0.2f, $"{part.Node} {v}"));
            Assert.All(part.Triangles, t => Assert.InRange(t, 0, part.Positions.Length - 1));
        }
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void HasThePartsItsProfileNames(string id, bool left)
    {
        var m = Load(id, left);
        var withParts = WithParts(id);
        foreach (var c in withParts)
        {
            Assert.True(m.PartFor(c) >= 0, $"{c} has no part");
            Assert.True(m.TrySpot(c, out _), $"{c} has no spot");
        }
        // The stick's flicks share its part.
        Assert.Equal(m.PartFor(VRControl.StickClick), m.PartFor(VRControl.StickUp));
        Assert.Equal(m.PartFor(VRControl.StickClick), m.PartFor(VRControl.StickDown));
        switch (id)
        {
            case "valve-index":
                // The Index squeeze node has no mesh of its own: a spot, lit by a marker.
                Assert.Equal(-1, m.PartFor(VRControl.Grip));
                Assert.True(m.TrySpot(VRControl.Grip, out _));
                break;
            case "htc-vive":
            case "hp-mixed-reality":
                break;
            case "generic-trigger-squeeze-thumbstick":
                foreach (var c in new[] { VRControl.Primary, VRControl.Secondary, VRControl.Menu })
                {
                    Assert.Equal(-1, m.PartFor(c));
                    Assert.False(m.TrySpot(c, out _), $"{c} has a spot");
                }
                break;
            default:
                Assert.Equal(-1, m.PartFor(VRControl.Menu));
                Assert.False(m.TrySpot(VRControl.Menu, out _));
                break;
        }
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void SitsInTheGripFrame(string id, bool left)
    {
        var m = Load(id, left);
        Assert.True(m.TrySpot(VRControl.Trigger, out var trigger));
        Assert.True(m.TrySpot(VRControl.Grip, out var grip));
        // Trigger under the fingers (-Y) at the thumb end (+Z); the grip lower down the handle.
        Assert.True(trigger.Y < -0.01f, $"trigger {trigger}");
        Assert.True(trigger.Z > 0.015f, $"trigger {trigger}");
        Assert.True(grip.Z < trigger.Z - 0.02f, $"grip {grip}, trigger {trigger}");
        if (m.TrySpot(VRControl.Primary, out Vector3 primary))
        {
            Assert.True(primary.Z > 0.01f, $"primary {primary}");
            // A sits toward the palm side: -X on the right hand, +X on the left.
            if (id is "valve-index" or "hp-mixed-reality")
                Assert.True(left ? primary.X > 0f : primary.X < 0f, $"primary {primary}");
        }
    }

    const string Stick = "xr_standard_thumbstick_pressed";
    const string StickX = "xr_standard_thumbstick_xaxis_pressed";
    const string StickY = "xr_standard_thumbstick_yaxis_pressed";

    static GhostInput Pressed(float press, float x = 0f, float y = 0f) =>
        new() { Press = press, Axes = new Vector2(x, y) };

    static IEnumerable<ControllerGhostPart> PartsOf(ControllerGhostModel m, GhostControl c) =>
        m.Parts.Where(p => p.Control == c);

    static Vector3[] Posed(ControllerGhostPart part, GhostInput i)
    {
        part.Pose(i, out var pos, out var rot);
        return part.Positions.Select(v => pos + Vector3.Transform(v, rot)).ToArray();
    }

    static Vector3 Mean(Vector3[] v) => v.Aggregate(Vector3.Zero, (a, b) => a + b) / v.Length;

    static Vector3 Travel(ControllerGhostPart part, GhostInput i) =>
        Mean(Posed(part, i)) - Mean(part.Positions);

    static float Turned(ControllerGhostPart part, GhostInput i)
    {
        part.Pose(i, out _, out var rot);
        return TestUtil.AngleDeg(Quaternion.Identity, rot);
    }

    /// <summary>Moves the file's own nodes to their end poses and builds the model again: what each part must look like
    /// there.</summary>
    static void MatchesFile(
        string id,
        bool left,
        GhostControl control,
        GhostInput input,
        params (string value, string end)[] nodes
    )
    {
        var file = Read(id, left);
        foreach (var (value, end) in nodes)
        {
            int v = file.Find(value),
                e = file.Find(end);
            Assert.True(v >= 0 && e >= 0, $"{value} or {end} missing");
            Assert.Equal(file.Nodes[v].Parent, file.Nodes[e].Parent);
            file.Nodes[v].Local = file.Nodes[e].Local;
        }
        var expected = PartsOf(ControllerGhostModel.Build(file), control).ToArray();
        var actual = PartsOf(Load(id, left), control).ToArray();
        Assert.NotEmpty(actual);
        Assert.Equal(expected.Length, actual.Length);
        for (int p = 0; p < actual.Length; p++)
        {
            var posed = Posed(actual[p], input);
            for (int i = 0; i < posed.Length; i++)
                TestUtil.Near(expected[p].Positions[i], posed[i], 5e-5f);
        }
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Pose_FullPressMatchesTheFilesOwnEndNode(string id, bool left)
    {
        const string Trigger = "xr_standard_trigger_pressed";
        MatchesFile(
            id,
            left,
            GhostControl.Trigger,
            Pressed(1f),
            (Trigger + "_value", Trigger + "_max")
        );
        const string Squeeze = "xr_standard_squeeze_pressed";
        if (id == "htc-vive")
        {
            Assert.Equal(2, PartsOf(Load(id, left), GhostControl.Grip).Count());
            MatchesFile(
                id,
                left,
                GhostControl.Grip,
                Pressed(1f),
                (Squeeze + "_value", Squeeze + "_max"),
                (Squeeze + "_mirror_value", Squeeze + "_mirror_max")
            );
            MatchesFile(
                id,
                left,
                GhostControl.Menu,
                Pressed(1f),
                ("menu_pressed_value", "menu_pressed_max")
            );
        }
        else if (id != "valve-index")
            MatchesFile(
                id,
                left,
                GhostControl.Grip,
                Pressed(1f),
                (Squeeze + "_value", Squeeze + "_max")
            );
        if (id is "htc-vive" or "valve-index")
            MatchesFile(
                id,
                left,
                GhostControl.Pad,
                Pressed(1f),
                ("xr_standard_touchpad_pressed_value", "xr_standard_touchpad_pressed_max")
            );
        if (id == "hp-mixed-reality")
            MatchesFile(
                id,
                left,
                GhostControl.Menu,
                Pressed(1f),
                left ? ("VALUE.002", "PRESSED.002") : ("VALUE.004", "PRESSED.004")
            );
        if (id is "htc-vive" or "generic-trigger-squeeze-thumbstick")
            return;
        bool xy = left && id != "valve-index";
        foreach (
            var (control, button) in new[]
            {
                (GhostControl.Primary, xy ? "x" : "a"),
                (GhostControl.Secondary, xy ? "y" : "b"),
            }
        )
            MatchesFile(
                id,
                left,
                control,
                Pressed(1f),
                (button + "_button_pressed_value", button + "_button_pressed_max")
            );
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Pose_StickMatchesTheFilesOwnEndNodes(string id, bool left)
    {
        if (id == "htc-vive")
        {
            Assert.Empty(PartsOf(Load(id, left), GhostControl.Stick));
            return;
        }
        void Check(GhostInput i, params (string, string)[] nodes) =>
            MatchesFile(id, left, GhostControl.Stick, i, nodes);

        var press = (Stick + "_value", Stick + "_max");
        var right = (StickX + "_value", StickX + "_max");
        var forward = (StickY + "_value", StickY + "_min");
        Check(Pressed(1f), press);
        Check(Pressed(0f, x: 1f), right);
        Check(Pressed(0f, x: -1f), (StickX + "_value", StickX + "_min"));
        Check(Pressed(0f, y: 1f), forward);
        Check(Pressed(0f, y: -1f), (StickY + "_value", StickY + "_max"));
        Check(Pressed(1f, 1f, 1f), press, right, forward);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Pose_RestIsExactAndHalfIsHalf(string id, bool left)
    {
        var m = Load(id, left);
        foreach (var part in m.Parts)
        {
            part.Pose(default, out var pos, out var rot);
            Assert.Equal(Vector3.Zero, pos);
            Assert.Equal(Quaternion.Identity, rot);
        }
        foreach (var part in PartsOf(m, GhostControl.Trigger).Concat(PartsOf(m, GhostControl.Grip)))
        {
            float full = Turned(part, Pressed(1f));
            TestUtil.Near(full / 2f, Turned(part, Pressed(0.5f)), 0.1f);
            if (full > 1f)
                continue;
            var slide = Travel(part, Pressed(1f));
            Assert.True(slide.Length() > 5e-4f, $"{part.Node} does not move");
            TestUtil.Near(slide / 2f, Travel(part, Pressed(0.5f)), 1e-5f);
        }
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Pose_MovesTheWayTheFingerDoes(string id, bool left)
    {
        var m = Load(id, left);
        var trigger = Assert.Single(PartsOf(m, GhostControl.Trigger));
        Assert.True(Travel(trigger, Pressed(1f)).Y > 1e-4f, "trigger");
        float degrees = id switch
        {
            "valve-index" => 20.5f,
            "oculus-touch-v3" => 15.6f,
            "meta-quest-touch-plus" => 18.1f,
            "meta-quest-touch-pro" => 23.1f,
            "htc-vive" => 29.4f,
            _ => 14f,
        };
        TestUtil.Near(degrees, Turned(trigger, Pressed(1f)), 0.3f);
        foreach (
            var c in new[]
            {
                GhostControl.Primary,
                GhostControl.Secondary,
                GhostControl.Menu,
                GhostControl.Pad,
            }
        )
        foreach (var part in PartsOf(m, c))
            Assert.True(Travel(part, Pressed(1f)).Y < -1e-4f, $"{c} does not sink");
        foreach (var part in PartsOf(m, GhostControl.Stick))
        {
            // Forward is toward the fingers, where StickUp sits.
            Assert.True(Travel(part, Pressed(0f, y: 1f)).Y < -5e-4f, "forward");
            Assert.True(Travel(part, Pressed(0f, y: -1f)).Y > 5e-4f, "back");
            Assert.True(Travel(part, Pressed(0f, x: 1f)).X > 5e-4f, "right");
            Assert.True(Travel(part, Pressed(0f, x: -1f)).X < -5e-4f, "left");
        }
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void EveryStickMeshHangsUnderBothAxes(string id, bool left)
    {
        var file = Read(id, left);
        int stick = file.Find(Stick + "_value");
        if (stick < 0)
            return;
        int y = file.Find(StickY + "_value");
        bool Under(int node, int ancestor)
        {
            for (; node >= 0; node = file.Nodes[node].Parent)
                if (node == ancestor)
                    return true;
            return false;
        }
        Assert.True(Under(y, file.Find(StickX + "_value")));
        for (int n = 0; n < file.Nodes.Length; n++)
            if (file.Nodes[n].Mesh >= 0 && Under(n, stick))
                Assert.True(Under(n, y), file.Nodes[n].Name);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Owns_IsFalseOnlyWhereAControlBorrowsThePad(string id, bool left)
    {
        var m = Load(id, left);
        VRControl[] borrowed = id switch
        {
            "htc-vive" => new[]
            {
                VRControl.Primary,
                VRControl.Secondary,
                VRControl.StickClick,
                VRControl.StickUp,
                VRControl.StickDown,
            },
            "valve-index" => new[] { VRControl.Menu },
            _ => Array.Empty<VRControl>(),
        };
        foreach (var c in Enum.GetValues<VRControl>())
            Assert.Equal(!borrowed.Contains(c), m.Owns(c));
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void FaceButtons_LeaveTheirColourVisibleRoundTheFingerDot(string id, bool left)
    {
        if (
            id
            is not (
                "valve-index"
                or "oculus-touch-v3"
                or "meta-quest-touch-plus"
                or "meta-quest-touch-pro"
            )
        )
            return;
        var m = Load(id, left);
        foreach (var c in new[] { GhostControl.Primary, GhostControl.Secondary })
        {
            var (min, max) = Bounds(Assert.Single(PartsOf(m, c)));
            Assert.True(max.X - min.X >= 0.0085f && max.Z - min.Z >= 0.0085f, $"{c} {max - min}");
        }
    }

    static (Vector3 min, Vector3 max) Bounds(ControllerGhostPart part) =>
        (part.Positions.Aggregate(Vector3.Min), part.Positions.Aggregate(Vector3.Max));

    [Theory]
    [InlineData("valve-index", true)]
    [InlineData("valve-index", false)]
    [InlineData("htc-vive", true)]
    [InlineData("htc-vive", false)]
    public void FingerAt_PadFollowsTheThumb(string id, bool left)
    {
        var m = Load(id, left);
        Vector3 At(float x, float y) => m.FingerAt(GhostControl.Pad, Pressed(0f, x, y), left);
        var rest = At(0f, 0f);
        foreach (int sign in new[] { 1, -1 })
        {
            var y = At(0f, sign) - rest;
            Assert.True(y.Z * sign > 0f, $"y {y}");
            Assert.InRange(y.Length(), 0.005f, 0.025f);
            var x = At(sign, 0f) - rest;
            Assert.True(x.X * sign > 0f, $"x {x}");
            Assert.InRange(x.Length(), 0.005f, 0.025f);
        }
        TestUtil.Near((At(0f, 1f) - rest) / 2f, At(0f, 0.5f) - rest, 1e-6f);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FingerAt_PadWithoutNodesRunsBetweenTheFaceButtonDots(bool left)
    {
        // A WMR controller on the generic model: a click at either end lights the dot under the thumb.
        var m = Load("generic-trigger-squeeze-thumbstick", left);
        Vector3 At(float x, float y) => m.FingerAt(GhostControl.Pad, Pressed(0f, x, y), left);
        var primary = ControllerLabels.Spot(VRControl.Primary, left, m);
        var secondary = ControllerLabels.Spot(VRControl.Secondary, left, m);
        TestUtil.Near(secondary, At(0f, 1f), 1e-6f);
        TestUtil.Near(primary, At(0f, -1f), 1e-6f);
        TestUtil.Near((primary + secondary) / 2f, At(0f, 0f), 1e-6f);
        TestUtil.Near(At(0f, 0f) + new Vector3(0.008f, 0f, 0f), At(1f, 0f), 1e-6f);
    }

    [Theory]
    [InlineData("meta-quest-touch-plus", true)]
    [InlineData("meta-quest-touch-plus", false)]
    [InlineData("meta-quest-touch-pro", true)]
    [InlineData("meta-quest-touch-pro", false)]
    public void FingerAt_TriggerFollowsCurlAndSlide(string id, bool left)
    {
        var m = Load(id, left);
        Assert.True(m.TrySpot(VRControl.Trigger, out var spot));
        var (min, max) = Bounds(Assert.Single(PartsOf(m, GhostControl.Trigger)));
        Vector3 At(float curl, float slide) =>
            m.FingerAt(GhostControl.Trigger, Pressed(0f, curl, slide), left);
        Assert.Equal(spot, At(1f, 0.5f));
        float palm = left ? -1f : 1f;
        foreach (float v in new[] { 0f, 0.5f, 1f })
        {
            Assert.InRange(At(1f, v).X, min.X, max.X);
            TestUtil.Near(spot.Y, At(1f, v).Y, 1e-6f);
        }
        Assert.True((At(1f, 0.5f).X - At(1f, 0f).X) * palm > 0f);
        Assert.True((At(1f, 1f).X - At(1f, 0.5f).X) * palm > 0f);
        Assert.True(At(0f, 0.5f).Y < At(0.5f, 0.5f).Y && At(0.5f, 0.5f).Y < spot.Y);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void FingerAt_OtherControlsAreTheirOwnSpot(string id, bool left)
    {
        var m = Load(id, left);
        var full = Pressed(1f, 1f, 1f);
        foreach (
            var c in new[]
            {
                VRControl.Grip,
                VRControl.Primary,
                VRControl.Secondary,
                VRControl.StickClick,
                VRControl.Menu,
            }
        )
            Assert.Equal(
                ControllerLabels.Spot(c, left, m),
                m.FingerAt(ControllerGhostModel.ControlOf(c), full, left)
            );
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void TrySpot_ThumbrestWhereTheModelHasOne(string id, bool left)
    {
        var m = Load(id, left);
        bool touch = id is "oculus-touch-v3" or "meta-quest-touch-plus" or "meta-quest-touch-pro";
        Assert.Equal(touch, m.TrySpot(GhostControl.Thumbrest, out var spot));
        if (touch)
            Assert.Equal(spot, m.FingerAt(GhostControl.Thumbrest, default, left));
        Assert.False(m.TrySpot(GhostControl.Trigger, out _));
        Assert.False(m.TrySpot(GhostControl.Body, out _));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TrySpot_StylusIsTheEndOfTheTouchProHandle(bool left)
    {
        var m = Load("meta-quest-touch-pro", left);
        Assert.True(m.TrySpot(GhostControl.Stylus, out var spot));
        TestUtil.Near(new Vector3(left ? -0.0099f : 0.0099f, 0.0014f, -0.0729f), spot, 1e-3f);
        Assert.Equal(spot, m.FingerAt(GhostControl.Stylus, default, left));
    }

    [Fact]
    public void EveryFolderIsAShippedProfile()
    {
        var ids = ControllerProfiles.Shipped.Select(p => p.Id).ToHashSet();
        foreach (var dir in Directory.GetDirectories(Root()))
            Assert.Contains(Path.GetFileName(dir), ids);
    }
}
