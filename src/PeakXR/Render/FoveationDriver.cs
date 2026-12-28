using PeakXR.Core;
using PeakXR.UI.Menu;
using PeakXR.VR;
using PeakXR.XR;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace PeakXR.Render;

/// <summary>
/// Decides whether and how foveated rendering runs (<see cref="FoveationPolicy"/>, from <c>Render.Foveation</c> and
/// <c>Render.FoveationEyeTracked</c>) and hands the level to <see cref="FoveationImage"/>, which draws with it. It decides
/// 3 frames after VR starts, then again when a setting or the eye buffers' MSAA changes, and logs one line when the
/// outcome differs. While a loading screen shows, the level is 0, so its ring and art stay sharp. URP's foveation caps
/// (<c>XRSystem.foveatedRenderingCaps</c>) are held at None while VR runs, so Unity's own path never runs beside the
/// image. The log line proves the decision, not the picture: self-test vr.531 reads that.
/// </summary>
internal sealed class FoveationDriver : MonoBehaviour
{
    private const string Tag = "[render.fixes]";
    private const int StartDelayFrames = 3;

    /// <summary>The level was applied since VR started, for self-test vr.530.</summary>
    internal static bool Applied { get; private set; }

    /// <summary>The mode of the last apply.</summary>
    internal static FoveationMode Mode { get; private set; }

    /// <summary>Why the last apply chose <see cref="Mode"/>.</summary>
    internal static string Why { get; private set; }

    /// <summary>The level the last apply set (0 when foveation does not run or a loading screen shows).</summary>
    internal static float SetLevel { get; private set; }

    private int framesToApply;
    private int lastMsaa = -1;
    private bool lastLoading;
    private string lastLine;

    /// <summary>The current state in one line, for the self-test note.</summary>
    internal static string Report() =>
        $"Render.Foveation {RenderFixesFeature.Foveation.Value:0.00}, eye-tracked {RenderFixesFeature.FoveationEyeTracked.Value}; "
        + $"{Mode}: {Why}; set level {SetLevel:0.00}, api {SystemInfo.graphicsDeviceType}, "
        + $"MSAA {(int)XRSystem.GetDisplayMSAASamples()}x, URP caps {XRSystem.foveatedRenderingCaps}; "
        + $"{FoveationImage.Draws} opaque draws with PeakXR's image, gaze {(VRInput.GazeTracked ? "tracked" : "not tracked")}";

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
    }

    private void OnStarted()
    {
        framesToApply = StartDelayFrames;
        lastMsaa = -1;
        lastLine = null;
        Applied = false;
        Why = null;
    }

    private void OnStopped()
    {
        Applied = false;
        SetLevel = 0f;
        FoveationImage.Level = 0f;
        Mode = FoveationMode.Off;
        Why = null;
        XRSystem.foveatedRenderingCaps = SystemInfo.foveatedRenderingCaps;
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
        // URP's XRSystem.Initialize resets the caps whenever a renderer is built; Unity's own path stays off.
        if (XRSystem.foveatedRenderingCaps != FoveatedRenderingCaps.None)
            XRSystem.foveatedRenderingCaps = FoveatedRenderingCaps.None;
        if (!Applied)
        {
            if (framesToApply > 0)
                framesToApply--;
            else
                Apply("start");
            return;
        }
        if ((int)XRSystem.GetDisplayMSAASamples() != lastMsaa)
            Apply("MSAA changed");
        else if (LoadingSpace.RoomUp != lastLoading)
        {
            // Where foveation does not run the level stays 0: nothing to set or log at each load.
            if (FoveationPolicy.AppliedLevel(Mode, RenderFixesFeature.Foveation.Value, false) > 0f)
                Apply(lastLoading ? "loading screen gone" : "loading screen up");
            else
                lastLoading = LoadingSpace.RoomUp;
        }
    }

    private void Apply(string reason)
    {
        lastMsaa = (int)XRSystem.GetDisplayMSAASamples();
        lastLoading = LoadingSpace.RoomUp;

        // The live machine, never RenderFixesFeature.Facts: vr.663's forced one must not reach the renderer.
        float level = RenderFixesFeature.Foveation.Value;
        var api = SystemInfo.graphicsDeviceType.ToString();
        var facts = new FoveationFacts
        {
            Level = level,
            EyeTracked = RenderFixesFeature.FoveationEyeTracked.Value,
            Api = api,
            Image = FoveationImage.Available,
            EyeGaze = XRRuntimeInfo.EyeGaze,
            Msaa = lastMsaa,
        };
        Mode = FoveationPolicy.Decide(facts, out var why);
        Why = why;
        SetLevel = FoveationPolicy.AppliedLevel(Mode, level, lastLoading);
        FoveationImage.Level = SetLevel;
        Applied = true;

        var line =
            $"{Tag} foveation {Mode}: level {SetLevel:0.00}, api {api}, MSAA {lastMsaa}x; {Why} ({reason})";
        if (line == lastLine)
            return;
        lastLine = line;
        Plugin.Log.LogInfo(line);
    }
}
