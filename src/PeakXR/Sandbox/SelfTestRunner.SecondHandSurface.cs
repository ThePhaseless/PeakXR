using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Interact;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary><c>vr.14e-second-hand-surface</c> (#452): a joined second hand rests on a held Apple, not inside it.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>How far (m) the joined free hand's drawn fist stays off the Apple, at least: the hold seats it
    /// <c>TwoHandPose.FistClear</c> (0.031 m) off; a fist turned into it reads 0.</summary>
    const float FistClearMin = 0.02f;

    /// <summary>Where the free hand closes from, drawn out from the second grip away from the Apple's centre (m): the
    /// logged approach, inside the join's 0.25 m snap (Core <c>TwoHandPose.SecondGripReach</c>).</summary>
    const float SecondHandOut = 0.15f;

    /// <summary>
    /// <c>vr.14e-second-hand-surface</c> (#452): an Apple in the right hand, then the left, held naturally. The free hand,
    /// turned so its fist points at the Apple's drawn centre, closes with its bone 0.15 m out from the drawn second grip,
    /// then on the grip. Each time it joins and its drawn fist, read in the frame of the item's hold target as vr.14b
    /// does, is at least <see cref="FistClearMin"/> off the Apple (ItemHoldInfo.SecondFistOut draws it out of the
    /// item). Still joined on the grip, the holding hand opens and the Apple passes to the free hand.
    /// </summary>
    IEnumerator SecondHandSurfaceStep()
    {
        var apple = FindItem(SandboxActions.Items, "Apple Berry");
        var c = Character.localCharacter;
        var driver = c != null ? AvatarPoseDriver.Of(c) : null;
        if (apple == null || driver == null)
        {
            Fail(apple == null ? "no Apple Berry item" : "no pose driver");
            yield break;
        }
        var notes = new List<string>();
        var fails = new List<string>();
        for (int h = 0; h < 2; h++)
        {
            bool primaryLeft = h == 1;
            yield return GiveAndHold(apple);
            if (!stepOk)
                yield break;
            LocalHold.ItemInLeftHand = primaryLeft;
            LocalHold.TwoHand = false;
            yield return Wait(0.8f);
            yield return SecondHandOnApple(c, driver, primaryLeft, notes, fails);
            yield return ReleaseHeld();
        }
        Conclude(fails, notes);
    }

    /// <summary>One holding hand of vr.14e: the "0.15 m out" join, the "on grip" join, then the pass.</summary>
    IEnumerator SecondHandOnApple(
        Character c,
        AvatarPoseDriver driver,
        bool primaryLeft,
        List<string> notes,
        List<string> fails
    )
    {
        var held = HeldItem();
        var info = new ItemHoldInfo();
        string side = primaryLeft ? "L primary" : "R primary";
        bool free = !primaryLeft;
        if (held == null || !info.Bind(held) || driver.HandRigOf(free) == null)
        {
            fails.Add($"nothing held or no hand rig ({side})");
            yield break;
        }
        var rest = Script(free).Position;
        yield return GripTo(primaryLeft, 1f, 0.1f);
        yield return HoldNaturally(primaryLeft);
        for (int k = 0; k < 2; k++)
        {
            bool onGrip = k == 1;
            string label = F($"vr.14e Apple {side} {(onGrip ? "on grip" : "0.15 m out")}");
            yield return SecondHandJoin(
                c,
                driver,
                held,
                info,
                primaryLeft,
                onGrip,
                label,
                notes,
                fails
            );
            bool joined = secondHandJoined;
            // The joined hand on the Apple is what #452 is about; the end shots only see it put back.
            if (joined)
                yield return Witness(
                    $"{(primaryLeft ? "L" : "R")}-primary-{(onGrip ? "on-grip" : "out")}-joined"
                );
            if (onGrip && joined && held != null)
            {
                // The pass from the corrected join, as vr.14 does it.
                yield return GripTo(primaryLeft, 0f, 0.2f);
                yield return WaitFor(() => LocalHold.ItemInLeftHand == free, 1f);
                bool passed = LocalHold.ItemInLeftHand == free && c.data.currentItem == held;
                string pass = F(
                    $"{label} pass: held {c.data.currentItem == held}, in the {(LocalHold.ItemInLeftHand ? "left" : "right")} hand"
                );
                notes.Add(pass);
                if (!passed)
                    fails.Add(pass);
            }
            yield return GripTo(free, 0f, onGrip ? 0.2f : 0.05f);
            FreeTurn(free);
            yield return MoveTrack(free, rest, 0.3f);
            if (!onGrip)
            {
                yield return WaitFor(() => !LocalHold.TwoHand, 1f);
                // A join still on would let the on-grip pass judge this one.
                if (LocalHold.TwoHand)
                {
                    fails.Add(label + ": still joined after the free hand opened");
                    yield break;
                }
            }
        }
    }

    /// <summary>Set by <see cref="SecondHandJoin"/>: the free hand joined the held item within 2 s of closing.</summary>
    bool secondHandJoined;

    /// <summary>
    /// vr.14e and vr.14f (#452): the free hand of a <paramref name="primaryLeft"/> hold, opened and turned so its fist
    /// points at the held item's drawn centre, closes with its bone on the drawn second grip (or
    /// <see cref="SecondHandOut"/> out from it, away from the centre); once joined, its drawn fist, bone and fingertips
    /// are read off the item and the fist must be at least <see cref="FistClearMin"/> off. Leaves the hand closed:
    /// the caller shoots, passes or opens it. <paramref name="notes"/> may be null.
    /// </summary>
    IEnumerator SecondHandJoin(
        Character c,
        AvatarPoseDriver driver,
        Item held,
        ItemHoldInfo info,
        bool primaryLeft,
        bool onGrip,
        string label,
        List<string> notes,
        List<string> fails
    )
    {
        bool free = !primaryLeft;
        yield return GripTo(free, 0f, 0.05f);
        // The fist (the controller origin, ItemHoldInfo.Fist) points from the bone target at the drawn centre:
        // the turn of a hand reaching for the item, which put the fist inside an Apple before #452.
        driver.HandRigOf(free).ControllerToBone(out var lp, out _);
        var target = default(Vector3);
        target = Target();
        // A grip at the drawn centre gives no way to point at it: the hand keeps its turn.
        if ((Centre() - target).sqrMagnitude > 1e-6f)
            HoldTurn(
                free,
                Quaternion.Inverse(VRRig.Instance.Origin.rotation)
                    * Quaternion.FromToRotation(-lp, Centre() - target)
            );
        yield return CloseBoneOn(free, null, Target);
        yield return WaitFor(() => LocalHold.TwoHand, 2f);
        secondHandJoined = LocalHold.TwoHand;
        if (!secondHandJoined)
            fails.Add($"{label}: did not join; grip note {PhysicalInteraction.LastGripNote}");
        else
        {
            yield return Wait(0.6f);
            Judge();
        }

        Vector3 Target()
        {
            // A held item gone mid-press keeps the hand on the last point.
            if (held == null)
                return target;
            var g = info.SecondGrip(primaryLeft, out var grip) ? grip : held.Center();
            target = onGrip ? g : g + (g - Centre()).normalized * SecondHandOut;
            return target;
        }

        Vector3 Centre() =>
            HeldItemScale.ToVisual(
                held,
                held.transform.TransformPoint((info.BoundsMin + info.BoundsMax) * 0.5f)
            );

        // Every drawn point is read in the hold target's item frame, as vr.14b's Measure does: a main arm short of its
        // controller carries the item only as far as it reaches, which is not the second hand's seat.
        void Judge()
        {
            if (held == null || !driver.HeldTarget(out var tp, out var tr))
            {
                fails.Add(label + ": no hold target");
                return;
            }
            // DrawnFist reads zero without a drawn arm, which would pass as far off the item.
            if (!DrawnArm(c, free, out _, out _, out var hand))
            {
                fails.Add(label + ": no drawn arm");
                return;
            }
            var toTarget = Quaternion.Inverse(tr);
            float s = HeldItemScale.Factor(held);
            float Gap(Vector3 p)
            {
                var onItem =
                    held.transform.position + held.transform.rotation * (toTarget * (p - tp));
                return info.SurfaceGapWorld(HeldItemScale.FromVisual(held, onItem), out _, out _)
                    * s;
            }
            var rig = driver.HandRigOf(free);
            var drawnFist = DrawnFist(c, driver, free);
            float fist = Gap(drawnFist);
            // Where the hold seats the hand, beside where the arm drew it: an arm short of its seat is the pose's (#457).
            string seat = info.Aimed
                ? "no seat (a launcher: the join does not place its support hand)"
                : "no seat (the hold did not join)";
            if (driver.SecondHandSeat(out var seatBone, out var seatRot))
            {
                rig.ControllerToBone(out var offPos, out var offRot);
                var seatFist = seatBone - seatRot * (Quaternion.Inverse(offRot) * offPos);
                seat = F(
                    $"seat fist {Gap(seatFist):0.0000} m, drawn fist {Vector3.Distance(drawnFist, seatFist):0.0000} m off its seat"
                );
            }
            var drawn = DrawnHands.DrawnBone(hand.transform);
            float bone = Gap(drawn.position);
            var t = VRRig.Instance.Hand(free);
            rig.BoneFromController(t.position, t.rotation, out _, out var cr);
            float angle = Quaternion.Angle(drawn.rotation, cr);
            float tips = float.PositiveInfinity;
            if (rig.HasFingers)
                for (int f = 0; f < 5; f++)
                {
                    var joint = rig.Joint(f, 2);
                    if (joint != null)
                        tips = Mathf.Min(tips, Gap(DrawnHands.DrawnBone(joint).position));
                }
            float lag = Vector3.Distance(held.transform.position, tp);
            string line = F(
                $"{label}: fist {fist:0.000} m, bone {bone:0.000} m, fingertips {tips:0.000} m, item {lag:0.000} m off its hold, hand {angle:0} deg off its controller, surface {info.SurfaceSource}, {seat}; grip note {PhysicalInteraction.LastGripNote}"
            );
            Plugin.Log.LogInfo("[selftest] " + line);
            notes?.Add(line);
            // One fail per join, so a sweep's note gives each line once.
            string bad = !(LocalHold.TwoHand && PoseOf(c).TwoHandHold)
                ? "the join did not hold"
                : null;
            if (!(fist >= FistClearMin))
                bad =
                    (bad != null ? bad + ", " : "")
                    + F($"the fist under {FistClearMin:0.00} m off the item");
            if (bad != null)
                fails.Add(bad + ": " + line);
        }
    }
}
