using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The hand bone's place on a held book (item frame) that its weld follows (#221): the one-hand pose's bone, or while
/// both hands hold the book the two-hand hold's main grip, which the solve and the main arm hold too. Following the
/// one-hand bone while joined pulled the weld 0.006-0.033 m off that grip as the front turn's share eased. A switch
/// between the two, and a weld made while joined, eases the gap from where the follow stood to its new target out on
/// the item's own release curve (<see cref="HoldHands.Ease"/> over <see cref="HoldHands.EaseSeconds"/>), so no join or
/// release moves the weld in one write and the weld tracks a target the covers move mid-ease. A one-hand weld follows
/// its bone at once.
/// </summary>
public struct WeldFollow
{
    Vector3 gap;
    Vector3 last;
    float since;
    bool joined;
    bool gapPending;

    /// <summary>A new weld made on <paramref name="bone"/> at <paramref name="now"/>. In one hand that is the live bone,
    /// followed at once (an ease would trail a pivot moving mid-open); while <paramref name="joined"/> it eases from there
    /// onto the two-hand grip (a join during a hand change's ease, or a re-weld while both hands hold).</summary>
    public void Start(Vector3 bone, bool joined, float now)
    {
        last = bone;
        gap = default;
        since = joined ? now : float.NegativeInfinity;
        this.joined = joined;
        // The two-hand grip is not known here: the first step takes the gap to it.
        gapPending = joined;
    }

    /// <summary>The bone the weld follows at <paramref name="now"/>: <paramref name="twoHand"/> while
    /// <paramref name="joined"/>, else <paramref name="oneHand"/>, plus the gap from where it stood when that last
    /// changed, eased out.</summary>
    public Vector3 Step(bool joined, Vector3 oneHand, Vector3 twoHand, float now)
    {
        var target = joined ? twoHand : oneHand;
        if (joined != this.joined)
        {
            since = now;
            this.joined = joined;
            gapPending = true;
        }
        if (gapPending)
        {
            gap = last - target;
            gapPending = false;
        }
        float w = HoldHands.Ease(now - since, HoldHands.EaseSeconds);
        last = target + (1f - w) * gap;
        return last;
    }

    /// <summary>The bone the weld follows now (item frame), as the last <see cref="Step"/> set it.</summary>
    public readonly Vector3 Bone => last;

    /// <summary>The weld is off the one-hand bone at <paramref name="now"/>: joined (a tick behind the pose at a
    /// release), or a switch or a new weld still easing. A drawn hand on the one-hand grip rides <see cref="Bone"/>
    /// then, where the welded ragdoll hand is (AvatarPoseDriver.HeldGripBone).</summary>
    public readonly bool OffOneHand(float now) => joined || Easing(now);

    /// <summary>A switch or a new weld is still easing at <paramref name="now"/>.</summary>
    public readonly bool Easing(float now) =>
        HoldHands.Ease(now - since, HoldHands.EaseSeconds) < 1f;
}
