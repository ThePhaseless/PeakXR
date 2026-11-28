using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The strap hold of a pack in one hand (#257): the pack hangs from the fist by its top, upright, its front turned
/// outward, the way a bag is carried by its handle. One rule for the real held pack and every stand-in, so they agree.
/// Right-hand pose; the left hand takes its plain mirror (<see cref="GripMath.MirrorX"/>), since packs are even across
/// their x = 0 to within 0 to 0.027 m (measured, docs/research/item-left-holds.csv, <c>mirror_asym_p95</c>).
/// </summary>
public static class PackStrap
{
    /// <summary>How far under the hand bone the pack's top hangs, metres: the strap inside a closed fist.</summary>
    public const float StrapDrop = 0.03f;

    private static readonly Vector3 DefaultFront = new(0f, 0f, -1f);

    /// <summary>
    /// The item pose in the right controller's frame: item +Y on controller +Y, the horizontal part of
    /// <paramref name="front"/> (item frame; (0, 0, -1) when it has none) on controller +X, and <paramref name="top"/>
    /// (item frame) <see cref="StrapDrop"/> under <paramref name="bonePos"/> (the hand bone in the controller frame).
    /// </summary>
    public static void InController(
        Vector3 bonePos,
        Vector3 top,
        Vector3 front,
        out Vector3 pos,
        out Quaternion rot
    )
    {
        float fx = front.X,
            fz = front.Z;
        if (fx * fx + fz * fz < 1e-8f)
        {
            fx = DefaultFront.X;
            fz = DefaultFront.Z;
        }
        // A yaw about +Y adds to the heading atan2(x, z); +X sits at heading 90 degrees.
        rot = Quaternion.Normalize(
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, (MathF.PI / 2f) - MathF.Atan2(fx, fz))
        );
        pos = bonePos - new Vector3(0f, StrapDrop, 0f) - UnityQuat.Rotate(rot, top);
    }
}
