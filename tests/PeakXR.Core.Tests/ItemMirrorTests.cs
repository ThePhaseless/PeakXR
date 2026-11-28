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
        Assert.True(ItemMirror.TryGet(name, out var plane));
        Assert.Equal(LeftPlane.CentreX, plane);
    }

    [Fact]
    public void AnItemNotListed_IsLeftToTheColliders() =>
        Assert.False(ItemMirror.TryGet("Compass", out _));
}
