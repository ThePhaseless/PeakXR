using BepInEx.Configuration;
using PeakXR.Framework;
using UnityEngine;

namespace PeakXR.UI.Controllers;

/// <summary>
/// ui.controllers: a see-through model of the player's real controller in the hand while a button hint shows (button
/// labels, spectate arrows, VR Guide demos), with the button the hint means lit. A label saying "TRIGGER" still leaves
/// a new player hunting for it; the lit button on their own controller's shape does not. While it shows, the model
/// mirrors the real controller: parts move and colour with their controls, and a dot marks each finger's touch (#466).
/// A Steam Frame's model is read from the player's own SteamVR, with a shipped one standing in without it (#467).
/// The loaded model also gives label leaders the real button spots. Where a menu takes the laser and the scout's hands
/// are not there (the title, the pause menu while spectating), both tracked controllers show solid in their place
/// (#338), lit by the scene: as the OpenXR runtime draws them, with their own colours and letters, or the same model in
/// plain dark plastic where the runtime offers none.
/// No patches: hint sources mark <see cref="ControllerHints"/> as they show.
/// </summary>
public sealed class ControllerGhostFeature : Feature
{
    public override string Id => "ui.controllers";

    // After ui.spatial, whose button labels mark hints.
    public override int Order => 58;

    internal static ConfigEntry<bool> Enabled { get; private set; }

    protected internal override void Install()
    {
        Enabled = Plugin.Settings.Bind(
            "UI",
            "ControllerModel",
            true,
            "At menus you see your real controller, as your headset's software draws it. With button hints a see-through model of it shows and mirrors your presses, touches and pulls. Off hides both."
        );
        var go = new GameObject("PeakXR_ControllerGhosts");
        Object.DontDestroyOnLoad(go);
        go.AddComponent<ControllerGhosts>();
    }
}
