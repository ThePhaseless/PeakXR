using BepInEx.Configuration;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.VR;

namespace PeakXR.Interact.Ping;

/// <summary>Ping settings, bound by <see cref="PingFeature"/>.</summary>
internal sealed class PingConfig
{
    private const string Section = "Interaction.Ping";

    private static readonly string[] Hands = { "Pointing", "Right", "Left" };

    private static readonly string[] Buttons =
    {
        "None",
        "LeftPrimary",
        "LeftSecondary",
        "RightPrimary",
        "RightSecondary",
        "LeftStickClick",
        "RightStickClick",
    };

    public static PingConfig Instance { get; private set; } = new();

    private ConfigEntry<string> hand,
        pingButton;
    private ConfigEntry<bool> aimPreview;
    private ConfigEntry<float> markerAngle;

    public PingAimHand Hand =>
        (hand?.Value ?? "Pointing") switch
        {
            "Left" => PingAimHand.Left,
            "Right" => PingAimHand.Right,
            _ => PingAimHand.Pointing,
        };
    public bool AimPreview => aimPreview?.Value ?? true;
    public float MarkerAngle => markerAngle?.Value ?? 8f;

    /// <summary>State of the configured ping fallback button this frame (false for None).</summary>
    public bool PingButtonDown()
    {
        switch (pingButton?.Value ?? "None")
        {
            case "LeftPrimary":
                return VRInput.Left.Primary;
            case "LeftSecondary":
                return VRInput.Left.Secondary;
            case "RightPrimary":
                return VRInput.Right.Primary;
            case "RightSecondary":
                return VRInput.Right.Secondary;
            case "LeftStickClick":
                return VRInput.Left.StickClick;
            case "RightStickClick":
                return VRInput.Right.StickClick;
            default:
                return false;
        }
    }

    public static void Bind(ConfigFile file)
    {
        // The finger-gun ping is gone (#89): the ping is a button. Drop the saved key so it does not linger.
        ConfigMigration.Removed(file, Section, "FingerGunPing");
        Instance = new PingConfig
        {
            hand = file.Bind(
                Section,
                "Hand",
                "Pointing",
                new ConfigDescription(
                    "Which hand aims the ping button. Pointing: a pointing hand, else the button's own. Right or Left: that one.",
                    new AcceptableValueList<string>(Hands)
                )
            ),
            aimPreview = file.Bind(
                Section,
                "AimPreview",
                true,
                "While your thumb rests on the ping button, a dotted line shows where the ping would land."
            ),
            pingButton = file.Bind(
                Section,
                "PingButton",
                "None",
                new ConfigDescription(
                    "An extra button that pings; pick one no other setting uses.",
                    new AcceptableValueList<string>(Buttons)
                )
            ),
            markerAngle = file.Bind(
                Section,
                "MarkerAngle",
                8f,
                new ConfigDescription(
                    "How big the ping marker looks near you.",
                    new AcceptableValueRange<float>(2f, 15f)
                )
            ),
        };
    }
}
