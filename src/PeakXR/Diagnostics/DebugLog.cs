using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Threading;
using BepInEx;
using BepInEx.Logging;
using PeakXR.Core;
using UnityEngine;

namespace PeakXR.Diagnostics;

/// <summary>
/// The always-on history a bug report is made from: the last PeakXR log lines, Unity errors with their stacks, the
/// last refusals, markers and grip decisions. Every write stores a reference or a few value fields in a preallocated
/// <see cref="Ring{T}"/> (the logged string already exists), so normal play pays almost nothing. Attached from
/// <c>Plugin.Awake</c>, before any feature logs. Under <c>Debug.Mode</c> it also writes <c>PeakXR-trace.log</c> the way
/// the self-test does, formatted, redacted and flushed on a background thread so logging calls never wait on the disk,
/// and keeps Debug-level lines. Uncaught exceptions from PeakXR code
/// are copied to the BepInEx log (<see cref="ExceptionDigest"/>), since on some setups only Player.log has them.
/// </summary>
internal static class DebugLog
{
    public const int LogLines = 500;
    public const int UnityErrors = 100;
    public const int RefusalCount = 50;
    public const int MarkerCount = 50;

    private static readonly object Gate = new();
    private static readonly Ring<LogEntry> Lines = new(LogLines);
    private static readonly Ring<LogEntry> Errors = new(UnityErrors);

    /// <summary>Uncaught exceptions with PeakXR frames copied to the BepInEx log, under <see cref="Gate"/>.</summary>
    private static readonly ExceptionDigest Digest = new();
    public static readonly Ring<RefusalEntry> Refusals = new(RefusalCount);
    public static readonly Ring<MarkerEntry> Markers = new(MarkerCount);

    /// <summary>The last grip decision per hand (0 left, 1 right) and its wall clock.</summary>
    public static readonly string[] GripNotes = new string[2];
    public static readonly long[] GripNoteWalls = new long[2];

    // Cached level names: LogLevel.ToString() would allocate on every line.
    private static readonly string[] LevelNames =
    {
        "Fatal",
        "Error",
        "Warning",
        "Message",
        "Info",
        "Debug",
    };

    private static bool attached;

    // The trace sink. All three are read and written only under Gate; the writer belongs to traceThread.
    private static BlockingCollection<TraceLine> traceQueue;
    private static Thread traceThread;

    /// <summary>Set at quit or after a write failure, so the file is never reopened (and truncated) later.</summary>
    private static bool traceClosed;

    private readonly record struct TraceLine(long Wall, string Level, string Data);

    /// <summary>The bug report's names (<see cref="BugReport.Names"/>) for the trace file's privacy pass, swapped
    /// whole from the main thread by <see cref="DebugDriver"/>, since log lines arrive on any thread.</summary>
    public static volatile System.Collections.Generic.KeyValuePair<string, string>[] TraceNames =
    {
        new(Environment.UserName, "[user]"),
    };

    /// <summary><c>Debug.Mode</c>: the verbose traces run. Read on hot paths, so a plain field.</summary>
    public static bool Verbose;

    /// <summary>The self-test's own trace listener writes PeakXR-trace.log; debug mode then leaves the file to it.</summary>
    private static bool SelfTestTrace =>
        Array.IndexOf(Environment.GetCommandLineArgs(), "-peakxr-selftest") >= 0;

    public static string TracePath => Path.Combine(Paths.BepInExRootPath, "PeakXR-trace.log");

    public static void Attach()
    {
        if (attached)
            return;
        attached = true;
        // BepInEx's Logger owns registered listeners and disposes them at shutdown.
#pragma warning disable CA2000
        BepInEx.Logging.Logger.Listeners.Add(new Listener());
#pragma warning restore CA2000
        Application.logMessageReceivedThreaded += OnUnityLog;
    }

    /// <summary>Turns the verbose traces and the trace file on or off. The file opens once per session (truncated),
    /// so switching debug mode off and on again appends; after quit it stays closed.</summary>
    public static void SetVerbose(bool on)
    {
        lock (Gate)
        {
            Verbose = on;
            if (on && traceQueue == null && !traceClosed && !SelfTestTrace)
            {
                try
                {
                    // Open for the whole session on purpose; written and flushed on a background thread whenever its
                    // queue drains, so a crash loses at most the lines still queued.
#pragma warning disable S2930, CA2000 // the trace thread owns and disposes the writer
                    var writer = new StreamWriter(TracePath, append: false, Encoding.UTF8, 65536)
                    {
                        AutoFlush = false,
                    };
#pragma warning restore S2930, CA2000
                    var queue = new BlockingCollection<TraceLine>();
                    traceQueue = queue;
                    traceThread = new Thread(() => WriteTrace(writer, queue))
                    {
                        IsBackground = true,
                        Name = "PeakXR trace",
                    };
                    traceThread.Start();
                    // Opens at most once per session (traceClosed blocks a reopen), so this registers once.
                    Application.quitting += CloseTrace;
                }
                catch (IOException e)
                {
                    Plugin.Log.LogWarning(
                        UserPath.Redact($"[debug] could not open {TracePath}: {e.Message}")
                    );
                }
            }
        }
    }

    /// <summary>Ends the trace file: no more lines are queued, the thread drains and disposes the writer. Idempotent,
    /// called at quit and from the listener's dispose; whichever runs second returns at once.</summary>
    private static void CloseTrace()
    {
        BlockingCollection<TraceLine> q;
        Thread t;
        lock (Gate)
        {
            traceClosed = true;
            q = traceQueue;
            t = traceThread;
            // Nulled under the same lock producers Add under, so no Add can follow CompleteAdding.
            traceQueue = null;
            traceThread = null;
        }
        if (q == null)
            return;
        q.CompleteAdding();
        // On a Join timeout the queue is left for the process to drop.
        if (t == null || t.Join(1000))
            q.Dispose();
    }

    /// <summary>The trace thread: formats, redacts and writes queued lines, flushing whenever the queue drains.</summary>
    private static void WriteTrace(StreamWriter w, BlockingCollection<TraceLine> q)
    {
        try
        {
            foreach (var l in q.GetConsumingEnumerable())
            {
                // TraceNames is swapped whole (volatile reference to an array never mutated), so one read is safe.
                w.WriteLine(
                    $"{new DateTime(l.Wall):HH:mm:ss.fff} [{l.Level}] {BugReportText.Redact(l.Data, TraceNames)}"
                );
                if (q.Count == 0)
                    w.Flush();
            }
        }
        catch (Exception ex)
        {
            // Any failure (a full disk, a lost file, a bad line) drops the file sink; producers stop adding so the
            // queue cannot grow, and an exception never escapes the thread.
            lock (Gate)
            {
                if (traceQueue == q)
                {
                    traceQueue = null;
                    traceThread = null;
                    traceClosed = true;
                }
            }
            // Outside the lock: OnUnityLog takes Gate on this thread.
            UnityEngine.Debug.LogWarning(
                $"[PeakXR] {TracePath} stopped (write failed: {ex.Message})"
            );
        }
        finally
        {
            w.Dispose();
        }
    }

    public static void Refusal(bool left, DenyReason reason, Vector3 at)
    {
        var e = new RefusalEntry
        {
            Wall = DateTime.Now.Ticks,
            Left = left,
            Reason = reason,
            At = new System.Numerics.Vector3(at.x, at.y, at.z),
        };
        lock (Gate)
            Refusals.Add(e);
    }

    /// <summary>A grip decision note (the string is built once per grip press by its owner); logged in debug mode.</summary>
    public static void GripNote(bool left, string note)
    {
        int i = left ? 0 : 1;
        GripNotes[i] = note;
        GripNoteWalls[i] = DateTime.Now.Ticks;
        if (Verbose)
            Plugin.Log.LogInfo("[interact.physical] " + note);
    }

    /// <summary>Drops marker n into the ring and the log (so the trace and log.txt show it in place).</summary>
    public static int Mark(string note)
    {
        int n;
        lock (Gate)
        {
            n = (int)Markers.Total + 1;
            Markers.Add(
                new MarkerEntry
                {
                    Wall = DateTime.Now.Ticks,
                    Number = n,
                    Note = note,
                }
            );
        }
        Plugin.Log.LogMessage(
            $"[debug] ===== marker #{n}: something happened here{(note != null ? " (" + note + ")" : "")} ====="
        );
        return n;
    }

    /// <summary>Copies of the rings for a report, oldest first.</summary>
    public static void Snapshot(
        out LogEntry[] lines,
        out LogEntry[] errors,
        out RefusalEntry[] refusals,
        out MarkerEntry[] markers
    )
    {
        lock (Gate)
        {
            lines = Lines.ToArray();
            errors = Errors.ToArray();
            refusals = Refusals.ToArray();
            markers = Markers.ToArray();
        }
    }

    private static void OnUnityLog(string condition, string stackTrace, LogType type)
    {
        if (type is not (LogType.Error or LogType.Exception or LogType.Assert))
            return;
        var e = new LogEntry
        {
            Wall = DateTime.Now.Ticks,
            Level =
                type == LogType.Exception ? "Exception"
                : type == LogType.Assert ? "Assert"
                : "Error",
            Data = condition,
            Stack = stackTrace,
        };
        int seen = 0;
        lock (Gate)
        {
            Errors.Add(e);
            if (type == LogType.Exception && ExceptionDigest.IsOurs(stackTrace))
                seen = Digest.Record(stackTrace);
        }
        // Outside the lock: our own listener takes it again. BepInEx may not reach Player.log's exceptions at all.
        if (seen == 1)
            Plugin.Log.LogError($"[debug] uncaught exception: {condition}\n{stackTrace}");
        else if (seen > 1)
            Plugin.Log.LogError($"[debug] uncaught exception seen {seen} times: {condition}");
    }

    private static string LevelName(LogLevel level) =>
        (level & LogLevel.Fatal) != 0 ? LevelNames[0]
        : (level & LogLevel.Error) != 0 ? LevelNames[1]
        : (level & LogLevel.Warning) != 0 ? LevelNames[2]
        : (level & LogLevel.Message) != 0 ? LevelNames[3]
        : (level & LogLevel.Info) != 0 ? LevelNames[4]
        : LevelNames[5];

    private sealed class Listener : ILogListener
    {
        public void LogEvent(object sender, LogEventArgs eventArgs)
        {
            if (eventArgs.Source.SourceName != MyPluginInfo.PLUGIN_NAME)
                return;
            bool debug = (eventArgs.Level & LogLevel.Debug) != 0;
            if (debug && !Verbose)
                return;
            var e = new LogEntry
            {
                Wall = DateTime.Now.Ticks,
                Level = LevelName(eventArgs.Level),
                Data = eventArgs.Data,
            };
            lock (Gate)
            {
                Lines.Add(e);
                // ToString stays here; formatting, redaction and I/O run on the trace thread.
                if (Verbose && traceQueue != null)
                    traceQueue.Add(new TraceLine(e.Wall, e.Level, eventArgs.Data?.ToString()));
            }
        }

        public void Dispose() => CloseTrace();
    }
}
