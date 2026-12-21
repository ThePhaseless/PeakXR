namespace PeakXR.Core.Tests;

public class StandingEyeTests
{
    const float Dt = 1f / 72f;

    /// <summary>Feeds <paramref name="height"/> each frame for <paramref name="seconds"/>; true when a measure lands.</summary>
    static bool Feed(
        StandingEye eye,
        ref float t,
        float seconds,
        Func<int, float> height,
        bool steady = true
    )
    {
        bool done = false;
        int frames = (int)MathF.Round(seconds / Dt);
        for (int i = 0; i < frames; i++, t += Dt)
            done |= eye.Update(steady, height(i), t);
        return done;
    }

    [Fact]
    public void BendLimit_DropsTheEyesFarLessThanTheMeasureResolves()
    {
        // The lean bends the spine to keep the eyes on a still head the body has drifted a little from: 0.59 degrees for
        // 2 cm in the #367 launches, past EyeCalibration's 0.5, so the stand was never measured. The eyes sit about 1 m
        // over the spine and up to 0.16 m ahead of the mass centre; a forward bend lowers them by both.
        float drop = StandingEye.EyeDrop(1f, 0.16f, StandingEye.MaxBendDegrees);
        Assert.True(drop < 0.003f, $"{drop}");
        Assert.True(drop < StandingEye.Deadband / 6f);
        Assert.True(StandingEye.MaxBendDegrees > 0.59f);
        Assert.True(StandingEye.MaxBendDegrees > EyeCalibration.MaxBendDegrees);
        // 1 - cos for the height, the sine for the part ahead.
        TestUtil.Near(0.000152f + 0.16f * 0.017452f, StandingEye.EyeDrop(1f, 0.16f, 1f), 0.000002f);
        TestUtil.Near(
            StandingEye.EyeDrop(1f, 0.16f, 1f),
            StandingEye.EyeDrop(1f, -0.16f, 1f),
            1e-7f
        );
        Assert.Equal(0f, StandingEye.EyeDrop(1f, 0.16f, 0f));
    }

    [Fact]
    public void MayMeasure_OnlyWithTheHandsIn()
    {
        // A hand out at full reach pulls the body after it (EyeCalibration.MaxHandReach), as the eye model knows.
        Assert.False(StandingEye.MayMeasure(0f, false));
        Assert.True(StandingEye.MayMeasure(0.59f, true));
        Assert.False(StandingEye.MayMeasure(StandingEye.MaxBendDegrees, true));
    }

    [Fact]
    public void Measures_TheMedianAfterSettling()
    {
        var eye = new StandingEye();
        float t = 0f;
        // The first second is the body settling (a get-up, a landing): low and moving, never counted.
        Assert.False(Feed(eye, ref t, StandingEye.SettleSeconds, i => 1.30f + 0.002f * i));
        // Then a steady stand with a little idle sway and one outlier frame.
        Assert.True(
            Feed(
                eye,
                ref t,
                StandingEye.SampleSeconds + 0.1f,
                i => i == 5 ? 1.2f : 1.56f + 0.004f * MathF.Sin(i)
            )
        );
        Assert.True(eye.Measured);
        TestUtil.Near(1.56f, eye.Value, 0.004f);
        Assert.True(eye.Spread < StandingEye.MaxSpread);
    }

    [Fact]
    public void AnUnsteadyFrame_StartsOver()
    {
        var eye = new StandingEye();
        float t = 0f;
        Assert.False(Feed(eye, ref t, 1.5f, _ => 1.56f));
        // A step, a crouch, a slope: the run restarts and needs its full settle and sample time again.
        Assert.False(eye.Update(false, 1.56f, t));
        t += Dt;
        Assert.False(Feed(eye, ref t, 1.5f, _ => 1.56f));
        Assert.True(Feed(eye, ref t, 0.6f, _ => 1.56f));
    }

    [Fact]
    public void AStillMovingBody_IsNotMeasured()
    {
        var eye = new StandingEye();
        float t = 0f;
        // Rising 0.1 m over the sample second: the spread is too wide, so it keeps waiting.
        Assert.False(Feed(eye, ref t, 2.1f, i => 1.40f + 0.1f * MathF.Min(1f, i * Dt - 1f)));
        Assert.False(eye.Measured);
        Assert.False(eye.Update(true, float.NaN, t));
    }

    [Fact]
    public void OneMeasurePerCharacter_UntilReset()
    {
        var eye = new StandingEye();
        float t = 0f;
        Assert.True(Feed(eye, ref t, 2.1f, _ => 1.56f));
        Assert.False(Feed(eye, ref t, 3f, _ => 1.40f));
        TestUtil.Near(1.56f, eye.Value);
        eye.Reset();
        Assert.False(eye.Measured);
        Assert.True(Feed(eye, ref t, 2.1f, _ => 1.40f));
        TestUtil.Near(1.40f, eye.Value);
    }

    [Fact]
    public void Keep_HoldsTheSessionValueWithinTheDeadband()
    {
        // The first measure is taken as is; a later one within 2 cm keeps it (no scale change, no blink).
        TestUtil.Near(1.56f, StandingEye.Keep(float.NaN, 1.56f));
        TestUtil.Near(1.56f, StandingEye.Keep(1.56f, 1.575f));
        TestUtil.Near(1.56f, StandingEye.Keep(1.56f, 1.545f));
        // A real difference is taken.
        TestUtil.Near(1.50f, StandingEye.Keep(1.56f, 1.50f));
    }

    [Fact]
    public void DefaultScoutEye_IsTheMeasuredStand_SoTheFloorFitsBeforeAnyMeasure()
    {
        // #367: 30 airport launches measured the scout's standing eye at 1.454-1.460 m (the 0.4.0 session: 1.457). With a
        // real adult's 1.65 instead, the game floor sat 0.2 m above the real one until the measure landed (#426).
        foreach (float measured in new[] { 1.454f, 1.457f, 1.460f })
        {
            // The first measure stays within the deadband: no new scale, no blink.
            Assert.Equal(
                StandingEye.DefaultScoutEye,
                StandingEye.Keep(StandingEye.DefaultScoutEye, measured)
            );
            foreach (float real in new[] { 1.45f, 1.60f, 1.73f })
            {
                float rig = WorldScale.RigScale(WorldScale.Auto(real, StandingEye.DefaultScoutEye));
                Assert.True(
                    MathF.Abs(WorldScale.FloorReach(measured, real, rig)) <= 0.02f,
                    $"{measured} {real}"
                );
            }
        }
        // A scout that stands more than the deadband off still replaces it.
        TestUtil.Near(1.50f, StandingEye.Keep(StandingEye.DefaultScoutEye, 1.50f));
    }

    [Fact]
    public void Progress_IsZeroUntilSteady_FillsOverSettleAndSample_AndFallsBackWhenTheStandBreaks()
    {
        var eye = new StandingEye();
        float t = 0f;
        Assert.Equal(0f, eye.Progress(t));
        Feed(eye, ref t, 1f, _ => 1.45f);
        TestUtil.Near(0.5f, eye.Progress(t - Dt), 0.02f);
        Assert.False(eye.Update(false, 1.45f, t));
        Assert.Equal(0f, eye.Progress(t));
        t += Dt;

        // A stand that spreads too wide starts its sample second again: back to the settle's end.
        float prev = 0f;
        bool restarted = false;
        for (int i = 0; i < 300 && !restarted; i++, t += Dt)
        {
            eye.Update(true, i % 2 == 0 ? 1.40f : 1.50f, t);
            float p = eye.Progress(t);
            if (p < prev - 0.1f)
            {
                restarted = true;
                TestUtil.Near(0.5f, p, 0.001f);
            }
            prev = p;
        }
        Assert.True(restarted);

        Assert.True(Feed(eye, ref t, 1.5f, _ => 1.45f));
        Assert.Equal(1f, eye.Progress(t));
    }
}
