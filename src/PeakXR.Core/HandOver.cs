using System;

namespace PeakXR.Core;

/// <summary>
/// How far a held item is from a friend's mouth or chest: from the nearest point of its bounds, not its centre, so a
/// long item counts by the end the player puts there (MP run 27: a lollipop's candy at the mouth, its centre 0.2 m off
/// and outside the zone).
/// </summary>
public static class FeedZone
{
    /// <summary>Distance from an axis-aligned box (<paramref name="center"/>, <paramref name="extents"/>) to
    /// <paramref name="target"/>; 0 inside.</summary>
    public static float Gap(
        System.Numerics.Vector3 center,
        System.Numerics.Vector3 extents,
        System.Numerics.Vector3 target
    )
    {
        var d = System.Numerics.Vector3.Abs(target - center) - extents;
        return System.Numerics.Vector3.Max(d, System.Numerics.Vector3.Zero).Length();
    }

    /// <summary><see cref="Gap"/> for the box moved to where its controller puts the item: <paramref name="rig"/> is
    /// the item's body now, <paramref name="place"/> that body's controller-held place. A friend's body can keep the
    /// box on them while the controller is elsewhere (#119), and the body's pivot is no measure of the box: it can lie
    /// at one end, 0.51 m from the other on a Berrynana.</summary>
    public static float PlaceGap(
        System.Numerics.Vector3 center,
        System.Numerics.Vector3 extents,
        System.Numerics.Vector3 rig,
        System.Numerics.Vector3 place,
        System.Numerics.Vector3 target
    ) => Gap(center + (place - rig), extents, target);

    /// <summary>Food feeds a friend only from this cone ahead of their face, degrees on the level (decision 2026-12-02,
    /// #119): a hand passing behind or beside them, on its way to their pack, never feeds. Either the food is in it, or the
    /// player who holds it out is (<see cref="Offered"/>).</summary>
    public const float FrontDegrees = 60f;

    /// <summary>A friend already being fed, or already near, stays so out to this angle: a glance aside ends nothing.</summary>
    public const float FrontKeepDegrees = 75f;

    /// <summary>A level offset shorter than this (m) has no side (food right above or below the head): it counts as front.</summary>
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

    /// <summary><paramref name="point"/> is within <paramref name="degrees"/> of the head's front (<see cref="OffFront"/>).</summary>
    public static bool FromFront(
        System.Numerics.Vector3 head,
        System.Numerics.Vector3 lookFlat,
        System.Numerics.Vector3 point,
        float degrees
    ) => OffFront(head, lookFlat, point) <= degrees;

    /// <summary>The scout's head and neck around the feed spot, on the level (m): the head's collider is a 0.38 m
    /// sphere centred 0.32 m above the Head part, so 0.21 m level at the part's own height (the Character prefab,
    /// resources.assets) and wider above it. A point nearer than this is inside them and has no side.</summary>
    public const float HeadLevelRadius = 0.21f;

    /// <summary>A feeder further round their friend than this stands behind them, whatever the food rests on.</summary>
    public const float FeederDegrees = 90f;

    /// <summary>A feeder this far off the friend's front (degrees) stands behind them: food at rest feeds nothing then,
    /// wherever it lies.</summary>
    public static bool FeederBehind(float offFront) => offFront > FeederDegrees;

    /// <summary>The player offers it: they stand within <paramref name="degrees"/> of the friend's front, and their
    /// <paramref name="hand"/> is at the face, not past the head. Where the item itself hangs does not matter then (#119, b66
    /// r1e: the player 5 to 23 degrees off, the bag on the host's shoulder 72 to 112 degrees round, nothing fed for 10 s).
    /// The caller asks first that the item's place on the hand is at the mouth (<see cref="HandOver.PlaceRadius"/>).</summary>
    public static bool Offered(
        System.Numerics.Vector3 head,
        System.Numerics.Vector3 lookFlat,
        System.Numerics.Vector3 hand,
        System.Numerics.Vector3 feeder,
        float degrees
    ) =>
        FromFront(head, lookFlat, feeder, degrees)
        && (InHead(head, hand) || FromFront(head, lookFlat, hand, FrontKeepDegrees));

    private static bool InHead(System.Numerics.Vector3 head, System.Numerics.Vector3 point)
    {
        float x = point.X - head.X,
            z = point.Z - head.Z;
        return x * x + z * z < HeadLevelRadius * HeadLevelRadius;
    }

    /// <summary>A friend's body keeps the item off their mouth with its controller there: it came from their front. The
    /// player offers it (<see cref="Offered"/>), or, from farther round, the <paramref name="item"/> itself must be on their face side, since their body never lets it through the head.
    /// Its controller-held <paramref name="place"/> does go through, so its angle only counts past
    /// <see cref="HeadLevelRadius"/>, where a hand reaches past them; nearer, where the <paramref name="feeder"/> stands
    /// tells the side instead. b60, the place in the host's head both times (#119): in front of them (37 degrees) it
    /// read 96 and fed nothing for 10 s; behind their shoulder (119) the bag hung 65 degrees round, 5 off a feed.
    /// </summary>
    public static bool KeptFromFront(
        System.Numerics.Vector3 head,
        System.Numerics.Vector3 lookFlat,
        System.Numerics.Vector3 item,
        System.Numerics.Vector3 place,
        System.Numerics.Vector3 hand,
        System.Numerics.Vector3 feeder,
        float degrees
    ) =>
        Offered(head, lookFlat, hand, feeder, degrees)
        || (
            FromFront(head, lookFlat, item, degrees)
            && (
                InHead(head, place)
                    ? FromFront(head, lookFlat, feeder, FeederDegrees)
                    : FromFront(head, lookFlat, place, degrees)
            )
        );
}

/// <summary>
/// A squeeze at a friend's mouth from off their front (#119): claims the trigger the way <see cref="HandOver"/> does in
/// the zone (armed once the trigger is seen up there, so a use already under way is left alone) and says WrongAngle
/// once per press, never nothing; with TriggerEats on the squeeze must not eat the food yourself. Food held to their mouth
/// and left there is a try too, and is told the same once a visit.
/// </summary>
public sealed class FrontPress
{
    private bool armed;
    private bool held;

    /// <summary>Seconds at rest there, whether this visit has had its answer, and seconds since it was there.</summary>
    private float restFor;
    private bool said;
    private float away;

    /// <summary>The trigger is this press's: the caller keeps it from the item's own use.</summary>
    public bool OwnsTrigger => armed || held;

    /// <param name="offFront">The held item is at a friend's mouth from off their front this frame.</param>
    /// <param name="trigger">The holding hand's trigger is down.</param>
    /// <param name="resting">The player holds it to their mouth and means it: the hand still and its item's place there,
    /// both players still, the look on them. A hand on its way to their pack does not.</param>
    /// <param name="dt">Seconds since the last update.</param>
    /// <param name="squeezeFeeds">The friend's front lets the item in, but the player stands behind them
    /// (<see cref="FeedZone.FeederBehind"/>): food at rest feeds nothing there and is refused here, while the squeeze
    /// feeds, so the trigger is left to it (#119).</param>
    /// <returns>True on the press, or the rest of <see cref="RestDwell"/>, to cue.</returns>
    public bool Update(
        bool offFront,
        bool trigger,
        bool resting = false,
        float dt = 0f,
        bool squeezeFeeds = false
    )
    {
        if (!trigger)
            held = false;
        if (!offFront)
        {
            armed = false;
            restFor = 0f;
            away += dt;
            if (away >= VisitGap)
                said = false;
            return false;
        }
        away = 0f;
        if (!trigger)
        {
            armed = !squeezeFeeds;
            restFor = resting ? restFor + dt : 0f;
            if (said || restFor < RestDwell)
                return false;
            said = true;
            return true;
        }
        if (!armed || squeezeFeeds)
        {
            armed = false;
            return false;
        }
        armed = false;
        held = true;
        said = true;
        return true;
    }

    /// <summary>The first thing that keeps food at a friend's mouth from off their front from being a try: 0 nothing, 1 the
    /// hand moving, 2 a player moving, 3 its place off the mouth, 4 the look elsewhere, 5 a pack's wheel. Your own belt is
    /// not one: standing uphill of a friend, their mouth is at your belt, and a refusal spends nothing
    /// (<see cref="HandOver.YieldsToOwnSlot"/>; b66 f3: 3 s at the mouth inside the front slot's reach, no word).</summary>
    /// <param name="placeGap">The item at its controller-held place from the mouth (m).</param>
    /// <param name="onWheel">Either hand is on their pack's wheel, or a slice of it or your own would take the item: the
    /// food is on its way there.</param>
    public static int Shut(
        bool handStill,
        bool playersStill,
        float placeGap,
        bool looking,
        bool onWheel
    ) =>
        !handStill ? 1
        : !playersStill ? 2
        : placeGap > HandOver.PlaceRadius ? 3
        : !looking ? 4
        : onWheel ? 5
        : 0;

    /// <summary>How many values <see cref="Shut"/> has.</summary>
    public const int ShutKinds = 6;

    /// <summary>How long (s) food rests there before it is refused: longer than a feed takes to start, and than a hand takes
    /// to open their pack's wheel by pointing (<see cref="PackDrop.PointDwell"/>).</summary>
    public const float RestDwell = 0.6f;

    /// <summary>Away this long (s), the next time there is a new visit: a wobble over the zone's edge is not.</summary>
    private const float VisitGap = 0.5f;

    public void Reset()
    {
        armed = held = said = false;
        restFor = away = 0f;
    }
}

/// <summary>What a held item at a friend's mouth or chest does this frame (<see cref="HandOver"/>).</summary>
public enum HandOverState : byte
{
    /// <summary>Out of the zone, or a trigger already held on arrival: nothing.</summary>
    None,

    /// <summary>In the zone with the trigger up, or rested just short of it: show where it would go.</summary>
    Hint,

    /// <summary>The trigger was pressed in the zone: use the item on the friend (hold the game's use-on-friend).</summary>
    Apply,

    /// <summary>The trigger was pressed in the zone with an item they cannot take: refuse, once per press.</summary>
    Refuse,

    /// <summary>An item they cannot take stays where it was refused: the refusal stands, in sight and silent.</summary>
    Refused,
}

/// <summary>Which rule refused an item a friend cannot take this frame (<see cref="HandOver.RefusedBy"/>): the MP
/// self-test must tell the mouth dwell's refusal from the near band's and a squeeze's (#112).</summary>
public enum HandOverRefusal : byte
{
    None,

    /// <summary>Rested just short of the zone (<c>NearStep</c>).</summary>
    Near,

    /// <summary>Rested in the zone for the dwell.</summary>
    Dwell,

    /// <summary>The trigger pressed in the zone.</summary>
    Squeeze,
}

/// <summary>
/// One visit of a held item to a friend's mouth or chest, for the log line as it ends: how long each condition of the
/// dwell was closed and what was said, so a visit that stayed silent says why (#112).
/// </summary>
public sealed class HandOverVisit
{
    private float seconds,
        zone,
        handMoving,
        feederMoving,
        friendMoving,
        placeOff,
        notLooking,
        ownSlot,
        trigger,
        ring,
        standing;
    private float nearest = float.PositiveInfinity;
    private float nearestPlace = float.PositiveInfinity;
    private int refusals,
        nearRefusals,
        dwellRefusals,
        squeezeRefusals;
    private bool applied;

    public bool Open { get; private set; }

    /// <summary>One frame of the visit, with the arguments <see cref="HandOver.Update"/> got and its answer.</summary>
    public void Note(
        HandOverState state,
        bool inZone,
        bool triggerDown,
        bool handStill,
        bool onOwnSlot,
        float feederSpeed,
        float friendSpeed,
        float placeGap,
        float gap,
        bool looking,
        float dt,
        HandOverRefusal refusedBy = HandOverRefusal.None
    )
    {
        Open = true;
        seconds += dt;
        zone += inZone ? dt : 0f;
        handMoving += handStill ? 0f : dt;
        feederMoving += HandOver.Still(feederSpeed) ? 0f : dt;
        friendMoving += HandOver.Still(friendSpeed) ? 0f : dt;
        placeOff +=
            placeGap <= (inZone ? HandOver.PlaceRadius : HandOver.NearPlaceRadius) ? 0f : dt;
        notLooking += looking ? 0f : dt;
        ownSlot += onOwnSlot ? dt : 0f;
        trigger += triggerDown ? dt : 0f;
        ring += state == HandOverState.Hint ? dt : 0f;
        standing += state == HandOverState.Refused ? dt : 0f;
        refusals += state == HandOverState.Refuse ? 1 : 0;
        nearRefusals += refusedBy == HandOverRefusal.Near ? 1 : 0;
        dwellRefusals += refusedBy == HandOverRefusal.Dwell ? 1 : 0;
        squeezeRefusals += refusedBy == HandOverRefusal.Squeeze ? 1 : 0;
        applied |= state == HandOverState.Apply;
        nearest = Math.Min(nearest, gap);
        nearestPlace = Math.Min(nearestPlace, placeGap);
    }

    /// <summary>The visit's line, and a clean slate for the next.</summary>
    public string End()
    {
        string line = FormattableString.Invariant(
            $"{seconds:0.00} s, {zone:0.00} s in the zone, nearest {nearest:0.00} m, its place {nearestPlace:0.00} m; closed for: hand moving {handMoving:0.00} s, feeder {feederMoving:0.00} s, friend {friendMoving:0.00} s, place off {placeOff:0.00} s, not looking {notLooking:0.00} s, own slot {ownSlot:0.00} s, trigger {trigger:0.00} s; said: ring {ring:0.00} s, refused {refusals} time(s) (near {nearRefusals}, dwell {dwellRefusals}, squeeze {squeezeRefusals}), refusal standing {standing:0.00} s, applied {applied}"
        );
        seconds = zone = handMoving = feederMoving = friendMoving = 0f;
        placeOff = notLooking = ownSlot = trigger = ring = standing = 0f;
        nearest = nearestPlace = float.PositiveInfinity;
        refusals = nearRefusals = dwellRefusals = squeezeRefusals = 0;
        applied = false;
        Open = false;
        return line;
    }
}

/// <summary>
/// Feeding or healing a friend as a hand-over, never by passing close: the item rests at their mouth (food) or on
/// their chest (a bandage) for <see cref="Dwell"/>, or the trigger is squeezed there. A trigger already held when the item arrives (eating on the way,
/// another use) does not count until it is let go and pressed again in the zone. While armed in the zone the
/// trigger belongs to the hand-over, so it must not also start the item's own use (<see cref="SuppressPrimary"/>).
/// An item that kills the friend (<see cref="SqueezeOnly"/>) waits for the squeeze.
/// </summary>
public sealed class HandOver
{
    private bool armed;
    private bool refused;

    /// <summary>The trigger is the hand-over's this frame: the caller keeps it from the item's primary use.</summary>
    public bool SuppressPrimary { get; private set; }

    /// <summary>Which rule gave this frame's <see cref="HandOverState.Refuse"/>, None on any other frame.</summary>
    public HandOverRefusal RefusedBy { get; private set; }

    /// <summary>Seconds an applying hand may wobble out of the zone, trigger still held, before the hand-over ends
    /// (MP run 15: a frame's wobble past the mouth ended the feed for good, the trigger never re-armed).</summary>
    public float Grace = 0.4f;

    /// <summary>Seconds the item must stay in the zone to apply with no trigger (food at a friend's mouth, as at your
    /// own); 0 needs the trigger.</summary>
    public float Dwell;

    /// <summary>The item kills whoever it is used on (the ritual dagger): the dwell never applies it, only a trigger
    /// pressed in the zone does. It still rings, and a friend who cannot take it is still refused on the dwell.</summary>
    public bool SqueezeOnly;

    /// <summary>The <see cref="Dwell"/> uses the item only with the view on them (<see cref="Watches"/>):
    /// food at a friend's mouth (#372, a drink pressed on them, chest to chest, fed them while the player looked away).
    /// Once it has applied, a glance aside ends nothing; a trigger and a refusal need no look.</summary>
    public bool DwellNeedsLook;

    /// <summary>Food rests this long at a friend's mouth before it feeds (issue #14: the squeeze it needed was the
    /// hard part).</summary>
    public const float MouthDwell = 0.3f;

    /// <summary>A healing item rests this long on a friend's chest before it is used: as long as pressing it to your
    /// own body (<see cref="SelfUseDwell.BodyDwell"/>), issues #45 and #147.</summary>
    public const float ChestDwell = SelfUseDwell.BodyDwell;

    public static float DwellAt(bool chest) => chest ? ChestDwell : MouthDwell;

    /// <summary>The feeder's level speed (m/s) under which the dwell counts: walking up to a friend with food at chest
    /// height must not feed them (#93, MP run 13); a squeeze still feeds at once.</summary>
    public const float StillSpeed = 0.5f;

    /// <summary>The hand is on your own slot or a pack that takes the item: a use on the friend gives way, or stowing
    /// next to them would spend it (#147), unless the trigger says otherwise. A refusal spends nothing, so an item they
    /// cannot take is still refused there (#112: a Compass at a friend's mouth, the hand on the belt, and no cue at all).
    /// In a friend's zone (<paramref name="inFriendZone"/>) the hand-over wins: from their side their mouth can sit in your
    /// slot's reach, and the rest there fed nothing and said nothing (#119, rig 2 at 1.10). A pack's wheel slice that would
    /// take it (<paramref name="packTakes"/>) still wins there: stashing into a pack at their side brings food past their face.</summary>
    public static bool YieldsToOwnSlot(
        bool usable,
        bool trigger,
        bool slotTakes,
        bool inFriendZone,
        bool packTakes
    ) => usable && !trigger && (packTakes || (slotTakes && !inFriendZone));

    public static bool Still(float levelSpeed) => levelSpeed < StillSpeed;

    /// <summary>Both the feeder and the friend: a friend who walks into food held out is not being fed either.</summary>
    public static bool Still(float feederSpeed, float friendSpeed) =>
        Still(feederSpeed) && Still(friendSpeed);

    /// <summary>The feed zone (m): how near the item's nearest point comes to the mouth, and how near it would be at its
    /// controller-held place (<see cref="FeedZone.PlaceGap"/>) for the dwell to count: the player holds it there, it did
    /// not only come to rest there. The body weld keeps an item on a friend with the controller elsewhere (#119: 0.63 m
    /// off, fed in 1.15 s).</summary>
    public const float PlaceRadius = 0.22f;

    /// <summary>The same two measures just outside the zone, out to where a press says "closer": a hand offering the item
    /// there, not one whose item a friend's body keeps while it is elsewhere.</summary>
    public const float NearPlaceRadius = 0.45f;

    /// <summary>A visit to the near band ends only this far (m) past it: a wobble over its edge refuses nothing twice.</summary>
    public const float NearExitMargin = 0.05f;

    /// <summary>The near band's refusal, and a dwell that needs the look (<see cref="DwellNeedsLook"/>), come with the view
    /// at most this far (degrees) off the spot, or off their face.</summary>
    public const float NearLookDegrees = 45f;

    /// <summary>The view is on a friend: on the <paramref name="spot"/> the item goes to, or on their
    /// <paramref name="face"/>. The mouth's spot is the head bone, at the chin, 0.34 m under a level look: with the eye
    /// 0.42 m from it (b66) that is 54 degrees off a player who looks their friend in the eyes.</summary>
    public static bool Watches(
        System.Numerics.Vector3 eye,
        System.Numerics.Vector3 forward,
        System.Numerics.Vector3 spot,
        System.Numerics.Vector3 face
    ) => Math.Min(Off(forward, spot - eye), Off(forward, face - eye)) <= NearLookDegrees;

    private static float Off(System.Numerics.Vector3 a, System.Numerics.Vector3 b) =>
        MathF.Acos(
            Math.Clamp(
                System.Numerics.Vector3.Dot(a, b) / Math.Max(a.Length() * b.Length(), 1e-6f),
                -1f,
                1f
            )
        ) * (180f / MathF.PI);

    /// <summary>A friend's body holds the item off the spot its controller has reached: it cannot get closer, and
    /// letting go would only snap it inside them (#116, #119), so it counts as there (#112: a Frisbee 0.24 m off on a
    /// 0.22 m zone, with the hand 1.00 m short).</summary>
    public static bool HeldOffAtSpot(bool keptByThem, float placeGap) =>
        keptByThem && placeGap <= PlaceRadius;

    /// <summary>How far the item is from a friend's mouth for the near band (<see cref="NearPlaceRadius"/>): its own
    /// nearest point, or, while their body holds it off, the nearer of that and its place on the controller, as at the
    /// mouth (<see cref="HeldOffAtSpot"/>). Kept 0.47 m off with its place 0.33 m away, a Compass got no word at all (#112).</summary>
    public static float NearGap(bool keptByThem, float itemGap, float placeGap) =>
        keptByThem ? Math.Min(itemGap, placeGap) : itemGap;

    private bool applying;
    private float outFor;
    private float inFor;

    /// <summary>The item has rested in the zone, still and at its place, for the whole <see cref="Dwell"/> this visit:
    /// the MP self-test's proof that a squeeze-only item sat through the dwell (#224), which Hint alone does not show.</summary>
    public bool DwellReached => Dwell > 0f && inFor >= Dwell;

    /// <summary>The dwell applied or refused on this visit to the zone.</summary>
    private bool dwelt;

    /// <summary>Seconds at rest just outside the zone, and whether this visit to it or the zone has been refused.</summary>
    private float nearFor;
    private bool nearRefused;

    /// <param name="usable">The friend can take the item (canUseOnFriend).</param>
    /// <param name="ownUse">The item has a trigger use of its own (a torch, a spool): when it is not
    /// <paramref name="usable"/> there is no hand-over at all, so its trigger stays its own and nothing is refused.</param>
    /// <param name="dt">Seconds since the last update, for the <see cref="Grace"/>; 0 gives none.</param>
    /// <param name="still">The feeder and the friend are nearly still (<see cref="Still(float, float)"/>): the
    /// <see cref="Dwell"/> only counts then, and starts over when one moves before it is done.</param>
    /// <param name="placeGap">The item at its controller-held place from the mouth or chest (m,
    /// <see cref="FeedZone.PlaceGap"/>): the <see cref="Dwell"/> only counts within <see cref="PlaceRadius"/>. The
    /// trigger does not read it.</param>
    /// <param name="nearGap">The item from the nearest friend's mouth or chest (m): out of the zone, within
    /// <see cref="NearPlaceRadius"/> it is just short of it (<see cref="NearStep"/>).</param>
    /// <param name="looking">The view is on them (<see cref="Watches"/>).</param>
    public HandOverState Update(
        bool inZone,
        bool trigger,
        bool usable,
        bool ownUse = false,
        float dt = 0f,
        bool still = true,
        float placeGap = 0f,
        float nearGap = float.PositiveInfinity,
        bool looking = true
    )
    {
        RefusedBy = HandOverRefusal.None;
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
            if (nearGap > NearPlaceRadius + NearExitMargin)
                nearRefused = false;
            if (nearGap <= NearPlaceRadius && !inZone && (usable || !ownUse))
                return NearStep(trigger, usable, dt, still && placeGap <= NearPlaceRadius, looking);
            nearFor = 0f;
            return HandOverState.None;
        }
        // In the zone's stay ring with the place off it the dwell cannot count: for an item they cannot take the near band
        // speaks there instead (#112: kept 0.27 m off, its place 0.25 m, 3 s with nothing said). Food keeps its old path.
        bool placeOff = placeGap > PlaceRadius;
        if (usable || !placeOff)
            nearFor = 0f;
        var state = Step(trigger, usable);
        if (Dwell > 0f && state is HandOverState.None or HandOverState.Hint)
            state = DwellStep(
                usable,
                state,
                dt,
                still && placeGap <= PlaceRadius && (looking || !usable || !DwellNeedsLook)
            );
        if (placeOff && !usable && state == HandOverState.None && nearGap <= NearPlaceRadius)
            state = NearStep(trigger, usable, dt, still && placeGap <= NearPlaceRadius, looking);
        applying = state == HandOverState.Apply;
        nearRefused |= state == HandOverState.Refuse;
        return state;
    }

    /// <summary>Just short of the zone with the trigger up, for <see cref="Dwell"/>: say so instead of nothing (#112).
    /// An item they can take gets the ring on the spot for as long as it rests there; one they cannot is refused once
    /// per visit, and only with the view on the spot: it is a cue, and an arm resting past a friend asked nothing. After
    /// that the refusal stands (<see cref="HandOverState.Refused"/>) while it rests there: a buzz every second is no
    /// answer to an item pressed on a friend, and nothing at all reads as a hand-over still to come. The
    /// rings stay silent, so they need no look. The trigger stays the item's own here, and its own refusal speaks
    /// (<see cref="Context"/>).</summary>
    private HandOverState NearStep(bool trigger, bool usable, float dt, bool counts, bool looking)
    {
        if (trigger || !counts)
        {
            nearFor = 0f;
            return HandOverState.None;
        }
        nearFor += dt;
        if (nearFor < Dwell)
            return HandOverState.None;
        if (usable)
            return HandOverState.Hint;
        if (nearRefused)
            return HandOverState.Refused;
        if (!looking)
            return HandOverState.None;
        nearRefused = true;
        RefusedBy = HandOverRefusal.Near;
        return HandOverState.Refuse;
    }

    /// <summary>Held in the zone for <see cref="Dwell"/>: an item they can take is applied for as long as it stays;
    /// one they cannot is refused once per visit, even if the near band already did, and the refusal then stands, as does
    /// the near band's while it waits. Anything but <paramref name="counts"/> restarts a dwell not yet done.</summary>
    private HandOverState DwellStep(bool usable, HandOverState state, float dt, bool counts)
    {
        if (counts)
            inFor += dt;
        else if (inFor < Dwell)
            inFor = 0f;
        if (inFor < Dwell)
            return !usable && nearRefused ? HandOverState.Refused : state;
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

    private HandOverState Step(bool trigger, bool usable)
    {
        if (!trigger)
        {
            armed = true;
            refused = false;
            // Only an item the friend can take claims the trigger; anything else keeps it until a refused press.
            SuppressPrimary = usable;
            return usable ? HandOverState.Hint : HandOverState.None;
        }
        SuppressPrimary = armed && usable;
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

    /// <summary>
    /// The refusal a player needs for the held item: at a friend's mouth or chest, the context is a hand-over, so any
    /// refusal of the item's own use there says "can't feed this" (CantUse); elsewhere the item's own reason stands
    /// (MP run 22: a piton at the host's mouth said NoWall).
    /// </summary>
    public static DenyReason ContextReason(DenyReason own, bool atFriendMouth) =>
        atFriendMouth && own != DenyReason.None ? DenyReason.CantUse : own;

    /// <summary>
    /// The refusal for a press of the held item, given where it is: at a friend's mouth or chest with an item they
    /// cannot take, CantUse (<see cref="ContextReason(DenyReason, bool)"/>); just beside it
    /// (<paramref name="nearFriendMouth"/>, out to a little past the feed zone), the own-mouth eat refusal becomes
    /// "closer" (OutOfReach) with <paramref name="hintAtFriendMouth"/> set, so the ring points at the friend's mouth
    /// instead of the player's own (MP run 26: NotHere there; silencing it left a squeeze beside a friend's face
    /// with no cue at all). Anything else stands, and so does every refusal while the hand's laser is on a pocket
    /// panel row (<paramref name="onPanelRow"/>): that refusal is the panel's (PocketFull), not the hand-over's.
    /// </summary>
    public static DenyReason Context(
        DenyReason own,
        bool atFriendMouth,
        bool nearFriendMouth,
        out bool hintAtFriendMouth,
        bool onPanelRow = false
    )
    {
        hintAtFriendMouth = false;
        if (onPanelRow)
            return own;
        if (atFriendMouth)
            return ContextReason(own, true);
        if (nearFriendMouth && own == DenyReason.NotHere)
        {
            hintAtFriendMouth = true;
            return DenyReason.OutOfReach;
        }
        return own;
    }

    public void Reset()
    {
        EndZone();
        nearFor = 0f;
        nearRefused = false;
    }

    /// <summary>Ends this time in the zone, its grace and any use it holds, at once: the hand reached your own slot
    /// (#147), and a release there must not be refused as mid-use. The near band's visit is not over, so its refusal
    /// stays spent (<see cref="Reset"/> ends both).</summary>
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
