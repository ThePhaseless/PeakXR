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
        bool gaze = true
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
    public void VulkanWithoutFbFoveation_WarnsOfTheComputePath()
    {
        Assert.Equal(
            FoveationMode.Fixed,
            FoveationPolicy.Decide(Facts(gaze: false, fb: false), out var why)
        );
        Assert.StartsWith("fixed: the runtime offers no XR_META_foveation_eye_tracked; ", why);
        Assert.Contains("UUM-96799", why);
        Assert.EndsWith("if so use Direct3D12", why);
    }

    [Theory]
    [InlineData(FoveationMode.Off, 0f)]
    [InlineData(FoveationMode.NeedsRestart, 0f)]
    [InlineData(FoveationMode.Unsupported, 0f)]
    [InlineData(FoveationMode.Fixed, 0.5f)]
    [InlineData(FoveationMode.Gaze, 0.5f)]
    public void AppliedLevel_OnlyWhenFoveating(FoveationMode mode, float applied) =>
        Assert.Equal(applied, FoveationPolicy.AppliedLevel(mode, 0.5f));
}
