using PeakXR.Core;
using PeakXR.UI.Status;
using PeakXR.UI.World;

namespace PeakXR.UI.Spatial;

/// <summary>
/// Low stamina (<c>CharacterData.currentStamina</c>) or a new affliction (<c>CharacterAfflictions.currentStatuses</c>,
/// A/CharacterAfflictions.cs:58) pulses the status bar and ticks the controller that carries it, so a climber with
/// eyes on the wall still notices. Read-only: nothing in the game changes.
/// </summary>
internal sealed class StatusAlerts
{
    // Weight comes and goes with every pickup and drop.
    private readonly StatusAlert alert = new()
    {
        Ignore = (int)CharacterAfflictions.STATUSTYPE.Weight,
    };

    private static bool raise;

    /// <summary>A stamina refusal (<c>Affordance.DenyStamina</c>): pulse the bar on the next tick, as a low-stamina
    /// alert would, so the wrist comes up. Visual only: the refusal already buzzed its hand once.</summary>
    public static void Raise() => raise = true;

    public void Release()
    {
        // A refusal while alerts are off must not pulse the bar when they come back on.
        raise = false;
        alert.Reset();
        HudSplit.WristPulse = 0f;
    }

    public void Tick(Character c, float dt)
    {
        if (c == null)
            return;
        if (raise)
        {
            raise = false;
            alert.Kick();
        }
        bool fire = alert.Update(c.data.currentStamina, c.refs.afflictions.currentStatuses, dt);
        HudSplit.WristPulse = alert.Pulse;
        if (fire && alert.Felt)
            StatusHaptics.Play(HapticVocabulary.Tick);
    }
}
