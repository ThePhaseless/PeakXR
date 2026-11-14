namespace PeakXR.Core;

/// <summary>
/// Product event counts the self-test judges read as deltas over a step, so a judge sees what the product did
/// without the sampler recording it. Only the Unity side counts, never a Core class, so Core tests never share this
/// state.
/// </summary>
public static class StanceCounters
{
    /// <summary>Stance walk pushes started: the walk entered <see cref="StanceWalkPhase.Push"/>.</summary>
    public static int Pushes { get; private set; }

    /// <summary>Outside forces marked on the local body (the game's whole-body push or a force at a point).</summary>
    public static int OutsideMarks { get; private set; }

    /// <summary>Of <see cref="OutsideMarks"/>, those another character's body made touching the local one.</summary>
    public static int ContactMarks { get; private set; }

    /// <summary>Of <see cref="OutsideMarks"/>, those that arrived as a measured steady force (<see cref="OutsideShare"/>).</summary>
    public static int SteadyMarks { get; private set; }

    /// <summary>Of <see cref="OutsideMarks"/>, those read as an impulse: the walk and the holds stop for 3 s.</summary>
    public static int ImpulseMarks { get; private set; }

    /// <summary>Shoves started (<see cref="ShoveTail"/>): a fast unflagged push of the standing body.</summary>
    public static int Shoves { get; private set; }

    /// <summary>NotNow notices for a debt past the band that waited the walk's delay while suppressed
    /// (<see cref="StanceNotice"/>).</summary>
    public static int SuppressionCues { get; private set; }

    public static void CountPush() => Pushes++;

    public static void CountOutsideMark() => OutsideMarks++;

    public static void CountContactMark() => ContactMarks++;

    public static void CountSteadyMark() => SteadyMarks++;

    public static void CountImpulseMark() => ImpulseMarks++;

    public static void CountShove() => Shoves++;

    public static void CountSuppressionCue() => SuppressionCues++;
}
