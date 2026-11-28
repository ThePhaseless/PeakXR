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
