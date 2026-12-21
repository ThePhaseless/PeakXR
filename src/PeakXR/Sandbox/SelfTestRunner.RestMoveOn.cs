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

    /// <summary>
    /// <c>vr.301b-rest-move-on</c> (#425): a walk that rests short of the view must walk again once the head moves on
    /// from that rest and stands still. The scripted head steps 0.3 m forward, creeps on at 0.06 m/s through the
    /// settle so the walk ends in a rest short of <see cref="StanceWalk.Start"/>, then moves on along the rest until
    /// the debt reads the rest plus 0.12 m (under <see cref="StanceWalk.AtOnce"/> less 0.03) and holds still 8 s. A push
    /// must begin within <see cref="StanceWalk.Delay"/> plus 1 s, then I3 at the next rest. Reproduced: no push while
    /// the debt stays past Start plus the hold band and the hold outlives the delay, the rested leftover blocking the
    /// walk (BodyStance.cs Idle: <c>!Rested || dist &gt; AtOnce</c>).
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

        var near = forward * 0.3f;
        yield return MoveHead(home, level, hands, Vector3.zero, near, 0.5f, linear: true);
        yield return WaitFor(() => walk.State == StanceWalkPhase.Settle, StanceWaitMax);
        if (walk.State != StanceWalkPhase.Settle)
        {
            yield return RestMoveOnHome(home, level, hands, near);
            SetupSkip(F($"setup failed: the 0.3 m step never reached a settle ({walk.State})"));
            yield break;
        }
        // Creeping through the settle keeps the view off its hold band, so the settle ends at its max in a rest; the
        // head stops on the frame it rests, where the rest point is read.
        var crept = near;
        for (float t0 = Now; Now - t0 < 2f && walk.Walking; )
        {
            yield return null;
            crept += forward * (0.06f * Time.deltaTime);
            ScriptHead(home + crept, level);
            PlaceHands(hands, home, Quaternion.identity, crept);
        }
        yield return WaitFor(() => !walk.Walking, StanceWaitMax);
        var restAt = RestMoveOnDebtVector();
        float rest = restAt.magnitude;
        int pushes = walk.Pushes;
        if (walk.Walking || !walk.Rested || rest < 0.1f || rest > walk.Start)
        {
            yield return RestMoveOnHome(home, level, hands, crept);
            SetupSkip(
                F(
                    $"setup failed: the walk ended {(walk.Walking ? "still walking" : walk.Rested ? "rested" : "not rested")} at debt {rest:0.000} m after {pushes} pushes, not a rest within 0.10-{walk.Start:0.00} m"
                )
            );
            yield break;
        }

        float atOnce = LocomotionInput.StanceAtOnce;
        float target = Mathf.Min(rest + 0.12f, atOnce - 0.03f);
        var at = crept;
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
            at += forward * (0.3f * Time.deltaTime);
            ScriptHead(home + at, level);
            PlaceHands(hands, home, Quaternion.identity, at);
            Track();
        }
        float stopped = Now;
        float firstPush = float.NaN;
        float heldMost = 0f;
        float debtLeast = float.PositiveInfinity;
        float headBody = 0f;
        bool restedThrough = true;
        while (Now - stopped < RestMoveOnHold)
        {
            yield return null;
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
        Plugin.Log.LogInfo($"[selftest] rest-move-on {read}, first push {firstPush:0.00} s");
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
                            ? "the rested leftover blocks the walk (Idle walks only when not Rested or past AtOnce, #425)"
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
