using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using PeakXR.Core;
using PeakXR.Render;
using PeakXR.VR;
using PeakXR.XRInput;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;

namespace PeakXR.XR;

/// <summary>Engine-level XR objects of the running session, for other features (plain UnityEngine.XR
/// types only, never package types).</summary>
static class XRRuntimeInfo
{
    /// <summary>The running display, or null. A subsystem is a plain object: once OpenXR shuts down the reference stays
    /// set and every native call on it throws, and only <c>running</c> stays safe (#135).</summary>
    public static XRDisplaySubsystem Display
    {
        get => display != null && display.running ? display : null;
        set => display = value;
    }

    static XRDisplaySubsystem display;
    public static XRInputSubsystem Input;

    /// <summary>True when the tracking space has its origin on the floor (eye height is measurable).</summary>
    public static bool FloorTracking;

    /// <summary>The running runtime's name and version (<c>XRBackend.Describe</c>), for bug reports.</summary>
    public static string Description = "none";

    /// <summary>The OpenXR foveation feature was loaded and initialized at VR start (Render.Foveation above 0).</summary>
    public static bool FoveationFeature;

    /// <summary>The runtime enabled XR_FB_foveation (the swapchain foveation path, not Unity's compute fallback).</summary>
    public static bool FbFoveation;

    /// <summary>The runtime enabled XR_META_foveation_eye_tracked (gaze-driven foveation on Vulkan).</summary>
    public static bool GazeExtension;
}

/// <summary>
/// Runs the start sequence one frame after load (XR Management needs the graphics device ready),
/// then watches the session: display running, runtime focus, devices connecting.
/// </summary>
sealed class XRBootstrapDriver : MonoBehaviour
{
    const string Tag = "[xr.bootstrap]";

    readonly List<XRDisplaySubsystem> displays = new();
    readonly List<XRInputSubsystem> inputs = new();
    XRBackend backend;
    bool started;
    bool lastFocus = true;

    /// <summary>This launch's crash guard is written and not yet cleared (<see cref="XRStartSentinel"/>).</summary>
    bool guarded;

    /// <summary>The first runtime result code the Unity log showed during the current runtime's init
    /// (<see cref="XRStartFailure.ErrorCode"/>); written from any thread.</summary>
    string initError;

    IEnumerator Start()
    {
        yield return null;
        LogDescriptors();
        WarnGraphicsApi();

        var order = new List<VRRuntime> { VRSession.Requested };
        if (VRSession.Requested == VRRuntime.OpenXR && BootstrapFeature.FallbackToOpenVR.Value)
        {
            if (HasDescriptor("OpenVR Display"))
                order.Add(VRRuntime.OpenVR);
            else
                Plugin.Log.LogInfo(
                    $"{Tag} OpenVR fallback not registered by the preloader; no fallback after OpenXR"
                );
        }

        var failures = new List<KeyValuePair<string, string>>();
        foreach (var runtime in order)
        {
            // Flags a failed runtime set (an exit request) must not carry into the next one.
            XRSessionState.Reset();
            Plugin.Log.LogInfo($"{Tag} Trying {runtime}");
            var candidate = Prepare(runtime);
            if (candidate == null)
            {
                failures.Add(new(runtime.ToString(), "files missing"));
                continue;
            }

            // One crash guard per launch, from the first native init until a runtime runs (or all failed cleanly), so
            // OpenXR failing cleanly and OpenVR then crashing still counts as one crashed start.
            if (!guarded)
            {
                guarded = true;
                XRStartSentinel.Starting();
            }
            // The runtimes report why they failed only as Unity log lines (#152).
            initError = null;
            Application.logMessageReceivedThreaded += CaptureInitError;
            bool up;
            try
            {
                up = TryInitialize(candidate) && TryStartSubsystems(candidate);
            }
            finally
            {
                Application.logMessageReceivedThreaded -= CaptureInitError;
            }
            if (!up)
            {
                failures.Add(new(runtime.ToString(), Volatile.Read(ref initError)));
                SafeShutdown(candidate);
                continue;
            }

            var deadline = Time.realtimeSinceStartup + BootstrapFeature.StartTimeout.Value;
            while (FindRunningDisplay() == null && Time.realtimeSinceStartup < deadline)
                yield return null;

            if (FindRunningDisplay() == null)
            {
                Plugin.Log.LogError(
                    $"{Tag} {runtime}: no running XR display after {BootstrapFeature.StartTimeout.Value:0} s "
                        + "(is the headset on and the runtime (SteamVR) started?)"
                );
                failures.Add(
                    new(
                        runtime.ToString(),
                        $"no display after {BootstrapFeature.StartTimeout.Value:0} s"
                    )
                );
                SafeShutdown(candidate);
                continue;
            }

            if (!Activate(candidate))
            {
                failures.Add(new(runtime.ToString(), "session setup failed"));
                continue;
            }
            float since = Time.realtimeSinceStartup;
            int frames = 0;
            XRStartGuard.Close close;
            string signal;
            while (
                (
                    close = XRStartGuard.CloseAt(
                        candidate.FramesShown(out signal),
                        frames,
                        Time.realtimeSinceStartup - since
                    )
                ) == XRStartGuard.Close.Open
            )
            {
                yield return null;
                frames++;
            }
            float waited = Time.realtimeSinceStartup - since;
            if (close == XRStartGuard.Close.Shown)
                Plugin.Log.LogInfo(
                    $"{Tag} Crash guard closed: {signal} after {frames} frames ({waited:0.0} s)"
                );
            else
                Plugin.Log.LogWarning(
                    $"{Tag} Crash guard closed after {frames} rendered frames ({waited:0.0} s) without the runtime "
                        + $"reporting a frame shown ({signal}); the process survived the start"
                );
            EndGuard();
            yield break;
        }

        EndGuard();
        VRSession.Running = VRRuntime.Disabled;
        var notice = XRStartFailure.Notice(failures);
        // Only a player who asked for VR gets the modal; a detected headset that then fails stays quiet (#260).
        if (VRSession.Start != XRStartReason.Forced)
        {
            Plugin.Log.LogWarning(
                $"{Tag} the headset was seen at launch but no XR runtime started; VR stays off. Restart the game "
                    + $"once the headset is on. Why: {notice}"
            );
            yield break;
        }
        Plugin.Log.LogError(
            $"{Tag} No XR runtime started; VR stays off and the game runs flat. Title notice: {notice}"
        );
        XRStartSentinel.NoticeNoRuntime(notice);
    }

    void CaptureInitError(string condition, string stackTrace, LogType type)
    {
        var code = XRStartFailure.ErrorCode(condition);
        if (code != null)
            Interlocked.CompareExchange(ref initError, code, null);
    }

    /// <summary>The start came back (a running session's frames reported shown or rendered past the timeout, or
    /// every runtime failed cleanly, or the game quit normally): this launch did not crash.</summary>
    void EndGuard()
    {
        if (!guarded)
            return;
        guarded = false;
        XRStartSentinel.Finished();
    }

    static bool TryStartSubsystems(XRBackend candidate)
    {
        try
        {
            candidate.StartSubsystems();
            return true;
        }
        catch (Exception e)
        {
            Plugin.Log.LogError($"{Tag} {candidate.Runtime}: starting subsystems threw: {e}");
            return false;
        }
    }

    static XRBackend Prepare(VRRuntime runtime)
    {
        foreach (var asm in XRBackends.RequiredAssemblies(runtime))
        {
            if (!XRAssemblyLoader.TryLoad(asm))
            {
                Plugin.Log.LogError($"{Tag} {runtime}: {asm}.dll missing, skipping this runtime");
                return null;
            }
        }
        try
        {
            return XRBackends.Create(runtime);
        }
        catch (Exception e)
        {
            // TypeLoadException / FileNotFoundException when a RuntimeDeps DLL is missing or mismatched.
            Plugin.Log.LogError(
                $"{Tag} {runtime}: backend unavailable: {e.GetBaseException().Message}"
            );
            return null;
        }
    }

    static bool TryInitialize(XRBackend candidate)
    {
        var options = new XRStartOptions
        {
            DepthSubmission = (int)BootstrapFeature.DepthSubmissionEntry.Value,
            // Unity predicts the display time; set explicitly, because the OpenXR package flipped its default in 1.17.
            UseRuntimePredictedTime = false,
            // Load the foveation feature only where Unity can foveate, so Direct3D11 sessions keep the plain loader.
            Foveation =
                FoveationWanted
                && FoveationPolicy.ApiCanFoveate(
                    UnityEngine.SystemInfo.graphicsDeviceType.ToString()
                ),
        };
        try
        {
            if (candidate.Initialize(options))
            {
                Plugin.Log.LogInfo($"{Tag} {candidate.Runtime} loader initialized");
                return true;
            }
            Plugin.Log.LogError(
                $"{Tag} {candidate.Runtime} loader failed to initialize (see the Unity log lines above)"
            );
        }
        catch (Exception e)
        {
            Plugin.Log.LogError(
                $"{Tag} {candidate.Runtime} loader threw during initialization: {e}"
            );
        }
        return false;
    }

    /// <summary>False when <c>Shutdown</c> threw (logged with its stack).</summary>
    static bool SafeShutdown(XRBackend candidate)
    {
        try
        {
            candidate.Shutdown();
            return true;
        }
        catch (Exception e)
        {
            // With the stack: the message alone could not name the line of the exit NRE seen once on OpenVR (#284).
            Plugin.Log.LogWarning(
                UserPath.Redact($"{Tag} {candidate.Runtime} shutdown threw: {e.GetBaseException()}")
            );
            return false;
        }
    }

    /// <summary>False when setting up the running session threw: it is shut down and the game stays flat, never
    /// half on (a running display the rest of the mod does not know about).</summary>
    bool Activate(XRBackend running)
    {
        try
        {
            ActivateSession(running);
            return true;
        }
        catch (Exception e)
        {
            Plugin.Log.LogError(
                $"{Tag} {running.Runtime}: setting up the running session threw, shutting it down: {e}"
            );
            InputDevices.deviceConnected -= OnDeviceConnected;
            started = false;
            backend = null;
            XRRuntimeInfo.Display = null;
            XRRuntimeInfo.Input = null;
            XRRuntimeInfo.Description = "none";
            XRRuntimeInfo.FoveationFeature = false;
            XRRuntimeInfo.FbFoveation = false;
            XRRuntimeInfo.GazeExtension = false;
            VRSession.Running = VRRuntime.Disabled;
            VRSession.SetActive(false);
            SafeShutdown(running);
            return false;
        }
    }

    void ActivateSession(XRBackend running)
    {
        backend = running;
        started = true;
        XRRuntimeInfo.Display = FindRunningDisplay();
        XRRuntimeInfo.Input = FindInput();
        ConfigureTrackingOrigin();
        ConfigureStereo();
        XRRuntimeInfo.FoveationFeature = false;
        XRRuntimeInfo.FbFoveation = false;
        XRRuntimeInfo.GazeExtension = false;
        backend.OnRunning();

        VRSession.Running = backend.Runtime;
        XRRuntimeInfo.Description = backend.Describe();
        Plugin.Log.LogInfo(
            $"{Tag} VR active: {backend.Describe()}; eye texture {XRSettings.eyeTextureWidth}x{XRSettings.eyeTextureHeight}, "
                + $"stereo mode {XRSettings.stereoRenderingMode}, refresh {RefreshRate():0.#} Hz, floor tracking {XRRuntimeInfo.FloorTracking}"
        );

        // Every connected XR device and its input usages, for reports of a button that does not work.
        XRDeviceDump.DumpAll();
        InputDevices.deviceConnected += OnDeviceConnected;
        VRSession.SetActive(true);
    }

    static void ConfigureTrackingOrigin()
    {
        var input = XRRuntimeInfo.Input;
        XRRuntimeInfo.FloorTracking = false;
        if (input == null)
        {
            Plugin.Log.LogWarning($"{Tag} No XR input subsystem; using device-relative tracking");
            return;
        }
        var supported = input.GetSupportedTrackingOriginModes();
        // TrackingOriginModeFlags is a bit set without [Flags] (Unity's XRInputSubsystem API).
#pragma warning disable S3265
        bool floorSupported = (supported & TrackingOriginModeFlags.Floor) != 0;
#pragma warning restore S3265
        if (floorSupported && input.TrySetTrackingOriginMode(TrackingOriginModeFlags.Floor))
            XRRuntimeInfo.FloorTracking = true;
        else
            Plugin.Log.LogWarning(
                $"{Tag} Floor tracking unavailable (supported: {supported}); eye height comes from the first recenter"
            );
        Plugin.Log.LogInfo($"{Tag} Tracking origin mode: {input.GetTrackingOriginMode()}");
    }

    static void ConfigureStereo()
    {
        // The game build has no XR occlusion-mesh or mirror shaders (stripped by URP, stack.md section 4):
        // keep URP's visibility and occlusion mesh draws off and let rig.camera draw the desktop mirror itself.
        // Render.HiddenAreaMask draws the runtime's occlusion mesh with a shader the build has, so the mesh is
        // asked for only while it is on. API:
        // https://docs.unity3d.com/Packages/com.unity.render-pipelines.core@17.0/api/UnityEngine.Rendering.XRSRPSettings.html
        // and https://docs.unity3d.com/6000.3/Documentation/ScriptReference/XR.XRSettings.html
        XRSRPSettings.useVisibilityMesh = false;
        XRSRPSettings.occlusionMeshScale = 0f;
        XRSRPSettings.mirrorViewMode = XRMirrorViewBlitMode.None;
        HiddenAreaMask.ApplyDisplay();
    }

    static void WarnGraphicsApi()
    {
        var api = SystemInfo.graphicsDeviceType;
        var advice = ApiAdvice(api, out var gpu);
        Plugin.Log.LogInfo($"{Tag} Graphics API {api}{(UnderWine ? " (Proton)" : "")}; {gpu}");
        if (advice != null)
            Plugin.Log.LogWarning($"{Tag} {advice}");
    }

    /// <summary>The <see cref="GraphicsAdvice"/> for this GPU and graphics API: NVIDIA and Proton's Wayland driver
    /// change what works under Proton. <paramref name="gpu"/> is what the verdict rests on, for the log.</summary>
    internal static string ApiAdvice(GraphicsDeviceType api, out string gpu)
    {
        int vendor = SystemInfo.graphicsDeviceVendorID;
        string device = SystemInfo.graphicsDeviceName;
        bool wine = UnderWine;
        bool? nvidia = GraphicsAdvice.Nvidia(vendor, device, api.ToString(), wine, out var how);
        bool wayland =
            Environment.GetEnvironmentVariable("PROTON_ENABLE_WAYLAND") is { Length: > 0 } w
            && w != "0";
        string verdict = nvidia switch
        {
            true => "yes",
            false => "no",
            null => "unknown",
        };
        gpu =
            $"GPU vendor 0x{vendor:X4} \"{device}\"; NVIDIA {verdict} ({how}); "
            + $"Proton Wayland driver {(wayland ? "on" : "off")}";
        // Direct3D12 with MSAA above 1 cannot foveate, so the speed advice (-force-d3d11) applies again (#6).
        // shortcut: reads the held count (RenderFixesFeature.EffectiveMsaa), not URP's; differs only under Deferred, which PEAK does not use
        bool foveation =
            FoveationWanted
            && !FoveationPolicy.MsaaBlocks(api.ToString(), RenderFixesFeature.EffectiveMsaa);
        return GraphicsAdvice.For(api.ToString(), wine, nvidia, wayland, foveation);
    }

    /// <summary>Render.Foveation asks for foveation; false when render.fixes did not install.</summary>
    static bool FoveationWanted =>
        FoveationPolicy.Wanted(RenderFixesFeature.Foveation?.Value ?? 0f);

    /// <summary>Wine sets these in every process it runs, Proton included.</summary>
    internal static bool UnderWine =>
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WINEHOMEDIR"))
        || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WINEPREFIX"));

    void Update()
    {
        if (!started)
            return;

        var display = XRRuntimeInfo.Display;
        bool running = display != null && display.running;
        if (!running && VRSession.Active)
        {
            Plugin.Log.LogWarning(
                $"{Tag} XR display stopped ({(XRSessionState.ExitRequested ? "runtime exit" : "unknown reason")}); continuing flat"
            );
            SetFocus(true);
            // A restarted session reads the sensor afresh: only a worn reading of its own can pause it.
            UserPresent = null;
            TakenOff = false;
            XRSessionState.OpenVRIdle = false;
            VRSession.SetActive(false);
        }
        else if (!running)
        {
            // The OpenXR restarter may bring the session back (runtime restarted); pick it up again.
            var again = FindRunningDisplay();
            if (again != null)
            {
                XRRuntimeInfo.Display = again;
                XRRuntimeInfo.Input = FindInput();
                ConfigureTrackingOrigin();
                ConfigureStereo();
                Plugin.Log.LogInfo($"{Tag} XR display running again; VR back on");
                VRSession.SetActive(true);
            }
        }

        if (VRSession.Active)
        {
            TrackPresence();
            SetFocus(ComputeFocus() && !TakenOff);
        }
    }

    /// <summary>The headset's wear sensor (OpenXR XR_EXT_user_presence, which SteamVR offers), null where the runtime
    /// reports none. Logged on change: a runtime may report a headset taken off only here, not as a session state.</summary>
    internal static bool? UserPresent { get; private set; }

    /// <summary>The wear sensor went from worn to not worn and has not read worn since (<see cref="XRFocus.TakenOff"/>):
    /// focus is lost as for a session that stops showing the game, so <c>XR.PauseInputOnFocusLoss</c> holds for a
    /// runtime that reports a headset taken off only here.</summary>
    internal static bool TakenOff { get; private set; }

    /// <summary>Self-test (vr.262): a wear sensor reading in place of the headset's.</summary>
    internal static Func<bool?> SelfTestPresence;

    /// <summary>The wear sensor says the headset is on a head. False for "not worn", for "not known", and for a headset
    /// without the sensor, which reads worn wherever it lies (<see cref="XRSessionState.WearSensor"/>).</summary>
    internal static bool KnownWorn =>
        UserPresent == true && (XRSessionState.WearSensor || SelfTestPresence != null);

    /// <summary>The headset shows the game and has not been taken off: a recenter may read the head. A sensor stuck at
    /// "not worn" counts as on (<see cref="XRFocus.TakenOff"/>), or the recenter would wait for good.</summary>
    internal static bool HeadsetOn => !HeadsetHidden && !TakenOff;

    static void TrackPresence()
    {
        bool? present =
            SelfTestPresence != null ? SelfTestPresence()
            : XRInputSampler.HeadDevice.TryGetFeatureValue(CommonUsages.userPresence, out bool worn)
                ? worn
            : null;
        if (present == UserPresent)
            return;
        TakenOff = XRFocus.TakenOff(TakenOff, UserPresent, present);
        UserPresent = present;
        Plugin.Log.LogInfo(
            $"{Tag} Headset {(present == null ? "wear sensor not reported" : present.Value ? "worn" : "taken off")} ({FocusSource})"
        );
    }

    /// <summary>The headset shows none of the game's frames (<see cref="XRFocus.Hidden"/>): the game paces itself and
    /// the desktop gets a flat view. Under OpenVR the wear sensor counts too, as the runtime's idle report may lag.</summary>
    internal static bool HeadsetHidden =>
        XRFocus.Hidden(
            VRSession.Running == VRRuntime.OpenXR,
            XRSessionState.OpenXRState,
            VRSession.Running == VRRuntime.OpenVR && (XRSessionState.OpenVRIdle || TakenOff)
        );

    static bool ComputeFocus()
    {
        if (VRSession.Running == VRRuntime.OpenVR)
            return !XRSessionState.OpenVRFocusLost && !XRSessionState.OpenVRIdle;
        if (VRSession.Running != VRRuntime.OpenXR)
            return true;
        // VISIBLE (4) means the dashboard or another app has input.
        return XRFocus.Focused(XRSessionState.OpenXRState);
    }

    /// <summary>Why focus is what it is, for the log and the self-test: the OpenXR session state, or OpenVR's flag.</summary>
    internal static string FocusSource =>
        (TakenOff ? "wear sensor off, " : "")
        + (
            VRSession.Running == VRRuntime.OpenXR
                ? "OpenXR " + XRFocus.Name(XRSessionState.OpenXRState)
            : VRSession.Running == VRRuntime.OpenVR
                ? "OpenVR"
                    + (XRSessionState.OpenVRFocusLost ? ": dashboard or another app" : "")
                    + (XRSessionState.OpenVRIdle ? ": headset idle" : "")
            : "no runtime"
        );

    void SetFocus(bool focus)
    {
        if (focus == lastFocus)
            return;
        lastFocus = focus;
        VRSession.HasFocus = focus;
        if (focus)
            VRFade.Clear(this);
        else
            VRFade.Set(this, 0.6f);
        Plugin.Log.LogInfo(
            $"{Tag} Runtime focus {(focus ? "regained" : "lost: input paused")} ({FocusSource})"
        );
    }

    static void OnDeviceConnected(InputDevice device) => XRDeviceDump.Dump(device);

    /// <summary>Shuts the loader down at quit, as XR Management does for the manager it owns
    /// (com.unity.xr.management-4.5.4 Runtime/XRGeneralSettings.cs:87-92). By the time <see cref="OnDestroy"/> runs
    /// at quit, Unity has zeroed the subsystems' native pointers and OpenVR's <c>IntegratedSubsystem.Stop</c> throws a
    /// null reference (#284). The package's own quit hook skips PeakXR's manager, which never went through
    /// <c>InitXRSDK</c>, so this cannot shut it down twice.</summary>
    void Awake() => Application.quitting += OnQuitting;

    void OnQuitting()
    {
        EndGuard();
        InputDevices.deviceConnected -= OnDeviceConnected;
        var running = backend;
        // Cleared first: Update stops watching, so the stopped display does not flip VRSession during the quit.
        backend = null;
        started = false;
        if (running != null && SafeShutdown(running))
            Plugin.Log.LogInfo($"{Tag} {running.Runtime} shut down at quit");
    }

    /// <summary>The fallback for a destroy that is not a quit; at quit <see cref="OnQuitting"/> has already run.</summary>
    void OnDestroy()
    {
        Application.quitting -= OnQuitting;
        EndGuard();
        InputDevices.deviceConnected -= OnDeviceConnected;
        if (backend != null)
            SafeShutdown(backend);
    }

    XRDisplaySubsystem FindRunningDisplay()
    {
        SubsystemManager.GetSubsystems(displays);
        foreach (var d in displays)
            if (d.running)
                return d;
        return null;
    }

    XRInputSubsystem FindInput()
    {
        SubsystemManager.GetSubsystems(inputs);
        foreach (var i in inputs)
            if (i.running)
                return i;
        return inputs.Count > 0 ? inputs[0] : null;
    }

    static float RefreshRate()
    {
        var d = XRRuntimeInfo.Display;
        return d != null && d.TryGetDisplayRefreshRate(out var hz) ? hz : 0f;
    }

    static bool HasDescriptor(string id)
    {
        var list = new List<XRDisplaySubsystemDescriptor>();
        SubsystemManager.GetSubsystemDescriptors(list);
        foreach (var d in list)
            if (d.id == id)
                return true;
        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void LogDescriptors()
    {
        var list = new List<XRDisplaySubsystemDescriptor>();
        SubsystemManager.GetSubsystemDescriptors(list);
        var ids = new List<string>();
        foreach (var d in list)
            ids.Add(d.id);
        Plugin.Log.LogInfo(
            $"{Tag} Requested runtime {VRSession.Requested}; registered XR display providers: [{string.Join(", ", ids)}]"
        );
        if (list.Count == 0)
            Plugin.Log.LogError(
                $"{Tag} No XR display provider is registered: the preloader did not install a UnitySubsystemsManifest (check the PeakXR.Preloader lines above)"
            );
    }
}
