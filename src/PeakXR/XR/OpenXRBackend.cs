#if PEAKXR_OPENXR
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using PeakXR.Core;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;
using UnityEngine.XR.OpenXR.Features.Interactions;
using UnityEngine.XR.OpenXR.NativeTypes;

namespace PeakXR.XR;

/// <summary>
/// Unity OpenXR provider, configured entirely in code (docs/research/stack.md sections 3-6):
/// MultiPass (the game's shaders have no stereo variants); the Legacy foveation API unless Render.Foveation is
/// above 0 at start, then SRPFoveation plus Unity's FoveatedRenderingFeature (URP needs no shader variant for VRS:
/// the NonUniformRaster keyword is only set when caps include it); depth submission and runtime predicted time set
/// explicitly so an OpenXR package update cannot change them; every controller interaction profile the package
/// ships plus PeakXR's Steam Frame profile, and the eye-gaze profile (<see cref="VRInput.GazeRotation"/>). No composition-layer features: wineopenxr mis-sizes any layer after
/// the projection layer.
/// </summary>
sealed class OpenXRBackend : ManagedXRBackend
{
    /// <summary>Interaction profiles to enable and the OpenXR extension each one needs ("" = core).
    /// The package's editor attribute normally fills the extension string; in a player we must.
    /// Pico has no profile in this OpenXR package version, so it is not listed.</summary>
    static readonly (Type Type, string Name, string Extension)[] Profiles =
    [
        (
            typeof(SteamFrameControllerProfile),
            "Steam Frame Controller Profile",
            SteamFrameControllerProfile.Extension + " " + SteamFrameControllerProfile.PalmExtension
        ),
        (typeof(ValveIndexControllerProfile), "Valve Index Controller Profile", ""),
        (typeof(OculusTouchControllerProfile), "Oculus Touch Controller Profile", ""),
        (
            typeof(MetaQuestTouchPlusControllerProfile),
            "Meta Quest Touch Plus Controller Profile",
            "XR_META_touch_controller_plus"
        ),
        (
            typeof(MetaQuestTouchProControllerProfile),
            "Meta Quest Touch Pro Controller Profile",
            "XR_FB_touch_controller_pro"
        ),
        (typeof(HTCViveControllerProfile), "HTC Vive Controller Profile", ""),
        (
            typeof(HPReverbG2ControllerProfile),
            "HP Reverb G2 Controller Profile",
            "XR_EXT_hp_mixed_reality_controller"
        ),
        (typeof(MicrosoftMotionControllerProfile), "Microsoft Motion Controller Profile", ""),
        (typeof(KHRSimpleControllerProfile), "Khronos Simple Controller Profile", ""),
        (
            typeof(EyeGazeInteraction),
            "Eye Gaze Interaction Profile",
            EyeGazeInteraction.extensionString
        ),
    ];

    /// <summary>FoveatedRenderingFeature's extension string (its editor attribute, Unity OpenXR 1.16.1
    /// Runtime/Features/FoveatedRenderingFeature.cs), which a player must fill in itself. SteamVR offers the FB/META
    /// ones (partner.steamgames.com/doc/steamhardware/steamframe/engines/custom); the loader only requests each
    /// one, so a missing extension never fails the start (OpenXRLoader.cs:591-599).</summary>
    const string FoveationExtensions =
        "XR_UNITY_foveation XR_FB_foveation XR_FB_foveation_configuration XR_FB_swapchain_update_state "
        + "XR_FB_foveation_vulkan XR_META_foveation_eye_tracked XR_META_vulkan_swapchain_create_info";

    /// <summary>The foveation feature CreateLoader built, or null when Render.Foveation was 0 at start.</summary>
    static OpenXRFeature foveationFeature;

    public override VRRuntime Runtime => VRRuntime.OpenXR;

    public override void Shutdown()
    {
        base.Shutdown();
        foveationFeature = null;
        // OpenXR may have queued a delayed restart (restart or get-system loop) that later deinitializes whatever
        // XRGeneralSettings.Manager is then, the OpenVR fallback included. Its coroutines die with their object
        // (OpenXRRestarter.cs:87); the package recreates it on the next OpenXR start.
        var restarter = GameObject.Find("~oxrestarter");
        if (restarter != null)
            UnityEngine.Object.Destroy(restarter);
    }

    protected override XRLoader CreateLoader(XRStartOptions options)
    {
        // Settings API: https://docs.unity3d.com/Packages/com.unity.xr.openxr@1.16/api/UnityEngine.XR.OpenXR.OpenXRSettings.html
        // Awake of a new OpenXRSettings registers it as OpenXRSettings.Instance in a player build.
        var settings = ScriptableObject.CreateInstance<OpenXRSettings>();
        settings.renderMode = OpenXRSettings.RenderMode.MultiPass;
        settings.depthSubmissionMode = (OpenXRSettings.DepthSubmissionMode)
            Math.Max(0, Math.Min(2, options.DepthSubmission));
        settings.useOpenXRPredictedTime = options.UseRuntimePredictedTime;
        // Opt-in only: the feature hooks xrGetInstanceProcAddr, which default users (and wineopenxr) never see.
        settings.foveatedRenderingApi = options.Foveation
            ? OpenXRSettings.BackendFovationApi.SRPFoveation
            : OpenXRSettings.BackendFovationApi.Legacy;
        settings.latencyOptimization = OpenXRSettings.LatencyOptimization.PrioritizeRendering;

        // #213: -peakxr-controller-profile suggests one profile only, so SteamVR remaps other controllers to it.
        var forced = ForcedControllerProfile.Parse(Environment.GetCommandLineArgs(), out var err);
        if (err != null)
            Plugin.Log.LogWarning($"[xr.bootstrap] {err}; suggesting every profile");
        var features = new List<OpenXRFeature>();
        var priority = 0;
        foreach (var (type, name, extension) in Profiles)
        {
            // The forced profile replaces only the controllers: eye gaze (#303) stays.
            if (
                forced != null
                && name != forced.OpenXRFeature
                && type != typeof(EyeGazeInteraction)
            )
                continue;
            features.Add(
                MakeFeature(
                    type,
                    name,
                    "com.thephaseless.peakxr." + type.Name,
                    extension,
                    priority++
                )
            );
        }
        int profiles = priority;
        foveationFeature = null;
        if (options.Foveation)
        {
            foveationFeature = MakeFeature(
                typeof(FoveatedRenderingFeature),
                "Foveated Rendering",
                FoveatedRenderingFeature.featureId,
                FoveationExtensions,
                priority
            );
            features.Add(foveationFeature);
        }
        features.Add(
            MakeFeature(
                typeof(PeakXRSessionFeature),
                "PeakXR Session State",
                "com.thephaseless.peakxr.session",
                "",
                1000
            )
        );
        SetInternal(settings, "features", features.ToArray());

        // Leave the game running flat when the runtime closes (SteamVR quit, headset unplugged):
        // the bootstrap driver notices the display stopping and deactivates VR.
        OpenXRRuntime.wantsToQuit -= RefuseQuit;
        OpenXRRuntime.wantsToQuit += RefuseQuit;

        Plugin.Log.LogInfo(
            $"[xr.bootstrap] OpenXR settings: renderMode={settings.renderMode}, depthSubmission={settings.depthSubmissionMode}, "
                + $"predictedTime={settings.useOpenXRPredictedTime}, foveation={settings.foveatedRenderingApi}, "
                + $"profiles={profiles}, compositionLayers=none, foveationFeature={(options.Foveation ? "on" : "off")}"
        );
        if (forced != null)
            Plugin.Log.LogInfo(
                $"[xr.bootstrap] controller profile forced: {forced.Name} (only {forced.OpenXRFeature} suggested; SteamVR remaps other controllers to it)"
            );
        return ScriptableObject.CreateInstance<OpenXRLoader>();
    }

    static bool RefuseQuit()
    {
        Plugin.Log.LogWarning(
            "[xr.bootstrap] OpenXR runtime asked the game to quit; continuing without VR"
        );
        XRSessionState.ExitRequested = true;
        return false;
    }

    static OpenXRFeature MakeFeature(
        Type type,
        string name,
        string id,
        string extension,
        int priority
    )
    {
        var feature = (OpenXRFeature)ScriptableObject.CreateInstance(type);
        SetInternal(feature, "nameUi", name);
        SetInternal(feature, "featureIdInternal", id);
        SetInternal(feature, "openxrExtensionStrings", extension);
        SetInternal(feature, "company", "PeakXR");
        SetInternal(feature, "version", "1.0.0");
        SetInternal(feature, "priority", priority);
        feature.enabled = true;
        return feature;
    }

    public override void OnRunning()
    {
        // enabled turns false when the feature's OnInstanceCreate failed (OpenXRFeature.cs:55).
        XRRuntimeInfo.FoveationFeature = foveationFeature != null && foveationFeature.enabled;
        // Missing extensions only disable their profile; list what the runtime offers and what it gave us, so a
        // Steam Frame log shows whether SteamVR (or wineopenxr) offers the Frame profile and foveation.
        try
        {
            XRRuntimeInfo.FbFoveation = OpenXRRuntime.IsExtensionEnabled("XR_FB_foveation");
            XRRuntimeInfo.GazeExtension = OpenXRRuntime.IsExtensionEnabled(
                "XR_META_foveation_eye_tracked"
            );
            Plugin.Log.LogInfo(
                $"[xr.bootstrap] OpenXR extensions available: {string.Join(" ", OpenXRRuntime.GetAvailableExtensions())}"
            );
            Plugin.Log.LogInfo(
                $"[xr.bootstrap] OpenXR extensions enabled: {string.Join(" ", OpenXRRuntime.GetEnabledExtensions())}"
            );
            Plugin.Log.LogInfo(
                $"[xr.bootstrap] Steam Frame controller profile: {SteamFrameControllerProfile.Extension} "
                    + (
                        OpenXRRuntime.IsExtensionEnabled(SteamFrameControllerProfile.Extension)
                            ? "enabled"
                            : "not offered"
                    )
            );
            Plugin.Log.LogInfo(
                $"[xr.bootstrap] Eye gaze: {EyeGazeInteraction.extensionString} "
                    + (
                        OpenXRRuntime.IsExtensionEnabled(EyeGazeInteraction.extensionString)
                            ? "enabled"
                            : "not offered"
                    )
            );
            if (XRRuntimeInfo.FoveationFeature)
                LogFoveation();
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"[xr.bootstrap] Could not list OpenXR extensions: {e.Message}");
        }
    }

    /// <summary>Legacy mode (FoveatedRenderingFeature.OnInstanceCreate sets it when
    /// <c>GraphicsSettings.defaultRenderPipeline</c> is null) means SRP foveation will not run, so the log shows it with
    /// both pipelines and the foveation extensions.</summary>
    static void LogFoveation()
    {
        string legacy;
        try
        {
            var get = typeof(FoveatedRenderingFeature).GetMethod(
                "Internal_Unity_GetUseFoveatedRenderingLegacyMode",
                BindingFlags.NonPublic | BindingFlags.Static
            );
            legacy = get == null ? "unknown" : get.Invoke(null, null).ToString();
        }
        catch (Exception e)
        {
            legacy = $"unknown ({e.GetBaseException().Message})";
        }
        var defaultPipeline = GraphicsSettings.defaultRenderPipeline;
        var currentPipeline = GraphicsSettings.currentRenderPipeline;
        Plugin.Log.LogInfo(
            $"[xr.bootstrap] OpenXR foveation: legacy mode {legacy}, "
                + $"default pipeline {(defaultPipeline == null ? "null" : defaultPipeline.name)}, "
                + $"current pipeline {(currentPipeline == null ? "null" : currentPipeline.name)}, "
                + $"XR_FB_foveation {OpenXRRuntime.IsExtensionEnabled("XR_FB_foveation")}, "
                + $"XR_FB_foveation_vulkan {OpenXRRuntime.IsExtensionEnabled("XR_FB_foveation_vulkan")}, "
                + $"XR_FB_swapchain_update_state {OpenXRRuntime.IsExtensionEnabled("XR_FB_swapchain_update_state")}, "
                + $"XR_META_foveation_eye_tracked {OpenXRRuntime.IsExtensionEnabled("XR_META_foveation_eye_tracked")}, "
                + $"XR_META_vulkan_swapchain_create_info {OpenXRRuntime.IsExtensionEnabled("XR_META_vulkan_swapchain_create_info")}"
        );
    }

    /// <summary>Unity's OpenXR provider (UnityOpenXR.dll 1.16.1) registers no frame present count stat, only dropped
    /// frames, GPU times and motion-to-photon, so the session state is the signal: VISIBLE or FOCUSED means the
    /// runtime shows the app to the user (OpenXR spec, XrSessionState).</summary>
    public override bool FramesShown(out string signal)
    {
        int state = XRSessionState.OpenXRState;
        signal = "OpenXR session " + Core.XRFocus.Name(state);
        return Core.XRStartGuard.OpenXRShown(state);
    }

    public override string Describe()
    {
        try
        {
            return $"OpenXR runtime '{OpenXRRuntime.name}' {OpenXRRuntime.version}, API {OpenXRRuntime.apiVersion}, plugin {OpenXRRuntime.pluginVersion}";
        }
        catch (Exception e)
        {
            return $"OpenXR (runtime info unavailable: {e.Message})";
        }
    }
}

/// <summary>
/// Hidden OpenXR feature whose only job is to report session state changes (focus loss when the
/// runtime dashboard opens, exit and loss events) to <see cref="XRSessionState"/>. Callbacks:
/// https://docs.unity3d.com/Packages/com.unity.xr.openxr@1.16/api/UnityEngine.XR.OpenXR.Features.OpenXRFeature.html
/// </summary>
sealed class PeakXRSessionFeature : OpenXRFeature
{
    // XrSessionState values: https://registry.khronos.org/OpenXR/specs/1.1/man/html/XrSessionState.html
    const int Exiting = 8;
    const int LossPending = 7;

    protected override void OnSessionStateChange(int oldState, int newState)
    {
        // Every transition, so a log taken after a headset-off shows what the runtime did (Player.log is overwritten
        // by the next launch; LogOutput.log and the bug report's ring keep this).
        Plugin.Log.LogInfo(
            $"[xr.bootstrap] OpenXR session {Core.XRFocus.Name(oldState)} -> {Core.XRFocus.Name(newState)}"
        );
        XRSessionState.OpenXRState = newState;
        if (newState is Exiting or LossPending)
            XRSessionState.ExitRequested = true;
    }

    protected override void OnInstanceLossPending(ulong xrInstance)
    {
        Plugin.Log.LogWarning("[xr.bootstrap] OpenXR instance loss pending");
        XRSessionState.ExitRequested = true;
    }

    // The provider's own lifecycle calls (xrBeginSession, xrEndSession, xrDestroySession), logged so a headset-off log
    // shows which ran and in what order against the state changes above.
    protected override void OnSessionBegin(ulong xrSession)
    {
        Plugin.Log.LogInfo("[xr.bootstrap] OpenXR session begun");
        XRSessionState.ExitRequested = false;
        ListenForEvents();
        // Before the first headset frame, also after a runtime restart (#316). Inside the loader's native callback:
        // a throw would skip the other features and unwind into native code.
        try
        {
            Render.RenderDriver.PresetForSession();
        }
        catch (Exception e)
        {
            Plugin.Log.LogError($"[xr.bootstrap] render scale preset failed: {e}");
        }
    }

    /// <summary>Byte offset of <c>referenceSpaceType</c> in XrEventDataReferenceSpaceChangePending (64-bit: type,
    /// next, session), which the package has no struct for. UnityOpenXR.dll reads it there too.</summary>
    const int SpaceTypeOffset = 24;

#pragma warning disable S6640 // the package hands its events over as pointers
    static readonly unsafe XrPollEventCallback SpaceChanged = OnSpaceChanged;
    static readonly unsafe XrPollEventCallback PresenceChanged = OnPresenceChanged;

    static unsafe void OnSpaceChanged(XrEventDataBaseHeader* data)
    {
        int space = Marshal.ReadInt32((IntPtr)data, SpaceTypeOffset);
        bool recenter = Core.RuntimeRecenter.Recenters(space);
        if (recenter)
            XRSessionState.Recenter.Signal(Time.unscaledTime);
        Plugin.Log.LogInfo(
            $"[xr.bootstrap] OpenXR reference space {space} moved{(recenter ? ": recenter from the headset's menu" : "")}"
        );
    }

    /// <summary>A runtime with a wear sensor sends this at every session begin (XR_EXT_user_presence); one without has
    /// nothing to send.</summary>
    static unsafe void OnPresenceChanged(XrEventDataBaseHeader* data) =>
        XRSessionState.WearSensor = true;
#pragma warning restore S6640

    /// <summary>Two runtime events no provider API passes on. At every session begin, since the loader drops its
    /// subscribers when it shuts down (PollEventRouter.ClearAllState); subscribing twice does nothing.</summary>
    static void ListenForEvents()
    {
        // In a native callback, as OnSessionBegin is.
        try
        {
            PollEventRouter.TrySubscribeToEventType(
                XrStructureType.EventDataReferenceSpaceChangePending,
                SpaceChanged
            );
            PollEventRouter.TrySubscribeToEventType(
                XrStructureType.EventDataUserPresenceChangedEXT,
                PresenceChanged
            );
        }
        catch (Exception e)
        {
            Plugin.Log.LogError(
                $"[xr.bootstrap] OpenXR events unavailable, a recenter from the headset's menu goes unseen: {e}"
            );
        }
    }

    protected override void OnSessionEnd(ulong xrSession) =>
        Plugin.Log.LogInfo("[xr.bootstrap] OpenXR session ended");

    protected override void OnSessionLossPending(ulong xrSession) =>
        Plugin.Log.LogWarning("[xr.bootstrap] OpenXR session loss pending");

    protected override void OnSessionDestroy(ulong xrSession) =>
        Plugin.Log.LogInfo("[xr.bootstrap] OpenXR session destroyed");

    protected override void OnSubsystemStop()
    {
        Plugin.Log.LogInfo("[xr.bootstrap] OpenXR subsystems stopping");
        try
        {
            Render.RenderDriver.UndoPreset();
        }
        catch (Exception e)
        {
            Plugin.Log.LogError($"[xr.bootstrap] render scale preset undo failed: {e}");
        }
    }
}
#endif
