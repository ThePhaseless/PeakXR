using System;

namespace PeakXR.Core;

/// <summary>
/// How big a mark at the end of an aim reads from the eye. The game's own reticle, moved to the aimed spot, keeps its
/// flat-screen size, and its default variant drew 0.37 degrees there: next to nothing on bright sand. The ping and
/// throw end dots it replaced were <see cref="MinDegrees"/>, so no end mark up to <see cref="NearMeters"/> out may
/// read smaller than they did. Farther out a mark stops growing in metres and keeps at least <see cref="LeastShare"/> of
/// its angle: in stereo a 1.3 m mark at 40 m reads as an object (#446).
/// </summary>
public static class MarkSize
{
    /// <summary>The ping preview's and throw arc's end dots before the game reticle took their place.</summary>
    public const float MinDegrees = 1.2f;

    /// <summary>The hand reticle's rect floor. The default dot is a soft 9-sliced sprite (UI_Blur) whose light core is
    /// about 5.5 of the 8.5 px its drawn mark spans in the vr.124 eye shot, so its rect needs this for the ink to reach
    /// <see cref="MinDegrees"/>. The shoot reticle (1.86 deg) already does.</summary>
    public const float ReticleRectDegrees = 1.86f;

    /// <summary>A mark keeps its angular size up to this far from the eye, metres.</summary>
    public const float NearMeters = 8f;

    /// <summary>Least share of that size a far mark keeps, so it stays visible: a refusal ring 2 degrees, the reticle
    /// 0.74.</summary>
    public const float LeastShare = 0.4f;

    /// <summary>Degrees a mark <paramref name="size"/> metres across covers at <paramref name="distance"/> metres.</summary>
    public static float Degrees(float size, float distance) =>
        distance <= 0f ? 0f : 2f * MathF.Atan2(size * 0.5f, distance) * 180f / MathF.PI;

    /// <summary>Share of its angular size a mark keeps <paramref name="distance"/> metres out: all of it up to
    /// <see cref="NearMeters"/>, then the metres it has there, never under <see cref="LeastShare"/>.</summary>
    public static float FarShare(float distance) =>
        distance <= NearMeters ? 1f : MathF.Max(NearMeters / distance, LeastShare);

    /// <summary>Scale that grows a mark drawn <paramref name="drawnDegrees"/> wide to at least
    /// <paramref name="minDegrees"/>; 1 for one already that big, or with no size measured.</summary>
    public static float Boost(float drawnDegrees, float minDegrees) =>
        drawnDegrees > 0f && drawnDegrees < minDegrees ? minDegrees / drawnDegrees : 1f;
}
