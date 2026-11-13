using System;

namespace PeakXR.Core;

/// <summary>
/// Picks the view's root, the mass centre (upright) or the torso (climbing, hanging, gliding, ragdolled), and
/// switches it in one frame instead of the old 0.3 s blend, which glided the view at every climb start and top-out.
/// Hysteresis keeps a one-tick ground drop or control hovering at 0.5 from flipping it. The switch's vertical jump
/// is held in <see cref="K"/> so the view does not move; it bleeds only while view motion masks it, and the rest
/// goes behind the next black frame (<see cref="Clear"/>).
/// </summary>
public sealed class RootLatch
{
    /// <summary>Ragdoll control under this moves the root to the torso at once.</summary>
    public const float SwitchControl = 0.5f;

    /// <summary>Ragdoll control the body must hold, upright, to return the root to the mass centre.</summary>
    public const float ReturnControl = 0.6f;

    /// <summary>Seconds the body must hold upright at <see cref="ReturnControl"/> before the root returns.</summary>
    public const float ReturnSeconds = 0.2f;

    /// <summary>Bleed rate (1/s) per unit of move input: the turn shift's old glide rule.</summary>
    public const float MoveBleed = 1.5f;

    /// <summary>Bleed rate (1/s) per m/s of the view's level speed, from any cause.</summary>
    public const float ViewBleed = 0.25f;

    private float held;

    /// <summary>The root is the torso; otherwise the mass centre.</summary>
    public bool OnTorso { get; private set; }

    /// <summary>The latched vertical jump (m) still added to the view goal.</summary>
    public float K { get; private set; }

    /// <summary>Steps the latch; true on the frame the root switches, when the caller latches the jump.</summary>
    public bool Update(float dt, bool upright, float control)
    {
        bool down = !upright || control < SwitchControl;
        if (!OnTorso)
        {
            OnTorso = down;
            held = 0f;
            return down;
        }
        held = upright && control >= ReturnControl ? held + dt : 0f;
        if (held < ReturnSeconds)
            return false;
        OnTorso = false;
        held = 0f;
        return true;
    }

    /// <summary>Adds a switch's vertical jump (m) to <see cref="K"/>.</summary>
    public void Latch(float verticalJump) => K += verticalJump;

    /// <summary>
    /// Bleeds <see cref="K"/> toward 0 at max(1.5·|move|, 0.25·|v|) per second, with move under 0.1 as idle
    /// (<see cref="RigMath.TurnSettleRate"/>). A still view bleeds nothing: a drift nobody caused is vection.
    /// </summary>
    public void Bleed(float dt, float moveInput, float viewLevelSpeed)
    {
        float rate = MathF.Max(
            RigMath.TurnSettleRate(MathF.Abs(moveInput), MoveBleed),
            ViewBleed * MathF.Abs(viewLevelSpeed)
        );
        K *= MathF.Exp(-rate * dt);
    }

    /// <summary>Drops what is left of <see cref="K"/> behind a black frame.</summary>
    public void Clear() => K = 0f;
}
