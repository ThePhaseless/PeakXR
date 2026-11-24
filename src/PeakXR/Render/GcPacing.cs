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
            GarbageCollector.GCMode = GarbageCollector.Mode.Manual;
            Plugin.Log.LogInfo(
                $"[render.fixes] GC paced: collections held until {budget} MB are allocated or the screen is black"
            );
            return;
        }
        // The game's own GC.Collect calls still run in manual mode: count from the lower heap.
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

    /// <summary>The game's collector runs by itself again.</summary>
    public static void Restore()
    {
        if (!holding)
            return;
        holding = false;
        GarbageCollector.GCMode = GarbageCollector.Mode.Enabled;
        Plugin.Log.LogInfo("[render.fixes] GC pacing off: the game's collector runs by itself");
    }
}
