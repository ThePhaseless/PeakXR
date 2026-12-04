using System;
using System.Collections;
using System.Collections.Generic;
using BepInEx.Configuration;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Locomotion;
using PeakXR.Rig;
using PeakXR.VR;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>vr.628 (#269): a room-scale step under a book held in both hands. The stance push moves the body under
/// controllers that stay still in the room, so anything that drags the ragdoll arm ends with the body (the game's walk
/// force on every part, the push's own move input squaring the chest to the look) shows as the held book's hands
/// leaving their controllers.</summary>
internal sealed partial class SelfTestRunner
{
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
    /// measured).</summary>
    const float StepHandsSlide = 0.12f;

    /// <summary>How long the head's turn eases in, and its return after the step, seconds.</summary>
    const float StepHandsEase = 0.5f;

    /// <summary>
    /// vr.628, with no use reaching the game (<see cref="SelfTestInputPatch.BlockUse"/>). The Book of Bones is picked up
    /// at its edge and joined at the free hand's edge (vr.598's <see cref="BookPickup"/> and <see cref="BookJoin"/>,
    /// with <c>Locomotion.RoomScaleWalking</c> off, as vr.598 holds it), in the right hand, then the left. Then the walk
    /// is pinned on and allowed to rest, and the scripted head turns 60 degrees on its neck toward the free hand's side
    /// and its eye moves level along the chest's forward until the head stands <see cref="StepHandsDebt"/> off the body
    /// and the debt has left the join's rest (at most <see cref="StepHandsMove"/>), the controllers held still. At the
    /// first push's frame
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
    /// two-hand hold, the chest following the head before the step, no push, a tracked bone past the ghost reach
    /// (<see cref="BookTwoHandReach"/>). Each side logs <c>[selftest] vr.628 &lt;side&gt;</c>.
    /// </summary>
    IEnumerator StepHandsStep()
    {
        var walk = LocomotionConfig.RoomScaleSetting;
        if (!VRSession.Active || VRRig.Instance == null || walk == null)
        {
            stepSkip = "flat play or player.locomotion missing";
            yield break;
        }
        bool wasBlock = SelfTestInputPatch.BlockUse;
        OnRestore(() => SelfTestInputPatch.BlockUse = wasBlock);
        SelfTestInputPatch.BlockUse = true;
        bool walkWas = walk.Value;
        OnRestore(() => walk.Value = walkWas);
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
        for (int h = 0; h < 2; h++)
        {
            bool left = h == 1;
            // Off through the pickup and the join: vr.598's looks pushed the body and broke the join (#269).
            walk.Value = false;
            yield return StepHandsPass(book, left, walk, notes, failures);
            walk.Value = false;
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
        }
        if (failures.Count > 0)
            Fail(string.Join("; ", failures) + "; all: " + string.Join("; ", notes));
        else
            stepNote = string.Join("; ", notes);
    }

    /// <summary>One side of vr.628: the book in the <paramref name="left"/> hand, joined, the step, its clauses.</summary>
    IEnumerator StepHandsPass(
        Item prefab,
        bool left,
        ConfigEntry<bool> walk,
        List<string> notes,
        List<string> failures
    )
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
        yield return BookJoin(held, info, left, 0f, setup, s => setupNote += s);
        if (!stepOk)
            yield break;
        if (!bookJoined || !LocalHold.TwoHand)
        {
            failures.Add(
                what + ": could not set up: no two-hand hold; " + string.Join("; ", setup)
            );
            yield break;
        }
        // The walk on, and whatever the join's reaches owe walked out before the step.
        walk.Value = true;
        yield return StanceSettle();
        // A walk still pushing here would open the judged window and set the baselines mid-push.
        if (stanceTimedOut)
        {
            failures.Add(what + ": could not set up: the walk the join owed was still running");
            yield break;
        }
        if (!LocomotionConfig.RoomScale || !LocalHold.TwoHand)
        {
            failures.Add(
                what
                    + F(
                        $": could not set up: room-scale walk {LocomotionConfig.RoomScale}, two-hand {LocalHold.TwoHand} after the walk rested"
                    )
            );
            yield break;
        }

        // The head on its neck at its eye, level toward the chest, turned 60 degrees toward the free hand's side. The eye
        // is the level eye over the neck the join's look left (yaw about -70, pitched 21-25), so the turn starts where the
        // head is: the join's own eye taken as a level eye jumped the neck 0.06-0.11 m on the turn's first frame.
        var headRot0 = VRInput.HeadRotation;
        float chestYaw = RigDriver.BodyHeading(c, 0f) - rig.Origin.eulerAngles.y;
        var level = Quaternion.Euler(0f, chestYaw, 0f);
        var eye0 = VRInput.HeadPosition - headRot0 * EyeOnNeck + level * EyeOnNeck;
        var turned = level * Quaternion.Euler(0f, left ? StepHandsYaw : -StepHandsYaw, 0f);
        EndGlance();
        for (float t0 = Now; Now - t0 < StepHandsEase; )
        {
            ScriptHead(eye0, level, Quaternion.Slerp(headRot0, turned, (Now - t0) / StepHandsEase));
            yield return null;
        }
        ScriptHead(eye0, level, turned);
        yield return Wait(1f);
        // Noted only: the standing chest still turns to the neck clamp during the eye's move, so the push's frame judges.
        float facing = Mathf.DeltaAngle(RigDriver.BodyHeading(c, 0f), RigDriver.LookHeading(c, 0f));

        // Along the chest's forward, toward the book: a fixed direction. Toward the controllers' midpoint, which sits
        // almost under the eye, the step went anywhere from forward to back run to run, and the slide and the chest's
        // turn with it.
        var forward = level * Vector3.forward;
        var eye = eye0;
        float travel = 0f,
            stopAt = float.NaN,
            moveAt = Now;
        // Where the join left the walk's debt: a rest re-arms only once the debt moves the walk's start off it.
        var debt0 = rig.Origin.InverseTransformVector(RigDriver.StanceDebt);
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
        // One loop from the move: the eye moves until the walk owes a step, then stops for good (moving on would restart
        // the walk's delay), the walk waits its delay, and from the first push's frame through the settle and 0.5 s
        // after (its recovery in the logs) every frame is judged.
        for (; ; )
        {
            if (float.IsNaN(stopAt))
            {
                // The debt read is last frame's, of the eye as it was then: at StepHandsSpeed a frame's lag is small.
                bool owed =
                    LocomotionInput.HeadOffBody >= StepHandsDebt
                    && Vector3.Distance(
                        rig.Origin.InverseTransformVector(RigDriver.StanceDebt),
                        debt0
                    )
                        > StanceStart + 0.02f;
                if (pushed || owed || travel >= StepHandsMove)
                    stopAt = Now;
                else
                {
                    travel = Mathf.Min(StepHandsMove, travel + StepHandsSpeed * (Now - moveAt));
                    eye = eye0 + forward * travel;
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
                            $"[selftest] {what} first push: heading {pushHeading:0.0}, facing-off {pushFacing:0} degrees (needs {StepHandsFacing:0}), move {moveOff:0} degrees off the chest, eye travel {travel:0.000} m, push debt {pushDebt:0.000} m (head off the body {LocomotionInput.HeadOffBody:0.000} m, {debtOff:0} degrees off the chest), item gap {(driver != null ? driver.HeldItemGap : -1f):0.000} m, pre-push slide (eye-move drift) main {(left ? preL : preR):0.000} free {(left ? preR : preL):0.000} m"
                        )
                    );
                }
                else if (!float.IsNaN(stopAt) && Now - stopAt > StanceDelay + 2.5f)
                    break;
                else
                    continue;
            }
            if (float.IsNaN(quietAt) && (!RigDriver.StanceWalking || Now - pushAt > 3f))
                quietAt = Now;
            if (!float.IsNaN(quietAt) && Now - quietAt > 0.5f)
                break;
            frames++;
            float nowSlideL = Vector3.Distance(InHand(handL, true), startL);
            float nowSlideR = Vector3.Distance(InHand(handR, false), startR);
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
            reachL = Mathf.Max(
                reachL,
                Vector3.Distance(BoneNow(true), ReachShoulder(c, driver, true))
            );
            reachR = Mathf.Max(
                reachR,
                Vector3.Distance(BoneNow(false), ReachShoulder(c, driver, false))
            );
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
        bool rested = LocomotionInput.StanceRests > rests0 && !LocomotionInput.StanceBlocked;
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
            $"{side}: facing-off {facing:0} degrees before the move, {pushFacing:0} at the first push, {StanceCounters.Pushes - pushes0} pushes from {pushDebt:0.000} m of debt (most {maxDebt:0.000}), {frames} frames judged; slide in the controller's frame from the first push main {mainSlide:0.000} m, free {freeSlide:0.000} m (limit {StepHandsSlide:0.00}), 0.5 s after the walk stopped main {(left ? endL : endR):0.000} m, free {(left ? endR : endL):0.000} m (limit {BookOnPoint:0.00}); item gap {gap:0.000} m at most; chest turn while pushing {turn:0.0} degrees (limit {StepHandsTurn:0}); tracked bones from their shoulders L {reachL:0.00} R {reachR:0.00} m (ghost reach {BookTwoHandReach:0.00}); ghost frames L {ghostL.Frames} R {ghostR.Frames}; walk rested {rested} (blocked {LocomotionInput.StanceBlocked}); setup{setupNote}"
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
            if (!(Mathf.Max(slideL, slideR) <= StepHandsSlide))
                failures.Add(what + ": a hand left its controller through the step; " + line);
            if (!(Mathf.Max(endL, endR) <= BookOnPoint))
                failures.Add(what + ": a hand stayed off its controller after the step; " + line);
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
            ScriptHead(Vector3.Lerp(eye, eye0, s), level, Quaternion.Slerp(turned, level, s));
            yield return null;
        }
        ScriptHead(eye0, level, level);
        yield return StanceSettle();
    }
}
