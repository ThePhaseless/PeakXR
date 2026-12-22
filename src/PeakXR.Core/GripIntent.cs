namespace PeakXR.Core;

/// <summary>What lies within reach of a hand when its grip closes.</summary>
public enum GrabCandidate
{
    None,

    /// <summary>A world item that would go through the pickup path.</summary>
    Item,

    /// <summary>Any other interactible: rope, vine, piton handle, luggage...</summary>
    Interactible,
}

public enum GripPressAction
{
    None,
    GrabItem,
    GrabInteractible,

    /// <summary>The free hand joins the held item: two-hand hold.</summary>
    SecondHand,
    Climb,

    /// <summary>The holding hand closes again on its own item (ready to throw).</summary>
    Regrip,

    /// <summary>Fallback: the game's normal interact on whatever the head or pointing hand aims at.</summary>
    Interact,

    /// <summary>
    /// Another feature (body slots, social reach) claimed this grip through the extension hook; it runs the
    /// action itself. Only the free hand joining the held item outranks a claim, and never a hand whose laser is on a
    /// backpack wheel slice that would take or wear (<see cref="GripContext.OnPanelRow"/>).
    /// </summary>
    Extension,
}

public enum GripReleaseAction
{
    Keep,
    Throw,
    Drop,

    /// <summary>The release belongs to an extension, e.g. holstering the held item into a body slot.</summary>
    Extension,
}

/// <summary>Where a grip's fallback interact takes its target from, set once at the press
/// (<see cref="GripIntent.FallbackPick"/>).</summary>
public enum PickSource
{
    /// <summary>Nothing: no target glowed for this grip.</summary>
    None,

    /// <summary>The hand's own aim.</summary>
    Hand,

    /// <summary>The head's look, while no free hand aims at anything.</summary>
    Head,
}

/// <summary>What becomes of the distant line a fist closed on before it pointed (<see cref="GripIntent.LateLine"/>).</summary>
public enum LineStep
{
    Wait,
    Drop,
    Refuse,
}

/// <summary>What the game did with an accepted pickup, so the hand that asked gets the cue that says so
/// (<see cref="GripIntent.PickupAnswer"/>).</summary>
public enum PickupCue
{
    /// <summary>In a pocket, or in the hand that asked: the success tick.</summary>
    Success,

    /// <summary>Equipped over the item that was in hand: a notice, the item in hand changed.</summary>
    Swapped,

    /// <summary>Dropped behind the hip (pockets full while climbing): the refusal.</summary>
    Dropped,
}

/// <summary>State of one hand and its surroundings at the moment its grip closes.</summary>
public struct GripContext
{
    public bool PhysicalGrab;
    public bool PhysicalClimb;
    public GrabCandidate Candidate;
    public bool NearClimbable;

    /// <summary>The character holds an item (in either hand).</summary>
    public bool HoldingItem;

    /// <summary>This hand is the one holding it.</summary>
    public bool ThisHandHolds;

    /// <summary>This hand is on or right by the held item's body (its colliders' surface).</summary>
    public bool NearHeldItem;

    /// <summary>This hand is at the held item's off-hand grip point (its <c>Hand_L</c>/<c>Hand_R</c>): a join
    /// even beside rock or a line.</summary>
    public bool AtSecondGrip;

    /// <summary>This hand is right at the held item's second grip point, within the grab radius (tighter than
    /// <see cref="AtSecondGrip"/>'s reach): the one place a pointing hand still joins the item.</summary>
    public bool AtSecondGripTight;

    /// <summary>The hand's grab candidate is the target its pointed aim hits.</summary>
    public bool CandidateIsAimed;

    /// <summary>The interactible candidate is a climb handle (a piton or pickaxe), held by the free hand only.</summary>
    public bool CandidateIsHandle;

    /// <summary>Metres from the hand to that handle, and to the probed rock (infinity when none was probed): the
    /// hand closes on whichever is nearer.</summary>
    public float HandleDistance,
        RockDistance;

    public Handedness HeldHandedness;

    /// <summary>The game holds the held item in both hands (it is not <c>rightHandOnly</c>), so a free hand may
    /// join it whatever <see cref="HeldHandedness"/> says.</summary>
    public bool HeldBothHandsInGame;

    /// <summary>The held item is a backpack, hanging from its strap (#257): no free hand joins it.</summary>
    public bool HeldStrapCarry;

    /// <summary>This hand's laser is on a backpack wheel slice that would take or wear (#257): the grip is the slice's,
    /// never a join.</summary>
    public bool OnPanelRow;

    /// <summary>
    /// An extension (inventory slot, social target) wants this press. Independent of the physical toggles,
    /// since extensions have their own settings.
    /// </summary>
    public bool ExtensionClaim;

    /// <summary>The body is already on a wall or in the air: a wall in reach wins over a loose item, so a
    /// hand reaching for a hold never picks up an item lying on the ledge instead.</summary>
    public bool BodyClimbing;

    /// <summary>The body is on a wall (the game's wall climb, not a rope, vine or handle): a grip that catches
    /// nothing presses nothing.</summary>
    public bool OnWall;

    /// <summary>The body flies or falls free: not grounded, and not on a wall, rope, vine or handle. A grip that
    /// catches nothing yet is a catch the body may still fly into (a rescue-hook pull, a fall past a face), as the
    /// flat game's held climb button catches the first wall in reach (CharacterClimbing.cs:582).</summary>
    public bool Airborne;

    /// <summary>The hold probe found rock the game would let this hand grab, not just something in the grip
    /// sphere. A hand that holds an item climbs only on such a hold.</summary>
    public bool HoldConfirmed;

    /// <summary>The hand is in the pointing pose (<see cref="GripIntent.IsPointing"/>). Any grip with the finger off
    /// the trigger reads as this, so on its own it decides nothing.</summary>
    public bool Pointing;

    /// <summary>What the hand's aim ray hits within the game's interact reach.</summary>
    public AimedTarget Aimed;

    /// <summary>This arm reaches for a friend and points within <see cref="PalmReach.PassDegrees"/> of them: it passes the held
    /// item on the way (#149). The reach's own, far wider cone would refuse ordinary joins.</summary>
    public bool ReachingOut;

    /// <summary>An open hand's aim armed a loose item within the game's reach and in sight of the eyes (#270).</summary>
    public bool PointedItem;

    /// <summary>Pointing at an item taker: a deliberate aim with the item it takes in hand, which beats a
    /// climbable in reach and a body-slot claim (only those).</summary>
    public readonly bool PointedAtTaker => Pointing && Aimed == AimedTarget.ItemTaker;
}

/// <summary>What a pointing hand's aim ray hits within the game's interact reach.</summary>
public enum AimedTarget
{
    None,

    /// <summary>Something interactible that does not depend on the held item.</summary>
    Other,

    /// <summary>A target that takes the interact only because of the held item (the scout statue with an
    /// amulet, a skeleton with the Book of Bones): nobody climbs while offering it.</summary>
    ItemTaker,
}

/// <summary>
/// Whether a grip's release may drop or throw the item in that hand. Only an item the grip closed on, or one the
/// hand already held when it closed: an item that arrives in a hand whose grip is already closed (a hotbar or
/// wheel select, a friend's hand-over, a game equip) needs a fresh close before a release lets it go, so a player
/// who happens to be gripping never loses it.
/// </summary>
public static class ReleaseArming
{
    /// <summary>The grip closes: whatever the hand holds, or then grabs, is the grip's.</summary>
    public static bool OnPress() => true;

    /// <summary>An item arrived in this hand.</summary>
    /// <param name="gripClosed">The hand's grip was closed when it arrived.</param>
    /// <param name="action">What that grip is doing.</param>
    /// <param name="isTheGrabbedItem">It is the item that grip's pickup reached for: its own grab, or the item
    /// the game's interact picked up for a grip that fell back to it.</param>
    public static bool OnArrive(bool gripClosed, GripPressAction action, bool isTheGrabbedItem) =>
        !gripClosed
        || action == GripPressAction.Extension
        || ((action is GripPressAction.GrabItem or GripPressAction.Interact) && isTheGrabbedItem);
}

/// <summary>
/// Decides what a grip press or release means. The rules keep hands independent and allow only one held
/// item: a free hand may join the held item, climb or interact, and a second item it grabs goes to the pockets.
/// </summary>
public static class GripIntent
{
    public static GripPressAction OnPress(in GripContext c)
    {
        // The free hand joins the held item at its second grip, or on its body when nothing else is at the hand:
        // a chain, rope, ledge or item there wins over brushing the item (VR run 51's chain grab joined the
        // launcher instead).
        // A pointing hand whose aim finds an interactible is aiming at it, not joining the item, unless it sits
        // right on the item's second grip (VR run 66: a hand pointing at the statue joined the held amulet).
        bool aimsElsewhere = c.Pointing && c.Aimed != AimedTarget.None && !c.AtSecondGripTight;
        // An item that works one-handed is joined near its second grip only when no world interactible is at the
        // hand, or right on the grip (MP run 14, #96: the airport passport's second grip, 0.25 m wide, took the left
        // hand's grip on the kiosk). A two-handed item needs the join, so it keeps the wider grip.
        bool interactibleWins =
            c.Candidate == GrabCandidate.Interactible
            && c.HeldHandedness != Handedness.TwoHanded
            && !c.AtSecondGripTight;
        // Nor a hand stretched at a friend, passing it: the friend is what it aims at, and HandsFull says why not (#149).
        bool reachWins =
            c.ReachingOut && c.HeldHandedness != Handedness.TwoHanded && !c.AtSecondGripTight;
        // A laser on a backpack wheel slice takes the slice, even right at the held item (#257, vr.588).
        if (
            c.HoldingItem
            && !c.ThisHandHolds
            && !c.OnPanelRow
            && ItemHoldTable.AcceptsSecondHand(
                c.HeldHandedness,
                c.HeldBothHandsInGame,
                c.HeldStrapCarry
            )
            && !reachWins
            && (
                (c.AtSecondGrip && !aimsElsewhere && !interactibleWins)
                // A hand closing on the item's body joins it unless it points at a taker: a scripted or relaxed
                // grip reads as pointing, and whatever lies past the item must not steal the join (vr.14).
                || (
                    c.NearHeldItem
                    && c.Candidate == GrabCandidate.None
                    && !c.NearClimbable
                    && !(c.PointedAtTaker && !c.AtSecondGripTight)
                )
            )
        )
            return GripPressAction.SecondHand;

        // Nobody climbs with a pointed finger: a pointed aim at a target that takes it beats a climb or a body-slot
        // claim, but not the hand's own grab candidate, whose path (a world hold, its progress, its refusals)
        // is the interact itself (the airport kiosk, run 52).
        if (c.PointedAtTaker)
        {
            // The hand already on the taker grabs it there; some other interactible at the hand is not what
            // it points at (vr66: an unrelated candidate at the pointing hand).
            if (c.PhysicalGrab && c.Candidate == GrabCandidate.Interactible && c.CandidateIsAimed)
                return GripPressAction.GrabInteractible;
            if (c.PhysicalGrab && c.Candidate == GrabCandidate.Item && !c.HoldingItem)
                return GripPressAction.GrabItem;
            return GripPressAction.Interact;
        }

        if (c.ExtensionClaim)
            return GripPressAction.Extension;
        // The item hand on a piton or handle keeps its item: no hang, and no wall catch on the rock behind it
        // either, which would put the item away (VR run 59). The press is a Regrip, refused with HandsFull.
        // Only when the hand is closing on the handle itself: on rock nearer than the handle the climb wins as in
        // vanilla, which puts the item away (CharacterClimbing.cs:584).
        if (
            c.ThisHandHolds
            && c.CandidateIsHandle
            && c.HandleDistance <= c.RockDistance + HandleDepth
        )
            return GripPressAction.Regrip;
        // Tightening the grip on a held item is never a climb attempt (climbing puts the item away, and a sticky one
        // falls, CharacterItems.cs:498): the holding hand climbs only when it is on a real hold, as a falling
        // player catching the wall.
        bool mayClimb = c.PhysicalClimb && c.NearClimbable && (!c.ThisHandHolds || c.HoldConfirmed);
        if (c.BodyClimbing && mayClimb && c.Candidate != GrabCandidate.Interactible)
            return GripPressAction.Climb;

        if (c.PhysicalGrab)
        {
            // The item under a free hand, the one its glow shows: picked up, or pocketed while the other hand holds
            // one (Item.Interact, Item.cs:578-591). Before a climb on the ground too (issue #13: the glowing item of a
            // free hand by a wall was a climb, which failed without a word).
            if (c.Candidate == GrabCandidate.Item && !c.ThisHandHolds)
                return GripPressAction.GrabItem;
            // The hand that holds an item never hangs from a climb handle: the free hand does (vanilla keeps the
            // item while hanging, ClimbHandle.cs:54-67, CharacterClimbing.cs:660-667).
            if (
                c.Candidate == GrabCandidate.Interactible
                && !(c.ThisHandHolds && c.CandidateIsHandle)
            )
                return GripPressAction.GrabInteractible;
        }

        if (mayClimb)
            return GripPressAction.Climb;
        if (c.ThisHandHolds)
            return GripPressAction.Regrip;
        // A climber's hand that missed the next hold is no interact button: pressed on whatever the head or a
        // pointing hand aimed at, it picked up items in view instead of catching the wall. It gets the hold's refusal.
        // In the air it is a catch the body may still fly into (vr.251: closed just short of the wall a hook pull
        // carried it to, it pressed interact and never caught).
        if (c.PhysicalClimb && (c.OnWall || c.Airborne))
            return GripPressAction.None;
        // Every rule above (hand reach, climbs, claims, takers) wins first.
        return c.PhysicalGrab && c.PointedItem && !c.BodyClimbing
            ? GripPressAction.GrabItem
            : GripPressAction.Interact;
    }

    /// <summary>Whether a grip's fallback interact may take a rope, vine or climb handle. While hands take climbables by
    /// reach (PhysicalGrab on), one only the head ray hovers is out of reach and stays untaken; a pointed pick is a
    /// deliberate aim and still takes it, and with PhysicalGrab off the gaze grab is the only rope grab (#281: an empty
    /// fist climbed a rope 2.6 m off that the head looked at).</summary>
    public static bool FallbackTakesClimbable(bool physicalGrab, bool handAimed) =>
        !physicalGrab || handAimed;

    /// <summary>The hand whose target the game's hover follows before a press: 0 left, 1 right, -1 the head. With a
    /// target at both, the dominant hand's.</summary>
    public static int HoverHand(bool left, bool right, bool leftHanded) =>
        left && (!right || leftHanded) ? 0
        : right ? 1
        : -1;

    /// <summary>What a fallback interact takes, the rule behind its glow too (#429): nothing while the game cannot take
    /// an interact (<paramref name="ready"/>), else what the hand aims at, else the head's item, unless the other free
    /// hand has a target: that one glows then, and the head's does not.</summary>
    public static PickSource FallbackPick(bool ready, bool handAims, bool otherHandAims) =>
        !ready ? PickSource.None
        : handAims ? PickSource.Hand
        : otherHandAims ? PickSource.None
        : PickSource.Head;

    /// <summary>Whether the glow the game put on its hover is held off. <paramref name="settled"/>: the game has lit the
    /// pick it holds now; until then it changes the glow itself next frame, so the state stays.</summary>
    public static bool HeadGlowOff(bool settled, bool takeable, bool off) =>
        settled ? !takeable : off;

    /// <summary>A release this fast is a throw the game takes (hand throws on, an item that may be dropped and
    /// thrown): the extensions are not asked for it, since holstering or stashing is a slow, placed release (issue #83:
    /// an underhand toss let go over the front belt slot was holstered). Their release hook acts as it claims, so the
    /// caller checks this first and passes <see cref="OnRelease"/> no claim.</summary>
    public static bool Throws(
        bool canDrop,
        bool canThrow,
        float speed,
        float throwSpeed,
        bool throwEnabled
    ) => canDrop && canThrow && throwEnabled && speed >= throwSpeed;

    /// <summary>Whether a release of the hand's own grip goes to the held-release hooks (a body slot, a pack): only an
    /// item grip that does not <see cref="Throws"/>. One gate for the release and its per-frame stow preview.</summary>
    public static bool ReleaseOffersHooks(GripPressAction action, bool throws) =>
        action is GripPressAction.GrabItem or GripPressAction.Regrip && !throws;

    /// <summary>How long after a gesture pose ends a waiting fallback interact comes due (<see cref="GestureInteractAt"/>).</summary>
    public const float GestureWindow = 0.25f;

    /// <summary>The longest a gesture pose holds a fallback interact back from its grip: twice the thumbs-up's dwell
    /// (<see cref="EmoteGestures.ThumbDwell"/>), so a gaze grab made with the thumb lifted comes late, never lost.</summary>
    public const float GestureMaxWait = 2f * EmoteGestures.ThumbDwell;

    /// <summary>
    /// When a fallback interact (a grip on empty air, <see cref="GripPressAction.Interact"/>) comes due while its hand
    /// is <paramref name="posed"/> for a gesture: a thumbs-up fist, or a fist at the mouth to talk. It waits while the
    /// pose holds and <see cref="GestureWindow"/> after, at most <see cref="GestureMaxWait"/> from the grip; the
    /// gesture taking the hand drops it (issue #82: the fist pressed interact on whatever the head looked at).
    /// </summary>
    public static float GestureInteractAt(float interactAt, bool posed, float gripAt, float now) =>
        posed
            ? System.Math.Max(
                interactAt,
                System.Math.Min(now + GestureWindow, gripAt + GestureMaxWait)
            )
            : interactAt;

    /// <summary>
    /// A posed grip (<see cref="GestureInteractAt"/>) opened before its interact came due, within
    /// <see cref="GestureWindow"/> of closing: a quick tap is a gaze grab, so it presses interact once at the release,
    /// unless the gesture took the hand (issue #82: it pressed nothing). A longer posed fist let go is a gesture given
    /// up, and presses nothing.
    /// </summary>
    public static bool ReleaseTaps(float interactAt, float gripAt, float now, bool gestureTook) =>
        now < interactAt && now - gripAt < GestureWindow && !gestureTook;

    /// <summary>
    /// Throw when the holding hand lets go fast, otherwise keep the item (or drop it when configured).
    /// An extension claim (holstering over a slot) wins over throw and drop for the holding hand; the caller asks
    /// for one only when the release <see cref="Throws"/> nothing.
    /// </summary>
    public static GripReleaseAction OnRelease(
        bool thisHandHolds,
        bool canDrop,
        float speed,
        float throwSpeed,
        bool throwEnabled,
        bool releaseToDrop,
        bool extensionClaims = false,
        bool armed = true
    )
    {
        // An item that reached the hand while its grip was already closed (ReleaseArming) is kept: the grip
        // never closed on it, so letting go of it is no drop or throw.
        if (!thisHandHolds || !armed)
            return GripReleaseAction.Keep;
        if (extensionClaims)
            return GripReleaseAction.Extension;
        if (!canDrop)
            return GripReleaseAction.Keep;
        if (throwEnabled && speed >= throwSpeed)
            return GripReleaseAction.Throw;
        return releaseToDrop ? GripReleaseAction.Drop : GripReleaseAction.Keep;
    }

    /// <summary>Seconds a body counts as standing after the game's ground check lost it: its own jump still goes then
    /// (<c>sinceGrounded</c> up to 0.2, CharacterMovement.cs:412).</summary>
    public const float GroundGrace = 0.2f;

    /// <summary>The body stands for a grip's purposes (<see cref="GripContext.BodyClimbing"/>): the game's ground
    /// check (CharacterMovement.cs:722-760) drops for single physics steps on uneven ground, and a grip on a glowing
    /// item there went to the wall instead.</summary>
    public static bool OnFeet(bool grounded, float sinceGrounded) =>
        grounded || sinceGrounded <= GroundGrace;

    /// <summary>The game ignores a pickup within this long of an equip (<c>Item.Interact</c>, Item.cs:580).</summary>
    public const float EquipCooldown = 0.25f;

    /// <summary>
    /// Seconds a grab's interact press waits so the game takes it: the rest of the equip cooldown after a drop, a
    /// pickup or a draw (<paramref name="lastEquip"/>, <c>CharacterItems.lastEquippedSlotTime</c>). Pressed into the
    /// cooldown, the pickup was refused and only a retry 0.3 s on took it. A lock longer than the cooldown (an emote's
    /// <c>LockFromSwitching</c>, which sets the time ahead) is not waited for: the press goes in and its refusal shows.
    /// </summary>
    public static float PickupWait(float now, float lastEquip)
    {
        float wait = lastEquip + EquipCooldown - now;
        return wait > 0f && wait <= EquipCooldown ? wait : 0f;
    }

    /// <summary>The temporary slot the game fills when the pockets are full (<c>Player.tempFullSlot</c>).</summary>
    public const byte TempSlot = 250;

    /// <summary>
    /// The cue for the game's answer to a pickup (<c>CharacterItems.OnPickupAccepted</c>, CharacterItems.cs:440-465)
    /// into <paramref name="slot"/>. A pocket slot is a pickup that worked. The temporary slot (pockets full) is
    /// dropped behind the hip while climbing (:445-452), and otherwise equipped (:457): over the held item when
    /// something was <paramref name="holding"/>, which swaps what is in hand, so that is a notice, not a success.
    /// </summary>
    public static PickupCue PickupAnswer(byte slot, bool climbing, bool holding) =>
        slot != TempSlot ? PickupCue.Success
        : climbing ? PickupCue.Dropped
        : holding ? PickupCue.Swapped
        : PickupCue.Success;

    /// <summary>
    /// Why a release that <see cref="OnRelease"/> made a throw or drop must keep the item instead, or None. The
    /// game ignores both while the item casts (progress above 0, CharacterItems.DoDropping); a throw also needs
    /// <c>canThrow</c>.
    /// </summary>
    public static DenyReason ReleaseRefusal(
        GripReleaseAction result,
        bool canThrow,
        float castProgress
    )
    {
        if (result is not (GripReleaseAction.Throw or GripReleaseAction.Drop))
            return DenyReason.None;
        if (castProgress > 0f)
            return DenyReason.TooSoon;
        return result == GripReleaseAction.Throw && !canThrow
            ? DenyReason.CantThrow
            : DenyReason.None;
    }

    /// <summary>A release that would have dropped or thrown (<see cref="OnRelease"/>) an item the game keeps
    /// (<c>UIData.canDrop</c> off): the grip meant to let go and nothing happens, so it gets a refusal.</summary>
    public static bool DropRefused(
        bool canDrop,
        bool armed,
        float speed,
        float throwSpeed,
        bool throwEnabled,
        bool releaseToDrop
    ) =>
        !canDrop
        && armed
        && OnRelease(true, true, speed, throwSpeed, throwEnabled, releaseToDrop)
            != GripReleaseAction.Keep;

    /// <summary>How far a piton or handle stands out of the rock it is set in (metres): rock up to this much nearer
    /// than the handle's surface is the face it sits on, not a separate hold (VR run 60).</summary>
    public const float HandleDepth = 0.1f;

    /// <summary>Index straight, the other fingers closed: the hand aims instead of the head. A finger resting on the
    /// trigger (<see cref="FingerCurlMapper.TriggerTouchCurl"/>) is a fist, not a point: at 0.35 a touch-sensing
    /// controller's plain grip read as a point and its interact waited forever (VR run 59, vr.81).</summary>
    public static bool IsPointing(in FingerCurls c) =>
        c.Index < PointedIndex && c.Middle > 0.6f && c.Ring > 0.5f;

    /// <summary>An open hand whose fist will read as pointing (<see cref="IsPointing"/>) if the index stays where it is:
    /// without finger curls the other fingers follow the grip, so only the index tells before the press (#429).</summary>
    public static bool MayPoint(in FingerCurls c) => c.Index < PointedIndex;

    /// <summary>Seconds a closed fist's middle and ring finger get to catch up with the grip.</summary>
    public const float PointWait = 0.25f;

    /// <summary>A fist closed on a line past its reach that was promised by the index alone (<see cref="MayPoint"/>).
    /// It drops the line without a word once it points, or once its interact was spent on something else
    /// (<paramref name="spent"/>). Opened before that, or still not pointing after <see cref="PointWait"/>, it took
    /// nothing, so it gets a refusal.</summary>
    public static LineStep LateLine(bool pointing, bool spent, bool closed, float closedFor) =>
        pointing || spent ? LineStep.Drop
        : closed && closedFor < PointWait ? LineStep.Wait
        : LineStep.Refuse;

    /// <summary>Whether a closed fist whose interact is over (<paramref name="answered"/>: it got its item or a refusal,
    /// or the game is not <paramref name="ready"/> for another) leaves the pick to the head: with food that
    /// <paramref name="feeds"/> friends in the other hand, the one looked at is fed.</summary>
    public static bool LeavesPickToHead(bool feeds, bool answered, bool ready) =>
        feeds && (answered || !ready);

    /// <summary>Index curl below which the finger counts as straight, under a finger resting on the trigger.</summary>
    public const float PointedIndex = 0.2f;

    /// <summary>
    /// The ping-aim point (<c>Interaction.Ping.Hand = Pointing</c>): index straight off the trigger, thumb lifted off
    /// the stick and face buttons, and the grip open (<paramref name="grip"/> under 0.3). Made without the grip, so
    /// aiming a ping never makes a pointed grip that interacts with what it points at (decision on #89). It never
    /// pings by itself: the ping is a button.
    /// </summary>
    public static bool IsPingAimPoint(in FingerCurls c, float grip) =>
        c.Index < PointedIndex && c.Thumb < 0.5f && grip < 0.3f;
}
