using System;

namespace PeakXR.Core;

/// <summary>What one hit of the interact ray is to <see cref="PickPast"/>.</summary>
public enum PastHit : byte
{
    /// <summary>Not counted at all (your own body, the held item), as the game's pick skips it.</summary>
    Skip,

    /// <summary>A loose item: the held one stays in hand, so it is looked past.</summary>
    Item,

    /// <summary>A target that takes the held item (the scout statue with an amulet, a skeleton with the Book of
    /// Bones).</summary>
    Taker,

    /// <summary>Anything else: rock, a prop, another interactible. It ends the ray.</summary>
    Other,
}

/// <summary>
/// The interact pick while an item is held, past loose items. The game's ray stops at its nearest hit, so a loose item
/// in front of an item taker (the Strange Gem on the scout statue's gemSpot) hides the taker the player points at, and
/// with one item held at a time the grip would then pick nothing (#251). Loose items are looked past; the first other
/// hit decides, so nothing is picked through a wall. Allocation-free.
/// </summary>
public static class PickPast
{
    /// <summary>The index of the nearest <see cref="PastHit.Taker"/> with no <see cref="PastHit.Other"/> nearer
    /// (a tie goes to the taker), or -1. Hits may come in any order, as a raycast returns them.</summary>
    public static int Taker(ReadOnlySpan<float> distance, ReadOnlySpan<PastHit> kind)
    {
        int taker = -1;
        float wall = float.MaxValue;
        for (int i = 0; i < kind.Length; i++)
        {
            if (kind[i] == PastHit.Other)
                wall = Math.Min(wall, distance[i]);
            else if (kind[i] == PastHit.Taker && (taker < 0 || distance[i] < distance[taker]))
                taker = i;
        }
        return taker >= 0 && distance[taker] <= wall ? taker : -1;
    }
}
