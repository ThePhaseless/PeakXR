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

    public static void CountPush() => Pushes++;

    public static void CountOutsideMark() => OutsideMarks++;
}
