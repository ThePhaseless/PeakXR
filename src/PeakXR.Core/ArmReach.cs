using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Arm-length calibration: maps the player's reach onto the avatar's. The scout's shoulders sit about 0.47 m under
/// and 0.2 m behind its eyes (a person's about 0.25 m and 0.08 m) with 0.605 m of arm, so hands a person holds
/// comfortably in front of the chest are out of its reach, and a lean (whose bend moves the shoulders about half
/// as far as the eyes) puts them further out: run 28 had the controllers 0.86 m from the leaned shoulders and
/// the arms locked straight. Close in, the hand stays exactly on the controller; past a knee, distance from the
/// avatar's shoulder is compressed smoothly so the player's longest measured reach lands on the avatar's
/// slightly bent full reach. The hand keeps the controller's direction from the shoulder and its rotation.
/// </summary>
public static class ArmReach
{
    /// <summary>Fraction of the straight arm the avatar reaches at most: the elbow keeps a natural ~30 degree
    /// bend instead of locking (and flipping) straight.</summary>
    public const float BentReach = 0.97f;

    /// <summary>Fraction of the bent reach within which the hand is exactly on the controller.</summary>
    public const float Knee = 0.8f;

    /// <summary>Player reach bounds, in bent avatar reaches. Below the minimum nothing needs compressing; above
    /// the maximum a sample is a warp or a lagging view, not an arm (and the curve would turn back).</summary>
    public const float MinPlayer = 1.1f;

    public const float MaxPlayer = 1.9f;

    /// <summary>
    /// Distance of the avatar's hand from its shoulder for a controller <paramref name="distance"/> from it.
    /// Identity up to the knee, then a cubic easing (slope 1 at the knee, 0 at the player's reach, monotone)
    /// up to the bent reach, which it never passes.
    /// </summary>
    public static float Map(float distance, float avatarReach, float playerReach)
    {
        float r = avatarReach * BentReach;
        float p = PlayerReach(avatarReach, playerReach);
        // The cubic stays monotone while its start slope (p - k) / (r - k) is at most 3.
        float k = MathF.Min(r * Knee, (3f * r - p) * 0.5f);
        if (distance <= k)
            return distance;
        if (distance >= p)
            return r;
        float m = (p - k) / (r - k);
        float t = (distance - k) / (p - k);
        return k + (r - k) * t * (m + t * (3f - 2f * m + t * (m - 2f)));
    }

    /// <summary>The controller distance from the shoulder at which <see cref="Map"/> reaches the bent arm: the
    /// learned <paramref name="playerReach"/> held within the player bounds.</summary>
    public static float PlayerReach(float avatarReach, float playerReach)
    {
        float r = avatarReach * BentReach;
        // NaN fails every comparison and would pass a clamp: treat it as not learned yet.
        return Math.Clamp(playerReach >= 0f ? playerReach : 0f, r * MinPlayer, r * MaxPlayer);
    }

    /// <summary>
    /// How far from the shoulder a controller may be before the avatar's hand really cannot follow it (the ghost
    /// hand's reach): the player's own reach while the map carries the hand (<paramref name="mapWeight"/> 1, an empty
    /// hand standing), the bare arm while it does not (0, holding or climbing). A resting hand past the bare arm is
    /// still on the map: the scout's low, set-back shoulders and a rig above x1 put it there (run 17).
    /// </summary>
    public static float GhostReach(float avatarReach, float playerReach, float mapWeight)
    {
        float w = mapWeight >= 0f ? MathF.Min(mapWeight, 1f) : 0f;
        return avatarReach + (PlayerReach(avatarReach, playerReach) - avatarReach) * w;
    }

    /// <summary>Longest the local player's drawn arm (avatar.local's DrawnHands, drawing only) is stretched, as a
    /// multiple of the arm. The scout's shoulders sit about 0.22 m lower and 0.12 m further back from the eyes than a
    /// person's, so hands held in front of the face are 0.75-0.8 m from them against a 0.6 m arm (a 1.3x stretch);
    /// 1.5x covers every reach short of a full overhead stretch.</summary>
    public const float MaxDrawnStretch = 1.5f;

    /// <summary>How far from the shoulder the drawn hand can follow its controller.</summary>
    public static float DrawnReach(float avatarReach) => avatarReach * MaxDrawnStretch;

    /// <summary>
    /// Factor the drawn arm is scaled by about its shoulder so a hand <paramref name="hand"/> from the shoulder is
    /// drawn where its controller is (<paramref name="controller"/> from the shoulder), out to
    /// <see cref="DrawnReach"/>: never shorter than the arm, never past <see cref="MaxDrawnStretch"/> (a hand lagging
    /// near the shoulder is not blown up), and eased in by <paramref name="weight"/> (the arms' tracked weight).
    /// </summary>
    public static float DrawnStretch(float hand, float controller, float avatarReach, float weight)
    {
        if (!(hand > 1e-4f) || !(controller > 0f) || !(weight > 0f))
            return 1f;
        float k = Math.Clamp(
            MathF.Min(controller, DrawnReach(avatarReach)) / hand,
            1f,
            MaxDrawnStretch
        );
        return 1f + (k - 1f) * MathF.Min(weight, 1f);
    }

    /// <summary>Share of its two bones a holding arm is drawn at before they are drawn longer (<see cref="HeldBones"/>):
    /// as far under <see cref="BentReach"/> as that is under the straight arm, which eases one into the other.</summary>
    public const float HeldKnee = 2f * BentReach - 1f;

    /// <summary>Stretch (<see cref="DrawnStretch"/>) from which a holding arm's longer bones fade out, back to a straight
    /// arm at <see cref="MaxDrawnStretch"/>: a hand that far out is a person's straight arm too.</summary>
    public const float HeldFar = 1.2f;

    /// <summary>
    /// Factor the drawn bones of an arm that holds an item are lengthened by, the hand staying where it is, so the elbow
    /// keeps the bend an empty hand's has. The item sits on its controller, which the scout's arm is mostly a few
    /// centimetres too short for (0.62-0.66 m against 0.605, #199), so that arm was drawn straight from any hold in front
    /// of the body. <paramref name="chord"/> is the shoulder to hand distance over the two bones (1 straight): nothing up
    /// to <see cref="HeldKnee"/>, then easing to 1 / <see cref="BentReach"/>, 3 percent, on a straight arm;
    /// <paramref name="stretch"/> is the arm's <see cref="DrawnStretch"/>.
    /// </summary>
    public static float HeldBones(float chord, float stretch)
    {
        float t = (MathF.Min(chord, 1f) - HeldKnee) / (1f - HeldKnee);
        if (!(t > 0f))
            return 1f;
        float bent = HeldKnee + (1f - HeldKnee) * (t - 0.5f * t * t);
        float far = Math.Clamp((stretch - HeldFar) / (MaxDrawnStretch - HeldFar), 0f, 1f);
        return 1f + (MathF.Min(chord, 1f) / bent - 1f) * (1f - far);
    }

    /// <summary>Most the drawn hand moves off its stretched arm's line onto its target, metres: the stretch keeps the
    /// ragdoll arm's direction, which a free carry can point away from the item it holds (#23).</summary>
    public const float MaxDrawnNudge = 0.08f;

    /// <summary>
    /// The world offset that moves the drawn <paramref name="hand"/> (as stretched) onto its <paramref name="target"/>,
    /// at most <see cref="MaxDrawnNudge"/> and eased in by <paramref name="weight"/> like the stretch;
    /// <paramref name="miss"/> is how far it is still left off.
    /// </summary>
    public static Vector3 DrawnNudge(Vector3 hand, Vector3 target, float weight, out float miss)
    {
        var off = target - hand;
        float d = off.Length();
        float n = MathF.Min(d, MaxDrawnNudge) * Math.Clamp(weight, 0f, 1f);
        miss = d - n;
        return d > 1e-6f ? off * (n / d) : Vector3.Zero;
    }

    /// <summary>
    /// How far a held item's grip rides out past the ragdoll hand it is welded to, world offset: an arm that cannot
    /// reach its controller left the item that far short of it (#23: 0.12 m standing still, the arm 0.60 m). Out along
    /// the shoulder-to-<paramref name="bone"/> line by the arm's shortfall, never past <see cref="DrawnReach"/>, so the
    /// item sits on its controller and the drawn arm stretched to it holds it; zero within reach.
    /// </summary>
    public static Vector3 HeldShift(Vector3 shoulder, Vector3 bone, float avatarReach)
    {
        var off = bone - shoulder;
        float d = off.Length();
        float shift = Math.Clamp(d - avatarReach, 0f, DrawnReach(avatarReach) - avatarReach);
        return shift > 0f ? off * (shift / d) : Vector3.Zero;
    }

    /// <summary>Metres a held item's weld anchor must move before it is written again: each write may rebuild the
    /// joint's frame from where the bodies are now, so writing every tick let the item's rest rotation creep (#23).</summary>
    public const float AnchorStep = 0.002f;

    /// <summary>The weld anchor at <paramref name="next"/> is more than <see cref="AnchorStep"/> from
    /// <paramref name="current"/>.</summary>
    public static bool AnchorMoved(Vector3 current, Vector3 next) =>
        Vector3.DistanceSquared(current, next) > AnchorStep * AnchorStep;

    /// <summary>
    /// How much of <see cref="HeldShift"/> applies: while both hands hold the item (<paramref name="joined"/>) it
    /// fades out as the two-hand pose (<paramref name="twoWeight"/>) fades in, and after the second hand lets go it
    /// comes back with the hold's <paramref name="handoff"/> ease, so neither edge snaps the item up to 0.3 m. None
    /// while two hands hold it without that pose (<paramref name="twoHandHold"/>, a join the hold refused). It fades
    /// out the same way as the item hand's grip on the world (a handle, rope or vine) eases in (<paramref name="anchored"/>):
    /// that hand is drawn on its ragdoll hand, so the item must sit there too (#23).
    /// </summary>
    public static float HeldShiftWeight(
        bool joined,
        float twoWeight,
        bool twoHandHold,
        float handoff,
        float anchored = 0f
    ) =>
        (
            joined ? 1f - Math.Clamp(twoWeight, 0f, 1f)
            : twoHandHold ? 0f
            : Math.Clamp(handoff, 0f, 1f)
        ) * (1f - Math.Clamp(anchored, 0f, 1f));

    /// <summary>
    /// A drawn hand stays on its ragdoll hand instead of stretching to a target: its grip holds the world
    /// (<paramref name="worldGrip"/>), both hands hold the item (<paramref name="twoHand"/>), or the item is held in the
    /// game's own frame (not <paramref name="ourFrame"/>: <c>Avatar.ItemsFollowHand</c> off), whose weld holds the hand on
    /// it (<paramref name="gameWelds"/>: a weld joins this hand to the item, read from the joints). Only a hand holding
    /// the item alone in our frame, or an empty one, stretches (#23).
    /// </summary>
    public static bool DrawnOnRagdoll(
        bool item,
        bool twoHand,
        bool ourFrame,
        bool gameWelds,
        bool worldGrip
    ) => worldGrip || (item && (twoHand || (!ourFrame && gameWelds)));

    /// <summary><see cref="GhostReach"/> while the arm is drawn stretched: the ghost shows only past where the
    /// drawn hand can follow.</summary>
    public static float DrawnGhostReach(float avatarReach, float playerReach, float mapWeight) =>
        MathF.Max(GhostReach(avatarReach, playerReach, mapWeight), DrawnReach(avatarReach));

    /// <summary>
    /// How far the real shoulder stands off its animated place, each relative to the hip of its own pose. The IK solves
    /// the arm on the animated shoulder and the ragdoll arm turns with its bones from the real one, so most of this
    /// carries the hand off its target: up to 0.134 m while a stance step unbends a leaning body (#289). Taken off the
    /// IK's target, it lands the real hand there; added to the solved elbow and hand, it puts the places the game pulls
    /// them to (<c>Bodypart.FollowRotation_Position</c>) back on the real arm. <paramref name="weight"/> eases it.
    /// </summary>
    public static Vector3 ShoulderLag(Vector3 animated, Vector3 real, float weight) =>
        (real - animated) * Math.Clamp(weight, 0f, 1f);

    /// <summary>The avatar's hand target for a controller at <paramref name="controller"/>: on the line from
    /// <paramref name="shoulder"/>, at the mapped distance.</summary>
    public static Vector3 Target(
        Vector3 shoulder,
        Vector3 controller,
        float avatarReach,
        float playerReach
    )
    {
        var off = controller - shoulder;
        float d = off.Length();
        return d < 1e-6f ? controller : shoulder + off * (Map(d, avatarReach, playerReach) / d);
    }

    /// <summary>Seconds the map takes to fade in, or out when the body stops being upright.</summary>
    public const float FadeSeconds = 0.3f;

    /// <summary>
    /// One tick of a hand's map weight. Grabbing drops it at once: the item is welded to the controller pose
    /// that same tick, so a hand still fading in from the mapped target would jump and tug. Releasing (and
    /// standing up) fades it back in, moving the hand off the controller smoothly.
    /// </summary>
    public static float StepWeight(float weight, bool holding, bool upright, float dt)
    {
        if (holding)
            return 0f;
        float to = upright ? 1f : 0f;
        float step = dt / FadeSeconds;
        return MathF.Abs(to - weight) <= step ? to : weight + MathF.Sign(to - weight) * step;
    }

    /// <summary>
    /// One tick of a hand's share of the behind-the-back shift. Unlike <see cref="StepWeight"/>, a grab fades it
    /// out over <see cref="FadeSeconds"/> with the held item riding the hand, instead of the 0.32-0.35 m one-tick
    /// jump (#199); releasing and standing up fade it back in.
    /// </summary>
    public static float StepShiftWeight(float weight, bool holding, bool upright, float dt) =>
        StepWeight(weight, false, upright && !holding, dt);
}

/// <summary>
/// Eases a held item's hand weld anchor out toward its shift after a weld or a held-back read. Written in one step,
/// 0 to 0.26 m, the anchor threw a welded torch through a 0.03 m slab in Discrete mode (#295 b34 d1), and a weld's
/// shift can read 0 on its first tick and 0.27 m on the next (b34 e2).
/// </summary>
public sealed class AnchorRideOut
{
    /// <summary>World metres the anchor moves a physics tick while it eases: about 0.6 m/s at 60 Hz, a third of a
    /// 0.03 m slab a tick, so a Discrete item meets its contact instead of passing it.</summary>
    public const float Step = ItemFollow.ProbeSkin;

    /// <summary>Seconds of clear reads after a weld or a held-back read before an arrived anchor stops easing: as
    /// long as the arm's own held-back limit (AvatarPoseDriver.HeldBlockedFresh) lasts.</summary>
    public const float Quiet = 0.3f;

    float _quiet;

    public bool Easing { get; private set; }

    /// <summary>A new weld (anchor at zero) rides out one step a tick.</summary>
    public void Begin()
    {
        Easing = true;
        _quiet = 0f;
    }

    /// <summary>A rejoin the world did not hold back, of an item within <paramref name="rejoin"/> of its place, goes
    /// straight to its shift: eased, it pulled a lit torch 0.27 m off the fuse for 0.3 s (b34 e2). The probe alone
    /// is not enough: a box starting in a slab reads clear with the item 0.4 m short of its place (#295). A weld that
    /// rode a gap of more than a <see cref="Step"/> (<paramref name="ridden"/>, world m) keeps easing: its anchor holds the
    /// item where it lies off the hand, and the jump closed 0.41 m in one solve (#393).</summary>
    public void Rejoined(bool heldBack, float itemGap, float rejoin, float ridden = 0f)
    {
        if (!heldBack && itemGap < rejoin && ridden <= Step)
        {
            Easing = false;
            _quiet = 0f;
        }
    }

    /// <summary>The weld's next hand-local anchor toward <paramref name="want"/> (HeldShift). Held back, it rides no
    /// farther out, and comes back in along the way it went (#206); after a weld or that, at most <see cref="Step"/>
    /// world metres a tick, <paramref name="worldPerLocal"/> being world metres per hand-local unit along the move.
    /// Back in at once, it closed a 0.24 m gap between hand and item through the joint in one solve (#393).</summary>
    public Vector3 Next(Vector3 current, Vector3 want, bool heldBack, float worldPerLocal, float dt)
    {
        float most = Step / MathF.Max(worldPerLocal, 1e-6f);
        if (heldBack)
        {
            Begin();
            float len = current.Length();
            // 1e-5 is Unity's Vector3.normalized cut-off, so this matches the inline clamp it replaces.
            if (len <= 1e-5f)
                return Vector3.Zero;
            float to = MathF.Min(want.Length(), len);
            return current * (MathF.Max(to, len - most) / len);
        }
        if (!Easing)
            return want;
        _quiet += dt;
        var off = want - current;
        float d = off.Length();
        if (d > most)
            return current + off * (most / d);
        if (_quiet >= Quiet)
            Easing = false;
        return want;
    }
}

/// <summary>
/// Learns the player's reach from controller distances to the avatar's shoulder: the longest distance held for
/// <see cref="HoldSeconds"/> (the minimum of a held span), so a one-frame pop, warp or respawn cannot pin it at
/// the cap for the session. Invalid spans (the caller's view is settling after a warp, spawn or takeover),
/// non-finite samples, implausible distances and overhead reaches (from the scout's low shoulder a hand overhead
/// looks about 1 m long) restart the span and teach nothing.
/// </summary>
public sealed class ReachLearner
{
    public const float HoldSeconds = 0.2f;

    /// <summary>Rise over distance above which a reach counts as overhead (30 degrees above the shoulder).</summary>
    public const float MaxRise = 0.5f;

    /// <summary>The learned reach (m), 0 until a span has been held.</summary>
    public float Reach { get; private set; }

    float _spanMin = float.MaxValue;
    float _spanTime;

    /// <summary>Forgets the reach, e.g. after a world-scale change: it was learned in the old world units.</summary>
    public void Reset()
    {
        Reach = 0f;
        _spanMin = float.MaxValue;
        _spanTime = 0f;
    }

    /// <summary>A world-scale change: the learned reach moves into the new world units (<paramref name="factor"/> =
    /// new scale / old), so Auto's small rescales do not throw away what was learned. A held span starts over.</summary>
    public void Rescale(float factor)
    {
        if (!(factor > 0f) || float.IsInfinity(factor))
        {
            Reset();
            return;
        }
        Reach *= factor;
        _spanMin = float.MaxValue;
        _spanTime = 0f;
    }

    /// <param name="distance">Controller to avatar shoulder (m).</param>
    /// <param name="rise">How far the controller is above the shoulder (m).</param>
    /// <param name="valid">The caller's own gates: upright, empty hand, body at rest, view settled.</param>
    public void Sample(float distance, float rise, float avatarReach, bool valid, float dt)
    {
        float max = avatarReach * ArmReach.BentReach * ArmReach.MaxPlayer;
        if (!valid || !(distance <= max) || !(rise <= MaxRise * distance) || !(dt > 0f))
        {
            _spanMin = float.MaxValue;
            _spanTime = 0f;
            return;
        }
        _spanMin = MathF.Min(_spanMin, distance);
        _spanTime += dt;
        if (_spanTime < HoldSeconds)
            return;
        Reach = MathF.Max(Reach, _spanMin);
        _spanMin = float.MaxValue;
        _spanTime = 0f;
    }
}
