using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Locomotion;
using PeakXR.VR;
using PeakXR.XRInput;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.650-live-bindings</c> (#213): the binding paths a player uses, read through the real sampler from a driven
/// controller and judged at the game's input and state: walk, turn, jump, ping, a grip pickup aimed with the head,
/// release, trigger use and the menu. It is the end-to-end partner of vr.505, which judges <see cref="VRInput"/>
/// values only. Each phase writes one <c>rig-drive</c> line and waits up to <see cref="DriveWait"/>; a line once
/// written counts as run, so its undo (the grip, the head turn) is always written too.
/// </summary>
internal sealed partial class SelfTestRunner
{
    const string LiveBindingsId = "vr.650-live-bindings";

    IEnumerator LiveBindingsStep()
    {
        if (SelfTestFeature.Hold)
        {
            stepSkip = "hold mode: the hands are a person's";
            yield break;
        }
        if (!RigDriven(LiveBindingsId))
        {
            stepSkip =
                "no rig driver: launch with -peakxr-rig-driver or name the step (docs/testing.md)";
            yield break;
        }
        var forced = ForcedControllerProfile.Parse(Environment.GetCommandLineArgs(), out _);
        if (forced != null && !forced.IndexFamily)
        {
            stepSkip = $"drives Index and Touch layouts only (forced {forced.Name})";
            yield break;
        }

        var saved = VRInput.TestOverride;
        VRInput.TestOverride = null;
        bool drove = false;
        // MCP degrees the head is turned by a sent aim line whose undo is not sent yet.
        float aimYaw = 0f,
            aimPitch = 0f;
        var fails = new List<string>();
        var notes = new List<string>();
        bool dom = VRInput.LeftHanded;
        bool off = !dom;
        bool frame = FrameControllers;
        string jump = RigDrive.Button(RigInput.Primary, dom, frame);
        string ping = RigDrive.Button(RigInput.Secondary, off, frame);
        string menu = RigDrive.Button(RigInput.Menu, false, frame);
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var head = rig.Head;

        void Send(string what, IReadOnlyList<string> steps)
        {
            InputEdgeLog.SeenFlags = 0;
            drove = true;
            EmitDrive(LiveBindingsId, what, steps);
        }
        static bool Seen(string bit) => (InputEdgeLog.SeenFlags & InputEdgeLog.CharBit(bit)) != 0;
        void Miss(string what, string why) =>
            fails.Add($"{what}: {why} ({Sampled(true)}; {Sampled(false)})");
        static bool Hovered(Item it) =>
            Interaction.instance != null
            && ReferenceEquals(Interaction.instance.currentHovered, it);
        static string HoveredName()
        {
            // currentHovered is an IInteractible: cast to a Unity object so a destroyed one reads as nothing.
            var hovered =
                Interaction.instance != null
                    ? Interaction.instance.currentHovered as UnityEngine.Object
                    : null;
            return hovered != null ? hovered.name : "nothing";
        }

        try
        {
            // 0: release everything, hands down by the hips, then both read at rest and still for 10 frames.
            Send(
                "0/8 rest",
                Released(
                    RigDrive.Pose(0.1f, false, 0.25f, -0.35f, -0.40f, 0f, true),
                    RigDrive.Pose(0.1f, true, -0.25f, -0.35f, -0.40f, 0f, true)
                )
            );
            HandState lastL = VRInput.Left,
                lastR = VRInput.Right;
            int steady = 0;
            yield return WaitFor(
                () =>
                {
                    HandState l = VRInput.Left,
                        r = VRInput.Right;
                    bool rest =
                        HandAtRest(l) && HandAtRest(r) && Still(lastL, l) && Still(lastR, r);
                    lastL = l;
                    lastR = r;
                    steady = rest ? steady + 1 : 0;
                    return steady >= 10;
                },
                DriveWait
            );
            if (steady < 10)
            {
                Miss("0 rest", "controllers never came to rest");
                yield break;
            }
            float originYaw0 = rig.Origin.eulerAngles.y;
            var startPos = c.Center;

            // 1: walk on the off-hand stick.
            Send(
                "1/8 move",
                [RigDrive.Stick(0f, off, 0f, 0.9f), RigDrive.Stick(0.8f, off, 0f, 0f)]
            );
            yield return WaitFor(
                () => Seen("move-forward") && FlatDistance(c.Center, startPos) >= 0.2f,
                DriveWait
            );
            float travel = FlatDistance(c.Center, startPos);
            if (Seen("move-forward") && travel >= 0.2f)
                notes.Add(F($"1 travel {travel:0.00} m"));
            else
                Miss("1 move", F($"forward seen {Seen("move-forward")}, travel {travel:0.00} m"));
            yield return Wait(1f);

            // 2: turn on the dominant stick, judged by the rig origin's yaw as vr.16 does.
            Send(
                "2/8 turn",
                [RigDrive.Stick(0f, dom, 0.9f, 0f), RigDrive.Stick(0.4f, dom, 0f, 0f)]
            );
            // Snap turns 30 deg by default; Smooth turns 60 deg/s for 0.4 s, 24 deg.
            yield return WaitFor(
                () =>
                    Mathf.Abs(SelfTestChecks.YawDelta(originYaw0, rig.Origin.eulerAngles.y)) >= 15f,
                DriveWait
            );
            float turned = SelfTestChecks.YawDelta(originYaw0, rig.Origin.eulerAngles.y);
            if (Mathf.Abs(turned) >= 15f)
                notes.Add(F($"2 turned {turned:0} deg ({ComfortConfig.Turn})"));
            else
                Miss("2 turn", F($"turned {turned:0.0} deg ({ComfortConfig.Turn})"));
            yield return Wait(0.5f);

            // 3: jump on the dominant primary button.
            Send("3/8 jump", [RigDrive.Press(0f, dom, jump), RigDrive.Release(0.2f, dom, jump)]);
            yield return WaitFor(() => Seen("jumpWasPressed"), DriveWait);
            if (Seen("jumpWasPressed"))
                notes.Add("3 jump seen");
            else
                Miss("3 jump", "jumpWasPressed never read");
            yield return Wait(1.5f);

            // 4: ping, a tap of the off hand's secondary button.
            Send("4/8 ping", [RigDrive.Press(0f, off, ping), RigDrive.Release(0.15f, off, ping)]);
            yield return WaitFor(() => Seen("pingWasPressed"), DriveWait);
            if (Seen("pingWasPressed"))
                notes.Add("4 ping seen");
            else
                Miss("4 ping", "pingWasPressed never read");

            // 5: an Apple on the ground ahead (as vr.10 sets it), the head turned to look at it, then a grip.
            var apple = FindItem(SandboxActions.Items, AppleFragment);
            Item world = null;
            if (apple == null)
                fails.Add("5 grab: no Apple item");
            else
            {
                var spot = GroundAhead(PropSetOut);
                if (!SandboxActions.SpawnItemAt(apple, spot))
                    fails.Add("5 grab: " + SandboxActions.LastMessage);
                else
                {
                    var go = SandboxActions.LastSpawned;
                    spawned.Add(go);
                    world = go != null ? go.GetComponent<Item>() : null;
                    yield return Wait(0.4f);
                    if (world == null)
                        fails.Add("5 grab: spawned Apple has no Item");
                    else
                        yield return RestWithinReach(world, spot);
                }
            }
            bool gripSent = false,
                picked = false;
            if (world != null)
            {
                var to = world.Center() - head.position;
                float level = new Vector2(to.x, to.z).magnitude;
                // Unity's positive signed angle about up is a right turn; the MCP's positive yaw turns left.
                aimYaw = -Vector3.SignedAngle(Flat(head.forward), Flat(to), Vector3.up);
                aimPitch =
                    Mathf.Atan2(to.y, level) * Mathf.Rad2Deg
                    - Mathf.Asin(Mathf.Clamp(head.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
                Send("5/8 look at the apple", [RigDrive.MoveHead(0f, aimYaw, aimPitch)]);
                float AimOff() =>
                    world != null
                        ? Vector3.Angle(head.forward, world.Center() - head.position)
                        : 180f;
                yield return WaitFor(() => AimOff() <= 8f, DriveWait);
                if (AimOff() > 8f)
                    Miss(
                        "5 aim",
                        F(
                            $"head never looked at the apple ({AimOff():0} deg off; sent yaw {aimYaw:0}, pitch {aimPitch:0})"
                        )
                    );
                else
                {
                    notes.Add(F($"5 aimed yaw {aimYaw:0} pitch {aimPitch:0}"));
                    yield return WaitFor(() => Hovered(world), 5f);
                    if (!Hovered(world))
                        Miss(
                            "5 hover",
                            F(
                                $"apple not hovered by the head aim ({to.magnitude:0.00} m, aim hand {PhysicalInteraction.AimHand}, hovered {HoveredName()})"
                            )
                        );
                    else
                    {
                        // The trigger touch keeps a closed grip a fist on both curl paths (FingerCurls.TriggerTouchCurl,
                        // ALVR's derived skeleton), so the hand does not point and the head keeps the aim.
                        Send(
                            "5/8 grip",
                            [
                                RigDrive.Touch(0f, dom, "trigger", true),
                                RigDrive.Grip(0.1f, dom, 1f, frame),
                            ]
                        );
                        gripSent = true;
                        yield return WaitFor(
                            () => Holding(apple) && LocalHold.ItemInLeftHand == dom,
                            DriveWait
                        );
                        picked = Holding(apple) && LocalHold.ItemInLeftHand == dom;
                        if (picked)
                            notes.Add($"5 held in {Side(dom)}");
                        else
                        {
                            var curls = LocalAvatar.ControllerCurls(dom);
                            Miss(
                                "5 grip",
                                F(
                                    $"not held in the {Side(dom)} hand (holding {Holding(apple)}, left {LocalHold.ItemInLeftHand}; curls index {curls.Index:0.00} middle {curls.Middle:0.00}, aim hand {PhysicalInteraction.AimHand}, hovered {HoveredName()})"
                                )
                            );
                        }
                    }
                }
            }

            // 6: open the grip whenever it was closed, then turn the head back.
            if (gripSent)
            {
                Send(
                    "6/8 release",
                    [RigDrive.Grip(0f, dom, 0f, frame), RigDrive.Touch(0.3f, dom, "trigger", false)]
                );
                if (!picked)
                    notes.Add("6 release sent; pickup missed, drop not judged");
                else if (InteractConfig.Instance.ReleaseToDrop)
                {
                    yield return WaitFor(() => !Holding(apple), DriveWait);
                    if (Holding(apple))
                        Miss("6 release", "still held after the grip opened");
                    else
                        notes.Add("6 dropped on release");
                }
                else
                {
                    notes.Add("6 release: ReleaseToDrop off, item kept");
                    yield return DropHeld();
                    TakeFail("6 drop");
                }
            }
            if (aimYaw != 0f || aimPitch != 0f)
            {
                Send(
                    "6/8 head back",
                    [RigDrive.MoveHead(0f, 0f, -aimPitch), RigDrive.MoveHead(0.05f, -aimYaw, 0f)]
                );
                // A written line counts as run: the finally must not undo it again.
                aimYaw = aimPitch = 0f;
                yield return WaitFor(() => Mathf.Abs(head.forward.y) < 0.35f, DriveWait);
                if (Mathf.Abs(head.forward.y) >= 0.35f)
                    Miss(
                        "6 head back",
                        F($"head not level after the undo (forward y {head.forward.y:0.00})")
                    );
            }

            // 7: trigger use on Bandages (food refuses a bare trigger, ItemGestures.TriggerRefused; vr.320).
            if (HeldItem() != null)
            {
                yield return DropHeld();
                TakeFail("7 use");
            }
            yield return GiveAndHold(FindItem(SandboxActions.Items, "Bandages"));
            if (!TakeFail("7 use"))
            {
                bool h = LocalHold.ItemInLeftHand;
                Send(
                    "7/8 trigger use",
                    [RigDrive.Trigger(0f, h, 1f), RigDrive.Trigger(0.6f, h, 0f)]
                );
                yield return WaitFor(() => Seen("usePrimaryIsPressed"), DriveWait);
                if (Seen("usePrimaryIsPressed"))
                    notes.Add($"7 use seen in {Side(h)}");
                else
                    Miss("7 use", "usePrimaryIsPressed never read");
            }

            // 8: the menu, let go within 1 s: the Index right pad squeezed, or the Steam Frame's Menu button.
            if (forced?.Name == "touch")
                notes.Add("8 skipped: the Touch menu has no Index source under SteamVR's remap");
            else if (
                !frame
                && !ControllerLayout.From(XRInputSampler.ControllerUsages(false)).PadMenuForce
            )
                notes.Add("8 skipped: no pad force on this controller");
            else
            {
                Send(
                    "8/8 menu",
                    [RigDrive.Press(0f, false, menu), RigDrive.Release(0.3f, false, menu)]
                );
                yield return WaitFor(() => GUIManager.InPauseMenu, DriveWait);
                if (GUIManager.InPauseMenu)
                    notes.Add("8 pause menu opened");
                else
                    Miss("8 menu", "pause menu never opened");
                ClosePause();
            }
        }
        finally
        {
            if (drove)
                EmitDrive(LiveBindingsId, "release", Released());
            // Only when the coroutine was stopped between the aim line and its undo.
            if (aimYaw != 0f || aimPitch != 0f)
                EmitDrive(
                    LiveBindingsId,
                    "head back",
                    [RigDrive.MoveHead(0f, 0f, -aimPitch), RigDrive.MoveHead(0.05f, -aimYaw, 0f)]
                );
            VRInput.TestOverride = saved;
            ClosePause();
            Conclude(fails, notes);
        }

        // A helper's Fail is this phase's miss: record it and go on (the house pattern, MpTest.cs:491-494).
        bool TakeFail(string what)
        {
            if (stepOk)
                return false;
            fails.Add($"{what}: {failNote}");
            failNote = null;
            stepOk = true;
            return true;
        }
    }
}
