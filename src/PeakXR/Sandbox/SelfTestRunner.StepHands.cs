using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Locomotion;
using PeakXR.Rig;
using PeakXR.VR;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>vr.628 (#269): a room-scale step with a book held in both hands. The controllers go along with the head,
/// then all stay still while the stance push brings the body after them, so anything that drags the ragdoll arm ends with the body (the game's walk
/// force on every part, the push's own move input squaring the chest to the look) shows as the held book's hands
/// leaving their controllers.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>In the text of a side whose miss is the set-up's: the one miss that is tried again.</summary>
    const string InShutFold = "inside its arm's shut fold";

    /// <summary>How far the head turns on its neck toward the free hand's side before the step, degrees: under
    /// <c>BodyTurn.NeckLimit</c> (75), so a standing chest stays on the hands.</summary>
    const float StepHandsYaw = 60f;

    /// <summary>Least the chest must sit off the look at the first push's frame, degrees: less, and the chest already
    /// followed the head, so the step would not test the turn.</summary>
    const float StepHandsFacing = 40f;

    /// <summary>The head's distance off the body (<c>LocomotionInput.HeadOffBody</c>, tracking m) the eye's move stops
    /// at: past the walk's 0.15 m start, under its 0.35 m at-once step, so the push waits its delay. A fixed 0.2 m move
    /// read only 0.166-0.205 m of debt (not <see cref="DebtPerHeadMetre"/>, which was measured for leans) on top of the
    /// join's leftover, up to 0.14 m in any direction, and fell short of the start.</summary>
    const float StepHandsDebt = 0.22f;

    /// <summary>Most the eye travels level along the chest's forward, tracking metres: a leftover of 0.14 m pointing back
    /// at the move plus <see cref="StepHandsDebt"/>, at the 0.83 m of debt per metre measured.</summary>
    const float StepHandsMove = 0.45f;

    /// <summary>How fast the eye moves, metres per second: at 13 fps one frame's travel overshoots
    /// <see cref="StepHandsDebt"/> by about 0.02 m, far under the at-once step.</summary>
    const float StepHandsSpeed = 0.3f;

    /// <summary>Most the chest may turn while a push runs, from that push's first frame, degrees: a two-hand hold keeps
    /// the chest on the hands through a stance step (#269, the user's choice A). The standing chest's turn to the neck
    /// clamp during the eye's move (NeckLimit 75 less <see cref="StepHandsYaw"/>) comes before any push and is not
    /// judged.</summary>
    const float StepHandsTurn = 10f;

    /// <summary>Most a hand bone may slide in its controller's frame while the step runs, metres. The owner accepted a
    /// short slide that comes back (#269, choice C): 0.053-0.111 m was measured over 9 sides, the right side the
    /// highest; by 0.5 s after the walk stops each bone must be back within <see cref="BookOnPoint"/> (0.002-0.016 m
    /// measured). The controllers go along with the head so that an arm can follow (#289): with the controllers left behind in the room, the push
    /// took the shoulders to 0.02-0.16 m from them, inside the 0.183 m the shut elbow leaves
    /// (<see cref="BodyClearance.ShutReach"/>), and 25 of 26 sides failed; where they stayed outside it, with the arms
    /// passing the body, both sides slid at most 0.095 m and came back within 0.006 m (b63, b64).</summary>
    const float StepHandsSlide = 0.12f;

    /// <summary>How long the head's turn eases in, and its return after the step, seconds.</summary>
    const float StepHandsEase = 0.5f;

    /// <summary>How long the head stays still after the judged window, logged and not judged, seconds: in b16 a slide
    /// grew after the walk rested and peaked 2.56 s after the first push (#289).</summary>
    const float StepHandsTail = 2.5f;

    /// <summary>The trace line's period from the first push, seconds, and the slide (m) that logs each further pair of
    /// arm-chain lines (#289).</summary>
    const float StepHandsTraceStep = 0.1f,
        StepHandsChainStep = 0.04f;

    /// <summary>How far before the neck the joined pair's middle goes, tracking metres: with the hands 0.41-0.50 m apart
    /// each then sits 0.26-0.30 m level from the neck, under <c>TorsoAxis.ExtendZero</c> (0.35), and both clear of the
    /// shut fold.</summary>
    const float StepHandsAhead = 0.16f;

    /// <summary>
    /// vr.628, with no use reaching the game (<see cref="SelfTestInputPatch.BlockUse"/>). The Book of Bones is picked up
    /// at its edge and joined at the free hand's edge (vr.598's <see cref="BookPickup"/> and <see cref="BookJoin"/>,
    /// with the body held still (<see cref="LocomotionInput.BodyFollows"/>), as in vr.598), in the right hand, then the
    /// left. Then the body follows again and its walk is allowed to rest, the joined pair is squared before the chest
    /// while the look at the book still holds the look-down lock (<see cref="SquareJoinedHands"/>), and the scripted
    /// head turns 60 degrees on its neck toward the free hand's side,
    /// then the walk the turn owes is waited out, and its eye moves level along the chest's forward, as read after that
    /// settle, until the head stands
    /// <see cref="StepHandsDebt"/> off the body and the walk has left its last rest (at most <see cref="StepHandsMove"/>),
    /// the controllers going along as a walking reader's do, as far as both stay within <see cref="BookChestReach"/> of
    /// their shoulders, so the push ends with room to fold the arms.
    /// At the first push's frame
    /// the chest must sit at least <see cref="StepHandsFacing"/> off the look, and the hand baselines are taken there
    /// (the drift before it, from the eye's move, is logged apart). From that frame through the settle and 0.5 s after,
    /// every frame:
    /// <list type="bullet">
    /// <item>each drawn hand bone in its controller's frame, against where it sat there at the first push's frame: past
    /// <see cref="StepHandsSlide"/> fails ("a hand left its controller through the step"), and past
    /// <see cref="BookOnPoint"/> on the last frame, 0.5 s after the walk stops ("a hand stayed off its controller after
    /// the step");</item>
    /// <item>while a push runs (<c>LocomotionInput.StancePushing</c>), the chest heading against its value at that
    /// push's first frame: past <see cref="StepHandsTurn"/> fails;</item>
    /// <item>the held item's gap to its controller-held place, both tracked bones' reach from their shoulders and the
    /// frames with a ghost, noted.</item>
    /// </list>
    /// The walk must rest (<c>LocomotionInput.StanceRests</c> rises, not blocked). Setup failures: no pickup, no
    /// two-hand hold, the walk the join or the head's turn owed still running (or the hold let go after the turn), the
    /// chest following the head before the step, no push, a tracked bone past the ghost reach
    /// (<see cref="BookTwoHandReach"/>). A slide whose hand's target came inside its arm's shut fold fails as a setup failure too, once the side was set up a second time, unless the
    /// other hand slid as well. Then the head stays still <see cref="StepHandsTail"/> more, logged and not
    /// judged. Each side logs <c>[selftest] vr.628 &lt;side&gt;</c>.
    /// </summary>
    IEnumerator StepHandsStep()
    {
        if (
            !VRSession.Active
            || VRRig.Instance == null
            || LocomotionConfig.LeanRadiusSetting == null
        )
        {
            stepSkip = "flat play or player.locomotion missing";
            yield break;
        }
        bool wasBlock = SelfTestInputPatch.BlockUse;
        OnRestore(() => SelfTestInputPatch.BlockUse = wasBlock);
        SelfTestInputPatch.BlockUse = true;
        // A book hand reaching into a body slot holds the chest still. The step takes the hand out of the slot, and the
        // chest then went after the free hand: 34 and 37 degrees between the aim and the push (b66, scale 1.10).
        if (!Plugin.Settings.TryGetEntry<bool>("Inventory", "BodySlots", out var bodySlots))
        {
            Fail("no Inventory.BodySlots setting");
            yield break;
        }
        bool hadSlots = bodySlots.Value;
        OnRestore(() => bodySlots.Value = hadSlots);
        bodySlots.Value = false;
        HoldBodyStill();
        OnRestore(ReleaseHead);
        var book = FindItem(SandboxActions.Items, "BookOfBones");
        if (book == null || !string.Equals(book.name, "BookOfBones", StringComparison.Ordinal))
        {
            Fail("BookOfBones not in the database");
            yield break;
        }
        var notes = new List<string>();
        var failures = new List<string>();
        SnapshotItems();
        bool again = false;
        for (int h = 0; h < 2; h++)
        {
            bool left = h == 1;
            int failed = failures.Count;
            // Held through the pickup and the join: vr.598's looks pushed the body and broke the join (#269).
            yield return StepHandsPass(book, left, notes, failures);
            LocomotionInput.BodyFollows = false;
            yield return BookLetGo(!left);
            ReleaseHead();
            yield return ReleaseHeld();
            SweepNewItems();
            yield return BookHandsOpen();
            if (!stepOk)
            {
                AbortNote(failures);
                yield break;
            }
            // A side that failed only because the step took a hand's target inside its arm's shut fold, where no hand can
            // follow, is set up once more. Before the pair was squared (SquareJoinedHands) the first right side needed
            // this in most runs; the one retry stays for what is left. Any other failure stands: a book let go above all.
            var missed = failures.GetRange(failed, failures.Count - failed);
            if (
                !again
                && missed.Count > 0
                && missed.TrueForAll(f => f.Contains(InShutFold, StringComparison.Ordinal))
            )
            {
                failures.RemoveRange(failed, missed.Count);
                notes.Add("set up again after: " + string.Join("; ", missed));
                again = true;
                h--;
            }
            else
                again = false;
        }
        if (failures.Count > 0)
            Fail(string.Join("; ", failures) + "; all: " + string.Join("; ", notes));
        else
            stepNote = string.Join("; ", notes);
    }

    /// <summary>Both controllers eased as one rigid pair over 1 s: the line between them square across the chest, their
    /// middle <see cref="StepHandsAhead"/> before <paramref name="neck"/> (tracking space), each at its height. As joined,
    /// the pair sat to one side: one hand 1-6 cm past 0.35 m swung the chest 27-60 degrees once the head came up, and the
    /// other started the step 0.23-0.26 m from its shoulder and ended it inside the fold (#289).</summary>
    IEnumerator SquareJoinedHands(Vector3 neck, Quaternion level)
    {
        Vector3 l = Script(true).Position,
            r = Script(false).Position;
        Quaternion turnL = Script(true).Rotation,
            turnR = Script(false).Rotation;
        var mid = (l + r) * 0.5f;
        var to = neck + level * Vector3.forward * StepHandsAhead;
        to.y = mid.y;
        float yaw = Vector3.SignedAngle(Flat(r - l), level * Vector3.right, Vector3.up);
        for (float t0 = Now; ; )
        {
            float s = Mathf.SmoothStep(0f, 1f, Now - t0);
            var turn = Quaternion.Euler(0f, yaw * s, 0f);
            var at = Vector3.Lerp(mid, to, s);
            Script(true).Position = at + turn * (l - mid);
            Script(false).Position = at + turn * (r - mid);
            HoldTurn(true, turn * turnL);
            HoldTurn(false, turn * turnR);
            if (s >= 1f)
                yield break;
            yield return null;
        }
    }

    /// <summary>One side of vr.628: the book in the <paramref name="left"/> hand, joined, the step, its clauses.</summary>
    IEnumerator StepHandsPass(Item prefab, bool left, List<string> notes, List<string> failures)
    {
        var c = Character.localCharacter;
        var driver = AvatarPoseDriver.Of(c);
        var rig = VRRig.Instance;
        string side = left ? "left" : "right";
        string what = "vr.628 " + side;
        var info = new ItemHoldInfo();
        // vr.598 judges the pickup and the join; here they are setup, their clauses only named on a setup failure.
        var setup = new List<string>();
        string setupNote = "";
        yield return BookPickup(prefab, left, BookHold.Edge, info, setup, s => setupNote += s);
        if (!stepOk)
            yield break;
        if (!bookPicked)
        {
            failures.Add(what + ": could not set up: no pickup; " + string.Join("; ", setup));
            yield break;
        }
        var held = HeldItem();
        yield return BookJoin("vr.628", held, info, left, 0f, setup, s => setupNote += s);
        if (!stepOk)
            yield break;
        if (!bookJoined || !LocalHold.TwoHand)
        {
            failures.Add(
                what + ": could not set up: no two-hand hold; " + string.Join("; ", setup)
            );
            yield break;
        }
        // The body follows again, and whatever the join's reaches owe is walked out before the step.
        LocomotionInput.BodyFollows = true;
        yield return StanceSettle();
        // A walk still pushing here would open the judged window and set the baselines mid-push.
        if (stanceTimedOut)
        {
            failures.Add(what + ": could not set up: the walk the join owed was still running");
            yield break;
        }
        if (!LocalHold.TwoHand)
        {
            failures.Add(
                what + ": could not set up: the two-hand hold let go before the walk rested"
            );
            yield break;
        }

        // The head on its neck at its eye, level toward the chest, turned 60 degrees toward the free hand's side. The eye
        // is the level eye over the neck the join's look left (yaw about -70, pitched 21-25), so the turn starts where the
        // head is: the join's own eye taken as a level eye jumped the neck 0.06-0.11 m on the turn's first frame.
        var headRot0 = VRInput.HeadRotation;
        float chestYaw = RigDriver.BodyHeading(c, 0f) - rig.Origin.eulerAngles.y;
        var level = Quaternion.Euler(0f, chestYaw, 0f);
        var eyeJoin = VRInput.HeadPosition - headRot0 * EyeOnNeck + level * EyeOnNeck;
        // The join leaves the neck 0.13-0.16 m off the body: walked back during the turn, else the settle after it pushed
        // sideways and the chest turned about 36 degrees onto the hands on every right side (#289, b18).
        var leftover = rig.Origin.InverseTransformVector(RigDriver.HeadOffBody);
        leftover.y = 0f;
        var eye0 = eyeJoin - leftover;
        Plugin.Log.LogInfo(
            F(
                $"[selftest] {what} walked the join's leftover back: {leftover.magnitude:0.000} m (tracking), head off the body {LocomotionInput.HeadOffBody:0.000} m before"
            )
        );
        // While the join's look still holds the look-down lock: the chest leaves the hands alone until the head comes up.
        yield return SquareJoinedHands(eye0 - level * EyeOnNeck, level);
        var turned = level * Quaternion.Euler(0f, left ? StepHandsYaw : -StepHandsYaw, 0f);
        EndGlance();
        for (float t0 = Now; Now - t0 < StepHandsEase; )
        {
            float s = (Now - t0) / StepHandsEase;
            ScriptHead(
                Vector3.Lerp(eyeJoin, eye0, s),
                level,
                Quaternion.Slerp(headRot0, turned, s)
            );
            yield return null;
        }
        ScriptHead(eye0, level, turned);
        yield return Wait(1f);
        // The turn about the eye moves the head off the body: walked out here, so the measured step is the eye's forward
        // move. Without it a join's leftover under the walk's start plus the turn's owed a step at the eye's first 0.03
        // m, 74-78 degrees off the chest (#289).
        float facing;
        for (int aim = 0; ; aim++)
        {
            yield return StanceSettle();
            if (stanceTimedOut || !LocalHold.TwoHand)
            {
                failures.Add(
                    what
                        + F(
                            $": could not set up: after the head's turn the walk was still running {stanceTimedOut}, two-hand {LocalHold.TwoHand}"
                        )
                );
                yield break;
            }
            // Noted only: the standing chest still turns to the neck clamp during the eye's move, so the push's frame judges.
            facing = Mathf.DeltaAngle(RigDriver.BodyHeading(c, 0f), RigDriver.LookHeading(c, 0f));
            if (aim > 0 || Mathf.Abs(facing) >= StepHandsYaw - 5f)
                break;
            // The chest read before the turn stood under the join's look; once the head has turned, the hands' axis
            // (TorsoAxis) moves it with no push, by 0-26 degrees toward the head on right sides in b46-b58, to a facing-off
            // of 34 once (#289, b46 d3). The head turns again to StepHandsYaw off the chest as it stands, once. Short of
            // StepHandsYaw is enough for that: with the controllers carried along, a start at 43-49 went on to 15-36 at
            // the push on 3 of 3 right sides (b65), while one at 60 stayed.
            float settled = RigDriver.BodyHeading(c, 0f) - rig.Origin.eulerAngles.y;
            var again = Quaternion.Euler(0f, settled + (left ? StepHandsYaw : -StepHandsYaw), 0f);
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] {what} the settle brought the chest toward the head (facing-off {facing:0} degrees, aimed at {StepHandsYaw:0}): the head turns {StepHandsYaw:0} degrees off the chest again"
                )
            );
            for (float t0 = Now; Now - t0 < StepHandsEase; )
            {
                ScriptHead(
                    eye0,
                    level,
                    Quaternion.Slerp(turned, again, (Now - t0) / StepHandsEase)
                );
                yield return null;
            }
            turned = again;
            ScriptHead(eye0, level, turned);
            yield return Wait(1f);
        }
        float chestNow = RigDriver.BodyHeading(c, 0f) - rig.Origin.eulerAngles.y;
        Plugin.Log.LogInfo(
            F(
                $"[selftest] {what} steps along the chest: {Mathf.DeltaAngle(chestYaw, chestNow):0.0} degrees off the join's read; {TorsoHandsLine()}"
            )
        );

        // Along the chest's forward as it stands after the settle, toward the book: a fixed direction. Toward the
        // controllers' midpoint, which sits almost under the eye, the step went anywhere from forward to back run to run,
        // and the slide and the chest's turn with it. The join's read was 9-15 degrees off the chest by now in b20 and
        // b44 (#289); the head keeps that read, so it does not jump.
        var forward = Quaternion.Euler(0f, chestNow, 0f) * Vector3.forward;
        var eye = eye0;
        Vector3 scriptL = Script(true).Position,
            scriptR = Script(false).Position;
        // The head and both controllers along the step from where the settle left them, metres (tracking space).
        void StepTo(float head, float hands)
        {
            eye = eye0 + forward * head;
            Script(true).Position = scriptL + forward * hands;
            Script(false).Position = scriptR + forward * hands;
        }
        float travel = 0f,
            carried = 0f,
            stopAt = float.NaN,
            moveAt = Now;
        var endOfFrame = new WaitForEndOfFrame();
        yield return endOfFrame;
        var handL = rig.Hand(true);
        var handR = rig.Hand(false);
        Vector3 InHand(Transform hand, bool h) =>
            Quaternion.Inverse(hand.rotation) * (DrawnHandBone(c, h) - hand.position);
        var startL = InHand(handL, true);
        var startR = InHand(handR, false);
        int pushes0 = StanceCounters.Pushes;
        int rests0 = LocomotionInput.StanceRests;
        float slideL = 0f,
            slideR = 0f,
            endL = 0f,
            endR = 0f,
            gap = 0f,
            reachL = 0f,
            reachR = 0f,
            turn = 0f,
            pushDebt = float.NaN,
            maxDebt = 0f,
            pushHeading = float.NaN,
            pushFacing = float.NaN,
            peakAt = float.NaN,
            peakHeading = float.NaN,
            peakFacing = float.NaN,
            peakGap = float.NaN;
        bool wasPushing = false;
        var ghostL = default(BookGhostPeak);
        var ghostR = default(BookGhostPeak);
        int frames = 0;
        bool pushed = false;
        float pushAt = float.NaN,
            quietAt = float.NaN;

        // Readouts, not judged (#289): which arm stage holds a hand off through the step and after it.
        bool armL = DrawnArm(c, true, out var upperL, out var foreL, out var wristL);
        bool armR = DrawnArm(c, false, out var upperR, out var foreR, out var wristR);
        c.refs.ragdoll.partDict.TryGetValue(BodypartType.Hip, out var hip);
        // The ragdoll arm's part lengths, read once: NaN without the arm.
        static float Len(bool ok, Bodypart a, Bodypart b) =>
            ok ? Vector3.Distance(a.transform.position, b.transform.position) : float.NaN;
        float upL = Len(armL, upperL, foreL),
            foreLenL = Len(armL, foreL, wristL),
            upR = Len(armR, upperR, foreR),
            foreLenR = Len(armR, foreR, wristR);
        // The nearest the hand comes to its shoulder with the elbow folded shut: inside it, the arm cannot follow.
        float foldL = armL ? BodyClearance.MinReach(upL, foreLenL) : float.NaN,
            foldR = armR ? BodyClearance.MinReach(upR, foreLenR) : float.NaN,
            shutL = BodyClearance.ShutReach(upL, foreLenL),
            shutR = BodyClearance.ShutReach(upR, foreLenR),
            nearL = float.PositiveInfinity,
            nearR = float.PositiveInfinity,
            nearAimL = float.PositiveInfinity,
            nearAimR = float.PositiveInfinity,
            hip0 = float.NaN,
            nextTrace = 0f,
            nextChain = StepHandsChainStep;
        armShapes = new BodyShapes(c);
        // The tracked bone from its shoulder in the head's frame, as the reach maxima read it.
        float ToBone(bool h) => Vector3.Distance(BoneNow(h), ReachShoulder(c, driver, h));
        // The ragdoll shoulder to the driver's hand target, in the physics frame, as the arm-chain line reads it.
        float ToAim(bool h)
        {
            var u = h ? upperL : upperR;
            return u != null && driver != null && driver.HandTarget(h, out var aim)
                ? Vector3.Distance(u.transform.position, aim)
                : float.NaN;
        }
        // How far this hand cannot reach its target inside the arm's shut fold (#289), traced.
        float Shortfall(bool h, float aim) =>
            h
                ? BodyClearance.FoldShortfall(upL, foreLenL, aim)
                : BodyClearance.FoldShortfall(upR, foreLenR, aim);
        static string Axes(Vector3 v) =>
            F(
                $"({v.x:+0.000;-0.000}, {v.y:+0.000;-0.000}, {v.z:+0.000;-0.000}) {v.magnitude:0.000}"
            );
        // A hand's slide from the first push's frame, out of its controller's frame into the body's axes.
        Vector3 SlideAxes(Transform hand, bool h, Vector3 start) =>
            Quaternion.Inverse(TickFacing(c)) * (hand.rotation * (InHand(hand, h) - start));
        void Trace(string phase)
        {
            var main = left ? SlideAxes(handL, true, startL) : SlideAxes(handR, false, startR);
            var free = left ? SlideAxes(handR, false, startR) : SlideAxes(handL, true, startL);
            string offTarget =
                driver != null
                && held != null
                && held.rig != null
                && driver.HeldTarget(out var tp, out var tr)
                    ? F(
                        $"{Vector3.Distance(held.rig.position, tp):0.000} m, {Quaternion.Angle(held.rig.rotation, tr):0.0} degrees"
                    )
                    : "none";
            float hipY = hip != null ? hip.transform.position.y : float.NaN;
            var shoulders =
                upperL != null && upperR != null && hip != null
                    ? Quaternion.Inverse(TickFacing(c))
                        * (
                            0.5f * (upperL.transform.position + upperR.transform.position)
                            - hip.transform.position
                        )
                    : Vector3.zero;
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] {what} trace {phase} t{Now - pushAt:0.00}: slide (body right, up, forward; m) main {Axes(main)} free {Axes(free)}; item gap {(driver != null ? driver.HeldItemGap : -1f):0.000} m, off HeldTarget {offTarget}, hand lag {(driver != null ? driver.HeldHandLag : -1f):0.000} m; shoulder to bone main {ToBone(left):0.000} free {ToBone(!left):0.000} m, to target main {ToAim(left):0.000} free {ToAim(!left):0.000} m (fold reach main {(left ? foldL : foldR):0.000} free {(left ? foldR : foldL):0.000}), fold shortfall main {Shortfall(left, ToAim(left)):0.000} free {Shortfall(!left, ToAim(!left)):0.000} m; body hold {driver != null && driver.BodyHeld}, walking {RigDriver.StanceWalking}, pushing {LocomotionInput.StancePushing}, phase {LocomotionInput.StanceWalkForTrace.State}; hip y {hipY:0.000} m ({hipY - hip0:+0.000;-0.000} since the first push); shoulders off the hip {Axes(shoulders)}"
                )
            );
        }
        // Main hand, then free: the free hand's expected place is its controller, not the two-hand grip.
        void Chain(string moment)
        {
            if (driver == null)
                return;
            armShapeCount = armShapes.Collect(
                armShapeBuf,
                RigDriver.TryEyeRenderers(c, out var eyeAt) ? eyeAt : null
            );
            _ = LogArmChain("vr.628", side + " " + moment + " main", c, driver, left);
            _ = LogArmChain("vr.628", side + " " + moment + " free", c, driver, !left);
        }
        // Every frame from the first push: the nearest reaches, a trace line each period, arm-chain lines at each
        // further slide step of the larger hand.
        void Sample(string phase, float slide, float aimL, float aimR)
        {
            nearL = Mathf.Min(nearL, ToBone(true));
            nearR = Mathf.Min(nearR, ToBone(false));
            if (aimL < nearAimL)
                nearAimL = aimL;
            if (aimR < nearAimR)
                nearAimR = aimR;
            if (Now - pushAt >= nextTrace)
            {
                Trace(phase);
                while (nextTrace <= Now - pushAt)
                    nextTrace += StepHandsTraceStep;
            }
            if (slide >= nextChain)
            {
                Chain(F($"slide {nextChain:0.00}"));
                while (nextChain <= slide)
                    nextChain += StepHandsChainStep;
            }
        }
        // One loop from the move: the eye moves until the walk owes a step, then stops for good (moving on would restart
        // the walk's delay), the walk waits its delay, and from the first push's frame through the settle and 0.5 s
        // after (its recovery in the logs) every frame is judged.
        for (; ; )
        {
            if (float.IsNaN(stopAt))
            {
                // The debt read is last frame's, of the eye as it was then: at StepHandsSpeed a frame's lag is small.
                // A rested walk re-arms only once the debt is its start off where it rested, which the turn since may
                // have left: from the debt at the move's start it read 0.21 m, from that rest 0.143, and no step came
                // (before #425; such a debt is now owed after the delay, and the eye still moves on to the re-arm, so
                // the delay runs on a head that has stopped).
                bool owed =
                    LocomotionInput.HeadOffBody >= StepHandsDebt && !LocomotionInput.StanceResting;
                if (pushed || owed || travel >= StepHandsMove)
                    stopAt = Now;
                else
                {
                    float was = travel;
                    travel = Mathf.Min(StepHandsMove, travel + StepHandsSpeed * (Now - moveAt));
                    // The body still stands back here: past the arm's reach the hands would start the step short.
                    if (Mathf.Max(ToAim(true), ToAim(false)) < BookChestReach)
                        carried += travel - was;
                    StepTo(travel, carried);
                }
                moveAt = Now;
            }
            ScriptHead(eye, level, turned);
            yield return endOfFrame;
            maxDebt = Mathf.Max(maxDebt, LocomotionInput.HeadOffBody);
            if (!pushed)
            {
                if (StanceCounters.Pushes > pushes0)
                {
                    pushed = true;
                    pushAt = Now;
                    pushDebt = LocomotionInput.StancePushFrom;
                    // The push's baselines: the eye's move before it already drifts the hands and turns the chest.
                    var nowL = InHand(handL, true);
                    var nowR = InHand(handR, false);
                    float preL = Vector3.Distance(nowL, startL);
                    float preR = Vector3.Distance(nowR, startR);
                    startL = nowL;
                    startR = nowR;
                    pushHeading = RigDriver.BodyHeading(c, 0f);
                    pushFacing = Mathf.DeltaAngle(pushHeading, RigDriver.LookHeading(c, 0f));
                    wasPushing = true;
                    var moveWorld = rig.Origin.TransformDirection(forward);
                    float moveOff = Mathf.DeltaAngle(
                        pushHeading,
                        Mathf.Atan2(moveWorld.x, moveWorld.z) * Mathf.Rad2Deg
                    );
                    var d0 = RigDriver.HeadOffBody;
                    float debtOff =
                        d0.sqrMagnitude > 1e-6f
                            ? Mathf.DeltaAngle(pushHeading, Mathf.Atan2(d0.x, d0.z) * Mathf.Rad2Deg)
                            : float.NaN;
                    Plugin.Log.LogInfo(
                        F(
                            $"[selftest] {what} first push: heading {pushHeading:0.0}, facing-off {pushFacing:0} degrees (needs {StepHandsFacing:0}), move {moveOff:0} degrees off the chest, eye travel {travel:0.000} m, controllers {carried:0.000} m, push debt {pushDebt:0.000} m (head off the body {LocomotionInput.HeadOffBody:0.000} m, {debtOff:0} degrees off the chest), item gap {(driver != null ? driver.HeldItemGap : -1f):0.000} m, pre-push slide (eye-move drift) main {(left ? preL : preR):0.000} free {(left ? preR : preL):0.000} m"
                        )
                    );
                    hip0 = hip != null ? hip.transform.position.y : float.NaN;
                    Chain("first push");
                }
                else if (!float.IsNaN(stopAt) && Now - stopAt > StanceDelay + 2.5f)
                    break;
                else
                    continue;
            }
            if (float.IsNaN(quietAt) && (!RigDriver.StanceWalking || Now - pushAt > 3f))
                quietAt = Now;
            if (!float.IsNaN(quietAt) && Now - quietAt > 0.5f)
            {
                Trace("end");
                Chain("end");
                break;
            }
            frames++;
            float nowSlideL = Vector3.Distance(InHand(handL, true), startL);
            float nowSlideR = Vector3.Distance(InHand(handR, false), startR);
            Sample("step", Mathf.Max(nowSlideL, nowSlideR), ToAim(true), ToAim(false));
            if (Mathf.Max(nowSlideL, nowSlideR) > Mathf.Max(slideL, slideR))
            {
                peakAt = Now - pushAt;
                peakHeading = RigDriver.BodyHeading(c, float.NaN);
                peakFacing = Mathf.DeltaAngle(peakHeading, RigDriver.LookHeading(c, 0f));
                peakGap = driver != null ? driver.HeldItemGap : -1f;
            }
            endL = nowSlideL;
            endR = nowSlideR;
            slideL = Mathf.Max(slideL, nowSlideL);
            slideR = Mathf.Max(slideR, nowSlideR);
            if (driver != null)
                gap = Mathf.Max(gap, driver.HeldItemGap);
            reachL = Mathf.Max(reachL, ToBone(true));
            reachR = Mathf.Max(reachR, ToBone(false));
            // Judged only while a push runs, each push from its own first frame; a NaN heading is a chest keeping to the
            // look: counted as turned.
            bool pushingNow = LocomotionInput.StancePushing;
            if (pushingNow && !wasPushing)
                pushHeading = RigDriver.BodyHeading(c, 0f);
            wasPushing = pushingNow;
            if (pushingNow)
            {
                float d = Mathf.Abs(
                    Mathf.DeltaAngle(pushHeading, RigDriver.BodyHeading(c, float.NaN))
                );
                turn = float.IsNaN(d) ? float.PositiveInfinity : Mathf.Max(turn, d);
            }
            _ = ghostL.Read(driver, true);
            _ = ghostR.Read(driver, false);
        }
        // The walk judged once it is quiet, not at the frame StanceWalking drops.
        yield return WaitFor(() => StanceQuiet, StanceWaitMax);
        bool walkBlocked = LocomotionInput.StanceBlocked;
        // The judged window's, before the tail reads on: inside the shut fold no arm reaches its target (#289).
        bool foldedL = nearAimL < shutL,
            foldedR = nearAimR < shutR;
        bool rested = LocomotionInput.StanceRests > rests0 && !walkBlocked;
        int pushCount = StanceCounters.Pushes - pushes0;
        // Not judged (#289): the head held still past the judged window, where b16's slides grew after the walk rested.
        float tailL = float.NaN,
            tailR = float.NaN,
            tailPeakL = float.NaN,
            tailPeakR = float.NaN;
        if (pushed)
        {
            tailPeakL = tailPeakR = 0f;
            for (float t0 = Now; Now - t0 < StepHandsTail; )
            {
                ScriptHead(eye, level, turned);
                yield return endOfFrame;
                tailL = Vector3.Distance(InHand(handL, true), startL);
                tailR = Vector3.Distance(InHand(handR, false), startR);
                tailPeakL = Mathf.Max(tailPeakL, tailL);
                tailPeakR = Mathf.Max(tailPeakR, tailR);
                Sample("tail", Mathf.Max(tailL, tailR), ToAim(true), ToAim(false));
            }
            Trace("tail end");
            Chain("tail end");
        }
        float mainSlide = left ? slideL : slideR;
        float freeSlide = left ? slideR : slideL;
        float reachFree = left ? reachR : reachL;
        if (pushed)
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] {what} slide peak: push slide main {mainSlide:0.000} free {freeSlide:0.000} m, {peakAt:0.00} s after the first push, heading {peakHeading:0.0}, facing-off {peakFacing:0} degrees, item gap {peakGap:0.000} m"
                )
            );
        var line = F(
            $"{side}: facing-off {facing:0} degrees before the move, {pushFacing:0} at the first push, {pushCount} pushes from {pushDebt:0.000} m of debt (most {maxDebt:0.000}), {frames} frames judged; slide in the controller's frame from the first push main {mainSlide:0.000} m, free {freeSlide:0.000} m (limit {StepHandsSlide:0.00}), 0.5 s after the walk stopped main {(left ? endL : endR):0.000} m, free {(left ? endR : endL):0.000} m (limit {BookOnPoint:0.00}); not judged, {StepHandsTail:0.0} s later main {(left ? tailL : tailR):0.000} m, free {(left ? tailR : tailL):0.000} m (most main {(left ? tailPeakL : tailPeakR):0.000}, free {(left ? tailPeakR : tailPeakL):0.000}); item gap {gap:0.000} m at most; chest turn while pushing {turn:0.0} degrees (limit {StepHandsTurn:0}); tracked bones from their shoulders L {reachL:0.00} R {reachR:0.00} m (ghost reach {BookTwoHandReach:0.00}), nearest L {nearL:0.00} R {nearR:0.00} m; ragdoll shoulders to their targets nearest L {nearAimL:0.000} R {nearAimR:0.000} m (shut fold L {shutL:0.000} R {shutR:0.000}, fold reach L {foldL:0.00} R {foldR:0.00}); ghost frames L {ghostL.Frames} R {ghostR.Frames}; walk rested {rested} (blocked {walkBlocked}){(pushed && travel < 0.1f ? F($"; early push: eye travel {travel:0.000} m at the first push") : "")}; setup{setupNote}"
        );
        Plugin.Log.LogInfo("[selftest] vr.628 " + line);
        notes.Add(line);
        if (!pushed)
        {
            failures.Add(
                what
                    + F(
                        $": could not set up: no step fired (head {LocomotionInput.HeadOffBody:0.000} m off the body, most {maxDebt:0.000}, eye travel {travel:0.000} m)"
                    )
                    + "; "
                    + line
            );
            yield break;
        }
        if (!(Mathf.Abs(pushFacing) >= StepHandsFacing))
            failures.Add(
                what
                    + F(
                        $": could not set up: the chest followed the head before the push (facing-off {pushFacing:0} degrees, needs {StepHandsFacing:0})"
                    )
                    + "; "
                    + line
            );
        else
        {
            string Miss(float l, float r, float limit) =>
                (foldedL || l <= limit) && (foldedR || r <= limit)
                    ? ": could not set up: the step took a hand's target "
                        + InShutFold
                        + ", and it "
                    : ": a hand ";
            if (!(Mathf.Max(slideL, slideR) <= StepHandsSlide))
                failures.Add(
                    what
                        + Miss(slideL, slideR, StepHandsSlide)
                        + "left its controller through the step; "
                        + line
                );
            if (!(Mathf.Max(endL, endR) <= BookOnPoint))
                failures.Add(
                    what
                        + Miss(endL, endR, BookOnPoint)
                        + "stayed off its controller after the step; "
                        + line
                );
            if (!(turn <= StepHandsTurn))
                failures.Add(what + ": the chest turned off the hands during the step; " + line);
        }
        if (!rested)
            failures.Add(what + ": the walk did not rest; " + line);
        if (!(reachFree <= BookTwoHandReach))
            failures.Add(
                what
                    + F(
                        $": could not set up: the free tracked bone went {reachFree:0.00} m from its shoulder, past the ghost reach"
                    )
                    + "; "
                    + line
            );
        // Back level at the start eye; the walk that owes is walked out with the book still joined.
        for (float t0 = Now; Now - t0 < StepHandsEase; )
        {
            float s = (Now - t0) / StepHandsEase;
            StepTo(travel * (1f - s), carried * (1f - s));
            ScriptHead(eye, level, Quaternion.Slerp(turned, level, s));
            yield return null;
        }
        StepTo(0f, 0f);
        ScriptHead(eye0, level, level);
        yield return StanceSettle();
    }
}
