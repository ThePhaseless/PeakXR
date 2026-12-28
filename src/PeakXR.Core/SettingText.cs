using System.Text;

namespace PeakXR.Core;

/// <summary>The game's table is all capitals; the settings window shows it in sentence case like its own texts.</summary>
public static class SettingText
{
    /// <summary>"FIELD OF VIEW" as "Field of view". A text with any small letter, or without letter case, comes back
    /// untouched: it is already written as meant ("Français", "1280x720"). <paramref name="keepCapitals"/> is for
    /// German, whose nouns need theirs, and Turkish, which has its own i.</summary>
    public static string Sentence(string text, bool keepCapitals)
    {
        if (keepCapitals || string.IsNullOrEmpty(text))
            return text;
        bool capitals = false;
        foreach (char c in text)
        {
            if (char.IsLower(c))
                return text;
            capitals |= char.IsUpper(c);
        }
        if (!capitals)
            return text;

        var sb = new StringBuilder(text.Length);
        bool first = true;
        for (int i = 0; i < text.Length; )
        {
            int end = i;
            while (end < text.Length && char.IsLetterOrDigit(text[end]))
                end++;
            if (end == i)
            {
                sb.Append(text[i++]);
                continue;
            }
            string word = text.Substring(i, end - i);
            sb.Append(Kept(word, end == text.Length) ?? Lower(word, first));
            first = false;
            i = end;
        }
        return sb.ToString();
    }

    /// <summary>How a name or an axis is written; null for any other word. Y is also a word in Spanish ("and"), so
    /// only a last one is the axis.</summary>
    static string Kept(string word, bool last) =>
        word switch
        {
            "SFX" or "FPS" or "HUD" or "KBM" or "X" => word,
            "Y" when last => word,
            "VSYNC" => "VSync",
            _ => null,
        };

    static string Lower(string word, bool first) =>
        first ? word[0] + word.Substring(1).ToLowerInvariant() : word.ToLowerInvariant();
}
