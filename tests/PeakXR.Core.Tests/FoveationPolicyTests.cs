namespace PeakXR.Core.Tests;

public class FoveationPolicyTests
{
    private static FoveationFacts Facts(
        float level = 1f,
        bool eyeTracked = true,
        bool featureOn = true,
        string api = "Vulkan",
        int caps = 1,
        bool fb = true,
        bool gaze = true,
        int msaa = 1
    ) =>
        new()
        {
            Level = level,
            EyeTracked = eyeTracked,
            FeatureOn = featureOn,
            Api = api,
            Caps = caps,
            FbFoveation = fb,
            GazeExtension = gaze,
            Msaa = msaa,
        };

    [Theory]
    [InlineData(0f, false)]
    [InlineData(0.009f, false)]
    [InlineData(0.01f, true)]
    [InlineData(1f, true)]
    public void Wanted_FromMinLevel(float level, bool wanted) =>
        Assert.Equal(wanted, FoveationPolicy.Wanted(level));

    [Theory]
    [InlineData("Direct3D12", true)]
    [InlineData("Vulkan", true)]
    [InlineData("Direct3D11", false)]
    [InlineData("OpenGLCore", false)]
    public void ApiCanFoveate_OnlyD3D12AndVulkan(string api, bool can) =>
        Assert.Equal(can, FoveationPolicy.ApiCanFoveate(api));

    [Fact]
    public void LevelZero_IsOff()
    {
        Assert.Equal(FoveationMode.Off, FoveationPolicy.Decide(Facts(level: 0f), out var why));
        Assert.Equal("Render.Foveation is 0", why);
    }

    [Fact]
    public void Direct3D11_FeatureOff_SaysTheApiCannotFoveate()
    {
        // The feature is only added on Direct3D12 or Vulkan, so a restart would not help on Direct3D11.
        Assert.Equal(
            FoveationMode.Unsupported,
            FoveationPolicy.Decide(Facts(featureOn: false, api: "Direct3D11"), out var why)
        );
        Assert.Contains("Direct3D11 cannot foveate", why);
    }

    [Fact]
    public void FeatureOff_NeedsRestart()
    {
        Assert.Equal(
            FoveationMode.NeedsRestart,
            FoveationPolicy.Decide(Facts(featureOn: false), out var why)
        );
        Assert.Contains("restart the game", why);
    }

    [Fact]
    public void Direct3D11_IsUnsupported()
    {
        Assert.Equal(
            FoveationMode.Unsupported,
            FoveationPolicy.Decide(Facts(api: "Direct3D11"), out var why)
        );
        Assert.Equal("Direct3D11 cannot foveate; it needs Direct3D12 or Vulkan", why);
    }

    [Fact]
    public void NoCaps_IsUnsupported()
    {
        Assert.Equal(
            FoveationMode.Unsupported,
            FoveationPolicy.Decide(Facts(caps: 0), out var why)
        );
        Assert.Contains("no foveation support", why);
    }

    [Fact]
    public void EyeTrackedVulkanWithGazeExtension_IsGaze()
    {
        Assert.Equal(FoveationMode.Gaze, FoveationPolicy.Decide(Facts(), out var why));
        Assert.Equal("eye-tracked: XR_META_foveation_eye_tracked enabled on Vulkan", why);
    }

    [Fact]
    public void EyeTrackingOff_IsFixed()
    {
        Assert.Equal(
            FoveationMode.Fixed,
            FoveationPolicy.Decide(Facts(eyeTracked: false), out var why)
        );
        Assert.Equal("fixed: Render.FoveationEyeTracked is off", why);
    }

    [Fact]
    public void Direct3D12_IsFixed()
    {
        Assert.Equal(
            FoveationMode.Fixed,
            FoveationPolicy.Decide(Facts(api: "Direct3D12", fb: false), out var why)
        );
        Assert.Equal("fixed: eye tracking needs Vulkan (-force-vulkan)", why);
    }

    [Fact]
    public void VulkanWithoutGazeExtension_IsFixed()
    {
        Assert.Equal(FoveationMode.Fixed, FoveationPolicy.Decide(Facts(gaze: false), out var why));
        Assert.Equal("fixed: the runtime offers no XR_META_foveation_eye_tracked", why);
    }

    [Fact]
    public void VulkanWithoutFbFoveation_StaysOff()
    {
        Assert.Equal(
            FoveationMode.Unsupported,
            FoveationPolicy.Decide(Facts(gaze: false, fb: false), out var why)
        );
        Assert.Contains("UUM-96799", why);
        Assert.EndsWith("use Direct3D12 for fixed foveation", why);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void Direct3D12WithMsaa_IsUnsupported(int msaa)
    {
        Assert.Equal(
            FoveationMode.Unsupported,
            FoveationPolicy.Decide(Facts(api: "Direct3D12", fb: false, msaa: msaa), out var why)
        );
        Assert.Contains($"Render.MSAA {msaa}", why);
        Assert.EndsWith("this clears when the quality settings apply", why);
    }

    [Fact]
    public void VulkanWithMsaa_StaysGaze() =>
        Assert.Equal(FoveationMode.Gaze, FoveationPolicy.Decide(Facts(msaa: 2), out _));

    [Fact]
    public void Direct3D12WithMsaa_LevelZeroIsOff() =>
        Assert.Equal(
            FoveationMode.Off,
            FoveationPolicy.Decide(Facts(level: 0f, api: "Direct3D12", msaa: 2), out _)
        );

    [Fact]
    public void Direct3D12WithMsaa_FeatureOffNeedsRestart() =>
        Assert.Equal(
            FoveationMode.NeedsRestart,
            FoveationPolicy.Decide(Facts(featureOn: false, api: "Direct3D12", msaa: 2), out _)
        );

    [Theory]
    [InlineData("Direct3D12", 0, false)]
    [InlineData("Direct3D12", 1, false)]
    [InlineData("Direct3D12", 2, true)]
    [InlineData("Direct3D12", 4, true)]
    [InlineData("Vulkan", 4, false)]
    [InlineData("Direct3D11", 4, false)]
    public void MsaaBlocks_OnlyDirect3D12AboveOne(string api, int msaa, bool blocks) =>
        Assert.Equal(blocks, FoveationPolicy.MsaaBlocks(api, msaa));

    [Theory]
    [InlineData("Direct3D12", 0.5f, 1, true, true, true)] // the 0.4.0 defaults on Windows
    [InlineData("Vulkan", 0.5f, 1, true, true, true)] // the owner's decision: Vulkan too
    [InlineData("Direct3D11", 0.5f, 1, true, false, false)] // cannot foveate: MSAA stays free, no setup row
    [InlineData("Direct3D12", 0f, 1, true, false, true)] // foveation off: free, and the setup row is offered
    [InlineData("Direct3D12", 0.5f, 0, true, false, false)] // GPU without variable rate shading
    [InlineData("Direct3D12", 0.5f, 1, false, false, false)] // OpenVR never foveates
    public void MsaaLockedAndOffered_ByMachine(
        string api,
        float level,
        int caps,
        bool openXr,
        bool locked,
        bool offered
    )
    {
        var f = Facts(level: level, featureOn: false, api: api, caps: caps, msaa: 2);
        Assert.Equal(locked, FoveationPolicy.MsaaLocked(f, openXr));
        Assert.Equal(locked ? 1 : 2, FoveationPolicy.EffectiveMsaa(f, openXr, 2));
        Assert.Equal(offered, FoveationPolicy.Offered(f, openXr));
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.5f)]
    public void VulkanBeforeTheExtensionIsKnown_IsOfferedAndNotLocked(float level)
    {
        // A Vulkan session that started with foveation off never asked for XR_FB_foveation.
        var f = Facts(level: level, featureOn: false, api: "Vulkan", fb: false, msaa: 2);
        Assert.True(FoveationPolicy.Offered(f, openXr: true));
        Assert.False(FoveationPolicy.MsaaLocked(f, openXr: true));
    }

    [Theory]
    [InlineData(FoveationMode.Off, 0f)]
    [InlineData(FoveationMode.NeedsRestart, 0f)]
    [InlineData(FoveationMode.Unsupported, 0f)]
    [InlineData(FoveationMode.Fixed, 0.5f)]
    [InlineData(FoveationMode.Gaze, 0.5f)]
    public void AppliedLevel_OnlyWhenFoveating(FoveationMode mode, float applied) =>
        Assert.Equal(applied, FoveationPolicy.AppliedLevel(mode, 0.5f, loading: false));

    [Theory]
    [InlineData(FoveationMode.Off)]
    [InlineData(FoveationMode.NeedsRestart)]
    [InlineData(FoveationMode.Unsupported)]
    [InlineData(FoveationMode.Fixed)]
    [InlineData(FoveationMode.Gaze)]
    public void AppliedLevel_IsZeroWhileALoadingScreenShows(FoveationMode mode) =>
        Assert.Equal(0f, FoveationPolicy.AppliedLevel(mode, 0.5f, loading: true));
}
