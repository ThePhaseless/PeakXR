using System.Text;

namespace PeakXR.Core;

/// <summary>The game's texts in the case of our own: its settings table is all capitals, its prompts are all small
/// letters.</summary>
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

    /// <summary>"can't light" as "Can't light": the game's words as a title beside our own. Only the first letter or
    /// digit counts, so a name in capitals and a script without letter case come back untouched.</summary>
    /// <param name="turkish">Turkish writes the capital of i as İ.</param>
    public static string Capital(string text, bool turkish)
    {
        if (string.IsNullOrEmpty(text))
            return text;
        int at = 0;
        while (at < text.Length && !char.IsLetterOrDigit(text[at]))
            at++;
        if (at == text.Length || !char.IsLower(text[at]))
            return text;
        char first = text[at] switch
        {
            'i' when turkish => 'İ',
            // The invariant culture leaves the dotless one alone.
            'ı' => 'I',
            var c => char.ToUpperInvariant(c),
        };
        return text.Substring(0, at) + first + text.Substring(at + 1);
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
