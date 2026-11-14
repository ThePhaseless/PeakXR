using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The avatar's eyes relative to the body root the view rides (forward, up), learned from the eye renderers. A
/// sample is taken only on a still stand that <see cref="StandsStill"/> lets through: a bent spine puts the avatar's
/// eyes on the headset, so even a 2 cm held lean, sampled, would glide the offset (and the view) after the head, and
/// a walk's eyes sit elsewhere on the body than the idle pose's. The first sample replaces the starting guess at once;
/// later samples glide at 1/s, so the model re-learns on every still stand (a pickup's idle, a new spawn).
/// <see cref="Converged"/> latches once the offset is within 1 cm of a sample; the lean waits for it, so the learning
/// finishes on unleaned eyes.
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

    /// <summary>Most level distance (metres) a tracked hand may sit from the head: a reaching arm pulls the body after
    /// it (#97: 0.04 m at 0.65 m reach), an arm-biased model. Measured from the head the hands hang from, not the mass
    /// centre, which sits up to 0.26 m behind the eyes: the self-test's idle hands sit 0.39 m (level) off the head.</summary>
    public const float MaxHandReach = 0.45f;

    /// <summary>Whether a still stand may be sampled: the bend under <see cref="MaxBendDegrees"/> and
    /// <see cref="HandsIn"/>.</summary>
    public static bool StandsStill(
        float bendDegrees,
        Vector3 head,
        bool leftTracked,
        Vector3 left,
        bool rightTracked,
        Vector3 right
    ) => bendDegrees < MaxBendDegrees && HandsIn(head, leftTracked, left, rightTracked, right);

    /// <summary>Each tracked hand within <see cref="MaxHandReach"/> (level) of <paramref name="head"/>. An untracked
    /// hand does not count.</summary>
    public static bool HandsIn(
        Vector3 head,
        bool leftTracked,
        Vector3 left,
        bool rightTracked,
        Vector3 right
    ) =>
        (!leftTracked || LevelReach(head, left) <= MaxHandReach)
        && (!rightTracked || LevelReach(head, right) <= MaxHandReach);

    /// <summary>Level distance (metres) from <paramref name="head"/> to <paramref name="hand"/>.</summary>
    public static float LevelReach(Vector3 head, Vector3 hand)
    {
        float x = hand.X - head.X,
            z = hand.Z - head.Z;
        return System.MathF.Sqrt(x * x + z * z);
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

    /// <returns>Whether the sample was used.</returns>
    public bool Sample(Vector2 sample, bool leaning, float dt)
    {
        if (leaning)
            return false;
        Offset = Have ? Vector2.Lerp(Offset, sample, ExpSmooth.Factor(1f, dt)) : sample;
        Have = true;
        if (Vector2.Distance(Offset, sample) < ConvergedWithin)
            Converged = true;
        return true;
    }

    public void Reset()
    {
        Offset = _initial;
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
