using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Where the local body should stand under the first-person view. The view moves only with the head, and many things
/// move the head off the body: a head turned in the room (the game turns the body about its mass centre,
/// Character.SetRotation, Character.cs:1569, its eyes about 0.24 m ahead, while a real head turns about the neck),
/// a snap or smooth turn pivoting on the eye, a step or a lean in the room. <see cref="NeckDebt"/> measures the one
/// offset they all leave, at the head's neck (<see cref="FrameHead"/>: the view with follow lag or view hold taken
/// out), so no source is missed; looking down, the body stands back so the player sees the ground in front of its
/// feet, as far as its eyes do not already lead its feet. The body closes it by walking (<see cref="StanceWalk"/>, vanilla movement
/// input; a push the walk waited out keeps that input out of the character sync, so peers see the body slide, #50), and
/// the view keeps that walk out of itself, so it never moves the view.
/// </summary>
public static class BodyStance
{
    /// <summary>Look pitch (degrees, up positive) below which the body starts to step back.</summary>
    public const float StepBackFromPitch = -35f;

    /// <summary>Look pitch at which the step back is whole.</summary>
    public const float StepBackFullPitch = -65f;

    /// <summary>The whole step back (m, world): the feet out of the way of the ground just ahead of them.</summary>
    public const float MaxStepBack = 0.3f;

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

    /// <summary>The step back for a look pitch less what the body's own eyes already lead its mass centre by
    /// (<paramref name="eyeAhead"/>, the eye model's forward term, m): the feet stand the larger of the two behind the
    /// eyes, so looking down they stay under the view (I12; vr.273: eyes 0.272 m ahead plus the
    /// whole step back put the feet 0.64 m behind it). Eyes behind the mass centre or a non-finite term add nothing.</summary>
    public static float StepBack(float pitchDeg, float eyeAhead) =>
        MathF.Max(
            0f,
            StepBack(pitchDeg) - (float.IsFinite(eyeAhead) ? MathF.Max(0f, eyeAhead) : 0f)
        );

    /// <summary>
    /// H (#169): the <paramref name="view"/> as the body's frame sees it. Outside motion takes the whole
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
    // shortcut: an outside push inside the tail counts its follow lag until the anchor catches up (about 0.25 s at
    // rig.camera's body follow rate of 20 a second); if I17 or a push check catches it, end the tail on outside motion too.
    public static bool OwnFrame(bool own, bool wasOwnFrame, Vector3 lag, Vector3 viewHeld)
    {
        var d = lag - viewHeld;
        return own || (wasOwnFrame && d.X * d.X + d.Z * d.Z > OwnFrameTail * OwnFrameTail);
    }

    /// <summary>
    /// The body's neck point S (#169): its unbent <paramref name="bodyEye"/> moved by the neck offset's level part at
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
    /// D0 (#169): the level offset of the player's neck (the <paramref name="head"/> turned on
    /// <paramref name="neckOffset"/>, <see cref="HeadNeck.Point"/>) from the body's (<see cref="BodyNeck"/>). A head
    /// turning, pitching or rolling on its neck moves none of it; a level head facing the body gives
    /// the level eye debt.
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
    /// The rest offset kept this frame (<c>rest</c>, #169): <paramref name="rest"/> replaced by its projection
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
    /// What the lean bends for, locally and on every modded copy: the debt
    /// <paramref name="d0"/> less the step back the lean leaves out (<paramref name="skip"/>, <see cref="LeanSkip"/>) and
    /// the <paramref name="rest"/> a walk or a refused chord left, level, clamped to <paramref name="limit"/>
    /// (<see cref="LeanLimit"/>) and faded by <paramref name="walkFade"/> (<see cref="WalkFade"/>). Past the limit the
    /// stance walk steps under the head (<see cref="StanceWalk.AtOnce"/>), so a head walking away in the room bends the
    /// spine no further than the limit while the body catches up (vr.396: 0.41 m owed, 20.7 degrees, 24 at most).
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
    /// The lean's walk fade after <paramref name="dt"/>: toward 0 over
    /// <see cref="WalkFadeSeconds"/> while the <paramref name="stick"/> moves the body or the stance walk is
    /// <paramref name="walking"/> (a push or its settle), back to 1 over the same time after. A walker is upright: the
    /// head trailing a stick walk's physics step read as a 0.12 m lean, 10.6 degrees (vr.395).
    /// </summary>
    public static float WalkFade(float now, bool stick, bool walking, float dt)
    {
        float step = dt / WalkFadeSeconds;
        return stick || walking ? MathF.Max(0f, now - step) : MathF.Min(1f, now + step);
    }

    /// <summary>Most the lean takes of the debt (real m, scaled by s like the lean limit) while the player's neck walks
    /// away in the room: the walk is about to close it, and with the lean solved onto the eyes
    /// (<see cref="BodyLean.TrySwingHeld"/>) the 0.35 m lean limit bends the spine about 40 degrees. A tester saw the
    /// scout bend walking and wants it upright: before #293, 0.08 m less the 0.02 m band aimed 0.06 m, about 6 degrees
    /// (run 15, vr.396: 0.12 m bent 9-13). The lean now lands its whole want and aims past the leg shift, so 0.045 m
    /// aims that 0.06 m and lands the eyes where 0.08 m did (vr.396 b45: the torso 0.072 m forward at a 0.08 m cap,
    /// master 0.038 m).</summary>
    public const float WalkLeanLimit = 0.045f;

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
    /// under <paramref name="walk"/>), so the lean only shrinks: a walk that starts upright stays upright (vr.396:
    /// the lean took the full 0.35 m, 28.6 degrees, before the first push, and the ease only began then).</summary>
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

/// <summary>Why a <see cref="StanceWalk"/> is not walking: the step warning, the stall fade and the
/// counters read it.</summary>
public enum StanceBlock
{
    None,

    /// <summary>A push made no headway (a wall, a friend): no rest is set, so the lean bends toward the head.</summary>
    Stalled,

    /// <summary><see cref="StanceWalk.MaxPushes"/> pushes left the body past <see cref="StanceWalk.Start"/>: the leftover
    /// becomes the rest, so the body stands upright on it. A leftover inside Start rests instead
    /// (<see cref="StanceWalk.Rested"/>).</summary>
    Exhausted,

    /// <summary>An impulse, a shove, a steady force with no baseline yet, a slide, or head tracking lost within
    /// <see cref="StanceWalk.Delay"/>: the walk waits.</summary>
    Suppressed,
}

/// <summary>
/// The stance hold's body point, paired with the debt. The debt and the pivot's drawn total are measured in the rig's
/// LateUpdate on that frame's drawn root, and the walk reads them a frame later, so the root that pairs with them is the
/// one read on the previous update: this update's already carries this frame's pieces. Pieces move the body under a
/// still view and a steady force moves body and view together, so neither is the view's move. The first call has no
/// earlier root and returns its own, with no drift.
/// </summary>
public sealed class StanceHoldBody
{
    Vector2 _root;
    Vector2 _drift;
    bool _have;

    /// <param name="rootNow">The drawn root read this update (level world, m).</param>
    /// <param name="drawn">The pivot's drawn total, from the last LateUpdate (level world, m).</param>
    /// <param name="w">The steady force's drift (level world, m/s).</param>
    /// <returns>The body's place for <see cref="StanceWalk.Update"/>'s <c>body</c>.</returns>
    public Vector2 Next(Vector2 rootNow, Vector2 drawn, Vector2 w, float dt)
    {
        if (!_have)
        {
            _root = rootNow;
            _have = true;
            return rootNow - drawn;
        }
        var body = _root - drawn - _drift;
        _drift += w * dt;
        _root = rootNow;
        return body;
    }
}

/// <summary>
/// Walks the body off the stance's debt (<see cref="BodyStance.NeckDebt"/>, world m) in real steps, the way a player
/// nudges the stick. Inside the band (<see cref="Start"/>) nothing moves the body. Past it, once the debt has held
/// still for <see cref="Delay"/> (a glance returns before the body moves) or at once past <see cref="AtOnce"/>, it
/// pushes toward where the body would come to rest (the debt less its coast: <see cref="CoastSeconds"/> of drag and the
/// game's eased input running down at <see cref="InputSlew"/>), never under <see cref="MinInput"/> (under 40 fps a
/// follow-up push asks only as much as its debt needs, <see cref="FollowUpMinInput"/> at least). A push holds for at
/// least <see cref="MinPush"/> so the game's gait steps the feet, and ends once the body would come to rest under the
/// view (or <see cref="HoldBand"/> past it, sooner). Then the walk settles until the body has been still for
/// <see cref="StillSeconds"/> (at most <see cref="SettleMax"/>) and judges the debt: within <see cref="HoldBand"/> the
/// walk is done and the leftover is the rest (<see cref="Rested"/> until the debt moves <see cref="Start"/> from it or
/// a push begins); past it the same walk pushes again without another delay (I3), and after <see cref="MaxPushes"/>
/// pushes a leftover inside Start rests too. A rest holds its debt only inside the band: past Start the body is owed
/// again after the delay, as for any debt (<see cref="Holds"/>, #425). A view that moves on during the settle restarts
/// its still time, so the walk is judged once the head holds too (#123; past <see cref="AtOnce"/> a new walk begins at
/// once); one still moving at <see cref="SettleMax"/> ends the walk, resting inside Start and waiting its delay past
/// it. A push with no headway stalls (<see cref="StanceBlock.Stalled"/>);
/// <see cref="MaxPushes"/> pushes that leave the body past Start exhaust the walk
/// (<see cref="StanceBlock.Exhausted"/>); either waits until the debt moves. The ground is never asked (#167). A push
/// within <see cref="SlideBound"/> reaches peers as a slide, one past it as a step (<see cref="PushStepped"/>, #50).
/// </summary>
public sealed class StanceWalk
{
    /// <summary>The band (m, world): the offset tolerated standing still, on flat ground and at edges (the user's
    /// decision). A debt past it walks, from a rest too (<see cref="Holds"/>); a settled walk is done only within
    /// <see cref="HoldBand"/>; a rest re-arms only once the debt moves this far from it. In two runs of the removed
    /// vr.313 probe (#169), one push of MinInput closed it to within HoldBand in 2 and 4 of 4 tries, run-to-run noise as
    /// wide as HoldBand, so it stays at the band: the walk takes a second push where one falls short.</summary>
    public float Start = 0.15f;

    /// <summary>The distance (m) a walk closes to (I3): a settle past it pushes again. Also how close the debt
    /// stays to where it settled to count as held still, how far the view may move in a settle before it counts as moving,
    /// and how far past the view a push may land before the gait minimum. A third of <see cref="Start"/>, clear of a
    /// still head's noise.</summary>
    public float HoldBand = 0.05f;

    /// <summary>A push aims to bring the body to rest this close (m) to the view.</summary>
    public float Stop = 0.03f;

    /// <summary>Most (m) a push walks the body on past its coast while its feet trail it. A body settles over its feet, so
    /// a push that slid it over planted feet sprang back onto them (run 15: follow-up and backward pushes closed to
    /// 0.04-0.07 m and came back 0.12-0.25 m, each time to the same spot); walking on gives the gait time to step them.
    /// A trace showed the spring-back follows the trail at the push's end, up to 0.19 m on 0.17 m (#52). In two runs of
    /// the removed vr.313 probe (#169) a MinInput push still sprang back 0.174 and 0.130 m, so the lead stays.</summary>
    public float FeetLead = 0.2f;

    /// <summary>Seconds a debt must hold still (the view within <see cref="HoldBand"/>: the debt's change plus the
    /// body's travel) before it is walked; also how long a walk waits after head tracking returns.</summary>
    public float Delay = 1.5f;

    /// <summary>A debt past this (m, world) is walked at once, even from a rest (<see cref="AtOnceFor"/>).</summary>
    public float AtOnce = 0.35f;

    /// <summary><see cref="AtOnce"/> for a lean limit of <paramref name="leanLimit"/> (world m): never inside
    /// <see cref="Start"/> plus <see cref="HoldBand"/>, so a lean limit set to its 0.15 floor does not walk a debt
    /// hovering in the band's noise at once.</summary>
    public float AtOnceFor(float leanLimit) => MathF.Max(leanLimit, Start + HoldBand);

    /// <summary>Largest push-start debt (world m) a push slides for peers (#50); the bound is min(SlideMax, AtOnce),
    /// about 0.35 m at the Auto scale's typical 1 and the default LeanLimit; past it, or past AtOnce, the push
    /// steps.</summary>
    public float SlideMax = 0.35f;

    /// <summary>The debt (m, world) past which a push steps for peers: <see cref="SlideMax"/> or <see cref="AtOnce"/>,
    /// whichever is smaller, so a debt the head forced past AtOnce always reads as a walk.</summary>
    public float SlideBound => MathF.Min(SlideMax, AtOnce);

    /// <summary>Distance past <see cref="Stop"/> (m) over which the request ramps to full.</summary>
    public float Ramp = 0.2f;

    /// <summary>Least request while pushing. The removed vr.313 probe (#169) lifted a foot 0.02 m from 0.3 of
    /// the stick; a floor of 0.5 applies, since a copy strides at full speed for a stepped push and the nearer the
    /// push to a full stride, the less its feet outrun its hip. Under 40 fps a follow-up push may ask less
    /// (<see cref="FollowUpMinInput"/>).</summary>
    public float MinInput = 0.5f;

    /// <summary>Least seconds a push holds its request, so the gait steps the feet (CharacterAnimations.cs:185-196
    /// damps the move input over 0.125 s; a shorter push slid the body over planted feet). In the removed vr.313 probe
    /// (#169), a push at MinInput lifted a foot within 0.10 s.</summary>
    public float MinPush = 0.1f;

    /// <summary>Least request of a follow-up push (the walk's second or later) under 40 fps: twice
    /// <see cref="GaitInput"/>, so the gait still steps the feet. There <see cref="MinPush"/> spans four frames or
    /// fewer and rounds up to 0.11-0.14 s, and a MinInput follow-up ran 0.03-0.06 m past the head (#197), so a
    /// follow-up asks only what carries its debt over those whole frames at <see cref="PushSpeed"/>, at least this
    /// and at most <see cref="MinInput"/>. From 40 fps it asks MinInput, as tuned in the headset.</summary>
    public float FollowUpMinInput = 0.25f;

    /// <summary>The body's level speed (m/s) at full move input (cf6aa3e vr.45: walks reached 2 m/s). A request u held
    /// T seconds carries the body PushSpeed x u x T in all, its coast included, which sizes a follow-up push (#197).</summary>
    public float PushSpeed = 2f;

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
    /// a walk that never ended) is judged anyway. Also how long a settle follows a moving view: a head slower than
    /// <see cref="HoldBand"/> a <see cref="StillSeconds"/> is judged as it moves, and one that fast goes 0.25 m in this
    /// time, so a step has stopped or left <see cref="Start"/> by then. One still moving inside it sways, and no push
    /// chases it.</summary>
    public float SettleMax = 1.5f;

    /// <summary>How fast (a second) the game eases its move input toward the stick: movementTurnSpeed
    /// (Character.cs:1379; set live, 20/s in a stance trace, not the decompiled field default of 2). An eased
    /// input u runs down for u / slew seconds after the request ends, still pushing, which adds v x u / (2 slew) to the
    /// coast: 0.025 s at full input. At that rate the game's eased input and the raw request the gait reads are a frame
    /// apart, so the walk sends its request as it is.</summary>
    public float InputSlew = 20f;

    /// <summary>A push is blocked once, for this many seconds, it neither closes <see cref="StallProgress"/> m more of
    /// the debt nor takes the body that much further from where the push began, on its way toward the view. A body in
    /// step with a walking head closes nothing and is not stuck (#344); one that rocks against a wall, or is dragged to
    /// and fro along it, gets no further.</summary>
    public float StallSeconds = 1.5f;

    public float StallProgress = 0.03f;

    /// <summary>Settled pushes in a row whose body walked less than <see cref="StallProgress"/> along the push that the
    /// walk still pushes again after: one, so a body that springs all the way back gets a second try and then stops
    /// shuffling for peers. The body's own travel, not the debt, which a head moving meanwhile also changes. A
    /// backstop: at <see cref="MaxPushes"/> 2 the push cap ends such a walk first.</summary>
    public int MaxFruitless = 1;

    /// <summary>Most pushes in one walk: a body that keeps swinging past the view, or a head that keeps drifting, stops
    /// shuffling for peers; a leftover these pushes did not bring within <see cref="HoldBand"/> becomes the rest
    /// (<see cref="Rested"/> inside <see cref="Start"/>, <see cref="StanceBlock.Exhausted"/> past it).
    /// The removed vr.313 probe (#169) closed the band in one push or two.</summary>
    public int MaxPushes = 2;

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

    RestPoint _rest = new() { Keepable = true };
    Vector2 _heldAt;
    Vector2 _heldTravel;
    Vector2 _bodyNow;
    Vector2 _heldBody;
    bool _bodyMode;
    float _heldFor;
    Vector2 _heading;
    float _best;
    Vector2 _walkedFrom;
    float _walkedMost;
    float _stallFor;
    int _fruitless;
    Vector2 _travel;
    Vector2 _step;
    float _headway;
    float _mostHeadway;
    float _pushFloor = float.NaN;
    float _frameSeconds = float.NaN;
    Vector2 _settleDebt;
    Vector2 _settleTravel;
    Vector2 _settleBody;
    float _settleSince;
    Vector2 _feet;
    Vector2 _feetStand;
    float _yaw;
    float _steppedYaw = float.NaN;
    bool _noLead;

    // A settle that is only waited out: no push follows it.
    bool _coasting;

    // A walk ended before its settle was judged.
    bool _cut;
    StanceBlock _blockedBy;
    float _trackedFor = float.PositiveInfinity;

    // The last rest point outlives a re-arm until a push, so a debt that only left and came back is the same rest (the
    // user's decision). A frame the body cannot be walked makes the point unkeepable.
    RestPoint _kept;

    // The debt moved Start off the point where the last walk ended (_kept.At), and no push, stick or climb came since, nor
    // a head that stood over the body for the delay (_overFor): that is the new place to measure from.
    bool _left;
    float _overFor;

    // Seconds a blocked walk's debt has been past AtOnce.
    float _pastFor;
    bool _walkRefused;

    // The step warning's debt speed (WarnToStep).
    Vector2 _warnLast;
    bool _warnHaveLast;
    float _debtSpeed;

    /// <summary>The current or last push's direction, in the frame of the debt, for the trace.</summary>
    public Vector2 Heading => _heading;

    /// <summary>The heading (degrees) the gait last stepped the feet at, for the trace.</summary>
    public float SteppedYaw => _steppedYaw;

    /// <summary>The walk's phase this update.</summary>
    public StanceWalkPhase State { get; private set; }

    /// <summary>The last walk stalled or was exhausted (<see cref="Reason"/>); it waits for the debt to change.</summary>
    public bool Blocked { get; private set; }

    /// <summary>The last walk ended within <see cref="HoldBand"/>, or inside <see cref="Start"/> after
    /// <see cref="MaxPushes"/> pushes, with its leftover as the rest, or the walk rests on a refused chord
    /// (<see cref="Refused"/>); the next waits for the debt to move, or to pass <see cref="Start"/>
    /// (<see cref="Holds"/>). The rest point outlives its re-arm until a push: a debt that comes back within
    /// <see cref="HoldBand"/> of it rests again, unless a frame the body could not be walked came between. A push clears
    /// it, so a stalled or exhausted push is only <see cref="Blocked"/> (#191).</summary>
    public bool Rested { get; private set; }

    /// <summary>The last walk rested within <see cref="HoldBand"/> (I3): a rest after <see cref="MaxPushes"/>
    /// pushes that fell short is <see cref="Rested"/> but not closed, and its body stands up to <see cref="Start"/>
    /// off the view.</summary>
    public bool Closed => Rested && _rest.Closed;

    /// <summary>The rest holds this debt, however long it stays: a walk's own leftover inside <see cref="Start"/>, and a
    /// refused chord's rest anywhere (its point stands over an edge, vr.307). A leftover's debt past Start is owed a
    /// step after <see cref="Delay"/> like any other (#425: held by the rest until it was Start off the rest point, a
    /// head that moved on 0.13 m from a 0.114 m rest stood 0.24 m from its body for good). The rest still keeps its
    /// point until that walk's push, so a head that comes back inside the band is on its rest again.</summary>
    public bool Holds(Vector2 debt) => Rested && (_rest.Refusal || !(debt.Length() > Start));

    /// <summary>A walk gave up with the body further from the view (<paramref name="owed"/>, m) than the lean's
    /// <paramref name="limit"/>: the view has to come to the body. Pushes that ran out inside the limit did bring the
    /// body near enough, and a head that moves on from there walks again <see cref="Start"/> off that point: only one
    /// that stays past the at-once distance for <see cref="Delay"/> before that is stuck (#384, a step that gave up at 0.228 m blacked out the view
    /// and placed it on the body as the player stood up).</summary>
    public bool StuckPast(float limit, float owed) =>
        Blocked
        && owed > limit
        && (_blockedBy != StanceBlock.Exhausted || _rest.At.Length() > limit || _pastFor >= Delay);

    /// <summary>The debt is one the walk steps under once it has held for <see cref="Delay"/>: past <see cref="Start"/>,
    /// or inside it where the head moved <see cref="Start"/> off the point the last walk ended on. A lean whose step fell
    /// 0.14 m short ended 0.14 m off the other way as the player stood up, and bent the body 15 degrees for as long as
    /// they stood (#384): that is a head that went somewhere, not one held in the band.</summary>
    public bool Owes(Vector2 debt) =>
        debt.Length() > Start || _left && debt.Length() > HoldBand && FromLeft(debt) > Start;

    float FromLeft(Vector2 debt) => Vector2.Distance(debt, _kept.At);

    /// <summary>This update a walk rested or was exhausted: the stance sets its rest offset to the leftover.</summary>
    public bool RestedThisUpdate { get; private set; }

    /// <summary>Why the walk is not walking this update: suppressed now, else how the last walk gave up.</summary>
    public StanceBlock Reason { get; private set; }

    /// <summary>Where the debt comes to rest (m, the debt's frame) if the request ends now: the debt less the body's
    /// coast, and the feet's pull back during a push. The debt itself when idle. A placement mid-walk lands here.</summary>
    public Vector2 PredictedRest { get; private set; }

    /// <summary>How far (m) the debt still is from the step: <see cref="Start"/> less the debt, or after a rest or a
    /// block less its distance from where it rested, as the walk arms. Zero or less once past it. The step warning
    /// reads it. A rest's debt past the band (<see cref="Holds"/>) is stepped once it has held still for
    /// <see cref="Delay"/>, which a head swaying on its rest never does: it reads from the rest point until the hold is
    /// within <see cref="RestWarnLead"/> of the delay, and as past the step from there (#425: read as past it from the
    /// first frame past the band, a 0.04 m sway about a 0.13 m rest ticked 7 times every 3 s for no step).</summary>
    public float ToStep { get; private set; }

    /// <summary>Seconds before the step of a rest's debt past the band from which <see cref="ToStep"/> reads it as
    /// owed: <see cref="StepWarn.Dwell"/> and three ticks at the pace the warning holds past the step's distance
    /// (<see cref="StepWarn.Interval"/> of 1), the last 0.3 s of what any delayed step gets. A hold shorter than the
    /// rest of <see cref="Delay"/>, two thirds of it, reads as on the rest.</summary>
    public const float RestWarnLead = 0.5f;

    /// <summary>Debt speed (m/s, smoothed over <see cref="WarnSpeedSeconds"/>) past which the head is still moving: it
    /// waits out no <see cref="Delay"/>, so only the at-once step can come (<see cref="WarnToStep"/>).</summary>
    public const float WarnMoveSpeed = 0.2f;

    const float WarnSpeedSeconds = 0.1f;

    /// <summary>The distance (m) the step warning reads: <see cref="ToStep"/> while the head holds, and while the debt
    /// moves faster than <see cref="WarnMoveSpeed"/> the distance to the at-once step (<see cref="AtOnce"/>), never
    /// less than ToStep; infinite when no step can come at once (a block, a refusal's rest). The user's rule: no
    /// false-positive ticks. vr.301: a 0.6 m step at 0.6 m/s off a 0.132 m rest ticked 5 times
    /// for the delayed step, which a moving head never meets.</summary>
    public float WarnToStep { get; private set; }

    /// <summary>The body's travel is the walk's: pushing, or settling from a push.</summary>
    public bool Walking => State != StanceWalkPhase.Idle;

    /// <summary>Pushes in this walk (the last one's, once idle).</summary>
    public int Pushes { get; private set; }

    /// <summary>Seconds in the current phase.</summary>
    public float PhaseSeconds { get; private set; }

    /// <summary>Seconds the debt has held on the view since the head came to rest (traced: a creep that restarts it
    /// walks late).</summary>
    public float HeldSeconds => _heldFor;

    /// <summary>The view's move (m) since the hold began, the debt's change plus the body's travel, as the hold last
    /// tested it against <see cref="HoldBand"/>: for the hold-restart trace (vr.54). With a body point the body's part
    /// is that point's change (<see cref="HeldTravel"/>).</summary>
    public Vector2 HeldDrift { get; private set; }

    /// <summary>The body's travel (m) since the hold began, the part of <see cref="HeldDrift"/> the body made, as the
    /// hold last tested it, before a restart zeroes it, for the hold-restart trace. With a body point it is that point's
    /// change, not the velocity's integral: vr.54 restarted on "path drift 0.050"
    /// with the drawn root under 4 mm and the debt under 2 mm, and 0.022 m of the head's last travel latched.</summary>
    public Vector2 HeldTravel { get; private set; }

    /// <summary>True on the update the hold re-anchored because the debt moved faster than <see cref="WarnMoveSpeed"/>
    /// (the head still moving), for the restart trace.</summary>
    public bool HeldMoving { get; private set; }

    /// <summary>The debt's smoothed speed (m/s), the one the step warning and the hold's speed rule read.</summary>
    public float DebtSpeed => _debtSpeed;

    /// <summary>The last walk ended with no rest and the debt past <see cref="Start"/>, which waits its own delay: the
    /// view was still moving at <see cref="SettleMax"/>, or had moved on with no push left. For the trace; cleared when
    /// the walk next changes phase or is halted.</summary>
    public bool MovedOn { get; private set; }

    /// <summary>Times the current or last settle restarted its still time because the view moved more than
    /// <see cref="HoldBand"/> (#123).</summary>
    public int SettleAnchors { get; private set; }

    /// <summary>The debt's change (m) since the push ended or the settle last re-anchored, as the settle last read
    /// it: the first of the two terms the head-moved test sums, for the trace.</summary>
    public Vector2 SettleDebtChange { get; private set; }

    /// <summary>The body's travel (m) over the same time by its velocity's integral, which the test reads only without
    /// a body point.</summary>
    public Vector2 SettleBody { get; private set; }

    /// <summary>The body point's change (m) over the same time, NaN without a body point: the term the test reads. At
    /// 12 fps the integral read a head move of over 0.05 m where the root and the debt together moved 0.01 m, and ended
    /// a settle under a still head (#123).</summary>
    public Vector2 SettleBodyPoint { get; private set; }

    /// <summary>The view's own travel (m) over the same time, as the head-moved test saw it.</summary>
    public Vector2 SettleView => SettleDebtChange + (_bodyMode ? SettleBodyPoint : SettleBody);

    /// <summary>The current or last push reached peers as a step: it began past <see cref="SlideBound"/>, or its debt
    /// passed it mid-push, or it followed a walking head further than its own debt and <see cref="FeetLead"/> (one way,
    /// so the sent bits never flicker). It stays set after the push ends, until the next push begins, so a reader sees
    /// each push's final value.</summary>
    public bool PushStepped { get; private set; }

    /// <summary>A push runs that peers should see as a slide: its input stays out of the character sync (#50).</summary>
    public bool Slides => State == StanceWalkPhase.Push && !PushStepped;

    /// <summary>Debt (m) when the current or last push began.</summary>
    public float PushFrom { get; private set; }

    /// <summary>Closest the debt came (m) during the current or last push and its settle.</summary>
    public float Closest { get; private set; }

    /// <param name="debt">What is owed, world-heading x, z (m): a fixed frame, so a snap or smooth turn mid-walk leaves the
    /// walk's heading valid.</param>
    /// <param name="velocity">The body's level velocity, in the frame of <paramref name="debt"/> (m/s).</param>
    /// <param name="eased">The game's eased move input, length 0..1 (worldMovementInput_Lerp).</param>
    /// <param name="canWalk">The body may be walked: grounded, conscious, not climbing or carried, the stick idle.</param>
    /// <param name="feet">The feet's level midpoint less the body's point, in the frame of <paramref name="debt"/> (m);
    /// zero when unknown. Only its change from their stand counts.</param>
    /// <param name="yaw">The body's heading in that frame (degrees, 0 along +y, 90 along +x).</param>
    /// <param name="suppressed">Something outside moves the body (an impulse, a shove, a steady force with no
    /// baseline yet, a slide): the walk waits (<see cref="StanceBlock.Suppressed"/>).</param>
    /// <param name="tracked">The head is tracked: while it is not, and for <see cref="Delay"/> after it returns, the
    /// walk waits, so a head that jumps back is no step.</param>
    /// <param name="body">The body's place for the hold, level and in the debt's frame (m), from
    /// <see cref="StanceHoldBody.Next"/>. Null integrates <paramref name="velocity"/> and keeps the hold as it was.</param>
    /// <param name="stays">A body that cannot be walked still stands, or falls, by itself (a drop off an edge, an open
    /// menu): the step that cuts short is judged after. Else the stick, a climb or a warp takes it elsewhere.</param>
    /// <returns>Requested move input in the frame of <paramref name="debt"/>, length 0..1.</returns>
    public Vector2 Update(
        Vector2 debt,
        Vector2 velocity,
        float eased,
        bool canWalk,
        float dt,
        Vector2 feet = default,
        float yaw = 0f,
        bool suppressed = false,
        bool tracked = true,
        Vector2? body = null,
        bool stays = false
    )
    {
        float dist = debt.Length();
        _bodyMode = body.HasValue;
        // Before the halt below returns: the trace reads it after every update.
        HeldMoving = false;
        if (body.HasValue)
            _bodyNow = body.Value;
        _feet = feet;
        _yaw = yaw;
        RestedThisUpdate = false;
        PredictedRest = debt;
        // Smoothed frame time for the follow-up floor: one jittered frame at a push's start does not flip it (#197).
        _frameSeconds = float.IsNaN(_frameSeconds)
            ? dt
            : _frameSeconds + (dt - _frameSeconds) * 0.2f;
        if (_walkRefused)
        {
            // The debt carries the refused chord, and a walk that went on would walk it, at once past AtOnce. Before the
            // halt below, so a frame the body cannot be walked does not drop it.
            _walkRefused = false;
            if (State != StanceWalkPhase.Idle)
            {
                Rest(debt, closed: false);
                _rest.Refusal = true;
            }
        }
        _trackedFor = tracked ? _trackedFor + dt : 0f;
        // The wait after tracking returns holds no push but keeps the hold: a debt held through it walks at its end.
        bool waiting = _trackedFor < Delay;
        // The gait has stepped the feet at this heading; a body that cannot be walked (the stick, a landing) gets new ones.
        if (float.IsNaN(_steppedYaw) || !canWalk || eased > GaitInput)
            _steppedYaw = yaw;
        // A head that left a rest past Start and came back to it before any push rests there again (the user's
        // decision: no false step warning; vr.45 -> vr.45b, a returned 0.102 m
        // leftover ticked). The stance's rest offset is unchanged, so RestedThisUpdate stays false.
        if (_kept.Keepable && canWalk && Vector2.Distance(debt, _kept.At) <= HoldBand)
        {
            Rested = true;
            _rest.Closed = _kept.Closed;
            _rest.At = _kept.At;
            _rest.Refusal = _kept.Refusal;
            ForgetKept();
        }
        // The hold as the last update left it: the warning starts a frame late at most.
        bool onRest = Rested && (Holds(debt) || _heldFor < Delay - RestWarnLead);
        ToStep =
            Start
            - (
                Blocked || onRest ? Vector2.Distance(debt, _rest.At)
                : _left && dist > HoldBand ? MathF.Max(dist, FromLeft(debt))
                : dist
            );
        float moved = _warnHaveLast && dt > 0f ? Vector2.Distance(debt, _warnLast) / dt : 0f;
        _debtSpeed += (moved - _debtSpeed) * ExpSmooth.Factor(1f / WarnSpeedSeconds, dt);
        _warnLast = debt;
        _warnHaveLast = true;
        // The at-once step reads as the Idle case below does: a block or a refusal's rest is never walked at once.
        float atOnceFrom =
            Blocked || Rested && _rest.Refusal ? float.NaN
            : _kept.Refusal ? Vector2.Distance(debt, _kept.At)
            : dist;
        WarnToStep =
            _debtSpeed > WarnMoveSpeed
                ? MathF.Max(
                    ToStep,
                    float.IsNaN(atOnceFrom) ? float.PositiveInfinity : AtOnce - atOnceFrom
                )
                : ToStep;
        Reason =
            canWalk && (suppressed || waiting) ? StanceBlock.Suppressed
            : Blocked ? _blockedBy
            : StanceBlock.None;
        if (!canWalk || suppressed)
        {
            // A moment the body can't be walked (a push, the stick, a mantle, lost tracking) keeps a rested leftover
            // the lean's: only a debt that moves past Start, or Reset, gives it back to the walk. A push coasts out.
            if (!canWalk)
            {
                // The stick or a climb moves the body, so neither a kept point nor the current rest point marks where it
                // stood any longer (the user's rule: stick movement brings the body back under the head). An outside
                // force (suppressed) and a fall move body and view together, and a menu moves nothing: the point stays.
                if (!stays)
                {
                    ForgetKept();
                    _rest.Keepable = false;
                }
                WarnToStep = ToStep;
            }
            _cut = (canWalk || stays) && (_cut || Walking);
            Halt();
            return Vector2.Zero;
        }
        // The delay runs from when the debt is owed: time inside the band does not count, or the first few cm past it
        // read as held (vr.45: a debt walked 0.36 s before the lean's hold began).
        // Held on the view: a creeping body moves the debt with the head still (run 23: runaways walked only at AtOnce).
        // The body's travel from its paired point (StanceHoldBody): a standing ragdoll's velocity integral drifts, its
        // drawn root does not. A head still moving re-anchors, so the delay starts when it comes to rest.
        // shortcut: a null body (Core tests only; LocomotionInput always passes HoldBody.Next) integrates the velocity
        // and skips the speed re-anchor, so those tests do not cover the product's hold; move them onto a body point
        // when the hold rule next changes.
        _heldTravel = _bodyMode ? _bodyNow - _heldBody : _heldTravel + _step;
        HeldDrift = debt - _heldAt + _heldTravel;
        HeldTravel = _heldTravel;
        HeldMoving = _bodyMode && State == StanceWalkPhase.Idle && _debtSpeed > WarnMoveSpeed;
        if (!Owes(debt) || HeldDrift.Length() > HoldBand || HeldMoving)
            HoldFrom(debt);
        else
            _heldFor += dt;
        // A debt that moved Start off a leftover is a new debt, which waits its own delay: the old held spot may still
        // read as held (vr.273: a push fired on a moving debt and ended 0.09 s later).
        if ((Blocked || Rested) && Vector2.Distance(debt, _rest.At) > Start)
        {
            // Only a rest is kept to rest again; a refused block keeps its point for the at-once test too.
            _kept.Keepable = Rested && _rest.Keepable;
            _kept.At = _rest.At;
            _kept.Closed = _rest.Closed;
            _kept.Refusal = _rest.Refusal && _rest.Keepable;
            // A refused chord's point stands over an edge: inside the band nothing walks toward it.
            _left = _rest.Keepable && !_rest.Refusal;
            _rest.Refusal = false;
            _rest.Keepable = true;
            Blocked = Rested = false;
            if (!waiting)
                Reason = StanceBlock.None;
            HoldFrom(debt);
        }
        _pastFor = Blocked && dist > AtOnce ? _pastFor + dt : 0f;
        _overFor = _left && dist <= HoldBand ? _overFor + dt : 0f;
        if (_overFor >= Delay)
            ForgetKept();
        if (waiting)
        {
            // A push under way coasts out, as at a stall.
            _cut |= Walking;
            Enter(StanceWalkPhase.Idle);
            _step = velocity * dt;
            return Vector2.Zero;
        }
        if (_cut && dist <= AtOnce)
            CoastOut();
        _cut = false;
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
                // A refusal's rest can be past AtOnce by itself, so it is never walked at once. After it re-arms, the
                // at-once step reads from its point until a push (a 0.37 m refused chord and a 0.15 m lean would have
                // walked at once). A walk's own rest holds only a debt inside Start (#425).
                float fromRest = _kept.Refusal ? Vector2.Distance(debt, _kept.At) : dist;
                if (
                    !Blocked
                    && !Holds(debt)
                    && (dist > Start && fromRest > AtOnce || Owes(debt) && HeldLongEnough)
                )
                    return BeginWalk(debt, velocity, eased, dt);
                return Vector2.Zero;
            case StanceWalkPhase.Settle:
                // A placement jumps the debt a frame after it coasts the walk out: the view is measured from there.
                if (float.IsNaN(_settleSince))
                    AnchorSettle(debt);
                _stallFor = velocity.Length() < StillSpeed ? _stallFor + dt : 0f;
                PredictedRest = debt - velocity * Coast(eased, dt);
                SettleDebtChange = debt - _settleDebt;
                SettleBody = _travel - _settleTravel;
                SettleBodyPoint = _bodyMode ? _bodyNow - _settleBody : new Vector2(float.NaN);
                FeetBehind = FeetTrail();
                Headway = _headway;
                SpringBack = _mostHeadway - _headway;
                if (dist <= AtOnce || _coasting && SettleAnchors == 0)
                {
                    if (SettleView.Length() > HoldBand)
                    {
                        // The head moved on, not the body back: the walk is judged once it holds too (#123: ended
                        // here, a step left 0.09-0.145 m inside Start that nothing walked). One that never holds is let
                        // go at the max, with no push after it: inside Start the leftover rests, so nothing warns of it.
                        if (PhaseSeconds >= SettleMax)
                            return dist <= Start ? Rest(debt, closed: false) : MoveOn(debt);
                        AnchorSettle(debt);
                        SettleAnchors++;
                        _stallFor = 0f;
                        return Vector2.Zero;
                    }
                    // A body still moving at the max isn't judged yet, or its rest is read in passing (run Z-3 t122.91:
                    // 0.093 m rested at -0.153 m/s went on to 0.167 m, a 14.9 degree lean). Nor is a view that has not
                    // held its still time since it last moved.
                    if (
                        _stallFor < StillSeconds
                        && PhaseSeconds
                            < MathF.Max(
                                SettleMax + (velocity.Length() >= 2f * StillSpeed ? 1f : 0f),
                                _settleSince + StillSeconds
                            )
                    )
                        return Vector2.Zero;
                    // A walk closes to HoldBand (I3); a leftover past it falls through to the same walk's next
                    // push, up to MaxPushes. A body still creeping back over its feet is not a new debt to walk.
                    if (dist <= HoldBand)
                        return Rest(debt, closed: true);
                }
                else if (SettleAnchors > 0)
                    // A head that walked on past AtOnce is a new walk, or a long room walk would run out of pushes.
                    return BeginWalk(debt, velocity, eased, dt);
                _fruitless = _headway < StallProgress ? _fruitless + 1 : 0;
                if (_coasting || _fruitless > MaxFruitless || Pushes >= MaxPushes)
                {
                    // Out of tries: the leftover is the rest, and the body stands upright on it. Inside Start it is a
                    // rest like a closed walk's, so the step warning, the at-once step and the stall fade read it as one
                    // (in the removed vr.313 probe (#169), one push reached HoldBand in 2-4 of 4 tries); past Start the
                    // walk is exhausted.
                    if (dist <= Start)
                        return Rest(debt, closed: false);
                    // Not what these pushes left, but where the head went since or where the walk was cut: it waits its
                    // own delay.
                    if (_coasting || SettleAnchors > 0)
                        return MoveOn(debt);
                    Block(debt, StanceBlock.Exhausted);
                    RestedThisUpdate = true;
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
    /// keeps the body under the head), so no turn shortens it.</summary>
    bool HeldLongEnough => _heldFor >= Delay;

    /// <summary>Seconds of the body's speed it still travels once the request ends: the drag's coast, the game's eased
    /// input running down, and the frame the debt is old by.</summary>
    float Coast(float eased, float dt) =>
        CoastSeconds + eased / (2f * MathF.Max(InputSlew, 0.1f)) + dt;

    void HoldFrom(Vector2 debt)
    {
        _heldAt = debt;
        _heldBody = _bodyNow;
        _heldTravel = Vector2.Zero;
        _heldFor = 0f;
    }

    /// <summary>The feet's stand in body axes. They last stood for the heading they stepped at: a turn swings the body
    /// over them, so after a smooth 180 they read about 0.14 m off their rest (the mass centre 0.07 m ahead of the hip)
    /// with no trail to see (run 21, vr.300: 0 at each push's end, -0.12 m after each settle, 0.12-0.14 m of spring-back).</summary>
    void ReadStand() => _feetStand = YawMath.Rotate(_feet, -_steppedYaw);

    /// <summary>How far the feet trail where they would stand at the body's heading, along the push (m).</summary>
    float FeetTrail() => -Vector2.Dot(_feet - YawMath.Rotate(_feetStand, _yaw), _heading);

    /// <summary>The settle measures the view's travel from here (<see cref="SettleView"/>).</summary>
    void AnchorSettle(Vector2 debt)
    {
        _settleDebt = debt;
        _settleTravel = _travel;
        _settleBody = _bodyNow;
        _settleSince = PhaseSeconds;
    }

    /// <summary>Ends a settle unjudged: the head's new debt waits its own delay.</summary>
    Vector2 MoveOn(Vector2 debt)
    {
        Enter(StanceWalkPhase.Idle);
        MovedOn = true;
        HoldFrom(debt);
        return Vector2.Zero;
    }

    Vector2 BeginWalk(Vector2 debt, Vector2 velocity, float eased, float dt)
    {
        _fruitless = 0;
        Pushes = 0;
        // The feet as the walk starts, not before: a stand read in world axes goes stale through a turn, and
        // the lead clamped to 0 (run 20, vr.300: pushes kept nothing, on the same debt, until blocked).
        ReadStand();
        return BeginPush(debt, velocity, eased, dt);
    }

    Vector2 BeginPush(Vector2 debt, Vector2 velocity, float eased, float dt)
    {
        float dist = debt.Length();
        Enter(StanceWalkPhase.Push);
        ForgetKept();
        // A settle that kept its place shows these feet pull nothing back: walking on for them only overshoots again.
        _noLead = Pushes > 0 && SpringBack < NoLeadSpringBack;
        Pushes++;
        _rest.Closed = false;
        // A push leaves the rest: a stall or exhaustion is then only blocked, and the re-arm keeps no point (#191).
        Rested = false;
        PushFrom = Closest = _best = dist;
        PushStepped = dist > SlideBound;
        _stallFor = 0f;
        _heading = debt / dist;
        _travel = Vector2.Zero;
        _headway = _mostHeadway = 0f;
        _walkedFrom = _bodyMode ? _bodyNow : _travel;
        _walkedMost = 0f;
        _pushFloor = float.NaN;
        return Pushing(debt, velocity, eased, dt);
    }

    Vector2 Pushing(Vector2 debt, Vector2 velocity, float eased, float dt)
    {
        float dist = debt.Length();
        // Where the body stops if the request ends now; the debt is a frame old (the rig measures it in LateUpdate).
        var rest = debt - velocity * Coast(eased, dt);
        // The body settles over its feet: feet trailing it pull it back after the coast, so walk on (FeetLead at most).
        FeetBehind = FeetTrail();
        if (!_noLead)
            rest += _heading * Math.Clamp(FeetBehind, 0f, FeetLead);
        PredictedRest = rest;
        float restDist = rest.Length();
        float along = Vector2.Dot(rest, _heading);
        // Done once the body would come to rest under the view, but not before the gait has stepped; before that only
        // once it would rest HoldBand past the view (ending at Stop past gave small debts pushes that never stepped).
        if (along < -HoldBand || PhaseSeconds >= MinPush && (along <= 0f || restDist <= Stop))
        {
            PushSeconds = PhaseSeconds;
            Enter(StanceWalkPhase.Settle);
            SettleAnchors = 0;
            AnchorSettle(debt);
            return Vector2.Zero;
        }
        // How far the body is from where the push began, not its way along the debt: that turns with a head pacing
        // along a wall, and the same ground would count on every pass.
        var way = (_bodyMode ? _bodyNow : _travel) - _walkedFrom;
        float walked = Vector2.Dot(way, debt) > 0f ? way.Length() : 0f;
        if (dist < _best - StallProgress || walked > _walkedMost + StallProgress)
        {
            _best = MathF.Min(_best, dist);
            _walkedMost = MathF.Max(_walkedMost, walked);
            _stallFor = 0f;
        }
        else if ((_stallFor += dt) >= StallSeconds)
        {
            Block(debt, StanceBlock.Stalled);
            return Vector2.Zero;
        }
        // After the returns above: the switch only happens on a frame that still sends a request. A push past its own
        // debt and the feet's lead follows a walking head: a walk, not the few centimetres peers see slide (#50).
        if (dist > SlideBound || _walkedMost > PushFrom + FeetLead)
            PushStepped = true;
        // Set once, on the push's first update, before the feet trail. Under 40 fps MinPush rounds up to whole frames
        // (0.11-0.14 s), so a follow-up asks only what carries its debt over them (#197); faster, MinInput as tuned.
        // The smoothed frame time, so one short or long frame does not pick the floor.
        if (float.IsNaN(_pushFloor))
        {
            _pushFloor = MinInput;
            float frame = _frameSeconds;
            if (Pushes > 1 && frame > MinPush / 4f)
            {
                float hold = MathF.Ceiling(MinPush / frame - 1e-3f) * frame;
                _pushFloor = Math.Clamp(
                    restDist / MathF.Max(PushSpeed * hold, 1e-4f),
                    FollowUpMinInput,
                    MinInput
                );
            }
        }
        var dir = along > 0f && restDist > Stop ? rest / restDist : _heading;
        float amount = Ramp > 0f ? (restDist - Stop) / Ramp : 1f;
        return dir * Math.Clamp(amount, _pushFloor, 1f);
    }

    void Enter(StanceWalkPhase phase)
    {
        State = phase;
        PhaseSeconds = 0f;
        _stallFor = 0f;
        _coasting = false;
        MovedOn = false;
    }

    Vector2 Rest(Vector2 debt, bool closed)
    {
        Rested = RestedThisUpdate = true;
        _rest.Closed = closed;
        _rest.At = debt;
        ForgetPoints();
        Enter(StanceWalkPhase.Idle);
        return Vector2.Zero;
    }

    void Block(Vector2 debt, StanceBlock reason)
    {
        Blocked = true;
        Reason = _blockedBy = reason;
        _rest.At = debt;
        ForgetPoints();
        Enter(StanceWalkPhase.Idle);
    }

    /// <summary>A rest or block point: where it is, whether its walk closed, whether a refused chord set it, and
    /// whether it may be kept to rest again (on <c>_kept</c>: it is kept).</summary>
    struct RestPoint
    {
        internal Vector2 At;
        internal bool Closed;
        internal bool Refusal;
        internal bool Keepable;
    }

    void ForgetKept() => _kept.Keepable = _kept.Refusal = _left = false;

    void ForgetPoints()
    {
        ForgetKept();
        _rest.Refusal = false;
        _rest.Keepable = true;
    }

    /// <summary>Forget the walk (the body cannot be walked, or the view was placed again).</summary>
    public void Reset()
    {
        Halt();
        Blocked = Rested = false;
        Reason = StanceBlock.None;
        ForgetPoints();
        _walkRefused = false;
        _cut = false;
        _warnHaveLast = false;
        _debtSpeed = 0f;
    }

    /// <summary>
    /// A pivot chord (m, the debt's frame) the ledge guard or the sweep turned down is no step: the body cannot stand
    /// where the turn would have put it. Idle, the walk rests on the chord, as the lean does, and re-arms only once the
    /// debt moves <see cref="Start"/> off that point (vr.307: a refused 0.196 m chord walked toward the edge after
    /// <see cref="Delay"/>). A second refusal adds to the current rest point, or to the kept one, so the first chord's
    /// point is never lost. In a settle (pieces land there, AvatarPatches <c>Pivot.Queue.Step</c>) the next update ends
    /// the walk as a rest on the whole debt. A push holds its pieces, but a refusal reaches the walk a frame after it
    /// landed, when an idle walk or a settle may have begun a push: that push ends the same way, or it would walk the
    /// chord toward the ledge. A refused point that the stick, the air or a climb moved before its re-arm is not kept.
    /// Sets no <see cref="RestedThisUpdate"/>: the stance's rest already adds the chord itself.
    /// </summary>
    public void Refused(Vector2 chord)
    {
        if (!(chord.LengthSquared() > 0f))
            return;
        if (State != StanceWalkPhase.Idle)
        {
            _walkRefused = true;
            return;
        }
        if (!(Blocked || Rested))
            _rest.Keepable = true;
        _rest.At =
            (
                Blocked || Rested ? _rest.At
                : _kept.Keepable || _kept.Refusal ? _kept.At
                : Vector2.Zero
            ) + chord;
        if (!Blocked)
        {
            Rested = true;
            _rest.Closed = false;
        }
        _rest.Refusal = true;
        ForgetKept();
    }

    /// <summary>
    /// A placement put the view on <see cref="PredictedRest"/>: a push ends now and its coast stays the walk's
    /// own travel (<see cref="Walking"/>) until the body is still, so the absorb takes the rest of the walk; then what it
    /// left rests inside <see cref="Start"/> (#384: 0.125 m bent the body 19 degrees until the next stick walk), and past
    /// it waits its own delay. With no walk running it resets at once.
    /// </summary>
    public void Placed()
    {
        if (!Walking)
        {
            Reset();
            return;
        }
        CoastOut();
    }

    /// <summary>Settles with no push to follow.</summary>
    void CoastOut()
    {
        Enter(StanceWalkPhase.Settle);
        SettleAnchors = 0;
        _settleSince = float.NaN;
        _coasting = true;
    }

    void Halt()
    {
        Enter(StanceWalkPhase.Idle);
        _heldFor = 0f;
    }

    /// <summary>
    /// A rig turn of <paramref name="degrees"/> before this update's debt: the debt's kept part turns with each rig turn
    /// (<see cref="BodyStance.TurnRest"/>), so the walk's references (the settle's, the held spot, the
    /// rest) turn the same way and a snap is never a head move (vr.300: a snap mid-settle read
    /// as "the head moved on"). Each reference is a view spot: its debt from where the body stands now turns, the body's
    /// travel since stays in the world. With a <paramref name="body"/> the settle's and the held spot turn about the
    /// body point the coming update will pass.
    /// </summary>
    public void Turn(float degrees, Vector2? body = null)
    {
        if (!(MathF.Abs(degrees) >= 1e-4f))
            return;
        // The travel the next update adds before it compares (the debt is a frame old, so _step counts then).
        bool point = _bodyMode && body.HasValue;
        var settled = point ? body.Value - _settleBody : _travel + _step - _settleTravel;
        _settleDebt = TurnLevel(_settleDebt - settled, degrees, Start) + settled;
        var held = point ? body.Value - _heldBody : _heldTravel + _step;
        _heldAt = TurnLevel(_heldAt - held, degrees, Start) + held;
        _rest.At = TurnLevel(_rest.At, degrees, Start);
        _kept.At = TurnLevel(_kept.At, degrees, Start);
        _warnLast = TurnLevel(_warnLast, degrees, Start);
    }

    static Vector2 TurnLevel(Vector2 v, float deg, float start)
    {
        var r = BodyStance.TurnRest(new Vector3(v.X, 0f, v.Y), deg, start);
        return new Vector2(r.X, r.Z);
    }
}

/// <summary>
/// The suppressed walk's notice (no silent failure): a debt past the band that has waited the walk's delay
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
/// outside force), and the body's shift under the head's own turn or look down, or under PeakXR's lean while it moves,
/// with the creep a large one or the end of a stick walk leaves.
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
    /// What of the body's own-motion <paramref name="travel"/> the absorb takes. With no measured steady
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
    /// <param name="leaning">The view hold is carrying a lean in motion: a moving look that reached
    /// <see cref="SettleTurnDegrees"/>, since the body's slip under PeakXR's bend is PeakXR's travel (I1 vr.45 "other by
    /// view hold: lean"). Also while a stick walk coasts to its stop, for the settling that follows it (#380).</param>
    /// <returns>This update's body travel is PeakXR's own.</returns>
    public bool Update(
        bool walking,
        float levelSpeed,
        Vector2 look,
        bool outside,
        float dt,
        bool held = false,
        float? heading = null,
        bool gaveUp = false,
        bool leaning = false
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
            float yaw = LookMath.WrapDegrees(look.X - _look.X);
            float moved = new Vector2(yaw, look.Y - _look.Y).Length();
            float bodyTurned = MathF.Abs(BodySlotLayout.DeltaAngle(_facing, facing));
            if (leaning || MathF.Max(moved, bodyTurned) / dt > LookRate)
            {
                if (_poseFor <= 0f)
                {
                    _turnFrom = _look;
                    _facingFrom = _facing;
                }
                _poseFor = PoseSeconds;
                _turned = MathF.Max(
                    MathF.Max(_turned, leaning ? SettleTurnDegrees : 0f),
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
