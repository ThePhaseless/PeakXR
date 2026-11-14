using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Where the local body should stand under the first-person view. The view moves only with the head, and many things
/// move the head off the body: a head turned in the room (the game turns the body about its mass centre,
/// Character.SetRotation, Character.cs:1539-1542, its eyes about 0.24 m ahead, while a real head turns about the neck),
/// a snap or smooth turn pivoting on the eye, a step or a lean in the room. <see cref="NeckDebt"/> measures the one
/// offset they all leave, at the head's neck (<see cref="FrameHead"/>: the view with follow lag or view hold taken
/// out), so no source is missed; looking down, the body stands back so the player sees the ground in front of its
/// feet. The body closes it by walking (<see cref="StanceWalk"/>, vanilla movement
/// input), and the view keeps that walk out of itself, so it never moves the view.
/// </summary>
public static class BodyStance
{
    /// <summary>Look pitch (degrees, up positive) below which the body starts to step back.</summary>
    public const float StepBackFromPitch = -35f;

    /// <summary>Look pitch at which the step back is whole.</summary>
    public const float StepBackFullPitch = -65f;

    /// <summary>The whole step back (m, world): the feet out of the way of the ground just ahead of them.</summary>
    public const float MaxStepBack = 0.3f;

    /// <summary>Debt (m) past which a suppressed walk shows its notice (<see cref="StanceNotice"/>): the design's band,
    /// so a few centimetres of debt behind an impulse ring nothing.</summary>
    // shortcut: its own copy of the band while the walk still starts at StanceWalk.Start 0.05 m; when Start becomes
    // the band (M9), the notice reads Start and this goes.
    public const float NoticeBand = 0.15f;

    /// <summary>How far (m) the body stands back behind the view for a look pitch: eased in and out over
    /// <see cref="StepBackFromPitch"/> to <see cref="StepBackFullPitch"/>.</summary>
    public static float StepBack(float pitchDeg)
    {
        float t = Math.Clamp(
            (pitchDeg - StepBackFromPitch) / (StepBackFullPitch - StepBackFromPitch),
            0f,
            1f
        );
        return MaxStepBack * t * t * (3f - 2f * t);
    }

    /// <summary>
    /// The eye debt of a level head facing the body: the <paramref name="view"/> eye less the body's unbent eyes at its
    /// own heading (<paramref name="bodyEye"/>), stood <paramref name="back"/> m behind it along
    /// <paramref name="bodyForward"/>. The stance measures at the neck (<see cref="NeckDebt"/>); tests keep this as its
    /// reference.
    /// </summary>
    public static Vector3 Debt(Vector3 view, Vector3 bodyEye, Vector3 bodyForward, float back)
    {
        var d = view - bodyEye - bodyForward * back;
        return new Vector3(d.X, 0f, d.Z);
    }

    /// <summary>
    /// H (D§2.1): the <paramref name="view"/> as the body's frame sees it. Outside motion takes the whole
    /// <paramref name="lag"/> (follow lag and view hold) out, so a push or slide never owes debt. While PeakXR's own
    /// motion holds the view still (<paramref name="own"/>, <see cref="OwnFrame"/>) only the <paramref name="viewHeld"/>
    /// comes out: the debt then shrinks with the body's real travel and the walk stops where it should, not one follow
    /// lag past.
    /// </summary>
    public static Vector3 FrameHead(Vector3 view, Vector3 lag, Vector3 viewHeld, bool own) =>
        view - (own ? viewHeld : lag);

    /// <summary>Level follow lag (m) under which <see cref="OwnFrame"/> hands H back to the whole lag.</summary>
    public const float OwnFrameTail = 0.001f;

    /// <summary>
    /// Whether <see cref="FrameHead"/> takes only the view hold out: through PeakXR's <paramref name="own"/> motion (the
    /// walk, its coast, the pose window, the turn-settle creep: the view is held still, the anchor absorbs it), and
    /// after it until the follow lag it left (<paramref name="lag"/> less <paramref name="viewHeld"/>, level) is under
    /// <see cref="OwnFrameTail"/>. The unabsorbed view catches up meanwhile, so the switch moves H by under a millimetre.
    /// </summary>
    // shortcut: an outside push inside the tail counts its follow lag until the anchor catches up (about 1 s at
    // BodySmoothing 5); if I17 or a push check catches it, end the tail on outside motion too.
    public static bool OwnFrame(bool own, bool wasOwnFrame, Vector3 lag, Vector3 viewHeld)
    {
        var d = lag - viewHeld;
        return own || (wasOwnFrame && d.X * d.X + d.Z * d.Z > OwnFrameTail * OwnFrameTail);
    }

    /// <summary>
    /// The body's neck point S (D§2.1): its unbent <paramref name="bodyEye"/> moved by the neck offset's level part at
    /// the body's heading, so a level head facing the body has its neck exactly there.
    /// </summary>
    public static Vector3 BodyNeck(
        Vector3 bodyEye,
        Vector3 bodyForward,
        Vector3 neckOffset,
        float scale
    )
    {
        var right = new Vector3(bodyForward.Z, 0f, -bodyForward.X);
        return bodyEye + (bodyForward * neckOffset.Z + right * neckOffset.X) * scale;
    }

    /// <summary>
    /// The level shift of the eyes that the head's turn, pitch or roll on its neck makes, against a level head facing
    /// the body. The lean leaves it out: the debt owes nothing for it, and the avatar's head bone turns on its own
    /// neck.
    /// </summary>
    public static Vector3 NeckSwing(
        Quaternion headRot,
        Vector3 bodyForward,
        Vector3 neckOffset,
        float scale
    )
    {
        var d =
            BodyNeck(Vector3.Zero, bodyForward, neckOffset, scale)
            - UnityQuat.Rotate(headRot, neckOffset) * scale;
        return new Vector3(d.X, 0f, d.Z);
    }

    /// <summary>
    /// D0 (D§2.1): the level offset of the player's neck (the <paramref name="head"/> turned on
    /// <paramref name="neckOffset"/>, <see cref="HeadNeck.Point"/>) from the body's (<see cref="BodyNeck"/>). A head
    /// turning, pitching or rolling on its neck moves none of it; a level head facing the body gives
    /// <see cref="Debt"/>'s eye debt.
    /// </summary>
    public static Vector3 NeckDebt(
        Vector3 head,
        Quaternion headRot,
        Vector3 bodyEye,
        Vector3 bodyForward,
        Vector3 neckOffset,
        float scale
    )
    {
        var d =
            HeadNeck.Point(head, headRot, neckOffset, scale)
            - BodyNeck(bodyEye, bodyForward, neckOffset, scale);
        return new Vector3(d.X, 0f, d.Z);
    }

    /// <summary>
    /// The part of the head's offset the lean leaves out, so the body never bends for its step back: the step back
    /// (<paramref name="back"/> along <paramref name="forward"/>) less what of it the <paramref name="debt"/> still owes.
    /// The lean bends for the rest of the debt, which keeps the eyes at the view while the body is on its way.
    /// </summary>
    public static Vector3 LeanSkip(Vector3 debt, Vector3 forward, float back) =>
        forward * (back - Math.Clamp(-Vector3.Dot(debt, forward), 0f, back));

    /// <summary>
    /// The rest offset kept this frame (D§2.1 <c>rest</c>, item 2.3.9): <paramref name="rest"/> replaced by its projection
    /// on <paramref name="free"/> (D0 less the skip, level), its share clamped to [0, 1], so it only ever shrinks, and only
    /// as the debt does: a head leaning back over the body uses it up, one leaning on past it keeps it whole.
    /// </summary>
    public static Vector3 KeepRest(Vector3 rest, Vector3 free)
    {
        var flat = new Vector3(free.X, 0f, free.Z);
        float lengthSq = flat.LengthSquared();
        if (lengthSq < 1e-12f)
            return Vector3.Zero;
        float share = Math.Clamp(
            Vector3.Dot(new Vector3(rest.X, 0f, rest.Z), flat) / lengthSq,
            0f,
            1f
        );
        return flat * share;
    }

    /// <summary>
    /// The rest offset after a rig turn of <paramref name="turnDeg"/> the pivot counted: its part up to
    /// <paramref name="start"/> turns round with the body, as the pivot turns the debt's kept part Dk
    /// (<see cref="BodyPivot.RigShift"/>), and the rest of it stays in the world, so a rested leftover still bends
    /// nothing after the turn.
    /// </summary>
    public static Vector3 TurnRest(Vector3 rest, float turnDeg, float start)
    {
        var flat = new Vector2(rest.X, rest.Z);
        float length = flat.Length();
        var kept = length > start && length > 0f ? flat * (start / length) : flat;
        var turned = flat + YawMath.Rotate(kept, turnDeg) - kept;
        return new Vector3(turned.X, 0f, turned.Y);
    }

    /// <summary>
    /// What the lean bends for (D§2.1 <c>LeanOffset</c>), locally and on every modded copy: the debt
    /// <paramref name="d0"/> less the step back the lean leaves out (<paramref name="skip"/>, <see cref="LeanSkip"/>) and
    /// the <paramref name="rest"/> a walk or a refused chord left, level, clamped to <paramref name="limit"/>
    /// (<see cref="LeanLimit"/>) and faded by <paramref name="walkFade"/> (<see cref="WalkFade"/>). Past the limit the
    /// stance walk steps under the head (<see cref="StanceWalk.AtOnce"/>), so a head walking away in the room bends the
    /// spine no further than the limit while the body catches up (run 12, vr.396: 0.41 m owed, 20.7 degrees, 24 at most).
    /// </summary>
    public static Vector3 LeanOffset(
        Vector3 d0,
        Vector3 skip,
        Vector3 rest,
        float limit,
        float walkFade
    )
    {
        var free = d0 - skip - rest;
        var flat = new Vector3(free.X, 0f, free.Z);
        float length = flat.Length();
        if (length > limit && length > 0f)
            flat *= limit / length;
        return flat * walkFade;
    }

    /// <summary>Seconds <see cref="WalkFade"/> takes to fade the lean out, and back in.</summary>
    public const float WalkFadeSeconds = 0.3f;

    /// <summary>
    /// The lean's walk fade (D§2.1 <c>walkFade</c>) after <paramref name="dt"/>: toward 0 over
    /// <see cref="WalkFadeSeconds"/> while the <paramref name="stick"/> moves the body or the stance walk is
    /// <paramref name="walking"/> (a push or its settle), back to 1 over the same time after. A walker is upright: the
    /// head trailing a stick walk's physics step read as a 0.12 m lean, 10.6 degrees (run 15, vr.395).
    /// </summary>
    public static float WalkFade(float now, bool stick, bool walking, float dt)
    {
        float step = dt / WalkFadeSeconds;
        return stick || walking ? MathF.Max(0f, now - step) : MathF.Min(1f, now + step);
    }

    /// <summary>Most the lean takes of the debt (real m, scaled by s like the lean limit) while the player's neck walks
    /// away in the room: the walk is about to close it, and with the lean solved onto the eyes
    /// (<see cref="BodyLean.TrySwingHeld"/>) the 0.35 m lean limit bends the spine about 40 degrees. A tester saw the
    /// scout bend walking and wants it upright: 0.08 m bends about 6 degrees (run 15, vr.396: 0.12 m bent 9-13).</summary>
    public const float WalkLeanLimit = 0.08f;

    /// <summary>Level speed (m/s) of the player's neck in the room past which it walks away and the lean takes at most
    /// <see cref="WalkLeanLimit"/>: vr.396's room walk passes it 0.1 s in (0.03 m out), and a held lean gets its full
    /// bend back at <see cref="LeanLimitEase"/> once the neck holds. A glance swings the eyes, not the neck.</summary>
    public const float HeadWalkSpeed = 0.3f;

    /// <summary>How fast (m/s) <see cref="LeanLimit"/> eases between the limits, so a walk starting or ending does not
    /// snap the bend.</summary>
    public const float LeanLimitEase = 0.5f;

    /// <summary>The <see cref="LeanOffset"/> limit this frame: <paramref name="full"/> (the lean limit, world), eased down
    /// to <paramref name="walk"/> (<see cref="WalkLeanLimit"/> at the same scale) while the neck's level room speed
    /// <paramref name="neckSpeed"/> is past <see cref="HeadWalkSpeed"/> and back after; a NaN <paramref name="now"/>
    /// starts on it. Walking, the limit also drops at once to what the lean bends now (<paramref name="bent"/>, m, never
    /// under <paramref name="walk"/>), so the lean only shrinks: a walk that starts upright stays upright (run 15,
    /// vr.396: the lean took the full 0.35 m, 28.6 degrees, before the first push, and the ease only began then).</summary>
    public static float LeanLimit(
        float now,
        float full,
        float walk,
        float neckSpeed,
        float bent,
        float dt
    )
    {
        bool walking = neckSpeed > HeadWalkSpeed;
        float want = walking ? MathF.Min(full, walk) : full;
        if (float.IsNaN(now))
            return want;
        if (walking)
            now = MathF.Min(now, MathF.Max(bent, want));
        float step = LeanLimitEase * dt;
        return MathF.Abs(want - now) <= step ? want : now + MathF.Sign(want - now) * step;
    }
}

/// <summary>What a <see cref="StanceWalk"/> is doing.</summary>
public enum StanceWalkPhase
{
    Idle,
    Push,
    Settle,
}

/// <summary>
/// Walks the body off a <see cref="BodyStance.Debt"/> in steady pushes, the way a player nudges the stick: past
/// <see cref="Start"/>, once the debt has held still for <see cref="Delay"/> (a glance returns before the body moves)
/// or at once past <see cref="AtOnce"/>, it pushes toward where the body would come to rest (the debt less its coast:
/// <see cref="CoastSeconds"/> of drag and the game's eased input running down at <see cref="InputSlew"/>), ramping
/// down to <see cref="MinInput"/> as it closes. A push holds for at least <see cref="MinPush"/> so the game's gait
/// steps the feet, and ends once the body would come to rest under the view (or <see cref="Start"/> past it, sooner).
/// The request goes out as it is: the game eases it into the force at <see cref="InputSlew"/>, within a frame.
/// Then the walk settles until the body has been still for <see cref="StillSeconds"/> (at most <see cref="SettleMax"/>)
/// and judges the debt: under <see cref="Again"/> the walk is done and the lean bends for the rest (<see cref="Rested"/>
/// until the debt moves), otherwise the same walk pushes again without another delay. A head
/// that moves on during the settle ends the walk (past <see cref="AtOnce"/> it pushes at once). A walk whose body
/// makes no headway of its own (a wall, a friend, a body that keeps springing back), or that has pushed
/// <see cref="MaxPushes"/> times, gives up until the debt changes.
/// </summary>
public sealed class StanceWalk
{
    /// <summary>Debt (m) that starts a walk, and under which a settled walk is done: above the standing body's idle
    /// sway; the lean bends for the rest.</summary>
    public float Start = 0.05f;

    /// <summary>A push aims to bring the body to rest this close (m) to the view.</summary>
    public float Stop = 0.03f;

    /// <summary>Most (m) a push walks the body on past its coast while its feet trail it. A body settles over its feet, so
    /// a push that slid it over planted feet sprang back onto them (run 15: follow-up and backward pushes closed to
    /// 0.04-0.07 m and came back 0.12-0.25 m, each time to the same spot); walking on gives the gait time to step them.
    /// Run 20's trace: the spring-back follows the trail at the push's end, up to 0.19 m on 0.17 m (#52).</summary>
    public float FeetLead = 0.2f;

    /// <summary>Seconds a debt must hold still (the view within <see cref="Start"/>: the debt's change plus the body's
    /// travel) before it is walked.</summary>
    public float Delay = 1.5f;

    /// <summary>A debt past this (m, the lean limit) is walked at once.</summary>
    public float AtOnce = 0.35f;

    /// <summary>Distance past <see cref="Stop"/> (m) over which the request ramps to full.</summary>
    public float Ramp = 0.2f;

    /// <summary>Least request while pushing: a standing body does not move for less (run 9: 0.1 of the stick for
    /// 1.6 s made no headway). That 0.2 is enough to step the feet is an unmeasured assumption (#10): the stance
    /// trace's push length, headway and spring-back measure it.</summary>
    public float MinInput = 0.2f;

    /// <summary>Least seconds a push holds its request. The game's gait reads the move input damped over 0.125 s and
    /// snapped to 0 under 0.125 (CharacterAnimations.cs:185-196), so a shorter push slides the body over planted
    /// feet and it springs back (run 10, vr.45 t840.54-841.59: 0.154 m walked in a few frames, 0.128 m back). How long
    /// the gait needs is not measured (the Core tests assume 0.25 s, #10).</summary>
    public float MinPush = 0.3f;

    /// <summary>Eased move input past which the game's gait steps the feet: the animator snaps its input to 0 under
    /// 0.125 (CharacterAnimations.cs:190-197).</summary>
    public float GaitInput = 0.125f;

    /// <summary>Seconds of travel the body coasts at its speed once its move input is gone: PEAK's drag of 0.85 a 50 Hz
    /// step (CharacterMovement.cs:48, Bodypart.cs:214-225) leaves v x 0.11 s. cf6aa3e vr.45: walks stopped on the debt
    /// alone reached 2 m/s and coasted 0.1-0.16 m past the view.</summary>
    public float CoastSeconds = 0.11f;

    /// <summary>Level speed (m/s) under which a settling body counts as still.</summary>
    public float StillSpeed = 0.05f;

    /// <summary>Seconds a settling body must stay under <see cref="StillSpeed"/> before the push is judged.</summary>
    public float StillSeconds = 0.3f;

    /// <summary>Longest settle (s): a body whose speed keeps swaying (run 10 t289.4-291.1: 0.06-0.26 m/s standing,
    /// a walk that never ended) is judged anyway.</summary>
    public float SettleMax = 1.5f;

    /// <summary>How fast (a second) the game eases its move input toward the stick: movementTurnSpeed
    /// (Character.cs:1336-1341; set live, 20/s in run 13's stance trace, not the decompiled field default of 2). An eased
    /// input u runs down for u / slew seconds after the request ends, still pushing, which adds v x u / (2 slew) to the
    /// coast: 0.025 s at full input. At that rate the game's eased input and the raw request the gait reads are a frame
    /// apart, so the walk sends its request as it is.</summary>
    public float InputSlew = 20f;

    /// <summary>A push that closes less than <see cref="StallProgress"/> m in this many seconds is blocked.</summary>
    public float StallSeconds = 1.5f;

    public float StallProgress = 0.03f;

    /// <summary>A settled walk owing more than this (m) pushes again; less is left to the lean (inside its 0.35 m
    /// limit, a few degrees). Run 11: a push from planted feet on what a walk left (0.07-0.2 m, median 0.13) moved the
    /// body about 0.1 m and let it straight back in 16 of 23, a twitch for peers that closed nothing.</summary>
    public float Again = 0.15f;

    /// <summary>Settled pushes in a row whose body walked less than <see cref="StallProgress"/> along the push before
    /// the walk gives up: a body that springs all the way back stops shuffling for peers. The body's own travel, not
    /// the debt, which a head moving meanwhile also changes.</summary>
    public int MaxFruitless = 2;

    /// <summary>Most pushes in one walk: a body that keeps swinging past the view, or a head that keeps drifting,
    /// stops shuffling for peers.</summary>
    public int MaxPushes = 6;

    /// <summary>A follow-up push gets no <see cref="FeetLead"/> after a settle that sprang back less than this (m): T8-1,
    /// vr.45 swung about +-0.17 m over five pushes on 0.000-0.008 m of spring-back with feet-behind 0.21-0.29 m.</summary>
    public float NoLeadSpringBack = 0.02f;

    /// <summary>How long the last push held its request (s), for the trace.</summary>
    public float PushSeconds { get; private set; }

    /// <summary>The body's own travel (m) along the last settled push, from its start to the end of its settle (or
    /// now, while settling), for the trace and the fruitless count.</summary>
    public float Headway { get; private set; }

    /// <summary>How far (m) the body came back over that settle from the most headway of its push.</summary>
    public float SpringBack { get; private set; }

    /// <summary>How far (m) the feet trail the body along the current or last push, from where they would stand at its
    /// heading, for the trace.</summary>
    public float FeetBehind { get; private set; }

    Vector2 _blockedAt;
    Vector2 _heldAt;
    Vector2 _heldTravel;
    float _heldFor;
    Vector2 _heading;
    float _best;
    float _stallFor;
    int _fruitless;
    Vector2 _travel;
    Vector2 _step;
    float _headway;
    float _mostHeadway;
    Vector2 _settleDebt;
    Vector2 _settleTravel;
    Vector2 _feet;
    Vector2 _feetStand;
    float _yaw;
    float _steppedYaw = float.NaN;
    bool _noLead;

    /// <summary>The current or last push's direction, in the frame of the debt, for the trace.</summary>
    public Vector2 Heading => _heading;

    /// <summary>The heading (degrees) the gait last stepped the feet at, for the trace.</summary>
    public float SteppedYaw => _steppedYaw;

    /// <summary>The walk's phase this update.</summary>
    public StanceWalkPhase State { get; private set; }

    /// <summary>The last walk stalled; it waits for the debt to change.</summary>
    public bool Blocked { get; private set; }

    /// <summary>The last walk ended with what is left to the lean; the next waits for the debt to move.</summary>
    public bool Rested { get; private set; }

    /// <summary>The body's travel is the walk's: pushing, or settling from a push.</summary>
    public bool Walking => State != StanceWalkPhase.Idle;

    /// <summary>Pushes in this walk (the last one's, once idle).</summary>
    public int Pushes { get; private set; }

    /// <summary>Seconds in the current phase.</summary>
    public float PhaseSeconds { get; private set; }

    /// <summary>Seconds the debt has held on the view (traced: a creep that restarts it walks late).</summary>
    public float HeldSeconds => _heldFor;

    /// <summary>Debt (m) when the current or last push began.</summary>
    public float PushFrom { get; private set; }

    /// <summary>Closest the debt came (m) during the current or last push and its settle.</summary>
    public float Closest { get; private set; }

    /// <param name="debt">What is owed, world-heading x, z (m): a fixed frame, so a snap or smooth turn mid-walk leaves the
    /// walk's heading valid.</param>
    /// <param name="velocity">The body's level velocity, in the frame of <paramref name="debt"/> (m/s).</param>
    /// <param name="eased">The game's eased move input, length 0..1 (worldMovementInput_Lerp).</param>
    /// <param name="canWalk">The body may be walked: room-scale walking on, grounded, conscious, the stick idle.</param>
    /// <param name="feet">The feet's level midpoint less the body's point, in the frame of <paramref name="debt"/> (m);
    /// zero when unknown. Only its change from their stand counts.</param>
    /// <param name="yaw">The body's heading in that frame (degrees, 0 along +y, 90 along +x).</param>
    /// <returns>Requested move input in the frame of <paramref name="debt"/>, length 0..1.</returns>
    public Vector2 Update(
        Vector2 debt,
        Vector2 velocity,
        float eased,
        bool canWalk,
        float dt,
        Vector2 feet = default,
        float yaw = 0f
    )
    {
        float dist = debt.Length();
        _feet = feet;
        _yaw = yaw;
        // The gait has stepped the feet at this heading; a body that cannot be walked (the stick, a landing) gets new ones.
        if (float.IsNaN(_steppedYaw) || !canWalk || eased > GaitInput)
            _steppedYaw = yaw;
        if (!canWalk)
        {
            // A moment the body can't be walked (a push, the stick, a mantle) keeps a rested leftover the lean's:
            // only a debt that moves past Start, or Reset, gives it back to the walk.
            Halt();
            return Vector2.Zero;
        }
        // The delay runs from when the debt is owed: time under Start does not count, or the first few cm of a new
        // lean or turn read as held (run 11, vr.45: a 0.06 m debt walked 0.36 s before the lean's hold began).
        // Held on the view: a creeping body moves the debt with the head still (run 23: runaways walked only at AtOnce).
        _heldTravel += _step;
        if (dist <= Start || (debt - _heldAt + _heldTravel).Length() > Start)
            HoldFrom(debt);
        else
            _heldFor += dt;
        // A debt that moved off a leftover is a new debt, which waits its own delay: the old held spot may still read
        // as held (run 20, vr.273 t231.07: a push fired on a moving debt and ended 0.09 s later).
        if ((Blocked || Rested) && Vector2.Distance(debt, _blockedAt) > Start)
        {
            Blocked = Rested = false;
            HoldFrom(debt);
        }
        PhaseSeconds += dt;
        Closest = MathF.Min(Closest, dist);
        // The body's travel up to the debt's frame: the debt is a frame old (the rig measures it in LateUpdate), the
        // velocity this frame's, so its step counts from the next update on.
        if (State != StanceWalkPhase.Idle)
        {
            _travel += _step;
            _headway = Vector2.Dot(_travel, _heading);
            _mostHeadway = MathF.Max(_mostHeadway, _headway);
        }
        _step = velocity * dt;
        switch (State)
        {
            case StanceWalkPhase.Idle:
                if (
                    !Blocked
                    && (!Rested || dist > AtOnce)
                    && dist > Start
                    && (dist > AtOnce || HeldLongEnough)
                )
                {
                    _fruitless = 0;
                    Pushes = 0;
                    // The feet as the walk starts, not before: a stand read in world axes goes stale through a turn, and
                    // the lead clamped to 0 (run 20, vr.300: pushes kept nothing, on the same debt, until blocked).
                    ReadStand();
                    return BeginPush(debt, velocity, eased, dt);
                }
                return Vector2.Zero;
            case StanceWalkPhase.Settle:
                _stallFor = velocity.Length() < StillSpeed ? _stallFor + dt : 0f;
                FeetBehind = FeetTrail();
                Headway = _headway;
                SpringBack = _mostHeadway - _headway;
                if (dist <= AtOnce)
                {
                    // The view's own travel since the push ended: the debt's change plus the body's.
                    if ((debt - _settleDebt + _travel - _settleTravel).Length() > Start)
                    {
                        // The head moved on, not the body back: a new debt, which waits its own delay.
                        Enter(StanceWalkPhase.Idle);
                        HoldFrom(debt);
                        return Vector2.Zero;
                    }
                    // A body still moving at the max isn't judged yet, or its rest is read in passing (run Z-3 t122.91:
                    // 0.093 m rested at -0.153 m/s went on to 0.167 m, a 14.9 degree lean).
                    if (
                        _stallFor < StillSeconds
                        && PhaseSeconds
                            < SettleMax + (velocity.Length() >= 2f * StillSpeed ? 1f : 0f)
                    )
                        return Vector2.Zero;
                    if (dist <= Again)
                    {
                        // Done; a body still creeping back over its feet is not a new debt to walk.
                        Rested = true;
                        _blockedAt = debt;
                        Enter(StanceWalkPhase.Idle);
                        return Vector2.Zero;
                    }
                }
                _fruitless = _headway < StallProgress ? _fruitless + 1 : 0;
                if (_fruitless >= MaxFruitless || Pushes >= MaxPushes)
                {
                    Block(debt);
                    return Vector2.Zero;
                }
                // A settled body stands over its feet, whatever the first read said: the same debt no longer loops.
                if (_stallFor >= StillSeconds || PhaseSeconds >= SettleMax)
                    ReadStand();
                return BeginPush(debt, velocity, eased, dt);
            default:
                return Pushing(debt, velocity, eased, dt);
        }
    }

    /// <summary>The debt has waited out its <see cref="Delay"/>, which lets a glance return. A turn owes nothing (the pivot
    /// keeps the body under the head, D§2.3.1), so no turn shortens it.</summary>
    bool HeldLongEnough => _heldFor >= Delay;

    void HoldFrom(Vector2 debt)
    {
        _heldAt = debt;
        _heldTravel = Vector2.Zero;
        _heldFor = 0f;
    }

    /// <summary>The feet's stand in body axes. They last stood for the heading they stepped at: a turn swings the body
    /// over them, so after a smooth 180 they read about 0.14 m off their rest (the mass centre 0.07 m ahead of the hip)
    /// with no trail to see (run 21, vr.300: 0 at each push's end, -0.12 m after each settle, 0.12-0.14 m of spring-back).</summary>
    void ReadStand() => _feetStand = YawMath.Rotate(_feet, -_steppedYaw);

    /// <summary>How far the feet trail where they would stand at the body's heading, along the push (m).</summary>
    float FeetTrail() => -Vector2.Dot(_feet - YawMath.Rotate(_feetStand, _yaw), _heading);

    Vector2 BeginPush(Vector2 debt, Vector2 velocity, float eased, float dt)
    {
        float dist = debt.Length();
        Enter(StanceWalkPhase.Push);
        // A settle that kept its place shows these feet pull nothing back: walking on for them only overshoots again.
        _noLead = Pushes > 0 && SpringBack < NoLeadSpringBack;
        Pushes++;
        PushFrom = Closest = _best = dist;
        _stallFor = 0f;
        _heading = debt / dist;
        _travel = Vector2.Zero;
        _headway = _mostHeadway = 0f;
        return Pushing(debt, velocity, eased, dt);
    }

    Vector2 Pushing(Vector2 debt, Vector2 velocity, float eased, float dt)
    {
        float dist = debt.Length();
        // Where the body stops if the request ends now; the debt is a frame old (the rig measures it in LateUpdate).
        var rest =
            debt - velocity * (CoastSeconds + eased / (2f * MathF.Max(InputSlew, 0.1f)) + dt);
        // The body settles over its feet: feet trailing it pull it back after the coast, so walk on (FeetLead at most).
        FeetBehind = FeetTrail();
        if (!_noLead)
            rest += _heading * Math.Clamp(FeetBehind, 0f, FeetLead);
        float restDist = rest.Length();
        float along = Vector2.Dot(rest, _heading);
        // Done once the body would come to rest under the view, but not before the gait has stepped; before that only
        // once it would rest Start past the view (ending at Stop past gave small debts 0.25 s pushes that never stepped).
        if (along < -Start || PhaseSeconds >= MinPush && (along <= 0f || restDist <= Stop))
        {
            PushSeconds = PhaseSeconds;
            Enter(StanceWalkPhase.Settle);
            _settleDebt = debt;
            _settleTravel = _travel;
            return Vector2.Zero;
        }
        if (dist < _best - StallProgress)
        {
            _best = dist;
            _stallFor = 0f;
        }
        else if ((_stallFor += dt) >= StallSeconds)
        {
            Block(debt);
            return Vector2.Zero;
        }
        var dir = along > 0f && restDist > Stop ? rest / restDist : _heading;
        float amount = Ramp > 0f ? (restDist - Stop) / Ramp : 1f;
        return dir * Math.Clamp(amount, MinInput, 1f);
    }

    void Enter(StanceWalkPhase phase)
    {
        State = phase;
        PhaseSeconds = 0f;
        _stallFor = 0f;
    }

    void Block(Vector2 debt)
    {
        Blocked = true;
        _blockedAt = debt;
        Enter(StanceWalkPhase.Idle);
    }

    /// <summary>Forget the walk (the body cannot be walked, or the view was placed again).</summary>
    public void Reset()
    {
        Halt();
        Blocked = Rested = false;
    }

    void Halt()
    {
        Enter(StanceWalkPhase.Idle);
        _heldFor = 0f;
    }
}

/// <summary>
/// The suppressed walk's notice (design 2.3.7, no silent failure): a debt past the band that has waited the walk's delay
/// while something suppresses the walk (an impulse's 3 s, a shove, a steady force with no baseline yet) gets one NotNow
/// notice, never a second in the same suppression.
/// </summary>
public sealed class StanceNotice
{
    float _pastSince = float.NaN;
    bool _shown;

    /// <summary>True once per suppression: on the update a <paramref name="debt"/> past <paramref name="band"/> has
    /// waited <paramref name="delay"/> while <paramref name="suppressed"/>. The time under the band does not count;
    /// the end of the suppression re-arms it.</summary>
    public bool Update(float now, float debt, bool suppressed, float band, float delay)
    {
        if (!suppressed)
        {
            _shown = false;
            _pastSince = float.NaN;
            return false;
        }
        if (!(debt > band))
        {
            _pastSince = float.NaN;
            return false;
        }
        if (float.IsNaN(_pastSince))
            _pastSince = now;
        if (_shown || now - _pastSince < delay)
            return false;
        _shown = true;
        return true;
    }
}

/// <summary>
/// Which of a free body's level travel PeakXR itself caused, so the view keeps it out (the room anchor takes it): the
/// stance walk, its coast until the body is nearly still (at most <see cref="MaxCoastSeconds"/>, and never through an
/// outside force), and the body's shift under the head's own turn or look down, with the creep a large one leaves.
/// Outside forces (wind, a push, a knockback, a slide, a moving ground) are never kept out: they move body and view
/// as in vanilla, so the walk never walks them back and the player is never immune to them. An impulse or a shove ends
/// every window; under a steady force the windows stay open and only the own share is kept (<see cref="OwnShare"/>).
/// </summary>
public sealed class OwnMotion
{
    /// <summary>Level body speed (m/s) under which a walk's coast has ended.</summary>
    public float StillSpeed = 0.05f;

    /// <summary>Seconds the body must stay under <see cref="StillSpeed"/> before the coast has ended.</summary>
    public float StillSeconds = 0.3f;

    /// <summary>Look rate (degrees per second) that counts as the head turning or pitching.</summary>
    public float LookRate = 10f;

    /// <summary>Seconds after the look stops moving during which the body still settles into the new pose.</summary>
    public float PoseSeconds = 0.6f;

    /// <summary>Longest coast (s) after a walk ends: a walked body is still within a second (drag 0.11 s, the eased
    /// input's run-down 0.5 s at most), so travel after that is something else's.</summary>
    public float MaxCoastSeconds = 1f;

    /// <summary>Farthest look (degrees) from where one go began past which the body creeps on after <see cref="PoseSeconds"/>, settling
    /// its turned pose over planted feet: run 20, vr.45b t203.4-205.1 0.13 m at 0.06-0.14 m/s after +90, vr.273
    /// t223.8-227.6 0.1 m at 0.03 m/s after 180. Less stays inside the view hold.</summary>
    public float SettleTurnDegrees = 20f;

    /// <summary>Level body speed (m/s) under which that creep has ended: a standing body reads 0.002-0.008 (run 20).</summary>
    public float SettleStillSpeed = 0.01f;

    /// <summary>Level body speed (m/s) past which the body is not creeping: something else is moving it, for the view.</summary>
    public float SettleMaxSpeed = ViewHoldGate.MaxSpeed;

    /// <summary>Longest creep (s) after the look stops (3.8 s in run 20).</summary>
    public float SettleMaxSeconds = 4f;

    bool _coasting;
    float _coastFor;
    float _stillFor;
    float _poseFor;
    float _turned;
    Vector2 _turnFrom;
    float _facing;
    float _facingFrom;
    float _settleFor;
    float _settleStill;
    Vector2 _look;
    bool _haveLook;

    /// <summary>The creep after a large look change is still running (<see cref="Settling"/>).</summary>
    public bool SettlingTurn { get; private set; }

    /// <summary>A walk's coast is still running after the walk (the shove and w leave it out as PeakXR's motion).</summary>
    public bool Coasting => _coasting;

    /// <summary>
    /// What of the body's own-motion <paramref name="travel"/> the absorb takes (design 2.3.7). With no measured steady
    /// force, all of it. Under one (<paramref name="steady"/>: marked steadily with its baseline w), only the travel less
    /// w·dt along <paramref name="pushHeading"/> and never below zero, so the force's travel across or against the push
    /// stays in the view; with no push heading, nothing.
    /// </summary>
    public static Vector2 OwnShare(
        Vector2 travel,
        float dt,
        OutsideShare share,
        bool steady,
        Vector2 pushHeading
    ) => steady ? share.OwnTravel(travel, dt, pushHeading) : travel;

    /// <param name="walking">The stance walk is walking or settling.</param>
    /// <param name="levelSpeed">The body's level speed (m/s).</param>
    /// <param name="look">The character's look (yaw, pitch) in degrees, as the head drives it.</param>
    /// <param name="outside">An outside force acts this update: an impulse, a shove, a slide, a moving ground. A
    /// measured steady force is not: the caller passes the speed less its w and absorbs <see cref="OwnShare"/>.</param>
    /// <param name="held"><see cref="BodyHold.Holding"/>.</param>
    /// <param name="heading">The body's heading (degrees), when it doesn't keep to the look (<see cref="BodyTurn"/>):
    /// its turn counts as a look of its own, and the hands a turning head brings along pull the body before that.</param>
    /// <param name="gaveUp"><see cref="BodyHold.GaveUp"/>: something real pushed the held body past its
    /// <see cref="BodyHold.MaxOffset"/>, so this travel is an outside force's.</param>
    /// <returns>This update's body travel is PeakXR's own.</returns>
    public bool Update(
        bool walking,
        float levelSpeed,
        Vector2 look,
        bool outside,
        float dt,
        bool held = false,
        float? heading = null,
        bool gaveUp = false
    )
    {
        outside |= gaveUp;
        // Held still a while, not one slow update: a body springing back toward its planted feet passes through
        // zero at the turn and creeps at the end (run 10, vr.45 t837.25-837.85: the view followed that tail).
        _stillFor = walking || levelSpeed >= StillSpeed ? 0f : _stillFor + dt;
        _coastFor = walking ? 0f : _coastFor + dt;
        // An outside force takes the coast over: its tail is the force's, after OutsideSeconds too.
        if (outside)
            _coasting = false;
        else if (walking)
            _coasting = true;
        else if (_stillFor >= StillSeconds || _coastFor >= MaxCoastSeconds)
            _coasting = false;
        float facing = heading ?? look.X;
        if (_haveLook && dt > 0f)
        {
            float yaw = (look.X - _look.X) % 360f;
            yaw =
                yaw > 180f ? yaw - 360f
                : yaw < -180f ? yaw + 360f
                : yaw;
            float moved = new Vector2(yaw, look.Y - _look.Y).Length();
            float bodyTurned = MathF.Abs(BodySlotLayout.DeltaAngle(_facing, facing));
            if (MathF.Max(moved, bodyTurned) / dt > LookRate)
            {
                if (_poseFor <= 0f)
                {
                    _turnFrom = _look;
                    _facingFrom = _facing;
                }
                _poseFor = PoseSeconds;
                _turned = MathF.Max(
                    _turned,
                    MathF.Max(
                        new Vector2(
                            BodySlotLayout.DeltaAngle(_turnFrom.X, look.X),
                            look.Y - _turnFrom.Y
                        ).Length(),
                        MathF.Abs(BodySlotLayout.DeltaAngle(_facingFrom, facing))
                    )
                );
                _settleFor = _settleStill = 0f;
            }
            else
                _poseFor = MathF.Max(0f, _poseFor - dt);
        }
        _look = look;
        _facing = facing;
        _haveLook = true;
        SettlingTurn = Settling(levelSpeed, outside, held, dt);
        return !outside && (walking || _coasting || _poseFor > 0f || SettlingTurn);
    }

    /// <summary>The creep after a large look change is still running: once the pose window has passed, until the body
    /// is still, too fast to be creeping, or pushed, at most <see cref="SettleMaxSeconds"/>. A body
    /// <see cref="BodyHold"/> holds is neither: its creep comes at let-go, so the clock starts then.</summary>
    bool Settling(float levelSpeed, bool outside, bool held, float dt)
    {
        if (_turned < SettleTurnDegrees)
        {
            // One look's worth at a time: small looks far apart do not add up, nor does sway on the spot.
            if (_poseFor <= 0f)
                _turned = 0f;
            return false;
        }
        if (outside)
        {
            _turned = 0f;
            return false;
        }
        if (_poseFor > 0f)
            return true;
        _settleFor = held ? 0f : _settleFor + dt;
        _settleStill = !held && levelSpeed < SettleStillSpeed ? _settleStill + dt : 0f;
        if (
            levelSpeed > SettleMaxSpeed
            || _settleStill >= StillSeconds
            || _settleFor >= SettleMaxSeconds
        )
        {
            _turned = 0f;
            return false;
        }
        return true;
    }

    public void Reset()
    {
        _coasting = false;
        _coastFor = 0f;
        _stillFor = 0f;
        _poseFor = 0f;
        _turned = 0f;
        _haveLook = false;
        SettlingTurn = false;
    }
}
