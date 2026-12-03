using BepInEx.Configuration;

namespace PeakXR.Avatar;

/// <summary>Avatar settings, bound by <see cref="AvatarFeature"/>. Read every frame through cheap properties.</summary>
internal sealed class AvatarConfig
{
    public const string ShowVanilla = "Vanilla";
    public const string ShowArms = "Arms";
    public const string ShowAll = "Everything";

    /// <summary>Defaults stand in until the feature binds the real entries (and in unit-less contexts).</summary>
    public static AvatarConfig Instance { get; private set; } = new();

    private ConfigEntry<bool> armIK,
        fingers,
        headLook,
        bodyLean,
        retargetItems,
        reachGhostHand,
        aimHoldAlignment;
    private ConfigEntry<string> ownBody;
    private ConfigEntry<float> wristBack,
        wristSide,
        wristUp,
        handPitch,
        handYaw,
        handRoll,
        heldItemScale,
        handScale;

    public bool ArmIK => armIK?.Value ?? true;
    public bool Fingers => fingers?.Value ?? true;
    public bool HeadLook => headLook?.Value ?? true;
    public bool BodyLean => bodyLean?.Value ?? true;
    public bool RetargetItems => retargetItems?.Value ?? true;
    public bool ReachGhostHand => reachGhostHand?.Value ?? true;
    public bool AimHoldAlignment => aimHoldAlignment?.Value ?? true;
    public string OwnBody => ownBody?.Value ?? ShowArms;
    public float WristBack => wristBack?.Value ?? 0.07f;
    public float WristSide => wristSide?.Value ?? 0f;
    public float WristUp => wristUp?.Value ?? 0f;
    public float HandPitch => handPitch?.Value ?? 0f;
    public float HandYaw => handYaw?.Value ?? 0f;
    public float HandRoll => handRoll?.Value ?? 0f;
    public float HeldItemScale => heldItemScale?.Value ?? DefaultHeldItemScale;
    public float HandScale => handScale?.Value ?? Core.HandScale.Default;
    public ConfigEntry<float> HandScaleEntry => handScale;

    /// <summary>The setting itself, for the self-test (vr.595).</summary>
    internal ConfigEntry<bool> ArmIKEntry => armIK;

    /// <summary>The game's props are sized for a flat camera between two hands (an apple 0.42 m across, the rope
    /// shooter 1.3 m long); three quarters keeps them recognisable while they stop filling the view.</summary>
    public const float DefaultHeldItemScale = 0.75f;

    public static void Bind(ConfigFile file)
    {
        const string s = "Avatar";
        var c = new AvatarConfig
        {
            armIK = file.Bind(
                s,
                "ArmIK",
                true,
                "Arms follow tracked hands (yours and other modded players'). Off: vanilla arm animation."
            ),
            fingers = file.Bind(
                s,
                "FingerCurls",
                true,
                "Curl the character's fingers from controller touch/grip, with grip poses when holding items."
            ),
            headLook = file.Bind(
                s,
                "HeadLook",
                true,
                "Other modded players' heads follow their headset, including tilt. Your own head turns on its neck "
                    + "past your body's heading (seen in a mirror, a photo or your shadow)."
            ),
            bodyLean = file.Bind(
                s,
                "BodyLean",
                true,
                "The character's upper body leans toward your headset (yours and other modded players'), so its "
                    + "shoulders and hands come along when you lean over something."
            ),
            reachGhostHand = file.Bind(
                s,
                "ReachGhostHand",
                true,
                "When your real hand reaches further than your character's arm can (a deep stoop, a long reach), a "
                    + "faint ghost hand shows where your hand really is. Only you see it."
            ),
            retargetItems = file.Bind(
                s,
                "ItemsFollowHand",
                true,
                "Held items sit in the hand that holds them instead of in front of the face. Only changes what you see."
            ),
            ownBody = file.Bind(
                s,
                "OwnBody",
                ShowArms,
                new ConfigDescription(
                    "What of your own body you see in VR. Vanilla: the game's first-person hiding. Arms: body and arms "
                        + "visible, head, face and hats hidden. Everything: nothing hidden.",
                    new AcceptableValueList<string>(ShowVanilla, ShowArms, ShowAll)
                )
            ),
            wristBack = file.Bind(
                s,
                "WristOffsetBack",
                0.07f,
                new ConfigDescription(
                    "Metres from the controller grip back toward the forearm to the wrist.",
                    new AcceptableValueRange<float>(-0.1f, 0.25f)
                )
            ),
            wristSide = file.Bind(
                s,
                "WristOffsetSide",
                0f,
                new ConfigDescription(
                    "Metres from the controller grip toward the back of the hand (mirrored for the left hand).",
                    new AcceptableValueRange<float>(-0.1f, 0.1f)
                )
            ),
            wristUp = file.Bind(
                s,
                "WristOffsetUp",
                0f,
                new ConfigDescription(
                    "Metres from the controller grip toward the thumb side to the wrist.",
                    new AcceptableValueRange<float>(-0.1f, 0.1f)
                )
            ),
            handPitch = file.Bind(
                s,
                "HandPitch",
                0f,
                new ConfigDescription(
                    "Hand rotation tweak in degrees (pitch).",
                    new AcceptableValueRange<float>(-90f, 90f)
                )
            ),
            handYaw = file.Bind(
                s,
                "HandYaw",
                0f,
                new ConfigDescription(
                    "Hand rotation tweak in degrees (yaw, mirrored for the left hand).",
                    new AcceptableValueRange<float>(-90f, 90f)
                )
            ),
            handRoll = file.Bind(
                s,
                "HandRoll",
                0f,
                new ConfigDescription(
                    "Hand rotation tweak in degrees (roll, mirrored for the left hand).",
                    new AcceptableValueRange<float>(-90f, 90f)
                )
            ),
            handScale = file.Bind(
                s,
                "HandScale",
                Core.HandScale.Default,
                new ConfigDescription(
                    "Draws your own hands smaller (your forearms and upper arms taper to match), about where you hold the "
                        + "controller, if the game's chunky cartoon hands look too big in front of your eyes; 0.5 is about a "
                        + "real hand's size. Only what you see: grabbing, reach, physics and what other players see keep the "
                        + "game's size. 1 = game size (the default).",
                    new AcceptableValueRange<float>(Core.HandScale.Min, Core.HandScale.Max)
                )
            ),
            heldItemScale = file.Bind(
                "Interaction",
                "HeldItemScale",
                DefaultHeldItemScale,
                new ConfigDescription(
                    "Draws the item in your hand smaller, about where your hand holds it, so it blocks less of the view. "
                        + "Only what you see: its physics and what other players see keep the game's size. 1 = game size.",
                    new AcceptableValueRange<float>(
                        Core.SelfTestHeldScale.Min,
                        Core.SelfTestHeldScale.Max
                    )
                )
            ),
            aimHoldAlignment = file.Bind(
                "Interaction",
                "AimHoldAlignment",
                true,
                "Turns a held launcher, blowgun or piton in your hand so its barrel or blade points where your "
                    + "controller aims, so shots go there; its grip may stick out of the fist. Off: the game's own hold, "
                    + "where shots follow the barrel as it lies in the hand. Also how you see other VR players hold them."
            ),
        };
        Instance = c;
        var neckBack = file.Bind(
            s,
            "NeckBack",
            -Core.BodySlotLayout.NeckFromHead.Z,
            new ConfigDescription(
                "Metres from your eyes back to the point your head turns and nods about. Your character stands "
                    + "under this point and your belt hangs from it, so a turn or a look down does not move them.",
                new AcceptableValueRange<float>(0f, 0.2f)
            )
        );
        var neckDrop = file.Bind(
            s,
            "NeckDrop",
            -Core.BodySlotLayout.NeckFromHead.Y,
            new ConfigDescription(
                "Metres from your eyes down to the point your head turns and nods about (see Avatar.NeckBack). "
                    + "A crouch is measured at this point, so looking at the floor does not crouch.",
                new AcceptableValueRange<float>(0f, 0.25f)
            )
        );
        LocalAvatar.BindNeck(neckBack, neckDrop);
        // 0.55 was derived through the old fixed 0.87 world scale; the world now follows the real eye height (~1).
        Framework.ConfigMigration.FromOldDefault(c.handScale, 0.55f);
        // 0.5 (a real hand's size) gave way to the game's own hand (#200).
        Framework.ConfigMigration.FromOldDefault(c.handScale, 0.5f);
    }
}
