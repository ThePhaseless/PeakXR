namespace PeakXR.Core.Tests;

public class OutsideShareTests
{
    /// <summary>Marks and samples a wind of <paramref name="wind"/> m/s from <paramref name="from"/> for
    /// <paramref name="seconds"/>, the body drifting with it and PeakXR moving nothing. Returns the end time.</summary>
    static float Blow(OutsideShare share, Vector2 wind, float from, float seconds, float dt)
    {
        int steps = (int)MathF.Round(seconds / dt);
        for (int i = 0; i < steps; i++)
        {
            share.Mark(from + (i * dt));
            share.Sample(dt, wind * dt, peakXRMoving: false, stickIdle: true);
        }
        return from + ((steps - 1) * dt);
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void MarksEveryStepForHalfASecond_AreASteadyForce(float hz)
    {
        float dt = 1f / hz;
        var share = new OutsideShare();
        float t = 0f;
        for (; t < 0.47f; t += dt)
        {
            share.Mark(t);
            share.Sample(dt, new Vector2(0.5f * dt, 0f), false, true);
            Assert.False(share.Steady(t), $"steady at {t}");
            Assert.True(share.ImpulseRule(t), $"no impulse rule at {t}");
        }
        for (; t < 0.53f; t += dt)
        {
            share.Mark(t);
            share.Sample(dt, new Vector2(0.5f * dt, 0f), false, true);
        }
        float last = t - dt;
        Assert.True(share.Steady(last));
        Assert.True(share.HasBaseline);
        Assert.False(share.ImpulseRule(last));

        // The force ends: no longer steady once 0.1 s passes with no mark, and an impulse for 3 s after.
        Assert.True(share.Steady(last + 0.09f));
        Assert.False(share.Steady(last + 0.12f));
        Assert.True(share.ImpulseRule(last + 0.12f));
        Assert.True(share.ImpulseRule(last + 2.9f));
        Assert.False(share.ImpulseRule(last + 3.1f));
    }

    /// <summary>Steps vr.305's full wind (run2-rig) as <c>LocomotionInput.RoomScale</c> does: marks every 0.02 s
    /// physics step before each frame's update, the force ramping over 1 s, the standing body drifting with it up to
    /// 3.6 m/s, plus <paramref name="shove"/> for 0.3 s from <paramref name="shoveAt"/> s after the first mark. Returns
    /// when the force first read steady with a baseline and when a shove first started (s after the first mark, NaN
    /// for never), whether steady was lost after, and w at the end. With <paramref name="holdsFor"/> the body stands
    /// still that long against the wind, then gives and jumps onto the ramp.</summary>
    static (float SteadyAt, float ShoveAt, bool SteadyLost, Vector2 W) BlowWind(
        float hz,
        float shoveAt,
        Vector2 shove,
        float holdsFor = 0f
    )
    {
        const float fixedDt = 0.02f;
        float dt = 1f / hz;
        var share = new OutsideShare();
        var tail = new ShoveTail();
        float fixedTime = 0f;
        float firstMark = float.NaN;
        float steadyAt = float.NaN;
        float shovedAt = float.NaN;
        bool lost = false;
        bool wasShoving = false;
        for (float now = dt; now < 3f; now += dt)
        {
            // Unity runs the frame's physics steps before its Update.
            while (fixedTime + fixedDt <= now)
            {
                fixedTime += fixedDt;
                share.Mark(fixedTime);
                if (float.IsNaN(firstMark))
                    firstMark = fixedTime;
            }
            if (float.IsNaN(firstMark))
                continue;
            float since = now - firstMark;
            var velocity = new Vector2(
                since < holdsFor ? 0f : 3.6f * Math.Clamp(since, 0f, 1f),
                0f
            );
            if (since >= shoveAt && since < shoveAt + 0.3f)
                velocity += shove;
            var w = !share.ImpulseRule(now) && share.Steady(now) ? share.W : Vector2.Zero;
            bool shoving = tail.Update(
                now,
                velocity,
                w,
                true,
                false,
                false,
                share.Drift(now),
                share.Unmeasured(now)
            );
            if (shoving && !wasShoving)
            {
                share.Mark(now);
                if (float.IsNaN(shovedAt))
                    shovedAt = since;
            }
            wasShoving = shoving;
            share.Sample(dt, velocity * dt, shoving, stickIdle: true);
            bool steady = !shoving && share.Steady(now) && !share.ImpulseRule(now);
            if (steady && float.IsNaN(steadyAt))
                steadyAt = since;
            else if (!steady && !float.IsNaN(steadyAt))
                lost = true;
        }
        return (steadyAt, shovedAt, lost, share.W);
    }

    /// <summary>The force must read steady with a baseline by 0.6 s after its first mark and stay so while it blows:
    /// the body's lead over the lagging w is the wind's, never a shove that freezes w (run2-rig: steady at 2.11 s).</summary>
    [Theory]
    [InlineData(25f)]
    [InlineData(30f)]
    [InlineData(90f)]
    public void ARampingWind_IsSteadyWithinSixTenths_AndNeverAShove(float hz)
    {
        var (steadyAt, shoveAt, lost, w) = BlowWind(hz, float.PositiveInfinity, Vector2.Zero);
        Assert.True(float.IsNaN(shoveAt), $"a shove at {shoveAt:0.00} s ({hz} Hz)");
        Assert.True(steadyAt <= 0.6f, $"steady at {steadyAt:0.00} s ({hz} Hz)");
        Assert.False(lost, $"steady lost ({hz} Hz)");
        // Past the ramp w has caught up with the wind.
        TestUtil.Near(new Vector3(3.6f, 0f, 0f), new Vector3(w, 0f), 0.05f);
    }

    /// <summary>A model of vr.305-wind-step's shove at 0.6 m/s mid-ramp (steady at 2.17 s): a standing body that holds
    /// against the wind's first 0.15 s, then gives. w, measured over the still frames, is under
    /// <see cref="ShoveTail.Stop"/> and masks nothing, so the lead read as a shove that froze w for 1.5 s. The impulse
    /// rule holds the walk until w is measured anyway.</summary>
    [Theory]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void AWindTheBodyFirstHoldsAgainst_IsSteadyWithinSixTenths_AndNeverAShove(float hz)
    {
        var (steadyAt, shoveAt, lost, _) = BlowWind(
            hz,
            float.PositiveInfinity,
            Vector2.Zero,
            holdsFor: 0.15f
        );
        Assert.True(float.IsNaN(shoveAt), $"a shove at {shoveAt:0.00} s ({hz} Hz)");
        Assert.True(steadyAt <= 0.6f, $"steady at {steadyAt:0.00} s ({hz} Hz)");
        Assert.False(lost, $"steady lost ({hz} Hz)");
    }

    /// <summary>A friend's 0.7 m/s shove across the wind, its contact mark chained into the wind's run, is a shove:
    /// mid-ramp, with w still lagging the wind, and once w has caught up.</summary>
    [Theory]
    [InlineData(25f, 0.8f)]
    [InlineData(30f, 0.8f)]
    [InlineData(90f, 0.8f)]
    [InlineData(25f, 2f)]
    [InlineData(90f, 2f)]
    public void AShoveAcrossARampingWind_IsAShove(float hz, float at)
    {
        var (_, shoveAt, _, _) = BlowWind(hz, at, new Vector2(0f, 0.7f));
        Assert.True(
            shoveAt >= at && shoveAt <= at + 0.1f,
            $"shove at {shoveAt:0.00} s, across from {at} s ({hz} Hz)"
        );
    }

    [Fact]
    public void AMarkedForcesDrift_IsNoShove_UntilItsMarksStop()
    {
        var share = new OutsideShare();
        var tail = new ShoveTail();
        var fast = new Vector2(0.9f, 0f);
        share.Mark(1f);
        share.Sample(0.02f, fast * 0.02f, peakXRMoving: false, stickIdle: true);
        Assert.False(
            tail.Update(
                1.05f,
                fast,
                Vector2.Zero,
                true,
                false,
                false,
                share.Drift(1.05f),
                share.Unmeasured(1.05f)
            )
        );
        // Its marks stopped: the body still flying is a shove.
        Assert.Equal(Vector2.Zero, share.Drift(1.15f));
        Assert.False(share.Unmeasured(1.15f));
        Assert.True(
            tail.Update(
                1.15f,
                fast,
                Vector2.Zero,
                true,
                false,
                false,
                share.Drift(1.15f),
                share.Unmeasured(1.15f)
            )
        );
    }

    [Fact]
    public void AnIsolatedMark_IsAnImpulse()
    {
        var share = new OutsideShare();
        Assert.False(share.ImpulseRule(0f));
        share.Mark(1f);
        Assert.False(share.Steady(1f));
        Assert.True(share.ImpulseRule(1f));
        Assert.True(share.ImpulseRule(3.9f));
        Assert.False(share.ImpulseRule(4.1f));

        // Marks 0.3 s apart never chain into a steady force.
        for (float t = 10f; t < 12f; t += 0.3f)
        {
            share.Mark(t);
            Assert.False(share.Steady(t));
            Assert.True(share.ImpulseRule(t));
        }
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void ASteadyForceWithoutABaseline_IsStillAnImpulse(float hz)
    {
        float dt = 1f / hz;
        int frames = (int)MathF.Round(hz);
        var share = new OutsideShare();
        // PeakXR pushes the whole time, so no level velocity is drawn and the force stays an impulse.
        for (int i = 0; i < frames; i++)
        {
            share.Mark(i * dt);
            share.Sample(dt, new Vector2(dt, 0f), peakXRMoving: true, stickIdle: true);
        }
        float last = (frames - 1) * dt;
        Assert.True(share.Steady(last));
        Assert.False(share.HasBaseline);
        Assert.True(share.ImpulseRule(last));
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void TheBaseline_FreezesWhilePeakXRMoves_AndIsMeasuredAgainAfter(float hz)
    {
        float dt = 1f / hz;
        var share = new OutsideShare();
        Assert.False(share.HasBaseline);
        float t = Blow(share, new Vector2(0.5f, 0f), 0f, 0.4f, dt);
        Assert.False(share.HasBaseline);
        t = Blow(share, new Vector2(0.5f, 0f), t + dt, 0.6f, dt);
        Assert.True(share.HasBaseline);
        TestUtil.Near(new Vector3(0.5f, 0f, 0f), new Vector3(share.W, 0f), 1e-3f);

        // A push and its coast, then a stick walk: the body moves at 1.5 m/s, the baseline stays.
        for (int i = 1; i <= 50; i++)
        {
            share.Mark(t + (i * dt));
            share.Sample(dt, new Vector2(1.5f * dt, 0f), peakXRMoving: i <= 25, stickIdle: i <= 25);
            TestUtil.Near(new Vector3(0.5f, 0f, 0f), new Vector3(share.W, 0f), 1e-3f);
        }
        t += 50 * dt;

        // The wind turns: measured again over the next 0.5 s of PeakXR moving nothing.
        Blow(share, new Vector2(0f, 0.8f), t + dt, 0.55f, dt);
        TestUtil.Near(new Vector3(0f, 0.8f, 0f), new Vector3(share.W, 0f), 1e-3f);
    }

    [Fact]
    public void ANewForce_MeasuresItsOwnBaseline()
    {
        const float dt = 0.02f;
        var share = new OutsideShare();
        Blow(share, new Vector2(0.5f, 0f), 0f, 1f, dt);
        Assert.True(share.HasBaseline);

        share.Mark(5f);
        Assert.False(share.HasBaseline);
        Assert.Equal(Vector2.Zero, share.W);
    }

    [Fact]
    public void AShoveUnderWind_ComparesSpeedLessTheBaseline()
    {
        // A measured wind still marks every physics step, so its drift is w (LocomotionInput passes both).
        var w = new Vector2(0.5f, 0f);
        // The wind alone, or a little faster along it: no shove.
        Assert.False(
            new ShoveTail().Update(
                0f,
                new Vector2(1f, 0f),
                new Vector2(1f, 0f),
                true,
                false,
                false,
                new Vector2(1f, 0f)
            )
        );
        Assert.False(new ShoveTail().Update(0f, new Vector2(0.9f, 0f), w, true, false, false, w));
        // 0.7 m/s across the wind is a shove, so is 0.7 m/s against it (1.2 m/s relative).
        Assert.True(new ShoveTail().Update(0f, new Vector2(0.5f, 0.7f), w, true, false, false, w));
        Assert.True(new ShoveTail().Update(0f, new Vector2(-0.2f, 0f), w, true, false, false, w));
        // With no force marked and no baseline, 0.9 m/s is a shove.
        Assert.True(
            new ShoveTail().Update(0f, new Vector2(0.9f, 0f), Vector2.Zero, true, false, false)
        );
    }

    [Fact]
    public void AShoveUnderAForceThatBarelyMovesTheBody_StillCounts()
    {
        // A friend leans on a player who holds their ground: w is idle sway, its heading arbitrary.
        var sway = new Vector2(0.005f, 0f);
        Assert.True(
            new ShoveTail().Update(0f, new Vector2(0.9f, 0f), sway, true, false, false, sway)
        );
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void AShove_EndsEveryWindow_UntilSlow(float hz)
    {
        float dt = 1f / hz;
        var fast = new Vector2(0.7f, 0f);
        var slow = new Vector2(0.05f, 0f);

        // Slow from 0.2 s: the tail ends 0.25 s later.
        var tail = new ShoveTail();
        Assert.True(tail.Update(0f, fast, Vector2.Zero, true, false, false));
        for (float t = dt; t < 0.2f; t += dt)
            Assert.True(tail.Update(t, new Vector2(0.3f, 0f), Vector2.Zero, true, false, false));
        float slowFrom = 0.2f;
        for (float t = slowFrom; t < slowFrom + 0.24f; t += dt)
            Assert.True(tail.Update(t, slow, Vector2.Zero, true, false, false), $"ended at {t}");
        Assert.False(tail.Update(slowFrom + 0.26f, slow, Vector2.Zero, true, false, false));

        // A short dip under 0.1 m/s does not end it.
        tail = new ShoveTail();
        Assert.True(tail.Update(0f, fast, Vector2.Zero, true, false, false));
        Assert.True(tail.Update(0.1f, slow, Vector2.Zero, true, false, false));
        Assert.True(tail.Update(0.3f, slow, Vector2.Zero, true, false, false));
        Assert.True(tail.Update(0.31f, new Vector2(0.3f, 0f), Vector2.Zero, true, false, false));
        Assert.True(tail.Update(0.5f, slow, Vector2.Zero, true, false, false));
        Assert.True(tail.Update(0.7f, slow, Vector2.Zero, true, false, false));
        Assert.False(tail.Update(0.76f, slow, Vector2.Zero, true, false, false));

        // Never slow: at most 1.5 s, and it does not start again until the speed drops under the threshold.
        tail = new ShoveTail();
        float s = 0f;
        for (; s < 1.49f; s += dt)
            Assert.True(tail.Update(s, fast, Vector2.Zero, true, false, false), $"ended at {s}");
        Assert.False(tail.Update(1.51f, fast, Vector2.Zero, true, false, false));
        Assert.False(tail.Update(2f, fast, Vector2.Zero, true, false, false));
        Assert.False(tail.Update(2.1f, new Vector2(0.5f, 0f), Vector2.Zero, true, false, false));
        Assert.True(tail.Update(2.2f, fast, Vector2.Zero, true, false, false));
    }

    [Fact]
    public void AStickCoast_IsNoShove()
    {
        var fast = new Vector2(0.9f, 0f);
        Assert.False(
            new ShoveTail().Update(0f, fast, Vector2.Zero, stickIdleHalfSecond: false, false, false)
        );
        Assert.False(
            new ShoveTail().Update(0f, fast, Vector2.Zero, true, pushOrCoast: true, false)
        );
    }

    [Fact]
    public void APivotPiece_IsNoShove()
    {
        var tail = new ShoveTail();
        Assert.False(
            tail.Update(
                0f,
                new Vector2(0.9f, 0f),
                Vector2.Zero,
                true,
                false,
                pieceWithinTenth: true
            )
        );
        Assert.True(tail.Update(0.12f, new Vector2(0.9f, 0f), Vector2.Zero, true, false, false));
    }

    // Winds along the push, across it, against it and slanted, each at every rate.
    public static TheoryData<float, float, float> Winds()
    {
        var data = new TheoryData<float, float, float>();
        float[][] winds =
        [
            [0.5f, 0f],
            [0f, 0.5f],
            [-0.5f, 0f],
            [0.35f, -0.35f],
        ];
        foreach (float[] wind in winds)
        foreach (float hz in new[] { 25f, 72f, 90f, 144f })
            data.Add(wind[0], wind[1], hz);
        return data;
    }

    [Theory]
    [MemberData(nameof(Winds))]
    public void OwnTravel_NeverNegative_NeverAcross(float windX, float windY, float hz)
    {
        float dt = 1f / hz;
        var wind = new Vector2(windX, windY);
        var share = new OutsideShare();
        Blow(share, wind, 0f, 1f, dt);
        Assert.True(share.HasBaseline);

        var heading = new Vector2(1f, 0f);
        // The player's own 0.3 m/s along the push on top of the wind: only that is own travel.
        Vector2 own = share.OwnTravel((wind + new Vector2(0.3f, 0f)) * dt, dt, heading);
        TestUtil.Near(new Vector3(0.3f * dt, 0f, 0f), new Vector3(own, 0f), 1e-5f);

        // Own motion across the push, or held back against it: nothing.
        Assert.True(
            share.OwnTravel((wind + new Vector2(0f, 0.3f)) * dt, dt, heading).Length() < 1e-6f
        );
        Assert.Equal(
            Vector2.Zero,
            share.OwnTravel((wind - new Vector2(0.3f, 0f)) * dt, dt, heading)
        );
        // A heading of any length reads the same; no heading absorbs nothing.
        TestUtil.Near(
            new Vector3(0.3f * dt, 0f, 0f),
            new Vector3(share.OwnTravel((wind + new Vector2(0.3f, 0f)) * dt, dt, heading * 4f), 0f),
            1e-5f
        );
        Assert.Equal(Vector2.Zero, share.OwnTravel(new Vector2(1f, 1f), dt, Vector2.Zero));
    }
}
