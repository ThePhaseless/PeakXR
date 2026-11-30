namespace PeakXR.Core.Tests;

/// <summary>The pocket panel (#257): its rows and laser pick, its two poses, the take/put verdicts and which pointed
/// pack is open.</summary>
public class PackPanelTests
{
    const float T0 = 3000f;
    static readonly Vector3 Eye = new(0f, 1.6f, 0f);

    // ---- Layout ----

    [Fact]
    public void Size_IsRowsTallPlusPadding_AndAFixedNumberOfRowsWide()
    {
        var s = PackPanelLayout.Size(4, 0.02f);
        TestUtil.Near(PackPanelLayout.WidthRows * 0.02f, s.X);
        TestUtil.Near((4 + 2f * PackPanelLayout.PadRows) * 0.02f, s.Y);
    }

    [Fact]
    public void RowCentres_RunTopDown_OneRowApart_AroundTheMiddle()
    {
        var top = PackPanelLayout.RowCentre(0, 3, 0.02f);
        var mid = PackPanelLayout.RowCentre(1, 3, 0.02f);
        var bottom = PackPanelLayout.RowCentre(2, 3, 0.02f);
        TestUtil.Near(0.02f, top.Y);
        TestUtil.Near(0f, mid.Y);
        TestUtil.Near(-0.02f, bottom.Y);
        TestUtil.Near(0f, top.X);
    }

    [Fact]
    public void WheelDegrees_IsMastersBackpackWheel()
    {
        // UI.Wheels.WheelSize's default 0.3 m, drawn ViewDrawScale larger at ViewDistance: about 36.9 degrees.
        TestUtil.Near(
            ReadableText.Degrees(0.3f * WheelPlane.ViewDrawScale, WheelPlane.ViewDistance),
            PackPanelLayout.WheelDegrees,
            0.01f
        );
    }

    [Theory]
    [InlineData(0.3f)]
    [InlineData(0.45f)]
    [InlineData(2.2f)]
    public void RowHeight_PanelSpansTheWheel_TextAtLeastPromptDegrees(float d)
    {
        float row = PackPanelLayout.RowHeight(d, 1f);
        TestUtil.Near(
            PackPanelLayout.WheelDegrees,
            ReadableText.Degrees(PackPanelLayout.Size(1, row).X, d),
            1e-3f
        );
        Assert.True(
            ReadableText.Degrees(row * PackPanelLayout.EmFraction, d) >= ReadableText.PromptDegrees
        );
    }

    [Fact]
    public void RowHeight_GrowsWithTextScale_AndNeverShrinks()
    {
        float row = PackPanelLayout.RowHeight(1f, 1f);
        TestUtil.Near(1.5f * row, PackPanelLayout.RowHeight(1f, 1.5f), 1e-5f);
        TestUtil.Near(row, PackPanelLayout.RowHeight(1f, 0.5f), 1e-5f);
    }

    /// <summary>What a reader sees of a posed panel: every row's name em (taken at the row's centre, the farthest
    /// spot a row's text sits from the panel centre vertically) at least <see cref="ReadableText.PromptDegrees"/>
    /// from the eye, and the whole width at least the wheel's angle.</summary>
    static void AssertReads(Vector3 pos, Quaternion rot, int rows, float scale)
    {
        var size = PackPanelLayout.Size(rows, scale);
        float across = ReadableText.Degrees(size.X, Vector3.Distance(pos, Eye));
        Assert.True(across >= PackPanelLayout.WheelDegrees - 0.05f, $"{across} deg across");
        for (int r = 0; r < rows; r++)
        {
            var c = PackPanelLayout.RowCentre(r, rows, scale);
            // The name starts past the icon: its far end is up to half the panel out from the centre.
            foreach (float x in new[] { -0.5f, 0.5f })
            {
                var at = pos + UnityQuat.Rotate(rot, new Vector3(x * size.X, c.Y, 0f));
                float em = ReadableText.Degrees(
                    scale * PackPanelLayout.EmFraction,
                    Vector3.Distance(at, Eye)
                );
                Assert.True(em >= ReadableText.PromptDegrees, $"row {r}: {em} deg em");
            }
        }
    }

    /// <summary>A 3-row panel 1 m ahead of the origin, facing back at it (canvas +Z away from the eye).</summary>
    static int PickAt(float x, float y, int keep, out bool hit, out float distance) =>
        PackPanelLayout.Pick(
            Vector3.Zero,
            Vector3.Normalize(new Vector3(x, y, 1f)),
            new Vector3(0f, 0f, 1f),
            Quaternion.Identity,
            3,
            0.1f,
            keep,
            out hit,
            out distance
        );

    [Fact]
    public void Pick_FindsTheRowUnderTheRay()
    {
        Assert.Equal(0, PickAt(0f, 0.1f, -1, out bool hit, out float d));
        Assert.True(hit);
        TestUtil.Near(new Vector3(0f, 0.1f, 1f).Length(), d, 1e-4f);
        Assert.Equal(1, PickAt(0.2f, 0f, -1, out _, out _));
        Assert.Equal(2, PickAt(-0.3f, -0.1f, -1, out _, out _));
    }

    [Fact]
    public void Pick_RowEdges_AndTheKeepMargin()
    {
        // Rows split at y = +-0.05. Just under the edge is row 1.
        Assert.Equal(1, PickAt(0f, 0.045f, -1, out _, out _));
        Assert.Equal(0, PickAt(0f, 0.055f, -1, out _, out _));
        // Row 0 kept: within 10% of a row past its edge it holds; further it lets go.
        Assert.Equal(0, PickAt(0f, 0.045f, 0, out _, out _));
        Assert.Equal(1, PickAt(0f, 0.035f, 0, out _, out _));
        // A kept row that is not under the ray at all gives way.
        Assert.Equal(2, PickAt(0f, -0.1f, 0, out _, out _));
    }

    [Fact]
    public void Pick_ThePaddingIsOnThePanelButOnNoRow()
    {
        // Top padding: 0.15 to 0.175.
        Assert.Equal(-1, PickAt(0f, 0.16f, -1, out bool hit, out _));
        Assert.True(hit);
    }

    [Fact]
    public void Pick_MissesBesideAndBehind()
    {
        // Half width is 0.35.
        Assert.Equal(-1, PickAt(0.4f, 0f, -1, out bool hit, out _));
        Assert.False(hit);
        // The panel behind the hand.
        int row = PackPanelLayout.Pick(
            Vector3.Zero,
            new Vector3(0f, 0f, -1f),
            new Vector3(0f, 0f, 1f),
            Quaternion.Identity,
            3,
            0.1f,
            -1,
            out hit,
            out _
        );
        Assert.Equal(-1, row);
        Assert.False(hit);
        // Along the panel's plane.
        row = PackPanelLayout.Pick(
            Vector3.Zero,
            Vector3.UnitX,
            new Vector3(0f, 0f, 1f),
            Quaternion.Identity,
            3,
            0.1f,
            -1,
            out hit,
            out _
        );
        Assert.Equal(-1, row);
        Assert.False(hit);
    }

    [Fact]
    public void Pick_FollowsThePanelsRotation()
    {
        // The panel 1 m to the right, facing back at the origin.
        var centre = new Vector3(1f, 0f, 0f);
        var rot = UnityQuat.LookRotation(centre, Vector3.UnitY);
        Assert.Equal(
            0,
            PackPanelLayout.Pick(
                Vector3.Zero,
                Vector3.Normalize(new Vector3(1f, 0.1f, 0f)),
                centre,
                rot,
                3,
                0.1f,
                -1,
                out bool hit,
                out _
            )
        );
        Assert.True(hit);
    }

    // ---- Poses ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Held_SitsAboveTheHand_TowardTheFreeSide_FacingTheEyes(bool left)
    {
        var hand = Eye + new Vector3(0f, -0.5f, 0.4f);
        PackPanelPose.Held(
            hand,
            Eye,
            Vector3.UnitZ,
            left,
            4,
            1f,
            out var pos,
            out var rot,
            out float scale
        );
        var size = PackPanelLayout.Size(4, scale);
        // Lower edge clear of the hand.
        Assert.True(pos.Y - size.Y / 2f >= hand.Y + BookPose.HandClearance - 1e-4f);
        // The left hand's panel extends right (+X), the right hand's left.
        Assert.True(left ? pos.X > hand.X : pos.X < hand.X, pos.ToString());
        // Facing: canvas +Z points from the eye through the panel.
        var forward = UnityQuat.Rotate(rot, Vector3.UnitZ);
        Assert.True(Vector3.Dot(forward, Vector3.Normalize(pos - Eye)) > 0.999f);
        AssertReads(pos, rot, 4, scale);
    }

    [Theory]
    [InlineData(1, 0f, -0.5f, 0.4f)]
    [InlineData(5, 0f, -0.5f, 0.4f)]
    [InlineData(5, 0.05f, -0.2f, 0.05f)]
    [InlineData(3, -0.2f, -0.7f, 0.3f)]
    [InlineData(5, 0.3f, -0.1f, 0.6f)]
    public void Held_ReadsAndSpansTheWheel_AnyRowsAndHand(int rows, float x, float y, float z)
    {
        var hand = Eye + new Vector3(x, y, z);
        foreach (bool left in new[] { true, false })
        {
            PackPanelPose.Held(
                hand,
                Eye,
                Vector3.UnitZ,
                left,
                rows,
                1f,
                out var pos,
                out var rot,
                out float scale
            );
            AssertReads(pos, rot, rows, scale);
        }
    }

    [Fact]
    public void Held_AHandAtTheChin_StillReads()
    {
        var hand = Eye + new Vector3(0.05f, -0.2f, 0.05f);
        PackPanelPose.Held(hand, Eye, Vector3.UnitZ, false, 3, 1f, out var pos, out _, out _);
        var flat = new Vector2(pos.X - Eye.X, pos.Z - Eye.Z);
        Assert.True(flat.Length() >= BookPose.MinReach - 1e-4f);
    }

    // vr.588: the free hand's item at rest, drawn 0.16 m about its centre, read 6 degrees into the carried panel.
    static readonly Vector3 Carrying = Eye + new Vector3(-0.15f, -0.5f, 0.4f);
    static readonly Vector3 ItemAt = Eye + new Vector3(0.12f, -0.4f, 0.45f);
    const float ItemRadius = 0.16f;

    /// <summary>Degrees above the eye's horizon.</summary>
    static float Elevation(Vector3 p)
    {
        var to = p - Eye;
        return MathF.Atan2(to.Y, MathF.Sqrt(to.X * to.X + to.Z * to.Z)) * 180f / MathF.PI;
    }

    /// <summary>The middle of the panel's lower edge, as posed.</summary>
    static Vector3 LowerEdge(Vector3 pos, Quaternion rot, int rows, float scale) =>
        pos + UnityQuat.Rotate(rot, new Vector3(0f, -PackPanelLayout.Size(rows, scale).Y / 2f, 0f));

    // A panel 0.5 m ahead and 0.3 m down, 0.2 m half wide: about 22 degrees either side.
    static readonly Vector3 PanelAhead = Eye + new Vector3(0f, -0.3f, 0.5f);
    const float PanelHalfWidth = 0.2f;

    [Fact]
    public void ItemFloor_IsTheItemsDrawnTopPlusTheMargin()
    {
        var centre = Eye + new Vector3(0f, 0f, 1f);
        float floor = PackPanelPose.ItemFloor(Eye, centre, 0.1f, PanelAhead, PanelHalfWidth);
        TestUtil.Near(MathF.Asin(0.1f) * 180f / MathF.PI + PackPanelPose.ItemMarginDegrees, floor);
    }

    [Theory]
    [InlineData(60f)]
    [InlineData(-60f)]
    [InlineData(180f)]
    public void ItemFloor_AnItemOffToTheSideOfThePanel_LiftsNothing(float azimuth)
    {
        float a = azimuth * MathF.PI / 180f;
        var centre = Eye + new Vector3(MathF.Sin(a) * 0.6f, -0.3f, MathF.Cos(a) * 0.6f);
        Assert.True(
            float.IsNegativeInfinity(
                PackPanelPose.ItemFloor(Eye, centre, 0.1f, PanelAhead, PanelHalfWidth)
            )
        );
    }

    [Fact]
    public void ItemFloor_AnItemOverlappingAtTheEdge_StillLifts()
    {
        // Centre 30 degrees out, its 10-degree radius reaching into the panel's 22.
        float a = 30f * MathF.PI / 180f;
        var centre = Eye + new Vector3(MathF.Sin(a) * 0.6f, -0.3f, MathF.Cos(a) * 0.6f);
        float r = MathF.Sin(10f * MathF.PI / 180f) * Vector3.Distance(centre, Eye);
        Assert.True(
            float.IsFinite(PackPanelPose.ItemFloor(Eye, centre, r, PanelAhead, PanelHalfWidth))
        );
    }

    [Fact]
    public void ItemFloor_AnItemAtTheFace_LiftsNothing()
    {
        // At the mouth (eaten, drunk): nearer than a book ever comes, filling the view whatever the panel does.
        var centre = Eye + new Vector3(0f, -0.1f, 0.15f);
        Assert.True(
            float.IsNegativeInfinity(
                PackPanelPose.ItemFloor(Eye, centre, ItemRadius, PanelAhead, PanelHalfWidth)
            )
        );
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Held_LiftsItsLowerEdgeOverTheFreeHandsItem_ByTheMargin(bool left)
    {
        PackPanelPose.Held(
            Carrying,
            Eye,
            Vector3.UnitZ,
            left,
            4,
            1f,
            out var p0,
            out var r0,
            out float s0
        );
        // The item under the panel, on whichever side it hangs.
        var item = new Vector3(p0.X, ItemAt.Y, ItemAt.Z);
        float floor = PackPanelPose.ItemFloor(
            Eye,
            item,
            ItemRadius,
            p0,
            PackPanelLayout.Size(4, s0).X / 2f
        );
        // The case the rule is for: unlifted, the panel's lower edge lies below the item's top.
        Assert.True(Elevation(LowerEdge(p0, r0, 4, s0)) < floor - 2f);
        PackPanelPose.Held(
            Carrying,
            Eye,
            Vector3.UnitZ,
            left,
            4,
            1f,
            out var pos,
            out var rot,
            out float scale,
            floor
        );
        float edge = Elevation(LowerEdge(pos, rot, 4, scale));
        Assert.InRange(edge, floor - 0.05f, floor + 0.1f);
        // Still facing the eyes, and as readable.
        var forward = UnityQuat.Rotate(rot, Vector3.UnitZ);
        Assert.True(Vector3.Dot(forward, Vector3.Normalize(pos - Eye)) > 0.999f);
        AssertReads(pos, rot, 4, scale);
    }

    [Fact]
    public void Held_AnItemBelowThePanel_LeavesItWhereItWas()
    {
        PackPanelPose.Held(
            Carrying,
            Eye,
            Vector3.UnitZ,
            true,
            4,
            1f,
            out var p0,
            out var r0,
            out float s0
        );
        float floor = PackPanelPose.ItemFloor(
            Eye,
            new Vector3(p0.X, Eye.Y - 1.2f, p0.Z),
            0.05f,
            p0,
            PackPanelLayout.Size(4, s0).X / 2f
        );
        Assert.True(float.IsFinite(floor));
        PackPanelPose.Held(
            Carrying,
            Eye,
            Vector3.UnitZ,
            true,
            4,
            1f,
            out var pos,
            out var rot,
            out _,
            floor
        );
        TestUtil.Near(0f, Vector3.Distance(p0, pos), 1e-5f);
        TestUtil.Near(0f, Quaternion.Dot(r0, rot) - 1f, 1e-5f);
    }

    [Fact]
    public void Held_AFloorOverhead_KeepsThePanelInView()
    {
        // An item held high over the panel: its top far above the eye line.
        const float floor = 60f;
        PackPanelPose.Held(
            Carrying,
            Eye,
            Vector3.UnitZ,
            false,
            4,
            1f,
            out var pos,
            out var rot,
            out float scale,
            floor
        );
        Assert.True(float.IsFinite(pos.X) && float.IsFinite(pos.Y) && float.IsFinite(pos.Z));
        float edge = Elevation(LowerEdge(pos, rot, 4, scale));
        Assert.InRange(
            edge,
            PackPanelPose.HighestFloorDegrees - 0.05f,
            PackPanelPose.HighestFloorDegrees + 0.1f
        );
        AssertReads(pos, rot, 4, scale);
    }

    [Theory]
    [InlineData(0.5f)]
    [InlineData(2f)]
    [InlineData(2.2f)]
    public void AtPack_ReadsAndSpansTheWheel_AtAnyDistance(float far)
    {
        var top = new Vector3(0f, 0.6f, far);
        PackPanelPose.AtPack(top, Eye, 4, 1f, out var pos, out var rot, out float scale);
        AssertReads(pos, rot, 4, scale);
        foreach (int rows in new[] { 1, 5 })
        {
            PackPanelPose.AtPack(top, Eye, rows, 1f, out var p, out var r, out float s);
            AssertReads(p, r, rows, s);
        }
        // Above the pack's top, pulled toward the eye.
        var size = PackPanelLayout.Size(4, scale);
        Assert.True(pos.Y - size.Y / 2f >= top.Y + PackPanelPose.TopGap - 1e-4f);
        TestUtil.Near(far - PackPanelPose.TowardEye, pos.Z, 1e-4f);
        var forward = UnityQuat.Rotate(rot, Vector3.UnitZ);
        Assert.True(Vector3.Dot(forward, Vector3.Normalize(pos - Eye)) > 0.999f);
    }

    [Fact]
    public void AtPack_TextScaleGrowsTheRows()
    {
        var top = new Vector3(0f, 0.6f, 1.5f);
        PackPanelPose.AtPack(top, Eye, 4, 1.5f, out var pos, out _, out float scale);
        TestUtil.Near(
            1.5f * PackPanelLayout.RowHeight(Vector3.Distance(pos, Eye), 1f),
            scale,
            1e-4f
        );
    }

    // ---- Rules ----

    [Fact]
    public void Put_AnEmptyPocket_TakesTheItem() =>
        Assert.Equal(
            DenyReason.None,
            PackPanelRules.Put(false, DenyReason.TooSoon, true, true, 1, pocketFilled: false)
        );

    [Fact]
    public void Put_TheVerdictOrder()
    {
        // The switch gate first.
        Assert.Equal(
            DenyReason.TooSoon,
            PackPanelRules.Put(true, DenyReason.TooSoon, false, false, -1, true, fromBehind: false)
        );
        // A friend's pack from the front.
        Assert.Equal(
            DenyReason.WrongAngle,
            PackPanelRules.Put(false, DenyReason.TooSoon, false, true, -1, true, fromBehind: false)
        );
        // An item the wheel refuses, or no selected slot.
        Assert.Equal(
            DenyReason.CantHolster,
            PackPanelRules.Put(false, DenyReason.TooSoon, false, true, -1, true)
        );
        Assert.Equal(
            DenyReason.CantHolster,
            PackPanelRules.Put(false, DenyReason.TooSoon, true, false, -1, true)
        );
        // No pocket free at all: the pack is full, whichever row.
        Assert.Equal(
            DenyReason.PackFull,
            PackPanelRules.Put(false, DenyReason.TooSoon, true, true, -1, true)
        );
        // This pocket is filled, another is free.
        Assert.Equal(
            DenyReason.PocketFull,
            PackPanelRules.Put(false, DenyReason.TooSoon, true, true, 2, true)
        );
    }

    [Fact]
    public void Fuel_NeedsOnlyAHeldItemInASelectedSlot()
    {
        Assert.Equal(DenyReason.None, PackPanelRules.Fuel(true, true));
        Assert.Equal(DenyReason.CantHolster, PackPanelRules.Fuel(true, false));
        Assert.Equal(DenyReason.CantHolster, PackPanelRules.Fuel(false, true));
    }

    [Fact]
    public void Take_AFreeRoom_TakesTheItem() =>
        Assert.Equal(
            DenyReason.None,
            PackPanelRules.Take(false, DenyReason.TooSoon, false, true, false, true, true, false)
        );

    [Fact]
    public void Take_TheVerdictOrder()
    {
        Assert.Equal(
            DenyReason.CantSwitch,
            PackPanelRules.Take(true, DenyReason.CantSwitch, true, false, true, false, false, true)
        );
        // A non-pocketable item while climbing.
        Assert.Equal(
            DenyReason.NotWhileClimbing,
            PackPanelRules.Take(false, DenyReason.CantSwitch, true, false, true, false, false, true)
        );
        Assert.Equal(
            DenyReason.None,
            PackPanelRules.Take(false, DenyReason.CantSwitch, true, true, false, true, true, false)
        );
        // The other hand holds an item and no hotbar pocket is free.
        Assert.Equal(
            DenyReason.PocketsFull,
            PackPanelRules.Take(false, DenyReason.CantSwitch, false, true, true, false, true, true)
        );
        // An empty other hand takes it into slot 250 when the hotbar is full.
        Assert.Equal(
            DenyReason.None,
            PackPanelRules.Take(
                false,
                DenyReason.CantSwitch,
                false,
                true,
                false,
                false,
                true,
                false
            )
        );
        // Nowhere at all.
        Assert.Equal(
            DenyReason.PocketsFull,
            PackPanelRules.Take(false, DenyReason.CantSwitch, false, true, false, true, false, true)
        );
        // A pointed pack's item not spawned yet, or the equip cooldown.
        Assert.Equal(
            DenyReason.TooSoon,
            PackPanelRules.Take(false, DenyReason.CantSwitch, false, true, false, true, true, true)
        );
    }

    [Fact]
    public void FreePocket_IsTheFirstEmptyOfTheUsedPockets()
    {
        Assert.Equal(1, PackPanelRules.FreePocket(new[] { true, false, false }, 3));
        Assert.Equal(-1, PackPanelRules.FreePocket(new[] { true, true, true }, 3));
        // A fanny pack uses 2 of the data's 4 slots.
        Assert.Equal(-1, PackPanelRules.FreePocket(new[] { true, true, false, false }, 2));
        Assert.Equal(-1, PackPanelRules.FreePocket(new[] { true }, 4));
        Assert.Equal(-1, PackPanelRules.FreePocket(Array.Empty<bool>(), 4));
    }

    // ---- Focus ----

    static FocusHand Points(int pack, float distance = 1.5f, bool allowed = true) =>
        new(pack, distance, allowed, onPanel: false);

    static readonly FocusHand OnPanel = new(-1, 0f, false, onPanel: true);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Focus_OpensAPackPointedAtInReach_ForThatHand(bool left)
    {
        var f = new PackPanelFocus();
        Assert.Equal(-1, f.Open);
        var p = Points(7);
        f.Step(left ? p : FocusHand.None, left ? FocusHand.None : p, 1.5f, true, T0);
        Assert.Equal(7, f.Open);
        Assert.Equal(left ? 0 : 1, f.Owner);
    }

    [Fact]
    public void Focus_PackId0_IsAPack_AndNoneIsNot()
    {
        var f = new PackPanelFocus();
        f.Step(FocusHand.None, FocusHand.None, 0f, true, T0);
        Assert.Equal(-1, f.Open);
        f.Step(Points(0), FocusHand.None, 1f, true, T0);
        Assert.Equal(0, f.Open);
    }

    [Fact]
    public void Focus_OutOfReachOrNotAllowed_OpensNothing()
    {
        var f = new PackPanelFocus();
        f.Step(Points(3, 2.1f), FocusHand.None, 2.1f, true, T0);
        Assert.Equal(-1, f.Open);
        f.Step(Points(3, 1f, allowed: false), FocusHand.None, 1f, true, T0);
        Assert.Equal(-1, f.Open);
    }

    [Fact]
    public void Focus_ReachHysteresis_OpensAt2_ClosesPast2_2()
    {
        var f = new PackPanelFocus();
        f.Step(Points(3, 2f), FocusHand.None, 2f, true, T0);
        Assert.Equal(3, f.Open);
        f.Step(Points(3, 2.15f), FocusHand.None, 2.15f, true, T0 + 0.1f);
        Assert.Equal(3, f.Open);
        f.Step(Points(3, 2.25f), FocusHand.None, 2.25f, true, T0 + 0.2f);
        Assert.Equal(-1, f.Open);
        Assert.Equal(-1, f.Owner);
    }

    [Fact]
    public void Focus_StaysForTheGrace_AfterTheRayLeaves()
    {
        var f = new PackPanelFocus();
        f.Step(Points(3), FocusHand.None, 1.5f, true, T0);
        f.Step(FocusHand.None, FocusHand.None, 1.5f, true, T0 + 0.2f);
        Assert.Equal(3, f.Open);
        f.Step(FocusHand.None, FocusHand.None, 1.5f, true, T0 + 0.2f + ReachOut.Grace + 0.01f);
        Assert.Equal(-1, f.Open);
    }

    [Fact]
    public void Focus_TheOwnersRayOnThePanel_KeepsItOpen()
    {
        var f = new PackPanelFocus();
        f.Step(Points(3), FocusHand.None, 1.5f, true, T0);
        Assert.Equal(0, f.Owner);
        for (float t = 0.1f; t < 2f; t += 0.1f)
            f.Step(OnPanel, FocusHand.None, 1.5f, true, T0 + t);
        Assert.Equal(3, f.Open);
        Assert.Equal(0, f.Owner);
        // Both on it: the owner stays.
        f.Step(OnPanel, OnPanel, 1.5f, true, T0 + 2f);
        Assert.Equal(0, f.Owner);
    }

    [Fact]
    public void Focus_AnotherHandsRayOnThePanel_DoesNotKeepItOpen()
    {
        // The panel spans the wheel's 36.9 degrees: any ray crossing it would hold the pack open and a neighbour off.
        var f = new PackPanelFocus();
        f.Step(Points(3), FocusHand.None, 1.5f, true, T0);
        f.Step(FocusHand.None, OnPanel, 1.5f, true, T0 + 0.1f);
        Assert.Equal(3, f.Open);
        Assert.False(f.Holding(1));
        f.Step(FocusHand.None, OnPanel, 1.5f, true, T0 + 0.2f + ReachOut.Grace);
        Assert.Equal(-1, f.Open);
    }

    [Fact]
    public void Focus_AnOwnerWithItsRayOnThePanel_KeepsIt_WhenTheOtherHandArmsAndLapses()
    {
        // The left laser on a row; the resting right hand arms on the pack and lets it go: the panel stays the left's.
        var f = new PackPanelFocus();
        f.Step(Points(3), FocusHand.None, 1.5f, true, T0);
        f.Step(OnPanel, FocusHand.None, 1.5f, true, T0 + 0.1f);
        f.Step(OnPanel, Points(3), 1.5f, true, T0 + 0.2f);
        Assert.Equal(0, f.Owner);
        for (float t = 0.3f; t < 2f; t += 0.1f)
            f.Step(OnPanel, FocusHand.None, 1.5f, true, T0 + t);
        Assert.Equal(3, f.Open);
        Assert.Equal(0, f.Owner);
    }

    [Fact]
    public void Focus_Holding_IsEveryHandThatHoldsTheOpenPack()
    {
        // The reach-out yields for each of them, not the owner alone (#257).
        var f = new PackPanelFocus();
        Assert.False(f.Holding(0));
        Assert.False(f.Holding(1));
        f.Step(FocusHand.None, Points(5), 1.5f, true, T0);
        Assert.False(f.Holding(0));
        Assert.True(f.Holding(1));
        f.Step(Points(5), Points(5), 1.5f, true, T0 + 0.1f);
        Assert.Equal(0, f.Owner);
        Assert.True(f.Holding(0));
        Assert.True(f.Holding(1));
        // The owner's ray on the panel holds; the other's does not.
        f.Step(OnPanel, OnPanel, 1.5f, true, T0 + 0.2f);
        Assert.True(f.Holding(0));
        Assert.False(f.Holding(1));
        f.Reset();
        Assert.False(f.Holding(0));
    }

    [Fact]
    public void Focus_TheNewestHandToArmOnTheOpenPack_OwnsIt()
    {
        // vr.284: the resting right hand opened pack 5 and kept it armed; the left hand pointing at it took nothing.
        var f = new PackPanelFocus();
        f.Step(FocusHand.None, Points(5), 1.5f, true, T0);
        f.Step(FocusHand.None, Points(5), 1.5f, true, T0 + 0.1f);
        Assert.Equal(1, f.Owner);
        f.Step(Points(5), Points(5), 1.5f, true, T0 + 0.2f);
        Assert.Equal(5, f.Open);
        Assert.Equal(0, f.Owner);
        // Both still armed: the owner stays.
        f.Step(Points(5), Points(5), 1.5f, true, T0 + 0.3f);
        Assert.Equal(0, f.Owner);
        // The right hand arms again after leaving: it takes the panel back.
        f.Step(Points(5), FocusHand.None, 1.5f, true, T0 + 0.4f);
        f.Step(Points(5), Points(5), 1.5f, true, T0 + 0.5f);
        Assert.Equal(1, f.Owner);
    }

    [Fact]
    public void Focus_APackGoneOrTurnedAway_Closes()
    {
        var f = new PackPanelFocus();
        f.Step(Points(3), FocusHand.None, 1.5f, true, T0);
        f.Step(Points(3), FocusHand.None, 1.5f, false, T0 + 0.1f);
        Assert.Equal(-1, f.Open);
    }

    [Fact]
    public void Focus_AnotherPackPointedAt_TakesOverOnceTheOpenOneHasNoRay()
    {
        var f = new PackPanelFocus();
        f.Step(Points(3), FocusHand.None, 1.5f, true, T0);
        // The right hand points at pack 5 while the left still holds 3: 3 stays.
        f.Step(Points(3), Points(5), 1.5f, true, T0 + 0.1f);
        Assert.Equal(3, f.Open);
        // Nothing on 3 any more: 5 opens at once, without waiting out the grace.
        f.Step(FocusHand.None, Points(5), 1.5f, true, T0 + 0.2f);
        Assert.Equal(5, f.Open);
        Assert.Equal(1, f.Owner);
    }

    [Fact]
    public void Focus_Reset_ClosesIt()
    {
        var f = new PackPanelFocus();
        f.Step(Points(3), FocusHand.None, 1.5f, true, T0);
        f.Reset();
        Assert.Equal(-1, f.Open);
        Assert.Equal(-1, f.Owner);
    }
}
