using System;
using System.Text.RegularExpressions;

namespace PeakXR.Core;

/// <summary><c>Runtime.Mode</c> in PeakXR.Preloader.cfg. Auto starts VR only when it is already available, so a launch
/// without a ready headset plays like vanilla PEAK (#260); the others are the player's explicit choice.</summary>
public enum XRStartMode
{
    Auto,
    OpenXR,
    OpenVR,
    Disabled,
}

/// <summary>Why this launch runs the runtime it runs, handed to the plugin through <see cref="XRStartDecision.EnvVar"/>:
/// only a forced start may show the "VR didn't start" notice.</summary>
public enum XRStartReason
{
    /// <summary>The player chose flat play.</summary>
    Flat,

    /// <summary>Auto found no running VR runtime with a headset.</summary>
    NoHeadset,

    /// <summary>Auto found a headset on a running runtime.</summary>
    Detected,

    /// <summary>The player chose a runtime.</summary>
    Forced,
}

/// <summary>What the OpenVR Background probe saw; it never starts SteamVR.</summary>
public enum OpenVRProbe
{
    NotInstalled,

    /// <summary>No vrserver running (VRInitError_Init_NoServerForBackgroundApp, or Proton's state -1).</summary>
    NoServer,
    NoHeadset,
    Headset,
    Failed,
    TimedOut,
}

/// <summary>The active OpenXR runtime, read from its manifest without loading it.</summary>
public enum XRRuntimeKind
{
    None,
    SteamVR,

    /// <summary>Proton's wineopenxr, which forwards to the host runtime while SteamVR runs.</summary>
    Wine,
    Other,
    Unreadable,
}

/// <summary>The runtime a launch starts and why.</summary>
public readonly struct XRStartVerdict
{
    public XRStartVerdict(XRStartMode runtime, XRStartReason reason)
    {
        Runtime = runtime;
        Reason = reason;
    }

    /// <summary>OpenXR, OpenVR or Disabled; never Auto.</summary>
    public XRStartMode Runtime { get; }

    public XRStartReason Reason { get; }
}

/// <summary>
/// The startup decision (#260): an explicit choice wins and probes nothing, Auto turns the probe results into a
/// runtime, and the restarted game reuses its parent's verdict. Pure, so the preloader (which cannot reference Core)
/// and the plugin compile this same file.
/// </summary>
public static class XRStartDecision
{
    /// <summary>Holds an <see cref="XRStartReason"/> name, next to <c>PEAKXR_RUNTIME</c>.</summary>
    public const string EnvVar = "PEAKXR_START";

    /// <summary>The cfg's <c>Runtime.Version</c> once <see cref="Migrate"/> has run.</summary>
    public const int ConfigVersion = 1;

    /// <summary>How long Auto waits for Proton's helper to leave <c>state</c> 0 (docs/research/xr-availability.md).</summary>
    public static readonly TimeSpan ProtonWait = TimeSpan.FromSeconds(5);

    /// <summary>The OpenVR probe's own time, never shared with <see cref="ProtonWait"/>: on Proton a running headset
    /// answered in 2.1-2.2 s after a 1.8-3.5 s Proton wait, so a shared 5 s left a slow PC flat with SteamVR up (#260).</summary>
    public static readonly TimeSpan OpenVRWait = TimeSpan.FromSeconds(4);

    /// <summary>The longest Auto can hold the launch. A launch with SteamVR stopped settles in milliseconds.</summary>
    public static TimeSpan DetectLimit => ProtonWait + OpenVRWait;

    private const string NoVRArg = "-peakxr-novr";
    private const string OpenXRArg = "-peakxr-openxr";
    private const string OpenVRArg = "-peakxr-openvr";

    /// <summary><c>-peakxr-novr</c> beats every other flag, so it always works as an escape hatch; otherwise the last
    /// runtime flag, otherwise the cfg.</summary>
    public static XRStartMode Choose(XRStartMode config, string[] args)
    {
        XRStartMode? flag = null;
        foreach (string raw in args ?? [])
        {
            string arg = raw?.Trim();
            if (Is(arg, NoVRArg))
                return XRStartMode.Disabled;
            if (Is(arg, OpenXRArg))
                flag = XRStartMode.OpenXR;
            else if (Is(arg, OpenVRArg))
                flag = XRStartMode.OpenVR;
        }
        return flag ?? config;
    }

    /// <summary>The verdict for an explicit choice; Auto has none, it is detected.</summary>
    public static XRStartVerdict ForChoice(XRStartMode choice) =>
        choice switch
        {
            XRStartMode.Disabled => new XRStartVerdict(XRStartMode.Disabled, XRStartReason.Flat),
            XRStartMode.OpenXR or XRStartMode.OpenVR => new XRStartVerdict(
                choice,
                XRStartReason.Forced
            ),
            _ => throw new ArgumentOutOfRangeException(
                nameof(choice),
                choice,
                "Auto is detected, not chosen"
            ),
        };

    /// <summary>
    /// The cfg's mode once stamped with <see cref="ConfigVersion"/>. Before version 1 OpenXR was the default every
    /// install saved, so it becomes Auto: the old default must never count as a forced choice. A missing file starts
    /// at Auto. <paramref name="changed"/>: the caller saves the cfg (once).
    /// </summary>
    public static XRStartMode Migrate(
        XRStartMode saved,
        int version,
        bool fileExisted,
        out bool changed
    )
    {
        changed = !fileExisted || version < ConfigVersion;
        if (!fileExisted)
            return XRStartMode.Auto;
        return changed && saved == XRStartMode.OpenXR ? XRStartMode.Auto : saved;
    }

    /// <summary>
    /// Proton's <c>HKCU\Software\Wine\VR</c> <c>state</c> (the REG_DWORD read as a signed int): -1 means its one
    /// Background init failed or SteamVR was not running, so no DLL needs loading. 0 means still initialising (the
    /// caller polls), 1 ready; those, a missing value and anything else leave the decision to the OpenVR probe (null).
    /// </summary>
    public static OpenVRProbe? FromProtonState(int? state) =>
        state == -1 ? OpenVRProbe.NoServer : null;

    private static readonly Regex RuntimeObject = new(
        "\"runtime\"\\s*:\\s*\\{",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1)
    );

    // A JSON string value, escapes included; unescaped afterwards.
    private static readonly Regex LibraryPath = new(
        "\"library_path\"\\s*:\\s*\"(?<value>(?:[^\"\\\\]|\\\\.)*)\"",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        TimeSpan.FromSeconds(1)
    );

    private static readonly Regex RuntimeName = new(
        "\"name\"\\s*:\\s*\"(?<value>(?:[^\"\\\\]|\\\\.)*)\"",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        TimeSpan.FromSeconds(1)
    );

    /// <summary>
    /// The active OpenXR runtime from its manifest <paramref name="manifestPath"/> and text, and the SteamVR folder
    /// <c>VR_GetRuntimePath</c> reported (null or empty when none). Wine is wineopenxr by file name; SteamVR sits in
    /// that folder, is named steamxr*, or calls itself SteamVR. A Linux manifest or library is Other: a Windows game
    /// cannot load it, so a headset there goes through OpenVR.
    /// </summary>
    public static XRRuntimeKind Classify(
        string manifestPath,
        string manifestText,
        string openVRRuntimePath
    )
    {
        if (string.IsNullOrEmpty(manifestPath) || string.IsNullOrEmpty(manifestText))
            return XRRuntimeKind.None;
        Match runtime = RuntimeObject.Match(manifestText);
        if (!runtime.Success)
            return XRRuntimeKind.Unreadable;
        string body = manifestText.Substring(runtime.Index);
        Match library = LibraryPath.Match(body);
        if (!library.Success)
            return XRRuntimeKind.Unreadable;
        string libraryPath;
        string name;
        try
        {
            libraryPath = Regex.Unescape(library.Groups["value"].Value);
            Match named = RuntimeName.Match(body);
            name = named.Success ? Regex.Unescape(named.Groups["value"].Value) : "";
        }
        catch (ArgumentException)
        {
            return XRRuntimeKind.Unreadable;
        }

        string manifestFile = FileName(manifestPath);
        string libraryFile = FileName(libraryPath);
        if (
            manifestPath[0] == '/'
            || (libraryPath.Length > 0 && libraryPath[0] == '/')
            || libraryFile.EndsWith(".so", StringComparison.OrdinalIgnoreCase)
        )
            return XRRuntimeKind.Other;
        if (StartsWith(manifestFile, "wineopenxr") || StartsWith(libraryFile, "wineopenxr"))
            return XRRuntimeKind.Wine;
        if (
            Inside(manifestPath, openVRRuntimePath)
            || StartsWith(manifestFile, "steamxr")
            || StartsWith(libraryFile, "steamxr")
#pragma warning disable CA2249 // the preloader's netstandard2.0 has no Contains(string, StringComparison)
            || name.IndexOf("SteamVR", StringComparison.OrdinalIgnoreCase) >= 0
#pragma warning restore CA2249
        )
            return XRRuntimeKind.SteamVR;
        return XRRuntimeKind.Other;
    }

    // shortcut: no runtime is allow-listed for an xrCreateInstance probe yet (docs/research/xr-availability.md); add the probe with the first entry
    /// <summary>Auto's verdict: VR only on a headset the running OpenVR server tracks, through OpenXR when the active
    /// OpenXR runtime leads to SteamVR, else through OpenVR. Anything else plays flat.</summary>
    public static XRStartVerdict Detect(OpenVRProbe probe, XRRuntimeKind kind)
    {
        if (probe != OpenVRProbe.Headset)
            return new XRStartVerdict(XRStartMode.Disabled, XRStartReason.NoHeadset);
        return new XRStartVerdict(
            kind is XRRuntimeKind.SteamVR or XRRuntimeKind.Wine
                ? XRStartMode.OpenXR
                : XRStartMode.OpenVR,
            XRStartReason.Detected
        );
    }

    /// <summary>The game restarted for the collector (<see cref="IncrementalGc.RelaunchedArg"/>) reuses the verdict
    /// its parent left in <see cref="EnvVar"/> and <c>PEAKXR_RUNTIME</c>, so it probes nothing. False unless both
    /// values name a reason and a runtime (OpenXR, OpenVR or Disabled).</summary>
    public static bool TryInherit(
        string[] args,
        string envStart,
        string envRuntime,
        out XRStartVerdict verdict
    )
    {
        verdict = default;
        bool relaunched = false;
        foreach (string arg in args ?? [])
            relaunched |= Is(arg?.Trim(), IncrementalGc.RelaunchedArg);
        if (
            !relaunched
            || !TryName(envStart, out XRStartReason reason)
            || !TryName(envRuntime, out XRStartMode runtime)
            || runtime == XRStartMode.Auto
        )
            return false;
        verdict = new XRStartVerdict(runtime, reason);
        return true;
    }

    /// <summary>The plugin's read of <see cref="EnvVar"/>. A missing or unknown value comes from an older preloader,
    /// which only asked for a runtime when the player had one set: Forced then, else Flat.</summary>
    public static XRStartReason Parse(string envStart, bool runtimeRequested) =>
        TryName(envStart, out XRStartReason reason) ? reason
        : runtimeRequested ? XRStartReason.Forced
        : XRStartReason.Flat;

    // By name only: Enum.TryParse would also take numbers and undefined values.
    private static bool TryName<T>(string text, out T value)
        where T : struct, Enum
    {
        string trimmed = text?.Trim();
        foreach (string name in Enum.GetNames(typeof(T)))
            if (Is(trimmed, name))
                return Enum.TryParse(name, out value);
        value = default;
        return false;
    }

    private static string FileName(string path) =>
        path.Substring(path.LastIndexOfAny(['/', '\\']) + 1);

    private static bool StartsWith(string text, string prefix) =>
        text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

    // The folder itself or a sibling sharing its prefix is not inside it.
    private static bool Inside(string path, string folder)
    {
        if (string.IsNullOrEmpty(folder))
            return false;
        string root = folder.Replace('/', '\\').TrimEnd('\\') + "\\";
        return root.Length > 1 && StartsWith(path.Replace('/', '\\'), root);
    }

    private static bool Is(string value, string expected) =>
        string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);
}
