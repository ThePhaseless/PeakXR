using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PeakXR.Core.Tests;

public class RigDriveTests
{
    static Dictionary<string, object> Obj(string json) =>
        (Dictionary<string, object>)MiniJson.Parse(json);

    static Dictionary<string, object> Args(string step) =>
        (Dictionary<string, object>)Obj(step)["args"];

    static readonly string[] HandSteps =
    {
        RigDrive.Trigger(0f, false, 0.5f),
        RigDrive.Grip(0f, true, 0.5f),
        RigDrive.Stick(0f, false, 0.1f, 0.2f, click: true),
        RigDrive.Press(0f, true, "a"),
        RigDrive.Release(0f, false, "b"),
        RigDrive.Touch(0f, true, "thumbstick", true),
        RigDrive.Pose(0f, false, 0.3f, 1.45f, -0.3f, 90f, false),
        RigDrive.Pose(0f, true, 0.3f, 1.45f, -0.3f, 0f, true),
    };

    /// <summary>What SteamVR-MCP takes per controller and hand (its Button::check); it refuses a whole line for one
    /// button the controller lacks, or for a grip force on a Steam Frame (#370).</summary>
    static string[] Buttons(bool left, bool frame) =>
        !frame ? ["a", "b", "system", "trigger", "thumbstick", "trackpad"]
        : left
            ?
            [
                "system",
                "trigger",
                "grip",
                "thumbstick",
                "bumper",
                "view",
                "dpad_up",
                "dpad_down",
                "dpad_left",
                "dpad_right",
            ]
        : ["system", "trigger", "grip", "thumbstick", "bumper", "a", "b", "x", "y", "menu"];

    [Theory]
    [InlineData(RigInput.Primary, false, false, "a")]
    [InlineData(RigInput.Primary, true, false, "a")]
    [InlineData(RigInput.Secondary, true, false, "b")]
    [InlineData(RigInput.Menu, false, false, "trackpad")]
    [InlineData(RigInput.Primary, false, true, "a")]
    [InlineData(RigInput.Primary, true, true, "dpad_down")]
    [InlineData(RigInput.Secondary, false, true, "b")]
    [InlineData(RigInput.Secondary, true, true, "dpad_up")]
    [InlineData(RigInput.Menu, false, true, "menu")]
    [InlineData(RigInput.Menu, true, true, "view")]
    public void Button_IsTheOneTheControllerHasForTheAction(
        RigInput input,
        bool left,
        bool frame,
        string button
    )
    {
        Assert.Equal(button, RigDrive.Button(input, left, frame));
        Assert.Contains(button, Buttons(left, frame));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReleaseAll_LetsGoOfEveryActionsButton_AndNamesNoneTheControllerLacks(bool frame)
    {
        var released = new HashSet<(string, string)>();
        foreach (var step in RigDrive.ReleaseAll(0f, frame))
        {
            var args = Args(step);
            string hand = (string)args["hand"];
            if (args.TryGetValue("button", out var button))
            {
                Assert.Contains((string)button, Buttons(hand == "left", frame));
                released.Add((hand, (string)button));
            }
            Assert.False(frame && args.ContainsKey("force"), step);
        }
        foreach (bool left in new[] { true, false })
        foreach (var input in Enum.GetValues<RigInput>())
            Assert.Contains(
                (left ? "left" : "right", RigDrive.Button(input, left, frame)),
                released
            );
    }

    /// <summary>vr.505 presses every one of them, not only those an action has.</summary>
    [Fact]
    public void ReleaseAll_ReleasesEveryButtonOfASteamFrame()
    {
        var released = RigDrive
            .ReleaseAll(0f, frame: true)
            .Select(Obj)
            .Where(o => (string)o["action"] == "release_button")
            .Select(o => (Dictionary<string, object>)o["args"])
            .Select(a => ((string)a["hand"], (string)a["button"]))
            .ToHashSet();
        // Trigger, grip and thumbstick have steps of their own.
        foreach (bool left in new[] { true, false })
        foreach (var button in Buttons(left, frame: true))
            if (button is not ("trigger" or "grip" or "thumbstick"))
                Assert.Contains((left ? "left" : "right", button), released);
    }

    [Fact]
    public void Grip_HasNoForceOnASteamFrame() =>
        Assert.Equal(
            """{"at_s":0,"action":"set_grip","args":{"hand":"right","value":0.81}}""",
            RigDrive.Grip(0f, false, 0.81f, frame: true)
        );

    [Fact]
    public void Trigger_IsTheExactStep() =>
        Assert.Equal(
            """{"at_s":0.1,"action":"set_trigger","args":{"hand":"right","value":0.37}}""",
            RigDrive.Trigger(0.1f, false, 0.37f)
        );

    [Fact]
    public void MoveHead_IsTheExactStep() =>
        Assert.Equal(
            """{"at_s":0.05,"action":"move_head","args":{"yaw":-12.5,"pitch":20}}""",
            RigDrive.MoveHead(0.05f, -12.5f, 20f)
        );

    [Fact]
    public void LiftHead_IsTheExactStep() =>
        Assert.Equal(
            """{"at_s":0,"action":"move_head","args":{"offset":[0,-0.1,0],"frame":"playspace"}}""",
            RigDrive.LiftHead(0f, -0.1f)
        );

    [Fact]
    public void EyeGaze_IsTheExactStep() =>
        Assert.Equal(
            """{"at_s":0.1,"action":"set_eye_gaze","args":{"yaw":-20,"pitch":10,"tracked":true}}""",
            RigDrive.EyeGaze(0.1f, -20f, 10f)
        );

    [Fact]
    public void Line_JoinsTheStepsIntoOneArray()
    {
        Assert.Equal("rig-drive 3 [a,b]", RigDrive.Line(3, new[] { "a", "b" }));
        var line = RigDrive.Line(7, RigDrive.ReleaseAll(0f));
        Assert.StartsWith(RigDrive.Marker + " 7 ", line, StringComparison.Ordinal);
        var steps = Assert.IsType<List<object>>(
            MiniJson.Parse(line.Substring("rig-drive 7 ".Length))
        );
        Assert.Equal(16, steps.Count);
    }

    [Theory]
    [InlineData(false, 16)]
    [InlineData(true, 22)]
    public void ReleaseAll_ReleasesEveryInputOnBothHands(bool frame, int count)
    {
        var steps = RigDrive.ReleaseAll(0f, frame);
        Assert.Equal(count, steps.Length);
        foreach (var hand in new[] { "left", "right" })
        {
            Assert.Contains(
                steps,
                s =>
                    (string)Obj(s)["action"] == "release_button"
                    && (string)Args(s)["hand"] == hand
                    && (string)Args(s)["button"] == "system"
            );
            Assert.Contains(
                steps,
                s =>
                    (string)Obj(s)["action"] == "touch_button"
                    && (string)Args(s)["hand"] == hand
                    && (string)Args(s)["button"] == "trigger"
                    && !(bool)Args(s)["touched"]
            );
        }
        Assert.Equal("left", Args(steps[0])["hand"]);
        Assert.Equal("right", Args(steps[^1])["hand"]);
    }

    [Fact]
    public void EveryHelper_ParsesAndNamesItsHand()
    {
        foreach (var step in HandSteps)
        {
            var o = Obj(step);
            Assert.True(o.ContainsKey("at_s"), step);
            Assert.True(o.ContainsKey("action"), step);
            Assert.True(((Dictionary<string, object>)o["args"]).ContainsKey("hand"), step);
        }
        Assert.Equal("left", Args(RigDrive.Grip(0f, true, 0.5f))["hand"]);
        // Under SteamVR's Index-to-Touch remap the Touch squeeze reads the Index grip force (#213).
        Assert.Equal(0.5, Args(RigDrive.Grip(0f, true, 0.5f))["force"]);
        Assert.True((bool)Args(RigDrive.Touch(0f, true, "a", true))["touched"]);
        Assert.Equal("head", Args(HandSteps[7])["relative_to"]);
        Assert.False(Args(HandSteps[6]).ContainsKey("relative_to"));
        Assert.Equal(3, ((List<object>)Args(HandSteps[6])["position"]).Count);
    }

    [Fact]
    public void Pose_SendsPitchOnlyWhenGiven()
    {
        Assert.False(Args(HandSteps[6]).ContainsKey("pitch"));
        var args = Args(RigDrive.Pose(0f, false, 0.2f, 1.35f, -0.35f, 0f, false, -12.5f));
        Assert.Equal(-12.5, args["pitch"]);
        Assert.Equal(0.0, args["yaw"]);
    }

    [Fact]
    public void MoveHead_HasYawAndPitchButNoHand()
    {
        var args = Args(RigDrive.MoveHead(0f, 10f, -5f));
        Assert.Equal(10.0, args["yaw"]);
        Assert.Equal(-5.0, args["pitch"]);
        Assert.False(args.ContainsKey("hand"));
    }

    [Fact]
    public void Numbers_UseTheInvariantCulture()
    {
        var prior = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("pl-PL");
            var step = RigDrive.Stick(0f, true, -0.7f, 0.4f);
            Assert.Contains("-0.7", step, StringComparison.Ordinal);
            Assert.DoesNotContain("-0,7", step, StringComparison.Ordinal);
            Obj(step);
        }
        finally
        {
            CultureInfo.CurrentCulture = prior;
        }
    }
}
