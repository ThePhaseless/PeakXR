namespace PeakXR.Core.Tests;

public class StaminaOutCueTests
{
    [Fact]
    public void RunningOutWhileSprinting_CuesOnce()
    {
        var c = new StaminaOutCue();
        Assert.False(c.Update(false, exerting: true, sprintWanted: true, now: 0f));
        Assert.True(c.Update(true, exerting: true, sprintWanted: true, now: 0.1f));
        Assert.False(c.Update(true, exerting: false, sprintWanted: true, now: 0.2f));
        Assert.False(c.Update(true, exerting: false, sprintWanted: true, now: 3f));
    }

    [Fact]
    public void RunningOutAtRest_IsNotABodyCue()
    {
        // Stamina emptied by something else (a status, a climb handled elsewhere): no sprint or jump to refuse.
        var c = new StaminaOutCue();
        Assert.False(c.Update(false, false, false, 0f));
        Assert.False(c.Update(true, false, false, 0.1f));
    }

    [Fact]
    public void AskingToSprintWhileEmpty_CuesOnEachNewAsk()
    {
        var c = new StaminaOutCue();
        Assert.False(c.Update(true, false, false, 0f));
        Assert.True(c.Update(true, false, true, 0.1f));
        Assert.False(c.Update(true, false, true, 0.2f)); // still holding: no repeat
        Assert.False(c.Update(true, false, false, 2f));
        Assert.True(c.Update(true, false, true, 2.1f)); // asked again
    }

    [Fact]
    public void RepeatsAreSpacedOut()
    {
        var c = new StaminaOutCue();
        Assert.True(c.Update(true, false, true, 0f));
        Assert.False(c.Update(true, false, false, 0.1f));
        Assert.False(c.Update(true, false, true, 0.2f)); // a second click too soon
    }

    [Fact]
    public void StaminaBack_ArmsTheRunOutCueAgain()
    {
        var c = new StaminaOutCue();
        Assert.True(c.Update(true, true, true, 0f));
        Assert.False(c.Update(false, false, false, 1f));
        Assert.True(c.Update(true, true, true, 3f));
    }
}

public class BodyCuesTests
{
    [Fact]
    public void Landing_SoftIsNotFelt_HarderGrowsWithinTheFeltRange()
    {
        Assert.Equal(0f, BodyCues.LandingAmplitude(0f));
        Assert.Equal(0f, BodyCues.LandingAmplitude(BodyCues.LandingSoft));
        Assert.Equal(0f, BodyCues.LandingAmplitude(float.NaN));
        Assert.True(BodyCues.LandingAmplitude(3.01f) >= 0.2f);
        Assert.True(BodyCues.LandingAmplitude(5f) > BodyCues.LandingAmplitude(4f));
        TestUtil.Near(0.5f, BodyCues.LandingAmplitude(BodyCues.LandingHard));
        Assert.Equal(0.5f, BodyCues.LandingAmplitude(40f));
    }

    [Fact]
    public void Landing_LengthGrowsFromSixtyToOneFortyMilliseconds()
    {
        TestUtil.Near(0.06f, BodyCues.LandingSeconds(3.01f), 0.001f);
        TestUtil.Near(0.14f, BodyCues.LandingSeconds(BodyCues.LandingHard));
        Assert.True(BodyCues.LandingSeconds(8f) > BodyCues.LandingSeconds(5f));
    }

    [Fact]
    public void Landing_AfterAnEightMetreFall_IsStrong()
    {
        // v = sqrt(2 g h) for 8 m at 9.81 m/s^2: about 12.5 m/s.
        Assert.True(BodyCues.LandingAmplitude(MathF.Sqrt(2f * 9.81f * 8f)) >= 0.45f);
    }

    [Theory]
    [InlineData(0f, false, BodyHands.None)]
    [InlineData(3f, false, BodyHands.None)]
    [InlineData(3f, true, BodyHands.None)] // nothing under LandingSoft, even on a long slow fall
    [InlineData(5f, false, BodyHands.Off)]
    [InlineData(15f, false, BodyHands.Off)]
    [InlineData(15f, true, BodyHands.Both)] // fall damage: a whole-body impact
    [InlineData(float.NaN, true, BodyHands.None)]
    public void Landing_Hands(float speed, bool hurt, BodyHands hands) =>
        Assert.Equal(hands, BodyCues.LandingHands(speed, hurt));

    [Theory]
    [InlineData(0f, 0f)]
    [InlineData(0.9f, 0f)] // damage at 1.5 s: quiet until half a second before
    [InlineData(1.0f, 0f)]
    [InlineData(1.5f, 0.333f)]
    [InlineData(2.5f, 1f)]
    [InlineData(9f, 1f)]
    public void FallDanger_BuildsBeforeDamage(float fallTime, float urgency) =>
        TestUtil.Near(urgency, BodyCues.FallUrgency(fallTime, 1.5f), 0.01f);

    [Fact]
    public void Side_HitFromTheRight_FeltMostOnTheRight()
    {
        BodyCues.SideGains(new Vector2(1f, 0f), new Vector2(1f, 0f), out float l, out float r);
        Assert.Equal(1f, r);
        TestUtil.Near(BodyCues.FarSide, l);
    }

    [Fact]
    public void Side_FromTheLeft_FeltMostOnTheLeft()
    {
        BodyCues.SideGains(new Vector2(-3f, 0.5f), new Vector2(1f, 0f), out float l, out float r);
        Assert.Equal(1f, l);
        Assert.True(r < 0.5f);
    }

    [Theory]
    [InlineData(0f, 1f)]
    [InlineData(0f, -1f)]
    [InlineData(0f, 0f)]
    public void Side_FromAheadBehindOrNowhere_BothHandsFull(float x, float z)
    {
        BodyCues.SideGains(new Vector2(x, z), new Vector2(1f, 0f), out float l, out float r);
        Assert.Equal(1f, l);
        Assert.Equal(1f, r);
    }

    [Fact]
    public void Footing_TicksOnceWhenControlReturnsAfterAFall()
    {
        var f = new FootingCue();
        Assert.False(f.Update(1f));
        Assert.False(f.Update(0.95f)); // never fell
        Assert.False(f.Update(0.2f));
        Assert.False(f.Update(0.7f));
        Assert.True(f.Update(0.92f));
        Assert.False(f.Update(1f));
        Assert.False(f.Update(0.85f)); // a wobble, not a fall
        Assert.False(f.Update(0.95f));
    }

    [Theory]
    [InlineData(1f, 7.5f, 0f)]
    [InlineData(7.5f, 7.5f, 1f)]
    [InlineData(4.25f, 7.5f, 0.5f)]
    [InlineData(20f, 7.5f, 1f)]
    [InlineData(0f, 7.5f, 0f)]
    [InlineData(3f, 1f, 1f)] // no range to scale over: a full spring
    [InlineData(3f, 0.5f, 1f)]
    [InlineData(float.NaN, 7.5f, 0f)]
    public void BounceT_IsTheGamesBounceAsAFraction(float bounce, float max, float t) =>
        TestUtil.Near(t, BodyCues.BounceT(bounce, max));

    [Fact]
    public void Bounce_ThunkGrowsWithTheGamesBounce_InFeltUnits()
    {
        Assert.Equal(0.25f, BodyCues.BounceAmplitude(1f, 7.5f));
        Assert.Equal(0.5f, BodyCues.BounceAmplitude(7.5f, 7.5f));
        Assert.True(BodyCues.BounceAmplitude(4f, 7.5f) > BodyCues.BounceAmplitude(2f, 7.5f));
    }

    [Fact]
    public void Brace_CrouchingCutsThePullToAQuarter()
    {
        TestUtil.Near(
            0.25f * BodyCues.PullAmplitude(1f),
            BodyCues.PullAmplitude(1f, crouched: true)
        );
        Assert.True(BodyCues.PullAmplitude(1f) <= BodyCues.PressureMax);
        Assert.Equal(0f, BodyCues.PullAmplitude(0f));
    }

    [Fact]
    public void Pull_IsFelt_UpToPressureMax()
    {
        Assert.Equal(0.3f, BodyCues.PressureMax);
        TestUtil.Near(0.3f, BodyCues.PullAmplitude(1f));
        TestUtil.Near(0.15f, BodyCues.PullAmplitude(0.5f));
        TestUtil.Near(0.3f, BodyCues.PullAmplitude(2f));
        Assert.Equal(0f, BodyCues.PullAmplitude(float.NaN));
    }

    [Fact]
    public void Side_WindLeeHandGetsNothing()
    {
        BodyCues.SideGains(
            new Vector2(1f, 0f),
            Vector2.Normalize(new Vector2(0.9999999f, 0.0004f)),
            out float l,
            out float r,
            farSide: 0f
        );
        Assert.Equal(1f, r);
        Assert.True(l <= 1e-4f, $"lee {l}");
        // The default keeps a knockback's far hand at FarSide.
        BodyCues.SideGains(new Vector2(-1f, 0f), new Vector2(1f, 0f), out _, out r);
        TestUtil.Near(BodyCues.FarSide, r);
    }

    [Fact]
    public void WindGate_OpensAboveNominal_HoldsDownTo045_ClosesOnStop()
    {
        var g = new WindGate();
        Assert.False(g.Update(0.5f)); // a zone's nominal wind
        Assert.False(g.Update(0.6f));
        Assert.True(g.Update(0.61f));
        Assert.True(g.Update(0.5f));
        Assert.True(g.Update(0.45f));
        Assert.False(g.Update(0.44f));
        Assert.False(g.Update(0.55f)); // closed again until above 0.6
        Assert.True(g.Update(1f));
        Assert.False(g.Update(0f));
        Assert.False(g.Update(float.NaN));
    }

    [Theory]
    [InlineData(5f, 0f)]
    [InlineData(1.5f, 0f)]
    [InlineData(0.1f, 0.93f)]
    [InlineData(0f, 1f)]
    public void Countdown_BuildsOverItsLastSeconds(float left, float urgency) =>
        TestUtil.Near(urgency, BodyCues.CountdownUrgency(left, 1.5f), 0.07f);
}

public class HeartbeatTests
{
    const float Dt = 1f / 90f;

    /// <summary>Runs the heartbeat for seconds; returns the beats (first pulse of each lub-dub), the mean gap and
    /// the last beat's amplitude.</summary>
    static (int beats, float period, float amplitude) Run(
        Heartbeat h,
        float seconds,
        bool exerting,
        float stamina,
        float weight
    )
    {
        int beats = 0;
        float first = -1f,
            last = -1f,
            amp = 0f;
        for (float t = 0f; t < seconds; t += Dt)
        {
            if (h.Update(exerting, stamina, weight, Dt, out var pulse) && pulse.Beat)
            {
                beats++;
                if (first < 0f)
                    first = t;
                last = t;
                amp = pulse.Amplitude;
            }
        }
        return (beats, beats > 1 ? (last - first) / (beats - 1) : 0f, amp);
    }

    [Fact]
    public void Resting_IsQuiet()
    {
        Assert.Equal(0, Run(new Heartbeat(), 5f, false, 0.2f, 0f).beats);
    }

    [Fact]
    public void ExertingWithAFullBar_IsQuiet()
    {
        Assert.Equal(0, Run(new Heartbeat(), 5f, true, 0.95f, 0f).beats);
    }

    [Fact]
    public void ExertingLow_BeatsFasterAsStaminaFalls()
    {
        var half = Run(new Heartbeat(), 6f, true, 0.5f, 0f);
        var low = Run(new Heartbeat(), 6f, true, 0.1f, 0f);
        Assert.True(half.beats >= 3);
        Assert.True(low.period < half.period, $"{low.period} vs {half.period}");
    }

    [Fact]
    public void Weight_SlowsAndDeepensTheBeat()
    {
        var light = Run(new Heartbeat(), 6f, true, 0.4f, 0f);
        var heavy = Run(new Heartbeat(), 6f, true, 0.4f, 0.5f);
        Assert.True(heavy.period > light.period, $"{heavy.period} vs {light.period}");
        Assert.True(heavy.amplitude > light.amplitude);
    }

    [Fact]
    public void Weight_IsFeltEvenWithAFullBar()
    {
        Assert.True(Run(new Heartbeat(), 5f, true, 1f, 0.5f).beats >= 2);
    }

    [Fact]
    public void EachBeat_IsALubDub()
    {
        var h = new Heartbeat();
        int lub = 0,
            dub = 0;
        for (float t = 0f; t < 3f; t += Dt)
        {
            if (h.Update(true, 0.2f, 0f, Dt, out var p))
            {
                if (p.Beat)
                    lub++;
                else
                    dub++;
            }
        }
        Assert.True(lub > 0);
        Assert.InRange(dub, lub - 1, lub);
    }

    [Fact]
    public void TheDub_Comes140msAfterTheLub_AtTheLubsAmplitude()
    {
        const float dt = 0.001f;
        var h = new Heartbeat();
        float lubAt = -1f,
            lubAmp = 0f;
        for (float t = 0f; t < 1f; t += dt)
        {
            if (!h.Update(true, 0.2f, 0f, dt, out var p))
                continue;
            if (p.Beat)
            {
                lubAt = t;
                lubAmp = p.Amplitude;
                continue;
            }
            TestUtil.Near(0.14f, t - lubAt, 0.003f);
            Assert.Equal(lubAmp, p.Amplitude);
            return;
        }
        Assert.Fail("no dub");
    }

    [Theory]
    [InlineData(0.59f, 0f)]
    [InlineData(0f, 0f)]
    [InlineData(0f, 1f)]
    public void EveryBeat_ClearsTheRampFloor_AndStaysUnderTheCeiling(float stamina, float weight)
    {
        var h = new Heartbeat();
        bool any = false;
        for (float t = 0f; t < 3f; t += Dt)
        {
            if (!h.Update(true, stamina, weight, Dt, out var p))
                continue;
            any = true;
            Assert.InRange(p.Amplitude, 0.15f, 0.35f);
        }
        Assert.True(any);
    }
}
