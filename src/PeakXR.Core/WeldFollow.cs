using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The hand bone's place on a held book (item frame) that its weld follows (#221): the one-hand pose's bone, or while
/// both hands hold the book the two-hand hold's main grip, which the solve and the main arm hold too. Following the
/// one-hand bone while joined pulled the weld 0.006-0.033 m off that grip as the front turn's share eased. A switch
/// between the two, and a new weld, eases from where the follow stood on the item's own release curve
/// (<see cref="HoldHands.Ease"/> over <see cref="HoldHands.EaseSeconds"/>), so no join or release moves the weld in
/// one write.
/// </summary>
public struct WeldFollow
{
    Vector3 from;
    Vector3 last;
    float since;
    bool joined;

    /// <summary>A new weld made on <paramref name="bone"/> at <paramref name="now"/>. In one hand that is the live bone,
    /// followed at once (an ease would trail a pivot moving mid-open); while <paramref name="joined"/> it eases from there
    /// onto the two-hand grip (a join during a hand change's ease, or a re-weld while both hands hold).</summary>
    public void Start(Vector3 bone, bool joined, float now)
    {
        from = last = bone;
        since = joined ? now : float.NegativeInfinity;
        this.joined = joined;
    }

    /// <summary>The bone the weld follows at <paramref name="now"/>: <paramref name="twoHand"/> while
    /// <paramref name="joined"/>, else <paramref name="oneHand"/>, eased from where it stood when that last
    /// changed.</summary>
    public Vector3 Step(bool joined, Vector3 oneHand, Vector3 twoHand, float now)
    {
        if (joined != this.joined)
        {
            from = last;
            since = now;
            this.joined = joined;
        }
        float w = HoldHands.Ease(now - since, HoldHands.EaseSeconds);
        last = Vector3.Lerp(from, joined ? twoHand : oneHand, w);
        return last;
    }

    /// <summary>A switch or a new weld is still easing at <paramref name="now"/>.</summary>
    public readonly bool Easing(float now) =>
        HoldHands.Ease(now - since, HoldHands.EaseSeconds) < 1f;
}
