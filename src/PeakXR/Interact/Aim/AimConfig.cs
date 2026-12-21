using BepInEx.Configuration;

namespace PeakXR.Interact.Aim;

/// <summary>Aimed-tool settings, bound by <see cref="AimFeature"/>.</summary>
internal sealed class AimConfig
{
    private const string Section = "Interaction.Aim";

    public static AimConfig Instance { get; private set; } = new();

    private ConfigEntry<bool> handAim,
        aimLine,
        shotHaptics;
    private ConfigEntry<float> twoHandMinSeparation;

    /// <summary>Aimed tools aim from the holding hand instead of the head.</summary>
    public bool AimFromHand => handAim?.Value ?? true;

    /// <summary>Thin line from the holding hand to the aim point while aiming a tool.</summary>
    public bool AimLine => aimLine?.Value ?? true;

    /// <summary>A recoil thump on the holding hand when a launcher fires (with <c>HapticDetail</c> Full).</summary>
    public bool ShotHaptics => shotHaptics?.Value ?? true;

    public static void Bind(ConfigFile file)
    {
        var cfg = new AimConfig
        {
            handAim = file.Bind(
                Section,
                "HandAim",
                true,
                "Ropes, launchers, pitons, darts and placed items aim where your hand points instead of where you look."
            ),
            twoHandMinSeparation = file.Bind(
                Section,
                "TwoHandMinSeparation",
                0.15f,
                new ConfigDescription(
                    "With your free hand also on a tool, it aims along the line between your hands once they are this far apart.",
                    new AcceptableValueRange<float>(0.05f, 0.5f)
                )
            ),
            aimLine = file.Bind(
                Section,
                "AimLine",
                true,
                "Shows a thin line from your hand to the aim point while your finger is on an aimed tool's trigger."
            ),
            // Folded into HapticDetail (Full plays it): hidden from the VR tab, still read from the file.
            shotHaptics = file.Bind(
                Section,
                "ShotHaptics",
                true,
                new ConfigDescription(
                    "A thump in the holding hand when a launcher fires; plays only with full vibration detail.",
                    null,
                    UI.Settings.VRTab.HiddenTag
                )
            ),
        };
        Instance = cfg;
        HandAim.TwoHandMinSeparation = cfg.twoHandMinSeparation.Value;
        cfg.twoHandMinSeparation.SettingChanged += (_, _) =>
            HandAim.TwoHandMinSeparation = cfg.twoHandMinSeparation.Value;
    }
}
