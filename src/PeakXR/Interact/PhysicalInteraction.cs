using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Rig;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using UnityEngine;
using NVector3 = System.Numerics.Vector3;

namespace PeakXR.Interact;

/// <summary>
/// Per-frame hand logic for the local VR player, run right after the game samples its input
/// (<c>CharacterInput.Sample</c> postfix). It turns grips, triggers and gestures into the game's own inputs, so
/// every effect goes through vanilla paths and RPCs: interact (pickup), use, drop/throw and wall climbing.
/// Hands are independent: each has its own grip state and action; only one item is held at a time.
/// Grip climbing adds hand-checked holds with surface haptics, a hand-over-hand regrip grace, stamina and slide
/// haptics, an arm lunge into the game's climb jump and a carry over ledges, all through the game's own inputs.
/// </summary>
internal static class PhysicalInteraction
{
    public delegate void TryStartClimb(
        CharacterClimbing self,
        bool forceAttempt,
        Vector3 overide,
        bool botGrab,
        float raycastDistance
    );

    /// <summary><c>CharacterClimbing.TryToStartWallClimb</c> (CharacterClimbing.cs:549, private), resolved in Install.</summary>
    public static TryStartClimb StartWallClimb;

    /// <summary><c>CharacterClimbing.sinceLastClimbStarted</c> (CharacterClimbing.cs:53, private), resolved in Install.</summary>
    public static HarmonyLib.AccessTools.FieldRef<CharacterClimbing, float> SinceLastClimbStarted;

    public delegate bool StuckTest(Interaction self, out IInteractible result);

    /// <summary><c>Interaction.TestItemsStuckToMe</c> (Interaction.cs:156, private), resolved in Install: the pick the
    /// game gives for a look straight up or down or for an arrow in the body, whatever the ray meets.</summary>
    internal static StuckTest StuckPick;

    private sealed class Hand
    {
        public readonly bool Left;
        public readonly AnalogButton Grip = new(0.6f, 0.4f);
        public readonly AnalogButton Trigger = new(0.6f, 0.4f);

        /// <summary>The trigger as this hand's use button: muted while the hand holds the climber, and when squeezed
        /// with a closing fist.</summary>
        public readonly UseTrigger Use = new();

        /// <summary>When the grip last closed (<see cref="UseTrigger.InFist"/>), <c>Time.unscaledTime</c>: the player's
        /// clock, as the gesture times it meets (GestureEmotes.TookAt, GripToggle.ClosedAt).</summary>
        public float GripAt = -10f;

        /// <summary>The item was already in this hand when its grip last closed: a regrip, not a pickup.</summary>
        public bool GripOnItem;
        public readonly ThrowEstimator Throw = new();

        /// <summary>How long the last grip outlives lost tracking (<see cref="BlinkHold"/>).</summary>
        public readonly BlinkHold Blink = new();
        public GripPressAction Action;
        public IInteractible Target;
        public IGripExtension Extension;

        /// <summary>When a grip <see cref="GripPressAction.Interact"/> starts pressing the game's interact: later than
        /// the press for a fist made for a gesture (<see cref="GripIntent.GestureInteractAt"/>). In real time, as the
        /// thumbs-up's dwell, so the wait outlasts it in Speedy Mode too.</summary>
        public float InteractAt;

        /// <summary>A posed grip opened before its interact came due (<see cref="GripIntent.ReleaseTaps"/>): the next
        /// <c>Inject</c> presses interact for one frame.</summary>
        public bool TapPending;

        /// <summary>This Interact grip is a pointed aim at an item taker (<see cref="GripContext.PointedAtTaker"/>).</summary>
        public bool AimedTaker;

        /// <summary>This grip pressed the game's interact on the last frame <c>Inject</c> ran.</summary>
        public bool Injected;

        /// <summary>A <see cref="GripPressAction.GrabItem"/> the game has taken (or refused with a cue): no pending
        /// success pulse.</summary>
        public bool Confirmed;

        /// <summary>When an unconfirmed pickup presses interact once more (the 0.25 s equip cooldown, Item.cs:580).</summary>
        public float RetryAt;
        public bool Retried;

        /// <summary>This pickup is a free hand's while another item is held: the game pockets it (Item.cs:578-591).</summary>
        public bool Pocketing;

        /// <summary>A release of this grip may drop or throw the held item (<see cref="ReleaseArming"/>): false for an
        /// item that arrived while the grip was already closed.</summary>
        public bool Armed = true;

        /// <summary>A drop or throw this grip's release could not carry out yet (<see cref="ReleaseQueue"/>), the item
        /// it lets go of and the hand's speed a queued throw leaves with.</summary>
        public readonly ReleaseQueue Release = new();
        public Item ReleaseItem;
        public Vector3 ReleaseVelocity;

        /// <summary>The queued release left while its pickup was in flight, before the held-release hooks could see the
        /// item: they get it when the release runs.</summary>
        public bool ReleaseOffersHooks;

        /// <summary>The held-release hook that would take this holding hand's release if its grip opened now, or null
        /// (<see cref="UpdateReleaseTaker"/>); <see cref="ReleaseOwnGrip"/>: it is the hand's own Extension grip, whose
        /// <c>EndPress</c> decides.</summary>
        public IGripExtension ReleaseTaker;
        public bool ReleaseOwnGrip;

        /// <summary>The grip extension this open hand's grip would go to now, or null (<see cref="PressTaker"/>).</summary>
        public IGripExtension PressTaker;

        /// <summary>The unconfirmed pickup has had its one interact-up frame for a press the game would not take.</summary>
        public bool Gapped;

        /// <summary>What this hand's grip would take now (<see cref="GripPreview"/>, the glow); and the last target that
        /// glowed, when (<c>Time.unscaledTime</c>: the grace times the player's hand) and at which point, for
        /// <see cref="GrabGrace"/>.</summary>
        public IInteractible Preview;
        public int PreviewFrame = -10;

        /// <summary>The glow's decision found a grab target at this hand on <see cref="PreviewFrame"/>, whatever the
        /// grip would then do with it (<see cref="HandBusy"/>).</summary>
        public bool PreviewAny;

        /// <summary>On <see cref="PreviewFrame"/> this hand's grip would press the game's fallback interact and the game
        /// would take it: on <see cref="Preview"/>, or with none on the head's pick.</summary>
        public bool TakesHover;

        /// <summary>Where this grip's fallback interact takes its target from, set at the press, so a head-aimed hold
        /// is not lost to an aim that comes by later. A pointing fist takes what it points at whatever this says
        /// (<see cref="PicksAlongAim"/>).</summary>
        public PickSource Pick;

        /// <summary>The rope, vine or handle past its reach this fist closed on before it read as pointing; null once
        /// it points, took something else or was refused (<see cref="CueLateLine"/>).</summary>
        public IInteractible Line;

        /// <summary>This grip gave a refusal: its interact adds no second one.</summary>
        public bool Refused;

        /// <summary>This GrabItem came from the pointed pick (#270): re-checked for reach and sight until the game
        /// takes it.</summary>
        public bool PointedGrab;
        public IInteractible Shown;
        public float ShownAt = -10f;
        public Vector3 ShownPoint;

        /// <summary>When this hand last let an item go (released its grip on it, or the item left it).</summary>
        public float ItemLeftAt = -10f;

        /// <summary>Until when a climb grip that met the game's regrab cooldown retries while it stays closed.</summary>
        public float ClimbRetryUntil = -10f;

        /// <summary>The grip closed in the air on no hold yet: it retries past <see cref="ClimbRetryUntil"/> for as
        /// long as it stays closed and the body flies (<see cref="RetryClimb"/>).</summary>
        public bool Catching;

        /// <summary>The grip closed on a hold while the other hand still held a rope or vine: it waits, pulls nothing, and
        /// takes the hold it is on when the line is let go (<see cref="RetryClimb"/>).</summary>
        public bool FromLine;

        /// <summary>Where a <see cref="FromLine"/> fist was as the line was let go: in the world, and as tracked.</summary>
        public Vector3 LineWorld;
        public Vector3 LineTracked;

        public Hand(bool left) => Left = left;

        /// <summary>No closed grip waits for a hold any more.</summary>
        public void StopWaiting()
        {
            FromLine = Catching = false;
            ClimbRetryUntil = -10f;
        }
    }

    /// <summary>The trigger's and the mouth's last input to the held item's primary, and the primary they made
    /// with the face hold (self-test vr.164's release trace, #198).</summary>
    internal static bool PrimaryDown { get; private set; }

    internal static bool PrimaryAtMouth { get; private set; }

    internal static bool PrimaryEdgeHeld => PrimaryEdge.Held;

    /// <summary>What the last grip press decided and why (self-test failure notes, e.g. vr.15).</summary>
    internal static string LastGripNote = "";

    /// <summary>What the last climbing hand's release did as a lunge and why (self-test notes, vr.46, #298).</summary>
    internal static string LastLungeNote = "";

    /// <summary>The last grip press dropped the pointed pack behind the slice its laser was on (#257); self-tests read
    /// it to see that path ran.</summary>
    internal static bool LastGripSkippedPack;

    private static readonly Hand LeftHand = new(true);
    private static readonly Hand RightHand = new(false);
    private static readonly Hand[] Hands = { LeftHand, RightHand };
    private static readonly ButtonEdge InteractEdge = new();
    private static readonly WheelGripLatch WheelHold = new();
    private static readonly ButtonEdge PrimaryEdge = new();
    private static readonly ButtonEdge SecondaryEdge = new();
    private static readonly ButtonEdge DropEdge = new();
    private static readonly MouthGesture Mouth = new() { DwellTime = 0f };
    private static readonly SelfUseDwell MouthUse = new() { Dwell = SelfUseDwell.MouthDwell };
    private static readonly ReachNudge MouthNudge = new() { Dwell = SelfUseDwell.MouthDwell };
    private static readonly ArmLocomotion Arms = new();
    private static readonly ClimbDebt Debt = new();

    /// <summary>Wall climb travel the arm pulls still owe (wall right, wall up; metres), for vr.15's note.</summary>
    internal static Vector2 ClimbOwed => new(Debt.Owed.X, Debt.Owed.Y);
    private static readonly ItemHoldInfo Hold = new();
    private static readonly Collider[] Overlap = new Collider[32];
    private static readonly NVector3[] CandidatePositions = new NVector3[32];
    private static readonly IInteractible[] Candidates = new IInteractible[32];
    private static readonly NVector3[] CandidateCentres = new NVector3[32];
    private static readonly ClimbGrace Grace = new();
    private static readonly StaminaHaptics StaminaBeat = new();

    /// <summary>When the last top-out started its mantle (cue clock), for the self-test (vr.54).</summary>
    internal static float LastMantleAt { get; private set; } = float.NegativeInfinity;

    /// <summary>The hand the last mantle's settle tick went to (vr.54).</summary>
    internal static bool LastMantleLeft { get; private set; }

    /// <summary>Seconds a lunge keeps the climb alive with no hand on the wall, so hands can catch it.</summary>
    private const float LungeGrace = 0.6f;

    private static Item lastItem;

    /// <summary>The frame <see cref="Tick"/> last ran in.</summary>
    private static int tickFrame = -1;
    private static bool pendingLeft;
    private static float pendingTime = -10f;

    /// <summary>The pickup grab of an item whose main grip follows where the hand closed (Core GripAlong.AtPickup):
    /// the grabbing hand's bone in the item's frame, the item, the hand and when. Kept apart from
    /// <see cref="pendingTime"/>, which the arrival resets, until the fit can read it (<see cref="ApplyGrabChoice"/>).</summary>
    private static Vector3 grabPoint;
    private static Item grabItem;
    private static bool grabLeft;
    private static float grabTime = -10f;
    private static bool physicalClimb;
    private static Vector2 climbInput;

    /// <summary><c>Time.fixedTime</c> at the last climb frame: how many fixed steps ran on the last stick.</summary>
    private static float lastFixedTime;
    private static bool dropPending;
    private static bool useBlocked;
    private static int throwFrame = -10;
    private static bool lungePending;
    private static Vector2 lungeInput;
    private static float mantleUntil = -10f;

    /// <summary>
    /// The top-out walk is carrying the body onto a ledge, until the body is on the ledge, the hip drops
    /// <see cref="MantleWalk.Drop"/> under its highest or the deadline (room-scale follow stays out of it).
    /// </summary>
    internal static bool Mantling => Time.time < mantleUntil;
    private static Vector3 mantleDir;

    /// <summary>The last accepted climb point on the face at let-go, and the ledge top's height (#192).</summary>
    private static Vector3 mantleLip;
    private static float mantleTop;

    /// <summary>The hip's highest height over the top so far in this walk (m).</summary>
    private static float mantleMaxAbove;

    /// <summary>How and where the last top-out walk ended, for the self-test (vr.54).</summary>
    internal static string LastMantleEnd { get; private set; }

    /// <summary>Last grip press's hold probe (<see cref="ProbeHold"/>): a surface was found, and the game would refuse it.</summary>
    private static bool probeHit,
        probeRefused;
    private static Vector3 probePoint;
    private static Vector3 probeNormal;
    private static float probeAngle;
    private static float probeAllowance;
    private static HoldVerdict probeVerdict;

    /// <summary>The game's wall-grab ray length from the camera (<c>TryToStartWallClimb</c>, CharacterClimbing.cs:549).</summary>
    private const float GameClimbRay = 1.25f;

    /// <summary>How far behind the hand, toward the eye, the hold probe starts: a tracked hand passes into rock, and a
    /// ray started inside a collider never meets the face it went through.</summary>
    private const float ProbeBack = 0.3f;

    /// <summary>Refused faces flatter than this (degrees from up) get no red ring before the grip: walkable ground
    /// (CharacterMovement.maxAngle 50, CharacterMovement.cs:132) only looks climbable near that limit.</summary>
    private const float HoverTooFlatFrom = 40f;

    /// <summary><c>ClimbModifierSurface.hasAlwaysClimbableRange</c> and <c>alwaysClimbableRange</c>
    /// (ClimbModifierSurface.cs:31-33, internal), resolved in Install.</summary>
    internal static HarmonyLib.AccessTools.FieldRef<ClimbModifierSurface, bool> ModHasRange;
    internal static HarmonyLib.AccessTools.FieldRef<ClimbModifierSurface, float> ModRange;

    /// <summary>Seconds after a pickup grip before an untaken item gets one more interact press: past the game's 0.25 s
    /// equip cooldown (Item.cs:580, CharacterItems.cs:488).</summary>
    private const float PickupRetry = 0.3f;

    /// <summary>What a grabbing hand selected; the interaction raycast patch hands it to the game.</summary>
    public static IInteractible GrabTarget { get; private set; }

    /// <summary>A grip is acting as the interact button (nothing grabbable was in reach).</summary>
    public static bool GripInteractActive { get; private set; }

    /// <summary>The interactibles whose Interact starts a climb: a rope (GrabRopeRpc, RopeSegment.cs:41-48), a vine
    /// (GrabVineRpc, JungleVine.cs:110-118) and a piton or handle (RPCA_Hang, ClimbHandle.cs:54-67) (#281).</summary>
    internal static bool Climbable(IInteractible t) =>
        t is RopeSegment or JungleVine or ClimbHandle;

    /// <summary>Hand whose aim ray replaces the head for interaction this frame: -1 none, 0 left, 1 right.</summary>
    public static int AimHand { get; private set; } = -1;

    /// <summary>Hand whose fallback grip picks the game's target along its own aim this frame, in any finger pose: -1
    /// none (the head picks), 0 left, 1 right. <see cref="AimHand"/> is the pointing hand, for its ray and prompts.</summary>
    public static int PickHand { get; private set; } = -1;

    /// <summary>The picking hand points: only such a fist takes a rope, vine or handle past its reach (#281).</summary>
    internal static bool AimRunsGripInteract =>
        PickHand >= 0 && GripIntent.IsPointing(LocalAvatar.ControllerCurls(PickHand == 0));

    /// <summary>The closed fallback grips take nothing from the head: each closed on its own target, now off its aim, or
    /// on nothing while the other hand's target glowed.</summary>
    internal static bool HeadPickBlocked { get; private set; }

    private static IInteractible headPick;
    private static int headPickFrame = -10;

    /// <summary>What the game's own head ray found, before any hand's target replaced it. Null once a frame passes
    /// without a cast (<c>Interaction.LateUpdate</c> skips it while <c>canInteract</c> is false, Interaction.cs:83-87).</summary>
    internal static IInteractible HeadPick =>
        Time.frameCount - headPickFrame <= 1 && headPick is Object o && o != null ? headPick : null;

    internal static void NoteHeadPick(IInteractible pick)
    {
        headPick = pick;
        headPickFrame = Time.frameCount;
    }

    /// <summary>False when the game's last pass saw interact held and had acted on it already (Interaction.cs:98-125): a
    /// rope, vine, handle or lid a hand holds, a running hold, a cook gesture. A fallback grip closed now is
    /// swallowed.</summary>
    internal static bool InteractReady =>
        Interaction.instance != null && Interaction.instance.readyToInteract;

    /// <summary>The hand whose grip the game's interact acts for.</summary>
    internal static bool Picks(bool left) =>
        PickHand >= 0
            ? PickHand == (left ? 0 : 1)
            : (left ? LeftHand : RightHand).Pick == PickSource.Head;

    /// <summary>This open hand's grip would press the fallback interact, and the game would take it.</summary>
    internal static bool TakesHover(bool left)
    {
        var hand = left ? LeftHand : RightHand;
        return hand.TakesHover && Time.frameCount - hand.PreviewFrame <= 1;
    }

    /// <summary>This closed grip already said why it takes nothing.</summary>
    internal static bool GripRefused(bool left)
    {
        var hand = left ? LeftHand : RightHand;
        return hand.Refused && hand.Action == GripPressAction.Interact;
    }

    /// <summary>What this hand's grip gets, open or closed, before the climbable filter: for cues that say it gets
    /// nothing.</summary>
    internal static IInteractible GripGets(bool left)
    {
        var hand = left ? LeftHand : RightHand;
        if (!hand.Grip.Held)
            return GripPreview(left)
                ?? (
                    GripIntent.FallbackPick(InteractReady, false, GripPreview(!left) != null)
                    == PickSource.Head
                        ? HeadPick
                        : null
                );
        if (PickHand == (left ? 0 : 1))
            return Interaction.instance != null ? Interaction.instance.currentHovered : null;
        return hand.Pick == PickSource.Head ? HeadPick : null;
    }

    /// <summary>A free hand's grip would take the head's pick: no hand has a target of its own.</summary>
    internal static bool HeadPickTakeable =>
        GripPreview(true) == null
        && GripPreview(false) == null
        && (TakesHover(true) || TakesHover(false))
        && (
            !Climbable(HeadPick)
            || GripIntent.FallbackTakesClimbable(InteractConfig.Instance.PhysicalGrab, false)
        );

    /// <summary>A closed grip's interact runs on the head's pick.</summary>
    internal static bool HeadGripRuns => RunsHeadPick(LeftHand) || RunsHeadPick(RightHand);

    private static bool RunsHeadPick(Hand hand) =>
        hand.Action == GripPressAction.Interact && hand.Pick == PickSource.Head;

    public static bool ThrowPending => Time.frameCount - throwFrame <= 2;

    /// <summary>The pending hand throw's release velocity relative to the body (world axes), times
    /// <c>ThrowVelocityScale</c>. InteractPatches.Dropping turns it into the launch.</summary>
    public static Vector3 ThrowHandVelocity { get; private set; }

    /// <summary>The last throw's parts before scaling, for the self-test's vr.13 note: the fitted hand velocity
    /// (world, relative to the body) and the hip velocity added to it.</summary>
    internal static Vector3 LastThrowHand { get; private set; }

    internal static Vector3 LastThrowBody { get; private set; }

    /// <summary>Hand throws since start. The training island's Hands lesson tells its throw step and its set-down
    /// step by it.</summary>
    public static int ThrowCount { get; private set; }

    public static void ConsumeThrow() => throwFrame = -10;

    /// <summary>What this hand's grip is doing, for gesture features (lid lift, parasol runner).</summary>
    public static GripPressAction HandAction(bool left) => (left ? LeftHand : RightHand).Action;

    /// <summary>
    /// This hand holds something through its grip, so opening it lets go: a wall climb (through its top-out walk), a
    /// rope, vine or handle, a hold it waits on beside a rope (<see cref="Hand.FromLine"/>), the second hand on the held
    /// item, the held item itself when opening drops it (<c>ReleaseToDrop</c>, armed), a friend it lifts, or your own pack
    /// it carries (Inventory.PackHold, Held or Worn). What <see cref="GripToggle"/> may latch.
    /// </summary>
    internal static bool GripHolds(bool left)
    {
        var c = Character.localCharacter;
        if (c == null)
            return false;
        var hand = left ? LeftHand : RightHand;
        return (
                c.data.currentItem != null
                && LocalHold.ItemInLeftHand == left
                && hand.Armed
                && InteractConfig.Instance.ReleaseToDrop
            )
            || WorldGripHolds(left)
            || hand.FromLine
            || Inventory.PackHold.Instance.Carrying(left);
    }

    /// <summary>This hand's grip is closed (latched by <see cref="GripToggle"/>), as this frame's grip edges saw it.</summary>
    internal static bool GripClosed(bool left) => (left ? LeftHand : RightHand).Grip.Held;

    /// <summary>This hand's grip is still closed on the pickup it made: a grab, or a fallback interact. A pack picked
    /// up so becomes a carry in that hand (Inventory.PackHold.PickedUp).</summary>
    internal static bool StillGrabbing(bool left)
    {
        var hand = left ? LeftHand : RightHand;
        return hand.Grip.Held
            && hand.Action is GripPressAction.GrabItem or GripPressAction.Interact;
    }

    /// <summary>The hand the next held item is expected in (<see cref="ExpectItemIn"/>, a grab or an interact pickup),
    /// while that still holds.</summary>
    internal static bool PendingHand(out bool left)
    {
        left = pendingLeft;
        return Time.time - pendingTime < PendingSeconds;
    }

    /// <summary><see cref="GripHolds"/> without the held item's own armed grip: this hand holds the world (a wall
    /// climb, rope, vine, handle or piton, a carried friend) or the item as its second hand. The avatar draws such a
    /// hand on its ragdoll hand (DrawnHands).</summary>
    internal static bool WorldGripHolds(bool left)
    {
        var c = Character.localCharacter;
        if (c == null)
            return false;
        var hand = left ? LeftHand : RightHand;
        if (hand.Action == GripPressAction.Climb && (c.data.isClimbing || Mantling))
            return true;
        if (hand.Action == GripPressAction.SecondHand && LocalHold.TwoHand)
            return true;
        return Climb.ClimbHands.HandAnchored(left) || Social.SocialHands.Instance.CarryGrip(left);
    }

    /// <summary>The interactible this hand's grip selected (grab), or null.</summary>
    public static IInteractible HandTarget(bool left) => (left ? LeftHand : RightHand).Target;

    /// <summary>
    /// The next held item (within 3 s) belongs in this hand. For extensions that equip through the game's own path
    /// (drawing from a body slot, taking from a backpack), so the item lands in the hand that reached for it.
    /// </summary>
    public static void ExpectItemIn(bool left)
    {
        pendingLeft = left;
        pendingTime = Time.time;
    }

    /// <summary>
    /// A take from a slice of a pack's backpack wheel in VR (Inventory.PackPanel): this hand asks for
    /// <paramref name="item"/> (a pocket item the pack spawned, or a ground pack from its Wear slice, which goes on the
    /// back with <paramref name="pocketing"/> set and starts no carry) through the game's own pickup, <c>Item.Interact</c> (Item.cs:578-596), as the wheel does
    /// (BackpackWheel.cs:144-147), and the master's answer runs as a grab's would: the success tick, the Swapped notice,
    /// <see cref="PickupDenied"/>. <paramref name="pocketing"/>: the other hand holds an item, which stays there
    /// (<see cref="InteractPatches.KeepHeldOnPocket"/>); else the item lands in this hand.
    /// </summary>
    internal static void ExpectPickup(bool left, Item item, bool pocketing)
    {
        var c = Character.localCharacter;
        if (item == null || c == null)
            return;
        var hand = left ? LeftHand : RightHand;
        float now = Time.time;
        hand.Pocketing = pocketing;
        hand.Confirmed = false;
        pickupHand = hand;
        pickupItem = item;
        Asked(item);
        pickupUntil = now + 3f;
        if (pocketing)
            pocketingUntil = now + 3f;
        else
        {
            pendingLeft = left;
            pendingTime = now;
        }
        item.Interact(c);
    }

    public static void Tick(Character c, CharacterInput input, bool active)
    {
        var rig = VRRig.Instance;
        if (!VRSession.Active || rig == null || c != Character.localCharacter)
        {
            // VR stopped or the rig is gone (scene load): nothing a hand held carries over.
            foreach (var hand in Hands)
            {
                hand.Action = GripPressAction.None;
                hand.Target = null;
                hand.Use.Reset();
                hand.Release.Clear();
                hand.ReleaseItem = null;
                hand.Preview = hand.Shown = null;
                hand.TakesHover = false;
                hand.Pick = PickSource.None;
                hand.Line = null;
                hand.ReleaseTaker = null;
                hand.ReleaseOwnGrip = false;
                hand.PressTaker = null;
                hand.StopWaiting();
            }
            AskedItems.Clear();
            physicalClimb = false;
            Climb.ClimbHands.Forget();
            climbInput = Vector2.zero;
            lastItem = null;
            grabItem = null;
            LocalHold.Reset();
            GripRing.Reset();
            AimHand = PickHand = -1;
            HeadPickBlocked = false;
            NoteHeadPick(null);
            lungePending = false;
            Climb.ClimbHover.Hide(true, Time.time);
            Climb.ClimbHover.Hide(false, Time.time);
            return;
        }
        var cfg = InteractConfig.Instance;
        float dt = Time.deltaTime;
        float now = Time.time;

        tickFrame = Time.frameCount;
        // Runs after LocomotionInput's jump binding (this postfix is Priority.Low).
        if (input.jumpWasPressed && c.data.isClimbing)
            jumpOffFrame = tickFrame;
        bool wheelAtStart = c.data.usingBackpackWheel;
        TrackHeldItem(c, now);
        DropPosedBookJoin(c);
        ApplyGrabChoice(c, now);
        TrackFall(c, dt);
        UpdateHand(LeftHand, c, rig, cfg, active, dt, now);
        UpdateHand(RightHand, c, rig, cfg, active, dt, now);
        // After the grips: a fresh close this frame keeps the item instead.
        if (active)
        {
            RunQueuedRelease(LeftHand, c, cfg, now);
            RunQueuedRelease(RightHand, c, cfg, now);
        }
        UpdatePreview(LeftHand, c, rig, cfg, active);
        UpdatePreview(RightHand, c, rig, cfg, active);
        UpdateReleaseTaker(LeftHand, c, rig, cfg, active);
        UpdateReleaseTaker(RightHand, c, rig, cfg, active);
        RetryClimb(LeftHand, c, rig, cfg, now);
        RetryClimb(RightHand, c, rig, cfg, now);
        UpdateHover(LeftHand, c, rig, cfg, now);
        UpdateHover(RightHand, c, rig, cfg, now);
        SecondGripCue(c, rig, active);
        CueLateLine(LeftHand, rig, cfg);
        CueLateLine(RightHand, rig, cfg);
        UpdatePick(c, rig, cfg);
        UpdateAim(cfg);
        UpdateClimb(c, rig, cfg, active, dt, now);
        Climb.ClimbHands.Update(c, rig, cfg, active, dt);
        // With Inventory.PackPanel off, a grip on a ground backpack opens its wheel (Backpack.Interact, Backpack.cs:34),
        // which makes CanDoInput false (Character.cs:1756) so Inject stops; the wheel then closes on interact up
        // (BackpackWheel.cs:96) and the still-closed grip reopens it every other frame. The grip that opened it holds
        // interact until it opens. A wheel opened during this frame's grips (the shoulder reach, BodyInventory) holds
        // interact itself. With the panel on, the ground pack's interact is its pickup (InventoryPatches).
        bool wheel = c.data.usingBackpackWheel;
        WheelHold.Update(
            wheel,
            wheel && !wheelAtStart,
            LeftHand.Injected,
            RightHand.Injected,
            LeftHand.Grip.Held,
            RightHand.Grip.Held
        );
        if (active)
            Inject(c, input, rig, cfg, dt, now);
        else
        {
            lungePending = false;
            if (WheelHold.Holds)
                input.interactIsPressed = true;
        }
    }

    /// <summary>The held item arrived in the <paramref name="left"/> hand (given, picked up, drawn from a slot): it did not come there to be used, so no body, face or mouth use starts until that hand
    /// has moved once (<see cref="SelfUseDwell.Arrive"/>). The mouth as the body and the face: the game's food is big,
    /// and food that arrived in a hand resting 0.53 m from the eyes had its box at the mouth and was eaten (#221).</summary>
    internal static void ItemArrived(bool left)
    {
        Physical.HeldGestures.Arrive(left);
        MouthUse.Arrive(Physical.HeldGestures.RestPoint(left));
    }

    /// <summary>
    /// Picks the holding hand of an item that came since <see cref="Tick"/> last ran, for the physics ticks that run before
    /// this frame's. The equip attaches the item on its fourth tick (CharacterItems.cs:610-637): in a frame past
    /// 50 ms all four came first, with the arms posed for the last item's hand, and the new item was welded to that one and
    /// flew across (#351). True when it was picked here.
    /// </summary>
    internal static bool PickArrived(Character c)
    {
        // Only between two Ticks: the one that asked for the item has finished with its hands, and nobody picks while
        // Tick does not run (the feature off, or VR).
        if (
            !Time.inFixedTimeStep
            || Time.frameCount - tickFrame != 1
            || c != Character.localCharacter
            || c.data.currentItem == null
            || ReferenceEquals(c.data.currentItem, lastItem)
        )
            return false;
        TrackHeldItem(c, Time.time);
        return true;
    }

    private static void TrackHeldItem(Character c, float now)
    {
        // By reference: a held item PhotonNetwork.Destroy'd (eaten, used up) is Unity-equal to null, so `==` never
        // saw it leave. A destroyed one still in currentItem counts as gone.
        var item = c.data.currentItem != null ? c.data.currentItem : null;
        if (ReferenceEquals(item, lastItem))
            return;
        if ((object)lastItem != null)
        {
            (LocalHold.ItemInLeftHand ? LeftHand : RightHand).ItemLeftAt = now;
            // A pocketing pickup still pending belongs to the item that left (TakePocketing).
            pocketingUntil = -10f;
        }
        if ((object)lastItem != null && item == null)
            LogItemLeft(c, lastItem);
        lastItem = item;
        LocalHold.TwoHand = false;
        // A new item starts on its default grip; a pending pickup grab (grabItem) still sets it.
        LocalHold.GripChoice = 0;
        EndAction(LeftHand, GripPressAction.SecondHand);
        EndAction(RightHand, GripPressAction.SecondHand);
        Mouth.Reset();
        MouthUse.Reset();
        MouthNudge.Reset();
        dropPending = false;
        if (item != null)
        {
            bool arrive = now - pendingTime < PendingSeconds ? pendingLeft : VRInput.LeftHanded;
            // A pack carry: the pack into the carrying hand, anything else into the other one.
            Inventory.PackHold.Instance.ArrivalHand(item, ref arrive);
            LocalHold.ItemInLeftHand = arrive;
            // The pickup's grip choice follows the item to the hand it lands in (ApplyGrabChoice), not the hand that
            // grabbed: a pack carry sends anything but the pack to the free hand.
            if ((object)grabItem != null && SameInstance(grabItem, item))
                grabLeft = arrive;
            // Here, not in HeldGestures.Tick: that may have run already, with the hand the last item was in (#147).
            ItemArrived(LocalHold.ItemInLeftHand);
            var into = LocalHold.ItemInLeftHand ? LeftHand : RightHand;
            bool grabbed = into.Target is Item wanted && SameInstance(wanted, item);
            into.Armed = ReleaseArming.OnArrive(into.Grip.Held, into.Action, grabbed);
            // A carried pack switched into the hand that has gripped it since the carry began is that grip's own: its
            // release away from the back drops it, as a pack grabbed off the ground would be.
            if (into.Grip.Held && Inventory.PackHold.Instance.ArmsArrival(item, into.Left))
            {
                into.Armed = true;
                grabbed = true;
            }
            // A fallback grip whose interact picked this item up (InteractPicking) holds it from now on as a grab: its
            // release lets go of it, and the other hand's grab no longer takes its interact away (FreeInteract).
            if (grabbed && into.Grip.Held && into.Action == GripPressAction.Interact)
            {
                into.Action = GripPressAction.GrabItem;
                into.Confirmed = true;
            }
        }
        pendingTime = -10f;
    }

    private static readonly System.Collections.Generic.List<Collider> HandleColliders = new();

    /// <summary>Hand to the nearest point of the handle's colliders (bounds for concave meshes), else to its origin.</summary>
    internal static float HandleSurfaceDistance(ClimbHandle handle, Vector3 pos)
    {
        handle.GetComponentsInChildren(HandleColliders);
        float best = float.PositiveInfinity;
        foreach (var col in HandleColliders)
        {
            if (col == null || !col.enabled)
                continue;
            best = Mathf.Min(best, Vector3.Distance(SurfacePoint(col, pos), pos));
        }
        HandleColliders.Clear();
        return best < float.PositiveInfinity
            ? best
            : Vector3.Distance(pos, handle.transform.position);
    }

    /// <summary>The same item, though a pickup equips a new object for it (CharacterItems.cs:516-534): the ground copy
    /// and the held one share their instance data (Item.cs:191, passed through Player.AddItem, Item.cs:617;
    /// <see cref="TakeSlotData"/>). A same-type item handed over has its own.</summary>
    private static bool SameInstance(Item a, Item b) =>
        a == b || (a.data != null && b.data != null && a.data.guid == b.data.guid);

    /// <summary>The items pickups asked the master for, by a grip or by the game's interact, in that order: it answers in the
    /// same one, and both hands may ask before the first answer.</summary>
    private static readonly System.Collections.Generic.List<Item> AskedItems = new();

    private static void Asked(Item item)
    {
        AskedItems.RemoveAll(static gone => gone == null);
        // The game's interact repeats every frame the grip holds it.
        if (!AskedItems.Contains(item))
            AskedItems.Add(item);
    }

    /// <summary>
    /// The master put an asked item into <paramref name="slotID"/>: its ground copy, which the grip still knows it by, takes the
    /// data the slot has, so <see cref="SameInstance"/> knows the held one that comes. The copy's own may differ or be missing: each
    /// game makes it in Item.Start (Item.cs:458-469), and Peak/ItemOptimizationManager.cs:86-99 can switch that script off
    /// before it starts, so the slot got new data (Player.cs:93-97). Only a copy that is hidden and still there, as it is while
    /// the master answers (Item.cs:590, :622-623): one denied lies there again, and one another player got is destroyed.
    /// </summary>
    private static void TakeSlotData(byte slotID)
    {
        var slot = Character.localCharacter.player.GetItemSlot(slotID);
        if (slot == null || slot.IsEmpty())
            return;
        for (int i = 0; i < AskedItems.Count; i++)
        {
            var asked = AskedItems[i];
            if (asked == null || asked.gameObject.activeSelf)
                continue;
            // What the master adds (Item.cs:615).
            var kind = asked.isSecretlyOtherItemPrefab;
            if ((kind != null ? kind : asked).itemID != slot.prefab.itemID)
                continue;
            asked.data = slot.data;
            AskedItems.RemoveAt(i);
            return;
        }
    }

    /// <summary>One Info line whenever the held item leaves the hand, naming the likely cause: this mod's release
    /// (drop or throw), a climb, rope, vine or carry putting it away (CharacterClimbing.cs:584), or the game.</summary>
    private static float releaseDropAt = -10f;

    private static void LogItemLeft(Character c, Item was)
    {
        var d = c.data;
        string cause =
            Time.time - releaseDropAt < 1f ? "a grip release dropped or threw it"
            : d.isClimbingAnything || d.carriedPlayer != null
                ? "a climb, rope, vine or carry put it away"
            : "the game (no release, no climb)";
        Plugin.Log.LogInfo(
            System.FormattableString.Invariant(
                $"[interact] held item left the hand: {(was != null ? was.name : "destroyed")}, {cause}; hanging {d.currentClimbHandle != null}, grips L {LeftHand.Action}/{LeftHand.Grip.Held} R {RightHand.Action}/{RightHand.Grip.Held}"
            )
        );
    }

    /// <summary>A join made before the held Guidebook opened lets go: posed away from the item hold
    /// (<see cref="ItemHoldInfo.BookPosedAway"/>), it offers no second grip, so the free hand would hold empty
    /// air.</summary>
    private static void DropPosedBookJoin(Character c)
    {
        if (
            !LocalHold.TwoHand
            || c.data.currentItem is not Guidebook { isOpen: true } book
            || !Hold.Bind(book)
            || !Hold.BookPosedAway
        )
            return;
        LocalHold.TwoHand = false;
        EndAction(LeftHand, GripPressAction.SecondHand);
        EndAction(RightHand, GripPressAction.SecondHand);
    }

    private static void EndAction(Hand hand, GripPressAction action)
    {
        if (hand.Action == action)
            hand.Action = GripPressAction.None;
    }

    /// <summary>The hand's controller is gone (<see cref="BlinkHold"/>: disconnected or untracked for long): its grip opens like a slow release, so the held item drops, or stays with
    /// <c>ReleaseToDrop</c> off. The stale throw samples are dropped so it never flies off, and a soft note at the
    /// hand says the grip opened (the controller itself may be off, so no buzz).</summary>
    private static void LostForGood(Hand hand, VRRig rig, bool disconnected)
    {
        hand.Throw.Clear();
        if (!hand.Grip.Held)
            return;
        Plugin.Log.LogInfo(
            $"[interact.physical] {(hand.Left ? "left" : "right")} controller {BlinkHold.Why(disconnected)}: its grip opens"
        );
        var at = rig != null ? rig.Hand(hand.Left) : null;
        if (at != null)
            Affordance.Play(CueSound.Notice, at.position, 0.5f);
    }

    private static void UpdateHand(
        Hand hand,
        Character c,
        VRRig rig,
        InteractConfig cfg,
        bool active,
        float dt,
        float now
    )
    {
        ref var state = ref VRInput.Hand(hand.Left);
        // Lost tracking keeps the last grip and trigger, as ClimbHands and BodyInventory do: opening the hand there
        // dropped or threw the item from stale throw samples, then the grip closing again regrabbed it. A latched
        // Toggle grip already reads 1 through it (GripLatch keeps its latch untracked). A controller that is gone
        // (disconnected, or untracked past BlinkHold.MaxSeconds) must not hold forever: it reads open, a release
        // without a throw. Never while the
        // runtime has focus (dashboard open): multiplayer does not pause, and the player is not playing.
        if (hand.Blink.Update(state.Tracked, state.Disconnected, !VRSession.HasFocus, dt))
            LostForGood(hand, rig, state.Disconnected);
        bool open = hand.Blink.Expired;
        hand.Grip.Update(
            state.Tracked ? state.Grip
                : open ? 0f
                : hand.Grip.Value,
            dt
        );
        hand.Trigger.Update(
            state.Tracked ? state.Trigger
                : open ? 0f
                : hand.Trigger.Value,
            dt
        );
        if (state.Tracked)
            hand.Throw.AddSample(state.Position.N(), Time.unscaledTime); // the arm's real speed, whatever timeScale
        float realNow = Time.unscaledTime;
        if (hand.Grip.Pressed)
        {
            hand.GripAt = realNow;
            hand.GripOnItem = Holding(c, out _) && LocalHold.ItemInLeftHand == hand.Left;
        }
        // A toggle grip's unlatch squeeze is a closing fist too, though the latched grip shows no press (#75). It lets
        // go of the item, so its muted trigger is no lost use and gets no regrip tick (#48).
        float unlatchAt = GripToggle.ClosedAt(hand.Left);
        if (unlatchAt > hand.GripAt)
        {
            hand.GripAt = unlatchAt;
            hand.GripOnItem = false;
        }
        // A fist made for a gesture (a thumbs-up, the walkie-talkie hand at the mouth) is no interact: it waits while
        // the pose holds and is dropped once the gesture takes the hand (#82). The wait is real time, held while input
        // is blocked: the gestures stop tracking there, and a solo pause stops scaled time only.
        if (!active && hand.Action == GripPressAction.Interact)
            hand.InteractAt += Time.unscaledDeltaTime;
        if (hand.Action == GripPressAction.Interact && realNow < hand.InteractAt)
        {
            if (GestureTook(hand))
                hand.Action = GripPressAction.None;
            else
                hand.InteractAt = GripIntent.GestureInteractAt(
                    hand.InteractAt,
                    GesturePosed(hand),
                    hand.GripAt,
                    realNow
                );
        }

        if (hand.Grip.Pressed && active && rig.Hand(hand.Left) != null)
            OnGripPress(hand, c, rig, cfg, now);
        else if (hand.Grip.Released)
            OnGripRelease(hand, c, rig, cfg, active);
    }

    /// <summary>
    /// Terrain or map geometry within <paramref name="radius"/> of the hand, not counting the held item: some items
    /// carry colliders on those layers, and run 38's held cactus read as rock under its own hand.
    /// </summary>
    private static bool NearRock(Vector3 pos, float radius, Item held)
    {
        int n = Physics.OverlapSphereNonAlloc(
            pos,
            radius,
            Overlap,
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        );
        bool rock = false;
        for (int i = 0; i < n; i++)
        {
            var col = Overlap[i];
            Overlap[i] = null;
            if (!rock && col != null && (held == null || col.GetComponentInParent<Item>() != held))
                rock = true;
        }
        return rock;
    }

    /// <summary>
    /// What a pointing hand's aim ray hits within the hand-aimed interact's reach (the game's
    /// <c>Interaction.distance</c> from the camera less the hand's offset, InteractPatches; Interaction.cs:7, :203),
    /// for <see cref="GripContext.Aimed"/>. Item takers are an explicit allow-list of targets that take the interact
    /// only because of the held item: the scout statue with an amulet (Peak/ScoutStatue.cs:251-295) and a skeleton
    /// with the Book of Bones (Skelleton.cs:44-63, :104-107). Everything else is <see cref="AimedTarget.Other"/>, so an
    /// ordinary grip keeps its candidate, climb and fallback order. One game pick per pointing grip press, and per
    /// frame of a pointing open hand's glow with a target.
    /// </summary>
    private static AimedTarget AimedAt(
        bool left,
        bool pointing,
        VRRig rig,
        Character c,
        InteractConfig cfg,
        out IInteractible aimed
    )
    {
        aimed = null;
        if (!cfg.HandAimedInteract || !pointing)
            return AimedTarget.None;
        // The game's own pick, run from this hand's aim pose with the hand-aimed reach (vanilla's line check plus its
        // sphere-cast fallback, Interaction.cs:196-260): the pick this hand's press gets once it aims. Never the last
        // hover, which before the press is the head's: a glance at the statue while the hand pointed at the gem to
        // take it read as aimed at the statue and refused the pocketing (#251). A raycast of our own met the statue's
        // rock where the game's pick took the statue (vr56: 0.7 m back). The override distance keeps the mod's own
        // Raycasts patches out of this call, as for the clone staff's pick (UseDenial.CloneRefused).
        var target = PickFrom(rig, left, out _);
        var kind = Classify(target, c);
        // A loose item in front of a taker is looked past, as the game's pick is for this grip (InteractPatches.Raycasts).
        if (
            kind == AimedTarget.Other
            && target is Item
            && c.data.currentItem != null
            && TakerAhead(left, rig, c) is { } taker
        )
        {
            target = taker;
            kind = AimedTarget.ItemTaker;
        }
        if (kind != AimedTarget.None)
            aimed = target;
        return kind;
    }

    /// <summary>
    /// The game's own pick along this hand's aim, its reach shortened by the hand's offset from the camera as
    /// InteractPatches.Raycasts shortens it. <paramref name="byAim"/> is false for a pick the ray did not choose: the
    /// game answers an arrow in your body, or an item stuck to one under a look straight up or down, whatever the ray
    /// meets (<see cref="StuckPick"/>, Interaction.cs:156-194). A pick equal to that answer never came from the ray:
    /// the ray skips arrows then (<c>HitAnArrow</c>), and any other such answer returns before it.
    /// </summary>
    internal static IInteractible PickFrom(VRRig rig, bool left, out bool byAim)
    {
        byAim = true;
        var interaction = Interaction.instance;
        var aim = rig.Aim(left);
        var cam = MainCamera.instance;
        if (aim == null || cam == null || interaction == null)
            return null;
        float reach = interaction.distance - Vector3.Distance(cam.transform.position, aim.position);
        if (reach <= 0f)
            return null;
        IInteractible target;
        var swap = CameraSwap.Begin(aim.position, aim.rotation);
        try
        {
            interaction.DoInteractableRaycasts(out target, reach);
            if (target is Item or ThornOnMe && StuckPick(interaction, out var stuck))
                byAim = !ReferenceEquals(stuck, target);
        }
        finally
        {
            CameraSwap.Restore(null, swap);
        }
        return target;
    }

    /// <summary>No one else has this hand's aim: not a friend this hand holds, nor a pointed backpack wheel this hand is on or
    /// holds (#270, #257: an engaged hand's laser in the wheel's hole must not arm a loose item behind it).</summary>
    private static bool AimFree(Hand hand)
    {
        int h = hand.Left ? 0 : 1;
        var panel = Inventory.PackPanel.Instance;
        return !Social.SocialHands.Instance.HoldsFriend(hand.Left)
            && !panel.OnRow(hand.Left)
            && panel.PointHand != h
            && !panel.HoldsPointed(h);
    }

    /// <summary>
    /// What the game's fallback interact would take along this hand's aim, in any finger pose, or null (#429). Asked by
    /// the glow, the press and the closed grip alike. The pick is not asked <c>IsInteractible</c> again: the game did,
    /// from the hand's camera, and a thorn or tick answers by the camera's direction (ThornOnMe.cs:131, Bugfix.cs:125).
    /// A gesture pose does not matter here: its fist waits, then acts on the same pick. <paramref name="pointing"/>: the
    /// fist reads as pointing, or will (<see cref="GripIntent.MayPoint"/>), the one that takes a line past its reach (#281).
    /// </summary>
    private static IInteractible AimedPick(
        Hand hand,
        Character c,
        VRRig rig,
        InteractConfig cfg,
        bool pointing
    )
    {
        if (!cfg.HandAimedInteract || !VRInput.Hand(hand.Left).Tracked || !AimFree(hand))
            return null;
        var held = c.data.currentItem;
        var slot = c.refs.items.currentSelectedSlot;
        if (
            // The game interacts with nothing while a sticky item is held (canInteract, Interaction.cs:58-69).
            c.data.currentStickyItem != null
            // A feed being cast goes to the friend the head looks at (Item.cs:1039-1050): no pick may cancel it.
            || (held != null && held.canUseOnFriend && held.isUsingSecondary)
            // The game answers the carried friend here, whatever the ray meets (Interaction.cs:198-202).
            || (c.data.carriedPlayer != null && slot.IsSome && slot.Value == 3)
        )
            return null;
        var target = PickFrom(rig, hand.Left, out bool byAim);
        if (!byAim)
            return null;
        // A friend who only stands there: Interact on them does nothing (CharacterInteractible.cs:114-124).
        if (target is CharacterInteractible friend && !friend.IsPrimaryInteractible(c))
            return null;
        return Climbable(target) && !GripIntent.FallbackTakesClimbable(cfg.PhysicalGrab, pointing)
            ? null
            : target;
    }

    private static readonly RaycastHit[] PastHits = new RaycastHit[32];
    private static readonly float[] PastDistance = new float[32];
    private static readonly PastHit[] PastKind = new PastHit[32];

    /// <summary>
    /// The item taker (<see cref="AimedTarget.ItemTaker"/>) an interact ray meets past loose items, or null: with an
    /// item held the game's pick stops at a loose item lying in front, the Strange Gem on the scout statue's gemSpot
    /// (Peak/ScoutStatue.cs:78-89, Item.IsInteractible at Item.cs:690-704), and one held item at a time leaves the
    /// grip with nothing (#251). The same hits the game's ray counts (<see cref="HandAim.Counts"/>, Interaction.cs:224);
    /// any other hit ends the ray (Core <see cref="PickPast"/>). One raycast; runs only while an item is held and the
    /// pick is another item.
    /// </summary>
    internal static IInteractible TakerPast(Character c, Vector3 origin, Vector3 dir, float length)
    {
        int n = Physics.RaycastNonAlloc(
            origin,
            dir,
            PastHits,
            length,
            HelperFunctions.GetMask(HelperFunctions.LayerType.AllPhysical),
            QueryTriggerInteraction.Collide
        );
        for (int i = 0; i < n; i++)
        {
            var hit = PastHits[i];
            PastDistance[i] = hit.distance;
            if (!HandAim.Counts(c, hit))
            {
                PastKind[i] = PastHit.Skip;
                continue;
            }
            // An item by the game's collider map or by the parent the pick itself reads (Interaction.cs:243).
            var target = hit.collider.GetComponentInParent<IInteractible>();
            PastKind[i] =
                target is Item
                || (Item.TryGetItemFromCollider(hit.collider, out var item) && item != null)
                    ? PastHit.Item
                : Classify(target, c) == AimedTarget.ItemTaker ? PastHit.Taker
                : PastHit.Other;
        }
        int pick = PickPast.Taker(
            new System.ReadOnlySpan<float>(PastDistance, 0, n),
            new System.ReadOnlySpan<PastHit>(PastKind, 0, n)
        );
        var taker =
            pick >= 0 ? PastHits[pick].collider.GetComponentInParent<IInteractible>() : null;
        System.Array.Clear(PastHits, 0, n);
        return taker;
    }

    /// <summary>A grip pressing the game's interact was aimed at an item taker (<see cref="GripContext.PointedAtTaker"/>):
    /// the deliberate aim for which the pick looks past loose items (InteractPatches.Raycasts, #251).</summary>
    internal static bool InteractAimedAtTaker =>
        (LeftHand.Action == GripPressAction.Interact && LeftHand.Injected && LeftHand.AimedTaker)
        || (
            RightHand.Action == GripPressAction.Interact
            && RightHand.Injected
            && RightHand.AimedTaker
        );

    // ScoutStatue.IsInteractible boxes its tag enum through HasFlag (Peak/ScoutStatue.cs:288-295), once a frame
    // while pointed at the statue; vanilla's own hover pays the same.
    private static AimedTarget Classify(IInteractible target, Character c)
    {
        if (
            target == null
            || (target is Object unityObject && unityObject == null)
            || ReferenceEquals(target, c.data.currentItem)
            || !target.IsInteractible(c)
        )
            return AimedTarget.None;
        return target is Peak.ScoutStatue or Skelleton ? AimedTarget.ItemTaker : AimedTarget.Other;
    }

    /// <summary>
    /// The hand whose trigger drives the primary (or <paramref name="secondary"/>) use: the holding hand is primary,
    /// the dominant hand when empty-handed, the other hand secondary; empty-handed with one hand on the climb, the free
    /// hand is secondary (<see cref="UseHands"/>). The one rule for every reader of a use's hand.
    /// </summary>
    internal static bool UseHandLeft(Character c, bool secondary)
    {
        bool primaryLeft = UseHands.PrimaryLeft(
            c != null && Holding(c, out _),
            LocalHold.ItemInLeftHand,
            VRInput.LeftHanded,
            OnClimb(LeftHand),
            OnClimb(RightHand)
        );
        return secondary ? !primaryLeft : primaryLeft;
    }

    /// <summary>This hand's grip holds the climber: a wall climb, or the current rope, vine or handle. Its trigger is
    /// no use button (<see cref="UseTrigger"/>).</summary>
    private static bool OnClimb(Hand hand) =>
        hand.Action == GripPressAction.Climb || Climb.ClimbHands.HandAnchored(hand.Left);

    /// <summary>This hand's trigger is no use now: the hand holds the climber, or its trigger was squeezed into a hold
    /// and has not opened since. For cues that would otherwise read it as an aim or an attempt.</summary>
    internal static bool UseMuted(bool left)
    {
        var hand = left ? LeftHand : RightHand;
        return OnClimb(hand) || (hand.Trigger.Held && !hand.Use.Down);
    }

    /// <summary>A grip latch holds the open backpack wheel (<c>Inventory.PackPanel</c> off: a ground pack's grip opens the
    /// game's wheel and holds interact until it opens).</summary>
    internal static bool WheelHeld => WheelHold.Holds;

    /// <summary>This hand is posed for a gesture a fist belongs to: the thumbs-up's fist (emotes) or a hand at the
    /// mouth for the talk gesture (voice). Last frame's poses: both run late.</summary>
    private static bool GesturePosed(Hand hand) =>
        Emotes.GestureEmotes.ThumbPosed(hand.Left) || Voice.VoiceRuntime.AtMouth(hand.Left);

    /// <summary>The gesture took this hand since its grip closed: the thumbs-up fired on it (played, or held back by
    /// the emote cooldown), or it talks.</summary>
    private static bool GestureTook(Hand hand) =>
        Emotes.GestureEmotes.TookAt(hand.Left) >= hand.GripAt
        || Voice.VoiceRuntime.Talking(hand.Left);

    /// <summary>This hand's trigger started a use press on the last use pass (<see cref="UseTrigger.Pressed"/>): never
    /// one it squeezed with a closing fist or on the climber. For cues that answer a press.</summary>
    internal static bool UsePressed(bool left) => (left ? LeftHand : RightHand).Use.Pressed;

    /// <summary>This hand's grip is held and its closing fist is over (<see cref="UseTrigger.InFist"/>, as the use pass
    /// reads it): a trigger pressed from now on is a use. For a scripted use, which must wait on this clock, not its
    /// own.</summary>
    internal static bool FistSettled(bool left)
    {
        var hand = left ? LeftHand : RightHand;
        return hand.Grip.Held && !UseTrigger.InFist(true, Time.unscaledTime - hand.GripAt);
    }

    /// <summary>The body flies or falls free: not grounded, and not on a wall, rope, vine or handle.</summary>
    private static bool Airborne(Character c) =>
        !c.data.isGrounded
        && !c.data.isClimbing
        && !c.data.isRopeClimbing
        && !c.data.isVineClimbing
        && c.data.currentClimbHandle == null;

    /// <summary><see cref="Airborne"/> for longer than the ground flag's single-step drops
    /// (<see cref="GripIntent.OnFeet"/>).</summary>
    private static bool Falling(Character c) =>
        Airborne(c) && !GripIntent.OnFeet(c.data.isGrounded, c.data.sinceGrounded);

    /// <summary>This press closes on the friend the hand holds or reaches for (#451). An ordinary Steam Frame grip reads
    /// as pointing, so a fist means something else only when its aim meets something else, by the index alone since the
    /// other fingers lag the grip. The friend is no rival, nor a thorn or arrow in the player's own body, which the game's
    /// pick can answer whatever the ray meets (Interaction.cs:156-194, :268). One game pick, on a press before the
    /// catch.</summary>
    private static bool ClenchesOnFriend(Hand hand, Character c, VRRig rig, InteractConfig cfg)
    {
        var social = Social.SocialHands.Instance;
        if (!social.TakesClench(c, hand.Left, GesturePosed(hand)))
            return false;
        bool indexOut = LocalAvatar.ControllerCurls(hand.Left).Index < GripIntent.PointedIndex;
        return social.HoldsFriend(hand.Left)
            || AimedAt(hand.Left, indexOut, rig, c, cfg, out var aimed) == AimedTarget.None
            || aimed is CharacterInteractible
            || (aimed is ThornOnMe thorn && thorn.character == c);
    }

    private static bool Holding(Character c, out Item item)
    {
        item = c.data.currentItem;
        return item != null && Hold.Bind(item);
    }

    /// <summary>What a grip of one hand decides, and what it read to decide it (<see cref="Decide"/>).</summary>
    private struct Decision
    {
        public GripPressAction Action;
        public GripContext Ctx;
        public IInteractible Target;

        /// <summary>The point of <see cref="Target"/> nearest the hand.</summary>
        public Vector3 TargetPoint;
        public IGripExtension Extension;

        /// <summary>The fist holds the friend the open palm reaches for (<see cref="ClenchesOnFriend"/>).</summary>
        public bool Clench;
        public HoldProbe Hold;
        public Item Held;

        /// <summary>What the fallback interact would take along the hand's aim (<see cref="AimedPick"/>), or the item
        /// taker the hand points at.</summary>
        public IInteractible Aimed;

        /// <summary><see cref="Target"/> is the open hand's pointed pick past its reach (<see cref="PointPickup"/>).</summary>
        public bool Pointed;

        /// <summary>The pointed pack was dropped as this hand's grab target: its laser is on a take or wear slice of the
        /// wheel drawn over that pack (#257).</summary>
        public bool SkippedPackBehindSlice;

        /// <summary>The free hand's gap (metres, as drawn) to the held item's surface, infinite when no item is held
        /// or this hand holds it; logged with the press, since it decides a body join (#255).</summary>
        public float HeldGap;

        /// <summary>The game-size point of the held item <see cref="HeldGap"/> is measured to.</summary>
        public Vector3 HeldGapPoint;
    }

    /// <summary>
    /// What a grip of this hand would do now: the one decision behind both its press and its glow
    /// (<see cref="GripPreview"/>), so a glowing target is what the grip takes (issue #13: the glow lit the hand's
    /// grab candidate while the press decided a climb). <paramref name="preview"/>: for the glow, which stops when
    /// nothing is in reach, on the aim, under the head's look or at a body slot, whose cell turns grey for this
    /// decision too (<see cref="PressTaker"/>). The grip extensions are asked in both (issue #49: a
    /// rope, vine, friend or belt slot that took the grip left the item under the hand glowing). The press falls back on the target that glowed last
    /// when the closing hand has just left it (<see cref="GrabGrace"/>).
    /// </summary>
    private static Decision Decide(
        Hand hand,
        Character c,
        VRRig rig,
        InteractConfig cfg,
        Transform t,
        bool preview
    )
    {
        var d = default(Decision);
        // A hand that holds a caught friend, or closes on one it reaches for, clenches on them, whatever it passes (#451).
        // In a fall the grip is the wall catch; before the catch a gesture fist, or one that aims at something else, is
        // not theirs.
        var social = Social.SocialHands.Instance;
        if (preview ? social.HoldsFriend(hand.Left) : ClenchesOnFriend(hand, c, rig, cfg))
        {
            d.HeldGap = float.PositiveInfinity; // OnGripPress logs a finite gap from the held item
            d.Extension = social; // the release still ends through EndPress
            d.Clench = true;
            d.Action = GripPressAction.Extension;
            return d;
        }
        var pos = t.position;
        IInteractible target = null;
        var candidate = GrabCandidate.None;
        if (cfg.PhysicalGrab)
        {
            candidate = FindCandidate(
                c,
                Eye(rig),
                pos,
                t.Fingers(),
                cfg.GrabRadius,
                out target,
                out d.TargetPoint
            );
            if (target == null && !preview && Graced(hand, c, pos, cfg))
            {
                target = hand.Shown;
                d.TargetPoint = hand.ShownPoint;
                candidate = target is Item ? GrabCandidate.Item : GrabCandidate.Interactible;
            }
        }
        // The pointed wheel is drawn over its own pack (#257): a hand whose laser is on one of its take or wear slices
        // means the slice, not that pack in reach behind it, live or kept by GrabGrace (vr.590: the refused take picked
        // the pack up).
        if (target != null && Inventory.PackPanel.Instance.SliceOverPack(hand.Left, target))
        {
            target = null;
            candidate = GrabCandidate.None;
            d.SkippedPackBehindSlice = true;
        }
        // Nothing at the hand: the loose item an open hand's aim holds on, within the game's reach and in sight of the
        // eyes (#270). Never past an item taker while an item is held: the gem on the statue (#251).
        Item far = null;
        Vector3 farAt = default;
        DenyReason why;
        bool pointedReady =
            target == null
            && cfg.PhysicalGrab
            && cfg.HandAimedInteract
            && !GesturePosed(hand)
            && PointPickup.Armed(hand.Left, out far, out why, out farAt)
            && why == DenyReason.None
            && (c.data.currentItem == null || TakerAhead(hand.Left, rig, c) == null);
        var curls = LocalAvatar.ControllerCurls(hand.Left);
        bool pointing = GripIntent.IsPointing(curls);
        // By the index alone at the press too: middle and ring can lag the grip a few frames, and the fist must take the
        // line the open hand was promised, not the head's item.
        if (target == null && !pointedReady)
            d.Aimed = AimedPick(hand, c, rig, cfg, GripIntent.MayPoint(curls));
        // Loose item before a taker, an item held: the coming finger pose decides between them (#251), so no promise.
        if (
            preview
            && !pointing
            && d.Aimed is Item
            && c.data.currentItem != null
            && TakerAhead(hand.Left, rig, c) != null
        )
            d.Aimed = null;
        bool atSlot = preview && Inventory.BodyInventory.Instance.AtSlot(hand.Left);
        if (
            preview
            && target == null
            && !pointedReady
            && d.Aimed == null
            && HeadPick == null
            && !atSlot
        )
            return d;
        bool holding = Holding(c, out var item);
        bool thisHolds = holding && LocalHold.ItemInLeftHand == hand.Left;
        d.Held = holding ? item : null;
        d.HeldGap =
            holding && !thisHolds
                ? HeldSurfaceGap(item, pos, out d.HeldGapPoint)
                : float.PositiveInfinity;
        var ctx = new GripContext
        {
            PhysicalGrab = cfg.PhysicalGrab,
            PhysicalClimb = cfg.PhysicalClimb,
            Candidate = candidate,
            HoldingItem = holding,
            ThisHandHolds = thisHolds,
            HeldHandedness = holding ? Hold.Profile.Handedness : Handedness.OneHand,
            // Vanilla joins the left hand to every item that is not rightHandOnly (CharacterItems.cs:641-651), the
            // parasol too; with its runner on, the free hand on a held parasol is the runner's grip extension, which
            // a join here would pre-empt (extensions are never asked once the press is SecondHand). Only while the
            // runner can claim it (ParasolRunner.ClaimPress: grounded, not climbing): mid-glide the hand joins.
            HeldBothHandsInGame = holding && BothHandsInGame(c, item),
            // A held pack hangs from its strap (carried or not, the backpack wheel on or off), and a laser on a wheel
            // slice that would take or wear claims the grip: neither joins the held item (#257, vr.594 and vr.588;
            // PackPanel.ClaimPress, which claims only a Take or Wear slice, is asked instead).
            HeldStrapCarry = holding && item is Backpack,
            OnPanelRow =
                Inventory.PackHold.PanelOn
                && Inventory.PackPanel.Instance.OnRow(hand.Left)
                && Inventory.PackPanel.Instance.HandAct(hand.Left)
                    is Inventory.RowAct.Take
                        or Inventory.RowAct.Wear,
            NearHeldItem = d.HeldGap <= HeldBodyJoinReach,
            AtSecondGrip = holding && !thisHolds && AtSecondGrip(SecondGripProbe(hand.Left, t)),
            BodyClimbing =
                c.data.isClimbing || !GripIntent.OnFeet(c.data.isGrounded, c.data.sinceGrounded),
            OnWall = c.data.isClimbing,
            Airborne = Airborne(c),
            PointedItem = pointedReady,
        };
        ctx.Pointing = pointing;
        // A pointed-only glow needs no game pick: the press still runs it. At a body slot a pointed taker wins the grip.
        IInteractible aimedTarget = null;
        if (!preview || target != null || d.Aimed != null || atSlot)
            ctx.Aimed = AimedAt(hand.Left, ctx.Pointing, rig, c, cfg, out aimedTarget);
        if (ctx.Aimed == AimedTarget.ItemTaker)
            d.Aimed = aimedTarget;
        // Right at the held item's second grip, within the grab radius: the one place a pointing hand still joins it.
        ctx.AtSecondGripTight =
            holding && !thisHolds && AtSecondGrip(SecondGripProbe(hand.Left, t), cfg.GrabRadius);
        // The narrow cone, not the reach's own: that would refuse an ordinary join near a friend who climbs below (#149).
        ctx.ReachingOut = !thisHolds && holding && social.ReachingPast(hand.Left);
        if (cfg.PhysicalClimb)
        {
            d.Hold = ProbeHold(c, rig, pos, t, cfg, d.Held);
            // The same verdict drew the chalk ring, so a ringed hold is a grip that climbs. No surface along the reach
            // but rock right at the hand (beside it): the game's own start check decides.
            ctx.NearClimbable =
                d.Hold.Verdict == HoldVerdict.Grab
                || (!d.Hold.Hit && NearRock(pos, cfg.ClimbRadius, d.Held));
            ctx.HoldConfirmed = d.Hold.Verdict == HoldVerdict.Grab;
        }
        ctx.CandidateIsAimed = target != null && ReferenceEquals(target, aimedTarget);
        ctx.CandidateIsHandle = target is ClimbHandle;
        if (target is ClimbHandle near)
        {
            // To the handle's surface, not its origin (which can sit at the rock face, VR run 60).
            ctx.HandleDistance = HandleSurfaceDistance(near, pos);
            ctx.RockDistance = d.Hold.Hit
                ? Vector3.Distance(pos, d.Hold.Point)
                : float.PositiveInfinity;
        }
        d.Action = GripIntent.OnPress(ctx);
        if (d.Action != GripPressAction.SecondHand)
        {
            // A target at the hand keeps a reach past it (a pointed backpack) out; airborne, the wall catch.
            d.Extension = GripHooks.Claim(
                new GripHookContext(
                    c,
                    hand.Left,
                    pos,
                    d.Held,
                    thisHolds,
                    preview,
                    handBusy: candidate != GrabCandidate.None || ctx.NearClimbable || ctx.Airborne,
                    targetAtHand: candidate != GrabCandidate.None
                )
            );
            ctx.ExtensionClaim = d.Extension != null;
            d.Action = GripIntent.OnPress(ctx);
        }
        if (pointedReady && d.Action == GripPressAction.GrabItem && candidate == GrabCandidate.None)
        {
            target = far;
            d.TargetPoint = farAt;
            d.Pointed = true;
        }
        d.Ctx = ctx;
        d.Target = target;
        return d;
    }

    /// <summary>The item taker a pointing ray from this hand would meet past loose items within the hand-aimed reach
    /// (<see cref="TakerPast"/>, the reach as in <see cref="PickFrom"/>), or null.</summary>
    private static IInteractible TakerAhead(bool left, VRRig rig, Character c)
    {
        var aim = rig.Aim(left);
        var cam = MainCamera.instance;
        var interaction = Interaction.instance;
        if (aim == null || cam == null || interaction == null)
            return null;
        float reach = interaction.distance - Vector3.Distance(cam.transform.position, aim.position);
        return reach > 0f ? TakerPast(c, aim.position, aim.forward, reach) : null;
    }

    /// <summary>With no target at the hand, a press now still takes the one that glowed last (<see cref="GrabGrace"/>).</summary>
    private static bool Graced(Hand hand, Character c, Vector3 pos, InteractConfig cfg) =>
        cfg.PhysicalGrab
        && hand.Shown != null
        && GrabGrace.Keeps(
            Time.unscaledTime - hand.ShownAt,
            Vector3.Distance(pos, hand.ShownPoint),
            cfg.GrabRadius
        )
        && StillThere(hand.Shown, c);

    /// <summary>A target that glowed is still there to take: not destroyed, hidden by a pickup or held.</summary>
    private static bool StillThere(IInteractible target, Character c) =>
        target is Component comp
        && comp != null
        && comp.gameObject.activeInHierarchy
        && !ReferenceEquals(target, c.data.currentItem)
        && target.IsInteractible(c);

    /// <summary>
    /// The glow's target for this hand (<see cref="GripPreview"/>): what its grip would take now, read every frame up
    /// to the press while the hand is open, free and tracked, from <see cref="Decide"/>. Nothing while input is blocked,
    /// since a grip then presses nothing.
    /// </summary>
    private static void UpdatePreview(
        Hand hand,
        Character c,
        VRRig rig,
        InteractConfig cfg,
        bool active
    )
    {
        hand.Preview = null;
        hand.PreviewAny = false;
        hand.TakesHover = false;
        hand.PressTaker = null;
        hand.PreviewFrame = Time.frameCount;
        var t = rig.Hand(hand.Left);
        if (
            !active
            || t == null
            || !VRInput.Hand(hand.Left).Tracked
            || hand.Grip.Held
            || hand.Action != GripPressAction.None
            // The holding hand's grip is a regrip: nothing to glow.
            || (c.data.currentItem != null && LocalHold.ItemInLeftHand == hand.Left)
        )
            return;
        // The pointed pick walks only on the feet, off any climb, and while the aim is no one else's.
        if (
            cfg.PhysicalGrab
            && cfg.HandAimedInteract
            && !c.data.isClimbing
            && GripIntent.OnFeet(c.data.isGrounded, c.data.sinceGrounded)
            && AimFree(hand)
            && !GesturePosed(hand)
        )
            PointPickup.Walk(hand.Left, c, rig);
        var d = Decide(hand, c, rig, cfg, t, preview: true);
        // A pointed pick is the aim's glow, not a target at the hand.
        hand.PreviewAny = d.Target != null && !d.Pointed;
        // The press would take the target that glowed a moment ago, which the glow no longer shows.
        if (
            d.Action == GripPressAction.Extension
            && (d.Target != null || !Graced(hand, c, t.position, cfg))
        )
            hand.PressTaker = d.Extension;
        // The fallback interact is a promise only while the game can take it (InteractReady).
        if (d.Action == GripPressAction.Interact && InteractReady)
        {
            hand.Preview = d.Aimed;
            hand.TakesHover = true;
            return;
        }
        if (d.Action is not (GripPressAction.GrabItem or GripPressAction.GrabInteractible))
            return;
        hand.Preview = d.Target;
        // A pointed glow is the aim's: the hand keeps its last grab target for GrabGrace.
        if (d.Pointed)
            return;
        hand.Shown = d.Target;
        hand.ShownAt = Time.unscaledTime;
        hand.ShownPoint = d.TargetPoint;
    }

    private static void OnGripPress(
        Hand hand,
        Character c,
        VRRig rig,
        InteractConfig cfg,
        float now
    )
    {
        var t = rig.Hand(hand.Left);
        var pos = t.position;
        int cues = Affordance.Count;
        hand.Refused = false;
        hand.Armed = ReleaseArming.OnPress();
        hand.StopWaiting();
        // A fresh close keeps what the hand holds or is about to hold.
        hand.Release.Clear();
        hand.ReleaseItem = null;
        var d = Decide(hand, c, rig, cfg, t, preview: false);
        LastGripSkippedPack = d.SkippedPackBehindSlice;
        UseProbe(d.Hold);
        var ctx = d.Ctx;
        var action = d.Action;
        var target = d.Target;
        hand.PointedGrab = action == GripPressAction.GrabItem && d.Pointed;
        var extension = d.Extension;
        var item = d.Held;
        bool holding = ctx.HoldingItem;
        bool thisHolds = ctx.ThisHandHolds;
        var kind = d.Hold.Kind;
        var hook = new GripHookContext(c, hand.Left, pos, item, thisHolds);
        // The curls the grip's intent read (point, thumb), so a pose left over from another step shows.
        var curls = LocalAvatar.ControllerCurls(hand.Left);
        // What the game's interact would act on, by name: a grip with no candidate presses it (#281).
        var hovered = Interaction.instance != null ? Interaction.instance.currentHovered : null;
        string hovers = hovered switch
        {
            null => "nothing",
            Component h when h != null => h.name,
            _ => hovered.GetType().Name,
        };
        // What the grip is on, ready or not, by the rule of its glow; a rope under the head still gets its "Too far".
        bool otherAims = GripPreview(!hand.Left) != null;
        var offered =
            d.Aimed
            ?? (
                GripIntent.FallbackPick(true, false, otherAims) == PickSource.Head ? HeadPick : null
            );
        hand.Pick =
            action == GripPressAction.Interact
                ? GripIntent.FallbackPick(InteractReady, d.Aimed != null, otherAims)
                : PickSource.None;
        hand.Line =
            hand.Pick == PickSource.Hand
            && !ctx.Pointing
            && !GesturePosed(hand)
            && Climbable(offered)
            && !GripIntent.FallbackTakesClimbable(cfg.PhysicalGrab, false)
                ? offered
                : null;
        string picked = "";
        if (target != null && !d.Pointed)
            picked = System.FormattableString.Invariant(
                $" {Physical.WorldHolds.Name(target)} at {Vector3.Distance(pos, d.TargetPoint):0.000} m{(lastNext != null ? $", next {Physical.WorldHolds.Name(lastNext)} at {lastNextGap:0.000} m" : "")}"
            );
        LastGripNote = System.FormattableString.Invariant(
            $"{(hand.Left ? "L" : "R")} grip {action}: near climbable {ctx.NearClimbable} (probe {probeVerdict}, hit {probeHit}, {probeAngle:0} deg, allowance {probeAllowance:0.00} m), pointed at a taker {ctx.PointedAtTaker}, body climbing {ctx.BodyClimbing}, eye-hand {Vector3.Distance(Eye(rig), pos):0.00} m, candidate {ctx.Candidate}{picked} ({lastReachable} in reach, {lastHidden} out of sight), curls thumb {curls.Thumb:0.00} index {curls.Index:0.00} middle {curls.Middle:0.00}, pointing {ctx.Pointing}, second grip {(ctx.AtSecondGripTight ? "tight" : ctx.AtSecondGrip ? "loose" : "no")}, candidate aimed {ctx.CandidateIsAimed}{(ctx.CandidateIsHandle ? $", handle {ctx.HandleDistance:0.00} m vs rock {ctx.RockDistance:0.00} m" : "")}, pointed item {ctx.PointedItem}, game hovers {hovers}{(d.SkippedPackBehindSlice ? ", the pointed pack behind its slice skipped" : "")}, takes from {hand.Pick}: {(hand.Pick == PickSource.None ? "nothing" : Physical.WorldHolds.Name(offered))}"
        );
        if (!float.IsPositiveInfinity(d.HeldGap))
            LastGripNote += System.FormattableString.Invariant(
                $", held surface {d.HeldGap:0.000} m as drawn (joins within {HeldBodyJoinReach:0.00}), measured to {HeldItemScale.ToVisual(item, d.HeldGapPoint):F3} (game size {d.HeldGapPoint:F3}) from the controller {pos:F3}, item at {item.transform.position:F3} turned {item.transform.eulerAngles:F1} drawn x{HeldItemScale.Factor(item):0.00} in the {(LocalHold.ItemInLeftHand ? "left" : "right")} hand"
            );
        Diagnostics.DebugLog.GripNote(hand.Left, LastGripNote);
        // The head is on a rope, vine or handle the fallback interact will not take (InteractPatches.Raycasts, #281):
        // "Too far" at the hand, not a silent fist. Only this hand pointing makes the pick its own aim. A fist posed for
        // a gesture stays quiet.
        bool refusedLine =
            action == GripPressAction.Interact
            && !GesturePosed(hand)
            && Climbable(offered)
            && offered is Component far
            && far != null
            && !GripIntent.FallbackTakesClimbable(cfg.PhysicalGrab, d.Aimed != null);
        if (refusedLine)
            Affordance.Deny(
                hand.Left,
                offered.Center(),
                DenyReason.OutOfReach,
                Affordance.Hints ? DenyHint.Range(pos, offered.Center(), cfg.GrabRadius) : default
            );
        if (d.Pointed && target is Item pointed)
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[interact] pointed pickup: {(hand.Left ? "left" : "right")} hand takes {pointed.name}, {Vector3.Distance(Eye(rig), d.TargetPoint):0.00} m from the eye"
                )
            );
        // A grip closed in the air on no hold yet keeps catching while it stays closed (RetryClimb), as the flat game's
        // held climb button catches the first wall in reach (CharacterClimbing.cs:582).
        hand.Catching = action == GripPressAction.None && ctx.Airborne && cfg.PhysicalClimb;
        if (hand.Catching)
            hand.ClimbRetryUntil = now;
        switch (action)
        {
            case GripPressAction.Extension:
                hand.Extension = extension;
                if (d.Clench)
                    Social.SocialHands.Instance.BeginClench(hand.Left);
                else
                    extension.BeginPress(hook);
                break;
            case GripPressAction.GrabItem:
                // Beside a Held pack carry the grab goes into this hand, as the game's equip does (Inventory.PackHold).
                bool pocketing =
                    holding && !Inventory.PackHold.Instance.IsHeldCarry(c.data.currentItem);
                // A free hand's pocketing grab with every pocket full would land in the game's temporary slot
                // (Player.cs:137-141), which vanilla only fills with the item it then puts in hand (CharacterItems.cs:457).
                if (
                    pocketing
                    && target is Item stow
                    && stow is not Backpack
                    && !PocketFree(c.player)
                )
                {
                    Affordance.Deny(
                        hand.Left,
                        stow.Center(),
                        DenyReason.PocketsFull,
                        default,
                        stow
                    );
                    hand.Action = GripPressAction.None;
                    hand.AimedTaker = false;
                    return;
                }
                hand.Target = target;
                FreeInteract(hand);
                // A free hand's grab while another item is held goes to the pockets: the held hand stays as it is.
                if (!pocketing)
                {
                    pendingLeft = hand.Left;
                    pendingTime = now;
                    NoteGrab(hand.Left, target, now);
                }
                BeginPickup(hand, c, target, now, pocketing);
                break;
            case GripPressAction.GrabInteractible:
                hand.Target = target;
                FreeInteract(hand);
                // A hang these hands take gets its one cue from ClimbHands.Anchor instead.
                if (!Climb.ClimbHands.TakesGrab(target))
                    Haptics.Play(hand.Left, HapticVocabulary.Thunk());
                break;
            case GripPressAction.SecondHand:
                // A book has no body join: away from a point offered to this hand, the press joins nothing.
                if (BookJoinRefused(c, hand.Left, t, out var why))
                {
                    // Both book refusals are haptic only (cue-audit R1, R31): no second-grip ring there already says so.
                    Affordance.BuzzAtHand(hand.Left, why);
                    hand.Action = GripPressAction.None;
                    hand.AimedTaker = false;
                    return;
                }
                LocalHold.TwoHand = true;
                Haptics.Play(hand.Left, HapticVocabulary.Tick);
                break;
            case GripPressAction.Climb:
                // The fall this grab stops, read before the climb start resets the body's motion.
                float fall = c.data.isClimbing ? 0f : recentFall;
                LastCatchFall = fall;
                float recover = RecoverWait(c);
                // In the air under the game's climb hold (the hook pull's own fall timer included, RescueHook.cs:407)
                // the climb would be dropped as it starts: the grip catches once the body can hold.
                bool tumbling =
                    ctx.Airborne
                    && c.data.currentRagdollControll < TraversalRefusal.ClimbHoldControl;
                if (recover > 0f || tumbling)
                {
                    // Still tumbling out of a fall (a rescue-hook pull ends at control 0): the game would let go of
                    // the climb on its next step (CharacterClimbing.cs:152), so the closed grip catches once it holds.
                    action = GripPressAction.None;
                    hand.ClimbRetryUntil = now + recover + RegrabWait;
                    hand.Catching = ctx.Airborne;
                }
                else if (StartClimb(c, rig, pos, cfg))
                    CatchPulse(hand.Left, kind, fall, cfg);
                else
                {
                    action = GripPressAction.None;
                    // CanClimb is false for as long as the body is on a rope or vine (CharacterClimbing.cs:601-608), so the
                    // hand waits on the rock for the other one to let the line go.
                    if (OnLine(c))
                    {
                        hand.FromLine = true;
                        hand.ClimbRetryUntil = now + LineWait;
                        Affordance.Contact(hand.Left);
                    }
                    // CanClimb is false for 0.2 s after any climb ends (CharacterClimbing.cs:595-599,
                    // Character.cs:1183-1185): a quick regrab after a drop would be lost, so it waits that out.
                    else if (RegrabCooldown(c))
                        hand.ClimbRetryUntil = now + RegrabWait;
                    else
                        DenyClimb(c, rig, hand.Left, pos);
                }
                break;
            case GripPressAction.Regrip:
                Haptics.Play(hand.Left, HapticVocabulary.Tick);
                // The item hand closed on a piton or handle: it keeps its item and does not hang. Say so, and point
                // at the other hand, which is free to take it (HandsFull).
                if (ctx.CandidateIsHandle && target is ClimbHandle)
                    Affordance.DenyAtHand(
                        hand.Left,
                        DenyReason.HandsFull,
                        Affordance.Hints ? DenyHint.OtherHand(hand.Left) : default
                    );
                break;
            case GripPressAction.Interact:
                float pressedAt = Time.unscaledTime; // InteractAt's clock
                hand.InteractAt = GripIntent.GestureInteractAt(
                    pressedAt,
                    GesturePosed(hand),
                    pressedAt,
                    pressedAt
                );
                break;
        }
        hand.Action = action;
        hand.AimedTaker = action == GripPressAction.Interact && ctx.PointedAtTaker;
        // Nothing takes this grip: a missed catch, or an interact on nothing or that the game swallows.
        bool unclaimed =
            (action == GripPressAction.None && !hand.FromLine)
            || (
                action == GripPressAction.Interact
                && !refusedLine
                && (offered == null || !InteractReady)
            );
        // A snowball too big to lift, which the grab search skipped (blockInteraction, Snowball.cs:176-177): Too heavy,
        // the haptic-only deny (#211). First: the hand is on the ball, not on the ground the probe may read past it.
        // Snowball sits on the Item's own object (ItemComponent.Awake, ItemComponent.cs:23).
        if (
            unclaimed
            && cfg.PhysicalGrab
            && blockedItem != null
            && blockedItem.GetComponent<Snowball>() is { } ball
        )
            Affordance.Deny(
                hand.Left,
                ball.transform.position,
                DenyReason.TooHeavy,
                default,
                blockedItem
            );
        // A wall-like surface the game will not grab, and nothing else took the grip: the hand slides off it.
        else if (probeRefused && unclaimed)
            DenySlope(hand.Left);
        // On rock past the game's reach from the camera, or closed short of a climbable wall (rock just past the grab
        // reach would otherwise get no cue at all, VR run 64): "too far". Not yet for a grip that keeps catching in
        // the air: the body may still carry the hand into reach, and one that never gets there hears it on landing.
        else if (
            unclaimed
            && !hand.Catching
            && (
                probeVerdict == HoldVerdict.OutOfReach
                || (
                    probeVerdict == HoldVerdict.Approach
                    && ReachAttempt(hand, c, rig, ctx, holding && thisHolds, pos, now)
                )
            )
        )
            DenyReach(hand.Left, rig, pos, cfg);
        // A pointed pick the game would refuse (#270). Only when the hand-aimed pick finds nothing: the hand's own cast
        // (InteractPatches.Raycasts) may take an item the eye cannot reach or see, so "Too far" or "Can't see" there
        // would be wrong. An index already straight whose fist does not yet read as pointing (Middle/Ring lagging the
        // grip) points next frame and gets that pick.
        else if (
            unclaimed
            && !hand.Catching
            && !ctx.BodyClimbing
            && cfg.HandAimedInteract
            && !GesturePosed(hand)
            && PointPickup.Armed(hand.Left, out _, out var refused, out var at)
            && refused != DenyReason.None
            && ctx.Aimed == AimedTarget.None
            && (
                ctx.Pointing
                || curls.Index >= GripIntent.PointedIndex
                || AimedAt(hand.Left, true, rig, c, cfg, out _) == AimedTarget.None
            )
        )
        {
            var gameReach = Interaction.instance;
            Affordance.Deny(
                hand.Left,
                at,
                refused,
                refused == DenyReason.OutOfReach && Affordance.Hints && gameReach != null
                    ? DenyHint.Range(Eye(rig), at, PointPickup.Reach(gameReach))
                    : default
            );
        }
        // The other hand holds an item: the game reaches for nobody (CharacterGrabbing.CanGrab), and a fist closed on that
        // friend asks why (#451). Told here, not by the reach's own cue: this press presses interact, which ends the reach
        // (HandBusy).
        else if (
            unclaimed
            && holding
            && !hand.Catching
            && !GesturePosed(hand)
            && Social.SocialHands.Instance.ReachingOut(hand.Left)
        )
            Affordance.DenyAtHand(hand.Left, DenyReason.HandsFull, DenyHint.OtherHand(hand.Left));
        hand.Refused = Affordance.Count != cues;
    }

    /// <summary>"Too far" for a fist that closed on a distant line with its index straight and never read as pointing,
    /// the only fist that takes one (<see cref="GripIntent.LateLine"/>, #281).</summary>
    private static void CueLateLine(Hand hand, VRRig rig, InteractConfig cfg)
    {
        if (hand.Line == null)
            return;
        bool closed = hand.Grip.Held;
        var step = GripIntent.LateLine(
            GripIntent.IsPointing(LocalAvatar.ControllerCurls(hand.Left)),
            // Its interact went to something else, or another grab or a gesture took the fist over.
            !InteractReady
                || hand.Target != null
                || (closed && hand.Action != GripPressAction.Interact),
            closed,
            Time.unscaledTime - hand.GripAt
        );
        if (step == LineStep.Wait)
            return;
        var line = hand.Line;
        hand.Line = null;
        var t = rig.Hand(hand.Left);
        if (step == LineStep.Drop || t == null || line is not Object live || live == null)
            return;
        var at = line.Center();
        hand.Refused = true;
        Affordance.Deny(
            hand.Left,
            at,
            DenyReason.OutOfReach,
            Affordance.Hints ? DenyHint.Range(t.position, at, cfg.GrabRadius) : default
        );
    }

    /// <summary>The probe's rock is too flat or overhangs too far for the game to grab.</summary>
    private static void DenySlope(bool left) =>
        Affordance.Deny(
            left,
            probePoint,
            probeAngle > 90f ? DenyReason.Overhang : DenyReason.TooFlat
        );

    /// <summary>The probe's rock is past the reach: past the game's reach from the camera, "too far" with where that
    /// reach ends; just past the grab reach (<see cref="HoldVerdict.Approach"/>), "too far" with the hand's reach.</summary>
    private static void DenyReach(bool left, VRRig rig, Vector3 pos, InteractConfig cfg)
    {
        if (probeVerdict == HoldVerdict.OutOfReach)
            Affordance.Deny(
                left,
                probePoint,
                DenyReason.OutOfReach,
                DenyHint.Range(Eye(rig), probePoint, GameClimbRay)
            );
        else if (probeVerdict == HoldVerdict.Approach)
            Affordance.Deny(
                left,
                probePoint,
                DenyReason.OutOfReach,
                DenyHint.Range(pos, probePoint, cfg.ClimbRadius + probeAllowance)
            );
    }

    /// <summary>One frame of interact up before a new grab presses it (<see cref="Inject"/>).</summary>
    private static bool interactGap;

    /// <summary>
    /// A grab is starting while the other hand's fallback grip already holds the game's interact on nothing being
    /// held: the game only acts on an interact pressed after a release (<c>readyToInteract</c>, Interaction.cs:109-124),
    /// so that closed fist silently swallowed every grab of this hand. The fist lets go of its interact (it pressed it
    /// on nothing a hold uses) and interact is up for one frame. A running hold interaction (a lid, a pillar) keeps it.
    /// </summary>
    private static void FreeInteract(Hand hand)
    {
        var other = Other(hand);
        var interaction = Interaction.instance;
        // A grab the game already took (the other hand's rope) keeps interact down while its grip stays closed, and the
        // game takes a press only after interact was up (Interaction.cs:109-124): up for a frame, or this grab is lost.
        if (
            other.Action == GripPressAction.GrabInteractible
            && (interaction == null || interaction.currentHeldInteractible == null)
        )
        {
            interactGap = true;
            return;
        }
        if (
            other.Action != GripPressAction.Interact
            || (interaction != null && interaction.currentHeldInteractible != null)
        )
            return;
        other.Action = GripPressAction.None;
        interactGap = true;
    }

    /// <summary>
    /// The game's interact, pressed by a grip that fell back to it (<see cref="GripPressAction.Interact"/>), is picking
    /// up <paramref name="item"/> (InteractPatches.Raycasts, the frame Interaction.DoInteraction calls Item.Interact,
    /// Interaction.cs:116-124). The item belongs to that grip like one it grabbed: it lands in that hand, and opening the
    /// hand drops or throws it. Before this a pickup by the head's or a pointing hand's aim went to the dominant hand
    /// and stayed there until the grip closed once more.
    /// </summary>
    /// <returns>Whether the game may go on with the pickup: false for a ground pack refused with the back full.</returns>
    internal static bool InteractPicking(Item item)
    {
        var c = Character.localCharacter;
        if (
            item == null
            || c == null
            || (
                c.data.currentItem != null
                && !Inventory.PackHold.Instance.IsHeldCarry(c.data.currentItem)
            )
        )
            return true;
        Asked(item);
        // A pack with the back slot full: Item.Interact returns before any RPC (Item.cs:578-581; HasEmptySlot is the
        // back slot for a Backpack, Player.cs:278-281), so no DenyPickupRPC comes and the cue goes here: BackTaken,
        // as the Wear slice says it, not a full belt (#400).
        bool backFull =
            item is Backpack
            && Inventory.PackHold.PanelOn
            && c.player != null
            && !c.player.HasEmptySlot(item.itemID);
        foreach (var hand in Hands)
        {
            // Only the grip the pick was made for: the other fist may be closed on nothing, or on what it took.
            if (!hand.Injected || !Picks(hand.Left))
                continue;
            // A posed tap (TapPending) presses with the grip already open: no grab to hand over, but the item still
            // goes to the hand that tapped (#141).
            if (hand.Action == GripPressAction.Interact)
            {
                // Interact repeats every frame the grip holds it: one cue per grip (the release clears Target).
                if (backFull && !ReferenceEquals(hand.Target, item))
                    Affordance.Deny(hand.Left, item.Center(), DenyReason.BackTaken);
                hand.Target = item;
            }
            else if (hand.Action != GripPressAction.None)
                continue;
            else if (backFull)
                Affordance.Deny(hand.Left, item.Center(), DenyReason.BackTaken, default, item);
            if (backFull)
                return false;
            pendingLeft = hand.Left;
            pendingTime = Time.time;
            NoteGrab(hand.Left, item, Time.time);
            return true;
        }
        return true;
    }

    /// <summary>
    /// Keeps where the <paramref name="left"/> hand closed on <paramref name="target"/> at a pickup, when the item's
    /// main grip follows it (a grip along a line, or a book's edge or tray), kept apart from <see cref="pendingTime"/>,
    /// which the arrival resets: the hand bone as an item-frame point, at game size since the item is not held yet. A
    /// hand farther than <see cref="HeldSurfaceReach"/> off the item (a pointed pickup) keeps the default grip: its
    /// point would only pin the grip to an end of the line.
    /// </summary>
    private static void NoteGrab(bool left, IInteractible target, float now)
    {
        grabItem = null;
        if (target is not Item item || item == null)
            return;
        bool picks =
            (GripAlong.TryGet(item.name, out var line) && line.AtPickup)
            || BookGrip.TryGet(item.name, out _);
        var t = VRRig.Instance != null ? VRRig.Instance.Hand(left) : null;
        var bones = HandRig.Built(left);
        if (!picks || t == null || bones == null || !NearItem(item, t.position, HeldSurfaceReach))
            return;
        bones.BoneFromController(t.position, t.rotation, out var bone, out _);
        grabPoint = item.transform.InverseTransformPoint(bone);
        grabItem = item;
        grabLeft = left;
        grabTime = now;
        GrabFrame = Time.frameCount;
    }

    /// <summary>
    /// The free hand's press on the held book is refused (<see cref="ItemHoldInfo.JoinRefusedAt"/>, with
    /// <paramref name="why"/>): the taken tray or the other hand's edge, or no point offered to it in reach. The hand
    /// bone (<see cref="SecondGripProbe"/>, as the ring and <see cref="AtSecondGrip"/> measure a book), mapped from its
    /// drawn place to game size in the item frame as <see cref="ItemHoldInfo.SecondSpotWorld"/> maps it. False for any
    /// other item.
    /// </summary>
    private static bool BookJoinRefused(Character c, bool left, Transform t, out DenyReason why)
    {
        why = DenyReason.None;
        var item = c.data.currentItem;
        if (item == null || !Hold.Bind(item) || !Hold.IsBook)
            return false;
        var bone = SecondGripProbe(left, t);
        var local = item.transform.InverseTransformPoint(HeldItemScale.FromVisual(item, bone));
        return Hold.JoinRefusedAt(local, LocalHold.ItemInLeftHand, out why);
    }

    /// <summary>Self-test vr.596: the frame the last pickup choice point was taken (<see cref="NoteGrab"/>).</summary>
    internal static int GrabFrame { get; private set; } = -1;

    /// <summary>
    /// Once the grabbed item is in hand and its fit and main line are in, its main grip goes where the grabbing hand
    /// closed (<see cref="ItemHoldInfo.ChoiceAt"/>), measured in the hold of the hand it landed in
    /// (<see cref="TrackHeldItem"/> moves <see cref="grabLeft"/> there), within <see cref="PendingSeconds"/> of the
    /// grab; past that the default grip stays, logged once. A hand change before the choice is in (HandOff) drops it.
    /// </summary>
    private static void ApplyGrabChoice(Character c, float now)
    {
        if ((object)grabItem == null)
            return;
        var item = c.data.currentItem;
        bool arrived = item != null && SameInstance(grabItem, item);
        if (now - grabTime >= PendingSeconds)
        {
            if (arrived)
                Plugin.Log.LogInfo(
                    $"[interact] grip choice {item.name}: fit or main line not ready in {PendingSeconds:0} s, default grip"
                );
            grabItem = null;
            return;
        }
        if (!arrived)
            return;
        if (LocalHold.GripChoice != 0 || LocalHold.ItemInLeftHand != grabLeft)
        {
            grabItem = null;
            return;
        }
        // The main line is walked over the frames after the fit (ItemHoldInfo.MainWalk): until then every choice is 0.
        // A book has no main line: its choice is its edge or tray.
        if (!Hold.Bind(item) || !Hold.FitReady || (!Hold.IsBook && Hold.MainLinePending))
            return;
        LocalHold.GripChoice = Hold.ChoiceAt(grabPoint, grabLeft);
        grabItem = null;
    }

    /// <summary>
    /// The game's interact, pressed by a free hand's fallback grip while the other hand holds an item, is about to
    /// pick up <paramref name="item"/>, the one the head or a pointing hand hovers (and the game lights). It goes to the
    /// pockets as a free hand's grab of it would (<see cref="BeginPickup"/>, kept out of the hand by
    /// <see cref="InteractPatches.KeepHeldOnPocket"/>), or is refused with its reason. Before, the grip did nothing on
    /// it, without a cue (issue #13). With <c>Inventory.PackPanel</c> on a ground pack is picked up too: it goes to the
    /// back slot (or is refused, the back full), and a grip still closed carries it (#253). With the panel off the
    /// game's own backpack wheel opens on it, as in vanilla, and can stash the held item.
    /// </summary>
    /// <returns>Whether the game may go on with the pickup.</returns>
    internal static bool InteractPocketing(Item item)
    {
        var c = Character.localCharacter;
        bool pack = item is Backpack;
        if (
            item == null
            || c == null
            || c.data.currentItem == null
            || Inventory.PackHold.Instance.IsHeldCarry(c.data.currentItem)
        )
            return false;
        foreach (var hand in Hands)
        {
            if (hand.Action != GripPressAction.Interact || !hand.Injected || !Picks(hand.Left))
                continue;
            // Refused already: the game stays ready while nothing is picked, so this comes every frame of the grip.
            if (ReferenceEquals(hand.Target, item))
                return false;
            hand.Target = item;
            // Aimed at a taker, but this item lies in front with no taker behind it (InteractPatches.Raycasts looked):
            // no pocketing the player did not ask for, and no silent grip either (#251).
            if (hand.AimedTaker)
            {
                Affordance.Deny(hand.Left, item.Center(), DenyReason.InTheWay, default, item);
                return false;
            }
            // Panel off: the game's interact opens its backpack wheel (Interaction.cs:111-124, Backpack.cs:34-36),
            // WheelHold keeps interact held for this grip, and the wheel chooses and closes on release
            // (BackpackWheel.cs:96-100). Vanilla, so no pickup and no cue.
            if (pack && !Inventory.PackHold.PanelOn)
                return true;
            // A pack goes to the back slot, not a hotbar pocket: BeginPickup checks that one.
            if (!pack && !PocketFree(c.player))
            {
                Affordance.Deny(hand.Left, item.Center(), DenyReason.PocketsFull, default, item);
                return false;
            }
            BeginPickup(hand, c, item, Time.time, pocketing: true);
            // Confirmed already: BeginPickup refused it with a cue.
            return !hand.Confirmed;
        }
        return false;
    }

    /// <summary>
    /// The grip is a real climb attempt (<see cref="TraversalRefusal.ReachAttempt"/>): not pointing, no item in this
    /// hand or let go within 0.5 s, no item use or interact hold running, and the hand reaching toward the wall or
    /// held out at full stretch.
    /// </summary>
    private static bool ReachAttempt(
        Hand hand,
        Character c,
        VRRig rig,
        in GripContext ctx,
        bool thisHolds,
        Vector3 pos,
        float now
    )
    {
        var held = c.data.currentItem;
        bool casting =
            (
                held != null
                && (held.isUsingPrimary || held.isUsingSecondary || held.castProgress > 0f)
            )
            || (
                Interaction.instance != null && Interaction.instance.currentHeldInteractible != null
            );
        var eye = Eye(rig);
        var dir = pos - eye;
        float eyeToHand = dir.magnitude;
        float approach =
            eyeToHand > 1e-3f ? Vector3.Dot(HandVelocity(hand, rig), dir / eyeToHand) : 0f;
        return TraversalRefusal.ReachAttempt(
            ctx.Pointing,
            thisHolds || now - hand.ItemLeftAt < 0.5f,
            casting,
            approach,
            eyeToHand
        );
    }

    /// <summary>
    /// A pickup grip, before the game decides (Item.Interact, Item.cs:578-596). A pickup it would ignore gets its
    /// refusal now: no free slot, or a non-pocketable item while climbing (it only falls, :584-588). Otherwise the
    /// success tick waits until the item is really taken (<see cref="ConfirmPickup"/>), so the hand never feels a
    /// grab that did not happen. With <c>Inventory.PackPanel</c> off a ground backpack opens its wheel instead
    /// (Backpack.cs:32-35): ticked at once. With it on the pack is a pickup into the back slot like any other, refused
    /// up front when that slot is full (HasEmptySlot checks only it for a Backpack, Player.cs:278-281).
    /// </summary>
    private static void BeginPickup(
        Hand hand,
        Character c,
        IInteractible target,
        float now,
        bool pocketing
    )
    {
        hand.Pocketing = pocketing;
        hand.Confirmed = true;
        hand.Retried = false;
        hand.Gapped = false;
        hand.RetryAt = now + PickupRetry;
        // A worn backpack's slot is the one HasEmptySlot checks for a Backpack (Player.cs:278); with the wheel the
        // ground one is no pickup.
        if (target is Backpack && !Inventory.PackHold.PanelOn)
            Haptics.Play(hand.Left, HapticVocabulary.Thunk());
        else if (target is Item wanted && c.player != null && !c.player.HasEmptySlot(wanted.itemID))
            Affordance.Deny(
                hand.Left,
                wanted.Center(),
                wanted is Backpack ? DenyReason.BackTaken : DenyReason.PocketsFull
            );
        else if (target is Item loose && c.data.isClimbing && !loose.UIData.canPocket)
            Affordance.Deny(hand.Left, loose.Center(), DenyReason.NotWhileClimbing, default, loose);
        else
        {
            hand.Confirmed = false;
            if (pocketing)
                pocketingUntil = now + 3f;
            pickupHand = hand;
            pickupItem = target as Item;
            if (pickupItem != null)
                Asked(pickupItem);
            pickupUntil = now + 3f;
        }
    }

    /// <summary>Takes back a pickup the game has not taken yet (a pointed one that went out of reach or sight): the
    /// grip then holds nothing.</summary>
    private static void CancelPickup(Hand hand)
    {
        hand.Action = GripPressAction.None;
        hand.Target = null;
        hand.PointedGrab = false;
        hand.Confirmed = true;
        if (pickupHand == hand)
        {
            AskedItems.Remove(pickupItem);
            pickupHand = null;
            pickupItem = null;
        }
        if (hand.Pocketing)
            pocketingUntil = -10f;
        else if (pendingLeft == hand.Left)
            pendingTime = -10f;
    }

    /// <summary>One of the hotbar pockets (<c>Player.itemSlots</c>, Player.cs:17) is empty: the temporary slot does not
    /// count.</summary>
    private static bool PocketFree(Player p)
    {
        if (p == null)
            return true;
        foreach (var slot in p.itemSlots)
        {
            if (slot != null && slot.IsEmpty())
                return true;
        }
        return false;
    }

    /// <summary>Until when the master's answer to a free hand's pickup counts as a pocketing one.</summary>
    private static float pocketingUntil = -10f;

    /// <summary>The grip whose item pickup waits for the master's answer (<see cref="PickupAccepted"/>,
    /// <see cref="PickupDenied"/>), and the ground item it asked for.</summary>
    private static Hand pickupHand;

    private static Item pickupItem;
    private static float pickupUntil = -10f;

    /// <summary>The master accepted this player's pickup (CharacterItems.OnPickupAccepted, CharacterItems.cs:440): the
    /// success tick or Stowed notice now, not when the item merely left the world locally (Item.cs:589).
    /// <paramref name="cue"/> false: the caller gives its own cue.</summary>
    /// <returns>Whether the hand that asked is the left one; null when no hand's pickup was waiting.</returns>
    internal static bool? PickupAccepted(byte slotID, bool cue)
    {
        TakeSlotData(slotID);
        var hand = pickupHand;
        pickupHand = null;
        pickupItem = null;
        if (hand == null || Time.time > pickupUntil || hand.Confirmed)
            return null;
        hand.Confirmed = true;
        if (cue)
            PickupDone(hand);
        return hand.Left;
    }

    /// <summary>Pockets full while holding something: the game equipped the picked item over the held one
    /// (<see cref="InteractPatches.KeepHeldOnPocket"/>). A notice at the hand that asked, the item in hand changed;
    /// never the success tick. The notice waits while a refusal shows at that hand or one just played there; then the
    /// hand still gets the notice note and a tick, so the swap is never silent.</summary>
    internal static void PickupSwapped(bool left)
    {
        var rig = VRRig.Instance;
        var t = rig != null ? rig.Hand(left) : null;
        if (
            t != null
            && Affordance.Inform(
                left,
                t.position,
                DenyReason.HappenedHere,
                default,
                HintText.PocketsFullSwapped
            )
        )
            return;
        if (t != null)
            Affordance.Play(CueSound.Notice, t.position, 0.6f);
        Haptics.Play(left, HapticVocabulary.Thunk());
    }

    /// <summary>The master refused the pickup (Item.DenyPickupRPC, Item.cs:599-603, the item back in the world). It is
    /// sent only when AddItem fails (:627, :639), so the cue says pockets full: at the hand that asked, even if it has
    /// opened since.</summary>
    internal static void PickupDenied(Item item)
    {
        if (item == null)
            return;
        AskedItems.Remove(item);
        var hand = pickupHand;
        if (hand == null || item != pickupItem || Time.time > pickupUntil)
        {
            // A button or aimed pickup: the hand nearest the item says it.
            Physical.ItemGestures.PickupRefused(item, DenyReason.PocketsFull);
            return;
        }
        pickupHand = null;
        pickupItem = null;
        hand.Confirmed = true;
        Affordance.Deny(hand.Left, item.Center(), DenyReason.PocketsFull, default, item);
    }

    /// <summary>
    /// A free hand's pocketing pickup is pending: true once, for the game's answer to it, which must then not equip
    /// the new item over the held one (<see cref="InteractPatches.KeepHeldOnPocket"/>).
    /// </summary>
    internal static bool TakePocketing()
    {
        var c = Character.localCharacter;
        // With nothing in hand there is nothing to keep: a stale window must not pocket an ordinary pickup.
        bool take =
            VRSession.Active
            && Time.time <= pocketingUntil
            && c != null
            && c.data.currentItem != null;
        pocketingUntil = -10f;
        return take;
    }

    /// <summary>
    /// Per frame while a pickup grip waits: the success tick once the item is in hand or gone from the world (pocketed,
    /// Item.cs:589). Returns true while this grip should keep pressing interact; one release-and-press after
    /// <see cref="PickupRetry"/> retries a grab the equip cooldown swallowed.
    /// </summary>
    private static bool ConfirmPickup(Hand hand, Character c, Item grabbed, float now)
    {
        // Gone from the world (destroyed after the master's answer) or in hand: done. The tick itself comes from the
        // master's answer (PickupAccepted); this only stops pressing.
        if (grabbed == null || grabbed == c.data.currentItem)
        {
            if (!hand.Confirmed && grabbed != null)
                PickupDone(hand);
            hand.Confirmed = true;
            return false;
        }
        // Hidden while the master decides (Item.cs:589): no press, no retry and no tick until it answers.
        if (!grabbed.gameObject.activeInHierarchy)
            return false;
        if (!hand.Confirmed && !hand.Retried && now >= hand.RetryAt)
        {
            hand.Retried = true;
            return false;
        }
        return true;
    }

    /// <summary>
    /// The grip touched climbable rock but the game's climb start refused it (CharacterClimbing.cs:549-577): the hold
    /// is beyond its reach from the camera (1.25 m, :568; decision D3 keeps that cap for the hand-cast grab), a
    /// climber out of stamina cannot grab again within 1 s of the last grab (:577), and a condor's prey cannot grab
    /// at all (:577). Says which, and for reach marks where the head's reach ends.
    /// </summary>
    private static void DenyClimb(Character c, VRRig rig, bool left, Vector3 handPos)
    {
        if (!c.refs.climbing.CanClimb())
            return;
        var eye = Eye(rig);
        var wall = probeHit ? probePoint : handPos;
        if (c.data.carrierCondor)
        {
            Affordance.Deny(
                left,
                wall,
                DenyReason.Carried,
                Affordance.Hints ? NearestHandle(handPos) : default
            );
            return;
        }
        float distance = Vector3.Distance(eye, wall);
        if (distance > TraversalRefusal.GameWallReach)
            Affordance.Deny(
                left,
                wall,
                DenyReason.OutOfReach,
                DenyHint.Range(eye, wall, GameClimbRay)
            );
        // Any hold within GameWallReach: one between GameClimbRay and it was refused for stamina too, silently.
        else if (
            SinceLastClimbStarted != null
            && SinceLastClimbStarted(c.refs.climbing) <= 1f
            && OutOfStamina(c)
        )
            Affordance.DenyStamina(left, wall);
    }

    /// <summary><c>Character.OutOfStamina</c> (Character.cs:1723-1733, internal): no stamina and no bonus stamina.</summary>
    internal static bool OutOfStamina(Character c) =>
        !c.infiniteStam && c.data.currentStamina < 0.005f && c.data.extraStamina < 0.001f;

    private static void OnGripRelease(
        Hand hand,
        Character c,
        VRRig rig,
        InteractConfig cfg,
        bool active
    )
    {
        var action = hand.Action;
        var extension = hand.Extension;
        var wanted = hand.Target as Item;
        // A quick tap in a gesture pose is a gaze grab whose wait had not run out: it presses interact once (#82),
        // in this frame's Inject (which runs only while active, so a tap never fires late).
        hand.TapPending =
            active
            && action == GripPressAction.Interact
            && GripIntent.ReleaseTaps(
                hand.InteractAt,
                hand.GripAt,
                Time.unscaledTime,
                GestureTook(hand)
            );
        hand.Action = GripPressAction.None;
        hand.Target = null;
        hand.Extension = null;
        if (c.data.currentItem != null && LocalHold.ItemInLeftHand == hand.Left)
            hand.ItemLeftAt = Time.time;
        // The grip opened before the item it took landed in this hand: a client's pickup waits a round trip for the
        // master (Item.cs:589-591, CharacterItems.cs:441-457), and this release used to be lost, the item then
        // arriving in an open hand. It waits for the item instead (ReleaseQueue).
        if (
            active
            && action is (GripPressAction.GrabItem or GripPressAction.Interact)
            && PickupOnTheWay(hand, wanted)
        )
        {
            var velocity = HandVelocity(hand, rig);
            QueueRelease(
                hand,
                wanted,
                GripIntent.OnRelease(
                    true,
                    wanted.UIData.canDrop,
                    velocity.magnitude,
                    cfg.ThrowSpeed,
                    cfg.PhysicalThrow,
                    cfg.ReleaseToDrop
                ),
                velocity
            );
            hand.ReleaseOffersHooks = true;
            return;
        }

        switch (action)
        {
            case GripPressAction.SecondHand:
                LocalHold.TwoHand = false;
                break;
            case GripPressAction.Climb:
                // The climb itself ends in UpdateClimb once the regrip grace runs out with no hand on the wall.
                if (Other(hand).Action != GripPressAction.Climb && cfg.ArmLunge && physicalClimb)
                    TryLunge(hand, c, rig, cfg);
                else if (Other(hand).Action == GripPressAction.Climb)
                    // Every hand-over-hand release lands here: a note, no log line.
                    LastLungeNote = "release: not tried (other hand climbing)";
                else
                    LungeOutcome(
                        cfg.ArmLunge
                            ? "release: not tried (no physical climb)"
                            : "release: not tried (ArmLunge off)"
                    );
                break;
            case GripPressAction.Extension:
            case GripPressAction.GrabItem:
            case GripPressAction.Regrip:
                bool holdingNow = Holding(c, out var item);
                bool thisHolds = holdingNow && LocalHold.ItemInLeftHand == hand.Left;
                var hook = new GripHookContext(
                    c,
                    hand.Left,
                    rig.Hand(hand.Left) != null ? rig.Hand(hand.Left).position : Vector3.zero,
                    holdingNow ? item : null,
                    thisHolds
                );
                // An extension's own grip ends first; if it leaves the release alone and the hand now holds an
                // item (drawn from a slot), the release counts as that hand letting go of its item.
                if (
                    action == GripPressAction.Extension
                    && extension != null
                    && extension.EndPress(hook)
                )
                    break;
                // The primary hand opens while the other hand still grips the item as its second hand: the item
                // stays held and passes to that hand, which becomes the primary (no drop, throw or holster).
                if (thisHolds && HandsOff(hand))
                {
                    HandOff(Other(hand), item);
                    break;
                }
                // No drop or throw while a wheel or menu blocks input: Inject would fire it later, maybe on another item.
                if (!thisHolds || !active)
                    break;
                // Body-relative speed decides a throw, so walking or falling does not turn a release into one.
                var handVelocity = HandVelocity(hand, rig);
                // A throw is never offered to the extensions: their release hook holsters or stashes as it claims
                // (issue #83).
                bool throws = Throws(hand, item, handVelocity, cfg);
                var result = GripIntent.OnRelease(
                    true,
                    item.UIData.canDrop,
                    handVelocity.magnitude,
                    cfg.ThrowSpeed,
                    cfg.PhysicalThrow,
                    cfg.ReleaseToDrop,
                    GripIntent.ReleaseOffersHooks(action, throws) && GripHooks.HeldRelease(hook),
                    hand.Armed
                );
                if (
                    result == GripReleaseAction.Keep
                    && GripIntent.DropRefused(
                        item.UIData.canDrop,
                        hand.Armed,
                        handVelocity.magnitude,
                        cfg.ThrowSpeed,
                        cfg.PhysicalThrow,
                        cfg.ReleaseToDrop
                    )
                )
                    Affordance.DenyAtHand(hand.Left, DenyReason.CantDrop, default, item);
                // Mid-cast the game keeps the item (CharacterItems.DoDropping, CharacterItems.cs:254-258). A fist's
                // trigger squeezed after the pickup landed starts the item's use, and opening the fist ends that cast
                // on the game's next use read (:209-212), a frame after this release was refused as too soon: it waits
                // for the cast to end instead (ReleaseQueue), and is refused only if the use keeps running.
                if (
                    item.progress > 0f
                    && GripIntent.ReleaseRefusal(result, item.UIData.canThrow, 0f)
                        == DenyReason.None
                )
                    QueueRelease(hand, item, result, handVelocity);
                else
                    ApplyRelease(hand, c, item, result, handVelocity, cfg);
                break;
        }
    }

    /// <summary>Until when the next held item belongs in <see cref="pendingLeft"/>'s hand (<see cref="ExpectItemIn"/>,
    /// a grab or an interact pickup); reset when it arrives.</summary>
    private const float PendingSeconds = 3f;

    /// <summary>The pickup this hand's grip asked for has left the world for this hand (<c>Item.Interact</c> hides it
    /// while the master decides, Item.cs:590; the master destroys it once it accepts, :623) and has not landed yet.
    /// </summary>
    private static bool PickupOnTheWay(Hand hand, Item wanted) =>
        (object)wanted != null
        && pendingLeft == hand.Left
        && Time.time - pendingTime < PendingSeconds
        && (wanted == null || !wanted.gameObject.activeInHierarchy);

    private static void QueueRelease(
        Hand hand,
        Item item,
        GripReleaseAction result,
        Vector3 handVelocity
    )
    {
        hand.Release.Queue(result, Time.time);
        hand.ReleaseOffersHooks = false;
        if (!hand.Release.Pending)
            return;
        hand.ReleaseItem = item;
        hand.ReleaseVelocity = handVelocity;
    }

    /// <summary>A release that waited (<see cref="ReleaseQueue"/>) is carried out once its item is in that hand and the
    /// game takes a drop; a use still running when the wait ends refuses it, too soon, as the game would.</summary>
    private static void RunQueuedRelease(Hand hand, Character c, InteractConfig cfg, float now)
    {
        if (!hand.Release.Pending)
            return;
        var item = c.data.currentItem;
        bool inHand =
            item != null
            && LocalHold.ItemInLeftHand == hand.Left
            && (object)hand.ReleaseItem != null
            && SameInstance(hand.ReleaseItem, item);
        var step = hand.Release.Step(inHand, inHand && item.progress > 0f, now, out var action);
        if (step == ReleaseStep.Run)
        {
            // A release queued while its pickup was in flight was never offered to the held-release hooks (a body
            // slot, a pack): offered now at the hand's place, as OnGripRelease offers an item already in hand.
            var at = VRRig.Instance != null ? VRRig.Instance.Hand(hand.Left) : null;
            bool hooked =
                hand.ReleaseOffersHooks
                && at != null
                && GripIntent.ReleaseOffersHooks(
                    GripPressAction.GrabItem,
                    action == GripReleaseAction.Throw
                )
                && GripHooks.HeldRelease(
                    new GripHookContext(c, hand.Left, at.position, item, thisHandHolds: true)
                );
            Plugin.Log.LogInfo(
                $"[interact] {(hand.Left ? "left" : "right")} release carried out once {item.name} could go: {(hooked ? "held-release hook" : action)}"
            );
            if (!hooked)
                ApplyRelease(hand, c, item, action, hand.ReleaseVelocity, cfg);
        }
        else if (step == ReleaseStep.Refused)
            Affordance.DenyAtHand(hand.Left, DenyReason.TooSoon);
        if (!hand.Release.Pending)
            hand.ReleaseItem = null;
    }

    /// <summary>A release's drop or throw of the held item, or its refusal: <c>Item.ItemUIData.canThrow</c> (Item.cs:71;
    /// the flat game hides its throw prompt, GUIManager.cs:1183), and <c>Item.progress</c> (Item.cs:346): mid-cast,
    /// CharacterItems.DoDropping (CharacterItems.cs:254-258) keeps it.</summary>
    private static void ApplyRelease(
        Hand hand,
        Character c,
        Item item,
        GripReleaseAction result,
        Vector3 handVelocity,
        InteractConfig cfg
    )
    {
        var refusal = GripIntent.ReleaseRefusal(result, item.UIData.canThrow, item.progress);
        if (refusal != DenyReason.None)
        {
            Affordance.DenyAtHand(hand.Left, refusal);
            return;
        }
        if (result == GripReleaseAction.Throw)
        {
            ThrowHandVelocity = handVelocity * cfg.ThrowScale;
            LastThrowHand = handVelocity;
            LastThrowBody = c.refs.hip != null ? c.refs.hip.Rig.linearVelocity : Vector3.zero;
            throwFrame = Time.frameCount;
            ThrowCount++;
            dropPending = true;
            releaseDropAt = Time.time;
            Haptics.Play(hand.Left, HapticVocabulary.Thunk());
        }
        else if (result == GripReleaseAction.Drop)
        {
            dropPending = true;
            releaseDropAt = Time.time;
        }
    }

    /// <summary>A drop the game ignores (CharacterItems.cs:259): an item it keeps says so. With nothing in hand the
    /// button shares the upper row with the ping on the other hand, so a player pinging with the wrong hand hears why
    /// and sees where, the label naming the ping button and its side (#130, #448), or only "the other hand" on a
    /// controller with no printed one; not where that is untrue, nor in the credits, whose skip takes any button
    /// (<see cref="UI.RunFlow.RunFlowRuntime"/>).</summary>
    private static void CueIgnoredDrop(Character c, VRRig rig, InteractConfig cfg)
    {
        var held = c.data.currentItem;
        if (held != null)
        {
            if (!held.UIData.canDrop)
                Affordance.DenyAtHand(LocalHold.ItemInLeftHand, DenyReason.CantDrop, default, held);
            return;
        }
        if (
            !UI.RunFlow.RunFlowRuntime.CreditsWaiting
            && !Ping.PingConfig.Instance.PingButtonDown()
            && ButtonName.TryParse(
                cfg.DropButton,
                VRInput.LeftHanded,
                out bool dropLeft,
                out var drop
            )
            && ControllerLabels.ForAction(
                VRAction.Ping,
                VRInput.LeftHanded,
                LocalHold.ItemInLeftHand,
                out bool pingLeft,
                out var pingControl
            )
            && PingRules.EmptyDropNamesPing(
                drop,
                dropLeft,
                pingLeft,
                c.data.isClimbingAnything,
                c.data.carriedPlayer != null
            )
        )
        {
            // Allocates, on a refusal only, which Affordance's gate rate-limits. No printed button (Vive wand, WMR)
            // or no device on the ping hand: the stock "Ping on the other hand" hint, rather than a guessed name.
            string glyph =
                XRInput.XRInputSampler.ControllerUsages(pingLeft).Length > 0
                    ? UI.Controllers.ControllerGhosts.PrintedGlyph(pingControl, pingLeft)
                    : null;
            Affordance.DenyAtHand(
                dropLeft,
                DenyReason.NothingHeld,
                DenyHint.On(rig.Hand(!dropLeft)),
                tint: null,
                text: glyph != null ? DenyText.NothingHeld(pingLeft, glyph) : null
            );
        }
    }

    private static Hand Other(Hand hand) => hand.Left ? RightHand : LeftHand;

    /// <summary>A release of this armed hand at this speed throws the item (<see cref="OnGripRelease"/> and its preview).</summary>
    private static bool Throws(Hand hand, Item item, Vector3 velocity, InteractConfig cfg) =>
        hand.Armed
        && GripIntent.Throws(
            item.UIData.canDrop,
            item.UIData.canThrow,
            velocity.magnitude,
            cfg.ThrowSpeed,
            cfg.PhysicalThrow
        );

    /// <summary>The holding hand opening now passes the item to the other hand, its second grip (no drop, throw or
    /// holster).</summary>
    private static bool HandsOff(Hand hand) =>
        HoldHands.HandOff(
            LocalHold.TwoHand,
            Other(hand).Grip.Held,
            Other(hand).Action == GripPressAction.SecondHand
        );

    /// <summary>
    /// Which held-release hook would take this hand's release if its grip opened this frame: the steps of
    /// <see cref="OnGripRelease"/> (the Extension grip's own <c>EndPress</c>, the hand-off, <c>active</c>, the throw
    /// gate, then <see cref="GripHooks.HeldReleaseBy"/> as a <see cref="GripHookContext.Preview"/>), so the stow cue
    /// (BodyInventory) answers from the release's own decision. Runs after <c>UpdateHand</c> sampled the throw speed.
    /// </summary>
    private static void UpdateReleaseTaker(
        Hand hand,
        Character c,
        VRRig rig,
        InteractConfig cfg,
        bool active
    )
    {
        hand.ReleaseTaker = null;
        hand.ReleaseOwnGrip = false;
        if (!Holding(c, out var item) || LocalHold.ItemInLeftHand != hand.Left)
            return;
        if (hand.Action == GripPressAction.Extension)
        {
            // OnGripRelease asks the owning extension's EndPress first, with no throw or active gate.
            hand.ReleaseOwnGrip = true;
            hand.ReleaseTaker = hand.Extension;
            return;
        }
        if (!active || HandsOff(hand))
            return;
        if (
            !GripIntent.ReleaseOffersHooks(
                hand.Action,
                Throws(hand, item, HandVelocity(hand, rig), cfg)
            )
        )
            return;
        var t = rig.Hand(hand.Left);
        hand.ReleaseTaker = GripHooks.HeldReleaseBy(
            new GripHookContext(
                c,
                hand.Left,
                t != null ? t.position : Vector3.zero,
                item,
                true,
                preview: true
            )
        );
    }

    /// <summary>The hook that would take this holding hand's release this frame, or null; <paramref name="ownGrip"/>:
    /// it is the hand's own Extension grip, whose <c>EndPress</c> decides (<see cref="UpdateReleaseTaker"/>).</summary>
    internal static IGripExtension HeldReleaseTaker(bool left, out bool ownGrip)
    {
        var hand = left ? LeftHand : RightHand;
        ownGrip = hand.ReleaseOwnGrip;
        return hand.ReleaseTaker;
    }

    /// <summary>The grip extension that would take a grip of this open hand this frame, or null: the press's own decision
    /// (<see cref="Decide"/>), as <see cref="HeldReleaseTaker"/> is the release's. For the body slots' cells.</summary>
    internal static IGripExtension PressTaker(bool left) =>
        (left ? LeftHand : RightHand).PressTaker;

    /// <summary>This hand holds the item and opening it now throws it, by the test <see cref="OnGripRelease"/>
    /// makes.</summary>
    internal static bool ThrowsNow(bool left)
    {
        var hand = left ? LeftHand : RightHand;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        return c != null
            && rig != null
            && LocalHold.ItemInLeftHand == left
            && Holding(c, out var item)
            && Throws(hand, item, HandVelocity(hand, rig), InteractConfig.Instance);
    }

    /// <summary>This hand moves at throw speed with an <paramref name="item"/> that can be thrown: <see cref="ThrowsNow"/>
    /// for a pack carried beside the held item, which the game does not hold.</summary>
    internal static bool AtThrowSpeed(bool left, Item item)
    {
        var rig = VRRig.Instance;
        var cfg = InteractConfig.Instance;
        return rig != null
            && GripIntent.Throws(
                item.UIData.canDrop,
                item.UIData.canThrow,
                HandVelocity(left ? LeftHand : RightHand, rig).magnitude,
                cfg.ThrowSpeed,
                cfg.PhysicalThrow
            );
    }

    /// <summary>
    /// The held item passes to <paramref name="to"/>, the hand that kept gripping it as the second hand, which is its
    /// primary from now on: use, release to drop, throw and holster follow that hand, and the avatar eases the item
    /// onto its grip (AvatarPoseDriver.TrackHandoff). Local state only: the game still holds the same item, so nothing
    /// goes on the network but the pose flags modded peers already read.
    /// </summary>
    private static void HandOff(Hand to, Item item)
    {
        // Read before the hand flips, while the old two-hand join still holds: the new main hand keeps the point it
        // closed on, measured in the new hold from its default grip. On a book that is the tray when the second hand
        // was nearer it than its own edge, else the edge (ItemHoldInfo.ChoiceAt).
        if (
            (GripAlong.TryGet(item.name, out _) || BookGrip.TryGet(item.name, out _))
            && Hold.Bind(item)
        )
        {
            var driver = AvatarPoseDriver.Of(Character.localCharacter);
            LocalHold.GripChoice =
                driver != null && driver.SecondGripItemLocal(out var grip, out _)
                    ? Hold.ChoiceAt(grip, to.Left)
                    : (sbyte)0;
        }
        LocalHold.ItemInLeftHand = to.Left;
        LocalHold.TwoHand = false;
        to.Action = GripPressAction.GrabItem;
        to.Target = item;
        to.Confirmed = true;
        to.Pocketing = false;
        // Its grip closed on the item: opening it lets go of it like any grab.
        to.Armed = true;
        Haptics.Play(to.Left, HapticVocabulary.Tick);
        Plugin.Log.LogInfo(
            $"[interact] {item.name} handed to the {(to.Left ? "left" : "right")} hand, now its primary"
        );
    }

    /// <summary>
    /// Vanilla joins the left hand to every item that is not rightHandOnly (CharacterItems.cs:641-651), the parasol
    /// too; with its runner on, the free hand on a held parasol is the runner's grip extension, which a join would
    /// pre-empt (extensions are never asked once the press is SecondHand). Only while the runner can claim it
    /// (ParasolRunner.ClaimPress: grounded, not climbing): mid-glide the hand joins.
    /// </summary>
    internal static bool BothHandsInGame(Character c, Item item) =>
        !item.rightHandOnly
        && !(
            Physical.ItemGestures.Parasol != null
            && Physical.ItemGesturesConfig.Instance.ParasolRunner
            && c.data.isGrounded
            && !c.data.isClimbing
        );

    /// <summary>The second-grip ring's fade and edge latch (<see cref="SecondGripCue"/>), and the hand it is for.</summary>
    private static readonly SecondGripRing GripRing = new();
    private static bool gripRingLeft;

    /// <summary>When a two-handed use was last refused (unscaled clock): the second-grip cue shows for the refusal's
    /// fade whatever the free hand's distance.</summary>
    private static float twoHandsAskedAt = float.NegativeInfinity;

    /// <summary>
    /// The free hand near a held item that wants it (<see cref="SecondGripRing.Wanted"/>) and is not busy
    /// (<see cref="HeldItemBusy"/>): the small teal ring where that hand would close, with its plate
    /// (Core <see cref="SecondGripRing"/>; #447), at the point <see cref="SecondGripSpot"/> gives
    /// (ItemHoldInfo.SecondSpotWorld, the SecondSpotHold rule; a single point on most items). Shown within 0.35 m,
    /// kept to 0.40 m, faded in and out; gone while that hand grips, climbs or is claimed, and once it joins. No line,
    /// chevron or sound (#252). Items without a <c>Hand_L</c> grip show nothing: the hand joins them
    /// anywhere on the body. UI.ActionHints off hides it. It is drawn over the world, so a window that blocks input
    /// (the pause menu, a wheel: <paramref name="active"/> false, Character.CanDoInput, Character.cs:1754) or the
    /// menu laser hides it at once. Right after a refused two-handed use the ring shows at full whatever the
    /// distance; an item with no second grip gets the same plate over it instead, both for the refusal's fade.
    /// </summary>
    private static void SecondGripCue(Character c, VRRig rig, bool active)
    {
        var free = LocalHold.ItemInLeftHand ? RightHand : LeftHand;
        var t = rig.Hand(free.Left);
        bool asked = Time.unscaledTime - twoHandsAskedAt < DenyFade.Duration;
        if (
            !active
            || UI.World.LaserPointer.Showing
            || free.Left != gripRingLeft
            || t == null
            || !Holding(c, out var item)
        )
        {
            GripRing.Reset();
            gripRingLeft = free.Left;
            return;
        }
        var hand = SecondGripProbe(free.Left, t);
        bool needsTwo = InteractConfig.Instance.RequireTwoHands;
        string text = HintText.SecondHand(
            ItemHoldTable.CanUse(Hold.Profile.Handedness, false, needsTwo)
        );
        if (!SecondGripSpot(hand, out var spot))
        {
            if (asked)
                Affordance.Mark(free.Left, item.Center(), DenyHint.On(item.transform), text);
            GripRing.Reset();
            return;
        }
        bool handFree =
            VRInput.Hand(free.Left).Tracked
            && !free.Grip.Held
            && free.Action == GripPressAction.None;
        bool wanted =
            SecondGripRing.Wanted(
                Hold.Profile.Handedness,
                Physical.ItemGestures.UseOf(item),
                needsTwo
            )
            && ItemHoldTable.AcceptsSecondHand(
                Hold.Profile.Handedness,
                BothHandsInGame(c, item),
                item is Backpack
            );
        float alpha = GripRing.Step(
            Affordance.Hints
                && (
                    asked
                    || SecondGripRing.Eligible(
                        wanted,
                        handFree,
                        LocalHold.TwoHand,
                        wanted && HeldItemBusy(c, item)
                    )
                ),
            asked ? 0f : Vector3.Distance(hand, spot),
            Time.unscaledDeltaTime
        );
        if (alpha > 0f)
            AffordanceRuntime.GripRing(free.Left, spot, alpha, text);
    }

    /// <summary>The held item is in use, or held where it does something else: over a campfire, at a slot or a wheel
    /// slice that takes it, at a friend. No time to ask for the other hand.</summary>
    private static bool HeldItemBusy(Character c, Item item)
    {
        var interaction = Interaction.instance;
        return item.isUsingPrimary
            || item.isUsingSecondary
            || item.progress > 0f
            || Physical.FireGestures.InCookColumn(item.Center())
            || (interaction != null && interaction.currentHeldInteractible is Campfire)
            // Includes a wheel slice (PackPanel.WouldPut).
            || Inventory.BodyInventory.Instance.TakesHeld(c, LocalHold.ItemInLeftHand)
            || Social.SocialHands.Instance.FeedState != HandOverState.None
            || Social.SocialHands.Instance.OffersFood;
    }

    /// <summary>A two-handed item counts as held in both hands: the free hand joined it.</summary>
    private static bool SecondHand => LocalHold.TwoHand;

    /// <summary>The tracked hand's fitted release velocity, rotated from tracking space to world: relative to the
    /// body, since the rig moves with it. Real metres per second (Camera.WorldScale): throw, lunge and push speeds
    /// are the player's own arm speed, so a tall player under the Auto scale (rig below x1) throws as hard.</summary>
    private static Vector3 HandVelocity(Hand hand, VRRig rig)
    {
        var local = hand.Throw.GetReleaseVelocity().U();
        return rig.Origin != null ? rig.Origin.rotation * local : local;
    }

    /// <summary>How close (metres) to the held item's surface a free hand counts as on it.</summary>
    private const float HeldSurfaceReach = 0.2f;

    /// <summary>How close (metres, as drawn) to the held item's body a closing free hand joins it: the controller
    /// must be at the surface, not just near it, or a relaxed fist beside a big item (BingBong, 0.18 m off) joined
    /// it (#255, owner's call).</summary>
    private const float HeldBodyJoinReach = 0.1f;

    /// <summary>How close (metres) to the held item's off-hand grip a free hand takes it.</summary>
    private const float SecondGripReach = 0.25f;

    /// <summary>
    /// The hand is within <paramref name="radius"/> of the item, measured to its colliders' real surface or its drawn
    /// parts where they disagree (<see cref="ItemGrabShape"/>). An axis-aligned box around a long item held at a
    /// slant, or a large trigger on it, reached well past the item: VR run 51's grab on a chain 0.45 m from the held
    /// launcher joined the launcher. The held item is drawn HeldItemScale smaller about its grip, so the hand is
    /// measured against the item as drawn.
    /// </summary>
    private static bool NearItem(Item item, Vector3 pos, float radius) =>
        HeldSurfaceGap(item, pos, out _) <= radius;

    /// <summary>The hand's gap to <paramref name="item"/> as drawn (<see cref="NearItem"/>'s measure), and the
    /// game-size point it is measured to.</summary>
    private static float HeldSurfaceGap(Item item, Vector3 pos, out Vector3 point) =>
        ItemGrabShape.Distance(item, HeldItemScale.FromVisual(item, pos), out point)
        * HeldItemScale.Factor(item);

    /// <summary>The free (secondary) hand is at the held item's grip for it: <c>Hand_L</c> under a right-primary
    /// hold, its mirror under a left-primary one, never the primary's own grip; on a stick or pole anywhere along its
    /// second-grip line (<see cref="SecondGripSpot"/>), where the ring shows and the join closes. Items without
    /// <c>Hand_L</c> have no second grip point.</summary>
    private static bool AtSecondGrip(Vector3 pos, float reach = SecondGripReach) =>
        SecondGripSpot(pos, out var grip) && (grip - pos).sqrMagnitude <= reach * reach;

    /// <summary>The point the second grip measures the <paramref name="left"/> hand from: on a book the hand bone
    /// (<see cref="HandRig.BoneFromController"/>), which the join puts on the book's point and its refusal
    /// (<see cref="BookJoinRefused"/>) judges, so the ring and the press agree; the controller for any other item or
    /// without a built hand rig. <see cref="Hold"/> is bound to the held item.</summary>
    private static Vector3 SecondGripProbe(bool left, Transform t)
    {
        var bones = Hold.IsBook ? HandRig.Built(left) : null;
        if (bones == null)
            return t.position;
        bones.BoneFromController(t.position, t.rotation, out var bone, out _);
        return bone;
    }

    /// <summary>Where a hand at <paramref name="pos"/> would close on the held item's second grip, as drawn: the rule
    /// AvatarPoseDriver.JoinTwoHand places it by (ItemHoldInfo.SecondSpotHold), the nearest point of its line on most
    /// sticks, the single grip on most items. False without a second grip.</summary>
    private static bool SecondGripSpot(Vector3 pos, out Vector3 spot) =>
        Hold.SecondSpotWorld(LocalHold.ItemInLeftHand, pos, out spot);

    /// <summary>Where the game's own aim rays start: the camera, or the tracked head before it exists. While the head
    /// is inside a wall, rig.camera keeps the camera on the body's side of it (RigDriver.CheckHeadInWall), so these
    /// rays cannot start behind geometry.</summary>
    internal static Vector3 Eye(VRRig rig) =>
        MainCamera.instance != null ? MainCamera.instance.transform.position : rig.Head.position;

    /// <summary>What a grip of the <paramref name="left"/> hand would grab right now, by the press's own decision
    /// (<see cref="Decide"/>, read each frame while the hand is open, free and tracked), for the pre-grip glow (ui.spatial
    /// GripGlow): a target at the hand, the armed loose item, or what the fallback interact takes along its aim. Null
    /// when the grip has no target of its own.</summary>
    internal static IInteractible GripPreview(bool left)
    {
        var hand = left ? LeftHand : RightHand;
        // Read this frame or the last: a frame the hands did not run (a god cam skips the input sample) shows nothing.
        var target = Time.frameCount - hand.PreviewFrame <= 1 ? hand.Preview : null;
        return target is Object o && o != null ? target : null;
    }

    /// <summary>Self-test vr.596: why this hand shows no glow: its press state and the last preview's decision.</summary>
    internal static string PreviewNote(bool left)
    {
        var hand = left ? LeftHand : RightHand;
        return $"action {hand.Action}, grip held {hand.Grip.Held}, tracked {VRInput.Hand(left).Tracked}, previewed {Time.frameCount - hand.PreviewFrame} frames ago, any target {hand.PreviewAny}, preview {(hand.Preview is Object o && o != null ? o.name : "none")}";
    }

    /// <summary>This hand's glow is its aim's, not a target at the hand (#270).</summary>
    internal static bool PreviewPointed(bool left) =>
        GripPreview(left) != null && !(left ? LeftHand : RightHand).PreviewAny;

    /// <summary>Items near the hand that last rebuilt it, so the drawn-shape pass skips a scan of every item in the
    /// scene each frame (NearCache).</summary>
    private static readonly System.Collections.Generic.List<Item> NearItems = new(64);
    private static float nearBuiltAt = float.NegativeInfinity;
    private static Vector3 nearCentre;
    private static float nearCull;

    /// <summary>How long (seconds) the near-items list stands before a rebuild.</summary>
    private const float NearSeconds = 0.2f;

    /// <summary>How far (metres) past the cull distance the near-items list reaches, and how far a hand can move from
    /// where it was built before a rebuild. Covers the other hand too while the hands are within this of each other.</summary>
    private const float NearMargin = 2f;

    private static GrabCandidate FindCandidate(
        Character c,
        Vector3 eye,
        Vector3 pos,
        Vector3 forward,
        float radius,
        out IInteractible target,
        out Vector3 at
    )
    {
        target = null;
        at = pos;
        lastReachable = lastHidden = 0;
        blockedItem = null;
        float blockedSq = float.PositiveInfinity;
        int hits = Physics.OverlapSphereNonAlloc(
            pos,
            radius,
            Overlap,
            HelperFunctions.AllPhysicalExceptCharacter,
            QueryTriggerInteraction.Collide
        );
        int count = 0;
        for (int i = 0; i < hits && count < Candidates.Length; i++)
        {
            var col = Overlap[i];
            Overlap[i] = null;
            if (col == null)
                continue;
            var it = col.GetComponentInParent<IInteractible>();
            if (it == null || it is CharacterInteractible)
                continue;
            if (it is Item held && held == c.data.currentItem)
                continue;
            if (!it.IsInteractible(c))
            {
                if (
                    it is Item { blockInteraction: true } b
                    && (b.transform.position - pos).sqrMagnitude is var sq
                    && sq < blockedSq
                )
                {
                    blockedItem = b;
                    blockedSq = sq;
                }
                continue;
            }
            // Items whose drawn parts and colliders disagree are measured in the pass below, to what is drawn.
            if (it is Item shaped && ItemGrabShape.Corrected(shaped, out _))
                continue;
            // The collider's real surface, as the overlap itself measured it: a bounding box's corner of a long item
            // held at a slant, or of Bing Bong's limbs, lies in empty air, ranked the wrong item first and sighted a
            // point the item does not reach. Concave meshes have no exact query and keep their box.
            var point = SurfacePoint(col, pos);
            if (!InSight(eye, pos, point, col.bounds, it))
                continue;
            Candidates[count] = it;
            CandidatePositions[count] = point.N();
            count++;
        }

        // Items measured to their drawn parts (ItemGrabShape): a hand on a rescue hook's claw, 0.6 m past its
        // collider, is out of the overlap's reach; one over a glow mushroom's tall collider is not on the mushroom.
        float cull = radius + ItemGrabShape.MaxReach;
        // shortcut: a shape-corrected item (rescue hook, glow mushroom...) that spawns or moves more than 2 m into
        // reach can be ungrabbable for up to 0.2 s; rebuild on Item spawn if a grab test flakes.
        float now = Time.unscaledTime;
        if (
            cull > nearCull
            || !NearCache.Fresh(now, nearBuiltAt, NearSeconds, nearCentre.N(), pos.N(), NearMargin)
        )
        {
            NearItems.Clear();
            float near = cull + NearMargin;
            foreach (var item in Item.ALL_ITEMS)
            {
                if (item != null && (item.transform.position - pos).sqrMagnitude <= near * near)
                    NearItems.Add(item);
            }
            nearCentre = pos;
            nearCull = cull;
            nearBuiltAt = now;
        }
        foreach (var item in NearItems)
        {
            if (count >= Candidates.Length)
                break;
            if (
                item == null
                || item == c.data.currentItem
                || (item.transform.position - pos).sqrMagnitude > cull * cull
                || !ItemGrabShape.Corrected(item, out float reach)
                || (item.transform.position - pos).sqrMagnitude
                    > (radius + reach) * (radius + reach)
                || !item.IsInteractible(c)
                || ItemGrabShape.Distance(item, pos, out var point) > radius
            )
                continue;
            if (!InSight(eye, pos, point, SolidBounds(item, point), item))
                continue;
            Candidates[count] = item;
            CandidatePositions[count] = point.N();
            count++;
        }

        int best = GrabSelector.Select(
            pos.N(),
            forward.N(),
            CandidatePositions,
            null,
            count,
            radius,
            centres: InsideTwo(pos, count) ? CandidateCentres : null
        );
        lastNext = null;
        lastNextGap = float.PositiveInfinity;
        if (best >= 0)
        {
            target = Candidates[best];
            at = CandidatePositions[best].U();
            for (int i = 0; i < count; i++)
            {
                float gap = (CandidatePositions[i].U() - pos).magnitude;
                if (gap >= lastNextGap || ReferenceEquals(Candidates[i], target))
                    continue;
                lastNextGap = gap;
                lastNext = Candidates[i];
            }
        }
        for (int i = 0; i < count; i++)
            Candidates[i] = null;
        if (target == null)
            target = SunkInto(c, pos, radius);

        if (target == null)
            return GrabCandidate.None;
        return target is Item ? GrabCandidate.Item : GrabCandidate.Interactible;
    }

    /// <summary>The hand is inside the colliders of two different candidates: their middles are read into
    /// <see cref="CandidateCentres"/> for the pick. Only then, since a case's middle allocates (Luggage.cs:150).</summary>
    private static bool InsideTwo(Vector3 pos, int count)
    {
        IInteractible first = null;
        bool two = false;
        for (int i = 0; i < count && !two; i++)
        {
            if (CandidatePositions[i].U() != pos)
                continue;
            two = first != null && !ReferenceEquals(first, Candidates[i]);
            first ??= Candidates[i];
        }
        for (int i = 0; two && i < count; i++)
            CandidateCentres[i] = Candidates[i].Center().N();
        return two;
    }

    /// <summary>
    /// Line of sight like the game's interact ray (Interaction.cs:214): a hand pushed through a crate or a rock fin
    /// does not grab what lies behind it. Seen when any of the point nearest the hand, the centre or the top is clear
    /// (GrabSelector.SightPoints): an item partly sunk into uneven ground hides the first two (VR run 50's vr.10,
    /// vr.11 and vr.32 ground pickups failed with the hand on the Apple). Counts <see cref="lastReachable"/> and
    /// <see cref="lastHidden"/>.
    /// </summary>
    private static bool InSight(
        Vector3 eye,
        Vector3 pos,
        Vector3 point,
        Bounds bounds,
        IInteractible it
    )
    {
        GrabSelector.SightPoints(point.N(), bounds.center.N(), bounds.extents.N(), SightPoints);
        bool seen = false;
        for (int s = 0; s < GrabSelector.SightPointCount && !seen; s++)
            seen = Visible(eye, SightPoints[s].U(), it);
        // The hand already on it sees it, and the eye sees the hand (no fin between): VR mp19's compass 3 cm from
        // the hand on rocky ground hid from the stooped eye on every point.
        if (!seen)
            seen = GrabSelector.Seen(false, Visible(pos, point, it), Visible(eye, pos, it));
        lastReachable++;
        if (!seen)
            lastHidden++;
        return seen;
    }

    /// <summary>World bounds of the item's active solid colliders, grown to <paramref name="point"/>.</summary>
    internal static Bounds SolidBounds(Item item, Vector3 point)
    {
        var b = new Bounds(point, Vector3.zero);
        foreach (var col in item.colliders)
            if (col != null && col.enabled && !col.isTrigger && col.gameObject.activeInHierarchy)
                b.Encapsulate(col.bounds);
        return b;
    }

    /// <summary>Nearest point of the collider to <paramref name="pos"/>: exact where Collider.ClosestPoint is (boxes,
    /// spheres, capsules, convex meshes), else the bounds (a concave mesh).</summary>
    internal static Vector3 SurfacePoint(Collider col, Vector3 pos) =>
        ExactShape(col) ? col.ClosestPoint(pos) : col.bounds.ClosestPoint(pos);

    private static bool ExactShape(Collider col) =>
        col is BoxCollider or SphereCollider or CapsuleCollider or MeshCollider { convex: true };

    private static readonly NVector3[] SightPoints = new NVector3[GrabSelector.SightPointCount];
    private static readonly System.Collections.Generic.List<Collider> SunkColliders = new();

    /// <summary>The head's pick (<see cref="HeadPick"/>) when the hand is inside, or within the grab radius of,
    /// the bounds of one of its enabled solid concave mesh colliders, or of a case's own box (<see cref="CaseBox"/>).
    /// Nothing stops a tracked hand going into a case, and an overlap sphere in its hollow meets nothing: no triangle of
    /// a concave mesh (VR runs 75 and 77's vr.82b: grip "Interact on nothing" with LuggageAncient hovered), no thin wall
    /// of a box-built case (LuggageClown, Big, Epic, Small, Trick: #54). Only the one the game's own ray found, whatever
    /// the other hand's target made the hover. The revival statue (RespawnChest.cs:6) is a Luggage but no case: it is solid (a convex mesh on every instance),
    /// and a grip taking it from thin air holds its cast at 0 with no cue (<see cref="StatueTouch.HoldsAtZero"/>).</summary>
    private static IInteractible SunkInto(Character c, Vector3 pos, float radius)
    {
        var it = HeadPick;
        if (
            it is not Component comp
            || comp == null
            || it is CharacterInteractible
            || (it is Item item && item == c.data.currentItem)
            || !it.IsInteractible(c)
        )
            return null;
        comp.GetComponentsInChildren(false, SunkColliders);
        IInteractible found = null;
        bool hollow = it is Luggage and not RespawnChest;
        var root = comp.transform;
        var box = default(CaseBox);
        foreach (var col in SunkColliders)
        {
            if (!col.enabled || col.isTrigger)
                continue;
            if (hollow)
                AddToCase(ref box, root, col);
            // A concave mesh: the overlap sphere already finds a hand inside or at any other primitive or convex
            // collider, and a box around those reached well past the item's shape.
            else if (!ExactShape(col) && col.bounds.SqrDistance(pos) <= radius * radius)
            {
                found = it;
                break;
            }
        }
        if (hollow && box.Within(root.InverseTransformPoint(pos).N(), radius))
            found = it;
        SunkColliders.Clear();
        return found;
    }

    /// <summary>Grows <paramref name="box"/>, in <paramref name="root"/>'s frame, round a box or a mesh's bounds. Every
    /// case prefab and instance has world scale 1, so the frame is in metres, and only those two collider types.</summary>
    internal static void AddToCase(ref CaseBox box, Transform root, Collider col)
    {
        Vector3 centre,
            half;
        switch (col)
        {
            case BoxCollider b:
                centre = b.center;
                half = b.size * 0.5f;
                break;
            case MeshCollider { sharedMesh: { } mesh }:
                centre = mesh.bounds.center;
                half = mesh.bounds.extents;
                break;
            default:
                return;
        }
        var t = col.transform;
        box.Add(
            root.InverseTransformPoint(t.TransformPoint(centre)).N(),
            root.InverseTransformVector(t.TransformVector(half.x, 0f, 0f)).N(),
            root.InverseTransformVector(t.TransformVector(0f, half.y, 0f)).N(),
            root.InverseTransformVector(t.TransformVector(0f, 0f, half.z)).N()
        );
    }

    /// <summary>The last grab search's interactible colliders in reach, and how many of them the eye could not see
    /// (for <see cref="LastGripNote"/>).</summary>
    private static int lastReachable,
        lastHidden;

    /// <summary>The last grab search's nearest target besides the one it picked, and its distance from the hand (for
    /// <see cref="LastGripNote"/>: which of two packs lying together a grip took, vr.591).</summary>
    private static IInteractible lastNext;
    private static float lastNextGap;

    /// <summary>The last grab search's nearest item in reach that the game blocks (<c>Item.blockInteraction</c>,
    /// Item.cs:692): a snowball grown past pickup size sets it (Snowball.cs:176-177), and its grip is told so
    /// (#211).</summary>
    private static Item blockedItem;

    /// <summary>No terrain or map geometry between the eye and <paramref name="point"/>, stopping 5 cm short so a
    /// resting item's floor does not count; the target's own map-layer collider (luggage, kiosks) does not block.</summary>
    internal static bool Visible(Vector3 eye, Vector3 point, IInteractible it)
    {
        var toPoint = point - eye;
        float len = toPoint.magnitude;
        if (len <= 0.05f)
            return true;
        var block = HelperFunctions
            .LineCheck(
                eye,
                eye + toPoint * ((len - 0.05f) / len),
                HelperFunctions.LayerType.TerrainMap
            )
            .collider;
        return block == null || block.GetComponentInParent<IInteractible>() == it;
    }

    private static bool StartClimb(Character c, VRRig rig, Vector3 handPos, InteractConfig cfg)
    {
        if (c.data.isClimbing)
        {
            BeginPhysicalClimb();
            return true;
        }
        if (StartWallClimb == null || !c.refs.climbing.CanClimb())
            return false;

        if (cfg.ClimbFromHand)
            return StartClimbFromHand(c, rig, handPos, cfg);
        // Vanilla casts from the camera along a direction; aim it through the gripping hand, no farther than the
        // game's own 1.25 m (CharacterClimbing.cs:549).
        var dir = handPos - Eye(rig);
        float dist = dir.magnitude;
        if (dist < 0.01f)
            return false;
        StartWallClimb(
            c.refs.climbing,
            true,
            dir / dist,
            false,
            Mathf.Min(dist + cfg.ClimbRadius + probeAllowance + 0.15f, GameClimbRay)
        );
        if (!c.data.isClimbing)
            return false;
        BeginPhysicalClimb();
        return true;
    }

    /// <summary>
    /// Decision D3: the game's climb ray starts at <c>MainCamera.instance</c> (CharacterClimbing.cs:556), so for this one
    /// call the camera sits just off the hold the probe found and casts straight into it: the same face, point and
    /// angle the chalk ring judged, even when the reach allowance put the hold past the hand. The hold must still lie
    /// within the game's 1.25 m of the real camera (<see cref="TraversalRefusal.WallReach"/>). <c>StartClimbRpc</c>
    /// carries only the hit point and normal (:575), so other players see a normal climb.
    /// </summary>
    private static bool StartClimbFromHand(
        Character c,
        VRRig rig,
        Vector3 handPos,
        InteractConfig cfg
    )
    {
        var eye = Eye(rig);
        var hold = probeHit ? probePoint : handPos;
        if (
            TraversalRefusal.WallReach(Vector3.Distance(eye, hold), TraversalRefusal.GameWallReach)
            != DenyReason.None
        )
            return false;
        var dir = probeHit ? -probeNormal : handPos - eye;
        if (dir.sqrMagnitude < 1e-4f)
            return false;
        dir.Normalize();
        const float Behind = 0.3f;
        var swap = CameraSwap.Begin(hold - dir * Behind, Quaternion.LookRotation(dir));
        try
        {
            StartWallClimb(
                c.refs.climbing,
                true,
                dir,
                false,
                Behind + (probeHit ? 0f : cfg.ClimbRadius) + 0.15f
            );
        }
        finally
        {
            swap.End();
        }
        if (!c.data.isClimbing)
            return false;
        BeginPhysicalClimb();
        return true;
    }

    /// <summary>Seconds a climb grip waits out the game's regrab cooldown while it stays closed.</summary>
    private const float RegrabWait = 0.25f;

    /// <summary>The same after a rope or vine was let go. The first look past the cooldown decides either way, so the room
    /// only covers slow frames.</summary>
    internal const float LineWait = 0.5f;

    /// <summary>How far (m) a tracked fist moves in that time and still counts as kept on its hold.</summary>
    private const float LineStill = 0.05f;

    /// <summary>This fist waits on rock beside the line the other hand holds: it takes nothing else.</summary>
    internal static bool WaitsOnRock(bool left) => (left ? LeftHand : RightHand).FromLine;

    /// <summary>On a rope or a vine (a chain is a <c>JungleVine</c> too): the game starts no wall climb from there.</summary>
    private static bool OnLine(Character c) => c.data.isRopeClimbing || c.data.isVineClimbing;

    /// <summary>Only the 0.2 s after a climb ended keeps <c>CanClimb</c> false (CharacterClimbing.cs:595-610), not a
    /// rope or vine.</summary>
    private static bool RegrabCooldown(Character c) => c.data.sinceClimb < 0.2f && !OnLine(c);

    /// <summary>Longest a closed climb grip waits for the body to recover from a tumble: control from 0 to the
    /// game's climb hold takes 0.5 s (<see cref="TraversalRefusal.ClimbHoldWait"/>).</summary>
    private const float MaxRecoverWait = 1f;

    /// <summary>Seconds a climb grip waits for ragdoll control to reach the game's climb hold, or 0 to climb now. Not
    /// while the fall timer runs (control stays 0, CharacterData.cs:492-495) or already climbing.</summary>
    private static float RecoverWait(Character c)
    {
        if (c.data.isClimbing || c.data.fallSeconds > 0f || c.data.passedOut)
            return 0f;
        float wait = TraversalRefusal.ClimbHoldWait(c.data.currentRagdollControll);
        return wait <= MaxRecoverWait ? wait : 0f;
    }

    /// <summary>How long after a wall pull lets go the hand still closed on the hook keeps catching once the body is on
    /// its feet: the pull stops about 1.4 m short of the face, and a player walks the rest (vr.251).</summary>
    private const float HookCatchSeconds = 3f;

    /// <summary>The local rescue-hook wall pull let go (OwnGrapple.LetGo): the hand still closed on the hook keeps
    /// catching (<see cref="RetryClimb"/>) while the body flies and for <see cref="HookCatchSeconds"/>, so it takes the
    /// wall it reaches without dropping the hook first (#21). The climb puts the hook away, as any climb does with a
    /// held item.</summary>
    internal static void CatchWithHookHand(Character c)
    {
        var hand = LocalHold.ItemInLeftHand ? LeftHand : RightHand;
        if (
            c == null
            || !InteractConfig.Instance.PhysicalClimb
            || !hand.Grip.Held
            || !Holding(c, out _)
        )
            return;
        hand.Catching = true;
        hand.ClimbRetryUntil = Time.time + HookCatchSeconds;
    }

    /// <summary>
    /// A climb grip that met the regrab cooldown climbs once the cooldown is over, if it is still closed on a hold
    /// (probed again where the hand is now). Otherwise it gets the usual refusal. A grip closed in the air
    /// (<see cref="Hand.Catching"/>) probes every frame while it stays closed and the body flies, and climbs on the
    /// first hold once the body can hold a climb. So does a hand still closed on its rescue hook when the pull lets go
    /// (<see cref="CatchWithHookHand"/>): it keeps its grab until a climb starts, so a release short of one still drops.
    /// A grip on a hold beside the line the other hand holds (<see cref="Hand.FromLine"/>) waits until that line is let go,
    /// then has the cooldown's time: off the hold by then it takes nothing.
    /// </summary>
    private static void RetryClimb(Hand hand, Character c, VRRig rig, InteractConfig cfg, float now)
    {
        if (hand.ClimbRetryUntil < 0f)
        {
            hand.FromLine = false;
            return;
        }
        if (hand.FromLine && OnLine(c) && hand.Grip.Held)
        {
            hand.LineWorld = rig.Hand(hand.Left).position;
            hand.LineTracked = VRInput.Hand(hand.Left).Position;
            hand.ClimbRetryUntil = now + LineWait;
            return;
        }
        // The hook hand (still on its grab) catches on its feet too, until its window ends.
        bool catching =
            hand.Catching
            && (
                Airborne(c) || (hand.Action != GripPressAction.None && now <= hand.ClimbRetryUntil)
            );
        var t = rig.Hand(hand.Left);
        if (
            !hand.Grip.Held
            || (hand.Action != GripPressAction.None && !hand.Catching)
            || t == null
            || (now > hand.ClimbRetryUntil && !catching)
        )
        {
            bool waited = hand.Grip.Held && hand.Action == GripPressAction.None && t != null;
            // Out of time while still tumbling (a new fall): the grip that was waiting says so.
            if (waited && c.data.currentRagdollControll < TraversalRefusal.ClimbHoldControl)
                Affordance.DenyAtHand(hand.Left, DenyReason.TooSoon);
            // Landed still closed short of the rock it reached for: the "too far" its press held back.
            else if (waited && hand.Catching && c.data.isGrounded)
            {
                UseProbe(ProbeHold(c, rig, t.position, t, cfg, c.data.currentItem));
                DenyReach(hand.Left, rig, t.position, cfg);
            }
            hand.ClimbRetryUntil = -10f;
            hand.Catching = false;
            return;
        }
        if (!c.data.isClimbing && !c.refs.climbing.CanClimb())
            return;
        if (
            RecoverWait(c) > 0f
            || (catching && c.data.currentRagdollControll < TraversalRefusal.ClimbHoldControl)
        )
            return;
        var at = t.position;
        var hold = ProbeHold(c, rig, at, t, cfg, c.data.currentItem);
        // The body falls and is pushed off the rock in the game's 0.2 s, and the view and the hand go with it: a fist the
        // player has kept still is where it was when the line was let go.
        if (
            hand.FromLine
            && hold.Verdict != HoldVerdict.Grab
            && Vector3.Distance(VRInput.Hand(hand.Left).Position, hand.LineTracked) < LineStill
        )
        {
            at = hand.LineWorld;
            hold = ProbeHold(c, rig, at, t, cfg, c.data.currentItem);
        }
        UseProbe(hold);
        if (hold.Verdict != HoldVerdict.Grab)
        {
            if (hand.FromLine)
                Plugin.Log.LogInfo(
                    $"[interact] the {(hand.Left ? "left" : "right")} fist beside the line takes nothing: {hold.Verdict}, hit {hold.Hit}, {hold.Angle:0} deg"
                );
            // The hand is no longer on a hold the game takes: said as at a press.
            if (hand.FromLine && probeRefused)
                DenySlope(hand.Left);
            else if (hand.FromLine)
                DenyReach(hand.Left, rig, at, cfg);
            if (!catching)
                hand.ClimbRetryUntil = -10f;
            return;
        }
        hand.ClimbRetryUntil = -10f;
        hand.Catching = false;
        if (StartClimb(c, rig, at, cfg))
        {
            // The hook hand drew its hook from a slot: that grip ends here, not at the release, or the slot's draw
            // (BodyInventory.drawSlot) stays on the hand (#21). Not holding, so the extension never holsters for it.
            if (hand.Action == GripPressAction.Extension && hand.Extension != null)
                hand.Extension.EndPress(new GripHookContext(c, hand.Left, t.position, null, false));
            hand.Extension = null;
            hand.Action = GripPressAction.Climb;
            CatchPulse(hand.Left, hold.Kind, recentFall, cfg);
        }
        else
            DenyClimb(c, rig, hand.Left, at);
    }

    /// <summary>What a grip at the hand would meet: the one probe behind the chalk ring, the grip and its refusals.</summary>
    private struct HoldProbe
    {
        public HoldVerdict Verdict;
        public bool Hit;
        public Vector3 Point;
        public Vector3 Normal;
        public float Angle;
        public float Allowance;
        public HoldKind Kind;
    }

    private static void UseProbe(in HoldProbe hold)
    {
        probeVerdict = hold.Verdict;
        probeHit = hold.Hit;
        probePoint = hold.Point;
        probeNormal = hold.Normal;
        probeAngle = hold.Angle;
        probeAllowance = hold.Allowance;
        probeRefused = hold.Verdict is HoldVerdict.TooFlat or HoldVerdict.Overhang;
    }

    /// <summary>
    /// Looks for the hold a grip at the hand would take, along the reach (eye through hand) and then along the hand,
    /// and judges it as the game's climb start would (<see cref="ClimbReach.Judge"/>): the angle through the surface's
    /// climb modifier (CharacterClimbing.cs:526-547, ClimbModifierSurface.cs:63-70) and the reach from the camera
    /// (:567-576). An outstretched arm reaches <c>ClimbReachAssist</c> farther along the reach.
    /// </summary>
    private static HoldProbe ProbeHold(
        Character c,
        VRRig rig,
        Vector3 handPos,
        Transform hand,
        InteractConfig cfg,
        Item held
    )
    {
        var probe = default(HoldProbe);
        var eye = Eye(rig);
        // Judged on how far your real arm is out, added in real metres (Camera.WorldScale).
        probe.Allowance = RealScale.World(
            ClimbReach.Allowance(
                RealScale.Real(Vector3.Distance(eye, handPos)),
                cfg.ClimbReachAssist
            )
        );
        if (
            !CastHold(
                eye,
                handPos,
                hand.Fingers(),
                cfg.ClimbRadius,
                probe.Allowance,
                held,
                out var hit,
                out float beyond
            )
        )
            return probe;

        // Same lookup as CharacterClimbing.SampleWall (CharacterClimbing.cs:460).
        var mod = hit.collider.GetComponent<ClimbModifierSurface>();
        bool hasMod = mod != null;
        probe.Kind = ClimbRules.Kind(
            hasMod,
            hasMod && mod.onlySlideDown,
            hasMod && (mod.applyStatus || mod.applyPetrify),
            hasMod ? mod.staminaUsageMultiplier : 1f
        );
        probe.Hit = true;
        probe.Point = hit.point;
        probe.Normal = hit.normal;
        probe.Angle = Vector3.Angle(hit.normal, Vector3.up);
        if (
            hasMod
            && ModHasRange != null
            && ModHasRange(mod)
            && Vector3.Distance(mod.transform.position, c.Center) < ModRange(mod)
        )
            probe.Angle = 90f;
        probe.Verdict = ClimbReach.Judge(
            beyond,
            cfg.ClimbRadius,
            probe.Allowance,
            Vector3.Distance(eye, hit.point),
            probe.Angle,
            c.data.isClimbing
        );
        return probe;
    }

    /// <summary>
    /// The surface for a grip: along the reach from <see cref="ProbeBack"/> behind the hand to the grab reach plus the
    /// "too far" band past it; failing a hold within the grab radius there, along the hand, then straight at the climbable
    /// face the reach found. <paramref name="beyond"/>
    /// is the surface's distance past the hand (negative inside the rock). The held item's own colliders never count
    /// (VR run 38's held cactus read as rock).
    /// </summary>
    private static bool CastHold(
        Vector3 eye,
        Vector3 handPos,
        Vector3 handForward,
        float radius,
        float allowance,
        Item held,
        out RaycastHit hit,
        out float beyond
    )
    {
        var dir = handPos - eye;
        float eyeToHand = dir.magnitude;
        dir = eyeToHand > 1e-2f ? dir / eyeToHand : handForward;
        float back = Mathf.Clamp(eyeToHand - 0.05f, 0f, ProbeBack);
        float reach = radius + allowance;
        bool along =
            Physics.Raycast(
                handPos - dir * back,
                dir,
                out hit,
                back + reach + TraversalRefusal.ReachProbe,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            ) && !OnHeld(hit, held);
        beyond = along ? hit.distance - back : float.PositiveInfinity;
        if (along && beyond <= reach)
            return true;
        if (
            Physics.Raycast(
                handPos - handForward * 0.1f,
                handForward,
                out var ahead,
                0.1f + radius,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            ) && !OnHeld(ahead, held)
        )
        {
            hit = ahead;
            beyond = ahead.distance - 0.1f;
            return true;
        }
        // A face close to the wall looks along it at the hand beside: 4 cm off the rock read as 13 along that look, and
        // the second hand of a climb got no hold (vr.15). Straight at the rock it found, the hand is as near as it is.
        if (
            along
            && ClimbRules.GrabAngleOk(Vector3.Angle(hit.normal, Vector3.up))
            && Physics.Raycast(
                handPos + hit.normal * 0.1f,
                -hit.normal,
                out var beside,
                0.1f + radius,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            )
            && !OnHeld(beside, held)
            && ClimbRules.GrabAngleOk(Vector3.Angle(beside.normal, Vector3.up))
        )
        {
            hit = beside;
            beyond = beside.distance - 0.1f;
        }
        return along;
    }

    private static bool OnHeld(in RaycastHit hit, Item held) =>
        held != null && hit.collider.GetComponentInParent<Item>() == held;

    /// <summary>
    /// Something nearer than a friend takes this hand's grip now, so an open palm must not reach past it: a grip already
    /// owned, a fall (the wall catch), whatever glows for the hand, a hold with the climb ring, or an extension that claims
    /// with no grab target (body slot, rope, vine or handle, a thorn, tick or worn pack, a body-part refusal). Not the
    /// friend's own body, nor rock merely beside the hand, which is normal at a lip. No rig hand reads as busy. It casts
    /// and walks the extensions in preview, which never allocates (#49), so callers ask only for an arm that could reach
    /// a friend (Core <see cref="PalmReach.MayBeBusy"/>). <paramref name="probe"/> is the hold verdict, for the self-test
    /// note.
    /// </summary>
    internal static bool HandBusy(Character c, bool left, out HoldVerdict probe)
    {
        probe = default;
        var rig = VRRig.Instance;
        var t = rig != null ? rig.Hand(left) : null;
        if (t == null)
            return true;
        var hand = left ? LeftHand : RightHand;
        if (hand.Action != GripPressAction.None || Falling(c))
            return true;
        // Whatever glows for this hand is what its grip takes, at the hand or on its aim. A glow on a friend is no rival;
        // only one from the fallback interact along the aim can be on a friend.
        if (
            (Time.frameCount - hand.PreviewFrame <= 1 && hand.PreviewAny)
            || GripPreview(left) is not (null or CharacterInteractible)
        )
            return true;
        var cfg = InteractConfig.Instance;
        var item = c.data.currentItem;
        var pos = t.position;
        if (cfg.PhysicalClimb)
        {
            var hold = ProbeHold(c, rig, pos, t, cfg, item);
            probe = hold.Verdict;
            if (hold.Verdict == HoldVerdict.Grab)
                return true;
        }
        bool thisHolds = item != null && LocalHold.ItemInLeftHand == left;
        var ctx = new GripHookContext(c, left, pos, item, thisHolds, preview: true);
        var claim = GripHooks.Claim(ctx);
        return claim != null
            && !(claim is Social.SocialHands && Social.SocialHands.TouchReach(ctx));
    }

    /// <summary>
    /// The "can grab here" cue that replaces the game's climb reticle (<c>sinceCanClimb</c>, CharacterClimbing.cs:581),
    /// from the same probe and verdict as the grip (<see cref="ProbeHold"/>): a solid chalk ring and one contact tick
    /// where a grip now would catch, a faint ring on climbable rock just past the reach, and the red refusal ring
    /// under an outstretched hand on rock the game will not take. Per frame, three casts at most, no allocation.
    /// </summary>
    private static void UpdateHover(
        Hand hand,
        Character c,
        VRRig rig,
        InteractConfig cfg,
        float now
    )
    {
        var t = rig.Hand(hand.Left);
        ref var state = ref VRInput.Hand(hand.Left);
        bool holdsHere = c.data.currentItem != null && LocalHold.ItemInLeftHand == hand.Left;
        if (
            !cfg.PhysicalClimb
            || !cfg.ClimbHoverRing
            || t == null
            || !state.Tracked
            || hand.Grip.Held
            || hand.Action != GripPressAction.None
            || holdsHere
            || c.data.carrierCondor
            || !c.refs.climbing.CanClimb()
            // Out of stamina, the game refuses a new grab within 1 s of the last (CharacterClimbing.cs:577).
            || (
                !c.data.isClimbing
                && SinceLastClimbStarted != null
                && SinceLastClimbStarted(c.refs.climbing) <= 1f
                && OutOfStamina(c)
            )
        )
        {
            // A closed grip, or a climb that holds the ring off (the regrip grace, then CanClimb's 0.2 s), restarts
            // the hover's retouch wait every frame: the release ticks nothing for the rock the hand just left.
            Climb.ClimbHover.Hide(
                hand.Left,
                now,
                gripping: hand.Grip.Held || !c.refs.climbing.CanClimb()
            );
            return;
        }
        var hold = ProbeHold(c, rig, t.position, t, cfg, c.data.currentItem);
        if (hold.Verdict is HoldVerdict.Grab or HoldVerdict.Approach)
        {
            bool ready = hold.Verdict == HoldVerdict.Grab;
            if (Climb.ClimbHover.Show(hand.Left, hold.Point, hold.Normal, ready, now))
                Affordance.Contact(hand.Left);
            return;
        }
        Climb.ClimbHover.Hide(hand.Left, now);
        // Rock the game will not take, under a hand held out for it: the refusal shows before the grip, not after.
        var eye = Eye(rig);
        // A hand that reaches for a friend is not held out for the rock behind them.
        if (
            Vector3.Distance(eye, t.position) < ClimbReach.BentArm
            || Social.SocialHands.Instance.ReachingOut(hand.Left)
        )
            return;
        if (hold.Verdict == HoldVerdict.Overhang)
            Affordance.Hover(hand.Left, hold.Point, DenyReason.Overhang);
        else if (hold.Verdict == HoldVerdict.TooFlat && hold.Angle >= HoverTooFlatFrom)
            Affordance.Hover(hand.Left, hold.Point, DenyReason.TooFlat);
        else if (hold.Verdict == HoldVerdict.OutOfReach)
            Affordance.Hover(
                hand.Left,
                hold.Point,
                DenyReason.OutOfReach,
                DenyHint.Range(eye, hold.Point, GameClimbRay)
            );
    }

    /// <summary>Grab feel by surface: a TICK on an easy hold, a THUNK on rock, a RUMBLE burst on a slippery one, and
    /// one ALARM pair on a hazard (it plays without ui.affordance).</summary>
    private static void HoldPulse(bool left, HoldKind kind)
    {
        switch (kind)
        {
            case HoldKind.Easy:
                Haptics.Play(left, HapticVocabulary.Tick);
                break;
            case HoldKind.Slippery:
                Haptics.Play(left, HapticVocabulary.Rumble(0.25f, 0.25f));
                break;
            case HoldKind.Hazard:
                Affordance.Alarm(left);
                break;
            default:
                Haptics.Play(left, HapticVocabulary.Thunk());
                break;
        }
    }

    /// <summary>
    /// The last climbing hand thrown upward as it lets go: queue the game's climb jump in that direction. Mirrors the
    /// vanilla gate (CharacterClimbing.cs:128, <see cref="TraversalRefusal.Lunge"/>) so a refused jump does not
    /// stretch the grace, and says why: still recovering from the last jump (TooSoon) or out of stamina.
    /// </summary>
    private static void TryLunge(Hand hand, Character c, VRRig rig, InteractConfig cfg)
    {
        var d = c.data;
        var v = HandVelocity(hand, rig);
        float below = VRInput.HeadPosition.y - VRInput.Hand(hand.Left).Position.y;
        string release = System.FormattableString.Invariant(
            $"release: on-wall up {ClimbInput.OnWall(v.N(), d.climbNormal.N()).Y:0.00} m/s (need {cfg.LungeSpeed:0.00}), raw up {v.y:0.00} m/s, wall normal {Vector3.Angle(d.climbNormal, Vector3.up):0} deg from up, {below:0.00} m below the head (max {LungeIntent.ShoulderDrop:0.00}), frame {Time.unscaledDeltaTime * 1000f:0.0} ms -> "
        );
        if (!d.isClimbing)
        {
            LungeOutcome(release + "not climbing");
            return;
        }
        var stick = ClimbInput.Lunge(v.N(), d.climbNormal.N(), cfg.LungeSpeed);
        if (stick == System.Numerics.Vector2.Zero)
        {
            LungeOutcome(release + "dropped: too slow along the wall");
            return;
        }
        // A fling, not a reach: let go at or above the shoulder (LungeIntent), then confirmed once the arm is seen
        // still rising a moment later (ConfirmLunge).
        if (!LungeIntent.AtRelease(v.y, cfg.LungeSpeed, below))
        {
            LungeOutcome(release + "dropped: not a fling (AtRelease)");
            return;
        }
        LastLungeNote = release + "queued";
        lungeHand = hand;
        lungeStick = stick;
        lungeCheckAt = Time.time + LungeIntent.ConfirmDelay;
        Grace.Extend(LungeIntent.ConfirmDelay + 0.05f);
    }

    /// <summary>Ends <see cref="LastLungeNote"/> on a final outcome and logs it once: releases and confirms are rare,
    /// so this never runs per frame.</summary>
    private static void LungeOutcome(string note)
    {
        LastLungeNote = note;
        Plugin.Log.LogInfo("[interact.physical] lunge: " + note);
    }

    private static Hand lungeHand;
    private static System.Numerics.Vector2 lungeStick;
    private static float lungeCheckAt = -10f;

    /// <summary>
    /// <see cref="LungeIntent.ConfirmDelay"/> after a fling-like release: the arm still rising and the grip still
    /// open, so it was a throw and not a reach arriving at its next hold. Only then is it refused or turned into the
    /// game's climb jump.
    /// </summary>
    private static void ConfirmLunge(Character c, VRRig rig, InteractConfig cfg, float now)
    {
        if (lungeCheckAt < 0f || now < lungeCheckAt)
            return;
        lungeCheckAt = -10f;
        var hand = lungeHand;
        lungeHand = null;
        var d = c.data;
        if (hand == null)
        {
            LungeOutcome(LastLungeNote + "; confirm: no hand");
            return;
        }
        float vy = HandVelocity(hand, rig).y;
        string confirm =
            LastLungeNote
            + System.FormattableString.Invariant(
                $"; confirm: up {vy:0.00} m/s (need {0.5f * cfg.LungeSpeed:0.00}), grip held {hand.Grip.Held}, climbing {d.isClimbing} -> "
            );
        if (!d.isClimbing)
        {
            LungeOutcome(confirm + "climb ended");
            return;
        }
        if (!LungeIntent.Confirm(vy, cfg.LungeSpeed, hand.Grip.Held))
        {
            LungeOutcome(confirm + "dropped: not a fling (Confirm)");
            return;
        }
        var stick = lungeStick;
        switch (TraversalRefusal.Lunge(d.sinceClimbJump, d.outOfStaminaFor))
        {
            case DenyReason.NoStamina:
                LungeOutcome(confirm + "refused NoStamina");
                Affordance.DenyStamina(hand.Left);
                return;
            case DenyReason.TooSoon:
                LungeOutcome(confirm + "refused TooSoon");
                Affordance.DenyAtHand(hand.Left, DenyReason.TooSoon);
                return;
        }
        LungeOutcome(confirm + "fired");
        lungeInput = new Vector2(stick.X, stick.Y);
        lungePending = true;
        Climb.ClimbCues.Sound(
            Climb.ClimbCue.Whoosh,
            ClimbSound.Whoosh,
            rig.Hand(hand.Left) != null ? rig.Hand(hand.Left).position : c.Center
        );
        Grace.Extend(LungeGrace);
        Haptics.Play(hand.Left, HapticVocabulary.Thunk());
    }

    private static void BeginPhysicalClimb()
    {
        if (!physicalClimb)
        {
            Arms.Reset();
            Debt.Reset();
            lastFixedTime = Time.fixedTime;
            Grace.Reset();
            StaminaBeat.Reset();
        }
        physicalClimb = true;
        if (mantleUntil >= 0f)
            LastMantleEnd = "climbing again (re-grab)";
        mantleUntil = -10f;
    }

    private static void EndClimb(Character c)
    {
        if (physicalClimb && c.data.isClimbing && !PrimaryEdge.Held)
            c.refs.climbing.StopClimbing();
        physicalClimb = false;
        climbInput = Vector2.zero;
        Arms.Reset();
    }

    /// <summary>Climbs the game ended with no mantle, stamina left and the body under control: the rock itself let go
    /// (self-test: <c>climb</c> moves on from such a wall, #60).</summary>
    internal static int GameLetGoCount { get; private set; }

    /// <summary>Frame the jump button went down during a climb: the game ends the climb on it (CharacterClimbing.cs:152),
    /// and a jump-off is the player's own release, no torn-off slip and no rock letting go.</summary>
    private static int jumpOffFrame = -10;

    /// <summary>SampleWall's casts, in its order (CharacterClimbing.cs:433-452): the ray to just off the sample, the ray
    /// through it, then spheres of 0.1 to 0.4 m. For the log only.</summary>
    private static RaycastHit NextClimbSample(Vector3 climbPos, Vector3 normal)
    {
        var at = climbPos + Vector3.ProjectOnPlane(Vector3.up, normal).normalized * 0.05f;
        var from = climbPos + normal * 0.4f;
        var through = at - normal;
        var hit = HelperFunctions.LineCheck(
            from,
            at + normal * 0.5f,
            HelperFunctions.LayerType.TerrainMap
        );
        if (!hit.transform)
            hit = HelperFunctions.LineCheck(from, through, HelperFunctions.LayerType.TerrainMap);
        for (int i = 1; i <= 4 && !hit.transform; i++)
            hit = HelperFunctions.LineCheck(
                from,
                through,
                HelperFunctions.LayerType.TerrainMap,
                0.1f * i
            );
        return hit;
    }

    private static void UpdateClimb(
        Character c,
        VRRig rig,
        InteractConfig cfg,
        bool active,
        float dt,
        float now
    )
    {
        ConfirmLunge(c, rig, cfg, now);
        if (physicalClimb && !c.data.isClimbing)
        {
            // The game ended the climb (top-out, jump, stamina, ragdoll): grips must close again to climb.
            bool mantled =
                climbInput.y > (FriendPulls(c) ? -0.3f : 0.3f)
                && c.data.sinceClimbJump > 0.5f
                && c.data.outOfStaminaFor <= 0f
                && TryStartMantle(c, now);
            bool jumpedOff = Time.frameCount - jumpOffFrame <= 2;
            if (!mantled && !jumpedOff && c.data.sinceClimbJump > 0.5f)
            {
                TornOff(LeftHand);
                TornOff(RightHand);
            }
            // Why the game let go, once per ended climb (VR run 60's vr.15 lost its climb mid-pull with no torn-off cue).
            // The face 0.5 m above the body: while the stick (the arm pull) moves, the game lets go of any face
            // flatter than 50 degrees from up (SampleWall, CharacterClimbing.cs:475-489), its top-out.
            float faceAbove = Physics.Raycast(
                c.Center + Vector3.up * 0.5f,
                -c.data.climbNormal,
                out var above,
                1.5f,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            )
                ? Vector3.Angle(above.normal, Vector3.up)
                : -1f;
            // What the game's own sample finds a little up the wall from its last accepted climb point. Its requested
            // spot came from the stick, so this names the likely facet, not the refused hit (#60).
            var next = NextClimbSample(c.data.climbPos, c.data.climbNormal);
            string sample = next.transform
                ? System.FormattableString.Invariant(
                    $"{Vector3.Angle(next.normal, Vector3.up):0} deg from up on {next.collider.name}"
                )
                : "nothing";
            if (
                !mantled
                && !jumpedOff
                && c.data.outOfStaminaFor <= 0f
                && c.data.currentRagdollControll >= 0.25f
            )
                GameLetGoCount++;
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[interact.climb] climb ended by the game: grips L {LeftHand.Action}/{LeftHand.Grip.Held} R {RightHand.Action}/{RightHand.Grip.Held}, stick y {climbInput.y:0.00}, mantled {mantled}, jumped off {jumpedOff}, since jump {c.data.sinceClimbJump:0.00} s, out of stamina {c.data.outOfStaminaFor:0.00} s, ragdoll control {c.data.currentRagdollControll:0.00}, grounded {c.data.isGrounded}, use released {c.input.usePrimaryWasReleased} (forced off while climbing), face 0.5 m up {faceAbove:0} deg from up, last normal {Vector3.Angle(c.data.climbNormal, Vector3.up):0} deg, next sample {sample}"
                )
            );
            physicalClimb = false;
            climbInput = Vector2.zero;
            EndAction(LeftHand, GripPressAction.Climb);
            EndAction(RightHand, GripPressAction.Climb);
            Arms.Reset();
        }
        if (!physicalClimb || dt <= 0f)
            return;

        bool leftGrip = LeftHand.Action == GripPressAction.Climb;
        bool rightGrip = RightHand.Action == GripPressAction.Climb;
        Grace.Grace = cfg.ClimbRegripGrace;
        // The regrip is the player's, in real seconds (Speedy Mode, GameUtils.cs:84). It waits while a menu or wheel
        // blocks input, as ClimbHands' does, so the wall is never let go of behind an open menu.
        if (!Grace.Update(leftGrip || rightGrip, active ? Time.unscaledDeltaTime : 0f))
        {
            EndClimb(c);
            return;
        }

        bool l = leftGrip && VRInput.Left.Tracked;
        bool r = rightGrip && VRInput.Right.Tracked;
        var climbing = c.refs.climbing;
        var mod = c.data.climbMod;
        bool slideOnly = mod != null && mod.onlySlideDown;
        bool outOfStamina = c.data.outOfStaminaFor > 0f;
        // The game moves along the wall's up only off a slide-only surface, 0.5 s past a climb jump, with stamina
        // left (CharacterClimbing.cs:312-316); otherwise a pull up or down is dropped, not banked for later.
        bool yMoves = !slideOnly && !outOfStamina && c.data.sinceClimbJump > 0.5f;
        float speed = ClimbInput.WallSpeed(
            climbing.climbSpeed,
            climbing.climbSpeedMod * c.data.staminaMod * (mod != null ? mod.speedMultiplier : 1f)
        );
        float down = ClimbInput.DownSpeed(climbing.climbSpeed, climbing.climbSpeedMod);
        // The fixed steps since the last frame ran on the stick set then (FixedUpdate runs before Update): pay for
        // exactly those, so a drop (0.14 m per step) is counted whole whatever the frame rate.
        float fixedDt = Time.fixedDeltaTime;
        float stepped = Mathf.Round((Time.fixedTime - lastFixedTime) / fixedDt) * fixedDt;
        lastFixedTime = Time.fixedTime;
        Debt.Pay(new(climbInput.x, climbInput.y), speed, down, yMoves, stepped);

        var d = Arms.Update(l, VRInput.Left.Position.N(), r, VRInput.Right.Position.N(), dt).U();
        var world = (rig.Origin != null ? rig.Origin.TransformVector(d) : d) * cfg.ClimbGain;
        var pull = ClimbInput.OnWall(world.N(), c.data.climbNormal.N());
        // Both hands open (or lost): the regrip grace holds the climb, but nothing is pulling any more.
        if (l || r)
            Debt.Add(pull, yMoves);
        else
            Debt.Reset();
        var stick = Debt.Stick(speed, down, fixedDt);
        climbInput = new Vector2(stick.X, stick.Y);
        DenyPull(
            TraversalRefusal.Pull(
                speed > 0f ? pull.Y / (speed * dt) : 0f,
                slideOnly,
                outOfStamina,
                sinceClimbJump: c.data.sinceClimbJump
            ),
            leftGrip,
            rightGrip
        );

        if (cfg.StaminaHaptics && (leftGrip || rightGrip))
            StaminaFeel(
                c,
                climbing,
                slideOnly,
                outOfStamina,
                HandPick.One(leftGrip, rightGrip, VRInput.OffHandLeft)
            );
    }

    /// <summary>
    /// Climb stamina on one gripping hand (<see cref="StaminaHaptics"/>): a slide as one SLIP at its start (played
    /// without ui.affordance), then a TICK every 0.3 s. Low stamina plays nothing here: the wrist alert covers it
    /// (StatusAlerts).
    /// </summary>
    private static void StaminaFeel(
        Character c,
        CharacterClimbing climbing,
        bool slideOnly,
        bool outOfStamina,
        bool hand
    )
    {
        var mod = c.data.climbMod;
        float slide = ClimbRules.SlideSpeed(
            climbing.playerSlide.y,
            slideOnly,
            mod != null ? mod.speedMultiplier : 1f,
            climbing.climbSpeed * climbing.climbSpeedMod,
            slippy: c.data.slippy
        );
        switch (
            StaminaBeat.Update(
                c.GetTotalStamina(),
                outOfStamina,
                slide,
                Time.unscaledTime,
                out var p
            )
        )
        {
            case StaminaCue.SlipStart:
                Affordance.Slip(hand);
                break;
            case StaminaCue.SlideTick:
                Haptics.Play(hand, p, StaminaBeat.Priority);
                break;
        }
    }

    /// <summary>
    /// C4: a grab that stops a fall (the game turns it into a slide down the wall from the same
    /// <c>avarageVelocity</c>, <c>StartClimbRpc</c>, CharacterClimbing.cs:386-389): the hold ratchets, longer and
    /// harder the faster the fall (<see cref="ClimbFeel.Catch"/>). A clean grab keeps its surface pulse. Folded into
    /// <c>HapticDetail</c>: the catch plays only at Full with <c>Interaction.ClimbSurfaceFeel</c> on.
    /// </summary>
    /// <summary>The fall speed the last wall grab stopped (0 when already climbing), for the self-test (vr.51b).</summary>
    internal static float LastCatchFall { get; private set; }

    /// <summary>The fastest recent fall, fading at 8 m/s per second: a hand that brushes the rock on the way in brakes
    /// the body before the grip closes (run 36 read 0.7 m/s at the grab after a 3.7 m/s fall), so the catch is felt
    /// from the speed the body actually fell at.</summary>
    private static float recentFall;

    private static void TrackFall(Character c, float dt)
    {
        recentFall = c.data.isClimbingAnything ? 0f : Mathf.Max(FallSpeed(c), recentFall - 8f * dt);
    }

    /// <summary>Downward speed now: the faster of the game's smoothed <c>avarageVelocity</c> and the hip's own, so a
    /// grab mid-fall is not read from a lagging average.</summary>
    private static float FallSpeed(Character c)
    {
        float fall = -c.data.avarageVelocity.y;
        if (c.refs.hip != null)
            fall = Mathf.Max(fall, -c.refs.hip.Rig.linearVelocity.y);
        return fall;
    }

    private static void CatchPulse(bool left, HoldKind kind, float fallSpeed, InteractConfig cfg)
    {
        var p = cfg.ClimbSurfaceFeel && Haptics.Detailed ? ClimbFeel.Catch(fallSpeed) : default;
        if (p.Amplitude > 0f)
            Climb.ClimbCues.Pulse(Climb.ClimbCue.Catch, left, p);
        else
            HoldPulse(left, kind);
    }

    /// <summary>The pickup really happened: the success tick in hand. A grab the game pocketed shows in the hotbar,
    /// as it does for a flat player, so it plays nothing.</summary>
    private static void PickupDone(Hand hand)
    {
        if (!hand.Pocketing)
            Haptics.Play(hand.Left, HapticVocabulary.Thunk());
    }

    /// <summary>Grows when a search fills it (once, kept for the session), so no handle is cut off its end.</summary>
    private static Collider[] handleHits = new Collider[32];

    /// <summary>The "would work" spot for a condor's prey: the nearest free piton or handle within 5 m.</summary>
    private static DenyHint NearestHandle(Vector3 from)
    {
        int n;
        while (true)
        {
            n = Physics.OverlapSphereNonAlloc(
                from,
                5f,
                handleHits,
                Physics.AllLayers,
                QueryTriggerInteraction.Collide
            );
            if (n < handleHits.Length || handleHits.Length >= 1024)
                break;
            handleHits = new Collider[handleHits.Length * 2];
        }
        ClimbHandle best = null;
        float bestSq = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            var handle =
                handleHits[i] != null ? handleHits[i].GetComponentInParent<ClimbHandle>() : null;
            handleHits[i] = null;
            if (handle == null || handle.hanger != null)
                continue;
            float d = (handle.transform.position - from).sqrMagnitude;
            if (d < bestSq)
            {
                bestSq = d;
                best = handle;
            }
        }
        return best != null ? DenyHint.On(best.transform) : default;
    }

    /// <summary>
    /// The game has no mantle: a climber pushing up lets go of the wall when it samples the flat top
    /// (CharacterClimbing.cs:485, then :284) and walks over the lip with the same held stick. An arm pull that
    /// tops out onto a walkable ledge keeps walking toward it while a grip stays closed, until the hip is
    /// <see cref="MantleWalk.PastLip"/> past the last face point and over the top on the ground, the hip drops
    /// <see cref="MantleWalk.Drop"/> under its highest, or for <see cref="MantleWalk.Deadline"/>.
    /// </summary>
    private static bool TryStartMantle(Character c, float now)
    {
        var into = -c.data.climbNormal;
        into.y = 0f;
        if (into.sqrMagnitude < 1e-4f)
            return false;
        into.Normalize();
        if (
            !LedgeAhead(c, into, 0.5f, out var hit)
            && !(FriendPulls(c) && LedgeAhead(c, into, 1f, out hit))
        )
            return false;
        mantleDir = into;
        // The game writes climbPos only for an accepted wall sample (CharacterClimbing.cs:495), so a refused flat
        // top leaves it on the face: the lip the walk measures from.
        mantleLip = c.data.climbPos;
        mantleTop = hit.point.y;
        mantleMaxAbove = float.NegativeInfinity;
        mantleUntil = now + MantleWalk.Deadline;
        LastMantleEnd = "still walking";
        LastMantleAt = UI.Affordances.CueLog.Now;
        // Stepped up: a settle tick on one hand still on the lip, so a push-down on the ledge is learnt as the move.
        if (LeftHand.Grip.Held || RightHand.Grip.Held)
        {
            LastMantleLeft = HandPick.One(
                LeftHand.Grip.Held,
                RightHand.Grip.Held,
                VRInput.OffHandLeft
            );
            Affordance.Contact(LastMantleLeft);
        }
        return true;
    }

    /// <summary>A friend's reach has the player now, or did within the game's own window for a grab after it
    /// (CharacterClimbing.cs:377). They lift the body, so closed fists held still top out too, the owner's choice; only
    /// arms climbing down, or opened grips, refuse the ledge (#451).</summary>
    private static bool FriendPulls(Character c) => c.data.sinceGrabFriend < 0.5f;

    /// <summary>Walkable ground <paramref name="ahead"/> m into the wall from the body. A climber's own pull leaves the
    /// wall 0.4 m out; a friend's drags them toward a point ahead of the friend (CharacterGrabbing.Reach, :249), so they
    /// leave it 0.7 m out, and 0.5 m ahead was still over the drop: no walk, and they fell (#451).</summary>
    private static bool LedgeAhead(Character c, Vector3 into, float ahead, out RaycastHit hit) =>
        Physics.Raycast(
            c.Center + Vector3.up + into * ahead,
            Vector3.down,
            out hit,
            2f,
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        ) && ClimbRules.IsLedgeTop(Vector3.Angle(hit.normal, Vector3.up));

    /// <summary>
    /// One frame of the top-out walk: add the walk stick, or end the walk on a let-go grip, a new climb, the
    /// ledge, a fall or the deadline (<see cref="MantleWalk.End"/>), logging how it ended once.
    /// </summary>
    private static void StepMantle(Character c, CharacterInput input, float now)
    {
        var hip = c.refs.hip != null ? c.refs.hip.Rig.position : c.Center;
        float past = Vector3.Dot(hip - mantleLip, mantleDir);
        float above = hip.y - mantleTop;
        mantleMaxAbove = Mathf.Max(mantleMaxAbove, above);
        string ended =
            c.data.isClimbing ? "climbing again"
            : !(LeftHand.Grip.Held || RightHand.Grip.Held) ? "grips opened"
            : null;
        if (ended == null)
        {
            switch (
                MantleWalk.End(
                    mantleUntil - now,
                    past,
                    above,
                    c.data.isGrounded,
                    c.data.sinceGrounded,
                    mantleMaxAbove
                )
            )
            {
                case MantleEnd.OnLedge:
                    ended = "on the ledge";
                    break;
                case MantleEnd.Deadline:
                    ended = "deadline";
                    break;
                case MantleEnd.Fell:
                    ended = "fell back";
                    break;
                default:
                    var walk = ClimbInput.WalkStick(
                        mantleDir.N(),
                        c.data.lookDirection.N(),
                        c.data.lookDirection_Right.N()
                    );
                    input.movementInput = Vector2.ClampMagnitude(
                        input.movementInput + new Vector2(walk.X, walk.Y),
                        1f
                    );
                    return;
            }
        }
        LastMantleEnd = System.FormattableString.Invariant(
            $"{ended} after {now - (mantleUntil - MantleWalk.Deadline):0.00} s, hip {past:0.00} m past the lip, {above:0.00} m above the top, grounded {c.data.isGrounded} ({c.data.sinceGrounded:0.00} s)"
        );
        Plugin.Log.LogInfo("[interact.climb] top-out walk ended: " + LastMantleEnd);
        mantleUntil = -10f;
    }

    /// <summary>
    /// An upward arm pull the game drops (C3): no stamina, or a slide-only surface. The lower gripping hand, the one
    /// doing the pull, gets the refusal: the stamina cue with the wrist bar, or a slip. Rate-limited by the cue gate.
    /// </summary>
    private static void DenyPull(DenyReason reason, bool leftGrip, bool rightGrip)
    {
        if (reason == DenyReason.None || !(leftGrip || rightGrip))
            return;
        bool left = leftGrip && (!rightGrip || VRInput.Left.Position.y <= VRInput.Right.Position.y);
        if (reason == DenyReason.NoStamina)
            Affordance.DenyStamina(left);
        else
            Affordance.DenyAtHand(left, reason);
    }

    /// <summary>
    /// The game ended a climb this hand was still gripping, and not by a jump or a top-out: an overhang, a ragdoll, a
    /// frog or a pull tore it off (CharacterClimbing.cs:280-286, :641-658). The SLIP pattern ("lost hold"), so it
    /// never feels like a voluntary release or a grab.
    /// </summary>
    private static void TornOff(Hand hand)
    {
        if (hand.Action == GripPressAction.Climb && hand.Grip.Held)
            TearOff(hand.Left);
    }

    /// <summary>A hold was torn from this hand (a wall, rope, vine or handle): the SLIP, recorded as
    /// <see cref="CueFeel.Slip"/>. Plays without ui.affordance.</summary>
    internal static void TearOff(bool left) => Affordance.Slip(left);

    /// <summary>Which grip the game's pick is made for (<see cref="PickHand"/>, <see cref="HeadPickBlocked"/>).</summary>
    private static void UpdatePick(Character c, VRRig rig, InteractConfig cfg)
    {
        // A running hold keeps its pick, hand or head, on the release frame too, so ReleaseInteract still runs
        // (Interaction.cs:102). A lost hand gives it back.
        bool holds =
            Interaction.instance != null
            && Interaction.instance.currentHeldInteractible is Object live
            && live != null
            && (PickHand < 0 || VRInput.Hand(PickHand == 0).Tracked);
        if (!holds)
        {
            bool l = PicksAlongAim(LeftHand, c, rig, cfg, out bool pointL);
            bool r = PicksAlongAim(RightHand, c, rig, cfg, out bool pointR);
            // Both: the pointing one, the left first, as for AimHand; else the dominant hand.
            PickHand =
                l && (!r || pointL || (!pointR && VRInput.LeftHanded)) ? 0
                : r ? 1
                : -1;
        }
        HeadPickBlocked =
            PickHand < 0
            && (Interacts(LeftHand) || Interacts(RightHand))
            && !(Interacts(LeftHand) && LeftHand.Pick == PickSource.Head)
            && !(Interacts(RightHand) && RightHand.Pick == PickSource.Head);
    }

    /// <summary>A closed fallback grip, or a posed tap about to press.</summary>
    private static bool Interacts(Hand hand) =>
        hand.Action == GripPressAction.Interact || hand.TapPending;

    /// <summary>With food in the other hand this closed fist got its item or its refusal: the head picks the friend
    /// to feed again (Item.cs:1039-1050).</summary>
    private static bool LeavesPickToHead(Hand hand, Character c)
    {
        var held = c.data.currentItem;
        return hand.Action == GripPressAction.Interact
            && GripIntent.LeavesPickToHead(
                held != null && held.canUseOnFriend,
                hand.Target != null,
                InteractReady
            );
    }

    /// <summary>This grip's interact goes along its aim and meets something: it closed on its own target, or it
    /// points.</summary>
    private static bool PicksAlongAim(
        Hand hand,
        Character c,
        VRRig rig,
        InteractConfig cfg,
        out bool pointing
    )
    {
        pointing = false;
        if (!Interacts(hand) || LeavesPickToHead(hand, c))
            return false;
        pointing = GripIntent.IsPointing(LocalAvatar.ControllerCurls(hand.Left));
        return (hand.Pick == PickSource.Hand || pointing)
            && AimedPick(hand, c, rig, cfg, pointing) != null;
    }

    private static void UpdateAim(InteractConfig cfg)
    {
        int was = AimHand;
        AimHand = -1;
        if (!cfg.HandAimedInteract)
            return;
        // A hold a grip's interact runs keeps the aim it started on, head or hand: a switch moves the game's pick and
        // drops the hold (Interaction.cs:128-132). The grip presses at 0.6 and holds down to 0.4 while IsPointing wants
        // the curls over 0.6, so the point can come or go under a closed grip (#251).
        var held =
            Interaction.instance != null ? Interaction.instance.currentHeldInteractible : null;
        // A hand's aim only while that hand is tracked: a lost hand gives the hold back to the normal pick.
        bool tracked = was < 0 || (was == 0 ? VRInput.Left.Tracked : VRInput.Right.Tracked);
        if (
            tracked
            && held is Object live
            && live != null
            && (
                (LeftHand.Action == GripPressAction.Interact && LeftHand.Injected)
                || (RightHand.Action == GripPressAction.Interact && RightHand.Injected)
            )
        )
        {
            AimHand = was;
            return;
        }
        bool l = VRInput.Left.Tracked && GripIntent.IsPointing(LocalAvatar.ControllerCurls(true));
        bool r = VRInput.Right.Tracked && GripIntent.IsPointing(LocalAvatar.ControllerCurls(false));
        // The hand whose grip runs the interact aims it, whichever side: a hand holding an item with its finger off
        // the trigger also reads as pointing, and took the aim from the left's pointed grip (vr58: the amulet hand
        // aimed, the statue went unhovered).
        if (l && LeftHand.Action == GripPressAction.Interact)
            AimHand = 0;
        else if (r && RightHand.Action == GripPressAction.Interact)
            AimHand = 1;
        // Both pointing: the dominant hand aims (Input.DominantHand mirrors the layout, docs/controls.md).
        else if (l && (!r || VRInput.LeftHanded))
            AimHand = 0;
        else if (r)
            AimHand = 1;
    }

    private static int eatTrace = -1;
    private static int eatTraceLines;

    /// <summary>Self-test diagnosis of eat-at-mouth (vr.12): one Debug line whenever a gate on the way from the grip
    /// at the mouth to the game's primary use flips, at most 80 per held item. The item fields show the previous
    /// frame's <c>CharacterItems.DoUsing</c> (CharacterItems.cs:196): its cancels (:209-216) zero castProgress.</summary>
    private static void TraceEat(
        Character c,
        CharacterInput input,
        VRRig rig,
        InteractConfig cfg,
        bool holding,
        Transform mouthHand,
        bool atMouth,
        bool primaryDown
    )
    {
        var item = c.data.currentItem;
        if (!holding || item == null)
        {
            eatTrace = -1;
            eatTraceLines = 0;
            return;
        }
        float d = -1f;
        if (rig.Head != null && mouthHand != null)
        {
            // The real mouth under the eyes, in real metres (Camera.WorldScale).
            var mouth = RealScale.World(
                MouthGesture
                    .MouthPoint(rig.Head.position.N(), rig.Head.rotation.N(), Mouth.MouthOffset)
                    .U(),
                rig.Head.position
            );
            d = RealScale.Real(
                Vector3.Distance(
                    mouth,
                    Physical.ItemGestures.MouthContact(
                        item,
                        mouthHand,
                        LocalHold.ItemInLeftHand,
                        mouth
                    )
                )
            );
        }
        bool inside = d >= 0f && d <= Mouth.ExitRadius;
        bool canUse = item.CanUsePrimary();
        var gui = GUIManager.instance;
        bool guiBlocks = gui != null && (gui.windowBlockingInput || gui.wheelActive);
        int mask =
            (cfg.EatAtMouth ? 1 : 0)
            | (Hold.Edible ? 2 : 0)
            | (VRInput.HeadTracked ? 4 : 0)
            | (inside ? 8 : 0)
            | (atMouth ? 16 : 0)
            | (primaryDown ? 32 : 0)
            | (PrimaryEdge.Held ? 64 : 0)
            | (useBlocked ? 128 : 0)
            | (input.usePrimaryIsPressed ? 256 : 0)
            | (input.usePrimaryWasReleased ? 512 : 0)
            | (input.useSecondaryIsPressed ? 1024 : 0)
            | (input.useSecondaryWasReleased ? 2048 : 0)
            | (item.isUsingPrimary ? 4096 : 0)
            | (item.isUsingSecondary ? 8192 : 0)
            | (canUse ? 16384 : 0)
            | (guiBlocks ? 32768 : 0);
        if (mask == eatTrace || eatTraceLines >= 80)
            return;
        eatTrace = mask;
        eatTraceLines++;
        Plugin.Log.LogDebug(
            $"[interact.eat] f{Time.frameCount} {item.name}: eatAtMouth {cfg.EatAtMouth}, edible {Hold.Edible}, head tracked {VRInput.HeadTracked}, "
                + $"item {d:0.000} m from the mouth (inside {inside}), atMouth {atMouth}, trigger {primaryDown}, "
                + $"edge pressed {PrimaryEdge.Pressed} held {PrimaryEdge.Held}, blocked {useBlocked}; input primary "
                + $"{input.usePrimaryWasPressed}/{input.usePrimaryIsPressed}/{input.usePrimaryWasReleased} secondary "
                + $"{input.useSecondaryWasPressed}/{input.useSecondaryIsPressed}/{input.useSecondaryWasReleased} (pressed/held/released); "
                + $"item using {item.isUsingPrimary}/{item.isUsingSecondary} cast {item.castProgress:0.000} canUse {canUse}, gui blocks {guiBlocks}"
        );
    }

    private static void Inject(
        Character c,
        CharacterInput input,
        VRRig rig,
        InteractConfig cfg,
        float dt,
        float now
    )
    {
        // Interact: grabs and the grip fallback press the game's interact button while the grip stays closed.
        GrabTarget = null;
        GripInteractActive = false;
        bool interactDown = false;
        var interaction = Interaction.instance;
        bool heldInteraction = interaction != null && interaction.currentHeldInteractible != null;
        // The hand a hold runs for has opened: the other fist, closed on something else or nothing, does not carry it on.
        // Its interact comes back next frame, once the game has seen the release.
        bool holdLetGo =
            heldInteraction && PickHand >= 0 && !Interacts(PickHand == 0 ? LeftHand : RightHand);
        foreach (var hand in Hands)
        {
            hand.Injected = false;
            if (hand.TapPending)
            {
                hand.TapPending = false;
                interactDown = hand.Injected = true;
                GripInteractActive = true;
            }
            switch (hand.Action)
            {
                case GripPressAction.GrabItem:
                case GripPressAction.GrabInteractible:
                    bool pending = hand.Target is Item && !hand.Confirmed;
                    // Picked up: a grip still closed on it stops holding interact, so a cook or light gesture gets a
                    // fresh press (Interaction.cs:116 only starts a hold after interact was up).
                    // A put-away that dropped the held item (a climb start) has not landed yet: its RPC would stash the
                    // item this pickup equips (PutAwayGuard). Hold the press, and its retry, until it has. The same
                    // for the rest of the equip cooldown after a drop, pickup or draw: pressed into it, the pickup was
                    // ignored (Item.cs:580) and only the retry took it, past 0.3 s.
                    if (
                        pending
                        && (
                            PutAwayGuard.Pending
                            || GripIntent.PickupWait(now, c.refs.items.lastEquippedSlotTime) > 0f
                        )
                    )
                    {
                        hand.RetryAt = now + PickupRetry;
                        break;
                    }
                    // A pointed pickup the game has not taken yet still needs the game's reach and sight (#270).
                    if (
                        pending
                        && hand.PointedGrab
                        && hand.Target is Item far
                        && far.gameObject.activeInHierarchy
                    )
                    {
                        var refused = PointPickup.Verdict(rig, far, out var at);
                        if (refused != DenyReason.None)
                        {
                            Affordance.Deny(
                                hand.Left,
                                at,
                                refused,
                                refused == DenyReason.OutOfReach
                                && Affordance.Hints
                                && interaction != null
                                    ? DenyHint.Range(Eye(rig), at, PointPickup.Reach(interaction))
                                    : default
                            );
                            CancelPickup(hand);
                            break;
                        }
                    }
                    if (hand.Target is Item grabbed && !ConfirmPickup(hand, c, grabbed, now))
                        break;
                    // The game takes a press only after interact was up (Interaction.cs:109-124): one held from before
                    // this grab, by either hand, a gesture or the wheel, swallowed it in silence. Interact goes up for
                    // a frame, once per pickup, so a refused one is not pressed again every frame.
                    if (
                        pending
                        && !hand.Gapped
                        && InteractEdge.Held
                        && interaction != null
                        && !interaction.readyToInteract
                        && !heldInteraction
                    )
                    {
                        hand.Gapped = true;
                        interactGap = true;
                    }
                    interactDown = hand.Injected = true;
                    // The pickup still waiting for the game is the interact's target, not the other hand's line or
                    // lid (left came first and kept it). Never over a running hold interaction, which that would end.
                    if (pending && !heldInteraction)
                        GrabTarget = hand.Target;
                    // A line a hand already took stops being interactible (RopeSegment.cs:49-56, JungleVine.cs:96-108), so
                    // the other hand's next line is the target.
                    else if (GrabTarget == null || !GrabTarget.IsInteractible(c))
                        GrabTarget = hand.Target;
                    break;
                case GripPressAction.Interact:
                    if (
                        Time.unscaledTime < hand.InteractAt
                        || holdLetGo
                        // Refused, so the game is still ready: held on, its interact would carry the friend looked at.
                        || (InteractReady && LeavesPickToHead(hand, c))
                    )
                        break;
                    interactDown = hand.Injected = true;
                    GripInteractActive = true;
                    break;
            }
        }
        if (Physical.GestureRequests.TryInteract(out var gestureTarget))
        {
            // An active cook or light gesture wins over a grip's target: it is what the held item is touching.
            interactDown = true;
            GrabTarget = gestureTarget;
        }
        // A grab that started while a fallback fist held interact: up for this frame, so the game takes the press.
        if (interactGap)
        {
            interactGap = false;
            if (InteractEdge.Held)
                interactDown = false;
        }
        InteractEdge.Update(interactDown, dt);
        input.interactWasPressed |= InteractEdge.Pressed;
        input.interactIsPressed |= InteractEdge.Held;
        input.interactWasReleased |= InteractEdge.Released;

        // Use: the holding hand's trigger (right when empty-handed) is primary, the other trigger secondary.
        bool holding = Holding(c, out _);
        var primaryHand = UseHandLeft(c, secondary: false) ? LeftHand : RightHand;
        // A hand on the wall, rope, vine or handle squeezes its trigger with the grip: no use, so a climbing fist never
        // sets a piton or runs the held item (UseTrigger). A deliberate press held on a wall grip sets a piton at that
        // hand (Tools.HandPiton); with an item held and no pitons, it says the other hand runs the item. A full fist's
        // trigger, squeezed with its grip, is no use either: a fist closed on a pickup started using the item it took
        // (issue #48: an Apple started eating a frame after it landed).
        foreach (var hand in Hands)
        {
            hand.Use.Update(
                hand.Trigger.Held,
                OnClimb(hand),
                hand == primaryHand,
                // The settle and the piton hold time the player's hand in real seconds, as the fist window does.
                Time.unscaledDeltaTime,
                UseTrigger.InFist(hand.Grip.Held, Time.unscaledTime - hand.GripAt)
            );
            // A pull lost to the fist window on an item this hand already held when it closed (a regrip, not a
            // pickup) gets a light tick, so a deliberate squeeze is not lost in silence; a fist on a pickup stays
            // quiet (#48).
            if (
                hand.Use.FistPress
                && hand.GripOnItem
                && holding
                && hand == primaryHand
                && !Physical.ItemGestures.TriggerRefused(c.data.currentItem)
            )
                Affordance.Cancel(hand.Left);
            // The empty trigger climbs nothing (#78, below): reaching for a hold, the hold says the grip climbs.
            if (
                hand.Use.Pressed
                && !holding
                && hand == primaryHand
                && Climb.ClimbHover.Shown(hand.Left)
                && rig.Hand(hand.Left) != null
            )
            {
                var ring = Climb.ClimbHover.Position(hand.Left);
                Affordance.Inform(
                    hand.Left,
                    ring,
                    DenyReason.Coach,
                    DenyHint.At(ring),
                    HintText.ClimbWithGrip
                );
            }
            if (hand.Use.ClimbPress && holding && c.data.climbingSpikeCount <= 0)
                Affordance.DenyAtHand(
                    hand.Left,
                    DenyReason.HandsFull,
                    DenyHint.OtherHand(hand.Left)
                );
        }
        Tools.HandPiton.Update(
            c,
            rig,
            LeftHand.Use,
            OnClimb(LeftHand),
            RightHand.Use,
            OnClimb(RightHand)
        );
        // A lethal or warping item takes its gesture, not a bare trigger (interact.items owns the route). An empty
        // hand's primary is no use: vanilla turns it into the head-aimed wall climb (sincePressClimb, Character.cs:1239;
        // CharacterClimbing.cs:582), and in VR climbing is by grip, the trigger kept for the piton (decision #31, #78).
        bool primaryDown =
            holding
            && primaryHand.Use.Down
            && !Physical.ItemGestures.TriggerRefused(c.data.currentItem);
        bool secondaryDown = Other(primaryHand).Use.Down;

        bool atMouth = false;
        var mouthHand = rig.Hand(primaryHand.Left);
        if (
            cfg.EatAtMouth
            && holding
            && Physical.ItemGestures.AtMouth(c.data.currentItem)
            && VRInput.HeadTracked
            && rig.Head != null
            && mouthHand != null
        )
        {
            // The item carried by the tracked grip, not the physics item: the eye sits inside the holder's own head
            // collider (a 0.38 m sphere on the Character layer, which held items collide with), so the physics item
            // never gets near the mouth. The food itself, not the fist: the game's food is big (an apple 0.42 m
            // across, its middle 0.26 m from the grip), so the fist at the mouth held it beside the cheek. A drink by its
            // opening only: by its nearest point a long bottle drank with its base at the cheek.
            // Your own mouth and reach, in real metres around the eyes (Camera.WorldScale).
            var head = rig.Head.position;
            var mouth = RealScale.World(
                MouthGesture.MouthPoint(head.N(), rig.Head.rotation.N(), Mouth.MouthOffset).U(),
                head
            );
            // Food carried past the mouth does not eat: the hand has to stop there, and a slot or pack that answers for
            // it wins (an apple is big enough to reach the mouth from the shoulder slot), #147. Dwells are the
            // player's, in real seconds. The hand has to be at the mouth too: big food reached it from the chest (#229).
            // Food too big for that rule goes by its edge nearest the mouth instead (#258).
            float realDt = Time.unscaledDeltaTime;
            var use = Physical.ItemGestures.UseOf(c.data.currentItem);
            var rest = Physical.HeldGestures.RestPoint(primaryHand.Left);
            float handEyes = Physical.HeldGestures.EatHandToEyes(
                rig,
                mouthHand,
                primaryHand.Left,
                c.data.currentItem,
                mouth
            );
            bool underWay = MouthUse.Active;
            bool putAway = Inventory.BodyInventory.Instance.TakesHeld(
                c,
                primaryHand.Left,
                starting: !underWay
            );
            var nearest = Physical.ItemGestures.MouthContact(
                c.data.currentItem,
                mouthHand,
                primaryHand.Left,
                mouth
            );
            bool contact = Mouth.Update(
                head.N(),
                rig.Head.rotation.N(),
                RealScale.Real(nearest, head).N(),
                realDt
            );
            // Food on its way to a friend's mouth passes your own (#359).
            atMouth = MouthUse.Update(
                rest,
                contact
                    && HeadUseReach.HandReaches(use, handEyes, underWay)
                    && HeadUseReach.ForYourself(
                        use,
                        RealScale.Real(Vector3.Distance(nearest, mouth)),
                        Social.SocialHands.Instance.OffersFood,
                        underWay
                    ),
                putAway,
                realDt
            );
            // At the mouth from a resting hand just out of reach: nothing starts, so say the hand has to come up.
            if (MouthNudge.Update(rest, contact && !putAway, use, handEyes, underWay, realDt))
                Physical.HeldGestures.NudgeHand(rig, mouthHand, primaryHand.Left);
        }
        else
        {
            Mouth.Reset();
            MouthUse.Reset();
            MouthNudge.Reset();
        }
        // Arriving at the mouth makes a press here, which gets the one success tick (or the refusal) below.
        PrimaryDown = primaryDown;
        PrimaryAtMouth = atMouth;
        PrimaryEdge.Update(primaryDown || atMouth || Physical.GestureRequests.PrimaryHeld, dt);
        SecondaryEdge.Update(secondaryDown, dt);
        if (PrimaryEdge.Pressed && holding)
        {
            var held = c.data.currentItem;
            bool handsOk = ItemHoldTable.CanUse(
                Hold.Profile.Handedness,
                SecondHand,
                cfg.RequireTwoHands
            );
            // A press the game will not act on gets the denied cue instead of the success tick (a two-handed item
            // held in one hand is denied below).
            if (!Affordance.Enabled)
                Haptics.Play(primaryHand.Left, HapticVocabulary.Tick);
            // Pitons are used through UpdateClimbingSpikeUse (CharacterItems.cs:981), which never reads
            // CanUsePrimary; SpikeCue reports their refusals.
            else if (
                handsOk
                && !held.CanUsePrimary()
                && !held.TryGetComponent<ClimbingSpikeComponent>(out _)
            )
                UseDenial.Deny(c, held, primaryHand.Left);
            // The spool's own tie-off refused: at the hand, so the held spool turns red while the press is held.
            else if (handsOk && UseDenial.SpoolRefused(c, held, out var hint))
                Affordance.DenyAtHand(primaryHand.Left, DenyReason.NoWall, hint);
            // A use that would petrify you to 100 is refused by ItemGestures.BeforeUsing with its cue, not ticked (#223).
            else if (
                handsOk
                && !(
                    Physical.ItemGestures.WouldPetrify
                    && ReferenceEquals(held, Physical.ItemGestures.Held)
                )
            )
                Haptics.Play(primaryHand.Left, HapticVocabulary.Tick);
        }

        if (
            holding
            && !ItemHoldTable.CanUse(Hold.Profile.Handedness, SecondHand, cfg.RequireTwoHands)
        )
        {
            // Two-handed item held in one hand: carry only. Cancel a use that was in progress.
            bool wasUsing =
                input.usePrimaryIsPressed
                || input.useSecondaryIsPressed
                || PrimaryEdge.Held
                || SecondaryEdge.Held;
            input.usePrimaryWasPressed = input.usePrimaryIsPressed = false;
            input.useSecondaryWasPressed = input.useSecondaryIsPressed = false;
            input.usePrimaryWasReleased = input.useSecondaryWasReleased = !useBlocked && wasUsing;
            useBlocked = true;
            // A buzz on this hand and a tick on the free one; SecondGripCue then shows where the free hand goes.
            if (PrimaryEdge.Pressed || SecondaryEdge.Pressed)
            {
                twoHandsAskedAt = Time.unscaledTime;
                Affordance.DenyAtHand(LocalHold.ItemInLeftHand, DenyReason.NeedsTwoHands);
            }
        }
        else
        {
            useBlocked = false;
            input.usePrimaryWasPressed |= PrimaryEdge.Pressed;
            input.usePrimaryIsPressed |= PrimaryEdge.Held;
            input.usePrimaryWasReleased |= PrimaryEdge.Released;
            input.useSecondaryWasPressed |= SecondaryEdge.Pressed;
            input.useSecondaryIsPressed |= SecondaryEdge.Held;
            input.useSecondaryWasReleased |= SecondaryEdge.Released;
        }
        // Only the self-test's scripted hand steps, not its idle rest pose, so the trace budget lasts until the eat step.
        if (VRInput.TestOverride is { } scripted && scripted != Sandbox.SelfTestRunner.IdleHands)
            TraceEat(c, input, rig, cfg, holding, mouthHand, atMouth, primaryDown);

        // Drop: button fallback with the game's hold-to-charge, or a one-frame press+release from a hand release.
        DropEdge.Update(cfg.DropButtonDown(), dt);
        if (DropEdge.Pressed)
            CueIgnoredDrop(c, rig, cfg);
        input.dropWasPressed |= DropEdge.Pressed;
        input.dropIsPressed |= DropEdge.Held;
        input.dropWasReleased |= DropEdge.Released;
        if (dropPending)
        {
            dropPending = false;
            input.dropWasPressed = true;
            input.dropWasReleased = true;
            input.dropIsPressed = false;
        }

        // Climbing: arm pulls become the game's climb stick input; a released trigger must not end a grip climb.
        if (physicalClimb)
        {
            input.movementInput = Vector2.ClampMagnitude(input.movementInput + climbInput, 1f);
            input.usePrimaryWasReleased = false;
        }
        // Rope and vine: arm pulls along the line become the game's rope or vine climb stick.
        input.movementInput = Vector2.ClampMagnitude(
            input.movementInput + Climb.ClimbHands.StickInput,
            1f
        );

        // Top-out: walk toward the ledge while a grip stays closed, as a held stick would, until the hip is past
        // the lip, over the top and on the ground, drops MantleWalk.Drop under its highest, or the deadline
        // (MantleWalk.End; isGrounded from CharacterMovement.cs:722). The game lifts the body only while a part
        // touches the top (CharacterMovement.cs:711 Stand, :942 OnCollision), so stopping sooner stalls on the
        // lip and walking on overshoots (#192).
        if (mantleUntil >= 0f)
            StepMantle(c, input, now);

        // Lunge: one frame of the game's sprint press with the throw direction, read by its climb jump
        // (CharacterClimbing.cs:124-130, RPCA_ClimbJump at :248).
        if (lungePending)
        {
            lungePending = false;
            if (c.data.isClimbing)
            {
                input.sprintWasPressed = true;
                input.sprintIsPressed = true;
                input.movementInput = lungeInput;
            }
        }
    }
}
