using System;

namespace PeakXR.Core;

/// <summary>
/// Where on a friend a held item goes, and from which side (#415). The spots stand on the body's surface: the bones
/// themselves lie inside it, 0.43 m behind the drawn lips and 0.24 m under the shirt, so food at the lips did not feed.
/// Measured in the Character prefab (resources.assets), in metres along the bone's own axes, so a leaning, lying or
/// passed-out friend has them in the right place.
/// </summary>
public static class FeedZone
{
    /// <summary>The drawn mouth over the head bone.</summary>
    public const float MouthUp = 0.19f;

    /// <summary>The drawn mouth ahead of the head bone.</summary>
    public const float MouthAhead = 0.38f;

    /// <summary>The chest ahead of the torso bone: the shirt is at 0.24 m, the sash at 0.28 m.</summary>
    public const float ChestAhead = 0.26f;

    /// <summary>A level offset shorter than this (m) has no side (straight above or below the head): it counts as front.</summary>
    public const float FrontMinLevel = 0.05f;

    /// <summary>How far <paramref name="point"/> is off the front of a head at <paramref name="head"/> looking along
    /// <paramref name="lookFlat"/>: the level angle in degrees, height and pitch ignored; 0 with no level offset
    /// (<see cref="FrontMinLevel"/>) or no look.</summary>
    public static float OffFront(
        System.Numerics.Vector3 head,
        System.Numerics.Vector3 lookFlat,
        System.Numerics.Vector3 point
    )
    {
        float x = point.X - head.X,
            z = point.Z - head.Z;
        if (
            x * x + z * z < FrontMinLevel * FrontMinLevel
            || lookFlat.X * lookFlat.X + lookFlat.Z * lookFlat.Z < 1e-8f
        )
            return 0f;
        float dot = x * lookFlat.X + z * lookFlat.Z;
        float cross = x * lookFlat.Z - z * lookFlat.X;
        return MathF.Atan2(MathF.Abs(cross), dot) * (180f / MathF.PI);
    }

    /// <summary>A feeder further round their friend than this stands behind them (decision 2026-12-02, #119).</summary>
    public const float FeederDegrees = 90f;

    /// <summary>A feeder this far off the friend's front (degrees) stands behind them: nothing is fed or healed then,
    /// wherever the item is.</summary>
    public static bool FeederBehind(float offFront) => offFront > FeederDegrees;
}

/// <summary>What a held item held out to a friend, or aimed at them, does this frame (<see cref="HandOver"/>).</summary>
public enum HandOverState : byte
{
    /// <summary>Not at a friend, or a trigger already held on arrival: nothing.</summary>
    None,

    /// <summary>At a friend with the trigger up: show where it would go.</summary>
    Hint,

    /// <summary>Held out for the dwell, or the trigger pressed: use the item on the friend (hold the game's use-on-friend).</summary>
    Apply,

    /// <summary>The same with an item they cannot take, or not from here: refuse, once per try.</summary>
    Refuse,

    /// <summary>The item stays where it was refused: the refusal stands, silent.</summary>
    Refused,
}

/// <summary>Which rule refused an item a friend cannot take this frame (<see cref="HandOver.RefusedBy"/>): the MP
/// self-test must tell the dwell's refusal from a squeeze's (#112).</summary>
public enum HandOverRefusal : byte
{
    None,

    /// <summary>Held out to them for the dwell.</summary>
    Dwell,

    /// <summary>The trigger pressed there.</summary>
    Squeeze,
}

/// <summary>
/// One visit of a held item to a friend, for the log line as it ends: how long each condition of the dwell was closed
/// and what was said, so a visit that stayed silent says why (#112).
/// </summary>
public sealed class HandOverVisit
{
    private float seconds,
        zone,
        aimedAt,
        handMoving,
        feederMoving,
        friendMoving,
        notOffered,
        ownSlot,
        trigger,
        ring,
        standing;
    private float nearest = float.PositiveInfinity;
    private int refusals,
        dwellRefusals,
        squeezeRefusals;
    private bool applied;

    public bool Open { get; private set; }

    /// <summary>One frame of the visit, with the arguments <see cref="HandOver.Update"/> got and its answer.</summary>
    /// <param name="offered">The item is held out to them, not at rest beside them (<see cref="HandOver.HeldOut"/>).</param>
    /// <param name="shown">The friend's plate showed (<see cref="FriendHint"/>): the line's "ring" counts it while the
    /// trigger is up.</param>
    /// <param name="gap">The item's nearest point from their mouth or chest (m).</param>
    public void Note(
        HandOverState state,
        bool held,
        bool aimed,
        bool offered,
        bool shown,
        bool triggerDown,
        bool handStill,
        bool onOwnSlot,
        float feederSpeed,
        float friendSpeed,
        float gap,
        float dt,
        HandOverRefusal refusedBy = HandOverRefusal.None
    )
    {
        Open = true;
        seconds += dt;
        zone += held ? dt : 0f;
        aimedAt += aimed ? dt : 0f;
        handMoving += handStill ? 0f : dt;
        feederMoving += HandOver.Still(feederSpeed) ? 0f : dt;
        friendMoving += HandOver.Still(friendSpeed) ? 0f : dt;
        notOffered += offered ? 0f : dt;
        ownSlot += onOwnSlot ? dt : 0f;
        trigger += triggerDown ? dt : 0f;
        ring += shown && state == HandOverState.Hint ? dt : 0f;
        standing += state == HandOverState.Refused ? dt : 0f;
        refusals += state == HandOverState.Refuse ? 1 : 0;
        dwellRefusals += refusedBy == HandOverRefusal.Dwell ? 1 : 0;
        squeezeRefusals += refusedBy == HandOverRefusal.Squeeze ? 1 : 0;
        applied |= state == HandOverState.Apply;
        nearest = Math.Min(nearest, gap);
    }

    /// <summary>The visit's line, and a clean slate for the next.</summary>
    public string End()
    {
        string line = FormattableString.Invariant(
            $"{seconds:0.00} s, {zone:0.00} s in the zone, {aimedAt:0.00} s aimed at, nearest {nearest:0.00} m; closed for: hand moving {handMoving:0.00} s, feeder {feederMoving:0.00} s, friend {friendMoving:0.00} s, not held out {notOffered:0.00} s, own slot {ownSlot:0.00} s, trigger {trigger:0.00} s; said: ring {ring:0.00} s, refused {refusals} time(s) (dwell {dwellRefusals}, squeeze {squeezeRefusals}), refusal standing {standing:0.00} s, applied {applied}"
        );
        seconds = zone = aimedAt = handMoving = feederMoving = friendMoving = 0f;
        notOffered = ownSlot = trigger = ring = standing = 0f;
        nearest = float.PositiveInfinity;
        refusals = dwellRefusals = squeezeRefusals = 0;
        applied = false;
        Open = false;
        return line;
    }
}

/// <summary>
/// Who the item is held out to, by the view: the friend it is at nearest the middle of the view, unless another in reach
/// is clearly nearer it. Asked before the item's own tests, so a neighbour never gets what the looked-at friend cannot
/// take (#415).
/// </summary>
public sealed class FriendChoice
{
    /// <summary>How much nearer the view (degrees) another friend must be to stop it: one in line behind reads a little
    /// nearer while you watch the food.</summary>
    public const float Margin = 10f;

    private float least;
    private float nearest;
    private int zone;

    public FriendChoice() => Clear();

    public void Clear()
    {
        least = nearest = float.PositiveInfinity;
        zone = -1;
    }

    /// <param name="friend">The caller's own index of them.</param>
    /// <param name="look">How far they are off the view (degrees, <see cref="HandOver.OffView"/>).</param>
    /// <param name="near">The item is in their zone.</param>
    public void Add(int friend, float look, bool near)
    {
        least = Math.Min(least, look);
        if (near && look < nearest)
        {
            nearest = look;
            zone = friend;
        }
    }

    /// <summary>The chosen friend, or -1.</summary>
    public int Friend => zone >= 0 && nearest <= least + Margin ? zone : -1;
}

/// <summary>
/// Feeding or healing a friend as a hand-over, never by passing close (#415): the item is held out near their mouth (food)
/// or chest (a bandage) for <see cref="Dwell"/>, or the trigger is pressed there or with the hand aimed at them. A
/// trigger already held when the item arrives (eating on the way, another use) does not count until it is let go and
/// pressed again. While armed at a friend the trigger belongs to the hand-over, so it must not also start the item's own
/// use (<see cref="SuppressPrimary"/>). An item that kills the friend, or whose trigger does something of its own, waits
/// for the trigger (<see cref="SqueezeOnly"/>).
/// </summary>
public sealed class HandOver
{
    /// <summary>The zone (m): how near the item's nearest point, where the controller holds it, comes to the mouth or
    /// chest. World units, like the friend's body.</summary>
    public const float Radius = 0.40f;

    /// <summary>An item already in the zone stays in it out to this (m).</summary>
    public const float ExitRadius = 0.48f;

    /// <summary>Seconds the item is held out, hand and players still, before it is used with no trigger.</summary>
    public const float Dwell = 0.5f;

    /// <summary>The friend an item is for is within this many degrees of the view, or of the hand's aim.</summary>
    public const float ViewDegrees = 45f;

    /// <summary>How far (m) beside a friend's mouth, chest or middle a hand's aim may pass: 0.5 m round a body 0.25 m
    /// deep. The game's own pick answers them from over 1 m beside, where nobody would say the hand points at them.</summary>
    public const float AimAside = 0.75f;

    /// <summary>Looking this straight at the spot (degrees) counts as holding the item out, for the chest and a friend on
    /// the ground, which the hand's height says nothing about. Someone you talk to has their chest 29 degrees or more off
    /// the view wherever a bandage at rest is near it.</summary>
    public const float OfferLook = 23f;

    /// <summary>The friend, or the look, of the last frame keeps this many degrees more.</summary>
    public const float ViewKeep = 5f;

    /// <summary>A hand at most this far (real m) under its shoulder is raised (<see cref="HeldOut"/>).</summary>
    public const float RaisedUnder = 0.08f;

    /// <summary>A hand at least this far (real m) from its shoulder is out (<see cref="HeldOut"/>).</summary>
    public const float ArmOut = 0.55f;

    /// <summary>How far (real m) a hand held out may fall back and still be.</summary>
    public const float HeldKeep = 0.03f;

    /// <summary>The feeder's level speed (m/s) under which the dwell counts: walking up to a friend with food at chest
    /// height must not feed them (#93, MP run 13); the trigger still feeds at once.</summary>
    public const float StillSpeed = 0.5f;

    private bool armed;
    private bool refused;
    private bool applying;
    private float outFor;
    private float inFor;
    private bool wasUsable;

    /// <summary>The dwell applied or refused on this visit to the zone.</summary>
    private bool dwelt;

    /// <summary>A cast on them has finished with the item still at them (<see cref="Finish"/>).</summary>
    private bool served;

    /// <summary>The trigger is the hand-over's this frame: the caller keeps it from the item's primary use.</summary>
    public bool SuppressPrimary { get; private set; }

    /// <summary>Which rule gave this frame's <see cref="HandOverState.Refuse"/>, None on any other frame.</summary>
    public HandOverRefusal RefusedBy { get; private set; }

    /// <summary>Seconds an applying hand may wobble off the friend before the hand-over ends
    /// (MP run 15: a frame's wobble past the mouth ended the feed for good, the trigger never re-armed).</summary>
    public float Grace = 0.4f;

    /// <summary>The hold never applies the item, only a trigger does: it kills whoever it is used on (the ritual dagger), or
    /// does something of its own on the trigger (a balloon, a compass). Its plate still shows, and a friend who cannot take it is
    /// still refused on the dwell.</summary>
    public bool SqueezeOnly;

    /// <summary>A use on the friend is under way: it keeps that friend until it ends.</summary>
    public bool Applying => applying;

    /// <summary>The item has been held out, still, for the whole <see cref="Dwell"/> this visit: the MP self-test's proof
    /// that a squeeze-only item sat through the dwell (#224), which Hint alone does not show.</summary>
    public bool DwellReached => inFor >= Dwell;

    /// <summary>The hand is on your own slot or a pack that takes the item: a use on the friend gives way, or stowing
    /// next to them would spend it (#147), unless the trigger says otherwise. A refusal spends nothing, so an item they
    /// cannot take is still refused there (#112: a Compass at a friend's mouth, the hand on the belt, and no cue at all).</summary>
    public static bool YieldsToOwnSlot(bool usable, bool trigger, bool taken) =>
        usable && !trigger && taken;

    public static bool Still(float levelSpeed) => levelSpeed < StillSpeed;

    /// <summary>Both the feeder and the friend: a friend who walks into food held out is not being fed either.</summary>
    public static bool Still(float feederSpeed, float friendSpeed) =>
        Still(feederSpeed) && Still(friendSpeed);

    /// <summary>The hand is raised toward a face, or held out from the body. A resting hand is neither: held at rest while
    /// talking, food is already 0.10 to 0.40 m from a friend's mouth, whatever the look (#415: the hand then hangs 0.13 m or
    /// more under the shoulder and at most 0.51 m from it). Both points in the headset's own space, real metres.</summary>
    /// <param name="was">It was held out last frame (<see cref="HeldKeep"/>).</param>
    public static bool HeldOut(
        System.Numerics.Vector3 shoulder,
        System.Numerics.Vector3 hand,
        bool was
    )
    {
        float keep = was ? HeldKeep : 0f;
        return hand.Y >= shoulder.Y - RaisedUnder - keep
            || System.Numerics.Vector3.Distance(shoulder, hand) >= ArmOut - keep;
    }

    /// <summary>The game feeds the friend it has picked, one frame after we name ours: hold its button only from then on
    /// (Interaction.LateUpdate runs after CharacterItems.DoUsing).</summary>
    public static bool Presses(object picked, object friend) =>
        friend != null && ReferenceEquals(picked, friend);

    /// <summary>How far (degrees) a friend is off the view, or off a hand's aim: by the <paramref name="spot"/> the item
    /// goes to or by their <paramref name="face"/>, whichever is nearer.</summary>
    public static float OffView(
        System.Numerics.Vector3 eye,
        System.Numerics.Vector3 forward,
        System.Numerics.Vector3 spot,
        System.Numerics.Vector3 face
    ) => Math.Min(Off(forward, spot - eye), Off(forward, face - eye));

    /// <summary>A hand's aim is on a friend: toward the <paramref name="spot"/> the item goes to or their
    /// <paramref name="middle"/>, and past it by no more than <see cref="AimAside"/>.</summary>
    /// <param name="forward">Unit.</param>
    public static bool AimedAt(
        System.Numerics.Vector3 hand,
        System.Numerics.Vector3 forward,
        System.Numerics.Vector3 spot,
        System.Numerics.Vector3 middle
    ) => On(forward, spot - hand) || On(forward, middle - hand);

    private static bool On(System.Numerics.Vector3 forward, System.Numerics.Vector3 to) =>
        Off(forward, to) <= ViewDegrees
        && System.Numerics.Vector3.Cross(forward, to).Length() <= AimAside;

    private static float Off(System.Numerics.Vector3 a, System.Numerics.Vector3 b) =>
        MathF.Acos(
            Math.Clamp(
                System.Numerics.Vector3.Dot(a, b) / Math.Max(a.Length() * b.Length(), 1e-6f),
                -1f,
                1f
            )
        ) * (180f / MathF.PI);

    /// <param name="held">The item is in the friend's zone.</param>
    /// <param name="trigger">The holding hand's trigger is down.</param>
    /// <param name="usable">The friend can take the item from here.</param>
    /// <param name="ownUse">The item has a trigger use of its own (a torch, a spool): when it is not
    /// <paramref name="usable"/> there is no hand-over at all, so its trigger stays its own and nothing is refused.</param>
    /// <param name="dt">Seconds since the last update; 0 gives no <see cref="Grace"/>.</param>
    /// <param name="rests">In the zone, held out, the hand and both players still: the <see cref="Dwell"/> only counts
    /// then, and starts over when that stops before it is done.</param>
    /// <param name="claims">The item could be used on them, only not from here (behind them): the trigger is still the
    /// hand-over's, so a refused press does not use the item on you.</param>
    /// <param name="aimed">The holding hand points at them.</param>
    public HandOverState Update(
        bool held,
        bool trigger,
        bool usable,
        bool ownUse = false,
        float dt = 0f,
        bool rests = true,
        bool claims = false,
        bool aimed = false
    )
    {
        RefusedBy = HandOverRefusal.None;
        // The aim carries only the trigger's use: one the hold started ends once the item leaves them (#415).
        bool inZone = held || (aimed && (trigger || !applying));
        if (
            !inZone
            && applying
            && usable
            && (trigger || dwelt)
            && dt > 0f
            && (outFor += dt) < Grace
        )
            return HandOverState.Apply;
        outFor = 0f;
        if (!inZone || (!usable && ownUse))
        {
            EndZone();
            return HandOverState.None;
        }
        // A hold refused from behind them is no hold for the feed once you are round at their front.
        if (usable != wasUsable && !applying)
        {
            inFor = 0f;
            dwelt = false;
        }
        wasUsable = usable;
        var state = Step(trigger, usable, claims);
        if (state is HandOverState.None or HandOverState.Hint)
            state = DwellStep(usable, state, dt, rests && !served);
        applying = state == HandOverState.Apply;
        return state;
    }

    /// <summary>Held out for <see cref="Dwell"/>: an item they can take is applied for as long as it stays; one they
    /// cannot is refused once per visit, and the refusal then stands. Anything but <paramref name="counts"/> restarts a
    /// dwell not yet done.</summary>
    private HandOverState DwellStep(bool usable, HandOverState state, float dt, bool counts)
    {
        if (counts)
            inFor += dt;
        else if (inFor < Dwell)
            inFor = 0f;
        if (inFor < Dwell)
            return state;
        if (usable)
        {
            if (SqueezeOnly)
                return state;
            dwelt = true;
            SuppressPrimary = true;
            return HandOverState.Apply;
        }
        if (dwelt)
            return HandOverState.Refused;
        dwelt = true;
        RefusedBy = HandOverRefusal.Dwell;
        return HandOverState.Refuse;
    }

    private HandOverState Step(bool trigger, bool usable, bool claims)
    {
        if (!trigger)
        {
            armed = true;
            refused = false;
            // Only an item the friend could take claims the trigger; anything else keeps it until a refused press.
            SuppressPrimary = usable || claims;
            return usable ? HandOverState.Hint : HandOverState.None;
        }
        SuppressPrimary = armed && (usable || claims);
        if (!armed)
            return HandOverState.None;
        if (usable)
            return HandOverState.Apply;
        if (refused)
            return HandOverState.None;
        refused = true;
        RefusedBy = HandOverRefusal.Squeeze;
        return HandOverState.Refuse;
    }

    /// <summary>How full the bar on the friend's plate is (0 to 1): the hold and the game's cast as one, or the cast alone for the
    /// trigger. It never falls while the use runs.</summary>
    /// <param name="cast">The game's cast so far, 0 to 1.</param>
    /// <param name="castSeconds">How long that cast takes.</param>
    public float Fill(float cast, float castSeconds)
    {
        float hold = SqueezeOnly ? 0f : Math.Min(inFor, Dwell);
        if (!applying)
            return hold / (Dwell + castSeconds);
        float whole = hold + castSeconds;
        return whole > 0f ? (hold + cast * castSeconds) / whole : 1f;
    }

    /// <summary>
    /// The refusal for a press of the held item, given the friend it is for: what stands between them and the item
    /// (<paramref name="atFriend"/>: CantUse, WrongAngle), since the press was about them and not about the item's own use
    /// (MP run 22: a piton at the host's mouth said NoWall); with that friend out of the item's reach
    /// (<paramref name="outOfReach"/>), the own-mouth eat refusal becomes "too far" with <paramref name="hintAtFriend"/>
    /// set, so the ring points at the friend's mouth, not the player's own (MP run 26). Anything else stands, and so does
    /// every refusal while the hand's laser is on a pocket panel row (<paramref name="onPanelRow"/>): that one is the
    /// panel's (PocketFull).
    /// </summary>
    public static DenyReason Context(
        DenyReason own,
        DenyReason atFriend,
        bool outOfReach,
        out bool hintAtFriend,
        bool onPanelRow = false
    )
    {
        hintAtFriend = false;
        if (onPanelRow || own == DenyReason.None)
            return own;
        if (atFriend != DenyReason.None)
            return atFriend;
        if (!outOfReach || own != DenyReason.NotHere)
            return own;
        hintAtFriend = true;
        return DenyReason.OutOfReach;
    }

    /// <summary>The game's cast is done and the item is still in the hand: its button is let go. The hold gives no second
    /// helping until the item has left them (<see cref="Served"/>); the trigger does, once it has been up.</summary>
    public void Finish()
    {
        EndZone();
        served = true;
    }

    /// <summary>Whether the item is still at the friend it was last used on. Told every frame, by distance alone: a look
    /// aside ends the hand-over (<see cref="EndZone"/>), and the look back must not spend a second use (#415).</summary>
    public void Served(bool stillThere) => served &= stillThere;

    /// <summary>A frame on your own slot or pack (<see cref="YieldsToOwnSlot"/>): the hold and any use end at once (#147),
    /// and a release there must not be refused as mid-use. The trigger, up now, stays the friend's for the next
    /// press.</summary>
    public HandOverState Yield()
    {
        EndZone();
        armed = true;
        SuppressPrimary = true;
        RefusedBy = HandOverRefusal.None;
        return HandOverState.None;
    }

    /// <summary>Ends this time in the zone, its grace and any use it holds, at once.</summary>
    public void EndZone()
    {
        armed = false;
        refused = false;
        applying = false;
        outFor = 0f;
        inFor = 0f;
        dwelt = false;
        SuppressPrimary = false;
    }
}
