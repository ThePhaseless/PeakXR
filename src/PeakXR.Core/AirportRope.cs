namespace PeakXR.Core;

/// <summary>
/// Whether the airport's climbing rope has to be spawned again (#453). The game spawns it only when a room is joined,
/// and coming back from a run loads the airport inside the room, so nobody joins and the wall stays bare.
/// </summary>
public static class AirportRope
{
    /// <param name="inRoomAtLoad">The airport loaded inside a room; otherwise the join still comes and the game
    /// spawns the rope itself.</param>
    /// <param name="inRoom">Still in a room now: the rope is a networked object.</param>
    /// <param name="owner">This player owns the anchor (the host), so only one player ever spawns it.</param>
    /// <param name="hasRope">A rope already hangs on the anchor.</param>
    public static bool Due(bool inRoomAtLoad, bool inRoom, bool owner, bool hasRope) =>
        inRoomAtLoad && inRoom && owner && !hasRope;
}
