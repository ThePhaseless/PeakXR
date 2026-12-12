namespace PeakXR.Core.Tests;

public class ControllerSideTests
{
    [Theory]
    [InlineData(0, 1, true, false)] // idle since before the start: its own hint (#349)
    [InlineData(0, 2, false, true)]
    [InlineData(1, 1, true, false)]
    [InlineData(2, 2, false, true)]
    [InlineData(2, 1, false, true)] // SteamVR's role wins over the hint
    [InlineData(1, 0, true, false)] // a Vive wand once SteamVR has decided
    [InlineData(0, 0, false, false)] // a Vive wand before that: never a guess
    [InlineData(0, 3, false, false)] // opted out, a treadmill, a stylus
    [InlineData(0, 4, false, false)]
    [InlineData(5, 1, false, false)]
    public void TheRoleDecides_ElseTheControllersOwnHint(int role, int hint, bool left, bool right)
    {
        Assert.Equal(left, ControllerSide.Is(true, role, hint));
        Assert.Equal(right, ControllerSide.Is(false, role, hint));
    }
}
