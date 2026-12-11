namespace PeakXR.Core;

/// <summary>
/// When a full-screen pass draws nothing anyone can see (#6). The game's Scary pass (<c>M_VFX_Scary</c>, the
/// Scoutmaster chase) runs in every eye as a colour copy and a full-screen blit; Scoutmaster sets its
/// <c>_Strength</c> to 0 at start and when it goes (Scoutmaster.cs:151-166) and eases it toward the chase's
/// strength (:246), so it is 0 for the whole game except during and shortly after a chase.
/// </summary>
public static class IdlePass
{
    /// <summary>Strength under which the pass is idle: a thousandth of the effect, a quarter of one 8-bit step even
    /// if the effect swung a pixel over the whole range. The ease toward 0 (:246) never reaches it exactly.</summary>
    public const float ScaryThreshold = 0.001f;

    public static bool ScaryIdle(float strength) => strength < ScaryThreshold;
}
