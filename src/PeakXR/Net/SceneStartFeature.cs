using System;
using System.Reflection;
using ExitGames.Client.Photon;
using HarmonyLib;
using PeakXR.Core;
using PeakXR.Framework;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace PeakXR.Net;

/// <summary>
/// The host's island start, so no friend bounces back to the airport when another mod writes room properties (#345).
/// <c>AirportCheckInKiosk.BeginIslandLoadRPC</c> runs on every client, and each turns its Photon queue off for the load
/// (LoadingScreenHandler.cs:87, :113-118). The host writes the room's scene, <c>curScn</c>, only once its loading
/// screen has faded in (LoadSceneProcessNetworked, :144-150). The friend's queue runs again as the island wakes up
/// (GameUtils.Awake, GameUtils.cs:57), in order: on any other room property written in between, PUN still reads the
/// airport in <c>curScn</c> and loads it (PhotonHandler.cs:187-190, PhotonNetwork.cs:3303-3321, ilspycmd), and a
/// second island load then destroys the host's scout there for good.
/// The host therefore writes <c>curScn</c> right behind the RPC, on the same reliable channel, so it is the first
/// thing the friend reads. It is PUN's own property and the value the game writes again moments later: nothing a
/// vanilla friend could not get from a vanilla host. Writes between the two are logged.
/// </summary>
public sealed class SceneStartFeature : Feature
{
    public override string Id => "net.scene";

    protected internal override void Install()
    {
        Patch(typeof(IslandLoad));
        // Only the log needs it: without it the early write still goes out.
        try
        {
            Patch(typeof(RoomWrite));
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning(
                "[net.scene] room writes are not logged: " + e.GetBaseException().Message
            );
        }
    }

    private static readonly RoomSceneStart Start = new();

    /// <summary>Our own write is on its way out: <see cref="RoomWrite"/> must not take it for the game's.</summary>
    private static bool writing;

    /// <summary>Assembly-CSharp/AirportCheckInKiosk.cs:152 <c>BeginIslandLoadRPC(string, int, byte[])</c>. On the
    /// host it runs inside <c>photonView.RPC(..., RpcTarget.All, ...)</c> (:147), after PUN has queued the event for the
    /// others (PhotonNetwork.cs:2786-2790, ilspycmd), so what the postfix writes goes out behind it.</summary>
    [HarmonyPatch]
    internal static class IslandLoad
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(AirportCheckInKiosk), "BeginIslandLoadRPC");

        /// <summary>The game refuses a load while one runs (LoadingScreenHandler.cs:90).</summary>
        private static void Prefix(out bool __state) => __state = !LoadingScreenHandler.loading;

        private static void Postfix(string sceneName, bool __state)
        {
            try
            {
                var room = PhotonNetwork.CurrentRoom;
                if (
                    !Start.Begin(
                        PhotonNetwork.IsMasterClient,
                        room != null && !PhotonNetwork.OfflineMode,
                        PhotonNetwork.AutomaticallySyncScene,
                        __state && LoadingScreenHandler.loading,
                        Time.realtimeSinceStartupAsDouble
                    )
                )
                    return;
                writing = true;
                bool sent = room.SetCustomProperties(
                    new Hashtable { [RoomSceneStart.SceneKey] = sceneName }
                );
                Plugin.Log.LogInfo(
                    $"[net.scene] island start: the room's scene {sceneName} {(sent ? "written" : "NOT written")} behind the load RPC, frame {Time.frameCount}"
                );
            }
            catch (Exception e)
            {
                PatchGuard.Fail<SceneStartFeature>(e);
            }
            finally
            {
                writing = false;
            }
        }
    }

    /// <summary>PhotonRealtime <c>LoadBalancingClient.OpSetPropertiesOfRoom(Hashtable, Hashtable, WebFlags)</c>
    /// (LoadBalancingClient.cs:1076, ilspycmd): every room property write of this client, the game's, PUN's and other
    /// mods'. Read-only.</summary>
    [HarmonyPatch]
    internal static class RoomWrite
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(LoadBalancingClient),
                "OpSetPropertiesOfRoom",
                new[] { typeof(Hashtable), typeof(Hashtable), typeof(WebFlags) }
            );

        private static void Prefix(Hashtable gameProperties)
        {
            try
            {
                if (writing || !Start.Open || gameProperties == null)
                    return;
                var line = Start.Written(
                    string.Join(", ", gameProperties.Keys),
                    gameProperties.ContainsKey(RoomSceneStart.SceneKey),
                    Time.realtimeSinceStartupAsDouble
                );
                if (line != null)
                    Plugin.Log.LogInfo($"[net.scene] {line}, frame {Time.frameCount}");
            }
            catch (Exception e)
            {
                PatchGuard.Fail<SceneStartFeature>(e);
            }
        }
    }
}
