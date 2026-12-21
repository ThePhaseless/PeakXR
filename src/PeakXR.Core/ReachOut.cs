using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Reach out to help a friend up (#70): an open hand stretched toward a friend in trouble arms the game's own reach,
/// which catches anyone within 4 m and 60 degrees of the look (CharacterGrabbing.Reach, :247-280). The arm line runs
/// from a shoulder estimated under the tracked neck, turned with the head, or from the eyes, so a reach down over a
/// ledge reads as stretched while a hand at the face does not. An open hand hanging at the side passes both gates for
/// a friend climbing almost straight below, since a straight arm down to them is a hanging arm: kept on purpose, a
/// squeeze helps them up (#451). Tracking space, metres.
/// </summary>
public static class ReachOut
{
    /// <summary>The arm learner's yardstick.</summary>
    public const float NominalArm = 0.65f;

    /// <summary>The stretch gate's arm is at least this: an arm learned short early in a session (0.50 m) made the
    /// gate 0.375 m, and after one full stretch 0.60 m (#451).</summary>
    public const float MinArm = 0.75f;
    public const float MaxArm = 0.8f;
    public const float AcquireDegrees = 15f;
    public const float HoldDegrees = 25f;

    /// <summary><c>Social.ReachOutStretch</c>'s default: how much of the arm an open hand must be out to acquire.
    /// 0.75 of an arm learned to its 0.80 m clamp asked a real arm's full length (#451).</summary>
    public const float DefaultStretch = 0.6f;

    /// <summary>The eye line counts only with the hand this far from the eyes (m): nearer, a hand at the face or the
    /// belly lies between the eyes and whoever is ahead or below.</summary>
    public const float EyeLineMin = 0.5f;

    /// <summary>How much less stretch (fraction of the arm) an acquired pick keeps.</summary>
    public const float StretchExit = 0.10f;

    /// <summary>Seconds a pick must hold before a grip counts, and an armed pick survives after it is lost.</summary>
    public const float Dwell = 0.15f;
    public const float Grace = 0.25f;

    /// <summary>A friend this hand armed within this many seconds gets no second acquire tick.</summary>
    public const float ReTick = 1f;

    /// <summary>The arm is learned only while it points within this of the way the head faces.</summary>
    public const float LearnYawDegrees = 45f;

    /// <summary>A pick is acquired, and the arm learned, only with the grip below this.</summary>
    public const float OpenGrip = 0.3f;

    /// <summary>Friends up to here are offered: 4-6 m gets the OutOfReach preview.</summary>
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

    /// <summary>The arm length to judge stretch by: at least <see cref="MinArm"/>, a learned reach clamped.</summary>
    public static float Arm(float learned) =>
        learned > 0f && !float.IsInfinity(learned) ? Math.Clamp(learned, MinArm, MaxArm) : MinArm;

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

    /// <summary>How far off the target the hand points, degrees: from the shoulder, as an arm points, or from the
    /// eyes, as the player sees the hand over the friend, whichever is smaller. The shoulder is an estimate, and a
    /// hand held on the line of sight reads 15-23 degrees off its line; the eye line needs no estimate (#451).</summary>
    public static float AimDegrees(Vector3 shoulder, Vector3 eye, Vector3 hand, Vector3 target)
    {
        float a = AimDegrees(shoulder, hand, target);
        return Vector3.Distance(eye, hand) >= EyeLineMin
            ? MathF.Min(a, AimDegrees(eye, hand, target))
            : a;
    }

    public static bool Aims(
        Vector3 shoulder,
        Vector3 hand,
        Vector3 target,
        float arm,
        float minStretch,
        float maxDegrees
    ) =>
        Stretch(shoulder, hand, arm) >= minStretch
        && AimDegrees(shoulder, hand, target) <= maxDegrees;

    /// <summary>The arm points out the way the head faces (flat, within <see cref="LearnYawDegrees"/>): a fair
    /// sample of its length from the estimated shoulder.</summary>
    public static bool Learns(Vector3 shoulder, Vector3 hand, float bodyYawDeg)
    {
        float x = hand.X - shoulder.X;
        float z = hand.Z - shoulder.Z;
        if (MathF.Sqrt(x * x + z * z) < 1e-3f)
            return false;
        float heading = MathF.Atan2(x, z) * UnityQuat.Rad2Deg;
        return MathF.Abs(BodySlotLayout.DeltaAngle(bodyYawDeg, heading)) <= LearnYawDegrees;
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
/// One hand's reach-out pick: which friend the arm line points at, with hysteresis on angle and stretch, a dwell
/// before it arms and a grace after it is lost, so an arm swing never arms and a wobble keeps
/// <see cref="ArmedFriend"/> (a pointed item pick on that hand waits, SocialHands.ReachOutArmed). A grip reaches only
/// for <see cref="ArmedNow"/>, which the grace does not keep: a pick lost while the grip is half closed stays lost,
/// since re-acquiring needs an open hand (#79).
/// Per frame: <see cref="Begin"/>, one <see cref="Offer"/> per friend, then <see cref="Step"/>. Allocation-free.
/// </summary>
public sealed class ReachOutTracker
{
    readonly float acquireDegrees;
    readonly float holdDegrees;
    readonly float dwell;
    readonly float grace;
    readonly float switchDegrees;

    /// <summary>The reach-out's own angles, dwell and grace (<see cref="ReachOut"/>).</summary>
    public ReachOutTracker()
        : this(ReachOut.AcquireDegrees, ReachOut.HoldDegrees, ReachOut.Dwell, ReachOut.Grace) { }

    /// <summary>The same pick for another target (a pointed-at backpack, PackDrop.Point*).</summary>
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

    /// <summary><see cref="Friend"/> once it has held <see cref="ReachOut.Dwell"/>, or the armed pick lost within
    /// <see cref="ReachOut.Grace"/>; -1 none.</summary>
    public int ArmedFriend { get; private set; } = -1;

    /// <summary>The pick is armed this frame, not a lost pick's grace: what the ring shows, and the only pick a grip
    /// may reach for, since a grip with no ring showing must not catch anyone (#79).</summary>
    public bool ArmedNow => Friend >= 0 && ArmedFriend == Friend;

    /// <summary>This Step armed a friend this hand had not armed within <see cref="ReachOut.ReTick"/>: the tick.</summary>
    public bool Acquired { get; private set; }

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

    int retickFriend = -1;
    float retickAt;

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
    /// <param name="enterStretch">The stretch that acquires (the setting).</param>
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
        bool wasArmed = armed;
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
            wasArmed = false;
        }
        else if (!holds && Friend >= 0)
        {
            Lose(now);
            Friend = -1;
        }

        armed = Friend >= 0 && now - pickAt >= dwell;
        Acquired =
            armed && !wasArmed && !(retickFriend == Friend && retickAt >= now - ReachOut.ReTick);
        if (armed)
        {
            retickFriend = Friend;
            retickAt = now;
        }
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
        if (armed)
        {
            retickFriend = Friend;
            retickAt = now;
        }
        armed = false;
    }

    public void Reset()
    {
        Friend = ArmedFriend = best = lostFriend = retickFriend = -1;
        Acquired = armed = lostArmed = curOffered = false;
    }
}
