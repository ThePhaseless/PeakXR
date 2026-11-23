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
