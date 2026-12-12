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

    static readonly Vector3 Ahead = Vector3.Normalize(new Vector3(0.6f, 0f, 0.8f));
    static readonly Vector3 Aside = new(Ahead.Z, 0f, -Ahead.X);

    /// <summary>A hand this many real metres ahead of, aside from and under the head, in a world the rig draws
    /// <paramref name="rigScale"/> units a metre.</summary>
    static Vector3 Hand(float ahead, float aside, float down, float rigScale) =>
        Head + (Ahead * ahead + Aside * aside - Vector3.UnitY * down) * rigScale;

    static bool HandsIn(float ahead, float aside, float down, float rigScale) =>
        EyeCalibration.HandsIn(
            Head,
            true,
            Hand(ahead, -aside, down, rigScale),
            true,
            Hand(ahead, aside, down, rigScale),
            rigScale
        );

    static EyeCalibration Learned()
    {
        var cal = new EyeCalibration(Eyes);
        cal.Sample(Eyes, false, 0.011f);
        return cal;
    }

    // The default world scale until the scout is measured (0.97), the measured ones (1.06-1.10), and two past what the
    // setting allows either way.
    [Theory]
    [InlineData(0.5f)]
    [InlineData(0.97f)]
    [InlineData(1.06f)]
    [InlineData(1.10f)]
    [InlineData(2f)]
    public void TheSameRealPose_IsJudgedTheSameAtEveryWorldScale(float worldScale)
    {
        float rigScale = 1f / worldScale;
        // Hands hanging, the self-test's idle hands in front of the face, and those hands raised overhead: in.
        Assert.True(HandsIn(0.03f, 0.28f, 0.85f, rigScale));
        Assert.True(HandsIn(0.35f, 0.18f, 0.25f, rigScale));
        Assert.True(HandsIn(0.1f, 0.1f, -0.9f, rigScale));
        // The self-test's rest pose, 0.472 m out: it read 0.486 world units at 0.97 (out) and 0.445 at 1.06 (in),
        // so the model re-learned or not by the world scale (#265, #318).
        TestUtil.Near(
            0.472f,
            EyeCalibration.LevelReach(Head, Hand(0.4f, 0.25f, 0.35f, rigScale), rigScale),
            1e-3f
        );
        Assert.False(HandsIn(0.4f, 0.25f, 0.35f, rigScale));
        // #97: a hand reaching 0.65 m pulls the body 0.04 m after it, an arm-biased model.
        Assert.False(HandsIn(0.65f, 0f, 0.2f, rigScale));
    }

    [Fact]
    public void OneReachingHand_IsEnough()
    {
        var out65 = Hand(0.65f, 0f, 0.2f, 1f);
        Assert.False(EyeCalibration.HandsIn(Head, true, Head, true, out65, 1f));
        Assert.False(EyeCalibration.HandsIn(Head, true, out65, true, Head, 1f));
    }

    [Fact]
    public void AnUntrackedHand_DoesNotCount()
    {
        var far = Head + new Vector3(1f, 0f, 0f);
        Assert.True(EyeCalibration.HandsIn(Head, false, far, false, far, 1f));
        Assert.False(EyeCalibration.HandsIn(Head, true, far, false, far, 1f));
    }

    [Fact]
    public void HandsHeldOutFromTheStart_StillGiveAFirstSample()
    {
        // #346: waiting for the hands kept the lean, the stance and the pivot off for the whole session.
        var cal = new EyeCalibration(new Vector2(0.1f, 0.6f));
        Assert.True(cal.MaySample(0f, handsIn: false));
        Assert.True(cal.Sample(Eyes, false, 0.011f, handsIn: false));
        Assert.True(cal.Converged);
        // Only until then: a reach later on leaves the model alone.
        Assert.False(cal.MaySample(0f, handsIn: false));
        Assert.True(cal.MaySample(0f, handsIn: true));
        // A new character starts over.
        cal.Reset();
        Assert.True(cal.MaySample(0f, handsIn: false));
    }

    [Fact]
    public void AModelLearnedWithTheHandsOut_GlidesOverOnceTheyComeIn()
    {
        // The arms' pull it carries (0.04 m at 0.65 m, #97) is a debt the lean bends for, past the bend gate: left
        // Converged, the model would shut out every later sample for good.
        var cal = new EyeCalibration(new Vector2(0.1f, 0.8f));
        cal.Sample(Eyes - new Vector2(0.04f, 0f), false, 0.011f, handsIn: false);
        // Still out: the model stands, and the lean with it.
        cal.Relearn(0f, handsIn: false);
        Assert.True(cal.Converged);
        Assert.True(cal.HandsOut);
        Assert.False(cal.MaySample(3f, handsIn: true));
        // In, but leaning over something: the player's own bend, which the learning must not take away.
        cal.Relearn(20f, handsIn: true);
        Assert.True(cal.Converged);
        // In: the lean closes (not Converged), and once the bend is gone the samples glide, never a jump or a blink.
        // The pull's own bend (0.04 m over 0.57 m) does not hold it up.
        cal.Relearn(4f, handsIn: true);
        Assert.False(cal.Converged);
        Assert.True(cal.Have);
        Assert.False(cal.MaySample(3f, handsIn: true));
        int frames = 0;
        while (!cal.Converged)
        {
            float before = cal.Offset.X;
            cal.Relearn(0f, handsIn: true);
            Assert.True(cal.MaySample(0f, handsIn: true));
            cal.Sample(Eyes, false, 1f / 90f, handsIn: true);
            Assert.InRange(cal.Offset.X - before, 0f, 0.0005f);
            Assert.True(++frames < 180, "the lean stayed off for 2 s");
        }
        Assert.True(Vector2.Distance(Eyes, cal.Offset) < 0.01f);
        Assert.False(cal.HandsOut);
        // Once: the model now is the hands-in one.
        cal.Relearn(0f, handsIn: true);
        Assert.True(cal.Converged);
    }

    [Fact]
    public void HandsOutAgainBeforeTheNewSample_StillGiveOne()
    {
        var cal = new EyeCalibration(Eyes);
        cal.Sample(Eyes, false, 0.011f, handsIn: false);
        cal.Relearn(0f, handsIn: true);
        Assert.True(cal.MaySample(0f, handsIn: false));
        cal.Sample(Eyes, false, 0.011f, handsIn: false);
        Assert.True(cal.Converged);
        cal.Relearn(0f, handsIn: true);
        Assert.False(cal.Converged);
    }

    [Theory]
    [InlineData(0.49f, true)]
    [InlineData(0.5f, false)]
    [InlineData(3f, false)]
    public void ABentSpine_NeverSamples(float bend, bool may)
    {
        Assert.Equal(may, Learned().MaySample(bend, handsIn: true));
        // Nor for the first sample: a bend puts the eyes on the headset.
        Assert.Equal(may, new EyeCalibration(Eyes).MaySample(bend, handsIn: false));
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
