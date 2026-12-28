using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using Mono.Cecil;
using PeakXR.Core;

namespace PeakXR.Preloader;

/// <summary>
/// BepInEx 5 preloader patcher. It patches no assemblies. <see cref="Initialize"/> runs before Unity
/// enumerates XR subsystems, which is the only point where the native runtime plugin and its
/// UnitySubsystemsManifest.json can still be put in place. Patcher contract:
/// https://docs.bepinex.dev/articles/dev_guide/preloader_patchers.html; manifest:
/// https://docs.unity3d.com/2023.1/Documentation/Manual/xrsdk-provider-setup.html
/// </summary>
public static class Preload
{
    public const string RuntimeEnvVar = "PEAKXR_RUNTIME";
    public const string ConfigFileName = "PeakXR.Preloader.cfg";
    public const string RuntimeDepsFolder = "RuntimeDeps";

    private static readonly ManualLogSource Log = Logger.CreateLogSource("PeakXR.Preloader");

    // Required by BepInEx 5: no target assemblies, so Patch is never called.
    public static IEnumerable<string> TargetDLLs => Enumerable.Empty<string>();

    public static void Patch(AssemblyDefinition _)
    {
        // Never called: TargetDLLs is empty.
    }

    public static void Initialize()
    {
        // Read by the finally block even when the catch itself throws.
#pragma warning disable S1854
        var mode = RuntimeMode.Disabled;
        var reason = XRStartReason.Flat;
#pragma warning restore S1854
        RuntimeInstaller installer = null;
        try
        {
            var patcherDir =
                Path.GetDirectoryName(typeof(Preload).Assembly.Location) ?? Paths.PatcherPluginPath;
            var verdict = Decide(Path.Combine(patcherDir, RuntimeDepsFolder));
            reason = verdict.Reason;
            mode = ToRuntime(verdict.Runtime);
            if (
                mode == RuntimeMode.OpenXR
                && XRStartDecision.IsLinuxManifest(
                    Environment.GetEnvironmentVariable("XR_RUNTIME_JSON")
                )
            )
            {
                // Only the game's own copy: the host's loader inside wineopenxr reads the Unix environment, which keeps it.
                Environment.SetEnvironmentVariable("XR_RUNTIME_JSON", null);
                Log.LogInfo(
                    "XR_RUNTIME_JSON names a Linux runtime the game cannot load; ignored in the game, which uses Proton's"
                );
            }
            // Before the collector step: the game it restarts inherits both and probes nothing.
            SetEnvironment(mode, reason);
            var dataDir = FindDataDir();
            // Before the runtime files: a restart from here leaves nothing half done.
            IncrementalGcSetup.Apply(dataDir, mode != RuntimeMode.Disabled, Log);
            installer = new RuntimeInstaller(
                dataDir,
                Path.Combine(patcherDir, RuntimeDepsFolder),
                Log
            );
            mode = installer.Apply(mode);
        }
        catch (Exception e)
        {
            Log.LogError(UserPath.Redact($"XR runtime setup failed, starting without VR: {e}"));
            mode = RuntimeMode.Disabled;
            reason = XRStartReason.Flat;
            try
            {
                installer?.Apply(RuntimeMode.Disabled);
            }
            catch (Exception cleanup)
            {
                Log.LogError(
                    UserPath.Redact(
                        $"Cleanup after the failed setup also failed: {cleanup.Message}"
                    )
                );
            }
        }
        finally
        {
            // Again: the installer can still fall back to Disabled, and the catch to Flat.
            SetEnvironment(mode, reason);
            Log.LogInfo($"{XRStartDecision.EnvVar}={reason}");
            Log.LogInfo($"{RuntimeEnvVar}={mode}");
        }
    }

    private static void SetEnvironment(RuntimeMode mode, XRStartReason reason)
    {
        try
        {
            Environment.SetEnvironmentVariable(XRStartDecision.EnvVar, reason.ToString());
            Environment.SetEnvironmentVariable(RuntimeEnvVar, mode.ToString());
        }
        catch (Exception e)
        {
            Log.LogError($"Could not set {XRStartDecision.EnvVar}/{RuntimeEnvVar}: {e.Message}");
        }
    }

    /// <summary>The restarted game reuses its parent's verdict; otherwise an explicit choice wins and probes nothing,
    /// and Auto asks <see cref="XRProbe"/>.</summary>
    private static XRStartVerdict Decide(string runtimeDepsDir)
    {
        var config = ReadConfig();
        string[] args;
        try
        {
            args = Environment.GetCommandLineArgs();
        }
        catch (Exception e)
        {
            // No flags then: the cfg decides, as before #260.
            Log.LogWarning($"Could not read the command line: {e.Message}");
            args = [];
        }
        if (
            XRStartDecision.TryInherit(
                args,
                Environment.GetEnvironmentVariable(XRStartDecision.EnvVar),
                Environment.GetEnvironmentVariable(RuntimeEnvVar),
                out var inherited
            )
        )
        {
            Log.LogInfo($"[detect] inherited {inherited.Reason} {inherited.Runtime}");
            return inherited;
        }
        if (
            args.Any(arg =>
                string.Equals(
                    arg?.Trim(),
                    XRStartDecision.RetiredOpenVRArg,
                    StringComparison.OrdinalIgnoreCase
                )
            )
        )
            Log.LogWarning(
                $"{XRStartDecision.RetiredOpenVRArg} is removed: PeakXR starts VR through OpenXR only, so it counts as -peakxr-openxr"
            );
        var choice = XRStartDecision.Choose(config, args);
        if (choice != config)
            Log.LogInfo($"Launch option override: {choice}");
        return choice == XRStartMode.Auto
            ? XRProbe.Detect(Path.Combine(runtimeDepsDir, nameof(RuntimeMode.OpenXR)), Log)
            : XRStartDecision.ForChoice(choice);
    }

    private static RuntimeMode ToRuntime(XRStartMode runtime) =>
        runtime switch
        {
            XRStartMode.OpenXR => RuntimeMode.OpenXR,
            XRStartMode.Disabled => RuntimeMode.Disabled,
            _ => throw new ArgumentOutOfRangeException(nameof(runtime), runtime, "not a runtime"),
        };

    /// <summary>
    /// <c>Runtime.Mode</c> after <see cref="XRStartDecision.Migrate"/>. Opened without saving (BepInEx saves on every
    /// Bind while <c>SaveOnConfigSet</c> is on), so the file is written only when it is missing or gets its version
    /// stamp: a launch otherwise leaves it as it was (#260).
    /// </summary>
    private static XRStartMode ReadConfig()
    {
        var mode = XRStartMode.Auto;
        try
        {
            string path = Path.Combine(Paths.ConfigPath, ConfigFileName);
            bool existed = File.Exists(path);
            // Through its own ConfigFile: the enum below no longer has OpenVR, so BepInEx reads that value as Auto.
            bool savedOpenVR = XRStartDecision.IsRetiredMode(
                new ConfigFile(path, false) { SaveOnConfigSet = false }
                    .Bind("Runtime", "Mode", "")
                    .Value
            );
            var config = new ConfigFile(path, false) { SaveOnConfigSet = false };
            var modeEntry = config.Bind(
                "Runtime",
                "Mode",
                XRStartMode.Auto,
                "XR runtime to start the game with.\n"
                    + "Auto: the default; starts VR only when SteamVR is already running with a headset; never starts SteamVR. "
                    + "Otherwise the game plays flat; start SteamVR and the headset first, then the game.\n"
                    + "OpenXR: force the system's active OpenXR runtime (SteamVR, Oculus, WMR, Monado, ...); use it for runtimes other than SteamVR.\n"
                    + "Disabled: play flat; PeakXR removes the XR manifests it installed.\n"
                    + "Launch options -peakxr-novr and -peakxr-openxr override this setting."
            );
            // Removed setting. Bound first: only that takes a saved key out of the orphans BepInEx writes back.
            config.Bind("Runtime", "OpenVRFallback", true);
            config.Remove(new ConfigDefinition("Runtime", "OpenVRFallback"));
            var versionEntry = config.Bind("Runtime", "Version", 0, "Set by PeakXR; do not edit.");
            mode = XRStartDecision.Migrate(
                modeEntry.Value,
                savedOpenVR,
                versionEntry.Value,
                existed,
                out bool changed
            );
            if (changed)
            {
                modeEntry.Value = mode;
                versionEntry.Value = XRStartDecision.ConfigVersion;
                config.Save();
                Log.LogInfo(
                    $"Config {ConfigFileName}: saved version {XRStartDecision.ConfigVersion}"
                );
            }
            if (savedOpenVR)
                Log.LogWarning(
                    "Runtime.Mode = OpenVR is removed: PeakXR starts VR through OpenXR only. Saved Mode = OpenXR; "
                        + "set SteamVR as the OpenXR runtime in SteamVR's settings, or use Mode = Auto"
                );
            Log.LogInfo($"Config {ConfigFileName}: Mode = {mode}");
        }
        catch (Exception e)
        {
            Log.LogWarning(
                UserPath.Redact($"Could not read {ConfigFileName}, using {mode}: {e.Message}")
            );
        }
        return mode;
    }

    /// <summary>Finds &lt;Game&gt;_Data without assuming the game's name.</summary>
    private static string FindDataDir()
    {
        var managedParent = string.IsNullOrEmpty(Paths.ManagedPath)
            ? null
            : Directory.GetParent(Paths.ManagedPath)?.FullName;
        if (
            managedParent != null
            && managedParent.EndsWith("_Data", StringComparison.OrdinalIgnoreCase)
            && Directory.Exists(managedParent)
        )
            return managedParent;

        var root = Paths.GameRootPath;
        var preferred = Path.Combine(root, Paths.ProcessName + "_Data");
        if (Directory.Exists(Path.Combine(preferred, "Managed")))
            return preferred;

        var candidates = Directory
            .GetDirectories(root, "*_Data")
            .Where(d => Directory.Exists(Path.Combine(d, "Managed")))
            .ToArray();
        if (candidates.Length == 1)
            return candidates[0];
        throw new DirectoryNotFoundException(
            $"Could not find the game's *_Data folder (ManagedPath '{Paths.ManagedPath}', root '{root}', {candidates.Length} candidates)"
        );
    }
}
