using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>One hand as the torso model reads it (<see cref="TorsoAxis"/>).</summary>
public struct TorsoHand
{
    public bool Tracked;

    /// <summary>Held by a wall climb, rope, vine, handle or carry grip: the hand goes where the world holds it, not
    /// where the chest faces.</summary>
    public bool Busy;

    /// <summary>The hand minus the player's neck, level, in world yaw: X is world x, Y is world z (real metres), so a
    /// heading is <c>atan2(X, Y)</c> as in <see cref="BodySlotLayout.HeadYawDeg"/>.</summary>
    public Vector2 Level;

    /// <summary>The hand's height over the eyes (real metres), negative below them.</summary>
    public float Rise;
}

/// <summary>
/// Where the hands put the chest (#183, #169). Two spread, extended hands lie on a line across the chest, so the chest
/// faces that line's normal; the head picks which of its two facings, so crossed arms and either hand read the same.
/// One hand clearly out pulls the chest too, at lower confidence, only as far as an arm can't reach off the chest's
/// forward (<see cref="ReachSlack"/>). Hands at the face, the chest, the sides, behind the shoulders or above the head
/// say nothing about the chest. Arms out to both sides are never two reaches (<see cref="Apart"/>), and held straight out
/// they are a pair even a little behind the shoulders (<see cref="Across"/>). The pair and the reach blend continuously, with no switch between them.
/// </summary>
public static class TorsoAxis
{
    /// <summary>The hand's level distance from the neck (m) at which it starts to count: a hand at the chest or
    /// pointing at oneself sits at 0.25-0.35 m.</summary>
    public const float ExtendZero = 0.35f;

    /// <summary>The level distance (m) at which a hand counts fully: vr.45b's scripted hands sit at about 0.55 m.</summary>
    public const float ExtendFull = 0.50f;

    /// <summary>The hand's forward offset from the neck along the chest (m) at which it counts nothing: a pack reach over
    /// the shoulder, a throw's wind-up. The pair reads the same line along its own facing, so hands in front deny the
    /// back facing a head glanced past 90 degrees would pick.</summary>
    public const float ShoulderZero = -0.10f;

    /// <summary>The forward offset (m) at which the shoulder line lets the hand count fully.</summary>
    public const float ShoulderFull = 0f;

    /// <summary>A hand this far over the eyes (m) or lower counts fully.</summary>
    public const float RiseFull = 0.05f;

    /// <summary>A hand this far over the eyes (m) or higher is a climb reach and counts nothing.</summary>
    public const float RiseZero = 0.20f;

    /// <summary>The hands' level spread (m) under which they make no line.</summary>
    public const float SpreadZero = 0.20f;

    /// <summary>The spread (m) at which the pair counts fully.</summary>
    public const float SpreadFull = 0.40f;

    /// <summary>The pair's facing this close to the look (degrees) or closer counts fully.</summary>
    public const float AlignFull = 60f;

    /// <summary>A pair facing this far off the look (degrees) is a line along the look, which can face either way.</summary>
    public const float AlignZero = 90f;

    /// <summary>How far an arm reaches off the chest's forward (degrees) without turning the chest: the carry pose points
    /// 27 degrees off, a hand out to the side at 90 brings the chest to 55.</summary>
    public const float ReachSlack = 35f;

    /// <summary>The one-hand reach's confidence against a full pair's.</summary>
    public const float ReachShare = 0.5f;

    /// <summary>How far out along their line, to either side of the neck (m), both hands start to be <see cref="Apart"/>:
    /// a hand hanging, on the hip or behind the back sits at 0.28 m or less.</summary>
    public const float ApartZero = 0.30f;

    /// <summary>The way out (m) at which they are apart fully, and from which they start to be
    /// <see cref="Across"/>.</summary>
    public const float ApartFull = 0.45f;

    /// <summary>The way out (m) at which they are across fully: a straight arm puts its hand at 0.65-0.75.</summary>
    public const float AcrossFull = 0.60f;

    /// <summary>How far before or behind the neck (m) the line of two arms straight out still passes.</summary>
    public const float DepthFull = 0.15f;

    /// <summary>This far from the neck (m) the line is no longer theirs.</summary>
    public const float DepthZero = 0.30f;

    /// <summary>The line's facing this close to the chest (degrees) is the chest's own.</summary>
    public const float SquareFull = 15f;

    /// <summary>This far off the chest (degrees) it is one hand ahead and one behind: a throw's wind-up, a swing.</summary>
    public const float SquareZero = 35f;

    /// <summary>As <see cref="SquareFull"/>, to the look: it brings back a chest that has turned away from the line.</summary>
    public const float LookFull = 10f;

    /// <summary>As <see cref="SquareZero"/>, to the look.</summary>
    public const float LookZero = 25f;

    const float Deg = 180f / MathF.PI;

    /// <summary>How much a hand says about the chest at <paramref name="torso"/> (degrees), 0 to 1.</summary>
    public static float HandWeight(in TorsoHand hand, float torso)
    {
        if (!hand.Tracked || hand.Busy)
            return 0f;
        return Ramp(hand.Level.Length(), ExtendZero, ExtendFull)
            * ShoulderWeight(hand, torso)
            * Ramp(hand.Rise, RiseZero, RiseFull);
    }

    /// <summary>
    /// How much the hands are out to both sides of the neck on one line past it (0 to 1), which faces
    /// <paramref name="facing"/> (degrees). Neither of them pulls the chest alone then: the one the chest leans to
    /// counted more and the other less, so a T-pose turned the chest about 55 degrees to one side (#387).
    /// </summary>
    public static float Apart(in TorsoHand a, in TorsoHand b, float facing) =>
        Ramp(OutBothWays(a, b), ApartZero, ApartFull)
        * Ramp(MathF.Max(a.Rise, b.Rise), RiseZero, RiseFull)
        * Ramp(MathF.Abs(Vector2.Dot(a.Level, Facing(facing))), DepthZero, DepthFull);

    /// <summary>
    /// How much the hands are two arms held straight out across the chest (0 to 1), by their line's
    /// <paramref name="facing"/> (degrees): they put the chest on it even from a little behind the shoulders, where
    /// <see cref="HandWeight"/> counts neither (#387).
    /// </summary>
    public static float Across(
        in TorsoHand a,
        in TorsoHand b,
        float facing,
        float torso,
        float look
    ) =>
        Ramp(OutBothWays(a, b), ApartFull, AcrossFull)
        * Ramp(MathF.Max(a.Rise, b.Rise), RiseZero, RiseFull)
        * Ramp(Vector2.Dot(a.Level, Facing(facing)), -DepthZero, -DepthFull)
        * MathF.Max(
            Ramp(MathF.Abs(BodySlotLayout.DeltaAngle(facing, torso)), SquareZero, SquareFull),
            Ramp(MathF.Abs(BodySlotLayout.DeltaAngle(facing, look)), LookZero, LookFull)
        );

    /// <summary>Both hands stand ahead of the shoulder line of a chest at <paramref name="torso"/> (degrees).</summary>
    public static bool BothAhead(in TorsoHand a, in TorsoHand b, float torso) =>
        ShoulderWeight(a, torso) * ShoulderWeight(b, torso) >= 1f;

    /// <summary>
    /// How much two hands held out, that turned as one past a chest that fell behind (a fast spin), still face it their way
    /// (0 to 1). One of them is behind that chest's shoulder line then and counts nothing, and the other holds the chest
    /// inside <see cref="ReachSlack"/>: it stayed 72 degrees off the look until a hand moved (#183). Here both count by
    /// their own line's <paramref name="facing"/> (degrees), where the look agrees with it and the line passes well ahead of
    /// the neck. 0 with both hands ahead of the chest.
    /// </summary>
    public static float Overtaken(
        in TorsoHand a,
        in TorsoHand b,
        float facing,
        float torso,
        float look
    ) =>
        HandWeight(a, facing)
        * HandWeight(b, facing)
        * (1f - ShoulderWeight(a, torso) * ShoulderWeight(b, torso))
        * Ramp(Vector2.Dot(a.Level, Facing(facing)), DepthFull, DepthZero)
        * Ramp(MathF.Abs(BodySlotLayout.DeltaAngle(facing, look)), LookZero, LookFull);

    static float ShoulderWeight(in TorsoHand hand, float torso) =>
        Ramp(Vector2.Dot(hand.Level, Facing(torso)), ShoulderZero, ShoulderFull);

    /// <summary>How far each hand is out from the neck along the line between them (m), the nearer one; 0 for a hand that
    /// does not count, negative with both on one side.</summary>
    static float OutBothWays(in TorsoHand a, in TorsoHand b)
    {
        var along = b.Level - a.Level;
        float spread = along.Length();
        if (!a.Tracked || !b.Tracked || a.Busy || b.Busy || spread < 1e-6f)
            return 0f;
        return MathF.Min(-Vector2.Dot(a.Level, along), Vector2.Dot(b.Level, along)) / spread;
    }

    /// <summary>The heading (degrees) the hands put the chest at, and how sure they are (0 to 1, 0 when no hand counts).
    /// <paramref name="torso"/> is the chest's heading now, <paramref name="look"/> the look's, both degrees.
    /// <paramref name="asOne"/>: the hands have kept their places to each other since both were ahead of the chest, so
    /// <see cref="Overtaken"/> counts; from one pose it can't be told from a hand reaching back beside a crossed one.</summary>
    public static float Target(
        in TorsoHand a,
        in TorsoHand b,
        float torso,
        float look,
        out float confidence,
        bool asOne = false
    )
    {
        float wa = HandWeight(a, torso),
            wb = HandWeight(b, torso);

        float pair = 0f,
            apart = 0f,
            facing = torso;
        var axis = b.Level - a.Level;
        float spread = axis.Length();
        if (spread > 1e-6f)
        {
            facing = Heading(new Vector2(axis.Y, -axis.X));
            if (MathF.Abs(BodySlotLayout.DeltaAngle(facing, look)) > 90f)
                facing += 180f;
            // Hands behind the facing they would define say nothing for it: a head glanced past 90 degrees off the
            // hands' line picks the back facing, which the hands, still out in front, deny. Both hands lie on the
            // line across that facing, so one hand's offset along it is the pair's.
            apart = Apart(a, b, facing);
            pair =
                Ramp(spread, SpreadZero, SpreadFull)
                * Ramp(MathF.Abs(BodySlotLayout.DeltaAngle(facing, look)), AlignZero, AlignFull)
                * MathF.Max(
                    wa * wb * ShoulderWeight(a, facing)
                        + (asOne ? Overtaken(a, b, facing, torso, look) : 0f),
                    Across(a, b, facing, torso, look)
                );
        }

        float reach = 0f,
            reachTarget = torso;
        var sum = wa * a.Level + wb * b.Level;
        if (sum.Length() >= 1e-3f)
        {
            float off = BodySlotLayout.DeltaAngle(torso, Heading(sum));
            if (MathF.Abs(off) > ReachSlack)
                reachTarget = torso + off - MathF.Sign(off) * ReachSlack;
            reach = ReachShare * MathF.Max(wa, wb) * (1f - apart);
        }

        var v = pair * Facing(facing) + (1f - pair) * reach * Facing(reachTarget);
        if (v.LengthSquared() < 1e-12f)
        {
            confidence = 0f;
            return torso;
        }
        confidence = pair + (1f - pair) * reach;
        return Heading(v);
    }

    static Vector2 Facing(float heading) => new(MathF.Sin(heading / Deg), MathF.Cos(heading / Deg));

    static float Heading(Vector2 v) => MathF.Atan2(v.X, v.Y) * Deg;

    static float Ramp(float x, float zeroAt, float fullAt) =>
        Math.Clamp((x - zeroAt) / (fullAt - zeroAt), 0f, 1f);
}
