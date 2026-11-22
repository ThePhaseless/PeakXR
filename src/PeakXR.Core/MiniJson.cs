using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PeakXR.Core;

/// <summary>
/// A small JSON reader for glTF headers: Core builds without the game, so it cannot use the game's Newtonsoft.
/// Objects become ordinal <see cref="Dictionary{TKey,TValue}"/>s, arrays <see cref="List{T}"/>s, numbers doubles.
/// Bad input throws <see cref="FormatException"/> naming the offset.
/// </summary>
internal static class MiniJson
{
    const int MaxDepth = 64;

    public static object Parse(string json)
    {
        int i = 0;
        var value = Value(json, ref i, 0);
        Skip(json, ref i);
        if (i != json.Length)
            throw Error(i, "trailing characters");
        return value;
    }

    static FormatException Error(int at, string what) =>
        new(FormattableString.Invariant($"JSON: {what} at offset {at}"));

    static void Skip(string s, ref int i)
    {
        while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r'))
            i++;
    }

    static object Value(string s, ref int i, int depth)
    {
        Skip(s, ref i);
        if (i >= s.Length)
            throw Error(i, "value expected");
        char c = s[i];
        if (c == '{' || c == '[')
        {
            if (depth >= MaxDepth)
                throw Error(i, "nesting deeper than 64");
            return c == '{' ? Object(s, ref i, depth + 1) : Array(s, ref i, depth + 1);
        }
        if (c == '"')
            return String(s, ref i);
        if (Word(s, ref i, "true"))
            return true;
        if (Word(s, ref i, "false"))
            return false;
        if (Word(s, ref i, "null"))
            return null;
        return Number(s, ref i);
    }

    static bool Word(string s, ref int i, string word)
    {
        if (string.CompareOrdinal(s, i, word, 0, word.Length) != 0)
            return false;
        i += word.Length;
        return true;
    }

    static Dictionary<string, object> Object(string s, ref int i, int depth)
    {
        var o = new Dictionary<string, object>(StringComparer.Ordinal);
        i++;
        Skip(s, ref i);
        if (i < s.Length && s[i] == '}')
        {
            i++;
            return o;
        }
        while (true)
        {
            Skip(s, ref i);
            if (i >= s.Length || s[i] != '"')
                throw Error(i, "key expected");
            string key = String(s, ref i);
            Skip(s, ref i);
            if (i >= s.Length || s[i] != ':')
                throw Error(i, "':' expected");
            i++;
            o[key] = Value(s, ref i, depth);
            if (End(s, ref i, '}'))
                return o;
        }
    }

    static List<object> Array(string s, ref int i, int depth)
    {
        var a = new List<object>();
        i++;
        Skip(s, ref i);
        if (i < s.Length && s[i] == ']')
        {
            i++;
            return a;
        }
        while (true)
        {
            a.Add(Value(s, ref i, depth));
            if (End(s, ref i, ']'))
                return a;
        }
    }

    /// <summary>After a member: true at the closing bracket, false after a comma.</summary>
    static bool End(string s, ref int i, char close)
    {
        Skip(s, ref i);
        if (i < s.Length && s[i] == close)
        {
            i++;
            return true;
        }
        if (i < s.Length && s[i] == ',')
        {
            i++;
            return false;
        }
        throw Error(i, "',' or '" + close + "' expected");
    }

    static string String(string s, ref int i)
    {
        int start = i++;
        var sb = new StringBuilder();
        while (true)
        {
            if (i >= s.Length)
                throw Error(start, "unterminated string");
            char c = s[i++];
            if (c == '"')
                return sb.ToString();
            if (c != '\\')
            {
                sb.Append(c);
                continue;
            }
            if (i >= s.Length)
                throw Error(start, "unterminated string");
            char e = s[i++];
            switch (e)
            {
                case '"':
                case '\\':
                case '/':
                    sb.Append(e);
                    break;
                case 'b':
                    sb.Append('\b');
                    break;
                case 'f':
                    sb.Append('\f');
                    break;
                case 'n':
                    sb.Append('\n');
                    break;
                case 'r':
                    sb.Append('\r');
                    break;
                case 't':
                    sb.Append('\t');
                    break;
                case 'u':
                    if (
                        i + 4 > s.Length
                        || !ushort.TryParse(
                            s.AsSpan(i, 4),
                            NumberStyles.AllowHexSpecifier,
                            CultureInfo.InvariantCulture,
                            out ushort code
                        )
                    )
                        throw Error(i, "bad \\u escape");
                    sb.Append((char)code);
                    i += 4;
                    break;
                default:
                    throw Error(i - 1, "bad escape");
            }
        }
    }

    static double Number(string s, ref int i)
    {
        int start = i;
        if (i < s.Length && s[i] == '-')
            i++;
        while (i < s.Length && "0123456789.eE+-".Contains(s[i]))
            i++;
        if (
            i == start
            || !double.TryParse(
                s.AsSpan(start, i - start),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double d
            )
            || double.IsInfinity(d)
        )
            throw Error(start, "bad value");
        return d;
    }
}
