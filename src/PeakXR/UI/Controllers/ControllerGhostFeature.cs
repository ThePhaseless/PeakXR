using BepInEx.Configuration;
using PeakXR.Framework;
using UnityEngine;

namespace PeakXR.UI.Controllers;

/// <summary>
/// ui.controllers: a see-through model of the player's real controller in the hand while the spectate arrows or a VR
/// Guide demo shows, with the button it means lit. A text saying "Trigger" still leaves a new player hunting for it; the
/// lit button on their own controller's shape does not. In play the hints name the button on a plate at the target and no
/// model shows. While it shows, the model mirrors the real controller: parts move and colour with their controls, and a dot marks each finger's touch (#466).
/// A Steam Frame's model is read from the player's own SteamVR, with a shipped one standing in without it (#467).
/// Where a menu takes the laser and the scout's hands
/// are not there (the title, the pause menu while spectating), both tracked controllers show solid in their place
/// (#338), lit by the scene: as the OpenXR runtime draws them, with their own colours and letters, or the same model in
/// plain dark plastic where the runtime offers none.
/// No patches: hint sources mark <see cref="ControllerHints"/> as they show.
/// </summary>
public sealed class ControllerGhostFeature : Feature
{
    public override string Id => "ui.controllers";

    // After ui.spatial, whose spectate arrows mark hints.
    public override int Order => 58;

    internal static ConfigEntry<bool> Enabled { get; private set; }

    protected internal override void Install()
    {
        Enabled = Plugin.Settings.Bind(
            "UI",
            "ControllerModel",
            true,
            "At menus you see your real controller, as your headset's software draws it. While you spectate and in the guide's demos a see-through model shows the button to press. Off hides both."
        );
        var go = new GameObject("PeakXR_ControllerGhosts");
        Object.DontDestroyOnLoad(go);
        go.AddComponent<ControllerGhosts>();
    }
}
