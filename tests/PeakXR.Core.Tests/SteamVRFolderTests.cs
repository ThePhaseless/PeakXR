using System.Collections.Generic;
using System.Linq;

namespace PeakXR.Core.Tests;

public class SteamVRFolderTests
{
    const string Local = @"C:\users\steamuser\AppData\Local";
    const string LocalFile = Local + "/openvr/openvrpaths.vrpath";
    const string Home = "/home/u";
    const string HomeFile = @"Z:\home\u\.config\openvr\openvrpaths.vrpath";
    const string Stub = """{ "runtime": ["C:\\vrclient\\", "C:\\vrclient"], "version": 1 }""";

    static string[] Find(
        string localAppData,
        string protonRuntime,
        string unixHome,
        params (string Path, string Text)[] files
    ) => Find(true, localAppData, protonRuntime, unixHome, files);

    static string[] Find(
        bool windows,
        string localAppData,
        string protonRuntime,
        string unixHome,
        params (string Path, string Text)[] files
    )
    {
        var disk = files.ToDictionary(f => f.Path, f => f.Text);
        return SteamVRFolder
            .Candidates(
                localAppData,
                protonRuntime,
                unixHome,
                windows,
                path => disk.GetValueOrDefault(path)
            )
            .ToArray();
    }

    [Fact]
    public void WindowsNamesItsFolder() =>
        Assert.Equal(
            [@"C:\Program Files (x86)\Steam\steamapps\common\SteamVR"],
            Find(
                Local,
                null,
                null,
                (
                    LocalFile,
                    """{ "config": ["C:\\c"], "runtime": ["C:\\Program Files (x86)\\Steam\\steamapps\\common\\SteamVR"] }"""
                )
            )
        );

    [Fact]
    public void WindowsKeepsTheOrderOfSeveralFoldersAndTheirSpelling() =>
        Assert.Equal(
            [@"D:\Gry żółte\SteamVR", @"C:\Steam VR"],
            Find(
                Local,
                null,
                null,
                (LocalFile, """{ "runtime": ["D:\\Gry żółte\\SteamVR", "C:\\Steam VR"] }""")
            )
        );

    [Fact]
    public void ProtonTriesTheStubThenTheHostsFolderThenTheHomeFile() =>
        Assert.Equal(
            [@"C:\vrclient\", @"C:\vrclient", @"Z:\games\SteamVR", @"Z:\home\u\Steam\SteamVR"],
            Find(
                Local,
                "/games/SteamVR",
                Home,
                (LocalFile, Stub),
                (HomeFile, """{ "runtime": ["/home/u/Steam/SteamVR"] }""")
            )
        );

    /// <summary>The Monado rig moves only XDG_CONFIG_HOME, so the home file still names SteamVR.</summary>
    [Fact]
    public void HomeFileNamesSteamVRWhenTheEnvironmentNamesAnotherRuntime() =>
        Assert.Equal(
            [@"Z:\opt\other-runtime", @"Z:\games\SteamVR"],
            Find(
                Local,
                "/opt/other-runtime",
                Home + "/",
                (HomeFile, """{ "runtime": ["/games/SteamVR"] }""")
            )
        );

    [Fact]
    public void UnixPathsStayAsTheyAreOutsideWindows() =>
        Assert.Equal(
            ["/games/SteamVR", "/home/u/SteamVR"],
            Find(
                false,
                null,
                "/games/SteamVR",
                Home,
                (
                    "/home/u/.config/openvr/openvrpaths.vrpath",
                    """{ "runtime": ["/home/u/SteamVR"] }"""
                )
            )
        );

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("""{ "runtime": ["C:\\a" """)]
    [InlineData("""["C:\\a"]""")]
    [InlineData("null")]
    [InlineData("""{ "version": 1 }""")]
    [InlineData("""{ "runtime": "C:\\a" }""")]
    [InlineData("""{ "runtime": [null, 1, "", ["C:\\a"]] }""")]
    public void AFileThatNamesNothingLeavesTheOtherSources(string text) =>
        Assert.Equal(
            [@"Z:\games\SteamVR"],
            Find(Local, "/games/SteamVR", Home, (LocalFile, text), (HomeFile, text))
        );

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void NothingKnownGivesNothing(string none) => Assert.Empty(Find(none, none, none));
}
