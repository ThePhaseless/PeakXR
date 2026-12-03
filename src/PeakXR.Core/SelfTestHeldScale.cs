using System.Globalization;

namespace PeakXR.Core;

/// <summary>
/// The <c>-peakxr-selftest-held-scale</c> value: the drawn size of held items (<c>Interaction.HeldItemScale</c>) a
/// self-test run uses instead of the default every run pins (#254: vr.504 at x1). A bad value refuses the run, so it
/// never passes at the default as if at the asked size. <see cref="Min"/> and <see cref="Max"/> are the setting's range.
/// </summary>
public static class SelfTestHeldScale
{
    public const float Min = 0.4f;
    public const float Max = 1f;

    /// <summary>Parses <paramref name="spec"/> (invariant culture); false with <paramref name="error"/> when it is not
    /// a number in [<see cref="Min"/>, <see cref="Max"/>].</summary>
    public static bool TryParse(string spec, out float scale, out string error)
    {
        error = null;
        if (
            float.TryParse(
                spec,
                NumberStyles.Float & ~NumberStyles.AllowThousands,
                CultureInfo.InvariantCulture,
                out scale
            )
            && scale >= Min
            && scale <= Max
        )
            return true;
        error =
            $"'{spec}' is not a held-item scale from {Min.ToString(CultureInfo.InvariantCulture)} to {Max.ToString(CultureInfo.InvariantCulture)}";
        return false;
    }
}
