using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Pass rules of the VR self-test steps. Nobody looks into the headset during that run, so "the menu is in
/// front of you" has to be decided from poses alone.
/// </summary>
public static class SelfTestChecks
{
    public const float MinPanelDistance = 0.5f;
    public const float MaxPanelDistance = 4f;
    public const float MaxPanelAngle = 60f;

    /// <summary>
    /// A panel is readable when it is 0.5 to 4 m from the head and under 60 degrees off the view direction.
    /// </summary>
    public static bool InFront(
        Vector3 head,
        Vector3 forward,
        Vector3 panel,
        out float distance,
        out float angle
    )
    {
        var to = panel - head;
        distance = to.Length();
        angle = 180f;
        if (distance < 1e-4f || forward.LengthSquared() < 1e-8f)
            return false;
        float cos = Vector3.Dot(to / distance, Vector3.Normalize(forward));
        angle = MathF.Acos(Math.Clamp(cos, -1f, 1f)) * 180f / MathF.PI;
        return distance >= MinPanelDistance
            && distance <= MaxPanelDistance
            && angle < MaxPanelAngle;
    }

    /// <summary>Farthest the VR eye may sit from the avatar's own eyes (m).</summary>
    public const float MaxEyeError = 0.08f;

    /// <summary>Degrees between the view direction <paramref name="forward"/> and the direction to
    /// <paramref name="point"/>; 180 for degenerate input.</summary>
    public static float AngleOff(Vector3 eye, Vector3 forward, Vector3 point)
    {
        var to = point - eye;
        if (to.LengthSquared() < 1e-8f || forward.LengthSquared() < 1e-8f)
            return 180f;
        float cos = Vector3.Dot(Vector3.Normalize(to), Vector3.Normalize(forward));
        return MathF.Acos(Math.Clamp(cos, -1f, 1f)) * 180f / MathF.PI;
    }

    /// <summary>Signed heading change from <paramref name="from"/> to <paramref name="to"/> in degrees, in (-180, 180].</summary>
    public static float YawDelta(float from, float to) => LookMath.WrapDegrees(to - from);

    /// <summary>
    /// vr.45b: how far (m) the hip may move off the mass centre while the head and both hands turn by
    /// <paramref name="turn"/> degrees (#183). The arms swinging round ahead of the body dragged it 0.074 m at 90 degrees,
    /// 0.067 m in a slow 70 and 0.098 m at 180. Up to 90 degrees, where a player can look down at their own hip, 0.055 m is
    /// about two fingers, 4 degrees seen from the eye, and under the 0.06 m the drawn eyes may stand off the view. Half
    /// turns carry the view round at 450 degrees a second meanwhile: a palm's width, and still under the old drag.
    /// </summary>
    public static float ArmDragMost(float turn) => MathF.Abs(turn) <= 90f ? 0.055f : 0.09f;

    /// <summary>How near (deg) the look's wanted angle counts as there (<see cref="TurnOwed"/>).</summary>
    public const float TurnClose = 5f;

    /// <summary>The turn (deg) still owed to a look <paramref name="off"/> degrees off a friend, seen from the body, that
    /// must stand <paramref name="want"/> off them; 0 once within <see cref="TurnClose"/>. A turn pivots on the eye and
    /// swings the body under it, which beside a friend moves their direction from the body by tens of degrees: read again
    /// after each turn.</summary>
    public static float TurnOwed(float off, float want)
    {
        float owed = YawDelta(off, want);
        return Math.Abs(owed) <= TurnClose ? 0f : owed;
    }

    /// <summary>
    /// Farthest a throw at <paramref name="speed"/> from <paramref name="height"/> above the landing spot can carry
    /// without drag, at its best angle: v/g * sqrt(v^2 + 2gh). An upper bound for a landed throw.
    /// </summary>
    public static float MaxThrowRange(float speed, float height, float gravity) =>
        speed / gravity * MathF.Sqrt(speed * speed + 2f * gravity * MathF.Max(0f, height));

    /// <summary>A's torso stands <paramref name="over"/> m over a lip's ground, so A stands on that ground: the torso is
    /// about 1 m over the feet. Under it is A at the foot of the face (#95); well above is A on something next to it.</summary>
    public static bool OnLip(float over) => over is >= 0f and <= 1.4f;

    /// <summary>The least drop (m) of <see cref="DownhillSpot"/>: #112's title case, MP run 17, the host 0.2 m lower about
    /// 1 m away.</summary>
    public const float DownhillLeast = 0.2f;

    /// <summary>The most drop (m) of <see cref="DownhillSpot"/>: steeper, the feed reach (0.82 m from the eye) cannot get
    /// the item down to the mouth.</summary>
    public const float DownhillMost = 0.45f;

    /// <summary>feed-refuse's slope: B's ground <paramref name="drop"/> m under A's, 1 m apart.</summary>
    public static bool DownhillSpot(float drop) => drop is >= DownhillLeast and <= DownhillMost;

    /// <summary>At feed-refuse's hold B's ground is still <paramref name="drop"/> m under A's: after the step-ins down the
    /// slope the two stand about 0.7 m apart, so of <see cref="DownhillLeast"/> some 0.14 m is left. Less is A walked
    /// round onto level ground, and the slope case was not played.</summary>
    public static bool DownhillAtHold(float drop) => drop >= 0.1f;

    /// <summary>The game's warp moves nothing when its target is this near (m) the body's middle (Character.cs:1954).</summary>
    public const float WarpIgnoredWithin = 0.2f;

    /// <summary>How much higher (m) to aim a warp from <paramref name="center"/> to <paramref name="target"/> so the game
    /// does not ignore it (<see cref="WarpIgnoredWithin"/>): the body then drops onto the spot. 0 when it is far enough
    /// already, or within <paramref name="near"/> of the spot on the level, the caller's own tolerance.</summary>
    public static float ShortWarpLift(Vector3 center, Vector3 target, float near)
    {
        const float past = WarpIgnoredWithin + 0.05f;
        var off = target - center;
        float levelSq = off.X * off.X + off.Z * off.Z;
        return off.Length() > WarpIgnoredWithin || levelSq <= near * near
            ? 0f
            : MathF.Sqrt(past * past - levelSq) - off.Y;
    }

    /// <summary>How far (m, level) to bring an eye <paramref name="gap"/> from a spot <paramref name="drop"/> under it in, so
    /// it ends <paramref name="want"/> away (feed-refuse's stand on the slope, #112): never back, and never past the spot's
    /// own level when it lies further down than <paramref name="want"/>.</summary>
    public static float LevelStepToGap(float gap, float drop, float want)
    {
        float level = MathF.Sqrt(MathF.Max(gap * gap - drop * drop, 0f));
        return MathF.Max(level - MathF.Sqrt(MathF.Max(want * want - drop * drop, 0f)), 0f);
    }

    /// <summary>Which of #112's two cases a refusal at a friend's mouth answered (feed-refuse): the item itself in the zone
    /// (<paramref name="itemGap"/>, its nearest point, within the entry radius, or the stay radius with nothing keeping it)
    /// refused by the mouth dwell, or the friend's body holding it off (<paramref name="kept"/>) refused by the dwell or
    /// the near band. Past the stay radius the zone holds only through a keep, whose frame-late read can miss: that errs
    /// to held off, never to the mouth. The near band with nothing holding the item, and a squeeze, are neither.</summary>
    public static FeedRefuseCase RefuseCase(HandOverRefusal by, float itemGap, bool kept) =>
        by switch
        {
            HandOverRefusal.Dwell
                when itemGap <= HandOver.PlaceRadius
                    || (!kept && itemGap <= MouthTries.ExitRadius) => FeedRefuseCase.AtMouth,
            HandOverRefusal.Dwell => FeedRefuseCase.HeldOff,
            HandOverRefusal.Near when kept => FeedRefuseCase.HeldOff,
            _ => FeedRefuseCase.None,
        };

    /// <summary>A ground item a player can walk up to and pick up: terrain under it no steeper than
    /// <see cref="FetchSlope"/>, not a bush (MP run 33: an apple in a berry bush on a 48 degree slope), and its centre at
    /// most <see cref="FetchAboveGround"/> over that ground (one caught in a bush or on a ledge). An item the step spawned
    /// itself is held still at a known spot, so its centre's height is its own length, not a ledge (#224: the ritual
    /// dagger stands upright, its centre 0.70 m up).</summary>
    public static bool FetchReachable(
        float slopeDegrees,
        float aboveGround,
        bool bush,
        bool spawnedHere
    ) => slopeDegrees <= FetchSlope && !bush && (spawnedHere || aboveGround <= FetchAboveGround);

    const float FetchSlope = 35f;
    const float FetchAboveGround = 0.5f;

    /// <summary>Fixed slack on every game duration (s): frame hitches, a network round trip, the step's own polls.</summary>
    public const float GameMargin = 1f;

    /// <summary>
    /// Seconds a self-test wait gets for a game duration of <paramref name="gameSeconds"/> (an item's use time,
    /// an interact hold, a fuse) after <paramref name="leadIn"/> seconds of scripted setup (the hand reaching
    /// the spot): a quarter on top plus <see cref="GameMargin"/>, so a slow item never runs out of a budget
    /// sized for a fast one. A negative or NaN duration counts as instant.
    /// </summary>
    public static float WaitBudget(float gameSeconds, float leadIn = 0f) =>
        (gameSeconds > 0f ? gameSeconds * 1.25f : 0f) + MathF.Max(0f, leadIn) + GameMargin;

    /// <summary>
    /// When a settle wait gives up: at <paramref name="deadline"/>, unless the body has been still for
    /// <paramref name="stillFor"/> seconds at <paramref name="now"/>; then no earlier than that stillness reaching
    /// <paramref name="hold"/> plus <paramref name="margin"/>, so a settle in progress always finishes. Stillness
    /// that breaks after the deadline ends the wait.
    /// </summary>
    public static float SettleDeadline(
        float deadline,
        float now,
        float stillFor,
        float hold,
        float margin
    ) => stillFor > 0f ? MathF.Max(deadline, now - stillFor + hold + margin) : deadline;

    /// <summary>Horizontal carry of a throw at <paramref name="horizontal"/> m/s and <paramref name="vertical"/> m/s up
    /// from <paramref name="height"/> above flat ground, without drag.</summary>
    public static float FlatRange(float horizontal, float vertical, float height, float gravity)
    {
        float t =
            (vertical + MathF.Sqrt(vertical * vertical + 2f * gravity * MathF.Max(0f, height)))
            / gravity;
        return horizontal * t;
    }

    /// <summary>Launch pitch (deg) below which a throw counts as aimed down.</summary>
    public const float AimedDownPitch = -5f;

    /// <summary>
    /// Why a throw landed short of <paramref name="minDistance"/>, in order: its first contact was the thrower's
    /// own arm or body; it left the hand pointing down; its first contact was steep (over 45 deg from up) or came
    /// before 60 % of its <paramref name="flatRange"/> (something in the way); else it fell short on open ground.
    /// </summary>
    public static ThrowVerdict JudgeThrow(
        float distance,
        float minDistance,
        float pitchDeg,
        bool firstContactOwnBody,
        bool hadContact,
        float contactSlopeDeg,
        float contactDistance,
        float flatRange
    )
    {
        if (distance >= minDistance)
            return ThrowVerdict.Ok;
        if (firstContactOwnBody)
            return ThrowVerdict.OwnBody;
        if (pitchDeg < AimedDownPitch)
            return ThrowVerdict.AimedDown;
        if (hadContact && (contactSlopeDeg > 45f || contactDistance < 0.6f * flatRange))
            return ThrowVerdict.HitOnTheWay;
        return ThrowVerdict.ShortOnFlat;
    }

    /// <summary>I7: the least a walk's first push moves the mass centre (m).</summary>
    public const float StepTravel = 0.12f;

    /// <summary>I7: the least a step lifts a foot over its stand (m).</summary>
    public const float StepLift = 0.02f;

    /// <summary>I7: a step this long (m, level) plays enough of the game's step cycle to lift a foot whichever way it
    /// goes: vr.301's 0.6 m side step moves the body 0.46 m or more and never lifted less than 0.086 m.</summary>
    public const float LongStep = 0.4f;

    /// <summary>I7: the least share of the game's step clip a push plays (its animator's Input X and Y): twice the 0.125
    /// under which the game zeroes them (CharacterAnimations.cs:189-196). Through the game's 0.125 s damping the logged
    /// pushes come to 0.3 or more. The game fills both from the push's own input, so this proves the input reached the
    /// animator; only a lift proves the legs moved.</summary>
    public const float StepGait = 0.25f;

    /// <summary>
    /// I7's verdict on a walk's first push: it moved the body, the game's step clip played and, unless the phase decides
    /// it (<see cref="PhaseDecidesLift"/>), a foot rose.
    /// </summary>
    public static bool Steps(float travel, float lift, float gait, bool forward) =>
        travel >= StepTravel
        && gait >= StepGait
        && (lift >= StepLift || PhaseDecidesLift(travel, forward));

    /// <summary>
    /// A short step back or to the side may lift a foot by next to nothing. The game keeps its idle and step clips in one
    /// blend tree whose cycle never stops, so a 0.1-0.2 s push meets that cycle anywhere: read from the clips, a step back
    /// then lifts a foot 0.00-0.09 m and a side step 0.00-0.20 m, with the body walking as it should (#356). vr.45 judges
    /// its short steps together instead: over its three leans back and aside the highest never read under 0.061 m in 119
    /// launches. A step forward lifted at least 0.057 m in 379 logged pushes.
    /// </summary>
    public static bool PhaseDecidesLift(float travel, bool forward) =>
        !forward && travel < LongStep;

    /// <summary>How long after a heading change the rigid turn did not write (s) I4 reads no torso offset (#169).</summary>
    public const float RestTurnGrace = 0.1f;

    /// <summary>How long after either hand moved (s) I4 reads no torso offset: the physical torso follows the
    /// arms, and vr.45c's scripted hand drop swung it 0.02-0.04 m over the hip (#268).</summary>
    public const float RestHandGrace = 0.5f;

    /// <summary>A hand moved this frame: 1 mm or more. NaN (untracked) reads as still, so it never blocks a read.</summary>
    public static bool HandMoved(Vector3 move) => move.LengthSquared() >= 1e-6f;

    /// <summary>
    /// The torso offset an I4 rest frame reads: none within <see cref="RestTurnGrace"/> of an unwritten heading turn
    /// or <see cref="RestHandGrace"/> of a hand moving, since the body swings by design then; the rest itself goes on.
    /// </summary>
    public static float RestOffset(float off, float sinceTurn, float sinceHands) =>
        sinceTurn < RestTurnGrace || sinceHands < RestHandGrace ? 0f : off;

    /// <summary>The most debt (m, world) the body still owes the view after a walk that closed: the walk's
    /// <see cref="StanceWalk.HoldBand"/> 0.05 m, and the 0.01 m the standing body drifts after the rest (median 0.003,
    /// most 0.011 over 193 closed walks, #123).</summary>
    public const float ClosedWalkDebt = 0.06f;

    /// <summary>How far the drawn eyes rest off the eye model (m): 0.003-0.024 to the left, since the scout's idle stands
    /// its head beside the mass centre the model rides and the model has no sideways term (#123).</summary>
    public const float ClosedEyeModel = 0.025f;

    /// <summary>
    /// I3's limit after a walk that closed: the parts the drawn eyes' distance is made of. The distance is the debt, the
    /// view hold and the model's offset added up as vectors (within 0.002 m over 199 readings), so a walk that did all it
    /// should can read <see cref="ClosedWalkDebt"/> plus <see cref="ClosedEyeModel"/> plus the
    /// <paramref name="viewHold"/> it is judged under. The walk cannot close further instead: its rest is already as
    /// fine as one push lands.
    /// </summary>
    public static float ClosedEyesLimit(float viewHold) =>
        ClosedWalkDebt + ClosedEyeModel + viewHold;

    /// <summary>I3's verdict after a walk that closed: the drawn eyes <paramref name="eyesOff"/> the view within
    /// <paramref name="most"/>, and the walk's own remainder <paramref name="debt"/> within
    /// <see cref="ClosedWalkDebt"/>, which the model's offset to the other side would hide in the first.</summary>
    public static bool ClosedWalkStands(float eyesOff, float debt, float most) =>
        eyesOff <= most && debt <= ClosedWalkDebt;

    /// <summary>
    /// vr.45-reach: the drawn eyes <paramref name="landed"/> where the lean's <paramref name="want"/> asked, at most
    /// <paramref name="overMost"/> past it and <paramref name="shortMost"/> short of what the bend solved for. The
    /// solve itself stopped <paramref name="aimGap"/> short of the want where a bend limit held it, by design on a
    /// side or back lean (#293); 0 judges the whole want.
    /// </summary>
    public static bool LeanLands(
        float want,
        float landed,
        float aimGap,
        float shortMost,
        float overMost
    ) => landed - want <= overMost && want - landed - aimGap <= shortMost;

    /// <summary>Seconds to fall <paramref name="height"/> from rest: free fall up to
    /// <paramref name="terminalSpeed"/>, then at that speed.</summary>
    public static float FallSeconds(float height, float gravity, float terminalSpeed)
    {
        if (height <= 0f)
            return 0f;
        float speedUpDistance = terminalSpeed * terminalSpeed / (2f * gravity);
        return height <= speedUpDistance
            ? MathF.Sqrt(2f * height / gravity)
            : terminalSpeed / gravity + (height - speedUpDistance) / terminalSpeed;
    }
}

/// <summary>
/// Follows one comfort output (vignette closing, fade level) after a trigger: whether it reacted, its peak, and
/// when it was back at rest after the last rise, so a stuck vignette or black fade shows up as a number.
/// </summary>
public sealed class PulseWatch
{
    /// <summary>Values at or below this count as rest.</summary>
    public float Rest = 0.001f;

    float riseAt = -1f;
    float settleAt = -1f;

    public float Peak { get; private set; }

    public bool Rose => riseAt >= 0f;

    public bool Settled => settleAt >= 0f;

    /// <summary>Seconds from the first rise to the final return to rest (NaN until settled).</summary>
    public float SettleSeconds => Settled ? settleAt - riseAt : float.NaN;

    public void Sample(float value, float time)
    {
        if (value > Peak)
            Peak = value;
        if (value > Rest)
        {
            if (riseAt < 0f)
                riseAt = time;
            settleAt = -1f;
        }
        else if (Rose && !Settled)
            settleAt = time;
    }
}

/// <summary>
/// Scripted controller motion for the self-test's hand steps: eased moves between poses and a capped-speed
/// follow for targets that move (a falling item, a held item steered to the mouth).
/// </summary>
public static class HandScript
{
    /// <summary>Point at time <paramref name="t"/> (0..1, clamped) of a smoothstep move from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public static Vector3 Along(Vector3 from, Vector3 to, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Vector3.Lerp(from, to, t * t * (3f - 2f * t));
    }

    /// <summary>One frame of moving <paramref name="current"/> toward <paramref name="target"/> at no more than <paramref name="speed"/> m/s.</summary>
    public static Vector3 Approach(Vector3 current, Vector3 target, float speed, float dt)
    {
        var to = target - current;
        float step = speed * dt;
        float d = to.Length();
        return d <= step || d < 1e-6f ? target : current + to * (step / d);
    }

    /// <summary>How fast (m/s) a scripted hand moves to bring an item that lags it to the middle of a band of gaps
    /// from a target: positive toward the target, negative away. It slows as the item nears the band, so an arm catching
    /// up does not carry the item through it (#119).</summary>
    public static float BandSpeed(float gap, float low, float high) =>
        Math.Clamp((gap - 0.5f * (low + high)) * 1.2f, -0.5f, 0.5f);

    /// <summary>The gap a scripted hand steers by to rest a held item just short of a friend's mouth: the nearer of the
    /// item's own gap and its gap at its place on the controller (infinite with no held pose). A friend's body can hold
    /// the item off while the controller goes on to the zone, where the dwell counts the keep as at the mouth (#119,
    /// b48: the apple kept 0.72 m off, its place 0.22 m, the host fed before the squeeze).</summary>
    public static float BandGap(float itemGap, float placeGap) => Math.Min(itemGap, placeGap);

    /// <summary>One frame of a hand that steers an item onto a target by the item's own measured <paramref name="error"/>:
    /// in proportion to it and never over 0.6 m/s, so a hand does not run ahead of an item that lags it (#149: 5 cm a
    /// frame wound the hand up, and the Compass stopped 0.12 to 0.42 m from where it was wanted).</summary>
    public static Vector3 Steer(Vector3 error, float dt)
    {
        float d = error.Length();
        return d < 1e-6f ? Vector3.Zero : error * (Math.Min(d * 1.2f, 0.6f) * dt / d);
    }
}

/// <summary>vr.13's verdict on a throw (<see cref="SelfTestChecks.JudgeThrow"/>).</summary>
public enum ThrowVerdict
{
    Ok,
    OwnBody,
    AimedDown,
    HitOnTheWay,
    ShortOnFlat,
}

/// <summary>Where a refusal at a friend's mouth found the item (<see cref="SelfTestChecks.RefuseCase"/>, #112).</summary>
public enum FeedRefuseCase
{
    None,

    /// <summary>The item itself rested in the zone.</summary>
    AtMouth,

    /// <summary>The friend's head or shoulders held it off the zone.</summary>
    HeldOff,
}
