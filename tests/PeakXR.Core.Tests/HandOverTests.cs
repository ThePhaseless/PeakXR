namespace PeakXR.Core.Tests;

public class HandOverTests
{
    private const float Frame = 0.02f;

    /// <summary>One frame of an item in the friend's zone unless said otherwise, held out and still while it is.</summary>
    private static HandOverState Step(
        HandOver h,
        bool held = true,
        bool trigger = false,
        bool aimed = false,
        bool usable = true,
        bool claims = false,
        bool? rests = null
    ) => h.Update(held, trigger, usable, false, Frame, rests ?? held, claims, aimed);

    /// <summary>Holds it out until the hold has applied it.</summary>
    private static HandOver Held()
    {
        var h = new HandOver();
        for (float t = 0f; t < HandOver.Dwell + 2f * Frame; t += Frame)
            Step(h);
        Assert.True(h.Applying);
        return h;
    }

    // ---------------------------------------------------------------- the trigger

    [Fact]
    public void InTheZoneButNotHeldOut_NeverUses()
    {
        var h = new HandOver();
        for (int i = 0; i < 200; i++)
            Assert.Equal(HandOverState.Hint, Step(h, rests: false));
    }

    [Fact]
    public void TriggerPressedAtTheMouth_Uses()
    {
        var h = new HandOver();
        Step(h);
        Assert.Equal(HandOverState.Apply, Step(h, trigger: true));
        Assert.Equal(HandOverState.Apply, Step(h, trigger: true));
        Assert.True(h.SuppressPrimary);
    }

    [Fact]
    public void TheTriggerFeedsAtOnce_EvenWhileWalking()
    {
        var h = new HandOver();
        Step(h, rests: false);
        Assert.Equal(HandOverState.Apply, Step(h, trigger: true, rests: false));
    }

    [Fact]
    public void TriggerPressedWithTheHandAimedAtThem_Uses()
    {
        // #415: 2 m away nothing starts by itself, and the trigger must have been up there first.
        var h = new HandOver();
        Assert.Equal(HandOverState.None, Step(h, held: false, aimed: true, trigger: true));
        for (int i = 0; i < 100; i++)
            Assert.Equal(HandOverState.Hint, Step(h, held: false, aimed: true));
        Assert.Equal(HandOverState.Apply, Step(h, held: false, aimed: true, trigger: true));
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
        Assert.False(h.SuppressPrimary);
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
        for (int i = 0; i < 100; i++)
        {
            Assert.Equal(HandOverState.None, h.Update(true, false, false, ownUse: true, 0.1f));
            Assert.False(h.SuppressPrimary);
        }
        Assert.Equal(HandOverState.None, h.Update(true, true, false, ownUse: true));
        Assert.False(h.SuppressPrimary);
    }

    [Fact]
    public void FromBehindThem_TheTriggerIsRefusedOncePerPress_AndNeverUsesItOnYou()
    {
        // The item could be used on them, only not from here.
        var h = new HandOver();
        HandOverState Behind(bool trigger, bool held) =>
            Step(h, held, trigger, aimed: true, usable: false, claims: true, rests: false);
        foreach (bool held in new[] { true, false })
        {
            Assert.Equal(HandOverState.None, Behind(false, held));
            Assert.True(h.SuppressPrimary);
            Assert.Equal(HandOverState.Refuse, Behind(true, held));
            Assert.Equal(HandOverRefusal.Squeeze, h.RefusedBy);
            for (int i = 0; i < 50; i++)
            {
                Assert.True(h.SuppressPrimary);
                Assert.Equal(HandOverState.None, Behind(true, held));
            }
        }
    }

    [Fact]
    public void FromBehindThem_HeldOut_IsRefusedOnce()
    {
        var h = new HandOver();
        int refused = 0;
        for (float t = 0f; t < 3f; t += Frame)
        {
            var state = Step(h, usable: false, claims: true);
            Assert.NotEqual(HandOverState.Apply, state);
            refused += state == HandOverState.Refuse ? 1 : 0;
        }
        Assert.Equal(1, refused);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARefusalFromBehind_NeverCountsAsTheHoldOnceTheyCanTakeIt(bool rests)
    {
        // Refused from behind, then round to their front: a walk never feeds, and standing there takes a whole dwell.
        var h = new HandOver();
        for (float t = 0f; t < 1f; t += Frame)
            Step(h, usable: false, claims: true);
        for (float t = Frame; t < HandOver.Dwell - Frame; t += Frame)
            Assert.Equal(HandOverState.Hint, Step(h, claims: true, rests: rests));
        for (float t = 0f; t < 1f; t += Frame)
            Step(h, claims: true, rests: rests);
        Assert.Equal(rests, h.Applying);
    }

    [Fact]
    public void LeavingTheZone_Disarms()
    {
        var h = new HandOver();
        Step(h);
        Assert.Equal(HandOverState.None, Step(h, held: false));
        Assert.False(h.SuppressPrimary);
        Assert.Equal(HandOverState.None, Step(h, trigger: true));
    }

    [Fact]
    public void ThePress_WaitsForTheGameToPickTheFriend()
    {
        // CharacterItems.DoUsing runs before Interaction.LateUpdate: a press on the first frame feeds the last pick.
        object friend = new(),
            other = new();
        Assert.True(HandOver.Presses(friend, friend));
        Assert.False(HandOver.Presses(other, friend));
        Assert.False(HandOver.Presses(null, friend));
        Assert.False(HandOver.Presses(null, null));
    }

    // ---------------------------------------------------------------- the hold

    [Fact]
    public void HeldOut_FeedsAfterTheDwell()
    {
        var h = new HandOver();
        for (float t = Frame; t < HandOver.Dwell - Frame; t += Frame)
            Assert.Equal(HandOverState.Hint, Step(h));
        Assert.Equal(HandOverState.Apply, h.Update(true, false, true, false, 0.05f));
        Assert.True(h.SuppressPrimary);
    }

    [Fact]
    public void TheDwellCountsFromWhenItRests_AndAFeedUnderWayOutlastsAGlanceAside()
    {
        var h = new HandOver();
        h.Update(true, false, true, false, 0.4f);
        h.Update(true, false, true, false, 5f, rests: false);
        Assert.Equal(HandOverState.Hint, h.Update(true, false, true, false, 0.4f));
        Assert.Equal(HandOverState.Apply, h.Update(true, false, true, false, 0.2f));
        for (int i = 0; i < 200; i++)
            Assert.Equal(HandOverState.Apply, Step(h, rests: false));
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
    public void BothMoversHaveToBeStill()
    {
        Assert.True(HandOver.Still(0.1f, 0.1f));
        // #93: walking up to the host with food at chest height fed them.
        Assert.False(HandOver.Still(0.6f, 0.1f));
        // A friend walking into food held out is no hand-over.
        Assert.False(HandOver.Still(0.1f, 0.6f));
    }

    [Fact]
    public void TheHold_IgnoresATriggerHeldOnArrival()
    {
        var h = new HandOver();
        h.Update(true, true, true, false, 0.3f);
        Assert.Equal(HandOverState.Apply, h.Update(true, true, true, false, 0.3f));
    }

    [Fact]
    public void HoldingOutAnItemTheyCannotTake_RefusesOncePerVisit()
    {
        var h = new HandOver();
        for (int visit = 0; visit < 2; visit++)
        {
            Assert.Equal(HandOverState.None, h.Update(true, false, false, false, 0.3f));
            Assert.Equal(HandOverState.Refuse, h.Update(true, false, false, false, 0.3f));
            Assert.Equal(HandOverRefusal.Dwell, h.RefusedBy);
            Assert.Equal(HandOverState.Refused, h.Update(true, false, false, false, 0.3f));
            Assert.Equal(HandOverRefusal.None, h.RefusedBy);
            h.Update(false, false, false, false, 0.3f);
        }
    }

    [Fact]
    public void AnItemTheyCannotTakeAtRestBesideThem_IsNotRefused()
    {
        var h = new HandOver();
        for (int i = 0; i < 200; i++)
            Assert.Equal(HandOverState.None, Step(h, usable: false, rests: false));
    }

    [Fact]
    public void ASqueezeOnARefusedItem_RefusesAgain_EachPress()
    {
        var h = new HandOver();
        Assert.Equal(HandOverState.Refuse, h.Update(true, false, false, false, 0.6f));
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(HandOverState.Refused, h.Update(true, false, false, false, 0.1f));
            Assert.Equal(HandOverState.Refuse, h.Update(true, true, false, false, 0.1f));
            Assert.Equal(HandOverRefusal.Squeeze, h.RefusedBy);
        }
    }

    [Fact]
    public void ADwellRefusalWithTheTriggerHeldOnArrival_IsStillTheDwells()
    {
        var h = new HandOver();
        h.Update(true, true, false, false, 0.3f);
        Assert.Equal(HandOverState.Refuse, h.Update(true, true, false, false, 0.3f));
        Assert.Equal(HandOverRefusal.Dwell, h.RefusedBy);
    }

    [Fact]
    public void AnItemThatWaitsForTheTrigger_RingsThroughTheDwell_AppliesOnlyOnASqueeze()
    {
        // The ritual dagger: held out far past the dwell, it must not sacrifice them (#224: the self-test reads DwellReached).
        var h = new HandOver { SqueezeOnly = true };
        Assert.Equal(HandOverState.Hint, h.Update(true, false, true, false, 0.4f));
        Assert.False(h.DwellReached);
        for (int i = 0; i < 20; i++)
            Assert.Equal(HandOverState.Hint, h.Update(true, false, true, false, 0.2f));
        Assert.True(h.DwellReached);
        Assert.Equal(HandOverState.Apply, h.Update(true, true, true, false, 0.1f));
        h.EndZone();
        Assert.False(h.DwellReached);
    }

    [Fact]
    public void DwellReached_NeedsRest()
    {
        var h = new HandOver { SqueezeOnly = true };
        for (int i = 0; i < 100; i++)
            Step(h, rests: false);
        Assert.False(h.DwellReached);
    }

    [Fact]
    public void AnItemThatWaitsForTheTrigger_IsStillRefusedOnTheDwell_WhenTheyCannotTakeIt()
    {
        var h = new HandOver { SqueezeOnly = true };
        Assert.Equal(HandOverState.None, h.Update(true, false, false, false, 0.3f));
        Assert.Equal(HandOverState.Refuse, h.Update(true, false, false, false, 0.3f));
    }

    // ---------------------------------------------------------------- how a cast lives and ends

    [Fact]
    public void ApplyingHand_RidesOutAShortWobbleOutOfTheZone()
    {
        // MP run 15: the food wobbled out of the mouth zone for a frame and the squeeze never fed again.
        var h = new HandOver();
        Step(h);
        Step(h, trigger: true);
        for (int i = 0; i < 10; i++)
            Assert.Equal(HandOverState.Apply, Step(h, held: false, trigger: true));
        Assert.Equal(HandOverState.Apply, Step(h, trigger: true));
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
    public void BegunByTheHold_ItEndsWhenTheItemLeavesThem_WhereverTheHandPoints()
    {
        var h = Held();
        float applied = 0f;
        while (Step(h, held: false, aimed: true) == HandOverState.Apply)
            Assert.True((applied += Frame) < h.Grace);
        Assert.False(h.Applying);
        for (float t = 0f; t < 3f; t += Frame)
        {
            Assert.Equal(HandOverState.Hint, Step(h, held: false, aimed: true));
            Assert.Equal(0f, h.Fill(0f, 1f));
        }
    }

    [Fact]
    public void BegunByTheHold_PullingTheTriggerMeanwhile_LetsTheAimCarryIt()
    {
        var h = Held();
        Step(h, held: false, aimed: true);
        for (float t = 0f; t < 3f; t += Frame)
            Assert.Equal(HandOverState.Apply, Step(h, held: false, aimed: true, trigger: true));
    }

    [Fact]
    public void BegunByTheTrigger_TheAimCarriesIt_UntilBothAreLost()
    {
        var h = new HandOver();
        Step(h, rests: false);
        for (float t = 0f; t < 3f; t += Frame)
            Assert.Equal(HandOverState.Apply, Step(h, held: false, aimed: true, trigger: true));
        float applied = 0f;
        while (Step(h, held: false, trigger: true) == HandOverState.Apply)
            Assert.True((applied += Frame) < h.Grace);
        // Back with the trigger still held: a new squeeze is needed.
        Assert.Equal(HandOverState.None, Step(h, aimed: true, trigger: true, rests: false));
    }

    /// <summary>Held out and at rest decide whether a use may begin and what shows before it, never whether one that runs
    /// goes on: food, a bandage, or an item that waits for the trigger.</summary>
    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    public void BegunByTheTrigger_ItRunsOnWithItsPlate_ThoughNotHeldOut(
        bool held,
        bool aimed,
        bool squeezeOnly
    )
    {
        var h = new HandOver { SqueezeOnly = squeezeOnly };
        Step(h, held, aimed: aimed, rests: false);
        for (float t = 0f; t < 5f; t += Frame)
        {
            var state = Step(h, held, aimed: aimed, trigger: true, rests: false);
            Assert.Equal(HandOverState.Apply, state);
            Assert.True(FriendHint.Shows(state, offered: false, ownTrigger: false));
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void BegunByTheTrigger_LettingGoEndsItAtOnce(bool held, bool aimed)
    {
        var h = new HandOver();
        Step(h, aimed: true, rests: false);
        Assert.Equal(HandOverState.Apply, Step(h, aimed: true, trigger: true, rests: false));
        Assert.NotEqual(HandOverState.Apply, Step(h, held, aimed: aimed, rests: false));
        Assert.False(h.Applying);
    }

    [Fact]
    public void AFinishedHold_GivesNoSecondHelping_UntilTheItemHasLeftThem()
    {
        var h = Held();
        h.Finish();
        for (float t = 0f; t < 2f; t += Frame)
        {
            h.Served(stillThere: true);
            Assert.Equal(HandOverState.Hint, Step(h));
            Assert.Equal(0f, h.Fill(0f, 1f));
        }
        Assert.Equal(HandOverState.Apply, Step(h, trigger: true));
        h.Finish();
        h.Served(stillThere: false);
        Step(h, held: false);
        for (float t = 0f; t < HandOver.Dwell + 2f * Frame; t += Frame)
            Step(h);
        Assert.True(h.Applying);
    }

    [Fact]
    public void AFinishedHeal_WithALookUpAtTheirFaceAndBack_SpendsNoSecondUse()
    {
        // The bandage rests on the chest all along; only the look on the chest offers it, so a glance up ends the hand-over.
        var h = Held();
        h.Finish();
        for (int i = 0; i < 10; i++)
        {
            h.Served(stillThere: true);
            h.EndZone();
        }
        for (float t = 0f; t < 2f; t += Frame)
        {
            h.Served(stillThere: true);
            Assert.Equal(HandOverState.Hint, Step(h));
        }
        Assert.Equal(HandOverState.Apply, Step(h, trigger: true));
    }

    [Fact]
    public void AFinishedTriggerUse_WaitsForTheTriggerToComeUp()
    {
        var h = new HandOver();
        Step(h);
        Step(h, trigger: true);
        h.Finish();
        for (float t = 0f; t < 2f; t += Frame)
            Assert.Equal(HandOverState.None, Step(h, trigger: true));
        Step(h);
        Assert.Equal(HandOverState.Apply, Step(h, trigger: true));
    }

    // ---------------------------------------------------------------- the ring's fill

    private const float Cast = 0.84f;

    [Fact]
    public void Fill_IsOneRunOverTheHoldAndTheCast()
    {
        var h = new HandOver();
        Step(h, rests: false);
        Assert.Equal(0f, h.Fill(0f, Cast));
        h.Update(true, false, true, false, HandOver.Dwell);
        Assert.True(h.Applying);
        Assert.Equal(0.5f / 1.34f, h.Fill(0f, Cast), 4);
        Assert.Equal(1f, h.Fill(1f, Cast), 4);
        Assert.Equal(1f, h.Fill(0f, 0f), 4);
    }

    [Fact]
    public void Fill_OnTheTriggerAlone_IsTheCast()
    {
        var h = new HandOver();
        Step(h, rests: false);
        Step(h, trigger: true, rests: false);
        Assert.Equal(0.3f, h.Fill(0.3f, Cast), 4);
        // An instant item: no hold and no cast is a full ring.
        Assert.Equal(1f, h.Fill(0f, 0f));
    }

    [Fact]
    public void Fill_NeverFallsWhileTheUseRuns()
    {
        // The trigger 0.3 s into the hold.
        var early = new HandOver();
        float was = 0f;
        for (float t = 0f; t < 0.3f; t += Frame)
            Step(early);
        Rises(early, 0f, Cast, _ => true);
        // The trigger pressed and let go in the middle of a cast the hold began.
        was = 0f;
        Rises(Held(), 0f, Cast, t => t is > 0.2f and < 0.5f);

        void Rises(HandOver h, float from, float to, Func<float, bool> trigger)
        {
            for (float t = from; t < to; t += Frame)
            {
                Assert.Equal(HandOverState.Apply, Step(h, trigger: trigger(t)));
                float fill = h.Fill(t / Cast, Cast);
                Assert.True(fill >= was, $"{was} to {fill} at {t} s");
                was = fill;
            }
        }
    }

    [Fact]
    public void Fill_OfAnItemThatWaitsForTheTrigger_IsEmptyUntilIt()
    {
        var h = new HandOver { SqueezeOnly = true };
        for (float t = 0f; t < 2f; t += Frame)
        {
            Assert.Equal(HandOverState.Hint, Step(h));
            Assert.Equal(0f, h.Fill(0f, Cast));
        }
        Assert.True(h.DwellReached);
        Step(h, trigger: true);
        Assert.Equal(0.25f, h.Fill(0.25f, Cast), 4);
    }

    // ---------------------------------------------------------------- held out, or at rest

    /// <summary>The scripts' player: metres from the eye, right hand (#415's measured poses).</summary>
    private static readonly Vector3 Shoulder = new(0.18f, -0.25f, -0.09f);
    private static readonly Vector3 AppleFromHand = new(-0.15f, 0.05f, 0.14f);
    private static readonly Vector3 AppleHalf = new(0.158f, 0.133f, 0.16f);
    private static readonly float[] Scales = { 0.97f, 1.10f, 1.19f };

    public static TheoryData<float, float, float> Rests =>
        new()
        {
            { 0.18f, -0.47f, 0.30f },
            { 0.18f, -0.38f, 0.34f },
            { 0.15f, -0.50f, 0.35f },
        };

    private static Vector3 Mirror(Vector3 v) => new(-v.X, v.Y, v.Z);

    [Theory]
    [MemberData(nameof(Rests))]
    public void AHandAtRest_IsNotHeldOut(float x, float y, float z)
    {
        // Real metres on both sides, so the world's scale does not change it.
        var hand = new Vector3(x, y, z);
        foreach (bool was in new[] { false, true })
        {
            Assert.False(HandOver.HeldOut(Shoulder, hand, was));
            Assert.False(HandOver.HeldOut(Mirror(Shoulder), Mirror(hand), was));
        }
    }

    [Theory]
    [MemberData(nameof(Rests))]
    public void AHandAtRest_IsNotHeldOut_WithTheHeadBowed(float x, float y, float z)
    {
        // Looking 25 degrees down swings the eye about the neck; the shoulder stays under it.
        var eye = new Vector3(0f, 1.6f, 0f);
        var neck = eye + BodySlotLayout.NeckFromHead;
        var bowed = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 25f * MathF.PI / 180f);
        var head = neck - UnityQuat.Rotate(bowed, BodySlotLayout.NeckFromHead);
        var hand = eye + new Vector3(x, y, z);
        foreach (bool left in new[] { false, true })
        {
            var shoulder = ReachOut.Shoulder(
                HeadNeck.Point(head, bowed, BodySlotLayout.NeckFromHead, 1f),
                BodySlotLayout.HeadYawDeg(bowed),
                left
            );
            TestUtil.Near(eye + (left ? Mirror(Shoulder) : Shoulder), shoulder);
            var at = left ? hand with { X = -hand.X } : hand;
            Assert.False(HandOver.HeldOut(shoulder, at, was: true));
        }
    }

    /// <summary>The hand (real metres from the eye) that holds an apple before a friend's drawn mouth: the two bodies
    /// <paramref name="apart"/> m from each other, the apple's middle <paramref name="under"/> m under the mouth and its
    /// nearest point <paramref name="gap"/> m from it.</summary>
    private static Vector3 HandBefore(float apart, float under, float gap, float scale)
    {
        float below = MathF.Max(under - AppleHalf.Y, 0f);
        float z = MathF.Sqrt(gap * gap - below * below);
        var mouth = new Vector3(0f, 1.51f - 1.60f, apart - 0.38f);
        var hand = (mouth - new Vector3(0f, under, z + AppleHalf.Z) - AppleFromHand) / scale;
        Assert.True(
            float.IsFinite(hand.X) && float.IsFinite(hand.Y) && float.IsFinite(hand.Z),
            "no such pose: the box cannot be that near so far under the mouth"
        );
        return hand;
    }

    [Theory]
    [InlineData(1.0f, 0.1f, 0.10f)]
    [InlineData(1.2f, 0.2f, 0.10f)]
    [InlineData(1.4f, 0.1f, 0.30f)]
    [InlineData(1.4f, 0.3f, 0.20f)]
    [InlineData(1.6f, 0.3f, 0.38f)]
    public void FoodHeldToAFriendsFace_IsHeldOut(float apart, float under, float gap)
    {
        foreach (float scale in Scales)
        {
            var hand = HandBefore(apart, under, gap, scale);
            Assert.True(HandOver.HeldOut(Shoulder, hand, false), $"scale {scale}: {hand}");
            Assert.True(HandOver.HeldOut(Mirror(Shoulder), Mirror(hand), false));
        }
    }

    [Theory]
    [InlineData(1.0f, 0.2f, 0.10f, 0.97f)]
    [InlineData(1.2f, 0.3f, 0.20f, 1.10f)]
    [InlineData(1.2f, 0.3f, 0.20f, 1.19f)]
    public void FoodHeldLowCloseUp_ReadsAsAtRest_TheTriggerIsForIt(
        float apart,
        float under,
        float gap,
        float scale
    ) => Assert.False(HandOver.HeldOut(Shoulder, HandBefore(apart, under, gap, scale), false));

    [Fact]
    public void AHandHeldOut_KeepsALittleMore()
    {
        var hand = Shoulder - new Vector3(0f, HandOver.RaisedUnder + 0.02f, 0f);
        Assert.False(HandOver.HeldOut(Shoulder, hand, was: false));
        Assert.True(HandOver.HeldOut(Shoulder, hand, was: true));
    }

    // ---------------------------------------------------------------- the look, and two friends

    private static readonly Vector3 Eye = new(0f, 1.60f, 0f);

    private static Vector3 FaceOf(float x, float apart) => new(x, 1.637f, apart);

    /// <summary>The drawn mouth of a friend standing there, turned to face the player.</summary>
    private static Vector3 MouthOf(float x, float apart)
    {
        var toEye = Vector3.Normalize(new Vector3(-x, 0f, -apart));
        return new Vector3(x, 1.51f, apart) + toEye * 0.38f;
    }

    private static float Look(Vector3 at, float x, float apart) =>
        HandOver.OffView(Eye, at - Eye, MouthOf(x, apart), FaceOf(x, apart));

    [Fact]
    public void AFriendYouLookPast_IsOutOfTheView()
    {
        // #372: a drink pressed on the host, chest to chest, 62 degrees off the look on the level.
        float a = 62f * MathF.PI / 180f;
        var friend = new Vector3(MathF.Sin(a), 0f, MathF.Cos(a)) * 0.66f;
        float off = HandOver.OffView(
            Eye,
            Vector3.UnitZ,
            MouthOf(friend.X, friend.Z),
            FaceOf(friend.X, friend.Z)
        );
        Assert.True(off > HandOver.ViewDegrees + HandOver.ViewKeep, $"{off} degrees");
    }

    [Theory]
    [InlineData(0.8f)]
    [InlineData(1.0f)]
    [InlineData(1.2f)]
    public void TalkingToTheirFace_DoesNotOfferABandageToTheirChest(float apart)
    {
        var chest = new Vector3(0f, 1.11f, apart - FeedZone.ChestAhead);
        float off = HandOver.OffView(Eye, FaceOf(0f, apart) - Eye, chest, chest);
        Assert.True(off > HandOver.OfferLook + HandOver.ViewKeep, $"{off} degrees");
    }

    [Theory]
    // A resting hand beside the body, close up, and a loose aim from the end of the game's reach.
    [InlineData(0.2f, 0.65f, true)]
    [InlineData(0.45f, 2.1f, true)]
    // The game's own pick still names them 1.1 m beside the aim (#415, run fg-2), and right beside the hand.
    [InlineData(1.1f, 1.8f, false)]
    [InlineData(0.6f, 0.5f, false)]
    // Behind the hand.
    [InlineData(0f, -1f, false)]
    public void TheAim_MustPassByTheirBody(float aside, float ahead, bool aimed)
    {
        var hand = new Vector3(0f, 1.2f, 0f);
        var body = new Vector3(aside, 1.2f, ahead);
        Assert.Equal(aimed, HandOver.AimedAt(hand, Vector3.UnitZ, body, body));
    }

    private const int A = 0;
    private const int B = 1;

    [Theory]
    // B, the friend looked at, in reach of the item too.
    [InlineData(-0.3f, 1.5f, 0.4f, 1.1f, true, B)]
    // Not yet: the food is at A, on its way past them, and A must not get it.
    [InlineData(-0.3f, 1.5f, 0.4f, 1.1f, false, -1)]
    [InlineData(0f, 1.7f, 0.5f, 1.1f, false, -1)]
    public void TheFriendLookedAt_IsNeverRobbedByTheOneBeside(
        float bx,
        float bApart,
        float ax,
        float aApart,
        bool atB,
        int chosen
    )
    {
        var choice = new FriendChoice();
        var look = FaceOf(bx, bApart);
        choice.Add(A, Look(look, ax, aApart), near: true);
        choice.Add(B, Look(look, bx, bApart), atB);
        Assert.Equal(chosen, choice.Friend);
        // The look on A instead: A.
        choice.Clear();
        look = FaceOf(ax, aApart);
        choice.Add(A, Look(look, ax, aApart), near: true);
        choice.Add(B, Look(look, bx, bApart), atB);
        Assert.Equal(A, choice.Friend);
    }

    [Fact]
    public void AFriendAlone_IsChosenAnywhereInTheView()
    {
        var choice = new FriendChoice();
        Assert.Equal(-1, choice.Friend);
        choice.Add(3, 40f, near: true);
        Assert.Equal(3, choice.Friend);
    }

    [Fact]
    public void AFriendInLineBehind_DoesNotStealTheFoodFromTheOneInFront()
    {
        var food = MouthOf(0f, 1.2f) - new Vector3(0f, 0.2f, 0.1f + AppleHalf.Z);
        var choice = new FriendChoice();
        choice.Add(A, Look(food, 0f, 1.2f), near: true);
        choice.Add(B, Look(food, 0f, 1.9f), near: false);
        Assert.Equal(A, choice.Friend);
    }

    [Theory]
    [InlineData(9f, 1)]
    [InlineData(11f, -1)]
    public void TheMargin_IsTenDegrees(float look, int chosen)
    {
        var choice = new FriendChoice();
        choice.Add(0, 0f, near: false);
        choice.Add(1, look, near: true);
        Assert.Equal(chosen, choice.Friend);
    }

    // ---------------------------------------------------------------- your own slot, refusals, the log

    [Theory]
    [InlineData(true, false, true, true)]
    // The trigger says otherwise.
    [InlineData(true, true, true, false)]
    // #112: a Compass at a friend's mouth with the hand on the belt is still refused.
    [InlineData(false, false, true, false)]
    [InlineData(true, false, false, false)]
    public void YourOwnSlotOrPack_WinsWithoutTheTrigger(
        bool usable,
        bool trigger,
        bool taken,
        bool yields
    ) => Assert.Equal(yields, HandOver.YieldsToOwnSlot(usable, trigger, taken));

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void OnYourOwnSlot_NothingStartsByItself_ButThePressIsTheFriends(bool held, bool aimed)
    {
        var h = new HandOver();
        for (float t = 0f; t < 2f; t += Frame)
        {
            Assert.Equal(HandOverState.None, h.Yield());
            // A press must not reach the item's own use first.
            Assert.True(h.SuppressPrimary);
        }
        for (float t = 0f; t < 2f; t += Frame)
            Assert.Equal(HandOverState.Apply, Step(h, held, trigger: true, aimed: aimed));
        Assert.True(h.SuppressPrimary);
    }

    [Fact]
    public void YourOwnSlot_EndsAUseTheHoldBegan_AtOnce()
    {
        var h = Held();
        Assert.Equal(HandOverState.None, h.Yield());
        Assert.False(h.Applying);
        Assert.Equal(HandOverState.Hint, Step(h));
    }

    [Theory]
    [InlineData(DenyReason.NoWall, DenyReason.CantUse)]
    [InlineData(DenyReason.OutOfReach, DenyReason.CantUse)]
    [InlineData(DenyReason.NotHere, DenyReason.WrongAngle)]
    public void AtAFriend_ARefusalSaysWhatStandsBetweenThemAndTheItem(
        DenyReason own,
        DenyReason atFriend
    )
    {
        // MP run 22: a piton squeezed at the host's mouth said NoWall, its own placement refusal.
        Assert.Equal(atFriend, HandOver.Context(own, atFriend, true, out bool hint));
        Assert.False(hint);
    }

    [Fact]
    public void WithAFriendOutOfReach_ASqueezeSaysTooFar_AtTheirMouth()
    {
        // MP run 26 said NotHere (your own mouth) there.
        var r = HandOver.Context(DenyReason.NotHere, DenyReason.None, true, out bool hint);
        Assert.Equal(DenyReason.OutOfReach, r);
        Assert.True(hint);
    }

    [Theory]
    [InlineData(DenyReason.NotHere, false)]
    [InlineData(DenyReason.NoStamina, true)]
    // A piton in a resting hand beside a friend keeps its own reason.
    [InlineData(DenyReason.NoWall, true)]
    [InlineData(DenyReason.None, true)]
    public void OtherRefusalsStand(DenyReason own, bool outOfReach)
    {
        Assert.Equal(own, HandOver.Context(own, DenyReason.None, outOfReach, out bool hint));
        Assert.False(hint);
    }

    [Theory]
    [InlineData(DenyReason.PocketFull, DenyReason.CantUse, true)]
    [InlineData(DenyReason.PackFull, DenyReason.CantUse, false)]
    [InlineData(DenyReason.NotHere, DenyReason.None, true)]
    public void OnAPocketPanelRow_ThePanelsRefusalStands(
        DenyReason own,
        DenyReason atFriend,
        bool outOfReach
    )
    {
        // A put on a pack's pocket at a friend's mouth is the panel's refusal, never "can't feed this".
        var r = HandOver.Context(own, atFriend, outOfReach, out bool hint, onPanelRow: true);
        Assert.Equal(own, r);
        Assert.False(hint);
    }

    [Fact]
    public void ContextNeverInventsARefusal() =>
        Assert.Equal(
            DenyReason.None,
            HandOver.Context(DenyReason.None, DenyReason.CantUse, true, out _)
        );

    [Fact]
    public void AVisitsLineSaysWhichConditionWasClosed()
    {
        var v = new HandOverVisit();
        v.Note(
            HandOverState.None,
            held: true,
            aimed: false,
            offered: true,
            shown: false,
            triggerDown: false,
            handStill: true,
            onOwnSlot: true,
            0.02f,
            0f,
            0.16f,
            2f
        );
        v.Note(
            HandOverState.Refuse,
            held: false,
            aimed: true,
            offered: false,
            shown: false,
            triggerDown: false,
            handStill: false,
            onOwnSlot: false,
            0.6f,
            0f,
            0.3f,
            1f,
            HandOverRefusal.Dwell
        );
        Assert.True(v.Open);
        string line = v.End();
        Assert.Contains(
            "3.00 s, 2.00 s in the zone, 1.00 s aimed at, nearest 0.16 m",
            line,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "hand moving 1.00 s, feeder 1.00 s, friend 0.00 s, not held out 1.00 s, own slot 2.00 s",
            line,
            StringComparison.Ordinal
        );
        Assert.Contains("refused 1 time(s) (dwell 1, squeeze 0)", line, StringComparison.Ordinal);
        Assert.False(v.Open);
        Assert.Contains("0.00 s, 0.00 s in the zone", v.End(), StringComparison.Ordinal);
    }

    [Fact]
    public void AVisitsLineCountsTheRingOnlyWhileItsPlateShowed()
    {
        // A second of food at rest beside a friend, no plate; then held out for half a second, with one.
        var v = new HandOverVisit();
        foreach (var (shown, seconds) in new[] { (false, 1f), (true, 0.5f) })
            v.Note(
                HandOverState.Hint,
                held: true,
                aimed: false,
                offered: shown,
                shown: shown,
                triggerDown: false,
                handStill: true,
                onOwnSlot: false,
                0f,
                0f,
                0.2f,
                seconds
            );
        Assert.Contains("said: ring 0.50 s", v.End(), StringComparison.Ordinal);
    }
}
