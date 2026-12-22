using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using PeakXR.Core;
using PeakXR.VR;
using PeakXR.XR;
using PeakXR.XRInput;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.505-controller-sampling</c>: the controllers read through the real sampler, with the scripted hands
/// (<see cref="VRInput.TestOverride"/>) off for the step, so the runtime's bindings reach a judge (#213). Every run
/// checks both controllers at rest: connected, tracked, nothing pressed, the usages the sampler needs all present, and
/// the device names (the interaction profile) logged; under a forced profile (<see cref="ForcedControllerProfile"/>)
/// on OpenXR the names must show it. With <c>-peakxr-rig-driver</c>, or chosen by its exact id, it also drives a
/// driver outside (SteamVR-MCP or an agent loop): a <c>0/16 rest</c> release first, then for each input in turn the
/// prose <c>drive k/N &lt;what&gt;</c> and a <c>rig-drive &lt;n&gt; [...]</c> line of <c>run_sequence</c> steps; it
/// waits for the sampler to read it steady, and judges its value, that everything else stays at rest, and the
/// controller pose moves as told. The trigger, grip and stick drives also judge what the live controller model reads
/// (<see cref="GhostInput"/> on <see cref="XRInputSampler.Inputs"/>, #466), which ui.02b replaces with its own input.
/// Steam Frame controllers on OpenXR then get each of their buttons pressed in turn (<see cref="DriveFrameButtons"/>, #467).
/// On OpenVR every run also fails a hand whose render model has no grip component, so it keeps the raw controller
/// pose (#227), and notes each grip offset. The start pose read gives both hands in the head frame, to compare the
/// grip across runtimes, and the menu drive goes to the hand the right controller's <see cref="ControllerLayout"/>
/// reads the menu from (the right pad on an Index, the left menu button on Touch). The Index pad squeeze is then
/// driven again with the right grip closed and must not read Menu (#86); it counts only once the menu drive's press is
/// released (the <c>armed</c> line tells the driver), and skips on a controller without a force-read pad. A refused
/// squeeze gets no cue, by decision.
/// </summary>
internal sealed partial class SelfTestRunner
{
    const string SamplingId = "vr.505-controller-sampling";

    /// <summary>A driver runs the <c>rig-drive</c> lines (SteamVR-MCP <c>follow_app_drives</c>, or an agent loop):
    /// the regular VR run passes it, so vr.505 and vr.650 read the controllers through the real sampler (#213).</summary>
    const string RigDriverFlag = "-peakxr-rig-driver";

    /// <summary>How long a driven read waits: one agent round trip plus margin; a log follower lands well under a
    /// second.</summary>
    const float DriveWait = 30f;

    /// <summary>The <c>n</c> of the last <c>rig-drive</c> line this launch wrote; a driver runs each once, in order.</summary>
    int rigDriveN;

    /// <summary>Drives run with <see cref="RigDriverFlag"/>, or when the step is named exactly (a prefix never makes a
    /// step wait for a driver that is not there).</summary>
    bool RigDriven(string id) =>
        Array.IndexOf(Environment.GetCommandLineArgs(), RigDriverFlag) >= 0
        || (filter != null && filter.Names(id));

    /// <summary>Logs the prose line, then the <c>rig-drive &lt;n&gt; [...]</c> line a driver runs.</summary>
    void EmitDrive(string stepId, string what, IReadOnlyList<string> steps)
    {
        rigDriveN++;
        Plugin.Log.LogInfo($"[selftest] {stepId}: drive {what}");
        Plugin.Log.LogInfo("[selftest] " + RigDrive.Line(rigDriveN, steps));
    }

    /// <summary>The driver holds Steam Frame controllers, which have other buttons than the Index (#370).</summary>
    static bool FrameControllers =>
        ControllerProfiles.IsSteamFrame(
            VRSession.Running == VRRuntime.OpenVR
                ? OpenVRGrip.ModelName(false)
                : XRInputSampler.ControllerName(false)
        );

    /// <summary>A drive's steps after releasing everything an earlier drive held.</summary>
    static string[] Released(params string[] drive) =>
        [.. RigDrive.ReleaseAll(0f, FrameControllers), .. drive];

    enum Drive
    {
        Trigger,
        Grip,
        Stick,
        Primary,
        Secondary,
        StickClick,
        Menu,
        GripPad,
        Start,
        Move,
        Turn,
        Release,
    }

    /// <summary>One input for the driver: what to set (the prose, and the <c>run_sequence</c> steps, which release
    /// everything first), and what the sampler must read. Poses are SteamVR playspace targets for the right controller
    /// (the start pose sets the left one at <c>-x</c>); values are distinct per hand, so swapped hands show.</summary>
    static (bool Left, Drive What, Vector3 Value, string Say, string[] Steps)[] SamplingDrives(
        bool frame
    ) =>
        [
            (
                false,
                Drive.Trigger,
                new(0.37f, 0f),
                "right set_trigger 0.37",
                Released(RigDrive.Trigger(0.1f, false, 0.37f))
            ),
            (
                true,
                Drive.Trigger,
                new(0.62f, 0f),
                "left set_trigger 0.62",
                Released(RigDrive.Trigger(0.1f, true, 0.62f))
            ),
            (
                false,
                Drive.Grip,
                new(0.81f, 0f),
                "right set_grip 0.81",
                Released(RigDrive.Grip(0.1f, false, 0.81f, frame))
            ),
            (
                true,
                Drive.Grip,
                new(0.46f, 0f),
                "left set_grip 0.46",
                Released(RigDrive.Grip(0.1f, true, 0.46f, frame))
            ),
            (
                false,
                Drive.Stick,
                new(0.3f, -0.7f),
                "right set_thumbstick 0.30 -0.70",
                Released(RigDrive.Stick(0.1f, false, 0.3f, -0.7f))
            ),
            (
                true,
                Drive.Stick,
                new(-0.55f, 0.4f),
                "left set_thumbstick -0.55 0.40",
                Released(RigDrive.Stick(0.1f, true, -0.55f, 0.4f))
            ),
            (
                false,
                Drive.Primary,
                default,
                "right press_button " + RigDrive.Button(RigInput.Primary, false, frame),
                Released(
                    RigDrive.Press(0.1f, false, RigDrive.Button(RigInput.Primary, false, frame))
                )
            ),
            (
                true,
                Drive.Secondary,
                default,
                "left press_button " + RigDrive.Button(RigInput.Secondary, true, frame),
                Released(
                    RigDrive.Press(0.1f, true, RigDrive.Button(RigInput.Secondary, true, frame))
                )
            ),
            (
                false,
                Drive.StickClick,
                default,
                "right set_thumbstick 0 0 click",
                Released(RigDrive.Stick(0.1f, false, 0f, 0f, click: true))
            ),
            (
                false,
                Drive.Start,
                new(0.3f, 1.45f, -0.3f),
                "set_controller_pose right [0.30,1.45,-0.30] and left [-0.30,1.45,-0.30], yaw 0",
                Released(
                    RigDrive.Pose(0.1f, false, 0.3f, 1.45f, -0.3f, 0f, false),
                    RigDrive.Pose(0.1f, true, -0.3f, 1.45f, -0.3f, 0f, false)
                )
            ),
            (
                false,
                Drive.Move,
                new(0.3f, 1.65f, -0.3f),
                "right set_controller_pose [0.30,1.65,-0.30] yaw 0",
                Released(RigDrive.Pose(0.1f, false, 0.3f, 1.65f, -0.3f, 0f, false))
            ),
            (
                false,
                Drive.Move,
                new(0.15f, 1.65f, -0.45f),
                "right set_controller_pose [0.15,1.65,-0.45] yaw 0",
                Released(RigDrive.Pose(0.1f, false, 0.15f, 1.65f, -0.45f, 0f, false))
            ),
            (
                false,
                Drive.Turn,
                new(90f, 0f),
                "right set_controller_pose [0.15,1.65,-0.45] yaw 90",
                Released(RigDrive.Pose(0.1f, false, 0.15f, 1.65f, -0.45f, 90f, false))
            ),
            (
                false,
                Drive.Menu,
                default,
                "right press_button " + RigDrive.Button(RigInput.Menu, false, frame),
                Released(RigDrive.Press(0.1f, false, RigDrive.Button(RigInput.Menu, false, frame)))
            ),
            (
                false,
                Drive.GripPad,
                new(0.9f, 0f),
                "right release_button trackpad, wait for the armed line, then set_grip 0.90, then press_button trackpad (grip first, keep both)",
                Released()
            ),
            (false, Drive.Release, default, "release everything", Released()),
        ];

    /// <summary>The usages a controller must report, or the sampler reads a default for them.</summary>
    static readonly string[] SampledUsages =
    {
        "Trigger",
        "Grip",
        "Primary2DAxis",
        "Primary2DAxisClick",
        "PrimaryButton",
        "SecondaryButton",
        "DevicePosition",
        "DeviceRotation",
        "IsTracked",
    };

    // Tolerances: an analog value as set, a pose moved as told (the virtual controller has no jitter), a turn.
    const float SampledValueSlack = 0.05f;
    const float SampledMoveSlack = 0.02f;
    const float SampledTurnSlack = 5f;

    IEnumerator ControllerSamplingCheck()
    {
        var saved = VRInput.TestOverride;
        var fails = new List<string>();
        var notes = new List<string>();
        bool driven = RigDriven(SamplingId);
        var forced = ForcedControllerProfile.Parse(Environment.GetCommandLineArgs(), out _);
        var crouchLatch = Framework.GameMember.Field<CharacterMovement, bool>(
            "crouchToggleEnabled"
        );
        VRInput.TestOverride = null;
        try
        {
            notes.Add($"{VRSession.Running}: {XRInputSampler.DeviceNames()}");
            foreach (bool left in new[] { true, false })
            {
                var missing = new List<string>();
                var have = XRInputSampler.ControllerUsages(left);
                foreach (var usage in SampledUsages)
                    if (Array.IndexOf(have, usage) < 0)
                        missing.Add(usage);
                // OpenXR has an aim pose; OpenVR has none, and the sampler turns the grip by GripFrame.AimFromGrip.
                if (VRSession.Running == VRRuntime.OpenXR)
                    foreach (var usage in new[] { "PointerPosition", "PointerRotation" })
                        if (Array.IndexOf(have, usage) < 0)
                            missing.Add(usage);
                // A forced non-Index-family profile (vive, simple) lacks a/b or a stick by design: noted, not failed.
                if (forced != null && !forced.IndexFamily)
                    notes.Add($"{Side(left)} usages: {string.Join(",", have)}");
                else if (missing.Count > 0)
                    fails.Add($"{Side(left)} lacks {string.Join(", ", missing)}");
                // OpenXR shows the profile SteamVR bound; OpenVR keeps the Knuckles device whatever is forced.
                if (forced != null && VRSession.Running == VRRuntime.OpenXR)
                {
                    var device = XRInputSampler.ControllerName(left);
                    if (device != forced.DeviceName)
                        fails.Add(
                            $"{Side(left)} reads '{device}', not {forced.DeviceName}: SteamVR did not remap the controller to the forced profile"
                        );
                }
                if (VRSession.Running == VRRuntime.OpenVR)
                {
                    // Unity axes: grip reads about (0, -0.015, -0.130), handgrip (-0.004, 0.004, -0.076).
                    if (OpenVRGrip.TryGet(left, out var gp, out var gr))
                        notes.Add(
                            $"{Side(left)} OpenVR grip offset {gp.ToString("F3", CultureInfo.InvariantCulture)} {gr.eulerAngles.ToString("F1", CultureInfo.InvariantCulture)}"
                        );
                    else
                        fails.Add(
                            $"{Side(left)} keeps the raw controller pose: no grip found (no device in its role, no render model name, or no openxr_grip, grip or handgrip component on the model) (#227)"
                        );
                }
            }
            // The MCP session outlives the game: release whatever a killed earlier launch left held.
            if (driven)
                EmitDrive(
                    SamplingId,
                    $"0/{SamplingDrives(FrameControllers).Length} rest",
                    Released()
                );
            int steady = 0;
            yield return WaitFor(
                () =>
                {
                    steady = HandAtRest(VRInput.Left) && HandAtRest(VRInput.Right) ? steady + 1 : 0;
                    return steady >= 10;
                },
                driven ? DriveWait : 3f
            );
            if (steady < 10)
                fails.Add($"not at rest: {Sampled(true)}; {Sampled(false)}");
            else
                notes.Add($"rest {Sampled(true)}; {Sampled(false)}");
            if (forced != null && !forced.IndexFamily)
            {
                notes.Add("drive covers Index and Touch layouts only");
                yield break;
            }
            if (!driven)
            {
                notes.Add("drive not run (no -peakxr-rig-driver, step not named)");
                yield break;
            }
            yield return DriveSampling(fails, notes, forced);
            // OpenVR does not tell a Steam Frame's face buttons apart and has no bumper.
            if (FrameControllers && VRSession.Running == VRRuntime.OpenXR)
                yield return DriveFrameButtons(fails, notes);
        }
        finally
        {
            VRInput.TestOverride = saved;
            ClosePause();
            // Drive 9 presses the right stick, the game's crouch toggle (CharacterMovement.cs:237-240): left on, it kept
            // the player crouched through the airport steps after this one (#360).
            var c = Character.localCharacter;
            if (c != null)
                crouchLatch(c.refs.movement) = false;
            Conclude(fails, notes);
        }
    }

    IEnumerator DriveSampling(
        List<string> fails,
        List<string> notes,
        ForcedControllerProfile.Entry forced
    )
    {
        bool frame = FrameControllers;
        var drives = SamplingDrives(frame);
        int n = drives.Length;
        Vector3 startL = default,
            refR = default,
            target = default;
        Quaternion refRot = Quaternion.identity,
            refAim = Quaternion.identity;
        for (int i = 0; i < n; i++)
        {
            var (left, what, value, say, steps) = drives[i];
            // Under SteamVR's remap nothing on the Index reaches the Touch menu, and its system click opens the
            // dashboard.
            if (what == Drive.Menu && forced?.Name == "touch")
            {
                notes.Add(
                    $"{i + 1} skipped: the Touch menu has no Index source under SteamVR's remap, and the Index system click opens the dashboard"
                );
                continue;
            }
            // The game's menu is the right pad when it sits beside face buttons (Index), else the left menu button
            // (Touch); ControllerLayout, as ControllerReader reads it. A Steam Frame has one on each hand.
            if (what == Drive.Menu && !frame)
            {
                var r = ControllerLayout.From(XRInputSampler.ControllerUsages(false));
                if (!(r.PadMenuClick || r.PadMenuForce))
                {
                    left = true;
                    say = "left press_button system (the Touch menu button through ALVR's mapping)";
                    steps = Released(RigDrive.Press(0.1f, true, "system"));
                }
            }
            var label = $"{i + 1}/{n} {say}";
            if (what == Drive.GripPad)
            {
                // The drive presses with force only, and only a force-read pad has the menu #86 is about.
                var r = ControllerLayout.From(XRInputSampler.ControllerUsages(false));
                if (!r.PadMenuForce)
                {
                    Plugin.Log.LogInfo(
                        $"[selftest] {SamplingId}: drive {label} skipped: no pad force on this controller"
                    );
                    notes.Add($"{i + 1} skipped: no pad force");
                    continue;
                }
            }
            HandState lastL = VRInput.Left,
                lastR = VRInput.Right;
            var fromR = VRInput.Right;
            int steady = 0;
            bool armed = false,
                menuSeen = false;
            EmitDrive(SamplingId, label, steps);
            bool Seen()
            {
                ref var hand = ref VRInput.Hand(left);
                if (what == Drive.GripPad)
                {
                    // The menu drive's pad press is gone: from here a press is this drive's, and both latches re-armed.
                    if (
                        !armed
                        && !hand.Menu
                        && XRInputSampler.PadForce(left) <= ControllerMap.PadMenuForce
                    )
                    {
                        armed = true;
                        Plugin.Log.LogInfo(
                            $"[selftest] {SamplingId}: drive {label} armed: set_grip then press the trackpad"
                        );
                        EmitDrive(
                            SamplingId,
                            $"{label} 15b grip then pad",
                            [
                                RigDrive.Grip(0f, false, 0.9f),
                                RigDrive.Press(0.3f, false, "trackpad"),
                            ]
                        );
                    }
                    if (armed)
                        menuSeen |= hand.Menu;
                }
                bool on = what switch
                {
                    Drive.Trigger => hand.Trigger > 0.1f,
                    Drive.Grip => hand.Grip > 0.1f,
                    Drive.Stick => hand.Stick.magnitude > 0.2f,
                    Drive.Primary => hand.Primary,
                    Drive.Secondary => hand.Secondary,
                    Drive.StickClick => hand.StickClick,
                    Drive.Menu => hand.Menu,
                    Drive.GripPad => armed
                        && hand.Grip > ControllerMap.PadMenuGrip
                        && XRInputSampler.PadForce(left) > ControllerMap.PadMenuForce,
                    Drive.Start or Drive.Move => Vector3.Distance(hand.Position, fromR.Position)
                        > 0.05f,
                    Drive.Turn => Quaternion.Angle(hand.Rotation, fromR.Rotation) > 30f,
                    _ => HandAtRest(VRInput.Left) && HandAtRest(VRInput.Right),
                };
                bool still = Still(lastL, VRInput.Left) && Still(lastR, VRInput.Right);
                lastL = VRInput.Left;
                lastR = VRInput.Right;
                steady = on && still ? steady + 1 : 0;
                return steady >= 10;
            }
            yield return WaitFor(Seen, DriveWait);
            if (steady < 10)
            {
                fails.Add($"{label}: never read ({Sampled(left)})");
                continue;
            }
            var h = left ? VRInput.Left : VRInput.Right;
            var other = left ? VRInput.Right : VRInput.Left;
            XRInputSampler.Inputs(left, out var layout, out var sample);
            string read;
            string bad = null;
            switch (what)
            {
                case Drive.Trigger:
                case Drive.Grip:
                {
                    float v = what == Drive.Trigger ? h.Trigger : h.Grip;
                    float model = GhostInput
                        .Of(
                            what == Drive.Trigger ? GhostControl.Trigger : GhostControl.Grip,
                            layout,
                            sample
                        )
                        .Press;
                    read = $"{v:0.000}, controller model {model:0.000}";
                    if (Mathf.Abs(v - value.x) > SampledValueSlack)
                        bad = $"read {v:0.000}, set {value.x:0.00}";
                    else if (Mathf.Abs(model - value.x) > SampledValueSlack)
                        bad = $"the controller model reads {model:0.000}, set {value.x:0.00}";
                    break;
                }
                case Drive.Stick:
                {
                    var tilt = GhostInput.Of(GhostControl.Stick, layout, sample).Axes;
                    read =
                        $"({h.Stick.x:0.000},{h.Stick.y:0.000}) touch {h.StickTouch}, controller model ({tilt.X:0.000},{tilt.Y:0.000})";
                    if (Vector2.Distance(h.Stick, value) > SampledValueSlack)
                        bad = $"read {h.Stick}, set ({value.x:0.00},{value.y:0.00})";
                    else if (
                        Vector2.Distance(new Vector2(tilt.X, tilt.Y), value) > SampledValueSlack
                    )
                        bad =
                            $"the controller model reads ({tilt.X:0.000},{tilt.Y:0.000}), set ({value.x:0.00},{value.y:0.00})";
                    break;
                }
                case Drive.Start:
                    startL = VRInput.Left.Position;
                    read = $"L {InHead(VRInput.Left)} R {InHead(VRInput.Right)} (head frame)";
                    break;
                case Drive.Move:
                {
                    // SteamVR's playspace is right-handed (-Z forward), tracking space Unity's (+Z forward).
                    var told = value - target;
                    var want = new Vector3(told.x, told.y, -told.z);
                    var moved = h.Position - refR;
                    float leftMoved = Vector3.Distance(VRInput.Left.Position, startL);
                    read =
                        $"moved {moved.ToString("F3", CultureInfo.InvariantCulture)} (told {want.ToString("F3", CultureInfo.InvariantCulture)}), left moved {leftMoved:0.000} m";
                    if (Vector3.Distance(moved, want) > SampledMoveSlack)
                        bad =
                            $"moved {moved.ToString("F3", CultureInfo.InvariantCulture)}, told {want.ToString("F3", CultureInfo.InvariantCulture)}";
                    else if (leftMoved > SampledMoveSlack)
                        bad = $"the left controller moved {leftMoved:0.000} m with the right";
                    break;
                }
                case Drive.Turn:
                {
                    // A yaw to the left in SteamVR is a negative turn about Unity's up.
                    var want = Quaternion.AngleAxis(-value.x, Vector3.up);
                    float off = Quaternion.Angle(h.Rotation * Quaternion.Inverse(refRot), want);
                    float aimOff = Quaternion.Angle(
                        h.AimRotation * Quaternion.Inverse(refAim),
                        want
                    );
                    read =
                        $"turned {Quaternion.Angle(h.Rotation, refRot):0.0} deg, {off:0.0} deg off the yaw; aim {aimOff:0.0} deg off";
                    if (off > SampledTurnSlack || aimOff > SampledTurnSlack)
                        bad = read;
                    break;
                }
                case Drive.GripPad:
                    read =
                        $"grip {h.Grip:0.00}, pad force {XRInputSampler.PadForce(left):0.00}, menu {menuSeen}";
                    if (menuSeen)
                        bad = "a pad squeeze that started with the grip closed read as Menu";
                    break;
                case Drive.Release:
                    read = $"{Sampled(true)}; {Sampled(false)}";
                    break;
                default:
                    read = "pressed";
                    break;
            }
            // Everything else stays put: the other hand at rest, and this hand's other inputs too.
            if (
                bad == null
                && what is not (Drive.Start or Drive.Move or Drive.Turn or Drive.Release)
            )
            {
                if (!HandAtRest(other))
                    bad = $"the other hand reads {Sampled(!left)}";
                else if (!HandAtRest(h, what))
                    bad = $"other inputs read {Sampled(left)}";
            }
            Plugin.Log.LogInfo(
                $"[selftest] {SamplingId}: read {label}: {read}{(bad == null ? "" : " BAD " + bad)}"
            );
            if (bad != null)
                fails.Add($"{label}: {bad}");
            else
                notes.Add($"{i + 1} {read}");
            if (what is Drive.Start or Drive.Move)
                target = value;
            refR = VRInput.Right.Position;
            refRot = VRInput.Right.Rotation;
            refAim = VRInput.Right.AimRotation;
        }
    }

    /// <summary>Every button of the Steam Frame controllers, what the controller model must read for it, and what the game
    /// must read, null for nothing. The menu buttons go last: they open the pause menu.</summary>
    static readonly (bool Left, string Button, GhostControl Control, Drive? Reads)[] FrameButtons =
    {
        (false, "a", GhostControl.Primary, Drive.Primary),
        (false, "b", GhostControl.East, Drive.Secondary),
        (false, "x", GhostControl.West, Drive.Secondary),
        (false, "y", GhostControl.North, Drive.Secondary),
        (false, "bumper", GhostControl.Bumper, null),
        (true, "dpad_down", GhostControl.Primary, Drive.Primary),
        (true, "dpad_right", GhostControl.East, Drive.Secondary),
        (true, "dpad_left", GhostControl.West, Drive.Secondary),
        (true, "dpad_up", GhostControl.North, Drive.Secondary),
        (true, "bumper", GhostControl.Bumper, null),
        (false, "menu", GhostControl.Menu, Drive.Menu),
        (true, "view", GhostControl.Menu, Drive.Menu),
    };

    /// <summary>vr.505 (#467): each button of the Steam Frame controllers through the real sampler: the controller model reads
    /// that one and no other, and the game reads its action and nothing else.</summary>
    IEnumerator DriveFrameButtons(List<string> fails, List<string> notes)
    {
        // The menu drive before this left the pause menu open.
        ClosePause();
        int n = FrameButtons.Length;
        int unread = 0;
        for (int i = 0; i < n; i++)
        {
            var (left, button, control, reads) = FrameButtons[i];
            var label = $"frame {i + 1}/{n} {Side(left)} press_button {button}";
            EmitDrive(SamplingId, label, Released(RigDrive.Press(0.1f, left, button)));
            int steady = 0;
            yield return WaitFor(
                () =>
                {
                    steady = FrameButtonsDown(left).Contains(control) ? steady + 1 : 0;
                    return steady >= 10;
                },
                DriveWait
            );
            var down = string.Join("+", FrameButtonsDown(left));
            if (steady < 10)
            {
                fails.Add(
                    $"{label}: never read (controller model {(down.Length > 0 ? down : "nothing")}; {Sampled(left)})"
                );
                // More of these waits would run into the step's own timeout, which loses the report.
                if (++unread < 2)
                    continue;
                fails.Add($"frame buttons stopped after {i + 1}/{n}: two never read");
                break;
            }
            var h = VRInput.Hand(left);
            bool read = reads switch
            {
                Drive.Primary => h.Primary,
                Drive.Secondary => h.Secondary,
                Drive.Menu => h.Menu,
                _ => true,
            };
            string bad = null;
            if (down != control.ToString())
                bad = $"the controller model reads {down}, not {control}";
            else if (!read)
                bad = $"the game does not read {reads}";
            else if (!HandAtRest(h, reads))
                bad = $"other inputs read {Sampled(left)}";
            else if (!HandAtRest(VRInput.Hand(!left)))
                bad = $"the other hand reads {Sampled(!left)}";
            XRInputSampler.Inputs(left, out var layout, out var sample);
            string seen = $"{down}, touch {GhostInput.Of(control, layout, sample).Touch}";
            Plugin.Log.LogInfo(
                $"[selftest] {SamplingId}: read {label}: {seen}{(bad == null ? "" : " BAD " + bad)}"
            );
            if (bad != null)
                fails.Add($"{label}: {bad}");
            else
                notes.Add($"{Side(left)} {button} {seen}");
        }
        EmitDrive(SamplingId, "frame buttons release", Released());
        // Menu opens the pause menu as it is let go, which would freeze the body in the next step.
        yield return WaitFor(
            () => HandAtRest(VRInput.Left) && HandAtRest(VRInput.Right),
            DriveWait
        );
        yield return Wait(0.3f);
        ClosePause();
        yield return WaitFor(() => !GUIManager.InPauseMenu, 3f);
    }

    /// <summary>The buttons the controller model shows pressed on the hand, from its real input.</summary>
    static List<GhostControl> FrameButtonsDown(bool left)
    {
        XRInputSampler.Inputs(left, out var layout, out var sample);
        var down = new List<GhostControl>();
        foreach (
            var c in new[]
            {
                GhostControl.Primary,
                GhostControl.East,
                GhostControl.West,
                GhostControl.North,
                GhostControl.Menu,
                GhostControl.Bumper,
            }
        )
            if (GhostInput.Of(c, layout, sample).Press > 0f)
                down.Add(c);
        return down;
    }

    static string Side(bool left) => left ? "left" : "right";

    /// <summary>A hand's pose in the head frame, which is the same point on both runtimes, so OpenXR and OpenVR
    /// grips compare without their tracking origins (#227).</summary>
    static string InHead(in HandState h)
    {
        var inv = Quaternion.Inverse(XRInputSampler.SampledHeadRotation);
        return $"at {(inv * (h.Position - XRInputSampler.SampledHeadPosition)).ToString("F3", CultureInfo.InvariantCulture)} turned {(inv * h.Rotation).eulerAngles.ToString("F1", CultureInfo.InvariantCulture)}";
    }

    /// <summary>Tracked, connected and nothing pressed but <paramref name="driven"/>; touches and poses are free.</summary>
    static bool HandAtRest(in HandState h, Drive? driven = null) =>
        h.Tracked
        && !h.Disconnected
        && (driven == Drive.Trigger || h.Trigger < SampledValueSlack)
        && (driven is Drive.Grip or Drive.GripPad || h.Grip < SampledValueSlack)
        && (driven == Drive.Stick || h.Stick.magnitude < 0.1f)
        && (driven == Drive.Primary || !h.Primary)
        && (driven == Drive.Secondary || !h.Secondary)
        && (driven == Drive.StickClick || !h.StickClick)
        && (driven == Drive.Menu || !h.Menu);

    /// <summary>Unchanged since the last frame: analog values within 0.005, the pose within 1 mm and 0.5 deg.</summary>
    static bool Still(in HandState a, in HandState b) =>
        Mathf.Abs(a.Trigger - b.Trigger) < 0.005f
        && Mathf.Abs(a.Grip - b.Grip) < 0.005f
        && Vector2.Distance(a.Stick, b.Stick) < 0.005f
        && Vector3.Distance(a.Position, b.Position) < 0.001f
        && Quaternion.Angle(a.Rotation, b.Rotation) < 0.5f;

    static string Sampled(bool left)
    {
        var h = left ? VRInput.Left : VRInput.Right;
        return $"{Side(left)} tracked {h.Tracked}, disconnected {h.Disconnected}, trigger {h.Trigger:0.00}, grip {h.Grip:0.00}, "
            + $"stick ({h.Stick.x:0.00},{h.Stick.y:0.00}), A {h.Primary}, B {h.Secondary}, click {h.StickClick}, "
            + $"menu {h.Menu}, at {h.Position.ToString("F2", CultureInfo.InvariantCulture)}";
    }
}
