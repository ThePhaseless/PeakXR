using System.Globalization;
using BepInEx.Configuration;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.VR;

namespace PeakXR.Rig;

/// <summary>Which eye the desktop window mirrors.</summary>
public enum MirrorEye
{
    Left,
    Right,
    Off,
}

/// <summary>
/// Feature <c>rig.camera</c>: creates <see cref="VRRig"/> (its own DontDestroyOnLoad root) when VR starts and
/// turns the game's <c>MainCamera</c> into the head-tracked stereo camera. The game's camera code keeps running
/// for its side effects (spectate selection, ghost, transitions) but never moves the view; shake is zeroed.
/// When the game takes the camera (passed out, spectate, rocket, scripted shot, end cutscene) the view fades to
/// black and switches to a comfort view chosen by <see cref="TakeoverViewEntry"/>; a tumble awake stays in the own
/// eyes unless <see cref="DetachOnRagdoll"/> is on.
/// </summary>
public sealed class CameraFeature : Feature
{
    internal static ConfigEntry<TakeoverView> TakeoverViewEntry;
    internal static ConfigEntry<bool> DetachOnRagdoll;
    internal static ConfigEntry<float> ThirdPersonDistance;
    internal static ConfigEntry<float> ThirdPersonHeight;
    internal static ConfigEntry<float> ThirdPersonFollow;
    internal static ConfigEntry<float> FadeSeconds;
    internal static ConfigEntry<float> RecenterHoldSeconds;
    internal static ConfigEntry<MirrorEye> Mirror;
    internal static ConfigEntry<float> WorldScaleEntry;
    internal static ConfigEntry<WorldScaleMode> WorldScaleModeEntry;
    internal static ConfigEntry<bool> CalibrateHeightOnStart;

    /// <summary><c>Camera.CalibrateHeightOnStart</c>, or its default (on) before the feature binds it.</summary>
    internal static bool CalibrateHeightOnStartValue => CalibrateHeightOnStart?.Value ?? true;

    /// <summary><c>Camera.WorldScale</c>, or its default before the feature binds it.</summary>
    internal static float WorldScaleValue => WorldScaleEntry?.Value ?? WorldScale.Default;

    /// <summary><c>Camera.WorldScaleMode</c>, or its default (Auto) before the feature binds it.</summary>
    internal static WorldScaleMode WorldScaleModeValue =>
        WorldScaleModeEntry?.Value ?? WorldScaleMode.Auto;

    /// <summary>The menu hold that recenters. Also the pause tap limit (player.locomotion), so the two never
    /// overlap and no hold length is dead.</summary>
    internal static float RecenterSeconds => RecenterHoldSeconds?.Value ?? 1f;

    /// <summary>The VR tab's Recenter button, for anyone who prefers it to the stick chord. The recenter blink confirms it; with no rig the click
    /// is refused out loud.</summary>
    private static void RecenterNow(UnityEngine.Vector3 at, bool left)
    {
        var rig = VRRig.Instance;
        if (rig == null)
        {
            UI.Affordances.Affordance.DenyKept(
                left,
                at,
                DenyReason.CantUse,
                default,
                HintText.RecenterNoRig
            );
            return;
        }
        Plugin.Log.LogInfo("[rig.camera] recenter from the VR tab");
        rig.Recenter();
    }

    /// <summary>Whether a removed key's saved text holds <paramref name="value"/>.</summary>
    private static bool Holds(string text, float value) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float saved)
        && saved == value;

    public override string Id => "rig.camera";

    /// <summary>Right after xr.bootstrap, so the rig exists before features that read it subscribe.</summary>
    public override int Order => -900;

    protected internal override void Install()
    {
        const string section = "Camera";
        TakeoverViewEntry = Plugin.Settings.Bind(
            section,
            "TakeoverView",
            TakeoverView.ThirdPerson,
            new ConfigDescription(
                "Your view when passed out or spectating. ThirdPerson: behind the body, comfortable. FirstPerson: at the eyes."
            )
        );
        DetachOnRagdoll = Plugin.Settings.Bind(
            section,
            "DetachOnRagdoll",
            false,
            new ConfigDescription(
                "While you tumble awake, also leave your body for the third-person view. Off: you stay in your own eyes."
            )
        );
        ConfigMigration.FromOldDefault(DetachOnRagdoll, true);
        ThirdPersonDistance = Plugin.Settings.Bind(
            section,
            "ThirdPersonDistance",
            3f,
            new ConfigDescription(
                "How far behind the body the third-person view stands.",
                new AcceptableValueRange<float>(1f, 8f)
            )
        );
        ThirdPersonHeight = Plugin.Settings.Bind(
            section,
            "ThirdPersonHeight",
            1f,
            new ConfigDescription(
                "How high above the body the third-person view stands.",
                new AcceptableValueRange<float>(0f, 4f)
            )
        );
        ThirdPersonFollow = Plugin.Settings.Bind(
            section,
            "ThirdPersonFollow",
            0.8f,
            new ConfigDescription(
                "How quickly the third-person view follows the body; at zero it holds still and moves behind a fade.",
                new AcceptableValueRange<float>(0f, 5f)
            )
        );
        // Two tuning keys became fixed values (#455): the saved text leaves the file, and a changed one is logged once.
        string smoothing = ConfigMigration.Removed(Plugin.Settings, section, "BodySmoothing");
        if (smoothing != null && !Holds(smoothing, RigDriver.BodySmoothing))
            Plugin.Log.LogInfo(
                $"[config] Camera.BodySmoothing is removed: PeakXR uses {RigDriver.BodySmoothing.ToString(CultureInfo.InvariantCulture)}"
            );
        FadeSeconds = Plugin.Settings.Bind(
            section,
            "FadeSeconds",
            0.25f,
            new ConfigDescription(
                "How long the fade lasts when your view switches.",
                new AcceptableValueRange<float>(0.05f, 1f)
            )
        );
        RecenterHoldSeconds = Plugin.Settings.Bind(
            section,
            "RecenterHoldSeconds",
            1f,
            new ConfigDescription(
                "Hold the menu button this long to recenter your view; shorter presses pause.",
                new AcceptableValueRange<float>(0.5f, 3f)
            )
        );
        UI.Settings.VRTab.AddButtonAfter(
            RecenterHoldSeconds,
            "PEAKXR_RECENTER_NOW",
            "Recenter",
            "Recenter now",
            RecenterNow
        );
        CalibrateHeightOnStart = Plugin.Settings.Bind(
            section,
            "CalibrateHeightOnStart",
            true,
            new ConfigDescription(
                "Each time VR starts, stand straight and pull the trigger to measure your height; the other "
                    + "trigger skips it."
            )
        );
        string near = ConfigMigration.Removed(Plugin.Settings, section, "NearClip");
        if (near != null && !Holds(near, RigDriver.NearClip))
            Plugin.Log.LogInfo(
                $"[config] Camera.NearClip is removed: PeakXR uses {RigDriver.NearClip.ToString(CultureInfo.InvariantCulture)}"
            );
        WorldScaleEntry = Plugin.Settings.Bind(
            section,
            "WorldScale",
            WorldScale.Default,
            new ConfigDescription(
                "How big the world looks when the world size is manual; only you see it.",
                new AcceptableValueRange<float>(WorldScale.Min, WorldScale.Max)
            )
        );
        WorldScaleModeEntry = Plugin.Settings.Bind(
            section,
            "WorldScaleMode",
            WorldScaleMode.Auto,
            new ConfigDescription(
                "How big the world looks. Auto: sized to your height at each recenter. Manual: the size you set."
            )
        );
        // The old fixed default (0.87) becomes Auto; a scale the player chose stays, as Manual.
        if (
            Framework.ConfigMigration.Once("Camera.WorldScaleMode.FromWorldScale")
            && !UnityEngine.Mathf.Approximately(WorldScaleEntry.Value, WorldScale.Default)
        )
        {
            WorldScaleModeEntry.Value = WorldScaleMode.Manual;
            Plugin.Log.LogInfo(
                $"[config] Camera.WorldScale {WorldScaleEntry.Value} was chosen by hand: WorldScaleMode Manual"
            );
        }
        Mirror = Plugin.Settings.Bind(
            section,
            "DesktopMirror",
            MirrorEye.Left,
            new ConfigDescription(
                "Which eye the desktop window shows; off saves a little GPU time."
            )
        );

        CameraPatches.Resolve();
        Patch(typeof(CameraPatches.MovementLateUpdate));
        // First of the trigger readers' hooks (this feature installs at -900): the start height prompt takes both.
        XRInput.XRInputSampler.HookAfterSample<CameraFeature>(RigDriver.TakeTriggers);

        VRSession.Started += RigDriver.OnVRStarted;
        VRSession.Stopped += RigDriver.OnVRStopped;
        if (VRSession.Active)
            RigDriver.OnVRStarted();
    }
}
