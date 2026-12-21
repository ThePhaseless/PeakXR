using BepInEx.Configuration;

namespace PeakXR.Interact.Physical;

/// <summary>Physical item gesture settings, bound by <see cref="ItemGesturesFeature"/>. Each turns one gesture off
/// and leaves its button path (grip-hold interact, trigger use) as the only way.</summary>
internal sealed class ItemGesturesConfig
{
    public static ItemGesturesConfig Instance { get; private set; } = new();

    private ConfigEntry<bool> cookOverFire,
        liftLid,
        touchStatue,
        bugleAtMouth,
        lightWithFlame,
        pressToBody,
        warmHands,
        parasolRunner,
        readAtFace,
        communeAtFace,
        triggerEats;

    public bool CookOverFire => cookOverFire?.Value ?? true;
    public bool LiftLid => liftLid?.Value ?? true;
    public bool TouchStatue => touchStatue?.Value ?? true;
    public bool BugleAtMouth => bugleAtMouth?.Value ?? true;
    public bool LightWithFlame => lightWithFlame?.Value ?? true;
    public bool PressToBody => pressToBody?.Value ?? true;
    public bool WarmHands => warmHands?.Value ?? true;
    public bool ParasolRunner => parasolRunner?.Value ?? true;
    public bool ReadAtFace => readAtFace?.Value ?? true;
    public bool CommuneAtFace => communeAtFace?.Value ?? true;
    public bool TriggerEats => triggerEats?.Value ?? false;

    public static void Bind(ConfigFile file)
    {
        const string s = "Interaction";
        Instance = new ItemGesturesConfig
        {
            cookOverFire = file.Bind(
                s,
                "CookOverFire",
                true,
                "Hold a cookable item over a lit campfire to cook it for as long as it stays in the heat."
            ),
            liftLid = file.Bind(
                s,
                "LiftLidToOpen",
                true,
                "Grip the top of a suitcase and lift the lid to open it."
            ),
            touchStatue = file.Bind(
                s,
                "TouchStatue",
                true,
                "Keep a hand on a revival statue to use it; take the hand away to stop."
            ),
            bugleAtMouth = file.Bind(
                s,
                "BugleAtMouth",
                true,
                "Raise a bugle to your mouth to play it, and tilt the bell up or down for a higher or lower note."
            ),
            lightWithFlame = file.Bind(
                s,
                "LightWithFlame",
                true,
                "Touch a lit torch, flare, candle or lantern to a fuse, ghost fire or unlit campfire to light it."
            ),
            pressToBody = file.Bind(
                s,
                "PressToBody",
                true,
                "Hold a bandage or healing item on your chest or forearm to use it, or on a friend to use it on them."
            ),
            warmHands = file.Bind(
                s,
                "WarmHandsAtFire",
                true,
                "A hand near a campfire's flames feels a crackling rumble; the game's warmth is unchanged."
            ),
            parasolRunner = file.Bind(
                s,
                "ParasolRunner",
                true,
                "Grip a held parasol's shaft with your free hand and push up to open it, or pull down to close it."
            ),
            readAtFace = file.Bind(
                s,
                "ReadAtFace",
                true,
                "The Book of Bones reads only when held open at eye level, because reading it turns you into a skeleton."
            ),
            triggerEats = file.Bind(
                s,
                "TriggerEats",
                false,
                "Eat and drink with the trigger too, for seated play."
            ),
            communeAtFace = file.Bind(
                s,
                "CommuneAtFace",
                true,
                "The Cursed Skull and Scout's Honor work only when held eye to eye, because they kill or warp you."
            ),
        };
    }
}
