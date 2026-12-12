using System;
using System.Collections.Generic;

namespace PeakXR.Core;

/// <summary>
/// The player's achievements (0 locked, 1 unlocked) and stats as a test run read them, so the run's last step can prove
/// it changed none, whichever way the game writes them (#329). An entry that could not be read keeps its name: what was
/// not compared must show in the note.
/// </summary>
public sealed class ProfileSnapshot
{
    readonly List<string> names = new();
    readonly Dictionary<string, int> values = new(StringComparer.Ordinal);

    /// <summary>Records one entry; null when the platform did not serve it.</summary>
    public void Add(string name, int? value)
    {
        names.Add(name);
        if (value is { } v)
            values[name] = v;
    }

    /// <summary>How many entries were read.</summary>
    public int Read => values.Count;

    /// <summary>Every entry read on both sides whose value differs, as <c>name before -> after</c>; null when
    /// none does.</summary>
    public static string Changes(ProfileSnapshot before, ProfileSnapshot after)
    {
        if (before == null || after == null)
            return null;
        var changed = new List<string>();
        foreach (var name in before.names)
            if (
                before.values.TryGetValue(name, out int was)
                && after.values.TryGetValue(name, out int now)
                && was != now
            )
                changed.Add($"{name} {was} -> {now}");
        return changed.Count > 0 ? string.Join(", ", changed) : null;
    }

    /// <summary>What an unchanged profile's comparison covered. With nothing to compare it says "not checked", which
    /// makes the step a partial pass (<see cref="SelfTestReport.IsPartial"/>).</summary>
    public static string Note(ProfileSnapshot before, ProfileSnapshot after)
    {
        if (before == null)
            return "profile not checked: Steam never served the achievements and stats";
        var unread = new List<string>();
        foreach (var name in before.names)
            if (
                !before.values.ContainsKey(name)
                || after == null
                || !after.values.ContainsKey(name)
            )
                unread.Add(name);
        int compared = before.names.Count - unread.Count;
        if (compared == 0)
            return "profile not checked: Steam served the achievements and stats at the start but not at the end";
        return $"profile unchanged: {compared} of {before.names.Count} achievements and stats compared"
            + (unread.Count > 0 ? ", unreadable: " + string.Join(", ", unread) : "");
    }
}
