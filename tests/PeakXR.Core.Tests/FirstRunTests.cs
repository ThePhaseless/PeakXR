namespace PeakXR.Core.Tests;

public class FirstRunTests
{
    [Theory]
    // vr, testLaunch, titleMainPage, setupDone, practiceOffered
    [InlineData(false, false, true, false, false, FirstRunStep.None)] // flat play
    [InlineData(true, true, true, false, false, FirstRunStep.None)] // self-test or two-client launch
    [InlineData(true, false, false, false, false, FirstRunStep.None)] // not on the title's main page
    [InlineData(true, false, true, false, false, FirstRunStep.Setup)] // fresh config
    [InlineData(true, false, true, true, false, FirstRunStep.PracticeOffer)] // fresh config, setup done
    [InlineData(true, false, true, false, true, FirstRunStep.Setup)] // a 0.4.0 config: offer seen, no setup yet
    [InlineData(true, false, true, true, true, FirstRunStep.None)] // both done
    [InlineData(false, false, true, true, false, FirstRunStep.None)]
    [InlineData(true, true, true, true, false, FirstRunStep.None)]
    public void Next_TruthTable(
        bool vr,
        bool testLaunch,
        bool titleMainPage,
        bool setupDone,
        bool practiceOffered,
        FirstRunStep expected
    )
    {
        Assert.Equal(
            expected,
            FirstRun.Next(vr, testLaunch, titleMainPage, setupDone, practiceOffered)
        );
    }

    [Fact]
    public void UpgradeFrom040_ShowsSetupOnce_ThenNothing()
    {
        Assert.Equal(
            FirstRunStep.Setup,
            FirstRun.Next(true, false, true, setupDone: false, practiceOffered: true)
        );
        Assert.Equal(
            FirstRunStep.None,
            FirstRun.Next(true, false, true, setupDone: true, practiceOffered: true)
        );
    }

    [Fact]
    public void FreshConfig_ShowsSetup_ThenPracticeOffer_ThenNothing()
    {
        Assert.Equal(
            FirstRunStep.Setup,
            FirstRun.Next(true, false, true, setupDone: false, practiceOffered: false)
        );
        Assert.Equal(
            FirstRunStep.PracticeOffer,
            FirstRun.Next(true, false, true, setupDone: true, practiceOffered: false)
        );
        Assert.Equal(
            FirstRunStep.None,
            FirstRun.Next(true, false, true, setupDone: true, practiceOffered: true)
        );
    }
}
