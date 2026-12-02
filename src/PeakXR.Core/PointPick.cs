using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The pointed pickup (#270): an open hand aimed at a loose item arms it, and the grip takes it. The pick is the pack
/// panel's stable one (<see cref="PackDrop"/>'s point angles and dwell) plus a switch margin, so close neighbours never
/// flicker. A grip takes only what the game would: within the end of its interact sphere cast (<see cref="Reach"/>,
/// Interaction.cs:241) of the camera (Interaction.cs:203), and seen by its line check (Interaction.cs:257) from the eyes.
/// </summary>
public static class PointPick
{
    /// <summary>Degrees off the aim that acquire and hold a pick, and its dwell (s), as the pack panel's.</summary>
    public const float Acquire = 10f;
    public const float Hold = 15f;
    public const float Dwell = 0.1f;
    public const float Grace = ReachOut.Grace;

    /// <summary>A pick this many degrees nearer the aim than the current one takes over.</summary>
    public const float Switch = 3f;

    /// <summary>The game's interact reach from the eye, m: its sphere cast starts area/2 ahead, has radius area and runs
    /// distance (Interaction.cs:241), so it touches items out to distance + 1.5 area (3.625 m with the prefab's
    /// 2.5 / 0.75).</summary>
    public static float Reach(float distance, float area) => distance + 1.5f * area;

    /// <summary>Past the reach, items whose centre is up to this much farther from the eye are still tracked, so a
    /// grip on them says "Too far".</summary>
    public const float TooFarBand = 1.5f;

    /// <summary>Items up to here from the eye are tracked; past the reach they only say "Too far".</summary>
    public static float Search(float reach) => reach + TooFarBand;

    public static ReachOutTracker NewTracker() => new(Acquire, Hold, Dwell, Grace, Switch);

    /// <summary>Degrees between the aim ray and the target; 0 for the item the ray itself hits.</summary>
    public static float Angle(bool onRay, Vector3 from, Vector3 dir, Vector3 target) =>
        onRay ? 0f : ReachOut.AimDegrees(from, from + dir, target);

    /// <summary>An item seen by neither the eyes nor the hand is not offered at all.</summary>
    public static bool Offered(bool eyeSees, bool handSees) => eyeSees || handSees;

    /// <summary>Why a grip on this item would be refused: too far from the eye first, then unseen by the eye.</summary>
    public static DenyReason Verdict(float eyeDistance, float reach, bool eyeSees) =>
        eyeDistance > reach ? DenyReason.OutOfReach
        : !eyeSees ? DenyReason.OutOfSight
        : DenyReason.None;
}
