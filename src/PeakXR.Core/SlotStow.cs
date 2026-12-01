using System;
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
    /// <summary>The slot found at the hand is a shoulder anchor (the pack slot), not a belt slot.</summary>
    public bool AtShoulder;

    /// <summary>The held item sits in a hotbar slot or the pack slot (not an overflow item).</summary>
    public bool OwnSlot;

    /// <summary><c>UIData.canPocket</c> of the held item.</summary>
    public bool CanPocket;

    /// <summary>Why switching is blocked (a cast, a climb), or None.</summary>
    public DenyReason Blocked;

    /// <summary>The over-the-shoulder pack setting is on.</summary>
    public bool OverShoulder;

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
        if (!f.AtShoulder)
        {
            if (!f.OwnSlot || !f.CanPocket)
                why = DenyReason.CantHolster;
            else if (f.Blocked != DenyReason.None)
                why = f.Blocked;
            return why == DenyReason.None ? SlotRelease.Stow : SlotRelease.Refuse;
        }
        if (!f.OverShoulder)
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
    /// <paramref name="size"/>, so a slot ghost lies flat with its thinnest side toward the eye.</summary>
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

    /// <summary>The uniform scale that makes the longest side of <paramref name="size"/> span
    /// <paramref name="span"/>, or 0 for an empty box.</summary>
    public static float FitScale(Vector3 size, float span)
    {
        var longest = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
        return longest > 1e-5f ? span / longest : 0f;
    }
}

/// <summary>
/// One haptic tick per approach: it fires when "a release would stow" turns true and stays quiet until the hand has
/// left every slot, so a speed near the throw threshold, a cooldown edge or the next stowing slot cannot tick again.
/// </summary>
public sealed class StowCue
{
    bool latched;

    /// <summary>True on the frame the tick should play.</summary>
    public bool Update(bool stows, bool inSlot)
    {
        if (!inSlot)
        {
            latched = false;
            return false;
        }
        if (!stows || latched)
            return false;
        latched = true;
        return true;
    }

    /// <summary>Clears the latch, as when the hand lets go.</summary>
    public void Reset() => latched = false;
}
