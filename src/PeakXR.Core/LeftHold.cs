using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>The item plane a left-primary hold mirrors the game's right hold across.</summary>
public enum LeftPlane
{
    /// <summary>The item's own x = 0: the plain mirror (<see cref="GripMath.MirrorX"/>).</summary>
    Origin,

    /// <summary>Across x through the drawn centre: an item drawn off its pivot sideways (a big shell).</summary>
    CentreX,

    /// <summary>Across z through the drawn centre, the item turned half round its up axis: an item lopsided
    /// sideways but even front to back (a flag on its pole, a skewered marshmallow).</summary>
    CentreZ,

    /// <summary>A plane leaning off the item's axes (<see cref="MirrorPlane"/>, <see cref="LeftHold.BestPlane"/>): an
    /// item whose own symmetry plane leans (the ritual dagger's blade). The fit keeps the plane itself.</summary>
    Tilted,
}

/// <summary>
/// The left-primary hold of an item the game only authored for the right hand. A rigid item cannot be mirrored, so
/// the left hand holds the mirror image of the right hold about one of the item's own planes: the plain x = 0 mirror
/// while that keeps the fist on the item, else the plane the item is most nearly symmetric about, and then a shift
/// that puts the fist back as near the item's surface as the right hold has it. On the game's 193 items with grips
/// the plain mirror left the hand 2-14 cm off the model on 11 of them (docs/research/item-grab-shapes.md).
/// </summary>
public static class LeftHold
{
    /// <summary>A left fist this much farther from the item than the right one is still on it, metres.</summary>
    public const float Tolerance = 0.01f;

    /// <summary>A left fist this much nearer the item than the right one (the fist reference sunk into it, where
    /// <c>Collider.ClosestPoint</c> reads 0) is a different hold, metres: the CactusBall, drawn 0.1 m off its pivot,
    /// put the plain mirror's hand inside the ball (vr.244, measured at the palm: 0.000 m left, 0.121 m right).</summary>
    public const float DeepTolerance = 0.06f;

    /// <summary>A left fist this much nearer the item than the right one still keeps the plain mirror, metres. The
    /// caller measures both at the drawn size the player sees. Nearer by more, the left hand holds the item otherwise
    /// than the right (vr.504, #254: the Torch's left fist 0.007 m off against 0.045, the Healing Amulet's in it
    /// against 0.024): the hold takes the plane the item is even about instead.</summary>
    public const float NearTolerance = 0.02f;

    /// <summary>A plane earlier in the order wins while its asymmetry is within this of the best (share of the
    /// item's longest side).</summary>
    public const float Margin = 0.02f;

    /// <summary>Probe points <see cref="Probes"/> writes.</summary>
    public const int ProbeCount = 26;

    /// <summary>Where a right-hold point of the item is in the left hold: reflected across the plane.</summary>
    public static Vector3 Reflect(Vector3 p, LeftPlane plane, Vector3 centre) =>
        plane switch
        {
            LeftPlane.CentreX => new Vector3(2f * centre.X - p.X, p.Y, p.Z),
            LeftPlane.CentreZ => new Vector3(p.X, p.Y, 2f * centre.Z - p.Z),
            _ => new Vector3(-p.X, p.Y, p.Z),
        };

    /// <summary>Where a right-hold point of the item is in the left hold: reflected across a general plane.</summary>
    public static Vector3 Reflect(Vector3 p, MirrorPlane plane) => plane.Reflect(p);

    /// <summary>
    /// <see cref="Correction(LeftPlane, Vector3, Vector3, out Vector3, out Quaternion)"/> for a general plane: item point
    /// q is drawn where the plain mirror draws <c>M·S(q - shift)</c>, S the reflection across
    /// <paramref name="plane"/>. M·S is a rotation (<see cref="MirrorPlane.Turn"/>) plus the translation M·S(0).
    /// </summary>
    public static void Correction(
        MirrorPlane plane,
        Vector3 shift,
        out Vector3 pos,
        out Quaternion rot
    )
    {
        rot = plane.Turn;
        var t = plane.Reflect(Vector3.Zero);
        pos = new Vector3(-t.X, t.Y, t.Z) - UnityQuat.Rotate(rot, shift);
    }

    /// <summary>
    /// The item-frame pose that follows the plain mirrored pose (<see cref="GripMath.MirrorX"/> of the right hold)
    /// so the left hand holds the item at <c>Reflect(grip) + shift</c>: item point q is drawn where the plain
    /// mirror draws <c>M·S(q - shift)</c>, S the reflection across the plane and M the item's x mirror.
    /// </summary>
    public static void Correction(
        LeftPlane plane,
        Vector3 centre,
        Vector3 shift,
        out Vector3 pos,
        out Quaternion rot
    )
    {
        // E(q) = M(S(q)): a translation for the x planes, a half turn about y for the z plane.
        Vector3 t;
        switch (plane)
        {
            case LeftPlane.CentreX:
                rot = Quaternion.Identity;
                t = new Vector3(-2f * centre.X, 0f, 0f);
                break;
            case LeftPlane.CentreZ:
                rot = new Quaternion(0f, 1f, 0f, 0f);
                t = new Vector3(0f, 0f, 2f * centre.Z);
                break;
            default:
                rot = Quaternion.Identity;
                t = Vector3.Zero;
                break;
        }
        pos = t - UnityQuat.Rotate(rot, shift);
    }

    /// <summary>The shift that brings a left fist off the item back to the right fist's gap
    /// <paramref name="rightGap"/>: toward <paramref name="closest"/>, the item's surface point nearest it.
    /// Zero while it is within <see cref="Tolerance"/> of that gap.</summary>
    public static Vector3 Shift(float rightGap, Vector3 leftFist, Vector3 closest)
    {
        var toward = closest - leftFist;
        float gap = toward.Length();
        if (gap <= rightGap + Tolerance || gap < 1e-6f)
            return Vector3.Zero;
        return toward * ((gap - rightGap) / gap);
    }

    /// <summary>
    /// The plane for an item: the plain mirror while its fist stays on the item (<paramref name="plainGap"/>
    /// within <see cref="Tolerance"/> above and <see cref="NearTolerance"/> below <paramref name="rightGap"/>, both at the drawn size) and it
    /// keeps the far end's side, else the plane it is most symmetric about
    /// (asymmetries from <see cref="Asymmetry"/>), in the order Origin, CentreX, CentreZ within
    /// <see cref="Margin"/>. <paramref name="keepForward"/> (a launcher's barrel, an item with a front: <see cref="HasFront"/>) rules out the z plane, and a plane
    /// that turns the item's far end round (<see cref="TurnsEnd"/>) is out unless the item is even across it
    /// (asymmetry within <see cref="Margin"/>). With none left, the plain mirror.
    /// </summary>
    public static LeftPlane Choose(
        float rightGap,
        float plainGap,
        float asymOrigin,
        float asymX,
        float asymZ,
        bool keepForward,
        bool originTurns = false,
        bool xTurns = false,
        bool zTurns = false
    ) =>
        Choose(
            rightGap,
            plainGap,
            asymOrigin,
            asymX,
            asymZ,
            keepForward,
            originTurns,
            xTurns,
            zTurns,
            float.NaN,
            float.NaN,
            float.NaN,
            float.NaN,
            out _
        );

    /// <summary>
    /// The plane as <see cref="Choose(float, float, float, float, float, bool, bool, bool, bool)"/> picks it, with
    /// each plane's left forearm depth (<paramref name="depthOrigin"/>, <paramref name="depthX"/>,
    /// <paramref name="depthZ"/>) held to the hold guard's limit <paramref name="depthLimit"/> (the caller passes
    /// HoldGuard.Limit of the right hold's depth, the limit the right hand's front turn keeps): a plane deeper than it
    /// puts the left forearm into the body and is out, the plain mirror's early return included. A NaN limit or
    /// depth (unmeasured) rules nothing out. When every plane the gap rules allow is out by depth, the least deep of
    /// them is kept (vr.504: a Berrynana kept the symmetry pick 0.035 m deep with another plane 0.001 over the limit),
    /// and when they allow none and their plain-mirror fallback is out, that fallback stands;
    /// <paramref name="planesOut"/> says so either way: with it false the returned plane is within the limit.
    /// </summary>
    public static LeftPlane Choose(
        float rightGap,
        float plainGap,
        float asymOrigin,
        float asymX,
        float asymZ,
        bool keepForward,
        bool originTurns,
        bool xTurns,
        bool zTurns,
        float depthLimit,
        float depthOrigin,
        float depthX,
        float depthZ,
        out bool planesOut
    )
    {
        bool origin = !originTurns || asymOrigin <= Margin;
        bool x = !xTurns || asymX <= Margin;
        bool z = !keepForward && (!zTurns || asymZ <= Margin);
        // NaN compares false, so an unmeasured depth or limit never rules a plane out.
        bool originIn = origin && !(depthOrigin > depthLimit);
        bool xIn = x && !(depthX > depthLimit);
        bool zIn = z && !(depthZ > depthLimit);
        planesOut = !(originIn || xIn || zIn) && (origin || x || z || depthOrigin > depthLimit);
        if (planesOut)
        {
            var plane = LeftPlane.Origin;
            float least = origin ? depthOrigin : float.PositiveInfinity;
            if (x && depthX < least)
                (plane, least) = (LeftPlane.CentreX, depthX);
            if (z && depthZ < least)
                plane = LeftPlane.CentreZ;
            return plane;
        }
        origin = originIn;
        x = xIn;
        z = zIn;
        if (origin && plainGap <= rightGap + Tolerance && plainGap >= rightGap - NearTolerance)
            return LeftPlane.Origin;
        // A plain mirror whose fist sits too near keeps no tie preference: the shift only brings a far fist back (#254).
        bool originTies = plainGap >= rightGap - NearTolerance;
        float best = float.PositiveInfinity;
        if (origin)
            best = asymOrigin;
        if (x)
            best = Math.Min(best, asymX);
        if (z)
            best = Math.Min(best, asymZ);
        if (origin && (originTies ? asymOrigin <= best + Margin : asymOrigin <= best))
            return LeftPlane.Origin;
        if (x && asymX <= best + Margin)
            return LeftPlane.CentreX;
        return z ? LeftPlane.CentreZ : LeftPlane.Origin;
    }

    /// <summary>Farthest <see cref="Clear"/> moves a left hold off the forearm, metres.</summary>
    public const float ClearMax = 0.08f;

    /// <summary>The step <see cref="Clear"/> moves in, metres.</summary>
    public const float ClearStep = 0.005f;

    /// <summary>How much farther off the item than the right fist the left fist may end up when <see cref="Clear"/>
    /// moves it, metres: the mirror judge's own gap limit (vr.504, <c>HoldSweep.MirrorGap</c>).</summary>
    public const float ClearGapSlack = 0.02f;

    /// <summary>
    /// A left hold whose mirror plane puts the item into the forearm (a knight on its mirrored plane, 0.062 m against the
    /// right hand's 0.017, #254): <paramref name="shift"/> moved along <paramref name="away"/> (unit, the item frame's
    /// way from the item to the forearm) by the least distance, in <see cref="ClearStep"/> steps up to
    /// <see cref="ClearMax"/>, that brings <paramref name="depthAt"/> within <paramref name="limit"/> while
    /// <paramref name="gapAt"/> stays within <see cref="ClearGapSlack"/> of <paramref name="rightGap"/>. The plane
    /// stays, so the item still looks mirrored. <paramref name="met"/> false and <paramref name="shift"/> back when
    /// none does.
    /// </summary>
    public static Vector3 Clear(
        Vector3 shift,
        Vector3 away,
        Func<Vector3, float> depthAt,
        Func<Vector3, float> gapAt,
        float rightGap,
        float limit,
        out bool met
    )
    {
        for (float d = ClearStep; d <= ClearMax + 1e-5f; d += ClearStep)
        {
            var v = shift + away * d;
            if (gapAt(v) > rightGap + ClearGapSlack)
                continue;
            if (!(depthAt(v) > limit))
            {
                met = true;
                return v;
            }
        }
        met = false;
        return shift;
    }

    /// <summary>Degrees between the normals the first pass of <see cref="BestPlane"/> tries.</summary>
    public const float PlaneStep = 22.5f;

    /// <summary>
    /// The plane (any normal, any offset across the item's box <paramref name="min"/>-<paramref name="max"/>) the item
    /// is most nearly even about, by <paramref name="asymmetry"/> (<see cref="Asymmetry"/> of the probes reflected across
    /// it), among the planes <paramref name="allowed"/> takes: a grid of normals over the half sphere, then halving
    /// steps round the best. For an item whose own symmetry plane leans off its axes (the ritual dagger's blade, #254).
    /// About 650 evaluations; run once per fit, not per frame.
    /// </summary>
    public static MirrorPlane BestPlane(
        Vector3 min,
        Vector3 max,
        Func<MirrorPlane, float> asymmetry,
        Func<MirrorPlane, bool> allowed,
        out float asym
    )
    {
        var best = new MirrorPlane(Vector3.UnitX, 0.5f * (min.X + max.X));
        float bestAsym = float.PositiveInfinity;
        float bestYaw = 0f,
            bestPitch = 0f,
            bestT = 0.5f;
        const int offsets = 6;
        for (float yaw = -90f; yaw < 90f; yaw += PlaneStep)
        for (float pitch = -90f; pitch <= 90f; pitch += PlaneStep)
        for (int k = 0; k <= offsets; k++)
            Try(yaw, pitch, (float)k / offsets);
        float step = PlaneStep * 0.5f,
            tStep = 0.5f / offsets;
        for (int pass = 0; pass < 5; pass++, step *= 0.5f, tStep *= 0.5f)
        {
            float y0 = bestYaw,
                p0 = bestPitch,
                t0 = bestT;
            for (int dy = -1; dy <= 1; dy++)
            for (int dp = -1; dp <= 1; dp++)
            for (int dt = -1; dt <= 1; dt++)
                Try(y0 + dy * step, p0 + dp * step, Math.Clamp(t0 + dt * tStep, 0f, 1f));
        }
        asym = bestAsym;
        return best;

        void Try(float yaw, float pitch, float t)
        {
            var n = UnityQuat.Rotate(UnityQuat.Euler(0f, yaw, pitch), Vector3.UnitX);
            Span(n, out float lo, out float hi);
            var plane = new MirrorPlane(n, lo + (hi - lo) * t);
            if (!allowed(plane))
                return;
            float a = asymmetry(plane);
            if (a < bestAsym)
                (bestAsym, best, bestYaw, bestPitch, bestT) = (a, plane, yaw, pitch, t);
        }

        void Span(Vector3 n, out float lo, out float hi)
        {
            lo = float.PositiveInfinity;
            hi = float.NegativeInfinity;
            for (int i = 0; i < 8; i++)
            {
                var c = new Vector3(
                    (i & 1) == 0 ? min.X : max.X,
                    (i & 2) == 0 ? min.Y : max.Y,
                    (i & 4) == 0 ? min.Z : max.Z
                );
                float d = Vector3.Dot(n, c);
                lo = Math.Min(lo, d);
                hi = Math.Max(hi, d);
            }
        }
    }

    /// <summary>Whether mirroring across <paramref name="plane"/> puts the item's far end on the grip's other side
    /// (<see cref="TurnsEnd(LeftPlane, Vector3, Vector3, Vector3)"/> for a general plane).</summary>
    public static bool TurnsEnd(MirrorPlane plane, Vector3 grip, Vector3 end) =>
        Vector3.Dot(plane.Reflect(end) - grip, end - grip) <= 0f;

    /// <summary>The longest side must be this many times the next for the item to have a far end worth keeping.</summary>
    public const float LongAxisRatio = 1.15f;

    /// <summary>Asymmetry across z (<see cref="Asymmetry"/>) above which the item has a front: its back is not its
    /// front, so a half turn (<see cref="LeftPlane.CentreZ"/>) would show the player the wrong side.</summary>
    public const float FrontAsymmetry = 0.06f;

    /// <summary>The item has a far end: its longest side clearly leads the next (<see cref="LongAxisRatio"/>). A
    /// ball or a plush as wide as it is tall has none, so turning it round changes nothing the player sees.</summary>
    public static bool HasLongAxis(Vector3 size)
    {
        float a = Math.Abs(size.X),
            b = Math.Abs(size.Y),
            c = Math.Abs(size.Z);
        float longest = Math.Max(a, Math.Max(b, c));
        float second =
            longest == a ? Math.Max(b, c)
            : longest == b ? Math.Max(a, c)
            : Math.Max(a, b);
        return longest >= LongAxisRatio * second;
    }

    /// <summary>The item's front and back differ (<paramref name="asymZ"/> over <see cref="FrontAsymmetry"/>): keep
    /// the side the right hold shows the player facing them, so no half turn.</summary>
    public static bool HasFront(float asymZ) => asymZ > FrontAsymmetry;

    /// <summary>Whether mirroring across <paramref name="plane"/> puts the item's far end (from the grip, along
    /// its longest side) on the grip's other side: the item would lie the other way round in the left hand, a
    /// flag's pole pointing back past the fist.</summary>
    public static bool TurnsEnd(LeftPlane plane, Vector3 centre, Vector3 grip, Vector3 end) =>
        Vector3.Dot(Reflect(end, plane, centre) - grip, end - grip) <= 0f;

    /// <summary>How unlike its reflection an item is: the mean difference of the surface distances at the probes
    /// and at their reflections, over the item's longest side.</summary>
    public static float Asymmetry(float[] distances, float[] reflected, float size)
    {
        float sum = 0f;
        int n = Math.Min(distances.Length, reflected.Length);
        for (int i = 0; i < n; i++)
            sum += Math.Abs(distances[i] - reflected[i]);
        return n > 0 && size > 1e-6f ? sum / n / size : 0f;
    }

    /// <summary>The 26 points of a 3x3x3 grid over the drawn box grown by a fifth, its centre left out.</summary>
    public static void Probes(Vector3 min, Vector3 max, Vector3[] into)
    {
        var centre = (min + max) * 0.5f;
        var half = (max - min) * 0.6f;
        int n = 0;
        for (int a = -1; a <= 1; a++)
        for (int b = -1; b <= 1; b++)
        for (int c = -1; c <= 1; c++)
        {
            if (a == 0 && b == 0 && c == 0)
                continue;
            into[n++] = centre + half * new Vector3(a, b, c);
        }
    }
}
