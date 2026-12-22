using System;
using System.Collections.Generic;

namespace PeakXR.Core;

/// <summary>
/// The folders SteamVR may be installed in, best first, so a Steam Frame can be drawn from the player's own copy (#467).
/// </summary>
public static class SteamVRFolder
{
    /// <summary>Where the Steam Frame's controller models sit below SteamVR's folder.</summary>
    public const string FrameModels = "drivers/frame_controller/resources/rendermodels";

    /// <summary>
    /// The OpenVR path registry names the folder on Windows. Proton puts a stub there (<c>C:\vrclient</c>, no models),
    /// so the host's folder follows: from Proton's own variable, then from the registry in the host's home, which
    /// still names SteamVR when another runtime is active. A folder may be listed twice or not exist.
    /// </summary>
    /// <param name="localAppData">Windows' local application data folder.</param>
    /// <param name="protonRuntime">Proton's <c>PROTON_VR_RUNTIME</c>.</param>
    /// <param name="unixHome">The host's home folder (<see cref="MpDir.UnixHome"/>).</param>
    /// <param name="windows">Whether the process sees Windows paths, as it does under Proton.</param>
    /// <param name="read">A text file, or null when it is missing or unreadable.</param>
    public static IEnumerable<string> Candidates(
        string localAppData,
        string protonRuntime,
        string unixHome,
        bool windows,
        Func<string, string> read
    )
    {
        if (!string.IsNullOrEmpty(localAppData))
            foreach (var folder in Runtimes(read(localAppData + "/openvr/openvrpaths.vrpath")))
                yield return MpDir.ToNative(folder, windows);

        if (!string.IsNullOrEmpty(protonRuntime))
            yield return MpDir.ToNative(protonRuntime, windows);

        if (string.IsNullOrEmpty(unixHome))
            yield break;
        var hostFile = unixHome.TrimEnd('/') + "/.config/openvr/openvrpaths.vrpath";
        foreach (var folder in Runtimes(read(MpDir.ToNative(hostFile, windows))))
            yield return MpDir.ToNative(folder, windows);
    }

    /// <summary>The <c>runtime</c> folders of an <c>openvrpaths.vrpath</c>; none when it is missing or broken.</summary>
    static List<string> Runtimes(string json)
    {
        var folders = new List<string>();
        if (json == null)
            return folders;
        object root;
        try
        {
            root = MiniJson.Parse(json);
        }
        catch (FormatException)
        {
            return folders;
        }
        if (
            root is Dictionary<string, object> file
            && file.TryGetValue("runtime", out var runtime)
            && runtime is List<object> entries
        )
            foreach (var entry in entries)
                if (entry is string { Length: > 0 } folder)
                    folders.Add(folder);
        return folders;
    }
}
