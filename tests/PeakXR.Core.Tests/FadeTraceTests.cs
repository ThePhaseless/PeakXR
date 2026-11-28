namespace PeakXR.Core.Tests;

public class FadeTraceTests
{
    private const float Hz = 90f;

    private static readonly FadeLimits Snap = new()
    {
        Expected = true,
        CloseWithin = 0.1f,
        MinHold = 0.25f,
        OpenWithin = 1f,
    };

    /// <summary>Frames at 90 Hz from time 0: <paramref name="drawn"/>[i] is frame i's drawn fade; the target follows
    /// it.</summary>
    private static FadeTrace Frames(params float[] drawn)
    {
        var t = new FadeTrace();
        for (int i = 0; i < drawn.Length; i++)
            t.Sample(i / Hz, drawn[i], drawn[i], busy: false, jump: false);
        return t;
    }

    /// <summary>Clear for <paramref name="before"/> frames, black for <paramref name="black"/>, then clear for
    /// <paramref name="after"/>.</summary>
    private static FadeTrace Hold(int before, int black, int after)
    {
        var drawn = new float[before + black + after];
        for (int i = before; i < before + black; i++)
            drawn[i] = 1f;
        return Frames(drawn);
    }

    [Fact]
    public void EmptyTraceHasNoTimes()
    {
        var t = new FadeTrace();
        Assert.Equal(-1f, t.FirstRiseAt);
        Assert.Equal(-1f, t.BlackAt);
        Assert.Equal(-1f, t.OpenAt);
        Assert.Equal(-1f, t.BusyEndAt);
        Assert.Equal(0f, t.LongestBlack);
        Assert.Equal(0, t.Count);
    }

    [Fact]
    public void DerivesRiseBlackPeakAndOpen()
    {
        var t = new FadeTrace();
        t.Sample(0f, 0f, 0f, false, false);
        t.Sample(1f, 1f, 0.5f, false, false);
        t.Sample(2f, 1f, 1f, false, false);
        t.Sample(3f, 0f, 0.5f, false, false);
        t.Sample(4f, 0.005f, 0.005f, false, false);
        t.Sample(5f, 0f, 0f, false, false);

        Assert.Equal(1f, t.FirstRiseAt);
        Assert.Equal(2f, t.BlackAt);
        Assert.Equal(1f, t.Peak);
        Assert.Equal(1f, t.PeakTarget);
        Assert.Equal(4f, t.OpenAt);
        Assert.Equal(0f, t.EndTarget);
        Assert.Equal(0f, t.EndDrawn);
        Assert.Equal(6, t.Count);
    }

    [Fact]
    public void PeakTargetIsTheLargestTargetEvenWhenTheDrawnFadeLags()
    {
        var t = new FadeTrace();
        t.Sample(0f, 0.8f, 0.1f, false, false);
        t.Sample(1f, 0.3f, 0.4f, false, false);
        Assert.Equal(0.8f, t.PeakTarget);
        Assert.Equal(0.4f, t.Peak);
        Assert.Equal(0.3f, t.EndTarget);
    }

    [Fact]
    public void OpenWaitsForTheTargetToo()
    {
        var t = new FadeTrace();
        t.Sample(0f, 1f, 1f, false, false);
        t.Sample(1f, 1f, 0f, false, false); // drawn clear but still asked for black
        t.Sample(2f, 0f, 0f, false, false);
        Assert.Equal(2f, t.OpenAt);
    }

    [Fact]
    public void OpenCountsOnlyAfterTheLastBlackSample()
    {
        var t = new FadeTrace();
        t.Sample(0f, 1f, 1f, false, false);
        t.Sample(1f, 0f, 0f, false, false);
        t.Sample(2f, 1f, 1f, false, false);
        t.Sample(3f, 0f, 0f, false, false);
        Assert.Equal(3f, t.OpenAt);
    }

    [Fact]
    public void LongestBlackIsEndExclusiveAndTakesTheLongestRun()
    {
        var t = new FadeTrace();
        t.Sample(0f, 1f, 1f, false, false);
        t.Sample(0.1f, 0f, 0f, false, false); // run 1: 0.1 s
        t.Sample(1f, 1f, 1f, false, false);
        t.Sample(1.2f, 1f, 1f, false, false);
        t.Sample(1.5f, 0f, 0f, false, false); // run 2: 0.5 s, widest gap 0.3
        t.Sample(2f, 1f, 1f, false, false);
        t.Sample(2.05f, 0f, 0f, false, false); // run 3: 0.05 s
        Assert.Equal(0.5f, t.LongestBlack, 4);
        Assert.Equal(0.3f, t.HoldSlack, 4);
    }

    [Fact]
    public void TraceEndingBlackRunsToTheLastSample()
    {
        var t = new FadeTrace();
        t.Sample(0f, 0f, 0f, false, false);
        t.Sample(1f, 1f, 1f, false, false);
        t.Sample(1.5f, 1f, 1f, false, false);
        t.Sample(3f, 1f, 1f, false, false);
        Assert.Equal(2f, t.LongestBlack, 4);
        Assert.Equal(1.5f, t.HoldSlack, 4);
        Assert.Equal(-1f, t.OpenAt);
    }

    [Fact]
    public void CountsJumpsAndBusyFramesAndTheirCover()
    {
        var t = new FadeTrace();
        t.Sample(0f, 1f, 0.5f, busy: true, jump: true);
        t.Sample(1f, 1f, 1f, busy: true, jump: true);
        t.Sample(2f, 1f, 0.7f, busy: true, jump: false);
        t.Sample(3f, 0f, 0f, busy: false, jump: false);
        Assert.Equal(2, t.Jumps);
        Assert.Equal(1, t.JumpsUncovered);
        Assert.Equal(3, t.BusyFrames);
        Assert.Equal(2, t.BusyUncovered);
        Assert.Equal(0.5f, t.MinBusyDrawn);
        Assert.Equal(3f, t.BusyEndAt);
    }

    [Fact]
    public void BusyEndIsTheLastBusyToIdleEdge()
    {
        var t = new FadeTrace();
        t.Sample(0f, 1f, 1f, true, false);
        t.Sample(1f, 1f, 1f, false, false);
        t.Sample(2f, 1f, 1f, true, false);
        t.Sample(3f, 1f, 1f, false, false);
        Assert.Equal(3f, t.BusyEndAt);
    }

    [Fact]
    public void FramesBeforeTheFirstBusyFrameAreNeverJudgedAsBusy()
    {
        // A fade still closing when a load starts: the first frames are neither black nor busy.
        var t = new FadeTrace();
        t.Sample(0f, 1f, 0.2f, false, false);
        t.Sample(0.1f, 1f, 0.6f, false, false);
        for (int i = 2; i < 10; i++)
            t.Sample(i * 0.1f, 1f, 1f, busy: true, jump: false);
        t.Sample(1f, 1f, 1f, false, false);
        for (int i = 11; i < 30; i++)
            t.Sample(i * 0.1f, 0f, 0f, false, false);

        Assert.Equal(0, t.BusyUncovered);
        Assert.Equal(1f, t.MinBusyDrawn);
        Assert.Equal(0f, t.FirstRiseAt);
        var lim = new FadeLimits
        {
            Expected = true,
            CloseWithin = 1f,
            MinHold = 0.25f,
            OpenWithin = 2f,
            CoverBusy = true,
        };
        Assert.Null(FadeJudge.Judge(t, 0f, lim, out _));
    }

    [Fact]
    public void ExactMinimumHoldFirstSeenOneFrameLatePasses()
    {
        // The product holds black from frame 0 for exactly 0.25 s; the sampler first sees black at frame 1.
        var t = Hold(before: 1, black: 22, after: 30);
        Assert.Null(FadeJudge.Judge(t, 0f, Snap, out var note));
        Assert.Contains("held 0.24", note, StringComparison.Ordinal);
    }

    [Fact]
    public void HoldThreeFramesShortFails()
    {
        var t = Hold(before: 1, black: 19, after: 30);
        var fail = FadeJudge.Judge(t, 0f, Snap, out _);
        Assert.NotNull(fail);
        Assert.Contains("held black", fail, StringComparison.Ordinal);
    }

    [Fact]
    public void NoFadeExpectedPassesUnderTheLimitAndFailsOverIt()
    {
        var off = new FadeLimits { Expected = false };
        Assert.Null(FadeJudge.Judge(Frames(0f, 0.05f, 0f), 0f, off, out _));
        var fail = FadeJudge.Judge(Frames(0f, 0.3f, 0f), 0f, off, out _);
        Assert.Contains("0.30", fail, StringComparison.Ordinal);
    }

    [Fact]
    public void NeverBlackFails()
    {
        var fail = FadeJudge.Judge(Frames(0f, 0.5f, 0f), 0f, Snap, out var note);
        Assert.Contains("never went black", fail, StringComparison.Ordinal);
        Assert.Contains("peak 0.50", note, StringComparison.Ordinal);
    }

    [Fact]
    public void BlackTooLateFails()
    {
        var fail = FadeJudge.Judge(Hold(before: 20, black: 40, after: 30), 0f, Snap, out _);
        Assert.Contains("after the trigger", fail, StringComparison.Ordinal);
    }

    [Fact]
    public void JumpsMustBeSeenAndCovered()
    {
        var lim = Snap;
        lim.CoverJumps = true;
        Assert.Contains(
            "no jump",
            FadeJudge.Judge(Hold(0, 40, 30), 0f, lim, out _),
            StringComparison.Ordinal
        );

        var covered = new FadeTrace();
        var uncovered = new FadeTrace();
        for (int i = 0; i < 70; i++)
        {
            float drawn = i < 40 ? 1f : 0f;
            covered.Sample(i / Hz, drawn, drawn, false, jump: i == 5);
            uncovered.Sample(i / Hz, drawn, drawn, false, jump: i == 45);
        }
        Assert.Null(FadeJudge.Judge(covered, 0f, lim, out _));
        Assert.Contains(
            "1 of 1 jumps",
            FadeJudge.Judge(uncovered, 0f, lim, out _),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void UncoveredBusyFrameFailsWithCountAndMinimum()
    {
        var t = new FadeTrace();
        for (int i = 0; i < 70; i++)
        {
            float drawn = i < 40 ? (i == 10 ? 0.4f : 1f) : 0f;
            t.Sample(i / Hz, 1f, drawn, busy: i < 30, jump: false);
        }
        var lim = Snap;
        lim.CoverBusy = true;
        var fail = FadeJudge.Judge(t, 0f, lim, out _);
        Assert.Contains("1 of 30 busy frames", fail, StringComparison.Ordinal);
        Assert.Contains("0.40", fail, StringComparison.Ordinal);
    }

    [Fact]
    public void NeverOpenedFails()
    {
        var fail = FadeJudge.Judge(Hold(0, 60, 0), 0f, Snap, out _);
        Assert.Contains("never opened", fail, StringComparison.Ordinal);
    }

    /// <summary>Black 0.3 s and clear, then another owner's 0.2 s blink 5 s later (vr.86: rig.camera's blink at a
    /// cutscene camera cut).</summary>
    private static FadeTrace HoldThenLaterBlink(bool endsClear = true)
    {
        var t = new FadeTrace();
        for (int i = 0; i < 600; i++)
        {
            bool black = i < 27 || (i >= 450 && i < 468) || (!endsClear && i >= 590);
            float drawn = black ? 1f : 0f;
            t.Sample(i / Hz, drawn, drawn, false, false);
        }
        return t;
    }

    [Fact]
    public void FirstOpenIsTheFirstClearSampleAfterTheFirstBlackAndALaterBlackKeepsIt()
    {
        var t = HoldThenLaterBlink();
        TestUtil.Near(27 / Hz, t.FirstOpenAt);
        TestUtil.Near(468 / Hz, t.OpenAt);
        Assert.Equal(-1f, new FadeTrace().FirstOpenAt);
    }

    [Fact]
    public void ALaterBlinkFailsTheOpenLimitUnlessTheFirstOpenIsJudged()
    {
        var lim = Snap;
        Assert.Contains(
            "opened",
            FadeJudge.Judge(HoldThenLaterBlink(), 0f, lim, out _),
            StringComparison.Ordinal
        );
        lim.FirstOpen = true;
        Assert.Null(FadeJudge.Judge(HoldThenLaterBlink(), 0f, lim, out var note));
        Assert.Contains("first open at 0.30 s", note, StringComparison.Ordinal);
        // The view must still end open.
        Assert.Contains(
            "never opened",
            FadeJudge.Judge(HoldThenLaterBlink(endsClear: false), 0f, lim, out _),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void OpenTooLateAfterTheHoldOrTheBusyEndFails()
    {
        // Black 0.3 s, then the view stays black-ish at 0.5 for 1.5 s before clearing.
        var late = new FadeTrace();
        for (int i = 0; i < 300; i++)
        {
            float drawn =
                i < 27 ? 1f
                : i < 162 ? 0.5f
                : 0f;
            late.Sample(i / Hz, drawn, drawn, false, false);
        }
        Assert.Contains("opened", FadeJudge.Judge(late, 0f, Snap, out _), StringComparison.Ordinal);

        // The same open time measured from a busy end 1.6 s in passes.
        var busy = new FadeTrace();
        for (int i = 0; i < 300; i++)
        {
            float drawn =
                i < 27 ? 1f
                : i < 162 ? 0.5f
                : 0f;
            busy.Sample(i / Hz, drawn, drawn, busy: i < 144, false);
        }
        Assert.Null(FadeJudge.Judge(busy, 0f, Snap, out _));
    }

    [Fact]
    public void NoteUsesTheInvariantCulture()
    {
        var prior = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo(
                "de-DE"
            );
            FadeJudge.Judge(Hold(1, 30, 30), 0f, Snap, out var note);
            Assert.Contains("peak 1.00", note, StringComparison.Ordinal);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = prior;
        }
    }

    /// <summary>Black only 0.1 s from the trigger and clear, then another owner's 0.7 s blink 5 s later.</summary>
    private static FadeTrace ShortHoldThenLongBlink()
    {
        var t = new FadeTrace();
        for (int i = 0; i < 600; i++)
        {
            bool black = i < 9 || (i >= 450 && i < 513);
            float drawn = black ? 1f : 0f;
            t.Sample(i / Hz, drawn, drawn, false, false);
        }
        return t;
    }

    [Fact]
    public void FirstBlackIsTheFirstRunAndALaterLongerRunKeepsIt()
    {
        var t = ShortHoldThenLongBlink();
        TestUtil.Near(9 / Hz, t.FirstBlack);
        TestUtil.Near(1 / Hz, t.FirstHoldSlack);
        TestUtil.Near(63 / Hz, t.LongestBlack);
        // A trace still black on its first run runs to its last sample, as LongestBlack does.
        TestUtil.Near(59 / Hz, Hold(0, 60, 0).FirstBlack);
    }

    [Fact]
    public void WithTheFirstOpenTheHoldIsJudgedOnTheFirstRunNotALaterBlink()
    {
        var lim = Snap;
        lim.MinHold = 0.6f;
        lim.FirstOpen = true;
        var fail = FadeJudge.Judge(ShortHoldThenLongBlink(), 0f, lim, out var note);
        Assert.Contains("held black 0.10 s", fail, StringComparison.Ordinal);
        Assert.Contains("opened 0.50 s before the hold's end", fail, StringComparison.Ordinal);
        Assert.Contains("first hold 0.10 s", note, StringComparison.Ordinal);
        // Without FirstOpen the longest run still answers.
        lim.FirstOpen = false;
        Assert.DoesNotContain(
            "held black",
            FadeJudge.Judge(ShortHoldThenLongBlink(), 0f, lim, out _),
            StringComparison.Ordinal
        );
    }
}
