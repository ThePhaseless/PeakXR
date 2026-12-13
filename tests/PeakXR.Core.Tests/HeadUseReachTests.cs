namespace PeakXR.Core.Tests;

/// <summary>A use at your own head needs the holding hand there too: a big item's box reached the mouth and the commune
/// spot from a hand resting chest-high (#229), and the raised read still reaches without a body slot taking the book.</summary>
public class HeadUseReachTests
{
    private const float Dt = 1f / 90f;

    /// <summary>Eyes 1.6 m up, looking along +Z; right is +X.</summary>
    private static readonly Vector3 Eyes = new(0f, 1.6f, 0f);

    private static readonly Vector3 Right = Vector3.Cross(Vector3.UnitY, Vector3.UnitZ);

    /// <summary>The vr.504 chest-high hold: 0.18 m to the side, 0.35 m down, 0.35 m ahead of the eyes.</summary>
    private static readonly Vector3 ChestHigh = Eyes + new Vector3(0.18f, -0.35f, 0.35f);

    /// <summary>BodyInventory's holding reach: a slot catches at 1.25 times its radius.</summary>
    private const float ReleaseReach = 1.25f;

    /// <summary>The Inventory.SlotRadius default.</summary>
    private const float SlotRadius = 0.12f;

    /// <summary>The raised read's hand stays at least this far in front of the eyes.</summary>
    private const float AheadOfFace = 0.08f;

    private static readonly UseGesture[] HeadUses =
    {
        UseGesture.Eat,
        UseGesture.Inflate,
        UseGesture.Read,
        UseGesture.Commune,
    };

    [Fact]
    public void ChestHighHoldNeverReachesTheHead()
    {
        float d = Vector3.Distance(ChestHigh, Eyes);
        Assert.InRange(d, 0.526f, 0.528f);
        foreach (var use in HeadUses)
        {
            Assert.False(HeadUseReach.HandReaches(use, d, underWay: false));
            Assert.False(HeadUseReach.HandReaches(use, d, underWay: true));
        }
    }

    [Fact]
    public void HandAtTheMouthReaches()
    {
        float d = MouthGesture.DefaultOffset.Length();
        Assert.True(HeadUseReach.HandReaches(UseGesture.Eat, d, false));
        Assert.True(HeadUseReach.HandReaches(UseGesture.Inflate, d, false));
    }

    [Fact]
    public void HandOnTheCommuneSpotReaches() =>
        Assert.True(HeadUseReach.HandReaches(UseGesture.Commune, 0.12f, false));

    [Theory]
    // Alone, food near the mouth is yours, as ever.
    [InlineData(UseGesture.Eat, 0.11f, false, false, true)]
    // Held out to a friend it only grazes your own mouth (two-client round, #119: 0.11 m when the bite began).
    [InlineData(UseGesture.Eat, 0.11f, true, false, false)]
    // Brought onto your own lips it is yours, friend or not.
    [InlineData(UseGesture.Eat, 0f, true, false, true)]
    [InlineData(UseGesture.Eat, 0.03f, true, false, true)]
    // A bite under way is not lost to a friend who steps up.
    [InlineData(UseGesture.Eat, 0.11f, true, true, true)]
    // A drink goes by its opening, a point that is at your mouth only when you drink.
    [InlineData(UseGesture.Drink, 0.11f, true, false, true)]
    public void FoodHeldOutToAFriendIsYoursOnlyOnYourOwnLips(
        UseGesture use,
        float gap,
        bool offered,
        bool underWay,
        bool yours
    ) => Assert.Equal(yours, HeadUseReach.ForYourself(use, gap, offered, underWay));

    [Fact]
    public void HysteresisHoldsAUseUnderWay()
    {
        Assert.False(HeadUseReach.HandReaches(UseGesture.Commune, 0.43f, underWay: false));
        Assert.True(HeadUseReach.HandReaches(UseGesture.Commune, 0.43f, underWay: true));
        Assert.False(HeadUseReach.HandReaches(UseGesture.Commune, 0.46f, underWay: true));
    }

    [Fact]
    public void OtherRoutesAreNotGated()
    {
        float d = Vector3.Distance(ChestHigh, Eyes);
        foreach (
            var use in new[]
            {
                UseGesture.Drink,
                UseGesture.Blow,
                UseGesture.Apply,
                UseGesture.Button,
            }
        )
        {
            Assert.False(HeadUseReach.NeedsHand(use));
            Assert.True(HeadUseReach.HandReaches(use, d, underWay: false));
            Assert.True(HeadUseReach.HandReaches(use, d, underWay: true));
        }
    }

    [Fact]
    public void RaisedReadHandReachesWithoutASlot()
    {
        var neck = HeadNeck.Point(Eyes, Quaternion.Identity, BodySlotLayout.NeckFromHead, 1f);
        var aim = RaisedRead.Aim(Eyes, Vector3.UnitZ);
        Assert.True(
            Vector3.Distance(aim, ReadZone.Spot(Eyes, Vector3.UnitZ)) <= ReadZone.Radius - 0.01f
        );

        foreach (var layout in BodySlotLayout.Names)
        {
            var slots = BodySlotLayout.Create(layout, BodySlotLayout.MaxHotbar, SlotRadius, 0f);
            var anchors = new Vector3[slots.Length];
            for (int i = 0; i < slots.Length; i++)
                anchors[i] = BodySlotLayout.Anchor(neck, 0f, slots[i]);

            // 0.1 and 0.2: a shrunk held book at a large rig scale (Manual WorldScale 0.6 gives about 0.24).
            foreach (float lead in new[] { 0.1f, 0.2f, 0.25f, 0.35f, 0.44f, 0.5f })
            {
                foreach (var outward in new[] { Right, -Right })
                {
                    var dir = RaisedRead.Lead(Vector3.UnitZ, outward);
                    Assert.InRange(dir.Length(), 0.999f, 1.001f);
                    Assert.True(dir.Y > 0f, "the book tilts up");

                    var hand = aim - dir * lead;
                    float d = Vector3.Distance(hand, Eyes);
                    Assert.True(
                        d <= HeadUseReach.Enter - 0.01f,
                        $"{layout} lead {lead}: hand {d:0.000} m from the eyes"
                    );
                    Assert.True(HeadUseReach.HandReaches(UseGesture.Read, d, false));
                    Assert.True(
                        Vector3.Dot(hand - Eyes, Vector3.UnitZ) >= AheadOfFace,
                        $"{layout} lead {lead}: hand not in front of the face"
                    );
                    Assert.True(
                        Vector3.Dot(hand - Eyes, outward) > 0f,
                        $"{layout} lead {lead}: hand not out to its own side"
                    );
                    Assert.Equal(
                        -1,
                        BodySlotLayout.Find(
                            hand,
                            anchors,
                            slots,
                            slots.Length,
                            ReleaseReach,
                            neck,
                            0f
                        )
                    );
                }
            }
        }
    }

    /// <summary>Plays an item that arrives in the hand 6 cm from <paramref name="rest"/> (past
    /// <see cref="HandStill.Radius"/>), moves to <paramref name="rest"/> and stays there <paramref name="seconds"/>, its
    /// contact true every frame. Seconds until the use started, or -1 if it never did.</summary>
    private static float RestWithContact(
        SelfUseDwell use,
        UseGesture gesture,
        Vector3 rest,
        float seconds
    )
    {
        use.Arrive(rest + new Vector3(0f, -(HandStill.Radius + 0.01f), 0f));
        float d = Vector3.Distance(rest, Eyes);
        for (float t = 0f; t < seconds; t += Dt)
        {
            if (use.Update(rest, HeadUseReach.HandReaches(gesture, d, use.Active), false, Dt))
                return t;
        }
        return -1f;
    }

    [Fact]
    public void RestingChestHighNeverStartsTheUse()
    {
        var chest = new SelfUseDwell { Dwell = SelfUseDwell.FaceDwell };
        Assert.Equal(-1f, RestWithContact(chest, UseGesture.Commune, ChestHigh, 2f));
        Assert.False(chest.Active);

        var face = new SelfUseDwell { Dwell = SelfUseDwell.FaceDwell };
        float started = RestWithContact(face, UseGesture.Commune, Eyes + Vector3.UnitZ * 0.12f, 2f);
        Assert.InRange(started, SelfUseDwell.FaceDwell - Dt, SelfUseDwell.FaceDwell + 2f * Dt);
        Assert.True(face.Active);
    }

    [Fact]
    public void LoweredToChestHighEndsAUseUnderWay()
    {
        var use = new SelfUseDwell { Dwell = SelfUseDwell.MouthDwell };
        var mouth = Eyes + MouthGesture.DefaultOffset;
        Assert.True(RestWithContact(use, UseGesture.Eat, mouth, 1f) >= 0f);
        Assert.True(use.Active);

        bool reach = HeadUseReach.HandReaches(
            UseGesture.Eat,
            Vector3.Distance(ChestHigh, Eyes),
            use.Active
        );
        Assert.False(use.Update(ChestHigh, reach, putAway: false, Dt));
        Assert.False(use.Active);
    }

    /// <summary>Frames <paramref name="nudge"/> shows over <paramref name="seconds"/> of rest at
    /// <paramref name="hand"/>, the item at the head; <paramref name="first"/> is when it first showed, or -1.</summary>
    private static int Told(
        ReachNudge nudge,
        UseGesture use,
        Vector3 hand,
        float seconds,
        out float first,
        bool contact = true,
        bool underWay = false
    )
    {
        int shown = 0;
        first = -1f;
        float d = Vector3.Distance(hand, Eyes);
        for (float t = 0f; t < seconds; t += Dt)
        {
            if (!nudge.Update(hand, contact, use, d, underWay, Dt))
                continue;
            shown++;
            if (first < 0f)
                first = t;
        }
        return shown;
    }

    /// <summary>A hand just past <see cref="HeadUseReach.Enter"/>, 0.44 m from the eyes.</summary>
    private static readonly Vector3 JustLow = Eyes + new Vector3(0.2f, -0.3f, 0.25f);

    [Fact]
    public void ChestHighRestIsNeverNudged()
    {
        Assert.True(Vector3.Distance(ChestHigh, Eyes) > ReachNudge.Band);
        foreach (var use in HeadUses)
            Assert.Equal(0, Told(new ReachNudge(), use, ChestHigh, 3f, out _));
    }

    [Fact]
    public void ANearMissRestIsToldOnce()
    {
        float d = Vector3.Distance(JustLow, Eyes);
        Assert.InRange(d, HeadUseReach.Exit - 0.02f, ReachNudge.Band);
        var nudge = new ReachNudge { Dwell = SelfUseDwell.MouthDwell };
        int shown = Told(nudge, UseGesture.Read, JustLow, 4f, out float first);
        Assert.InRange(first, SelfUseDwell.MouthDwell - Dt, SelfUseDwell.MouthDwell + 2f * Dt);
        Assert.InRange(shown * Dt, ReachNudge.Show - 2f * Dt, ReachNudge.Show + 2f * Dt);
        // Still resting: told already.
        Assert.Equal(0, Told(nudge, UseGesture.Read, JustLow, 2f, out _));
        // A move starts a new rest, which is told again.
        Assert.False(
            nudge.Update(JustLow + Vector3.UnitX * 0.1f, true, UseGesture.Read, d, false, Dt)
        );
        Assert.True(Told(nudge, UseGesture.Read, JustLow + Vector3.UnitX * 0.1f, 2f, out _) > 0);
    }

    [Fact]
    public void InReachUnderWayOrOffTheHeadIsNotNudged()
    {
        var reaches = Eyes + new Vector3(0.15f, -0.2f, 0.2f);
        Assert.True(Vector3.Distance(reaches, Eyes) < HeadUseReach.Enter);
        Assert.Equal(0, Told(new ReachNudge(), UseGesture.Eat, reaches, 2f, out _));
        // An eat under way holds out to Exit: nothing to tell.
        Assert.Equal(0, Told(new ReachNudge(), UseGesture.Eat, JustLow, 2f, out _, underWay: true));
        // A drink has no hand rule; an item away from the head has nothing to start.
        Assert.Equal(0, Told(new ReachNudge(), UseGesture.Drink, JustLow, 2f, out _));
        Assert.Equal(
            0,
            Told(new ReachNudge(), UseGesture.Read, JustLow, 2f, out _, contact: false)
        );
    }

    [Fact]
    public void BigFoodHeldNaturallyStillEats_TheChestHighHoldDoesNot()
    {
        // Far end at the lips with the food between hand and mouth: the hand about 0.45 m out.
        Assert.True(HeadUseReach.HandReaches(UseGesture.Eat, 0.45f, underWay: false));
        Assert.True(HeadUseReach.HandReaches(UseGesture.Inflate, 0.45f, underWay: false));
        // The lethal uses stay strict at the same distance.
        Assert.False(HeadUseReach.HandReaches(UseGesture.Commune, 0.45f, underWay: false));
        Assert.False(HeadUseReach.HandReaches(UseGesture.Read, 0.45f, underWay: false));
        // Chest-high never starts or keeps an eat.
        Assert.False(HeadUseReach.HandReaches(UseGesture.Eat, 0.527f, underWay: false));
        Assert.False(HeadUseReach.HandReaches(UseGesture.Eat, 0.527f, underWay: true));
    }

    [Fact]
    public void ByEdge_OnlyFoodThatCannotEatByItsMiddle()
    {
        // The half coconut and turkey egg at game size lead about 0.5 m from the grip (vr.12, #258); an apple 0.26 m.
        Assert.True(HeadUseReach.ByEdge(0.52f));
        Assert.True(HeadUseReach.ByEdge(0.44f));
        Assert.False(HeadUseReach.ByEdge(0.20f));
        float limit = HeadUseReach.FoodEnter - HeadUseReach.EyesToMouth;
        Assert.False(HeadUseReach.ByEdge(limit - 0.001f));
        Assert.True(HeadUseReach.ByEdge(limit + 0.001f));
    }

    /// <summary>Food the hand rule keeps (#229) can always eat with its middle at the mouth, from any side.</summary>
    [Fact]
    public void SmallFoodAlwaysEatsWithItsMiddleAtTheMouth()
    {
        float limit = HeadUseReach.FoodEnter - HeadUseReach.EyesToMouth;
        for (int x = -1; x <= 1; x++)
        for (int y = -1; y <= 1; y++)
        for (int z = -1; z <= 1; z++)
        {
            if (x == 0 && y == 0 && z == 0)
                continue;
            var dir = Vector3.Normalize(new Vector3(x, y, z));
            for (float lead = 0f; lead <= limit; lead += 0.01f)
            {
                Assert.False(HeadUseReach.ByEdge(lead));
                float hand = (MouthGesture.DefaultOffset - lead * dir).Length();
                Assert.True(
                    HeadUseReach.HandReaches(UseGesture.Eat, hand, false),
                    $"lead {lead:0.00} along {dir}: hand {hand:0.000} m"
                );
            }
        }
    }

    /// <summary>A big food measured by its edge: in the eat gate's mouth zone (enter <see cref="MouthGesture.Radius"/>,
    /// keep <see cref="MouthGesture.ExitRadius"/>) the edge is never farther from the eyes than the zone's far side, so
    /// its edge at the lips alone decides; by the hand the half coconut read 0.738 m there (vr.12, #258).</summary>
    [Fact]
    public void BigFoodEatsWithItsEdgeAtTheLips()
    {
        var zone = new MouthGesture();
        float enter = HeadUseReach.EyesToMouth + zone.Radius;
        float keep = HeadUseReach.EyesToMouth + zone.ExitRadius;
        Assert.InRange(keep, 0.26f, 0.27f);
        Assert.True(HeadUseReach.HandReaches(UseGesture.Eat, enter, false));
        Assert.True(HeadUseReach.HandReaches(UseGesture.Eat, keep, false));
        Assert.True(HeadUseReach.HandReaches(UseGesture.Eat, keep, true));
        Assert.True(HeadUseReach.HandReaches(UseGesture.Eat, 0.27f, false));
        Assert.False(HeadUseReach.HandReaches(UseGesture.Eat, 0.738f, false));
    }

    [Fact]
    public void Beside_DropsTheSideOfAnEdgeHeldBook() =>
        // Half a spread to the side and 0.3 m ahead reads as 0.3 m.
        Assert.Equal(0.3f, HeadUseReach.Beside(new Vector3(0.45f, 0f, 0.3f), Right), 4);

    [Fact]
    public void Beside_ALowHandStillReadsItsFullDistance()
    {
        var low = new Vector3(0f, -0.5f, 0.2f);
        Assert.Equal(low.Length(), HeadUseReach.Beside(low, Right), 4);
    }

    /// <summary>The left hand holds a book's back cover beside the spine, about 0.14 m behind the page; the right hand
    /// holds the outer edge, beside it. With the open spread's middle at the same (mirrored) place before the eyes,
    /// both hands read at the same distance, and the right hand's reach is the width-only one it always had.</summary>
    [Theory]
    [InlineData(0.75f, 0f)]
    [InlineData(1f, 0f)]
    [InlineData(0.75f, 0.05f)]
    [InlineData(1f, 0.08f)]
    public void Read_LeftAndRightHandsReadAtTheSameDistance(float factor, float outward)
    {
        Assert.True(BookGrip.TryGet("BookOfBones", out var e));
        // The book faces the eyes: its width along +X, spine up, cover R's thin axis ahead (away from the reader).
        Vector3 World(Vector3 item) =>
            Vector3.Dot(item, e.U) * Vector3.UnitX
            + Vector3.Dot(item, e.V) * Vector3.UnitY
            + Vector3.Dot(item, e.N) * Vector3.UnitZ;
        var spot = ReadZone.Spot(Eyes, Vector3.UnitZ);
        float Reach(bool left)
        {
            // The middle sits out to the holding hand's side, mirrored between hands.
            var middle = spot + (left ? -outward : outward) * Vector3.UnitX;
            var lead = factor * World(e.OpenOffset(BookHold.Edge, left, factor));
            var hand = middle - lead;
            return HeadUseReach.Read(hand - Eyes, lead, Right);
        }
        float right = Reach(false);
        Assert.Equal(right, Reach(true), 2);
        var rightLead = factor * World(e.OpenOffset(BookHold.Edge, false, factor));
        var rightHand = spot + outward * Vector3.UnitX - rightLead;
        Assert.Equal(HeadUseReach.Beside(rightHand - Eyes, Right), right, 2);
        Assert.True(right <= HeadUseReach.Enter, $"the read spot reads {right:0.000} m");
    }

    [Fact]
    public void Beside_TheAxisLengthDoesNotMatter()
    {
        var hand = new Vector3(0.45f, -0.1f, 0.3f);
        Assert.Equal(HeadUseReach.Beside(hand, Right), HeadUseReach.Beside(hand, -3f * Right), 4);
        Assert.Equal(hand.Length(), HeadUseReach.Beside(hand, Vector3.Zero), 4);
    }
}
