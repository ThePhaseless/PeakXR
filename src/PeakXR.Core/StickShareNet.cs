using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>The stick share over one stick walk (#196): RoomAnchorMath.StickShareAlong each frame, held to travel past
/// the furthest point the walk has reached toward the debt along its heading. Per frame, travel against the debt was
/// clamped at 0, so a body bouncing on a wall had every toward step absorbed and the view drifted by them; toward
/// travel the share did not take is never banked, so an approach into the wall leaves the bounce no room.</summary>
public sealed class StickShareNet
{
    /// <summary>Debt along the heading (m) under which the deficit is left alone: a closed debt sits at 0 give or take
    /// float and tracking noise, whose sign flips would count the walk itself as travel away.</summary>
    public const float DebtBand = 0.01f;

    private float _behind;

    /// <summary>This frame's share of <paramref name="travel"/> (see RoomAnchorMath.StickShareAlong), less what only
    /// re-covers ground the walk already covered toward <paramref name="debt"/>.</summary>
    /// <returns>The level travel (m) the room anchor takes.</returns>
    public Vector2 Take(Vector2 debt, Vector2 travel, Vector2 heading)
    {
        var share = RoomAnchorMath.StickShareAlong(debt, travel, heading);
        float h = heading.Length();
        if (!(h > 1e-6f))
            return share;
        var u = heading / h;
        float d = Vector2.Dot(debt, u);
        if (!(MathF.Abs(d) >= DebtBand))
            return share;
        // Toward the debt by its side, not the heading's: the heading follows a slow bounce onto its away leg.
        float ahead = (d > 0f ? 1f : -1f) * Vector2.Dot(travel, u) - _behind;
        // Capped at the debt it guards: walking on with the head behind would otherwise bank metres against a later debt.
        _behind = MathF.Min(MathF.Max(0f, -ahead), MathF.Abs(d));
        float s = share.Length();
        if (s <= ahead)
            return share;
        return ahead > 0f ? share * (ahead / s) : Vector2.Zero;
    }

    /// <summary>How far the debt fell (m) from <paramref name="debtFrom"/> to <paramref name="debtTo"/> along the
    /// direction of <paramref name="share"/> (summed share vector), negative when it grew; 0 with no share. The share
    /// closes only the debt's component along the walk, so a debt across the walk loses less length than the share
    /// takes (vr.309d): this is the part the share can close.</summary>
    public static float ClosedAlong(Vector2 debtFrom, Vector2 debtTo, Vector2 share)
    {
        float s = share.Length();
        return s > 1e-6f ? Vector2.Dot(debtFrom - debtTo, share / s) : 0f;
    }

    /// <summary>A new walk: nothing behind.</summary>
    public void Reset() => _behind = 0f;
}

/// <summary>The debt the stick share closed, frame by frame along each frame's own share direction (vr.309d, #196):
/// the share's heading follows the body's travel and turns as it slides along a wall, so one direction over the window
/// reads less than the share closed. A frame with no share reads its debt change along the last share's direction, so
/// a bounce's regrowth counts against the share.</summary>
public sealed class ShareClosedTally
{
    private Vector2 _dir;

    /// <summary>The debt closed so far (m), negative when it grew along the share.</summary>
    public float Closed { get; private set; }

    /// <summary>One frame: the debt went from <paramref name="debtFrom"/> to <paramref name="debtTo"/> while the share
    /// took <paramref name="shareStep"/>.</summary>
    public void Add(Vector2 debtFrom, Vector2 debtTo, Vector2 shareStep)
    {
        float s = shareStep.Length();
        if (s > 1e-6f)
            _dir = shareStep / s;
        Closed += Vector2.Dot(debtFrom - debtTo, _dir);
    }

    /// <summary>A new window: nothing closed, no direction.</summary>
    public void Reset()
    {
        _dir = Vector2.Zero;
        Closed = 0f;
    }
}
