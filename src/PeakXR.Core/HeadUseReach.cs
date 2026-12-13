using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>A use at your own head (eating, a balloon, the read, eye to eye) also needs the holding hand itself near
/// the eyes, not only the item: the game's props are big, and their drawn boxes reached the mouth and the commune
/// spot from a hand resting chest-high, 0.53 m from the eyes (#229). Tracking space: real metres at every world scale.</summary>
public static class HeadUseReach
{
    /// <summary>Hand to eyes to start, m: the chest-high hold reads 0.527 (vr.504); food at the mouth 0.11 (vr.12),
    /// eye to eye 0.12 (vr.164), the raised read at most 0.39 (<see cref="RaisedRead"/>, rig x0.8).</summary>
    public const float Enter = 0.40f;

    /// <summary>Hand to eyes to stay under way, m: tremor at the edge does not cancel, a use lowered to the chest does.</summary>
    public const float Exit = 0.45f;

    /// <summary>Hand to eyes to start eating or a balloon, m. Looser than <see cref="Enter"/>, which guards the
    /// lethal read and commune: an eat by mistake costs a meal, not a life. Still under the chest-high 0.527 hold.
    /// Food too big to reach the mouth by its middle from here is measured by its edge instead (<see cref="ByEdge"/>,
    /// #258).</summary>
    public const float FoodEnter = 0.48f;

    /// <summary>Hand to eyes to keep eating, m: still short of the chest-high hold.</summary>
    public const float FoodExit = 0.52f;

    /// <summary>Eyes to the mouth point, m (<see cref="MouthGesture.DefaultOffset"/>).</summary>
    public static readonly float EyesToMouth = MouthGesture.DefaultOffset.Length();

    /// <summary>Food whose drawn middle sits too far from the grip to reach the mouth from a hand within
    /// <see cref="FoodEnter"/> (the half coconut and turkey egg at game size, #258) is measured from its edge nearest
    /// the mouth, not the hand (decision 2026-12-02). That measure is under <see cref="FoodExit"/> whenever the edge
    /// touches the mouth zone, so its edge at the lips alone decides. Smaller food keeps the hand rule, so a chest-high
    /// hold never eats it (#229); by the triangle inequality it can always eat with its middle at the mouth.</summary>
    /// <param name="leadToMiddle">Grip to the drawn middle, real metres.</param>
    public static bool ByEdge(float leadToMiddle) => leadToMiddle + EyesToMouth > FoodEnter;

    /// <summary>Measured by the item's box or middle. Drinks go by their opening, the bugle by its mouthpiece, and the
    /// body press has its own hand rule.</summary>
    public static bool NeedsHand(UseGesture use) =>
        use is UseGesture.Eat or UseGesture.Inflate or UseGesture.Read or UseGesture.Commune;

    /// <summary>
    /// The eyes-to-hand distance less its part along <paramref name="across"/>, metres: <see cref="Read"/> without the
    /// lead, so a book's middle off to the side of the eyes' line does not count (plan assumption 10). The #229 guard is
    /// about a low, close hand, not a side one, so a low hand still reads its full distance. Both vectors are in
    /// tracking space: <paramref name="handFromEyes"/> is <c>VRInput.Hand(left).Position - VRInput.HeadPosition</c>,
    /// and <paramref name="across"/> is the book's width axis, any length. A zero axis reads the full distance.
    /// </summary>
    public static float Beside(Vector3 handFromEyes, Vector3 across)
    {
        float len2 = across.LengthSquared();
        if (len2 < 1e-12f)
            return handFromEyes.Length();
        return (handFromEyes - Vector3.Dot(handFromEyes, across) / len2 * across).Length();
    }

    /// <summary>
    /// The read's reach for a book held by its edge, metres: <see cref="Beside"/> taken at the hand moved onto the open
    /// spread's middle by its lead. Each hand holds the book as the other's mirror, beside the page (#221, #185 round
    /// 8); measured from the middle, a hand off that place (a point behind the page, as round 7's left hold by the spine
    /// was) still reads at the same distance. A lead along the width gives the width-only reach it always had. All
    /// vectors in tracking metres; <paramref name="handToMiddle"/> is the drawn book's middle less the hand point.
    /// </summary>
    public static float Read(Vector3 handFromEyes, Vector3 handToMiddle, Vector3 across) =>
        Beside(handFromEyes + handToMiddle, across);

    /// <summary>Food to your own lips to start eating beside a friend it is held out to, m: on them, not near them.</summary>
    public const float OnLips = 0.04f;

    /// <summary>Whether food near your own mouth is meant for you. Held out to a friend it passes your own face and
    /// rests there as long as a bite takes to start (#119, #359: 0.11 m off your mouth, 0.32 m off theirs), so beside a
    /// friend who can take it, it starts only on your own lips. A use under way rides out.</summary>
    /// <param name="use">The held item's use; a drink's opening is at your mouth only when you drink.</param>
    /// <param name="gap">The item's nearest point to your own mouth, real metres.</param>
    /// <param name="offered">The item is at or just short of a friend's mouth who can take it.</param>
    /// <param name="underWay">The use is held.</param>
    public static bool ForYourself(UseGesture use, float gap, bool offered, bool underWay) =>
        underWay || !offered || !NeedsHand(use) || gap <= OnLips;

    /// <param name="use">The held item's use.</param>
    /// <param name="handToEyes">Tracking-space metres.</param>
    /// <param name="underWay">The use is held (<see cref="SelfUseDwell.Active"/>).</param>
    public static bool HandReaches(UseGesture use, float handToEyes, bool underWay) =>
        !NeedsHand(use)
        || handToEyes
            <= (
                use is UseGesture.Read or UseGesture.Commune ? (underWay ? Exit : Enter)
                : underWay ? FoodExit
                : FoodEnter
            );
}

/// <summary>The item at the mouth or read spot from a resting hand just out of <see cref="HeadUseReach"/>: nothing
/// starts, so say once per rest that the hand has to come up (#229; no silent failures). Past <see cref="Band"/>
/// it stays quiet, so the chest-high hold (0.527 m) that put 48 items in a zone is not told.</summary>
public sealed class ReachNudge
{
    /// <summary>Hand to eyes under which an out-of-reach rest is told, m.</summary>
    public const float Band = 0.5f;

    /// <summary>Seconds the cue shows once per rest.</summary>
    public const float Show = 1.5f;

    /// <summary>Rest before the cue, s: the route's own dwell.</summary>
    public float Dwell = SelfUseDwell.MouthDwell;

    private readonly HandStill still = new();
    private float rested;

    /// <summary>True while the cue shows.</summary>
    /// <param name="hand">The holding hand (<see cref="HandStill.OnBody"/>).</param>
    /// <param name="contact">The item is at the mouth or spot this frame.</param>
    /// <param name="use">The held item's use.</param>
    /// <param name="handToEyes">Tracking-space metres.</param>
    /// <param name="underWay">The use is held.</param>
    /// <param name="dt">Seconds since the last update.</param>
    public bool Update(
        Vector3 hand,
        bool contact,
        UseGesture use,
        float handToEyes,
        bool underWay,
        float dt
    )
    {
        // A move starts a new rest.
        if (!still.Update(hand))
        {
            rested = 0f;
            return false;
        }
        if (rested >= Dwell + Show)
            return false;
        if (!contact || HeadUseReach.HandReaches(use, handToEyes, underWay) || handToEyes >= Band)
        {
            // A cue cut short counts as told for this rest.
            rested = rested >= Dwell ? Dwell + Show : 0f;
            return false;
        }
        rested += dt;
        return rested >= Dwell;
    }

    public void Reset()
    {
        still.Reset();
        rested = 0f;
    }
}

/// <summary>The read hold the self-test plays (vr.165), in Core so its tests pin it against <see cref="HeadUseReach"/>,
/// <see cref="ReadZone"/> and the body slots: with the Book of Bones' ~0.5 m lead (rig x0.8) no hand ahead of the
/// face and within reach puts the middle exactly on the spot, so it aims inside the spot's radius, above and beyond
/// it, and the hand sits out to its own side, clear of the Chest layout's middle slot (#229). Tested for hand-to-middle
/// leads of 0.1 to 0.5 m; a lead under about 0.05 m puts the hand past <see cref="HeadUseReach.Enter"/>.</summary>
public static class RaisedRead
{
    /// <summary>The middle's aim above the read spot, m.</summary>
    public const float AimUp = 0.12f;

    /// <summary>... and beyond it along the head's forward, m (0.144 m off the spot, inside its 0.16 radius).</summary>
    public const float AimAhead = 0.08f;

    /// <summary>The lead's rise above level, degrees.</summary>
    public const float Tilt = 30f;

    /// <summary>The lead's turn across the body, away from the holding hand's side, degrees.</summary>
    public const float Across = 40f;

    /// <summary>Where the book's middle goes.</summary>
    /// <param name="eyes">Tracked eye position.</param>
    /// <param name="forward">Head forward (unit).</param>
    public static Vector3 Aim(Vector3 eyes, Vector3 forward) =>
        ReadZone.Spot(eyes, forward) + forward * AimAhead + Vector3.UnitY * AimUp;

    /// <summary>Unit hand-to-middle direction.</summary>
    /// <param name="forward">Level head forward (unit).</param>
    /// <param name="outward">Level unit toward the holding hand's side.</param>
    public static Vector3 Lead(Vector3 forward, Vector3 outward)
    {
        float tilt = Tilt * UnityQuat.Deg2Rad;
        float across = Across * UnityQuat.Deg2Rad;
        return MathF.Cos(tilt) * (MathF.Cos(across) * forward - MathF.Sin(across) * outward)
            + MathF.Sin(tilt) * Vector3.UnitY;
    }
}
