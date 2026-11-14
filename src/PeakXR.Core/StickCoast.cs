namespace PeakXR.Core;

/// <summary>The stick walking the body, and the coast after it lets go: the game's eased input and drag carry the
/// body on for 0.3-0.5 s (run 2026-11-14-rig-final vr.395 f35503-f35512), and that travel is still the stick's, so the
/// stick share covers it and the self-test's I1 leaves it out.</summary>
public sealed class StickCoast
{
    /// <summary>Stick deflection past which the stick walks the body (D§2.3.5).</summary>
    public const float WalkMove = 0.1f;

    /// <summary>Level body speed (m/s) under which the coast has ended, as <see cref="OwnMotion"/>'s walk coast.</summary>
    public float StillSpeed = 0.05f;

    /// <summary>Seconds the body must stay under <see cref="StillSpeed"/> before the coast has ended.</summary>
    public float StillSeconds = 0.3f;

    /// <summary>Longest coast (s): a walked body is still within a second of the input ending.</summary>
    public float MaxCoastSeconds = 1f;

    float _for;
    float _still;

    /// <summary>The stick is past <see cref="WalkMove"/> this update.</summary>
    public bool Walking { get; private set; }

    /// <summary>The stick has let go and the body still coasts from its walk.</summary>
    public bool Coasting { get; private set; }

    /// <summary>The stick walks the body or the body coasts from it.</summary>
    public bool Active => Walking || Coasting;

    /// <summary>One update with the stick's deflection, the body's level speed (m/s) and the step (s).</summary>
    public void Update(float stickMove, float levelSpeed, float dt)
    {
        if (!float.IsFinite(stickMove))
            stickMove = 0f;
        if (!float.IsFinite(levelSpeed))
            levelSpeed = 0f;
        if (!float.IsFinite(dt))
            dt = 0f;

        bool was = Walking;
        Walking = stickMove > WalkMove;
        if (Walking || was)
        {
            Coasting = !Walking;
            _for = _still = 0f;
        }
        if (!Coasting)
            return;

        _for += dt;
        _still = levelSpeed < StillSpeed ? _still + dt : 0f;
        if (_still >= StillSeconds || _for >= MaxCoastSeconds)
            Coasting = false;
    }

    /// <summary>Forgets the walk and its coast.</summary>
    public void Reset()
    {
        Walking = Coasting = false;
        _for = _still = 0f;
    }
}

/// <summary>Why the stick share is closed this frame: the first closed term, in the gate's order, so one trace line
/// names the term that kept the share from absorbing (run 2026-11-14-rig-final: a stick walk never absorbed and no log
/// said which term held it).</summary>
public static class StickShareGate
{
    /// <summary>The first closed term's name, or null when the share is open.</summary>
    public static string Why(
        bool stickActive,
        bool stanceWalking,
        bool upright,
        bool grounded,
        bool carried,
        bool pivotHeldOff,
        bool slideOrGround
    )
    {
        if (!stickActive)
            return "stick idle";
        if (stanceWalking)
            return "stance walk";
        if (!upright)
            return "not upright";
        if (!grounded)
            return "airborne";
        if (carried)
            return "carried";
        if (pivotHeldOff)
            return "outside";
        return slideOrGround ? "slide or ground" : null;
    }
}
