using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>vr.596: the main grip the player chooses (Core <see cref="GripAlong"/>, the Cursed Skull's jaw), in each
/// hand: a skewer choked up where the hand closed, a stick kept where the new hand took it at a hand change, and the
/// skull held palm up under the jaw.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Most the join's second grip may sit off <c>ItemHoldInfo.SecondSpotHold</c> fed the join's own hand
    /// bone, metres: one rule (SecondSpotHold) places both the ring and the join.</summary>
    const float JoinSpotSlack = 0.01f;

    /// <summary>Most the ring may sit off where the hand joined, metres: the ring reads the controller, the join the
    /// hand bone, which differ by the wrist offset along the line.</summary>
    const float RingJoinSlack = 0.10f;

    /// <summary>Most the palm under the skull's jaw may face off the skull's up, degrees.</summary>
    const float JawPalmDegrees = 30f;

    /// <summary>How far the wire choice may be off the one the test measured, centimetres (rounding).</summary>
    const int ChoiceSlackCm = 1;

    /// <summary>
    /// vr.596, with <c>UI.ActionHints</c> on (put back after) and no use reaching the game
    /// (<see cref="SelfTestInputPatch.BlockUse"/>: the skull kills its holder). In the right hand, then the left:
    /// <list type="bullet">
    /// <item>each <see cref="GripAlong"/> skewer (<c>AtPickup</c>), held still in the air, grabbed with the hand bone
    /// 60% of the way along its main line toward its farther end: within 3 s <see cref="LocalHold.GripChoice"/> is the
    /// centimetres the test measured from that bone (±1), and the held hand passes <see cref="GripChoiceHold"/>;</item>
    /// <item>each of the eight items given and held naturally, the free hand closing at the middle of its second-grip
    /// line and the main hand opening (the hand change, HoldHands): the choice is the joined grip's centimetres from
    /// the new hand's default (±1), and the new hand passes <see cref="GripChoiceHold"/>. The old hand then comes back
    /// to its own default grip: the ring is drawn there, closing on the ring joins, the join's grip equals
    /// <c>ItemHoldInfo.SecondSpotHold</c> fed the join's own hand bone within <see cref="JoinSpotSlack"/>, and the ring
    /// lay within <see cref="RingJoinSlack"/> of it;</item>
    /// <item>the Cursed Skull, held still, grabbed with the hand bone on its jaw grip: the choice is 1, the hand on the
    /// jaw (<c>HoldPivot</c>) and its palm within <see cref="JawPalmDegrees"/> of the skull's up.</item>
    /// </list>
    /// An item that takes no second hand (rightHandOnly) has no hand change: noted. Shot per item, hand and phase.
    /// </summary>
    IEnumerator GripChoiceStep()
    {
        var hints = AffordanceFeature.ActionHints;
        bool ring = Affordance.Enabled && hints != null;
        if (ring)
        {
            bool wasHints = hints.Value;
            OnRestore(() => hints.Value = wasHints);
            hints.Value = true;
        }
        bool wasBlock = SelfTestInputPatch.BlockUse;
        OnRestore(() => SelfTestInputPatch.BlockUse = wasBlock);
        SelfTestInputPatch.BlockUse = true;
        var all = new List<Item>(SandboxActions.Items);
        var notes = new List<string>();
        var failures = new List<string>();
        // Each pass's dropped copy is removed after it, so nothing but the next item sits at the hand spot.
        SnapshotItems();
        foreach (var itemName in GripAlong.Items)
        {
            // Exact: a missing Glizzy must not resolve to Glizzy_CattailVariant.
            var pick = FindItem(all, itemName);
            if (pick == null || !string.Equals(pick.name, itemName, StringComparison.Ordinal))
            {
                failures.Add(itemName + " not in the database");
                continue;
            }
            GripAlong.TryGet(itemName, out var line);
            for (int h = 0; h < 2; h++)
            {
                bool left = h == 1;
                if (line.AtPickup)
                {
                    yield return ChokeUpPass(pick, left, notes, failures);
                    SweepNewItems();
                    if (!stepOk)
                    {
                        AbortNote(failures);
                        yield break;
                    }
                }
                yield return GiveAndHold(pick);
                if (!stepOk)
                {
                    AbortNote(failures);
                    yield break;
                }
                LocalHold.ItemInLeftHand = left;
                LocalHold.TwoHand = false;
                yield return Wait(0.8f);
                yield return HandChangePass(itemName, left, ring, notes, failures);
                yield return ReleaseHeld();
                SweepNewItems();
                yield return GripTo(false, 0f, 0.05f);
                yield return GripTo(true, 0f, 0.05f);
            }
        }
        var skull = FindItem(all, "Cursed Skull");
        if (skull != null && GripMove.JawParked && GripMove.TryGetJaw(skull.name, out _))
            notes.Add(
                "Cursed Skull: the jaw grip is parked (GripMove.JawParked, #221), not judged"
            );
        else if (skull == null || !GripMove.TryGetAlt(skull.name, out _))
            failures.Add("Cursed Skull not in the database or has no jaw grip");
        else
        {
            for (int h = 0; h < 2; h++)
            {
                yield return JawPass(skull, h == 1, notes, failures);
                SweepNewItems();
                if (!stepOk)
                {
                    AbortNote(failures);
                    yield break;
                }
            }
        }
        if (!ring)
            notes.Add("ui.affordance not installed: the ring not judged");
        if (failures.Count > 0)
            Fail(string.Join("; ", failures) + "; all: " + string.Join("; ", notes));
        else
            stepNote = string.Join("; ", notes);
    }

    /// <summary>A skewer held still before the <paramref name="left"/> hand, grabbed choked up.</summary>
    IEnumerator ChokeUpPass(Item prefab, bool left, List<string> notes, List<string> failures)
    {
        string item = prefab.name + (left ? " left" : " right") + " choke-up";
        var world = SpawnTestItem(prefab.name, HandSpot(left));
        if (world == null)
            yield break;
        var info = new ItemHoldInfo();
        yield return WaitFor(
            () => info.Bind(world) && info.MainLine(left, out _, out _, out _),
            2f
        );
        if (!info.MainLine(left, out var u, out float lo, out float hi))
        {
            failures.Add(item + ": no main line on the item at rest");
            Discard(world);
            yield break;
        }
        float a = 0.6f * (Mathf.Abs(hi) >= Mathf.Abs(lo) ? hi : lo);
        if (Mathf.Abs(a) < 0.03f)
        {
            failures.Add(
                F($"{item}: main line {lo:0.000} to {hi:0.000} m leaves no room to choke up")
            );
            Discard(world);
            yield break;
        }
        var grip = info.HoldLocal(info.GripLocal, left, primaryGrip: true);
        var target = world.transform.TransformPoint(grip + a * u);
        yield return CloseBoneOn(left, world, target);
        if (!stepOk)
            yield break;
        if (closeMiss != null)
        {
            failures.Add($"{item}: {closeMiss}");
            Discard(world);
            yield return GripTo(left, 0f, 0.05f);
            yield break;
        }
        // The bone where the grip closed, in the item's frame: what the choice must follow.
        var bone = world.transform.InverseTransformPoint(BoneNow(left));
        sbyte expected = GripAlong.ToWire(GripAlong.Along(bone.N(), grip.N(), u.N(), lo, hi));
        float press = Now;
        yield return WaitFor(() => Holding(prefab) && LocalHold.ItemInLeftHand == left, 1.5f);
        if (!Holding(prefab) || LocalHold.ItemInLeftHand != left)
        {
            failures.Add(
                item + ": not in that hand after the grab; " + PhysicalInteraction.LastGripNote
            );
            yield return ReleaseHeld();
            Discard(world);
            yield return GripTo(left, 0f, 0.05f);
            yield break;
        }
        yield return WaitFor(() => LocalHold.GripChoice != 0, 3f - (Now - press));
        float landed = Now - press;
        var line = F(
            $"{item}: aimed {a:0.000} m along, closed {GripAlong.FromWire(expected):0.00} m, choice {LocalHold.GripChoice} cm {landed:0.00} s after the press"
        );
        if (expected == 0)
            failures.Add("hand not posed off the default grip: " + line);
        else if (Mathf.Abs(LocalHold.GripChoice - expected) > ChoiceSlackCm)
            failures.Add(F($"{line}, expected {expected} cm"));
        yield return GripChoiceHold(item, left, failures, s => line += s);
        yield return ShotAt(
            $"vr-596-{SweepFileName(prefab.name)}-{(left ? "L" : "R")}-choke",
            HeldItem() != null ? HeldItem().Center() : target
        );
        Plugin.Log.LogInfo("[selftest] vr.596 " + line);
        notes.Add(line);
        yield return ReleaseHeld();
        yield return GripTo(left, 0f, 0.05f);
        FreeTurn(left);
        yield return Wait(0.4f);
    }

    /// <summary>The item in the <paramref name="left"/> hand handed to the other at the middle of its second-grip line,
    /// then joined again by the hand that let go.</summary>
    IEnumerator HandChangePass(
        string name,
        bool left,
        bool ring,
        List<string> notes,
        List<string> failures
    )
    {
        bool to = !left;
        var c = Character.localCharacter;
        var driver = AvatarPoseDriver.Of(c);
        var held = HeldItem();
        var info = new ItemHoldInfo();
        string item = name + (left ? " left" : " right") + " hand change";
        if (held == null || driver == null || !info.Bind(held))
        {
            failures.Add(item + ": not in hand");
            yield break;
        }
        var rest = Script(to).Position;
        yield return GripTo(to, 0f, 0.05f);
        yield return GripTo(left, 1f, 0.1f);
        yield return HoldNaturally(left);
        yield return WaitFor(() => info.MainLine(to, out _, out _, out _), 2f);
        if (!info.MainLine(to, out var u, out float lo, out float hi))
        {
            failures.Add(item + ": no main line");
            yield break;
        }
        // The middle of the line the free hand takes; an item without one, half way out along the main line.
        var p = info.SecondLineHold(left, out var la, out var lb)
            ? (la + lb) * 0.5f
            : info.HoldLocal(info.GripLocal, left, primaryGrip: true)
                + 0.5f * (Mathf.Abs(hi) >= Mathf.Abs(lo) ? hi : lo) * u;
        Vector3 At(Vector3 local) =>
            HeldItemScale.ToVisual(held, held.transform.TransformPoint(local));
        LookAtPoint(At(p));
        yield return CloseBoneOn(to, null, At(p));
        yield return WaitFor(() => LocalHold.TwoHand, 2f);
        if (!LocalHold.TwoHand)
        {
            if (!ItemHoldTable.AcceptsSecondHand(info.Profile.Handedness, !held.rightHandOnly))
                notes.Add(item + ": takes no second hand (rightHandOnly), no hand change");
            else
                failures.Add(item + ": the free hand closing at the line's middle did not join");
            yield return GripTo(to, 0f, 0.05f);
            FreeTurn(to);
            yield break;
        }
        yield return Wait(0.3f);
        // The grip the new main hand keeps, read while still joined, as the hand change reads it.
        bool hadGrip = driver.SecondGripItemLocal(out var kept, out _);
        sbyte expected = hadGrip
            ? GripAlong.ToWire(
                GripAlong.Along(
                    kept.N(),
                    info.HoldLocal(info.GripLocal, to, primaryGrip: true).N(),
                    u.N(),
                    lo,
                    hi
                )
            )
            : (sbyte)0;
        yield return GripTo(left, 0f, 0.2f);
        yield return WaitFor(() => LocalHold.ItemInLeftHand == to, 1f);
        var line = F(
            $"{item}: closed {Vector3.Dot(p - info.HoldLocal(info.GripLocal, to, primaryGrip: true), u):0.000} m along, joined grip {(hadGrip ? "read" : "missing")}, choice {LocalHold.GripChoice} cm (expected {expected})"
        );
        if (LocalHold.ItemInLeftHand != to || !ReferenceEquals(HeldItem(), held))
        {
            failures.Add(item + ": the main hand opening did not hand the item over: " + line);
            FreeTurn(to);
            yield break;
        }
        FreeTurn(to);
        if (!hadGrip)
            failures.Add(
                item + ": no joined grip to keep (AvatarPoseDriver.SecondGripItemLocal): " + line
            );
        else if (Mathf.Abs(LocalHold.GripChoice - expected) > ChoiceSlackCm)
            failures.Add(line);
        else if (expected == 0)
            line += " (the middle lies on the new hand's default grip)";
        yield return GripChoiceHold(item, to, failures, s => line += s);
        yield return ShotAt(
            $"vr-596-{SweepFileName(name)}-{(left ? "L" : "R")}-changed",
            At(info.HoldPivot(to))
        );

        // The hand that let go comes back to its own default grip, open: the ring, then the join.
        var back = info.HoldLocal(info.GripLocal, left, primaryGrip: true);
        HoldTurn(left, Script(left).Rotation);
        yield return MoveTo(left, () => ControllerFor(left, At(back)), 0.4f);
        yield return Wait(0.5f);
        Vector3? ringLocal = null;
        if (ring)
        {
            if (AffordanceRuntime.GripRingDrawn(left, out var centre, out _))
            {
                ringLocal = held.transform.InverseTransformPoint(
                    HeldItemScale.FromVisual(held, centre)
                );
                yield return MoveTo(left, () => At(ringLocal.Value), 0.2f);
            }
            else
                failures.Add(item + ": no ring with the hand that let go back at its grip");
        }
        yield return GripTo(left, 1f, 0.1f);
        yield return WaitFor(() => LocalHold.TwoHand, 2f);
        if (!LocalHold.TwoHand || !driver.SecondGripItemLocal(out var grip, out var query))
            failures.Add(
                $"{item}: the hand that let go did not join again ({PhysicalInteraction.LastGripNote})"
            );
        else
        {
            info.SecondSpotHold(to, query, out var spot);
            float off = Vector3.Distance(spot, grip);
            line += F($"; rejoined, spot rule {off:0.000} m off the join");
            if (off > JoinSpotSlack)
                failures.Add(
                    F($"{item}: join {off:0.000} m off SecondSpotHold fed its own hand bone")
                );
            if (ringLocal.HasValue)
            {
                float ringOff = Vector3.Distance(At(ringLocal.Value), At(grip));
                line += F($", ring {ringOff:0.000} m off it");
                if (ringOff > RingJoinSlack)
                    failures.Add(F($"{item}: ring {ringOff:0.000} m off where the hand joined"));
            }
            yield return ShotAt(
                $"vr-596-{SweepFileName(name)}-{(left ? "L" : "R")}-rejoined",
                At(grip)
            );
        }
        // A parasol's free hand takes the shaft on either side of the main hand (GripAlong SecondAbove): a hand
        // 0.25 m along the shaft each way closes on its own side of the main fist.
        if (GripAlong.TryGet(name, out var along) && along.SecondAbove)
        {
            var pivot = info.HoldPivot(to);
            info.SecondSpotHold(to, pivot + 0.25f * u, out var above);
            info.SecondSpotHold(to, pivot - 0.25f * u, out var below);
            float ta = Vector3.Dot(above - pivot, u);
            float tb = Vector3.Dot(below - pivot, u);
            line += F($"; shaft spots {ta:0.000} / {tb:0.000} m along from the main fist");
            if (!(ta > 0f && tb < 0f))
                failures.Add(
                    F(
                        $"{item}: the free hand does not take the shaft on both sides of the main hand (spots {ta:0.000} / {tb:0.000} m along)"
                    )
                );
        }
        yield return GripTo(left, 0f, 0.05f);
        FreeTurn(left);
        yield return MoveTrack(left, rest, 0.3f);
        yield return WaitFor(() => !LocalHold.TwoHand, 1f);
        Plugin.Log.LogInfo("[selftest] vr.596 " + line);
        notes.Add(line);
    }

    /// <summary>The Cursed Skull held still before the <paramref name="left"/> hand, grabbed under its jaw.</summary>
    IEnumerator JawPass(Item prefab, bool left, List<string> notes, List<string> failures)
    {
        string item = prefab.name + (left ? " left" : " right") + " jaw";
        var world = SpawnTestItem(prefab.name, HandSpot(left));
        if (world == null)
            yield break;
        var info = new ItemHoldInfo();
        yield return WaitFor(() => info.Bind(world) && info.FitReady, 2f);
        var rightRig = HandRig.Built(false);
        if (!info.FitReady || rightRig == null || !GripMove.TryGetAlt(world.name, out var jaw))
        {
            failures.Add(item + ": no fit on the skull at rest");
            Discard(world);
            yield break;
        }
        // The jaw grip's hand bone as ItemHoldInfo seats it (tilted off the forearm when it must be), in the right
        // frame, then this hand's hold.
        if (!info.JawBone(out var jawBone))
        {
            failures.Add(
                item
                    + ": the fit refused the jaw grip (see the [avatar] grip choice ... jaw dropped line)"
            );
            Discard(world);
            yield break;
        }
        // Independent of the fit: the palm-up controller on the jaw point puts the bone at the wrist offset from it,
        // and the fit's tilt about the fist can turn that offset by at most its cap.
        rightRig.ControllerToBone(out var lp, out _);
        var plain = jaw.Point(info.BoundsMin.N(), info.BoundsMax.N()).U() + jaw.Rotation.U() * lp;
        float seat = Vector3.Distance(jawBone, plain);
        float seatMax =
            2f * lp.magnitude * Mathf.Sin(0.5f * GripMove.TiltMaxDegrees * Mathf.Deg2Rad) + 0.002f;
        if (seat > seatMax)
            failures.Add(
                F(
                    $"{item}: the fitted jaw bone sits {seat:0.000} m off the jaw point's > {seatMax:0.000}"
                )
            );
        var target = world.transform.TransformPoint(
            info.HoldLocal(jawBone, left, primaryGrip: true)
        );
        yield return CloseBoneOn(left, world, target);
        if (!stepOk)
            yield break;
        if (closeMiss != null)
        {
            failures.Add($"{item}: {closeMiss}");
            Discard(world);
            yield return GripTo(left, 0f, 0.05f);
            yield break;
        }
        float press = Now;
        yield return WaitFor(() => Holding(prefab) && LocalHold.ItemInLeftHand == left, 1.5f);
        if (!Holding(prefab) || LocalHold.ItemInLeftHand != left)
        {
            failures.Add(
                item + ": not in that hand after the grab; " + PhysicalInteraction.LastGripNote
            );
            yield return ReleaseHeld();
            Discard(world);
            yield return GripTo(left, 0f, 0.05f);
            yield break;
        }
        yield return WaitFor(() => LocalHold.GripChoice == 1, 3f - (Now - press));
        var line = F($"{item}: choice {LocalHold.GripChoice} {Now - press:0.00} s after the press");
        if (LocalHold.GripChoice != 1)
            failures.Add(
                line
                    + " (expected 1: the jaw; a [avatar] grip choice ... jaw dropped line means the fit refused it)"
            );
        yield return GripChoiceHold(item, left, failures, s => line += s);
        var c = Character.localCharacter;
        var driver = AvatarPoseDriver.Of(c);
        var held = HeldItem();
        var rig = driver != null ? driver.HandRigOf(left) : null;
        if (held != null && rig != null)
        {
            // The palm as GripMove.PalmUp turns it: the drawn bone's grip frame (bone = grip * lr), out of the palm.
            rig.ControllerToBone(out _, out var lr);
            var body = c.refs
                .ragdoll
                .partDict[left ? BodypartType.Hand_L : BodypartType.Hand_R]
                .Rig;
            var bone = DrawnHands.DrawnBone(body.transform);
            var palm = bone.rotation * Quaternion.Inverse(lr) * GripFrame.Palm(left).U();
            float angle = Vector3.Angle(palm, held.transform.up);
            line += F($", palm {angle:0} deg off the skull's up");
            if (angle > JawPalmDegrees)
                failures.Add(
                    F($"{item}: palm {angle:0} deg off the skull's up > {JawPalmDegrees:0}")
                );
        }
        else
            failures.Add(item + ": no drawn hand rig to read the palm");
        yield return ShotAt(
            $"vr-596-Cursed-Skull-{(left ? "L" : "R")}-jaw",
            held != null ? held.Center() : target
        );
        Plugin.Log.LogInfo("[selftest] vr.596 " + line);
        notes.Add(line);
        yield return ReleaseHeld();
        yield return GripTo(left, 0f, 0.05f);
        FreeTurn(left);
        yield return Wait(0.4f);
    }

    /// <summary>
    /// The held item in the <paramref name="left"/> hand on its chosen grip, judged as vr.504 judges a hold: held all
    /// through 1.5 s (not thrown off); past a 0.5 s settle the ragdoll hand within <see cref="HoldSweep.MaxHandLag"/>
    /// of its controller (while the driver's weld holds it); within 2 s the drawn hand bone within
    /// <see cref="HoldSweep.MaxHandOff"/> of <c>ItemHoldInfo.HoldPivot</c>; and the fist on the item (vr.504's gap
    /// clause).
    /// </summary>
    static IEnumerator GripChoiceHold(
        string item,
        bool left,
        List<string> failures,
        Action<string> note
    )
    {
        var c = Character.localCharacter;
        var driver = AvatarPoseDriver.Of(c);
        var held = HeldItem();
        var info = new ItemHoldInfo();
        if (held == null || driver == null || !info.Bind(held))
        {
            failures.Add(item + ": not in hand to judge");
            yield break;
        }
        bool kept = true;
        float lag = 0f;
        for (float start = Now; Now - start < 1.5f; )
        {
            kept &= ReferenceEquals(HeldItem(), held) && LocalHold.ItemInLeftHand == left;
            if (Now - start > 0.5f && driver.HeldTarget(out _, out _))
                lag = Mathf.Max(lag, driver.HeldHandLag);
            yield return null;
        }
        if (!kept || held == null)
        {
            failures.Add(item + ": left the hand on its chosen grip");
            yield break;
        }
        float Off() =>
            Vector3.Distance(
                DrawnHandBone(c, left),
                held.transform.TransformPoint(info.HoldPivot(left))
            );
        yield return WaitFor(() => Off() <= HoldSweep.MaxHandOff, 2f);
        float off = Off();
        var read = SweepRead(c, driver, held, info, left, 0f, null, out _, out _).R;
        float limit = ArmPoseJudge.ItemGapLimit(
            (float.IsNaN(read.GameGap) ? 0f : read.GameGap) + HoldSweep.GapSlack
        );
        note(
            F(
                $"; hand {off:0.000} m off the chosen grip, lag {lag:0.000} m, fist gap {read.Gap:0.000} m"
            )
        );
        if (off > HoldSweep.MaxHandOff)
            failures.Add(
                F($"{item}: hand {off:0.000} m off its chosen grip > {HoldSweep.MaxHandOff:0.00}")
            );
        if (lag > HoldSweep.MaxHandLag)
            failures.Add(
                F(
                    $"{item}: ragdoll hand {lag:0.000} m off its controller > {HoldSweep.MaxHandLag:0.00}"
                )
            );
        if (!(read.Gap <= limit))
            failures.Add(F($"{item}: the fist {read.Gap:0.000} m off the item > {limit:0.000}"));
    }

    /// <summary>A step cut short by a harness failure keeps the pass failures recorded before it in its note.</summary>
    void AbortNote(List<string> failures)
    {
        if (failures.Count > 0)
            failNote += "; before it: " + string.Join("; ", failures);
    }

    /// <summary>Why the last <see cref="CloseBoneOn"/> with an item did not close on it (it never glowed), or null.</summary>
    string closeMiss;

    /// <summary>A held-still test item a pass did not take: removed, so the next one spawned at the same hand spot
    /// glows alone (vr.596's Cattail glowed a leftover Glizzy).</summary>
    static void Discard(Item world)
    {
        if (world != null && world.itemState == ItemState.Ground)
            DespawnOne(world.gameObject);
    }

    /// <summary>The <paramref name="left"/> hand, turned as it is, moved so its hand bone lands on
    /// <paramref name="bone"/>, then closed: with <paramref name="world"/> (an item at rest) once that item glows under
    /// it, a pickup; without, on the held item. When the item never glows it stays open and sets
    /// <see cref="closeMiss"/>.</summary>
    IEnumerator CloseBoneOn(bool left, Item world, Vector3 bone)
    {
        HoldTurn(left, Script(left).Rotation);
        LookAtPoint(bone);
        yield return MoveTo(left, () => ControllerFor(left, bone), 0.4f);
        closeMiss = null;
        if (world != null)
        {
            yield return WaitFor(
                () => ReferenceEquals(PhysicalInteraction.GripPreview(left), world),
                0.5f
            );
            if (!ReferenceEquals(PhysicalInteraction.GripPreview(left), world))
            {
                // The pass's failure: the step goes on to the other items and hands.
                closeMiss = F(
                    $"never glowed under the {(left ? "left" : "right")} hand, its bone {Vector3.Distance(BoneNow(left), bone):0.000} m from the aim: glow on {Label(PhysicalInteraction.GripPreview(left))}"
                );
                yield break;
            }
        }
        yield return GripTo(left, 1f, 0.1f);
    }

    /// <summary>Where the <paramref name="left"/> controller goes for its hand bone to sit on <paramref name="bone"/>,
    /// at its present turn.</summary>
    static Vector3 ControllerFor(bool left, Vector3 bone) =>
        bone - (BoneNow(left) - VRRig.Instance.Hand(left).position);

    /// <summary>The <paramref name="left"/> hand bone where its controller puts it now (HandRig.BoneFromController),
    /// as PhysicalInteraction reads a grab.</summary>
    static Vector3 BoneNow(bool left)
    {
        var t = VRRig.Instance.Hand(left);
        var rig = HandRig.Built(left);
        if (rig == null)
            return t.position;
        rig.BoneFromController(t.position, t.rotation, out var bone, out _);
        return bone;
    }
}
