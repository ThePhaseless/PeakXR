using System.Collections.Generic;
using HarmonyLib;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Interact.Physical;

/// <summary>
/// Per-frame entry of <see cref="ItemGesturesFeature"/> for the local VR player, run from the
/// <c>CharacterInput.Sample</c> postfix just before <c>interact.physical</c> injects its inputs, so the gesture
/// requests (<see cref="GestureRequests"/>) land in the same frame. Holds what every gesture shares: the held item's
/// kind, the holding and free hand, and the campfire list.
/// </summary>
internal static class ItemGestures
{
    /// <summary><c>Campfire.ALL_CAMPFIRES</c> (Campfire.cs:31, private static), resolved in Install.</summary>
    public static AccessTools.FieldRef<List<Campfire>> CampfireList;

    /// <summary><c>Interaction.bestCharacter</c> (internal, Interaction.cs:28): the friend the game feeds (Item.cs:984,
    /// :1050). Resolved in Install.</summary>
    public static AccessTools.FieldRef<Interaction, CharacterInteractible> BestCharacter;

    /// <summary>Pressing now would start a use that petrifies the holder to 100 (<see cref="UseDenial.UseWouldPetrify"/>)
    /// on the sampled clone pick: drives the trigger refusal, its cue, the tick and the red aim line. False while the
    /// item is mid-use, so a held trigger after a use that worked is neither refused nor cancelled.
    /// <see cref="BeforeUsing"/> checks again, fresh, at the use itself (#223).</summary>
    public static bool WouldPetrify { get; private set; }

    private static Item boundItem;

    /// <summary>Held item this frame (null when none or destroyed).</summary>
    public static Item Held { get; private set; }

    public static BugleSFX Bugle { get; private set; }
    public static Parasol Parasol { get; private set; }

    /// <summary>The held item's real-life use gesture (<see cref="ItemUse"/>).</summary>
    public static UseGesture Use { get; private set; }

    /// <summary>Applied to the body (bandage, heat pack): also where social feeding puts it on a friend.</summary>
    public static bool StatusItem => Use == UseGesture.Apply;

    /// <summary>The held item changed this frame.</summary>
    public static bool ItemChanged { get; private set; }

    public static bool HoldLeft => LocalHold.ItemInLeftHand;

    public static List<Campfire> Campfires => CampfireList?.Invoke();

    public static void Tick(Character c, CharacterInput input, bool active)
    {
        var rig = VRRig.Instance;
        if (!VRSession.Active || rig == null || c != Character.localCharacter || !active)
        {
            Bind(null);
            WouldPetrify = false;
            Skeletons.Stop();
            NearHips = null;
            FireGestures.Reset();
            LidGesture.Reset();
            RespawnStatue.Reset();
            HeldGestures.Reset();
            ParasolRunner.Instance.Reset();
            return;
        }
        var item = c.data.currentItem;
        Bind(item != null ? item : null);
        WouldPetrify =
            Held != null
            && !Held.isUsingPrimary
            && Held.CanUsePrimary()
            && UseDenial.UseWouldPetrify(c, Held, fresh: false);
        // Skeletons report from their own Update; take last frame's nearest and start a new search.
        Skelleton near = null;
        if (Use == UseGesture.Read && Held != null)
            near = Skeletons.Restart(Held.transform.position, NearSkeleton);
        else
            Skeletons.Stop();
        NearHips = near != null && near.hip != null ? near.Center().N() : null;
        var cfg = ItemGesturesConfig.Instance;
        float dt = Time.deltaTime;
        FireGestures.Tick(c, rig, cfg, dt);
        LidGesture.Tick(cfg);
        RespawnStatue.Tick(c, rig, cfg);
        // Body, face and bugle contacts are the player's dwells, in real seconds (Speedy Mode, GameUtils.cs:84).
        HeldGestures.Tick(rig, cfg, Time.unscaledDeltaTime);
        ParasolRunner.Instance.Tick(input, cfg, dt);
        CookWarning();
    }

    /// <summary>Patched before Item.CancelUsePrimary/CancelUseSecondary: a cast of the local VR player's held
    /// item that was under way and not finished is being called off. A primary the game called off because the item
    /// became unusable also says why.</summary>
    public static void BeforeCancel(Item item, bool secondary)
    {
        if (
            !VRSession.Active
            || item == null
            || item.finishedCast
            || item.castProgress <= 0f
            || !(secondary ? item.isUsingSecondary : item.isUsingPrimary)
        )
            return;
        var c = Character.localCharacter;
        if (c == null || !ReferenceEquals(item.holderCharacter, c))
            return;
        bool left = LocalHold.ItemInLeftHand;
        Affordance.Cancel(left);
        if (!secondary && !item.CanUsePrimary())
            UseDenial.Deny(c, item, left);
    }

    /// <summary>Patched before CharacterItems.DoUsing for the local VR player: the off-hand trigger the game will
    /// refuse (<see cref="UseDenial.DenySecondary"/>) and a primary press that would do nothing. Also withholds, on
    /// every route, a use that would petrify you to 100 and an off-hand feed that would petrify the feeder (#223); a
    /// use already finished is never refused after the fact.</summary>
    public static void BeforeUsing(Character c)
    {
        if (
            !VRSession.Active
            || c == null
            || !c.IsLocal
            || c.data.passedOut
            || c.data.fullyPassedOut
        )
            return;
        var item = c.data.currentItem;
        if (item == null)
            return;
        var input = c.input;
        bool left = LocalHold.ItemInLeftHand;
        PetrifyGuard(c, item, input, left);
        FeedPetrifyGuard(c, item, input, left);
        // While climbing, the off-hand trigger sets a pocketed piton (CharacterItems.cs:1019), not the held item,
        // unless a hand on the wall sets it (Tools.HandPiton).
        if (
            input.useSecondaryWasPressed
            && !item.isUsingPrimary
            && !(
                c.data.isClimbingAnything && c.data.climbingSpikeCount > 0 && !Tools.HandPiton.On(c)
            )
            && !item.CanUseSecondary()
        )
            UseDenial.DenySecondary(item, !left);
        if (input.usePrimaryWasPressed && item.CanUsePrimary())
            UseDenial.DenyEmptyPress(item, left);
        // A build aimed at nothing: Constructable.CurrentHitIsValid (Constructable.cs:136-147) accepts the empty
        // hit, the cast runs, FinishConstruction (:158-166) builds nothing and Action_Consume still eats the item.
        // Refused here instead, and the local press withheld so the item is kept.
        if (
            (input.usePrimaryWasPressed || input.usePrimaryIsPressed)
            && !item.isUsingPrimary
            && item.TryGetComponent<Constructable>(out var build)
            && build.currentPreview == null
        )
        {
            if (input.usePrimaryWasPressed)
                UseDenial.Deny(c, item, left);
            input.usePrimaryWasPressed = input.usePrimaryIsPressed = false;
        }
    }

    /// <summary>
    /// A use that would petrify the holder to 100 (#223), whatever asked for it (trigger, mouth, body press, face,
    /// <see cref="GestureRequests"/>, bindings): clears the input this <c>DoUsing</c> reads (CharacterItems.cs:197-228).
    /// Each phase checks only what it can still charge (<c>Item.finishedCast</c>, Item.cs:269), so a use that worked and
    /// left petrify near 100 is never refused after the fact. A cast whose petrifying action fires on cancel cannot be
    /// stopped without running it, so the under-way check leaves <c>OnCancelled</c> costs out.
    /// </summary>
    private static void PetrifyGuard(Character c, Item item, CharacterInput input, bool left)
    {
        if (!item.CanUsePrimary())
            return;
        if (input.usePrimaryWasPressed && UseDenial.UseWouldPetrify(c, item, fresh: true))
        {
            // Start (StartUsePrimary runs on the press edge, Item.cs:849-862): refused with the cue.
            if (!Social.SocialHands.Instance.HandOverOwnsTrigger)
                Affordance.DenyAtHand(left, DenyReason.WouldPetrify, default, item);
            input.usePrimaryWasPressed = input.usePrimaryIsPressed = false;
        }
        else if (
            item.isUsingPrimary
            && !item.finishedCast
            && UseDenial.UseWouldPetrify(
                c,
                item,
                fresh: FinishesNow(item),
                UseDenial.UsePhase.UnderWay
            )
        )
        {
            // Under way: a cost still to come (finish, held, consume) would now cross 100; called off with the cue.
            if (!Social.SocialHands.Instance.HandOverOwnsTrigger)
                Affordance.DenyAtHand(left, DenyReason.WouldPetrify, default, item);
            input.usePrimaryWasPressed = input.usePrimaryIsPressed = false;
            input.usePrimaryWasReleased = true;
        }
        else if (
            item.isUsingPrimary
            && item.finishedCast
            && input.usePrimaryIsPressed
            && UseDenial.UseWouldPetrify(c, item, fresh: false, UseDenial.UsePhase.Held)
        )
        {
            // Finished, trigger still held: only an OnHeld cost repeats (Item.cs:864-900). Stopped quietly; the use
            // asked for already happened and the release ends it as in vanilla.
            input.usePrimaryIsPressed = false;
        }
    }

    /// <summary>This frame's <c>ContinueUsePrimary</c> finishes the cast (Item.cs:874-898), same sum as the game's.
    /// Only then is the clone pick taken fresh; the frames before read its 0.1 s sample.</summary>
    private static bool FinishesNow(Item item) =>
        item.usingTimePrimary <= 0f
        || item.castProgress + 1f / item.usingTimePrimary * Time.deltaTime >= 1f;

    /// <summary>
    /// The game feeds whoever its ray picked (Item.cs:977-990, :1034-1058): outside the hand-over that is a bare
    /// off-hand trigger. A feed that would petrify the feeder to 100 waits for the hand-over's squeeze (SocialHands).
    /// StartUseSecondary runs on the level press, so a held trigger that sweeps onto a friend is checked too; a finished
    /// feed is left to the release (FeederAction ran once, StartUseSecondary is a no-op while using).
    /// </summary>
    private static void FeedPetrifyGuard(Character c, Item item, CharacterInput input, bool left)
    {
        var interaction = Interaction.instance;
        bool feedStarting =
            input.useSecondaryIsPressed && !item.isUsingSecondary && !item.isUsingPrimary;
        bool feedRunning = item.isUsingSecondary && !item.finishedCast;
        if (
            !(feedStarting || feedRunning)
            || !item.canUseOnFriend
            || Social.SocialHands.Instance.FeedReady
            || interaction == null
            || BestCharacter == null
            || !interaction.hasValidTargetCharacter
            || !UseDenial.FeedWouldPetrify(c, item, BestCharacter(interaction).character)
        )
            return;
        Affordance.DenyAtHand(!left, DenyReason.WouldPetrify, default, item);
        input.useSecondaryWasPressed = input.useSecondaryIsPressed = false;
        if (feedRunning)
            input.useSecondaryWasReleased = true;
    }

    /// <summary>Patched before Item.Interact: the game's equip cooldown (Item.cs:580) would drop this pickup
    /// silently.</summary>
    public static void BeforePickup(Item item, Character interactor)
    {
        if (
            interactor == null
            || !interactor.IsLocal
            || interactor.player == null
            || !interactor.player.HasEmptySlot(item.itemID)
            || interactor.refs.items.lastEquippedSlotTime + 0.25f <= Time.time
        )
            return;
        PickupRefused(item, DenyReason.TooSoon);
    }

    /// <summary>A pickup of <paramref name="item"/> by the local VR player that did not happen: refused at the
    /// item from the hand nearest it, which is the one that reached for it.</summary>
    public static void PickupRefused(Item item, DenyReason reason)
    {
        var rig = VRRig.Instance;
        if (!VRSession.Active || rig == null || item == null)
            return;
        var at = item.Center();
        var left = rig.Hand(true);
        var right = rig.Hand(false);
        bool useLeft =
            left != null
            && (
                right == null
                || (left.position - at).sqrMagnitude < (right.position - at).sqrMagnitude
            );
        Affordance.Deny(useLeft, at, reason, default, item);
    }

    /// <summary>The warp compass in the local player's hand found nobody to warp to and got its use back: without
    /// this the warp sound plays and nothing happens.</summary>
    public static void WarpRefunded(Item item)
    {
        if (item != null && HandAim.IsLocalHeld(item))
            Affordance.DenyAtHand(LocalHold.ItemInLeftHand, DenyReason.NeedsFriend, default, item);
    }

    private static ItemCooking cooking;
    private static int explodeAt;

    /// <summary>
    /// Danger while the held item cooks toward harm (<see cref="CookRisk"/>): the campfire hold (cook gesture or grip,
    /// Campfire.cs:312-349) is under way and finishing it would burn, wreck or blow up the item. Urgency follows the
    /// hold, so the warning speeds up as the cook nears done.
    /// </summary>
    private static void CookWarning()
    {
        var interaction = Interaction.instance;
        if (
            cooking == null
            || !cooking.canBeCooked
            || interaction == null
            || interaction.currentHeldInteractible is not Campfire
            || interaction.currentConstantInteractableTime <= 0f
        )
            return;
        if (
            Held.data == null
            || !Held.data.TryGetDataEntry<IntItemData>(DataEntryKey.CookedAmount, out var cooked)
            || !CookRisk.NextHarms(
                cooked.Value,
                cooking.wreckWhenCooked,
                explodeAt,
                !cooking.ignoreDefaultCookBehavior
            )
        )
            return;
        Affordance.Danger(
            HoldLeft,
            Held.transform.position,
            Mathf.Clamp01(interaction.constantInteractableProgress)
        );
    }

    private static void Bind(Item item)
    {
        ItemChanged = !ReferenceEquals(item, boundItem);
        Held = item;
        if (!ItemChanged)
            return;
        boundItem = item;
        Bugle = item != null ? item.GetComponent<BugleSFX>() : null;
        Parasol = item != null ? item.GetComponent<Parasol>() : null;
        Use = UseOf(item);
        cooking = item != null ? item.GetComponent<ItemCooking>() : null;
        explodeAt = 0;
        if (cooking != null)
        {
            foreach (var behaviour in cooking.additionalCookingBehaviors)
            {
                if (
                    behaviour is CookingBehavior_Explode
                    && (explodeAt == 0 || behaviour.cookedAmountToTrigger < explodeAt)
                )
                    explodeAt = behaviour.cookedAmountToTrigger;
            }
        }
    }

    /// <summary>Skeletons farther than this from the held book are ignored, metres.</summary>
    private const float NearSkeleton = 2f;

    private static Item classifiedItem;
    private static UseGesture classifiedUse;
    private static bool classifiedLethal;

    /// <summary>The use gesture of <paramref name="item"/> (Button for null), cached for the last item asked, so
    /// interact.physical can route the mouth with it every frame even when this feature does not tick.</summary>
    public static UseGesture UseOf(Item item)
    {
        if (item == null)
            return UseGesture.Button;
        if (!ReferenceEquals(item, classifiedItem))
        {
            classifiedItem = item;
            var facts = Facts(item);
            classifiedLethal = (facts.Parts & ItemParts.Lethal) != 0;
            classifiedUse = ItemUse.Classify(facts);
        }
        return classifiedUse;
    }

    /// <summary>Using <paramref name="item"/> kills whoever it is used on (<see cref="ItemParts.Lethal"/>), cached with
    /// <see cref="UseOf"/> so a per-frame caller allocates nothing. <see cref="UseOf"/> can't say it: the ritual dagger
    /// has no main use, so it is Button.</summary>
    public static bool Lethal(Item item)
    {
        if (item == null)
            return false;
        _ = UseOf(item);
        return classifiedLethal;
    }

    /// <summary><paramref name="action"/> kills whoever holds the item when it runs, a fed friend included
    /// (<c>GetFedItemRPC</c> makes them the override holder, Character.cs:1686-1713): <c>Action_Die</c> (Action_Die.cs:7)
    /// and <c>Action_SacrificeFriend</c> (Peak/Action_SacrificeFriend.cs:7 → CharacterAfflictions.cs:1365-1378).</summary>
    internal static bool KillsHolder(ItemAction action) =>
        action is Action_Die or global::Peak.Action_SacrificeFriend;

    /// <summary>Set by <see cref="ItemGesturesFeature"/>: the face gesture exists, so the trigger may be refused.</summary>
    public static bool Installed;

    /// <summary>The bare trigger must not use <paramref name="item"/>: it kills or warps you, and the eye-to-eye
    /// gesture (<see cref="HeldGestures"/>) is how it is used in VR; or it would petrify you to 100
    /// (<see cref="WouldPetrify"/>).</summary>
    public static bool TriggerRefused(Item item)
    {
        if (!Installed || !VRSession.Active || item == null)
            return false;
        if (WouldPetrify && ReferenceEquals(item, Held))
            return true;
        var use = UseOf(item);
        var cfg = ItemGesturesConfig.Instance;
        return ItemUse.Trigger(use, cfg.TriggerEats) switch
        {
            TriggerUse.Gesture => use == UseGesture.Read ? cfg.ReadAtFace : cfg.CommuneAtFace,
            // Food and drink go to the mouth, when there is a mouth route (a tracked head); an item the game will not
            // use anyway keeps the trigger, so its own refusal (UseDenial) says why.
            TriggerUse.Mouth => InteractConfig.Instance.EatAtMouth
                && VRInput.HeadTracked
                && item.CanUsePrimary(),
            _ => false,
        };
    }

    private static readonly SkeletonSearch Skeletons = new();

    /// <summary>The hips of the skeleton nearest the book hand last frame, or null (<see cref="ReadZone"/>).</summary>
    public static System.Numerics.Vector3? NearHips { get; private set; }

    /// <summary>Patched after Skelleton.Update: while a read item is held, keeps the nearest skeleton's hips.</summary>
    public static void SeeSkeleton(Skelleton skeleton) => Skeletons.See(skeleton);

    /// <summary>The held item goes to the mouth to be used (eat, drink, blow up): interact.physical's eat route.</summary>
    public static bool AtMouth(Item item) => ItemUse.AtMouth(UseOf(item));

    /// <summary>The point of the held item that must reach <paramref name="mouth"/>: a drink's opening, so a long
    /// bottle's base or side at the cheek does not drink; food and a balloon by their nearest point.</summary>
    public static Vector3 MouthContact(Item item, Transform hand, bool left, Vector3 mouth) =>
        UseOf(item) == UseGesture.Drink
            ? HeldItemPoints.Opening(item, hand, left)
            : HeldItemPoints.Nearest(item, hand, left, mouth);

    /// <summary>The game data <see cref="ItemUse.Classify"/> reads: Item.cs:39-75 (UIData), ItemUseFeedback.cs:5,
    /// and the item's action and behaviour components.</summary>
    public static ItemUseFacts Facts(Item item)
    {
        var parts = ItemParts.None;
        foreach (var action in item.GetComponents<ItemAction>())
        {
            if (
                action.OnPressed
                || action.OnHeld
                || action.OnReleased
                || action.OnCastFinished
                || action.OnConsumed
            )
                parts |= ItemParts.Acts;
            parts |= action switch
            {
                Action_Consume or Action_ConsumeAndSpawn => ItemParts.Consume,
                Action_RestoreHunger => ItemParts.Hunger,
                Action_ModifyStatus m when m.changeAmount < 0f => ItemParts.SelfCare,
                Action_ClearAllStatus or Action_ApplyAffliction or Action_AddOrRemoveThorns =>
                    ItemParts.SelfCare,
                ItemAction a when KillsHolder(a) => ItemParts.Lethal,
                Action_LightLantern or Action_LightCandle or Action_Flare => ItemParts.Light,
                Action_Balloon => ItemParts.Balloon,
                Action_WarpToBiome
                or Action_WarpToRandomPlayer
                or global::Peak.Action_WarpToShadowRealm => ItemParts.Warp,
                Action_RaycastDart
                or global::Peak.Action_Antizooka
                or global::Peak.Action_RaycastSpawnSomething => ItemParts.Shooter,
                Action_ShowBinocularOverlay => ItemParts.Binoculars,
                Action_Parasol => ItemParts.Parasol,
                Action_Passport or Action_Guidebook => ItemParts.Book,
                Action_StrangeGem => ItemParts.Gem,
                _ => ItemParts.None,
            };
        }
        if (item.GetComponent<Constructable>() != null)
            parts |= ItemParts.Construct;
        if (
            item.GetComponent<RopeShooter>() != null
            || item.GetComponent<VineShooter>() != null
            || item.GetComponent<RescueHook>() != null
        )
            parts |= ItemParts.Shooter;
        if (item.GetComponent<RopeSpool>() != null)
            parts |= ItemParts.Spool;
        if (item.GetComponent<BugleSFX>() != null)
            parts |= ItemParts.Bugle;
        if (item.GetComponent<Parasol>() != null)
            parts |= ItemParts.Parasol;
        if (item is Guidebook)
            parts |= ItemParts.Book;
        if (item.GetComponent<global::Peak.AmuletBase>() != null)
            parts |= ItemParts.Gem;
        var feedback = item.GetComponent<ItemUseFeedback>();
        return new ItemUseFacts(
            item.UIData != null && item.UIData.hasMainInteract,
            item.UIData?.mainInteractPrompt,
            feedback != null ? feedback.useAnimation : null,
            parts
        );
    }

    /// <summary>The nearest campfire whose <see cref="FireBase"/> is within <paramref name="range"/>, or null; with
    /// <paramref name="unlitOnly"/>, the nearest one still unlit (<c>FireState.Off</c>), so a lit or spent fire
    /// nearby cannot hide it.</summary>
    public static Campfire NearestCampfire(
        Vector3 point,
        float range,
        bool litOnly,
        bool unlitOnly = false
    )
    {
        var all = Campfires;
        if (all == null)
            return null;
        Campfire best = null;
        float bestSq = range * range;
        for (int i = 0; i < all.Count; i++)
        {
            var fire = all[i];
            if (
                fire == null
                || (litOnly && !fire.Lit)
                || (unlitOnly && fire.state != Campfire.FireState.Off)
            )
                continue;
            float d = (FireBase(fire) - point).sqrMagnitude;
            if (d < bestSq)
            {
                bestSq = d;
                best = fire;
            }
        }
        return best;
    }

    /// <summary>Where the flames start: the fire particle system (Campfire.cs:51), else the campfire's root.</summary>
    public static Vector3 FireBase(Campfire fire) =>
        fire.fireParticles != null
            ? fire.fireParticles.transform.position
            : fire.transform.position;

    /// <summary>World pose of the holding hand's grip, or null when untracked.</summary>
    public static Transform HoldingHand(VRRig rig) =>
        VRInput.Hand(HoldLeft).Tracked ? rig.Hand(HoldLeft) : null;
}
