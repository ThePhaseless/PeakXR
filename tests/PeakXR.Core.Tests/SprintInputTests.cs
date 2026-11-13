namespace PeakXR.Core.Tests;

public class SprintInputTests
{
    [Theory]
    // toggleMode, grounded, climbing, pressed, held => flip, togglePress, toggleHeld, held
    [InlineData(true, true, false, true, true, true, false, false, false)]
    [InlineData(true, true, false, false, true, false, false, false, false)]
    [InlineData(false, true, false, true, true, false, false, false, true)]
    [InlineData(true, false, true, true, true, false, true, true, false)]
    [InlineData(false, false, true, true, true, false, true, false, true)]
    [InlineData(true, false, false, true, true, false, true, false, false)]
    [InlineData(true, true, false, false, false, false, false, false, false)]
    [InlineData(false, false, false, false, false, false, false, false, false)]
    public void Route_Table(
        bool toggleMode,
        bool grounded,
        bool climbing,
        bool pressed,
        bool held,
        bool flip,
        bool togglePress,
        bool toggleHeld,
        bool heldOut
    )
    {
        var r = SprintInput.Route(toggleMode, grounded, climbing, pressed, held);
        Assert.Equal(flip, r.FlipToggle);
        Assert.Equal(togglePress, r.TogglePress);
        Assert.Equal(toggleHeld, r.ToggleHeld);
        Assert.Equal(heldOut, r.Held);
    }

    [Fact]
    public void ToggleOnGround_FlipsLatchWithoutPressEdge()
    {
        var r = SprintInput.Route(true, true, false, true, true);
        Assert.True(r.FlipToggle);
        Assert.False(r.TogglePress);
        Assert.False(r.ToggleHeld);
        Assert.False(r.Held);
    }

    [Fact]
    public void ToggleOnGround_HoldingWithoutPress_DoesNothing()
    {
        var r = SprintInput.Route(true, true, false, false, true);
        Assert.False(r.FlipToggle || r.TogglePress || r.ToggleHeld || r.Held);
    }

    [Fact]
    public void HoldOnGround_OnlyHeld_NoEdge()
    {
        var r = SprintInput.Route(false, true, false, true, true);
        Assert.True(r.Held);
        Assert.False(r.FlipToggle || r.TogglePress || r.ToggleHeld);
    }

    [Fact]
    public void ToggleClimbing_KeepsThe301ClimbJumpFields()
    {
        var r = SprintInput.Route(true, false, true, true, true);
        Assert.True(r.TogglePress);
        Assert.True(r.ToggleHeld);
        Assert.False(r.FlipToggle || r.Held);
    }

    [Fact]
    public void HoldClimbing_PressEdgeAndHeld()
    {
        var r = SprintInput.Route(false, false, true, true, true);
        Assert.True(r.TogglePress);
        Assert.True(r.Held);
        Assert.False(r.FlipToggle || r.ToggleHeld);
    }

    [Fact]
    public void ToggleAirborne_OnlyPressEdge_NoHeldToggle()
    {
        // 3.0.1 ignored sprintToggleIsPressed in the air; 3.1.0 would sprint on it.
        var r = SprintInput.Route(true, false, false, true, true);
        Assert.True(r.TogglePress);
        Assert.False(r.FlipToggle || r.ToggleHeld || r.Held);
    }

    [Fact]
    public void NoInput_AllFalse()
    {
        var r = SprintInput.Route(true, true, false, false, false);
        Assert.False(r.FlipToggle || r.TogglePress || r.ToggleHeld || r.Held);
    }
}
