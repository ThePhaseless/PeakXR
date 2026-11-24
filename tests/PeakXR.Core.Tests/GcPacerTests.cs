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
        // A fade or a scene load hides the stall: a small fixed budget takes it at the game's own interval.
        Assert.Equal(GcStep.CollectHidden, Step(grownMb: GcPacer.GameIntervalMb, hidden: true));

    [Fact]
    public void HiddenMoment_WithLittleGarbage_Holds() =>
        // Back-to-back fades do not each pay for a collection, nor more often than the game would.
        Assert.Equal(GcStep.Hold, Step(grownMb: GcPacer.GameIntervalMb - 1, hidden: true));

    [Fact]
    public void HiddenMoment_LargeBudget_WaitsForAnEighth() =>
        Assert.Equal(GcStep.Hold, Step(setting: "1024", grownMb: 127, hidden: true));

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
        Assert.Equal(
            ceiling == 0 ? 0 : Math.Max(GcPacer.GameIntervalMb, ceiling / GcPacer.HiddenShare),
            plan.HiddenMb
        );
    }

    [Theory]
    [InlineData("off")]
    [InlineData("OFF")]
    [InlineData(" False ")]
    [InlineData("no")]
    [InlineData("None")]
    public void OffWords_AreOff(string setting)
    {
        var plan = GcPacer.Plan(setting, Ram32, incremental: false);
        Assert.False(plan.Auto);
        Assert.Equal(0, plan.CeilingMb);
    }

    [Theory]
    [InlineData("Auto", "Auto", true)]
    [InlineData(" auto ", "Auto", true)]
    [InlineData("", "Auto", true)]
    [InlineData(null, "Auto", true)]
    [InlineData("lots", "Auto", false)]
    [InlineData("12.5", "Auto", false)]
    [InlineData("0", "0", true)]
    [InlineData("-3", "0", true)]
    [InlineData("Off", "0", true)]
    [InlineData("none", "0", true)]
    [InlineData("16", "128", true)]
    [InlineData("128", "128", true)]
    [InlineData("192", "128", true)]
    [InlineData("200", "256", true)]
    [InlineData(" 256 ", "256", true)]
    [InlineData("300", "256", true)]
    [InlineData("384", "256", true)]
    [InlineData("400", "512", true)]
    [InlineData("768", "512", true)]
    [InlineData("800", "1024", true)]
    [InlineData("99999", "1024", true)]
    public void Choice_SnapsASavedValueToTheList(string saved, string choice, bool readable)
    {
        Assert.Equal(choice, GcPacer.Choice(saved, out bool read));
        Assert.Equal(readable, read);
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
        Assert.Equal(GcPacer.GameIntervalMb, plan.HiddenMb);
    }

    [Theory]
    // SystemInfo.systemMemorySize reads under the nominal size, and a GPU that shares the memory takes its share
    // off too: each machine stays in the tier of its nominal size.
    [InlineData(0, 0)]
    [InlineData(7600, 0)]
    [InlineData(8192, 0)]
    [InlineData(9215, 0)]
    [InlineData(9216, 256)] // 12 GB with 3 GB taken by the GPU
    [InlineData(11700, 256)] // 12 GB
    [InlineData(12000, 256)] // 16 GB with 4 GB taken by the GPU
    [InlineData(15800, 256)]
    [InlineData(16384, 256)]
    [InlineData(18431, 256)]
    [InlineData(18432, 512)] // 24 GB with 6 GB taken by the GPU
    [InlineData(23400, 512)] // 24 GB, which read 256 before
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
            Step(setting: "Auto", grownMb: GcPacer.GameIntervalMb, hidden: true)
        );

    [Fact]
    public void Auto_SkipsAHiddenMomentWithLittleGarbage() =>
        Assert.Equal(
            GcStep.Hold,
            Step(setting: "Auto", grownMb: GcPacer.GameIntervalMb - 1, hidden: true)
        );

    [Fact]
    public void Auto_CollectsAtTheCeiling() =>
        Assert.Equal(GcStep.CollectCeiling, Step(setting: "Auto", grownMb: 512));
}
