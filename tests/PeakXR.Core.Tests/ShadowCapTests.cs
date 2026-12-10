namespace PeakXR.Core.Tests;

public class ShadowCapTests
{
    [Theory]
    [InlineData(2, 0, 2)]
    [InlineData(2, -1, 2)]
    [InlineData(2, 1, 1)]
    [InlineData(2, 4, 2)]
    [InlineData(2048, 1024, 1024)]
    [InlineData(1024, 2048, 1024)]
    public void ACapOnlyLowersTheGamesValue(int game, int cap, int expected) =>
        Assert.Equal(expected, ShadowCap.Apply(game, cap));
}
