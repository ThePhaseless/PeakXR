using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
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

internal sealed partial class SelfTestRunner
{
    /// <summary>Longest still hold after the head moves on from a rest, seconds (#425's room lines: 21 s without a
    /// push).</summary>
    const float RestMoveOnHold = 8f;

    /// <summary>The rest the step steers the walk onto (m of debt), as in #425's session (a 0.114-0.135 m leftover):
    /// past the band, under <see cref="StanceWalk.Start"/>.</summary>
    const float RestMoveOnRest = 0.13f;

    /// <summary>How far past the rest point the head moves on (m of debt): past Start from the view, yet short of the
    /// step warning's stretch from the rest point (<see cref="StepWarn.Stretch"/> and its margin), where the rest
    /// would read 0.07 m from re-arming and a tick before the step's last 0.5 s is no fault.</summary>
    const float RestMoveOnBeyond = 0.08f;

    /// <summary>The sway on the rest: amplitude (m of debt) and period (s). Its peaks pass Start while staying 0.04 m
    /// from the rest point; above Start for a third of each period (0.67 s), under the delay less the warning's lead.</summary>
    const float RestSwayAmplitude = 0.04f;

    const float RestSwayPeriod = 2f;

    /// <summary>
    /// <c>vr.301b-rest-move-on</c> (#425): a walk that rests short of the view must walk again once the head moves on
    /// from that rest and stands still. The scripted head steps 0.3 m forward; through each settle it steers the debt
    /// (closed loop on <see cref="RigDriver.StanceDebt"/>) to <see cref="RestMoveOnRest"/>, so the first settle pushes
    /// again and the last push's leftover rests there (<see cref="StanceWalk.MaxPushes"/>: a leftover inside Start
    /// rests). Then it sways 0.04 m about the rest for 6 s (no step warning tick, no push), moves on
    /// <see cref="RestMoveOnBeyond"/> along the rest and holds still 8 s. A push must begin within
    /// <see cref="StanceWalk.Delay"/> plus 1 s, every tick of the hold within the warning's lead before it
    /// (<see cref="StanceWalk.RestWarnLead"/>), then I3 at the next rest. Before the fix no push came: the rest held
    /// any debt under Start from its point, where it now holds only one inside the band (<see cref="StanceWalk.Holds"/>).
    /// </summary>
    IEnumerator RestMoveOnStep()
    {
        Character c = null;
        yield return StanceSetup(x => c = x);
        if (c == null)
            yield break;
        var rig = VRRig.Instance;
        var home = CaseHome(rig);
        var level = Quaternion.LookRotation(Flat(VRInput.HeadRotation * Vector3.forward));
        var forward = level * Vector3.forward;
        var hands = HandsNow();
        ScriptHead(home, level);
        var walk = LocomotionInput.StanceWalkForTrace;
        var fails = new List<string>();
        var notes = new List<string>();
        // The debt is world, the scripted head tracking space.
        var worldForward = rig.Origin.TransformDirection(forward);
        var along = new Vector2(worldForward.x, worldForward.z).normalized;
        float Along() => Vector2.Dot(RestMoveOnDebtVector(), along);
        var at = Vector3.zero;
        void Head(Vector3 to)
        {
            at = to;
            ScriptHead(home + at, level);
            PlaceHands(hands, home, Quaternion.identity, at);
        }

        yield return MoveHead(home, level, hands, Vector3.zero, forward * 0.3f, 0.5f, linear: true);
        at = forward * 0.3f;
        // 0.3 m of head reads about 0.30 m of debt, under the at-once distance at 1.10 (0.319 m): the walk waits its delay
        // (rig: no walk 1 s after the step, where the steering gave up and read the unwalked 0.27 m).
        yield return WaitFor(() => walk.Walking, StanceWaitMax);
        if (!walk.Walking)
        {
            yield return RestMoveOnHome(home, level, hands, at);
            SetupSkip(
                F(
                    $"setup failed: the 0.3 m step never started a walk in {StanceWaitMax:0.0} s (debt {RestMoveOnDebtVector().magnitude:0.000} m)"
                )
            );
            yield break;
        }
        // Each settle steered to the rest's debt at 0.3 m/s; still through the pushes, so each push closes on it.
        for (float t0 = Now; Now - t0 < 3f * StanceWaitMax && walk.Walking; )
        {
            yield return null;
            if (walk.State != StanceWalkPhase.Settle)
                continue;
            float step = Mathf.Clamp(
                (RestMoveOnRest - Along()) / DebtPerHeadMetre,
                -0.3f * Time.deltaTime,
                0.3f * Time.deltaTime
            );
            Head(at + forward * step);
        }
        var restAt = RestMoveOnDebtVector();
        float rest = restAt.magnitude;
        int pushes = walk.Pushes;
        if (walk.Walking || !walk.Rested || Mathf.Abs(rest - RestMoveOnRest) > 0.03f)
        {
            yield return RestMoveOnHome(home, level, hands, at);
            SetupSkip(
                F(
                    $"setup failed: the steered walk ended {(walk.Walking ? "still walking" : walk.Rested ? "rested" : "not rested")} at debt {rest:0.000} m after {pushes} pushes, not a rest at {RestMoveOnRest:0.00} m (within 0.03)"
                )
            );
            yield break;
        }
        var restHead = at;
        var restDir = new Vector3(restAt.x, 0f, restAt.y) / rest;
        var restDirTracking = rig.Origin.InverseTransformDirection(restDir);

        // On the rest: a sway that passes Start, never more than its amplitude from the rest point.
        int ticks0 = StanceCounters.WarnTicks;
        int swayPushes = 0;
        bool swayRested = true;
        float swayMost = 0f;
        float swayLeast = float.PositiveInfinity;
        for (float t0 = Now; Now - t0 < 3f * RestSwayPeriod; )
        {
            yield return null;
            float k = Mathf.Sin((Now - t0) * 2f * Mathf.PI / RestSwayPeriod);
            Head(restHead + restDirTracking * (RestSwayAmplitude * k / DebtPerHeadMetre));
            if (walk.State == StanceWalkPhase.Push)
                swayPushes++;
            swayRested &= walk.Rested;
            float debt = RestMoveOnDebtVector().magnitude;
            swayMost = Mathf.Max(swayMost, debt);
            swayLeast = Mathf.Min(swayLeast, debt);
        }
        Head(restHead);
        int swayTicks = StanceCounters.WarnTicks - ticks0;
        string sway = F(
            $"sway on the {rest:0.000} m rest: debt {swayLeast:0.000}-{swayMost:0.000} m, {swayTicks} ticks, {swayPushes} push frames, rested {swayRested}"
        );
        StanceJudges.Judge(
            "vr.301b-sway",
            swayTicks == 0 && swayPushes == 0 && swayRested,
            sway
                + (
                    swayMost <= walk.Start
                        ? F($" (never past Start {walk.Start:0.00}: proves nothing)")
                        : ""
                ),
            "no tick, no push, still rested",
            fails,
            notes
        );
        yield return Wait(0.5f);

        float atOnce = LocomotionInput.StanceAtOnce;
        float target = Mathf.Min(rest + RestMoveOnBeyond, atOnce - 0.03f);
        // Until the push: past Start off the rest point the rest clears by design, past AtOnce the walk goes at once;
        // either makes the run say nothing about #425.
        float fromRestMost = 0f;
        float debtMost = 0f;
        void Track()
        {
            var debt = RestMoveOnDebtVector();
            fromRestMost = Mathf.Max(fromRestMost, Vector2.Distance(debt, restAt));
            debtMost = Mathf.Max(debtMost, debt.magnitude);
        }
        // Moved on at 0.3 m/s along the rest until the measured debt reads the target, at most 0.3 m.
        for (float t0 = Now; RestMoveOnDebtVector().magnitude < target && Now - t0 < 1f; )
        {
            yield return null;
            Head(at + restDirTracking * (0.3f * Time.deltaTime));
            Track();
        }
        float stopped = Now;
        float firstPush = float.NaN;
        float heldMost = 0f;
        float debtLeast = float.PositiveInfinity;
        float headBody = 0f;
        bool restedThrough = true;
        // Every step warning tick of the hold, seconds after the head stopped.
        var tickAt = new List<float>();
        int ticks = StanceCounters.WarnTicks;
        while (Now - stopped < RestMoveOnHold)
        {
            yield return null;
            if (StanceCounters.WarnTicks != ticks)
            {
                ticks = StanceCounters.WarnTicks;
                tickAt.Add(Now - stopped);
            }
            if (walk.State == StanceWalkPhase.Push)
            {
                firstPush = Now - stopped;
                break;
            }
            Track();
            debtLeast = Mathf.Min(debtLeast, RestMoveOnDebtVector().magnitude);
            heldMost = Mathf.Max(heldMost, walk.HeldSeconds);
            headBody = Mathf.Max(headBody, RigDriver.HeadOffBodyDebt);
            restedThrough &= walk.Rested;
        }
        float limit = walk.Delay + 1f;
        string read = F(
            $"rest {rest:0.000} m after {pushes} pushes, moved on to {target:0.000} m (at-once {atOnce:0.000}); held still: debt {debtLeast:0.000}-{debtMost:0.000} m, at most {fromRestMost:0.000} m off the rest point (start {walk.Start:0.00}), head-body {headBody:0.000} m, held up to {heldMost:0.00} s (delay {walk.Delay:0.00}), rested {restedThrough}"
        );
        Plugin.Log.LogInfo(
            $"[selftest] rest-move-on {sway}; {read}, first push {firstPush:0.00} s, ticks at {string.Join(" ", tickAt.ConvertAll(t => F($"{t:0.00}")))} s"
        );
        if (fromRestMost > walk.Start || debtMost > atOnce)
        {
            yield return RestMoveOnHome(home, level, hands, at);
            SetupSkip(
                "setup failed: the debt left the case (past Start off the rest, or past at-once): "
                    + read
            );
            yield break;
        }
        StanceJudges.Judge(
            "vr.301b-push",
            firstPush <= limit,
            float.IsNaN(firstPush)
                ? read
                    + F($": no push in {RestMoveOnHold:0} s, ")
                    + (
                        restedThrough && heldMost > walk.Delay
                            ? "the rest still holds a debt past the band (StanceWalk.Holds, #425)"
                        : heldMost <= walk.Delay
                            ? "the hold kept restarting before the delay (HoldBand or HeldMoving)"
                        : "the rest cleared yet no push"
                    )
                : read + F($": the push began {firstPush:0.00} s after the head stopped"),
            F($"{limit:0.0} s (delay and 1 s)"),
            fails,
            notes
        );
        if (!float.IsNaN(firstPush))
        {
            // 0.1 s for the frames either way: the warning reads the hold the last update left (BodyStance ToStep).
            float from = firstPush - StanceWalk.RestWarnLead - 0.1f;
            int early = tickAt.FindAll(t => t < from).Count;
            StanceJudges.Judge(
                "vr.301b-warn",
                early == 0 && (!LocomotionConfig.StepWarning || tickAt.Count > 0),
                F(
                    $"{tickAt.Count} ticks in the hold, {early} before {from:0.00} s (the push at {firstPush:0.00} s less the {StanceWalk.RestWarnLead:0.0} s lead){(LocomotionConfig.StepWarning ? "" : ", Locomotion.StepWarning off")}"
                ),
                F($"ticks only in the last {StanceWalk.RestWarnLead:0.0} s, at least one"),
                fails,
                notes
            );
            yield return WaitFor(() => StanceQuiet, StanceWaitMax);
            yield return StanceRest(7f);
            StanceJudges.I3(
                c,
                "rest moved on",
                walk.Pushes > 0 && LocomotionInput.StanceClosed,
                fails,
                notes
            );
        }
        yield return RestMoveOnHome(home, level, hands, at);
        Conclude(fails, notes);
    }

    /// <summary>The stance walk's level debt now, world metres (what <see cref="StanceWalk.Update"/> is given).</summary>
    static Vector2 RestMoveOnDebtVector() => new(RigDriver.StanceDebt.x, RigDriver.StanceDebt.z);

    IEnumerator RestMoveOnHome(Vector3 home, Quaternion level, HandPoses hands, Vector3 from)
    {
        yield return MoveHead(home, level, hands, from, Vector3.zero, 1f, linear: true);
        yield return StanceSettle();
        ReleaseHead();
    }
}
