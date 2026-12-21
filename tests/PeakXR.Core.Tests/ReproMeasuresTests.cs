namespace PeakXR.Core.Tests;

public class ReproMeasuresTests
{
    [Fact]
    public void PitchOffAim_IsSignedInTheAimsVerticalPlane()
    {
        // Aim level along +Z, right +X: a line 45 degrees below reads -45, above +30; sideways lean is ignored.
        var fwd = Vector3.UnitZ;
        var right = Vector3.UnitX;
        Assert.Equal(-45f, ReproMeasures.PitchOffAim(new Vector3(0f, -1f, 1f), fwd, right), 3);
        Assert.Equal(
            30f,
            ReproMeasures.PitchOffAim(new Vector3(0.7f, MathF.Tan(MathF.PI / 6f), 1f), fwd, right),
            3
        );
        Assert.Equal(0f, ReproMeasures.PitchOffAim(new Vector3(1f, 0f, 1f), fwd, right), 3);
    }

    [Fact]
    public void PitchOffAim_FollowsATiltedAim()
    {
        // Aim pitched 40 degrees up: a level line is 40 degrees below it.
        float a = 40f * MathF.PI / 180f;
        var fwd = new Vector3(0f, MathF.Sin(a), MathF.Cos(a));
        Assert.Equal(-40f, ReproMeasures.PitchOffAim(Vector3.UnitZ, fwd, Vector3.UnitX), 3);
    }

    [Fact]
    public void Dropouts_CountShortDipsUnderHalfTheMedian()
    {
        // Median 10: a 2-frame dip to 3 that comes back counts; a dip that never comes back, or a slow 8-frame one, does not.
        float[] trace =
        [
            10,
            10,
            3,
            3,
            10,
            10,
            10,
            10,
            10,
            10,
            2,
            2,
            2,
            2,
            2,
            2,
            2,
            2,
            10,
            10,
            10,
            10,
            10,
            10,
            10,
            10,
            10,
            10,
            4,
        ];
        Assert.Equal(1, ReproMeasures.Dropouts(trace, 0.5f, 6));
    }

    [Fact]
    public void Dropouts_IsZeroForAFlatOrEmptyTrace()
    {
        Assert.Equal(0, ReproMeasures.Dropouts([5, 5, 5, 5], 0.5f, 6));
        Assert.Equal(0, ReproMeasures.Dropouts([], 0.5f, 6));
        Assert.Equal(0, ReproMeasures.Dropouts([0, 0, 0], 0.5f, 6));
    }

    [Fact]
    public void RatioOutside_CountsFramesOffTheBand()
    {
        float[] l = [10, 10, 10, 10, 0];
        float[] r = [10, 5, 20, 12, 0];
        // 10/5 = 2 and 10/20 = 0.5 are out; 0/0 has no glow in either eye and does not count.
        Assert.Equal(2, ReproMeasures.RatioOutside(l, r, 0.7f, 1.4f, 0.5f));
    }

    [Fact]
    public void RisingEdges_CountsFalseToTrue()
    {
        Assert.Equal(2, ReproMeasures.RisingEdges([false, true, true, false, true, false]));
        Assert.Equal(0, ReproMeasures.RisingEdges([true, true]));
    }
}
