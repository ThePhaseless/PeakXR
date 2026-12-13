using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Holds the first-person view still against the standing body's idle sway. Since PEAK 3.0 the ragdoll sways about
/// 0.07 m/s and bobs about 4 cm while standing (2 mm on 2.6.b); the view rides the body, so a still player saw the
/// world move. While <see cref="ViewHoldGate"/> says the body is only idling (or holding a lean still), the level view
/// stays where it is unless the body wanders past <see cref="Deadband"/> (then it is carried along, never left behind)
/// and glides back onto the body very slowly; the moment the body really moves, the held offset decays onto it in a
/// fraction of a second. Level only: the height belongs to <c>ViewHeight</c> and the follow's vertical rate
/// (vr.40: a 3D offset took the crouch's drop, its 3D clamp shrank the level part from 0.050 to
/// 0.020 m and slid the level view). Local view only: nothing about the body changes.
/// The arms and a held item move the body point with no body travel (#290), so while holding the band widens by their
/// net move since the hold took over (<see cref="Band"/>); a <see cref="Reset(bool)"/> after a deliberate recenter
/// can hold from its first update, without <see cref="EngageSeconds"/>.
/// </summary>
public sealed class ViewHold
{
    /// <summary>Seconds the gate must stay open before the hold takes over, so a pause in a walk is not held.</summary>
    public const float EngageSeconds = 0.3f;

    /// <summary>How far (m, level) the body may sway from the held view before the view is carried along. Above the
    /// measured sway's 2.2 cm amplitude, both ways.</summary>
    public const float Deadband = 0.05f;

    /// <summary>Time constant (s) of the held view's glide back onto the body: slow enough to be unseen.</summary>
    public const float RecenterSeconds = 120f;

    /// <summary>Time constant (s) of the release onto the moving body.</summary>
    public const float ReleaseSeconds = 0.15f;

    /// <summary>A jump of the body this large (m) in one update is a warp: the view goes with it at once.</summary>
    public const float SnapDistance = 0.5f;

    private Vector3 output;

    // The view's offset from the body: while released it rides the body and shrinks.
    private Vector3 off;
    private bool have;
    private float stillFor;

    // The last update was a lean's (Lean), not the hold's.
    private bool leaning;

    // The reach when the hold took over: the band widens by the reach's move since.
    private Vector3 reachHeld;

    /// <summary>The hold is keeping the view off the body this update.</summary>
    public bool Holding => stillFor >= EngageSeconds;

    /// <summary>The view's offset from the body (m), for tracing.</summary>
    public float Offset { get; private set; }

    /// <summary>How far (m, level) the body may be off the held view before the view is carried: <see cref="Deadband"/>
    /// widened by the reach's net move since the hold took over, kept while the held offset still needs it.</summary>
    public float Band { get; private set; } = Deadband;

    /// <summary>
    /// A rigid shift (rig.camera): the body and the view move by the same level <paramref name="shift"/> this frame,
    /// so the held point moves with them. The hold neither holds nor releases for it, and the engage timer is kept.
    /// </summary>
    public void Shift(Vector3 shift)
    {
        if (have)
            output += shift;
    }

    /// <summary>
    /// Instead of <see cref="Update(Vector3, Vector3, bool, float)"/> while a lean is in motion (<see cref="ViewHoldGate.CarriesThrough"/>): the view
    /// rides the body with the held offset kept whole (a release slid the view by the whole offset in 0.15 s on top of
    /// the lean: vr.45, 3.3 cm; bleeding it added its change to the view: 3.8 cm against 2.5 cm carried).
    /// A held offset never reaches the debt (rig.camera measures the head less it), so nothing walks it back. The engage
    /// timer is kept, so a lean held still again is held at once. A lean that starts on a held view starts from where
    /// the hold kept it: carrying the last frame's offset handed the body's whole move of that one frame to the view
    /// (vr.45c, b62: 2.5 mm as the torso went back under a nod).
    /// </summary>
    /// <param name="body">As for <see cref="Update(Vector3, Vector3, bool, float)"/>.</param>
    /// <param name="reach">As for <see cref="Update(Vector3, Vector3, bool, float)"/>: a restart here (after a
    /// hold-at-once <see cref="Reset(bool)"/>) records it, or the next held update widens the band by all of it.</param>
    public Vector3 Lean(Vector3 body, Vector3 reach)
    {
        if (!have || (body - output).LengthSquared() > SnapDistance * SnapDistance)
            return Update(body, reach, false, 0f);
        if (!leaning && Holding)
        {
            off = output - body;
            off.Y = 0f;
            float len = off.Length();
            if (len > Band)
                off *= Band / len;
        }
        leaning = true;
        output = body + off;
        Offset = off.Length();
        return output;
    }

    /// <summary>Forget the held point: the next update starts on the body (recenter, new view, warp).</summary>
    public void Reset() => Reset(false);

    /// <summary>Forget the held point: the next update starts on the body.</summary>
    /// <param name="holdAtOnce">A deliberate recenter: hold from the next update on, without
    /// <see cref="EngageSeconds"/>, so its settle is not ridden through the fade-in.</param>
    public void Reset(bool holdAtOnce)
    {
        have = false;
        stillFor = holdAtOnce ? EngageSeconds : 0f;
        Offset = 0f;
        Band = Deadband;
    }

    /// <summary><see cref="Update(Vector3, Vector3, bool, float)"/> with no reach.</summary>
    public Vector3 Update(Vector3 body, bool still, float dt) =>
        Update(body, Vector3.Zero, still, dt);

    /// <param name="body">Where the view would be without the hold (the body's eye anchor).</param>
    /// <param name="reach">The level offset of <paramref name="body"/> from the trunk's mass centre (the parts but the
    /// arms, without the held item), in the play space's frame, so a turn moves it not.</param>
    /// <param name="still"><see cref="ViewHoldGate.Why"/> is null: nothing but idling moves the body.</param>
    /// <param name="dt">Seconds since the last update.</param>
    /// <returns>Where the view goes.</returns>
    public Vector3 Update(Vector3 body, Vector3 reach, bool still, float dt)
    {
        leaning = false;
        bool warp = have && (body - output).LengthSquared() > SnapDistance * SnapDistance;
        if (!have || warp)
        {
            output = body;
            off = Vector3.Zero;
            have = true;
            // A Reset set the engage timer; a warp starts it over.
            if (warp)
                stillFor = 0f;
            Offset = 0f;
            reachHeld = reach;
            Band = Deadband;
            return output;
        }
        stillFor = still ? stillFor + dt : 0f;
        if (Holding)
        {
            // The held view stays where it was in the world while the body sways under it; its height is the body's.
            off = output - body;
            off.Y = 0f;
            float len = off.Length();
            // Arms and the held item move the body point with no body travel (#290, #297): widen by their net move
            // since the hold took over, and keep an earned width while the held offset needs it, so nothing yanks.
            var moved = reach - reachHeld;
            moved.Y = 0f;
            Band = MathF.Max(Deadband + moved.Length(), MathF.Min(Band, len + Deadband));
            if (len > Band)
                off *= Band / len;
            off *= MathF.Exp(-dt / RecenterSeconds);
        }
        else
        {
            reachHeld = reach;
            Band = Deadband;
            off *= MathF.Exp(-dt / ReleaseSeconds);
        }
        output = body + off;
        Offset = off.Length();
        return output;
    }
}

/// <summary>What the body is doing this frame, for <see cref="ViewHoldGate"/>.</summary>
public struct ViewHoldInputs
{
    /// <summary><see cref="HoldGate.Free"/>: grounded (within <see cref="HoldGate.GroundGrace"/>), upright, no stick
    /// input, not carried, swimming, warping, sliding, bouncing, shoved or on a slope it cannot stand on.</summary>
    public bool BodyFree;

    /// <summary>How fast the lean moves the eyes (m/s, <see cref="LeanMotion"/>).</summary>
    public float LeanSpeed;

    /// <summary>The level speed (m/s) of the system the view rides (rig.camera's <c>ViewVelocity</c>: every part and
    /// the welded item, mass-weighted), so waving the arms does not release the hold. Level, because a crouch's drop
    /// is height.</summary>
    public float Speed;
    public bool Jumping;

    /// <summary>Room-scale is walking the body under the head.</summary>
    public bool RoomWalking;

    /// <summary>An outside force (a push, wind, a knockback, a friend's contact) acted within
    /// <see cref="ViewHoldGate.OutsideSeconds"/> (<see cref="HoldGate.OutsideActs"/>): a steady force keeps the view
    /// released all through it.</summary>
    public bool Outside;
}

/// <summary>When <see cref="ViewHold"/> may hold: the body is only idling or holding a lean still. Anything that
/// moves it (a walk, a jump, a fall, a climb, a knockback, a ride, a lean bending or straightening) releases the
/// view onto it.</summary>
public static class ViewHoldGate
{
    /// <summary>A held lean's eyes drift about 1 cm/s (run 43: 0.152-0.153 m over 0.27 s samples); bending or
    /// straightening moves them 0.3-0.6 m/s, and 5 degrees a second is already 0.05 m/s.</summary>
    public const float MaxLeanSpeed = 0.05f;

    /// <summary>Faster than idle sway (0.07 m/s), slower than any walk, push or ride.</summary>
    public const float MaxSpeed = 0.3f;

    /// <summary>Seconds after an outside force the body is still moving from it. Run 11, vr.304: a push slid the body
    /// 0.18 m and it crept 0.13 m back over its planted feet for 2.5 s at 0.03-0.09 m/s, slow enough to pass for sway,
    /// so the hold kept the view 0.05 m off it. Outside forces move body and view together.</summary>
    public const float OutsideSeconds = 3f;

    /// <summary><see cref="Why"/> for a lean bending or straightening.</summary>
    public const string LeanReason = "lean";

    /// <summary>
    /// A closed gate whose motion the view rides with its held offset kept whole (<see cref="ViewHold.Lean"/>) instead
    /// of releasing: releasing slid the view by the held offset on top of the lean (vr.45: 3.3 cm over the slow
    /// leans, 2.2 cm over the fast one). Every other reason really moves the body: release.
    /// </summary>
    public static bool CarriesThrough(string why) => why == LeanReason;

    /// <summary>The first closed gate, or null when the view may hold.</summary>
    public static string Why(in ViewHoldInputs i)
    {
        if (!i.BodyFree)
            return "body";
        if (i.Jumping)
            return "jump";
        if (i.RoomWalking)
            return "room walk";
        if (i.Outside)
            return "outside";
        if (!(i.LeanSpeed < MaxLeanSpeed))
            return LeanReason;
        if (!(i.Speed < MaxSpeed))
            return "moving";
        return null;
    }
}

/// <summary>How fast the lean moves the eyes, for <see cref="ViewHoldGate"/>. A held lean bends the body but moves
/// nothing, so only a lean in motion releases the view. The shift is computed on the 50 Hz animation tick and read
/// each rendered frame, so the per-frame velocity is smoothed as a vector: the ragdoll's tick jitter cancels out,
/// a real bend does not.</summary>
public sealed class LeanMotion
{
    /// <summary>Time constant (s) of the velocity smoothing: a fast lean closes the gate within its first centimetre.</summary>
    public const float SmoothSeconds = 0.05f;

    private Vector3 last;
    private Vector3 velocity;
    private bool have;

    /// <param name="eyeShift">How far the lean moves the eyes (m, world).</param>
    /// <returns>The smoothed speed (m/s).</returns>
    public float Update(Vector3 eyeShift, float dt)
    {
        if (!have)
        {
            last = eyeShift;
            have = true;
        }
        if (dt > 0f)
        {
            velocity +=
                ((eyeShift - last) / dt - velocity) * ExpSmooth.Factor(1f / SmoothSeconds, dt);
            last = eyeShift;
        }
        return velocity.Length();
    }
}
