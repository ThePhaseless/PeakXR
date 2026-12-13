using System;
using System.Collections;
using System.Collections.Generic;
using Peak;
using PeakXR.Interact.Physical;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zorro.Core;

namespace PeakXR.Sandbox;

/// <summary>
/// use.(name) rows for the items no other step uses by hand (#214). Each row is sorted at run time by the
/// components its prefab carries (prefab component sets are not in the decomp), then runs one shape: an effect
/// used the player's way, a build, a throw, a glide, a worn pack or a rocket. Every shape but Effect drives the
/// scripted hands, so a flat run lists only Effect rows.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Exact item names, one row each; ScoutsHonor stays so its biome-warp gap shows as a SKIP
    /// with the item in the shot.</summary>
    static readonly string[] HandUseItems =
    {
        "Dynamite",
        "Jetpack",
        "Rocketpack",
        "Glider",
        "ScoutCannonItem",
        "Scorpion",
        "Sunscreen",
        "Cure-All",
        "AloeVera",
        "FortifiedMilk",
        "HealingPuffShroom",
        "Marshmallow",
        "Mandrake",
        "BounceShroom",
        "CloudFungus",
        "Candle",
        "Lantern_Faerie",
        "RescueHook_Infinite",
        "RopeShooterAnti",
        "Strange Gem",
        "Amulet_SuperJump",
        "ScoutsHonor",
        "PandorasBox",
        "AncientIdol",
        "Megaphone",
        "ClimbingChalk",
        "Warp Compass",
        "PortableStovetopItem",
        "Snowball",
        "Frisbee",
        "MagicBean",
        "Fannypack",
    };

    /// <summary>Items with an action that stays off until a cook enables it (<c>CookingBehavior_EnableScripts</c>,
    /// CookingBehavior_EnableScripts.cs:9-19), per the prefab sweep (#280): one use.(name)-cooked Effect row each,
    /// after the plain rows.</summary>
    static readonly string[] CookedUseItems =
    {
        "Mandrake",
        "Energy Drink",
        "Sports Drink",
        "Lollipop",
        "MedicinalRoot",
    };

    /// <summary>How a row uses its item; the first match in <see cref="UseRowShapeOf"/> wins.</summary>
    enum UseRowShape
    {
        Effect,
        Build,
        Thrown,
        Glide,
        WornPack,
        Rocket,

        /// <summary>Never used: its use warps to another biome and would end the run. Held for its shot only.</summary>
        HeldOnly,
    }

    // Shared with the row files ItemEffects, ThrownUses and WornUses.

    /// <summary>A row put a pack on the back; the teardown takes it off.</summary>
    internal bool useRowWore;

    /// <summary>A row picked its item up from the ground by hand (<see cref="UseRowGrabFromGround"/>).</summary>
    internal bool useRowGrabbed;

    /// <summary>Exact names another step already uses: the use.* category items and the segment loop's warp item.</summary>
    HashSet<string> useRowCovered;

    readonly List<GameObject> useRowRoots = new();

    /// <summary>The row's shape from the prefab's components. Glider, Frisbee and CloudFungus are MonoBehaviours
    /// that may sit on a child (Glider.cs:6, Frisbee.cs:5, CloudFungus.cs:5), so every lookup takes children.</summary>
    static UseRowShape UseRowShapeOf(Item item)
    {
        var pack = item.GetComponentInChildren<Backpack>(true);
        if (pack != null)
        {
            if (pack.backpackType == BackpackSlot.BackpackType.Rocketpack)
                return UseRowShape.Rocket;
            if (
                pack.backpackType
                is BackpackSlot.BackpackType.Fannypack
                    or BackpackSlot.BackpackType.Jetpack
            )
                return UseRowShape.WornPack;
        }
        if (item.GetComponentInChildren<Glider>(true) != null)
            return UseRowShape.Glide;
        var build = item.GetComponentInChildren<Constructable>(true);
        if (build != null && build is not ScoutEffigy)
            return UseRowShape.Build;
        if (
            item.GetComponentInChildren<Dynamite>(true) != null
            || item.GetComponentInChildren<Snowball>(true) != null
            || item.GetComponentInChildren<Frisbee>(true) != null
            || item.GetComponentInChildren<MagicBean>(true) != null
            || item.GetComponentInChildren<CloudFungus>(true) != null
        )
            return UseRowShape.Thrown;
        // A breaker with no use of its own is thrown, whatever its prompt says (HealingPuffShroom, BounceShroom: no
        // ItemAction fires, so a trigger starts nothing).
        var breakable = item.GetComponentInChildren<Breakable>(true);
        if (
            breakable != null
            && breakable.breakOnCollision
            && (!item.UIData.hasMainInteract || !UseRowFires(item))
        )
            return UseRowShape.Thrown;
        // The shelf shrooms break through their own script, not Breakable (ShelfShroom.cs:26-48).
        var shelf = item.GetComponentInChildren<ShelfShroom>(true);
        if (shelf != null && shelf.breakOnCollision && !UseRowFires(item))
            return UseRowShape.Thrown;
        return UseRowShape.Effect;
    }

    /// <summary>Any <c>ItemAction</c> on the item runs on a use (<see cref="EffectFires"/>).</summary>
    static bool UseRowFires(Item item)
    {
        foreach (var action in item.GetComponentsInChildren<ItemAction>(true))
        {
            if (EffectFires(action))
                return true;
        }
        return false;
    }

    /// <summary>Every shape but Effect and HeldOnly drives the scripted hands.</summary>
    static bool UseRowVROnly(UseRowShape s) =>
        s is not (UseRowShape.Effect or UseRowShape.HeldOnly);

    /// <summary>The item named exactly <paramref name="name"/>: a row never falls back to a part match, which picks
    /// a different item (FindItem's "Compass" once hit "Cheat Compass").</summary>
    static Item UseRowFind(string name)
    {
        foreach (var item in SandboxActions.Items)
        {
            if (string.Equals(item.name, name, StringComparison.OrdinalIgnoreCase))
                return item;
        }
        return null;
    }

    /// <summary>One use.(name) row per <see cref="HandUseItems"/> entry, then the snowball and guidebook hand steps.</summary>
    IEnumerator ItemHandUses()
    {
        var me = Character.localCharacter;
        if (me == null)
            yield break;
        var home = me.Center;
        useRowCovered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var fragment in UseItems)
        {
            var used = FindItem(SandboxActions.Items, fragment);
            if (used != null)
                useRowCovered.Add(used.name);
        }
        var warp = WarpCompass(out _);
        if (warp != null)
            useRowCovered.Add(warp.name);
        foreach (var itemName in HandUseItems)
        {
            var id = "use." + itemName;
            if (Filtered(id))
                continue;
            var item = UseRowFind(itemName);
            if (item == null)
            {
                yield return Run(id, 5f, MissingItem(itemName));
                continue;
            }
            // The id belongs to the other step: a Skip here would mark it run and could end a filtered run first.
            if (useRowCovered.Contains(item.name))
            {
                Plugin.Log.LogInfo($"[selftest] {id}: covered by another use step");
                continue;
            }
            // Action_WarpToShadowRealm derives from it too.
            var biomeWarp = item.GetComponentInChildren<Action_WarpToBiome>(true);
            if (biomeWarp == null && ItemGestures.Lethal(item))
            {
                Skip(id, "lethal item in the row list");
                continue;
            }
            var shape = biomeWarp != null ? UseRowShape.HeldOnly : UseRowShapeOf(item);
            // A flat run lists no VR step, unless the filter names it (VRStepRuns).
            if (UseRowVROnly(shape) && !VRRun)
            {
                if (filter != null)
                    Skip(id, FlatSkip);
                continue;
            }
            float budget = UseRowBudget(item, shape);
            // Isolated takes these too, but a row whose setup fails or skips never reaches it, and the teardown's
            // ClearLeftovers would then sweep against an older step's snapshot.
            aoeBefore = Ids<AOE>();
            fieldsBefore = Ids<GhostBallExplosionField>();
            linesBefore = LineIds();
            SnapshotItems();
            if (VRRun)
                yield return HandStep(id, budget, Isolated(UseRowBody(item, shape)));
            else
                yield return Run(id, budget, Isolated(UseRowBody(item, shape)));
            yield return UseRowTeardown(home, id);
        }
        // The cooked rows (#280): the Effect shape always, as the cooked item is used (a raw one may sort as Thrown).
        foreach (var itemName in CookedUseItems)
        {
            var id = "use." + itemName + "-cooked";
            if (Filtered(id))
                continue;
            var item = UseRowFind(itemName);
            if (item == null)
            {
                yield return Run(id, 5f, MissingItem(itemName));
                continue;
            }
            // The cooks (up to CookTries, 0.3 s each) on top of the Effect row's own budget.
            float budget = UseRowBudget(item, UseRowShape.Effect) + 2f;
            aoeBefore = Ids<AOE>();
            fieldsBefore = Ids<GhostBallExplosionField>();
            linesBefore = LineIds();
            SnapshotItems();
            if (VRRun)
                yield return HandStep(
                    id,
                    budget,
                    Isolated(UseRowBody(item, UseRowShape.Effect, cook: true))
                );
            else
                yield return Run(
                    id,
                    budget,
                    Isolated(UseRowBody(item, UseRowShape.Effect, cook: true))
                );
            yield return UseRowTeardown(home, id);
        }
        // #250's diagnostics for the worn Rocketpack: VR only, a PASS with what they saw.
        if (!Filtered("vr.627-rocket-weld-diag"))
        {
            if (!VRRun)
            {
                if (filter != null)
                    Skip("vr.627-rocket-weld-diag", FlatSkip);
            }
            else
            {
                linesBefore = LineIds();
                SnapshotItems();
                yield return HandStep(
                    "vr.627-rocket-weld-diag",
                    150f,
                    Isolated(RocketWeldDiag(UseRowFind("Rocketpack")))
                );
                yield return UseRowTeardown(home, "vr.627-rocket-weld-diag");
            }
        }
        // #250: two worn flights, hands at the sides and the torch hand far out, must start and fly alike. VR only.
        if (!Filtered("vr.630-rocket-flight-hands"))
        {
            if (!VRRun)
            {
                if (filter != null)
                    Skip("vr.630-rocket-flight-hands", FlatSkip);
            }
            else
            {
                linesBefore = LineIds();
                SnapshotItems();
                yield return HandStep(
                    "vr.630-rocket-flight-hands",
                    120f,
                    Isolated(RocketFlightHands(UseRowFind("Rocketpack")))
                );
                yield return UseRowTeardown(home, "vr.630-rocket-flight-hands");
            }
        }
        // #250: the flat player's worn flight with a torch in hand, the baseline vr.630's flights are read against. Flat only.
        if (!VRSession.Active && !Filtered("vr.631-rocket-flight-flat"))
        {
            linesBefore = LineIds();
            SnapshotItems();
            yield return Run(
                "vr.631-rocket-flight-flat",
                120f,
                Isolated(RocketFlightFlat(UseRowFind("Rocketpack")))
            );
            yield return UseRowTeardown(home, "vr.631-rocket-flight-flat");
        }
        // Restoring: the step lays a level pad under the ball, which must go after it.
        yield return Restoring("vr.581-snowball-too-heavy", 30f, SnowTooHeavyStep());
        yield return HandStep("vr.587-guidebook-at-hand", 30f, HandCheckGuidebookStep());
    }

    IEnumerator UseRowBody(Item item, UseRowShape shape, bool cook = false)
    {
        yield return shape switch
        {
            UseRowShape.Effect when cook => EffectUse(item, cook: true),
            UseRowShape.Build => EffectBuild(item),
            UseRowShape.Thrown => ThrownUse(item),
            UseRowShape.Glide => WornGlide(item),
            UseRowShape.WornPack => WornPack(item),
            UseRowShape.Rocket => WornRocket(item),
            UseRowShape.HeldOnly => HeldForShot(item),
            _ => EffectUse(item),
        };
        // Said in the row: an action that is off until a cook (EffectFires) can move an item from Effect to Thrown.
        string row = cook ? $"{shape} row, cooked" : $"{shape} row";
        if (!stepOk)
            failNote = $"{row}: {failNote}";
        else if (stepSkip != null)
            stepSkip = $"{row}: {stepSkip}";
        else
            stepNote = stepNote == null ? row : $"{row}: {stepNote}";
    }

    /// <summary>A biome-warp item in the hand, so the skipped row's shots show what was skipped (#340).</summary>
    IEnumerator HeldForShot(Item item)
    {
        yield return DropHeld();
        yield return GiveAndHold(item);
        if (!stepOk)
            yield break;
        yield return Wait(0.5f);
        if (HeldItem() == null)
        {
            Fail($"could not set up: the given {item.name} left the hand before its shot");
            yield break;
        }
        yield return ShotAt("use-" + item.name + "-held", HeldItem().Center());
        stepSkip =
            $"warps to {item.GetComponentInChildren<Action_WarpToBiome>(true).segmentToWarpTo}: would end the run; no step yet, held for its shot only";
    }

    /// <summary>The row's timeout: its shape's scripted setup (HandSetup's settle included, up to about 6 s) plus
    /// the game's own times for the item.</summary>
    static float UseRowBudget(Item item, UseRowShape shape)
    {
        float use = GameTiming.Budget(GameTiming.UseSeconds(item));
        switch (shape)
        {
            case UseRowShape.Build:
                return 35f + use;
            case UseRowShape.Thrown:
                var dynamite = item.GetComponentInChildren<Dynamite>(true);
                var bean = item.GetComponentInChildren<MagicBean>(true);
                return 35f
                    + (dynamite != null ? dynamite.startingFuseTime : 0f)
                    + (bean != null ? bean.timeToPlant : 0f);
            case UseRowShape.Glide:
                return 50f;
            case UseRowShape.WornPack:
                return 55f;
            case UseRowShape.Rocket:
                // The worn fuse's reach waits up to 2 x WornWeldWait for the weld (#235) and its passes about 1 s.
                return 80f + 2f * WornWeldWait + 2f;
            default:
                bool aims =
                    item.GetComponentInChildren<RopeShooter>(true) != null
                    || item.GetComponentInChildren<RescueHook>(true) != null;
                // A trigger-refused item is held at the face for a full cast (as WarpUse budgets it).
                return 20f
                    + use
                    + (aims ? 10f : 0f)
                    + (
                        ItemGestures.TriggerRefused(item)
                            ? GameTiming.Budget(GameTiming.UseSeconds(item), 1.5f)
                            : 0f
                    );
        }
    }

    /// <summary>After each row, outside its guarded run, so a pass, fail, throw or timeout all end the same way: the
    /// player back home, alive, cleared and in god mode, with nothing the row made left in the world.</summary>
    IEnumerator UseRowTeardown(Vector3 home, string row)
    {
        SelfTestInputPatch.HoldPrimary = false;
        SelfTestInputPatch.BlockUse = false;
        Interact.Binoculars.BinocularsConfig.ForceHold = false;
        // A row's setting changes (OnRestore), as Restoring undoes them for other steps.
        var restore = bodyRestore;
        bodyRestore = null;
        Safe("use.restore", () => restore?.Invoke());
        if (useRowWore)
        {
            // Player.EmptySlot(3) takes the worn pack off (Player.cs:215), as hands.unwear does.
            Safe(
                "use.unwear",
                () =>
                {
                    var p =
                        Character.localCharacter != null ? Character.localCharacter.player : null;
                    if (p != null && !p.backpackSlot.IsEmpty())
                        p.EmptySlot(Optionable<byte>.Some(3));
                }
            );
        }
        yield return WarpBack();
        Safe("use.despawn", Despawn);
        Safe("use.lines", () => ClearFreshLines(row));
        Safe("use.leftovers", ClearLeftovers);
        yield return ReviveIfDead(home);
        var c = Character.localCharacter;
        if (c != null)
            SandboxActions.ClearAll(c);
        SandboxActions.SetGodMode(true);
        // The row may have held the solo end game while god mode was off (UseRowGodOff); it is revived by now.
        SelfTestEndGamePatch.Hold = false;
        useRowWore = false;
        useRowGrabbed = false;
    }

    /// <summary>Turns god mode off for a judge that needs statuses or afflictions, and holds the solo end game
    /// (Character.CheckEndGame, Character.cs:878-895) so a death waits for the row teardown's revive.</summary>
    internal static void UseRowGodOff()
    {
        SandboxActions.SetGodMode(false);
        SelfTestEndGamePatch.Hold = true;
    }

    /// <summary>Instance ids of every root object in the loaded scenes, taken before a use for
    /// <see cref="UseRowFreshNamed"/>. Not for a per-frame hot path.</summary>
    internal HashSet<int> UseRowSnapshot()
    {
        var ids = new HashSet<int>();
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (!scene.isLoaded)
                continue;
            scene.GetRootGameObjects(useRowRoots);
            foreach (var root in useRowRoots)
                ids.Add(root.GetInstanceID());
        }
        return ids;
    }

    /// <summary>A root object not in <paramref name="before"/> whose name starts with <paramref name="prefabName"/>
    /// (a spawn is named after its prefab plus "(Clone)"); it goes with the row's despawn.</summary>
    internal GameObject UseRowFreshNamed(HashSet<int> before, string prefabName)
    {
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (!scene.isLoaded)
                continue;
            scene.GetRootGameObjects(useRowRoots);
            foreach (var root in useRowRoots)
            {
                if (
                    root == null
                    || before.Contains(root.GetInstanceID())
                    || !root.name.StartsWith(prefabName, StringComparison.Ordinal)
                )
                    continue;
                if (!spawned.Contains(root))
                    spawned.Add(root);
                return root;
            }
        }
        return null;
    }

    /// <summary>Type names of every item action and item component on the item, for a note that names what a judge
    /// did not know.</summary>
    internal static string UseRowComponents(Item item)
    {
        if (item == null)
            return "(no item)";
        var names = new List<string>();
        foreach (var a in item.GetComponentsInChildren<ItemActionBase>(true))
            names.Add(a.GetType().Name);
        foreach (var comp in item.GetComponentsInChildren<ItemComponent>(true))
            names.Add(comp.GetType().Name);
        // None of those: every script, so a row the map cannot place still names what the item is made of.
        if (names.Count == 0)
        {
            foreach (var mb in item.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb != null && !names.Contains(mb.GetType().Name))
                    names.Add(mb.GetType().Name);
            }
            return "scripts only: " + string.Join(", ", names);
        }
        return string.Join(", ", names);
    }

    /// <summary>
    /// The <paramref name="left"/> hand stoops to <paramref name="placed"/> on the ground and closes its grip. The
    /// pickup destroys the ground object and equips a new instance (Item.cs:606-623, CharacterItems.cs:482-530), so
    /// the held item is matched by <c>itemID</c>, as HolsterAndDraw does. It ends stooped: call
    /// <see cref="StandUp"/> before a move that needs the standing pose.
    /// </summary>
    internal IEnumerator UseRowGrabFromGround(Item placed, bool left)
    {
        if (placed == null)
        {
            Fail("could not set up: the ground item was gone before the grab");
            yield break;
        }
        var id = placed.itemID;
        var col = placed.GetComponentInChildren<Collider>();
        var at = col != null ? col.bounds.center : placed.transform.position;
        Vector3 Target()
        {
            if (col != null)
                at = col.bounds.center;
            else if (placed != null)
                at = placed.transform.position;
            return at;
        }
        bool HoldingIt() => HeldItem() != null && HeldItem().itemID == id;
        yield return ReachDown(left, Target, 0.6f);
        yield return GripTo(left, 1f, 0.1f);
        yield return WaitFor(HoldingIt, 2f);
        if (HoldingIt())
            useRowGrabbed = true;
        else
            Fail("could not set up: the hand did not pick it up");
    }
}
