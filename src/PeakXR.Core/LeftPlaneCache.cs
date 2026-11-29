using System.Collections.Generic;

namespace PeakXR.Core;

/// <summary>
/// The left hold's mirror plane (<see cref="LeftHold.Choose"/>), chosen once per item and grip pose at the default
/// drawn size (<see cref="DecideScale"/>) and reused at every size: the holder sees the item drawn smaller and every
/// peer at game size, and both must mirror it across the same plane (the Glizzy took Origin at game size and CentreZ
/// drawn at x0.75). Deciding at game size made six items worse for the holder (#221), so the plane is the one the
/// default drawn size picks, for every player whatever their own setting. The first choice for a key stands until it
/// is forgotten.
/// </summary>
public sealed class LeftPlaneCache
{
    /// <summary>The drawn size every plane is decided at: <c>Interaction.HeldItemScale</c>'s default, a constant a peer
    /// knows without the holder's setting.</summary>
    public const float DecideScale = 0.75f;

    /// <summary>Most keys kept; past it the cache starts over.</summary>
    public const int Capacity = 256;

    private readonly Dictionary<(int, (int, int, int), bool), (LeftPlane, bool)> planes = new();

    public int Count => planes.Count;

    /// <summary>The plane chosen for item <paramref name="item"/> at the grip pose <paramref name="grip"/> (a
    /// <see cref="GripAlong.Cell"/>), its grip moved (<see cref="GripMove"/>) or not, and whether every plane was
    /// past the forearm limit then.</summary>
    public bool TryGet(
        int item,
        (int, int, int) grip,
        bool moved,
        out LeftPlane plane,
        out bool planesOut
    )
    {
        bool known = planes.TryGetValue((item, grip, moved), out var got);
        (plane, planesOut) = got;
        return known;
    }

    /// <summary>Keeps a choice; a key already chosen keeps its first.</summary>
    public void Remember(
        int item,
        (int, int, int) grip,
        bool moved,
        LeftPlane plane,
        bool planesOut
    )
    {
        if (planes.ContainsKey((item, grip, moved)))
            return;
        if (planes.Count >= Capacity)
            planes.Clear();
        planes[(item, grip, moved)] = (plane, planesOut);
    }

    /// <summary>Forgets every choice for item <paramref name="item"/>.</summary>
    public void Forget(int item)
    {
        var stale = new List<(int, (int, int, int), bool)>();
        foreach (var key in planes.Keys)
        {
            if (key.Item1 == item)
                stale.Add(key);
        }
        foreach (var key in stale)
            planes.Remove(key);
    }

    public void Clear() => planes.Clear();
}
