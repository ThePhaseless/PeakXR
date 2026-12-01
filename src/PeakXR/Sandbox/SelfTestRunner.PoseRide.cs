using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Net;
using Photon.Pun;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.600-pose-ride</c>: the pose rides the local character's own PUN update (#267), proved offline. The step
/// serializes the local Character's view the way PhotonNetwork.OnSerializeWrite does (3 header slots, then
/// SerializeView) with <see cref="NetPoseSync.RideView"/> set: the update must carry vanilla's bool and byte[] plus one
/// trailing pose blob that decodes as a VR pose with a hand. Read back through DeserializeView, the game's reader must
/// stop at item 5 and leave exactly that blob unread. With no ride view the update stays vanilla's 5 items. While it
/// reads, a step-scoped prefix keeps CharacterSyncer.OnDataReceived (CharacterSyncer.cs:84) from applying the
/// half-precision copy to the local character.
/// No gate reset is needed: offline (or in a room with no ride peer) only this step sends through the ride gate, which
/// sends after its 0.25 s keepalive (PoseSendGate.cs:13,33), and the step waits 0.3 s before its one positive write,
/// so a second run passes too. A live ride could take the gate's tick, so in a room with a ride peer the step skips.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Set only while the step reads the local character's own update back.</summary>
    static bool holdRideSyncer;

    IEnumerator PoseRideCheck()
    {
        if (PhotonNetwork.InRoom && NetPoseSync.RideView != null)
        {
            stepSkip = "a live pose ride is running (in a room with a ride peer); run it offline";
            yield break;
        }
        if (NetPoseFeature.SendPose == null || !NetPoseFeature.SendPose.Value)
        {
            stepSkip = "net.pose not installed or Multiplayer.SendPose off";
            yield break;
        }
        if (!PoseRide.Ready)
        {
            Fail(
                $"pose ride not ready: {FeatureManager.Get<NetPoseFeature>()?.FailureReason ?? "no reason"}"
            );
            yield break;
        }

        Character c = null;
        float end = Now + 8f;
        while (Now < end)
        {
            c = Character.localCharacter;
            if (
                c != null
                && c.TryGetComponent<AvatarPoseDriver>(out var driver)
                && driver.HasFreshPose
                && AvatarPoseDriver.ArmsTracked(c)
            )
                break;
            c = null;
            yield return null;
        }
        if (c == null)
        {
            Fail("no local character with a fresh tracked pose in 8 s");
            yield break;
        }
        yield return Wait(0.3f);

        // From here to the end, no yield: Update rewrites RideView every frame.
        var view = c.photonView;
        var setWrite = AccessTools.Method(
            typeof(PhotonStream),
            "SetWriteStream",
            new[] { typeof(List<object>), typeof(int) }
        );
        var onData = GameMember.Method(typeof(CharacterSyncer), "OnDataReceived");
        if (view == null || setWrite == null)
        {
            Fail("no character view or PhotonStream.SetWriteStream");
            yield break;
        }
        var info = new PhotonMessageInfo(PhotonNetwork.LocalPlayer, 0, view);
        var harmony = new Harmony(MyPluginInfo.PLUGIN_GUID + ".selftest.ride");
        var saved = NetPoseSync.RideView;
        int sentBefore = NetPoseSync.RideSent;
        var notes = new List<string>();
        try
        {
            harmony.Patch(
                onData,
                prefix: new HarmonyMethod(
                    typeof(SelfTestRunner).GetMethod(
                        nameof(HoldRideSyncer),
                        BindingFlags.Static | BindingFlags.NonPublic
                    )
                )
            );

            NetPoseSync.RideView = view;
            var list = SerializeOnce(view, setWrite, info);
            NetPoseSync.RideView = saved;
            if (
                list.Count != 6
                || list[3] is not true
                || list[4] is not byte[]
                || list[5] is not byte[] blob
            )
            {
                Fail(
                    $"ride write: {list.Count} items, want 6 (3 header, true, syncer byte[], pose byte[])"
                );
                yield break;
            }
            if (
                !PoseCodec.Decode(blob, blob.Length, out var p)
                || !p.VrActive
                || !(p.HasLeftHand || p.HasRightHand)
            )
                Fail($"the {blob.Length} B ride does not decode as a VR pose with a hand");
            if (NetPoseSync.RideSent != sentBefore + 1)
                Fail($"RideSent grew by {NetPoseSync.RideSent - sentBefore}, want 1");

            var r = DeserializeOnce(view, list, info);
            int at = PoseRide.CurrentItem(r);
            if (at != RideStream.CharacterItems || RideStream.Trailing(r, at) != blob)
                Fail($"ride read: the game stopped at item {at}, want 5 with the pose blob unread");
            notes.Add($"ride {blob.Length} B after the syncer's {((byte[])list[4]).Length} B");

            var plain = SerializeOnce(view, setWrite, info);
            if (plain.Count != RideStream.CharacterItems)
                Fail($"no ride view: {plain.Count} items, want 5");
            else if (RideStream.Trailing(DeserializeOnce(view, plain, info), 5) != null)
                Fail("no ride view: a trailing item was read back");
        }
        finally
        {
            NetPoseSync.RideView = saved;
            // The hand-built ride went nowhere: an MP run's sentRide counts only rides PUN sent.
            NetPoseSync.RideSent = sentBefore;
            holdRideSyncer = false;
            harmony.UnpatchSelf();
        }
        RecordOnly("PUN streams built by hand, not a room");
        stepNote = string.Join("; ", notes);
    }

    /// <summary>One write the way OnSerializeWrite does it: 3 header slots, then the view's observed components.</summary>
    static List<object> SerializeOnce(PhotonView view, MethodInfo setWrite, PhotonMessageInfo info)
    {
        var list = new List<object> { null, null, null };
        var w = new PhotonStream(true, null);
        setWrite.Invoke(w, new object[] { list, 3 });
        view.SerializeView(w, info);
        return list;
    }

    /// <summary>Reads an update back the way OnSerializeRead does (header filled, read from item 3), with the game's
    /// apply held off.</summary>
    static PhotonStream DeserializeOnce(PhotonView view, List<object> list, PhotonMessageInfo info)
    {
        var arr = list.ToArray();
        arr[0] = view.ViewID;
        arr[1] = false;
        arr[2] = null;
        var r = new PhotonStream(false, null);
        r.SetReadStream(arr, 3);
        holdRideSyncer = true;
        try
        {
            view.DeserializeView(r, info);
        }
        finally
        {
            holdRideSyncer = false;
        }
        return r;
    }

    /// <summary>Harmony prefix on CharacterSyncer.OnDataReceived for the step's read only.</summary>
    static bool HoldRideSyncer() => !holdRideSyncer;
}
