namespace PeakXR.Core.Tests;

public class ShimmerScoreTests
{
    [Fact]
    public void EdgeMask_marks_only_the_border_of_the_shadow()
    {
        // 6x1: the left half is 40 darker with shadows on.
        float[] off = [100, 100, 100, 100, 100, 100];
        float[] on = [60, 60, 60, 100, 100, 100];
        var edge = ShimmerScore.EdgeMask(on, off, 6, 1, threshold: 8f, radius: 1);
        Assert.Equal([false, false, true, true, false, false], edge);
    }

    [Fact]
    public void Flicker_is_zero_for_a_steady_drift_and_counts_back_and_forth()
    {
        // Pixel 0 drifts one way (a shadow that moves), pixel 1 jumps there and back (a shimmer), pixel 2 holds.
        float[][] frames =
        [
            [0, 0, 5],
            [10, 10, 5],
            [20, 0, 5],
            [30, 10, 5],
        ];
        bool[] edge = [true, true, false];
        var (onEdge, rest) = ShimmerScore.Flicker(ShimmerScore.Wasted(frames), edge);
        // Pixel 1: total variation 30, net 10, over 3 steps, averaged with pixel 0's 0.
        Assert.Equal((30f - 10f) / 3f / 2f, onEdge, 4);
        Assert.Equal(0f, rest, 4);
    }
}
