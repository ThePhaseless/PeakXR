namespace PeakXR.Core.Tests;

public class HipThrowTests
{
    [Theory]
    [InlineData(0f, 1.9f, 0f, 0f)] // the stand-up alone
    [InlineData(1.6f, 0f, 0f, 1.6f)] // a level throw
    [InlineData(1.2f, 1.6f, 1.2f, 1.697f)] // a level throw during the stand-up
    [InlineData(0f, -1.6f, 0f, 1.6f)] // thrown down
    [InlineData(0f, 2.2f, 0f, 2.2f)] // #230's throw, all of it upward: faster than any stand-up
    public void LeavesOutOnlyTheStandUp(float x, float y, float z, float expected) =>
        Assert.Equal(expected, HipThrow.Speed(new Vector3(x, y, z)), 3);
}
