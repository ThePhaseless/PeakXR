using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using BepInEx.Configuration;
using BepInEx.Logging;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Render;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PeakXR.Sandbox;

/// <summary>
/// Settings for the run (issues #215, #170 item 8): every setting pinned to its default for the run and put back at
/// its end, the <c>set.&lt;Section&gt;</c> sweep that flips each key off its default and back, and the coverage line
/// naming which keys the run never set off default.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The run's explicit pins (<see cref="PinScriptedInput"/>), left out of <see cref="PinDefaults"/>.</summary>
    static readonly string[] ExplicitPins =
    {
        "Interaction.GripMode",
        "Locomotion.MoveRelativeTo",
        "Interaction.Binoculars.Mode",
    };

    /// <summary>Every config entry by <c>Section.Key</c>, refreshed by <see cref="Entries"/>.</summary>
    readonly Dictionary<string, ConfigEntryBase> settingById = new(StringComparer.Ordinal);

    /// <summary>Which settings went off default this run; null until <see cref="StartCoverage"/>.</summary>
    SettingsCoverage coverage;

    static string IdOf(ConfigEntryBase e) => e.Definition.Section + "." + e.Definition.Key;

    static string Show(object v) => Convert.ToString(v, CultureInfo.InvariantCulture);

    static string Join(List<string> ids) => ids.Count == 0 ? "none" : string.Join(", ", ids);

    /// <summary>A copy of the entries (never an enumerator held across frames), also indexing them by id.</summary>
    List<ConfigEntryBase> Entries()
    {
        var list = new List<ConfigEntryBase>();
        settingById.Clear();
        foreach (var pair in Plugin.Settings)
        {
            list.Add(pair.Value);
            settingById[IdOf(pair.Value)] = pair.Value;
        }
        return list;
    }

    object ReadSetting(string id) => settingById.TryGetValue(id, out var e) ? e.BoxedValue : null;

    void WriteSetting(string id, object value)
    {
        if (!settingById.TryGetValue(id, out var e))
            return;
        if (Write(e, value) is { } threw)
            Plugin.Log.LogWarning($"[selftest] writing {id} = {Show(value)} threw: {threw}");
    }

    /// <summary>Sets the value; a throw (not a handler's, which BepInEx catches) comes back as its first line.</summary>
    static string Write(ConfigEntryBase e, object value)
    {
        try
        {
            e.BoxedValue = value;
            return null;
        }
        catch (Exception x)
        {
            return FirstLine($"{x.GetType().Name}: {x.Message}");
        }
    }

    /// <summary>Every entry's current value, in bind order.</summary>
    List<KeyValuePair<string, object>> TakeSnapshot()
    {
        var snapshot = new List<KeyValuePair<string, object>>();
        foreach (var e in Entries())
            snapshot.Add(new KeyValuePair<string, object>(IdOf(e), e.BoxedValue));
        return snapshot;
    }

    int RestoreSnapshot(List<KeyValuePair<string, object>> snapshot, List<string> stillOff) =>
        SettingSweep.RestoreAll(snapshot, ReadSetting, WriteSetting, 2, stillOff);

    static string Was(List<KeyValuePair<string, object>> snapshot, string id)
    {
        foreach (var s in snapshot)
            if (s.Key == id)
                return Show(s.Value);
        return "?";
    }

    /// <summary>
    /// #170 item 8: every setting at its default for the run, so a step's verdict never rests on this machine's
    /// choices; <see cref="SettingSweep.KeepTesterValue"/> keys keep the tester's value.
    /// </summary>
    void PinDefaults()
    {
        var targets = new List<KeyValuePair<string, object>>();
        var kept = new List<string>();
        foreach (var e in Entries())
        {
            string id = IdOf(e);
            if (Equals(e.BoxedValue, e.DefaultValue) || Array.IndexOf(ExplicitPins, id) >= 0)
                continue;
            if (SettingSweep.KeepTesterValue(e.Definition.Section, e.Definition.Key) is { } keep)
                kept.Add($"{id} ({keep})");
            else
                targets.Add(new KeyValuePair<string, object>(id, e.DefaultValue));
        }
        var still = new List<string>();
        using var tap = new HandlerErrorTap();
        BepInEx.Logging.Logger.Listeners.Add(tap);
        try
        {
            SettingSweep.RestoreAll(targets, ReadSetting, WriteSetting, 2, still);
        }
        finally
        {
            BepInEx.Logging.Logger.Listeners.Remove(tap);
        }
        var pinned = new List<string>();
        foreach (var t in targets)
            if (!still.Contains(t.Key))
                pinned.Add(t.Key);
        var sb = new StringBuilder(
            $"[selftest] pinned {pinned.Count} settings to default for the run: {Join(pinned)}; kept (tester value): {Join(kept)}"
        );
        if (still.Count > 0)
        {
            var off = new List<string>();
            foreach (var id in still)
                off.Add($"{id}={Show(ReadSetting(id))}");
            sb.Append("; would not pin: ").Append(string.Join(", ", off));
        }
        if (tap.Count > 0)
            sb.Append("; handler threw: ").Append(tap.First);
        Plugin.Log.LogInfo(sb.ToString());
    }

    /// <summary>The config file's bytes, or null when it cannot be read.</summary>
    static byte[] ReadCfg()
    {
        try
        {
            return File.ReadAllBytes(Plugin.Settings.ConfigFilePath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The run's one settings put-back: the whole snapshot from before any pin, with saving still off, then the
    /// save switch as it was. The file is left byte-identical (<see cref="ConfigSave.AfterRun"/>): a flat save would
    /// strip the VR-only keys' descriptions.</summary>
    void RestoreRun(List<KeyValuePair<string, object>> snapshot, bool save, byte[] cfgBytes)
    {
        Plugin.Settings.SaveOnConfigSet = false;
        var still = new List<string>();
        int writes;
        using var tap = new HandlerErrorTap();
        BepInEx.Logging.Logger.Listeners.Add(tap);
        try
        {
            writes = RestoreSnapshot(snapshot, still);
        }
        finally
        {
            BepInEx.Logging.Logger.Listeners.Remove(tap);
        }
        foreach (var id in still)
            Plugin.Log.LogWarning(
                $"[selftest] restore left {id} at {Show(ReadSetting(id))} (was {Was(snapshot, id)})"
            );
        if (tap.Count > 0)
            Plugin.Log.LogWarning(
                $"[selftest] restore: handler threw: {tap.First} ({tap.Count.ToString(CultureInfo.InvariantCulture)})"
            );
        Plugin.Settings.SaveOnConfigSet = save;
        var putBack = ConfigSave.AfterRun(save, writes, still.Count == 0, cfgBytes, ReadCfg());
        if (putBack == ConfigSave.PutBack.Leave)
            return;
        try
        {
            if (putBack == ConfigSave.PutBack.WriteBack)
            {
                // Through a temp file in the same folder, so a crash mid-write cannot leave half a cfg.
                var path = Plugin.Settings.ConfigFilePath;
                var temp = path + ".selftest.tmp";
                File.WriteAllBytes(temp, cfgBytes);
                if (File.Exists(path))
                    File.Replace(temp, path, null);
                else
                    File.Move(temp, path);
                Plugin.Log.LogInfo(
                    "[selftest] the settings file changed during the run: wrote its start bytes back"
                );
            }
            else
                Plugin.Settings.Save();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Plugin.Log.LogError("[selftest] cannot save the restored settings: " + e.Message);
        }
    }

    // ---------------------------------------------------------------- coverage

    /// <summary>Offers every entry with the reason it would stay at default, then counts every change off default
    /// from here on (pins and kept tester values set before this do not count).</summary>
    void StartCoverage()
    {
        coverage = new SettingsCoverage();
        foreach (var e in Entries())
        {
            var reason =
                SettingSweep.Excluded(e.Definition.Section, e.Definition.Key)
                ?? (OffValue(e, out var why) == null ? why : SettingsCoverage.NotReached);
            coverage.Offer(IdOf(e), reason);
        }
        // BepInEx runs each ConfigFile subscriber in its own try/catch, so another handler's throw never stops this one.
        Plugin.Settings.SettingChanged += OnCoverageSetting;
    }

    /// <summary>Safe to call twice.</summary>
    void StopCoverage()
    {
        if (Plugin.Settings != null)
            Plugin.Settings.SettingChanged -= OnCoverageSetting;
    }

    void OnCoverageSetting(object sender, SettingChangedEventArgs e)
    {
        var s = e.ChangedSetting;
        coverage?.Changed(IdOf(s), !Equals(s.BoxedValue, s.DefaultValue));
    }

    // ---------------------------------------------------------------- sweep

    /// <summary>A reading that shows a key's change took effect live. <paramref name="Paced"/>: it lands only while the
    /// headset shows frames (<see cref="RenderDriver.IdlePacing"/> holds the quality apply back).</summary>
    readonly record struct Probe(
        string Id,
        object Off,
        float Settle,
        bool VROnly,
        bool Paced,
        Func<string> Read
    );

    /// <summary>
    /// The three Render keys reach URP through RenderDriver.OnQualityChanged's 0.4 s debounce and ApplyQuality
    /// (RenderDriver.cs:71, :285-286, :537), hence 1 s. No Camera.DesktopMirror probe: the mirror is PeakXR's own blit
    /// chosen per frame (DesktopMirror.cs:96), so no cheap reading shows the flip.
    /// </summary>
    static readonly Probe[] Probes =
    {
        new("Camera.NearClip", null, 0.3f, true, false, ReadNearClip),
        new(
            "Render.ShadowDistance",
            0f,
            1f,
            true,
            true,
            () => ReadUrp(u => Show(u.shadowDistance))
        ),
        new("Render.RenderScale", 0.5f, 1f, true, true, () => ReadUrp(u => Show(u.renderScale))),
        new(
            "Render.MSAA",
            null,
            1f,
            true,
            true,
            () => ReadUrp(u => Deferred(u) ? Unused : Show(u.msaaSampleCount))
        ),
    };

    /// <summary>The MSAA reading on a deferred renderer, which forces one sample whatever the setting.</summary>
    const string Unused = "deferred: unused";

    static string ReadNearClip()
    {
        var rig = VRRig.Instance;
        return rig != null && rig.HeadCamera != null
            ? Show(rig.HeadCamera.nearClipPlane)
            : "no camera";
    }

    static string ReadUrp(Func<UniversalRenderPipelineAsset, string> read) =>
        GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp
            ? read(urp)
            : "no URP asset";

    /// <summary>As RenderDriver.IsDeferred (private there).</summary>
    static bool Deferred(UniversalRenderPipelineAsset asset)
    {
        var list = asset.rendererDataList;
        return list.Length > 0
            && list[0]
                is UniversalRendererData
                {
                    renderingMode: RenderingMode.Deferred or RenderingMode.DeferredPlus
                };
    }

    static Probe? ProbeFor(string id)
    {
        foreach (var p in Probes)
            if (p.Id == id)
                return p;
        return null;
    }

    /// <summary>The value the sweep flips a key to: the probe's own, else <see cref="SettingSweep.OffDefault"/> from the
    /// entry's acceptable values; null with <paramref name="why"/> when there is none. Also the coverage reason.</summary>
    static object OffValue(ConfigEntryBase e, out string why)
    {
        why = null;
        if (ProbeFor(IdOf(e)) is { Off: { } own })
            return Convert.ChangeType(own, e.SettingType, CultureInfo.InvariantCulture);
        object[] list = null;
        object min = null,
            max = null;
        if (e.Description?.AcceptableValues is { } av)
        {
            var t = av.GetType();
            if (t.GetProperty("AcceptableValues")?.GetValue(av) is Array values)
            {
                list = new object[values.Length];
                values.CopyTo(list, 0);
            }
            min = t.GetProperty("MinValue")?.GetValue(av);
            max = t.GetProperty("MaxValue")?.GetValue(av);
        }
        return SettingSweep.OffDefault(e.SettingType, e.DefaultValue, list, min, max, out why);
    }

    /// <summary>
    /// #215: one <c>set.&lt;Section&gt;</c> step per config section, in ordinal order: each key flipped off its default
    /// and back, failing on a throw, a handler error, a PeakXR error, a degraded feature, a probe that never moved or a
    /// key the flip left changed. Not in hold mode (the script finishes before it).
    /// </summary>
    IEnumerator SettingsSweep()
    {
        var sections = new SortedDictionary<string, List<ConfigEntryBase>>(StringComparer.Ordinal);
        foreach (var e in Entries())
        {
            if (!sections.TryGetValue(e.Definition.Section, out var list))
                sections[e.Definition.Section] = list = new List<ConfigEntryBase>();
            list.Add(e);
        }
        // About 0.3 s a key at 90 Hz; idle pacing (headset off) slows the frame waits, so big sections get more.
        foreach (var s in sections)
            yield return Run(
                "set." + s.Key,
                Math.Max(40f, 10f + s.Value.Count),
                SweepSection(s.Key, s.Value)
            );
    }

    IEnumerator SweepSection(string section, List<ConfigEntryBase> entries)
    {
        var snapshot = TakeSnapshot();
        var excludedIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in settingById.Values)
            if (SettingSweep.Excluded(e.Definition.Section, e.Definition.Key) != null)
                excludedIds.Add(IdOf(e));
        var fails = new List<string>();
        var notes = new List<string>();
        var excluded = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        int swept = 0,
            unsweepable = 0;
        using var tap = new HandlerErrorTap();
        BepInEx.Logging.Logger.Listeners.Add(tap);
        try
        {
            foreach (var e in entries)
            {
                string id = IdOf(e);
                if (SettingSweep.Excluded(section, e.Definition.Key) is { } reason)
                {
                    if (!excluded.TryGetValue(reason, out var ids))
                        excluded[reason] = ids = new List<string>();
                    ids.Add(e.Definition.Key);
                    continue;
                }
                var off = OffValue(e, out var why);
                if (off == null)
                {
                    unsweepable++;
                    notes.Add($"{id} unsweepable ({why})");
                    Plugin.Log.LogInfo($"[selftest] set {id} -: unsweepable ({why})");
                    continue;
                }
                swept++;
                yield return SweepKey(e, id, off, snapshot, excludedIds, tap, fails, notes);
            }
        }
        finally
        {
            // Here, not after the loop: a step cut off by its timeout still puts the section back and says so.
            var still = new List<string>();
            int thrown = tap.Count;
            RestoreSnapshot(snapshot, still);
            var end = new List<string>();
            foreach (var id in still)
                end.Add(
                    $"the section restore left {id} at {Show(ReadSetting(id))} (was {Was(snapshot, id)})"
                );
            if (tap.Count > thrown)
                end.Add("the section restore: handler threw: " + tap.Last);
            BepInEx.Logging.Logger.Listeners.Remove(tap);
            foreach (var line in end)
                Plugin.Log.LogWarning($"[selftest] set.{section}: {line}");
            fails.AddRange(end);
            if (fails.Count > 0)
                Fail(string.Join("; ", fails));
            stepNote = SweepNote(swept, unsweepable, excluded, notes);
        }
    }

    static string SweepNote(
        int swept,
        int unsweepable,
        SortedDictionary<string, List<string>> excluded,
        List<string> notes
    )
    {
        int excludedCount = 0;
        foreach (var g in excluded)
            excludedCount += g.Value.Count;
        var sb = new StringBuilder(
            F($"{swept} swept, {excludedCount} excluded, {unsweepable} unsweepable")
        );
        foreach (var g in excluded)
            sb.Append("; excluded (")
                .Append(g.Key)
                .Append("): ")
                .Append(
                    g.Value.Count > 4
                        ? g.Value.Count.ToString(CultureInfo.InvariantCulture) + " keys"
                        : string.Join(", ", g.Value)
                );
        foreach (var n in notes)
            sb.Append("; ").Append(n);
        return sb.ToString();
    }

    IEnumerator SweepKey(
        ConfigEntryBase e,
        string id,
        object off,
        List<KeyValuePair<string, object>> snapshot,
        HashSet<string> excludedIds,
        HandlerErrorTap tap,
        List<string> fails,
        List<string> notes
    )
    {
        int failsBefore = fails.Count;
        var result = new List<string>();
        object was = e.BoxedValue;
        object flip = SettingSweep.FlipTo(was, off, e.DefaultValue);
        if (Equals(flip, e.DefaultValue))
        {
            // A kept tester value already off default: the flip goes to the default, so the key counts here.
            coverage?.Changed(id, true);
            result.Add("tester value already off default");
        }
        var probe = ProbeFor(id);
        bool probing = probe != null && (!probe.Value.VROnly || VRSession.Active);
        string before = probing ? probe.Value.Read() : null;
        // Drained first, so an error queued before this key is not blamed on it.
        DrainModLog();
        int problems = report.CurrentProblems;
        int thrown = tap.Count;
        var features = FeatureManager.Features;
        var reasons = new string[features.Count];
        for (int i = 0; i < features.Count; i++)
            reasons[i] = features[i].FailureReason;

        float flipAt = Now;
        if (Write(e, flip) is { } threw)
            fails.Add($"flipping {id} threw: {threw}");
        yield return Frames(2);
        yield return new WaitForSecondsRealtime(0.15f);
        if (!Equals(e.BoxedValue, flip))
            result.Add("rewritten to " + Show(e.BoxedValue));
        // BepInEx caught it; a throw in the entry's own handler also skipped its later handlers: half applied.
        if (tap.Count > thrown)
            fails.Add($"flipping {id}: handler threw: {tap.Last}");
        if (probing)
        {
            var p = probe.Value;
            string now = p.Read();
            while (now == before && Now < flipAt + p.Settle)
            {
                yield return null;
                now = p.Read();
            }
            if (now != before)
                result.Add($"reads {before} -> {now}");
            else if (now == Unused)
                result.Add(now);
            else if (p.Paced && RenderDriver.IdlePacing)
                result.Add("not checked: headset hidden");
            else
                fails.Add(F($"flipping {id}: no effect: still reads {now} after {p.Settle:0.0} s"));
        }
        DrainModLog();
        if (report.CurrentProblems > problems)
            fails.Add($"flipping {id}: {report.CurrentLastProblem}");
        for (int i = 0; i < features.Count && i < reasons.Length; i++)
            if (features[i].FailureReason != null && features[i].FailureReason != reasons[i])
                fails.Add($"{id} degraded {features[i].Id}: {features[i].FailureReason}");

        thrown = tap.Count;
        problems = report.CurrentProblems;
        for (int i = 0; i < features.Count && i < reasons.Length; i++)
            reasons[i] = features[i].FailureReason;
        if (Write(e, was) is { } back)
            fails.Add($"putting {id} back threw: {back}");
        yield return Frames(2);
        if (tap.Count > thrown)
            fails.Add($"putting {id} back: handler threw: {tap.Last}");
        DrainModLog();
        if (report.CurrentProblems > problems)
            fails.Add($"putting {id} back: {report.CurrentLastProblem}");
        for (int i = 0; i < features.Count && i < reasons.Length; i++)
            if (features[i].FailureReason != null && features[i].FailureReason != reasons[i])
                fails.Add(
                    $"putting {id} back degraded {features[i].Id}: {features[i].FailureReason}"
                );
        // Excluded keys are skipped: the product writes some itself (UI.SeenRefusals); the section restore puts them back.
        var left = new List<KeyValuePair<string, object>>();
        foreach (var s in snapshot)
        {
            if (excludedIds.Contains(s.Key))
                continue;
            var v = ReadSetting(s.Key);
            if (Equals(v, s.Value))
                continue;
            fails.Add($"flipping {id} left {s.Key} at {Show(v)} (was {Show(s.Value)})");
            left.Add(s);
        }
        if (left.Count > 0)
            SettingSweep.RestoreAll(left, ReadSetting, WriteSetting, 2, new List<string>());

        if (result.Count > 0)
            notes.Add($"{id}: {string.Join(", ", result)}");
        var outcome =
            fails.Count > failsBefore
                ? "FAIL "
                    + string.Join("; ", fails.GetRange(failsBefore, fails.Count - failsBefore))
            : result.Count > 0 ? string.Join(", ", result)
            : "ok";
        Plugin.Log.LogInfo($"[selftest] set {id} {Show(flip)}: {outcome}");
    }

    /// <summary>
    /// Counts BepInEx's own errors: BepInEx 5.4 ConfigFile.OnSettingChanged runs each subscriber in a try/catch and logs
    /// the exception with Logger.Log(LogLevel.Error) through its source "BepInEx", which <see cref="ModLogTap"/> never
    /// sees (<see cref="SelfTestReport.IsModLine"/> takes PeakXR sources only). Keeps the first lines of the first and
    /// newest. BepInEx calls listeners on whatever thread logs.
    /// </summary>
    sealed class HandlerErrorTap : ILogListener
    {
        int count;
        string first;
        string last;

        public int Count => Volatile.Read(ref count);

        public string First => Volatile.Read(ref first);

        public string Last => Volatile.Read(ref last);

        public void LogEvent(object sender, LogEventArgs eventArgs)
        {
            if (
                (eventArgs.Level & (LogLevel.Error | LogLevel.Fatal)) == 0
                || eventArgs.Source?.SourceName != "BepInEx"
            )
                return;
            var line = FirstLine(eventArgs.Data?.ToString());
            Interlocked.CompareExchange(ref first, line, null);
            Volatile.Write(ref last, line);
            Interlocked.Increment(ref count);
        }

        public void Dispose() { }
    }
}
