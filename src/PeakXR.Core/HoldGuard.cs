using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Keeps a held item out of the drawn forearm (#221, #199): the front turn and the barrel's aim line move the item
/// off the game's hold, and both can push it into the arm the self-test judge (vr.504) reads. The forearm is sampled
/// as that judge samples it, and every limit sits <see cref="DepthSlack"/> inside the judge's own, so one measure
/// serves the turn limit, the barrel slide and the left hold's plane choice. The caller measures depths on the
/// item's drawn surface (the table; colliders when the item has no matching entry); a NaN depth (nothing to measure)
/// never rules a pose out.
/// </summary>
public static class HoldGuard
{
    /// <summary>Elbow to hand bone on the scout rig (<c>Elbow_R</c> to <c>Hand_R</c>), metres.</summary>
    public const float ForearmLength = 0.211f;

    /// <summary>The forearm's radius as the judge measures it, metres: depth is this less the least gap.</summary>
    public const float ForearmRadius = 0.10f;

    /// <summary>Share of the forearm sampled, from the elbow toward the wrist: the last fifth is the wrist, which
    /// holds the item by design.</summary>
    public const float ForearmShare = 0.8f;

    /// <summary>Points sampled along the forearm, the judge's count.</summary>
    public const int ForearmSamples = 9;

    /// <summary>How far inside the judge's limit the guards stay, metres: the straight-arm model has been off by up
    /// to 0.022 against the drawn arm.</summary>
    public const float DepthSlack = 0.01f;

    /// <summary>Most a barrel slide may open the fist's gap over the unslid hold, metres: past it the fist leaves
    /// the item.</summary>
    public const float SlideGapSlack = 0.01f;

    const int ScanSteps = 8;
    const int Bisections = 6;

    /// <summary>
    /// Writes the <see cref="ForearmSamples"/> forearm points into <paramref name="into"/>, elbow first, ending
    /// <see cref="ForearmShare"/> of the way to <paramref name="wrist"/>. <paramref name="towardElbow"/> gives the
    /// direction only.
    /// </summary>
    public static void ForearmPoints(Vector3 wrist, Vector3 towardElbow, Vector3[] into)
    {
        if (into.Length < ForearmSamples)
            throw new ArgumentException($"needs {ForearmSamples} points", nameof(into));
        var arm = ForearmLength * Vector3.Normalize(towardElbow);
        for (int i = 0; i < ForearmSamples; i++)
            into[i] = wrist + (1f - ForearmShare * i / (ForearmSamples - 1)) * arm;
    }

    /// <summary>How far the bend a holding arm is drawn with (<see cref="ArmReach.HeldBones"/>) turns its forearm about the
    /// wrist, radians (19 degrees on the scout's bones).</summary>
    const float BendTilt = 0.33f;

    /// <summary>How far out from straight down that bend puts the elbow, radians: the body's own preference for a hand
    /// before the chest (28 degrees).</summary>
    const float BendOut = 0.49f;

    /// <summary>
    /// <paramref name="towardElbow"/> (the straight arm's, in the controller frame) as the bend of a holding arm turns it,
    /// <paramref name="share"/> of it (0 to 1). For a hand held thumb up, the pose the hold sweep judges: the elbow goes
    /// down and out.
    /// </summary>
    public static Vector3 BentForearm(Vector3 towardElbow, bool left, float share)
    {
        var arm = Vector3.Normalize(towardElbow);
        var aside =
            MathF.Cos(BendOut) * -GripFrame.ThumbSide
            + MathF.Sin(BendOut) * GripFrame.BackOfHand(left);
        aside = Vector3.Normalize(aside - arm * Vector3.Dot(aside, arm));
        float tilt = BendTilt * share;
        return MathF.Cos(tilt) * arm + MathF.Sin(tilt) * aside;
    }

    /// <summary>
    /// The share of a holding arm's bend that puts the item no deeper into the forearm (<paramref name="depthAt"/> the
    /// share) than the straight arm has it, or than <see cref="ArmPoseJudge.MaxDepth"/> where that is less deep: a hold
    /// already as deep as the judge allows lost 1 cm more to the bend (#199, BingBong).
    /// </summary>
    public static float BendShare(Func<float, float> depthAt) =>
        LargestShare(depthAt, MathF.Max(ArmPoseJudge.MaxDepth, depthAt(0f)));

    /// <summary>
    /// The deepest a guarded hold may reach into the forearm, given the game's own hold depth: the judge fails past
    /// <c>max(MaxDepth, game + MaxDepth)</c>, a NaN game depth counting as 0.
    /// </summary>
    public static float Limit(float gameDepth)
    {
        float game = float.IsNaN(gameDepth) ? 0f : gameDepth;
        return MathF.Max(ArmPoseJudge.MaxDepth, game + ArmPoseJudge.MaxDepth) - DepthSlack;
    }

    /// <summary>
    /// Share <paramref name="t"/> of the turn from (<paramref name="pos0"/>, <paramref name="rot0"/>) to
    /// <paramref name="rot1"/>, about the controller origin (the fist), as the front turn pivots: the fist stays on
    /// the same point of the item for every share.
    /// </summary>
    public static void TurnPart(
        Vector3 pos0,
        Quaternion rot0,
        Quaternion rot1,
        float t,
        out Vector3 pos,
        out Quaternion rot
    )
    {
        var delta = Quaternion.Slerp(
            Quaternion.Identity,
            UnityQuat.Mul(rot1, UnityQuat.Inverse(rot0)),
            t
        );
        pos = UnityQuat.Rotate(delta, pos0);
        rot = UnityQuat.Mul(delta, rot0);
    }

    /// <summary>
    /// The largest share of the turn whose depth (<paramref name="depthAt"/>) is within <paramref name="limit"/>:
    /// a scan from 1 down to 0 in eighths takes the first passing share, then bisects toward the failing one above
    /// it. Only a share seen passing is returned; 0 when none passes.
    /// </summary>
    public static float LargestShare(Func<float, float> depthAt, float limit)
    {
        for (int k = ScanSteps; k >= 0; k--)
        {
            float lo = (float)k / ScanSteps;
            if (!Passes(depthAt(lo), limit))
                continue;
            if (k == ScanSteps)
                return 1f;
            float hi = (float)(k + 1) / ScanSteps;
            for (int i = 0; i < Bisections; i++)
            {
                float mid = 0.5f * (lo + hi);
                if (Passes(depthAt(mid), limit))
                    lo = mid;
                else
                    hi = mid;
            }
            return lo;
        }
        return 0f;
    }

    /// <summary>
    /// The smallest forward slide d, in steps of <paramref name="step"/> up to <paramref name="dMax"/>, whose depth
    /// is within <paramref name="limit"/>, skipping any d whose fist gap (<paramref name="gapAt"/>) exceeds
    /// <paramref name="gap0"/> by more than <see cref="SlideGapSlack"/>. When none passes, <paramref name="met"/> is
    /// false and the least-depth d that kept the fist is returned (0 when none did).
    /// </summary>
    public static float SmallestSlide(
        Func<float, float> depthAt,
        Func<float, float> gapAt,
        float gap0,
        float limit,
        float dMax,
        out bool met,
        float step = 0.01f
    )
    {
        met = false;
        // A NaN or negative maximum, or a step that cannot advance, leaves only d = 0.
        int steps = step > 0f && dMax > 0f ? (int)MathF.Floor(dMax / step + 1e-4f) : 0;
        float best = 0f,
            bestDepth = float.PositiveInfinity;
        for (int i = 0; i <= steps; i++)
        {
            float d = i * step;
            if (gapAt(d) > gap0 + SlideGapSlack)
                continue;
            float depth = depthAt(d);
            if (Passes(depth, limit))
            {
                met = true;
                return d;
            }
            if (depth < bestDepth)
            {
                bestDepth = depth;
                best = d;
            }
        }
        return best;
    }

    static bool Passes(float depth, float limit) => !(depth > limit);
}
