using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>A segment with a radius: a drawn arm bone or a held item's long axis.</summary>
public readonly struct Capsule
{
    public readonly Vector3 A;
    public readonly Vector3 B;
    public readonly float Radius;

    public Capsule(Vector3 a, Vector3 b, float radius)
    {
        A = a;
        B = b;
        Radius = radius;
    }
}

/// <summary>How much of a belt cell may draw when a drawn hand, arm or held item lies between the eye and it (#313):
/// the cells skip the depth test so the torso never hides them, so without this they draw over the hand in front.
/// Per cell, not per pixel: one material alpha serves both eyes, so each occluder is widened by the parallax half an
/// IPD gives at its depth, covering what either eye sees.</summary>
public static class SlotCover
{
    /// <summary>Half a typical 63-64 mm IPD (m).</summary>
    public const float HalfEyeSpan = 0.032f;

    /// <summary>Occluders nearer the eye than this (m) are the face or behind it, not in front of a cell.</summary>
    private const float NearEye = 0.01f;

    /// <param name="cellRadius">The cell's drawn radius (m).</param>
    /// <param name="depthMargin">Occluders this close to the cell's depth (m) are reaching into it, not covering it.</param>
    /// <returns>1 = drawn, 0 = covered; the least over the first <paramref name="count"/> occluders.</returns>
    public static float Visible(
        Vector3 eye,
        Vector3 cell,
        float cellRadius,
        float depthMargin,
        Capsule[] occluders,
        int count
    ) => Visible(eye, cell, cellRadius, depthMargin, occluders, count, out _);

    /// <summary>As above; <paramref name="by"/> is the index of the occluder that hides most, the first one that covers
    /// the cell whole, or -1 while the cell is drawn whole.</summary>
    public static float Visible(
        Vector3 eye,
        Vector3 cell,
        float cellRadius,
        float depthMargin,
        Capsule[] occluders,
        int count,
        out int by
    )
    {
        by = -1;
        var toCell = cell - eye;
        float dc = toCell.Length();
        if (dc < 1e-4f)
            return 1f;
        var u = toCell / dc;
        float least = 1f;
        for (int i = 0; i < count && least > 0f; i++)
        {
            float visible = One(eye, u, dc, cellRadius, depthMargin, occluders[i]);
            if (visible >= least)
                continue;
            least = visible;
            by = i;
        }
        return least;
    }

    // The capsule's point nearest the eye-to-cell line in 3D (not in projection: close enough at arm scale), projected
    // onto the cell's plane with its radius and the eye parallax; the fade completes at half a cell radius of overlap.
    private static float One(
        Vector3 eye,
        Vector3 u,
        float dc,
        float cellRadius,
        float depthMargin,
        in Capsule c
    )
    {
        var w0 = c.A - eye;
        var v = c.B - c.A;
        float a = Vector3.Dot(v, v);
        float b = Vector3.Dot(v, u);
        float den = a - b * b;
        float s =
            den > 1e-8f
                ? Math.Clamp((b * Vector3.Dot(u, w0) - Vector3.Dot(v, w0)) / den, 0f, 1f)
                : 0f;
        var p = w0 + s * v;
        float t = Vector3.Dot(p, u);
        if (t <= NearEye || t >= dc - depthMargin)
            return 1f;
        float k = dc / t;
        float h = (p - t * u).Length() * k;
        float r = c.Radius * k + HalfEyeSpan * (k - 1f);
        return Math.Clamp(1f - (cellRadius + r - h) / (0.5f * cellRadius), 0f, 1f);
    }
}
