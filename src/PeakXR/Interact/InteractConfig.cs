using BepInEx.Configuration;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.VR;

namespace PeakXR.Interact;

/// <summary>Physical interaction settings, bound by <see cref="PhysicalInteractionFeature"/>.</summary>
internal sealed class InteractConfig
{
    public static InteractConfig Instance { get; private set; } = new();

    private ConfigEntry<bool> physicalGrab,
        handAim,
        eatAtMouth,
        physicalThrow,
        releaseToDrop,
        physicalClimb,
        staminaHaptics,
        armLunge,
        climbFromHand,
        climbHoverRing,
        climbSurfaceFeel,
        requireTwoHands,
        haptics;
    private ConfigEntry<float> grabRadius,
        throwSpeed,
        throwScale,
        throwFullSpeed,
        climbRadius,
        climbReachAssist,
        climbGain,
        regripGrace,
        lungeSpeed,
        hapticStrength;
    private ConfigEntry<string> dropButton;
    private ConfigEntry<HapticDetail> hapticDetail;
    private ConfigEntry<GripMode> gripMode;

    public bool PhysicalGrab => physicalGrab?.Value ?? true;
    public bool HandAimedInteract => handAim?.Value ?? true;
    public bool EatAtMouth => eatAtMouth?.Value ?? true;
    public bool PhysicalThrow => physicalThrow?.Value ?? true;
    public bool ReleaseToDrop => releaseToDrop?.Value ?? true;
    public bool PhysicalClimb => physicalClimb?.Value ?? true;
    public bool Haptics => haptics?.Value ?? true;
    public float GrabRadius => grabRadius?.Value ?? 0.12f;
    public float ThrowSpeed => throwSpeed?.Value ?? 2f;
    public float ThrowScale => throwScale?.Value ?? 1f;
    public float ThrowFullSpeed => throwFullSpeed?.Value ?? 7f;
    public float ClimbRadius => climbRadius?.Value ?? 0.1f;
    public float ClimbReachAssist => climbReachAssist?.Value ?? 0.2f;
    public float ClimbGain => climbGain?.Value ?? 1f;
    public float ClimbRegripGrace => regripGrace?.Value ?? 0.25f;
    public bool StaminaHaptics => staminaHaptics?.Value ?? true;
    public bool ArmLunge => armLunge?.Value ?? true;
    public bool ClimbFromHand => climbFromHand?.Value ?? true;
    public bool ClimbHoverRing => climbHoverRing?.Value ?? true;
    public bool ClimbSurfaceFeel => climbSurfaceFeel?.Value ?? true;
    public bool RequireTwoHands => requireTwoHands?.Value ?? true;

    /// <summary>The setting itself, for the self-test (vr.61b).</summary>
    internal ConfigEntry<bool> RequireTwoHandsEntry => requireTwoHands;
    public float LungeSpeed => lungeSpeed?.Value ?? 2.5f;
    public float HapticStrength => hapticStrength?.Value ?? HapticScale.DefaultStrength;
    public HapticDetail HapticDetail => hapticDetail?.Value ?? HapticDetail.Full;

    /// <summary>The setting itself, for the self-test (vr.233).</summary>
    internal ConfigEntry<HapticDetail> HapticDetailEntry => hapticDetail;

    /// <summary>The setting itself, for the self-test (vr.445).</summary>
    internal ConfigEntry<bool> ReleaseToDropEntry => releaseToDrop;

    public GripMode GripMode => gripMode?.Value ?? GripMode.Hold;

    /// <summary>The setting itself, for the self-test (vr.237, vr.238).</summary>
    internal ConfigEntry<GripMode> GripModeEntry => gripMode;

    /// <summary>The configured drop button (<c>DominantSecondary</c>, <c>LeftPrimary</c> ... or <c>None</c>), so the
    /// locomotion layout can keep its own actions off it. Parse with <see cref="ButtonName.TryParse"/>.</summary>
    public string DropButton => dropButton?.Value ?? DefaultDropButton;

    private const string DefaultDropButton = "DominantSecondary";

    /// <summary>State of the configured drop/throw-charge button this frame.</summary>
    public bool DropButtonDown()
    {
        if (!ButtonName.TryParse(DropButton, VRInput.LeftHanded, out bool left, out var control))
            return false;
        ref var h = ref VRInput.Hand(left);
        return control switch
        {
            VRControl.Primary => h.Primary,
            VRControl.Secondary => h.Secondary,
            VRControl.StickClick => h.StickClick,
            _ => false,
        };
    }

    public static void Bind(ConfigFile file)
    {
        const string s = "Interaction";
        // Read before Bind consumes it: was a strength saved on the old scale?
        string strengthSaved = ConfigMigration.SavedText(file, s, "HapticStrength");
        // Interaction.TriggerUse is gone (#77): the trigger is the layout's only use control, and a fist's trigger is
        // already no use (#48). A saved off would have left no way to use items.
        if (
            bool.TryParse(ConfigMigration.Removed(file, s, "TriggerUse"), out bool triggerUse)
            && !triggerUse
        )
            Plugin.Log.LogInfo(
                "[config] Interaction.TriggerUse is removed and its saved off is ignored: the trigger always uses items"
            );
        Instance = new InteractConfig
        {
            physicalGrab = file.Bind(
                s,
                "GrabToPickUp",
                true,
                "Close your grip near an item, rope, vine or handle to grab it."
            ),
            grabRadius = file.Bind(
                s,
                "GrabRadius",
                0.12f,
                new ConfigDescription(
                    "How far from your hand things can be grabbed.",
                    new AcceptableValueRange<float>(0.05f, 0.3f)
                )
            ),
            handAim = file.Bind(
                s,
                "HandAimedInteract",
                true,
                "Point at things to interact with them, or aim an open hand at a loose item and grip to take it."
            ),
            eatAtMouth = file.Bind(
                s,
                "EatAtMouth",
                true,
                "Hold food or drink still at your mouth to eat or drink it."
            ),
            physicalThrow = file.Bind(
                s,
                "ThrowByHand",
                true,
                "Let go of the grip while swinging your hand to throw the item at your hand's speed."
            ),
            throwSpeed = file.Bind(
                s,
                "ThrowMinSpeed",
                2f,
                new ConfigDescription(
                    "How fast your hand must move as you let go for it to count as a throw.",
                    new AcceptableValueRange<float>(0.5f, 6f)
                )
            ),
            throwScale = file.Bind(
                s,
                "ThrowVelocityScale",
                1f,
                new ConfigDescription(
                    "Multiplies how fast a thrown item leaves your hand.",
                    new AcceptableValueRange<float>(0.5f, 2.5f)
                )
            ),
            throwFullSpeed = file.Bind(
                s,
                "ThrowFullSpeed",
                7f,
                new ConfigDescription(
                    "How fast your hand must move as you let go to throw as hard as the game's fully charged throw.",
                    new AcceptableValueRange<float>(3f, 15f)
                )
            ),
            gripMode = file.Bind(
                s,
                "GripMode",
                GripMode.Hold,
                "Hold the grip to hang on, or press once to hold and again to let go."
            ),
            releaseToDrop = file.Bind(
                s,
                "ReleaseToDrop",
                true,
                "Open your hand slowly to drop the held item."
            ),
            dropButton = file.Bind(
                s,
                "DropButton",
                DefaultDropButton,
                new ConfigDescription(
                    "A button that drops the held item, or throws it when held. Dominant and OffHand follow your main hand.",
                    new AcceptableValueList<string>(ButtonName.All)
                )
            ),
            physicalClimb = file.Bind(
                s,
                "GrabToClimb",
                true,
                "Grip a wall to climb it and pull yourself up with your arms."
            ),
            climbRadius = file.Bind(
                s,
                "ClimbGrabRadius",
                0.1f,
                new ConfigDescription(
                    "How close your hand must be to a wall to grab it.",
                    new AcceptableValueRange<float>(0.03f, 0.25f)
                )
            ),
            climbReachAssist = file.Bind(
                s,
                "ClimbReachAssist",
                0.2f,
                new ConfigDescription(
                    "How far past an outstretched hand a grip still catches rock, so a sloped face needs no lean.",
                    new AcceptableValueRange<float>(0f, 0.35f)
                )
            ),
            climbGain = file.Bind(
                s,
                "ClimbArmGain",
                1f,
                new ConfigDescription(
                    "How far your body moves for each metre your arms pull while climbing.",
                    new AcceptableValueRange<float>(0.5f, 2f)
                )
            ),
            regripGrace = file.Bind(
                s,
                "ClimbRegripGrace",
                0.25f,
                new ConfigDescription(
                    "How long a climb lasts with no hand on the wall, so a hand-over-hand regrip does not drop you.",
                    new AcceptableValueRange<float>(0f, 0.6f)
                )
            ),
            staminaHaptics = file.Bind(
                s,
                "StaminaHaptics",
                true,
                "A gripping hand feels a slip when you start sliding down the wall."
            ),
            armLunge = file.Bind(
                s,
                "ArmLunge",
                true,
                "Throw your last climbing hand upward as you let go to lunge that way."
            ),
            lungeSpeed = file.Bind(
                s,
                "LungeSpeed",
                2.5f,
                new ConfigDescription(
                    "How fast your hand must rise as you let go for a lunge to count.",
                    new AcceptableValueRange<float>(1f, 6f)
                )
            ),
            climbFromHand = file.Bind(
                s,
                "ClimbGrabFromHand",
                true,
                "A wall grab looks for rock at your hand instead of along your view."
            ),
            climbHoverRing = file.Bind(
                s,
                "ClimbHoverRing",
                true,
                "A faint chalk ring under an open hand marks rock you can grab."
            ),
            // Folded into HapticDetail (Full plays it): hidden from the VR tab, still read from the file.
            climbSurfaceFeel = file.Bind(
                s,
                "ClimbSurfaceFeel",
                true,
                new ConfigDescription(
                    "A caught fall ratchets in your hand and a sliding vine whirrs, felt only with full vibration detail.",
                    null,
                    UI.Settings.VRTab.HiddenTag
                )
            ),
            requireTwoHands = file.Bind(
                s,
                "RequireTwoHands",
                true,
                "Two-handed tools such as the rescue hook need your other hand on them before they work."
            ),
            haptics = file.Bind(
                s,
                "Haptics",
                true,
                "Controller vibration for grabs, uses, climbing, refusals and menus."
            ),
            hapticStrength = file.Bind(
                s,
                "HapticStrength",
                HapticScale.DefaultStrength,
                new ConfigDescription(
                    "How strong every controller vibration is, in play and in menus.",
                    new AcceptableValueRange<float>(0f, HapticScale.MaxStrength)
                )
            ),
            hapticDetail = file.Bind(
                s,
                "HapticDetail",
                HapticDetail.Full,
                "Which vibrations play. Full: all of them, extras included. Essential: grabs, uses, refusals and danger."
            ),
        };
        // Before hand roles existed the default was written to every config file as RightSecondary. That is the
        // same button as DominantSecondary for a right-handed player, so move it to the role name once and let it
        // follow Input.DominantHand. A player who picks RightSecondary again afterwards keeps it.
        var migrated = file.Bind(
            s,
            "DropButtonRoles",
            false,
            new ConfigDescription(
                "Internal: the drop button was moved to hand-role names.",
                null,
                UI.Settings.VRTab.HiddenTag
            )
        );
        // The default moved from 0.5 to 1 and the scale doubled: 0.5 becomes 1, any other value is doubled, so
        // everyone feels what they felt before.
        ConfigMigration.Rescale(
            Instance.hapticStrength,
            HapticScale.OldDefaultStrength,
            HapticScale.DefaultStrength / HapticScale.OldDefaultStrength,
            0f,
            HapticScale.MaxStrength,
            strengthSaved
        );
        var drop = Instance.dropButton;
        if (!migrated.Value)
        {
            if (drop.Value == "RightSecondary")
            {
                drop.Value = DefaultDropButton;
                // A left-hander who chose RightSecondary on purpose now drops with the left hand: say so.
                Plugin.Log.LogInfo(
                    $"[interact] DropButton RightSecondary moved to {DefaultDropButton}; set it again to keep the right hand"
                );
            }
            migrated.Value = true;
        }
    }
}
