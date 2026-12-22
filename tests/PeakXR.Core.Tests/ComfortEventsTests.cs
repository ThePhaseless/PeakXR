namespace PeakXR.Core.Tests;

public class ComfortPolicyTests
{
    [Fact]
    public void EveryEventHasAComfortableDefault()
    {
        foreach (ComfortEvent e in Enum.GetValues<ComfortEvent>())
        {
            var t = ComfortPolicy.Default(e);
            Assert.True(Enum.IsDefined(t));
        }
        Assert.Equal(ComfortTreatment.FadeHoldFade, ComfortPolicy.Default(ComfortEvent.Teleport));
        Assert.Equal(ComfortTreatment.HapticPulse, ComfortPolicy.Default(ComfortEvent.Shake));
        Assert.Equal(ComfortTreatment.VignettePulse, ComfortPolicy.Default(ComfortEvent.Launch));
        Assert.Equal(ComfortTreatment.VignettePulse, ComfortPolicy.Default(ComfortEvent.Knockback));
        Assert.Equal(ComfortTreatment.VignettePulse, ComfortPolicy.Default(ComfortEvent.WindPush));
        Assert.Equal(ComfortTreatment.VignettePulse, ComfortPolicy.Default(ComfortEvent.Ragdoll));
    }

    [Fact]
    public void None_DoesNothing()
    {
        var r = ComfortPolicy.Resolve(ComfortEvent.Knockback, ComfortTreatment.None, 1f, 1f, false);
        Assert.False(r.Any);
        r = ComfortPolicy.Resolve(ComfortEvent.StatusFlash, ComfortTreatment.None, 1f, 1f, true);
        Assert.False(r.Any);
    }

    [Theory]
    [InlineData(ComfortEvent.Knockback)]
    [InlineData(ComfortEvent.Ragdoll)]
    [InlineData(ComfortEvent.Launch)]
    public void None_PhysicalEventsStillRumble_AsTheHapticsSettingSays(ComfortEvent e)
    {
        // F7: Comfort.Haptics promises hits, launches and falls rumble whatever their treatment.
        var r = ComfortPolicy.Resolve(e, ComfortTreatment.None, 1f, 1f, true);
        Assert.True(r.Haptic > 0f);
        Assert.Equal(0f, r.Vignette);
        Assert.False(r.Fade);
        Assert.Equal(0f, r.DetachSeconds);
    }

    [Fact]
    public void None_OnAShake_StaysStill()
    {
        // A shake's treatment is its rumble (HapticPulse by default): None turns it off.
        var r = ComfortPolicy.Resolve(ComfortEvent.Shake, ComfortTreatment.None, 1f, 1f, true);
        Assert.False(r.Any);
    }

    [Fact]
    public void ZeroIntensity_DisablesEverything()
    {
        foreach (ComfortEvent e in Enum.GetValues<ComfortEvent>())
        foreach (ComfortTreatment t in Enum.GetValues<ComfortTreatment>())
            Assert.False(ComfortPolicy.Resolve(e, t, 1f, 0f, true).Any);
    }

    [Fact]
    public void Vignette_ScalesWithMagnitudeAndIntensity()
    {
        var full = ComfortPolicy.Resolve(
            ComfortEvent.Knockback,
            ComfortTreatment.VignettePulse,
            1f,
            1f,
            false
        );
        var half = ComfortPolicy.Resolve(
            ComfortEvent.Knockback,
            ComfortTreatment.VignettePulse,
            1f,
            0.5f,
            false
        );
        var small = ComfortPolicy.Resolve(
            ComfortEvent.Knockback,
            ComfortTreatment.VignettePulse,
            0.2f,
            1f,
            false
        );
        Assert.True(full.Vignette > half.Vignette);
        Assert.True(full.Vignette > small.Vignette);
        Assert.True(small.Vignette > 0f);
        Assert.True(full.Vignette <= 1f);
        Assert.True(full.VignetteSeconds > 0f);
        Assert.Equal(0f, full.Haptic);
    }

    [Fact]
    public void PhysicalEvents_AlsoRumbleWhenHapticsOn()
    {
        var on = ComfortPolicy.Resolve(
            ComfortEvent.Knockback,
            ComfortTreatment.VignettePulse,
            1f,
            1f,
            true
        );
        Assert.True(on.Haptic > 0f);
        var flash = ComfortPolicy.Resolve(
            ComfortEvent.StatusFlash,
            ComfortTreatment.VignettePulse,
            1f,
            1f,
            true
        );
        Assert.Equal(0f, flash.Haptic);
    }

    [Fact]
    public void Haptic_RumblesEvenWithAccompanimentOff()
    {
        var r = ComfortPolicy.Resolve(
            ComfortEvent.Shake,
            ComfortTreatment.HapticPulse,
            0.5f,
            1f,
            false
        );
        Assert.True(r.Haptic > 0f);
        Assert.True(r.HapticSeconds > 0f);
        Assert.Equal(0f, r.Vignette);
        Assert.False(r.Fade);
    }

    [Fact]
    public void FadeAndThirdPerson_AreBinary()
    {
        var f = ComfortPolicy.Resolve(
            ComfortEvent.Teleport,
            ComfortTreatment.FadeHoldFade,
            0.1f,
            0.3f,
            false
        );
        Assert.True(f.Fade);
        var d = ComfortPolicy.Resolve(
            ComfortEvent.Launch,
            ComfortTreatment.ThirdPerson,
            0.1f,
            0.3f,
            false
        );
        Assert.True(d.DetachSeconds > 0f);
    }

    [Fact]
    public void NaNMagnitude_IsTreatedAsFull()
    {
        var r = ComfortPolicy.Resolve(
            ComfortEvent.Knockback,
            ComfortTreatment.VignettePulse,
            float.NaN,
            1f,
            false
        );
        Assert.True(r.Vignette > 0f && r.Vignette <= 1f);
    }

    [Fact]
    public void BlindHaze_NeverWashesOutTheView()
    {
        Assert.True(ComfortPolicy.MaxWashAlpha <= 0.5f);
        Assert.Equal(ComfortPolicy.MaxWashAlpha, ComfortPolicy.BlindHaze(1f));
        Assert.Equal(ComfortPolicy.MaxWashAlpha, ComfortPolicy.BlindHaze(5f));
        Assert.Equal(ComfortPolicy.MaxWashAlpha, ComfortPolicy.BlindHaze(float.NaN));
    }

    [Fact]
    public void BlindHaze_FollowsTheGamesOwnFade()
    {
        Assert.Equal(ComfortPolicy.MaxWashAlpha * 0.5f, ComfortPolicy.BlindHaze(0.5f), 4);
        Assert.Equal(0f, ComfortPolicy.BlindHaze(0f));
        Assert.Equal(0f, ComfortPolicy.BlindHaze(-1f));
    }

    [Fact]
    public void BlindRim_GlowsAtTheEdgeWhileBlind()
    {
        Assert.Equal(0f, ComfortPolicy.BlindRim(0f));
        Assert.True(ComfortPolicy.BlindRim(1f) >= 0.5f);
        Assert.True(ComfortPolicy.BlindRim(1f) <= 1f);
        Assert.True(ComfortPolicy.BlindRim(0.5f) < ComfortPolicy.BlindRim(1f));
    }
}

public class ComfortPulsesTests
{
    const float Dt = 1f / 90f;

    static void Run(ComfortPulses p, float seconds)
    {
        for (float t = 0f; t < seconds - 1e-6f; t += Dt)
            p.Update(Dt);
    }

    [Fact]
    public void Idle_IsClear()
    {
        var p = new ComfortPulses();
        p.Update(Dt);
        Assert.Equal(0f, p.Vignette);
        Assert.Equal(0f, p.Fade);
        Assert.False(p.Detached);
    }

    [Fact]
    public void VignettePulse_HoldsThenDecays()
    {
        var p = new ComfortPulses();
        p.Add(new ComfortResponse { Vignette = 0.6f, VignetteSeconds = 0.5f });
        p.Update(Dt);
        TestUtil.Near(0.6f, p.Vignette);
        Run(p, 0.4f);
        TestUtil.Near(0.6f, p.Vignette);
        Run(p, 0.5f);
        Assert.Equal(0f, p.Vignette);
    }

    [Fact]
    public void Vignette_StrongestPulseWins()
    {
        var p = new ComfortPulses();
        p.Add(new ComfortResponse { Vignette = 0.3f, VignetteSeconds = 1f });
        p.Add(new ComfortResponse { Vignette = 0.7f, VignetteSeconds = 0.2f });
        p.Update(Dt);
        TestUtil.Near(0.7f, p.Vignette);
        Run(p, 0.5f);
        Assert.True(p.Vignette > 0f && p.Vignette <= 0.3f + 1e-4f);
    }

    [Fact]
    public void RenewedPulse_DoesNotCrowdOutOthers()
    {
        var p = new ComfortPulses();
        for (int i = 0; i < 20; i++)
        {
            p.Add(new ComfortResponse { Vignette = 0.5f, VignetteSeconds = 0.2f });
            p.Update(Dt);
        }
        p.Add(new ComfortResponse { Vignette = 0.3f, VignetteSeconds = 1f });
        p.Update(Dt);
        Run(p, 0.6f);
        TestUtil.Near(0.3f, p.Vignette);
    }

    [Fact]
    public void Fade_SnapsBlackHoldsThenFadesIn()
    {
        var p = new ComfortPulses { FadeInSeconds = 0.3f };
        p.Add(new ComfortResponse { Fade = true, FadeHoldSeconds = 0.2f });
        p.Update(Dt);
        Assert.True(p.SnapBlack);
        Assert.Equal(1f, p.Fade);
        p.Update(Dt);
        Assert.False(p.SnapBlack);
        Run(p, 0.15f);
        Assert.Equal(1f, p.Fade);
        Run(p, 0.15f);
        Assert.True(p.Fade < 1f && p.Fade > 0f);
        Run(p, 0.4f);
        Assert.Equal(0f, p.Fade);
    }

    [Fact]
    public void Fade_RepeatedRequestsExtendTheHoldWithoutBlinking()
    {
        var p = new ComfortPulses();
        p.Add(new ComfortResponse { Fade = true, FadeHoldSeconds = 0.2f });
        p.Update(Dt);
        Run(p, 0.1f);
        p.Add(new ComfortResponse { Fade = true, FadeHoldSeconds = 0.2f });
        p.Update(Dt);
        Assert.Equal(1f, p.Fade);
        Run(p, 0.15f);
        Assert.Equal(1f, p.Fade);
    }

    [Fact]
    public void Detach_LastsTheRequestedTimeAndStaysWhileRenewed()
    {
        var p = new ComfortPulses();
        p.Add(new ComfortResponse { DetachSeconds = 0.5f });
        p.Update(Dt);
        Assert.True(p.Detached);
        for (int i = 0; i < 90; i++)
        {
            p.Add(new ComfortResponse { DetachSeconds = 0.5f });
            p.Update(Dt);
        }
        Assert.True(p.Detached);
        Run(p, 0.6f);
        Assert.False(p.Detached);
    }

    [Fact]
    public void Haptic_IsReportedOnceThenCleared()
    {
        var p = new ComfortPulses();
        p.Add(new ComfortResponse { Haptic = 0.4f, HapticSeconds = 0.1f });
        p.Add(new ComfortResponse { Haptic = 0.8f, HapticSeconds = 0.05f });
        p.Update(Dt);
        TestUtil.Near(0.8f, p.HapticAmplitude);
        TestUtil.Near(0.1f, p.HapticSeconds);
        p.Update(Dt);
        Assert.Equal(0f, p.HapticAmplitude);
    }

    [Fact]
    public void Haptic_AStrongerHitInsideAnEpisodePlaysNoSecondRumble()
    {
        var p = new ComfortPulses();
        p.Add(new ComfortResponse { Haptic = 0.3f, HapticSeconds = 0.12f });
        p.Update(0.01f);
        TestUtil.Near(0.3f, p.HapticAmplitude);
        // A harder hit 0.02 s later is the same episode: the onset already rumbled.
        p.Update(0.01f);
        p.Add(new ComfortResponse { Haptic = 0.9f, HapticSeconds = 0.12f });
        for (int i = 0; i < 10; i++)
        {
            p.Update(0.01f);
            Assert.Equal(0f, p.HapticAmplitude);
        }
    }

    [Fact]
    public void Haptic_APerFrameStreamGivesOneRumble()
    {
        var p = new ComfortPulses();
        int pulses = 0;
        for (int i = 0; i < 100; i++)
        {
            p.Add(new ComfortResponse { Haptic = 0.5f, HapticSeconds = 0.12f });
            p.Update(0.01f);
            if (p.HapticAmplitude > 0f)
                pulses++;
        }
        Assert.Equal(1, pulses);
    }

    [Fact]
    public void Haptic_AfterQuietTheNextEventRumblesAgain()
    {
        var p = new ComfortPulses();
        p.Add(new ComfortResponse { Haptic = 0.5f, HapticSeconds = 0.12f });
        p.Update(0.01f);
        Assert.True(p.HapticAmplitude > 0f);
        for (int i = 0; i < 160; i++)
            p.Update(0.01f);
        p.Add(new ComfortResponse { Haptic = 0.4f, HapticSeconds = 0.12f });
        p.Update(0.01f);
        TestUtil.Near(0.4f, p.HapticAmplitude);
    }

    [Fact]
    public void Haptic_ANewEpisodeInsideTheMinimumGapStaysQuiet()
    {
        var p = new ComfortPulses();
        p.Add(new ComfortResponse { Haptic = 0.5f, HapticSeconds = 0.12f });
        p.Update(0.01f);
        // 1.2 s of quiet ends the episode, but the last rumble was under 1.5 s ago.
        for (int i = 0; i < 120; i++)
            p.Update(0.01f);
        p.Add(new ComfortResponse { Haptic = 0.5f, HapticSeconds = 0.12f });
        p.Update(0.01f);
        Assert.Equal(0f, p.HapticAmplitude);
    }

    [Fact]
    public void Reset_ClearsEverything()
    {
        var p = new ComfortPulses();
        p.Add(
            new ComfortResponse
            {
                Vignette = 1f,
                VignetteSeconds = 1f,
                Fade = true,
                FadeHoldSeconds = 1f,
                DetachSeconds = 1f,
            }
        );
        p.Update(Dt);
        p.Reset();
        p.Update(Dt);
        Assert.Equal(0f, p.Vignette);
        Assert.Equal(0f, p.Fade);
        Assert.False(p.Detached);
    }
}

public class CameraPolicyEventDetachTests
{
    [Theory]
    [InlineData(CameraState.Body, TakeoverView.ThirdPerson, ViewKind.ThirdPerson)]
    [InlineData(CameraState.Body, TakeoverView.FirstPerson, ViewKind.ThirdPerson)]
    [InlineData(CameraState.Ragdoll, TakeoverView.FirstPerson, ViewKind.ThirdPerson)]
    [InlineData(CameraState.Spectate, TakeoverView.FirstPerson, ViewKind.FollowFirstPerson)]
    [InlineData(CameraState.Cutscene, TakeoverView.ThirdPerson, ViewKind.Static)]
    public void EventDetach_OnlyTakesTheOwnBodyViews(
        CameraState state,
        TakeoverView pref,
        ViewKind expected
    ) => Assert.Equal(expected, CameraPolicy.View(state, pref, false, eventDetach: true));
}

public class LaunchTrackerTests
{
    const float Dt = 1f / 90f;

    [Fact]
    public void Start_StaysAirborneUntilLandedForTheSettleTime()
    {
        var t = new LaunchTracker();
        t.Start();
        Assert.True(t.Update(grounded: true, upSpeed: 0f, Dt));
        for (int i = 0; i < 45; i++)
            Assert.True(t.Update(false, 5f, Dt));
        // Landed: holds a little, then ends.
        Assert.True(t.Update(true, 0f, Dt));
        bool active = true;
        for (int i = 0; i < 45 && active; i++)
            active = t.Update(true, 0f, Dt);
        Assert.False(active);
    }

    [Fact]
    public void GroundedRightAfterStart_StillShowsTheMinimum()
    {
        var t = new LaunchTracker { MinSeconds = 0.4f };
        t.Start();
        int frames = 0;
        while (t.Update(true, 0f, Dt) && frames < 1000)
            frames++;
        Assert.InRange(frames * Dt, 0.35f, 0.7f);
    }

    [Fact]
    public void EndsAtTheCap()
    {
        var t = new LaunchTracker { MaxSeconds = 2f };
        t.Start();
        int frames = 0;
        while (t.Update(false, 1f, Dt) && frames < 1000)
            frames++;
        Assert.InRange(frames * Dt, 1.9f, 2.1f);
    }

    [Fact]
    public void Detect_SuddenUpwardSpeedIsALaunch()
    {
        var t = new LaunchTracker { DetectSpeed = 8f };
        Assert.False(t.Update(true, 0f, Dt));
        Assert.True(t.Update(false, 12f, Dt));
    }

    [Fact]
    public void Detect_LandingOrBounceFromAFallIsNot()
    {
        var t = new LaunchTracker { DetectSpeed = 8f };
        t.Update(false, -15f, Dt);
        // Hard landing: the fall speed stops in one step.
        Assert.False(t.Update(true, 0f, Dt));
        t.Update(false, -12f, Dt);
        // Ragdoll bounce: a big gain, but only a small upward speed.
        Assert.False(t.Update(false, 4f, Dt));
    }

    [Fact]
    public void Detect_JumpsAndSteadyRisesAreNot()
    {
        var t = new LaunchTracker { DetectSpeed = 8f };
        t.Update(true, 0f, Dt);
        Assert.False(t.Update(false, 5f, Dt));
        // Slow build-up (rope, wind): never a sudden jump.
        for (float v = 5f; v < 20f; v += 0.05f)
            Assert.False(t.Update(false, v, Dt));
    }

    [Fact]
    public void Cancel_EndsAtOnce()
    {
        var t = new LaunchTracker();
        t.Start();
        t.Update(false, 5f, Dt);
        t.Cancel();
        Assert.False(t.Update(false, 5f, Dt));
    }
}

public class ShakeRumbleGateTests
{
    const float NoAlert = float.NegativeInfinity;

    [Fact]
    public void SmallShakes_NeverRumble()
    {
        var g = new ShakeRumbleGate();
        for (int i = 0; i < 100; i++)
            Assert.False(g.TryRumble(i * 0.01f, 2.9f, 1f, 0.2f, NoAlert, out _));
    }

    [Fact]
    public void Onset_RumblesOnceOnTheOffHandScale()
    {
        var g = new ShakeRumbleGate();
        Assert.True(g.TryRumble(0f, 5f, 0.6f, 0.2f, NoAlert, out var pulse));
        TestUtil.Near(0.3f, pulse.Amplitude);
        TestUtil.Near(0.2f, pulse.Seconds);
        Assert.False(g.TryRumble(0.1f, 8f, 1f, 0.2f, NoAlert, out _));
    }

    [Fact]
    public void Felt_IsClampedToTheVocabulary()
    {
        var g = new ShakeRumbleGate();
        Assert.True(g.TryRumble(0f, 5f, 0.1f, 0.01f, NoAlert, out var pulse));
        TestUtil.Near(0.15f, pulse.Amplitude);
        TestUtil.Near(0.05f, pulse.Seconds);
        g = new ShakeRumbleGate();
        Assert.True(g.TryRumble(0f, 5f, 2f, 3f, NoAlert, out pulse));
        TestUtil.Near(0.5f, pulse.Amplitude);
        TestUtil.Near(0.5f, pulse.Seconds);
        g = new ShakeRumbleGate();
        Assert.False(g.TryRumble(0f, 5f, 0f, 0.2f, NoAlert, out _));
    }

    [Fact]
    public void EpisodeEndsAfterASecondOfQuiet_AndRumblesAreAtLeast15Apart()
    {
        var g = new ShakeRumbleGate();
        Assert.True(g.TryRumble(0f, 5f, 1f, 0.2f, NoAlert, out _));
        // 1.2 s quiet ends the episode, but 1.2 s is inside the minimum gap.
        Assert.False(g.TryRumble(1.2f, 5f, 1f, 0.2f, NoAlert, out _));
        // A small shake does not keep the episode going.
        Assert.False(g.TryRumble(2.5f, 1f, 1f, 0.2f, NoAlert, out _));
        Assert.True(g.TryRumble(2.6f, 5f, 1f, 0.2f, NoAlert, out _));
    }

    [Fact]
    public void AnAlertOnEitherHandHoldsTheRumble()
    {
        var g = new ShakeRumbleGate();
        Assert.False(g.TryRumble(1f, 5f, 1f, 0.2f, 0.6f, out _));
        // Still the same episode: the onset was blocked, so nothing later in it plays.
        Assert.False(g.TryRumble(1.6f, 5f, 1f, 0.2f, 0.6f, out _));
        Assert.True(g.TryRumble(3f, 5f, 1f, 0.2f, 1.5f, out _));
    }

    /// <summary>CharacterClimbing.cs:133-136: 3 x outOfStaminaFor every 0.1 s, so 3.0 from 1 s on.</summary>
    static float OutOfStamina(int i) => 3f * Math.Clamp(i * 0.1f, 0f, 1f);

    [Fact]
    public void OutOfStaminaStream_UnderTheClimbAlarm_NeverRumbles()
    {
        var g = new ShakeRumbleGate();
        for (int i = 0; i < 60; i++)
        {
            float now = i * 0.1f;
            Assert.False(g.TryRumble(now, OutOfStamina(i), 0.51f, 0.2f, now - 0.25f, out _));
        }
    }

    [Fact]
    public void OutOfStaminaStream_WithoutAnAlarm_RumblesOnceAtOnset()
    {
        var g = new ShakeRumbleGate();
        int rumbles = 0;
        int first = -1;
        for (int i = 0; i < 60; i++)
        {
            if (g.TryRumble(i * 0.1f, OutOfStamina(i), 0.51f, 0.2f, NoAlert, out _))
            {
                rumbles++;
                if (first < 0)
                    first = i;
            }
        }
        Assert.Equal(1, rumbles);
        Assert.Equal(10, first);
    }
}
