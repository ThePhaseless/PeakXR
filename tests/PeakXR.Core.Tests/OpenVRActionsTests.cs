using System.Collections.Generic;
using System.Linq;

namespace PeakXR.Core.Tests;

/// <summary>
/// The SteamVR Input action manifest and default bindings PeakXR writes for the OpenVR backend (#226): every file
/// parses, every binding feeds a declared action, and each controller type's bound actions give the same
/// <see cref="ControllerLayout"/> as its OpenXR profile, so <see cref="ControllerMap"/> treats both runtimes alike.
/// </summary>
public class OpenVRActionsTests
{
    static Dictionary<string, object> Obj(object o) => Assert.IsType<Dictionary<string, object>>(o);

    static List<object> Arr(object o) => Assert.IsType<List<object>>(o);

    [Fact]
    public void Manifest_DeclaresEveryActionOnceWithItsType()
    {
        var m = Obj(MiniJson.Parse(OpenVRActions.Manifest()));
        var actions = Arr(m["actions"]).Select(Obj).ToList();
        var names = actions.Select(a => (string)a["name"]).ToList();
        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
        foreach (var a in Enum.GetValues<OpenVRAction>())
        {
            var decl = Assert.Single(actions, x => (string)x["name"] == OpenVRActions.Path(a));
            string want = OpenVRActions.Kind(a) switch
            {
                OpenVRActionKind.Boolean => "boolean",
                OpenVRActionKind.Vector1 => "vector1",
                _ => "vector2",
            };
            Assert.Equal(want, decl["type"]);
            Assert.StartsWith(
                OpenVRActions.Set + "/in/",
                OpenVRActions.Path(a),
                StringComparison.Ordinal
            );
        }
        Assert.Contains(
            actions,
            x => (string)x["name"] == OpenVRActions.Haptic && (string)x["type"] == "vibration"
        );
        var set = Obj(Assert.Single(Arr(m["action_sets"])));
        Assert.Equal(OpenVRActions.Set, set["name"]);
        Assert.Equal("leftright", set["usage"]);
        var defaults = Arr(m["default_bindings"]).Select(Obj).ToList();
        Assert.Equal(
            OpenVRActions.ControllerTypes,
            defaults.Select(d => (string)d["controller_type"]).ToArray()
        );
        foreach (var d in defaults)
            Assert.Equal(OpenVRActions.BindingFile((string)d["controller_type"]), d["binding_url"]);
    }

    // #213: -peakxr-controller-profile touch leaves SteamVR one default binding, so the Index remaps to it.
    [Fact]
    public void Manifest_OnlyType_KeepsOneDefaultBindingAndEveryAction()
    {
        var all = Obj(MiniJson.Parse(OpenVRActions.Manifest()));
        var m = Obj(MiniJson.Parse(OpenVRActions.Manifest("oculus_touch")));
        var d = Obj(Assert.Single(Arr(m["default_bindings"])));
        Assert.Equal("oculus_touch", d["controller_type"]);
        Assert.Equal("bindings_oculus_touch.json", d["binding_url"]);
        Assert.Equal(
            Arr(all["actions"]).Select(a => ((string)Obj(a)["name"], (string)Obj(a)["type"])),
            Arr(m["actions"]).Select(a => ((string)Obj(a)["name"], (string)Obj(a)["type"]))
        );
    }

    public static IEnumerable<object[]> Types() =>
        OpenVRActions.ControllerTypes.Select(t => new object[] { t });

    [Theory]
    [MemberData(nameof(Types))]
    public void Bindings_FeedOnlyDeclaredActions(string type)
    {
        var declared = Arr(Obj(MiniJson.Parse(OpenVRActions.Manifest()))["actions"])
            .Select(a => (string)Obj(a)["name"])
            .ToHashSet(StringComparer.Ordinal);
        var b = Obj(MiniJson.Parse(OpenVRActions.Bindings(type)));
        Assert.Equal(type, b["controller_type"]);
        var set = Obj(Obj(b["bindings"])[OpenVRActions.Set]);
        var sources = Arr(set["sources"]).Select(Obj).ToList();
        Assert.NotEmpty(sources);
        foreach (var s in sources)
        {
            Assert.Matches("^/user/hand/(left|right)/input/[a-z_]+$", (string)s["path"]);
            Assert.NotEmpty((string)s["mode"]);
            foreach (var input in Obj(s["inputs"]).Values)
                Assert.Contains((string)Obj(input)["output"], declared);
        }
        var haptics = Arr(set["haptics"]).Select(Obj).ToList();
        Assert.Equal(
            new[] { "/user/hand/left/output/haptic", "/user/hand/right/output/haptic" },
            haptics.Select(h => (string)h["path"]).ToArray()
        );
        Assert.All(haptics, h => Assert.Equal(OpenVRActions.Haptic, h["output"]));
    }

    // The usages of each type's OpenXR profile that decide the layout (ControllerProfileTests); the wand, WMR and
    // generic grips are buttons under SteamVR, so those lists keep GripButton only.
    static readonly Dictionary<string, string[]> OpenXR = new(StringComparer.Ordinal)
    {
        ["knuckles"] = new[]
        {
            "PrimaryButton",
            "PrimaryTouch",
            "SecondaryButton",
            "SecondaryTouch",
            "Grip",
            "Trigger",
            "TriggerButton",
            "TriggerTouch",
            "Primary2DAxis",
            "Primary2DAxisClick",
            "Primary2DAxisTouch",
            "Secondary2DAxis",
            "Secondary2DAxisForce",
            "Secondary2DAxisTouch",
        },
        ["oculus_touch"] = new[]
        {
            "Primary2DAxis",
            "Grip",
            "GripButton",
            "PrimaryButton",
            "PrimaryTouch",
            "SecondaryButton",
            "SecondaryTouch",
            "Trigger",
            "TriggerButton",
            "TriggerTouch",
            "Primary2DAxisClick",
            "Primary2DAxisTouch",
            "ThumbrestTouch",
        },
        ["vive_controller"] = new[]
        {
            "GripButton",
            "MenuButton",
            "Trigger",
            "TriggerButton",
            "Primary2DAxis",
            "Primary2DAxisTouch",
            "Primary2DAxisClick",
        },
        ["holographic_controller"] = new[]
        {
            "Primary2DAxis",
            "Secondary2DAxis",
            "GripButton",
            "MenuButton",
            "Trigger",
            "TriggerButton",
            "Primary2DAxisClick",
            "Secondary2DAxisClick",
            "Secondary2DAxisTouch",
        },
        ["generic"] = new[]
        {
            "Primary2DAxis",
            "GripButton",
            "PrimaryButton",
            "SecondaryButton",
            "Trigger",
            "TriggerButton",
            "Primary2DAxisClick",
            "Primary2DAxisTouch",
        },
    };

    [Theory]
    [MemberData(nameof(Types))]
    public void BoundActions_GiveTheOpenXRLayout(string type)
    {
        var want = ControllerLayout.From(OpenXR[type]);
        foreach (bool left in new[] { true, false })
        {
            uint bound = 0;
            foreach (var a in OpenVRActions.Bound(type, left))
                bound |= 1u << (int)a;
            var got = ControllerLayout.From(OpenVRActions.Usages(bound));
            Assert.Equal(want, got);
        }
    }

    // #466: what only the live controller model shows.
    [Theory]
    [InlineData("knuckles", OpenVRAction.GripForce, true, true)]
    [InlineData("oculus_touch", OpenVRAction.MenuTouch, true, false)]
    public void Bound_FeedsTheLiveModelsInputs(
        string type,
        OpenVRAction action,
        bool left,
        bool right
    )
    {
        Assert.Equal(left, OpenVRActions.Bound(type, true).Contains(action));
        Assert.Equal(right, OpenVRActions.Bound(type, false).Contains(action));
    }

    [Fact]
    public void Usages_NameTheBoundActions()
    {
        uint bound = (1u << (int)OpenVRAction.Trigger) | (1u << (int)OpenVRAction.Stick);
        Assert.Equal(new[] { "Trigger", "Primary2DAxis" }, OpenVRActions.Usages(bound));
        Assert.Empty(OpenVRActions.Usages(0));
    }

    [Fact]
    public void Apply_PutsEachActionInTheFieldOfItsUsage()
    {
        var s = default(ControllerSample);
        OpenVRActions.Apply(ref s, OpenVRAction.Trigger, 0.37f, 0f);
        OpenVRActions.Apply(ref s, OpenVRAction.Grip, 0.81f, 0f);
        OpenVRActions.Apply(ref s, OpenVRAction.Stick, 0.3f, -0.7f);
        OpenVRActions.Apply(ref s, OpenVRAction.Pad, -0.2f, 0.5f);
        OpenVRActions.Apply(ref s, OpenVRAction.PadForce, 0.9f, 0f);
        OpenVRActions.Apply(ref s, OpenVRAction.GripForce, 0.6f, 0f);
        OpenVRActions.Apply(ref s, OpenVRAction.MenuTouch, 1f, 0f);
        OpenVRActions.Apply(ref s, OpenVRAction.Primary, 1f, 0f);
        OpenVRActions.Apply(ref s, OpenVRAction.StickClick, 1f, 0f);
        OpenVRActions.Apply(ref s, OpenVRAction.Secondary, 0f, 0f);
        Assert.Equal(0.37f, s.Trigger);
        Assert.Equal(0.81f, s.Grip);
        Assert.Equal(new Vector2(0.3f, -0.7f), s.Stick);
        Assert.Equal(new Vector2(-0.2f, 0.5f), s.Pad);
        Assert.Equal(0.9f, s.PadForce);
        Assert.Equal(0.6f, s.GripForce);
        Assert.True(s.MenuTouch);
        Assert.False(s.Menu);
        Assert.True(s.Primary);
        Assert.True(s.StickClick);
        Assert.False(s.Secondary);

        // Every action lands somewhere: a sample with all of them on differs from the empty one field by field.
        foreach (var a in Enum.GetValues<OpenVRAction>())
        {
            var one = default(ControllerSample);
            OpenVRActions.Apply(ref one, a, 1f, 1f);
            Assert.NotEqual(default, one);
        }
    }

    // #284: VREvent_Input_BindingLoadFailed names no device (k_unTrackedDeviceIndexInvalid); on ALVR it fires twice per
    // launch for the headset's own input type, which the manifest does not bind.
    [Fact]
    public void BindingFailNote_HeadsetTypeAloneIsExpected()
    {
        var note = OpenVRActions.BindingFailNote(
            new[] { ("oculus_hmd", true), ("knuckles", false), ("knuckles", false) },
            out bool expected
        );
        Assert.True(expected);
        Assert.Contains("'oculus_hmd'", note, StringComparison.Ordinal);
        Assert.Contains("headset", note, StringComparison.Ordinal);
        Assert.DoesNotContain("knuckles", note, StringComparison.Ordinal);
    }

    [Fact]
    public void BindingFailNote_UnboundControllerTypeIsNamed()
    {
        var note = OpenVRActions.BindingFailNote(
            new[]
            {
                ("oculus_hmd", true),
                ("frame_controller", false),
                ("frame_controller", false),
            },
            out bool expected
        );
        Assert.False(expected);
        Assert.Contains("'frame_controller'", note, StringComparison.Ordinal);
        Assert.Contains("'oculus_hmd'", note, StringComparison.Ordinal);
        // Each type once.
        Assert.Equal(
            note.IndexOf("frame_controller", StringComparison.Ordinal),
            note.LastIndexOf("frame_controller", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void BindingFailNote_EveryTypeBoundPointsAtSteamVrLog()
    {
        var note = OpenVRActions.BindingFailNote(
            new[] { ("", true), ("knuckles", false), ("oculus_touch", false) },
            out bool expected
        );
        Assert.False(expected);
        Assert.Contains("knuckles", note, StringComparison.Ordinal);
        Assert.Contains("oculus_touch", note, StringComparison.Ordinal);
        Assert.Contains("vrserver", note, StringComparison.Ordinal);
    }
}
