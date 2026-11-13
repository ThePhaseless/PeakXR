namespace PeakXR.Core.Tests;

public class StaminaHapticsTests
{
    const float Step = 0.01f;

    /// <summary>Runs <paramref name="seconds"/> of frames from <paramref name="start"/>; counts each cue kind.</summary>
    static int Count(
        StaminaHaptics h,
        StaminaCue kind,
        float stamina,
        bool outOf,
        float slide,
        float seconds,
        float start = 0f
    )
    {
        int n = 0;
        for (int i = 0; i < (int)(seconds / Step); i++)
        {
            if (h.Update(stamina, outOf, slide, start + i * Step, out _) == kind)
                n++;
        }
        return n;
    }

    [Theory]
    [InlineData(0.8f)]
    [InlineData(0.16f)]
    public void AboveTheThreshold_NoCue(float stamina)
    {
        var h = new StaminaHaptics();
        for (int i = 0; i < 300; i++)
            Assert.Equal(StaminaCue.None, h.Update(stamina, false, 0f, i * Step, out _));
    }

    [Fact]
    public void BelowFifteenPercent_PlaysTheAlarmAtAlert()
    {
        var h = new StaminaHaptics();
        Assert.Equal(StaminaCue.Alarm, h.Update(0.14f, false, 0f, 0f, out var p));
        Assert.Equal(HapticPriority.Alert, h.Priority);
        Assert.Equal(AlarmTrain.Seconds, p.Seconds);
        Assert.InRange(p.Amplitude, HapticVocabulary.Floor, HapticVocabulary.Ceiling);
    }

    [Fact]
    public void Alarm_HoldsTo25Percent_ThenStops_AndDoesNotRestartUntilBelow15()
    {
        var h = new StaminaHaptics();
        Assert.True(Count(h, StaminaCue.Alarm, 0.1f, false, 0f, 1f) > 0);
        // Hysteresis: rising back over 15% keeps it on.
        Assert.True(Count(h, StaminaCue.Alarm, 0.2f, false, 0f, 2f, 1f) > 0);
        Assert.Equal(0, Count(h, StaminaCue.Alarm, 0.26f, false, 0f, 1f, 3f));
        // Off again: 20% from above stays quiet.
        Assert.Equal(0, Count(h, StaminaCue.Alarm, 0.2f, false, 0f, 2f, 4f));
    }

    [Fact]
    public void Alarm_IsLubDubPairs_FasterAsStaminaDrops()
    {
        int low = Count(new StaminaHaptics(), StaminaCue.Alarm, 0.12f, false, 0f, 4f);
        int lower = Count(new StaminaHaptics(), StaminaCue.Alarm, 0.01f, false, 0f, 4f);
        Assert.True(low > 0);
        Assert.True(lower > low, $"{lower} <= {low}");
    }

    [Fact]
    public void OutOfStamina_PlaysAtFullUrgency()
    {
        var h = new StaminaHaptics();
        float first = -1f,
            second = -1f,
            max = 0f;
        for (int i = 0; i < 100; i++)
        {
            float now = i * Step;
            if (h.Update(0f, true, 0f, now, out var p) != StaminaCue.Alarm)
                continue;
            max = MathF.Max(max, p.Amplitude);
            if (first < 0f)
                first = now;
            else if (second < 0f)
                second = now;
        }
        Assert.Equal(AlarmTrain.Amplitude(1f), max, 3);
        // The dub follows the lub at the ALARM spacing.
        Assert.Equal(AlarmTrain.DubDelay, second - first, 2);
    }

    [Fact]
    public void Slide_OneSlipAtItsStart_ThenATickEvery300Ms()
    {
        var h = new StaminaHaptics();
        Assert.Equal(StaminaCue.SlipStart, h.Update(0.8f, false, 5f, 0f, out _));
        Assert.Equal(HapticPriority.Alert, h.Priority);
        int slips = 0,
            ticks = 0;
        for (int i = 1; i < 100; i++)
        {
            var cue = h.Update(0.8f, false, 5f, i * Step, out var p);
            if (cue == StaminaCue.SlipStart)
                slips++;
            if (cue == StaminaCue.SlideTick)
            {
                ticks++;
                Assert.Equal(HapticPriority.Cue, h.Priority);
                Assert.Equal(HapticVocabulary.Tick, p);
            }
        }
        Assert.Equal(0, slips);
        // 0.3, 0.6 and 0.9 s.
        Assert.Equal(3, ticks);
    }

    [Fact]
    public void Slide_RearmsWhenItEnds()
    {
        var h = new StaminaHaptics();
        Assert.Equal(StaminaCue.SlipStart, h.Update(0.8f, false, 5f, 0f, out _));
        Assert.Equal(StaminaCue.None, h.Update(0.8f, false, 0.5f, 0.1f, out _));
        Assert.Equal(StaminaCue.SlipStart, h.Update(0.8f, false, 5f, 0.2f, out _));
    }

    [Fact]
    public void Slide_TakesThePlaceOfTheAlarm()
    {
        var h = new StaminaHaptics();
        Assert.Equal(0, Count(h, StaminaCue.Alarm, 0f, true, 5f, 1f));
    }

    [Theory]
    [InlineData(0f, true, 0f)]
    [InlineData(0.8f, false, 5f)]
    [InlineData(0.1f, false, 0f)]
    public void Warnings_SurviveEssential(float stamina, bool outOf, float slide)
    {
        var h = new StaminaHaptics();
        Assert.NotEqual(StaminaCue.None, h.Update(stamina, outOf, slide, 0f, out _));
        // Essential drops only background feel; running out on a wall is a warning the hand must get.
        Assert.True(HapticScale.Plays(HapticDetail.Essential, h.Priority));
    }

    [Fact]
    public void Reset_StartsOver()
    {
        var h = new StaminaHaptics();
        Assert.Equal(StaminaCue.SlipStart, h.Update(0.8f, false, 5f, 0f, out _));
        h.Reset();
        Assert.Equal(StaminaCue.SlipStart, h.Update(0.8f, false, 5f, 0.01f, out _));
        h.Update(0.1f, false, 0f, 0.02f, out _);
        h.Reset();
        Assert.Equal(StaminaCue.None, h.Update(0.2f, false, 0f, 0.03f, out _));
    }
}
