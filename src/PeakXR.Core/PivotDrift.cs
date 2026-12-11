using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// How far PeakXR's pivot has moved the feet since <see cref="ViewHeight"/> began to hold (#107): the view's height
/// reads the ground at the feet less this <see cref="Offset"/>. A head turned in place swings the body about its neck
/// point to keep the eyes under the view (<see cref="BodyPivot.BodyShift"/>) and turns it about its mass centre: in
/// b54's vr.45b the root circled 0.153 m out, and on 20 degree beach sand the ground under the feet rose 0.11 m with
/// the view on it while only the head turned. That swing is no step, so the feet's whole move while the pivot lands
/// is kept out (the pieces alone left 0.02 m of the turn's rotation in, b55). The stance walk is a step: its travel
/// pays the drift back, so after a walk the view stands over the ground the body stands on. Any other move of the feet
/// is followed. Level vectors are (x, z).
/// </summary>
public sealed class PivotDrift
{
    Vector2 lastFeet;
    bool have;

    /// <summary>The pivot's share of the feet's move since the hold began (m, level); zero without a hold.</summary>
    public Vector2 Offset { get; private set; }

    /// <param name="feet">The drawn feet's level position.</param>
    /// <param name="holding"><see cref="ViewHeight.Holding"/>: only a held height keeps the drift.</param>
    /// <param name="pivoting">The pivot moves the feet (<see cref="RigMath.MovesTheFeet"/> without the walk).</param>
    /// <param name="walking">The stance walk walks: the feet's travel pays the drift back.</param>
    /// <returns><see cref="Offset"/>.</returns>
    public Vector2 Update(Vector2 feet, bool holding, bool pivoting, bool walking)
    {
        var step = have ? feet - lastFeet : Vector2.Zero;
        lastFeet = feet;
        have = true;
        if (!holding)
            return Offset = Vector2.Zero;
        var drift = Offset;
        if (walking)
        {
            float length = drift.Length();
            float paid = step.Length();
            drift = length <= paid ? Vector2.Zero : drift * ((length - paid) / length);
        }
        else if (pivoting)
            drift += step;
        return Offset = drift;
    }
}
