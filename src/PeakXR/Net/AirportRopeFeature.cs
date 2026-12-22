using System;
using HarmonyLib;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PeakXR.Net;

/// <summary>
/// The airport's climbing rope after a run (#453). The game spawns it only in <c>OnJoinedRoom</c>
/// (RopeAnchorWithRope.cs:20-48), but a run ends by loading the airport inside the same room
/// (GameOverHandler.cs:49, MapHandler.cs:664), where <c>NetworkConnector.Start</c> joins nothing
/// (NetworkConnector.cs:81-96), so the wall stays bare for everyone.
/// The anchor's owner calls the game's own <c>SpawnRope</c>, a networked spawn that flat friends see too.
/// Anchors outside the airport are left alone: the game spawns those ropes itself.
/// </summary>
public sealed class AirportRopeFeature : Feature
{
    /// <summary>Rope.cs:63, set on every client by the buffered <c>AttachToAnchor_Rpc</c> (Rope.cs:270).</summary>
    private static AccessTools.FieldRef<Rope, RopeAnchor> attachedToAnchor;

    public override string Id => "net.rope";

    protected internal override void Install()
    {
        attachedToAnchor = GameMember.Field<Rope, RopeAnchor>("attachedToAnchor");
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        try
        {
            // Outside a room the join is still to come, and the game's own spawn with it.
            if (
                !PhotonNetwork.InRoom
                || !(scene.name ?? "").Contains("Airport", StringComparison.Ordinal)
            )
                return;
            foreach (
                var anchor in UnityEngine.Object.FindObjectsByType<RopeAnchorWithRope>(
                    FindObjectsSortMode.None
                )
            )
                if (anchor.gameObject.scene == scene)
                    anchor.gameObject.AddComponent<AirportRopeWatch>();
        }
        catch (Exception e)
        {
            PatchGuard.Fail<AirportRopeFeature>(e);
        }
    }

    private static bool HasRope(RopeAnchorWithRope anchor)
    {
        if (anchor.rope != null)
            return true;
        foreach (var rope in UnityEngine.Object.FindObjectsByType<Rope>(FindObjectsSortMode.None))
            if (attachedToAnchor(rope) == anchor.anchor)
                return true;
        return false;
    }

    /// <summary>Decides once, when the load is over and the local scout is there, then removes itself: a rope that
    /// leaves later with its host stays gone, as in the game. Added only where the airport loaded inside a room.</summary>
    private sealed class AirportRopeWatch : MonoBehaviour
    {
        private void Update()
        {
            if (
                !VRSession.Active
                || LoadingScreenHandler.loading
                || Character.localCharacter == null
            )
                return;
            // First, so that neither a second rope nor a repeated error can follow from here.
            enabled = false;
            Destroy(this);
            try
            {
                var anchor = GetComponent<RopeAnchorWithRope>();
                bool inRoom = PhotonNetwork.InRoom;
                bool owner = anchor.photonView.IsMine;
                bool hasRope = HasRope(anchor);
                bool due = AirportRope.Due(inRoomAtLoad: true, inRoom, owner, hasRope);
                bool spawned = due && anchor.SpawnRope() != null;
                Plugin.Log.LogInfo(
                    $"[net.rope] airport rope {(due ? spawned ? "spawned" : "NOT spawned" : "left alone")}: in room {inRoom}, owner {owner}, rope there {hasRope}"
                );
            }
            catch (Exception e)
            {
                PatchGuard.Fail<AirportRopeFeature>(e);
            }
        }
    }
}
