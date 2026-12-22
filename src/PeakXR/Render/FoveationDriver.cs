using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.UI.Menu;
using PeakXR.VR;
using PeakXR.XR;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.XR;

namespace PeakXR.Render;

/// <summary>
/// Sets the headset's foveation level and gaze flag (<c>Render.Foveation</c>, <c>Render.FoveationEyeTracked</c>) on the
/// XR display: level 0..1 and <c>FoveatedRenderingFlags.GazeAllowed</c>, as in Unity OpenXR's foveatedrendering.md. It
/// waits 3 frames after VR starts so the provider has made its swapchains, and applies again when the eye buffers are
/// reallocated (RenderScale, MSAA), since new swapchains may come without the level. While a loading
/// screen shows, the level is 0, so its ring and art stay sharp. URP gets its foveation caps
/// (<c>XRSystem.foveatedRenderingCaps</c>) only while a level above 0 applies: on Direct3D12 with MSAA above 1 Unity
/// refuses foveation in every pass, logging an error each time and running the shading-rate compute inside a render
/// pass, and with level 0 URP would still configure foveation for nothing. URP foveates a
/// pass when its <c>foveatedRenderingInfo</c> is set and caps are not None
/// (<c>ScriptableRenderer.BeginRenderGraphXRRendering</c>), so the log counts those passes once per apply. That proves
/// the plumbing, not the picture: whether the edge is coarser, or the centre is blurred as UUM-96799 saw on Vulkan, and
/// whether the sharp area follows the eyes, only shows in the headset. The display is never touched unless the OpenXR
/// foveation feature loaded at start.
/// </summary>
internal sealed class FoveationDriver : MonoBehaviour
{
    private const string Tag = "[render.fixes]";
    private const int StartDelayFrames = 3;

    /// <summary>Frames between arming the pass read and taking it, so the level set in Update reaches the passes.</summary>
    private const int ReadDelayFrames = 2;

    /// <summary>The level and flags were applied since VR started, for self-test vr.530.</summary>
    internal static bool Applied { get; private set; }

    /// <summary>The mode of the last apply.</summary>
    internal static FoveationMode Mode { get; private set; }

    /// <summary>Why the last apply chose <see cref="Mode"/>.</summary>
    internal static string Why { get; private set; }

    /// <summary>The level the last apply wrote (0 when foveation does not run or a loading screen shows).</summary>
    internal static float SetLevel { get; private set; }

    /// <summary>Render passes seen by the last per-pass read.</summary>
    internal static int PassCount { get; private set; }

    /// <summary>Of <see cref="PassCount"/>, the passes that carry foveation info.</summary>
    internal static int PassesWithInfo { get; private set; }

    /// <summary>The per-pass read ran since the last apply that turned foveation on.</summary>
    internal static bool Reported { get; private set; }

    private int framesToApply;
    private int lastWidth = -1;
    private int lastMsaa = -1;
    private bool lastLoading;
    private FoveatedRenderingCaps wantedCaps;
    private string lastLine;
    private int readAtFrame;
    private bool reading;
    private System.Action<ScriptableRenderContext, List<Camera>> readPasses;

    /// <summary>The current state in one line, for the self-test note.</summary>
    internal static string Report()
    {
        var d = XRRuntimeInfo.Display;
        string display =
            d != null && XRRuntimeInfo.FoveationFeature
                ? $"display level {d.foveatedRenderingLevel:0.00}, flags {d.foveatedRenderingFlags}"
                : "display n/a";
        return $"Render.Foveation {RenderFixesFeature.Foveation.Value:0.00}, eye-tracked {RenderFixesFeature.FoveationEyeTracked.Value}; "
            + $"{Mode}: {Why}; set level {SetLevel:0.00}, {display}; caps {SystemInfo.foveatedRenderingCaps}, "
            + $"api {SystemInfo.graphicsDeviceType}, MSAA {(int)XRSystem.GetDisplayMSAASamples()}x, "
            + $"URP caps {XRSystem.foveatedRenderingCaps}, feature {XRRuntimeInfo.FoveationFeature}, "
            + $"XR_FB_foveation {XRRuntimeInfo.FbFoveation}, XR_META_foveation_eye_tracked {XRRuntimeInfo.GazeExtension}; "
            + (
                Reported
                    ? $"{PassesWithInfo} of {PassCount} passes carry foveation info"
                    : "passes not read"
            );
    }

    private void Awake() => readPasses = ReadPasses;

    private void OnEnable()
    {
        VRSession.Started += OnStarted;
        VRSession.Stopped += OnStopped;
        RenderFixesFeature.Foveation.SettingChanged += OnSettingChanged;
        RenderFixesFeature.FoveationEyeTracked.SettingChanged += OnSettingChanged;
        if (VRSession.Active)
            OnStarted();
    }

    private void OnDisable()
    {
        VRSession.Started -= OnStarted;
        VRSession.Stopped -= OnStopped;
        RenderFixesFeature.Foveation.SettingChanged -= OnSettingChanged;
        RenderFixesFeature.FoveationEyeTracked.SettingChanged -= OnSettingChanged;
        StopReading();
    }

    private void OnStarted()
    {
        framesToApply = StartDelayFrames;
        lastWidth = -1;
        lastMsaa = -1;
        wantedCaps = FoveatedRenderingCaps.None;
        lastLine = null;
        Applied = false;
        Reported = false;
        Why = null;
    }

    private void OnStopped()
    {
        Applied = false;
        Reported = false;
        Mode = FoveationMode.Off;
        Why = null;
        XRSystem.foveatedRenderingCaps = SystemInfo.foveatedRenderingCaps;
        StopReading();
    }

    private void OnSettingChanged(object sender, System.EventArgs e)
    {
        if (Applied)
            Apply("setting changed");
    }

    private void Update()
    {
        if (!VRSession.Active)
            return;
        // URP's XRSystem.Initialize resets the caps whenever a renderer is built; keep ours
        if (XRSystem.foveatedRenderingCaps != wantedCaps)
            XRSystem.foveatedRenderingCaps = wantedCaps;
        // Apply returns without applying while the display is null (a restart swaps it), so retry every frame.
        if (!Applied)
        {
            if (framesToApply > 0)
                framesToApply--;
            else
                Apply("start");
            return;
        }
        int msaa = (int)XRSystem.GetDisplayMSAASamples();
        if (XRSettings.eyeTextureWidth != lastWidth)
            Apply("eye buffers resized");
        else if (msaa != lastMsaa)
            Apply("MSAA changed");
        else if (LoadingSpace.RoomUp != lastLoading)
        {
            // Where foveation does not run the level stays 0: nothing to write or log at each load.
            if (FoveationPolicy.AppliedLevel(Mode, RenderFixesFeature.Foveation.Value, false) > 0f)
                Apply(lastLoading ? "loading screen gone" : "loading screen up");
            else
                lastLoading = LoadingSpace.RoomUp;
        }
    }

    private void Apply(string reason)
    {
        var d = XRRuntimeInfo.Display;
        if (d == null)
            return;
        lastWidth = XRSettings.eyeTextureWidth;
        lastMsaa = (int)XRSystem.GetDisplayMSAASamples();
        lastLoading = LoadingSpace.RoomUp;

        float level = RenderFixesFeature.Foveation.Value;
        bool eyeTracked = RenderFixesFeature.FoveationEyeTracked.Value;
        var api = SystemInfo.graphicsDeviceType.ToString();
        var facts = new FoveationFacts
        {
            Level = level,
            EyeTracked = eyeTracked,
            FeatureOn = XRRuntimeInfo.FoveationFeature,
            Api = api,
            Caps = (int)SystemInfo.foveatedRenderingCaps,
            FbFoveation = XRRuntimeInfo.FbFoveation,
            GazeExtension = XRRuntimeInfo.GazeExtension,
            Msaa = lastMsaa,
        };
        Mode = FoveationPolicy.Decide(facts, out var why);
        Why = why;
        SetLevel = FoveationPolicy.AppliedLevel(Mode, level, lastLoading);
        wantedCaps = SetLevel > 0f ? SystemInfo.foveatedRenderingCaps : FoveatedRenderingCaps.None;
        XRSystem.foveatedRenderingCaps = wantedCaps;

        string readback = "n/a";
        string flags = "n/a";
        if (XRRuntimeInfo.FoveationFeature)
        {
            d.foveatedRenderingLevel = SetLevel;
            d.foveatedRenderingFlags =
                Mode == FoveationMode.Gaze
                    ? XRDisplaySubsystem.FoveatedRenderingFlags.GazeAllowed
                    : XRDisplaySubsystem.FoveatedRenderingFlags.None;
            readback = $"{d.foveatedRenderingLevel:0.00}";
            flags = d.foveatedRenderingFlags.ToString();
        }
        var line =
            $"{Tag} foveation {Mode}: level {SetLevel:0.00} (display reads {readback}), flags {flags}, "
            + $"caps {SystemInfo.foveatedRenderingCaps}, api {api}, MSAA {lastMsaa}x; {Why} ({reason})";
        if (line != lastLine)
        {
            lastLine = line;
            Plugin.Log.LogInfo(line);
        }

        if (SetLevel > 0f)
        {
            Reported = false;
            readAtFrame = Time.frameCount + ReadDelayFrames;
            if (!reading)
            {
                reading = true;
                RenderPipelineManager.beginContextRendering += readPasses;
            }
        }
        else
            StopReading();
        Applied = true;
    }

    /// <summary>Render passes are current only while a frame renders, so they are read here, never from Update.</summary>
    private void ReadPasses(ScriptableRenderContext context, List<Camera> cameras)
    {
        if (Time.frameCount < readAtFrame)
            return;
        var d = XRRuntimeInfo.Display;
        if (d == null)
            return;
        int count = d.GetRenderPassCount();
        // A context without the XR camera has no passes; wait for one that has.
        if (count == 0)
            return;
        int withInfo = 0;
        for (int i = 0; i < count; i++)
        {
            d.GetRenderPass(i, out var pass);
            if (pass.foveatedRenderingInfo != System.IntPtr.Zero)
                withInfo++;
        }
        StopReading();
        PassCount = count;
        PassesWithInfo = withInfo;
        Reported = true;
        string gaze =
            !RenderFixesFeature.FoveationEyeTracked.Value ? "not requested"
            : Mode == FoveationMode.Gaze
                ? "requested; XR_META_foveation_eye_tracked enabled; Vulkan"
            : $"requested, not possible: {Why}";
        Plugin.Log.LogInfo(
            $"{Tag} foveation engaged: {withInfo} of {count} render passes carry foveation info "
                + $"(URP foveates a pass when it is set and caps are not None); gaze {gaze}"
        );
    }

    private void StopReading()
    {
        if (!reading)
            return;
        reading = false;
        RenderPipelineManager.beginContextRendering -= readPasses;
    }
}
