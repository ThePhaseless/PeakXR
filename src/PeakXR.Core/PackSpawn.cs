using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Where a pack let go from a carry spawns, out of its dropper's body and the ground (#257). The game spawns a slot's
/// item upright (DropItemFromSlotRPC, CharacterItems.cs:358), so the pack is a box in world axes; the stand-in's place
/// sat in the carrying arm's capsule or a slope, and the physics threw the new pack out at 3.7-5.7 m/s in one step.
/// The spawn point is what the drop RPC sends, so moving it works in every room, where a collision ignore would only
/// hold on the master that simulates the pack.
/// </summary>
public static class PackSpawn
{
    /// <summary>How far (m) the pack's box stays off every body capsule: past the physics contact offset.</summary>
    public const float Clearance = 0.03f;

    /// <summary>The farthest (m) a spawn is pushed off the body: past it the pack goes where the push ended.</summary>
    public const float MaxPush = 0.8f;

    /// <summary>The push's march step (m): the push found is the least to this step.</summary>
    public const float PushStep = 0.01f;

    /// <summary>The least distance (m) from <paramref name="p"/> to the box <paramref name="min"/>-<paramref name="max"/>;
    /// 0 inside.</summary>
    public static float BoxDistance(Vector3 p, Vector3 min, Vector3 max) =>
        Vector3.Distance(p, Vector3.Clamp(p, min, max));

    /// <summary>The least distance (m) from segment <paramref name="a"/>-<paramref name="b"/> to the box. The distance
    /// to a convex set is convex along a line, so a ternary search over the segment finds it (to about 1e-5 of the
    /// segment's length).</summary>
    public static float SegmentBoxDistance(Vector3 a, Vector3 b, Vector3 min, Vector3 max)
    {
        float lo = 0f,
            hi = 1f;
        for (int i = 0; i < 40; i++)
        {
            float m1 = lo + ((hi - lo) / 3f);
            float m2 = hi - ((hi - lo) / 3f);
            if (
                BoxDistance(Vector3.Lerp(a, b, m1), min, max)
                <= BoxDistance(Vector3.Lerp(a, b, m2), min, max)
            )
                hi = m2;
            else
                lo = m1;
        }
        return BoxDistance(Vector3.Lerp(a, b, (lo + hi) * 0.5f), min, max);
    }

    /// <summary>The box's least gap (m) to the first <paramref name="count"/> body capsules: negative where it runs
    /// into one; <see cref="float.MaxValue"/> for none.</summary>
    public static float BodyGap(Vector3 min, Vector3 max, BodyShape[] body, int count)
    {
        float least = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            var s = body[i];
            least = MathF.Min(least, SegmentBoxDistance(s.A, s.B, min, max) - s.Radius);
        }
        return least;
    }

    /// <summary>The flat way from the body's <paramref name="centre"/> to the pack's: the push keeps the pack on the
    /// side it was held. <paramref name="fallback"/> (flattened) when the pack is over or under the body's axis.</summary>
    public static Vector3 Away(Vector3 centre, Vector3 pack, Vector3 fallback)
    {
        var d = new Vector3(pack.X - centre.X, 0f, pack.Z - centre.Z);
        if (d.LengthSquared() < 1e-6f)
            d = new Vector3(fallback.X, 0f, fallback.Z);
        return d.LengthSquared() < 1e-12f ? Vector3.UnitZ : Vector3.Normalize(d);
    }

    /// <summary>How many flat ways <see cref="LeastPushWay"/> tries, evenly round, the first being the away way.</summary>
    public const int Ways = 16;

    /// <summary>
    /// The flat way out of the first <paramref name="count"/> <paramref name="body"/> capsules that needs the least
    /// push for the upright box (<paramref name="min"/>-<paramref name="max"/>, item frame) at <paramref name="root"/>:
    /// the least move from where the pack was let go. <see cref="Ways"/> ways starting at <paramref name="away"/>,
    /// which wins a tie, so a spawn already clear keeps it. A way still in the body at <see cref="MaxPush"/> loses to
    /// any that clears.
    /// </summary>
    public static Vector3 LeastPushWay(
        Vector3 root,
        Vector3 min,
        Vector3 max,
        BodyShape[] body,
        int count,
        Vector3 away
    )
    {
        var best = away;
        float bestPush = float.MaxValue;
        for (int i = 0; i < Ways; i++)
        {
            float a = i * 2f * MathF.PI / Ways;
            var way = new Vector3(
                (away.X * MathF.Cos(a)) - (away.Z * MathF.Sin(a)),
                0f,
                (away.X * MathF.Sin(a)) + (away.Z * MathF.Cos(a))
            );
            float s = 0f;
            while (
                s < bestPush
                && s <= MaxPush
                && BodyGap(root + (way * s) + min, root + (way * s) + max, body, count) < Clearance
            )
                s += PushStep;
            if (s < bestPush)
            {
                bestPush = s;
                best = way;
            }
            if (bestPush == 0f)
                break;
        }
        return best;
    }

    /// <summary>
    /// The spawn root moved out of the body and the ground: <paramref name="root"/> (from
    /// <see cref="PackStrap.DropRoot"/>) is pushed flat along <paramref name="away"/> by the least march of
    /// <see cref="PushStep"/> that leaves the upright box (<paramref name="min"/>-<paramref name="max"/>, item frame)
    /// <see cref="Clearance"/> off every one of the first <paramref name="count"/> <paramref name="body"/> capsules
    /// (<see cref="MaxPush"/> at most), then lifted by what the <paramref name="ground"/> probe finds under any corner
    /// plus <see cref="PackStrap.DropClear"/>. A push uphill can meet the slope and a lift can meet a part above, so it
    /// goes round up to three times. Once a drop, not per frame.
    /// </summary>
    public static Vector3 Place<TProbe>(
        ref TProbe ground,
        Vector3 root,
        Vector3 min,
        Vector3 max,
        BodyShape[] body,
        int count,
        Vector3 away,
        out float pushed,
        out float lifted
    )
        where TProbe : struct, PackStrap.IGroundProbe
    {
        pushed = 0f;
        lifted = 0f;
        for (int pass = 0; pass < 3; pass++)
        {
            float s = 0f;
            while (
                pushed + s < MaxPush
                && BodyGap(root + (away * s) + min, root + (away * s) + max, body, count)
                    < Clearance
            )
                s = MathF.Min(s + PushStep, MaxPush - pushed);
            root += away * s;
            pushed += s;
            float depth = ground.Depth(root, Quaternion.Identity);
            if (depth <= 0f)
                break;
            root.Y += depth + PackStrap.DropClear;
            lifted += depth + PackStrap.DropClear;
            if (BodyGap(root + min, root + max, body, count) >= Clearance)
                break;
        }
        return root;
    }
}
