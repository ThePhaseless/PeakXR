namespace PeakXR.Core.Tests;

public class HapticMixTests
{
    [Fact]
    public void Felt_IsTheFeltValueTimesTheSlider_Clamped()
    {
        // Vocabulary values are felt at the default slider: no hidden scale.
        Assert.Equal(1f, HapticScale.DefaultStrength);
        Assert.Equal(0.2f, HapticScale.Felt(0.2f, HapticScale.DefaultStrength), 5);
        Assert.Equal(0.1f, HapticScale.Felt(0.2f, 0.5f), 5);
        Assert.Equal(0f, HapticScale.Felt(0.2f, 0f));
        // The ceiling (0.5) reaches full strength at the top of the slider.
        Assert.Equal(1f, HapticScale.Felt(HapticVocabulary.Ceiling, HapticScale.MaxStrength), 5);
        Assert.Equal(1f, HapticScale.Felt(0.9f, HapticScale.MaxStrength));
    }

    [Fact]
    public void Channel_AFreeHandTakesAnything()
    {
        var ch = new HapticChannel();
        Assert.True(ch.Allow(HapticPriority.Ambient, 10f, 0.05f));
    }

    [Fact]
    public void Channel_HeldWhileAPatternRuns_EvenAfterItsOwnPulses()
    {
        // The stamina beat at Alert checks Held and yields, so the refusal triple is never cut.
        var ch = new HapticChannel();
        Assert.False(ch.Held(10f));
        ch.Hold(HapticPriority.Alert, 10f, 0.3f);
        Assert.True(ch.Allow(HapticPriority.Alert, 10.01f, 0.02f));
        Assert.True(ch.Held(10.2f));
        Assert.False(ch.Held(10.31f));
        // A plain pulse is not a held pattern.
        var plain = new HapticChannel();
        Assert.True(plain.Allow(HapticPriority.Alert, 10f, 0.3f));
        Assert.False(plain.Held(10.1f));
    }

    [Fact]
    public void Channel_LowerNeverCutsAHigherOneStillPlaying()
    {
        var ch = new HapticChannel();
        ch.Hold(HapticPriority.Alert, 10f, 0.16f);
        Assert.False(ch.Allow(HapticPriority.Cue, 10.05f, 0.03f));
        Assert.False(ch.Allow(HapticPriority.Ambient, 10.1f, 0.05f));
        // Equal or higher takes over: the refusal's own next pulse.
        Assert.True(ch.Allow(HapticPriority.Alert, 10.07f, 0.02f));
        // The hold keeps its end: the pattern's later pulses still block lower ones.
        Assert.False(ch.Allow(HapticPriority.Cue, 10.12f, 0.03f));
        Assert.True(ch.Allow(HapticPriority.Cue, 10.17f, 0.03f));
    }

    [Fact]
    public void ChuteTug_IsNeverDroppedByAFallingAlarm_AndTheAlarmWaitsItOut()
    {
        // vr.215: the falling alarm's pulse (Alert) was still playing when the chute opened, and the tug at Cue was
        // dropped; a player must feel the chute open.
        var alarm = new HapticChannel();
        Assert.True(alarm.Allow(HapticPriority.Alert, 10f, 0.03f));
        Assert.False(alarm.Allow(HapticPriority.Cue, 10.01f, HapticVocabulary.ChuteTug.Seconds));

        var ch = new HapticChannel();
        Assert.True(ch.Allow(HapticPriority.Alert, 10f, 0.03f));
        Assert.True(
            ch.Allow(HapticVocabulary.ChuteTugPriority, 10.01f, HapticVocabulary.ChuteTug.Seconds)
        );
        ch.Hold(HapticVocabulary.ChuteTugPriority, 10.01f, HapticVocabulary.ChuteTug.Seconds);
        // The alarm train checks Held and yields for the tug's whole length (Affordance.Danger).
        Assert.True(ch.Held(10.01f + HapticVocabulary.ChuteTug.Seconds - 0.01f));
        Assert.False(ch.Held(10.01f + HapticVocabulary.ChuteTug.Seconds + 0.01f));
    }

    [Fact]
    public void Channel_AmbientDucksUnderCues_ForAMomentAfterToo()
    {
        var ch = new HapticChannel();
        Assert.True(ch.Allow(HapticPriority.Cue, 10f, 0.04f));
        Assert.False(ch.Allow(HapticPriority.Ambient, 10.02f, 0.05f));
        // Just after the cue ended: still ducked, so the cue reads alone.
        Assert.False(
            ch.Allow(HapticPriority.Ambient, 10.04f + HapticChannel.DuckTail * 0.5f, 0.05f)
        );
        Assert.True(
            ch.Allow(HapticPriority.Ambient, 10.04f + HapticChannel.DuckTail + 0.01f, 0.05f)
        );
        // Ambient after ambient is never held back.
        Assert.True(ch.Allow(HapticPriority.Ambient, 10.2f, 0.05f));
        Assert.True(ch.Allow(HapticPriority.Ambient, 10.21f, 0.05f));
    }

    [Fact]
    public void Channel_ARefusalCutsAmbientAndCues()
    {
        var ch = new HapticChannel();
        Assert.True(ch.Allow(HapticPriority.Ambient, 10f, 0.3f));
        Assert.True(ch.Allow(HapticPriority.Alert, 10.01f, 0.02f));
        Assert.True(ch.Allow(HapticPriority.Cue, 10.2f, 0.02f));
        Assert.True(ch.Allow(HapticPriority.Alert, 10.205f, 0.02f));
    }

    [Fact]
    public void Channel_ARefusalPatternSurvivesAHeartbeatEveryFrame()
    {
        // The refusal triple held for its whole length while an ambient beat asks every frame at 90 Hz.
        var ch = new HapticChannel();
        var pattern = DenyHaptics.Deny;
        float start = 10f;
        float length = pattern[^1].At + pattern[^1].Seconds;
        ch.Hold(HapticPriority.Alert, start, length);
        int next = 0;
        int sent = 0;
        for (float now = start; now < start + 0.5f; now += 1f / 90f)
        {
            if (next < pattern.Length && now - start >= pattern[next].At)
            {
                Assert.True(ch.Allow(HapticPriority.Alert, now, pattern[next].Seconds));
                next++;
                sent++;
            }
            bool ambient = ch.Allow(HapticPriority.Ambient, now, 0.05f);
            if (now < start + length + HapticChannel.DuckTail)
                Assert.False(ambient, $"ambient cut in at {now - start:0.000} s");
        }
        Assert.Equal(pattern.Length, sent);
    }

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    [InlineData(1.5f)]
    public void Alert_IsFeltAboveAUiTick_AtAnySlider(float strength)
    {
        float tick = HapticScale.Felt(HapticVocabulary.Tick.Amplitude, strength);
        foreach (var p in DenyHaptics.Deny)
            Assert.True(HapticScale.Felt(p.Amplitude, strength) > tick, "deny");
        foreach (var p in DenyHaptics.Slip)
            Assert.True(HapticScale.Felt(p.Amplitude, strength) > tick, "slip");
        Assert.True(HapticScale.Felt(AlarmTrain.Amplitude(0f), strength) > tick, "alarm");
    }

    [Fact]
    public void Deny_DeliversHalf_At30Ms_KeepingItsRhythm()
    {
        foreach (var p in DenyHaptics.Deny)
        {
            Assert.Equal(0.5f, HapticScale.Felt(p.Amplitude, 1f), 3);
            Assert.Equal(0.03f, p.Seconds, 3);
        }
        Assert.Equal(new[] { 0f, 0.07f, 0.14f }, Array.ConvertAll(DenyHaptics.Deny, p => p.At));
    }

    [Fact]
    public void Alert_IsTheStrongestCueFeel_AndAboveEveryUiTick()
    {
        float deny = DenyHaptics.Deny[0].Amplitude;
        Assert.True(new RampTrain().TryTick(0f, 1f, out var rampTop));
        Assert.True(deny >= CueHaptics.EndStop.Amplitude);
        Assert.True(deny >= CueHaptics.Contact.Amplitude);
        Assert.True(deny >= HapticVocabulary.Tick.Amplitude);
        Assert.True(deny >= HapticVocabulary.Thunk().Amplitude);
        Assert.True(deny >= rampTop.Amplitude);
        Assert.True(AlarmTrain.Amplitude(1f) >= rampTop.Amplitude);
    }

    [Theory]
    [InlineData(HapticDetail.Full, HapticPriority.Ambient, true)]
    [InlineData(HapticDetail.Full, HapticPriority.Cue, true)]
    [InlineData(HapticDetail.Full, HapticPriority.Alert, true)]
    [InlineData(HapticDetail.Essential, HapticPriority.Ambient, false)]
    [InlineData(HapticDetail.Essential, HapticPriority.Cue, true)]
    [InlineData(HapticDetail.Essential, HapticPriority.Alert, true)]
    public void Essential_DropsOnlyAmbientFeel(
        HapticDetail detail,
        HapticPriority priority,
        bool plays
    ) => Assert.Equal(plays, HapticScale.Plays(detail, priority));
}

public class SteadyRumbleTests
{
    [Fact]
    public void EachImpulseOutlastsTheNextRefresh_SoTheRumbleHasNoGaps()
    {
        // A refresh can land a frame late (90 Hz: 11 ms, a hitch: more); the impulse must still be playing then.
        Assert.True(SteadyRumble.Seconds >= SteadyRumble.Refresh + 0.05f);
    }

    [Fact]
    public void RefreshesKeepTheChannel_AtAmbientPriority()
    {
        var channel = new HapticChannel();
        for (int i = 0; i < 20; i++)
            Assert.True(
                channel.Allow(
                    HapticPriority.Ambient,
                    i * SteadyRumble.Refresh,
                    SteadyRumble.Seconds
                )
            );
    }

    [Fact]
    public void EnvironmentRumble_YieldsToAmbientBeats_AndResumesRightAfter()
    {
        var ch = new HapticChannel();
        Assert.True(ch.Allow(HapticPriority.Environment, 10f, SteadyRumble.Seconds));
        // A heartbeat takes the hand over a playing rumble; the rumble waits it out, then carries on.
        Assert.True(ch.Allow(HapticPriority.Ambient, 10.01f, 0.1f));
        Assert.False(ch.Allow(HapticPriority.Environment, 10.05f, SteadyRumble.Seconds));
        Assert.True(ch.Allow(HapticPriority.Environment, 10.12f, SteadyRumble.Seconds));
    }

    [Fact]
    public void EnvironmentRumble_DucksUnderCues_ForTheTail()
    {
        var ch = new HapticChannel();
        Assert.True(ch.Allow(HapticPriority.Cue, 10f, 0.05f));
        Assert.False(
            ch.Allow(HapticPriority.Environment, 10.05f + HapticChannel.DuckTail * 0.5f, 0.15f)
        );
        Assert.True(ch.Allow(HapticPriority.Environment, 10.06f + HapticChannel.DuckTail, 0.15f));
    }

    [Fact]
    public void ProgressTicks_DoNotDuckTheEnvironmentRumble()
    {
        // A hold's progress ticks come every 0.1-0.2 s: with the tail after each, the fire rumble all but stopped.
        var ch = new HapticChannel();
        Assert.True(
            ch.Allow(HapticPriority.Cue, 10f, HapticVocabulary.MinSeconds, duckTail: false)
        );
        Assert.True(
            ch.Allow(HapticPriority.Environment, 10f + HapticVocabulary.MinSeconds + 0.005f, 0.2f)
        );
    }

    [Theory]
    [InlineData(HapticDetail.Full, true)]
    [InlineData(HapticDetail.Essential, false)]
    public void Essential_DropsTheEnvironmentRumble(HapticDetail detail, bool plays) =>
        Assert.Equal(plays, HapticScale.Plays(detail, HapticPriority.Environment));

    [Fact]
    public void Frame_RisingPrioritiesInOneFrame_SendOnlyTheTop()
    {
        // #172: Ambient, Cue and Alert in one frame each passed the channel and reached the runtime.
        var slot = new HapticFrame();
        Assert.False(slot.Offer(HapticPriority.Ambient, 0.1f, 0.05f, 7));
        Assert.True(slot.Offer(HapticPriority.Cue, 0.2f, 0.06f, 7));
        Assert.True(slot.Offer(HapticPriority.Alert, 0.3f, 0.07f, 7));
        Assert.True(slot.Take(7, out float a, out float sec));
        Assert.Equal(0.3f, a);
        Assert.Equal(0.07f, sec);
        // The pulse log names what went out, so a lost cue is not mistaken for background feel (#327).
        Assert.Equal(HapticPriority.Alert, slot.Priority);
        Assert.False(slot.Take(7, out _, out _));
    }

    [Fact]
    public void Frame_ALowerPulseAfterAHigherOne_IsLostAndChangesNothing()
    {
        var slot = new HapticFrame();
        slot.Offer(HapticPriority.Alert, 0.3f, 0.07f, 7);
        Assert.True(slot.Offer(HapticPriority.Ambient, 0.1f, 0.05f, 7));
        Assert.True(slot.Take(7, out float a, out float sec));
        Assert.Equal(0.3f, a);
        Assert.Equal(0.07f, sec);
    }

    [Fact]
    public void Frame_AnEqualPriorityLater_WinsAndReportsTheLoss()
    {
        var slot = new HapticFrame();
        slot.Offer(HapticPriority.Cue, 0.2f, 0.05f, 7);
        Assert.True(slot.Offer(HapticPriority.Cue, 0.25f, 0.08f, 7));
        Assert.True(slot.Take(7, out float a, out float sec));
        Assert.Equal(0.25f, a);
        Assert.Equal(0.08f, sec);
    }

    [Fact]
    public void Frame_TakeEmptiesTheSlot()
    {
        var slot = new HapticFrame();
        Assert.False(slot.Take(7, out _, out _));
        slot.Offer(HapticPriority.Cue, 0.2f, 0.05f, 7);
        Assert.True(slot.Take(7, out _, out _));
        Assert.False(slot.Take(7, out _, out _));
        Assert.False(slot.Offer(HapticPriority.Ambient, 0.1f, 0.05f, 7));
    }

    [Fact]
    public void Frame_APulseWaitsOneFrame_ThenGoesStale()
    {
        // A send from a Posed handler after the flush goes out on the next frame's flush.
        var slot = new HapticFrame();
        slot.Offer(HapticPriority.Cue, 0.2f, 0.05f, 7);
        Assert.True(slot.Take(8, out float a, out _));
        Assert.Equal(0.2f, a);

        slot.Offer(HapticPriority.Cue, 0.2f, 0.05f, 7);
        Assert.False(slot.Take(9, out _, out _));

        slot.Offer(HapticPriority.Alert, 0.3f, 0.05f, 7);
        Assert.False(slot.Offer(HapticPriority.Ambient, 0.1f, 0.05f, 9));
        Assert.True(slot.Take(9, out a, out _));
        Assert.Equal(0.1f, a);
    }
}
