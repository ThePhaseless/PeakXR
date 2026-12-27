using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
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

    /// <summary>How far before the shoulders' middle vr.14f carries the grips, metres. The join then draws the free hand
    /// up to 0.08 m back out of the item and its look at the grip leans the shoulders about 0.07 m forward: this keeps
    /// the seat outside the arm's fold (<c>BodyClearance.MinReach</c>, 0.25 m on the scout).</summary>
    const float SecondHandAhead = 0.40f;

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

    /// <summary>
    /// #457: an item held in the <paramref name="left"/> hand turned about world up until its grips lie square across
    /// the chest and carried <see cref="SecondHandAhead"/> before it, as <see cref="BookBeforeChest"/> carries a book,
    /// until the main bone and the drawn second grip are each within <see cref="BookChestReach"/> of their own shoulder,
    /// at most 3 carries: from the natural hold the drawn arms of a two-hand hold ended 0.1-0.2 m short of the seat.
    /// Logs both distances at the end under <paramref name="label"/>:
    /// the join then looks at the grip, and the body that follows can take a hand out of reach again.
    /// </summary>
    IEnumerator CarryInReach(
        Character c,
        AvatarPoseDriver driver,
        ItemHoldInfo info,
        bool left,
        string label
    )
    {
        HoldTurn(left, Script(left).Rotation);
        float main = float.NaN,
            other = float.NaN;
        int carries = 0;
        while (carries < 3 && info.SecondGrip(left, out var grip))
        {
            carries++;
            Vector3 l = ReachShoulder(c, driver, true),
                r = ReachShoulder(c, driver, false);
            // Square across the chest: at the natural turn one grip came 0.15 m from its shoulder, inside the arm's fold.
            yield return TurnBookAlong(left, grip - BoneNow(left), left ? r - l : l - r);
            if (!info.SecondGrip(left, out grip))
                break;
            var ahead = Vector3.Cross(Flat(r - l), Vector3.up);
            var chest = (l + r) * 0.5f + ahead * SecondHandAhead;
            var bone = chest - (grip - BoneNow(left)) * 0.5f;
            // Straight ahead at that height, as BookHandsInReach: the chest lies under the eyes, and a look at it turns
            // the body.
            var look = VRRig.Instance.Head.position + ahead * 0.5f;
            look.y = chest.y;
            LookAtPoint(look);
            yield return MoveTo(left, () => ControllerFor(left, bone), 0.4f);
            yield return GlanceSettled(1f);
            yield return Wait(0.3f);
            main = Vector3.Distance(BoneNow(left), ReachShoulder(c, driver, left));
            other = info.SecondGrip(left, out grip)
                ? Vector3.Distance(grip, ReachShoulder(c, driver, !left))
                : float.NaN;
            if (main <= BookChestReach && other <= BookChestReach)
                break;
        }
        Plugin.Log.LogInfo(
            F(
                $"[selftest] {label}: after {carries} carries before the chest, main bone {main:0.00} m, second grip {other:0.00} m from their shoulders"
            )
        );
    }

    /// <summary>Set by <see cref="SecondHandJoin"/>: the free hand joined the held item within 2 s of closing.</summary>
    bool secondHandJoined;

    /// <summary>
    /// vr.14e and vr.14f (#452): the free hand of a <paramref name="primaryLeft"/> hold, opened and turned so its fist
    /// points at the held item's drawn centre, closes with its bone on the drawn second grip (or
    /// <see cref="SecondHandOut"/> out from it, away from the centre); once joined, its drawn fist, bone and fingertips
    /// are read off the item and the fist must be at least <see cref="FistClearMin"/> off, against the drawn surface as
    /// it lay when the hands joined; the live gap is printed beside it. Leaves the hand closed:
    /// the caller shoots, passes or opens it. <paramref name="notes"/> may be null. With <paramref name="unreached"/>
    /// (vr.14f), a join with either hand bone over <see cref="BookTwoHandReach"/> from its shoulder at the read is
    /// listed there instead of having its fist judged.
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
        List<string> fails,
        List<string> unreached = null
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
        // The hold seats the hand once, as it joins. The game may move the mesh in the item afterwards (ScoutsHonor bobs):
        // the mesh's place now is kept, to judge the fist against the surface it was seated on.
        var seatMesh =
            held == null ? null
            : held.mainRenderer != null ? held.mainRenderer.transform
            : held.transform;
        var itemToMesh =
            seatMesh != null
                ? seatMesh.worldToLocalMatrix * held.transform.localToWorldMatrix
                : Matrix4x4.identity;
        if (!secondHandJoined)
            fails.Add($"{label}: did not join; grip note {PhysicalInteraction.LastGripNote}");
        else
        {
            // The seat is set as the hands join; ScoutsHonor's gap read 0.012-0.016 m different 0.6 s later.
            yield return Wait(0.1f);
            string atJoin = SeatNow();
            yield return Wait(0.5f);
            Judge(atJoin);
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
        // controller carries the item only as far as it reaches, which is not the second hand's seat. With asJoined, off
        // the drawn surface as it lay at the join; the colliders need not move with the mesh, so they are read live.
        float Gap(Vector3 p, bool asJoined = false)
        {
            if (held == null || !driver.HeldTarget(out var tp, out var tr))
                return float.NaN;
            var onItem =
                held.transform.position
                + held.transform.rotation * (Quaternion.Inverse(tr) * (p - tp));
            var world = HeldItemScale.FromVisual(held, onItem);
            float gap = info.SurfaceGapWorld(world, out _, out bool onTable);
            if (asJoined && onTable && seatMesh != null)
                gap = info.SurfaceGapWorld(
                    seatMesh.TransformPoint(
                        itemToMesh.MultiplyPoint3x4(held.transform.InverseTransformPoint(world))
                    ),
                    out _,
                    out _
                );
            return gap * HeldItemScale.Factor(held);
        }

        // Where the hold seats the free fist; false when it did not join.
        bool SeatFist(out Vector3 fist)
        {
            bool seated = driver.SecondHandSeat(out var seatBone, out var seatRot);
            driver.HandRigOf(free).ControllerToBone(out var offPos, out var offRot);
            fist = seatBone - seatRot * (Quaternion.Inverse(offRot) * offPos);
            return seated;
        }

        // The seat's gap beside the drawn mesh's place in the item: a mesh that moves in the item after the join leaves
        // the seat behind.
        string SeatNow()
        {
            if (held == null || !SeatFist(out var seatFist))
                return "no seat";
            var item = held.transform;
            var mesh = held.mainRenderer != null ? held.mainRenderer.transform : item;
            var turn = (Quaternion.Inverse(item.rotation) * mesh.rotation).eulerAngles;
            return F(
                $"{Gap(seatFist):0.0000} m with {mesh.name} at {item.InverseTransformPoint(mesh.position):F4} turned {turn:F1} deg"
            );
        }

        float FromShoulder(bool left) =>
            Vector3.Distance(BoneNow(left), ReachShoulder(c, driver, left));

        void Judge(string atJoin)
        {
            if (held == null || !driver.HeldTarget(out var tp, out _))
            {
                fails.Add(label + ": no hold target");
                return;
            }
            // DrawnFist reads zero without a drawn arm, which would pass as far off the item.
            if (!DrawnArm(c, free, out var upper, out var fore, out var hand))
            {
                fails.Add(label + ": no drawn arm");
                return;
            }
            var rig = driver.HandRigOf(free);
            var drawnFist = DrawnFist(c, driver, free);
            float fist = Gap(drawnFist, asJoined: true);
            // Where the hold seats the hand, beside where the arm drew it: an arm short of its seat is the pose's (#457).
            string seat = info.Aimed
                ? "no seat (a launcher: the join does not place its support hand)"
                : "no seat (the hold did not join)";
            if (SeatFist(out var seatFist) && driver.SecondHandSeat(out var seatBone, out _))
            {
                // The arm is solved from its own ragdoll shoulder, not the ghost's (FromShoulder): a seat inside its shut
                // fold keeps the drawn hand off it by at least the shortfall.
                var shoulder = upper.transform.position;
                float upperLength = Vector3.Distance(shoulder, fore.transform.position),
                    foreLength = Vector3.Distance(fore.transform.position, hand.transform.position),
                    toSeat = Vector3.Distance(shoulder, seatBone);
                seat = F(
                    $"seat fist {Gap(seatFist):0.0000} m, drawn fist {Vector3.Distance(drawnFist, seatFist):0.0000} m off its seat, seat bone {toSeat:0.000} m from the arm's own shoulder (folds shut at {BodyClearance.ShutReach(upperLength, foreLength):0.000} m, fold shortfall {BodyClearance.FoldShortfall(upperLength, foreLength, toSeat):0.000} m)"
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
            float mainFar = FromShoulder(primaryLeft),
                freeFar = FromShoulder(free);
            string line = F(
                $"{label}: fist {fist:0.000} m off the surface as joined ({Gap(drawnFist):0.000} m live), bone {bone:0.000} m, fingertips {tips:0.000} m, item {lag:0.000} m off its hold, hand {angle:0} deg off its controller, surface {info.SurfaceSource}, {seat}; seat at the join {atJoin}, at the read {SeatNow()}; main bone {mainFar:0.00} m, free bone {freeFar:0.00} m from their shoulders; grip note {PhysicalInteraction.LastGripNote}"
            );
            Plugin.Log.LogInfo("[selftest] " + line);
            notes?.Add(line);
            // One fail per join, so a sweep's note gives each line once.
            string bad = !(LocalHold.TwoHand && PoseOf(c).TwoHandHold)
                ? "the join did not hold"
                : null;
            // Past the drawn arm's reach the fist is the pose's, not the hold's (#457): listed, not judged.
            if (unreached != null && !(Mathf.Max(mainFar, freeFar) <= BookTwoHandReach))
                unreached.Add(line);
            else if (!(fist >= FistClearMin))
                bad =
                    (bad != null ? bad + ", " : "")
                    + F($"the fist under {FistClearMin:0.00} m off the item");
            if (bad != null)
                fails.Add(bad + ": " + line);
        }
    }
}
