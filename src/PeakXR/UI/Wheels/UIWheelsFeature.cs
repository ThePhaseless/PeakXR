using BepInEx.Configuration;
using HarmonyLib;
using PeakXR.Framework;
using PeakXR.UI.World;
using UnityEngine;

namespace PeakXR.UI.Wheels;

/// <summary>
/// ui.wheels: the emote wheel as a small 3D radial menu at the hand that opened it, the backpack wheel in view
/// toward that hand's lower corner (<see cref="RadialWheels"/>).
/// The game still opens, closes and resolves the wheels (emote held, interact held on a backpack); only the
/// slice under the selection comes from VR: the hand moved away from the emote wheel's centre or the laser, and the
/// backpack wheel's hand's stick. The emote wheel shows all its pages at once, as rings (#439).
/// The game freezes camera look while a wheel is open, which in a headset would be a world that turns with
/// your head, so head look keeps running.
/// </summary>
public sealed class UIWheelsFeature : Feature
{
    public override string Id => "ui.wheels";

    public override int Order => 58;

    internal static ConfigEntry<float> Size;
    internal static ConfigEntry<float> PickDepth;
    internal static ConfigEntry<float> Haptics;

    internal static AccessTools.FieldRef<CharacterMovement, Character> MovementCharacter;

    /// <summary>The page the emote wheel shows, from 0 (EmoteWheel.cs:20, private).</summary>
    internal static AccessTools.FieldRef<EmoteWheel, int> WheelPage;

    /// <summary>The emote that letting go would play (EmoteWheel.cs:14, private).</summary>
    internal static AccessTools.FieldRef<EmoteWheel, EmoteWheelData> Chosen;

    /// <summary>The emote a slice shows, null on a blank one (EmoteWheelSlice.cs:8, private).</summary>
    internal static AccessTools.FieldRef<EmoteWheelSlice, EmoteWheelData> SliceEmote;

    protected internal override void Install()
    {
        const string section = "UI.Wheels";
        Size = Plugin.Settings.Bind(
            section,
            "WheelSize",
            0.3f,
            new ConfigDescription(
                "Diameter of the emote wheel's inner ring at your hand, in metres; the second ring reaches about 1.6 times as far. The backpack wheel looks as big as the inner ring.",
                new AcceptableValueRange<float>(0.15f, 0.6f)
            )
        );
        PickDepth = Plugin.Settings.Bind(
            section,
            "PickDepth",
            0.1f,
            new ConfigDescription(
                "How far onto the emote wheel's ring your hand moves before it picks a slice; the laser also works.",
                new AcceptableValueRange<float>(0f, 0.5f)
            )
        );
        Haptics = Plugin.Settings.Bind(
            section,
            "Haptics",
            0.3f,
            new ConfigDescription(
                "Hidden: 0 turns off the tick when the selection moves to another slice; any other value plays it.",
                new AcceptableValueRange<float>(0f, 1f),
                UI.Settings.VRTab.HiddenTag
            )
        );

        MovementCharacter = GameMember.Field<CharacterMovement, Character>("character");
        WheelPage = GameMember.Field<EmoteWheel, int>("page");
        Chosen = GameMember.Field<EmoteWheel, EmoteWheelData>("chosenEmoteData");
        SliceEmote = GameMember.Field<EmoteWheelSlice, EmoteWheelData>("emoteData");
        HeadLookWhileWheelOpenPatch.CameraLook =
            GameMember.Delegate<System.Action<CharacterMovement>>(
                typeof(CharacterMovement),
                "CameraLook"
            );
        Patch(typeof(HeadLookWhileWheelOpenPatch));
        Patch(typeof(EmoteWheelGamepadPatch));
        Patch(typeof(BackpackWheelGamepadPatch));
        Patch(typeof(PauseRefusedPatch));

        // If a wheel ever sits on a canvas of its own, that canvas must not bring up the menu laser.
        CanvasRules.AddCustom(nameof(EmoteWheel), WheelCanvasPlacement.Instance);
        CanvasRules.AddCustom(nameof(BackpackWheel), WheelCanvasPlacement.Instance);

        RadialWheels.Create();
    }
}

/// <summary>Default placement without the laser; <see cref="RadialWheels"/> moves the wheel itself to the hand.</summary>
internal sealed class WheelCanvasPlacement : ICanvasPlacement
{
    public static readonly WheelCanvasPlacement Instance = new();

    public bool Interactive => false;

    public PlacementResult Place(
        Canvas canvas,
        out Vector3 position,
        out Quaternion rotation,
        out float widthMeters
    )
    {
        position = default;
        rotation = Quaternion.identity;
        widthMeters = 0f;
        return PlacementResult.Default;
    }
}
