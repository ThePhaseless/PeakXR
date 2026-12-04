namespace PeakXR.Core.Tests;

public class StickShareNetTests
{
    // Mirrors RigDriver.AbsorbOwnTravel's share heading: the travel velocity averaged over 0.3 s.
    private static Vector2 Follow(Vector2 heading, Vector2 travel, float dt) =>
        Vector2.Lerp(heading, travel / dt, ExpSmooth.Factor(1f / 0.3f, dt));

    private static void Same(Vector2 expected, Vector2 actual) =>
        Assert.True(
            Vector2.Distance(expected, actual) <= 1e-6f,
            $"expected {expected}, got {actual}"
        );

    [Fact]
    public void ABodyBouncingOnAWall_TakesNoMoreThanOneStep()
    {
        var heading = new Vector2(0f, 1f);
        var debtRef = new Vector2(0f, 1f);
        var debtNet = debtRef;
        var net = new StickShareNet();
        float plain = 0f,
            capped = 0f;
        for (int i = 0; i < 60; i++)
        {
            var t = new Vector2(0f, i % 2 == 0 ? 0.012f : -0.012f);
            var r = RoomAnchorMath.StickShareAlong(debtRef, t, heading);
            debtRef -= r;
            plain += r.Length();
            var n = net.Take(debtNet, t, heading);
            debtNet -= n;
            capped += n.Length();
        }
        // The per-frame share keeps every toward step: the ratchet (#196).
        Assert.True(plain > 0.3f, $"plain took {plain:0.000} m");
        Assert.True(capped <= 0.012f + 1e-5f, $"capped took {capped:0.0000} m");
    }

    // vr.309d after a 90 degree snap: the turn's chord lies 45 degrees off the walk, so the share closes the debt's
    // component along the heading and the debt's length falls by less. A judge of share against that length reads the
    // angle too (0.073 m shared on a 0.160 m debt closed 0.047 m of its length in the game, with no step against it).
    [Fact]
    public void ADebtAcrossTheWalk_LosesLessLengthThanTheShareTakes()
    {
        var heading = new Vector2(-1f, 0f);
        var debt = new Vector2(-0.113f, 0.113f);
        float length = debt.Length();
        var net = new StickShareNet();
        float shared = 0f;
        for (int i = 0; i < 40; i++)
        {
            var n = net.Take(debt, new Vector2(-0.002f, 0f), heading);
            debt -= n;
            shared += n.Length();
        }
        Assert.Equal(0.08f, shared, 4);
        Assert.Equal(0.113f, debt.Y, 6);
        Assert.True(
            length - debt.Length() < shared - 0.03f,
            $"length fell {length - debt.Length():0.000} m"
        );
        // Along the share's own direction the debt fell by exactly what it took.
        Assert.Equal(
            shared,
            StickShareNet.ClosedAlong(new Vector2(-0.113f, 0.113f), debt, new Vector2(-shared, 0f)),
            5
        );
    }

    // vr.309d run 4: 0.071 m of share vector took the debt from (-0.113, 0.113) to (-0.015, 0.112).
    [Fact]
    public void ClosedAlong_ReadsTheDebtsFallOnTheShareDirection()
    {
        float closed = StickShareNet.ClosedAlong(
            new Vector2(-0.113f, 0.113f),
            new Vector2(-0.015f, 0.112f),
            new Vector2(-0.071f, 0f)
        );
        Assert.Equal(0.098f, closed, 5);
    }

    [Fact]
    public void ClosedAlong_IsZeroForADebtThatHeldAndNegativeForOneThatGrew()
    {
        var debt = new Vector2(-0.1f, 0.05f);
        var share = new Vector2(-0.05f, 0f);
        Assert.Equal(0f, StickShareNet.ClosedAlong(debt, debt, share), 6);
        Assert.Equal(
            -0.05f,
            StickShareNet.ClosedAlong(debt, debt + new Vector2(-0.05f, 0f), share),
            5
        );
    }

    [Fact]
    public void ClosedAlong_IsZeroWithNoShare() =>
        Assert.Equal(
            0f,
            StickShareNet.ClosedAlong(new Vector2(0.2f, 0f), Vector2.Zero, Vector2.Zero)
        );

    // vr.309d sliding along the wall: the share's heading turns 90 degrees, and each frame closes what it shared.
    [Fact]
    public void ShareClosedTally_ClosesAlongEachFramesShare_WhenTheHeadingTurns()
    {
        var d0 = new Vector2(0.05f, 0.05f);
        var d1 = new Vector2(0f, 0.05f);
        var d2 = Vector2.Zero;
        var s1 = new Vector2(0.05f, 0f);
        var s2 = new Vector2(0f, 0.05f);
        var tally = new ShareClosedTally();
        tally.Add(d0, d1, s1);
        tally.Add(d1, d2, s2);
        Assert.Equal(0.1f, tally.Closed, 5);
        // One direction over the window reads the slide short, so a judge on it went red with no ratchet.
        Assert.Equal(0.0707f, StickShareNet.ClosedAlong(d0, d2, s1 + s2), 4);
    }

    [Fact]
    public void ShareClosedTally_CountsABouncesRegrowthAgainstTheShare()
    {
        var u = new Vector2(1f, 0f);
        var debt = new Vector2(0.1f, 0f);
        var tally = new ShareClosedTally();
        float shared = 0f;
        for (int i = 0; i < 4; i++)
        {
            var toward = debt - 0.02f * u;
            tally.Add(debt, toward, 0.02f * u);
            shared += 0.02f;
            // The away leg has no share: its regrowth reads along the last share's direction.
            tally.Add(toward, debt, Vector2.Zero);
        }
        TestUtil.Near(0f, tally.Closed, 1e-5f);
        // The vr.309d judge still sees the ratchet.
        Assert.True(
            shared > tally.Closed + 0.01f,
            $"shared {shared:0.000} m, closed {tally.Closed:0.000} m"
        );
    }

    [Fact]
    public void ShareClosedTally_IsZeroBeforeAnyShare()
    {
        var tally = new ShareClosedTally();
        tally.Add(new Vector2(0.1f, 0f), Vector2.Zero, Vector2.Zero);
        tally.Add(Vector2.Zero, new Vector2(0f, 0.2f), Vector2.Zero);
        Assert.Equal(0f, tally.Closed);
    }

    [Fact]
    public void ShareClosedTally_ResetStartsOver()
    {
        var tally = new ShareClosedTally();
        tally.Add(new Vector2(0.1f, 0f), Vector2.Zero, new Vector2(0.05f, 0f));
        tally.Reset();
        Assert.Equal(0f, tally.Closed);
        // Had the reset kept the direction, this frame would read 0.1 m closed along it.
        tally.Add(new Vector2(0.1f, 0f), Vector2.Zero, Vector2.Zero);
        Assert.Equal(0f, tally.Closed);
    }

    [Fact]
    public void AnApproachWithTheDebtClosed_LeavesNoRoomForABounce()
    {
        const float dt = 1f / 90f;
        var heading = Vector2.Zero;
        var net = new StickShareNet();
        var step = new Vector2(0f, 1.4f * dt);
        // The head keeps a 2 cm lead, just past the band: nothing to share, but the walk sets its furthest point.
        for (float walked = 0f; walked < 0.5f; walked += step.Y)
        {
            heading = Follow(heading, step, dt);
            net.Take(new Vector2(0f, 0.02f), step, heading);
        }
        var debtRef = new Vector2(0f, 0.3f);
        var debtNet = debtRef;
        float plain = 0f,
            capped = 0f;
        for (int i = 0; i < 60; i++)
        {
            var t = new Vector2(0f, i % 2 == 0 ? 0.012f : -0.012f);
            heading = Follow(heading, t, dt);
            var r = RoomAnchorMath.StickShareAlong(debtRef, t, heading);
            debtRef -= r;
            plain += r.Length();
            var n = net.Take(debtNet, t, heading);
            debtNet -= n;
            capped += n.Length();
        }
        // A net-travel sum would have banked the approach and taken about 0.3 m here.
        Assert.True(plain > 0.25f, $"plain took {plain:0.000} m");
        Assert.True(capped <= 0.012f + 1e-5f, $"capped took {capped:0.0000} m");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(18)]
    public void ABounceWithTheHeadingFollowingIt_StaysWithinTheNet(int halfPeriod)
    {
        const float dt = 1f / 90f;
        var heading = Vector2.Zero;
        var debt = new Vector2(0f, 1f);
        var net = new StickShareNet();
        float capped = 0f,
            y = 0f,
            furthest = 0f;
        for (int i = 0; i < 360; i++)
        {
            var t = new Vector2(0f, (i / halfPeriod) % 2 == 0 ? 0.6f * dt : -0.6f * dt);
            y += t.Y;
            furthest = MathF.Max(furthest, y);
            heading = Follow(heading, t, dt);
            var n = net.Take(debt, t, heading);
            debt -= n;
            capped += n.Length();
        }
        Assert.True(
            capped <= furthest + 1e-5f,
            $"took {capped:0.0000} m, furthest {furthest:0.0000} m"
        );
    }

    [Fact]
    public void ADeficitBehindTheHeading_IsCappedAtThatDebt()
    {
        // Walking forward with the head behind the body: the share needs D·û > 0, so it takes nothing.
        var heading = new Vector2(0f, 1f);
        var t = new Vector2(0f, 0.01f);
        var net = new StickShareNet();
        for (int i = 0; i < 100; i++)
            Assert.Equal(Vector2.Zero, net.Take(new Vector2(0f, -0.05f), t, heading));
        // Without the |d| cap the deficit would be 1.0 m and all 20 frames would take nothing.
        var debtNet = new Vector2(0f, 0.1f);
        float payBack = 0f,
            total = 0f;
        for (int i = 1; i <= 20; i++)
        {
            var plain = RoomAnchorMath.StickShareAlong(debtNet, t, heading);
            var n = net.Take(debtNet, t, heading);
            debtNet -= n;
            total += n.Length();
            if (i <= 5)
                payBack += n.Length();
            // Frame 6 is skipped: float residue from the pay-back can scale it by about 1 - 1e-7.
            else if (i >= 7)
                Same(plain, n);
        }
        Assert.True(payBack <= 1e-5f, $"the pay-back took {payBack:0.000000} m");
        TestUtil.Near(0.1f, total, 1e-5f);
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void ASteadyWalkIntoTheDebt_TakesWhatTheFrameShareTakes(float hz)
    {
        float dt = 1f / hz;
        var heading = Vector2.Zero;
        var debt = new Vector2(0f, 0.3f);
        var net = new StickShareNet();
        var step = new Vector2(0f, 1.4f * dt);
        for (float walked = 0f; walked < 0.3f; walked += step.Y)
        {
            heading = Follow(heading, step, dt);
            var plain = RoomAnchorMath.StickShareAlong(debt, step, heading);
            var n = net.Take(debt, step, heading);
            Same(plain, n);
            debt -= n;
        }
    }

    [Theory]
    [InlineData(0f, 0.3f)]
    [InlineData(0.3f, 0f)]
    [InlineData(0.3f, 0.05f)]
    public void ASwayingWalk_TakesWhatTheFrameShareTakes(float dx, float dy)
    {
        var heading = new Vector2(0f, 1f);
        var debt = new Vector2(dx, dy);
        var net = new StickShareNet();
        for (int i = 0; i < 40; i++)
        {
            var t = YawMath.Rotate(heading, 30f * MathF.Sin(i * 0.5f)) * 0.02f;
            var plain = RoomAnchorMath.StickShareAlong(debt, t, heading);
            var n = net.Take(debt, t, heading);
            Same(plain, n);
            debt -= n;
        }
    }

    [Fact]
    public void AHeadingThatTurned_TakesTheFrameShareAgain()
    {
        var debt = new Vector2(1f, 1f);
        var net = new StickShareNet();
        for (int i = 0; i < 40; i++)
        {
            var heading = i < 20 ? new Vector2(0f, 1f) : new Vector2(1f, 0f);
            var t = i < 20 ? new Vector2(0f, 0.01f) : new Vector2(0.01f, 0f);
            var plain = RoomAnchorMath.StickShareAlong(debt, t, heading);
            var n = net.Take(debt, t, heading);
            Same(plain, n);
            debt -= n;
        }
    }

    [Fact]
    public void WalkingAwayThenBack_TakesOnlyTheNetTravel()
    {
        var heading = new Vector2(0f, 1f);
        var debt = new Vector2(0f, 1f);
        var net = new StickShareNet();
        float total = 0f;
        for (int i = 0; i < 15; i++)
        {
            var n = net.Take(debt, new Vector2(0f, i < 5 ? -0.01f : 0.01f), heading);
            debt -= n;
            total += n.Length();
        }
        TestUtil.Near(0.05f, total, 1e-5f);
    }

    [Fact]
    public void Reset_StartsANewWalk()
    {
        var heading = new Vector2(0f, 1f);
        var debt = new Vector2(0f, 1f);
        var net = new StickShareNet();
        for (int i = 0; i < 5; i++)
            net.Take(debt, new Vector2(0f, -0.01f), heading);
        net.Reset();
        // Without the reset this step would only pay back the walk away and take nothing.
        Same(new Vector2(0f, 0.01f), net.Take(debt, new Vector2(0f, 0.01f), heading));
    }

    [Fact]
    public void NoHeading_TakesNothingAndCountsNothing()
    {
        var debt = new Vector2(0f, 1f);
        var net = new StickShareNet();
        Assert.Equal(Vector2.Zero, net.Take(debt, new Vector2(0f, -0.01f), Vector2.Zero));
        // Had the headingless frame counted its step away, this one would take nothing.
        Same(new Vector2(0f, 0.01f), net.Take(debt, new Vector2(0f, 0.01f), new Vector2(0f, 1f)));
    }
}
