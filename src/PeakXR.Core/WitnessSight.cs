using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Whether another player's drawn head hides part of the face a witness picture is about (#339). The sight rays see only
/// the body capsules and one point of the head, its bone, which lies at the bottom of the head's 0.38 m ball, so a friend beside the line covered half a face in a picture the manifest called clear. Standalone
/// (System.Numerics only): the observer links it as a source file.
/// </summary>
public static class WitnessSight
{
    /// <summary>The head (m): the Character prefab's head collider, a ball as wide as the drawn head, and how far its middle
    /// stands over the head bone.</summary>
    public const float HeadRadius = 0.38f;
    public const float HeadOver = 0.317f;

    /// <summary>How much of the face's width may be hidden and the picture still count as clear.</summary>
    public const float Sliver = 0.15f;

    /// <summary>True when the head at <paramref name="other"/> covers more than <see cref="Sliver"/> of the one at
    /// <paramref name="face"/>, seen from <paramref name="eye"/>. Both are head bones; the balls stand over them.</summary>
    public static bool HeadCovers(Vector3 eye, Vector3 face, Vector3 other)
    {
        var over = new Vector3(0f, HeadOver, 0f);
        other += over;
        var line = face + over - eye;
        float far = line.Length();
        if (far < 1e-3f)
            return false;
        var dir = line / far;
        float near = Vector3.Dot(other - eye, dir);
        // Behind the camera, or beside the face and beyond it.
        if (near <= 0f || near >= far)
            return false;
        float beside = (other - eye - dir * near).Length();
        // Seen in the plane of the face: the nearer ball looks far / near times as wide and as far off the line.
        float scale = far / near;
        float gap = beside * scale - HeadRadius * scale - HeadRadius;
        return gap < -2f * HeadRadius * Sliver;
    }
}
