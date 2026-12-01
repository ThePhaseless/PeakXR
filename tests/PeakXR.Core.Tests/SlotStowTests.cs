namespace PeakXR.Core.Tests;

public class SlotStowTests
{
    static StowFacts Belt() => new() { OwnSlot = true, CanPocket = true };

    static StowFacts Shoulder() =>
        new()
        {
            AtShoulder = true,
            OverShoulder = true,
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
    public void Shoulder_OverShoulderOff_Passes()
    {
        var f = Shoulder();
        f.OverShoulder = false;
        Assert.Equal((SlotRelease.Pass, DenyReason.None), Judge(f));
    }

    [Fact]
    public void Shoulder_HoldingPack_StowsWithoutAWornPack()
    {
        var f = Shoulder();
        f.HoldingPack = true;
        f.PackWorn = false;
        f.HasFreePocket = false;
        f.CanBackpack = false;
        Assert.Equal((SlotRelease.Stow, DenyReason.None), Judge(f));
    }

    [Fact]
    public void Shoulder_HoldingPackBlocked_RefusesWithTheBlock()
    {
        var f = Shoulder();
        f.HoldingPack = true;
        f.Blocked = DenyReason.TooSoon;
        Assert.Equal((SlotRelease.Refuse, DenyReason.TooSoon), Judge(f));
    }

    [Fact]
    public void Shoulder_NoPackWorn_Passes()
    {
        var f = Shoulder();
        f.PackWorn = false;
        f.Blocked = DenyReason.TooSoon;
        Assert.Equal((SlotRelease.Pass, DenyReason.None), Judge(f));
    }

    [Fact]
    public void Shoulder_BlockedBeforePackFullBeforeCantHolster()
    {
        var f = Shoulder();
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
    public void Shoulder_Rocketpack_IsCantHolster()
    {
        var f = Shoulder();
        f.Rocketpack = true;
        Assert.Equal((SlotRelease.Refuse, DenyReason.CantHolster), Judge(f));
    }

    [Fact]
    public void Shoulder_NotBackpackable_IsCantHolster()
    {
        var f = Shoulder();
        f.CanBackpack = false;
        Assert.Equal((SlotRelease.Refuse, DenyReason.CantHolster), Judge(f));
    }

    [Fact]
    public void Shoulder_OverflowItem_IsCantHolster()
    {
        var f = Shoulder();
        f.OwnSlot = false;
        Assert.Equal((SlotRelease.Refuse, DenyReason.CantHolster), Judge(f));
    }

    [Fact]
    public void Shoulder_Otherwise_Stows() =>
        Assert.Equal((SlotRelease.Stow, DenyReason.None), Judge(Shoulder()));

    [Fact]
    public void Cue_TicksOnTheFirstStowFrameOnly()
    {
        var cue = new StowCue();
        Assert.False(cue.Update(stows: false, inSlot: true));
        Assert.True(cue.Update(stows: true, inSlot: true));
        Assert.False(cue.Update(stows: true, inSlot: true));
        Assert.False(cue.Update(stows: true, inSlot: true));
    }

    [Fact]
    public void Cue_StaysSilentWhenTheStowFlickersWithinSlots()
    {
        // A speed near ThrowSpeed, a cooldown edge or a move to the next stowing slot: still one tick.
        var cue = new StowCue();
        Assert.True(cue.Update(true, true));
        Assert.False(cue.Update(false, true));
        Assert.False(cue.Update(true, true));
    }

    [Fact]
    public void Cue_TicksAgainAfterLeavingEverySlot()
    {
        var cue = new StowCue();
        Assert.True(cue.Update(true, true));
        Assert.False(cue.Update(true, false));
        Assert.True(cue.Update(true, true));
    }

    [Fact]
    public void Cue_ResetClearsTheLatch()
    {
        var cue = new StowCue();
        Assert.True(cue.Update(true, true));
        cue.Reset();
        Assert.True(cue.Update(true, true));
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

    [Fact]
    public void FitScale_LongestSideSpansTheSlot()
    {
        var size = new Vector3(0.02f, 0.3f, 0.05f);
        Assert.Equal(0.156f, 0.3f * SlotStow.FitScale(size, 0.156f), 5);
    }

    [Fact]
    public void FitScale_EmptyBox_IsZero() =>
        Assert.Equal(0f, SlotStow.FitScale(Vector3.Zero, 0.156f));
}
