using System;
using BepInEx.Configuration;
using PeakXR.Core;
using PeakXR.Framework;

namespace PeakXR.UI.Spatial;

/// <summary>
/// ui.spatial: HUD parts that mean something about a place in the world go to that place in VR. The interact prompt
/// is a plate at the target, item prompts are one over the held item, the biome title and "fog rises" banners are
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
        ConfigMigration.FromOldDefault(Settings.TargetNames, false);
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
        HeldHints,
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
                "What you can act on says what it does and how, with a bar while you hold; off, the game's prompt and ring are on the HUD."
            ),
            TargetNames = cfg.Bind(
                ui,
                "TargetNames",
                true,
                "Show the name of the item you are about to pick up; off, it just glows."
            ),
            ColorBlindNames = cfg.Bind(
                ui,
                "ColorBlindNames",
                Core.ColorBlindNames.FollowGame,
                "Name items that differ only by colour, such as berries. FollowGame: while the game's colour-blind mode is on."
            ),
            HeldHints = cfg.Bind(
                ui,
                "ButtonLabels",
                true,
                "Over an item you just took: what it does and how, for a few seconds, then a bar while you use it; off, the game's prompts and ring are on the HUD."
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
