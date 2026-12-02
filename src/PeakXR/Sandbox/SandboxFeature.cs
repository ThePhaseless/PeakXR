using System.Collections.Generic;
using BepInEx.Configuration;
using PeakXR.Framework;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// Creative/test mode (feature id <c>sandbox</c>): unlocks the game's built-in console, adds sandbox
/// console commands (<see cref="SandboxCommands"/>), god mode and item and entity spawning, so every item,
/// interaction and mob can be exercised in VR and flat. Opt-in via <c>Sandbox.Enabled</c>, and it only acts
/// offline (see <see cref="SandboxActions.Active"/>). Runs in flat play too.
/// The actions live in <see cref="SandboxActions"/> so the VR panel can call them later.
/// </summary>
public sealed class SandboxFeature : Feature
{
    internal static ConfigEntry<bool> EnabledEntry;
    internal static ConfigEntry<float> SpawnDistanceEntry;

    internal static SandboxDriver Driver { get; private set; }

    internal static float SpawnDistance => SpawnDistanceEntry?.Value ?? 2f;

    public override string Id => "sandbox";

    public override bool VROnly => false;

    protected internal override void Install()
    {
        EnabledEntry = Plugin.Settings.Bind(
            "Sandbox",
            "Enabled",
            false,
            new ConfigDescription(
                "Creative/test mode: unlocks the built-in console and adds spawners and god mode. "
                    + "Only active offline (Play Solo)."
            )
        );
        // The flat sandbox window is gone (the game's console covers it): drop its saved key.
        ConfigMigration.Removed(Plugin.Settings, "Sandbox", "WindowKey");
        SpawnDistanceEntry = Plugin.Settings.Bind(
            "Sandbox",
            "SpawnDistance",
            2f,
            new ConfigDescription(
                "How far in front of you spawned items appear, in meters.",
                new AcceptableValueRange<float>(0.5f, 10f)
            )
        );

        // Required: without these the god mode and free camera would silently do nothing.
        FallDamagePatch.CharacterRef = GameMember.Field<CharacterMovement, Character>("character");
        SandboxActions.GodCamRef = GameMember.Field<MainCameraMovement, bool>("isGodCam");
        SandboxActions.SetStatusesLocked = GameMember.Delegate<System.Action<Character, bool>>(
            typeof(Character),
            "set_statusesLocked"
        );
        Patch(typeof(FallDamagePatch));
        // Required: a run that used the sandbox must not overwrite the quicksave or unlock anything
        // (SandboxActions.RunMark); the guards let everything through in a normal run.
        SelfTestProgressGuard.PatchOnce();

        // Optional: without it a jump back to a visited segment throws midway (see RespawnPatch).
        try
        {
            RespawnPatch.HistoryRef = GameMember.Field<
                Peak.SpawnedItemTracker,
                List<Peak.SpawnedItemTracker.SpawnRecord>
            >("_historyFromSave");
            TryPatch(typeof(RespawnPatch));
        }
        catch (System.Exception e)
        {
            Plugin.Log.LogWarning($"[sandbox] optional patch RespawnPatch skipped: {e.Message}");
        }

        var go = new GameObject("PeakXR.Sandbox") { hideFlags = HideFlags.HideAndDontSave };
        Driver = go.AddComponent<SandboxDriver>();

        SandboxCommands.Register();
    }

    void TryPatch(System.Type patchClass)
    {
        try
        {
            Patch(patchClass);
        }
        catch (System.Exception e)
        {
            Plugin.Log.LogWarning(
                $"[sandbox] optional patch {patchClass.Name} skipped: {e.GetBaseException().Message}"
            );
        }
    }
}
