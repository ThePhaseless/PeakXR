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

    /// <summary>The farthest (m) a spawn is pushed off the body: past it the pack goes where the push ended. A body
    /// fallen across the let-go spot of a pass-out needed 0.87-1.24 m in every way: at 0.8 the 1.0 x 1.14 x 0.83 m pack
    /// spawned 0.2-0.38 m into its head, which shoved it on the first step (vr.590, b66 g45e).</summary>
    public const float MaxPush = 1.2f;

    /// <summary>The push's march step (m): the push found is the least to this step.</summary>
    public const float PushStep = 0.01f;

    /// <summary>How far (m) ahead of the hip vanilla's pass-out drop spawns the first belt slot
    /// (CharacterItems.DropAllItems, CharacterItems.cs:315-339).</summary>
    public const float SlotDropAhead = 0.6f;

    /// <summary>How far (m) up each earlier drop of the same pass-out stacks the next belt slot's spawn.</summary>
    public const float SlotDropStack = 0.5f;

    /// <summary>Where vanilla's pass-out drop spawns a belt slot: <see cref="SlotDropAhead"/> along the hip's forward
    /// (flipped up when it points down), then <see cref="SlotDropStack"/> up for the held item's drop and for each of the
    /// <paramref name="sent"/> slot drops sent before it. The pass-out pack is kept clear of these (#257).</summary>
    public static Vector3 PassOutSlotSpawn(
        Vector3 hip,
        Vector3 hipForward,
        bool heldDrops,
        int sent
    )
    {
        var f = hipForward.Y < 0f ? -hipForward : hipForward;
        return hip
            + (f * SlotDropAhead)
            + (Vector3.UnitY * (SlotDropStack * (sent + (heldDrops ? 1 : 0))));
    }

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
        int searches = 0;
        return BodyGap(min, max, body, count, ref searches);
    }

    /// <inheritdoc cref="BodyGap(Vector3, Vector3, BodyShape[], int)"/>
    /// <param name="searches">Counts the <see cref="SegmentBoxDistance"/> searches run: a capsule whose bound (its
    /// middle's distance less half its length and its radius) cannot beat the least gap so far is skipped.</param>
    public static float BodyGap(
        Vector3 min,
        Vector3 max,
        BodyShape[] body,
        int count,
        ref int searches
    )
    {
        float least = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            var s = body[i];
            float bound =
                BoxDistance((s.A + s.B) * 0.5f, min, max)
                - (Vector3.Distance(s.A, s.B) * 0.5f)
                - s.Radius;
            if (bound >= least)
                continue;
            searches++;
            least = MathF.Min(least, SegmentBoxDistance(s.A, s.B, min, max) - s.Radius);
        }
        return least;
    }

    /// <summary><see cref="MaxPush"/> in <see cref="PushStep"/>s: the push is counted in whole steps, so its cap is
    /// an exact count and no float sum can stop short of it.</summary>
    public static readonly int MaxSteps = (int)MathF.Round(MaxPush / PushStep);

    /// <summary>
    /// The first step count in <paramref name="from"/>..<paramref name="to"/> at which the box, moved that many
    /// <see cref="PushStep"/>s along <paramref name="way"/>, sits <see cref="Clearance"/> off the body;
    /// <paramref name="to"/> + 1 when none does. A move of d changes the box's distance to any part by d at most, so
    /// at a gap g no count short of (<see cref="Clearance"/> - g) / <see cref="PushStep"/> more clears: the march
    /// skips those and finds the same step the plain march would.
    /// </summary>
    public static int ClearStep(
        Vector3 root,
        Vector3 way,
        Vector3 min,
        Vector3 max,
        BodyShape[] body,
        int count,
        int from,
        int to,
        ref int searches
    )
    {
        int k = from;
        while (k <= to)
        {
            var at = root + (way * (k * PushStep));
            float gap = BodyGap(at + min, at + max, body, count, ref searches);
            if (gap >= Clearance)
                return k;
            k += Math.Max(1, (int)((Clearance - gap) / PushStep));
        }
        return to + 1;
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

    /// <summary>How many flat ways <see cref="Spawn{TGround, TWorld}"/> tries, evenly round, the first being the
    /// away way.</summary>
    public const int Ways = 16;

    /// <summary>The <paramref name="i"/>th of <see cref="Ways"/> flat ways, turned from <paramref name="away"/>.</summary>
    public static Vector3 Way(Vector3 away, int i)
    {
        float a = i * 2f * MathF.PI / Ways;
        return new Vector3(
            (away.X * MathF.Cos(a)) - (away.Z * MathF.Sin(a)),
            0f,
            (away.X * MathF.Sin(a)) + (away.Z * MathF.Cos(a))
        );
    }

    /// <summary>World geometry that is not the dropper's body: terrain, rock and walls.</summary>
    public interface IWorldProbe
    {
        /// <summary>Whether geometry lies in the world box <paramref name="min"/>-<paramref name="max"/> or on the
        /// line from <paramref name="from"/> (the box's centre where it was let go) to the box's centre: the line
        /// finds a box pushed wholly inside a rock, whose surface the box itself no longer meets.</summary>
        bool Blocked(Vector3 from, Vector3 min, Vector3 max);
    }

    /// <summary>How far (m) the world check's box keeps inside the pack's sides and top: a pack resting against a
    /// wall or a branch is clear, one pushed into it is not.</summary>
    public const float WorldSkin = 0.05f;

    /// <summary>How far (m) the world check's box starts over the pack's bottom. The lift clears the box's corners
    /// only (<see cref="PackStrap.IGroundProbe"/>), and ground under the middle of a 1.0 by 0.83 m pack can stand over
    /// them: a 30 degree ridge under its centre rises 0.415 tan 30 = 0.24 m. A wall or a rock stands taller than that.
    /// </summary>
    public const float WorldFloor = 0.25f;

    /// <summary>The least height (m) the world check's box keeps: a pack under <see cref="WorldSkin"/> plus
    /// <see cref="WorldFloor"/> tall (the Fannypack, 0.29 m) starts it lower instead of turning it inside out, which
    /// left only the centre line to test (#257).</summary>
    public const float WorldMinHeight = 0.05f;

    /// <summary>How far (m) under a pushed spot's box <see cref="GroundUnder{TGround}"/> looks for ground.</summary>
    public const float GroundReach = 1f;

    /// <summary>Pushes (m) within this of the least are about the same, and the slope chooses between them (#399): a
    /// body lies across the let-go spot a few centimetres off square, so its two ways out are never a step apart.</summary>
    public const float DownhillTie = 0.05f;

    /// <summary>How much higher (m) a tied way's ground must lie to win over the least push: level ground keeps it.</summary>
    public const float DownhillDrop = 0.05f;

    /// <summary><see cref="GroundUnder{TGround}"/> at way <paramref name="i"/>'s pushed spot (<paramref name="need"/>
    /// steps), read once a drop into <paramref name="high"/> (NaN: not yet).</summary>
    private static float SpotGround<TGround>(
        ref TGround ground,
        Span<float> high,
        int i,
        Vector3 root,
        Vector3 away,
        int need,
        Vector3 min,
        Vector3 max
    )
        where TGround : struct, PackStrap.IGroundProbe
    {
        if (float.IsNaN(high[i]))
            high[i] = GroundUnder(ref ground, root + (Way(away, i) * (need * PushStep)), min, max);
        return high[i];
    }

    /// <summary>
    /// The ground's height (world y) under the upright box <paramref name="min"/>-<paramref name="max"/> (item frame) at
    /// <paramref name="root"/>, read with the drop's own <paramref name="ground"/> probe, which sees ground only between
    /// the box's top and its bottom corners: the box is moved down in overlapping slabs of its height, from one slab
    /// over its place to <see cref="GroundReach"/> under its bottom, and the first that meets ground says how high it is.
    /// <see cref="float.NegativeInfinity"/> for none in reach (a drop past a ledge). Once a drop, a few ways at most.
    /// </summary>
    public static float GroundUnder<TGround>(
        ref TGround ground,
        Vector3 root,
        Vector3 min,
        Vector3 max
    )
        where TGround : struct, PackStrap.IGroundProbe
    {
        // Overlapping, so ground right at one slab's bottom corner is inside the next.
        float step = MathF.Max(max.Y - min.Y, WorldMinHeight) * 0.9f;
        int slabs = (int)MathF.Ceiling(GroundReach / step);
        for (int k = -1; k <= slabs; k++)
        {
            var at = root - (Vector3.UnitY * (k * step));
            float depth = ground.Depth(at, Quaternion.Identity);
            if (depth > 0f)
                return at.Y + min.Y + depth;
        }
        return float.NegativeInfinity;
    }

    /// <summary>
    /// Where a pack let go at <paramref name="root"/> (from <see cref="PackStrap.DropRoot"/>; the upright box
    /// <paramref name="min"/>-<paramref name="max"/> in item frame) spawns: pushed flat out of the first
    /// <paramref name="count"/> <paramref name="body"/> capsules the least way, lifted over the ground
    /// (<see cref="Place{TProbe}"/>), and clear of the <paramref name="world"/>. The <see cref="Ways"/> ways from
    /// <paramref name="away"/> (which wins a tie, so a spawn already clear keeps it) are tried from the least push up,
    /// a way still in the body at <see cref="MaxPush"/> last, and of pushes within <see cref="DownhillTie"/> of the
    /// least the one over higher ground first (<see cref="GroundUnder{TGround}"/>, #399); the first that places the pack
    /// unpushed, or whose placed box the world leaves clear (<see cref="WorldSkin"/>, <see cref="WorldFloor"/>), wins;
    /// <paramref name="refused"/> counts the ways the world turned down. With none left, the pack spawns unpushed, only
    /// lifted: in the body as before rather than in a wall (#257: a climb's drop below pushed it toward the rock the
    /// hands held).
    /// <paramref name="searches"/> counts the capsule searches run. Once a drop, not per frame.
    /// </summary>
    public static Vector3 Spawn<TGround, TWorld>(
        ref TGround ground,
        ref TWorld world,
        Vector3 root,
        Vector3 min,
        Vector3 max,
        BodyShape[] body,
        int count,
        Vector3 away,
        out float pushed,
        out float lifted,
        out int searches,
        out int refused
    )
        where TGround : struct, PackStrap.IGroundProbe
        where TWorld : struct, IWorldProbe
    {
        searches = 0;
        refused = 0;
        Span<int> need = stackalloc int[Ways];
        for (int i = 0; i < Ways; i++)
            need[i] = ClearStep(
                root,
                Way(away, i),
                min,
                max,
                body,
                count,
                0,
                MaxSteps,
                ref searches
            );
        var from = root + ((min + max) * 0.5f);
        float floor = Math.Clamp(max.Y - min.Y - WorldSkin - WorldMinHeight, 0f, WorldFloor);
        var skinMin = new Vector3(WorldSkin, floor, WorldSkin);
        var skinMax = new Vector3(WorldSkin, WorldSkin, WorldSkin);
        Span<float> high = stackalloc float[Ways];
        high.Fill(float.NaN);
        for (int tried = 0; tried < Ways; tried++)
        {
            int best = -1;
            for (int i = 0; i < Ways; i++)
            {
                if (need[i] >= 0 && (best < 0 || need[i] < need[best]))
                    best = i;
            }
            // Of the ways within DownhillTie of the least push, the one over the highest ground: a body that slides
            // after a pass-out goes downhill, into a pack cleared that way (#399). A clear spawn keeps its place, and
            // a way still in the body at MaxPush never wins: when the least push is near the cap, those fall in the tie.
            if (need[best] > 0)
            {
                int tie = need[best] + (int)MathF.Round(DownhillTie / PushStep);
                for (int i = 0; i < Ways; i++)
                {
                    if (
                        i != best
                        && need[i] >= 0
                        && need[i] <= tie
                        && need[i] <= MaxSteps
                        && SpotGround(ref ground, high, i, root, away, need[i], min, max)
                            > SpotGround(ref ground, high, best, root, away, need[best], min, max)
                                + DownhillDrop
                    )
                        best = i;
                }
            }
            need[best] = -1;
            // A spawn clear where it was let go still goes the full march: a lift can bring it into a part above.
            var at = Place(
                ref ground,
                root,
                min,
                max,
                body,
                count,
                Way(away, best),
                MaxSteps,
                out pushed,
                out lifted,
                ref searches
            );
            if (pushed == 0f || !world.Blocked(from, at + min + skinMin, at + max - skinMax))
                return at;
            refused++;
        }
        return Place(
            ref ground,
            root,
            min,
            max,
            body,
            count,
            away,
            0,
            out pushed,
            out lifted,
            ref searches
        );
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
        int searches = 0;
        return Place(
            ref ground,
            root,
            min,
            max,
            body,
            count,
            away,
            MaxSteps,
            out pushed,
            out lifted,
            ref searches
        );
    }

    /// <inheritdoc cref="Place{TProbe}(ref TProbe, Vector3, Vector3, Vector3, BodyShape[], int, Vector3, out float, out float)"/>
    /// <param name="steps">The push's cap in <see cref="PushStep"/>s, shared by the three rounds: a round pushes
    /// what the rounds before it left, so the march always ends (#257: a float budget stopped one ulp short of the
    /// cap and spun the main thread).</param>
    /// <param name="searches">Counts the capsule searches run.</param>
    public static Vector3 Place<TProbe>(
        ref TProbe ground,
        Vector3 root,
        Vector3 min,
        Vector3 max,
        BodyShape[] body,
        int count,
        Vector3 away,
        int steps,
        out float pushed,
        out float lifted,
        ref int searches
    )
        where TProbe : struct, PackStrap.IGroundProbe
    {
        int used = 0;
        lifted = 0f;
        for (int pass = 0; pass < 3; pass++)
        {
            int left = steps - used;
            int k = Math.Min(
                ClearStep(root, away, min, max, body, count, 0, left, ref searches),
                left
            );
            root += away * (k * PushStep);
            used += k;
            float depth = ground.Depth(root, Quaternion.Identity);
            if (depth <= 0f)
                break;
            root.Y += depth + PackStrap.DropClear;
            lifted += depth + PackStrap.DropClear;
            if (BodyGap(root + min, root + max, body, count, ref searches) >= Clearance)
                break;
        }
        pushed = used * PushStep;
        return root;
    }
}
