using BepInEx.Configuration;
using PeakXR.Framework;
using UnityEngine;

namespace PeakXR.UI.Controllers;

/// <summary>
/// ui.controllers: a see-through model of the player's real controller in the hand while a button hint shows (button
/// labels, spectate arrows, VR Guide demos), with the button the hint means lit. A label saying "TRIGGER" still leaves
/// a new player hunting for it; the lit button on their own controller's shape does not. The loaded model also gives
/// label leaders the real button spots. No patches: hint sources mark <see cref="ControllerHints"/> as they show.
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
            "While button labels or a VR Guide demo show, a see-through model of your controller appears in your "
                + "hand with the button they mean lit. Off: no model."
        );
        var go = new GameObject("PeakXR_ControllerGhosts");
        Object.DontDestroyOnLoad(go);
        go.AddComponent<ControllerGhosts>();
    }
}
