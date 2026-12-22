using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;

namespace PeakXR.Inventory;

/// <summary>
/// Your own pack carried in one VR hand (#257), beside an item in the other. The pack never leaves
/// <c>backpackSlot</c>, so weight, jetpack, reconnect and death read it as vanilla does: the carry is Held (slot 3
/// selected, the pack the game's held item, in the carrying hand) or Worn (the pack stays worn, the other hand holds
/// an item, a <see cref="PackStandIn"/> is drawn at the carrying hand). Core <see cref="PackCarry"/> decides each frame;
/// this sends the vanilla calls: hotbar 4 for the switches and the wear, <c>DropItemFromSlotRPC(3)</c> for a Worn drop.
/// A carry starts over the shoulder or at the pack's belt slot (this extension's grip), on a ground pack's pickup
/// (<see cref="PickedUp"/>), or on held X (slot 3 selected by the player).
/// </summary>
internal sealed class PackHold : IGripExtension
{
    public static readonly PackHold Instance = new();

    private const byte PackSlot = 3;
    private const byte TempSlot = 250;

    /// <summary>After a wear the game still shows slot 3 selected for a frame or two: held X does not start a carry
    /// again in that time.</summary>
    private const float RestartGuard = 0.5f;

    private readonly PackCarry carry = new();
    private readonly PackStandIn standIn = new("PeakXR_PackStandIn");
    private bool packWasSelected;
    private float suppressStartUntil = float.NegativeInfinity;
    private Vector3 lastStandIn;

    // The stand-in's last drawn pose and pack, for a drop (DropPoint); false while only the hand is known.
    private Quaternion lastStandInRot = Quaternion.identity;
    private Backpack lastStandInPack;
    private bool lastStandInDrawn;

    /// <summary>The frame a release line was written (#443), so the Tick edge does not repeat a hook's line.</summary>
    private int releaseNoteFrame = -1;

    /// <summary>VR is on and <c>Inventory.PackPanel</c> is on: the carry and the game wheel copies in the world replace the HUD wheel.</summary>
    public static bool PanelOn =>
        Installed && VRSession.Active && InventoryConfig.Instance.PackPanel;

    /// <summary>inventory.vr finished its Install: with the feature off or failed (its patches undone), every pack
    /// path stays vanilla, the wheel included.</summary>
    internal static bool Installed { get; set; }

    /// <summary>Where the last drop from the carry was let go: the centre of the pack's box upright there, before the
    /// push out of the body (flat, the stand-in's drawn centre; over the hand without one), so the push reads like
    /// with like against <see cref="LastDropBox"/>; the stand-in's centre or the hand when no box was cleared
    /// (self-test readout, vr.590).</summary>
    internal Vector3 LastDropFrom { get; private set; }

    /// <summary>The last drop's spawn box in the world, the pack's colliders upright at the cleared spawn; empty at
    /// the origin when that drop cleared none (self-test readout, vr.590: read against the live pack's colliders).</summary>
    internal static Bounds LastDropBox { get; private set; }

    /// <summary>A carry runs.</summary>
    public bool Active => carry.Active;

    /// <summary>The carrying hand is the left one (only while <see cref="Active"/>).</summary>
    public bool CarryLeft => carry.Left;

    /// <summary>The carrying hand: 0 left, 1 right, -1 no carry.</summary>
    public int CarryHand => carry.Hand;

    /// <summary>A carry may start outside this extension's grip: it can only go back on at a body slot, which needs the
    /// body slots. Without them a ground pack is simply worn and held X stays vanilla.</summary>
    private static bool CanCarry => PanelOn && InventoryConfig.Instance.BodySlots;

    /// <summary>This hand carries the pack, Held or Worn: <c>GripToggle</c> latches it.</summary>
    public bool Carrying(bool left) => carry.Active && carry.Left == left;

    /// <summary>The carried pack's prefab, or null.</summary>
    public Backpack CarryPrefab
    {
        get
        {
            var c = Character.localCharacter;
            return carry.Active && c != null && c.player != null
                ? c.player.backpackSlot.prefab as Backpack
                : null;
        }
    }

    /// <summary>A take from the carried wheel waits for the pack to go Worn and its item to spawn (PackPanel).</summary>
    public bool TakePending
    {
        get => carry.TakePending;
        set => carry.TakePending = value;
    }

    /// <summary>The other hand's laser is on the carried pack's wheel (PackPanel): the pack stays Worn.</summary>
    public bool OtherOnPanel { get; set; }

    /// <summary>Self-test readouts: the last act, the last refusal and the hotbar-4 presses the carry sent.</summary>
    public CarryAct LastAct { get; private set; }

    public DenyReason LastRefusal { get; private set; }
    public int Presses { get; private set; }

    /// <summary>The Held carry's pack: a carry runs, slot 3 is selected and <paramref name="item"/> is that pack. Not a
    /// held item a second item must be pocketed beside: the other hand's pickup goes into that hand (decision 5).</summary>
    public bool IsHeldCarry(Item item)
    {
        var c = Character.localCharacter;
        return carry.Active
            && item != null
            && item is Backpack
            && c != null
            && item == c.data.currentItem
            && Selected(c, PackSlot);
    }

    /// <summary>During a carry the pack itself lands in the carrying hand and anything else in the other one, whatever
    /// the pending hand says (an item grabbed beside a Held pack replaces it as the held item).</summary>
    public void ArrivalHand(Item item, ref bool left)
    {
        var c = Character.localCharacter;
        if (!carry.Active || item == null || c == null)
            return;
        left = item is Backpack && Selected(c, PackSlot) ? carry.Left : !carry.Left;
    }

    /// <summary>The carried pack arrived in the carrying hand with that grip closed since the carry began (a Worn
    /// carry switched to Held, <see cref="CarryAct.PressToHeld"/>): its release drops or throws it.</summary>
    public bool ArmsArrival(Item item, bool left) =>
        Carrying(left) && carry.GripSeen && item is Backpack;

    /// <summary>The master accepted a pickup into slot 3 (<c>OnPickupAccepted(3)</c>) that the <paramref name="left"/>
    /// hand asked for: the carry starts in that hand if its grip is still closed on it and it holds nothing.</summary>
    public void PickedUp(bool left)
    {
        var c = Character.localCharacter;
        if (
            !CanCarry
            || carry.Active
            || c == null
            || c.data.isClimbingAnything
            || !PhysicalInteraction.StillGrabbing(left)
            || (c.data.currentItem != null && LocalHold.ItemInLeftHand == left)
        )
            return;
        Start(left, true, c.data.currentItem == null);
    }

    /// <summary>A pass-out in Worn armed the pack's drop within 10 s (<c>DropAllItems</c> prefix); consumes it
    /// either way.</summary>
    public bool ConsumePassOutDrop() => carry.PassOutDrop(Time.time);

    /// <summary>Where the armed pass-out drop spawns (<see cref="DropPoint"/>): asked only once the drop is sent, so a
    /// refused one clears and logs nothing.</summary>
    public Vector3 PassOutDropPoint() => DropPoint(0.25f, true);

    /// <summary>Ends the carry with nothing sent and drops a pass-out arm (VR stop).</summary>
    public void End() => End(false);

    /// <summary>Ends the carry with nothing sent; <paramref name="wore"/>: a held release put the pack back on, so held
    /// X cannot restart a carry before that key lands.</summary>
    public void End(bool wore)
    {
        carry.End();
        carry.Disarm();
        if (wore)
            suppressStartUntil = Time.time + RestartGuard;
        Cleanup();
    }

    // ------------------------------------------------------------------ grip hooks

    public bool ClaimPress(in GripHookContext ctx)
    {
        // Only a free hand at the pack's own places, previews included (its open-hand hint): a ground pack's glow stays
        // the normal pickup's, and at an item position the grip draws the item.
        var c = ctx.Character;
        return PanelOn
            && !carry.Active
            && !ctx.ThisHandHolds
            && c == Character.localCharacter
            && c.player != null
            && !c.player.backpackSlot.IsEmpty()
            && c.data.carriedPlayer == null
            && BodyInventory.Instance.TakesPack(ctx);
    }

    public void BeginPress(in GripHookContext ctx)
    {
        if (ctx.Preview)
            return;
        var c = ctx.Character;
        var why = StartRefusal(c);
        if (why != DenyReason.None)
        {
            Refuse(ctx.Left, why);
            return;
        }
        Start(ctx.Left, true, c.data.currentItem == null);
        Haptics.Play(ctx.Left, HapticVocabulary.Thunk());
    }

    /// <summary>Why a claimed grip would not take the pack off now, None when it does: for <see cref="BeginPress"/> and
    /// the cell that shows it beforehand.</summary>
    internal static DenyReason StartRefusal(Character c) =>
        PackCarryRules.Start(
            c.data.isClimbingAnything,
            BodyInventory.SwitchBlocked(c),
            BodyInventory.BlockReason(c)
        );

    /// <summary>The grip that took the pack opened. Its Held release never reaches <see cref="TryHeldRelease"/> (the hand's
    /// action stays Extension, PhysicalInteraction offers held-release hooks only to other grips), so the zone wear is
    /// here; elsewhere false lets the hand's own release drop or throw the pack. Worn: <see cref="Tick"/> answers.</summary>
    public bool EndPress(in GripHookContext ctx)
    {
        // The carry already ended with the grip still closed (pass-out, a climb, put away, the slot emptied): the
        // claim just lets go.
        if (!Carrying(ctx.Left))
            return true;
        var c = ctx.Character;
        if (!PackSelected(c))
            return true;
        return ctx.ThisHandHolds && HeldInZone(ctx.Left, ctx.HeldItem) && WearInZone(c, ctx.Left);
    }

    /// <summary>A grab-held (ground pickup, held X, regrip) Held carry opened in the wear zone: it goes back on (a
    /// <see cref="GripHookContext.Preview"/> only answers that it would).</summary>
    public bool TryHeldRelease(in GripHookContext ctx) =>
        ctx.ThisHandHolds
        && HeldInZone(ctx.Left, ctx.HeldItem)
        && (ctx.Preview || WearInZone(ctx.Character, ctx.Left));

    /// <summary>Opening this hand now would wear its carried pack: the test <see cref="EndPress"/> and
    /// <see cref="TryHeldRelease"/> pass before <see cref="WearInZone"/>, which then wears unless switching is blocked.
    /// For BodyInventory's stow cue, so it ticks exactly when this release wears.</summary>
    internal bool WouldWear(Character c, bool left) =>
        HeldInZone(left, c.data.currentItem) && !BodyInventory.SwitchBlocked(c);

    /// <summary>Opening this hand now puts its pack, carried beside an item, back on: <see cref="PackCarry"/>'s Worn
    /// release in the wear zone, which no grip hook sees.</summary>
    internal bool WouldWearWorn(Character c, bool left) =>
        Carrying(left) && !PackSelected(c) && carry.GripSeen && InWearZone(c, left);

    /// <summary>Where this hand's pack, carried beside an item, goes back on when let go: one test for the release and its
    /// cue. Over an item position only a slow release wears, as in <see cref="HeldInZone"/>.</summary>
    private static bool InWearZone(Character c, bool left)
    {
        if (BodyInventory.Instance.AtPackAnchor(left))
            return true;
        var pack = c.player.backpackSlot.prefab;
        return pack != null
            && BodyInventory.Instance.AtItemPosition(left)
            && !PhysicalInteraction.AtThrowSpeed(left, pack);
    }

    /// <summary>This hand carries <paramref name="held"/> as the Held pack, in the wear zone: where both releases reach
    /// <see cref="WearInZone"/>. Over an item position a throw stays a throw: <see cref="EndPress"/> is asked before the
    /// throw gate, and a pack swung forward passes the belt.</summary>
    private bool HeldInZone(bool left, Item held) =>
        Carrying(left)
        && IsHeldCarry(held)
        && (
            BodyInventory.Instance.AtPackAnchor(left)
            || (BodyInventory.Instance.AtItemPosition(left) && !PhysicalInteraction.ThrowsNow(left))
        );

    private bool WearInZone(Character c, bool left)
    {
        bool blocked = BodyInventory.SwitchBlocked(c);
        // Both hooks reach here only in the zone (HeldInZone): EndPress's own grip and TryHeldRelease's grab-held.
        NoteRelease(left, "held, hook", blocked ? "refused: switching is blocked" : "wear", true);
        if (blocked)
        {
            // The pack stays in hand and the carry with it.
            Refuse(left, BodyInventory.BlockReason(c));
            return true;
        }
        BodyInventory.Instance.WearHeldPack(left);
        Presses++;
        Haptics.Play(left, HapticVocabulary.Thunk());
        LastAct = CarryAct.Wear;
        End(wore: true);
        return true;
    }

    /// <summary>One line per carried-pack release (#443): where the controller was against the shoulder anchors and the
    /// back gate, so a drop that should have worn shows why. The gate's distance is printed from the tracked neck
    /// (<c>neck</c>), which BodyInventory.UpdateAnchors hangs every slot from, and from the drawn chest (<c>chest</c>,
    /// tracked neck + ChestFromView), which shows how far the body stood off the view. Once a release.</summary>
    private void NoteRelease(bool left, string carry, string outcome, bool inZone)
    {
        releaseNoteFrame = Time.frameCount;
        var inv = BodyInventory.Instance;
        // Tracking space, as the anchors.
        var hand = VRInput.Hand(left).Position;
        var neck = HeadNeck
            .Point(VRInput.HeadPosition.N(), VRInput.HeadRotation.N(), HeadNeck.Offset, 1f)
            .U();
        var toBody = Quaternion.Inverse(Quaternion.Euler(0f, inv.SlotYaw, 0f));
        // x right, y up, z forward along the slots' heading.
        var off = toBody * (hand - neck);
        float l = float.PositiveInfinity,
            r = float.PositiveInfinity;
        for (int i = 0; i < inv.Count; i++)
        {
            var s = inv.Slot(i);
            if (!s.Back)
                continue;
            float d = Vector3.Distance(hand, inv.Anchor(i));
            if (s.Offset.X < 0f)
                l = d;
            else
                r = d;
        }
        var body = Vector3.zero;
        var chest = Vector3.zero;
        var rig = VRRig.Instance;
        if (rig != null && rig.Origin != null)
        {
            body = toBody * rig.Origin.InverseTransformVector(Rig.RigDriver.BodyFromView);
            chest = toBody * rig.Origin.InverseTransformVector(Rig.RigDriver.ChestFromView);
        }
        // BodySlotLayout.Ahead from each neck.
        float aheadNeck = off.z;
        float aheadChest = off.z - chest.z;
        Plugin.Log.LogInfo(
            System.FormattableString.Invariant(
                $"[inventory] t{Time.unscaledTime:0.00} pack release ({carry}, {(left ? "left" : "right")} hand): {outcome}; in the wear zone {inZone}; ahead neck {aheadNeck:0.00} chest {aheadChest:0.00} m (gate <= {BodySlotLayout.BackGateForward:0.00}); shoulder anchors L {l:0.00} R {r:0.00} m (catch {BodySlotLayout.BackRadius * BodySlotLayout.ReleaseReach:0.00}); hand from the tracked neck f{off.z:0.00} r{off.x:0.00} u{off.y:0.00} m; body-view f{body.z:0.00} r{body.x:0.00}, chest-view f{chest.z:0.00} r{chest.x:0.00}"
            )
        );
    }

    // ------------------------------------------------------------------ per frame

    /// <summary>Per frame in VR, after <see cref="BodyInventory"/> (the <c>CharacterInput.Sample</c> postfix).</summary>
    public void Tick(Character c)
    {
        if (c.player == null)
            return;
        bool packSelected = PackSelected(c);
        float now = Time.time;
        // Held X: the player selected slot 3 with no carry running, the pack comes into the hand as a Held carry.
        // Only on the edge, so a pack a release kept (its carry never ended) or one just worn does not start again.
        if (
            !carry.Active
            && packSelected
            && !packWasSelected
            && now >= suppressStartUntil
            && CanCarry
        )
        {
            bool left = LocalHold.ItemInLeftHand;
            Start(left, PhysicalInteraction.GripClosed(left), true);
        }
        packWasSelected = packSelected;
        if (!carry.Active)
        {
            if (LocalHold.PackHand != 0 || standIn.Showing)
                Cleanup();
            return;
        }

        bool left0 = carry.Left;
        var slot = c.player.backpackSlot;
        var ui = slot.prefab != null ? slot.prefab.UIData : null;
        var selected = c.refs.items.currentSelectedSlot;
        var move = c.refs.movement;
        var frame = new CarryFrame
        {
            SlotFilled = !slot.IsEmpty(),
            PackSelected = packSelected,
            SelectedNone = selected.IsNone,
            OtherHolds = c.data.currentItem != null && !packSelected,
            TempBusy = Selected(c, TempSlot) || !c.player.GetItemSlot(TempSlot).IsEmpty(),
            GripClosed = PhysicalInteraction.GripClosed(left0),
            InZone = InWearZone(c, left0),
            OtherOnPanel = OtherOnPanel,
            Climbing = c.data.isClimbingAnything,
            CarryingFriend = c.data.carriedPlayer != null,
            Conscious = c.data.fullyConscious,
            Gate = PanelOn,
            SwitchBlocked = BodyInventory.SwitchBlocked(c) || move.rocketLit || move.rocketActive,
            CanDrop = ui == null || ui.canDrop,
            CanPocket = ui == null || ui.canPocket,
            ReleaseToDrop = InteractConfig.Instance.ReleaseToDrop,
            Now = now,
        };
        // #443: the Held release edge (PackCarry.Decide's PackSelected branch, PackCarry.cs:187-195): the game's own release
        // ran this frame and the carry survived it (throw, drop, keep, hand-off, a belt slot), so no hook wore it.
        bool heldRelease = carry.GripSeen && !frame.GripClosed && frame.PackSelected;
        var act = carry.Step(in frame);
        if (heldRelease && carry.Active && !carry.GripSeen && releaseNoteFrame != Time.frameCount)
            NoteRelease(
                left0,
                "held, release edge",
                System.FormattableString.Invariant(
                    $"not worn (throw {PhysicalInteraction.ThrowPending}, switch blocked {frame.SwitchBlocked}, ReleaseToDrop {frame.ReleaseToDrop})"
                ),
                frame.InZone
            );
        if (act is CarryAct.Wear or CarryAct.Drop or CarryAct.RefuseDrop)
            NoteRelease(
                left0,
                "worn",
                System.FormattableString.Invariant($"{act} (ReleaseToDrop {frame.ReleaseToDrop})"),
                frame.InZone
            );
        if (act != CarryAct.None)
            LastAct = act;
        switch (act)
        {
            case CarryAct.Wear:
                Haptics.Play(left0, HapticVocabulary.Thunk());
                break;
            case CarryAct.Drop:
                DropFromSlot(c, DropPoint(0.25f, false));
                break;
            case CarryAct.DropBelow:
                DropFromSlot(c, DropPoint(-0.2f, false));
                break;
            case CarryAct.RefuseDrop:
                Refuse(left0, DenyReason.CantDrop);
                break;
            case CarryAct.PressToWorn:
                BodyInventory.Instance.PressPackKey(left0);
                Presses++;
                break;
            case CarryAct.PressToHeld:
                BodyInventory.Instance.PressPackKey(left0);
                PhysicalInteraction.ExpectItemIn(left0);
                Presses++;
                break;
            case CarryAct.None:
            case CarryAct.End:
            default:
                break;
        }
        if (!carry.Active)
        {
            Cleanup();
            return;
        }
        LocalHold.PackHand = !packSelected ? (byte)(left0 ? 1 : 2) : (byte)0;
    }

    /// <summary>Per frame from <see cref="PackWheelView"/>'s LateUpdate, before it poses the carried wheel, so the two
    /// move in the same frame: the local stand-in at the carrying hand in Worn; hidden in Held, where the real pack is
    /// drawn. Remembers where it is for a drop.</summary>
    internal void PoseStandIn(Character c)
    {
        if (!carry.Active || c == null || c.player == null)
        {
            standIn.Hide();
            return;
        }
        bool left = carry.Left;
        var prefab = c.player.backpackSlot.prefab as Backpack;
        var driver = AvatarPoseDriver.Of(c);
        if (
            !PackSelected(c)
            && prefab != null
            && driver != null
            && driver.PackWorldPose(left, prefab, out var pos, out var rot)
        )
        {
            standIn.Show(prefab, pos, rot);
            lastStandIn = pos;
            lastStandInRot = rot;
            lastStandInPack = prefab;
            lastStandInDrawn = true;
            return;
        }
        standIn.Hide();
        var rig = VRRig.Instance;
        var hand = rig != null ? rig.Hand(left) : null;
        if (hand != null)
        {
            lastStandIn = hand.position;
            lastStandInDrawn = false;
        }
    }

    /// <summary>
    /// Where a pack let go from the carry spawns: upright, as the game spawns a slot's item, with its centre where the
    /// stand-in was drawn and its bottom clear of the ground (Core <see cref="PackStrap.DropRoot"/>). The root of a
    /// stand-in laid over past the strap's cap is up to 0.8 m from its centre, and the pack spawned upright there
    /// filled another place, in the ground or the body (vr.590: no pack lay near the stand-in after a pass-out).
    /// Without a drawn stand-in, <paramref name="handRise"/> m over the hand as before. Either way it is then moved out
    /// of the dropper's body and the ground (<see cref="Clear"/>); on a <paramref name="passOut"/> also off what that
    /// drop spawns next. Once a drop, not per frame.
    /// </summary>
    private Vector3 DropPoint(float handRise, bool passOut)
    {
        LastDropFrom = lastStandIn;
        LastDropBox = default;
        var c = Character.localCharacter;
        var pack =
            lastStandInPack != null ? lastStandInPack
            : c != null && c.player != null ? c.player.backpackSlot.prefab as Backpack
            : null;
        var at = lastStandIn + (Vector3.up * handRise);
        if (lastStandInDrawn && lastStandInPack != null)
            at = DrawnRoot(at);
        if (c == null || pack == null)
            return at;
        var from = LastDropFrom;
        var placed = Clear(c, pack, at, ref from, passOut);
        LastDropFrom = from;
        return placed;
    }

    private Vector3 DrawnRoot(Vector3 fallback)
    {
        if (!BoxOf(ItemHoldInfo.PackFeet(lastStandInPack), out var min, out var max))
            return fallback;
        var drawnCentre = lastStandIn + (lastStandInRot * ((min + max) * 0.5f));
        LastDropFrom = drawnCentre;
        // The dropped pack's colliders (held and ground both, ItemHoldInfo.PackDropFeet) are not centred where the held
        // mesh is: that box is centred on the drawn centre, so the pack lands where it was seen.
        BoxOf(ItemHoldInfo.PackDropFeet(lastStandInPack), out min, out max);
        // Down from the drawn centre, never from above: a branch or a ledge over the carry is not the ground.
        float ground = Physics.Raycast(
            drawnCentre,
            Vector3.down,
            out var hit,
            3f,
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        )
            ? hit.point.y
            : float.NegativeInfinity;
        // Upright (no turn) with no centre offset: the root is the drawn centre less the box's centre, raised over
        // the ground under it.
        var at = PackStrap
            .DropRoot(
                (drawnCentre - ((min + max) * 0.5f)).N(),
                System.Numerics.Quaternion.Identity,
                System.Numerics.Vector3.Zero,
                min.y,
                ground
            )
            .U();
        Plugin.Log.LogInfo(
            $"[inventory] pack drop from the carry at {at} (drawn centre {drawnCentre}, ground {ground:0.00})"
        );
        return at;
    }

    // The shapes Clear keeps the pack off (the dropper's body, and on a pass-out the items it drops), filled once a
    // drop (nothing kept between drops); grown by Append.
    private static readonly List<Collider> bodyColliders = new();
    private static BodyShape[] bodyShapes = new BodyShape[32];

    /// <summary>
    /// The upright spawn <paramref name="at"/> moved out of <paramref name="c"/>'s own colliders and the ground (Core
    /// <see cref="PackSpawn.Spawn{TGround, TWorld}"/>, #257): at the stand-in's place it sat in the carrying arm's capsule or a
    /// slope, and the new pack was thrown out at 3.7-5.7 m/s in its first physics step (vanilla's held drop ignores
    /// the dropper for 0.5 s instead, CharacterItems.cs:416, which holds only where the master simulates the pack). The
    /// box is every solid collider the pack spawns with (<see cref="ItemHoldInfo.PackDropFeet"/>), pushed flat the way out that
    /// needs the least push and leaves it clear of the world (<see cref="PackSpawn.Spawn{TGround, TWorld}"/>, <see cref="WorldProbe"/>),
    /// then lifted over any corner's ground. On a <paramref name="passOut"/> it is also kept off the held item and the
    /// belt items that drop right after it (<see cref="PassOutItemShapes"/>).
    /// </summary>
    /// <param name="from">Set to the box's centre at <paramref name="at"/>, unpushed, when there is a box.</param>
    private static Vector3 Clear(
        Character c,
        Backpack pack,
        Vector3 at,
        ref Vector3 from,
        bool passOut
    )
    {
        var feet = ItemHoldInfo.PackDropFeet(pack);
        if (!BoxOf(feet, out var min, out var max))
            return at;
        from = at + ((min + max) * 0.5f);
        int body = BodyShapes(c);
        int count = passOut ? PassOutItemShapes(c, body) : body;
        var ground = new AvatarPoseDriver.FeetProbe(feet);
        var world = default(WorldProbe);
        var placed = PackSpawn
            .Spawn(
                ref ground,
                ref world,
                at.N(),
                min.N(),
                max.N(),
                bodyShapes,
                count,
                PackSpawn.Away(
                    c.Center.N(),
                    (at + ((min + max) * 0.5f)).N(),
                    c.data.lookDirection_Flat.N()
                ),
                out float pushed,
                out float lifted,
                out int searches,
                out int refused
            )
            .U();
        LastDropBox = new Bounds(placed + ((min + max) * 0.5f), max - min);
        Plugin.Log.LogInfo(
            System.FormattableString.Invariant(
                $"[inventory] pack drop cleared to {placed} from {at}: pushed {pushed:0.00} m off {body} body colliders and {count - body} shapes the pass-out drops after it ({searches} searches, {refused} ways in the world), lifted {lifted:0.00} m (box {min} to {max})"
            )
        );
        return placed;
    }

    /// <summary>The drop's world check (<see cref="PackSpawn.IWorldProbe"/>): terrain and map geometry, the masks the
    /// ground probe reads (<c>HelperFunctions.terrainMapMask</c>, HelperFunctions.cs:27). A box query meets a mesh
    /// collider's surface only, so the line from the let-go centre finds a box pushed wholly inside a rock.</summary>
    private readonly struct WorldProbe : PackSpawn.IWorldProbe
    {
        public bool Blocked(
            System.Numerics.Vector3 from,
            System.Numerics.Vector3 min,
            System.Numerics.Vector3 max
        )
        {
            var centre = ((min + max) * 0.5f).U();
            return Physics.Linecast(
                    from.U(),
                    centre,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                )
                || Physics.CheckBox(
                    centre,
                    // Never inside out: a non-positive extent would leave only the line to test (#257).
                    Vector3.Max(((max - min) * 0.5f).U(), new Vector3(0.005f, 0.005f, 0.005f)),
                    Quaternion.identity,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                );
        }
    }

    /// <summary>The box round <paramref name="corners"/> (item frame); false for none.</summary>
    private static bool BoxOf(Vector3[] corners, out Vector3 min, out Vector3 max)
    {
        min = max = default;
        if (corners.Length == 0)
            return false;
        min = max = corners[0];
        foreach (var p in corners)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        return true;
    }

    /// <summary>The local body's solid colliders as capsules in the world (spheres and boxes as their bounding
    /// sphere), from the start of <see cref="bodyShapes"/>.</summary>
    private static int BodyShapes(Character c) => AddShapes(c, 0);

    /// <summary>Appends <paramref name="root"/>'s solid colliders as capsules (spheres and boxes as their bounding
    /// sphere) after the first <paramref name="n"/> shapes.</summary>
    private static int AddShapes(Component root, int n)
    {
        bodyColliders.Clear();
        root.GetComponentsInChildren(false, bodyColliders);
        foreach (var col in bodyColliders)
            if (!col.isTrigger && col.enabled)
                Append(col is CapsuleCollider cap ? Capsule(cap) : Sphere(col.bounds), ref n);
        return n;
    }

    /// <summary>Adds <paramref name="s"/> at <paramref name="n"/>; <see cref="bodyShapes"/> grows when full.</summary>
    private static void Append(BodyShape s, ref int n)
    {
        if (n == bodyShapes.Length)
            System.Array.Resize(ref bodyShapes, n * 2);
        bodyShapes[n++] = s;
    }

    /// <summary>What the pass-out's <c>DropAllItems</c> spawns after the pack, as shapes after the body's (#257): the
    /// held item at its held pose (DropItemRpc, CharacterItems.cs:327; it is no child of the body, and its colliders
    /// stay solid while held, Item.cs:780), then each belt slot's item, upright, where vanilla puts it (Core
    /// <see cref="PackSpawn.PassOutSlotSpawn"/>, CharacterItems.cs:315-339). A pack spawned in one was thrown out at
    /// 4.2 m/s.</summary>
    private static int PassOutItemShapes(Character c, int n)
    {
        var held = c.data.currentItem;
        var sel = c.refs.items.currentSelectedSlot;
        bool heldDrops = false;
        if (held != null && sel.IsSome)
        {
            var s = c.player.GetItemSlot(sel.Value);
            heldDrops = s != null && (s.prefab == null || s.prefab.UIData.canDrop);
        }
        if (heldDrops)
        {
            // The pose driver may have moved the held item since the last physics sync; the RPC sends its transform.
            Physics.SyncTransforms();
            n = AddShapes(held, n);
        }
        // The Bodypart vanilla reads as GetBodypart(Hip) (Character.cs:501).
        var hip = c.refs.hip;
        if (hip == null)
            return n;
        var hipPos = hip.transform.position.N();
        var hipForward = hip.transform.forward.N();
        int sent = 0;
        // Vanilla's order and skips: slots 2..0, a !canDrop item sends nothing, every other slot stacks the next.
        for (int i = 2; i >= 0; i--)
        {
            var s = c.player.GetItemSlot((byte)i);
            if (s == null || (s.prefab != null && !s.prefab.UIData.canDrop))
                continue;
            // The held item's slot is emptied by its own drop (DropItemRpc, :435) before this loop.
            bool spawns = !s.IsEmpty() && !(heldDrops && sel.Value == i);
            if (spawns && ItemHoldInfo.SpawnBox(s.prefab, out var box))
                Append(
                    Sphere(
                        new Bounds(
                            PackSpawn.PassOutSlotSpawn(hipPos, hipForward, heldDrops, sent).U()
                                + box.center,
                            box.size
                        )
                    ),
                    ref n
                );
            sent++;
        }
        return n;
    }

    private static BodyShape Capsule(CapsuleCollider cap)
    {
        var t = cap.transform;
        var scale = t.lossyScale;
        var axis =
            cap.direction == 0 ? Vector3.right
            : cap.direction == 1 ? Vector3.up
            : Vector3.forward;
        float along = Mathf.Abs(Vector3.Dot(scale, axis));
        float across =
            cap.direction == 0 ? Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z))
            : cap.direction == 1 ? Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z))
            : Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y));
        float radius = cap.radius * across;
        float half = Mathf.Max(0f, (cap.height * 0.5f * along) - radius);
        var mid = t.TransformPoint(cap.center);
        var dir = t.TransformDirection(axis);
        return new BodyShape((mid - (dir * half)).N(), (mid + (dir * half)).N(), radius, false);
    }

    private static BodyShape Sphere(Bounds b) =>
        new(b.center.N(), b.center.N(), b.extents.magnitude, false);

    private void Start(bool left, bool gripClosed, bool otherEmpty)
    {
        carry.Begin(left, Time.time, gripClosed, otherEmpty);
        // The readouts show this carry only, not an earlier one's last act.
        LastAct = CarryAct.None;
        LastRefusal = DenyReason.None;
        var rig = VRRig.Instance;
        var hand = rig != null ? rig.Hand(left) : null;
        if (hand != null)
            lastStandIn = hand.position;
        lastStandInDrawn = false;
    }

    private void Cleanup()
    {
        // The carry ended: the next carry's strap solve starts with no lay side or turn of this one.
        var driver =
            Character.localCharacter != null ? AvatarPoseDriver.Of(Character.localCharacter) : null;
        if (driver != null)
            driver.ForgetGround();
        LocalHold.PackHand = 0;
        standIn.Hide();
    }

    private void Refuse(bool left, DenyReason why)
    {
        LastRefusal = why;
        BodyInventory.Refuse(left, why);
    }

    /// <summary>A Worn pack let go: <c>DropItemFromSlotRPC(3)</c> to All (CharacterItems.cs:349-369), as
    /// <c>DropAllItems</c> sends it.</summary>
    internal static void DropFromSlot(Character c, Vector3 at) =>
        c.refs.items.photonView.RPC("DropItemFromSlotRPC", RpcTarget.All, PackSlot, at);

    private static bool PackSelected(Character c) =>
        Selected(c, PackSlot) && c.data.currentItem is Backpack;

    private static bool Selected(Character c, byte slot)
    {
        var s = c.refs.items.currentSelectedSlot;
        return s.IsSome && s.Value == slot;
    }
}
