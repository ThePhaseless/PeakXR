namespace PeakXR.Core.Tests;

/// <summary>
/// The closed Guidebook in the natural hold (#221, round 5): held by its outer edge it must stand above the fist as
/// master's cover does, not beside it with half the cover below the hand. Modelled through the driver's own chain:
/// the edge grip's rotation (<see cref="GripMove.Orient"/>, which leaves no rig term in the item's turn in the hand),
/// the hand bone 0.07 m back along the forearm (<c>Avatar.WristBack</c>), the left hold the driver's x mirror, then
/// <see cref="ItemFront.Turn"/> about the fist toward the eyes and <see cref="HoldGuard.TurnPart"/> for the share the
/// forearm guard keeps (measured 0.80-1.00 on the rig, swept here).
/// </summary>
public class BookClosedHoldTests
{
    /// <summary>The closed Guidebook's front cover (cover L, the reader side), item frame: spine to free edge, the
    /// cover's full height, its outer face (book-grips.md, Cover bones and Points on the covers).</summary>
    const float CoverX0 = -0.1938f,
        CoverX1 = 0.2093f,
        CoverYMid = 0.0102f,
        CoverZ = -0.015f;

    static BookGripEntry Guidebook()
    {
        Assert.True(BookGrip.TryGet("Guidebook", out var e));
        return e;
    }

    /// <summary>The front cover as the eyes at the origin see it in the natural hold with the hand bone at
    /// <paramref name="pivot"/> (item frame, the hand's own edge point) and the guard keeping
    /// <paramref name="share"/> of the front turn: its solid angle and the fist's height over the cover's bottom edge
    /// along the cover's own up, metres.</summary>
    static void ClosedView(
        BookGripEntry e,
        bool left,
        Vector3 pivot,
        float share,
        out float solid,
        out float fistOverBottom,
        out float facing
    )
    {
        // The driver poses the right-frame grip (the left point reflected at x = 0) and mirrors the result.
        var grip = left ? new Vector3(-pivot.X, pivot.Y, pivot.Z) : pivot;
        var rc = Quaternion.Inverse(
            GripMove.Orient(Quaternion.Identity, e.EdgeTube, e.EdgeForearm)
        );
        var pc = GripFrame.Forearm * 0.07f - UnityQuat.Rotate(rc, grip);
        if (left)
            GripMath.MirrorX(ref pc, ref rc);
        var fist = UnityQuat.Rotate(Quaternion.Inverse(rc), -pc);
        var anchor = left ? e.ClosedLeft : e.ClosedRight;
        var middle = anchor + (left ? e.OpenLeft : e.OpenRight);
        ItemFront.Turn(
            pc,
            rc,
            fist,
            pivot,
            middle,
            1f,
            new Vector3(-0.002f, 0f, -1f),
            ItemFront.EyePoint(left),
            ItemFront.MaxTilt,
            out _,
            out var turned
        );
        HoldGuard.TurnPart(pc, rc, turned, share, out var tp, out var tr);
        BookPoseHeldTests.NaturalHold(left, out var controller, out _, out var g);
        var rot = UnityQuat.Mul(g, tr);
        var pos = controller + UnityQuat.Rotate(g, tp);
        Vector3 W(float x, float y) => pos + UnityQuat.Rotate(rot, new Vector3(x, y, CoverZ));
        float h = e.TrayDrop;
        var bl = W(CoverX0, CoverYMid - h);
        var tl = W(CoverX0, CoverYMid + h);
        var trr = W(CoverX1, CoverYMid + h);
        var br = W(CoverX1, CoverYMid - h);
        solid = Triangle(bl, tl, trr) + Triangle(bl, trr, br);
        var up = UnityQuat.Rotate(rot, Vector3.UnitY);
        fistOverBottom = Vector3.Dot(controller - (bl + br) * 0.5f, up);
        facing = Vector3.Dot(
            UnityQuat.Rotate(rot, -Vector3.UnitZ),
            Vector3.Normalize(-(bl + trr) * 0.5f)
        );
    }

    static float Triangle(Vector3 a, Vector3 b, Vector3 c)
    {
        float la = a.Length(),
            lb = b.Length(),
            lc = c.Length();
        float num = Vector3.Dot(a, Vector3.Cross(b, c));
        float den =
            la * lb * lc + Vector3.Dot(a, b) * lc + Vector3.Dot(a, c) * lb + Vector3.Dot(b, c) * la;
        return MathF.Abs(2f * MathF.Atan2(num, den));
    }

    [Theory]
    [InlineData(false, 1f)]
    [InlineData(true, 1f)]
    [InlineData(false, 0.8f)]
    [InlineData(true, 0.8f)]
    public void ClosedGuidebook_AtTheNaturalHold_StandsAboveTheFist_AndFillsMoreOfTheView(
        bool left,
        float share
    )
    {
        var e = Guidebook();
        var anchor = left ? e.ClosedLeft : e.ClosedRight;
        // The hand at mid-edge (the first edge grip): the fist level with the cover's middle, half the cover below it.
        var mid = anchor + new Vector3(left ? BookGrip.EdgeInset : -BookGrip.EdgeInset, 0f, 0f);
        ClosedView(e, left, mid, share, out float midSolid, out _, out _);
        ClosedView(
            e,
            left,
            anchor + e.HandOffset(BookHold.Edge, left, 1f),
            share,
            out float solid,
            out float over,
            out float facing
        );
        // Low on its edge, as master's cover stood above the fist: the fist within the cover's lowest quarter.
        Assert.True(over >= 0f && over <= 0.5f * e.TrayDrop, $"the fist {over} m over the bottom");
        Assert.True(solid > midSolid * 1.1f, $"{solid} sr against {midSolid} sr at mid-edge");
        Assert.True(facing > 0.7f, $"the cover faces the eyes at {facing}");
    }

    [Fact]
    public void Guidebook_Edge_HoldsTheCoverLow_TheFistStillOnItsEdge()
    {
        var e = Guidebook();
        foreach (bool left in new[] { false, true })
        {
            var o = e.HandOffset(BookHold.Edge, left, 1f);
            float drop = -Vector3.Dot(o, Vector3.Normalize(e.V));
            // Below the cover's middle by more than half its half height, the fist (its half length along the edge)
            // still inside the cover's bottom corner.
            Assert.True(drop > 0.5f * e.TrayDrop, $"{drop}");
            Assert.True(drop + PageCover.FistHalfLength <= e.TrayDrop - 0.01f, $"{drop}");
            Assert.Equal(e.EdgeDrop, drop, 4);
        }
    }

    [Fact]
    public void BookOfBones_Edge_StaysAtMidHeight()
    {
        // Its read point, two-hand open and depths were measured there (vr.165, vr.598, book-grips.md).
        Assert.True(BookGrip.TryGet("BookOfBones", out var e));
        Assert.Equal(0f, e.EdgeDrop);
        TestUtil.Near(0f, e.HandOffset(BookHold.Edge, false, 0.75f).Y);
    }

    /// <summary><paramref name="e"/> with its <see cref="BookGripEntry.EdgeDrop"/> set to <paramref name="drop"/>,
    /// every other field copied: the same book held at another height on its edge.</summary>
    static BookGripEntry WithDrop(BookGripEntry e, float drop)
    {
        var twin = new BookGripEntry();
        foreach (var p in typeof(BookGripEntry).GetProperties())
        {
            if (p.SetMethod != null)
                p.SetValue(twin, p.GetValue(e));
        }
        typeof(BookGripEntry).GetProperty(nameof(BookGripEntry.EdgeDrop)).SetValue(twin, drop);
        return twin;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Guidebook_Drop_MovesTheHandDownTheEdge_NotTheOpenCentre(bool left)
    {
        // Against the same book held at mid-edge: the drop lowers the hand point along the cover's up by EdgeDrop and
        // nothing else, while the read point (the open centre, Middle = hand + OpenOffset) and the tray stay put.
        var e = Guidebook();
        var mid = WithDrop(e, 0f);
        var anchor = left ? e.ClosedLeft : e.ClosedRight;
        var low = anchor + e.HandOffset(BookHold.Edge, left, 1f);
        var high = anchor + mid.HandOffset(BookHold.Edge, left, 1f);
        TestUtil.Near(-e.EdgeDrop * Vector3.Normalize(e.V), low - high);
        Assert.True(e.EdgeDrop > 0.1f);
        TestUtil.Near(
            high + mid.OpenOffset(BookHold.Edge, left, 1f),
            low + e.OpenOffset(BookHold.Edge, left, 1f)
        );
        TestUtil.Near(
            mid.HandOffset(BookHold.Tray, left, 1f),
            e.HandOffset(BookHold.Tray, left, 1f)
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Guidebook_TrayChoice_StillTellsTheLoweredEdgeFromTheTray(bool left)
    {
        // The lowered edge point moved toward the tray: a hand on either point still takes that point, and a pickup
        // aimed at the edge keeps the edge (the tray lies past PickupOff from it).
        var e = Guidebook();
        var anchor = left ? e.ClosedLeft : e.ClosedRight;
        var edge = anchor + e.HandOffset(BookHold.Edge, left, 1f);
        var tray = e.ClosedTray + e.HandOffset(BookHold.Tray, left, 1f);
        Assert.True(
            Vector3.Distance(edge, tray) > BookGrip.PickupOff,
            $"{Vector3.Distance(edge, tray)}"
        );
        Assert.Equal(BookHold.Edge, BookGrip.Choose(edge, true, edge, tray, BookGrip.PickupOff));
        Assert.Equal(BookHold.Edge, BookGrip.Choose(edge, true, edge, tray));
        Assert.Equal(BookHold.Tray, BookGrip.Choose(tray, true, edge, tray, BookGrip.PickupOff));
        // Just past halfway from the edge to the tray, the tray wins; just short of it, the edge.
        var half = (edge + tray) * 0.5f;
        var toTray = Vector3.Normalize(tray - edge) * 0.01f;
        Assert.Equal(BookHold.Tray, BookGrip.Choose(half + toTray, true, edge, tray));
        Assert.Equal(BookHold.Edge, BookGrip.Choose(half - toTray, true, edge, tray));
    }
}
