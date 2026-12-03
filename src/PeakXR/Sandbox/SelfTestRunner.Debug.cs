using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using BepInEx;
using PeakXR.Core;
using PeakXR.Diagnostics;
using PeakXR.Framework;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary><c>04b-bug-report</c>: debug.report saves a complete, well-formed report folder.</summary>
internal sealed partial class SelfTestRunner
{
    // A BepInEx log header, "[Info   :    PeakXR] ..."; a line without one continues the previous header's source.
    static readonly Regex LogHeader = new(
        @"^\[[A-Za-z]+\s*:\s*(?<source>[^\]]*)\]",
        RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1)
    );

    /// <summary>
    /// Turns <c>Debug.Mode</c> on; in VR holds an apple for 0.5 s and drops it, so poses.csv must show it in the held
    /// column before the drop and never after (#154). Then drops a marker, waits 1.5 s (so the pose recorder fills)
    /// and saves a report from code. The folder must hold report.txt (its header, the build section and the marker),
    /// log.txt (the marker line), config.cfg (the Debug section), a PNG screenshot and, in VR, poses.csv with the
    /// recorder's header and full rows. No name from <see cref="BugReport.Names"/> may stand as a whole word in
    /// report.txt, log.txt or a held field, whatever its length (#170), and no PeakXR line in BepInEx's LogOutput.log
    /// may carry a home folder account or the OS user name (#155). The setting goes back; the apple is swept.
    /// </summary>
    IEnumerator BugReportCheck()
    {
        if (!FeatureManager.IsActive<DebugFeature>())
        {
            Fail("debug.report not active");
            yield break;
        }
        bool modeBefore = DebugFeature.Mode.Value;
        DebugFeature.Mode.Value = true;
        SnapshotItems();
        try
        {
            var hold = new HeldSpan();
            if (VRSession.Active)
            {
                hold.From = Time.unscaledTime;
                yield return GiveAndHold(FindItem(SandboxActions.Items, AppleFragment));
                if (!stepOk)
                    yield break;
                yield return Wait(0.5f);
                var held = HeldItem();
                if (held == null)
                {
                    Fail("setup: the given apple left the hand before the drop");
                    yield break;
                }
                hold.Name = held.name;
                hold.Until = Time.unscaledTime;
                yield return DropHeld();
                if (!stepOk)
                    yield break;
                hold.DropAt = Time.unscaledTime;
            }
            int marker = DebugLog.Mark("self-test");
            yield return Wait(1.5f);
            int before = BugReport.Finished;
            if (!BugReport.Save(false, Vector3.zero, "self-test"))
            {
                Fail($"the report did not start: {BugReport.LastError ?? "busy"}");
                yield break;
            }
            yield return Until(
                () => BugReport.Finished > before,
                10f,
                "the report was not written within 10 s"
            );
            if (!stepOk)
                yield break;
            var dir = BugReport.LastFolder;
            if (BugReport.LastError != null)
            {
                Fail($"{UserPath.Redact(dir)}: {BugReport.LastError}");
                yield break;
            }
            var shot = Path.Combine(dir, "screenshot.png");
            yield return WaitFor(() => File.Exists(shot) && new FileInfo(shot).Length > 8, 5f);
            CheckReportFiles(dir, marker, hold);
        }
        finally
        {
            DebugFeature.Mode.Value = modeBefore;
            // 04b runs under Run, which neither despawns nor sweeps: the dropped apple is a new world instance.
            Despawn();
            SweepNewItems();
        }
    }

    /// <summary>The apple's hold in 04b, in <c>Time.unscaledTime</c> (poses.csv's t); <see cref="Name"/> null in flat.</summary>
    struct HeldSpan
    {
        public string Name;
        public float From;
        public float Until;
        public float DropAt;
    }

    void CheckReportFiles(string dir, int marker, HeldSpan hold)
    {
        string Read(string name)
        {
            var p = Path.Combine(dir, name);
            return File.Exists(p) ? File.ReadAllText(p) : null;
        }
        var text = Read("report.txt");
        var log = Read("log.txt");
        var config = Read("config.cfg");
        var poses = Read("poses.csv");
        var shot = Path.Combine(dir, "screenshot.png");
        if (text == null || !text.StartsWith("PeakXR bug report\n", StringComparison.Ordinal))
            Fail("report.txt missing or without its header");
        else if (!text.Contains("[Build]\nmod: PeakXR ") || !text.Contains($"#{marker} "))
            Fail("report.txt lacks the build section or the marker");
        if (log == null || !log.Contains($"marker #{marker}"))
            Fail("log.txt missing or without the marker line");
        if (config == null || !config.Contains("[Debug]"))
            Fail("config.cfg missing or without the Debug section");
        if (!IsPng(shot))
            Fail("screenshot.png missing or not a PNG");
        var lines = poses?.Split('\n');
        if (VRSession.Active)
        {
            int columns = PoseCsv.Header.Split(',').Length;
            if (lines == null || lines.Length < 6 || lines[0] != PoseCsv.Header)
                Fail(
                    $"poses.csv missing, without its header or under 5 rows ({lines?.Length ?? 0} lines)"
                );
            else if (lines[1].Split(',').Length < columns)
                Fail($"poses.csv row has {lines[1].Split(',').Length} columns, header {columns}");
            else if (hold.Name != null)
                CheckHeldColumn(lines, hold);
        }
        var names = BugReport.Names();
        CheckNames(names, text, log, lines);
        var logNote = CheckLogOutput(names);
        Note(
            $"{UserPath.Redact(dir)}: report {text?.Length ?? 0} B, log {log?.Length ?? 0} B, poses {poses?.Length ?? 0} B{(logNote != null ? "; " + logNote : "")}"
        );
    }

    /// <summary>The held column follows the hand: the apple before the drop (the control), empty 0.2 s after it (#154:
    /// a destroyed item compared equal to null, so the old name stayed).</summary>
    void CheckHeldColumn(string[] lines, HeldSpan hold)
    {
        bool seen = false;
        float keptFor = -1f;
        for (int i = 1; i < lines.Length; i++)
        {
            if (!PoseRow(lines[i], out float t, out string held))
                continue;
            if (t >= hold.From && t <= hold.Until && held == hold.Name)
                seen = true;
            if (t >= hold.DropAt + 0.2f && held.Length > 0)
                keptFor = t - hold.DropAt;
        }
        if (!seen)
            Fail(
                $"poses.csv never shows the held {hold.Name} before the drop: the held check proves nothing"
            );
        else if (keptFor >= 0f)
            Fail($"poses.csv keeps {hold.Name} in held {keptFor:0.0} s after the drop (#154)");
    }

    /// <summary>A poses.csv row's t (column 1) and held (the last field, RFC 4180 quoted when it holds a comma or a
    /// quote, empty when the row ends in a comma).</summary>
    static bool PoseRow(string row, out float t, out string held)
    {
        held = "";
        int a = row.IndexOf(',');
        int b = a < 0 ? -1 : row.IndexOf(',', a + 1);
        if (
            b < 0
            || !float.TryParse(
                row.AsSpan(a + 1, b - a - 1),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out t
            )
        )
        {
            t = 0f;
            return false;
        }
        if (!row.EndsWith('"'))
        {
            held = row.Substring(row.LastIndexOf(',') + 1);
            return true;
        }
        // Walk back from the closing quote over doubled quotes to the opening one.
        int i = row.Length - 2;
        while (i > b && (row[i] != '"' || row[i - 1] == '"'))
            i -= row[i] == '"' ? 2 : 1;
        held = row.Substring(i + 1, row.Length - i - 2).Replace("\"\"", "\"");
        return true;
    }

    /// <summary>Every name of any length, judged as the redactor does (a whole word, #170), in report.txt and log.txt
    /// once the labels it wrote are taken out, and in poses.csv's held fields, which the report does not redact. The
    /// failure names the label, never the name.</summary>
    void CheckNames(KeyValuePair<string, string>[] names, string text, string log, string[] poses)
    {
        string Unlabelled(string s)
        {
            if (s == null)
                return null;
            foreach (var kv in names)
                if (!string.IsNullOrEmpty(kv.Value))
                    s = s.Replace(kv.Value, "", StringComparison.Ordinal);
            return s.Replace("[steam id]", "", StringComparison.Ordinal);
        }
        text = Unlabelled(text);
        log = Unlabelled(log);
        foreach (var kv in names)
        {
            if (string.IsNullOrEmpty(kv.Key))
                continue;
            string file = null;
            if (text != null && HasWord(text, kv.Key))
                file = "report.txt";
            else if (log != null && HasWord(log, kv.Key))
                file = "log.txt";
            else if (poses != null)
                for (int i = 1; i < poses.Length && file == null; i++)
                    if (PoseRow(poses[i], out _, out var held) && HasWord(held, kv.Key))
                        file = "poses.csv";
            if (file != null)
            {
                Fail($"{file} carries the name of {kv.Value}");
                return;
            }
        }
    }

    /// <summary>The redactor's word rule (BugReportText.ReplaceWord): no letter or digit on either side.</summary>
    static bool HasWord(string text, string word) =>
        Regex.IsMatch(
            text,
            $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(word)}(?![\p{{L}}\p{{N}}])",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1)
        );

    /// <summary>
    /// Reads BepInEx's LogOutput.log line by line (shared, BepInEx keeps it open for writing; on disk as of its last
    /// flush): no PeakXR line may hold a home folder account <see cref="UserPath.Redact"/> would replace, nor the OS
    /// user name as a whole word outside "[user]" and the plugin's own GUID (#155). Returns the note, or null after a Fail.
    /// </summary>
    string CheckLogOutput(KeyValuePair<string, string>[] names)
    {
        var user = Environment.UserName;
        int n = 0;
        int ours = 0;
        int redacted = 0;
        string source = null;
        try
        {
            using var stream = new FileStream(
                Path.Combine(Paths.BepInExRootPath, "LogOutput.log"),
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite
            );
            using var reader = new StreamReader(stream);
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                n++;
                var header = LogHeader.Match(line);
                if (header.Success)
                    source = header.Groups["source"].Value.Trim();
                if (source == null || !source.StartsWith("PeakXR", StringComparison.Ordinal))
                    continue;
                ours++;
                bool marked = line.Contains("[user]");
                if (marked)
                    redacted++;
                // The plugin's own GUID (its cfg file name) is never a user name.
                string words = line.Replace(MyPluginInfo.PLUGIN_GUID, "", StringComparison.Ordinal);
                if (marked)
                    words = words.Replace("[user]", "", StringComparison.Ordinal);
                if (
                    UserPath.Redact(line) != line
                    || (!string.IsNullOrEmpty(user) && HasWord(words, user))
                )
                {
                    Fail(
                        $"LogOutput.log line {n} from {source} carries a user name: {BugReportText.Redact(line, names)}"
                    );
                    return null;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Fail($"could not read LogOutput.log: {e.Message}");
            return null;
        }
        if (ours == 0)
        {
            Fail("LogOutput.log has no PeakXR lines");
            return null;
        }
        return $"LogOutput.log {ours} PeakXR lines, {redacted} with [user]";
    }

    static bool IsPng(string path)
    {
        if (!File.Exists(path))
            return false;
        var head = new byte[8];
        using (var f = File.OpenRead(path))
            if (f.Read(head, 0, 8) != 8)
                return false;
        return head[0] == 0x89
            && head[1] == (byte)'P'
            && head[2] == (byte)'N'
            && head[3] == (byte)'G';
    }
}
