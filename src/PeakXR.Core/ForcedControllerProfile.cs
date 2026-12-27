using System;
using System.Collections.Generic;

namespace PeakXR.Core;

/// <summary>
/// <c>-peakxr-controller-profile index|touch|vive|simple</c> (#213): suggest one interaction profile only, so
/// SteamVR remaps the rig's Index to it and a non-Index layout runs through the real sampler. A diagnostic flag,
/// honoured on every launch.
/// </summary>
public static class ForcedControllerProfile
{
    public const string Flag = "-peakxr-controller-profile";

    /// <summary>A forced profile: its OpenXR feature name (as in OpenXRBackend.Profiles), and the Unity device
    /// name it gives.</summary>
    public sealed record Entry(string Name, string OpenXRFeature, string DeviceName)
    {
        /// <summary>Layouts with a/b and a thumbstick, which the vr.505 drives cover.</summary>
        public bool IndexFamily => Name is "index" or "touch";
    }

    static readonly Entry[] Table =
    {
        new("index", "Valve Index Controller Profile", "Index Controller OpenXR"),
        new("touch", "Oculus Touch Controller Profile", "Oculus Touch Controller OpenXR"),
        new("vive", "HTC Vive Controller Profile", "HTC Vive Controller OpenXR"),
        new("simple", "Khronos Simple Controller Profile", "KHR Simple Controller OpenXR"),
    };

    /// <summary>The profile named after <see cref="Flag"/> in <paramref name="args"/>; null with a null
    /// <paramref name="error"/> when the flag is absent, null with the reason when its value is missing or unknown.</summary>
    public static Entry Parse(IReadOnlyList<string> args, out string error)
    {
        error = null;
        int at = -1;
        for (int i = 0; i < args.Count; i++)
            if (args[i] == Flag)
                at = i;
        if (at < 0)
            return null;
        if (at + 1 >= args.Count)
        {
            error = Flag + " needs a value: index, touch, vive or simple";
            return null;
        }
        string value = args[at + 1];
        foreach (var e in Table)
            if (string.Equals(e.Name, value, StringComparison.OrdinalIgnoreCase))
                return e;
        error = $"unknown controller profile '{value}'; use index, touch, vive or simple";
        return null;
    }
}
