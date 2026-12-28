using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// One hand's palm-out reach (#451): an open hand held out with its palm toward a friend in trouble is the game's own
/// reach, no grip needed. The palm is the signal, as in the game's reach animation, so a hanging arm, a wave or a hand
/// on the body never starts it. Per frame: <see cref="Begin"/>, one <see cref="Offer"/> per friend, then
/// <see cref="Step"/>. Tracking space, metres; a palm is a unit vector. Allocation-free.
/// </summary>
public sealed class PalmReach
{
    /// <summary>Shoulder to grip (m). Fixed: a learned arm was clamped to 0.75-0.80 m, so it told little more.</summary>
    public const float Arm = 0.75f;

    /// <summary>How much of the arm must be out to start; <see cref="ReachOut.StretchExit"/> less holds. Hands on the
    /// belly, chest and face measure under it.</summary>
    public const float MinStretch = 0.6f;

    /// <summary>Arm and palm each this near the friend start. The game's own reach pose holds the palm 67-75 degrees
    /// off the look; a handshake wrist with the fingers at the friend is 90 off.</summary>
    public const float AcquireDegrees = 75f;

    /// <summary>A started reach keeps this much, so a wrist at the edge does not flicker.</summary>
    public const float HoldDegrees = 90f;

    /// <summary>More palm for a caught friend: they rise past the hand, and the angle grows without the player moving.</summary>
    public const float CaughtPalmSlack = 30f;

    /// <summary>An arm steeper than this below level may just hang at the side...</summary>
    public const float HangArmDegrees = 45f;

    /// <summary>...and reaches only with the palm at least this far down: a hanging hand's palm is about level however
    /// the arm twists.</summary>
    public const float HangPalmDegrees = 20f;

    /// <summary>The arm line this near the friend passes a held item on the way to them; wider, the hand may join the
    /// item (#149). <see cref="AcquireDegrees"/> would refuse ordinary joins near a friend who climbs below.</summary>
    public const float PassDegrees = 15f;

    /// <summary>Seconds a pose must hold to start: the turning points of a wave are shorter.</summary>
    public const float Dwell = 0.15f;

    /// <summary>Hand speed (m/s) above which nothing starts: a swinging or waving hand.</summary>
    public const float SteadySpeed = 0.4f;

    /// <summary>A friend counts as in trouble, and as caught, this many seconds after the last step they were: a climber
    /// who loses the wall under the pull is back within it.</summary>
    public const float HelpGrace = 1f;

    /// <summary>A controller lost for up to this many seconds freezes the pick: a blip must not drop a friend.</summary>
    public const float TrackingBlip = 0.2f;

    // No grace: with one, the turning points of a wave would add up to the dwell.
    readonly ReachOutTracker pick = new(AcquireDegrees, HoldDegrees, Dwell, 0f);
    float helpedAt;
    float caughtAt = float.NegativeInfinity;

    /// <summary>The friend this hand is on (an id), -1 none; <see cref="On"/> once held for <see cref="Dwell"/>.</summary>
    public int Friend => pick.Friend;

    /// <summary>The pose is a reach now.</summary>
    public bool On => pick.ArmedNow;

    /// <summary>The game caught a friend during this reach, now or earlier.</summary>
    public bool Caught => !float.IsNegativeInfinity(caughtAt);

    /// <summary>The game caught them within <see cref="HelpGrace"/>. It reports a catch every physics step
    /// (GUIManager.Grasp), so a look turned away or a friend out of range ends this by itself and the hand is an
    /// ordinary hand again.</summary>
    public bool Holds(float now) => now - caughtAt <= HelpGrace;

    /// <summary>One catch by the game; true for the first of this reach.</summary>
    public bool Catch(float now)
    {
        bool first = !Caught;
        caughtAt = now;
        return first;
    }

    /// <summary>Forgets the catch.</summary>
    public void Release() => caughtAt = float.NegativeInfinity;

    /// <summary>Arm and palm against shoulder-to-friend, the worse of the two, degrees. Both from the shoulder, so a
    /// friend pulled right up to the hand does not flip them.</summary>
    /// <param name="caught">This very friend is held: <see cref="CaughtPalmSlack"/> applies.</param>
    public static float FacingDegrees(
        Vector3 shoulder,
        Vector3 hand,
        Vector3 palm,
        Vector3 target,
        bool caught
    )
    {
        float arm = ReachOut.AimDegrees(shoulder, hand, target);
        float face = ReachOut.AimDegrees(shoulder, shoulder + palm, target);
        return MathF.Max(arm, caught ? face - CaughtPalmSlack : face);
    }

    /// <summary>The arm hangs at the side: steep, its palm level. Verticals only, since the estimated shoulder turns
    /// with the head.</summary>
    public static bool Hangs(Vector3 shoulder, Vector3 hand, Vector3 palm)
    {
        var arm = hand - shoulder;
        return -arm.Y > MathF.Sin(HangArmDegrees * UnityQuat.Deg2Rad) * arm.Length()
            && palm.Y > -MathF.Sin(HangPalmDegrees * UnityQuat.Deg2Rad);
    }

    /// <summary>The arm could start or hold a reach, so it matters whether something nearer wants the hand. That
    /// question casts and walks every grip extension, so an arm at rest must not ask it each frame.</summary>
    public static bool MayBeBusy(Vector3 shoulder, Vector3 hand, Vector3 palm) =>
        ReachOut.Stretch(shoulder, hand, Arm) >= MinStretch - ReachOut.StretchExit
        && !Hangs(shoulder, hand, palm);

    /// <summary>This open hand would start a reach for a friend <paramref name="offDegrees"/> off (the smallest
    /// <see cref="FacingDegrees"/> of their parts), were they in trouble. Hands at rest
    /// (forearms ahead, on the thighs) would not, though their arm is out (<see cref="MayBeBusy"/>).</summary>
    public static bool WouldStart(Vector3 shoulder, Vector3 hand, Vector3 palm, float offDegrees) =>
        ReachOut.Stretch(shoulder, hand, Arm) >= MinStretch
        && !Hangs(shoulder, hand, palm)
        && offDegrees <= AcquireDegrees;

    /// <summary>A closing fist holds the friend. Not in a fall, where it catches the wall; while not caught, not a
    /// gesture's fist. A fist that aims at something else is the caller's to rule out: pointing alone says nothing, an
    /// ordinary Steam Frame grip reads so. The ground flag drops for single steps on a still stand, so the fall is
    /// <see cref="GripIntent.OnFeet"/>'s, not the raw flag.</summary>
    public static bool TakesClench(
        bool on,
        bool caught,
        bool grounded,
        float sinceGrounded,
        bool gesture
    ) => on && (caught || !gesture) && GripIntent.OnFeet(grounded, sinceGrounded);

    /// <summary>Still in trouble for a reach's purposes, <see cref="HelpGrace"/> after the last helpable step: a fist
    /// left closed after they are up stops reaching.</summary>
    public static bool InTrouble(float helpableAt, float now) => now - helpableAt <= HelpGrace;

    public void Begin() => pick.Begin();

    /// <summary>One friend this frame.</summary>
    /// <param name="offDegrees">The smallest <see cref="FacingDegrees"/> of their parts.</param>
    /// <param name="helpable">The game would help them now; the current pick stays for <see cref="HelpGrace"/>.</param>
    public void Offer(int friend, float offDegrees, bool inRange, bool helpable, float now)
    {
        if (friend == pick.Friend)
        {
            if (helpable)
                helpedAt = now;
            else if (!InTrouble(helpedAt, now))
                return;
        }
        else if (!helpable)
            return;
        pick.Offer(friend, offDegrees, inRange);
    }

    /// <param name="open">Grip and trigger are open enough to start.</param>
    /// <param name="speed">The hand's, m/s.</param>
    /// <param name="busy">Something nearer wants the hand; ignored while a caught friend is held.</param>
    public void Step(
        Vector3 shoulder,
        Vector3 hand,
        Vector3 palm,
        bool open,
        float speed,
        bool busy,
        float now
    )
    {
        bool held = On && Holds(now);
        // Dropping this frame's offers drops the pick.
        if (
            !held
            && (busy || Hangs(shoulder, hand, palm) || (!On && (!open || speed > SteadySpeed)))
        )
            pick.Begin();
        int was = pick.Friend;
        pick.Step(ReachOut.Stretch(shoulder, hand, Arm), MinStretch, open, now);
        if (pick.Friend >= 0 && pick.Friend != was)
        {
            helpedAt = now;
            Release();
        }
    }

    /// <summary>Drops the pick. The catch time stays: a grip on a friend's hand uses it too, with the pose reach
    /// switched off.</summary>
    public void Reset() => pick.Reset();
}

/// <summary>
/// When a reach that cannot work says why: once per reach, after <see cref="Wait"/>. The same friend and reason then
/// stay quiet until <see cref="Quiet"/> seconds pass in which it would not have played, so a resting hand that keeps
/// starting hears it once.
/// </summary>
public sealed class ReachCue
{
    /// <summary>Seconds a reason must stand first: a look that sweeps past says nothing.</summary>
    public const float Wait = 0.4f;

    /// <summary>Seconds without the reason before it plays again. Each time it would have played starts them over: a
    /// fixed wait changed nothing, false starts come further apart than it.</summary>
    public const float Quiet = 10f;

    readonly float[] quietUntil = new float[(int)DenyReason.Count];
    int friend = -1;
    float held;
    bool told;

    /// <summary>A new reach.</summary>
    public void Begin()
    {
        held = 0f;
        told = false;
    }

    /// <summary>A grip that asks on purpose, or the first catch: the next reason plays whatever was said before.</summary>
    public void Reset()
    {
        Begin();
        friend = -1;
    }

    /// <summary>One frame of a reach on that friend; true when the reason plays now.</summary>
    public bool Step(int who, DenyReason why, float dt, float now)
    {
        if (who != friend)
        {
            friend = who;
            Array.Clear(quietUntil, 0, quietUntil.Length);
        }
        held = why == DenyReason.None ? 0f : held + dt;
        if (why == DenyReason.None || held < Wait)
            return false;
        bool due = now >= quietUntil[(int)why];
        // One per reach. The reason held back stays due: the player has not heard it.
        if (told && due)
            return false;
        quietUntil[(int)why] = now + Quiet;
        told |= due;
        return due;
    }
}
