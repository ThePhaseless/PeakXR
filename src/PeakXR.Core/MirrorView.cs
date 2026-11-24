using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Whether a game mirror can be in the headset's view. The game renders a mirror's reflection every frame wherever
/// the player looks (Mirror.LateUpdate, Mirror.cs:55), a second scene render that cost a quarter of the airport's
/// frame (#6). Behind the head or far off, nobody sees it, so it is not drawn.
/// </summary>
public static class MirrorView
{
    /// <summary>Half the cone the glass must reach into, from the head's forward. Wider than any headset's half
    /// field of view (about 55 degrees across, more on the diagonal), with room for the head turn between this check
    /// and the frame's final pose and for the eyes' outward cant.</summary>
    public const float HalfConeDegrees = 80f;

    /// <summary>The glass is left as it last was once it is this many times its own half diagonal away: under two
    /// degrees across, where a reflection that stands still is a few pixels. The airport's 15 m glass keeps its
    /// reflection across the whole hall (past 400 m); a hand mirror would stop at 9 m.</summary>
    public const float MaxDistanceInRadii = 60f;

    /// <param name="head">The head's position.</param>
    /// <param name="forward">The head's forward; need not be unit length.</param>
    /// <param name="centre">The centre of the glass's bounds.</param>
    /// <param name="extents">Half the size of the glass's axis-aligned bounds.</param>
    public static bool InView(Vector3 head, Vector3 forward, Vector3 centre, Vector3 extents)
    {
        var to = centre - head;
        float distance = to.Length();
        float radius = extents.Length();
        if (distance > radius * MaxDistanceInRadii)
            return false;
        float f = forward.Length();
        // Inside the bounds' sphere the glass may be on any side; a head with no direction decides nothing.
        if (distance <= radius || f < 1e-6f)
            return true;
        float off = MathF.Acos(Math.Clamp(Vector3.Dot(forward, to) / (f * distance), -1f, 1f));
        // The sphere around the bounds reaches this far toward the view's axis.
        return off - MathF.Asin(radius / distance) <= HalfConeDegrees * (MathF.PI / 180f);
    }
}
