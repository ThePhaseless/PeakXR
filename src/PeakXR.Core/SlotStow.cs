using System.Numerics;

namespace PeakXR.Core;

/// <summary>What letting go at a body slot does: pass the release on, stow the item, or keep it with a refusal.</summary>
public enum SlotRelease
{
    Pass,
    Stow,
    Refuse,
}

/// <summary>
/// The facts a body-slot release reads, gathered once so the per-frame stow cue and the release itself judge the same
/// inputs through <see cref="SlotStow.Verdict"/>.
/// </summary>
public struct StowFacts
{
    /// <summary>The slot found at the hand is the pack's (a shoulder anchor or its belt slot), not an item position.</summary>
    public bool AtPack;

    /// <summary>The held item sits in a hotbar slot or the pack slot (not an overflow item).</summary>
    public bool OwnSlot;

    /// <summary><c>UIData.canPocket</c> of the held item.</summary>
    public bool CanPocket;

    /// <summary>Why switching is blocked (a cast, a climb), or None.</summary>
    public DenyReason Blocked;

    /// <summary>The setting of that pack place is on: <c>BackpackOverShoulder</c> at a shoulder.</summary>
    public bool PackZoneOn;

    /// <summary>The held item is the pack itself.</summary>
    public bool HoldingPack;

    /// <summary>A pack is worn on the back.</summary>
    public bool PackWorn;

    /// <summary>The worn pack has a free pocket.</summary>
    public bool HasFreePocket;

    /// <summary>The worn pack is a rocketpack, which takes no items.</summary>
    public bool Rocketpack;

    /// <summary><c>UIData.canBackpack</c> of the held item.</summary>
    public bool CanBackpack;
}

/// <summary>
/// The one decision a release at a body slot makes, shared by the release and its preview so the stow cue never
/// guesses differently from what the release does.
/// </summary>
public static class SlotStow
{
    /// <summary>What letting go at the slot described by <paramref name="f"/> does; <paramref name="why"/> is None
    /// unless it refuses.</summary>
    public static SlotRelease Verdict(in StowFacts f, out DenyReason why)
    {
        why = DenyReason.None;
        if (!f.AtPack)
        {
            if (!f.OwnSlot || !f.CanPocket)
                why = DenyReason.CantHolster;
            else if (f.Blocked != DenyReason.None)
                why = f.Blocked;
            return why == DenyReason.None ? SlotRelease.Stow : SlotRelease.Refuse;
        }
        if (!f.PackZoneOn)
            return SlotRelease.Pass;
        if (f.HoldingPack)
        {
            why = f.Blocked;
            return why == DenyReason.None ? SlotRelease.Stow : SlotRelease.Refuse;
        }
        if (!f.PackWorn)
            return SlotRelease.Pass;
        if (f.Blocked != DenyReason.None)
            why = f.Blocked;
        else if (!f.HasFreePocket)
            why = DenyReason.PackFull;
        else if (!f.OwnSlot || f.Rocketpack || !f.CanBackpack)
            why = DenyReason.CantHolster;
        return why == DenyReason.None ? SlotRelease.Stow : SlotRelease.Refuse;
    }

    /// <summary>Indices of the smallest (<paramref name="thin"/>) and middle (<paramref name="mid"/>) components of
    /// <paramref name="size"/>, which leave the third as the item's long axis.</summary>
    public static void Axes(Vector3 size, out int thin, out int mid)
    {
        float x = size.X,
            y = size.Y,
            z = size.Z;
        thin =
            x <= y && x <= z ? 0
            : y <= z ? 1
            : 2;
        var thick =
            x > y && x > z ? 0
            : y > z ? 1
            : 2;
        mid = thin == thick ? (thin + 1) % 3 : 3 - thin - thick;
    }
}

/// <summary>
/// One haptic tick per result: it fires when "a release would stow" turns true at a slot and stays quiet while the hand
/// is at that slot, so a speed near the throw threshold or a cooldown edge cannot tick again. Another slot puts the item
/// somewhere else, so it ticks once more (#444).
/// </summary>
public sealed class StowCue
{
    int latched = -1;

    /// <summary>True on the frame the tick should play; <paramref name="at"/> is the slot the hand is at, -1 for
    /// none.</summary>
    public bool Update(bool stows, int at)
    {
        if (at < 0)
        {
            latched = -1;
            return false;
        }
        if (!stows || latched == at)
            return false;
        latched = at;
        return true;
    }

    /// <summary>Clears the latch, as when the hand lets go.</summary>
    public void Reset() => latched = -1;
}
