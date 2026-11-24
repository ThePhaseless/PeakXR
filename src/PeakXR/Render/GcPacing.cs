using System;
using PeakXR.Core;
using PeakXR.UI.Common;
using PeakXR.VR;
using UnityEngine.Scripting;

namespace PeakXR.Render;

/// <summary>
/// Applies <see cref="GcPacer"/> once a frame: with <c>Render.GCBudgetMB</c> set, the collector is switched to manual
/// in VR and run when the budget is used up or the screen is black. Anything else, flat play included, hands the
/// collector back to the game.
/// </summary>
internal static class GcPacing
{
    private static bool holding;
    private static long heapAfter;

    /// <summary>The collector's mode before pacing took it over, put back by <see cref="Restore"/>.</summary>
    private static GarbageCollector.Mode before;

    public static void Tick()
    {
        int budget = RenderFixesFeature.GcBudgetMb.Value;
        if (budget <= 0 && !holding)
            return;
        long heap = GC.GetTotalMemory(false);
        var step = GcPacer.Step(VRSession.Active, budget, heap, heapAfter, FadeView.Alpha >= 0.99f);
        if (step == GcStep.Auto)
        {
            Restore();
            return;
        }
        if (!holding)
        {
            holding = true;
            heapAfter = heap;
            before = GarbageCollector.GCMode;
            GarbageCollector.GCMode = GarbageCollector.Mode.Manual;
            int used = GcPacer.Budget(budget);
            Plugin.Log.LogInfo(
                $"[render.fixes] GC paced: collections held until {used} MB are allocated or the screen is black"
                    + (
                        used != budget
                            ? $" (Render.GCBudgetMB {budget} raised to the {used} MB minimum)"
                            : ""
                    )
            );
            return;
        }
        // Unity still collects by itself in manual mode (Resources.UnloadUnusedAssets on a scene load; the game never
        // calls GC.Collect): count from the lower heap.
        if (heap < heapAfter)
            heapAfter = heap;
        if (step == GcStep.Collect)
        {
#pragma warning disable S1215 // The point of manual mode: this is the only collection there is.
            GC.Collect();
#pragma warning restore S1215
            heapAfter = GC.GetTotalMemory(false);
        }
    }

    /// <summary>The collector gets back the mode pacing found.</summary>
    public static void Restore()
    {
        if (!holding)
            return;
        holding = false;
        GarbageCollector.GCMode = before;
        Plugin.Log.LogInfo("[render.fixes] GC pacing off: the game's collector runs by itself");
    }
}
