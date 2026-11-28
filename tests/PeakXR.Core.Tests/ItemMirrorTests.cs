namespace PeakXR.Core.Tests;

public class ItemMirrorTests
{
    [Theory]
    [InlineData("RitualDagger(Clone)")]
    [InlineData("Flag_Plantable_Checkpoint")]
    [InlineData("FireWood")]
    [InlineData("Berrynana Yellow")]
    [InlineData("MagicBean")]
    [InlineData("Mushroom Lace Poison")]
    public void TheShotCheckedItems_HaveTheirPlane(string name)
    {
        Assert.True(ItemMirror.TryGet(name, out var plane));
        TestUtil.Near(1f, plane.Normal.Length(), 1e-4f);
    }

    [Fact]
    public void TheDagger_MirrorsAcrossItsLeaningBlade()
    {
        // Run 5 (#254): the blade is even about the x axis turned about 40 degrees, through x = -0.035.
        Assert.True(ItemMirror.TryGet("RitualDagger", out var plane));
        Assert.InRange(plane.Normal.X, 0.7f, 0.85f);
        Assert.True(plane.KeepsFront);
    }

    [Theory]
    [InlineData("C_Knight B")]
    [InlineData("C_Knight W")]
    [InlineData("C_Knight Variant")]
    public void Knights_MirrorAcrossAnXPlaneThroughTheirMiddle(string name)
    {
        // The half turn showed their muzzle the other way. The plain C_Knight's x plane (0.035) put their left forearm
        // 0.087 m into them (run 7); their own middle's (0.018) 0.060-0.061 (run 5).
        Assert.True(ItemMirror.TryGet(name, out var plane));
        TestUtil.Near(Vector3.UnitX, plane.Normal, 1e-5f);
        Assert.Equal(0.018f, plane.Offset, 1e-4f);
    }

    [Theory]
    [InlineData("Amulet_Clone")]
    [InlineData("Napberry")]
    [InlineData("Winterberry Yellow")]
    [InlineData("Compass")]
    public void ItemsALeanShowedOtherwise_AreLeftToTheColliders(string name) =>
        // Their leaning planes showed the profile or hid the leaf in the left hand (review sheets, #254).
        Assert.False(ItemMirror.TryGet(name, out _));
}

public class ItemMirrorRulesTests
{
    /// <summary>Box and Hand_R from the vr.504 runs (item frame, game size).</summary>
    [Theory]
    [InlineData("RitualDagger", -0.22f, -0.35f, -0.31f, 0.16f, 1.09f, 0.13f, 0.15f, 0.23f, -0.04f)]
    [InlineData("FireWood", -0.20f, -0.45f, -0.17f, 0.34f, 0.47f, 0.12f, 0.20f, 0.08f, -0.08f)]
    [InlineData(
        "Flag_Plantable_Checkpoint",
        -0.25f,
        -0.29f,
        -0.07f,
        1.30f,
        0.73f,
        0.24f,
        0.19f,
        0.19f,
        -0.09f
    )]
    public void NamedPlanes_KeepTheFarEnd_AsChooseWould(
        string name,
        float x0,
        float y0,
        float z0,
        float x1,
        float y1,
        float z1,
        float gx,
        float gy,
        float gz
    )
    {
        var min = new Vector3(x0, y0, z0);
        var max = new Vector3(x1, y1, z1);
        var grip = new Vector3(gx, gy, gz);
        Assert.True(ItemMirror.TryGet(name, out var plane));
        if (LeftHold.HasLongAxis(max - min))
            Assert.False(LeftHold.TurnsEnd(plane, grip, HeldItemShape.FarEnd(min, max, grip)));
    }

    [Fact]
    public void TheDagger_KeepsItsFrontSide() =>
        // Its blade is +Z out from the fist (item-fronts.csv: "blade out from the fist").
        Assert.True(ItemMirror.TryGet("RitualDagger", out var plane) && plane.KeepsFront);
}
