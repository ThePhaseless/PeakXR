namespace PeakXR.Core.Tests;

public class ShadowMapShareTests
{
    const int Camera = 7;

    static float[] Shadows(float seed, int length = 40)
    {
        var v = new float[length];
        for (int i = 0; i < v.Length; i++)
            v[i] = seed + i * 0.25f;
        return v;
    }

    static ShadowMapShare.Mode FirstEyeDrawn(ShadowMapShare s, int frame, float[] shadows)
    {
        var mode = s.Decide(0, frame, Camera, shadows);
        s.Written(frame);
        return mode;
    }

    [Fact]
    public void TheSecondEyeReusesTheFirstEyesMapWhenTheShadowsMatch()
    {
        var s = new ShadowMapShare();
        Assert.Equal(ShadowMapShare.Mode.Write, FirstEyeDrawn(s, 1, Shadows(1f)));
        Assert.Equal(ShadowMapShare.Mode.Reuse, s.Decide(1, 1, Camera, Shadows(1f)));
        Assert.Equal(1, s.Reused);
        Assert.Equal(0, s.Drawn);
        Assert.Equal(ShadowMapShare.Miss.None, s.LastMiss);
    }

    [Fact]
    public void TheSecondEyeDrawsItsOwnWhenACascadeDiffers()
    {
        var s = new ShadowMapShare();
        FirstEyeDrawn(s, 1, Shadows(1f));
        var other = Shadows(1f);
        other[17] += 0.01f;
        Assert.Equal(ShadowMapShare.Mode.Draw, s.Decide(1, 1, Camera, other));
        Assert.Equal(ShadowMapShare.Miss.OtherShadows, s.LastMiss);
        Assert.Equal(1, s.Drawn);
        Assert.Equal(0, s.Reused);
    }

    [Fact]
    public void EvenATinyDifferenceDraws()
    {
        // Shared culling gives bit-identical cascades; anything else means eye 1 would sample with other matrices.
        var s = new ShadowMapShare();
        FirstEyeDrawn(s, 1, Shadows(100f));
        var near = Shadows(100f);
        near[3] += 1e-4f;
        Assert.Equal(ShadowMapShare.Mode.Draw, s.Decide(1, 1, Camera, near));
        Assert.Equal(ShadowMapShare.Miss.OtherShadows, s.LastMiss);
    }

    [Fact]
    public void AReuseThatFellBackCountsAsDrawn()
    {
        var s = new ShadowMapShare();
        FirstEyeDrawn(s, 1, Shadows(1f));
        Assert.Equal(ShadowMapShare.Mode.Reuse, s.Decide(1, 1, Camera, Shadows(1f)));
        s.FellBack();
        Assert.Equal(0, s.Reused);
        Assert.Equal(1, s.Drawn);
        Assert.Equal(ShadowMapShare.Miss.NoKeptMap, s.LastMiss);
    }

    [Fact]
    public void ADifferentCascadeCountDoesNotMatch()
    {
        var s = new ShadowMapShare();
        FirstEyeDrawn(s, 1, Shadows(1f, 40));
        Assert.Equal(ShadowMapShare.Mode.Draw, s.Decide(1, 1, Camera, Shadows(1f, 30)));
        Assert.Equal(ShadowMapShare.Miss.OtherShadows, s.LastMiss);
    }

    [Fact]
    public void AFirstEyePassThatNeverRanLeavesNothingToReuse()
    {
        var s = new ShadowMapShare();
        s.Decide(0, 1, Camera, Shadows(1f)); // recorded, but its render function never ran
        Assert.Equal(ShadowMapShare.Mode.Draw, s.Decide(1, 1, Camera, Shadows(1f)));
        Assert.Equal(ShadowMapShare.Miss.NotDrawn, s.LastMiss);
    }

    [Fact]
    public void LastFramesMapIsNeverReused()
    {
        var s = new ShadowMapShare();
        FirstEyeDrawn(s, 1, Shadows(1f));
        Assert.Equal(ShadowMapShare.Mode.Draw, s.Decide(1, 2, Camera, Shadows(1f)));
        Assert.Equal(ShadowMapShare.Miss.NoFirstEye, s.LastMiss);
    }

    [Fact]
    public void AnotherCamerasMapIsNeverReused()
    {
        var s = new ShadowMapShare();
        FirstEyeDrawn(s, 1, Shadows(1f));
        Assert.Equal(ShadowMapShare.Mode.Draw, s.Decide(1, 1, Camera + 1, Shadows(1f)));
        Assert.Equal(ShadowMapShare.Miss.OtherCamera, s.LastMiss);
    }

    [Fact]
    public void ANewFirstEyeForgetsTheEarlierDraw()
    {
        var s = new ShadowMapShare();
        FirstEyeDrawn(s, 1, Shadows(1f));
        s.Decide(0, 1, Camera, Shadows(2f)); // a second first-eye pass whose render function did not run
        Assert.Equal(ShadowMapShare.Mode.Draw, s.Decide(1, 1, Camera, Shadows(1f)));
        Assert.Equal(ShadowMapShare.Miss.NotDrawn, s.LastMiss);
    }

    [Fact]
    public void AWriteMarkFromAnotherFrameIsIgnored()
    {
        var s = new ShadowMapShare();
        s.Decide(0, 2, Camera, Shadows(1f));
        s.Written(1);
        Assert.Equal(ShadowMapShare.Mode.Draw, s.Decide(1, 2, Camera, Shadows(1f)));
        Assert.Equal(ShadowMapShare.Miss.NotDrawn, s.LastMiss);
    }

    [Fact]
    public void TooManyValuesAreNotKept()
    {
        var s = new ShadowMapShare();
        var huge = Shadows(1f, ShadowMapShare.MaxValues + 1);
        Assert.Equal(ShadowMapShare.Mode.Draw, FirstEyeDrawn(s, 1, huge));
        Assert.Equal(ShadowMapShare.Mode.Draw, s.Decide(1, 1, Camera, huge));
        Assert.Equal(ShadowMapShare.Miss.NoFirstEye, s.LastMiss);
    }
}
