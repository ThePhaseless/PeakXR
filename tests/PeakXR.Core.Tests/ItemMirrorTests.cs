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
    // From the drawn meshes (docs/research/item-left-meshes.csv): the plain or collider plane put the hand on another
    // part or showed the item turned.
    [InlineData("Amulet_Clone")]
    [InlineData("Pepper Berry")]
    [InlineData("Mushroom Glow")]
    [InlineData("Shell Big")]
    public void TheCheckedItems_HaveTheirPlane(string name)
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

    [Fact]
    public void TheParasol_MirrorsAcrossItsStemAndHook()
    {
        // The plain mirror curled the hook the other way: the plane holds the stem (the mesh's long axis) and the hook.
        var stem = Vector3.Normalize(new Vector3(0.108f, 0.951f, -0.290f));
        foreach (var name in new[] { "Parasol", "Parasol_Roots Variant" })
        {
            Assert.True(ItemMirror.TryGet(name, out var plane));
            Assert.True(MathF.Abs(Vector3.Dot(plane.Normal, stem)) < 0.02f, name);
        }
    }

    [Fact]
    public void EveryListedPlane_KeepsTheItemsFront()
    {
        // A plane across the front would show the player another side in the left hand (#254: Amulet_Clone's earlier
        // leaning plane showed its profile): the front lies in the plane, so it faces the same way mirrored.
        foreach (var name in ItemMirror.Names)
        {
            if (!ItemFront.TryGet(name, out var front))
                continue;
            Assert.True(ItemMirror.TryGet(name, out var plane));
            Assert.True(
                MathF.Abs(Vector3.Dot(plane.Normal, Vector3.Normalize(front))) < 0.1f,
                name
            );
        }
    }

    [Theory]
    [InlineData("Napberry")]
    [InlineData("Winterberry Yellow")]
    [InlineData("Compass")]
    public void ItemsALeanShowedOtherwise_AreLeftToTheColliders(string name) =>
        // Their collider-measured leaning planes showed the profile or hid the leaf in the left hand (review sheets,
        // #254); Amulet_Clone now has its mesh plane, which holds its face in the plane.
        Assert.False(ItemMirror.TryGet(name, out _));
}

public class ItemMirrorRulesTests
{
    /// <summary>Box and Hand_R from the vr.504 runs (item frame, game size).</summary>
    [Theory]
    [InlineData("RitualDagger", -0.22f, -0.35f, -0.31f, 0.16f, 1.09f, 0.13f, 0.15f, 0.23f, -0.04f)]
    [InlineData("FireWood", -0.20f, -0.45f, -0.17f, 0.34f, 0.47f, 0.12f, 0.20f, 0.08f, -0.08f)]
    // The mesh-measured planes, with the prefab's drawn box and Hand_R (UnityPy, item-left-meshes.csv).
    [InlineData("Parasol", -0.31f, -0.27f, -0.56f, 0.26f, 1.54f, 0.17f, 0.10f, 0.11f, -0.12f)]
    [InlineData("Pepper Berry", -0.23f, -0.61f, -0.34f, 0.28f, 0.14f, 0.22f, 0.14f, -0.34f, -0.27f)]
    [InlineData("Shell Big", -0.63f, -0.63f, -0.52f, 0.81f, 0.77f, 0.94f, 0.49f, 0.12f, -0.03f)]
    [InlineData("Amulet_Clone", -0.32f, -0.15f, -0.12f, 0.34f, 0.39f, 0.47f, 0.11f, -0.05f, -0.03f)]
    [InlineData(
        "Mushroom Glow",
        -0.17f,
        -0.18f,
        -0.20f,
        0.15f,
        0.26f,
        0.17f,
        0.17f,
        -0.02f,
        -0.09f
    )]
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
