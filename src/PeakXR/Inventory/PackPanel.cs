using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Social;
using PeakXR.UI.Affordances;
using PeakXR.UI.Spatial;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Inventory;

/// <summary>What the wheel slice under a hand's laser would do.</summary>
internal enum RowAct
{
    None,
    Take,
    Put,
    Fuel,

    /// <summary>A ground pack's Wear slice: the pack goes on your back (#257, D3).</summary>
    Wear,
}

/// <summary>One backpack wheel in VR (#257): the pack it shows, where it hangs this frame, and its slices, each one
/// slice of the game's wheel (<see cref="PackWheelView"/>): one per pocket, then a jetpack's Fuel slice, then a ground
/// pack's Wear slice.</summary>
internal sealed class PackPanelState
{
    public bool Open;

    /// <summary>Your own pack, carried in a hand (<see cref="PackHold"/>): its wheel is always open.</summary>
    public bool Carried;

    /// <summary>A pack on the ground, or null for a worn one.</summary>
    public Backpack Ground;

    /// <summary>The character wearing the pack (a friend, or you for your carried pack), or null for a ground one.</summary>
    public Character Wearer;

    /// <summary>The visuals that spawn the pocket items: the ground pack's own, or the wearer's worn view.</summary>
    public BackpackVisuals Visuals;

    public int Pockets;
    public bool Fuel;

    /// <summary>A ground pack: the wheel shows the game's Wear slice (BackpackWheelSlice.cs:133-154).</summary>
    public bool Wear;

    public Vector3 Position;
    public Quaternion Rotation = Quaternion.identity;

    /// <summary>The drawn ring's diameter in metres where the wheel hangs (<see cref="PackWheelLayout.Diameter"/>).</summary>
    public float Diameter;

    public int Rows => Pockets + (Fuel ? 1 : 0) + (Wear ? 1 : 0);

    public bool IsFuelRow(int row) => Fuel && row == Pockets;

    public bool IsWearRow(int row) => Wear && row == Rows - 1;

    /// <summary>The game wheel's slice drawn for <paramref name="row"/> (<see cref="PackWheelView"/>'s slice index):
    /// pocket p is slice p + 1.</summary>
    public int Slice(int row) =>
        row < Pockets ? row + 1
        : IsFuelRow(row) ? PackWheelView.FuelSlice
        : PackWheelView.WearSlice;

    /// <summary>The pack's pockets: the ground item's own data, or the wearer's back slot (BackpackReference.GetData's
    /// equipped path, BackpackReference.cs:70-80, without its GetComponent calls).</summary>
    public BackpackData Data
    {
        get
        {
            if (Ground != null)
                return Ground.GetData<BackpackData>(DataEntryKey.BackpackData);
            if (Wearer == null || Wearer.player == null)
                return null;
            var slot = Wearer.player.backpackSlot.data;
            if (slot == null)
                return null;
            return slot.TryGetDataEntry(DataEntryKey.BackpackData, out BackpackData data)
                ? data
                : slot.RegisterNewEntry<BackpackData>(DataEntryKey.BackpackData);
        }
    }

    /// <summary>A jetpack's fuel, 0 to 1: <c>Backpack.GetFuel</c> (Backpack.cs:66-69) on the ground, the back slot's
    /// <c>Fuel</c> entry when worn.</summary>
    public float FuelValue
    {
        get
        {
            if (Ground != null)
                return Ground.GetFuel();
            var slot =
                Wearer != null && Wearer.player != null ? Wearer.player.backpackSlot.data : null;
            return slot != null && slot.TryGetDataEntry(DataEntryKey.Fuel, out FloatItemData fuel)
                ? fuel.Value / 100f
                : 0f;
        }
    }

    /// <summary>World centre of <paramref name="row"/>'s drawn wedge; the wheel's centre until its slices are measured.</summary>
    public Vector3 RowWorld(int row)
    {
        if (!PackWheelView.GeometryReady)
            return Position;
        var c = PackWheelLayout.SliceCentre(PackWheelView.SliceUp(Slice(row)), Diameter);
        return Position + Rotation * new Vector3(c.X, c.Y, 0f);
    }

    public void Close()
    {
        Open = false;
        Ground = null;
        Wearer = null;
        Visuals = null;
        Pockets = 0;
        Fuel = false;
        Wear = false;
    }
}

/// <summary>
/// The game's backpack wheel in the world (#257), in place of the HUD wheel in VR: your carried pack's wheel (always
/// open while <see cref="PackHold"/> carries it) and at most one pointed wheel, on a pack lying on the ground or worn by
/// a friend seen from behind, within 2 m. Each hand that carries nothing of the world has its own laser on them
/// (<see cref="PackWheelView"/> draws the wheels and the lasers). A free hand's grip on a filled pocket's slice takes
/// its item through the game's own pickup (<c>Item.Interact</c>, as the wheel does, BackpackWheel.cs:144-147); a free
/// hand's grip on a ground pack's Wear slice puts it on your back through the same pickup (<c>Backpack.Wear</c> via
/// InventoryPatches.GroundPackPickup, as the Wear slice does, BackpackWheel.cs:131-136), with no carry; a holding hand
/// opened slowly over an empty pocket's slice puts the item in (<c>Backpack.Stash</c>, Backpack.cs:119;
/// <c>StashInBackpack</c>, CharacterBackpackHandler.cs:127); a release over a jetpack's Fuel slice fuels it
/// (<c>AddFuel</c>, Backpack.cs:71; <c>AddFuelToJetpack</c>, CharacterBackpackHandler.cs:138). Refusals come only on
/// an attempt, through the shared deny cue at the slice; hovering one only turns the laser's dot red. The pointing walk (ray hit first, else the
/// smallest angle, with <see cref="ReachOutTracker"/> and vanilla's occlusion) is the point-to-open one (#71).
/// </summary>
internal sealed class PackPanel : IGripExtension
{
    public static readonly PackPanel Instance = new();

    /// <summary>Most pockets a pack has (<c>BackpackData</c>, BackpackData.cs:5-80).</summary>
    internal const int MaxPockets = 4;

    /// <summary>The pockets, a jetpack's Fuel slice and a ground pack's Wear slice.</summary>
    internal const int MaxRows = MaxPockets + 2;

    internal const int CarriedPanel = 0;
    internal const int PointedPanel = 1;

    /// <summary>A take from the carried pack waits this long for the pack to go back on and its item to spawn.</summary>
    private const float TakeWait = 3f;

    /// <summary>How long a held item is measured again while it has no solid collider on (<see cref="FreeItemFloor"/>);
    /// past it the mesh box stands.</summary>
    private const float RemeasureSeconds = 1f;

    /// <summary>A friend's pack opened through the social hold (<see cref="OpenFor"/>) stays open this long before
    /// it needs a hand's laser on it (shortcut: a fixed hold; tie it to the social hold's hand if it closes too soon).</summary>
    private const float ForcedHold = 1.5f;

    /// <summary>The game's pickup cooldown after a slot switch (Item.cs:580).</summary>
    private const float EquipCooldown = 0.25f;

    private const byte PackSlot = 3;

    /// <summary>A pack's top above the point a pick aims at (m), a ground pack's centre or a worn pack's middle as
    /// drawn (#411): under the Backpack box's 0.45 m from centre to top (Core <see cref="ItemDrawnBox"/>), so it stays
    /// on the pack as it lies or is worn.</summary>
    internal const float PackTopRise = 0.4f;

    private readonly PackPanelState[] panels =
    {
        new() { Carried = true },
        new(),
    };
    private readonly PackPanelFocus focus = new();

    // Per hand (0 left, 1 right): the wheel and slice under its laser, how far along the ray, and what the slice does.
    private readonly int[] handPanel = { -1, -1 };
    private readonly int[] handRow = { -1, -1 };
    private readonly float[] handDistance = new float[2];
    private readonly RowAct[] handAct = new RowAct[2];
    private readonly DenyReason[] handVerdict = new DenyReason[2];
    private readonly bool[] handLaser = new bool[2];

    /// <summary>The slice this hand's grip took from, until its laser leaves it: opening there keeps the item.</summary>
    private readonly int[] takeRow = { -1, -1 };

    // The queued take from your carried pack (2.1): it fires once the pack is worn and its item spawned.
    private int queuedPocket = -1;
    private bool queuedLeft;
    private float queuedUntil;

    /// <summary>A pack the hands can point at: on the ground, or worn by <see cref="Wearer"/>. <see cref="Id"/> is
    /// its PhotonView id (the item's, or the wearer's), unique in a room; -1 none.</summary>
    private struct Pick
    {
        public Backpack Ground;
        public Character Wearer;
        public Vector3 At;
        public int Id;

        /// <summary>Terrain before the pack's pivot (<see cref="Occluded"/>).</summary>
        public bool Blocked;
    }

    private static readonly Pick NoPick = new() { Id = -1 };

    private readonly ReachOutTracker[] point = { NewPoint(), NewPoint() };
    private readonly Pick[] pointPick = { NoPick, NoPick };
    private Pick openPick = NoPick;
    private Pick forcedPick = NoPick;
    private float forcedUntil = float.NegativeInfinity;

    // The walk's smallest-angle pack, and the tracker's current pick (which hysteresis may keep over a nearer angle).
    private Pick walkBest,
        walkHeld;
    private float walkBestAngle;
    private int walkRayId;
    private readonly Collider[] rayCollider = new Collider[2];
    private readonly IInteractible[] rayTarget = new IInteractible[2];

    /// <summary>This walk has cast its aim ray: only once a pack is in range, so a walk with none nearby skips it.</summary>
    private bool rayCast;

    /// <summary>Every non-rocket pack in <c>Item.ALL_ITEMS</c>, any state, rebuilt every <see cref="PacksEvery"/>:
    /// the walk reads it each frame instead of every item. Readers keep their live state checks.</summary>
    private readonly List<Backpack> packs = new(16);
    private float packsAt = float.NegativeInfinity;

    // shortcut: a newly dropped or spawned pack joins up to 0.25 s late; rebuild on Item spawn if a test flakes.
    private const float PacksEvery = 0.25f;

    /// <summary>The ground pack whose visuals are cached in <see cref="groundVisuals"/>.</summary>
    private Backpack visualsOf;
    private BackpackVisuals groundVisuals;

    // The free hand's item under the carried wheel (vr.588): measured when it comes into that hand (MeasureItem, again
    // each frame for up to RemeasureSeconds while it has no solid collider on), its drawn centre in its own frame and half its drawn box's largest side at game size; the floor
    // the wheel's lower edge keeps over it, held while the free hand's laser is on the wheel.
    private Item measuredItem;
    private Vector3 measuredCentre;
    private float measuredHalf;

    /// <summary>Until when the item is measured again each frame: it found no enabled solid collider yet (an item
    /// mid-equip or mid-warp has them off, and its mesh box alone reads far larger than it is drawn).</summary>
    private float remeasureUntil;
    private float itemFloor = float.NegativeInfinity;
    private static readonly List<Renderer> measureRenderers = new();
    private static readonly List<Collider> measureColliders = new();

    private static ReachOutTracker NewPoint() =>
        new(PackDrop.PointAcquire, PackDrop.PointHold, PackDrop.PointDwell, ReachOut.Grace);

    /// <summary>Panel <see cref="CarriedPanel"/> or <see cref="PointedPanel"/>.</summary>
    public PackPanelState Panel(int i) => panels[i];

    /// <summary>The hand that owns the pointed wheel (0 left, 1 right), -1 none: the newest hand to arm on its
    /// pack.</summary>
    public int PointHand => panels[PointedPanel].Open ? focus.Owner : -1;

    /// <summary>Hand <paramref name="hand"/> (0 left, 1 right) holds the open pointed pack: armed on it, or its ray on
    /// its wheel after arming on it (Core <c>PackPanelFocus.Holding</c>); a laser resting on the wheel arms on its pack
    /// (<see cref="Offer"/>). Its reach-out and pointed pick yield.</summary>
    public bool HoldsPointed(int hand) => panels[PointedPanel].Open && focus.Holding(hand);

    /// <summary>The pointed pack (self-test): the ground <c>Backpack</c>, or the wearer's worn view; null none.</summary>
    public Object PointedPack =>
        !panels[PointedPanel].Open ? null
        : panels[PointedPanel].Ground != null ? panels[PointedPanel].Ground
        : panels[PointedPanel].Visuals;

    /// <summary>This hand's laser is on a slice of an open wheel.</summary>
    public bool OnRow(bool left) => handRow[Index(left)] >= 0;

    /// <summary>This hand's laser is drawn this frame (it crosses an open wheel).</summary>
    public bool LaserShown(bool left) => handLaser[Index(left)];

    /// <summary>The wheel (index) and slice under this hand's laser, -1 none.</summary>
    public int HandPanel(bool left) => handPanel[Index(left)];

    public int HandRow(bool left) => handRow[Index(left)];

    /// <summary>Metres along this hand's aim ray to the wheel it crosses.</summary>
    public float HandDistance(bool left) => handDistance[Index(left)];

    /// <summary>What the slice under this hand's laser would do, and its refusal (None when it would act).</summary>
    public RowAct HandAct(bool left) => handAct[Index(left)];

    public DenyReason HandVerdict(bool left) => handVerdict[Index(left)];

    /// <summary>This hand's laser is on a take or wear slice of the pointed wheel and <paramref name="target"/> is the
    /// pack that wheel is drawn over (the ground pack, or a friend's worn view): the grip is the slice's, never a grab
    /// of that pack behind it (#257, vr.590). A hand at the pack itself is past the wheel and its laser misses it.</summary>
    public bool SliceOverPack(bool left, IInteractible target)
    {
        int h = Index(left);
        var p = panels[PointedPanel];
        return p.Open
            && handPanel[h] == PointedPanel
            && handAct[h] is RowAct.Take or RowAct.Wear
            && (ReferenceEquals(target, p.Ground) || ReferenceEquals(target, p.Visuals));
    }

    /// <summary>Self-test readouts: the last pocket a put went into (-1 none) and the last refusal at a slice.</summary>
    public int LastPut { get; private set; } = -1;

    public DenyReason LastRefusal { get; private set; }

    /// <summary>A take from the carried pack waits (self-test).</summary>
    public bool TakeQueued => queuedPocket >= 0;

    /// <summary>Opening this holding hand's grip puts the item in or fuels: its laser is on such a slice and nothing but
    /// the item's own cast refuses it. BodyInventory's holster gives way (a use under way must still be carried into
    /// a pocket, #147).</summary>
    public bool WouldPut(bool left)
    {
        int h = Index(left);
        var c = Character.localCharacter;
        if (handRow[h] < 0 || c == null || handAct[h] is not (RowAct.Put or RowAct.Fuel))
            return false;
        return Verdict(c, panels[handPanel[h]], handRow[h], left, true, out _) == DenyReason.None;
    }

    /// <summary>This holding hand's laser is on a put or fuel slice that refuses the item
    /// (<see cref="HandVerdict"/> says why): no use may start from a rest there, as at a body slot that refuses (#359:
    /// food pointed at a full pocket was eaten). Not while something other than the item's own cast blocks switching (a
    /// climb): the wheel takes nothing then, and a use can start.</summary>
    public bool Refuses(bool left)
    {
        int h = Index(left);
        var c = Character.localCharacter;
        return handRow[h] >= 0
            && c != null
            && handAct[h] is RowAct.Put or RowAct.Fuel
            && handVerdict[h] != DenyReason.None
            && !BodyInventory.SwitchBlockedBeyondCast(c);
    }

    /// <summary>A friend's worn pack finished the game's hold to open it (<c>Interact_CastFinished</c>, reached by
    /// the social hold): its wheel opens, or <see cref="DenyReason.Occupied"/> when it is drawn in their hand on this
    /// client (its worn view hidden, PackPeerView).</summary>
    public void OpenFor(BackpackOnBackVisuals visuals, Character interactor)
    {
        var wearer = visuals != null ? visuals.character : null;
        if (wearer == null || interactor == null || wearer == interactor)
            return;
        bool left = NearerHand(SocialHands.PackMiddle(visuals));
        if (visuals.view == null || !visuals.view.activeSelf)
        {
            LastRefusal = DenyReason.Occupied;
            // Kept: the finished cast opened nothing (vanilla's wheel is skipped).
            Affordance.DenyKeptAtHand(left, DenyReason.Occupied, default, HintText.PackInTheirHand);
            return;
        }
        forcedPick = new Pick
        {
            Wearer = wearer,
            At = SocialHands.PackMiddle(visuals),
            Id = wearer.refs.view.ViewID,
        };
        forcedUntil = Time.unscaledTime + ForcedHold;
    }

    // ------------------------------------------------------------------ grip hooks

    public bool ClaimPress(in GripHookContext ctx)
    {
        // Only a free hand with its laser on a filled pocket or a Wear slice: a grab target or rock at the hand keeps
        // its grab. The pointed pack itself is none for a hand on its slice (SliceOverPack, PhysicalInteraction.Decide),
        // but any other item or rock at the hand still wins (kept on purpose: a hand closing on a thing it touches means
        // that thing).
        int h = Index(ctx.Left);
        return PackHold.PanelOn
            && ctx.Character == Character.localCharacter
            && !ctx.ThisHandHolds
            && !ctx.TargetAtHand
            && !ctx.HandBusy
            && !PackHold.Instance.Carrying(ctx.Left)
            && handRow[h] >= 0
            && handAct[h] is RowAct.Take or RowAct.Wear;
    }

    public void BeginPress(in GripHookContext ctx)
    {
        if (ctx.Preview)
            return;
        var c = ctx.Character;
        int h = Index(ctx.Left);
        int row = handRow[h];
        if (row < 0 || handPanel[h] < 0)
            return;
        var p = panels[handPanel[h]];
        var why = Verdict(c, p, row, ctx.Left, false, out var act);
        if (act is not (RowAct.Take or RowAct.Wear))
            return;
        if (why != DenyReason.None)
        {
            // Never on to ExpectPickup: Item.Interact unfreezes a pack it refuses to a climber (Item.cs:584-588).
            Refuse(ctx.Left, p, row, why);
            return;
        }
        if (act == RowAct.Wear)
        {
            // Pocketing: the pack goes on the back (OnPickupAccepted, slot 3) and nothing lands in this hand. No
            // takeRow: there is no item to keep on release.
            PhysicalInteraction.ExpectPickup(ctx.Left, p.Ground, pocketing: true);
            return;
        }
        takeRow[h] = row;
        if (p.Carried)
        {
            // Your own pack: it goes back on first (PackCarry row 10), then its pocket item spawns.
            queuedPocket = row;
            queuedLeft = ctx.Left;
            queuedUntil = Time.time + TakeWait;
            PackHold.Instance.TakePending = true;
            return;
        }
        if (p.Visuals != null && p.Visuals.TryGetSpawnedItem((byte)row, out var item))
            PhysicalInteraction.ExpectPickup(ctx.Left, item, OtherHolds(c));
    }

    /// <summary>A take's grip opened. If the hand now holds the item and its laser moved to another slice, the release
    /// is a put there; elsewhere false lets the hand's own release keep, drop or throw it, as a belt draw's.</summary>
    public bool EndPress(in GripHookContext ctx)
    {
        int h = Index(ctx.Left);
        bool onTakeRow = takeRow[h] >= 0 && takeRow[h] == handRow[h];
        takeRow[h] = -1;
        if (!ctx.ThisHandHolds)
            return true;
        return !onTakeRow && TryHeldRelease(ctx);
    }

    public bool TryHeldRelease(in GripHookContext ctx)
    {
        var c = ctx.Character;
        int h = Index(ctx.Left);
        int row = handRow[h];
        if (
            !PackHold.PanelOn
            || !ctx.ThisHandHolds
            || c != Character.localCharacter
            || row < 0
            || handPanel[h] < 0
        )
            return false;
        var p = panels[handPanel[h]];
        if (!p.Open)
            return false;
        var why = Verdict(c, p, row, ctx.Left, false, out var act);
        if (act is not (RowAct.Put or RowAct.Fuel))
            return false;
        // The stow cue's preview: this slice takes the release, refused or not; nothing happens yet.
        if (ctx.Preview)
            return true;
        if (why != DenyReason.None)
        {
            // The item stays in hand.
            Refuse(ctx.Left, p, row, why);
            return true;
        }
        if (act == RowAct.Fuel)
        {
            if (p.Ground != null)
                p.Ground.AddFuel(c);
            else
                p.Wearer.refs.backpackHandler.AddFuelToJetpack(c);
        }
        else
        {
            LastPut = row;
            if (p.Ground != null)
                p.Ground.Stash(c, (byte)row);
            else
                p.Wearer.refs.backpackHandler.StashInBackpack(c, (byte)row);
        }
        Haptics.Play(ctx.Left, HapticVocabulary.Thunk());
        return true;
    }

    // ------------------------------------------------------------------ per frame

    /// <summary>Per frame from the <c>CharacterInput.Sample</c> postfix, after <see cref="PackHold"/>: which wheels
    /// are open, the pointing walk, and the queued take.</summary>
    public void Tick(Character c)
    {
        if (!PackHold.PanelOn || c != Character.localCharacter || c.player == null)
        {
            Reset();
            return;
        }
        TickCarried(c);
        TickPoint(c);
        TickQueuedTake(c);
    }

    /// <summary>Everything closes and forgets (VR off, the setting off, no character).</summary>
    public void Reset()
    {
        panels[CarriedPanel].Close();
        panels[PointedPanel].Close();
        focus.Reset();
        openPick = forcedPick = NoPick;
        for (int h = 0; h < 2; h++)
        {
            point[h].Reset();
            pointPick[h] = NoPick;
            ClearHand(h);
            takeRow[h] = -1;
        }
        ClearQueue();
        PackHold.Instance.OtherOnPanel = false;
        measuredItem = null;
        itemFloor = float.NegativeInfinity;
    }

    private void TickCarried(Character c)
    {
        var p = panels[CarriedPanel];
        var slot = c.player.backpackSlot;
        var visuals =
            c.refs.backpackHandler != null ? c.refs.backpackHandler.activeBackpackVisuals : null;
        // A rocket pack has no pockets: its worn interact lights it (BackpackOnBackVisuals.cs:162-167).
        if (
            !PackHold.Instance.Active
            || slot.IsEmpty()
            || visuals == null
            || slot.backpackType
                is BackpackSlot.BackpackType.None
                    or BackpackSlot.BackpackType.Rocketpack
        )
        {
            p.Close();
            return;
        }
        p.Open = true;
        p.Ground = null;
        p.Wearer = c;
        p.Visuals = visuals;
        p.Wear = false;
        p.Fuel = slot.backpackType == BackpackSlot.BackpackType.Jetpack;
        p.Pockets = Pockets(visuals.slotCount, p.Data);
    }

    private void TickQueuedTake(Character c)
    {
        if (queuedPocket < 0)
            return;
        var hold = PackHold.Instance;
        if (!hold.Active || hold.Carrying(queuedLeft))
        {
            ClearQueue();
            return;
        }
        var visuals =
            c.refs.backpackHandler != null ? c.refs.backpackHandler.activeBackpackVisuals : null;
        if (Time.time > queuedUntil)
        {
            var p = panels[CarriedPanel];
            Refuse(queuedLeft, p, p.Open ? queuedPocket : -1, DenyReason.TooSoon);
            ClearQueue();
            return;
        }
        if (
            Selected(c, PackSlot)
            || visuals == null
            || c.refs.items.lastEquippedSlotTime + EquipCooldown > Time.time
            || !visuals.TryGetSpawnedItem((byte)queuedPocket, out var item)
        )
            return;
        bool left = queuedLeft;
        int pocket = queuedPocket;
        ClearQueue();
        // The slice's verdict again, up to 3 s after the grip's: a last free hotbar pocket filled meanwhile (the other
        // hand's pickup) makes Item.Interact return before any RPC (Item.cs:578-581), a take with no cue.
        var carried = panels[CarriedPanel];
        var why = Verdict(c, carried, pocket, left, false, out var act);
        if (act == RowAct.Take && why != DenyReason.None)
        {
            Refuse(left, carried, carried.Open ? pocket : -1, why);
            return;
        }
        PhysicalInteraction.ExpectPickup(left, item, OtherHolds(c));
    }

    private void ClearQueue()
    {
        queuedPocket = -1;
        PackHold.Instance.TakePending = false;
    }

    /// <summary>The pointing walk for each hand that may point, then which pointed pack's wheel is open.</summary>
    private void TickPoint(Character c)
    {
        var rig = VRRig.Instance;
        float now = Time.unscaledTime;
        var left = FocusHand.None;
        var right = FocusHand.None;
        for (int h = 0; h < 2; h++)
        {
            bool l = h == 0;
            var aim = rig != null ? rig.Aim(l) : null;
            var t = point[h];
            if (aim == null || !CanPoint(c, l))
            {
                t.Reset();
                pointPick[h] = NoPick;
                continue;
            }
            t.Begin();
            WalkPoint(c, h, t, aim.position, aim.forward);
            // Laser rule: the pack the ray hits wins over a held pick still inside its hold angle (re-dwells).
            if (walkRayId >= 0 && walkRayId == walkBest.Id && walkRayId != t.Friend)
            {
                t.Reset();
                t.Begin();
                t.Offer(walkBest.Id, 0f, true);
            }
            t.Step(1f, 0f, true, now); // the pick's dwell, in real seconds
            var pick =
                t.Friend >= 0 && t.Friend == walkBest.Id ? walkBest
                : t.Friend >= 0 && t.Friend == walkHeld.Id ? walkHeld
                : NoPick;
            if (pick.Id >= 0 && t.ArmedFriend == t.Friend)
                pointPick[h] = pick;
            // The tracker's grace keeps the last armed pick a moment after the ray slips off.
            int armed =
                t.ArmedFriend >= 0 && t.ArmedFriend == pointPick[h].Id ? pointPick[h].Id : -1;
            var fh =
                armed < 0
                    ? new FocusHand(-1, 0f, false, OnPointed(h))
                    : new FocusHand(
                        armed,
                        Vector3.Distance(c.Head, pointPick[h].At),
                        !pointPick[h].Blocked && Allowed(c, pointPick[h]),
                        OnPointed(h)
                    );
            if (l)
                left = fh;
            else
                right = fh;
        }
        // A friend's pack opened through the social hold: offered as the nearer hand's pick for a moment.
        if (now < forcedUntil && Live(forcedPick))
        {
            forcedPick.At = PickAt(forcedPick);
            bool l = NearerHand(forcedPick.At);
            pointPick[l ? 0 : 1] = forcedPick;
            var fh = new FocusHand(
                forcedPick.Id,
                Vector3.Distance(c.Head, forcedPick.At),
                Allowed(c, forcedPick),
                OnPointed(l ? 0 : 1)
            );
            if (l)
                left = fh;
            else
                right = fh;
        }
        bool openLive = openPick.Id >= 0 && openPick.Id == focus.Open && Allowed(c, openPick);
        float openDistance = openLive ? Vector3.Distance(c.Head, PickAt(openPick)) : 0f;
        focus.Step(in left, in right, openDistance, openLive, now);
        if (focus.Open < 0)
        {
            openPick = NoPick;
            panels[PointedPanel].Close();
            return;
        }
        if (openPick.Id != focus.Open)
            openPick =
                pointPick[0].Id == focus.Open ? pointPick[0]
                : pointPick[1].Id == focus.Open ? pointPick[1]
                : forcedPick.Id == focus.Open ? forcedPick
                : NoPick;
        Load(panels[PointedPanel], openPick);
    }

    /// <summary>The pointed wheel shows <paramref name="pick"/>'s pack.</summary>
    private void Load(PackPanelState p, Pick pick)
    {
        if (pick.Id < 0 || !Live(pick))
        {
            p.Close();
            return;
        }
        p.Open = true;
        p.Ground = pick.Ground;
        p.Wearer = pick.Wearer;
        p.Wear = pick.Ground != null;
        if (pick.Ground != null)
        {
            if (!ReferenceEquals(visualsOf, pick.Ground))
            {
                visualsOf = pick.Ground;
                groundVisuals = pick.Ground.GetComponent<BackpackVisuals>();
            }
            p.Visuals = groundVisuals;
            p.Fuel = pick.Ground.backpackType == BackpackSlot.BackpackType.Jetpack;
            p.Pockets = Pockets(pick.Ground.slotCount, p.Data);
        }
        else
        {
            var visuals = pick.Wearer.refs.backpackHandler.activeBackpackVisuals;
            p.Visuals = visuals;
            p.Fuel = visuals.backpackType == BackpackSlot.BackpackType.Jetpack;
            p.Pockets = Pockets(visuals.slotCount, p.Data);
        }
    }

    /// <summary>
    /// Per frame from <see cref="PackWheelView"/>'s LateUpdate, after the hands have moved: where each open wheel
    /// hangs, the slice under each hand's laser and what it would do. The grips read the result on their next edge.
    /// </summary>
    public void Pose(Character c)
    {
        var rig = VRRig.Instance;
        if (rig == null || rig.Head == null || c == null)
        {
            ClearHand(0);
            ClearHand(1);
            return;
        }
        var eye = rig.Head.position;
        float textScale = SpatialRuntime.TextScale;
        var carried = panels[CarriedPanel];
        if (carried.Open)
        {
            bool left = PackHold.Instance.CarryLeft;
            var hand = rig.Hand(left);
            if (hand == null)
                carried.Close();
            else
            {
                // The base placement first: the item gate reads it, so a lifted wheel (nearer, wider) never holds
                // itself up.
                var handAt = hand.position.N();
                var forward = rig.Head.forward.N();
                PackPanelPose.Held(
                    handAt,
                    eye.N(),
                    forward,
                    left,
                    textScale,
                    out var pos,
                    out var rot,
                    out carried.Diameter
                );
                float floor = FreeItemFloor(c, left, eye, pos, carried.Diameter * 0.5f);
                if (!float.IsNegativeInfinity(floor))
                    PackPanelPose.Held(
                        handAt,
                        eye.N(),
                        forward,
                        left,
                        textScale,
                        out pos,
                        out rot,
                        out carried.Diameter,
                        floor
                    );
                carried.Position = pos.U();
                carried.Rotation = rot.U();
            }
        }
        var pointed = panels[PointedPanel];
        // A pointed pack destroyed since the last Tick (picked up, despawned) closes now.
        if (
            pointed.Open
            && pointed.Ground == null
            && (pointed.Wearer == null || pointed.Visuals == null)
        )
            pointed.Close();
        if (pointed.Open)
        {
            var center =
                pointed.Ground != null
                    ? pointed.Ground.Center()
                    : pointed.Visuals.transform.position;
            PackPanelPose.AtPack(
                center.N(),
                eye.N(),
                textScale,
                out var pos,
                out var rot,
                out pointed.Diameter
            );
            pointed.Position = pos.U();
            pointed.Rotation = rot.U();
        }
        for (int h = 0; h < 2; h++)
            PickRow(c, rig, h);
        int other = PackHold.Instance.Active ? (PackHold.Instance.CarryLeft ? 1 : 0) : -1;
        PackHold.Instance.OtherOnPanel = other >= 0 && handPanel[other] == CarriedPanel;
    }

    /// <summary>
    /// The floor the carried wheel's lower edge keeps over the item the free hand holds (Core
    /// <see cref="PackPanelPose.ItemFloor"/>), or none. The wheel is drawn over everything, so lying on that item it hid
    /// it (vr.588). Only for an item under the wheel in azimuth and away from the face, and never while it is being
    /// used (Core <see cref="PackPanelPose.ItemFloor"/>). The item is measured once, as it comes into the hand (<see cref="MeasureItem"/>; again for up to
    /// <see cref="RemeasureSeconds"/> while its colliders are off); each frame then costs one point carried through its
    /// transform. While the free hand's laser is on the wheel (last frame's pick)
    /// the floor holds: a wheel that rose with an item aimed at it would run from the laser, and the item that arrives
    /// from a take lands with the laser still on its slice.
    /// </summary>
    private float FreeItemFloor(
        Character c,
        bool carryLeft,
        Vector3 eye,
        System.Numerics.Vector3 panel,
        float panelHalfWidth
    )
    {
        var item = c.data.currentItem;
        bool free = item != null && item is not Backpack && LocalHold.ItemInLeftHand != carryLeft;
        if (!free)
            item = null;
        if (!ReferenceEquals(item, measuredItem))
        {
            measuredItem = item;
            remeasureUntil = Time.unscaledTime + RemeasureSeconds;
        }
        if (
            item != null
            && remeasureUntil > 0f
            && (MeasureItem(item) || Time.unscaledTime > remeasureUntil)
        )
            remeasureUntil = 0f;
        if (handPanel[carryLeft ? 1 : 0] == CarriedPanel)
            return itemFloor;
        // Being used (eaten at the mouth, a use in progress): the item is where the use needs it, not under the wheel.
        if (
            item == null
            || item.isUsingPrimary
            || item.isUsingSecondary
            || PhysicalInteraction.PrimaryAtMouth
        )
            itemFloor = float.NegativeInfinity;
        else
        {
            var centre = HeldItemScale.ToVisual(
                item,
                item.transform.TransformPoint(measuredCentre)
            );
            itemFloor = PackPanelPose.ItemFloor(
                eye.N(),
                centre.N(),
                measuredHalf * HeldItemScale.Factor(item),
                panel,
                panelHalfWidth
            );
        }
        return itemFloor;
    }

    /// <summary>
    /// The held item's drawn box, once: the shared-mesh bounds of its own enabled, visible mesh renderers (not
    /// shadow-only, not under a nested item; particles, lines and trails have no mesh), carried through each renderer's
    /// transform, or its enabled solid colliders' box when the mesh box is over 1.5 times their largest side (then
    /// the mesh is not the item's own shape: the Apple's read 0.68 m on a fist-sized fruit). The same ruler as
    /// vr.588's check. Its centre goes into the item's frame and half its largest side is kept. True when a solid
    /// collider bounded it.
    /// </summary>
    private bool MeasureItem(Item item)
    {
        var mesh = default(Bounds);
        var cols = default(Bounds);
        bool anyMesh = false,
            anyCol = false;
        item.GetComponentsInChildren(measureRenderers);
        foreach (var r in measureRenderers)
        {
            if (
                !r.enabled
                || !r.gameObject.activeInHierarchy
                || r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly
                || r.GetComponentInParent<Item>() != item
            )
                continue;
            Mesh m =
                r is SkinnedMeshRenderer skin ? skin.sharedMesh
                : r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var filter)
                    ? filter.sharedMesh
                : null;
            if (m == null)
                continue;
            var b = m.bounds;
            var toWorld = r.transform.localToWorldMatrix;
            for (int i = 0; i < 8; i++)
            {
                var p = toWorld.MultiplyPoint3x4(
                    b.center
                        + new Vector3(
                            (i & 1) == 0 ? -b.extents.x : b.extents.x,
                            (i & 2) == 0 ? -b.extents.y : b.extents.y,
                            (i & 4) == 0 ? -b.extents.z : b.extents.z
                        )
                );
                if (!anyMesh)
                    mesh = new Bounds(p, Vector3.zero);
                else
                    mesh.Encapsulate(p);
                anyMesh = true;
            }
        }
        item.GetComponentsInChildren(measureColliders);
        foreach (var col in measureColliders)
        {
            if (!col.enabled || col.isTrigger || col.GetComponentInParent<Item>() != item)
                continue;
            if (!anyCol)
                cols = col.bounds;
            else
                cols.Encapsulate(col.bounds);
            anyCol = true;
        }
        measureRenderers.Clear();
        measureColliders.Clear();
        bool bounded = anyCol && (!anyMesh || Largest(mesh) > 1.5f * Largest(cols));
        var box = bounded ? cols : mesh;
        measuredCentre = item.transform.InverseTransformPoint(
            anyMesh || anyCol ? box.center : item.transform.position
        );
        measuredHalf = anyMesh || anyCol ? Largest(box) * 0.5f : 0f;
        return anyCol;

        static float Largest(Bounds b) => Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
    }

    private void PickRow(Character c, VRRig rig, int h)
    {
        bool left = h == 0;
        var aim = rig.Aim(left);
        int was = handRow[h];
        int wasPanel = handPanel[h];
        bool wasActs = was >= 0 && handAct[h] != RowAct.None && handVerdict[h] == DenyReason.None;
        ClearHand(h);
        if (aim == null || !CanPoint(c, left))
        {
            takeRow[h] = -1;
            return;
        }
        float best = float.MaxValue;
        System.Span<float> ups = stackalloc float[MaxRows];
        for (int i = 0; i < panels.Length; i++)
        {
            var p = panels[i];
            // No slices to pick until the view has measured the game's wheel.
            if (!p.Open || p.Rows <= 0 || p.Diameter <= 0f || !PackWheelView.GeometryReady)
                continue;
            int rows = Mathf.Min(p.Rows, MaxRows);
            for (int r = 0; r < rows; r++)
                ups[r] = PackWheelView.SliceUp(p.Slice(r));
            int row = PackWheelLayout.Pick(
                aim.position.N(),
                aim.forward.N(),
                p.Position.N(),
                p.Rotation.N(),
                p.Diameter,
                ups.Slice(0, rows),
                wasPanel == i ? was : -1,
                out bool hit,
                out float distance
            );
            if (!hit || distance >= best)
                continue;
            best = distance;
            handPanel[h] = i;
            handRow[h] = row;
            handDistance[h] = distance;
            handLaser[h] = true;
        }
        if (handRow[h] >= 0)
            handVerdict[h] = Verdict(
                c,
                panels[handPanel[h]],
                handRow[h],
                left,
                false,
                out handAct[h]
            );
        if (takeRow[h] >= 0 && takeRow[h] != handRow[h])
            takeRow[h] = -1;
        // One tick as the laser enters a slice that would act.
        bool acts =
            handRow[h] >= 0 && handAct[h] != RowAct.None && handVerdict[h] == DenyReason.None;
        if (acts && (!wasActs || was != handRow[h] || wasPanel != handPanel[h]))
            Haptics.Play(left, HapticVocabulary.Tick);
    }

    /// <summary>No laser on any wheel this frame (the wheels are hidden under a menu).</summary>
    public void ClearHands()
    {
        ClearHand(0);
        ClearHand(1);
    }

    private void ClearHand(int h)
    {
        handPanel[h] = -1;
        handRow[h] = -1;
        handDistance[h] = 0f;
        handAct[h] = RowAct.None;
        handVerdict[h] = DenyReason.None;
        handLaser[h] = false;
    }

    // ------------------------------------------------------------------ verdicts

    /// <summary>What <paramref name="row"/> would do for the <paramref name="left"/> hand, and why not (decision 10).
    /// <paramref name="pastCast"/>: only what stays after the held item's own cast (<see cref="WouldPut"/>).</summary>
    private static DenyReason Verdict(
        Character c,
        PackPanelState p,
        int row,
        bool left,
        bool pastCast,
        out RowAct act
    )
    {
        act = RowAct.None;
        var item = c.data.currentItem;
        bool carryPack = PackHold.Instance.IsHeldCarry(item);
        bool holds = item != null && !carryPack && LocalHold.ItemInLeftHand == left;
        if (p.IsWearRow(row))
        {
            // A holding hand's release over Wear falls through to its own release. While the pack's own pickup is in
            // flight (Item.Interact's SetActive(false), Item.cs:590, until the master answers or DenyPickupRPC
            // reactivates it, :598-603) a second grip must never send RequestPickup again.
            if (holds || p.Ground == null || !p.Ground.gameObject.activeSelf)
                return DenyReason.None;
            act = RowAct.Wear;
            return PackPanelRules.Wear(
                !c.player.HasEmptySlot(p.Ground.itemID),
                c.data.isClimbing && !p.Ground.UIData.canPocket,
                c.refs.items.lastEquippedSlotTime + EquipCooldown > Time.time
            );
        }
        var selected = c.refs.items.currentSelectedSlot;
        bool blocked = pastCast
            ? BodyInventory.SwitchBlockedBeyondCast(c)
            : BodyInventory.SwitchBlocked(c);
        var blockReason =
            !blocked ? DenyReason.None
            : pastCast ? DenyReason.CantSwitch
            : BodyInventory.BlockReason(c);
        if (p.IsFuelRow(row))
        {
            if (!holds)
                return DenyReason.None;
            act = RowAct.Fuel;
            return PackPanelRules.Fuel(true, selected.IsSome, blocked, blockReason);
        }
        var data = p.Data;
        if (data == null || row >= data.itemSlots.Length)
            return DenyReason.None;
        var slot = data.itemSlots[row];
        bool filled = slot != null && !slot.IsEmpty();
        if (holds)
        {
            act = RowAct.Put;
            return PackPanelRules.Put(
                blocked,
                blockReason,
                item.UIData.canBackpack,
                selected.IsSome,
                FreePocket(data, p.Pockets),
                filled
            );
        }
        if (!filled)
            return DenyReason.None;
        act = RowAct.Take;
        var prefab = slot.prefab;
        bool spawned =
            p.Carried || (p.Visuals != null && p.Visuals.TryGetSpawnedItem((byte)row, out _));
        bool cooling = !p.Carried && c.refs.items.lastEquippedSlotTime + EquipCooldown > Time.time;
        bool switchBlocked = BodyInventory.SwitchBlockedBeyondCast(c);
        return PackPanelRules.Take(
            switchBlocked,
            switchBlocked ? BodyInventory.BlockReason(c) : DenyReason.None,
            c.data.isClimbing,
            prefab.UIData.canPocket,
            OtherHolds(c),
            HotbarFree(c.player),
            c.player.HasEmptySlot(prefab.itemID),
            !spawned || cooling
        );
    }

    /// <summary>The other hand holds an item that is not the Held carry pack: a take pockets (KeepHeldOnPocket).</summary>
    private static bool OtherHolds(Character c) =>
        c.data.currentItem != null && !PackHold.Instance.IsHeldCarry(c.data.currentItem);

    /// <summary>A hotbar pocket is empty (<c>Player.itemSlots</c>, Player.cs:17); the temporary slot does not count.</summary>
    private static bool HotbarFree(Player p)
    {
        foreach (var slot in p.itemSlots)
        {
            if (slot != null && slot.IsEmpty())
                return true;
        }
        return false;
    }

    /// <summary>First empty pocket among the pack's first <paramref name="count"/>, or -1.</summary>
    internal static int FreePocket(BackpackData data, int count)
    {
        if (data == null)
            return -1;
        int n = Mathf.Min(Mathf.Min(count, data.itemSlots.Length), MaxPockets);
        System.Span<bool> filled = stackalloc bool[MaxPockets];
        for (int i = 0; i < n; i++)
            filled[i] = data.itemSlots[i] == null || !data.itemSlots[i].IsEmpty();
        return PackPanelRules.FreePocket(filled, n);
    }

    private static int Pockets(int slotCount, BackpackData data) =>
        data == null ? 0 : Mathf.Clamp(Mathf.Min(slotCount, data.itemSlots.Length), 0, MaxPockets);

    // Kept whatever the cue budget says: the wheel took the grip or release from the item's own use, so its
    // refusal must be seen (cue audit, the pointed-pack rule).
    private void Refuse(bool left, PackPanelState p, int row, DenyReason why)
    {
        LastRefusal = why;
        string text = why == DenyReason.WrongAngle ? HintText.PackFromBehind : null;
        if (p != null && p.Open && row >= 0 && row < p.Rows)
            Affordance.DenyKept(left, p.RowWorld(row), why, default, text);
        else
            Affordance.DenyKeptAtHand(left, why, default, text);
    }

    // ------------------------------------------------------------------ pointing

    /// <summary>This hand may point: tracked, carrying no pack, holding no wall or rope, not holding a caught friend,
    /// whom the pull brings within the wheel's reach (#451), with nothing blocking input (decision 7).</summary>
    private static bool CanPoint(Character c, bool left)
    {
        ref var s = ref VRInput.Hand(left);
        return s.Tracked
            && !PackHold.Instance.Carrying(left)
            && !PhysicalInteraction.WorldGripHolds(left)
            && !SocialHands.Instance.HoldsFriend(left)
            && !c.data.usingWheel
            && BodyInventory.CanDoInput != null
            && BodyInventory.CanDoInput(c);
    }

    /// <summary>The ray of hand <paramref name="h"/> crossed the pointed wheel last frame.</summary>
    private bool OnPointed(int h) => handPanel[h] == PointedPanel;

    /// <summary>The pick may open: still live, and a friend's pack seen from behind
    /// (<see cref="PackDrop.FromBehind"/>, as BackpackOnBackVisuals.IsInteractible, :99-104).</summary>
    private static bool Allowed(Character c, Pick p)
    {
        if (!Live(p))
            return false;
        if (p.Wearer == null)
            return true;
        var visuals = p.Wearer.refs.backpackHandler.activeBackpackVisuals;
        // From the head to the pack's middle, as the grip's pick and SocialPatches.PackPick measure (#411).
        return PackDrop.FromBehind(
            c.Head.N(),
            SocialHands.PackMiddle(visuals).N(),
            visuals.transform.forward.N()
        );
    }

    /// <summary>The stored pick is still a pack to open: a ground pack still lying there, or a wearer still wearing
    /// one whose worn view shows on this client (a modded client hides it while the pack is drawn in their hand).</summary>
    private static bool Live(Pick p)
    {
        if (p.Id < 0)
            return false;
        if (p.Ground != null)
            return p.Ground.itemState == ItemState.Ground;
        if (
            p.Wearer == null
            || p.Wearer.refs.backpackHandler == null
            || !SocialHands.WearsPack(p.Wearer)
        )
            return false;
        var visuals = p.Wearer.refs.backpackHandler.activeBackpackVisuals;
        return visuals != null
            && visuals.isActiveAndEnabled
            && visuals.view != null
            && visuals.view.activeSelf;
    }

    private static Vector3 PickAt(Pick p) =>
        p.Ground != null
            ? p.Ground.Center()
            : SocialHands.PackMiddle(p.Wearer.refs.backpackHandler.activeBackpackVisuals);

    /// <summary>Offers every pack within <see cref="PackDrop.PointSearch"/> of the eye and the hold angle of the aim,
    /// not hidden behind terrain, to <paramref name="t"/>; keeps the smallest-angle one and the tracker's current
    /// pick. A ground pack also passes the game's own interact gate.</summary>
    private void WalkPoint(Character c, int h, ReachOutTracker t, Vector3 from, Vector3 dir)
    {
        walkBest = walkHeld = NoPick;
        walkBestAngle = float.MaxValue;
        walkRayId = -1;
        rayCast = false;
        var eye = c.Head;
        var items = Packs();
        for (int i = 0; i < items.Count; i++)
        {
            var pack = items[i];
            if (pack == null || pack.itemState != ItemState.Ground || !pack.IsInteractible(c))
                continue;
            Offer(
                c,
                h,
                t,
                from,
                dir,
                eye,
                pack,
                new Pick
                {
                    Ground = pack,
                    At = pack.Center(),
                    Id = pack.photonView.ViewID,
                }
            );
        }
        var all = Character.AllCharacters;
        for (int i = 0; i < all.Count; i++)
        {
            var ch = all[i];
            if (
                ch == null
                || ch == c
                || ch.refs.backpackHandler == null
                || !SocialHands.WearsPack(ch)
                || ch.player.backpackSlot.backpackType == BackpackSlot.BackpackType.Rocketpack
            )
                continue;
            var visuals = ch.refs.backpackHandler.activeBackpackVisuals;
            if (
                visuals == null
                || !visuals.isActiveAndEnabled
                || visuals.view == null
                || !visuals.view.activeSelf
            )
                continue;
            Offer(
                c,
                h,
                t,
                from,
                dir,
                eye,
                visuals,
                new Pick
                {
                    Wearer = ch,
                    // Its middle as drawn, not its pivot at the lower rear edge (#411).
                    At = SocialHands.PackMiddle(visuals),
                    Id = ch.refs.view.ViewID,
                }
            );
        }
        if (!rayCast)
        {
            rayCollider[h] = null;
            rayTarget[h] = null;
        }
    }

    /// <summary>The aim ray, once per walk: past the player's own arm, which the ray starts in; a friend's worn pack
    /// still counts and your own is no target.</summary>
    private void CastRay(Character c, int h, Vector3 from, Vector3 dir)
    {
        rayCast = true;
        // shortcut: one ray against solid colliders; a worn pack with only trigger colliders falls back to its angle.
        if (
            HandAim.FirstHit(
                c,
                from,
                dir,
                PackDrop.PointSearch + 1f,
                out var hit,
                QueryTriggerInteraction.Ignore
            )
        )
        {
            if (!ReferenceEquals(hit.collider, rayCollider[h]))
            {
                rayCollider[h] = hit.collider;
                rayTarget[h] = hit.collider.GetComponentInParent<IInteractible>();
            }
        }
        else
        {
            rayCollider[h] = null;
            rayTarget[h] = null;
        }
    }

    /// <summary>The cached pack list (<see cref="packs"/>), rebuilt when it is <see cref="PacksEvery"/> old: a
    /// backpack, alive, not a rocket pack.</summary>
    private List<Backpack> Packs()
    {
        if (Time.unscaledTime - packsAt < PacksEvery)
            return packs;
        packsAt = Time.unscaledTime;
        packs.Clear();
        var items = Item.ALL_ITEMS;
        for (int i = 0; i < items.Count; i++)
        {
            if (
                items[i] is Backpack pack
                && pack != null
                && pack.backpackType != BackpackSlot.BackpackType.Rocketpack
            )
                packs.Add(pack);
        }
        return packs;
    }

    private void Offer(
        Character c,
        int h,
        ReachOutTracker t,
        Vector3 from,
        Vector3 dir,
        Vector3 eye,
        IInteractible target,
        Pick pick
    )
    {
        if ((pick.At - eye).sqrMagnitude > PackDrop.PointSearch * PackDrop.PointSearch)
            return;
        if (!rayCast)
            CastRay(c, h, from, dir);
        // The pack the ray hits is the pick whatever its centre's angle (a big pack seen close). So is the open pack
        // whose wheel the laser rests on, unless the ray hits another pack: the wheel hangs well in front of it
        // (PackPanelPose.AtPack), so a hand on its slices can aim past PointAcquire off its centre and would never arm,
        // nor hold the wheel once the hand that opened it leaves (#257).
        bool onRay =
            ReferenceEquals(rayTarget[h], target)
            || (
                pick.Id == focus.Open
                && OnPointed(h)
                && rayTarget[h] is not (Backpack or BackpackOnBackVisuals)
            );
        float angle = onRay ? 0f : ReachOut.AimDegrees(from.N(), (from + dir).N(), pick.At.N());
        if (angle > PackDrop.PointHold)
            return;
        // A pack with the way open beats one behind rock; one the eye cannot see by its middle or its top is no pick.
        pick.Blocked = !onRay && Occluded(from, pick.At, target);
        if (
            pick.Blocked
            && Occluded(eye, pick.At, target)
            && Occluded(eye, pick.At + (Vector3.up * PackTopRise), target)
        )
            return;
        t.Offer(pick.Id, angle, !pick.Blocked);
        if (onRay)
            walkRayId = pick.Id;
        if (pick.Id == t.Friend)
            walkHeld = pick;
        if (angle < walkBestAngle)
        {
            walkBestAngle = angle;
            walkBest = pick;
        }
    }

    /// <summary>Vanilla's occlusion test (Interaction.cs:257): terrain or map between, unless the hit is the pack.</summary>
    private static bool Occluded(Vector3 from, Vector3 to, IInteractible target)
    {
        var hit = HelperFunctions.LineCheck(
            from,
            to,
            HelperFunctions.LayerType.TerrainMap,
            0f,
            QueryTriggerInteraction.Collide
        );
        return hit.collider != null
            && !ReferenceEquals(hit.collider.GetComponentInParent<IInteractible>(), target);
    }

    private static bool NearerHand(Vector3 at)
    {
        var rig = VRRig.Instance;
        return rig != null
            && rig.LeftHand != null
            && rig.RightHand != null
            && (rig.LeftHand.position - at).sqrMagnitude
                < (rig.RightHand.position - at).sqrMagnitude;
    }

    private static bool Selected(Character c, byte slot)
    {
        var s = c.refs.items.currentSelectedSlot;
        return s.IsSome && s.Value == slot;
    }

    private static int Index(bool left) => left ? 0 : 1;
}
