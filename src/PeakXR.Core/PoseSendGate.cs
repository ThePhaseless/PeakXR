using System;

namespace PeakXR.Core;

/// <summary>
/// Decides when the local pose goes out: at most <see cref="Rate"/> times a second on an even grid
/// (so 25 Hz stays 25 Hz at any frame rate), only when the pose changed meaningfully, plus a
/// keepalive that is shorter than the remote driver's stale time so an idle player keeps their pose.
/// </summary>
public sealed class PoseSendGate
{
    public float Rate = 25f;
    public float KeepAlive = 0.25f;
    public float PositionEpsilon = 0.005f;
    public float RotationEpsilon = 1f;
    public float FingerEpsilon = 0.02f;

    bool hasSent;
    double lastSent,
        nextSend;
    PosePacket last;

    /// <summary>Whether the rate allows a send now: the time half of <see cref="ShouldSend"/>, checked before
    /// the packet is built so frames between sends skip building it.</summary>
    public bool Due(double now) => !hasSent || now >= nextSend - 1e-6;

    public bool ShouldSend(double now, in PosePacket pose)
    {
        if (!Due(now))
            return false;
        if (!hasSent)
            return true;
        if (now - lastSent >= KeepAlive)
            return true;
        return PoseBlend.Differs(last, pose, PositionEpsilon, RotationEpsilon, FingerEpsilon);
    }

    public void MarkSent(double now, in PosePacket pose)
    {
        double interval = 1.0 / Math.Clamp(Rate, 1f, 120f);
        nextSend = hasSent && now - nextSend < interval ? nextSend + interval : now + interval;
        hasSent = true;
        lastSent = now;
        last = pose;
    }

    /// <summary>Forget the last sent pose so the next one goes out at once (new peer, new room).</summary>
    public void Reset() => hasSent = false;
}

/// <summary>
/// Pose send rate for the number of PeakXR peers. Photon counts one message per send plus one per receiver, so
/// a room where all N players are in VR carries rate * N^2 pose messages a second. The rate shrinks to keep that
/// near <see cref="RoomBudget"/>, half of Photon's ~500 msg/s room guideline (Photon docs), and receivers stretch
/// their interpolation delay to match so hands stay smooth at the lower rate.
/// </summary>
public static class PoseRate
{
    public const float RoomBudget = 250f;

    /// <summary>Floor: an interval under the 0.25 s gap <see cref="PoseBuffer"/> learns and the keepalive.</summary>
    public const float MinRate = 5f;

    /// <summary>Highest configurable rate (Multiplayer.PoseSendRate).</summary>
    public const float MaxRate = 30f;

    /// <param name="configured">The configured rate, the ceiling.</param>
    /// <param name="peers">Remote PeakXR peers this client sends to.</param>
    public static float ForPeers(float configured, int peers)
    {
        float players = Math.Max(1, peers + 1);
        float rate = Math.Min(configured, RoomBudget / (players * players));
        return Math.Max(rate, MinRate);
    }

    /// <summary>Playback delay in seconds: the configured one, or 1.5 send intervals at the rate peers use.</summary>
    public static double Delay(double configured, int peers) =>
        Math.Max(configured, 1.5 / ForPeers(MaxRate, peers));

    /// <summary>
    /// When to read the receiver's own record of a remote's look yaw (<see cref="YawHistory"/>) for a pose played
    /// <paramref name="delay"/> late. Vanilla CharacterSyncer.Update (CharacterSyncer.cs:132-141) lerps lookValues from
    /// the value shown at each package to the received one over one serialization interval, so the yaw it shows
    /// trails the sender by about that interval on top of the network, which the pose stream does not: reading that
    /// much later lines the two up. Never later than now, the newest yaw recorded.
    /// </summary>
    /// <param name="syncLag">The syncer's lerp lag: <see cref="SyncerLag"/>.</param>
    public static double YawSampleTime(double now, double delay, double syncLag) =>
        now - Math.Max(0.0, delay - Math.Max(0.0, syncLag));

    /// <summary>CharacterSyncer's yaw lag behind the received value: one serialization interval, less the frame its
    /// first lerp step already covers (the package is read before the frame's Update, which adds that frame's
    /// deltaTime before lerping).</summary>
    /// <param name="interval">1 / PhotonNetwork.SerializationRate.</param>
    /// <param name="frame">This frame's Time.deltaTime.</param>
    public static double SyncerLag(double interval, double frame) =>
        Math.Max(0.0, interval - Math.Max(0.0, frame));
}

/// <summary>Token bucket rate limiter: allows bursts up to the capacity, then a steady rate.</summary>
public struct TokenBucket
{
    readonly double capacity,
        perSecond;
    double tokens,
        lastTime;
    bool started;

    public TokenBucket(float capacity, float perSecond)
    {
        this.capacity = capacity;
        this.perSecond = perSecond;
        tokens = capacity;
        lastTime = 0;
        started = false;
    }

    public bool TryTake(double now)
    {
        if (!started)
        {
            started = true;
            lastTime = now;
        }
        else if (now > lastTime)
        {
            tokens = Math.Min(capacity, tokens + (now - lastTime) * perSecond);
            lastTime = now;
        }

        if (tokens < 1.0 - 1e-9)
            return false;
        tokens -= 1.0;
        return true;
    }
}
