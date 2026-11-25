namespace PeakXR.Core.Tests;

public class PetrifyCostTests
{
    [Theory]
    [InlineData(80, 25, true)]
    [InlineData(75, 25, true)]
    [InlineData(74, 25, false)]
    [InlineData(99, 1, true)]
    [InlineData(100, 25, false)]
    [InlineData(99, 0, false)]
    [InlineData(50, -10, false)]
    [InlineData(0, 100, true)]
    public void Kills_OnlyWhenTheUseCrossesFull(int current, int cost, bool kills) =>
        Assert.Equal(kills, PetrifyCost.Kills(current, cost));

    [Theory]
    [InlineData(0.25f, 25)]
    [InlineData(0.5f, 50)]
    [InlineData(1f, 100)]
    [InlineData(0.005f, 0)]
    [InlineData(0f, 0)]
    [InlineData(-0.25f, 0)]
    public void FromStatus_FloorsToWholePoints(float amount, int cost) =>
        Assert.Equal(cost, PetrifyCost.FromStatus(amount));

    [Theory]
    [InlineData(0f, 1f, 0.25f, 0.5f, 25)]
    [InlineData(1f, 1f, 0.25f, 0.5f, 50)]
    [InlineData(0.375f, 1f, 0.25f, 0.5f, 37)]
    [InlineData(0f, 1f, 0.5f, 0.25f, 50)]
    public void HealingGem_ClampsLikeTheGame(
        float heal,
        float ratio,
        float min,
        float max,
        int cost
    ) => Assert.Equal(cost, PetrifyCost.HealingGem(heal, ratio, min, max));

    [Theory]
    [InlineData(false, false, 25, 45, 0)]
    [InlineData(false, true, 25, 45, 0)]
    [InlineData(true, false, 25, 45, 25)]
    [InlineData(true, true, 25, 45, 45)]
    public void Clone_ChargesOnlyACloneableTarget(
        bool cloneable,
        bool mystical,
        int petrify,
        int petrifyMystical,
        int cost
    ) => Assert.Equal(cost, PetrifyCost.Clone(cloneable, mystical, petrify, petrifyMystical));
}
