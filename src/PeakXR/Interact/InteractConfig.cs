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
                "Close your grip near an item, rope, vine or handle to grab it through the game's normal pickup. "
                    + "Off, or with nothing in reach: grip works as the interact button (aimed by head, or by a pointing hand)."
            ),
            grabRadius = file.Bind(
                s,
                "GrabRadius",
                0.12f,
                new ConfigDescription(
                    "How far from the hand (metres) things can be grabbed.",
                    new AcceptableValueRange<float>(0.05f, 0.3f)
                )
            ),
            handAim = file.Bind(
                s,
                "HandAimedInteract",
                true,
                "Aim interaction with your hand instead of your head: point (grip closed, index straight) at a target, or aim an open hand at a loose item within the game's reach and grip to take it into that hand."
            ),
            eatAtMouth = file.Bind(
                s,
                "EatAtMouth",
                true,
                "Hold food or drink still at your mouth to eat or drink it (holds primary use while it stays there). The trigger "
                    + "alone does not eat unless Interaction.TriggerEats is on."
            ),
            physicalThrow = file.Bind(
                s,
                "ThrowByHand",
                true,
                "Let go of the grip while swinging the holding hand to throw the item with your hand's velocity."
            ),
            throwSpeed = file.Bind(
                s,
                "ThrowMinSpeed",
                2f,
                new ConfigDescription(
                    "Hand speed (m/s) at release that counts as a throw.",
                    new AcceptableValueRange<float>(0.5f, 6f)
                )
            ),
            throwScale = file.Bind(
                s,
                "ThrowVelocityScale",
                1f,
                new ConfigDescription(
                    "Multiplier on the hand's release velocity, capped at a full-charge throw of the game.",
                    new AcceptableValueRange<float>(0.5f, 2.5f)
                )
            ),
            throwFullSpeed = file.Bind(
                s,
                "ThrowFullSpeed",
                7f,
                new ConfigDescription(
                    "Hand speed (m/s) at release that throws as hard as a fully charged throw of the game. Slower swings "
                        + "throw in between, from ThrowMinSpeed (your hand's own speed) up. A real arm is far slower than "
                        + "the game's charged throw, so without this a coconut never broke and a throw never bonked.",
                    new AcceptableValueRange<float>(3f, 15f)
                )
            ),
            gripMode = file.Bind(
                s,
                "GripMode",
                GripMode.Hold,
                "Hold: keep the grip closed to hang on a wall, rope, vine or handle, to lift a friend, and (with "
                    + "ReleaseToDrop) to keep an item. Toggle, for weak or tired hands: a grip that closes on one of "
                    + "these stays closed when you open your hand, with a tick. Squeeze firmly again and open to let go, "
                    + "with a softer tick."
            ),
            releaseToDrop = file.Bind(
                s,
                "ReleaseToDrop",
                true,
                "A slow grip release drops the held item. Off: the item stays in hand until thrown or dropped with the button."
            ),
            dropButton = file.Bind(
                s,
                "DropButton",
                DefaultDropButton,
                new ConfigDescription(
                    "Button fallback for the game's drop: hold to charge a throw, release to throw or drop. "
                        + "Dominant and OffHand follow Input.DominantHand; Left and Right stay on one controller.",
                    new AcceptableValueList<string>(ButtonName.All)
                )
            ),
            physicalClimb = file.Bind(
                s,
                "GrabToClimb",
                true,
                "Grip a wall to start climbing and pull yourself with your arms. Uses the game's climbing and stamina. "
                    + "Let go with both hands to fall. The trigger climb (game button) keeps working."
            ),
            climbRadius = file.Bind(
                s,
                "ClimbGrabRadius",
                0.1f,
                new ConfigDescription(
                    "How close (metres) a hand must be to a wall to grab it.",
                    new AcceptableValueRange<float>(0.03f, 0.25f)
                )
            ),
            climbReachAssist = file.Bind(
                s,
                "ClimbReachAssist",
                0.2f,
                new ConfigDescription(
                    "How far (metres) past an outstretched hand a grip still catches rock along your reach, so a sloped "
                        + "face needs no lean. The chalk ring shows where it catches. A bent arm gets none; the hold must "
                        + "still be within the game's reach of your head. 0: the hand must be on the rock.",
                    new AcceptableValueRange<float>(0f, 0.35f)
                )
            ),
            climbGain = file.Bind(
                s,
                "ClimbArmGain",
                1f,
                new ConfigDescription(
                    "Body movement per metre of arm pull while climbing.",
                    new AcceptableValueRange<float>(0.5f, 2f)
                )
            ),
            regripGrace = file.Bind(
                s,
                "ClimbRegripGrace",
                0.25f,
                new ConfigDescription(
                    "Seconds a grip climb survives with no hand on the wall, so hand-over-hand regrips do not drop you. "
                        + "0 ends the climb the moment both hands let go.",
                    new AcceptableValueRange<float>(0f, 0.6f)
                )
            ),
            staminaHaptics = file.Bind(
                s,
                "StaminaHaptics",
                true,
                "While climbing, a gripping hand feels a slip and a tick when you start sliding down the wall."
            ),
            armLunge = file.Bind(
                s,
                "ArmLunge",
                true,
                "Throw your last climbing hand upward as you let go to do the game's climb jump (lunge) in that direction. "
                    + "Sprint plus stick keeps working."
            ),
            lungeSpeed = file.Bind(
                s,
                "LungeSpeed",
                2.5f,
                new ConfigDescription(
                    "Upward hand speed (m/s, relative to your body) at release that counts as a lunge.",
                    new AcceptableValueRange<float>(1f, 6f)
                )
            ),
            climbFromHand = file.Bind(
                s,
                "ClimbGrabFromHand",
                true,
                "A wall grab checks the rock right at your hand instead of along your view, so a hand on a hold grabs it. "
                    + "Reach stays the game's: the hold must be within 1.25 m of your head. Off: the game's view ray."
            ),
            climbHoverRing = file.Bind(
                s,
                "ClimbHoverRing",
                true,
                "A faint chalk ring under an open hand marks rock you can grab, with a light tick when the hand first meets it."
            ),
            // Folded into HapticDetail (Full plays it): hidden from the VR tab, still read from the file.
            climbSurfaceFeel = file.Bind(
                s,
                "ClimbSurfaceFeel",
                true,
                new ConfigDescription(
                    "A grab that stops a fall ratchets in the hand, and a sliding vine whirrs (you hear it; with "
                        + "HapticDetail Full one hand feels it too). The catch plays only with HapticDetail Full.",
                    null,
                    UI.Settings.VRTab.HiddenTag
                )
            ),
            requireTwoHands = file.Bind(
                s,
                "RequireTwoHands",
                true,
                "Two-handed tools (the rescue hook, the antizooka) need your other hand on them before they work. "
                    + "Off: they work in one hand, as in the flat game."
            ),
            haptics = file.Bind(
                s,
                "Haptics",
                true,
                "Controller vibration: grab, use, climb grip, refusal cues and menu ticks. Off mutes them all; refusal rings and sounds still show."
            ),
            hapticStrength = file.Bind(
                s,
                "HapticStrength",
                HapticScale.DefaultStrength,
                new ConfigDescription(
                    "Strength of every controller vibration, gameplay and menus alike. 1 is normal, 2 is twice as "
                        + "strong, 0 is off.",
                    new AcceptableValueRange<float>(0f, HapticScale.MaxStrength)
                )
            ),
            hapticDetail = file.Bind(
                s,
                "HapticDetail",
                HapticDetail.Full,
                "Full: every vibration, including the extras: wind gusts, near-wall tick, climb catch and "
                    + "vine feel, grasp and pal-jump thumps, launcher recoil, fire warmth. Essential: only grabs, uses, progress, "
                    + "refusals and danger."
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
                "Internal: DropButton was moved to hand-role names.",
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
