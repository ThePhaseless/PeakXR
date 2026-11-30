using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Reading pose of a hand-held book (passport, guidebook) in Unity's convention: the book rides above
/// the holding hand, shifted toward the free side as if gripped by its edge, and faces the eyes upright.
/// Following the hand instead of the head keeps the page still when the head turns and lets the player
/// bring it closer to read.
/// </summary>
public static class BookPose
{
    static readonly Vector3 Up = new(0f, 1f, 0f);

    /// <summary>The game's chunky hand (thumb up) reaches about this far above the grip pose, metres: a book's lower
    /// edge stays above it, so the holding hand never covers the page (tester report, guidebook).</summary>
    public const float HandClearance = 0.1f;

    /// <summary>Nearest a book comes to the eyes, horizontally, metres: a hand pulled in under the chin still leaves
    /// the page at reading distance.</summary>
    public const float MinReach = 0.3f;

    /// <summary>Furthest below the line of the eyes a book's centre sits, degrees: a hand resting low lifts the page
    /// into a comfortable downward gaze instead of out of view.</summary>
    public const float MaxBelowDegrees = 35f;

    /// <param name="hand">Grip position of the holding hand.</param>
    /// <param name="head">Eye position.</param>
    /// <param name="headForward">Head forward, used when the hand is straight below or at the eyes.</param>
    /// <param name="leftHand">Whether the left hand holds the book (the book then extends to the right).</param>
    /// <param name="lift">Metres above the hand.</param>
    /// <param name="side">Metres toward the free hand, as seen by the reader.</param>
    /// <param name="position">Book centre.</param>
    /// <param name="rotation">Book rotation; +Z points away from the eyes, so a world canvas reads right.</param>
    /// <param name="halfHeight">Half the open book's height, metres. Above 0 the book also stays readable: its
    /// lower edge clears the hand by <see cref="HandClearance"/>, and it keeps <see cref="MinReach"/> and
    /// <see cref="MaxBelowDegrees"/>. Each of these only moves the book up or away from the eyes, never onto the hand.</param>
    public static void Compute(
        Vector3 hand,
        Vector3 head,
        Vector3 headForward,
        bool leftHand,
        float lift,
        float side,
        out Vector3 position,
        out Quaternion rotation,
        float halfHeight = 0f
    )
    {
        if (halfHeight > 0f)
            lift = MathF.Max(lift, halfHeight + HandClearance);
        var flat = new Vector3(hand.X - head.X, 0f, hand.Z - head.Z);
        if (flat.LengthSquared() < 1e-4f)
            flat = new Vector3(headForward.X, 0f, headForward.Z);
        var right =
            flat.LengthSquared() > 1e-8f
                ? Vector3.Normalize(Vector3.Cross(Up, flat))
                : new Vector3(1f, 0f, 0f);

        position = hand + Up * lift + right * (leftHand ? side : -side);
        if (halfHeight > 0f)
            position = Readable(position, head, flat);

        var toBook = position - head;
        rotation =
            toBook.LengthSquared() > 1e-6f
                ? UnityQuat.LookRotation(toBook, Up)
                : UnityQuat.LookRotation(headForward, Up);
    }

    /// <summary>How far past the open page's outer edge the hand bone sits, metres: the fist, 0.07 m ahead of the
    /// bone, stays about 0.06 m clear of the page, so no part of the hand covers it from the eye (#221). The closed
    /// book's grip seats the fist on the cover (<see cref="BookGrip.EdgeInset"/>); open, the hand holds the rim from
    /// outside.</summary>
    public const float OpenEdgeGap = 0.13f;

    /// <summary>How far below the page's centre the hand holds its outer edge, as a share of the half height: the
    /// lower part of the edge, so the page stands above the hand and the forearm runs off below it.</summary>
    public const float OpenEdgeDrop = 0.5f;

    /// <summary>The nearest the open page held by its edge comes to the eyes, metres: a hand pulled in shrinks the book
    /// rather than bring it nearer (<see cref="OpenScale"/>).</summary>
    public const float OpenNearest = 0.25f;

    /// <summary>The smallest an open book held by its edge is drawn, a share of its size: a hand at the eyes.</summary>
    public const float MinOpenScale = 0.2f;

    /// <summary>
    /// How large an open page held by its outer edge is drawn (a share of its size, up to <paramref name="maxScale"/>)
    /// with the hand <paramref name="reach"/> metres from the eyes: the largest that keeps its centre
    /// <see cref="OpenNearest"/> away with the page facing the eyes and the hand <see cref="OpenEdgeGap"/> past its
    /// edge, <see cref="OpenEdgeDrop"/> below the centre. A spread 0.81 m wide cannot face the eyes from a hand 0.45 m
    /// away with that hand at its edge, so a hand held in draws a smaller page nearer, about as large to the eye.
    /// </summary>
    public static float OpenScale(float reach, Vector2 halfSize, float maxScale = 1f)
    {
        // (W s + gap)^2 + (drop H s)^2 + nearest^2 = reach^2, for s.
        float w = halfSize.X;
        float h = OpenEdgeDrop * halfSize.Y;
        float a = w * w + h * h;
        float b = 2f * w * OpenEdgeGap;
        float c = OpenEdgeGap * OpenEdgeGap + OpenNearest * OpenNearest - reach * reach;
        float s = a > 1e-8f ? (-b + MathF.Sqrt(MathF.Max(b * b - 4f * a * c, 0f))) / (2f * a) : 1f;
        return Math.Clamp(s, MinOpenScale, MathF.Max(maxScale, MinOpenScale));
    }

    /// <summary>
    /// The open book or canvas held on <paramref name="hold"/> (plan assumption 11). By the edge the page faces the
    /// eyes, drawn <paramref name="scale"/> times its size (<see cref="OpenScale"/>), its outer edge
    /// <see cref="OpenEdgeGap"/> inside the hand bone, the hand <see cref="OpenEdgeDrop"/> of the half height below
    /// the centre: the centre lies toward the free hand and a little above the hand. Solved exactly, the hand on the
    /// edge and the page square to the line of sight, whenever the hand is farther from the eyes than the smallest
    /// page needs (about 0.33 m); nearer, the smallest page stays <see cref="OpenNearest"/> out facing the eyes and the
    /// hand comes off its edge. On the tray it is <see cref="Compute"/> with side 0, lifted at least half the height plus
    /// <see cref="HandClearance"/>, at full size.
    /// </summary>
    /// <param name="hand">The holding hand's bone.</param>
    /// <param name="head">Eye position.</param>
    /// <param name="headForward">Head forward, used when the hand is straight below or at the eyes.</param>
    /// <param name="leftHand">Whether the left hand holds the book (the book then extends to the right).</param>
    /// <param name="hold">Where the hand holds it.</param>
    /// <param name="halfSize">The open half width and half height at full size, metres.</param>
    /// <param name="lift">The tray's metres above the hand (the <c>BookLift</c> setting).</param>
    /// <param name="position">Book centre.</param>
    /// <param name="rotation">Book rotation; +Z points away from the eyes, +X to the reader's right.</param>
    /// <param name="scale">The share of its size the book is drawn at.</param>
    /// <param name="maxScale">The largest share the edge hold may draw (1: never larger than the book).</param>
    public static void ComputeHeld(
        Vector3 hand,
        Vector3 head,
        Vector3 headForward,
        bool leftHand,
        BookHold hold,
        Vector2 halfSize,
        float lift,
        out Vector3 position,
        out Quaternion rotation,
        out float scale,
        float maxScale = 1f
    )
    {
        if (hold == BookHold.Tray)
        {
            scale = 1f;
            Compute(
                hand,
                head,
                headForward,
                leftHand,
                lift,
                0f,
                out position,
                out rotation,
                halfSize.Y
            );
            return;
        }
        var a = hand - head;
        float reach = a.Length();
        scale = OpenScale(reach, halfSize, maxScale);
        // The hand in the page's frame, (side w, down v): a page square to the eye's line has its centre d away.
        float w = halfSize.X * scale + OpenEdgeGap;
        float v = OpenEdgeDrop * halfSize.Y * scale;
        // At the smallest page and a hand nearer still, the page keeps its distance and the hand leaves the edge.
        float d = MathF.Max(MathF.Sqrt(MathF.Max(reach * reach - w * w - v * v, 0f)), OpenNearest);
        // Pitch: the hand's height is d sin(pitch) - v cos(pitch).
        float rho = MathF.Sqrt(d * d + v * v);
        float pitch = MathF.Atan2(v, d) + MathF.Asin(Math.Clamp(a.Y / rho, -1f, 1f));
        // Yaw: flat, the hand lies k ahead along the page's facing and w toward the reader's right (or left).
        float k = d * MathF.Cos(pitch) + v * MathF.Sin(pitch);
        var flat = new Vector2(a.X, a.Z);
        if (flat.LengthSquared() < 1e-6f)
            flat = new Vector2(headForward.X, headForward.Z);
        float yawHand = flat.LengthSquared() > 1e-8f ? MathF.Atan2(flat.X, flat.Y) : 0f;
        float yaw = yawHand - MathF.Atan2(leftHand ? -w : w, k);
        var forward = new Vector3(
            MathF.Cos(pitch) * MathF.Sin(yaw),
            MathF.Sin(pitch),
            MathF.Cos(pitch) * MathF.Cos(yaw)
        );
        position = head + d * forward;
        rotation = UnityQuat.LookRotation(forward, Up);
    }

    /// <summary><paramref name="position"/> pushed out to <see cref="MinReach"/> and raised to
    /// <see cref="MaxBelowDegrees"/> below the eyes, as needed; <paramref name="away"/> is the flat direction to use
    /// when the book is straight below the eyes.</summary>
    static Vector3 Readable(Vector3 position, Vector3 head, Vector3 away)
    {
        var flat = new Vector3(position.X - head.X, 0f, position.Z - head.Z);
        float reach = flat.Length();
        var dir =
            reach > 1e-4f ? flat / reach
            : away.LengthSquared() > 1e-8f ? Vector3.Normalize(away)
            : new Vector3(0f, 0f, 1f);
        reach = MathF.Max(reach, MinReach);
        float lowest = head.Y - MathF.Tan(MaxBelowDegrees * MathF.PI / 180f) * reach;
        return new Vector3(
            head.X + dir.X * reach,
            MathF.Max(position.Y, lowest),
            head.Z + dir.Z * reach
        );
    }
}

/// <summary>What a page flip does in the passport.</summary>
public enum PassportFlip
{
    None,
    NextPage,
    PrevPage,

    /// <summary>Open the neighbouring tab (the current tab has no more pages that way).</summary>
    Tab,
}

/// <summary>
/// Turns a page flip into the passport's own controls: page arrows first, then the neighbouring tab, so
/// flipping forward walks through every outfit page of every tab like a real booklet.
/// </summary>
public static class PassportPaging
{
    /// <param name="dir">+1 forward, -1 back.</param>
    /// <param name="hasNextPage">The game's next-page arrow is shown.</param>
    /// <param name="hasPrevPage">The game's previous-page arrow is shown.</param>
    /// <param name="tab">Index of the open tab, -1 when unknown.</param>
    /// <param name="tabCount">Number of tabs.</param>
    /// <param name="targetTab">Tab to open when the result is <see cref="PassportFlip.Tab"/>.</param>
    public static PassportFlip Decide(
        int dir,
        bool hasNextPage,
        bool hasPrevPage,
        int tab,
        int tabCount,
        out int targetTab
    )
    {
        targetTab = -1;
        if (dir > 0)
        {
            if (hasNextPage)
                return PassportFlip.NextPage;
            if (tab >= 0 && tab < tabCount - 1)
            {
                targetTab = tab + 1;
                return PassportFlip.Tab;
            }
        }
        else if (dir < 0)
        {
            if (hasPrevPage)
                return PassportFlip.PrevPage;
            if (tab > 0 && tab < tabCount)
            {
                targetTab = tab - 1;
                return PassportFlip.Tab;
            }
        }
        return PassportFlip.None;
    }
}

/// <summary>
/// Hand size for a held book whose game model is drawn oversized for the flat camera (PEAK's passport cover is
/// 0.38 m long). In VR it sits in a real hand, so it shrinks about its grip to a size that fits the palm.
/// </summary>
public static class HeldBookSize
{
    /// <summary>Scale that brings a model <paramref name="longest"/> metres long down to
    /// <paramref name="target"/>; 1 when it already fits or could not be measured.</summary>
    public static float FitScale(float longest, float target) =>
        longest > target && target > 0f ? target / longest : 1f;

    /// <summary>Where <paramref name="point"/> lands when scaled by <paramref name="scale"/> about
    /// <paramref name="pivot"/>, so the grip stays in the hand.</summary>
    public static Vector3 ScaleAbout(Vector3 point, Vector3 pivot, float scale) =>
        pivot + (point - pivot) * scale;
}
