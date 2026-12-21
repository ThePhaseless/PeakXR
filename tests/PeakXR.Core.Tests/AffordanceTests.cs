namespace PeakXR.Core.Tests;

public class AffordanceTests
{
    [Fact]
    public void Gate_FirstDenyPasses_SameReasonRepeatIsQuiet()
    {
        var g = new DenyGate();
        Assert.True(g.Allow(DenyReason.OutOfReach, true, 10f));
        Assert.False(g.Allow(DenyReason.OutOfReach, true, 10.5f));
        Assert.False(g.Allow(DenyReason.OutOfReach, true, 10f + DenyGate.SameSeconds - 0.01f));
        Assert.True(g.Allow(DenyReason.OutOfReach, true, 10f + DenyGate.SameSeconds + 0.01f));
    }

    [Fact]
    public void Gate_AnotherReasonOrHandIsNeverDropped()
    {
        var g = new DenyGate();
        Assert.True(g.Allow(DenyReason.OutOfReach, true, 10f));
        Assert.True(g.Allow(DenyReason.NoStamina, true, 10.01f));
        Assert.True(g.Allow(DenyReason.OutOfReach, false, 10.02f));
    }

    [Fact]
    public void Gate_HandsAreSeparateForTheSameReason()
    {
        var g = new DenyGate();
        Assert.True(g.Allow(DenyReason.NeedsTwoHands, true, 10f));
        Assert.True(g.Allow(DenyReason.NeedsTwoHands, false, 10.1f));
        Assert.False(g.Allow(DenyReason.NeedsTwoHands, true, 10.5f));
    }

    [Fact]
    public void Gate_NoneNeverPasses()
    {
        var g = new DenyGate();
        Assert.False(g.Allow(DenyReason.None, true, 10f));
    }

    [Fact]
    public void Gate_ResetForgets()
    {
        var g = new DenyGate();
        Assert.True(g.Allow(DenyReason.OutOfReach, true, 10f));
        g.Reset();
        Assert.True(g.Allow(DenyReason.OutOfReach, true, 10.01f));
    }

    [Fact]
    public void Attempt_APerFrameRefusalIsOneAttempt_FeltOnce()
    {
        var g = new DenyGate();
        int buzzes = 0;
        for (float t = 0f; t < 1.5f; t += 1f / 90f)
            if (g.NewAttempt(DenyReason.NoStamina, true, t))
                buzzes++;
        Assert.Equal(1, buzzes);
    }

    [Fact]
    public void Attempt_ARetryAfterAGapIsFeltAgain_AQuickOneIsNot()
    {
        var g = new DenyGate();
        int buzzes = 0;
        // Reported every 1/16 s until 1 s: one attempt.
        for (float t = 0f; t <= 1f; t += 0.0625f)
            if (g.NewAttempt(DenyReason.NoWall, true, t))
                buzzes++;
        Assert.Equal(1, buzzes);
        // A gap shorter than AttemptGap continues it; one past it is a new attempt.
        Assert.False(g.NewAttempt(DenyReason.NoWall, true, 1.125f));
        Assert.True(g.NewAttempt(DenyReason.NoWall, true, 1.125f + 0.3125f));
    }

    [Fact]
    public void Attempt_BuzzesNeverComeCloserThanTheHapticWindow()
    {
        var g = new DenyGate();
        Assert.True(g.NewAttempt(DenyReason.NoWall, true, 0f));
        // A new attempt (gap past AttemptGap) still inside HapticSeconds of the last buzz is not felt.
        Assert.False(g.NewAttempt(DenyReason.NoWall, true, 0.3125f));
        Assert.True(g.NewAttempt(DenyReason.NoWall, true, 0.75f));
    }

    [Fact]
    public void Attempt_HandsAndReasonsAreSeparate_NoneNever_ResetForgets()
    {
        var g = new DenyGate();
        Assert.True(g.NewAttempt(DenyReason.NoWall, true, 0f));
        Assert.True(g.NewAttempt(DenyReason.NoWall, false, 0f));
        Assert.True(g.NewAttempt(DenyReason.OutOfReach, true, 0f));
        Assert.False(g.NewAttempt(DenyReason.None, true, 5f));
        Assert.False(g.NewAttempt(DenyReason.Count, true, 5f));
        g.Reset();
        Assert.True(g.NewAttempt(DenyReason.NoWall, true, 0.0625f));
    }

    [Fact]
    public void Attempt_IsIndependentOfTheRingAndSoundGate()
    {
        var g = new DenyGate();
        Assert.True(g.Allow(DenyReason.NoWall, true, 0f));
        Assert.True(g.NewAttempt(DenyReason.NoWall, true, 0f));
        // The ring and sound repeat every SameSeconds while the stream holds; the buzz does not.
        float t = 0f;
        for (; t < DenyGate.SameSeconds + 0.0625f; t += 0.0625f)
            g.NewAttempt(DenyReason.NoWall, true, t);
        Assert.True(g.Allow(DenyReason.NoWall, true, t));
        Assert.False(g.NewAttempt(DenyReason.NoWall, true, t));
    }

    [Fact]
    public void Gate_HapticWindowOutlastsTheDenyTriple()
    {
        var last = DenyHaptics.Deny[DenyHaptics.Deny.Length - 1];
        Assert.True(DenyGate.HapticSeconds >= last.At + last.Seconds + 0.2f);
        Assert.True(DenyGate.HapticSeconds < DenyGate.SameSeconds);
        Assert.True(DenyGate.AttemptGap < DenyGate.HapticSeconds);
    }

    [Fact]
    public void EveryReasonHasAShortLabel()
    {
        for (var r = DenyReason.None + 1; r < DenyReason.Count; r++)
        {
            var text = DenyText.Label(r);
            if (r == DenyReason.Coach || Array.IndexOf(Retired, r) >= 0)
            {
                Assert.Equal("", text);
                continue;
            }
            Assert.False(string.IsNullOrEmpty(text), r.ToString());
            Assert.True(text.Length <= 20, $"{r}: '{text}' is longer than 20 characters");
        }
        Assert.Equal("", DenyText.Label(DenyReason.None));
    }

    [Theory]
    [InlineData(DenyReason.Overhang, true)]
    [InlineData(DenyReason.TooFlat, true)]
    [InlineData(DenyReason.OutOfReach, false)]
    [InlineData(DenyReason.TooHeavy, false)]
    public void SurfaceReasonsSlip(DenyReason reason, bool slip) =>
        Assert.Equal(slip, DenyHaptics.For(reason) == DenyHaptics.Slip);

    [Fact]
    public void Patterns_AreSoftMultiPulse_UnlikeSingleSuccessTicks()
    {
        var p = DenyHaptics.Deny;
        Assert.True(p.Length >= 3);
        for (int i = 0; i < p.Length; i++)
        {
            Assert.InRange(p[i].Amplitude, HapticVocabulary.Floor, HapticVocabulary.Ceiling);
            Assert.InRange(p[i].Seconds, 0.01f, 0.05f);
            if (i > 0)
                Assert.True(
                    p[i].At - p[i - 1].At >= p[i - 1].Seconds + 0.02f,
                    "pulses must be felt apart"
                );
        }
        Assert.True(p[p.Length - 1].At <= 0.3f, "the whole pattern stays short");

        // Slip is one long fading buzz: its pulses overlap on purpose, each above a UI tick.
        var s = DenyHaptics.Slip;
        Assert.Equal(5, s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            Assert.True(s[i].Amplitude > HapticVocabulary.Tick.Amplitude, $"slip {i}");
            Assert.True(s[i].Amplitude <= HapticVocabulary.Ceiling, $"slip {i}");
            if (i > 0)
                Assert.True(s[i].Amplitude < s[i - 1].Amplitude, "slip fades out");
        }
        Assert.True(s[s.Length - 1].At + s[s.Length - 1].Seconds <= 0.3f, "slip stays short");
    }

    [Fact]
    public void Player_FiresEachPulseOnceInOrder()
    {
        var player = new HapticPatternPlayer();
        player.Start(DenyHaptics.Deny, 5f);
        var fired = 0;
        for (float t = 5f; t < 6f; t += 0.011f)
        {
            while (player.TryNext(t, out var pulse))
            {
                Assert.Equal(DenyHaptics.Deny[fired].Amplitude, pulse.Amplitude);
                Assert.True(t - 5f >= DenyHaptics.Deny[fired].At);
                fired++;
            }
        }
        Assert.Equal(DenyHaptics.Deny.Length, fired);
        Assert.False(player.Playing);
    }

    [Fact]
    public void Player_RestartReplacesPattern()
    {
        var player = new HapticPatternPlayer();
        player.Start(DenyHaptics.Deny, 0f);
        Assert.True(player.TryNext(0f, out _));
        player.Start(DenyHaptics.Slip, 0.01f);
        Assert.True(player.TryNext(0.01f, out var p));
        Assert.Equal(DenyHaptics.Slip[0].Amplitude, p.Amplitude);
    }

    [Fact]
    public void Player_CanStartPastTheFirstPulse()
    {
        // The facade sends a feel pattern's first pulse itself; the runtime plays the rest.
        var s = DenyHaptics.Slip;
        var player = new HapticPatternPlayer();
        player.Start(s, 0f, first: 1);
        Assert.False(player.TryNext(s[1].At - 0.01f, out _));
        Assert.True(player.TryNext(s[1].At + 0.001f, out var p));
        Assert.Equal(s[1].Amplitude, p.Amplitude);
        for (int i = 2; i < s.Length; i++)
            Assert.True(player.TryNext(s[i].At + 0.001f * i, out _), $"slip {i}");
        Assert.False(player.Playing);
    }

    [Fact]
    public void Player_PlaysOneStepPerFrame()
    {
        // A slow frame (0.15 s) has two steps due; they must not merge into one impulse.
        var player = new HapticPatternPlayer();
        player.Start(DenyHaptics.Deny, 0f);
        Assert.True(player.TryNext(0.15f, out _));
        Assert.False(player.TryNext(0.15f, out _));
        Assert.True(player.TryNext(0.23f, out _));
        // Step 2 keeps its gap from step 1's actual time, not its original slot.
        Assert.False(player.TryNext(0.29f, out _));
        Assert.True(player.TryNext(0.30f, out _));
        Assert.False(player.Playing);
    }

    [Fact]
    public void Player_KeepsGapsWhenLate()
    {
        var player = new HapticPatternPlayer();
        player.Start(DenyHaptics.Deny, 0f);
        var times = new System.Collections.Generic.List<float>();
        foreach (var t in new[] { 0f, 0.15f, 0.30f, 0.45f })
        {
            while (player.TryNext(t, out _))
                times.Add(t);
        }
        Assert.Equal(3, times.Count);
        for (int i = 1; i < times.Count; i++)
            Assert.True(times[i] - times[i - 1] >= 0.07f, "each step is felt apart");
        Assert.False(player.Playing);
    }

    [Fact]
    public void Player_RemainingCoversShiftedSchedule()
    {
        var player = new HapticPatternPlayer();
        player.Start(DenyHaptics.Deny, 0f);
        Assert.True(player.TryNext(0f, out _));
        Assert.True(player.TryNext(0.15f, out _));
        // Step 1 played 0.08 s late, so the last pulse (0.14 + 0.03) moves back by 0.08.
        Assert.Equal(0.08f + 0.14f + 0.03f - 0.15f, player.Remaining(0.15f), 1e-4f);
        Assert.True(player.TryNext(0.30f, out _));
        Assert.Equal(0f, player.Remaining(0.30f));
    }

    [Fact]
    public void Fade_RisesHoldsFallsWithoutFlashing()
    {
        Assert.Equal(0f, DenyFade.Alpha(-0.1f, 0f));
        Assert.Equal(0f, DenyFade.Alpha(DenyFade.Duration + 0.01f, 0f));
        Assert.Equal(1f, DenyFade.Alpha(DenyFade.In + 0.01f, 0f), 3);
        float prev = 0f;
        bool falling = false;
        for (float t = 0f; t <= DenyFade.Duration; t += 0.01f)
        {
            float a = DenyFade.Alpha(t, 0f);
            Assert.InRange(a, 0f, 1f);
            if (a < prev - 1e-5f)
                falling = true;
            else if (falling)
                Assert.True(a <= prev + 1e-5f, "alpha rose again after it started to fall");
            // No step bigger than a 60 Hz frame of the fade-in ramp: no flash.
            Assert.True(Math.Abs(a - prev) <= 0.01f / DenyFade.In + 1e-4f);
            prev = a;
        }
    }

    [Fact]
    public void Fade_IsNotOverInTheFrameItStarts()
    {
        // Shown and posed in the same frame: alpha is still 0, but the refusal has only begun.
        Assert.False(DenyFade.Over(0f, 0f));
        Assert.False(DenyFade.Over(DenyFade.In, DenyFade.In));
        Assert.False(DenyFade.Over(5f, 5f));
        Assert.True(DenyFade.Over(DenyFade.Duration + 0.01f, 0f));
        Assert.True(DenyFade.Over(5f + DenyFade.Out + 0.01f, 5f));
    }

    [Fact]
    public void Fade_ARefusalRepeatedEveryFrame_KeepsOneLiveRing()
    {
        // Reported again each 1/90 s from its first frame on: it must ramp in once and stay up, never restart at 0.
        const float dt = 1f / 90f;
        float at = 10f;
        float held = at;
        float seenFull = 0f;
        for (float now = 10f; now < 11f; now += dt)
        {
            at = DenyFade.Refresh(at, held, now, same: true);
            held = now;
            float a = DenyFade.Alpha(now - at, held - at);
            if (now - 10f > DenyFade.In + dt)
                Assert.True(a > 0.99f, $"alpha {a} at {now - 10f:0.000} s");
            seenFull = MathF.Max(seenFull, a);
        }
        Assert.True(seenFull > 0.99f);
    }

    [Fact]
    public void Fade_RefreshKeepsTheRamp_StartsOverForANewOrEndedRefusal()
    {
        // Still ramping in: the start stays, so the ramp is not cut short (no pop).
        Assert.Equal(10f, DenyFade.Refresh(10f, 10f, 10.05f, same: true));
        // Up at full: back to the start of the hold, still full.
        Assert.Equal(11f - 2f * DenyFade.In, DenyFade.Refresh(10f, 10.5f, 11f, same: true));
        // Another reason, or one that already faded out: a fresh start.
        Assert.Equal(11f, DenyFade.Refresh(10f, 10.5f, 11f, same: false));
        Assert.Equal(20f, DenyFade.Refresh(10f, 10f, 20f, same: true));
    }

    [Fact]
    public void NotLit_PointsAtTheTrigger()
    {
        Assert.Equal("Not lit", DenyText.Label(DenyReason.NotLit));
        Assert.Contains("trigger", DenyText.Hint(DenyReason.NotLit));
        Assert.Equal(CueGlyph.Flame, DenyGlyph.For(DenyReason.NotLit));
    }

    [Fact]
    public void Blocked_NamesTheWindowInFront()
    {
        Assert.Equal("Blocked", DenyText.Label(DenyReason.Blocked));
        Assert.Contains("window", DenyText.Hint(DenyReason.Blocked));
        Assert.Equal(CueGlyph.Slash, DenyGlyph.For(DenyReason.Blocked));
    }

    [Fact]
    public void Hints_AreShort()
    {
        for (var r = DenyReason.None + 1; r < DenyReason.Count; r++)
            Assert.True(DenyText.Hint(r).Length <= 24, r.ToString());
    }

    [Fact]
    public void Compose_AddsNextStep_AndDistanceToClose()
    {
        Assert.Equal("Used up", DenyText.Compose(DenyReason.UsedUp, 0f));
        var reach = DenyText.Compose(DenyReason.OutOfReach, 0.43f);
        Assert.StartsWith("Too far\n", reach);
        Assert.Contains("Move 0.4 m closer", reach);
        Assert.Equal("", DenyText.Hint(DenyReason.NeedsTwoHands));
        Assert.Contains("Move closer", DenyText.Compose(DenyReason.OutOfReach, 0f));
    }

    /// <summary>Reasons nothing raises any more (cue audit 2026-11-28); their slots stay.</summary>
    static readonly DenyReason[] Retired =
    {
        DenyReason.ItemWouldDrop,
        DenyReason.Stowed,
        DenyReason.Dropped,
        DenyReason.PackWouldDrop,
        DenyReason.CantCook,
        DenyReason.FuseLit,
        DenyReason.UseOtherHand,
        DenyReason.Revived,
    };

    [Theory]
    // Cut outright.
    [InlineData(DenyReason.NoStamina)]
    [InlineData(DenyReason.NeedsTwoHands)]
    [InlineData(DenyReason.UsedUp)]
    [InlineData(DenyReason.NotWhileClimbing)]
    [InlineData(DenyReason.NeedsGround)]
    [InlineData(DenyReason.FriendsFar)]
    [InlineData(DenyReason.PocketsFull)]
    [InlineData(DenyReason.Occupied)]
    [InlineData(DenyReason.Unanchored)]
    [InlineData(DenyReason.Carried)]
    [InlineData(DenyReason.NotInTrouble)]
    [InlineData(DenyReason.TooSteep)]
    [InlineData(DenyReason.Spoiled)]
    [InlineData(DenyReason.NoPath)]
    [InlineData(DenyReason.CantClone)]
    [InlineData(DenyReason.Petrified)]
    [InlineData(DenyReason.Stuck)]
    [InlineData(DenyReason.NoRevive)]
    [InlineData(DenyReason.TooHeavy)]
    // Partial: haptic-only unless the call site keeps the cue.
    [InlineData(DenyReason.CantUse)]
    [InlineData(DenyReason.TooSoon)]
    [InlineData(DenyReason.PackFull)]
    [InlineData(DenyReason.CantSwitch)]
    [InlineData(DenyReason.Blocked)]
    [InlineData(DenyReason.Locked)]
    [InlineData(DenyReason.NotNow)]
    [InlineData(DenyReason.NeedsFriend)]
    // Retired.
    [InlineData(DenyReason.ItemWouldDrop)]
    [InlineData(DenyReason.Stowed)]
    [InlineData(DenyReason.Dropped)]
    [InlineData(DenyReason.PackWouldDrop)]
    [InlineData(DenyReason.CantCook)]
    [InlineData(DenyReason.FuseLit)]
    [InlineData(DenyReason.UseOtherHand)]
    [InlineData(DenyReason.Revived)]
    public void Budget_HapticOnly(DenyReason reason) => Assert.True(CueBudget.HapticOnly(reason));

    [Theory]
    [InlineData(DenyReason.None)]
    [InlineData(DenyReason.NotHere)]
    [InlineData(DenyReason.HappenedHere)]
    [InlineData(DenyReason.Coach)]
    [InlineData(DenyReason.KeepHolding)]
    [InlineData(DenyReason.OutOfReach)]
    [InlineData(DenyReason.NoWall)]
    [InlineData(DenyReason.AimHigher)]
    [InlineData(DenyReason.AimLower)]
    [InlineData(DenyReason.CantHolster)]
    [InlineData(DenyReason.WrongAngle)]
    [InlineData(DenyReason.HandsFull)]
    [InlineData(DenyReason.NotLit)]
    [InlineData(DenyReason.DangerSoon)]
    [InlineData(DenyReason.WouldPetrify)]
    [InlineData(DenyReason.InTheWay)]
    [InlineData(DenyReason.PocketFull)]
    [InlineData(DenyReason.OutOfSight)]
    [InlineData(DenyReason.ReachToward)]
    public void Budget_KeepsTheFullCue(DenyReason reason) =>
        Assert.False(CueBudget.HapticOnly(reason));

    [Fact]
    public void Budget_HapticOnlyCount_IsTheAuditList()
    {
        int n = 0;
        for (var r = DenyReason.None; r < DenyReason.Count; r++)
            if (CueBudget.HapticOnly(r))
                n++;
        Assert.Equal(35, n);
        Assert.False(CueBudget.HapticOnly(DenyReason.Count));
    }

    [Fact]
    public void Budget_OnlyInTheWayTints()
    {
        for (var r = DenyReason.None; r <= DenyReason.Count; r++)
            Assert.Equal(r == DenyReason.InTheWay, CueBudget.Tints(r));
    }

    [Theory]
    [InlineData(DenyReason.Coach, false)]
    [InlineData(DenyReason.Coach, true)]
    [InlineData(DenyReason.KeepHolding, false)]
    [InlineData(DenyReason.KeepHolding, true)]
    public void Budget_CoachAndKeepHolding_PlayNoSound(DenyReason reason, bool notice) =>
        Assert.False(CueBudget.SoundFor(reason, notice, out _));

    [Theory]
    [InlineData(DenyReason.HappenedHere, true, CueSound.Notice)]
    [InlineData(DenyReason.NotHere, true, CueSound.Notice)]
    [InlineData(DenyReason.OutOfReach, false, CueSound.Refused)]
    [InlineData(DenyReason.NotLit, false, CueSound.Refused)]
    [InlineData(DenyReason.CantUse, false, CueSound.Refused)]
    public void Budget_NoticeBell_ElseRefused(DenyReason reason, bool notice, CueSound sound)
    {
        Assert.True(CueBudget.SoundFor(reason, notice, out var s));
        Assert.Equal(sound, s);
    }

    [Fact]
    public void ClampElevation_TiltsIntoTheWindowKeepingHeading()
    {
        var steep = Vector3.Normalize(new Vector3(1f, 3f, 0f));
        var c = DenyRange.ClampElevation(steep, -0.65f, 0.45f);
        Assert.Equal(0.45f, c.Y, 4);
        Assert.Equal(1f, c.Length(), 4);
        Assert.True(c.X > 0f && Math.Abs(c.Z) < 1e-5f);
        var level = Vector3.Normalize(new Vector3(0f, 0.1f, 1f));
        Assert.Equal(level, DenyRange.ClampElevation(level, -0.65f, 0.45f));
        var down = DenyRange.ClampElevation(-Vector3.UnitY, -0.65f, 0.45f);
        Assert.Equal(-0.65f, down.Y, 4);
        Assert.Equal(1f, down.Length(), 4);
    }

    [Fact]
    public void Boundary_IsWhereTheRangeEnds()
    {
        var o = new Vector3(0f, 1f, 0f);
        var b = DenyRange.Boundary(o, new Vector3(0f, 1f, 5f), 2f);
        Assert.Equal(2f, b.Z, 4);
        Assert.Equal(1f, b.Y, 4);
        var near = new Vector3(0f, 1f, 1f);
        Assert.Equal(near, DenyRange.Boundary(o, near, 2f));
    }

    [Theory]
    // Never "can't" inside the limit: out of range clears as soon as the limit is reached.
    [InlineData(false, 1.99f, true)]
    [InlineData(false, 2.01f, false)]
    // In range turns out only past the margin, so the cue does not flicker at the edge.
    [InlineData(true, 2.05f, true)]
    [InlineData(true, 2.15f, false)]
    public void Range_HysteresisOnlyOnTheCanSide(bool was, float distance, bool expected) =>
        Assert.Equal(expected, DenyRange.Within(distance, 2f, was, 0.1f));
}
