using UnityEngine;
#if PEAKXR_OPENVR
using Valve.VR;
#endif

namespace PeakXR.XR;

/// <summary>
/// The OpenXR grip pose for the OpenVR fallback. Unity's OpenVR plugin reports a controller's raw tracking pose as
/// DevicePosition/DeviceRotation: its controller update converts the device pose with no component offset
/// (libXRSDKOpenVR 1.2.4, <c>OpenVRInputProvider::Internal_UpdateDeviceState</c> passes <c>std::nullopt</c> to
/// <c>OpenVRToUnityTracking</c>), and a raw pose's axes differ per controller model. SteamVR render models carry the
/// grip as a component, so this reads the pose of <c>openxr_grip</c>, else <c>grip</c>, else <c>handgrip</c> (SteamVR's
/// own fallback order; the Index models carry only <c>grip</c>/<c>handgrip</c>) in the raw frame
/// (IVRRenderModels::GetComponentState, <c>mTrackingToComponentLocal</c>) and xr.input applies it, so every runtime
/// hands PeakXR the same grip (<see cref="Core.GripFrame"/>). The component <c>openxr_handmodel</c>, which SteamVR
/// serves as OpenXR's palm pose, says where the hand on that grip points (#423). Looked up once per controller
/// and model, retried at most once a second; nothing per frame allocates.
/// </summary>
internal static class OpenVRGrip
{
    private struct Hand
    {
        public uint Device;
        public string Model;
        public string Name;
        public bool Valid;
        public Vector3 Position;
        public Quaternion Rotation;
        public bool HasPalm;
        public Quaternion Palm;
        public float NextCheck;
    }

    private static Hand left = new() { Device = uint.MaxValue };
    private static Hand right = new() { Device = uint.MaxValue };

    /// <summary>The grip pose in the controller's raw frame (Unity axes); false when it is not known (OpenXR, no
    /// render model, a model without any of those components), and the raw pose is used as it is.</summary>
    public static bool TryGet(bool isLeft, out Vector3 position, out Quaternion rotation)
    {
        ref var h = ref isLeft ? ref left : ref right;
#if PEAKXR_OPENVR
        if (Time.unscaledTime >= h.NextCheck)
        {
            h.NextCheck = Time.unscaledTime + 1f;
            Refresh(ref h, isLeft);
        }
#endif
        position = h.Position;
        rotation = h.Rotation;
        return h.Valid;
    }

    /// <summary>The palm pose's rotation in the controller's raw frame (Unity axes), as the last <see cref="TryGet"/>
    /// found it; false when the grip or the model's hand component is not known.</summary>
    public static bool TryPalm(bool isLeft, out Quaternion rotation)
    {
        ref var h = ref isLeft ? ref left : ref right;
        rotation = h.Palm;
        return h.HasPalm;
    }

    /// <summary>The render model's name and the input profile, as the last <see cref="TryGet"/> found them, or null.
    /// SteamVR shows PEAK a Steam Frame controller under a Quest 2's model name, maker and type; only the input profile
    /// still says <c>frame_controller</c> (SteamVR 2.19.7, #423).</summary>
    public static string ModelName(bool isLeft) => isLeft ? left.Name : right.Name;

#if PEAKXR_OPENVR
    private static readonly System.Text.StringBuilder Text = new(256);

    // SteamVR's own order (vrclient: "no 'openxr_grip', 'grip', or 'handgrip' pose"); the Index models have no openxr_grip (#227).
    private static readonly string[] Components = { "openxr_grip", "grip", "handgrip" };

    private static void Refresh(ref Hand h, bool isLeft)
    {
        var system = OpenVR.System;
        var models = OpenVR.RenderModels;
        if (system == null || models == null)
        {
            h.Valid = false;
            h.HasPalm = false;
            // So the next refresh looks the model up again instead of keeping Valid false for the session.
            h.Model = null;
            h.Name = null;
            return;
        }
        uint device = OpenVRHands.Device(system, isLeft);
        if (device == OpenVR.k_unTrackedDeviceIndexInvalid)
        {
            h.Valid = false;
            h.HasPalm = false;
            h.Device = device;
            return;
        }
        var error = ETrackedPropertyError.TrackedProp_Success;
        Text.Clear();
        system.GetStringTrackedDeviceProperty(
            device,
            ETrackedDeviceProperty.Prop_RenderModelName_String,
            Text,
            (uint)Text.Capacity,
            ref error
        );
        if (error != ETrackedPropertyError.TrackedProp_Success || Text.Length == 0)
        {
            h.Valid = false;
            h.HasPalm = false;
            // So the next refresh looks the model up again instead of keeping Valid false for the session.
            h.Model = null;
            h.Name = null;
            return;
        }
        // Same controller and model: the component does not move (once a second, this compares without allocating).
        if (device == h.Device && h.Model != null && SameName(h.Model))
            return;
        h.Device = device;
        h.Model = Text.ToString();
        Text.Clear();
        system.GetStringTrackedDeviceProperty(
            device,
            ETrackedDeviceProperty.Prop_InputProfilePath_String,
            Text,
            (uint)Text.Capacity,
            ref error
        );
        h.Name = Text.Length > 0 ? $"{h.Model} ({Text})" : h.Model;
        h.Valid = false;
        h.HasPalm = false;
        string used = null;
        var component = default(RenderModel_ComponentState_t);
        foreach (var name in Components)
        {
            var controller = default(VRControllerState_t);
            var mode = default(RenderModel_ControllerMode_State_t);
            component = default;
            if (models.GetComponentState(h.Model, name, ref controller, ref mode, ref component))
            {
                h.Valid = true;
                used = name;
                break;
            }
        }
        if (h.Valid)
        {
            ToUnity(component.mTrackingToComponentLocal, out h.Position, out h.Rotation);
            var controller = default(VRControllerState_t);
            var mode = default(RenderModel_ControllerMode_State_t);
            component = default;
            h.HasPalm = models.GetComponentState(
                h.Model,
                "openxr_handmodel",
                ref controller,
                ref mode,
                ref component
            );
            if (h.HasPalm)
                ToUnity(component.mTrackingToComponentLocal, out _, out h.Palm);
        }
        Plugin.Log.LogInfo(
            h.Valid
                ? $"[xr.input] OpenVR {(isLeft ? "left" : "right")} '{h.Model}': grip from {used} at {h.Position:F3}, {h.Rotation.eulerAngles:F0}"
                : $"[xr.input] OpenVR {(isLeft ? "left" : "right")} '{h.Model}': no openxr_grip, grip or handgrip component, raw pose kept (hands may sit at an angle)"
        );
    }

    private static bool SameName(string model)
    {
        if (model.Length != Text.Length)
            return false;
        for (int i = 0; i < model.Length; i++)
            if (model[i] != Text[i])
                return false;
        return true;
    }

    /// <summary>An OpenVR right-handed 3x4 pose (x right, y up, -z forward) in Unity's left-handed axes: Z negated on
    /// both sides, S M S with S = diag(1, 1, -1).</summary>
    private static void ToUnity(HmdMatrix34_t m, out Vector3 position, out Quaternion rotation)
    {
        position = new Vector3(m.m3, m.m7, -m.m11);
        var forward = new Vector3(-m.m2, -m.m6, m.m10);
        var up = new Vector3(m.m1, m.m5, -m.m9);
        rotation = Quaternion.LookRotation(forward, up);
    }
#endif
}
