using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace PeakXR.Core;

/// <summary>
/// Why no XR runtime started, in words for the title-screen notice. The runtimes say why only in the Unity log
/// (OpenXR's XrResult, OpenVR's EVRInitError), so the bootstrap reads the code from those lines while a runtime
/// initializes and the notice names it: a player who started the game before the headset otherwise gets a flat game
/// with no hint why (#152).
/// </summary>
public static class XRStartFailure
{
    private static readonly Regex OpenXRCode = new(
        @"\bXR_ERROR_[A-Z0-9_]+",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1)
    );

    // The native plugin logs "VRInitError_<name>", Valve's managed loader "Error code: <name>".
    private static readonly Regex OpenVRCode = new(
        @"(?:\bVRInitError_|Could not initialize OpenVR\. Error code: )(?<name>\w+)",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        TimeSpan.FromSeconds(1)
    );

    private static readonly HashSet<string> HeadsetMissing = new(StringComparer.Ordinal)
    {
        "VRInitError_Driver_WirelessHmdNotConnected",
        "VRInitError_Init_HmdNotFound",
        "VRInitError_Init_HmdNotFoundPresenceFailed",
        "VRInitError_Driver_HmdDisplayNotFound",
        "VRInitError_Driver_HmdDisplayNotFoundLaptop",
        "XR_ERROR_FORM_FACTOR_UNAVAILABLE",
    };

    private static readonly HashSet<string> RuntimeMissing = new(StringComparer.Ordinal)
    {
        "VRInitError_Init_InstallationNotFound",
        "VRInitError_Init_PathRegistryNotFound",
        "VRInitError_Steam_SteamInstallationNotFound",
        "XR_ERROR_RUNTIME_UNAVAILABLE",
    };

    /// <summary>The runtime's result code in a Unity log line ("XR_ERROR_...", "VRInitError_..."), or null.</summary>
    public static string ErrorCode(string line)
    {
        if (string.IsNullOrEmpty(line))
            return null;
        var m = OpenXRCode.Match(line);
        if (m.Success)
            return m.Value;
        m = OpenVRCode.Match(line);
        return m.Success ? "VRInitError_" + m.Groups["name"].Value : null;
    }

    /// <summary>The notice text for runtimes that all failed, each with its reason (a result code or a few words).</summary>
    public static string Notice(IReadOnlyList<KeyValuePair<string, string>> failures)
    {
        bool headset = false;
        bool runtime = failures.Count > 0;
        var errors = new StringBuilder();
        foreach (var f in failures)
        {
            headset |= f.Value != null && HeadsetMissing.Contains(f.Value);
            runtime &= f.Value != null && RuntimeMissing.Contains(f.Value);
            errors
                .Append(errors.Length > 0 ? ", " : "")
                .Append(f.Key)
                .Append(": ")
                .Append(f.Value ?? "no error reported");
        }
        string cause =
            headset ? "The headset isn't connected."
            : runtime ? "PeakXR found no VR runtime."
            : "The VR runtime couldn't start.";
        return $"VR didn't start, so the game is running flat. {cause} Connect the headset and turn it on, start "
            + $"SteamVR (or your headset's PC app), then restart the game. ({errors})";
    }
}
