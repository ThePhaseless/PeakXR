namespace PeakXR.Core.Tests;

public class ViewHeightTests
{
    const float Dt = 1f / 72f;

    /// <summary>Runs <paramref name="seconds"/> of frames and returns the output's range from <paramref name="from"/>.</summary>
    static (float Min, float Max, float Last) Run(
        ViewHeight h,
        Func<float, float> body,
        Func<float, float> ground,
        Func<float, bool> open,
        float seconds,
        float from = 0f
    )
    {
        float min = float.MaxValue,
            max = float.MinValue,
            last = 0f;
        for (float t = 0f; t < seconds; t += Dt)
        {
            last = h.Update(body(t), ground(t), open(t), Dt);
            if (t < from)
                continue;
            min = MathF.Min(min, last);
            max = MathF.Max(max, last);
        }
        return (min, max, last);
    }

    [Fact]
    public void OwnMotionOnLevelGround_KeepsTheHeight()
    {
        // Run 14, vr.45: stance walks and leans set the hip 2.31-2.41 m on the same ground; the view rode it.
        var h = new ViewHeight();
        var r = Run(
            h,
            t =>
                t < 2f ? 1.70f
                : t < 4f ? 1.74f
                : t < 6f ? 1.65f
                : 1.78f,
            _ => 0.3f,
            _ => true,
            8f,
            1f
        );
        Assert.True(r.Max - r.Min < 0.002f, $"view height moved {r.Max - r.Min:0.000} m");
        Assert.True(h.Holding);
    }

    [Fact]
    public void GroundRising_LiftsTheView()
    {
        // A stance walk up a step: the ground under the body rises 0.2 m and the view goes with it.
        var h = new ViewHeight();
        var r = Run(h, t => t < 2f ? 1.7f : 1.9f, t => t < 2f ? 0f : 0.2f, _ => true, 4f);
        TestUtil.Near(1.9f, r.Last, 1e-3f);
    }

    [Fact]
    public void ClosedGate_FollowsTheBody()
    {
        // A jump, a crouch, stick walking or a push: the view releases onto the body within a fraction of a second.
        var h = new ViewHeight();
        Run(h, _ => 1.7f, _ => 0f, _ => true, 1f);
        var r = Run(h, t => t < 0.5f ? 1.7f : 1.6f, _ => 0f, t => t < 0.5f, 2f);
        TestUtil.Near(1.6f, r.Last, 1e-3f);
    }

    [Fact]
    public void BodyFarOffTheHeldHeight_CarriesIt()
    {
        // The ground ray missed what the body stands on (a ledge's lip): the view stays within the deadband of it.
        var h = new ViewHeight();
        var r = Run(h, t => t < 1f ? 1.7f : 2.1f, _ => 0f, _ => true, 3f);
        TestUtil.Near(2.1f - ViewHeight.Deadband, r.Last, 1e-3f);
    }

    [Fact]
    public void HopPastTheDeadband_LandsOnTheHeldHeight()
    {
        // b63 n63-lean4, vr.45: a stance push over a 0.13 m bump lifted the hip past the deadband for part of a second.
        // The height it carried the view to stayed, 0.024 m too high until the next stick walk (#356).
        var h = new ViewHeight();
        float before = Run(h, _ => 1.7f, _ => 0f, _ => true, 1f).Last;
        const float Hop = ViewHeight.Deadband + 0.024f;
        var r = Run(
            h,
            t => 1.7f + (t < 0.3f ? Hop * MathF.Sin(MathF.PI * t / 0.3f) : 0f),
            _ => 0f,
            _ => true,
            2f
        );
        Assert.True(r.Max - before < 0.025f, $"the hop lifted the view {r.Max - before:0.000} m");
        TestUtil.Near(before, r.Last, 1e-3f);
    }

    [Theory]
    [InlineData(0.5f, 0f)]
    [InlineData(1f, 0.25f)]
    [InlineData(2f, 0f)]
    [InlineData(2f, 0.5f)]
    [InlineData(2f, 0.75f)]
    public void BodyStayingFarOff_KeepsItsSwayOutOfTheView(float hz, float phase)
    {
        // Standing on what the ground ray misses: once that lasts, the carried height is the held one, so the view does
        // not ride the body's idle sway at the deadband's edge, wherever in the sway the height was kept.
        var h = new ViewHeight();
        Run(h, _ => 1.7f, _ => 0f, _ => true, 1f);
        var r = Run(
            h,
            t => 2.1f + 0.01f * MathF.Sin(2f * MathF.PI * (hz * t + phase)),
            _ => 0f,
            _ => true,
            8f,
            4f
        );
        Assert.True(r.Max - r.Min < 0.002f, $"the view rode {r.Max - r.Min:0.0000} m of sway");
    }

    [Fact]
    public void GroundStepUnderASlowerBody_NeverStepsTheView()
    {
        // A stance walk up a 0.2 m step: the ray finds the step at once, the hip rises over 0.3 s. Held, the view rose
        // the whole deadband on the step's frame (#242).
        var h = new ViewHeight();
        Run(h, _ => 1.7f, _ => 0f, _ => true, 1f);
        float last = h.Update(1.7f, 0f, true, Dt),
            most = 0f;
        for (float t = 0f; t < 2f; t += Dt)
        {
            float v = h.Update(1.7f + 0.2f * MathF.Min(1f, t / 0.3f), 0.2f, true, Dt);
            most = MathF.Max(most, MathF.Abs(v - last));
            last = v;
        }
        Assert.True(most < 0.02f, $"the view stepped {most:0.000} m in one frame");
        TestUtil.Near(1.9f, last, 2e-3f);
    }

    /// <summary>The full VR runs' logged ground rays under a still body (the hip unmoved): vr.315 after the level test
    /// slab was removed from under the stand (1.620 to 0.701 m, f100018-f100029 of 11-28), and vr.307's ledge lean
    /// with the ray between the feet over the edge and back (3.119, 2.173, 3.119 m, f54040-f54067 of 11-22). Held, the
    /// view moved 0.146 m and then 0.30 m in one frame, which the follow's 0.1 m clamp dragged (#242).</summary>
    public static TheoryData<float, float[]> StillBodyGroundJumps =>
        new()
        {
            { 72f, [1.620f, 0.701f] },
            { 90f, [1.620f, 0.701f] },
            { 144f, [1.620f, 0.701f] },
            { 72f, [3.119f, 2.173f, 3.119f] },
            { 144f, [3.119f, 2.173f, 3.119f] },
        };

    [Theory]
    [MemberData(nameof(StillBodyGroundJumps))]
    public void GroundJumpUnderAStillBody_MeetsNoFollowClamp(float fps, float[] grounds)
    {
        const float MaxLag = 0.1f;
        float dt = 1f / fps;
        float body = grounds[0] + 1.5f;
        var h = new ViewHeight();
        float anchor = body,
            worst = 0f;
        for (int i = 0; i < grounds.Length; i++)
        {
            // Each ground for a second: long enough for the hold to engage again on the new ground.
            for (float t = 0f; t < 1f; t += dt)
            {
                float goal = h.Update(body, grounds[i], true, dt);
                float lag = goal - anchor;
                float rate = RigMath.ViewVerticalRate(
                    20f,
                    true,
                    false,
                    float.PositiveInfinity,
                    0f,
                    MaxLag,
                    lag
                );
                anchor = RigMath
                    .Follow(new(0f, anchor, 0f), new(0f, goal, 0f), dt, 20f, rate, MaxLag)
                    .Y;
                worst = MathF.Max(worst, MathF.Abs(lag) * MathF.Exp(-rate * dt));
            }
        }
        Assert.True(worst < MaxLag, $"the follow met its clamp: {worst:0.0000} m of {MaxLag} m");
    }

    [Theory]
    [InlineData(false, 2f)] // gate closed: running, jumping, climbing
    [InlineData(true, 0.2f)] // gate open, no hold yet
    public void GroundJumpWithNoHold_ReportsNoJump(bool open, float before)
    {
        // Jump is logged: only a jump that ends a real hold may report one, or stick running logs twice a second.
        var h = new ViewHeight();
        var twin = new ViewHeight();
        Run(h, _ => 1.7f, _ => 0f, _ => open, before);
        Run(twin, _ => 1.7f, _ => 0f, _ => open, before);
        Assert.False(h.Holding);
        float output = h.Update(1.7f, 0.5f, open, Dt);
        Assert.Equal(0f, h.Jump);
        Assert.False(h.Holding);
        // The twin's ground stays put: on this frame the jump changes nothing it outputs; with the gate open only
        // the engage window (restarted) and the ground-relative height differ afterwards.
        Assert.Equal(twin.Update(1.7f, 0f, open, Dt), output);
        Assert.Equal(twin.Offset, h.Offset);
    }

    [Fact]
    public void GroundJumpUnderAHold_ReportsTheJump()
    {
        var h = new ViewHeight();
        Run(h, _ => 1.7f, _ => 0f, _ => true, 1f);
        Assert.True(h.Holding);
        h.Update(1.7f, 0.5f, true, Dt);
        TestUtil.Near(0.5f, h.Jump, 1e-5f);
        Assert.False(h.Holding);
        h.Reset();
        Assert.Equal(0f, h.Jump);
    }

    [Fact]
    public void NoGround_FollowsTheBody()
    {
        var h = new ViewHeight();
        Run(h, _ => 1.7f, _ => 0f, _ => true, 1f);
        var r = Run(h, _ => 1.6f, _ => float.NaN, _ => true, 1f);
        TestUtil.Near(1.6f, r.Last, 1e-3f);
        Assert.False(h.Holding);
    }

    [Fact]
    public void Engage_WaitsForASteadyStand()
    {
        // Standing up from a crouch the hip still rises after the gate opens; holding at once froze the view low.
        var h = new ViewHeight();
        var r = Run(
            h,
            t => 1.4f + 0.3f * MathF.Min(1f, t / (ViewHeight.EngageSeconds * 0.8f)),
            _ => 0f,
            _ => true,
            2f
        );
        TestUtil.Near(1.7f, r.Last, 0.01f);
    }

    /// <summary>Piecewise-linear height through <paramref name="pts"/> (time, height), flat past the last point.</summary>
    static float Lerp((float T, float H)[] pts, float t)
    {
        for (int i = 1; i < pts.Length; i++)
        {
            if (t <= pts[i].T)
                return pts[i - 1].H
                    + (pts[i].H - pts[i - 1].H) * (t - pts[i - 1].T) / (pts[i].T - pts[i - 1].T);
        }
        return pts[^1].H;
    }

    [Fact]
    public void Bounce_EngagesOnceSettled()
    {
        // r7b vr.54 (t1026.7-1031.8): a top-out's hip ran 4.45, 4.50, 4.077 (held a moment), 4.129, then settled near
        // 4.113. The hold engaged on the trough and sat 0.035-0.049 m off the settled body (I1-height limit 0.03 m).
        (float T, float H)[] pts =
        [
            (0f, 4.45f),
            (0.2f, 4.50f),
            (0.4f, 4.077f),
            (0.6f, 4.077f),
            (0.8f, 4.129f),
            (1f, 4.113f),
        ];
        var h = new ViewHeight();
        for (int k = 0; k <= 360; k++)
        {
            float t = k * Dt;
            float body =
                t < 1f ? Lerp(pts, t) : 4.113f + 0.012f * MathF.Sin(2f * MathF.PI * (t - 1f));
            h.Update(body, 3.608f, true, Dt);
            if (t < 0.8f)
                Assert.False(h.Holding, $"held at t={t:0.000} while the body still bounced");
            if (t >= 2.5f)
            {
                Assert.True(h.Holding, $"not held at t={t:0.000}");
                Assert.True(
                    MathF.Abs(h.Offset) <= 0.030f,
                    $"held {h.Offset:0.000} m off at t={t:0.000}"
                );
            }
        }
    }

    [Fact]
    public void SettledHeight_EngagesAfterEngageSeconds()
    {
        var h = new ViewHeight();
        int first = -1;
        for (int k = 0; k <= 72 && first < 0; k++)
        {
            h.Update(1.7f, 0f, true, Dt);
            if (h.Holding)
                first = k;
        }
        Assert.InRange(
            first * Dt,
            ViewHeight.EngageSeconds - 1.5f * Dt,
            ViewHeight.EngageSeconds + 2f * Dt
        );
    }

    [Fact]
    public void IdleSway_StillEngages()
    {
        // A settled hip jitters about 0.02 m (r7b t1027.5-1031.5); a per-frame speed gate would never let it hold.
        var h = new ViewHeight();
        for (int k = 0; k <= 108; k++)
            h.Update(1.7f + 0.01f * MathF.Sin(2f * MathF.PI * 2f * k * Dt), 0f, true, Dt);
        Assert.True(h.Holding);
    }

    [Theory]
    [InlineData(72f, 0f)]
    [InlineData(72f, 0.25f)]
    [InlineData(144f, 0.25f)]
    [InlineData(30f, 0.25f)]
    [InlineData(72f, 0.6f)]
    public void SwayPastTheBand_StillEngages(float fps, float phase)
    {
        // 0.03 m peak-to-peak at 2 Hz, past SettleBand. Judged from the window's raw first sample, a window opened near
        // a peak restarted about every half cycle and never engaged.
        var h = new ViewHeight();
        float dt = 1f / fps;
        for (float t = 0f; t < 1.5f; t += dt)
            h.Update(1.7f + 0.015f * MathF.Sin(2f * MathF.PI * (2f * t + phase)), 0f, true, dt);
        Assert.True(h.Holding);
    }
}
