using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Eye gaze for other players (#303). The wire carries only the gaze direction in the head's frame, x right and y up,
/// clamped to a <see cref="MaxDegrees"/> cone: each receiver scales it by its own scout's eye limits, so prefab tuning
/// stays off the wire and a hostile value cannot roll the pupils out of the eye.
/// </summary>
public static class EyeGaze
{
    /// <summary>Widest eye turn sent or shown, from the head's forward.</summary>
    public const float MaxDegrees = 35f;

    /// <summary>Gaze change (head-local units, about 2 degrees) worth a ride packet on its own.</summary>
    public const float SendEpsilon = 0.035f;

    /// <summary>How long the last gaze holds through a blink or a gaze-less packet; matches the pose driver's stale time.</summary>
    public const double HoldSeconds = 0.5;

    static readonly float MaxSin = MathF.Sin(MaxDegrees * UnityQuat.Deg2Rad);

    /// <summary>
    /// The direction of <paramref name="gaze"/> in the frame of <paramref name="head"/> (both in the same space), as its
    /// right and up components, clamped to the cone. False for a zero-length or non-finite rotation.
    /// </summary>
    public static bool TryHeadLocal(Quaternion head, Quaternion gaze, out Vector2 local)
    {
        local = Vector2.Zero;
        if (!Usable(head) || !Usable(gaze))
            return false;
        var rel = UnityQuat.Mul(
            UnityQuat.Inverse(Quaternion.Normalize(head)),
            Quaternion.Normalize(gaze)
        );
        var dir = UnityQuat.Rotate(rel, Vector3.UnitZ);
        local = Clamp(new Vector2(dir.X, dir.Y), dir.Z);
        return true;
    }

    /// <summary>The receiver's clamp: a non-finite gaze becomes straight ahead, a longer one is cut to the cone's rim.</summary>
    public static Vector2 Clamp(Vector2 g)
    {
        if (!float.IsFinite(g.X) || !float.IsFinite(g.Y))
            return Vector2.Zero;
        float len = g.Length();
        return len > MaxSin ? g * (MaxSin / len) : g;
    }

    /// <summary>A direction at or behind the head's side (<paramref name="z"/> &lt;= 0) goes on the rim.</summary>
    static Vector2 Clamp(Vector2 g, float z)
    {
        float len = g.Length();
        if (z > 0f || !(len > 1e-6f))
            return Clamp(g);
        return g * (MaxSin / len);
    }

    /// <summary>
    /// The pupil offset PlayerEyeLook writes for this gaze: <c>x = XMax * right</c>, <c>y = -YMax * up</c>, the signs of
    /// its look-at branch (PlayerEyeLook.cs:89-93) and its look-direction branch (:96-104).
    /// </summary>
    public static Vector2 PupilTarget(Vector2 g, float xMax, float yMax)
    {
        var c = Clamp(g);
        return new Vector2(c.X * xMax, -c.Y * yMax);
    }

    static bool Usable(Quaternion q)
    {
        float lenSq = q.LengthSquared();
        return lenSq > 1e-12f && float.IsFinite(lenSq);
    }
}

/// <summary>The newest gaze and when it came, fresh for <see cref="EyeGaze.HoldSeconds"/>, so a blink keeps the eyes
/// put and a lost tracker or a silent sender hands back to the game. Kept in place by its owner; no allocation.</summary>
public struct GazeHold
{
    bool has;
    Vector2 gaze;
    double at;

    public void Set(Vector2 g, double now)
    {
        has = true;
        gaze = g;
        at = now;
    }

    public readonly bool TryGet(double now, out Vector2 g)
    {
        g = has ? gaze : Vector2.Zero;
        return has && now - at <= EyeGaze.HoldSeconds;
    }
}
