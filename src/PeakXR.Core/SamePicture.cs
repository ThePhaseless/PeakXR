using System;

namespace PeakXR.Core;

/// <summary>
/// The verdict for a render switch that must leave the picture as it was (#6: vr.472, vr.473 and the frame-waste
/// switches). The switch's read is compared with an off read before it, and an off read after it says how much the
/// frozen view moved meanwhile (<see cref="EyeImageMatch.ReadSwap"/>, fields of boxed luma). b52's vr.472 compared
/// against a floor of 7 of 255, so a 3.5 change passed: here the off reads must agree within
/// <see cref="StillLimit"/> or nothing is judged, the whole eye may move by <see cref="Limit"/> and no tile past its
/// own noise (<see cref="EyeImageMatch.SwapTileFloor"/>, which catches a change the whole eye dilutes).
/// </summary>
public static class SamePicture
{
    /// <summary>Whole-eye RMS (of 255) the switch may move the picture by: b51 and b52 read 0.13-0.21 for the shared
    /// shadow map and the depth-only prepass.</summary>
    public const float Limit = 0.5f;

    /// <summary>RMS (of 255) two off reads of the frozen view may differ by for a read to be judged. The beach's
    /// frozen view still moves by 0.14-0.51 between reads (b57 a1c); a view moving more than <see cref="Limit"/> can
    /// only make the switch's read fail, never pass, so this gate only spares a read that cannot be judged.</summary>
    public const float StillLimit = 1f;

    /// <summary>How a verdict starts when the view moved: nothing was judged.</summary>
    public const string NotStill = "the frozen view moved";

    public static bool Still(float rms) => rms <= StillLimit;

    /// <summary>A <see cref="Judge"/> verdict that judged nothing because the view moved (b57 d1: a screen-edge
    /// vignette changed by 3.5 between two off reads), so the read is worth taking again.</summary>
    public static bool Unjudged(string verdict) =>
        verdict != null && verdict.StartsWith(NotStill, StringComparison.Ordinal);

    /// <summary>Null when the picture held; else why not, starting with <see cref="NotStill"/> when it could not be
    /// judged.</summary>
    public static string Judge(in EyeSwapReading reading)
    {
        if (!Still(reading.StillRms))
            return FormattableString.Invariant(
                $"{NotStill} by {reading.StillRms:0.00} between the off reads around the switch's"
            );
        if (reading.Rms > Limit)
            return FormattableString.Invariant($"RMS {reading.Rms:0.00} over {Limit:0.0}");
        if (reading.TilesPastNoise > 0)
            return FormattableString.Invariant(
                $"{reading.TilesPastNoise} tile(s) changed past their noise, worst {reading.WorstTile:0.00}"
            );
        return null;
    }
}
