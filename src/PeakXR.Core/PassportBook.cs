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

    /// <summary>Nearest a book comes to the eyes, horizontally, real metres (times the world scale's world units per
    /// real metre in the world, #288): a hand pulled in under the chin still leaves the page at reading distance.</summary>
    // shortcut: PackPanel's wheel (Held, ItemFloor, HeldOffsetRange) still reads MinReach at world scale 1; pass the rig
    // scale there too if the wheel's distance shows under Auto.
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
    /// <param name="worldPerReal">World units per real metre (the rig's world scale): distances from the eyes are the
    /// reader's real ones, distances from the hand the avatar's world ones.</param>
    public static void Compute(
        Vector3 hand,
        Vector3 head,
        Vector3 headForward,
        bool leftHand,
        float lift,
        float side,
        out Vector3 position,
        out Quaternion rotation,
        float halfHeight = 0f,
        float worldPerReal = 1f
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
            position = Readable(position, head, flat, worldPerReal);

        var toBook = position - head;
        rotation =
            toBook.LengthSquared() > 1e-6f
                ? UnityQuat.LookRotation(toBook, Up)
                : UnityQuat.LookRotation(headForward, Up);
    }

    /// <summary>How far past the open page's outer edge the hand bone sits, real metres: what the
    /// page's size is solved for (#221). It then turns clear of the drawn glove (<see cref="DrawnWrist"/>). The closed
    /// book's grip seats the fist on the cover (<see cref="BookGrip.EdgeInset"/>). Small enough that at the
    /// natural hold (<c>ItemFront.NaturalGrip</c>, the hand bone 0.38 m out) the open Guidebook covers more of the eye
    /// than the page above the hand did (book-grips.md, "Open hold").</summary>
    public const float OpenEdgeGap = 0.03f;

    /// <summary>Half the width the scout's wrist and glove are drawn at, world units (Character MainMesh, its Elbow_R
    /// part, #360): the open page turns aside until its edge clears them as the eye sees it (#377).</summary>
    public const float DrawnWrist = 0.1f;

    /// <summary>The point of the hand the open book rests on: the hand bone, its distance from the controller taken as real
    /// metres. The avatar's wrist lies a fixed 0.07 world units behind the controller, so to the reader the bone itself
    /// comes nearer as the world scale grows, and the page filled 6 % less of the view at 1.10 than at 0.97 (#288). The
    /// drawn hand stays where it is, 0.7 cm from this point at 1.10 and 2.3 cm at the 0.75 that Auto stops at.</summary>
    public static Vector3 HoldPoint(Vector3 controller, Vector3 bone, float worldPerReal) =>
        controller + (bone - controller) * worldPerReal;

    /// <summary>How far below the page's centre the hand holds its outer edge, as a share of the half height: the
    /// lower part of the edge, so the page stands above the hand and the forearm runs off below it.</summary>
    public const float OpenEdgeDrop = 0.5f;

    /// <summary>The nearest the open page held by its edge comes to the eyes, real metres: a hand pulled in shrinks the
    /// book rather than bring it nearer (<see cref="OpenScale"/>). Held in world metres it drew the page a quarter
    /// smaller to the eye at Auto 1.10 than at 0.97 (#288).</summary>
    public const float OpenNearest = 0.25f;

    /// <summary>The smallest an open book held by its edge is drawn, a share of its size: a hand at the eyes.</summary>
    public const float MinOpenScale = 0.2f;

    /// <summary>The steepest a hand raised above the eyes tilts the open page held by its edge, degrees: its centre
    /// stays far enough out that the hand's height alone pitches it no more than this. The edge drop's own angle
    /// (atan of the drop over the centre's distance) adds to it, so the page tilts up to about 86 degrees at most,
    /// below 90: it never tips over the head (<see cref="OpenScale"/>).</summary>
    public const float MaxOpenPitch = 75f;

    /// <summary>
    /// How large an open page held by its outer edge is drawn, a share of its size (never above 1), with the hand
    /// <paramref name="toHand"/> from the eyes: the largest that keeps its centre at least <see cref="OpenNearest"/>
    /// away with the page facing the eyes and the hand <see cref="OpenEdgeGap"/> past its edge,
    /// <see cref="OpenEdgeDrop"/> below the centre. A spread 0.81 m wide cannot face the eyes from a hand 0.45 m away
    /// with that hand at its edge, so a hand held in draws a smaller page nearer, about as large to the eye. A hand
    /// above the eyes keeps the centre farther out (<see cref="MaxOpenPitch"/>); a hand low under the eyes draws the page
    /// no wider than its level distance allows, so the hand stays on the edge.
    /// </summary>
    public static float OpenScale(
        Vector3 toHand,
        Vector2 halfSize,
        float worldPerReal = 1f,
        float edgeGap = OpenEdgeGap,
        float edgeDrop = OpenEdgeDrop
    )
    {
        float reach = toHand.Length();
        float gap = edgeGap * worldPerReal;
        float nearest = OpenNearestAt(toHand.Y, worldPerReal);
        // (W s + gap)^2 + (drop H s)^2 + nearest^2 = reach^2, for s.
        float w = halfSize.X;
        float h = edgeDrop * halfSize.Y;
        float a = w * w + h * h;
        float b = 2f * w * gap;
        float c = gap * gap + nearest * nearest - reach * reach;
        float s = a > 1e-8f ? (-b + MathF.Sqrt(MathF.Max(b * b - 4f * a * c, 0f))) / (2f * a) : 1f;
        // The edge sits W s + gap aside of the centre's line, level: no further than the hand's level distance.
        if (w > 1e-6f)
            s = MathF.Min(s, (MathF.Sqrt(toHand.X * toHand.X + toHand.Z * toHand.Z) - gap) / w);
        return Math.Clamp(s, MinOpenScale, 1f);
    }

    /// <summary>The nearest the open page's centre may come, in world units, for a hand <paramref name="handHeight"/>
    /// world units above the eyes: <see cref="OpenNearest"/> real metres, or far enough out that the hand's height
    /// tilts the page at most <see cref="MaxOpenPitch"/> (plus the edge drop's angle).</summary>
    static float OpenNearestAt(float handHeight, float worldPerReal) =>
        MathF.Max(
            OpenNearest * worldPerReal,
            handHeight > 0f ? handHeight / MathF.Sin(MaxOpenPitch * MathF.PI / 180f) : 0f
        );

    /// <summary>How long a closed book drawn smaller at the hand takes to grow back to its own size, seconds: as long as
    /// the game's own close tween that carries the Guidebook home (A/Guidebook.cs:167-168), so it never jumps in size
    /// before the eyes.</summary>
    public const float CloseSeconds = 0.25f;

    /// <summary>The share of its size a book drawn at <paramref name="from"/> when it closed is drawn at
    /// <paramref name="elapsed"/> seconds later: eased out to 1 over <see cref="CloseSeconds"/>, with the game's tween
    /// curve (DOTween's default, out-quad), so size and travel home move together.</summary>
    public static float CloseScale(float from, float elapsed)
    {
        float t = Math.Clamp(elapsed / CloseSeconds, 0f, 1f);
        return from + (1f - from) * (1f - (1f - t) * (1f - t));
    }

    /// <summary>
    /// The open book or canvas held on <paramref name="hold"/> (plan assumption 11). By the edge the page faces the
    /// eyes, drawn <paramref name="scale"/> times its size (<see cref="OpenScale"/>), its outer edge
    /// <see cref="OpenEdgeGap"/> inside the hand bone, the hand <see cref="OpenEdgeDrop"/> of the half height below
    /// the centre: the centre lies toward the free hand and a little above the hand. Solved exactly, the hand on the
    /// edge and the page square to the line of sight, wherever the drawn page is larger than its smallest
    /// (<see cref="MinOpenScale"/>), from a hand at the waist to one above the eyes; then turned aside about the eye off
    /// the <paramref name="wrist"/>, a hand that has left the edge counting as on it. Where the page is at its smallest
    /// the hand may leave the edge, the page staying <see cref="OpenNearest"/> out facing the eyes: a hand nearer the
    /// eyes than the smallest page needs (about 0.3 m), and a hand almost straight below the eyes, even 0.35 m or more
    /// away, whose level distance leaves no room for a wider page (<see cref="OpenScale"/>'s level limit). On the tray it is <see cref="Compute"/> with side 0, lifted at least half the height plus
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
    /// <param name="worldPerReal">World units per real metre (the rig's world scale): <see cref="OpenNearest"/>,
    /// <see cref="MinReach"/> and <see cref="OpenEdgeGap"/> are the reader's real metres, so with the hand at
    /// <see cref="HoldPoint"/> the open page held by its edge is as large and as far to the eye at every world scale; the
    /// book itself stays in world units (#288).</param>
    /// <param name="edgeGap">How far past the page's outer edge the hand bone sits by the edge, real metres.</param>
    /// <param name="wrist">The drawn wrist's half width the page turns clear of, world units; 0 where
    /// <paramref name="edgeGap"/> clears it already.</param>
    /// <param name="edgeDrop">How far below the page's centre the hand holds its outer edge, a share of the half
    /// height (<see cref="OpenEdgeDrop"/>).</param>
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
        float worldPerReal = 1f,
        float edgeGap = OpenEdgeGap,
        float wrist = DrawnWrist,
        float edgeDrop = OpenEdgeDrop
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
                halfSize.Y,
                worldPerReal
            );
            return;
        }
        var a = hand - head;
        float reach = a.Length();
        scale = OpenScale(a, halfSize, worldPerReal, edgeGap, edgeDrop);
        // The hand in the page's frame, (side w, down v): a page square to the eye's line has its centre d away.
        float w = halfSize.X * scale + edgeGap * worldPerReal;
        float v = edgeDrop * halfSize.Y * scale;
        // At the smallest page and a hand nearer still, the page keeps its distance and the hand leaves the edge; a hand
        // far below or above the eyes keeps the centre far enough out that the hand's height can be reached.
        float d = MathF.Max(
            MathF.Sqrt(MathF.Max(reach * reach - w * w - v * v, 0f)),
            MathF.Max(
                OpenNearestAt(a.Y, worldPerReal),
                MathF.Sqrt(MathF.Max(a.Y * a.Y - v * v, 0f))
            )
        );
        // Pitch: the hand's height is d sin(pitch) - v cos(pitch).
        float rho = MathF.Sqrt(d * d + v * v);
        float pitch = MathF.Atan2(v, d) + MathF.Asin(Math.Clamp(a.Y / rho, -1f, 1f));
        // Yaw: flat, the hand lies k ahead along the page's facing and w toward the reader's right (or left).
        float k = d * MathF.Cos(pitch) + v * MathF.Sin(pitch);
        var flat = new Vector2(a.X, a.Z);
        if (flat.LengthSquared() < 1e-4f)
            flat = new Vector2(headForward.X, headForward.Z);
        float yawHand = flat.LengthSquared() > 1e-8f ? MathF.Atan2(flat.X, flat.Y) : 0f;
        float turn = MathF.Atan2(w, k);
        // The glove is far thicker than the gap and nearer the eye than the rim, so it hid the page's end. A wider gap
        // would shrink the page (OpenScale); turned further about the eye it keeps its size, the edge on the glove's
        // outline. A hand almost straight below the eyes counts as half its reach ahead, or the page would swing round.
        // A hand that has left the edge (nearer than the smallest page needs) counts as on it, k ahead and w aside: a book
        // pulled in to the chin swung 60-110 degrees aside, out of view. On the edge that is the hand's own level reach.
        if (wrist > 0f)
        {
            float ahead = MathF.Max(
                MathF.Max(new Vector2(a.X, a.Z).Length(), 0.5f * reach),
                MathF.Sqrt(k * k + w * w)
            );
            turn = MathF.Max(
                turn,
                MathF.Atan2(halfSize.X * scale, k)
                    + MathF.Asin(MathF.Min(1f, wrist / MathF.Max(ahead, 1e-3f)))
            );
        }
        float yaw = yawHand - (leftHand ? -turn : turn);
        var forward = new Vector3(
            MathF.Cos(pitch) * MathF.Sin(yaw),
            MathF.Sin(pitch),
            MathF.Cos(pitch) * MathF.Cos(yaw)
        );
        position = head + d * forward;
        rotation = UnityQuat.LookRotation(forward, Up);
    }

    /// <summary><paramref name="position"/> pushed out to <see cref="MinReach"/> (real metres, times
    /// <paramref name="worldPerReal"/>) and raised to <see cref="MaxBelowDegrees"/> below the eyes, as needed;
    /// <paramref name="away"/> is the flat direction to use when the book is straight below the eyes.</summary>
    static Vector3 Readable(Vector3 position, Vector3 head, Vector3 away, float worldPerReal)
    {
        var flat = new Vector3(position.X - head.X, 0f, position.Z - head.Z);
        float reach = flat.Length();
        var dir =
            reach > 1e-4f ? flat / reach
            : away.LengthSquared() > 1e-8f ? Vector3.Normalize(away)
            : new Vector3(0f, 0f, 1f);
        reach = MathF.Max(reach, MinReach * worldPerReal);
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

/// <summary>When the closed passport tells the free hand how it opens (#432): once per visit of that hand. The hand
/// is on it within <see cref="Reach"/> of its surface or joined to it by its grip, and stays on it out to
/// <see cref="Leave"/> more, so a fingertip trembling at the edge is told once. A passport that was just closed, drawn
/// or passed to the other hand has nothing to tell the hand already on it.</summary>
public sealed class ClosedPassportHint
{
    public const float Reach = 0.02f;
    public const float Leave = 0.04f;
    bool on = true,
        told = true,
        left;

    /// <returns>True while the hint is due: show it, then call <see cref="Told"/>.</returns>
    public bool Update(bool closed, bool bookLeft, float gap, bool joined)
    {
        if (!closed || bookLeft != left)
        {
            left = bookLeft;
            on = told = true;
            return false;
        }
        on = joined || DenyRange.Within(gap, Reach, on, Leave);
        if (!on)
            told = false;
        return on && !told;
    }

    public void Told() => told = true;

    public void Reset() => on = told = true;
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
