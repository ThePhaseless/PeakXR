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

    /// <summary>
    /// How far the strap pose is lifted so the pack hangs clear of the ground: the lift so far, raised for one corner
    /// of the pack's colliders. A hand held low puts the hanging pack's place in the ground, where no carry can bring
    /// it: the Backpack then lay 0.09 m and 24.5 degrees off its hold with its colliders 0.22 m under the ground at
    /// their place (vr.594). The game's own hold stays out of terrain too (CharacterItems.cs:707-717). Each corner
    /// is probed straight down from <paramref name="top"/>, the height of the pack's highest corner, so only ground
    /// the pack stands over counts, never a wall it is held against or a roof above it; <paramref name="hit"/> is how
    /// far down that probe met the ground (negative: nothing down to the corner). The pose moves straight up by the
    /// deepest corner's depth and no further, so the strap leaves the fist by no more than the ground takes.
    /// </summary>
    public static float GroundLift(float lift, float top, float cornerY, float hit) =>
        hit < 0f ? lift : MathF.Max(lift, top - hit - cornerY);

    /// <summary>
    /// The <paramref name="lift"/> the strap allows: only until the pack's top (<paramref name="topY"/>, at the
    /// unlifted pose) reaches the height of the fist that holds it (<paramref name="fistY"/>). A strap pulls and
    /// never pushes, so a hand in a ditch or under a ledge cannot send the pack up through its own arm; past the cap
    /// the pack's place stays in the ground and the world holds the pack back, as it does any item. The top hangs
    /// <see cref="StrapDrop"/> under the fist, so the cap is that slack as the hand's tilt leaves it.
    /// </summary>
    public static float CappedLift(float lift, float fistY, float topY) =>
        MathF.Min(lift, MathF.Max(0f, fistY - topY));
}
