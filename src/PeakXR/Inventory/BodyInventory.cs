using System;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using UnityEngine;
using NQuaternion = System.Numerics.Quaternion;
using NVector3 = System.Numerics.Vector3;

namespace PeakXR.Inventory;

/// <summary>What a body slot marker shows.</summary>
internal enum SlotLook
{
    Hidden,
    Empty,
    Filled,

    /// <summary>This slot's item is in a hand.</summary>
    Selected,

    /// <summary>The held item sits in the overflow slot: there is no room on the belt.</summary>
    Full,
}

/// <summary>
/// Body-anchored hotbar of the local VR player. Anchors live in tracking space (neck pivot plus a body yaw that
/// ignores head pitch, see <see cref="BodySlotLayout"/>), so they follow the tracked head height and turn but not
/// snap turns or looking down. Draws and holsters are fed to the game as one-frame hotbar key presses
/// (<c>CharacterInput.SelectSlotWasPressed</c>), so <c>CharacterItems.DoSwitching</c> applies every vanilla gate and
/// calls the networked <c>EquipSlot</c>. Grips arrive through <see cref="IGripExtension"/> from
/// <c>interact.physical</c>. With <c>Inventory.PackPanel</c> on, the shoulder's free-hand grip belongs to
/// <see cref="PackHold"/> (the pack into that hand); here it only drops a carried friend, and a held item's release
/// there still stashes or puts the held pack back on.
/// </summary>
internal sealed class BodyInventory : IGripExtension
{
    public static readonly BodyInventory Instance = new();

    /// <summary><c>CharacterItems.lockedFromSwitching</c> getter (CharacterItems.cs:84, private).</summary>
    public static Func<CharacterItems, bool> LockedFromSwitching;

    /// <summary><c>Character.CanDoInput</c> (Character.cs:1754, internal).</summary>
    public static Func<Character, bool> CanDoInput;

    /// <summary>Most anchors a layout has: the hotbar keys plus the two shoulder anchors.</summary>
    public const int MaxSlots = BodySlotLayout.MaxHotbar + 2;
    private const byte PackSlot = 3;
    private const byte OverflowSlot = 250;

    private BodySlot[] slots = BodySlotLayout.Create(
        BodySlotLayout.Belt,
        BodySlotLayout.MaxHotbar,
        0.12f,
        0f
    );
    private readonly NVector3[] anchors = new NVector3[MaxSlots];
    private readonly BodyYaw bodyYaw = new();

    /// <summary>This frame's body yaw (degrees), which every slot's anchor turns with.</summary>
    private float yaw;
    private int revision = -1;
    private int hotbarCount = -1;

    private int pendingKey = -1;
    private int pendingFrame;
    private bool pendingLeft;

    // Per hand (0 left, 1 right).
    private readonly bool[] shoulderGrip = new bool[2];
    private readonly int[] drawSlot = { -1, -1 };
    private readonly bool[] leftDrawSlot = new bool[2];
    private readonly int[] nearSlot = { -1, -1 };
    private readonly SlotIntent[] intent = { new(), new() };
    private readonly NVector3[] lastHand = new NVector3[2];
    private readonly bool[] lastHandOk = new bool[2];
    private readonly StowCue[] stowCue = { new(), new() };

    // This frame's and the last frame's anchors and head level frame (the tracked neck, the head's yaw), for
    // SlotIntent.ReachedIn: whether a hand entering a slot reached in or the slot came onto it. The tracked neck
    // (tracking space) is also the shoulder anchors' pivot and their gate: a shoulder anchor takes only a hand behind
    // it (the gated BodySlotLayout.Find).
    private readonly NVector3[] lastAnchors = new NVector3[MaxSlots];
    private bool anchorsOk;
    private bool lastAnchorsOk;
    private NVector3 headNeck;
    private NVector3 lastHeadNeck;
    private NQuaternion headYaw = NQuaternion.Identity;
    private NQuaternion lastHeadYaw = NQuaternion.Identity;

    private int wheelHand = -1;

    /// <summary>The hand whose shoulder grip opened the backpack wheel (0 left, 1 right), -1 none: the wheel is placed
    /// at it (<c>Inventory.PackPanel</c> off; the stick or the laser picks the pocket).</summary>
    internal int WheelHand => wheelHand;

    /// <summary>Anchors are valid for this frame (VR active, head tracked, feature on).</summary>
    public bool Valid { get; private set; }

    /// <summary>The body slot where the held item would land if its hand opened this frame (the stow ghost), -1 for
    /// none: from the release's own decision (<see cref="UpdateStow"/>). -1 too for a held pack going on the back from
    /// a belt slot, which stows with no slot to show.</summary>
    internal int StowTarget { get; private set; } = -1;

    /// <summary>Stow-start ticks played so far (the self-test counts them).</summary>
    internal int StowTicks { get; private set; }

    /// <summary>Slot-entry ticks played so far on the left and right hand (vr.398 counts them, #398).</summary>
    internal int EntryTicks(bool left) => entryTicks[left ? 0 : 1];

    private readonly int[] entryTicks = new int[2];

    /// <summary>Anchors in the current layout: the game's hotbar slots, then the two shoulder anchors.</summary>
    public int Count => slots.Length;

    public BodySlot Slot(int i) => slots[i];

    /// <summary>A tracked hand is inside this slot.</summary>
    public bool Hovered(int i) => nearSlot[0] == i || nearSlot[1] == i;

    /// <summary>This tracked hand is inside a slot (index 0 is the left hand, as in <see cref="UpdateHand"/>), whether
    /// it means to use it or only hangs there.</summary>
    internal bool HandInSlot(bool left) => Valid && nearSlot[left ? 0 : 1] >= 0;

    /// <summary>This hand is in a slot and means to use it (<see cref="SlotIntent"/>: it reached in, or its grip is
    /// closing): the torso model holds the chest so the slot stays on the shoulder or hip.</summary>
    internal bool HoldsChest(bool left) => Valid && intent[left ? 0 : 1].Holds;

    /// <summary>The slots' tracking-space yaw (degrees), for the self-test.</summary>
    internal float SlotYaw => bodyYaw.Yaw;

    /// <summary>Tracking-space heading the slot faces out along: body yaw plus its place on the arc.</summary>
    public Quaternion Facing(int i) => Quaternion.Euler(0f, bodyYaw.Yaw + slots[i].Heading, 0f);

    /// <summary>Anchor in tracking space (relative to <see cref="VRRig.Origin"/>).</summary>
    public Vector3 Anchor(int i) => anchors[i].U();

    /// <summary>World position of the body slot that holds game slot <paramref name="gameSlot"/>, if the belt is
    /// laid out.</summary>
    public bool SlotWorld(byte gameSlot, out Vector3 world)
    {
        world = default;
        var rig = VRRig.Instance;
        if (!Valid || rig == null || rig.Origin == null)
            return false;
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i].GameSlot != gameSlot)
                continue;
            world = rig.Origin.TransformPoint(Anchor(i));
            return true;
        }
        return false;
    }

    /// <summary>Per-frame update from the <c>CharacterInput.Sample</c> postfix, after <c>interact.physical</c>.</summary>
    public void Tick(Character c, CharacterInput input, float dt)
    {
        var cfg = InventoryConfig.Instance;
        Valid = VRSession.Active && cfg.BodySlots && VRInput.HeadTracked;
        // A draw waits for a put-away still landing (Interact.PutAwayGuard): its RPC would stash what the draw equips.
        if (pendingKey >= 0 && Interact.PutAwayGuard.Pending)
            pendingFrame = Time.frameCount;
        if (pendingKey >= 0 && Time.frameCount - pendingFrame > 1)
        {
            // DoSwitching returned early on one of its gates (mid-use, climbing, cooldown...): say so.
            pendingKey = -1;
            Refuse(pendingLeft, DenyReason.CantSwitch);
        }
        if (!Valid)
        {
            wheelHand = -1;
            shoulderGrip[0] = shoulderGrip[1] = false;
            drawSlot[0] = drawSlot[1] = nearSlot[0] = nearSlot[1] = -1;
            intent[0].Reset();
            intent[1].Reset();
            anchorsOk = lastHandOk[0] = lastHandOk[1] = false;
            bodyYaw.Reset();
            stowCue[0].Reset();
            stowCue[1].Reset();
            StowTarget = -1;
            return;
        }

        UpdateStow(c);
        // One belt slot per game hotbar slot (Player.itemSlots, Player.cs:17), capped at the keys DoSwitching reads.
        UpdateAnchors(
            c.player != null ? c.player.itemSlots.Length : BodySlotLayout.MaxHotbar,
            cfg,
            dt
        );
        UpdateHand(c, 0, dt);
        UpdateHand(c, 1, dt);

        // Hold the game's interact while the shoulder grip that opened the wheel stays closed: the wheel commits the
        // hovered pocket when interact is released (BackpackWheel.Update, BackpackWheel.cs:92).
        if (wheelHand >= 0)
        {
            if (!c.data.usingBackpackWheel)
                wheelHand = -1;
            else
                input.interactIsPressed = true;
        }
    }

    /// <summary>The slots are laid out with no character, for the belt settings at the title (#462): drawn, but no hand
    /// uses them.</summary>
    internal bool Preview { get; private set; }

    /// <summary>Per frame from the settings' preview stage: <paramref name="on"/> while a belt page is on show with no
    /// character, whose <see cref="Tick"/> would place the slots.</summary>
    internal void TickPreview(bool on, float dt)
    {
        var cfg = InventoryConfig.Instance;
        on =
            on
            && Character.localCharacter == null
            && VRSession.Active
            && cfg.BodySlots
            && VRInput.HeadTracked;
        if (on != Preview)
        {
            // Neither the title nor the next level starts from the other's yaw.
            Preview = on;
            anchorsOk = false;
            bodyYaw.Reset();
        }
        if (!on)
            return;
        Valid = false;
        StowTarget = -1;
        nearSlot[0] = nearSlot[1] = -1;
        UpdateAnchors(BodySlotLayout.MaxHotbar, cfg, dt);
    }

    private void UpdateAnchors(int hotbar, InventoryConfig cfg, float dt)
    {
        Array.Copy(anchors, lastAnchors, MaxSlots);
        lastAnchorsOk = anchorsOk;
        lastHeadNeck = headNeck;
        lastHeadYaw = headYaw;
        if (revision != cfg.Revision || hotbar != hotbarCount)
        {
            revision = cfg.Revision;
            hotbarCount = hotbar;
            slots = BodySlotLayout.Create(cfg.Layout, hotbar, cfg.Radius, cfg.Height, cfg.Distance);
            // Indices into the old array mean nothing now.
            nearSlot[0] = nearSlot[1] = drawSlot[0] = drawSlot[1] = -1;
            intent[0].Reset();
            intent[1].Reset();
            lastAnchorsOk = false;
        }
        var headPos = VRInput.HeadPosition.N();
        var headRot = VRInput.HeadRotation.N();
        yaw = bodyYaw.Update(
            Rig.RigDriver.BodyYawInput(headRot, bodyYaw.LookDownPitch),
            BodySlotLayout.HeadPitchDeg(headRot),
            dt
        );
        // Every slot hangs from the player's tracked neck, with the player's own neck settings: the drawn body can stand
        // well off the view (#441, #442). The shoulder anchors' gate sits on it too.
        headNeck = HeadNeck.Point(headPos, headRot, HeadNeck.Offset, 1f);
        headYaw = UnityQuat.YawOnly(headRot);
        for (int i = 0; i < slots.Length; i++)
            anchors[i] = BodySlotLayout.Anchor(headNeck, yaw, slots[i]);
        anchorsOk = true;
    }

    private void UpdateHand(Character c, int hand, float dt)
    {
        ref var state = ref VRInput.Hand(hand == 0);
        int near = -1;
        bool holds = c.data.currentItem != null && LocalHold.ItemInLeftHand == (hand == 0);
        if (state.Tracked)
        {
            // Hysteresis: the slot a hand is in lets go only 10% past its radius, so an edge does not flicker. A holding
            // hand's slot lights exactly as far as a release stows and a rest stops a use, so the light tells the truth.
            int was = nearSlot[hand];
            float r = was >= 0 ? slots[was].Radius * 1.1f : 0f;
            near =
                holds ? FindHeld(hand == 0)
                : was >= 0 && NVector3.DistanceSquared(state.Position.N(), anchors[was]) <= r * r
                    ? was
                : Find(state.Position.N(), 1f);
        }
        if (near >= 0 && near != nearSlot[hand])
        {
            // Tick on entering a slot this free hand can draw from; the holding hand ticks only where a release would
            // stow (UpdateStow), so a refused slot or a fast pass stays quiet (#172, #271).
            // A wall climb refuses a belt draw (ClaimPress), so that slot stays quiet: the grip catches the wall.
            var look = Look(c, near);
            bool climbRefuses = c.data.isClimbing && slots[near].GameSlot != PackSlot;
            if (!holds && !climbRefuses && look is SlotLook.Filled or SlotLook.Full)
            {
                Haptics.Play(hand == 0, HapticVocabulary.Tick);
                entryTicks[hand]++;
            }
        }
        // Only a hand that reached in, or closes its grip, holds the chest: the head carries the slots, and a turn
        // swings them, onto hands that only hang (vr.45b, vr.45c rig run 1).
        var pos = state.Position.N();
        bool reached =
            near >= 0
            && nearSlot[hand] < 0
            && lastHandOk[hand]
            && lastAnchorsOk
            && SlotIntent.ReachedIn(
                new SlotSample(lastHand[hand], lastAnchors[near], lastHeadNeck, lastHeadYaw),
                new SlotSample(pos, anchors[near], headNeck, headYaw),
                dt
            );
        intent[hand].Update(near >= 0, reached, state.Grip);
        lastHand[hand] = pos;
        lastHandOk[hand] = state.Tracked;
        nearSlot[hand] = near;

        // A drawn item may be holstered by the same grip only after the hand has left the slot once.
        int drawn = drawSlot[hand];
        if (drawn >= 0 && !leftDrawSlot[hand] && state.Tracked)
        {
            float r = slots[drawn].Radius * 1.5f;
            leftDrawSlot[hand] =
                NVector3.DistanceSquared(state.Position.N(), anchors[drawn]) > r * r;
        }
    }

    /// <summary>Distance from the nearer tracked hand to an anchor, in metres.</summary>
    public float NearestHandDistance(int i)
    {
        float best = float.MaxValue;
        if (VRInput.Left.Tracked)
            best = Math.Min(best, NVector3.Distance(VRInput.Left.Position.N(), anchors[i]));
        if (VRInput.Right.Tracked)
            best = Math.Min(best, NVector3.Distance(VRInput.Right.Position.N(), anchors[i]));
        return best;
    }

    public SlotLook Look(Character c, int i)
    {
        var slot = slots[i];
        if (c == null || c.player == null)
            return Preview && slot.GameSlot != PackSlot ? SlotLook.Empty : SlotLook.Hidden;
        var selected = c.refs.items.currentSelectedSlot;
        bool holding = c.data.currentItem != null;
        if (slot.GameSlot == PackSlot)
        {
            if (!InventoryConfig.Instance.BackpackOverShoulder)
                return SlotLook.Hidden;
            if (holding && selected.IsSome && selected.Value == PackSlot)
                return SlotLook.Selected;
            return c.player.backpackSlot.IsEmpty() ? SlotLook.Hidden : SlotLook.Filled;
        }
        if (holding && selected.IsSome && selected.Value == OverflowSlot)
            return SlotLook.Full;
        if (holding && selected.IsSome && selected.Value == slot.GameSlot)
            return SlotLook.Selected;
        var itemSlot = c.player.GetItemSlot(slot.GameSlot);
        return itemSlot == null || itemSlot.IsEmpty() ? SlotLook.Empty : SlotLook.Filled;
    }

    private int Find(NVector3 trackingPos, float scale) =>
        BodySlotLayout.Find(trackingPos, anchors, slots, slots.Length, scale, headNeck, yaw);

    /// <summary>The slot this holding hand's release answers at now, -1 for none. One rule for the light, the stow, its
    /// cue and the rest that stops a use (<see cref="BodySlotLayout.FindHeld"/>): they agree at the slot's edge too.</summary>
    private int FindHeld(bool left) =>
        BodySlotLayout.FindHeld(
            VRInput.Hand(left).Position.N(),
            anchors,
            slots,
            slots.Length,
            nearSlot[HandIndex(left)],
            headNeck,
            yaw
        );

    private static int HandIndex(bool left) => left ? 0 : 1;

    // The hotbar keys put the backpack at 3 (Player.cs:47, CharacterItems.cs:794); stay inert if the game changes that.
    private bool Ready(Character c) =>
        Valid
        && c == Character.localCharacter
        && c.player != null
        && c.player.backpackSlot.itemSlotID == PackSlot;

    // ------------------------------------------------------------------ grip hooks

    public bool ClaimPress(in GripHookContext ctx)
    {
        var c = ctx.Character;
        if (!Ready(c))
            return false;
        int i = Find(VRInput.Hand(ctx.Left).Position.N(), 1f);
        if (i < 0)
            return false;
        var slot = slots[i];
        if (slot.GameSlot == PackSlot)
        {
            // A holding hand at the shoulder keeps its own grip: opening it there stashes (TryHeldRelease).
            if (!InventoryConfig.Instance.BackpackOverShoulder || ctx.ThisHandHolds)
                return false;
            // With the panel the pack goes into the hand (PackHold, asked first): only the friend drop stays here.
            return c.data.carriedPlayer != null
                || (!PackHold.PanelOn && !c.player.backpackSlot.IsEmpty());
        }
        var look = Look(c, i);
        // Drawing needs a filled slot whose item is not already in a hand; reaching to an empty slot stays free for
        // grabbing or climbing. The game refuses switches while climbing (CharacterItems.cs:735), so a climbing
        // hand over a slot catches the wall instead. A free hand right on something to grab (its glow) takes that:
        // the front slot sits where a waist-high table's edge is (issue #49).
        return look == SlotLook.Filled
            && !c.data.isClimbing
            && !(ctx.TargetAtHand && !ctx.ThisHandHolds);
    }

    public void BeginPress(in GripHookContext ctx)
    {
        var c = ctx.Character;
        int hand = HandIndex(ctx.Left);
        int i = Find(VRInput.Hand(ctx.Left).Position.N(), 1f);
        if (i < 0)
            return;
        if (slots[i].GameSlot == PackSlot)
        {
            BeginShoulder(c, ctx.Left);
            return;
        }
        if (SwitchBlocked(c))
        {
            Refuse(ctx.Left, BlockReason(c));
            return;
        }
        drawSlot[hand] = i;
        leftDrawSlot[hand] = false;
        PressKey(slots[i].GameSlot, ctx.Left);
        PhysicalInteraction.ExpectItemIn(ctx.Left);
        Haptics.Play(ctx.Left, HapticVocabulary.Thunk());
    }

    public bool EndPress(in GripHookContext ctx)
    {
        int hand = HandIndex(ctx.Left);
        if (shoulderGrip[hand])
        {
            shoulderGrip[hand] = false;
            if (wheelHand == hand)
                wheelHand = -1;
            return true;
        }
        int drawn = drawSlot[hand];
        bool leftSlot = leftDrawSlot[hand];
        drawSlot[hand] = -1;
        if (!ctx.ThisHandHolds)
            return true;
        return OwnGripTaker(ctx, drawn, leftSlot) != null;
    }

    /// <summary>Who takes the holding hand's release of this draw grip (<see cref="EndPress"/> past its early returns,
    /// and its preview in <see cref="UpdateStow"/>), or null to let it drop or throw.</summary>
    private IGripExtension OwnGripTaker(in GripHookContext ctx, int drawn, bool leftSlot)
    {
        // A drawn item let go with its laser on a pocket slice goes in there (PackPanel): this grip is ours, so the
        // held-release hooks are never offered it.
        if (PackPanel.Instance.TryHeldRelease(ctx))
            return PackPanel.Instance;
        // Changed your mind: the drawn item goes back if the grip opens over a slot after leaving it.
        return drawn >= 0 && leftSlot && TryHeldRelease(ctx) ? this : null;
    }

    /// <summary>A release at a body slot (<see cref="ReleaseAt"/>): a refusal keeps the item; a stow holsters it, puts
    /// the held pack back on or stashes it in the worn one. With <see cref="GripHookContext.Preview"/> it only answers.</summary>
    public bool TryHeldRelease(in GripHookContext ctx)
    {
        if (!ctx.ThisHandHolds)
            return false;
        var c = ctx.Character;
        var verdict = ReleaseAt(c, ctx.Left, out int i, out var why);
        if (verdict == SlotRelease.Pass)
            return false;
        if (ctx.Preview)
            return true;
        if (verdict == SlotRelease.Refuse)
        {
            // Vanilla drops overflow and non-pocketable items instead of stowing them (CharacterItems.cs:495); keep
            // them in hand and say no. The wheel refuses the same items (BackpackWheelSlice.cs:84, Item.cs:69).
            Refuse(ctx.Left, why);
            return true;
        }
        var selected = c.refs.items.currentSelectedSlot;
        if (slots[i].GameSlot != PackSlot)
        {
            // Pressing the selected slot again holsters (CharacterItems.cs:794); for the held pack, onto the back.
            PressKey(selected.Value, ctx.Left);
            Haptics.Play(ctx.Left, HapticVocabulary.Thunk());
        }
        else if (selected.Value == PackSlot)
            // The pack itself is in hand: put it back on.
            WearHeldPack(ctx.Left);
        else
        {
            // The wheel's stash path for a worn pack (BackpackWheel.TryStash -> CharacterBackpackHandler.cs:127).
            c.refs.backpackHandler.StashInBackpack(c, (byte)FreePocket(c));
            Haptics.Play(ctx.Left, HapticVocabulary.Thunk());
        }
        return true;
    }

    /// <summary>What letting go of the held item with this hand does now, and at which slot <paramref name="i"/> (-1
    /// none): the one decision the release (<see cref="TryHeldRelease"/>) and the stow cue (<see cref="UpdateStow"/>)
    /// share.</summary>
    private SlotRelease ReleaseAt(Character c, bool left, out int i, out DenyReason why)
    {
        i = -1;
        why = DenyReason.None;
        if (
            c == null
            || c.data.currentItem == null
            || !Ready(c)
            || !InventoryConfig.Instance.HolsterOnRelease
        )
            return SlotRelease.Pass;
        i = FindHeld(left);
        return i < 0 ? SlotRelease.Pass : VerdictAt(c, i, out why);
    }

    /// <summary>The held item's release verdict at slot <paramref name="i"/> (Core <see cref="SlotStow.Verdict"/>).</summary>
    private SlotRelease VerdictAt(Character c, int i, out DenyReason why)
    {
        var item = c.data.currentItem;
        var selected = c.refs.items.currentSelectedSlot;
        var pack = c.player.backpackSlot;
        var f = new StowFacts
        {
            AtShoulder = slots[i].GameSlot == PackSlot,
            OwnSlot = selected.IsSome && selected.Value <= PackSlot,
            CanPocket = item.UIData.canPocket,
            Blocked = SwitchBlocked(c) ? BlockReason(c) : DenyReason.None,
            OverShoulder = InventoryConfig.Instance.BackpackOverShoulder,
            HoldingPack = selected.IsSome && selected.Value == PackSlot,
            PackWorn = !pack.IsEmpty(),
            Rocketpack = pack.backpackType == BackpackSlot.BackpackType.Rocketpack,
            CanBackpack = item.UIData.canBackpack,
        };
        // The pocket lookup reads the worn pack's data: only where a stash could happen.
        f.HasFreePocket = f.AtShoulder && f.PackWorn && FreePocket(c) >= 0;
        return SlotStow.Verdict(f, out why);
    }

    /// <summary>
    /// The stow cue, per frame before the anchors move (the release reads them as they are): a holding hand whose
    /// release this frame would stow (<see cref="PhysicalInteraction.HeldReleaseTaker"/> names this feature, and for
    /// its own draw grip <see cref="OwnGripTaker"/> agrees, or names <see cref="PackHold"/> wearing the carried pack)
    /// ticks once (<see cref="StowCue"/>) and sets <see cref="StowTarget"/>.
    /// </summary>
    private void UpdateStow(Character c)
    {
        int target = -1;
        var rig = VRRig.Instance;
        for (int h = 0; h < 2; h++)
        {
            bool left = h == 0;
            var taker = PhysicalInteraction.HeldReleaseTaker(left, out bool own);
            bool reaches = taker == this;
            if (reaches && own)
            {
                var t = rig != null ? rig.Hand(left) : null;
                var ctx = new GripHookContext(
                    c,
                    left,
                    t != null ? t.position : Vector3.zero,
                    c.data.currentItem,
                    true,
                    preview: true
                );
                // EndPress consumes a shoulder grip's release with no stow.
                reaches =
                    !shoulderGrip[h] && OwnGripTaker(ctx, drawSlot[h], leftDrawSlot[h]) == this;
            }
            var verdict = ReleaseAt(c, left, out int at, out _);
            bool stows = reaches && verdict == SlotRelease.Stow;
            // A carried pack let go at the shoulder goes back on through PackHold's own release, not this one.
            if (taker == PackHold.Instance && PackHold.Instance.WouldWear(c, left))
            {
                stows = true;
                at = FindHeld(left);
            }
            if (stowCue[h].Update(stows, at >= 0))
            {
                Haptics.Play(left, HapticVocabulary.Tick);
                StowTicks++;
            }
            if (stows)
                target = TargetSlot(c, at);
        }
        StowTarget = target;
    }

    /// <summary>The body slot a stow at slot <paramref name="at"/> shows its ghost in: where the item lands.</summary>
    private int TargetSlot(Character c, int at)
    {
        if (slots[at].GameSlot == PackSlot)
            return at;
        // A belt stow has an own slot (SlotStow.Verdict): the key press puts the item back there, whichever slot the
        // hand is in.
        var s = c.refs.items.currentSelectedSlot;
        // The held pack goes on the back, which has no belt slot to show.
        if (s.Value == PackSlot)
            return -1;
        return s.Value < hotbarCount ? s.Value : at;
    }

    /// <summary>Opening this hand's grip here answers for the held item: a body slot (<see cref="TryHeldRelease"/>) or a
    /// backpack wheel slice under its laser that would take it (<see cref="PackPanel.WouldPut"/>). Such a place wins over any use the hand would start by resting here, even when the slot
    /// then refuses the item, whose refusal comes on release: the player reached for the belt, and the item stays theirs
    /// (#147).</summary>
    /// <param name="starting">A use of your own could start here, so a wheel slice that refuses the item counts too
    /// (<see cref="PackPanel.Refuses"/>, #359). One under way is not lost to a laser that brushes such a slice.</param>
    internal bool TakesHeld(Character c, bool left, bool starting = false) =>
        PackPanel.Instance.WouldPut(left)
        || (starting && PackPanel.Instance.Refuses(left))
        || HeldSlot(c, left) >= 0;

    /// <summary>The slot a release of this holding hand would answer at, -1 for none. None either while something other
    /// than the item's own cast blocks switching (a climb, a rope): a stow would be refused, so the slot gives way and a
    /// use can start there.</summary>
    internal int HeldSlot(Character c, bool left)
    {
        if (
            c == null
            || c.data.currentItem == null
            || !Ready(c)
            || !InventoryConfig.Instance.HolsterOnRelease
            || SwitchBlockedBeyondCast(c)
        )
            return -1;
        int i = FindHeld(left);
        if (i < 0 || slots[i].GameSlot != PackSlot)
            return i;
        var selected = c.refs.items.currentSelectedSlot;
        return
            InventoryConfig.Instance.BackpackOverShoulder
            && (!c.player.backpackSlot.IsEmpty() || (selected.IsSome && selected.Value == PackSlot))
            ? i
            : -1;
    }

    /// <summary>What a release at <see cref="HeldSlot"/> <paramref name="i"/> would say: the refusal
    /// <see cref="VerdictAt"/> (Core <see cref="SlotStow.Verdict"/>) gives for this item, None when it stows or
    /// passes.</summary>
    internal DenyReason StowRefusal(Character c, int i) =>
        VerdictAt(c, i, out var why) == SlotRelease.Refuse ? why : DenyReason.None;

    // ------------------------------------------------------------------ actions

    private void BeginShoulder(Character c, bool left)
    {
        int hand = HandIndex(left);
        shoulderGrip[hand] = true;

        // Hotbar 4 while carrying drops the carried friend (CharacterItems.cs:821).
        if (c.data.carriedPlayer != null)
        {
            PressKey(PackSlot, left);
            Haptics.Play(left, HapticVocabulary.Thunk());
            return;
        }
        if (c.player.backpackSlot.IsEmpty())
            return;

        var visuals = c.refs.backpackHandler.activeBackpackVisuals;
        var type = c.player.backpackSlot.backpackType;
        // A worn rocket pack has no pockets: its interact lights it. Never light it by reaching over the shoulder.
        if (
            visuals == null
            || type == BackpackSlot.BackpackType.Rocketpack
            || c.data.usingWheel
            || CanDoInput == null
            || !CanDoInput(c)
        )
        {
            Refuse(left, DenyReason.CantSwitch);
            return;
        }
        // Same call the worn pack's own interaction makes (BackpackOnBackVisuals.cs:162): opens the wheel.
        visuals.Interact_CastFinished(c);
        if (c.data.usingBackpackWheel)
        {
            wheelHand = hand;
            Haptics.Play(left, HapticVocabulary.Thunk());
        }
    }

    private static int FreePocket(Character c)
    {
        var visuals = c.refs.backpackHandler.activeBackpackVisuals;
        return visuals == null
            ? -1
            : PackPanel.FreePocket(
                BackpackReference.GetFromEquippedBackpack(c).GetData(),
                visuals.slotCount
            );
    }

    /// <summary>The <paramref name="left"/> hand is at the shoulder pack anchor, as far out as a release there answers
    /// (<see cref="FindHeld"/>): where <see cref="PackHold"/> takes the pack off and puts it back on. Not gated by
    /// <c>Inventory.BackpackOverShoulder</c>: a carried pack always goes back on there.</summary>
    internal bool AtPackAnchor(bool left)
    {
        var c = Character.localCharacter;
        if (c == null || !Ready(c))
            return false;
        int i = FindHeld(left);
        return i >= 0 && slots[i].GameSlot == PackSlot;
    }

    /// <summary>The pack held in hand (slot 3 selected) goes back on: hotbar 4 again, vanilla <c>EquipSlot(None)</c>
    /// (CharacterItems.cs:794). The caller checks <see cref="SwitchBlocked"/> and says no itself.</summary>
    internal void WearHeldPack(bool left) => PressPackKey(left);

    /// <summary>Hotbar 4 for the pack carry's switches (<see cref="PackHold"/>): <c>EquipSlot(3)</c> into the hand or
    /// <c>EquipSlot(None)</c> back on.</summary>
    internal void PressPackKey(bool left) => PressKey(PackSlot, left);

    // ------------------------------------------------------------------ helpers

    /// <summary>The <c>CharacterItems.DoSwitching</c> gates (CharacterItems.cs:735), checked up front for feedback.</summary>
    internal static bool SwitchBlocked(Character c)
    {
        var item = c.data.currentItem;
        return (item != null && (item.progress > 0f || item.lastFinishedCast + 0.1f > Time.time))
            || SwitchBlockedBeyondCast(c);
    }

    /// <summary>The gates of <see cref="SwitchBlocked"/> that stay after the held item's own cast has ended.</summary>
    internal static bool SwitchBlockedBeyondCast(Character c)
    {
        return !c.data.fullyConscious
            || (CanDoInput != null && !CanDoInput(c))
            || (LockedFromSwitching != null && LockedFromSwitching(c.refs.items))
            || c.data.isClimbing
            || c.data.isRopeClimbing
            || c.data.currentStickyItem != null
            || c.input.itemSwitchBlocked;
    }

    private void PressKey(int key, bool left)
    {
        pendingKey = key;
        pendingFrame = Time.frameCount;
        pendingLeft = left;
    }

    /// <summary>Hotbar key press for <c>SelectSlotWasPressed</c>: true once for the pending key, within two frames.</summary>
    public bool ConsumeKey(CharacterInput input, int key)
    {
        if (
            pendingKey != key
            || Time.frameCount - pendingFrame > 1
            || input.itemSwitchBlocked
            || Interact.PutAwayGuard.Pending
        )
            return false;
        var c = Character.localCharacter;
        if (c == null || c.input != input)
            return false;
        pendingKey = -1;
        return true;
    }

    /// <summary>Hand-lock cue: two short pulses instead of a silent failure (IC-05).</summary>
    /// <summary>Why <see cref="SwitchBlocked"/> holds: climbing (CharacterItems.cs:735-741), mid-use or just used
    /// (the cooldown at :72-84), else a generic busy state.</summary>
    internal static DenyReason BlockReason(Character c)
    {
        if (c.data.isClimbing || c.data.isRopeClimbing)
            return DenyReason.NotWhileClimbing;
        var item = c.data.currentItem;
        if (item != null && (item.progress > 0f || item.lastFinishedCast + 0.1f > Time.time))
            return DenyReason.TooSoon;
        return DenyReason.CantSwitch;
    }

    /// <summary>The body slots' "no": the shared denied cue with its reason when ui.affordance runs, else one long
    /// pulse at Alert (no pattern runtime without it, and a double pulse would read as an ALARM pair).</summary>
    internal static void Refuse(bool left, DenyReason reason)
    {
        if (Affordance.Enabled)
        {
            Affordance.DenyAtHand(left, reason);
            return;
        }
        Haptics.Play(left, HapticVocabulary.Rumble(0.5f, 0.18f), HapticPriority.Alert);
    }
}
