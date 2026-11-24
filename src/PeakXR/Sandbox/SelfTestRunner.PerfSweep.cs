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
/// baselines around it. Adaptive quality is off for the sweep (it would move the render scale under a window) and
/// the level's clock is put back to one hour before every window (a day lasts 10 minutes, DayNightManager.cs:53).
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

    /// <summary>Costs on the GPU: measured only at the configured render scale.</summary>
    const string PerfGpuVariants =
        "scale-0.7:Render.RenderScale=0.7;scale-0.6:Render.RenderScale=0.6;scale-0.5:Render.RenderScale=0.5;"
        + "msaa-1:Render.MSAA=1;msaa-2:Render.MSAA=2;msaa-8:Render.MSAA=8;"
        + "aa-none:Render.Antialiasing=None;aa-smaa:Render.Antialiasing=SMAA;"
        + "msaa2-aa-none:Render.MSAA=2,Render.Antialiasing=None;msaa2-aa-smaa:Render.MSAA=2,Render.Antialiasing=SMAA;"
        + "msaa1-aa-none:Render.MSAA=1,Render.Antialiasing=None;msaa1-aa-smaa:Render.MSAA=1,Render.Antialiasing=SMAA;"
        + "shadow-0:Render.ShadowDistance=0;shadow-30:Render.ShadowDistance=30;shadow-200:Render.ShadowDistance=200;"
        + "edge-on:Render.EdgeDetection=true;lens-flare-on:Render.LensFlare=true;"
        + "foveation-0:Render.Foveation=0;foveation-1:Render.Foveation=1";

    /// <summary>Costs that may sit on the main thread: measured in both regimes.</summary>
    const string PerfCpuVariants =
        "shared-cull-off:Render.SharedEyeCulling=false;eye-overlays-off:Render.EyeLockedOverlays=false;"
        + "near-smoke-off:Render.NearSmokeFade=false;desktop-mirror-off:Camera.DesktopMirror=Off;"
        + "game-mirrors-off:ComfortEvents.Mirrors=false;"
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
        "shadow-0",
        "shared-cull-off",
        "game-mirrors-off",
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

    static readonly float[] perfMs = new float[PerfMaxFrames];
    static readonly float[] perfGpu = new float[PerfMaxFrames];
    static readonly bool[] perfGc = new bool[PerfMaxFrames];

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
            yield return DrainShots(3f);
            PerfProbe.Hold = true;
            // The baseline is what a player runs: no debug traces, and a render scale nothing moves.
            PerfApply(new PerfSet("Render", "AdaptiveQuality", "false"), null);
            PerfApply(new PerfSet("Debug", "Mode", "false"), null);
            PerfApply(new PerfSet("Debug", "ShowFrameStats", "false"), null);
            // A change of RenderScale starts the adaptive multiplier over at full (RenderDriver.OnRenderScaleChanged);
            // back in the same frame, the debounced apply reallocates the eye buffers once.
            float scale = RenderFixesFeature.RenderScale.Value;
            RenderFixesFeature.RenderScale.Value = scale > 0.75f ? scale - 0.1f : scale + 0.1f;
            RenderFixesFeature.RenderScale.Value = scale;
            yield return Wait(PerfSettleSeconds);
            var head = VRRig.Instance != null ? VRRig.Instance.Head : null;
            PerfLog(
                FormattableString.Invariant(
                    $"perf-ab {place} start: {gpuList.Length} + {cpuList.Length} variants, {PerfSampleSeconds:0} s each after {PerfSettleSeconds:0} s, baseline every {PerfBaselineEvery}; head at {(head != null ? head.position : Vector3.zero)} looking {(head != null ? head.forward : Vector3.zero)}; {AdaptiveNote()} ({RenderDriver.AdaptiveState}); clock held at {PerfHour:0} h: {DayNightManager.instance != null}; alloc counter {(PerfThreadBytesWork() ? "thread bytes" : "heap growth")}"
                )
            );
            yield return PerfRegime(
                place,
                "gpu",
                gpuList,
                noise,
                n => windows += n,
                n => invalid += n
            );
            yield return PerfOwnCost(place, harmony);
            if (flag < 0)
            {
                // The backplate's backdrop probe only runs with a menu open.
                yield return OpenVRTab();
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
            harmony.UnpatchSelf();
            PerfProbe.Hold = hold;
            // A sweep cut off in the menu regime leaves no menu open.
            ClosePause();
            var left = PerfRestore(saved);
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
        var applied = new StringBuilder();
        string missing = null;
        try
        {
            if (variant != null)
                foreach (var set in variant.Sets)
                {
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
            yield return Wait(PerfSettleSeconds);

            var display = XRRuntimeInfo.Display;
            var t0 = PerfProbe.Total;
            float scale0 = RenderDriver.CurrentScale;
            int gcStart = GC.CollectionCount(0);
            int gcSeen = gcStart;
            bool threadBytes = PerfThreadBytesWork();
            long bytes0 = threadBytes ? GC.GetAllocatedBytesForCurrentThread() : 0;
            long heapSeen = GC.GetTotalMemory(false);
            double heapUp = 0.0;
            double appGpu = 0.0;
            int appGpuFrames = 0;
            double draws = 0.0;
            bool disturbed = false;
            int n = 0;
            float start = Now;
            // The first interval read belongs to the frame that starts now.
            yield return null;
            while (Now - start < PerfSampleSeconds && n < PerfMaxFrames)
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
            if (frames > 0)
            {
                window.Busy = (float)((t1.Busy - t0.Busy) / frames);
                window.Submit = (float)((t1.Render - t0.Render) / frames);
            }
            if (appGpuFrames > 0)
                window.AppGpu = (float)(appGpu / appGpuFrames);
            double allocated = threadBytes
                ? GC.GetAllocatedBytesForCurrentThread() - bytes0
                : heapUp;
            if (n > 0)
                window.AllocKb = (float)(allocated / 1024.0 / n);
            float scale1 = RenderDriver.CurrentScale;
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            string why =
                n < 30 ? "fewer than 30 frames"
                : !Mathf.Approximately(scale0, scale1) ? "the render scale moved"
                : disturbed ? "a fade or lost focus"
                : null;
            window.Invalid = why != null;
            float waitMs = frames > 0 ? (float)((t1.Wait - t0.Wait) / frames) : float.NaN;
            float presentMs = frames > 0 ? (float)((t1.Present - t0.Present) / frames) : float.NaN;
            float xrMs = frames > 0 ? (float)((t1.Xr - t0.Xr) / frames) : float.NaN;
            PerfLog(
                FormattableString.Invariant(
                    $"perf-ab {place} {regime} {done.Count} {window.Name}{(why != null ? " INVALID (" + why + ")" : "")}:{applied} | {n / seconds:0.0} fps, frame p50/p95/p99/max {window.Frame.P50:0.00}/{window.Frame.P95:0.00}/{window.Frame.P99:0.00}/{window.Frame.Max:0.0} ms, mean {window.Frame.Mean:0.00}, over 1.5x budget {(budget > 0f ? window.Frame.Over : -1)}/{n}, spikes over {window.Frame.SpikeMs:0.0} ms {window.Frame.Spikes} ({gcSpikes} with a GC) | main busy {window.Busy:0.00} (submit {window.Submit:0.00}, XR {xrMs:0.00}), compositor wait {waitMs:0.00}, present {presentMs:0.00} | GPU p50/p95 {window.Gpu.P50:0.00}/{window.Gpu.P95:0.00}, app GPU {window.AppGpu:0.00}, render thread {(FrameClock.LastRenderThreadMs > 0f ? FrameClock.LastRenderThreadMs : float.NaN):0.00} | GC {window.Gcs:0}, alloc {window.AllocKb:0.0} kB/frame ({allocated / 1048576.0 / seconds:0.00} MB/s), heap up {heapUp / 1048576.0 / seconds:0.00} MB/s | draws {(n > 0 ? draws / n : -1):0}, batches {PerfProbe.Batches}, set-pass {PerfProbe.SetPass} | scale {scale1:0.00}, eye {XRSettings.eyeTextureWidth}x{XRSettings.eyeTextureHeight}, MSAA {(urp != null ? urp.msaaSampleCount : 0)}, shadows {(urp != null ? urp.shadowDistance : 0f):0} m, cull {(EyeCulling.Active ? "shared" : "apart")}"
                )
            );
            done.Add(window);
        }
        finally
        {
            for (int i = undo.Count - 1; i >= 0; i--)
                undo[i].Entry.SetSerializedValue(undo[i].Was);
        }
    }

    static bool? perfThreadBytes;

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

    static readonly string[] PerfMessages = { "Update", "LateUpdate", "FixedUpdate", "OnGUI" };
    static readonly string[] PerfPatchNames = { "Prefix", "Postfix", "Finalizer" };

    static void PerfPre(out PerfMark __state) =>
        __state = new PerfMark
        {
            Ticks = Stopwatch.GetTimestamp(),
            Bytes = GC.GetAllocatedBytesForCurrentThread(),
        };

    static void PerfPost(MethodBase __originalMethod, PerfMark __state)
    {
        if (!perfIndex.TryGetValue(__originalMethod, out int i))
            return;
        perfTicks[i] += Stopwatch.GetTimestamp() - __state.Ticks;
        perfBytes[i] += GC.GetAllocatedBytesForCurrentThread() - __state.Bytes;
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
            if (!component && !patch)
                continue;
            foreach (var m in type.GetMethods(All))
            {
                if (m.IsAbstract || m.IsGenericMethodDefinition)
                    continue;
                if (
                    (component && !m.IsStatic && Array.IndexOf(PerfMessages, m.Name) >= 0)
                    || (patch && m.IsStatic && Array.IndexOf(PerfPatchNames, m.Name) >= 0)
                )
                    targets.Add(m);
            }
        }
        perfIndex.Clear();
        perfTicks = new long[targets.Count];
        perfBytes = new long[targets.Count];
        perfCalls = new int[targets.Count];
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
        int frame0 = Time.frameCount;
        var t0 = PerfProbe.Total;
        yield return Wait(PerfSampleSeconds);
        int frames = Mathf.Max(1, Time.frameCount - frame0);
        var t1 = PerfProbe.Total;
        harmony.UnpatchSelf();

        double tickMs = 1000.0 / Stopwatch.Frequency;
        bool bytes = PerfThreadBytesWork();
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
                        $"perf-own {place} {type.FullName.Replace("PeakXR.", "", StringComparison.Ordinal)}.{targets[i].Name}: {ms:0.0000} ms/frame, {(double)perfCalls[i] / frames:0.0} calls/frame, {(bytes ? (double)perfBytes[i] / frames : double.NaN):0} B/frame"
                    )
                );
        }
        var byArea = new List<KeyValuePair<string, (double Ms, long Bytes)>>(areas);
        byArea.Sort((a, b) => b.Value.Ms.CompareTo(a.Value.Ms));
        var sb = new StringBuilder();
        foreach (var a in byArea)
            sb.Append(
                FormattableString.Invariant(
                    $"{(sb.Length > 0 ? ", " : "")}{a.Key} {a.Value.Ms:0.000} ms {(bytes ? (double)a.Value.Bytes / frames : double.NaN):0} B"
                )
            );
        PerfLog($"perf-own {place} by area (ms and bytes a frame): {sb}");
        int probed = Mathf.Max(1, t1.Frames - t0.Frames);
        PerfLog(
            FormattableString.Invariant(
                $"perf-own {place} total: {total:0.000} ms/frame and {(bytes ? (double)totalBytes / frames : double.NaN):0} B/frame in {ran} methods that ran, of {targets.Count - refused} timed ({refused} could not be patched), over {frames} frames; main busy with the stopwatches on {(t1.Busy - t0.Busy) / probed:0.00} ms; a lower bound (no PlayerLoop, render or input callbacks, no inlined patches)"
            )
        );
    }
}
