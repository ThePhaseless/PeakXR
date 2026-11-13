using System;

namespace PeakXR.Core;

/// <summary>What one failure tells a <see cref="RetryBackoff"/> owner to log.</summary>
public enum BackoffLog
{
    /// <summary>Nothing new: this run of failures is already logged.</summary>
    None,

    /// <summary>The first failure of a run: log it in full.</summary>
    First,

    /// <summary>The wait reached <see cref="RetryBackoff.MaxRetry"/>: say it keeps failing, once a run.</summary>
    Capped,
}

/// <summary>
/// When to retry a read that can throw every frame, and when to say so (an XR device behind a broken runtime path,
/// #165). A failure waits <see cref="FirstRetry"/>, doubled per failure up to <see cref="MaxRetry"/>, and a success
/// resets the wait. A run of failures logs its first failure and the cap. It ends after <see cref="MaxRetry"/> of clean
/// reads, the longest the reader ever waits, so a fault that comes and goes stays one logged run, and a fault after a
/// clean spell logs again.
/// </summary>
public sealed class RetryBackoff
{
    public const float FirstRetry = 0.1f;

    public const float MaxRetry = 5f;

    private float wait;
    private float retryAt;
    private float lastFail;
    private bool failing;
    private bool capped;

    /// <summary>Not waiting out a failure: read now.</summary>
    public bool Due(float now) => now >= retryAt;

    /// <summary>The read threw at <paramref name="now"/>: wait longer before the next one.</summary>
    public BackoffLog Fail(float now)
    {
        wait = wait <= 0f ? FirstRetry : MathF.Min(wait * 2f, MaxRetry);
        retryAt = now + wait;
        lastFail = now;
        if (!failing)
        {
            failing = true;
            return BackoffLog.First;
        }
        if (capped || wait < MaxRetry)
            return BackoffLog.None;
        capped = true;
        return BackoffLog.Capped;
    }

    /// <summary>The read worked: no wait. True once, when a logged run ends, to say it recovered.</summary>
    public bool Succeed(float now)
    {
        wait = 0f;
        if (!failing || now - lastFail < MaxRetry)
            return false;
        failing = capped = false;
        return true;
    }

    /// <summary>The devices changed: read at once, from the shortest wait. A run under way stays one run, so a device
    /// that keeps reconnecting is not logged again each time.</summary>
    public void Retry()
    {
        wait = 0f;
        retryAt = 0f;
    }

    /// <summary>VR stopped: read at once, and any run is over without a recovery, so the next session's first failure
    /// logs in full.</summary>
    public void Reset()
    {
        Retry();
        lastFail = 0f;
        failing = capped = false;
    }
}
