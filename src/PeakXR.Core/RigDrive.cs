using System.Collections.Generic;
using System.Globalization;

namespace PeakXR.Core;

/// <summary>
/// Builds SteamVR-MCP <c>run_sequence</c> steps and the one-line <c>rig-drive &lt;n&gt; [...]</c> log line that
/// carries them: the game writes the drives a self-test needs, and a driver on the rig (a log follower or an agent
/// loop) runs them as written, with no agent translating prose. Hands are <c>left</c> when <c>left</c> is true,
/// else <c>right</c>; numbers use the invariant culture. <c>frame</c> is true with Steam Frame controllers in the hands,
/// else the line is for Index ones: SteamVR-MCP refuses a whole line that names a button the controller lacks (#370).
/// </summary>
public static class RigDrive
{
    /// <summary>The word a driver looks for after <c>[selftest] </c>.</summary>
    public const string Marker = "rig-drive";

    /// <summary><c>rig-drive {n} [s1,s2,...]</c>, on one line.</summary>
    public static string Line(int n, IReadOnlyList<string> steps) =>
        Marker
        + " "
        + n.ToString(CultureInfo.InvariantCulture)
        + " ["
        + string.Join(",", steps)
        + "]";

    /// <summary>One step: <c>{"at_s":atS,"action":action,"args":argsJson}</c>.</summary>
    public static string Step(float atS, string action, string argsJson) =>
        "{\"at_s\":" + Num(atS) + ",\"action\":\"" + action + "\",\"args\":" + argsJson + "}";

    /// <summary>Sets the analog trigger to <paramref name="value"/> (0-1).</summary>
    public static string Trigger(float at, bool left, float value) =>
        Step(at, "set_trigger", "{" + Hand(left) + ",\"value\":" + Num(value) + "}");

    /// <summary>Sets the grip to <paramref name="value"/> (0-1), the squeeze force with it: under SteamVR's
    /// Index-to-Touch remap the Touch squeeze reads the Index grip force, not its value (#213). A Steam Frame grip has no
    /// force.</summary>
    public static string Grip(float at, bool left, float value, bool frame = false) =>
        Step(
            at,
            "set_grip",
            "{"
                + Hand(left)
                + ",\"value\":"
                + Num(value)
                + (frame ? "" : ",\"force\":" + Num(value))
                + "}"
        );

    /// <summary>Sets the thumbstick; the MCP marks it touched when moved or clicked.</summary>
    public static string Stick(float at, bool left, float x, float y, bool click = false) =>
        Step(
            at,
            "set_thumbstick",
            "{"
                + Hand(left)
                + ",\"x\":"
                + Num(x)
                + ",\"y\":"
                + Num(y)
                + ",\"click\":"
                + Bool(click)
                + "}"
        );

    /// <summary>The button <paramref name="input"/> sits on, as <see cref="Press"/> names it. On a Steam Frame the left
    /// hand has a D-pad for its face buttons and View for the menu (SteamFrameControllerProfile); on an Index the pad is
    /// the menu, squeezed.</summary>
    public static string Button(RigInput input, bool left, bool frame) =>
        input switch
        {
            RigInput.Primary => frame && left ? "dpad_down" : "a",
            RigInput.Secondary => frame && left ? "dpad_up" : "b",
            _ => !frame ? "trackpad"
            : left ? "view"
            : "menu",
        };

    /// <summary>Holds <paramref name="button"/> down: <see cref="Button"/>'s, or <c>system</c>, <c>trigger</c> or
    /// <c>thumbstick</c>.</summary>
    public static string Press(float at, bool left, string button) =>
        Step(at, "press_button", "{" + Hand(left) + ",\"button\":\"" + button + "\"}");

    /// <summary>Lets <paramref name="button"/> go.</summary>
    public static string Release(float at, bool left, string button) =>
        Step(at, "release_button", "{" + Hand(left) + ",\"button\":\"" + button + "\"}");

    /// <summary>Sets the touch sensor of <paramref name="button"/>; the MCP refuses <c>grip</c>.</summary>
    public static string Touch(float at, bool left, string button, bool touched) =>
        Step(
            at,
            "touch_button",
            "{" + Hand(left) + ",\"button\":\"" + button + "\",\"touched\":" + Bool(touched) + "}"
        );

    /// <summary>Places the controller at (x, y, z) metres turned <paramref name="yaw"/> degrees, then
    /// <paramref name="pitch"/> degrees (positive up, sent only when not 0), in the playspace or, when
    /// <paramref name="headRelative"/>, relative to the head.</summary>
    public static string Pose(
        float at,
        bool left,
        float x,
        float y,
        float z,
        float yaw,
        bool headRelative,
        float pitch = 0f
    ) =>
        Step(
            at,
            "set_controller_pose",
            "{"
                + Hand(left)
                + ",\"position\":["
                + Num(x)
                + ","
                + Num(y)
                + ","
                + Num(z)
                + "],\"yaw\":"
                + Num(yaw)
                + (pitch != 0f ? ",\"pitch\":" + Num(pitch) : "")
                + (headRelative ? ",\"relative_to\":\"head\"" : "")
                + "}"
        );

    /// <summary>
    /// Turns the head by <paramref name="yaw"/> then <paramref name="pitch"/> degrees about its own axes, relative to
    /// where it looks now. Positive yaw turns left, positive pitch looks up. The inverse is
    /// <c>MoveHead(pitch: -p)</c> followed by <c>MoveHead(yaw: -y)</c>.
    /// </summary>
    public static string MoveHead(float at, float yaw, float pitch) =>
        Step(at, "move_head", "{\"yaw\":" + Num(yaw) + ",\"pitch\":" + Num(pitch) + "}");

    /// <summary>Moves the head by <paramref name="dy"/> metres up in the playspace (down when negative). Relative to where
    /// it is, so a caller reads the head first and writes the undo (<c>LiftHead(at, -dy)</c>).</summary>
    public static string LiftHead(float at, float dy) =>
        Step(at, "move_head", "{\"offset\":[0," + Num(dy) + ",0],\"frame\":\"playspace\"}");

    /// <summary>Points the eyes <paramref name="yaw"/> then <paramref name="pitch"/> degrees off the head's forward, with
    /// <see cref="MoveHead"/>'s signs; <paramref name="tracked"/> false loses the gaze.</summary>
    public static string EyeGaze(float at, float yaw, float pitch, bool tracked = true) =>
        Step(
            at,
            "set_eye_gaze",
            "{\"yaw\":"
                + Num(yaw)
                + ",\"pitch\":"
                + Num(pitch)
                + ",\"tracked\":"
                + Bool(tracked)
                + "}"
        );

    /// <summary>
    /// Steps that let every input go, left hand then right: trigger, grip, stick, the buttons of every
    /// <see cref="RigInput"/>, a Steam Frame's other buttons, the system button, and the trigger's touch sensor. 16 steps,
    /// 22 on a Steam Frame. A drive starts with it so nothing an earlier drive (or a killed launch) held or touched carries
    /// over.
    /// </summary>
    public static string[] ReleaseAll(float at, bool frame = false)
    {
        var steps = new List<string>();
        foreach (bool left in new[] { true, false })
        {
            steps.Add(Trigger(at, left, 0f));
            steps.Add(Grip(at, left, 0f, frame));
            steps.Add(Stick(at, left, 0f, 0f));
            steps.Add(Release(at, left, Button(RigInput.Primary, left, frame)));
            steps.Add(Release(at, left, Button(RigInput.Secondary, left, frame)));
            steps.Add(Release(at, left, Button(RigInput.Menu, left, frame)));
            if (frame)
            {
                steps.Add(Release(at, left, left ? "dpad_left" : "x"));
                steps.Add(Release(at, left, left ? "dpad_right" : "y"));
                steps.Add(Release(at, left, "bumper"));
            }
            steps.Add(Release(at, left, "system"));
            steps.Add(Touch(at, left, "trigger", false));
        }
        return steps.ToArray();
    }

    static string Hand(bool left) => left ? "\"hand\":\"left\"" : "\"hand\":\"right\"";

    static string Num(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    static string Bool(bool b) => b ? "true" : "false";
}

/// <summary>A button press by what it does, for <see cref="RigDrive.Button"/>: the face buttons the game reads as
/// <c>Primary</c> and <c>Secondary</c>, and the menu.</summary>
public enum RigInput
{
    Primary,
    Secondary,
    Menu,
}
