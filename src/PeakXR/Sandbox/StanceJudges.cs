using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.Locomotion;
using PeakXR.Rig;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// The stance judges (docs/testing.md, "Body and movement"): one registry every stance step reads, so switching a
/// judge from recording to asserting is a one-line edit of <see cref="Asserting"/> or <see cref="Pending"/>. Whole-step judges
/// (I1, I2, I4, <c>I1-height</c>, the whole-step I19, the I6 tally) run in <see cref="End"/>; a step's own clauses run
/// in its body through <see cref="Judge"/> and fold with <c>SelfTestRunner.Conclude</c>. Every verdict writes one
/// <c>[selftest] judge</c> line; a key that does not assert writes <c>RECORD</c> and leaves the step's pass or fail
/// alone. The limits are their starting values, never a product band.
/// </summary>
internal static class StanceJudges
{
    /// <summary>Keys that assert; each starts asserting with the change that should make it hold.</summary>
    internal static readonly HashSet<string> Asserting = new(StringComparer.Ordinal)
    {
        // Nothing in the body redesign changes how far the head bone turns on the neck.
        "vr.302-head-bone",
        // #169 M2: climb forces mark nothing, steady forces walk on the own share, outside forces are never walked
        // back.
        "vr.54-topout",
        "vr.54-walk-after-delay",
        "vr.305-wind-step",
        "I10@vr.304-push-moves-view",
        "I10@vr.305-wind-through-glance",
        // #169 M4: the debt is measured at the neck, so a glance or a pitch on it owes nothing; the belt and the crouch
        // read the same neck.
        "I16@vr.302-glance-still",
        "I16@vr.273-look-down-step-back",
        "vr.303-belt",
        "vr.40-crouch",
        "vr.40-pitched-bow",
        // #169 M5: the anchor has no yaw term and every placement is zero-debt behind black, so the view's artificial
        // step stays still and every placement is unseen; a recenter, a ragdoll's return and the far fade start with no
        // debt.
        "I1",
        "I2",
        "vr.308",
        "vr.148-return",
        "vr.310-far-fade",
        // #169 M7: the pivot keeps the body under the head through every turn, with no stride, and never onto a drop.
        "I5",
        "I15",
        "I17",
        "I15@vr.315-pivot-probe",
        "I5@vr.315-pivot-probe",
        "vr.315-equip-once",
        // The #169 M0 decision keeps the sloped pieces (vr.315: sloped foot depth 0.000-0.001 m against 0.008 level).
        "vr.315-slope",
        "I16@vr.45b-head-turn",
        "vr.45b-facing",
        "vr.300-heading",
        "I9a@vr.307-ledge-lean",
        "I9-slope@vr.307-ledge-lean",
        "vr.311",
        "vr.311-walk-turn",
        "vr.310-snaps",
        "vr.310-far-180",
        "vr.305-no-pivot-on-impulse",
        "no-ledge-refusal",
        // #169 M8: the lean bends for the debt less the step back and the rest, clamped and faded while walking, from
        // the step's eye that turns with the heading: no creep after a turn reaches it, and a walker stays upright.
        "vr.45-bend",
        "I11-torso@vr.396-walk-forward-room",
        // #169 M9a: the walk tolerates the 0.15 m band and steps for real past it (one push of at least MinInput, two
        // at most, the leftover the rest), so the body stands upright inside the band and no push starts inside it.
        "I3",
        "I4",
        "I6",
        "I7",
        "I12",
        "vr.45-hold-still",
        "vr.45-fast-lean",
        "vr.45-far-lean",
        "vr.273-no-push",
        "vr.273-quick-look",
        "vr.301-at-once",
        "I11@vr.301-room-step",
        "I11@vr.396-walk-forward-room",
        "I9b@vr.307-ledge-lean",
        "vr.307-control",
        "vr.310-lean",
        "vr.312",
        // #290: the view hold holds through a reach, a grab and a recenter's settle.
        "vr.318",
        // #299: the body hold holds through both arms swung forward into a grab.
        "vr.319",
        // #293: the lean lands the drawn eyes where its bend solved for, a bend limit's share taken off (#356).
        "vr.45-reach",
        "vr.45-inside-band",
        "vr.300-inside-band",
        "vr.301-inside-band",
        "vr.302-inside-band",
        // glances at the warning stretch's edge: the glance rule's in-game check
        "vr.302-stretch-edge",
        "vr.307-inside-band",
        // #169 M9b: the stick walk's own travel brings the body back under the head (the stick share of the absorb),
        // with no glide and no push after it; the view's height holds while PeakXR moves the feet.
        "I18@vr.309b-stick-forward",
        "I18@vr.309c-stick-right",
        "I18@vr.395-walk-forward-stick",
        "vr.309-no-push",
        "vr.309-wall",
        "vr.395-walk",
        "I1-height",
        // #107: standing still, the view less the ground under a probe pinned at the baseline stays within 0.03 m.
        // Expected red until #107 is resolved.
        "I1-view-ground",
        // #169 M9c: the step warning ticks on the off hand only in the last stretch before a step, and never for a
        // glance, a turn, a stick walk or a room walk.
        "I19",
        // #169 M11: the vignette reads the view's artificial step, so a stance walk the room anchor absorbs closes
        // nothing.
        "vr.301-vignette",
        // #169 M12: the fixed VR idle keeps the stance through a pickup and a drop, and the eye model re-learns on
        // still stands, so neither starts a walk.
        "vr.314-item-switch",
        // #183/#169 torso model: the hands drive the chest, the neck limits it, a look down at the body holds it.
        "vr.45b-feet-twist",
        "vr.45b-eyes-twist",
        "vr.45b-twist-mirror",
        "vr.311-twist-item",
        "vr.311-walk-mirror",
        "vr.45c-glance-still",
        "vr.45c-point-self",
        "vr.45c-hand-face",
        "vr.45c-hands-down-60",
        "vr.45c-reach-side",
        "vr.45c-slots-32",
        "vr.45c-pack-60",
        "vr.45c-pack-120",
        "vr.45c-crossed",
        "vr.45c-look-belt",
        "vr.45c-look-deep",
        "vr.45c-look-ahead",
        "vr.45c-look-turn",
        "vr.45c-cliff",
        "vr.45c-slope",
        "vr.45c-aim-down",
        "vr.45c-walk-release",
        "vr.45c-twist-lean",
        // #50: a stance push the walk waited out sends no move bit, so peers see the body slide; a stepped push and
        // every stick walk send the gait.
        "I20",
        "I20-stick",
    };

    /// <summary>Qualified keys a bare <see cref="Asserting"/> key does not cover yet: the step waits on a later unit.</summary>
    internal static readonly HashSet<string> Pending = new(StringComparer.Ordinal) { };

    /// <summary>Keys that record by design and never assert, so the "not asserting" line leaves them out.</summary>
    internal static readonly HashSet<string> RecordOnlyByDesign = new(StringComparer.Ordinal)
    {
        "vr.314-idle",
        "vr.315-noise-floor",
    };

    // The limits the noise floor covers (vr.315-noise-floor measures each with the head still, with its fps). Each
    // keeps its starting value and is raised only to 1.5 x the largest floor a measuring run reads, never lowered.

    /// <summary>I15: the drawn root's travel past the pivot's pieces (m). After a snap, past the applied pieces on the
    /// last frame (<see cref="StanceWindow.RootOffPieces"/>); through a smooth turn, at every frame past the pieces as
    /// drawn (<see cref="StanceWindow.RootOffPiecesMost"/>). I15's starting value; a still head's reading of each is its
    /// floor.</summary>
    internal const float I15OffPieces = 0.01f;

    /// <summary>I15: the drawn root's travel through a 180 degree snap (m), its starting value.</summary>
    internal const float I15HalfTurn = 0.9f;

    /// <summary>I17: the debt's largest jump in one turning frame beyond the head's own motion (m). I17's starting
    /// value; a still head's per-frame debt change is its floor.</summary>
    internal const float I17TurnJump = 0.01f;

    /// <summary>vr.45b-arm-drag: the hip's largest level move off the mass centre in the body's heading frame through a
    /// head turn (m). The hands following the head swing round a body that has not turned, and the game answers each
    /// part's pull on the hip (Bodypart.cs:193-206). The u5 calibration run read 0.040, 0.074, 0.098 and 0.067 m (turns
    /// 40, 90, 180, 70 at 20 deg/s): the limit is the worst plus a third, so it flags a drag grown past today's and
    /// records until #183's decision (a fix tightens it).</summary>
    internal const float ArmDragMost = 0.13f;

    /// <summary>I1: the view's largest level artificial step in one judged frame (m). I1's starting value; per frame,
    /// so its floor is read at the window's fps.</summary>
    internal const float I1FrameStep = 0.002f;

    /// <summary><c>I1-height</c>'s settle clause: the view off the body's eye height 2 s after the feet stop (m), its
    /// starting value.</summary>
    internal const float I1HeightSettle = 0.03f;

    /// <summary><c>I1-height</c>'s rate clause counts frames whose vertical step passes the follow's rate by more
    /// than this (m): none, past the 0.5 mm rounding <c>StanceSampler</c> already allows.</summary>
    internal const float I1HeightRateSlack = 0f;

    /// <summary>I11: the physical torso forward of its baseline through a walk (m), its starting value.</summary>
    internal const float I11Torso = 0.05f;

    // A fixed limit, outside the noise-floor rule above: raising it is an edit through review with a run as its reason.

    /// <summary>I18 on vr.309c: the most the view's cumulative level displacement led the body's along the stick's
    /// heading after <see cref="StanceWindow.LeadAxisFrom"/> of walk (m), less the same step's no-debt control walk's
    /// lead. A no-debt stick walk leads on its own (one run: control 0.0314 m against 0.0218 m judged), so the debt's
    /// share is the difference; a control with no lead read fails. A displacement over about 2.5 m of walk is not a
    /// per-frame step (<see cref="I1FrameStep"/>); 0.01 m matches I18's view-past-body slack
    /// (<c>ViewTravel &lt;= RootTravel + 0.01</c>).</summary>
    internal const float I18Lead = 0.01f;

    /// <summary>The #169 M0 probes: sampled like stance steps, but no bare key covers them.</summary>
    static readonly string[] Probes = { "vr.314-idle-eyes", "vr.315-pivot-probe" };

    /// <summary>The stance steps, but vr.390 (flat only: no view is placed) and the probes.
    /// I1, I2 and I4 run on each of these and on no other step.</summary>
    internal static readonly string[] StanceSteps =
    {
        "vr.40-physical-crouch",
        "vr.45-lean",
        "vr.45b-head-turn",
        "vr.45c-torso-cases",
        "vr.273-look-down-step-back",
        "vr.300-snap-turn-step",
        "vr.301-room-step",
        "vr.302-glance-still",
        "vr.303-belt-look-down",
        "vr.304-push-moves-view",
        "vr.305-wind-through-glance",
        "vr.395-walk-forward-stick",
        "vr.396-walk-forward-room",
        "vr.46-lunge",
        "vr.54-mantle",
        "vr.148-ragdoll-getup",
        "vr.307-ledge-lean",
        "vr.308-recenter-turned",
        "vr.309-stick-snap",
        "vr.309b-stick-forward",
        "vr.309c-stick-right",
        "vr.309d-stick-wall",
        "vr.310-body-held",
        "vr.311-item-snap",
        "vr.312-glance-from-rest",
        "vr.317-step-warning",
        "vr.318-view-hold-reach",
        "vr.319-two-arm-swing",
    };

    /// <summary>Which steps run each per-step invariant judge; I1, I2 and I4 run on
    /// <see cref="StanceSteps"/>. A judge not attached to a step writes no line for it.</summary>
    static readonly Dictionary<string, string[]> Attached = new(StringComparer.Ordinal)
    {
        ["I3"] = new[]
        {
            "vr.45-lean",
            "vr.45b-head-turn",
            "vr.273-look-down-step-back",
            "vr.300-snap-turn-step",
            "vr.301-room-step",
            "vr.308-recenter-turned",
            "vr.309-stick-snap",
            "vr.312-glance-from-rest",
        },
        ["I5"] = new[]
        {
            "vr.45b-head-turn",
            "vr.45c-torso-cases",
            "vr.300-snap-turn-step",
            "vr.302-glance-still",
            "vr.311-item-snap",
            "vr.315-pivot-probe",
        },
        ["I6"] = new[] { "vr.45-lean", "vr.273-look-down-step-back", "vr.301-room-step" },
        ["I7"] = new[] { "vr.45-lean", "vr.273-look-down-step-back", "vr.301-room-step" },
        ["I20"] = new[] { "vr.45-lean", "vr.273-look-down-step-back", "vr.301-room-step" },
        ["I10"] = new[] { "vr.304-push-moves-view", "vr.305-wind-through-glance" },
        ["I11"] = new[] { "vr.396-walk-forward-room", "vr.301-room-step" },
        ["I12"] = new[] { "vr.273-look-down-step-back" },
        ["I15"] = new[]
        {
            "vr.300-snap-turn-step",
            "vr.311-item-snap",
            "vr.310-body-held",
            "vr.315-pivot-probe",
        },
        ["I16"] = new[] { "vr.45b-head-turn", "vr.273-look-down-step-back", "vr.302-glance-still" },
        ["I17"] = new[] { "vr.45b-head-turn", "vr.300-snap-turn-step", "vr.311-item-snap" },
        ["I18"] = new[]
        {
            "vr.309b-stick-forward",
            "vr.309c-stick-right",
            "vr.395-walk-forward-stick",
        },
        ["I19"] = new[]
        {
            "vr.317-step-warning",
            "vr.45-lean",
            "vr.307-ledge-lean",
            "vr.45b-head-turn",
            "vr.45c-torso-cases",
            "vr.300-snap-turn-step",
            "vr.301-room-step",
            "vr.302-glance-still",
            "vr.309-stick-snap",
            "vr.309b-stick-forward",
            "vr.309c-stick-right",
            "vr.309d-stick-wall",
            "vr.310-body-held",
            "vr.312-glance-from-rest",
            "vr.395-walk-forward-stick",
        },
    };

    /// <summary>Steps whose row in docs/testing.md says "no step warning tick" for the whole step outside its parts;
    /// the whole-step I19 then also wants no tick at all. vr.300, vr.309b, vr.309c and vr.395 hold 0.12 m inside the
    /// stretch on purpose; the whole-step I19 judges the off hand and the peak. vr.312's (b) leans past the band and
    /// must tick before its push (I19), so its glances are judged in their own windows (#169).</summary>
    static readonly HashSet<string> NoTickSteps = new(StringComparer.Ordinal)
    {
        "vr.45b-head-turn",
        "vr.302-glance-still",
    };

    /// <summary>Clauses judged under their own key even inside a <see cref="Part"/> (vr.307's pivot clause).</summary>
    static readonly HashSet<string> NeverRouted = new(StringComparer.Ordinal)
    {
        "I9a@vr.307-ledge-lean",
    };

    /// <summary>I6's seven displacements: each step's count, and the run's tally of closes within
    /// <see cref="LocomotionInput.StanceMaxPushes"/> (one-push closes noted). vr.273's look-down walks only where its
    /// step back passes the eyes' lead, so it is judged on the step and left out of the tally.</summary>
    static readonly Dictionary<string, int> TallyExpected = new(StringComparer.Ordinal)
    {
        ["vr.45-lean"] = 5,
        ["vr.301-room-step"] = 2,
    };

    static readonly Dictionary<string, int> displaced = new(StringComparer.Ordinal);
    static readonly Dictionary<string, int> onePush = new(StringComparer.Ordinal);
    static readonly Dictionary<string, int> closed = new(StringComparer.Ordinal);
    static readonly HashSet<string> tallyRan = new(StringComparer.Ordinal);

    static readonly SortedSet<string> recorded = new(StringComparer.Ordinal);
    static readonly List<string> stepNotes = new();
    static int pushes0;
    static int stalls0;
    static int exhausted0;
    static int shortRests0;
    static int suppressed0;
    static int outside0;
    static int contact0;
    static int steady0;
    static int shoves0;
    static int cues0;
    static int ledge0;
    static int pieces0;
    static int sweep0;
    static int turn0;
    static int drops0;
    static int warnOns0;
    static int warnOffs0;
    static int warnTicks0;
    static float stickAbsorbed0;
    static bool baselineAsked;

    /// <summary>The stance step being judged, null between steps.</summary>
    internal static string Step { get; private set; }

    /// <summary>
    /// A part of the step inside the 0.15 m band: while set, every invariant judge but I1, I2 and I4, and the
    /// step's own clauses, report under this named clause. The step sets it around the part and clears it after.
    /// </summary>
    internal static string Part { get; set; }

    /// <summary>The runner starts a stance session for this step (<c>SelfTestRunner.Run</c>).</summary>
    internal static bool Judged(string id) =>
        Array.IndexOf(StanceSteps, id) >= 0 || Array.IndexOf(Probes, id) >= 0;

    /// <summary>Starts a step's session: the sampler, the counter snapshot, no part and no baseline.</summary>
    internal static void Begin(string id)
    {
        Step = id;
        Part = null;
        baselineAsked = false;
        stepNotes.Clear();
        pushes0 = StanceCounters.Pushes;
        stalls0 = StanceCounters.Stalls;
        exhausted0 = StanceCounters.Exhaustions;
        shortRests0 = LocomotionInput.StanceShortRests;
        suppressed0 = StanceCounters.Suppressions;
        outside0 = StanceCounters.OutsideMarks;
        contact0 = StanceCounters.ContactMarks;
        steady0 = StanceCounters.SteadyMarks;
        shoves0 = StanceCounters.Shoves;
        cues0 = StanceCounters.SuppressionCues;
        ledge0 = StanceCounters.LedgeRefusals;
        pieces0 = StanceCounters.Pieces;
        sweep0 = StanceCounters.SweepRefusals;
        turn0 = StanceCounters.TurnRefusals;
        drops0 = StanceCounters.PivotDrops;
        warnOns0 = StanceCounters.WarnOns;
        warnOffs0 = StanceCounters.WarnOffs;
        warnTicks0 = StanceCounters.WarnTicks;
        stickAbsorbed0 = StanceCounters.StickAbsorbed;
        if (TallyExpected.ContainsKey(id))
        {
            displaced[id] = 0;
            onePush[id] = 0;
            closed[id] = 0;
            tallyRan.Remove(id);
        }
        StanceSampler.Start();
    }

    /// <summary>
    /// I4's baseline, once per step before its first scripted motion: waits up to 3 s for a still stand (grounded,
    /// upright, no climb, rope, carry or takeover, the stick idle, the mass centre's level speed under 0.05 m/s, the
    /// chest untwisted over the hips as a rest needs (<see cref="StanceSampler.Untwisted"/>), for 0.5 s), then records
    /// the physical torso's offset from the hip. Nothing outside a stance session. A step that changes the standing pose before its judged part (vr.311 takes an item in hand, which moves the hands and
    /// the torso 0.05 m with them) asks again with <paramref name="retake"/>, which drops the rest running then
    /// (<see cref="StanceSampler.RestartRest"/>).
    /// </summary>
    internal static IEnumerator Baseline(bool retake = false)
    {
        if (Step == null)
            yield break;
        if (baselineAsked && !retake)
        {
            stepNotes.Add("I4 baseline: a second call ignored");
            yield break;
        }
        baselineAsked = true;
        if (retake)
            StanceSampler.RestartRest();
        float t0 = Time.unscaledTime;
        float calmFrom = t0;
        var c = Character.localCharacter;
        var last = c != null ? RigDriver.ViewRoot(c) : Vector3.zero;
        while (Time.unscaledTime - t0 < 3f)
        {
            yield return null;
            c = Character.localCharacter;
            if (c == null)
                yield break;
            var root = RigDriver.ViewRoot(c);
            float dt = Mathf.Max(Time.unscaledDeltaTime, 1e-4f);
            bool calm =
                StanceSampler.RestGate(c)
                && StanceSampler.Untwisted
                && !c.data.isClimbingAnything
                && Level(root - last) / dt < 0.05f;
            last = root;
            if (!calm)
                calmFrom = Time.unscaledTime;
            else if (Time.unscaledTime - calmFrom >= 0.5f)
            {
                StanceSampler.PinViewGround();
                StanceSampler.Baseline = StanceSampler.TorsoHipOf(c);
                yield break;
            }
        }
        StanceSampler.PinViewGround();
        StanceSampler.Baseline = StanceSampler.TorsoHipOf(c);
        stepNotes.Add(
            F(
                $"I4 baseline taken unsettled, the chest twisted {Avatar.AvatarPatches.BodyFacing.Twist:0.0} deg over the hips"
            )
        );
    }

    /// <summary>
    /// Ends the step's session: stops the sampler and, when <paramref name="judge"/>, judges the whole-step
    /// invariants. Returns their asserting failures and their notes (<c>not asserted:</c> segments included), each
    /// joined with <c>"; "</c> or null, for <c>SelfTestRunner.Run</c> to fold before it records the step.
    /// </summary>
    internal static (string Fails, string Notes) End(bool judge)
    {
        StanceSampler.Stop();
        string step = Step;
        Part = null;
        if (step == null)
            return (null, null);
        if (TallyExpected.TryGetValue(step, out int expected))
        {
            if (displaced.TryGetValue(step, out int n) && n == expected)
                tallyRan.Add(step);
            else
                tallyRan.Remove(step);
        }
        var fails = new List<string>();
        var notes = new List<string>(stepNotes);
        stepNotes.Clear();
        if (!judge)
            notes.Add("stance judges: step skipped");
        else
            JudgeWholeStep(step, fails, notes);
        Step = null;
        return (
            fails.Count > 0 ? string.Join("; ", fails) : null,
            notes.Count > 0 ? string.Join("; ", notes) : null
        );
    }

    static void JudgeWholeStep(string step, List<string> fails, List<string> notes)
    {
        if (Array.IndexOf(StanceSteps, step) >= 0)
        {
            // These steps switch the root latch by design, so judging none fails instead of passing on a note.
            bool needSwitch = step is "vr.54-mantle" or "vr.46-lunge";
            if (StanceSampler.JudgedFrames == 0 && StanceSampler.SwitchFrames == 0 && !needSwitch)
                notes.Add("I1: no judged frames");
            else
            {
                Judge(
                    "I1",
                    // A root switch's 0.01 m is under a third of the smallest one a run logged
                    // (0.033 m shifted), so a switch that leaks its jump fails.
                    StanceSampler.StepMost <= I1FrameStep
                        && StanceSampler.StepSum <= 0.02f
                        && StanceSampler.SwitchMost <= 0.01f
                        && (!needSwitch || StanceSampler.SwitchFrames > 0),
                    F(
                        $"{StanceSampler.StepMost:0.0000} m in a frame, {StanceSampler.StepSum:0.000} m summed over {StanceSampler.JudgedFrames} frames, {StanceSampler.SwitchFrames} root switches judged, worst {StanceSampler.SwitchMost:0.000} m"
                    ),
                    F(
                        $"{I1FrameStep:0.0000} m a frame, 0.02 m summed, a root switch 0.01 m (lag, hold past the body's frame travel, origin)"
                    ),
                    fails,
                    notes
                );
                notes.Add("I1 by cause: " + StanceSampler.StepCauses);
            }
            if (StanceSampler.HeightFrames < 2)
                notes.Add("I1-height: no judged frames");
            else
                // What a player sees: the view never rises or drops faster than the follow's rate, and 2 s after the
                // feet stop it sits on the standing body's eye height and stays there from stand to stand; the running
                // sum's range stays a note.
                Judge(
                    "I1-height",
                    StanceSampler.HeightFast == 0
                        && (
                            StanceSampler.HeightSettleFrames == 0
                            || StanceSampler.HeightSettleMost <= I1HeightSettle
                        )
                        // Its limit comes from this step's launches; elsewhere the drift is a note.
                        && (
                            step != "vr.45-lean"
                            || StanceSampler.HeightStands >= 2
                                && StanceSampler.HeightDrift <= StandingDrift.Most
                        ),
                    F(
                        $"the view's vertical step past its rate on {StanceSampler.HeightFast} frames (worst {StanceSampler.HeightFastMost:0.0000} m over); 2 s after the feet: {StanceSampler.HeightSettleMost:0.000} m off the body's eye height over {StanceSampler.HeightSettleFrames} frames{(StanceSampler.HeightSettleFrame >= 0 ? F($" (worst f{StanceSampler.HeightSettleFrame})") : "")}; drift between {StanceSampler.HeightStands} stands {StanceSampler.HeightDrift:0.0000} m; running range {StanceSampler.HeightRange:0.000} m (note)"
                    ),
                    F(
                        $"the follow's rate, {I1HeightSettle:0.000} m standing, drift {StandingDrift.Most:0.0000} m over 2 stands or more (vr.45-lean)"
                    ),
                    fails,
                    notes
                );
            // #107: a still stand's view follows only the ground under a probe pinned at the baseline; under 60 still
            // frames (no baseline, or a walk the whole time) reads as not measured and fails.
            if (step is "vr.45-lean" or "vr.45b-head-turn" or "vr.273-look-down-step-back")
                Judge(
                    "I1-view-ground",
                    StillViewGround.Judge(StanceSampler.StillRange, StanceSampler.StillFrames),
                    F(
                        $"view less the fixed-probe ground {StanceSampler.StillRange:0.000} m over {StanceSampler.StillFrames} still frames (view alone {StanceSampler.ViewSpan:0.000} m, fixed ground {StanceSampler.FixedGroundSpan:0.000} m, {StanceSampler.StillRangeWithEase:0.000} m with the walk's ease counted)"
                    ),
                    "0.03 m",
                    fails,
                    notes
                );
            Judge(
                "I2",
                StanceSampler.Unfaded == 0,
                F(
                    $"{StanceSampler.Placements} placements, {StanceSampler.Unfaded} not black{(StanceSampler.GameWarps > 0 ? F($", {StanceSampler.GameWarps} game warps without a fade (noted)") : "")}"
                ),
                "0 not black",
                fails,
                notes
            );
            JudgeRests(fails, notes);
            // vr.307 expects refusals at its edge and counts them under I9a.
            if (step != "vr.307-ledge-lean")
            {
                int refused = StanceCounters.LedgeRefusals - ledge0;
                Judge(
                    "no-ledge-refusal",
                    refused == 0,
                    F($"{refused} pivot pieces the ledge guard refused"),
                    "0",
                    fails,
                    notes
                );
            }
        }
        if (Runs("I19", step))
        {
            bool none = NoTickSteps.Contains(step);
            Judge(
                "I19",
                StanceSampler.DominantTicks == 0
                    // The vocabulary's step-warning ramp tops out at 0.22 felt; the margin is float rounding.
                    && StanceSampler.TickPeak <= 0.221f
                    && (!none || StanceSampler.OffTicks == 0),
                F(
                    $"whole step: {StanceSampler.OffTicks} off-hand ticks, {StanceSampler.DominantTicks} on the dominant hand, peak {StanceSampler.TickPeak:0.00}{(StanceSampler.PartTicks > 0 ? F($" ({StanceSampler.PartTicks} more inside parts)") : "")}"
                ),
                none ? "0 ticks" : "0 dominant, peak 0.22",
                fails,
                notes
            );
        }
        if (step is "vr.309b-stick-forward" or "vr.395-walk-forward-stick")
            Judge(
                "I20-stick",
                StanceSampler.StickFrames > 0 && StanceSampler.StickMismatch == 0,
                F(
                    $"{StanceSampler.StickMismatch} of {StanceSampler.StickFrames} stick frames synced other move bits than the local input"
                ),
                "0 of at least 1",
                fails,
                notes
            );
        if (step == "vr.301-room-step")
            JudgeTally(fails, notes);
        notes.Add(
            F(
                $"stance: {StanceCounters.Pushes - pushes0} pushes ({StanceCounters.Stalls - stalls0} stalled, {StanceCounters.Exhaustions - exhausted0} exhausted, {LocomotionInput.StanceShortRests - shortRests0} rested short, {StanceCounters.Suppressions - suppressed0} suppressed), {StanceCounters.OutsideMarks - outside0} outside marks ({StanceCounters.ContactMarks - contact0} contact, {StanceCounters.SteadyMarks - steady0} steady), {StanceCounters.Shoves - shoves0} shoves, {StanceCounters.SuppressionCues - cues0} suppression cues, stick share {StanceCounters.StickAbsorbed - stickAbsorbed0:0.000} m, {StanceCounters.Pieces - pieces0} pivot pieces ({StanceCounters.LedgeRefusals - ledge0} ledge and {StanceCounters.SweepRefusals - sweep0} sweep refusals, {StanceCounters.TurnRefusals - turn0} turns refused, {StanceCounters.PivotDrops - drops0} ledger drops), step warning {StanceCounters.WarnOns - warnOns0} on, {StanceCounters.WarnOffs - warnOffs0} off, {StanceCounters.WarnTicks - warnTicks0} ticks, {StanceSampler.Frames} frames at {StanceSampler.Fps:0} fps"
            )
        );
    }

    static void JudgeRests(List<string> fails, List<string> notes)
    {
        if (StanceSampler.Baseline == null)
        {
            Judge("I4", false, "no baseline", "0.03 m", fails, notes);
            return;
        }
        if (StanceSampler.Rests.Count == 0)
        {
            notes.Add("I4: no rest");
            return;
        }
        foreach (var rest in StanceSampler.Rests)
            Judge(
                "I4",
                rest.Most <= 0.03f,
                F($"rest at {rest.At:0.0} s: torso-hip {rest.Most:0.000} m off the baseline"),
                "0.03 m",
                fails,
                notes
            );
    }

    /// <summary>I6's run tally, in vr.301 (after vr.45 in BodySteps): at least 5 of the 7 displacements closed
    /// within <see cref="LocomotionInput.StanceMaxPushes"/> (the walk's follow-up push to the band is intended), the
    /// one-push count a note.</summary>
    static void JudgeTally(List<string> fails, List<string> notes)
    {
        foreach (var s in TallyExpected.Keys)
        {
            if (!tallyRan.Contains(s))
            {
                notes.Add("I6 tally: vr.45 or vr.301 did not count all their displacements");
                return;
            }
        }
        int ones = 0;
        int closedSum = 0;
        foreach (var s in TallyExpected.Keys)
        {
            ones += onePush[s];
            closedSum += closed[s];
        }
        Judge(
            "I6",
            closedSum >= 5,
            F(
                $"tally {closedSum} of 7 closed within {LocomotionInput.StanceMaxPushes} pushes ({ones} in one push)"
            ),
            "5",
            fails,
            notes
        );
    }

    /// <summary>A note for the step that is not a verdict (End appends it).</summary>
    internal static void Note(string note)
    {
        if (Step != null)
            stepNotes.Add(note);
    }

    /// <summary>
    /// One verdict: writes the judge line and, by the key rule, adds an asserting failure to
    /// <paramref name="fails"/> or a <c>not asserted:</c> segment to <paramref name="notes"/>. A bare invariant key
    /// (<c>I3</c>) or a qualified one (<c>I16@vr.302-glance-still</c>) is an invariant judge and writes nothing on a
    /// step its row does not attach it to; any other key is a named clause. <paramref name="w"/> gives the frame
    /// rate over the judged span (I13), else the step's.
    /// </summary>
    internal static void Judge(
        string key,
        bool ok,
        string value,
        string limit,
        List<string> fails,
        List<string> notes,
        StanceWindow w = null
    )
    {
        string step = Step;
        if (step == null)
            return;
        int at = key.IndexOf('@', StringComparison.Ordinal);
        string inv = at < 0 ? key : key.Substring(0, at);
        bool invariant = IsInvariant(inv);
        string on = at < 0 ? step : key.Substring(at + 1);
        if (invariant && !Runs(inv, on))
            return;
        string line = invariant ? inv + "@" + on : key;
        bool asserts = invariant ? Asserts(inv, on) : Asserting.Contains(key);
        if (
            Part != null
            && !(invariant && inv is "I1" or "I2" or "I4")
            && !NeverRouted.Contains(line)
        )
        {
            if (line != Part)
                value = line + " " + value;
            line = Part;
            asserts = Asserting.Contains(Part);
        }
        float fps = w != null ? w.Fps : StanceSampler.Fps;
        // A RECORD line still says how the asserting rule would read it, so the #169 M0 table builds from the log.
        string status =
            !asserts ? (ok ? "RECORD would PASS" : "RECORD would FAIL")
            : ok ? "PASS"
            : "FAIL";
        Plugin.Log.LogInfo(
            F($"[selftest] judge {step} {line} {status} {value} limit {limit} fps {fps:0}")
        );
        if (!asserts)
        {
            recorded.Add(line);
            notes.Add(
                $"not asserted: {line} {(ok ? "would PASS" : "would FAIL")} {value} limit {limit}"
            );
        }
        else if (!ok)
            fails.Add($"{line} {value} limit {limit}");
    }

    /// <summary>The key rule (docs/testing.md, "Body and movement"): an invariant judge for <paramref name="inv"/> on
    /// <paramref name="step"/> asserts when its qualified key asserts, or its bare key does and the step is neither
    /// pending nor a probe.</summary>
    static bool Asserts(string inv, string step) =>
        Asserting.Contains(inv + "@" + step)
        || Asserting.Contains(inv)
            && !Pending.Contains(inv + "@" + step)
            && Array.IndexOf(Probes, step) < 0;

    /// <summary><c>I</c> and digits only: <c>I9a</c>, <c>I1-height</c> or <c>I11-torso</c> are named clauses.</summary>
    static bool IsInvariant(string key)
    {
        if (key.Length < 2 || key[0] != 'I')
            return false;
        for (int i = 1; i < key.Length; i++)
        {
            if (key[i] < '0' || key[i] > '9')
                return false;
        }
        return true;
    }

    static bool Runs(string inv, string step) =>
        inv is "I1" or "I2" or "I4"
            ? Array.IndexOf(StanceSteps, step) >= 0
            : Attached.TryGetValue(inv, out var steps) && Array.IndexOf(steps, step) >= 0;

    /// <summary><c>[selftest] stance keys not asserting: ...</c>: every key that recorded in this run and neither
    /// asserts nor records by design; <c>none</c> when there is none. <c>SelfTestRunner.Finish</c> writes it.</summary>
    internal static string NotAssertingLine()
    {
        var keys = new List<string>();
        foreach (var key in recorded)
        {
            if (RecordOnlyByDesign.Contains(key) || KeyAsserts(key))
                continue;
            keys.Add(key);
        }
        return "[selftest] stance keys not asserting: "
            + (keys.Count == 0 ? "none" : string.Join(", ", keys));
    }

    static bool KeyAsserts(string key)
    {
        int at = key.IndexOf('@', StringComparison.Ordinal);
        string inv = at < 0 ? key : key.Substring(0, at);
        return at > 0 && IsInvariant(inv)
            ? Asserts(inv, key.Substring(at + 1))
            : Asserting.Contains(key);
    }

    // ---------------------------------------------------------------- clause helpers

    /// <summary>A named clause's "no push" over <paramref name="w"/>.</summary>
    internal static void NoPush(
        string key,
        string at,
        StanceWindow w,
        List<string> fails,
        List<string> notes
    ) => Judge(key, w.Pushes == 0, F($"{at}: {w.Pushes} pushes"), "0 pushes", fails, notes, w);

    /// <summary>The drawn eyes' level distance from the view (no <c>ViewHeld</c> subtracted) and the body's facing
    /// off the look (degrees); NaN without eye renderers.</summary>
    internal static float EyesOff(Character c, out float facing)
    {
        facing = float.NaN;
        var rig = VRRig.Instance;
        if (
            c == null
            || rig == null
            || rig.Head == null
            || !RigDriver.TryEyeRenderers(c, out var drawn)
        )
            return float.NaN;
        facing = Mathf.Abs(
            Mathf.DeltaAngle(RigDriver.BodyHeading(c, 0f), RigDriver.LookHeading(c, 0f))
        );
        return Level(drawn - rig.Head.position);
    }

    /// <summary>I3's limit: the band plus the renderers' spread, or after a walk that closed, the parts its gap is made
    /// of (<see cref="SelfTestChecks.ClosedEyesLimit"/>, #123).</summary>
    internal static float EyesLimit(bool closed) =>
        closed ? SelfTestChecks.ClosedEyesLimit(Level(RigDriver.ViewHeld)) : 0.17f;

    /// <summary>I3: looking level with the body facing within 6 degrees of the look, the drawn eyes within 0.17 m
    /// level of the view, or within a closed walk's parts (<paramref name="closed"/>, <see cref="EyesLimit"/>), whose
    /// own remainder is then judged too (<see cref="SelfTestChecks.ClosedWalkDebt"/>): the eye model's lean to the left
    /// can hide a walk that stopped short. <paramref name="most"/>, when given, replaces the eyes' limit. The value also
    /// prints the terms the gap is made of, forward and right of the body: the stance debt at the judge, the view hold's offset and the renderers off the eye model (#301).</summary>
    internal static void I3(
        Character c,
        string at,
        bool closed,
        List<string> fails,
        List<string> notes,
        float most = float.NaN
    )
    {
        if (float.IsNaN(most))
            most = EyesLimit(closed);
        float off = EyesOff(c, out float facing);
        if (float.IsNaN(off))
        {
            notes.Add($"I3 {at}: no eye renderers to read");
            return;
        }
        if (facing > 6f)
        {
            notes.Add(
                F(
                    $"I3 {at}: the body faces {facing:0} deg off the look, not judged ({off:0.000} m)"
                )
            );
            return;
        }
        var f = Quaternion.Euler(0f, RigDriver.BodyHeading(c, 0f), 0f) * Vector3.forward;
        var r = new Vector3(f.z, 0f, -f.x);
        var debt = RigDriver.StanceDebt;
        var held = RigDriver.ViewHeld;
        var seen = RigDriver.RenderersFromModel(c);
        Judge(
            "I3",
            closed ? SelfTestChecks.ClosedWalkStands(off, Level(debt), most) : off <= most,
            F(
                $"{at}: drawn eyes {off:0.000} m off the view{(StanceSampler.AtRest ? "" : ", not at rest")}; debt f{Vector3.Dot(debt, f):0.000} r{Vector3.Dot(debt, r):0.000}, view hold f{Vector3.Dot(held, f):0.000} r{Vector3.Dot(held, r):0.000}, renderers-model f{Vector3.Dot(seen, f):0.000} r{Vector3.Dot(seen, r):0.000}"
            ),
            closed
                ? F($"{most:0.000} m, the debt {SelfTestChecks.ClosedWalkDebt:0.000} m")
                : F($"{most:0.000} m"),
            fails,
            notes
        );
    }

    /// <summary>I5 over <paramref name="w"/>: no push, the mass centre within <paramref name="most"/> (0.05 m) beyond the
    /// pivot's own pieces, no foot lifted 0.02 m. The value names the foot that rose most and what the body did then
    /// (<see cref="StanceWindow.LiftNote"/>).</summary>
    internal static void I5(
        string at,
        StanceWindow w,
        List<string> fails,
        List<string> notes,
        float most = 0.05f
    ) =>
        Judge(
            "I5",
            w.Pushes == 0 && w.RootOffPiecesMost <= most && w.LiftMost < 0.02f,
            F(
                $"{at}: {w.Pushes} pushes, mass centre {w.RootOffPiecesMost:0.000} m beyond {w.Pieces} pivot pieces ({w.PieceTravel:0.000} m), foot lift {w.LiftMost:0.000} m{(w.LiftNote.Length > 0 ? " (" + w.LiftNote + ")" : "")}"
            ),
            F($"0 pushes, {most:0.00} m, 0.02 m"),
            fails,
            notes,
            w
        );

    /// <summary>I6 for one displacement: it fails only past two pushes; the value says whether one closed it.
    /// Counted toward the run's tally on vr.45 and vr.301: closed when its walk took 1 to
    /// <see cref="LocomotionInput.StanceMaxPushes"/> pushes and never ran out of them.</summary>
    internal static void I6(string at, StanceWindow w, List<string> fails, List<string> notes)
    {
        if (Step != null && displaced.TryGetValue(Step, out int n))
        {
            displaced[Step] = n + 1;
            if (w.Pushes == 1)
                onePush[Step]++;
            if (w.Pushes >= 1 && w.Pushes <= LocomotionInput.StanceMaxPushes && w.Exhausted == 0)
                closed[Step]++;
        }
        Judge(
            "I6",
            w.Pushes <= 2,
            F($"{at}: {w.Pushes} pushes"),
            "2 (one closes)",
            fails,
            notes,
            w
        );
    }

    /// <summary>I7 over the pushes inside <paramref name="w"/>: each walk's first push (<see cref="StanceSampler.Push.Index"/>
    /// 1) is a step (<see cref="SelfTestChecks.Steps"/>). A real step brings the body under the head, so a walk's short
    /// follow-up push (the <c>HoldBand</c> closure, from a debt inside Start) stays, not judged; its least lift is a note
    /// (a user decision).</summary>
    internal static void I7(string at, StanceWindow w, List<string> fails, List<string> notes)
    {
        int n = StanceSampler.Pushes.Count - w.PushIndex0;
        if (n <= 0)
        {
            notes.Add($"I7 {at}: no push to judge");
            return;
        }
        float travel = float.PositiveInfinity;
        float lift = float.PositiveInfinity;
        float gait = float.PositiveInfinity;
        bool steps = true;
        bool phase = false;
        float followLift = float.PositiveInfinity;
        int followUps = 0;
        bool first = false;
        for (int i = w.PushIndex0; i < StanceSampler.Pushes.Count; i++)
        {
            var p = StanceSampler.Pushes[i];
            if (p.Index == 1)
            {
                first = true;
                travel = Mathf.Min(travel, p.Travel);
                lift = Mathf.Min(lift, p.Lift);
                gait = Mathf.Min(gait, p.Gait.magnitude);
                bool ahead = Ahead(p);
                phase |= SelfTestChecks.PhaseDecidesLift(p.Travel, ahead);
                steps &= SelfTestChecks.Steps(p.Travel, p.Lift, p.Gait.magnitude, ahead);
            }
            else
            {
                if (p.Index > 1)
                    followUps++;
                followLift = Mathf.Min(followLift, p.Lift);
            }
        }
        string follow = float.IsPositiveInfinity(followLift)
            ? ""
            : F($", follow-up lift {followLift:0.000} m (note)");
        Judge(
            "I7",
            steps,
            first
                ? F(
                    $"{at}: {n} pushes ({followUps} follow-ups), least first-push travel {travel:0.000} m, least first-push foot lift {lift:0.000} m{(phase ? " (a short step back or aside: its phase decides)" : "")}, least step clip {gait:0.00}{follow}"
                )
                : F(
                    $"{at}: {n} pushes ({followUps} follow-ups), no first push in the window, travel and lift not judged{follow}"
                ),
            F(
                $"{SelfTestChecks.StepTravel:0.00} m, step clip {SelfTestChecks.StepGait:0.00}, a step forward or of {SelfTestChecks.LongStep:0.0} m lifts {SelfTestChecks.StepLift:0.00} m"
            ),
            fails,
            notes,
            w
        );
    }

    /// <summary>I7 over a step's short pushes back and to the side from <paramref name="from"/> on
    /// (<see cref="SelfTestChecks.PhaseDecidesLift"/>): one of them can meet the game's step cycle where no foot rises,
    /// not all, so the highest must show the legs walking.</summary>
    internal static void I7Short(int from, List<string> fails, List<string> notes)
    {
        int n = 0;
        float lift = 0f;
        for (int i = from; i < StanceSampler.Pushes.Count; i++)
        {
            var p = StanceSampler.Pushes[i];
            if (p.Index != 1 || !SelfTestChecks.PhaseDecidesLift(p.Travel, Ahead(p)))
                continue;
            n++;
            lift = Mathf.Max(lift, p.Lift);
        }
        // One or two steps can both meet the cycle there: no verdict on them.
        if (n < 3)
            notes.Add($"I7 short steps: {n} back or aside, too few to judge their lift");
        else
            Judge(
                "I7",
                lift >= SelfTestChecks.StepLift,
                F($"{n} short steps back and aside: the highest foot lift {lift:0.000} m"),
                F($"{SelfTestChecks.StepLift:0.00} m"),
                fails,
                notes
            );
    }

    /// <summary>The push stepped forward, by the input its step clip played.</summary>
    static bool Ahead(StanceSampler.Push p) => p.Gait.y > 0f && p.Gait.y >= Mathf.Abs(p.Gait.x);

    /// <summary>I20 over the pushes inside <paramref name="w"/> (#50). Consistency, per push: a push that slid sent no
    /// move bit in the character sync, a stepped one sent some. Intent, on the window's first push when it opens a walk
    /// and <paramref name="slide"/> is given: it stepped from past its bound, or slid from at least <c>HoldBand</c>
    /// inside it; a start debt nearer the bound than that is a note, not a verdict.</summary>
    internal static void I20(
        string at,
        StanceWindow w,
        bool? slide,
        List<string> fails,
        List<string> notes
    )
    {
        int n = StanceSampler.Pushes.Count - w.PushIndex0;
        if (n <= 0)
        {
            notes.Add($"I20 {at}: no push to judge");
            return;
        }
        if (StanceSampler.NoSyncerFrames > 0)
            notes.Add(
                F(
                    $"I20 {at}: {StanceSampler.NoSyncerFrames} push frames this step had no local syncer"
                )
            );
        float band = LocomotionInput.StanceWalkForTrace.HoldBand;
        for (int i = w.PushIndex0; i < StanceSampler.Pushes.Count; i++)
        {
            var p = StanceSampler.Pushes[i];
            string push = F(
                $"{at} push {i - w.PushIndex0 + 1} (index {p.Index}, from {p.From:0.000} m, bound {p.Bound:0.000} m)"
            );
            if (p.Frames == 0)
                notes.Add($"I20 {push}: no sync read, not judged");
            else
                Judge(
                    "I20",
                    p.Slid ? p.Sent == 0 : p.Sent > 0,
                    F(
                        $"{push}: {(p.Slid ? "slid" : "stepped")}, {p.Sent} of {p.Frames} push frames sent a move bit"
                    ),
                    p.Slid ? "0 frames sent (slid)" : "at least 1 frame sent (stepped)",
                    fails,
                    notes,
                    w
                );
            if (slide == null || i != w.PushIndex0 || p.Index != 1)
                continue;
            bool judged = slide.Value ? p.From <= p.Bound - band : p.From > p.Bound;
            string intent = slide.Value ? "slide" : "step";
            if (!judged)
                notes.Add(
                    slide.Value
                        ? F(
                            $"I20 {push}: intent {intent} not judged, the start debt is within {band:0.00} m of the bound"
                        )
                        : $"I20 {push}: intent {intent} not judged, the start debt is not past the bound"
                );
            else
                Judge(
                    "I20",
                    p.Slid == slide.Value,
                    $"{push}: {(p.Slid ? "slid" : "stepped")}, intent {intent}",
                    slide.Value ? "slid" : "stepped",
                    fails,
                    notes,
                    w
                );
        }
    }

    /// <summary>I16 over <paramref name="w"/>: the debt moved at most <paramref name="most"/> (0.02 m through a scripted
    /// glance, 0.06 m through a -60 pitch).</summary>
    internal static void I16(
        string at,
        StanceWindow w,
        float most,
        List<string> fails,
        List<string> notes
    ) =>
        Judge(
            "I16",
            w.DebtMost <= most,
            F($"{at}: debt moved {w.DebtMost:0.000} m"),
            F($"{most:0.000} m"),
            fails,
            notes,
            w
        );

    /// <summary>I17 over <paramref name="w"/>: on frames where the turn machinery acts
    /// (<see cref="StanceWindow.DebtJumpTurn"/>), the debt jumped at most <see cref="I17TurnJump"/> beyond the head's own room motion.
    /// I17's subject is the pivot's continuity through every snap and smooth turn; a jump on a frame with no
    /// turn is own creep (OwnMotion, design.md avatar.local) and only a note (a user decision).</summary>
    internal static void I17(string at, StanceWindow w, List<string> fails, List<string> notes)
    {
        if (w.DebtJumpOther > I17TurnJump)
            notes.Add(
                F(
                    $"I17 {at}: debt moved {w.DebtJumpOther:0.000} m in a frame with no turn (own creep)"
                )
            );
        Judge(
            "I17",
            w.DebtJumpTurn <= I17TurnJump,
            F(
                $"{at}: debt jumped {w.DebtJumpTurn:0.000} m in a turning frame, {w.DebtJumpOther:0.000} m in one with no turn"
            ),
            F($"{I17TurnJump:0.000} m"),
            fails,
            notes,
            w
        );
    }

    /// <summary>A "no step warning tick" clause over <paramref name="w"/> (I19's, or the part's inside one), with what
    /// the walk read at the first and last tick (<see cref="StanceWindow.TickNote"/>): a tick while the head still
    /// moves reads differently from one after a settle that left debt (vr.301's 0.6 m step, 5 ticks).</summary>
    internal static void NoTick(
        string at,
        StanceWindow w,
        List<string> fails,
        List<string> notes
    ) =>
        Judge(
            "I19",
            w.Ticks == 0,
            F(
                $"{at}: {w.Ticks} ticks, peak {w.TickPeak:0.00}, held debt {w.DebtPeak:0.000} m{(w.Ticks > 0 ? "; " + w.TickNote : "")}"
            ),
            "0 ticks",
            fails,
            notes,
            w
        );

    /// <summary>I19 over a hold that sits in the warning's stretch on purpose (<paramref name="w"/>): ticks only on the
    /// off hand, at most the ramp's 0.22 felt.</summary>
    internal static void OffHandTicks(
        string at,
        StanceWindow w,
        List<string> fails,
        List<string> notes
    ) =>
        Judge(
            "I19",
            // The vocabulary's step-warning ramp tops out at 0.22 felt; the margin is float rounding.
            w.DominantTicks == 0
                && w.TickPeak <= 0.221f,
            F(
                $"{at}: {w.OffTicks} off-hand ticks, {w.DominantTicks} dominant, peak {w.TickPeak:0.00}, held debt {w.DebtPeak:0.000} m"
            ),
            "0 dominant, peak 0.22",
            fails,
            notes,
            w
        );

    /// <summary>I12: the ground straight below the view (the step's own ray) at least 0.05 m ahead of the toes (the
    /// foot bones plus 0.1 m), and the feet at most 0.5 m behind that point.</summary>
    internal static void I12(Character c, string at, List<string> fails, List<string> notes)
    {
        var rig = VRRig.Instance;
        var parts = c != null && c.refs.ragdoll != null ? c.refs.ragdoll.partDict : null;
        if (
            rig == null
            || rig.Head == null
            || parts == null
            || !parts.TryGetValue(BodypartType.Foot_L, out var l)
            || !parts.TryGetValue(BodypartType.Foot_R, out var r)
            || l == null
            || r == null
        )
        {
            notes.Add($"I12 {at}: no view or feet");
            return;
        }
        var view = rig.Head.position;
        var look = rig.Head.forward;
        look.y = 0f;
        if (look.sqrMagnitude < 1e-4f)
        {
            look = rig.Head.up;
            look.y = 0f;
        }
        look.Normalize();
        float below = Vector3.Dot(view, look);
        float toes =
            Mathf.Max(
                Vector3.Dot(l.transform.position, look),
                Vector3.Dot(r.transform.position, look)
            ) + 0.1f;
        float feet = Vector3.Dot(RigDriver.FeetMid(c), look);
        float ahead = below - toes;
        float behind = below - feet;
        bool ground = !float.IsNaN(SelfTestRunner.GroundY(view));
        Judge(
            "I12",
            ground && ahead >= 0.05f && behind <= 0.5f,
            F(
                $"{at}: the ground below the view {ahead:0.000} m ahead of the toes, the feet {behind:0.000} m behind it{(ground ? "" : ", no ground under the view")}"
            ),
            "0.05 m ahead, 0.5 m behind",
            fails,
            notes
        );
    }

    static float Level(Vector3 v) => new Vector2(v.x, v.z).magnitude;

    static string F(FormattableString s) => FormattableString.Invariant(s);
}
