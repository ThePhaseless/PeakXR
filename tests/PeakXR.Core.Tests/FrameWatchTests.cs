namespace PeakXR.Core.Tests;

public class FrameWatchTests
{
    const int Frames = 200;

    /// <summary>Steady frames; <paramref name="last"/> is when the last one went out.</summary>
    static FrameWatch Steady(double intervalMs, out double last)
    {
        var watch = new FrameWatch();
        last = 0;
        for (int i = 1; i <= Frames; i++)
        {
            last = i * intervalMs;
            watch.Submitted(last);
        }
        return watch;
    }

    [Fact]
    public void Nothing_is_due_before_the_first_frame_or_after_a_reset()
    {
        var watch = new FrameWatch();
        watch.Started(5);
        Assert.Equal(double.PositiveInfinity, watch.DueInMs(10_000));

        watch = Steady(10, out double last);
        watch.Reset();
        watch.Started(last + 5);
        Assert.Equal(double.PositiveInfinity, watch.DueInMs(last + 10_000));
    }

    [Theory]
    [InlineData(8.33)]
    [InlineData(33.3)] // a steady 30 fps game is never interrupted
    public void Due_after_twice_the_usual_interval(double intervalMs)
    {
        var watch = Steady(intervalMs, out double last);
        Assert.InRange(watch.DueInMs(last) / intervalMs, 1.99, 2.01);
    }

    [Fact]
    public void A_long_stall_stays_due_and_hardly_moves_the_next_limit()
    {
        var watch = Steady(10, out double last);
        double limit = watch.DueInMs(last);
        for (double late = 20.5; late <= 4000; late += 0.5)
            Assert.True(watch.DueInMs(last + late) <= 0, $"not due {late} ms after the last frame");

        watch.Submitted(last + 4000);
        Assert.InRange(watch.DueInMs(last + 4000) - limit, 0, 2.0 * 50 / 16);
    }

    [Fact]
    public void A_frame_the_runtime_let_in_late_gets_an_interval_of_its_own()
    {
        var watch = Steady(10, out double last);
        double started = last + 200;
        watch.Started(started);
        Assert.InRange(watch.DueInMs(started), 9.9, 10.1);
        Assert.True(watch.DueInMs(started + 11) <= 0);
    }
}
