using System;
using System.Collections.Generic;

namespace PeakXR.Core;

/// <summary>
/// The <c>PeakXR</c> Photon player property. Its value is an int: the low 16 bits hold the pose
/// protocol (bits 0-7 the major version, which is the packet's version byte; bits 8-15 a minor version),
/// bit 16 says the player is in VR right now, bit 17 says the build reads (and may send) the pose as the trailing
/// item of the character's serialization, bit 18 says the build applies a peer's eye gaze (so senders add it, #303),
/// and bits 19-30 are reserved and ignored. Vanilla clients ignore unknown
/// player properties, so this is how modded peers find each other without touching vanilla traffic.
/// </summary>
/// <remarks>
/// Peers with the same major version talk; the minor is free for additive changes (trailing packet data, see
/// <see cref="PoseCodec"/>), so a build that adds one still talks to this one. The current value is unchanged
/// from the first release (major 1, minor 0), so older builds still pair with it; they compare all 16 bits,
/// so a future minor pairs only with this build and later. Releases v0.1.0 to v0.3.2 reject <c>raw &lt;= 0</c> and mask
/// with <c>raw &amp; 0xFFFF</c> before any compare, so they ignore the ride and gaze bits.
/// </remarks>
public static class Handshake
{
    public const string Key = "PeakXR";
    public const int Protocol = PoseCodec.Version;
    const int VrBit = 1 << 16;
    public const int RideBit = 1 << 17;

    /// <summary>The build applies a peer's eye gaze: senders add extension bits 3 and 4 only while a peer announced it.</summary>
    public const int GazeBit = 1 << 18;
    const int MajorMask = 0xFF;

    public static int Encode(bool vrActive) => Encode(vrActive, false);

    public static int Encode(bool vrActive, bool rides) => Encode(vrActive, rides, false);

    public static int Encode(bool vrActive, bool rides, bool gaze) =>
        Protocol | (vrActive ? VrBit : 0) | (rides ? RideBit : 0) | (gaze ? GazeBit : 0);

    /// <summary>True when a peer that announced <paramref name="protocol"/> can exchange poses with this build.</summary>
    public static bool Compatible(int protocol) => (protocol & MajorMask) == (Protocol & MajorMask);

    /// <summary>
    /// True when <paramref name="value"/> is a PeakXR handshake this build cannot talk to: worth one log line, since
    /// the two players silently see each other's vanilla arms. False for vanilla (no property) and for garbage.
    /// </summary>
    public static bool Mismatch(object value, out int protocol) =>
        TryParse(value, out protocol, out _) && !Compatible(protocol);

    public static bool TryParse(object value, out int protocol, out bool vrActive) =>
        TryParse(value, out protocol, out vrActive, out _);

    public static bool TryParse(
        object value,
        out int protocol,
        out bool vrActive,
        out bool rides
    ) => TryParse(value, out protocol, out vrActive, out rides, out _);

    public static bool TryParse(
        object value,
        out int protocol,
        out bool vrActive,
        out bool rides,
        out bool gaze
    )
    {
        protocol = 0;
        vrActive = false;
        rides = false;
        gaze = false;
        if (!(value is int raw) || raw <= 0)
            return false;
        protocol = raw & 0xFFFF;
        vrActive = (raw & VrBit) != 0;
        rides = (raw & RideBit) != 0;
        gaze = (raw & GazeBit) != 0;
        return protocol > 0;
    }
}

/// <summary>
/// Remote players that announced a compatible PeakXR protocol. <see cref="Targets"/> is the actor
/// list for <c>RaiseEventOptions.TargetActors</c>; it and the ride split are rebuilt only when membership or a
/// peer's ride flag changes, never per frame.
/// </summary>
public sealed class PeerTable
{
    const byte VrFlag = 1;
    const byte RideFlag = 2;
    const byte GazeFlag = 4;

    readonly Dictionary<int, byte> peers = new Dictionary<int, byte>();
    int[] nonRiders = Array.Empty<int>();

    public int[] Targets { get; private set; } = Array.Empty<int>();

    public int Count => peers.Count;

    /// <summary>Peers that announced <see cref="Handshake.RideBit"/>: they read the pose from the character's serialization.</summary>
    public int RideCount { get; private set; }

    /// <summary>Peers that announced <see cref="Handshake.GazeBit"/>: while any does, the pose carries the eye gaze.</summary>
    public int GazeCount { get; private set; }

    public bool IsPeer(int actor) => peers.ContainsKey(actor);

    public bool IsVr(int actor) => peers.TryGetValue(actor, out byte f) && (f & VrFlag) != 0;

    public bool Rides(int actor) => peers.TryGetValue(actor, out byte f) && (f & RideFlag) != 0;

    /// <summary>Who still needs the pose event: every peer while this client is not riding, else only the peers
    /// without the ride bit (empty when all ride). Cached; do not modify.</summary>
    public int[] EventTargets(bool riding) => riding ? nonRiders : Targets;

    /// <summary>Applies an actor's <see cref="Handshake.Key"/> property value (null when absent). Returns true when anything changed.</summary>
    public bool Set(int actor, object propertyValue)
    {
        if (
            !Handshake.TryParse(
                propertyValue,
                out int protocol,
                out bool vr,
                out bool rides,
                out bool gaze
            ) || !Handshake.Compatible(protocol)
        )
            return Remove(actor);

        byte flags = (byte)((vr ? VrFlag : 0) | (rides ? RideFlag : 0) | (gaze ? GazeFlag : 0));
        if (peers.TryGetValue(actor, out byte old))
        {
            if (old == flags)
                return false;
            peers[actor] = flags;
            if (((old ^ flags) & (RideFlag | GazeFlag)) != 0)
                Rebuild();
            return true;
        }

        peers.Add(actor, flags);
        Rebuild();
        return true;
    }

    public bool Remove(int actor)
    {
        if (!peers.Remove(actor))
            return false;
        Rebuild();
        return true;
    }

    public void Clear()
    {
        peers.Clear();
        Rebuild();
    }

    void Rebuild()
    {
        var targets = new int[peers.Count];
        int i = 0,
            riders = 0,
            gazers = 0;
        foreach (var pair in peers)
        {
            targets[i++] = pair.Key;
            if ((pair.Value & RideFlag) != 0)
                riders++;
            if ((pair.Value & GazeFlag) != 0)
                gazers++;
        }
        var others = new int[peers.Count - riders];
        int j = 0;
        foreach (var pair in peers)
            if ((pair.Value & RideFlag) == 0)
                others[j++] = pair.Key;
        Targets = targets;
        nonRiders = others;
        RideCount = riders;
        GazeCount = gazers;
    }
}

public enum PoseAccept
{
    Accepted,
    RateLimited,
    Malformed,
    OutOfOrder,
}

/// <summary>
/// Receive side of one remote peer's pose stream: per-sender rate limit, decode, sanity check and
/// jitter buffer. Bad input is rejected with a reason; nothing here throws.
/// </summary>
public sealed class RemotePoseStream
{
    /// <summary>Event senders run at up to 30 Hz and the ride at up to <see cref="PoseRate.RideRate"/>; <see cref="Burst"/>
    /// absorbs bunching, and the cap sits well above the ride so the bucket refills after a receiver hitch drains it.</summary>
    public const int MaxPacketsPerSecond = 60;
    public const int Burst = 10;

    /// <summary>Head and hands farther than this from the hip (metres) are treated as garbage.</summary>
    public const float MaxPartDistance = 4f;

    TokenBucket bucket = new TokenBucket(Burst, MaxPacketsPerSecond);

    public PoseBuffer Buffer { get; } = new PoseBuffer();

    public double LastAcceptTime { get; private set; } = double.NegativeInfinity;

    /// <summary><see cref="PosePacket.PackHand"/> of the newest accepted packet. The pack's hand is read from here, not
    /// from the delayed <see cref="Buffer"/> sample, so it follows the sender's slot switch within one send interval;
    /// a rejected or out-of-order packet leaves it as it was.</summary>
    public byte LatestPackHand { get; private set; }

    /// <summary>The eye gaze of the newest accepted packet that had one, held through gaze-less packets (a blink) for
    /// <see cref="EyeGaze.HoldSeconds"/>. A field so <see cref="GazeHold.TryGet"/> runs in place.</summary>
    public GazeHold Gaze;

    public PoseAccept Accept(byte[] data, int length, double now)
    {
        if (!bucket.TryTake(now))
            return PoseAccept.RateLimited;
        if (
            length > PoseCodec.MaxPacketSize
            || !PoseCodec.Decode(data, length, out var pose)
            || !Plausible(pose)
        )
            return PoseAccept.Malformed;
        if (!Buffer.Push(pose, now))
            return PoseAccept.OutOfOrder;
        LastAcceptTime = now;
        LatestPackHand = pose.PackHand;
        if (pose.HasGaze)
            Gaze.Set(pose.Gaze, now);
        return PoseAccept.Accepted;
    }

    /// <summary>
    /// Event 151 is not ours alone (any mod on a VR peer may raise it), so beyond the codec's version byte and minimum
    /// length a pose must carry <see cref="PoseFlags.VrActive"/> (every sender sets it), fit in
    /// <see cref="PoseCodec.MaxPacketSize"/> and keep head and hands near the hip. The sender asks too: the few poses built
    /// while a warp carries its body off would only be dropped by every peer, with a warning that blames another mod.
    /// </summary>
    public static bool Plausible(in PosePacket p)
    {
        if (!p.VrActive)
            return false;
        const float max = MaxPartDistance * MaxPartDistance;
        if (p.HasHead && p.HeadPosition.LengthSquared() > max)
            return false;
        if (p.HasLeftHand && p.LeftHandPosition.LengthSquared() > max)
            return false;
        if (p.HasRightHand && p.RightHandPosition.LengthSquared() > max)
            return false;
        return true;
    }
}
