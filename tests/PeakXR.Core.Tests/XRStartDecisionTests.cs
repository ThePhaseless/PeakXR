namespace PeakXR.Core.Tests;

public class XRStartDecisionTests
{
    private static string[] Args(string line) => $"PEAK.exe {line}".Split(' ');

    [Theory]
    [InlineData(XRStartMode.Auto, "-peakxr-openxr -peakxr-novr", XRStartMode.Disabled)]
    [InlineData(XRStartMode.OpenXR, "-peakxr-novr -peakxr-openvr", XRStartMode.Disabled)]
    [InlineData(XRStartMode.Auto, "-peakxr-openvr -peakxr-novr", XRStartMode.Disabled)]
    [InlineData(XRStartMode.OpenXR, "-peakxr-novr", XRStartMode.Disabled)]
    [InlineData(XRStartMode.Auto, "-peakxr-openxr -peakxr-openvr", XRStartMode.OpenXR)]
    [InlineData(XRStartMode.Disabled, "-peakxr-openvr -peakxr-openxr", XRStartMode.OpenXR)]
    // The retired OpenVR flag asked for VR, so it still forces it.
    [InlineData(XRStartMode.Auto, "-peakxr-openvr", XRStartMode.OpenXR)]
    [InlineData(XRStartMode.Auto, " -PEAKXR-OpenVR ", XRStartMode.OpenXR)]
    [InlineData(XRStartMode.Auto, "-PEAKXR-NOVR", XRStartMode.Disabled)]
    [InlineData(XRStartMode.Auto, "", XRStartMode.Auto)]
    [InlineData(XRStartMode.Auto, "+connect_lobby 123", XRStartMode.Auto)]
    [InlineData(XRStartMode.Disabled, "", XRStartMode.Disabled)]
    [InlineData(XRStartMode.OpenXR, "", XRStartMode.OpenXR)]
    public void Choose_NoVRWins_ThenTheLastRuntimeFlag_ThenTheConfig(
        XRStartMode config,
        string args,
        XRStartMode expected
    ) => Assert.Equal(expected, XRStartDecision.Choose(config, Args(args)));

    [Fact]
    public void Choose_TrimsEachArgument() =>
        Assert.Equal(
            XRStartMode.OpenXR,
            XRStartDecision.Choose(XRStartMode.Auto, ["PEAK.exe", "  -peakxr-openxr\t", null])
        );

    [Fact]
    public void Choose_WithoutArgumentsKeepsTheConfig() =>
        Assert.Equal(XRStartMode.OpenXR, XRStartDecision.Choose(XRStartMode.OpenXR, null));

    [Theory]
    [InlineData(XRStartMode.Disabled, XRStartMode.Disabled, XRStartReason.Flat)]
    [InlineData(XRStartMode.OpenXR, XRStartMode.OpenXR, XRStartReason.Forced)]
    public void ForChoice_AnExplicitChoiceIsFlatOrForced(
        XRStartMode choice,
        XRStartMode runtime,
        XRStartReason reason
    )
    {
        XRStartVerdict verdict = XRStartDecision.ForChoice(choice);
        Assert.Equal(runtime, verdict.Runtime);
        Assert.Equal(reason, verdict.Reason);
    }

    [Fact]
    public void ForChoice_AutoIsDetectedNotChosen() =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            XRStartDecision.ForChoice(XRStartMode.Auto)
        );

    [Theory]
    [InlineData("OpenVR", true)]
    [InlineData(" openvr ", true)]
    [InlineData("OpenXR", false)]
    [InlineData(null, false)]
    public void IsRetiredMode_IsTheSavedOpenVR(string savedMode, bool expected) =>
        Assert.Equal(expected, XRStartDecision.IsRetiredMode(savedMode));

    [Theory]
    [InlineData("/home/x/.steam/steam/steamapps/common/SteamVR/steamxr_linux64.json", true)]
    [InlineData("/usr/share/openxr/1/openxr_wivrn.json", true)]
    [InlineData(@"C:\openxr\wineopenxr64.json", false)]
    [InlineData(@"C:\Program Files (x86)\Steam\steamapps\common\SteamVR\steamxr_win64.json", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsLinuxManifest_IsAPathTheWindowsLoaderCannotUse(string path, bool expected) =>
        Assert.Equal(expected, XRStartDecision.IsLinuxManifest(path));

    [Theory]
    // The default before version 1 was OpenXR: it never counts as a forced choice.
    [InlineData(XRStartMode.OpenXR, false, 0, true, XRStartMode.Auto, true)]
    [InlineData(XRStartMode.Disabled, false, 0, true, XRStartMode.Disabled, true)]
    [InlineData(XRStartMode.Auto, false, 0, false, XRStartMode.Auto, true)]
    [InlineData(XRStartMode.OpenXR, false, 1, true, XRStartMode.OpenXR, true)]
    [InlineData(XRStartMode.Auto, false, 1, true, XRStartMode.Auto, true)]
    [InlineData(XRStartMode.Disabled, false, 1, true, XRStartMode.Disabled, true)]
    [InlineData(XRStartMode.OpenXR, false, 2, true, XRStartMode.OpenXR, false)]
    [InlineData(XRStartMode.Disabled, false, 2, true, XRStartMode.Disabled, false)]
    // BepInEx cannot parse a saved OpenVR and hands over the default, Auto.
    [InlineData(XRStartMode.Auto, true, 0, true, XRStartMode.OpenXR, true)]
    [InlineData(XRStartMode.Auto, true, 1, true, XRStartMode.OpenXR, true)]
    [InlineData(XRStartMode.Auto, true, 2, true, XRStartMode.OpenXR, true)]
    public void Migrate_StampsOldFilesOnce(
        XRStartMode saved,
        bool savedOpenVR,
        int version,
        bool fileExisted,
        XRStartMode expected,
        bool expectedChanged
    )
    {
        Assert.Equal(
            expected,
            XRStartDecision.Migrate(saved, savedOpenVR, version, fileExisted, out bool changed)
        );
        Assert.Equal(expectedChanged, changed);
    }

    [Theory]
    [InlineData(-1, true, HeadsetProbe.NoServer)]
    // The registry's REG_DWORD, read as signed.
    [InlineData(unchecked((int)0xFFFFFFFFu), false, HeadsetProbe.NoServer)]
    [InlineData(0, false, HeadsetProbe.TimedOut)]
    [InlineData(0, true, HeadsetProbe.TimedOut)]
    [InlineData(1, true, HeadsetProbe.Headset)]
    [InlineData(1, false, HeadsetProbe.NoHeadset)]
    [InlineData(7, true, HeadsetProbe.Failed)]
    public void FromProton_AHeadsetNeedsStateOneAndTheOpenXRSystem(
        int state,
        bool openXRSystem,
        HeadsetProbe expected
    ) => Assert.Equal(expected, XRStartDecision.FromProton(state, openXRSystem));

    [Theory]
    [InlineData(0, HeadsetProbe.Headset)]
    [InlineData(-35, HeadsetProbe.NoHeadset)]
    [InlineData(-2, HeadsetProbe.Failed)]
    public void FromSystem_ReadsTheXrResult(int result, HeadsetProbe expected) =>
        Assert.Equal(expected, XRStartDecision.FromSystem(result));

    [Fact]
    public void Detect_AHeadsetStartsOpenXR()
    {
        XRStartVerdict verdict = XRStartDecision.Detect(HeadsetProbe.Headset);
        Assert.Equal(XRStartMode.OpenXR, verdict.Runtime);
        Assert.Equal(XRStartReason.Detected, verdict.Reason);
    }

    [Theory]
    [InlineData(HeadsetProbe.NotInstalled)]
    [InlineData(HeadsetProbe.NoServer)]
    [InlineData(HeadsetProbe.NoHeadset)]
    [InlineData(HeadsetProbe.Failed)]
    [InlineData(HeadsetProbe.TimedOut)]
    public void Detect_AnythingButAHeadsetPlaysFlat(HeadsetProbe probe)
    {
        XRStartVerdict verdict = XRStartDecision.Detect(probe);
        Assert.Equal(XRStartMode.Disabled, verdict.Runtime);
        Assert.Equal(XRStartReason.NoHeadset, verdict.Reason);
    }

    [Theory]
    [InlineData("Detected", "OpenXR", XRStartReason.Detected, XRStartMode.OpenXR)]
    [InlineData(" forced ", "openxr", XRStartReason.Forced, XRStartMode.OpenXR)]
    [InlineData("NoHeadset", "Disabled", XRStartReason.NoHeadset, XRStartMode.Disabled)]
    [InlineData("Flat", "DISABLED", XRStartReason.Flat, XRStartMode.Disabled)]
    public void TryInherit_TheRestartedGameReusesTheParentsVerdict(
        string envStart,
        string envRuntime,
        XRStartReason reason,
        XRStartMode runtime
    )
    {
        Assert.True(
            XRStartDecision.TryInherit(
                Args("-gc-max-time-slice 3 -peakxr-relaunched"),
                envStart,
                envRuntime,
                out XRStartVerdict verdict
            )
        );
        Assert.Equal(reason, verdict.Reason);
        Assert.Equal(runtime, verdict.Runtime);
    }

    [Theory]
    [InlineData(null, "OpenXR")]
    [InlineData("Detected", null)]
    [InlineData("", "OpenXR")]
    [InlineData("garbage", "OpenXR")]
    [InlineData("Detected", "garbage")]
    [InlineData("2", "OpenXR")]
    [InlineData("Detected", "1")]
    [InlineData("Forced", "OpenVR")]
    // Auto is a choice, never a runtime the parent started.
    [InlineData("Detected", "Auto")]
    public void TryInherit_AMissingOrUnknownValueProbesAgain(string envStart, string envRuntime) =>
        Assert.False(
            XRStartDecision.TryInherit(
                Args("-peakxr-relaunched"),
                envStart,
                envRuntime,
                out XRStartVerdict _
            )
        );

    [Fact]
    public void TryInherit_NeedsTheRelaunchFlag() =>
        Assert.False(
            XRStartDecision.TryInherit(
                Args("-gc-max-time-slice 3"),
                "Detected",
                "OpenXR",
                out XRStartVerdict _
            )
        );

    [Theory]
    [InlineData(null, true, XRStartReason.Forced)]
    [InlineData("", true, XRStartReason.Forced)]
    [InlineData("garbage", true, XRStartReason.Forced)]
    [InlineData(null, false, XRStartReason.Flat)]
    [InlineData("garbage", false, XRStartReason.Flat)]
    [InlineData("3", false, XRStartReason.Flat)]
    public void Parse_AnOlderPreloaderCountsAsForcedWhenItAskedForARuntime(
        string envStart,
        bool runtimeRequested,
        XRStartReason expected
    ) => Assert.Equal(expected, XRStartDecision.Parse(envStart, runtimeRequested));

    [Fact]
    public void Parse_EachReasonRoundTrips()
    {
        foreach (XRStartReason reason in Enum.GetValues<XRStartReason>())
        {
            Assert.Equal(reason, XRStartDecision.Parse(reason.ToString(), true));
            Assert.Equal(reason, XRStartDecision.Parse(reason.ToString(), false));
        }
    }

    [Fact]
    public void TheContractNamesStayPut()
    {
        Assert.Equal("PEAKXR_START", XRStartDecision.EnvVar);
        Assert.Equal(2, XRStartDecision.ConfigVersion);
    }
}

public class XRStartDecisionBudgetTests
{
    // #152: a failing xrCreateInstance took 5.5 s on Windows.
    [Fact]
    public void OpenXRWait_OutlastsAFailingRuntime_AndStaysBounded() =>
        Assert.InRange(
            XRStartDecision.OpenXRWait,
            TimeSpan.FromSeconds(6),
            TimeSpan.FromSeconds(10)
        );
}
