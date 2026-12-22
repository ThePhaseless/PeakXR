using System;

namespace PeakXR.Core;

/// <summary>
/// Which game hotbar slot each belt position shows (#444). Local only: the game has no move, its inventory belongs to
/// the master client, and a rewrite of it races with pickups, so an item keeps its game slot and only the position that
/// shows it changes. Always a permutation, so no item can vanish from the belt or show twice.
/// </summary>
public sealed class BeltOrder
{
    // The ring the hotbar keys step through: the positions, then the pack.
    const int Ring = BodySlotLayout.MaxHotbar + 1;

    readonly byte[] _slots = new byte[BodySlotLayout.MaxHotbar];

    public BeltOrder() => Reset();

    /// <summary>The positions show the game's own order.</summary>
    public bool IsGames
    {
        get
        {
            for (int i = 0; i < _slots.Length; i++)
                if (_slots[i] != i)
                    return false;
            return true;
        }
    }

    /// <summary>The game slot shown at <paramref name="position"/>, counted from the left.</summary>
    public byte this[int position] => _slots[position];

    /// <summary>Exchanges what two positions show; with an empty slot at one of them this is a move.</summary>
    public void Swap(int a, int b) => (_slots[a], _slots[b]) = (_slots[b], _slots[a]);

    /// <summary>Back to the game's order.</summary>
    public void Reset()
    {
        for (int i = 0; i < _slots.Length; i++)
            _slots[i] = (byte)i;
    }

    /// <summary>The game slot <paramref name="by"/> positions from the one showing <paramref name="gameSlot"/>, in the
    /// ring <c>CharacterItems.DoSwitching</c> steps (CharacterItems.cs:730-756): the positions, then the pack. A slot
    /// outside it (the overflow slot, 250) steps as the game does: next is the first position, previous the pack.</summary>
    public byte Step(byte gameSlot, int by)
    {
        int at = gameSlot == BodySlotLayout.MaxHotbar ? gameSlot : Array.IndexOf(_slots, gameSlot);
        if (at < 0 && by < 0)
            at = 0;
        int to = ((at + by) % Ring + Ring) % Ring;
        return to == BodySlotLayout.MaxHotbar ? (byte)to : _slots[to];
    }
}
