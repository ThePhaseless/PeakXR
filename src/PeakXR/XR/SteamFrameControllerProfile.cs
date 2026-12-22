#if PEAKXR_OPENXR
using System;
using UnityEngine.XR;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;

namespace PeakXR.XR;

/// <summary>
/// The Steam Frame controllers' native OpenXR profile, which Unity OpenXR 1.16.1 does not ship. Paths come
/// from Valve's Steam Frame input page; buttons map the way SteamVR's own Touch emulation maps them, so a
/// player sees the same layout either way (right A is A; B/X/Y are B; left D-pad down is X, the other three
/// directions Y; View and Menu are Menu). East, West, North and Bumper feed only the drawn controller model,
/// which shows each button on its own (#467). The system button stays unbound: SteamVR takes it. No Input
/// System layout is registered: XRLayoutBuilder gives a HeldInHand controller the XRController layout, and
/// PeakXR reads controllers through InputDevices usages anyway.
/// See https://partner.steamgames.com/doc/steamhardware/steamframe/input
/// </summary>
sealed class SteamFrameControllerProfile : OpenXRInteractionFeature
{
    internal const string Extension = "XR_VALVE_frame_controller_interaction";
    internal const string Profile = "/interaction_profiles/valve/frame_controller_valve";
    internal const string DeviceName = "Steam Frame Controller OpenXR";

    /// <summary>Adds the palm pose, where the hand itself points, to every hand controller profile (#423).</summary>
    internal const string PalmExtension = "XR_EXT_palm_pose";
    internal const string PalmPath = "/input/palm_ext/pose";

    /// <summary>Whether the runtime accepted the palm pose for this instance.</summary>
    bool palm;

    /// <summary>Off when the runtime lacks the extension: OpenXRInput then skips this profile. The base class
    /// calls the argument a session; it is the XrInstance.</summary>
    protected override bool OnInstanceCreate(ulong xrSession)
    {
        if (!OpenXRRuntime.IsExtensionEnabled(Extension))
            return false;
        palm =
            xrSession != 0
            && OpenXRRuntime.IsExtensionEnabled(PalmExtension)
            && PalmAccepted(xrSession);
        return base.OnInstanceCreate(xrSession);
    }

    static bool PalmAccepted(ulong xrInstance)
    {
        // Inside the loader's native callback, and the controllers matter more than the palm: nothing may escape.
        try
        {
            return PalmPoseProbe.Accepts(
                xrGetInstanceProcAddr,
                xrInstance,
                Profile,
                UserPaths.leftHand + PalmPath,
                UserPaths.rightHand + PalmPath
            );
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning(
                $"[xr.bootstrap] the runtime refused the palm pose for the Steam Frame controllers ({e.Message}); they start without it and the hands use PeakXR's own angle"
            );
            return false;
        }
    }

    protected override void RegisterActionMapsWithRuntime()
    {
        const string L = UserPaths.leftHand;
        const string R = UserPaths.rightHand;
        AddActionMap(
            new ActionMapConfig
            {
                name = "steamframecontroller",
                localizedName = DeviceName,
                desiredInteractionProfile = Profile,
                manufacturer = "Valve",
                serialNumber = "",
                deviceInfos =
                [
                    Device(InputDeviceCharacteristics.Left, L),
                    Device(InputDeviceCharacteristics.Right, R),
                ],
                actions =
                [
                    Action(
                        "thumbstick",
                        ActionType.Axis2D,
                        "Primary2DAxis",
                        Both("/input/thumbstick")
                    ),
                    Action("grip", ActionType.Axis1D, "Grip", Both("/input/squeeze/value")),
                    Action(
                        "gripPressed",
                        ActionType.Binary,
                        "GripButton",
                        Both("/input/squeeze/click")
                    ),
                    Action(
                        "menu",
                        ActionType.Binary,
                        "MenuButton",
                        Bind("/input/view/click", L),
                        Bind("/input/menu/click", R)
                    ),
                    Action(
                        "menuTouched",
                        ActionType.Binary,
                        "MenuTouch",
                        Bind("/input/view/touch", L),
                        Bind("/input/menu/touch", R)
                    ),
                    Action(
                        "primaryButton",
                        ActionType.Binary,
                        "PrimaryButton",
                        Bind("/input/a/click", R),
                        Bind("/input/dpad_down/click", L)
                    ),
                    Action(
                        "primaryTouched",
                        ActionType.Binary,
                        "PrimaryTouch",
                        Bind("/input/a/touch", R),
                        Bind("/input/dpad_down/touch", L)
                    ),
                    Action(
                        "secondaryButton",
                        ActionType.Binary,
                        "SecondaryButton",
                        Bind("/input/b/click", R),
                        Bind("/input/x/click", R),
                        Bind("/input/y/click", R),
                        Bind("/input/dpad_up/click", L),
                        Bind("/input/dpad_left/click", L),
                        Bind("/input/dpad_right/click", L)
                    ),
                    Action(
                        "secondaryTouched",
                        ActionType.Binary,
                        "SecondaryTouch",
                        Bind("/input/b/touch", R),
                        Bind("/input/x/touch", R),
                        Bind("/input/y/touch", R),
                        Bind("/input/dpad_up/touch", L),
                        Bind("/input/dpad_left/touch", L),
                        Bind("/input/dpad_right/touch", L)
                    ),
                    Action(
                        "eastButton",
                        ActionType.Binary,
                        "EastButton",
                        Bind("/input/b/click", R),
                        Bind("/input/dpad_right/click", L)
                    ),
                    Action(
                        "eastTouched",
                        ActionType.Binary,
                        "EastTouch",
                        Bind("/input/b/touch", R),
                        Bind("/input/dpad_right/touch", L)
                    ),
                    Action(
                        "westButton",
                        ActionType.Binary,
                        "WestButton",
                        Bind("/input/x/click", R),
                        Bind("/input/dpad_left/click", L)
                    ),
                    Action(
                        "westTouched",
                        ActionType.Binary,
                        "WestTouch",
                        Bind("/input/x/touch", R),
                        Bind("/input/dpad_left/touch", L)
                    ),
                    Action(
                        "northButton",
                        ActionType.Binary,
                        "NorthButton",
                        Bind("/input/y/click", R),
                        Bind("/input/dpad_up/click", L)
                    ),
                    Action(
                        "northTouched",
                        ActionType.Binary,
                        "NorthTouch",
                        Bind("/input/y/touch", R),
                        Bind("/input/dpad_up/touch", L)
                    ),
                    Action(
                        "bumperButton",
                        ActionType.Binary,
                        "BumperButton",
                        Both("/input/bumper/click")
                    ),
                    Action(
                        "bumperTouched",
                        ActionType.Binary,
                        "BumperTouch",
                        Both("/input/bumper/touch")
                    ),
                    Action("trigger", ActionType.Axis1D, "Trigger", Both("/input/trigger/value")),
                    Action(
                        "triggerPressed",
                        ActionType.Binary,
                        "TriggerButton",
                        Both("/input/trigger/click")
                    ),
                    Action(
                        "triggerTouched",
                        ActionType.Binary,
                        "TriggerTouch",
                        Both("/input/trigger/touch")
                    ),
                    Action(
                        "thumbstickClicked",
                        ActionType.Binary,
                        "Primary2DAxisClick",
                        Both("/input/thumbstick/click")
                    ),
                    Action(
                        "thumbstickTouched",
                        ActionType.Binary,
                        "Primary2DAxisTouch",
                        Both("/input/thumbstick/touch")
                    ),
                    Action("devicePose", ActionType.Pose, "Device", Both("/input/grip/pose")),
                    Action("pointer", ActionType.Pose, "Pointer", Both("/input/aim/pose")),
                    // Last of the poses: Unity takes the controller's IsTracked from the first, which must stay the grip.
                    .. palm
                        ? new[]
                        {
                            Action("palm", ActionType.Pose, "Palm", Both("/input/palm_ext/pose")),
                        }
                        : [],
                    Action("haptic", ActionType.Vibrate, "Haptic", Both("/output/haptic")),
                ],
            }
        );
    }

    static DeviceConfig Device(InputDeviceCharacteristics hand, string userPath) =>
        new()
        {
            characteristics =
                InputDeviceCharacteristics.HeldInHand
                | InputDeviceCharacteristics.TrackedDevice
                | InputDeviceCharacteristics.Controller
                | hand,
            userPath = userPath,
        };

    static ActionConfig Action(
        string name,
        ActionType type,
        string usage,
        params ActionBinding[] bindings
    ) =>
        new()
        {
            name = name,
            localizedName = name,
            type = type,
            usages = [usage],
            bindings = [.. bindings],
        };

    /// <summary>A binding without user paths applies to both hands.</summary>
    static ActionBinding Both(string path) =>
        new() { interactionPath = path, interactionProfileName = Profile };

    static ActionBinding Bind(string path, string hand) =>
        new()
        {
            interactionPath = path,
            interactionProfileName = Profile,
            userPaths = [hand],
        };
}
#endif
