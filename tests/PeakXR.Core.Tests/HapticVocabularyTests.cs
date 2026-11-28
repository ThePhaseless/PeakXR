namespace PeakXR.Core.Tests;

public class HapticVocabularyTests
{
    public static TheoryData<string> OneShots() =>
        new() { "Tick", "Thunk", "EndStop", "Deny", "Slip", "Alarm0", "Alarm1", "Rumble" };

    static HapticPulse[] Shot(string name) =>
        name switch
        {
            "Tick" => new[] { HapticVocabulary.Tick },
            "Thunk" => new[] { HapticVocabulary.Thunk() },
            "EndStop" => new[] { HapticVocabulary.EndStop },
            "Deny" => HapticVocabulary.Deny,
            "Slip" => HapticVocabulary.Slip,
            "Alarm0" => HapticVocabulary.AlarmPair(0f),
            "Alarm1" => HapticVocabulary.AlarmPair(1f),
            _ => new[] { HapticVocabulary.Rumble(0.01f, 2f) },
        };

    [Theory]
    [MemberData(nameof(OneShots))]
    public void NamedOneShots_SitBetweenFloorAndCeiling_AndLastLongEnough(string name)
    {
        foreach (var p in Shot(name))
        {
            Assert.InRange(p.Amplitude, HapticVocabulary.Floor, HapticVocabulary.Ceiling);
            Assert.True(p.Seconds >= HapticVocabulary.MinSeconds, name);
        }
    }

    [Fact]
    public void Shapes_MatchTheVocabulary()
    {
        Assert.Equal(0.2f, HapticVocabulary.Tick.Amplitude, 3);
        Assert.Equal(0.025f, HapticVocabulary.Tick.Seconds, 3);
        Assert.Equal(0.4f, HapticVocabulary.Thunk().Amplitude, 3);
        Assert.Equal(0.05f, HapticVocabulary.Thunk().Seconds, 3);
        Assert.Equal(0.45f, HapticVocabulary.EndStop.Amplitude, 3);
        Assert.Equal(0.035f, HapticVocabulary.EndStop.Seconds, 3);
        Assert.Equal(
            new[] { 0f, 0.07f, 0.14f },
            Array.ConvertAll(HapticVocabulary.Deny, p => p.At)
        );
        Assert.All(HapticVocabulary.Deny, p => Assert.Equal(0.5f, p.Amplitude, 3));
        float[] slip = { 0.5f, 0.43f, 0.36f, 0.29f, 0.22f };
        Assert.Equal(slip.Length, HapticVocabulary.Slip.Length);
        for (int i = 0; i < slip.Length; i++)
            Assert.Equal(slip[i], HapticVocabulary.Slip[i].Amplitude, 3);
        Assert.All(HapticVocabulary.Slip, p => Assert.Equal(0.05f, p.Seconds, 3));
    }

    [Fact]
    public void Slip_IsOneLongFadingBuzz()
    {
        // Each 50 ms pulse starts 45 ms after the last: an impulse replaces the one playing, so they run together.
        var s = HapticVocabulary.Slip;
        for (int i = 0; i < s.Length; i++)
        {
            Assert.Equal(0.045f * i, s[i].At, 3);
            if (i > 0)
                Assert.True(s[i].At < s[i - 1].At + s[i - 1].Seconds, "pulses overlap");
        }
        Assert.Equal(0.23f, s[^1].At + s[^1].Seconds, 3);
    }

    [Fact]
    public void ThunkAndRumble_AreClamped()
    {
        Assert.Equal(HapticVocabulary.Ceiling, HapticVocabulary.Thunk(2f).Amplitude);
        Assert.Equal(HapticVocabulary.Floor, HapticVocabulary.Thunk(0.01f).Amplitude);
        Assert.Equal(0.3f, HapticVocabulary.Thunk(0.3f).Amplitude, 3);
        var r = HapticVocabulary.Rumble(0.4f, 0.15f);
        Assert.Equal(0.4f, r.Amplitude, 3);
        Assert.Equal(0.15f, r.Seconds, 3);
        Assert.Equal(HapticVocabulary.MaxBurst, HapticVocabulary.Rumble(0.9f, 3f).Seconds);
        Assert.Equal(HapticVocabulary.Ceiling, HapticVocabulary.Rumble(0.9f, 3f).Amplitude);
        Assert.Equal(HapticVocabulary.MinSeconds, HapticVocabulary.Rumble(0.3f, 0f).Seconds);
    }

    [Theory]
    [InlineData(HapticPriority.Ambient)]
    [InlineData(HapticPriority.Cue)]
    [InlineData(HapticPriority.Alert)]
    public void Bound_LiftsFaintShortPulses_AndCapsStrongOnes(HapticPriority priority)
    {
        var faint = HapticVocabulary.Bound(new HapticPulse(0.1f, 0.03f, 0.01f), priority);
        Assert.Equal(HapticVocabulary.RampFloor, faint.Amplitude);
        Assert.Equal(HapticVocabulary.MinSeconds, faint.Seconds);
        Assert.Equal(0.1f, faint.At);
        var strong = HapticVocabulary.Bound(new HapticPulse(0f, 1f, 0.2f), priority);
        Assert.Equal(HapticVocabulary.Ceiling, strong.Amplitude);
        Assert.Equal(0.2f, strong.Seconds);
        Assert.Equal(0f, HapticVocabulary.Bound(new HapticPulse(0f, 0f, 0.1f), priority).Amplitude);
    }

    [Fact]
    public void Bound_EnvironmentHasNoFloor_ButTheCeiling()
    {
        var soft = HapticVocabulary.Bound(
            new HapticPulse(0f, 0.02f, 0.01f),
            HapticPriority.Environment
        );
        Assert.Equal(0.02f, soft.Amplitude);
        Assert.Equal(0.01f, soft.Seconds);
        Assert.Equal(
            HapticVocabulary.Ceiling,
            HapticVocabulary
                .Bound(new HapticPulse(0f, 1f, 0.2f), HapticPriority.Environment)
                .Amplitude
        );
    }

    [Fact]
    public void Bound_TreatsNaNAsSilence()
    {
        var p = HapticVocabulary.Bound(new HapticPulse(0f, float.NaN, 0.03f), HapticPriority.Cue);
        Assert.Equal(0f, p.Amplitude);
    }

    [Fact]
    public void RampTrain_SpeedsUpAndRises()
    {
        var r = new RampTrain();
        Assert.True(r.TryTick(0f, 0f, out var first));
        Assert.Equal(0.12f, first.Amplitude, 3);
        Assert.Equal(0.025f, first.Seconds, 3);
        // At 0 the slow interval (0.2 s) holds.
        Assert.False(r.TryTick(0.15f, 0f, out _));
        Assert.True(r.TryTick(0.25f, 0f, out _));
        // Near done the fast interval (0.1 s) applies to the wait already running.
        Assert.False(r.TryTick(0.3f, 1f, out _));
        Assert.True(r.TryTick(0.375f, 1f, out var last));
        Assert.Equal(0.25f, last.Amplitude, 3);
        Assert.True(last.Amplitude > first.Amplitude);
    }

    [Fact]
    public void RampTrain_ResetTicksAtOnce()
    {
        var r = new RampTrain();
        Assert.True(r.TryTick(10f, 0.5f, out _));
        Assert.False(r.TryTick(10.01f, 0.5f, out _));
        r.Reset();
        Assert.True(r.TryTick(10.02f, 0.5f, out _));
    }

    [Fact]
    public void StepWarningRamp_Runs012To022_At30Ms_Every03To01s()
    {
        var r = HapticVocabulary.StepWarningRamp();
        Assert.True(r.TryTick(0f, 0f, out var low));
        Assert.Equal(0.12f, low.Amplitude, 3);
        Assert.Equal(0.03f, low.Seconds, 3);
        Assert.False(r.TryTick(0.29f, 0f, out _));
        Assert.True(r.TryTick(0.3f, 0f, out _));
        Assert.True(r.TryTick(0.5f, 1f, out var high));
        Assert.Equal(0.22f, high.Amplitude, 3);
    }

    [Fact]
    public void AlarmTrain_GivesLubThenDub014Later()
    {
        var a = new AlarmTrain();
        Assert.True(a.TryTick(0f, 0f, out var lub));
        Assert.Equal(0.35f, lub.Amplitude, 3);
        Assert.Equal(0.03f, lub.Seconds, 3);
        Assert.False(a.TryTick(0.13f, 0f, out _));
        Assert.True(a.TryTick(0.14f, 0f, out var dub));
        Assert.Equal(lub.Amplitude, dub.Amplitude);
        // Nothing more until the next pair at the slow interval (0.8 s).
        Assert.False(a.TryTick(0.5f, 0f, out _));
        Assert.True(a.TryTick(0.8f, 0f, out _));
    }

    [Fact]
    public void AlarmTrain_DropsAStaleDub_WhenTheStreamStoppedAfterALub()
    {
        var a = new AlarmTrain();
        Assert.True(a.TryTick(0f, 0f, out _));
        // The stream stopped before the dub; the next episode opens with a fresh lub at its own urgency.
        Assert.True(a.TryTick(2f, 1f, out var lub));
        Assert.Equal(AlarmTrain.Amplitude(1f), lub.Amplitude);
        Assert.True(a.TryTick(2f + AlarmTrain.DubDelay, 1f, out var dub));
        Assert.Equal(lub.Amplitude, dub.Amplitude);
    }

    [Fact]
    public void AlarmTrain_PairIntervalShrinks_AndAmplitudeRises_WithUrgency()
    {
        Assert.Equal(0.8f, AlarmTrain.Interval(0f), 3);
        Assert.Equal(0.25f, AlarmTrain.Interval(1f), 3);
        Assert.Equal(0.25f, AlarmTrain.Interval(5f), 3);
        Assert.Equal(0.35f, AlarmTrain.Amplitude(0f), 3);
        Assert.Equal(0.5f, AlarmTrain.Amplitude(1f), 3);
        // The pair (dub plus its length) fits inside the fastest interval.
        Assert.True(AlarmTrain.DubDelay + AlarmTrain.Seconds < AlarmTrain.Interval(1f));
        var a = new AlarmTrain();
        int pulses = 0;
        for (float t = 0f; t < 1f; t += 1f / 90f)
            if (a.TryTick(t, 1f, out _))
                pulses++;
        Assert.Equal(8, pulses);
    }

    [Fact]
    public void AlarmTrain_ResetStartsAFreshPair()
    {
        var a = new AlarmTrain();
        Assert.True(a.TryTick(10f, 1f, out _));
        a.Reset();
        Assert.True(a.TryTick(10.01f, 1f, out var lub));
        Assert.Equal(AlarmTrain.Amplitude(1f), lub.Amplitude);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    [InlineData(3f)]
    public void AlarmPair_IsTwoSteps014Apart_WithTheTrainsAmplitude(float urgency)
    {
        var pair = HapticVocabulary.AlarmPair(urgency);
        Assert.Equal(2, pair.Length);
        Assert.Equal(0f, pair[0].At);
        Assert.Equal(AlarmTrain.DubDelay, pair[1].At, 3);
        foreach (var p in pair)
        {
            Assert.Equal(AlarmTrain.Amplitude(urgency), p.Amplitude, 3);
            Assert.Equal(0.03f, p.Seconds, 3);
        }
    }

    [Fact]
    public void OnsetGate_FiresOncePerStream_AndAgainAfterAGap()
    {
        var g = new OnsetGate(0.5f);
        int hits = 0;
        for (float t = 0f; t < 2f; t += 0.02f)
            if (g.Hit(t))
                hits++;
        Assert.Equal(1, hits);
        Assert.False(g.Hit(2.3f));
        Assert.True(g.Hit(2.81f));
    }

    [Theory]
    [InlineData(true, true, true, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, false, true)]
    [InlineData(false, true, true, false)]
    [InlineData(false, false, true, true)]
    [InlineData(false, false, false, false)]
    public void HandPick_OffHandIfItQualifies_ElseTheOneThatDoes(
        bool leftOk,
        bool rightOk,
        bool offLeft,
        bool expectLeft
    ) => Assert.Equal(expectLeft, HandPick.One(leftOk, rightOk, offLeft));

    [Fact]
    public void Distinct_DenyIsTheOnlyTriple_AlarmTheOnlyPair()
    {
        Assert.Equal(3, HapticVocabulary.Deny.Length);
        Assert.Equal(2, HapticVocabulary.AlarmPair(1f).Length);
        // Slip is one long fading buzz, not Deny's rhythm.
        var slip = HapticVocabulary.Slip;
        Assert.Equal(5, slip.Length);
        for (int i = 1; i < slip.Length; i++)
        {
            Assert.Equal(0.045f, slip[i].At - slip[i - 1].At, 3);
            Assert.True(slip[i].Amplitude < slip[i - 1].Amplitude, "slip fades");
        }
        // Single pulses tell apart by length and weight.
        Assert.True(HapticVocabulary.Thunk().Seconds > HapticVocabulary.Tick.Seconds);
        Assert.True(HapticVocabulary.Thunk().Amplitude > HapticVocabulary.Tick.Amplitude);
        Assert.True(HapticVocabulary.EndStop.Amplitude > HapticVocabulary.Thunk().Amplitude);
    }
}
