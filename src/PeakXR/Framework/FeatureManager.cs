using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using PeakXR.Core;

namespace PeakXR.Framework;

public static class FeatureManager
{
    private static readonly List<Feature> features = new();

    public static IReadOnlyList<Feature> Features => features;

    public static T Get<T>()
        where T : Feature => features.OfType<T>().FirstOrDefault();

    public static bool IsActive<T>()
        where T : Feature => Get<T>()?.State == FeatureState.Active;

    internal static void InstallAll(bool vrEnabled)
    {
        // Before any bind: BepInEx opens the plugin's file without creating it (saveOnInit false), nothing binds
        // before this in Plugin.Awake, and SaveOnConfigSet goes off on the next line.
        bool existed = File.Exists(Plugin.Settings.ConfigFilePath);
        bool save = Plugin.Settings.SaveOnConfigSet;
        Plugin.Settings.SaveOnConfigSet = false;
        foreach (var type in FeatureTypes.Concrete(LoadableTypes(), typeof(Feature), Broken))
        {
            try
            {
                features.Add((Feature)Activator.CreateInstance(type));
            }
            catch (Exception e)
            {
                features.Add(new LoadFailure(type.Name, e.GetBaseException().Message));
                Plugin.Log.LogError($"Feature type {type.FullName} could not be created: {e}");
            }
        }

        foreach (
            var feature in features.OrderBy(f => f.Order).ThenBy(f => f.Id, StringComparer.Ordinal)
        )
        {
            if (feature.State == FeatureState.Failed)
                continue;
            if (feature.VROnly && !vrEnabled)
            {
                feature.State = FeatureState.Skipped;
                feature.FailureReason = "VR disabled";
                continue;
            }
            if (!feature.Requested)
            {
                feature.State = FeatureState.Skipped;
                feature.FailureReason = "not requested";
                continue;
            }

            feature.Harmony = new Harmony($"{MyPluginInfo.PLUGIN_GUID}.{feature.Id}");
            try
            {
                feature.Install();
                feature.State = FeatureState.Active;
            }
            catch (Exception e)
            {
                feature.Harmony.UnpatchSelf();
                feature.State = FeatureState.Failed;
                feature.FailureReason = e.GetBaseException().Message;
                Plugin.Log.LogError($"Feature '{feature.Id}' disabled: {e}");
            }
        }

        LogReport();
        Plugin.Settings.SaveOnConfigSet = save;
        // A flat save would rewrite the file every launch and strip the unbound VR-only keys' descriptions
        // (PeakXR.Core.ConfigSave): flat writes only a missing file or a migration, once (#260).
        if (!ConfigSave.AtStartup(vrEnabled, existed, ConfigMigration.Changed))
            return;
        try
        {
            Plugin.Settings.Save();
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning(
                UserPath.Redact($"Could not save initial settings to disk: {e.Message}")
            );
        }
    }

    /// <summary>
    /// Every type in PeakXR.dll that the runtime could load. A type whose base or field type lives in a
    /// missing or changed assembly (Zorro.Settings after a game update, Unity.XR.* without RuntimeDeps)
    /// makes <see cref="Assembly.GetTypes"/> throw; the other features must still install. Mono can also
    /// return such a type here and throw only when it is inspected: <see cref="FeatureTypes.Concrete"/>
    /// in <see cref="InstallAll"/> reports it through <see cref="Broken"/> (#291).
    /// </summary>
    private static Type[] LoadableTypes()
    {
        try
        {
            return Assembly.GetExecutingAssembly().GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            var reasons = new HashSet<string>(StringComparer.Ordinal);
            foreach (var le in e.LoaderExceptions)
                if (le != null && reasons.Add(le.Message))
                    Plugin.Log.LogError($"[compat] type load failed: {le.Message}");
            features.Add(
                new LoadFailure(
                    "plugin.types",
                    string.Join("; ", reasons) + " (features using these types are missing)"
                )
            );
            return e.Types.Where(t => t != null).ToArray();
        }
    }

    /// <summary>A type that threw while being checked for a feature gets a report row instead of aborting the scan.</summary>
    private static void Broken(Type type, Exception e)
    {
        features.Add(new LoadFailure(type.Name, e.GetBaseException().Message));
        Plugin.Log.LogError($"[compat] type {type.FullName} skipped: {e.Message}");
    }

    /// <summary>Report row for code that could not even be loaded, so the VR tab and the log show it.</summary>
    private sealed class LoadFailure : Feature
    {
        public LoadFailure(string id, string reason)
        {
            Id = id;
            State = FeatureState.Failed;
            FailureReason = reason;
        }

        public override string Id { get; }
        public override bool VROnly => false;

        protected internal override void Install() { }
    }

    private static void LogReport()
    {
        foreach (var f in features.OrderBy(f => f.Order).ThenBy(f => f.Id, StringComparer.Ordinal))
        {
            var reason = f.FailureReason == null ? "" : $" ({f.FailureReason})";
            Plugin.Log.LogInfo($"[compat] {f.Id, -24} {f.State}{reason}");
        }
    }
}
