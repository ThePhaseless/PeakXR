namespace PeakXR.Core.Tests;

public class GcPacerTests
{
    const long Mb = 1024 * 1024;

    static GcStep Step(bool vr = true, int budgetMb = 128, long grownMb = 0, bool dark = false) =>
        GcPacer.Step(vr, budgetMb, 200 * Mb + grownMb * Mb, 200 * Mb, dark);

    [Fact]
    public void Off_LeavesTheGamesCollector() => Assert.Equal(GcStep.Auto, Step(budgetMb: 0));

    [Fact]
    public void OutOfVR_LeavesTheGamesCollector() =>
        Assert.Equal(GcStep.Auto, Step(vr: false, grownMb: 500));

    [Fact]
    public void UnderTheBudget_Holds() => Assert.Equal(GcStep.Hold, Step(grownMb: 100));

    [Fact]
    public void AtTheBudget_Collects() => Assert.Equal(GcStep.Collect, Step(grownMb: 128));

    [Fact]
    public void DarkScreen_CollectsEarly() =>
        // A fade or a scene load hides the stall: take it once an eighth of the budget is garbage.
        Assert.Equal(GcStep.Collect, Step(grownMb: 16, dark: true));

    [Fact]
    public void DarkScreen_WithLittleGarbage_Holds() =>
        // Back-to-back fades do not each pay for a collection.
        Assert.Equal(GcStep.Hold, Step(grownMb: 15, dark: true));

    [Fact]
    public void HeapShrunkByTheGamesOwnCollect_Holds() =>
        // The game calls GC.Collect itself now and then: the heap reads below the last mark.
        Assert.Equal(GcStep.Hold, Step(grownMb: -50));
}
