using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Interact;

/// <summary>
/// A trigger press on a held item the game will not use (<c>Item.CanUsePrimary</c>, Item.cs:797-817:
/// <c>overrideUsability</c>, no main interact, <c>ItemUses</c> at 0). The flat game greys its prompt; in VR the
/// trigger just clicks. Says why, and for the shooters, which write <c>overrideUsability</c> from
/// <c>WillAttach</c> every frame (RopeShooter.cs:69, :122-138; VineShooter.cs:33, :71-92), which of their rules
/// failed and where an accepted aim would point.
/// </summary>
internal static class UseDenial
{
    /// <summary>Just inside the vine shooter's elevation window (VineShooter.cs:83-90: refused above 0.5 and below
    /// -0.7 of Dot(up, aim)).</summary>
    private const float VineMaxUp = 0.45f;
    private const float VineMinUp = -0.65f;

    public static void Deny(Character c, Item item, bool left)
    {
        var reason = Why(c, item, out var hint);
        Affordance.DenyAtHand(left, reason, hint);
    }

    /// <summary>A held rope spool's press that cannot tie off: <c>RopeTier.Update</c> (RopeTier.cs:97-111) only takes
    /// terrain its aim meets within <c>maxAnchorGhostDistance</c> that lies within <c>maxAnchorDistance</c> of the
    /// body, and otherwise holding the trigger does nothing at all. For terrain too far from the body, says how much
    /// closer.</summary>
    public static bool SpoolRefused(Character c, Item item, out DenyHint hint)
    {
        hint = default;
        if (
            !item.TryGetComponent<RopeTier>(out var tier)
            || !HandAim.TryHeld(out var origin, out var rotation)
        )
            return false;
        var dir = rotation * Vector3.forward;
        if (
            !Physics.Raycast(
                origin,
                dir,
                out var hit,
                tier.maxAnchorGhostDistance,
                HelperFunctions.GetMask(HelperFunctions.LayerType.TerrainMap),
                QueryTriggerInteraction.Ignore
            )
        )
            return true;
        if (Vector3.Distance(hit.point, c.Center) < tier.maxAnchorDistance)
            return false;
        hint = DenyHint.Range(c.Center, hit.point, tier.maxAnchorDistance);
        return true;
    }

    /// <summary>The reason and, for an aim the vine shooter refuses, the aim it would take. Also read every frame by the
    /// aim line while it is red.</summary>
    public static DenyReason Why(Character c, Item item, out DenyHint hint)
    {
        hint = default;
        if (c.data.petrifyAmount >= 100 && item.TryGetComponent<global::Peak.AmuletBase>(out _))
            return DenyReason.Petrified;
        bool rope = item.TryGetComponent<RopeShooter>(out var ropeShooter);
        bool vine = !rope && item.TryGetComponent<VineShooter>(out _);
        if ((rope || vine) && !c.data.isGrounded)
            return DenyReason.NeedsGround;
        if (rope && !ropeShooter.HasAmmo)
            return DenyReason.UsedUp;
        if (UsedUp(item))
            return DenyReason.UsedUp;
        if (!(rope || vine))
            return Other(item, out hint);
        if (!HandAim.TryHeld(out var origin, out var rotation))
            return DenyReason.CantUse;
        var dir = rotation * Vector3.forward;
        float max = rope ? ropeShooter.maxLength : item.GetComponent<VineShooter>().maxLength;
        if (
            !Physics.Raycast(
                origin,
                dir,
                out var hit,
                max,
                HelperFunctions.GetMask(HelperFunctions.LayerType.TerrainMap)
            )
        )
            return DenyReason.NoWall;
        if (!vine)
            return DenyReason.CantUse;
        float up = Vector3.Dot(Vector3.up, (hit.point - origin).normalized);
        if (up <= 0.5f && up >= -0.7f)
            return DenyReason.CantUse;
        // An aim the window accepts, same heading: the ring goes where that aim would attach, and only if it would
        // (terrain within range, still inside the window measured to the new hit).
        var ok = DenyRange.ClampElevation(dir.N(), VineMinUp, VineMaxUp).U();
        if (
            Physics.Raycast(
                origin,
                ok,
                out var okHit,
                max,
                HelperFunctions.GetMask(HelperFunctions.LayerType.TerrainMap)
            )
        )
        {
            float okUp = Vector3.Dot(Vector3.up, (okHit.point - origin).normalized);
            if (okUp <= 0.5f && okUp >= -0.7f)
                hint = DenyHint.At(okHit.point);
        }
        // R20: aimed too high (up past the window) asks to point lower; too low asks to point higher.
        return up > 0.5f ? DenyReason.AimLower : DenyReason.AimHigher;
    }

    /// <summary>No use is left in it: its count of uses, or a rope gun's own (RopeShooter.cs:31-44). Allocation-free, and
    /// TryGetDataEntry, not GetData: that registers a missing entry (Item.cs:1223-1239).</summary>
    public static bool UsedUp(Item item) =>
        item.data != null
        && (
            (
                item.data.TryGetDataEntry<OptionableIntItemData>(
                    DataEntryKey.ItemUses,
                    out var uses
                )
                && uses.HasData
                && uses.Value == 0
            )
            || (
                item.data.TryGetDataEntry<IntItemData>(DataEntryKey.PetterItemUses, out var ammo)
                && ammo.Value <= 0
            )
        );

    /// <summary>The reason for the items that are neither shooters nor used up: wrecked food, an effigy with nobody
    /// down, a build spot the game refuses, a claw with nothing in reach.</summary>
    private static DenyReason Other(Item item, out DenyHint hint)
    {
        hint = default;
        // ItemCooking.Wreck (ItemCooking.cs:195-210) strips the actions and blocks use.
        if (
            item.TryGetComponent<ItemCooking>(out var cooking)
            && cooking.wreckWhenCooked
            && item.data != null
            && item.data.TryGetDataEntry<IntItemData>(DataEntryKey.CookedAmount, out var cooked)
            && cooked.Value > 0
        )
            return DenyReason.Spoiled;
        // ScoutEffigy.Update (ScoutEffigy.cs:8-19): unusable while nobody is dead or passed out.
        if (item.TryGetComponent<ScoutEffigy>(out _) && !Character.PlayerIsDeadOrDown())
            return DenyReason.NotInTrouble;
        if (item.TryGetComponent<Constructable>(out var build))
            return BuildRefusal(build, out hint);
        // RescueHook.Update (RescueHook.cs:108-116): usable only with a hit within range.
        if (item.TryGetComponent<RescueHook>(out _))
            return DenyReason.OutOfReach;
        if (item.TryGetComponent<global::Peak.Action_CloneSelectedItem>(out var clone))
            return CloneRefused(item, clone, out _) ? DenyReason.CantClone : DenyReason.CantUse;
        return DenyReason.CantUse;
    }

    /// <summary>Which of <c>Constructable.CurrentHitIsValid</c> (Constructable.cs:136-147) and the preview's
    /// <c>CollisionValid</c> (ConstructablePreview.cs:38-48) failed, measured along the hand aim as interact.aim
    /// makes the game measure it.</summary>
    private static DenyReason BuildRefusal(Constructable build, out DenyHint hint)
    {
        hint = default;
        if (!HandAim.TryHeld(out var origin, out var rotation))
            return DenyReason.OutOfReach;
        var dir = rotation * Vector3.forward;
        if (
            !Physics.Raycast(
                origin,
                dir,
                out var hit,
                build.maxConstructDistance,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            )
        )
        {
            hint = DenyHint.At(origin + dir * build.maxConstructDistance);
            return DenyReason.OutOfReach;
        }
        if (
            build.maxConstructVerticalAngle > 0f
            && Vector3.Angle(Vector3.up, hit.normal) > build.maxConstructVerticalAngle
        )
            return DenyReason.TooSteep;
        return DenyReason.Blocked;
    }

    private static Aim.AimFeature aimFeature;

    /// <summary>The game's clone pick aims from the hand only while <c>AimPatches.CloneFire</c> is in and on
    /// (AimPatches.cs:27, :377-388): interact.aim active, VR, <c>Interaction.Aim.HandAim</c>. Otherwise it aims
    /// from the head, and so must every pick that predicts it.</summary>
    public static bool CloneFromHand
    {
        get
        {
            aimFeature ??= Framework.FeatureManager.Get<Aim.AimFeature>();
            return aimFeature is { State: Framework.FeatureState.Active }
                && VRSession.Active
                && Aim.AimConfig.Instance.AimFromHand;
        }
    }

    /// <summary>The clone amulet's own pick (Peak/Action_CloneSelectedItem.cs:28-37), aimed as the game's will be
    /// (<see cref="CloneFromHand"/>): refused when it finds no item or one tagged ScoutAmulet or NonCloneable, which
    /// the game wastes silently.</summary>
    public static bool CloneRefused(
        Item held,
        global::Peak.Action_CloneSelectedItem clone,
        out Item target
    )
    {
        target = null;
        var interaction = Interaction.instance;
        if (interaction == null)
            return true;
        var swap = CloneFromHand ? HandAim.BeginHeld(held) : default;
        try
        {
            interaction.DoInteractableRaycasts(out var result, clone.range);
            target = result as Item;
        }
        finally
        {
            CameraSwap.Restore(null, swap);
        }
        return target == null
            || target.itemTags.HasFlag(Item.ItemTags.ScoutAmulet)
            || target.itemTags.HasFlag(Item.ItemTags.NonCloneable);
    }

    private static Item pickItem;
    private static float pickAt;
    private static bool pickRefused;
    private static Item pickTarget;

    /// <summary>The clone pick (<see cref="CloneRefused"/>) runs the game's interact casts and a camera swap, so it is
    /// sampled every 0.1 s per held item and shared by the aim line and the petrify cost; <paramref name="fresh"/>
    /// forces it now (the moment of a use).</summary>
    public static bool ClonePick(
        Item held,
        global::Peak.Action_CloneSelectedItem clone,
        bool fresh,
        out Item target
    )
    {
        if (fresh || !ReferenceEquals(held, pickItem) || Time.unscaledTime >= pickAt)
        {
            pickItem = held;
            pickAt = Time.unscaledTime + 0.1f;
            pickRefused = CloneRefused(held, clone, out pickTarget);
        }
        target = pickTarget;
        return pickRefused;
    }

    private static Item costItem;
    private static ItemAction[] costActions = System.Array.Empty<ItemAction>();
    private static bool costAny;

    /// <summary>Caches the item's actions once per item, so the per-frame cost reads allocate nothing.</summary>
    private static void BindCost(Item item)
    {
        if (ReferenceEquals(item, costItem))
            return;
        costItem = item;
        costActions = item.GetComponents<ItemAction>();
        costAny = false;
        foreach (var a in costActions)
        {
            if (
                a
                    is global::Peak.Action_SuperJumpAmulet
                        or global::Peak.Action_CloneSelectedItem
                        or global::Peak.Action_HealingGem
                || (
                    a is Action_ModifyStatus m
                    && m.statusType == CharacterAfflictions.STATUSTYPE.Petrify
                    && m.changeAmount > 0f
                )
            )
            {
                costAny = true;
                break;
            }
        }
    }

    /// <summary>How far the holder's primary use has gone, which decides the costs it can still charge.</summary>
    public enum UsePhase
    {
        /// <summary>Not started: every event <c>ItemAction.Subscribe</c> wires to the primary use
        /// (ItemAction.cs:31-77); <c>OnReleased</c> is never subscribed.</summary>
        Start,

        /// <summary>Cast running: the <c>OnPressed</c> cost is paid and an <c>OnCancelled</c> one cannot be avoided,
        /// since cancelling runs it (Item.cs:918-922). Still to come: at the finish (Item.cs:902-916), held
        /// (Item.cs:864-900), or on consume.</summary>
        UnderWay,

        /// <summary>Cast finished, trigger still held: only <c>OnHeld</c> runs again (Item.cs:864-900);
        /// <c>FinishCastPrimary</c> and its consume do not.</summary>
        Held,
    }

    private static bool Charges(ItemAction a, UsePhase phase) =>
        phase switch
        {
            UsePhase.Start => a.OnPressed
                || a.OnHeld
                || a.OnCastFinished
                || a.OnCancelled
                || a.OnConsumed,
            UsePhase.UnderWay => a.OnCastFinished || a.OnHeld || a.OnConsumed,
            _ => a.OnHeld,
        };

    /// <summary>
    /// The petrify the holder's own primary use of <paramref name="item"/> adds, read from its actions: the superjump
    /// amulet's <c>petrifyPerUse</c> (Peak/Action_SuperJumpAmulet.cs:7-15), the healing gem's self-feed
    /// (Peak/Action_HealingGem.cs:20-39), the clone amulet on its pick
    /// (Peak/Action_CloneSelectedItem.cs:28-40) and a petrifying <c>Action_ModifyStatus</c>
    /// (Action_ModifyStatus.cs:13-16, :41-44). Only the costs <paramref name="phase"/> can still charge
    /// (<see cref="UsePhase"/>). Secondary self-use actions (<c>OnSecondary*</c>) are not counted.
    /// </summary>
    public static int UseCost(Character c, Item item, bool fresh, UsePhase phase = UsePhase.Start)
    {
        BindCost(item);
        if (!costAny)
            return 0;
        int sum = 0;
        for (int i = 0; i < costActions.Length; i++)
        {
            var a = costActions[i];
            if (a == null || !Charges(a, phase))
                continue;
            sum += a switch
            {
                global::Peak.Action_SuperJumpAmulet j => PetrifyCost.FromStatus(j.petrifyPerUse),
                global::Peak.Action_HealingGem g => GemCost(g, c),
                global::Peak.Action_CloneSelectedItem k => CloneCost(item, k, fresh),
                Action_ModifyStatus m
                    when m.statusType == CharacterAfflictions.STATUSTYPE.Petrify
                        && m.changeAmount > 0f
                        && (!m.ifSkeleton || c.data.isSkeleton) => PetrifyCost.FromStatus(
                    m.changeAmount
                ),
                _ => 0,
            };
        }
        return sum;
    }

    private static int CloneCost(Item item, global::Peak.Action_CloneSelectedItem k, bool fresh)
    {
        bool refused = ClonePick(item, k, fresh, out var t);
        return PetrifyCost.Clone(
            !refused,
            !refused && t != null && t.itemTags.HasFlag(Item.ItemTags.Mystical),
            k.petrify,
            k.petrifyMystical
        );
    }

    /// <summary>The healing gem's petrify to its feeder for healing <paramref name="fed"/>
    /// (<c>FeederAction</c>, Peak/Action_HealingGem.cs:34-39; <c>GetTotalPotentialHeal</c>,
    /// Peak.Afflictions/Affliction_HealAll.cs:39).</summary>
    private static int GemCost(global::Peak.Action_HealingGem g, Character fed) =>
        PetrifyCost.HealingGem(
            g.healingAffliction == null
                ? 0f
                : global::Peak.Afflictions.Affliction_HealAll.GetTotalPotentialHeal(
                    fed,
                    g.healingAffliction.maxHealing
                ),
            g.healingToPetrifyRatio,
            g.minPetrify,
            g.maxPetrify
        );

    /// <summary>The petrify feeding <paramref name="item"/> to <paramref name="friend"/> adds to the feeder: the healing
    /// gem's, whatever its flags, since <c>FinishCastSecondary</c> calls <c>FeederAction</c> (Item.cs:1051-1054).</summary>
    public static int FeedCost(Item item, Character friend)
    {
        BindCost(item);
        if (!costAny)
            return 0;
        for (int i = 0; i < costActions.Length; i++)
            if (costActions[i] is global::Peak.Action_HealingGem gem)
                return GemCost(gem, friend);
        return 0;
    }

    /// <summary>The holder's own primary use would take their petrify from below 100 to 100 (#223).</summary>
    public static bool UseWouldPetrify(
        Character c,
        Item item,
        bool fresh,
        UsePhase phase = UsePhase.Start
    ) => PetrifyCost.Kills(c.data.petrifyAmount, UseCost(c, item, fresh, phase));

    /// <summary>Feeding <paramref name="item"/> to <paramref name="friend"/> would take the feeder's petrify to 100.</summary>
    public static bool FeedWouldPetrify(Character feeder, Item item, Character friend) =>
        friend != null && PetrifyCost.Kills(feeder.data.petrifyAmount, FeedCost(item, friend));

    /// <summary>
    /// An off-hand trigger the game will not act on (<c>Item.CanUseSecondary</c>, Item.cs:819-845): a feed with no
    /// friend in front, or uses run out. Items with no secondary use at all stay silent, since the off-hand trigger
    /// on them never meant anything.
    /// </summary>
    public static void DenySecondary(Item item, bool left)
    {
        if (!item.UIData.hasSecondInteract && !item.canUseOnFriend)
            return;
        var reason =
            UsedUp(item) ? DenyReason.UsedUp
            : item.canUseOnFriend && item.mustUseOnFriend ? DenyReason.NeedsFriend
            : DenyReason.CantUse;
        Affordance.DenyAtHand(left, reason, default, item);
    }

    /// <summary>A press the game accepts but that does nothing: a Bugle of Friendship below its toot cost
    /// (MagicBugle.cs:88-105). True when it was cued.</summary>
    public static bool DenyEmptyPress(Item item, bool left)
    {
        if (
            !item.TryGetComponent<MagicBugle>(out var bugle)
            || bugle.currentFuel >= bugle.initialTootCost
        )
            return false;
        Affordance.DenyAtHand(left, DenyReason.UsedUp, default, item);
        return true;
    }
}
