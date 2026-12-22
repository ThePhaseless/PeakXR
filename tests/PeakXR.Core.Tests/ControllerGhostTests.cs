using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PeakXR.Core.Tests;

public class ControllerGhostTests
{
    sealed record N(
        string Name,
        int Parent = -1,
        bool Mesh = false,
        float X = 0f,
        float Y = 0f,
        float Z = 0f,
        bool Mirror = false
    );

    // Every mesh node draws mesh 0: the triangle (0,0,0), (0.01,0,0), (0,0.01,0), normals +Z (glTF, counterclockwise).
    static byte[] Bytes(bool normals, params N[] nodes)
    {
        var json = new StringBuilder("{\"asset\": {\"version\": \"2.0\"}, \"nodes\": [");
        for (int i = 0; i < nodes.Length; i++)
        {
            var n = nodes[i];
            var children = new List<int>();
            for (int j = 0; j < nodes.Length; j++)
                if (nodes[j].Parent == i)
                    children.Add(j);
            if (i > 0)
                json.Append(", ");
            json.Append(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{{\"name\": \"{n.Name}\", \"translation\": [{n.X}, {n.Y}, {n.Z}], \"children\": [{string.Join(",", children)}]"
                )
            );
            if (n.Mesh)
                json.Append(", \"mesh\": 0");
            if (n.Mirror)
                json.Append(", \"scale\": [1, 1, -1]");
            json.Append('}');
        }
        json.Append(
            normals
                ? """
                ],
                "meshes": [{"primitives": [{"attributes": {"POSITION": 0, "NORMAL": 1}, "indices": 2}]}],
                "accessors": [
                  {"bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3"},
                  {"bufferView": 1, "componentType": 5126, "count": 3, "type": "VEC3"},
                  {"bufferView": 2, "componentType": 5123, "count": 3, "type": "SCALAR"}
                ],
                "bufferViews": [
                  {"buffer": 0, "byteLength": 36},
                  {"buffer": 0, "byteOffset": 36, "byteLength": 36},
                  {"buffer": 0, "byteOffset": 72, "byteLength": 6}
                ],
                "buffers": [{"byteLength": 78}]}
                """
                : """
                ],
                "meshes": [{"primitives": [{"attributes": {"POSITION": 0}, "indices": 2}]}],
                "accessors": [
                  {"bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3"},
                  {},
                  {"bufferView": 2, "componentType": 5123, "count": 3, "type": "SCALAR"}
                ],
                "bufferViews": [
                  {"buffer": 0, "byteLength": 36},
                  {"buffer": 0, "byteOffset": 36, "byteLength": 36},
                  {"buffer": 0, "byteOffset": 72, "byteLength": 6}
                ],
                "buffers": [{"byteLength": 78}]}
                """
        );
        var bin = GlbBuilder.Bin(
            0f,
            0f,
            0f,
            0.01f,
            0f,
            0f,
            0f,
            0.01f,
            0f,
            0f,
            0f,
            1f,
            0f,
            0f,
            1f,
            0f,
            0f,
            1f,
            (ushort)0,
            (ushort)1,
            (ushort)2
        );
        return GlbBuilder.Build(json.ToString(), bin);
    }

    static ControllerGhostModel Ghost(params N[] nodes) =>
        ControllerGhostModel.Build(Glb.Read(Bytes(true, nodes)));

    // Index-like right controller: body, A, B, trigger, a squeeze node with no mesh, a stick and a touchpad.
    static ControllerGhostModel IndexLike() =>
        Ghost(
            new N("root"),
            new N("body", 0, Mesh: true),
            new N("a_button_pressed_value", 0, Mesh: true, X: 0.02f, Z: -0.04f),
            new N("b_button_pressed_value", 0, Mesh: true, X: 0.02f, Z: -0.05f),
            new N("xr_standard_trigger_pressed_value", 0, Mesh: true, Y: -0.03f, Z: -0.04f),
            new N("xr_standard_squeeze_pressed_value", 0, X: -0.015f, Z: 0.02f),
            new N("xr_standard_thumbstick", 0),
            new N("xr_standard_thumbstick_pressed_value", 6, Y: 0.01f),
            new N("stick_mesh", 7, Mesh: true),
            new N("xr_standard_touchpad_pressed_value", 0, Mesh: true, Z: 0.01f)
        );

    // Vive-like: touchpad, menu, trigger and two squeeze meshes; no buttons, no stick.
    static ControllerGhostModel ViveLike() =>
        Ghost(
            new N("body", Mesh: true),
            new N("xr_standard_touchpad_pressed_value", Mesh: true, Z: -0.03f),
            new N("menu_pressed_value", Mesh: true, Z: -0.01f),
            new N("xr_standard_trigger_pressed_value", Mesh: true, Y: -0.03f),
            new N("xr_standard_squeeze_pressed_value", Mesh: true, X: 0.02f),
            new N("xr_standard_squeeze_pressed_mirror_value", Mesh: true, X: -0.02f)
        );

    static void AllFrontFacesOut(ControllerGhostModel g)
    {
        foreach (var p in g.Parts)
        {
            Assert.Equal(p.Positions.Length, p.Normals.Length);
            Assert.Equal(p.Positions.Length, p.Shade.Length);
            Assert.Equal(0, p.Triangles.Length % 3);
            for (int t = 0; t < p.Triangles.Length; t += 3)
            {
                var a = p.Positions[p.Triangles[t]];
                var b = p.Positions[p.Triangles[t + 1]];
                var c = p.Positions[p.Triangles[t + 2]];
                // Unity: Cross(b - a, c - a) is the front face's normal (as Mesh.RecalculateNormals computes it).
                Assert.True(
                    Vector3.Dot(Vector3.Cross(b - a, c - a), p.Normals[p.Triangles[t]]) > 0f,
                    $"triangle {t / 3} of {p.Node} faces inward"
                );
            }
        }
    }

    [Fact]
    public void Build_FlipsZOfPositionsAndNormals()
    {
        var g = Ghost(new N("shell", Mesh: true, X: 0.1f, Y: 0.2f, Z: 0.3f));
        var body = Assert.Single(g.Parts);
        Assert.Equal("body", body.Node);
        Assert.Equal(3, body.Positions.Length);
        TestUtil.Near(new Vector3(0.1f, 0.2f, -0.3f), body.Positions[0]);
        TestUtil.Near(new Vector3(0.11f, 0.2f, -0.3f), body.Positions[1]);
        TestUtil.Near(new Vector3(0.1f, 0.21f, -0.3f), body.Positions[2]);
        Assert.All(body.Normals, n => TestUtil.Near(-Vector3.UnitZ, n));
        // Shade is baked from the flipped normal: -Z faces away from the light.
        Assert.All(body.Shade, v => TestUtil.Near(0.55f, v));
    }

    [Fact]
    public void Build_ReversesWinding()
    {
        var p = Assert.Single(Ghost(new N("shell", Mesh: true)).Parts);
        Assert.Equal(new[] { 0, 2, 1 }, p.Triangles);
        AllFrontFacesOut(Ghost(new N("shell", Mesh: true)));
    }

    [Fact]
    public void Build_KeepsWindingUnderANegativeScaleNode()
    {
        var g = Ghost(new N("mirrored", Mirror: true), new N("shell", 0, Mesh: true));
        var p = Assert.Single(g.Parts);
        Assert.Equal(new[] { 0, 1, 2 }, p.Triangles);
        // The mirror turns the +Z normal to -Z, the flip back to +Z.
        Assert.All(p.Normals, n => TestUtil.Near(Vector3.UnitZ, n));
        Assert.All(p.Shade, v => TestUtil.Near(0.55f + 0.45f * 0.867f, v, 1e-3f));
        AllFrontFacesOut(g);
    }

    [Fact]
    public void Build_FrontFacesOutOnEveryPart()
    {
        AllFrontFacesOut(IndexLike());
        AllFrontFacesOut(ViveLike());
    }

    [Fact]
    public void Build_SplitsBodyAndParts_NearestChosenAncestorWins()
    {
        var g = Ghost(
            new N("root"),
            new N("shell", 0, Mesh: true),
            new N("a_button_pressed_value", 0, Mesh: true, X: 0.02f),
            new N("b_button_pressed_value", 2, Mesh: true, Z: 0.01f),
            new N("a_detail", 2, Mesh: true)
        );
        Assert.Equal(3, g.Parts.Length);
        Assert.Equal("body", g.Parts[0].Node);
        Assert.Equal(3, g.Parts[0].Triangles.Length);
        var a = g.Parts[g.PartFor(VRControl.Primary)];
        var b = g.Parts[g.PartFor(VRControl.Secondary)];
        Assert.Equal("a_button_pressed_value", a.Node);
        Assert.Equal(6, a.Triangles.Length);
        Assert.Equal("b_button_pressed_value", b.Node);
        Assert.Equal(3, b.Triangles.Length);
        Assert.True(g.TrySpot(VRControl.Secondary, out var bSpot));
        TestUtil.Near(new Vector3(0.025f, 0.005f, -0.01f), bSpot);
    }

    [Fact]
    public void Build_NoBodyMeshes_OmitsTheBodyPart()
    {
        var g = Ghost(new N("xr_standard_trigger_pressed_value", Mesh: true));
        Assert.Equal("xr_standard_trigger_pressed_value", Assert.Single(g.Parts).Node);
        Assert.Equal(0, g.PartFor(VRControl.Trigger));
    }

    [Fact]
    public void Build_SpotIsTheMeshCentreNotTheNodeOrigin()
    {
        var g = Ghost(
            new N("xr_standard_squeeze_pressed_value"),
            new N("squeeze_mesh", 0, Mesh: true, Z: 0.06f)
        );
        Assert.True(g.TrySpot(VRControl.Grip, out var spot));
        TestUtil.Near(new Vector3(0.005f, 0.005f, -0.06f), spot);
    }

    [Fact]
    public void Build_MeshlessChosenNode_HasASpotButNoPart()
    {
        var g = IndexLike();
        Assert.Equal(-1, g.PartFor(VRControl.Grip));
        Assert.True(g.TrySpot(VRControl.Grip, out var spot));
        TestUtil.Near(new Vector3(-0.015f, 0f, -0.02f), spot);
    }

    [Fact]
    public void Build_NoCandidate_HasNoSpot()
    {
        var g = Ghost(
            new N("shell", Mesh: true),
            new N("xr_standard_trigger_pressed_value", Mesh: true)
        );
        Assert.False(g.TrySpot(VRControl.Menu, out _));
        Assert.Equal(-1, g.PartFor(VRControl.Menu));
        Assert.False(g.TrySpot(VRControl.Primary, out _));
        Assert.False(g.TrySpot(VRControl.StickUp, out _));
    }

    [Fact]
    public void Build_ViveLike_FaceButtonsAndStickUseTheTouchpad()
    {
        var g = ViveLike();
        int pad = g.PartFor(VRControl.Primary);
        Assert.Equal("xr_standard_touchpad_pressed_value", g.Parts[pad].Node);
        Assert.Equal(pad, g.PartFor(VRControl.Secondary));
        Assert.Equal(pad, g.PartFor(VRControl.StickClick));
        Assert.Equal(pad, g.PartFor(VRControl.StickUp));
        Assert.Equal(pad, g.PartFor(VRControl.StickDown));
        Assert.Equal("menu_pressed_value", g.Parts[g.PartFor(VRControl.Menu)].Node);
    }

    [Fact]
    public void Build_MenuFallsToTheTouchpad()
    {
        var g = IndexLike();
        Assert.Equal("xr_standard_touchpad_pressed_value", g.Parts[g.PartFor(VRControl.Menu)].Node);
        Assert.Equal("a_button_pressed_value", g.Parts[g.PartFor(VRControl.Primary)].Node);
        Assert.Equal(
            "xr_standard_thumbstick_pressed_value",
            g.Parts[g.PartFor(VRControl.StickClick)].Node
        );
    }

    [Fact]
    public void Build_LeftTouchLike_UsesXAndY()
    {
        var g = Ghost(
            new N("x_button_pressed_value", Mesh: true),
            new N("y_button_pressed_value", Mesh: true, Z: -0.01f)
        );
        Assert.Equal("x_button_pressed_value", g.Parts[g.PartFor(VRControl.Primary)].Node);
        Assert.Equal("y_button_pressed_value", g.Parts[g.PartFor(VRControl.Secondary)].Node);
    }

    [Fact]
    public void Build_MirrorSqueezeSplitsIntoTwoGripPartsLitTogether()
    {
        var g = ViveLike();
        // body, touchpad, menu, trigger and the two grip halves, which move toward each other.
        Assert.Equal(6, g.Parts.Length);
        int first = g.PartFor(VRControl.Grip);
        int mirror = Array.FindIndex(
            g.Parts,
            p => p.Node == "xr_standard_squeeze_pressed_mirror_value"
        );
        Assert.Equal("xr_standard_squeeze_pressed_value", g.Parts[first].Node);
        foreach (int half in new[] { first, mirror })
        {
            Assert.Equal(GhostControl.Grip, g.Parts[half].Control);
            Assert.Equal(3, g.Parts[half].Triangles.Length);
        }
        Assert.True(g.TrySpot(VRControl.Grip, out var spot));
        // Bounds X run from -0.02 to 0.03.
        TestUtil.Near(new Vector3(0.005f, 0.005f, 0f), spot);

        var marks = new ControllerHintMarks();
        marks.Mark(false, VRControl.Grip, 1);
        var (parts, _) = Lit(g, marks, false, 1);
        for (int p = 0; p < parts.Length; p++)
            Assert.Equal(p == first || p == mirror, parts[p]);
    }

    [Fact]
    public void Pose_WithoutEndNodes_StaysAtRest()
    {
        var full = new GhostInput
        {
            Press = 1f,
            Force = 1f,
            Touch = true,
            Axes = Vector2.One,
        };
        foreach (var g in new[] { IndexLike(), ViveLike() })
        foreach (var part in g.Parts)
        {
            part.Pose(full, out var pos, out var rot);
            Assert.Equal(Vector3.Zero, pos);
            Assert.Equal(Quaternion.Identity, rot);
        }
    }

    [Theory]
    [InlineData(VRControl.Trigger, GhostControl.Trigger)]
    [InlineData(VRControl.Grip, GhostControl.Grip)]
    [InlineData(VRControl.Primary, GhostControl.Primary)]
    [InlineData(VRControl.Secondary, GhostControl.Secondary)]
    [InlineData(VRControl.StickClick, GhostControl.Stick)]
    [InlineData(VRControl.StickUp, GhostControl.Stick)]
    [InlineData(VRControl.StickDown, GhostControl.Stick)]
    [InlineData(VRControl.Menu, GhostControl.Menu)]
    public void ControlOf_NamesThePhysicalControl(VRControl c, GhostControl expected) =>
        Assert.Equal(expected, ControllerGhostModel.ControlOf(c));

    [Fact]
    public void Build_StickUpAndDownSitEitherSideOfTheStick()
    {
        var g = IndexLike();
        Assert.True(g.TrySpot(VRControl.StickClick, out var stick));
        Assert.True(g.TrySpot(VRControl.StickUp, out var up));
        Assert.True(g.TrySpot(VRControl.StickDown, out var down));
        TestUtil.Near(new Vector3(0.005f, 0.015f, 0f), stick);
        TestUtil.Near(stick + new Vector3(0f, -ControllerGhostModel.StickFlick, 0f), up);
        TestUtil.Near(stick + new Vector3(0f, ControllerGhostModel.StickFlick, 0f), down);
        Assert.Equal(g.PartFor(VRControl.StickClick), g.PartFor(VRControl.StickUp));
    }

    [Fact]
    public void Build_WithoutNormals_StillShades()
    {
        var g = ControllerGhostModel.Build(Glb.Read(Bytes(false, new N("shell", Mesh: true))));
        var p = Assert.Single(g.Parts);
        Assert.Equal(p.Positions.Length, p.Normals.Length);
        Assert.Equal(p.Positions.Length, p.Shade.Length);
        Assert.All(p.Shade, s => Assert.InRange(s, 0.55f, 1f));
    }

    [Fact]
    public void Shade_RangesFromAmbientToFull()
    {
        var l = Vector3.Normalize(new Vector3(0.3f, 0.4f, 0.87f));
        TestUtil.Near(1f, ControllerGhostModel.Shade(l));
        TestUtil.Near(0.55f, ControllerGhostModel.Shade(-l));
        var rng = new Random(7);
        for (int i = 0; i < 200; i++)
        {
            var n = Vector3.Normalize(
                new Vector3(
                    (float)rng.NextDouble() - 0.5f,
                    (float)rng.NextDouble() - 0.5f,
                    (float)rng.NextDouble() - 0.5f
                )
            );
            Assert.InRange(ControllerGhostModel.Shade(n), 0.55f, 1.0001f);
        }
    }

    static (bool[] parts, bool[] markers) Lit(
        ControllerGhostModel g,
        ControllerHintMarks marks,
        bool left,
        int frame
    )
    {
        var parts = new bool[g.Parts.Length];
        var markers = new bool[8];
        g.LitParts(marks, left, frame, parts, markers);
        return (parts, markers);
    }

    [Theory]
    [InlineData(VRControl.StickUp)]
    [InlineData(VRControl.StickDown)]
    [InlineData(VRControl.StickClick)]
    public void LitParts_AnyStickControlLightsTheSharedStick(VRControl control)
    {
        var g = IndexLike();
        var marks = new ControllerHintMarks();
        marks.Mark(false, control, 10);
        var (parts, markers) = Lit(g, marks, false, 10);
        int stick = g.PartFor(VRControl.StickClick);
        for (int p = 0; p < parts.Length; p++)
            Assert.Equal(p == stick, parts[p]);
        Assert.DoesNotContain(true, markers);
    }

    [Fact]
    public void LitParts_ViveTouchpadLitByPrimaryAlone()
    {
        var g = ViveLike();
        var marks = new ControllerHintMarks();
        marks.Mark(true, VRControl.Primary, 3);
        var (parts, _) = Lit(g, marks, true, 4);
        int pad = g.PartFor(VRControl.Primary);
        for (int p = 0; p < parts.Length; p++)
            Assert.Equal(p == pad, parts[p]);
    }

    [Fact]
    public void LitParts_ControlWithoutAPartLightsItsMarker()
    {
        var g = Ghost(new N("xr_standard_squeeze_pressed_value"));
        var marks = new ControllerHintMarks();
        marks.Mark(false, VRControl.Grip, 1);
        marks.Mark(false, VRControl.Menu, 1);
        var (_, markers) = Lit(g, marks, false, 1);
        for (int c = 0; c < 8; c++)
            Assert.Equal(c == (int)VRControl.Grip || c == (int)VRControl.Menu, markers[c]);
    }

    [Fact]
    public void LitParts_StaleOrOtherHandMarksClearBothArrays()
    {
        var g = IndexLike();
        var marks = new ControllerHintMarks();
        marks.Mark(false, VRControl.Trigger, 10);
        marks.Mark(false, VRControl.Grip, 10);
        var parts = new bool[g.Parts.Length];
        var markers = new bool[8];
        Array.Fill(parts, true);
        Array.Fill(markers, true);
        g.LitParts(marks, false, 12, parts, markers);
        Assert.DoesNotContain(true, parts);
        Assert.DoesNotContain(true, markers);
        g.LitParts(marks, true, 10, parts, markers);
        Assert.DoesNotContain(true, parts);
        Assert.DoesNotContain(true, markers);
    }

    [Theory]
    [InlineData("Index Controller OpenXR", "valve-index")]
    [InlineData("Oculus Touch Controller OpenXR", "oculus-touch-v3")]
    [InlineData("Meta Quest Touch Plus Controller OpenXR", "meta-quest-touch-plus")]
    [InlineData("Meta Quest Pro Touch Controller OpenXR", "meta-quest-touch-pro")]
    [InlineData("HTC Vive Controller OpenXR", "htc-vive")]
    [InlineData("HP Reverb G2 Controller OpenXR", "hp-mixed-reality")]
    [InlineData("Windows MR Controller OpenXR", "generic-trigger-squeeze-thumbstick")]
    [InlineData("KHR Simple Controller OpenXR", "generic-trigger-squeeze-thumbstick")]
    [InlineData(null, "generic-trigger-squeeze-thumbstick")]
    [InlineData("", "generic-trigger-squeeze-thumbstick")]
    [InlineData("OpenVR Controller(Knuckles Left)", "valve-index")]
    [InlineData("vive_cosmos", "generic-trigger-squeeze-thumbstick")]
    [InlineData("VIVE Focus 3", "generic-trigger-squeeze-thumbstick")]
    [InlineData("Windows MR", "generic-trigger-squeeze-thumbstick")]
    [InlineData("quest touch pro", "meta-quest-touch-pro")]
    [InlineData("Steam Frame Controller OpenXR", "generic-trigger-squeeze-thumbstick")]
    [InlineData("frame_controller", "generic-trigger-squeeze-thumbstick")]
    public void Profiles_ForDeviceName(string name, string id)
    {
        Assert.Equal(id, ControllerProfiles.For(name).Id);
    }

    [Theory]
    [InlineData("Steam Frame Controller OpenXR", true)]
    [InlineData("frame_controller", true)]
    [InlineData("Index Controller OpenXR", false)]
    [InlineData("Oculus Touch Controller OpenXR", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSteamFrame_ByDeviceName(string name, bool frame)
    {
        Assert.Equal(frame, ControllerProfiles.IsSteamFrame(name));
    }

    [Theory]
    [InlineData("Oculus Touch Controller OpenXR", true)]
    [InlineData("Meta Quest Touch Plus Controller OpenXR", true)]
    [InlineData("Meta Quest Pro Touch Controller OpenXR", true)]
    [InlineData("HP Reverb G2 Controller OpenXR", true)]
    [InlineData("vive_cosmos", true)]
    [InlineData("VIVE Focus 3", true)]
    [InlineData("Index Controller OpenXR", false)]
    [InlineData("Steam Frame Controller OpenXR", false)]
    [InlineData("frame_controller", false)]
    [InlineData("HTC Vive Controller OpenXR", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void LeftXY_ByDeviceName(string name, bool xy)
    {
        Assert.Equal(xy, ControllerProfiles.LeftXY(name));
    }

    [Fact]
    public void Profiles_KeysAndShippedTable()
    {
        Assert.Equal(
            "valve-index/left.glb",
            ControllerProfiles.For("Index Controller OpenXR").Key(true)
        );
        Assert.Equal(
            "valve-index/right.glb",
            ControllerProfiles.For("Index Controller OpenXR").Key(false)
        );
        Assert.Equal("htc-vive/none.glb", ControllerProfiles.For("HTC Vive").Key(true));
        Assert.Equal("htc-vive/none.glb", ControllerProfiles.For("HTC Vive").Key(false));
        Assert.Equal("generic-trigger-squeeze-thumbstick", ControllerProfiles.Generic.Id);
        Assert.Equal(7, ControllerProfiles.Shipped.Length);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in ControllerProfiles.Shipped)
            Assert.True(ids.Add(p.Id));
        Assert.Contains(ControllerProfiles.Generic.Id, ids);
    }

    [Fact]
    public void Fade_InOverItsTime()
    {
        var f = new ControllerGhostFade();
        for (int i = 0; i < 7; i++)
            f.Update(true, 0.01f);
        Assert.InRange(f.Alpha, 0.4f, 0.5f);
        for (int i = 0; i < 9; i++)
            f.Update(true, 0.01f);
        Assert.Equal(1f, f.Alpha);
    }

    [Fact]
    public void Fade_LingersThenFadesOut()
    {
        var f = new ControllerGhostFade();
        Assert.Equal(1f, f.Update(true, 1f));
        for (int i = 0; i < 49; i++)
            f.Update(false, 0.01f);
        Assert.Equal(1f, f.Alpha);
        for (int i = 0; i < 16; i++)
            f.Update(false, 0.01f);
        Assert.InRange(f.Alpha, 0.4f, 0.6f);
        for (int i = 0; i < 20; i++)
            f.Update(false, 0.01f);
        Assert.Equal(0f, f.Alpha);
    }

    [Fact]
    public void Fade_RehintDuringLingerHolds()
    {
        var f = new ControllerGhostFade();
        f.Update(true, 1f);
        for (int i = 0; i < 30; i++)
            f.Update(false, 0.01f);
        f.Update(true, 0.01f);
        for (int i = 0; i < 40; i++)
            f.Update(false, 0.01f);
        Assert.Equal(1f, f.Alpha);
        f.Reset();
        Assert.Equal(0f, f.Alpha);
        Assert.Equal(0f, f.Update(false, 0.01f));
    }

    [Fact]
    public void Marks_CountThisFrameAndTheNext()
    {
        var m = new ControllerHintMarks();
        Assert.False(m.Shown(true, 0));
        Assert.False(m.Lit(true, VRControl.Trigger, 0));
        m.Mark(true, VRControl.Trigger, 100);
        Assert.True(m.Shown(true, 100));
        Assert.True(m.Lit(true, VRControl.Trigger, 100));
        Assert.True(m.Shown(true, 101));
        Assert.True(m.Lit(true, VRControl.Trigger, 101));
        Assert.False(m.Shown(true, 102));
        Assert.False(m.Lit(true, VRControl.Trigger, 102));
        Assert.False(m.Lit(true, VRControl.Grip, 100));
    }

    [Fact]
    public void Marks_ShowAloneLightsNothing_HandsAreIndependent()
    {
        var m = new ControllerHintMarks();
        m.Show(false, 5);
        Assert.True(m.Shown(false, 5));
        Assert.False(m.Shown(true, 5));
        for (int c = 0; c < 8; c++)
            Assert.False(m.Lit(false, (VRControl)c, 5));
        m.Mark(true, VRControl.Menu, 5);
        Assert.True(m.Lit(true, VRControl.Menu, 5));
        Assert.False(m.Lit(false, VRControl.Menu, 5));
        Assert.False(m.Shown(true, int.MaxValue));
    }

    [Fact]
    public void LabelSpot_ModelSpotWinsElseTheTable()
    {
        var g = IndexLike();
        Assert.Equal(
            ControllerLabels.Spot(VRControl.Trigger, true),
            ControllerLabels.Spot(VRControl.Trigger, true, null)
        );
        Assert.True(g.TrySpot(VRControl.Trigger, out var trigger));
        Assert.Equal(trigger, ControllerLabels.Spot(VRControl.Trigger, false, g));
        var noMenu = Ghost(new N("xr_standard_trigger_pressed_value", Mesh: true));
        Assert.Equal(
            ControllerLabels.Spot(VRControl.Menu, false),
            ControllerLabels.Spot(VRControl.Menu, false, noMenu)
        );
    }

    [Theory]
    [InlineData(GuideButton.Grip, true, VRControl.Grip)]
    [InlineData(GuideButton.Trigger, true, VRControl.Trigger)]
    [InlineData(GuideButton.Lower, true, VRControl.Primary)]
    [InlineData(GuideButton.Upper, true, VRControl.Secondary)]
    [InlineData(GuideButton.Stick, true, VRControl.StickClick)]
    [InlineData(GuideButton.StickClick, true, VRControl.StickClick)]
    [InlineData(GuideButton.Menu, true, VRControl.Menu)]
    [InlineData(GuideButton.None, false, VRControl.Trigger)]
    public void ControlFor_MapsGuideButtons(GuideButton b, bool has, VRControl expected)
    {
        Assert.Equal(has, ControllerGhostModel.ControlFor(b, out var c));
        if (has)
            Assert.Equal(expected, c);
    }
}
