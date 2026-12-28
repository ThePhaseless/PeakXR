using System;
using System.Text.RegularExpressions;

namespace PeakXR.Core;

/// <summary>
/// Why OpenXR did not start, in words for the title-screen notice. The runtime says why only in the Unity log (its
/// XrResult), so the bootstrap reads the code from those lines while it initializes and the notice names it: a player
/// who started the game before the headset otherwise gets a flat game with no hint why (#152).
/// </summary>
public static class XRStartFailure
{
    private static readonly Regex OpenXRCode = new(
        @"\bXR_ERROR_[A-Z0-9_]+",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1)
    );

    /// <summary>The runtime's result code in a Unity log line ("XR_ERROR_..."), or null.</summary>
    public static string ErrorCode(string line)
    {
        if (string.IsNullOrEmpty(line))
            return null;
        var m = OpenXRCode.Match(line);
        return m.Success ? m.Value : null;
    }

    /// <summary>The notice text for a failed start and its reason: a result code, a few words, or null.</summary>
    public static string Notice(string error)
    {
        string cause = error switch
        {
            "XR_ERROR_FORM_FACTOR_UNAVAILABLE" => "The headset isn't connected.",
            "XR_ERROR_RUNTIME_UNAVAILABLE" => "PeakXR found no VR runtime.",
            _ => "The VR runtime couldn't start.",
        };
        return $"VR didn't start, so the game is running flat. {cause} Connect the headset and turn it on, start "
            + $"SteamVR (or your headset's PC app), then restart the game. (OpenXR: {error ?? "no error reported"})";
    }
}
