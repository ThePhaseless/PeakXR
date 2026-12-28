using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>A place on the training island: metres right and ahead of its middle, and the way it faces, in degrees
/// clockwise from ahead.</summary>
public readonly record struct IslandSpot(float X, float Z, float Yaw);

/// <summary>Where a signpost's sprite and text go: metres in the outline's frame, turned <paramref name="Tilt"/> degrees
/// counter-clockwise with the board.</summary>
public readonly record struct ArrowField(Vector2 Centre, Vector2 Size, float Tilt);

/// <summary>
/// The training island's shape and where everything on it stands, as plain numbers so the walkable ground, the ramp and
/// the distances are tested without the game. Local frame: x right, z ahead, y above the sea; the campfire is the
/// origin, and angles are clockwise from ahead.
/// </summary>
public static class TrainingIsland
{
    /// <summary>The island's middle at sea level in the airport scene: above the hall, inside its light volume, and in the
    /// middle between the game's two walls of fog (<see cref="ClearSide"/>).</summary>
    public static readonly Vector3 Centre = new(0f, 60f, 300f);

    /// <summary>The game's screen fog (shader <c>GD/ScreenFog</c>) also grows with the world's x, whatever the distance to
    /// the eye: none up to 100 m to either side, all white from 155 m on.</summary>
    public const float ClearSide = 100f;

    /// <summary>Height of the flat ground.</summary>
    public const float Plateau = 1.2f;
    public const float PlateauRadius = 17f;
    public const float ShoreRadius = 24f;

    /// <summary>Where the ground ends, under water.</summary>
    public const float EdgeRadius = 34f;
    const float EdgeHeight = -2.5f;

    /// <summary>The way from the campfire to the middle of the cliff.</summary>
    public const float CliffAngle = 52f;

    /// <summary>From the campfire to the cliff's sheer face.</summary>
    public const float CliffFace = 12.5f;

    /// <summary>The cliff's top above the plateau.</summary>
    public const float CliffRise = 5.5f;
    public const float CliffWidth = 7f;
    public const float CliffDepth = 5f;

    /// <summary>The way up, on the cliff's clockwise side.</summary>
    public const float RampLength = 13f;

    /// <summary>How far out the cliff's back and counter-clockwise side slope down.</summary>
    const float CliffSkirt = 3f;

    /// <summary>Standing this near a signpost, on the ground plane, chooses its lesson.</summary>
    public const float PostRadius = 1.2f;

    /// <summary>How deep the body's centre goes before the player is put back on land.</summary>
    const float WaterDepth = 0.3f;

    const float DegToRad = MathF.PI / 180f;

    /// <summary>The ground's height above the sea.</summary>
    public static float Height(float x, float z)
    {
        float radius = MathF.Sqrt(x * x + z * z);
        float ground =
            radius <= ShoreRadius
                ? Plateau * Falloff(radius - PlateauRadius, ShoreRadius - PlateauRadius)
                : EdgeHeight * (1f - Falloff(radius - ShoreRadius, EdgeRadius - ShoreRadius));

        var point = new Vector2(x, z);
        float outward = Vector2.Dot(point, Direction(CliffAngle)) - CliffFace;
        if (outward < 0f)
            return ground;
        float clockwise = Vector2.Dot(point, Direction(CliffAngle + 90f));
        return ground
            + CliffRise
                * Falloff(outward - CliffDepth, CliffSkirt)
                * Falloff(clockwise - CliffWidth / 2f, RampLength)
                * Falloff(-clockwise - CliffWidth / 2f, CliffSkirt);
    }

    /// <summary>Whether a body whose centre is <paramref name="y"/> above the sea has fallen in.</summary>
    public static bool InWater(float y) => y < -WaterDepth;

    /// <summary>Where the player stands for a lesson, facing its board. The station's things stand within 15 degrees of
    /// straight away from the campfire.</summary>
    public static IslandSpot Stand(LessonId lesson)
    {
        var (angle, distance) = Station(lesson);
        return Spot(Direction(angle) * distance, angle + BoardAngle);
    }

    /// <summary>The lesson's signpost, facing the campfire: beside the way to the station, and far enough from the
    /// standing spot that a player put there is not at the post.</summary>
    public static IslandSpot Post(LessonId lesson)
    {
        var (angle, distance) = Station(lesson);
        return Spot(
            Direction(angle) * (distance - 1.5f) + Direction(angle - 90f) * 1.6f,
            angle + 180f
        );
    }

    /// <summary>The lesson's board, facing the standing spot.</summary>
    public static IslandSpot Board(LessonId lesson)
    {
        var (angle, distance) = Station(lesson);
        return Spot(
            Direction(angle) * distance + Direction(angle + BoardAngle) * 1.6f,
            angle + BoardAngle + 180f
        );
    }

    /// <summary>From straight away from the campfire to the board, clockwise.</summary>
    const float BoardAngle = 35f;

    static (float Angle, float Distance) Station(LessonId lesson) =>
        lesson switch
        {
            LessonId.FirstSteps => (-60f, 13f),
            LessonId.Hands => (0f, 13f),
            LessonId.Climbing => (CliffAngle, 9.5f),
            LessonId.Tools => (125f, 13f),
            LessonId.Team => (180f, 13f),
            LessonId.Camp => (-120f, 13f),
            _ => throw new ArgumentOutOfRangeException(nameof(lesson), lesson, null),
        };

    static IslandSpot Spot(Vector2 at, float yaw) => new(at.X, at.Y, yaw);

    static Vector2 Direction(float degrees) =>
        new(MathF.Sin(degrees * DegToRad), MathF.Cos(degrees * DegToRad));

    /// <summary>1 up to the start of a slope, 0 from its end on.</summary>
    static float Falloff(float past, float length) => 1f - Math.Clamp(past / length, 0f, 1f);

    // The signpost's drawing: an arrow to the right, y down, in units of 6 mm.
    const float ArrowUnit = 0.006f;
    const float ArrowMargin = 4f;
    static readonly Vector2[] ArrowDrawing =
    {
        new(-84f, -22f),
        new(66f, -26f),
        new(86f, 0f),
        new(67f, 25f),
        new(-83f, 22f),
    };

    /// <summary>How far each point is moved per lesson, at most 2 units, so the posts look cut by hand.</summary>
    static readonly Vector2[][] ArrowNudges =
    {
        new Vector2[] { new(0f, 1f), new(1f, -1f), new(-1f, 1f), new(0f, -1f), new(1f, 0f) },
        new Vector2[] { new(1f, -1f), new(-1f, 1f), new(1f, -1f), new(1f, 1f), new(-1f, 1f) },
        new Vector2[] { new(-1f, 0f), new(0f, 2f), new(0f, 1.5f), new(-1f, 0f), new(0f, -1f) },
        new Vector2[] { new(1f, 1f), new(1f, 0f), new(-1.5f, -1f), new(1f, -1f), new(-1f, -1f) },
        new Vector2[] { new(-1f, -1f), new(-1f, -1f), new(1f, 1f), new(0f, 1f), new(1f, 1f) },
        new Vector2[] { new(0f, -1f), new(1f, 1f), new(0f, -1.5f), new(-1f, 1f), new(0f, 1.5f) },
    };

    /// <summary>The lesson's signpost outline in metres, y up, clockwise from the tail's upper corner; the tip points
    /// right, the way to the station as seen from the campfire. Allocates; call when the post is built.</summary>
    public static Vector2[] Arrow(LessonId lesson)
    {
        var points = ArrowPoints(lesson);
        for (int i = 0; i < points.Length; i++)
            points[i] = OnBoard(points[i], Tilt(lesson));
        return points;
    }

    /// <summary>The largest upright field on the untilted arrow that keeps the same margin to every edge it
    /// faces.</summary>
    public static ArrowField ArrowField(LessonId lesson)
    {
        var p = ArrowPoints(lesson);
        float left = p[0].X;
        float right = p[1].X;
        float top = 0f;
        float bottom = 0f;
        // Each side depends on its neighbours only through the edges' slight slant, so this settles in a few rounds.
        for (int i = 0; i < 16; i++)
        {
            top = MathF.Max(InsetY(p, 0, left), InsetY(p, 0, right));
            bottom = MathF.Min(InsetY(p, 3, left), InsetY(p, 3, right));
            left = MathF.Max(InsetX(p, 4, top), InsetX(p, 4, bottom));
            right = MathF.Min(InsetX(p, 1, top), InsetX(p, 2, bottom));
        }
        float tilt = Tilt(lesson);
        return new ArrowField(
            OnBoard(new Vector2(left + right, top + bottom) / 2f, tilt),
            new Vector2(right - left, bottom - top) * ArrowUnit,
            tilt
        );
    }

    static float Tilt(LessonId lesson) => (int)lesson % 2 == 0 ? -1.6f : 1.2f;

    static Vector2[] ArrowPoints(LessonId lesson)
    {
        var points = (Vector2[])ArrowDrawing.Clone();
        for (int i = 0; i < points.Length; i++)
            points[i] += ArrowNudges[(int)lesson][i];
        return points;
    }

    /// <summary>From the drawing (y down) to metres on the tilted board (y up).</summary>
    static Vector2 OnBoard(Vector2 drawn, float tilt) =>
        Vector2.Transform(
            new Vector2(drawn.X, -drawn.Y) * ArrowUnit,
            Matrix3x2.CreateRotation(tilt * DegToRad)
        );

    /// <summary>The edge's inward normal; the drawing runs clockwise with y down.</summary>
    static Vector2 Inward(Vector2[] p, int edge)
    {
        var along = Vector2.Normalize(p[(edge + 1) % p.Length] - p[edge]);
        return new Vector2(-along.Y, along.X);
    }

    /// <summary>The y at <paramref name="x"/> that lies the margin inside an edge.</summary>
    static float InsetY(Vector2[] p, int edge, float x)
    {
        var n = Inward(p, edge);
        return p[edge].Y + (ArrowMargin - n.X * (x - p[edge].X)) / n.Y;
    }

    /// <summary>The x at <paramref name="y"/> that lies the margin inside an edge.</summary>
    static float InsetX(Vector2[] p, int edge, float y)
    {
        var n = Inward(p, edge);
        return p[edge].X + (ArrowMargin - n.Y * (y - p[edge].Y)) / n.X;
    }
}
