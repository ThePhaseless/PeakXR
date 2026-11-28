namespace PeakXR.Core.Tests;

public class ItemMirrorTests
{
    [Theory]
    [InlineData("C_Knight B(Clone)")]
    [InlineData("C_Knight W")]
    [InlineData("C_Knight Variant")]
    public void Knights_MirrorAcrossTheirMiddle_NotAHalfTurn(string name)
    {
        // vr.504 shots (#254): the half turn put the knight's muzzle on the other side in the left hand.
        Assert.True(ItemMirror.TryGet(name, out var plane, out bool throughGrip));
        Assert.Equal(LeftPlane.CentreX, plane);
        Assert.False(throughGrip);
    }

    [Theory]
    [InlineData("Flag_Plantable_Checkpoint")]
    [InlineData("Glizzy(Clone)")]
    [InlineData("Glizzy_CattailVariant")]
    public void StickItems_MirrorAcrossTheirStick(string name)
    {
        // The flag's cloth turned edge-on and the Glizzy's sausage curled the other way under the half turn: the
        // mirror of an item on a stick is across the stick, which runs through the fist.
        Assert.True(ItemMirror.TryGet(name, out var plane, out bool throughGrip));
        Assert.Equal(LeftPlane.CentreX, plane);
        Assert.True(throughGrip);
    }

    [Fact]
    public void AnItemNotListed_IsLeftToTheColliders() =>
        Assert.False(ItemMirror.TryGet("Compass", out _, out _));

    [Fact]
    public void ThroughGrip_PutsThePlaneOnTheGripsX()
    {
        var centre = new Vector3(0.53f, 0.22f, 0.08f);
        var grip = new Vector3(0.19f, 0.19f, -0.09f);
        var c = ItemMirror.Centre(centre, grip, throughGrip: true);
        Assert.Equal(new Vector3(0.19f, 0.22f, 0.08f), c);
        Assert.Equal(centre, ItemMirror.Centre(centre, grip, throughGrip: false));
    }
}
