namespace PeakXR.Core.Tests;

public class MouthTriesTests
{
    const float Dt = 0.02f;

    static void Run(MouthTries t, float gap, float place, float seconds)
    {
        for (float s = 0f; s < seconds; s += Dt)
            t.Update(gap, place, Dt);
    }

    [Fact]
    public void AnItemInTheZone_CountsItsRest_AndNeverDrawsBack()
    {
        var t = new MouthTries();
        Run(t, 0.15f, 0f, 2f);
        Assert.InRange(t.Rested, 1.9f, 2.1f);
        Assert.False(t.Back);
        Assert.Equal(0, t.Try);
    }

    [Fact]
    public void AnItemTheFriendsBodyKeepsOff_IsNoRest_AndIsBroughtInAgain()
    {
        // #112, #224: the Compass 0.83 m from the mouth with its place on it counted as "at the mouth".
        var t = new MouthTries();
        Run(t, 0.83f, 0f, MouthTries.KeptFor + 2f * Dt);
        Assert.Equal(0f, t.Rested);
        Assert.True(t.Back);
        Assert.Equal(1, t.Try);
        Run(t, 0.9f, 0.6f, MouthTries.BackFor + 2f * Dt);
        Assert.False(t.Back);
        Run(t, 0.18f, 0f, 1f);
        Assert.True(t.Rested > 0.9f);
    }

    [Fact]
    public void TheLastTry_StaysAtTheMouth()
    {
        var t = new MouthTries();
        Run(t, 0.5f, 0f, 20f);
        Assert.True(t.Last);
        Assert.False(t.Back);
    }

    [Fact]
    public void TheZone_IsEnteredAtItsRadius_AndLeftPastItsExit()
    {
        var t = new MouthTries();
        Run(t, 0.26f, 0f, 0.5f);
        Assert.Equal(0f, t.Rested);
        Run(t, 0.2f, 0f, 0.5f);
        Run(t, 0.26f, 0f, 0.5f);
        Assert.InRange(t.Rested, 0.9f, 1.1f);
        Run(t, 0.35f, 0f, 2f * Dt);
        Assert.Equal(0f, t.Rested);
        Assert.InRange(t.Longest, 0.9f, 1.1f);
    }

    [Fact]
    public void AnItemWithItsPlaceElsewhere_IsNotAtTheMouth()
    {
        // #119: the food on the friend with the controller 0.63 m off.
        var t = new MouthTries();
        Run(t, 0.1f, 0.63f, 1f);
        Assert.Equal(0f, t.Rested);
        Assert.False(t.Back);
    }
}
