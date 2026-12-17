namespace PeakXR.Core.Tests;

public class HandOverTests
{
    [Fact]
    public void StandingClose_NeverUses()
    {
        var h = new HandOver();
        for (int i = 0; i < 200; i++)
            Assert.NotEqual(
                HandOverState.Apply,
                h.Update(inZone: true, trigger: false, usable: true)
            );
        Assert.Equal(HandOverState.Hint, h.Update(true, false, true));
    }

    [Fact]
    public void TriggerPressedAtTheMouth_Uses()
    {
        var h = new HandOver();
        h.Update(true, false, true);
        Assert.Equal(HandOverState.Apply, h.Update(true, true, true));
        Assert.Equal(HandOverState.Apply, h.Update(true, true, true));
        Assert.True(h.SuppressPrimary);
    }

    [Fact]
    public void TriggerHeldWhileArriving_IsNoHandOver()
    {
        // Eating on the way, or a trigger held for something else, never spends the item on the friend.
        var h = new HandOver();
        Assert.Equal(HandOverState.None, h.Update(true, true, true));
        Assert.False(h.SuppressPrimary);
        Assert.Equal(HandOverState.Hint, h.Update(true, false, true));
        Assert.Equal(HandOverState.Apply, h.Update(true, true, true));
    }

    [Fact]
    public void Unusable_RefusesOncePerPress_NotOnProximity()
    {
        var h = new HandOver();
        Assert.Equal(HandOverState.None, h.Update(true, false, false));
        Assert.Equal(HandOverState.Refuse, h.Update(true, true, false));
        Assert.Equal(HandOverState.None, h.Update(true, true, false));
        h.Update(true, false, false);
        Assert.Equal(HandOverState.Refuse, h.Update(true, true, false));
    }

    [Fact]
    public void UnusableItemWithItsOwnUse_KeepsItsTrigger()
    {
        // A torch or a rope spool near a friend's head is no hand-over: its trigger stays its own, nothing refused.
        var h = new HandOver();
        Assert.Equal(HandOverState.None, h.Update(true, false, false, ownUse: true));
        Assert.False(h.SuppressPrimary);
        Assert.Equal(HandOverState.None, h.Update(true, true, false, ownUse: true));
        Assert.False(h.SuppressPrimary);
    }

    [Fact]
    public void UnusableItemWithoutAUse_DoesNotTakeTheTriggerUntilPressed()
    {
        var h = new HandOver();
        h.Update(true, false, false);
        Assert.False(h.SuppressPrimary);
        Assert.Equal(HandOverState.Refuse, h.Update(true, true, false));
    }

    [Fact]
    public void ApplyingHand_RidesOutAShortWobbleOutOfTheZone()
    {
        // MP run 15: the food wobbled out of the mouth zone for a frame and the squeeze never fed again.
        var h = new HandOver();
        h.Update(true, false, true, false, 0.02f);
        Assert.Equal(HandOverState.Apply, h.Update(true, true, true, false, 0.02f));
        for (int i = 0; i < 10; i++)
            Assert.Equal(HandOverState.Apply, h.Update(false, true, true, false, 0.02f));
        Assert.Equal(HandOverState.Apply, h.Update(true, true, true, false, 0.02f));
    }

    [Fact]
    public void NoDt_GivesNoGrace()
    {
        // F14: the doc says dt = 0 gives no grace; it latched Apply out of the zone for good.
        var h = new HandOver();
        h.Update(true, false, true);
        Assert.Equal(HandOverState.Apply, h.Update(true, true, true));
        Assert.NotEqual(HandOverState.Apply, h.Update(false, true, true));
    }

    [Fact]
    public void ApplyingHand_GivesUpAfterTheGrace()
    {
        var h = new HandOver();
        h.Update(true, false, true, false, 0.02f);
        h.Update(true, true, true, false, 0.02f);
        for (float t = 0f; t < h.Grace + 0.05f; t += 0.02f)
            h.Update(false, true, true, false, 0.02f);
        Assert.Equal(HandOverState.None, h.Update(false, true, true, false, 0.02f));
        // Back in with the trigger still held: a new squeeze is needed.
        Assert.Equal(HandOverState.None, h.Update(true, true, true, false, 0.02f));
    }

    [Theory]
    [InlineData(DenyReason.NoWall)]
    [InlineData(DenyReason.CantUse)]
    [InlineData(DenyReason.OutOfReach)]
    public void AtAFriendsMouth_AnItemRefusalSaysCantFeed(DenyReason own)
    {
        // MP run 22: a piton squeezed at the host's mouth said NoWall, its own placement refusal.
        Assert.Equal(DenyReason.CantUse, HandOver.ContextReason(own, atFriendMouth: true));
    }

    [Fact]
    public void AwayFromAMouth_TheItemsOwnReasonStands()
    {
        Assert.Equal(
            DenyReason.NoWall,
            HandOver.ContextReason(DenyReason.NoWall, atFriendMouth: false)
        );
    }

    [Fact]
    public void BesideAFriendsMouth_ASqueezeSaysCloser_AtTheirMouth()
    {
        // MP run 26 said NotHere (your own mouth) there; a silent squeeze would break the no-silent-failures rule.
        var r = HandOver.Context(DenyReason.NotHere, false, true, out bool atFriend);
        Assert.Equal(DenyReason.OutOfReach, r);
        Assert.True(atFriend);
    }

    [Fact]
    public void NearAFriend_OtherRefusalsStand()
    {
        var r = HandOver.Context(DenyReason.NoStamina, false, true, out bool atFriend);
        Assert.Equal(DenyReason.NoStamina, r);
        Assert.False(atFriend);
    }

    [Fact]
    public void AwayFromFriends_NotHereStands()
    {
        var r = HandOver.Context(DenyReason.NotHere, false, false, out bool atFriend);
        Assert.Equal(DenyReason.NotHere, r);
        Assert.False(atFriend);
    }

    [Fact]
    public void AtTheMouthWithAnUnfeedableItem_CantUseWins()
    {
        var r = HandOver.Context(DenyReason.NotHere, true, true, out bool atFriend);
        Assert.Equal(DenyReason.CantUse, r);
        Assert.False(atFriend);
    }

    [Theory]
    [InlineData(DenyReason.PocketFull, true, true)]
    [InlineData(DenyReason.PackFull, true, false)]
    [InlineData(DenyReason.NotHere, false, true)]
    public void OnAPocketPanelRow_ThePanelsRefusalStands(
        DenyReason own,
        bool atMouth,
        bool nearMouth
    )
    {
        // A put on a pack's pocket at a friend's mouth is the panel's refusal, never "can't feed this".
        var r = HandOver.Context(own, atMouth, nearMouth, out bool atFriend, onPanelRow: true);
        Assert.Equal(own, r);
        Assert.False(atFriend);
    }

    [Fact]
    public void ContextNeverInventsARefusal()
    {
        Assert.Equal(DenyReason.None, HandOver.ContextReason(DenyReason.None, atFriendMouth: true));
    }

    [Fact]
    public void LeavingTheZone_Disarms()
    {
        var h = new HandOver();
        h.Update(true, false, true);
        Assert.Equal(HandOverState.None, h.Update(false, false, true));
        Assert.False(h.SuppressPrimary);
        Assert.Equal(HandOverState.None, h.Update(true, true, true));
    }

    // Food at a friend's mouth feeds like food at your own mouth: held there, no trigger needed.
    static HandOver Mouth() => new() { Dwell = HandOver.MouthDwell };

    [Fact]
    public void FoodHeldAtTheMouth_FeedsAfterTheDwell()
    {
        var h = Mouth();
        for (float t = 0f; t < 0.25f; t += 0.05f)
            Assert.Equal(HandOverState.Hint, h.Update(true, false, true, false, 0.05f));
        Assert.Equal(HandOverState.Apply, h.Update(true, false, true, false, 0.1f));
        Assert.Equal(HandOverState.Apply, h.Update(true, false, true, false, 0.05f));
        Assert.True(h.SuppressPrimary);
    }

    [Fact]
    public void FoodCarriedPastTheMouthWhileWalking_NeverFeeds()
    {
        // MP run 13 (#93): walking up to the host with food at chest height fed them after the dwell.
        var h = Mouth();
        for (int i = 0; i < 20; i++)
            Assert.Equal(
                HandOverState.Hint,
                h.Update(true, false, true, false, 0.05f, still: false)
            );
    }

    [Fact]
    public void TheDwellCountsFromWhenTheFeederStops()
    {
        var h = Mouth();
        h.Update(true, false, true, false, 0.25f, still: false);
        Assert.Equal(HandOverState.Hint, h.Update(true, false, true, false, 0.25f));
        Assert.Equal(HandOverState.Apply, h.Update(true, false, true, false, 0.1f));
        // Once it feeds, a step does not cut the feed short.
        Assert.Equal(HandOverState.Apply, h.Update(true, false, true, false, 0.05f, still: false));
    }

    [Fact]
    public void TheTriggerFeedsAtOnce_EvenWhileWalking()
    {
        var h = Mouth();
        h.Update(true, false, true, false, 0.05f, still: false);
        Assert.Equal(HandOverState.Apply, h.Update(true, true, true, false, 0.05f, still: false));
    }

    [Theory]
    [InlineData(0f, true)]
    [InlineData(0.49f, true)]
    [InlineData(0.5f, false)]
    [InlineData(1.4f, false)]
    public void StillMeansALevelSpeedUnderHalfAMetrePerSecond(float speed, bool still)
    {
        Assert.Equal(still, HandOver.Still(speed));
    }

    [Fact]
    public void DwellFeed_IgnoresATriggerHeldOnArrival()
    {
        var h = Mouth();
        h.Update(true, true, true, false, 0.2f);
        Assert.Equal(HandOverState.Apply, h.Update(true, true, true, false, 0.2f));
    }

    [Fact]
    public void DwellFeed_RidesOutAWobble_WithoutATrigger()
    {
        var h = Mouth();
        h.Update(true, false, true, false, 0.4f);
        Assert.Equal(HandOverState.Apply, h.Update(false, false, true, false, 0.1f));
        Assert.Equal(HandOverState.Apply, h.Update(true, false, true, false, 0.02f));
        for (float t = 0f; t < h.Grace + 0.05f; t += 0.05f)
            h.Update(false, false, true, false, 0.05f);
        Assert.Equal(HandOverState.None, h.Update(false, false, true, false, 0.05f));
        // Back in: the dwell starts over.
        Assert.Equal(HandOverState.Hint, h.Update(true, false, true, false, 0.05f));
    }

    [Fact]
    public void DwellWithAnUnfeedableItem_RefusesOncePerVisit()
    {
        var h = Mouth();
        Assert.Equal(HandOverState.None, h.Update(true, false, false, false, 0.2f));
        Assert.Equal(HandOverState.Refuse, h.Update(true, false, false, false, 0.2f));
        Assert.Equal(HandOverState.Refused, h.Update(true, false, false, false, 0.2f));
        h.Update(false, false, false, false, 0.2f);
        h.Update(true, false, false, false, 0.2f);
        Assert.Equal(HandOverState.Refuse, h.Update(true, false, false, false, 0.2f));
    }

    [Fact]
    public void DwellNeverTakesAnItemWithItsOwnUse()
    {
        var h = Mouth();
        for (int i = 0; i < 20; i++)
            Assert.Equal(HandOverState.None, h.Update(true, false, false, true, 0.1f));
    }

    [Fact]
    public void AnItemThatKillsTheFriend_RingsOnTheDwell_AppliesOnlyOnASqueeze()
    {
        // The ritual dagger: 2 s resting at the mouth, far past the dwell, must not sacrifice them.
        var h = new HandOver { Dwell = HandOver.MouthDwell, SqueezeOnly = true };
        for (int i = 0; i < 20; i++)
            Assert.Equal(HandOverState.Hint, h.Update(true, false, true, false, 0.1f));
        Assert.Equal(HandOverState.Apply, h.Update(true, true, true, false, 0.1f));
    }

    [Fact]
    public void DwellReached_AfterTheDwell_AnItemThatKillsTheFriend_StillOnlyRings()
    {
        // #224: the MP self-test reads this to know the dagger sat through the dwell, since Hint alone does not show it.
        var h = new HandOver { Dwell = HandOver.MouthDwell, SqueezeOnly = true };
        Assert.Equal(HandOverState.Hint, h.Update(true, false, true, false, 0.2f));
        Assert.False(h.DwellReached);
        Assert.Equal(HandOverState.Hint, h.Update(true, false, true, false, 0.2f));
        Assert.True(h.DwellReached);
    }

    [Fact]
    public void DwellReached_NeedsStillAndThePlace()
    {
        var h = new HandOver { Dwell = HandOver.MouthDwell, SqueezeOnly = true };
        for (int i = 0; i < 10; i++)
            h.Update(true, false, true, false, 0.2f, still: false);
        Assert.False(h.DwellReached);
        for (int i = 0; i < 10; i++)
            h.Update(
                true,
                false,
                true,
                false,
                0.2f,
                still: true,
                placeGap: HandOver.PlaceRadius + 0.05f
            );
        Assert.False(h.DwellReached);
    }

    [Fact]
    public void DwellReached_EndsWithTheVisit()
    {
        var h = new HandOver { Dwell = HandOver.MouthDwell, SqueezeOnly = true };
        h.Update(true, false, true, false, 0.2f);
        h.Update(true, false, true, false, 0.2f);
        Assert.True(h.DwellReached);
        h.EndZone();
        Assert.False(h.DwellReached);
    }

    [Fact]
    public void AnItemThatKillsTheFriend_IsStillRefusedOnTheDwell_WhenTheyCannotTakeIt()
    {
        var h = new HandOver { Dwell = HandOver.MouthDwell, SqueezeOnly = true };
        Assert.Equal(HandOverState.None, h.Update(true, false, false, false, 0.2f));
        Assert.Equal(HandOverState.Refuse, h.Update(true, false, false, false, 0.2f));
        Assert.Equal(HandOverState.Refused, h.Update(true, false, false, false, 0.2f));
    }

    [Fact]
    public void AHealingItemHeldOnTheChest_AppliesAfterTheDwell_NoTrigger()
    {
        // Issue #45: a bandage on a friend's chest works as pressing it to your own body does.
        var h = new HandOver { Dwell = HandOver.DwellAt(chest: true) };
        Assert.Equal(HandOverState.Hint, h.Update(true, false, true, false, 0.4f));
        Assert.Equal(HandOverState.Apply, h.Update(true, false, true, false, 0.4f));
    }

    [Fact]
    public void BothZonesDwell_TheChestAsLongAsAPressToYourOwnBody()
    {
        Assert.Equal(HandOver.MouthDwell, HandOver.DwellAt(chest: false));
        Assert.Equal(SelfUseDwell.BodyDwell, HandOver.DwellAt(chest: true));
        Assert.True(HandOver.DwellAt(chest: true) > 0f);
    }

    [Fact]
    public void TheDwellCountsOnlyWithTheItemsControllerHeldPlaceAtTheSpot()
    {
        // #119: the body weld held a bag on the host's head with the controller 0.63 m off, and food went in 1.15 s.
        var h = Mouth();
        for (int i = 0; i < 20; i++)
            Assert.Equal(
                HandOverState.Hint,
                h.Update(true, false, true, false, 0.1f, true, placeGap: 0.63f)
            );
        Assert.Equal(
            HandOverState.Hint,
            h.Update(true, false, true, false, 0.1f, true, placeGap: HandOver.PlaceRadius)
        );
        Assert.Equal(
            HandOverState.Hint,
            h.Update(true, false, true, false, 0.1f, true, placeGap: 0.2f)
        );
        Assert.Equal(
            HandOverState.Apply,
            h.Update(true, false, true, false, 0.1f, true, placeGap: 0.2f)
        );
    }

    [Fact]
    public void TheControllerLeavingThePlaceStartsTheDwellOver()
    {
        var h = Mouth();
        h.Update(true, false, true, false, 0.2f, true, placeGap: 0.1f);
        h.Update(true, false, true, false, 0.01f, true, placeGap: 0.5f);
        Assert.Equal(
            HandOverState.Hint,
            h.Update(true, false, true, false, 0.2f, true, placeGap: 0.1f)
        );
    }

    [Fact]
    public void TheTriggerStillFeedsAtOnceWithThePlaceFarOff()
    {
        var h = Mouth();
        h.Update(true, false, true, false, 0.01f, true, placeGap: 0.63f);
        Assert.Equal(
            HandOverState.Apply,
            h.Update(true, true, true, false, 0.01f, true, placeGap: 0.63f)
        );
    }

    [Fact]
    public void AnItemTheyCannotTakeIsNotRefusedWithThePlaceFarOff()
    {
        var h = Mouth();
        for (int i = 0; i < 20; i++)
            Assert.NotEqual(
                HandOverState.Refuse,
                h.Update(true, false, false, false, 0.1f, true, placeGap: 0.63f)
            );
    }

    /// <summary>One frame of #112's modded B hold, as SocialHands.UpdateFeed calls it: the feeder at 0.02 m/s, the
    /// friend still, the hand stopped.</summary>
    private static HandOverState RestOnBelt(HandOver h, bool usable, float gap, float placeGap)
    {
        bool inZone = gap <= HandOver.PlaceRadius;
        bool putAway = HandOver.YieldsToOwnSlot(
            usable,
            trigger: false,
            slotTakes: true,
            inZone,
            packTakes: false
        );
        return h.Update(
            inZone && !putAway,
            false,
            usable,
            false,
            0.024f,
            !putAway && HandOver.Still(0.02f, 0f),
            placeGap,
            gap,
            true
        );
    }

    /// <summary>One frame of food the friend can take, the hand in your own slot's reach, as SocialHands.UpdateFeed calls
    /// it: still, the place at the spot, the look on them.</summary>
    private static HandOverState FoodOnBelt(HandOver h, bool inZone, bool trigger, float dt)
    {
        bool putAway = HandOver.YieldsToOwnSlot(
            true,
            trigger,
            slotTakes: true,
            inZone,
            packTakes: false
        );
        if (putAway)
            h.EndZone();
        return h.Update(
            inZone && !putAway,
            trigger,
            true,
            true,
            dt,
            !putAway && HandOver.Still(0.02f, 0f),
            0.05f,
            0.1f,
            true
        );
    }

    [Fact]
    public void YieldsToOwnSlot_AFriendsZoneWins_ElsewhereTheSlotStillDoes()
    {
        // Rig 2 at 1.10: food at a friend's mouth from their side, inside the front slot's reach, 3 s still with the look
        // on them, and no feed and no word. In their zone the hand-over wins.
        Assert.False(HandOver.YieldsToOwnSlot(true, false, true, inFriendZone: true, false));
        // #147: carried to your own belt with no friend's zone there, the slot still wins, so nothing starts.
        Assert.True(HandOver.YieldsToOwnSlot(true, false, true, inFriendZone: false, false));
        Assert.False(HandOver.YieldsToOwnSlot(true, true, true, inFriendZone: false, false));
        Assert.False(HandOver.YieldsToOwnSlot(false, false, true, inFriendZone: false, false));
        Assert.False(HandOver.YieldsToOwnSlot(true, false, false, inFriendZone: false, false));
    }

    [Fact]
    public void YieldsToOwnSlot_APackSliceThatTakesIt_WinsEvenInAFriendsZone()
    {
        // Stashing into a pack at a friend's side brings food past their face (c935030b: reaching for their pack fed
        // them): the wheel slice under the laser still wins there, as the trigger still wins over it.
        Assert.True(
            HandOver.YieldsToOwnSlot(true, false, true, inFriendZone: true, packTakes: true)
        );
        Assert.False(
            HandOver.YieldsToOwnSlot(true, true, true, inFriendZone: true, packTakes: true)
        );
    }

    [Fact]
    public void FoodAtAFriendsMouthInYourSlotsReach_FeedsAtRestAndOnTheSqueeze()
    {
        var rest = Mouth();
        HandOverState last = HandOverState.None;
        for (float t = 0f; t < 0.5f && last != HandOverState.Apply; t += 0.02f)
            last = FoodOnBelt(rest, true, false, 0.02f);
        Assert.Equal(HandOverState.Apply, last);
        // The squeeze: the trigger seen up in their zone, then down.
        var squeeze = Mouth();
        Assert.Equal(HandOverState.Hint, FoodOnBelt(squeeze, true, false, 0.02f));
        Assert.Equal(HandOverState.Apply, FoodOnBelt(squeeze, true, true, 0.02f));
    }

    [Fact]
    public void FoodRestingOnYourBeltOutsideAFriendsZone_EndsTheFeedAtOnce()
    {
        // #147: a feed under way does not ride its grace onto your own slot, so the release there is not refused as
        // mid-use, and a rest there starts nothing.
        var h = Mouth();
        HandOverState last = HandOverState.None;
        for (float t = 0f; t < 0.5f && last != HandOverState.Apply; t += 0.02f)
            last = FoodOnBelt(h, true, false, 0.02f);
        Assert.Equal(HandOverState.Apply, last);
        for (float t = 0f; t < 2f; t += 0.02f)
            Assert.NotEqual(HandOverState.Apply, FoodOnBelt(h, false, false, 0.02f));
    }

    [Fact]
    public void ACompassAtTheMouthWithTheHandOnYourOwnBeltIsStillRefused()
    {
        // #112, modded B: Compass 0.16 m from the mouth, its place 0.00 m off, the controller 0.07 m from a belt slot, and
        // nothing said for the whole hold.
        var h = Mouth();
        HandOverState last = HandOverState.None;
        int cues = 0;
        for (float t = 0f; t < 1f; t += 0.024f)
        {
            last = RestOnBelt(h, false, 0.16f, 0.00f);
            cues += last == HandOverState.Refuse ? 1 : 0;
        }
        Assert.Equal(1, cues);
        Assert.Equal(HandOverState.Refused, last);
    }

    [Fact]
    public void ACompassBesideTheMouthWithTheHandOnYourOwnBeltStaysRefused()
    {
        var h = Mouth();
        HandOverState last = HandOverState.None;
        int cues = 0;
        for (float t = 0f; t < 1f; t += 0.024f)
        {
            last = RestOnBelt(h, false, 0.30f, 0.30f);
            cues += last == HandOverState.Refuse ? 1 : 0;
        }
        Assert.Equal(1, cues);
        Assert.Equal(HandOverState.Refused, last);
    }

    [Fact]
    public void AVisitsLineSaysWhichConditionWasClosed()
    {
        var v = new HandOverVisit();
        v.Note(HandOverState.None, true, false, true, true, 0.02f, 0f, 0.5f, 0.16f, true, 2f);
        v.Note(
            HandOverState.Refuse,
            true,
            false,
            false,
            false,
            0.6f,
            0f,
            0.1f,
            0.3f,
            false,
            1f,
            HandOverRefusal.Dwell
        );
        Assert.True(v.Open);
        string line = v.End();
        Assert.Contains("3.00 s, 3.00 s in the zone, nearest 0.16 m, its place 0.10 m", line);
        Assert.Contains("hand moving 1.00 s, feeder 1.00 s, friend 0.00 s, place off 2.00 s", line);
        Assert.Contains("not looking 1.00 s, own slot 2.00 s", line);
        Assert.Contains("refused 1 time(s) (near 0, dwell 1, squeeze 0)", line);
        Assert.False(v.Open);
        v.Note(HandOverState.None, false, false, true, false, 0f, 0f, 0.3f, 0.3f, true, 1f);
        Assert.Contains("1.00 s, 0.00 s in the zone, nearest 0.30 m", v.End());
    }

    [Fact]
    public void BothMoversHaveToBeStill()
    {
        Assert.True(HandOver.Still(0.1f, 0.1f));
        Assert.False(HandOver.Still(0.6f, 0.1f));
        // A friend walking into food held out is no hand-over.
        Assert.False(HandOver.Still(0.1f, 0.6f));
    }

    [Fact]
    public void ABandageOnTheChestOfAFriendWalkedIntoDoesNotCount()
    {
        // docs/controls.md: "Passing close never starts one."
        var h = new HandOver { Dwell = HandOver.DwellAt(chest: true) };
        for (int i = 0; i < 20; i++)
            Assert.NotEqual(
                HandOverState.Apply,
                h.Update(true, false, true, false, 0.1f, still: false, placeGap: 0.1f)
            );
    }

    static HandOverState Near(
        HandOver h,
        bool usable = true,
        float dt = 0.1f,
        bool trigger = false,
        bool ownUse = false,
        bool still = true,
        float placeGap = 0.4f,
        float nearGap = 0.35f,
        bool looking = true
    ) => h.Update(false, trigger, usable, ownUse, dt, still, placeGap, nearGap, looking);

    [Fact]
    public void JustShortOfTheMouth_FoodGetsTheRingAfterTheDwell()
    {
        // #112: with the trigger up, 0.22-0.45 m off the mouth said nothing at all.
        var h = Mouth();
        Assert.Equal(HandOverState.None, Near(h));
        Assert.Equal(HandOverState.None, Near(h));
        Assert.Equal(HandOverState.Hint, Near(h, dt: 0.2f));
        Assert.Equal(HandOverState.Hint, Near(h));
        Assert.False(h.SuppressPrimary);
    }

    [Fact]
    public void JustShortOfTheMouth_AnItemTheyCannotTakeIsRefusedOncePerVisit()
    {
        var h = Mouth();
        Assert.Equal(HandOverState.None, Near(h, usable: false));
        Assert.Equal(HandOverState.Refuse, Near(h, usable: false, dt: 0.3f));
        for (int i = 0; i < 20; i++)
            Assert.Equal(HandOverState.Refused, Near(h, usable: false));
        // Out of the band and back: a new try.
        h.Update(false, false, false, false, 0.1f);
        Near(h, usable: false, dt: 0.1f);
        Assert.Equal(HandOverState.Refuse, Near(h, usable: false, dt: 0.3f));
    }

    [Fact]
    public void JustShortOfTheMouth_NothingWhileMoving()
    {
        var h = Mouth();
        for (int i = 0; i < 20; i++)
            Assert.Equal(HandOverState.None, Near(h, usable: false, still: false));
    }

    [Fact]
    public void JustShortOfTheMouth_NothingWithTheHandElsewhere()
    {
        var h = Mouth();
        for (int i = 0; i < 20; i++)
            Assert.Equal(HandOverState.None, Near(h, usable: false, placeGap: 0.63f));
    }

    [Fact]
    public void JustShortOfTheMouth_AMoveStartsTheDwellOver()
    {
        var h = Mouth();
        Assert.Equal(HandOverState.None, Near(h, dt: 0.2f));
        Assert.Equal(HandOverState.None, Near(h, dt: 0.01f, still: false));
        Assert.Equal(HandOverState.None, Near(h, dt: 0.2f));
        Assert.Equal(HandOverState.Hint, Near(h, dt: 0.2f));
    }

    [Fact]
    public void JustShortOfTheMouth_AWobblePastTheBandIsTheSameVisit()
    {
        var h = Mouth();
        Near(h, usable: false, dt: 0.1f);
        Assert.Equal(HandOverState.Refuse, Near(h, usable: false, dt: 0.3f));
        Assert.Equal(HandOverState.None, Near(h, usable: false, nearGap: 0.5f));
        Assert.Equal(HandOverState.Refused, Near(h, usable: false, dt: 0.4f));
        Assert.Equal(HandOverState.Refused, Near(h, usable: false, dt: 0.4f));
    }

    [Fact]
    public void JustShortOfTheMouth_ClearlyPastTheBandIsANewVisit()
    {
        var h = Mouth();
        Near(h, usable: false, dt: 0.1f);
        Assert.Equal(HandOverState.Refuse, Near(h, usable: false, dt: 0.3f));
        Assert.Equal(HandOverState.None, Near(h, usable: false, nearGap: 0.51f));
        Near(h, usable: false, dt: 0.1f);
        Assert.Equal(HandOverState.Refuse, Near(h, usable: false, dt: 0.3f));
    }

    [Fact]
    public void JustShortOfTheMouth_ARefusalWaitsForTheLook()
    {
        var h = Mouth();
        for (int i = 0; i < 20; i++)
            Assert.Equal(HandOverState.None, Near(h, usable: false, looking: false));
        Assert.Equal(HandOverState.Refuse, Near(h, usable: false));
    }

    [Fact]
    public void JustShortOfTheMouth_TheRingNeedsNoLook()
    {
        var h = Mouth();
        Near(h, dt: 0.1f, looking: false);
        Assert.Equal(HandOverState.Hint, Near(h, dt: 0.3f, looking: false));
    }

    [Fact]
    public void AtTheMouth_ARefusalNeedsNoLook()
    {
        var h = Mouth();
        h.Update(true, false, false, false, 0.1f, true, 0.1f, looking: false);
        Assert.Equal(
            HandOverState.Refuse,
            h.Update(true, false, false, false, 0.3f, true, 0.1f, looking: false)
        );
    }

    [Fact]
    public void JustShortOfTheMouth_TheTriggerStaysTheItemsOwn()
    {
        // HeldGestures.MouthHint and UseDenial speak for a press here (HandOver.Context).
        var h = Mouth();
        for (int i = 0; i < 20; i++)
        {
            Assert.Equal(HandOverState.None, Near(h, trigger: true));
            Assert.False(h.SuppressPrimary);
        }
    }

    [Fact]
    public void JustShortOfTheMouth_AnItemWithItsOwnUseIsNoHandOver()
    {
        var h = Mouth();
        for (int i = 0; i < 20; i++)
            Assert.Equal(HandOverState.None, Near(h, usable: false, ownUse: true));
    }

    [Fact]
    public void ARefusalAtTheMouthIsNotRepeatedBesideIt()
    {
        var h = Mouth();
        h.Update(true, false, false, false, 0.1f);
        Assert.Equal(HandOverState.Refuse, h.Update(true, false, false, false, 0.3f));
        for (int i = 0; i < 20; i++)
            Assert.NotEqual(HandOverState.Refuse, Near(h, usable: false));
        Assert.Equal(HandOverState.Refused, Near(h, usable: false));
    }

    [Fact]
    public void ARefusedItemKeptAgainstThemStaysRefused_NeverSilent()
    {
        // #112, modded B: the near band's CantUse fired, then the host's body kept the Compass 0.22 m off with its
        // controller's place elsewhere, and nothing more came for 8 s.
        var h = Mouth();
        Near(h, usable: false, dt: 0.1f);
        Assert.Equal(HandOverState.Refuse, Near(h, usable: false, dt: 0.3f));
        for (int i = 0; i < 20; i++)
            Assert.Equal(
                HandOverState.Refused,
                h.Update(true, false, false, false, 0.1f, true, placeGap: 0.63f, nearGap: 0.22f)
            );
    }

    [Fact]
    public void InTheZonesExitRingWithThePlaceOff_AnItemTheyCannotTakeIsRefused()
    {
        // #112, dummy run fabove5-097-1: the visit had entered the zone, then the host's head kept a Compass 0.27 m off
        // (inside the 0.3 m stay radius) with its place 0.25 m off (outside the dwell's 0.22 m): 3 s with nothing said.
        var h = Mouth();
        HandOverState state = HandOverState.None;
        for (int i = 0; i < 10 && state == HandOverState.None; i++)
            state = h.Update(
                true,
                false,
                false,
                false,
                0.1f,
                true,
                placeGap: 0.25f,
                nearGap: 0.27f
            );
        Assert.Equal(HandOverState.Refuse, state);
        Assert.Equal(HandOverRefusal.Near, h.RefusedBy);
        Assert.Equal(
            HandOverState.Refused,
            h.Update(true, false, false, false, 0.1f, true, placeGap: 0.25f, nearGap: 0.27f)
        );
    }

    [Fact]
    public void InTheZonesExitRingWithThePlaceOff_FoodKeepsItsRingAndNeverFeeds()
    {
        var h = Mouth();
        for (int i = 0; i < 20; i++)
            Assert.Equal(
                HandOverState.Hint,
                h.Update(true, false, true, false, 0.1f, true, placeGap: 0.25f, nearGap: 0.27f)
            );
    }

    [Fact]
    public void InTheZonesExitRingWithThePlaceOff_FoodsNearBandDwellStartsOverAsBefore()
    {
        // The exit-ring rule is for an item they cannot take: food passing through the zone with its place off restarts
        // the near band's dwell, as it did before the rule.
        var h = Mouth();
        Assert.Equal(HandOverState.None, Near(h, dt: 0.2f));
        h.Update(true, false, true, false, 0.05f, true, placeGap: 0.25f, nearGap: 0.27f);
        Assert.Equal(HandOverState.None, Near(h, dt: 0.15f));
    }

    [Fact]
    public void InTheZonesExitRingWithThePlaceOff_TheDwellStillRefusesOnceThePlaceComesIn()
    {
        var h = Mouth();
        for (int i = 0; i < 5; i++)
            h.Update(true, false, false, false, 0.1f, true, placeGap: 0.25f, nearGap: 0.27f);
        Assert.Equal(
            HandOverState.Refused,
            h.Update(true, false, false, false, 0.1f, true, placeGap: 0.1f, nearGap: 0.1f)
        );
        Assert.Equal(
            HandOverState.Refuse,
            h.Update(true, false, false, false, 0.3f, true, placeGap: 0.1f, nearGap: 0.1f)
        );
        Assert.Equal(HandOverRefusal.Dwell, h.RefusedBy);
    }

    [Fact]
    public void ARefusedItemBroughtToTheMouthIsRefusedThereToo()
    {
        var h = Mouth();
        Near(h, usable: false, dt: 0.1f);
        Assert.Equal(HandOverState.Refuse, Near(h, usable: false, dt: 0.3f));
        Assert.Equal(
            HandOverState.Refused,
            h.Update(true, false, false, false, 0.1f, true, placeGap: 0.1f, nearGap: 0.1f)
        );
        Assert.Equal(
            HandOverState.Refuse,
            h.Update(true, false, false, false, 0.3f, true, placeGap: 0.1f, nearGap: 0.1f)
        );
        Assert.Equal(
            HandOverState.Refused,
            h.Update(true, false, false, false, 0.1f, true, placeGap: 0.1f, nearGap: 0.1f)
        );
    }

    [Fact]
    public void EachRefusalNamesItsSource()
    {
        // #112: the near band, then the mouth dwell, then a squeeze, in one hand-over; the step must tell them apart.
        var h = Mouth();
        Near(h, usable: false, dt: 0.1f);
        Assert.Equal(HandOverState.Refuse, Near(h, usable: false, dt: 0.3f));
        Assert.Equal(HandOverRefusal.Near, h.RefusedBy);
        h.Update(true, false, false, false, 0.1f, true, placeGap: 0.1f, nearGap: 0.1f);
        Assert.Equal(HandOverRefusal.None, h.RefusedBy);
        Assert.Equal(
            HandOverState.Refuse,
            h.Update(true, false, false, false, 0.3f, true, placeGap: 0.1f, nearGap: 0.1f)
        );
        Assert.Equal(HandOverRefusal.Dwell, h.RefusedBy);
        h.Update(true, false, false, false, 0.1f, true, placeGap: 0.1f, nearGap: 0.1f);
        Assert.Equal(
            HandOverState.Refuse,
            h.Update(true, true, false, false, 0.1f, true, placeGap: 0.1f, nearGap: 0.1f)
        );
        Assert.Equal(HandOverRefusal.Squeeze, h.RefusedBy);
    }

    [Fact]
    public void ADwellRefusalWithTheTriggerHeldOnArrivalIsStillTheDwells()
    {
        // A trigger held on arrival is no squeeze (Step says None), so the dwell refuses with it down.
        var h = Mouth();
        h.Update(true, true, false, false, 0.1f, true, placeGap: 0.1f);
        Assert.Equal(
            HandOverState.Refuse,
            h.Update(true, true, false, false, 0.3f, true, placeGap: 0.1f)
        );
        Assert.Equal(HandOverRefusal.Dwell, h.RefusedBy);
    }

    [Fact]
    public void ASqueezeOnARefusedItemAtTheMouthRefusesAgain_EachPress()
    {
        var h = Mouth();
        h.Update(true, false, false, false, 0.1f, true, placeGap: 0.1f);
        Assert.Equal(
            HandOverState.Refuse,
            h.Update(true, false, false, false, 0.3f, true, placeGap: 0.1f)
        );
        Assert.Equal(
            HandOverState.Refused,
            h.Update(true, false, false, false, 0.1f, true, placeGap: 0.1f)
        );
        Assert.Equal(
            HandOverState.Refuse,
            h.Update(true, true, false, false, 0.1f, true, placeGap: 0.1f)
        );
        h.Update(true, false, false, false, 0.1f, true, placeGap: 0.1f);
        Assert.Equal(
            HandOverState.Refuse,
            h.Update(true, true, false, false, 0.1f, true, placeGap: 0.1f)
        );
    }

    /// <summary>The mouth's hand-over as <c>SocialHands</c> sets it: food resting there needs the look.</summary>
    static HandOver WatchedMouth() => new() { Dwell = HandOver.MouthDwell, DwellNeedsLook = true };

    static HandOverState Rest(HandOver h, bool looking, bool usable = true, float dt = 0.1f) =>
        h.Update(true, false, usable, false, dt, true, placeGap: 0.1f, nearGap: 0.1f, looking);

    [Fact]
    public void FoodRestingAtTheMouth_FeedsNobodyWhileThePlayerLooksElsewhere()
    {
        // #372: a drink pressed against the host, chest to chest, for 4.98 s, the look off them all the time.
        var h = WatchedMouth();
        for (int i = 0; i < 50; i++)
            Assert.Equal(HandOverState.Hint, Rest(h, looking: false));
    }

    [Fact]
    public void TheMouthDwell_CountsFromTheLook()
    {
        var h = WatchedMouth();
        Rest(h, looking: false, dt: 5f);
        Assert.Equal(HandOverState.Hint, Rest(h, looking: true, dt: 0.2f));
        Assert.Equal(HandOverState.Hint, Rest(h, looking: false));
        Assert.Equal(HandOverState.Hint, Rest(h, looking: true, dt: 0.2f));
        Assert.Equal(HandOverState.Apply, Rest(h, looking: true, dt: 0.2f));
    }

    [Fact]
    public void AFeedUnderWay_OutlastsAGlanceAside()
    {
        var h = WatchedMouth();
        Assert.Equal(HandOverState.Apply, Rest(h, looking: true, dt: 0.4f));
        for (int i = 0; i < 20; i++)
            Assert.Equal(HandOverState.Apply, Rest(h, looking: false));
    }

    [Fact]
    public void ASqueezeAtTheMouth_NeedsNoLook()
    {
        var h = WatchedMouth();
        Rest(h, looking: false);
        Assert.Equal(
            HandOverState.Apply,
            h.Update(true, true, true, false, 0.02f, true, 0.1f, 0.1f, looking: false)
        );
    }

    [Fact]
    public void ARefusalAtTheWatchedMouth_NeedsNoLook()
    {
        var h = WatchedMouth();
        Rest(h, looking: false, usable: false);
        Assert.Equal(HandOverState.Refuse, Rest(h, looking: false, usable: false, dt: 0.3f));
    }

    /// <summary>A friend of the same height <paramref name="away"/> m ahead along Z: the player's eye 0.34 m over the mouth's
    /// spot, as b66's checkpoints read it (the spot is the head bone, at the chin).</summary>
    static bool Watches(float away, System.Numerics.Vector3 look) =>
        HandOver.Watches(
            new System.Numerics.Vector3(0f, 0.34f, 0f),
            look,
            new System.Numerics.Vector3(0f, 0f, away),
            new System.Numerics.Vector3(0f, WitnessSight.HeadOver, away)
        );

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.42f)]
    [InlineData(1f)]
    public void LookingThemInTheEyesUpClose_IsWatchingThem(float away)
    {
        Assert.True(Watches(away, System.Numerics.Vector3.UnitZ));
        // Down at the food at their mouth.
        Assert.True(Watches(away, new System.Numerics.Vector3(0f, -0.34f, away)));
    }

    [Fact]
    public void LookingPastThem_IsNot()
    {
        // #372's round: the host 62 degrees off the look on the level, 0.66 m away.
        float a = 62f * MathF.PI / 180f;
        Assert.False(Watches(0.66f, new System.Numerics.Vector3(MathF.Sin(a), 0f, MathF.Cos(a))));
        Assert.False(Watches(0.42f, -System.Numerics.Vector3.UnitZ));
    }

    [Theory]
    // How far the eye is from their mouth: the nearest two bodies come in the two-client rounds, then a bent arm's.
    [InlineData(0.44f)]
    [InlineData(0.6f)]
    [InlineData(0.8f)]
    public void WatchingTheFoodAtTheMouth_IsWatchingTheirFace(float eye)
    {
        // A berry 0.1 m across its middle on the zone's edge, on every side of the mouth the player can see it from.
        float far = HandOver.PlaceRadius + 0.05f;
        float widest = MathF.Asin(far / eye) * 180f / MathF.PI;
        Assert.InRange(widest, 0f, HandOver.NearLookDegrees);
    }

    [Fact]
    public void ALastingRefusalNeedsNoLook_ButTheFirstDoes()
    {
        var h = Mouth();
        Near(h, usable: false, dt: 0.4f, looking: false);
        Assert.Equal(HandOverState.None, Near(h, usable: false, looking: false));
        Assert.Equal(HandOverState.Refuse, Near(h, usable: false));
        Assert.Equal(HandOverState.Refused, Near(h, usable: false, looking: false));
    }

    [Theory]
    [InlineData(true, 0.2f, true)]
    [InlineData(true, 0.22f, true)]
    [InlineData(true, 0.23f, false)]
    [InlineData(false, 0.2f, false)]
    public void AFriendsBodyHoldingTheItemOffCountsWithTheControllerAtTheSpot(
        bool kept,
        float placeGap,
        bool counts
    ) =>
        // #112: a Frisbee on the host's head, 0.24 m off against the 0.22 m zone, with the controller on the mouth.
        Assert.Equal(counts, HandOver.HeldOffAtSpot(kept, placeGap));

    [Theory]
    [InlineData(0.22f, true)]
    [InlineData(0.23f, false)]
    public void TheDwellCountsOutToThePlaceRadius(float placeGap, bool applies)
    {
        var h = Mouth();
        h.Update(true, false, true, false, 0.2f, true, placeGap);
        Assert.Equal(
            applies ? HandOverState.Apply : HandOverState.Hint,
            h.Update(true, false, true, false, 0.2f, true, placeGap)
        );
    }

    [Theory]
    [InlineData(0.45f, HandOverState.Hint)]
    [InlineData(0.46f, HandOverState.None)]
    public void JustShortOfTheMouth_CountsOutToTheNearPlaceRadius(
        float placeGap,
        HandOverState state
    )
    {
        var h = Mouth();
        Near(h, dt: 0.2f, placeGap: placeGap);
        Assert.Equal(state, Near(h, dt: 0.2f, placeGap: placeGap));
    }

    [Fact]
    public void ABagKeptOnAFriendWithTheControllerAwayIsNotAtTheMouth()
    {
        // #119, its worst case: 0.36 m from the grip to the far corner, pointing at the mouth, with the controller
        // 0.63 m off. The friend's body keeps the box on their mouth; at the held place it is 0.27 m short.
        var place = new Vector3(0.63f, 0f, 0f);
        var kept = new Vector3(0.36f, 0f, 0f);
        float gap = FeedZone.PlaceGap(
            new Vector3(0.18f, 0f, 0f),
            new Vector3(0.18f, 0.05f, 0.05f),
            kept,
            place,
            Vector3.Zero
        );
        Assert.Equal(0.27f, gap, 3);
        var h = Mouth();
        for (int i = 0; i < 20; i++)
            Assert.NotEqual(
                HandOverState.Apply,
                h.Update(true, false, true, false, 0.1f, true, gap)
            );
    }

    [Theory]
    [InlineData("Apple Berry Red")]
    [InlineData("Berrynana Yellow")]
    public void RealFoodWithItsFarEndAtTheMouthCounts(string prefab)
    {
        // Their pivots lie at one end of the box, 0.38 and 0.51 m from the end on the mouth: the pivot is no measure.
        Assert.True(ItemDrawnBox.TryGet(prefab, out var lo, out var hi));
        var place = new Vector3(0f, -lo.Y, 0f);
        Assert.True(place.Y > 0.35f);
        float gap = FeedZone.PlaceGap(
            place + (lo + hi) / 2f,
            (hi - lo) / 2f,
            place,
            place,
            Vector3.Zero
        );
        var h = Mouth();
        h.Update(true, false, true, false, 0.2f, true, gap);
        Assert.Equal(HandOverState.Apply, h.Update(true, false, true, false, 0.2f, true, gap));
    }

    [Fact]
    public void FrontPress_ArmsOnATriggerSeenUp_AndCuesOncePerPress()
    {
        // #119: a squeeze at a friend's mouth from off their front says WrongAngle and must not eat the food yourself.
        var p = new FrontPress();
        Assert.False(p.Update(offFront: true, trigger: false));
        Assert.True(p.OwnsTrigger);
        Assert.True(p.Update(true, true));
        Assert.True(p.OwnsTrigger);
        Assert.False(p.Update(true, true));
        Assert.True(p.OwnsTrigger);
        Assert.False(p.Update(true, false));
        Assert.True(p.Update(true, true));
    }

    [Fact]
    public void FrontPress_ATriggerHeldOnArrival_IsLeftAlone()
    {
        var p = new FrontPress();
        Assert.False(p.Update(true, true));
        Assert.False(p.OwnsTrigger);
        Assert.False(p.Update(true, true));
        Assert.False(p.OwnsTrigger);
    }

    [Fact]
    public void FrontPress_LeavingWithThePressHeld_KeepsItUntilRelease()
    {
        var p = new FrontPress();
        p.Update(true, false);
        p.Update(true, true);
        Assert.False(p.Update(false, true));
        Assert.True(p.OwnsTrigger);
        Assert.False(p.Update(false, false));
        Assert.False(p.OwnsTrigger);
    }

    [Fact]
    public void FrontPress_LeavingWithTheTriggerUp_DropsIt()
    {
        var p = new FrontPress();
        p.Update(true, false);
        Assert.True(p.OwnsTrigger);
        Assert.False(p.Update(false, false));
        Assert.False(p.OwnsTrigger);
        Assert.False(p.Update(true, true));
    }

    private static bool Rests(FrontPress p, float dt, bool resting = true) =>
        p.Update(offFront: true, trigger: false, resting, dt);

    [Fact]
    public void FrontPress_HeldToTheirMouth_IsRefusedOnceAVisit()
    {
        // #119: 10 s with the hand at the host's mouth, no feed and no cue.
        var p = new FrontPress();
        Assert.False(Rests(p, 0.4f));
        Assert.True(Rests(p, 0.3f));
        for (int i = 0; i < 50; i++)
            Assert.False(Rests(p, 0.2f));
        // A wobble over the zone's edge is the same visit.
        Assert.False(p.Update(offFront: false, trigger: false, dt: 0.1f));
        Assert.False(Rests(p, 0.7f));
        Assert.False(p.Update(offFront: false, trigger: false, dt: 0.6f));
        Assert.True(Rests(p, 0.7f));
    }

    [Fact]
    public void FrontPress_AHandOnItsWay_SaysNothing()
    {
        var p = new FrontPress();
        for (int i = 0; i < 20; i++)
        {
            Assert.False(Rests(p, 0.5f));
            Assert.False(Rests(p, 0.1f, resting: false));
        }
    }

    [Fact]
    public void FrontPress_ASqueezeCuesAfterTheRestDid()
    {
        var p = new FrontPress();
        Assert.True(Rests(p, 0.7f));
        Assert.True(p.Update(offFront: true, trigger: true, resting: true, dt: 0.02f));
        Assert.True(p.OwnsTrigger);
        // And a visit a squeeze has answered needs no second word.
        var q = new FrontPress();
        Rests(q, 0.1f);
        Assert.True(q.Update(offFront: true, trigger: true, resting: true, dt: 0.02f));
        Assert.False(Rests(q, 0.7f));
    }

    [Fact]
    public void FrontPress_FromBehind_TheRestIsRefusedOnce_TheSqueezeIsLeftToFeed()
    {
        // Rig 2 at 1.10: A 114 deg round the host, the food 0.21 m from their mouth in front of their face, 3 s at rest,
        // no feed and no word. From there the squeeze feeds (#119), so only the rest is refused.
        var p = new FrontPress();
        Assert.False(p.Update(true, false, true, 0.4f, squeezeFeeds: true));
        Assert.True(p.Update(true, false, true, 0.3f, squeezeFeeds: true));
        Assert.False(p.OwnsTrigger);
        // The squeeze is the feed's: no cue and no claim on the trigger, and the rest after it is the same visit.
        Assert.False(p.Update(true, true, true, 0.02f, squeezeFeeds: true));
        Assert.False(p.OwnsTrigger);
        Assert.False(p.Update(true, false, true, 0.7f, squeezeFeeds: true));
        // A squeeze before the rest earns its word does not cue either.
        var q = new FrontPress();
        Assert.False(q.Update(true, false, true, 0.5f, squeezeFeeds: true));
        Assert.False(q.Update(true, true, true, 0.3f, squeezeFeeds: true));
        Assert.False(q.OwnsTrigger);
    }

    [Fact]
    public void FrontPress_ATry_NeedsStillHandsAndPlayersThePlaceTheLookAndNoWheel()
    {
        Assert.Equal(0, FrontPress.Shut(true, true, HandOver.PlaceRadius, true, false));
        Assert.Equal(1, FrontPress.Shut(false, false, 1f, false, true));
        Assert.Equal(2, FrontPress.Shut(true, false, 1f, false, true));
        Assert.Equal(3, FrontPress.Shut(true, true, HandOver.PlaceRadius + 0.01f, false, true));
        Assert.Equal(4, FrontPress.Shut(true, true, 0f, false, true));
        Assert.Equal(5, FrontPress.Shut(true, true, 0f, true, true));
    }

    [Fact]
    public void FrontPress_AtTheirMouthWithTheHandOnYourBelt_IsStillATry()
    {
        // b66 f3, player uphill: the head 1.60 m up and looking 45 degrees down, the body 0.11 m ahead of its neck, the hand
        // at (0.10, 1.11, 0.31) for 3 s. The front slot's reach holds it there, and the refusal stayed silent.
        var slots = BodySlotLayout.Create(BodySlotLayout.Belt, 3, 0.12f, 0f);
        var look = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 4f);
        var neck = HeadNeck.Point(new Vector3(0f, 1.6f, 0f), look, BodySlotLayout.NeckFromHead, 1f);
        var hips = neck + new Vector3(0f, 0f, 0.11f);
        var anchors = new Vector3[slots.Length];
        for (int i = 0; i < slots.Length; i++)
            anchors[i] = BodySlotLayout.Anchor(hips, 0f, slots[i]);
        int slot = BodySlotLayout.FindHeld(
            new Vector3(0.1f, 1.11f, 0.31f),
            anchors,
            slots,
            slots.Length,
            -1,
            neck,
            0f
        );
        Assert.Equal(1, slot);
        // A feed gives way to the slot; its refusal does not.
        Assert.True(
            HandOver.YieldsToOwnSlot(
                usable: true,
                trigger: false,
                slotTakes: slot >= 0,
                inFriendZone: false,
                packTakes: false
            )
        );
        var p = new FrontPress();
        bool told = false;
        for (float t = 0f; t < 1f; t += 0.02f)
            told |= p.Update(
                true,
                false,
                FrontPress.Shut(true, true, 0.2f, true, false) == 0,
                0.02f
            );
        Assert.True(told);
    }

    [Fact]
    public void FrontPress_Reset_ClearsEverything()
    {
        var p = new FrontPress();
        p.Update(true, false);
        p.Update(true, true);
        p.Reset();
        Assert.False(p.OwnsTrigger);
        Assert.False(p.Update(true, true));
        Assert.False(p.OwnsTrigger);
    }

    [Theory]
    [InlineData(true, 0.47f, 0.33f, 0.33f)]
    [InlineData(true, 0.40f, 0.44f, 0.40f)]
    [InlineData(false, 0.47f, 0.33f, 0.47f)]
    public void JustShortOfTheMouthAFriendsBodyHoldingTheItemOffCountsAtItsPlace(
        bool kept,
        float itemGap,
        float placeGap,
        float nearGap
    ) =>
        // #112, fin2-dmy-097: the host's head kept a Compass 0.47 m off with its place 0.33 m from the mouth, past the
        // near band's 0.45 m, and nothing was said; at the mouth the same keep counts (HeldOffAtSpot).
        Assert.Equal(nearGap, HandOver.NearGap(kept, itemGap, placeGap));
}
