namespace PeakXR.Core.Tests;

public class EmoteGesturesTests
{
    const float Dt = 1f / 90f;

    // Lateral hand position over time: a sine of the given amplitude (m) and frequency (Hz).
    static bool Wave(WaveGesture g, float amplitude, float hz, float seconds, bool raised = true)
    {
        for (float t = 0f; t < seconds; t += Dt)
            if (g.Update(raised, amplitude * MathF.Sin(2f * MathF.PI * hz * t), Dt))
                return true;
        return false;
    }

    [Fact]
    public void Wave_RaisedOpenHandSwingingSideToSide_Fires()
    {
        Assert.True(Wave(new WaveGesture(), 0.1f, 1.5f, 2f));
    }

    [Fact]
    public void Wave_HandDown_NeverFires()
    {
        Assert.False(Wave(new WaveGesture(), 0.1f, 1.5f, 3f, raised: false));
    }

    [Fact]
    public void Wave_SmallTremor_NeverFires()
    {
        Assert.False(Wave(new WaveGesture(), 0.02f, 3f, 3f));
    }

    [Fact]
    public void Wave_SlowDrift_NeverFires()
    {
        // One swing every 2 s: three swings never fit in the window.
        Assert.False(Wave(new WaveGesture(), 0.15f, 0.25f, 6f));
    }

    [Fact]
    public void Wave_OneSwingOnly_DoesNotFire()
    {
        var g = new WaveGesture();
        for (float t = 0f; t < 1f; t += Dt)
            Assert.False(g.Update(true, t * 0.3f, Dt));
    }

    [Fact]
    public void Wave_LoweringTheHand_StartsOver()
    {
        var g = new WaveGesture();
        // Two swings, then the hand drops: the count is lost.
        Assert.False(Wave(g, 0.1f, 1.5f, 0.55f));
        g.Update(false, 0f, Dt);
        Assert.False(Wave(g, 0.1f, 1.5f, 0.55f));
    }

    static float Sine(float amplitude, float hz, float t) =>
        amplitude * MathF.Sin(2f * MathF.PI * hz * t);

    // Fires over [from, to) of a stream of (raised, sideways position) samples.
    static int Fires(
        WaveGesture g,
        float from,
        float to,
        Func<float, (bool Raised, float Lateral)> at
    )
    {
        int fires = 0;
        for (float t = from; t < to; t += Dt)
        {
            var (raised, lateral) = at(t);
            if (g.Update(raised, lateral, Dt))
                fires++;
        }
        return fires;
    }

    [Fact]
    public void Wave_KeptUpForTenSeconds_FiresOnce()
    {
        // One fire is one emote, or inside the emote cooldown one refusal buzz: a wave the cooldown refused stays refused (#440).
        Assert.Equal(1, Fires(new WaveGesture(), 0f, 10f, t => (true, Sine(0.12f, 1.5f, t))));
    }

    [Fact]
    public void Wave_HandReadingDownForHalfASecond_IsStillTheSameWave()
    {
        // A hop: the hand reads down for 0.5 s of every 2 s.
        Assert.Equal(
            1,
            Fires(new WaveGesture(), 0f, 10f, t => (t % 2f > 0.5f, Sine(0.12f, 1.5f, t)))
        );
    }

    [Fact]
    public void Wave_HandReadingDownForTwoFrames_IsStillTheSameWave()
    {
        Assert.Equal(
            1,
            Fires(new WaveGesture(), 0f, 10f, t => (MathF.Abs(t - 3f) > Dt, Sine(0.12f, 1.5f, t)))
        );
    }

    [Fact]
    public void Wave_AfterAWindowWithoutASwing_FiresAgain()
    {
        Assert.Equal(
            2,
            Fires(
                new WaveGesture(),
                0f,
                6.5f,
                t =>
                    (
                        true,
                        t < 2f ? Sine(0.1f, 1.5f, t)
                        : t < 4.5f ? 0f
                        : Sine(0.1f, 1.5f, t - 4.5f)
                    )
            )
        );
    }

    [Fact]
    public void Wave_ResumedInsideTheWindow_IsTheSameWave()
    {
        // The hand lowered for 0.8 s, then waving again: shorter than the window, so the same wave.
        Assert.Equal(
            1,
            Fires(
                new WaveGesture(),
                0f,
                4.8f,
                t =>
                    t < 2f ? (true, Sine(0.1f, 1.5f, t))
                    : t < 2.8f ? (false, 0f)
                    : (true, Sine(0.1f, 1.5f, t - 2.8f))
            )
        );
    }

    [Fact]
    public void Wave_Ongoing_FromTheFireUntilAWindowWithoutASwing()
    {
        var g = new WaveGesture();
        Assert.False(g.Ongoing);
        Fires(g, 0f, 1f, t => (true, Sine(0.1f, 1.5f, t)));
        Assert.True(g.Ongoing);
        Fires(g, 1f, 2f, _ => (false, 0f));
        Assert.True(g.Ongoing);
        Fires(g, 2f, 3f, _ => (false, 0f));
        Assert.False(g.Ongoing);
    }

    [Fact]
    public void Wave_SecondHandJoining_FiresWhileTheFirstIsOngoing()
    {
        var first = new WaveGesture();
        var second = new WaveGesture();
        int fires = 0;
        bool goingAtFire = false;
        for (float t = 0f; t < 4f; t += Dt)
        {
            bool going = first.Ongoing;
            first.Update(true, Sine(0.12f, 1.5f, t), Dt);
            if (second.Update(true, Sine(0.12f, 1.5f, MathF.Max(0f, t - 0.4f)), Dt))
            {
                fires++;
                goingAtFire = going;
            }
        }
        Assert.Equal(1, fires);
        Assert.True(goingAtFire);
    }

    // The head's level right after a yaw of the given degrees.
    static Vector3 Right(float yawDeg)
    {
        float y = yawDeg * MathF.PI / 180f;
        return new Vector3(MathF.Cos(y), 0f, -MathF.Sin(y));
    }

    // Fires of a raised hand's position and the sideways axis, both in tracking space.
    static int Fires(float seconds, Func<float, (Vector3 Hand, Vector3 Side)> at)
    {
        var g = new WaveGesture();
        int fires = 0;
        for (float t = 0f; t < seconds; t += Dt)
        {
            var (hand, side) = at(t);
            if (g.Update(true, hand, side, Dt))
                fires++;
        }
        return fires;
    }

    static readonly Vector3 StillHand = new(3f, 1.5f, -4f);

    [Theory]
    [InlineData(15f, 1f)] // #440 arm B
    [InlineData(45f, 2f)]
    public void Wave_StillHandUnderATurningHead_NeverFires(float yaw, float hz)
    {
        Assert.Equal(0, Fires(6f, t => (StillHand, Right(Sine(yaw, hz, t)))));
    }

    [Fact]
    public void Wave_SwungWhileTheHeadTurns_FiresOnce()
    {
        Assert.Equal(
            1,
            Fires(
                10f,
                t =>
                    (StillHand + new Vector3(Sine(0.12f, 1.5f, t), 0f, 0f), Right(Sine(15f, 1f, t)))
            )
        );
    }

    [Fact]
    public void Wave_HandCarriedAcrossTheRoom_NeverFires()
    {
        Assert.Equal(0, Fires(4f, t => (StillHand + new Vector3(t, 0f, 0f), Right(0f))));
    }

    [Fact]
    public void Dwell_PoseHeldForTheDwell_FiresOnce()
    {
        var g = new DwellGesture();
        int fired = 0;
        for (float t = 0f; t < 2f; t += Dt)
            if (g.Update(true, Dt))
                fired++;
        Assert.Equal(1, fired);
    }

    [Fact]
    public void Dwell_ShorterThanDwell_DoesNotFire()
    {
        var g = new DwellGesture();
        for (float t = 0f; t < g.Dwell * 0.8f; t += Dt)
            Assert.False(g.Update(true, Dt));
        Assert.False(g.Update(false, Dt));
    }

    [Fact]
    public void Dwell_RearmsAfterThePoseBreaks()
    {
        var g = new DwellGesture();
        bool first = false;
        for (float t = 0f; t < 1f; t += Dt)
            first |= g.Update(true, Dt);
        g.Update(false, Dt);
        bool second = false;
        for (float t = 0f; t < 1f; t += Dt)
            second |= g.Update(true, Dt);
        Assert.True(first && second);
    }

    [Fact]
    public void Raised_AboveTheLineUnderTheHead()
    {
        Assert.True(EmoteGestures.Raised(handY: 1.6f, headY: 1.7f, margin: -0.15f));
        Assert.False(EmoteGestures.Raised(handY: 1.4f, headY: 1.7f, margin: -0.15f));
    }

    [Theory]
    [InlineData(true, false, false, false, false, DenyReason.NotNow)]
    [InlineData(false, true, false, false, false, DenyReason.NotNow)]
    [InlineData(false, false, true, false, false, DenyReason.NotWhileClimbing)]
    [InlineData(false, false, false, true, false, DenyReason.NotNow)]
    [InlineData(false, false, false, false, true, DenyReason.NotNow)]
    [InlineData(false, false, false, false, false, DenyReason.None)]
    public void WheelRefusal_FollowsTheGameGate(
        bool dead,
        bool won,
        bool climbing,
        bool otherWheel,
        bool window,
        DenyReason expected
    )
    {
        Assert.Equal(expected, EmoteGestures.WheelRefusal(dead, won, climbing, otherWheel, window));
    }

    // Fist on the controller (grip closed, finger resting on the trigger), thumb lifted off every button.
    static readonly FingerCurls Fist = new(0f, FingerCurlMapper.TriggerTouchCurl, 1f, 1f, 1f);

    [Fact]
    public void ThumbsUp_FistWithTheThumbLiftedAndUp()
    {
        Assert.True(EmoteGestures.ThumbsUp(Fist, thumbUp: 0.9f));
    }

    [Fact]
    public void ThumbLifted_AsTheFistStartsClosing()
    {
        // Issue #82: at the grip's press the other fingers are only just closing; the thumb already says thumbs-up.
        var closing = new FingerCurls(0f, 0f, 0.6f, 0.6f, 0.5f);
        Assert.False(EmoteGestures.ThumbsUp(closing, 0.9f));
        Assert.True(EmoteGestures.ThumbLifted(closing, 0.9f));
        closing.Thumb = FingerCurlMapper.ThumbTouchCurl;
        Assert.False(EmoteGestures.ThumbLifted(closing, 0.9f));
        Assert.False(EmoteGestures.ThumbLifted(Fist, 0.2f));
    }

    [Fact]
    public void ThumbsUp_ThumbOnAButton_IsNot()
    {
        var c = Fist;
        c.Thumb = FingerCurlMapper.ThumbTouchCurl;
        Assert.False(EmoteGestures.ThumbsUp(c, thumbUp: 0.9f));
    }

    [Fact]
    public void ThumbsUp_OpenHand_IsNot()
    {
        Assert.False(EmoteGestures.ThumbsUp(new FingerCurls(0f, 0f, 0.1f, 0.1f, 0.1f), 0.9f));
    }

    [Fact]
    public void ThumbsUp_PointingIndex_IsNot()
    {
        var c = Fist;
        c.Index = 0f;
        Assert.False(EmoteGestures.ThumbsUp(c, thumbUp: 0.9f));
    }

    [Fact]
    public void ThumbsUp_ThumbSidewaysOrDown_IsNot()
    {
        Assert.False(EmoteGestures.ThumbsUp(Fist, thumbUp: 0.3f));
        Assert.False(EmoteGestures.ThumbsUp(Fist, thumbUp: -0.9f));
    }

    // A deliberate thumbs-up: held out 0.4 m in front, 0.2 m under the eyes, still, thumb sensed and lifted.
    static bool Thumb(
        bool pose = true,
        bool sensed = true,
        bool holding = false,
        bool busy = false,
        float forward = 0.4f,
        float below = 0.2f,
        float speed = 0.05f,
        float stretch = 0.6f
    ) => EmoteGestures.ThumbIntent(pose, sensed, holding, busy, forward, below, speed, stretch);

    // Frames of one intent fed to the dwell; how many emotes fire.
    static int Fires(DwellGesture g, bool intent, float seconds)
    {
        int fired = 0;
        for (float t = 0f; t < seconds; t += Dt)
            if (g.Update(intent, Dt))
                fired++;
        return fired;
    }

    [Fact]
    public void ThumbIntent_DeliberateHeldPose_FiresOnce()
    {
        var g = new DwellGesture { Dwell = EmoteGestures.ThumbDwell };
        Assert.Equal(1, Fires(g, Thumb(), 2f));
    }

    [Fact]
    public void ThumbIntent_OrdinaryGrips_NeverFire()
    {
        // vr audit: a closed grip with the thumb off the buttons fired the thumbs-up for every peer to see.
        Assert.False(Thumb(forward: 0.05f, below: 0.6f)); // fist at the side, swinging while walking
        Assert.False(Thumb(below: 0.7f)); // held low, at the hip
        Assert.False(Thumb(holding: true)); // gripping a held item
        Assert.False(Thumb(busy: true)); // climbing, on a rope or vine, carrying, mid-grab
        Assert.False(Thumb(speed: 0.8f)); // reaching or swinging
        Assert.False(Thumb(sensed: false)); // no thumb touch sensor: a lifted thumb cannot be told apart
        Assert.False(Thumb(pose: false));
        var g = new DwellGesture { Dwell = EmoteGestures.ThumbDwell };
        Assert.Equal(0, Fires(g, Thumb(forward: 0.05f, below: 0.6f), 5f));
    }

    [Fact]
    public void ThumbIntent_APlainReachIsNoThumbsUp()
    {
        // #146: a neutral forward reach has the thumb side up, so a still fist at full stretch met every other rule.
        Assert.False(Thumb(stretch: 0.95f));
        Assert.False(Thumb(stretch: 0.91f));
        Assert.True(Thumb(stretch: 0.9f));
    }

    [Theory]
    [InlineData(0.3f, true)]
    [InlineData(0.4f, true)]
    [InlineData(0.45f, true)]
    [InlineData(0.6f, false)]
    public void ThumbIntent_NaturalHoldsCountOnTheNominalArm(float ahead, bool counts)
    {
        // A fist from the eye, a little to its own side and 0.2 m down, for a player who has not stretched yet.
        var head = new System.Numerics.Vector3(0f, 1.6f, 0f);
        var neck = HeadNeck.Point(
            head,
            System.Numerics.Quaternion.Identity,
            BodySlotLayout.NeckFromHead,
            1f
        );
        var shoulder = ReachOut.Shoulder(neck, 0f, false);
        var hand = head + new System.Numerics.Vector3(0.1f, -0.2f, ahead);
        float stretch = ReachOut.Stretch(shoulder, hand, ReachOut.NominalArm);
        Assert.Equal(counts, EmoteGestures.ThumbOutFront(ahead, 0.2f, stretch));
    }

    [Theory]
    [InlineData(0.6f, EmoteGestures.ThumbDwell)]
    [InlineData(0.75f, EmoteGestures.ThumbDwell)]
    [InlineData(0.76f, EmoteGestures.ThumbFarDwell)]
    [InlineData(0.9f, EmoteGestures.ThumbFarDwell)]
    public void ThumbDwell_IsLongerPastABentArm(float stretch, float dwell) =>
        Assert.Equal(dwell, EmoteGestures.ThumbDwellAt(stretch));

    [Fact]
    public void ThumbDwell_AStalledMidStretchFistWaitsLonger()
    {
        var g = new DwellGesture { Dwell = EmoteGestures.ThumbDwellAt(0.85f) };
        Assert.Equal(0, Fires(g, Thumb(stretch: 0.85f), 0.8f));
        Assert.Equal(1, Fires(g, Thumb(stretch: 0.85f), 0.4f));
    }

    [Fact]
    public void ThumbDwell_FiresBeforeTheFistsInteractComesDue()
    {
        // #82: a posed fist holds the head-aimed interact back at most GestureMaxWait from the grip.
        Assert.True(EmoteGestures.ThumbFarDwell < GripIntent.GestureMaxWait);
    }

    [Fact]
    public void ThumbIntent_AThumbThatNeverMovedIsNoThumbsUp()
    {
        // #146: reaching out and pausing with a closed fist, the thumb long off the stick. The fist closed in place,
        // open when it got there, and this far out it is a thumbs-up's own stretch: only the thumb tells them apart.
        var g = new DwellGesture { Dwell = EmoteGestures.ThumbDwell };
        bool lifted = EmoteGestures.ThumbJustLifted(EmoteGestures.ThumbLiftWindow + 0.1f);
        Assert.Equal(0, Fires(g, Thumb(sensed: lifted, stretch: 0.5f), 5f));
    }

    [Fact]
    public void ThumbIntent_ALiftedThumbFitsARaiseAndTheDwell()
    {
        // Lifted, the fist raised for a second, then held for the longer of the two dwells.
        const float Raise = 1f;
        var g = new DwellGesture { Dwell = EmoteGestures.ThumbFarDwell };
        bool lifted = EmoteGestures.ThumbJustLifted(Raise + EmoteGestures.ThumbFarDwell);
        Assert.Equal(1, Fires(g, Thumb(sensed: lifted, stretch: 0.85f), 1.2f));
        Assert.True(EmoteGestures.ThumbJustLifted(0f));
    }

    [Fact]
    public void ThumbIntent_BrokenByMovement_StartsOver()
    {
        var g = new DwellGesture { Dwell = EmoteGestures.ThumbDwell };
        Assert.Equal(0, Fires(g, Thumb(), EmoteGestures.ThumbDwell * 0.8f));
        Assert.Equal(0, Fires(g, Thumb(speed: 0.8f), 0.05f));
        Assert.Equal(0, Fires(g, Thumb(), EmoteGestures.ThumbDwell * 0.8f));
    }

    [Fact]
    public void Busy_AnyBodyActivityBlocksGestures()
    {
        Assert.False(EmoteGestures.Busy(false, false, false));
        Assert.True(EmoteGestures.Busy(climbingAnything: true, false, false));
        Assert.True(EmoteGestures.Busy(false, carrying: true, false));
        Assert.True(EmoteGestures.Busy(false, false, midGrab: true));
        // Issue #84: shaking the hands free of a web or fly trap is no wave.
        Assert.True(EmoteGestures.Busy(false, false, false, struggling: true));
    }

    [Fact]
    public void HandBusy_AnyCueOnTheHandBlocksIt()
    {
        // Issue #84: reaching up for a rope, vine, handle or ledge with open hands is no wave or thumbs-up.
        Assert.False(EmoteGestures.HandBusy(false, false, false, false));
        Assert.True(EmoteGestures.HandBusy(midGrab: true, false, false, false));
        Assert.True(EmoteGestures.HandBusy(false, atRock: true, false, false));
        Assert.True(EmoteGestures.HandBusy(false, false, climbRing: true, false));
        Assert.True(EmoteGestures.HandBusy(false, false, false, grabGlow: true));
    }

    [Fact]
    public void ThumbLongOff_OnlyPastTheWindowOnAControllerThatSensedTheThumb()
    {
        const float W = EmoteGestures.ThumbLiftWindow;
        // Issue #146: a controller with no thumb sensor never reported a touch, so it cannot be asked for a lift.
        Assert.False(EmoteGestures.ThumbLongOff(float.PositiveInfinity));
        Assert.True(EmoteGestures.ThumbLongOff(W + 0.1f));
        Assert.False(EmoteGestures.ThumbLongOff(W));
        Assert.False(EmoteGestures.ThumbLongOff(1f));
    }

    [Fact]
    public void ThumbCoach_PoseHeldPastItsDwellWithTheThumbLongOff()
    {
        const float d = EmoteGestures.ThumbFarDwell;
        // Never touched: no thumb sensor.
        Assert.False(EmoteGestures.ThumbCoach(float.PositiveInfinity, d, d, false));
        // Begun 0.5 s after a touch and held 3 s: its thumbs-up fired on this lift.
        Assert.False(EmoteGestures.ThumbCoach(3.5f, 3f, d, true));
        // Begun 2.7 s after a touch, held its dwell.
        Assert.True(EmoteGestures.ThumbCoach(2.7f + d, d, d, false));
        // Begun 2.3 s after a touch: the lift window lapsed mid-dwell and nothing fired.
        Assert.True(EmoteGestures.ThumbCoach(2.3f + d, d, d, false));
        // The thumb is not long off.
        Assert.False(EmoteGestures.ThumbCoach(1f, d, d, false));
    }

    [Fact]
    public void ThumbCoach_ShowsForTwoSecondsFromTheDwell()
    {
        const float d = EmoteGestures.ThumbFarDwell;
        static bool At(float held) => EmoteGestures.ThumbCoach(3f + held, held, d, false);
        Assert.False(At(d - 0.01f));
        Assert.True(At(d + EmoteGestures.ThumbCoachFor - 0.01f));
        Assert.False(At(d + EmoteGestures.ThumbCoachFor));
    }
}
