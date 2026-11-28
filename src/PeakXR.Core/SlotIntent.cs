using System.Numerics;

namespace PeakXR.Core;

/// <summary>One frame of a hand near a body slot for <see cref="SlotIntent.ReachedIn"/>, in tracking space: the
/// hand, the slot's anchor, and the head's level frame (the neck and the head's yaw).</summary>
public readonly struct SlotSample
{
    public SlotSample(Vector3 hand, Vector3 anchor, Vector3 neck, Quaternion headYaw)
    {
        Hand = hand;
        Anchor = anchor;
        Neck = neck;
        HeadYaw = headYaw;
    }

    public Vector3 Hand { get; }
    public Vector3 Anchor { get; }
    public Vector3 Neck { get; }

    /// <summary>The head's yaw only (<see cref="UnityQuat.YawOnly"/>).</summary>
    public Quaternion HeadYaw { get; }
}

/// <summary>
/// Whether a hand in a body slot means to use it, so the torso model holds the chest for it (#183, #169). A hand that
/// only hangs lands in a hip slot when the body steps back for a look down or the belt swings under a turn, and a
/// person's chest does not stop for that. So a hand holds the chest while it is in a slot and either its grip is
/// closing (<see cref="GripClosing"/>) or it reached in: on the frame it entered, it closed on the anchor by its own
/// motion (<see cref="ReachedIn"/>). No timers: a latch set on entry and cleared on exit. One per hand.
/// </summary>
public sealed class SlotIntent
{
    /// <summary>A grip at least this far closed is pressing on the slot: under <see cref="GripLatch.PressThreshold"/>,
    /// so the chest already holds while the grip travels to the press.</summary>
    public const float GripClosing = 0.25f;

    /// <summary>The least speed (m/s) the gap to the anchor must close at for a reach: tracking noise on a resting hand
    /// stays under it.</summary>
    public const float ReachSpeed = 0.1f;

    private bool _in;

    /// <summary>The hand reached into the slot it is in.</summary>
    public bool Reached { get; private set; }

    /// <summary>The hand holds the chest: in a slot, and reached in or closing its grip.</summary>
    public bool Holds { get; private set; }

    /// <summary>One frame: whether the hand is in a slot, whether it <paramref name="reachedIn"/> on this frame (read
    /// only on the frame it enters from outside every slot; a move from slot to slot keeps the entry), and its grip
    /// (0-1). Returns <see cref="Holds"/>.</summary>
    public bool Update(bool inSlot, bool reachedIn, float grip)
    {
        if (!inSlot)
        {
            Reset();
            return false;
        }
        if (!_in)
            Reached = reachedIn;
        _in = true;
        Holds = Reached || grip >= GripClosing;
        return Holds;
    }

    /// <summary>Forget the hand (untracked, slots off, layout rebuilt).</summary>
    public void Reset() => _in = Reached = Holds = false;

    /// <summary>
    /// The hand closed on the anchor by its own motion between <paramref name="was"/> and <paramref name="now"/>, both in
    /// the room and in the head's level frame: along the line to the anchor the gap closed at <see cref="ReachSpeed"/> or
    /// more, and the hand moved in further than the anchor came to it. The room alone calls a hand carried round by a head
    /// turn onto a lagging slot a reach; the head's frame alone calls a still hand a glance turns past one. A step with no
    /// earlier sample is no reach.
    /// </summary>
    public static bool ReachedIn(in SlotSample was, in SlotSample now, float dt) =>
        Closes(was.Hand, now.Hand, was.Anchor, now.Anchor, dt)
        && Closes(
            Head(was, was.Hand),
            Head(now, now.Hand),
            Head(was, was.Anchor),
            Head(now, now.Anchor),
            dt
        );

    private static Vector3 Head(in SlotSample s, Vector3 p) =>
        UnityQuat.Rotate(UnityQuat.Inverse(s.HeadYaw), p - s.Neck);

    private static bool Closes(
        Vector3 handWas,
        Vector3 hand,
        Vector3 anchorWas,
        Vector3 anchor,
        float dt
    )
    {
        var gap = anchorWas - handWas;
        float length = gap.Length();
        if (!(length > 1e-5f) || !(dt > 0f))
            return false;
        var toward = gap / length;
        float handIn = Vector3.Dot(hand - handWas, toward);
        float anchorIn = Vector3.Dot(anchorWas - anchor, toward);
        return handIn + anchorIn >= ReachSpeed * dt && handIn > anchorIn;
    }
}
