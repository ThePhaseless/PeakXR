using System;
using System.Collections;
using System.IO;
using System.Reflection;
using HarmonyLib;
using PeakXR.Core;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;
using UnityEngine.SceneManagement;
using Hashtable = ExitGames.Client.Photon.Hashtable;

namespace MpObserver;

/// <summary>
/// The island start as this client sees it (#345), as <c>island</c> lines in the observer's log: the load RPC, each
/// room property update PUN compares its scene on, each level PUN loads, each scene that arrived and, when this client
/// hosts, each room property it writes. Every line has the frame, the room's <c>curScn</c> as this client holds it,
/// the active scene and whether the message queue runs. <c>copies</c> lines say how many of the other players have a
/// character here. Read only. With <see cref="StartFlag"/> a hosting observer also starts the island itself, so a
/// vanilla host and a vanilla friend can run the start without a PeakXR client (docs/testing.md, "Island start").
/// </summary>
internal sealed partial class Observer
{
    /// <summary>B hosts and starts the island once the first player is in the airport; then it ends the run.</summary>
    public const string StartFlag = "-mpstart";

    const float StartDelay = 10f;
    const float IslandWatchSeconds = 90f;
    const float IslandLoadSeconds = 180f;

    int lastPlayers = -1;
    int lastCopies = -1;

    void WatchIsland()
    {
        IslandProbe.Seen = IslandLine;
        Harmony.CreateAndPatchAll(typeof(IslandProbe.Rpc), MyPluginInfo.PLUGIN_GUID);
        Harmony.CreateAndPatchAll(typeof(IslandProbe.Update), MyPluginInfo.PLUGIN_GUID);
        Harmony.CreateAndPatchAll(typeof(IslandProbe.Load), MyPluginInfo.PLUGIN_GUID);
        Harmony.CreateAndPatchAll(typeof(IslandProbe.Wrote), MyPluginInfo.PLUGIN_GUID);
        SceneManager.sceneLoaded += OnIslandScene;
    }

    void StopWatchingIsland()
    {
        IslandProbe.Seen = null;
        SceneManager.sceneLoaded -= OnIslandScene;
    }

    void OnIslandScene(Scene scene, LoadSceneMode mode) => IslandLine("loaded", scene.name);

    void IslandLine(string what, string name)
    {
        var room = PhotonNetwork.CurrentRoom;
        Write(
            new JsonLine()
                .Str("type", "island")
                .Num("t", Unix)
                .Str("what", what)
                .Str("name", name)
                .Num("frame", Time.frameCount)
                .Str("curScn", room?.CustomProperties?["curScn"]?.ToString())
                .Str("scene", SceneManager.GetActiveScene().name)
                .Bool("queue", PhotonNetwork.IsMessageQueueRunning)
                .Bool("master", PhotonNetwork.IsMasterClient)
        );
    }

    /// <summary>One <c>copies</c> line whenever the number of other players in the room, or of their characters here,
    /// changed since the last sample.</summary>
    void SampleCopies()
    {
        int players = PhotonNetwork.InRoom ? PhotonNetwork.PlayerListOthers.Length : 0;
        int copies = 0;
        foreach (var c in Character.AllCharacters)
        {
            if (c != null && !c.IsLocal && !c.isBot)
                copies++;
        }
        if (players == lastPlayers && copies == lastCopies)
            return;
        lastPlayers = players;
        lastCopies = copies;
        Write(
            new JsonLine()
                .Str("type", "copies")
                .Num("t", Unix)
                .Num("players", players)
                .Num("copies", copies)
                .Str("scene", SceneManager.GetActiveScene().name)
        );
    }

    /// <summary><see cref="StartFlag"/>: the game's own kiosk start (AirportCheckInKiosk.cs:117), as A's <c>board</c>
    /// step makes it, then <see cref="IslandWatchSeconds"/> on the island and an <c>a-done.json</c> that ends both
    /// observers, since no A writes one.</summary>
    IEnumerator StartIsland()
    {
        while (FirstRemote() == null)
            yield return null;
        yield return new WaitForSecondsRealtime(StartDelay);
        var kiosk = FindAnyObjectByType<AirportCheckInKiosk>();
        if (kiosk == null)
        {
            Finish("no check-in kiosk to start the island from");
            yield break;
        }
        Note("starting the island");
        kiosk.StartGame(0);
        float end = Now + IslandLoadSeconds;
        while (
            SceneManager.GetActiveScene().name.Contains("Airport", StringComparison.Ordinal)
            || LoadingScreenHandler.loading
        )
        {
            if (Now > end)
            {
                Finish($"the island not up in {IslandLoadSeconds:0} s");
                yield break;
            }
            yield return null;
        }
        yield return new WaitForSecondsRealtime(IslandWatchSeconds);
        File.WriteAllText(
            Path.Combine(Dir, "a-done.json"),
            new JsonLine().Str("reason", "island start only").Num("t", Unix) + "\n"
        );
    }
}

/// <summary>Prefixes on what decides a friend's scene; they only report and the call goes on unchanged. PUN lines are
/// ilspycmd's of PhotonUnityNetworking.dll and PhotonRealtime.dll.</summary>
static class IslandProbe
{
    internal static Action<string, string> Seen;

    static void Report(string what, string name)
    {
        try
        {
            Seen?.Invoke(what, name);
        }
        catch (Exception e)
        {
            ObserverPlugin.Log.LogWarning($"island probe {what}: {e.Message}");
        }
    }

    static string Keys(Hashtable properties) =>
        properties == null ? "" : string.Join(", ", properties.Keys);

    /// <summary>AirportCheckInKiosk.cs:152, before its load stops the message queue.</summary>
    [HarmonyPatch(typeof(AirportCheckInKiosk), "BeginIslandLoadRPC")]
    internal static class Rpc
    {
        static void Prefix(string sceneName) => Report("rpc", sceneName);
    }

    /// <summary>PhotonHandler.cs:187: every room property update ends in <c>LoadLevelIfSynced</c>, whatever changed.
    /// </summary>
    [HarmonyPatch(
        typeof(PhotonHandler),
        nameof(PhotonHandler.OnRoomPropertiesUpdate),
        typeof(Hashtable)
    )]
    internal static class Update
    {
        static void Prefix(Hashtable propertiesThatChanged) =>
            Report("update", Keys(propertiesThatChanged));
    }

    /// <summary>PhotonNetwork.cs:2003: on a friend only <c>LoadLevelIfSynced</c> calls it.</summary>
    [HarmonyPatch(typeof(PhotonNetwork), nameof(PhotonNetwork.LoadLevel), typeof(string))]
    internal static class Load
    {
        static void Prefix(string levelName) => Report("load", levelName);
    }

    /// <summary>LoadBalancingClient.cs:1076 (protected): this client's own room property writes, any mod's included.
    /// </summary>
    [HarmonyPatch]
    internal static class Wrote
    {
        static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(LoadBalancingClient), "OpSetPropertiesOfRoom");

        static void Prefix(Hashtable gameProperties) => Report("wrote", Keys(gameProperties));
    }
}
