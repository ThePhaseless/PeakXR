using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// How far PeakXR's pivot has moved the feet since <see cref="ViewHeight"/> began to hold (#107): the view's height
/// reads the ground at the feet less this <see cref="Offset"/>. A head turned in place swings the body about its neck
/// point to keep the eyes under the view (<see cref="BodyPivot.BodyShift"/>): in b54's vr.45b the root circled 0.153 m
/// out, and on 20 degree beach sand the ground under the feet rose 0.11 m with the view on it while only the head
/// turned. That swing is no step. The stance walk is one: its own travel pays the drift back, so after a walk the view
/// stands over the ground the body stands on. Level vectors are (x, z).
/// </summary>
public sealed class PivotDrift
{
    Vector2 lastPivot;
    Vector2 lastFeet;
    bool have;

    /// <summary>The pivot's share of the feet's move since the hold began (m, level); zero without a hold.</summary>
    public Vector2 Offset { get; private set; }

    /// <param name="pivotDrawn">The pivot's pieces the drawn body has shown, cumulative (level world m).</param>
    /// <param name="feet">The drawn feet's level position.</param>
    /// <param name="holding"><see cref="ViewHeight.Holding"/>: only a held height keeps the drift.</param>
    /// <param name="walking">The stance walk walks: the feet's travel other than the pivot's pays the drift back.</param>
    /// <returns><see cref="Offset"/>.</returns>
    public Vector2 Update(Vector2 pivotDrawn, Vector2 feet, bool holding, bool walking)
    {
        var piece = have ? pivotDrawn - lastPivot : Vector2.Zero;
        var travel = have ? feet - lastFeet - piece : Vector2.Zero;
        lastPivot = pivotDrawn;
        lastFeet = feet;
        have = true;
        if (!holding)
            return Offset = Vector2.Zero;
        var drift = Offset + piece;
        if (walking)
        {
            float length = drift.Length();
            float paid = travel.Length();
            drift = length <= paid ? Vector2.Zero : drift * ((length - paid) / length);
        }
        return Offset = drift;
    }
}
