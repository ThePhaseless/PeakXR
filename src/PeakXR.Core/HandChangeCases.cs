namespace PeakXR.Core;

/// <summary>What a hand change's equip did with the move onto the new hand's body (vr.393, #393).</summary>
public enum HandChangeCase
{
    /// <summary>No hand change: the case never came.</summary>
    NoPick,

    /// <summary>The place check refused the move onto a blocked place: the guarded case.</summary>
    Refused,

    /// <summary>The line check refused first, so the place check never ran.</summary>
    LineRefused,

    /// <summary>The place was blocked and nothing refused the move: the regression (a pick that skips the check).</summary>
    PutInWall,

    /// <summary>The place was open, so the move was right: a staging miss, not the case.</summary>
    PlaceOpen,
}

/// <summary>Reads a hand change's equip for vr.393. The place's own reading (<c>placeBlocked</c>, taken whether or not
/// the equip's place check ran) is what tells the regression from a staging miss: both show an unrefused move.</summary>
public static class HandChangeCases
{
    public static HandChangeCase Read(
        bool picked,
        bool placeRefused,
        bool mapRefused,
        bool placeBlocked
    ) =>
        !picked ? HandChangeCase.NoPick
        : placeRefused ? HandChangeCase.Refused
        : mapRefused ? HandChangeCase.LineRefused
        : placeBlocked ? HandChangeCase.PutInWall
        : HandChangeCase.PlaceOpen;

    /// <summary>The staging missed the case, so the give may be made again from another spot.</summary>
    public static bool Missed(HandChangeCase seen) =>
        seen is HandChangeCase.PlaceOpen or HandChangeCase.LineRefused;
}
