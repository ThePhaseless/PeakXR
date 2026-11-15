using System.Numerics;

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

    /// <summary>Stance walks that gave up, by <see cref="StanceBlock"/>: a push with no headway, pushes run out (the
    /// leftover becomes the rest), and the times the walk started waiting behind a suppression (an outside force, a slide,
    /// or head tracking loss).</summary>
    public static int Stalls { get; private set; }

    public static int Exhaustions { get; private set; }

    public static int Suppressions { get; private set; }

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

    /// <summary>Pivot pieces applied to the body (<see cref="PivotQueue"/>), and the <c>Time.fixedTime</c> of the last.</summary>
    public static int Pieces { get; private set; }

    public static float PieceAt { get; private set; } = float.NaN;

    /// <summary>Pieces applied in a <c>Time.fixedTime</c> that already had one: always 0 while the pivot steps once per
    /// physics step (<c>CharacterItems.Equip</c> runs the ragdoll's step a second time).</summary>
    public static int PieceRepeats { get; private set; }

    /// <summary>Undrawn pivot remainders the ledger dropped (<see cref="PivotLedger"/>), and their summed length (m).</summary>
    public static int PivotDrops { get; private set; }

    public static float PivotDropped { get; private set; }

    /// <summary>Pieces the pivot's sweep refused (something in the way).</summary>
    public static int SweepRefusals { get; private set; }

    /// <summary>Pieces the ledge guard refused (<see cref="LedgeGuard"/>).</summary>
    public static int LedgeRefusals { get; private set; }

    /// <summary>Rigid turns the hands' or the item's sweep refused, which left the game's swing to turn the body.</summary>
    public static int TurnRefusals { get; private set; }

    /// <summary>Steps of the body hold's spring (<see cref="BodyHold"/>), the <c>Time.fixedTime</c> of the last, and
    /// those in a <c>Time.fixedTime</c> that already had one.</summary>
    public static int HoldSteps { get; private set; }

    public static float HoldStepAt { get; private set; } = float.NaN;

    public static int HoldStepRepeats { get; private set; }

    /// <summary>Level travel (m, world) the stick share of the absorb took into the room anchor
    /// (<see cref="RoomAnchorMath.StickShareAlong"/>): the stick walk closing the offset.</summary>
    public static float StickAbsorbed { get; private set; }

    /// <summary>The stick share's level travel (world x, z), cumulative, so a judge can subtract it as a vector.</summary>
    public static Vector2 StickShare { get; private set; }

    /// <summary>Step warnings (<see cref="StepWarn"/>) turned on and off, and the ticks sent, copied from its own
    /// counts.</summary>
    public static int WarnOns { get; private set; }

    public static int WarnOffs { get; private set; }

    public static int WarnTicks { get; private set; }

    public static void CountPush() => Pushes++;

    public static void CountStepWarn(int ons, int offs, int ticks)
    {
        WarnOns += ons;
        WarnOffs += offs;
        WarnTicks += ticks;
    }

    public static void CountStickAbsorb(Vector2 own)
    {
        StickAbsorbed += own.Length();
        StickShare += own;
    }

    public static void CountBlock(StanceBlock reason)
    {
        if (reason == StanceBlock.Stalled)
            Stalls++;
        else if (reason == StanceBlock.Exhausted)
            Exhaustions++;
        else if (reason == StanceBlock.Suppressed)
            Suppressions++;
    }

    public static void CountPiece(float fixedTime)
    {
        if (fixedTime == PieceAt)
            PieceRepeats++;
        Pieces++;
        PieceAt = fixedTime;
    }

    public static void CountPivotDrop(float metres)
    {
        PivotDrops++;
        PivotDropped += metres;
    }

    public static void CountSweepRefusal() => SweepRefusals++;

    public static void CountLedgeRefusal() => LedgeRefusals++;

    public static void CountTurnRefusal() => TurnRefusals++;

    public static void CountHoldStep(float fixedTime)
    {
        if (fixedTime == HoldStepAt)
            HoldStepRepeats++;
        HoldSteps++;
        HoldStepAt = fixedTime;
    }

    public static void CountOutsideMark() => OutsideMarks++;

    public static void CountContactMark() => ContactMarks++;

    public static void CountSteadyMark() => SteadyMarks++;

    public static void CountImpulseMark() => ImpulseMarks++;

    public static void CountShove() => Shoves++;

    public static void CountSuppressionCue() => SuppressionCues++;
}
