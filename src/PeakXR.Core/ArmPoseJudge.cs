using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Pass rules for a drawn arm in one pose (the self-test's arm pose sweep): nobody watches the arms during that run,
/// so "the elbow bends the right way, nothing is wrung or inside the body" has to be read off the joints. Each limit
/// says why it has that value; the numbers the driver already works to (<see cref="ArmTwist.MaxWrist"/>,
/// <see cref="ArmMath.FreeSin"/>) are reused so the judge and the arm agree.
/// </summary>
public static class ArmPoseJudge
{
    /// <summary>Elbow offset (m) off the shoulder-hand line below which the arm is straight and its bend direction
    /// is noise (vr.08's <c>MinJudgedBend</c>).</summary>
    public const float MinBend = 0.03f;

    /// <summary>Most the bend direction may turn between two rendered frames, degrees, over what the arm's own
    /// turn excuses (<see cref="FlipPerArmTurn"/>). A flipped elbow turns 90 to 180 degrees in one frame; the slow
    /// sweep's largest honest swing (sides to overhead, 180 degrees over 1.5 s) is about 15 degrees a frame at the
    /// virtual headset's 13 fps.</summary>
    public const float MaxFlipDegrees = 45f;

    /// <summary>Degrees of bend turn excused per degree the shoulder-hand line turned in the same frame: a hand
    /// swinging about the shoulder carries the elbow's pole round with it.</summary>
    public const float FlipPerArmTurn = 2f;

    /// <summary>Most roll one joint (the elbow's skin under the forearm roll, or the wrist) may show, degrees:
    /// <see cref="ArmTwist.MaxWrist"/> (a quarter turn each) plus 15 of ragdoll lag, as vr.08 judges the wrist.</summary>
    public const float MaxTwistDegrees = 105f;

    /// <summary>Most the hand may bend off the forearm's line, degrees: a wrist flexes about 80 and extends about
    /// 70, plus the lag. <see cref="ArmTwist.Spread"/> limits the roll only, so nothing in the driver holds this.</summary>
    public const float MaxWristSwingDegrees = 95f;

    /// <summary>Most a drawn hand may sit off its controller's hand bone inside the drawn reach, metres (vr.08's
    /// <c>MaxDrawnHandGap</c>: the ragdoll hand's own aim and lag after the stretch).</summary>
    public const float MaxHandGap = 0.05f;

    /// <summary>Past the reach a clean clamp keeps the hand this near the shoulder-controller line, degrees (vr.08's
    /// <c>MaxFollowDegrees</c>)...</summary>
    public const float MaxOffLineDegrees = 25f;

    /// <summary>...and at least this share of the reach out: a hand left hanging halfway is not a clamp.</summary>
    public const float ClampShare = 0.9f;

    /// <summary>The reach's own slack (m): a controller this close to it may be judged either way.</summary>
    public const float ReachSlack = 0.03f;

    /// <summary>Deepest an arm bone's centre line may run inside the torso capsule or the head sphere, metres. The
    /// shapes are already drawn in by the limb's own half thickness, so 5 cm deep is an arm visibly through the
    /// body, not skin brushing it.</summary>
    public const float MaxDepth = 0.05f;

    /// <summary>Most a mirrored pose's elbows may differ once mirrored, metres, over the hands' own difference: the
    /// elbow swivels freely about the shoulder-hand line, so a quarter of the 0.3 m upper arm is two elbows visibly
    /// apart.</summary>
    public const float MaxMirror = 0.08f;

    /// <summary>Most the two arms' roll at one joint may differ in size in a mirrored pose, degrees.</summary>
    public const float MaxMirrorTwist = 25f;

    /// <summary>
    /// Which side of the shoulder-hand line the elbow is on against its <paramref name="hint"/> (the pole,
    /// <see cref="ArmMath.ElbowHint"/>): the cosine between the elbow's offset and the hint's, both off that line.
    /// 1 on the hint's side, -1 opposite (bent backwards). <paramref name="bend"/> is the elbow's offset (m) and
    /// <paramref name="poleSin"/> the sine of the angle between the arm and the hint; see <see cref="BendSideJudged"/>.
    /// </summary>
    public static float BendSide(
        Vector3 shoulder,
        Vector3 elbow,
        Vector3 hand,
        Vector3 hint,
        out float bend,
        out float poleSin
    )
    {
        var off = ArmMath.BendOffset(shoulder, elbow, hand);
        var mid = (shoulder + hand) * 0.5f;
        var pole = ArmMath.BendOffset(shoulder, shoulder + (hint - mid), hand);
        bend = off.Length();
        float reach = (hint - mid).Length();
        poleSin = reach > 1e-6f ? pole.Length() / reach : 0f;
        return bend > 1e-6f && pole.LengthSquared() > 1e-12f
            ? Vector3.Dot(off, pole) / (bend * pole.Length())
            : 0f;
    }

    /// <summary>Whether <see cref="BendSide"/> means anything: the arm is bent (<see cref="MinBend"/>) and the hint
    /// is well off the arm's line (<see cref="ArmMath.FreeSin"/>; nearer it <see cref="ArmMath.StableHint"/> keeps
    /// the last side on purpose, and only <see cref="FlipExcess"/> judges the elbow).</summary>
    public static bool BendSideJudged(float bend, float poleSin) =>
        bend >= MinBend && poleSin >= ArmMath.FreeSin;

    /// <summary>
    /// Degrees the elbow's bend direction turned between two samples of one arm, less what the turn of the
    /// shoulder-hand line excuses (<see cref="FlipPerArmTurn"/>); over <see cref="MaxFlipDegrees"/> is a flip. 0 when
    /// the arm is straight in either sample.
    /// </summary>
    public static float FlipExcess(
        Vector3 shoulder0,
        Vector3 elbow0,
        Vector3 hand0,
        Vector3 shoulder1,
        Vector3 elbow1,
        Vector3 hand1
    )
    {
        var b0 = ArmMath.BendOffset(shoulder0, elbow0, hand0);
        var b1 = ArmMath.BendOffset(shoulder1, elbow1, hand1);
        if (b0.Length() < MinBend || b1.Length() < MinBend)
            return 0f;
        return Angle(b0, b1) - FlipPerArmTurn * Angle(hand0 - shoulder0, hand1 - shoulder1);
    }

    /// <summary>Degrees of the swing part of <paramref name="relative"/> about unit <paramref name="axis"/>
    /// (<see cref="ArmTwist.Decompose"/>): how far a joint bends its bone off the parent's line, the roll left out.</summary>
    public static float SwingDegrees(Quaternion relative, Vector3 axis)
    {
        ArmTwist.Decompose(relative, axis, out var swing, out _);
        return 2f * MathF.Acos(Math.Clamp(MathF.Abs(swing.W), 0f, 1f)) * (180f / MathF.PI);
    }

    /// <summary>
    /// Whether the drawn <paramref name="hand"/> is where its <paramref name="target"/> asks: within
    /// <see cref="MaxHandGap"/> of it while the target is inside <paramref name="reach"/> of the
    /// <paramref name="shoulder"/>, else a clean clamp (<paramref name="clamped"/>): on the line to the target
    /// (<paramref name="offLine"/> degrees, <see cref="MaxOffLineDegrees"/>) and <see cref="ClampShare"/> of the
    /// reach out.
    /// </summary>
    public static bool HandReached(
        Vector3 shoulder,
        Vector3 hand,
        Vector3 target,
        float reach,
        out float gap,
        out float offLine,
        out bool clamped
    )
    {
        gap = Vector3.Distance(hand, target);
        offLine = Angle(hand - shoulder, target - shoulder);
        clamped = Vector3.Distance(shoulder, target) >= reach - ReachSlack;
        if (gap <= MaxHandGap)
            return true;
        return clamped
            && offLine <= MaxOffLineDegrees
            && Vector3.Distance(shoulder, hand) >= ClampShare * reach;
    }

    /// <summary>How deep (m) the segment <paramref name="a"/>-<paramref name="b"/> runs inside the capsule about
    /// <paramref name="c0"/>-<paramref name="c1"/> (a sphere when they coincide): the radius less the least
    /// distance between the two lines. Negative: the gap between them.</summary>
    public static float CapsuleDepth(Vector3 a, Vector3 b, Vector3 c0, Vector3 c1, float radius)
    {
        // Closest points of two segments (Ericson, Real-Time Collision Detection 5.1.9).
        var d1 = b - a;
        var d2 = c1 - c0;
        var r = a - c0;
        float aa = d1.LengthSquared();
        float e = d2.LengthSquared();
        float f = Vector3.Dot(d2, r);
        float s,
            t;
        if (aa <= 1e-12f && e <= 1e-12f)
            s = t = 0f;
        else if (aa <= 1e-12f)
        {
            s = 0f;
            t = Math.Clamp(f / e, 0f, 1f);
        }
        else
        {
            float c = Vector3.Dot(d1, r);
            if (e <= 1e-12f)
            {
                t = 0f;
                s = Math.Clamp(-c / aa, 0f, 1f);
            }
            else
            {
                float bb = Vector3.Dot(d1, d2);
                float denom = aa * e - bb * bb;
                s = denom > 1e-12f ? Math.Clamp((bb * f - c * e) / denom, 0f, 1f) : 0f;
                t = (bb * s + f) / e;
                if (t < 0f)
                {
                    t = 0f;
                    s = Math.Clamp(-c / aa, 0f, 1f);
                }
                else if (t > 1f)
                {
                    t = 1f;
                    s = Math.Clamp((bb - c) / aa, 0f, 1f);
                }
            }
        }
        return radius - Vector3.Distance(a + d1 * s, c0 + d2 * t);
    }

    /// <summary>Distance (m) between <paramref name="right"/> and <paramref name="left"/> mirrored across the plane
    /// through <paramref name="origin"/> whose normal is unit <paramref name="rightAxis"/> (the body's middle).</summary>
    public static float MirrorError(Vector3 left, Vector3 right, Vector3 origin, Vector3 rightAxis)
    {
        var l = left - origin;
        var mirrored = l - 2f * Vector3.Dot(l, rightAxis) * rightAxis;
        return Vector3.Distance(mirrored, right - origin);
    }

    static float Angle(Vector3 a, Vector3 b)
    {
        float n = a.Length() * b.Length();
        return n < 1e-12f
            ? 0f
            : MathF.Acos(Math.Clamp(Vector3.Dot(a, b) / n, -1f, 1f)) * (180f / MathF.PI);
    }
}
