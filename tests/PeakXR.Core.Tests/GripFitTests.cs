namespace PeakXR.Core.Tests;

public class GripFitTests
{
    [Fact]
    public void CloseInShift_EverythingAllowed_MovesTheFistToCloseInGap() =>
        Assert.Equal(0.07f, GripFit.CloseInShift(0.10f, _ => true), 1e-5f);

    [Fact]
    public void CloseInShift_WristRefusedPastALimit_StopsJustShortOfIt()
    {
        var s = GripFit.CloseInShift(0.10f, s => s <= 0.04f);
        Assert.InRange(s, 0.035f, 0.04f);
    }

    [Fact]
    public void CloseInShift_FistAlreadyClose_DoesNotMoveOrAsk()
    {
        var asked = false;
        Assert.Equal(
            0f,
            GripFit.CloseInShift(
                0.045f,
                _ =>
                {
                    asked = true;
                    return true;
                }
            )
        );
        Assert.False(asked);
    }

    [Fact]
    public void CloseInShift_FirstStepRefused_IsAZeroOrTinyMove() =>
        Assert.InRange(GripFit.CloseInShift(0.10f, s => s <= 0f), 0f, 1e-6f);

    [Fact]
    public void CloseInShift_NaNGap_DoesNotMove() =>
        Assert.Equal(0f, GripFit.CloseInShift(float.NaN, _ => true));

    [Theory]
    // A forearm the game holds clear of the item may come up to it: ScoutsHonor's, 0.062 m clear, stopped the shift
    // at 0.005 m (vr.504).
    [InlineData(-0.062f, 0f)]
    // One the game already puts into the item goes no more than the grace deeper (ClimbingChalk).
    [InlineData(0.021f, 0.026f)]
    [InlineData(-0.002f, 0.003f)]
    public void ForearmCap_IsTheGamesDepthPlusTheGrace_OrTheSurface(float game, float cap) =>
        Assert.Equal(cap, GripFit.ForearmCap(game), 1e-5f);

    [Fact]
    public void ForearmCap_UnmeasuredDepth_IsNaN_SoNothingIsRefused() =>
        Assert.True(float.IsNaN(GripFit.ForearmCap(float.NaN)));

    [Theory]
    [InlineData("Stone(Clone)", true)]
    [InlineData("ScoutsHonor", true)]
    [InlineData("C_Pawn_m Variant(Clone)", true)]
    [InlineData("C_Knight", true)]
    [InlineData("C_Knight B", false)]
    [InlineData("ScoutCookies", false)]
    [InlineData("Compass", false)]
    [InlineData(null, false)]
    public void CloseIn_NamesOnlyTheTableItems(string name, bool expected) =>
        Assert.Equal(expected, GripFit.CloseIn(name));

    [Fact]
    public void Table_HasTheNineItems() => Assert.Equal(9, GripFit.CloseInItems.Count);
}
