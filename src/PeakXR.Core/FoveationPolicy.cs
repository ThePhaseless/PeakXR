namespace PeakXR.Core;

/// <summary>How foveated rendering runs, as decided by <see cref="FoveationPolicy.Decide"/>.</summary>
public enum FoveationMode
{
    /// <summary>Render.Foveation is 0.</summary>
    Off,

    /// <summary>The graphics API or GPU cannot foveate, or MSAA has not dropped to 1 yet.</summary>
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

    /// <summary>Unity's <c>GraphicsDeviceType</c> name.</summary>
    public string Api;

    /// <summary>PeakXR's shading rate image can run: the GPU has a per-tile rate and the patch is in.</summary>
    public bool Image;

    /// <summary>XR_EXT_eye_gaze_interaction is enabled.</summary>
    public bool EyeGaze;

    /// <summary>Eye-buffer MSAA samples; 0 or 1 means none.</summary>
    public int Msaa;
}

/// <summary>
/// Whether foveated rendering runs, in which mode and why. Direct3D12 and Vulkan both do both kinds through PeakXR's own
/// shading rate image (<c>FoveationImage</c>); Direct3D11 cannot foveate. Unity's own path is not used: on Direct3D12 it
/// changed nothing in the picture and logged an error in every pass (UUM-111783), and on Vulkan it needs
/// VK_EXT_fragment_density_map, which desktop GPUs lack. The 4x4 rate needs one sample per pixel, so PeakXR holds MSAA at
/// 1 while foveation is on (<see cref="MsaaLocked"/>); until the quality settings apply that, foveation counts as
/// unsupported. The reason goes to the log, because the effect itself is only visible in the picture.
/// </summary>
public static class FoveationPolicy
{
    /// <summary>The lowest Render.Foveation that counts as on.</summary>
    public const float MinLevel = 0.01f;

    /// <summary>Whether the level asks for foveation.</summary>
    public static bool Wanted(float level) => level >= MinLevel;

    /// <summary>Whether foveation can run on this graphics API.</summary>
    public static bool ApiCanFoveate(string api) => api is "Direct3D12" or "Vulkan";

    /// <summary>Whether this MSAA count keeps foveation off on this graphics API: 4x4 blocks need one sample.</summary>
    public static bool MsaaBlocks(string api, int msaa) => ApiCanFoveate(api) && msaa > 1;

    /// <summary>The mode foveation runs in, and why, for the log.</summary>
    public static FoveationMode Decide(in FoveationFacts f, out string why)
    {
        if (!Wanted(f.Level))
        {
            why = "Render.Foveation is 0";
            return FoveationMode.Off;
        }
        if (!ApiCanFoveate(f.Api))
        {
            why = $"{f.Api} cannot foveate; it needs Direct3D12 or Vulkan";
            return FoveationMode.Unsupported;
        }
        if (!f.Image)
        {
            why =
                "no per-tile shading rate: the GPU lacks it (needs an RTX 20 / RX 6000 or newer), or a PeakXR patch failed (a warning in the log names it)";
            return FoveationMode.Unsupported;
        }
        if (MsaaBlocks(f.Api, f.Msaa))
        {
            why =
                $"the headset picture still has Render.MSAA {f.Msaa}, and 4x4 blocks need 1; PeakXR holds MSAA at 1 while foveated rendering is on, so this clears when the quality settings apply";
            return FoveationMode.Unsupported;
        }
        if (f.EyeTracked && f.EyeGaze)
        {
            why =
                "eye-tracked: XR_EXT_eye_gaze_interaction enabled; the middle is sharp while the gaze is lost";
            return FoveationMode.Gaze;
        }
        why =
            "fixed: "
            + (
                f.EyeTracked
                    ? "the runtime offers no XR_EXT_eye_gaze_interaction"
                    : "Render.FoveationEyeTracked is off"
            );
        return FoveationMode.Fixed;
    }

    /// <summary>Whether the setup page offers foveated rendering on this machine.</summary>
    public static bool Offered(in FoveationFacts f, bool openXr) =>
        openXr && ApiCanFoveate(f.Api) && f.Image;

    /// <summary>
    /// Whether MSAA is held at 1: foveation is on and runs here once MSAA is out of its way. The one place that decides
    /// the lock.
    /// </summary>
    public static bool MsaaLocked(in FoveationFacts f, bool openXr)
    {
        if (!openXr || !Wanted(f.Level))
            return false;
        var free = f;
        free.Msaa = 1;
        return Decide(free, out _) is FoveationMode.Fixed or FoveationMode.Gaze;
    }

    /// <summary>The MSAA count to render with: 1 while <see cref="MsaaLocked"/>, else the saved count.</summary>
    public static int EffectiveMsaa(in FoveationFacts f, bool openXr, int msaa) =>
        MsaaLocked(f, openXr) ? 1 : msaa;

    /// <summary>Level to write to the display: f.Level for Fixed or Gaze, else 0. Also 0 while a loading screen shows:
    /// it is cheap to draw, and its ring and art stand below the sharp middle, so they would come out blocky (#434).</summary>
    public static float AppliedLevel(FoveationMode mode, float level, bool loading) =>
        !loading && mode is (FoveationMode.Fixed or FoveationMode.Gaze) ? level : 0f;
}
