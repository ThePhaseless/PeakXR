namespace PeakXR.Core.Tests;

public class GrapplePullTests
{
    [Fact]
    public void NoShot_CoversNothing() => Assert.False(new GrapplePull().Covers(1f, falling: true));

    [Fact]
    public void StalePull_LetGoLaterIsAFriendPull()
    {
        // F9: the hook was destroyed mid-pull (no RPCA_LetGo); a friend pull's let-go 10 s later is not this pull's.
        var g = new GrapplePull();
        g.Shot(10f, HookSeconds);
        Assert.False(g.LetGo(20f));
        Assert.False(g.Covers(20.5f, falling: false));
        Assert.False(g.LetGo(25f));
    }

    // The rescue hook prefab's maxWallHookTime (resources.assets, RescueHook path ids 33908/33909).
    const float HookSeconds = 2f;

    [Fact]
    public void LetGoAtTheHooksOwnTimeout_IsOwn()
    {
        // The rig's lab run: the game let go of the wall pull 2.004 s after the shot (2.010 s at 1.10 scale).
        var g = new GrapplePull();
        g.Shot(10f, HookSeconds);
        Assert.True(g.LetGo(12.01f));
    }

    [Fact]
    public void LetGoWellPastTheHooksLongestPull_IsNotOwn()
    {
        var g = new GrapplePull();
        g.Shot(10f, HookSeconds);
        Assert.False(g.LetGo(10f + HookSeconds + 1f));
        Assert.False(g.LetGo(10f + HookSeconds + 1.1f));
    }

    [Fact]
    public void WhilePulling_CoversTheHooksOwnFall()
    {
        var g = new GrapplePull();
        g.Shot(10f, HookSeconds);
        Assert.True(g.Covers(10.5f, falling: true));
    }

    [Fact]
    public void PullThatNeverLetsGo_StopsCoveringAfterTheCap()
    {
        var g = new GrapplePull();
        g.Shot(10f, HookSeconds);
        Assert.True(
            g.Covers(10f + HookSeconds + GrapplePull.LetGoSlackSeconds - 0.01f, falling: true)
        );
        Assert.False(
            g.Covers(10f + HookSeconds + GrapplePull.LetGoSlackSeconds + 0.01f, falling: true)
        );
    }

    [Fact]
    public void AfterLetGo_CoversTheRecovery()
    {
        var g = new GrapplePull();
        g.Shot(10f, HookSeconds);
        g.LetGo(10.8f);
        Assert.True(g.Covers(10.8f + GrapplePull.RecoverSeconds - 0.01f, falling: false));
        Assert.False(g.Covers(10.8f + GrapplePull.RecoverSeconds + 0.01f, falling: false));
    }

    [Fact]
    public void NewFallAfterLetGo_IsNotTheHooks()
    {
        var g = new GrapplePull();
        g.Shot(10f, HookSeconds);
        g.LetGo(10.8f);
        Assert.False(g.Covers(11f, falling: true));
    }

    [Fact]
    public void LetGoWithoutAShot_CoversNothing()
    {
        var g = new GrapplePull();
        g.LetGo(5f);
        Assert.False(g.Covers(5.1f, falling: false));
    }

    [Theory]
    [InlineData(0f, 0.5f)]
    [InlineData(0.1f, 0.3f)]
    [InlineData(0.25f, 0f)]
    [InlineData(0.9f, 0f)]
    public void ClimbHoldWait_IsTheGamesRampToAQuarter(float control, float seconds) =>
        Assert.Equal(seconds, TraversalRefusal.ClimbHoldWait(control), 3);
}
