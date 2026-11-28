using System.Reflection;
using HarmonyLib;
using Peak.Network;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.UI.Affordances;
using PeakXR.UI.World;
using PeakXR.VR;
using UnityEngine;
using Zorro.UI.Modal;

namespace PeakXR.UI.Menu;

/// <summary>
/// Menu presses the game ignores while it connects or loads get the wait cue at the laser hand, with the pressed
/// control turned red, instead of nothing.
/// </summary>
internal static class MenuWait
{
    public static void Refuse()
    {
        if (!VRSession.Active)
            return;
        var control = LaserPointer.PressedControl;
        var rig = VRRig.Instance;
        var hand = rig != null ? rig.Hand(LaserPointer.PressLeft) : null;
        var at =
            control != null ? control.transform.position
            : hand != null ? hand.position
            : Vector3.zero;
        Affordance.Deny(
            LaserPointer.PressLeft,
            at,
            DenyReason.NotNow,
            default,
            control != null ? control.targetGraphic : null
        );
    }
}

/// <summary>
/// Title buttons that do nothing while a room is being entered (<c>NetworkingUtilities.EnteringRoom</c>):
/// A/MainMenuMainPage.cs:218-221 SettingsClicked, :237-239 ContinueFromQuicksaveClicked, :253-258
/// StartMultiplayerLobby (Play), :344-349 JoinClicked; A/MainMenuJoinRoomPage.cs:104-114 OnJoinButtonClicked,
/// :116-126 OnBackButtonClicked. Read-only: the vanilla early return still runs.
/// </summary>
[HarmonyPatch]
internal static class EnteringRoomWaitPatch
{
    private static MethodBase[] TargetMethods() =>
        new[]
        {
            GameMember.Method(typeof(MainMenuMainPage), "SettingsClicked"),
            GameMember.Method(typeof(MainMenuMainPage), "ContinueFromQuicksaveClicked"),
            GameMember.Method(typeof(MainMenuMainPage), "StartMultiplayerLobby"),
            GameMember.Method(typeof(MainMenuMainPage), "JoinClicked"),
            GameMember.Method(typeof(MainMenuJoinRoomPage), "OnJoinButtonClicked"),
            GameMember.Method(typeof(MainMenuJoinRoomPage), "OnBackButtonClicked"),
        };

    private static void Prefix()
    {
        if (NetworkingUtilities.EnteringRoom)
            MenuWait.Refuse();
    }
}

/// <summary>
/// The boarding pass's Start while a load already runs: A/AirportCheckInKiosk.cs:117-123 <c>StartGame(int)</c> does
/// nothing when <c>LoadingScreenHandler.loading</c>. Read-only.
/// </summary>
[HarmonyPatch]
internal static class LoadingWaitPatch
{
    private static MethodBase TargetMethod() =>
        GameMember.Method(typeof(AirportCheckInKiosk), "StartGame", new[] { typeof(int) });

    private static void Prefix()
    {
        if (LoadingScreenHandler.loading)
            MenuWait.Refuse();
    }
}

/// <summary>
/// Retired (cue audit 2026-11-28): a game modal opening (A/Zorro.UI.Modal/Modal.cs:64-75 <c>Open</c>) used to ring
/// the notice bell at its first button; the game's own modal is enough. Empty until ui.menu drops the patch and its
/// <see cref="Tick"/> call.
/// </summary>
[HarmonyPatch]
internal static class ModalBellPatch
{
    private static MethodBase TargetMethod() => GameMember.Method(typeof(Modal), "Open");

    private static void Postfix()
    {
        // Nothing to do: the bell is gone.
    }

    /// <summary>Called every frame by ui.menu's runtime; does nothing.</summary>
    public static void Tick()
    {
        // Nothing to do: the bell is gone.
    }
}
