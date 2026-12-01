using System;
using System.Reflection;
using HarmonyLib;
using PeakXR.Framework;
using Photon.Pun;

namespace PeakXR.Net;

/// <summary>
/// Two read-only PUN postfixes that carry the pose as one trailing item of the local Character's own serialization
/// (<see cref="RideStream"/>), so peers with <see cref="Core.Handshake.RideBit"/> get it at zero extra Photon messages.
/// PUN, decompiled with ilspycmd, not kept in <c>decomp/</c>: <c>PhotonView.SerializeView</c> and
/// <c>DeserializeView</c> loop over the observed components and nothing reads past the last one
/// (PhotonView.cs:349-378); <c>PhotonStream.currentItem</c> is the read position (PhotonStream.cs:14, Count :20-30,
/// SetReadStream :41-46, PeekNext :82-90); <c>OnSerializeWrite</c> calls SerializeView after 3 header slots
/// (PhotonNetwork.cs:3055), <c>OnSerializeRead</c> calls DeserializeView with no owner check (:3137), each view's update
/// its own object[] in the batch (:3392-3403). <c>compat-check</c> lists these targets as external; the PUN tests
/// (tests/PeakXR.Pun.Tests) check them against the installed DLL.
/// </summary>
internal static class PoseRide
{
    /// <summary>The read position of a <see cref="PhotonStream"/>; set in <see cref="NetPoseFeature"/>'s Install.</summary>
    internal static AccessTools.FieldRef<PhotonStream, int> CurrentItem;

    /// <summary>True only when <see cref="CurrentItem"/> resolved and both patches applied: only then is the ride bit
    /// advertised or a ride sent.</summary>
    internal static bool Ready;

    /// <summary>Appends the pose after the local character's observed components while it rides.</summary>
    [HarmonyPatch]
    internal static class Write
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(PhotonView),
                nameof(PhotonView.SerializeView),
                new[] { typeof(PhotonStream), typeof(PhotonMessageInfo) }
            );

        private static void Postfix(PhotonView __instance, PhotonStream stream)
        {
            try
            {
                // Runs for every owned view on every tick: a reference compare, not Unity's null-aware ==.
                if (!ReferenceEquals(__instance, NetPoseSync.RideView))
                    return;
                NetPoseSync.AppendRide(stream);
            }
            catch (Exception e)
            {
                PatchGuard.Fail<NetPoseFeature>(e);
            }
        }
    }

    /// <summary>Hands a remote character's trailing pose to <see cref="NetPoseSync"/>; never advances the stream.</summary>
    [HarmonyPatch]
    internal static class Read
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(PhotonView),
                nameof(PhotonView.DeserializeView),
                new[] { typeof(PhotonStream), typeof(PhotonMessageInfo) }
            );

        private static void Postfix(
            PhotonView __instance,
            PhotonStream stream,
            PhotonMessageInfo info
        )
        {
            try
            {
                var blob = RideStream.Trailing(stream, CurrentItem(stream));
                if (blob == null)
                    return;
#pragma warning disable Harmony003 // a property read, not an assignment
                var sender = info.Sender;
#pragma warning restore Harmony003
                if (
                    sender != null
                    && !sender.IsLocal
                    && __instance.OwnerActorNr == sender.ActorNumber
                    && __instance.TryGetComponent<Character>(out _)
                )
                    NetPoseSync.ReceiveRide(sender.ActorNumber, blob);
            }
            catch (Exception e)
            {
                PatchGuard.Fail<NetPoseFeature>(e);
            }
        }
    }
}
