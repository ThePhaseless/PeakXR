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
/// slice under the selection comes from VR: the hand flicked away from the wheel centre, or that hand's stick.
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

    protected internal override void Install()
    {
        const string section = "UI.Wheels";
        Size = Plugin.Settings.Bind(
            section,
            "WheelSize",
            0.3f,
            new ConfigDescription(
                "Diameter of the emote wheel at your hand, in metres. The backpack wheel, further out in view, looks as big.",
                new AcceptableValueRange<float>(0.15f, 0.6f)
            )
        );
        PickDepth = Plugin.Settings.Bind(
            section,
            "PickDepth",
            0.1f,
            new ConfigDescription(
                "How far onto the emote wheel's ring you move the hand before it picks a slice: 0 at the ring's inner edge, 0.5 halfway across. The empty middle never picks, and past the outer edge nothing is picked. The stick of the same hand and the laser also work.",
                new AcceptableValueRange<float>(0f, 0.5f)
            )
        );
        Haptics = Plugin.Settings.Bind(
            section,
            "Haptics",
            0.3f,
            new ConfigDescription(
                "Hidden: 0 turns off the tick when the selection moves to another slice. Any other value plays "
                    + "it at the fixed haptic vocabulary strength.",
                new AcceptableValueRange<float>(0f, 1f),
                UI.Settings.VRTab.HiddenTag
            )
        );

        MovementCharacter = GameMember.Field<CharacterMovement, Character>("character");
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
