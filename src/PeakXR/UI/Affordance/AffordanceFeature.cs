using BepInEx.Configuration;
using PeakXR.Framework;

namespace PeakXR.UI.Affordances;

/// <summary>
/// ui.affordance: in VR the hands make actions look possible that the game refuses or ignores (reach measured from
/// the head, a wall too steep, no stamina, a two-handed item in one hand). On a flat screen the crosshair and prompt
/// teach those rules; in VR the action would just fail silently. Features report each refusal through
/// <see cref="Affordance"/>, which answers with a soft "denied" buzz, a quiet spatial sound, a plate at the spot that
/// says why and what to do and, where it knows, a marked spot that would work. No patches: callers
/// detect the refusal where they already make the attempt.
/// </summary>
public sealed class AffordanceFeature : Feature
{
    public override string Id => "ui.affordance";

    // After ui.spatial, whose label sizing it shares.
    public override int Order => 58;

    internal static ConfigEntry<bool> ActionHints { get; private set; }

    internal static ConfigEntry<bool> ReachRay { get; private set; }

    internal static ConfigEntry<bool> ActionHintText { get; private set; }

    /// <summary>Loudness of every affordance cue sound, on the game's SFX path and the fallback.</summary>
    internal static ConfigEntry<float> CueVolume { get; private set; }

    protected internal override void Install()
    {
        ActionHints = Plugin.Settings.Bind(
            "UI",
            "ActionHints",
            true,
            // Before WP1 this setting switched off every refusal cue; now refusals always cue and it covers only the
            // hints that teach. The key and the player's saved value are kept as they are (no flip): someone who
            // turned it off still gets fewer marks, and never a silent failure.
            "Hints where a hand should go and what to do there; refusals always say why, whatever this says."
        );
        ReachRay = Plugin.Settings.Bind(
            "UI",
            "ReachRay",
            true,
            "While a hand points to interact, a faint ray shows how far it reaches, with action hints on."
        );
        ActionHintText = Plugin.Settings.Bind(
            "UI",
            "ActionHintText",
            false,
            "Show guide and practice captions and the invite kiosk note as text."
        );
        // A refusal always says why now, so there is no first time to remember.
        ConfigMigration.Removed(Plugin.Settings, "UI", "FirstTimeRefusalLabels");
        ConfigMigration.Removed(Plugin.Settings, "UI", "SeenRefusals");
        CueVolume = Plugin.Settings.Bind(
            "UI",
            "CueVolume",
            1f,
            new ConfigDescription(
                "Loudness of the refusal, hint and notice sounds; the plates and vibration come even when silent.",
                new AcceptableValueRange<float>(0f, 2f)
            )
        );
        DenyTint.ItemBlock = GameMember.Field<Item, UnityEngine.MaterialPropertyBlock>("mpb");
        AffordanceRuntime.Create();
    }
}
