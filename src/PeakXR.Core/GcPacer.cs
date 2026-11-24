using System;
using System.Globalization;

namespace PeakXR.Core;

/// <summary>What <see cref="GcPacer"/> wants done this frame.</summary>
public enum GcStep
{
    /// <summary>The game's collector runs by itself, as without the mod.</summary>
    Game,

    /// <summary>Automatic collections stay off.</summary>
    Hold,

    /// <summary>A loading screen: the game's collector runs until it ends, and pacing goes on after it.</summary>
    Loading,

    /// <summary>Collect now, while nobody can see the stall, then hold.</summary>
    CollectHidden,

    /// <summary>Collect now, in plain view: the ceiling is reached. Then hold.</summary>
    CollectCeiling,
}

/// <summary>A <c>Render.GCBudgetMB</c> setting, read for this machine.</summary>
/// <param name="Auto">The setting is <c>Auto</c>: the ceiling comes from the machine's memory.</param>
/// <param name="CeilingMb">Megabytes allocated since the last collection at which one is forced; 0 leaves the game's
/// collector alone.</param>
/// <param name="HiddenMb">Megabytes allocated since the last collection from which a hidden moment is used for
/// one.</param>
public readonly record struct GcPlan(bool Auto, int CeilingMb, int HiddenMb);

/// <summary>
/// When the managed heap is collected in VR. The game runs without incremental collection, so every collection is one
/// stalled frame (94 to 146 ms on the test rig, about once every 50 s while standing still, #6). With a plan, automatic
/// collections are held off: one is taken whenever nobody can see the stall (a black screen, a loading screen, a
/// menu) and enough has been allocated to be worth it, and one is forced at the ceiling. The stall is as long, since
/// it scales with what is alive, not with the garbage; fewer of them are seen, at the price of a heap that is larger
/// by up to the ceiling.
/// </summary>
public static class GcPacer
{
    /// <summary>Share of a fixed budget that must be garbage before a hidden moment is used for a collection.</summary>
    public const int HiddenShare = 8;

    /// <summary>Megabytes of garbage from which a hidden moment is used, at the least: about what the game's own
    /// collector waits for (8 collections in 300 s at 0.85 MB/s on the test rig, #6), so hidden collections never
    /// come more often than the game's.</summary>
    public const int GameIntervalMb = 32;

    /// <summary>Smallest fixed budget used: with the game's collector running about every 32 MB, a small budget
    /// would save little.</summary>
    public const int MinBudgetMb = 128;

    /// <summary>Largest fixed budget.</summary>
    public const int MaxBudgetMb = 1024;

    /// <summary>The fixed budgets the setting offers, from <see cref="MinBudgetMb"/> to <see cref="MaxBudgetMb"/>.</summary>
    private static readonly int[] Budgets = { 128, 256, 512, 1024 };

    /// <summary>The ceiling <c>Auto</c> uses on a machine with this much memory (<c>SystemInfo.systemMemorySize</c>):
    /// none on 8 GB, where the game needs what there is, 256 MB on 12 and 16 GB, 512 MB from 24 GB. The cutoffs sit
    /// at 9 and 18 GB, between the nominal sizes, because the reading is under the nominal size, and further under
    /// it where the GPU shares the memory.</summary>
    public static int AutoCeilingMb(int systemMemoryMb) =>
        systemMemoryMb < 9 * 1024 ? 0
        : systemMemoryMb < 18 * 1024 ? 256
        : 512;

    /// <summary>Reads a <c>Render.GCBudgetMB</c> setting as written: null for <c>Auto</c> (blank included), 0 or less
    /// for off (also <c>off</c>, <c>false</c>, <c>no</c> and <c>none</c>, in any case), otherwise megabytes.</summary>
    /// <param name="setting">The setting as written.</param>
    /// <param name="readable">False when the text is none of these; it reads as <c>Auto</c> then.</param>
    public static int? Budget(string setting, out bool readable)
    {
        readable = true;
        string text = setting?.Trim() ?? "";
        if (text.Length == 0 || text.Equals("Auto", StringComparison.OrdinalIgnoreCase))
            return null;
        if (
            text.Equals("off", StringComparison.OrdinalIgnoreCase)
            || text.Equals("false", StringComparison.OrdinalIgnoreCase)
            || text.Equals("no", StringComparison.OrdinalIgnoreCase)
            || text.Equals("none", StringComparison.OrdinalIgnoreCase)
        )
            return 0;
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int budget))
            return budget;
        readable = false;
        return null;
    }

    /// <summary>The setting's own choice (<c>Auto</c>, <c>0</c>, <c>128</c>, <c>256</c>, <c>512</c> or <c>1024</c>)
    /// for a value saved when it was free text: off is <c>0</c>, a budget the nearest choice (the smaller of two
    /// equally near), and anything unreadable <c>Auto</c>.</summary>
    public static string Choice(string saved, out bool readable)
    {
        int? read = Budget(saved, out readable);
        if (read == null)
            return "Auto";
        if (read <= 0)
            return "0";
        int budget = Math.Clamp(read.Value, MinBudgetMb, MaxBudgetMb);
        int best = Budgets[0];
        foreach (int choice in Budgets)
            if (Math.Abs(choice - budget) < Math.Abs(best - budget))
                best = choice;
        return best.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Reads a <c>Render.GCBudgetMB</c> setting (<see cref="Budget"/>): <c>Auto</c> (and anything
    /// unreadable), off, or a fixed budget in megabytes of at least <see cref="MinBudgetMb"/>.</summary>
    /// <param name="setting">The setting as written.</param>
    /// <param name="systemMemoryMb">The machine's memory, for <see cref="AutoCeilingMb"/>.</param>
    /// <param name="incremental">The player runs the incremental collector (<c>gc-max-time-slice</c> in its
    /// <c>boot.config</c>): it has no long stall to hide, and a collection by hand would bring one back (121 ms at the
    /// ceiling against a worst frame of 37 ms without, #6), so <c>Auto</c> leaves it alone.</param>
    public static GcPlan Plan(string setting, int systemMemoryMb, bool incremental)
    {
        int? budget = Budget(setting, out _);
        if (budget == null)
            return new GcPlan(
                true,
                incremental ? 0 : AutoCeilingMb(systemMemoryMb),
                GameIntervalMb
            );
        if (budget <= 0)
            return new GcPlan(false, 0, 0);
        int ceiling = Math.Clamp(budget.Value, MinBudgetMb, MaxBudgetMb);
        return new GcPlan(false, ceiling, Math.Max(GameIntervalMb, ceiling / HiddenShare));
    }

    /// <param name="vrActive">VR is rendering: flat play keeps the game's collector.</param>
    /// <param name="plan">The setting, from <see cref="Plan"/>.</param>
    /// <param name="heapBytes">The managed heap in use now.</param>
    /// <param name="heapAfterCollect">The managed heap in use right after the last collection.</param>
    /// <param name="hidden">Nobody would see a stalled frame now.</param>
    /// <param name="loading">A loading screen is up. A scene load allocates far more than any ceiling in a few long
    /// frames, between which nothing of the mod runs (the heap reached 1246 MB with the collector held off, and stayed
    /// 1645 MB large, #6), so the game's collector runs through it: no stall is seen there.</param>
    /// <param name="wasLoading">A loading screen was up in the frame before: as it ends, one collection leaves
    /// the new scene a clean heap.</param>
    public static GcStep Step(
        bool vrActive,
        GcPlan plan,
        long heapBytes,
        long heapAfterCollect,
        bool hidden,
        bool loading,
        bool wasLoading
    )
    {
        if (!vrActive || plan.CeilingMb <= 0)
            return GcStep.Game;
        if (loading)
            return GcStep.Loading;
        if (wasLoading)
            return GcStep.CollectHidden;
        const long Mb = 1024L * 1024L;
        long grown = heapBytes - heapAfterCollect;
        if (hidden)
            return grown >= plan.HiddenMb * Mb ? GcStep.CollectHidden : GcStep.Hold;
        return grown >= plan.CeilingMb * Mb ? GcStep.CollectCeiling : GcStep.Hold;
    }
}
