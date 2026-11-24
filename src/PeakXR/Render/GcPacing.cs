using System;
using System.Diagnostics;
using PeakXR.Core;
using PeakXR.UI.Common;
using PeakXR.UI.RunFlow;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;
using UnityEngine.Scripting;

namespace PeakXR.Render;

/// <summary>
/// Applies <see cref="GcPacer"/> once a frame: with <c>Render.GCBudgetMB</c> set, the collector is switched off in VR
/// and run by hand at a hidden moment or at the ceiling. Through every scene load and segment activation the game's
/// collector runs: a loading screen, a Photon scene load without one (a guest following the host), a synchronous
/// scene load (<see cref="RenderPatches.GcSceneLoad"/>) and a campfire segment swap
/// (<see cref="RenderPatches.GcSegmentActivate"/>) allocate far more than any ceiling within a few frames. Anything
/// else, flat play included, hands the collector back to the game, and so does any error here.
/// <para>Off, not <see cref="GarbageCollector.Mode.Manual"/>: in manual mode the collector still runs whenever the
/// heap it has reserved is full instead of growing it (4 collections in 660 s with a 512 MB ceiling that was never
/// reached, one every 160 MB, the room in the game's 272 MB heap; #6).</para>
/// </summary>
internal static class GcPacing
{
    private const double Mb = 1024.0 * 1024.0;

    private static bool holding;
    private static bool stopped;
    private static long heapAfter;
    private static int collections;
    private static bool loading;
    private static string planFrom;
    private static GcPlan plan;

    /// <summary>The collector's mode before pacing took it over, put back by <see cref="Restore"/>.</summary>
    private static GarbageCollector.Mode before;

    /// <summary>What the collector is on for while pacing holds, or null; with the heap and collection count then.</summary>
    private static string releasedFor;
    private static long releaseHeap;
    private static int releaseCount;

    /// <summary>The frame of the last <see cref="Release"/>: the collector stays on through it and the next one, which
    /// a synchronous scene load completes in.</summary>
    private static int releaseFrame = -10;

    public static void Tick()
    {
        if (stopped)
            return;
        try
        {
            Pace();
        }
#pragma warning disable CA1031 // Any failure hands the collector back rather than leaving it off.
        catch (Exception e)
#pragma warning restore CA1031
        {
            Stop($"{e.GetType().Name}: {e.Message}");
        }
    }

    private static void Pace()
    {
        string setting = RenderFixesFeature.GcBudgetMb.Value;
        if (!ReferenceEquals(setting, planFrom))
        {
            planFrom = setting;
            var was = plan;
            plan = GcPacer.Plan(
                setting,
                SystemInfo.systemMemorySize,
                GarbageCollector.isIncremental
            );
            if (holding && plan != was && plan.CeilingMb > 0)
                LogPlan();
            else if (plan.Auto && plan.CeilingMb <= 0)
                Plugin.Log.LogInfo(
                    $"[render.fixes] GC not paced (Auto): {(GarbageCollector.isIncremental ? "the game runs the incremental collector" : $"{SystemInfo.systemMemorySize} MB of memory")}"
                );
        }
        if (plan.CeilingMb <= 0 && !holding)
            return;
        long heap = GC.GetTotalMemory(false);
        // PUN's AutomaticallySyncScene load on a guest has no loading screen (GameOverHandler.cs:30, :39, :49).
        float photon = PhotonNetwork.LevelLoadingProgress;
        bool photonLoading = photon > 0f && photon < 1f;
        bool nowLoading = LoadingScreenHandler.loading || photonLoading;
        string hidden = nowLoading || loading ? "loading screen" : HiddenMoment();
        int count = GC.CollectionCount(0);
        if (!holding)
        {
            // Count from now, or the whole heap would read as growth.
            heapAfter = heap;
            collections = count;
        }
        // The game's collector ran (a scene load), or anything else did: count from there.
        else if (count != collections || heap < heapAfter)
        {
            collections = count;
            heapAfter = heap;
        }
        var step = GcPacer.Step(
            VRSession.Active,
            plan,
            heap,
            heapAfter,
            hidden != null,
            nowLoading,
            loading
        );
        loading = nowLoading;
        if (step == GcStep.Game)
        {
            Restore();
            return;
        }
        if (!holding)
        {
            holding = true;
            before = GarbageCollector.GCMode;
            LogPlan();
        }
        if (step == GcStep.Loading)
            Enable(LoadingScreenHandler.loading ? "a loading screen" : "a Photon scene load");
        else if (Time.frameCount - releaseFrame > 1)
            Hold(heap, count);
        if (step is not (GcStep.CollectHidden or GcStep.CollectCeiling))
            return;
        long start = Stopwatch.GetTimestamp();
        var mode = GarbageCollector.GCMode;
        // GC.Collect does nothing while the collector is off.
        GarbageCollector.GCMode = GarbageCollector.Mode.Enabled;
#pragma warning disable S1215 // This is the only collection there is.
        GC.Collect();
#pragma warning restore S1215
        GarbageCollector.GCMode = mode;
        double ms = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
        heapAfter = GC.GetTotalMemory(false);
        collections = GC.CollectionCount(0);
        // The held-again line counts the game's collections only.
        releaseCount += collections - count;
        Plugin.Log.LogInfo(
            FormattableString.Invariant(
                $"[render.fixes] GC: collected {(step == GcStep.CollectHidden ? $"at a hidden moment ({hidden})" : $"at the {plan.CeilingMb} MB ceiling, in view")} in {ms:0} ms, heap {heap / Mb:0} -> {heapAfter / Mb:0} MB"
            )
        );
    }

    /// <summary>The game's collector runs through what is starting now (a scene load, a segment activation), until
    /// the frame after this one: a Harmony prefix calls this, and the next <see cref="Tick"/> but one holds it again.</summary>
    internal static void Release(string why)
    {
        if (!holding || stopped)
            return;
        releaseFrame = Time.frameCount;
        Enable(why);
    }

    private static void Enable(string why)
    {
        if (GarbageCollector.GCMode == GarbageCollector.Mode.Enabled)
            return;
        GarbageCollector.GCMode = GarbageCollector.Mode.Enabled;
        releasedFor = why;
        releaseHeap = GC.GetTotalMemory(false);
        releaseCount = GC.CollectionCount(0);
        Plugin.Log.LogInfo(
            FormattableString.Invariant(
                $"[render.fixes] GC: collector on for {why}, heap {releaseHeap / Mb:0} MB"
            )
        );
    }

    private static void Hold(long heap, int count)
    {
        if (GarbageCollector.GCMode != GarbageCollector.Mode.Disabled)
            GarbageCollector.GCMode = GarbageCollector.Mode.Disabled;
        if (releasedFor == null)
            return;
        Plugin.Log.LogInfo(
            FormattableString.Invariant(
                $"[render.fixes] GC: collector held again after {releasedFor}: {count - releaseCount} collections by the game, heap {releaseHeap / Mb:0} -> {heap / Mb:0} MB, Mono heap {UnityEngine.Profiling.Profiler.GetMonoHeapSizeLong() / Mb:0} MB"
            )
        );
        releasedFor = null;
    }

    /// <summary>What hides a stalled frame now, or null: named for the log.</summary>
    private static string HiddenMoment()
    {
        if (FadeView.Alpha >= 0.99f)
            return "black screen";
        // No character: the title menu, or between scenes.
        if (Character.localCharacter == null)
            return "no level";
        // The pause menu or a window that takes the input (GUIManager.UpdateWindowStatus, GUIManager.cs:420).
        var gui = GUIManager.instance;
        if (gui != null && gui.windowBlockingInput)
            return "menu";
        return RunFlowRuntime.CinemaShowing ? "cutscene" : null;
    }

    private static void LogPlan() =>
        Plugin.Log.LogInfo(
            $"[render.fixes] GC paced ({(plan.Auto ? $"Auto, {SystemInfo.systemMemorySize} MB of memory" : "fixed")}): collections wait for a hidden moment with {plan.HiddenMb} MB allocated (a black screen, a menu, a cutscene), for the end of a scene load, or for {plan.CeilingMb} MB"
        );

    /// <summary>Pacing ends for this run with one warning, and the collector gets back the mode pacing found.</summary>
    internal static void Stop(string why)
    {
        if (stopped)
            return;
        stopped = true;
        Plugin.Log.LogWarning(
            $"[render.fixes] GC pacing stopped for this run: {why}; the game's collector runs by itself"
        );
        Restore();
    }

    /// <summary>The collector gets back the mode pacing found.</summary>
    public static void Restore()
    {
        if (!holding)
            return;
        holding = false;
        loading = false;
        releasedFor = null;
        GarbageCollector.GCMode = before;
        Plugin.Log.LogInfo("[render.fixes] GC pacing off: the game's collector runs by itself");
    }
}
