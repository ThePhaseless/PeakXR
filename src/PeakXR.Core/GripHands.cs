namespace PeakXR.Core;

/// <summary>Which hand a grip point is authored for, in the right-primary frame every grip is authored in.</summary>
public enum GripHand : byte
{
    /// <summary>The right hand.</summary>
    Right,

    /// <summary>The left hand.</summary>
    Left,

    /// <summary>Either hand; with <see cref="GripSide.Mirrors"/> it is authored for the right.</summary>
    Both,
}

/// <summary>What a hand gets from a grip point (<see cref="GripHands.Resolve"/>).</summary>
public enum GripTake
{
    /// <summary>The point is not offered to that hand: no ring, no snap, no pickup choice.</summary>
    None,

    /// <summary>The point as authored: identity in the hold frame.</summary>
    AsAuthored,

    /// <summary>The point reflected across the item's left-hold plane, plus <c>Shift</c>/<c>SecondShift</c>.</summary>
    Mirrored,
}

/// <summary>
/// A grip point's hand option (#254): which hand it is authored for, whether it reaches the other hand as its
/// reflection, and whether it takes one hand at a time. The default tags reproduce the reflect-iff-left-primary rule
/// every grip followed before; a no-mirror point (a book's edge, the strap) withholds itself from a hand.
/// </summary>
public readonly struct GripSide
{
    public GripSide(GripHand hand, bool mirrors, bool exclusive)
    {
        Hand = hand;
        Mirrors = mirrors;
        Exclusive = exclusive;
    }

    /// <summary>The hand the point is authored for.</summary>
    public GripHand Hand { get; }

    /// <summary>Whether the other hand takes the point's reflection.</summary>
    public bool Mirrors { get; }

    /// <summary>One hand at a time: read by the book rules; <see cref="GripHands.Resolve"/> ignores it, since it says
    /// whether the point is free, not which hand may take it.</summary>
    public bool Exclusive { get; }
}

/// <summary>The one rule for what a hand gets from a grip point, and the sides the tables tag their points with.</summary>
public static class GripHands
{
    /// <summary>The main grip, a spool's kept grip and a chosen grip along a stick: right, mirrored to the left.</summary>
    public static readonly GripSide Main = new(GripHand.Right, true, false);

    /// <summary>Every second grip (<c>Hand_L</c>, the lantern body, the far rim, second lines, stick hulls, fore-grip
    /// lines): left, mirrored to the right.</summary>
    public static readonly GripSide Second = new(GripHand.Left, true, false);

    /// <summary>The strap carry (#257): one fist on the top strap in either hand, never reflected.</summary>
    public static readonly GripSide Strap = new(GripHand.Both, false, false);

    /// <summary>Whether <paramref name="hand"/> serves the left hand (<paramref name="leftHand"/>) or the right.</summary>
    public static bool Allows(GripHand hand, bool leftHand) =>
        hand == GripHand.Both || (hand == GripHand.Left) == leftHand;

    /// <summary>
    /// What the hand <paramref name="takerLeft"/> gets from a point of <paramref name="side"/>. A mirrored point is
    /// authored for its <see cref="GripSide.Hand"/> (Both counts as Right), taken as authored by that hand and
    /// reflected for the other, never <see cref="GripTake.None"/>. A no-mirror point is taken as authored by each hand
    /// it allows and is <see cref="GripTake.None"/> for the other. The taker is the holding hand for a main point and
    /// the free hand for a second point.
    /// </summary>
    public static GripTake Resolve(in GripSide side, bool takerLeft)
    {
        if (side.Mirrors)
            return (side.Hand == GripHand.Left) == takerLeft
                ? GripTake.AsAuthored
                : GripTake.Mirrored;
        return Allows(side.Hand, takerLeft) ? GripTake.AsAuthored : GripTake.None;
    }

    /// <summary>The side of the second grip <paramref name="kind"/> names: <see cref="Second"/> for every kind
    /// today.</summary>
#pragma warning disable IDE0060 // Kept per kind so a future kind can take its own side.
    public static GripSide SecondSide(SecondGripKind kind) => Second;
#pragma warning restore IDE0060
}
