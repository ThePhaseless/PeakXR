namespace PeakXR.Core.Tests;

public class XrRenderScaleTests
{
    [Theory]
    [InlineData(0.7f, 0.7f)]
    [InlineData(0.5f, 0.5f)]
    [InlineData(2f, 2f)]
    [InlineData(1.2f, 1.2f)]
    [InlineData(0.95f, 0.95f)]
    [InlineData(1.06f, 1.06f)]
    public void Display_PassesScalesUrpKeeps(float asset, float expected) =>
        Assert.Equal(expected, XrRenderScale.Display(asset));

    [Theory]
    [InlineData(1f)]
    [InlineData(0.97f)]
    [InlineData(1.04f)]
    [InlineData(0.951f)]
    // In float, 1 - 1.05 is just under 0.05: URP snaps it too.
    [InlineData(1.05f)]
    public void Display_SnapsNearOneToOne_AsUrpDoes(float asset) =>
        Assert.Equal(1f, XrRenderScale.Display(asset));
}
