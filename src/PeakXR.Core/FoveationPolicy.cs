namespace PeakXR.Core;

/// <summary>How foveated rendering runs, as decided by <see cref="FoveationPolicy.Decide"/>.</summary>
public enum FoveationMode
{
    /// <summary>Render.Foveation is 0.</summary>
    Off,

    /// <summary>Wanted, but the OpenXR foveation feature was not loaded at VR start.</summary>
    NeedsRestart,

    /// <summary>The graphics API or GPU cannot foveate.</summary>
    Unsupported,

    /// <summary>Fixed foveation: the sharp area stays in the middle.</summary>
    Fixed,

    /// <summary>Eye-tracked foveation: the sharp area follows the gaze.</summary>
    Gaze,
}

/// <summary>What the runtime reported, for <see cref="FoveationPolicy.Decide"/>.</summary>
public struct FoveationFacts
{
    /// <summary>Render.Foveation.</summary>
    public float Level;

    /// <summary>Render.FoveationEyeTracked.</summary>
    public bool EyeTracked;

    /// <summary>The OpenXR foveation feature was enabled at VR start.</summary>
    public bool FeatureOn;

    /// <summary>Unity's <c>GraphicsDeviceType</c> name.</summary>
    public string Api;

    /// <summary><c>(int)SystemInfo.foveatedRenderingCaps</c>; 0 = None.</summary>
    public int Caps;

    /// <summary>XR_FB_foveation is enabled.</summary>
    public bool FbFoveation;

    /// <summary>XR_META_foveation_eye_tracked is enabled.</summary>
    public bool GazeExtension;

    /// <summary>Eye-buffer MSAA samples; 0 or 1 means none.</summary>
    public int Msaa;
}

/// <summary>
/// Whether foveated rendering is wanted at VR start, which mode it runs in and why. Direct3D11 cannot foveate,
/// Direct3D12 gives fixed foveation, and only Vulkan with XR_META_foveation_eye_tracked follows the gaze. On Direct3D12
/// with MSAA above 1, Unity refuses foveation in every pass (MSAA samples times the 16-sample shading rate exceed 16),
/// so it counts as unsupported there. The reason goes to the log, because the effect itself is only visible in a headset.
/// </summary>
public static class FoveationPolicy
{
    /// <summary>The lowest Render.Foveation that counts as on.</summary>
    public const float MinLevel = 0.01f;

    /// <summary>Whether the level asks for foveation.</summary>
    public static bool Wanted(float level) => level >= MinLevel;

    /// <summary>Whether Unity can foveate on this graphics API.</summary>
    public static bool ApiCanFoveate(string api) => api is "Direct3D12" or "Vulkan";

    /// <summary>Whether this MSAA count makes Unity refuse foveation on this graphics API.</summary>
    // shortcut: assumes the GPU's largest shading rate is 4x4 (16 samples, as on the RTX 4080 log); read ShadingRateInfo if a GPU with smaller rates shows up
    public static bool MsaaBlocks(string api, int msaa) => api == "Direct3D12" && msaa > 1;

    /// <summary>The mode foveation runs in, and why, for the log.</summary>
    public static FoveationMode Decide(in FoveationFacts f, out string why)
    {
        if (!Wanted(f.Level))
        {
            why = "Render.Foveation is 0";
            return FoveationMode.Off;
        }
        // The API first: the feature is only added on Direct3D12 or Vulkan, so a restart cannot help elsewhere.
        if (!ApiCanFoveate(f.Api))
        {
            why = $"{f.Api} cannot foveate; it needs Direct3D12 or Vulkan";
            return FoveationMode.Unsupported;
        }
        if (!f.FeatureOn)
        {
            why =
                "foveation was off when VR started, or VR runs on OpenVR; restart the game with Render.Foveation above 0 on OpenXR";
            return FoveationMode.NeedsRestart;
        }
        if (f.Caps == 0)
        {
            why = "the GPU reports no foveation support (needs an RTX 20 / RX 6000 or newer)";
            return FoveationMode.Unsupported;
        }
        if (MsaaBlocks(f.Api, f.Msaa))
        {
            why =
                $"Direct3D12 cannot foveate with Render.MSAA {f.Msaa}: Unity caps MSAA samples times its 16-sample (4x4) shading rate at 16 and would turn foveation off in every pass; set Render.MSAA to 1 for fixed foveation";
            return FoveationMode.Unsupported;
        }
        var vulkan = f.Api == "Vulkan";
        if (vulkan && !f.FbFoveation)
        {
            why =
                "Vulkan without XR_FB_foveation leaves Unity's compute path, which UUM-96799 saw inverted (blurry centre); use Direct3D12 with Render.MSAA 1 for fixed foveation";
            return FoveationMode.Unsupported;
        }
        if (f.EyeTracked && vulkan && f.GazeExtension)
        {
            why = "eye-tracked: XR_META_foveation_eye_tracked enabled on Vulkan";
            return FoveationMode.Gaze;
        }
        why =
            "fixed: "
            + (
                !f.EyeTracked ? "Render.FoveationEyeTracked is off"
                : !vulkan ? "eye tracking needs Vulkan (-force-vulkan)"
                : "the runtime offers no XR_META_foveation_eye_tracked"
            );
        return FoveationMode.Fixed;
    }

    /// <summary>Level to write to the display: f.Level for Fixed or Gaze, else 0.</summary>
    public static float AppliedLevel(FoveationMode mode, float level) =>
        mode is FoveationMode.Fixed or FoveationMode.Gaze ? level : 0f;
}
