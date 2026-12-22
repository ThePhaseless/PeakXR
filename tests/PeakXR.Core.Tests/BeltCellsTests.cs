namespace PeakXR.Core.Tests;

/// <summary>The states of the owner's drawing (#445, #464): a compass, a gap, an apple, then the pack.</summary>
public class BeltCellsTests
{
    const int Compass = 0;
    const int Gap = 1;
    const int Apple = 2;
    const int ShoulderLeft = 3;
    const int ShoulderRight = 4;
    const int Pack = 5;
    const byte PackSlot = BodySlotLayout.MaxHotbar;

    static BodySlot Slot(byte gameSlot) => new(gameSlot, default, 0.1f);

    static readonly BodySlot[] Slots =
    {
        Slot(0),
        Slot(1),
        Slot(2),
        Slot(PackSlot),
        Slot(PackSlot),
        Slot(PackSlot),
    };

    // Only the compass's and the apple's positions hold an item, and the pack is worn.
    static BeltCell At(int i, in BeltScene s, BodySlot[] slots = null) =>
        BeltCells.At(slots ?? Slots, i, s, s.Stow >= 0 && s.Stow != Gap);

    static void Fills(
        in BeltScene s,
        CellFill compass = CellFill.None,
        CellFill gap = CellFill.None,
        CellFill apple = CellFill.None,
        CellFill pack = CellFill.None
    ) =>
        Assert.Equal(
            (compass, gap, apple, pack),
            (At(Compass, s).Fill, At(Gap, s).Fill, At(Apple, s).Fill, At(Pack, s).Fill)
        );

    static void Icons(in BeltScene s, byte compass = 0, byte gap = 1, byte apple = 2)
    {
        Assert.Equal(
            (compass, gap, apple),
            (At(Compass, s).Shows, At(Gap, s).Shows, At(Apple, s).Shows)
        );
        Assert.Equal(PackSlot, At(Pack, s).Shows);
    }

    static void Reds(in BeltScene s, bool items = false, bool pack = false) =>
        Assert.Equal(
            (items, items, items, pack),
            (At(Compass, s).Red, At(Gap, s).Red, At(Apple, s).Red, At(Pack, s).Red)
        );

    static void BadgeOnlyAt(in BeltScene s, int at)
    {
        for (int i = 0; i < Slots.Length; i++)
            Assert.Equal(i == at, At(i, s).Badge);
    }

    static BeltScene AppleOut()
    {
        var s = BeltScene.None;
        s.Out = Apple;
        return s;
    }

    static BeltScene BothOut()
    {
        var s = AppleOut();
        s.PackOut = true;
        return s;
    }

    // ---- One hand (belt-states drawing, 1 to 10)

    [Fact]
    public void S01_AllPutAway_NoFill()
    {
        var s = BeltScene.None;
        Fills(s);
        Icons(s);
        Reds(s);
        BadgeOnlyAt(s, -1);
        for (int i = 0; i < Slots.Length; i++)
            Assert.False(At(i, s).Out);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void S02_EmptyHandOverAnItem_Grey(bool left)
    {
        var s = BeltScene.None;
        if (left)
            s.TakeLeft = Apple;
        else
            s.TakeRight = Apple;
        Fills(s, apple: CellFill.Acts);
        Icons(s);
        Assert.False(At(Apple, s).Out);
    }

    [Fact]
    public void S03_ItemInHand_White()
    {
        var s = AppleOut();
        Fills(s, apple: CellFill.Out);
        Icons(s);
        Assert.True(At(Apple, s).Out);
        Assert.False(At(Compass, s).Out);
    }

    [Fact]
    public void S04_ItemOverAFreePosition_GreyThereWithItsIcon_WhiteAtItsOwn()
    {
        var s = AppleOut();
        s.Stow = Gap;
        Fills(s, gap: CellFill.Acts, apple: CellFill.Out);
        Icons(s, gap: 2);
        BadgeOnlyAt(s, -1);
    }

    [Fact]
    public void S05_ItemOverItsOwnPosition_GreyNotWhite()
    {
        var s = AppleOut();
        s.Stow = Apple;
        Fills(s, apple: CellFill.Acts);
        Icons(s);
        Assert.True(At(Apple, s).Out);
    }

    [Fact]
    public void S06_ItemOverATakenPosition_BothGreyWithTheIconsTheyWillHold()
    {
        var s = AppleOut();
        s.Stow = Compass;
        Fills(s, compass: CellFill.Acts, apple: CellFill.Acts);
        Icons(s, compass: 2, apple: 0);
    }

    [Fact]
    public void S07_EmptyHandOverThePack_Grey()
    {
        var s = BeltScene.None;
        s.TakeRight = Pack;
        Fills(s, pack: CellFill.Acts);
        Icons(s);
        BadgeOnlyAt(s, -1);
    }

    [Fact]
    public void S08_PackInHand_White_AndGreyOverItsSlot()
    {
        var s = BeltScene.None;
        s.PackOut = true;
        Fills(s, pack: CellFill.Out);
        Assert.True(At(Pack, s).Out);
        s.Stow = Pack;
        Fills(s, pack: CellFill.Acts);
        BadgeOnlyAt(s, -1);
    }

    [Fact]
    public void S09_ItemOverThePack_PackGreyWithTheItemAsBadge()
    {
        var s = AppleOut();
        s.Stow = Pack;
        Fills(s, apple: CellFill.Out, pack: CellFill.Acts);
        Icons(s);
        BadgeOnlyAt(s, Pack);
    }

    [Fact]
    public void S10_OverflowItem_EveryPositionRed_NotThePack()
    {
        var s = BeltScene.None;
        s.Full = true;
        Fills(s);
        Icons(s);
        Reds(s, items: true);
    }

    // ---- The pack in one hand, an item in the other (two-hands drawing, 1 to 6)

    [Fact]
    public void T1_BothOut_BothWhite()
    {
        var s = BothOut();
        Fills(s, apple: CellFill.Out, pack: CellFill.Out);
        Icons(s);
    }

    [Fact]
    public void T2_ItemOverAFreePosition_PackStaysWhite()
    {
        var s = BothOut();
        s.Stow = Gap;
        Fills(s, gap: CellFill.Acts, apple: CellFill.Out, pack: CellFill.Out);
        Icons(s, gap: 2);
    }

    [Fact]
    public void T3_PackOverItsSlot_GreyWithoutABadge_ItemStaysWhite()
    {
        var s = BothOut();
        s.StowOther = Pack;
        Fills(s, apple: CellFill.Out, pack: CellFill.Acts);
        BadgeOnlyAt(s, -1);
    }

    [Fact]
    public void T4_ItemOverTheCarriedPacksSlot_GreyWithTheBadge()
    {
        var s = BothOut();
        s.Stow = Pack;
        Fills(s, apple: CellFill.Out, pack: CellFill.Acts);
        BadgeOnlyAt(s, Pack);
    }

    [Fact]
    public void T5_BothHandsActing_TwoGreys()
    {
        var s = BothOut();
        s.Stow = Gap;
        s.StowOther = Pack;
        Fills(s, gap: CellFill.Acts, apple: CellFill.Out, pack: CellFill.Acts);
        Icons(s, gap: 2);
        BadgeOnlyAt(s, -1);
    }

    /// <summary>The pack does not fit an item position, so the caller names the pack's own slot: the cell under the hand
    /// is not told apart from any other.</summary>
    [Fact]
    public void T6_PackOverAnItemPosition_OnlyThePacksCellTurnsGrey()
    {
        var beside = BothOut();
        beside.StowOther = Pack;
        Assert.Equal(CellFill.None, At(Gap, beside).Fill);
        Assert.Equal(CellFill.Acts, At(Pack, beside).Fill);

        var alone = BeltScene.None;
        alone.PackOut = true;
        alone.Stow = Pack;
        Fills(alone, pack: CellFill.Acts);
        Icons(alone);
        BadgeOnlyAt(alone, -1);
    }

    // ---- Beyond the drawings

    [Fact]
    public void EmptyHandOverOneSlot_WhileTheOtherHandHoldsAnItem()
    {
        var s = AppleOut();
        s.TakeLeft = Compass;
        Fills(s, compass: CellFill.Acts, apple: CellFill.Out);
        Icons(s);
    }

    [Fact]
    public void RefusalAtThePack_LeavesTheItemFramesAlone()
    {
        var s = AppleOut();
        s.Refused = Pack;
        Fills(s, apple: CellFill.Out);
        Reds(s, pack: true);
        Assert.False(At(ShoulderLeft, s).Red);
    }

    [Fact]
    public void RefusalAtAPosition_RedsEveryPosition_NotThePack()
    {
        var s = AppleOut();
        s.Refused = Gap;
        Fills(s, apple: CellFill.Out);
        Reds(s, items: true);
    }

    /// <summary>Three anchors answer to the pack's game slot; only the one the release lands at acts.</summary>
    [Fact]
    public void StashOverAShoulder_MarksThatAnchorOnly()
    {
        var s = AppleOut();
        s.Stow = ShoulderRight;
        Fills(s, apple: CellFill.Out);
        Assert.Equal(CellFill.None, At(ShoulderLeft, s).Fill);
        Assert.Equal(CellFill.Acts, At(ShoulderRight, s).Fill);
        BadgeOnlyAt(s, ShoulderRight);
    }

    [Fact]
    public void ReorderedBelt_ShowsGameSlotsNotPositions()
    {
        // The apple (game slot 2) was moved to the first position; the compass (0) now sits last.
        var slots = new[]
        {
            Slot(2),
            Slot(1),
            Slot(0),
            Slot(PackSlot),
            Slot(PackSlot),
            Slot(PackSlot),
        };
        var s = BeltScene.None;
        s.Out = 0;
        Assert.Equal(2, At(0, s, slots).Shows);
        s.Stow = 2;
        Assert.Equal(2, At(2, s, slots).Shows);
        Assert.Equal(0, At(0, s, slots).Shows);
        Assert.Equal(CellFill.Acts, At(0, s, slots).Fill);
    }
}
