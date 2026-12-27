using System;

namespace PeakXR.Core;

/// <summary><c>Runtime.Mode</c> in PeakXR.Preloader.cfg. Auto starts VR only when it is already available, so a launch
/// without a ready headset plays like vanilla PEAK (#260); the others are the player's explicit choice.</summary>
public enum XRStartMode
{
    Auto,
    OpenXR,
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

/// <summary>What the check for a headset on a running SteamVR found; it never starts SteamVR.</summary>
public enum HeadsetProbe
{
    NotInstalled,

    /// <summary>No vrserver running, or Proton's state -1.</summary>
    NoServer,
    NoHeadset,
    Headset,
    Failed,
    TimedOut,
}

/// <summary>The runtime a launch starts and why.</summary>
public readonly struct XRStartVerdict
{
    public XRStartVerdict(XRStartMode runtime, XRStartReason reason)
    {
        Runtime = runtime;
        Reason = reason;
    }

    /// <summary>OpenXR or Disabled; never Auto.</summary>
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
    public const int ConfigVersion = 2;

    /// <summary>How long Auto waits for Proton's helper to leave <c>state</c> 0 (docs/research/xr-availability.md).</summary>
    public static readonly TimeSpan ProtonWait = TimeSpan.FromSeconds(5);

    /// <summary>How long Auto waits for SteamVR's OpenXR runtime on Windows, spent only while SteamVR runs. A failing
    /// xrCreateInstance took 5.5 s there (#152).</summary>
    public static readonly TimeSpan OpenXRWait = TimeSpan.FromSeconds(10);

    /// <summary>The launch option of the removed OpenVR backend; it counts as -peakxr-openxr.</summary>
    public const string RetiredOpenVRArg = "-peakxr-openvr";

    private const string NoVRArg = "-peakxr-novr";
    private const string OpenXRArg = "-peakxr-openxr";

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
            if (Is(arg, OpenXRArg) || Is(arg, RetiredOpenVRArg))
                flag = XRStartMode.OpenXR;
        }
        return flag ?? config;
    }

    /// <summary>The verdict for an explicit choice; Auto has none, it is detected.</summary>
    public static XRStartVerdict ForChoice(XRStartMode choice) =>
        choice switch
        {
            XRStartMode.Disabled => new XRStartVerdict(XRStartMode.Disabled, XRStartReason.Flat),
            XRStartMode.OpenXR => new XRStartVerdict(XRStartMode.OpenXR, XRStartReason.Forced),
            _ => throw new ArgumentOutOfRangeException(
                nameof(choice),
                choice,
                "Auto is detected, not chosen"
            ),
        };

    /// <summary>A saved Mode from before the OpenVR backend was removed.</summary>
    public static bool IsRetiredMode(string savedMode) => Is(savedMode?.Trim(), "OpenVR");

    /// <summary>
    /// The cfg's mode once stamped with <see cref="ConfigVersion"/>. Before version 1 OpenXR was the default every
    /// install saved, so it becomes Auto: the old default must never count as a forced choice. Version 2 removed
    /// OpenVR: <paramref name="savedOpenVR"/> (<see cref="IsRetiredMode"/>) was a choice for VR, so it becomes a forced
    /// OpenXR. A missing file starts at Auto. <paramref name="changed"/>: the caller saves the cfg (once).
    /// </summary>
    public static XRStartMode Migrate(
        XRStartMode saved,
        bool savedOpenVR,
        int version,
        bool fileExisted,
        out bool changed
    )
    {
        changed = !fileExisted || version < ConfigVersion || savedOpenVR;
        if (!fileExisted)
            return XRStartMode.Auto;
        if (savedOpenVR)
            return XRStartMode.OpenXR;
        // Before version 1 OpenXR was the default every install saved.
        return version < 1 && saved == XRStartMode.OpenXR ? XRStartMode.Auto : saved;
    }

    /// <summary>An XR_RUNTIME_JSON meant for the host's Linux OpenXR loader. Proton 9 and older hand it on to the game,
    /// whose Windows loader would take it over Proton's own runtime and fail.</summary>
    public static bool IsLinuxManifest(string path) =>
        !string.IsNullOrEmpty(path) && path[0] == '/';

    /// <summary>Proton's <c>HKCU\Software\Wine\VR</c> <c>state</c>, the REG_DWORD read as a signed int. Its helper asks
    /// the host's OpenXR runtime for a headset before it sets state 1, and leaves the registry value behind
    /// <paramref name="openXRSystem"/> only when there is one.</summary>
    public static HeadsetProbe FromProton(int state, bool openXRSystem) =>
        state switch
        {
            -1 => HeadsetProbe.NoServer,
            0 => HeadsetProbe.TimedOut,
            1 => openXRSystem ? HeadsetProbe.Headset : HeadsetProbe.NoHeadset,
            _ => HeadsetProbe.Failed,
        };

    /// <summary>xrGetSystem's result: XR_SUCCESS 0, XR_ERROR_FORM_FACTOR_UNAVAILABLE -35.</summary>
    public static HeadsetProbe FromSystem(int result) =>
        result switch
        {
            0 => HeadsetProbe.Headset,
            -35 => HeadsetProbe.NoHeadset,
            _ => HeadsetProbe.Failed,
        };

    /// <summary>Auto's verdict: VR only on a headset a running SteamVR has, the one runtime Auto recognises. Anything
    /// else plays flat.</summary>
    public static XRStartVerdict Detect(HeadsetProbe probe) =>
        probe == HeadsetProbe.Headset
            ? new XRStartVerdict(XRStartMode.OpenXR, XRStartReason.Detected)
            : new XRStartVerdict(XRStartMode.Disabled, XRStartReason.NoHeadset);

    /// <summary>The game restarted for the collector (<see cref="IncrementalGc.RelaunchedArg"/>) reuses the verdict
    /// its parent left in <see cref="EnvVar"/> and <c>PEAKXR_RUNTIME</c>, so it probes nothing. False unless both
    /// values name a reason and a runtime (OpenXR or Disabled).</summary>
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

    private static bool Is(string value, string expected) =>
        string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);
}
