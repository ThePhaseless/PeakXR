using System;
using BepInEx.Configuration;
using PeakXR.Core;
using PeakXR.Framework;

namespace PeakXR.UI.Spatial;

/// <summary>
/// ui.spatial: HUD parts that mean something about a place in the world go to that place in VR. The interact prompt
/// floats at the target, item prompts sit beside the controller buttons, the biome title and "fog rises" banners are
/// head-locked cards over everything, the rope length and item fuel ride on the held item, and while spectating the friend's name,
/// status bar and items surround them. Nothing is patched: the game keeps driving its own widgets, which are only
/// carried out of the HUD panel (<see cref="SpatialBox"/>) and put back when VR or a setting stops.
/// </summary>
public sealed class SpatialFeature : Feature
{
    public override string Id => "ui.spatial";

    // After ui.world (converts the HUD canvas) and ui.hand.
    public override int Order => 57;

    internal static SpatialSettings Settings { get; private set; }

    protected internal override void Install()
    {
        Settings = SpatialSettings.Bind(Plugin.Settings);
        GripGlow.GameLit = GameMember.Delegate<Func<GUIManager, IInteractible>>(
            typeof(GUIManager),
            "get_currentInteractable"
        );
        SpatialRuntime.Create();
    }
}

/// <summary>One switch per placement, so each can go back to the HUD panel. Read live every frame.</summary>
internal sealed class SpatialSettings
{
    public ConfigEntry<bool> TargetPrompt,
        TargetNames,
        ButtonLabels,
        WorldBanners,
        HeldItemGauges,
        SpectateOnPlayer,
        StatusAlerts;
    public ConfigEntry<ColorBlindNames> ColorBlindNames;

    public static SpatialSettings Bind(ConfigFile cfg)
    {
        const string ui = "UI";
        return new SpatialSettings
        {
            TargetPrompt = cfg.Bind(
                ui,
                "TargetPrompt",
                true,
                "The interact prompt and a held interaction's progress ring float at the thing you point at."
            ),
            TargetNames = cfg.Bind(
                ui,
                "TargetNames",
                false,
                "Show the name of the item or object you are about to pick up or use; off, it just glows."
            ),
            ColorBlindNames = cfg.Bind(
                ui,
                "ColorBlindNames",
                Core.ColorBlindNames.FollowGame,
                "Name items that differ only by colour, such as berries. FollowGame: while the game's colour-blind mode is on."
            ),
            ButtonLabels = cfg.Bind(
                ui,
                "ButtonLabels",
                true,
                "A held item's prompts show as labels beside your controller buttons when you draw it or look at your hand."
            ),
            WorldBanners = cfg.Bind(
                ui,
                "WorldBanners",
                true,
                "Biome titles and banners such as 'fog rises' show as a card in front of your view, not on the HUD."
            ),
            HeldItemGauges = cfg.Bind(
                ui,
                "HeldItemGauges",
                true,
                "Rope length, fuel and uses show by the held item, and a worn pack's fuel by your stamina bar."
            ),
            SpectateOnPlayer = cfg.Bind(
                ui,
                "SpectateOnPlayer",
                true,
                "While spectating, the friend's name, status bar and items float above them instead of on the HUD."
            ),
            StatusAlerts = cfg.Bind(
                ui,
                "StatusAlerts",
                true,
                "Low stamina or a new affliction makes the status bar pulse and the controller tick."
            ),
        };
    }
}
