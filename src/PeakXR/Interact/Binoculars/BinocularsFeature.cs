using BepInEx.Configuration;
using PeakXR.Framework;
using PeakXR.VR;

namespace PeakXR.Interact.Binoculars;

/// <summary>
/// <c>interact.binoculars</c>: in VR the binoculars never take over the headset view (vanilla moves the main
/// camera to an override pose and narrows its FOV, which is forced camera motion). The zoomed view renders from
/// the holding hand into a render texture shown on a small lens at the eyepiece, a near-eye lens when the
/// binoculars are raised to the face, or a world panel. Vanilla scroll zoom keeps working; a wrist twist of
/// the holding hand zooms too. Flat play is untouched.
/// </summary>
public sealed class BinocularsFeature : Feature
{
    public override string Id => "interact.binoculars";

    public override int Order => 30;

    protected internal override void Install()
    {
        BinocularsConfig.Bind(Plugin.Settings);
        BinocularLens.ItemOf = GameMember.Field<ItemActionBase, Item>("item");
        BinocularLens.CamOverride = GameMember.Field<MainCamera, CameraOverride>("camOverride");
        Patch(typeof(BinocularsPatches.Toggle));
        Patch(typeof(BinocularsPatches.SunLook));
        VRSession.Started -= BinocularLens.OnVRStarted;
        VRSession.Started += BinocularLens.OnVRStarted;
        VRSession.Stopped -= BinocularLens.OnVRStopped;
        VRSession.Stopped += BinocularLens.OnVRStopped;
    }
}

/// <summary>Binocular settings (section <c>Interaction.Binoculars</c>), bound by <see cref="BinocularsFeature"/>.</summary>
internal static class BinocularsConfig
{
    public const string Lens = "Lens";
    public const string Panel = "Panel";
    public const string Toggle = "Toggle";
    public const string Hold = "Hold";

    private static ConfigEntry<string> mode;
    private static ConfigEntry<int> lensResolution;
    private static ConfigEntry<float> eyeDistance;
    private static ConfigEntry<bool> twistZoom;
    private static ConfigEntry<string> activation;

    /// <summary>True for the world panel fallback, false for the eyepiece lens.</summary>
    public static bool PanelMode =>
        mode != null && string.Equals(mode.Value, Panel, System.StringComparison.Ordinal);

    public static int LensResolution => lensResolution != null ? lensResolution.Value : 512;
    public static float EyeDistance => eyeDistance != null ? eyeDistance.Value : 0.12f;
    public static bool TwistZoom => twistZoom == null || twistZoom.Value;

    /// <summary>True when the binoculars stay raised only while the use button is held.</summary>
    public static bool HoldMode =>
        ForceHold
        || activation != null
            && string.Equals(activation.Value, Hold, System.StringComparison.Ordinal);

    /// <summary>Self-test override of <see cref="HoldMode"/> that never touches the saved setting.</summary>
    internal static bool ForceHold;

    public static void Bind(ConfigFile file)
    {
        const string s = "Interaction.Binoculars";
        mode = file.Bind(
            s,
            "Mode",
            Lens,
            new ConfigDescription(
                "Where the zoomed view shows. Lens: in the eyepiece, and before your eyes at your face. Panel: on a panel.",
                new AcceptableValueList<string>(Lens, Panel)
            )
        );
        lensResolution = file.Bind(
            s,
            "LensResolution",
            512,
            new ConfigDescription(
                "How sharp the zoomed image is; sharper costs GPU time.",
                new AcceptableValueRange<int>(256, 1024)
            )
        );
        eyeDistance = file.Bind(
            s,
            "EyeDistance",
            0.12f,
            new ConfigDescription(
                "How close the eyepiece must come to your headset to show the zoomed view before your eyes.",
                new AcceptableValueRange<float>(0.05f, 0.3f)
            )
        );
        twistZoom = file.Bind(
            s,
            "TwistZoom",
            true,
            new ConfigDescription(
                "Twist the wrist that holds the binoculars to zoom; clockwise zooms in."
            )
        );
        activation = file.Bind(
            s,
            "Activation",
            Toggle,
            new ConfigDescription(
                "How the binoculars stay up. Toggle: press use to raise and again to lower. Hold: only while held.",
                new AcceptableValueList<string>(Toggle, Hold)
            )
        );
    }
}
