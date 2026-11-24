namespace PeakXR.Core.Tests;

public class GcPacerTests
{
    const long Mb = 1024 * 1024;
    const int Ram32 = 32 * 1024;

    static GcStep Step(
        bool vr = true,
        string setting = "128",
        long grownMb = 0,
        bool hidden = false,
        int ramMb = Ram32,
        bool incremental = false,
        bool loading = false,
        bool wasLoading = false
    ) =>
        GcPacer.Step(
            vr,
            GcPacer.Plan(setting, ramMb, incremental),
            200 * Mb + grownMb * Mb,
            200 * Mb,
            hidden,
            loading,
            wasLoading
        );

    [Fact]
    public void Off_LeavesTheGamesCollector() => Assert.Equal(GcStep.Game, Step(setting: "0"));

    [Fact]
    public void OutOfVR_LeavesTheGamesCollector() =>
        Assert.Equal(GcStep.Game, Step(vr: false, grownMb: 500));

    [Fact]
    public void UnderTheBudget_Holds() => Assert.Equal(GcStep.Hold, Step(grownMb: 100));

    [Fact]
    public void AtTheBudget_Collects() => Assert.Equal(GcStep.CollectCeiling, Step(grownMb: 128));

    [Fact]
    public void HiddenMoment_CollectsEarly() =>
        // A fade or a scene load hides the stall: a fixed budget takes it once an eighth is garbage.
        Assert.Equal(GcStep.CollectHidden, Step(grownMb: 16, hidden: true));

    [Fact]
    public void HiddenMoment_WithLittleGarbage_Holds() =>
        // Back-to-back fades do not each pay for a collection.
        Assert.Equal(GcStep.Hold, Step(grownMb: 15, hidden: true));

    [Fact]
    public void HiddenMoment_AtTheCeiling_IsStillAHiddenCollection() =>
        Assert.Equal(GcStep.CollectHidden, Step(grownMb: 300, hidden: true));

    [Fact]
    public void HeapShrunkByAnOutsideCollection_Holds() =>
        // Unity collects by itself now and then (Resources.UnloadUnusedAssets on a scene load): the heap reads below
        // the last mark.
        Assert.Equal(GcStep.Hold, Step(grownMb: -50));

    [Fact]
    public void SmallBudget_IsRaisedToTheMinimum() =>
        Assert.Equal(GcStep.Hold, Step(setting: "16", grownMb: 100));

    [Theory]
    [InlineData("0", 0)]
    [InlineData("-5", 0)]
    [InlineData("1", GcPacer.MinBudgetMb)]
    [InlineData("127", GcPacer.MinBudgetMb)]
    [InlineData("128", 128)]
    [InlineData(" 256 ", 256)]
    [InlineData("1024", 1024)]
    [InlineData("99999", GcPacer.MaxBudgetMb)]
    public void Number_IsOffOrAFixedBudgetOfAtLeastTheMinimum(string setting, int ceiling)
    {
        var plan = GcPacer.Plan(setting, Ram32, incremental: false);
        Assert.False(plan.Auto);
        Assert.Equal(ceiling, plan.CeilingMb);
        Assert.Equal(ceiling / GcPacer.HiddenShare, plan.HiddenMb);
    }

    [Theory]
    [InlineData("Auto")]
    [InlineData("auto")]
    [InlineData(" AUTO ")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("lots")]
    public void AutoOrUnreadable_IsAuto(string setting)
    {
        var plan = GcPacer.Plan(setting, Ram32, incremental: false);
        Assert.True(plan.Auto);
        Assert.Equal(GcPacer.AutoCeilingMb(Ram32), plan.CeilingMb);
        Assert.Equal(GcPacer.AutoHiddenMb, plan.HiddenMb);
    }

    [Theory]
    // SystemInfo.systemMemorySize reads a little under the nominal size.
    [InlineData(0, 0)]
    [InlineData(7900, 0)]
    [InlineData(8192, 0)]
    [InlineData(11900, 0)]
    [InlineData(15800, 256)]
    [InlineData(16384, 256)]
    [InlineData(23900, 256)]
    [InlineData(31900, 512)]
    [InlineData(65536, 512)]
    public void AutoCeiling_FollowsSystemMemory(int ramMb, int ceiling) =>
        Assert.Equal(ceiling, GcPacer.AutoCeilingMb(ramMb));

    [Fact]
    public void Auto_OnASmallMachine_LeavesTheGamesCollector() =>
        Assert.Equal(GcStep.Game, Step(setting: "Auto", grownMb: 500, ramMb: 8192));

    [Fact]
    public void Auto_WithAnIncrementalCollector_LeavesItAlone() =>
        // An incremental collector has no long stall to hide, and a collection by hand would bring one back (#6).
        Assert.Equal(
            GcStep.Game,
            Step(setting: "Auto", grownMb: 500, hidden: true, incremental: true)
        );

    [Fact]
    public void FixedBudget_WithAnIncrementalCollector_IsStillUsed() =>
        Assert.Equal(GcStep.CollectCeiling, Step(grownMb: 128, incremental: true));

    [Fact]
    public void LoadingScreen_RunsTheGamesCollectorWhilePacingStaysOn() =>
        // A scene load allocates a gigabyte in a few long frames: held back, all of it would stay on the heap.
        Assert.Equal(
            GcStep.Loading,
            Step(setting: "Auto", grownMb: 600, loading: true, wasLoading: true)
        );

    [Fact]
    public void LoadingScreen_EndsWithACollection() =>
        Assert.Equal(GcStep.CollectHidden, Step(setting: "Auto", wasLoading: true));

    [Fact]
    public void LoadingScreen_OutOfVR_IsTheGames() =>
        Assert.Equal(GcStep.Game, Step(vr: false, loading: true));

    [Fact]
    public void Auto_HoldsBetweenHiddenMoments() =>
        Assert.Equal(GcStep.Hold, Step(setting: "Auto", grownMb: 500));

    [Fact]
    public void Auto_CollectsAtAHiddenMoment() =>
        Assert.Equal(
            GcStep.CollectHidden,
            Step(setting: "Auto", grownMb: GcPacer.AutoHiddenMb, hidden: true)
        );

    [Fact]
    public void Auto_SkipsAHiddenMomentWithLittleGarbage() =>
        Assert.Equal(
            GcStep.Hold,
            Step(setting: "Auto", grownMb: GcPacer.AutoHiddenMb - 1, hidden: true)
        );

    [Fact]
    public void Auto_CollectsAtTheCeiling() =>
        Assert.Equal(GcStep.CollectCeiling, Step(setting: "Auto", grownMb: 512));
}
