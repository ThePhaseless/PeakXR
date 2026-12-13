using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// What a weld made off the arms throws the hip at, apart from the body standing up (#300). A lit rocket swaps the own
/// idle for the game's item idle, whose hip stands 0.11-0.16 m higher, so every ride starts with the hip rising at
/// 1.0-1.9 m/s, before the hand-back or over it: a bare speed limit read that rise as a throw whenever the two met.
/// </summary>
public static class HipThrow
{
    /// <summary>Faster than any stand-up, m/s: 1.9 over 0.03 s is the most 213 saved flights show, 1.7 at the
    /// hand-back.</summary>
    public const float StandUpSpeed = 2f;

    /// <summary>The hip's speed (m/s) without an upward part a stand-up explains; a faster rise counts whole. A throw
    /// straight up at 1.5-2 m/s looks like the stand-up here and shows only in how far the hip passes its
    /// stand.</summary>
    public static float Speed(Vector3 velocity)
    {
        if (velocity.Y is > 0f and <= StandUpSpeed)
            velocity.Y = 0f;
        return velocity.Length();
    }
}
