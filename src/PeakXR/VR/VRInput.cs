using System;
using UnityEngine;

namespace PeakXR.VR;

/// <summary>One controller's state for the current frame. Poses are in tracking space (relative to
/// <see cref="VRRig.Origin"/>); use the rig transforms for world space.</summary>
public struct HandState
{
    public bool Tracked;

    /// <summary>The runtime has no device for this hand (switched off, flat, unpaired). Default false, so a scripted
    /// or blanked hand counts as present.</summary>
    public bool Disconnected;
    public Vector3 Position;

    /// <summary>The hand holding the controller, in <c>GripFrame</c>'s axes: the controller's own grip, except on a
    /// Steam Frame, whose hand points higher (#423). This times <c>XRInputSampler.ControllerInHand</c> is the physical
    /// controller again.</summary>
    public Quaternion Rotation;
    public Vector3 Velocity;

    /// <summary>The pointing ray (+Z), as a runtime reports it beside the grip: OpenXR's aim pose, or the
    /// controller's own grip (not <see cref="Rotation"/>) turned by <c>GripFrame.AimFromGrip</c> where the runtime has
    /// none. Set with every tracked pose, so a scripted hand needs one too (<c>new HandState</c> leaves an all-zero
    /// rotation).</summary>
    public Vector3 AimPosition;
    public Quaternion AimRotation;

    public float Trigger;
    public float Grip;
    public Vector2 Stick;

    public bool TriggerTouch;
    public bool Primary;
    public bool Secondary;
    public bool PrimaryTouch;
    public bool SecondaryTouch;
    public bool StickClick;
    public bool StickTouch;

    /// <summary>A thumb rests on the Touch thumbrest or the Index/WMR trackpad: a resting thumb, never a finger
    /// gun's lifted one.</summary>
    public bool ThumbrestTouch;
    public bool Menu;

    /// <summary>The controller cannot sense a finger on the trigger (Vive wand, WMR, Reverb G2): a finger off the
    /// trigger is unknown, so the hand never reads as pointing (<c>ControllerButtons.NoTriggerTouch</c>).</summary>
    public bool NoTriggerTouch;

    /// <summary>Per-finger curls from skeletal input or hand tracking when the runtime offers them,
    /// otherwise null and fingers are derived from the analog values.</summary>
    public float[] SkeletalCurls;

    /// <summary>A Vive wand: its pad is the stick and it has no A or B.</summary>
    public bool WandPad;

    /// <summary>This frame a Vive wand's centre click (its B/Y) slid out of the centre: B/Y ended without a tap, so
    /// the layout must not read it as a ping (<c>WandPadLatch</c>).</summary>
    public bool SecondaryCancelled;
}

/// <summary>Raw XR device state, sampled once per frame before game input is read.</summary>
public static class VRInput
{
    public static HandState Left;
    public static HandState Right;

    public static bool HeadTracked;
    public static Vector3 HeadPosition;
    public static Quaternion HeadRotation = Quaternion.identity;

    /// <summary>Where the eyes look (+Z), in tracking space like <see cref="HeadRotation"/>, from OpenXR's
    /// XR_EXT_eye_gaze_interaction. Untracked with no eye tracker, under OpenVR, or flat; a scripted gaze sets both in
    /// <see cref="TestOverride"/>.</summary>
    public static bool GazeTracked;
    public static Quaternion GazeRotation = Quaternion.identity;

    /// <summary>The player chose the left hand as dominant (setting <c>Input.DominantHand</c>). Layouts mirror.</summary>
    public static bool LeftHanded;

    /// <summary>The off-hand controller for cues and HUD.</summary>
    public static bool OffHandLeft => !LeftHanded;

    /// <summary>Self-test only: runs right after the sampler fills this frame's state, so scripted hands can stand in
    /// for the controllers (tracking-space poses, buttons, sticks). Null outside the self-test.</summary>
    internal static Action TestOverride;

    public static ref HandState Hand(bool left) => ref left ? ref Left : ref Right;
}
