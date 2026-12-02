namespace PeakXR.Core.Tests;

/// <summary>The pointed pickup (#270): which loose item an open hand's aim arms, why a grip on it is refused, and
/// where the pointed grab sits among the grip rules.</summary>
public class PointPickTests
{
    const int A = 1;
    const int B = 2;

    static void Frame(
        ReachOutTracker t,
        float now,
        params (int id, float angle, bool ready)[] offers
    )
    {
        t.Begin();
        foreach (var o in offers)
            t.Offer(o.id, o.angle, o.ready);
        t.Step(1f, 1f, true, now);
    }

    [Fact]
    public void NearestWins_AfterTheDwell()
    {
        var t = PointPick.NewTracker();
        Frame(t, 0f, (A, 4f, true), (B, 9f, true));
        Assert.Equal(A, t.Friend);
        Assert.Equal(-1, t.ArmedFriend);
        Frame(t, PointPick.Dwell * 0.5f, (A, 4f, true), (B, 9f, true));
        Assert.Equal(-1, t.ArmedFriend);
        Frame(t, PointPick.Dwell, (A, 4f, true), (B, 9f, true));
        Assert.Equal(A, t.ArmedFriend);
    }

    [Fact]
    public void Switch_ToAClearlyNearerItem_KeepsTheOldArmedUntilItsDwell()
    {
        var t = PointPick.NewTracker();
        Frame(t, 0f, (A, 0f, true), (B, 4f, true));
        Frame(t, 0.2f, (A, 0f, true), (B, 4f, true));
        Assert.Equal(A, t.ArmedFriend);

        Frame(t, 0.3f, (A, 4f, true), (B, 0f, true));
        Assert.Equal(B, t.Friend);
        Assert.Equal(A, t.ArmedFriend);
        Frame(t, 0.3f + PointPick.Dwell * 0.5f, (A, 4f, true), (B, 0f, true));
        Assert.Equal(A, t.ArmedFriend);
        Frame(t, 0.3f + PointPick.Dwell + 0.01f, (A, 4f, true), (B, 0f, true));
        Assert.Equal(B, t.ArmedFriend);
    }

    [Fact]
    public void CloseNeighbours_NeverFlicker()
    {
        var t = PointPick.NewTracker();
        Frame(t, 0f, (A, 1.2f, true), (B, 1.8f, true));
        Frame(t, 0.2f, (A, 1.2f, true), (B, 1.8f, true));
        Assert.Equal(A, t.ArmedFriend);
        for (int i = 0; i < 120; i++)
        {
            float now = 0.2f + (i + 1) / 90f;
            if (i % 2 == 0)
                Frame(t, now, (A, 1.8f, true), (B, 1.2f, true));
            else
                Frame(t, now, (A, 1.2f, true), (B, 1.8f, true));
            Assert.Equal(A, t.ArmedFriend);
        }
    }

    [Fact]
    public void DefaultTracker_NeverSwitchesWhileTheCurrentHolds()
    {
        var t = new ReachOutTracker(
            PointPick.Acquire,
            PointPick.Hold,
            PointPick.Dwell,
            PointPick.Grace
        );
        Frame(t, 0f, (A, 0f, true));
        Frame(t, 0.2f, (A, 4f, true), (B, 0f, true));
        Frame(t, 0.5f, (A, 4f, true), (B, 0f, true));
        Assert.Equal(A, t.Friend);
        Assert.Equal(A, t.ArmedFriend);
    }

    [Fact]
    public void ReadyBeatsRefused_RefusedArmsAlone()
    {
        var t = PointPick.NewTracker();
        Frame(t, 0f, (A, 1f, false), (B, 6f, true));
        Frame(t, 0.2f, (A, 1f, false), (B, 6f, true));
        Assert.Equal(B, t.ArmedFriend);

        var alone = PointPick.NewTracker();
        Frame(alone, 0f, (A, 1f, false));
        Frame(alone, 0.2f, (A, 1f, false));
        Assert.Equal(A, alone.ArmedFriend);
    }

    [Fact]
    public void Grace_KeepsTheArmedPickBriefly()
    {
        var t = PointPick.NewTracker();
        Frame(t, 0f, (A, 2f, true));
        Frame(t, 0.2f, (A, 2f, true));
        Assert.Equal(A, t.ArmedFriend);
        Frame(t, 0.3f);
        Assert.Equal(A, t.ArmedFriend);
        Frame(t, 0.3f + PointPick.Grace * 0.8f);
        Assert.Equal(A, t.ArmedFriend);
        Frame(t, 0.3f + PointPick.Grace + 0.05f);
        Assert.Equal(-1, t.ArmedFriend);
    }

    [Fact]
    public void Angle_ZeroOnTheRay_ElseFromTheAim()
    {
        var from = Vector3.Zero;
        var dir = Vector3.UnitZ;
        var target = new Vector3(1f, 0f, 1f);
        Assert.Equal(0f, PointPick.Angle(true, from, dir, target));
        Assert.Equal(45f, PointPick.Angle(false, from, dir, target), 3);
    }

    [Fact]
    public void Verdict_ReachThenSight()
    {
        Assert.Equal(DenyReason.None, PointPick.Verdict(2f, 2f, true));
        Assert.Equal(DenyReason.OutOfReach, PointPick.Verdict(2.01f, 2f, true));
        Assert.Equal(DenyReason.OutOfReach, PointPick.Verdict(2.01f, 2f, false));
        Assert.Equal(DenyReason.OutOfSight, PointPick.Verdict(1.5f, 2f, false));
    }

    [Fact]
    public void Reach_IsTheGamesSphereCastEnd()
    {
        Assert.Equal(3.625f, PointPick.Reach(2.5f, 0.75f), 4);
        Assert.Equal(2.75f, PointPick.Reach(2f, 0.5f), 4);
    }

    [Fact]
    public void Verdict_TakesUpToTheGamesCast()
    {
        float reach = PointPick.Reach(2.5f, 0.75f);
        Assert.Equal(DenyReason.None, PointPick.Verdict(3.0f, reach, true));
        Assert.Equal(DenyReason.OutOfReach, PointPick.Verdict(3.63f, reach, true));
    }

    [Fact]
    public void Search_KeepsATooFarBandPastTheReach()
    {
        Assert.Equal(5.125f, PointPick.Search(3.625f), 4);
        // An Apple's bounds sit 0.27 m nearer than its centre: past the reach, at least 1 m still says "Too far".
        foreach (float r in new[] { 2.5f, 2.75f, 3.625f })
            Assert.True(PointPick.Search(r) - 0.27f - r >= 1f);
    }

    [Fact]
    public void Offered_WhenEitherSees()
    {
        Assert.False(PointPick.Offered(false, false));
        Assert.True(PointPick.Offered(true, false));
        Assert.True(PointPick.Offered(false, true));
    }

    static GripContext Pointed() =>
        new()
        {
            PhysicalGrab = true,
            PhysicalClimb = true,
            PointedItem = true,
        };

    [Fact]
    public void Press_PointedItemOnTheGround_GrabsIt()
    {
        var c = Pointed();
        Assert.Equal(GripPressAction.GrabItem, GripIntent.OnPress(c));
        c.PointedItem = false;
        Assert.Equal(GripPressAction.Interact, GripIntent.OnPress(c));
    }

    [Fact]
    public void Press_ItemAtTheHand_StillGrabsIt()
    {
        var c = Pointed();
        c.Candidate = GrabCandidate.Item;
        Assert.Equal(GripPressAction.GrabItem, GripIntent.OnPress(c));
    }

    [Fact]
    public void Press_InteractibleAtTheHand_WinsOverThePointedItem()
    {
        var c = Pointed();
        c.Candidate = GrabCandidate.Interactible;
        Assert.Equal(GripPressAction.GrabInteractible, GripIntent.OnPress(c));
    }

    [Fact]
    public void Press_ClimbableInReach_Climbs()
    {
        var c = Pointed();
        c.NearClimbable = true;
        Assert.Equal(GripPressAction.Climb, GripIntent.OnPress(c));
    }

    [Fact]
    public void Press_ExtensionClaim_WinsOverThePointedItem()
    {
        var c = Pointed();
        c.ExtensionClaim = true;
        Assert.Equal(GripPressAction.Extension, GripIntent.OnPress(c));
    }

    [Fact]
    public void Press_HoldingHand_Regrips()
    {
        var c = Pointed();
        c.HoldingItem = true;
        c.ThisHandHolds = true;
        Assert.Equal(GripPressAction.Regrip, GripIntent.OnPress(c));
    }

    [Fact]
    public void Press_OnAWall_PressesNothing()
    {
        var c = Pointed();
        c.BodyClimbing = true;
        c.OnWall = true;
        Assert.Equal(GripPressAction.None, GripIntent.OnPress(c));
    }

    [Fact]
    public void Press_Airborne_PressesNothing()
    {
        var c = Pointed();
        c.BodyClimbing = true;
        c.Airborne = true;
        Assert.Equal(GripPressAction.None, GripIntent.OnPress(c));
    }

    [Fact]
    public void Press_OnARope_Interacts()
    {
        var c = Pointed();
        c.BodyClimbing = true;
        Assert.Equal(GripPressAction.Interact, GripIntent.OnPress(c));
    }

    [Fact]
    public void Press_SecondHandJoin_WinsOverThePointedItem()
    {
        var c = Pointed();
        c.HoldingItem = true;
        c.HeldHandedness = Handedness.TwoHanded;
        c.HeldBothHandsInGame = true;
        c.AtSecondGrip = true;
        Assert.Equal(GripPressAction.SecondHand, GripIntent.OnPress(c));
    }

    [Fact]
    public void Press_PointedAtTaker_Interacts()
    {
        var c = Pointed();
        c.Pointing = true;
        c.Aimed = AimedTarget.ItemTaker;
        Assert.Equal(GripPressAction.Interact, GripIntent.OnPress(c));
    }

    [Fact]
    public void Press_PhysicalGrabOff_Interacts()
    {
        var c = Pointed();
        c.PhysicalGrab = false;
        Assert.Equal(GripPressAction.Interact, GripIntent.OnPress(c));
    }
}
