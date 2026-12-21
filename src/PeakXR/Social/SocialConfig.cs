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
                "Close your grip on a friend to interact through the game's own actions: pull a stuck or climbing "
                    + "friend up (empty hand), carry or drop a passed-out friend, open their backpack from behind, "
                    + "pluck thorns, arrows and ticks (yours or theirs) and pull off stuck items. Hold the grip as long as "
                    + "the game's hold time."
            ),
            reach = file.Bind(
                s,
                "HandReach",
                0.2f,
                new ConfigDescription(
                    "How close (metres) a hand must be to a friend's body to grab it. Thorns and stuck items need "
                        + "about half of this.",
                    new AcceptableValueRange<float>(0.1f, 0.4f)
                )
            ),
            reachOut = file.Bind(
                s,
                "ReachOut",
                true,
                "Stretch an open hand toward a friend who needs help, up to the game's 4 m and where you look. A ring "
                    + "marks them; close the grip to pull them up. Not while climbing. Off: only a grip on their body "
                    + "helps (or the off hand's trigger)."
            ),
            reachOutStretch = file.Bind(
                s,
                "ReachOutStretch",
                Core.ReachOut.DefaultStretch,
                new ConfigDescription(
                    "How far the arm must be out, as a fraction of your measured reach, before an open hand pointed "
                        + "at a friend counts. Higher means fewer accidental reaches.",
                    new AcceptableValueRange<float>(0.4f, 0.95f)
                )
            ),
            carryBothHands = file.Bind(
                s,
                "CarryWithBothHands",
                true,
                "Lifting a passed-out friend needs both hands on their body. Off: one grip carries."
            ),
            feedAtMouth = file.Bind(
                s,
                "FeedAtMouth",
                true,
                "Hold food to a friend's mouth to feed them, as you eat at your own (the game's use-on-friend, with "
                    + "its ring); pull it away to stop. The trigger there feeds at once. Hold a bandage or medicine on "
                    + "their chest to use it on them, as on your own body. Your hand replaces the "
                    + "face-each-other check; items with their own angle rule keep it."
            ),
            struggle = file.Bind(
                s,
                "StruggleByShaking",
                true,
                "Shake or tear with your hands to struggle out of webs and fly traps. The jump button still works."
            ),
            giveUpGuard = file.Bind(
                s,
                "GiveUpGuard",
                true,
                "While passed out, holding interact makes you give up faster. With this on, a grip no longer "
                    + "counts: hold both grips and both triggers to give up on purpose."
            ),
            // Folded into Interaction.HapticDetail: hidden from the tab, still read from the file.
            graspHaptics = file.Bind(
                s,
                "GraspHaptics",
                true,
                new ConfigDescription(
                    "One thump when your reach catches a friend or a ledge's helping hand catches you. Plays only "
                        + "when Interaction.HapticDetail is Full.",
                    null,
                    VRTab.HiddenTag
                )
            ),
            pullToPluck = file.Bind(
                s,
                "PullToPluck",
                true,
                "Pinch a thorn or arrow, then pull your hand back a few centimetres to start pulling it out. Off: the "
                    + "grip alone starts it."
            ),
            shoveKick = file.Bind(
                s,
                "ShoveKick",
                true,
                "In a custom run with the helping hand set to kick, push both open palms at a friend to kick them. "
                    + "Gripping a friend never kicks."
            ),
            palJumpFeel = file.Bind(
                s,
                "PalJumpFeel",
                true,
                new ConfigDescription(
                    "A rising note when a friend's jump boosts you, and a thump on the off hand when "
                        + "Interaction.HapticDetail is Full.",
                    null,
                    VRTab.HiddenTag
                )
            ),
        };
        // 0.75 of an arm learned to 0.80 m asked a full stretch (#451).
        ConfigMigration.FromOldDefault(Instance.reachOutStretch, 0.75f);
    }
}
