using System;

namespace PeakXR.Core;

/// <summary>What <see cref="GcPacer"/> wants done this frame.</summary>
public enum GcStep
{
    /// <summary>The game's collector runs by itself, as without the mod.</summary>
    Auto,

    /// <summary>Automatic collections stay off.</summary>
    Hold,

    /// <summary>Collect now, then hold.</summary>
    Collect,
}

/// <summary>
/// When the managed heap is collected in VR. The game runs without incremental collection, so every collection is one
/// stalled frame (94 to 146 ms on the test rig, about once every 50 s while standing still, #6). With a budget set,
/// automatic collections are held off until that much has been allocated since the last one, and one is taken early
/// whenever the screen is dark anyway (a fade, a scene load). The stall is as long, since it scales with what is
/// alive, not with the garbage; there are just fewer of them, at the price of a heap that is larger by the budget.
/// </summary>
public static class GcPacer
{
    /// <summary>Share of the budget that must be garbage before a dark screen is used for a collection.</summary>
    public const int DarkShare = 8;

    /// <summary>Smallest budget used: the game's collector already runs about every 100 MB, so a smaller budget would
    /// collect more often than without the mod, not less.</summary>
    public const int MinBudgetMb = 128;

    /// <summary>The budget in effect for a <c>Render.GCBudgetMB</c> setting: 0 (off), or at least
    /// <see cref="MinBudgetMb"/>.</summary>
    public static int Budget(int budgetMb) => budgetMb <= 0 ? 0 : Math.Max(budgetMb, MinBudgetMb);

    /// <param name="vrActive">VR is rendering: flat play keeps the game's collector.</param>
    /// <param name="budgetMb">Megabytes allocated between collections; 0 or less turns the pacing off, and less than
    /// <see cref="MinBudgetMb"/> counts as that.</param>
    /// <param name="heapBytes">The managed heap in use now.</param>
    /// <param name="heapAfterCollect">The managed heap in use right after the last paced collection.</param>
    /// <param name="dark">Nothing is visible this frame.</param>
    public static GcStep Step(
        bool vrActive,
        int budgetMb,
        long heapBytes,
        long heapAfterCollect,
        bool dark
    )
    {
        if (!vrActive || budgetMb <= 0)
            return GcStep.Auto;
        long budget = Budget(budgetMb) * 1024L * 1024L;
        long grown = heapBytes - heapAfterCollect;
        return grown >= (dark ? budget / DarkShare : budget) ? GcStep.Collect : GcStep.Hold;
    }
}
