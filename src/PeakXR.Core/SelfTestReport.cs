using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PeakXR.Core;

/// <summary>
/// Results of the unattended in-game self-test (<c>-peakxr-selftest</c>). Nobody watches that run, so each
/// step keeps its outcome, duration and the first log line it caused; the plugin writes <see cref="Line"/>
/// per step to a file the orchestrator reads afterwards. A logged exception fails the step; a logged error
/// is only reported, because the game logs harmless errors. PeakXR's own errors (<see cref="ModError"/>) fail the
/// step like an exception, its warnings show in the step line. Whatever is logged while no step runs (a step's end
/// shots, the housekeeping between steps) fails nothing but is counted, named by the step it followed
/// (<see cref="SummaryModLine"/>), so no error goes unseen. A SKIP whose note starts with <see cref="SetupMark"/> means
/// the step applies but could not arrange its fixture; every other SKIP means the step does not apply here. A partial
/// pass is a PASS whose note says a phase did not run (<see cref="IsPartial"/>); it still counts as a pass.
/// </summary>
public sealed class SelfTestReport
{
    public sealed class StepResult
    {
        public string Id;
        public bool Passed;
        public bool Skipped;
        public float Seconds;
        public string Note;
        public string FirstLog;

        /// <summary>The world scale the step ran at (<see cref="ScaleNote"/>), null outside VR.</summary>
        public string Scale;
        internal bool SawException;
        internal string Vanilla;
        internal string ModError;
        internal int Warnings;
        internal string FirstWarning;
        internal int Problems;
        internal string LastProblem;
    }

    readonly List<StepResult> steps = new List<StepResult>();
    StepResult current;
    float startTime;

    public IReadOnlyList<StepResult> Steps => steps;

    public int Passed { get; private set; }

    public int Failed { get; private set; }

    /// <summary>Steps recorded as SKIP: neither passed nor failed.</summary>
    public int Skipped => steps.Count - Passed - Failed;

    /// <summary>Leads a SKIP note when the step applies but its fixture could not be arranged (a walk, a clear spot,
    /// a peer's answer); <see cref="Totals"/> counts those apart from steps that do not apply here.</summary>
    public const string SetupMark = "could not set up: ";

    static readonly string[] PartialWords = { "not tested", "not tried", "not checked", "skipped" };

    /// <summary><paramref name="why"/> marked as a could-not-set-up SKIP, once.</summary>
    public static string CouldNotSetUp(string why) =>
        why != null && why.StartsWith(SetupMark, StringComparison.Ordinal) ? why : SetupMark + why;

    /// <summary>Whether a PASS note says one of the step's phases did not run, which makes the pass partial.</summary>
    public static bool IsPartial(string note)
    {
        if (note == null)
            return false;
        foreach (var word in PartialWords)
            if (note.Contains(word, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    /// <summary><c>P pass, F fail, S skip (A not applicable, B could not set up), N partial pass</c> for the summary.</summary>
    public string Totals()
    {
        int skipped = 0,
            setup = 0,
            partial = 0;
        foreach (var s in steps)
        {
            if (s.Skipped)
            {
                skipped++;
                if (s.Note != null && s.Note.StartsWith(SetupMark, StringComparison.Ordinal))
                    setup++;
            }
            else if (s.Passed && IsPartial(s.Note))
                partial++;
        }
        return string.Format(
            CultureInfo.InvariantCulture,
            "{0} pass, {1} fail, {2} skip ({3} not applicable, {4} could not set up), {5} partial pass",
            Passed,
            Failed,
            skipped,
            skipped - setup,
            setup,
            partial
        );
    }

    /// <summary>Exceptions logged, in a step or between steps, whose stack has no PeakXR frame beyond the harness.</summary>
    public int VanillaExceptions { get; private set; }

    /// <summary>The game's Steam ticket request failing while Steam is offline: it retries every frame
    /// (SteamAuthTicketService.cs:42, :97-98), so counting it as a vanilla exception would flood the steps that
    /// check for new ones. Kept apart, not dropped.</summary>
    public int OfflineTicketExceptions { get; private set; }

    /// <summary>PeakXR warnings logged while a step ran.</summary>
    public int ModWarnings { get; private set; }

    /// <summary>PeakXR errors and warnings logged between steps: they fail nothing, the summary shows them.</summary>
    public int StrayModErrors { get; private set; }

    public int StrayModWarnings { get; private set; }

    /// <summary>Exceptions that are not vanilla, and logged errors, between steps: counted like
    /// <see cref="StrayModErrors"/>.</summary>
    public int StrayExceptions { get; private set; }

    public int StrayErrors { get; private set; }

    string firstStrayModError;
    string firstStrayException;
    string firstStrayError;

    static readonly string[] HarnessPrefixes =
    {
        "[selftest",
        "[mptest",
        "[sandbox",
        "[progress-guard]",
    };

    /// <summary>The running step's id, or null between steps.</summary>
    public string CurrentId => current?.Id;

    /// <summary>PeakXR exceptions and errors logged so far in the running step, each counted (the step verdict keeps
    /// only the first): the setting sweep tells which key's flip caused one. 0 between steps.</summary>
    public int CurrentProblems => current?.Problems ?? 0;

    /// <summary>First line of the running step's latest counted problem, or null.</summary>
    public string CurrentLastProblem => current?.LastProblem;

    /// <summary>
    /// Where a stack trace threw, for a one-line step note: the first frame that is not Unity's throw helper
    /// (which tops every null-object exception and says nothing), and, when that frame is engine code, the first
    /// PeakXR frame below it, joined with " &lt; ". Empty for no trace.
    /// </summary>
    public static string ThrowSite(string stackTrace)
    {
        if (string.IsNullOrWhiteSpace(stackTrace))
            return "";
        string site = null;
        foreach (var raw in stackTrace.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.Contains("UnityEngine.Bindings.ThrowHelper"))
                continue;
            if (site == null)
            {
                site = line;
                if (line.Contains("PeakXR."))
                    return site;
            }
            else if (line.Contains("PeakXR."))
                return site + " < " + line;
        }
        return site ?? FirstLine(stackTrace);
    }

    public void Begin(string id, float time)
    {
        current = new StepResult { Id = id };
        startTime = time;
    }

    /// <summary>
    /// Attribute a logged exception to the running step; it fails the step, unless its
    /// <paramref name="stackTrace"/> shows it came from the game (see <see cref="IsVanilla"/>). Between steps it is
    /// counted (<see cref="StrayExceptions"/>).
    /// </summary>
    public void Exception(string message, string stackTrace = null)
    {
        if (IsVanilla(stackTrace))
        {
            if (stackTrace.Contains("GetSteamAuthTicket"))
            {
                OfflineTicketExceptions++;
                return;
            }
            VanillaExceptions++;
            if (current != null)
                current.Vanilla ??= FirstLine(message);
            return;
        }
        if (current == null)
        {
            StrayExceptions++;
            firstStrayException ??= Stray(message);
            return;
        }
        current.SawException = true;
        CountProblem(message);
        Keep(message);
    }

    /// <summary>
    /// Whether a BepInEx line is one of PeakXR's own that a step answers for (<see cref="ModError"/>,
    /// <see cref="ModWarning"/>): sources <c>PeakXR</c> and <c>PeakXR.*</c>, not the preloader. Left out: the
    /// harness's own lines, since a step that fails already says why; DebugLog's <c>[debug] uncaught exception</c>
    /// copies of Unity exceptions, which <see cref="Exception"/> already judged with the vanilla rule; and
    /// <c>[xr.bootstrap]</c> errors, which only happen while VR starts and which vr.00-session judges.
    /// </summary>
    public static bool IsModLine(string source, string text, bool error)
    {
        if (
            source == null
            || string.IsNullOrEmpty(text)
            || !(
                source == "PeakXR"
                || (
                    source.StartsWith("PeakXR.", StringComparison.Ordinal)
                    && source != "PeakXR.Preloader"
                )
            )
            || text.StartsWith("[debug] uncaught exception", StringComparison.Ordinal)
            || (error && text.StartsWith("[xr.bootstrap]", StringComparison.Ordinal))
        )
            return false;
        foreach (var prefix in HarnessPrefixes)
            if (text.StartsWith(prefix, StringComparison.Ordinal))
                return false;
        return true;
    }

    /// <summary>
    /// True when the stack has frames but none from PeakXR other than the harness's own call path, so the
    /// game threw it (vanilla bugs such as <c>ItemOptimizer</c> on a spawned stone). No stack: not vanilla.
    /// </summary>
    public static bool IsVanilla(string stackTrace)
    {
        if (string.IsNullOrWhiteSpace(stackTrace))
            return false;
        foreach (var line in stackTrace.Split('\n'))
        {
            if (
                line.Contains("PeakXR.")
                && !line.Contains("PeakXR.Sandbox.SandboxActions")
                && !line.Contains("PeakXR.Sandbox.SelfTestRunner")
                // Unity prints the runner's coroutine state machines without the outer class.
                && !line.Contains("PeakXR.Sandbox.<")
            )
                return false;
        }
        return true;
    }

    static string FirstLine(string text)
    {
        if (text == null)
            return "";
        int nl = text.IndexOf('\n');
        return (nl >= 0 ? text.Substring(0, nl) : text).Trim();
    }

    /// <summary>
    /// A PeakXR error: fails the running step at <see cref="End"/> or <see cref="Skip"/> with the note prefix
    /// <c>PeakXR error: &lt;first line&gt;</c>; between steps it only counts (<see cref="StrayModErrors"/>).
    /// </summary>
    public void ModError(string message)
    {
        if (current == null)
        {
            StrayModErrors++;
            firstStrayModError ??= Stray(message);
            return;
        }
        current.ModError ??= FirstLine(message);
        CountProblem(message);
    }

    void CountProblem(string message)
    {
        current.Problems++;
        current.LastProblem = FirstLine(message);
    }

    /// <summary><c>after &lt;step&gt;: &lt;first line&gt;</c>, the step a between-steps line followed.</summary>
    string Stray(string message) =>
        (steps.Count > 0 ? "after " + steps[steps.Count - 1].Id : "before any step")
        + ": "
        + FirstLine(message);

    /// <summary>A PeakXR warning: shown in the running step's line as <c>warn: N (first)</c>; never fails.</summary>
    public void ModWarning(string message)
    {
        if (current == null)
        {
            StrayModWarnings++;
            return;
        }
        ModWarnings++;
        current.Warnings++;
        current.FirstWarning ??= FirstLine(message);
    }

    /// <summary><c>mod-warnings: N, mod-errors-between-steps: M (after step: first), exceptions-between-steps: ...,
    /// errors-between-steps: ...</c> for the summary.</summary>
    public string SummaryModLine() =>
        "mod-warnings: "
        + (ModWarnings + StrayModWarnings).ToString(CultureInfo.InvariantCulture)
        + Count(", mod-errors-between-steps: ", StrayModErrors, firstStrayModError)
        + Count(", exceptions-between-steps: ", StrayExceptions, firstStrayException)
        + Count(", errors-between-steps: ", StrayErrors, firstStrayError);

    static string Count(string label, int n, string first) =>
        label
        + n.ToString(CultureInfo.InvariantCulture)
        + (first != null ? " (" + first + ")" : "");

    static string WithModError(StepResult s, string note) =>
        "PeakXR error: " + s.ModError + (string.IsNullOrEmpty(note) ? "" : "; " + note);

    /// <summary>Attribute a logged error to the running step; reported only. Between steps it is counted.</summary>
    public void Error(string message)
    {
        if (current != null)
        {
            Keep(message);
            return;
        }
        StrayErrors++;
        firstStrayError ??= Stray(message);
    }

    void Keep(string message)
    {
        if (current.FirstLog != null || string.IsNullOrEmpty(message))
            return;
        int nl = message.IndexOf('\n');
        current.FirstLog = (nl >= 0 ? message.Substring(0, nl) : message).Trim();
    }

    public void End(bool passed, float time, string note)
    {
        if (current == null)
            return;
        current.Passed = passed && !current.SawException && current.ModError == null;
        current.Seconds = time - startTime;
        current.Note = current.ModError != null ? WithModError(current, note) : note;
        if (current.Passed)
            Passed++;
        else
            Failed++;
        steps.Add(current);
        current = null;
    }

    /// <summary>
    /// Record a step that was not run (no standalone spawn path); counts as neither pass nor fail. A running step of
    /// that id keeps its first log line and vanilla note, and fails instead when it logged a PeakXR exception or error: a
    /// skip must not hide a bug that fired before the step gave up.
    /// </summary>
    public void Skip(string id, string note)
    {
        var s = current != null && current.Id == id ? current : new StepResult { Id = id };
        current = null;
        if (s.SawException)
        {
            s.Note = "skipped (" + note + ") after a PeakXR exception";
            Failed++;
        }
        else if (s.ModError != null)
        {
            s.Note = WithModError(s, "skipped (" + note + ")");
            Failed++;
        }
        else
        {
            s.Note = note;
            s.Skipped = true;
        }
        steps.Add(s);
    }

    /// <summary>A step's world scale for its line: <c>1.10</c>, or <c>0.97->1.10</c> when it changed during the step. The
    /// Auto scale is measured on the scout's first still stand on flat ground, which may come in any step (#367). Null with
    /// no rig at the end (<paramref name="to"/> 0).</summary>
    public static string ScaleNote(float from, float to)
    {
        if (to <= 0f)
            return null;
        string end = to.ToString("0.00", CultureInfo.InvariantCulture);
        string start = from.ToString("0.00", CultureInfo.InvariantCulture);
        return from <= 0f || start == end ? end : start + "->" + end;
    }

    /// <summary><c>id PASS|FAIL|SKIP 1.23s [scale 1.10] [note] [| first log line]</c>; the scale in its brackets, VR
    /// only.</summary>
    public string Line(int index)
    {
        var s = steps[index];
        var sb = new StringBuilder(s.Id)
            .Append(
                s.Skipped ? " SKIP "
                : s.Passed ? " PASS "
                : " FAIL "
            )
            .Append(s.Seconds.ToString("0.00", CultureInfo.InvariantCulture))
            .Append('s');
        if (s.Scale != null)
            sb.Append(" [scale ").Append(s.Scale).Append(']');
        if (!string.IsNullOrEmpty(s.Note))
            sb.Append(' ').Append(s.Note);
        if (s.Warnings > 0)
            sb.Append(" warn: ")
                .Append(s.Warnings.ToString(CultureInfo.InvariantCulture))
                .Append(" (")
                .Append(s.FirstWarning)
                .Append(')');
        if (s.Vanilla != null)
            sb.Append(" vanilla: ").Append(s.Vanilla);
        if (s.FirstLog != null)
            sb.Append(" | ").Append(s.FirstLog);
        return sb.ToString();
    }

    /// <summary>A file-name-safe form of a step or prefab name (letters, digits, '-' and '_').</summary>
    public static string SafeName(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
            sb.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
        return sb.ToString();
    }
}
