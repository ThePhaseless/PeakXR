using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// What a weld made off the arms throws the hip at, apart from the body standing up (#300). A lit rocket swaps the own
/// idle for the game's item idle, whose hip stands 0.11-0.16 m higher, so every ride starts with the hip rising at
/// 1.0-1.9 m/s, before the hand-back or over it: a bare speed limit read that rise as a throw whenever the two met.
/// </summary>
public static class HipThrow
{
    /// <summary>The fastest stand-up, m/s: 1.9 over 0.03 s is the most 213 saved flights show.</summary>
    public const float StandUpSpeed = 2f;

    /// <summary>The hip's speed (m/s) less an upward part up to <see cref="StandUpSpeed"/>. A throw upward slower than
    /// that shows in the height instead: the hip passes its stand.</summary>
    public static float Speed(Vector3 velocity)
    {
        if (velocity.Y > 0f)
            velocity.Y = MathF.Max(0f, velocity.Y - StandUpSpeed);
        return velocity.Length();
    }
}
