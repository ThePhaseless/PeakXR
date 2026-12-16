using System.Reflection;
using HarmonyLib;
using Peak.Network;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.UI.Affordances;
using PeakXR.UI.World;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.UI.Menu;

/// <summary>
/// Menu presses the game ignores while it connects or loads get the wait cue at the pressing hand instead of nothing:
/// a buzz only (NotNow is haptic only, cue audit R37b: the game shows its own loading state). A fingertip poke this
/// frame wins over the laser's last press.
/// </summary>
internal static class MenuWait
{
    public static void Refuse()
    {
        if (!VRSession.Active)
            return;
        bool poked = MenuPoke.ClickFrame == Time.frameCount;
        bool left = poked ? MenuPoke.LastLeft : LaserPointer.PressLeft;
        var control = poked ? MenuPoke.ClickedControl : LaserPointer.PressedControl;
        var rig = VRRig.Instance;
        var hand = rig != null ? rig.Hand(left) : null;
        var at =
            control != null ? control.transform.position
            : hand != null ? hand.position
            : Vector3.zero;
        Affordance.Deny(
            left,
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
