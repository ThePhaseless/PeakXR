namespace PeakXR.Core.Tests;

public class GripAlongTests
{
    [Theory]
    [InlineData("Flag_Plantable_Checkpoint", LineSeed.Span, false, false)]
    [InlineData("Torch", LineSeed.StickAxis, false, false)]
    [InlineData("FireWood", LineSeed.StickAxis, false, false)]
    public void TryGet_FindsEveryWalkedMainLineItem(
        string name,
        LineSeed seed,
        bool atPickup,
        bool secondAbove
    )
    {
        Assert.True(GripAlong.TryGet(name, out var line));
        Assert.False(line.Named);
        Assert.Equal(seed, line.Seed);
        Assert.Equal(atPickup, line.AtPickup);
        Assert.Equal(secondAbove, line.SecondAbove);
    }

    // The drawn mesh (tools/mesh, #221): the skewers' stick from its low end, the parasols' handle from its lower ring.
    [Theory]
    [InlineData("Glizzy", -0.076f, -0.200f, 0.009f, 0.379f, 0.925f, 0.027f, 0.746f, true, false)]
    [InlineData(
        "Glizzy_CattailVariant(Clone)",
        -0.076f,
        -0.200f,
        0.009f,
        0.379f,
        0.925f,
        0.027f,
        0.877f,
        true,
        false
    )]
    [InlineData(
        "Marshmallow",
        -0.076f,
        -0.200f,
        0.009f,
        0.379f,
        0.925f,
        0.027f,
        0.672f,
        true,
        false
    )]
    [InlineData(
        "Parasol(Clone)",
        0.002f,
        -0.093f,
        0.068f,
        0.061f,
        0.955f,
        -0.292f,
        0.274f,
        false,
        true
    )]
    [InlineData(
        "Parasol_Roots Variant",
        0.002f,
        -0.093f,
        0.068f,
        0.061f,
        0.955f,
        -0.292f,
        0.274f,
        false,
        true
    )]
    public void TryGet_NamedLines_AreTheDrawnStick(
        string name,
        float lx,
        float ly,
        float lz,
        float ux,
        float uy,
        float uz,
        float length,
        bool atPickup,
        bool secondAbove
    )
    {
        Assert.True(GripAlong.TryGet(name, out var line));
        Assert.True(line.Named);
        Assert.Equal(new Vector3(lx, ly, lz), line.Low);
        Assert.Equal(1f, line.U.Length(), 5);
        var u = Vector3.Normalize(new Vector3(ux, uy, uz));
        Assert.True(Vector3.Distance(u, line.U) < 1e-5f);
        Assert.Equal(length, line.Length, 5);
        Assert.Equal(atPickup, line.AtPickup);
        Assert.Equal(secondAbove, line.SecondAbove);
    }

    [Fact]
    public void NamedRange_IsTheSegmentLessAFistHalfWidth_FromTheFist()
    {
        var line = new GripAlongEntry(true, false, Vector3.Zero, Vector3.UnitY, 0.7f);
        // Off the line's axis: only the distance along it counts.
        GripAlong.NamedRange(line, new Vector3(0.1f, 0.3f, 0f), out float lo, out float hi);
        Assert.Equal(GripAlong.FistHalfWidth - 0.3f, lo, 5);
        Assert.Equal(0.7f - GripAlong.FistHalfWidth - 0.3f, hi, 5);
    }

    [Theory]
    // The parasol's default fist sits past the trimmed top (just under the canopy): no slide up, the default stays.
    [InlineData(0.25f, -0.21f, 0f)]
    // Below the trimmed low end: no slide down.
    [InlineData(0.02f, 0f, 0.19f)]
    public void NamedRange_AlwaysHoldsTheDefaultGrip(float at, float lo, float hi)
    {
        var line = new GripAlongEntry(false, true, Vector3.Zero, Vector3.UnitY, 0.25f);
        GripAlong.NamedRange(line, at * Vector3.UnitY, out float l, out float h);
        Assert.Equal(lo, l, 5);
        Assert.Equal(hi, h, 5);
    }

    [Theory]
    [InlineData(0.022f, 0.025f, 0.025f)]
    [InlineData(0.022f, 0.012f, 0.022f)]
    [InlineData(0.022f, float.NaN, 0.022f)]
    public void LineLimit_IsNeverTighterThanTheDefaultGrip(
        float limit,
        float depth0,
        float expected
    ) => Assert.Equal(expected, GripAlong.LineLimit(limit, depth0));

    [Theory]
    [InlineData("Flare")]
    [InlineData("Piton")]
    [InlineData("AntiZooka")]
    [InlineData("")]
    public void TryGet_LeavesOtherItemsOnTheGameGrip(string name) =>
        Assert.False(GripAlong.TryGet(name, out _));

    [Fact]
    public void Items_AreTheEightMainLineItems() => Assert.Equal(8, GripAlong.Items.Count);

    [Theory]
    [InlineData(0f, 0)]
    [InlineData(0.123f, 12)]
    [InlineData(0.126f, 13)]
    [InlineData(-0.37f, -37)]
    [InlineData(5f, 127)]
    [InlineData(-5f, -128)]
    [InlineData(float.NaN, 0)]
    public void ToWire_RoundsToCentimetres_AndSaturates(float metres, int cm) =>
        Assert.Equal((sbyte)cm, GripAlong.ToWire(metres));

    [Fact]
    public void Wire_RoundTripsToTheCentimetre()
    {
        for (float m = -1.2f; m <= 1.2f; m += 0.0137f)
            Assert.True(MathF.Abs(GripAlong.FromWire(GripAlong.ToWire(m)) - m) <= 0.005f + 1e-6f);
        Assert.Equal(0.42f, GripAlong.FromWire(42), 5);
        Assert.Equal(-1.28f, GripAlong.FromWire(sbyte.MinValue), 5);
    }

    [Fact]
    public void Along_IsTheClampedOffsetAlongTheLine()
    {
        var g = new Vector3(0f, 0.3f, 0f);
        var u = Vector3.UnitY;
        // Off the line sideways counts only along it.
        Assert.Equal(0.2f, GripAlong.Along(new Vector3(0.05f, 0.5f, 0.1f), g, u, -0.1f, 0.4f), 5);
        Assert.Equal(0.4f, GripAlong.Along(new Vector3(0f, 1.5f, 0f), g, u, -0.1f, 0.4f), 5);
        Assert.Equal(-0.1f, GripAlong.Along(Vector3.Zero, g, u, -0.1f, 0.4f), 5);
    }

    [Fact]
    public void Along_WithNoRange_DoesNotThrow() =>
        Assert.Equal(0f, GripAlong.Along(Vector3.UnitY, Vector3.Zero, Vector3.UnitY, 0f, 0f));

    [Theory]
    // Hand above the main fist at 0.3: the nearest point at least 0.1 above it.
    [InlineData(0.6f, 0.3f, 0.6f)]
    [InlineData(0.35f, 0.3f, 0.4f)]
    [InlineData(0.9f, 0.3f, 0.8f)]
    // Hand below: the nearest point at least 0.1 below.
    [InlineData(0.1f, 0.3f, 0.1f)]
    [InlineData(0.25f, 0.3f, 0.2f)]
    [InlineData(-0.5f, 0.3f, 0f)]
    public void SecondOnStick_KeepsClearOfTheMainFist_OnTheHandsSide(
        float handT,
        float mainT,
        float expected
    ) =>
        Assert.Equal(
            expected,
            GripAlong.SecondOnStick(handT, 0f, 0.8f, mainT, TwoHandPose.LineMainClear),
            5
        );

    [Theory]
    [InlineData(0.75f, 0.72f)]
    [InlineData(0.05f, 0.08f)]
    public void SecondOnStick_WithNoRoomOnTheHandsSide_IsNaN(float handT, float mainT) =>
        Assert.True(
            float.IsNaN(GripAlong.SecondOnStick(handT, 0f, 0.8f, mainT, TwoHandPose.LineMainClear))
        );

    [Fact]
    public void ReAim_RunsFromTheLowSeatToTheHighOne()
    {
        TestUtil.Near(
            Vector3.Normalize(new Vector3(0.1f, 0.9f, -0.3f)),
            GripAlong.ReAim(new Vector3(0f, 0.1f, 0f), new Vector3(0.1f, 1f, -0.3f))
        );
        Assert.Equal(
            Vector3.Zero,
            GripAlong.ReAim(Vector3.One, Vector3.One + 0.01f * Vector3.UnitY)
        );
    }

    [Fact]
    public void BoxDiagonal_RunsAcrossTheTwoLongestSides_TowardTheHint()
    {
        // A skewer leaning in the xy plane: 0.3 wide, 1.0 tall, 0.05 deep.
        var size = new Vector3(0.3f, 1f, 0.05f);
        TestUtil.Near(
            Vector3.Normalize(new Vector3(0.3f, 1f, 0f)),
            GripAlong.BoxDiagonal(size, new Vector3(0.2f, 1f, 0.1f))
        );
        TestUtil.Near(
            Vector3.Normalize(new Vector3(0.3f, -1f, 0f)),
            GripAlong.BoxDiagonal(size, new Vector3(0.5f, -1f, 0f))
        );
        Assert.Equal(Vector3.Zero, GripAlong.BoxDiagonal(size, Vector3.Zero));
        // Lying in xz (y shortest): the other diagonal flips z.
        TestUtil.Near(
            Vector3.Normalize(new Vector3(0.3f, 0f, -1f)),
            GripAlong.BoxDiagonal(new Vector3(0.3f, 0.05f, 1f), new Vector3(0.4f, 0f, -1f))
        );
    }

    // Candidate 9's sign rule: a second grip above the main one (the parasol shaft toward the canopy) flips the
    // grip-to-grip and hand-to-hand axes together, so the item turns the same as with the second grip below.
    [Fact]
    public void TwoHandSolve_SecondGripAbove_TurnsTheItemAsBelow()
    {
        var held = Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(0.4f, -0.7f, 0.2f));
        var grip1 = new Vector3(0.02f, 0.44f, -0.01f);
        var shaft = Vector3.Normalize(new Vector3(0.108f, 0.951f, -0.29f));
        var hand1 = new Vector3(0.3f, 1.2f, 0.5f);
        var upLocal = -Vector3.UnitZ;
        var upWorld = UnityQuat.Rotate(held, upLocal);
        foreach (var d in new[] { -0.3f, 0.5f })
        {
            var grip2 = grip1 + d * shaft;
            var hand2 = hand1 + UnityQuat.Rotate(held, grip2 - grip1);
            var axis = Vector3.UnitX;
            var up = Vector3.UnitY;
            TwoHandPose.Solve(
                hand1,
                hand2,
                upWorld,
                upWorld,
                grip1,
                grip2,
                upLocal,
                ref axis,
                ref up,
                out var pos,
                out var rot
            );
            TestUtil.SameRotation(held, rot, 0.05f);
            TestUtil.Near(hand1, pos + UnityQuat.Rotate(rot, grip1), 1e-3f);
            TestUtil.Near(hand2, pos + UnityQuat.Rotate(rot, grip2), 1e-3f);
        }
    }
}
