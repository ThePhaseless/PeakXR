using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx.Configuration;
using HarmonyLib;
using PeakXR.Core;
using PeakXR.Render;
using PeakXR.UI.Common;
using PeakXR.VR;
using PeakXR.XR;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.506-perf-ab-airport</c> and <c>vr.507-perf-ab-beach</c>: an A/B sweep of what a setting costs per frame
/// (issue #6). Standing still with the scripted hands at rest, each variant changes config values in memory, waits,
/// samples <see cref="PerfSampleSeconds"/> and writes one <c>[selftest] perf-ab</c> line; the baseline repeats every
/// <see cref="PerfBaselineEvery"/> variants, and a <c>perf-ab delta</c> line compares each variant with the two
/// baselines around it. The level's clock is put back to one hour before every window (a day lasts 10 minutes,
/// DayNightManager.cs:53).
/// Features have no off switch (<see cref="Framework.Feature.State"/> is final), so the mod's own main-thread cost
/// is timed directly in <see cref="PerfOwnCost"/>. Runs only when chosen by name: it takes minutes and judges nothing.
/// </summary>
internal sealed partial class SelfTestRunner
{
    const string PerfAirportId = "vr.506-perf-ab-airport";
    const string PerfBeachId = "vr.507-perf-ab-beach";

    /// <summary><c>-peakxr-perf-variants "name:Section.Key=value,...;name2:..."</c> replaces the built-in list
    /// (first regime only).</summary>
    const string PerfVariantsFlag = "-peakxr-perf-variants";

    /// <summary>Runs the list backwards, so drift over a run cannot pass for an effect that repeats.</summary>
    const string PerfReverseFlag = "-peakxr-perf-reverse";

    const float PerfSettleSeconds = 2f;
    const float PerfSampleSeconds = 8f;
    const int PerfBaselineEvery = 6;
    const float PerfHour = 12f;
    const int PerfMaxFrames = 4096;

    /// <summary>Frames a second the sample arrays allow for in a window made longer with <c>Head.Seconds</c>.</summary>
    const int PerfMaxFps = 150;

    /// <summary>Costs on the GPU: measured only at the configured render scale.</summary>
    const string PerfGpuVariants =
        "scale-0.7:Render.RenderScale=0.7;scale-0.6:Render.RenderScale=0.6;scale-0.5:Render.RenderScale=0.5;"
        + "msaa-1:Render.MSAA=1;msaa-4:Render.MSAA=4;"
        + "aa-none:Render.Antialiasing=None;aa-smaa:Render.Antialiasing=SMAA;"
        + "msaa4-aa-none:Render.MSAA=4,Render.Antialiasing=None;msaa4-aa-smaa:Render.MSAA=4,Render.Antialiasing=SMAA;"
        + "msaa1-aa-none:Render.MSAA=1,Render.Antialiasing=None;msaa1-aa-smaa:Render.MSAA=1,Render.Antialiasing=SMAA;"
        + "shadow-0:Render.ShadowDistance=0;shadow-30:Render.ShadowDistance=30;shadow-200:Render.ShadowDistance=200;"
        + "edge-on:Render.EdgeDetection=true;lens-flare-on:Render.LensFlare=true;"
        + "foveation-0:Render.Foveation=0;foveation-1:Render.Foveation=1";

    /// <summary>Costs that may sit on the main thread: measured in both regimes.</summary>
    const string PerfCpuVariants =
        "shared-cull-off:Render.SharedEyeCulling=false;eye-overlays-off:Render.EyeLockedOverlays=false;"
        + "near-smoke-off:Render.NearSmokeFade=false;desktop-mirror-off:Camera.DesktopMirror=Off;"
        + "game-mirrors-off:ComfortEvents.Mirrors=false;"
        + "face-mirror:Head.Face=mirror;face-away:Head.Face=away;"
        + "perf-line-off:Render.PerfLogSeconds=0;frame-log-off:Render.FrameTimingLogSeconds=0;"
        + "debug-on:Debug.Mode=true;debug-stats-on:Debug.Mode=true,Debug.ShowFrameStats=true;"
        + "ghost-hand-off:Avatar.ReachGhostHand=false;own-body-vanilla:Avatar.OwnBody=Vanilla;"
        + "own-body-all:Avatar.OwnBody=Everything;arm-ik-off:Avatar.ArmIK=false;"
        + "controller-model-off:UI.ControllerModel=false;hud-body:UI.HUD.HudMode=Body;"
        + "status-overlays-off:UI.StatusOverlays=Off;status-headlocked:UI.StatusOverlays=HeadLocked;"
        + "vignette-off:Comfort.Vignette=false;speaking-icons-off:Voice.SpeakingIcons=false;"
        + "send-pose-off:Multiplayer.SendPose=false";

    /// <summary>The airport's short list.</summary>
    static readonly string[] PerfAirportNames =
    {
        "scale-0.7",
        "msaa-1",
        "msaa-4",
        "shadow-0",
        "shadow-30",
        "shared-cull-off",
        "game-mirrors-off",
        "face-mirror",
        "face-away",
        "desktop-mirror-off",
        "debug-stats-on",
        PerfVanillaName,
    };

    const string PerfVanillaName = "vanilla-ish";

    /// <summary>Sections whose switches go off together, one variant a group (<c>all-off-NAME</c>). Render, Debug, XR,
    /// Sandbox, Guide and Migrations stay out: they are measured one by one or are no feature.</summary>
    static readonly string[] PerfSectionGroups =
    {
        "Avatar",
        "Comfort",
        "Emotes",
        "Interaction",
        "Inventory",
        "Locomotion",
        "Multiplayer",
        "Social",
        "UI",
        "Voice",
    };

    static float[] perfMs = new float[PerfMaxFrames];
    static float[] perfGpu = new float[PerfMaxFrames];
    static bool[] perfGc = new bool[PerfMaxFrames];

    /// <summary>One measured window.</summary>
    sealed class PerfWindow
    {
        public string Name;
        public bool Baseline;
        public bool Invalid;
        public PerfStats Frame;
        public PerfStats Gpu;
        public float Busy = float.NaN;
        public float Submit = float.NaN;
        public float AppGpu = float.NaN;
        public float AllocKb = float.NaN;
        public float Gcs;
        public float GcSpikes;
    }

    /// <summary>The columns of a <c>perf-ab delta</c> line.</summary>
    static readonly (string Name, Func<PerfWindow, float> Value, string Format)[] PerfMetrics =
    {
        ("frame p50", w => w.Frame.P50, "0.00"),
        ("p95", w => w.Frame.P95, "0.00"),
        ("p99", w => w.Frame.P99, "0.00"),
        ("max", w => w.Frame.Max, "0.0"),
        ("main busy", w => w.Busy, "0.00"),
        ("submit", w => w.Submit, "0.00"),
        ("GPU p50", w => w.Gpu.Count > 0 ? w.Gpu.P50 : float.NaN, "0.00"),
        ("app GPU", w => w.AppGpu, "0.00"),
        ("spikes", w => w.Frame.Spikes, "0"),
        ("gc", w => w.Gcs, "0"),
        ("alloc kB/frame", w => w.AllocKb, "0.0"),
    };

    static PerfVariant[] PerfBuiltIn(string spec) =>
        PerfSweep.TryParse(spec, out var variants, out var bad)
            ? variants
            : throw new InvalidOperationException(bad);

    static bool PerfFlag(string flag) => Array.IndexOf(Environment.GetCommandLineArgs(), flag) >= 0;

    void PerfLog(string line)
    {
        Plugin.Log.LogInfo("[selftest] " + line);
        try
        {
            // Each line as it is measured: a runtime that dies mid-sweep leaves what was read.
            File.AppendAllText(logPath, line + "\n");
        }
        catch (IOException)
        {
            // Already in the BepInEx log.
        }
    }

    IEnumerator PerfSweepStep(string id, string place, bool airport)
    {
        if (filter == null || !filter.Matches(id))
        {
            stepSkip =
                $"runs only when chosen by name ({SelfTestFeature.OnlyFlag} ...,{id}): the sweep takes minutes and judges nothing";
            yield break;
        }
        if (!PerfProbe.Installed)
        {
            stepSkip = "the perf markers are not installed";
            yield break;
        }
        PerfVariant[] gpuList;
        PerfVariant[] cpuList = Array.Empty<PerfVariant>();
        int flag = Array.IndexOf(Environment.GetCommandLineArgs(), PerfVariantsFlag);
        if (flag >= 0)
        {
            var args = Environment.GetCommandLineArgs();
            if (
                !PerfSweep.TryParse(
                    flag + 1 < args.Length ? args[flag + 1] : "",
                    out gpuList,
                    out var bad
                )
            )
            {
                Fail($"{PerfVariantsFlag}: {bad}");
                yield break;
            }
        }
        else
        {
            var gpuOnly = PerfBuiltIn(PerfGpuVariants);
            var shared = PerfBuiltIn(PerfCpuVariants);
            var both = new List<PerfVariant>(shared);
            both.AddRange(PerfSectionVariants());
            var all = new List<PerfVariant>(gpuOnly);
            all.AddRange(both);
            if (airport)
                all.RemoveAll(v => Array.IndexOf(PerfAirportNames, v.Name) < 0);
            else
                cpuList = both.ToArray();
            gpuList = all.ToArray();
        }
        if (PerfFlag(PerfReverseFlag))
        {
            Array.Reverse(gpuList);
            Array.Reverse(cpuList);
        }

        var saved = PerfSnapshot();
        var harmony = new Harmony(MyPluginInfo.PLUGIN_GUID + ".selftest.perf");
        bool hold = PerfProbe.Hold;
        int windows = 0;
        int invalid = 0;
        var noise = new List<string>();
        try
        {
            // The variants measure what a scale costs, so it applies mid-session here (#316: shots show a corner).
            RenderDriver.BeginLiveRenderScale();
            yield return DrainShots(3f);
            PerfProbe.Hold = true;
            // The baseline is what a player runs: no debug traces.
            PerfApply(new PerfSet("Debug", "Mode", "false"), null);
            PerfApply(new PerfSet("Debug", "ShowFrameStats", "false"), null);
            yield return Wait(PerfSettleSeconds);
            var head = VRRig.Instance != null ? VRRig.Instance.Head : null;
            PerfLog(
                FormattableString.Invariant(
                    $"perf-ab {place} start: {gpuList.Length} + {cpuList.Length} variants, {PerfSampleSeconds:0} s each after {PerfSettleSeconds:0} s, baseline every {PerfBaselineEvery}; head at {(head != null ? head.position : Vector3.zero)} looking {(head != null ? head.forward : Vector3.zero)}; render scale {RenderDriver.CurrentScale:0.00}; clock held at {PerfHour:0} h: {DayNightManager.instance != null}; alloc counter {PerfAllocSource()}"
                )
            );
            PerfLog(
                FormattableString.Invariant(
                    $"perf-ab {place} gc: incremental {UnityEngine.Scripting.GarbageCollector.isIncremental}, slice {UnityEngine.Scripting.GarbageCollector.incrementalTimeSliceNanoseconds} ns, mode {UnityEngine.Scripting.GarbageCollector.GCMode}, heap {GC.GetTotalMemory(false) / 1048576.0:0.0} MB, mono heap {UnityEngine.Profiling.Profiler.GetMonoHeapSizeLong() / 1048576.0:0.0} MB"
                )
            );
            foreach (var m in PerfMirrors())
                PerfLog(PerfMirrorLine(place, m, head));
            yield return PerfStillness(place);
            yield return PerfRegime(
                place,
                "gpu",
                gpuList,
                noise,
                n => windows += n,
                n => invalid += n
            );
            yield return PerfOwnCost(place, harmony);
            // The arm and gesture code does more with an item in hand. Not in the airport: the passport in hand
            // there cannot be dropped for the apple.
            var apple = airport ? null : FindItem(SandboxActions.Items, AppleFragment);
            if (apple != null)
            {
                yield return HoldGiven(apple);
                if (stepOk)
                    yield return PerfOwnCost(place + " holding an apple", harmony);
                yield return DropHeld();
            }
            if (flag < 0)
            {
                // The backplate's backdrop probe only runs with a menu open that has the plate: not the settings.
                yield return OpenPauseMenu();
                if (stepOk)
                {
                    var menu = PerfBuiltIn(
                        "backplate-adaptive-off:UI.MenuBackplateAdaptive=false;backplate-off:UI.MenuBackplate=false"
                    );
                    yield return PerfRegime(
                        place,
                        "menu",
                        menu,
                        noise,
                        n => windows += n,
                        n => invalid += n
                    );
                }
                ClosePause();
                yield return Wait(1f);
            }
            if (cpuList.Length > 0)
            {
                // With few pixels the GPU is no longer what the frame waits for, so main-thread time shows.
                PerfApply(new PerfSet("Render", "RenderScale", "0.5"), null);
                PerfApply(new PerfSet("Render", "MSAA", "1"), null);
                yield return Wait(PerfSettleSeconds);
                yield return PerfRegime(
                    place,
                    "cpu",
                    cpuList,
                    noise,
                    n => windows += n,
                    n => invalid += n
                );
            }
        }
        finally
        {
            // Restored first, then the live scale ends with the restored value; a throw on the way still ends it.
            string left;
            try
            {
                harmony.UnpatchSelf();
                PerfProbe.Hold = hold;
                // A sweep cut off in the menu regime leaves no menu open.
                ClosePause();
                left = PerfRestore(saved);
            }
            finally
            {
                RenderDriver.EndLiveRenderScale();
            }
            if (left != null)
                Fail("settings not restored: " + left);
        }
        stepNote = $"{windows} windows, {invalid} invalid; {string.Join("; ", noise)}";
    }

    /// <summary>One variant a section group: every switch that is on goes off. Plus all of them at once with the
    /// render extras, as close to the game without the mod's extras as config gets.</summary>
    static List<PerfVariant> PerfSectionVariants()
    {
        var list = new List<PerfVariant>();
        var everything = new List<PerfSet>();
        foreach (var group in PerfSectionGroups)
        {
            var sets = new List<PerfSet>();
            foreach (var key in Plugin.Settings.Keys)
            {
                var entry = Plugin.Settings[key];
                if (
                    entry.SettingType == typeof(bool)
                    && (bool)entry.BoxedValue
                    && (
                        key.Section == group
                        || key.Section.StartsWith(group + ".", StringComparison.Ordinal)
                    )
                )
                    sets.Add(new PerfSet(key.Section, key.Key, "false"));
            }
            if (sets.Count == 0)
                continue;
            list.Add(new PerfVariant("all-off-" + group.ToLowerInvariant(), sets.ToArray()));
            everything.AddRange(sets);
        }
        var extras = PerfBuiltIn(
            "x:Render.SharedEyeCulling=false,Render.EyeLockedOverlays=false,Render.NearSmokeFade=false,"
                + "Render.PerfLogSeconds=0,Render.FrameTimingLogSeconds=0,Avatar.OwnBody=Vanilla,"
                + "UI.StatusOverlays=Off,Camera.DesktopMirror=Off"
        );
        everything.AddRange(extras[0].Sets);
        list.Add(new PerfVariant(PerfVanillaName, everything.ToArray()));
        return list;
    }

    IEnumerator PerfRegime(
        string place,
        string regime,
        PerfVariant[] list,
        List<string> noise,
        Action<int> count,
        Action<int> countInvalid
    )
    {
        var done = new List<PerfWindow>();
        int sinceBaseline = PerfBaselineEvery;
        foreach (var variant in list)
        {
            if (sinceBaseline >= PerfBaselineEvery)
            {
                yield return PerfMeasure(place, regime, null, done);
                sinceBaseline = 0;
            }
            yield return PerfMeasure(place, regime, variant, done);
            sinceBaseline++;
        }
        yield return PerfMeasure(place, regime, null, done);

        var isBaseline = new bool[done.Count];
        var values = new float[done.Count];
        for (int i = 0; i < done.Count; i++)
            isBaseline[i] = done[i].Baseline && !done[i].Invalid;
        var lines = new StringBuilder[done.Count];
        var spread = new StringBuilder();
        foreach (var (name, value, format) in PerfMetrics)
        {
            float low = float.PositiveInfinity;
            float high = float.NegativeInfinity;
            for (int i = 0; i < done.Count; i++)
            {
                values[i] = value(done[i]);
                if (isBaseline[i] && !float.IsNaN(values[i]))
                {
                    low = Mathf.Min(low, values[i]);
                    high = Mathf.Max(high, values[i]);
                }
            }
            if (low <= high)
                spread.Append(
                    FormattableString.Invariant(
                        $"{(spread.Length > 0 ? ", " : "")}{name} {low.ToString(format, CultureInfo.InvariantCulture)}..{high.ToString(format, CultureInfo.InvariantCulture)}"
                    )
                );
            for (int i = 0; i < done.Count; i++)
            {
                if (done[i].Baseline)
                    continue;
                float reference = PerfSweep.Reference(values, isBaseline, i);
                if (float.IsNaN(reference) || float.IsNaN(values[i]))
                    continue;
                lines[i] ??= new StringBuilder();
                float delta = values[i] - reference;
                lines[i]
                    .Append(lines[i].Length > 0 ? ", " : "")
                    .Append(name)
                    .Append(delta >= 0f ? " +" : " ")
                    .Append(delta.ToString(format, CultureInfo.InvariantCulture));
            }
        }
        for (int i = 0; i < done.Count; i++)
            if (lines[i] != null)
                PerfLog(
                    $"perf-ab delta {place} {regime} {done[i].Name}{(done[i].Invalid ? " INVALID" : "")}: {lines[i]}"
                );
        PerfLog($"perf-ab noise {place} {regime} (baseline lowest..highest): {spread}");
        if (!float.IsInfinity(PerfSpread(done, w => w.Frame.P50, out float mid)))
            noise.Add(
                FormattableString.Invariant(
                    $"{regime} baseline frame p50 {mid:0.00} ms, spread {PerfSpread(done, w => w.Frame.P50, out _):0.00}"
                )
            );
        count(done.Count);
        int bad = 0;
        foreach (var w in done)
            if (w.Invalid)
                bad++;
        countInvalid(bad);
    }

    /// <summary>Highest less lowest over the valid baselines, and their mean.</summary>
    static float PerfSpread(List<PerfWindow> done, Func<PerfWindow, float> value, out float mean)
    {
        float low = float.PositiveInfinity;
        float high = float.NegativeInfinity;
        float sum = 0f;
        int n = 0;
        foreach (var w in done)
        {
            if (!w.Baseline || w.Invalid)
                continue;
            float v = value(w);
            low = Mathf.Min(low, v);
            high = Mathf.Max(high, v);
            sum += v;
            n++;
        }
        mean = n > 0 ? sum / n : float.NaN;
        return high - low;
    }

    /// <summary>Sets one value as the config file spells it and remembers the old one in <paramref name="undo"/>.
    /// Returns what the entry reads afterwards (a range clamps silently), or null when there is no such entry.</summary>
    static string PerfApply(PerfSet set, List<(ConfigEntryBase, string)> undo)
    {
        var key = new ConfigDefinition(set.Section, set.Key);
        if (!Plugin.Settings.ContainsKey(key))
            return null;
        var entry = Plugin.Settings[key];
        undo?.Add((entry, entry.GetSerializedValue()));
        entry.SetSerializedValue(set.Value);
        return entry.GetSerializedValue();
    }

    IEnumerator PerfMeasure(string place, string regime, PerfVariant variant, List<PerfWindow> done)
    {
        var window = new PerfWindow
        {
            Name = variant?.Name ?? "baseline",
            Baseline = variant == null,
        };
        var undo = new List<(ConfigEntryBase Entry, string Was)>();
        var dropped = new List<ScriptableRendererFeature>();
        var applied = new StringBuilder();
        float turned = 0f;
        float sampleSeconds = PerfSampleSeconds;
        string missing = null;
        try
        {
            if (variant != null)
                foreach (var set in variant.Sets)
                {
                    if (set.Section == PerfHeadSection && set.Key == PerfSecondsKey)
                    {
                        if (
                            float.TryParse(
                                set.Value,
                                NumberStyles.Float,
                                CultureInfo.InvariantCulture,
                                out float s
                            )
                            && s > 0f
                        )
                            sampleSeconds = s;
                        applied.Append(' ').Append(set.Key).Append('=').Append(sampleSeconds);
                        continue;
                    }
                    if (set.Section == PerfDropSection)
                    {
                        int off = PerfDropFeatures(set.Value, dropped);
                        applied.Append(" drop ").Append(set.Value).Append('=').Append(off);
                        if (off == 0)
                            missing = $"renderer feature {set.Value}";
                        continue;
                    }
                    if (set.Section == PerfHeadSection)
                    {
                        turned += PerfFace(set.Value);
                        applied.Append(' ').Append(set.Key).Append('=').Append(set.Value);
                        continue;
                    }
                    var now = PerfApply(set, undo);
                    if (now == null)
                        missing = $"{set.Section}.{set.Key}";
                    else if (variant.Sets.Count <= 4)
                        applied.Append(' ').Append(set.Key).Append('=').Append(now);
                }
            if (variant != null && variant.Sets.Count > 4)
                applied.Append(' ').Append(variant.Sets.Count).Append(" values");
            if (missing != null)
            {
                PerfLog(
                    $"perf-ab {place} {regime} {window.Name}: no setting {missing}, not measured"
                );
                yield break;
            }
            if (DayNightManager.instance != null)
                DayNightManager.instance.setTimeOfDay(PerfHour);
            int room = (int)(sampleSeconds * PerfMaxFps);
            if (room > perfMs.Length)
            {
                perfMs = new float[room];
                perfGpu = new float[room];
                perfGc = new bool[room];
            }
            long heapStart = 0;
            if (sampleSeconds > PerfSampleSeconds)
            {
                // A long window counts collections: each starts from a heap just collected, whatever the window
                // before it left behind. Self-test only (vr.506/vr.507, chosen by name), never in a player's launch.
#pragma warning disable S1215
                GC.Collect();
#pragma warning restore S1215
                heapStart = GC.GetTotalMemory(false);
            }
            yield return Wait(PerfSettleSeconds);

            var display = XRRuntimeInfo.Display;
            var t0 = PerfProbe.Total;
            int shadowReused0 = SharedShadowMap.Share.Reused;
            int shadowDrawn0 = SharedShadowMap.Share.Drawn;
            int maskDrawn0 = HiddenAreaMask.Drawn;
            int maskNoMesh0 = HiddenAreaMask.NoMesh;
            var prepass0 = (
                Normal: LeanPrepass.NormalPrepasses,
                Depth: LeanPrepass.DepthPrepasses,
                Motion: LeanPrepass.MotionPasses
            );
            float scale0 = RenderDriver.CurrentScale;
            int gcStart = GC.CollectionCount(0);
            int gcSeen = gcStart;
            bool threadBytes = PerfThreadBytesWork();
            bool frameBytes = !threadBytes && PerfFrameBytesWork();
            long bytes0 = threadBytes ? GC.GetAllocatedBytesForCurrentThread() : 0;
            double frameUp = 0.0;
            long heapSeen = GC.GetTotalMemory(false);
            double heapUp = 0.0;
            double appGpu = 0.0;
            int appGpuFrames = 0;
            double draws = 0.0;
            bool disturbed = false;
            // The desktop window losing focus (alt-tab) can throttle the game: counted, not judged.
            int unfocused = 0;
            int n = 0;
            float start = Now;
            // The first interval read belongs to the frame that starts now.
            yield return null;
            while (Now - start < sampleSeconds && n < perfMs.Length)
            {
                perfMs[n] = Time.unscaledDeltaTime * 1000f;
                perfGpu[n] = FrameClock.LastGpuMs;
                int gc = GC.CollectionCount(0);
                perfGc[n] = gc != gcSeen;
                gcSeen = gc;
                long heap = GC.GetTotalMemory(false);
                if (heap > heapSeen)
                    heapUp += heap - heapSeen;
                heapSeen = heap;
                if (frameBytes)
                    frameUp += perfAlloc.LastValue;
                if (
                    display != null
                    && UnityEngine.XR.Provider.XRStats.TryGetStat(
                        display,
                        "perfmetrics.appgputime",
                        out float g
                    )
                )
                {
                    appGpu += g;
                    appGpuFrames++;
                }
                draws += PerfProbe.Draws;
                // A fade, a blink or a lost focus is no steady frame.
                disturbed |= FadeView.Alpha > 0.01f || !VRSession.HasFocus;
                if (!Application.isFocused)
                    unfocused++;
                n++;
                yield return null;
            }
            double seconds = Now - start;
            var t1 = PerfProbe.Total;
            int frames = t1.Frames - t0.Frames;
            float hz = FrameClock.Trusted ? FrameClock.RefreshHz : 0f;
            float budget = FrameBudget.BudgetMs(hz);
            window.Frame = PerfSweep.Summarize(perfMs, n, budget * FrameBudget.DroppedFactor);
            int gpuFrames = 0;
            for (int i = 0; i < n; i++)
                if (perfGpu[i] > 0f)
                    perfGpu[gpuFrames++] = perfGpu[i];
            window.Gpu = PerfSweep.Summarize(perfGpu, gpuFrames, 0f);
            int gcSpikes = 0;
            for (int i = 0; i < n; i++)
                // The interval read in a frame is the frame before it: a collection early in that frame was seen one
                // sample back, a later one in this sample.
                if (perfMs[i] > window.Frame.SpikeMs && (perfGc[i] || (i > 0 && perfGc[i - 1])))
                    gcSpikes++;
            window.GcSpikes = gcSpikes;
            window.Gcs = gcSeen - gcStart;
            // Stalls: frames over twice the window's median, each with its length (the longest 16 are named).
            float stallMs = window.Frame.P50 * 2f;
            int stalls = 0;
            int gcStalls = 0;
            var stallList = new List<float>();
            for (int i = 0; i < n; i++)
                if (perfMs[i] > stallMs)
                {
                    stalls++;
                    if (perfGc[i] || (i > 0 && perfGc[i - 1]))
                        gcStalls++;
                    stallList.Add(perfMs[i]);
                }
            stallList.Sort((a, b) => b.CompareTo(a));
            var stallText = new StringBuilder();
            for (int i = 0; i < stallList.Count && i < 16; i++)
                stallText
                    .Append(i > 0 ? " " : ": ")
                    .Append(stallList[i].ToString("0", CultureInfo.InvariantCulture));
            if (frames > 0)
            {
                window.Busy = (float)((t1.Busy - t0.Busy) / frames);
                window.Submit = (float)((t1.Render - t0.Render) / frames);
            }
            if (appGpuFrames > 0)
                window.AppGpu = (float)(appGpu / appGpuFrames);
            double allocated =
                threadBytes ? GC.GetAllocatedBytesForCurrentThread() - bytes0
                : frameBytes ? frameUp
                : heapUp;
            if (n > 0)
                window.AllocKb = (float)(allocated / 1024.0 / n);
            float scale1 = RenderDriver.CurrentScale;
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            string why =
                n < 30 ? "fewer than 30 frames"
                : !Mathf.Approximately(scale0, scale1) ? "the render scale moved"
                : disturbed ? "a fade or lost focus"
                : PerfMsaaHeld(variant) ? "Render.MSAA held at 1 by foveation"
                : null;
            window.Invalid = why != null;
            float waitMs = frames > 0 ? (float)((t1.Wait - t0.Wait) / frames) : float.NaN;
            float presentMs = frames > 0 ? (float)((t1.Present - t0.Present) / frames) : float.NaN;
            float xrMs = frames > 0 ? (float)((t1.Xr - t0.Xr) / frames) : float.NaN;
            PerfLog(
                FormattableString.Invariant(
                    $"perf-ab {place} {regime} {done.Count} {window.Name}{(why != null ? " INVALID (" + why + ")" : "")}:{applied} | {n / seconds:0.0} fps, frame p50/p95/p99/max {window.Frame.P50:0.00}/{window.Frame.P95:0.00}/{window.Frame.P99:0.00}/{window.Frame.Max:0.0} ms, mean {window.Frame.Mean:0.00}, over 1.5x budget {(budget > 0f ? window.Frame.Over : -1)}/{n}, spikes over {window.Frame.SpikeMs:0.0} ms {window.Frame.Spikes} ({gcSpikes} with a GC) | main busy {window.Busy:0.00} (submit {window.Submit:0.00}, XR {xrMs:0.00}), compositor wait {waitMs:0.00}, present {presentMs:0.00} | GPU p50/p95 {window.Gpu.P50:0.00}/{window.Gpu.P95:0.00}, app GPU {window.AppGpu:0.00}, render thread {(FrameClock.LastRenderThreadMs > 0f ? FrameClock.LastRenderThreadMs : float.NaN):0.00} | GC {window.Gcs:0}, alloc {window.AllocKb:0.0} kB/frame ({allocated / 1048576.0 / seconds:0.00} MB/s), heap up {heapUp / 1048576.0 / seconds:0.00} MB/s | draws {(n > 0 ? draws / n : -1):0}, batches {PerfProbe.Batches}, set-pass {PerfProbe.SetPass} | scale {scale1:0.00}, eye {XRSettings.eyeTextureWidth}x{XRSettings.eyeTextureHeight}, MSAA {(urp != null ? urp.msaaSampleCount : 0)}, shadows {(urp != null ? urp.shadowDistance : 0f):0} m, cull {(EyeCulling.Active ? "shared" : "apart")}, shadow map {SharedShadowMap.Readback(shadowReused0, shadowDrawn0)}, prepass {LeanPrepass.Readback(prepass0.Normal, prepass0.Depth, prepass0.Motion, n)}, hidden-area mask {HiddenAreaMask.Readback(maskDrawn0, maskNoMesh0, n)}, shadow caps {(urp != null ? $"{urp.shadowCascadeCount} cascades, {urp.mainLightShadowmapResolution} px" : "none")}, mirrors {PerfMirrorState()}, window unfocused {unfocused}/{n} | stalls over {stallMs:0.0} ms {stalls} ({gcStalls} with a GC) in {seconds:0} s{stallText} ms | heap {heapStart / 1048576.0:0} -> {heapSeen / 1048576.0:0} MB in use, Mono heap {UnityEngine.Profiling.Profiler.GetMonoHeapSizeLong() / 1048576.0:0} MB, Unity reserved {UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong() / 1048576.0:0} MB"
                )
            );
            done.Add(window);
        }
        finally
        {
            for (int i = undo.Count - 1; i >= 0; i--)
                undo[i].Entry.SetSerializedValue(undo[i].Was);
            foreach (var feature in dropped)
                if (feature != null)
                    feature.SetActive(true);
            if (turned != 0f && VRRig.Instance != null)
                VRRig.Instance.RotateYaw(-turned);
        }
    }

    /// <summary>The variant asks for MSAA above 1 while foveated rendering holds it at 1: the window measures the
    /// baseline's MSAA under another name.</summary>
    static bool PerfMsaaHeld(PerfVariant variant)
    {
        if (variant == null || !RenderFixesFeature.MsaaLocked)
            return false;
        foreach (var set in variant.Sets)
            if (
                set.Section == "Render"
                && set.Key == "MSAA"
                && int.TryParse(
                    set.Value,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int msaa
                )
                && msaa > 1
            )
                return true;
        return false;
    }

    const int PerfStillReads = 16;

    /// <summary>
    /// Whether the picture holds still when nothing changes: the eyes read <see cref="PerfStillReads"/> times in a row
    /// with the head, the hands and every setting as they are, each read compared with the one before it (luma RMS of
    /// 255 and the share of pixels that moved, per eye). Then one read 8 s on and one right after the clock reset each window
    /// starts with: that jump is the sweep's own doing. A flicker shows as reads that jump between two levels; the pair that differs
    /// most is saved as <c>perf-still-&lt;place&gt;-a</c> and <c>-b</c>, both eyes.
    /// </summary>
    IEnumerator PerfStillness(string place)
    {
        var display = XRRuntimeInfo.Display;
        var rig = VRRig.Instance;
        var cam = rig != null ? rig.HeadCamera : null;
        if (display == null || cam == null || display.GetRenderPassCount() != 2)
        {
            PerfLog($"perf-ab {place} still: not read (no head camera or not MultiPass)");
            yield break;
        }
        if (DayNightManager.instance != null)
            DayNightManager.instance.setTimeOfDay(PerfHour);
        yield return Wait(PerfSettleSeconds);
        EyeImages last = null;
        EyeImages before = null;
        EyeImages worstA = null;
        EyeImages worstB = null;
        float worst = -1f;
        var line = new StringBuilder();
        for (int i = 0; i <= PerfStillReads + 2; i++)
        {
            // The last two reads straddle the clock reset a window starts with, a window's length after the last one.
            bool reset = i == PerfStillReads + 2;
            if (i == PerfStillReads + 1)
                yield return Wait(PerfSampleSeconds);
            if (reset && DayNightManager.instance != null)
                DayNightManager.instance.setTimeOfDay(PerfHour);
            var read = new EyeImages(2);
            int frame = Time.frameCount;
            yield return ReadEyes(cam, display, read);
            if (read.Problem != null)
            {
                PerfLog($"perf-ab {place} still: read {i} failed: {read.Problem}");
                yield break;
            }
            if (last != null)
            {
                float l = EyeImageMatch.Rms(EyeLuma(last, 0), EyeLuma(read, 0));
                float r = EyeImageMatch.Rms(EyeLuma(last, 1), EyeLuma(read, 1));
                float share = Mathf.Max(
                    DrawnPixels.ChangedShare(last.Pixels[0], read.Pixels[0]),
                    DrawnPixels.ChangedShare(last.Pixels[1], read.Pixels[1])
                );
                line.Append(
                    FormattableString.Invariant(
                        $"{(reset ? " | across the clock reset" : i == PerfStillReads + 1 ? " | 8 s on" : "")} f{frame} L {l:0.00} R {r:0.00} share {share:0.0000};"
                    )
                );
                if (i <= PerfStillReads && Mathf.Max(l, r) > worst)
                {
                    worst = Mathf.Max(l, r);
                    worstA = last;
                    worstB = read;
                }
            }
            before = last;
            last = read;
        }
        PerfLog(
            FormattableString.Invariant(
                $"perf-ab {place} still ({last.Width}x{last.Height}, each read against the one before, luma RMS of 255 per eye and the larger eye's share of moved pixels):{line} worst unchanged pair {worst:0.00}"
            )
        );
        if (last != null && before != null)
        {
            SaveEye(before, $"perf-still-{place}-before-reset-left", 0);
            SaveEye(last, $"perf-still-{place}-after-reset-left", 0);
        }
        if (worstA != null)
        {
            SaveEye(worstA, $"perf-still-{place}-a-left", 0);
            SaveEye(worstA, $"perf-still-{place}-a-right", 1);
            SaveEye(worstB, $"perf-still-{place}-b-left", 0);
            SaveEye(worstB, $"perf-still-{place}-b-right", 1);
        }
    }

    /// <summary><c>Drop.Feature=Fog</c> in a variant is no setting: for that window every active renderer feature whose
    /// name, type or full-screen material name holds the value (any case) is switched off, and back on after it. It
    /// changes the picture: a measurement of what a pass costs, never a candidate itself (#6).</summary>
    const string PerfDropSection = "Drop";

    static int PerfDropFeatures(string match, List<ScriptableRendererFeature> dropped)
    {
        if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset urp)
            return 0;
        int count = 0;
        foreach (var data in urp.rendererDataList)
        {
            if (data == null)
                continue;
            foreach (var feature in data.rendererFeatures)
            {
                if (feature == null || !feature.isActive)
                    continue;
                string material = feature is FullScreenPassRendererFeature { passMaterial: { } m }
                    ? m.name
                    : "";
                if (
                    feature.name.IndexOf(match, StringComparison.OrdinalIgnoreCase) < 0
                    && feature.GetType().Name.IndexOf(match, StringComparison.OrdinalIgnoreCase) < 0
                    && material.IndexOf(match, StringComparison.OrdinalIgnoreCase) < 0
                )
                    continue;
                feature.SetActive(false);
                dropped.Add(feature);
                count++;
            }
        }
        return count;
    }

    /// <summary><c>Head.Face=mirror</c> or <c>Head.Face=away</c> in a variant is no setting: the rig turns so the head
    /// faces the nearest game mirror, or has it right behind, for that window.</summary>
    const string PerfHeadSection = "Head";

    /// <summary><c>Head.Seconds=300</c> in a variant is no setting either: that window samples for so long instead of
    /// <see cref="PerfSampleSeconds"/>, and starts from a collected heap. For what happens once a minute (#6).</summary>
    const string PerfSecondsKey = "Seconds";

    /// <summary>What the <c>Head.Seconds</c> windows of a custom list add to the step's time limit.</summary>
    static float PerfLongSeconds()
    {
        var args = Environment.GetCommandLineArgs();
        int flag = Array.IndexOf(args, PerfVariantsFlag);
        if (
            flag < 0
            || flag + 1 >= args.Length
            || !PerfSweep.TryParse(args[flag + 1], out var list, out _)
        )
            return 0f;
        float total = 0f;
        foreach (var variant in list)
        foreach (var set in variant.Sets)
            if (
                set.Section == PerfHeadSection
                && set.Key == PerfSecondsKey
                && float.TryParse(
                    set.Value,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out float s
                )
                && s > 0f
            )
                total += s;
        return total;
    }

    static Mirror[] perfMirrors;

    static Mirror[] PerfMirrors()
    {
        if (perfMirrors == null || (perfMirrors.Length > 0 && perfMirrors[0] == null))
            perfMirrors = FindObjectsByType<Mirror>(FindObjectsSortMode.None);
        return perfMirrors;
    }

    static float PerfFace(string what)
    {
        var rig = VRRig.Instance;
        var head = rig != null ? rig.Head : null;
        Mirror nearest = null;
        if (head != null)
            foreach (var m in PerfMirrors())
                if (
                    m != null
                    && m.mirrorTransform != null
                    && (
                        nearest == null
                        || (m.mirrorTransform.position - head.position).sqrMagnitude
                            < (nearest.mirrorTransform.position - head.position).sqrMagnitude
                    )
                )
                    nearest = m;
        if (nearest == null)
            return 0f;
        var to = nearest.mirrorTransform.position - head.position;
        float yaw = Vector3.SignedAngle(Flat(head.forward), Flat(to), Vector3.up);
        if (what == "away")
            yaw += 180f;
        rig.RotateYaw(yaw);
        return yaw;
    }

    static string PerfMirrorLine(string place, Mirror m, Transform head)
    {
        var r = m.mirrorTransform != null ? m.mirrorTransform.GetComponent<Renderer>() : null;
        var cam = m.mirrorCamera;
        var rt = m.renderTexture;
        var centre = r != null ? r.bounds.center : Vector3.zero;
        var half = r != null ? r.bounds.extents : Vector3.zero;
        return FormattableString.Invariant(
            $"perf-ab {place} mirror {m.name}: at {(m.mirrorTransform != null ? m.mirrorTransform.position : Vector3.zero)}, normal {(m.mirrorTransform != null ? m.mirrorTransform.up : Vector3.zero)}, glass centre {centre} half size {half}, {(head != null && r != null ? Mathf.Sqrt(r.bounds.SqrDistance(head.position)) : -1f):0.0} m from the head, camera {(cam != null ? (cam.enabled ? "on" : "off") : "none")} far {(cam != null ? cam.farClipPlane : 0f):0}, texture {(rt != null ? rt.width + "x" + rt.height + " aa " + rt.antiAliasing : "none")}"
        );
    }

    static string PerfMirrorState()
    {
        int on = 0;
        int all = 0;
        foreach (var m in PerfMirrors())
            if (m != null && m.mirrorCamera != null)
            {
                all++;
                if (m.mirrorCamera.enabled)
                    on++;
            }
        return all == 0 ? "none" : $"{on}/{all} drawn";
    }

    static bool? perfThreadBytes;
    static bool? perfFrameBytes;
    static Unity.Profiling.ProfilerRecorder perfAlloc;

    /// <summary>Whether Unity's "GC Allocated In Frame" counter exists in this player and already holds an
    /// allocation made a moment ago in the same frame: then it counts every managed byte, where the heap's growth
    /// only moves in whole blocks and can read nothing for a small allocation.</summary>
    static bool PerfFrameBytesWork()
    {
        if (perfFrameBytes is { } known)
            return known;
        perfAlloc = Unity.Profiling.ProfilerRecorder.StartNew(
            Unity.Profiling.ProfilerCategory.Memory,
            "GC Allocated In Frame"
        );
        long before = perfAlloc.Valid ? perfAlloc.CurrentValue : 0;
        var probe = new byte[64][];
        for (int i = 0; i < probe.Length; i++)
            probe[i] = new byte[1000];
        long read = perfAlloc.Valid ? perfAlloc.CurrentValue - before : 0;
        GC.KeepAlive(probe);
        perfFrameBytesRead = read;
        bool works = read >= 64000 && read < 128000;
        perfFrameBytes = works;
        if (!works)
            perfAlloc.Dispose();
        return works;
    }

    static long perfFrameBytesRead;

    /// <summary>The managed bytes allocated so far, by the best counter this player has; only differences mean
    /// anything, and only within one frame for the frame counter.</summary>
    static long PerfAllocNow() =>
        PerfThreadBytesWork() ? GC.GetAllocatedBytesForCurrentThread()
        : PerfFrameBytesWork() ? perfAlloc.CurrentValue
        : GC.GetTotalMemory(false);

    static string PerfAllocSource() =>
        PerfThreadBytesWork() ? "thread bytes"
        : PerfFrameBytesWork() ? "Unity's GC Allocated In Frame"
        : FormattableString.Invariant(
            $"heap growth (whole blocks; the frame counter read 64 kB as {perfFrameBytesRead} B)"
        );

    /// <summary>Whether this Mono counts the thread's allocated bytes (the exact allocation rate); the heap's
    /// growth between collections stands in when it does not.</summary>
    static bool PerfThreadBytesWork()
    {
        if (perfThreadBytes is { } known)
            return known;
        long before = GC.GetAllocatedBytesForCurrentThread();
        var probe = new byte[4096];
        long after = GC.GetAllocatedBytesForCurrentThread();
        GC.KeepAlive(probe);
        perfThreadBytes = after > before;
        return after > before;
    }

    static Dictionary<ConfigDefinition, string> PerfSnapshot()
    {
        var all = new Dictionary<ConfigDefinition, string>();
        foreach (var key in Plugin.Settings.Keys)
            all[key] = Plugin.Settings[key].GetSerializedValue();
        return all;
    }

    /// <summary>Puts every entry back to its snapshot, twice: a handler may rewrite one entry when another returns
    /// (a comfort value turns <c>Comfort.Preset</c> into Custom, and the preset writes its values). Returns what
    /// still differs, or null.</summary>
    static string PerfRestore(Dictionary<ConfigDefinition, string> saved)
    {
        for (int pass = 0; pass < 2; pass++)
            foreach (var pair in saved)
                if (Plugin.Settings[pair.Key].GetSerializedValue() != pair.Value)
                    Plugin.Settings[pair.Key].SetSerializedValue(pair.Value);
        var left = new List<string>();
        foreach (var pair in saved)
            if (Plugin.Settings[pair.Key].GetSerializedValue() != pair.Value)
                left.Add($"{pair.Key.Section}.{pair.Key.Key}");
        return left.Count == 0 ? null : string.Join(", ", left);
    }

    // ---------------------------------------------------------------- the mod's own cost

    struct PerfMark
    {
        public long Ticks;
        public long Bytes;
    }

    static readonly Dictionary<MethodBase, int> perfIndex = new();
    static long[] perfTicks = Array.Empty<long>();
    static long[] perfBytes = Array.Empty<long>();
    static int[] perfCalls = Array.Empty<int>();
    static long[] perfMax = Array.Empty<long>();

    static readonly string[] PerfMessages = { "Update", "LateUpdate", "FixedUpdate", "OnGUI" };
    static readonly string[] PerfPatchNames = { "Prefix", "Postfix", "Finalizer" };
    static readonly string[] PerfLateNames = { "OnBeforeRender", "TrackHead", "Pose" };

    static void PerfPre(out PerfMark __state) =>
        __state = new PerfMark { Ticks = Stopwatch.GetTimestamp(), Bytes = PerfAllocNow() };

    static void PerfPost(MethodBase __originalMethod, PerfMark __state)
    {
        if (!perfIndex.TryGetValue(__originalMethod, out int i))
            return;
        long took = Stopwatch.GetTimestamp() - __state.Ticks;
        perfTicks[i] += took;
        if (took > perfMax[i])
            perfMax[i] = took;
        // Heap growth, the last resort, reads negative for a call that spans a collection: left out.
        long grown = PerfAllocNow() - __state.Bytes;
        if (grown > 0)
            perfBytes[i] += grown;
        perfCalls[i]++;
    }

    /// <summary>
    /// Times the mod's own per-frame code for <see cref="PerfSampleSeconds"/>: a stopwatch around every
    /// <c>Update</c>, <c>LateUpdate</c>, <c>FixedUpdate</c> and <c>OnGUI</c> of its components and around every
    /// Harmony prefix, postfix and finalizer it runs inside the game's methods (the self-test's own code left out).
    /// A lower bound: PlayerLoop hooks, render-pipeline and input callbacks and patch methods the JIT inlined are
    /// not seen, and the stopwatch itself adds a little to each call.
    /// </summary>
    IEnumerator PerfOwnCost(string place, Harmony harmony)
    {
        Type[] types;
        try
        {
            types = typeof(Plugin).Assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            types = e.Types;
        }
        var targets = new List<MethodBase>();
        const BindingFlags All =
            BindingFlags.Instance
            | BindingFlags.Static
            | BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.DeclaredOnly;
        foreach (var type in types)
        {
            if (
                type == null
                || type.IsGenericTypeDefinition
                || (type.Namespace ?? "").StartsWith("PeakXR.Sandbox", StringComparison.Ordinal)
            )
                continue;
            bool component = typeof(MonoBehaviour).IsAssignableFrom(type);
            bool patch = type.GetCustomAttributes(typeof(HarmonyPatch), false).Length > 0;
            foreach (var m in type.GetMethods(All))
            {
                if (m.IsAbstract || m.IsGenericMethodDefinition || type == typeof(PerfProbe))
                    continue;
                var ps = m.GetParameters();
                if (
                    (component && !m.IsStatic && Array.IndexOf(PerfMessages, m.Name) >= 0)
                    || (patch && m.IsStatic && Array.IndexOf(PerfPatchNames, m.Name) >= 0)
                    // The render pipeline's camera and context callbacks.
                    || (ps.Length == 2 && ps[0].ParameterType == typeof(ScriptableRenderContext))
                    // Before-render pose subscribers (LatePose.Posed, the rig's own) and the input sampler's
                    // PlayerLoop step.
                    || (
                        ps.Length == 0
                        && m.ReturnType == typeof(void)
                        && (
                            Array.IndexOf(PerfLateNames, m.Name) >= 0
                            || (type == typeof(XRInput.XRInputSampler) && m.Name == "Sample")
                        )
                    )
                )
                    targets.Add(m);
            }
        }
        perfIndex.Clear();
        perfTicks = new long[targets.Count];
        perfBytes = new long[targets.Count];
        perfCalls = new int[targets.Count];
        perfMax = new long[targets.Count];
        var pre = new HarmonyMethod(
            typeof(SelfTestRunner).GetMethod(
                nameof(PerfPre),
                BindingFlags.Static | BindingFlags.NonPublic
            )
        );
        var post = new HarmonyMethod(
            typeof(SelfTestRunner).GetMethod(
                nameof(PerfPost),
                BindingFlags.Static | BindingFlags.NonPublic
            )
        );
        int refused = 0;
        for (int i = 0; i < targets.Count; i++)
        {
            try
            {
                harmony.Patch(targets[i], pre, post);
                perfIndex[targets[i]] = i;
            }
#pragma warning disable CA1031 // Harmony throws many types for a method it cannot patch; that method is only left out.
            catch (Exception)
#pragma warning restore CA1031
            {
                refused++;
            }
        }
        if (DayNightManager.instance != null)
            DayNightManager.instance.setTimeOfDay(PerfHour);
        yield return Wait(PerfSettleSeconds);
        Array.Clear(perfTicks, 0, perfTicks.Length);
        Array.Clear(perfBytes, 0, perfBytes.Length);
        Array.Clear(perfCalls, 0, perfCalls.Length);
        Array.Clear(perfMax, 0, perfMax.Length);
        int fixed0 = Mathf.RoundToInt(Time.fixedTime / Time.fixedDeltaTime);
        int frame0 = Time.frameCount;
        var t0 = PerfProbe.Total;
        yield return Wait(PerfSampleSeconds);
        int frames = Mathf.Max(1, Time.frameCount - frame0);
        var t1 = PerfProbe.Total;
        harmony.UnpatchSelf();
        var bodies = new StringBuilder();
        foreach (var a in FindObjectsByType<CharacterAnimations>(FindObjectsSortMode.None))
        {
            var owner = a.GetComponentInParent<Character>();
            bodies
                .Append(bodies.Length > 0 ? ", " : "")
                .Append(owner != null ? owner.name : a.name)
                .Append(
                    owner == null ? " (no Character)"
                    : owner.IsLocal ? " (local)"
                    : Avatar.AvatarPoseDriver.Of(owner) != null ? " (pose driver)"
                    : " (no pose driver)"
                );
        }
        // The physics-tick patches (ConfigureIK and its neighbours) run once a tick for every animated body.
        PerfLog(
            FormattableString.Invariant(
                $"perf-own {place} physics: {(Mathf.RoundToInt(Time.fixedTime / Time.fixedDeltaTime) - fixed0) / (float)frames:0.00} ticks a frame at {Time.fixedDeltaTime * 1000f:0.0} ms; animated bodies: {bodies}"
            )
        );

        double tickMs = 1000.0 / Stopwatch.Frequency;
        var order = new int[targets.Count];
        for (int i = 0; i < order.Length; i++)
            order[i] = i;
        Array.Sort(order, (a, b) => perfTicks[b].CompareTo(perfTicks[a]));
        var areas = new Dictionary<string, (double Ms, long Bytes)>(StringComparer.Ordinal);
        double total = 0.0;
        long totalBytes = 0;
        int ran = 0;
        int shown = 0;
        foreach (int i in order)
        {
            if (perfCalls[i] == 0)
                continue;
            ran++;
            double ms = perfTicks[i] * tickMs / frames;
            total += ms;
            totalBytes += perfBytes[i];
            var type = targets[i].DeclaringType;
            // PeakXR.UI.Status -> UI.Status: the feature's folder.
            string area = (type.Namespace ?? "PeakXR").Replace(
                "PeakXR.",
                "",
                StringComparison.Ordinal
            );
            areas.TryGetValue(area, out var sum);
            areas[area] = (sum.Ms + ms, sum.Bytes + perfBytes[i]);
            if (shown++ < 30)
                PerfLog(
                    FormattableString.Invariant(
                        $"perf-own {place} {type.FullName.Replace("PeakXR.", "", StringComparison.Ordinal)}.{targets[i].Name}: {ms:0.0000} ms/frame, {(double)perfCalls[i] / frames:0.0} calls/frame, longest call {perfMax[i] * tickMs:0.00} ms, {(double)perfBytes[i] / frames:0} B/frame"
                    )
                );
        }
        var byArea = new List<KeyValuePair<string, (double Ms, long Bytes)>>(areas);
        byArea.Sort((a, b) => b.Value.Ms.CompareTo(a.Value.Ms));
        var sb = new StringBuilder();
        foreach (var a in byArea)
            sb.Append(
                FormattableString.Invariant(
                    $"{(sb.Length > 0 ? ", " : "")}{a.Key} {a.Value.Ms:0.000} ms {(double)a.Value.Bytes / frames:0} B"
                )
            );
        PerfLog($"perf-own {place} by area (ms and bytes a frame): {sb}");
        int probed = Mathf.Max(1, t1.Frames - t0.Frames);
        PerfLog(
            FormattableString.Invariant(
                $"perf-own {place} total: {total:0.000} ms/frame and {(double)totalBytes / frames:0} B/frame (by {PerfAllocSource()}) in {ran} methods that ran, of {targets.Count - refused} timed ({refused} could not be patched), over {frames} frames; main busy with the stopwatches on {(t1.Busy - t0.Busy) / probed:0.00} ms; a lower bound (no PlayerLoop, render or input callbacks, no inlined patches)"
            )
        );
    }
}
