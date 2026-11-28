using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PeakXR.Core;

/// <summary>
/// Rules for the self-test's settings sweep and run pins (issues #215, #170 item 8): which keys are never flipped,
/// which keep the tester's value for the run, what value counts as "off default", and how a whole set of values is put
/// back when one key's handler rewrites another (a comfort key moves <c>Comfort.Preset</c>, the preset rewrites a
/// profile). Ids are <c>Section.Key</c>.
/// </summary>
public static class SettingSweep
{
    /// <summary>Why <c>section.key</c> is never flipped, or null.</summary>
    public static string Excluded(string section, string key)
    {
        switch (section)
        {
            case "Migrations":
                return "migration marker";
            case "Debug":
                return "changes the logs and overlays the run reads";
            case "Sandbox":
                return "the self-test's own sandbox";
        }
        switch (section + "." + key)
        {
            case "Render.IncrementalGC":
                return "restarts the game when changed";
            case "UI.SeenRefusals":
            case "Guide.PracticeOffered":
                return "player state";
            case "UI.HUD.LayoutVersion":
            case "Interaction.DropButtonRoles":
                return "migration marker";
            default:
                return null;
        }
    }

    /// <summary>Why the run keeps the tester's value of <c>section.key</c> instead of pinning it to its default, or
    /// null. Kept keys are still swept unless <see cref="Excluded"/>.</summary>
    public static string KeepTesterValue(string section, string key)
    {
        var excluded = Excluded(section, key);
        if (excluded != null)
            return excluded;
        if (section == "XR")
            return "read at XR start";
        if (section == "Camera" && key == "DesktopMirror")
            return "the window the tester watches";
        if (section != "Render")
            return null;
        switch (key)
        {
            case "RenderScale":
            case "MSAA":
            case "Antialiasing":
            case "DynamicResolution":
            case "DynamicResolutionMin":
            case "AdaptiveQuality":
            case "AdaptiveQualityMin":
            case "AdaptiveQualityTarget":
            case "AdaptiveQualityBlinkSeconds":
            case "GCBudgetMB":
            case "Foveation":
            case "FoveationEyeTracked":
            case "FrameTimingLogSeconds":
            case "PerfLogSeconds":
                return "this machine's GPU tuning";
            default:
                return null;
        }
    }

    /// <summary>
    /// A value of <paramref name="type"/> that differs from <paramref name="def"/>: the next acceptable value after it
    /// (wrapping round), the opposite bool, the next enum value (wrapping round), or the range bound farther from it
    /// (the minimum on a tie). Null with <paramref name="why"/> when there is none.
    /// </summary>
    public static object OffDefault(
        Type type,
        object def,
        object[] list,
        object min,
        object max,
        out string why
    )
    {
        why = null;
        object off;
        if (list != null && list.Length > 0)
            off = list[(IndexOf(list, def) + 1) % list.Length];
        else if (type == typeof(bool))
            off = !(bool)def;
        else if (type.IsEnum)
        {
            var values = Enum.GetValues(type);
            off = values.GetValue((Array.IndexOf(values, def) + 1) % values.Length);
        }
        else if (min != null && max != null)
        {
            double lo = Convert.ToDouble(min, CultureInfo.InvariantCulture);
            double hi = Convert.ToDouble(max, CultureInfo.InvariantCulture);
            double d = Convert.ToDouble(def, CultureInfo.InvariantCulture);
            off = Convert.ChangeType(
                hi - d > d - lo ? max : min,
                type,
                CultureInfo.InvariantCulture
            );
        }
        else
        {
            why = "free value: no acceptable values or range";
            return null;
        }
        if (Same(off, def))
        {
            why = "no acceptable value but the default";
            return null;
        }
        return off;
    }

    /// <summary>What the sweep writes: <paramref name="off"/>, or <paramref name="def"/> when the value already is
    /// <paramref name="off"/> (a kept tester value), since <paramref name="off"/> is never the default.</summary>
    public static object FlipTo(object current, object off, object def) =>
        Same(current, off) ? def : off;

    /// <summary>
    /// Writes each wanted value whose current value differs (by <see cref="object.Equals(object, object)"/>), for up to
    /// <paramref name="passes"/> passes, stopping after a pass with no writes; a later pass catches a key an earlier
    /// write's handler moved. Adds every id still off to <paramref name="stillOff"/> and returns the number of writes.
    /// </summary>
    public static int RestoreAll(
        IReadOnlyList<KeyValuePair<string, object>> want,
        Func<string, object> read,
        Action<string, object> write,
        int passes,
        ICollection<string> stillOff
    )
    {
        int writes = 0;
        for (int pass = 0; pass < passes; pass++)
        {
            int before = writes;
            foreach (var w in want)
            {
                if (Equals(read(w.Key), w.Value))
                    continue;
                write(w.Key, w.Value);
                writes++;
            }
            if (writes == before)
                break;
        }
        foreach (var w in want)
            if (!Equals(read(w.Key), w.Value))
                stillOff.Add(w.Key);
        return writes;
    }

    private static int IndexOf(object[] list, object value)
    {
        for (int i = 0; i < list.Length; i++)
            if (Same(list[i], value))
                return i;
        return -1;
    }

    /// <summary>Equal, or the same text in the invariant culture (a config list of strings against an enum, an int
    /// against a long).</summary>
    private static bool Same(object a, object b) =>
        Equals(a, b)
        || (
            a != null
            && b != null
            && string.Equals(
                Convert.ToString(a, CultureInfo.InvariantCulture),
                Convert.ToString(b, CultureInfo.InvariantCulture),
                StringComparison.Ordinal
            )
        );
}

/// <summary>
/// Which settings the self-test run set off their default (issue #215), so a run says by name what it never tried
/// instead of someone searching the log.
/// </summary>
public sealed class SettingsCoverage
{
    /// <summary>The never-reason given to an id first seen through <see cref="Changed"/>.</summary>
    public const string NotReached = "not reached";

    private readonly Dictionary<string, string> reasons = new(StringComparer.Ordinal);
    private readonly HashSet<string> covered = new(StringComparer.Ordinal);

    /// <summary>Counts <paramref name="id"/>, with the reason it stays unset if nothing sets it.</summary>
    public void Offer(string id, string neverReason) => reasons[id] = neverReason;

    /// <summary>A value of <paramref name="id"/> changed; <paramref name="offDefault"/>: the new value is not the
    /// default. Once off default, it stays covered.</summary>
    public void Changed(string id, bool offDefault)
    {
        if (!reasons.ContainsKey(id))
            reasons[id] = NotReached;
        if (offDefault)
            covered.Add(id);
    }

    public int Covered => covered.Count;

    public int Total => reasons.Count;

    /// <summary>Ids never set off default, with their reasons, in ordinal order of id.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Never
    {
        get
        {
            var never = new List<KeyValuePair<string, string>>();
            foreach (var r in reasons)
                if (!covered.Contains(r.Key))
                    never.Add(r);
            never.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            return never;
        }
    }

    /// <summary><c>settings off default this run: N of M; never: reason: A.B, C.D; reason: E.F</c>, reasons and ids in
    /// ordinal order, or <c>never: none</c>.</summary>
    public string Summary()
    {
        var sb = new StringBuilder("settings off default this run: ")
            .Append(Covered.ToString(CultureInfo.InvariantCulture))
            .Append(" of ")
            .Append(Total.ToString(CultureInfo.InvariantCulture))
            .Append("; never: ");
        var groups = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var n in Never)
        {
            if (!groups.TryGetValue(n.Value ?? "", out var ids))
                groups[n.Value ?? ""] = ids = new List<string>();
            ids.Add(n.Key);
        }
        if (groups.Count == 0)
            return sb.Append("none").ToString();
        bool first = true;
        foreach (var g in groups)
        {
            if (!first)
                sb.Append("; ");
            first = false;
            sb.Append(g.Key).Append(": ").Append(string.Join(", ", g.Value));
        }
        return sb.ToString();
    }
}
