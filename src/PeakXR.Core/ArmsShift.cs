using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// How far the arms and a held item have moved the view root (the ragdoll's mass centre) since the view was placed. The
/// view leaves it out, or it would ride the arms, and the stance would owe or hide the difference (#318, #368).
/// A reach moves the trunk, the mass centre, or both: the game answers each pull on an arm on the trunk
/// (Bodypart.cs:193-205), so in a walk, and under the body hold, the mass centre keeps its place and the trunk gives way;
/// over gripping feet the trunk comes back, and the mass centre follows the hand within a second. So a standing body is
/// measured: the shift takes what the mass centre travelled of the reach, with it or after it, and the view stands still
/// under either. What the trunk gave way by is the view's
/// <see cref="Gap"/> off its eyes. A walk pays the gap back, too slowly for a swing to come through; a stop keeps what is
/// left for the next walk, and the stance is never asked for it.
/// </summary>
public sealed class ArmsShift
{
    /// <summary>Time constant (s) a walk pays the gap with: two arms swung together (0.066 m peak to peak in vr.397) come
    /// through as 0.004 m.</summary>
    public const float PaySeconds = 2.5f;

    /// <summary>A gap (m) past this is paid at <see cref="PayFastSeconds"/>: more than a swing makes: a held item's reach,
    /// or arms raised standing and lowered walking, over and over in short walks.</summary>
    public const float PayFastFrom = 0.04f;

    /// <summary>Time constant (s) for what is past <see cref="PayFastFrom"/>.</summary>
    public const float PayFastSeconds = 0.5f;

    /// <summary>The widest gap (m) over a standing body, a step's length: a trunk that gave way further, pull after pull, is
    /// off for real, and the stance owes the rest.</summary>
    public const float StandMost = 0.15f;

    /// <summary>How much (m) of the mass centre's own travel away from the reach has to come back before more of it counts
    /// for the reach, so an idle body's small sway does not eat the gap sway by sway. A wider one closes what is past it.</summary>
    public const float Sway = 0.02f;

    // All in the body's frame.
    Vector2 _placed;
    Vector2 _now;
    Vector2 _gap;
    Vector2 _spare;
    float _heading;

    /// <summary>A step was taken since the last <see cref="Drop"/>.</summary>
    public bool Have { get; private set; }

    /// <summary>The shift now (level world m).</summary>
    public Vector2 Off { get; private set; }

    /// <summary>The reach the stance counts with (level world m): the arms' own less <see cref="Gap"/>, so the gap is no
    /// debt.</summary>
    public Vector2 Used { get; private set; }

    /// <summary>How far the view stands off the trunk's eyes for the arms' sake (level world m).</summary>
    public Vector2 Gap { get; private set; }

    /// <summary>How much of this step's change no mass centre travelled (level world m): the body turning about it swings the
    /// trunk round, and a gap past <see cref="StandMost"/> goes to the stance. The caller shifts the view's anchors by it, so
    /// neither moves the view.</summary>
    public Vector2 Rigid { get; private set; }

    /// <summary>The view is being placed, or rides a root the arms do not move: the next step starts from the arms as they
    /// are then.</summary>
    public void Drop()
    {
        Have = false;
        _gap = _spare = Off = Used = Gap = Rigid = Vector2.Zero;
    }

    /// <summary>How far <paramref name="reach"/> is from the last step's (level world m).</summary>
    public Vector2 Moved(Vector2 reach, float heading) =>
        Have ? reach - YawMath.Rotate(_now, heading) : Vector2.Zero;

    /// <param name="reach">The root off the trunk's mass centre (level world m).</param>
    /// <param name="heading">The hips' heading the reach was read at (degrees): arms that turn with the body are no
    /// shift.</param>
    /// <param name="stood">How far the mass centre of a standing body travelled since the last step, the pivot's pieces left
    /// out (level world m); null while the body walks, is in the air, or its pose trails its heading.</param>
    /// <param name="dt">Seconds of the game's time the body walked on the ground since the last step: 0 pays
    /// nothing.</param>
    /// <param name="jumped">What of the reach's change came with no pull on the trunk (level world m): an item's mass joining
    /// or leaving, or the arms put on their animation. A step with one is read as a jump on a standing body too: the
    /// game's snap moves the trunk with the arms, and its travel shared with the reach took part of each equip for a
    /// trunk that gave way, the view walking 0.11 m off the body over vr.504's equips (#392).</param>
    public Vector2 Step(
        Vector2 reach,
        float heading,
        Vector2? stood = null,
        float dt = 0f,
        Vector2 jumped = default
    )
    {
        var now = YawMath.Rotate(reach, -heading);
        if (!Have)
        {
            Have = true;
            _placed = now;
            Rigid = Vector2.Zero;
        }
        else
        {
            Rigid = YawMath.Rotate(Off, heading - _heading) - Off;
            var moved = now - _now;
            if (stood is { } travel && jumped == Vector2.Zero)
            {
                travel = YawMath.Rotate(travel, -heading);
                var along = Share(travel, moved);
                var gap = _gap + moved - along;
                // Late travel closes the gap, less what the body drifted the other way before.
                _spare += travel - along;
                var late = Share(_spare, gap);
                gap -= late;
                _spare = BodyPivot.ClampMagnitude(_spare - late, Sway);
                _gap = BodyPivot.ClampMagnitude(gap, StandMost);
                Rigid += YawMath.Rotate(gap - _gap, heading);
            }
            else
            {
                _spare = Vector2.Zero;
                _gap = Paid(_gap + moved - YawMath.Rotate(jumped, -heading), dt);
            }
        }
        _now = now;
        _heading = heading;
        Gap = YawMath.Rotate(_gap, heading);
        Used = YawMath.Rotate(now - _gap, heading);
        Off = YawMath.Rotate(now - _gap - _placed, heading);
        return Off;
    }

    /// <summary>The part of the arms' <paramref name="moved"/> that the mass centre's <paramref name="travel"/> is: none to
    /// all of it, so the body's own drift is no reach.</summary>
    internal static Vector2 Share(Vector2 travel, Vector2 moved)
    {
        float square = moved.LengthSquared();
        return square > 0f
            ? moved * Math.Clamp(Vector2.Dot(travel, moved) / square, 0f, 1f)
            : Vector2.Zero;
    }

    static Vector2 Paid(Vector2 gap, float dt)
    {
        float len = gap.Length();
        if (len > PayFastFrom)
            gap *= (PayFastFrom + (len - PayFastFrom) * MathF.Exp(-dt / PayFastSeconds)) / len;
        return gap * MathF.Exp(-dt / PaySeconds);
    }
}
