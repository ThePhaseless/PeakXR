namespace PeakXR.Core.Tests;

public class EyeCalibrationTests
{
    static readonly Vector2 Eyes = new(0.08f, 0.82f);

    [Fact]
    public void FirstSample_IsTakenAtOnce()
    {
        // The first sample waits for a still stand, long after the view was placed: it still replaces the guess.
        var cal = new EyeCalibration(new Vector2(0.1f, 0.6f));
        Assert.True(cal.Sample(Eyes, leaning: false, dt: 0.011f));
        Assert.Equal(Eyes, cal.Offset);
        Assert.True(cal.Converged);
    }

    [Fact]
    public void OnlyAFirstSampleThatWouldVisiblyMoveTheView_NeedsABlink()
    {
        var cal = new EyeCalibration(new Vector2(0.1f, 0.6f));
        Assert.True(cal.FirstSampleNeedsBlink(Eyes));
        Assert.False(cal.FirstSampleNeedsBlink(new Vector2(0.1f, 0.61f)));
        cal.Sample(Eyes, false, 0.011f);
        // Later samples glide: never a blink.
        Assert.False(cal.FirstSampleNeedsBlink(new Vector2(0.1f, 0.6f)));
    }

    [Fact]
    public void AFirstSampleThatOnlyMovesForward_NeedsNoBlink()
    {
        // The forward part moves only the debt, never the view: only the height can be seen to change.
        var cal = new EyeCalibration(new Vector2(0.1f, 0.6f));
        Assert.False(cal.FirstSampleNeedsBlink(new Vector2(0.35f, 0.61f)));
        Assert.True(cal.FirstSampleNeedsBlink(new Vector2(0.1f, 0.63f)));
    }

    static readonly Vector3 Head = new(2f, 1.7f, -3f);

    [Fact]
    public void AStillStand_SamplesWithHandsAtTheSides()
    {
        Assert.True(
            EyeCalibration.StandsStill(
                0f,
                Head,
                true,
                Head + new Vector3(-0.3f, -0.4f, 0.1f),
                true,
                Head + new Vector3(0.3f, -0.4f, 0.1f)
            )
        );
        // Height never counts: a hand raised straight overhead stays in.
        Assert.True(
            EyeCalibration.StandsStill(
                0.4f,
                Head,
                true,
                Head + new Vector3(0.1f, 0.9f, 0f),
                true,
                Head
            )
        );
    }

    [Fact]
    public void IdleHandsInFrontOfTheHead_AreIn()
    {
        // The self-test's idle hands (0.35 m ahead, 0.18 m aside, 0.25 m down from the head), with the head 0.26 m
        // ahead of the mass centre: 0.39 m level from the head, 0.63 m from the mass centre.
        var forward = Vector3.Normalize(new Vector3(0.6f, 0f, 0.8f));
        var side = new Vector3(forward.Z, 0f, -forward.X);
        var down = new Vector3(0f, -0.25f, 0f);
        var left = Head + forward * 0.35f - side * 0.18f + down;
        var right = Head + forward * 0.35f + side * 0.18f + down;
        Assert.True(EyeCalibration.StandsStill(0f, Head, true, left, true, right));
        Assert.InRange(EyeCalibration.LevelReach(Head, right), 0.39f, 0.40f);
        // Measured from the mass centre the same pose would block every sample.
        Assert.False(EyeCalibration.HandsIn(Head - forward * 0.26f, true, left, true, right));
    }

    [Theory]
    [InlineData(0.5f, 0f)]
    [InlineData(3f, 0f)]
    [InlineData(0f, 0.46f)]
    [InlineData(0f, 0.65f)]
    public void ABendOrAReachingHand_KeepsTheModelOut(float bend, float reach)
    {
        // #97: a hand reaching 0.65 m pulls the body 0.04 m after it, an arm-biased model.
        var hand = Head + new Vector3(reach * 0.6f, -0.2f, reach * 0.8f);
        Assert.False(EyeCalibration.StandsStill(bend, Head, true, Head, true, hand));
        Assert.False(EyeCalibration.StandsStill(bend, Head, true, hand, true, Head));
    }

    [Fact]
    public void AnUntrackedHand_DoesNotCount()
    {
        var far = Head + new Vector3(1f, 0f, 0f);
        Assert.True(EyeCalibration.StandsStill(0f, Head, false, far, false, far));
        Assert.False(EyeCalibration.StandsStill(0f, Head, true, far, false, far));
    }

    [Fact]
    public void LaterSamples_GlideNeverJump()
    {
        var cal = new EyeCalibration(new Vector2(0.1f, 0.6f));
        cal.Sample(new Vector2(0.08f, 0.62f), false, 0.011f);
        for (int i = 0; i < 90; i++)
            cal.Sample(Eyes, false, 1f / 90f);
        Assert.True(
            Vector2.Distance(Eyes, cal.Offset) > 0.05f,
            "a 0.2 m change landed within a second"
        );
        for (int i = 0; i < 900; i++)
            cal.Sample(Eyes, false, 1f / 90f);
        Assert.True(Vector2.Distance(Eyes, cal.Offset) < 0.01f);
    }

    [Fact]
    public void ASmallHeldLean_NeverMovesTheOffset()
    {
        // The lean puts the avatar's eyes on the headset; sampling them would walk the view after the head.
        var cal = new EyeCalibration(Eyes);
        cal.Sample(Eyes, false, 0.011f);
        var leaned = Eyes + new Vector2(0.02f, -0.005f);
        for (int i = 0; i < 900; i++)
            Assert.False(cal.Sample(leaned, leaning: true, dt: 1f / 90f));
        Assert.Equal(Eyes, cal.Offset);
    }

    [Fact]
    public void Reset_ForgetsTheCalibration()
    {
        var cal = new EyeCalibration(new Vector2(0.1f, 0.8f));
        cal.Sample(Eyes, false, 0.011f);
        cal.Reset();
        Assert.False(cal.Have);
        Assert.False(cal.Converged);
        Assert.Equal(new Vector2(0.1f, 0.8f), cal.Offset);
    }

    [Fact]
    public void AFirstSampleNeedingABlink_WaitsForAFadeFirst()
    {
        // A new character's first still stand: no unprompted blink while a scene load, respawn or loading screen
        // fade may still come.
        Assert.Equal(EyeLanding.Wait, EyeCalibration.Land(viewBlack: false, waited: 0f));
        Assert.Equal(
            EyeLanding.Wait,
            EyeCalibration.Land(false, EyeCalibration.FadeWaitSeconds * 0.9f)
        );
    }

    [Fact]
    public void AFadeAlreadyBlack_TakesTheFirstSample()
    {
        Assert.Equal(EyeLanding.Now, EyeCalibration.Land(viewBlack: true, waited: 0f));
        Assert.Equal(
            EyeLanding.Now,
            EyeCalibration.Land(true, EyeCalibration.FadeWaitSeconds * 2f)
        );
    }

    [Fact]
    public void NoFadeInTheWindow_Blinks() =>
        Assert.Equal(EyeLanding.Blink, EyeCalibration.Land(false, EyeCalibration.FadeWaitSeconds));
}
