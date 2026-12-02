using System;

namespace PeakXR.Core;

/// <summary>
/// How big a mark at the end of an aim reads from the eye. The game's own reticle, moved to the aimed spot, keeps its
/// flat-screen size, and its default variant drew 0.37 degrees there: next to nothing on bright sand. The ping and
/// throw end dots it replaced were <see cref="MinDegrees"/>, so no end mark may read smaller than they did.
/// </summary>
public static class MarkSize
{
    /// <summary>The ping preview's and throw arc's end dots before the game reticle took their place.</summary>
    public const float MinDegrees = 1.2f;

    /// <summary>The hand reticle's rect floor. The default dot is a soft 9-sliced sprite (UI_Blur) whose light core is
    /// about 5.5 of the 8.5 px its drawn mark spans in the vr.124 eye shot, so its rect needs this for the ink to reach
    /// <see cref="MinDegrees"/>. The shoot reticle (1.86 deg) already does.</summary>
    public const float ReticleRectDegrees = 1.86f;

    /// <summary>Degrees a mark <paramref name="size"/> metres across covers at <paramref name="distance"/> metres.</summary>
    public static float Degrees(float size, float distance) =>
        distance <= 0f ? 0f : 2f * MathF.Atan2(size * 0.5f, distance) * 180f / MathF.PI;

    /// <summary>Scale that grows a mark drawn <paramref name="drawnDegrees"/> wide to at least
    /// <paramref name="minDegrees"/>; 1 for one already that big, or with no size measured.</summary>
    public static float Boost(float drawnDegrees, float minDegrees) =>
        drawnDegrees > 0f && drawnDegrees < minDegrees ? minDegrees / drawnDegrees : 1f;
}
