using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.Sandbox;
using PeakXR.UI.Settings;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;

namespace PeakXR.UI.Guide;

/// <summary>What a step's hint stands on: a point, the thing's size around it, and the text (a title, then how).</summary>
internal readonly record struct LessonTarget(Vector3 Point, float Radius, string Text);

/// <summary>
/// One lesson at its station: what stands there, and when a step is done. <see cref="TrainingRun"/> makes one per start,
/// calls it only while the player stands on the island, and shows the board. Rules for every lesson:
/// <list type="bullet">
/// <item><see cref="Enter"/> notes the starting state of what the step watches, and <see cref="Done"/> compares with that
/// note, never with the bare state: an item already on the belt proves nothing.</item>
/// <item><see cref="Enter"/> puts out what the step needs, also when the step before it was skipped.</item>
/// <item>A step with <see cref="LessonStep.Times"/> is entered anew for each of them, and whatever the player still holds from
/// the last one proves nothing: it has to be let go first.</item>
/// <item>No reference to an item is kept across a pickup: the game destroys the object then. Items are followed by kind
/// (<see cref="Keep"/>).</item>
/// <item>A status is staged with <see cref="Stage"/>: <c>AddStatus</c> refuses hunger beside a lit fire
/// (CharacterAfflictions.cs:753).</item>
/// </list>
/// </summary>
internal abstract class LessonStation
{
    /// <summary>How long an item is missed before a new one comes: between hand and world it is nowhere for a
    /// moment.</summary>
    private const float LostSeconds = 1f;

    /// <summary>An item whose middle is lower than this lies on the sand, not on the table.</summary>
    private const float SandHeight = 0.5f;

    /// <summary>What a lesson leaves behind is removed this far around the island's middle.</summary>
    private const float SweepRadius = 40f;

    private readonly LessonId id;
    private readonly List<GameObject> props = new();
    private readonly Dictionary<ushort, float> missing = new();
    private (CharacterAfflictions.STATUSTYPE Type, float Amount)? staged;

    protected LessonStation(LessonId id)
    {
        this.id = id;
        Stand = IslandBuild.World(TrainingIsland.Stand(id));
    }

    /// <summary>The lessons there are, in the table's order.</summary>
    internal static IReadOnlyList<LessonId> Existing { get; } = FindExisting();

    /// <summary>A fresh station; null for a lesson that does not exist yet.</summary>
    internal static LessonStation Create(LessonId id) =>
        id switch
        {
            LessonId.FirstSteps => new LessonFirstSteps(),
            LessonId.Hands => new LessonHands(),
            LessonId.Climbing => new LessonClimbing(),
            LessonId.Camp => new LessonCamp(),
            LessonId.Team => new LessonTeam(),
            LessonId.Tools => new LessonTools(),
            _ => null,
        };

    private static List<LessonId> FindExisting()
    {
        var found = new List<LessonId>();
        foreach (var lesson in LessonTable.All)
            if (Create(lesson.Id) != null)
                found.Add(lesson.Id);
        return found;
    }

    /// <summary>The ground of the lesson's standing spot.</summary>
    protected Vector3 Stand { get; }

    /// <summary>Goes with the station's things at its end.</summary>
    protected void Own(GameObject prop) => props.Add(prop);

    /// <summary>Farther than this from the standing spot, or in the sea, an item counts as lost.</summary>
    protected virtual float ItemReach => 12f;

    protected static Character Body => Character.localCharacter;

    protected static VRRig Rig => VRRig.Instance;

    /// <summary>The lesson starts, before its board is made: whatever <see cref="Shortfall"/> has to know.</summary>
    internal virtual void Open() { }

    /// <summary>What this visit cannot offer, for the board's tips; null when nothing is missing.</summary>
    internal virtual string Shortfall => null;

    /// <summary>False for a step that cannot be done in this visit: it is skipped.</summary>
    internal virtual bool Offers(string step) => true;

    /// <summary>Each frame on land from the first step on, also between steps and while the tips are shown.</summary>
    internal virtual void Tick() { }

    /// <summary>The last step is behind the player, done or skipped, and the tips come.</summary>
    internal virtual void Over() { }

    /// <summary>The step begins. The last one's staged status is no longer kept up.</summary>
    internal void Begin(LessonStep step)
    {
        staged = null;
        Hint =
            Loc.Text("PEAKXR_TRAINING_STEP_" + step.Id, step.Title)
            + "\n"
            + LessonBoard.Sentence(step);
        Enter(step.Id);
    }

    /// <summary>The running step's words for a <see cref="Target"/>, built once.</summary>
    protected string Hint { get; private set; }

    protected abstract void Enter(string step);

    /// <summary>Whether the player has done the step since <see cref="Enter"/>; each frame, in unscaled seconds.</summary>
    internal abstract bool Done(string step, float dt);

    /// <summary>How much of the current step is done, 0 to 1, for the board's bar.</summary>
    internal virtual float Partial => 0f;

    /// <summary>Where the step's hint stands; null for a step about nothing in the world.</summary>
    internal virtual LessonTarget? Target => null;

    /// <summary>The run moved and turned the player: movement notes start over.</summary>
    internal virtual void Landed() { }

    /// <summary>The statuses were cleared and staged again: the staged value is the step's new starting point.</summary>
    protected virtual void Restaged() { }

    /// <summary>After every status was cleared: the step's own is back.</summary>
    internal void Restage()
    {
        if (staged is not { } status)
            return;
        Body.refs.afflictions.SetStatus(status.Type, status.Amount);
        Restaged();
    }

    /// <summary>Takes the station's things off the island, and everything else a lesson can leave there. The fire in the
    /// middle belongs to the run and stays.</summary>
    internal virtual void Exit()
    {
        // Off a rope or a piton before it goes.
        if (PhotonNetwork.InRoom && Body != null)
            Body.refs.climbing.StopAnyClimbing();
        foreach (var prop in props)
            if (prop != null)
                UnityEngine.Object.Destroy(prop);
        props.Clear();
        // From the end: a destroyed item leaves the list.
        for (int i = Item.ALL_ITEMS.Count - 1; i >= 0; i--)
        {
            var item = Item.ALL_ITEMS[i];
            if (item != null && item.itemState == ItemState.Ground && OnIsland(item))
                Remove(item.gameObject);
        }
        foreach (var handle in Find<ClimbHandle>())
            if (OnIsland(handle))
                Remove(handle.gameObject);
        foreach (var anchor in Find<RopeAnchorWithRope>())
            if (OnIsland(anchor))
            {
                Remove(anchor.ropeInstance);
                Remove(anchor.gameObject);
            }
    }

    /// <summary>The ground <paramref name="distance"/> ahead of the standing spot, <paramref name="side"/> degrees clockwise
    /// of straight away from the campfire; the board leaves 15 degrees free on both sides.</summary>
    protected Vector3 Ahead(float distance, float side)
    {
        // The board stands clockwise of "out" by a fixed angle; its yaw at the spot says where "out" is.
        var at = TrainingIsland.Stand(id);
        float way = (Mathf.Atan2(at.X, at.Z) * Mathf.Rad2Deg + side) * Mathf.Deg2Rad;
        return IslandBuild.World(
            at.X + Mathf.Sin(way) * distance,
            at.Z + Mathf.Cos(way) * distance
        );
    }

    /// <summary>A waist-high table at <paramref name="ground"/>; returns the middle of its top.</summary>
    protected Vector3 Table(Vector3 ground)
    {
        const float height = 0.88f,
            width = 0.7f,
            depth = 0.5f;
        var wood = IslandBuild.Wood;
        var facing = Quaternion.LookRotation(
            Vector3.ProjectOnPlane(ground - Stand, Vector3.up),
            Vector3.up
        );
        var table = RoomProps
            .Table(IslandBuild.Root, ground, facing, width, depth, height, wood, wood)
            .gameObject;
        // An item put back on it stays there. Layer Default: solid for a loose item, and no hand can climb it.
        var top = table.AddComponent<BoxCollider>();
        top.size = new Vector3(width, RoomProps.TopThick, depth);
        top.center = Vector3.up * (height - RoomProps.TopThick / 2f);
        props.Add(table);
        return ground + Vector3.up * height;
    }

    /// <summary>The item called exactly <paramref name="name"/>; null when a game update dropped it, and its steps can only
    /// be skipped then.</summary>
    protected static Item Kind(string name)
    {
        foreach (var item in SandboxActions.Items)
            if (item.name == name)
                return item;
        Plugin.Log.LogWarning($"[ui.guide] no {name} in the item database");
        return null;
    }

    /// <summary>Puts one <paramref name="kind"/> on <paramref name="at"/>, turned by <paramref name="yaw"/> degrees and held
    /// still until it is picked up (<c>Item.SetState</c> clears that, Item.cs:734-760).</summary>
    protected static Item Put(Item kind, Vector3 at, float yaw = 0f)
    {
        if (kind == null)
            return null;
        var turn = Quaternion.Euler(0f, yaw, 0f);
        // What it draws stands on the spot, not its origin.
        if (ItemDrawnBox.TryGet(kind.name, out var lo, out var hi))
            at -= turn * new Vector3((lo.X + hi.X) / 2f, lo.Y, (lo.Z + hi.Z) / 2f);
        var go = PhotonNetwork.InstantiateItemRoom(kind.gameObject.name, at, turn);
        if (go == null || !go.TryGetComponent<Item>(out var item))
        {
            Plugin.Log.LogWarning($"[ui.guide] could not place {kind.name} on the island");
            return null;
        }
        if (item.rig != null)
            item.rig.isKinematic = true;
        return item;
    }

    /// <summary>For the start of a step that needs a <paramref name="kind"/>: puts one out when none is left
    /// (<see cref="Have"/>).</summary>
    protected void PutUnlessHad(Item kind, Vector3 at)
    {
        if (kind != null && !Have(kind.itemID))
            Put(kind, at);
    }

    /// <summary>Every frame of a step that needs one: puts a new <paramref name="kind"/> at <paramref name="at"/> once none
    /// has been left (<see cref="Have"/>) for a second.</summary>
    protected void Keep(Item kind, Vector3 at, float dt, float yaw = 0f)
    {
        if (kind == null)
            return;
        float gone = Have(kind.itemID) ? 0f : missing.GetValueOrDefault(kind.itemID) + dt;
        if (gone >= LostSeconds)
        {
            gone = 0f;
            Put(kind, at, yaw);
        }
        missing[kind.itemID] = gone;
    }

    /// <summary>One of the kind lies near the station and above the water, or the player has it in the hand, in a slot or in
    /// the worn pack.</summary>
    protected bool Have(ushort kind)
    {
        foreach (var item in Item.ALL_ITEMS)
            if (
                item != null
                && item.itemID == kind
                && (item.itemState != ItemState.Ground || Loose(item))
                && !Spoilt(item.data)
            )
                return true;
        var player = Body.player;
        return Holds(player.itemSlots, kind)
            || Good(player.tempFullSlot, kind)
            || Is(player.backpackSlot, kind)
            || (Pockets(player.backpackSlot?.data) is { } inside && Holds(inside.itemSlots, kind));
    }

    /// <summary>It lies near the station and above the water.</summary>
    protected bool Loose(Item item) =>
        item != null
        && item.itemState == ItemState.Ground
        && !TrainingIsland.InWater(item.transform.position.y - TrainingIsland.Centre.Y)
        && Near(item);

    /// <summary>It is at the station and not somewhere else on the island.</summary>
    protected bool Near(Component thing) =>
        (thing.transform.position - Stand).sqrMagnitude < ItemReach * ItemReach;

    /// <summary>The one nearest to the player that lies at the station, or only on its sand; null
    /// without one.</summary>
    protected Item Nearest(Item prefab, bool onSand = false)
    {
        if (prefab == null)
            return null;
        Item best = null;
        float least = float.MaxValue;
        foreach (var item in Item.ALL_ITEMS)
        {
            if (
                !Loose(item)
                || item.itemID != prefab.itemID
                || (onSand && !OnSand(item))
                || Spoilt(item.data)
            )
                continue;
            float d = (item.Center() - Body.Center).sqrMagnitude;
            if (d >= least)
                continue;
            least = d;
            best = item;
        }
        return best;
    }

    /// <summary>Whether it lies on the ground of the island.</summary>
    internal static bool OnSand(Item item)
    {
        var at = item.Center();
        float ground = IslandBuild
            .World(at.x - TrainingIsland.Centre.X, at.z - TrainingIsland.Centre.Z)
            .y;
        return at.y - ground < SandHeight;
    }

    /// <summary>The running step's hint on a lying item; null without one.</summary>
    protected LessonTarget? At(Item item, float radius) =>
        item != null ? new LessonTarget(item.Center(), radius, Hint) : null;

    /// <summary>What a pack with this data holds; null without a pack, and for one nothing was ever put into.</summary>
    protected static BackpackData Pockets(ItemInstanceData pack) =>
        pack != null
        && pack.TryGetDataEntry<BackpackData>(DataEntryKey.BackpackData, out var inside)
            ? inside
            : null;

    private bool Holds(ItemSlot[] slots, ushort kind)
    {
        foreach (var slot in slots)
            if (Good(slot, kind))
                return true;
        return false;
    }

    private bool Good(ItemSlot slot, ushort kind) => Is(slot, kind) && !Spoilt(slot.data);

    protected static bool Is(ItemSlot slot, ushort kind) =>
        slot != null && !slot.IsEmpty() && slot.prefab != null && slot.prefab.itemID == kind;

    /// <summary>An item with this data is of no more use to the lesson and counts as lost.</summary>
    protected virtual bool Spoilt(ItemInstanceData data) => false;

    /// <summary>Gives the player a status for this step, kept through a safety clear.</summary>
    protected void Stage(CharacterAfflictions.STATUSTYPE type, float amount)
    {
        staged = (type, amount);
        Body.refs.afflictions.SetStatus(type, amount);
    }

    protected static bool Holding(Item kind) =>
        kind != null
        && Body.data.currentItem != null
        && Body.data.currentItem.itemID == kind.itemID;

    protected static T[] Find<T>()
        where T : Component => UnityEngine.Object.FindObjectsByType<T>(FindObjectsSortMode.None);

    private static bool OnIsland(Component thing) =>
        (thing.transform.position - IslandBuild.World(0f, 0f)).sqrMagnitude
        < SweepRadius * SweepRadius;

    protected static void Remove(GameObject go)
    {
        if (
            go != null
            && go.TryGetComponent<PhotonView>(out var view)
            && (view.IsMine || PhotonNetwork.IsMasterClient)
        )
            PhotonNetwork.Destroy(go);
    }
}
