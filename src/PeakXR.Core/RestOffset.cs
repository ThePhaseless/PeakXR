using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The rest offset: what a step or a refused chord left between the head and the body, which the lean leaves out, so the
/// body stands upright on it (<see cref="BodyStance.LeanOffset"/>). While the body stands the leftover stays whole, and
/// each frame takes the part of it the debt still reaches (<see cref="BodyStance.KeepRest"/>): a head that leaned or
/// looked down and came back finds the body upright again. A body on its way uses the leftover up, as it no longer stands
/// where the step left it.
/// </summary>
public sealed class RestOffset
{
    Vector3 _left;

    /// <summary>This frame's rest (level world m).</summary>
    public Vector3 Now { get; private set; }

    /// <param name="free">The debt less the step back, which the lean would bend for (world m).</param>
    /// <param name="rested">A walk ended on this debt: all of it is the leftover.</param>
    /// <param name="turnDeg">The rig's turn since the last update, which turns the leftover with the body
    /// (<see cref="BodyStance.TurnRest"/> up to <paramref name="start"/>).</param>
    /// <param name="start">The walk's band (<see cref="StanceWalk.Start"/>).</param>
    /// <param name="refused">A chord the pivot refused since the last update, which joins the leftover.</param>
    /// <param name="standing">The body stands where the step left it: no stick, no stance walk, its feet on the
    /// ground.</param>
    public Vector3 Update(
        Vector3 free,
        bool rested,
        float turnDeg,
        float start,
        Vector3 refused,
        bool standing
    )
    {
        _left = rested
            ? new Vector3(free.X, 0f, free.Z)
            : BodyStance.TurnRest(_left, turnDeg, start) + refused;
        Now = BodyStance.KeepRest(_left, free);
        if (!standing)
            _left = Now;
        return Now;
    }

    /// <summary>The view was placed on the body, or the body owes no step: nothing is left over.</summary>
    public void Reset() => _left = Now = Vector3.Zero;
}
