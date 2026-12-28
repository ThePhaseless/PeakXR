using System;
using System.Globalization;

namespace PeakXR.Core;

/// <summary>
/// How one number setting is shown and stepped: its range, the factor and suffix of the shown number (a game volume
/// of 0.5 reads "50%") and the decimals it shows. The maths runs in decimal on the shown number, so ten steps of 0.1
/// end on 1.0 and a step never lands beside the number the player reads.
/// </summary>
public readonly record struct NumberScale(
    float Min,
    float Max,
    float Factor,
    int Decimals,
    string Suffix
)
{
    // A setting without a real range has float.MaxValue here, which decimal cannot hold.
    const float Limit = 1e12f;

    static readonly int[] RoundFactors = [2, 5, 10];

    /// <summary>A setting of this mod: the decimals <see cref="SettingsRows.Format"/> shows.</summary>
    public static NumberScale Plain(float min, float max, bool integral)
    {
        float span = MathF.Abs(max - min);
        return new(
            min,
            max,
            1f,
            integral || span >= 100f ? 0
                : span >= 10f ? 1
                : 2,
            ""
        );
    }

    /// <summary>A setting of the game, which shows whole numbers: a percentage for a <paramref name="factor"/> of 50
    /// or 100. A plain range under 10 gets two decimals, or its bar would have next to no steps.</summary>
    public static NumberScale Game(float min, float max, float factor)
    {
        bool percent = factor > 1f;
        return new(min, max, factor, !percent && max - min < 10f ? 2 : 0, percent ? "%" : "");
    }

    /// <summary>The finest step the text tells apart, in shown units.</summary>
    public decimal Small => new(1, 0, 0, false, (byte)Decimals);

    /// <summary>1, 2 or 5 times a power of ten, the nearest by ratio to a tenth of the range, at least twice
    /// <see cref="Small"/>; in shown units.</summary>
    public decimal Big
    {
        get
        {
            decimal tenth = (Shown(Max) - Shown(Min)) / 10m;
            decimal best = 2m * Small;
            for (decimal unit = Small; ; unit *= 10m)
            {
                foreach (int factor in RoundFactors)
                {
                    decimal next = factor * unit;
                    // Nearer by ratio: the tenth lies over the geometric mean of the two.
                    if (tenth * tenth <= best * next)
                        return best;
                    best = next;
                }
            }
        }
    }

    /// <summary>Both ends, for the number pad: "15 to 90".</summary>
    public string Range => Number(Min) + " to " + Text(Max);

    public string Text(float value) => Number(value) + Suffix;

    /// <summary><see cref="Text"/> without its suffix. A whole number leaves a single decimal out: "30", "22.5".</summary>
    public string Number(float value) =>
        Shown(value).ToString(Decimals == 1 ? "0.#" : "F" + Decimals, CultureInfo.InvariantCulture);

    public bool AtMin(float value) => Shown(value) <= Shown(Min);

    public bool AtMax(float value) => Shown(value) >= Shown(Max);

    /// <summary>The next multiple of the step in that direction: 37 and 10 give 50, 15 and 10 give 30 (a tie rounds
    /// away from zero). At the end of the range it gives the value back.</summary>
    public float Step(float value, bool up, bool big)
    {
        if (up ? AtMax(value) : AtMin(value))
            return value;
        decimal step = big ? Big : Small;
        decimal target = (Shown(value) + (up ? step : -step)) / step;
        return Value(Math.Round(target, MidpointRounding.AwayFromZero) * step);
    }

    /// <summary>The value the text shows, inside the range.</summary>
    public float Snap(float value) => Value(Shown(value));

    /// <summary>Reads a shown or typed number. False for anything else and for a number outside the range.</summary>
    public bool TryParse(string text, out float value)
    {
        value = 0f;
        if (Suffix.Length > 0 && text.EndsWith(Suffix, StringComparison.Ordinal))
            text = text.Substring(0, text.Length - Suffix.Length);
        const NumberStyles style = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
        if (
            !decimal.TryParse(text, style, CultureInfo.InvariantCulture, out decimal shown)
            || shown < Shown(Min)
            || shown > Shown(Max)
        )
            return false;
        value = Value(Round(shown));
        return true;
    }

    decimal Shown(float value)
    {
        if (float.IsNaN(value))
            value = Min;
        return Round((decimal)Math.Clamp(value, -Limit, Limit) * (decimal)Factor);
    }

    decimal Round(decimal shown)
    {
        decimal rounded = Math.Round(shown, Decimals, MidpointRounding.AwayFromZero);
        // Decimal keeps the sign of a zero, which would read "-0.00".
        return rounded == 0m ? 0m : rounded;
    }

    float Value(decimal shown) => Math.Clamp((float)(shown / (decimal)Factor), Min, Max);
}
