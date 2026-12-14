using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The avatar's eyes relative to a point of the body (forward, up), learned from the eye renderers. Upright that point
/// is the trunk's mass centre: the arms move the whole body's by up to 0.07 m under eyes that stand still, and a model
/// over it rested wherever they were at its last sample, 0.244 to 0.280 m, another in every launch (#318, #368). The hands gates below date from that model; now they only delay samples. A
/// sample is taken only on a still stand that <see cref="MaySample"/> lets through: a bent spine puts the avatar's
/// eyes on the headset, so even a 2 cm held lean, sampled, would glide the offset (and the view) after the head, and
/// a walk's eyes sit elsewhere on the body than the idle pose's. The first sample replaces the starting guess at once;
/// later samples glide at 1/s, so the model re-learns on every still stand (a pickup's idle, a new spawn).
/// <see cref="Converged"/> holds once the offset is within 1 cm of a sample, until <see cref="Relearn"/>; the lean
/// waits for it, so the learning finishes on unleaned eyes.
/// </summary>
public sealed class EyeCalibration
{
    const float ConvergedWithin = 0.01f;

    readonly Vector2 _initial;

    public EyeCalibration(Vector2 initial)
    {
        _initial = initial;
        Offset = initial;
    }

    public Vector2 Offset { get; private set; }

    /// <summary>At least one sample was taken.</summary>
    public bool Have { get; private set; }

    public bool Converged { get; private set; }

    /// <summary>The last sample was taken with the hands out, so the model carries the arms' pull until
    /// <see cref="Relearn"/>, <see cref="Converged"/> or not.</summary>
    public bool HandsOut { get; private set; }

    /// <summary>Most the first sample may move the offset (metres) and still land in view: about the tracking jitter of a
    /// still head, too small to see. A bigger first change is applied behind a blink.</summary>
    public const float BlinkAbove = 0.02f;

    /// <summary>Taking <paramref name="sample"/> as the first one would move the view visibly: the caller applies it
    /// behind a blink (fade to black, apply, fade back), never as a jump in view. Only the height counts: the forward
    /// part moves only the debt, never the view.</summary>
    public bool FirstSampleNeedsBlink(Vector2 sample) =>
        !Have && System.Math.Abs(Offset.Y - sample.Y) > BlinkAbove;

    /// <summary>Most spine bend (degrees) a sample may carry: the bend moves the eyes onto the headset.</summary>
    public const float MaxBendDegrees = 0.5f;

    /// <summary>Most level distance (real metres) a tracked hand may sit from the head: arms ahead pull the mass centre
    /// after them, an arm-biased model. Hands 0.40 m ahead read 0.024 m off hanging ones (#318), a 0.65 m reach 0.04 m
    /// (#97), so here the pull is about the lean's own deadband (<see cref="BodyLean.WantDeadband"/>). Real metres: in
    /// world units one pose changed sides with the world scale, and the model with it (#265, #318). Measured from the
    /// head the hands hang from, not the mass centre, which sits up to 0.26 m behind the eyes: the self-test's idle
    /// hands sit 0.39 m off the head.</summary>
    public const float MaxHandReach = 0.45f;

    /// <summary>Whether a still stand may be sampled: the bend under <see cref="MaxBendDegrees"/>, and the hands in
    /// (<see cref="HandsIn"/>) once <see cref="Converged"/>. The lean, the stance walk and the pivot wait for a first
    /// sample, so a player who holds the hands out from the start would never get them (#346); the arms' pull such a
    /// model carries leaves with <see cref="Relearn"/>.</summary>
    public bool MaySample(float bendDegrees, bool handsIn) =>
        bendDegrees < MaxBendDegrees && (handsIn || !Converged);

    /// <summary>Most spine bend (degrees) the arms' pull alone asks for: 0.04 m at a full reach (#97) over the head joint's
    /// 0.57 m from the spine's pivot.</summary>
    public const float PullBendDegrees = 5f;

    /// <summary>A model learned with the hands out is learned again on a still stand with them in: the lean closes
    /// (<see cref="Converged"/>), and the samples glide the arms' pull out until it opens again. Left alone, the pull is a
    /// debt the lean bends for, past <see cref="MaxBendDegrees"/>, so no later sample would ever land. A bend past
    /// <see cref="PullBendDegrees"/> is the player's own lean: it stays, and the learning waits.</summary>
    public void Relearn(float bendDegrees, bool handsIn)
    {
        if (!HandsOut || !handsIn || bendDegrees > PullBendDegrees)
            return;
        HandsOut = false;
        Converged = false;
    }

    /// <summary>Each tracked hand within <see cref="MaxHandReach"/> (level) of <paramref name="head"/>, all three in a
    /// world the rig draws <paramref name="rigScale"/> units a real metre. An untracked hand does not count.</summary>
    public static bool HandsIn(
        Vector3 head,
        bool leftTracked,
        Vector3 left,
        bool rightTracked,
        Vector3 right,
        float rigScale
    ) =>
        (!leftTracked || LevelReach(head, left, rigScale) <= MaxHandReach)
        && (!rightTracked || LevelReach(head, right, rigScale) <= MaxHandReach);

    /// <summary>Level distance in real metres from <paramref name="head"/> to <paramref name="hand"/>, world points under
    /// a rig of <paramref name="rigScale"/> units a metre.</summary>
    public static float LevelReach(Vector3 head, Vector3 hand, float rigScale)
    {
        float x = hand.X - head.X,
            z = hand.Z - head.Z;
        return WorldScale.ToReal(System.MathF.Sqrt(x * x + z * z), rigScale);
    }

    /// <summary>How long a first sample that needs a blink waits for a fade that comes anyway (a scene load, a
    /// respawn, a loading screen lifting) before it gets a blink of its own.</summary>
    public const float FadeWaitSeconds = 3f;

    /// <summary>When a first sample that needs a blink lands: inside a fade that is already black, else behind its
    /// own blink once <see cref="FadeWaitSeconds"/> passed without one. A new character's first still stand used to
    /// blink at once, unprompted.</summary>
    /// <param name="viewBlack">The drawn view is black now (any fade).</param>
    /// <param name="waited">Seconds since the sample was taken.</param>
    public static EyeLanding Land(bool viewBlack, float waited) =>
        viewBlack ? EyeLanding.Now
        : waited >= FadeWaitSeconds ? EyeLanding.Blink
        : EyeLanding.Wait;

    /// <param name="handsIn">Whether the hands were in (<see cref="HandsIn"/>); a model sampled without
    /// them is learned again (<see cref="Relearn"/>).</param>
    /// <returns>Whether the sample was used.</returns>
    public bool Sample(Vector2 sample, bool leaning, float dt, bool handsIn = true)
    {
        if (leaning)
            return false;
        HandsOut = !handsIn;
        Offset = Have ? Vector2.Lerp(Offset, sample, ExpSmooth.Factor(1f, dt)) : sample;
        Have = true;
        if (Vector2.Distance(Offset, sample) < ConvergedWithin)
            Converged = true;
        return true;
    }

    public void Reset()
    {
        Offset = _initial;
        HandsOut = false;
        Have = false;
        Converged = false;
    }
}

/// <summary>What to do with a pending first eye sample this frame (<see cref="EyeCalibration.Land"/>).</summary>
public enum EyeLanding
{
    /// <summary>Keep it pending: a fade may still come.</summary>
    Wait,

    /// <summary>The view is black: apply it now.</summary>
    Now,

    /// <summary>No fade came: ask for a blink and apply it at black.</summary>
    Blink,
}
