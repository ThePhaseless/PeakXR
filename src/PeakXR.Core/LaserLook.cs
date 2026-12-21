using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// How the hand rays look: a ray that starts at or passes the face is a bar across the view (a hand at the mouth
/// pointing up), so it is not drawn; the hit dot keeps a constant angular size with a hover step, so it reads on a
/// button at any distance.
/// </summary>
public static class LaserLook
{
    /// <summary>A ray passing closer than this to the eye centre (metres) crosses the face.</summary>
    public const float FaceRadius = 0.15f;

    /// <summary>Dot diameter in degrees, its floor up close (metres) and its growth while over something usable.</summary>
    public const float CursorDegrees = 0.6f;
    public const float MinCursor = 0.005f;
    public const float HoverScale = 1.4f;

    /// <summary>Beam length in metres when the ray meets nothing.</summary>
    public const float MissLength = 1.5f;

    /// <summary>Beam length when no hit counts: a panel past <see cref="MissLength"/> that the ray crosses (negative: none)
    /// still gets the beam, so its gaps keep an aim cue; a nearer blocker or canvas rect does not cut it short.</summary>
    public static float MissBeam(float crossing) => MathF.Max(MissLength, crossing);

    /// <summary>The beam's dark edge on each side: as wide as the eye sees it wherever it is (degrees), at least
    /// <see cref="MinEdge"/> metres. Solid: it blends before the tonemap, where the title's water is several times
    /// brighter than white, so the fifth of it an alpha of 0.8 let through still came out near white. Two pixels wide at
    /// least: in a thinner slanted line no pixel is covered whole, and the resolve mixes that water back in (0.08
    /// degrees, solid or not, read 1.2-1.4:1, #338).</summary>
    public const float EdgeDegrees = 0.2f;
    public const float MinEdge = 0.001f;
    public const float EdgeAlpha = 1f;

    /// <summary>The least contrast of the beam's edge over the title's sunlit water, in the eye's own pixels. Not
    /// <see cref="Contrast.MinPart"/>: measured while the game's bloom still laid that water's glow over the beam, a solid
    /// black edge of 0.3 degrees read 2.3-2.8:1, one of 0.2 degrees 1.7-2.4:1 at render scales 0.7 and 1, and the faint
    /// one of 0.08 degrees 1.2-1.4:1 (b65). Bloom is off at the title since #435, so this is a floor with room.</summary>
    public const float MinOverWater = 1.5f;

    public static float EdgeWidth(float eyeDistance) =>
        MathF.Max(MinEdge, SpatialMath.SpanMeters(eyeDistance, EdgeDegrees));

    public static bool CrossesFace(Vector3 from, Vector3 to, Vector3 eye, float radius = FaceRadius)
    {
        var d = to - from;
        float len2 = d.LengthSquared();
        float t = len2 > 1e-8f ? Math.Clamp(Vector3.Dot(eye - from, d) / len2, 0f, 1f) : 0f;
        return Vector3.DistanceSquared(from + d * t, eye) < radius * radius;
    }

    public static float CursorDiameter(float distance, bool hovered) =>
        MathF.Max(MinCursor, SpatialMath.SpanMeters(distance, CursorDegrees))
        * (hovered ? HoverScale : 1f);
}
