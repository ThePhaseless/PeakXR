namespace PeakXR.Core.Tests;

public class StartHeightTests
{
    const float Dt = 1f / 90f;
    const float Head = 1.72f;

    float t;

    /// <summary>One frame at 90 Hz; the clock advances by <see cref="Dt"/>.</summary>
    StartHeightEvent Step(
        StartHeight sh,
        bool present = true,
        bool ready = true,
        bool clear = true,
        float confirm = 0f,
        float skip = 0f,
        float headY = Head,
        float pitch = 0f
    )
    {
        var e = sh.Update(present, ready, clear, confirm, skip, headY, pitch, t, Dt);
        t += Dt;
        return e;
    }

    /// <summary>Feeds <paramref name="seconds"/> of the same input; the last event that was not None, calling
    /// <paramref name="each"/> after every frame.</summary>
    StartHeightEvent Run(
        StartHeight sh,
        float seconds,
        bool present = true,
        bool ready = true,
        bool clear = true,
        float confirm = 0f,
        float skip = 0f,
        float headY = Head,
        float pitch = 0f,
        Action<StartHeightEvent> each = null
    )
    {
        var last = StartHeightEvent.None;
        int frames = (int)MathF.Round(seconds / Dt);
        for (int i = 0; i < frames; i++)
        {
            var e = Step(sh, present, ready, clear, confirm, skip, headY, pitch);
            each?.Invoke(e);
            if (e != StartHeightEvent.None)
                last = e;
        }
        return last;
    }

    /// <summary>Frames until <paramref name="until"/> holds (at most <paramref name="limit"/> s); the seconds it took.</summary>
    float RunUntil(
        StartHeight sh,
        Func<StartHeightEvent, bool> until,
        float limit = 10f,
        float confirm = 0f,
        float headY = Head,
        float pitch = 0f
    )
    {
        float start = t;
        int frames = (int)MathF.Round(limit / Dt);
        for (int i = 0; i < frames; i++)
            if (until(Step(sh, confirm: confirm, headY: headY, pitch: pitch)))
                return t - start;
        Assert.Fail($"not reached in {limit} s: phase {sh.Phase}");
        return float.NaN;
    }

    StartHeight Prompted(StartHeight sh = null)
    {
        sh ??= new StartHeight();
        sh.Arm();
        RunUntil(sh, _ => sh.Phase == StartHeightPhase.Prompt);
        return sh;
    }

    StartHeightEvent Pull(StartHeight sh, bool confirm = true) =>
        Step(sh, confirm: confirm ? 1f : 0f, skip: confirm ? 0f : 1f);

    [Fact]
    public void NotArmed_DoesNothing()
    {
        var sh = new StartHeight();
        Assert.Equal(StartHeightEvent.None, Step(sh, confirm: 1f));
        Assert.Equal(StartHeightEvent.None, Run(sh, 2f));
        Assert.False(sh.Pending);
        Assert.False(sh.TakesTriggers);
        Assert.Equal(StartHeightPhase.Off, sh.Phase);
    }

    [Fact]
    public void NoBody_WaitsSilently()
    {
        // Every StartHeightAbsent term (no body, menu, training island, wake-up, headset off, a recenter on its way) is present
        // false: nothing goes up and nothing is said, however long it lasts.
        var sh = new StartHeight();
        sh.Arm();
        Run(
            sh,
            60f,
            present: false,
            ready: false,
            each: _ =>
            {
                Assert.Equal(StartHeightPhase.Waiting, sh.Phase);
                Assert.False(sh.WaitNoticeDue);
                Assert.False(sh.TakesTriggers);
            }
        );
        Assert.True(sh.Pending);
    }

    [Fact]
    public void Blocked_SaysSoOnce()
    {
        var sh = new StartHeight();
        sh.Arm();
        Run(sh, StartHeight.WaitNoticeSeconds - 0.1f, ready: false);
        Assert.False(sh.WaitNoticeDue);
        Run(sh, 0.2f, ready: false);
        Assert.True(sh.WaitNoticeDue);
        sh.WaitNoticed();
        Assert.False(sh.WaitNoticeDue);
        Run(sh, 60f, ready: false, each: _ => Assert.False(sh.WaitNoticeDue));
        Assert.Equal(StartHeightPhase.Waiting, sh.Phase);
    }

    [Theory]
    [InlineData(40f)]
    [InlineData(-40f)]
    public void LookingAway_NeverPrompts(float pitch)
    {
        var sh = new StartHeight();
        sh.Arm();
        Run(
            sh,
            10f,
            pitch: pitch,
            each: _ =>
            {
                Assert.Equal(StartHeightPhase.Waiting, sh.Phase);
                Assert.False(sh.TakesTriggers);
            }
        );
        // Not looking level while present counts toward the notice.
        Assert.True(sh.WaitNoticeDue);
        float took = RunUntil(sh, _ => sh.Phase == StartHeightPhase.Prompt);
        Assert.True(took <= StartHeight.ReadySeconds + Dt + 1e-4f, $"{took}");
    }

    [Fact]
    public void LookingAtTheLimit_Prompts()
    {
        var sh = new StartHeight();
        sh.Arm();
        RunUntil(sh, _ => sh.Phase == StartHeightPhase.Prompt, pitch: StartHeight.MaxPitchDegrees);
    }

    [Fact]
    public void NotClear_DelaysThePromptWithoutTheNotice()
    {
        // A blink running or due: a player standing perfectly still must not be told to stand still.
        var sh = new StartHeight();
        sh.Arm();
        Run(
            sh,
            10f,
            clear: false,
            each: _ =>
            {
                Assert.Equal(StartHeightPhase.Waiting, sh.Phase);
                Assert.False(sh.WaitNoticeDue);
            }
        );
        float took = RunUntil(sh, _ => sh.Phase == StartHeightPhase.Prompt);
        Assert.True(took <= StartHeight.ReadySeconds + Dt + 1e-4f, $"{took}");
        Assert.True(took >= StartHeight.ReadySeconds - Dt, $"{took}");
    }

    [Fact]
    public void HeldTrigger_DelaysWithoutTheNotice()
    {
        var sh = new StartHeight();
        sh.Arm();
        void Held(StartHeightEvent _)
        {
            Assert.Equal(StartHeightPhase.Waiting, sh.Phase);
            Assert.False(sh.TakesTriggers);
            Assert.False(sh.WaitNoticeDue);
        }
        Run(sh, 5f, confirm: 0.6f, each: Held);
        Run(sh, 5f, skip: 0.3f, each: Held);
        float took = RunUntil(sh, _ => sh.Phase == StartHeightPhase.Prompt);
        Assert.True(took <= StartHeight.ReadySeconds + Dt + 1e-4f, $"{took}");
        Assert.True(sh.TakesTriggers);
    }

    [Fact]
    public void Prompt_NotReady_HidesAndGivesTheTriggersBack()
    {
        var sh = Prompted();
        Assert.True(sh.TakesTriggers);
        Step(sh, ready: false);
        Assert.Equal(StartHeightPhase.Waiting, sh.Phase);
        Assert.False(sh.TakesTriggers);
        float took = RunUntil(sh, _ => sh.Phase == StartHeightPhase.Prompt);
        Assert.True(took >= StartHeight.ReadySeconds - Dt, $"{took}");
        Assert.True(took <= StartHeight.ReadySeconds + Dt + 1e-4f, $"{took}");
    }

    [Fact]
    public void AHide_WithATriggerPartPulled_KeepsThemUntilReleased()
    {
        var sh = Prompted();
        // Under PullAt: not a skip yet.
        Run(sh, 0.2f, skip: 0.4f, each: _ => Assert.Equal(StartHeightPhase.Prompt, sh.Phase));
        var e = Run(
            sh,
            1f,
            ready: false,
            skip: 0.4f,
            each: _ =>
            {
                Assert.Equal(StartHeightPhase.Waiting, sh.Phase);
                Assert.True(sh.TakesTriggers);
            }
        );
        Assert.Equal(StartHeightEvent.None, e);
        Step(sh, ready: false);
        Assert.False(sh.TakesTriggers);
    }

    [Fact]
    public void AHideDuringTheMeasure_WithTheConfirmHeld_KeepsThemUntilReleased()
    {
        var sh = Prompted();
        Step(sh, confirm: 1f);
        Assert.Equal(StartHeightPhase.Measuring, sh.Phase);
        Run(sh, 0.5f, confirm: 1f);
        var e = Run(
            sh,
            1f,
            ready: false,
            confirm: 1f,
            each: _ =>
            {
                Assert.Equal(StartHeightPhase.Waiting, sh.Phase);
                Assert.True(sh.TakesTriggers);
            }
        );
        Assert.Equal(StartHeightEvent.None, e);
        Step(sh, ready: false);
        Assert.False(sh.TakesTriggers);
    }

    [Fact]
    public void Prompt_NotClear_Stays()
    {
        var sh = Prompted();
        Run(
            sh,
            1f,
            clear: false,
            each: _ =>
            {
                Assert.Equal(StartHeightPhase.Prompt, sh.Phase);
                Assert.True(sh.TakesTriggers);
            }
        );
    }

    [Fact]
    public void Measuring_NotClear_KeepsMeasuring()
    {
        var sh = Prompted();
        Pull(sh);
        float pulled = t - Dt;
        var e = StartHeightEvent.None;
        while (e == StartHeightEvent.None && t - pulled < 3f)
        {
            float since = t - pulled;
            e = Step(sh, clear: !(since >= 0.5f && since <= 1f));
            if (e == StartHeightEvent.None)
                Assert.Equal(StartHeightPhase.Measuring, sh.Phase);
        }
        Assert.Equal(StartHeightEvent.Measured, e);
        float took = t - Dt - pulled;
        Assert.InRange(took, 2.0f, 2.3f);
    }

    [Fact]
    public void AVrRestartAtAnotherHeight_IsMeasuredAfterThePull()
    {
        // A VR restart kept the session's old height (1.45 m, one slouched frame). Standing straight at 1.72 m is not
        // measured until the player says so with the pull.
        var sh = Prompted();
        Assert.Equal(StartHeightEvent.None, Run(sh, 30f));
        Assert.Equal(StartHeightPhase.Prompt, sh.Phase);
        Assert.True(float.IsNaN(sh.Value));

        Pull(sh);
        Assert.Equal(StartHeightPhase.Measuring, sh.Phase);
        float pulled = t - Dt;
        var e = StartHeightEvent.None;
        for (int i = 0; e == StartHeightEvent.None && i < 600; i++)
        {
            // 3 mm of sway and one outlier frame.
            float y = i == 120 ? Head + 0.2f : Head + 0.003f * MathF.Sin(i * 0.37f);
            e = Step(sh, headY: y);
        }
        Assert.Equal(StartHeightEvent.Measured, e);
        Assert.InRange(t - Dt - pulled, 2.0f, 2.3f);
        TestUtil.Near(Head, sh.Value, 0.005f);
        Assert.Equal(StartHeightPhase.Off, sh.Phase);
        Assert.Equal(StartHeightEvent.Measured, sh.Last);
        Assert.False(sh.Pending);
    }

    [Fact]
    public void AFirstFrameTakenTooHigh_Changes() =>
        Assert.True(
            StartHeight.Changes(
                1.72f,
                true,
                HeightMode.Standing,
                false,
                RigMath.HeightOffset(true, HeightMode.Standing, 1.80f)
            )
        );

    [Fact]
    public void Changes_KeepsTheSameHeight()
    {
        static float Offset(float y) => RigMath.HeightOffset(true, HeightMode.Standing, y);
        Assert.False(StartHeight.Changes(1.72f, true, HeightMode.Standing, false, Offset(1.71f)));
        Assert.False(StartHeight.Changes(1.72f, true, HeightMode.Standing, false, Offset(1.70f)));
        Assert.True(StartHeight.Changes(1.72f, true, HeightMode.Standing, false, Offset(1.69f)));
    }

    [Theory]
    [InlineData(true, HeightMode.Standing)]
    [InlineData(true, HeightMode.Seated)]
    [InlineData(false, HeightMode.Standing)]
    [InlineData(false, HeightMode.Seated)]
    public void Changes_EveryMode(bool floorTracking, HeightMode mode)
    {
        float from = RigMath.HeightOffset(floorTracking, mode, 1.62f);
        Assert.True(StartHeight.Changes(1.72f, floorTracking, mode, false, from));
        Assert.False(StartHeight.Changes(1.62f, floorTracking, mode, false, from));
    }

    [Fact]
    public void Changes_AHeadOnTheFloor()
    {
        // Unworn, 0.30 m is a headset on the floor: the default height, which offset 0 already is. Worn, it is a
        // player lying down, measured as is (#343).
        Assert.False(StartHeight.Changes(0.30f, true, HeightMode.Standing, false, 0f));
        Assert.True(StartHeight.Changes(0.30f, true, HeightMode.Standing, true, 0f));
    }

    [Fact]
    public void Confirm_KeepsTheTriggersUntilReleased()
    {
        // The confirming pull never also uses the held item.
        var sh = Prompted();
        Pull(sh);
        float took = RunUntil(sh, e => e == StartHeightEvent.Measured, confirm: 1f);
        Assert.InRange(took, 2.0f, 2.3f);
        Assert.Equal(StartHeightPhase.Off, sh.Phase);
        Assert.True(sh.TakesTriggers);
        Run(sh, 1f, confirm: 1f, each: _ => Assert.True(sh.TakesTriggers));
        Step(sh, confirm: StartHeight.RestAt - 0.01f);
        Assert.False(sh.TakesTriggers);
    }

    [Fact]
    public void Skip_EndsItAtOnce()
    {
        var sh = Prompted();
        Assert.Equal(StartHeightEvent.Skipped, Pull(sh, confirm: false));
        Assert.Equal(StartHeightPhase.Off, sh.Phase);
        Assert.Equal(StartHeightEvent.Skipped, sh.Last);
        Assert.False(sh.Pending);
        Run(sh, 1f, skip: 1f, each: _ => Assert.True(sh.TakesTriggers));
        Step(sh);
        Assert.False(sh.TakesTriggers);
        Assert.True(float.IsNaN(sh.Value));
    }

    [Fact]
    public void Skip_WorksWhileMeasuring()
    {
        var sh = Prompted();
        Pull(sh);
        Assert.Equal(StartHeightEvent.None, Run(sh, 0.5f));
        Assert.Equal(StartHeightPhase.Measuring, sh.Phase);
        Assert.Equal(StartHeightEvent.Skipped, Pull(sh, confirm: false));
        Assert.Equal(StartHeightEvent.None, Run(sh, 5f));
        Assert.Equal(StartHeightEvent.Skipped, sh.Last);
        Assert.True(float.IsNaN(sh.Value));
    }

    [Fact]
    public void Measuring_NotReady_GoesBackToWaiting()
    {
        var sh = Prompted();
        Pull(sh);
        Run(sh, 1f);
        Assert.True(sh.Progress > 0f);
        Step(sh, ready: false);
        Assert.Equal(StartHeightPhase.Waiting, sh.Phase);
        Assert.Equal(0f, sh.Progress);
        RunUntil(sh, _ => sh.Phase == StartHeightPhase.Prompt);
        Assert.Equal(StartHeightEvent.None, Run(sh, 5f));
        Assert.Equal(StartHeightPhase.Prompt, sh.Phase);
        Assert.True(float.IsNaN(sh.Value));
    }

    [Fact]
    public void Restless_RetriesAndNeverMeasures_LookingDown()
    {
        var sh = Prompted();
        Pull(sh);
        float pulled = t - Dt;
        float took = RunUntil(sh, e => e == StartHeightEvent.Retry, pitch: -35f) - Dt;
        Assert.True(MathF.Abs(took + Dt - StartHeight.MeasureSeconds) <= Dt + 1e-3f, $"{took}");
        Assert.Equal(StartHeightPhase.Prompt, sh.Phase);
        Assert.True(sh.Retrying);
        Assert.Equal(StartHeightEvent.None, sh.Last);
        Assert.True(float.IsNaN(sh.Value));
        Assert.True(t - pulled > StartHeight.MeasureSeconds - Dt);

        Step(sh, ready: false);
        Assert.False(sh.Retrying);
        RunUntil(sh, _ => sh.Phase == StartHeightPhase.Prompt);
        Assert.False(sh.Retrying);
    }

    [Fact]
    public void Restless_RetriesAndNeverMeasures_Bobbing()
    {
        var sh = Prompted();
        Pull(sh);
        float pulled = t - Dt;
        var e = StartHeightEvent.None;
        while (e == StartHeightEvent.None && t - pulled < 10f)
        {
            // 0.06 m peak to peak at 1.5 Hz, looking level.
            e = Step(sh, headY: Head + 0.03f * MathF.Sin(2f * MathF.PI * 1.5f * t));
            Assert.NotEqual(StartHeightEvent.Measured, e);
        }
        Assert.Equal(StartHeightEvent.Retry, e);
        Assert.True(MathF.Abs(t - Dt - pulled - StartHeight.MeasureSeconds) <= Dt + 1e-3f);
        Assert.Equal(StartHeightPhase.Prompt, sh.Phase);
        Assert.True(sh.Retrying);
    }

    [Fact]
    public void ARetry_NeedsAFreshPull()
    {
        var sh = Prompted();
        Pull(sh);
        RunUntil(sh, e => e == StartHeightEvent.Retry, confirm: 1f, pitch: -35f);
        Run(
            sh,
            5f,
            confirm: 1f,
            each: _ =>
            {
                Assert.Equal(StartHeightPhase.Prompt, sh.Phase);
                Assert.True(sh.TakesTriggers);
            }
        );
        Step(sh);
        Assert.Equal(StartHeightPhase.Prompt, sh.Phase);
        Pull(sh);
        Assert.Equal(StartHeightPhase.Measuring, sh.Phase);
        Assert.False(sh.Retrying);
    }

    [Fact]
    public void ANod_RestartsTheStand()
    {
        var sh = Prompted();
        Pull(sh);
        Run(sh, 1.5f);
        Run(sh, 0.2f, pitch: -30f, each: _ => Assert.Equal(0f, sh.Progress));
        float nodded = t - Dt;
        float took = RunUntil(sh, e => e == StartHeightEvent.Measured);
        Assert.InRange(t - Dt - nodded, 2.0f, 2.3f);
        Assert.True(took > 0f);
    }

    [Fact]
    public void Progress_FillsOverTheStand()
    {
        var sh = Prompted();
        Pull(sh);
        Assert.Equal(0f, sh.Progress);
        float prev = 0f,
            most = 0f;
        var e = StartHeightEvent.None;
        while (e == StartHeightEvent.None)
        {
            e = Step(sh);
            if (e != StartHeightEvent.None)
                break;
            Assert.True(sh.Progress >= prev, $"{sh.Progress} after {prev}");
            prev = sh.Progress;
            most = MathF.Max(most, sh.Progress);
        }
        Assert.Equal(StartHeightEvent.Measured, e);
        Assert.True(most > 0.9f, $"{most}");
        Assert.Equal(0f, sh.Progress);
    }

    [Fact]
    public void Cancel_EndsIt()
    {
        var sh = Prompted();
        sh.Cancel();
        Assert.False(sh.Pending);
        Assert.Equal(StartHeightEvent.None, Step(sh));
        Assert.Equal(StartHeightEvent.None, sh.Last);
        Assert.False(sh.TakesTriggers);
        Assert.Equal(StartHeightEvent.None, Run(sh, 2f, confirm: 1f));
        Assert.False(sh.Pending);
    }

    [Fact]
    public void Cancel_FromWaiting_GivesNothingBack()
    {
        // The state a recenter's landing finds: the prompt hides while a recenter is on its way.
        var sh = new StartHeight();
        sh.Arm();
        Run(sh, 1f, present: false, ready: false);
        sh.Cancel();
        Assert.False(sh.Pending);
        Assert.False(sh.TakesTriggers);
        Assert.False(sh.WaitNoticeDue);
    }

    [Fact]
    public void Cancel_WithATriggerHeld_KeepsItUntilReleased()
    {
        var sh = Prompted();
        Run(sh, 0.1f, confirm: 0.4f);
        sh.Cancel();
        Assert.True(sh.TakesTriggers);
        Step(sh, confirm: 0.4f);
        Assert.True(sh.TakesTriggers);
        Step(sh);
        Assert.False(sh.TakesTriggers);
    }

    [Fact]
    public void ArmAgain_RunsAgain()
    {
        var sh = new StartHeight();
        sh.Arm();
        Run(sh, StartHeight.WaitNoticeSeconds + 0.1f, ready: false);
        Assert.True(sh.WaitNoticeDue);
        sh.WaitNoticed();
        Prompted(sh);
        Pull(sh);
        RunUntil(sh, e => e == StartHeightEvent.Measured);
        TestUtil.Near(Head, sh.Value, 0.001f);

        sh.Arm();
        Assert.True(sh.Pending);
        Assert.Equal(StartHeightPhase.Waiting, sh.Phase);
        Assert.Equal(StartHeightEvent.Measured, sh.Last);
        Run(sh, StartHeight.WaitNoticeSeconds + 0.1f, ready: false);
        Assert.True(sh.WaitNoticeDue);
        sh.WaitNoticed();
        Prompted(sh);
        Pull(sh);
        RunUntil(sh, e => e == StartHeightEvent.Measured, headY: 1.50f);
        TestUtil.Near(1.50f, sh.Value, 0.001f);
    }
}
