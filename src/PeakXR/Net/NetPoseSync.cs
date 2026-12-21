using System;
using System.Collections.Generic;
using ExitGames.Client.Photon;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Eyes;
using PeakXR.Framework;
using PeakXR.VR;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;
using Hashtable = ExitGames.Client.Photon.Hashtable;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;
using PhotonPlayer = Photon.Realtime.Player;

namespace PeakXR.Net;

/// <summary>
/// Runs the <c>net.pose</c> handshake, send and receive loops. Lives on its own DontDestroyOnLoad
/// object so it survives scene changes; all per-room state is dropped when the room is left.
/// </summary>
/// <remarks>
/// Event code: <see cref="PoseEventCode"/> = 151, chosen from the user range 100-199 after checking
/// everything that raises or listens for events in this build:
/// the game's <c>CustomCommandType</c> (1-4, 18; CustomCommandType.cs:1-9) sent through
/// Zorro's <c>CustomCommands</c> (CustomCommands.cs:26) and <c>PhotonShim.Kick</c> (18, PhotonShim.cs:157);
/// Zorro's <c>CustomCommandListener.OnEvent</c> (CustomCommandListener.cs:52) ignores unregistered codes
/// at or above 6 silently; <c>PlayerHandler.OnNetworkEvent</c> (PlayerHandler.cs:163) only reads the code;
/// PUN internals use 200-212 (<c>PunEvent</c>), Photon Realtime 210-255 (<c>EventCode</c>), Photon Voice
/// 202/203 on its own client; PUN's TurnManager (1-2) is unused. Photon leaves 0-199 to the game
/// (https://doc.photonengine.com/pun/current/gameplay/rpcsandraiseevent).
/// Another mod may pick 151 too, so a packet counts only from a handshake peer in VR and only if it passes
/// <see cref="RemotePoseStream"/>'s checks (version byte, VrActive flag, length, reach); the first one per peer
/// that fails is logged.
///
/// Two paths carry the pose. Peers that announced <see cref="Handshake.RideBit"/> get it as one trailing item of the
/// local character's own PUN serialization (<see cref="PoseRide"/>, <see cref="RideStream"/>), sent at up to
/// <see cref="PoseRate.RideRate"/> while <see cref="RideView"/> is set; older builds keep getting event 151.
///
/// Packet size and bandwidth: the payload is a <see cref="PoseCodec"/> blob, 44 bytes with head, both
/// hands and fingers (4 header + 3 x 10 pose + 10 fingers), up to 59 with the trailing extension (flags byte, aim 8,
/// grip 1, pack hand 1, eye gaze 2, bend 2; <see cref="PoseCodec.MaxEncodedSize"/>). The eye gaze (extension bits 3 and 4, a
/// clamped head-relative direction and nothing else) goes only while a peer announced <see cref="Handshake.GazeBit"/>,
/// which this client does while <c>avatar.eyes</c> is Active, and only with <see cref="NetPoseFeature.SendEyeGaze"/>
/// on. The ride adds the blob plus about 3 bytes of byte[] type tag and length to the character update every tick
/// (30-40 a second), about 2 KB/s per VR sender; every client
/// in the room downloads it, and vanilla clients and older builds discard it unread, while a ride peer is present.
/// The event path adds about 30 bytes of event and command framing (event code, target list, command header) and runs
/// at the legacy rate: at the 25 Hz default at most about 25 x 85 B = 2.1 KB/s upload per VR player, and the same
/// per VR sender on each older receiver's download. Unchanged poses are skipped on both paths (keepalive every
/// 0.25 s), so a still player costs about 4 packets/s; an eye-tracked one also rides on each gaze change past
/// <see cref="EyeGaze.SendEpsilon"/>, up to the ride rate. Event 151 has no gaze epsilon: a gaze peer reached only by
/// the event sees gaze move with the pose or the keepalive, up to 0.25 s late.
/// Photon message count: the ride costs 0 messages, since it travels in the event-201 batch every client already
/// sends each serialization tick. Each event costs 1 + receivers messages; <see cref="PoseRate.ForPeers"/> sizes
/// that legacy rate for older builds as before (near <see cref="PoseRate.RoomBudget"/>, 250 msg/s), so a room of
/// updated clients stays at vanilla's own ~480 msg/s and only older builds add event traffic on top.
/// </remarks>
internal sealed class NetPoseSync
    : MonoBehaviour,
        IOnEventCallback,
        IInRoomCallbacks,
        IMatchmakingCallbacks
{
    public const byte PoseEventCode = 151;

    /// <summary>Upper bound on tracked remote streams; actor ids come from the server, this only guards memory.</summary>
    const int MaxRemotes = 32;

    sealed class Remote
    {
        public readonly RemotePoseStream Stream = new();
        public readonly YawHistory Yaw = new();
        public Character Character;
        public AvatarPoseDriver Driver;
        public bool LoggedBadPacket;

        /// <summary>Sticky: set by the first accepted ride, never cleared by event 151, gone only with this object
        /// (the remote left the room or VR), so grace-window duplicates do not move the playback delay.</summary>
        public bool Ride;

        /// <summary>Self-test only (<see cref="FeedLoopbackForTest"/>): the local scout's own entry, which
        /// <see cref="ApplyRemotePoses"/> skips so it never drives the local driver.</summary>
        public bool Loopback;
    }

    /// <summary>A grace window: ride peers get events again this long after the last ride went out.</summary>
    const double RideGrace = 0.5;

    /// <summary>Most pose events a second to peers on older builds (<see cref="PoseRate.ForPeers"/> lowers it in a big
    /// room); newer builds get the pose in the game's own character update.</summary>
    internal const int SendRate = 25;

    /// <summary>The live sync object, for the static PUN postfix entry points.</summary>
    static NetPoseSync instance;

    /// <summary>The local character's view while its serialization carries the pose (a ride peer is in the room);
    /// null otherwise. Refreshed at the top of each <see cref="Update"/>.</summary>
    internal static PhotonView RideView;

    /// <summary>Rides appended this session (the MP test's <c>sentRide</c>).</summary>
    internal static int RideSent;

    /// <summary>Self-test only: acts as if a peer announced <see cref="Handshake.GazeBit"/>, so the local pose carries
    /// the eye gaze in a room of one.</summary>
    internal static bool GazeForTest { get; set; }

    /// <summary>Whether the shape-guard warning was logged; once per session.</summary>
    static bool warnedRideShape;

    readonly PeerTable peers = new();
    readonly Dictionary<int, Remote> remotes = new();

    // Actors whose incompatible handshake was logged this room, so a split is named once, not on every update.
    readonly HashSet<int> loggedMismatch = new();
    readonly PoseSendGate gate = new();

    // Only the ride sends on a gaze change alone: it costs no Photon message, the event would cost one per fixation.
    readonly PoseSendGate rideGate = new()
    {
        Rate = PoseRate.RideRate,
        GazeEpsilon = EyeGaze.SendEpsilon,
    };
    double lastRideAt = double.NegativeInfinity;

    // One reused buffer per encoded length (indexed by it): Photon sends a byte[] whole, so a single
    // buffer would pad short packets. The ride has its own set: PUN keeps the written list until the next tick.
    readonly byte[][] sendBuffers = new byte[PoseCodec.MaxEncodedSize + 1][];
    readonly byte[][] rideBuffers = new byte[PoseCodec.MaxEncodedSize + 1][];
    readonly byte[] encodeScratch = new byte[PoseCodec.MaxEncodedSize];
    readonly byte[] receiveScratch = new byte[PoseCodec.MaxPacketSize];
    readonly RaiseEventOptions sendOptions = new() { CachingOption = EventCaching.DoNotCache };

    bool registered;
    int publishedValue = -1;
    double handshakeRetryAt;
    ushort sequence;
    Character localCharacter;
    AvatarPoseDriver localDriver;
    double driverRetryAt;

    // Separate budgets: a peer sending bad packets must not silence this client's own send or apply errors.
    int loggedUpdateErrors;
    int loggedReceiveErrors;

    void Start()
    {
        instance = this;
        PhotonNetwork.AddCallbackTarget(this);
        registered = true;
        VRSession.Started += PublishHandshake;
        VRSession.Stopped += PublishHandshake;
        if (PhotonNetwork.InRoom)
            OnJoinedRoom();
    }

    void OnDestroy()
    {
        if (registered)
            PhotonNetwork.RemoveCallbackTarget(this);
        VRSession.Started -= PublishHandshake;
        VRSession.Stopped -= PublishHandshake;
        if (instance == this)
        {
            instance = null;
            RideView = null;
        }
    }

    void Update()
    {
        // Before the room check: a peer that left or respawned mid-carry must not leave its pack drawn.
        PackPeerView.Sweep();
        // Before PUN's LateUpdate tick (PhotonHandler), so the Write postfix sees this frame's choice.
        RideView = PhotonNetwork.InRoom ? RideViewNow() : null;
        if (!PhotonNetwork.InRoom)
            return;
        double now = Time.realtimeSinceStartupAsDouble;
        try
        {
            if (publishedValue == -1 && now >= handshakeRetryAt)
            {
                handshakeRetryAt = now + 1.0;
                PublishHandshake();
            }
            SendEvent(now);
            ApplyRemotePoses(now);
        }
        catch (Exception e)
        {
            // Never let a pose glitch break the frame; log a few and stay quiet after that.
            if (loggedUpdateErrors++ < 5)
                Plugin.Log.LogError($"[net.pose] {e}");
        }
    }

    // ---------------------------------------------------------------- handshake

    void PublishHandshake()
    {
        // A flat client that hides VR peers adds nothing to the room; once published, Started/Stopped keep it current.
        if (publishedValue == -1 && !VRSession.Active && !NetPoseFeature.ShowRemotePoses.Value)
            return;
        var local = PhotonNetwork.LocalPlayer;
        if (local == null)
            return;
        int value = Handshake.Encode(
            VRSession.Active,
            PoseRide.Ready,
            FeatureManager.IsActive<EyeGazeFeature>()
        );
        if (value == publishedValue)
            return;
        // Cached only once Photon took it; a refusal (not in a room yet, client busy) is retried from Update.
        publishedValue = local.SetCustomProperties(new Hashtable { [Handshake.Key] = value })
            ? value
            : -1;
    }

    /// <summary>Applies an actor's handshake; an incompatible PeakXR build is named once per room, since the two
    /// players otherwise just see each other's vanilla arms with no hint why.</summary>
    bool SetPeer(int actor, object value)
    {
        if (Handshake.Mismatch(value, out int theirs) && loggedMismatch.Add(actor))
            Plugin.Log.LogWarning(
                $"[net.pose] actor {actor} runs PeakXR pose protocol {theirs & 0xFF}.{theirs >> 8}, this build "
                    + $"{Handshake.Protocol & 0xFF}.{Handshake.Protocol >> 8}: no tracked hands between you two; "
                    + "update both to the same PeakXR release"
            );
        return peers.Set(actor, value);
    }

    void RebuildPeers()
    {
        peers.Clear();
        remotes.Clear();
        foreach (var player in PhotonNetwork.PlayerListOthers)
            SetPeer(player.ActorNumber, PropertyOf(player.CustomProperties));
    }

    static object PropertyOf(Hashtable props) =>
        props != null && props.TryGetValue(Handshake.Key, out var value) ? value : null;

    public void OnJoinedRoom()
    {
        publishedValue = -1; // the new room has not seen it yet
        PublishHandshake();
        RebuildPeers();
        ResetGates();
    }

    public void OnLeftRoom()
    {
        peers.Clear();
        remotes.Clear();
        loggedMismatch.Clear();
        localCharacter = null;
        localDriver = null;
        RideView = null;
    }

    public void OnPlayerEnteredRoom(PhotonPlayer newPlayer)
    {
        if (SetPeer(newPlayer.ActorNumber, PropertyOf(newPlayer.CustomProperties)))
            ResetGates();
    }

    /// <summary>A new room or peer gets the next pose at once, on both paths.</summary>
    void ResetGates()
    {
        gate.Reset();
        rideGate.Reset();
    }

    public void OnPlayerLeftRoom(PhotonPlayer otherPlayer)
    {
        peers.Remove(otherPlayer.ActorNumber);
        remotes.Remove(otherPlayer.ActorNumber);
    }

    public void OnPlayerPropertiesUpdate(PhotonPlayer targetPlayer, Hashtable changedProps)
    {
        if (
            targetPlayer == null
            || targetPlayer.IsLocal
            || changedProps == null
            || !changedProps.ContainsKey(Handshake.Key)
        )
            return;
        int actor = targetPlayer.ActorNumber;
        bool wasPeer = peers.IsPeer(actor);
        if (!SetPeer(actor, changedProps[Handshake.Key]))
            return;
        if (!peers.IsVr(actor))
            remotes.Remove(actor); // left VR: stop applying, the driver falls back to vanilla animation
        if (!wasPeer && peers.IsPeer(actor))
            ResetGates();
    }

    public void OnRoomPropertiesUpdate(Hashtable propertiesThatChanged) { }

    public void OnMasterClientSwitched(PhotonPlayer newMasterClient) { }

    public void OnFriendListUpdate(List<FriendInfo> friendList) { }

    public void OnCreatedRoom() { }

    public void OnCreateRoomFailed(short returnCode, string message) { }

    public void OnJoinRoomFailed(short returnCode, string message) { }

    public void OnJoinRandomFailed(short returnCode, string message) { }

    // ---------------------------------------------------------------- send

    /// <summary>The local character's view when its serialization can carry the pose to a ride peer; null otherwise.
    /// Unreliable views only: a delta-compressed one would send the trailing item as a diff.</summary>
    PhotonView RideViewNow()
    {
        if (
            !PoseRide.Ready
            || !VRSession.Active
            || !NetPoseFeature.SendPose.Value
            || peers.RideCount == 0
        )
            return null;
        var character = Character.localCharacter;
        var view = character != null ? character.photonView : null;
        return
            view != null
            && view.IsMine
            && view.isActiveAndEnabled
            && view.Synchronization
                is ViewSynchronization.Unreliable
                    or ViewSynchronization.UnreliableOnChange
            ? view
            : null;
    }

    /// <summary>The legacy path: event 151 to the peers that do not read the ride, or to all while no ride goes out
    /// (a ride stopped less than <see cref="RideGrace"/> ago still counts, so a rider may get both for a tick; the
    /// shared sequence keeps the duplicate out).</summary>
    void SendEvent(double now)
    {
        if (peers.Count == 0)
            return;
        bool riding = RideView != null && now - lastRideAt <= RideGrace;
        var targets = peers.EventTargets(riding);
        // Between sends nothing below is needed: skip building the packet (ShouldSend checks the same time gate).
        if (targets.Length == 0 || !gate.Due(now) || !TryBuildLocal(now, out var local))
            return;

        gate.Rate = PoseRate.ForPeers(SendRate, peers.Count);
        if (!gate.ShouldSend(now, local))
            return;

        local.Sequence = ++sequence;
        int length = PoseCodec.Encode(local, encodeScratch);
        if (length == 0)
            return;
        var payload = sendBuffers[length] ??= new byte[length];
        Buffer.BlockCopy(encodeScratch, 0, payload, 0, length);

        sendOptions.TargetActors = targets;
        PhotonNetwork.RaiseEvent(PoseEventCode, payload, sendOptions, SendOptions.SendUnreliable);
        gate.MarkSent(now, local);
    }

    /// <summary>
    /// The ride: from the <see cref="PoseRide.Write"/> postfix while <see cref="RideView"/> serializes. Only on
    /// vanilla's exact item count (<see cref="RideStream.CanAppend"/>), at most <see cref="PoseRate.RideRate"/>, from its
    /// own buffers, and <c>SendNext</c> last so nothing can throw after the item is in. Allocation-free after the
    /// first send of each length.
    /// </summary>
    internal static void AppendRide(PhotonStream stream)
    {
        var self = instance;
        if (self == null)
            return;
        if (!RideStream.CanAppend(stream))
        {
            if (!warnedRideShape)
            {
                warnedRideShape = true;
                Plugin.Log.LogWarning(
                    $"[net.pose] the character update carries {stream.Count} items, vanilla writes "
                        + $"{RideStream.CharacterItems}: the pose goes as event {PoseEventCode}"
                );
            }
            return;
        }
        double now = Time.realtimeSinceStartupAsDouble;
        if (
            !self.rideGate.Due(now)
            || !self.TryBuildLocal(now, out var local)
            || !self.rideGate.ShouldSend(now, local)
        )
            return;
        local.Sequence = ++self.sequence;
        int length = PoseCodec.Encode(local, self.encodeScratch);
        if (length == 0)
            return;
        var buffer = self.rideBuffers[length] ??= new byte[length];
        Buffer.BlockCopy(self.encodeScratch, 0, buffer, 0, length);
        stream.SendNext(buffer);
        self.rideGate.MarkSent(now, local);
        self.lastRideAt = now;
        RideSent++;
    }

    /// <summary>The local pose in the wire frame, or false when there is nothing to send (not in VR, sending off, no
    /// driver or fresh pose yet, ragdolled). Shared by both paths; no peer or rate checks.</summary>
    bool TryBuildLocal(double now, out PosePacket local)
    {
        local = default;
        if (!VRSession.Active || !NetPoseFeature.SendPose.Value)
            return false;

        var character = Character.localCharacter;
        if (character == null)
            return false;
        if (character != localCharacter)
        {
            localCharacter = character;
            localDriver = null;
            driverRetryAt = 0;
        }
        if (localDriver == null)
        {
            // The avatar feature may attach the driver after the character spawned: look twice a second, not per frame.
            if (now < driverRetryAt)
                return false;
            driverRetryAt = now + 0.5;
            if (!character.TryGetComponent(out localDriver))
                return false;
        }
        if (
            !localDriver.HasFreshPose
            || IsRagdolled(character)
            || !TryGetFrame(character, out var root, out float yaw)
        )
            return false;

        var world = FromAvatarPose(localDriver.Pose);
        // Head-relative, so the frame change below leaves it as is; only to a room where someone applies it.
        if (
            NetPoseFeature.SendEyeGaze.Value
            && (peers.GazeCount > 0 || GazeForTest)
            && VRInput.GazeTracked
            && VRInput.HeadTracked
        )
            world.HasGaze = EyeGaze.TryHeadLocal(
                VRInput.HeadRotation.N(),
                VRInput.GazeRotation.N(),
                out world.Gaze
            );
        // The aim offsets only matter to a held barrel: sent while something is in hand.
        world.HasAim &= character.data.currentItem != null;
        // The bend as this avatar makes it: the twist's share, the gates and the fades are known only here (#346).
        world.HasBend = true;
        world.Bend = localDriver.Bend;
        // So is the chosen grip.
        if (character.data.currentItem == null)
            world.GripChoice = 0;
        // The pose was built on the rendered (interpolated) hip: convert from that, or peers get its 0.05-0.1 m
        // gap to the physics hip as a walking lean (#97).
        var frame = localDriver.PoseHip is { } built ? built.N() : root;
        // A peer's copy faces the look (CharacterSyncer.cs:33-55 sends no rotation): the head goes in the body's frame, so a
        // body off a glance bends nothing there. The wire is the same to an older peer, which gets the straighter head too.
        // Framed with the look and heading the pose was built on (one Update ago), so a snap since turns nothing.
        float look = float.IsNaN(localDriver.PoseLookYaw) ? yaw : localDriver.PoseLookYaw;
        float heading = float.IsNaN(localDriver.PoseHeading)
            ? Rig.RigDriver.BodyHeading(character, look)
            : localDriver.PoseHeading;
        local = PoseFrame.ToLocal(world, frame, look, heading);
        return RemotePoseStream.Plausible(local);
    }

    static PosePacket FromAvatarPose(in AvatarPose pose)
    {
        var p = new PosePacket { Flags = PoseFlags.VrActive };
        if (pose.HasHead)
        {
            p.Flags |= PoseFlags.Head;
            p.HeadPosition = pose.HeadPosition.N();
            p.HeadRotation = pose.HeadRotation.N();
        }
        if (pose.HasLeftHand)
        {
            p.Flags |= PoseFlags.LeftHand;
            p.LeftHandPosition = pose.LeftHandPosition.N();
            p.LeftHandRotation = pose.LeftHandRotation.N();
        }
        if (pose.HasRightHand)
        {
            p.Flags |= PoseFlags.RightHand;
            p.RightHandPosition = pose.RightHandPosition.N();
            p.RightHandRotation = pose.RightHandRotation.N();
        }
        if (pose.HasLeftHand || pose.HasRightHand)
        {
            p.Flags |= PoseFlags.Fingers;
            p.LeftFingers = pose.LeftFingers;
            p.RightFingers = pose.RightFingers;
        }
        // Hold flags: which hand carries the item and whether the other hand supports it. Pure flag bits, so peers
        // on an older build decode the same packet and ignore them (see PoseCodec remarks).
        if (pose.ItemInLeftHand)
            p.Flags |= PoseFlags.ItemInLeftHand;
        if (pose.TwoHandHold)
            p.Flags |= PoseFlags.TwoHandHold;
        // Trailing data that released builds skip (PoseCodec remarks).
        p.HasAim = pose.HasAim;
        p.LeftAimInGrip = pose.LeftAimInGrip.N();
        p.RightAimInGrip = pose.RightAimInGrip.N();
        p.GripChoice = pose.GripChoice;
        p.PackHand = pose.PackHand;
        return p;
    }

    // ---------------------------------------------------------------- receive

    public void OnEvent(EventData photonEvent)
    {
        if (photonEvent.Code != PoseEventCode)
            return;
        try
        {
            Receive(photonEvent);
        }
        catch (Exception e)
        {
            if (loggedReceiveErrors++ < 5)
                Plugin.Log.LogWarning($"[net.pose] dropped a bad pose packet: {e.Message}");
        }
    }

    void Receive(EventData photonEvent)
    {
        byte[] data;
        int length;
        switch (photonEvent.CustomData)
        {
            case byte[] bytes:
                data = bytes;
                length = bytes.Length;
                break;
            case ByteArraySlice slice:
                // Up to MaxPacketSize, so a newer minor version's trailing data still fits (PoseCodec remarks);
                // anything longer fails validation below.
                bool fits =
                    slice.Buffer != null
                    && slice.Offset >= 0
                    && slice.Count >= 0
                    && slice.Offset + slice.Count <= slice.Buffer.Length;
                length = slice.Count;
                if (fits && length <= receiveScratch.Length)
                    Buffer.BlockCopy(slice.Buffer, slice.Offset, receiveScratch, 0, length);
                // A pooled slice (UseByteArraySlicePoolForEvents) goes back to the pool once copied.
                slice.Release();
                if (!fits)
                    return;
                data = receiveScratch;
                break;
            default:
                return;
        }
        Accept(photonEvent.Sender, data, length, ride: false);
    }

    /// <summary>A pose ride from the <see cref="PoseRide.Read"/> postfix: a remote character's trailing item.</summary>
    internal static void ReceiveRide(int sender, byte[] blob)
    {
        var self = instance;
        if (self == null || !NetPoseFeature.ShowRemotePoses.Value)
            return;
        self.Accept(sender, blob, blob.Length, ride: true);
    }

    /// <summary>Both paths: event 151 and the ride share the remote's stream, so the shared sequence drops a
    /// grace-window duplicate.</summary>
    void Accept(int sender, byte[] data, int length, bool ride)
    {
        var localPlayer = PhotonNetwork.LocalPlayer;
        // Only handshake peers in VR: a player who just left VR must not keep driving its avatar.
        if (
            sender <= 0
            || localPlayer == null
            || sender == localPlayer.ActorNumber
            || !peers.IsVr(sender)
        )
            return;

        if (!remotes.TryGetValue(sender, out var remote))
        {
            if (remotes.Count >= MaxRemotes || PhotonNetwork.CurrentRoom?.GetPlayer(sender) == null)
                return;
            remote = new Remote();
            remotes.Add(sender, remote);
        }
        var result = remote.Stream.Accept(data, length, Time.realtimeSinceStartupAsDouble);
        if (ride && result == PoseAccept.Accepted)
            remote.Ride = true;
        if (result == PoseAccept.Malformed && !remote.LoggedBadPacket)
        {
            // Once per peer: likely another mod raising event 151 or appending to the character update too, or a
            // PeakXR build with another layout.
            remote.LoggedBadPacket = true;
            Plugin.Log.LogWarning(
                $"[net.pose] actor {sender} sent {(ride ? "a character update" : $"event {PoseEventCode}")} "
                    + $"that is not a valid pose ({length} bytes, first byte {(length > 0 ? data[0] : -1)}); "
                    + "dropping such packets quietly"
            );
        }
    }

    void ApplyRemotePoses(double now)
    {
        if (!NetPoseFeature.ShowRemotePoses.Value)
            return;
        double configured = NetPoseFeature.InterpolationDelayMs.Value * 0.001;
        // Event-path remotes play at the stretched delay their sender's legacy rate needs; ride remotes at the setting.
        double legacy = PoseRate.Delay(configured, peers.Count);
        double syncLag = PoseRate.SyncerLag(
            1.0 / Mathf.Max(1, PhotonNetwork.SerializationRate),
            Time.deltaTime
        );

        foreach (var entry in remotes)
        {
            var remote = entry.Value;
            if (remote.Loopback)
                continue;
            // Silence: stop feeding the driver so it hands the arms back to vanilla animation.
            if (now - remote.Stream.LastAcceptTime > AvatarPoseDriver.StaleAfter)
                continue;

            var character = Resolve(entry.Key, ref remote.Character);
            if (
                character == null
                || IsRagdolled(character)
                || !TryGetFrame(character, out var root, out float yaw)
            )
                continue;

            // The game's synced yaw is current, the pose is played `d` late: rebuild it with the yaw of the
            // playback moment so head turns do not swing the hands (PoseFrame remarks). That yaw is CharacterSyncer's
            // lerped one, a serialization interval behind what it received (PoseRate.YawSampleTime). The head's position
            // goes in the facing the copy has now, so a glance keeps it on the copy's eyes. One `d` for the pose and
            // its yaw; Ride is sticky, so grace-window duplicates do not change it.
            double d = remote.Ride ? configured : legacy;
            remote.Yaw.Push(now, yaw);
            remote.Stream.Buffer.Delay = d;
            if (
                !remote.Stream.Buffer.Sample(now, out var local)
                || !remote.Yaw.Sample(
                    PoseRate.YawSampleTime(now, d, syncLag),
                    out float playbackYaw
                )
            )
                continue;

            if (remote.Driver == null || remote.Driver.gameObject != character.gameObject)
                remote.Driver = AvatarPoseDriver.For(character);
            var world = PoseFrame.ToWorld(local, root, playbackYaw, yaw);
            var avatar = ToAvatarPose(world);
            // The newest packet's, not the delayed sample's: the pack follows the sender's slot switch (PackPeerView).
            avatar.PackHand = remote.Stream.LatestPackHand;
            remote.Driver.SetPose(avatar, root.U());
        }
    }

    /// <summary>
    /// The fresh eye gaze <paramref name="c"/>'s owner sent (head-relative, clamped), for <c>avatar.eyes</c>. Only for
    /// the owner's player scout: <see cref="Resolve"/> admits only player-controlled characters, so a master-owned bot,
    /// zombie or Scoutmaster keeps the game's eyes. Resolves the character itself, stale pose or not.
    /// </summary>
    internal static bool TryGetGaze(Character c, double now, out NVector2 gaze)
    {
        gaze = default;
        var self = instance;
        if (self == null || !NetPoseFeature.ShowRemotePoses.Value || c == null)
            return false;
        var view = c.photonView;
        if (view == null)
            return false;
        int actor = view.OwnerActorNr;
        return self.remotes.TryGetValue(actor, out var r)
            && Resolve(actor, ref r.Character) == c
            && r.Stream.Gaze.TryGet(now, out gaze);
    }

    /// <summary>Self-test only (vr.632): feeds <paramref name="blob"/> into the stream under <paramref name="c"/>'s
    /// owner, past <see cref="Accept"/>'s local-actor and VR-peer gates, so one client runs the real lookup,
    /// <see cref="Resolve"/> and <see cref="TryGetGaze"/>. <see cref="ApplyRemotePoses"/> skips the entry.</summary>
    internal static bool FeedLoopbackForTest(Character c, byte[] blob, int length)
    {
        var self = instance;
        var view = c != null ? c.photonView : null;
        if (self == null || view == null)
            return false;
        if (!self.remotes.TryGetValue(view.OwnerActorNr, out var remote))
        {
            remote = new Remote();
            self.remotes.Add(view.OwnerActorNr, remote);
        }
        remote.Loopback = true;
        return remote.Stream.Accept(blob, length, Time.realtimeSinceStartupAsDouble)
            == PoseAccept.Accepted;
    }

    /// <summary>Self-test only: drops the entry <see cref="FeedLoopbackForTest"/> added.</summary>
    internal static void EndLoopbackForTest(Character c)
    {
        var view = c != null ? c.photonView : null;
        if (
            instance != null
            && view != null
            && instance.remotes.TryGetValue(view.OwnerActorNr, out var remote)
            && remote.Loopback
        )
            instance.remotes.Remove(view.OwnerActorNr);
    }

    static AvatarPose ToAvatarPose(in PosePacket p) =>
        new()
        {
            HasHead = p.HasHead,
            HeadPosition = p.HeadPosition.U(),
            HeadRotation = p.HeadRotation.U(),
            HasLeftHand = p.HasLeftHand,
            LeftHandPosition = p.LeftHandPosition.U(),
            LeftHandRotation = p.LeftHandRotation.U(),
            LeftFingers = p.LeftFingers,
            HasRightHand = p.HasRightHand,
            RightHandPosition = p.RightHandPosition.U(),
            RightHandRotation = p.RightHandRotation.U(),
            RightFingers = p.RightFingers,
            ItemInLeftHand = p.ItemInLeftHand,
            TwoHandHold = p.TwoHandHold,
            HasAim = p.HasAim,
            LeftAimInGrip = p.LeftAimInGrip.U(),
            RightAimInGrip = p.RightAimInGrip.U(),
            GripChoice = p.GripChoice,
            PackHand = p.PackHand,
            Bend = p.HasBend ? p.Bend : null,
        };

    /// <summary>
    /// The player character owned by <paramref name="actor"/>. Respawning registers a new Character and
    /// deactivates the old one (PlayerHandler.RegisterCharacter, PlayerHandler.cs:169), and scene loads
    /// destroy it, so the cache is checked before use and rebuilt from Character.AllCharacters on a miss.
    /// </summary>
    static Character Resolve(int actor, ref Character cached)
    {
        if (
            cached != null
            && cached.gameObject.activeInHierarchy
            && cached.photonView.OwnerActorNr == actor
        )
            return cached;
        cached = null;
        var all = Character.AllCharacters;
        for (int i = 0; i < all.Count; i++)
        {
            var c = all[i];
            if (
                c != null
                && c.IsPlayerControlled
                && c.gameObject.activeInHierarchy
                && c.photonView.OwnerActorNr == actor
            )
            {
                cached = c;
                break;
            }
        }
        return cached;
    }

    /// <summary>
    /// Dead, passed out, falling, carried or low-control characters are ragdolls (CharacterData.GetTargetRagdollControll,
    /// CharacterData.cs:486); a tracked pose would fight the physics, so it is not applied or sent.
    /// </summary>
    static bool IsRagdolled(Character c) => !AvatarPoseDriver.ArmsTracked(c);

    /// <summary>The wire frame (see <see cref="PoseFrame"/>): physical hip position and look yaw.</summary>
    static bool TryGetFrame(Character c, out NVector3 root, out float yawDeg)
    {
        var hip = c.refs?.hip;
        var rig = hip != null ? hip.Rig : null;
        if (rig == null)
        {
            root = default;
            yawDeg = 0f;
            return false;
        }
        root = rig.position.N();
        yawDeg = c.data.lookValues.x;
        return true;
    }
}
