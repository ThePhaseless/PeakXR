using System;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.XR;
using NQuaternion = System.Numerics.Quaternion;
using NVector3 = System.Numerics.Vector3;

namespace PeakXR.XRInput;

/// <summary>
/// Reads one controller (and, when present, the same side's hand-tracking device) into a <see cref="HandState"/>.
/// Usages are resolved by name on connect; which usage feeds which button per profile is Core
/// <see cref="ControllerMap"/>. Here: velocity from the position change when missing, tracking from device
/// validity, and per-finger curls from a curl usage on the controller or from hand-tracking joints.
/// </summary>
internal sealed class ControllerReader : XRInputSampler.DeviceReader
{
    // Summed joint bend that counts as a closed finger: thumb has a shorter range than the others.
    private const float ThumbFullCurl = 120f;
    private const float FingerFullCurl = 240f;

    private static readonly Quaternion AimFromGrip = new(
        GripFrame.AimFromGrip.X,
        GripFrame.AimFromGrip.Y,
        GripFrame.AimFromGrip.Z,
        GripFrame.AimFromGrip.W
    );

    private readonly bool left;
    private readonly InputDeviceCharacteristics side;
    private readonly List<InputFeatureUsage> scratch = new();
    private readonly List<Bone> bones = new();

    /// <summary>A Vive wand pad click, judged from where it started (Core <see cref="WandPadLatch"/>).</summary>
    private readonly WandPadLatch wandLatch = new();

    /// <summary>A trackpad menu press, judged from the grip when it started (Core <see cref="PadMenuLatch"/>).</summary>
    private readonly PadMenuLatch padMenuLatch = new();
    private readonly NVector3[] joints = new NVector3[8];
    private readonly float[] curls = new float[FingerCurls.Count];
    private readonly XRInputSampler.Usage<float>[] fingerUsages = new XRInputSampler.Usage<float>[
        FingerCurls.Count
    ];

    /// <summary>The hand-tracking device is read apart from the controller (#165): one that throws leaves the
    /// controller read, and its curls off while it fails, logged once per run of failures.</summary>
    private readonly RetryBackoff handBackoff = new();

    private InputDevice device;

    /// <summary>The same side's hand-tracking device as <see cref="Acquire"/> last found it, and the one whose usages
    /// <see cref="ReadHand"/> looked up.</summary>
    private InputDevice handFound,
        handDevice;
    private bool anyFingerUsage;
    private ControllerLayout layout;

    /// <summary>The actions the OpenVR backend's bindings feed on this hand (bit n is <see cref="OpenVRAction"/> n), as
    /// <see cref="Usages"/> and <see cref="layout"/> last took them; the device's own usages are poses only there.</summary>
    private uint openVRBound;
    private string[] deviceUsages = Array.Empty<string>();
    private Vector3 lastPosition;
    private bool hadPosition;

    /// <summary>The device's own pose at the last read, before the OpenVR grip offset, for <see cref="TryLate"/>.</summary>
    private Vector3 readPosition;
    private Quaternion readRotation;

    private XRInputSampler.Usage<float> trigger,
        grip,
        padForce,
        gripForce,
        triggerForce,
        triggerCurl,
        triggerSlide,
        thumbrestForce,
        stylusForce;
    private XRInputSampler.Usage<bool> triggerButton,
        gripButton,
        triggerTouch,
        primary,
        primaryTouch,
        secondary,
        secondaryTouch,
        stickClick,
        stickTouch,
        thumbrestTouch,
        menu,
        menuTouch,
        east,
        eastTouch,
        west,
        westTouch,
        north,
        northTouch,
        bumper,
        bumperTouch,
        padClick,
        padTouch,
        isTracked,
        palmTracked;
    private XRInputSampler.Usage<Vector2> stick,
        pad;
    private XRInputSampler.Usage<Vector3> position,
        velocity,
        aimPosition;
    private XRInputSampler.Usage<Quaternion> rotation,
        aimRotation,
        palmRotation;
    private XRInputSampler.Usage<UnityEngine.XR.Hand> handData;

    public override string Role => left ? "left controller" : "right controller";

    /// <summary>The controller's device name (it carries the interaction profile), for bug reports.</summary>
    public string Name => device.isValid ? device.name : "none";

    /// <summary>The controller's device name, or null with no valid device. Read once when the device changes
    /// (<c>InputDevice.name</c> allocates), so per-frame callers can compare it by reference.</summary>
    public string DeviceName { get; private set; }

    /// <summary>The usage names the device reported when it connected, empty with none (vr.505 checks no usage it
    /// needs is missing, so nothing reads as a default).</summary>
    public string[] Usages { get; private set; } = Array.Empty<string>();

    /// <summary>The raw trackpad force this frame, 0 with none (vr.505 sees a pad squeeze arrive whatever Menu reads,
    /// #86).</summary>
    public float PadForce => Sample.PadForce;

    /// <summary>What the controller itself reported this frame, before <see cref="ControllerMap"/>; default with
    /// none.</summary>
    public ControllerSample Sample { get; private set; }

    /// <summary>How <see cref="Sample"/> feeds the hand on this controller.</summary>
    public ControllerLayout Layout => layout;

    /// <summary>The turn from this controller's grip to the hand holding it, kept over a lost or sleeping controller
    /// (#423).</summary>
    public HandTurn HandTurn { get; } = new();

    /// <summary>How fast the device moved between the last two reads, m/s; 0 without both.</summary>
    public float Speed { get; private set; }

    /// <summary>Reads the device again and gives how far it has moved and turned since this frame's read (#307). Only a
    /// measurement: nothing is posed from it. False with nothing tracked to compare.</summary>
    public bool TryLate(out Vector3 move, out Quaternion turn)
    {
        move = default;
        turn = Quaternion.identity;
        if (
            !hadPosition
            || !device.isValid
            || (isTracked.Has && !Bool(isTracked))
            || !position.Has
            || !rotation.Has
            || !device.TryGetFeatureValue(position.Value, out Vector3 p)
            || !device.TryGetFeatureValue(rotation.Value, out Quaternion q)
        )
            return false;
        move = p - readPosition;
        turn = Quaternion.Inverse(readRotation) * q;
        return true;
    }

    public ControllerReader(bool left)
    {
        this.left = left;
        side = left ? InputDeviceCharacteristics.Left : InputDeviceCharacteristics.Right;
    }

    public override void Acquire(List<InputDevice> found)
    {
        var d = XRInputSampler.Pick(
            found,
            InputDeviceCharacteristics.Controller | side,
            prefer: InputDeviceCharacteristics.HeldInHand,
            exclude: InputDeviceCharacteristics.HandTracking
        );
        if (!d.isValid && VRSession.Running == VRRuntime.OpenVR)
            d = PeakXR.XR.OpenVRHands.WithoutRole(left, found);
        if (d != device || !d.isValid)
        {
            // Cleared first and set once resolved: a lookup that threw leaves no device, so the retry resolves again.
            device = default;
            hadPosition = false;
            Usages = Array.Empty<string>();
            if (d.isValid)
                Resolve(d);
            device = d;
            DeviceName = d.isValid ? d.name : null;
        }
        // Its usages are looked up under the hand tracking's own guard (ReadHand).
        handFound = XRInputSampler.Pick(found, InputDeviceCharacteristics.HandTracking | side);
    }

    private void Resolve(InputDevice d)
    {
        var n = XRInputSampler.UsageNames(d, scratch);
        XRInputSampler.LogDevice(left ? "left controller" : "right controller", d, n);
        Usages = n;
        deviceUsages = n;
        openVRBound = 0;

        trigger = XRInputSampler.Usage<float>.Find(n, "Trigger");
        grip = XRInputSampler.Usage<float>.Find(n, "Grip");
        triggerButton = XRInputSampler.Usage<bool>.Find(n, "TriggerButton");
        gripButton = XRInputSampler.Usage<bool>.Find(n, "GripButton");
        triggerTouch = XRInputSampler.Usage<bool>.Find(n, "TriggerTouch", "IndexTouch");
        primary = XRInputSampler.Usage<bool>.Find(n, "PrimaryButton");
        primaryTouch = XRInputSampler.Usage<bool>.Find(n, "PrimaryTouch");
        secondary = XRInputSampler.Usage<bool>.Find(n, "SecondaryButton");
        secondaryTouch = XRInputSampler.Usage<bool>.Find(n, "SecondaryTouch");
        stick = XRInputSampler.Usage<Vector2>.Find(n, "Primary2DAxis");
        stickClick = XRInputSampler.Usage<bool>.Find(n, "Primary2DAxisClick");
        stickTouch = XRInputSampler.Usage<bool>.Find(n, "Primary2DAxisTouch");
        thumbrestTouch = XRInputSampler.Usage<bool>.Find(n, "ThumbrestTouch");
        menu = XRInputSampler.Usage<bool>.Find(n, "MenuButton", "Menu");
        menuTouch = XRInputSampler.Usage<bool>.Find(n, "MenuTouch");
        east = XRInputSampler.Usage<bool>.Find(n, "EastButton");
        eastTouch = XRInputSampler.Usage<bool>.Find(n, "EastTouch");
        west = XRInputSampler.Usage<bool>.Find(n, "WestButton");
        westTouch = XRInputSampler.Usage<bool>.Find(n, "WestTouch");
        north = XRInputSampler.Usage<bool>.Find(n, "NorthButton");
        northTouch = XRInputSampler.Usage<bool>.Find(n, "NorthTouch");
        bumper = XRInputSampler.Usage<bool>.Find(n, "BumperButton");
        bumperTouch = XRInputSampler.Usage<bool>.Find(n, "BumperTouch");
        position = XRInputSampler.Usage<Vector3>.Find(n, "DevicePosition");
        rotation = XRInputSampler.Usage<Quaternion>.Find(n, "DeviceRotation");
        velocity = XRInputSampler.Usage<Vector3>.Find(n, "DeviceVelocity");
        isTracked = XRInputSampler.Usage<bool>.Find(n, "IsTracked");
        aimPosition = XRInputSampler.Usage<Vector3>.Find(n, "PointerPosition");
        aimRotation = XRInputSampler.Usage<Quaternion>.Find(n, "PointerRotation");
        palmTracked = XRInputSampler.Usage<bool>.Find(n, "PalmIsTracked");
        palmRotation = XRInputSampler.Usage<Quaternion>.Find(n, "PalmRotation");

        pad = XRInputSampler.Usage<Vector2>.Find(n, "Secondary2DAxis");
        padClick = XRInputSampler.Usage<bool>.Find(n, "Secondary2DAxisClick");
        padTouch = XRInputSampler.Usage<bool>.Find(n, "Secondary2DAxisTouch");
        padForce = XRInputSampler.Usage<float>.Find(n, "Secondary2DAxisForce");
        gripForce = XRInputSampler.Usage<float>.Find(n, "GripForce");
        triggerForce = XRInputSampler.Usage<float>.Find(n, "TriggerForce");
        triggerCurl = XRInputSampler.Usage<float>.Find(n, "TriggerCurl");
        triggerSlide = XRInputSampler.Usage<float>.Find(n, "TriggerSlide");
        thumbrestForce = XRInputSampler.Usage<float>.Find(n, "ThumbrestForce");
        stylusForce = XRInputSampler.Usage<float>.Find(n, "StylusForce");
        layout = ControllerLayout.From(n);

        anyFingerUsage = false;
        for (int i = 0; i < fingerUsages.Length; i++)
            fingerUsages[i] = default;
        foreach (var name in n)
        {
            int f = XRUsageNames.FingerIndex(name);
            if (f >= 0 && !fingerUsages[f].Has)
            {
                fingerUsages[f] = XRInputSampler.Usage<float>.Find(n, name);
                anyFingerUsage = true;
            }
        }
    }

    public override void Read(float dt)
    {
        ref var s = ref VRInput.Hand(left);
        s = default;
        Sample = default;
        if (!device.isValid)
        {
            s.Disconnected = true;
            return;
        }

        s.Tracked = !isTracked.Has || Bool(isTracked);
        if (position.Has && device.TryGetFeatureValue(position.Value, out Vector3 p))
            s.Position = p;
        else
            s.Tracked = false;
        s.Rotation =
            rotation.Has && device.TryGetFeatureValue(rotation.Value, out Quaternion q)
                ? q
                : Quaternion.identity;
        // The path actually travelled: a runtime may report no velocity.
        Speed =
            hadPosition && s.Tracked && dt > 0f
                ? Vector3.Distance(s.Position, readPosition) / dt
                : 0f;
        readPosition = s.Position;
        readRotation = s.Rotation;
        // OpenVR reports the raw controller pose; every consumer reads the OpenXR grip (GripFrame).
        if (
            VRSession.Running == VRRuntime.OpenVR
            && PeakXR.XR.OpenVRGrip.TryGet(left, out var gp, out var gr)
        )
        {
            s.Position += s.Rotation * gp;
            s.Rotation *= gr;
        }
        // The runtime's aim (OpenXR has one); else out of the controller's front, never up the handle.
        bool runtimeAim = false;
        if (
            aimPosition.Has
            && aimRotation.Has
            && device.TryGetFeatureValue(aimPosition.Value, out Vector3 ap)
            && device.TryGetFeatureValue(aimRotation.Value, out Quaternion ar)
        )
        {
            s.AimPosition = ap;
            s.AimRotation = ar;
            runtimeAim = true;
        }
        else
        {
            s.AimPosition = s.Position;
            s.AimRotation = s.Rotation * AimFromGrip;
        }
        // After the aim, which starts from the controller's own grip.
        TurnOntoHand(ref s, runtimeAim);
        if (velocity.Has && device.TryGetFeatureValue(velocity.Value, out Vector3 v))
            s.Velocity = v;
        else if (hadPosition && dt > 0f)
            s.Velocity = (s.Position - lastPosition) / dt;
        hadPosition = s.Tracked;
        lastPosition = s.Position;

        var raw = new ControllerSample
        {
            Trigger = Float(trigger),
            Grip = Float(grip),
            PadForce = Float(padForce),
            TriggerButton = Bool(triggerButton),
            GripButton = Bool(gripButton),
            TriggerTouch = Bool(triggerTouch),
            Primary = Bool(primary),
            PrimaryTouch = Bool(primaryTouch),
            Secondary = Bool(secondary),
            SecondaryTouch = Bool(secondaryTouch),
            StickClick = Bool(stickClick),
            StickTouch = Bool(stickTouch),
            ThumbrestTouch = Bool(thumbrestTouch),
            Menu = Bool(menu),
            PadClick = Bool(padClick),
            PadTouch = Bool(padTouch),
            Stick = XRInputSampler.N(Vec2(stick)),
            Pad = XRInputSampler.N(Vec2(pad)),
            GripForce = Float(gripForce),
            TriggerForce = Float(triggerForce),
            TriggerCurl = Float(triggerCurl),
            TriggerSlide = Float(triggerSlide),
            ThumbrestForce = Float(thumbrestForce),
            StylusForce = Float(stylusForce),
            MenuTouch = Bool(menuTouch),
            East = Bool(east),
            EastTouch = Bool(eastTouch),
            West = Bool(west),
            WestTouch = Bool(westTouch),
            North = Bool(north),
            NorthTouch = Bool(northTouch),
            Bumper = Bool(bumper),
            BumperTouch = Bool(bumperTouch),
        };
        if (
            VRSession.Running == VRRuntime.OpenVR
            && PeakXR.XR.OpenVRInput.Read(left, ref raw, out uint bound)
            && bound != openVRBound
        )
            BindOpenVR(bound);
        Sample = raw;
        var b = ControllerMap.Map(
            layout,
            raw,
            moveHand: left != VRInput.LeftHanded,
            wand: wandLatch,
            padMenu: padMenuLatch
        );
        s.Trigger = b.Trigger;
        s.Grip = b.Grip;
        s.Stick = new Vector2(b.Stick.X, b.Stick.Y);
        s.TriggerTouch = b.TriggerTouch;
        s.Primary = b.Primary;
        s.Secondary = b.Secondary;
        s.PrimaryTouch = b.PrimaryTouch;
        s.SecondaryTouch = b.SecondaryTouch;
        s.StickClick = b.StickClick;
        s.StickTouch = b.StickTouch;
        s.ThumbrestTouch = b.ThumbrestTouch;
        s.Menu = b.Menu;
        s.NoTriggerTouch = b.NoTriggerTouch;
        s.WandPad = layout.EmulateFaceButtons && layout.PadIsStick;
        s.SecondaryCancelled = s.WandPad && wandLatch.Cancelled;

        s.SkeletalCurls = ReadCurls() ? curls : null;
    }

    /// <summary>Turns the sampled grip onto the hand that holds the controller, about the grip's own origin, so the fist
    /// stays on the handle (#423).</summary>
    private void TurnOntoHand(ref HandState s, bool runtimeAim)
    {
        var gripRotation = s.Rotation;
        string name;
        NQuaternion? palm = null;
        if (XRInputSampler.TestController is { } test)
        {
            name = test.Device;
            s.AimRotation = gripRotation * test.Aim;
            runtimeAim = true;
            if (test.Palm is { } testPalm)
                palm = (gripRotation * testPalm).N();
        }
        else if (VRSession.Running == VRRuntime.OpenVR)
        {
            name = PeakXR.XR.OpenVRGrip.ModelName(left);
            if (PeakXR.XR.OpenVRGrip.TryPalm(left, out var rawPalm))
                palm = (readRotation * rawPalm).N();
        }
        else
        {
            name = DeviceName;
            if (
                Bool(palmTracked)
                && palmRotation.Has
                && device.TryGetFeatureValue(palmRotation.Value, out Quaternion pr)
            )
                palm = pr.N();
        }
        if (s.Tracked && HandTurn.Read(name, gripRotation.N(), palm))
            LogHandTurn(name, Quaternion.Inverse(gripRotation) * s.AimRotation, runtimeAim);
        s.Rotation = gripRotation * HandTurn.Turn.U();
    }

    /// <summary>One line per hand and controller, for a report of hands at an angle. Allocates.</summary>
    private void LogHandTurn(string name, Quaternion aimInGrip, bool runtimeAim)
    {
        float lift = HandTurn.Above((HandTurn.Turn.U() * Vector3.down).N());
        string turned;
        if (!HandTurn.SteamFrame)
            turned = "grip kept";
        else if (HandTurn.FromRuntime)
            turned = $"turned up {lift:0.0} deg off the grip, read from the runtime's palm pose";
        else
            turned =
                $"turned up {lift:0.0} deg off the grip, PeakXR's Steam Frame angle ({(float.IsNaN(HandTurn.PalmLift) ? "no palm pose" : $"the palm pose asks for {HandTurn.PalmLift:0.0} deg")})";
        // Without a runtime aim PeakXR's own fixed one says nothing about the controller; its hand model does.
        string angle;
        if (runtimeAim)
            angle =
                $"the aim is {HandTurn.Above((aimInGrip * Vector3.forward).N()):0.0} deg above the grip's fingers";
        else if (float.IsNaN(HandTurn.PalmLift))
            angle = "no aim or hand model to compare";
        else
            angle = $"the hand model is {HandTurn.PalmLift:0.0} deg above the grip's fingers";
        var cfg = AvatarConfig.Instance;
        Plugin.Log.LogInfo(
            $"[xr.input] {(left ? "left" : "right")} hand on '{name}': {turned}; {angle}; Avatar.HandPitch/Yaw/Roll {cfg.HandPitch:0.#}/{cfg.HandYaw:0.#}/{cfg.HandRoll:0.#} on top"
        );
    }

    /// <summary>SteamVR Input bound other actions on this hand (bindings load after connect, or the player rebound):
    /// the layout follows. Allocates, only on a change.</summary>
    private void BindOpenVR(uint bound)
    {
        openVRBound = bound;
        var actions = OpenVRActions.Usages(bound);
        var all = new string[deviceUsages.Length + actions.Length];
        deviceUsages.CopyTo(all, 0);
        actions.CopyTo(all, deviceUsages.Length);
        Usages = all;
        layout = ControllerLayout.From(all);
        Plugin.Log.LogInfo(
            $"[xr.input] {Role} OpenVR actions bound: {(actions.Length > 0 ? string.Join(", ", actions) : "none")}"
        );
    }

    public override void Stop()
    {
        base.Stop();
        handBackoff.Reset();
    }

    public override void Blank()
    {
        VRInput.Hand(left) = default;
        Sample = default;
        // The first read back must not take the gap for one frame's move (the velocity fallback above).
        hadPosition = false;
    }

    private bool ReadCurls()
    {
        bool any = false;
        if (anyFingerUsage)
        {
            for (int i = 0; i < curls.Length; i++)
            {
                curls[i] = float.NaN;
                if (
                    fingerUsages[i].Has
                    && device.TryGetFeatureValue(fingerUsages[i].Value, out float c)
                )
                {
                    curls[i] = c;
                    any = true;
                }
            }
        }
        return any || HandCurls();
    }

    /// <summary>Curls from the hand-tracking joints when the controller gives none, under the hand tracking's own
    /// back-off (<see cref="handBackoff"/>): none while it fails, and the controller read either way.</summary>
    private bool HandCurls()
    {
        float now = Time.unscaledTime;
        if (!handBackoff.Due(now))
            return false;
        try
        {
            bool any = ReadHand();
            handBackoff.Succeed(now);
            return any;
        }
        catch (Exception e)
        {
            if (handBackoff.Fail(now) == BackoffLog.First)
                Plugin.Log.LogWarning(
                    $"[xr.input] the {(left ? "left" : "right")} hand tracking failed, its finger curls are off while it does: {e}"
                );
            return false;
        }
    }

    private bool ReadHand()
    {
        if (handFound != handDevice)
        {
            // Cleared first and set once looked up: a lookup that threw leaves none, so the retry looks again.
            handDevice = default;
            handData = default;
            if (handFound.isValid)
            {
                var names = XRInputSampler.UsageNames(handFound, scratch);
                XRInputSampler.LogDevice(
                    left ? "left hand tracking" : "right hand tracking",
                    handFound,
                    names
                );
                handData = XRInputSampler.Usage<UnityEngine.XR.Hand>.Find(names, "HandData");
            }
            handDevice = handFound;
        }
        if (
            !handData.Has
            || !handDevice.isValid
            || !handDevice.TryGetFeatureValue(handData.Value, out UnityEngine.XR.Hand hand)
        )
            return false;
        bool any = false;
        for (int i = 0; i < curls.Length; i++)
        {
            curls[i] = float.NaN;
            bones.Clear();
            if (!hand.TryGetFingerBones((HandFinger)i, bones))
                continue;
            int count = 0;
            foreach (var bone in bones)
            {
                if (count < joints.Length && bone.TryGetPosition(out Vector3 jp))
                    joints[count++] = new NVector3(jp.x, jp.y, jp.z);
            }
            curls[i] = JointCurl.Curl(joints, count, i == 0 ? ThumbFullCurl : FingerFullCurl);
            any |= !float.IsNaN(curls[i]);
        }
        return any;
    }

    private bool Bool(XRInputSampler.Usage<bool> u) =>
        u.Has && device.TryGetFeatureValue(u.Value, out bool b) && b;

    private float Float(XRInputSampler.Usage<float> u) =>
        u.Has && device.TryGetFeatureValue(u.Value, out float f) ? f : 0f;

    private Vector2 Vec2(XRInputSampler.Usage<Vector2> u) =>
        u.Has && device.TryGetFeatureValue(u.Value, out Vector2 v) ? v : Vector2.zero;
}
