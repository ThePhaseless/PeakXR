namespace PeakXR.Core;

/// <summary>A belt cell's background.</summary>
public enum CellFill : byte
{
    /// <summary>No fill: the item is put away, or there is none.</summary>
    None,

    /// <summary>White: this slot's item is in a hand.</summary>
    Out,

    /// <summary>Grey: a grip or a release acts here.</summary>
    Acts,
}

/// <summary>What one belt cell shows.</summary>
public struct BeltCell
{
    public CellFill Fill;

    /// <summary>The held item is refused here: a red frame.</summary>
    public bool Red;

    /// <summary>This slot's own item is in a hand, whatever the fill says; the cell is drawn grown.</summary>
    public bool Out;

    /// <summary>The game slot whose icon is drawn.</summary>
    public byte Shows;

    /// <summary>The held item's icon is drawn small beside the pack: a release stashes it.</summary>
    public bool Badge;
}

/// <summary>One frame's decisions about the belt, as body slot indices, -1 for none. Start from <see cref="None"/>: a
/// default value would point everything at the first slot.</summary>
public struct BeltScene
{
    /// <summary>The position whose item is in a hand.</summary>
    public int Out;

    /// <summary>The pack is in a hand.</summary>
    public bool PackOut;

    /// <summary>A release of the held item or pack lands here.</summary>
    public int Stow;

    /// <summary>A release of the pack carried beside an item lands here.</summary>
    public int StowOther;

    /// <summary>The left hand's grip acts here.</summary>
    public int TakeLeft;

    /// <summary>The right hand's grip acts here.</summary>
    public int TakeRight;

    /// <summary>The held item is refused here for good, not by a short lock.</summary>
    public int Refused;

    /// <summary>The held item sits in the overflow slot: no belt position can take it.</summary>
    public bool Full;

    /// <summary>Nothing in a hand, nothing about to act.</summary>
    public static BeltScene None =>
        new()
        {
            Out = -1,
            Stow = -1,
            StowOther = -1,
            TakeLeft = -1,
            TakeRight = -1,
            Refused = -1,
        };
}

/// <summary>
/// Maps the frame's decisions to what each belt cell shows (#445): no fill for an item put away, white for one that is
/// out, grey with the icon it will hold where a hand is about to act, and grey wins over white. Pure, so every state of
/// the drawing is a unit test and the drawing itself has no rules.
/// </summary>
public static class BeltCells
{
    /// <summary>The cell of <paramref name="slots"/>[<paramref name="i"/>]. <paramref name="stowSlotFilled"/>: the slot
    /// at <see cref="BeltScene.Stow"/> holds an item, so a release there swaps.</summary>
    public static BeltCell At(BodySlot[] slots, int i, in BeltScene s, bool stowSlotFilled)
    {
        bool pack = IsPack(slots, i);
        bool itemStow = s.Stow >= 0 && s.Out >= 0 && !IsPack(slots, s.Stow);
        bool swapsHere = itemStow && stowSlotFilled && i == s.Out && i != s.Stow;
        bool acts =
            i == s.Stow || i == s.StowOther || i == s.TakeLeft || i == s.TakeRight || swapsHere;
        bool isOut = pack ? s.PackOut : i == s.Out;

        int shown = i;
        if (itemStow && i == s.Stow)
            shown = s.Out;
        else if (swapsHere)
            shown = s.Stow;

        // A refusal at the pack concerns that cell alone; one at a position means no position takes the item.
        bool refused = s.Refused >= 0 && (pack ? i == s.Refused : !IsPack(slots, s.Refused));
        return new BeltCell
        {
            Fill =
                acts ? CellFill.Acts
                : isOut ? CellFill.Out
                : CellFill.None,
            Red = refused || (!pack && s.Full),
            Out = isOut,
            Shows = slots[shown].GameSlot,
            Badge = pack && i == s.Stow && s.Out >= 0,
        };
    }

    static bool IsPack(BodySlot[] slots, int i) => slots[i].GameSlot == BodySlotLayout.MaxHotbar;
}
