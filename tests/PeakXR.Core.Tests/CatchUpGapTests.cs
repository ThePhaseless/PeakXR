namespace PeakXR.Core.Tests;

public class CatchUpGapTests
{
    const float Least = 0.005f;

    // A held item's gap per physics step through vr.311-walk-turn; "=" marks a step with no new rendered frame.
    static (float[] Gaps, bool[] Fresh) Series(string steps)
    {
        var parts = steps.Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
        var gaps = new float[parts.Length];
        var fresh = new bool[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            fresh[i] = !parts[i].EndsWith('=');
            gaps[i] = float.Parse(
                parts[i].TrimEnd('='),
                System.Globalization.CultureInfo.InvariantCulture
            );
        }
        return (gaps, fresh);
    }

    [Fact]
    public void TheSwingsLagClosing_IsNoReversal()
    {
        // rel2-s4 inward, window steps 1-5: the swing's lag closes, the catch-up's hump rises and falls.
        var (g, f) = Series("0.037 0.026 0.042= 0.063 0.053 0.043 0.028");
        int start = CatchUpGap.RiseStart(g, f, 0, g.Length, Least);
        Assert.Equal(1, start);
        Assert.Equal(1, CatchUpGap.Reversals(g, f, start, 5, Least));
    }

    [Fact]
    public void AHumpThatPeaksAStepLater_ReadsTheSame()
    {
        // r311-base-4, which passed: the same path with its peak a step later.
        var (g, f) = Series("0.041 0.029 0.044 0.052 0.054 0.041= 0.027");
        int start = CatchUpGap.RiseStart(g, f, 0, g.Length, Least);
        Assert.Equal(0, CatchUpGap.Reversals(g, f, start, 5, Least));
    }

    [Fact]
    public void AGapThatFlipsStepToStep_StillReverses()
    {
        // #169: a body-only turn mixed with a rigid one jolted the item every step.
        var (g, f) = Series("0.040 0.020 0.045 0.020 0.050 0.022 0.048");
        int start = CatchUpGap.RiseStart(g, f, 0, g.Length, Least);
        Assert.True(CatchUpGap.Reversals(g, f, start, g.Length, Least) > 1);
        (g, f) = Series("0.010 0.030 0.012 0.035 0.011 0.040");
        start = CatchUpGap.RiseStart(g, f, 0, g.Length, Least);
        Assert.Equal(0, start);
        Assert.True(CatchUpGap.Reversals(g, f, start, g.Length, Least) > 1);
    }

    [Fact]
    public void AJitterAfterTheLowPoint_StillReverses()
    {
        // The swing's lag closes first, then the item flips step to step: only the close is left out.
        var (g, f) = Series("0.080 0.060 0.040 0.060 0.040 0.060 0.040");
        int start = CatchUpGap.RiseStart(g, f, 0, g.Length, Least);
        Assert.Equal(2, start);
        Assert.Equal(3, CatchUpGap.Reversals(g, f, start, g.Length, Least));
    }

    [Fact]
    public void AStepWithNoNewFrame_IsNotRead()
    {
        // Its target is the last frame's controller pose: 0.004-0.013 m off its neighbours.
        var (g, f) = Series("0.040 0.030 0.020= 0.045 0.050");
        Assert.Equal(1, CatchUpGap.RiseStart(g, f, 0, g.Length, Least));
        (g, f) = Series("0.020 0.030 0.010= 0.040 0.050 0.040");
        Assert.Equal(1, CatchUpGap.Reversals(g, f, 0, g.Length, Least));
    }

    [Fact]
    public void ASwingLagThatOnlyFalls_LeavesNoHumpToJudge()
    {
        // relr-311-1 inward: 0.122 m of the swing's lag at the push, falling through the catch-up and after it; between
        // rendered frames it never rises by 5 mm.
        var (g, f) = Series(
            "0.122 0.099= 0.092= 0.080 0.072= 0.075 0.053= 0.041= 0.033 0.025= 0.031= 0.034 0.040= 0.036 0.037= 0.030 0.021 0.020= 0.011 0.015= 0.007 0.006 0.006 0.008 0.004 0.007"
        );
        int start = CatchUpGap.RiseStart(g, f, 0, g.Length, Least);
        Assert.Equal(25, start);
        Assert.Equal(0, CatchUpGap.Reversals(g, f, start, 7, Least));
        Assert.Equal(0.007f, CatchUpGap.Peak(g, f, start, g.Length), 3);
    }

    [Fact]
    public void ASeriesThatNeverRises_StartsAtItsLastRead()
    {
        var (g, f) = Series("0.060 0.050 0.040= 0.030");
        Assert.Equal(3, CatchUpGap.RiseStart(g, f, 0, g.Length, Least));
        Assert.Equal(0, CatchUpGap.Reversals(g, f, 3, g.Length, Least));
    }

    [Fact]
    public void AHumpFromTheFirstStep_IsAllJudged()
    {
        // Outward: the gap starts near nothing and the catch-up's hump is the whole series.
        var (g, f) = Series("0.016 0.005 0.008= 0.021 0.039 0.043= 0.035 0.031= 0.023");
        int start = CatchUpGap.RiseStart(g, f, 0, g.Length, Least);
        Assert.Equal(1, start);
        Assert.Equal(0.039f, CatchUpGap.Peak(g, f, start, g.Length), 3);
        // A gap missing on a step (no controller-held pose) is no read.
        (g, f) = Series("-1 0.020 0.030 -1 0.040");
        Assert.Equal(1, CatchUpGap.RiseStart(g, f, 0, g.Length, Least));
        Assert.Equal(0.040f, CatchUpGap.Peak(g, f, 0, g.Length), 3);
    }
}
