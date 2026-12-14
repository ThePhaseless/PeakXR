using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// How far the arms and a held item have moved the view root (the ragdoll's mass centre) since the view was placed. The
/// view leaves it out: on a standing body the trunk and its eyes stay where they are under a reach, which moves the root by
/// up to 0.07 m, so a view that rode it stood off the eyes, and the stance owed or hid the difference (#318, #368). Read
/// from the pose, never added up, so nothing drifts.
/// A body its feet do not hold (a walk, a slide, a push) is the other way round: the game answers each pull on an arm on
/// the trunk (Bodypart.cs:193-205), so the mass centre keeps its course and the trunk swings back. The view then rides
/// the mass centre: the reach it counts with only drifts after the arms, too slowly for a swing (a trunk-borne view would
/// rock 0.02-0.05 m with two arms swung together), but enough that arms raised standing and lowered walking add up to
/// nothing.
/// </summary>
public sealed class ArmsShift
{
    /// <summary>Time constant (s) over which a kept reach comes back to the arms' own once the feet hold the body: the
    /// eye model's own glide, so a stop bends nobody at once.</summary>
    public const float SettleSeconds = 1f;

    /// <summary>Time constant (s) of that drift: a 1 Hz swing comes through at a tenth.</summary>
    public const float DriftSeconds = 1.5f;

    // All in the body's frame.
    Vector2 _placed;
    Vector2 _used;
    Vector2 _now;
    float _heading;

    /// <summary>A step was taken since the last <see cref="Drop"/>.</summary>
    public bool Have { get; private set; }

    /// <summary>The shift now (level world m).</summary>
    public Vector2 Off { get; private set; }

    /// <summary>The reach the stance counts with (level world m): the arms' own, or the kept one.</summary>
    public Vector2 Used { get; private set; }

    /// <summary>How much of this step's change moved no mass centre (level world m): a turn, which swings the trunk round
    /// the whole mass centre, and a kept reach coming back. The caller shifts the view's anchors by it, so neither moves
    /// the view.</summary>
    public Vector2 Rigid { get; private set; }

    /// <summary>The view is being placed, or rides a root the arms do not move: the next step starts from the arms as they
    /// are then.</summary>
    public void Drop()
    {
        Have = false;
        Off = Used = Rigid = Vector2.Zero;
    }

    /// <param name="reach">The root off the trunk's mass centre (level world m).</param>
    /// <param name="heading">The hips' heading the reach was read at (degrees): arms that turn with the body are no
    /// shift.</param>
    /// <param name="stands">The feet hold the body, and the pose stands on its heading.</param>
    /// <param name="dt">Seconds since the last step.</param>
    /// <param name="welded">What an item taken or let go this step moved the root by (level world m): its mass joins or
    /// leaves with no travel, whatever the feet do.</param>
    public Vector2 Step(
        Vector2 reach,
        float heading,
        bool stands = true,
        float dt = 0f,
        Vector2 welded = default
    )
    {
        var now = YawMath.Rotate(reach, -heading);
        if (!Have)
        {
            Have = true;
            _placed = _used = now;
            Rigid = Vector2.Zero;
        }
        else
        {
            Rigid = YawMath.Rotate(Off, heading - _heading) - Off;
            if (stands)
            {
                var kept = _used - _now;
                var left = kept * MathF.Exp(-dt / SettleSeconds);
                Rigid += YawMath.Rotate(left - kept, heading);
                _used = now + left;
            }
            else
            {
                _used += YawMath.Rotate(welded, -heading);
                _used += (now - _used) * (1f - MathF.Exp(-dt / DriftSeconds));
            }
        }
        _now = now;
        _heading = heading;
        Used = YawMath.Rotate(_used, heading);
        Off = YawMath.Rotate(_used - _placed, heading);
        return Off;
    }
}
