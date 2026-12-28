using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Aim directions and on-screen sizes for hand-aimed tools. In VR the aim comes from the hands, so a
/// two-handed tool aims along the line between the hands, and sizes that the game derives from the flat
/// camera's field of view use a fixed reference angle instead (the headset reports its own wide eye FOV).
/// </summary>
public static class AimMath
{
    /// <summary>
    /// Aim along the two-hand axis: from the holding hand toward the supporting hand, flipped when the support
    /// hand is behind (the axis always points the way the holding hand points). Falls back to
    /// <paramref name="holdForward"/> when the hands are closer than <paramref name="minSeparation"/>.
    /// </summary>
    public static Vector3 TwoHandDirection(
        Vector3 holdPos,
        Vector3 supportPos,
        Vector3 holdForward,
        float minSeparation
    )
    {
        var axis = supportPos - holdPos;
        float len = axis.Length();
        if (len < minSeparation || len < 1e-5f)
            return SafeNormalize(holdForward);
        axis /= len;
        return Vector3.Dot(axis, holdForward) < 0f ? -axis : axis;
    }

    /// <summary>
    /// The one aim of a launcher held in both hands, for its drawn barrel and its shot alike: along the hands
    /// (<see cref="GripMath.TwoHandAim"/>) while the support hand is ahead of the main fist, within
    /// <see cref="ConeDeg"/> of the barrel as the main hand holds it; beside the stock, behind the fist or too close,
    /// where the main hand points. It keeps the turn it last gave, in the held item's frame, so each switch eases from
    /// there. A new one starts on the held barrel, so the join eases in here too.
    /// </summary>
    public sealed class LauncherAim
    {
        /// <summary>The support hand takes the aim this near the barrel (degrees).</summary>
        public const float ConeDeg = 45f;

        /// <summary>It keeps the aim this much (degrees) past the cone, so a hand at the edge does not flicker.</summary>
        public const float ConeSlackDeg = 5f;

        private bool along;
        private float switchedAt = float.NegativeInfinity;
        private Quaternion from = Quaternion.Identity;
        private Quaternion last = Quaternion.Identity;

        /// <summary>
        /// The launcher's rotation at <paramref name="now"/> (seconds) for the one-hand hold <paramref name="rot"/>,
        /// whose +Z is the barrel; it turns about <paramref name="holdPos"/>. Timed, so any number of calls in a tick
        /// give the same turn. A support hand at <paramref name="holdPos"/> eases it back onto the held barrel.
        /// </summary>
        public Quaternion Turn(
            Quaternion rot,
            Vector3 holdPos,
            Vector3 supportPos,
            float minSeparation,
            float now
        )
        {
            var barrel = UnityQuat.Rotate(rot, Vector3.UnitZ);
            var span = supportPos - holdPos;
            float len = span.Length();
            float cone = along ? ConeDeg + ConeSlackDeg : ConeDeg;
            bool ahead =
                len >= minSeparation
                && len > 1e-5f
                && Vector3.Dot(span, barrel) >= len * MathF.Cos(cone * UnityQuat.Deg2Rad);
            if (ahead != along)
            {
                along = ahead;
                switchedAt = now;
                from = last;
            }
            var turn = Quaternion.Identity;
            if (ahead)
            {
                turn = UnityQuat.Mul(
                    Quaternion.Inverse(rot),
                    GripMath.TwoHandAim(rot, barrel, holdPos, supportPos, minSeparation)
                );
            }
            last = GripMath.Slerp(from, turn, TwoHandPose.Weight(now - switchedAt));
            return Quaternion.Normalize(UnityQuat.Mul(rot, last));
        }

        /// <summary>Back onto the held barrel at once: another item, or a hold that ended.</summary>
        public void Reset()
        {
            along = false;
            switchedAt = float.NegativeInfinity;
            from = last = Quaternion.Identity;
        }
    }

    /// <summary>Size (metres) that spans <paramref name="angleDeg"/> at <paramref name="distance"/>.</summary>
    public static float AngularSize(float distance, float angleDeg) =>
        2f * distance * MathF.Tan(angleDeg * 0.5f * UnityQuat.Deg2Rad);

    /// <summary>The ping marker's frustum-height scale (vanilla <c>PointPing.Go</c>), computed from a fixed
    /// reference angle and clamped to the marker's own range.</summary>
    public static float PingMarkerScale(
        float distance,
        float referenceFovDeg,
        float minScale,
        float maxScale
    )
    {
        float s = AngularSize(distance, referenceFovDeg);
        return s < minScale ? minScale
            : s > maxScale ? maxScale
            : s;
    }

    static Vector3 SafeNormalize(Vector3 v)
    {
        float len = v.Length();
        return len > 1e-6f ? v / len : new Vector3(0f, 0f, 1f);
    }
}
