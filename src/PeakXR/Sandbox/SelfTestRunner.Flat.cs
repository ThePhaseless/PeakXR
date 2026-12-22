using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using BepInEx;
using HarmonyLib;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.UI.Settings;
using PeakXR.VR;
using PeakXR.XR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// The player's no-headset path (#260): a launch without VR leaves PEAK as vanilla left it. 00b reads the end state the
/// preloader and the plugin leave at the title, 01d the character the airport spawns, and 02-settings-vr (without a VR
/// tab) the settings page.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The preloader started the game flat (Flat or NoHeadset) and this is not the compat probe, which installs
    /// every feature.</summary>
    static bool FlatRun => VRSession.Requested == VRRuntime.Disabled && !VRSession.CompatProbe;

    const string CompatFlatSkip =
        "compat probe: every feature is installed, so the flat end state does not apply";

    // The installer's own pattern (RuntimeInstaller.cs:38-40): the folder name under PEAK_Data/UnitySubsystems.
    static readonly Regex LibraryNameRegex = new(
        "\"libraryName\"\\s*:\\s*\"(?<name>[^\"]+)\"",
        RegexOptions.ExplicitCapture,
        TimeSpan.FromSeconds(1)
    );

    static AccessTools.FieldRef<SharedSettingsMenu, SettingsTABS> settingsTabsRef;

    /// <summary>
    /// 00b: nothing VR is left behind. The start reason is flat, xr.bootstrap and ui.settings were skipped, no XR
    /// display is registered, and PEAK_Data holds neither the installer's state file nor a PeakXR runtime manifest. With
    /// <c>-peakxr-incgc-test</c> boot.config has no PeakXR GC line either. The INFO lines (file writes since start, a
    /// modal, the sentinel) never fail it: self-test launches suppress the sentinel and its modal.
    /// </summary>
    IEnumerator FlatVanillaCheck()
    {
        var misses = new List<string>();
        if (VRSession.Start is not (XRStartReason.NoHeadset or XRStartReason.Flat))
            misses.Add($"start {VRSession.Start}, want NoHeadset or Flat");
        foreach (var id in new[] { "xr.bootstrap", "ui.settings" })
        {
            var state = StateOf(id);
            if (state != FeatureState.Skipped)
                misses.Add(
                    $"{id} {(state == null ? "not registered" : state.ToString())}, want Skipped"
                );
        }

        var displays = new List<UnityEngine.XR.XRDisplaySubsystemDescriptor>();
        SubsystemManager.GetSubsystemDescriptors(displays);
        if (displays.Count > 0)
        {
            var ids = new List<string>();
            foreach (var d in displays)
                ids.Add(d.id);
            misses.Add("XR display descriptors registered: " + string.Join(", ", ids));
        }

        var dataDir = Application.dataPath;
        if (File.Exists(Path.Combine(dataDir, "PeakXR.Preloader.state")))
            misses.Add("PEAK_Data/PeakXR.Preloader.state is there");
        ManifestMisses(dataDir, misses);

        var bootConfig = Path.Combine(dataDir, "boot.config");
        if (Array.IndexOf(Environment.GetCommandLineArgs(), IncrementalGc.TestArg) >= 0)
        {
            var text = File.Exists(bootConfig) ? File.ReadAllText(bootConfig) : "";
            if (IncrementalGc.RemoveLine(text) != null)
                misses.Add($"boot.config still has '{IncrementalGc.Line}'");
        }

        FlatInfo(bootConfig);
        if (misses.Count > 0)
            Fail(string.Join("; ", misses));
        else
            Note($"flat end state holds (start {VRSession.Start})");
        yield break;
    }

    static FeatureState? StateOf(string id)
    {
        foreach (var f in FeatureManager.Features)
            if (f.Id == id)
                return f.State;
        return null;
    }

    /// <summary>Each packaged runtime's manifest is absent from PEAK_Data/UnitySubsystems. No packaged manifest at all
    /// is a miss too, so the check never passes on an install it cannot read.</summary>
    static void ManifestMisses(string dataDir, List<string> misses)
    {
        int found = 0;
        // The patcher folder's name depends on the mod manager (BepInEx/patchers/PeakXR or a Thunderstore name).
        foreach (
            var deps in Directory.GetDirectories(
                Paths.PatcherPluginPath,
                "RuntimeDeps",
                SearchOption.AllDirectories
            )
        )
        foreach (var runtime in new[] { "OpenXR", "OpenVR" })
        {
            var src = Path.Combine(deps, runtime, "UnitySubsystemsManifest.json");
            if (!File.Exists(src))
                continue;
            found++;
            var match = LibraryNameRegex.Match(File.ReadAllText(src));
            if (!match.Success)
            {
                misses.Add($"no libraryName in the packaged {runtime} manifest");
                continue;
            }
            var library = match.Groups["name"].Value.Trim();
            var dst = Path.Combine(
                dataDir,
                "UnitySubsystems",
                library,
                "UnitySubsystemsManifest.json"
            );
            if (File.Exists(dst))
                misses.Add(
                    $"PEAK_Data/UnitySubsystems/{library}/UnitySubsystemsManifest.json is there"
                );
        }
        if (found == 0)
            misses.Add("no RuntimeDeps manifests found");
    }

    /// <summary>INFO only: what this launch wrote, whether a modal is up and whether a sentinel file is there.</summary>
    void FlatInfo(string bootConfig)
    {
        DateTime started;
        try
        {
            started = System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime();
        }
        // Mono can refuse the start time on some platforms; INFO lines never fail the step.
        catch (Exception e)
            when (e
                    is InvalidOperationException
                        or NotSupportedException
                        or System.ComponentModel.Win32Exception
            )
        {
            FlatInfoLine("no process start time: " + e.Message);
            started = DateTime.MinValue;
        }
        if (started != DateTime.MinValue)
        {
            foreach (
                var path in new[]
                {
                    bootConfig,
                    Plugin.Settings.ConfigFilePath,
                    Path.Combine(Paths.ConfigPath, "PeakXR.Preloader.cfg"),
                }
            )
            {
                var file = Path.GetFileName(path);
                if (!File.Exists(path))
                    FlatInfoLine(file + " absent");
                else if (File.GetLastWriteTimeUtc(path) >= started)
                    FlatInfoLine(file + " written since the game started");
                else
                    FlatInfoLine(file + " untouched since the game started");
            }
        }
        FlatInfoLine($"modal open {Zorro.UI.Modal.Modal.IsOpen}");
        FlatInfoLine(
            $"{XRStartSentinel.FileName} {(File.Exists(Path.Combine(Paths.ConfigPath, XRStartSentinel.FileName)) ? "exists" : "absent")}"
        );
    }

    void FlatInfoLine(string text)
    {
        stepExtras.Add("INFO " + text);
        Plugin.Log.LogInfo(UserPath.Redact("[selftest] 00b-flat-vanilla INFO " + text));
    }

    /// <summary>01d: the airport character keeps the game's random idle and gets no PeakXR pose builder or drawn hands
    /// (FixedIdle and CharacterStart are Active-gated).</summary>
    IEnumerator FlatIdleCheck()
    {
        var c = Character.localCharacter;
        if (c == null)
        {
            Fail("no local character");
            yield break;
        }
        var misses = new List<string>();
        if (AvatarPatches.FixedIdle.Sends != 0)
            misses.Add($"{AvatarPatches.FixedIdle.Sends} fixed idles sent");
        if (c.GetComponent<LocalAvatar>() != null)
            misses.Add("the local character has a LocalAvatar");
        if (c.GetComponent<DrawnHands>() != null)
            misses.Add("the local character has DrawnHands");
        if (FindAnyObjectByType<Emotes.GestureEmotes>() != null)
            misses.Add("the gesture emotes run");
        if (Interact.PointPickup.Walks != 0)
            misses.Add($"{Interact.PointPickup.Walks} pointed walks ran");
        if (
            Interact.PhysicalInteraction.GripPreview(true) != null
            || Interact.PhysicalInteraction.GripPreview(false) != null
        )
            misses.Add("a grip preview showed");
        if (misses.Count > 0)
            Fail(string.Join("; ", misses));
        else
            Note("vanilla idle, no LocalAvatar, DrawnHands or gesture emotes, no pointed walk");
    }

    /// <summary>02-settings-vr while no VR tab is due (<see cref="UISettingsFeature.ShowsTab"/> false): the game's
    /// settings page has none, and nothing else of PeakXR's page. <c>m_tabs</c> is resolved here, since a skipped
    /// ui.settings never resolved it.</summary>
    IEnumerator SettingsNoVRTab()
    {
        yield return OpenSettingsPage();
        if (!stepOk)
            yield break;
        settingsTabsRef ??= GameMember.Field<SharedSettingsMenu, SettingsTABS>("m_tabs");
        var tabs = settingsTabsRef(openedSettings);
        if (tabs == null)
        {
            Fail("the settings page has no m_tabs");
            yield break;
        }
        int count = 0;
        foreach (var b in tabs.buttons)
        {
            if (b == null)
                continue;
            count++;
            if (b.category == VRTab.Category)
                Fail($"a VR tab is there (start {VRSession.Start}, active {VRSession.Active})");
        }
        // An empty tab row proves nothing about the VR tab.
        if (count == 0)
            Fail("the settings page has no tab buttons");
        // Nor anything else of the headset's page: the game's rows, tabs and BACK stay where the game has them.
        if (openedSettings.TryGetComponent<SettingsWindow>(out _))
            Fail("the settings page has a SettingsWindow");
        foreach (var part in openedSettings.GetComponentsInChildren<Transform>(true))
            if (part.name.StartsWith("PeakXR_", StringComparison.Ordinal))
                Fail($"{part.name} is on the settings page");
        var menu = RootCanvasOf(FindAnyObjectByType<PauseMenuHandler>());
        yield return menu != null
            ? ShotAt("02-settings-vr", CentreOf(menu.transform))
            : Shot("02-settings-vr");
        if (stepOk)
            Note($"no VR tab among {count} tabs (start {VRSession.Start})");
    }
}
