namespace PeakXR.Core.Tests;

public class PokeRulesTests
{
    static readonly float Behind = new PokeButton().BehindLimit;

    [Fact]
    public void Over_InsideUpToHoverDepth()
    {
        Assert.True(PokeRules.Over(0.08f, inside: true, Behind));
        Assert.False(PokeRules.Over(0.081f, inside: true, Behind));
    }

    [Fact]
    public void Over_OutsideIsNeverOver() =>
        Assert.False(PokeRules.Over(0.02f, inside: false, Behind));

    [Fact]
    public void Over_BehindUpToTheLimit()
    {
        Assert.True(PokeRules.Over(-Behind, inside: true, Behind));
        Assert.False(PokeRules.Over(-Behind - 0.001f, inside: true, Behind));
    }

    [Fact]
    public void Step_ApproachPressesOnce()
    {
        var poke = new PokeButton();
        Assert.False(PokeRules.Step(poke, 0.06f, hasTarget: true));
        Assert.False(PokeRules.Step(poke, 0.03f, hasTarget: true));
        Assert.True(PokeRules.Step(poke, 0.005f, hasTarget: true));
    }

    [Fact]
    public void Step_RestingOnTheControlPressesOnlyOnce()
    {
        var poke = new PokeButton();
        PokeRules.Step(poke, 0.03f, hasTarget: true);
        Assert.True(PokeRules.Step(poke, 0.005f, hasTarget: true));
        for (var i = 0; i < 5; i++)
            Assert.False(PokeRules.Step(poke, 0.005f, hasTarget: true));
    }

    [Fact]
    public void Step_LosingTheTargetDisarms()
    {
        var poke = new PokeButton();
        PokeRules.Step(poke, 0.03f, hasTarget: true);
        Assert.False(PokeRules.Step(poke, 0.03f, hasTarget: false));
        Assert.False(PokeRules.Step(poke, 0.005f, hasTarget: true));
    }

    [Fact]
    public void Step_RearmsAfterLeaving()
    {
        var poke = new PokeButton();
        PokeRules.Step(poke, 0.03f, hasTarget: true);
        Assert.True(PokeRules.Step(poke, 0.005f, hasTarget: true));
        PokeRules.Step(poke, 0.05f, hasTarget: true);
        Assert.True(PokeRules.Step(poke, 0.005f, hasTarget: true));
    }

    [Theory]
    [InlineData(0f, false, true)]
    [InlineData(0.34f, false, true)]
    [InlineData(0.35f, false, false)]
    [InlineData(0f, true, false)]
    public void MayPress_LeavesHeldTriggerAndLaserPressToTheLaser(
        float trigger,
        bool laserPressingSame,
        bool expected
    ) => Assert.Equal(expected, PokeRules.MayPress(trigger, laserPressingSame));

    [Fact]
    public void Straight_APushAlongTheNormal()
    {
        Assert.True(PokeRules.Straight(0f, 0.035f));
        Assert.True(PokeRules.Straight(0.01f, 0.015f));
    }

    [Fact]
    public void Straight_AStrokeAcrossThePanel_IsNot() =>
        Assert.False(PokeRules.Straight(0.05f, 0.015f));

    [Fact]
    public void Straight_NoDepthTravelled_IsNot()
    {
        Assert.False(PokeRules.Straight(0f, 0f));
        Assert.False(PokeRules.Straight(0f, -0.01f));
    }

    [Fact]
    public void Withdrew_BackOutWithoutSliding() =>
        Assert.True(PokeRules.Withdrew(0.005f, 0.03f, 0.025f));

    [Fact]
    public void Withdrew_StillAtThePage_IsNotYet() =>
        Assert.False(PokeRules.Withdrew(0f, 0.01f, 0.025f));

    [Fact]
    public void Withdrew_SlidAlongThePage_IsAStroke() =>
        Assert.False(PokeRules.Withdrew(PokeRules.SlideTravel, 0.05f, 0.025f));

    [Fact]
    public void Wins_AnythingBeatsNoBest() =>
        Assert.True(PokeRules.Wins(0.05f, 0, 0, float.PositiveInfinity, 0, 0));

    [Fact]
    public void Wins_NearerByACentimetreWins()
    {
        Assert.True(PokeRules.Wins(0.02f, 0, 0, 0.03f, 5, 5));
        Assert.False(PokeRules.Wins(0.03f, 5, 5, 0.02f, 0, 0));
    }

    [Fact]
    public void Wins_WithinSamePlaneHigherOrderBeatsHigherDepth()
    {
        Assert.True(PokeRules.Wins(0.024f, 2, 0, 0.02f, 1, 9));
        Assert.False(PokeRules.Wins(0.02f, 1, 9, 0.024f, 2, 0));
    }

    [Fact]
    public void Wins_SameOrderHigherDepthWins()
    {
        Assert.True(PokeRules.Wins(0.02f, 1, 4, 0.021f, 1, 3));
        Assert.False(PokeRules.Wins(0.02f, 1, 3, 0.021f, 1, 4));
    }

    [Fact]
    public void Wins_NegativeFrontComparesByDistance()
    {
        Assert.True(PokeRules.Wins(-0.01f, 0, 0, 0.03f, 0, 0));
        Assert.False(PokeRules.Wins(-0.03f, 0, 0, 0.01f, 0, 0));
    }
}
