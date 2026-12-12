using System;

namespace PeakXR.Core;

/// <summary>
/// The host's side of an island start (#345). Every client gets the load RPC and stops its Photon queue, and the host
/// writes the room's scene (<see cref="SceneKey"/>) seconds later. A room property written in between, by any mod,
/// waits ahead of the scene in a friend's queue; once the friend stands on the island, that update makes PUN compare
/// its scene with the old one, and it reloads the airport (PhotonHandler.OnRoomPropertiesUpdate,
/// PhotonNetwork.LoadLevelIfSynced). So the scene goes out with the RPC, and this names what was written before the
/// game's own write.
/// </summary>
public sealed class RoomSceneStart
{
    /// <summary>The room property PUN keeps the host's scene in (PhotonNetwork.CurrentSceneProperty, internal).</summary>
    public const string SceneKey = "curScn";

    /// <summary>A start whose scene write never came (a load killed by a kick) stops being reported after this.</summary>
    const double GiveUpSeconds = 60.0;

    bool open;

    /// <summary>A start waits for the game's scene write: only then is a write worth naming.</summary>
    public bool Open => open;
    double startedAt;
    int others;

    /// <summary>True when the scene goes out now: we are the master of an online room, PUN syncs scenes, and the load
    /// really starts. A load the game refuses, because one runs, must not send friends to a scene we never enter.
    /// </summary>
    public bool Begin(bool master, bool online, bool synced, bool started, double now)
    {
        open = master && online && synced && started;
        startedAt = now;
        others = 0;
        return open;
    }

    /// <summary>A room property write of ours after <see cref="Begin"/>: what to log, or null. The game's own scene
    /// write ends the start.</summary>
    public string Written(string keys, bool hasScene, double now)
    {
        if (!open)
            return null;
        double after = now - startedAt;
        if (after > GiveUpSeconds)
        {
            open = false;
            return null;
        }
        if (!hasScene)
        {
            others++;
            return FormattableString.Invariant(
                $"room properties '{keys}' written {after:0.00} s into the island start, before the game's scene write"
            );
        }
        open = false;
        return FormattableString.Invariant(
            $"the game wrote the room's scene {after:0.00} s into the island start, after {others} other room write(s)"
        );
    }
}
