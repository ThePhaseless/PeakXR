using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Locomotion;
using PeakXR.Rig;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.45-lean</c>, <c>vr.45b-head-turn</c> and <c>vr.273-look-down-step-back</c>, and the waits every stance
/// step shares. The scripts follow the stance rows in docs/testing.md; every clause reports under its key through
/// <see cref="StanceJudges"/>, and the whole-step judges (I1, I2, I4, <c>I1-height</c>, I19) run when the step ends.
/// The limits come from what a player or a peer sees (docs/design.md, Stance rules), never from a product band.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The view's level travel the zero-force wind pass may show (vr.305, m): PEAK 3.0's idle sway bobbed the
    /// view 0.030-0.038 m (vr43), which a still player sees.</summary>
    const float MaxLeanDrift = 0.03f;

    /// <summary>A 0.25 m lean's floors at 1 s into its hold (<c>vr.45-bend</c>): the target bend in degrees and the
    /// ragdoll's shoulders along the lean (m). vr30-vr43 read 14-18 degrees and 0.033-0.096 m.</summary>
    const float MinLeanBend = 5f;

    const float MinLeanShoulders = 0.02f;

    /// <summary>Hip to eyes (m, tracking space): the length a lean bends about, which sets the head's own drop.</summary>
    const float LeanLength = 0.8f;

    /// <summary>How far the eyes drop leaning <paramref name="d"/> metres level: the bend's own drop.</summary>
    static float LeanDrop(float d) => LeanLength - Mathf.Sqrt(LeanLength * LeanLength - d * d);

    /// <summary>How far the drawn eyes' level travel against the mass centre may land from the want, either way
    /// (<c>vr.45-reach</c>, m): a margin over the ragdoll's settle at 1 s, under the shortfalls before #293's fix
    /// (inside band about 0.033, forward 0.083).</summary>
    const float LeanReachMost = 0.025f;

    /// <summary><see cref="LeanReachMost"/> for a side lean (m). The ragdoll lands the eyes 0.009-0.028 m short of the
    /// solved bend there, the same from 24 to 68 fps (94 leans, median 0.022), where a forward lean lands within
    /// 0.020 m and a back lean within 0.017 m (over 40 leans each, #356).</summary>
    const float SideReachMost = 0.035f;

    /// <summary>The most of a forward lean's gap at its 40 degree limit that counts as the limit's (m): launches at world
    /// scale 0.97 read 0.007-0.014 (#356), and a want that grew past what that explains must still fail.</summary>
    const float ForwardGapMost = 0.02f;

    /// <summary>The drawn eyes along <paramref name="worldDir"/> against the mass centre, the anchor
    /// <see cref="RigDriver.LeanOffset"/> is measured from while the root latch is on it (a standing lean's is), so
    /// body creep between a lean's start and its judgement cancels. NaN without eye renderers.</summary>
    static float EyesAlong(Character c, Vector3 worldDir) =>
        RigDriver.TryEyeRenderers(c, out var e)
            ? Vector3.Dot(e - RigDriver.ViewRoot(c), worldDir)
            : float.NaN;

    /// <summary>
    /// <c>vr.45-reach</c> (#293): the drawn eyes travelled the lean's want along <paramref name="worldDir"/> since
    /// the start, at most <paramref name="most"/> short and <see cref="LeanReachMost"/> past it. What a bend limit kept
    /// the solve from reaching (<see cref="AvatarPoseDriver.LeanAimGap"/>) is the stance step's to close on a side or
    /// back lean (<paramref name="limited"/>; #293, decision 2) and is not counted as short; a forward lean lands on the
    /// head (decision 1) as far as its own 40 degree limit lets it, and only at that limit does the gap count. At world
    /// scale 0.97 the 0.25 m lean wants 0.259-0.264 m, by how much of the hands' reach the view leaves out that launch
    /// (2-10 mm), and 40 degrees reach 0.252 m; the ragdoll then lands 0.012-0.016 m short of the solve, as it does at
    /// 1.10 with no limit met (#356). The start must bend nothing (its want inside the band), else it is a note.
    /// </summary>
    static void JudgeReach(
        Character c,
        AvatarPoseDriver driver,
        string at,
        Vector3 worldDir,
        float eyesStart,
        float wantStart,
        float most,
        bool limited,
        List<string> fails,
        List<string> notes
    )
    {
        float eyesNow = EyesAlong(c, worldDir);
        if (float.IsNaN(eyesStart) || float.IsNaN(eyesNow))
        {
            fails.Add($"vr.45-reach {at}: no eye renderers to read");
            return;
        }
        if (Mathf.Abs(wantStart) > BodyLean.WantDeadband)
        {
            notes.Add(
                F($"vr.45-reach {at}: the start want {wantStart:0.000} m was bent, not judged")
            );
            return;
        }
        // LeanOffset is level world already: no Flat, which normalises.
        float want = Vector3.Dot(RigDriver.LeanOffset, worldDir);
        float landed = eyesNow - eyesStart;
        float shortBy = want - landed;
        bool atLimit = limited || driver.LeanDegrees > BodyLean.MaxForwardDeg - 0.5f;
        float gap = limited ? driver.LeanAimGap : Mathf.Min(driver.LeanAimGap, ForwardGapMost);
        bool ok = SelfTestChecks.LeanLands(want, landed, atLimit ? gap : 0f, most, LeanReachMost);
        string value = F(
            $"{at}: want {want:0.000} (start {wantStart:0.000}), landed {landed:0.000}, {(shortBy >= 0f ? "short" : "past")} {Mathf.Abs(shortBy):0.000} m, bend {driver.LeanDegrees:0.0} deg, aim gap {driver.LeanAimGap:0.000}, eye-shift {Vector3.Dot(driver.EyeLeanShift, worldDir):0.000}, leg-shift {Vector3.Dot(driver.LegShiftNow, worldDir):0.000}"
        );
        StanceJudges.Judge(
            "vr.45-reach",
            ok,
            value,
            F(
                $"{most:0.000} m short{(atLimit ? " past the aim gap" : "")}, {LeanReachMost:0.000} m over"
            ),
            fails,
            notes
        );
    }

    Vector3 leanOffset;
    Vector3 leanHome;
    Quaternion leanLevel;
    Vector3 leanForward;
    Vector3 leanRight;

    /// <summary>The largest target bend (<see cref="AvatarPoseDriver.LeanDegrees"/>) since it was last zeroed.</summary>
    float leanBend;

    IEnumerator LeanStep()
    {
        // The far lean passes the walk's at-once distance, which is the default limit (0.35 m).
        var limit = LocomotionConfig.LeanRadiusSetting;
        float saved = limit?.Value ?? 0f;
        if (limit != null)
            limit.Value = (float)limit.DefaultValue;
        try
        {
            yield return LeanSteps();
        }
        finally
        {
            if (limit != null)
                limit.Value = saved;
        }
    }

    /// <summary>
    /// <c>vr.45-lean</c>: a lean forward to about 0.08 m of debt (<see cref="HeadForDebt"/>) held 6 s
    /// inside the band (<c>vr.45-inside-band</c>: target bend at least 3 degrees, no push, mass centre within 0.02 m,
    /// no step warning tick, I3, <c>vr.45-reach</c>); leans of 0.25 m forward, right, back and left with the head
    /// lowered by the bend's own drop, judged at 1 s into each hold (<c>vr.45-bend</c>, <c>vr.45-hold-still</c>,
    /// <c>vr.45-reach</c>, I19's off-hand ticking) and held 2.5 s (I6, I7, the warning silent within 0.05 s of the
    /// push, then I3 at rest); a fast lean to 0.3 m of debt in 0.25 s and back (<c>vr.45-fast-lean</c>); a far 0.5 m lean whose
    /// push starts as the debt passes the at-once distance (<c>vr.45-far-lean</c>, I6, I7). Checkpoints C1-C4; C2 and
    /// C4 come from unjudged repeats at the end. The hands reach 0.45 m ahead and 0.3 m under the head.
    /// </summary>
    IEnumerator LeanSteps()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var driver = c != null ? AvatarPoseDriver.Of(c) : null;
        if (driver == null || rig == null || c.refs.hip == null)
        {
            Fail("no pose driver, rig or hip");
            yield break;
        }
        yield return WaitFor(() => driver.ArmWeight >= 1f, ArmTrackedWait);
        // Run 24 leaned into the crashed plane's seats: face open ground first, or say what is in the way.
        if (!ClearHeading(c, rig, out float turn, out string obstacle))
        {
            Fail("no clear 1.3 m to lean into in any heading: " + obstacle);
            yield break;
        }
        rig.RotateYaw(turn);
        yield return Wait(0.8f);
        // A recenter (under its fade) starts the view on the eyes, so the scripted hands sit on the shoulders.
        yield return RecenterHead(rig);
        RigDriver.TraceLeanUntil = Time.unscaledTime + 180f;
        leanHome = CaseHome(rig);
        HeadFrame(out _, out leanForward, out leanRight);
        leanLevel = Quaternion.LookRotation(leanForward);
        leanOffset = Vector3.zero;
        bodyRestore = ReleaseHead;
        LeanHead();
        leanContacts.Clear();
        yield return Wait(1f);
        yield return StanceJudges.Baseline();
        var fails = new List<string>();
        var notes = new List<string>();
        yield return Witness("C1-standing");

        // Inside the band: nothing may follow a lean held 6 s at 0.08 m of debt, under the step warning's stretch.
        StanceJudges.Part = "vr.45-inside-band";
        var inside = StanceSampler.Open();
        leanBend = 0f;
        var insideDir = Flat(rig.Origin.TransformDirection(leanForward));
        float insideStart = EyesAlong(c, insideDir);
        float insideWant = Vector3.Dot(RigDriver.LeanOffset, insideDir);
        yield return Track(c, Lean(leanForward, HeadForDebt(0.08f)), 0.6f, 6f);
        // Judged under the asserting vr.45-inside-band Part on purpose: one more of that step's clauses, as I3 is.
        JudgeReach(
            c,
            driver,
            "inside-band lean",
            insideDir,
            insideStart,
            insideWant,
            LeanReachMost,
            false,
            fails,
            notes
        );
        StanceSampler.Close(inside);
        string part = StanceJudges.Part;
        StanceJudges.Judge(
            part,
            leanBend >= 3f,
            F($"target bend {leanBend:0.0} deg"),
            "3 deg",
            fails,
            notes,
            inside
        );
        StanceJudges.NoPush(part, "inside-band lean", inside, fails, notes);
        StanceJudges.Judge(
            part,
            inside.RootMost <= 0.02f,
            F($"mass centre {inside.RootMost:0.000} m"),
            "0.02 m",
            fails,
            notes,
            inside
        );
        StanceJudges.NoTick("inside-band lean", inside, fails, notes);
        StanceJudges.I3(c, "inside-band lean", false, fails, notes);
        yield return Track(c, Vector3.zero, 0.6f, 0.5f);
        StanceJudges.Part = null;
        yield return StanceSettle();

        int leans = StanceSampler.Pushes.Count;
        foreach (
            var (name, dir, reach) in new[]
            {
                ("forward", leanForward, LeanReachMost),
                ("right", leanRight, SideReachMost),
                ("back", -leanForward, LeanReachMost),
                ("left", -leanRight, SideReachMost),
            }
        )
            yield return HeldLean(c, rig, name, dir, reach, fails, notes);
        StanceJudges.I7Short(leans, fails, notes);

        // A fast lean and back: nothing to step under. 0.3 m of debt, not of head: the last walk rests up to 0.05 m short,
        // and on top of that 0.3 m of head passed the 0.35 m the walk steps under at once (#356: 2 of 53 launches).
        float owed = Vector3.Dot(
            rig.Origin.InverseTransformVector(RigDriver.StanceDebt),
            leanForward
        );
        var fast = StanceSampler.Open();
        yield return Track(c, Lean(leanForward, 0.3f - owed), 0.25f, 0f);
        yield return Track(c, Vector3.zero, 0.25f, 1f);
        StanceSampler.Close(fast);
        StanceJudges.NoPush("vr.45-fast-lean", "fast lean", fast, fails, notes);

        // Past the at-once distance: the walk pushes as the debt passes it.
        float atOnce = LocomotionConfig.LeanRadius * rig.Scale;
        var far = StanceSampler.Open(debtOver: atOnce);
        yield return Track(c, Lean(leanForward, 0.5f), 0.6f, 2.5f);
        yield return WaitFor(() => StanceQuiet, StanceWaitMax);
        StanceSampler.Close(far);
        float late = far.FirstPushAt - far.DebtOverAt;
        StanceJudges.Judge(
            "vr.45-far-lean",
            late <= 0.1f,
            F($"push {late:0.00} s after the debt passed {atOnce:0.00} m"),
            "0.1 s",
            fails,
            notes,
            far
        );
        StanceJudges.I6("far lean", far, fails, notes);
        StanceJudges.I7("far lean", far, fails, notes);
        // About 0.6 x scale of debt against a bound of at most 0.35 x scale: a step for peers.
        StanceJudges.I20("far lean", far, false, fails, notes);
        yield return Track(c, Vector3.zero, 0.6f, 0f);
        yield return StanceSettle();
        if (stanceTimedOut)
            fails.Add("standing up after the far lean: the walk was still running");

        // Unjudged repeats for the pictures: 0.8 s into a forward and a right lean.
        yield return Track(c, Lean(leanForward, 0.25f), 0.6f, 0.8f);
        yield return Witness("C2-lean-forward");
        yield return ShotAt("C2-hands", HandsMid());
        yield return Track(c, Vector3.zero, 0.6f, 0f);
        yield return StanceSettle();
        yield return Track(c, Lean(leanRight, 0.25f), 0.6f, 0.8f);
        yield return Witness("C4-lean-right");
        yield return Track(c, Vector3.zero, 0.6f, 0f);
        yield return StanceSettle();
        // The unjudged lean right re-armed a rested-short leftover and the head's return left 0.102 m in
        // the stretch, so the warning was still on at vr.45b's start. The walk
        // now rests again there; the recentre still hands vr.45b a body under the head (the user's choice).
        yield return RecenterHead(rig);

        RigDriver.TraceLeanUntil = 0f;
        if (leanContacts.Count > 0)
            notes.Add("body touched " + string.Join(", ", leanContacts));
        ReleaseHead();
        Conclude(fails, notes);
    }

    /// <summary>A lean <paramref name="d"/> metres along <paramref name="dir"/>, the head lowered by the bend's drop.</summary>
    static Vector3 Lean(Vector3 dir, float d) => dir * d + Vector3.down * LeanDrop(d);

    /// <summary>One of vr.45's 0.25 m leans: judged at 1 s into its hold, held 2.5 s, its walk, I3 at rest, back.
    /// <paramref name="reach"/> is its direction's <c>vr.45-reach</c> limit (m).</summary>
    IEnumerator HeldLean(
        Character c,
        VRRig rig,
        string name,
        Vector3 dir,
        float reach,
        List<string> fails,
        List<string> notes
    )
    {
        string at = "lean " + name;
        var lean = StanceSampler.Open();
        var standShoulders = Shoulders(c);
        var worldDir = Flat(rig.Origin.TransformDirection(dir));
        var to = Lean(dir, 0.25f);
        leanBend = 0f;
        float eyesStart = EyesAlong(c, worldDir);
        float wantStart = Vector3.Dot(RigDriver.LeanOffset, worldDir);
        yield return Track(c, to, 0.6f, 0f);
        var hold = StanceSampler.Open();
        yield return Track(c, to, 0f, 1f);
        StanceSampler.Close(hold);
        float shoulders = Vector3.Dot(Shoulders(c) - standShoulders, worldDir);
        StanceJudges.Judge(
            "vr.45-bend",
            shoulders >= MinLeanShoulders && leanBend >= MinLeanBend,
            F($"{at} at 1 s: shoulders {shoulders:0.000} m along, target bend {leanBend:0.0} deg"),
            F($"{MinLeanShoulders:0.00} m, {MinLeanBend:0} deg"),
            fails,
            notes,
            hold
        );
        StanceJudges.Judge(
            "vr.45-hold-still",
            hold.Pushes == 0 && hold.RootMost <= 0.03f,
            F($"{at} at 1 s: {hold.Pushes} pushes, mass centre {hold.RootMost:0.000} m"),
            "0 pushes, 0.03 m",
            fails,
            notes,
            hold
        );
        JudgeReach(
            c,
            AvatarPoseDriver.Of(c),
            at + " at 1 s",
            worldDir,
            eyesStart,
            wantStart,
            reach,
            name != "forward",
            fails,
            notes
        );
        StanceJudges.Judge(
            "I19",
            hold.OffTicks > 0 && hold.DominantTicks == 0,
            F(
                $"{at} at 1 s: {hold.OffTicks} off-hand ticks, {hold.DominantTicks} on the dominant hand"
            ),
            "ticking, off hand only",
            fails,
            notes,
            hold
        );
        yield return Track(c, to, 0f, 1.5f);
        yield return WaitFor(() => StanceQuiet, StanceWaitMax);
        StanceSampler.Close(lean);
        StanceJudges.I6(at, lean, fails, notes);
        StanceJudges.I7(at, lean, fails, notes);
        // A 0.25 m lean sits within HoldBand of the bound at scale 1: consistency only, the From and Bound noted.
        StanceJudges.I20(at, lean, null, fails, notes);
        if (float.IsNaN(lean.FirstPushAt))
            notes.Add($"I19 {at}: no push, the silence after it not judged");
        else
        {
            float after = lean.LastTickAt - lean.FirstPushAt;
            StanceJudges.Judge(
                "I19",
                float.IsNaN(after) || after <= 0.05f,
                float.IsNaN(after)
                    ? $"{at}: no tick"
                    : F($"{at}: last tick {after:0.00} s after the push"),
                "0.05 s",
                fails,
                notes,
                lean
            );
        }
        yield return StanceRest(7f);
        StanceJudges.I3(c, at, lean.Pushes > 0 && LocomotionInput.StanceClosed, fails, notes);
        if (name == "forward")
        {
            yield return Witness("C3-after-step");
            yield return LookDownShot("C3-look-down");
        }
        yield return Track(c, Vector3.zero, 0.6f, 0f);
        yield return StanceSettle();
        if (stanceTimedOut)
            fails.Add($"{at}, back: the walk was still running");
    }

    /// <summary>The scripted head at the lean's offset, the hands 0.45 m ahead of and 0.3 m under it.</summary>
    void LeanHead()
    {
        var head = leanHome + leanOffset;
        ScriptHead(head, leanLevel);
        var reach = Vector3.down * 0.3f + leanForward * 0.45f;
        SetHand(true, head - leanRight * 0.2f + reach);
        SetHand(false, head + leanRight * 0.2f + reach);
    }

    /// <summary>Eases the scripted lean to <paramref name="to"/> over <paramref name="seconds"/> and holds it for
    /// <paramref name="hold"/> seconds, noting the peak target bend and what the body touches.</summary>
    IEnumerator Track(Character c, Vector3 to, float seconds, float hold)
    {
        var from = leanOffset;
        var driver = AvatarPoseDriver.Of(c);
        float start = Now;
        while (Now - start < seconds + hold)
        {
            float t = seconds > 0f ? Mathf.Clamp01((Now - start) / seconds) : 1f;
            leanOffset = Vector3.Lerp(from, to, Mathf.SmoothStep(0f, 1f, t));
            LeanHead();
            yield return null;
            if (driver != null)
                leanBend = Mathf.Max(leanBend, driver.LeanDegrees);
            NoteContacts(c.Center);
            NoteContacts(c.Head);
        }
        leanOffset = to;
        LeanHead();
    }

    readonly HashSet<string> leanContacts = new(StringComparer.Ordinal);
    readonly Collider[] contactBuffer = new Collider[8];

    /// <summary>World geometry within 0.3 m of the torso or head: something the lean pushes against moves the
    /// slippery body (and the view riding it) and stops the shoulders.</summary>
    void NoteContacts(Vector3 at)
    {
        int n = Physics.OverlapSphereNonAlloc(
            at,
            0.3f,
            contactBuffer,
            HelperFunctions.AllPhysicalExceptCharacter,
            QueryTriggerInteraction.Ignore
        );
        for (int i = 0; i < n; i++)
            leanContacts.Add(contactBuffer[i].name);
    }

    static Vector3 Shoulders(Character c)
    {
        var parts = c.refs.ragdoll.partDict;
        return
            parts.TryGetValue(BodypartType.Arm_L, out var l)
            && parts.TryGetValue(BodypartType.Arm_R, out var r)
            ? (l.Rig.position + r.Rig.position) * 0.5f
            : c.Center;
    }

    /// <summary>The shoulders' middle (the physical upper arms) beside the view, along the chest's right (m): what a
    /// look down shows off centre. NaN without both arms.</summary>
    static float ShouldersBeside(Character c, VRRig rig)
    {
        var parts = c.refs.ragdoll.partDict;
        if (
            !parts.TryGetValue(BodypartType.Arm_L, out var armL)
            || !parts.TryGetValue(BodypartType.Arm_R, out var armR)
        )
            return float.NaN;
        var chestRight = Quaternion.Euler(0f, RigDriver.BodyHeading(c, 0f), 0f) * Vector3.right;
        return Vector3.Dot(
            (armL.Rig.position + armR.Rig.position) * 0.5f - rig.Head.position,
            chestRight
        );
    }

    /// <summary>
    /// <c>vr.45b-head-turn</c>: the scripted head and hands turn on the neck in the room (no snap turn) by 24 each way, 90
    /// and 180 degrees and by 70 at 20 deg/s, each held 4 s and back, then held until the body rests (I4). Each turn:
    /// I5 through it, I16's glance clause, I17 and the hip's drag off the mass centre (<c>vr.45b-arm-drag</c>, #183,
    /// <see cref="SelfTestChecks.ArmDragMost"/>) through the turn; at the hold's end the chest within 6 degrees of the head and the hips within
    /// <c>BodyTurn.TwistLimit</c> + 1 of the chest (<c>vr.45b-facing</c>: the hands' axis brings the chest round, the
    /// hips step once it is twisted past the limit), and I3 there. The 24 (a degree under the limit) is a twist the hips stand under: they stay
    /// within 1 degree with no lower-body turn and each foot within 0.02 m level through its outward leg and hold
    /// (<c>vr.45b-feet-twist</c>). The facing and feet values print the steps a hand sat in a body slot and the chest
    /// froze. No step warning tick (the whole-step I19). The scripted hands' offsets from the neck are logged at the
    /// start. C5-C7 come from unjudged repeats at the end.
    /// </summary>
    IEnumerator HeadTurnStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var driver = c != null ? AvatarPoseDriver.Of(c) : null;
        if (driver == null || rig == null)
        {
            Fail("no pose driver or rig");
            yield break;
        }
        yield return WaitFor(() => driver.ArmWeight >= 1f, ArmTrackedWait);
        // The turned body steps round its head: room for it first.
        if (!ClearHeading(c, rig, out float turn, out string obstacle))
        {
            Fail("no clear 1.3 m to turn in in any heading: " + obstacle);
            yield break;
        }
        rig.RotateYaw(turn);
        yield return Wait(0.8f);
        // The settle untwists only past 3 deg (Untwist), and the 24 deg turn has 1 deg under the twist limit: the
        // 2.3-2.6 deg vr.501 left stepped the hips 1.3-1.6 deg in every ordered run. As vr.45c, a short stick push
        // is not standing, so both headings catch up to the look.
        if (Mathf.Abs(AvatarPatches.BodyFacing.Twist) > TorsoStartTwist)
        {
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] vr.45b: twist {AvatarPatches.BodyFacing.Twist:0.0} deg at the start, a stick push clears it"
                )
            );
            LocomotionInput.TestPush(new Vector2(0f, 0.3f), 0.15f);
            yield return Wait(1f);
        }
        yield return RecenterHead(rig);

        var home = CaseHome(rig);
        var level = Quaternion.LookRotation(Flat(VRInput.HeadRotation * Vector3.forward));
        var torso = new TorsoWatch(c);
        bodyRestore = () =>
        {
            ReleaseHead();
            torso.On = false;
        };
        ScriptHead(home, level);
        var hands = HandsNow();
        yield return StanceJudges.Baseline();
        Plugin.Log.LogInfo("[selftest] vr.45b " + TorsoHandsLine());
        StartCoroutine(WatchTorso(torso));
        var fails = new List<string>();
        var notes = new List<string>();
        float shouldersRest = ShouldersBeside(c, rig);
        float shouldersRight = float.NaN;
        // The first turn stops a degree under the twist limit: the chest alone, the feet in place.
        float under = BodyTurn.TwistLimit - 1f;
        // Both ways: the twist's lean mirrors, and a one-sided fault would hide behind a right-only run.
        foreach (
            var (to, rate) in new[] { (under, 0f), (-under, 0f), (90f, 0f), (180f, 0f), (70f, 20f) }
        )
        {
            bool feet = Mathf.Abs(to) == under && rate == 0f;
            int lower0 = AvatarPatches.Pivot.LowerTurns;
            torso.Begin();
            string at = rate > 0f ? F($"turn {to:0} at {rate:0} deg/s") : F($"turn {to:0}");
            var whole = StanceSampler.Open();
            var motion = StanceSampler.Open();
            // A run jumped on the 180's outward leg: trace both legs every step, 2.5 s for the 0.6 s turn and
            // the body heading's 1.5 s catch-up.
            bool traceLegs = to == 180f && rate == 0f;
            if (traceLegs)
                RigDriver.TraceEveryStepUntil = Time.unscaledTime + 2.5f;
            yield return TurnHead(home, level, hands, 0f, to, rate);
            StanceSampler.Close(motion);
            // The scripted head turns about EyeOnNeck (0.08 m back); the product's neck sits HeadNeck.Offset back (Avatar.NeckBack, 0.09 m by default).
            // A turn of `to` swings the product's neck 2·|Δback|·sin(to/2) for real (0.020 m at 180; r7b read 0.023 m), which the debt rightly sees, on top of I16's 0.02 m.
            var neck = HeadNeck.Offset;
            float neckGap =
                Mathf.Abs(
                    new Vector2(EyeOnNeck.x, EyeOnNeck.z).magnitude
                        - new Vector2(neck.X, neck.Z).magnitude
                ) * rig.Scale;
            StanceJudges.I16(
                at,
                motion,
                0.02f + 2f * neckGap * Mathf.Abs(Mathf.Sin(to * 0.5f * Mathf.Deg2Rad)),
                fails,
                notes
            );
            yield return Wait(4f);
            float facing = Mathf.Abs(
                Mathf.DeltaAngle(RigDriver.BodyHeading(c, 0f), RigDriver.LookHeading(c, 0f))
            );
            float twist = Mathf.Abs(AvatarPatches.BodyFacing.Twist);
            StanceJudges.Judge(
                "vr.45b-facing",
                facing <= 6f && twist <= BodyTurn.TwistLimit + 1f,
                F(
                    $"{at}: the chest faces {facing:0.0} deg off the head and {twist:0.0} deg off the hips after the hold; through the turn and hold {torso.Slots()}"
                ),
                F($"6 deg, {BodyTurn.TwistLimit + 1f:0} deg"),
                fails,
                notes
            );
            if (feet)
            {
                int lower = AvatarPatches.Pivot.LowerTurns - lower0;
                StanceJudges.Judge(
                    "vr.45b-feet-twist",
                    torso.HMost <= 1f && lower == 0 && torso.FeetMost <= 0.02f,
                    F(
                        $"{at}: the hips moved {torso.HMost:0.00} deg with {lower} lower-body turns through the turn and its hold, each foot at most {torso.FeetMost:0.000} m ({torso.Feet()}), the chest {torso.TMost:0.0} deg, twist {AvatarPatches.BodyFacing.Twist:0.0} deg; {torso.Slots()}"
                    ),
                    "1 deg, 0 lower-body turns, 0.02 m",
                    fails,
                    notes
                );
                // The lean bends the chest back by the twist's swing of the neck point (ApplyTorsoTwist), so the held
                // twist leaves the drawn eyes and shoulders under the view: without it the eyes read 0.166 m at 40 degrees (#183).
                float eyesOff = StanceJudges.EyesOff(c, out _);
                var view = rig.Head.position;
                var hipAt = c.refs.hip.Rig.position;
                float shoulders = ShouldersBeside(c, rig);
                StanceJudges.Judge(
                    "vr.45b-eyes-twist",
                    eyesOff <= 0.06f,
                    F(
                        $"{at}: the drawn eyes {eyesOff:0.000} m off the view under the held {AvatarPatches.BodyFacing.Twist:0.0} deg twist, the shoulders' middle {shoulders:0.000} m to the chest's right of the view; lean {driver.LeanDegrees:0.0} deg (gate {driver.LeanGate ?? "open"}), eye shift {driver.EyeLeanShift.magnitude:0.000} m, leg shift {driver.LegShiftNow.magnitude:0.000} m, the hip ({hipAt.x:0.000},{hipAt.z:0.000}), the view ({view.x:0.000},{view.z:0.000}), the debt {RigDriver.HeadOffBodyDebt:0.000} m"
                    ),
                    "0.06 m",
                    fails,
                    notes
                );
                // Mirror-equal (#183): the twist moves the shoulders as far from where they rest beside the view to
                // the left as to the right. The rest reading itself is the scout's idle, whose mass centre (and the
                // view on it) stands about 0.01 m beside the hip and shoulder line.
                if (to > 0f)
                    shouldersRight = shoulders - shouldersRest;
                else
                    StanceJudges.Judge(
                        "vr.45b-twist-mirror",
                        // Signed: equal moves to the same side are no mirror.
                        Mathf.Abs(shoulders - shouldersRest + shouldersRight) <= 0.015f,
                        F(
                            $"the held twist moved the shoulders' middle {shouldersRight:0.000} m beside the view to the right and {shoulders - shouldersRest:0.000} m to the left, from {shouldersRest:0.000} m at rest"
                        ),
                        "0.015 m apart",
                        fails,
                        notes
                    );
            }
            StanceJudges.I3(c, at + " held", false, fails, notes);
            if (traceLegs)
                RigDriver.TraceEveryStepUntil = Time.unscaledTime + 2.5f;
            yield return TurnHead(home, level, hands, to, 0f, rate);
            StanceSampler.Close(whole);
            StanceJudges.I5(at, whole, fails, notes);
            StanceJudges.I17(at, whole, fails, notes);
            StanceJudges.Judge(
                "vr.45b-arm-drag",
                whole.HipDragMost <= SelfTestChecks.ArmDragMost(to),
                F(
                    $"{at}: the hip moved {whole.HipDragMost:0.000} m off the mass centre in the body's frame"
                ),
                F($"{SelfTestChecks.ArmDragMost(to):0.000} m"),
                fails,
                notes,
                whole
            );
            yield return StanceRest(7f);
        }

        // Unjudged repeats for the pictures.
        yield return TurnHead(home, level, hands, 0f, 90f, 0f);
        yield return Wait(0.5f);
        yield return Witness("C5-turned-90");
        yield return Wait(2f);
        yield return WaitFor(() => StanceQuiet, StanceWaitMax);
        yield return Witness("C6-turned-90-settled");
        yield return LookDownShot("C6-look-down");
        yield return TurnHead(home, level, hands, 90f, 0f, 0f);
        yield return StanceSettle();
        yield return TurnHead(home, level, hands, 0f, 60f, 20f);
        yield return Wait(0.3f);
        yield return Witness("C7-slow-turn-60");
        yield return TurnHead(home, level, hands, 60f, 0f, 20f);
        yield return StanceSettle();
        torso.On = false;
        ReleaseHead();
        Conclude(fails, notes);
    }

    /// <summary>Turns the scripted head on its neck from <paramref name="from"/> to <paramref name="to"/> degrees of yaw:
    /// eased over 0.6 s, or at <paramref name="rate"/> deg/s when that is above 0. The hands turn with it about the same
    /// neck, as arms on the shoulders do: turned about the eyes they ended a 180 0.41 m out at 37 deg, where a chest a
    /// hitch left 72 deg behind the look had no hand to pull it back (<c>TorsoAxis</c>: the far one behind the shoulder
    /// line, the near one inside <c>ReachSlack</c>).</summary>
    IEnumerator TurnHead(
        Vector3 home,
        Quaternion level,
        (Vector3 Left, Quaternion LeftTurn, Vector3 Right, Quaternion RightTurn) hands,
        float from,
        float to,
        float rate
    )
    {
        float seconds = rate > 0f ? Mathf.Abs(to - from) / rate : 0.6f;
        var neck = home - level * EyeOnNeck;
        float t0 = Now;
        while (Now - t0 < seconds)
        {
            float k = (Now - t0) / seconds;
            float yaw = Mathf.Lerp(from, to, rate > 0f ? k : Mathf.SmoothStep(0f, 1f, k));
            var q = Quaternion.Euler(0f, yaw, 0f);
            ScriptHead(home, level, q * level);
            PlaceHands(hands, neck, q, Vector3.zero);
            yield return null;
        }
        var turned = Quaternion.Euler(0f, to, 0f);
        ScriptHead(home, level, turned * level);
        PlaceHands(hands, neck, turned, Vector3.zero);
    }

    /// <summary>
    /// <c>vr.273-look-down-step-back</c>: the scripted head pitches on its neck to -45, -60 and -80 for
    /// 4 s each, then level, then a 0.8 s look to -60 and back. -45's step back sits inside the band and -80's change
    /// from -60 too (<c>vr.273-no-push</c>); -60 and the return to level each close within two pushes (I6, I7) where
    /// the step back less the eyes' lead passes <c>Start</c>, else neither pushes (<c>vr.273-no-push</c>); at -60 and
    /// -80 the ground below the view lies ahead of the toes and the feet at most 0.5 m behind it (I12); level again, I3
    /// at rest; the quick look moves the feet at most 0.02 m (<c>vr.273-quick-look</c>) and the debt at most 0.06 m
    /// (I16's pitch clause). On a level stand after its turn (<see cref="LevelStand"/>, slab only), since the spawn
    /// side's beach face slides a standing body 1-2 mm/s whatever the look (#239). C12-C14.
    /// </summary>
    IEnumerator LookDownStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var driver = c != null ? AvatarPoseDriver.Of(c) : null;
        if (driver == null || rig == null)
        {
            Fail("no pose driver or rig");
            yield break;
        }
        yield return WaitFor(() => driver.ArmWeight >= 1f, ArmTrackedWait);
        // The body steps back: room behind it.
        if (!ClearHeading(c, rig, out float turn, out string obstacle))
        {
            Fail("no clear 1.3 m to step in in any heading: " + obstacle);
            yield break;
        }
        var notes = new List<string>();
        rig.RotateYaw(turn + 180f);
        yield return Wait(0.8f);
        // After the turn, whose pivot carried the stand up the beach face, where the downhill foot slips and the body creeps
        // 1-2 mm/s whatever the look (the game's ground, #239): a level slab, keeping this heading.
        yield return LevelStand(c, rig, "vr.273", notes, naturalGround: false);
        yield return RecenterHead(rig);

        var home = CaseHome(rig);
        var level = Quaternion.LookRotation(Flat(VRInput.HeadRotation * Vector3.forward));
        bodyRestore = ReleaseHead;
        // bodyRestore = ReleaseHead above drops TestSlope's own undo; put the slab's removal back.
        OnRestore(RemoveTestSlab);
        ScriptHead(home, level);
        yield return StanceJudges.Baseline();
        var fails = new List<string>();
        float pitch = 0f;
        // Set at -60: the step back there, less what the eyes already lead the feet by, walks the body.
        bool walks = true;
        foreach (float to in new[] { 45f, 60f, 80f })
        {
            string at = F($"look -{to:0}");
            var w = StanceSampler.Open();
            yield return PitchHead(home, level, pitch, to, 0.6f);
            pitch = to;
            yield return Wait(4f);
            if (to == 60f)
            {
                yield return WaitFor(() => StanceQuiet, StanceWaitMax);
                float eye = RigDriver.EyeModel.X;
                float stepBack = BodyStance.StepBack(-60f, eye);
                walks = stepBack > LocomotionInput.StanceStart;
                notes.Add(
                    F(
                        $"vr.273 at -60: step back {stepBack:0.000} m (StepBack {BodyStance.StepBack(-60f):0.000} less the eyes' {eye:0.000} m), walk expected {walks}"
                    )
                );
            }
            StanceSampler.Close(w);
            if (to == 60f && walks)
            {
                StanceJudges.I6(at, w, fails, notes);
                StanceJudges.I7(at, w, fails, notes);
                // The walk waited out the step back (at most MaxStepBack 0.30 m): a slide for peers.
                StanceJudges.I20(at, w, true, fails, notes);
            }
            else
                StanceJudges.NoPush("vr.273-no-push", at, w, fails, notes);
            if (to >= 60f)
                StanceJudges.I12(c, at, fails, notes);
            if (to == 60f)
            {
                yield return ShotNow("C12-look-60");
                yield return Witness("C12-look-60");
            }
            else if (to == 80f)
                yield return ShotNow("C13-look-80");
        }

        var back = StanceSampler.Open();
        yield return PitchHead(home, level, pitch, 0f, 0.6f);
        yield return Wait(4f);
        yield return WaitFor(() => StanceQuiet, StanceWaitMax);
        StanceSampler.Close(back);
        if (walks)
        {
            StanceJudges.I6("level again", back, fails, notes);
            StanceJudges.I7("level again", back, fails, notes);
            StanceJudges.I20("level again", back, true, fails, notes);
        }
        else
            StanceJudges.NoPush("vr.273-no-push", "level again", back, fails, notes);
        yield return StanceRest(7f);
        StanceJudges.I3(
            c,
            "level again",
            back.Pushes > 0 && LocomotionInput.StanceClosed,
            fails,
            notes
        );

        yield return Witness("C14-before-quick-look");
        var quick = StanceSampler.Open();
        var look = StanceSampler.Open();
        yield return PitchHead(home, level, 0f, 60f, 0.4f);
        yield return PitchHead(home, level, 60f, 0f, 0.4f);
        StanceSampler.Close(look);
        // Past the walk's delay, so a late step would show.
        yield return Wait(StanceDelay + 1f);
        StanceSampler.Close(quick);
        StanceJudges.Judge(
            "vr.273-quick-look",
            quick.FeetMost <= 0.02f,
            F(
                $"the 0.8 s look to -60 moved the feet {quick.FeetMost:0.000} m ({quick.Pushes} pushes)"
            ),
            "0.02 m",
            fails,
            notes,
            quick
        );
        StanceJudges.I16("the 0.8 s look to -60", look, 0.06f, fails, notes);
        yield return Witness("C14-after-quick-look");
        ReleaseHead();
        Conclude(fails, notes);
    }

    /// <summary>Pitches the scripted head on its neck from <paramref name="from"/> to <paramref name="to"/> degrees
    /// down over <paramref name="seconds"/>.</summary>
    IEnumerator PitchHead(Vector3 home, Quaternion level, float from, float to, float seconds)
    {
        float t0 = Now;
        while (Now - t0 < seconds)
        {
            float p = Mathf.Lerp(from, to, Mathf.SmoothStep(0f, 1f, (Now - t0) / seconds));
            ScriptHead(home, level, level * Quaternion.Euler(p, 0f, 0f));
            yield return null;
        }
        ScriptHead(home, level, level * Quaternion.Euler(to, 0f, 0f));
    }

    static readonly float StanceDelay = new StanceWalk().Delay;

    static bool StanceQuiet => !RigDriver.StanceWalking && !LocomotionInput.StanceOwed;

    /// <summary>Longest wait for a walk: its delay, then three pushes (0.8 s) and their settles (1.5 s).</summary>
    static readonly float StanceWaitMax = StanceDelay + 7f;

    /// <summary>The last <see cref="StanceSettle"/> ran out with the walk still going.</summary>
    static bool stanceTimedOut;

    /// <summary>Waits until the sampler finds the body at rest (StanceSampler's rest gate), at most
    /// <paramref name="most"/> seconds: where I3 reads and I4 counts a rest.</summary>
    static IEnumerator StanceRest(float most) => WaitFor(() => StanceSampler.AtRest, most);

    /// <summary>Waits out a walk the setup's turn owes, so it runs in every run and the step starts from feet that have
    /// stepped. Recenters on the current head and waits for it, so the body sits under the head with no debt (the
    /// scripted head's home is the tracked head after this, <see cref="CaseHome"/>, not the room anchor), then
    /// for a stance walk the setup's turn started or still owes to end (run 10, vr.302: a walk from the setup ran
    /// through the glance). Turns the lean trace on for the stance step that follows.</summary>
    static IEnumerator RecenterHead(VRRig rig)
    {
        RigDriver.TraceLeanUntil = Time.unscaledTime + 150f;
        yield return WaitFor(() => StanceQuiet, StanceWaitMax);
        if (!StanceQuiet)
            LogStanceTimeout("pre-recenter");
        bool recentered = false;
        Action onRecenter = () => recentered = true;
        rig.Recentered += onRecenter;
        rig.Recenter();
        yield return WaitFor(() => recentered, 3f);
        rig.Recentered -= onRecenter;
        yield return Wait(0.8f);
        // A debt the setup's turn left is walked only after the delay.
        yield return WaitFor(() => StanceQuiet, StanceDelay + 3f);
        if (!StanceQuiet)
            LogStanceTimeout("recenter");
    }

    /// <summary>A wait, not a verdict: the walk's delay, then while a walk runs or is still owed (up to
    /// <see cref="StanceWaitMax"/>), then 1 s more. Running out sets <see cref="stanceTimedOut"/>, the only thing a
    /// step may fail on from here ("the walk was still running").</summary>
    static IEnumerator StanceSettle()
    {
        stanceTimedOut = false;
        float t0 = Now;
        while (Now - t0 < StanceDelay + 0.5f || (!StanceQuiet && Now - t0 < StanceWaitMax))
            yield return null;
        if (!StanceQuiet)
        {
            stanceTimedOut = true;
            LogStanceTimeout("settle");
        }
        yield return Wait(1f);
    }

    /// <summary>Logs the stance walk's state when a wait for it ran out, so a timeout is not silent.</summary>
    static void LogStanceTimeout(string where)
    {
        var debt = RigDriver.StanceDebt;
        Plugin.Log.LogInfo(
            F(
                $"[selftest] {where}: stance wait timed out, debt {new Vector2(debt.x, debt.z).magnitude:0.000} m, blocked {LocomotionInput.StanceBlocked}, walking {RigDriver.StanceWalking}, owed {LocomotionInput.StanceOwed}"
            )
        );
    }

    /// <summary>
    /// The yaw turn (degrees, smallest first) that faces the body toward <paramref name="distance"/> of open space ahead
    /// (1.3 m for the forward, far and sideways leans) with 0.8 m to the right, probed with 0.3 m spheres from the torso
    /// and the head. With <paramref name="levelFor"/> the ground ahead also stays within 0.2 m of the ground underfoot
    /// at each metre up to it (vr.305's wind, which threw the body up rising ground 1.6 s in).
    /// With <paramref name="bothSides"/> the left is checked as the right (both hands grip near the body).
    /// False with the colliders in the way ("ground" for a slope or a gap) when no heading of 16 is clear.
    /// </summary>
    static bool ClearHeading(
        Character c,
        VRRig rig,
        out float turn,
        out string blocked,
        float distance = 1.3f,
        float levelFor = 0f,
        bool bothSides = false
    )
    {
        var facing = Flat(rig.Head.forward);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        float g0 = levelFor > 0f ? GroundY(c.Center) : 0f;
        for (int i = 0; i < 16; i++)
        {
            turn = (i + 1) / 2 * 22.5f * (i % 2 == 0 ? 1f : -1f);
            var f = Quaternion.Euler(0f, turn, 0f) * facing;
            var r = Vector3.Cross(Vector3.up, f);
            if (
                Open(c.Center, f, distance, seen)
                && Open(c.Head, f, distance, seen)
                && Open(c.Center, r, 0.8f, seen)
                && Open(c.Head, r, 0.8f, seen)
                && (!bothSides || (Open(c.Center, -r, 0.8f, seen) && Open(c.Head, -r, 0.8f, seen)))
                && Level(c.Center, f, g0, levelFor, seen)
            )
            {
                blocked = null;
                return true;
            }
        }
        turn = 0f;
        blocked = string.Join(", ", seen);
        return false;

        static bool Level(Vector3 from, Vector3 dir, float g0, float levelFor, HashSet<string> seen)
        {
            for (int k = 1; k <= levelFor; k++)
            {
                float g = GroundY(from + dir * k);
                if (float.IsNaN(g) || float.IsNaN(g0) || Mathf.Abs(g - g0) > 0.2f)
                {
                    seen.Add("ground");
                    return false;
                }
            }
            return true;
        }

        static bool Open(Vector3 from, Vector3 dir, float distance, HashSet<string> seen)
        {
            if (
                !Physics.SphereCast(
                    from,
                    0.3f,
                    dir,
                    out var hit,
                    distance,
                    HelperFunctions.AllPhysicalExceptCharacter,
                    QueryTriggerInteraction.Ignore
                )
            )
                return true;
            seen.Add(hit.collider.name);
            return false;
        }
    }

    /// <summary>Horizontal peak-to-peak size of a tracked range.</summary>
    static float FlatSize(Bounds b) => new Vector2(b.size.x, b.size.z).magnitude;

    /// <summary>Ground height under <paramref name="at"/>, NaN without ground within 3 m: the step's own ray, which the
    /// stance sampler casts down from the feet (<c>I1-height</c>) and I12 from the view.</summary>
    internal static float GroundY(Vector3 at) =>
        Terrain(at + Vector3.up * 1f, Vector3.down, 4f, out var hit) ? hit.point.y : float.NaN;
}
