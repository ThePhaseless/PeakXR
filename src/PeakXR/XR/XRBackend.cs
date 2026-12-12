using System;
using System.Runtime.CompilerServices;
using PeakXR.Core;
using PeakXR.VR;

namespace PeakXR.XR;

/// <summary>Options the bootstrap passes to a backend, in plain types so this file never touches the
/// XR packages.</summary>
sealed class XRStartOptions
{
    /// <summary>0 = none, 1 = 16-bit, 2 = 24-bit (OpenXRSettings.DepthSubmissionMode order).</summary>
    public int DepthSubmission;
    public bool UseRuntimePredictedTime;

    /// <summary>Enable the OpenXR foveation feature (Render.Foveation above 0 at start).</summary>
    public bool Foveation;
}

/// <summary>
/// One XR provider (OpenXR or OpenVR). Concrete backends live in their own files and are the only
/// code that names types from the XR packages; this base and <see cref="XRBackends"/> do not, so a
/// missing RuntimeDeps DLL surfaces as a catchable exception from <see cref="XRBackends.Create"/>
/// instead of breaking the plugin assembly.
/// </summary>
abstract class XRBackend
{
    public abstract VRRuntime Runtime { get; }

    /// <summary>Creates the XR Management objects and the loader and initializes it (synchronous).</summary>
    public abstract bool Initialize(XRStartOptions options);

    /// <summary>Starts the display and input subsystems.</summary>
    public abstract void StartSubsystems();

    /// <summary>Stops subsystems and deinitializes the loader. Safe to call more than once.</summary>
    public abstract void Shutdown();

    /// <summary>Called once the display runs: provider-specific settings that only apply while running.</summary>
    public virtual void OnRunning() { }

    /// <summary>One line for the log: runtime name and version where the provider exposes them.</summary>
    public virtual string Describe() => Runtime.ToString();

    /// <summary>The runtime reports a frame of ours presented or shown, for the crash guard; <paramref name="signal"/>
    /// says what was read, for the log.</summary>
    public virtual bool FramesShown(out string signal)
    {
        signal = "no frame report from this runtime";
        return false;
    }
}

/// <summary>Factory that keeps every XR-typed constructor behind a non-inlined call.</summary>
static class XRBackends
{
    /// <summary>Returns null when this build has no such backend; throws when its DLLs are missing.</summary>
    public static XRBackend Create(VRRuntime runtime) =>
        runtime switch
        {
            VRRuntime.OpenXR => CreateOpenXR(),
            VRRuntime.OpenVR => CreateOpenVR(),
            _ => null,
        };

    [MethodImpl(MethodImplOptions.NoInlining)]
    static XRBackend CreateOpenXR()
    {
#if PEAKXR_OPENXR
        return new OpenXRBackend();
#else
        Plugin.Log.LogWarning(
            "[xr.bootstrap] This build has no OpenXR backend (built without `mise run deps`)"
        );
        return null;
#endif
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static XRBackend CreateOpenVR()
    {
#if PEAKXR_OPENVR
        return new OpenVRBackend();
#else
        Plugin.Log.LogWarning(
            "[xr.bootstrap] This build has no OpenVR backend (built without `mise run deps`)"
        );
        return null;
#endif
    }

    /// <summary>Assemblies a backend needs, in load order.</summary>
    public static string[] RequiredAssemblies(VRRuntime runtime) =>
        runtime switch
        {
            VRRuntime.OpenXR => [XRAssemblyLoader.Management, XRAssemblyLoader.OpenXR],
            VRRuntime.OpenVR => [XRAssemblyLoader.Management, XRAssemblyLoader.OpenVR],
            _ => Array.Empty<string>(),
        };
}

/// <summary>
/// Session state reported by the provider, written from the backends and read by the bootstrap
/// driver. Plain fields so readers never touch XR types.
/// </summary>
static class XRSessionState
{
    /// <summary>Latest OpenXR XrSessionState (1 idle .. 5 focused .. 8 exiting), 0 when unknown.</summary>
    public static int OpenXRState;

    /// <summary>Set when the runtime asked the app to quit or lost the instance.</summary>
    public static bool ExitRequested;

    /// <summary>OpenVR: dashboard open or another app holds input focus.</summary>
    public static bool OpenVRFocusLost;

    /// <summary>OpenVR: the headset is idle (proximity sensor off: user interaction ended, or SteamVR standby), the
    /// closest OpenVR has to an OpenXR session that is not shown.</summary>
    public static bool OpenVRIdle;

    /// <summary>The headset has a wear sensor. Without one Unity's OpenXR provider reads <c>userPresence</c> as true all
    /// the time (UnityOpenXR.dll 1.16.1, the getter behind <c>NativeConfig_GetUserPresence</c>), so "worn" proves
    /// nothing (<see cref="XRBootstrapDriver.KnownWorn"/>).</summary>
    public static bool WearSensor;

    /// <summary>Recenters from the SteamVR or headset menu (#341), on their way to <c>VRRig.Recenter</c>. Not
    /// <c>XRInputSubsystem.trackingOriginUpdated</c>: that one follows PeakXR's own choice of origin mode, and neither
    /// provider raises it when the runtime moves the space it already tracks in.</summary>
    public static readonly RuntimeRecenter Recenter = new();

    public static void Reset()
    {
        WearSensor = false;
        OpenXRState = 0;
        ExitRequested = false;
        OpenVRFocusLost = false;
        OpenVRIdle = false;
    }
}
