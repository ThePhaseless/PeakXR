using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>One downward ray: whether it hit ground, and where.</summary>
public readonly struct LedgeHit
{
    public readonly bool Hit;
    public readonly Vector3 Point;

    /// <summary>A ray that hit at <paramref name="point"/>; <c>default</c> is a miss.</summary>
    public LedgeHit(Vector3 point)
    {
        Hit = true;
        Point = point;
    }
}

/// <summary>
/// The seven rays the Unity side casts for one pivot piece, passed in as data so the guard stays testable: the stand
/// point, halfway to it, and four corners 0.1 m around it (<see cref="LedgeGuard.CornerPoint"/>; 0-2 and 1-3 are the
/// diagonals).
/// </summary>
public readonly struct LedgeHits
{
    public readonly LedgeHit Centre;
    public readonly LedgeHit Half;
    public readonly LedgeHit C0;
    public readonly LedgeHit C1;
    public readonly LedgeHit C2;
    public readonly LedgeHit C3;

    public LedgeHits(
        LedgeHit centre,
        LedgeHit half,
        LedgeHit c0,
        LedgeHit c1,
        LedgeHit c2,
        LedgeHit c3
    )
    {
        Centre = centre;
        Half = half;
        C0 = c0;
        C1 = c1;
        C2 = c2;
        C3 = c3;
    }
}

/// <summary>
/// Keeps a pivot piece, motion PeakXR makes on its own, off ground that is missing, more than <see cref="MaxDrop"/>
/// below the ground's plane, or steeper than walkable (#167). Drops are judged against the plane under the feet, so
/// a move down a walkable slope passes; the slope comes from four hits, so one steep facet on walkable rock passes.
/// Level vectors are world (x, z).
/// </summary>
public static class LedgeGuard
{
    /// <summary>Deepest drop below the ground's plane a piece may land on (m).</summary>
    public const float MaxDrop = 0.5f;

    /// <summary>How far past the move the stand point sits (m): the feet's reach.</summary>
    public const float Probe = 0.15f;

    /// <summary>How far around the stand point the corner rays sit (m).</summary>
    public const float Corner = 0.1f;

    // Float slack so a drop of exactly MaxDrop, or a slope of exactly maxAngle, passes.
    const float Slack = 1e-4f;

    /// <summary>How far, in metres, the four corner hits' diagonal midpoints may disagree before
    /// <see cref="PieceNormal"/> takes them for a bump (a 5 cm pebble under one ray gives 0.05) and keeps the game's
    /// normal.</summary>
    const float NonPlanar = 0.02f;

    /// <summary>Where the feet would stand: <paramref name="feet"/> plus the move plus <see cref="Probe"/> along it.</summary>
    public static Vector2 StandPoint(Vector2 feet, Vector2 move)
    {
        float len = move.Length();
        return len > 0f ? feet + move * (1f + Probe / len) : feet;
    }

    /// <summary>Corner ray <paramref name="i"/> (0-3) around <paramref name="stand"/>, a quarter turn apart.</summary>
    public static Vector2 CornerPoint(Vector2 stand, int i) =>
        stand
        + i switch
        {
            0 => new Vector2(Corner, 0f),
            1 => new Vector2(0f, Corner),
            2 => new Vector2(-Corner, 0f),
            _ => new Vector2(0f, -Corner),
        };

    /// <summary>
    /// How far above the feet each ray starts and how far down it reaches, so its origin clears any walkable slope
    /// uphill and it reaches <see cref="MaxDrop"/> below the slope's plane downhill.
    /// </summary>
    public static (float above, float length) RayExtent(float moveLength, float maxAngleDeg)
    {
        float rise = (moveLength + Probe) * MathF.Tan(maxAngleDeg * MathF.PI / 180f);
        return (MaxDrop + rise, 2f * MaxDrop + 2f * rise);
    }

    /// <param name="feet">FeetMid in the world.</param>
    /// <param name="groundNormal">The ground's normal under the feet (<c>data.groundNormal</c>).</param>
    /// <param name="move">The piece's level move.</param>
    /// <param name="hits">The rays cast at <see cref="StandPoint"/>, halfway to it, and <see cref="CornerPoint"/>.</param>
    /// <param name="maxAngleDeg">The steepest walkable slope (<c>CharacterMovement.maxAngle</c>).</param>
    /// <param name="why">Why the piece was refused, for the log; null when allowed.</param>
    public static bool CanStand(
        Vector3 feet,
        Vector3 groundNormal,
        Vector2 move,
        in LedgeHits hits,
        float maxAngleDeg,
        out string why
    )
    {
        // No normal (or one facing down) has no plane to judge against: judge against level ground.
        var n = groundNormal.Y > 0.05f ? groundNormal : Vector3.UnitY;
        var level = new Vector2(feet.X, feet.Z);
        var stand = StandPoint(level, move);
        if (!hits.Centre.Hit)
        {
            why = "no ground at the stand point";
            return false;
        }
        if (
            Drop(feet, n, stand - level, hits.Centre)
            || Drop(feet, n, (stand - level) * 0.5f, hits.Half)
        )
        {
            why = "drop past 0.5 m below the ground's plane";
            return false;
        }
        int corners =
            (hits.C0.Hit ? 1 : 0)
            + (hits.C1.Hit ? 1 : 0)
            + (hits.C2.Hit ? 1 : 0)
            + (hits.C3.Hit ? 1 : 0);
        if (corners < 3)
        {
            why = "fewer than three corner hits";
            return false;
        }
        // A degenerate plane (no length) is not judged, as before the plane moved into TryPlane.
        if (
            TryPlane(hits.C0, hits.C1, hits.C2, hits.C3, out var plane)
            && plane.Y < MathF.Cos((maxAngleDeg + Slack) * MathF.PI / 180f)
        )
        {
            why = "slope past maxAngle";
            return false;
        }
        why = null;
        return true;
    }

    /// <summary>A miss, or a hit more than <see cref="MaxDrop"/> below the plane through the feet at level offset
    /// <paramref name="d"/>.</summary>
    static bool Drop(Vector3 feet, Vector3 n, Vector2 d, LedgeHit hit) =>
        !hit.Hit || feet.Y - (n.X * d.X + n.Z * d.Y) / n.Y - hit.Point.Y > MaxDrop + Slack;

    /// <summary>
    /// The ground's unit normal, pointing up, through the corner hits (<see cref="CornerPoint"/>): the diagonals'
    /// cross product with four hits, the triangle with three. False with fewer than three hits or no plane.
    /// </summary>
    public static bool TryPlane(
        in LedgeHit c0,
        in LedgeHit c1,
        in LedgeHit c2,
        in LedgeHit c3,
        out Vector3 normal
    )
    {
        int corners = (c0.Hit ? 1 : 0) + (c1.Hit ? 1 : 0) + (c2.Hit ? 1 : 0) + (c3.Hit ? 1 : 0);
        normal = default;
        if (corners < 3)
            return false;
        var plane =
            corners == 4
                ? Vector3.Cross(c2.Point - c0.Point, c3.Point - c1.Point)
                : Triangle(c0, c1, c2, c3);
        float length = plane.Length();
        if (length < 1e-6f)
            return false;
        normal = plane.Y < 0f ? -plane / length : plane / length;
        return true;
    }

    /// <summary>
    /// The normal a pivot piece and the rigid turn follow: the plane through the corner rays around the destination
    /// feet, or <paramref name="gameNormal"/> when fewer than three hit, four hit off one plane (a bump under one ray)
    /// or the plane is steeper than walkable. The
    /// game's normal comes from its highest contact sample (CharacterMovement.cs:724-751), which tilts under one foot
    /// raised on a rock (run 2026-11-16-round6-filtered vr.311 snap 90: about 11 degrees, a 0.097 m foot lift).
    /// </summary>
    /// <param name="fromRays">The rays gave the normal.</param>
    public static Vector3 PieceNormal(
        in LedgeHit c0,
        in LedgeHit c1,
        in LedgeHit c2,
        in LedgeHit c3,
        Vector3 gameNormal,
        float maxAngleDeg,
        out bool fromRays
    )
    {
        // Four hits whose diagonals' midpoints disagree by more than NonPlanar are a bump under one ray, not a slope.
        bool bumped =
            c0.Hit
            && c1.Hit
            && c2.Hit
            && c3.Hit
            && MathF.Abs(c0.Point.Y + c2.Point.Y - c1.Point.Y - c3.Point.Y) > NonPlanar;
        fromRays =
            TryPlane(c0, c1, c2, c3, out var plane)
            && !bumped
            && plane.Y >= MathF.Cos((maxAngleDeg + Slack) * MathF.PI / 180f);
        return fromRays ? plane : gameNormal;
    }

    /// <summary>The plane's normal through the three corners that hit (orientation does not matter).</summary>
    static Vector3 Triangle(in LedgeHit c0, in LedgeHit c1, in LedgeHit c2, in LedgeHit c3)
    {
        if (!c0.Hit)
            return Vector3.Cross(c2.Point - c1.Point, c3.Point - c1.Point);
        if (!c1.Hit)
            return Vector3.Cross(c2.Point - c0.Point, c3.Point - c0.Point);
        if (!c2.Hit)
            return Vector3.Cross(c1.Point - c0.Point, c3.Point - c0.Point);
        return Vector3.Cross(c1.Point - c0.Point, c2.Point - c0.Point);
    }
}
