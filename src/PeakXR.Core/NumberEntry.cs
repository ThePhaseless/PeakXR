namespace PeakXR.Core;

/// <summary>
/// The number being typed on the pad beside a number box. It starts as the shown number and the first key replaces it.
/// Each key says whether it counted, so a key that cannot is refused out loud instead of being dropped.
/// </summary>
public sealed class NumberEntry
{
    const int MaxDigits = 6;

    readonly NumberScale scale;
    bool typed;

    public NumberEntry(NumberScale scale, float shown)
    {
        this.scale = scale;
        Text = scale.Number(shown);
    }

    /// <summary>What is typed so far, without the scale's suffix; empty after everything was deleted.</summary>
    public string Text { get; private set; }

    string Typed => typed ? Text : "";

    /// <summary>False for a seventh digit and for a decimal the row does not show.</summary>
    public bool Digit(int digit)
    {
        string text = Typed;
        int point = text.IndexOf('.');
        int digits = text.Length - (point >= 0 ? 1 : 0) - (Negative(text) ? 1 : 0);
        if (digits >= MaxDigits || (point >= 0 && text.Length - point > scale.Decimals))
            return false;
        if (text is "0" or "-0")
            text = text.Substring(0, text.Length - 1);
        return Set(text + (char)('0' + digit));
    }

    /// <summary>False for a second point and where the row shows no decimals.</summary>
    public bool Point()
    {
        string text = Typed;
        if (scale.Decimals == 0 || text.Contains('.'))
            return false;
        return Set(text + (text is "" or "-" ? "0." : "."));
    }

    /// <summary>Puts a minus in front or takes it away; false when the range has nothing under 0.</summary>
    public bool Sign()
    {
        if (scale.Min >= 0f)
            return false;
        string text = Typed;
        return Set(Negative(text) ? text.Substring(1) : "-" + text);
    }

    /// <summary>Takes the last key back; as the first key it clears the shown number. False when nothing is left.</summary>
    public bool Delete()
    {
        if (Text.Length == 0)
            return false;
        return Set(typed ? Text.Substring(0, Text.Length - 1) : "");
    }

    /// <summary>The setting's value for what is typed; false outside the range or when it is no number yet.</summary>
    public bool TryValue(out float value) => scale.TryParse(Text, out value);

    static bool Negative(string text) => text.StartsWith('-');

    bool Set(string text)
    {
        Text = text;
        typed = true;
        return true;
    }
}
