using System;
using System.Globalization;
using System.Text;

namespace PeakXR.Core;

/// <summary>
/// Finding a setting by typed words, in any of the game's languages: case and accents do not count, because the
/// keyboard in the headset has no accented letters.
/// </summary>
public static class SettingSearch
{
    /// <summary>A text as <see cref="Matches"/> compares it: small letters without accents. Korean syllables fall apart
    /// into their letters, so a half-typed one already finds its word.</summary>
    public static string Key(string text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        var sb = new StringBuilder(text.Length);
        foreach (char c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;
            char lower = char.ToLowerInvariant(c);
            // Letters Unicode does not take apart.
            _ = lower switch
            {
                'ł' => sb.Append('l'),
                'ı' => sb.Append('i'),
                'ß' => sb.Append("ss"),
                _ => sb.Append(lower),
            };
        }
        return sb.ToString();
    }

    /// <summary>Whether every typed word occurs in <paramref name="key"/>, a text that went through
    /// <see cref="Key"/>. An empty query matches everything.</summary>
    public static bool Matches(string query, string key)
    {
        foreach (
            string word in Key(query).Split((char[])null, StringSplitOptions.RemoveEmptyEntries)
        )
        {
            if (key.IndexOf(word, StringComparison.Ordinal) < 0)
                return false;
        }
        return true;
    }
}
