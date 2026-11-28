using System;
using System.Text;

namespace PeakXR.Core;

/// <summary>What the preloader does about the incremental collector on this launch.</summary>
public enum IncrementalGcStep
{
    None,

    /// <summary>Take PeakXR's line out of boot.config.</summary>
    Remove,

    /// <summary>Add the line; it applies from the next launch.</summary>
    Add,

    /// <summary>Add the line and, when that changed the file, start the game again with the launch argument.</summary>
    AddAndRestart,

    /// <summary>The game was already restarted and the collector is still not incremental: warn, do nothing.</summary>
    StillOff,
}

/// <summary>
/// The rules behind <c>Render.IncrementalGC</c>: Unity reads <c>gc-max-time-slice</c> from boot.config (or the launch
/// argument of the same name) before Mono starts, and nothing can switch the collector later (#6). So PeakXR adds the
/// line and restarts the game once. A flat launch takes PeakXR's line out and never adds it, so flat play keeps the
/// game's own collector (#260). Also compiled into the preloader, which cannot reference Core.
/// </summary>
public static class IncrementalGc
{
    public const string Key = "gc-max-time-slice";

    /// <summary>The only line PeakXR writes, and the only one it removes.</summary>
    public const string Line = Key + "=3";

    /// <summary>Unity reads the space form only: <c>-gc-max-time-slice=3</c> is ignored (#6).</summary>
    public const string LaunchArg = "-" + Key;

    /// <summary>On the restarted game's command line, so it never restarts again.</summary>
    public const string RelaunchedArg = "-peakxr-relaunched";

    /// <summary>Test launches leave boot.config alone unless this asks for the player's path.</summary>
    public const string TestArg = "-peakxr-incgc-test";

    /// <param name="setting">The setting as written (<see cref="Choice"/>); a value it cannot read changes nothing on
    /// a VR launch.</param>
    /// <param name="vr">False when PeakXR starts the game flat: flat takes PeakXR's line out and never adds it,
    /// whatever the setting says.</param>
    public static IncrementalGcStep Decide(string setting, bool incremental, bool vr, string[] args)
    {
        string choice = Choice(setting);
        if (choice == "Off")
            return IncrementalGcStep.Remove;
        bool test =
            Has(args, "-peakxr-selftest")
            || Has(args, "-peakxr-mptest")
            || Has(args, "-peakxr-compat");
        // Before the incremental check: a collector that runs incremental because of PeakXR's line still loses it.
        // Before the unreadable-value check too: removing only PeakXR's line never restarts the game.
        if (!vr)
            return test && !Has(args, TestArg) ? IncrementalGcStep.None : IncrementalGcStep.Remove;
        if (choice == null)
            return IncrementalGcStep.None;
        if (incremental)
            return IncrementalGcStep.None;
        if (Has(args, RelaunchedArg))
            return IncrementalGcStep.StillOff;
        if (test && !Has(args, TestArg))
            return IncrementalGcStep.None;
        // The argument is there and the collector still is not incremental: a restart would add nothing.
        return choice == "NoRestart" || Has(args, LaunchArg)
            ? IncrementalGcStep.Add
            : IncrementalGcStep.AddAndRestart;
    }

    /// <summary>
    /// <c>Render.IncrementalGC</c> as one of the plugin's choices, read in any case: <c>Auto</c> for no saved value,
    /// <c>NoRestart</c> (also <c>no restart</c>), <c>Off</c> for an off word (off, false, no, none, disabled), and null
    /// for anything else. Null changes nothing on a VR launch: a mistyped opt-out must not add the line or restart
    /// the game.
    /// </summary>
    public static string Choice(string saved)
    {
        if (saved == null)
            return "Auto";
        string value = saved.Trim();
        if (Is(value, "Auto"))
            return "Auto";
        if (Is(value, "NoRestart") || Is(value, "no restart"))
            return "NoRestart";
        foreach (string off in OffWords)
            if (Is(value, off))
                return "Off";
        return null;
    }

    private static readonly string[] OffWords = ["Off", "false", "no", "none", "disabled"];

    /// <summary>boot.config with the line added in the file's own line ending, or null when any
    /// <c>gc-max-time-slice</c> key is already there.</summary>
    public static string AddLine(string text)
    {
        text ??= "";
        foreach (string line in text.Split('\n'))
            if (line.TrimStart().StartsWith(Key + "=", StringComparison.OrdinalIgnoreCase))
                return null;
        int end = text.IndexOf('\n');
        string nl = end > 0 && text[end - 1] == '\r' ? "\r\n" : "\n";
        // A file without a final line break gets none, so RemoveLine gives back the same bytes.
        return text.Length == 0 || text[text.Length - 1] == '\n'
            ? text + Line + nl
            : text + nl + Line;
    }

    /// <summary>boot.config without PeakXR's line, or null when it is not there. A line with another value is the
    /// player's own and stays.</summary>
    public static string RemoveLine(string text)
    {
        if (string.IsNullOrEmpty(text))
            return null;
        string[] lines = text.Split('\n');
        var kept = new StringBuilder(text.Length);
        bool found = false;
        bool first = true;
        foreach (string line in lines)
        {
            if (line.TrimEnd('\r') == Line)
            {
                found = true;
                continue;
            }
            if (!first)
                kept.Append('\n');
            first = false;
            kept.Append(line);
        }
        if (!found)
            return null;
        // The line was the last one of a file with no final line break: the rest of its separator goes with it.
        if (lines[lines.Length - 1] == Line && kept.Length > 0 && kept[kept.Length - 1] == '\r')
            kept.Length--;
        return kept.ToString();
    }

    /// <summary>The restarted game's arguments: everything after the program name in <paramref name="args"/>, in
    /// order (mod manager and Steam invite arguments included), then the launch argument and the marker.</summary>
    public static string RelaunchArguments(string[] args)
    {
        var line = new StringBuilder();
        for (int i = 1; i < (args?.Length ?? 0); i++)
            line.Append(Quote(args[i])).Append(' ');
        return line.Append(LaunchArg).Append(" 3 ").Append(RelaunchedArg).ToString();
    }

    /// <summary>One argument as the Windows C runtime splits it back (CommandLineToArgvW rules).</summary>
    public static string Quote(string arg)
    {
        if (!string.IsNullOrEmpty(arg) && arg.IndexOfAny([' ', '\t', '"']) < 0)
            return arg;
        var quoted = new StringBuilder("\"");
        int slashes = 0;
        foreach (char c in arg ?? "")
        {
            if (c == '\\')
            {
                slashes++;
                continue;
            }
            // Backslashes count double only in front of a quote.
            quoted.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
            slashes = 0;
        }
        return quoted.Append('\\', slashes * 2).Append('"').ToString();
    }

    private static bool Is(string setting, string value) =>
        string.Equals(setting, value, StringComparison.OrdinalIgnoreCase);

    private static bool Has(string[] args, string flag)
    {
        foreach (string arg in args ?? [])
            if (string.Equals(arg?.Trim(), flag, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
}
