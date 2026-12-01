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
/// say nothing about the chest. The pair and the reach blend continuously, with no switch between them.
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

    const float Deg = 180f / MathF.PI;

    /// <summary>How much a hand says about the chest at <paramref name="torso"/> (degrees), 0 to 1.</summary>
    public static float HandWeight(in TorsoHand hand, float torso)
    {
        if (!hand.Tracked || hand.Busy)
            return 0f;
        return Ramp(hand.Level.Length(), ExtendZero, ExtendFull)
            * Ramp(Vector2.Dot(hand.Level, Facing(torso)), ShoulderZero, ShoulderFull)
            * Ramp(hand.Rise, RiseZero, RiseFull);
    }

    /// <summary>The heading (degrees) the hands put the chest at, and how sure they are (0 to 1, 0 when no hand counts).
    /// <paramref name="torso"/> is the chest's heading now, <paramref name="look"/> the look's, both degrees.</summary>
    public static float Target(
        in TorsoHand a,
        in TorsoHand b,
        float torso,
        float look,
        out float confidence
    )
    {
        float wa = HandWeight(a, torso),
            wb = HandWeight(b, torso);

        float pair = 0f,
            facing = torso;
        var axis = b.Level - a.Level;
        float spread = axis.Length();
        if (wa > 0f && wb > 0f && spread > 1e-6f)
        {
            facing = Heading(new Vector2(axis.Y, -axis.X));
            if (MathF.Abs(BodySlotLayout.DeltaAngle(facing, look)) > 90f)
                facing += 180f;
            // Hands behind the facing they would define say nothing for it: a head glanced past 90 degrees off the
            // hands' line picks the back facing, which the hands, still out in front, deny. Both hands lie on the
            // line across that facing, so one hand's offset along it is the pair's.
            pair =
                wa
                * wb
                * Ramp(spread, SpreadZero, SpreadFull)
                * Ramp(MathF.Abs(BodySlotLayout.DeltaAngle(facing, look)), AlignZero, AlignFull)
                * Ramp(Vector2.Dot(a.Level, Facing(facing)), ShoulderZero, ShoulderFull);
        }

        float reach = 0f,
            reachTarget = torso;
        var sum = wa * a.Level + wb * b.Level;
        if (sum.Length() >= 1e-3f)
        {
            float off = BodySlotLayout.DeltaAngle(torso, Heading(sum));
            if (MathF.Abs(off) > ReachSlack)
                reachTarget = torso + off - MathF.Sign(off) * ReachSlack;
            reach = ReachShare * MathF.Max(wa, wb);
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
