namespace PeakXR.Core.Tests;

public class StillViewGroundTests
{
    // Feeds a rise of `rise` over `up` frames, holds `hold` frames, then falls back over `up` frames.
    static void RiseAndBack(
        StillViewGround s,
        float rise,
        int up,
        int hold,
        bool walking = false,
        float fixedGroundStep = 0f
    )
    {
        for (int i = 0; i < up; i++)
            s.Add(rise / up + fixedGroundStep, fixedGroundStep, walking, 0.1f);
        for (int i = 0; i < hold; i++)
            s.Add(0f, 0f, walking, 0.1f);
        for (int i = 0; i < up; i++)
            s.Add(-rise / up + fixedGroundStep, fixedGroundStep, walking, 0.1f);
    }

    static StillViewGround Pinned()
    {
        var s = new StillViewGround();
        s.Pin();
        return s;
    }

    [Fact]
    public void B49HeadTurnRise_Fails()
    {
        // b49 vr.45b: the view's origin rose 0.105 m over non-walk frames and came back.
        var s = Pinned();
        RiseAndBack(s, 0.105f, 30, 40);
        TestUtil.Near(0.105f, s.Range, 1e-4f);
        Assert.Equal(100, s.Frames);
        Assert.False(StillViewGround.Judge(s.Range, s.Frames));
    }

    [Fact]
    public void SameRiseWhileWalking_IsExcluded()
    {
        var s = Pinned();
        RiseAndBack(s, 0.105f, 30, 40, walking: true);
        for (int i = 0; i < 60; i++)
            s.Add(0f, 0f, false, 0.1f);
        Assert.Equal(60, s.Frames);
        Assert.Equal(0f, s.Range);
        Assert.True(StillViewGround.Judge(s.Range, s.Frames));
    }

    [Fact]
    public void TooFewFrames_Fails()
    {
        var s = Pinned();
        for (int i = 0; i < 59; i++)
            s.Add(0f, 0f, false, 0f);
        Assert.False(StillViewGround.Judge(s.Range, s.Frames));
        s.Add(0f, 0f, false, 0f);
        Assert.True(StillViewGround.Judge(s.Range, s.Frames));
    }

    [Theory]
    [InlineData(0.054f)]
    [InlineData(0.088f)]
    public void Run14Rises_Fail(float rise)
    {
        var s = Pinned();
        RiseAndBack(s, rise, 20, 40);
        Assert.False(StillViewGround.Judge(s.Range, s.Frames));
    }

    [Fact]
    public void CentimetreJitter_Passes()
    {
        var s = Pinned();
        s.Add(0.01f, 0f, false, 0f);
        for (int i = 0; i < 99; i++)
            s.Add(i % 2 == 0 ? -0.02f : 0.02f, 0f, false, 0f);
        TestUtil.Near(0.02f, s.Range, 1e-5f);
        Assert.True(StillViewGround.Judge(s.Range, s.Frames));
    }

    [Fact]
    public void ViewFollowingTheFixedGround_Passes()
    {
        // A real step onto a 0.105 m rise under the pinned probe: the view moves with the ground, so nothing sums.
        var s = Pinned();
        for (int i = 0; i < 30; i++)
            s.Add(0.0035f, 0.0035f, false, 0.1f);
        for (int i = 0; i < 40; i++)
            s.Add(0f, 0f, false, 0.1f);
        TestUtil.Near(0f, s.Range, 1e-5f);
        Assert.True(StillViewGround.Judge(s.Range, s.Frames));
    }

    [Fact]
    public void FramesBeforePin_AreIgnored()
    {
        var s = new StillViewGround();
        s.Add(0.2f, 0f, false, 0f);
        Assert.False(s.Pinned);
        Assert.Equal(0, s.Frames);
        s.Pin();
        for (int i = 0; i < 60; i++)
            s.Add(0f, 0f, false, 0f);
        Assert.Equal(0f, s.Range);
        Assert.True(StillViewGround.Judge(s.Range, s.Frames));
    }

    [Fact]
    public void FramesFarFromThePin_AreIgnored()
    {
        var s = Pinned();
        s.Add(0.2f, 0f, false, StillViewGround.MaxFeetFromPin + 0.01f);
        Assert.Equal(0, s.Frames);
        s.Add(0.001f, 0f, false, StillViewGround.MaxFeetFromPin);
        Assert.Equal(1, s.Frames);
    }

    [Fact]
    public void PinRestarts_AndClearUnpins()
    {
        var s = Pinned();
        RiseAndBack(s, 0.105f, 30, 40);
        s.Pin();
        Assert.Equal(0, s.Frames);
        Assert.Equal(0f, s.Range);
        Assert.True(s.Pinned);
        s.Clear();
        Assert.False(s.Pinned);
        s.Add(0.1f, 0f, false, 0f);
        Assert.Equal(0, s.Frames);
    }
}
