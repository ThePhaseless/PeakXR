using System.Collections.Generic;

namespace PeakXR.Core.Tests;

public class ItemFollowTests
{
    // Arguments: ragdoll hand to the controller's hand bone, ragdoll hand to the item's grip, dt.

    [Fact]
    public void AHandOnItsControllerKeepsTheWeldWhateverTheItemsGripOffset()
    {
        // vr53 vr.230: the hand 5 cm from its controller, the apple's grip offset far larger; must stay welded.
        var g = new WeldGate();
        for (int i = 0; i < 30; i++)
            Assert.False(g.Update(0.05f, 0.4f, 0.02f));
    }

    [Fact]
    public void AnArmPastItsReachReleasesTheWeld()
    {
        // A stoop: the ragdoll hand stops 0.5 m above its controller.
        var g = new WeldGate();
        bool released = false;
        for (int i = 0; i < 60; i++)
            released = g.Update(0.5f, 0f, 0.02f);
        Assert.True(released);
    }

    [Fact]
    public void ABriefLagOfAMovingArmDoesNotRelease()
    {
        // Ordinary hand motion: the arm trails a fast controller for a tick or two (vr53: the passport went free often).
        var g = new WeldGate();
        Assert.False(g.Update(0.3f, 0f, 0.02f));
        Assert.False(g.Update(0.3f, 0f, 0.02f));
        Assert.False(g.Update(0.05f, 0f, 0.02f));
        Assert.False(g.Update(0.3f, 0f, 0.02f));
    }

    [Fact]
    public void AnArmCatchingUpForHalfASecondKeepsTheWeld()
    {
        // mp31: scripted controllers jump between poses and the arm lags 0.25-0.67 m for a moment; with the ghost hand
        // showing the real hand, only a stuck arm lets go.
        var g = new WeldGate();
        for (int i = 0; i < 20; i++)
            Assert.False(g.Update(0.6f, 0f, 0.02f));
        for (int i = 0; i < 30; i++)
            Assert.False(g.Update(0.02f, 0f, 0.02f));
    }

    [Fact]
    public void AnArmStuckForOverASecondReleases()
    {
        var g = new WeldGate();
        bool released = false;
        for (int i = 0; i < 60; i++)
            released = g.Update(0.6f, 0f, 0.02f);
        Assert.True(released);
    }

    [Fact]
    public void AHandBlockedByTerrainReleasesQuickly()
    {
        // Terrain between the shoulder and the controller: the arm is stuck now, not catching up.
        var g = new WeldGate();
        bool released = false;
        for (int i = 0; i < 12; i++)
            released = g.Update(0.6f, 0f, 0.02f, blocked: true);
        Assert.True(released);
    }

    [Fact]
    public void AnItemHeldBackByTheWorldKeepsItsWeld()
    {
        // #17, vr.246: the walk presses the apple on a wall and the wall holds the hand 0.22-0.38 m off its controller.
        // A free carry cannot get the item through the wall either; the weld holds, the arm stuck or not.
        var g = new WeldGate();
        for (int i = 0; i < 200; i++)
            Assert.False(g.Update(0.38f, 0f, 0.02f, itemBlocked: true));
        for (int i = 0; i < 200; i++)
            Assert.False(g.Update(0.6f, 0f, 0.02f, blocked: true, itemBlocked: true));
    }

    [Fact]
    public void AHandStillPinnedWhenAKeepEndsLetsGoAfterTheQuiet()
    {
        // #193, vr.87 (b46 ja14): the cannon holds the torch through a 0.6 s stoop, the hand 0.2-0.47 m off its
        // controller. Then the probes read clear with the torch still jammed, the arm's push moves the body off and the
        // lag falls under Release in 0.8 s: inside a hold restarted at the keep's end, so the torch stayed 0.25 m off.
        var g = new WeldGate();
        const float dt = 0.02f;
        for (int i = 1; i <= 30; i++)
            Assert.False(g.Update(0.2f + 0.009f * i, 0f, dt, itemBlocked: true));
        int ticks = 0;
        bool released = false;
        while (!released && ticks < 70)
        {
            released = g.Update(MathF.Max(0.47f - 0.33f * ticks * dt, 0.16f), 0f, dt);
            ticks++;
        }
        Assert.True(released);
        // After the arm's limit has lapsed and the arm had its time, and well before the lag is gone.
        Assert.InRange(ticks * dt, g.KeptQuiet - dt, g.KeptQuiet + 3 * dt);
    }

    [Fact]
    public void AKeepThatDropsOutStillHolds()
    {
        // The probe misses for a while with the wall still holding the item (vr.246; 0.10-0.16 s seen): no let-go
        // into the wall, however long the hand has been off its controller.
        var g = new WeldGate();
        for (int round = 0; round < 5; round++)
        {
            for (int i = 0; i < 50; i++)
                Assert.False(g.Update(0.3f, 0f, 0.02f, itemBlocked: true));
            for (int i = 0; i < 20; i++)
                Assert.False(g.Update(0.3f, 0f, 0.02f));
        }
    }

    [Fact]
    public void AnArmFreedAfterAKeepThatClosesInStaysWelded()
    {
        // The arm's limit holds the hand where it was for 0.3 s after the last held-back tick; freed, it closes in.
        var g = new WeldGate();
        const float dt = 0.02f;
        for (int i = 0; i < 100; i++)
            Assert.False(g.Update(0.35f, 0f, dt, itemBlocked: true));
        for (int i = 0; i < 15; i++)
            Assert.False(g.Update(0.35f, 0f, dt));
        for (int i = 1; i <= 100; i++)
            Assert.False(g.Update(MathF.Max(0.35f - 1f * i * dt, 0.05f), 0f, dt));
    }

    [Fact]
    public void AShortKeepStillWaitsTheWholeHold()
    {
        // The time on the keep counts toward the hold, it does not replace it: a brush of 0.2 s is no stuck arm.
        var g = new WeldGate();
        const float dt = 0.02f;
        for (int i = 0; i < 10; i++)
            Assert.False(g.Update(0.3f, 0f, dt, itemBlocked: true));
        int ticks = 0;
        bool released = false;
        while (!released && ticks < 70)
        {
            released = g.Update(0.3f, 0f, dt);
            ticks++;
        }
        Assert.True(released);
        Assert.InRange(10 * dt + ticks * dt, g.ReleaseHold - dt, g.ReleaseHold + 2 * dt);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AHandTheWorldStillHoldsPastTheLimitWaitsItsOwnHold(bool blocked)
    {
        // #124: a reach past a prop after a long keep. The world still holds the item, so the keep's time does not
        // count: the hold runs from the limit, 0.9 s with the way open, and with the way shut the weld stays.
        var g = new WeldGate();
        const float dt = 0.02f;
        for (int i = 0; i < 100; i++)
            Assert.False(g.Update(0.3f, 0f, dt, itemBlocked: true));
        int ticks = 0;
        bool released = false;
        while (!released && ticks < 70)
        {
            released = g.Update(0.8f, 0f, dt, blocked: blocked, itemBlocked: true);
            ticks++;
        }
        Assert.Equal(!blocked, released);
        if (!blocked)
            Assert.InRange(ticks * dt, g.ReleaseHold - dt, g.ReleaseHold + 2 * dt);
    }

    [Fact]
    public void AHandFarFromItsControllerWhenTheWorldLetsGoGetsTheWholeHold()
    {
        // vr.246's wind-down (b60 yn1): the wall holds the apple with the hand 0.9 m off its controller and goes.
        // The arm swings back in under the hold, as on any jump of the controller; counted from the wall's end the
        // apple left the hand 0.5 s in, 0.9 m off, and jumped there ahead of the arm.
        var g = new WeldGate();
        const float dt = 0.02f;
        for (int i = 0; i < 100; i++)
            Assert.False(g.Update(0.9f, 0f, dt, blocked: true, itemBlocked: true));
        for (int i = 1; i <= 100; i++)
            Assert.False(g.Update(MathF.Max(0.9f - 1f * i * dt, 0.05f), 0f, dt));
    }

    [Fact]
    public void ANewItemStartsItsHoldAfresh()
    {
        var g = new WeldGate();
        const float dt = 0.02f;
        for (int i = 0; i < 100; i++)
            Assert.False(g.Update(0.3f, 0f, dt, itemBlocked: true));
        g.Reset();
        for (int i = 0; i < 40; i++)
            Assert.False(g.Update(0.3f, 0f, dt));
    }

    [Fact]
    public void AFreshlyGivenItemIsNotProbedForWhatHoldsItBack()
    {
        // #121, vr.244: in the attach's settle the arm is on its way and the item can be metres from its place, so a
        // probe hit would stop the arm's reach and the hold spring on an item nothing holds back.
        var g = new WeldGate();
        Assert.False(g.ProbesHeldBack(0.6f, equipSettled: false));
        Assert.True(g.ProbesHeldBack(0.6f, equipSettled: true));
        // A hand within the rejoin distance of its controller has nothing to be held back from.
        Assert.False(g.ProbesHeldBack(g.Rejoin, equipSettled: true));
        // #206: an item riding the weld's shift past a short arm moves with no hand lag at all.
        Assert.True(g.ProbesHeldBack(0f, equipSettled: true, shifted: true));
        Assert.False(g.ProbesHeldBack(0f, equipSettled: false, shifted: true));
    }

    [Fact]
    public void AFreeItemIsAlwaysProbedForWhatHoldsItBack()
    {
        var g = new WeldGate();
        for (int i = 0; i < 60; i++)
            g.Update(0.6f, 0f, 0.02f);
        Assert.True(g.Released);
        Assert.True(g.ProbesHeldBack(0f, equipSettled: false));
    }

    [Fact]
    public void AHandOnAHeldBackItemReachesOnlyALittlePastWhereItIs()
    {
        // #116, vr.87: the torch kept on the cannon held the hand 0.4-0.7 m off its controller; the arm's muscles
        // pressed for all of it, and half of each push lands on the hip (Bodypart.cs:193-205), so the body rode up.
        var hand = new Vector3(1f, 1f, 0f);
        var reach = ItemFollow.HeldBackReach(hand, new Vector3(1f, 0.4f, 0f));
        Assert.Equal(ItemFollow.HeldBackPress, Vector3.Distance(hand, reach), 4);
        Assert.True(reach.Y < hand.Y);
        // Within the press it reaches the controller as ever, so a hand sliding along the wall keeps up.
        var near = new Vector3(1.02f, 1f, 0.01f);
        Assert.Equal(near, ItemFollow.HeldBackReach(hand, near));
    }

    [Fact]
    public void OnlyAnotherPlayersBodyHoldsAnItemBack()
    {
        // #119: a friend's body stops a held item as a wall does. The holder's own body never does (the item passes
        // it, PassBody), and neither does a body riding with the holder, which is always in the way of its hands.
        object holder = new(),
            friend = new(),
            carried = new(),
            carrier = new();
        Assert.True(ItemFollow.BodyHoldsItemBack(friend, holder, carried, carrier));
        Assert.True(ItemFollow.BodyHoldsItemBack(friend, holder, null, null));
        Assert.False(ItemFollow.BodyHoldsItemBack(holder, holder, carried, carrier));
        Assert.False(ItemFollow.BodyHoldsItemBack(carried, holder, carried, carrier));
        Assert.False(ItemFollow.BodyHoldsItemBack(carrier, holder, carried, carrier));
        Assert.False(ItemFollow.BodyHoldsItemBack(null, holder, null, null));
    }

    [Fact]
    public void AFreeItemHeldBackByTheWorldRejoinsItsHand()
    {
        var g = new WeldGate();
        for (int i = 0; i < 60; i++)
            g.Update(0.6f, 0f, 0.02f);
        Assert.True(g.Released);
        bool released = true;
        for (int i = 0; i < 6; i++)
            released = g.Update(0.45f, 0.5f, 0.02f, itemBlocked: true);
        Assert.False(released);
    }

    [Fact]
    public void AReachPastAPropLetsGoAfterTheHold()
    {
        // #124 run 23 vr3: the probe still meets the prop, the hand 0.82 m past the arm's shortfall, the arm's way clear.
        var g = new WeldGate();
        for (int i = 0; i < 40; i++)
            Assert.False(g.Update(1.11f, 0f, 0.02f, shortfall: 0.29f, itemBlocked: true));
        bool released = false;
        for (int i = 0; i < 10; i++)
            released = g.Update(1.11f, 0f, 0.02f, shortfall: 0.29f, itemBlocked: true);
        Assert.True(released);
    }

    [Fact]
    public void AFreeItemPastTheLimitStaysFree()
    {
        // Rejoining would pull the item back behind the prop every time the probe met it.
        var g = new WeldGate();
        for (int i = 0; i < 60; i++)
            g.Update(0.82f, 0f, 0.02f);
        Assert.True(g.Released);
        for (int i = 0; i < 10; i++)
            Assert.True(g.Update(0.82f, 0.5f, 0.02f, itemBlocked: true));
    }

    [Fact]
    public void AKeepUnderTheLimitIsJudgedPastTheShortfall()
    {
        var g = new WeldGate();
        for (int i = 0; i < 200; i++)
            Assert.False(g.Update(0.88f, 0f, 0.02f, shortfall: 0.5f, itemBlocked: true));
        for (int i = 0; i < 200; i++)
            Assert.False(g.Update(0.49f, 0f, 0.02f, itemBlocked: true));
    }

    [Fact]
    public void AShutWayKeepsTheWeldPastTheLimit()
    {
        // vr.246 phase 2 in run 22: a wall across the arm's path at lag 0.75 m.
        var g = new WeldGate();
        for (int i = 0; i < 200; i++)
            Assert.False(
                g.Update(0.88f, 0f, 0.02f, shortfall: 0.13f, blocked: true, itemBlocked: true)
            );
        for (int i = 0; i < 200; i++)
            Assert.False(g.Update(0.82f, 0f, 0.02f, itemBlocked: true, placeBlocked: true));
    }

    [Fact]
    public void AFreeItemWhosePlaceIsInTheWorldRejoins()
    {
        var g = new WeldGate();
        for (int i = 0; i < 60; i++)
            g.Update(0.82f, 0f, 0.02f);
        Assert.True(g.Released);
        bool released = true;
        for (int i = 0; i < 6; i++)
            released = g.Update(0.82f, 0.5f, 0.02f, itemBlocked: true, placeBlocked: true);
        Assert.False(released);
    }

    [Fact]
    public void AFreeItemInsideAClosedShapeNeverRejoins()
    {
        // b32 d3 case 3: the torch free inside a closed prop, its place shut, the hand 0.8 m off its controller with the
        // arm 0.8 m short and 0.28 m from the grip. Kept, the lag test and the settle all welded it after 0.08 s, and the
        // weld's first step dragged it out through the near face.
        var g = ReleasedGate();
        for (int i = 0; i < 100; i++)
            Assert.True(
                g.Update(
                    0.8f,
                    0.28f,
                    0.0167f,
                    shortfall: 0.8f,
                    itemBlocked: true,
                    placeBlocked: true,
                    inside: true
                )
            );
    }

    [Fact]
    public void AFreeItemOutOfAClosedShapeRejoinsAsBefore()
    {
        var g = ReleasedGate();
        for (int i = 0; i < 30; i++)
            g.Update(
                0.8f,
                0.28f,
                0.0167f,
                shortfall: 0.8f,
                itemBlocked: true,
                placeBlocked: true,
                inside: true
            );
        bool released = true;
        for (int i = 0; i < 6; i++)
            released = g.Update(0.05f, 0.05f, 0.02f);
        Assert.False(released);
    }

    [Fact]
    public void AnArmThatCannotReachItsControllerKeepsItsWeldWithinItsShortfall()
    {
        // vr69 vr.230: crouched at a stoop the shoulder leaves the controller beyond the arm's length; the hand sits
        // 0.33 m off with the arm 0.2 m short. Only lag past that shortfall plus the margin lets go.
        var g = new WeldGate();
        for (int i = 0; i < 60; i++)
            Assert.False(g.Update(0.33f, 0f, 0.02f, shortfall: 0.2f));
        bool released = false;
        for (int i = 0; i < 60; i++)
            released = g.Update(0.5f, 0f, 0.02f, shortfall: 0.2f);
        Assert.True(released);
    }

    [Fact]
    public void AFreeItemRejoinsAnArmAtItsBestReach()
    {
        var g = new WeldGate();
        for (int i = 0; i < 60; i++)
            g.Update(0.6f, 0.6f, 0.02f, shortfall: 0f);
        bool released = true;
        for (int i = 0; i < 10; i++)
            released = g.Update(0.25f, 0.05f, 0.02f, shortfall: 0.2f);
        Assert.False(released);
    }

    [Theory]
    [InlineData(0.5f, 0.6f, 0f)]
    [InlineData(0.9f, 0.6f, 0.3f)]
    public void ShortfallIsTheDistanceTheArmCannotCover(
        float toController,
        float arm,
        float expected
    ) =>
        Assert.Equal(
            expected,
            WeldGate.Shortfall(Vector3.Zero, new Vector3(0f, -toController, 0f), arm),
            3
        );

    [Fact]
    public void AStoopedCrouchedArmShortOfItsControllerKeepsTheWeld()
    {
        // vr65 vr.230: crouched at a 0.47 m stoop the arm ends about 0.13 m short of its controller; that is reach
        // the body has, not an arm that cannot get there, so the apple stays welded.
        var g = new WeldGate();
        for (int i = 0; i < 60; i++)
            Assert.False(g.Update(0.16f, 0f, 0.02f));
    }

    [Fact]
    public void AStoopedArmRejoinsWithoutStandingUp()
    {
        // Free while the arm caught up, then back within 0.1 m of its controller while still stooped: rejoins.
        var g = new WeldGate();
        for (int i = 0; i < 60; i++)
            g.Update(0.6f, 0.6f, 0.02f);
        bool released = true;
        for (int i = 0; i < 10; i++)
            released = g.Update(0.08f, 0.05f, 0.02f);
        Assert.False(released);
    }

    [Fact]
    public void AnArmCatchingUpWithAStoopUntilTheCrouchLandsKeepsTheWeld()
    {
        // vr61 vr.230: the arm trails the stooping controller until the crouch lowers the shoulder, about 0.15 s.
        var g = new WeldGate();
        for (int i = 0; i < 8; i++)
            Assert.False(g.Update(0.25f, 0f, 0.02f));
        for (int i = 0; i < 30; i++)
            Assert.False(g.Update(0.03f, 0f, 0.02f));
    }

    [Fact]
    public void AFreshWeldSettlesBeforeItCanLetGoAgain()
    {
        var g = new WeldGate();
        for (int i = 0; i < 60; i++)
            g.Update(0.5f, 0.5f, 0.02f);
        for (int i = 0; i < 10; i++)
            g.Update(0.02f, 0.02f, 0.02f);
        Assert.False(g.Released);
        // The snap of the rejoin jolts the arm: within the settle time it does not flip back.
        for (int i = 0; i < 20; i++)
            Assert.False(g.Update(0.3f, 0f, 0.02f));
    }

    [Fact]
    public void RejoinsWithTheArmOnItsControllerAndTheItemNearby()
    {
        // The rejoin puts the hand on the item's grip, so the item need only be near, not exact.
        var g = new WeldGate();
        for (int i = 0; i < 60; i++)
            g.Update(0.5f, 0.5f, 0.02f);
        bool released = true;
        for (int i = 0; i < 10; i++)
            released = g.Update(0.02f, 0.1f, 0.02f);
        Assert.False(released);
    }

    [Fact]
    public void RejoinsOnlyWithTheArmBackOnItsControllerAndAtTheItem()
    {
        var g = new WeldGate();
        for (int i = 0; i < 60; i++)
            g.Update(0.5f, 0.5f, 0.02f);
        // Arm caught up, but the free item is stuck elsewhere: stays free (a rejoin would snap the hand onto it).
        for (int i = 0; i < 10; i++)
            Assert.True(g.Update(0.02f, 0.3f, 0.02f));
        // Between rejoin and release, only just arrived: stays free for now.
        for (int i = 0; i < 10; i++)
            Assert.True(g.Update(0.1f, 0.02f, 0.02f));
        bool released = true;
        for (int i = 0; i < 10; i++)
            released = g.Update(0.02f, 0.02f, 0.02f);
        Assert.False(released);
    }

    /// <summary>Lets the weld go: the arm stuck 0.5 m off for over a second.</summary>
    private static WeldGate ReleasedGate()
    {
        var g = new WeldGate();
        for (int i = 0; i < 60; i++)
            g.Update(0.5f, 0.5f, 0.02f);
        Assert.True(g.Released);
        return g;
    }

    [Fact]
    public void AnArmOutOfReachThatStopsShortRejoinsOnceItSettles()
    {
        // Live run of 0e8ad7e: the controller held 0.75 m from the shoulder (the arm 0.15 m short), the weld let go
        // against a wall, and the free hand settled 0.3 m off its controller with the passport there: 0.15 m past the
        // shortfall, between rejoin and release. A welded hand there kept its weld, yet the free one stayed free 22 s.
        var g = ReleasedGate();
        bool released = true;
        for (int i = 0; i < 25 && released; i++)
            released = g.Update(0.3f, 0.3f, 0.02f, shortfall: 0.15f);
        Assert.False(released);
    }

    [Fact]
    public void AHandStillClosingInRejoinsOnceItArrives()
    {
        // Coming back at 0.1 m/s: not settled while it closes in; rejoins once within Rejoin.
        var g = ReleasedGate();
        float lag = 0.19f;
        while (lag >= 0.1f)
        {
            Assert.True(g.Update(lag, lag, 0.02f));
            lag -= 0.002f;
        }
        bool released = true;
        for (int i = 0; i < 10; i++)
            released = g.Update(lag, lag, 0.02f);
        Assert.False(released);
    }

    [Fact]
    public void AnArmSettledPastTheReleaseStaysFree()
    {
        var g = ReleasedGate();
        for (int i = 0; i < 100; i++)
            Assert.True(g.Update(0.25f, 0.25f, 0.02f));
    }

    [Theory]
    [InlineData(0.1f, false)]
    [InlineData(0.29f, false)]
    [InlineData(0.31f, true)]
    [InlineData(1f, true)]
    public void AFarFreeItemSnapsToItsPlace(float gap, bool snap) =>
        Assert.Equal(snap, ItemFollow.Snaps(gap));

    [Fact]
    public void FollowClosesMostOfTheGapEachTick()
    {
        var v = ItemFollow.Velocity(Vector3.Zero, new Vector3(0f, -0.5f, 0f), Vector3.Zero, 0.02f);
        float moved = -v.Y * 0.02f;
        Assert.InRange(moved, 0.1f, 0.5f);
    }

    [Fact]
    public void FollowCarriesTheHandsOwnSpeed()
    {
        // On target, moving with the hand: keeps the hand's velocity, no lag build-up.
        var hand = new Vector3(1f, 0f, 0f);
        var v = ItemFollow.Velocity(Vector3.Zero, Vector3.Zero, hand, 0.02f);
        Assert.Equal(hand, v);
    }

    [Fact]
    public void FollowSpeedIsCapped() =>
        Assert.True(
            ItemFollow
                .Velocity(Vector3.Zero, new Vector3(100f, 0f, 0f), Vector3.Zero, 0.02f)
                .Length()
                <= ItemFollow.MaxSpeed + 1e-3f
        );

    [Theory]
    [InlineData(0.38f, 0.02f)] // F2: a 45 degree snap turn with the arm 0.5 m out, at 50 Hz
    [InlineData(0.31f, 0.02f)]
    [InlineData(1.5f, 0.01f)] // a recentre
    [InlineData(0.29f, 0.01f)] // under SnapGap but past MaxSpeed
    public void ASnapAfterAJumpLeavesTheItemAtMostOneCappedStepPastItsPlace(float jump, float dt)
    {
        // The target jumped by `jump` in one tick, so the hand's velocity reads jump/dt; the snap puts the item on it.
        var v = ItemFollow.SnapVelocity(new Vector3(jump / dt, 0f, 0f), dt);
        Assert.True(
            v.Length() * dt <= ItemFollow.MaxSpeed * dt + 1e-5f,
            $"{v.Length() * dt} m past its place"
        );
        Assert.True(v.Length() * dt < jump, "the jump is carried on as velocity");
    }

    [Fact]
    public void ASnapKeepsTheHandsOwnMotion()
    {
        var hand = new Vector3(2f, 0f, -1f);
        Assert.Equal(hand, ItemFollow.SnapVelocity(hand, 0.02f));
    }

    [Fact]
    public void SpinTurnsTowardTheTargetRotation()
    {
        var target = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f);
        var w = ItemFollow.Spin(Quaternion.Identity, target, 0.02f);
        Assert.True(w.Y > 0f);
        Assert.InRange(w.Y * 0.02f, 0.05f, 0.5f);
    }

    static bool Finite(Vector3 v) =>
        float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    [Theory]
    [InlineData(0.5f)]
    [InlineData(2.5f)]
    [InlineData(-3f)]
    public void SpinIsTheSameForEitherSignOfTheTarget(float angle)
    {
        // q and -q are one rotation: the spin takes the short way to it either way.
        var from = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.3f);
        var target = Quaternion.CreateFromAxisAngle(
            Vector3.Normalize(new Vector3(1f, 2f, 0.5f)),
            angle
        );
        var a = ItemFollow.Spin(from, target, 0.02f);
        var b = ItemFollow.Spin(from, Quaternion.Negate(target), 0.02f);
        var c = ItemFollow.Spin(Quaternion.Negate(from), target, 0.02f);
        TestUtil.Near(a, b);
        TestUtil.Near(a, c);
        // Never the long way: one tick turns no more than the angle between them.
        Assert.True(
            a.Length() * 0.02f <= TestUtil.AngleDeg(from, target) * MathF.PI / 180f + 1e-3f
        );
    }

    [Fact]
    public void SpinIsZeroOnTheTarget()
    {
        var q = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1.2f);
        Assert.Equal(
            Vector3.Zero,
            ItemFollow.Spin(Quaternion.Identity, Quaternion.Identity, 0.02f)
        );
        Assert.Equal(Vector3.Zero, ItemFollow.Spin(q, q, 0.02f));
        Assert.Equal(Vector3.Zero, ItemFollow.Spin(q, Quaternion.Negate(q), 0.02f));
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-0.02f)]
    public void SpinAndFollowWithoutATickStayFiniteAndBounded(float dt)
    {
        var target = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f);
        var w = ItemFollow.Spin(Quaternion.Identity, target, dt);
        Assert.True(Finite(w));
        Assert.True(w.Y > 0f && w.Length() <= ItemFollow.MaxSpin + 1e-3f);
        var v = ItemFollow.Velocity(Vector3.Zero, Vector3.UnitX, Vector3.Zero, dt);
        Assert.True(Finite(v));
        Assert.True(v.X > 0f && v.Length() <= ItemFollow.MaxSpeed + 1e-3f);
    }

    // Vanilla drags the held item like a body part (CharacterItems.AddDrag, velocity x0.85 a tick) and pushes it with
    // the walk's own force (CharacterItems.AddMovementForce). Carried by a tracked hand it only damps its motion
    // against the body: a walk carries it, a body stopped by a wall never pushes it into the hand.

    [Fact]
    public void BodyDragLeavesAnItemRidingAWalkingBodyAtItsSpeed()
    {
        var walk = new Vector3(0f, 0f, 2.6f);
        var v = walk;
        for (int i = 0; i < 180; i++)
            v = ItemFollow.BodyDrag(v, walk, 0.85f);
        Assert.Equal(walk, v);
    }

    [Fact]
    public void BodyDragDampsOnlyTheMotionAgainstTheBody()
    {
        var body = new Vector3(2f, 0f, 0f);
        var v = ItemFollow.BodyDrag(new Vector3(3f, 0f, 1f), body, 0.85f);
        Assert.Equal(2.85f, v.X, 4);
        Assert.Equal(0.85f, v.Z, 4);
    }

    [Fact]
    public void BodyDragOfAStillBodyIsVanillasDrag()
    {
        var v = ItemFollow.BodyDrag(new Vector3(1f, -2f, 0.5f), Vector3.Zero, 0.85f);
        Assert.Equal(new Vector3(0.85f, -1.7f, 0.425f), v);
    }

    [Fact]
    public void LetGoReleasesAFreshWeld()
    {
        var g = new WeldGate();
        g.LetGo();
        Assert.True(g.Released);
    }

    [Fact]
    public void ALetGoItemRejoinsOnceItHasArrived()
    {
        // #230: the hand change hands the item to the free carry; the rejoin rules weld it once it is on the hand.
        var g = new WeldGate();
        g.LetGo();
        for (int i = 0; i < 3; i++)
            Assert.True(g.Update(0.05f, 0.05f, 0.02f));
        g.Update(0.05f, 0.05f, 0.02f);
        Assert.False(g.Update(0.05f, 0.05f, 0.02f));
    }

    [Fact]
    public void ALetGoItemStillOnItsWayStaysFree()
    {
        var g = new WeldGate();
        g.LetGo();
        for (int i = 0; i < 60; i++)
            Assert.True(g.Update(0.05f, 0.5f, 0.02f));
    }

    [Fact]
    public void TheWeldAfterALetGoSettles()
    {
        var g = new WeldGate();
        g.LetGo();
        for (int i = 0; i < 5; i++)
            g.Update(0.05f, 0.05f, 0.02f);
        Assert.False(g.Released);
        for (int i = 0; i < 20; i++)
            Assert.False(g.Update(0.5f, 0f, 0.02f));
    }

    [Fact]
    public void LetGoClearsAPartlyRunReleaseTimer()
    {
        var g = new WeldGate();
        for (int i = 0; i < 10; i++)
            Assert.False(g.Update(0.5f, 0f, 0.02f));
        g.LetGo();
        for (int i = 0; i < 3; i++)
            Assert.True(g.Update(0.05f, 0.05f, 0.02f));
    }

    [Fact]
    public void LetGoEveryOtherTickKeepsTheItemFree()
    {
        // vr.509 holds the item free this way, as a probe gap did in #206.
        var g = new WeldGate();
        for (int i = 0; i < 60; i++)
        {
            if (i % 2 == 0)
                g.LetGo();
            Assert.True(g.Update(0.05f, 0.05f, 0.02f));
        }
    }

    [Fact]
    public void APackOnItsStrapNeverRidesTheHandWeld()
    {
        // #257, vr.594: a 50 kg pack welded by its top strap sat 0.43-0.69 m and 30-38 degrees off its hold.
        Assert.True(ItemFollow.RidesFree(local: true, strap: true));
    }

    [Fact]
    public void AnyOtherLocalItemIsLeftToTheWeldGate()
    {
        Assert.False(ItemFollow.RidesFree(local: true, strap: false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APeersCopyAlwaysRidesFree(bool strap)
    {
        Assert.True(ItemFollow.RidesFree(local: false, strap));
    }

    // A held-back item, local or a peer's copy, leaves the world's hold through its clear, reachable place (#295).

    [Fact]
    public void ProbeHalfShrinksEachSideByTheSkin()
    {
        var half = ItemFollow.ProbeHalf(new Vector3(0.25f, 0.025f, 0.025f));
        Assert.Equal(0.24f, half.X, 5);
        Assert.Equal(0.015f, half.Y, 5);
        Assert.Equal(0.015f, half.Z, 5);
    }

    [Fact]
    public void ProbeHalfNeverCollapses()
    {
        var half = ItemFollow.ProbeHalf(new Vector3(0.003f, 0.2f, 0.004f));
        Assert.Equal(0.005f, half.X, 5);
        Assert.Equal(0.19f, half.Y, 5);
        Assert.Equal(0.005f, half.Z, 5);
    }

    [Fact]
    public void AWarpedItemSnapsUnguarded()
    {
        Assert.Equal(
            ItemFollow.SnapProbe.Unguarded,
            ItemFollow.SnapAsks(
                0.5f,
                warped: true,
                itemBlocked: true,
                stuck: false,
                placeBlocked: true,
                pastKeep: false
            )
        );
        Assert.Equal(
            ItemFollow.SnapProbe.None,
            ItemFollow.SnapAsks(
                ItemFollow.SnapGap,
                warped: true,
                itemBlocked: true,
                stuck: false,
                placeBlocked: true,
                pastKeep: false
            )
        );
    }

    [Fact]
    public void APeersCopyIsGuardedLikeALocalItem()
    {
        // #295 gap 4: a peer's copy snapped unguarded into whatever lay between.
        Assert.Equal(
            ItemFollow.SnapProbe.Way,
            ItemFollow.SnapAsks(
                0.5f,
                warped: false,
                itemBlocked: false,
                stuck: false,
                placeBlocked: false,
                pastKeep: false
            )
        );
        Assert.Equal(
            ItemFollow.SnapProbe.None,
            ItemFollow.SnapAsks(
                0.5f,
                warped: false,
                itemBlocked: true,
                stuck: ItemFollow.Stuck(inside: false, ridesFree: true, room: 0.02f),
                placeBlocked: false,
                pastKeep: false
            )
        );
    }

    [Fact]
    public void AWeldedItemPressedOnAWallStaysWelded()
    {
        // vr.246 (b29): the weld pressed the apple into a wall, room 0 read as in the map, and it jumped off its weld.
        Assert.False(ItemFollow.Stuck(inside: false, ridesFree: false, room: 0f));
        Assert.Equal(
            ItemFollow.SnapProbe.None,
            ItemFollow.SnapAsks(
                0.15f,
                warped: false,
                itemBlocked: true,
                stuck: false,
                placeBlocked: false,
                pastKeep: false
            )
        );
    }

    [Fact]
    public void ATorchPulledIntoASlabNeverJumpsAcrossIt()
    {
        // #295 case 4 (b29): a torch dragged into a slab above its centre was put on its place past the slab.
        Assert.False(ItemFollow.Stuck(inside: false, ridesFree: false, room: 0f));
        Assert.Equal(
            ItemFollow.SnapProbe.None,
            ItemFollow.SnapAsks(
                0.25f,
                warped: false,
                itemBlocked: true,
                stuck: false,
                placeBlocked: false,
                pastKeep: false
            )
        );
    }

    [Fact]
    public void AnItemInsideAClosedPropIsStuckWhateverItsRoom()
    {
        // #295 gap 1: pressed on the prop's inner face, its only way out is its place.
        Assert.True(ItemFollow.Stuck(inside: true, ridesFree: false, room: 0f));
        Assert.True(ItemFollow.Stuck(inside: true, ridesFree: false, room: 0.2f));
        Assert.Equal(
            ItemFollow.SnapProbe.Place,
            ItemFollow.SnapAsks(
                0.15f,
                warped: false,
                itemBlocked: true,
                stuck: true,
                placeBlocked: false,
                pastKeep: false
            )
        );
    }

    [Fact]
    public void AnItemWithNoGateInTheMapIsStuck()
    {
        // A strap pack (#257) or a peer's copy (#295 gap 4) has no weld gate to bring it out of a rock.
        Assert.True(ItemFollow.Stuck(inside: false, ridesFree: true, room: 0f));
        Assert.False(ItemFollow.Stuck(inside: false, ridesFree: true, room: 0.05f));
        Assert.False(
            ItemFollow.Stuck(inside: false, ridesFree: true, room: float.PositiveInfinity)
        );
    }

    [Fact]
    public void AWarpLandsTheHeldItemUntilAProbeSeesItClear()
    {
        // #295 b41 g1: a warp moves the held item with its colliders off and drops it wherever it lands.
        Assert.True(
            ItemFollow.WarpLanded(landed: false, warped: true, seenClear: true, sinceWarp: 1f)
        );
        Assert.True(
            ItemFollow.WarpLanded(landed: true, warped: false, seenClear: false, sinceWarp: 1f)
        );
        Assert.False(
            ItemFollow.WarpLanded(landed: true, warped: false, seenClear: true, sinceWarp: 1f)
        );
        Assert.False(
            ItemFollow.WarpLanded(landed: false, warped: false, seenClear: false, sinceWarp: 1f)
        );
        Assert.False(
            ItemFollow.WarpLanded(landed: false, warped: false, seenClear: true, sinceWarp: 1f)
        );
        // Never seen clear (a Glider whose own pose lies in the ground): the latch still goes after its time.
        Assert.True(
            ItemFollow.WarpLanded(
                landed: true,
                warped: false,
                seenClear: false,
                sinceWarp: ItemFollow.WarpLandedFor - 0.1f
            )
        );
        Assert.False(
            ItemFollow.WarpLanded(
                landed: true,
                warped: false,
                seenClear: false,
                sinceWarp: ItemFollow.WarpLandedFor
            )
        );
    }

    [Fact]
    public void AWarpLandedItemIsSeenClearOnlyFreeAndOutOfTheMap()
    {
        // #295 b46 w6, b47 rc3: held back at any room (behind the shell, or pressed on a face its box starts in) is
        // not clear, so the latch stays and the item still leaves through its place.
        Assert.False(ItemFollow.WarpSeenClear(itemBlocked: true, boxInMap: false));
        Assert.False(ItemFollow.WarpSeenClear(itemBlocked: true, boxInMap: true));
        // b47 rc2 9924: through the shell's two faces, read not held back (its own shape test missed the shell) while
        // its box still starts in it.
        Assert.False(ItemFollow.WarpSeenClear(itemBlocked: false, boxInMap: true));
        Assert.True(ItemFollow.WarpSeenClear(itemBlocked: false, boxInMap: false));
        Assert.True(
            ItemFollow.WarpLanded(
                landed: true,
                warped: false,
                seenClear: ItemFollow.WarpSeenClear(itemBlocked: true, boxInMap: false),
                sinceWarp: 1.2f
            )
        );
    }

    [Fact]
    public void AWarpLandedItemWhoseBoxIsInTheMapIsHeldBackAndLeavesThroughItsPlace()
    {
        // #295 b48 rc3: through the shell's two faces, its own-shape test and sweep read only a graze (not held back),
        // the latch still on: held back, so it is shut in and takes its clear place.
        bool heldBack = ItemFollow.WarpHeldBack(itemBlocked: false, landed: true, boxInMap: true);
        Assert.True(heldBack);
        Assert.Equal(
            ItemFollow.SnapProbe.Place,
            ItemFollow.SnapAsks(
                0.2f,
                warped: false,
                itemBlocked: heldBack,
                stuck: true,
                placeBlocked: false,
                pastKeep: false
            )
        );
        // Its place shut off from the shoulder (#124): it stays.
        Assert.Equal(
            ItemFollow.SnapProbe.None,
            ItemFollow.SnapAsks(
                0.2f,
                warped: false,
                itemBlocked: heldBack,
                stuck: true,
                placeBlocked: true,
                pastKeep: false
            )
        );
        // Without the latch a box in the map is only grazed (vr.246's apple on a wall): not held back.
        Assert.False(ItemFollow.WarpHeldBack(itemBlocked: false, landed: false, boxInMap: true));
        Assert.False(ItemFollow.WarpHeldBack(itemBlocked: false, landed: true, boxInMap: false));
        Assert.True(ItemFollow.WarpHeldBack(itemBlocked: true, landed: false, boxInMap: false));
    }

    [Fact]
    public void AnItemAWarpLandedIsProbedWithItsHandOnItsController()
    {
        // #295: the warp moved the hand with the item, so no lag ever asks.
        var g = new WeldGate();
        Assert.True(g.ProbesHeldBack(0f, equipSettled: true, landed: true));
        Assert.False(g.ProbesHeldBack(0f, equipSettled: false, landed: true));
        Assert.False(g.ProbesHeldBack(0f, equipSettled: true));
    }

    [Fact]
    public void AnItemAWarpLeftInAPropGoesToItsClearPlaceOnlyAfterTheWindow()
    {
        // #295: a landed item counts as inside; in the warp window its place is stale, so it waits.
        Assert.True(ItemFollow.Stuck(inside: true, ridesFree: false, room: 0.2f));
        Assert.Equal(
            ItemFollow.SnapProbe.Place,
            ItemFollow.SnapAsks(
                0.15f,
                warped: false,
                itemBlocked: true,
                stuck: true,
                placeBlocked: false,
                pastKeep: false
            )
        );
        Assert.Equal(
            ItemFollow.SnapProbe.None,
            ItemFollow.SnapAsks(
                0.15f,
                warped: false,
                itemBlocked: true,
                stuck: true,
                placeBlocked: true,
                pastKeep: false
            )
        );
        Assert.Equal(
            ItemFollow.SnapProbe.None,
            ItemFollow.SnapAsks(
                0.15f,
                warped: true,
                itemBlocked: true,
                stuck: true,
                placeBlocked: false,
                pastKeep: false
            )
        );
    }

    [Theory]
    [InlineData(0.1f)]
    [InlineData(0.5f)]
    public void AStuckItemGoesToItsClearPlaceAtAnyGap(float gap)
    {
        // #295 gap 1: an item inside a prop gets no velocity at room 0 and would press on its inner face for good.
        Assert.Equal(
            ItemFollow.SnapProbe.Place,
            ItemFollow.SnapAsks(
                gap,
                warped: false,
                itemBlocked: true,
                stuck: true,
                placeBlocked: false,
                pastKeep: false
            )
        );
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnItemWhosePlaceIsShutNeverJumps(bool stuck)
    {
        // The far side of a fence or a rock fin is clear (#124); unbounded room is another player's body (#119).
        Assert.Equal(
            ItemFollow.SnapProbe.None,
            ItemFollow.SnapAsks(
                0.5f,
                warped: false,
                itemBlocked: true,
                stuck,
                placeBlocked: true,
                pastKeep: true
            )
        );
    }

    [Fact]
    public void AHeldBackItemPastTheKeepLimitWithAClearWayGoesToItsPlace()
    {
        // #295 gap 6: it rested at the wall, and the gate's rejoin pulled the hand onto it in a loop.
        Assert.Equal(
            ItemFollow.SnapProbe.Place,
            ItemFollow.SnapAsks(
                0.75f,
                warped: false,
                itemBlocked: true,
                stuck: false,
                placeBlocked: false,
                pastKeep: true
            )
        );
    }

    [Fact]
    public void AHeldBackItemWithinTheKeepLimitStaysForItsGate()
    {
        Assert.Equal(
            ItemFollow.SnapProbe.None,
            ItemFollow.SnapAsks(
                0.5f,
                warped: false,
                itemBlocked: true,
                stuck: false,
                placeBlocked: false,
                pastKeep: false
            )
        );
    }

    [Fact]
    public void ANearFreeItemWithAClearWayChases()
    {
        Assert.Equal(
            ItemFollow.SnapProbe.None,
            ItemFollow.SnapAsks(
                ItemFollow.SnapGap,
                warped: false,
                itemBlocked: false,
                stuck: false,
                placeBlocked: false,
                pastKeep: false
            )
        );
    }

    [Fact]
    public void AStrapPackStuckInTheMapAsksForItsPlaceOncePastTheSnapGap()
    {
        // Its centre in a rock (room 0) it gets no velocity, and no gate welds it to an arm that brings it away.
        Assert.Equal(
            ItemFollow.SnapProbe.Place,
            ItemFollow.SnapAsks(
                0.5f,
                warped: false,
                itemBlocked: true,
                stuck: ItemFollow.Stuck(inside: false, ridesFree: true, room: 0f),
                placeBlocked: false,
                pastKeep: false
            )
        );
    }

    [Theory]
    [InlineData(0.02f)]
    [InlineData(float.PositiveInfinity)]
    public void AStrapPackPressedOnAWallOrAFriendNeverJumpsThrough(float room)
    {
        // Room left along the sweep is a wall ahead (#206); unbounded room is another player's body (#119).
        Assert.Equal(
            ItemFollow.SnapProbe.None,
            ItemFollow.SnapAsks(
                0.5f,
                warped: false,
                itemBlocked: true,
                stuck: ItemFollow.Stuck(inside: false, ridesFree: true, room),
                placeBlocked: false,
                pastKeep: false
            )
        );
    }

    [Fact]
    public void AFreeItemWithNothingInItsWayAsksOnlyForTheWay()
    {
        Assert.Equal(
            ItemFollow.SnapProbe.Way,
            ItemFollow.SnapAsks(
                0.5f,
                warped: false,
                itemBlocked: false,
                stuck: false,
                placeBlocked: false,
                pastKeep: false
            )
        );
    }

    [Fact]
    public void AStrapPackFlushOnAThinWallNeverJumpsToItsFarSide()
    {
        // Touching a wall can read room 0, and the far side of a fence or a rock fin is clear: only the line between
        // the shoulder and the place tells it from a pack in a rock.
        Assert.Equal(
            ItemFollow.SnapProbe.None,
            ItemFollow.SnapAsks(
                0.5f,
                warped: false,
                itemBlocked: true,
                stuck: true,
                placeBlocked: true,
                pastKeep: false
            )
        );
    }

    [Fact]
    public void AStrapPackTheWorldHoldsBackShowsTheGhostThoughItRidesFree()
    {
        Assert.True(ItemFollow.ArmHeldBack(itemBlocked: true, free: true, strap: true));
    }

    [Fact]
    public void AnyOtherFreeItemHeldBackLeavesTheArmAlone()
    {
        Assert.False(ItemFollow.ArmHeldBack(itemBlocked: true, free: true, strap: false));
        Assert.True(ItemFollow.ArmHeldBack(itemBlocked: true, free: false, strap: false));
        Assert.False(ItemFollow.ArmHeldBack(itemBlocked: false, free: true, strap: true));
    }

    [Fact]
    public void APackLeftToTheGameWeldAtAnEquipPassesTheBodyFromItsAttach()
    {
        // The arms still blending back: the carry frees it a tick later, inside its holder's legs.
        Assert.True(
            ItemFollow.PassesBodyAtAttach(localPack: true, handCarries: true, handBack: false)
        );
    }

    [Fact]
    public void APackEquippedWithItsHandOutOfTrackingMeetsTheBodyAsInFlatPlay()
    {
        // No carry takes it until the hand is back: the game's weld would hold it through its holder meanwhile.
        Assert.False(
            ItemFollow.PassesBodyAtAttach(localPack: true, handCarries: false, handBack: false)
        );
    }

    [Fact]
    public void APackHandedBackToTheGameWeldMeetsItsHoldersBodyAgain()
    {
        // A fall or a pass-out with the hand still tracked: the game holds it as in flat play.
        Assert.False(
            ItemFollow.PassesBodyAtAttach(localPack: true, handCarries: true, handBack: true)
        );
    }

    [Fact]
    public void AnyOtherItemTheGameWeldsWaitsForItsEquipToSettle()
    {
        Assert.False(
            ItemFollow.PassesBodyAtAttach(localPack: false, handCarries: true, handBack: false)
        );
        Assert.False(ItemFollow.PassesBodyFree(equipSettled: false, fromGameWeld: false));
        Assert.True(ItemFollow.PassesBodyFree(equipSettled: true, fromGameWeld: false));
    }

    [Fact]
    public void AnItemFreedFromTheGameWeldPassesTheBodyAtOnce()
    {
        // The game's weld means its attach has run and the colliders are on: a pack whose hand came back inside the
        // equip's settle rode free in its holder's legs until the settle ended.
        Assert.True(ItemFollow.PassesBodyFree(equipSettled: false, fromGameWeld: true));
    }

    [Fact]
    public void AStrapPackPassesTheBodyFromItsEquipOn()
    {
        // #317: the Jetpack's held collider came on mid-equip, in its holder's torso.
        Assert.True(
            ItemFollow.PassesBodyFree(equipSettled: false, fromGameWeld: false, strapPack: true)
        );
    }

    [Fact]
    public void AStrapPackWhoseHoldingHandIsLostRidesTheGamesHoldFree()
    {
        // The other arm is still tracked: the game's two-hand weld would tie it to 50 kg held where the game holds it,
        // and the hip went 0.44 m at 2 m/s around such a weld (vr.594b).
        Assert.True(
            ItemFollow.RidesGameHold(localStrap: true, armsCarry: true, handTracked: false)
        );
    }

    [Fact]
    public void AStrapPackInATrackedHandRidesItsStrapPose()
    {
        Assert.False(
            ItemFollow.RidesGameHold(localStrap: true, armsCarry: true, handTracked: true)
        );
    }

    [Fact]
    public void AStrapPackWithTheArmsLetGoGoesBackToTheGamesWeld()
    {
        // A fall, a pass-out, an emote, a stale pose: no tracked arm is left to pull on that weld.
        Assert.False(
            ItemFollow.RidesGameHold(localStrap: true, armsCarry: false, handTracked: false)
        );
        Assert.False(
            ItemFollow.RidesGameHold(localStrap: true, armsCarry: false, handTracked: true)
        );
    }

    [Fact]
    public void AnyOtherItemWithItsHandLostKeepsItsWeld()
    {
        Assert.False(
            ItemFollow.RidesGameHold(localStrap: false, armsCarry: true, handTracked: false)
        );
    }

    [Fact]
    public void AGateLeftReleasedByTheLastItemNeverWeldsTheNext()
    {
        // A pack dropped with its hand out of tracking left the gate released; the next item's equip ran four
        // ticks with its colliders off, and a weld or hand-back there lost its body pass (#257, the #230 class).
        Assert.False(ItemFollow.GoesBackToAWeld(free: true, carried: false));
    }

    [Fact]
    public void TheItemTheCarryHadFreeGoesBackToAWeld()
    {
        Assert.True(ItemFollow.GoesBackToAWeld(free: true, carried: true));
        Assert.False(ItemFollow.GoesBackToAWeld(free: false, carried: true));
    }

    [Theory]
    [InlineData(0f, false, true)]
    [InlineData(0.5f, false, false)]
    [InlineData(1f, false, false)]
    [InlineData(0f, true, false)]
    public void ARocketRideGoesToTheGamesHoldOnceTheArmsAreLetGo(
        float armWeight,
        bool onGameWeld,
        bool expected
    )
    {
        // Not under half-driven arms (the #230 class), and once: never again on the game's own weld (#250).
        Assert.Equal(expected, ItemFollow.RideGoesToGameHold(armWeight, onGameWeld));
    }

    [Theory]
    [InlineData(true, 0f, false, true, true)]
    [InlineData(true, 0f, true, true, false)]
    [InlineData(true, 0f, false, false, false)]
    [InlineData(true, 0.4f, false, true, false)]
    [InlineData(false, 0f, false, true, false)]
    [InlineData(false, 0f, true, false, false)]
    public void ARocketHandBackSeatsOnlyAStandingBodyInTheFuseWithTheArmsLetGo(
        bool ride,
        float armWeight,
        bool firing,
        bool controlled,
        bool expected
    )
    {
        // The snap stops a flying body, seats a limp one and seats half-driven arms onto the controllers' bend; only a
        // standing body in the fuse with the arms let go is seated (#250, the #230 class).
        Assert.Equal(expected, ItemFollow.SeatsBodyOnGameHold(ride, armWeight, firing, controlled));
    }

    [Theory]
    [InlineData(0.9f, 0.5f)]
    [InlineData(0.45f, 0.05f)]
    [InlineData(0.1f, -0.2f)]
    public void TheGamesHoldBacksOffAWallAsTheGameDoes(float hit, float reach)
    {
        // CharacterItems.cs:707-717: cast from 0.2 m behind the hip, held at max(hit, 0.2) - 0.4 along it.
        Assert.Equal(reach, ItemFollow.GameHoldReach(hit), 4);
    }

    // vr.594b (after11): the free carry took the pack from the game's weld at arms 0.12, mid-blend; breaking both joints
    // kicked the ragdoll to 2.2 m/s while the pack sat still on its target. It waits on the weld for the blend's end.

    [Theory]
    [InlineData(0.12f, false, true)]
    [InlineData(0.99f, false, true)]
    [InlineData(1f, false, false)]
    [InlineData(0.5f, true, false)]
    public void APackOnTheGameWeldWaitsForTheArmsToFinishBlending(
        float arms,
        bool free,
        bool waits
    ) => Assert.Equal(waits, ItemFollow.StrapWaitsOnWeld(strap: true, free, arms));

    [Fact]
    public void OnlyAStrapPackWaitsOnTheWeld() =>
        Assert.False(ItemFollow.StrapWaitsOnWeld(strap: false, free: false, arms: 0.5f));

    // #295 case 4: the probe box starts inside the slab, so the sweep sees no face; RoomAlong samples the item's own
    // shape along its way instead. 1D fakes: the item spans [along - depth, along], the slab [near, near + thick].

    private readonly struct SlabAhead(float depth, float near, float thick) : ItemFollow.IShapeProbe
    {
        public bool SinksAt(float along) =>
            MathF.Min(along - near, near + thick - (along - depth)) > ItemFollow.ProbeSkin;
    }

    private readonly struct Plane(float start, float slope) : ItemFollow.IShapeProbe
    {
        public bool SinksAt(float along) => start + along * slope > ItemFollow.ProbeSkin;
    }

    private readonly struct Seen(List<float> list) : ItemFollow.IShapeProbe
    {
        public bool SinksAt(float along)
        {
            list.Add(along);
            return false;
        }
    }

    [Fact]
    public void RoomAlong_AFaceTheItemIsPressedOn_HoldsItAtTheFace()
    {
        // b37: the torch 0.38 m short of its place with its front on the slab; it holds there, a skin of room.
        var probe = new SlabAhead(0.12f, 0f, 0.03f);
        Assert.Equal(ItemFollow.ProbeSkin, ItemFollow.RoomAlong(0.38f, ref probe), 5);
    }

    [Fact]
    public void RoomAlong_ASlabFartherOn_GivesTheRoomUpToIt()
    {
        // A slab 0.2 m ahead: the item may move up to it, within one sample.
        var probe = new SlabAhead(0.12f, 0.2f, 0.03f);
        Assert.InRange(
            ItemFollow.RoomAlong(0.38f, ref probe),
            0.2f - ItemFollow.ShapeStep,
            0.2f + ItemFollow.ProbeSkin
        );
    }

    [Fact]
    public void RoomAlong_NeverStepsOverAThinSlab()
    {
        // A 0.02 m item and a 0.03 m slab (0.05 m together, over the 0.04 m bound) anywhere on the way, short or long.
        foreach (float dist in new[] { 0.31f, 0.5f, 1.28f })
        {
            for (int i = 0; i * 0.001f <= dist - 0.04f; i++)
            {
                float near = i * 0.001f;
                var probe = new SlabAhead(0.02f, near, 0.03f);
                float room = ItemFollow.RoomAlong(dist, ref probe);
                Assert.True(
                    room <= near + ItemFollow.ProbeSkin + 1e-5f,
                    $"dist {dist} near {near} room {room}"
                );
            }
        }
    }

    [Fact]
    public void RoomAlong_PullingAwayFromAFaceBehind_IsClear()
    {
        // The slab overlaps the item's back by 0.005 m: moving away never sinks it, so nothing holds it.
        var probe = new SlabAhead(0.12f, -0.145f, 0.03f);
        Assert.Equal(float.PositiveInfinity, ItemFollow.RoomAlong(0.38f, ref probe));
    }

    [Fact]
    public void RoomAlong_SlidingAlongAFace_IsClear()
    {
        // Cases 5 and 8: an item grazing a wall it slides along stays free.
        var probe = new Plane(0.009f, 0f);
        Assert.Equal(float.PositiveInfinity, ItemFollow.RoomAlong(0.5f, ref probe));
    }

    [Fact]
    public void RoomAlong_PressedDeeperIntoAWall_HoldsAtOnce()
    {
        // A way that goes straight into the wall it grazes sinks at the first sample: a skin of room.
        var probe = new Plane(0.009f, 1f);
        Assert.Equal(ItemFollow.ProbeSkin, ItemFollow.RoomAlong(0.1f, ref probe), 5);
    }

    [Fact]
    public void RoomAlong_SamplesEveryStepToThePlace_AtMostTheCap()
    {
        // Every ShapeStep up to the place, the last on it; a long way spreads out at the cap; no way, no sample.
        var seen = new List<float>();
        var probe = new Seen(seen);
        Assert.Equal(float.PositiveInfinity, ItemFollow.RoomAlong(0.31f, ref probe));
        Assert.Equal(16, seen.Count);
        Assert.Equal(0.31f, seen[^1], 1e-6f);
        for (int i = 1; i < seen.Count; i++)
            Assert.True(seen[i] - seen[i - 1] <= ItemFollow.ShapeStep + 1e-6f);

        seen.Clear();
        ItemFollow.RoomAlong(5f, ref probe);
        Assert.Equal(ItemFollow.MaxShapeSamples, seen.Count);

        seen.Clear();
        Assert.Equal(float.PositiveInfinity, ItemFollow.RoomAlong(0f, ref probe));
        Assert.Equal(float.PositiveInfinity, ItemFollow.RoomAlong(-1f, ref probe));
        Assert.Empty(seen);
    }

    private static int TicksToCaught(
        TakenItem t,
        float gap,
        bool settled = true,
        bool blocked = true,
        bool byBody = false
    )
    {
        for (int i = 1; i <= 100; i++)
        {
            if (t.Update(settled, blocked, byBody, gap, 0.02f))
                return i;
        }
        return -1;
    }

    [Fact]
    public void ATakenItemTheWorldHoldsBack_IsCaughtWithinItsHold()
    {
        // #383: the rope shooter 0.88 m from its place in the suitcase.
        var t = new TakenItem();
        t.Taken();
        Assert.InRange(TicksToCaught(t, 0.88f) * 0.02f, 0.28f, 0.34f);
    }

    [Fact]
    public void AnItemThatWasAtTheHand_IsNeverCaught()
    {
        // #17, vr.246: the player presses it on the wall from then on, however far the hand goes.
        var t = new TakenItem();
        t.Taken();
        Assert.False(t.Update(true, true, false, TakenItem.Arrived, 0.02f));
        Assert.Equal(-1, TicksToCaught(t, 0.9f));
    }

    [Fact]
    public void ATakenItemOnAClearWay_FollowsItsHand()
    {
        var t = new TakenItem();
        t.Taken();
        Assert.Equal(-1, TicksToCaught(t, 0.9f, blocked: false));
        // And is caught by what it meets there, a clear read or two between the case and its lid included.
        bool caught = false;
        for (int i = 0; i < 40; i++)
            caught |= t.Update(true, i % 4 != 0, false, 0.9f, 0.02f);
        Assert.True(caught);
    }

    [Fact]
    public void ATakenItem_WaitsForItsEquip_AndAnotherPlayersBody()
    {
        var t = new TakenItem();
        t.Taken();
        Assert.Equal(-1, TicksToCaught(t, 0.9f, settled: false, blocked: false));
        Assert.Equal(-1, TicksToCaught(t, 0.9f, byBody: true));
        // Pressed a little off its place it stays on the weld, and comes once the hand has gone on.
        Assert.Equal(-1, TicksToCaught(t, ItemFollow.SnapGap));
        Assert.True(t.Coming);
        Assert.True(TicksToCaught(t, 0.9f) > 1);
    }

    [Fact]
    public void ATakenItemPutShortOfItsPlace_IsNotCaughtAgain()
    {
        var t = new TakenItem();
        t.Taken();
        Assert.True(TicksToCaught(t, 0.9f) > 0);
        t.Done();
        Assert.Equal(-1, TicksToCaught(t, 0.5f));
        t.Taken();
        Assert.True(TicksToCaught(t, 0.9f) > 1);
    }

    [Fact]
    public void AnItemPutAwayFromItsHand_WaitsForTheHandBeforeItRejoins()
    {
        // Put 0.2 m short of its place in a post, which keeps it and shuts its place: the hand is still 0.7 m off it at
        // the case, and the rejoin would jerk it there after RejoinHold.
        var g = new WeldGate();
        g.LetGo(TakenItem.HandComes);
        for (float t = 0f; t < 0.2f; t += 0.02f)
            Assert.True(g.Update(0.8f, 0.7f, 0.02f, itemBlocked: true, placeBlocked: true));
        // The hand has come: the usual hold, no more.
        int ticks = 0;
        while (g.Update(0.25f, 0.1f, 0.02f, itemBlocked: true, placeBlocked: true))
            Assert.True(++ticks < 5);
        // One that never comes near (the arm goes to the controller past it) is not waited for longer than that.
        g.LetGo(TakenItem.HandComes);
        float waited = 0f;
        while (g.Update(0f, 0.35f, 0.02f, itemBlocked: true, placeBlocked: true))
            waited += 0.02f;
        Assert.InRange(waited, TakenItem.HandComes - 0.02f, TakenItem.HandComes + 0.12f);
        // Any other let-go rejoins as before.
        g.LetGo();
        ticks = 0;
        while (g.Update(0.3f, 0.35f, 0.02f, itemBlocked: true))
            Assert.True(++ticks < 5);
    }

    /// <summary>Open from <c>near</c> to <c>far</c> metres back, and counts what it was asked.</summary>
    private struct OpenBetween(float near, float far) : ItemFollow.IBackProbe
    {
        public int Asked;

        public bool OpenAt(float back)
        {
            Asked++;
            return back >= near && back <= far;
        }
    }

    [Fact]
    public void OpenBack_TakesThePlaceItself_WhenItIsOpen()
    {
        var probe = new OpenBetween(0f, 1f);
        Assert.Equal(0f, ItemFollow.OpenBack(0.88f, 1.35f, ref probe));
        Assert.Equal(1, probe.Asked);
    }

    [Fact]
    public void OpenBack_StopsOnTheNearSideOfWhatThePlaceLiesIn()
    {
        // #383: the place in the palm, the first clear spot 0.22 m toward the shoulder.
        var probe = new OpenBetween(0.22f, 1f);
        Assert.Equal(0.25f, ItemFollow.OpenBack(0.88f, 1.35f, ref probe), 4);
    }

    [Fact]
    public void OpenBack_OnlyWhereTheItemGetsClearlyNearer()
    {
        // 0.6 m off, a spot 0.35 m short brings it 0.25 m: it stays. Nor past the farthest step back or the shoulder.
        var probe = new OpenBetween(0.35f, 9f);
        Assert.Equal(-1f, ItemFollow.OpenBack(0.6f, 1.35f, ref probe));
        Assert.Equal(0.35f, ItemFollow.OpenBack(0.65f, 1.35f, ref probe), 4);
        var far = new OpenBetween(ItemFollow.BackMost + 0.01f, 9f);
        Assert.Equal(-1f, ItemFollow.OpenBack(5f, 5f, ref far));
        var past = new OpenBetween(0.15f, 9f);
        Assert.Equal(-1f, ItemFollow.OpenBack(2f, 0.4f, ref past));
        Assert.Equal(0.15f, ItemFollow.OpenBack(2f, 0.5f, ref past), 4);
        // An item held close to the shoulder still goes to its own place.
        var close = new OpenBetween(0f, 9f);
        Assert.Equal(0f, ItemFollow.OpenBack(2f, 0.2f, ref close));
        // At the hand already: not even the place is asked.
        var none = new OpenBetween(0f, 9f);
        Assert.Equal(-1f, ItemFollow.OpenBack(0.2f, 1f, ref none));
        Assert.Equal(0, none.Asked);
    }

    [Fact]
    public void OutOfTheMap_TakesTheFirstOpenSpotFromWhereTheItemLiesTowardTheShoulder()
    {
        // #393: the equip left the spike's blade in the wall 0.48 m short of its place; open from 0.70 m back.
        var probe = new OpenBetween(0.7f, 9f);
        Assert.Equal(0.7f, ItemFollow.OutOfTheMap(0.48f, 1.35f, ref probe), 4);
        // Never nearer its place than it lies: those spots are deeper in what it is in.
        var deeper = new OpenBetween(0f, 0.4f);
        Assert.Equal(-1f, ItemFollow.OutOfTheMap(0.48f, 1.35f, ref deeper));
        // Nor before the player's face.
        var face = new OpenBetween(1.1f, 9f);
        Assert.Equal(-1f, ItemFollow.OutOfTheMap(0.48f, 1.35f, ref face));
        var edge = new OpenBetween(1.05f, 9f);
        Assert.Equal(1.05f, ItemFollow.OutOfTheMap(0.48f, 1.35f, ref edge), 4);
        // Already past the shoulder's clearance: not asked at all.
        var none = new OpenBetween(0f, 9f);
        Assert.Equal(-1f, ItemFollow.OutOfTheMap(1.2f, 1.35f, ref none));
        Assert.Equal(0, none.Asked);
    }
}
