namespace PeakXR.Core.Tests;

public class PointerHandsTests
{
    [Fact]
    public void DefaultsToRightHand()
    {
        var p = new PointerHands();
        p.Update(0f, 0f, 0.01f);
        Assert.False(p.ActiveLeft);
    }

    [Fact]
    public void LastUsed_SwitchesToHandThatPressed()
    {
        var p = new PointerHands();
        p.Update(1f, 0f, 0.01f);
        Assert.True(p.ActiveLeft);
        Assert.True(p.Pressed);
        p.Update(0f, 0f, 0.01f);
        Assert.True(p.Released);
        p.Update(0f, 1f, 0.01f);
        Assert.False(p.ActiveLeft);
        Assert.True(p.Pressed);
    }

    [Fact]
    public void DoesNotSwitchWhileActiveHandHolds()
    {
        var p = new PointerHands();
        p.Update(0f, 1f, 0.01f);
        p.Update(1f, 1f, 0.01f);
        Assert.False(p.ActiveLeft);
        Assert.True(p.Held);
        Assert.False(p.Pressed);
    }

    [Fact]
    public void FixedMode_IgnoresOtherHand()
    {
        var p = new PointerHands { Mode = PointerHandMode.Left };
        p.Update(0f, 1f, 0.01f);
        Assert.True(p.ActiveLeft);
        Assert.False(p.Pressed);
        p.Update(1f, 1f, 0.01f);
        Assert.True(p.Pressed);
    }

    [Fact]
    public void UsesHysteresis()
    {
        var p = new PointerHands();
        p.Update(0f, 0.6f, 0.01f);
        Assert.True(p.Held);
        p.Update(0f, 0.4f, 0.01f);
        Assert.True(p.Held);
        p.Update(0f, 0.2f, 0.01f);
        Assert.False(p.Held);
    }

    static void Pull(PointerHands p, bool left, float trigger) =>
        p.Update(left ? trigger : 0f, left ? 0f : trigger, 0.01f);

    // The game opens the passport before (0.5) or after (1) the laser counts the opening pull.
    [Theory]
    [InlineData(true, true, 0.5f)]
    [InlineData(true, true, 1f)]
    [InlineData(true, false, 0.5f)]
    [InlineData(true, false, 1f)]
    [InlineData(false, true, 0.5f)]
    [InlineData(false, true, 1f)]
    [InlineData(false, false, 0.5f)]
    [InlineData(false, false, 1f)]
    public void HeldWindow_GivesTheOtherHand_AndPutsItBack(
        bool holding,
        bool before,
        float triggerAsItOpens
    )
    {
        var p = new PointerHands();
        Pull(p, before, 1f);
        Pull(p, before, 0f);
        Assert.Equal(before, p.ActiveLeft);

        Pull(p, holding, triggerAsItOpens);
        p.HoldingLeft = holding;
        Pull(p, holding, 1f);
        Assert.Equal(!holding, p.ActiveLeft);
        Assert.False(p.Pressed);
        Assert.False(p.Held);
        Pull(p, holding, 0f);

        Pull(p, !holding, 1f);
        Assert.Equal(!holding, p.ActiveLeft);
        Assert.True(p.Pressed);
        Pull(p, !holding, 0f);

        // The closing pull's edge in the frame the window is gone.
        p.HoldingLeft = null;
        Pull(p, holding, 1f);
        Assert.Equal(before, p.ActiveLeft);
        Pull(p, holding, 1f);
        Pull(p, holding, 0f);
        Assert.Equal(before, p.ActiveLeft);
    }

    // As the game runs it: the laser sees the closing pull's edge while the passport is open, and the close a frame later.
    [Fact]
    public void HeldWindow_ClosedTheFrameAfterThePull_PutsItBack()
    {
        var p = new PointerHands { HoldingLeft = true };
        Pull(p, true, 0f);
        Pull(p, true, 1f);
        p.HoldingLeft = null;
        Pull(p, true, 1f);
        Pull(p, true, 0f);
        Assert.False(p.ActiveLeft);
    }

    [Fact]
    public void HeldWindow_OpenedByGrip_KeepsAnEarlierPull()
    {
        var p = new PointerHands();
        Pull(p, true, 1f);
        Pull(p, true, 0f);
        p.HoldingLeft = true;
        Pull(p, true, 0f);
        Assert.False(p.ActiveLeft);
        p.HoldingLeft = null;
        Pull(p, true, 0f);
        Assert.True(p.ActiveLeft);
    }

    [Fact]
    public void HeldWindow_OverridesAFixedHand()
    {
        var p = new PointerHands { Mode = PointerHandMode.Left, HoldingLeft = true };
        Pull(p, false, 0f);
        Assert.False(p.ActiveLeft);
        p.HoldingLeft = null;
        Pull(p, false, 0f);
        Assert.True(p.ActiveLeft);
    }
}
