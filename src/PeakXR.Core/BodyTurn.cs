using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>What <see cref="BodyTurn.Update(in TurnInputs, float)"/> reads each physics step.</summary>
public struct TurnInputs
{
    /// <summary>The look's heading (degrees); NaN when there is none (an untracked head), and the headings hold.</summary>
    public float Look;

    /// <summary>The body just stands (<see cref="HoldGate.Free"/>, whatever an outside force does).</summary>
    public bool Free;

    /// <summary>How far a snap or smooth turn turned the rig since the last update (degrees): the player turning the
    /// whole body, hands and all, so both headings come along at once.</summary>
    public float RigTurn;

    /// <summary>A tracked hand means to use a body slot, or a thorn, tick or stuck item on the player's own body (#350): the
    /// chest holds so the spot stays under the hand.</summary>
    public bool Frozen;

    /// <summary>The look-down lock holds: the player looks at the body, and the hands uncover something there.</summary>
    public bool LookDown;

    /// <summary>An item is held in both hands: a chest a fast spin leaves behind them stays there, as it always has
    /// (#183, #269).</summary>
    public bool TwoHand;

    public TorsoHand Left;
    public TorsoHand Right;
}

/// <summary>
/// The local VR body's two headings under a head that turns on its neck (#183, #169, #50). The game turns the whole
/// ragdoll to the look every physics step, so a glance swings the feet across the ground; a person's feet stay put for a
/// glance, and their chest goes where their hands work. So the chest (<see cref="Heading"/>, T, the frame of the eyes)
/// follows the hands (<see cref="TorsoAxis"/>) and holds while they say nothing; the neck drags it by exactly the excess
/// once the head is past <see cref="NeckLimit"/>. The hips (<see cref="Hips"/>, H, what the feet stand on) stay until
/// the chest is twisted past <see cref="TwistLimit"/> over them, then step at <see cref="Rate"/>, and come along with a
/// faster turn past <see cref="WaistMax"/>. A snap or smooth turn
/// is no glance: both come with it. While anything but standing moves the body, both catch up at
/// <see cref="CatchUpRate"/>: the stick and the walk go along the look, and a body in the air has no feet to load.
/// No timers: every rule is a limit, a rate or a first-order follow.
/// </summary>
public sealed class BodyTurn
{
    /// <summary>How far a head turns on its neck (degrees) before it drags the chest: active rotation is about 70-80 per
    /// side, and the self-tests' 70 degree glances stay pure neck.</summary>
    public const float NeckLimit = 75f;

    /// <summary>The neck's anatomical end (degrees), taken while a hand is in a body slot.</summary>
    public const float NeckMax = 90f;

    /// <summary>How far the chest twists over the hips (degrees) before the feet step. A person's waist gives about
    /// 40, but the scout's shoulders swing out from under the view with the twist (0.17 m at 40), and the lean brings
    /// them back only so far (<see cref="BodyLean.TwistBack"/>): at 25 it is about a 10 degree tilt (#183).</summary>
    public const float TwistLimit = 25f;

    /// <summary>The most a waist gives in a hurry (degrees): past it the chest drags the hips along, as the neck drags the
    /// chest. With the hips left at <see cref="Rate"/> a half turn in 0.6 s put them 131 degrees behind the head and held
    /// the chest (<see cref="TwistMax"/>) 36 behind the hands; a hand then went round the outside of its shoulder and the
    /// forearm reached the head (vr.655, #199).</summary>
    public const float WaistMax = 60f;

    /// <summary>How fast (degrees/s) the chest drags the hips past <see cref="WaistMax"/>: in a 0.6 s half turn the chest
    /// then trails the head no further than at its own 540 (18 degrees), and each physics step turns the legs 4.8
    /// degrees, not 8.7, which lifted a foot 0.013-0.025 m (vr.45b, #384).</summary>
    public const float WaistRate = 240f;

    /// <summary>The most the chest leads the hips (degrees) on a step whose look jumped.</summary>
    public const float TwistMax = 90f;

    /// <summary>The chest's top turn rate (degrees/s), just over the peak of vr.45b's eased 180 (450).</summary>
    public const float TorsoRate = 540f;

    /// <summary>The chest's follow of a fully sure hand axis (s, time constant).</summary>
    public const float AxisTau = 0.05f;

    /// <summary>How fast the standing feet step (degrees/s) within <see cref="WaistMax"/>: a person turning on the spot,
    /// and the pivot's free-turn rate.</summary>
    public float Rate = 120f;

    /// <summary>How fast the body catches up while it is not just standing (degrees/s): about 0.1 s for a turned head.</summary>
    public float CatchUpRate = 720f;

    /// <summary>The look's gap to the body (degrees) under which the eye model samples the standing eyes
    /// (rig.camera): a head turned inside it would carry its turn into the model.</summary>
    public const float HeadSlack = 6f;

    /// <summary>How far the hands may shift against each other and the neck (m) and still have turned as one: hands waver
    /// in a spin, and one that reaches back beside a crossed one goes farther (0.18 still tells every pair of the arm
    /// sweep's poses apart).</summary>
    const float HandsKept = 0.15f;

    static readonly Vector3 Apart = new(float.NaN);

    float _neck = NeckLimit;
    Vector3 _hands = Apart;

    /// <summary>The chest's heading (degrees, T): the frame of the eyes. NaN before the first <see cref="Update"/>.</summary>
    public float Heading { get; private set; } = float.NaN;

    /// <summary>The hips' heading (degrees, H): what the feet stand on. NaN with <see cref="Heading"/>.</summary>
    public float Hips { get; private set; } = float.NaN;

    /// <summary>The chest's twist over the hips (degrees, T - H), NaN while off.</summary>
    public float Twist => BodySlotLayout.DeltaAngle(Hips, Heading);

    /// <summary>The hand axis's confidence on the last step (0 to 1).</summary>
    public float AxisWeight { get; private set; }

    /// <summary>The last step had a hand in a body slot or at something on the body.</summary>
    public bool Frozen { get; private set; }

    /// <summary>The twist (degrees) under which nothing is left to close.</summary>
    public const float ClosedTwist = 0.5f;

    /// <summary>
    /// A twist is being closed on this step: the body is not just standing (<paramref name="free"/> false), so both
    /// headings catch up to the look, and the chest was still twisted <paramref name="twistBefore"/> over the hips
    /// going into it. The hips moving is no sign of it: under a real head they follow the look through a whole walk.
    /// </summary>
    public static bool ClosingTwist(bool free, float twistBefore) =>
        !free && MathF.Abs(twistBefore) >= ClosedTwist;

    /// <returns><see cref="Heading"/>.</returns>
    public float Update(in TurnInputs inputs, float dt)
    {
        float look = inputs.Look;
        Frozen = inputs.Frozen;
        AxisWeight = 0f;
        if (float.IsNaN(Heading))
        {
            if (!float.IsNaN(look))
                Heading = Hips = look;
            _neck = NeckLimit;
            return Heading;
        }
        Heading += inputs.RigTurn;
        Hips += inputs.RigTurn;
        // A slot freeze widens the neck at once; out of it the excess drains at a rate, so the chest is not snapped.
        _neck = inputs.Free && inputs.Frozen ? NeckMax : Toward(_neck, NeckLimit, TorsoRate * dt);
        if (float.IsNaN(look))
            return Heading;
        if (!inputs.Free)
        {
            Heading = Toward(Heading, look, CatchUpRate * dt);
            Hips = Toward(Hips, look, CatchUpRate * dt);
            return Heading;
        }
        if (!inputs.Frozen && !inputs.LookDown)
        {
            float axis = TorsoAxis.Target(
                inputs.Left,
                inputs.Right,
                Heading,
                look,
                out float confidence,
                TurnAsOne(inputs)
            );
            AxisWeight = confidence;
            float follow =
                BodySlotLayout.DeltaAngle(Heading, axis)
                * (1f - MathF.Exp(-confidence * dt / AxisTau));
            Heading += Math.Clamp(follow, -TorsoRate * dt, TorsoRate * dt);
        }
        float off = BodySlotLayout.DeltaAngle(Heading, look);
        if (MathF.Abs(off) > _neck)
            Heading = look - MathF.Sign(off) * _neck;
        float twist = BodySlotLayout.DeltaAngle(Hips, Heading);
        if (MathF.Abs(twist) > TwistLimit)
            Hips +=
                MathF.Sign(twist)
                * MathF.Max(
                    MathF.Min(MathF.Abs(twist) - TwistLimit, Rate * dt),
                    MathF.Min(MathF.Abs(twist) - WaistMax, WaistRate * dt)
                );
        twist = BodySlotLayout.DeltaAngle(Hips, Heading);
        if (MathF.Abs(twist) > TwistMax)
            Heading = Hips + MathF.Sign(twist) * TwistMax;
        return Heading;
    }

    /// <summary>The hands have kept their places to each other (<see cref="HandsKept"/>) since both were last ahead of the
    /// chest: what put one behind it was a turn the chest fell behind in, not a reach.</summary>
    bool TurnAsOne(in TurnInputs inputs)
    {
        TorsoHand left = inputs.Left,
            right = inputs.Right;
        // The neck, the two hands: three distances no turn changes.
        var hands = new Vector3(
            left.Level.Length(),
            right.Level.Length(),
            Vector2.Distance(left.Level, right.Level)
        );
        // Read only here, where neither answer moves the chest, so taking or letting go mid-turn jerks nothing.
        if (TorsoAxis.BothAhead(left, right, Heading))
            _hands = inputs.TwoHand ? Apart : hands;
        // Once let go it stays so until both are ahead again, so a hand at the edge can't switch it back and forth.
        else if (!(Vector3.Distance(_hands, hands) <= HandsKept))
            _hands = Apart;
        return !float.IsNaN(_hands.X);
    }

    static float Toward(float from, float to, float step)
    {
        float off = BodySlotLayout.DeltaAngle(from, to);
        return MathF.Abs(off) <= step ? from + off : from + MathF.Sign(off) * step;
    }

    /// <summary>The rig's yaw (degrees) as last counted by <see cref="TurnRig"/>.</summary>
    public float RigYaw { get; private set; }

    /// <summary>Counts the rig's yaw at a physics step, however many frames it turned over. Runs through a
    /// <see cref="Reset"/> too, so a turn made with no heading is never counted later.</summary>
    /// <returns>The turn since the last count (degrees), for <see cref="TurnInputs.RigTurn"/>.</returns>
    public float TurnRig(float rigYaw)
    {
        float turn = BodySlotLayout.DeltaAngle(RigYaw, rigYaw);
        RigYaw = rigYaw;
        return turn;
    }

    /// <summary>A rig-yaw write that is no player turn (a recenter, a takeover's restore, a static view): the rig goes
    /// from <paramref name="before"/> to <paramref name="after"/> and the body stays where it faces. A turn made before
    /// the write and not yet counted is real, so it still turns both headings.</summary>
    public void RebaseRig(float before, float after)
    {
        float turn = BodySlotLayout.DeltaAngle(RigYaw, before);
        Heading += turn;
        Hips += turn;
        RigYaw = after;
    }

    /// <summary>The look (degrees) as the head holds it now: the look was written at the rig's yaw
    /// <paramref name="lookRigYaw"/>, and the head turns with the rig until the next write. NaN means the look does not
    /// turn with the rig (an untracked head).</summary>
    public static float LookAt(float lookYaw, float lookRigYaw, float rigYaw) =>
        float.IsNaN(lookRigYaw) ? lookYaw : lookYaw + BodySlotLayout.DeltaAngle(lookRigYaw, rigYaw);

    /// <summary><see cref="Heading"/> with the rig's turn since the last count: the next step stands on it, and a pose
    /// built between steps has to turn with it now.</summary>
    public float HeadingAt(float rigYaw) => Heading + BodySlotLayout.DeltaAngle(RigYaw, rigYaw);

    /// <summary>What the local head takes of the look on top of the body's <paramref name="heading"/> (degrees), for what
    /// shows or reads the head: none within <see cref="HeadSlack"/>, or with no heading (NaN).</summary>
    public static float HeadOnNeck(float heading, float look)
    {
        if (float.IsNaN(heading))
            return 0f;
        float off = BodySlotLayout.DeltaAngle(heading, look);
        return off - Math.Clamp(off, -HeadSlack, HeadSlack);
    }

    public void Reset()
    {
        Heading = float.NaN;
        Hips = float.NaN;
        AxisWeight = 0f;
        Frozen = false;
        _neck = NeckLimit;
        _hands = Apart;
    }
}
