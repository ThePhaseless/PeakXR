using System;
using System.Collections.Generic;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>A capsule of the drawn arm, world metres: <see cref="Rim"/> marks the holding arm, whose fingers wrap the
/// page's rim and so may cover the strip along the holding edge (<see cref="PageCover.RimStrip"/>).</summary>
public readonly record struct PageCapsule(Vector3 A, Vector3 B, float Radius, bool Rim);

/// <summary>A held item's drawn mesh as a box: its local bounds (<see cref="Centre"/>, <see cref="Extents"/>) in the
/// frame <see cref="WorldToLocal"/> maps world points into (row-vector, as <see cref="Vector3.Transform(Vector3, Matrix4x4)"/>
/// takes it), and that frame's units per world metre along each axis.</summary>
public readonly record struct PageBox(
    Matrix4x4 WorldToLocal,
    Vector3 Centre,
    Vector3 Extents,
    Vector3 PerMetre
);

/// <summary>A page sample a drawn mesh hides (<see cref="PageCover.MeshHides"/>): where on the page, 0 to 1 from its
/// bottom-left corner along its width (<see cref="U"/>) and height (<see cref="V"/>), and the hiding triangle nearest the
/// eye, by index (its corners at three times it), so a log can name the mesh part that hides it.</summary>
public readonly record struct MeshHit(float U, float V, int Triangle);

/// <summary>A page's cover as <see cref="PageCover.Measure"/> found it: of <see cref="Samples"/> page points,
/// <see cref="Clear"/> covered by nothing; <see cref="Rim"/> covered only by the holding arm inside the rim strip
/// (allowed: the fingers wrap the rim); <see cref="Covered"/> covered anywhere else, or by anything else (fails).
/// <see cref="Least"/> is the least clearance of any sample's line, metres (negative: something reaches into it), and
/// <see cref="Reach"/> how far in from the holding edge the farthest covered sample lies, metres (0 with none).</summary>
public readonly record struct PageCoverResult(
    int Samples,
    int Clear,
    int Rim,
    int Covered,
    float Least,
    float Reach
);

/// <summary>
/// How much of a held page the eye sees past the drawn arms and the held item (#221, self-test <c>PageView</c>): the
/// page sampled edge to edge, each sample's line from the eye tested against capsules about the drawn arm and boxes
/// about the held item's meshes. Pure math, so the self-test that measures master's page and the Core tests share
/// it. The rule (#221 (f)): the hand holds the page's rim from outside, so nothing may cover the page except the
/// holding arm inside a strip <see cref="RimStrip"/> wide along the holding edge, where its fingers wrap the rim.
/// </summary>
public static class PageCover
{
    /// <summary>The drawn upper arm's radius, metres (the scout's arm meshes are 0.08-0.10 thick).</summary>
    public const float UpperArmRadius = 0.05f;

    /// <summary>The drawn forearm's radius, metres.</summary>
    public const float ForearmRadius = 0.045f;

    /// <summary>The palm's radius, wrist to fist, metres at hand scale 1 (the scout's palm, Core HandScale.References:
    /// 0.178 across the fingers, 0.106 thick).</summary>
    public const float PalmRadius = 0.055f;

    /// <summary>The closed fist's radius about the handle, metres at hand scale 1.</summary>
    public const float FistRadius = 0.065f;

    /// <summary>Half the fist's length along the handle, metres at hand scale 1.</summary>
    public const float FistHalfLength = 0.035f;

    /// <summary>How far toward the back of the hand the fist's axis lies off the handle, metres at hand scale 1.</summary>
    public const float FistBack = 0.025f;

    /// <summary>How far short of the page a sample's line from the eye stops, metres: a capsule touching that line
    /// anywhere before it covers the sample, also one whose axis lies in or behind the page.</summary>
    public const float RayStop = 0.005f;

    /// <summary>How far into a sample's line a capsule or box must reach before the sample counts as covered, metres:
    /// the capsules sit within about 0.03 m of the drawn mesh, so a graze is not judged.</summary>
    public const float Slack = 0.02f;

    /// <summary>The strip along the holding edge, metres in from it at drawn size, that the holding arm may cover: the
    /// fingers wrap the rim, so they cover the rim by definition. Cover deeper than this, on any other edge, or by
    /// anything but the holding arm, fails.</summary>
    public const float RimStrip = 0.025f;

    /// <summary>The most a sample lies from its neighbour along a page side, metres: well under
    /// <see cref="RimStrip"/>, so cover past the strip cannot hide between samples.</summary>
    public const float Spacing = 0.01f;

    /// <summary>The most samples along one page side.</summary>
    public const int MaxSide = 101;

    /// <summary>How many samples run along a page side <paramref name="length"/> metres long, both ends included, no
    /// more than <see cref="Spacing"/> apart (at least 2, at most <see cref="MaxSide"/>).</summary>
    public static int SideSamples(float length) =>
        Math.Clamp((int)MathF.Ceiling(MathF.Max(length, 0f) / Spacing) + 1, 2, MaxSide);

    /// <summary>The palm (wrist to fist) and fist (along the handle) of a hand whose drawn wrist bone is
    /// <paramref name="wrist"/> and whose controller grip is turned <paramref name="grip"/>, drawn at
    /// <paramref name="handScale"/>, with its wrist <paramref name="wristBack"/> back along the forearm from the grip
    /// (HandRig.BoneFromController), written into <paramref name="into"/> at <paramref name="at"/>; the new count. The
    /// fist hangs off the drawn wrist as the drawn hand hangs off the controller, so a hand drawn short of its
    /// controller carries its fist with it.</summary>
    public static int AddHand(
        Vector3 wrist,
        Quaternion grip,
        bool left,
        float handScale,
        float wristBack,
        bool rim,
        PageCapsule[] into,
        int at
    )
    {
        var fist =
            wrist
            - Vector3.Transform(GripFrame.Forearm, grip) * wristBack
            + Vector3.Transform(GripFrame.BackOfHand(left), grip) * (FistBack * handScale);
        var along = Vector3.Transform(GripFrame.ThumbSide, grip) * (FistHalfLength * handScale);
        into[at++] = new PageCapsule(wrist, fist, PalmRadius * handScale, rim);
        into[at++] = new PageCapsule(fist - along, fist + along, FistRadius * handScale, rim);
        return at;
    }

    /// <summary>
    /// The page with world corners <paramref name="bottomLeft"/>, <paramref name="topLeft"/>, <paramref name="topRight"/>
    /// and <paramref name="bottomRight"/> as the reader sees it, held at its left edge when <paramref name="leftHolds"/>
    /// (else its right), seen from <paramref name="eye"/>: sampled on a grid that includes its edges, no more than
    /// <see cref="Spacing"/> apart, each sample covered once a capsule or box reaches <see cref="Slack"/> into its line.
    /// Cover by a <see cref="PageCapsule.Rim"/> capsule no more than <see cref="RimStrip"/> in from the holding edge is
    /// allowed; any other cover counts in <see cref="PageCoverResult.Covered"/>.
    /// </summary>
    public static PageCoverResult Measure(
        Vector3 eye,
        Vector3 bottomLeft,
        Vector3 topLeft,
        Vector3 topRight,
        Vector3 bottomRight,
        bool leftHolds,
        PageCapsule[] capsules,
        int capsuleCount,
        PageBox[] boxes,
        int boxCount
    )
    {
        float width = Vector3.Distance(bottomLeft, bottomRight);
        int columns = SideSamples(width);
        int rows = SideSamples(Vector3.Distance(bottomLeft, topLeft));
        int clear = 0,
            rim = 0,
            covered = 0;
        float least = float.PositiveInfinity,
            reach = 0f;
        for (int i = 0; i < columns; i++)
        {
            float u = (float)i / (columns - 1);
            var bottom = Vector3.Lerp(bottomLeft, bottomRight, u);
            var top = Vector3.Lerp(topLeft, topRight, u);
            float fromEdge = (leftHolds ? u : 1f - u) * width;
            for (int j = 0; j < rows; j++)
            {
                var p = Vector3.Lerp(bottom, top, (float)j / (rows - 1));
                // The deepest reach of anything that may not cover this sample, and of the holding arm.
                float other = float.PositiveInfinity,
                    holding = float.PositiveInfinity;
                for (int k = 0; k < capsuleCount; k++)
                {
                    float m = CapsuleMiss(eye, p, capsules[k]);
                    if (capsules[k].Rim)
                        holding = MathF.Min(holding, m);
                    else
                        other = MathF.Min(other, m);
                }
                for (int k = 0; k < boxCount; k++)
                    other = MathF.Min(other, BoxMiss(eye, p, boxes[k]));
                least = MathF.Min(least, MathF.Min(other, holding));
                bool byOther = other < -Slack;
                bool byHolding = holding < -Slack;
                if (!byOther && !byHolding)
                {
                    clear++;
                    continue;
                }
                reach = MathF.Max(reach, fromEdge);
                if (!byOther && fromEdge <= RimStrip)
                    rim++;
                else
                    covered++;
            }
        }
        return new PageCoverResult(columns * rows, clear, rim, covered, least, reach);
    }

    /// <summary>How many of the page's <paramref name="samples"/> (the grid <see cref="Measure"/> samples) a drawn mesh
    /// hides from <paramref name="eye"/>: <paramref name="triangles"/> holds its world corners, three a triangle. The
    /// capsules stand for a hand about half as thick as the scout's is drawn (its wrist is 0.2 across, #360); this reads
    /// what the picture shows, with no slack and no rim. With <paramref name="hits"/>, each hidden sample is added to it.</summary>
    public static int MeshHides(
        Vector3 eye,
        Vector3 bottomLeft,
        Vector3 topLeft,
        Vector3 topRight,
        Vector3 bottomRight,
        ReadOnlySpan<Vector3> triangles,
        out int samples,
        ICollection<MeshHit> hits = null
    )
    {
        int columns = SideSamples(Vector3.Distance(bottomLeft, bottomRight));
        int rows = SideSamples(Vector3.Distance(bottomLeft, topLeft));
        samples = columns * rows;
        int hidden = 0;
        for (int i = 0; i < columns; i++)
        {
            float u = (float)i / (columns - 1);
            var bottom = Vector3.Lerp(bottomLeft, bottomRight, u);
            var top = Vector3.Lerp(topLeft, topRight, u);
            for (int j = 0; j < rows; j++)
            {
                float v = (float)j / (rows - 1);
                if (!SightEnd(eye, Vector3.Lerp(bottom, top, v), out var end))
                    continue;
                int nearest = -1;
                float nearestAt = float.PositiveInfinity;
                for (int t = 0; t + 2 < triangles.Length; t += 3)
                {
                    if (
                        !SegmentHits(
                            eye,
                            end,
                            triangles[t],
                            triangles[t + 1],
                            triangles[t + 2],
                            out float at
                        )
                        || at >= nearestAt
                    )
                        continue;
                    nearest = t / 3;
                    nearestAt = at;
                    // Only a caller that names the part needs the nearest; the count needs any.
                    if (hits == null)
                        break;
                }
                if (nearest < 0)
                    continue;
                hidden++;
                hits?.Add(new MeshHit(u, v, nearest));
            }
        }
        return hidden;
    }

    /// <summary>Whether segment <paramref name="from"/>-<paramref name="to"/> crosses the triangle, either face
    /// (Moller-Trumbore); <paramref name="at"/> is where along it, 0 to 1.</summary>
    static bool SegmentHits(Vector3 from, Vector3 to, Vector3 a, Vector3 b, Vector3 c, out float at)
    {
        at = float.PositiveInfinity;
        var d = to - from;
        var ab = b - a;
        var ac = c - a;
        var h = Vector3.Cross(d, ac);
        float det = Vector3.Dot(ab, h);
        if (MathF.Abs(det) < 1e-12f)
            return false;
        var s = from - a;
        float u = Vector3.Dot(s, h) / det;
        if (u is < 0f or > 1f)
            return false;
        var q = Vector3.Cross(s, ab);
        float v = Vector3.Dot(d, q) / det;
        if (v < 0f || u + v > 1f)
            return false;
        at = Vector3.Dot(ac, q) / det;
        return at is >= 0f and <= 1f;
    }

    /// <summary>The distance from <paramref name="eye"/> to the nearest of the page's samples, on the grid
    /// <see cref="Measure"/> samples (corners as there), metres: how near the eye the page itself comes, where a bounds
    /// box of an oblique page held near the face can contain the eye (vr.598, #221 round 8).</summary>
    public static float NearestSample(
        Vector3 eye,
        Vector3 bottomLeft,
        Vector3 topLeft,
        Vector3 topRight,
        Vector3 bottomRight
    )
    {
        int columns = SideSamples(Vector3.Distance(bottomLeft, bottomRight));
        int rows = SideSamples(Vector3.Distance(bottomLeft, topLeft));
        float least = float.PositiveInfinity;
        for (int i = 0; i < columns; i++)
        {
            float u = (float)i / (columns - 1);
            var bottom = Vector3.Lerp(bottomLeft, bottomRight, u);
            var top = Vector3.Lerp(topLeft, topRight, u);
            for (int j = 0; j < rows; j++)
                least = MathF.Min(
                    least,
                    Vector3.Distance(eye, Vector3.Lerp(bottom, top, (float)j / (rows - 1)))
                );
        }
        return least;
    }

    /// <summary>How far the capsule <paramref name="c"/> stays off the line from <paramref name="eye"/> to the page
    /// point <paramref name="p"/>, stopped <see cref="RayStop"/> short of the page, metres; negative when it reaches
    /// into that line.</summary>
    public static float CapsuleMiss(Vector3 eye, Vector3 p, PageCapsule c)
    {
        if (!SightEnd(eye, p, out var end))
            return float.PositiveInfinity;
        return SegmentDistance(eye, end, c.A, c.B) - c.Radius;
    }

    /// <summary>How far the box <paramref name="box"/> stays off the line from <paramref name="eye"/> to the page point
    /// <paramref name="p"/>, stopped <see cref="RayStop"/> short of the page, metres: the least growth of the box,
    /// every side moved out alike in world metres, at which the line touches it (negative: the box must shrink, so it
    /// reaches that far into the line; a side shrunk to nothing stays a face, so a thin cover reads by its outline).
    /// Found by halving between -0.1 and 0.2 m; past 0.2 m it reads infinite.</summary>
    public static float BoxMiss(Vector3 eye, Vector3 p, PageBox box)
    {
        if (!SightEnd(eye, p, out var end))
            return float.PositiveInfinity;
        var a = Vector3.Transform(eye, box.WorldToLocal);
        var b = Vector3.Transform(end, box.WorldToLocal);
        float lo = -0.1f,
            hi = 0.2f;
        if (!SegmentHitsBox(a, b, box.Centre, box.Extents + box.PerMetre * hi))
            return float.PositiveInfinity;
        if (SegmentHitsBox(a, b, box.Centre, box.Extents + box.PerMetre * lo))
            return lo;
        for (int i = 0; i < 14; i++)
        {
            float mid = (lo + hi) * 0.5f;
            if (SegmentHitsBox(a, b, box.Centre, box.Extents + box.PerMetre * mid))
                hi = mid;
            else
                lo = mid;
        }
        return hi;
    }

    /// <summary>The line from <paramref name="eye"/> to <paramref name="p"/> stopped <see cref="RayStop"/> short of it;
    /// false when <paramref name="p"/> is no farther than that.</summary>
    static bool SightEnd(Vector3 eye, Vector3 p, out Vector3 end)
    {
        var to = p - eye;
        float length = to.Length();
        end = eye;
        if (length <= RayStop)
            return false;
        end = eye + to * ((length - RayStop) / length);
        return true;
    }

    /// <summary>Whether segment <paramref name="a"/>-<paramref name="b"/> meets the box about
    /// <paramref name="centre"/> with half sizes <paramref name="half"/> (slabs). A side shrunk past nothing stays a
    /// flat face: a thin cover still hides what lies behind its outline.</summary>
    static bool SegmentHitsBox(Vector3 a, Vector3 b, Vector3 centre, Vector3 half)
    {
        half = Vector3.Max(half, Vector3.Zero);
        float t0 = 0f,
            t1 = 1f;
        var d = b - a;
        var from = a - centre;
        for (int axis = 0; axis < 3; axis++)
        {
            float f = Axis(from, axis),
                along = Axis(d, axis),
                size = Axis(half, axis);
            if (MathF.Abs(along) < 1e-9f)
            {
                if (MathF.Abs(f) > size)
                    return false;
                continue;
            }
            float near = (-size - f) / along;
            float far = (size - f) / along;
            if (near > far)
                (near, far) = (far, near);
            t0 = MathF.Max(t0, near);
            t1 = MathF.Min(t1, far);
            if (t0 > t1)
                return false;
        }
        return true;
    }

    static float Axis(Vector3 v, int axis) =>
        axis switch
        {
            0 => v.X,
            1 => v.Y,
            _ => v.Z,
        };

    /// <summary>The least distance between segments <paramref name="p0"/>-<paramref name="p1"/> and
    /// <paramref name="q0"/>-<paramref name="q1"/>.</summary>
    static float SegmentDistance(Vector3 p0, Vector3 p1, Vector3 q0, Vector3 q1)
    {
        var d1 = p1 - p0;
        var d2 = q1 - q0;
        var r = p0 - q0;
        float a = Vector3.Dot(d1, d1);
        float e = Vector3.Dot(d2, d2);
        float f = Vector3.Dot(d2, r);
        float s,
            t;
        if (e <= 1e-10f)
        {
            t = 0f;
            s = a > 1e-10f ? Math.Clamp(-Vector3.Dot(d1, r) / a, 0f, 1f) : 0f;
        }
        else
        {
            float c = Vector3.Dot(d1, r);
            float b = Vector3.Dot(d1, d2);
            float denom = a * e - b * b;
            s = denom > 1e-10f ? Math.Clamp((b * f - c * e) / denom, 0f, 1f) : 0f;
            t = (b * s + f) / e;
            if (t < 0f)
            {
                t = 0f;
                s = a > 1e-10f ? Math.Clamp(-c / a, 0f, 1f) : 0f;
            }
            else if (t > 1f)
            {
                t = 1f;
                s = a > 1e-10f ? Math.Clamp((b - c) / a, 0f, 1f) : 0f;
            }
        }
        return Vector3.Distance(p0 + d1 * s, q0 + d2 * t);
    }
}
