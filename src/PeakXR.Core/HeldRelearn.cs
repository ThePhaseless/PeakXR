using System;

namespace PeakXR.Core;

/// <summary>
/// How far the eyes' height was learned anew (<see cref="EyeCalibration"/>) while the view's height was held
/// (<see cref="ViewHeight"/>). The scout stands differently on level ground than on a slope, its eyes 0.95 and 0.99 m over
/// the hip, and the model follows while the held view stays where it was, by design: the gap that leaves is no slip of
/// the view or the body. For the self-test's <c>I1-height</c>.
/// </summary>
public sealed class HeldRelearn
{
    /// <summary>The most that counts (m): the two stands' 0.04 m. A model further off has learned something wrong.</summary>
    public const float Most = 0.045f;

    float _from = float.NaN;

    /// <param name="learned">The learned eyes' height over the hip now (m).</param>
    /// <param name="held">The view's height is held.</param>
    /// <returns>The change since the hold took over (m, up).</returns>
    public float Update(float learned, bool held)
    {
        if (!held || float.IsNaN(_from))
            _from = learned;
        return Math.Clamp(learned - _from, -Most, Most);
    }
}
