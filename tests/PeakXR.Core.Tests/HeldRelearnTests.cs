namespace PeakXR.Core.Tests;

public class HeldRelearnTests
{
    [Fact]
    public void EyesLearnedAnewUnderAHeldView_AreItsGap()
    {
        // vr.318: the slope's eyes (0.986 m over the hip) on the flat slab, learned anew at 0.960 under a held view.
        var relearn = new HeldRelearn();
        Assert.Equal(0f, relearn.Update(0.990f, held: false));
        Assert.Equal(0f, relearn.Update(0.986f, held: false));
        Assert.Equal(0f, relearn.Update(0.986f, held: true));
        Assert.Equal(-0.026f, relearn.Update(0.960f, held: true), 4);
    }

    [Fact]
    public void ALetGoHold_StartsFromTheEyesAsTheyAre()
    {
        var relearn = new HeldRelearn();
        relearn.Update(0.986f, held: false);
        relearn.Update(0.960f, held: true);
        Assert.Equal(0f, relearn.Update(0.955f, held: false));
        Assert.Equal(0f, relearn.Update(0.955f, held: true));
    }

    [Fact]
    public void EyesLearnedFarOff_AreNotExcused()
    {
        // The two stands' eyes are 0.04 m apart; a model that goes further has learned something else.
        var relearn = new HeldRelearn();
        relearn.Update(0.986f, held: false);
        Assert.Equal(-HeldRelearn.Most, relearn.Update(0.80f, held: true));
        Assert.Equal(HeldRelearn.Most, relearn.Update(1.20f, held: true));
        Assert.True(HeldRelearn.Most < 0.05f);
    }
}
