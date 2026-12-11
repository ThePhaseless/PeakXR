namespace PeakXR.Core.Tests;

public class IdlePassTests
{
    [Theory]
    [InlineData(0f, true)]
    [InlineData(0.0009f, true)]
    [InlineData(0.001f, false)]
    [InlineData(0.5f, false)]
    [InlineData(-0.0005f, true)]
    public void ScarySkipsOnlyBelowTheThreshold(float strength, bool skip) =>
        Assert.Equal(skip, IdlePass.ScaryIdle(strength));

    [Fact]
    public void NotANumberNeverSkips() => Assert.False(IdlePass.ScaryIdle(float.NaN));
}
