namespace PeakXR.Core.Tests;

public class HeightSessionTests
{
    const float Dt = 1f / 90f;

    static void Watch(HeightSession s, float headY, float seconds, bool seated = false)
    {
        for (float t = 0f; t < seconds; t += Dt)
            s.Watch(headY, seated, Dt);
    }

    [Fact]
    public void FirstScene_Measures()
    {
        var s = new HeightSession();
        Assert.True(s.ShouldMeasure(HeightCause.SceneLoad));
    }

    [Fact]
    public void LaterScenes_KeepTheSessionsHeight()
    {
        var s = new HeightSession();
        s.Measured(1.6f);
        // Seated, kneeling or leaning at the next load: the height is not taken again.
        Watch(s, 1.1f, 30f);
        Assert.False(s.ShouldMeasure(HeightCause.SceneLoad));
    }

    /// <summary>#343: a tall player who recenters lying down (eyes 0.3 m up) keeps the world size they stood in; the
    /// scale used to fall back to a standing adult's 1.65 m.</summary>
    [Fact]
    public void LyingDown_KeepsTheStandingEyeForTheWorldScale()
    {
        var s = new HeightSession();
        s.Stood(0.3f);
        Assert.Equal(HeightCalibration.DefaultStandingEyeHeight, s.StandingEye);
        s.Stood(1.9f);
        s.Stood(0.3f);
        Assert.Equal(1.9f, s.StandingEye);
        s.Stood(float.NaN);
        s.Stood(3f);
        Assert.Equal(1.9f, s.StandingEye);
        s.Stood(1.5f);
        Assert.Equal(1.5f, s.StandingEye);
    }

    [Fact]
    public void Recenter_AlwaysMeasures()
    {
        var s = new HeightSession();
        s.Measured(1.6f);
        Assert.True(s.ShouldMeasure(HeightCause.Recenter));
    }

    [Fact]
    public void AMovedTrackingSpace_RemeasuresAtTheNextLoad()
    {
        // Recentered from the headset's menu on the title, with no body to measure for and no floor to keep.
        var s = new HeightSession();
        s.Measured(-0.4f);
        s.Moved();
        Assert.True(s.ShouldMeasure(HeightCause.SceneLoad));
        s.Measured(0f);
        Assert.False(s.ShouldMeasure(HeightCause.SceneLoad));
    }

    [Fact]
    public void StandingTallerForLong_RemeasuresAtTheNextLoad()
    {
        // Measured kneeling at the first load, then standing for the rest of the level.
        var s = new HeightSession();
        s.Measured(1.1f);
        Watch(s, 1.6f, HeightSession.SustainSeconds + 0.5f);
        Assert.True(s.ShouldMeasure(HeightCause.SceneLoad));
        s.Measured(1.6f);
        Assert.False(s.ShouldMeasure(HeightCause.SceneLoad));
    }

    [Fact]
    public void BriefOrSmallOrSeatedChanges_DoNot()
    {
        var s = new HeightSession();
        s.Measured(1.5f);
        // Standing on tiptoe or a short stretch, a few centimetres taller all along, or taller in seated mode.
        Watch(s, 1.8f, HeightSession.SustainSeconds - 1f);
        Watch(s, 1.5f, 1f);
        Watch(s, 1.8f, HeightSession.SustainSeconds - 1f);
        Watch(s, 1.5f + HeightSession.TallerBy - 0.02f, 60f);
        Watch(s, 1.8f, 60f, seated: true);
        Assert.False(s.ShouldMeasure(HeightCause.SceneLoad));
    }
}
