namespace PeakXR.Core.Tests;

public class ClimbInputTests
{
    // Wall in front of a player facing +Z: the surface normal points back at the player.
    static readonly Vector3 Normal = new(0, 0, -1);

    [Fact]
    public void OnWall_UpIsY_RightIsX()
    {
        TestUtil.Near(1f, ClimbInput.OnWall(new Vector3(0, 1, 0), Normal).Y);
        TestUtil.Near(0f, ClimbInput.OnWall(new Vector3(0, 1, 0), Normal).X);
        TestUtil.Near(1f, ClimbInput.OnWall(new Vector3(1, 0, 0), Normal).X);
        TestUtil.Near(0f, ClimbInput.OnWall(new Vector3(1, 0, 0), Normal).Y);
    }

    [Fact]
    public void OnWall_MotionIntoTheWall_IsIgnored() =>
        Assert.Equal(Vector2.Zero, ClimbInput.OnWall(new Vector3(0, 0, 3), Normal));

    [Fact]
    public void OnWall_DegenerateNormal_IsZero()
    {
        Assert.Equal(Vector2.Zero, ClimbInput.OnWall(new Vector3(0, 1, 0), Vector3.Zero));
        Assert.Equal(Vector2.Zero, ClimbInput.OnWall(new Vector3(1, 0, 0), Vector3.UnitY));
    }

    [Fact]
    public void WallSpeed_IsTheSampledShareOfClimbSpeed()
    {
        // SampleWall casts from 0.4 m off the wall to 1 m behind the requested point: 0.4/1.4 of each step lands.
        TestUtil.Near(4f * 1.5f * 0.4f / 1.4f, ClimbInput.WallSpeed(4f, 1.5f));
    }

    [Fact]
    public void DownSpeed_IsThreeTimesTheBareWallSpeed() =>
        // CharacterClimbing.cs:320: normalized * -3, with neither staminaMod nor the surface multiplier.
        TestUtil.Near(3f * 4f * 1.5f * 0.4f / 1.4f, ClimbInput.DownSpeed(4f, 1.5f));

    [Theory]
    [InlineData(30f)]
    [InlineData(72f)]
    [InlineData(120f)]
    [InlineData(144f)]
    public void LinePull_AWeakPullMovesAtAnyFrameRate_AndStillHandsStop(float fps)
    {
        float pull = 0f,
            stick = 0f;
        for (int i = 0; i < fps * 0.5f; i++)
            stick = ClimbInput.LinePull(ref pull, 0.12f, 1f / fps);
        Assert.InRange(stick, 0.11f, 0.12f);
        for (int i = 0; i < fps * 0.5f; i++)
            stick = ClimbInput.LinePull(ref pull, 0f, 1f / fps);
        Assert.Equal(0f, stick);
    }

    /// <summary>#357: both hands resting on the line with 3 mm of 8 Hz shake ask for nothing, at the prefab's speeds
    /// (rope 4, vine 3.5 m/s at full stick) and the highest <c>Interaction.ClimbArmGain</c>.</summary>
    [Theory]
    [InlineData(30f, 4f, 3f)]
    [InlineData(72f, 4f, 3f)]
    [InlineData(144f, 4f, 3f)]
    [InlineData(30f, 3.5f, 1f)]
    [InlineData(72f, 3.5f, 1f)]
    [InlineData(144f, 3.5f, 1f)]
    public void LinePull_AShakingHandOnTheLineAsksForNothing(float fps, float speed, float down)
    {
        const float gain = 2f;
        float dt = 1f / fps,
            pull = 0f;
        var arms = new ArmLocomotion();
        for (int i = 0; i < fps * 5f; i++)
        {
            var at = new Vector3(0f, 0.003f * MathF.Sin(2f * MathF.PI * 8f * i * dt), 0f);
            var body = arms.Update(true, at, true, at, dt) * gain / dt;
            float target = RopeClimb.StickAlong(body, Vector3.UnitY, speed, down, 0.1f);
            Assert.Equal(0f, ClimbInput.LinePull(ref pull, target, dt));
        }
    }
}

public class BlinkHoldTests
{
    [Fact]
    public void Occlusion_KeepsTheGrip_LongLossOpensItOnce()
    {
        var b = new BlinkHold();
        // A Lighthouse controller behind the body, a WMR one behind the back: seconds untracked, still held.
        Assert.False(b.Update(false, false, false, 5f));
        Assert.False(b.Expired);
        Assert.False(b.Update(true, false, false, 0.01f));
        int fired = 0;
        for (int i = 0; i < 200; i++)
            if (b.Update(false, false, false, 0.05f))
                fired++;
        Assert.Equal(1, fired);
        Assert.True(b.Expired);
        b.Update(true, false, false, 0.01f);
        Assert.False(b.Expired);
    }

    [Fact]
    public void FourSecondsBehindTheBack_StillHeld()
    {
        var b = new BlinkHold();
        for (int i = 0; i < 40; i++)
            Assert.False(b.Update(false, false, false, 0.1f));
        Assert.False(b.Expired);
    }

    [Fact]
    public void ARadioHiccup_KeepsTheGrip()
    {
        var b = new BlinkHold();
        // The runtime drops the device for a second (a radio hiccup, a profile reload) and brings it back.
        for (int i = 0; i < 10; i++)
            Assert.False(b.Update(false, true, false, 0.1f));
        Assert.False(b.Expired);
        Assert.False(b.Update(true, false, false, 0.01f));
        Assert.False(b.Expired);
    }

    [Fact]
    public void ADisconnectedController_OpensAfterTheGrace_UntilTrackedAgain()
    {
        var b = new BlinkHold();
        int fired = 0;
        for (float t = 0f; t < BlinkHold.DisconnectSeconds + 0.2f; t += 0.05f)
            if (b.Update(false, true, false, 0.05f))
                fired++;
        Assert.Equal(1, fired);
        Assert.True(b.Expired);
        // Back as a device but not tracked yet: still open, never fired twice.
        Assert.False(b.Update(false, false, false, 0.01f));
        Assert.True(b.Expired);
        b.Update(true, false, false, 0.01f);
        Assert.False(b.Expired);
    }

    [Fact]
    public void ADisconnectThatFlaps_NeedsTheGraceInOneGo()
    {
        var b = new BlinkHold();
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 15; j++)
                b.Update(false, true, false, 0.1f);
            b.Update(false, false, false, 0.1f);
        }
        // 4.5 s of drops in 1.5 s bursts: no single drop is long enough, and 4.8 s untracked is under MaxSeconds.
        Assert.False(b.Expired);
    }

    [Fact]
    public void WhileTheRuntimeHasFocus_NothingOpens_ThenTheClockResumes()
    {
        var b = new BlinkHold();
        // The SteamVR dashboard is open: controllers may read untracked or vanish, and multiplayer does not pause.
        for (int i = 0; i < 300; i++)
            Assert.False(b.Update(false, i % 2 == 0, true, 0.1f));
        Assert.False(b.Expired);
        // Focus back, the controller really gone: it opens after the grace, counted from the dashboard closing.
        Assert.False(b.Update(false, true, false, BlinkHold.DisconnectSeconds * 0.5f));
        Assert.True(b.Update(false, true, false, BlinkHold.DisconnectSeconds * 0.6f));
    }
}
