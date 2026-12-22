using System;

namespace PeakXR.Core;

/// <summary>
/// Picks the view's root, the mass centre (upright or tumbling) or the torso (climbing, hanging or gliding under
/// control), and switches it in one frame: a blend would glide the view at every climb start and top-out.
/// A tumble is always on the mass centre, which flies a smooth arc while the torso circles it; one that starts on a
/// wall leaves the torso at once. Between <see cref="TumbleControl"/> and <see cref="ReturnControl"/> the root stays, so
/// a one-tick ground drop or hovering control never flips it. The switch's vertical jump
/// is held in <see cref="K"/> so the view does not move; it bleeds only while view motion masks it, and the rest
/// goes behind the next black frame (<see cref="Clear"/>).
/// </summary>
public sealed class RootLatch
{
    /// <summary>Ragdoll control under this is a tumble: the game ends a climb here (CharacterClimbing.cs:152).</summary>
    public const float TumbleControl = 0.25f;

    /// <summary>Ragdoll control the body needs to take the torso off its feet, and to hold, upright, to return the root
    /// to the mass centre.</summary>
    public const float ReturnControl = 0.6f;

    /// <summary>Seconds the body must hold upright at <see cref="ReturnControl"/> before the root returns.</summary>
    public const float ReturnSeconds = 0.2f;

    /// <summary>Bleed rate (1/s) per unit of move input.</summary>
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
        if (!OnTorso)
        {
            OnTorso = !upright && control >= ReturnControl;
            held = 0f;
            return OnTorso;
        }
        held = upright && control >= ReturnControl ? held + dt : 0f;
        if (control >= TumbleControl && held < ReturnSeconds)
            return false;
        OnTorso = false;
        held = 0f;
        return true;
    }

    /// <summary>Adds a switch's vertical jump (m) to <see cref="K"/>.</summary>
    public void Latch(float verticalJump) => K += verticalJump;

    /// <summary>
    /// Bleeds <see cref="K"/> toward 0 at max(1.5·|move|, 0.25·|v|) per second, with move under 0.1 as idle
    /// (<see cref="RigMath.MaskedBleedRate"/>). A still view bleeds nothing: a drift nobody caused is vection.
    /// </summary>
    public void Bleed(float dt, float moveInput, float viewLevelSpeed)
    {
        float rate = MathF.Max(
            RigMath.MaskedBleedRate(MathF.Abs(moveInput), MoveBleed),
            ViewBleed * MathF.Abs(viewLevelSpeed)
        );
        K *= MathF.Exp(-rate * dt);
    }

    /// <summary>Drops what is left of <see cref="K"/> behind a black frame.</summary>
    public void Clear() => K = 0f;
}
