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

    /// <summary>How near (m) the mouth's spot a ball-shaped item of <paramref name="radius"/> comes, its middle held
    /// <paramref name="height"/> over the spot, before it meets the friend's head.</summary>
    static float NearestGap(float height, float radius)
    {
        float apart = WitnessSight.HeadRadius + radius;
        float up = WitnessSight.HeadOver - height;
        float level = MathF.Sqrt(MathF.Max(0f, apart * apart - up * up));
        return MathF.Max(0f, MathF.Sqrt(level * level + height * height) - radius);
    }

    [Fact]
    public void TheFirstTry_IsTheOneTheHeadLeavesOpen()
    {
        // #112: a Compass brought in level with the mouth stopped 0.27 m off it in b62.
        var t = new MouthTries();
        Assert.InRange(NearestGap(0f, 0.1f), 0.25f, 0.28f);
        Assert.True(NearestGap(t.Height, 0.1f) < HandOver.PlaceRadius - 0.05f);
        for (; !t.Last; Run(t, 0.9f, 0.6f, MouthTries.BackFor + 2f * Dt))
        {
            Assert.True(Math.Abs(t.Height) < HandOver.PlaceRadius);
            t.GiveUp();
        }
        Assert.True(Math.Abs(t.Height) < HandOver.PlaceRadius);
    }

    /// <summary>The food of feed-fetch-front with its place past the friend, lowered frame by frame until it is in the
    /// zone; how far under the mouth that took, or null when it never came.</summary>
    static float? LoweredInto(float radius)
    {
        float under = MouthTries.UnderFrom;
        for (float s = 0f; s < 5f; s += Dt)
        {
            bool inZone = NearestGap(-under, radius) <= HandOver.PlaceRadius;
            if (inZone)
                return under;
            under = MouthTries.Lower(under, inZone, Dt);
        }
        return null;
    }

    [Fact]
    public void FoodCarriedPastTheMouth_IsKeptOffLevelWithIt_AndComesInFromUnderIt()
    {
        // feed-fetch-front in b62: a TrailMix (half its box 0.16 m) level with the mouth stopped 0.23 and 0.40 m off.
        Assert.True(NearestGap(0f, 0.16f) > HandOver.PlaceRadius + 0.04f);
        Assert.Equal(MouthTries.UnderFrom, LoweredInto(0.16f));
        // A bigger one, as a box lying across, needs the hand lower still.
        Assert.True(LoweredInto(0.3f) > MouthTries.UnderFrom);
    }

    [Fact]
    public void Lowering_StopsInTheZone_AndAtItsMost()
    {
        Assert.Equal(0.2f, MouthTries.Lower(0.2f, true, 1f));
        Assert.Equal(0.2f + MouthTries.UnderSpeed * Dt, MouthTries.Lower(0.2f, false, Dt), 5);
        Assert.Equal(MouthTries.UnderMost, MouthTries.Lower(0.2f, false, 60f));
    }
}
