using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using PeakXR.Core;

namespace PeakXR.Preloader;

/// <summary>
/// Switches the game to Unity's incremental collector, which spreads a collection over frames instead of stalling one
/// (#6). The mode is fixed when Mono starts, so this adds <c>gc-max-time-slice=3</c> to boot.config and starts the game
/// again once with the launch argument. It runs here because the game has started neither Steam nor XR yet, so
/// the first process leaves nothing behind.
/// </summary>
internal static class IncrementalGcSetup
{
    /// <summary>The plugin's settings file (BepInExPluginGuid in PeakXR.csproj). Only read here: the plugin binds
    /// <c>Render.IncrementalGC</c> and owns the file.</summary>
    private const string PluginConfig = "com.thephaseless.peakxr.cfg";

    // UnityEngine must not load in a preloader patcher, so the mode is read from Mono itself.
    // The module is the one this process already runs on; Mono ignores the search path.
    [DllImport("mono-2.0-bdwgc")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int mono_gc_is_incremental();

    /// <param name="vr">False when the game starts flat.</param>
    public static void Apply(string dataDir, bool vr, ManualLogSource log)
    {
        try
        {
            string[] args = Environment.GetCommandLineArgs();
            bool incremental = mono_gc_is_incremental() != 0;
            string setting = ReadSetting();
            var step = IncrementalGc.Decide(setting, incremental, vr, args);
            string path = Path.Combine(dataDir, "boot.config");
            switch (step)
            {
                case IncrementalGcStep.Remove:
                    if (Rewrite(path, IncrementalGc.RemoveLine))
                        log.LogInfo(
                            $"Incremental GC: {(IncrementalGc.Choice(setting) == "Off" ? "Render.IncrementalGC is Off" : "no VR this launch")}, removed '{IncrementalGc.Line}' from boot.config; it applies from the next launch"
                        );
                    break;
                case IncrementalGcStep.StillOff:
                    log.LogWarning(
                        "Incremental GC: the game was restarted with the launch argument and still runs the stock collector; the game's own collector timing applies"
                    );
                    break;
                case IncrementalGcStep.Add:
                case IncrementalGcStep.AddAndRestart:
                    if (!Rewrite(path, IncrementalGc.AddLine))
                    {
                        // Restarting only for a line PeakXR just wrote is what keeps the restart to one.
                        log.LogInfo(
                            $"Incremental GC: boot.config already has a {IncrementalGc.Key} line and the game runs the stock collector; left as it is"
                        );
                        break;
                    }
                    log.LogInfo(
                        $"Incremental GC: added '{IncrementalGc.Line}' to boot.config"
                            + (
                                step == IncrementalGcStep.Add
                                    ? "; it applies from the next launch"
                                    : ", restarting the game once"
                            )
                    );
                    if (step == IncrementalGcStep.AddAndRestart)
                        Restart(args);
                    break;
                default:
                    if (incremental && Array.IndexOf(args, IncrementalGc.RelaunchedArg) >= 0)
                        log.LogInfo(
                            "Incremental GC: on; PeakXR added its line to boot.config and restarted the game once for it"
                        );
                    break;
            }
        }
        catch (Exception e)
        {
            log.LogWarning(
                UserPath.Redact(
                    $"Incremental GC not set up, the game's own collector timing applies: {e.GetType().Name}: {e.Message}"
                )
            );
        }
    }

    private static string ReadSetting()
    {
        string file = Path.Combine(Paths.ConfigPath, PluginConfig);
        if (!File.Exists(file))
            return "Auto";
        // Never saved from here: the plugin's descriptions and the entries only it knows stay as they are.
        var config = new ConfigFile(file, false) { SaveOnConfigSet = false };
        return config.Bind("Render", "IncrementalGC", "Auto").Value;
    }

    /// <summary>True when <paramref name="edit"/> changed the file. The new text goes through a temp file so a crash
    /// mid-write cannot leave a half boot.config, which the game would not start with.</summary>
    private static bool Rewrite(string path, Func<string, string> edit)
    {
        string text = edit(File.ReadAllText(path));
        if (text == null)
            return false;
        // One name per process: a second game started at the same moment must not share or delete it.
        string temp;
        using (var self = Process.GetCurrentProcess())
            temp = $"{path}.peakxr-{self.Id}.tmp";
        try
        {
            File.WriteAllText(temp, text, new UTF8Encoding(false));
            File.Replace(temp, path, null);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
        return true;
    }

    private static void Restart(string[] args)
    {
        var start = new ProcessStartInfo(
            Paths.ExecutablePath,
            IncrementalGc.RelaunchArguments(args)
        )
        {
            UseShellExecute = false,
            WorkingDirectory = Environment.CurrentDirectory,
        };
        // Doorstop skips a process that inherits its DOORSTOP_INITIALIZED, and BepInEx would not load there.
        var inherited = new List<string>();
        foreach (DictionaryEntry variable in start.EnvironmentVariables)
            if (((string)variable.Key).StartsWith("DOORSTOP_", StringComparison.OrdinalIgnoreCase))
                inherited.Add((string)variable.Key);
        foreach (string name in inherited)
            start.EnvironmentVariables.Remove(name);
        using var started = Process.Start(start);
        if (started == null)
            throw new InvalidOperationException("the restarted game did not start");
        // Nothing of this process is worth a clean shutdown yet, and Unity is not up to give one.
        try
        {
            Process.GetCurrentProcess().Kill();
        }
        catch (Exception)
        {
            // Two games side by side would be worse than an unclean exit.
            Environment.Exit(0);
        }
    }
}
