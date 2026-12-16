using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Whether another player's drawn body hides part of the face a witness picture is about (#339). The sight rays see only
/// the body capsules and one point of the head, its bone, which lies at the bottom of the head's 0.38 m ball, so a friend
/// beside the line covered half a face in a picture the manifest called clear. The heads alone are not enough either: in
/// b64 a friend's shoulders hid the cheek and the mouth with the two heads side by side. Standalone (System.Numerics only):
/// the observer links it as a source file.
/// </summary>
public static class WitnessSight
{
    /// <summary>The head (m): the Character prefab's head collider, a ball as wide as the drawn head, and how far its middle
    /// stands over the head bone.</summary>
    public const float HeadRadius = 0.38f;
    public const float HeadOver = 0.317f;

    /// <summary>How much of the face may be hidden, of its width or of its points, and the picture still count as
    /// clear. Less than the 0.15 mp-check allows: A picks the camera by its copy of the host, up to 0.09 m from where the host
    /// says it stood, and at 0.15 the chosen view had a cheek or the mouth behind them (b66).</summary>
    public const float Sliver = 0.02f;

    /// <summary>How thick (m, radius) the drawn shoulders are about the line between the upper arms' joints, and the chest
    /// about the spine. In b64's picture the shirt reached 0.39 m to each side and up to the head bone; the body's
    /// capsules are thinner (0.24 m and 0.02 m lower) and let the face through.</summary>
    const float ShoulderRadius = 0.13f;
    const float ChestRadius = 0.2f;

    /// <summary>True when the head about <paramref name="other"/> covers more than <see cref="Sliver"/> of the width of the
    /// one about <paramref name="face"/>, seen from <paramref name="eye"/>. Both are the balls' middles.</summary>
    public static bool HeadCovers(Vector3 eye, Vector3 face, Vector3 other)
    {
        var line = face - eye;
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

    /// <summary>mp-check's witness line (#339): it fails a picture when a point of the friend's column comes nearer the
    /// line from the camera to the face's ball than 0.38 m plus 0.266 m (the head at a 0.15 sliver) for each share of the
    /// way, by more than 0.02 m.</summary>
    const float CheckSliver = 0.15f;
    const float CheckFails = -0.02f;

    /// <summary>How far (m) the friend's copy on the camera's client can stand from where its own client says it stood.
    /// The bodies push each other apart on each client: in b66's c1s the drawn friend stood about 0.2 m from its own
    /// record, and B's copy of A 0.13 to 0.2 m from A's at checkpoints where both stood. 0.25 holds 0.2 m of it and the
    /// limit's own growth along the way.</summary>
    public const float CopyGap = 0.25f;

    /// <summary>The least (m) by which a point of the column over <paramref name="torso"/> (it and four more, 0.15 m apart
    /// upward) stands outside mp-check's limit about the line from <paramref name="eye"/> to <paramref name="face"/>, or
    /// infinity when none lies between a tenth and 0.95 of the way. <paramref name="slack"/> (m) widens that window by how
    /// far a point may move.</summary>
    public static float ColumnOff(Vector3 eye, Vector3 face, Vector3 torso, float slack)
    {
        var line = face - eye;
        float len = line.LengthSquared();
        if (len < 1e-6f)
            return float.PositiveInfinity;
        float widen = slack / MathF.Sqrt(len);
        float least = float.PositiveInfinity;
        for (int k = 0; k < 5; k++)
        {
            var p = torso + new Vector3(0f, 0.15f * k, 0f);
            float u = Vector3.Dot(p - eye, line) / len;
            if (u <= 0.1f - widen || u >= 0.95f + widen)
                continue;
            float off =
                Vector3.Distance(p, eye + line * u)
                - HeadRadius
                - HeadRadius * (1f - 2f * CheckSliver) * u;
            least = Math.Min(least, off);
        }
        return least;
    }

    /// <summary>True when mp-check could fail the view from <paramref name="eye"/> of the face over
    /// <paramref name="headBone"/> with a friend's torso at <paramref name="torso"/>, its copy standing up to
    /// <see cref="CopyGap"/> from where its own client will say it stood. Read as mp-check reads it: the face's ball
    /// straight over the head bone.</summary>
    public static bool ColumnCovers(Vector3 eye, Vector3 headBone, Vector3 torso) =>
        ColumnOff(eye, headBone + new Vector3(0f, HeadOver, 0f), torso, CopyGap)
        < CheckFails + CopyGap;

    /// <summary>True when a friend's head, shoulders and chest together hide more than <see cref="Sliver"/> of the face that
    /// <paramref name="eye"/> would see: points on the front of the head's ball about <paramref name="face"/>, which looks
    /// along <paramref name="look"/>, each hidden when its line from the eye meets the friend. False when the camera sees
    /// only the back of the head.</summary>
    public static bool BodyCovers(
        Vector3 eye,
        Vector3 face,
        Vector3 look,
        Vector3 head,
        Vector3 shoulderLeft,
        Vector3 shoulderRight,
        Vector3 hip
    )
    {
        look.Y = 0f;
        if (look.LengthSquared() < 1e-6f)
            return false;
        look = Vector3.Normalize(look);
        var side = Vector3.Cross(Vector3.UnitY, look);
        var neck = (shoulderLeft + shoulderRight) * 0.5f;
        int seen = 0,
            hidden = 0;
        for (int across = -2; across <= 2; across++)
        for (int up = -2; up <= 1; up++)
        {
            // Steps of an eighth of a turn's half: 45 degrees to each side and down, 22.5 up, where a hat's brim begins.
            float yaw = across * MathF.PI / 8f;
            float pitch = up * MathF.PI / 8f;
            var normal =
                (look * MathF.Cos(yaw) + side * MathF.Sin(yaw)) * MathF.Cos(pitch)
                + Vector3.UnitY * MathF.Sin(pitch);
            var point = face + normal * HeadRadius;
            if (Vector3.Dot(normal, eye - point) <= 0f)
                continue;
            seen++;
            if (
                Meets(eye, point, head, head, HeadRadius)
                || Meets(eye, point, shoulderLeft, shoulderRight, ShoulderRadius)
                || Meets(eye, point, neck, hip, ChestRadius)
            )
                hidden++;
        }
        return hidden > Sliver * seen;
    }

    /// <summary>Whether the line from <paramref name="eye"/> to <paramref name="point"/> passes through the balls of
    /// <paramref name="radius"/> along <paramref name="a"/> to <paramref name="b"/>.</summary>
    static bool Meets(Vector3 eye, Vector3 point, Vector3 a, Vector3 b, float radius)
    {
        const int Steps = 6;
        var line = point - eye;
        for (int i = 0; i <= Steps; i++)
        {
            var ball = Vector3.Lerp(a, b, i / (float)Steps);
            float t = Math.Clamp(
                Vector3.Dot(ball - eye, line) / Math.Max(line.LengthSquared(), 1e-6f),
                0f,
                1f
            );
            if ((eye + line * t - ball).LengthSquared() < radius * radius)
                return true;
        }
        return false;
    }
}
