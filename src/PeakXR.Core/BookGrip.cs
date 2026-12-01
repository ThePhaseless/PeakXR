using System;
using System.Collections.Generic;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>Where a hand holds a book: by its own outer edge (choice byte 0, the default) or under the bottom edge's
/// middle (the tray, choice byte 1).</summary>
public enum BookHold : byte
{
    /// <summary>The holding hand's own outer edge: the right edge for the right hand, the left for the left.</summary>
    Edge = 0,

    /// <summary>Below the open centre, at the bottom edge; one hand at a time.</summary>
    Tray = 1,
}

/// <summary>
/// One book's measured covers and grips (docs/research/book-grips.md, book-grips.csv, tools/mesh/books.py). Item frame
/// at game size unless a member says otherwise. The book frame equals the item frame on both books, since
/// <see cref="BookRestInItem"/> is the identity.
/// </summary>
public sealed class BookGripEntry
{
    /// <summary>Index in the covers' <c>SkinnedMeshRenderer.bones</c> of cover L, the front cover that swings to -x.</summary>
    public int BoneL { get; init; }

    /// <summary>Index of cover R, the back cover: the reader's right page in the spread.</summary>
    public int BoneR { get; init; }

    /// <summary>Cover L's bone rest position in mesh space, <c>bindposes[BoneL].inverse</c> column 3. Both books
    /// bind both bones at (0, 0, 0), so this cannot tell a swapped bone order apart.</summary>
    public Vector3 BindL { get; init; }

    /// <summary>Cover R's bone rest position in mesh space.</summary>
    public Vector3 BindR { get; init; }

    /// <summary>Cover L's spine point at mid-height and mid-thickness, in its bone's frame (bone units).</summary>
    public Vector3 SpineL { get; init; }

    /// <summary>Cover L's free-edge point at mid-height, bone frame.</summary>
    public Vector3 EdgeL { get; init; }

    /// <summary>Cover R's spine point, bone frame.</summary>
    public Vector3 SpineR { get; init; }

    /// <summary>Cover R's free-edge point, bone frame.</summary>
    public Vector3 EdgeR { get; init; }

    /// <summary>The right edge at the closed pose (<see cref="BookGrip.EdgePoint"/>): used when the bones fail the
    /// bind check.</summary>
    public Vector3 ClosedRight { get; init; }

    /// <summary>The left hand's point at the closed pose: <see cref="ClosedRight"/>'s mirror
    /// (<see cref="BookGrip.LeftOf"/>).</summary>
    public Vector3 ClosedLeft => BookGrip.LeftOf(ClosedRight);

    /// <summary>The live centre at the closed pose.</summary>
    public Vector3 ClosedCentre { get; init; }

    /// <summary>The tray at the closed pose.</summary>
    public Vector3 ClosedTray { get; init; }

    /// <summary>The tray's drop below the centre along <see cref="V"/>: cover R's half height, metres.</summary>
    public float TrayDrop { get; init; }

    /// <summary>The width axis at the closed pose, from the spine to cover R's free edge (unit).</summary>
    public Vector3 U { get; init; }

    /// <summary>The spine, pointing up (unit).</summary>
    public Vector3 V { get; init; }

    /// <summary>Cover R's thin axis, away from the reader (unit).</summary>
    public Vector3 N { get; init; }

    /// <summary>The angle between <see cref="U"/> and the left-hold plane's normal (1, 0, 0), degrees. The driver's
    /// mirror gives the left hand its rotation only while this is small (plan assumption 8; tested at most 3).</summary>
    public float UToPlaneDegrees =>
        MathF.Acos(Math.Clamp(Math.Abs(Vector3.Normalize(U).X), 0f, 1f)) / UnityQuat.Deg2Rad;

    /// <summary>How far below the cover's middle the edge grip holds, metres along -<see cref="V"/> at game size: low on
    /// the edge, so the closed book stands above the fist as the game's own corner grip held it (book-grips.md, The
    /// closed book at the hand). 0 holds at mid-height.</summary>
    public float EdgeDrop { get; init; }

    /// <summary>The edge grip's fist tube (<see cref="GripFrame.ThumbSide"/>): along the edge, <see cref="V"/>.</summary>
    public Vector3 EdgeTube { get; init; }

    /// <summary>The edge grip's forearm: out along +<see cref="U"/>.</summary>
    public Vector3 EdgeForearm { get; init; }

    /// <summary>The tray's fist tube: along <see cref="U"/>, either sign.</summary>
    public Vector3 TrayTube { get; init; }

    /// <summary>The tray's forearm: toward the reader and down.</summary>
    public Vector3 TrayForearm { get; init; }

    /// <summary>The open spread's half width and half height in the book frame, metres (also at
    /// <c>bookTransform</c>'s rest lossy scale, 1).</summary>
    public Vector2 HalfSize { get; init; }

    /// <summary>The tray's hand bone minus the tray point at game size is <c>TrayHandA + TrayHandB / f</c> for drawn
    /// scale f: the fist is seated on the drawn mesh, which shrinks about the bone.</summary>
    public Vector3 TrayHandA { get; init; }

    /// <summary>See <see cref="TrayHandA"/>.</summary>
    public Vector3 TrayHandB { get; init; }

    /// <summary>The open centre minus the right edge, at the open clip's last keyframe (item frame).</summary>
    public Vector3 OpenRight { get; init; }

    /// <summary><see cref="OpenRight"/>'s mirror (<see cref="BookGrip.LeftOf"/>): the left hand's middle is the right
    /// hand's mirrored, so the front turn spins the left book as the mirror of the right one. It lies within 0.013 m of
    /// the open centre (BookOfBones' open centre sits 0.0065 m off x = 0).</summary>
    public Vector3 OpenLeft => BookGrip.LeftOf(OpenRight);

    /// <summary>The open centre minus the tray, at the open clip's last keyframe.</summary>
    public Vector3 OpenTray { get; init; }

    /// <summary><c>bookTransform</c>'s rest pose in the item frame: a book-frame point maps to the item frame through
    /// it. The identity on both books today. Core's <see cref="Matrix4x4"/> takes row vectors (translation in
    /// M41-M43, <see cref="Vector3.Transform(Vector3, Matrix4x4)"/>); a Unity <c>Matrix4x4</c> is its transpose.</summary>
    public Matrix4x4 BookRestInItem { get; init; } = Matrix4x4.Identity;

    /// <summary>
    /// The hand bone minus the book point the hand takes, item frame, game size, for drawn scale
    /// <paramref name="factor"/> (<c>HeldItemScale.Factor</c>, 1 for the exempt Guidebook): the fist sits on the drawn
    /// edge or tray, and the bone 0.07 m behind it along the forearm; on the edge <see cref="EdgeDrop"/> below the
    /// cover's middle. The left hand takes the right's reflection across x = 0, the books' left-hold plane, and on the
    /// edge stands <see cref="BookGrip.LeftSpineStandoff"/> further out, off the spine.
    /// </summary>
    public Vector3 HandOffset(BookHold hold, bool forLeft, float factor)
    {
        var o =
            hold == BookHold.Tray
                ? TrayHandA + TrayHandB / factor
                : new Vector3(-BookGrip.EdgeInset / factor, 0f, 0f)
                    - EdgeDrop * Vector3.Normalize(V);
        if (!forLeft)
            return o;
        float standoff = hold == BookHold.Edge ? BookGrip.LeftSpineStandoff / factor : 0f;
        return new Vector3(-o.X - standoff, o.Y, o.Z);
    }

    /// <summary>
    /// The fully open book's centre minus the hand bone on <paramref name="hold"/>, item frame, game size, for drawn
    /// scale <paramref name="factor"/> (plan assumption 9): the hand's rotation on the book is constant, so the hand
    /// bone plus this is a point rigid to the hand, where the open spread's centre sits. Taken at the open clip's last
    /// keyframe (BookOfBones opens 162 degrees, the Guidebook 175), not at a flat 180.
    /// </summary>
    public Vector3 OpenOffset(BookHold hold, bool forLeft, float factor)
    {
        var toCentre =
            hold == BookHold.Tray ? OpenTray
            : forLeft ? OpenLeft
            : OpenRight;
        return toCentre - HandOffset(hold, forLeft, factor);
    }

    /// <summary>The right hand's rotation on <paramref name="hold"/> from the game grip's <paramref name="gameRot"/>
    /// (<see cref="GripMove.Orient"/>). The driver's left mirror gives the left hand its rotation (plan assumption 8).</summary>
    public Quaternion Rotation(BookHold hold, Quaternion gameRot)
    {
        if (hold == BookHold.Edge)
            return GripMove.Orient(gameRot, EdgeTube, EdgeForearm);
        var tube =
            Vector3.Dot(UnityQuat.Rotate(gameRot, GripFrame.ThumbSide), TrayTube) < 0f
                ? -TrayTube
                : TrayTube;
        return GripMove.Orient(gameRot, tube, TrayForearm);
    }

    /// <summary>The right hand bone's rotation on <paramref name="hold"/> (item frame) from the game grip's bone
    /// rotation <paramref name="gameBone"/>, for a bone that sits <paramref name="boneInGrip"/> off the controller
    /// grip (HandRig.ControllerToBone). <see cref="Rotation"/> turns the grip frame, not the bone's axes, so the bone
    /// goes in through the grip and comes back out: read as the grip, the bone's fingers lay on +u and its forearm ran
    /// back into the book (book-grips.md, grip frames).</summary>
    public Quaternion BoneRotation(BookHold hold, Quaternion gameBone, Quaternion boneInGrip) =>
        Quaternion.Normalize(
            UnityQuat.Mul(
                Rotation(
                    hold,
                    Quaternion.Normalize(UnityQuat.Mul(gameBone, UnityQuat.Inverse(boneInGrip)))
                ),
                boneInGrip
            )
        );
}

/// <summary>
/// The book grips (#221, #185, #148): the Book of Bones and the Guidebook are held by an outer edge or on a tray under
/// the open centre, not by the game's corner grips below the book. Points come live from the two cover bones, so the
/// hand stays on the edge the player sees while the book opens. None of the points mirror: each edge belongs to one
/// hand, and the tray takes one hand at a time. Single pages and the scroll keep the game's grips: one sheet has no
/// spread to open and no thickness for a tray.
/// </summary>
public static class BookGrip
{
    /// <summary>The hand bone's distance inside the outer edge along the width, drawn metres: negative, the bone sits
    /// outside it by the 0.01 m seat plus the 0.07 m fist (book-grips.md, Edge inset). The Guidebook and the Passport
    /// canvas that <see cref="BookPose.ComputeHeld"/> poses are never shrunk, so drawn is game size there.</summary>
    public const float EdgeInset = -0.08f;

    /// <summary>How much further out along -u the left hand's bone stands than the right one's mirror, drawn metres
    /// (#221 round 9). The left hand holds the right edge's mirror, beside the spine, which is not the free edge: the
    /// Book of Bones' collider reaches 0.006 m further out on the spine side, and vr.504 read the left forearm 0.022 m
    /// deep against 0.020 at x0.75. Only the fist moves: <see cref="BookGripEntry.OpenOffset"/> subtracts it back, so
    /// the middle stays the right one's mirror (book-grips.md, The left hand as the right's mirror).</summary>
    public const float LeftSpineStandoff = 0.006f;

    /// <summary>A pickup more than this far from the tray keeps the edge, m: a pointed pickup from afar takes the
    /// default. The pickup passes it to <see cref="Choose"/>; the free hand's join, which has its own reach, does
    /// not.</summary>
    public const float PickupOff = 0.2f;

    /// <summary>The right edge: the right hand's only, never reflected.</summary>
    public static readonly GripSide RightEdge = new(GripHand.Right, false, false);

    /// <summary>The left edge: the left hand's only, never reflected.</summary>
    public static readonly GripSide LeftEdge = new(GripHand.Left, false, false);

    /// <summary>The tray: either hand, one at a time.</summary>
    public static readonly GripSide Tray = new(GripHand.Both, false, true);

    // Measured by tools/mesh/books.py (docs/research/book-grips.csv). Both books share the cover mesh and armature.
    private static readonly Vector3 SpineLBone = new(-0.0302f, 0.0242f, 0.0398f);
    private static readonly Vector3 EdgeLBone = new(-0.0302f, 1.5903f, 0.0398f);
    private static readonly Vector3 SpineRBone = new(0.0302f, 0.0242f, 0.0398f);
    private static readonly Vector3 EdgeRBone = new(0.0302f, 1.5903f, 0.0398f);
    private const float CoverHalfHeight = 0.25736f;

    private static readonly Dictionary<string, BookGripEntry> Books = new(StringComparer.Ordinal)
    {
        // Leans back 28.1 degrees about x; drawn at HeldItemScale's factor (0.75 by default).
        ["BookOfBones"] = new()
        {
            BoneL = 0,
            BoneR = 1,
            SpineL = SpineLBone,
            EdgeL = EdgeLBone,
            SpineR = SpineRBone,
            EdgeR = EdgeRBone,
            ClosedRight = new(0.2093f, -0.0626f, 0.1627f),
            ClosedCentre = new(0.0078f, -0.0590f, 0.1558f),
            ClosedTray = new(0.0078f, -0.2860f, 0.0347f),
            TrayDrop = CoverHalfHeight,
            U = Vector3.UnitX,
            V = new(0f, 0.8824f, 0.4705f),
            N = new(0f, -0.4705f, 0.8824f),
            EdgeTube = new(0f, 0.8824f, 0.4705f),
            EdgeForearm = Vector3.UnitX,
            TrayTube = Vector3.UnitX,
            TrayForearm = new(0f, -0.2912f, -0.9567f),
            HalfSize = new(0.3716f, CoverHalfHeight),
            TrayHandA = new(0f, 0.0230f, -0.0438f),
            TrayHandB = new(0f, -0.0522f, -0.0279f),
            OpenRight = new(-0.3716f, -0.0016f, 0.0031f),
            OpenTray = new(0f, 0.2271f, 0.1211f),
        },
        // Upright; exempt from HeldItemScale (f = 1), so its tray offset is measured at 1 and kept whole in A.
        ["Guidebook"] = new()
        {
            BoneL = 0,
            BoneR = 1,
            SpineL = SpineLBone,
            EdgeL = EdgeLBone,
            SpineR = SpineRBone,
            EdgeR = EdgeRBone,
            ClosedRight = new(0.2093f, 0.0102f, 0.0078f),
            ClosedCentre = new(0.0078f, 0.0102f, 0f),
            ClosedTray = new(0.0078f, -0.2471f, 0f),
            TrayDrop = CoverHalfHeight,
            U = Vector3.UnitX,
            V = Vector3.UnitY,
            N = Vector3.UnitZ,
            EdgeTube = Vector3.UnitY,
            EdgeForearm = Vector3.UnitX,
            TrayTube = Vector3.UnitX,
            TrayForearm = new(0f, -0.7071f, -0.7071f),
            HalfSize = new(0.4069f, CoverHalfHeight),
            TrayHandA = new(0f, -0.0595f, -0.0495f),
            TrayHandB = Vector3.Zero,
            // Low on the edge: the fist's 0.035 m half length clear of the bottom corner by 0.022 m, the cover above it.
            EdgeDrop = 0.2f,
            OpenRight = new(-0.4069f, 0f, 0f),
            OpenTray = new(0f, CoverHalfHeight, 0f),
        },
    };

    /// <summary>Prefab names of the books in the table.</summary>
    public static IReadOnlyCollection<string> Items => Books.Keys;

    /// <summary>The entry for the book named <paramref name="name"/> (an instance or prefab name).</summary>
    public static bool TryGet(string name, out BookGripEntry entry)
    {
        entry = null;
        var key = ItemFront.Key(name);
        return key != null && Books.TryGetValue(key, out entry);
    }

    /// <summary>The side of <paramref name="hold"/>: the tray, or the right or left edge.</summary>
    public static GripSide Side(BookHold hold, bool rightEdge) =>
        hold == BookHold.Tray ? Tray
        : rightEdge ? RightEdge
        : LeftEdge;

    /// <summary>
    /// The outer edge on one cover (plan assumption 7): <c>spine + clamp01(sign * dot(edge - spine, u) / |edge - spine|)
    /// * (edge - spine)</c>, sign +1 for the right edge on cover R and -1 for the left edge on cover L. Closed, the left
    /// point is the spine; it stays there to 90 degrees, then slides along the front cover to its free edge at 180. It
    /// always lies on the cover and never jumps.
    /// </summary>
    public static Vector3 EdgePoint(Vector3 spine, Vector3 edge, Vector3 u, float sign)
    {
        var d = edge - spine;
        float len = d.Length();
        if (len < 1e-6f)
            return spine;
        return spine + Math.Clamp(sign * Vector3.Dot(d, u) / len, 0f, 1f) * d;
    }

    /// <summary>The live right edge (cover R), left edge (cover L) and their midpoint, from each cover's spine and
    /// free-edge points in one frame, with the closed width axis <paramref name="u"/> (unit).</summary>
    public static void Points(
        Vector3 spineL,
        Vector3 edgeL,
        Vector3 spineR,
        Vector3 edgeR,
        Vector3 u,
        out Vector3 right,
        out Vector3 left,
        out Vector3 centre
    )
    {
        right = EdgePoint(spineR, edgeR, u, 1f);
        left = EdgePoint(spineL, edgeL, u, -1f);
        centre = (right + left) * 0.5f;
    }

    /// <summary>
    /// The live right edge, the left hand's point and the centre from the two cover bones' frames
    /// (<paramref name="boneL"/>, <paramref name="boneR"/>: bone units to the book frame, row vectors), with the closed
    /// width axis <paramref name="u"/>. The left hand's point is the right edge's mirror (<see cref="LeftOf"/>), so it
    /// is carried by cover R, the back cover, which the open never swings, and steps exactly as the right edge does:
    /// the left outer edge rides cover L, the front cover, and stepped about four times as far per frame (0.16 m per
    /// 90 Hz frame in BookOfBones' close, #221 round 7). A point fixed on cover R (round 7) turned the two-hand grip axis
    /// with cover R and held the closed book 0.0385 m off the mirror (round 8). The centre still comes from the two
    /// outer edges, so the tray and the open centre do not move.
    /// </summary>
    public static void Points(
        BookGripEntry e,
        Matrix4x4 boneL,
        Matrix4x4 boneR,
        Vector3 u,
        out Vector3 right,
        out Vector3 left,
        out Vector3 centre
    )
    {
        Points(
            Vector3.Transform(e.SpineL, boneL),
            Vector3.Transform(e.EdgeL, boneL),
            Vector3.Transform(e.SpineR, boneR),
            Vector3.Transform(e.EdgeR, boneR),
            u,
            out right,
            out _,
            out centre
        );
        left = LeftOf(right);
    }

    /// <summary>The left hand's book point for the right hand's <paramref name="right"/>: its reflection across x = 0,
    /// the books' left-hold plane (item frame; <see cref="BookGripEntry.BookRestInItem"/> is the identity). The left
    /// hand holds the book as the right hand's mirror, closed and open (#221 round 8).</summary>
    public static Vector3 LeftOf(Vector3 right) => new(-right.X, right.Y, right.Z);

    /// <summary>The tray: <paramref name="drop"/> metres below <paramref name="centre"/> along the spine
    /// <paramref name="v"/>, at the bottom edge.</summary>
    public static Vector3 TrayPoint(Vector3 centre, Vector3 v, float drop) =>
        centre - drop * Vector3.Normalize(v);

    /// <summary>The point a hand at <paramref name="hand"/> takes: the tray only when it is
    /// <paramref name="trayAllowed"/>, nearer than the hand's own <paramref name="edge"/> and within
    /// <paramref name="maxOff"/> (<see cref="PickupOff"/> for a pickup); else the edge, the default.</summary>
    public static BookHold Choose(
        Vector3 hand,
        bool trayAllowed,
        Vector3 edge,
        Vector3 tray,
        float maxOff = float.PositiveInfinity
    )
    {
        float toTray = Vector3.Distance(hand, tray);
        return trayAllowed && toTray <= maxOff && toTray < Vector3.Distance(hand, edge)
            ? BookHold.Tray
            : BookHold.Edge;
    }

    /// <summary>
    /// Why the free hand's press at <paramref name="hand"/> may not join a book held on <paramref name="main"/> (plan
    /// assumption 6), or <see cref="DenyReason.None"/>. A book has no body join, so the free hand joins only at a point
    /// offered to it. Game size in the hold frame; the caller passes the drawn reach and clear divided by the drawn
    /// scale. In order, the first that holds wins:
    /// (a) the main point is exclusive and the hand is within <paramref name="clear"/> of <paramref name="mainFist"/>:
    /// <see cref="DenyReason.Occupied"/>;
    /// (b) the hand is within <paramref name="clear"/> of <paramref name="wrongEdge"/>, the other hand's edge:
    /// <see cref="DenyReason.Occupied"/>;
    /// (c) the nearest offered point is <paramref name="nearestOfferedGap"/> metres off, beyond
    /// <paramref name="reach"/>: <see cref="DenyReason.OutOfReach"/>.
    /// </summary>
    public static DenyReason JoinRefusal(
        Vector3 hand,
        Vector3 mainFist,
        BookHold main,
        Vector3 wrongEdge,
        float nearestOfferedGap,
        float reach,
        float clear
    )
    {
        // Both edges carry the same Exclusive flag, so either names the main edge here.
        if (Side(main, rightEdge: true).Exclusive && Vector3.Distance(hand, mainFist) <= clear)
            return DenyReason.Occupied;
        if (Vector3.Distance(hand, wrongEdge) <= clear)
            return DenyReason.Occupied;
        return nearestOfferedGap > reach ? DenyReason.OutOfReach : DenyReason.None;
    }
}
