using System.Collections.Generic;

namespace PeakXR.Core.Tests;

public class StepWarnTests
{
    /// <summary>The band (<c>StanceWalk.Start</c>): the debt at which a step comes.</summary>
    static readonly float Band = new StanceWalk().Start;

    /// <summary>How far a debt of <paramref name="debt"/> still is from the step, as <c>StanceWalk.ToStep</c> reads it
    /// with no rest.</summary>
    static float ToStep(float debt) => Band - debt;

    /// <summary>One tick: when, and how strong.</summary>
    readonly record struct Tick(float At, float Amplitude);

    /// <summary>Runs <paramref name="warn"/> at <paramref name="fps"/> from frame <paramref name="from"/> for
    /// <paramref name="seconds"/>, with the inputs <paramref name="at"/> gives for each time (and whether the head
    /// glances, from <paramref name="glancing"/>, else never); returns the ticks.</summary>
    static List<Tick> Drive(
        StepWarn warn,
        float fps,
        float seconds,
        Func<float, (float toStep, bool suppressed, bool pushing)> at,
        int from = 0,
        Func<float, bool> glancing = null
    )
    {
        var ticks = new List<Tick>();
        int frames = (int)(seconds * fps);
        for (int i = from; i < from + frames; i++)
        {
            float now = i / fps;
            var (toStep, suppressed, pushing) = at(now);
            bool glance = glancing?.Invoke(now) ?? false;
            if (warn.Update(now, toStep, suppressed, pushing, out float amplitude, glance))
                ticks.Add(new Tick(now, amplitude));
        }
        return ticks;
    }

    static List<Tick> Hold(StepWarn warn, float fps, float seconds, float debt, int from = 0) =>
        Drive(warn, fps, seconds, _ => (ToStep(debt), false, false), from);

    [Fact]
    public void TheCurve_RunsFromTheStretchStartToTheStep()
    {
        Assert.Equal(0f, StepWarn.Urgency(StepWarn.Stretch), 5);
        Assert.Equal(1f, StepWarn.Urgency(0f), 5);
        Assert.Equal(1f, StepWarn.Urgency(-0.1f), 5);
        Assert.Equal(0f, StepWarn.Urgency(0.1f), 5);
        Assert.Equal(0.25f, StepWarn.Urgency(StepWarn.Stretch / 2f), 5);
        Assert.Equal(0.3f, StepWarn.Interval(0f), 5);
        Assert.Equal(0.1f, StepWarn.Interval(1f), 5);
        Assert.Equal(0.06f, StepWarn.Amplitude(0f), 5);
        Assert.Equal(0.14f, StepWarn.Amplitude(1f), 5);
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void Silent_ThroughTheFirstTwoThirdsOfTheBand(float fps)
    {
        foreach (float debt in new[] { 0f, 0.02f, 0.05f, 0.08f, 0.095f, 0.099f })
        {
            var warn = new StepWarn();
            Assert.Empty(Hold(warn, fps, 5f, debt));
            Assert.False(warn.Active);
            Assert.Equal(0, warn.On);
        }
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void Rises_OverTheLastHoldBand(float fps)
    {
        // The debt eases from just inside 0.10 m (0.10 itself sits on the stretch's float edge) to 0.15 m over 6 s, then holds
        // at the step's distance for 1 s.
        var warn = new StepWarn();
        var ticks = Drive(
            warn,
            fps,
            7f,
            t => (ToStep(0.1001f + 0.0499f * Math.Min(t / 6f, 1f)), false, false)
        );

        Assert.True(ticks.Count > 10, $"{ticks.Count} ticks");
        Assert.InRange(ticks[0].At, StepWarn.Dwell - 1e-4f, StepWarn.Dwell + 1f / fps + 1e-4f);
        Assert.InRange(ticks[0].Amplitude, 0.06f, 0.065f);
        Assert.Equal(0.14f, ticks[^1].Amplitude, 4);
        float frame = 1f / fps;
        for (int i = 1; i < ticks.Count; i++)
        {
            Assert.True(
                ticks[i].Amplitude >= ticks[i - 1].Amplitude,
                $"amplitude fell at tick {i}"
            );
            if (i < 2)
                continue;
            float gap = ticks[i].At - ticks[i - 1].At;
            float before = ticks[i - 1].At - ticks[i - 2].At;
            // A frame's rounding either way; the wait itself only shortens.
            Assert.True(
                gap <= before + frame + 1e-4f,
                $"gap {gap:0.000} after {before:0.000} at tick {i}"
            );
        }
        float firstGap = ticks[1].At - ticks[0].At;
        float lastGap = ticks[^1].At - ticks[^2].At;
        Assert.InRange(firstGap, 0.25f, 0.3f + frame + 1e-4f);
        Assert.InRange(lastGap, 0.1f - 1e-4f, 0.1f + frame + 1e-4f);
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void HoldsAtTheTop_PastTheThreshold_UntilThePush(float fps)
    {
        // Past the step's distance the walk waits out its delay: the warning holds at full urgency the whole time.
        float delay = new StanceWalk().Delay;
        var warn = new StepWarn();
        var ticks = Hold(warn, fps, StepWarn.Dwell + delay, 0.2f);

        Assert.True(warn.Active);
        Assert.All(ticks, t => Assert.Equal(StepWarn.Amplitude(1f), t.Amplitude, 5));
        // A tick every 0.1 s, rounded up to whole frames (0.12 s at 25 Hz).
        float gap = MathF.Ceiling(0.1f * fps - 1e-3f) / fps;
        Assert.InRange(ticks.Count, (int)(delay / gap) - 1, (int)(delay / gap) + 2);
        Assert.True(ticks[^1].At > delay, $"last tick at {ticks[^1].At:0.00} s");

        int from = (int)((StepWarn.Dwell + delay) * fps);
        Assert.Empty(Drive(warn, fps, 1f, _ => (ToStep(0.2f), false, true), from));
        Assert.False(warn.Active);
        Assert.Equal(1, warn.On);
        Assert.Equal(1, warn.Off);
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void Stops_AtThePush_AndWhenTheDebtDropsBack(float fps)
    {
        var pushed = new StepWarn();
        Assert.NotEmpty(Hold(pushed, fps, 1f, 0.13f));
        int from = (int)fps;
        Assert.Empty(Drive(pushed, fps, 2f, _ => (ToStep(0.13f), false, true), from));
        Assert.False(pushed.Active);

        // Back to 0.09 m of debt is 0.01 m past the hysteresis: silent from the first frame there.
        var dropped = new StepWarn();
        Assert.NotEmpty(Hold(dropped, fps, 1f, 0.13f));
        Assert.Empty(Hold(dropped, fps, 2f, 0.07f, from));
        Assert.False(dropped.Active);
        Assert.Equal(1, dropped.Off);

        // 0.09 m sits inside the hysteresis: still on, at the stretch's first tick.
        var held = new StepWarn();
        Assert.NotEmpty(Hold(held, fps, 1f, 0.13f));
        Assert.NotEmpty(Hold(held, fps, 2f, 0.09f, from));
        Assert.True(held.Active);
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void NoiseAtTheStretchStart_TogglesAtMostOnce(float fps)
    {
        // Frame noise of 0.01 m: the head never stays in the stretch for the dwell.
        var rng = new Random(169);
        var jitter = new StepWarn();
        Drive(
            jitter,
            fps,
            10f,
            _ => (ToStep(0.10f + 0.01f * (2f * (float)rng.NextDouble() - 1f)), false, false)
        );
        Assert.InRange(jitter.On + jitter.Off, 0, 1);

        // A slow sway of 0.01 m: in the stretch long enough to start, never 0.02 m out of it to stop.
        var sway = new StepWarn();
        Drive(sway, fps, 10f, t => (ToStep(0.10f + 0.01f * MathF.Sin(MathF.PI * t)), false, false));
        Assert.InRange(sway.On + sway.Off, 0, 1);
    }

    /// <summary>
    /// The neck model's level offset at <paramref name="yaw"/> degrees when the model's neck sits
    /// <paramref name="error"/> metres along the head's forward from the true one: the head turns on the true neck,
    /// so the model's neck sweeps the chord <c>(R(yaw) - I)·error</c>.
    /// </summary>
    static Vector2 NeckError(float yaw, float error)
    {
        float r = yaw * MathF.PI / 180f;
        return new Vector2(MathF.Sin(r), MathF.Cos(r) - 1f) * error;
    }

    /// <summary>The yaw of vr.302's scripted glance (<c>ScriptGlance</c>) <paramref name="t"/> s in: out over 0.35 s,
    /// held <paramref name="held"/> s, back over 0.35 s, eased, to 70 degrees.</summary>
    static float GlanceYaw(float t, float held)
    {
        float k =
            t < 0.35f ? t / 0.35f
            : t < 0.35f + held ? 1f
            : t < 0.7f + held ? 1f - (t - 0.35f - held) / 0.35f
            : 0f;
        k = Math.Clamp(k, 0f, 1f);
        return 70f * k * k * (3f - 2f * k);
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void AGlance_NeverTicks(float fps)
    {
        // A 0.02 m chord at the glance's 70 degree peak, from a 0.09 m held offset along the head's forward.
        float error = 0.02f / (2f * MathF.Sin(35f * MathF.PI / 180f));
        var offset = new Vector2(0f, 0.09f);

        // vr.302's held glance, with the model's neck ahead of the true one as the self-test's scripted neck has it
        // (0.1 m swing against the model's 0.09 m): the chord swings back across the offset.
        // A quick glance (no hold) with the model's neck behind the true one, the worst way: the chord adds 0.0115 m
        // along the offset and the debt passes 0.10 m only around the peak, for less than the dwell.
        foreach (var (held, sign) in new[] { (0.3f, 1f), (0f, -1f) })
        {
            var warn = new StepWarn();
            var ticks = Drive(
                warn,
                fps,
                4f,
                t =>
                {
                    float yaw = GlanceYaw(t % 1f, held);
                    return (ToStep((offset + NeckError(yaw, sign * error)).Length()), false, false);
                }
            );
            Assert.Empty(ticks);
            Assert.Equal(0, warn.On);
        }
    }

    /// <summary>Holds <paramref name="toStep"/> for <paramref name="seconds"/> with the head glancing or not.</summary>
    static List<Tick> HoldAt(
        StepWarn warn,
        float fps,
        float seconds,
        float toStep,
        bool glancing,
        int from = 0
    ) => Drive(warn, fps, seconds, _ => (toStep, false, false), from, _ => glancing);

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void Glancing_InTheStretchBeforeItsLastPart_NeverTicks(float fps)
    {
        // vr.302: a glance's neck error held past the dwell took a still head 0.01 m into the stretch. While the head
        // is turned on its neck the warning starts only in the last Stretch - GlanceMargin.
        var warn = new StepWarn();
        Assert.Empty(HoldAt(warn, fps, 1f, 0.04f, glancing: true));
        Assert.False(warn.Active);
        Assert.Equal(0, warn.On);
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void Glancing_InTheLastPart_TicksAfterTheDwell(float fps)
    {
        // A real lean with the head turned still warns before its step.
        Assert.True(0.015f <= StepWarn.Stretch - StepWarn.GlanceMargin);
        var ticks = HoldAt(new StepWarn(), fps, 1f, 0.015f, glancing: true);
        Assert.NotEmpty(ticks);
        Assert.InRange(ticks[0].At, StepWarn.Dwell - 1e-4f, StepWarn.Dwell + 1f / fps + 1e-4f);
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void AGlanceThatEnds_InTheStretch_TicksADwellAfter(float fps)
    {
        var warn = new StepWarn();
        Assert.Empty(HoldAt(warn, fps, 1f, 0.04f, glancing: true));
        int from = (int)fps;
        var ticks = HoldAt(warn, fps, 1f, 0.04f, glancing: false, from);
        Assert.NotEmpty(ticks);
        float switchAt = from / fps;
        Assert.InRange(
            ticks[0].At - switchAt,
            StepWarn.Dwell - 1e-4f,
            StepWarn.Dwell + 1f / fps + 1e-4f
        );
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void AGlanceOnceTicking_KeepsTheSamePace(float fps)
    {
        // The glance moves only the start: a warning already on stops by the usual rule, so it ticks as before.
        var glanced = new StepWarn();
        var straight = new StepWarn();
        Assert.NotEmpty(HoldAt(glanced, fps, 1f, 0.04f, glancing: false));
        Assert.NotEmpty(HoldAt(straight, fps, 1f, 0.04f, glancing: false));
        int from = (int)fps;
        var ticks = HoldAt(glanced, fps, 2f, 0.04f, glancing: true, from);
        Assert.NotEmpty(ticks);
        Assert.Equal(HoldAt(straight, fps, 2f, 0.04f, glancing: false, from), ticks);
        Assert.True(glanced.Active);
        Assert.Equal(0, glanced.Off);
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void AStickWalk_ARoomWalk_ATurn_NeverTick(float fps)
    {
        // A stick walk: the offset grows into the stretch while the stick moves (suppressed), then the walk closes it.
        var stick = new StepWarn();
        Assert.Empty(Drive(stick, fps, 3f, t => (ToStep(Math.Min(0.05f * t, 0.14f)), true, false)));

        // A room walk: the neck moves faster than NeckWalkSpeed, so the caller suppresses it at any debt.
        var room = new StepWarn();
        Assert.Empty(Drive(room, fps, 3f, t => (ToStep(0.12f + 0.02f * (t % 1f)), true, false)));

        // A turn suppresses nothing: the pivot keeps the debt, so ToStep stays where it was, outside the stretch.
        var turn = new StepWarn();
        Assert.Empty(Hold(turn, fps, 3f, 0.08f));

        Assert.Equal(0, stick.On + room.On + turn.On);
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void RoomScaleOff_NeverTicks(float fps)
    {
        // Room-scale walking off: no step comes, so the caller suppresses the warning at any debt.
        var warn = new StepWarn();
        Assert.Empty(Drive(warn, fps, 5f, t => (ToStep(0.05f * t), true, false)));
        Assert.False(warn.Active);
        Assert.Equal(0, warn.On);

        // Turned off while ticking: silent from that frame.
        var on = new StepWarn();
        Assert.NotEmpty(Hold(on, fps, 1f, 0.14f));
        Assert.Empty(Drive(on, fps, 2f, _ => (ToStep(0.14f), true, false), (int)fps));
        Assert.Equal(1, on.Off);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyTheOffHand(bool leftHanded)
    {
        bool offLeft = StepWarn.HandLeft(leftHanded);
        Assert.Equal(!leftHanded, offLeft);

        var capture = new CueCapture();
        var warn = new StepWarn();
        for (int i = 0; i < 90; i++)
        {
            float now = i / 90f;
            if (warn.Update(now, ToStep(0.14f), false, false, out float amplitude))
                capture.Feel(
                    offLeft,
                    CueFeel.StepWarn,
                    amplitude,
                    delivered: true,
                    muted: false,
                    now
                );
        }

        Assert.True(capture.Felt(offLeft, CueFeel.StepWarn, 0f, out var why), why);
        Assert.False(capture.Felt(!offLeft, CueFeel.StepWarn, 0f, out _));
    }

    [Fact]
    public void Reset_StopsAndCountsTheOff()
    {
        var warn = new StepWarn();
        Assert.NotEmpty(Hold(warn, 90f, 1f, 0.14f));
        warn.Reset();
        Assert.False(warn.Active);
        Assert.Equal(1, warn.Off);

        // The dwell starts over.
        Assert.False(warn.Update(1f, ToStep(0.14f), false, false, out _));
        Assert.False(warn.Active);
    }

    [Fact]
    public void ANaNDistance_IsOutsideTheStretch()
    {
        var warn = new StepWarn();
        Assert.Empty(Drive(warn, 90f, 2f, _ => (float.NaN, false, false)));
        Assert.Equal(0, warn.On);
    }

    /// <summary>A walk that pushed twice from 0.5 m and rested on <paramref name="rest"/> (at 90 Hz): a leftover past
    /// HoldBand that a fresh walk would tick on, left after <see cref="StanceWalk.MaxPushes"/>.</summary>
    static StanceWalk RestedOn(Vector2 rest)
    {
        const float dt = 1f / 90f;
        var w = new StanceWalk();
        w.Update(new Vector2(0.5f, 0f), Vector2.Zero, 0f, canWalk: true, dt);
        // Each push ends on rest and settles still there; past HoldBand the first settle pushes again.
        for (int push = 0; push < w.MaxPushes; push++)
        {
            w.Update(rest, new Vector2(1.3f, 0f), 0f, canWalk: true, dt);
            for (float t = 0f; t < w.SettleMax + 2f * dt; t += dt)
                w.Update(rest, Vector2.Zero, 0f, canWalk: true, dt);
        }
        // Out of pushes inside Start: a rest, not a block, so the step warning and the at-once step read it as one.
        Assert.True(w.Rested);
        Assert.False(w.Blocked);
        Assert.Equal(w.MaxPushes, w.Pushes);
        return w;
    }

    /// <summary>Drives a walk and the warning together for <paramref name="seconds"/> on the debt
    /// <paramref name="debt"/> gives for each time; the warning reads the walk's <see cref="StanceWalk.ToStep"/> and is
    /// quiet while the walk is blocked or suppressed, as LocomotionInput.StepWarning keeps it.</summary>
    static List<Tick> DriveWalk(
        StanceWalk walk,
        float fps,
        float seconds,
        Func<float, Vector2> debt
    )
    {
        var warn = new StepWarn();
        return Drive(
            warn,
            fps,
            seconds,
            t =>
            {
                walk.Update(debt(t), Vector2.Zero, 0f, canWalk: true, 1f / fps);
                return (
                    walk.ToStep,
                    walk.Blocked || walk.Reason == StanceBlock.Suppressed,
                    walk.State == StanceWalkPhase.Push
                );
            }
        );
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void StepWarn_AfterARest_ReadsFromTheRestPoint(float fps)
    {
        // A walk left 0.1 m off after both its pushes: the head held there, or 0.03 m further out, is far from the next step (Start from the
        // rest point), so nothing ticks, though the debt alone sits in the stretch. Leaning on 0.12 m from the rest
        // point enters the stretch, and it ticks.
        var rest = new Vector2(0.1f, 0f);
        Assert.Empty(DriveWalk(RestedOn(rest), fps, 3f, _ => rest + new Vector2(0.03f, 0f)));
        var fresh = new StanceWalk();
        Assert.NotEmpty(DriveWalk(fresh, fps, 1f, _ => new Vector2(0.13f, 0f)));
        Assert.NotEmpty(DriveWalk(RestedOn(rest), fps, 1f, _ => rest + new Vector2(0f, 0.13f)));
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void StepWarn_AtAnEdge_RampsTowardStartAsOnFlatGround(float fps)
    {
        // #167: the band is the only cut-off, at an edge too. The walk takes no ground input, so a head easing toward a
        // drop reads the same ToStep, and the same ticks, as on flat ground: rising to the step at Start.
        static Vector2 Lean(float t) => new(0.1001f + 0.0499f * Math.Min(t / 4f, 1f), 0f);
        var ticks = DriveWalk(new StanceWalk(), fps, 4f, Lean);
        var flat = Drive(new StepWarn(), fps, 4f, t => (ToStep(Lean(t).X), false, false));
        Assert.NotEmpty(ticks);
        Assert.Equal(flat, ticks);
        Assert.True(ticks[^1].Amplitude > ticks[0].Amplitude, "never rose");
    }
}
