using UnityEngine;
using UnityEngine.SceneManagement;
using Zorro.Core.CLI;

namespace PeakXR.Sandbox;

/// <summary>
/// Per-frame glue for the sandbox: console unlock, console commands (<see cref="SandboxCommands"/>) and the god-mode timer.
/// Kept allocation-free; the checks are a few static reads.
/// </summary>
internal sealed class SandboxDriver : MonoBehaviour
{
    const float GodInterval = 0.25f;

    bool wasActive;
    bool commandsRegistered;
    float nextGodTick;

    void Awake()
    {
        SceneManager.activeSceneChanged += OnScene;
    }

    void OnDestroy() => SceneManager.activeSceneChanged -= OnScene;

    // Sandbox run settings belong to the run they were set in; back at the title or the airport the next run starts
    // clean, so a boarding never sends them to guests (AirportCheckInKiosk.cs:121-157). The progress guard's run mark
    // ends at the title or the airport too (SandboxRunMark).
    static void OnScene(Scene previous, Scene next)
    {
        if (next.name is "Title" or "Airport")
            SandboxActions.RestoreRunSettings();
        bool wasMarked = SandboxActions.RunMark.Marked;
        SandboxActions.RunMark.SceneLoaded(next.name, SandboxActions.GodMode);
        if (wasMarked && !SandboxActions.RunMark.Marked)
            Plugin.Log.LogInfo($"[sandbox] new run at {next.name}: progress is saved again");
    }

    void Update()
    {
        if (!SandboxActions.Enabled && !wasActive)
            return;

        bool active = SandboxActions.Active;
        if (active != wasActive)
        {
            wasActive = active;
            // Only touch the flag on a change so another console-unlock mod is not overridden every frame.
            DebugUIHandler.AllowOpen = active;
            if (!active)
            {
                SandboxActions.Deactivate();
                return;
            }
        }
        if (!active)
            return;

        if (!commandsRegistered)
            commandsRegistered = SandboxCommands.Register();

        if (Time.unscaledTime >= nextGodTick)
        {
            nextGodTick = Time.unscaledTime + GodInterval;
            SandboxActions.GodTick();
            // The game's own console, which the sandbox unlocks, can spawn and warp too.
            if (DebugUIHandler.IsOpen)
                SandboxActions.MarkRun();
            SandboxActions.TellRunMark();
        }
    }
}
