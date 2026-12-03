using System;
using System.Collections;
using System.Collections.Generic;
using Peak;
using Peak.Afflictions;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact.Lights;
using PeakXR.Interact.Physical;
using PeakXR.VR;
using UnityEngine;
using STATUS = CharacterAfflictions.STATUSTYPE;

namespace PeakXR.Sandbox;

/// <summary>Effect and Build rows of <see cref="ItemHandUses"/> (#214): an item used the player's way and judged on
/// what its actions do, or a Constructable placed by hand.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>One judge of an Effect row. Polled every frame from the first use frame and latched, so a short sign
    /// (a launch, an affliction that ends at once) still counts.</summary>
    sealed class EffectCheck
    {
        public string What;

        /// <summary>Seconds after the release that the sign may take.</summary>
        public float Within = 1f;

        /// <summary>Judged once at the end of its window instead of latched: a refund leaves everything as it was.</summary>
        public bool Final;

        /// <summary>Sets up what the judge needs (god mode is already off); runs before <see cref="Arm"/>.</summary>
        public Action Seed;

        /// <summary>Reads the before values, after every seed, just before the use.</summary>
        public Action Arm;
        public Func<bool> Passed;
        public Func<string> Values;
        public bool Seen;
    }

    /// <summary>Root ids taken just before the use, for the spawn judges (<see cref="UseRowFreshNamed"/>).</summary>
    HashSet<int> effectBefore;

    /// <summary>The map turned god mode off: a status, affliction, stamina or thorn judge.</summary>
    bool effectGodOff;

    /// <summary>The use adds Petrify (Peak/Action_SuperJumpAmulet.cs:14, Peak/Action_HealingGem.cs:38): reset after the judge.</summary>
    bool effectPetrify;

    /// <summary>A judge counted without a check of its own (a mass affliction that skips its caster).</summary>
    bool effectJudged;

    /// <summary>A light action has its judge, so a Candle or Lantern component needs no other.</summary>
    bool effectLight;

    /// <summary>The rope cannon's fresh anchor (J9).</summary>
    RopeAnchorProjectile effectShot;

    /// <summary>
    /// The Effect row: the item given to the hand and used the player's way, then judged on what each of its
    /// actions does in the game. The way: in VR an Apply item (<see cref="UseGesture.Apply"/>) is pressed to the
    /// chest with the grip closed; any other item takes <see cref="WayOf"/> (the trigger, the mouth, or the face for a
    /// trigger-refused item, held for the full cast); flat play the use button. Every firing <c>ItemAction</c>
    /// (Subscribe, ItemAction.cs:31-78) is mapped to one judge before the use, and one without a judge fails the
    /// row at once (<see cref="EffectMap"/>). Component judges: a <c>Candle</c>/<c>Lantern</c> lit (Candle.cs:168-192,
    /// Lantern.cs:183-208), a <c>RopeShooter</c> anchor (RopeShooter.cs:72-120), a <c>RescueHook</c> wall pull
    /// (RPCA_RescueWall, RescueHook.cs:398). With no judge at all (J0) the primary use must hold 0.5 s
    /// (<c>isUsingPrimary</c>, Item.cs:849-855) and stop within 0.3 s of the release (<c>CancelUsePrimary</c>,
    /// CharacterItems.cs:209-211; Item.cs:918-929).
    /// </summary>
    IEnumerator EffectUse(Item item, bool cook = false)
    {
        yield return DropHeld();
        yield return GiveAndHold(item);
        if (!stepOk)
            yield break;
        var held = HeldItem();
        yield return Wait(0.5f);
        if (held == null || !ReferenceEquals(HeldItem(), held))
        {
            Fail(
                $"could not set up: the given {item.name} left the hand before any use (now holding {(HeldItem() != null ? HeldItem().name : "nothing")})"
            );
            yield break;
        }
        var c = Character.localCharacter;
        var afflictions = c.refs.afflictions;
        // SandboxActions.GiveItem seeds the count (#248); one still empty here means that fix regressed.
        if (SandboxActions.SeedUses(held))
        {
            Fail(
                F(
                    $"the given {held.name} reached the hand with no use count ({held.totalUses} uses): SandboxActions.GiveItem did not seed it (#248)"
                )
            );
            yield break;
        }
        string cookedNote = null;
        if (cook)
        {
            yield return EffectCook(held, note => cookedNote = note);
            if (!stepOk || stepSkip != null)
                yield break;
        }
        // No use to make: it acts while held.
        if (held.GetComponentInChildren<BingBongShieldWhileHolding>(true) != null)
        {
            yield return EffectShield(c, item);
            yield break;
        }
        bool vr = VRSession.Active && VRRig.Instance != null;
        bool left = LocalHold.ItemInLeftHand;
        // The game uses a creature only once it is cooked (MobItem.CanUsePrimary, MobItem.cs:55-62): a raw scorpion
        // started nothing. Cooked once through the game's own call (ItemCooking.FinishCooking, ItemCooking.cs:264).
        bool cookedFirst = false;
        if (held is MobItem { useWhenCooked: true } && held.cooking.timesCookedLocal == 0)
        {
            held.cooking.FinishCooking();
            cookedFirst = true;
            yield return Wait(0.3f);
        }
        bool chest = vr && ItemGestures.UseOf(held) == UseGesture.Apply;
        var way = WayOf(held);
        // A drink counts by its opening at the mouth (ItemGestures.MouthContact), which only the Mouth way aims.
        if (way == UseWay.Face && ItemGestures.UseOf(held) == UseGesture.Drink)
            way = UseWay.Mouth;
        string wayText = chest ? "the item pressed to the chest" : UseWayText(way);
        if (cookedFirst)
            wayText += " (cooked once first: the game refuses a raw one)";
        if (cookedNote != null)
            wayText += " (" + cookedNote + ")";
        // Said in the row: the hand cannot let go of it (ui.affordance cues CantDrop on the try).
        if (!held.UIData.canDrop)
            wayText += " (the game never drops this item: UIData.canDrop is off)";

        // The judges, chosen before the use.
        var checks = new List<EffectCheck>();
        var seeds = new Dictionary<STATUS, float>();
        var notes = new List<string>();
        effectGodOff = effectPetrify = effectJudged = effectLight = false;
        effectShot = null;
        string unjudged = EffectMap(held, c, checks, seeds, notes);
        if (unjudged != null)
        {
            Fail(unjudged + "; " + UseRowComponents(item));
            yield break;
        }
        if (
            !effectLight
            && (held.GetComponent<Candle>() != null || held.GetComponent<Lantern>() != null)
        )
            checks.Add(EffectLit(held, "a Candle or Lantern"));
        var shooter = held.GetComponentInChildren<RopeShooter>(true);
        var hook = held.GetComponentInChildren<RescueHook>(true);
        if (shooter != null)
            checks.Add(EffectRope());
        bool j0 = checks.Count == 0 && hook == null && !effectJudged;

        // God mode off only for the judges that need it, with the solo end game held until the row's revive.
        if (effectGodOff)
        {
            UseRowGodOff();
            SandboxActions.ClearAll(c);
            yield return null;
            string seeded = EffectSeed(afflictions, seeds);
            if (seeded != null)
            {
                Fail("could not set up: " + seeded);
                yield break;
            }
        }
        foreach (var check in checks)
            check.Seed?.Invoke();

        if (vr)
            yield return ReadyHand(left);
        if (chest)
        {
            HeadFrame(out var head, out var forward, out var right);
            var spot =
                head + Vector3.down * 0.45f + forward * 0.08f + (left ? -right : right) * 0.05f;
            yield return MoveTrack(left, spot, 0.6f);
        }

        // Aimed items: the rope cannon at terrain (else the test wall), the rescue hook at a test wall 9.25 m ahead.
        if (shooter != null)
        {
            yield return AimHeld(c, left, ShooterPitches, AllYaws, () => held.CanUsePrimary());
            if (!aimFound)
            {
                var wall = SandboxActions.PlaceWall();
                if (wall != null)
                    spawned.Add(wall);
                yield return AimHeld(c, left, WallPitches, AheadYaw, () => held.CanUsePrimary());
            }
            if (!aimFound)
            {
                Fail(
                    F(
                        $"could not set up: no terrain or test wall within {shooter.maxLength:0} m that the cannon would attach to (grounded {c.data.isGrounded})"
                    )
                );
                ResetFlatLook(c, vr);
                yield break;
            }
        }
        GameObject hookWall = null;
        if (hook != null)
        {
            // The free hand stays free, as vr.251 runs it: with Interaction.RequireTwoHands on, the two-handed hook in
            // one hand is refused (NeedsTwoHands) and never casts. The row teardown puts the setting back.
            var twoHands = Interact.InteractConfig.Instance.RequireTwoHandsEntry;
            if (twoHands != null)
            {
                bool was = twoHands.Value;
                OnRestore(() => twoHands.Value = was);
                twoHands.Value = false;
            }
            var toward = Flat(c.data.lookDirection_Flat);
            hookWall = SandboxActions.PlaceWall(c.Center + toward * 9.25f, toward);
            if (hookWall == null)
            {
                Fail("could not set up: " + SandboxActions.LastMessage);
                yield break;
            }
            spawned.Add(hookWall);
            var wallCollider = hookWall.GetComponent<Collider>();
            yield return AimHeld(
                c,
                left,
                HookPitches,
                HookYaws,
                () =>
                    held.CanUsePrimary()
                    && SpoolRay(vr, out var origin, out var dir)
                    && Physics.Raycast(
                        origin,
                        dir,
                        out var hit,
                        30f,
                        HelperFunctions.terrainMapMask
                    )
                    && hit.collider == wallCollider
            );
            if (!aimFound)
            {
                Fail("could not set up: no aim put the hook's ray on the test wall 9 m ahead");
                ResetFlatLook(c, vr);
                yield break;
            }
            checks.Add(EffectPull(c, toward));
        }

        effectBefore = UseRowSnapshot();
        foreach (var check in checks)
            check.Arm?.Invoke();
        float finishedBefore = held.lastFinishedCast;
        float consumedBefore = c.data.lastConsumedItem;
        int usesBefore = UsesLeft(held);

        // The use, held through the item's own use time or until its cast finishes (as UseItem). J0 holds at least
        // 1 s so a zero-cast item shows its 0.5 s of use.
        bool started = false;
        bool leftHand = false;
        float progress = 0f;
        float usingFor = 0f;
        float useTime = GameTiming.UseSeconds(held);
        float lead =
            chest ? 2f
            : way is UseWay.Mouth or UseWay.Face ? 1.5f
            : 0f;
        float end = Now + Mathf.Max(GameTiming.Budget(useTime, lead), j0 ? 1.2f : 0f);
        float minEnd = Now + (j0 ? 1f : 0f);
        float mouthGap = float.MaxValue,
            mouthHandEyes = 0f;
        bool mouthPutAway = false,
            mouthSeen = false;
        try
        {
            while (Now < end)
            {
                if (held == null || HeldItem() != held)
                {
                    leftHand = true;
                    break;
                }
                if (Now >= minEnd && (held.finishedCast || held.lastFinishedCast > finishedBefore))
                    break;
                if (!chest)
                    HoldUse(way, left);
                // What the product's mouth route measures (PhysicalInteraction's mouth block), for a use that never
                // starts: the item's contact point to the mouth, the hand to the eyes, a slot that would take it.
                if (way == UseWay.Mouth)
                {
                    var rigNow = VRRig.Instance;
                    float gap = HeldGestures.OwnMouthGap(
                        rigNow.Hand(left),
                        left,
                        HeldGestures.OwnMouth(rigNow.Head)
                    );
                    if (gap < mouthGap)
                    {
                        mouthGap = gap;
                        mouthHandEyes = HeldGestures.EatHandToEyes(
                            rigNow,
                            rigNow.Hand(left),
                            left,
                            held,
                            HeldGestures.OwnMouth(rigNow.Head)
                        );
                    }
                    mouthPutAway |= Inventory.BodyInventory.Instance.TakesHeld(c, left);
                    mouthSeen |= Interact.PhysicalInteraction.PrimaryAtMouth;
                }
                started |= held.isUsingPrimary || held.finishedCast;
                if (held.isUsingPrimary)
                    usingFor += Time.unscaledDeltaTime;
                progress = Mathf.Max(progress, held.castProgress);
                EffectPoll(checks);
                yield return null;
            }
            if (held != null && (held.finishedCast || held.lastFinishedCast > finishedBefore))
                started = true;
            if (chest)
                PullAway(left);
            else
                ReleaseUse(way, left);
            SelfTestInputPatch.HoldPrimary = false;
            ResetFlatLook(c, vr);
            float released = Now;
            // J0: the release ends the use (CharacterItems.cs:209-211).
            float offAfter = -1f;
            string pressAfter = "";
            if (j0)
            {
                while (Now - released < 0.6f)
                {
                    if (held == null || !held.isUsingPrimary)
                    {
                        offAfter = Now - released;
                        break;
                    }
                    yield return null;
                }
                // What kept a chest press on: the item's contact and whether the hand itself was at the body.
                if (chest && offAfter < 0f)
                    pressAfter = F(
                        $"; 0.6 s after the pull-away the item at the body {HeldGestures.AtBody}, {HeldGestures.BodyGap:0.00} m off it, the hand at the body {HeldGestures.HandAtBody}"
                    );
            }
            while (EffectOpen(checks, released))
            {
                EffectPoll(checks);
                yield return null;
            }
            foreach (var check in checks)
            {
                if (check.Final)
                    check.Seen = check.Passed();
            }
            if (effectShot != null)
            {
                spawned.Add(effectShot.gameObject);
                yield return KeepRope(effectShot);
            }
            if (leftHand && !started)
                started = held == null || Bitten(c, held, consumedBefore, usesBefore);

            bool gone = held == null || HeldItem() != held;
            var parts = new List<string>
            {
                F(
                    $"used by {wayText}: primary use started {started}, cast progress {progress:0.00} of {useTime:0.0} s, left the hand {gone}"
                ),
            };
            foreach (var check in checks)
                parts.Add($"{check.What}: {(check.Seen ? "seen" : "NOT seen")}, {check.Values()}");
            if (j0)
                parts.Add(
                    F(
                        $"J0 (the game gives it no action): in use {usingFor:0.00} s while held, off {(offAfter >= 0f ? F($"{offAfter:0.00} s") : "not within 0.6 s")} after the release{pressAfter}"
                    )
                );
            if (effectShot != null)
                parts.Add("rope " + (ropeMissing ?? "spawned anchored to its anchor"));
            parts.AddRange(notes);
            parts.Add("components: " + UseRowComponents(item));
            var note = string.Join("; ", parts);

            EffectCheck missed = checks.Find(x => !x.Seen);
            if (!started)
                Fail(
                    $"primary use never started (route {ItemGestures.UseOf(held)}, the game allows a primary use {held != null && held.CanUsePrimary()}{(way == UseWay.Mouth ? F($", at the mouth: contact point closest {mouthGap:0.00} m, hand {mouthHandEyes:0.00} m from the eyes then, a body slot would take it {mouthPutAway}, the product saw it at the mouth {mouthSeen}") : "")}): {note}"
                );
            else if (j0 && usingFor < 0.5f)
                Fail("J0: the use was not held 0.5 s: " + note);
            else if (j0 && (offAfter < 0f || offAfter > 0.3f))
                Fail("J0: the use did not stop within 0.3 s of the release: " + note);
            else if (missed != null)
                Fail(missed.What + " did not show: " + note);
            else if (effectShot != null && ropeMissing != null)
                Fail("the anchor brought no rope: " + note);
            else
                Note(note);
        }
        finally
        {
            if (effectPetrify && c != null)
                c.data.SetPetrify(0);
            if (hookWall != null)
                UnityEngine.Object.Destroy(hookWall);
        }
        // A hook still pulling its holder through the air was not dropped within DropHeld's 3 s: land first.
        if (hook != null && c != null)
            yield return WaitFor(() => c.data.isGrounded && c.data.groundedFor > 0.3f, 5f);
        yield return DropHeld();
        const string Removed =
            "; the harness then removed it from the hand (canDrop off: never dropped)";
        if (heldRemoved && stepOk)
            stepNote += Removed;
        else if (heldRemoved)
            failNote += Removed;
    }

    /// <summary>
    /// J13, an item that acts while held (<c>BingBongShieldWhileHolding</c>, BingBongShieldWhileHolding.cs:31-39): in the
    /// hand it gives its holder the BingBongShield affliction, renewed every 1.5 s for 2 s, which makes them invincible
    /// (CharacterData.RecalculateInvincibility, CharacterData.cs:542-550, so judged by the affliction); dropped, the shield runs out. God mode clears
    /// afflictions, so it is off for the judge.
    /// </summary>
    IEnumerator EffectShield(Character c, Item item)
    {
        var afflictions = c.refs.afflictions;
        const Affliction.AfflictionType Shield = Affliction.AfflictionType.BingBongShield;
        bool Shielded() => afflictions.HasAfflictionType(Shield, out _);
        UseRowGodOff();
        SandboxActions.ClearAll(c);
        yield return null;
        float from = Now;
        yield return WaitFor(Shielded, 2.5f);
        bool held = Shielded();
        float heldAfter = Now - from;
        yield return DropHeld();
        // An undroppable item is removed, not dropped (DropHeld): the drop half of the judge never ran.
        string left = heldRemoved
            ? "removed by the harness (canDrop off, never dropped)"
            : "dropped";
        from = Now;
        yield return WaitFor(() => !Shielded(), 4f);
        bool ended = !Shielded();
        var note = F(
            $"held: shield {(held ? F($"on after {heldAfter:0.0} s") : "never on in 2.5 s")}; {left}: shield {(ended ? F($"off after {Now - from:0.0} s") : "still on after 4 s")}; components: {UseRowComponents(item)}"
        );
        if (heldRemoved)
            Fail("J13 cannot judge the drop: the game never drops this item: " + note);
        else if (!held)
            Fail("J13 the held item gave no shield: " + note);
        else if (!ended)
            Fail("J13 the shield outlived the drop: " + note);
        else
            Note(note);
    }

    /// <summary>
    /// The action map (J0-J12): every firing <c>ItemAction</c> on the item into one judge, or bookkeeping that needs
    /// none. Returns the failure for the first action without a judge, else null. Fills <paramref name="seeds"/> with
    /// the statuses the judges need room in.
    /// </summary>
    // From decomp: every "class .* : ItemAction" (47 classes, PEAK 3.1.0).
    string EffectMap(
        Item held,
        Character c,
        List<EffectCheck> checks,
        Dictionary<STATUS, float> seeds,
        List<string> notes
    )
    {
        var afflictions = c.refs.afflictions;
        var statusChange = new Dictionary<STATUS, float>();
        foreach (var action in held.GetComponentsInChildren<ItemAction>(true))
        {
            // The Mandrake's Curse cure, off until a cook turns it on (CookingBehavior_EnableScripts.cs:9-19), #235.
            // Said only for an action that would hook a use: a disabled bookkeeping one is noise.
            if (!action.enabled && EffectHooked(action))
                notes.Add(
                    $"{action.GetType().Name} is disabled on the item (a cook may enable it): it does not run"
                );
            if (!EffectFires(action))
                continue;
            switch (action)
            {
                // Bookkeeping: consumption, uses, animation, stats. Action_ApplySuperJump and Action_WarpRandomly have
                // no RunAction of their own (Action_ApplySuperJump.cs:3-5 is empty, Action_WarpRandomly.cs has no override), so
                // their use does nothing to judge.
                case Action_Consume
                or Action_ReduceUses
                or Action_PlayAnimation
                or Action_PlayItemAnimation
                or Action_IncrementSteamStat
                or Action_ThrowAchievement
                or Action_TryHotDogAchievement
                or Action_ApplySuperJump
                or Action_WarpRandomly:
                    break;
                case Action_RestoreHunger restore:
                    EffectAdd(statusChange, STATUS.Hunger, -restore.restorationAmount);
                    break;
                case Action_ModifyStatus modify:
                    if (modify.ifSkeleton)
                        notes.Add(
                            "Action_ModifyStatus for skeletons only: does nothing to a living scout"
                        );
                    else
                        EffectAdd(statusChange, modify.statusType, modify.changeAmount);
                    break;
                case Action_ClearAllStatus clear:
                    effectGodOff = true;
                    checks.Add(EffectClearAll(afflictions, clear, seeds));
                    break;
                // Subclasses of Action_ApplyAffliction first.
                case Action_SuperJumpAmulet jump:
                    effectGodOff = effectPetrify = true;
                    EffectAfflictionOf(
                        checks,
                        notes,
                        afflictions,
                        jump.affliction,
                        1f,
                        "Action_SuperJumpAmulet"
                    );
                    checks.Add(EffectPetrifyRise(afflictions, c, jump.petrifyPerUse));
                    break;
                case Action_ApplyMassAffliction mass:
                    if (mass.ignoreCaster)
                    {
                        // TryAddAfflictionToLocalCharacter skips the holder (Action_ApplyMassAffliction.cs:43).
                        notes.Add(
                            "Action_ApplyMassAffliction affects others only; not judged solo"
                        );
                        effectJudged = true;
                    }
                    else
                    {
                        effectGodOff = true;
                        EffectAfflictionOf(
                            checks,
                            notes,
                            afflictions,
                            mass.affliction,
                            1f,
                            "Action_ApplyMassAffliction"
                        );
                    }
                    break;
                case Action_ApplyAffliction apply:
                    effectGodOff = true;
                    EffectAfflictionOf(
                        checks,
                        notes,
                        afflictions,
                        apply.affliction,
                        1f,
                        "Action_ApplyAffliction"
                    );
                    break;
                case Action_Numb:
                    effectGodOff = true;
                    checks.Add(
                        EffectAffliction(
                            afflictions,
                            Affliction.AfflictionType.Numb,
                            1f,
                            "Action_Numb"
                        )
                    );
                    break;
                case Action_ApplyInfiniteStamina:
                    effectGodOff = true;
                    checks.Add(
                        EffectAffliction(
                            afflictions,
                            Affliction.AfflictionType.InfiniteStamina,
                            1f,
                            "Action_ApplyInfiniteStamina"
                        )
                    );
                    break;
                case Action_InflictPoison poison:
                    effectGodOff = true;
                    // The affliction is added at once (Action_InflictPoison.cs:13); its delay is for the damage. Capped
                    // to stay inside the row budget.
                    checks.Add(
                        EffectAffliction(
                            afflictions,
                            Affliction.AfflictionType.PoisonOverTime,
                            Mathf.Min(poison.delay + 1f, 5f),
                            "Action_InflictPoison"
                        )
                    );
                    break;
                case Action_HealingGem gem:
                    effectGodOff = effectPetrify = true;
                    EffectAfflictionOf(
                        checks,
                        notes,
                        afflictions,
                        gem.healingAffliction,
                        1f,
                        "Action_HealingGem"
                    );
                    break;
                case Action_GiveExtraStamina or Action_MoraleBoost:
                    effectGodOff = true;
                    checks.Add(EffectStamina(c, action.GetType().Name));
                    break;
                case Action_RandomMushroomEffect shroom:
                    effectGodOff = true;
                    checks.Add(EffectMushroom(c, shroom, seeds));
                    break;
                case Action_AddOrRemoveThorns thorns:
                    effectGodOff = true;
                    checks.Add(EffectThorns(afflictions, thorns.thornCount));
                    break;
                case Action_StrangeGem strange:
                    string gemFail = EffectGem(held, strange, checks);
                    if (gemFail != null)
                        return gemFail;
                    break;
                case Action_LightCandle or Action_LightLantern or Action_Flare:
                    if (!effectLight)
                        checks.Add(EffectLit(held, action.GetType().Name));
                    effectLight = true;
                    break;
                case Action_Spawn spawn:
                    checks.Add(
                        EffectSpawned(
                            spawn.objectToSpawn != null ? spawn.objectToSpawn.name : null,
                            "Action_Spawn"
                        )
                    );
                    break;
                case Action_RaycastSpawnSomething raySpawn:
                    checks.Add(
                        EffectSpawned(
                            raySpawn.prefabToSpawn != null ? raySpawn.prefabToSpawn.name : null,
                            "Action_RaycastSpawnSomething"
                        )
                    );
                    break;
                case Action_ConsumeAndSpawn consumeSpawn:
                    checks.Add(
                        EffectInHand(held, consumeSpawn.itemToSpawn, "Action_ConsumeAndSpawn")
                    );
                    break;
                case Action_SpawnGuidebookPage:
                    checks.Add(EffectInHand(held, null, "Action_SpawnGuidebookPage"));
                    break;
                case Action_WarpToRandomPlayer:
                    checks.Add(EffectRefund(c, held));
                    break;
                case Action_LaunchPlayer:
                    warpedForProp = true;
                    checks.Add(EffectLaunch(c));
                    break;
                // No judge in this row: another step owns it, or a solo row cannot judge it safely.
                case Action_RaycastDart
                or Action_Antizooka
                or Action_Balloon
                or Action_Parasol
                or Action_ShowBinocularOverlay
                or Action_OverrideCamera
                or Action_Passport
                or Action_Guidebook
                or Action_CloneSelectedItem
                or Action_AskBingBong
                or Action_CallScoutmaster
                or Action_SacrificeFriend
                or Action_BecomeSkeleton
                or Action_Die
                or Action_WarpToBiome
                or Action_LightRocketPack:
                    return $"no judge for {action.GetType().Name}: another step owns it or a solo row cannot judge it";
                default:
                    return $"no judge for {action.GetType().Name}: not in the judge map";
            }
        }
        // Hot and Cold cancel in the game: adding one first takes the other away and adds only what is left
        // (CharacterAfflictions.cs:776-793), so they cannot both be seeded. Cure-All lowers both: its Cold seed zeroed
        // its Hot seed. Hot is judged, Cold is left out.
        bool hotAndCold =
            statusChange.TryGetValue(STATUS.Hot, out float hotChange)
            && hotChange < 0f
            && statusChange.TryGetValue(STATUS.Cold, out float coldChange)
            && coldChange < 0f;
        if (hotAndCold)
            notes.Add("Cold not judged: the game cancels it against the Hot seed");
        foreach (var entry in statusChange)
        {
            if (entry.Value == 0f || (hotAndCold && entry.Key == STATUS.Cold))
                continue;
            effectGodOff = true;
            if (entry.Value < 0f)
            {
                float room = entry.Key == STATUS.Hunger ? 0.5f : Mathf.Min(0.5f, -entry.Value);
                seeds[entry.Key] = Mathf.Max(
                    seeds.TryGetValue(entry.Key, out var s) ? s : 0f,
                    room
                );
            }
            checks.Add(
                entry.Key == STATUS.Hunger && entry.Value < 0f
                    ? EffectFood(c, held, entry.Value)
                    : EffectStatus(afflictions, entry.Key, entry.Value)
            );
        }
        return null;
    }

    /// <summary>Most cooks <see cref="EffectCook"/> makes: a behaviour may ask for more than one
    /// (<c>cookedAmountToTrigger</c>, AdditionalCookingBehavior.cs:5-22).</summary>
    const int CookTries = 3;

    /// <summary>
    /// A cooked row's cook (#280): the hooked actions off on the held item that a <c>CookingBehavior_EnableScripts</c>
    /// on it lists (CookingBehavior_EnableScripts.cs:9-19), then cooked through the game's own call
    /// (<c>ItemCooking.FinishCooking</c>, ItemCooking.cs:264; each adds one cooked amount, :175-188, and runs the
    /// behaviours, :112-119) until every one is enabled, at most <see cref="CookTries"/> times. Fails when the item has
    /// none, or when they are still off after the cooks; skips an item the cook wrecks (<c>wreckWhenCooked</c> destroys
    /// its actions, :213-218). The note names the cooks and the actions enabled.
    /// </summary>
    IEnumerator EffectCook(Item held, Action<string> note)
    {
        var cooking = held.cooking;
        if (cooking == null)
        {
            Fail($"could not set up: the given {held.name} has no ItemCooking");
            yield break;
        }
        if (cooking.wreckWhenCooked)
        {
            SetupSkip(
                $"{held.name} is wrecked by a cook (ItemCooking.wreckWhenCooked): no cooked use to judge"
            );
            yield break;
        }
        var off = new List<ItemAction>();
        foreach (var behaviour in cooking.additionalCookingBehaviors)
        {
            if (
                behaviour is not CookingBehavior_EnableScripts enable
                || enable.scriptsToEnable == null
            )
                continue;
            foreach (var script in enable.scriptsToEnable)
            {
                if (
                    script is ItemAction a
                    && a != null
                    && !a.enabled
                    && EffectHooked(a)
                    && !off.Contains(a)
                )
                    off.Add(a);
            }
        }
        if (off.Count == 0)
        {
            Fail(
                $"could not set up: no hooked action on the given {held.name} waits for a cook (CookingBehavior_EnableScripts): "
                    + UseRowComponents(held)
            );
            yield break;
        }
        bool AllOn()
        {
            foreach (var a in off)
            {
                if (a == null || !a.enabled)
                    return false;
            }
            return true;
        }
        int cooks = 0;
        for (; cooks < CookTries && !AllOn(); cooks++)
        {
            cooking.FinishCooking();
            yield return Wait(0.3f);
        }
        var names = new List<string>();
        var still = new List<string>();
        foreach (var a in off)
        {
            string n = a != null ? a.GetType().Name : "(destroyed)";
            names.Add(n);
            if (a == null || !a.enabled)
                still.Add(n);
        }
        if (still.Count > 0)
        {
            Fail(
                F(
                    $"{cooks} cook(s) of the given {held.name} (cooked amount {cooking.timesCookedLocal}) left these actions off: {string.Join(", ", still)}"
                )
            );
            yield break;
        }
        note(F($"cooked {cooks} time(s) first, enabling {string.Join(", ", names)}"));
    }

    /// <summary>The action runs on a normal use: Subscribe hooks only these (ItemAction.cs:31-78). A release cancels
    /// the use, which runs OnCancelled (CharacterItems.cs:209-211, Item.cs:918-923); OnReleased is never hooked. A
    /// disabled action hooks nothing: it subscribes in OnEnable and Start (ItemActionBase.cs:13-23).</summary>
    static bool EffectFires(ItemAction a) => a.enabled && EffectHooked(a);

    static bool EffectHooked(ItemAction a) =>
        a.OnPressed || a.OnHeld || a.OnCastFinished || a.OnCancelled || a.OnConsumed;

    static void EffectAdd(Dictionary<STATUS, float> into, STATUS status, float change) =>
        into[status] = (into.TryGetValue(status, out var was) ? was : 0f) + change;

    /// <summary>The game adds a status in whole steps of this (<c>AddStatus</c>, CharacterAfflictions.cs:824-826, floors
    /// to it): a 0.12 Poison seed landed as 0.10.</summary>
    const float StatusStep = 0.025f;

    /// <summary>Adds the seeds through the game (<c>AddStatus</c>, CharacterAfflictions.cs:712), scaled to 0.7 in all and
    /// rounded up to the game's <see cref="StatusStep"/>, and reads each
    /// back. A Hunger seed first lifts a <c>NoHunger</c> affliction: the game refuses Hunger under it (:753, a lit
    /// campfire's buff, Campfire.cs:243-250). Null when every seed stuck.</summary>
    static string EffectSeed(CharacterAfflictions afflictions, Dictionary<STATUS, float> seeds)
    {
        float total = 0f;
        foreach (var entry in seeds)
            total += entry.Value;
        // 0.7, not the 0.8 the sum may reach: each seed rounds up by under a step, and 0.99 passes out (:220).
        float scale = total > 0.7f ? 0.7f / total : 1f;
        var scaled = new List<KeyValuePair<STATUS, float>>(seeds);
        foreach (var entry in scaled)
        {
            float want = Mathf.Ceil(entry.Value * scale / StatusStep - 0.001f) * StatusStep;
            seeds[entry.Key] = want;
            if (entry.Key == STATUS.Hunger)
                afflictions.RemoveAffliction(Affliction.AfflictionType.NoHunger);
            bool added = SandboxActions.AddStatus(entry.Key, want);
            float got = afflictions.GetCurrentStatus(entry.Key);
            if (got < want - StatusStep * 0.5f)
                return F(
                    $"{entry.Key} seed did not stick ({got:0.000} of {want:0.000}; AddStatus {added}, can get hungry {afflictions.canGetHungry}, statuses locked {afflictions.character.statusesLocked}, status sum {afflictions.statusSum:0.00}, statuses [{EffectStatusList(afflictions)}], seeds asked [{string.Join(", ", seeds)}], afflictions [{EffectAfflictionList(afflictions)}])"
                );
        }
        return null;
    }

    /// <summary>Every status above zero with its value, for a seed failure.</summary>
    static string EffectStatusList(CharacterAfflictions afflictions)
    {
        var parts = new List<string>();
        foreach (STATUS s in Enum.GetValues(typeof(STATUS)))
        {
            float v = afflictions.GetCurrentStatus(s);
            if (v > 0f)
                parts.Add(F($"{s} {v:0.000}"));
        }
        return string.Join(", ", parts);
    }

    /// <summary>The character's affliction types, for a seed failure.</summary>
    static string EffectAfflictionList(CharacterAfflictions afflictions)
    {
        var names = new List<string>();
        foreach (var a in afflictions.afflictionList)
            names.Add(a.GetAfflictionType().ToString());
        return string.Join(", ", names);
    }

    /// <summary>Polls every open latched check.</summary>
    static void EffectPoll(List<EffectCheck> checks)
    {
        foreach (var check in checks)
        {
            if (!check.Final && !check.Seen && check.Passed())
                check.Seen = true;
        }
    }

    /// <summary>A check still waits: a latched one unseen within its window, or a final one before its end.</summary>
    static bool EffectOpen(List<EffectCheck> checks, float released)
    {
        foreach (var check in checks)
        {
            if (Now - released < check.Within && (check.Final || !check.Seen))
                return true;
        }
        return false;
    }

    /// <summary>J1 food: eaten (<c>lastConsumedItem</c>, CharacterData.cs:170, or a use spent, <see cref="Bitten"/>)
    /// and Hunger down by at least half of min(-change, before), as <see cref="UseItem"/> judges it
    /// (Action_RestoreHunger.cs:7, Action_ModifyStatus.cs:12-44).</summary>
    static EffectCheck EffectFood(Character c, Item held, float change)
    {
        var afflictions = c.refs.afflictions;
        float before = 0f;
        float consumed = 0f;
        int uses = -1;
        bool eaten = false;
        return new EffectCheck
        {
            What = "J1 food (Hunger)",
            Arm = () =>
            {
                before = afflictions.GetCurrentStatus(STATUS.Hunger);
                consumed = c.data.lastConsumedItem;
                uses = UsesLeft(held);
            },
            Passed = () =>
            {
                eaten |=
                    c.data.lastConsumedItem != consumed
                    || (held != null && UsesLeft(held) >= 0 && UsesLeft(held) < uses);
                return eaten
                    && before - afflictions.GetCurrentStatus(STATUS.Hunger)
                        >= Mathf.Min(-change, before) * 0.5f;
            },
            Values = () =>
                F(
                    $"eaten {eaten}, Hunger {before:0.00} -> {afflictions.GetCurrentStatus(STATUS.Hunger):0.00} (item changes it by {change:+0.00;-0.00})"
                ),
        };
    }

    /// <summary>J2 status (<c>Action_ModifyStatus</c>, Action_ModifyStatus.cs:12-44): down by at least half of
    /// min(-change, before) after its seed, or up by at least half the change.</summary>
    static EffectCheck EffectStatus(CharacterAfflictions afflictions, STATUS status, float change)
    {
        float before = 0f;
        return new EffectCheck
        {
            What = $"J2 status ({status})",
            Arm = () => before = afflictions.GetCurrentStatus(status),
            Passed = () =>
            {
                float now = afflictions.GetCurrentStatus(status);
                return change < 0f
                    ? before - now >= Mathf.Min(-change, before) * 0.5f && before > 0f
                    : now - before >= change * 0.5f;
            },
            Values = () =>
                F(
                    $"{status} {before:0.00} -> {afflictions.GetCurrentStatus(status):0.00} (item changes it by {change:+0.00;-0.00})"
                ),
        };
    }

    /// <summary>J3 clear all (<c>Action_ClearAllStatus</c>, Action_ClearAllStatus.cs:19-30): two statuses it does
    /// not exclude, seeded 0.2 each, both fall by at least three quarters.</summary>
    static EffectCheck EffectClearAll(
        CharacterAfflictions afflictions,
        Action_ClearAllStatus clear,
        Dictionary<STATUS, float> seeds
    )
    {
        var picked = new List<STATUS>(2);
        // Cold last: it cancels against a Hot seed (see the statusChange loop).
        foreach (var s in new[] { STATUS.Poison, STATUS.Injury, STATUS.Hunger, STATUS.Cold })
        {
            if (picked.Count < 2 && !clear.otherExclusions.Contains(s))
                picked.Add(s);
        }
        foreach (var s in picked)
            seeds[s] = Mathf.Max(seeds.TryGetValue(s, out var was) ? was : 0f, 0.2f);
        var before = new float[picked.Count];
        return new EffectCheck
        {
            What = "J3 clear all (" + string.Join(", ", picked) + ")",
            Arm = () =>
            {
                for (int i = 0; i < picked.Count; i++)
                    before[i] = afflictions.GetCurrentStatus(picked[i]);
            },
            Passed = () =>
            {
                for (int i = 0; i < picked.Count; i++)
                {
                    if (
                        before[i] - afflictions.GetCurrentStatus(picked[i]) < before[i] * 0.75f
                        || before[i] <= 0f
                    )
                        return false;
                }
                return picked.Count > 0;
            },
            Values = () =>
            {
                var parts = new List<string>();
                for (int i = 0; i < picked.Count; i++)
                    parts.Add(
                        F(
                            $"{picked[i]} {before[i]:0.00} -> {afflictions.GetCurrentStatus(picked[i]):0.00}"
                        )
                    );
                return string.Join(", ", parts);
            },
        };
    }

    /// <summary>J4 for an action that carries its own affliction: the type it adds
    /// (<c>Affliction.GetAfflictionType</c>, Peak.Afflictions/Affliction.cs:95). An action with none does nothing
    /// (Action_ApplyAffliction.cs:12-16), which the note says.</summary>
    static void EffectAfflictionOf(
        List<EffectCheck> checks,
        List<string> notes,
        CharacterAfflictions afflictions,
        Affliction affliction,
        float within,
        string action
    )
    {
        if (affliction == null)
        {
            notes.Add(action + " carries no affliction: its use adds none");
            return;
        }
        checks.Add(EffectAffliction(afflictions, affliction.GetAfflictionType(), within, action));
    }

    /// <summary>J4 affliction: <c>HasAfflictionType</c> (CharacterAfflictions.cs:1303) turns true after ClearAll, or an
    /// item action gave it (<see cref="SelfTestAfflictionPatch"/>, which counts no other source): Chaos removes itself
    /// as it lands and a MassSuperJump can end between two polls.</summary>
    static EffectCheck EffectAffliction(
        CharacterAfflictions afflictions,
        Affliction.AfflictionType type,
        float within,
        string action
    )
    {
        bool before = false;
        int given = 0;
        // Which evidence passed, latched with the pass: the note names it, not a reread at the end that can disagree.
        string source = null;
        bool appeared = false;
        return new EffectCheck
        {
            What = $"J4 affliction {type} ({action})",
            Within = within,
            Arm = () =>
            {
                before = afflictions.HasAfflictionType(type, out _);
                given = SelfTestAfflictionPatch.Count(type);
                source = null;
                appeared = false;
            },
            Passed = () =>
            {
                if (SelfTestAfflictionPatch.Count(type) > given)
                    source = SelfTestAfflictionPatch.Source(type);
                else if (!before && afflictions.HasAfflictionType(type, out _))
                    appeared = true;
                return source != null || appeared;
            },
            Values = () =>
            {
                bool now = afflictions.HasAfflictionType(type, out _);
                if (source != null)
                {
                    int adds = SelfTestAfflictionPatch.Count(type) - given;
                    // The source is the class whose code ran: a base for a subclass calling it (Action_SuperJumpAmulet.cs:13).
                    string from =
                        source == action ? $"by {action}" : $"in {source} code, run for {action}";
                    return $"as an item-action add {from} ({(adds == 1 ? "once" : $"{adds} times")}); "
                        + (
                            now
                                ? $"{type} {(before ? "present" : "absent")} before the use, present now"
                                : "not present after: it acts once and is removed"
                        );
                }
                if (appeared)
                    return $"as {type} appearing after the use, absent before it{(now ? "" : "; gone again by the end of the row")}";
                return $"{type} {(before ? "present" : "absent")} before the use, {(now ? "present" : "absent")} now, no item-action add";
            },
        };
    }

    /// <summary>J4, the super jump amulet's petrify (<c>AddStatus(Petrify, petrifyPerUse)</c>,
    /// Peak/Action_SuperJumpAmulet.cs:14): the Petrify status rises by half of it, or the petrify amount
    /// (CharacterData.cs:371) rises.</summary>
    static EffectCheck EffectPetrifyRise(
        CharacterAfflictions afflictions,
        Character c,
        float perUse
    )
    {
        float before = 0f;
        int amountBefore = 0;
        return new EffectCheck
        {
            What = "J4 petrify (Action_SuperJumpAmulet)",
            Arm = () =>
            {
                before = afflictions.GetCurrentStatus(STATUS.Petrify);
                amountBefore = c.data.petrifyAmount;
            },
            Passed = () =>
                afflictions.GetCurrentStatus(STATUS.Petrify) - before >= perUse * 0.5f
                || c.data.petrifyAmount > amountBefore,
            Values = () =>
                F(
                    $"Petrify {before:0.00} -> {afflictions.GetCurrentStatus(STATUS.Petrify):0.00} (per use {perUse:0.00}), amount {amountBefore} -> {c.data.petrifyAmount}"
                ),
        };
    }

    /// <summary>J5 extra stamina (<c>Character.AddExtraStamina</c>, Character.cs:1670; <c>extraStamina</c>,
    /// CharacterData.cs:205), from 0 so the clamp at 1 leaves it room. Morale boost reaches its caster
    /// (MoraleBoost.cs:7-26).</summary>
    static EffectCheck EffectStamina(Character c, string action)
    {
        float before = 0f;
        return new EffectCheck
        {
            What = $"J5 extra stamina ({action})",
            Seed = () => c.SetExtraStamina(0f),
            Arm = () => before = c.data.extraStamina,
            Passed = () => c.data.extraStamina > before + 0.005f,
            Values = () => F($"extra stamina {before:0.00} -> {c.data.extraStamina:0.00}"),
        };
    }

    /// <summary>
    /// J5 random mushroom (<c>Action_RandomMushroomEffect</c>, Action_RandomMushroomEffect.cs:24-43): the effect the
    /// game picks is <c>MushroomManager.mushroomEffects[mushroomTypeIndex % n]</c> (MushroomManager.cs:12-14), with
    /// <c>mushroomStamAmt</c> x 0.05 extra stamina. With stamina it judges that; without, the effect's own sign
    /// (:45-127): an affliction (0, 1, 2, 3, 6, 9), Hunger down (4), a push (5), a fall (7), Spores up (8). Most wait
    /// 3 s.
    /// </summary>
    static EffectCheck EffectMushroom(
        Character c,
        Action_RandomMushroomEffect shroom,
        Dictionary<STATUS, float> seeds
    )
    {
        var afflictions = c.refs.afflictions;
        var manager = MushroomManager.instance;
        int effect;
        int stamina = 0;
        if (shroom.useDebugEffect)
            effect = shroom.debugEffect;
        else if (manager != null && manager.mushroomEffects.Length > 0)
        {
            int index = shroom.mushroomTypeIndex % manager.mushroomEffects.Length;
            effect = manager.mushroomEffects[index];
            stamina = manager.mushroomStamAmt[index];
        }
        else
        {
            return new EffectCheck
            {
                What = "J5 random mushroom",
                Passed = () => false,
                Values = () =>
                    "no MushroomManager: the use does nothing (Action_RandomMushroomEffect.cs:29-31)",
            };
        }
        if (stamina == 0 && effect == 4)
            seeds[STATUS.Hunger] = Mathf.Max(
                seeds.TryGetValue(STATUS.Hunger, out var s) ? s : 0f,
                0.3f
            );
        Affliction.AfflictionType? type = effect switch
        {
            0 => Affliction.AfflictionType.InfiniteStamina,
            1 => Affliction.AfflictionType.FasterBoi,
            2 => Affliction.AfflictionType.LowGravity,
            3 => Affliction.AfflictionType.Invincibility,
            6 => Affliction.AfflictionType.Blind,
            9 => Affliction.AfflictionType.Numb,
            _ => null,
        };
        float extraBefore = 0f;
        float hungerBefore = 0f;
        float sporesBefore = 0f;
        float speed = 0f;
        bool fell = false;
        return new EffectCheck
        {
            What = $"J5 random mushroom (effect {effect}, stamina {stamina})",
            Within = 4.5f,
            Seed = () => c.SetExtraStamina(0f),
            Arm = () =>
            {
                extraBefore = c.data.extraStamina;
                hungerBefore = afflictions.GetCurrentStatus(STATUS.Hunger);
                sporesBefore = afflictions.GetCurrentStatus(STATUS.Spores);
            },
            Passed = () =>
            {
                speed = Mathf.Max(speed, c.data.avarageVelocity.magnitude);
                fell |= c.data.fallSeconds > 0f;
                if (stamina > 0)
                    return c.data.extraStamina > extraBefore + 0.005f;
                return effect switch
                {
                    4 => hungerBefore - afflictions.GetCurrentStatus(STATUS.Hunger) >= 0.075f,
                    5 => speed > 2f,
                    7 => fell,
                    8 => afflictions.GetCurrentStatus(STATUS.Spores) - sporesBefore >= 0.1f,
                    _ => type.HasValue && afflictions.HasAfflictionType(type.Value, out _),
                };
            },
            Values = () =>
                F(
                    $"extra stamina {extraBefore:0.00} -> {c.data.extraStamina:0.00}, Hunger {hungerBefore:0.00} -> {afflictions.GetCurrentStatus(STATUS.Hunger):0.00}, Spores {sporesBefore:0.00} -> {afflictions.GetCurrentStatus(STATUS.Spores):0.00}, top speed {speed:0.0} m/s, fell {fell}, affliction {(type.HasValue ? type.Value.ToString() : "none")}"
                ),
        };
    }

    /// <summary>J5b thorns (<c>Action_AddOrRemoveThorns</c>, Action_AddOrRemoveThorns.cs:15-43): the stuck thorns
    /// (<c>thornData.stuckThornIndices</c>, CharacterAfflictions.cs:1745) change in the sign of the count. A removal
    /// first gets one thorn (<c>AddThorn(0, 999)</c>, as the console's GetThorned, CharacterAfflictions.cs:1633); if
    /// none sticks, it is judged "not more thorns".</summary>
    static EffectCheck EffectThorns(CharacterAfflictions afflictions, int count)
    {
        int before = 0;
        bool seeded = false;
        return new EffectCheck
        {
            What = F($"J5b thorns ({count:+0;-0})"),
            Seed = () =>
            {
                if (count >= 0)
                    return;
                int had = EffectThornCount(afflictions);
                afflictions.AddThorn(0, 999);
                seeded = EffectThornCount(afflictions) > had;
            },
            Arm = () => before = EffectThornCount(afflictions),
            Passed = () =>
            {
                int now = EffectThornCount(afflictions);
                return count > 0 ? now > before
                    : seeded ? now < before
                    : now <= before;
            },
            Values = () =>
                $"thorns {before} -> {EffectThornCount(afflictions)}{(count < 0 && !seeded ? " (no thorn could be seeded: judged not more thorns)" : "")}",
        };
    }

    static int EffectThornCount(CharacterAfflictions afflictions) =>
        afflictions.thornData.stuckThornIndices != null
            ? afflictions.thornData.stuckThornIndices.Count
            : 0;

    /// <summary>J6 gem (<c>Action_StrangeGem</c>, Action_StrangeGem.cs:5-11): <c>ToggleGem</c> on the
    /// <c>AmuletBase</c> beside it always sets <c>PowerEnabled</c> true, as <c>oneWayUse</c> is always true
    /// (Peak/AmuletBase.cs:25, :71-78). Forced off first when it starts on, so the use has something to change.
    /// Null, or the setup failure.</summary>
    static string EffectGem(Item held, Action_StrangeGem gem, List<EffectCheck> checks)
    {
        if (!gem.TryGetComponent<AmuletBase>(out _))
            return "no AmuletBase beside Action_StrangeGem; the use does nothing";
        if (!held.data.TryGetDataEntry<BoolItemData>(DataEntryKey.PowerEnabled, out _))
            return "no PowerEnabled item data on the gem (AmuletBase.Start, Peak/AmuletBase.cs:36-41)";
        bool forced = false;
        checks.Add(
            new EffectCheck
            {
                What = "J6 gem (Action_StrangeGem)",
                Seed = () =>
                {
                    if (
                        held.data.TryGetDataEntry<BoolItemData>(
                            DataEntryKey.PowerEnabled,
                            out var on
                        ) && on.Value
                    )
                    {
                        on.Value = false;
                        forced = true;
                    }
                },
                Passed = () => EffectPower(held),
                Values = () =>
                    $"PowerEnabled {(forced ? "forced off first" : "off at the give")} -> {EffectPower(held)}",
            }
        );
        return null;
    }

    static bool EffectPower(Item held) =>
        held != null
        && held.data.TryGetDataEntry<BoolItemData>(DataEntryKey.PowerEnabled, out var on)
        && on.Value;

    /// <summary>J7 light: <c>FlareActive</c> flips (<see cref="HandLights.IsLit"/>; Candle.cs:168-192,
    /// Lantern.cs:183-208, Flare.cs:57); a lantern lit by the use also burns fuel (Lantern.cs:162-171). A candle or
    /// lantern toggles, so one lit before the use is judged on the flip.</summary>
    static EffectCheck EffectLit(Item held, string what)
    {
        var lantern = held.GetComponent<Lantern>();
        bool before = false;
        float litAt = -1f;
        float fuelAtLit = -1f;
        bool Lit() => held != null && HandLights.IsLit(held);
        return new EffectCheck
        {
            What = $"J7 light ({what})",
            Within = lantern != null ? 2f : 1f,
            Arm = () => before = Lit(),
            Passed = () =>
            {
                bool lit = Lit();
                if (lit == before)
                    return false;
                if (!lit || lantern == null)
                    return true;
                if (litAt < 0f)
                {
                    litAt = Now;
                    fuelAtLit = Fuel(held);
                    return false;
                }
                return Fuel(held) < fuelAtLit;
            },
            Values = () =>
                F(
                    $"lit {before} -> {Lit()}{(before ? " (lit before the use: judged the flip)" : "")}{(lantern != null ? F($", fuel {fuelAtLit:0.0} when lit -> {Fuel(held):0.0}") : "")}"
                ),
        };
    }

    /// <summary>J8 spawn: a fresh root named after the prefab (<c>Action_Spawn.RPCSpawn</c>, Action_Spawn.cs:20-22;
    /// <c>PhotonNetwork.Instantiate</c> in Peak/Action_RaycastSpawnSomething.cs:37) within 3 s.</summary>
    EffectCheck EffectSpawned(string prefab, string action)
    {
        GameObject found = null;
        return new EffectCheck
        {
            What = $"J8 spawn {prefab ?? "(no prefab)"} ({action})",
            Within = 3f,
            Passed = () =>
                prefab != null
                && effectBefore != null
                && (found = UseRowFreshNamed(effectBefore, prefab)) != null,
            Values = () => found != null ? $"{found.name} spawned" : "nothing spawned",
        };
    }

    /// <summary>J8, an item that turns into another in the hand: <c>InstantiateAndGrab</c> after the used one is gone
    /// (Action_ConsumeAndSpawn.cs:8-36, Action_SpawnGuidebookPage.cs:8-40). Matched by <c>itemID</c> when the
    /// action names the item, else any other item in the hand.</summary>
    EffectCheck EffectInHand(Item held, Item spawn, string action)
    {
        ushort heldId = held.itemID;
        Item now = null;
        return new EffectCheck
        {
            What = $"J8 in hand {(spawn != null ? spawn.name : "a new item")} ({action})",
            Within = 3f,
            Passed = () =>
            {
                var h = HeldItem();
                bool ok =
                    h != null
                    && h != held
                    && (spawn != null ? h.itemID == spawn.itemID : h.itemID != heldId);
                if (ok && now == null)
                {
                    now = h;
                    spawned.Add(h.gameObject);
                }
                return ok;
            },
            Values = () => now != null ? $"{now.name} in hand" : "no new item in hand",
        };
    }

    /// <summary>J11 warp to a random player, solo: no one to warp to, so the game refunds the use
    /// (<c>IncreaseUsesRPC</c>, Action_WarpToRandomPlayer.cs:27-31, :37-42) and the body stays.</summary>
    static EffectCheck EffectRefund(Character c, Item held)
    {
        int uses = -1;
        var at = Vector3.zero;
        return new EffectCheck
        {
            What = "J11 warp to a random player (solo refund)",
            Final = true,
            Arm = () =>
            {
                uses = UsesLeft(held);
                at = c.Center;
            },
            Passed = () => UsesLeft(held) == uses && Vector3.Distance(c.Center, at) < 2f,
            Values = () =>
                F(
                    $"uses {uses} -> {UsesLeft(held)}, body moved {Vector3.Distance(c.Center, at):0.0} m"
                ),
        };
    }

    /// <summary>J12 launch (<c>Character.AddForce</c> along the camera, Action_LaunchPlayer.cs:5-8): body speed
    /// above 3 m/s.</summary>
    static EffectCheck EffectLaunch(Character c)
    {
        float top = 0f;
        return new EffectCheck
        {
            What = "J12 launch (Action_LaunchPlayer)",
            Within = 0.5f,
            Passed = () =>
            {
                top = Mathf.Max(top, c.data.avarageVelocity.magnitude);
                return top > 3f;
            },
            Values = () => F($"top body speed {top:0.0} m/s"),
        };
    }

    /// <summary>J9 rope cannon: a new rope anchor (RopeShooter.cs:104) within 2 s; its rope is then checked by
    /// <see cref="KeepRope"/>.</summary>
    EffectCheck EffectRope()
    {
        HashSet<int> before = null;
        return new EffectCheck
        {
            What = "J9 rope cannon",
            Within = 2f,
            Arm = () => before = Ids<RopeAnchorProjectile>(),
            Passed = () =>
                before != null && (effectShot = Fresh<RopeAnchorProjectile>(before)) != null,
            Values = () => $"rope anchor spawned {effectShot != null}",
        };
    }

    /// <summary>J10 rescue hook: the wall pull (<c>RPCA_RescueWall</c>, RescueHook.cs:398) moves the body at least
    /// 2 m toward the test wall within 4 s.</summary>
    EffectCheck EffectPull(Character c, Vector3 toward)
    {
        var from = Vector3.zero;
        float best = 0f;
        warpedForProp = true;
        return new EffectCheck
        {
            What = "J10 rescue hook pull",
            Within = 4f,
            Arm = () => from = c.Center,
            Passed = () =>
            {
                best = Mathf.Max(best, Vector3.Dot(c.Center - from, toward));
                return best >= 2f;
            },
            Values = () => F($"moved {best:0.0} m toward the wall"),
        };
    }

    /// <summary>
    /// The Build row, VR only: as vr.163's build (<see cref="BuildStep"/>), generalized to any Constructable. The
    /// hand holds the item out, aims it where the game's preview stands (<c>currentPreview</c>, Constructable.cs:20,
    /// :102-114) and the item can be used, then holds the trigger through the use time. <c>FinishConstruction</c>
    /// (Constructable.cs:158-191) instantiates <c>constructedPrefab</c> at the preview and takes the item from the
    /// hand. Passes on a fresh root named after that prefab and the item gone from the hand.
    /// </summary>
    IEnumerator EffectBuild(Item item)
    {
        yield return GiveAndHold(item);
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        var held = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        var build = held.GetComponentInChildren<Constructable>(true);
        if (build == null || build.constructedPrefab == null)
        {
            Fail($"could not set up: {held.name} has no Constructable with a constructed prefab");
            yield break;
        }
        string prefab = build.constructedPrefab.name;
        yield return GripTo(left, 1f, 0.1f);
        HeadFrame(out var head, out var forward, out _);
        // Held out as a player aims, 0.45 m ahead (as vr.163).
        SetHand(left, head + forward * 0.45f + Vector3.down * 0.15f);
        yield return AimHeld(
            c,
            left,
            BuildPitches,
            AllYaws,
            () => held != null && held.CanUsePrimary() && build.currentPreview != null
        );
        if (!aimFound)
        {
            Fail(
                F(
                    $"could not set up: no ground within {build.maxConstructDistance:0.0} m that the build would take"
                )
            );
            yield break;
        }
        var before = UseRowSnapshot();
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        float useTime = GameTiming.UseSeconds(held);
        float progress = 0f;
        GameObject built = null;
        float end = Now + GameTiming.Budget(useTime, 1f);
        while (Now < end && (built = UseRowFreshNamed(before, prefab)) == null)
        {
            if (held != null)
                progress = Mathf.Max(progress, held.castProgress);
            yield return null;
        }
        Script(left).Trigger = 0f;
        Script(left).TriggerTouch = false;
        yield return Wait(0.3f);
        bool gone = held == null || HeldItem() != held;
        var note = F(
            $"{item.name}: build progress {progress:0.00} of {useTime:0.0} s, {prefab} {(built != null ? F($"built {Vector3.Distance(built.transform.position, c.Center):0.0} m from the body") : "not built")}, item left the hand {gone}"
        );
        if (built == null)
            Fail("nothing built: " + note);
        else if (!gone)
            Fail("built but the item stayed in hand: " + note);
        else
            Note(note);
    }
}
