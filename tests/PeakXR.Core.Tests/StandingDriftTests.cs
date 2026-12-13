namespace PeakXR.Core.Tests;

public class StandingDriftTests
{
    const float Frame = 1f / 72f;

    static void Stand(StandingDrift drift, float gap, float seconds)
    {
        for (float t = 0f; t < seconds; t += Frame)
            drift.Add(gap, true, Frame);
        drift.Add(0f, false, Frame);
    }

    [Fact]
    public void AKeptHop_ReadsAsDrift()
    {
        // Launch n63-lean4 (#356): the view stood 0.003 m over the body until a hop left it 0.024 m over it.
        var drift = new StandingDrift();
        Stand(drift, 0.003f, 1f);
        Stand(drift, 0.024f, 1f);
        Assert.Equal(0.021f, drift.Range, 3);
        Assert.True(drift.Range > StandingDrift.Most);
    }

    [Fact]
    public void AStandThatWasHighAllAlong_IsNoDrift()
    {
        // Launch b53 vfull: 0.012-0.017 m from the first stand to the last.
        var drift = new StandingDrift();
        Stand(drift, 0.012f, 1f);
        Stand(drift, 0.017f, 1f);
        Assert.True(drift.Range <= StandingDrift.Most);
    }

    [Fact]
    public void TheSinkOfALeanAndAGlimpseOfAStand_DoNotCount()
    {
        var drift = new StandingDrift();
        Stand(drift, 0.002f, 1f);
        for (int i = 0; i < 100; i++)
            drift.Add(0.035f, false, Frame);
        Stand(drift, 0.035f, 0.1f);
        Assert.Equal(0f, drift.Range, 4);
        Assert.Equal(1, drift.Stands);
    }

    [Fact]
    public void TheStandStillRunning_Counts()
    {
        var drift = new StandingDrift();
        Stand(drift, 0f, 1f);
        for (int i = 0; i < 72; i++)
            drift.Add(0.02f, true, Frame);
        Assert.Equal(0.02f, drift.Range, 3);
        Assert.Equal(2, drift.Stands);
        drift.Reset();
        Assert.Equal(0, drift.Stands);
        Assert.Equal(0f, drift.Range);
    }
}
