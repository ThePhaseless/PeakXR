using System.Collections.Generic;

namespace PeakXR.Core.Tests;

/// <summary>An XR device read that throws (#165): retried on a doubling wait, logged once per run of failures.</summary>
public class RetryBackoffTests
{
    private const float Frame = 1f / 90f;

    [Fact]
    public void AFailureWaitsATenthOfASecond_DoublingToFiveSeconds()
    {
        var backoff = new RetryBackoff();
        float now = 0f;
        foreach (float wait in new[] { 0.1f, 0.2f, 0.4f, 0.8f, 1.6f, 3.2f, 5f, 5f })
        {
            backoff.Fail(now);
            Assert.False(backoff.Due(now + wait - 0.01f));
            Assert.True(backoff.Due(now + wait));
            now += wait;
        }
    }

    [Fact]
    public void ASuccessResetsTheWait()
    {
        var backoff = new RetryBackoff();
        backoff.Fail(0f);
        backoff.Fail(0.1f);
        backoff.Fail(0.3f);
        backoff.Succeed(0.7f);
        backoff.Fail(0.8f);
        // A tenth of a second again, not the 0.8 s the next doubling would wait.
        Assert.False(backoff.Due(0.85f));
        Assert.True(backoff.Due(0.91f));
    }

    [Fact]
    public void AFailureEveryRetryLogsItsFirstAndTheCapOnly()
    {
        var backoff = new RetryBackoff();
        var logged = new List<(float At, BackoffLog Log)>();
        for (float now = 0f; now < 60f; now += Frame)
        {
            if (!backoff.Due(now))
                continue;
            var log = backoff.Fail(now);
            if (log != BackoffLog.None)
                logged.Add((now, log));
        }

        Assert.Equal(2, logged.Count);
        Assert.Equal((0f, BackoffLog.First), logged[0]);
        // Waits of 0.1, 0.2, 0.4, 0.8, 1.6 and 3.2 s: the seventh failure is the first to wait the 5 s cap.
        Assert.Equal(BackoffLog.Capped, logged[1].Log);
        Assert.InRange(logged[1].At, 6.3f, 6.4f);
    }

    [Fact]
    public void FiveCleanSecondsEndTheRun_AndTheNextFailureLogsAgain()
    {
        var backoff = new RetryBackoff();
        Assert.Equal(BackoffLog.First, backoff.Fail(0f));
        int recovered = 0;
        float firstAt = -1f;
        for (float now = 0.1f; now < 8f; now += Frame)
        {
            if (!backoff.Succeed(now))
                continue;
            recovered++;
            if (firstAt < 0f)
                firstAt = now;
        }

        Assert.Equal(1, recovered);
        Assert.InRange(firstAt, 5f, 5f + Frame);
        Assert.Equal(BackoffLog.First, backoff.Fail(8f));
    }

    [Fact]
    public void AFaultThatComesAndGoes_IsOneRun()
    {
        // Fails, reads at the retry, fails on the next frame again: logging each would be the flood #165 is about.
        var backoff = new RetryBackoff();
        int first = 0;
        bool recovered = false;
        bool fail = true;
        for (float now = 0f; now < 10f; now += Frame)
        {
            if (!backoff.Due(now))
                continue;
            if (fail)
                first += backoff.Fail(now) == BackoffLog.First ? 1 : 0;
            else
                recovered |= backoff.Succeed(now);
            fail = !fail;
        }

        Assert.Equal(1, first);
        Assert.False(recovered);
        Assert.True(backoff.Succeed(15f));
    }

    [Fact]
    public void ADeviceChangeRetriesAtOnce_InTheSameRun()
    {
        var backoff = new RetryBackoff();
        float now = 0f;
        for (int i = 0; i < 7; i++)
        {
            backoff.Fail(now);
            now += 5f;
        }
        Assert.False(backoff.Due(now - 1f));

        backoff.Retry();

        Assert.True(backoff.Due(now - 1f));
        Assert.Equal(BackoffLog.None, backoff.Fail(now));
        Assert.False(backoff.Due(now + 0.05f));
        Assert.True(backoff.Due(now + 0.1f));
    }

    [Fact]
    public void AVRStopEndsTheRun_SoTheNextSessionsFirstFailureLogsInFull()
    {
        var backoff = new RetryBackoff();
        float now = 0f;
        for (int i = 0; i < 7; i++)
        {
            backoff.Fail(now);
            now += 5f;
        }

        backoff.Reset();

        // Read at once and never said to recover: the run is over, not survived.
        Assert.True(backoff.Due(now - 1f));
        Assert.False(backoff.Succeed(now + 10f));
        // A new run: its first failure in full, from the shortest wait, and its cap logged again.
        now += 20f;
        Assert.Equal(BackoffLog.First, backoff.Fail(now));
        Assert.False(backoff.Due(now + 0.05f));
        Assert.True(backoff.Due(now + 0.1f));
        var logs = new List<BackoffLog>();
        for (int i = 0; i < 6; i++)
        {
            now += 5f;
            logs.Add(backoff.Fail(now));
        }
        Assert.Contains(BackoffLog.Capped, logs);
    }
}
