using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Whether a near-list built earlier can still answer a search, so a per-frame search skips the full scan. A list
/// of everything within r + margin of <c>centre</c> still holds everything within r of <c>pos</c> while
/// <c>pos</c> stays within margin of <c>centre</c>; the period bounds how stale its entries' positions get.
/// </summary>
public static class NearCache
{
    public static bool Fresh(
        float now,
        float builtAt,
        float period,
        Vector3 centre,
        Vector3 pos,
        float margin
    ) => now - builtAt < period && Vector3.DistanceSquared(centre, pos) <= margin * margin;
}
