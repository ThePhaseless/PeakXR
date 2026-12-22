using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Reads the geometry of a Wavefront OBJ, the format of SteamVR's controller models (#467): positions, normals and faces,
/// everything else is skipped. The files are up to a megabyte of text, so it is read in one pass without a string per
/// line: that garbage would stall the game's collector. Bad input throws <see cref="FormatException"/> naming the line.
/// </summary>
internal static class ObjMesh
{
    public static GlbPrimitive Read(string text)
    {
        var v = new List<Vector3>();
        var vn = new List<Vector3>();
        var positions = new List<Vector3>();
        var normals = new List<Vector3>();
        var indices = new List<int>();
        var merged = new Dictionary<(int, int), int>();
        int line = 0;
        for (int at = 0; at < text.Length; )
        {
            var row = text.AsSpan(at);
            int end = row.IndexOfAny('\r', '\n');
            if (end >= 0)
                row = row.Slice(0, end);
            at += row.Length + 1;
            if (at < text.Length && text[at - 1] == '\r' && text[at] == '\n')
                at++;
            line++;

            var key = Token(ref row);
            if (key.SequenceEqual("v"))
                v.Add(Vector(ref row, line));
            else if (key.SequenceEqual("vn"))
                vn.Add(Vector(ref row, line));
            else if (key.SequenceEqual("f"))
                Face(row, line);
        }
        if (indices.Count == 0)
            throw new FormatException("OBJ: no faces");
        return new GlbPrimitive
        {
            Positions = positions.ToArray(),
            Normals = normals.ToArray(),
            Indices = indices.ToArray(),
        };

        void Face(ReadOnlySpan<char> row, int line)
        {
            int first = -1,
                last = -1,
                corners = 0;
            for (var c = Token(ref row); c.Length > 0; c = Token(ref row))
            {
                int corner = Corner(c, line);
                corners++;
                if (corners == 1)
                    first = corner;
                else if (corners > 2)
                {
                    indices.Add(first);
                    indices.Add(last);
                    indices.Add(corner);
                }
                last = corner;
            }
            if (corners < 3)
                throw Error("a face with fewer than 3 corners", line);
        }

        // "v/t/n" or "v//n"
        int Corner(ReadOnlySpan<char> c, int line)
        {
            int slash = c.IndexOf('/');
            int second = slash < 0 ? -1 : c.Slice(slash + 1).IndexOf('/');
            if (second < 0)
                throw Error("a corner without a normal", line);
            var at = (
                Index(c.Slice(0, slash), v.Count, line),
                Index(c.Slice(slash + second + 2), vn.Count, line)
            );
            if (!merged.TryGetValue(at, out int corner))
            {
                corner = positions.Count;
                merged.Add(at, corner);
                positions.Add(v[at.Item1]);
                normals.Add(vn[at.Item2]);
            }
            return corner;
        }
    }

    /// <summary>The next word of <paramref name="row"/>, which moves past it; empty at the end.</summary>
    static ReadOnlySpan<char> Token(ref ReadOnlySpan<char> row)
    {
        row = row.TrimStart();
        int end = row.IndexOfAny(' ', '\t');
        var token = end < 0 ? row : row.Slice(0, end);
        row = row.Slice(token.Length);
        return token;
    }

    static Vector3 Vector(ref ReadOnlySpan<char> row, int line)
    {
        float x = Number(Token(ref row), line);
        float y = Number(Token(ref row), line);
        return new Vector3(x, y, Number(Token(ref row), line));
    }

    static float Number(ReadOnlySpan<char> s, int line) =>
        float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float f)
        && float.IsFinite(f)
            ? f
            : throw Error("a bad number", line);

    /// <summary>A 1-based index as a 0-based one.</summary>
    static int Index(ReadOnlySpan<char> s, int count, int line) =>
        int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out int i)
        && i >= 1
        && i <= count
            ? i - 1
            : throw Error("a bad index", line);

    static FormatException Error(string what, int line) =>
        new(FormattableString.Invariant($"OBJ: {what} on line {line}"));
}
