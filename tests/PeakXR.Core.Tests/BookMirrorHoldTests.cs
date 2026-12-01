namespace PeakXR.Core.Tests;

/// <summary>
/// #221 round 8: a book held in the left hand at the natural hold is the right hold's mirror, closed and opened.
/// Modelled through the driver's chain as <see cref="BookClosedHoldTests"/> does (the edge grip's rotation, the hand
/// bone 0.07 m back along the forearm, the left hold the driver's x mirror of the right-frame grip, then
/// <see cref="ItemFront.Turn"/> about the fist toward the eyes, which spins about the line to the book's middle), with
/// the eyes at the origin. Round 7 (937851a3) held the left hand on a point of cover R by the spine: its middle sat by
/// the fist, so the front turn spun the closed Book of Bones about a line pointing at the reader and laid it into the
/// face (rig: eye to nearest 0.007 m against the right's 0.367).
/// </summary>
public class BookMirrorHoldTests
{
    /// <summary>Points of the drawn book in the item frame: the box of the closed covers, or of the open spread.</summary>
    static Vector3[] BookPoints(string name, BookGripEntry e, bool open)
    {
        var u = Vector3.Normalize(e.U);
        var v = Vector3.Normalize(e.V);
        var n = Vector3.Normalize(e.N);
        var centre = open ? OpenRightEdge(name) + e.OpenRight : e.ClosedCentre;
        float hu = open ? e.HalfSize.X : 0.2016f;
        float hv = e.HalfSize.Y;
        float hn = 0.03f;
        var points = new Vector3[8];
        int i = 0;
        foreach (float a in new[] { -1f, 1f })
        foreach (float b in new[] { -1f, 1f })
        foreach (float c in new[] { -1f, 1f })
            points[i++] = centre + a * hu * u + b * hv * v + c * hn * n;
        return points;
    }

    /// <summary>The right edge at the open clip's last keyframe (book-grips.md, Open centre; BookGripTests.OpenEnd).</summary>
    static Vector3 OpenRightEdge(string name) =>
        name == "BookOfBones"
            ? new Vector3(0.378107f, -0.003340f, 0.051437f)
            : new Vector3(0.406874f, 0.010246f, -0.027796f);

    /// <summary>The world points of <paramref name="points"/> (item frame) for the book held by the
    /// <paramref name="left"/> hand's edge at the natural hold, drawn at <paramref name="f"/> about the hand point,
    /// the front turn taken whole.</summary>
    static Vector3[] Held(string name, bool left, bool open, float f, Vector3[] points)
    {
        Assert.True(BookGrip.TryGet(name, out var e));
        Assert.True(ItemFront.TryGet(name, out var front));
        var rightAnchor = open ? OpenRightEdge(name) : e.ClosedRight;
        // The live anchor as BookAnchors gives it: the right edge, or for the left hand its mirror.
        var anchor = left ? BookGrip.LeftOf(rightAnchor) : rightAnchor;
        var pivot = anchor + e.HandOffset(BookHold.Edge, left, f);
        var middle = pivot + e.OpenOffset(BookHold.Edge, left, f);
        // The driver poses the right-frame grip (the left point reflected at x = 0) and mirrors the result.
        var grip = left ? new Vector3(-pivot.X, pivot.Y, pivot.Z) : pivot;
        var rc = Quaternion.Inverse(
            GripMove.Orient(Quaternion.Identity, e.EdgeTube, e.EdgeForearm)
        );
        var pc = GripFrame.Forearm * 0.07f - UnityQuat.Rotate(rc, grip);
        if (left)
            GripMath.MirrorX(ref pc, ref rc);
        var fist = UnityQuat.Rotate(Quaternion.Inverse(rc), -pc);
        ItemFront.Turn(
            pc,
            rc,
            fist,
            pivot,
            middle,
            f,
            front,
            ItemFront.EyePoint(left),
            ItemFront.MaxTilt,
            out var tp,
            out var tr
        );
        BookPoseHeldTests.NaturalHold(left, out var controller, out _, out var g);
        var rot = UnityQuat.Mul(g, tr);
        var pos = controller + UnityQuat.Rotate(g, tp);
        var world = new Vector3[points.Length];
        for (int i = 0; i < points.Length; i++)
            world[i] = pos + UnityQuat.Rotate(rot, pivot + f * (points[i] - pivot));
        return world;
    }

    static Vector3 Mirror(Vector3 p) => new(-p.X, p.Y, p.Z);

    /// <summary>The eyes' distance to the nearest point of the points' world box, as vr.599's Measure reads bounds.</summary>
    static float EyeToNearest(Vector3[] world)
    {
        var min = world[0];
        var max = world[0];
        foreach (var p in world)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        return Vector3.Clamp(Vector3.Zero, min, max).Length();
    }

    [Theory]
    [InlineData("BookOfBones", 0.75f, false)]
    [InlineData("BookOfBones", 0.75f, true)]
    [InlineData("BookOfBones", 1f, false)]
    [InlineData("BookOfBones", 1f, true)]
    [InlineData("Guidebook", 1f, false)]
    [InlineData("Guidebook", 1f, true)]
    public void LeftHeldBook_IsTheRightOnesMirror_AtTheNaturalHold(string name, float f, bool open)
    {
        Assert.True(BookGrip.TryGet(name, out var e));
        var points = BookPoints(name, e, open);
        var mirrored = new Vector3[points.Length];
        for (int i = 0; i < points.Length; i++)
            mirrored[i] = Mirror(points[i]);
        var right = Held(name, false, open, f, mirrored);
        var left = Held(name, true, open, f, points);
        float worst = 0f;
        for (int i = 0; i < points.Length; i++)
            worst = MathF.Max(worst, Vector3.Distance(left[i], Mirror(right[i])));
        float nearR = EyeToNearest(right);
        float nearL = EyeToNearest(left);
        Assert.True(
            worst <= 0.01f,
            $"{name} x{f} {(open ? "open" : "closed")}: the left book is {worst:0.000} m off the right's mirror; eye to nearest L {nearL:0.000} R {nearR:0.000}"
        );
        TestUtil.Near(nearR, nearL, 0.01f);
    }
}
