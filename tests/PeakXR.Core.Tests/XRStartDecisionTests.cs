namespace PeakXR.Core.Tests;

public class XRStartDecisionTests
{
    private static string[] Args(string line) => $"PEAK.exe {line}".Split(' ');

    [Theory]
    [InlineData(XRStartMode.Auto, "-peakxr-openxr -peakxr-novr", XRStartMode.Disabled)]
    [InlineData(XRStartMode.OpenVR, "-peakxr-novr -peakxr-openvr", XRStartMode.Disabled)]
    [InlineData(XRStartMode.OpenXR, "-peakxr-novr", XRStartMode.Disabled)]
    [InlineData(XRStartMode.Auto, "-peakxr-openxr -peakxr-openvr", XRStartMode.OpenVR)]
    [InlineData(XRStartMode.Disabled, "-peakxr-openvr -peakxr-openxr", XRStartMode.OpenXR)]
    [InlineData(XRStartMode.Auto, " -PEAKXR-OpenVR ", XRStartMode.OpenVR)]
    [InlineData(XRStartMode.Auto, "-PEAKXR-NOVR", XRStartMode.Disabled)]
    [InlineData(XRStartMode.Auto, "", XRStartMode.Auto)]
    [InlineData(XRStartMode.Auto, "+connect_lobby 123", XRStartMode.Auto)]
    [InlineData(XRStartMode.Disabled, "", XRStartMode.Disabled)]
    [InlineData(XRStartMode.OpenXR, "", XRStartMode.OpenXR)]
    [InlineData(XRStartMode.OpenVR, "", XRStartMode.OpenVR)]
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
        Assert.Equal(XRStartMode.OpenVR, XRStartDecision.Choose(XRStartMode.OpenVR, null));

    [Theory]
    [InlineData(XRStartMode.Disabled, XRStartMode.Disabled, XRStartReason.Flat)]
    [InlineData(XRStartMode.OpenXR, XRStartMode.OpenXR, XRStartReason.Forced)]
    [InlineData(XRStartMode.OpenVR, XRStartMode.OpenVR, XRStartReason.Forced)]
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
    // The old default was OpenXR: it never counts as a forced choice.
    [InlineData(XRStartMode.OpenXR, 0, true, XRStartMode.Auto, true)]
    [InlineData(XRStartMode.OpenVR, 0, true, XRStartMode.OpenVR, true)]
    [InlineData(XRStartMode.Disabled, 0, true, XRStartMode.Disabled, true)]
    [InlineData(XRStartMode.Auto, 0, false, XRStartMode.Auto, true)]
    [InlineData(XRStartMode.OpenXR, 1, true, XRStartMode.OpenXR, false)]
    [InlineData(XRStartMode.Auto, 1, true, XRStartMode.Auto, false)]
    [InlineData(XRStartMode.Disabled, 2, true, XRStartMode.Disabled, false)]
    public void Migrate_StampsOldFilesOnce(
        XRStartMode saved,
        int version,
        bool fileExisted,
        XRStartMode expected,
        bool expectedChanged
    )
    {
        Assert.Equal(
            expected,
            XRStartDecision.Migrate(saved, version, fileExisted, out bool changed)
        );
        Assert.Equal(expectedChanged, changed);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(-1, OpenVRProbe.NoServer)]
    [InlineData(0, null)]
    [InlineData(1, null)]
    [InlineData(7, null)]
    public void FromProtonState_OnlyAFailedInitDecides(int? state, OpenVRProbe? expected) =>
        Assert.Equal(expected, XRStartDecision.FromProtonState(state));

    [Fact]
    public void FromProtonState_ReadsTheRegistryDwordAsSigned() =>
        Assert.Equal(
            OpenVRProbe.NoServer,
            XRStartDecision.FromProtonState(unchecked((int)0xFFFFFFFFu))
        );

    private const string SteamVRRoot = @"C:\Program Files (x86)\Steam\steamapps\common\SteamVR";

    private static string Manifest(string libraryPath, string name = "Runtime") =>
        $$"""{ "file_format_version": "1.0.0", "runtime": { "name": "{{name}}", "library_path": "{{libraryPath}}" } }""";

    [Theory]
    // Inside the SteamVR folder that VR_GetRuntimePath reports, whatever the separators or case.
    [InlineData(
        SteamVRRoot + @"\custom.json",
        @"bin\\win64\\vrclient_x64.dll",
        "Runtime",
        SteamVRRoot,
        XRRuntimeKind.SteamVR
    )]
    [InlineData(
        @"c:/program files (x86)/steam/steamapps/common/steamvr/custom.json",
        "vrclient_x64.dll",
        "Runtime",
        SteamVRRoot + @"\",
        XRRuntimeKind.SteamVR
    )]
    [InlineData(
        @"D:\SteamVR\steamxr_win64.json",
        "vrclient_x64.dll",
        "Runtime",
        null,
        XRRuntimeKind.SteamVR
    )]
    [InlineData(@"D:\vr\a.json", "vrclient_x64.dll", "SteamVR", "", XRRuntimeKind.SteamVR)]
    // A sibling folder that only shares the prefix is not inside it.
    [InlineData(
        SteamVRRoot + @"2\custom.json",
        "vrclient_x64.dll",
        "Runtime",
        SteamVRRoot,
        XRRuntimeKind.Other
    )]
    // The library name behind escaped backslashes.
    [InlineData(
        @"D:\vr\a.json",
        @"C:\\SteamVR\\bin\\steamxr_x64.dll",
        "Runtime",
        null,
        XRRuntimeKind.SteamVR
    )]
    [InlineData(
        @"D:\vr\a.json",
        @"C:\\SteamVR\\bin\\\u0073teamxr_x64.dll",
        "Runtime",
        null,
        XRRuntimeKind.SteamVR
    )]
    [InlineData(
        @"C:\windows\system32\wineopenxr64.json",
        "runtime.dll",
        "Wine OpenXR",
        null,
        XRRuntimeKind.Wine
    )]
    [InlineData(@"C:\vr\runtime.json", "WINEOPENXR.dll", "Runtime", null, XRRuntimeKind.Wine)]
    // Virtual Desktop, Meta, and Linux runtimes a Windows game cannot load.
    [InlineData(
        @"C:\Program Files\Virtual Desktop Streamer\OpenXR\virtualdesktop-openxr.json",
        @"virtualdesktop-openxr.dll",
        "VirtualDesktopXR",
        SteamVRRoot,
        XRRuntimeKind.Other
    )]
    [InlineData(
        @"C:\Program Files\Oculus\Support\oculus-runtime\oculus_openxr_64.json",
        @".\\LibOVRRT64_1.dll",
        "Oculus",
        SteamVRRoot,
        XRRuntimeKind.Other
    )]
    [InlineData(
        "/usr/share/openxr/1/openxr_wivrn.json",
        "../../../lib/wivrn/libopenxr_wivrn.so",
        "WiVRn",
        null,
        XRRuntimeKind.Other
    )]
    [InlineData(@"C:\vr\monado.json", "/usr/lib/libmonado.so", "Monado", null, XRRuntimeKind.Other)]
    // A Linux SteamVR manifest is still one the Windows loader cannot use.
    [InlineData(
        "/home/x/.steam/steam/steamapps/common/SteamVR/steamxr_linux64.json",
        "bin/linux64/vrclient.so",
        "SteamVR",
        "/home/x/.steam/steam/steamapps/common/SteamVR",
        XRRuntimeKind.Other
    )]
    public void Classify_NamesTheActiveRuntime(
        string manifestPath,
        string libraryPath,
        string name,
        string openVRRuntimePath,
        XRRuntimeKind expected
    ) =>
        Assert.Equal(
            expected,
            XRStartDecision.Classify(manifestPath, Manifest(libraryPath, name), openVRRuntimePath)
        );

    // The manifests as shipped (docs/research/xr-availability.md): Proton's has no name; SteamVR's library is relative.
    [Theory]
    [InlineData(
        @"C:\openxr\wineopenxr64.json",
        """{"runtime": {"library_path": "C:\\windows\\system32\\wineopenxr.dll"}}""",
        XRRuntimeKind.Wine
    )]
    [InlineData(
        SteamVRRoot + @"\steamxr_win64.json",
        """{ "file_format_version": "1.0.0", "runtime": { "library_path": "bin\\vrclient_x64.dll", "name": "SteamVR", "VALVE_runtime_is_steamvr": true } }""",
        XRRuntimeKind.SteamVR
    )]
    public void Classify_TheShippedManifests(
        string manifestPath,
        string manifestText,
        XRRuntimeKind expected
    ) => Assert.Equal(expected, XRStartDecision.Classify(manifestPath, manifestText, SteamVRRoot));

    [Theory]
    [InlineData(null, "{}")]
    [InlineData("", "{}")]
    [InlineData(@"C:\vr\a.json", null)]
    [InlineData(@"C:\vr\a.json", "")]
    public void Classify_NoValueOrNoFileIsNone(string manifestPath, string manifestText) =>
        Assert.Equal(
            XRRuntimeKind.None,
            XRStartDecision.Classify(manifestPath, manifestText, SteamVRRoot)
        );

    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{ "runtime": { "name": "SteamVR" } }""")]
    [InlineData("""{ "library_path": "steamxr.dll" }""")]
    [InlineData("""{ "runtime": { "name": "x", "library_path": "bad\q.dll" } }""")]
    public void Classify_NoRuntimeOrNoLibraryIsUnreadable(string manifestText) =>
        Assert.Equal(
            XRRuntimeKind.Unreadable,
            XRStartDecision.Classify(
                SteamVRRoot + @"\steamxr_win64.json",
                manifestText,
                SteamVRRoot
            )
        );

    [Theory]
    [InlineData(XRRuntimeKind.SteamVR, XRStartMode.OpenXR)]
    [InlineData(XRRuntimeKind.Wine, XRStartMode.OpenXR)]
    [InlineData(XRRuntimeKind.None, XRStartMode.OpenVR)]
    [InlineData(XRRuntimeKind.Other, XRStartMode.OpenVR)]
    [InlineData(XRRuntimeKind.Unreadable, XRStartMode.OpenVR)]
    public void Detect_AHeadsetStartsVR_OpenXROnlyThroughSteamVR(
        XRRuntimeKind kind,
        XRStartMode runtime
    )
    {
        XRStartVerdict verdict = XRStartDecision.Detect(OpenVRProbe.Headset, kind);
        Assert.Equal(runtime, verdict.Runtime);
        Assert.Equal(XRStartReason.Detected, verdict.Reason);
    }

    public static TheoryData<OpenVRProbe, XRRuntimeKind> NoHeadsetCases()
    {
        var cases = new TheoryData<OpenVRProbe, XRRuntimeKind>();
        foreach (
            OpenVRProbe probe in new[]
            {
                OpenVRProbe.NoServer,
                OpenVRProbe.NoHeadset,
                OpenVRProbe.NotInstalled,
                OpenVRProbe.Failed,
                OpenVRProbe.TimedOut,
            }
        )
        foreach (XRRuntimeKind kind in Enum.GetValues<XRRuntimeKind>())
            cases.Add(probe, kind);
        return cases;
    }

    [Theory]
    [MemberData(nameof(NoHeadsetCases))]
    public void Detect_AnythingButAHeadsetPlaysFlat(OpenVRProbe probe, XRRuntimeKind kind)
    {
        XRStartVerdict verdict = XRStartDecision.Detect(probe, kind);
        Assert.Equal(XRStartMode.Disabled, verdict.Runtime);
        Assert.Equal(XRStartReason.NoHeadset, verdict.Reason);
    }

    [Theory]
    [InlineData("Detected", "OpenXR", XRStartReason.Detected, XRStartMode.OpenXR)]
    [InlineData(" forced ", "openvr", XRStartReason.Forced, XRStartMode.OpenVR)]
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
        Assert.Equal(1, XRStartDecision.ConfigVersion);
    }
}

public class XRStartDecisionBudgetTests
{
    // #260: under Proton a running headset's Background init took 2133-2185 ms, after a 1.8-3.5 s Proton wait.
    [Fact]
    public void OpenVRWait_IsItsOwn_WithRoomForASlowerInit() =>
        Assert.True(XRStartDecision.OpenVRWait >= TimeSpan.FromSeconds(4));

    [Fact]
    public void DetectLimit_IsTheProtonWaitPlusTheOpenVRWait_AndStaysBounded()
    {
        Assert.Equal(
            XRStartDecision.ProtonWait + XRStartDecision.OpenVRWait,
            XRStartDecision.DetectLimit
        );
        Assert.True(XRStartDecision.DetectLimit <= TimeSpan.FromSeconds(10));
    }
}
