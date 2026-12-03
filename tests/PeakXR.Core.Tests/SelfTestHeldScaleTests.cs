namespace PeakXR.Core.Tests;

/// <summary>The <c>-peakxr-selftest-held-scale</c> value (#254): a run at a chosen drawn size, or a refused run, never
/// a silent fallback to the default that would pass as the asked size.</summary>
public class SelfTestHeldScaleTests
{
    [Theory]
    [InlineData("1", 1f)]
    [InlineData("0.75", 0.75f)]
    [InlineData(" 0.4 ", 0.4f)]
    public void TryParse_AcceptsTheSettingsRange(string spec, float want)
    {
        Assert.True(SelfTestHeldScale.TryParse(spec, out float scale, out string error));
        Assert.Null(error);
        Assert.Equal(want, scale);
    }

    [Theory]
    [InlineData("")]
    [InlineData("x1")]
    [InlineData("0,75")]
    [InlineData("1.5")]
    [InlineData("0.3")]
    [InlineData("NaN")]
    public void TryParse_RefusesWhatTheSettingCannotHold(string spec)
    {
        Assert.False(SelfTestHeldScale.TryParse(spec, out _, out string error));
        Assert.Contains("0.4", error, StringComparison.Ordinal);
    }
}
