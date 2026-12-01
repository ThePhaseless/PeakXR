namespace PeakXR.Core.Tests;

/// <summary>The pack carried in one hand (plan 2.3): every row of the per-frame table, in each hand.</summary>
public class PackCarryTests
{
    // Late in a session, so float rounding of the timers shows.
    const float T0 = 3000f;

    /// <summary>Worn carry, the other hand empty (nothing selected), the carrying grip closed, standing.</summary>
    static CarryFrame Worn(float now) =>
        new()
        {
            Now = now,
            SlotFilled = true,
            SelectedNone = true,
            GripClosed = true,
            Conscious = true,
            Gate = true,
            CanDrop = true,
            CanPocket = true,
            ReleaseToDrop = true,
        };

    /// <summary>Held carry: slot 3 selected, the pack is the current item.</summary>
    static CarryFrame Held(float now) =>
        Worn(now) with
        {
            PackSelected = true,
            SelectedNone = false,
        };

    /// <summary>Worn carry with an item in the other hand.</summary>
    static CarryFrame Holding(float now) =>
        Worn(now) with
        {
            OtherHolds = true,
            SelectedNone = false,
        };

    static PackCarry Begun(bool left, bool gripClosed = true, bool otherEmpty = false)
    {
        var c = new PackCarry();
        c.Begin(left, T0, gripClosed, otherEmpty);
        return c;
    }

    [Fact]
    public void NoCarry_DoesNothing()
    {
        var c = new PackCarry();
        Assert.False(c.Active);
        Assert.Equal(CarryAct.None, c.Step(Held(T0) with { GripClosed = false }));
        Assert.Equal(CarryAct.None, c.Step(Worn(T0) with { SlotFilled = false }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Begin_TakesTheHand(bool left)
    {
        var c = Begun(left);
        Assert.True(c.Active);
        Assert.Equal(left ? 0 : 1, c.Hand);
        Assert.Equal(left, c.Left);
        Assert.True(c.GripSeen);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AfterEnd_EveryFrameIsNone_EvenWithSlot3StillSelected(bool left)
    {
        var c = Begun(left);
        c.End();
        Assert.False(c.Active);
        Assert.Equal(-1, c.Hand);
        Assert.Equal(CarryAct.None, c.Step(Held(T0 + 0.1f)));
        Assert.Equal(CarryAct.None, c.Step(Held(T0 + 0.2f) with { GripClosed = false }));
        Assert.Equal(CarryAct.None, c.Step(Worn(T0 + 2f) with { GripClosed = false }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Row2_SlotEmptied_Ends(bool left)
    {
        var c = Begun(left);
        Assert.Equal(CarryAct.End, c.Step(Held(T0) with { SlotFilled = false }));
        Assert.False(c.Active);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Row3_GateOff_Ends(bool left)
    {
        var c = Begun(left);
        Assert.Equal(CarryAct.End, c.Step(Worn(T0) with { Gate = false }));
        Assert.False(c.Active);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Row4_PassOutWorn_EndsAndArmsTheDropOnce(bool left)
    {
        var c = Begun(left);
        Assert.Equal(CarryAct.End, c.Step(Holding(T0) with { Conscious = false }));
        Assert.False(c.Active);
        Assert.True(c.PassOutDrop(T0 + 5f));
        Assert.False(c.PassOutDrop(T0 + 5.1f));
    }

    [Fact]
    public void Row4_PassOutHeld_ArmsNothing_TheGameDropsAHeldPack()
    {
        var c = Begun(true);
        Assert.Equal(CarryAct.End, c.Step(Held(T0) with { Conscious = false }));
        Assert.False(c.PassOutDrop(T0 + 1f));
    }

    [Fact]
    public void Row4_ThePassOutArm_ExpiresAt10s()
    {
        var c = Begun(false);
        c.Step(Holding(T0) with { Conscious = false });
        Assert.False(c.PassOutDrop(T0 + PackCarry.PassOutWindow + 0.01f));
    }

    [Fact]
    public void End_KeepsThePassOutArm_DisarmDropsIt()
    {
        // The plugin cleans up after row 4's End act: the arm must survive that.
        var c = Begun(true);
        c.Step(Holding(T0) with { Conscious = false });
        c.End();
        Assert.True(c.PassOutDrop(T0 + 1f));

        c = Begun(true);
        c.Step(Holding(T0) with { Conscious = false });
        c.Disarm();
        Assert.False(c.PassOutDrop(T0 + 1f));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Row5_ClimbOrFriendCarry_EndsWithThePackWorn(bool left)
    {
        var c = Begun(left);
        Assert.Equal(CarryAct.End, c.Step(Holding(T0) with { Climbing = true }));
        c = Begun(left);
        Assert.Equal(CarryAct.End, c.Step(Held(T0) with { CarryingFriend = true }));
        Assert.False(c.Active);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Row5_WornAndNotPocketable_DropsBelowTheHand(bool left)
    {
        var c = Begun(left);
        Assert.Equal(
            CarryAct.DropBelow,
            c.Step(Holding(T0) with { Climbing = true, CanPocket = false })
        );
        Assert.False(c.Active);
        // Held: the game's own EquipSlot(None) puts it away; nothing to drop.
        c = Begun(left);
        Assert.Equal(CarryAct.End, c.Step(Held(T0) with { Climbing = true, CanPocket = false }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClimbingWinsOverARelease(bool left)
    {
        var c = Begun(left);
        Assert.Equal(
            CarryAct.End,
            c.Step(Holding(T0) with { GripClosed = false, Climbing = true })
        );
        c = Begun(left);
        Assert.Equal(
            CarryAct.End,
            c.Step(Holding(T0) with { GripClosed = false, InZone = true, CarryingFriend = true })
        );
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Row6_HeldRelease_KeepsTheCarry_AndASecondReleaseNeedsANewClose(bool left)
    {
        var c = Begun(left);
        Assert.Equal(CarryAct.None, c.Step(Held(T0)));
        Assert.Equal(CarryAct.None, c.Step(Held(T0 + 0.1f) with { GripClosed = false }));
        Assert.True(c.Active);
        Assert.False(c.GripSeen);
        // Still open: no second release, even in the zone.
        Assert.Equal(
            CarryAct.None,
            c.Step(Held(T0 + 0.2f) with { GripClosed = false, InZone = true })
        );
        Assert.False(c.GripSeen);
        Assert.Equal(CarryAct.None, c.Step(Held(T0 + 0.3f)));
        Assert.True(c.GripSeen);
        Assert.Equal(CarryAct.None, c.Step(Held(T0 + 0.4f) with { GripClosed = false }));
        Assert.True(c.Active);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Row6_ThenTheSlotEmpties_EndsAtRow2(bool left)
    {
        // A held drop or throw: the game's release runs this frame, the slot is empty the next.
        var c = Begun(left);
        Assert.Equal(CarryAct.None, c.Step(Held(T0) with { GripClosed = false }));
        Assert.Equal(
            CarryAct.End,
            c.Step(Worn(T0 + 0.02f) with { GripClosed = false, SlotFilled = false })
        );
        Assert.False(c.Active);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Row7_WornReleaseInTheZone_Wears(bool left)
    {
        var c = Begun(left);
        Assert.Equal(CarryAct.Wear, c.Step(Holding(T0) with { GripClosed = false, InZone = true }));
        Assert.False(c.Active);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Row8_WornReleaseElsewhere_Drops(bool left)
    {
        var c = Begun(left);
        Assert.Equal(CarryAct.Drop, c.Step(Holding(T0) with { GripClosed = false }));
        Assert.False(c.Active);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Row8_AKeptPack_IsRefused_AndStaysUntilANewClose(bool left)
    {
        var c = Begun(left);
        Assert.Equal(
            CarryAct.RefuseDrop,
            c.Step(Holding(T0) with { GripClosed = false, CanDrop = false })
        );
        Assert.True(c.Active);
        Assert.False(c.GripSeen);
        Assert.Equal(
            CarryAct.None,
            c.Step(Holding(T0 + 0.1f) with { GripClosed = false, CanDrop = false })
        );
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void Row8_ReleaseToDropOff_PutsThePackBackOn_NeverDropsOrRefuses(bool left, bool canDrop)
    {
        var c = Begun(left);
        Assert.Equal(
            CarryAct.Wear,
            c.Step(
                Holding(T0) with
                {
                    GripClosed = false,
                    ReleaseToDrop = false,
                    CanDrop = canDrop,
                }
            )
        );
        Assert.False(c.Active);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACarryBegunWithTheGripOpen_EndsOnlyAfterACloseAndOpen(bool left)
    {
        // Held X: the pack comes into an open hand.
        var c = Begun(left, gripClosed: false);
        Assert.False(c.GripSeen);
        Assert.Equal(CarryAct.None, c.Step(Held(T0) with { GripClosed = false }));
        // The other hand takes an item: Worn, still open, no release.
        Assert.Equal(
            CarryAct.None,
            c.Step(Holding(T0 + 0.1f) with { GripClosed = false, InZone = true })
        );
        Assert.Equal(CarryAct.None, c.Step(Holding(T0 + 0.2f) with { GripClosed = false }));
        Assert.True(c.Active);
        Assert.Equal(CarryAct.None, c.Step(Holding(T0 + 0.3f)));
        Assert.Equal(CarryAct.Drop, c.Step(Holding(T0 + 0.4f) with { GripClosed = false }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Row9_HeldXPutsThePackAway_EndsTheCarry(bool left)
    {
        var c = Begun(left);
        Assert.Equal(CarryAct.None, c.Step(Held(T0)));
        Assert.Equal(CarryAct.End, c.Step(Worn(T0 + 0.1f)));
        Assert.False(c.Active);
    }

    [Fact]
    public void Row9_AnItemTakingTheHands_IsNotAPutAway()
    {
        // The other hand grabs: vanilla's EquipSlot(k) replaces the held pack, so slot k, not none, is selected.
        var c = Begun(true);
        Assert.Equal(CarryAct.None, c.Step(Held(T0)));
        Assert.Equal(CarryAct.None, c.Step(Holding(T0 + 0.1f)));
        Assert.True(c.Active);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Row9_ACarryMadeDeselect_IsNotAPutAway(bool left)
    {
        var c = Begun(left);
        c.Step(Held(T0));
        c.TakePending = true;
        Assert.Equal(CarryAct.PressToWorn, c.Step(Held(T0 + 0.1f)));
        // The take still waits: not a put-away.
        Assert.Equal(CarryAct.None, c.Step(Worn(T0 + 0.15f)));
        Assert.True(c.Active);

        // Within 0.5 s of the carry's own press, even with the take already gone.
        c = Begun(left);
        c.Step(Held(T0));
        c.TakePending = true;
        Assert.Equal(CarryAct.PressToWorn, c.Step(Held(T0 + 0.1f)));
        c.TakePending = false;
        Assert.Equal(CarryAct.None, c.Step(Worn(T0 + 0.5f)));
        Assert.True(c.Active);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Row10_APendingTake_SwitchesHeldToWorn(bool left)
    {
        var c = Begun(left);
        c.TakePending = true;
        Assert.Equal(CarryAct.PressToWorn, c.Step(Held(T0)));
        Assert.Equal(T0, c.LastPress);
        // The key has not landed yet: 0.3 s between carry presses.
        Assert.Equal(CarryAct.None, c.Step(Held(T0 + 0.2f)));
        Assert.Equal(CarryAct.PressToWorn, c.Step(Held(T0 + 0.31f)));
    }

    [Fact]
    public void Row10_WaitsOnTheSwitchGates()
    {
        var c = Begun(false);
        c.TakePending = true;
        Assert.Equal(CarryAct.None, c.Step(Held(T0) with { SwitchBlocked = true }));
        Assert.Equal(CarryAct.None, c.Step(Held(T0 + 0.1f) with { TempBusy = true }));
        Assert.Equal(CarryAct.PressToWorn, c.Step(Held(T0 + 0.2f)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Row11_TheOtherHandEmpty_SelectsThePackOnTheFirstFrame(bool left)
    {
        var c = Begun(left, otherEmpty: true);
        Assert.Equal(CarryAct.PressToHeld, c.Step(Worn(T0)));
        Assert.Equal(T0, c.LastPress);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Row11_NoWornToHeld_Inside1sOfIdle(bool left)
    {
        var c = Begun(left);
        Assert.Equal(CarryAct.None, c.Step(Worn(T0 + 0.5f)));
        Assert.Equal(CarryAct.None, c.Step(Worn(T0 + 0.99f)));
        Assert.Equal(CarryAct.PressToHeld, c.Step(Worn(T0 + 1f)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Row11_AHeldItemOrALaserOnThePanel_RestartsTheIdle(bool left)
    {
        var c = Begun(left, otherEmpty: true);
        Assert.Equal(CarryAct.None, c.Step(Holding(T0)));
        Assert.Equal(CarryAct.None, c.Step(Holding(T0 + 2f)));
        Assert.Equal(CarryAct.None, c.Step(Worn(T0 + 2.5f) with { OtherOnPanel = true }));
        Assert.Equal(CarryAct.None, c.Step(Worn(T0 + 3.4f)));
        Assert.Equal(CarryAct.PressToHeld, c.Step(Worn(T0 + 3.5f)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Row11_NoSelect_WhileTempSlotBusy_SwitchBlocked_OrATakeWaits(bool left)
    {
        var c = Begun(left, otherEmpty: true);
        Assert.Equal(CarryAct.None, c.Step(Worn(T0) with { TempBusy = true }));
        Assert.Equal(CarryAct.None, c.Step(Worn(T0 + 0.1f) with { SwitchBlocked = true }));
        c.TakePending = true;
        Assert.Equal(CarryAct.None, c.Step(Worn(T0 + 0.2f)));
        c.TakePending = false;
        Assert.Equal(CarryAct.PressToHeld, c.Step(Worn(T0 + 0.3f)));
    }

    [Fact]
    public void Row11_PressesAre0_3sApart()
    {
        var c = Begun(true, otherEmpty: true);
        Assert.Equal(CarryAct.PressToHeld, c.Step(Worn(T0)));
        // The pack has not arrived yet.
        Assert.Equal(CarryAct.None, c.Step(Worn(T0 + 0.29f)));
        // 0.31: 3000.3f rounds below 0.3 s after 3000.
        Assert.Equal(CarryAct.PressToHeld, c.Step(Worn(T0 + 0.31f)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Row11_AClosedGripCarriesItsReleaseIntoHeld_SoALetGoAwayDrops(bool left)
    {
        // A ground grip or fallback interact with an item in the other hand: Worn, grip closed.
        var c = Begun(left);
        Assert.Equal(CarryAct.None, c.Step(Holding(T0)));
        // The item goes into a pocket; a second later the pack comes into the hand, grip still closed.
        Assert.Equal(CarryAct.None, c.Step(Worn(T0 + 0.5f)));
        Assert.Equal(CarryAct.PressToHeld, c.Step(Worn(T0 + 1.5f)));
        Assert.True(c.GripSeen);
        Assert.Equal(CarryAct.None, c.Step(Held(T0 + 1.55f)));
        // Let go away from the back: the game's held release drops it (row 6 sends nothing), then the slot empties.
        Assert.Equal(CarryAct.None, c.Step(Held(T0 + 2f) with { GripClosed = false }));
        Assert.True(c.Active);
        Assert.Equal(
            CarryAct.End,
            c.Step(Worn(T0 + 2.02f) with { GripClosed = false, SlotFilled = false })
        );
    }

    [Fact]
    public void Row12_OtherwiseNothing()
    {
        var c = Begun(false);
        Assert.Equal(CarryAct.None, c.Step(Holding(T0)));
        Assert.Equal(CarryAct.None, c.Step(Held(T0 + 5f)));
    }

    [Fact]
    public void Start_RefusesAClimberFirst_ThenTheSwitchGate()
    {
        Assert.Equal(
            DenyReason.NotWhileClimbing,
            PackCarryRules.Start(climbing: true, blocked: true, DenyReason.TooSoon)
        );
        Assert.Equal(
            DenyReason.TooSoon,
            PackCarryRules.Start(climbing: false, blocked: true, DenyReason.TooSoon)
        );
        Assert.Equal(
            DenyReason.None,
            PackCarryRules.Start(climbing: false, blocked: false, DenyReason.TooSoon)
        );
    }
}
