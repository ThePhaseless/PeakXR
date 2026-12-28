using System;
using System.Collections.Generic;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Small icons cut from a few crooked shapes, for the settings' sections while the game has not loaded its own sprite:
/// most of those come with the airport and nothing at the title refers to them. Each has the name of the sprite it
/// stands in for and shows the same thing.
/// </summary>
/// <remarks>
/// The field is <see cref="Field"/> units square, y up. A piece is an outline, counter-clockwise, that is seen whole
/// from its centre, so a fan of triangles from there fills it (<see cref="CutShape"/>).
/// </remarks>
public static class IconShape
{
    public const float Field = 24f;

    /// <summary>Room for the longest outline.</summary>
    public const int MaxPoints = CutShape.MaxPoints;

    private const int Round = 5;

    // An outline: its points, x and y in turn.
    private readonly record struct Piece(float[] Points, bool Stroke);

    private static readonly Dictionary<string, Piece[]> Icons = new(StringComparer.Ordinal)
    {
        ["Reticle_Hand"] =
        [
            Cut(6.4f, 7.2f, 9f, 2.4f, 16f, 2.6f, 19f, 7f, 18.6f, 12.6f, 12.4f, 13.8f, 6.2f, 12.4f),
            Line(7.4f, 11.5f, 5.6f, 18.4f, 3f),
            Line(11f, 12f, 10.6f, 21.3f, 3.1f),
            Line(14.7f, 12f, 15.6f, 20.4f, 3f),
            Line(17.6f, 10f, 20.4f, 16.6f, 2.8f),
            Line(7.6f, 6.4f, 2.9f, 10.6f, 3.1f),
        ],
        ["Revive"] =
        [
            Cut(
                12f,
                2.6f,
                20.6f,
                10.8f,
                22.2f,
                14.8f,
                21.2f,
                18.6f,
                17.8f,
                20.8f,
                14.2f,
                19.8f,
                12.1f,
                16.8f,
                9.6f,
                20.2f,
                6f,
                20.6f,
                2.8f,
                18.4f,
                1.9f,
                14.6f,
                3.6f,
                10.6f
            ),
        ],
        ["PeakIcon"] =
        [
            Cut(1.4f, 3.4f, 22.7f, 2.8f, 18.8f, 10.8f, 14f, 21.4f, 10.2f, 13.2f, 7f, 14.6f),
        ],
        ["AudioIcon3"] =
        [
            Cut(1.8f, 8.7f, 5.9f, 8.3f, 11.7f, 3.4f, 12.2f, 20.8f, 6.1f, 15.6f, 2f, 15.8f),
            Line(15.6f, 8.6f, 16.6f, 12.1f, 2.3f),
            Line(16.6f, 12.1f, 15.4f, 15.6f, 2.3f),
            Line(19.2f, 5.4f, 21.2f, 12f, 2.3f),
            Line(21.2f, 12f, 19f, 18.8f, 2.3f),
        ],
        ["Shield"] =
        [
            Cut(
                12.2f,
                2f,
                18.4f,
                6.6f,
                20.7f,
                12.4f,
                20.4f,
                18.8f,
                12f,
                22f,
                3.6f,
                19.2f,
                3.4f,
                12.6f,
                5.8f,
                6.8f
            ),
        ],
        ["Reticle_Grasp"] =
        [
            Cut(6f, 3.2f, 17.6f, 2.8f, 21.2f, 8f, 20.8f, 13.4f, 12f, 15.6f, 4.2f, 13.6f, 3f, 8.4f),
            Line(5.6f, 13f, 5.7f, 16.4f, 4f),
            Line(10.2f, 14f, 10.1f, 18.8f, 4.1f),
            Line(14.7f, 14f, 15f, 18.4f, 4.1f),
            Line(19f, 12f, 19.3f, 15.2f, 3.8f),
        ],
        ["BiometricIcon"] =
        [
            Line(3f, 6f, 21.1f, 5.7f, 2.4f),
            Line(21.1f, 5.7f, 20.8f, 18.4f, 2.4f),
            Line(20.8f, 18.4f, 3.2f, 18.1f, 2.4f),
            Line(3.2f, 18.1f, 3f, 6f, 2.4f),
            Line(3f, 12.1f, 6f, 12f, 2.2f),
            Line(18f, 12f, 21f, 12.1f, 2.2f),
            Line(11.6f, 12f, 12.5f, 12.1f, 7f),
        ],
        ["custom"] =
        [
            Cut(2.2f, 2.4f, 7.9f, 3.6f, 3.7f, 8f),
            Cut(9.2f, 4.8f, 17.6f, 13.2f, 13.4f, 17.6f, 5f, 9.4f),
            Cut(19f, 14.6f, 21.8f, 17.6f, 17.6f, 21.9f, 14.8f, 19f),
        ],
        ["IC_Weight"] =
        [
            Cut(3.4f, 2.8f, 20.8f, 2.4f, 17.8f, 14.6f, 6.4f, 14.9f),
            Line(9.6f, 14.4f, 8.4f, 18.2f, 2.3f),
            Line(8.4f, 18.2f, 12f, 21.2f, 2.3f),
            Line(12f, 21.2f, 15.7f, 18.4f, 2.3f),
            Line(15.7f, 18.4f, 14.6f, 14.4f, 2.3f),
        ],
        ["QuestionMark"] =
        [
            Line(7f, 16.4f, 8.6f, 19.4f, 3.5f),
            Line(8.6f, 19.4f, 12.4f, 20.6f, 3.5f),
            Line(12.4f, 20.6f, 16.2f, 18.8f, 3.5f),
            Line(16.2f, 18.8f, 16f, 15f, 3.5f),
            Line(16f, 15f, 12.4f, 12.4f, 3.5f),
            Line(12.4f, 12.4f, 12f, 8.6f, 3.5f),
            Line(11.8f, 3.6f, 12.2f, 3.5f, 3.9f),
        ],
    };

    /// <summary>How many pieces the icon has; 0 for a name without one.</summary>
    public static int Pieces(string name) =>
        name != null && Icons.TryGetValue(name, out var pieces) ? pieces.Length : 0;

    /// <summary>Writes a piece's outline into <paramref name="into"/>, which holds <see cref="MaxPoints"/>, and returns
    /// how many points it has.</summary>
    public static int Outline(string name, int index, Vector2[] into, out Vector2 centre)
    {
        var piece = Icons[name][index];
        var p = piece.Points;
        if (piece.Stroke)
            return Capsule(new(p[0], p[1]), new(p[2], p[3]), p[4] / 2f, into, out centre);
        centre = Vector2.Zero;
        int count = p.Length / 2;
        for (int i = 0; i < count; i++)
        {
            into[i] = new Vector2(p[2 * i], p[2 * i + 1]);
            centre += into[i] / count;
        }
        return count;
    }

    /// <summary>A stroke with round ends.</summary>
    private static int Capsule(
        Vector2 from,
        Vector2 to,
        float radius,
        Vector2[] into,
        out Vector2 centre
    )
    {
        centre = (from + to) / 2f;
        float way = MathF.Atan2(to.Y - from.Y, to.X - from.X);
        int count = 0;
        for (int end = 0; end < 2; end++)
        for (int step = 0; step <= Round; step++)
        {
            float angle = way + MathF.PI * (end - 0.5f + (float)step / Round);
            into[count++] =
                (end == 0 ? to : from) + radius * new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        }
        return count;
    }

    private static Piece Cut(params float[] points) => new(points, false);

    private static Piece Line(float x, float y, float toX, float toY, float width) =>
        new([x, y, toX, toY, width], true);
}
