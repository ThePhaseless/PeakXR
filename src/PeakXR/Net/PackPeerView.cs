using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using PeakXR.Avatar;
using PeakXR.Framework;
using PeakXR.Inventory;
using UnityEngine;

namespace PeakXR.Net;

/// <summary>
/// A modded peer's pack carried in a hand beside its held item (#257, decision A). The game keeps that pack worn, so
/// every client shows it on the back; on this client a fresh pose with <see cref="AvatarPose.PackHand"/> hides the
/// worn view and its pocket items and draws a <see cref="PackStandIn"/> at the hand instead. Vanilla peers never get
/// the pose and keep seeing it worn. Only renderers this view turned off are turned back on.
/// </summary>
internal static class PackPeerView
{
    private sealed class Peer
    {
        public readonly PackStandIn StandIn = new("PeakXR.PeerPack");

        /// <summary>Each pocket item this view hid, with its pocket and the renderers it turned off.</summary>
        public readonly Dictionary<Item, (byte slot, List<Renderer> off)> Hidden = new();
        public BackpackOnBackVisuals Visuals;
        public bool Active;
    }

    private static readonly Dictionary<CharacterBackpackHandler, Peer> Peers = new();
    private static readonly List<Item> ReleaseScratch = new();
    private static readonly List<CharacterBackpackHandler> DeadScratch = new();

    /// <summary>Worn views this view keeps hidden: <see cref="KeepHidden"/> skips vanilla's per-frame re-show.</summary>
    private static readonly HashSet<BackpackOnBackVisuals> HiddenViews = new();

    /// <summary>
    /// CharacterBackpackHandler.LateUpdate (CharacterBackpackHandler.cs:68-114, private): runs every frame and
    /// re-shows a remote character's worn view (:73-77), so the hide follows it in the same frame. Reads the private
    /// <c>character</c> (:9) and <c>characterItems</c> (:11) fields.
    /// </summary>
    [HarmonyPatch]
    internal static class Show
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterBackpackHandler), "LateUpdate");

        private static void Postfix(
            CharacterBackpackHandler __instance,
            Character ___character,
            CharacterItems ___characterItems
        )
        {
            try
            {
                var c = ___character;
                if (c == null || c.IsLocal)
                    return;
                Peers.TryGetValue(__instance, out var peer);
                if (!Wanted(c, ___characterItems, out var driver, out var left, out var prefab))
                {
                    if (peer != null)
                        Stop(peer);
                    return;
                }
                if (peer == null)
                {
                    peer = new Peer();
                    Peers[__instance] = peer;
                }
                // Draw first: an untracked hand or a pack with no mesh keeps the worn view instead of no pack at all.
                if (!driver.PackWorldPose(left, prefab, out var pos, out var rot))
                {
                    Stop(peer);
                    return;
                }
                peer.StandIn.Show(prefab, pos, rot);
                if (!peer.StandIn.Showing)
                {
                    Stop(peer);
                    return;
                }
                var visuals = __instance.activeBackpackVisuals;
                if (peer.Visuals != visuals)
                {
                    RestoreItems(peer);
                    if (peer.Visuals != null)
                        HiddenViews.Remove(peer.Visuals);
                }
                peer.Visuals = visuals;
                peer.Active = true;
                HiddenViews.Add(visuals);
                // Acts once: KeepHidden stops vanilla's re-show, so the view is not toggled every frame.
                visuals.SetViewActive(false);
                // Set every frame by LateUpdate (:72), so the next frame after a stop puts it back.
                if (__instance.rocketPackFuse != null)
                    __instance.rocketPackFuse.SetActive(false);
                HideItems(peer, visuals);
            }
            catch (System.Exception e)
            {
                // Vanilla shows the worn view again from the next frame: never left hidden by an error.
                if (Peers.TryGetValue(__instance, out var broken) && broken.Visuals != null)
                    HiddenViews.Remove(broken.Visuals);
                PatchGuard.Fail<NetPoseFeature>(e);
            }
        }
    }

    /// <summary>
    /// BackpackOnBackVisuals.SetViewActive (BackpackOnBackVisuals.cs:40-48), which CharacterBackpackHandler.LateUpdate
    /// calls with true every frame for a remote wearer (CharacterBackpackHandler.cs:73-77): for a view this hides, the
    /// re-show is skipped. Otherwise each frame would activate the view, re-tint a cooked pack (RefreshCooking) and
    /// deactivate it again in <see cref="Show"/>.
    /// </summary>
    [HarmonyPatch]
    internal static class KeepHidden
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(BackpackOnBackVisuals),
                "SetViewActive",
                new[] { typeof(bool) }
            );

        private static bool Prefix(BackpackOnBackVisuals __instance, bool active)
        {
            try
            {
                return !active || !HiddenViews.Contains(__instance);
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<NetPoseFeature>(e);
                return true;
            }
        }
    }

    private static bool Wanted(
        Character c,
        CharacterItems items,
        out AvatarPoseDriver driver,
        out bool left,
        out Backpack prefab
    )
    {
        driver = null;
        left = false;
        prefab = null;
        if (!NetPoseFeature.ShowRemotePoses.Value || c.player == null || items == null)
            return false;
        var slot = c.player.backpackSlot;
        var selected = items.currentSelectedSlot;
        if (
            slot.backpackType == BackpackSlot.BackpackType.None
            || (selected.IsSome && selected.Value == 3)
        )
            return false;
        driver = AvatarPoseDriver.Of(c);
        if (driver == null || !driver.HasFreshPose)
            return false;
        byte hand = driver.Pose.PackHand;
        if (hand is not (1 or 2))
            return false;
        left = hand == 1;
        prefab = slot.prefab as Backpack;
        return prefab != null;
    }

    /// <summary>Pocket items follow their slot transform on the back (Item.cs:533-545): hide each one in the pocket,
    /// and give back any that left it (taken out, or another item now in its pocket).</summary>
    private static void HideItems(Peer peer, BackpackOnBackVisuals visuals)
    {
        var spawned = visuals.spawnedVisualItems;
        foreach (var entry in peer.Hidden)
        {
            var item = entry.Key;
            if (
                item == null
                || item.itemState != ItemState.InBackpack
                || !spawned.TryGetValue(entry.Value.slot, out var now)
                || now != item
            )
                ReleaseScratch.Add(item);
        }
        foreach (var item in ReleaseScratch)
        {
            Restore(peer.Hidden[item].off);
            peer.Hidden.Remove(item);
        }
        ReleaseScratch.Clear();

        foreach (var entry in spawned)
        {
            var item = entry.Value;
            if (item == null || item.itemState != ItemState.InBackpack)
                continue;
            if (peer.Hidden.TryGetValue(item, out var known))
            {
                // Keep off what vanilla turned back on.
                foreach (var r in known.off)
                    if (r != null && r.enabled)
                        r.enabled = false;
                continue;
            }
            var off = new List<Renderer>();
            foreach (var r in item.GetComponentsInChildren<Renderer>(true))
                if (r.enabled)
                {
                    r.enabled = false;
                    off.Add(r);
                }
            peer.Hidden[item] = (entry.Key, off);
        }
    }

    private static void Restore(List<Renderer> off)
    {
        foreach (var r in off)
            if (r != null)
                r.enabled = true;
    }

    private static void RestoreItems(Peer peer)
    {
        foreach (var entry in peer.Hidden)
            Restore(entry.Value.off);
        peer.Hidden.Clear();
    }

    /// <summary>Gives back what the view hid. This frame's re-show was already skipped (<see cref="KeepHidden"/>), so
    /// the worn view comes back here when vanilla would show it (CharacterBackpackHandler.cs:70-77: a pack worn, slot 3
    /// not selected): no frame without a pack.</summary>
    private static void Stop(Peer peer)
    {
        if (!peer.Active)
            return;
        peer.Active = false;
        RestoreItems(peer);
        peer.StandIn.Hide();
        var v = peer.Visuals;
        peer.Visuals = null;
        // Before the Unity null check: a view destroyed with its peer still has its wrapper in the set.
        HiddenViews.Remove(v);
        if (v == null)
            return;
        var c = v.character;
        if (
            c != null
            && c.player != null
            && c.refs.backpackHandler != null
            && c.refs.backpackHandler.activeBackpackVisuals == v
            && c.player.backpackSlot.backpackType != BackpackSlot.BackpackType.None
            && !(
                c.refs.items.currentSelectedSlot.IsSome
                && c.refs.items.currentSelectedSlot.Value == 3
            )
        )
            v.SetViewActive(true);
    }

    /// <summary>Once a frame from <see cref="NetPoseSync"/>: a deactivated (respawned) or destroyed character's
    /// LateUpdate no longer runs, so its stand-in is hidden here and a destroyed one's is destroyed and dropped.</summary>
    internal static void Sweep()
    {
        foreach (var entry in Peers)
        {
            if (entry.Key == null)
                DeadScratch.Add(entry.Key);
            if (entry.Key == null || !entry.Key.isActiveAndEnabled)
                Stop(entry.Value);
        }
        foreach (var dead in DeadScratch)
        {
            Peers[dead].StandIn.Destroy();
            Peers.Remove(dead);
        }
        DeadScratch.Clear();
    }
}
