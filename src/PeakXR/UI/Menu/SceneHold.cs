using PeakXR.Core;
using Photon.Pun;
using UnityEngine;

namespace PeakXR.UI.Menu;

/// <summary>
/// Keeps a loaded level from waking while the plane still flies (<see cref="FlightClip.HoldsScene"/>): its first frame
/// stands still for 4 to 5 s, and it fell in the middle of the flight. Both ways the game loads the island come through
/// here, the host's <c>PhotonNetwork.LoadLevel</c> (LoadingScreenHandler.cs:150) and a friend's
/// <c>SceneManager.LoadSceneAsync</c> (:218). Both only wait for the load to finish, and the host's 5 s timeout (:152)
/// covers its start alone.
/// A friend can wait: nobody waits for one. The host cannot: the others get their scouts from its island
/// (CharacterSpawner.cs:117-166), so with friends in the room the host's scene wakes as it is loaded.
/// Whatever ends the flight also lets the scene go: only a load Photon itself gave up stays as Photon left it.
/// </summary>
internal sealed class SceneHold
{
    private AsyncOperation load;
    private bool held;
    private bool photons;
    private bool fresh;
    private float since;

    /// <summary>A scene waits right now (self-test).</summary>
    internal static bool Holding { get; private set; }

    /// <summary>Scenes made to wait since the start (self-test).</summary>
    internal static int Count { get; private set; }

    /// <summary>A scene load began. One before it must not wait any longer: Unity runs them in order.</summary>
    public void Take(AsyncOperation next)
    {
        Release("another load began");
        load = next;
        fresh = true;
        since = Time.realtimeSinceStartup;
    }

    /// <summary>Each frame: hold on or let go, by where the flight stands.</summary>
    public void Tick(bool roomUp, FlightPart part, float clip)
    {
        if (load == null)
            return;
        // Read on the first frame, when Photon has stored the load it started.
        if (fresh)
            photons = PhotonNetwork.LevelLoadingProgress < 1f;
        fresh = false;
        var othersWait =
            PhotonNetwork.IsMasterClient
            && !PhotonNetwork.OfflineMode
            && PhotonNetwork.CurrentRoom is { PlayerCount: > 1 };
        var heldFor = Time.realtimeSinceStartup - since;
        if (!FlightClip.HoldsScene(roomUp, othersWait, part, clip, heldFor))
        {
            Release($"clip {part} {clip:0.00} s");
            return;
        }
        if (held)
            return;
        held = Holding = true;
        Count++;
        load.allowSceneActivation = false;
        Plugin.Log.LogInfo($"[ui.menu] the level waits for the flight, clip {part} {clip:0.00} s");
    }

    /// <summary>Lets the scene wake as soon as it is loaded.</summary>
    public void Release(string why)
    {
        // Photon has none left of a load that is not done: it gave it up, by the same switch, and it must not wake any
        // more (PhotonNetwork.cs:845-859 LevelLoadingProgress, :2097 LeftRoomCleanup, :3348 SetLevelInPropsIfSynced;
        // ilspycmd).
        var givenUp = photons && PhotonNetwork.LevelLoadingProgress >= 1f;
        if (held && !load.isDone && !givenUp)
        {
            Plugin.Log.LogInfo(
                $"[ui.menu] the level may wake: {why}, loaded {load.progress:0.00}, waited since {Time.realtimeSinceStartup - since:0.0} s"
            );
            load.allowSceneActivation = true;
        }
        load = null;
        held = Holding = false;
    }
}
