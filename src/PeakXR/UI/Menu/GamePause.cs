namespace PeakXR.UI.Menu;

/// <summary>Closes the offline pause menu the way the game does, for the item room, the training island and the
/// self-test, which each open it and must leave it shut.</summary>
internal static class GamePause
{
    internal static void ClosePause()
    {
        if (!GUIManager.InPauseMenu)
            return;
        // The game's own close (PauseMenuHandler.cs:59).
        var handler = UnityEngine.Object.FindAnyObjectByType<PauseMenuHandler>();
        if (handler != null)
            handler.gameObject.SetActive(false);
    }
}
