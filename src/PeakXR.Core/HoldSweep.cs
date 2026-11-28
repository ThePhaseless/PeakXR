using System;
using System.Numerics;
using System.Text;

namespace PeakXR.Core;

/// <summary>How a held item sits in the hand, as the hold sweep (self-test vr.504) reads it.</summary>
public enum HoldClass
{
    /// <summary>On the hand, as the game holds it or better.</summary>
    Ok,

    /// <summary>Off the hand, across the fist or into the forearm, but no worse than the game's own hold: the game
    /// authored it so.</summary>
    Game,

    /// <summary>Worse than the game's own hold: PeakXR's placement is at fault.</summary>
    Fail,
}

/// <summary>One held item in one hand, as drawn (metres, degrees). NaN means not measured: no baseline, a round item
/// (no axis), no second grip.</summary>
public struct HoldReading
{
    /// <summary>The drawn fist off the drawn item's solid colliders.</summary>
    public float Gap;

    /// <summary>The game's own fist (the controller origin with the hand bone on the grip, unturned) off the same
    /// colliders, at the drawn size.</summary>
    public float GameGap;

    /// <summary>The drawn hand bone off the grip the hold puts it on.</summary>
    public float HandOff;

    /// <summary>How far the item reaches into the drawn forearm's skin: its radius less the centre line's clearance.</summary>
    public float ForearmDepth;

    /// <summary>The same with the arm as drawn now in the game's own right hold (the item turned back off any front
    /// or barrel turn): the game's props are big and the scout's forearm 0.1 m thick, so many reach it there too.</summary>
    public float GameForearmDepth;

    /// <summary>A stick-like item's long axis against the fist's tube (the grip's +Z), and the same in the game's own
    /// right hold.</summary>
    public float Axis;
    public float GameAxis;

    /// <summary>The physics item off the pose the hold gave it (vr.352's measure).</summary>
    public float PoseError;

    /// <summary>The second hand's fist on its grip off the item in this hold, and in the game's own right hold, at the
    /// drawn size.</summary>
    public float SecondGap;
    public float GameSecondGap;

    /// <summary>The ragdoll hand off where its controller puts the hand bone, past what the arm cannot reach (the weld
    /// gate's own lag); NaN when not read. A weld made on an item still on its way leaves it far off (#230).</summary>
    public float HandLag;

    /// <summary>The drawn hand bone (the wrist end of the fist) off the item's solid colliders.</summary>
    public float Wrist;
}

/// <summary>A <see cref="HoldReading"/> judged: its class, every clause that put it there and a score that ranks
/// holds by how far off they look, whoever is at fault.</summary>
public readonly struct HoldSweepVerdict
{
    public readonly HoldClass Class;
    public readonly string Reason;
    public readonly float Score;

    /// <summary>The clause that gave <see cref="Score"/>: gap, hand, forearm, pose, ctrl, axis or second.</summary>
    public readonly string Lead;

    public HoldSweepVerdict(HoldClass cls, string reason, float score, string lead)
    {
        Class = cls;
        Reason = reason;
        Score = score;
        Lead = lead;
    }
}

/// <summary>
/// The hold sweep's judge. Each clause fails a hold only where PeakXR's placement is worse than the game's own: the
/// game holds some items off its hand (the Compass's grip is 0.139 m off its body) and some across the fist, and those
/// come out as <see cref="HoldClass.Game"/>, listed with the game's number rather than hidden.
/// </summary>
public static class HoldSweep
{
    /// <summary>Most the drawn hand may sit off its grip (vr.244's <c>LeftHoldOnGrip</c>).</summary>
    public const float MaxHandOff = 0.04f;

    /// <summary>Most the item may sit off its controller-held pose (vr.352).</summary>
    public const float MaxPoseError = 0.04f;

    /// <summary>Most the ragdoll hand may sit off its controller, metres: the weld gate's own <c>Release</c>. A welded
    /// hand within it is a sound weld, and #230's early weld left the hand 0.8-1 m off.</summary>
    public const float MaxHandLag = 0.2f;

    /// <summary>Most a stick's long axis may lie off the fist's tube, degrees: a power grip closes round a handle up
    /// to about this far across the palm's crease, past it the fingers no longer wrap the stick.</summary>
    public const float MaxAxisDegrees = 35f;

    /// <summary>How much farther across the fist than the game's own right hold PeakXR's hold may turn a stick,
    /// degrees, before it is PeakXR's fault (a left mirror or a front turn).</summary>
    public const float AxisSlack = 15f;

    /// <summary>How much farther than the game's own fist a fist may sit off the item where the game holds it off the
    /// hand, metres: a right hold reads the game's gap itself, so only the arm's lag and the left hold's mirror add to
    /// it (vr.244's <c>LeftHoldSlack</c>).</summary>
    public const float GapSlack = 0.02f;

    /// <summary>Most the left hold's fist may sit nearer or farther off the item than the right hold's, metres: past it
    /// the left hand no longer holds the item as the right does (vr.504: the ritual dagger's left fist 0.029 off against
    /// 0.008, the Torch's 0.007 against 0.045).</summary>
    public const float MirrorGap = 0.02f;

    /// <summary>Most the left forearm's depth in the item, or the left wrist's gap to it, may differ from the right
    /// hold's, metres (vr.504: the dagger's blade 0.077 into the right forearm and clear of the left one).</summary>
    public const float MirrorDepth = 0.03f;

    /// <summary>How the left hold <paramref name="left"/> differs from the right hold <paramref name="right"/> of the
    /// same item, or null when it is the right one's mirror: the player's handedness must not change how an item sits.
    /// Unmeasured (NaN) values compare nothing.</summary>
    public static string Unlike(HoldReading right, HoldReading left)
    {
        var why = new StringBuilder();
        Differ(right.Gap, left.Gap, MirrorGap, "fist off the item");
        Differ(right.ForearmDepth, left.ForearmDepth, MirrorDepth, "item into the forearm");
        Differ(right.Wrist, left.Wrist, MirrorDepth, "wrist off the item");
        return why.Length > 0 ? why.ToString() : null;

        void Differ(float r, float l, float limit, string what)
        {
            if (MathF.Abs(l - r) > limit)
                Add(why, $"{what} L {l:0.000} R {r:0.000} m");
        }
    }

    /// <summary>Left holds known to differ from the right, by prefab name, with the measured reason (#254): vr.504
    /// lists them instead of failing, so a full run fails only on something new.</summary>
    private static readonly System.Collections.Generic.Dictionary<string, string> KnownLeftHolds =
        new(StringComparer.Ordinal)
        {
            // The half turn showed the muzzle the other way; on the mirrored plane the knight's bulk sits 0.066 m into the
            // left forearm against the right hold's 0.019, and no move up to LeftHold.ClearMax keeps the fist on it.
            ["C_Knight B"] =
                "the mirrored knight reaches 0.066 m into the left forearm (right 0.019); no move clears it",
            ["C_Knight W"] =
                "the mirrored knight reaches 0.066 m into the left forearm (right 0.019); no move clears it",
            ["C_Knight Variant"] =
                "the mirrored knight reaches 0.066 m into the left forearm (right 0.019); no move clears it",
            // Mirrored in the run-4 shots on its leaning plane; the right hold's medallion reaches the forearm, the
            // left one's does not (vr.504 run 6: 0.046 against 0.008).
            ["Amulet_Clone"] =
                "looks mirrored; the right hold reaches the forearm 0.046 m, the left 0.008",
        };

    /// <summary>Why the left hold of <paramref name="item"/> (a prefab name) is known to differ from the right, or
    /// null when it is judged.</summary>
    public static string KnownLeft(string item) =>
        item != null && KnownLeftHolds.TryGetValue(item, out var why) ? why : null;

    /// <summary>Longest side over the next for an item to count as a stick whose axis the fist should follow.</summary>
    public const float StickRatio = 2f;

    /// <summary>Judges one hold. Infinity or NaN in <see cref="HoldReading.Gap"/> (no collider) fails.</summary>
    public static HoldSweepVerdict Judge(HoldReading r)
    {
        var fails = new StringBuilder();
        var game = new StringBuilder();

        Off(r.Gap, r.GameGap, "levitates", "the fist");
        if (r.HandOff > MaxHandOff)
            Add(fails, $"hand off its grip {r.HandOff:0.000} m > {MaxHandOff:0.00}");
        if (r.ForearmDepth > ArmPoseJudge.MaxDepth)
        {
            float game0 = float.IsNaN(r.GameForearmDepth) ? 0f : r.GameForearmDepth;
            if (r.ForearmDepth > game0 + ArmPoseJudge.MaxDepth)
                Add(
                    fails,
                    $"item {r.ForearmDepth:0.000} m into the forearm, {ArmPoseJudge.MaxDepth:0.00} past the game's {game0:0.000}"
                );
            else
                Add(game, $"the game's own hold puts the item {game0:0.000} m into the forearm");
        }
        // NaN: the game's own weld carries the item (BingBong), so there is no controller pose to be off and the
        // other clauses judge the hold.
        if (r.PoseError > MaxPoseError)
            Add(fails, $"item {r.PoseError:0.000} m off its controller pose > {MaxPoseError:0.00}");
        // NaN (not read) compares false and fails nothing.
        if (r.HandLag > MaxHandLag)
            Add(fails, $"ragdoll hand {r.HandLag:0.000} m off its controller > {MaxHandLag:0.00}");
        if (r.Axis > MaxAxisDegrees)
        {
            float game0 = float.IsNaN(r.GameAxis) ? 0f : r.GameAxis;
            if (r.Axis > game0 + AxisSlack)
                Add(fails, $"turned across the fist {r.Axis:0} deg (game {game0:0})");
            else
                Add(game, $"the game's own hold lies across the fist {game0:0} deg");
        }
        if (!float.IsNaN(r.SecondGap))
            Off(r.SecondGap, r.GameSecondGap, "second grip off the item", "the second fist");

        float score = 0f;
        string lead = "gap";
        Lead(r.Gap, ArmPoseJudge.MaxItemGap, "gap");
        Lead(r.HandOff, MaxHandOff, "hand");
        Lead(r.ForearmDepth, ArmPoseJudge.MaxDepth, "forearm");
        Lead(r.PoseError, MaxPoseError, "pose");
        Lead(r.HandLag, MaxHandLag, "ctrl");
        Lead(r.Axis, MaxAxisDegrees, "axis");
        Lead(r.SecondGap, ArmPoseJudge.MaxItemGap, "second");

        if (fails.Length > 0)
            return new HoldSweepVerdict(HoldClass.Fail, fails.ToString(), score, lead);
        return game.Length > 0
            ? new HoldSweepVerdict(HoldClass.Game, game.ToString(), score, lead)
            : new HoldSweepVerdict(HoldClass.Ok, "", score, lead);

        void Lead(float value, float limit, string name)
        {
            float ratio = Ratio(value, limit);
            if (ratio > score)
            {
                score = ratio;
                lead = name;
            }
        }

        void Off(float gap, float gameGap, string fail, string what)
        {
            float limit = ArmPoseJudge.ItemGapLimit(
                (float.IsNaN(gameGap) ? 0f : gameGap) + GapSlack
            );
            if (!(gap <= limit))
                Add(fails, $"{fail}: {what} {gap:0.000} m off the item > {limit:0.000}");
            else if (gap > ArmPoseJudge.MaxItemGap)
                Add(game, $"{what} {gap:0.000} m off, the game's own hold {gameGap:0.000} m");
        }
    }

    /// <summary>A stick's long axis (unit, along its longest side) when the longest side of
    /// <paramref name="size"/> is at least <see cref="StickRatio"/> times the next; zero otherwise.</summary>
    public static Vector3 StickAxis(Vector3 size)
    {
        var s = Vector3.Abs(size);
        Vector3 axis =
            s.X >= s.Y && s.X >= s.Z ? Vector3.UnitX
            : s.Y >= s.Z ? Vector3.UnitY
            : Vector3.UnitZ;
        float longest = Vector3.Dot(s, axis);
        float second =
            axis == Vector3.UnitX ? MathF.Max(s.Y, s.Z)
            : axis == Vector3.UnitY ? MathF.Max(s.X, s.Z)
            : MathF.Max(s.X, s.Y);
        return longest >= StickRatio * second ? axis : Vector3.Zero;
    }

    /// <summary>The angle between two lines, degrees in [0, 90]: a stick held either way round is the same hold.</summary>
    public static float LineAngle(Vector3 a, Vector3 b)
    {
        float d = MathF.Abs(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)));
        return MathF.Acos(Math.Clamp(d, 0f, 1f)) * (180f / MathF.PI);
    }

    static float Ratio(float value, float limit) =>
        value > 0f && !float.IsNaN(value) ? value / limit : 0f;

    static void Add(StringBuilder sb, FormattableString text) =>
        sb.Append(sb.Length > 0 ? "; " : "").Append(FormattableString.Invariant(text));
}
