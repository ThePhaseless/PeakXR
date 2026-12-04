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
    /// <summary>The drawn fist off the drawn item's surface (the table; colliders when the item has no matching
    /// entry).</summary>
    public float Gap;

    /// <summary>The game's own fist (the controller origin with the hand bone on the grip, unturned) off the same
    /// surface, at the drawn size.</summary>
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

    /// <summary>The drawn hand bone (the wrist end of the fist) off the item's drawn surface.</summary>
    public float Wrist;

    /// <summary>How squarely the item's front (Core <see cref="ItemFront"/>) faces the eyes, -1 to 1; NaN for an item
    /// with no front.</summary>
    public float Facing;

    /// <summary>A thin item passes through the drawn palm (<see cref="HoldSweep.ThroughPalm"/>), and the same in the
    /// game's own right hold.</summary>
    public bool ThroughPalm;
    public bool GameThroughPalm;

    /// <summary>How far outside the item's edge its mid-plane crosses the wrist-to-fist line, drawn metres; NaN when
    /// not read or when the wrist lies inside the item.</summary>
    public float ThroughPalmOut;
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

    /// <summary>Most the left forearm may reach deeper into the item than the right one, or the left wrist's gap to it
    /// differ from the right hold's, metres (vr.504: the knights 0.06 into the left forearm against 0.019).</summary>
    public const float MirrorDepth = 0.03f;

    /// <summary>Most the item's front may face the eyes more or less squarely in the left hold than in the right, as a
    /// cosine: past it the player sees another side of the item (Amulet_Clone's face against its profile, #254).</summary>
    public const float MirrorFacing = 0.5f;

    /// <summary>How the left hold <paramref name="left"/> differs from the right hold <paramref name="right"/> of the
    /// same item, or null when it is the right one's mirror: the player's handedness must not change how an item sits.
    /// Unmeasured (NaN) values compare nothing.</summary>
    public static string Unlike(HoldReading right, HoldReading left)
    {
        var why = new StringBuilder();
        Differ(right.Gap, left.Gap, MirrorGap, "fist off the item");
        // One-sided: a left forearm clearer of the item than the right one is no defect, a deeper one is.
        if (left.ForearmDepth - right.ForearmDepth > MirrorDepth)
            Add(
                why,
                $"item into the forearm L {left.ForearmDepth:0.000} R {right.ForearmDepth:0.000} m"
            );
        Differ(right.Wrist, left.Wrist, MirrorDepth, "wrist off the item");
        // A front shown in one hand and turned away or side-on in the other: another side of the item (#254).
        Differ(right.Facing, left.Facing, MirrorFacing, "shows another side, front to the eyes");
        return why.Length > 0 ? why.ToString() : null;

        void Differ(float r, float l, float limit, string what)
        {
            if (MathF.Abs(l - r) > limit)
                Add(why, $"{what} L {l:0.000} R {r:0.000} m");
        }
    }

    /// <summary>vr.504's budget for one left-hold fit and for one frame's slice of the main-line walks,
    /// milliseconds: a fit runs on the frame an item is first held at a grip pose (#254), and a stick's main line is
    /// walked over the frames after it (#221).</summary>
    public const float FitBudgetMs = 5f;

    /// <summary>The middle of three readings.</summary>
    public static float Median(float a, float b, float c) =>
        MathF.Max(MathF.Min(a, b), MathF.Min(MathF.Max(a, b), c));

    /// <summary>
    /// vr.504's verdict on an item whose fit or walk slice went over <see cref="FitBudgetMs"/>, from three fresh
    /// re-timings: over when their median is, since a one-off stall in a single step (the first walk's JIT, a
    /// preempted frame) lands on a different item each run. A reading that could not be taken (NaN) fails.
    /// </summary>
    public static bool RetimedOverBudget(float a, float b, float c) =>
        float.IsNaN(a) || float.IsNaN(b) || float.IsNaN(c) || Median(a, b, c) > FitBudgetMs;

    /// <summary>Longest side over the next for an item to count as a stick whose axis the fist should follow.</summary>
    public const float StickRatio = 2f;

    /// <summary>Thinnest side over the middle one, at most, for an item to count as thin (a cover, a disc, a page):
    /// the Passport's is 0.09. With 0.25, 20 of the game's items are thin; an offline forecast of their holds (without
    /// the front turn, the Guidebook skipped as a book) failed only the Passport before #286, in either hand.</summary>
    public const float ThinRatio = 0.25f;

    /// <summary>How far from the fist, drawn metres, a thin item's mid-plane may cross the wrist-to-fist line and still
    /// lie in the fist's slot: half a 0.04 m handle. The Passport held by its edge fails only once its drawn fist
    /// drifts about this far behind the cover, against a weld error of 0.001-0.004 m.</summary>
    public const float PalmSlot = 0.02f;

    /// <summary>How far outside a thin item's edge, metres at the game's hand size, the crossing still lies under the
    /// palm: half the scout's palm thickness (0.106 m, HandScale.References). The Passport before #286 crossed 0.024
    /// m beside its edge.</summary>
    public const float PalmReach = 0.053f;

    /// <summary>Shortest middle side, metres, of a box that is drawn at all: an item with no drawn mesh bounds has
    /// <c>BoundsMin == BoundsMax</c>.</summary>
    public const float MinSide = 1e-4f;

    /// <summary>The thin axis (0-2) of the box <paramref name="lo"/>-<paramref name="hi"/>, its shortest side when
    /// that is at most <see cref="ThinRatio"/> of the middle one; -1 for a box that is not thin or not drawn
    /// (<see cref="MinSide"/>).</summary>
    public static int ThinAxis(Vector3 lo, Vector3 hi)
    {
        var size = hi - lo;
        float thin = MathF.Min(size.X, MathF.Min(size.Y, size.Z));
        float middle =
            size.X + size.Y + size.Z - thin - MathF.Max(size.X, MathF.Max(size.Y, size.Z));
        if (!(middle >= MinSide) || thin > ThinRatio * middle)
            return -1;
        return thin == size.X ? 0
            : thin == size.Y ? 1
            : 2;
    }

    /// <summary>
    /// Whether a thin item (<see cref="ThinAxis"/>) passes through the palm instead of sitting in the fist's slot: the
    /// wrist (hand bone) and the fist (controller origin) lie beyond opposite faces of it, its mid-plane crosses the
    /// line between them more than <see cref="PalmSlot"/> from the fist, and that crossing lies within
    /// <see cref="PalmReach"/> of its edge (farther, the item passes beside the hand). A wrist inside the box fails
    /// too. Points are in the item's frame at game size; <paramref name="drawnScale"/> is how much smaller the item
    /// is drawn and <paramref name="handFactor"/> how big the hand is drawn. <paramref name="outside"/> is the
    /// crossing's distance outside the edge, drawn metres, or NaN where the rule does not reach the crossing.
    /// </summary>
    public static bool ThroughPalm(
        Vector3 lo,
        Vector3 hi,
        Vector3 wrist,
        Vector3 fist,
        float drawnScale,
        float handFactor,
        out float outside
    )
    {
        outside = float.NaN;
        int k = ThinAxis(lo, hi);
        if (k < 0)
            return false;
        // Clamping leaves only a point inside the box where it was.
        // No crossing to measure: outside stays NaN, which Judge reports as the wrist inside the item.
        if (Vector3.Clamp(wrist, lo, hi) == wrist)
            return true;
        float mid = (At(lo, k) + At(hi, k)) * 0.5f;
        float half = (At(hi, k) - At(lo, k)) * 0.5f;
        float dw = At(wrist, k) - mid;
        float df = At(fist, k) - mid;
        if (!(MathF.Abs(dw) > half && MathF.Abs(df) > half && dw * df < 0f))
            return false;
        var c = wrist + dw / (dw - df) * (fist - wrist);
        if (Vector3.Distance(fist, c) * drawnScale <= PalmSlot)
            return false;
        var off = Vector3.Max(Vector3.Max(lo - c, c - hi), Vector3.Zero);
        outside = MathF.Max(At(off, (k + 1) % 3), At(off, (k + 2) % 3)) * drawnScale;
        return outside <= PalmReach * handFactor;
    }

    static float At(Vector3 v, int i) =>
        i switch
        {
            0 => v.X,
            1 => v.Y,
            _ => v.Z,
        };

    /// <summary>Judges one hold. Infinity or NaN in <see cref="HoldReading.Gap"/> (nothing to measure) fails.</summary>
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
        if (r.ThroughPalm && float.IsNaN(r.ThroughPalmOut))
            Add(r.GameThroughPalm ? game : fails, $"the wrist lies inside the item");
        else if (r.ThroughPalm)
            Add(
                r.GameThroughPalm ? game : fails,
                $"the item passes through the palm, its mid-plane {r.ThroughPalmOut:0.000} m off its edge"
            );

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
