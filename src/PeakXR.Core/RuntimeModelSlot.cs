using System;
using System.Collections.Generic;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>One of the OpenXR runtime's controller models: the session that listed it (0 = none), its id there and its
/// asset's UUID. The default value is no model. The id alone proves nothing: SteamVR's ids are device indexes, and an
/// index can get another model.</summary>
public readonly record struct RuntimeModelKey(int Session, ulong Id, Guid Asset);

/// <summary>A listed model as asked for one hand: whether it holds this hand now, and where it is against the hand's
/// grip (null when it cannot be located).</summary>
public readonly record struct RuntimeModelCandidate(
    RuntimeModelKey Key,
    bool OnHand,
    Vector3? Grip
);

/// <summary>
/// The rules for one hand's controller model from the OpenXR runtime: which listed model is the hand's, and when to
/// keep, check, drop or ask for one again. Session numbers are PeakXR's own and never reused; "changes" counts the
/// runtime's news about its list. Free of native calls so the rules can be tested.
/// </summary>
public sealed class RuntimeModelSlot
{
    const float RetrySeconds = 1f;
    const float RefusedRetrySeconds = 5f;
    const float CheckSeconds = 1f;

    int _session;
    int _askedChanges;
    float _askedAt = float.NegativeInfinity;
    float _checkedAt = float.NegativeInfinity;
    bool _refusing;
    int _refusedSession;
    int _refusedChanges;

    /// <summary>The model on show; default while none is.</summary>
    public RuntimeModelKey Shown { get; private set; }

    /// <summary>The model not to load again for now; default when there is none or the list itself failed.
    /// <see cref="Wants"/> clears it once it no longer stands.</summary>
    public RuntimeModelKey Refused { get; private set; }

    /// <summary>The index of the hand's model, or -1. The nearest to the grip of those that hold the hand; while none
    /// can be located (focus lost, asleep), the shown one if it still holds it.</summary>
    public static int Pick(IReadOnlyList<RuntimeModelCandidate> listed, RuntimeModelKey shown)
    {
        int nearest = -1;
        int kept = -1;
        float best = float.PositiveInfinity;
        for (int i = 0; i < listed.Count; i++)
        {
            var candidate = listed[i];
            if (!candidate.OnHand)
                continue;
            if (candidate.Key == shown)
                kept = i;
            if (candidate.Grip is { } grip && grip.LengthSquared() < best)
            {
                best = grip.LengthSquared();
                nearest = i;
            }
        }
        return nearest >= 0 ? nearest : kept;
    }

    /// <summary>Whether to ask the runtime now: after every change, and while nothing is shown again and again, since
    /// SteamVR sends its event before the hand moves to the other device and an ask right then reads the old one.</summary>
    public bool Wants(int session, int changes, float now)
    {
        if (session == 0)
            return false;
        _session = session;
        if (_refusing && (session != _refusedSession || changes != _refusedChanges))
        {
            _refusing = false;
            Refused = default;
        }
        // The list itself failed: asking again would only fail and warn again.
        if (_refusing && Refused == default)
            return false;
        if (changes != _askedChanges)
            return true;
        return Shown == default
            && now - _askedAt >= (_refusing ? RefusedRetrySeconds : RetrySeconds);
    }

    /// <summary>The runtime is being asked, with the list as of <paramref name="changes"/>.</summary>
    public void Asked(int changes, float now)
    {
        _askedChanges = changes;
        _askedAt = now;
    }

    /// <summary>A model finished loading and is shown from now on. False when its session is gone: discard it.</summary>
    public bool Arrived(RuntimeModelKey key, int session)
    {
        if (session == 0 || key.Session != session)
            return false;
        Shown = key;
        return true;
    }

    /// <summary>True once when the shown model belongs to another session than this one; it is dropped.</summary>
    public bool Ended(int session)
    {
        if (Shown == default || Shown.Session == session)
            return false;
        Shown = default;
        return true;
    }

    /// <summary>True once a second while a model is shown: time to ask whether it still holds this hand. The ask at
    /// SteamVR's event can come too early to see the hand move (see <see cref="Wants"/>).</summary>
    public bool CheckHolder(float now)
    {
        if (Shown == default || now - _checkedAt < CheckSeconds)
            return false;
        _checkedAt = now;
        return true;
    }

    /// <summary>The shown model is not this hand's any more, or the stand-in it was built with changed.</summary>
    public void Gone() => Shown = default;

    /// <summary>The model cannot be loaded or its state cannot be read, or with a default key the list itself failed.
    /// Stands until the session or <paramref name="changes"/>, the count it was asked under, moves on.</summary>
    public void Refuse(RuntimeModelKey key, int changes)
    {
        Shown = default;
        Refused = key;
        _refusing = true;
        _refusedSession = key == default ? _session : key.Session;
        _refusedChanges = changes;
    }
}
