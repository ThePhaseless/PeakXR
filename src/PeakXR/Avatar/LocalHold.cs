namespace PeakXR.Avatar;

/// <summary>
/// How the local VR player holds the current item. Written by the physical interaction feature, read when the
/// local pose is built. Defaults (right hand, no second hand) match vanilla when that feature is off.
/// </summary>
internal static class LocalHold
{
    public static bool ItemInLeftHand;
    public static bool TwoHand;

    /// <summary>The main grip the player chose on the held item (<see cref="Core.GripAlong"/> centimetres along its
    /// main line, 1 for a book's tray, <see cref="Core.BookHold"/>); 0 is the default grip, a book's edge. Set at
    /// pickup and at a hand change.</summary>
    public static sbyte GripChoice;

    /// <summary>Your pack in a Worn carry (#257): 0 none, 1 left, 2 right. Written by <c>PackHold</c>, sent in the pose
    /// packet so modded peers draw the pack at that hand while vanilla shows it worn.</summary>
    public static byte PackHand;

    public static void Reset()
    {
        ItemInLeftHand = false;
        TwoHand = false;
        GripChoice = 0;
        PackHand = 0;
    }
}
