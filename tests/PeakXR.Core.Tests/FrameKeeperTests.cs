using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using PeakXR.XR;

namespace PeakXR.Core.Tests;

/// <summary>The test thread plays Unity's render thread, the class below it a runtime that checks the rules of the
/// OpenXR frame calls.</summary>
#pragma warning disable S2925 // a stall is what is tested: the time has to pass
#pragma warning disable S6640 // the runtime's calls take pointers
public sealed unsafe class FrameKeeperTests : IDisposable
{
    const ulong Session = 7;
    const int NotRunning = -16;
    const int Lost = -17;
    const int OrderInvalid = -37;

    readonly List<Delegate> keep = [];
    readonly Dictionary<string, IntPtr> runtime = [];
    readonly Lock gate = new();
    readonly List<(long Time, uint Layers, float Pose, int Image)> shown = [];
    readonly List<string> wrong = [];
    readonly ManualResetEventSlim held = new(true);
    readonly FrameKeeper.GetProc getProc;
    readonly FrameKeeper.WaitFrame wait;
    readonly FrameKeeper.BeginFrame begin;
    readonly FrameKeeper.EndFrame end;
    readonly FrameKeeper.ReleaseImage release;

    volatile bool running = true;
    volatile bool visible = true;
    volatile int failWait;
    volatile int periodMs; // 0: a wait takes 5 ms; else it returns at the next display period, at once when that is past
    long period;
    int waiting; // threads inside xrWaitFrame
    int waited; // frames waited for and not begun
    bool begun;
    long time = 1000;
    int image;
    int torn; // teardown calls that reached the runtime

    public FrameKeeperTests()
    {
        Provide<FrameKeeper.WaitFrame>("xrWaitFrame", RuntimeWait);
        Provide<FrameKeeper.BeginFrame>("xrBeginFrame", RuntimeBegin);
        Provide<FrameKeeper.EndFrame>("xrEndFrame", RuntimeEnd);
        Provide<FrameKeeper.ReleaseImage>(
            "xrReleaseSwapchainImage",
            (_, _) =>
            {
                lock (gate)
                    image++;
                return 0;
            }
        );
        foreach (
            var name in new[]
            {
                "xrEndSession",
                "xrDestroySession",
                "xrDestroySwapchain",
                "xrDestroySpace",
            }
        )
            Provide<FrameKeeper.OnHandle>(name, _ => RuntimeTearDown(name));

        getProc = Get;
        Hook();
        wait = Hooked<FrameKeeper.WaitFrame>("xrWaitFrame");
        begin = Hooked<FrameKeeper.BeginFrame>("xrBeginFrame");
        end = Hooked<FrameKeeper.EndFrame>("xrEndFrame");
        release = Hooked<FrameKeeper.ReleaseImage>("xrReleaseSwapchainImage");
        FrameKeeper.Stall();
        FrameKeeper.Failure();
        Play(60);
        FrameKeeper.StartMeasure();
    }

    public void Dispose()
    {
        held.Set();
        TearDown("xrEndSession");
        held.Dispose();
        Assert.Empty(wrong);
    }

    void Provide<T>(string name, T function)
        where T : Delegate
    {
        keep.Add(function);
        runtime[name] = Marshal.GetFunctionPointerForDelegate(function);
    }

    int Get(ulong instance, IntPtr name, IntPtr* function)
    {
        *function = runtime[Marshal.PtrToStringAnsi(name)];
        return 0;
    }

    IntPtr hooked;

    void Hook() => hooked = FrameKeeper.Hook(Marshal.GetFunctionPointerForDelegate(getProc));

    T Hooked<T>(string name)
        where T : Delegate
    {
        var text = Marshal.StringToHGlobalAnsi(name);
        IntPtr function;
        Assert.Equal(
            0,
            Marshal.GetDelegateForFunctionPointer<FrameKeeper.GetProc>(hooked)(1, text, &function)
        );
        Marshal.FreeHGlobal(text);
        return Marshal.GetDelegateForFunctionPointer<T>(function);
    }

    static double Now => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

    static void SleepUntil(double at)
    {
        while (Now < at)
            Thread.Sleep(1);
    }

    // ---- the runtime

    int RuntimeWait(ulong session, FrameKeeper.Info* info, FrameKeeper.State* state)
    {
        lock (gate)
        {
            if (!running)
                return NotRunning;
            if (failWait != 0)
                return failWait;
            if (waiting++ > 0)
                wrong.Add("two waits at once");
            if (waited > 0)
                wrong.Add("a wait while the last one was never begun");
        }
        if (periodMs == 0)
            Thread.Sleep(5);
        else
        {
            period = Math.Max(period + 1, (long)(Now / periodMs));
            SleepUntil(period * periodMs);
        }
        held.Wait();
        lock (gate)
        {
            waiting--;
            if (!running)
                return NotRunning;
            waited++;
            state->DisplayTime = ++time;
            state->Period = periodMs * 1_000_000L;
            state->ShouldRender = visible ? 1 : 0;
            return 0;
        }
    }

    int RuntimeBegin(ulong session, FrameKeeper.Info* info)
    {
        lock (gate)
        {
            if (!running || waited == 0 || begun)
            {
                wrong.Add($"begin: running {running}, waited {waited}, begun {begun}");
                return OrderInvalid;
            }
            waited--;
            begun = true;
            return 0;
        }
    }

    int RuntimeEnd(ulong session, FrameKeeper.EndInfo* info)
    {
        lock (gate)
        {
            if (!running || !begun)
            {
                wrong.Add($"end: running {running}, begun {begun}");
                return OrderInvalid;
            }
            begun = false;
            float pose = info->LayerCount > 0 ? (*info->Layers)->Views[0].Pose[0] : 0;
            shown.Add((info->DisplayTime, info->LayerCount, pose, image));
            return 0;
        }
    }

    int RuntimeTearDown(string name)
    {
        lock (gate)
        {
            if (waiting > 0)
                wrong.Add(name + " beside a wait");
            torn++;
            if (name is "xrEndSession" or "xrDestroySession")
            {
                running = begun = false;
                waited = 0;
            }
            return 0;
        }
    }

    // ---- Unity

    long StartUnityFrame()
    {
        var state = new FrameKeeper.State();
        Assert.Equal(0, wait(Session, null, &state));
        Assert.Equal(0, begin(Session, null));
        return state.DisplayTime;
    }

    int EndUnityFrame(long displayTime, int pauseMs = 0)
    {
        release(1, null);
        if (pauseMs > 0)
            Thread.Sleep(pauseMs);
        var views = stackalloc FrameKeeper.View[2];
        views[0] = views[1] = default;
        lock (gate)
            views[0].Pose[0] = image;
        var layer = new FrameKeeper.Projection
        {
            Type = 35,
            ViewCount = 2,
            Views = views,
        };
        var layers = &layer;
        var info = new FrameKeeper.EndInfo
        {
            Type = 12,
            DisplayTime = displayTime,
            LayerCount = 1,
            Layers = &layers,
        };
        return end(Session, &info);
    }

    void Play(int frames)
    {
        for (int i = 0; i < frames; i++)
            Assert.Equal(0, EndUnityFrame(StartUnityFrame()));
    }

    void TearDown(string name) => Assert.Equal(0, Hooked<FrameKeeper.OnHandle>(name)(Session));

    int Shown()
    {
        lock (gate)
            return shown.Count;
    }

    uint LastLayers()
    {
        lock (gate)
            return shown[^1].Layers;
    }

    void EveryPictureHasItsOwnPose()
    {
        lock (gate)
            Assert.All(shown, s => Assert.True(s.Layers == 0 || s.Pose == s.Image, s.ToString()));
    }

    // ---- tests

    [Fact]
    public void AStallBetweenFrames_ShowsTheLastPictureAgain()
    {
        Thread.Sleep(1000);
        Play(5);
        Assert.InRange(Shown(), 60 + 5 + 30, int.MaxValue);
        Assert.InRange(FrameKeeper.LongestGap, 5, 500);
        Assert.StartsWith(
            "the game stood still for",
            FrameKeeper.Stall(),
            StringComparison.Ordinal
        );
        Assert.Null(FrameKeeper.Stall());
        Assert.Null(FrameKeeper.Failure());
        EveryPictureHasItsOwnPose();
    }

    [Fact]
    public void AStallInsideAFrame_KeepsPoseAndImageTogether()
    {
        for (int i = 0; i < 10; i++)
        {
            Play(20);
            long asked = StartUnityFrame();
            Thread.Sleep(150);
            Assert.Equal(0, EndUnityFrame(asked, pauseMs: 30));
            lock (gate)
                Assert.True(shown[^1].Time > asked, "the frame was not replaced");
        }
        EveryPictureHasItsOwnPose();
    }

    /// <summary>Without the keeper these calls return at once: the runtime's next period is past. A repeated picture uses
    /// one period up, and Unity must not wait for more than that one.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AShortHitch_CostsUnityAtMostOnePeriod(bool insideAFrame)
    {
        periodMs = 20;
        var delays = new List<double>();
        for (int i = 0; i < 24; i++)
        {
            for (int j = 0; j < (i == 0 ? 60 : 10); j++)
            {
                long steady = StartUnityFrame();
                Thread.Sleep(8);
                Assert.Equal(0, EndUnityFrame(steady));
            }
            int hitch = 42 + i % 6 * 4;
            long asked = 0;
            if (insideAFrame)
                asked = StartUnityFrame();
            Thread.Sleep(hitch);
            double from = Now;
            if (!insideAFrame)
                asked = StartUnityFrame();
            else
                Assert.Equal(0, EndUnityFrame(asked));
            delays.Add(Now - from);
            if (!insideAFrame)
                Assert.Equal(0, EndUnityFrame(asked));
        }
        delays.Sort();
        // Not the worst one: a busy machine delays a few.
        Assert.True(delays[delays.Count * 3 / 4] < periodMs + 4, string.Join(" ", delays));
        EveryPictureHasItsOwnPose();
    }

    [Fact]
    public void AHiddenSession_GetsFramesWithoutLayers()
    {
        visible = false;
        Assert.True(SpinWait.SpinUntil(() => LastLayers() == 0, 5000));
    }

    [Fact]
    public void AnEndedSession_GetsNothingMore_AndTheBreakIsNoGap()
    {
        Thread.Sleep(100);
        TearDown("xrEndSession");
        int before = Shown();
        Thread.Sleep(1000);
        Assert.Equal(before, Shown());
        running = true;
        Play(10);
        Assert.InRange(FrameKeeper.LongestGap, 0, 500);
        Assert.Null(FrameKeeper.Stall());
        Assert.Null(FrameKeeper.Failure());
    }

    [Fact]
    public void ASessionThatEndsInsideAReplacedFrame_LeavesNothingToEnd()
    {
        long asked = StartUnityFrame();
        Thread.Sleep(150);
        TearDown("xrEndSession");
        int before = Shown();
        Assert.Equal(0, EndUnityFrame(asked));
        Assert.Equal(before, Shown());
    }

    [Fact]
    public void ADestroyedSwapchain_IsNotShownAgain()
    {
        TearDown("xrDestroySwapchain");
        int before = Shown();
        Thread.Sleep(200);
        Assert.Equal(before, Shown());
        Play(5);
    }

    /// <summary>The image the runtime shows is no longer the one the kept poses belong to once Unity released the
    /// next.</summary>
    [Theory]
    [InlineData("xrDestroySwapchain", false, 1u)]
    [InlineData("xrDestroySpace", false, 1u)]
    [InlineData("xrDestroySwapchain", true, 0u)]
    public void APictureDroppedInAStall_IsShownOnceMore_UnlessUnityReleasedTheNextImage(
        string name,
        bool released,
        uint layers
    )
    {
        long asked = StartUnityFrame();
        Thread.Sleep(150);
        if (released)
            release(1, null);
        TearDown(name);
        lock (gate)
            Assert.False(begun, "the open frame was not ended");
        Assert.Equal(layers, LastLayers());
        Assert.Equal(0, EndUnityFrame(asked));
        EveryPictureHasItsOwnPose();
    }

    [Fact]
    public void AFrameUnityHasTaken_StaysOpenWhenAPictureIsDropped()
    {
        Thread.Sleep(150);
        var state = new FrameKeeper.State();
        Assert.Equal(0, wait(Session, null, &state));
        TearDown("xrDestroySpace");
        Assert.Equal(0, begin(Session, null));
        Assert.Equal(0, EndUnityFrame(state.DisplayTime));
        Play(5);
    }

    [Fact]
    public void AFailedWait_ReachesUnity_AndLeavesTheNextFrameAlone()
    {
        long asked = StartUnityFrame();
        Thread.Sleep(150);
        failWait = Lost;
        string failure = null;
        Assert.True(SpinWait.SpinUntil(() => (failure = FrameKeeper.Failure()) != null, 5000));
        Assert.Contains("-17", failure, StringComparison.Ordinal);
        Assert.Equal(Lost, EndUnityFrame(asked));
        failWait = 0;
        Play(5);
    }

    [Fact]
    public void AFailedWaitOfUnity_DropsThePicture()
    {
        failWait = Lost;
        var state = new FrameKeeper.State();
        int result;
        while ((result = wait(Session, null, &state)) == 0) // a frame the thread had open, if the machine was slow
        {
            Assert.Equal(0, begin(Session, null));
            EndUnityFrame(state.DisplayTime);
        }
        Assert.Equal(Lost, result);
        failWait = 0;
        int before = Shown();
        Thread.Sleep(200);
        Assert.Equal(before, Shown());
        Play(5);
    }

    /// <summary>Unity unloads the runtime's code right after xrDestroySession: no thread may be inside it by then.</summary>
    [Theory]
    [InlineData("xrEndSession")]
    [InlineData("xrDestroySession")]
    [InlineData("xrDestroySwapchain")]
    [InlineData("xrDestroySpace")]
    public void ATeardownCall_ReachesTheRuntimeOnlyOnceTheThreadIsOutOfIt(string name)
    {
        held.Reset();
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref waiting) > 0, 5000));
        var teardown = new Thread(() => TearDown(name)) { IsBackground = true };
        teardown.Start();
        Thread.Sleep(1500);
        Assert.Equal(0, Volatile.Read(ref torn));
        held.Set();
        Assert.True(teardown.Join(5000));
        int before = Shown();
        Thread.Sleep(200);
        Assert.Equal(before, Shown());

        // The headset comes back: on the same session after xrEndSession, through a new start after xrDestroySession.
        running = true;
        if (name == "xrDestroySession")
            Hook();
        Assert.True(FrameKeeper.Active);
        Play(10);
        Thread.Sleep(300);
        Assert.InRange(Shown(), before + 10 + 5, int.MaxValue);
    }
}
#pragma warning restore S6640
#pragma warning restore S2925
