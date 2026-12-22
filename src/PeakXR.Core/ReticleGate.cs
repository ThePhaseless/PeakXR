namespace PeakXR.Core;

/// <summary>Where the hand reticle stands (<see cref="ReticleGate.Decide"/>).</summary>
public enum ReticleStand
{
    /// <summary>Nothing under the hand to act on: no reticle.</summary>
    Hidden,

    /// <summary>On the end an aim cue handed over (a tool's line, a throw arc, the ping preview).</summary>
    Fed,

    /// <summary>Where the hand's own ray meets the world.</summary>
    Ray,

    /// <summary>On the target's centre: the hand's aim picked it beside the ray.</summary>
    Target,
}

/// <summary>
/// Whether a hand gets the game's reticle, and where. A dot over plain ground or sky promised something the hand could
/// not do (#431), so it shows only over what this hand's grip takes, an aimed tool's aim or a hold in reach.
/// </summary>
public static class ReticleGate
{
    /// <summary>Farthest (metres) the ray may meet the rock from the hold in reach and still mark it.</summary>
    public const float HoldNear = 0.5f;

    /// <summary>The stand for one hand. <paramref name="targetIsAimed"/>: the target is the aim's pick, not a thing at
    /// the hand. <paramref name="climbReady"/>: a grip now catches a hold, <paramref name="holdGap"/> metres from where
    /// the ray meets the world (infinite when it meets nothing).</summary>
    public static ReticleStand Decide(
        bool fed,
        bool toolAims,
        bool hasTarget,
        bool targetIsAimed,
        bool rayOnTarget,
        bool climbReady,
        float holdGap
    ) =>
        fed ? ReticleStand.Fed
        : toolAims || (hasTarget && rayOnTarget) ? ReticleStand.Ray
        : hasTarget && targetIsAimed ? ReticleStand.Target
        : climbReady && holdGap <= HoldNear ? ReticleStand.Ray
        : ReticleStand.Hidden;
}
