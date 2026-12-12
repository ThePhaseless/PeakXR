using System.Collections.Generic;
using UnityEngine.XR;
#if PEAKXR_OPENVR
using System;
using System.Text;
using PeakXR.Core;
using Valve.VR;
#endif

namespace PeakXR.XR;

/// <summary>
/// Each hand's OpenVR controller, also before SteamVR gives it a role (#349, Core <see cref="Core.ControllerSide"/>).
/// Unity's plugin takes a device's Left or Right from that role alone (XRSDKOpenVR 1.2.4,
/// <c>GetCharacteristicsForDeviceIndex</c>) but copies every listed device's pose, so one with no side is found by its
/// serial number. Once the role comes the plugin lists the device again with its side.
/// </summary>
internal static class OpenVRHands
{
#if PEAKXR_OPENVR
    private static readonly StringBuilder Serial = new(64);

    /// <summary>The <paramref name="left"/> hand's controller, or <c>k_unTrackedDeviceIndexInvalid</c>.</summary>
    public static uint Device(CVRSystem system, bool left)
    {
        uint device = system.GetTrackedDeviceIndexForControllerRole(
            left ? ETrackedControllerRole.LeftHand : ETrackedControllerRole.RightHand
        );
        for (
            uint i = 0;
            device == OpenVR.k_unTrackedDeviceIndexInvalid && i < OpenVR.k_unMaxTrackedDeviceCount;
            i++
        )
        {
            if (
                system.GetTrackedDeviceClass(i) != ETrackedDeviceClass.Controller
                || !system.IsTrackedDeviceConnected(i)
            )
                continue;
            var error = ETrackedPropertyError.TrackedProp_Success;
            int hint = system.GetInt32TrackedDeviceProperty(
                i,
                ETrackedDeviceProperty.Prop_ControllerRoleHint_Int32,
                ref error
            );
            if (
                error == ETrackedPropertyError.TrackedProp_Success
                && ControllerSide.Is(
                    left,
                    (int)system.GetControllerRoleForTrackedDeviceIndex(i),
                    hint
                )
            )
                device = i;
        }
        return device;
    }

    /// <summary>The <paramref name="left"/> hand's controller among the devices Unity lists with no side, or an invalid
    /// one. Allocates: only as the devices change.</summary>
    public static InputDevice WithoutRole(bool left, List<InputDevice> found)
    {
        var system = OpenVR.System;
        uint device = system != null ? Device(system, left) : OpenVR.k_unTrackedDeviceIndexInvalid;
        if (device == OpenVR.k_unTrackedDeviceIndexInvalid)
            return default;
        var error = ETrackedPropertyError.TrackedProp_Success;
        Serial.Clear();
        system.GetStringTrackedDeviceProperty(
            device,
            ETrackedDeviceProperty.Prop_SerialNumber_String,
            Serial,
            (uint)Serial.Capacity,
            ref error
        );
        if (error != ETrackedPropertyError.TrackedProp_Success || Serial.Length == 0)
            return default;
        string serial = Serial.ToString();
        found.Clear();
        InputDevices.GetDevicesWithCharacteristics(InputDeviceCharacteristics.Controller, found);
        foreach (var d in found)
        {
            if (
                !d.isValid
                || (
                    d.characteristics
                    & (InputDeviceCharacteristics.Left | InputDeviceCharacteristics.Right)
                ) != 0
                || !string.Equals(d.serialNumber, serial, StringComparison.Ordinal)
            )
                continue;
            Plugin.Log.LogInfo(
                $"[xr.input] SteamVR has given the {(left ? "left" : "right")} controller no role yet (idle): read by its own hint, buttons come with its first press (#349)"
            );
            return d;
        }
        return default;
    }
#else
    public static InputDevice WithoutRole(bool left, List<InputDevice> found) => default;
#endif
}
