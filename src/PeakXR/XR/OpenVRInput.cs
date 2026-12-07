using PeakXR.Core;
using UnityEngine;
#if PEAKXR_OPENVR
using System;
using System.IO;
using System.Runtime.InteropServices;
using Unity.XR.OpenVR;
using Valve.VR;
#endif

namespace PeakXR.XR;

/// <summary>
/// Buttons, axes and haptics on the OpenVR backend through SteamVR Input (#226). Valve's Unity OpenVR plugin
/// (XRSDKOpenVR 1.2.4, Windows build) reports only pose usages to <c>InputDevices</c>, so the action manifest and
/// default bindings of Core <see cref="OpenVRActions"/> are written next to the plugin and registered with
/// IVRInput right after OpenVR starts, before anything polls events. Each hand then reads every action restricted to
/// its input source; which actions are bound (<c>bActive</c>) names the usages its layout is built from.
/// </summary>
internal static class OpenVRInput
{
    /// <summary>The manifest was accepted and the handles resolved; false on OpenXR.</summary>
    public static bool Loaded { get; private set; }

#if PEAKXR_OPENVR
    private static readonly ulong[] Actions = new ulong[OpenVRActions.Count];
    private static readonly ulong[] Hands = new ulong[2];
    private static readonly VRActiveActionSet_t[] ActiveSets = new VRActiveActionSet_t[1];
    private static readonly uint ActiveSetSize = (uint)Marshal.SizeOf<VRActiveActionSet_t>();
    private static readonly uint DigitalSize = (uint)Marshal.SizeOf<InputDigitalActionData_t>();
    private static readonly uint AnalogSize = (uint)Marshal.SizeOf<InputAnalogActionData_t>();
    private static ulong haptic;
    private static int updatedFrame = -1;
    private static bool loggedUpdateError;

    /// <summary>Writes the manifest and bindings into <c>openvr/</c> beside the plugin and hands the manifest to
    /// SteamVR. Must run after VR_Init and before the first <c>PollNextEvent</c>/<c>UpdateActionState</c>.</summary>
    public static void Load()
    {
        Loaded = false;
        try
        {
            var input = OpenVR.Input ?? throw new InvalidOperationException("IVRInput unavailable");
            string dir = Path.Combine(
                Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? ".",
                "openvr"
            );
            Directory.CreateDirectory(dir);
            // #213: -peakxr-controller-profile lists only that type's default binding.
            var forced = ForcedControllerProfile.Parse(
                Environment.GetCommandLineArgs(),
                out var err
            );
            if (err != null)
                Plugin.Log.LogWarning($"[xr.input] {err}; suggesting every profile");
            if (forced != null && forced.OpenVRType == null)
                Plugin.Log.LogWarning(
                    $"[xr.input] {ForcedControllerProfile.Flag} {forced.Name} has no OpenVR binding to force; every binding stays"
                );
            else if (forced != null)
                Plugin.Log.LogInfo(
                    $"[xr.input] OpenVR default bindings forced to {forced.OpenVRType}"
                );
            WriteIfChanged(
                Path.Combine(dir, OpenVRActions.ManifestFile),
                OpenVRActions.Manifest(forced?.OpenVRType)
            );
            foreach (var type in OpenVRActions.ControllerTypes)
                WriteIfChanged(
                    Path.Combine(dir, OpenVRActions.BindingFile(type)),
                    OpenVRActions.Bindings(type)
                );
            string manifest = Path.GetFullPath(Path.Combine(dir, OpenVRActions.ManifestFile));
            Check(input.SetActionManifestPath(manifest), "SetActionManifestPath " + manifest);
            // SteamVR parses the manifest and bindings later; a bad file only shows as these events.
            OpenVREvents.AddListener(
                EVREventType.VREvent_Input_ActionManifestLoadFailed,
                _ =>
                    Plugin.Log.LogWarning(
                        "[xr.input] SteamVR could not load PeakXR's action manifest: no buttons on OpenVR"
                    )
            );
            OpenVREvents.AddListener(
                EVREventType.VREvent_Input_BindingLoadFailed,
                _ => LogBindingFail()
            );
            ulong set = 0;
            Check(input.GetActionSetHandle(OpenVRActions.Set, ref set), OpenVRActions.Set);
            for (int i = 0; i < Actions.Length; i++)
            {
                string path = OpenVRActions.Path((OpenVRAction)i);
                Check(input.GetActionHandle(path, ref Actions[i]), path);
            }
            Check(input.GetActionHandle(OpenVRActions.Haptic, ref haptic), OpenVRActions.Haptic);
            Check(input.GetInputSourceHandle("/user/hand/left", ref Hands[0]), "/user/hand/left");
            Check(input.GetInputSourceHandle("/user/hand/right", ref Hands[1]), "/user/hand/right");
            ActiveSets[0] = new VRActiveActionSet_t { ulActionSet = set };
            Loaded = true;
            Plugin.Log.LogInfo(
                UserPath.Redact($"[xr.input] OpenVR action manifest set: {manifest}")
            );
        }
        catch (Exception e)
        {
            // The message can carry the manifest path (Check's "SetActionManifestPath ..." or an IO error).
            Plugin.Log.LogWarning(
                UserPath.Redact(
                    $"[xr.input] OpenVR action manifest failed, controllers give poses only: {e.GetBaseException().Message}"
                )
            );
        }
    }

    /// <summary>The event names no device (#284): name the connected input types that have no PeakXR file.</summary>
    private static void LogBindingFail()
    {
        var devices = new System.Collections.Generic.List<(string, bool)>();
        var system = OpenVR.System;
        var type = new System.Text.StringBuilder(64);
        for (uint i = 0; system != null && i < OpenVR.k_unMaxTrackedDeviceCount; i++)
        {
            if (!system.IsTrackedDeviceConnected(i))
                continue;
            var error = ETrackedPropertyError.TrackedProp_Success;
            type.Clear();
            system.GetStringTrackedDeviceProperty(
                i,
                ETrackedDeviceProperty.Prop_ControllerType_String,
                type,
                (uint)type.Capacity,
                ref error
            );
            if (error == ETrackedPropertyError.TrackedProp_Success)
                devices.Add(
                    (type.ToString(), system.GetTrackedDeviceClass(i) == ETrackedDeviceClass.HMD)
                );
        }
        string note = "[xr.input] " + OpenVRActions.BindingFailNote(devices, out bool expected);
        if (expected)
            Plugin.Log.LogInfo(note);
        else
            Plugin.Log.LogWarning(note);
    }

    private static void WriteIfChanged(string path, string text)
    {
        if (!File.Exists(path) || File.ReadAllText(path) != text)
            File.WriteAllText(path, text);
    }

    private static void Check(EVRInputError error, string what)
    {
        if (error != EVRInputError.None)
            throw new InvalidOperationException($"{what}: {error}");
    }

    /// <summary>Reads every action for one hand into <paramref name="s"/>; <paramref name="bound"/> has bit n set
    /// for each <see cref="OpenVRAction"/> n the hand's bindings feed. False when not loaded.</summary>
    public static bool Read(bool left, ref ControllerSample s, out uint bound)
    {
        bound = 0;
        if (!Loaded)
            return false;
        var input = OpenVR.Input;
        if (input == null)
            return false;
        if (updatedFrame != Time.frameCount)
        {
            updatedFrame = Time.frameCount;
            var error = input.UpdateActionState(ActiveSets, ActiveSetSize);
            if (error != EVRInputError.None && !loggedUpdateError)
            {
                loggedUpdateError = true;
                Plugin.Log.LogWarning($"[xr.input] OpenVR UpdateActionState: {error}");
            }
        }
        ulong hand = Hands[left ? 0 : 1];
        for (int i = 0; i < Actions.Length; i++)
        {
            var a = (OpenVRAction)i;
            float x,
                y = 0f;
            bool active;
            if (OpenVRActions.Kind(a) == OpenVRActionKind.Boolean)
            {
                var d = default(InputDigitalActionData_t);
                input.GetDigitalActionData(Actions[i], ref d, DigitalSize, hand);
                active = d.bActive;
                x = d.bState ? 1f : 0f;
            }
            else
            {
                var d = default(InputAnalogActionData_t);
                input.GetAnalogActionData(Actions[i], ref d, AnalogSize, hand);
                active = d.bActive;
                x = d.x;
                y = d.y;
            }
            if (!active)
                continue;
            bound |= 1u << i;
            OpenVRActions.Apply(ref s, a, x, y);
        }
        return true;
    }

    /// <summary>One pulse on a hand through the haptic action; false when not loaded or refused.</summary>
    public static bool Pulse(bool left, float amplitude, float seconds)
    {
        var input = Loaded ? OpenVR.Input : null;
        return input != null
            && input.TriggerHapticVibrationAction(
                haptic,
                0f,
                seconds,
                PulseHz,
                amplitude,
                Hands[left ? 0 : 1]
            ) == EVRInputError.None;
    }

    // SteamVR Input takes a frequency per pulse; Unity's SendHapticImpulse has none, so one mid-range buzz.
    private const float PulseHz = 160f;
#else
    public static void Load() { }

    public static bool Read(bool left, ref ControllerSample s, out uint bound)
    {
        bound = 0;
        return false;
    }

    public static bool Pulse(bool left, float amplitude, float seconds) => false;
#endif
}
