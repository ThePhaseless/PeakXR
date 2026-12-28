using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Inventory;
using PeakXR.Locomotion;
using PeakXR.Rig;
using PeakXR.VR;
using UnityEngine;
using HandPoses = (
    UnityEngine.Vector3 Left,
    UnityEngine.Quaternion LeftTurn,
    UnityEngine.Vector3 Right,
    UnityEngine.Quaternion RightTurn
);

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.45c-torso-cases</c> (#183, #169, #50): the torso model's cases one by one, on the beach after vr.45b. The
/// hands drive the chest (T, <c>BodyFacing.Heading</c>), the neck limits it, the hips (H, <c>BodyFacing.StepHips</c>)
/// step only past the twist limit, a hand in a body slot freezes the chest, and a look down at the body holds it
/// (<see cref="LookDownLock"/>). The rest pose is vr.45b's extended pose, where the hands' pair axis brings the chest
/// onto the look; every case starts there and comes back to it. One-hand cases run with each hand in turn, and every
/// look-down key prints the eye height, the ground and the drop of the head ray. The keys that assert a held lock fail
/// on a stance push in their asserted span. A scripted pose is measured level from the neck in the case's start
/// frame unless it says "from the eyes"; a hanging hand is 0.28 m to the side, 0.03 m ahead of the neck and 0.85 m
/// under the eyes, clear of the hip slots however far the body steps back. Witnesses C36-C43.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The torso model read once per physics step (after the step that runs <c>BodyFacing</c>), over a span
    /// opened by <see cref="Begin"/>: how far T and H moved, the lock's steps and changes, and its refusal against
    /// <see cref="Want"/>.</summary>
    sealed class TorsoWatch
    {
        readonly Character c;
        public bool On = true;

        /// <summary>The <see cref="LookDownLock.Why"/> every step should read while set; <c>not free</c> counts on a
        /// stance push's steps.</summary>
        public string Want;
        public float T0;
        public float H0;
        public float TMost;
        public float HMost;
        public float StepMost;
        public float LookOffMost;
        public float TwistMost;
        public int Steps;
        public int LockedSteps;
        public int Changes;
        public int Pushing;
        public int InSlot;
        public int InSlotL;
        public int InSlotR;

        /// <summary>The game slot of the last body slot a hand was in, -1 for none: which slot held it.</summary>
        public int SlotSeen = -1;

        /// <summary>Steps the model held the chest for a hand that reached into a body slot or closes its grip there
        /// (<see cref="BodyTurn.Frozen"/>, <see cref="BodyInventory.HoldsChest"/>).</summary>
        public int Frozen;
        public int Judged;
        public int Wrong;

        /// <summary>The refusal on the last step that ended the lock, and the first wrong one.</summary>
        public string OffWhy;
        public string WrongWhy;

        /// <summary>Each foot's largest level move since <see cref="Begin"/> (m), the larger of the two: a turn about
        /// the feet's midpoint moves each foot while the midpoint stays.</summary>
        public float FeetMost;
        Vector3 footL0;
        Vector3 footR0;
        bool feet0;
        float footL;
        float footR;
        float slipAt;
        float began;
        float lastT = float.NaN;
        bool lastLocked;

        public TorsoWatch(Character c) => this.c = c;

        public static float T => AvatarPatches.BodyFacing.Heading;

        public static float H => AvatarPatches.BodyFacing.StepHips;

        public void Begin(string want = null)
        {
            Want = want;
            T0 = T;
            H0 = H;
            TMost = HMost = StepMost = LookOffMost = TwistMost = 0f;
            Steps =
                LockedSteps =
                Changes =
                Pushing =
                InSlot =
                InSlotL =
                InSlotR =
                Frozen =
                Judged =
                Wrong =
                    0;
            SlotSeen = -1;
            OffWhy = WrongWhy = null;
            FeetMost = footL = footR = 0f;
            slipAt = float.NaN;
            began = Now;
            feet0 = FeetOf(c, out footL0, out footR0);
            lastT = T0;
            lastLocked = AvatarPatches.BodyFacing.LookDownLocked;
        }

        /// <summary>T's turn since <see cref="Begin"/> toward a hand on that side (degrees, positive toward it).</summary>
        public float Toward(bool left) => (left ? -1f : 1f) * Mathf.DeltaAngle(T0, T);

        public void Sample()
        {
            Steps++;
            if (!feet0 || !FeetOf(c, out var fl, out var fr))
                FeetMost = float.PositiveInfinity;
            else
            {
                footL = Mathf.Max(footL, LevelOf(fl - footL0));
                footR = Mathf.Max(footR, LevelOf(fr - footR0));
                float most = Mathf.Max(footL, footR);
                // A step whose feet could not be read keeps the span at infinity.
                FeetMost = Mathf.Max(FeetMost, most);
                if (float.IsNaN(slipAt) && most > 0.01f)
                    slipAt = Now - began;
            }
            bool locked = AvatarPatches.BodyFacing.LookDownLocked;
            string why = AvatarPatches.BodyFacing.LookDownWhy;
            bool pushing = LocomotionInput.StancePushing;
            if (pushing)
                Pushing++;
            var inv = BodyInventory.Instance;
            bool inL = inv.HandInSlot(true);
            bool inR = inv.HandInSlot(false);
            if (inL || inR)
            {
                InSlot++;
                InSlotL += inL ? 1 : 0;
                InSlotR += inR ? 1 : 0;
                for (int i = 0; i < inv.Count; i++)
                    if (inv.Hovered(i))
                        SlotSeen = inv.Slot(i).GameSlot;
            }
            if (AvatarPatches.Pivot.Turn.Frozen)
                Frozen++;
            if (locked)
                LockedSteps++;
            if (locked != lastLocked)
            {
                Changes++;
                if (!locked)
                    OffWhy = why;
            }
            lastLocked = locked;
            if (Want != null)
            {
                Judged++;
                if (
                    !string.Equals(why, Want, System.StringComparison.Ordinal)
                    && !(
                        pushing
                        && string.Equals(why, LookDownLock.NotFree, System.StringComparison.Ordinal)
                    )
                )
                {
                    Wrong++;
                    WrongWhy ??= why ?? "locked";
                }
            }
            float t = T;
            float h = H;
            // A model that halted mid-span moved by no reading: it fails every bound.
            if (float.IsNaN(t) || float.IsNaN(h) || float.IsNaN(T0) || float.IsNaN(H0))
            {
                TMost = HMost = float.PositiveInfinity;
                lastT = float.NaN;
                return;
            }
            TMost = Mathf.Max(TMost, Mathf.Abs(Mathf.DeltaAngle(T0, t)));
            HMost = Mathf.Max(HMost, Mathf.Abs(Mathf.DeltaAngle(H0, h)));
            if (!float.IsNaN(lastT))
                StepMost = Mathf.Max(StepMost, Mathf.Abs(Mathf.DeltaAngle(lastT, t)));
            lastT = t;
            TwistMost = Mathf.Max(TwistMost, Mathf.Abs(Mathf.DeltaAngle(h, t)));
            float look = RigDriver.LookHeading(c, float.NaN);
            if (!float.IsNaN(look))
                LookOffMost = Mathf.Max(LookOffMost, Mathf.Abs(Mathf.DeltaAngle(t, look)));
        }

        /// <summary>The lock's state over the span, for a value.</summary>
        public string Lock() =>
            F(
                $"locked {LockedSteps}/{Steps} steps, {Changes} lock changes{(OffWhy != null ? " (off: " + OffWhy + ")" : "")}{(Want != null ? F($", {Wrong}/{Judged} steps not '{Want}'{(WrongWhy != null ? " (first: " + WrongWhy + ")" : "")}") : "")}{(Pushing > 0 ? F($", stance push on {Pushing} steps") : "")}, {Slots()}"
            );

        /// <summary>The slots' hold on the chest over the span, for a value.</summary>
        public string Slots() =>
            F(
                $"a hand in a body slot on {InSlot}/{Steps} steps (L {InSlotL}, R {InSlotR}, game slot {SlotSeen}), the chest frozen on {Frozen}"
            );

        /// <summary>Which foot moved, how far, and when it first passed half the 0.02 m limit (#183: a rare slip with
        /// no known trigger).</summary>
        public string Feet() =>
            F(
                $"left foot {footL:0.000} m, right {footR:0.000} m{(float.IsNaN(slipAt) ? "" : F($", past 0.01 m {slipAt:0.00} s in"))}"
            );
    }

    static bool FeetOf(Character c, out Vector3 left, out Vector3 right)
    {
        left = right = default;
        var parts = c != null && c.refs.ragdoll != null ? c.refs.ragdoll.partDict : null;
        if (
            parts == null
            || !parts.TryGetValue(BodypartType.Foot_L, out var l)
            || !parts.TryGetValue(BodypartType.Foot_R, out var r)
            || l == null
            || r == null
        )
            return false;
        left = l.transform.position;
        right = r.transform.position;
        return true;
    }

    /// <summary>How long after a scripted ramp ends a state may take to show (s): the pose reaches the next physics
    /// step a frame or two later, and the rig has run at 25-40 fps.</summary>
    const float RampGrace = 0.15f;

    static IEnumerator WatchTorso(TorsoWatch w)
    {
        var tick = new WaitForFixedUpdate();
        while (w.On)
        {
            yield return tick;
            if (w.On)
                w.Sample();
        }
    }

    /// <summary>The hands' offsets from the neck in the chest's frame (<c>Pivot.Hand</c>, what the model reads), the
    /// twist and the axis weight, for the log.</summary>
    static string TorsoHandsLine()
    {
        var rig = VRRig.Instance;
        float rigYaw = rig != null && rig.Origin != null ? rig.Origin.eulerAngles.y : 0f;
        float t = AvatarPatches.BodyFacing.Heading;
        return "hands from the neck in the chest's frame: "
            + TorsoHandLine(true, rigYaw, t)
            + "; "
            + TorsoHandLine(false, rigYaw, t)
            + F(
                $"; twist {AvatarPatches.BodyFacing.Twist:0.0} deg, axis weight {AvatarPatches.Pivot.Turn.AxisWeight:0.00}"
            );
    }

    static string TorsoHandLine(bool left, float rigYaw, float chest)
    {
        var h = AvatarPatches.Pivot.Hand(left, rigYaw);
        float dist = h.Level.Length();
        float off = Mathf.DeltaAngle(chest, Mathf.Atan2(h.Level.X, h.Level.Y) * Mathf.Rad2Deg);
        float rad = off * Mathf.Deg2Rad;
        return F(
            $"{(left ? "L" : "R")} {dist:0.000} m at {off:0} deg (ahead {dist * Mathf.Cos(rad):0.000}, side {dist * Mathf.Sin(rad):0.000}), rise {h.Rise:0.000} m{(h.Tracked ? "" : ", untracked")}"
        );
    }

    /// <summary>The head ray's readings; ground and drop are the last cast's, which only an arming step makes.</summary>
    static string LookDownReadout() =>
        F(
            $"eye {AvatarPatches.BodyFacing.LookDownEye:0.00} m, ground {AvatarPatches.BodyFacing.LookDownGround:0.00} m, drop {AvatarPatches.BodyFacing.LookDownDrop:0.00} m (last cast)"
        );

    // ---------------------------------------------------------------- the case frame

    /// <summary>The case frame: the scripted eyes, their level heading (tracking space), the head's yaw and pitch on
    /// the neck off that heading, and the rest pose's hands (tracking space, and in the level frame off the eyes).</summary>
    Vector3 tcHome;
    Quaternion tcLevel;
    float tcYaw;
    float tcPitch;

    /// <summary>The neck the case's head turns on (<see cref="EyeOnNeck"/>'s form).</summary>
    Vector3 tcOnNeck;
    HandPoses tcRest;
    HandPoses tcRestLocal;
    Character tcC;
    TorsoWatch tcWatch;

    /// <summary>Takes the case frame where the tracked head stands now and puts the hands at the rest pose in it.</summary>
    void TorsoHome(VRRig rig)
    {
        tcHome = CaseHome(rig);
        tcLevel = LevelNow();
        tcYaw = tcPitch = 0f;
        tcOnNeck = EyeOnNeck;
        ScriptHead(tcHome, tcLevel);
        var l = tcRestLocal;
        tcRest = (
            tcHome + tcLevel * l.Left,
            tcLevel * l.LeftTurn,
            tcHome + tcLevel * l.Right,
            tcLevel * l.RightTurn
        );
        PlaceHands(tcRest, Vector3.zero, Quaternion.identity, Vector3.zero);
    }

    void TcHead(float yaw, float pitch)
    {
        tcYaw = yaw;
        tcPitch = pitch;
        var turn = Quaternion.Euler(0f, yaw, 0f) * tcLevel * Quaternion.Euler(pitch, 0f, 0f);
        ScriptHead(tcHome - tcLevel * tcOnNeck + turn * tcOnNeck, turn);
    }

    /// <summary>Turns and pitches the scripted head on its neck from where it is, eased over
    /// <paramref name="seconds"/>; with <paramref name="turnHands"/> the hands turn with its yaw about the neck.</summary>
    IEnumerator TcHeadTo(float yaw, float pitch, float seconds, bool turnHands = false)
    {
        float yaw0 = tcYaw;
        float pitch0 = tcPitch;
        var from = HandsNow();
        var pivot = tcHome - tcLevel * tcOnNeck;
        float t0 = Now;
        while (Now - t0 < seconds)
        {
            float k = Mathf.SmoothStep(0f, 1f, (Now - t0) / seconds);
            float y = Mathf.Lerp(yaw0, yaw, k);
            TcHead(y, Mathf.Lerp(pitch0, pitch, k));
            if (turnHands)
                PlaceHands(from, pivot, Quaternion.Euler(0f, y - yaw0, 0f), Vector3.zero);
            yield return null;
        }
        TcHead(yaw, pitch);
        if (turnHands)
            PlaceHands(from, pivot, Quaternion.Euler(0f, yaw - yaw0, 0f), Vector3.zero);
    }

    /// <summary>The level neck under the case's eyes (tracking space), as <c>Pivot.Hand</c> measures from.</summary>
    Vector3 TcNeck => HeadNeck.Point(tcHome.N(), tcLevel.N(), HeadNeck.Offset, 1f).U();

    /// <summary>A hand <paramref name="dist"/> m level from the neck at <paramref name="yaw"/> degrees off the case's
    /// heading (positive right), <paramref name="under"/> m under the eyes.</summary>
    Vector3 TcAt(float yaw, float dist, float under)
    {
        var p = TcNeck + tcLevel * (Quaternion.Euler(0f, yaw, 0f) * Vector3.forward) * dist;
        p.y = tcHome.y - under;
        return p;
    }

    /// <summary>Out to its own side at 80 degrees, 0.55 m from the neck: inside the shoulder line's full band.</summary>
    Vector3 TcSide(bool left, float under) => TcAt(left ? -80f : 80f, 0.55f, under);

    /// <summary>A hand hanging at its side, under the hip slots' catch spheres: the slots sit 0.65-0.68 m under the
    /// scripted eyes at any pitch and move level only (the body's step back for a look down, the slots' yaw), so 0.85 m
    /// under the eyes clears 1.1 slot radii whatever the step back (rig run 1: at 0.20 m out and 0.70 m under, the step
    /// back put the hand in a slot and froze the chest). 0.28 m out stays under <c>TorsoAxis.ExtendZero</c>.</summary>
    Vector3 TcHanging(bool left)
    {
        var p = TcNeck + tcLevel * new Vector3(left ? -0.28f : 0.28f, 0f, 0.03f);
        p.y = tcHome.y - 0.85f;
        return p;
    }

    Quaternion TcPointing(Vector3 p)
    {
        var d = Flat0(p - TcNeck);
        return HandLook(d.sqrMagnitude > 1e-4f ? d : tcLevel * Vector3.forward, Vector3.up);
    }

    /// <summary>The scripted hands now with one of them at <paramref name="at"/>, pointing out from the neck.</summary>
    HandPoses TcWith(bool left, Vector3 at) => TcWith(HandsNow(), left, at, TcPointing(at));

    static HandPoses TcWith(in HandPoses p, bool left, Vector3 at, Quaternion turn) =>
        left ? (at, turn, p.Right, p.RightTurn) : (p.Left, p.LeftTurn, at, turn);

    /// <summary>The rest pose turned by the head's yaw about the neck, as <see cref="TcHeadTo"/> carries it.</summary>
    HandPoses TcRestAt(float yaw)
    {
        var pivot = tcHome - tcLevel * EyeOnNeck;
        var q = Quaternion.Euler(0f, yaw, 0f);
        return (
            pivot + q * (tcRest.Left - pivot),
            q * tcRest.LeftTurn,
            pivot + q * (tcRest.Right - pivot),
            q * tcRest.RightTurn
        );
    }

    IEnumerator TcHandsTo(HandPoses to, float seconds)
    {
        var from = HandsNow();
        float t0 = Now;
        while (Now - t0 < seconds)
        {
            float k = Mathf.SmoothStep(0f, 1f, (Now - t0) / seconds);
            scriptLeft.Position = Vector3.Lerp(from.Left, to.Left, k);
            scriptLeft.Rotation = Quaternion.Slerp(from.LeftTurn, to.LeftTurn, k);
            scriptRight.Position = Vector3.Lerp(from.Right, to.Right, k);
            scriptRight.Rotation = Quaternion.Slerp(from.RightTurn, to.RightTurn, k);
            yield return null;
        }
        PlaceHands(to, Vector3.zero, Quaternion.identity, Vector3.zero);
    }

    IEnumerator TcHandTo(bool left, Vector3 at, float seconds) =>
        TcHandsTo(TcWith(left, at), seconds);

    IEnumerator TcBothHanging(float seconds) =>
        TcHandsTo(
            (
                TcHanging(true),
                TcPointing(TcHanging(true)),
                TcHanging(false),
                TcPointing(TcHanging(false))
            ),
            seconds
        );

    /// <summary>A case's end: settled a moment, then I4's rest where a rest can come (a twisted chest stands none).</summary>
    static IEnumerator TcSettle()
    {
        yield return Wait(0.5f);
        yield return StanceRest(Mathf.Abs(AvatarPatches.BodyFacing.Twist) > 3f ? 1f : 7f);
    }

    static void TcLog(string at) =>
        Plugin.Log.LogInfo(
            "[selftest] vr.45c " + at + ": " + TorsoHandsLine() + "; " + EyeModelNote()
        );

    /// <summary>The eye model the stance reads and what last held a sample back (#318): a model learned with the arms
    /// hanging and kept at the rest pose leaves a debt the lean bends for, which in turn shuts the sample's bend
    /// gate.</summary>
    static string EyeModelNote() =>
        F(
            $"eye model f{RigDriver.EyeLearned:0.000} (over the mass centre f{RigDriver.EyeModel.X:0.000}) after {RigDriver.EyeSamples} samples ({(RigDriver.EyeSamples > 0 ? F($"the last {Time.unscaledTime - RigDriver.EyeSampleAt:0.0} s ago") : "none yet")}), gate now {RigDriver.EyeGate ?? "open"}; last still stand {Time.unscaledTime - RigDriver.EyeStillAt:0.0} s ago: {RigDriver.EyeStillGate ?? "sampled"} (bend {RigDriver.EyeBend:0.00} deg of {EyeCalibration.MaxBendDegrees:0.0}, hands {RigDriver.EyeReach:0.00} real m of {EyeCalibration.MaxHandReach:0.00})"
        );

    /// <summary>vr.45c-slots-32 (#318): what moves the drawn chest off the hips, the stance the lean bends for and the
    /// room <c>BodyLean.TwistWithin</c> leaves the twist's lean within the tilt cap.</summary>
    static string SlotsLeanNote(AvatarPoseDriver d) =>
        d == null
            ? "no pose driver"
            : F(
                $"stance debt {RigDriver.HeadOffBodyDebt:0.000} m, lean offset {LevelOf(RigDriver.LeanOffset):0.000} m, twist lean {d.TwistLean:0.000} m kept {d.TwistKeptLength:0.000} m (stance {d.TwistStance:0.000} m within the cap {d.TwistReach:0.000} m), lean {d.LeanDegrees:0.0} deg at {d.LeanAmount:0.00} gate {d.LeanGate ?? "open"}, swing left {LevelOf(d.TwistSwingLeft):0.000} m, the drawn chest's neck {LevelOf(RigDriver.ChestFromView - RigDriver.BodyFromView):0.000} m off the hips'; {EyeModelNote()}"
            );

    static string HandName(bool left) => left ? "left hand" : "right hand";

    static readonly bool[] BothHands = { true, false };

    // ---------------------------------------------------------------- the step

    IEnumerator TorsoCasesStep()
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
        if (!ClearHeading(c, rig, out float turn, out string obstacle))
        {
            Fail("no clear 1.3 m to turn in in any heading: " + obstacle);
            yield break;
        }
        rig.RotateYaw(turn);
        yield return Wait(0.8f);
        yield return RecenterHead(rig);
        var watch = new TorsoWatch(c);
        tcC = c;
        tcWatch = watch;
        var start = Feet(c);
        OnRestore(() =>
        {
            if (c != null)
                SandboxActions.Warp(c, start + (c.Center - Feet(c)));
        });
        OnRestore(() =>
        {
            ReleaseHead();
            watch.On = false;
        });
        // The rest pose in the level frame off the eyes, so a case on another stand puts it back the same.
        tcHome = CaseHome(rig);
        tcLevel = LevelNow();
        var inv = Quaternion.Inverse(tcLevel);
        var now = HandsNow();
        tcRestLocal = (
            inv * (now.Left - tcHome),
            inv * now.LeftTurn,
            inv * (now.Right - tcHome),
            inv * now.RightTurn
        );
        TorsoHome(rig);
        StartCoroutine(WatchTorso(watch));
        // vr.45b leaves the hips up to the twist limit off the chest. A short stick push is not standing, so both
        // headings catch up to the look: the hips-sensitive cases start untwisted. Any twist: glance 100 drags the chest
        // 25 deg, the twist limit itself, so the 2.6 deg vr.501 left stepped the feet 4 times (rel runs).
        if (Mathf.Abs(AvatarPatches.BodyFacing.Twist) > TorsoStartTwist)
        {
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] vr.45c: twist {AvatarPatches.BodyFacing.Twist:0.0} deg at the start, a stick push clears it"
                )
            );
            // The stick's own path (LocomotionInput writes it as the stick move, as a player's stick would).
            LocomotionInput.TestPush(new Vector2(0f, 0.3f), 0.15f);
            yield return Wait(1f);
            yield return RecenterHead(rig);
            TorsoHome(rig);
        }
        yield return StanceJudges.Baseline();
        var fails = new List<string>();
        var notes = new List<string>();
        if (Mathf.Abs(AvatarPatches.BodyFacing.Twist) > TorsoStartTwist)
            notes.Add(
                F(
                    $"vr.45c: twist {AvatarPatches.BodyFacing.Twist:0.0} deg at the baseline, the hips-sensitive cases start twisted"
                )
            );
        TcLog("rest pose");

        // The hips-sensitive cases first, while the body stands untwisted.
        yield return TcGlanceStill(fails, notes);
        yield return TcHandsDown(fails, notes);
        yield return TcTwistWitness();
        yield return TcTwistLean(fails, notes);
        yield return TcNearBody("vr.45c-point-self", false, fails, notes);
        yield return TcNearBody("vr.45c-hand-face", true, fails, notes);
        yield return TcCrossed(fails, notes);
        yield return TcReachSide(fails, notes);
        yield return TcArmsOut(fails, notes);
        yield return TcSlots32(fails, notes);
        yield return TcPack(60f, fails, notes);
        yield return TcPack(120f, fails, notes);
        yield return TcLookBelt(fails, notes);
        yield return TcLookDeep(fails, notes);
        yield return TcLookAhead(fails, notes);
        yield return TcLookTurn(fails, notes);
        foreach (bool left in BothHands)
            yield return TcAimDown(left, fails, notes);
        // The stands elsewhere last: the slope's slab goes before the cliff's test ledge, which goes before the return.
        yield return TcWalkRelease(fails, notes);
        yield return TcLeanOffChest(notes);
        yield return TcSlope(start, fails, notes);
        yield return TcCliff(start, fails, notes);
        watch.On = false;
        ReleaseHead();
        Conclude(fails, notes);
    }

    // ---------------------------------------------------------------- cases

    /// <summary><c>vr.45c-glance-still</c>: hands fixed at rest, the head 60 and 100 degrees (0.6 s out, 0.5 s hold,
    /// 0.6 s back). The hips move at most 1 degree with no lower-body turn, each foot at most 0.02 m level, no push.</summary>
    IEnumerator TcGlanceStill(List<string> fails, List<string> notes)
    {
        foreach (float g in new[] { 60f, 100f })
        {
            string at = F($"glance {g:0} with still hands");
            TcLog(at);
            int lower0 = AvatarPatches.Pivot.LowerTurns;
            tcWatch.Begin();
            var w = StanceSampler.Open();
            yield return TcHeadTo(g, 0f, 0.6f);
            yield return Wait(0.5f);
            yield return TcHeadTo(0f, 0f, 0.6f);
            StanceSampler.Close(w);
            int lower = AvatarPatches.Pivot.LowerTurns - lower0;
            StanceJudges.Judge(
                "vr.45c-glance-still",
                tcWatch.HMost <= 1f && lower == 0 && tcWatch.FeetMost <= 0.02f && w.Pushes == 0,
                F(
                    $"{at}: the hips moved {tcWatch.HMost:0.00} deg with {lower} lower-body turns, the chest {tcWatch.TMost:0.0} deg, each foot at most {tcWatch.FeetMost:0.000} m, {w.Pushes} pushes; {tcWatch.Slots()}"
                ),
                "1 deg, 0 lower-body turns, 0.02 m, 0 pushes",
                fails,
                notes,
                w
            );
            StanceJudges.I5(at, w, fails, notes);
            yield return Wait(0.5f);
        }
        yield return TcSettle();
    }

    /// <summary><c>vr.45c-hands-down-60</c>: both hands hanging, the head 60 degrees (0.6 s ease) held 1 s: no hand
    /// says anything, so the chest moves at most 2 degrees and the hips at most 1 (no comfort pull).</summary>
    IEnumerator TcHandsDown(List<string> fails, List<string> notes)
    {
        yield return TcBothHanging(0.5f);
        yield return Wait(0.3f);
        TcLog("hands down");
        tcWatch.Begin();
        var w = StanceSampler.Open();
        yield return TcHeadTo(60f, 0f, 0.6f);
        yield return Wait(1f);
        StanceSampler.Close(w);
        StanceJudges.Judge(
            "vr.45c-hands-down-60",
            tcWatch.TMost <= 2f && tcWatch.HMost <= 1f,
            F(
                $"hands hanging, head 60 held 1 s: the chest moved {tcWatch.TMost:0.00} deg, the hips {tcWatch.HMost:0.00} deg; {tcWatch.Slots()}"
            ),
            "2 deg, 1 deg",
            fails,
            notes,
            w
        );
        StanceJudges.I5("hands down, head 60", w, fails, notes);
        yield return TcHeadTo(0f, 0f, 0.6f);
        yield return TcHandsTo(tcRest, 0.5f);
        yield return TcSettle();
    }

    /// <summary><c>vr.45c-walk-release</c> (#183): head and hands turn a degree under the twist limit and hold 1 s, so
    /// the twist's lean stands; then the stick pushes forward for 1.2 s while the head wobbles 2 degrees each way at
    /// 2 Hz, as a real head does (a scripted one holds perfectly still, and the hips following a moving head once read
    /// as a catch-up that never ended). The lean must have been there, and must let go while the stick is still
    /// pushed. Each way.</summary>
    IEnumerator TcWalkRelease(List<string> fails, List<string> notes)
    {
        var driver = AvatarPoseDriver.Of(Character.localCharacter);
        bool hand = !VRInput.LeftHanded;
        foreach (bool left in BothHands)
        {
            float yaw = (left ? -1f : 1f) * (BodyTurn.TwistLimit - 1f);
            yield return TcHeadTo(yaw, 0f, 0.6f, turnHands: true);
            yield return Wait(1f);
            float lean0 = driver != null ? driver.TwistLean : float.NaN;
            // The bend itself, not only its target: a closed lean gate has a target and no bend.
            float bend0 = driver != null ? driver.LeanDegrees : float.NaN;
            float goneAt = float.NaN;
            Script(hand).Stick = new Vector2(0f, 0.3f);
            float t0 = Now;
            while (Now - t0 < 1.2f)
            {
                float wobble = 2f * Mathf.Sin((Now - t0) * 4f * Mathf.PI);
                yield return TcHeadTo(yaw + wobble, 0f, 0.05f, turnHands: true);
                if (float.IsNaN(goneAt) && driver != null && driver.TwistLean <= 1e-4f)
                    goneAt = Now - t0;
            }
            Script(hand).Stick = Vector2.zero;
            StanceJudges.Judge(
                "vr.45c-walk-release",
                lean0 >= 0.05f && bend0 >= 5f && !float.IsNaN(goneAt),
                F(
                    $"{(left ? "left" : "right")} twist, the stick pushed 1.2 s under a wobbling head: the twist's lean {lean0:0.000} m ({bend0:0.0} deg of bend) before the push, {(float.IsNaN(goneAt) ? "still held when the stick let go" : F($"let go {goneAt:0.00} s into it"))}"
                ),
                "a lean of at least 0.05 m and 5 deg, let go while the stick is pushed",
                fails,
                notes
            );
            yield return TcHeadTo(0f, 0f, 0.6f, turnHands: true);
            // The head's return leaves the hips twisted the other way: a short push catches them up for the next case.
            if (Mathf.Abs(AvatarPatches.BodyFacing.Twist) > 3f)
                LocomotionInput.TestPush(new Vector2(0f, 0.3f), 0.15f);
            yield return TcSettle();
        }
    }

    /// <summary>The drawn chest with the lean closed (records, #183): <c>Avatar.BodyLean</c> off for this case, head and hands a degree under the twist limit and held 1 s. Nothing bends the chest back, so the whole
    /// swing stays: the note prints how far <c>RigDriver.ChestFromView</c> stands off <c>BodyFromView</c> along the
    /// chest's right, beside how far the drawn shoulders' middle moved beside the view from its reading at rest.</summary>
    IEnumerator TcLeanOffChest(List<string> notes)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var leanBack = SetForStep("Avatar", "BodyLean", false);
        if (leanBack == null)
        {
            notes.Add("vr.45c lean off: skipped, no Avatar.BodyLean setting");
            yield break;
        }
        yield return Wait(0.5f);
        // At rest with the lean already off, so the stance's own lean is in neither reading.
        float rest = ShouldersBeside(c, rig);
        foreach (bool left in BothHands)
        {
            yield return TcHeadTo(
                (left ? -1f : 1f) * (BodyTurn.TwistLimit - 1f),
                0f,
                0.6f,
                turnHands: true
            );
            yield return Wait(1f);
            var chestRight = Quaternion.Euler(0f, RigDriver.BodyHeading(c, 0f), 0f) * Vector3.right;
            notes.Add(
                F(
                    $"vr.45c lean off, {(left ? "left" : "right")} twist {AvatarPatches.BodyFacing.Twist:0.0} deg: the drawn chest's neck {Vector3.Dot(RigDriver.ChestFromView - RigDriver.BodyFromView, chestRight):0.000} m to the chest's right of the hips' ({LevelOf(RigDriver.ChestFromView - RigDriver.BodyFromView):0.000} m level), the drawn shoulders' middle moved {ShouldersBeside(c, rig) - rest:0.000} m beside the view from rest"
                )
            );
            yield return TcHeadTo(0f, 0f, 0.6f, turnHands: true);
            yield return TcSettle();
        }
        // The slope and the cliff after this run with the lean as set.
        leanBack();
        yield return Wait(0.5f);
    }

    /// <summary>C40: head and hands turned a degree under <c>BodyTurn.TwistLimit</c> and held, the chest twisted over
    /// hips that have not turned; a witness, then an eye shot looking down (C40-look-down) to see the neck and
    /// shoulders against the view. Then the same to the left (C40-left). Unjudged.</summary>
    IEnumerator TcTwistWitness()
    {
        foreach (bool left in BothHands)
        {
            string shot = left ? "C40-left" : "C40";
            yield return TcHeadTo(
                (left ? -1f : 1f) * (BodyTurn.TwistLimit - 1f),
                0f,
                0.6f,
                turnHands: true
            );
            yield return Wait(1f);
            TcLog(shot + " twisted to the limit");
            yield return Witness(shot + "-twisted-hips-unturned");
            yield return LookDownShot(shot + "-look-down");
            yield return TcHeadTo(0f, 0f, 0.6f, turnHands: true);
            yield return TcSettle();
        }
    }

    /// <summary><c>vr.45c-twist-lean</c> (#356): head and hands a degree under the twist limit, held until the body hold
    /// has spent some of its budget on the twist's standing lean (a turn's episode spends none for 3 s), then head and
    /// hands forward over 0.5 s, aimed at 0.08 m of debt (0.064 m read), held 1 s. The lean starts a budget of its own, so the spent one drops,
    /// and the mass centre stays within vr.45's inside-band 0.02 m.</summary>
    IEnumerator TcTwistLean(List<string> fails, List<string> notes)
    {
        const string key = "vr.45c-twist-lean";
        var driver = AvatarPoseDriver.Of(Character.localCharacter);
        if (driver == null)
            yield break;
        yield return TcHeadTo(BodyTurn.TwistLimit - 1f, 0f, 0.6f, turnHands: true);
        yield return WaitFor(() => driver.BodyHoldSpent >= 0.5f, 10f);
        float spent0 = driver.BodyHoldSpent;
        if (spent0 < 0.5f)
            notes.Add(
                F(
                    $"{key}: not judged, the twisted stand spent {spent0:0.00} m/s ({driver.BodyHoldWhy ?? "holding"})"
                )
            );
        else
        {
            float least = spent0;
            var home = tcHome;
            var hands = HandsNow();
            var ahead = tcLevel * Vector3.forward;
            var lean = ahead * HeadForDebt(0.08f - Vector3.Dot(RigDriver.LeanOffset, ahead));
            var w = StanceSampler.Open();
            float t0 = Now;
            while (Now - t0 < 1.5f)
            {
                var off = lean * Mathf.SmoothStep(0f, 1f, (Now - t0) / 0.5f);
                tcHome = home + off;
                TcHead(tcYaw, tcPitch);
                PlaceHands(hands, Vector3.zero, Quaternion.identity, off);
                yield return null;
                least = Mathf.Min(least, driver.BodyHoldSpent);
            }
            StanceSampler.Close(w);
            StanceJudges.Judge(
                key,
                least <= 0.5f * spent0 && w.RootMost <= 0.02f && w.Pushes == 0,
                F(
                    $"a lean forward over a held {AvatarPatches.BodyFacing.Twist:0.0} deg twist (debt now {Vector3.Dot(RigDriver.LeanOffset, ahead):0.000}): the body hold had spent {spent0:0.00} m/s on the stand and {least:0.00} at the lean's least, mass centre {w.RootMost:0.000} m, {w.Pushes} pushes"
                ),
                "half the stand's spend, 0.02 m, 0 pushes",
                fails,
                notes,
                w
            );
            tcHome = home;
            TcHead(tcYaw, tcPitch);
            PlaceHands(hands, Vector3.zero, Quaternion.identity, Vector3.zero);
        }
        yield return TcHeadTo(0f, 0f, 0.6f, turnHands: true);
        yield return TcSettle();
    }

    /// <summary><c>vr.45c-point-self</c> (one hand 0.25 m ahead of the chest, pointing back) and
    /// <c>vr.45c-hand-face</c> (the hand at the mouth: 0.12 m ahead of the eyes, 0.08 m under them), the other hand
    /// hanging, then the head turns 50 degrees (0.6 s, 0.5 s hold, back): a hand near the body counts for nothing, so
    /// the chest moves at most 3 degrees. Each hand in turn. C36, C37.</summary>
    IEnumerator TcNearBody(string key, bool face, List<string> fails, List<string> notes)
    {
        foreach (bool left in BothHands)
        {
            Vector3 at;
            Quaternion turn;
            if (face)
            {
                at = tcHome + tcLevel * new Vector3(left ? -0.03f : 0.03f, -0.08f, 0.12f);
                turn = HandLook(tcLevel * new Vector3(left ? 0.3f : -0.3f, 0f, -1f), Vector3.up);
            }
            else
            {
                at = TcAt(0f, 0.25f, 0.35f) + tcLevel * new Vector3(left ? -0.03f : 0.03f, 0f, 0f);
                turn = HandLook(tcLevel * Vector3.back, Vector3.up);
            }
            var pose = TcWith(HandsNow(), left, at, turn);
            pose = TcWith(pose, !left, TcHanging(!left), TcPointing(TcHanging(!left)));
            yield return TcHandsTo(pose, 0.5f);
            yield return Wait(0.3f);
            string where = F(
                $"{HandName(left)} {(face ? "at the mouth" : "pointing at the chest")}"
            );
            TcLog(where);
            tcWatch.Begin();
            yield return TcHeadTo(50f, 0f, 0.6f);
            yield return Wait(0.5f);
            if (left)
                yield return Witness(face ? "C37-hand-at-face" : "C36-point-self");
            yield return TcHeadTo(0f, 0f, 0.6f);
            StanceJudges.Judge(
                key,
                tcWatch.TMost <= 3f,
                F(
                    $"{where}, the other hanging, head 50: the chest moved {tcWatch.TMost:0.00} deg; {tcWatch.Slots()}"
                ),
                "3 deg",
                fails,
                notes
            );
            yield return TcHandsTo(tcRest, 0.5f);
            yield return Wait(0.5f);
        }
        yield return TcSettle();
    }

    /// <summary><c>vr.45c-crossed</c>: the hands extended and crossed (the left hand 0.15 m right of the middle, the
    /// right hand 0.15 m left of it, 0.50 m ahead of the neck, 0.30 m under the eyes), then head and hands turn 30
    /// degrees, held 1.5 s. The pair's facing is picked by the head, never by which hand is where: the chest stays
    /// within 90 degrees of the look, no step turns it more than 20, and it settles within 10 of the axis facing on
    /// the head's side. C39.</summary>
    IEnumerator TcCrossed(List<string> fails, List<string> notes)
    {
        var l = TcAt(0f, 0.5f, 0.3f) + tcLevel * new Vector3(0.15f, 0f, 0f);
        var r = TcAt(0f, 0.5f, 0.3f) + tcLevel * new Vector3(-0.15f, 0f, 0f);
        var fwd = tcLevel * Vector3.forward;
        yield return TcHandsTo((l, HandLook(fwd, Vector3.up), r, HandLook(fwd, Vector3.up)), 0.5f);
        yield return Wait(0.3f);
        TcLog("crossed");
        tcWatch.Begin();
        var w = StanceSampler.Open();
        yield return TcHeadTo(30f, 0f, 0.6f, turnHands: true);
        yield return Wait(1.5f);
        StanceSampler.Close(w);
        yield return Witness("C39-crossed");
        // The pair's facing from where the hands are: the perpendicular of their line on the look's side.
        var rig = VRRig.Instance;
        float rigYaw = rig.Origin.eulerAngles.y;
        var axis = Flat0(scriptRight.Position - scriptLeft.Position);
        float look = RigDriver.LookHeading(tcC, float.NaN);
        float facing = float.NaN;
        foreach (float side in new[] { 90f, -90f })
        {
            var p = Quaternion.Euler(0f, side, 0f) * axis;
            float h = Mathf.Atan2(p.x, p.z) * Mathf.Rad2Deg + rigYaw;
            if (Mathf.Abs(Mathf.DeltaAngle(h, look)) <= 90f)
                facing = h;
        }
        float off = Mathf.Abs(Mathf.DeltaAngle(TorsoWatch.T, facing));
        StanceJudges.Judge(
            "vr.45c-crossed",
            tcWatch.LookOffMost <= 90f && tcWatch.StepMost <= 20f && off <= 10f,
            F(
                $"crossed hands, head and hands 30: the chest at most {tcWatch.LookOffMost:0.0} deg off the look, at most {tcWatch.StepMost:0.0} deg in a step, {off:0.0} deg off the pair's facing at the end; {tcWatch.Slots()}"
            ),
            "90 deg, 20 deg, 10 deg",
            fails,
            notes,
            w
        );
        StanceJudges.I5("crossed hands, turn 30", w, fails, notes);
        yield return TcHeadTo(0f, 0f, 0.6f, turnHands: true);
        yield return TcHandsTo(tcRest, 0.5f);
        yield return TcSettle();
    }

    /// <summary><c>vr.45c-reach-side</c>: the other hand hanging, this hand out to its side at 80 degrees (0.55 m
    /// from the neck, 0.25 m under the eyes), the head level ahead, held 1.5 s. One extended hand pulls the chest to
    /// <c>TorsoAxis.ReachSlack</c> short of it: 45 ± 4 degrees toward it, the chest within 76 of the look and the hips
    /// within 41 of the chest. Each hand in turn. C41.</summary>
    IEnumerator TcReachSide(List<string> fails, List<string> notes)
    {
        foreach (bool left in BothHands)
        {
            string at = HandName(left) + " out to the side";
            tcWatch.Begin();
            var w = StanceSampler.Open();
            var pose = TcWith(
                HandsNow(),
                left,
                TcSide(left, 0.25f),
                TcPointing(TcSide(left, 0.25f))
            );
            pose = TcWith(pose, !left, TcHanging(!left), TcPointing(TcHanging(!left)));
            yield return TcHandsTo(pose, 0.5f);
            yield return Wait(1.5f);
            StanceSampler.Close(w);
            TcLog(at);
            if (left)
                yield return Witness("C41-reach-side");
            float toward = tcWatch.Toward(left);
            StanceJudges.Judge(
                "vr.45c-reach-side",
                Mathf.Abs(toward - 45f) <= 4f
                    && tcWatch.LookOffMost <= 76f
                    // The most through the reach, the feet trailing at their rate (28.9 and 37.2 deg read with the
                    // 25 degree limit), not the twist it rests at.
                    && tcWatch.TwistMost <= 41f,
                F(
                    $"{at}, held 1.5 s: the chest turned {toward:0.0} deg toward it, at most {tcWatch.LookOffMost:0.0} deg off the look and {tcWatch.TwistMost:0.0} deg off the hips; {tcWatch.Slots()}"
                ),
                "45 ± 4 deg, 76 deg, 41 deg",
                fails,
                notes,
                w
            );
            StanceJudges.I5(at, w, fails, notes);
            yield return TcHandsTo(tcRest, 0.5f);
            yield return Wait(0.5f);
        }
        yield return TcSettle();
    }

    /// <summary><c>vr.45c-arms-out</c> (#387): both arms held straight out, the hands 0.65 m to the sides and 0.05 m behind
    /// the neck, the head level ahead, held 1.5 s. Their line is turned 3 degrees off the chest, once each way: the
    /// chest ends within 10 degrees of it. Before the fix the hand the chest leant to pulled it on, about 55 degrees.
    /// </summary>
    IEnumerator TcArmsOut(List<string> fails, List<string> notes)
    {
        foreach (float turn in new[] { 3f, -3f })
        {
            string at = F($"arms straight out, {turn:0} deg off the chest");
            Vector3 Out(float side)
            {
                var p =
                    TcNeck
                    + tcLevel
                        * (Quaternion.Euler(0f, turn, 0f) * new Vector3(side * 0.65f, 0f, -0.05f));
                p.y = tcHome.y - 0.2f;
                return p;
            }
            tcWatch.Begin();
            var w = StanceSampler.Open();
            yield return TcHandsTo(
                (Out(-1f), TcPointing(Out(-1f)), Out(1f), TcPointing(Out(1f))),
                0.5f
            );
            yield return Wait(1.5f);
            StanceSampler.Close(w);
            TcLog(at);
            float turned = tcWatch.Toward(false);
            StanceJudges.Judge(
                "vr.45c-arms-out",
                Mathf.Abs(turned - turn) <= 10f,
                F(
                    $"{at}, held 1.5 s: the chest turned {turned:0.0} deg, at most {tcWatch.TMost:0.0}; {tcWatch.Slots()}"
                ),
                F($"{turn:0} ± 10 deg"),
                fails,
                notes,
                w
            );
            yield return TcHandsTo(tcRest, 0.5f);
            yield return Wait(0.5f);
        }
        yield return TcSettle();
    }

    /// <summary>World metres (level) the drawn chest may swing in <c>vr.45c-slots-32</c>: what the
    /// lean leaves of the twist under its 12 degree cap. A body under the head leaves 0.034 m at world scale 0.97 and
    /// 0.039 m at 1.10 (the player's neck sits nearer the eyes in the world there, so the chest's lever is longer);
    /// every centimetre the body stands off the head takes about another from the cap (#318: 0.048-0.058 m).</summary>
    const float ChestSwingMost = 0.045f;

    /// <summary>The twist (deg) vr.45c clears before its hips-sensitive cases: near none, since glance 100 already takes
    /// the chest to the twist limit.</summary>
    const float TorsoStartTwist = 0.1f;

    /// <summary>How far the drawn chest's neck stands off the hips' one now (world, level).</summary>
    static Vector3 ChestOffHips() => RigDriver.ChestFromView - RigDriver.BodyFromView;

    /// <summary><c>vr.45c-slots-32</c> (the unlocked slot hold): the other hand hanging, the head pitches to 32 degrees
    /// (0.4 s) with its yaw kept: under the lock's entry, and past <c>BodyYaw.LookDownPitch</c>. Then this hand sweeps
    /// out to its side at 80 degrees (0.5 s) and holds 1 s. The chest turns at least 15 degrees with it, unlocked,
    /// while the slots hold on master's rule: their yaw changes at most 1 degree, and each anchor stays within 0.02 m
    /// level (real) of where it was at the end of the pitch, in both layouts: they hang from the tracked neck (#441). The
    /// drawn chest (<c>RigDriver.ChestFromView</c>) swings at most <see cref="ChestSwingMost"/>, which judges the lean
    /// (#318). The body offset's change is printed beside it. No hand is in a slot at the end of
    /// the pitch or through the sweep and hold, so nothing freezes the chest. The head nods on the product's own neck
    /// (<c>HeadNeck.Offset</c>): the script's sits 0.05 m higher, so its 32 degrees carried the head 0.028 m off the body,
    /// which spent the lean's cap and read as chest swing (#318). Each hand in turn; SKIP without body slots.</summary>
    IEnumerator TcSlots32(List<string> fails, List<string> notes)
    {
        var inv = BodyInventory.Instance;
        if (!inv.Valid)
        {
            notes.Add("vr.45c-slots-32: skipped, body slots off");
            yield break;
        }
        foreach (bool left in BothHands)
        {
            string at = HandName(left) + " out at a 32 degree look";
            yield return TcHandTo(!left, TcHanging(!left), 0.4f);
            tcOnNeck = -HeadNeck.Offset.U();
            tcWatch.Begin();
            yield return TcHeadTo(0f, 32f, 0.4f);
            int lockedPitch = tcWatch.LockedSteps;
            bool clear = !inv.HandInSlot(!left) && !inv.HandInSlot(left);
            float yaw0 = inv.SlotYaw;
            var chest0 = ChestOffHips();
            var view0 = RigDriver.BodyFromView;
            // #318: each slot's own move, and the lean's terms at both reads.
            var slots0 = new Vector3[inv.Count];
            for (int i = 0; i < slots0.Length; i++)
                slots0[i] = inv.Anchor(i);
            var tcDriver = AvatarPoseDriver.Of(tcC);
            string lean0 = SlotsLeanNote(tcDriver);
            tcWatch.Begin();
            yield return TcHandTo(left, TcSide(left, 0.25f), 0.5f);
            yield return Wait(1f);
            TcLog(at);
            float toward = tcWatch.Toward(left);
            float yawMoved = Mathf.Abs(Mathf.DeltaAngle(yaw0, inv.SlotYaw));
            var chestSwing = ChestOffHips() - chest0;
            float viewMoved = LevelOf(RigDriver.BodyFromView - view0);
            var slotMoves = new string[Mathf.Min(slots0.Length, inv.Count)];
            float slotOff = 0f;
            for (int i = 0; i < slotMoves.Length; i++)
            {
                var move = inv.Anchor(i) - slots0[i];
                slotMoves[i] = F($"{LevelOf(move):0.000}");
                slotOff = Mathf.Max(slotOff, LevelOf(move));
            }
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] vr.45c-slots-32 {at}: each slot moved [{string.Join(" ", slotMoves)}] m level; at the end of the pitch {lean0}; at the end of the hold {SlotsLeanNote(tcDriver)}"
                )
            );
            StanceJudges.Judge(
                "vr.45c-slots-32",
                lockedPitch == 0
                    && clear
                    && tcWatch.LockedSteps == 0
                    && tcWatch.InSlot == 0
                    && toward >= 15f
                    && yawMoved <= 1f
                    && slotOff <= 0.02f
                    && LevelOf(chestSwing) <= ChestSwingMost,
                F(
                    $"{at}: the chest turned {toward:0.0} deg toward it, the slots' yaw {yawMoved:0.00} deg, the worst anchor {slotOff:0.000} m level off where it was, the chest's swing {LevelOf(chestSwing):0.000} m (world) (the body offset {viewMoved:0.000} m); {(clear ? "no hand in a slot" : "a hand in a slot")} at the end of the pitch ({lockedPitch} locked steps there), through the sweep and hold {tcWatch.Lock()}; {LookDownReadout()}"
                ),
                F(
                    $"15 deg, 1 deg, 0.02 m, a chest swing of {ChestSwingMost:0.000} m, never locked, no hand in a slot"
                ),
                fails,
                notes
            );
            yield return TcHeadTo(0f, 0f, 0.4f);
            tcOnNeck = EyeOnNeck;
            yield return TcHandsTo(tcRest, 0.5f);
            yield return Wait(0.5f);
        }
        yield return TcSettle();
    }

    /// <summary><c>vr.45c-pack-60</c> and <c>vr.45c-pack-120</c>: head and hands turn by
    /// <paramref name="degrees"/>; once the chest has settled (within 0.5 degrees over 10 steps) and the slots' yaw has
    /// followed it within 1 degree, each hand in turn reaches over its own shoulder to its back anchor while the
    /// other stays at the rest pose. The hand must enter the slot; while it is in, the chest changes at most 1 degree
    /// and the anchor moves at most 0.02 m (the freeze). SKIP with BackpackOverShoulder off. C38 at 120.</summary>
    IEnumerator TcPack(float degrees, List<string> fails, List<string> notes)
    {
        string key = F($"vr.45c-pack-{degrees:0}");
        var inv = BodyInventory.Instance;
        if (!inv.Valid || !InventoryConfig.Instance.BackpackOverShoulder || ShoulderSlot(true) < 0)
        {
            notes.Add(key + ": skipped, body slots or BackpackOverShoulder off");
            yield break;
        }
        var rig = VRRig.Instance;
        yield return TcHeadTo(degrees, 0f, 0.6f, turnHands: true);
        // Settled: the chest still for 10 steps and the slots on it (they follow at 180 deg/s).
        var tick = new WaitForFixedUpdate();
        float tRef = TorsoWatch.T;
        int still = 0;
        float t0 = Now;
        bool settled = false;
        while (Now - t0 < 3f)
        {
            yield return tick;
            float t = TorsoWatch.T;
            if (Mathf.Abs(Mathf.DeltaAngle(tRef, t)) <= 0.5f)
                still++;
            else
            {
                tRef = t;
                still = 0;
            }
            float slotOff = Mathf.Abs(Mathf.DeltaAngle(inv.SlotYaw, t - rig.Origin.eulerAngles.y));
            if (still >= 10 && slotOff <= 1f)
            {
                settled = true;
                break;
            }
        }
        if (!settled)
            notes.Add(key + ": the chest or the slots had not settled 3 s after the turn");
        var rest = TcRestAt(degrees);
        foreach (bool left in BothHands)
        {
            string at = F($"{HandName(left)} over its shoulder at {degrees:0}");
            int slot = ShoulderSlot(left);
            var target = inv.Anchor(slot);
            yield return TcHandsTo(
                TcWith(rest, left, target, HandLook(tcLevel * Vector3.back, Vector3.up)),
                0.5f
            );
            yield return WaitFor(() => inv.HandInSlot(left), 0.5f);
            bool entered = inv.HandInSlot(left);
            tcWatch.Begin();
            var anchor0 = inv.Anchor(slot);
            float anchorMost = 0f;
            float inFor = 0f;
            float h0 = Now;
            while (entered && inv.HandInSlot(left) && Now - h0 < 1f)
            {
                anchorMost = Mathf.Max(anchorMost, LevelOf(inv.Anchor(slot) - anchor0));
                inFor = Now - h0;
                yield return null;
            }
            float tMoved = tcWatch.TMost;
            TcLog(at);
            if (left && degrees >= 120f)
                yield return Witness("C38-pack-reach-120");
            StanceJudges.Judge(
                key,
                entered && tMoved <= 1f && anchorMost <= 0.02f,
                F(
                    $"{at}: {(entered ? F($"in the slot for {inFor:0.00} s") : "never in the slot")}, the chest moved {tMoved:0.00} deg and the anchor {anchorMost:0.000} m; {tcWatch.Slots()}"
                ),
                "in the slot, 1 deg, 0.02 m",
                fails,
                notes
            );
            yield return TcHandsTo(rest, 0.5f);
            yield return Wait(0.3f);
        }
        yield return TcHeadTo(0f, 0f, 0.6f, turnHands: true);
        yield return TcSettle();
    }

    /// <summary>The look-down sweep: this hand down past the front of its hip, out to its side under the belt
    /// slots, and up to 80 degrees out, 0.55 m from the neck and <paramref name="under"/> m under the eyes, over
    /// 0.5 s.</summary>
    IEnumerator TcSweep(bool left, float under)
    {
        yield return TcHandTo(left, TcAt(left ? -20f : 20f, 0.32f, 0.9f), 0.2f);
        yield return TcHandTo(left, TcSide(left, 0.9f), 0.15f);
        yield return TcHandTo(left, TcSide(left, under), 0.15f);
    }

    /// <summary><c>vr.45c-look-belt</c> (the user's case): hands at the rest pose, the head pitches to 40 degrees
    /// (0.4 s) and the lock is on by the end of it. Then this hand sweeps down past the front of the hip and out to
    /// its side, 0.60 m under the eyes, and holds 1 s: the chest changes at most 1 degree from the lock to the end of
    /// the hold. Then the head comes up to 20 (0.3 s): the lock ends with <c>head up</c>, and within 1.5 s the chest
    /// turns at least 15 degrees toward the hand (the pair axis with the other at the carry pose). Each hand in
    /// turn. C42.</summary>
    IEnumerator TcLookBelt(List<string> fails, List<string> notes)
    {
        foreach (bool left in BothHands)
        {
            string at = HandName(left) + " out under a 40 degree look";
            tcWatch.Begin();
            yield return TcHeadTo(0f, 40f, 0.4f);
            yield return WaitFor(() => AvatarPatches.BodyFacing.LookDownLocked, RampGrace);
            bool locked = AvatarPatches.BodyFacing.LookDownLocked;
            string why = AvatarPatches.BodyFacing.LookDownWhy;
            string readout = LookDownReadout();
            tcWatch.Begin();
            yield return TcSweep(left, 0.6f);
            yield return Wait(1f);
            if (left)
                yield return Witness("C42-look-belt-hand-out");
            TcLog(at);
            float held = tcWatch.TMost;
            string span = tcWatch.Lock();
            // The sweep passes close to the side slot of the belt; brushing it for a few steps holds nothing still.
            bool clean =
                tcWatch.LockedSteps == tcWatch.Steps
                && tcWatch.Pushing == 0
                && tcWatch.InSlot * 10 <= tcWatch.Steps;
            tcWatch.Begin();
            yield return TcHeadTo(0f, 20f, 0.3f);
            yield return WaitFor(() => tcWatch.Toward(left) >= 15f, 1.5f);
            float toward = tcWatch.Toward(left);
            StanceJudges.Judge(
                "vr.45c-look-belt",
                locked
                    && why == null
                    && clean
                    && held <= 1f
                    && string.Equals(
                        tcWatch.OffWhy,
                        LookDownLock.HeadUp,
                        System.StringComparison.Ordinal
                    )
                    && toward >= 15f,
                F(
                    $"{at}: {(locked ? "locked" : "not locked (" + why + ")")} at the end of the pitch ({readout}); through the sweep and hold {span}, the chest moved {held:0.00} deg; head up to 20: off with '{tcWatch.OffWhy}', the chest turned {toward:0.0} deg toward the hand"
                ),
                "locked, 1 deg, no push or slot, off with 'head up', 15 deg",
                fails,
                notes
            );
            yield return TcHeadTo(0f, 0f, 0.3f);
            yield return TcHandsTo(tcRest, 0.5f);
            yield return Wait(0.5f);
        }
        yield return TcSettle();
    }

    /// <summary><c>vr.45c-look-deep</c>: hands hanging, the head pitches to 75 degrees (0.4 s): locked by its end. The
    /// look's own step back (1-2 pushes, <see cref="StanceSettle"/>) lapses the lock for each push; after it the lock
    /// is on again. Each hand then sweeps out and holds 1 s with the chest within 1 degree and no stance push from the
    /// settle on. The lock changes during the settle are printed.</summary>
    IEnumerator TcLookDeep(List<string> fails, List<string> notes)
    {
        yield return TcBothHanging(0.5f);
        tcWatch.Begin();
        yield return TcHeadTo(0f, 75f, 0.4f);
        yield return WaitFor(() => AvatarPatches.BodyFacing.LookDownLocked, RampGrace);
        bool locked = AvatarPatches.BodyFacing.LookDownLocked;
        string why = AvatarPatches.BodyFacing.LookDownWhy;
        string readout = LookDownReadout();
        tcWatch.Begin();
        yield return StanceSettle();
        int settleChanges = tcWatch.Changes;
        int settlePushing = tcWatch.Pushing;
        bool rearmed = AvatarPatches.BodyFacing.LookDownLocked;
        tcWatch.Begin();
        foreach (bool left in BothHands)
        {
            yield return TcSweep(left, 0.6f);
            yield return Wait(1f);
            yield return TcHandTo(left, TcHanging(left), 0.4f);
        }
        TcLog("look deep");
        StanceJudges.Judge(
            "vr.45c-look-deep",
            locked
                && why == null
                && !stanceTimedOut
                && rearmed
                && tcWatch.LockedSteps == tcWatch.Steps
                && tcWatch.Pushing == 0
                && tcWatch.InSlot == 0
                && tcWatch.TMost <= 1f,
            F(
                $"head 75: {(locked ? "locked" : "not locked (" + why + ")")} at the end of the pitch ({readout}); the settle {(stanceTimedOut ? "timed out" : "ended")} with {settleChanges} lock changes over {settlePushing} push steps, {(rearmed ? "locked again" : "not locked (" + AvatarPatches.BodyFacing.LookDownWhy + ")")}; through both sweeps {tcWatch.Lock()}, the chest moved {tcWatch.TMost:0.00} deg"
            ),
            "locked, re-armed, 1 deg, no push or slot",
            fails,
            notes
        );
        yield return TcHeadTo(0f, 0f, 0.4f);
        yield return StanceSettle();
        yield return TcHandsTo(tcRest, 0.5f);
        yield return TcSettle();
    }

    /// <summary><c>vr.45c-look-ahead</c>: hands at the rest pose, the head pitch 30 degrees (the ground far ahead):
    /// never locked, the lock refusing with <c>pitch</c> on every step, and each hand's sweep out to its side (0.25 m
    /// under the eyes) turns the chest at least 15 degrees toward it.</summary>
    IEnumerator TcLookAhead(List<string> fails, List<string> notes)
    {
        yield return TcHeadTo(0f, 30f, 0.3f);
        foreach (bool left in BothHands)
        {
            string at = HandName(left) + " out under a 30 degree look";
            tcWatch.Begin(LookDownLock.Pitch);
            yield return TcHandTo(left, TcSide(left, 0.25f), 0.5f);
            yield return Wait(1f);
            TcLog(at);
            float toward = tcWatch.Toward(left);
            StanceJudges.Judge(
                "vr.45c-look-ahead",
                tcWatch.LockedSteps == 0
                    && tcWatch.Wrong == 0
                    && tcWatch.Judged > 0
                    && toward >= 15f,
                F(
                    $"{at}: {tcWatch.Lock()}; the chest turned {toward:0.0} deg toward the hand; {LookDownReadout()}"
                ),
                "never locked, 'pitch', 15 deg",
                fails,
                notes
            );
            yield return TcHandsTo(tcRest, 0.5f);
            yield return Wait(0.5f);
        }
        yield return TcHeadTo(0f, 0f, 0.3f);
        yield return TcSettle();
    }

    /// <summary><c>vr.45c-look-turn</c>: the rest pose, the head pitches to 40 (locked), then head and hands turn
    /// 120 degrees together about the neck over 0.8 s with the pitch kept. The lock holds through it, so the axis is off
    /// and the neck drags the chest: at the end of a 1 s hold the look leads it by 75 ± 3 degrees and the hips are
    /// within 41 of it. The pitch back to 0 (0.4 s) ends the lock with <c>head up</c>, and within 1.5 s the chest is
    /// within 6 degrees of the look (the pair axis). C43.</summary>
    IEnumerator TcLookTurn(List<string> fails, List<string> notes)
    {
        yield return TcHeadTo(0f, 40f, 0.4f);
        yield return WaitFor(() => AvatarPatches.BodyFacing.LookDownLocked, RampGrace);
        bool locked = AvatarPatches.BodyFacing.LookDownLocked;
        string why = AvatarPatches.BodyFacing.LookDownWhy;
        string readout = LookDownReadout();
        tcWatch.Begin();
        yield return TcHeadTo(120f, 40f, 0.8f, turnHands: true);
        yield return Wait(1f);
        TcLog("look turn");
        yield return Witness("C43-look-turn-chest-at-neck-limit");
        float lead = Mathf.Abs(
            Mathf.DeltaAngle(TorsoWatch.T, RigDriver.LookHeading(tcC, float.NaN))
        );
        float twist = Mathf.Abs(AvatarPatches.BodyFacing.Twist);
        string span = tcWatch.Lock();
        bool clean =
            tcWatch.LockedSteps == tcWatch.Steps && tcWatch.Pushing == 0 && tcWatch.InSlot == 0;
        tcWatch.Begin();
        yield return TcHeadTo(120f, 0f, 0.4f);
        yield return WaitFor(
            () =>
                Mathf.Abs(Mathf.DeltaAngle(TorsoWatch.T, RigDriver.LookHeading(tcC, float.NaN)))
                <= 6f,
            1.5f
        );
        float back = Mathf.Abs(
            Mathf.DeltaAngle(TorsoWatch.T, RigDriver.LookHeading(tcC, float.NaN))
        );
        StanceJudges.Judge(
            "vr.45c-look-turn",
            locked
                && why == null
                && clean
                && Mathf.Abs(lead - BodyTurn.NeckLimit) <= 3f
                && twist <= BodyTurn.TwistLimit + 1f
                && string.Equals(
                    tcWatch.OffWhy,
                    LookDownLock.HeadUp,
                    System.StringComparison.Ordinal
                )
                && back <= 6f,
            F(
                $"head 40 ({(locked ? "locked" : "not locked (" + why + ")")}, {readout}), head and hands 120: {span}; after the hold the look leads the chest by {lead:0.0} deg, the hips {twist:0.0} deg off it; head up: off with '{tcWatch.OffWhy}', the chest {back:0.0} deg off the look"
            ),
            F(
                $"locked, {BodyTurn.NeckLimit:0} ± 3 deg, {BodyTurn.TwistLimit + 1f:0} deg, off with 'head up', 6 deg"
            ),
            fails,
            notes
        );
        yield return TcHeadTo(0f, 0f, 0.8f, turnHands: true);
        yield return TcSettle();
    }

    /// <summary><c>vr.45c-aim-down</c>, once with each hand: the RopeShooter given into the left hand
    /// (<paramref name="hold"/>) or the right, the other hand at the rest pose, the head pitched 40 degrees at the
    /// ground ahead and the holding hand aimed at a ground point 1.0 m ahead of the feet (closer until the aim reads at
    /// least 35 degrees down). (a) A finger on the trigger from before the pitch: never locked, the
    /// lock refusing with <c>aiming</c> on every step of the hold. (b) The finger lifted: locked within 0.1 s (a
    /// carry). (c) The finger back: off with <c>aiming</c> within 3 steps. SKIP without the item.</summary>
    IEnumerator TcAimDown(bool hold, List<string> fails, List<string> notes)
    {
        var shooter = FindItem(SandboxActions.Items, "RopeShooter");
        if (shooter == null)
        {
            notes.Add("vr.45c-aim-down: skipped, no RopeShooter item");
            yield break;
        }
        yield return DropHeld();
        yield return GiveAndHold(shooter, hold);
        if (stepOk && LocalHold.ItemInLeftHand != hold)
            Fail(F($"staging: the RopeShooter went to the other hand, not the {HandName(hold)}"));
        if (!stepOk)
            yield break;
        var rig = VRRig.Instance;
        var c = tcC;
        float ahead = 1f;
        Vector3 Ground()
        {
            var f = Flat(rig.Origin.TransformDirection(tcLevel * Vector3.forward));
            return Feet(c) + f * ahead;
        }
        bool aiming = true;
        OnRestore(() => aiming = false);
        IEnumerator KeepAim()
        {
            while (aiming)
            {
                AimHand(rig, hold, Ground());
                yield return null;
            }
        }
        yield return TcHandsTo(tcRest, 0.3f);
        StartCoroutine(KeepAim());
        Script(hold).TriggerTouch = true;
        tcWatch.Begin();
        yield return TcHeadTo(0f, 40f, 0.4f);
        yield return WaitFor(() => LookDownSense.AimPitch >= LookDownLock.EnterPitch, RampGrace);
        // A point moved closer is a new start: the never-locked span counts from the aim that reads 35 or more.
        while (!(LookDownSense.AimPitch >= LookDownLock.EnterPitch) && ahead > 0.35f)
        {
            ahead -= 0.2f;
            yield return Wait(0.15f);
        }
        float aimPitch = LookDownSense.AimPitch;
        if (!(aimPitch >= LookDownLock.EnterPitch))
        {
            aiming = false;
            Script(hold).TriggerTouch = false;
            notes.Add(
                F(
                    $"vr.45c-aim-down: skipped, the aim read {aimPitch:0.0} deg down at a point {ahead:0.00} m ahead of the feet (needs {LookDownLock.EnterPitch:0})"
                )
            );
            yield return TcHeadTo(0f, 0f, 0.4f);
            yield return DropHeld();
            yield break;
        }
        int lockedPitch = ahead < 1f ? 0 : tcWatch.LockedSteps;
        tcWatch.Begin(LookDownLock.Aiming);
        yield return Wait(0.5f);
        tcWatch.Want = null;
        string a = tcWatch.Lock();
        bool aOk =
            lockedPitch == 0
            && tcWatch.LockedSteps == 0
            && tcWatch.Wrong == 0
            && tcWatch.Judged > 0;
        var tick = new WaitForFixedUpdate();
        tcWatch.Begin();
        Script(hold).TriggerTouch = false;
        // The finger reaches the input on the next frame; the lock's 0.1 s runs from there.
        yield return null;
        float t0 = Time.time;
        while (!AvatarPatches.BodyFacing.LookDownLocked && Time.time - t0 < 0.1f)
            yield return tick;
        bool bOk = AvatarPatches.BodyFacing.LookDownLocked;
        float bAt = Time.time - t0;
        string readout = LookDownReadout();
        yield return Wait(0.3f);
        bool bClean = tcWatch.Pushing == 0 && tcWatch.InSlot == 0;
        tcWatch.Begin();
        Script(hold).TriggerTouch = true;
        yield return null;
        int steps = 0;
        while (AvatarPatches.BodyFacing.LookDownLocked && steps < 3)
        {
            yield return tick;
            steps++;
        }
        bool cOk =
            !AvatarPatches.BodyFacing.LookDownLocked
            && string.Equals(tcWatch.OffWhy, LookDownLock.Aiming, System.StringComparison.Ordinal);
        StanceJudges.Judge(
            "vr.45c-aim-down",
            aOk && bOk && bClean && cOk,
            F(
                $"{HandName(hold)} aiming the RopeShooter {aimPitch:0.0} deg down at {ahead:0.00} m ahead, head 40: (a) finger on: {a}; (b) finger off: {(bOk ? F($"locked after {bAt:0.00} s") : "not locked (" + AvatarPatches.BodyFacing.LookDownWhy + ")")} ({readout}); (c) finger on again: {(cOk ? F($"off with '{tcWatch.OffWhy}' after {steps} steps") : F($"still locked or off with '{tcWatch.OffWhy}' after {steps} steps"))}; {tcWatch.Slots()}"
            ),
            "never locked with 'aiming', locked within 0.1 s, off with 'aiming' within 3 steps",
            fails,
            notes
        );
        Script(hold).TriggerTouch = false;
        aiming = false;
        yield return TcHeadTo(0f, 0f, 0.4f);
        // Off the feet before the drop: from the aim the shooter fell onto the scout's own foot, which let go of the body
        // and the view hold, and the view slid the held 0.05 m back (I1 0.0031 m in a frame).
        yield return TcHandsTo(tcRest, 0.3f);
        yield return DropHeld();
        yield return TcSettle();
    }

    /// <summary>Stands the body at <paramref name="feet"/>, the rig turned so the head looks along
    /// <paramref name="facing"/>, and takes the case frame there (vr.307's order: release, warp, turn, recenter).</summary>
    IEnumerator TcStandAt(Vector3 feet, Vector3 facing)
    {
        var rig = VRRig.Instance;
        ReleaseHead();
        yield return WarpStand(tcC, feet);
        rig.RotateYaw(Vector3.SignedAngle(Flat(rig.Head.forward), facing, Vector3.up));
        yield return Wait(0.8f);
        yield return RecenterHead(rig);
        TorsoHome(rig);
        yield return Wait(0.3f);
    }

    /// <summary><c>vr.45c-slope</c>: a 30 degree slab (<see cref="TestSlope"/>), standing at its middle facing downhill,
    /// hands hanging. (a) Pitch 45 down the slope (0.4 s): not locked, <c>ground far ahead</c>, the drop read against
    /// the slope's plane at most 0.5 m. (b) Pitch 70 (0.4 s): locked by the end of the move, before the walk's delay;
    /// then the settle. (c) Head level, then a 1.5 s stick push downhill started before a pitch to 70: <c>not
    /// free</c> on every step of the push, never locked. SKIP when the slab cannot stand.</summary>
    IEnumerator TcSlope(Vector3 start, List<string> fails, List<string> notes)
    {
        var rig = VRRig.Instance;
        var ahead = Flat(rig.Origin.TransformDirection(tcLevel * Vector3.forward));
        if (!TestSlope(Feet(tcC), ahead, 30f, out var slope))
        {
            notes.Add("vr.45c-slope: skipped, something lies on the 30 degree test slab");
            RemoveTestSlab();
            yield break;
        }
        yield return TcStandAt(slope.point, -ahead);
        yield return TcBothHanging(0.4f);
        yield return Wait(0.5f);
        TcLog("on the slope");
        // (a)
        tcWatch.Begin();
        yield return TcHeadTo(0f, 45f, 0.4f);
        yield return WaitFor(
            () =>
                AvatarPatches.BodyFacing.LookDownLocked
                || string.Equals(
                    AvatarPatches.BodyFacing.LookDownWhy,
                    LookDownLock.Far,
                    System.StringComparison.Ordinal
                ),
            RampGrace
        );
        int lockedA = tcWatch.LockedSteps;
        tcWatch.Want = LookDownLock.Far;
        yield return Wait(0.3f);
        tcWatch.Want = null;
        float dropA = AvatarPatches.BodyFacing.LookDownDrop;
        StanceJudges.Judge(
            "vr.45c-slope",
            lockedA == 0
                && tcWatch.LockedSteps == 0
                && tcWatch.Wrong == 0
                && tcWatch.Judged > 0
                && dropA <= LookDownLock.CliffDrop,
            F($"(a) downhill, head 45: {tcWatch.Lock()}; {LookDownReadout()}"),
            F($"never locked, '{LookDownLock.Far}', drop {LookDownLock.CliffDrop:0.0} m"),
            fails,
            notes
        );
        // (b)
        tcWatch.Begin();
        yield return TcHeadTo(0f, 70f, 0.4f);
        yield return WaitFor(() => AvatarPatches.BodyFacing.LookDownLocked, RampGrace);
        bool lockedB = AvatarPatches.BodyFacing.LookDownLocked;
        string whyB = AvatarPatches.BodyFacing.LookDownWhy;
        StanceJudges.Judge(
            "vr.45c-slope",
            lockedB && tcWatch.Pushing == 0,
            F(
                $"(b) downhill, head 70: {(lockedB ? "locked" : "not locked (" + whyB + ")")} at the end of the pitch, {tcWatch.Pushing} push steps; {tcWatch.Slots()}; {LookDownReadout()}"
            ),
            "locked before any push",
            fails,
            notes
        );
        yield return StanceSettle();
        // (c)
        yield return TcHeadTo(0f, 0f, 0.4f);
        yield return StanceSettle();
        var tick = new WaitForFixedUpdate();
        tcWatch.Begin();
        LocomotionInput.TestPush(new Vector2(0f, 1f), 1.5f);
        float pushUntil = Time.time + 1.5f;
        // The push reaches the game's input on the next update: judge from the step after.
        yield return null;
        yield return tick;
        yield return tick;
        tcWatch.Want = LookDownLock.NotFree;
        yield return TcHeadTo(0f, 70f, 0.4f);
        while (Time.time < pushUntil - 0.05f)
            yield return tick;
        tcWatch.Want = null;
        StanceJudges.Judge(
            "vr.45c-slope",
            tcWatch.LockedSteps == 0 && tcWatch.Wrong == 0 && tcWatch.Judged > 0,
            F($"(c) a stick push downhill under a 70 degree look: {tcWatch.Lock()}"),
            F($"never locked, '{LookDownLock.NotFree}'"),
            fails,
            notes
        );
        yield return TcHeadTo(0f, 0f, 0.4f);
        yield return StanceSettle();
        RemoveTestSlab();
        yield return TcStandAt(start, ahead);
        yield return TcSettle();
    }

    /// <summary>The look-down lock's arming ray (LookDownSense.cs:68-98: the eyes, <c>terrainMapMask</c>, the drop
    /// along the ground normal) cast from the scripted eyes pitched 35-65 degrees down the case's heading, as the
    /// case's pitches will. False when one meets ground near the feet (within <see cref="LookDownLock.GroundReach"/>
    /// and at most <see cref="LookDownLock.CliffDrop"/> down), which would lock where the case needs a drop;
    /// <paramref name="seen"/> names the collider the last ray met, with its distance and drop.</summary>
    bool TcCliffClear(out string seen)
    {
        var rig = VRRig.Instance;
        var d = tcC.data;
        var pivot = tcHome - tcLevel * EyeOnNeck;
        seen = "nothing";
        foreach (float pitch in new[] { LookDownLock.EnterPitch, 45f, 55f, 65f })
        {
            var q = tcLevel * Quaternion.Euler(pitch, 0f, 0f);
            // The eyes and look as TcHead puts them, carried from the scripted eyes at home into the world.
            var eye =
                rig.Head.position + rig.Origin.TransformVector(pivot + q * EyeOnNeck - tcHome);
            if (
                !Physics.Raycast(
                    eye,
                    rig.Origin.TransformDirection(q * Vector3.forward),
                    out var hit,
                    LookDownLock.RayLength,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                )
            )
                continue;
            var level = hit.point - eye;
            level.y = 0f;
            float drop = Vector3.Dot(d.groundPos - hit.point, d.groundNormal.normalized);
            seen = F(
                $"{(hit.collider != null ? hit.collider.name : "?")} {level.magnitude:0.00} m out and {drop:0.00} m down at {pitch:0}"
            );
            if (level.magnitude <= LookDownLock.GroundReach && drop <= LookDownLock.CliffDrop)
                return false;
        }
        return true;
    }

    /// <summary><c>vr.45c-cliff</c>: at an edge as vr.307 stands (a map edge, else a 3 m test ledge; the feet
    /// <see cref="EdgeBack"/> short of it, facing out), hands hanging, the head pitched 45 and then 65 degrees, 0.5 s
    /// each: never locked, the lock refusing with <c>no ground near the feet</c> on every step of each hold (<c>not
    /// free</c> on a push's steps). <c>vr.45c-cliff-75</c> (records): the same at 75 degrees for 0.5 s, whether it
    /// locked ("on the ledge top" with a drop of 0.5 m or less) and the readings. Each stand is checked first with the
    /// lock's own head ray (<see cref="TcCliffClear"/>): ground near the feet past the edge (rig run 1: the beach rising
    /// behind the 1.7 m ledge, 2.35 m out and 0.24 m down) is no cliff, so the 3 m ledge is tried in each heading of
    /// <see cref="SlopeTurns"/>, and the key SKIPs when none is clear. Warps back after.</summary>
    IEnumerator TcCliff(Vector3 start, List<string> fails, List<string> notes)
    {
        var rig = VRRig.Instance;
        var back = Flat(rig.Origin.TransformDirection(tcLevel * Vector3.forward));
        var feet = Feet(tcC);
        string where = null;
        string seen = null;
        bool clear = false;
        GameObject ledge = null;
        if (FindEdge(tcC, out var edgeStand, out var edgeOut))
        {
            where = "an edge of the map";
            yield return TcStandAt(edgeStand, edgeOut);
            clear = TcCliffClear(out seen);
            Plugin.Log.LogInfo(
                "[selftest] vr.45c-cliff at " + where + ": the head ray met " + seen
            );
        }
        foreach (float turn in SlopeTurns)
        {
            if (clear)
                break;
            ledge = TestLedge(
                feet,
                Quaternion.Euler(0f, turn, 0f) * back,
                3f,
                out var stand,
                out var outward
            );
            where = F($"the 3 m test ledge turned {turn:0} deg");
            yield return TcStandAt(stand, outward);
            clear = TcCliffClear(out seen);
            Plugin.Log.LogInfo(
                "[selftest] vr.45c-cliff at " + where + ": the head ray met " + seen
            );
            if (!clear)
                UnityEngine.Object.DestroyImmediate(ledge);
        }
        if (!clear)
        {
            notes.Add(
                "vr.45c-cliff and vr.45c-cliff-75: skipped, no stand without ground near the feet past the edge (last: "
                    + where
                    + ", the head ray met "
                    + seen
                    + ")"
            );
            yield return TcStandAt(start, back);
            yield return TcSettle();
            yield break;
        }
        yield return TcBothHanging(0.4f);
        yield return Wait(0.5f);
        TcLog("at " + where);
        tcWatch.Begin();
        bool ok = true;
        string first = null;
        var holds = new List<string>();
        foreach (float pitch in new[] { 45f, 65f })
        {
            yield return TcHeadTo(0f, pitch, 0.3f);
            yield return WaitFor(
                () =>
                    AvatarPatches.BodyFacing.LookDownLocked
                    || string.Equals(
                        AvatarPatches.BodyFacing.LookDownWhy,
                        LookDownLock.Drop,
                        System.StringComparison.Ordinal
                    ),
                RampGrace
            );
            first ??= LookDownReadout();
            ok &= tcWatch.LockedSteps == 0;
            tcWatch.Begin(LookDownLock.Drop);
            yield return Wait(0.5f);
            tcWatch.Want = null;
            ok &= tcWatch.LockedSteps == 0 && tcWatch.Wrong == 0 && tcWatch.Judged > 0;
            holds.Add(F($"{pitch:0}: {tcWatch.Lock()}, {LookDownReadout()}"));
            tcWatch.Begin();
        }
        StanceJudges.Judge(
            "vr.45c-cliff",
            ok,
            F($"standing at {where}, head down ({first}): {string.Join("; ", holds)}"),
            F($"never locked, '{LookDownLock.Drop}'"),
            fails,
            notes
        );
        tcWatch.Begin();
        yield return TcHeadTo(0f, 75f, 0.3f);
        yield return Wait(0.5f);
        bool on = tcWatch.LockedSteps > 0;
        float drop = AvatarPatches.BodyFacing.LookDownDrop;
        StanceJudges.Judge(
            "vr.45c-cliff-75",
            !on || drop <= LookDownLock.CliffDrop,
            F(
                $"standing at {where}, head 75: {(on ? (drop <= LookDownLock.CliffDrop ? "locked on the ledge top" : "locked") : "not locked")}; {tcWatch.Lock()}; {LookDownReadout()}"
            ),
            "records",
            fails,
            notes
        );
        yield return TcHeadTo(0f, 0f, 0.3f);
        // The ledge's back wall stands 0.10-0.61 m ahead of the eyes on the start, and the rest pose puts the hands
        // there in one frame: inside it under 0.22 m, and the body was thrown back 0.2 m and the view 0.007 m (#318).
        if (ledge != null)
            UnityEngine.Object.DestroyImmediate(ledge);
        yield return TcStandAt(start, back);
        Plugin.Log.LogInfo(
            F(
                $"[selftest] vr.45c back on the start: {(Physics.Raycast(rig.Head.position, Flat(rig.Head.forward), out var ahead, 1.5f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) ? F($"{ahead.collider.name} {ahead.distance:0.00} m ahead of the eyes") : "1.5 m clear ahead of the eyes")}"
            )
        );
        yield return TcSettle();
    }
}
