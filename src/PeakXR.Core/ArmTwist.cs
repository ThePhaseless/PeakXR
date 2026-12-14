using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Wrist roll for tracked hands. The arm IK puts the controller's whole rotation on the hand bone and leaves the
/// forearm at the animation's roll, and the scout rig has no forearm twist bone, so every degree of roll lands on
/// the one wrist joint: the glove's cuff is skinned to that joint and wrings like a sweet wrapper from about 60
/// degrees, and near a half turn the ragdoll's wrist drive and alignment torque (Bodypart.cs:175-191) cannot tell
/// which way round to go and wind the arm back and forth. Here the roll is split into swing and twist about the
/// forearm, the twist is kept continuous across the half turn, and the forearm (rolling about its own axis, which
/// moves neither the elbow nor the hand) takes all of it, as a person's does, until the elbow's skin is
/// <see cref="MaxElbow"/> off its bind pose, rate-limited to <see cref="MaxRollRate"/>. Hands hanging at the sides
/// sit 150 degrees off the forearm's animated roll; shared half and half that left 75 on the wrist, in view, where
/// the elbow hides its share in the sleeve (#207). The hand always keeps the controller's rotation and the wrist takes
/// the rest: next to nothing in the poses hands rest in, up to 115 just before the 225 degree wrap (84 one way and
/// 146 the other on the scout, whose elbow starts 31 off), and more while the
/// forearm trails a flick faster than <see cref="MaxRollRate"/> or unwinds after the wrap (about 0.6 s, with no hand
/// movement). Forearm plus wrist is the hand's twist, so that unwinding carries the wrist through a half turn; with
/// the hand still or rolling on, the forearm's rate keeps it within 11.5 degrees of one for at most 4 ticks (0.08 s),
/// longer while the hand rolls back. A faster crossing would step the joint past the self-test's 45 degrees a frame
/// at 13 fps, and unwinding the other way would turn the forearm through a half turn instead.
/// </summary>
public static class ArmTwist
{
    /// <summary>Most the elbow's skin is rolled off its bind pose (radians): the forearm's own roll on top of the
    /// roll the animation leaves there. The bones carry it; what is drawn of it is <see cref="MaxDrawnElbow"/>.</summary>
    public const float MaxElbow = 110f * MathF.PI / 180f;

    /// <summary>How far (radians) past a half turn the twist keeps its side before it wraps to the other. A hand
    /// held at the half turn would otherwise alternate between rolling the arm one way and the other.</summary>
    public const float WrapHysteresis = MathF.PI / 4f;

    /// <summary>Fastest the forearm roll moves (radians per second): 7.2 degrees per 50 Hz tick and about 28 per
    /// frame at 13 fps, under the self-test judge's 45 with room for the controller's own roll in that frame.</summary>
    public const float MaxRollRate = 2f * MathF.PI;

    /// <summary>Roll carried between ticks of <see cref="Spread"/> (radians). <c>default</c> is a reset: the next
    /// tick snaps the forearm to its roll instead of ramping it from rest.</summary>
    public struct TwistState
    {
        /// <summary>Last unwrapped twist of the hand, so it keeps its side past a half turn.</summary>
        public float Total;

        /// <summary>The forearm roll applied last tick.</summary>
        public float Forearm;

        /// <summary>False after a reset: the next tick snaps <see cref="Forearm"/>.</summary>
        public bool Ready;
    }

    /// <summary>
    /// Swing-twist split of <paramref name="q"/> about unit <paramref name="axis"/>: q = swing * twist, twist about
    /// the axis and swing about an axis perpendicular to it. Takes the shortest path (q and -q give the same
    /// split). A half-turn swing has no defined twist and gets none.
    /// </summary>
    public static void Decompose(
        Quaternion q,
        Vector3 axis,
        out Quaternion swing,
        out Quaternion twist
    )
    {
        if (q.W < 0f)
            q = Quaternion.Negate(q);
        var along = Vector3.Dot(new Vector3(q.X, q.Y, q.Z), axis) * axis;
        twist = new Quaternion(along, q.W);
        float len = twist.Length();
        twist = len < 1e-6f ? Quaternion.Identity : Quaternion.Multiply(twist, 1f / len);
        swing = Quaternion.Multiply(q, Quaternion.Conjugate(twist));
    }

    /// <summary>Signed twist of <paramref name="q"/> about unit <paramref name="axis"/>, radians in [-pi, pi]
    /// (right-hand rule in System.Numerics, Unity's AngleAxis sense).</summary>
    public static float TwistAngle(Quaternion q, Vector3 axis)
    {
        if (q.W < 0f)
            q = Quaternion.Negate(q);
        return 2f * MathF.Atan2(Vector3.Dot(new Vector3(q.X, q.Y, q.Z), axis), q.W);
    }

    /// <summary>The turn equal to <paramref name="angle"/> nearest <paramref name="previous"/>, wrapped to the
    /// other side only once it is more than <see cref="WrapHysteresis"/> past a half turn.</summary>
    public static float Unwrap(float angle, float previous)
    {
        const float Turn = 2f * MathF.PI;
        float a = angle + Turn * MathF.Round((previous - angle) / Turn);
        if (a > MathF.PI + WrapHysteresis)
            a -= Turn;
        else if (a < -MathF.PI - WrapHysteresis)
            a += Turn;
        return a;
    }

    /// <summary>Splits a <paramref name="total"/> twist (radians) into the forearm's roll and what is left on the
    /// wrist. <paramref name="elbow"/> is the roll the elbow already carries off its bind pose before the forearm's
    /// (the scout's animation leaves 31 degrees there); the forearm takes the twist until the two reach
    /// <see cref="MaxElbow"/>. A folded elbow's roll has no steady reading, so it counts for at most half the cap and
    /// the forearm always has that much room either way.</summary>
    public static void Split(float total, float elbow, out float forearm, out float wrist)
    {
        elbow = Math.Clamp(elbow, -0.5f * MaxElbow, 0.5f * MaxElbow);
        forearm = Math.Clamp(total, -MaxElbow - elbow, MaxElbow - elbow);
        wrist = total - forearm;
    }

    /// <summary>Most roll the elbow's skin is drawn with (radians): it is blended between two bones, so it is drawn
    /// about cos(half the roll) as wide. The game's idle arm carries 31 degrees (0.92 of the width with its bend) and
    /// looks round, 57 reads slightly narrow, and from about 90 the strap is a waist (#388).</summary>
    public const float MaxDrawnElbow = MathF.PI / 4f;

    /// <summary>The bends (radians) between which an elbow's roll stops being a steady reading (a sideways tilt counts
    /// by the tangent of half the bend) and <see cref="UpperRoll"/> lets go of it.</summary>
    private const float FoldFrom = 130f * MathF.PI / 180f;
    private const float FoldTo = 160f * MathF.PI / 180f;

    /// <summary>
    /// How far (radians) the drawn upper arm rolls about its own axis after the forearm, so that an elbow rolled
    /// <paramref name="elbow"/> off its bind pose, up to the <see cref="MaxElbow"/> the forearm takes it to, is drawn with at
    /// most <see cref="MaxDrawnElbow"/>: the rest shows at the
    /// shoulder, under the sleeve, and neither the elbow nor the hand moves (#388). It is back to nothing at a
    /// half turn, where the reading changes side, so it has no jump. An elbow whose <paramref name="bend"/> is past
    /// <see cref="FoldTo"/> is drawn as it is.
    /// </summary>
    public static float UpperRoll(float elbow, float bend)
    {
        float off = MathF.Abs(elbow);
        float over = MathF.Max(0f, MathF.Min(off - MaxDrawnElbow, MathF.PI - off));
        float steady = Math.Clamp((FoldTo - bend) / (FoldTo - FoldFrom), 0f, 1f);
        return elbow < 0f ? -over * steady : over * steady;
    }

    /// <summary>The roll the upper arm is drawn with a frame of <paramref name="dt"/> seconds after it was drawn with
    /// <paramref name="shown"/>: on its way to <see cref="UpperRoll"/> at <see cref="MaxRollRate"/> at most. An arm
    /// folding from own-back to the hips let go of its roll at twice that rate.</summary>
    public static float FollowUpper(float shown, float elbow, float bend, float dt)
    {
        float step = MaxRollRate * MathF.Max(dt, 0f);
        return shown + Math.Clamp(UpperRoll(elbow, bend) - shown, -step, step);
    }

    /// <summary>
    /// Shares the wrist roll with the forearm. <paramref name="relative"/> is the hand's rotation off its rest
    /// pose in the forearm's frame (forearm^-1 * hand * rest^-1) and <paramref name="axis"/> the forearm's unit
    /// long axis in that frame, <paramref name="elbow"/> the elbow's roll off its bind pose before this
    /// (<see cref="Split"/>). Returns the hand's new relative rotation for a forearm turned by
    /// <paramref name="forearm"/> (forearm' = forearm * <paramref name="forearm"/>): forearm' * result is always the
    /// original hand. Only the forearm's roll is capped and moved at most <see cref="MaxRollRate"/> *
    /// <paramref name="dt"/> per tick; the wrist takes the rest. <paramref name="state"/> carries the roll from tick
    /// to tick; <c>default</c> resets it.
    /// </summary>
    public static Quaternion Spread(
        Quaternion relative,
        Vector3 axis,
        float elbow,
        ref TwistState state,
        float dt,
        out Quaternion forearm
    )
    {
        Decompose(relative, axis, out var swing, out var raw);
        float total = Unwrap(TwistAngle(raw, axis), state.Total);
        Split(total, elbow, out float f, out _);
        if (!state.Ready)
        {
            state.Forearm = f;
            state.Ready = true;
        }
        else
        {
            float step = MaxRollRate * MathF.Max(dt, 0f);
            state.Forearm += Math.Clamp(f - state.Forearm, -step, step);
        }
        state.Total = total;
        float wrist = MathF.IEEERemainder(total - state.Forearm, 2f * MathF.PI);
        forearm = Quaternion.CreateFromAxisAngle(axis, state.Forearm);
        // forearm * result = swing * twist(total) = relative, so the hand is always on its controller.
        var turned = Quaternion.Multiply(
            Quaternion.Conjugate(forearm),
            Quaternion.Multiply(swing, forearm)
        );
        return Quaternion.Multiply(turned, Quaternion.CreateFromAxisAngle(axis, wrist));
    }

    /// <summary>Fastest an arm bone takes up another clip's roll (radians per second, <see cref="FollowRoll"/>): 2
    /// degrees a 60 Hz tick, which the ragdoll follows with the hand in place. Replayed on the room step, from 360 degrees
    /// a second down the hand slides no further than with no change of roll at all.</summary>
    public const float MaxClipRollRate = 2f * MathF.PI / 3f;

    /// <summary>The roll an arm bone shows, carried between ticks of <see cref="FollowRoll"/> (radians).
    /// <c>default</c> is a reset: the next tick takes the clip's at once.</summary>
    public struct RollState
    {
        public float Roll;
        public bool Ready;
    }

    /// <summary>
    /// The turn about its own axis (radians) that keeps an arm bone's roll steady when the animation under the IK
    /// changes. The two-bone solve puts the elbow and the hand, and each bone keeps the roll off the arm's plane
    /// (<paramref name="roll"/>) that its clip has: the scout's idles bend the elbow about axes up to 140 degrees apart, the
    /// walk about another. A clip change swapped it within a tick or two, and the ragdoll arm, thrown round by up to
    /// 122 degrees, took the hand 0.13-0.15 m off its controller (#289). The roll shown moves to the clip's at
    /// <see cref="MaxClipRollRate"/> over <paramref name="dt"/>, the shorter way.
    /// </summary>
    public static float FollowRoll(ref RollState state, float roll, float dt)
    {
        const float Turn = 2f * MathF.PI;
        if (!state.Ready)
            state = new RollState { Roll = roll, Ready = true };
        float step = MaxClipRollRate * MathF.Max(dt, 0f);
        state.Roll += Math.Clamp(MathF.IEEERemainder(roll - state.Roll, Turn), -step, step);
        return MathF.IEEERemainder(state.Roll - roll, Turn);
    }
}
