using BepInEx.Configuration;
using PeakXR.Framework;
using PeakXR.UI.Settings;

namespace PeakXR.Social;

/// <summary>Player-to-player interaction settings, bound by <see cref="SocialFeature"/>.</summary>
internal sealed class SocialConfig
{
    public static SocialConfig Instance { get; private set; } = new();

    private ConfigEntry<bool> handInteract,
        carryBothHands,
        feedAtMouth,
        struggle,
        giveUpGuard,
        graspHaptics,
        pullToPluck,
        shoveKick,
        palJumpFeel,
        reachOut;
    private ConfigEntry<float> reach,
        reachOutStretch;

    public bool HandInteract => handInteract?.Value ?? true;

    public bool CarryBothHands => carryBothHands?.Value ?? true;
    public bool FeedAtMouth => feedAtMouth?.Value ?? true;
    public bool Struggle => struggle?.Value ?? true;
    public bool GiveUpGuard => giveUpGuard?.Value ?? true;
    public bool GraspHaptics => graspHaptics?.Value ?? true;
    public bool PullToPluck => pullToPluck?.Value ?? true;
    public bool ShoveKick => shoveKick?.Value ?? true;
    public bool PalJumpFeel => palJumpFeel?.Value ?? true;
    public float Reach => reach?.Value ?? 0.2f;
    public bool ReachOut => reachOut?.Value ?? true;
    public float ReachOutStretch => reachOutStretch?.Value ?? Core.ReachOut.DefaultStretch;

    public static void Bind(ConfigFile file)
    {
        const string s = "Social";
        // Carried sway is gone (haptics rework): a moving carrier is not news. Drop the saved key so it does not linger.
        if (ConfigMigration.Removed(file, s, "CarriedSway") != null)
            Plugin.Log.LogInfo(
                "[config] Social.CarriedSway is removed: being carried no longer vibrates"
            );
        Instance = new SocialConfig
        {
            handInteract = file.Bind(
                s,
                "HandInteract",
                true,
                "Grip a friend to help them up, carry them, open their backpack or pluck thorns, as the game's actions do."
            ),
            reach = file.Bind(
                s,
                "HandReach",
                0.2f,
                new ConfigDescription(
                    "How close your hand must be to a friend's body to grab it.",
                    new AcceptableValueRange<float>(0.1f, 0.4f)
                )
            ),
            reachOut = file.Bind(
                s,
                "ReachOut",
                true,
                "Stretch an open hand toward a friend who needs help, then grip to pull them up."
            ),
            reachOutStretch = file.Bind(
                s,
                "ReachOutStretch",
                Core.ReachOut.DefaultStretch,
                new ConfigDescription(
                    "How far your arm must stretch to reach out; higher means fewer accidental reaches.",
                    new AcceptableValueRange<float>(0.4f, 0.95f)
                )
            ),
            carryBothHands = file.Bind(
                s,
                "CarryWithBothHands",
                true,
                "Lifting a passed-out friend needs both your hands on their body."
            ),
            feedAtMouth = file.Bind(
                s,
                "FeedAtMouth",
                true,
                "Hold food to a friend's mouth to feed them, or a bandage on their chest to heal them."
            ),
            struggle = file.Bind(
                s,
                "StruggleByShaking",
                true,
                "Shake or tear with your hands to struggle out of webs and fly traps."
            ),
            giveUpGuard = file.Bind(
                s,
                "GiveUpGuard",
                true,
                "While you are passed out, giving up needs both grips and both triggers, so a stray grip never does it."
            ),
            // Folded into Interaction.HapticDetail: hidden from the tab, still read from the file.
            graspHaptics = file.Bind(
                s,
                "GraspHaptics",
                true,
                new ConfigDescription(
                    "One thump when your reach catches a friend or a friend catches you; plays only with full vibration detail.",
                    null,
                    VRTab.HiddenTag
                )
            ),
            pullToPluck = file.Bind(
                s,
                "PullToPluck",
                true,
                "Pinch a thorn or arrow and pull your hand back a little to start pulling it out."
            ),
            shoveKick = file.Bind(
                s,
                "ShoveKick",
                true,
                "In a custom run with kicking on, push both open palms at a friend to kick them."
            ),
            palJumpFeel = file.Bind(
                s,
                "PalJumpFeel",
                true,
                new ConfigDescription(
                    "A rising note when a friend's jump boosts you, and a thump with full vibration detail.",
                    null,
                    VRTab.HiddenTag
                )
            ),
        };
        // 0.75 of an arm learned to 0.80 m asked a full stretch (#451).
        ConfigMigration.FromOldDefault(Instance.reachOutStretch, 0.75f);
    }
}
