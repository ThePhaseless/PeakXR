namespace PeakXR.Core.Tests;

/// <summary>The backpack wheel in VR (#257): its size and laser pick, its two poses, the take/put/wear verdicts and
/// which pointed pack is open.</summary>
public class PackPanelTests
{
    const float T0 = 3000f;
    static readonly Vector3 Eye = new(0f, 1.6f, 0f);

    // ---- Wheel layout ----

    [Fact]
    public void Wheel_WheelDegrees_IsMastersBackpackWheel() =>
        TestUtil.Near(
            ReadableText.Degrees(0.3f * WheelPlane.ViewDrawScale, WheelPlane.ViewDistance),
            PackWheelLayout.WheelDegrees,
            0.01f
        );

    [Theory]
    [InlineData(0.3f)]
    [InlineData(0.45f)]
    [InlineData(1f)]
    [InlineData(2f)]
    public void Wheel_Diameter_SpansTheWheel(float d) =>
        TestUtil.Near(
            PackWheelLayout.WheelDegrees,
            ReadableText.Degrees(PackWheelLayout.Diameter(d, 1f), d),
            1e-3f
        );

    // The in-game judge (vr.589) reads the constant, so only this fact catches a change to it.
    [Fact]
    public void Pose_PackFraction_PinsTheWheelsPlaceAlongTheArm() =>
        Assert.Equal(0.55f, PackPanelPose.PackFraction);

    [Fact]
    public void Wheel_Diameter_GrowsWithTextScale_AndNeverShrinks()
    {
        float d = PackWheelLayout.Diameter(1f, 1f);
        TestUtil.Near(1.5f * d, PackWheelLayout.Diameter(1f, 1.5f), 1e-5f);
        TestUtil.Near(ReadableText.Scale(1.5f) * d, PackWheelLayout.Diameter(1f, 1.5f), 1e-5f);
        TestUtil.Near(d, PackWheelLayout.Diameter(1f, 0.5f), 1e-5f);
    }

    [Theory]
    [InlineData(819f, 0.5f)]
    [InlineData(819f, 2f)]
    [InlineData(300f, 1f)]
    public void Wheel_TextFloor_ReadsAtThePromptSizePlusAMargin(float units, float distance)
    {
        // A wheel units across spanning WheelDegrees: text TextFloor(units) units tall, seen at its centre.
        float meters = PackWheelLayout.Diameter(distance, 1f);
        float text = PackWheelLayout.TextFloor(units) / units * meters;
        Assert.True(
            ReadableText.Degrees(text, distance) >= 1.1f * ReadableText.PromptDegrees - 1e-3f,
            $"{ReadableText.Degrees(text, distance)} deg"
        );
    }

    [Fact]
    public void Wheel_TextFloor_ForTheGamesRing_IsAbout47()
    {
        // The game's ring: about 491.4 px drawn at the text's 0.6 scale, so 819 text units across.
        TestUtil.Near(47.2f, PackWheelLayout.TextFloor(491.4f / 0.6f), 0.2f);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(45f)]
    [InlineData(-90f)]
    [InlineData(203.5f)]
    public void Wheel_SliceCentre_LiesOnTheDrawnWedge(float up)
    {
        const float d = 0.4f;
        var c = PackWheelLayout.SliceCentre(up, d);
        // Back into the slice's own frame (its up on +Y).
        float a = -up * MathF.PI / 180f;
        float x = c.X * MathF.Cos(a) - c.Y * MathF.Sin(a);
        float y = c.X * MathF.Sin(a) + c.Y * MathF.Cos(a);
        Assert.True(WheelSegment.Contains(x, y, d / (2f * WheelSegment.OuterFraction)));
        TestUtil.Near(WheelSegment.MidFraction / (2f * WheelSegment.OuterFraction) * d, c.Length());
        float at = (up + WheelSegment.MidDegrees) * MathF.PI / 180f;
        TestUtil.Near(-MathF.Sin(at) * c.Length(), c.X);
        TestUtil.Near(MathF.Cos(at) * c.Length(), c.Y);
    }

    const float WheelD = 0.4f;

    // The game's backpack wheel: segments 45 degrees apart, the first one's up turned past -180 to test the wrap.
    static readonly float[] Ups = { -157.5f, -112.5f, -67.5f, -22.5f, 22.5f, 67.5f };

    /// <summary>A ray from the origin at the wheel's local (x, y), the wheel 1 m ahead facing back at it.</summary>
    static int WheelAt(float x, float y, int keep, out bool hit, out float distance) =>
        PackWheelLayout.Pick(
            Vector3.Zero,
            Vector3.Normalize(new Vector3(x, y, 1f)),
            new Vector3(0f, 0f, 1f),
            Quaternion.Identity,
            WheelD,
            Ups,
            keep,
            out hit,
            out distance
        );

    /// <summary>The wheel point at <paramref name="radius"/> (in diameters) and <paramref name="degrees"/> CCW from +Y.</summary>
    static Vector2 Polar(float radius, float degrees)
    {
        float a = degrees * MathF.PI / 180f;
        return new Vector2(-MathF.Sin(a), MathF.Cos(a)) * radius * WheelD;
    }

    static int WheelAt(Vector2 p, int keep, out bool hit) =>
        WheelAt(p.X, p.Y, keep, out hit, out _);

    [Fact]
    public void WheelPick_EachSliceCentre_IsItsRow()
    {
        for (int i = 0; i < Ups.Length; i++)
        {
            var c = PackWheelLayout.SliceCentre(Ups[i], WheelD);
            Assert.Equal(i, WheelAt(c, -1, out bool hit));
            Assert.True(hit);
            // Whatever row was kept elsewhere.
            Assert.Equal(i, WheelAt(c, (i + 3) % Ups.Length, out _));
        }
    }

    [Fact]
    public void WheelPick_Distance_IsMetresAlongTheRay()
    {
        var c = PackWheelLayout.SliceCentre(Ups[2], WheelD);
        WheelAt(c.X, c.Y, -1, out bool hit, out float d);
        Assert.True(hit);
        TestUtil.Near(new Vector3(c.X, c.Y, 1f).Length(), d, 1e-4f);
    }

    [Fact]
    public void WheelPick_TheHole_IsOnTheWheelButOnNoSlice()
    {
        Assert.Equal(-1, WheelAt(0f, 0f, -1, out bool hit, out _));
        Assert.True(hit);
        Assert.Equal(-1, WheelAt(Polar(0.1f, Ups[1] + 20f), -1, out hit));
        Assert.True(hit);
    }

    [Fact]
    public void WheelPick_AGap_IsNoSlice_ButTheKeptOneHoldsWithinKeepDegrees()
    {
        float mid = (PackWheelLayout.InnerRadius + PackWheelLayout.OuterRadius) * 0.5f;
        // Past slice 4's end, short of slice 5's start.
        var gap = Polar(mid, Ups[4] + WheelSegment.EndDegrees + 1.5f);
        Assert.Equal(-1, WheelAt(gap, -1, out bool hit));
        Assert.True(hit);
        Assert.Equal(4, WheelAt(gap, 4, out _));
        // Before slice 5's start, from the other side.
        Assert.Equal(5, WheelAt(Polar(mid, Ups[5] + WheelSegment.StartDegrees - 1.5f), 5, out _));
        // The first slice's start wraps across -180.
        Assert.Equal(0, WheelAt(Polar(mid, Ups[0] + WheelSegment.StartDegrees - 1.5f), 0, out _));
        // Past the keep, it lets go.
        float past = Ups[4] + WheelSegment.EndDegrees + PackWheelLayout.KeepDegrees + 0.3f;
        Assert.Equal(-1, WheelAt(Polar(mid, past), 4, out _));
        // A kept slice that is nowhere near gives way to the one under the ray.
        Assert.Equal(1, WheelAt(PackWheelLayout.SliceCentre(Ups[1], WheelD), 4, out _));
    }

    [Fact]
    public void WheelPick_TheKeptSlice_HoldsInwardIntoTheHole_ByKeepRadius()
    {
        float on = Ups[3] + WheelSegment.MidDegrees;
        float inner = PackWheelLayout.InnerRadius;
        Assert.Equal(-1, WheelAt(Polar(inner - 0.04f, on), -1, out _));
        Assert.Equal(3, WheelAt(Polar(inner - 0.04f, on), 3, out _));
        Assert.Equal(-1, WheelAt(Polar(inner - 0.06f, on), 3, out bool hit));
        Assert.True(hit);
    }

    [Fact]
    public void WheelPick_PastTheRim_IsOffTheWheel_EvenKept()
    {
        float on = Ups[3] + WheelSegment.MidDegrees;
        Assert.Equal(3, WheelAt(Polar(0.49f, on), -1, out bool hit));
        Assert.True(hit);
        Assert.Equal(-1, WheelAt(Polar(0.52f, on), 3, out hit));
        Assert.False(hit);
        Assert.Equal(-1, WheelAt(Polar(0.52f, on), -1, out hit));
        Assert.False(hit);
    }

    [Fact]
    public void WheelPick_FromBehindOrAlongThePlane_IsNoHit()
    {
        foreach (var dir in new[] { new Vector3(0f, 0f, -1f), Vector3.UnitX })
        {
            int row = PackWheelLayout.Pick(
                Vector3.Zero,
                dir,
                new Vector3(0f, 0f, 1f),
                Quaternion.Identity,
                WheelD,
                Ups,
                0,
                out bool hit,
                out _
            );
            Assert.Equal(-1, row);
            Assert.False(hit);
        }
    }

    [Fact]
    public void WheelPick_FollowsTheWheelsRotation()
    {
        // The wheel 1 m to the right, facing back at the origin.
        var centre = new Vector3(1f, 0f, 0f);
        var rot = UnityQuat.LookRotation(centre, Vector3.UnitY);
        var c = PackWheelLayout.SliceCentre(Ups[4], WheelD);
        var at = centre + UnityQuat.Rotate(rot, new Vector3(c.X, c.Y, 0f));
        Assert.Equal(
            4,
            PackWheelLayout.Pick(
                Vector3.Zero,
                Vector3.Normalize(at),
                centre,
                rot,
                WheelD,
                Ups,
                -1,
                out bool hit,
                out _
            )
        );
        Assert.True(hit);
    }

    // ---- Poses ----

    /// <summary>What a reader sees of a posed wheel: the whole width at least the wheel's angle, and the centre text at
    /// its floor (<see cref="PackWheelLayout.TextFloor"/>) at least the prompt size plus its margin.</summary>
    static void AssertReads(Vector3 pos, float diameter)
    {
        float distance = Vector3.Distance(pos, Eye);
        float across = ReadableText.Degrees(diameter, distance);
        Assert.True(across >= PackWheelLayout.WheelDegrees - 0.05f, $"{across} deg across");
        const float units = 819f;
        float text = ReadableText.Degrees(
            PackWheelLayout.TextFloor(units) / units * diameter,
            distance
        );
        Assert.True(text >= 1.1f * ReadableText.PromptDegrees - 1e-3f, $"{text} deg text");
    }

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
            1f,
            out var pos,
            out var rot,
            out float d
        );
        // Lower edge clear of the hand.
        Assert.True(pos.Y - d / 2f >= hand.Y + BookPose.HandClearance - 1e-4f);
        // The left hand's wheel extends right (+X), the right hand's left.
        Assert.True(left ? pos.X > hand.X : pos.X < hand.X, pos.ToString());
        // Facing: canvas +Z points from the eye through the wheel.
        var forward = UnityQuat.Rotate(rot, Vector3.UnitZ);
        Assert.True(Vector3.Dot(forward, Vector3.Normalize(pos - Eye)) > 0.999f);
        AssertReads(pos, d);
    }

    [Theory]
    [InlineData(0f, -0.5f, 0.4f)]
    [InlineData(0.05f, -0.2f, 0.05f)]
    [InlineData(-0.2f, -0.7f, 0.3f)]
    [InlineData(0.3f, -0.1f, 0.6f)]
    public void Held_ReadsAndSpansTheWheel_AnyHand(float x, float y, float z)
    {
        var hand = Eye + new Vector3(x, y, z);
        foreach (bool left in new[] { true, false })
        {
            PackPanelPose.Held(hand, Eye, Vector3.UnitZ, left, 1f, out var pos, out _, out float d);
            AssertReads(pos, d);
        }
    }

    [Fact]
    public void Held_AHandAtTheChin_StillReads()
    {
        var hand = Eye + new Vector3(0.05f, -0.2f, 0.05f);
        PackPanelPose.Held(hand, Eye, Vector3.UnitZ, false, 1f, out var pos, out _, out _);
        var flat = new Vector2(pos.X - Eye.X, pos.Z - Eye.Z);
        Assert.True(flat.Length() >= BookPose.MinReach - 1e-4f);
    }

    // vr.588: the free hand's item at rest, drawn 0.16 m about its centre, read 6 degrees into the carried wheel.
    static readonly Vector3 Carrying = Eye + new Vector3(-0.15f, -0.5f, 0.4f);
    static readonly Vector3 ItemAt = Eye + new Vector3(0.12f, -0.4f, 0.45f);
    const float ItemRadius = 0.16f;

    /// <summary>Degrees above the eye's horizon.</summary>
    static float Elevation(Vector3 p)
    {
        var to = p - Eye;
        return MathF.Atan2(to.Y, MathF.Sqrt(to.X * to.X + to.Z * to.Z)) * 180f / MathF.PI;
    }

    /// <summary>The middle of the wheel's lower edge, as posed.</summary>
    static Vector3 LowerEdge(Vector3 pos, Quaternion rot, float diameter) =>
        pos + UnityQuat.Rotate(rot, new Vector3(0f, -diameter / 2f, 0f));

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
            1f,
            out var p0,
            out var r0,
            out float d0
        );
        // The item under the wheel, on whichever side it hangs.
        var item = new Vector3(p0.X, ItemAt.Y, ItemAt.Z);
        float floor = PackPanelPose.ItemFloor(Eye, item, ItemRadius, p0, d0 / 2f);
        // The case the rule is for: unlifted, the wheel's lower edge lies below the item's top.
        Assert.True(Elevation(LowerEdge(p0, r0, d0)) < floor - 2f);
        PackPanelPose.Held(
            Carrying,
            Eye,
            Vector3.UnitZ,
            left,
            1f,
            out var pos,
            out var rot,
            out float d,
            floor
        );
        float edge = Elevation(LowerEdge(pos, rot, d));
        Assert.InRange(edge, floor - 0.05f, floor + 0.1f);
        // Still facing the eyes, and as readable.
        var forward = UnityQuat.Rotate(rot, Vector3.UnitZ);
        Assert.True(Vector3.Dot(forward, Vector3.Normalize(pos - Eye)) > 0.999f);
        AssertReads(pos, d);
    }

    [Fact]
    public void Held_AnItemBelowTheWheel_LeavesItWhereItWas()
    {
        PackPanelPose.Held(
            Carrying,
            Eye,
            Vector3.UnitZ,
            true,
            1f,
            out var p0,
            out var r0,
            out float d0
        );
        float floor = PackPanelPose.ItemFloor(
            Eye,
            new Vector3(p0.X, Eye.Y - 1.2f, p0.Z),
            0.05f,
            p0,
            d0 / 2f
        );
        Assert.True(float.IsFinite(floor));
        PackPanelPose.Held(
            Carrying,
            Eye,
            Vector3.UnitZ,
            true,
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
    public void Held_AFloorOverhead_KeepsTheWheelInView()
    {
        // An item held high over the wheel: its top far above the eye line.
        const float floor = 60f;
        PackPanelPose.Held(
            Carrying,
            Eye,
            Vector3.UnitZ,
            false,
            1f,
            out var pos,
            out var rot,
            out float d,
            floor
        );
        Assert.True(float.IsFinite(pos.X) && float.IsFinite(pos.Y) && float.IsFinite(pos.Z));
        float edge = Elevation(LowerEdge(pos, rot, d));
        Assert.InRange(
            edge,
            PackPanelPose.HighestFloorDegrees - 0.05f,
            PackPanelPose.HighestFloorDegrees + 0.1f
        );
        AssertReads(pos, d);
    }

    [Theory]
    [InlineData(0.5f)]
    [InlineData(2f)]
    [InlineData(2.2f)]
    public void AtPack_ReadsAndSpansTheWheel_AtAnyDistance(float far)
    {
        var center = new Vector3(0f, 0.3f, far);
        PackPanelPose.AtPack(center, Eye, 1f, out var pos, out var rot, out float d);
        AssertReads(pos, d);
        // PackFraction of the way from the eye to the pack.
        TestUtil.Near(
            PackPanelPose.PackFraction * Vector3.Distance(center, Eye),
            Vector3.Distance(pos, Eye),
            1e-4f
        );
        var forward = UnityQuat.Rotate(rot, Vector3.UnitZ);
        Assert.True(Vector3.Dot(forward, Vector3.Normalize(pos - Eye)) > 0.999f);
    }

    [Theory]
    [InlineData(0f, 0.6f, 0.55f)] // vr.590's pack, about 1.14 m from the eye
    [InlineData(0f, 0.3f, 0.5f)]
    [InlineData(0f, 0.3f, 2.2f)]
    [InlineData(0.37f, 0.21f, 1.73f)]
    public void AtPack_SitsOnTheEyesLine_InFrontOfThePack_AboveTheGround(float x, float y, float z)
    {
        var center = new Vector3(x, y, z);
        PackPanelPose.AtPack(center, Eye, 1f, out var pos, out var rot, out float d);
        TestUtil.Near(
            PackPanelPose.PackFraction * Vector3.Distance(center, Eye),
            Vector3.Distance(pos, Eye),
            1e-4f
        );
        // Over the pack as the eye sees it (a cross product: an Acos angle reads 0.02-0.03 degrees at float precision).
        float off = Vector3
            .Cross(Vector3.Normalize(pos - Eye), Vector3.Normalize(center - Eye))
            .Length();
        Assert.True(off < 1e-4f, $"{off} off the eye's line");
        // In front of the pack by the Backpack's drawn half-height.
        float gap = Vector3.Distance(Eye, center) - Vector3.Distance(Eye, pos);
        Assert.True(gap >= 0.45f, $"wheel only {gap:0.00} m in front of the pack centre");
        // The lower rim above the ground (y 0).
        var rim = pos + UnityQuat.Rotate(rot, -Vector3.UnitY) * (d / 2f);
        Assert.True(rim.Y > 0f, $"lower rim at y {rim.Y:0.00}");
    }

    [Fact]
    public void AtPack_TextScaleGrowsTheWheel()
    {
        var center = new Vector3(0f, 0.3f, 1.5f);
        PackPanelPose.AtPack(center, Eye, 1.5f, out var pos, out _, out float d);
        TestUtil.Near(1.5f * PackWheelLayout.Diameter(Vector3.Distance(pos, Eye), 1f), d, 1e-4f);
    }

    // ---- Held offset (#296) ----

    // vr.588's HandFront for each hand: 0.35 m out, 0.2 m to the hand's side, 0.35 m down.
    static readonly Vector3 FrontLeft = Eye + new Vector3(-0.2f, -0.35f, 0.35f);
    static readonly Vector3 FrontRight = Eye + new Vector3(0.2f, -0.35f, 0.35f);

    [Theory]
    [InlineData(0f, -0.5f, 0.4f)]
    [InlineData(0.05f, -0.2f, 0.05f)]
    [InlineData(-0.2f, -0.7f, 0.3f)]
    [InlineData(0.3f, -0.1f, 0.6f)]
    [InlineData(-0.2f, -0.35f, 0.35f)]
    [InlineData(0.2f, -0.35f, 0.35f)]
    [InlineData(0f, -0.9f, 0.1f)]
    [InlineData(0.1f, 0.15f, 0.4f)]
    public void HeldOffset_OfHeld_StaysInItsRange(float x, float y, float z)
    {
        var hand = Eye + new Vector3(x, y, z);
        foreach (bool left in new[] { true, false })
        foreach (float scale in new[] { 1f, 1.5f })
        foreach (float floor in new[] { float.NegativeInfinity, -15f, 0f })
        {
            PackPanelPose.Held(
                hand,
                Eye,
                Vector3.UnitZ,
                left,
                scale,
                out var pos,
                out _,
                out float d,
                floor
            );
            var offset = PackPanelPose.HeldOffset(hand, Eye, Vector3.UnitZ, left, pos);
            PackPanelPose.HeldOffsetRange(
                hand,
                Eye,
                d,
                !float.IsNegativeInfinity(floor),
                out var min,
                out var max
            );
            string at = $"left {left}, scale {scale}, floor {floor}: {offset} in {min}..{max}";
            Assert.True(offset.X >= min.X - 1e-3f && offset.X <= max.X + 1e-3f, "side, " + at);
            Assert.True(offset.Y >= min.Y - 1e-3f && offset.Y <= max.Y + 1e-3f, "up, " + at);
            Assert.True(offset.Z >= min.Z - 1e-3f && offset.Z <= max.Z + 1e-3f, "out, " + at);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HeldOffset_UnclampedHand_IsExact(bool left)
    {
        var hand = left ? FrontLeft : FrontRight;
        PackPanelPose.Held(hand, Eye, Vector3.UnitZ, left, 1f, out var pos, out _, out float d);
        PackPanelPose.HeldOffsetRange(hand, Eye, d, false, out var min, out var max);
        TestUtil.Near(min, max, 1e-5f);
        TestUtil.Near(
            new Vector3(d / 2f, d / 2f + BookPose.HandClearance, 0f),
            PackPanelPose.HeldOffset(hand, Eye, Vector3.UnitZ, left, pos)
        );
    }

    [Fact]
    public void HeldOffsetRange_FlagsAMisplacedWheel()
    {
        var hand = FrontLeft;
        PackPanelPose.Held(hand, Eye, Vector3.UnitZ, true, 1f, out var pos, out _, out float d);
        PackPanelPose.HeldOffsetRange(hand, Eye, d, false, out var min, out _);

        // The wheel the other hand's placement would draw: extending toward the carrying hand's own side.
        PackPanelPose.Held(hand, Eye, Vector3.UnitZ, false, 1f, out var mirror, out _, out _);
        var offset = PackPanelPose.HeldOffset(hand, Eye, Vector3.UnitZ, true, mirror);
        Assert.True(offset.X < min.X - 0.01f, $"mirrored {offset} vs {min}");

        var unlifted = new Vector3(pos.X, hand.Y, pos.Z);
        offset = PackPanelPose.HeldOffset(hand, Eye, Vector3.UnitZ, true, unlifted);
        Assert.True(offset.Y < min.Y - 0.01f, $"unlifted {offset} vs {min}");

        var outward = Vector3.Normalize(new Vector3(hand.X - Eye.X, 0f, hand.Z - Eye.Z));
        offset = PackPanelPose.HeldOffset(hand, Eye, Vector3.UnitZ, true, pos - (0.05f * outward));
        Assert.True(offset.Z < min.Z - 0.01f, $"inward {offset} vs {min}");
    }

    [Fact]
    public void HeldOffset_MirrorsBetweenHands()
    {
        PackPanelPose.Held(FrontLeft, Eye, Vector3.UnitZ, true, 1f, out var l, out _, out _);
        PackPanelPose.Held(FrontRight, Eye, Vector3.UnitZ, false, 1f, out var r, out _, out _);
        TestUtil.Near(
            PackPanelPose.HeldOffset(FrontLeft, Eye, Vector3.UnitZ, true, l),
            PackPanelPose.HeldOffset(FrontRight, Eye, Vector3.UnitZ, false, r)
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
        Assert.Equal(DenyReason.None, PackPanelRules.Fuel(true, true, false, DenyReason.None));
        Assert.Equal(
            DenyReason.CantHolster,
            PackPanelRules.Fuel(true, false, false, DenyReason.None)
        );
        Assert.Equal(
            DenyReason.CantHolster,
            PackPanelRules.Fuel(false, true, false, DenyReason.None)
        );
    }

    [Fact]
    public void Fuel_SwitchBlocked_RefusesWithTheBlockReasonFirst()
    {
        // A fuel attempt during a climb: the slot switch gate wins, as it does for Put.
        Assert.Equal(
            DenyReason.NotWhileClimbing,
            PackPanelRules.Fuel(true, false, true, DenyReason.NotWhileClimbing)
        );
        // Mid-cast past the cast point.
        Assert.Equal(
            DenyReason.CantSwitch,
            PackPanelRules.Fuel(true, true, true, DenyReason.CantSwitch)
        );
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
    public void Wear_ABackTaken_SaysSoNotPocketsFull()
    {
        Assert.Equal("Wearing a pack", DenyText.Label(DenyReason.BackTaken));
        Assert.Equal("Take your pack off first", DenyText.Hint(DenyReason.BackTaken));
        Assert.NotEqual(
            DenyText.Label(DenyReason.PocketsFull),
            DenyText.Label(DenyReason.BackTaken)
        );
    }

    [Fact]
    public void Wear_AFreeBackSlot_WearsThePack() =>
        Assert.Equal(DenyReason.None, PackPanelRules.Wear(false, false, false));

    [Fact]
    public void Wear_TheVerdictOrder()
    {
        // A pack already on the back first, as BeginPickup refuses it; named as the back, not the pockets (F16).
        Assert.Equal(DenyReason.BackTaken, PackPanelRules.Wear(true, true, true));
        // Climbing with a pack that cannot be pocketed.
        Assert.Equal(DenyReason.NotWhileClimbing, PackPanelRules.Wear(false, true, true));
        // The 0.25 s equip cooldown last.
        Assert.Equal(DenyReason.TooSoon, PackPanelRules.Wear(false, false, true));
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
    public void Focus_ALaserOnThePanel_KeepsIt_WhenTheOtherHandArmsAndLapses()
    {
        // The left laser on a row; the resting right hand arms on the pack and lets it go: the panel stays open, and
        // comes back to the left.
        var f = new PackPanelFocus();
        f.Step(Points(3), FocusHand.None, 1.5f, true, T0);
        f.Step(OnPanel, FocusHand.None, 1.5f, true, T0 + 0.1f);
        f.Step(OnPanel, Points(3), 1.5f, true, T0 + 0.2f);
        // The newest hand to arm owns it.
        Assert.Equal(1, f.Owner);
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
        // Each hand that armed on the pack holds it with its ray on the wheel.
        f.Step(OnPanel, OnPanel, 1.5f, true, T0 + 0.2f);
        Assert.True(f.Holding(0));
        Assert.True(f.Holding(1));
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Focus_TheNewestHandToArm_TakesTheWheel_FromAnOwnerWhoseRayIsOnIt(bool left)
    {
        // vr.284 with the wheel over the pack: the resting hand that opened it is armed and its ray crosses the wheel.
        var f = new PackPanelFocus();
        var rest = new FocusHand(5, 1.5f, true, onPanel: true);
        var arms = new FocusHand(5, 1.5f, true, onPanel: true);
        f.Step(left ? FocusHand.None : rest, left ? rest : FocusHand.None, 1.5f, true, T0);
        f.Step(left ? FocusHand.None : rest, left ? rest : FocusHand.None, 1.5f, true, T0 + 0.1f);
        Assert.Equal(left ? 1 : 0, f.Owner);
        f.Step(left ? arms : rest, left ? rest : arms, 1.5f, true, T0 + 0.2f);
        Assert.Equal(5, f.Open);
        Assert.Equal(left ? 0 : 1, f.Owner);
    }

    [Fact]
    public void Focus_AnEngagedHandsRay_KeepsTheWheel_ThroughAStrayArmAndASlip()
    {
        var f = new PackPanelFocus();
        f.Step(Points(3), FocusHand.None, 1.5f, true, T0);
        f.Step(OnPanel, FocusHand.None, 1.5f, true, T0 + 0.1f);
        // A stray right arm takes it, then rests its ray on the wheel.
        f.Step(OnPanel, Points(3), 1.5f, true, T0 + 0.2f);
        f.Step(OnPanel, OnPanel, 1.5f, true, T0 + 0.3f);
        // The left laser slips off for a frame.
        f.Step(FocusHand.None, OnPanel, 1.5f, true, T0 + 0.4f);
        f.Step(OnPanel, OnPanel, 1.5f, true, T0 + 0.5f);
        for (float t = 0.6f; t < 2.1f; t += 0.1f)
            f.Step(OnPanel, FocusHand.None, 1.5f, true, T0 + t);
        Assert.Equal(3, f.Open);
        Assert.Equal(0, f.Owner);
    }

    [Fact]
    public void Focus_AHandThatArmedOnThePack_HoldsItWithItsRay_AndANeighbourWaits()
    {
        var f = new PackPanelFocus();
        f.Step(Points(3), FocusHand.None, 1.5f, true, T0);
        f.Step(Points(3), Points(3), 1.5f, true, T0 + 0.1f);
        // The left hand moves to pack 5 while the right's ray stays on 3's wheel, past the grace.
        for (float t = 0.2f; t < 0.65f; t += 0.1f)
            f.Step(Points(5), OnPanel, 1.5f, true, T0 + t);
        Assert.Equal(3, f.Open);
        // That ray leaves: 5 opens at once.
        f.Step(Points(5), FocusHand.None, 1.5f, true, T0 + 0.7f);
        Assert.Equal(5, f.Open);
        Assert.Equal(0, f.Owner);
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
