using System;
using System.Reflection;
using HarmonyLib;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Interact.Physical;
using Photon.Pun;
using UnityEngine;

namespace PeakXR.UI.Guide;

/// <summary>Opening a suitcase, lighting a fire, cooking and eating the marshmallow from the suitcase, and healing with a
/// bandage. The lesson has a fire of its own; the one in the middle always burns.</summary>
internal sealed class LessonCamp : LessonStation
{
    internal const string SuitcaseName = "LuggageSmall";
    internal const string TorchName = "Torch";
    internal const string MarshmallowName = "Marshmallow";
    internal const string BandageName = "Bandages";

    internal const float StagedHunger = 0.3f;
    internal const float StagedInjury = 0.25f;

    /// <summary>A fall of Injury this large is the bandage's (it takes 0.3).</summary>
    private const float Healed = 0.02f;

    /// <summary>Cooked this often it is burnt (ItemCooking.GetCookColor).</summary>
    private const int Burnt = 3;

    /// <summary>The stove's own <c>moraleBoostRadius</c> is 0, and a fire takes a flame only from a player inside it
    /// (Campfire.cs:334). It also neither burns down nor lets them get hungry there, like a level's campfire.</summary>
    private const float FireRange = 6f;

    /// <summary>From the table's middle to the torch and the bandage at its sides.</summary>
    private const float TableSide = 0.22f;

    /// <summary><c>Interaction.previousHeldInteractible</c> (Interaction.cs:39, private).</summary>
    internal static AccessTools.FieldRef<Interaction, IInteractibleConstant> PreviousHold;

    private Item torch;
    private Item marshmallow;
    private Item bandage;
    private Vector3 torchSpot;
    private Vector3 marshmallowSpot;
    private Vector3 bandageSpot;
    private Vector3 fireSpot;
    private Luggage suitcase;
    private Vector3 suitcaseMiddle;
    private GameObject fireRoot;
    private string step;
    private Item inHand;
    private int cookedBefore;
    private float eatenBefore;
    private float injury;

    public LessonCamp()
        : base(LessonId.Camp) { }

    /// <summary>The station's fire; null when the game has none.</summary>
    internal Campfire Fire { get; private set; }

    protected override void Enter(string step)
    {
        this.step = step;
        inHand = null;
        switch (step)
        {
            case "suitcase":
                SetOut();
                break;
            case "fire":
                // Lit by hand before its turn: a new one, or there is nothing to do.
                if (Fire == null || Fire.state != Campfire.FireState.Off)
                    PutUnlitFire();
                PutUnlessHad(torch, torchSpot);
                break;
            case "cook":
                PutUnlessHad(marshmallow, marshmallowSpot);
                break;
            case "eat":
                eatenBefore = Body.data.lastConsumedItem;
                Stage(CharacterAfflictions.STATUSTYPE.Hunger, StagedHunger);
                PutUnlessHad(marshmallow, marshmallowSpot);
                break;
            case "bandage":
                Stage(CharacterAfflictions.STATUSTYPE.Injury, StagedInjury);
                injury = InjuryNow;
                PutUnlessHad(bandage, bandageSpot);
                break;
        }
    }

    /// <summary>The lesson's first step: the suitcase to the left and the fire to the right, both in the open behind the
    /// table.</summary>
    private void SetOut()
    {
        torch = Kind(TorchName);
        marshmallow = Kind(MarshmallowName);
        bandage = Kind(BandageName);
        var ground = Ahead(1.3f, -15f);
        var away = Vector3.ProjectOnPlane(ground - Stand, Vector3.up).normalized;
        var side = Vector3.Cross(Vector3.up, away) * TableSide;
        marshmallowSpot = Table(ground);
        torchSpot = marshmallowSpot - side;
        bandageSpot = marshmallowSpot + side;
        fireSpot = Ahead(3.2f, 15f);
        Own(TrainingRun.Current.Island.Logs(fireSpot));
        PutUnlitFire();
        PutSuitcase(Ahead(3.3f, -28f));
    }

    /// <summary>Its lid opens away from the standing spot. The level's own loot tables are never asked: what it holds is set
    /// before anybody can open it.</summary>
    private void PutSuitcase(Vector3 at)
    {
        var go = PhotonNetwork.InstantiateItemRoom(
            SuitcaseName,
            at,
            Quaternion.LookRotation(Vector3.ProjectOnPlane(at - Stand, Vector3.up), Vector3.up)
        );
        if (go == null || !go.TryGetComponent(out suitcase))
        {
            Plugin.Log.LogWarning($"[ui.guide] no {SuitcaseName} in the game");
            return;
        }
        suitcase.spawnMode = Spawner.SpawnMode.SingleItem;
        suitcase.spawnedObjectPrefab = marshmallow != null ? marshmallow.gameObject : null;
        suitcaseMiddle = suitcase.Center();
    }

    /// <summary>The stove's fire burns as it is built; this one waits for a flame.</summary>
    private void PutUnlitFire()
    {
        Remove(fireRoot);
        fireRoot = IslandBuild.PutFire(fireSpot);
        Fire = fireRoot != null ? fireRoot.GetComponentInChildren<Campfire>() : null;
        if (Fire == null)
            return;
        Fire.moraleBoostRadius = FireRange;
        Fire.forceLit = false;
        Fire.state = Campfire.FireState.Off;
        // What the game's own UpdateLit switches, which it calls only from its RPCs.
        if (Fire.enableWhenLit != null)
            Fire.enableWhenLit.SetActive(false);
        if (Fire.disableWhenLit != null)
            Fire.disableWhenLit.SetActive(true);
        if (Fire.smokeParticlesLit != null)
            Fire.smokeParticlesLit.Stop();
    }

    /// <summary>A burnt marshmallow, and a torch that has burnt down (40 s, Lantern.startingFuel).</summary>
    protected override bool Spoilt(ItemInstanceData data) =>
        data != null
        && (
            (
                data.TryGetDataEntry<IntItemData>(DataEntryKey.CookedAmount, out var cooked)
                && cooked.Value >= Burnt
            )
            || (
                data.TryGetDataEntry<FloatItemData>(DataEntryKey.Fuel, out var fuel)
                && fuel.Value <= 0f
            )
        );

    internal override bool Done(string step, float dt)
    {
        switch (step)
        {
            case "suitcase":
                return suitcase != null && suitcase.IsOpen;
            case "fire":
                Keep(torch, torchSpot, dt);
                return Fire != null && Fire.Lit;
            case "cook":
                // Skipped, or burnt down while the player was away.
                if (Fire != null && !Fire.Lit)
                    IslandBuild.Light(Fire);
                Keep(marshmallow, marshmallowSpot, dt);
                return Cooked();
            case "eat":
                Keep(marshmallow, marshmallowSpot, dt);
                return Body.data.lastConsumedItem != eatenBefore;
            case "bandage":
                Keep(bandage, bandageSpot, dt);
                // A burn or a fall meanwhile counts from there.
                injury = Mathf.Max(injury, InjuryNow);
                return InjuryNow <= injury - Healed;
            default:
                throw new ArgumentOutOfRangeException(nameof(step), step, null);
        }
    }

    /// <summary>The marshmallow in the hand is done once more than when this step first saw it there.</summary>
    private bool Cooked()
    {
        var held = Body.data.currentItem;
        if (!Holding(marshmallow))
        {
            inHand = null;
            return false;
        }
        int times = held.cooking.timesCookedLocal;
        if (held != inHand)
        {
            inHand = held;
            cookedBefore = times;
        }
        return times > cookedBefore;
    }

    private static float InjuryNow =>
        Body.refs.afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Injury);

    protected override void Restaged() => injury = InjuryNow;

    /// <summary>The game's own hold on the lid or the fire.</summary>
    internal override float Partial
    {
        get
        {
            var interaction = Interaction.instance;
            var on = interaction != null ? interaction.currentHeldInteractible : null;
            bool counts = step switch
            {
                "suitcase" => on is Luggage,
                "fire" or "cook" => on is Campfire,
                _ => false,
            };
            return counts ? Mathf.Clamp01(interaction.constantInteractableProgress) : 0f;
        }
    }

    internal override LessonTarget? Target
    {
        get
        {
            // The game's hold has its own bar there.
            if (Partial > 0f)
                return null;
            switch (step)
            {
                case "suitcase":
                    return suitcase != null ? new LessonTarget(suitcaseMiddle, 0.4f, Hint) : null;
                case "fire":
                    return Holding(torch) ? OnFire() : At(Nearest(torch), 0.35f);
                case "cook":
                    return Holding(marshmallow) ? OnFire() : At(Nearest(marshmallow), 0.35f);
                case "eat" when !Holding(marshmallow):
                    return At(Nearest(marshmallow), 0.35f);
                case "bandage" when !Holding(bandage):
                    return At(Nearest(bandage), 0.2f);
                default:
                    return null;
            }
        }
    }

    private LessonTarget? OnFire() =>
        Fire != null ? new LessonTarget(ItemGestures.FireBase(Fire), 0.35f, Hint) : null;

    internal override void Exit()
    {
        LetGoOfSuitcase();
        if (suitcase != null)
            Remove(suitcase.gameObject);
        Remove(fireRoot);
        base.Exit();
    }

    /// <summary>The other hand may still hold the lid. The game would call <c>Luggage.CancelCast</c> on the destroyed case
    /// in every frame from then on (Interaction.cs:151-154), which throws, and no hold would work any more.</summary>
    private void LetGoOfSuitcase()
    {
        var interaction = Interaction.instance;
        if (suitcase == null || interaction == null)
            return;
        if (ReferenceEquals(interaction.currentHeldInteractible, suitcase))
        {
            interaction.currentHeldInteractible = null;
            interaction.currentInteractableHeldTime = 0f;
        }
        ref var previous = ref PreviousHold(interaction);
        if (ReferenceEquals(previous, suitcase))
            previous = null;
    }
}

/// <summary>
/// A fire the player lights on the training island only burns: the game's finished hold sends <c>Light_Rpc(true)</c>
/// (Campfire.cs:321-336), which moves the map on, saves the run and shows the quicksave note (:491-506).
/// </summary>
[HarmonyPatch]
internal static class TrainingFirePatch
{
    private static MethodBase TargetMethod() =>
        GameMember.Method(typeof(Campfire), "Interact_CastFinished", new[] { typeof(Character) });

    private static bool Prefix(Campfire __instance)
    {
        if (!TrainingRun.Running || __instance.Lit)
            return true;
        if (__instance.EveryoneInRange())
            IslandBuild.Light(__instance);
        return false;
    }
}
