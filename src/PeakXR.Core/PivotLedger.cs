using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The pivot ledger L, applied less drawn (design 2.3 item 2). It reads what the root actually drew, so the view
/// stays still whether Unity shows a <c>MovePosition</c> at once, interpolated over a step or a frame late: the drawn
/// part along L becomes a rigid shift of the view's anchors, and the debt stays continuous through every snap.
/// Level vectors are world (x, z) metres.
/// </summary>
public sealed class PivotLedger
{
    /// <summary>Seconds after the last piece that whatever the body has not shown is dropped.</summary>
    public const float DropAfter = 0.1f;

    // Rounding left after a whole piece is drawn: cleared without counting a drop.
    const float Epsilon = 1e-5f;

    float _lastPieceAt;

    /// <summary>Applied, not yet drawn.</summary>
    public Vector2 Outstanding { get; private set; }

    /// <summary>How many times an undrawn remainder was dropped.</summary>
    public int Drops { get; private set; }

    /// <summary>Books a piece the pivot applied at <paramref name="now"/>.</summary>
    public void Book(Vector2 piece, float now)
    {
        Outstanding += piece;
        _lastPieceAt = now;
    }

    /// <summary>
    /// Moves the part of the root's drawn level travel that lies along L, at most |L|, out of L. Travel across or
    /// against L is left to the own-travel absorb. <see cref="DropAfter"/> after the last piece, what is still
    /// undrawn is dropped and returned in <paramref name="dropped"/> (metres).
    /// </summary>
    /// <returns>The rigid shift for the eye anchor, the view hold and the room anchor.</returns>
    public Vector2 Draw(Vector2 drawnRootTravel, float now, out float dropped)
    {
        dropped = 0f;
        var rigid = Vector2.Zero;
        float length = Outstanding.Length();
        if (length > 0f)
        {
            var along = Outstanding / length;
            rigid = along * Math.Clamp(Vector2.Dot(drawnRootTravel, along), 0f, length);
            Outstanding -= rigid;
        }

        if (now - _lastPieceAt >= DropAfter && Outstanding != Vector2.Zero)
        {
            float left = Outstanding.Length();
            if (left > Epsilon)
            {
                dropped = left;
                Drops++;
            }
            Outstanding = Vector2.Zero;
        }
        return rigid;
    }

    /// <summary>Draws the whole of L at once, for a root switch: the caller reads <see cref="Outstanding"/> first
    /// and takes it as drawn.</summary>
    public void Settle() => Outstanding = Vector2.Zero;

    /// <summary>Clears L at a placement, which puts the view on the body anyway; not a drop.</summary>
    public void Reset() => Outstanding = Vector2.Zero;
}
