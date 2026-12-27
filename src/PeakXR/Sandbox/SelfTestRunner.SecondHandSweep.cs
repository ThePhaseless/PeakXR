using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary><c>vr.14f-second-hand-sweep</c> (#452): vr.14e's on-grip join over every item that takes a second hand.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Seconds the step may take per item in the database. A hand that joins takes about 5.2 s (the settle
    /// 0.8, the natural hold 0.9, one turn and carry before the chest and the way back from it 1.5, the close 0.55, the
    /// read 0.6, the open and the way back 0.5, the release and the primary's open about 0.3), so an item in both hands
    /// about 10.5 s, and 1.2 s more for each further carry; a skipped item a give at most.</summary>
    internal const float SecondSweepPerItem = 12f;

    /// <summary>Seconds one item may take, both hands, before it is recorded as lost: a hand that never joins waits
    /// 2 s more and is shot.</summary>
    const float SecondSweepItemBudget = 20f;

    /// <summary>
    /// <c>vr.14f-second-hand-sweep</c> (#452): each holdable item of vr.504's list (<see cref="SweepSkip"/>, narrowed by
    /// <see cref="SweepItemsFlag"/>) held naturally in the right hand, then the left, and carried, its grips
    /// square, before the chest within reach of both shoulders (<see cref="CarryInReach"/>, #457); the free hand joins
    /// on the drawn second grip and is judged as vr.14e judges it (<see cref="SecondHandJoin"/>). A join still past the
    /// drawn arms' reach is listed as not judged. An item the join refuses
    /// (<c>rightHandOnly</c>, a book, <see cref="ItemHoldTable.AcceptsSecondHand"/> false) or a hand offered no second
    /// grip (<see cref="ItemHoldInfo.SecondGrip"/>) is listed as skipped with the reason. A named item that is not in the
    /// list fails the step (<see cref="SweepUnmatched"/>).
    /// </summary>
    IEnumerator SecondHandSweepStep()
    {
        var c = Character.localCharacter;
        var driver = c != null ? AvatarPoseDriver.Of(c) : null;
        if (driver == null)
        {
            Fail("no pose driver");
            yield break;
        }
        // Without PeakXR's hold there is no hold target to read the joined hand in (vr.504 skips alike).
        if (!AvatarConfig.Instance.RetargetItems)
        {
            stepSkip = "Avatar.RetargetItems off: the game's own hold, not PeakXR's";
            yield break;
        }
        var passed = new List<string>();
        var failed = new List<string>();
        var skipped = new List<string>();
        var lost = new List<string>();
        var unjudged = new List<(string Hand, string Read)>();
        string died = null;
        var home = c.Center;
        var only = SweepOnly();
        string unmatched = SweepUnmatched(only);
        var components = new HashSet<string>(StringComparer.Ordinal);
        var info = new ItemHoldInfo();
        // The natural hold brings every item before the face: no use reaches the game (vr.504, #221).
        SelfTestInputPatch.BlockUse = true;
        foreach (var prefab in new List<Item>(SandboxActions.Items))
        {
            if (prefab == null || (only != null && !only.Contains(SweepFileName(prefab.name))))
                continue;
            // A rightHandOnly item offers no second grip (ItemHoldInfo.HasSecondGrip): no give needed to say so.
            string why =
                SweepSkip(prefab, components)
                ?? (
                    prefab.rightHandOnly
                        ? "rightHandOnly: the game holds it in one hand and offers no second grip"
                        : null
                );
            if (why != null)
            {
                skipped.Add($"{prefab.name} ({why})");
                continue;
            }
            string itemName = prefab.name;
            bool broke = false;
            yield return Guard(
                SecondSweepItem(c, driver, prefab, info, passed, failed, skipped, lost, unjudged),
                Now + SecondSweepItemBudget,
                e =>
                {
                    broke = true;
                    lost.Add($"{itemName}: {(e == null ? "over its time" : e.Message)}");
                }
            );
            // Taken out of the game before any grip opens: a closed primary that opens drops it.
            if (HeldItem() != null)
                yield return Guard(SweepRelease(c), Now + 5f, _ => { });
            // The join's look at its grip would aim the next item's natural hold.
            EndGlance();
            if (broke)
            {
                yield return GripTo(false, 0f, 0.05f);
                yield return GripTo(true, 0f, 0.05f);
                FreeTurn(false);
                FreeTurn(true);
                LocalHold.TwoHand = false;
            }
            if (c != null && Vector3.Distance(c.Center, home) > SweepHomeRadius)
            {
                Plugin.Log.LogInfo(
                    F(
                        $"[selftest] vr.14f body {Vector3.Distance(c.Center, home):0.0} m from its place after {itemName}: warped back"
                    )
                );
                yield return SettleWarp(c, home);
                yield return SettleRecenter(VRRig.Instance);
            }
            // A dead or downed holder holds nothing: every later reading would be of an item lying far away.
            if (c == null || c.data.dead || c.data.passedOut || c.data.fullyPassedOut)
            {
                died = itemName;
                break;
            }
        }
        SelfTestInputPatch.BlockUse = false;

        Plugin.Log.LogInfo(
            "[selftest] vr.14f skipped: "
                + (skipped.Count > 0 ? string.Join("; ", skipped) : "none")
        );
        if (unjudged.Count > 0)
            Plugin.Log.LogInfo(
                "[selftest] vr.14f not judged, out of reach: "
                    + string.Join("; ", unjudged.ConvertAll(u => $"{u.Hand}: {u.Read}"))
            );
        if (lost.Count > 0)
            Plugin.Log.LogInfo("[selftest] vr.14f lost: " + string.Join("; ", lost));
        string tally = F(
            $"item hands: {passed.Count} pass, {failed.Count} fail, {unjudged.Count} not judged (out of reach), {skipped.Count} skipped (an item or one hand of it, see the 'vr.14f skipped' line), {lost.Count} lost"
        );
        if (failed.Count > 0 || lost.Count > 0 || died != null || unmatched != null)
            Fail(
                (unmatched != null ? unmatched + "; " : "")
                    + (died != null ? $"the holder died or went down at {died}; " : "")
                    + (failed.Count > 0 ? "failing: " + string.Join("; ", failed) + " | " : "")
                    + (lost.Count > 0 ? "lost: " + string.Join("; ", lost) + " | " : "")
                    + tally
            );
        else
        {
            string note =
                tally
                + (
                    unjudged.Count > 0
                        ? "; not checked: " + string.Join(", ", unjudged.ConvertAll(u => u.Hand))
                        : ""
                );
            // Every joined hand out of reach: no fist was judged, so there is nothing to pass.
            if (passed.Count == 0 && unjudged.Count > 0)
                SetupSkip("no joined hand within reach; " + note);
            else
                stepNote = note;
        }
    }

    /// <summary>One item of vr.14f: given and judged with the right hand primary, then given again with the left.
    /// Records a lost item instead of failing the step, so one cannot stop the sweep.</summary>
    IEnumerator SecondSweepItem(
        Character c,
        AvatarPoseDriver driver,
        Item prefab,
        ItemHoldInfo info,
        List<string> passed,
        List<string> failed,
        List<string> skipped,
        List<string> lost,
        List<(string Hand, string Read)> unjudged
    )
    {
        string itemName = prefab.name;
        for (int h = 0; h < 2; h++)
        {
            bool primaryLeft = h == 1;
            bool free = !primaryLeft;
            string hand = primaryLeft ? "L" : "R";
            if (!SandboxActions.GiveItem(prefab))
            {
                lost.Add($"{itemName}: {SandboxActions.LastMessage}");
                yield break;
            }
            yield return WaitFor(() => Holding(prefab), 5f);
            // As in GiveAndHold: one Update for PhysicalInteraction.TrackHeldItem to pick the holding hand.
            yield return null;
            var held = HeldItem();
            if (held != null && held.itemID != prefab.itemID)
            {
                skipped.Add($"{itemName} (in the hand it is {held.name.Replace("(Clone)", "")})");
                yield return SweepRelease(c);
                yield break;
            }
            if (held == null)
            {
                lost.Add($"{itemName}: not in hand 5 s after the give");
                // What was given lies before the hips and would push the body off its head.
                ClearAround(c);
                yield break;
            }
            spawned.Add(held.gameObject);
            LocalHold.ItemInLeftHand = primaryLeft;
            LocalHold.TwoHand = false;
            yield return Wait(0.8f);
            if (HeldItem() != held || !info.Bind(held) || driver.HandRigOf(free) == null)
            {
                lost.Add($"{itemName} {hand}: left the hand, or no hand rig");
                yield break;
            }
            // The join's own gate (GripIntent.OnPress): the table's handedness, the game's both-hands hold, never a
            // pack. A book's free hand takes the book's own edge, which vr.598 judges; #452 left books as they were.
            string refused =
                info.IsBook ? "a book: its free hand takes the book's edge (vr.598)"
                : !ItemHoldTable.AcceptsSecondHand(
                    info.Profile.Handedness,
                    PhysicalInteraction.BothHandsInGame(c, held),
                    held is Backpack
                )
                    ? $"the join's gate refuses it ({info.Profile.Handedness}; not rightHandOnly, so the parasol runner claims the free hand's press)"
                : null;
            if (refused != null)
            {
                skipped.Add($"{itemName} ({refused})");
                yield return SweepRelease(c);
                yield break;
            }
            if (!info.SecondGrip(primaryLeft, out _))
            {
                skipped.Add($"{itemName} {hand} (no second grip offered to the free hand)");
                yield return SweepRelease(c);
                continue;
            }
            var rest = Script(free).Position;
            yield return GripTo(primaryLeft, 1f, 0.1f);
            yield return HoldNaturally(primaryLeft);
            var natural = Script(primaryLeft).Position;
            string label = F($"vr.14f {itemName} {hand} primary on grip");
            yield return CarryInReach(c, driver, info, primaryLeft, label);
            var fails = new List<string>();
            var unreached = new List<string>();
            yield return SecondHandJoin(
                c,
                driver,
                held,
                info,
                primaryLeft,
                onGrip: true,
                label,
                null,
                fails,
                unreached
            );
            if (fails.Count > 0)
                yield return Witness($"{SweepFileName(itemName)}-{hand}-joined");
            yield return GripTo(free, 0f, 0.2f);
            FreeTurn(free);
            yield return MoveTrack(free, rest, 0.3f);
            yield return WaitFor(() => !LocalHold.TwoHand, 1f);
            if (LocalHold.TwoHand)
            {
                fails.Add(label + ": still joined after the free hand opened");
                LocalHold.TwoHand = false;
            }
            if (fails.Count > 0)
            {
                string verdict = $"{itemName} {hand}: {string.Join("; ", fails)}";
                Plugin.Log.LogInfo("[selftest] vr.14f fail " + verdict);
                failed.Add(verdict);
            }
            else if (unreached.Count > 0)
                unjudged.Add(($"{itemName} {hand}", unreached[0]));
            else
                passed.Add($"{itemName} {hand}");
            // Out of the game before the primary opens, which would drop it.
            yield return SweepRelease(c);
            if (!heldReleased)
                lost.Add($"{itemName} stayed in hand: {heldReleaseNote}");
            yield return GripTo(primaryLeft, 0f, 0.1f);
            // Back off the chest, where the next item is given.
            FreeTurn(primaryLeft);
            yield return MoveTrack(primaryLeft, natural, 0.3f);
        }
    }
}
