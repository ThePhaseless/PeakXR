namespace PeakXR.Core.Tests;

public class SlotStowTests
{
    static StowFacts Belt() => new() { OwnSlot = true, CanPocket = true };

    static StowFacts Pack() =>
        new()
        {
            AtPack = true,
            PackZoneOn = true,
            OwnSlot = true,
            PackWorn = true,
            HasFreePocket = true,
            CanBackpack = true,
        };

    static (SlotRelease, DenyReason) Judge(StowFacts f) => (SlotStow.Verdict(f, out var why), why);

    [Fact]
    public void Belt_OwnSlotPocketable_Stows() =>
        Assert.Equal((SlotRelease.Stow, DenyReason.None), Judge(Belt()));

    [Fact]
    public void Belt_NotPocketable_IsCantHolsterEvenWhileBlocked()
    {
        var f = Belt();
        f.CanPocket = false;
        f.Blocked = DenyReason.TooSoon;
        Assert.Equal((SlotRelease.Refuse, DenyReason.CantHolster), Judge(f));
    }

    [Fact]
    public void Belt_OverflowItem_IsCantHolster()
    {
        var f = Belt();
        f.OwnSlot = false;
        Assert.Equal((SlotRelease.Refuse, DenyReason.CantHolster), Judge(f));
    }

    [Theory]
    [InlineData(DenyReason.TooSoon)]
    [InlineData(DenyReason.NotWhileClimbing)]
    public void Belt_Blocked_RefusesWithTheBlock(DenyReason block)
    {
        var f = Belt();
        f.Blocked = block;
        Assert.Equal((SlotRelease.Refuse, block), Judge(f));
    }

    [Fact]
    public void Belt_HeldPack_Stows()
    {
        // The selected pack (slot 3) at a belt slot presses key 3 and goes on the back (CharacterItems.cs:792-825).
        var f = Belt();
        f.HoldingPack = true;
        Assert.Equal((SlotRelease.Stow, DenyReason.None), Judge(f));
    }

    [Fact]
    public void Pack_ZoneOff_Passes()
    {
        var f = Pack();
        f.PackZoneOn = false;
        Assert.Equal((SlotRelease.Pass, DenyReason.None), Judge(f));
    }

    [Fact]
    public void Pack_HoldingPack_StowsWithoutAWornPack()
    {
        var f = Pack();
        f.HoldingPack = true;
        f.PackWorn = false;
        f.HasFreePocket = false;
        f.CanBackpack = false;
        Assert.Equal((SlotRelease.Stow, DenyReason.None), Judge(f));
    }

    [Fact]
    public void Pack_HoldingPackBlocked_RefusesWithTheBlock()
    {
        var f = Pack();
        f.HoldingPack = true;
        f.Blocked = DenyReason.TooSoon;
        Assert.Equal((SlotRelease.Refuse, DenyReason.TooSoon), Judge(f));
    }

    [Fact]
    public void Pack_NoPackWorn_Passes()
    {
        var f = Pack();
        f.PackWorn = false;
        f.Blocked = DenyReason.TooSoon;
        Assert.Equal((SlotRelease.Pass, DenyReason.None), Judge(f));
    }

    [Fact]
    public void Pack_BlockedBeforePackFullBeforeCantHolster()
    {
        var f = Pack();
        f.Blocked = DenyReason.NotWhileClimbing;
        f.HasFreePocket = false;
        f.CanBackpack = false;
        Assert.Equal((SlotRelease.Refuse, DenyReason.NotWhileClimbing), Judge(f));
        f.Blocked = DenyReason.None;
        Assert.Equal((SlotRelease.Refuse, DenyReason.PackFull), Judge(f));
        f.HasFreePocket = true;
        Assert.Equal((SlotRelease.Refuse, DenyReason.CantHolster), Judge(f));
    }

    [Fact]
    public void Pack_Rocketpack_IsCantHolster()
    {
        var f = Pack();
        f.Rocketpack = true;
        Assert.Equal((SlotRelease.Refuse, DenyReason.CantHolster), Judge(f));
    }

    [Fact]
    public void Pack_NotBackpackable_IsCantHolster()
    {
        var f = Pack();
        f.CanBackpack = false;
        Assert.Equal((SlotRelease.Refuse, DenyReason.CantHolster), Judge(f));
    }

    [Fact]
    public void Pack_OverflowItem_IsCantHolster()
    {
        var f = Pack();
        f.OwnSlot = false;
        Assert.Equal((SlotRelease.Refuse, DenyReason.CantHolster), Judge(f));
    }

    [Fact]
    public void Pack_Otherwise_Stows() =>
        Assert.Equal((SlotRelease.Stow, DenyReason.None), Judge(Pack()));

    [Fact]
    public void Cue_TicksOnTheFirstStowFrameOnly()
    {
        var cue = new StowCue();
        Assert.False(cue.Update(stows: false, at: 1));
        Assert.True(cue.Update(stows: true, at: 1));
        Assert.False(cue.Update(stows: true, at: 1));
        Assert.False(cue.Update(stows: true, at: 1));
    }

    [Fact]
    public void Cue_StaysSilentWhenTheStowFlickersAtOnePosition()
    {
        // A speed near ThrowSpeed or a cooldown edge: still one tick.
        var cue = new StowCue();
        Assert.True(cue.Update(true, 0));
        Assert.False(cue.Update(false, 0));
        Assert.False(cue.Update(true, 0));
    }

    [Fact]
    public void Cue_TicksOnceMoreAtTheNextPosition()
    {
        // Another position is another result (#444).
        var cue = new StowCue();
        Assert.True(cue.Update(true, 0));
        Assert.True(cue.Update(true, 1));
        Assert.False(cue.Update(true, 1));
        Assert.True(cue.Update(true, 0));
    }

    [Fact]
    public void Cue_TicksAgainAfterLeavingEverySlot()
    {
        var cue = new StowCue();
        Assert.True(cue.Update(true, 2));
        Assert.False(cue.Update(true, -1));
        Assert.True(cue.Update(true, 2));
    }

    [Fact]
    public void Cue_ResetClearsTheLatch()
    {
        var cue = new StowCue();
        Assert.True(cue.Update(true, 2));
        cue.Reset();
        Assert.True(cue.Update(true, 2));
    }

    [Theory]
    [InlineData(1f, 2f, 3f, 0, 1)]
    [InlineData(1f, 3f, 2f, 0, 2)]
    [InlineData(2f, 1f, 3f, 1, 0)]
    [InlineData(3f, 1f, 2f, 1, 2)]
    [InlineData(2f, 3f, 1f, 2, 0)]
    [InlineData(3f, 2f, 1f, 2, 1)]
    public void Axes_ThinAndMid(float x, float y, float z, int thin, int mid)
    {
        SlotStow.Axes(new Vector3(x, y, z), out var t, out var m);
        Assert.Equal((thin, mid), (t, m));
    }
}
