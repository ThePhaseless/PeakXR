namespace PeakXR.Core.Tests;

public class FoveationPolicyTests
{
    private static FoveationFacts Facts(
        float level = 1f,
        bool eyeTracked = true,
        string api = "Vulkan",
        bool image = true,
        bool eyeGaze = true,
        int msaa = 1
    ) =>
        new()
        {
            Level = level,
            EyeTracked = eyeTracked,
            Api = api,
            Image = image,
            EyeGaze = eyeGaze,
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
    public void Direct3D11_IsUnsupported()
    {
        Assert.Equal(
            FoveationMode.Unsupported,
            FoveationPolicy.Decide(Facts(api: "Direct3D11"), out var why)
        );
        Assert.Equal("Direct3D11 cannot foveate; it needs Direct3D12 or Vulkan", why);
    }

    [Theory]
    [InlineData("Direct3D12")]
    [InlineData("Vulkan")]
    public void EyeTrackedWithEyeGaze_IsGaze(string api)
    {
        Assert.Equal(FoveationMode.Gaze, FoveationPolicy.Decide(Facts(api: api), out var why));
        Assert.Contains("XR_EXT_eye_gaze_interaction enabled", why);
    }

    [Theory]
    [InlineData("Direct3D12")]
    [InlineData("Vulkan")]
    public void WithoutEyeGaze_IsFixed(string api)
    {
        Assert.Equal(
            FoveationMode.Fixed,
            FoveationPolicy.Decide(Facts(api: api, eyeGaze: false), out var why)
        );
        Assert.Equal("fixed: the runtime offers no XR_EXT_eye_gaze_interaction", why);
    }

    [Theory]
    [InlineData("Direct3D12")]
    [InlineData("Vulkan")]
    public void EyeTrackingOff_IsFixed(string api)
    {
        Assert.Equal(
            FoveationMode.Fixed,
            FoveationPolicy.Decide(Facts(api: api, eyeTracked: false), out var why)
        );
        Assert.Equal("fixed: Render.FoveationEyeTracked is off", why);
    }

    [Theory]
    [InlineData("Direct3D12")]
    [InlineData("Vulkan")]
    public void WithoutTheImage_IsUnsupportedAndNotLockedOrOffered(string api)
    {
        var f = Facts(api: api, image: false);
        Assert.Equal(FoveationMode.Unsupported, FoveationPolicy.Decide(f, out var why));
        Assert.Contains("no per-tile shading rate", why);
        Assert.False(FoveationPolicy.MsaaLocked(f, openXr: true));
        Assert.False(FoveationPolicy.Offered(f, openXr: true));
    }

    [Theory]
    [InlineData("Direct3D12", 2)]
    [InlineData("Direct3D12", 4)]
    [InlineData("Vulkan", 2)]
    [InlineData("Vulkan", 4)]
    public void WithMsaa_IsUnsupported(string api, int msaa)
    {
        Assert.Equal(
            FoveationMode.Unsupported,
            FoveationPolicy.Decide(Facts(api: api, msaa: msaa), out var why)
        );
        Assert.Contains($"Render.MSAA {msaa}", why);
        Assert.EndsWith("this clears when the quality settings apply", why);
    }

    [Fact]
    public void Direct3D12WithMsaa_LevelZeroIsOff() =>
        Assert.Equal(
            FoveationMode.Off,
            FoveationPolicy.Decide(Facts(level: 0f, api: "Direct3D12", msaa: 2), out _)
        );

    [Theory]
    [InlineData("Direct3D12", 0, false)]
    [InlineData("Direct3D12", 1, false)]
    [InlineData("Direct3D12", 2, true)]
    [InlineData("Direct3D12", 4, true)]
    [InlineData("Vulkan", 1, false)]
    [InlineData("Vulkan", 4, true)]
    [InlineData("Direct3D11", 4, false)]
    public void MsaaBlocks_OnlyWhereFoveating(string api, int msaa, bool blocks) =>
        Assert.Equal(blocks, FoveationPolicy.MsaaBlocks(api, msaa));

    [Theory]
    [InlineData("Direct3D12", 0.5f, true, true, true, true)] // the 0.4.0 defaults on Windows
    [InlineData("Vulkan", 0.5f, true, true, true, true)] // the owner's decision: Vulkan too
    [InlineData("Direct3D11", 0.5f, true, true, false, false)] // cannot foveate: MSAA stays free, no setup row
    [InlineData("Direct3D12", 0f, true, true, false, true)] // foveation off: free, and the setup row is offered
    [InlineData("Direct3D12", 0.5f, false, true, false, false)] // GPU without a per-tile rate
    [InlineData("Vulkan", 0.5f, false, true, false, false)] // the same on Vulkan
    [InlineData("Direct3D12", 0.5f, true, false, false, false)] // no OpenXR: flat
    public void MsaaLockedAndOffered_ByMachine(
        string api,
        float level,
        bool image,
        bool openXr,
        bool locked,
        bool offered
    )
    {
        var f = Facts(level: level, api: api, image: image, msaa: 2);
        Assert.Equal(locked, FoveationPolicy.MsaaLocked(f, openXr));
        Assert.Equal(locked ? 1 : 2, FoveationPolicy.EffectiveMsaa(f, openXr, 2));
        Assert.Equal(offered, FoveationPolicy.Offered(f, openXr));
    }

    [Theory]
    [InlineData(FoveationMode.Off, 0f)]
    [InlineData(FoveationMode.Unsupported, 0f)]
    [InlineData(FoveationMode.Fixed, 0.5f)]
    [InlineData(FoveationMode.Gaze, 0.5f)]
    public void AppliedLevel_OnlyWhenFoveating(FoveationMode mode, float applied) =>
        Assert.Equal(applied, FoveationPolicy.AppliedLevel(mode, 0.5f, loading: false));

    [Theory]
    [InlineData(FoveationMode.Off)]
    [InlineData(FoveationMode.Unsupported)]
    [InlineData(FoveationMode.Fixed)]
    [InlineData(FoveationMode.Gaze)]
    public void AppliedLevel_IsZeroWhileALoadingScreenShows(FoveationMode mode) =>
        Assert.Equal(0f, FoveationPolicy.AppliedLevel(mode, 0.5f, loading: true));
}
