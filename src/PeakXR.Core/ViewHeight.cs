using System;

namespace PeakXR.Core;

/// <summary>
/// Keeps the first-person view's height over the ground under its feet while only idling or PeakXR's own motion moves
/// the body (a lean, a head turn, the stance walk and its settle). The view rode the hip's height, which the game's
/// stand force sets from the footing and the animation's head target: on level ground a bend, a turned head or a
/// stance walk's new footing moved it 0.03-0.1 m (run 14: the view rose and fell 0.061 m in vr.45's slow leans,
/// 0.088 m in vr.45b, 0.054 m in vr.273, while only the head moved). Held, the view follows the ground (a step up
/// still lifts it) and the tracked head gives every real duck or rise. A closed gate (a jump, a fall, a crouch, stick
/// walking, an outside force) releases it onto the body. It engages after <see cref="EngageSeconds"/> with the
/// height settled (a lean or head turn begun in that time waits for the hip to settle), and a body more than
/// <see cref="Deadband"/> off the held height carries it along for as long as it is, and for good only once that has
/// lasted <see cref="EngageSeconds"/>. A ground ray that jumps past <see cref="GroundJump"/> in
/// one update releases it too: it no longer reads what the feet stand on. Vertical only: <see cref="ViewHold"/> keeps the idle
/// sway out of the level view.
/// </summary>
public sealed class ViewHeight
{
    /// <summary>Seconds the gate must stay open (on ground), with the body's smoothed height within
    /// <see cref="SettleBand"/> of where it began, before the height holds: a body still rising from a crouch or
    /// settling from a landing is followed, not frozen part way.</summary>
    public const float EngageSeconds = 0.5f;

    /// <summary>Most the body's smoothed height may move from where the open window began before the window starts
    /// again (m): 0.025 m over <see cref="EngageSeconds"/> is about 0.05 m/s. In r7b vr.54 the hold engaged on a
    /// top-out's bounce (hip 4.50, 4.077, 4.129, about 4.115) and sat 0.035-0.049 m off.</summary>
    public const float SettleBand = 0.025f;

    /// <summary>Time constant (s) of the smoothed height the settle is judged on: a raw sample opened the window near a
    /// sway's peak, so idle jitter past 0.025 m peak-to-peak never let it engage. A 2 Hz sway keeps about half.</summary>
    public const float SettleSeconds = 0.12f;

    /// <summary>Most the held view may sit off the body's own height (m). Above the 0.131 m a stance push lifted the hip
    /// over the ground (run 20, vr.396 t346.46); a body further off for long stands on something the ground ray missed. A
    /// push over a bump passes it for an instant (0.16-0.17 m in vr.45, b62 and b63), and the height it carried the view
    /// to must not stay: it left the view 0.020-0.024 m too high until the next stick walk (#356).</summary>
    public const float Deadband = 0.15f;

    /// <summary>Most the ground under the feet may move in one update and still be the footing the body stands on (m).
    /// The largest real move is about 0.045 m (a 1 m/s stance push or a 0.05 m pivot piece on a 40 degree slope, at
    /// 20 fps), and a jump this size on top of a slope's lag (half the follow's 0.1 m clamp) stays under what the
    /// follow takes in one 144 Hz frame. Past it the ray crossed an edge or the ground went from under a still body:
    /// vr.307's ledge lean read 3.119, 2.173, 3.119 m and vr.315's removed test slab 1.620 to 0.701 m under a hip that
    /// stayed, and held, the view moved the whole deadband in one frame into the follow's clamp (#242). The limit is per
    /// update, not per second: a long hitch can pass it on a slope, and a dt-aware limit is a possible follow-up.</summary>
    public const float GroundJump = 0.06f;

    /// <summary>Time constant (s) of the release onto the body.</summary>
    public const float ReleaseSeconds = 0.15f;

    // The view's height over the ground while held (tracked the rest of the time), and its offset from the body.
    private float above;
    private float off;
    private float openFor;

    /// <summary>Seconds the body has been past the deadband while held.</summary>
    private float carriedFor;
    private float lastGround;

    // The body's smoothed height, and where it was when the open window began.
    private float smooth = float.NaN;
    private float settleFrom = float.NaN;
    private bool have;

    /// <summary>The height is held this update.</summary>
    public bool Holding { get; private set; }

    /// <summary>The ground ray's move this update when past <see cref="GroundJump"/> and it ended a hold (m), else 0:
    /// logged.</summary>
    public float Jump { get; private set; }

    /// <summary>The view's height less the body's (m), for tracing.</summary>
    public float Offset => off;

    /// <param name="body">The view's height without the hold (the body's eye anchor).</param>
    /// <param name="ground">Height of the ground under the feet (a lean leaves them planted, #107); NaN without ground.</param>
    /// <param name="open">Only idling or PeakXR's own motion moves the body.</param>
    /// <param name="dt">Seconds since the last update.</param>
    /// <returns>The view's height.</returns>
    public float Update(float body, float ground, bool open, float dt)
    {
        bool grounded = !float.IsNaN(ground);
        bool jumped = have && grounded && MathF.Abs(ground - lastGround) > GroundJump;
        // Holding is still last update's: only a jump that ends a hold is reported, or stick running would log it.
        Jump = Holding && jumped ? ground - lastGround : 0f;
        smooth = float.IsNaN(smooth)
            ? body
            : smooth + (body - smooth) * (1f - MathF.Exp(-dt / SettleSeconds));
        // Holding is still last update's: the band gates engagement only, so own motion never releases a hold (#107).
        if (
            !(open && grounded)
            || jumped
            || float.IsNaN(settleFrom)
            || (!Holding && MathF.Abs(smooth - settleFrom) > SettleBand)
        )
        {
            openFor = 0f;
            settleFrom = smooth;
        }
        else
            openFor += dt;
        Holding = have && openFor >= EngageSeconds;
        float wanted = ground + above - body;
        float past = Holding ? MathF.Abs(wanted) - Deadband : float.NegativeInfinity;
        if (past > 0f)
            carriedFor += dt;
        // Once it has lasted, a sway back over the edge does not start the time again, or the view rides every sway.
        else if (carriedFor < EngageSeconds || past < -SettleBand)
            carriedFor = 0f;
        if (Holding)
            off = Math.Clamp(wanted, -Deadband, Deadband);
        else
            off *= MathF.Exp(-dt / ReleaseSeconds);
        float output = body + off;
        have = grounded;
        if (grounded)
        {
            // A hop past the deadband keeps the held height, so the view comes back to it.
            if (past <= 0f || carriedFor >= EngageSeconds)
                above = output - ground;
            lastGround = ground;
        }
        return output;
    }

    /// <summary>Forget the held height: the next update starts on the body (a new view, a warp).</summary>
    public void Reset()
    {
        have = false;
        Holding = false;
        Jump = 0f;
        openFor = 0f;
        carriedFor = 0f;
        smooth = float.NaN;
        settleFrom = float.NaN;
        off = 0f;
    }
}
