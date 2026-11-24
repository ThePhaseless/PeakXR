namespace PeakXR.Core.Tests;

public class PerfSweepTests
{
    [Fact]
    public void SummarizesPercentilesMaxAndSpikes()
    {
        // 100 frames: 96 at 10 ms, then 16, 20, 30 and 40 ms.
        var ms = new float[128];
        for (int i = 0; i < 96; i++)
            ms[i] = 10f;
        ms[96] = 16f;
        ms[97] = 20f;
        ms[98] = 30f;
        ms[99] = 40f;
        var s = PerfSweep.Summarize(ms, 100, overMs: 25f);
        Assert.Equal(100, s.Count);
        Assert.Equal(10f, s.P50);
        Assert.Equal(10f, s.P95);
        Assert.Equal(30f, s.P99);
        Assert.Equal(40f, s.Max);
        Assert.Equal(10.66f, s.Mean, 2);
        Assert.Equal(2, s.Over); // 30 and 40 ms pass 25 ms
        Assert.Equal(4, s.Spikes); // 16, 20, 30, 40 pass 1.5x the median
        Assert.Equal(15f, s.SpikeMs);
    }

    [Fact]
    public void SummarizeLeavesTheSamplesInOrderAndTakesNone()
    {
        var ms = new[] { 3f, 1f, 2f };
        PerfSweep.Summarize(ms, 3, 0f);
        Assert.Equal(new[] { 3f, 1f, 2f }, ms);
        var empty = PerfSweep.Summarize(ms, 0, 5f);
        Assert.Equal(0, empty.Count);
        Assert.Equal(0, empty.Over); // no limit, no count
    }

    [Fact]
    public void ParsesNamedVariantsWithDottedSections()
    {
        Assert.True(
            PerfSweep.TryParse(
                "msaa-1:Render.MSAA=1; hud:UI.HUD.HudMode=Body,Avatar.OwnBody=Vanilla",
                out var v,
                out var bad
            )
        );
        Assert.Null(bad);
        Assert.Equal(2, v.Length);
        Assert.Equal("msaa-1", v[0].Name);
        Assert.Equal(new PerfSet("Render", "MSAA", "1"), Assert.Single(v[0].Sets));
        Assert.Equal("hud", v[1].Name);
        Assert.Equal(new PerfSet("UI.HUD", "HudMode", "Body"), v[1].Sets[0]);
        Assert.Equal(new PerfSet("Avatar", "OwnBody", "Vanilla"), v[1].Sets[1]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("noname")]
    [InlineData("a:NoSection=1")]
    [InlineData("a:Render.MSAA")]
    [InlineData(":Render.MSAA=1")]
    public void RefusesABadSpec(string spec)
    {
        Assert.False(PerfSweep.TryParse(spec, out _, out var bad));
        Assert.NotNull(bad);
    }

    [Fact]
    public void ReferenceIsTheMeanOfTheBaselinesAroundAVariant()
    {
        //                 base  var  var  base var
        var values = new[] { 10f, 99f, 99f, 14f, 99f };
        var isBase = new[] { true, false, false, true, false };
        Assert.Equal(12f, PerfSweep.Reference(values, isBase, 1));
        Assert.Equal(12f, PerfSweep.Reference(values, isBase, 2));
        Assert.Equal(14f, PerfSweep.Reference(values, isBase, 4)); // none after: the one before
        Assert.True(float.IsNaN(PerfSweep.Reference(new[] { 1f }, new[] { false }, 0)));
    }

    [Fact]
    public void ReferenceSkipsBaselinesThatReportedNothing()
    {
        var values = new[] { 10f, 99f, float.NaN };
        var isBase = new[] { true, false, true };
        Assert.Equal(10f, PerfSweep.Reference(values, isBase, 1));
    }
}
