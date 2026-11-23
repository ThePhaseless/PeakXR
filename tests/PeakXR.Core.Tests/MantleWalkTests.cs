namespace PeakXR.Core.Tests;

/// <summary>
/// Cases taken from the #192 mantle traces: seconds left, hip m past the lip, hip m above the top, grounded,
/// seconds since grounded, highest hip m above the top so far in the walk.
/// </summary>
public class MantleWalkTests
{
    [Fact]
    public void EarlyClear_StopsOnTheLedge()
    {
        // mantle-4 at 0.62 s
        Assert.Equal(MantleEnd.OnLedge, MantleWalk.End(0.98f, 0.288f, 0.536f, true, 0.05f, 0.536f));
    }

    [Fact]
    public void LateClear_KeepsWalkingPastTheOldTimer()
    {
        // mantle-7 at 0.588 s, then mantle-11 at 0.925 s and 0.962 s
        Assert.Equal(MantleEnd.None, MantleWalk.End(0.91f, -0.122f, 0.130f, false, 0.05f, 0.130f));
        Assert.Equal(MantleEnd.None, MantleWalk.End(0.575f, 0.202f, 0.593f, false, 0.02f, 0.593f));
        Assert.Equal(MantleEnd.OnLedge, MantleWalk.End(0.538f, 0.266f, 0.664f, true, 0f, 0.664f));
    }

    [Fact]
    public void NeverClears_HitsTheDeadline()
    {
        Assert.Equal(MantleEnd.Deadline, MantleWalk.End(0f, -0.2f, -0.2f, true, 0f, -0.2f));
        Assert.Equal(MantleEnd.None, MantleWalk.End(0.01f, -0.2f, -0.2f, true, 0f, -0.2f));
        Assert.Equal(MantleEnd.Deadline, MantleWalk.End(-0.5f, -0.2f, -0.2f, true, 0f, -0.2f));
    }

    [Fact]
    public void NarrowLedge_StopsAtOnce()
    {
        Assert.Equal(
            MantleEnd.OnLedge,
            MantleWalk.End(MantleWalk.Deadline, 0.3f, 0.5f, true, 0f, 0.5f)
        );
    }

    [Fact]
    public void StallFrame_KeepsWalking()
    {
        // mantle-7 at 0.378 s: grounded, but behind the face and below the top
        Assert.Equal(MantleEnd.None, MantleWalk.End(1.12f, -0.235f, -0.149f, true, 0f, -0.149f));
    }

    [Fact]
    public void AirborneHop_CountsOnlyWithinTheGrace()
    {
        Assert.Equal(MantleEnd.OnLedge, MantleWalk.End(0.5f, 0.369f, 0.743f, false, 0.03f, 0.743f));
        Assert.Equal(MantleEnd.None, MantleWalk.End(0.5f, 0.369f, 0.743f, false, 0.3f, 0.743f));
    }

    [Fact]
    public void PastTheLipButBelowTheTop_KeepsWalking()
    {
        Assert.Equal(MantleEnd.None, MantleWalk.End(1f, 0.3f, -0.1f, true, 0f, -0.1f));
    }

    [Fact]
    public void OnTheLedge_WinsAtTheDeadline()
    {
        Assert.Equal(MantleEnd.OnLedge, MantleWalk.End(0f, 0.3f, 0.5f, true, 0f, 0.5f));
    }

    [Fact]
    public void SlidBackDown_EndsTheWalk()
    {
        // got 0.1 m over the top, then slid 0.35 m back down the face
        Assert.Equal(MantleEnd.Fell, MantleWalk.End(0.8f, 0.1f, -0.25f, true, 0f, 0.1f));
    }

    [Fact]
    public void TippedOffARidge_EndsTheWalk()
    {
        // past the lip, but 0.4 m under its highest: off the far side of a narrow top
        Assert.Equal(MantleEnd.Fell, MantleWalk.End(0.8f, 0.4f, 0.1f, false, 0.4f, 0.5f));
    }

    [Fact]
    public void SmallDip_KeepsWalking()
    {
        Assert.Equal(MantleEnd.None, MantleWalk.End(0.8f, 0.1f, 0.3f, false, 0.1f, 0.5f));
    }
}
