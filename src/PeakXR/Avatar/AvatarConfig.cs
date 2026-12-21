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
                "Your character's arms follow your tracked hands, and other VR players' arms follow theirs."
            ),
            fingers = file.Bind(
                s,
                "FingerCurls",
                true,
                "Your character's fingers curl with your grip on the controllers and close around held items."
            ),
            headLook = file.Bind(
                s,
                "HeadLook",
                true,
                "Other VR players' heads follow their headsets, and your own head turns on its neck past your body."
            ),
            bodyLean = file.Bind(
                s,
                "BodyLean",
                true,
                "Your character's upper body leans with your head, so its shoulders and hands come along."
            ),
            reachGhostHand = file.Bind(
                s,
                "ReachGhostHand",
                true,
                "A faint ghost hand shows where your real hand is when it reaches further than your character's arm can."
            ),
            retargetItems = file.Bind(
                s,
                "ItemsFollowHand",
                true,
                "Held items sit in the hand that holds them instead of in front of your face; only you see the change."
            ),
            ownBody = file.Bind(
                s,
                "OwnBody",
                ShowArms,
                new ConfigDescription(
                    "What of your own body you see. Vanilla: as the game hides it. Arms: body and arms. Everything: all of it.",
                    new AcceptableValueList<string>(ShowVanilla, ShowArms, ShowAll)
                )
            ),
            wristBack = file.Bind(
                s,
                "WristOffsetBack",
                0.07f,
                new ConfigDescription(
                    "Moves the drawn wrist back along your forearm from the controller grip.",
                    new AcceptableValueRange<float>(-0.1f, 0.25f)
                )
            ),
            wristSide = file.Bind(
                s,
                "WristOffsetSide",
                0f,
                new ConfigDescription(
                    "Moves the drawn wrist toward the back of your hand from the controller grip.",
                    new AcceptableValueRange<float>(-0.1f, 0.1f)
                )
            ),
            wristUp = file.Bind(
                s,
                "WristOffsetUp",
                0f,
                new ConfigDescription(
                    "Moves the drawn wrist toward your thumb from the controller grip.",
                    new AcceptableValueRange<float>(-0.1f, 0.1f)
                )
            ),
            handPitch = file.Bind(
                s,
                "HandPitch",
                0f,
                new ConfigDescription(
                    "Tilts the drawn hand up or down to match how you hold the controller.",
                    new AcceptableValueRange<float>(-90f, 90f)
                )
            ),
            handYaw = file.Bind(
                s,
                "HandYaw",
                0f,
                new ConfigDescription(
                    "Turns the drawn hand left or right to match how you hold the controller.",
                    new AcceptableValueRange<float>(-90f, 90f)
                )
            ),
            handRoll = file.Bind(
                s,
                "HandRoll",
                0f,
                new ConfigDescription(
                    "Rolls the drawn hand to match how you hold the controller.",
                    new AcceptableValueRange<float>(-90f, 90f)
                )
            ),
            handScale = file.Bind(
                s,
                "HandScale",
                Core.HandScale.Default,
                new ConfigDescription(
                    "Draws your own hands smaller if the game's cartoon hands look too big; only you see it.",
                    new AcceptableValueRange<float>(Core.HandScale.Min, Core.HandScale.Max)
                )
            ),
            heldItemScale = file.Bind(
                "Interaction",
                "HeldItemScale",
                DefaultHeldItemScale,
                new ConfigDescription(
                    "Draws the item in your hand smaller so it blocks less of your view; only you see it.",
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
                "Turns a held launcher, blowgun or piton so it points where your controller aims, and shots go there."
            ),
        };
        Instance = c;
        var neckBack = file.Bind(
            s,
            "NeckBack",
            -Core.BodySlotLayout.NeckFromHead.Z,
            new ConfigDescription(
                "How far behind your eyes your head turns and nods, so turning or looking down does not move your body.",
                new AcceptableValueRange<float>(0f, 0.2f)
            )
        );
        var neckDrop = file.Bind(
            s,
            "NeckDrop",
            -Core.BodySlotLayout.NeckFromHead.Y,
            new ConfigDescription(
                "How far below your eyes your head turns and nods, so looking at the floor does not crouch.",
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
