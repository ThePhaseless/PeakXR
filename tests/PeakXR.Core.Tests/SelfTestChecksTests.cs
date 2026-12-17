namespace PeakXR.Core.Tests;

public class SelfTestChecksTests
{
    static readonly Vector3 Head = new(0f, 1.6f, 0f);
    static readonly Vector3 Forward = new(0f, 0f, 1f);

    [Theory]
    // #183, what the arms swinging round first did before the torso model (u5 calibration, 2026-11-28): never again.
    [InlineData(90f, 0.074f, false)]
    [InlineData(70f, 0.067f, false)]
    [InlineData(180f, 0.098f, false)]
    // b35's rejected body hold, whose view swung with the arms: I5 was red on the same turns.
    [InlineData(180f, 0.101f, false)]
    [InlineData(180f, 0.105f, false)]
    // The most any of the 58 saved runs since then read, on either graphics card.
    [InlineData(24f, 0.023f, true)]
    [InlineData(-24f, 0.022f, true)]
    [InlineData(90f, 0.036f, true)]
    [InlineData(70f, 0.050f, true)]
    [InlineData(180f, 0.084f, true)]
    [InlineData(-180f, 0.084f, true)]
    public void ArmDragMost_PartsTheOldDragFromTodays(float turn, float drag, bool passes) =>
        Assert.Equal(passes, drag <= SelfTestChecks.ArmDragMost(turn));

    [Theory]
    // #268: the torso swings 0.02-0.04 m with the arms as vr.45c's scripted hands drop; 0.2 s on reads nothing.
    [InlineData(0.042f, 10f, 0.2f, 0f)]
    [InlineData(0.042f, 10f, 0.49f, 0f)]
    [InlineData(0.042f, 10f, 0.5f, 0.042f)]
    // The turn grace, kept.
    [InlineData(0.042f, 0.05f, 10f, 0f)]
    [InlineData(0.042f, 0.1f, 10f, 0.042f)]
    // Never turned or moved.
    [InlineData(0.02f, float.PositiveInfinity, float.PositiveInfinity, 0.02f)]
    public void RestOffset_ReadsNothingRightAfterAHandMoved(
        float off,
        float sinceTurn,
        float sinceHands,
        float expected
    ) => Assert.Equal(expected, SelfTestChecks.RestOffset(off, sinceTurn, sinceHands));

    [Theory]
    [InlineData(0.002f, true)]
    [InlineData(0.0005f, false)]
    [InlineData(0f, false)]
    [InlineData(float.NaN, false)]
    public void HandMoved_CountsAMillimetreAFrame(float x, bool expected) =>
        Assert.Equal(expected, SelfTestChecks.HandMoved(new Vector3(x, 0f, 0f)));

    [Theory]
    [InlineData(1f, true)]
    [InlineData(0.1f, true)]
    [InlineData(-1.84f, false)]
    [InlineData(1.9f, false)]
    public void OnLip_ReadsTheTorsoOverTheLipsGround(float over, bool expected) =>
        Assert.Equal(expected, SelfTestChecks.OnLip(over));

    [Theory]
    // #112's title case, MP run 17: the host 0.2 m lower about 1 m away; a little steeper is still a stand.
    [InlineData(0.3f, true)]
    [InlineData(0.2f, true)]
    [InlineData(0.45f, true)]
    // Level ground (the open ground of #119) is not the case; nor a drop the feed reach cannot get down to.
    [InlineData(0.15f, false)]
    [InlineData(0.6f, false)]
    [InlineData(float.NaN, false)]
    public void DownhillSpot_TakesASlopeAFeederCanStillReachDown(float drop, bool expected) =>
        Assert.Equal(expected, SelfTestChecks.DownhillSpot(drop));

    [Theory]
    // After the step-ins down the slope the two stand about 0.7 m apart: most of the staged drop is left.
    [InlineData(0.16f, true)]
    [InlineData(0.1f, true)]
    // A walked round to level ground, or below the host: the case was not played.
    [InlineData(0.05f, false)]
    [InlineData(-0.2f, false)]
    [InlineData(float.NaN, false)]
    public void DownhillAtHold_NeedsTheHostStillLower(float drop, bool expected) =>
        Assert.Equal(expected, SelfTestChecks.DownhillAtHold(drop));

    [Theory]
    // Ignored by the game's warp: lifted until the target is just past its 0.2 m.
    [InlineData(0.16f, 0f, 0.05f)]
    [InlineData(0.1f, -0.1f, 0.05f)]
    [InlineData(0.06f, 0.15f, 0.05f)]
    public void ShortWarpLift_BringsTheTargetPastTheGamesLimit(float level, float up, float near)
    {
        float lift = SelfTestChecks.ShortWarpLift(Vector3.Zero, new Vector3(level, up, 0f), near);
        Assert.True(lift > 0f);
        Assert.Equal(
            SelfTestChecks.WarpIgnoredWithin + 0.05f,
            new Vector3(level, up + lift, 0f).Length(),
            3
        );
    }

    [Theory]
    // Within the caller's tolerance, or only the height off: there already.
    [InlineData(0.04f, 0f, 0.05f)]
    [InlineData(0f, 0.15f, 0.05f)]
    [InlineData(0.16f, 0f, 0.2f)]
    // Far enough for the game to move it.
    [InlineData(0.21f, 0f, 0.05f)]
    [InlineData(0.1f, 0.3f, 0.05f)]
    public void ShortWarpLift_LeavesTheRest(float level, float up, float near) =>
        Assert.Equal(
            0f,
            SelfTestChecks.ShortWarpLift(Vector3.Zero, new Vector3(level, up, 0f), near)
        );

    [Theory]
    // The worn-pack red: the eye 0.84 m from a mouth 0.55 m under it, wanted at 0.68 m: 0.63 m level becomes 0.40 m.
    [InlineData(0.84f, 0.55f, 0.68f, 0.235f)]
    // Already near enough, or nearer: no step back.
    [InlineData(0.68f, 0.45f, 0.68f, 0f)]
    [InlineData(0.57f, 0.4f, 0.68f, 0f)]
    // A mouth further under the eye than the wanted gap: as near as level allows, never past it.
    [InlineData(0.8f, 0.75f, 0.68f, 0.278f)]
    public void LevelStepToGap_BringsTheEyeToTheGap(
        float gap,
        float drop,
        float want,
        float expected
    ) => Assert.Equal(expected, SelfTestChecks.LevelStepToGap(gap, drop, want), 3);

    [Theory]
    // The item itself rested in the zone: the mouth dwell's refusal (#112).
    [InlineData(HandOverRefusal.Dwell, 0.15f, false, FeedRefuseCase.AtMouth)]
    [InlineData(HandOverRefusal.Dwell, 0.2f, true, FeedRefuseCase.AtMouth)]
    // Inside the stay radius on its own, not kept: still in the zone.
    [InlineData(HandOverRefusal.Dwell, 0.27f, false, FeedRefuseCase.AtMouth)]
    // The friend's head and shoulders held it 0.26-0.42 m off (the slope runs): either rule may answer.
    [InlineData(HandOverRefusal.Dwell, 0.26f, true, FeedRefuseCase.HeldOff)]
    [InlineData(HandOverRefusal.Dwell, 0.42f, true, FeedRefuseCase.HeldOff)]
    [InlineData(HandOverRefusal.Near, 0.42f, true, FeedRefuseCase.HeldOff)]
    [InlineData(HandOverRefusal.Near, 0.47f, true, FeedRefuseCase.HeldOff)]
    // Past the stay radius the zone holds only through a keep, which the frame-late read can miss.
    [InlineData(HandOverRefusal.Dwell, 0.35f, false, FeedRefuseCase.HeldOff)]
    // The near band on the way in, nothing holding the item: neither case.
    [InlineData(HandOverRefusal.Near, 0.4f, false, FeedRefuseCase.None)]
    [InlineData(HandOverRefusal.Squeeze, 0.1f, false, FeedRefuseCase.None)]
    [InlineData(HandOverRefusal.None, 0.1f, true, FeedRefuseCase.None)]
    public void RefuseCase_NamesWhereTheRefusalFoundTheItem(
        HandOverRefusal by,
        float itemGap,
        bool kept,
        FeedRefuseCase expected
    ) => Assert.Equal(expected, SelfTestChecks.RefuseCase(by, itemGap, kept));

    [Theory]
    // A ground item: level, on the ground.
    [InlineData(14f, 0.2f, false, false, true)]
    // MP run 33: an apple in a berry bush, or on a 48 degree slope.
    [InlineData(14f, 0.2f, true, false, false)]
    [InlineData(48f, 0.2f, false, false, false)]
    // Caught on a ledge or in a bush: its centre well over the ground.
    [InlineData(14f, 0.7f, false, false, false)]
    // #224: the dagger the step spawned itself stands upright, its centre 0.70 m up; that is its length.
    [InlineData(14f, 0.7f, false, true, true)]
    // Spawned or not, the slope and the bush still rule it out.
    [InlineData(48f, 0.7f, false, true, false)]
    [InlineData(14f, 0.7f, true, true, false)]
    public void FetchReachable_ExemptsOnlyTheHeightOfAnItemTheStepSpawned(
        float slope,
        float aboveGround,
        bool bush,
        bool spawnedHere,
        bool expected
    ) =>
        Assert.Equal(
            expected,
            SelfTestChecks.FetchReachable(slope, aboveGround, bush, spawnedHere)
        );

    [Fact]
    public void PanelStraightAhead_IsInFront()
    {
        Assert.True(
            SelfTestChecks.InFront(
                Head,
                Forward,
                Head + new Vector3(0f, 0f, 1.5f),
                out var d,
                out var a
            )
        );
        TestUtil.Near(1.5f, d);
        TestUtil.Near(0f, a);
    }

    [Fact]
    public void PanelBehindTheHead_IsNotInFront()
    {
        Assert.False(
            SelfTestChecks.InFront(
                Head,
                Forward,
                Head - new Vector3(0f, 0f, 1.5f),
                out _,
                out var a
            )
        );
        TestUtil.Near(180f, a);
    }

    [Fact]
    public void PanelTooCloseOrTooFar_IsNotInFront()
    {
        Assert.False(
            SelfTestChecks.InFront(Head, Forward, Head + new Vector3(0f, 0f, 0.2f), out _, out _)
        );
        Assert.False(
            SelfTestChecks.InFront(Head, Forward, Head + new Vector3(0f, 0f, 5f), out _, out _)
        );
    }

    [Fact]
    public void PanelOffToTheSide_FailsPastSixtyDegrees()
    {
        // 45 degrees right: in front; 70 degrees: not.
        Assert.True(
            SelfTestChecks.InFront(Head, Forward, Head + new Vector3(1f, 0f, 1f), out _, out _)
        );
        var side = new Vector3(
            MathF.Sin(70f * MathF.PI / 180f),
            0f,
            MathF.Cos(70f * MathF.PI / 180f)
        );
        Assert.False(SelfTestChecks.InFront(Head, Forward, Head + side * 2f, out _, out var a));
        TestUtil.Near(70f, a, 1e-3f);
    }

    [Fact]
    public void PulseWatch_RecordsRiseSettleAndPeak()
    {
        var w = new PulseWatch();
        w.Sample(0f, 0f);
        w.Sample(0.4f, 0.1f);
        w.Sample(0.2f, 0.5f);
        w.Sample(0f, 1.1f);

        Assert.True(w.Rose);
        Assert.True(w.Settled);
        TestUtil.Near(0.4f, w.Peak);
        TestUtil.Near(1f, w.SettleSeconds);
    }

    [Fact]
    public void PulseWatch_NeverRising_IsNotSettled()
    {
        var w = new PulseWatch();
        w.Sample(0f, 0f);
        w.Sample(0f, 1f);

        Assert.False(w.Rose);
        Assert.False(w.Settled);
    }

    [Fact]
    public void PulseWatch_RisingAgain_WaitsForTheLastSettle()
    {
        var w = new PulseWatch();
        w.Sample(0.5f, 0f);
        w.Sample(0f, 0.5f);
        w.Sample(0.3f, 0.7f);
        Assert.False(w.Settled);
        w.Sample(0f, 2f);

        Assert.True(w.Settled);
        TestUtil.Near(2f, w.SettleSeconds);
    }

    [Fact]
    public void AngleOff_MeasuresFromTheViewDirection()
    {
        var eye = new Vector3(0f, 1.6f, 0f);
        // Looking 60 degrees down, a point 60 degrees down ahead sits on the view axis.
        var down60 = new Vector3(0f, -MathF.Sin(MathF.PI / 3f), MathF.Cos(MathF.PI / 3f));
        TestUtil.Near(0f, SelfTestChecks.AngleOff(eye, down60, eye + down60 * 0.7f), 1e-3f);
        // A point straight below is 30 degrees off it; one behind is far off.
        TestUtil.Near(
            30f,
            SelfTestChecks.AngleOff(eye, down60, eye + new Vector3(0f, -0.7f, 0f)),
            1e-3f
        );
        Assert.True(SelfTestChecks.AngleOff(eye, down60, eye + new Vector3(0f, 0f, -1f)) > 90f);
        // Degenerate input reads as out of view.
        TestUtil.Near(180f, SelfTestChecks.AngleOff(eye, down60, eye));
    }

    [Fact]
    public void WaitBudget_ScalesWithTheGameDuration()
    {
        // A slow item gets proportionally more time than a fast one, never less than the game's own duration.
        float fast = SelfTestChecks.WaitBudget(1f);
        float slow = SelfTestChecks.WaitBudget(6f);
        Assert.True(fast > 1f);
        Assert.True(slow > 6f);
        Assert.True(slow - fast > 5f);
        // The scripted lead-in adds on top; a broken (negative or NaN) duration counts as instant.
        TestUtil.Near(SelfTestChecks.WaitBudget(1f) + 2f, SelfTestChecks.WaitBudget(1f, 2f));
        TestUtil.Near(SelfTestChecks.WaitBudget(0f), SelfTestChecks.WaitBudget(-3f));
        TestUtil.Near(SelfTestChecks.WaitBudget(0f), SelfTestChecks.WaitBudget(float.NaN));
    }

    [Fact]
    public void FallSeconds_FreeFallThenTerminalSpeed()
    {
        // Under terminal speed it is free fall: 4.9 m at 9.8 m/s2 takes 1 s.
        TestUtil.Near(1f, SelfTestChecks.FallSeconds(4.9f, 9.8f, 50f), 1e-3f);
        // 430 m capped at 50 m/s: ~5.1 s to reach it (127.6 m), then ~6.05 s at 50 m/s.
        float t = SelfTestChecks.FallSeconds(430f, 9.8f, 50f);
        TestUtil.Near(50f / 9.8f + (430f - 50f * 50f / (2f * 9.8f)) / 50f, t, 1e-3f);
        Assert.True(t > MathF.Sqrt(2f * 430f / 9.8f));
        TestUtil.Near(0f, SelfTestChecks.FallSeconds(-1f, 9.8f, 50f));
    }

    /// <summary>How far (deg) a look at heading <paramref name="look"/> stands off a friend <paramref name="ahead"/> metres
    /// in front of the eye, read from the body as the game's reach does: the body hangs 0.249 m behind the eye (b62's eye
    /// model) and swings round it with every turn, since a turn pivots on the eye.</summary>
    static float OffFromBody(float look, float ahead)
    {
        float rad = look * MathF.PI / 180f;
        float x = -0.249f * MathF.Sin(rad);
        float z = -0.249f * MathF.Cos(rad);
        return SelfTestChecks.YawDelta(MathF.Atan2(-x, ahead - z) * 180f / MathF.PI, look);
    }

    [Fact]
    public void AFixedTurnFromAFriendClose_FallsShort_SeenFromTheBody()
    {
        // b62 r1, reach-look: the host 0.34 m ahead of the eye (0.59 m from the body), turned 100 degrees, read 60 off.
        Assert.InRange(OffFromBody(-100f, 0.34f), -62f, -58f);
    }

    [Theory]
    [InlineData(0.3f)]
    [InlineData(0.34f)]
    [InlineData(0.6f)]
    [InlineData(1.5f)]
    public void TurningByWhatIsStillOwed_LeavesTheFriendsDirection(float ahead)
    {
        foreach (float want in new[] { -80f, 80f })
        {
            float look = 0f;
            for (int i = 0; i < 4; i++)
                look += SelfTestChecks.TurnOwed(OffFromBody(look, ahead), want);
            float off = OffFromBody(look, ahead);
            Assert.InRange(
                MathF.Abs(off),
                80f - SelfTestChecks.TurnClose,
                80f + SelfTestChecks.TurnClose
            );
            Assert.Equal(MathF.Sign(want), MathF.Sign(off));
            Assert.Equal(0f, SelfTestChecks.TurnOwed(off, want));
        }
    }

    [Fact]
    public void AFriendInsideTheBodysSwing_CannotBeTurnedAwayFrom()
    {
        // Why reach-look stands off first: 0.2 m ahead of the eye, no heading reads the 65 degrees the step needs.
        for (int look = -180; look <= 180; look++)
            Assert.True(MathF.Abs(OffFromBody(look, 0.2f)) < 65f);
    }
}

public class SettleDeadlineTests
{
    [Fact]
    public void NotStill_KeepsTheBaseDeadline() =>
        TestUtil.Near(5f, SelfTestChecks.SettleDeadline(5f, 6f, 0f, 1f, 0.5f));

    [Fact]
    public void StillnessStartedBeforeTheDeadline_CanFinish()
    {
        // Run 30 vr.32: still for 0.6 of 1 s when a 4 s deadline ran out.
        float deadline = SelfTestChecks.SettleDeadline(4f, 4f, 0.6f, 1f, 0.5f);
        TestUtil.Near(4.9f, deadline);
        Assert.True(deadline > 4f + (1f - 0.6f));
    }

    [Fact]
    public void EarlyStillness_DoesNotShortenTheDeadline() =>
        TestUtil.Near(5f, SelfTestChecks.SettleDeadline(5f, 2f, 0.5f, 1f, 0.5f));

    [Theory]
    // vr.301 and vr.45 on walks that rested within HoldBand: drawn eyes, debt, view hold (#123, #356).
    [InlineData(0.073f, 0.054f, 0.004f)]
    [InlineData(0.081f, 0.054f, 0.006f)]
    [InlineData(0.095f, 0.058f, 0.016f)]
    public void AClosedWalk_PassesOnWhatItsPartsAddUpTo(float eyes, float debt, float hold) =>
        Assert.True(
            SelfTestChecks.ClosedWalkStands(eyes, debt, SelfTestChecks.ClosedEyesLimit(hold))
        );

    [Theory]
    // Bodies that stood short of the view (#123): vr.45b's 0.109 and 0.129 m of debt, and one whose eyes lean back over
    // the gap.
    [InlineData(0.108f, 0.109f, 0f)]
    [InlineData(0.102f, 0.129f, 0f)]
    [InlineData(0.055f, 0.075f, 0.005f)]
    [InlineData(0.095f, 0.050f, 0.005f)]
    public void AWalkThatStopsShort_Fails(float eyes, float debt, float hold) =>
        Assert.False(
            SelfTestChecks.ClosedWalkStands(eyes, debt, SelfTestChecks.ClosedEyesLimit(hold))
        );

    [Fact]
    public void TheClosedWalksRemainder_IsTheWalksOwnBandAndADrift() =>
        Assert.InRange(SelfTestChecks.ClosedWalkDebt - new StanceWalk().HoldBand, 0.005f, 0.0101f);

    [Theory]
    // vr.45-reach (#356): side leans as the rigs read them, solved, at the cone's edge and held by the side limit.
    [InlineData(0.149f, 0.122f, 0.000f, 0.035f, true)]
    [InlineData(0.158f, 0.128f, 0.008f, 0.035f, true)]
    [InlineData(0.251f, 0.138f, 0.085f, 0.035f, true)]
    // A forward lean keeps the 0.025 m.
    [InlineData(0.256f, 0.238f, 0.004f, 0.025f, true)]
    [InlineData(0.256f, 0.222f, 0.004f, 0.025f, false)]
    // #293's fault, the dead band and the leg shift lost: the limit no longer excuses it.
    [InlineData(0.251f, 0.050f, 0.085f, 0.035f, false)]
    // Past the want, whatever the gap.
    [InlineData(0.150f, 0.180f, 0.000f, 0.035f, false)]
    public void ALean_IsJudgedOnWhatTheBendSolvedFor(
        float want,
        float landed,
        float aimGap,
        float shortMost,
        bool lands
    ) => Assert.Equal(lands, SelfTestChecks.LeanLands(want, landed, aimGap, shortMost, 0.025f));

    [Theory]
    // I7 (#356): steps back and to the side as the rigs logged them. The game's clip lifts a foot 0.00-0.09 m there,
    // by where its cycle stands when the push starts: the body walked each time.
    [InlineData(0.203f, 0.015f, 0.50f, false, true)]
    [InlineData(0.206f, 0.012f, 0.50f, false, true)]
    [InlineData(0.319f, 0.018f, 0.42f, false, true)]
    // A step forward always shows: 0.057 m or more over 379 logged.
    [InlineData(0.247f, 0.057f, 0.50f, true, true)]
    [InlineData(0.247f, 0.015f, 0.50f, true, false)]
    // vr.301's long side step shows too.
    [InlineData(0.457f, 0.086f, 0.60f, false, true)]
    [InlineData(0.457f, 0.015f, 0.60f, false, false)]
    // The body glides and the push never reached the game's animator.
    [InlineData(0.203f, 0.003f, 0f, false, false)]
    [InlineData(0.203f, 0.050f, 0.10f, false, false)]
    // The push did not move the body.
    [InlineData(0.080f, 0.050f, 0.50f, false, false)]
    // No animator to read.
    [InlineData(0.203f, 0.050f, float.NaN, false, false)]
    public void AStep_PlaysTheGamesStepAndLiftsAFootForward(
        float travel,
        float lift,
        float gait,
        bool forward,
        bool steps
    ) => Assert.Equal(steps, SelfTestChecks.Steps(travel, lift, gait, forward));
}
