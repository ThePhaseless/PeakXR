using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using PeakXR.Core;

namespace PeakXR.XR;

/// <summary>
/// Shows the headset the last picture again while Unity is stuck: a scene activation or a shader compile holds Unity's
/// thread for up to 4 s, and a runtime without frames fades to its own space. It stands between Unity and the runtime's
/// frame calls and, when Unity is late, runs frames from its own thread with the layer Unity submitted last. It keeps
/// the next one begun, and Unity takes that over when it comes back.
/// No Unity types: the unit tests compile this file against a fake runtime. Struct layouts and constants: openxr.h.
/// </summary>
#pragma warning disable S6640 // the runtime's frame calls take pointers
static unsafe class FrameKeeper
{
    const int EndInfoType = 12; // XrStructureType
    const int WaitInfoType = 33;
    const int ProjectionType = 35;
    const int StateType = 44;
    const int BeginInfoType = 46;
    const int MaxViews = 4;
    const int IdleMs = 100;
    const double StallMs = 250;

    // Where Unity's frame stands.
    const int None = 0;
    const int Waited = 1;
    const int Begun = 2;
    const int Replaced = 3; // begun by Unity, ended by the thread

    [StructLayout(LayoutKind.Sequential)]
    internal struct Info
    {
        public int Type;
        public void* Next;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct State
    {
        public int Type;
        public void* Next;
        public long DisplayTime;
        public long Period;
        public int ShouldRender;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct View
    {
        public int Type;
        public void* Next;
        public fixed float Pose[7];
        public fixed float Fov[4];
        public ulong Swapchain;
        public fixed int Rect[4];
        public uint ArrayIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Projection
    {
        public int Type;
        public void* Next;
        public ulong Flags;
        public ulong Space;
        public uint ViewCount;
        public View* Views;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct EndInfo
    {
        public int Type;
        public void* Next;
        public long DisplayTime;
        public int BlendMode;
        public uint LayerCount;
        public Projection** Layers;
    }

    internal delegate int GetProc(ulong instance, IntPtr name, IntPtr* function);
    internal delegate int WaitFrame(ulong session, Info* info, State* state);
    internal delegate int BeginFrame(ulong session, Info* info);
    internal delegate int EndFrame(ulong session, EndInfo* info);
    internal delegate int ReleaseImage(ulong swapchain, Info* info);
    internal delegate int OnHandle(ulong handle);

    // Static: native code keeps the pointers for the life of the process.
    static readonly GetProc HookedGetProc = OnGetProc;
    static readonly WaitFrame HookedWait = OnWait;
    static readonly BeginFrame HookedBegin = OnBegin;
    static readonly EndFrame HookedEnd = OnEnd;
    static readonly ReleaseImage HookedRelease = OnRelease;
    static readonly OnHandle HookedEndSession = OnEndSession;
    static readonly OnHandle HookedDestroySession = OnDestroySession;
    static readonly OnHandle HookedDestroySwapchain = OnDestroySwapchain;
    static readonly OnHandle HookedDestroySpace = OnDestroySpace;

    static GetProc getProc;
    static WaitFrame wait;
    static BeginFrame begin;
    static EndFrame end;
    static ReleaseImage release;
    static OnHandle endSession;
    static OnHandle destroySession;
    static OnHandle destroySwapchain;
    static OnHandle destroySpace;

    /// <summary>Guards everything below. The thread holds it for its runtime calls, but not while it keeps a begun
    /// frame open for Unity (see <see cref="open"/>).</summary>
    static readonly object Gate = new();
    static readonly FrameWatch Watch = new();
    static Thread thread;

    /// <summary>Unity's calls waiting for the lock. The thread stands back while there are any: a lock is not fair, and
    /// without this the thread took it again and again and held Unity back for seconds.</summary>
    static int unityWaits;

    /// <summary>False before VR starts, and until it starts again once this class threw.</summary>
    static volatile bool on;
    static int frame;
    static bool havePicture;

    /// <summary>A layer shows the image released last, so from Unity's release to its end the kept poses belong to
    /// another picture.</summary>
    static bool releasing;

    /// <summary>0 once Unity ends the session.</summary>
    static ulong session;

    /// <summary>What the runtime said about the frame waited for last, Unity's or ours.</summary>
    static State current;

    /// <summary>The thread has begun a frame and not ended it. Unity gets that one when it comes, so a late picture never
    /// waits for a second frame.</summary>
    static bool open;
    static int blendMode;
    static Projection* layer;
    static View* views;

    static double lastShown;
    static double lastUnity;
    static double longest;
    static double measured;
    static int again;
    static bool refused;
    static string stall;
    static string failure;

    static double Now => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

    /// <summary>Unity's frames go through here and the picture is kept.</summary>
    public static bool Active => on;

    /// <summary>Puts this class before <paramref name="next"/>, the loader's xrGetInstanceProcAddr; each VR start calls
    /// it.</summary>
    public static IntPtr Hook(IntPtr next)
    {
        lock (Gate)
        {
            ForgetSession();
            getProc = Marshal.GetDelegateForFunctionPointer<GetProc>(next);
            if (thread == null)
            {
                layer = (Projection*)Marshal.AllocHGlobal(sizeof(Projection));
                views = (View*)Marshal.AllocHGlobal(sizeof(View) * MaxViews);
                thread = new Thread(Run)
                {
                    IsBackground = true,
                    Name = "PeakXR frame keeper",
                    Priority = ThreadPriority.AboveNormal,
                };
                thread.Start();
            }
            on = true;
        }
        return Marshal.GetFunctionPointerForDelegate(HookedGetProc);
    }

    /// <summary>One line about the last long stall, once; null when there is none. This and <see cref="Failure"/> are
    /// logged by the caller on the main thread, since log listeners may touch Unity.</summary>
    public static string Stall() => stall == null ? null : Interlocked.Exchange(ref stall, null);

    /// <summary>One line about what went wrong, once; null when nothing did.</summary>
    public static string Failure() =>
        failure == null ? null : Interlocked.Exchange(ref failure, null);

    public static void StartMeasure()
    {
        using (Turn.Take())
            measured = 0;
    }

    /// <summary>The longest time between two frames the runtime got since <see cref="StartMeasure"/> (ms).</summary>
    public static double LongestGap => Volatile.Read(ref measured);

    /// <summary>
    /// The lock, for one of Unity's calls. It waits as long as the runtime holds the thread's frame, with no way out:
    /// Unity unloads the runtime's code right after it destroys the session, under a thread that is still inside it.
    /// </summary>
    readonly struct Turn : IDisposable
    {
        public static Turn Take()
        {
            Interlocked.Increment(ref unityWaits);
            Monitor.Enter(Gate);
            Interlocked.Decrement(ref unityWaits);
            return default;
        }

        public void Dispose() => Monitor.Exit(Gate);
    }

    static int OnGetProc(ulong instance, IntPtr name, IntPtr* function)
    {
        int result = getProc(instance, name, function);
        try
        {
            if (result == 0)
                *function = Swap(Marshal.PtrToStringAnsi(name), *function);
        }
        catch (Exception e) // native code called this
        {
            TurnOff(e);
        }
        return result;
    }

    static IntPtr Swap(string name, IntPtr real)
    {
        IntPtr To<T>(ref T kept, T hook)
            where T : Delegate
        {
            kept = Marshal.GetDelegateForFunctionPointer<T>(real);
            return Marshal.GetFunctionPointerForDelegate(hook);
        }
        return name switch
        {
            "xrWaitFrame" => To(ref wait, HookedWait),
            "xrBeginFrame" => To(ref begin, HookedBegin),
            "xrEndFrame" => To(ref end, HookedEnd),
            "xrReleaseSwapchainImage" => To(ref release, HookedRelease),
            "xrEndSession" => To(ref endSession, HookedEndSession),
            "xrDestroySession" => To(ref destroySession, HookedDestroySession),
            "xrDestroySwapchain" => To(ref destroySwapchain, HookedDestroySwapchain),
            "xrDestroySpace" => To(ref destroySpace, HookedDestroySpace),
            _ => real,
        };
    }

    static int OnWait(ulong s, Info* info, State* state)
    {
        using (Turn.Take())
        {
            session = s;
            frame = Waited;
            if (open)
            {
                state->DisplayTime = current.DisplayTime;
                state->Period = current.Period;
                state->ShouldRender = current.ShouldRender;
                return 0;
            }
        }
        // Outside the lock: the thread does nothing while the frame is Waited, and Unity may end the session meanwhile.
        int result = wait(s, info, state);
        using (Turn.Take())
        {
            if (result < 0)
            {
                frame = None;
                havePicture = false; // Unity's next frame skips the wait: its begin could run beside ours
            }
            else
                current = *state;
        }
        return result;
    }

    static int OnBegin(ulong s, Info* info)
    {
        using (Turn.Take())
        {
            if (open)
            {
                open = false; // Unity's from here on
                Begin();
                return 0;
            }
        }
        int result = begin(s, info);
        if (result >= 0)
        {
            using (Turn.Take())
                Begin();
        }
        return result;

        static void Begin()
        {
            frame = Begun;
            Watch.Started(Now);
        }
    }

    static int OnRelease(ulong swapchain, Info* info)
    {
        using (Turn.Take())
            releasing = true;
        return release(swapchain, info);
    }

    static int OnEnd(ulong s, EndInfo* info)
    {
        using (Turn.Take())
        {
            var own = *info;
            int result = 0;
            if (frame == Replaced)
            {
                frame = None;
                if (session == 0)
                    return 0; // the thread ended this frame before Unity ended the session
                if (!open)
                    result = StartFrame();
                own.DisplayTime = current.DisplayTime;
                open = false;
            }
            if (result >= 0)
                result = end(s, &own);
            frame = None;
            releasing = false;
            try
            {
                havePicture = result >= 0 && session != 0 && Keep(info);
                if (result >= 0)
                    UnityShown();
            }
            catch (Exception e) // native code called this
            {
                TurnOff(e);
            }
            return result;
        }
    }

    static int OnEndSession(ulong s)
    {
        using (Turn.Take())
        {
            Close(visible: false);
            ForgetSession();
        }
        return endSession(s);
    }

    static int OnDestroySession(ulong s)
    {
        using (Turn.Take())
        {
            Close(visible: false);
            ForgetSession();
        }
        return destroySession(s);
    }

    static int OnDestroySwapchain(ulong swapchain)
    {
        using (Turn.Take())
            DropPicture(last: !releasing); // Unity's next frame brings a new one
        return destroySwapchain(swapchain);
    }

    static int OnDestroySpace(ulong space)
    {
        using (Turn.Take())
            DropPicture(last: !releasing);
        return destroySpace(space);
    }

    /// <param name="last">The picture is still good: the open frame shows it, or the headset would go blank until Unity
    /// comes back.</param>
    static void DropPicture(bool last)
    {
        havePicture = false;
        if (frame != Waited) // else Unity has taken it and is about to begin it
            Close(last && current.ShouldRender != 0);
    }

    /// <summary>Ends the thread's open frame: once the thread stops, its time would be long past when Unity comes for
    /// it.</summary>
    static void Close(bool visible)
    {
        if (open)
            ShowKept(visible);
        open = false;
    }

    /// <summary>With the times, or a headset that comes back after a break would count the break as one long gap.</summary>
    static void ForgetSession()
    {
        session = 0;
        havePicture = releasing = open = false;
        lastShown = lastUnity = longest = 0;
        again = 0;
        refused = false;
        Watch.Reset();
    }

    /// <summary>Copies the layer: Unity's own is on its stack. Extension structs (depth) are left out, their memory is
    /// Unity's too. False for anything but one projection layer.</summary>
    static bool Keep(EndInfo* info)
    {
        if (info->LayerCount != 1)
            return false;
        var from = *info->Layers;
        if (from->Type != ProjectionType || from->ViewCount > MaxViews)
            return false;
        *layer = *from;
        layer->Next = null;
        layer->Views = views;
        for (int i = 0; i < from->ViewCount; i++)
        {
            views[i] = from->Views[i];
            views[i].Next = null;
        }
        blendMode = info->BlendMode;
        return true;
    }

    /// <summary>Waits for and begins a frame of ours. Negative on failure.</summary>
    static int StartFrame()
    {
        var next = new State { Type = StateType };
        var waitInfo = new Info { Type = WaitInfoType };
        int result = wait(session, &waitInfo, &next);
        if (result < 0)
            return result;
        current = next;
        var beginInfo = new Info { Type = BeginInfoType };
        return begin(session, &beginInfo);
    }

    /// <summary>Ends the current frame with the kept picture.</summary>
    static int ShowKept(bool visible)
    {
        var projection = layer;
        var info = new EndInfo
        {
            Type = EndInfoType,
            DisplayTime = current.DisplayTime,
            BlendMode = blendMode,
            LayerCount = visible ? 1u : 0u,
            Layers = &projection,
        };
        return end(session, &info);
    }

#pragma warning disable S2190 // runs until the game quits
    static void Run()
    {
        while (true)
        {
            int sleep;
            lock (Gate)
            {
                try
                {
                    sleep = Step();
                }
                catch (Exception e)
                {
                    TurnOff(e);
                    sleep = IdleMs;
                }
            }
            if (sleep > 0)
                Thread.Sleep(sleep);
            else
                Thread.Yield();
        }
    }
#pragma warning restore S2190

    static void TurnOff(Exception e)
    {
        on = false;
        failure = "keeping the picture failed, off until VR starts again: " + e;
    }

    /// <summary>One turn of the thread; returns the ms to sleep outside the lock.</summary>
    static int Step()
    {
        if (!on || !havePicture)
            return IdleMs;
        if (Volatile.Read(ref unityWaits) > 0 || releasing || frame == Waited)
            return 1;
        double due = Watch.DueInMs(Now);
        if (due > 0)
            return (int)Math.Clamp(due, 1, IdleMs);
        int result = 0;
        bool show = open || frame == Begun;
        if (show)
        {
            result = ShowKept(current.ShouldRender != 0);
            if (result >= 0)
            {
                open = false;
                if (frame == Begun)
                    frame = Replaced;
                again++;
                Shown(Now);
            }
        }
        if (result >= 0)
        {
            result = StartFrame();
            open = result >= 0;
        }
        // Half a period before the next wait: Unity often comes within it and then finds the lock free.
        if (result >= 0)
            return show ? (int)Math.Clamp(current.Period / 2_000_000, 0, IdleMs) : 0;
        DropPicture(last: false);
        if (!refused)
        {
            refused = true; // once a session, not once a late frame
            failure = $"the runtime refused a repeated picture (XrResult {result})";
        }
        return IdleMs;
    }

    static void Shown(double now)
    {
        if (lastShown > 0)
        {
            measured = Math.Max(measured, now - lastShown);
            longest = Math.Max(longest, now - lastShown);
        }
        lastShown = now;
    }

    static void UnityShown()
    {
        double now = Now;
        Shown(now);
        Watch.Submitted(now);
        if (again > 0 && now - lastUnity > StallMs)
            stall =
                $"the game stood still for {now - lastUnity:0} ms; the headset got {again} more pictures, longest gap {longest:0} ms";
        lastUnity = now;
        again = 0;
        longest = 0;
    }
}
#pragma warning restore S6640
