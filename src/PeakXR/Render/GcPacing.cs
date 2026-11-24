using System;
using System.Diagnostics;
using PeakXR.Core;
using PeakXR.UI.Common;
using PeakXR.UI.RunFlow;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Scripting;

namespace PeakXR.Render;

/// <summary>
/// Applies <see cref="GcPacer"/> once a frame: with <c>Render.GCBudgetMB</c> set, the collector is switched off in VR
/// and run by hand at a hidden moment or at the ceiling; through a loading screen the game's collector runs.
/// Anything else, flat play included, hands the collector back to the game.
/// <para>Off, not <see cref="GarbageCollector.Mode.Manual"/>: in manual mode the collector still runs whenever the
/// heap it has reserved is full instead of growing it (4 collections in 660 s with a 512 MB ceiling that was never
/// reached, one every 160 MB, the room in the game's 272 MB heap; #6).</para>
/// </summary>
internal static class GcPacing
{
    private const double Mb = 1024.0 * 1024.0;

    private static bool holding;
    private static long heapAfter;
    private static int collections;
    private static bool loading;
    private static string planFrom;
    private static GcPlan plan;

    /// <summary>The collector's mode before pacing took it over, put back by <see cref="Restore"/>.</summary>
    private static GarbageCollector.Mode before;

    public static void Tick()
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
        bool nowLoading = LoadingScreenHandler.loading;
        string hidden = nowLoading || loading ? "loading screen" : HiddenMoment();
        int count = GC.CollectionCount(0);
        // The game's collector ran (a loading screen), or anything else did: count from there.
        if (holding && (count != collections || heap < heapAfter))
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
            heapAfter = heap;
            collections = count;
            before = GarbageCollector.GCMode;
            LogPlan();
        }
        var mode =
            step == GcStep.Loading ? GarbageCollector.Mode.Enabled : GarbageCollector.Mode.Disabled;
        if (GarbageCollector.GCMode != mode)
            GarbageCollector.GCMode = mode;
        if (step is not (GcStep.CollectHidden or GcStep.CollectCeiling))
            return;
        long start = Stopwatch.GetTimestamp();
        // GC.Collect does nothing while the collector is off.
        GarbageCollector.GCMode = GarbageCollector.Mode.Enabled;
#pragma warning disable S1215 // This is the only collection there is.
        GC.Collect();
#pragma warning restore S1215
        GarbageCollector.GCMode = GarbageCollector.Mode.Disabled;
        double ms = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
        heapAfter = GC.GetTotalMemory(false);
        collections = GC.CollectionCount(0);
        Plugin.Log.LogInfo(
            FormattableString.Invariant(
                $"[render.fixes] GC: collected {(step == GcStep.CollectHidden ? $"at a hidden moment ({hidden})" : $"at the {plan.CeilingMb} MB ceiling, in view")} in {ms:0} ms, heap {heap / Mb:0} -> {heapAfter / Mb:0} MB"
            )
        );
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
            $"[render.fixes] GC paced ({(plan.Auto ? $"Auto, {SystemInfo.systemMemorySize} MB of memory" : "fixed")}): collections wait for a hidden moment with {plan.HiddenMb} MB allocated (a black screen, a menu, a cutscene), for the end of a loading screen, or for {plan.CeilingMb} MB"
        );

    /// <summary>The collector gets back the mode pacing found.</summary>
    public static void Restore()
    {
        if (!holding)
            return;
        holding = false;
        loading = false;
        GarbageCollector.GCMode = before;
        Plugin.Log.LogInfo("[render.fixes] GC pacing off: the game's collector runs by itself");
    }
}
