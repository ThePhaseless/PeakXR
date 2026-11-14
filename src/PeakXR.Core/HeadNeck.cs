using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The one neck the stance, the belt and the crouch share: a head-local offset from the eyes to the pivot the head
/// turns about. The math takes the offset as an argument; the Unity side passes <see cref="Offset"/>, the one shared
/// value.
/// </summary>
public static class HeadNeck
{
    /// <summary>Head-local eyes-to-neck offset in real metres. Set by avatar.local from <c>Avatar.NeckBack</c> and
    /// <c>Avatar.NeckDrop</c>; the default is the old belt guess.</summary>
    // shortcut: the default is the old belt guess, not a measurement; H1's NeckFit windows decide the real default.
    public static Vector3 Offset { get; set; } = BodySlotLayout.NeckFromHead;

    /// <summary>The neck point for a head pose: <c>head + headRot·offset·scale</c>.</summary>
    public static Vector3 Point(Vector3 head, Quaternion headRot, Vector3 offset, float scale) =>
        head + UnityQuat.Rotate(headRot, offset) * scale;

    /// <summary>
    /// How far the neck sits above the neck of a level head at <paramref name="eyeY"/>. The stance reads its rise here,
    /// on the same neck as the belt and the crouch (D§2.3.11), so a pitch about the neck lowers no body.
    /// </summary>
    public static float Rise(
        Vector3 head,
        Quaternion headRot,
        Vector3 offset,
        float scale,
        float eyeY
    ) => Point(head, headRot, offset, scale).Y - (eyeY + offset.Y * scale);
}

/// <summary>
/// Least-squares neck pivot from tracked head poses, so the neck default can come from measurement instead of a guess.
/// Solves <c>head_i + R_i·o = p</c> for the head-local offset o and the tracking-space pivot p (six unknowns): the
/// 6×6 normal equations are accumulated as sums and solved by eliminating p (its rows are <c>n·p = Σh + ΣR·o</c>),
/// leaving a symmetric 3×3 system in o. Positions are taken relative to the first sample for conditioning. Sums are
/// fixed fields, so <see cref="Add"/> and <see cref="TrySolve"/> never allocate.
/// </summary>
public sealed class NeckFit
{
    /// <summary>Degrees of yaw the samples must sweep before a fit is trusted.</summary>
    public const float MinYawSpan = 60f;

    /// <summary>Degrees of pitch the samples must sweep: without pitch the neck's drop is not observable.</summary>
    public const float MinPitchSpan = 40f;

    /// <summary>RMS residual (m) above which the torso moved under the head and no single pivot fits.</summary>
    public const float MaxResidual = 0.015f;

    /// <summary>Fewest samples <see cref="TrySolve"/> will solve from; below this it reports nothing.</summary>
    public const int MinSamples = 6;

    static readonly Vector3 Forward = new(0f, 0f, 1f);

    Vector3 _origin;
    double _hh; // Σ|h|²

    // ΣR, row-major.
    double _r00,
        _r01,
        _r02,
        _r10,
        _r11,
        _r12,
        _r20,
        _r21,
        _r22;

    // Σh and ΣRᵀh.
    double _hx,
        _hy,
        _hz,
        _ux,
        _uy,
        _uz;

    float _yaw,
        _lastHeading,
        _yawMin,
        _yawMax,
        _pitchMin,
        _pitchMax;

    public int Count { get; private set; }

    /// <summary>Degrees between the leftmost and rightmost heading, unwrapped sample to sample.</summary>
    public float YawSpan => Count == 0 ? 0f : _yawMax - _yawMin;

    /// <summary>Degrees between the highest and lowest look.</summary>
    public float PitchSpan => Count == 0 ? 0f : _pitchMax - _pitchMin;

    public void Reset()
    {
        _hh = _r00 = _r01 = _r02 = _r10 = _r11 = _r12 = _r20 = _r21 = _r22 = 0;
        _hx = _hy = _hz = _ux = _uy = _uz = 0;
        Count = 0;
    }

    public void Add(Vector3 head, Quaternion rot)
    {
        Vector3 f = UnityQuat.Rotate(rot, Forward);
        float heading = UnityQuat.HeadingRadians(rot) * UnityQuat.Rad2Deg;
        float pitch = MathF.Asin(Math.Clamp(f.Y, -1f, 1f)) * UnityQuat.Rad2Deg;
        if (Count == 0)
        {
            _origin = head;
            _yaw = _yawMin = _yawMax = 0f;
            _pitchMin = _pitchMax = pitch;
        }
        else
        {
            _yaw += BodySlotLayout.DeltaAngle(_lastHeading, heading);
            _yawMin = MathF.Min(_yawMin, _yaw);
            _yawMax = MathF.Max(_yawMax, _yaw);
            _pitchMin = MathF.Min(_pitchMin, pitch);
            _pitchMax = MathF.Max(_pitchMax, pitch);
        }
        _lastHeading = heading;
        Count++;

        // Columns of R are the rotated axes.
        Vector3 cx = UnityQuat.Rotate(rot, Vector3.UnitX);
        Vector3 cy = UnityQuat.Rotate(rot, Vector3.UnitY);
        Vector3 cz = UnityQuat.Rotate(rot, Vector3.UnitZ);
        Vector3 h = head - _origin;
        _r00 += cx.X;
        _r01 += cy.X;
        _r02 += cz.X;
        _r10 += cx.Y;
        _r11 += cy.Y;
        _r12 += cz.Y;
        _r20 += cx.Z;
        _r21 += cy.Z;
        _r22 += cz.Z;
        _hx += h.X;
        _hy += h.Y;
        _hz += h.Z;
        _ux += Vector3.Dot(cx, h);
        _uy += Vector3.Dot(cy, h);
        _uz += Vector3.Dot(cz, h);
        _hh += h.LengthSquared();
    }

    /// <summary>
    /// Solves the fit. Returns true only when the yaw and pitch spans reach their minimums and the RMS residual is
    /// under <see cref="MaxResidual"/>; the outputs are still filled when the system is solvable, for logging.
    /// </summary>
    public bool TrySolve(out Vector3 offset, out Vector3 pivot, out float residualRms)
    {
        offset = pivot = default;
        residualRms = float.PositiveInfinity;
        double n = Count;
        if (n < MinSamples)
            return false;

        // M = n·I - (ΣR)ᵀ(ΣR)/n (symmetric), c = (ΣR)ᵀ(Σh)/n - ΣRᵀh; then M·o = c.
        double a00 = n - (_r00 * _r00 + _r10 * _r10 + _r20 * _r20) / n;
        double a11 = n - (_r01 * _r01 + _r11 * _r11 + _r21 * _r21) / n;
        double a22 = n - (_r02 * _r02 + _r12 * _r12 + _r22 * _r22) / n;
        double a01 = -(_r00 * _r01 + _r10 * _r11 + _r20 * _r21) / n;
        double a02 = -(_r00 * _r02 + _r10 * _r12 + _r20 * _r22) / n;
        double a12 = -(_r01 * _r02 + _r11 * _r12 + _r21 * _r22) / n;
        double c0 = (_r00 * _hx + _r10 * _hy + _r20 * _hz) / n - _ux;
        double c1 = (_r01 * _hx + _r11 * _hy + _r21 * _hz) / n - _uy;
        double c2 = (_r02 * _hx + _r12 * _hy + _r22 * _hz) / n - _uz;

        double m00 = a11 * a22 - a12 * a12;
        double m01 = a02 * a12 - a01 * a22;
        double m02 = a01 * a12 - a02 * a11;
        double det = a00 * m00 + a01 * m01 + a02 * m02;
        // A pose set with no pitch (or no turn) leaves a direction of o unobservable: M is singular there.
        if (Math.Abs(det) < 1e-6 * n * n * n)
            return false;
        double m11 = a00 * a22 - a02 * a02;
        double m12 = a01 * a02 - a00 * a12;
        double m22 = a00 * a11 - a01 * a01;
        double ox = (m00 * c0 + m01 * c1 + m02 * c2) / det;
        double oy = (m01 * c0 + m11 * c1 + m12 * c2) / det;
        double oz = (m02 * c0 + m12 * c1 + m22 * c2) / det;

        // p = (Σh + ΣR·o)/n.
        double px = (_hx + _r00 * ox + _r01 * oy + _r02 * oz) / n;
        double py = (_hy + _r10 * ox + _r11 * oy + _r12 * oz) / n;
        double pz = (_hz + _r20 * ox + _r21 * oy + _r22 * oz) / n;

        // Σ|h + R·o - p|² expanded over the sums (RᵀR = I).
        double rox = _r00 * ox + _r01 * oy + _r02 * oz;
        double roy = _r10 * ox + _r11 * oy + _r12 * oz;
        double roz = _r20 * ox + _r21 * oy + _r22 * oz;
        double ss =
            _hh
            + n * (ox * ox + oy * oy + oz * oz)
            + n * (px * px + py * py + pz * pz)
            + 2 * (ox * _ux + oy * _uy + oz * _uz)
            - 2 * (px * _hx + py * _hy + pz * _hz)
            - 2 * (px * rox + py * roy + pz * roz);

        offset = new Vector3((float)ox, (float)oy, (float)oz);
        pivot = _origin + new Vector3((float)px, (float)py, (float)pz);
        residualRms = (float)Math.Sqrt(Math.Max(0, ss) / n);
        return YawSpan >= MinYawSpan && PitchSpan >= MinPitchSpan && residualRms < MaxResidual;
    }
}
