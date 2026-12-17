using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Holds the body's horizontal mass centre still while the avatar leans or the body's heading turns, against the contact creep
/// those make and nothing else. Bending moves the slippery ragdoll's parts against the planted feet, and the contacts
/// push the whole body sideways or toward the bend (run 30: 0.02-0.03 m over a second even with
/// <see cref="BodyLean.LegShift"/>; about 1.3 m/s^2 on a back bend), which the view rides. A body turn (the
/// heading coming round to a rested head, a snap or smooth turn, a catch-up) spins the ragdoll and does the same with
/// nothing bent (<see cref="SwingSpeed"/>). A clamped spring-damper acceleration with an integral term (applied to every
/// part, so it moves only the mass centre, never the pose) pulls it back to where the lean or turn started.
/// Parity with flat players comes first: outside forces (wind, a push, a slide, moving ground) move body and view as in
/// vanilla, so the caller's <see cref="HoldGate"/> turns it off for those and for slopes, water, carrying, climbing and
/// input; it suspends itself for <see cref="Cooldown"/> after any acceleration it did not cause, for a jolt the gate
/// has not seen yet; and each lean gets at most <see cref="Budget"/> of correction
/// and <see cref="MaxAfterLean"/> seconds after it. A body turn's episode (until <see cref="MaxAfterLean"/> after its last
/// swing) spends no budget and gets the higher <see cref="SwingMaxAccel"/> and <see cref="SwingKickAccel"/>, and the kick
/// test leaves out the hold's own push and the steady drive its integral holds. A landed pivot piece (and a welded item's
/// rigid-turn shift) jolts the body too: <see cref="Shift"/> gives it the same <see cref="BendSettleSeconds"/> as a
/// fast bend, so the pivot's own step never reads as a kick. The game's own pose snap (<see cref="Snapped"/>) is a
/// teleport too.
/// An arm on a wall, a tree or a counter is the player's own as well (#378): its target stays on the controller, so it goes
/// on pushing the slippery body off, 0.14-0.27 m with the hold away. What the still world pushes the arms with holds the
/// body like a lean does, right after the player's own walk too, is no kick, and costs no budget.
/// </summary>
public sealed class BodyHold
{
    /// <summary>Spring (1/s^2) and damper (1/s), about critically damped: a 1.3 m/s^2 creep holds within 0.01 m.</summary>
    public float Stiffness = 150f;
    public float Damping = 24f;

    /// <summary>Integral gain (1/s^3): vr.300 read <c>hold-off</c> 0.010-0.027 m under a 2 m/s^2
    /// drive, the spring-damper's offset drive / <see cref="Stiffness"/>; this holds a steady creep on the anchor. With
    /// the gains above it settles in about a second (damping ratio about 0.57).</summary>
    public float Integral = 600f;

    Vector2 _integral;

    /// <summary>Largest corrective acceleration (m/s^2): the measured creep with some margin, so a slip past the
    /// gate cannot do much. It does not let wind through: anything under it would be cancelled (#139), which is why
    /// <see cref="HoldInputs.Outside"/> closes the gate. A body turn's episode uses <see cref="SwingMaxAccel"/>.</summary>
    public float MaxAccel = 2f;

    /// <summary>The cap (m/s^2) for a body turn's episode (<see cref="MaxAfterLean"/> after the last swing), above the
    /// turn creep's measured 2 m/s^2 drive: vr.308 slid 0.15-0.22 m/s for 2 s under the
    /// 2 m/s^2 cap.</summary>
    public float SwingMaxAccel = 5f;

    /// <summary>Mass-centre acceleration (m/s^2), less the hold's push and the drive its integral holds, that the lean's
    /// creep never reaches: anything above it is an outside force, and the hold stays off for <see cref="Cooldown"/>.
    /// A steady drive past it that the integral holds, and its stopping, are no kick (vr.300's
    /// 2.8 m/s^2 when a turn's episode ran out).</summary>
    public float ExternalAccel = 2.5f;

    /// <summary>Seconds the hold stays off after an outside force or a closed <see cref="HoldGate"/>.</summary>
    public float Cooldown = 1f;

    /// <summary>Corrective velocity (m/s, the integral of the push) one lean may spend: about the measured creep
    /// (1.3 m/s^2) over six seconds; a body turn's episode spends none, and a lean over a held
    /// twist has its own. A head held off the eyes is one long lean: the hold then fades out and the body settles on the
    /// creep's own rest point, a few centimetres off, instead of being held (or rocked) for good.</summary>
    public float Budget = 8f;

    /// <summary>The last part of <see cref="Budget"/> (m/s) over which the push fades out.</summary>
    public float FadeBudget = 5f;

    /// <summary>Speed (m/s) above which the body is still coasting (a stance walk ending): it is braked and the
    /// anchor moves with it, so the hold keeps the spot it stops on (run 32 pulled it 0.08 m back). Creep is slower.</summary>
    public float CoastSpeed = 0.15f;

    /// <summary>Drift (m) beyond which the hold gives up (<see cref="GaveUp"/>) instead of pulling the body back; not
    /// while the push fades.</summary>
    public float MaxOffset = 0.1f;

    /// <summary>Seconds the hold lasts at least after the lean ends: the body creeps while standing back up.</summary>
    public float ReleaseSeconds = 1f;

    /// <summary>After <see cref="ReleaseSeconds"/>, the hold ends once its push has stayed under
    /// <see cref="QuietAccel"/> (m/s^2) for <see cref="QuietSeconds"/>: the feet a lean planted can keep pushing
    /// after it (run 32 slid 0.026 m once let go). Never later than <see cref="MaxAfterLean"/>.</summary>
    public float QuietAccel = 0.3f;

    public float QuietSeconds = 0.5f;

    public float MaxAfterLean = 3f;

    public Vector2 Anchor { get; private set; }
    public bool Holding { get; private set; }

    /// <summary>The body went past <see cref="MaxOffset"/> during this lean or turn while the push was not fading:
    /// something real moved it, so its travel is not PeakXR's own (<see cref="OwnMotion"/>). It holds through later
    /// turns of the same episode, and is cleared when the lean or turn ends, or a lean starts over a held twist.</summary>
    public bool GaveUp { get; private set; }

    /// <summary>The centre's distance from <see cref="Anchor"/> (m) as this update began, 0 when not holding, for the trace.</summary>
    public float AnchorOffset { get; private set; }

    const float Never = float.MaxValue;

    /// <summary>The share of its speed the game's drag takes off every part in a physics step (CharacterMovement.cs:331).
    /// </summary>
    const float GameDrag = 0.15f;

    float _quiet;

    /// <summary>Why the hold is off this tick ("gate", "kick", "cooldown", "no lean", "offset" after a
    /// <see cref="GaveUp"/>, "budget"); null while it holds.
    /// Traced by avatar.local.</summary>
    public string Why { get; private set; }

    float _sinceLean = Never;
    float _sinceBlocked = Never;
    float _sinceBend = Never;
    float _sinceArms = Never;
    float _sinceArmSwing = Never;

    /// <summary>The gate last closed for the player's own walk alone.</summary>
    bool _walked;

    /// <summary>Bend rate (deg/s) below which the bend counts as steady, and the seconds after a faster bend or a
    /// nonzero <see cref="Shift"/> (a landed piece, a welded item's rigid-turn shift) during which a jolt is not taken
    /// for an outside force.</summary>
    public float BendRateQuiet = 20f;

    public float BendSettleSeconds = 0.3f;

    /// <summary>The body's heading turns faster than this (deg/s; <see cref="BodyTurn.Rate"/> is 120, idle sway a few):
    /// the ragdoll spins to it, and the body slides with no bend to arm the hold (vr.302, #123: 0.073-0.189 m when the
    /// heading kept to the look). The step's eye turns with the heading (<see cref="BodyLean.StepEye"/>), so no lag of
    /// it behind the turn arms the hold.</summary>
    public float SwingSpeed = 30f;

    /// <summary>The game's head height moving faster than this (m/s) is a crouch or a stand-up under way. Its pose throws
    /// the body level, 0.05 m over 0.3 s, with nothing bent: the crouch's target sits under the eyes where no bend
    /// reaches, so before it was held the view rode that slip, 0.007-0.018 m a frame (vr.40, #380). Standing sway moves
    /// its sampled target within 1.089-1.096 m.</summary>
    public float CrouchSpeed = 0.3f;

    /// <summary>How long (s) the head height's speed is averaged over before <see cref="CrouchSpeed"/> reads it. A crouch
    /// moves it 0.24 m over 0.4-0.5 s and so passes in 3-4 steps; a jolt's dip and return does not: vr.318's one-frame
    /// reach dipped it 0.015 m, 0.75 m/s for a step, and armed the hold through the reach the step looks for.</summary>
    public float CrouchSeconds = 0.1f;

    /// <summary>Mass-centre jolt (m/s^2) a body turn's own contacts never reach: 5.1 at most standing (vr.302's glances
    /// when the heading kept to the look), against 15.6-16.7 for a knockback (vr.304). Past it the hold lets go, turn or
    /// not. It lasts the turn's episode: the creep's own jolts after the swing reach 2.6-3.6 raw (vr.311),
    /// past <see cref="ExternalAccel"/>; read like it, less the drive the integral holds.</summary>
    public float SwingKickAccel = 8f;

    /// <summary>Hand speed (m/s, real) that counts as a swing of the arms: both at 3 m/s over a held lean jolted the body
    /// by 3 to 6.3 m/s^2 (vr.319), which read as a kick and let it go for <see cref="Cooldown"/> (#299).</summary>
    public float ArmSwingSpeed = 1f;

    float _jolt;

    /// <summary>The largest mass-centre acceleration (m/s^2) since the last read, less the hold's push and the drive the
    /// integral holds (the kick test's measure), for the trace.</summary>
    public float TakeJolt()
    {
        float jolt = _jolt;
        _jolt = 0f;
        return jolt;
    }

    float _sinceSwing = Never;

    /// <summary>Seconds the bend was a held twist's alone since the head last leaned on its own.</summary>
    float _twistAlone;
    bool _crouched;
    float _sinceCrouch = Never;
    float _lastRawCrouch;

    /// <summary>A crouch or a stand-up is under way (<see cref="CrouchSpeed"/>), for the trace and the tests.</summary>
    public bool Crouching => _crouched;
    float _crouchRate;
    float _spent;

    /// <summary>Corrective velocity (m/s) this lean or turn has spent of <see cref="Budget"/>, for the trace.</summary>
    public float Spent => _spent;
    Vector2 _lastVelocity;
    Vector2 _lastPush;
    Vector2 _lastIntegralPush;
    bool _haveVelocity;
    float _steppedAt = float.NaN;

    /// <summary>Whether this physics step (<paramref name="fixedTime"/>) may step the spring: false for a second call
    /// in the same step, which <c>CharacterItems.Equip</c>'s manual <c>CharacterRagdoll.FixedUpdate</c> makes
    /// (CharacterItems.cs:606, :619), so its push lands once a tick.</summary>
    public bool TryStep(float fixedTime)
    {
        if (fixedTime == _steppedAt)
            return false;
        _steppedAt = fixedTime;
        return true;
    }

    /// <summary>A physics step on which the caller applied no push (a stale pose, no rig, no mass): the next update
    /// neither subtracts a push that never acted nor reads the gap as a jolt, nor an old crouch as one under way.</summary>
    public void Skip()
    {
        _haveVelocity = false;
        _crouchRate = 0f;
        _lastRawCrouch = 0f;
        _crouched = false;
        _lastPush = Vector2.Zero;
        _lastIntegralPush = Vector2.Zero;
    }

    /// <summary>A pivot piece moved the body by <paramref name="piece"/> (level, m) on this step, before the centre the next <see cref="Update"/> reads: the anchor moves
    /// with it, so the hold pulls none of it back. A nonzero shift (a landed piece, or a rigid turn with
    /// a welded item) also restarts the <see cref="BendSettleSeconds"/> window, holding or not: the step's own jolt is
    /// no outside kick, which would start the <see cref="Cooldown"/> and keep the hold from arming.</summary>
    public void Shift(Vector2 piece)
    {
        if (piece != Vector2.Zero)
            _sinceBend = 0f;
        if (Holding)
            Anchor += piece;
    }

    /// <summary>Hold updates after <see cref="Snapped"/> that take the centre where it is: the snap's transforms may reach
    /// the centre the hold reads one physics step late. It counts hold updates, not physics steps, and <see cref="Skip"/>
    /// leaves it open: a stale step reads no centre, so the jump first shows on the next update.</summary>
    public int SnapSteps = 2;

    int _snapSteps;

    /// <summary>The game put the pose on its animation (<c>CharacterRagdoll.SnapToAnimation</c>; an equip runs it four
    /// times over three steps, CharacterItems.cs:599-623): the parts teleport with their velocity zeroed
    /// (Bodypart.cs:155-169). Over the next <see cref="SnapSteps"/> updates the hold takes the body where it is, and the
    /// <see cref="BendSettleSeconds"/> window restarts, so neither the jump nor the velocity reset reads as an offset or
    /// a kick (vr.319: the lagging arms moved the centre 0.12 m, #299).</summary>
    public void Snapped()
    {
        _snapSteps = SnapSteps;
        _sinceBend = 0f;
    }

    /// <param name="centre">Horizontal mass centre (x, z).</param>
    /// <param name="velocity">Its horizontal velocity.</param>
    /// <param name="leaning">The avatar is bent by the lean this tick.</param>
    /// <param name="free"><see cref="HoldGate.Free"/>: nothing but the lean is moving the body.</param>
    /// <returns>Acceleration (x, z) to add to every part.</returns>
    /// <param name="bendRate">How fast the lean's bend is changing (deg/s): its contact jolt is not an outside force.</param>
    /// <param name="lookRate">How fast the body's heading is turning (deg/s): past <see cref="SwingSpeed"/> it counts as a
    /// lean, and its jolt as the lean's own.</param>
    /// <param name="arms">What the still world pushed the body with through its arms since the last update (m/s^2 of the whole
    /// mass).</param>
    /// <param name="handSpeed">The faster tracked hand's speed (m/s, real): past <see cref="ArmSwingSpeed"/> the jolt its
    /// swing gives the body through the feet is the player's own.</param>
    /// <param name="walking">The player's own walk alone closes the gate: an arm on the wall it ended at needs no
    /// <see cref="Cooldown"/>, and a coasting body takes the anchor along.</param>
    /// <param name="twistOnly">The bend is only a held chest twist's (<see cref="BodyLean.TwistBack"/>), which lasts as
    /// long as the stand does: a lean that starts on top of it is a lean of its own.</param>
    /// <param name="crouchRate">How fast the game moves the head's standing height (m/s, CharacterData.targetHeadHeight):
    /// past <see cref="CrouchSpeed"/> (averaged over <see cref="CrouchSeconds"/>, and not while the bend moves fast) a crouch or a
    /// stand-up is under way, the player's own move, held as a lean is, its jolts under <see cref="SwingKickAccel"/> its
    /// own. NaN is no reading (steps the caller did not see): the average starts again.</param>
    public Vector2 Update(
        Vector2 centre,
        Vector2 velocity,
        bool leaning,
        bool free,
        float dt,
        float bendRate = 0f,
        float lookRate = 0f,
        bool twistOnly = false,
        Vector2 arms = default,
        bool walking = false,
        float handSpeed = 0f,
        float crouchRate = 0f
    )
    {
        AnchorOffset = Holding ? Vector2.Distance(centre, Anchor) : 0f;
        if (!float.IsFinite(centre.X) || !float.IsFinite(centre.Y))
        {
            Holding = false;
            _haveVelocity = false;
            _lastPush = Vector2.Zero;
            _lastIntegralPush = Vector2.Zero;
            _integral = Vector2.Zero;
            _snapSteps = 0;
            return Vector2.Zero;
        }
        if (!float.IsFinite(velocity.X) || !float.IsFinite(velocity.Y))
            velocity = Vector2.Zero;
        // The snap's jump is no travel: the hold keeps its integral (the creep's steady drive) and holds from here.
        if (_snapSteps > 0)
        {
            _snapSteps--;
            if (Holding)
                Anchor = centre;
        }
        // An acceleration the creep (and the capped push) cannot make is someone else's: let it act.
        // A bend changing fast (run 36's 0.15 s lean: 110 deg/s) jolts the body through the feet; that, and the
        // contacts ringing for BendSettleSeconds after, is the lean's own.
        if (!(MathF.Abs(bendRate) < BendRateQuiet))
            _sinceBend = 0f;
        else if (_sinceBend < Never)
            _sinceBend += dt;
        // A gap (no reading) starts the average again: an old crouch is no crouch now.
        _crouchRate = float.IsFinite(crouchRate)
            ? _crouchRate + (crouchRate - _crouchRate) * MathF.Min(1f, dt / CrouchSeconds)
            : 0f;
        // The lean bends the animated spine and lowers the head height with it (1.114 m upright, 0.956 m at 40-45
        // degrees): 0.3 m/s of it takes a bend changing at about 42 deg/s, past BendRateQuiet, so a head height moving
        // while the bend moves fast is the lean's own. A held bend (a twist, a small lean) is still a crouch's start.
        bool crouching = _sinceBend >= BendSettleSeconds && MathF.Abs(_crouchRate) > CrouchSpeed;
        // The crouch's jolt is its own, as a turn's is: 3.2-3.9 m/s^2 in vr.40, over ExternalAccel, from the second step
        // its raw rate shows one way (before the average does) to BendSettleSeconds after. A jolt's one-step dip (vr.318's
        // reach, 0.75 m/s and back) opens no window, and a knockback (15.6-16.7, vr.304) still reads as one.
        float headRate = float.IsFinite(crouchRate) ? crouchRate : 0f;
        bool rawCrouch =
            MathF.Abs(headRate) > CrouchSpeed
            && MathF.Abs(_lastRawCrouch) > CrouchSpeed
            && MathF.Sign(headRate) == MathF.Sign(_lastRawCrouch);
        _lastRawCrouch = headRate;
        if (crouching || rawCrouch)
            _sinceCrouch = 0f;
        else if (_sinceCrouch < Never)
            _sinceCrouch += dt;
        // A crouch starting is a move of its own: a held lean or twist before it may have spent the budget.
        bool freshCrouch = crouching && !_crouched;
        _crouched = crouching;
        bool swinging = MathF.Abs(lookRate) > SwingSpeed;
        bool freshSwing = swinging && _sinceSwing >= BendSettleSeconds;
        if (swinging)
            _sinceSwing = 0f;
        else if (_sinceSwing < Never)
            _sinceSwing += dt;
        // A lean comes back on top of a twist's bend as late as one that ended would have let the hold go.
        bool freshLean = leaning && !twistOnly && _twistAlone >= ReleaseSeconds;
        if (leaning)
            _twistAlone = twistOnly ? _twistAlone + dt : 0f;
        // The push goes to every part, so it is the mass centre's own: only the rest can be a kick. The integral's
        // push equals the steady drive it holds, so that drive and its stopping are the creep's own
        // (vr.300: a 2.8 m/s^2 drive read as a kick when the turn's limit ran out).
        // It is kept past a release, where the drive then acts alone, and dropped once the drive reads as stopped.
        float jolt = 0f;
        if (_haveVelocity && dt > 0f)
        {
            var outside = (velocity - _lastVelocity) / dt - _lastPush;
            // At most what shows: feet that take the wall's push leave none, and the rest would read as a jolt back.
            outside -= ArmsShift.Share(outside, arms);
            // Nor is the game's drag on a coasting body a kick.
            outside -= ArmsShift.Share(outside, -GameDrag / dt * _lastVelocity);
            float raw = outside.Length();
            float held = (outside + _lastIntegralPush).Length();
            jolt = MathF.Min(raw, held);
            if (raw <= held)
                _lastIntegralPush = Vector2.Zero;
        }
        _jolt = MathF.Max(_jolt, jolt);
        bool turning = _sinceSwing < MaxAfterLean;
        // An arm that bounces off the wall leaves the bump's speed to the game's drag, 9 times it in m/s^2, and the contacts
        // may tell less than the push: a real knockback is past the turn's limit too.
        float pressed = arms.Length();
        if (pressed > QuietAccel)
            _sinceArms = 0f;
        else if (_sinceArms < Never)
            _sinceArms += dt;
        if (handSpeed > ArmSwingSpeed)
            _sinceArmSwing = 0f;
        else if (_sinceArmSwing < Never)
            _sinceArmSwing += dt;
        bool ownArms = MathF.Min(_sinceArms, _sinceArmSwing) < BendSettleSeconds;
        bool ownCrouch = _sinceCrouch < BendSettleSeconds;
        bool kicked =
            _sinceBend >= BendSettleSeconds
            && jolt > (turning || ownArms || ownCrouch ? SwingKickAccel : ExternalAccel);
        _lastVelocity = velocity;
        _haveVelocity = true;
        if (!free || kicked)
        {
            _sinceBlocked = 0f;
            _walked = walking && !kicked;
        }
        else if (_sinceBlocked < Never)
            _sinceBlocked += dt;

        if (_sinceBlocked < Cooldown && !(free && _walked && _sinceArms < BendSettleSeconds))
            _sinceLean = Never;
        else if (leaning || crouching || swinging || pressed > QuietAccel)
        {
            if (_sinceLean == Never)
                _spent = 0f;
            // Under a held twist the bend never ends, so the stand spent the budget of the lean on top of it, and that
            // lean's creep carried the body 0.045 m (vr.45, #356).
            if (freshLean || freshCrouch)
                GaveUp = false;
            // Snaps a second apart keep one episode alive, and each turn's creep spends about 5 of the budget
            // (vr.311); a give-up holds through later turns of the episode.
            if ((freshSwing || freshLean || freshCrouch) && !GaveUp)
            {
                // A faded push let the creep settle the body off the anchor on purpose: the turn holds it from where it is
                // (vr.310: 0.117 m off, read as a give-up on the old anchor, #299).
                if (Holding && _spent > Budget - FadeBudget)
                {
                    Anchor = centre;
                    _integral = Vector2.Zero;
                }
                _spent = 0f;
            }
            _sinceLean = 0f;
        }
        else if (_sinceLean < Never)
            _sinceLean += dt;
        if (
            _sinceLean >= MaxAfterLean
            || _sinceLean >= ReleaseSeconds && (!Holding || _quiet >= QuietSeconds)
        )
            _sinceLean = Never;
        if (_sinceLean == Never)
            GaveUp = false;

        // Pushed past MaxOffset: something real moves the body. Give up for the rest of this lean rather than
        // re-anchor and pull again, which under a steady push is a sawtooth the body rocks on. Not while the
        // push fades: the creep then drifts the body on purpose (vr.300 gave up).
        if (
            Holding
            && _spent <= Budget - FadeBudget
            && Vector2.Distance(centre, Anchor) > MaxOffset
        )
        {
            _spent = Budget;
            GaveUp = true;
        }
        bool done = _sinceLean == Never || _spent >= Budget - 0.01f * FadeBudget;
        if (done)
        {
            Why =
                !free ? "gate"
                : _sinceBlocked < Cooldown ? (kicked ? "kick" : "cooldown")
                : _sinceLean == Never ? "no lean"
                : GaveUp ? "offset"
                : "budget";
            Holding = false;
            _quiet = 0f;
            Anchor = centre;
            _integral = Vector2.Zero;
            _lastPush = Vector2.Zero;
            return Vector2.Zero;
        }
        Why = null;
        if (!Holding)
        {
            Holding = true;
            Anchor = centre;
            _integral = Vector2.Zero;
        }
        if (velocity.Length() > CoastSpeed)
        {
            Anchor = centre;
            _integral = Vector2.Zero;
        }
        var e = centre - Anchor;
        var integralPush = -Integral * _integral;
        var a = -Stiffness * e - Damping * velocity + integralPush;
        float len = a.Length();
        _quiet = len < QuietAccel ? _quiet + dt : 0f;
        // The last FadeBudget of the budget fades the push out, so the body eases onto the creep's own rest point
        // (a few centimetres, run 28) instead of being let go at once (a lurch that read as rocking).
        float cap = (turning ? SwingMaxAccel : MaxAccel) + pressed;
        float scale =
            (len > cap ? cap / len : 1f) * Math.Clamp((Budget - _spent) / FadeBudget, 0f, 1f);
        a *= scale;
        _lastIntegralPush = integralPush * scale;
        // Conditional integration: neither the cap nor the fade winds it up, and the fade eases out as before.
        if (scale >= 1f)
            _integral += e * dt;
        float wound = Integral * _integral.Length();
        if (wound > cap)
            _integral *= cap / wound;
        // A turn's episode spends none: it is bounded by MaxAfterLean after its last swing (vr.300's
        // 3 s smooth 180 spent the budget mid-turn).
        if (!turning)
            _spent += MathF.Max(len * scale - pressed, 0f) * dt;
        _lastPush = a;
        return a;
    }
}

/// <summary>What the game says about the body this tick, for <see cref="HoldGate"/>.</summary>
public struct HoldInputs
{
    public bool Grounded;

    /// <summary>Seconds since the body was last grounded (<c>CharacterData.sinceGrounded</c>): with
    /// <see cref="Grounded"/> false, under <see cref="HoldGate.GroundGrace"/> still counts as grounded (#169 F8).</summary>
    public float SinceGrounded;

    /// <summary>rig.camera's upright: under ragdoll control, not climbing (wall, rope, vine, handle), not gliding.</summary>
    public bool Upright;
    public bool MoveInput;
    public bool Carried;

    /// <summary><c>CharacterData.inWater</c>, the animator's water blend: 1 on dry land (CharacterAnimations.cs:284
    /// puts it back every frame), 0.25 deep or 0.3 shallow in a WaterZone (WaterZone.cs:126, :130).</summary>
    public float WaterBlend;
    public bool Warping;

    /// <summary>Seconds since the game's fall-slide (CharacterMovement.cs:914-917).</summary>
    public float SinceFallSlide;

    /// <summary>Seconds since a bounce surface launched the body (CollisionModifier.cs:108).</summary>
    public float SinceBounce;

    public float SlopeDeg;

    /// <summary>The game's walkable limit (<c>CharacterMovement.maxAngle</c>, CharacterMovement.cs:132).</summary>
    public float MaxSlopeDeg;

    /// <summary>The game is moving the body from outside (<c>LocomotionInput.OutsideNow</c>): wind, a push or knockback, a
    /// slide, steep or moving ground. Any of it, at any strength, moves body and view as in vanilla (#139).</summary>
    public bool Outside;

    /// <summary>A shove is moving the body (<c>LocomotionInput.ShoveNow</c>, <see cref="ShoveTail"/>): a fast push nothing
    /// marked, outside until the body is slow again.</summary>
    public bool Shove;
}

/// <summary>When <see cref="BodyHold"/> may act at all: only when nothing but the lean is moving the body, so a VR
/// player keeps a flat player's slides, carries, swims and climbs.</summary>
public static class HoldGate
{
    /// <summary>Seconds after a fall-slide or a bounce before the hold may act.</summary>
    public const float SlideCooldown = 0.5f;
    public const float BounceCooldown = 1f;

    /// <summary>Below this <see cref="HoldInputs.WaterBlend"/> the body is in water.</summary>
    public const float DryBlend = 0.99f;

    /// <summary>Seconds off the ground that still count as grounded: <c>isGrounded</c> drops for one physics step
    /// (CharacterMovement.cs:757), and that is no jump or fall (#169 F8). One grounded test for every hold.</summary>
    public const float GroundGrace = 0.1f;

    /// <summary><see cref="Why"/> for the player's own walk, by stick or by stance.</summary>
    public const string MoveInputReason = "move input";

    public static bool Free(in HoldInputs i) => Why(i) == null;

    /// <summary><see cref="Free"/> for the body turn only: a room-scale step under a two-hand hold writes the move input
    /// itself, and squaring the chest to the head for it swung the held item's hands off their controllers (#269).</summary>
    public static bool TurnFree(in HoldInputs i, bool stepUnderTwoHands)
    {
        if (!stepUnderTwoHands)
            return Free(i);
        var step = i;
        step.MoveInput = false;
        return Free(step);
    }

    /// <summary><see cref="HoldInputs.Outside"/>'s force part: any outside mark within
    /// <see cref="OutsideShare.ImpulseSeconds"/>, an impulse or a steady force alike. The walk runs again under a
    /// measured steady force, but <see cref="BodyHold"/> and <see cref="ViewHold"/> would hold the body or the view
    /// against it, so they stay off for all of it.</summary>
    public static bool OutsideActs(OutsideShare share, float now) =>
        share.ImpulseRule(now) || share.Steady(now);

    /// <summary>Most mass (kg) of a loose body the game still stands no character on.</summary>
    public const float LooseMass = 500f;

    /// <summary>Whether a rigidbody under the feet can carry the body, so that its motion is the body's: the game's own
    /// rule for what a character stands on (CharacterMovement.StandableRig, CharacterMovement.cs:1031-1046). An item
    /// that rolls under the foot moves nothing (#382).</summary>
    public static bool Carries(float mass, bool kinematic) => kinematic || mass > LooseMass;

    /// <summary>The most (m/s^2) <see cref="ArmsCounter"/> answers in one physics step. The real arm pushes logged peaked
    /// at 33.7 (vr.309d's held press); a warp's overlap impulse read 143.6 and, answered, threw the body 1.5 m up (vr.623).
    /// The hold's own <see cref="BodyHold.MaxAccel"/> (2) sits under the real pushes.</summary>
    public const float ArmsCounterMost = 40f;

    /// <summary>The counter (m/s^2) to what the still world pushes the body with through the player's own arms
    /// (<see cref="BodyHold.Update"/>'s <c>arms</c>) while the hold does not hold (#378): idle, a hard landing's shove
    /// window, the cooldown, the air; at most <see cref="ArmsCounterMost"/>, its direction kept. Zero while the hold
    /// <paramref name="holding"/> holds its anchor itself (answered on top, the counter pressed the body into the wall
    /// and the wall's push grew), through the player's own walk, which the wall stops through the arms in front as in
    /// vanilla, for a carried body, which goes where its carrier takes it, and while a warp places the body.</summary>
    public static Vector2 ArmsCounter(string gateWhy, bool holding, Vector2 arms)
    {
        if (holding || gateWhy is "carried" or "warping" or MoveInputReason)
            return Vector2.Zero;
        float len = arms.Length();
        return len > ArmsCounterMost ? arms * (-ArmsCounterMost / len) : -arms;
    }

    /// <summary>The first closed gate (traced by avatar.local), or null when the hold may act.</summary>
    public static string Why(in HoldInputs i)
    {
        if (!i.Grounded && !(i.SinceGrounded < GroundGrace))
            return "airborne";
        if (!i.Upright)
            return "not upright";
        if (i.MoveInput)
            return MoveInputReason;
        if (i.Carried)
            return "carried";
        if (!(i.WaterBlend >= DryBlend))
            return "water";
        if (i.Warping)
            return "warping";
        if (!(i.SinceFallSlide >= SlideCooldown))
            return "slide";
        if (!(i.SinceBounce >= BounceCooldown))
            return "bounce";
        if (!(i.SlopeDeg < i.MaxSlopeDeg))
            return "slope";
        if (i.Shove)
            return "shove";
        if (i.Outside)
            return "outside";
        return null;
    }
}
