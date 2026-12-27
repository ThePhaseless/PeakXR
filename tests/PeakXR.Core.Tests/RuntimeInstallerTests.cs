using System.IO;
using System.Linq;
using System.Security.Cryptography;
using BepInEx.Logging;
using PeakXR.Preloader;

namespace PeakXR.Core.Tests;

/// <summary>The preloader's file sync, on a temp game data folder: it must never leave a manifest pointing at a
/// native plugin it did not put there, and must only remove files whose bytes are still its own.</summary>
public sealed class RuntimeInstallerTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "peakxr-installer-" + Guid.NewGuid());
    readonly string data;
    readonly string deps;
    readonly ManualLogSource log = new("test");

    public RuntimeInstallerTests()
    {
        data = Directory.CreateDirectory(Path.Combine(root, "PEAK_Data")).FullName;
        deps = Path.Combine(root, "RuntimeDeps");
        var openxr = Directory.CreateDirectory(Path.Combine(deps, "OpenXR")).FullName;
        File.WriteAllText(
            Path.Combine(openxr, RuntimeInstaller.ManifestFileName),
            "{ \"libraryName\": \"UnityOpenXR\" }"
        );
        File.WriteAllText(Path.Combine(openxr, "UnityOpenXR.dll"), "ours");
        File.WriteAllText(Path.Combine(openxr, "openxr_loader.dll"), "loader");
    }

    public void Dispose()
    {
        log.Dispose();
        Directory.Delete(root, true);
    }

    string Dll(string name) => Path.Combine(data, "Plugins", "x86_64", name);

    string Manifest =>
        Path.Combine(data, "UnitySubsystems", "UnityOpenXR", RuntimeInstaller.ManifestFileName);

    string State => Path.Combine(data, RuntimeInstaller.StateFileName);

    RuntimeMode Apply(RuntimeMode mode) => new RuntimeInstaller(data, deps, log).Apply(mode);

    [Fact]
    public void InstallsDllsAndManifest()
    {
        Assert.Equal(RuntimeMode.OpenXR, Apply(RuntimeMode.OpenXR));

        Assert.Equal("ours", File.ReadAllText(Dll("UnityOpenXR.dll")));
        Assert.True(File.Exists(Manifest));
        Assert.Contains("UnityOpenXR.dll", File.ReadAllText(State), StringComparison.Ordinal);
    }

    [Fact]
    public void ForeignDllKeepsTheRuntimeOff()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Dll("x")));
        File.WriteAllText(Dll("openxr_loader.dll"), "another mod's loader");

        Assert.Equal(RuntimeMode.Disabled, Apply(RuntimeMode.OpenXR));

        Assert.Equal("another mod's loader", File.ReadAllText(Dll("openxr_loader.dll")));
        Assert.False(File.Exists(Manifest));
    }

    [Fact]
    public void ForeignDllRemovesTheManifestOfAnEarlierInstall()
    {
        Apply(RuntimeMode.OpenXR);
        File.WriteAllText(Dll("openxr_loader.dll"), "replaced by the user");

        Assert.Equal(RuntimeMode.Disabled, Apply(RuntimeMode.OpenXR));

        Assert.False(File.Exists(Manifest));
        Assert.Equal("replaced by the user", File.ReadAllText(Dll("openxr_loader.dll")));
    }

    [Fact]
    public void DisabledRemovesWhatItInstalledButNotChangedFiles()
    {
        Apply(RuntimeMode.OpenXR);
        File.WriteAllText(Dll("openxr_loader.dll"), "edited");

        Assert.Equal(RuntimeMode.Disabled, Apply(RuntimeMode.Disabled));

        Assert.False(File.Exists(Dll("UnityOpenXR.dll")));
        Assert.False(File.Exists(Manifest));
        Assert.Equal("edited", File.ReadAllText(Dll("openxr_loader.dll")));
        Assert.False(File.Exists(State));
    }

    [Fact]
    public void FilesWrittenBeforeAFailureAreTracked()
    {
        // A folder where the manifest goes makes its copy throw after the DLLs are written.
        Directory.CreateDirectory(Manifest);

        Assert.ThrowsAny<Exception>(() => Apply(RuntimeMode.OpenXR));

        var state = File.ReadAllText(State);
        Assert.Contains("Plugins/x86_64/UnityOpenXR.dll", state, StringComparison.Ordinal);
        Assert.Contains("Plugins/x86_64/openxr_loader.dll", state, StringComparison.Ordinal);
    }

    string OpenVRManifest =>
        Path.Combine(data, "UnitySubsystems", "XRSDKOpenVR", RuntimeInstaller.ManifestFileName);

    /// <summary>The files and state an install from before the OpenVR backend was removed left behind.</summary>
    void InstallOldOpenVR()
    {
        string[] files =
        [
            "Plugins/x86_64/XRSDKOpenVR.dll",
            "Plugins/x86_64/openvr_api.dll",
            "UnitySubsystems/XRSDKOpenVR/UnitySubsystemsManifest.json",
        ];
        var lines = files.Select(rel =>
        {
            var path = Path.Combine(data, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, rel);
            return Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))) + "\t" + rel;
        });
        File.WriteAllLines(State, lines);
    }

    [Fact]
    public void OpenXRRemovesTheRetiredOpenVRFiles()
    {
        InstallOldOpenVR();

        Assert.Equal(RuntimeMode.OpenXR, Apply(RuntimeMode.OpenXR));

        Assert.False(File.Exists(Dll("XRSDKOpenVR.dll")));
        Assert.False(File.Exists(Dll("openvr_api.dll")));
        Assert.False(Directory.Exists(Path.GetDirectoryName(OpenVRManifest)));
        Assert.DoesNotContain(
            "OpenVR",
            File.ReadAllText(State),
            StringComparison.OrdinalIgnoreCase
        );
        Assert.True(File.Exists(Dll("UnityOpenXR.dll")));
        Assert.True(File.Exists(Dll("openxr_loader.dll")));
        Assert.True(File.Exists(Manifest));
    }

    [Fact]
    public void ARetiredFileChangedSinceStays()
    {
        InstallOldOpenVR();
        File.WriteAllText(Dll("openvr_api.dll"), "edited");

        Assert.Equal(RuntimeMode.OpenXR, Apply(RuntimeMode.OpenXR));

        Assert.Equal("edited", File.ReadAllText(Dll("openvr_api.dll")));
        Assert.False(File.Exists(Dll("XRSDKOpenVR.dll")));
        Assert.False(File.Exists(OpenVRManifest));
    }

    [Fact]
    public void DisabledRemovesTheRetiredOpenVRFiles()
    {
        InstallOldOpenVR();

        Assert.Equal(RuntimeMode.Disabled, Apply(RuntimeMode.Disabled));

        Assert.Empty(Directory.GetFiles(data, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void ARetiredFileInUseIsRemovedAtTheNextLaunch()
    {
        InstallOldOpenVR();
        using (File.Open(Dll("openvr_api.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal(RuntimeMode.OpenXR, Apply(RuntimeMode.OpenXR));

        Assert.True(File.Exists(Dll("openvr_api.dll")));
        Assert.Contains("openvr_api.dll", File.ReadAllText(State), StringComparison.Ordinal);

        Assert.Equal(RuntimeMode.OpenXR, Apply(RuntimeMode.OpenXR));

        Assert.False(File.Exists(Dll("openvr_api.dll")));
        Assert.DoesNotContain("openvr_api.dll", File.ReadAllText(State), StringComparison.Ordinal);
    }
}
