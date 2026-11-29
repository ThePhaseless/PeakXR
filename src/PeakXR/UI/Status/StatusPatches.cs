using System.Reflection;
using HarmonyLib;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.UI.World;
using PeakXR.VR;

namespace PeakXR.UI.Status;

/// <summary>Status cues (stamina gains, the wrist status alert) on the wrist that carries the bar in wrist mode, else on
/// the off hand, the body channel. Played at Cue straight through <see cref="Interact.Haptics.Play"/>: the hidden
/// <c>UI.Status.Haptics</c> at 0 turns them off, <c>UI.TickHaptics</c> does not, since they are news, not menu
/// ticks.</summary>
internal static class StatusHaptics
{
    public static void Play(HapticPulse pulse)
    {
        if (!VRSession.Active || (UIStatusFeature.Haptics?.Value ?? 1f) <= 0f)
            return;
        var cfg = UIWorldFeature.Settings;
        bool left =
            cfg != null && cfg.Hud.Value == HudMode.Wrist ? cfg.WristLeft : VRInput.OffHandLeft;
        Interact.Haptics.Play(left, pulse);
    }
}

/// <summary>Campfire morale boost (IN-28, ST-04): the bar animates MORALEBOOST, the hands feel it.
/// A/Character.cs:1635 <c>public void MoraleBoost(float staminaAdd, int scoutCount)</c> [PunRPC].</summary>
[HarmonyPatch]
internal static class MoraleBoostPatch
{
    private static MethodBase TargetMethod() =>
        GameMember.Method(typeof(Character), nameof(Character.MoraleBoost));

    private static void Postfix(Character __instance)
    {
        if (__instance.IsLocal)
            StatusHaptics.Play(HapticVocabulary.Thunk());
    }
}

/// <summary>Bonus stamina from energy items and mushrooms (IC-48, ST-04): a short tick as the extra bar grows.
/// A/Character.cs:1670 <c>public void AddExtraStamina(float add)</c>.</summary>
[HarmonyPatch]
internal static class ExtraStaminaPatch
{
    private static MethodBase TargetMethod() =>
        GameMember.Method(typeof(Character), nameof(Character.AddExtraStamina));

    private static void Postfix(Character __instance, float add)
    {
        if (add > 0.001f && __instance.IsLocal)
            StatusHaptics.Play(HapticVocabulary.Tick);
    }
}
