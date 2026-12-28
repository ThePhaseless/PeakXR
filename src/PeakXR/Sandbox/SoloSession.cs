using Peak.Network;
using PeakXR.UI.Menu;
using Photon.Pun;
using UnityEngine.SceneManagement;

namespace PeakXR.Sandbox;

/// <summary>Into the offline solo airport and back to the title, both by the game's own ways, for the item room and the
/// training island.</summary>
internal static class SoloSession
{
    /// <summary>The title's Play Solo button (MainMenu.cs:45 -> StartSoloSession, :133): offline mode, then the
    /// airport. It sets EnteringRoom and starts the load at once; without that, nothing is coming.</summary>
    internal static bool PlaySolo()
    {
        var menu = UnityEngine.Object.FindAnyObjectByType<MainMenu>();
        if (menu == null || menu.playSoloButton == null)
            return false;
        menu.playSoloButton.onClick.Invoke();
        return NetworkingUtilities.EnteringRoom || LoadingScreenHandler.loading;
    }

    /// <summary>The pause menu's own quit (PauseMenuMainPage.cs:206): disconnecting state, then leave the room, which
    /// loads the title (NetworkConnector.cs:219). Outside a room the title loads directly.</summary>
    internal static void QuitToTitle()
    {
        GamePause.ClosePause();
        if (PhotonNetwork.InRoom)
        {
            GameHandler
                .GetService<ConnectionService>()
                .StateMachine.SwitchState<DisconnectingState>();
            NetworkConnector.LeaveRoom();
        }
        else
        {
            NetworkingUtilities.EnteringRoom = false;
            SceneManager.LoadScene(MainMenu.SceneName);
        }
    }
}
