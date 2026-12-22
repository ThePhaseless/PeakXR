using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The measures behind an arm held out at a friend in trouble (#70): the shoulder estimated under the tracked neck and
/// turned with the head, how far the hand is out from it, and what the game's own reach would say (within 4 m and 60
/// degrees of the look, CharacterGrabbing.Reach, :247-280). <see cref="PalmReach"/> holds the rules. Tracking space,
/// metres.
/// </summary>
public static class ReachOut
{
    /// <summary>How much less stretch (fraction of the arm) an acquired pick keeps.</summary>
    public const float StretchExit = 0.10f;

    /// <summary>Seconds an armed pointed pick (a backpack, a loose item) survives after it is lost.</summary>
    public const float Grace = 0.25f;

    /// <summary>A pick is acquired only with the grip below this.</summary>
    public const float OpenGrip = 0.3f;

    /// <summary>Friends up to here are offered: 4-6 m gets the OutOfReach cue.</summary>
    public const float SearchRange = SocialIntent.ReachRange + 2f;

    /// <summary>The right shoulder from the neck pivot in the body frame; x is mirrored for the left.</summary>
    public static readonly Vector3 ShoulderFromNeck = new(0.18f, -0.15f, 0f);

    public static Vector3 Shoulder(Vector3 neck, float bodyYawDeg, bool left)
    {
        float x = left ? -ShoulderFromNeck.X : ShoulderFromNeck.X;
        float r = bodyYawDeg * UnityQuat.Deg2Rad;
        float s = MathF.Sin(r);
        float c = MathF.Cos(r);
        var z = ShoulderFromNeck.Z;
        return neck + new Vector3(x * c + z * s, ShoulderFromNeck.Y, z * c - x * s);
    }

    /// <summary>Shoulder to hand as a fraction of the arm; 0 for a bad arm.</summary>
    public static float Stretch(Vector3 shoulder, Vector3 hand, float arm) =>
        arm > 0f && !float.IsInfinity(arm) ? Vector3.Distance(shoulder, hand) / arm : 0f;

    /// <summary>Degrees between the shoulder-to-hand line and the shoulder-to-target line; 180 for a zero-length leg.</summary>
    public static float AimDegrees(Vector3 shoulder, Vector3 hand, Vector3 target)
    {
        var a = hand - shoulder;
        var b = target - shoulder;
        float la = a.Length();
        float lb = b.Length();
        if (la < 1e-5f || lb < 1e-5f)
            return 180f;
        float cos = Math.Clamp(Vector3.Dot(a, b) / (la * lb), -1f, 1f);
        return MathF.Acos(cos) * UnityQuat.Rad2Deg;
    }

    /// <summary>Why the game's reach would not catch this friend, or None. The plugin never runs the reach-out
    /// while climbing, so climbing is not an input.</summary>
    public static DenyReason Verdict(bool holdingItem, Vector3 look, Vector3 toFriend)
    {
        if (holdingItem)
            return DenyReason.HandsFull;
        if (toFriend.Length() > SocialIntent.ReachRange)
            return DenyReason.OutOfReach;
        return SocialIntent.ReachSees(look, toFriend) ? DenyReason.None : DenyReason.WrongAngle;
    }
}

/// <summary>
/// One hand's pick by angle: which target it points at, with hysteresis on angle and stretch, a dwell before it arms and
/// a grace after it is lost, so a swing never arms and a wobble keeps <see cref="ArmedFriend"/>. A friend
/// (<see cref="PalmReach"/>), a pointed backpack (PackDrop.Point*) or a pointed item (<see cref="PointPick"/>).
/// <see cref="ArmedNow"/> leaves the grace out: a pick lost while the grip is half closed stays lost, since re-acquiring
/// needs an open hand (#79). Per frame: <see cref="Begin"/>, one <see cref="Offer"/> per target, then
/// <see cref="Step"/>. Allocation-free.
/// </summary>
public sealed class ReachOutTracker
{
    readonly float acquireDegrees;
    readonly float holdDegrees;
    readonly float dwell;
    readonly float grace;
    readonly float switchDegrees;

    /// <param name="switchDegrees">A ready pick this many degrees nearer the aim than the current one takes over;
    /// infinity keeps the current one while it holds (a pointed item, PointPick).</param>
    public ReachOutTracker(
        float acquireDegrees,
        float holdDegrees,
        float dwell,
        float grace,
        float switchDegrees = float.PositiveInfinity
    )
    {
        this.switchDegrees = switchDegrees;
        this.acquireDegrees = acquireDegrees;
        this.holdDegrees = holdDegrees;
        this.dwell = dwell;
        this.grace = grace;
    }

    /// <summary>The current pick (a friend id), -1 none.</summary>
    public int Friend { get; private set; } = -1;

    /// <summary><see cref="Friend"/> once it has held the dwell, or the armed pick lost within the grace; -1 none.</summary>
    public int ArmedFriend { get; private set; } = -1;

    /// <summary>The pick is armed this frame, not a lost pick's grace.</summary>
    public bool ArmedNow => Friend >= 0 && ArmedFriend == Friend;

    float pickAt;
    bool armed;

    bool curOffered;
    float curAngle;
    bool curInRange;

    int best = -1;
    float bestAngle;
    bool bestInRange;

    int lostFriend = -1;
    float lostAt;
    float lostPickAt;
    bool lostArmed;

    public void Begin()
    {
        curOffered = false;
        best = -1;
    }

    /// <summary>One friend this frame, at the smallest angle of its parts.</summary>
    public void Offer(int friend, float angleDeg, bool inRange)
    {
        if (friend < 0)
            return;
        if (friend == Friend)
        {
            curOffered = true;
            curAngle = angleDeg;
            curInRange = inRange;
            return;
        }
        if (
            best < 0
            || (inRange && !bestInRange)
            || (inRange == bestInRange && angleDeg < bestAngle)
        )
        {
            best = friend;
            bestAngle = angleDeg;
            bestInRange = inRange;
        }
    }

    /// <param name="stretch">Shoulder to hand over the arm.</param>
    /// <param name="enterStretch">The stretch that acquires.</param>
    /// <param name="open">The grip is open enough to acquire.</param>
    public void Step(float stretch, float enterStretch, bool open, float now)
    {
        bool holds =
            Friend >= 0
            && curOffered
            && curAngle <= holdDegrees
            && stretch >= enterStretch - ReachOut.StretchExit;
        bool canAcquire =
            open && stretch >= enterStretch && best >= 0 && bestAngle <= acquireDegrees;
        if (
            canAcquire
            && (
                !holds
                || (!curInRange && bestInRange)
                || (bestAngle + switchDegrees < curAngle && (bestInRange || !curInRange))
            )
        )
        {
            // Before Lose, which overwrites lost*: B to A to B within Grace keeps B's dwell.
            float pick = best == lostFriend && now - lostAt <= grace ? lostPickAt : now;
            if (Friend >= 0)
                Lose(now);
            Friend = best;
            pickAt = pick;
        }
        else if (!holds && Friend >= 0)
        {
            Lose(now);
            Friend = -1;
        }

        armed = Friend >= 0 && now - pickAt >= dwell;
        if (armed)
            ArmedFriend = Friend;
        else if (lostArmed && now - lostAt <= grace)
            ArmedFriend = lostFriend;
        else
            ArmedFriend = -1;
    }

    void Lose(float now)
    {
        lostFriend = Friend;
        lostAt = now;
        lostPickAt = pickAt;
        lostArmed = armed;
        armed = false;
    }

    public void Reset()
    {
        Friend = ArmedFriend = best = lostFriend = -1;
        armed = lostArmed = curOffered = false;
    }
}
