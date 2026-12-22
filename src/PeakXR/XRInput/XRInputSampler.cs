using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;
using UnityEngine.XR;
using NVector2 = System.Numerics.Vector2;

namespace PeakXR.XRInput;

/// <summary>
/// Fills <see cref="VRInput"/> once per frame from a custom PlayerLoop step appended to <c>EarlyUpdate</c>.
/// Why there: EarlyUpdate runs after <c>EarlyUpdate.XRUpdate</c> (fresh device state) and before FixedUpdate and
/// Update, so it precedes <c>CharacterMovement.Update</c> -> <c>CharacterInput.Sample</c> (CharacterMovement.cs:198)
/// and every physics step, whatever the script execution order or the game's Input System update mode
/// (<c>InputSystem.onBeforeUpdate</c> would follow that mode and can fire several times per frame or only in
/// fixed updates; <c>[DefaultExecutionOrder]</c> is not guaranteed for components from a runtime-loaded assembly).
/// </summary>
internal static class XRInputSampler
{
    private static readonly List<InputDevice> Found = new();
    private static readonly ControllerReader LeftReader = new(true);
    private static readonly ControllerReader RightReader = new(false);
    private static readonly HeadReader Head = new();
    private static readonly GazeReader Gaze = new();

    /// <summary>Read in this order every frame, each on its own (<see cref="Read"/>).</summary>
    private static readonly DeviceReader[] Readers = { Head, Gaze, LeftReader, RightReader };

    /// <summary>The headset the sampler reads, default before the first acquire: the one place that decides which
    /// device is the head, so an eye-gaze device (also <c>HeadMounted</c>) never stands in for it.</summary>
    internal static InputDevice HeadDevice => Head.Device;
    private static int lastFrame = -1;

    private static Action afterSample;

    /// <summary><see cref="AfterSample"/>'s handlers, each with its guard site and the guard that reports its errors,
    /// rebuilt on (un)subscribing, so a frame allocates nothing.</summary>
    private static (
        Action Handler,
        string Site,
        Action<Exception, string> Fail
    )[] afterSampleHooks = Array.Empty<(Action, string, Action<Exception, string>)>();

    /// <summary>The guard of each handler a feature hooked in (<see cref="HookAfterSample{TFeature}"/>).</summary>
    private static readonly Dictionary<Action, Action<Exception, string>> HookOwners = new();

    /// <summary>Runs after each VR sample and the self-test's scripted hands: the toggle grip
    /// (<c>Interact.GripToggle</c>), the bug-report gesture and the self-test's hooks. Each handler runs guarded on its
    /// own (<see cref="PatchGuard"/>): one that throws neither skips the others nor floods the log. A feature hooks its
    /// own in through <see cref="HookAfterSample{TFeature}"/>, so its errors count against it; a handler added here
    /// has no known owner, and its errors mark no feature (<see cref="PatchGuard.LogAt{TFeature}"/>).</summary>
    internal static event Action AfterSample
    {
        add
        {
            afterSample += value;
            CacheHooks();
        }
        remove
        {
            afterSample -= value;
            CacheHooks();
        }
    }

    /// <summary>Adds <typeparamref name="TFeature"/>'s <paramref name="handler"/> to <see cref="AfterSample"/>: its
    /// errors count against that feature, never against xr.input.</summary>
    internal static void HookAfterSample<TFeature>(Action handler)
        where TFeature : Feature
    {
        HookOwners[handler] = PatchGuard.FailAt<TFeature>;
        AfterSample += handler;
    }

    /// <summary>The HMD pose read this frame, before any scripted head: the rig's late re-read adds only the motion
    /// since (<c>RigDriver.UpdateHead</c>). Fresh whenever the sampler sets <see cref="VRInput.HeadTracked"/>.</summary>
    internal static Vector3 SampledHeadPosition;
    internal static Quaternion SampledHeadRotation = Quaternion.identity;

    /// <summary>When this frame's poses were read (<see cref="Stopwatch"/> ticks and frame), for the perf line's
    /// sample age.</summary>
    internal static long SampleTicks;
    internal static int SampleFrame;

    public static void Install()
    {
        InputDevices.deviceConnected += MarkDirty;
        InputDevices.deviceDisconnected += MarkDirty;
        InputDevices.deviceConfigChanged += MarkDirty;

        var loop = PlayerLoop.GetCurrentPlayerLoop();
        var systems = loop.subSystemList;
        for (int i = 0; i < systems.Length; i++)
        {
            if (systems[i].type != typeof(EarlyUpdate))
                continue;
            var subs = new List<PlayerLoopSystem>(
                systems[i].subSystemList ?? Array.Empty<PlayerLoopSystem>()
            )
            {
                new() { type = typeof(XRInputSampler), updateDelegate = Sample },
            };
            systems[i].subSystemList = subs.ToArray();
            PlayerLoop.SetPlayerLoop(loop);
            return;
        }
        throw new InvalidOperationException("PlayerLoop has no EarlyUpdate phase");
    }

    /// <summary>The devices changed: find them again and read each at once, whatever its back-off.</summary>
    private static void MarkDirty(InputDevice device)
    {
        foreach (var r in Readers)
            r.Reacquire();
    }

    /// <summary>The headset and controllers in use, by device name (which carries the interaction profile), for bug
    /// reports. Allocates.</summary>
    internal static string DeviceNames() =>
        $"head {Head.Name}, left {LeftReader.Name}, right {RightReader.Name}";

    /// <summary>The <paramref name="left"/> controller's device name, or null with none. The same string until the
    /// device changes, so a per-frame caller compares it by reference; no allocation. On OpenVR SteamVR names a Steam
    /// Frame controller a Quest 2's, so there a Frame goes by
    /// <see cref="PeakXR.XR.OpenVRGrip.ModelName"/>, which tells it apart.</summary>
    internal static string ControllerName(bool left)
    {
        var reader = left ? LeftReader : RightReader;
        string name = reader.DeviceName;
        return name != null && VRSession.Running == VRRuntime.OpenVR && reader.HandTurn.SteamFrame
            ? PeakXR.XR.OpenVRGrip.ModelName(left) ?? name
            : name;
    }

    /// <summary>The usage names the <paramref name="left"/> controller reported, empty with none.</summary>
    internal static string[] ControllerUsages(bool left) =>
        (left ? LeftReader : RightReader).Usages;

    /// <summary>The <paramref name="left"/> controller's raw trackpad force, 0 with none (vr.505, #86).</summary>
    internal static float PadForce(bool left) => (left ? LeftReader : RightReader).PadForce;

    /// <summary>What the fingers do on the <paramref name="left"/> controller this frame, as it reported it, and its
    /// layout. <see cref="VRInput"/> instead holds what the game may act on: a latched grip, a trigger the height prompt
    /// took. No allocation.</summary>
    internal static void Inputs(bool left, out ControllerLayout layout, out ControllerSample sample)
    {
        var reader = left ? LeftReader : RightReader;
        layout = reader.Layout;
        sample = reader.Sample;
    }

    /// <summary>The turn from the <paramref name="left"/> controller's grip to the hand, already in
    /// <see cref="HandState.Rotation"/> (#423).</summary>
    internal static HandTurn HandTurn(bool left) => (left ? LeftReader : RightReader).HandTurn;

    /// <summary>The physical controller's grip space in the <paramref name="left"/> hand's: what draws or labels the
    /// controller itself puts this under the hand's rotation.</summary>
    internal static Quaternion ControllerInHand(bool left) =>
        Quaternion.Inverse(HandTurn(left).Turn.U());

    /// <summary>The self-test's stand-in for both controllers' name, aim and palm pose (both relative to the grip before
    /// <see cref="HandTurn"/>); null, so the real ones count, outside it.</summary>
    internal static (string Device, Quaternion Aim, Quaternion? Palm)? TestController { get; set; }

    /// <summary>The <paramref name="left"/> controller's motion since this frame's sample
    /// (<see cref="ControllerReader.TryLate"/>) and its speed at the sample, for the perf line (#307).</summary>
    internal static bool TryLateHand(
        bool left,
        out Vector3 move,
        out Quaternion turn,
        out float speed
    )
    {
        var reader = left ? LeftReader : RightReader;
        speed = reader.Speed;
        return reader.TryLate(out move, out turn);
    }

    private static void Sample()
    {
        if (Time.frameCount == lastFrame)
            return;
        lastFrame = Time.frameCount;

        if (!VRSession.Active)
        {
            foreach (var r in Readers)
                r.Stop();
            return;
        }

        float now = Time.unscaledTime;
        float dt = Time.unscaledDeltaTime;
        foreach (var r in Readers)
            Read(r, now, dt);
        SampleTicks = Stopwatch.GetTimestamp();
        SampleFrame = Time.frameCount;
        // Guarded on their own, as the AfterSample handlers are: a throw must not escape the PlayerLoop step every frame.
        try
        {
            VRInput.TestOverride?.Invoke();
        }
        catch (Exception e)
        {
            // The self-test's scripted hands: no feature is known to own them.
            PatchGuard.LogAt<XRInputFeature>(e, "VRInput.TestOverride");
        }
        try
        {
            StickChordInput.Update();
        }
        catch (Exception e)
        {
            PatchGuard.FailAt<XRInputFeature>(e, "StickChordInput.Update");
        }
        RaiseAfterSample();
    }

    /// <summary>One device, apart from the others: a runtime that throws from the legacy XR path must not take down
    /// the frame or the healthy devices, nor flood the log (#165). The failing one backs off (<see cref="RetryBackoff"/>).</summary>
    private static void Read(DeviceReader r, float now, float dt)
    {
        if (r.Backoff.Due(now))
        {
            try
            {
                if (r.Dirty)
                {
                    r.Dirty = false;
                    r.Acquire(Found);
                }
                r.Read(dt);
                if (r.Backoff.Succeed(now))
                    Plugin.Log.LogInfo(
                        $"[xr.input] sampling the {r.Role} recovered: no failure for {RetryBackoff.MaxRetry:0} s"
                    );
                return;
            }
            catch (Exception e)
            {
                r.Dirty = true;
                switch (r.Backoff.Fail(now))
                {
                    case BackoffLog.First:
                        Plugin.Log.LogError(
                            $"[xr.input] sampling the {r.Role} failed, retrying with a back-off: {e}"
                        );
                        // xr.input degraded, as PatchGuard marks a feature. The mark stays after a recovery, as
                        // PatchGuard's do: nothing in the framework clears one, and the run did lose the device.
                        if (
                            FeatureManager.Get<XRInputFeature>() is
                            { State: FeatureState.Active, FailureReason: null } feature
                        )
                            feature.FailureReason =
                                $"degraded: sampling the {r.Role} failed: {e.GetBaseException().Message}";
                        break;
                    case BackoffLog.Capped:
                        Plugin.Log.LogError(
                            $"[xr.input] sampling the {r.Role} keeps failing ({e.GetType().Name}: {e.Message}); retrying every {RetryBackoff.MaxRetry:0} s at most"
                        );
                        break;
                    case BackoffLog.None:
                        break;
                }
            }
        }
        // Failed or waiting: untracked, stick centred, nothing pressed, so a stuck stick cannot keep the player walking.
        r.Blank();
    }

    private static void CacheHooks()
    {
        var list = afterSample?.GetInvocationList() ?? Array.Empty<Delegate>();
        var hooks = new (Action, string, Action<Exception, string>)[list.Length];
        for (int i = 0; i < list.Length; i++)
        {
            var handler = (Action)list[i];
            hooks[i] = (
                handler,
                $"AfterSample {handler.Method.DeclaringType?.Name}.{handler.Method.Name}",
                HookOwners.TryGetValue(handler, out var fail)
                    ? fail
                    : PatchGuard.LogAt<XRInputFeature>
            );
        }
        afterSampleHooks = hooks;
    }

    private static void RaiseAfterSample()
    {
        foreach (var (handler, site, fail) in afterSampleHooks)
        {
            try
            {
                handler();
            }
            catch (Exception e)
            {
                fail(e, site);
            }
        }
    }

    internal static string[] UsageNames(InputDevice device, List<InputFeatureUsage> scratch)
    {
        scratch.Clear();
        if (!device.TryGetFeatureUsages(scratch))
            return Array.Empty<string>();
        var names = new string[scratch.Count];
        for (int i = 0; i < names.Length; i++)
            names[i] = scratch[i].name;
        return names;
    }

    internal static void LogDevice(string role, InputDevice device, string[] usages)
    {
        var sb = new StringBuilder();
        sb.Append("[xr.input] ").Append(role).Append(": ").Append(device.name);
        sb.Append(" (").Append(device.characteristics).Append(") usages: ");
        sb.Append(string.Join(", ", usages));
        Plugin.Log.LogInfo(sb.ToString());
    }

    /// <summary>First valid device with all of <paramref name="wanted"/>, preferring ones that also have
    /// <paramref name="prefer"/> and skipping ones with <paramref name="exclude"/>.</summary>
    internal static InputDevice Pick(
        List<InputDevice> found,
        InputDeviceCharacteristics wanted,
        InputDeviceCharacteristics prefer = InputDeviceCharacteristics.None,
        InputDeviceCharacteristics exclude = InputDeviceCharacteristics.None
    )
    {
        found.Clear();
        InputDevices.GetDevicesWithCharacteristics(wanted, found);
        InputDevice best = default;
        foreach (var d in found)
        {
            if (!d.isValid || (d.characteristics & exclude) != 0)
                continue;
            if (prefer != 0 && (d.characteristics & prefer) == prefer)
                return d;
            if (!best.isValid)
                best = d;
        }
        return best;
    }

    /// <summary>One device's share of <see cref="VRInput"/>. Each keeps its own back-off
    /// (<see cref="XRInputSampler.Read(DeviceReader, float, float)"/>), so a device that throws leaves the healthy ones
    /// read every frame.</summary>
    internal abstract class DeviceReader
    {
        public readonly RetryBackoff Backoff = new();

        /// <summary>Find the device again before the next read: the devices changed, or the last read threw.</summary>
        public bool Dirty = true;

        /// <summary>The device, for logs.</summary>
        public abstract string Role { get; }

        public abstract void Acquire(List<InputDevice> found);

        public abstract void Read(float dt);

        /// <summary>This device's share while it cannot be read: untracked, nothing pressed.</summary>
        public abstract void Blank();

        /// <summary>The devices changed: find it again and read at once, in the same failure run.</summary>
        public void Reacquire()
        {
            Dirty = true;
            Backoff.Retry();
        }

        /// <summary>VR is off: nothing read, the device found again at the next start, and any failure run over, so
        /// the next session's first failure logs in full (<see cref="RetryBackoff.Reset"/>).</summary>
        public virtual void Stop()
        {
            Blank();
            Dirty = true;
            Backoff.Reset();
        }
    }

    private sealed class HeadReader : DeviceReader
    {
        private readonly List<InputFeatureUsage> scratch = new();
        private InputDevice device;
        private Usage<Vector3> position;
        private Usage<Quaternion> rotation;
        private Usage<bool> isTracked;

        public override string Role => "head";

        public string Name => device.isValid ? device.name : "none";

        public InputDevice Device => device;

        public override void Acquire(List<InputDevice> found)
        {
            // OpenXR's eye-gaze device is HeadMounted too (EyeGazeInteraction.cs:167); the HMD wins, and a headset
            // that reports EyeTracking itself still gets picked.
            var d = Pick(
                found,
                InputDeviceCharacteristics.HeadMounted,
                exclude: InputDeviceCharacteristics.EyeTracking
            );
            if (!d.isValid)
                d = Pick(found, InputDeviceCharacteristics.HeadMounted);
            if (d == device && d.isValid)
                return;
            // Cleared first and set once looked up: a lookup that threw leaves no device, so the retry looks again.
            device = default;
            if (d.isValid)
            {
                var names = UsageNames(d, scratch);
                LogDevice("head", d, names);
                position = Usage<Vector3>.Find(names, "CenterEyePosition", "DevicePosition");
                rotation = Usage<Quaternion>.Find(names, "CenterEyeRotation", "DeviceRotation");
                isTracked = Usage<bool>.Find(names, "IsTracked");
            }
            device = d;
        }

        public override void Read(float dt)
        {
            if (!device.isValid)
            {
                VRInput.HeadTracked = false;
                return;
            }
            bool tracked =
                !isTracked.Has || (device.TryGetFeatureValue(isTracked.Value, out bool t) && t);
            if (position.Has && device.TryGetFeatureValue(position.Value, out Vector3 p))
                VRInput.HeadPosition = p;
            else
                tracked = false;
            if (rotation.Has && device.TryGetFeatureValue(rotation.Value, out Quaternion q))
                VRInput.HeadRotation = q;
            else
                tracked = false;
            VRInput.HeadTracked = tracked;
            SampledHeadPosition = VRInput.HeadPosition;
            SampledHeadRotation = VRInput.HeadRotation;
        }

        public override void Blank() => VRInput.HeadTracked = false;
    }

    /// <summary>OpenXR's eye-gaze device (XR_EXT_eye_gaze_interaction), when the runtime offers one.</summary>
    private sealed class GazeReader : DeviceReader
    {
        private readonly List<InputFeatureUsage> scratch = new();
        private InputDevice device;
        private Usage<Quaternion> rotation;
        private Usage<bool> isTracked;
        private Usage<InputTrackingState> state;

        public override string Role => "eye gaze";

        public override void Acquire(List<InputDevice> found)
        {
            var d = Pick(found, InputDeviceCharacteristics.EyeTracking);
            if (d == device && d.isValid)
                return;
            device = default;
            if (d.isValid)
            {
                var names = UsageNames(d, scratch);
                LogDevice("eye gaze", d, names);
                // gazeRotation only (EyeGazeInteraction.cs EyeTrackingUsages): a headset reporting EyeTracking has
                // DeviceRotation too, which is the head pose and would pin the pupils straight ahead.
                rotation = Usage<Quaternion>.Find(names, "gazeRotation");
                isTracked = Usage<bool>.Find(names, "IsTracked");
                state = Usage<InputTrackingState>.Find(names, "TrackingState");
            }
            device = d;
        }

        public override void Read(float dt)
        {
            if (
                device.isValid
                && rotation.Has
                && device.TryGetFeatureValue(rotation.Value, out Quaternion q)
                && (!isTracked.Has || (device.TryGetFeatureValue(isTracked.Value, out bool t) && t))
                && (
                    !state.Has
                    || (
                        device.TryGetFeatureValue(state.Value, out InputTrackingState s)
                        && (s & InputTrackingState.Rotation) != 0
                    )
                )
            )
            {
                VRInput.GazeRotation = q;
                VRInput.GazeTracked = true;
            }
            else
                VRInput.GazeTracked = false;
        }

        public override void Blank() => VRInput.GazeTracked = false;
    }

    /// <summary>A usage looked up by name on one device; <see cref="Has"/> is false when the device lacks it.</summary>
    internal struct Usage<T>
        where T : struct
    {
        public bool Has;
        public InputFeatureUsage<T> Value;

        public static Usage<T> Find(string[] names, params string[] candidates)
        {
            var name = XRUsageNames.Find(names, candidates);
            return name == null
                ? default
                : new Usage<T> { Has = true, Value = new InputFeatureUsage<T>(name) };
        }
    }

    internal static NVector2 N(Vector2 v) => new(v.x, v.y);
}
