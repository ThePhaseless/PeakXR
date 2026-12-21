using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PeakXR.Core;

/// <summary>
/// One JSON object per line for the two-client test logs (<c>-peakxr-mptest</c> and the MpObserver plugin).
/// Unity's Mono has no JSON serializer we can rely on, and <c>tools/mp-check.sh</c> reads the lines with jq, so
/// this writes flat objects only and reads back the few keys the observer needs from the VR side's lines.
/// Shared as a source file by the observer, which must not reference PeakXR.
/// </summary>
public sealed class JsonLine
{
    readonly StringBuilder sb = new StringBuilder("{");
    bool first = true;

    public JsonLine Str(string key, string value)
    {
        Key(key);
        if (value == null)
            sb.Append("null");
        else
            Escape(sb, value);
        return this;
    }

    public JsonLine Num(string key, double value)
    {
        Key(key);
        sb.Append(Format(value));
        return this;
    }

    public JsonLine Bool(string key, bool value)
    {
        Key(key);
        sb.Append(value ? "true" : "false");
        return this;
    }

    public JsonLine Vec(string key, float x, float y, float z)
    {
        Key(key);
        sb.Append('[')
            .Append(Format(x))
            .Append(',')
            .Append(Format(y))
            .Append(',')
            .Append(Format(z))
            .Append(']');
        return this;
    }

    /// <summary>An already serialized value (an array or a nested <see cref="JsonLine"/>).</summary>
    public JsonLine Raw(string key, string json)
    {
        Key(key);
        sb.Append(json ?? "null");
        return this;
    }

    public override string ToString() => sb.ToString() + "}";

    void Key(string key)
    {
        if (!first)
            sb.Append(',');
        first = false;
        Escape(sb, key);
        sb.Append(':');
    }

    static string Format(double v) =>
        double.IsNaN(v) || double.IsInfinity(v)
            ? "null"
            : v.ToString("0.###", CultureInfo.InvariantCulture);

    static void Escape(StringBuilder sb, string s)
    {
        sb.Append('"');
        foreach (char ch in s)
        {
            switch (ch)
            {
                case '"':
                    sb.Append("\\\"");
                    break;
                case '\\':
                    sb.Append("\\\\");
                    break;
                case '\n':
                    sb.Append("\\n");
                    break;
                case '\r':
                    sb.Append("\\r");
                    break;
                case '\t':
                    sb.Append("\\t");
                    break;
                default:
                    if (ch < ' ')
                        sb.Append("\\u")
                            .Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        sb.Append(ch);
                    break;
            }
        }
        sb.Append('"');
    }

    /// <summary>The string value of a top-level <paramref name="key"/> written by this class, or null.</summary>
    public static string ReadString(string line, string key)
    {
        int i = ValueStart(line, key);
        if (i < 0 || i >= line.Length || line[i] != '"')
            return null;
        var text = new StringBuilder();
        for (i++; i < line.Length; i++)
        {
            char ch = line[i];
            if (ch == '"')
                return text.ToString();
            if (ch == '\\' && i + 1 < line.Length)
            {
                char e = line[++i];
                text.Append(
                    e switch
                    {
                        'n' => '\n',
                        'r' => '\r',
                        't' => '\t',
                        _ => e,
                    }
                );
            }
            else
                text.Append(ch);
        }
        return null;
    }

    public static bool TryReadNumber(string line, string key, out double value)
    {
        value = 0;
        int i = ValueStart(line, key);
        if (i < 0)
            return false;
        int end = i;
        while (end < line.Length && "+-.0123456789eE".Contains(line[end], StringComparison.Ordinal))
            end++;
        return end > i
            && double.TryParse(
                line.AsSpan(i, end - i),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out value
            );
    }

    internal static bool TryReadVec(string line, string key, out float x, out float y, out float z)
    {
        x = y = z = 0f;
        int i = ValueStart(line, key);
        if (i < 0 || i >= line.Length || line[i] != '[')
            return false;
        int end = line.IndexOf(']', i);
        if (end < 0)
            return false;
        var parts = line.Substring(i + 1, end - i - 1).Split(',');
        if (parts.Length != 3)
            return false;
        var f = new float[3];
        for (int k = 0; k < 3; k++)
        {
            if (
                !float.TryParse(
                    parts[k],
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out f[k]
                )
            )
                return false;
        }
        (x, y, z) = (f[0], f[1], f[2]);
        return true;
    }

    static int ValueStart(string line, string key)
    {
        if (line == null)
            return -1;
        var needle = "\"" + key + "\":";
        int i = line.IndexOf(needle, StringComparison.Ordinal);
        return i < 0 ? -1 : i + needle.Length;
    }
}

/// <summary>
/// Requests from the VR side (A) to the observer (B) in the two-client test: A appends a line to
/// <see cref="RequestFile"/>, B does it to its own character with the game's own commands, RPCs or input, and
/// answers in <see cref="AckFile"/>. Lets A test what needs a friend in a state (passed out, webbed).
/// </summary>
public static class MpRequest
{
    public const string RequestFile = "a-requests.jsonl";
    public const string AckFile = "b-acks.jsonl";

    /// <summary>Pass out (the game's <c>Character.PassOut</c> console command).</summary>
    public const string PassOut = "passout";

    /// <summary>Get webbed, so a friend can help (CharacterGrabbing.TargetCanBeHelped: struggling).</summary>
    public const string Web = "web";

    /// <summary>Clear statuses and wake or revive where B lies.</summary>
    public const string Wake = "wake";

    /// <summary>Warp B onto A's head (the game's WarpPlayerRPC), to stand on A for a pal jump.</summary>
    public const string StandOn = "stand-on";

    /// <summary>Warp B to the request's point (the game's WarpPlayerRPC on B's own view, which counts only from the
    /// master): onto open level ground before a feed (#119), onto the face below A's lip (#95). A sends the warp itself when it hosts.</summary>
    public const string StandAt = "stand-at";

    /// <summary>Warp A's character to the request's point (the game's WarpPlayerRPC on A's view): only the master may
    /// send it (Character.cs:1867-1876), and a warp A makes locally leaves B's copy of A behind, so B, hosting, sends it
    /// (#95: vr.420's lip, which A cannot walk to from the beach).</summary>
    public const string WarpRemote = "warp-remote";

    /// <summary>Start a wall climb on the face between B and A (the game's StartClimbRpc). Not A's <c>climb</c>
    /// checkpoint.</summary>
    public const string StartClimb = "start-climb";

    /// <summary>Put a backpack on B's back: one spawned at B's feet as the game's spawners do, then worn with the
    /// backpack wheel's own Wear (a vanilla host never wears one otherwise).</summary>
    public const string WearPack = "wear-pack";

    /// <summary>Spawn the named item (<see cref="ReadItem"/>) on the ground in front of A, along the request's
    /// direction, as the game's spawners do: the steps that need an item get one at hand instead of walking off to
    /// fetch one (MP run 15, #103: a fetch walked 175 m and stranded A for the rest of the script).</summary>
    public const string SpawnItem = "spawn-item";

    /// <summary>B pings the given point through its own PointPinger: the RPC PointPinger.DoPing sends (PointPinger.cs:71),
    /// so a ping from another player reaches A (#130).</summary>
    public const string Ping = "ping";

    /// <summary>B walks toward A at 0.3 of the stick for 2 s, writing its input and look the way the game's bots do
    /// (decomp: BotToCharacterTranslator.cs:15-20): a friend walking into A (vr.316's walk-into window).</summary>
    public const string WalkInto = "walk-into";

    /// <summary>B samples A's copy every frame inside the named window (<see cref="WindowLine"/>) until the next window,
    /// a close (no window name) or B's next checkpoint, plus a short tail for the pose delay (B's copy
    /// sampler). Not waited on: A sends it as a window opens and keeps its own times.</summary>
    public const string CopyWindow = "copy-window";

    /// <summary>B builds the hollow test box (a static concave MeshCollider on Map, <see cref="TestPropEdge"/> wide)
    /// at the request's point, facing its level direction, the box A builds for vr.509b: B's copy of A's held item
    /// meets the same prop (#295).</summary>
    public const string TestProp = "test-prop";

    /// <summary>B removes the box <see cref="TestProp"/> built.</summary>
    public const string TestPropOff = "test-prop-off";

    /// <summary>B looks past A's body at the hand A holds up, until only the arm is in its view, and records whether its
    /// game still draws it (#363). Answered once B has looked, up to 6 s later; a vanilla B only says so.</summary>
    public const string ArmEdge = "arm-edge";

    /// <summary>B shoots a rope from the rope shooter's anchor prefab at the request's point, hanging along its
    /// direction, as A's own HangRope does (#453): B owns it, so A reads the rope's remote segments (Rope.cs:186-193).
    /// Answered after the spool-out, with the rope's view id and B's simulation segment count.</summary>
    public const string HangRope = "hang-rope";

    /// <summary>B removes the rope <see cref="HangRope"/> shot.</summary>
    public const string HangRopeOff = "hang-rope-off";

    /// <summary>The hollow test box's edge, metres, on both clients.</summary>
    public const float TestPropEdge = 0.6f;

    public static bool Known(string what) =>
        what
            is PassOut
                or Web
                or Wake
                or StandOn
                or StandAt
                or WarpRemote
                or StartClimb
                or WearPack
                or SpawnItem
                or Ping
                or WalkInto
                or CopyWindow
                or TestProp
                or TestPropOff
                or ArmEdge
                or HangRope
                or HangRopeOff
                or Shot;

    /// <summary>A <see cref="CopyWindow"/> request: the step and the window B tags its copy samples with; a null
    /// <paramref name="window"/> closes the open one.</summary>
    public static string WindowLine(int id, double t, string step, string window) =>
        new JsonLine()
            .Num("id", id)
            .Str("do", CopyWindow)
            .Num("t", t)
            .Str("step", step)
            .Str("tag", window)
            .ToString();

    /// <summary>Shoot A as it is now, without turning B's look (<see cref="ShotLine"/>): a peer view of a moment A
    /// judges. B acks after the capture.</summary>
    public const string Shot = "shot";

    /// <summary>A <see cref="Shot"/> request naming the step, the tag and A's step index, so B's file and manifest
    /// line match A's (<see cref="ShotManifest.ImageName"/>).</summary>
    public static string ShotLine(int id, double t, string step, string tag, int index) =>
        new JsonLine()
            .Num("id", id)
            .Str("do", Shot)
            .Num("t", t)
            .Str("step", step)
            .Str("tag", tag)
            .Num("index", index)
            .ToString();

    public static string ReadStep(string line) => JsonLine.ReadString(line, "step");

    public static string ReadTag(string line) => JsonLine.ReadString(line, "tag");

    public static bool TryReadIndex(string line, out int index)
    {
        bool ok = JsonLine.TryReadNumber(line, "index", out var n);
        index = (int)n;
        return ok;
    }

    public static string Line(int id, string what, double t) =>
        new JsonLine().Num("id", id).Str("do", what).Num("t", t).ToString();

    /// <summary>A request with a level direction (x, z).</summary>
    public static string Line(int id, string what, double t, double dirX, double dirZ) =>
        new JsonLine()
            .Num("id", id)
            .Str("do", what)
            .Num("t", t)
            .Num("dx", dirX)
            .Num("dz", dirZ)
            .ToString();

    /// <summary>A request with a level direction and a world point (stand-at's and warp-remote's place).</summary>
    public static string Line(
        int id,
        string what,
        double t,
        double dirX,
        double dirZ,
        double pointX,
        double pointY,
        double pointZ
    ) =>
        new JsonLine()
            .Num("id", id)
            .Str("do", what)
            .Num("t", t)
            .Num("dx", dirX)
            .Num("dz", dirZ)
            .Num("px", pointX)
            .Num("py", pointY)
            .Num("pz", pointZ)
            .ToString();

    public static bool TryReadPoint(string line, out double x, out double y, out double z)
    {
        y = z = 0;
        return JsonLine.TryReadNumber(line, "px", out x)
            && JsonLine.TryReadNumber(line, "py", out y)
            && JsonLine.TryReadNumber(line, "pz", out z);
    }

    /// <summary>A request with a level direction and an item prefab name (spawn-item).</summary>
    public static string Line(
        int id,
        string what,
        double t,
        double dirX,
        double dirZ,
        string item
    ) =>
        new JsonLine()
            .Num("id", id)
            .Str("do", what)
            .Num("t", t)
            .Num("dx", dirX)
            .Num("dz", dirZ)
            .Str("item", item)
            .ToString();

    /// <summary>The item prefab name of a spawn-item request; null when it has none.</summary>
    public static string ReadItem(string line) => JsonLine.ReadString(line, "item");

    public static bool TryReadDirection(string line, out double x, out double z)
    {
        z = 0;
        return JsonLine.TryReadNumber(line, "dx", out x)
            && JsonLine.TryReadNumber(line, "dz", out z);
    }

    public static bool TryRead(string line, out int id, out string what, out double t)
    {
        id = 0;
        t = 0;
        what = JsonLine.ReadString(line, "do");
        if (what == null || !JsonLine.TryReadNumber(line, "id", out var n))
            return false;
        id = (int)n;
        JsonLine.TryReadNumber(line, "t", out t);
        return true;
    }

    public static string Ack(int id, string what, bool ok, string note, double t) =>
        new JsonLine()
            .Num("id", id)
            .Str("do", what)
            .Bool("ok", ok)
            .Str("note", note)
            .Num("t", t)
            .ToString();

    public static bool TryReadAck(string line, out int id, out bool ok)
    {
        id = 0;
        ok = line != null && line.Contains("\"ok\":true", StringComparison.Ordinal);
        if (!JsonLine.TryReadNumber(line, "id", out var n))
            return false;
        id = (int)n;
        return true;
    }
}

/// <summary>
/// Names and lines of the self-test's screenshot manifest: one JSON line per image, so a reviewer (or a script)
/// matches each picture to its step, tag and verdict without guessing from file times. Shared with the observer.
/// </summary>
public static class ShotManifest
{
    public const string SinglePlayer = "shots.jsonl";
    public const string A = "a-shots.jsonl";
    public const string B = "b-shots.jsonl";

    /// <summary><c>{prefix}{index:000}-{step}-{tag}-{view}.jpg</c>, with step and tag made file-name safe.</summary>
    public static string ImageName(
        string prefix,
        int index,
        string step,
        string tag,
        string view
    ) =>
        prefix
        + index.ToString("000", CultureInfo.InvariantCulture)
        + "-"
        + SelfTestReport.SafeName(step ?? "")
        + "-"
        + SelfTestReport.SafeName(tag ?? "")
        + "-"
        + view
        + ".jpg";

    /// <summary>
    /// <paramref name="line"/> with <c>result</c> and <c>note</c> as its last keys, replacing earlier ones, so the
    /// manifest can be rewritten with verdicts more than once.
    /// </summary>
    public static string WithResult(string line, string result, string note)
    {
        var body = RemoveKey(RemoveKey(line.TrimEnd(), "result"), "note");
        var tail = new JsonLine().Str("result", result).Str("note", note).ToString();
        // tail is "{...}": splice its inside before the line's closing brace.
        var inner = tail.Substring(1, tail.Length - 2);
        var head = body.Substring(0, body.Length - 1);
        return head + (head.EndsWith('{') ? "" : ",") + inner + "}";
    }

    /// <summary>Drops a top-level key this file's writers put there (key, value and one adjoining comma).</summary>
    static string RemoveKey(string line, string key)
    {
        var needle = "\"" + key + "\":";
        int at = -1;
        for (int from = 0; ; )
        {
            int i = line.IndexOf(needle, from, StringComparison.Ordinal);
            if (i < 0)
                break;
            if (i > 0 && (line[i - 1] == ',' || line[i - 1] == '{'))
            {
                at = i;
                break;
            }
            from = i + 1;
        }
        if (at < 0)
            return line;
        int end = SkipValue(line, at + needle.Length);
        int start = at;
        if (line[start - 1] == ',')
            start--;
        else if (end < line.Length && line[end] == ',')
            end++;
        return line.Remove(start, end - start);
    }

    static int SkipValue(string line, int i)
    {
        if (i < line.Length && line[i] == '"')
        {
            for (i++; i < line.Length; i++)
            {
                if (line[i] == '\\')
                    i++;
                else if (line[i] == '"')
                    return i + 1;
            }
            return line.Length;
        }
        int depth = 0;
        for (; i < line.Length; i++)
        {
            char ch = line[i];
            if (ch == '"')
                i = SkipValue(line, i) - 1;
            else if (ch is '[' or '{')
                depth++;
            else if (ch is ']' or '}')
            {
                if (depth == 0)
                    return i;
                depth--;
            }
            else if (ch == ',' && depth == 0)
                return i;
        }
        return i;
    }
}

/// <summary>
/// How long the observer (B) stays after A joins: <see cref="RunMinutes"/>, and while A keeps writing checkpoints,
/// <see cref="IdleMinutes"/> past the last one. MP run 15: A's script ran about 1000 s and B left at a flat 15 minutes
/// with 4 checkpoints to go (#103).
/// </summary>
public static class MpRunLimit
{
    public const float RunMinutes = 15f;
    public const float IdleMinutes = 5f;

    /// <summary>When B gives up, in its own clock: <paramref name="lastCheckpoint"/> is negative before any.</summary>
    public static float End(float joinedAt, float lastCheckpoint) =>
        Math.Max(
            joinedAt + RunMinutes * 60f,
            lastCheckpoint < 0f ? 0f : lastCheckpoint + IdleMinutes * 60f
        );
}

/// <summary>
/// The directory both test clients share. Client B runs in Flatpak Steam, whose sandbox keeps its own home under
/// <c>~/.var/app/com.valvesoftware.Steam</c> and mounts that directory at the same host path, while the rest of
/// the real home is hidden; so a folder there is the one path both clients can read and write.
/// </summary>
public static class MpDir
{
    public const string Flag = "-mpdir";
    public const string DefaultUnderHome = ".var/app/com.valvesoftware.Steam/peakxr-mp";

    /// <summary><c>-mpdir &lt;path&gt;</c>, else <c>$HOME/</c><see cref="DefaultUnderHome"/>, else <paramref name="fallback"/>.</summary>
    public static string Resolve(IList<string> args, string home, string fallback)
    {
        int i = args.IndexOf(Flag);
        if (i >= 0 && i + 1 < args.Count && !string.IsNullOrEmpty(args[i + 1]))
            return args[i + 1];
        return string.IsNullOrEmpty(home) ? fallback : home.TrimEnd('/') + "/" + DefaultUnderHome;
    }

    /// <summary>
    /// The Unix home: <c>$HOME</c> when it is a Unix path, else Wine's <c>WINEHOMEDIR</c> (<c>\??\Z:\home\u</c>),
    /// since Wine may hide <c>HOME</c> from Windows processes. Null when neither gives one.
    /// </summary>
    public static string UnixHome(string home, string wineHomeDir)
    {
        if (!string.IsNullOrEmpty(home) && home.StartsWith('/'))
            return home;
        const string Prefix = @"\??\Z:";
        if (
            wineHomeDir == null
            || !wineHomeDir.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
        )
            return null;
        return wineHomeDir.Substring(Prefix.Length).Replace('\\', '/');
    }

    /// <summary>Marks a folder the two-client test made, so a later run may delete its own old files there.</summary>
    public const string Marker = ".peakxr-mp";

    /// <summary>
    /// Whether a client may delete its old <c>a-*</c> / <c>b-*</c> files in <paramref name="dir"/>, a path from the
    /// command line: never a drive root or the home folder itself, and otherwise only a folder the test makes now,
    /// marked as its own (<see cref="Marker"/>) or the default one.
    /// </summary>
    public static bool MayClear(string dir, string home, bool exists, bool hasMarker)
    {
        var d = Normal(dir);
        if (d.Length == 0 || d == "/" || (d.Length == 2 && d[1] == ':') || d == Normal(home))
            return false;
        // Under Proton the folder is reached through Wine's Z: drive (ToNative), the home is a Unix path.
        if (
            d.StartsWith("Z:/", StringComparison.OrdinalIgnoreCase)
            && d.Substring(2) == Normal(home)
        )
            return false;
        return !exists || hasMarker || d.EndsWith("/" + DefaultUnderHome, StringComparison.Ordinal);
    }

    static string Normal(string path)
    {
        var p = (path ?? "").Replace('\\', '/');
        return p.Length > 1 ? p.TrimEnd('/') : p;
    }

    /// <summary>Under Proton a Unix path is reached through Wine's <c>Z:</c> drive, which maps <c>/</c>.</summary>
    public static string ToNative(string path, bool windows) =>
        windows && path.StartsWith('/') ? "Z:" + path.Replace('/', '\\') : path;
}

/// <summary>
/// Who hosts the two-client test. By default B (the observer) hosts and A joins. <c>-mprole a-host</c> on both
/// clients makes A host and B join, so the run also covers a PeakXR host. The <c>lobby.json</c> hand-off then runs the
/// other way: A deletes the old file and writes it, and B accepts only one written after its own start
/// (<see cref="TryReadLobby"/>), which is why B starts first.
/// </summary>
public static class MpRole
{
    public const string Flag = "-mprole";
    public const string AHost = "a-host";

    /// <summary>True only for <c>-mprole a-host</c>; no flag or any other value keeps B hosting.</summary>
    public static bool AHosts(IList<string> args)
    {
        int i = args.IndexOf(Flag);
        return i >= 0
            && i + 1 < args.Count
            && string.Equals(args[i + 1], AHost, StringComparison.Ordinal);
    }

    /// <summary>A <c>lobby.json</c> written at or after <paramref name="notBefore"/> (Unix seconds): its lobby id and
    /// the host's write time. An older file is the last run's and is refused.</summary>
    public static bool TryReadLobby(
        string text,
        double notBefore,
        out ulong lobbyId,
        out double time
    )
    {
        lobbyId = 0;
        return JsonLine.TryReadNumber(text, "time", out time)
            && time >= notBefore
            && ulong.TryParse(
                JsonLine.ReadString(text, "lobbyId"),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out lobbyId
            );
    }
}

/// <summary>
/// Where a reader of an append-only JSONL file resumes. A bare count of lines read carries over a file the writer
/// deleted and began again, such as the previous run's in a reused folder, and then skips the new run's first
/// lines (#99). A changed first line means a new file, so the count starts over.
/// </summary>
public sealed class LogCursor
{
    string head;

    /// <summary>The index of the first line not yet read.</summary>
    public int Next { get; set; }

    /// <summary>Call before reading, with the file split on <c>'\n'</c> (the last element is the unfinished line).</summary>
    public void Sync(string[] lines)
    {
        if (lines.Length < 2 || string.Equals(lines[0], head, StringComparison.Ordinal))
            return;
        head = lines[0];
        Next = 0;
    }
}
