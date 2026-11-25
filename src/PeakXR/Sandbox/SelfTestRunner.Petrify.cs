using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Interact.Physical;
using PeakXR.Social;
using PeakXR.UI.Affordances;
using UnityEngine;
using STATUS = CharacterAfflictions.STATUSTYPE;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>vr.164b (#223): an item use that would take your petrify from below 100 to 100 is refused, on the trigger
/// and on any other press, with the WouldPetrify cue; one use below the threshold still works and stays quiet.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Each part's pass text, joined into the step's note at the end (<see cref="Note"/> replaces it while
    /// the step passes).</summary>
    readonly List<string> petrifyNotes = new();

    /// <summary>The per-frame watchdog's first breach in the current attempt (<see cref="WatchPetrify"/>).</summary>
    string petrifyBreach;

    /// <summary>
    /// vr.164b-amulet-petrify: the superjump amulet (<c>petrifyPerUse</c>, Peak/Action_SuperJumpAmulet.cs:7-15) and
    /// the clone amulet (<c>petrify</c>/<c>petrifyMystical</c> on the hand-aimed pick,
    /// Peak/Action_CloneSelectedItem.cs:16-40), each found by its action component, are not refused at
    /// <c>99 - cost</c> and refused at exactly <c>100 - cost</c>: the trigger and a press injected past it
    /// (<see cref="SelfTestInputPatch.HoldPrimary"/>, as a mouth, body or face gesture asks) both get the WouldPetrify
    /// cue, start no use (<c>Item.StartUsePrimary</c>, Item.cs:849, counted by <see cref="SelfTestUseProbe"/>), leave
    /// petrify and the clone count unchanged. One real clone at <c>99 - cost</c> makes exactly one clone, lands
    /// petrify on 99 and raises no cue while the trigger stays held past it. The healing gem's feed
    /// (<c>FeederAction</c>, Peak/Action_HealingGem.cs:34-39) is squeeze-only at its threshold and not below it.
    /// Petrify is set with <c>CharacterData.SetPetrify</c> (CharacterData.cs:517); the cast wait reads
    /// <c>Item.usingTimePrimary</c> (Item.cs:130) and a clone is <c>Item.RPC_Clone</c>'s new item of the same id
    /// (Item.cs:1369-1384). God mode is off (its tick clears petrify) and the solo game over is held back; a per-frame watchdog zeroes
    /// petrify the moment it leaves the expected value, well inside the 5 s stone ramp (Character.cs:1081-1096).
    /// </summary>
    IEnumerator AmuletPetrifyStep()
    {
        var c = Character.localCharacter;
        SandboxActions.SetGodMode(false);
        SelfTestEndGamePatch.Hold = true;
        bodyRestore = () =>
        {
            SelfTestInputPatch.HoldPrimary = false;
            var ch = Character.localCharacter;
            if (ch != null)
                ch.data.SetPetrify(0);
            SelfTestEndGamePatch.Hold = false;
            SandboxActions.SetGodMode(true);
        };
        petrifyNotes.Clear();
        c.data.SetPetrify(0);

        yield return SuperJumpPetrifyPart(c);
        if (!stepOk)
            yield break;
        yield return DropHeld();
        if (!stepOk)
            yield break;
        yield return ClonePetrifyPart(c);
        if (!stepOk)
            yield break;
        // The positive path may have used the amulet up: DropHeld does nothing with an empty hand.
        yield return DropHeld();
        if (!stepOk)
            yield break;
        yield return GemPetrifyPart(c);
        if (!stepOk)
            yield break;
        yield return DropHeld();
        if (stepOk)
            Note(string.Join("; ", petrifyNotes));
    }

    IEnumerator SuperJumpPetrifyPart(Character c)
    {
        const string part = "Amulet superjump";
        var prefab = ItemWith<global::Peak.Action_SuperJumpAmulet>();
        if (prefab == null)
        {
            Fail("no item carries Action_SuperJumpAmulet");
            yield break;
        }
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        var item = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        yield return GripForUse(left);
        var jump = item.GetComponent<global::Peak.Action_SuperJumpAmulet>();
        string flags = PetrifyFlags(item, out bool secondary);
        int cost = UseDenial.UseCost(c, item, fresh: true);
        var facts = F(
            $"{item.name} ({ItemGestures.UseOf(item)}): petrifyPerUse {jump.petrifyPerUse:0.###}, cost {cost}, {flags}"
        );
        if (secondary)
        {
            Fail(
                $"{part}: a petrifying action runs on the holder's own secondary use, which the guard does not check: {facts}"
            );
            yield break;
        }
        if (cost <= 0)
        {
            Fail($"{part}: its primary use costs no petrify: {facts}");
            yield break;
        }
        yield return PetrifyThreshold(c, item, cost, part, facts);
        if (!stepOk)
            yield break;
        int at = PetrifyCost.Full - cost;
        // No use below the threshold here: it would launch the player.
        yield return PetrifyRefusalAttempts(item, left, at, part, facts);
        if (stepOk)
            petrifyNotes.Add(
                F(
                    $"{facts}: not refused at {at - 1}, trigger and injected press refused (WouldPetrify) at {at}, no use started, petrify {c.data.petrifyAmount}"
                )
            );
    }

    IEnumerator ClonePetrifyPart(Character c)
    {
        const string part = "Amulet clone";
        var prefab = ItemWith<global::Peak.Action_CloneSelectedItem>();
        if (prefab == null)
        {
            Fail("no item carries Action_CloneSelectedItem");
            yield break;
        }
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        var item = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        yield return GripForUse(left);
        var clone = item.GetComponent<global::Peak.Action_CloneSelectedItem>();
        if (!HandAim.TryHeld(out var origin, out var rot))
        {
            Fail($"{part}: no held-item aim");
            yield break;
        }
        // The target goes where the game's clone aims, as the pick does: the hand, or the head with HandAim off.
        string cloneAimFrom = UseDenial.CloneFromHand ? "hand" : "head";
        if (!UseDenial.CloneFromHand && MainCamera.instance != null)
        {
            var head = MainCamera.instance.transform;
            origin = head.position;
            rot = head.rotation;
        }
        var targetPrefab = FindItem(SandboxActions.Items, AppleFragment);
        if (
            targetPrefab == null
            || targetPrefab.itemTags.HasFlag(Item.ItemTags.ScoutAmulet)
            || targetPrefab.itemTags.HasFlag(Item.ItemTags.NonCloneable)
        )
        {
            Fail(
                $"{part}: no cloneable target ({(targetPrefab != null ? targetPrefab.name + " is tagged not cloneable" : AppleFragment + " not in the item database")})"
            );
            yield break;
        }
        float reach = Mathf.Min(1f, clone.range * 0.5f);
        yield return SpawnItem(targetPrefab, origin + rot * Vector3.forward * reach);
        if (!stepOk)
            yield break;
        var spawnedTarget = Floating(spawned[spawned.Count - 1]);
        yield return Wait(0.3f);
        bool refused = UseDenial.ClonePick(item, clone, fresh: true, out var target);
        if (refused || target == null || target != spawnedTarget)
        {
            Fail(
                F(
                    $"{part}: the clone pick missed the target {spawnedTarget.name} {reach:0.00} m ahead of the {cloneAimFrom} (range {clone.range:0.00}): picked {(target != null ? target.name : "nothing")}, refused {refused}"
                )
            );
            yield break;
        }
        string flags = PetrifyFlags(item, out bool secondary);
        int expected = PetrifyCost.Clone(
            true,
            target.itemTags.HasFlag(Item.ItemTags.Mystical),
            clone.petrify,
            clone.petrifyMystical
        );
        var facts = F(
            $"{item.name} ({ItemGestures.UseOf(item)}) aimed from the {cloneAimFrom} on {target.name}: petrify {clone.petrify}, mystical {clone.petrifyMystical}, expected cost {expected}, {flags}"
        );
        if (secondary)
        {
            Fail(
                $"{part}: a petrifying action runs on the holder's own secondary use, which the guard does not check: {facts}"
            );
            yield break;
        }
        if (expected <= 0)
        {
            Fail($"{part}: its data costs no petrify: {facts}");
            yield break;
        }
        // Petrify first, then the cost: UseCost has no petrify check of its own.
        int at = Math.Max(0, PetrifyCost.Full - expected);
        c.data.SetPetrify(at);
        int cost = UseDenial.UseCost(c, item, fresh: true);
        if (cost != expected)
        {
            Fail(
                F($"{part}: UseCost {cost} at petrify {at}, not the expected {expected}: {facts}")
            );
            yield break;
        }
        yield return PetrifyThreshold(c, item, cost, part, facts);
        if (!stepOk)
            yield break;
        ushort id = target.itemID;
        int before = CountItems(id);
        yield return PetrifyRefusalAttempts(item, left, at, part, facts);
        if (!stepOk)
            yield break;
        petrifyBreach = null;
        yield return Watched(0.5f, c, at, at, item);
        int after = CountItems(id);
        if (after != before || petrifyBreach != null)
        {
            Fail(
                F(
                    $"{part}: after the refused presses {after - before} clones appeared{(petrifyBreach != null ? ", " + petrifyBreach : "")}: {facts}"
                )
            );
            yield break;
        }
        petrifyNotes.Add(
            F(
                $"{facts}: not refused at {at - 1}, trigger and injected press refused (WouldPetrify) at {at}, no use started, no clone, petrify {c.data.petrifyAmount}"
            )
        );
        // Last in this part: the use may spend the amulet.
        yield return ClonePositivePath(c, item, clone, left, cost, spawnedTarget, id, facts);
    }

    /// <summary>One real clone at <c>99 - cost</c>: exactly one clone, petrify lands on 99, and no WouldPetrify cue
    /// while the trigger stays held 10 frames past the use (the false cue showed the frame after a use that worked).
    /// The HandStep teardown sweeps the target and the clone.</summary>
    IEnumerator ClonePositivePath(
        Character c,
        Item item,
        global::Peak.Action_CloneSelectedItem clone,
        bool left,
        int cost,
        Item spawnedTarget,
        ushort id,
        string itemFacts
    )
    {
        const string part = "Amulet clone, use below the threshold";
        int from = PetrifyCost.Full - 1 - cost;
        int to = PetrifyCost.Full - 1;
        c.data.SetPetrify(from);
        yield return Frames(3);
        if (UseDenial.ClonePick(item, clone, fresh: true, out var again) || again != spawnedTarget)
        {
            Fail(
                $"{part}: the clone pick lost the target (picked {(again != null ? again.name : "nothing")}): {itemFacts}"
            );
            yield break;
        }
        // Read before the press: a use may spend the amulet. The cast time is unread prefab data, so it drives the wait.
        float castTime = item.usingTimePrimary;
        int before = CountItems(id);
        petrifyBreach = null;
        Affordance.ResetGate();
        float mark = CueMark();
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        yield return Watched(castTime + 1.5f, c, from, to, null, () => CountItems(id) > before);
        for (int i = 0; i < 10; i++)
        {
            WatchPetrify(c, from, to, null);
            yield return null;
        }
        Script(left).Trigger = 0f;
        yield return Watched(0.3f, c, from, to, null);
        int made = CountItems(id) - before;
        int after = c.data.petrifyAmount;
        bool cued = CueLog.Capture.Fired(left, DenyReason.WouldPetrify, mark, out string why);
        var facts = F($"cast {castTime:0.00} s, petrify {from} to {after}, {made} clones");
        var detail = F($"{facts}; {itemFacts}");
        if (petrifyBreach != null)
            Fail($"{part}: petrify left {from}..{to} ({petrifyBreach}): {detail}");
        else if (made != 1)
            Fail($"{part}: the use made {made} clones: {detail}");
        else if (after != to)
            Fail($"{part}: petrify after the use is {after}, not {to}: {detail}");
        else if (cued)
            Fail($"{part}: a WouldPetrify cue fired after a use that worked ({why}): {detail}");
        else
            petrifyNotes.Add(
                F(
                    $"one use at {facts}, aimed from the {(UseDenial.CloneFromHand ? "hand" : "head")}, no cue while held past it"
                )
            );
    }

    IEnumerator GemPetrifyPart(Character c)
    {
        c.data.SetPetrify(0);
        var prefab = ItemWith<global::Peak.Action_HealingGem>();
        if (prefab == null)
        {
            Fail("no item carries Action_HealingGem");
            yield break;
        }
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        var item = HeldItem();
        string note = GemPetrifyChecks(
            c,
            item,
            item.GetComponent<global::Peak.Action_HealingGem>()
        );
        if (note != null)
            petrifyNotes.Add(note);
    }

    /// <summary>The healing gem's checks, in one frame (not a coroutine, so nothing ticks between the cost and the
    /// decisions): its feed cost against its own data (<c>GetTotalPotentialHeal</c>,
    /// Peak.Afflictions/Affliction_HealAll.cs:39), squeeze-only at <c>100 - cost</c> and not at <c>99 - cost</c>, and
    /// the hand-over taking it on a squeeze only, as vr.160 drives it. Offline there is no friend, so the holder
    /// stands in: an injury through <c>AddStatus</c> (CharacterAfflictions.cs:712) gives the heal something to count,
    /// <c>ClearAllStatus</c> (CharacterAfflictions.cs:1455) takes it off, and <c>canUseOnFriend</c> (Item.cs:260) names
    /// why a feed is not squeeze-only. The pass text, or null after a failure.</summary>
    string GemPetrifyChecks(Character c, Item item, global::Peak.Action_HealingGem gem)
    {
        const string part = "Healing gem";
        try
        {
            c.data.SetPetrify(0);
            // God mode is off: the heal has something to count.
            c.refs.afflictions.AddStatus(STATUS.Injury, 0.5f);
            float heal =
                gem.healingAffliction != null
                    ? global::Peak.Afflictions.Affliction_HealAll.GetTotalPotentialHeal(
                        c,
                        gem.healingAffliction.maxHealing
                    )
                    : 0f;
            int expected = PetrifyCost.HealingGem(
                heal,
                gem.healingToPetrifyRatio,
                gem.minPetrify,
                gem.maxPetrify
            );
            int cost = UseDenial.FeedCost(item, c);
            string flags = PetrifyFlags(item, out _);
            var facts = F(
                $"{item.name} ({ItemGestures.UseOf(item)}): potential heal {heal:0.###}, ratio {gem.healingToPetrifyRatio:0.###}, min {gem.minPetrify:0.###}, max {gem.maxPetrify:0.###}, expected {expected}, feed cost {cost}, canUseOnFriend {item.canUseOnFriend}, {flags}"
            );
            // A gem that costs nothing by its own data is not a failure: the pass note says so.
            if (expected == 0)
                return $"{item.name}'s feed costs no petrify ({facts})";
            if (cost != expected)
            {
                Fail($"{part}: the feed cost does not match its data: {facts}");
                return null;
            }
            int at = Math.Max(0, PetrifyCost.Full - cost);
            c.data.SetPetrify(at);
            bool squeeze = SocialHands.FeedSqueezeOnly(c, item, c);
            if (!squeeze)
            {
                Fail(
                    $"{part}: a feed that would petrify the feeder at {at} is not squeeze-only{(item.canUseOnFriend ? "" : " (canUseOnFriend false)")}: {facts}"
                );
                return null;
            }
            bool selfUse = item.CanUsePrimary() && UseDenial.UseCost(c, item, fresh: true) > 0;
            if (selfUse && !UseDenial.UseWouldPetrify(c, item, fresh: true))
            {
                Fail($"{part}: its own use is not refused at {at}: {facts}");
                return null;
            }
            string control = "";
            if (cost < PetrifyCost.Full)
            {
                int below = PetrifyCost.Full - 1 - cost;
                c.data.SetPetrify(below);
                if (SocialHands.FeedSqueezeOnly(c, item, c))
                {
                    Fail($"{part}: squeeze-only below the threshold, at {below}: {facts}");
                    return null;
                }
                control = F($", not at {below}");
            }
            var over = new HandOver { Dwell = HandOver.MouthDwell, SqueezeOnly = squeeze };
            bool dwellApplies = false;
            // 2 s resting at the mouth with the trigger up, then a squeeze (vr.160, SelfTestRunner.Items.cs).
            for (int i = 0; i < 20; i++)
                dwellApplies |= over.Update(true, false, true, false, 0.1f) == HandOverState.Apply;
            bool squeezeApplies = over.Update(true, true, true, false, 0.1f) == HandOverState.Apply;
            if (dwellApplies || !squeezeApplies)
            {
                Fail(
                    $"{part}: the hand-over {(dwellApplies ? "fed it from the dwell" : "did not feed it on a squeeze")}: {facts}"
                );
                return null;
            }
            return F(
                $"{facts}: squeeze-only at {at}{control}{(selfUse ? ", own use refused" : "")}"
            );
        }
        finally
        {
            c.refs.afflictions.ClearAllStatus(excludeCurse: true, excludePetrify: false);
            c.data.SetPetrify(0);
        }
    }

    /// <summary>Not refused at <c>99 - cost</c>, refused at exactly <c>100 - cost</c> (<see cref="ItemGestures.WouldPetrify"/>
    /// and <see cref="ItemGestures.TriggerRefused"/>); leaves petrify at the threshold.</summary>
    IEnumerator PetrifyThreshold(Character c, Item item, int cost, string part, string facts)
    {
        if (cost >= PetrifyCost.Full)
        {
            Fail(
                $"{part}: a cost of {cost} petrifies from 0, so no use lies below the threshold: {facts}"
            );
            yield break;
        }
        int below = PetrifyCost.Full - 1 - cost;
        c.data.SetPetrify(below);
        yield return Frames(3);
        if (ItemGestures.WouldPetrify || ItemGestures.TriggerRefused(item))
        {
            Fail(
                $"{part}: refused below the threshold, at petrify {below} (WouldPetrify {ItemGestures.WouldPetrify}, TriggerRefused {ItemGestures.TriggerRefused(item)}): {facts}"
            );
            yield break;
        }
        int at = PetrifyCost.Full - cost;
        c.data.SetPetrify(at);
        yield return Frames(3);
        if (!ItemGestures.WouldPetrify || !ItemGestures.TriggerRefused(item))
            Fail(
                $"{part}: not refused at petrify {at} (WouldPetrify {ItemGestures.WouldPetrify}, TriggerRefused {ItemGestures.TriggerRefused(item)}): {facts}"
            );
    }

    /// <summary>The two refusal attempts at petrify <paramref name="at"/>: the trigger, then a press injected past it
    /// (<see cref="SelfTestInputPatch.HoldPrimary"/>), which only <c>ItemGestures.BeforeUsing</c> can stop.</summary>
    IEnumerator PetrifyRefusalAttempts(Item item, bool left, int at, string part, string facts)
    {
        yield return PetrifyRefusalAttempt(item, left, at, part, facts, trigger: true);
        if (stepOk)
            yield return PetrifyRefusalAttempt(item, left, at, part, facts, trigger: false);
    }

    IEnumerator PetrifyRefusalAttempt(
        Item item,
        bool left,
        int at,
        string part,
        string facts,
        bool trigger
    )
    {
        var c = Character.localCharacter;
        string attempt = part + (trigger ? ", trigger" : ", injected press");
        petrifyBreach = null;
        Affordance.ResetGate();
        float mark = CueMark();
        int starts = SelfTestUseProbe.Starts;
        if (trigger)
        {
            Script(left).TriggerTouch = true;
            Script(left).Trigger = 1f;
            yield return Watched(
                1f,
                c,
                at,
                at,
                item,
                () => CueLog.Capture.Fired(left, DenyReason.WouldPetrify, mark, out _)
            );
            // A moment longer: the refused press must still start nothing.
            yield return Watched(0.3f, c, at, at, item);
            Script(left).Trigger = 0f;
        }
        else
        {
            SelfTestInputPatch.HoldPrimary = true;
            yield return Watched(0.5f, c, at, at, item);
            SelfTestInputPatch.HoldPrimary = false;
        }
        yield return Watched(0.3f, c, at, at, item);
        // The hard failures first: a use that ran matters more than a missing cue.
        int ran = SelfTestUseProbe.Starts - starts;
        string breach = petrifyBreach ?? (ran != 0 ? $"StartUsePrimary ran {ran} times" : null);
        if (breach != null)
        {
            Fail(
                F($"{attempt}: {breach} (petrify set to {at}, now {c.data.petrifyAmount}): {facts}")
            );
            yield break;
        }
        yield return ExpectCue(left, DenyReason.WouldPetrify, mark, tint: true, within: 0f);
        WatchPetrify(c, at, at, item);
        if (!stepOk)
            Note($"{attempt}: {facts}");
        else if (petrifyBreach != null)
            Fail($"{attempt}: {petrifyBreach} after the cue: {facts}");
    }

    /// <summary>Waits <paramref name="seconds"/> (or until <paramref name="done"/>) running <see cref="WatchPetrify"/>
    /// every frame.</summary>
    IEnumerator Watched(
        float seconds,
        Character c,
        int lo,
        int hi,
        Item item,
        Func<bool> done = null
    )
    {
        for (float end = Now + seconds; Now < end && (done == null || !done()); )
        {
            WatchPetrify(c, lo, hi, item);
            yield return null;
        }
        WatchPetrify(c, lo, hi, item);
    }

    /// <summary>One frame of the watchdog: petrify off <paramref name="lo"/>/<paramref name="hi"/> is zeroed at once
    /// (the stone ramp takes 5 s, Character.cs:1081-1096); that, a use running on <paramref name="item"/>
    /// (<c>Item.isUsingPrimary</c>) or a death is kept in <see cref="petrifyBreach"/>.</summary>
    void WatchPetrify(Character c, int lo, int hi, Item item)
    {
        int p = c.data.petrifyAmount;
        if (p != lo && p != hi)
        {
            c.data.SetPetrify(0);
            petrifyBreach ??= $"petrify went to {p}";
        }
        if (item != null && item.isUsingPrimary)
            petrifyBreach ??= "a use ran (isUsingPrimary)";
        if (c.data.dead)
            petrifyBreach ??= "died";
    }

    /// <summary>The first item in the database carrying <typeparamref name="T"/>: found by what it does, not its name.</summary>
    static Item ItemWith<T>()
        where T : Component
    {
        foreach (var item in SandboxActions.Items)
        {
            if (item.TryGetComponent<T>(out _))
                return item;
        }
        return null;
    }

    /// <summary>World items with this <c>itemID</c> (Item.cs:205): a clone adds one.</summary>
    static int CountItems(ushort id)
    {
        int n = 0;
        foreach (var item in FindObjectsByType<Item>(FindObjectsSortMode.None))
        {
            if (item.itemID == id)
                n++;
        }
        return n;
    }

    /// <summary>A petrifying action: what <c>UseDenial.UseCost</c> reads.</summary>
    static bool Petrifying(ItemAction a) =>
        a
            is global::Peak.Action_SuperJumpAmulet
                or global::Peak.Action_CloneSelectedItem
                or global::Peak.Action_HealingGem
        || (a is Action_ModifyStatus m && m.statusType == STATUS.Petrify && m.changeAmount > 0f);

    /// <summary>The event flags (ItemAction.cs:7-29) of each petrifying action on <paramref name="item"/>, the five
    /// primary ones and the four secondary ones; <paramref name="secondary"/> when one runs on the holder's own
    /// secondary use (<c>OnSecondaryPressed/Held/CastFinished</c>, ItemAction.cs:48-51, :63-72), which the guard does
    /// not check.</summary>
    static string PetrifyFlags(Item item, out bool secondary)
    {
        secondary = false;
        var parts = new List<string>();
        foreach (var a in item.GetComponents<ItemAction>())
        {
            if (!Petrifying(a))
                continue;
            secondary |= a.OnSecondaryPressed || a.OnSecondaryHeld || a.OnSecondaryCastFinished;
            parts.Add(
                $"{a.GetType().Name} [pressed {Bit(a.OnPressed)} held {Bit(a.OnHeld)} castFinished {Bit(a.OnCastFinished)} cancelled {Bit(a.OnCancelled)} consumed {Bit(a.OnConsumed)}; secondary pressed {Bit(a.OnSecondaryPressed)} held {Bit(a.OnSecondaryHeld)} castFinished {Bit(a.OnSecondaryCastFinished)} cancelled {Bit(a.OnSecondaryCancelled)}]"
            );
        }
        return parts.Count == 0 ? "no petrifying action" : string.Join(", ", parts);
    }

    static int Bit(bool on) => on ? 1 : 0;
}
