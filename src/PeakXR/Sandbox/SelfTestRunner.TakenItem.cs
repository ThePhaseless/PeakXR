using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.509c-taken-item-caught</c> (#383): a long item taken out of a case, with something else where the hand carries
/// it, is at the hand in about a second.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>vr.509c: how long after its attach the item must be at the hand, seconds: the equip's own settle (0.5 s),
    /// <see cref="TakenItem.Hold"/>, and 0.4 s for the look's retry and a slow rig's frames.</summary>
    const float TakenSoon = 1.2f;

    /// <summary>vr.509c: how much of the rope shooter's far end the post takes, metres.</summary>
    const float PostCut = 0.15f;

    /// <summary>
    /// vr.509c, with each hand, on a level stand: an item is given to a hand low in front of the body and, within the
    /// equip's settle, shut in a case of six solid slabs, as the crash site's suitcase held it; the hand then goes up 1 m
    /// in 0.2 s to where a post is in the item's place. The RopeShooter (1.3 m) has the post in its last 0.15 m, as the palm
    /// was, with the line from the shoulder to its middle free; the Torch has it in its middle, which shuts that line.
    /// <see cref="TakenSoon"/> after its attach the item is as near its place as the post lets it and stays there for 1 s,
    /// on the near side of the post, and the hand comes to it before the weld takes it there. With the post gone it is on
    /// its pose within 2 s. Then a wall 0.03 m before its tip and the hand 0.4 m on into it for 1.5 s: an item the player
    /// presses on something keeps its weld and is put nowhere (#17). The slabs pass the holder's body, which stands partly
    /// in them.
    /// </summary>
    IEnumerator TakenItemCaughtStep()
    {
        var c = Character.localCharacter;
        var driver = AvatarPoseDriver.Of(c);
        if (!VRSession.Active || driver == null)
        {
            stepSkip = "flat play or no pose driver";
            yield break;
        }
        if (!AvatarConfig.Instance.RetargetItems)
        {
            stepSkip = "Avatar.RetargetItems off: the game's own hold, not PeakXR's";
            yield break;
        }
        var shooter = FindItem(SandboxActions.Items, "RopeShooter");
        var torch = FindItem(SandboxActions.Items, "Torch");
        if (shooter == null || torch == null)
        {
            stepSkip = "no RopeShooter or Torch item";
            yield break;
        }
        var made = new List<GameObject>();
        OnRestore(() =>
        {
            foreach (var prop in made)
                Remove(prop);
            FreeTurn(true);
            FreeTurn(false);
            driver.EquipWeldWatchUntil = null;
            RemoveTestSlab();
        });
        var notes = new List<string>();
        var fails = new List<string>();
        var rig = VRRig.Instance;
        yield return LevelStand(c, rig, "vr.509c", notes);
        if (!stepOk)
            yield break;
        // Its welds are judged at the end as vr.393's: each case's item rejoins its hand from the free carry about 0.25 m
        // off it, which the old rejoin closed by moving the hand in one write (#393). The slab holds the item back at that
        // rejoin, so its slip there is the slab's push and is logged, not judged.
        driver.ResetWeldMax();
        for (int i = 0; i < 4; i++)
        {
            bool middle = i >= 2;
            int tries = 0;
            do
            {
                yield return TakenItemCase(
                    c,
                    driver,
                    middle ? torch : shooter,
                    BothHands[i % 2],
                    middle,
                    made,
                    fails,
                    notes
                );
                foreach (var prop in made)
                    Remove(prop);
                made.Clear();
                if (!stepOk)
                    yield break;
                if (HeldItem() != null)
                    yield return DropHeld();
                Despawn();
                SweepNewItems();
            } while (takenLate && ++tries < 3);
            if (takenLate)
                fails.Add(
                    $"{(middle ? torch : shooter).name}, {HandName(BothHands[i % 2])}: harness, slow frames: the hand was up only after the equip had settled, 3 times"
                );
        }
        JudgeStepWelds("vr.509c", driver, slip: false);
        Conclude(fails, notes);
    }

    /// <summary>vr.509c: a slow frame put the hand up only after the equip had settled, so the case is made again.</summary>
    bool takenLate;

    IEnumerator TakenItemCase(
        Character c,
        AvatarPoseDriver driver,
        Item kind,
        bool left,
        bool middle,
        List<GameObject> made,
        List<string> fails,
        List<string> notes
    )
    {
        takenLate = false;
        string hand = $"{kind.name}, {HandName(left)}";
        var origin = VRRig.Instance.Origin;
        HeadFrame(out var head, out var forward, out var right);
        var side = left ? -right : right;
        HoldTurn(left, HandLook(forward, Vector3.up));
        var low = head + forward * 0.4f + side * 0.2f + Vector3.down * 0.75f;
        var high = head + forward * 0.25f + side * 0.25f + Vector3.up * 0.25f;
        yield return MoveTrack(left, low, 0.4f);
        yield return Wait(0.4f);
        // The equip places it for the hand the last item was in: for this one, with no hand change to wait out.
        LocalHold.ItemInLeftHand = left;
        // The low hand presses the item onto the stand's slab inside the equip's slip watch, and the slab's push read as
        // the weld's slip (0.22-0.89 m/s after the touch, once 2.64, against 0.01-0.07 before it): the watch ends at
        // that first touch, so a weld's own slip before it still fails.
        driver.EquipWeldWatchUntil = testSlab != null ? testSlab.GetComponent<Collider>() : null;
        yield return GiveAndHold(kind, left);
        if (!stepOk)
            yield break;
        var item = HeldItem();
        // The equip has turned the colliders on and welded it, and the weld's gate does not read it yet.
        yield return WaitFor(
            () =>
                item == null
                || (
                    SolidColliders(item).Count > 0
                    && !driver.HeldReleased
                    && driver.HeldItemGap is >= 0f and <= TakenItem.Arrived
                ),
            0.4f
        );
        if (
            item == null
            || SolidColliders(item).Count == 0
            || !ItemGrabShape.ColliderBox(
                item,
                item.transform.worldToLocalMatrix,
                out var min,
                out var max
            )
        )
        {
            fails.Add($"{hand}: harness, the item never reached the hand whole");
            yield break;
        }
        var box = new Bounds(((min + max) * 0.5f).U(), (max - min).U());
        MakeCase(item, box, made);
        PassHolder(c, made);
        // World points: the rig's origin moves with the body.
        var highWorld = origin.TransformPoint(high);
        yield return MoveTo(left, () => highWorld, 0.2f);
        // The pose the moved controller asks for is the driver's a frame later.
        yield return null;
        yield return new WaitForFixedUpdate();
        float at0 = c.data.sinceItemAttach;
        takenLate = at0 > 0.5f;
        if (takenLate)
            yield break;
        float gap0 = driver.HeldItemGap;
        if (!driver.HeldTarget(out var place, out var placeRot))
        {
            fails.Add($"{hand}: harness, no hand pose for the item");
            yield break;
        }
        // Its long way, from the grip to the tip.
        var size = item.transform.lossyScale;
        var local = Vector3.Scale(box.center, size);
        var along = placeRot * LongWay(local, Vector3.Scale(box.size, size), out float halfLong);
        var ahead = origin.TransformDirection(forward);
        var at = place + placeRot * local;
        // Across the item's middle it shuts the line from the shoulder too, so the weld may take the item anywhere.
        var post = MakeSlab(
            middle ? at : at + along * (halfLong - PostCut + 0.05f),
            Quaternion.LookRotation(ahead),
            new Vector3(0.1f, 1f, 0.1f)
        );
        made.Add(post);
        PassHolder(c, made);
        // How far back clears it: the cut, or half the item and half the post, and the way to the shoulder leans off it.
        float cut = middle
            ? 0.05f + HalfAlong(placeRot, Vector3.Scale(box.size, size), ahead)
            : PostCut;
        float near = 1.3f * cut + 2f * ItemFollow.BackStep;
        string harness =
            gap0 < near + ItemFollow.SnapGap
                ? F($"the item only {gap0:0.00} m from its place in the case")
            : !driver.PlaceShut(item) ? "the post does not cut the item at its place"
            : null;
        if (harness != null)
        {
            fails.Add($"{hand}: harness, {harness}; {driver.WeldWhy()}");
            yield break;
        }
        float came = -1f;
        float most = 0f;
        float farWeld = 0f;
        float undone = 0f;
        int puts = driver.SnapCount;
        float jump = 0f;
        float shove = 0f;
        bool free = false;
        string why = "";
        float end = TakenSoon + 1f;
        while (item != null && c.data.sinceItemAttach < end)
        {
            SetHand(left, origin.InverseTransformPoint(highWorld));
            // Measured now: the driver's own gap is from before a put it made in the same tick.
            float gap = driver.HeldTarget(out var now, out _)
                ? Vector3.Distance(item.rig.position, now)
                : float.PositiveInfinity;
            float since = c.data.sinceItemAttach;
            if (came < 0f && gap >= 0f && gap <= near)
                came = since;
            if (driver.SnapCount > puts)
            {
                undone = Mathf.Max(undone, gap);
                shove = Mathf.Max(
                    shove,
                    Vector3.ProjectOnPlane(c.refs.hip.Rig.linearVelocity, Vector3.up).magnitude
                );
                // The hand from the grip on the last frame before the weld took it there.
                if (driver.HeldReleased)
                    jump = driver.HeldHandToItem;
                free |= driver.HeldReleased;
            }
            if (since >= TakenSoon)
                most = Mathf.Max(most, gap);
            if (since > 0.5f && !driver.HeldReleased)
                farWeld = Mathf.Max(farWeld, gap);
            if (why.Length == 0 && since >= TakenSoon)
                why = driver.WeldWhy();
            yield return null;
        }
        string seen = F(
            $"{hand}: {gap0:0.00} m from its place in the case {at0:0.00} s after its attach, at the post (within {near:0.00} m) {(came < 0f ? "never" : F($"after {came:0.00} s"))}, put {driver.SnapCount - puts} time(s) and then at most {undone:0.00} m off, at most {most:0.00} m in the second from {TakenSoon:0.0} s, rejoined with the hand {jump:0.00} m from the grip (seen free {free}), the hip up to {shove:0.00} m/s, hand {driver.HeldHandToController:0.00} m from its controller"
        );
        notes.Add(seen);
        if (item == null)
        {
            fails.Add($"{hand}: the item left the hand");
            yield break;
        }
        if (came < 0f || came > TakenSoon || most > near + 0.05f)
            fails.Add(
                F(
                    $"{hand}: the taken item hung off the hand, {most:0.00} m, welded up to {farWeld:0.00} m off ({why})"
                )
            );
        if (jump > 0.5f)
            fails.Add(F($"{hand}: the weld jerked the hand {jump:0.00} m onto the item"));
        if (undone > near + 0.1f)
            fails.Add(F($"{hand}: put near the hand and pulled back {undone:0.00} m off"));
        float past =
            Vector3.Dot(item.Center() - post.transform.position, ahead)
            + HalfAlong(item.rig.rotation, Vector3.Scale(box.size, size), ahead);
        if (came >= 0f && past > 0f)
            fails.Add(F($"{hand}: the item reaches {past:0.00} m past the post's middle"));
        foreach (var prop in made)
            Remove(prop);
        made.Clear();
        bool OnPose() =>
            item != null
            && !driver.HeldReleased
            && driver.HeldTarget(out var pose, out _)
            && Vector3.Distance(item.transform.position, pose) <= 0.05f;
        yield return WaitFor(OnPose, 2f);
        if (!OnPose())
        {
            fails.Add($"{hand}: not back on its pose with the post gone ({driver.WeldWhy()})");
            yield break;
        }
        // Pressed on a wall by the player: kept, as before.
        driver.HeldTarget(out place, out placeRot);
        along = placeRot * LongWay(local, Vector3.Scale(box.size, size), out halfLong);
        var tip = place + placeRot * local + along * halfLong;
        var wall = MakeSlab(
            tip + along * 0.08f,
            Quaternion.LookRotation(along),
            new Vector3(1f, 1f, 0.1f)
        );
        made.Add(wall);
        PassHolder(c, made);
        int snaps = driver.SnapCount;
        bool let = false;
        float lag = 0f;
        var into = highWorld + along * 0.4f;
        float start = Now;
        while (item != null && Now - start < 1.5f)
        {
            SetHand(
                left,
                origin.InverseTransformPoint(Vector3.Lerp(highWorld, into, (Now - start) / 0.2f))
            );
            let |= driver.HeldReleased;
            lag = Mathf.Max(lag, driver.HeldItemGap);
            yield return null;
        }
        snaps = driver.SnapCount - snaps;
        notes.Add(
            F(
                $"{hand} pressed on a wall: {lag:0.00} m off its place, let go {let}, put {snaps} time(s)"
            )
        );
        if (snaps > 0 || let)
            fails.Add(
                $"{hand}: the item pressed on a wall was {(snaps > 0 ? "put somewhere" : "let go")} ({driver.WeldWhy()})"
            );
    }

    /// <summary>The long axis of the item's box (item frame, scaled) pointing away from its pivot, the grip's end.</summary>
    static Vector3 LongWay(Vector3 centre, Vector3 size, out float half)
    {
        int axis = 0;
        for (int i = 1; i < 3; i++)
        {
            if (size[i] > size[axis])
                axis = i;
        }
        half = 0.5f * size[axis];
        var way = Vector3.zero;
        way[axis] = centre[axis] < 0f ? -1f : 1f;
        return way;
    }

    /// <summary>Half of what a box of <paramref name="size"/>, turned by <paramref name="turn"/>, takes up along a unit
    /// direction.</summary>
    static float HalfAlong(Quaternion turn, Vector3 size, Vector3 along)
    {
        var d = Quaternion.Inverse(turn) * along;
        return 0.5f * (Mathf.Abs(d.x) * size.x + Mathf.Abs(d.y) * size.y + Mathf.Abs(d.z) * size.z);
    }

    /// <summary>Six solid slabs, 0.1 m thick, 0.02 m off the item's box (item frame) on every side.</summary>
    static void MakeCase(Item item, Bounds box, List<GameObject> made)
    {
        const float thick = 0.1f;
        var frame = item.transform;
        var half =
            Vector3.Scale(box.extents, frame.lossyScale) + Vector3.one * (0.02f + 0.5f * thick);
        var middle = frame.TransformPoint(box.center);
        for (int axis = 0; axis < 3; axis++)
        {
            var size = 2f * half + Vector3.one * thick;
            size[axis] = thick;
            var off = Vector3.zero;
            off[axis] = half[axis];
            made.Add(MakeSlab(middle + frame.rotation * off, frame.rotation, size));
            made.Add(MakeSlab(middle - frame.rotation * off, frame.rotation, size));
        }
    }

    /// <summary>The test props touch no part of <paramref name="c"/>'s body: only the item meets them.</summary>
    static void PassHolder(Character c, List<GameObject> props)
    {
        foreach (var body in c.refs.ragdoll.partList)
        {
            foreach (var part in body.GetComponentsInChildren<Collider>())
            {
                foreach (var prop in props)
                    Physics.IgnoreCollision(part, prop.GetComponent<Collider>());
            }
        }
    }
}
