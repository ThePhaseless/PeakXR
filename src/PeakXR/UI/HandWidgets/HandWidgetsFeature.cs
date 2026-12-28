using BepInEx.Configuration;
using PeakXR.Framework;

namespace PeakXR.UI.HandWidgets;

public enum RingPlacement
{
    /// <summary>A bar in the hint over the item or the target; no ring.</summary>
    Hand,

    /// <summary>The game's ring, left on the HUD panel as in vanilla.</summary>
    Hud,
}

public enum FeedPlacement
{
    LeftHand,
    RightHand,
    Hud,

    /// <summary>The hand that does not hold and use items (<c>VRInput.OffHandLeft</c>), so a left-handed player's
    /// working hand stays clear. Appended: saved LeftHand and RightHand keep their meaning.</summary>
    OffHand,
}

/// <summary>
/// ui.hand: the friend item-use feed leaves the centre of the HUD panel and rides on a hand, where the player is
/// already looking, and the hold-to-use progress ring (items, climbing spike, held interactables) gives way to the bar in
/// the hint at the item or target. Holds also tick the controller so long casts can be timed by feel.
/// </summary>
public sealed class HandWidgetsFeature : Feature
{
    public override string Id => "ui.hand";

    // After ui.world, which converts the HUD canvas these widgets live on.
    public override int Order => 56;

    internal static HandWidgetsSettings Settings { get; private set; }

    protected internal override void Install()
    {
        Settings = HandWidgetsSettings.Bind(Plugin.Settings);
        HandWidgetsRuntime.Create();
    }
}

/// <summary>Config entries for the hand-held HUD widgets. Read live every frame.</summary>
internal sealed class HandWidgetsSettings
{
    public ConfigEntry<RingPlacement> Ring;
    public ConfigEntry<float> RingHaptics;
    public ConfigEntry<FeedPlacement> Feed;
    public ConfigEntry<float> FeedWidth;

    public static HandWidgetsSettings Bind(ConfigFile cfg)
    {
        const string section = "UI.Hand";
        ConfigMigration.Removed(cfg, section, "ProgressRingSize");
        return new HandWidgetsSettings
        {
            Ring = cfg.Bind(
                section,
                "ProgressRing",
                RingPlacement.Hand,
                "Where you see how far a hold is. Hand: a bar in the hint at the item or target; Hud: the game's ring on the HUD."
            ),
            RingHaptics = cfg.Bind(
                section,
                "ProgressHaptics",
                0.3f,
                new ConfigDescription(
                    "Hidden: 0 turns off the ticks during a hold; any other value plays them at the usual strength.",
                    new AcceptableValueRange<float>(0f, 1f),
                    UI.Settings.VRTab.HiddenTag
                )
            ),
            Feed = cfg.Bind(
                section,
                "FriendFeed",
                FeedPlacement.OffHand,
                "Where you see friends using items on you. OffHand: the hand that is not your main hand."
            ),
            FeedWidth = cfg.Bind(
                section,
                "FriendFeedWidth",
                0.12f,
                Range("Width of the friend feed on the hand, in metres.", 0.05f, 0.3f)
            ),
        };
    }

    private static ConfigDescription Range(string text, float min, float max) =>
        new(text, new AcceptableValueRange<float>(min, max));
}
