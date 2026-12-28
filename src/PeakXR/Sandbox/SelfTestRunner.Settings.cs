using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using BepInEx.Configuration;
using BepInEx.Logging;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Render;
using PeakXR.UI.Affordances;
using PeakXR.UI.Guide;
using PeakXR.UI.Settings;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using Zorro.Settings;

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
        "Camera.CalibrateHeightOnStart",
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
    /// The two Render keys reach URP through RenderDriver.OnQualityChanged's 0.4 s debounce and ApplyQuality, hence
    /// 1 s. No Render.RenderScale probe: it applies at the next VR start (#316). No Camera.DesktopMirror probe: the
    /// mirror is PeakXR's own blit chosen per frame (DesktopMirror.cs:96), so no cheap reading shows the flip.
    /// </summary>
    static readonly Probe[] Probes =
    {
        new(
            "Render.ShadowDistance",
            0f,
            1f,
            true,
            true,
            () => ReadUrp(u => Show(u.shadowDistance))
        ),
        new(
            "Render.MSAA",
            null,
            1f,
            true,
            true,
            () =>
                ReadUrp(u =>
                    Deferred(u) || RenderFixesFeature.MsaaLocked ? Unused : Show(u.msaaSampleCount)
                )
        ),
    };

    /// <summary>The MSAA reading on a deferred renderer, which forces one sample whatever the setting, and while
    /// foveated rendering holds it at 1 (<see cref="RenderFixesFeature.MsaaLocked"/>).</summary>
    const string Unused = "unused: deferred, or held at 1 by foveation";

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

    // ---------------------------------------------------------------- vr.663

    /// <summary>Render.MSAA and Render.Foveation as they were before vr.663; restored by <see cref="MsaaLockRestore"/>.</summary>
    int msaaWas;
    float foveationWas;
    bool msaaLockSaved;

    /// <summary>vr.663's log tap; a timed-out step skips its own removal, so <see cref="MsaaLockRestore"/> removes it.</summary>
    HoldLineTap holdTap;

    /// <summary>
    /// vr.663 (#6): the MSAA row is held at Off while foveated rendering is on and can run: its choices look off, the held
    /// one still reads, and a red line says why; the rows under it move by its height, a gamepad passes it, and URP renders
    /// with one sample; the saved Render.MSAA stays. Then rows of the game and of other mods that change or fail
    /// (<see cref="ChangingChoices"/>, <see cref="FaultySettings"/>, <see cref="TextRowFollows"/>). Some rigs run Direct3D11, so the machine is forced
    /// (<see cref="RenderFixesFeature.ForcedMachine"/>). Ends in a fixed order also after a failed check: the
    /// live machine, both settings back, a quality apply, and URP's count checked against the effective MSAA.
    /// </summary>
    IEnumerator MsaaLockStep()
    {
        var msaa = RenderFixesFeature.Msaa;
        var foveation = RenderFixesFeature.Foveation;
        if (msaa == null || foveation == null)
        {
            stepSkip = "render.fixes is not active";
            yield break;
        }
        msaaWas = msaa.Value;
        foveationWas = foveation.Value;
        msaaLockSaved = true;
        var fails = new List<string>();
        var notes = new List<string>();
        yield return MsaaLockBody(fails, notes);
        yield return MsaaLockEnd(fails, notes);
        if (stepOk && SettingsWindow.On(vrTabMenu) != null)
        {
            yield return LockedGameRow(fails);
            yield return TextRowFollows(fails, notes);
            yield return ChangingChoices(vrTabMenu, fails);
            if (stepOk)
                yield return FaultySettings(vrTabMenu, fails, notes);
        }
        Conclude(fails, notes);
    }

    IEnumerator MsaaLockBody(List<string> fails, List<string> notes)
    {
        yield return OpenVRTab(SettingCatalog.GraphicsPage);
        if (!stepOk)
            yield break;
        yield return HandsAside();
        var msaa = RenderFixesFeature.Msaa;
        var foveation = RenderFixesFeature.Foveation;
        msaa.Value = 2;
        foveation.Value = 0f;
        RenderFixesFeature.ForcedMachine = ("Direct3D12", true, true);
        GuideRows.Rebuild();
        // Past the fill and the quality debounce of the two writes above.
        yield return Wait(1f);
        yield return AllBuilt(vrTabMenu);
        var window = SettingsWindow.On(vrTabMenu);
        var row = RowOf(msaa);
        var level = RowOf(foveation);
        if (row?.View == null || level?.View == null)
        {
            fails.Add("no MSAA or Foveated rendering row in the settings");
            yield break;
        }
        window.List.ScrollTo(level);
        // Past the plates' fade, here and below.
        yield return Wait(0.3f);
        MsaaRowIs("Direct3D12 at level 0", held: false, 2, fails);
        float before = row.Height;
        float under = RowUnder(row);

        // Medium through the row's own control, as a pick does.
        int problems = report.CurrentProblems;
        using (var tap = new HoldLineTap())
        {
            holdTap = tap;
            BepInEx.Logging.Logger.Listeners.Add(tap);
            try
            {
                PickChoice(level, 2);
                if (msaa.Value != 2)
                    fails.Add($"Render.MSAA rewritten to {msaa.Value} by the hold");
                yield return Wait(0.3f);
                MsaaRowIs("Direct3D12 at level 0.5", held: true, 1, fails);
                Moved("held");
                DrainModLog();
                if (report.CurrentProblems > problems)
                    fails.Add("turning foveation on logged: " + report.CurrentLastProblem);
                yield return UrpMsaa(1, "held", fails, notes);
                if (!RenderDriver.IdlePacing && tap.Count != 1)
                    fails.Add($"{tap.Count} 'held at 1' line(s) for one hold, want 1");
            }
            finally
            {
                BepInEx.Logging.Logger.Listeners.Remove(tap);
                holdTap = null;
            }
        }
        yield return ShotAt("vr-663-locked", CentreOf(row.View.transform));
        yield return OnGamepadScheme(PastTheHeldRow());

        PickChoice(level, 0);
        yield return Wait(0.3f);
        MsaaRowIs("Direct3D12 back at level 0", held: false, 2, fails);
        if (!Mathf.Approximately(row.Height, before) || Mathf.Abs(RowUnder(row) - under) > 1f)
            fails.Add("the rows under MSAA are not back where they were once it is free");
        yield return UrpMsaa(2, "free again", fails, notes);
        yield return ShotAt("vr-663-free", CentreOf(row.View.transform));

        RenderFixesFeature.ForcedMachine = ("Vulkan", true, true);
        foveation.Value = 0.5f;
        GuideRows.Rebuild();
        yield return Wait(0.5f);
        MsaaRowIs("Vulkan at 0.5", true, 1, fails);

        RenderFixesFeature.ForcedMachine = ("Direct3D11", true, true);
        GuideRows.Rebuild();
        yield return Wait(0.5f);
        MsaaRowIs("Direct3D11 at 0.5", false, 2, fails);

        float RowUnder(SettingItem item)
        {
            var items = window.List.Items.ToList();
            return -((RectTransform)items[items.IndexOf(item) + 1].View.transform)
                .anchoredPosition
                .y;
        }

        void Moved(string when)
        {
            float grown = row.Height - before,
                moved = RowUnder(row) - under;
            if (grown < 10f || Mathf.Abs(moved - grown) > 1f)
                fails.Add(
                    F(
                        $"{when}: the MSAA row grew by {grown:0}, the row under it moved by {moved:0}"
                    )
                );
        }

        IEnumerator PastTheHeldRow()
        {
            var events = UnityEngine.EventSystems.EventSystem.current;
            var items = window.List.Items.ToList();
            int at = items.IndexOf(row);
            var above = items.FindLastIndex(at, i => i.Stop);
            var below = items.FindIndex(at + 1, i => i.Stop);
            events.SetSelectedGameObject(FirstControl(items[above]).gameObject);
            window.List.FollowFocus(events.currentSelectedGameObject);
            Move(events.currentSelectedGameObject, UnityEngine.EventSystems.MoveDirection.Down);
            var now = window.List.ItemOf(events.currentSelectedGameObject);
            if (now != items[below])
                fails.Add(
                    $"down from {items[above].Id} past the held row: {now?.Id}, want {items[below].Id}"
                );
            yield return null;
        }
    }

    /// <summary>The end of vr.663, in this order whatever failed before: RenderDriver writes the sample count only from
    /// a quality change, and the forced machine raises none, so the step writes Render.MSAA away and back.</summary>
    IEnumerator MsaaLockEnd(List<string> fails, List<string> notes)
    {
        MsaaLockRestore();
        GuideRows.Rebuild();
        yield return Wait(1.5f);
        if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset urp)
        {
            notes.Add("end: no URP asset");
            yield break;
        }
        int want = Deferred(urp) ? 1 : RenderFixesFeature.EffectiveMsaa;
        if (urp.msaaSampleCount == want)
            notes.Add($"end: URP MSAA {want} for the real machine");
        else if (RenderDriver.IdlePacing)
            notes.Add("end: not checked: headset hidden");
        else
            fails.Add($"end: URP MSAA {urp.msaaSampleCount}, want {want} for the real machine");
    }

    /// <summary>The live machine and the saved Render.MSAA and Render.Foveation back; also after a timed-out or
    /// thrown vr.663 (its caller runs it). Writes MSAA to another value and back, so the quality apply runs even when
    /// the restore changed nothing. Does nothing the second time.</summary>
    void MsaaLockRestore()
    {
        RenderFixesFeature.ForcedMachine = null;
        if (holdTap != null)
        {
            BepInEx.Logging.Logger.Listeners.Remove(holdTap);
            holdTap = null;
        }
        if (!msaaLockSaved)
            return;
        msaaLockSaved = false;
        RenderFixesFeature.Foveation.Value = foveationWas;
        RenderFixesFeature.Msaa.Value = msaaWas == 2 ? 4 : 2;
        RenderFixesFeature.Msaa.Value = msaaWas;
    }

    /// <summary>The MSAA row as <paramref name="held"/> wants it: every choice off, "Off" as the light one with its caption
    /// at full strength, and the reason in red; or the saved "2x" with every choice on. And the effective MSAA
    /// <paramref name="effective"/>.</summary>
    static void MsaaRowIs(string when, bool held, int effective, List<string> fails)
    {
        if (RenderFixesFeature.EffectiveMsaa != effective)
            fails.Add(
                $"{when}: effective MSAA {RenderFixesFeature.EffectiveMsaa}, want {effective}"
            );
        var row = RowOf(RenderFixesFeature.Msaa);
        var choices = ChoicesOf(row);
        if (choices.Count != 3)
        {
            fails.Add($"{when}: {choices.Count} MSAA buttons, want 3");
            return;
        }
        foreach (var choice in choices)
        {
            var caption = choice.GetComponentInChildren<TMPro.TMP_Text>();
            bool chosen = IsChosen(choice);
            if (chosen && caption.color.a < 1f)
                fails.Add($"{when}: the caption of the held choice is faded");
            if (LookFault(choice, chosen ? null : caption, held) is { } fault)
                fails.Add($"{when}: MSAA '{caption.text}' {fault}");
        }
        var shown = ShownChoice(row);
        var want = held ? "Off" : "2x";
        if (shown != want)
            fails.Add($"{when}: MSAA shows '{shown}', want '{want}'");
        var red = TextOf(row, "Red");
        var reason = red != null ? red.text : null;
        if (reason != (held ? "Off while foveated rendering is on." : null))
            fails.Add($"{when}: the MSAA row's red line reads '{reason}'");
    }

    /// <summary>vr.663: a game setting that only the main menu can change says so and looks off.</summary>
    static IEnumerator LockedGameRow(List<string> fails)
    {
        var list = SettingsWindow.On(GuideRows.Menu).List;
        var item = list.Items.FirstOrDefault(i =>
            i.Drawn.Locked && i.Setting is not IConfigRow && ChoicesOf(i).Count > 0
        );
        if (item == null)
        {
            fails.Add("no locked game row with buttons in the pause menu");
            yield break;
        }
        if (string.IsNullOrEmpty(item.Drawn.Red))
            fails.Add($"{item.Id} is locked and does not say why");
        // A row that was switched off never faded: its colours land when it comes into view.
        list.ScrollTo(item);
        yield return Wait(0.3f);
        foreach (var choice in ChoicesOf(item))
        {
            var caption = IsChosen(choice) ? null : choice.GetComponentInChildren<TMPro.TMP_Text>();
            if (LookFault(choice, caption, off: true) is { } fault)
                fails.Add($"{item.Id} is locked and '{Caption(choice)}' {fault}");
        }
    }

    /// <summary>vr.663: a change from elsewhere shows in an open text box.</summary>
    static IEnumerator TextRowFollows(List<string> fails, List<string> notes)
    {
        var item = SettingsWindow
            .On(GuideRows.Menu)
            .List.Items.FirstOrDefault(i => i.Setting is TextRow);
        if (item == null)
        {
            notes.Add("no text row to change from outside");
            yield break;
        }
        var entry = ((TextRow)item.Setting).Entry;
        string was = entry.GetSerializedValue();
        entry.SetSerializedValue(was + "1");
        yield return null;
        var shown = PartOf<TMPro.TMP_InputField>(item).text;
        if (shown != ((TextRow)item.Setting).Value || shown == was)
            fails.Add($"{item.Id} shows '{shown}' after a change from outside");
        entry.SetSerializedValue(was);
    }

    /// <summary>vr.663: another mod's choices that change between two openings, in number and in words, and one that goes
    /// while its row is on show: a click then writes nothing, is refused, and the row shows the new list.</summary>
    IEnumerator ChangingChoices(SharedSettingsMenu menu, List<string> fails)
    {
        var setting = new ListStandIn(SettingsCategory.General, "Changing", "one", "two", "three");
        AddStandIn(setting);
        try
        {
            foreach (
                var choices in new[]
                {
                    new[] { "one", "two", "three" },
                    new[] { "north", "south" },
                    new[] { "a", "b", "c", "d", "e" },
                }
            )
            {
                setting.Choices = choices.ToList();
                yield return CloseAndOpen(menu);
                if (!stepOk)
                    yield break;
                yield return AllBuilt(menu);
                var shown = Row();
                if (!CaptionsOf(shown).SequenceEqual(choices, StringComparer.Ordinal))
                    fails.Add(
                        $"[{string.Join(", ", choices)}] is shown as [{string.Join(", ", CaptionsOf(shown))}]"
                    );
                if (DropdownOf(shown) != null != choices.Length > 3)
                    fails.Add($"{choices.Length} choices are drawn as the wrong control");
            }
            setting.Choices = new List<string> { "a", "b", "c", "d" };
            int writes = setting.Writes;
            float since = CueMark();
            PickChoice(Row(), 2);
            yield return Frames(2);
            if (setting.Writes != writes)
                fails.Add("a click on a list that changed wrote a choice");
            if (
                CueLog.Capture.Quiet(false, since, out _)
                && CueLog.Capture.Quiet(true, since, out _)
            )
                fails.Add("a click on a list that changed was not refused");
            if (!CaptionsOf(Row()).SequenceEqual(setting.Choices, StringComparer.Ordinal))
                fails.Add("a row whose list changed under a click does not show the new list");
        }
        finally
        {
            StandInsRestore();
        }

        SettingItem Row() =>
            SettingsWindow.On(menu).List.Items.First(i => ReferenceEquals(i.Setting, setting));
    }

    /// <summary>
    /// vr.663: five settings of other mods that cannot be drawn, each in its own way, stand ahead of every section of the
    /// mod. Each is a plain row with its name and one line in the log, and every other row of the list is there and works.
    /// One that stops failing has its normal row at the next opening, and two settings of one class both have a row. A
    /// sixth, which throws when asked for its category, is left out, and the window opens without it.
    /// </summary>
    IEnumerator FaultySettings(SharedSettingsMenu menu, List<string> fails, List<string> notes)
    {
        const SettingsCategory at = SettingsCategory.General;
        var list = new ListStandIn(at, "Bad choices");
        list.Choices = null;
        var bad = new (Setting Setting, string Name)[]
        {
            (new StandIn(at, "No cell"), "No cell"),
            (new NamelessStandIn(at), nameof(NamelessStandIn)),
            (list, "Bad choices"),
            (new LockStandIn(at, "Bad lock"), "Bad lock"),
            (new StandIn(at, "Bad cell") { Cell = ThrowingCell() }, "Bad cell"),
        };
        var homeless = new HomelessStandIn(at);
        // The window still lists the stand-in of the check before this one.
        GuideRows.Rebuild();
        yield return Wait(FillSeconds);
        yield return AllBuilt(menu);
        int rowsBefore = SettingsWindow.On(menu).List.Items.Count;
        using var tap = new HoldLineTap("[ui.settings] Row ");
        holdTap = tap;
        BepInEx.Logging.Logger.Listeners.Add(tap);
        try
        {
            foreach (var (setting, _) in bad)
                AddStandIn(setting);
            // The game's own page throws on this one, and the window opens without it.
            AddStandIn(homeless);
            yield return CloseAndOpen(menu);
            if (!stepOk)
                yield break;
            yield return WaitFor(() => SettingsWindow.On(menu).List.Pending == 0, 2f);
            var window = SettingsWindow.On(menu);
            foreach (var (setting, name) in bad)
                PlainRow(window, setting, name);
            if (window.List.Items.Any(i => i.Setting == homeless))
                fails.Add("a setting that throws for its category has a row");
            foreach (var item in window.List.Items)
                if (item.Height <= 0f || item.View == null)
                    fails.Add(
                        $"{item.Id} has no row 2 s after faulty settings were listed before it"
                    );
            if (SettingsWindow.Broken)
                fails.Add("faulty settings took the window down");
            var turning = Bound("Comfort", "TurnMode");
            string was = turning.GetSerializedValue();
            ChoicesOf(RowOf(turning)).Find(b => !IsChosen(b)).onClick.Invoke();
            if (turning.GetSerializedValue() == was)
                fails.Add("with faulty settings in the list a row of Comfort does not work");
            turning.SetSerializedValue(was);
            window.List.ScrollTo(window.List.Items.First(i => i.Setting == bad[0].Setting));
            yield return Frames(60);
            yield return ShotAt("vr-663-plain-rows", CentreOf(menu.transform));

            list.Choices = new List<string> { "good", "again" };
            AddStandIn(
                new ListStandIn(at, "Twin", "one", "two")
                {
                    Choices = new() { "one", "two" },
                }
            );
            AddStandIn(new ListStandIn(at, "Twin 2", "one", "two"));
            yield return CloseAndOpen(menu);
            if (!stepOk)
                yield break;
            yield return AllBuilt(menu);
            window = SettingsWindow.On(menu);
            if (tap.Count != bad.Length)
                fails.Add($"{tap.Count} log lines for {bad.Length} faulty settings, want one each");
            if (
                !CaptionsOf(window.List.Items.First(i => i.Setting == list))
                    .SequenceEqual(list.Choices, StringComparer.Ordinal)
            )
                fails.Add("a setting that stopped failing keeps its plain row");
            int twins = window.List.Items.Count(i => i.Setting is ListStandIn);
            if (twins != 3)
                fails.Add($"{twins} rows for three settings of one class");
        }
        finally
        {
            BepInEx.Logging.Logger.Listeners.Remove(tap);
            holdTap = null;
            StandInsRestore();
        }
        yield return CloseAndOpen(menu);
        if (!stepOk)
            yield break;
        yield return AllBuilt(menu);
        int now = SettingsWindow.On(menu).List.Items.Count;
        if (now != rowsBefore)
            fails.Add($"{now} rows once the stand-ins are gone, before them {rowsBefore}");
        notes.Add($"{bad.Length} faulty settings, each a plain row");

        void PlainRow(SettingsWindow window, Setting setting, string name)
        {
            var item = window.List.Items.FirstOrDefault(i => i.Setting == setting);
            var label = TextOf(item, "Label");
            var red = TextOf(item, "Red");
            if (
                label == null
                || label.text != name
                || red == null
                || red.text != "Can't be shown here."
                || item.View.GetComponentInChildren<Selectable>(true) != null
            )
                fails.Add(
                    $"the faulty setting '{name}' has the label '{(label != null ? label.text : null)}' and the red line '{(red != null ? red.text : null)}'"
                );
            int views = window
                .List.Viewport.GetComponentsInChildren<SettingRow>(true)
                .Count(v => v.name == "Row " + item?.Id);
            if (views != 1)
                fails.Add($"the faulty setting '{name}' has {views} objects in the list");
        }
    }

    /// <summary>Waits up to 1.5 s (the 0.4 s quality debounce plus margin) for URP's sample count; a deferred renderer
    /// always has 1, and while the headset is hidden the apply waits, so that is a note.</summary>
    static IEnumerator UrpMsaa(int want, string what, List<string> fails, List<string> notes)
    {
        if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset urp)
        {
            notes.Add($"{what}: no URP asset");
            yield break;
        }
        if (Deferred(urp))
            want = 1;
        yield return WaitFor(() => urp.msaaSampleCount == want, 1.5f);
        if (urp.msaaSampleCount == want)
            notes.Add($"{what}: URP MSAA {want}");
        else if (RenderDriver.IdlePacing)
            notes.Add($"{what}: not checked: headset hidden");
        else
            fails.Add($"{what}: URP MSAA {urp.msaaSampleCount}, want {want}");
    }

    /// <summary>Counts the log lines that hold a text while added to the log: RenderDriver's "held at 1 while foveated
    /// rendering is on" unless told otherwise.</summary>
    sealed class HoldLineTap : ILogListener
    {
        readonly string wanted;
        int count;

        public HoldLineTap(string wanted = "held at 1 while foveated rendering") =>
            this.wanted = wanted;

        public int Count => Volatile.Read(ref count);

        public void LogEvent(object sender, LogEventArgs eventArgs)
        {
            if (
                eventArgs.Data?.ToString() is { } text
                && text.Contains(wanted, StringComparison.Ordinal)
            )
                Interlocked.Increment(ref count);
        }

        public void Dispose() { }
    }
}
