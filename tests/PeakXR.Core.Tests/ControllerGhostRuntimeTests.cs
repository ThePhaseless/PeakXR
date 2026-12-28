using System.Linq;

namespace PeakXR.Core.Tests;

/// <summary>The runtime's own controller models as a <see cref="ControllerGhostModel"/>, on made-up files that carry the
/// node names SteamVR gives. File axes are glTF's, so Unity's Z is the file's -Z.</summary>
public class ControllerGhostRuntimeTests
{
    static readonly string[] FrameLeft =
    {
        "body",
        "bumper",
        "button_grip",
        "button_system",
        "button_view",
        "dpad",
        "status",
        "thumbstick",
        "trigger",
    };

    static readonly string[] FrameRight =
    {
        "body",
        "bumper",
        "button_a",
        "button_b",
        "button_grip",
        "button_menu",
        "button_system",
        "button_x",
        "button_y",
        "status",
        "thumbstick",
        "trigger",
    };

    static readonly string[] Index =
    {
        "body",
        "button_a",
        "button_b",
        "led",
        "squeeze",
        "status",
        "sys_button",
        "thumbstick",
        "trackpad",
        "trackpad_scroll_cut",
        "trackpad_scroll_wheel",
        "trackpad_touch",
        "trigger",
    };

    static readonly string[] TouchLeft =
    {
        "body",
        "enter_button",
        "grip",
        "joystick",
        "status",
        "trigger",
        "x_button",
        "y_button",
    };

    static readonly string[] TouchRight =
    {
        "a_button",
        "b_button",
        "body",
        "grip",
        "joystick",
        "status",
        "sys_button",
        "trigger",
    };

    static readonly string[] Wand =
    {
        "body",
        "button",
        "led",
        "lgrip",
        "rgrip",
        "status",
        "sys_button",
        "trackpad",
        "trackpad_touch",
        "trigger",
    };

    static readonly Vector3 PadCentre = new(0f, 0.02f, -0.03f);

    /// <summary>Turned and moved every way, so an axis mix-up shows.</summary>
    static readonly Matrix4x4 Tilted =
        Matrix4x4.CreateRotationY(MathF.PI / 2f)
        * Matrix4x4.CreateRotationX(0.4f)
        * Matrix4x4.CreateTranslation(0.01f, -0.02f, 0.03f);

    /// <summary>Where the i-th node of <see cref="Flat"/> has its mesh.</summary>
    static Vector3 At(int i) => new(0.01f * i, 0.01f, -0.02f);

    static GlbBuilder.Node[] Flat(string[] names) =>
        names.Select((n, i) => new GlbBuilder.Node(n, new GlbBuilder.Mesh(At(i)))).ToArray();

    static ControllerGhostModel Read(
        GlbBuilder.Node[] nodes,
        string[] moving,
        Matrix4x4 toGrip,
        ControllerGhostModel standIn,
        out RuntimeNodes runtime
    ) =>
        ControllerGhostModel.FromRuntime(
            Glb.Read(GlbBuilder.Runtime(nodes)),
            moving,
            toGrip,
            standIn,
            out runtime
        );

    /// <summary>A model whose every node moves, already in the grip's axes.</summary>
    static ControllerGhostModel Read(
        GlbBuilder.Node[] nodes,
        ControllerGhostModel standIn = null
    ) => Read(nodes, nodes.Select(n => n.Name).ToArray(), Matrix4x4.Identity, standIn, out _);

    static Vector3 Flip(Vector3 v) => new(v.X, v.Y, -v.Z);

    static void Near(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-5f, $"{expected} but {actual}");

    static string NodeFor(ControllerGhostModel g, VRControl c) =>
        g.PartFor(c) < 0 ? null : g.Parts[g.PartFor(c)].Node;

    static string[] Lit(ControllerGhostModel g, VRControl c)
    {
        var marks = new ControllerHintMarks();
        marks.Mark(true, c, 1);
        var parts = new bool[g.Parts.Length];
        g.LitParts(marks, true, 1, parts, new bool[8]);
        return g.Parts.Where((_, i) => parts[i]).Select(p => p.Node).OrderBy(n => n).ToArray();
    }

    /// <summary>A Steam Frame's left hand as the stand-in knows it: the four arms 1 cm round <see cref="PadCentre"/>.</summary>
    static ControllerGhostModel ArmsStandIn()
    {
        static ControllerGhostPart Part(GhostControl c, float x, float z) =>
            new()
            {
                Control = c,
                Centre = Flip(PadCentre + new Vector3(x, 0f, z)),
                Positions = Array.Empty<Vector3>(),
            };
        return new ControllerGhostModel
        {
            Parts = new[]
            {
                Part(GhostControl.North, 0f, -0.01f),
                Part(GhostControl.Primary, 0f, 0.01f),
                Part(GhostControl.West, -0.01f, 0f),
                Part(GhostControl.East, 0.01f, 0f),
            },
        };
    }

    /// <summary>A shipped-style model that knows every control's place, with a thumbrest and a pad.</summary>
    static ControllerGhostModel FullStandIn()
    {
        var names = new[]
        {
            "body",
            "xr_standard_trigger_pressed_value",
            "xr_standard_squeeze_pressed_value",
            "a_button_pressed_value",
            "b_button_pressed_value",
            "xr_standard_thumbstick_pressed_value",
            "menu_pressed_value",
            "thumbrest_pressed_value",
            "xr_standard_touchpad_axes_touched_value",
            "xr_standard_touchpad_xaxis_touched_min",
            "xr_standard_touchpad_xaxis_touched_max",
            "xr_standard_touchpad_yaxis_touched_min",
            "xr_standard_touchpad_yaxis_touched_max",
        };
        return ControllerGhostModel.Build(
            Glb.Read(
                GlbBuilder.Runtime(
                    names
                        .Select(
                            (n, i) =>
                                new GlbBuilder.Node(n, new GlbBuilder.Mesh(new Vector3()))
                                {
                                    Transform = $"\"translation\": [0, 0.0{i:00}, 0]",
                                }
                        )
                        .ToArray()
                )
            )
        );
    }

    public static TheoryData<string[], string[]> Controllers() =>
        // In VRControl's order: what lights, null for a dot.
        new()
        {
            {
                FrameRight,
                new[]
                {
                    "Trigger=trigger",
                    "Grip=button_grip",
                    "Primary=button_a",
                    "Secondary=button_b",
                    "StickClick=thumbstick",
                    "StickUp=thumbstick",
                    "StickDown=thumbstick",
                    "Menu=button_menu",
                }
            },
            {
                FrameLeft,
                new[]
                {
                    "Trigger=trigger",
                    "Grip=button_grip",
                    "Primary=",
                    "Secondary=",
                    "StickClick=thumbstick",
                    "Menu=button_view",
                }
            },
            {
                Index,
                new[]
                {
                    "Trigger=trigger",
                    "Grip=squeeze",
                    "Primary=button_a",
                    "Secondary=button_b",
                    "StickClick=thumbstick",
                    "Menu=trackpad",
                }
            },
            {
                TouchLeft,
                new[]
                {
                    "Trigger=trigger",
                    "Grip=grip",
                    "Primary=x_button",
                    "Secondary=y_button",
                    "StickUp=joystick",
                    "Menu=enter_button",
                }
            },
            {
                TouchRight,
                new[]
                {
                    "Trigger=trigger",
                    "Grip=grip",
                    "Primary=a_button",
                    "Secondary=b_button",
                    "StickUp=joystick",
                    "Menu=",
                }
            },
            {
                Wand,
                new[]
                {
                    "Trigger=trigger",
                    "Grip=lgrip",
                    "Primary=trackpad",
                    "Secondary=trackpad",
                    "StickDown=trackpad",
                    "Menu=button",
                }
            },
        };

    [Theory]
    [MemberData(nameof(Controllers))]
    public void Controls_LandOnTheirParts(string[] names, string[] expected)
    {
        var g = Read(Flat(names));
        Assert.Equal(names, g.Parts.Select(p => p.Node));
        Assert.Equal(Enumerable.Range(0, names.Length), g.Parts.Select(p => p.Moved));
        Assert.Equal(
            expected,
            expected.Select(e =>
            {
                var c = Enum.Parse<VRControl>(e.Split('=')[0]);
                return c + "=" + NodeFor(g, c);
            })
        );
    }

    [Fact]
    public void Controls_FaceButtonsAreNamedByTheirPlace()
    {
        static GhostControl Of(string[] names, string node) =>
            Read(Flat(names)).Parts.Single(p => p.Node == node).Control;

        Assert.Equal(GhostControl.East, Of(FrameRight, "button_b"));
        Assert.Equal(GhostControl.West, Of(FrameRight, "button_x"));
        Assert.Equal(GhostControl.North, Of(FrameRight, "button_y"));
        Assert.Equal(GhostControl.Secondary, Of(Index, "button_b"));
        Assert.Equal(GhostControl.Pad, Of(Index, "trackpad"));
        Assert.Equal(GhostControl.Body, Of(Index, "trackpad_touch"));
        Assert.Equal(GhostControl.Body, Of(Index, "sys_button"));
        Assert.Equal(GhostControl.Primary, Of(TouchLeft, "x_button"));
        Assert.Equal(GhostControl.Secondary, Of(TouchLeft, "y_button"));
        Assert.Equal(GhostControl.Body, Of(new[] { "button", "trigger" }, "button"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Frame_HasABumperOnBothHands(bool left)
    {
        var names = left ? FrameLeft : FrameRight;
        var g = Read(Flat(names));
        Assert.Contains(g.Parts, p => p.Control == GhostControl.Bumper && p.Node == "bumper");
        Assert.True(g.TrySpot(GhostControl.Bumper, out var spot));
        Near(Flip(At(1)), spot);
    }

    [Fact]
    public void Spots_AreThePartsCentres_TheStickFlicksRoundIt()
    {
        // A stand-in with everything somewhere else: its places must not reach a control the model has.
        var elsewhere = Read(Flat(FrameRight), FrameRight, Tilted, null, out _);
        var g = Read(Flat(FrameRight), elsewhere);
        Assert.True(g.TrySpot(VRControl.Primary, out var a));
        Near(Flip(At(2)), a);
        g.TrySpot(VRControl.StickClick, out var stick);
        g.TrySpot(VRControl.StickUp, out var up);
        g.TrySpot(VRControl.StickDown, out var down);
        Near(stick - new Vector3(0f, ControllerGhostModel.StickFlick, 0f), up);
        Near(stick + new Vector3(0f, ControllerGhostModel.StickFlick, 0f), down);
        Assert.False(Read(Flat(FrameLeft)).TrySpot(VRControl.Primary, out _));
    }

    [Fact]
    public void Spots_OfMissingControls_ComeFromTheStandIn()
    {
        var standIn = FullStandIn();
        var g = Read(Flat(new[] { "trigger", "flap" }), standIn);
        Assert.Equal(GhostControl.Body, g.Parts[1].Control);
        Assert.Equal(1, g.Parts[1].Moved);
        g.TrySpot(VRControl.Trigger, out var trigger);
        Near(Flip(At(0)), trigger);
        foreach (var c in Enum.GetValues<VRControl>().Where(c => c != VRControl.Trigger))
        {
            Assert.Equal(-1, g.PartFor(c));
            Assert.True(standIn.TrySpot(c, out var theirs));
            Assert.True(g.TrySpot(c, out var ours));
            Assert.Equal(theirs, ours);
        }
        foreach (var c in new[] { GhostControl.Thumbrest, GhostControl.Stylus })
        {
            Assert.True(standIn.TrySpot(c, out var theirs));
            Assert.True(g.TrySpot(c, out var ours));
            Assert.Equal(theirs, ours);
        }
        var finger = new GhostInput { Axes = new Vector2(0.5f, -1f) };
        Assert.Equal(
            standIn.FingerAt(GhostControl.Pad, finger, true),
            g.FingerAt(GhostControl.Pad, finger, true)
        );
    }

    [Fact]
    public void Twins_LightTogether()
    {
        var wand = Read(Flat(Wand));
        Assert.Equal(new[] { "lgrip", "rgrip" }, Lit(wand, VRControl.Grip));
        wand.TrySpot(VRControl.Grip, out var grip);
        Near(Flip((At(3) + At(4)) / 2f), grip);
        Assert.Equal(
            new[] { "button_b", "button_x", "button_y" },
            Lit(Read(Flat(FrameRight)), VRControl.Secondary)
        );
        Assert.Equal(new[] { "button_a" }, Lit(Read(Flat(FrameRight)), VRControl.Primary));
        Assert.Equal(new[] { "button_b" }, Lit(Read(Flat(Index)), VRControl.Secondary));
    }

    static GlbBuilder.Node[] WithPad() =>
        new[]
        {
            new GlbBuilder.Node("trigger", new GlbBuilder.Mesh(At(0))),
            new GlbBuilder.Node(
                "dpad",
                new GlbBuilder.Mesh(
                    PadCentre + new Vector3(0f, 0f, -0.008f),
                    PadCentre + new Vector3(0f, 0f, 0.008f),
                    PadCentre + new Vector3(-0.008f, 0f, 0f),
                    PadCentre + new Vector3(0.008f, 0f, 0f)
                )
            ),
        };

    [Fact]
    public void DPad_IsCutWhereTheStandInHasItsArms()
    {
        var g = Read(WithPad(), ArmsStandIn());
        Assert.Equal(
            new[] { "trigger", "dpad_up", "dpad_down", "dpad_left", "dpad_right" },
            g.Parts.Select(p => p.Node)
        );
        Assert.All(g.Parts.Skip(1), p => Assert.Equal(1, p.Moved));
        Assert.Equal("dpad_down", NodeFor(g, VRControl.Primary));
        Assert.Equal("dpad_up", NodeFor(g, VRControl.Secondary));
        Assert.Equal(new[] { "dpad_up" }, Lit(g, VRControl.Secondary));
        g.TrySpot(VRControl.Secondary, out var up);
        Near(Flip(PadCentre + new Vector3(0f, 0f, -0.008f)), up);
        var left = g.Parts.Single(p => p.Control == GhostControl.West);
        Assert.Equal(new[] { 0, 2, 1 }, left.Triangles);
        Assert.Equal(new[] { new Vector2(2, 0), new(2, 1), new(2, 2) }, left.UVs);
        Assert.Equal(-Vector3.UnitZ, left.Normals[0]);
    }

    [Fact]
    public void DPad_StaysWholeWithoutArmsToCutAt()
    {
        var g = Read(WithPad(), FullStandIn());
        Assert.Equal(new[] { "trigger", "dpad" }, g.Parts.Select(p => p.Node));
        Assert.Equal(GhostControl.Body, g.Parts[1].Control);
        Assert.Equal(-1, g.PartFor(VRControl.Primary));
        Assert.True(g.TrySpot(VRControl.Primary, out _));
    }

    [Fact]
    public void Materials_SplitANode_AndMeshesGoToTheNearestMovingNode()
    {
        var nodes = new[]
        {
            new GlbBuilder.Node("shell", new GlbBuilder.Mesh(At(0)) { Material = 1 }),
            new GlbBuilder.Node(
                "trigger",
                new GlbBuilder.Mesh(At(1)) { Material = 1 },
                new GlbBuilder.Mesh(At(2))
            )
            {
                Parent = 0,
            },
            new GlbBuilder.Node("trigger_print", new GlbBuilder.Mesh(At(3))) { Parent = 1 },
        };
        var g = Read(nodes, new[] { "trigger" }, Matrix4x4.Identity, null, out _);
        Assert.Equal(
            new[] { ("body", 1, -1), ("trigger", 0, 0), ("trigger", 1, 0) },
            g.Parts.Select(p => (p.Node, p.Material, p.Moved))
        );
        Assert.Equal(6, g.Parts[1].Positions.Length);
        Assert.Equal(6, g.Parts[1].UVs.Length);
        Assert.Equal(new Vector2(0f, 2f), g.Parts[0].UVs[2]);
        Assert.Equal(new[] { "trigger", "trigger" }, Lit(g, VRControl.Trigger));
    }

    [Fact]
    public void MissingNormals_StayZero()
    {
        var g = Read(
            new[]
            {
                new GlbBuilder.Node("trigger", new GlbBuilder.Mesh(At(0)) { Normals = false }),
                new GlbBuilder.Node("grip", new GlbBuilder.Mesh(At(1))),
            }
        );
        Assert.All(g.Parts[0].Normals, n => Assert.Equal(Vector3.Zero, n));
        Assert.All(g.Parts[1].Normals, n => Assert.Equal(-Vector3.UnitZ, n));
    }

    [Fact]
    public void NoControl_IsRefused()
    {
        // A bare hand in SteamVR owns a plain one-node shape.
        var e = Assert.Throws<FormatException>(() => Read(Flat(new[] { "shuttlecock" })));
        Assert.Equal(ControllerGhostModel.NoControl, e.Message);
        // A control's node that draws nothing is no control to show.
        Assert.Throws<FormatException>(() =>
            Read(
                new[]
                {
                    new GlbBuilder.Node("body", new GlbBuilder.Mesh(At(0))),
                    new GlbBuilder.Node("trigger"),
                }
            )
        );
    }

    [Fact]
    public void BadModels_Throw()
    {
        var nodes = Flat(new[] { "trigger" });
        static void Bad(GlbBuilder.Node[] n, string[] moving, Matrix4x4 toGrip) =>
            Assert.Throws<FormatException>(() => Read(n, moving, toGrip, null, out _));

        Bad(nodes, new[] { "trigger", "gone" }, Matrix4x4.Identity);
        Bad(nodes, new[] { "trigger" }, Matrix4x4.CreateTranslation(0f, 0f, 0.4f));
        Bad(nodes, new[] { "trigger" }, Matrix4x4.CreateTranslation(0f, 0f, float.NaN));
        Bad(nodes, new[] { "trigger" }, default);
        var flat = new[]
        {
            new GlbBuilder.Node("root") { Transform = "\"scale\": [1, 1, 0]" },
            nodes[0] with
            {
                Parent = 0,
            },
        };
        Bad(flat, new[] { "trigger" }, Matrix4x4.Identity);
    }

    /// <summary>Every corner of the part of moving node <paramref name="i"/>, moved, is where the runtime's transforms put
    /// it.</summary>
    static void Stands(
        ControllerGhostModel g,
        RuntimeNodes runtime,
        int i,
        Vector3 centre,
        Matrix4x4 world
    )
    {
        runtime.Move(i, out var pos, out var rot);
        var part = g.Parts.Single(p => p.Moved == i);
        var corners = new Vector3[]
        {
            centre + new Vector3(-0.002f, -0.002f, 0f),
            centre + new Vector3(0.002f, -0.002f, 0f),
            centre + new Vector3(0f, 0.002f, 0f),
        };
        for (int v = 0; v < corners.Length; v++)
            Near(
                Flip(Vector3.Transform(corners[v], world * Tilted)),
                UnityQuat.Rotate(rot, part.Positions[v]) + pos
            );
    }

    [Fact]
    public void Move_FollowsTheRuntimesPoses()
    {
        var nodes = new[]
        {
            new GlbBuilder.Node("body", new GlbBuilder.Mesh(At(0))),
            new GlbBuilder.Node("thumbstick", new GlbBuilder.Mesh(At(1)))
            {
                Transform = "\"translation\": [0, 0.01, 0.02], \"scale\": [3, 3, 3]",
            },
            new GlbBuilder.Node("cap", new GlbBuilder.Mesh(At(2)))
            {
                Parent = 1,
                Transform = "\"translation\": [0.005, 0, 0]",
            },
        };
        var g = Read(nodes, new[] { "cap", "thumbstick" }, Tilted, null, out var runtime);
        // The pose replaces the whole transform, so the file's scale on a moving node counts for nothing.
        var stick = Matrix4x4.CreateTranslation(0f, 0.01f, 0.02f);
        var cap = Matrix4x4.CreateTranslation(0.005f, 0f, 0f);
        for (int i = 0; i < 2; i++)
        {
            runtime.Move(i, out var pos, out var rot);
            Near(Vector3.Zero, pos);
            Assert.True(MathF.Abs(rot.W) > 0.99999f);
        }
        Stands(g, runtime, 1, At(1), stick);
        Stands(g, runtime, 0, At(2), cap * stick);

        // The stick tilts and its cap goes with it.
        var turn = Quaternion.CreateFromYawPitchRoll(0.1f, 0.3f, -0.2f);
        runtime.Set(1, new Vector3(0f, 0.009f, 0.02f), turn);
        stick =
            Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(0f, 0.009f, 0.02f);
        Stands(g, runtime, 1, At(1), stick);
        Stands(g, runtime, 0, At(2), cap * stick);

        // The cap moves on its own too.
        runtime.Set(0, new Vector3(0.005f, -0.003f, 0f), Quaternion.Identity);
        Stands(g, runtime, 0, At(2), Matrix4x4.CreateTranslation(0.005f, -0.003f, 0f) * stick);
    }

    [Fact]
    public void Move_APressSlidesInGripAxes()
    {
        // The file's +X is the grip's OpenXR -Z here, which is Unity's forward.
        var toGrip = Matrix4x4.CreateRotationY(MathF.PI / 2f);
        Read(Flat(new[] { "button_a" }), new[] { "button_a" }, toGrip, null, out var runtime);
        runtime.Set(0, new Vector3(0.002f, 0f, 0f), Quaternion.Identity);
        runtime.Move(0, out var pos, out var rot);
        Near(new Vector3(0f, 0f, 0.002f), pos);
        Assert.True(MathF.Abs(rot.W) > 0.99999f);
    }
}
