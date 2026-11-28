namespace PeakXR.Core.Tests;

public class LeftHoldCentreTests
{
    [Fact]
    public void SymmetryCentre_FindsThePlaneTheItemIsEvenAbout()
    {
        // The ritual dagger's colliders at the fist: 0.134 on the right, -0.108 on the left, even about 0.013.
        float c = LeftHold.SymmetryCentre(-0.144f, 0.087f, x => MathF.Abs(x - 0.013f));
        Assert.Equal(0.013f, c, 0.002f);
    }

    [Fact]
    public void SymmetryCentre_AnEvenItem_KeepsTheDrawnCentre()
    {
        // As even about every x: no reason to move off the drawn centre.
        float c = LeftHold.SymmetryCentre(-0.2f, 0.1f, _ => 0.01f);
        Assert.Equal(-0.05f, c, 1e-5f);
    }

    [Fact]
    public void SymmetryCentre_StaysInsideTheItem()
    {
        float c = LeftHold.SymmetryCentre(-0.1f, 0.1f, x => MathF.Abs(x - 0.5f));
        Assert.InRange(c, -0.1f, 0.1f);
    }
}
