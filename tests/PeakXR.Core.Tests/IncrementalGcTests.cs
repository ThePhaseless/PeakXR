namespace PeakXR.Core.Tests;

public class IncrementalGcTests
{
    private const string Stock =
        "gfx-enable-gfx-jobs=1\nwait-for-native-debugger=0\nbuild-guid=abc\n";

    [Theory]
    [InlineData("a=1\nb=2\n", "a=1\nb=2\ngc-max-time-slice=3\n")]
    [InlineData("a=1\r\nb=2\r\n", "a=1\r\nb=2\r\ngc-max-time-slice=3\r\n")]
    [InlineData("a=1\nb=2", "a=1\nb=2\ngc-max-time-slice=3")]
    [InlineData("a=1\r\nb=2", "a=1\r\nb=2\r\ngc-max-time-slice=3")]
    [InlineData("", "gc-max-time-slice=3\n")]
    public void AddLine_AppendsInTheFilesLineEnding_AndRemoveLineGivesTheFileBack(
        string text,
        string expected
    )
    {
        Assert.Equal(expected, IncrementalGc.AddLine(text));
        Assert.Equal(text, IncrementalGc.RemoveLine(expected));
    }

    [Theory]
    [InlineData("a=1\ngc-max-time-slice=3\n")]
    [InlineData("gc-max-time-slice=10\r\na=1\r\n")]
    [InlineData("a=1\n  GC-Max-Time-Slice=0")]
    public void AddLine_LeavesAFileThatHasTheKey(string text) =>
        Assert.Null(IncrementalGc.AddLine(text));

    [Theory]
    [InlineData(Stock)]
    [InlineData("a=1\ngc-max-time-slice=10\n")]
    [InlineData("a=1\ngc-max-time-slice=3 \n")]
    [InlineData("a=1\n#gc-max-time-slice=3\n")]
    [InlineData("")]
    [InlineData(null)]
    public void RemoveLine_TouchesOnlyTheExactLine(string text) =>
        Assert.Null(IncrementalGc.RemoveLine(text));

    [Fact]
    public void RemoveLine_KeepsEveryOtherLineWhereverTheLineSits() =>
        Assert.Equal(
            "a=1\r\nb=2\r\n",
            IncrementalGc.RemoveLine("a=1\r\ngc-max-time-slice=3\r\nb=2\r\n")
        );

    [Theory]
    // Off removes, whatever else holds.
    [InlineData("Off", true, true, "", IncrementalGcStep.Remove)]
    [InlineData("Off", false, false, "-peakxr-selftest", IncrementalGcStep.Remove)]
    // Any case, and the usual off words.
    [InlineData("off", false, true, "", IncrementalGcStep.Remove)]
    [InlineData(" FALSE ", true, true, "", IncrementalGcStep.Remove)]
    [InlineData("disabled", false, true, "", IncrementalGcStep.Remove)]
    // Unknown or empty: never edit the file or restart against what the player may have meant.
    [InlineData("nonsense", false, true, "", IncrementalGcStep.None)]
    [InlineData("", false, true, "", IncrementalGcStep.None)]
    [InlineData("Offf", false, true, "-peakxr-incgc-test", IncrementalGcStep.None)]
    // Already incremental: nothing to do.
    [InlineData("Auto", true, true, "", IncrementalGcStep.None)]
    [InlineData("Auto", true, true, "-peakxr-relaunched", IncrementalGcStep.None)]
    // The player's first VR launch.
    [InlineData("Auto", false, true, "", IncrementalGcStep.AddAndRestart)]
    [InlineData("auto", false, true, "", IncrementalGcStep.AddAndRestart)]
    [InlineData("Auto", false, true, "+connect_lobby 123", IncrementalGcStep.AddAndRestart)]
    [InlineData("NoRestart", false, true, "", IncrementalGcStep.Add)]
    [InlineData("no restart", false, true, "", IncrementalGcStep.Add)]
    // Never twice.
    [InlineData(
        "Auto",
        false,
        true,
        "-gc-max-time-slice 3 -peakxr-relaunched",
        IncrementalGcStep.StillOff
    )]
    [InlineData("Auto", false, true, "-gc-max-time-slice 3", IncrementalGcStep.Add)]
    // Flat removes PeakXR's line; test launches only with the test flag.
    [InlineData("Auto", false, false, "", IncrementalGcStep.Remove)]
    [InlineData("Auto", false, false, "-peakxr-selftest", IncrementalGcStep.None)]
    [InlineData("Auto", true, false, "", IncrementalGcStep.Remove)]
    [InlineData("Auto", true, false, "-peakxr-selftest", IncrementalGcStep.None)]
    [InlineData("bogus", false, false, "", IncrementalGcStep.Remove)]
    [InlineData("bogus", true, false, "-peakxr-selftest", IncrementalGcStep.None)]
    [InlineData(
        "bogus",
        false,
        false,
        "-peakxr-selftest -peakxr-incgc-test",
        IncrementalGcStep.Remove
    )]
    [InlineData(
        "Auto",
        true,
        false,
        "-peakxr-selftest -peakxr-incgc-test",
        IncrementalGcStep.Remove
    )]
    [InlineData("NoRestart", true, false, "", IncrementalGcStep.Remove)]
    [InlineData("Auto", false, true, "-peakxr-selftest", IncrementalGcStep.None)]
    [InlineData("Auto", false, true, "-peakxr-mptest", IncrementalGcStep.None)]
    [InlineData("Auto", false, true, "-peakxr-compat", IncrementalGcStep.None)]
    [InlineData(
        "Auto",
        false,
        false,
        "-peakxr-selftest -peakxr-incgc-test",
        IncrementalGcStep.Remove
    )]
    [InlineData(
        "Auto",
        false,
        true,
        "-peakxr-selftest -peakxr-incgc-test",
        IncrementalGcStep.AddAndRestart
    )]
    [InlineData("NoRestart", false, false, "-PEAKXR-INCGC-TEST", IncrementalGcStep.Remove)]
    public void Decide(
        string setting,
        bool incremental,
        bool vr,
        string args,
        IncrementalGcStep expected
    ) =>
        Assert.Equal(
            expected,
            IncrementalGc.Decide(setting, incremental, vr, $"PEAK.exe {args}".Split(' '))
        );

    [Theory]
    [InlineData(null, "Auto")]
    [InlineData("Auto", "Auto")]
    [InlineData(" AUTO ", "Auto")]
    [InlineData("NoRestart", "NoRestart")]
    [InlineData("norestart", "NoRestart")]
    [InlineData("No Restart", "NoRestart")]
    [InlineData("Off", "Off")]
    [InlineData("off", "Off")]
    [InlineData("False", "Off")]
    [InlineData("no", "Off")]
    [InlineData("NONE", "Off")]
    [InlineData("Disabled", "Off")]
    [InlineData("", null)]
    [InlineData("Offf", null)]
    [InlineData("no restartx", null)]
    [InlineData("nonsense", null)]
    public void Choice_ReadsTheSettingInAnyCase_AndUnknownAsNull(string saved, string expected) =>
        Assert.Equal(expected, IncrementalGc.Choice(saved));

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("", "\"\"")]
    [InlineData(@"C:\a b\c.dll", @"""C:\a b\c.dll""")]
    [InlineData(@"C:\a b\", @"""C:\a b\\""")]
    [InlineData(@"C:\ab\", @"C:\ab\")]
    [InlineData("say \"hi\"", @"""say \""hi\""""")]
    [InlineData(@"a\""b", @"""a\\\""b""")]
    public void Quote_FollowsTheWindowsArgvRules(string arg, string expected) =>
        Assert.Equal(expected, IncrementalGc.Quote(arg));

    [Fact]
    public void RelaunchArguments_KeepsEveryArgumentInOrder_DropsTheProgram_AndAddsTheTwo() =>
        Assert.Equal(
            @"--doorstop-enabled true --doorstop-target-assembly ""C:\r2 profile\BepInEx\core\BepInEx.Preloader.dll"" +connect_lobby 109775241 -gc-max-time-slice 3 -peakxr-relaunched",
            IncrementalGc.RelaunchArguments([
                @"C:\Games\PEAK\PEAK.exe",
                "--doorstop-enabled",
                "true",
                "--doorstop-target-assembly",
                @"C:\r2 profile\BepInEx\core\BepInEx.Preloader.dll",
                "+connect_lobby",
                "109775241",
            ])
        );
}
