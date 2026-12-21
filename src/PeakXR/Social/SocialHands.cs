using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Social;

/// <summary>
/// Two-body interactions of the local VR player, driven by hand proximity instead of head aim. A grip on a
/// friend, a thorn, a tick or a worn pack selects that target for the game's own interaction (the
/// <c>Interaction.DoInteractableRaycasts</c> result) and holds the game's interact or reach input, so carrying,
/// dropping, eating, thorn removal, pack opening and helping up all run through vanilla code and RPCs; vanilla
/// peers see the normal result. Feeding holds the game's use-on-friend while a feedable item stays at a friend's
/// mouth. In kick mode a two-palm shove taps the game's reach (its kick). A grip the game would ignore is refused
/// with a cue (<see cref="SocialIntent"/>). Grips arrive through <see cref="IGripExtension"/> from
/// <c>interact.physical</c>.
/// </summary>
internal sealed class SocialHands : IGripExtension
{
    public static readonly SocialHands Instance = new();

    /// <summary>How near (m) the held item's nearest point must come to a friend's head to feed them.</summary>
    internal const float FeedRadius = HandOver.PlaceRadius;

    /// <summary>A friend already in the feed zone stays in it out to this (m): a squeeze meant to be outside the zone
    /// must be past this, not only past <see cref="FeedRadius"/>.</summary>
    internal const float FeedExitRadius = 0.3f;

    /// <summary>How near a thorn, tick or stuck item must be, as a share of the reach for a body.</summary>
    private const float SmallShare = 0.5f;

    /// <summary>How far (m) the hand pulls away from a gripped thorn before the game's removal hold starts.</summary>
    private const float PluckPull = 0.08f;

    /// <summary>How long (s) a shove holds the reach button, so the game's FixedUpdate sees it (Character.cs:1243).</summary>
    private const float ShoveTap = 0.1f;

    /// <summary>How near (m) an open hand must be to a helpable friend's hand for the "grab here" ring.</summary>
    private const float GlowRadius = 0.45f;

    private readonly SocialKind[] kinds = new SocialKind[2];
    private readonly FreshReset palJump = new();
    private readonly IInteractible[] targets = new IInteractible[2];
    private readonly Character[] characters = new Character[2];
    private readonly ButtonEdge interactEdge = new();
    private readonly ButtonEdge secondaryEdge = new();
    private readonly StruggleGesture struggle = new();
    private readonly ShoveGesture shove = new();

    private Character feedCandidate;
    private bool wasSticky;

    /// <summary>The game calls Grasp every physics step while a hold lasts: one thump per hold, re-armed after 0.5 s
    /// without one.</summary>
    private readonly OnsetGate graspOnset = new(0.5f);
    private readonly float[] carryAlone = new float[2];
    private readonly float[] pluckFrom = new float[2];
    private readonly bool[] plucking = new bool[2];
    private readonly bool[] grasped = new bool[2];
    private readonly bool[] gripDown = new bool[2];
    private readonly GiveUpHold giveUp = new();
    private bool givingUp;

    /// <summary>The "open your hands" refusal for fists closed at pass-out was shown (once per pass-out).</summary>
    private bool toldOpen;

    /// <summary>The "pull both triggers" hint was shown on that hand during this grips-only hold (#437).</summary>
    private readonly bool[] toldTriggers = new bool[2];

    /// <summary>Real seconds since the body fully passed out, for the one-shot view log (#437).</summary>
    private float passedOutFor;

    /// <summary>The passed-out view was logged (once per pass-out).</summary>
    private bool loggedPassOut;
    private float shoveHold;
    private bool vanillaInteract;
    private bool vanillaInteractPressed;

    /// <summary>Interactible chosen by a hand this frame, handed to the game's interaction raycast.</summary>
    public IInteractible RaycastTarget { get; private set; }

    /// <summary>The friend a held item is being fed to; relaxes the face-each-other check.</summary>
    public CharacterInteractible FeedTarget { get; private set; }

    /// <summary>The item has been held at <see cref="FeedTarget"/> for the dwell time: the player means to feed.</summary>
    public bool FeedReady { get; private set; }

    /// <summary>Lifts the local VR player started (RPCA_StartCarry run for them), for the MP test: a lift and drop
    /// within one frame never shows in <c>carriedPlayer</c>.</summary>
    public static int CarryStarts;

    /// <summary>This hand's grip is on a passed-out friend to lift them (<see cref="GripToggle"/> latches it).</summary>
    public bool CarryGrip(bool left) => kinds[left ? 0 : 1] == SocialKind.Carry;

    private static bool Ready(Character c) =>
        VRSession.Active && SocialConfig.Instance.HandInteract && c == Character.localCharacter;

    // ------------------------------------------------------------------ grip hooks

    // A hand whose laser is on a backpack wheel slice grips for that slice (Inventory.PackPanel, registered after this).
    public bool ClaimPress(in GripHookContext ctx) =>
        Ready(ctx.Character)
        && !ctx.ThisHandHolds
        && !Inventory.PackPanel.Instance.OnRow(ctx.Left)
        && Find(
            ctx.Character,
            ctx.HandPosition,
            new PackYield(ctx),
            out _,
            out _,
            out _,
            out var refusal,
            out _
        )
        // A friend who needs nothing keeps no hand from an item: food at their feet could not be picked up (b66).
        && !(ctx.TargetAtHand && refusal == DenyReason.NotInTrouble);

    public void BeginPress(in GripHookContext ctx)
    {
        int h = ctx.Left ? 0 : 1;
        if (
            !Find(
                ctx.Character,
                ctx.HandPosition,
                new PackYield(ctx),
                out var kind,
                out var target,
                out var who,
                out var refusal,
                out var at
            )
        )
            return;
        grasped[h] = false;
        lookCued[h] = false;
        lookOff[h] = 0f;
        if (refusal != DenyReason.None)
        {
            // The grip stays owned (nothing falls through to a grab or the head's interact) and says why; HandsFull
            // points at the free hand. A friend's body is never tinted (D10).
            Affordance.Deny(
                ctx.Left,
                at,
                refusal,
                refusal == DenyReason.HandsFull ? DenyHint.OtherHand(ctx.Left) : default
            );
            return;
        }
        kinds[h] = kind;
        targets[h] = target;
        characters[h] = who;
        if (target is Item or Bugfix)
            PhysicalInteraction.ExpectItemIn(ctx.Left);
        plucking[h] = target is ThornOnMe && SocialConfig.Instance.PullToPluck;
        if (plucking[h])
            pluckFrom[h] = Vector3.Distance(HandAt(ctx.Left, ctx.HandPosition), at);
        Affordance.Contact(ctx.Left);
    }

    public bool EndPress(in GripHookContext ctx)
    {
        int h = ctx.Left ? 0 : 1;
        // A reach the game never caught on (no GUIManager.Grasp) was called off.
        if (kinds[h] == SocialKind.Reach && !grasped[h])
            Affordance.Cancel(ctx.Left);
        if (kinds[h] == SocialKind.Reach)
        {
            var who = characters[h];
            string from =
                who != null && who.refs.view != null
                    ? System.FormattableString.Invariant($"player {who.refs.view.OwnerActorNr}")
                    : "the friend";
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[interact.social] t{Time.unscaledTime:0.00} reach-out {(h == 0 ? "L" : "R")} let go by the grip from {from} (caught {grasped[h]})"
                )
            );
        }
        Clear(h);
        return true;
    }

    public bool TryHeldRelease(in GripHookContext ctx) => false;

    /// <summary>VR stopped: drop both hands' grips and targets, so a grip held then never resumes with VR.</summary>
    public void Reset()
    {
        RaycastTarget = null;
        FeedTarget = null;
        FeedReady = false;
        Clear(0);
        Clear(1);
        spotIntent[0].Reset();
        spotIntent[1].Reset();
        ResetReachOut();
        glowed[0] = glowed[1] = false;
    }

    private void Clear(int h)
    {
        kinds[h] = SocialKind.None;
        targets[h] = null;
        characters[h] = null;
        plucking[h] = false;
    }

    /// <summary>
    /// What a hand at <paramref name="pos"/> (world) can act on, nearest small targets first: thorns and arrows on
    /// anyone (CharacterAfflictions.physicalThorns, CharacterAfflictions.cs:162), ticks (Bugfix.AllAttachedBugs,
    /// Bugfix.cs:31), items stuck to a body (StickyItemComponent.ALL_STUCK_ITEMS, StickyItemComponent.cs:8), then
    /// another character's worn pack (from behind) or body (<see cref="SocialIntent.Body"/>). True claims the grip;
    /// with <paramref name="refusal"/> set it only says why nothing happens, at <paramref name="at"/>.
    /// </summary>
    private static bool Find(
        Character c,
        Vector3 pos,
        PackYield yield,
        out SocialKind kind,
        out IInteractible target,
        out Character who,
        out DenyReason refusal,
        out Vector3 at
    )
    {
        kind = SocialKind.None;
        target = null;
        who = null;
        refusal = DenyReason.None;
        at = pos;
        float reach = SocialConfig.Instance.Reach;
        float small = reach * SmallShare;
        target = FindSmall(c, pos, small, out who);
        if (target != null)
        {
            at = target.Center();
            // ThornOnMe.IsInteractible (ThornOnMe.cs:123) refuses while stuck; its aim-angle part follows the hand
            // (SocialPatches.HandPick).
            if (target is ThornOnMe && c.IsStuck())
            {
                refusal = DenyReason.Stuck;
                target = null;
                return true;
            }
            kind = SocialKind.Interact;
            return true;
        }

        // A worn pack sits behind the back, often farther than the reach from any body part (MP run 7: a grip on the
        // host's pack fell through to the head's interact), so packs are found on their own, measured to the pack as
        // drawn (#411). The body goes first where it answers the grip and the hand is nearer a bone, and rock under a
        // climbing or falling hand.
        var pack = NearestPack(c, pos, reach, yield, out var wearer);
        var other = NearestBody(c, pos, reach, out var part);
        float toBody =
            other != null ? Vector3.Distance(pos, part.transform.position) : float.MaxValue;
        var bodyKind = SocialKind.None;
        var bodyRefusal = DenyReason.None;
        bool bodyRead = false;
        if (pack != null)
        {
            var middle = PackMiddle(pack);
            float toMiddle = Vector3.Distance(pos, middle);
            // The body's answer matters only nearer than the pack's middle (WornPackPick.BodyFirst).
            if (other != null && toBody < toMiddle)
            {
                bodyKind = BodyKind(c, pos, other, part, out bodyRefusal);
                bodyRead = true;
            }
            if (
                !RockFirst(c, pos)
                && !WornPackPick.BodyFirst(
                    WornPackPick.BodyAnswers(bodyKind, bodyRefusal),
                    toBody,
                    toMiddle
                )
            )
            {
                who = wearer;
                at = middle;
                // The game's own gate on the hold (IsInteractible, BackpackOnBackVisuals.cs:99-104, looking from the head
                // at the pack's middle, SocialPatches.PackPick): a pick it would refuse says so instead of a silent grip.
                if (!PackDrop.FromBehind(c.Head.N(), middle.N(), pack.transform.forward.N()))
                {
                    refusal = DenyReason.WrongAngle;
                    return true;
                }
                // A worn rocket already lit or flying: the hold would end in a light the game ignores
                // (CharacterBackpackHandler.RPCA_Light, :209-212).
                var movement = wearer.refs.movement;
                if (
                    pack.backpackType == BackpackSlot.BackpackType.Rocketpack
                    && movement != null
                    && (movement.rocketLit || movement.rocketActive)
                )
                {
                    refusal = DenyReason.UsedUp;
                    return true;
                }
                kind = SocialKind.Interact;
                target = pack;
                return true;
            }
        }

        if (other == null)
            return Skeleton(c, pos, small, ref refusal, ref at);
        if (!bodyRead)
            bodyKind = BodyKind(c, pos, other, part, out bodyRefusal);
        who = other;
        at = part.transform.position;
        kind = bodyKind;
        refusal = bodyRefusal;
        if (kind is SocialKind.Interact or SocialKind.Carry)
            target = other.refs.interactible;
        return kind != SocialKind.None || refusal != DenyReason.None;
    }

    /// <summary>What the hand reaches for besides a friend's pack (Core <see cref="WornPackPick.Yields"/>): your own
    /// belt or shoulder slot (BodyInventory, which claims after this) and a grab target at the hand.</summary>
    private readonly struct PackYield(in GripHookContext ctx)
    {
        public readonly bool OwnSlot = Inventory.BodyInventory.Instance.HandInSlot(ctx.Left);
        public readonly bool TargetAtHand = ctx.TargetAtHand;
    }

    /// <summary>A climbing hand on rock grips the wall, not a friend's pack beside it, as it would not their body
    /// (<see cref="SocialIntent.Body"/>, HandOnWall), and so does a falling one (the wall catch): the pack's pick wraps
    /// the whole pack and the reach past it.</summary>
    private static bool RockFirst(Character c, Vector3 pos)
    {
        var cd = c.data;
        return (cd.isClimbing || cd.isRopeClimbing || cd.isVineClimbing || !cd.isGrounded)
            && Physics.CheckSphere(
                pos,
                InteractConfig.Instance.ClimbRadius,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            );
    }

    /// <summary>What a grip at <paramref name="pos"/> on <paramref name="other"/>'s <paramref name="part"/> does
    /// (<see cref="SocialIntent.Body"/>), or why it does nothing.</summary>
    private static SocialKind BodyKind(
        Character c,
        Vector3 pos,
        Character other,
        Bodypart part,
        out DenyReason refusal
    )
    {
        var od = other.data;
        var cd = c.data;
        bool climbing = cd.isClimbing || cd.isRopeClimbing || cd.isVineClimbing;
        bool handOrArm =
            part.partType
            is BodypartType.Hand_L
                or BodypartType.Hand_R
                or BodypartType.Arm_L
                or BodypartType.Arm_R
                or BodypartType.Elbow_L
                or BodypartType.Elbow_R;
        var facts = new SocialFacts
        {
            KickMode = KickMode,
            HoldingItem = cd.currentItem != null,
            Climbing = climbing,
            // Grip edges, and per frame only while the reach-out offers a friend (PhysicalInteraction.HandBusy's
            // preview), so one sphere check is fine: a grip by rock is meant for the wall.
            HandOnWall =
                (climbing || handOrArm)
                && Physics.CheckSphere(
                    pos,
                    InteractConfig.Instance.ClimbRadius,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                ),
            CarryingOther = cd.carriedPlayer != null && cd.carriedPlayer != other,
            IsBot = other.isBot || other.refs.interactible == null,
            OnHandOrArm = handOrArm,
            CarriedByMe = od.carrier == c,
            Cannibalizable = other.refs.customization.isCannibalizable,
            PassedOut = od.fullyPassedOut && !od.dead,
            CarriedByOther = od.carrier != null && od.carrier != c,
            // CharacterGrabbing.TargetCanBeHelped (CharacterGrabbing.cs:293).
            Helpable = CharacterGrabbing.TargetCanBeHelped(other, c),
        };
        return SocialIntent.Body(facts, out refusal);
    }

    /// <summary>The nearest thorn, tick or stuck item within <paramref name="radius"/> of a hand at
    /// <paramref name="pos"/> (world), on anyone, or only on <paramref name="c"/> with <paramref name="ownOnly"/>;
    /// <paramref name="who"/> wears it.</summary>
    private static IInteractible FindSmall(
        Character c,
        Vector3 pos,
        float radius,
        out Character who,
        bool ownOnly = false
    )
    {
        IInteractible target = null;
        who = null;
        float bestSq = radius * radius;
        var all = Character.AllCharacters;

        for (int i = 0; i < all.Count; i++)
        {
            var ch = all[i];
            if (ownOnly && ch != c)
                continue;
            if (ch == null || !ch.gameObject.activeInHierarchy || ch.refs.afflictions == null)
                continue;
            var thorns = ch.refs.afflictions.physicalThorns;
            if (thorns == null)
                continue;
            for (int t = 0; t < thorns.Count; t++)
            {
                var thorn = thorns[t];
                if (thorn == null || !thorn.stuckIn)
                    continue;
                float d = (thorn.transform.position - pos).sqrMagnitude;
                if (d < bestSq)
                {
                    bestSq = d;
                    target = thorn;
                    who = ch;
                }
            }
        }
        foreach (var bug in Bugfix.AllAttachedBugs)
        {
            if (bug.Key == null || bug.Value == null || (ownOnly && bug.Value != c))
                continue;
            float d = (bug.Key.transform.position - pos).sqrMagnitude;
            if (d < bestSq)
            {
                bestSq = d;
                target = bug.Key;
                who = bug.Value;
            }
        }
        var stuck = StickyItemComponent.ALL_STUCK_ITEMS;
        for (int i = 0; i < stuck.Count; i++)
        {
            var s = stuck[i];
            if (
                s == null
                || s.item == null
                || s.stuckToCharacter == null
                || (ownOnly && s.stuckToCharacter != c)
            )
                continue;
            // Distance first: IsInteractible is the costlier test and only the nearest candidate needs it.
            float d = (s.item.Center() - pos).sqrMagnitude;
            if (d >= bestSq || !s.item.IsInteractible(c))
                continue;
            bestSq = d;
            target = s.item;
            who = s.stuckToCharacter;
        }
        return target;
    }

    private readonly SlotIntent[] spotIntent = { new(), new() };
    private readonly SlotSample[] spotWas = new SlotSample[2];

    /// <summary>The nearest small thing on the player's own body last frame, which <see cref="spotWas"/> samples.</summary>
    private readonly IInteractible[] spotOf = new IInteractible[2];
    private int spotFrame = -10;

    /// <summary>
    /// Per frame and hand: whether a tracked, empty hand means the thorn, tick or stuck item it is at on the player's own
    /// body (<see cref="SlotIntent"/>, as for a body slot: it reached in, or its grip is closing). A hand that only hangs
    /// by one, or holds an item alone or with the other hand, holds no chest.
    /// </summary>
    private void UpdateSpot(Character c, int h, float dt)
    {
        bool left = h == 0;
        ref var state = ref VRInput.Hand(left);
        var rig = VRRig.Instance;
        var origin = rig != null ? rig.Origin : null;
        bool holds =
            c.data.currentItem != null && (LocalHold.TwoHand || LocalHold.ItemInLeftHand == left);
        var at = origin != null ? origin.TransformPoint(state.Position) : default;
        var target =
            origin != null && state.Tracked && !holds && kinds[h] == SocialKind.None
                ? FindSmall(c, at, float.PositiveInfinity, out _, ownOnly: true)
                : null;
        if (target == null)
        {
            spotOf[h] = null;
            spotIntent[h].Reset();
            return;
        }
        var centre = target.Center();
        var headRot = VRInput.HeadRotation.N();
        var now = new SlotSample(
            state.Position.N(),
            origin.InverseTransformPoint(centre).N(),
            HeadNeck.Point(VRInput.HeadPosition.N(), headRot, HeadNeck.Offset, 1f),
            UnityQuat.YawOnly(headRot)
        );
        float small = SocialConfig.Instance.Reach * SmallShare;
        spotIntent[h]
            .Update(
                (centre - at).sqrMagnitude < small * small && !OnArm(c, centre, left),
                ReferenceEquals(spotOf[h], target) && SlotIntent.ReachedIn(spotWas[h], now, dt),
                state.Grip
            );
        spotOf[h] = target;
        spotWas[h] = now;
    }

    /// <summary>
    /// This hand has hold of something small on the player's own body, or means to (<see cref="UpdateSpot"/>): the torso
    /// model holds the chest, as for a body slot. A hand reaching across to the other arm makes a line with the hand
    /// there that reads as a chest turned 60 degrees (Core <see cref="TorsoAxis"/>), so the spot swung off the hand as
    /// the grip closed and the pinch found nothing (#350).
    /// </summary>
    internal bool HoldsChest(Character c, bool left)
    {
        int h = left ? 0 : 1;
        if (!Ready(c) || Time.frameCount - spotFrame > 1)
            return false;
        return kinds[h] != SocialKind.None ? characters[h] == c : spotIntent[h].Holds;
    }

    /// <summary>A spot on this arm, by the nearest ragdoll part (CharacterRagdoll.partList): it goes with the hand, which
    /// cannot pinch it.</summary>
    internal static bool OnArm(Character c, Vector3 at, bool left)
    {
        Bodypart nearest = null;
        float bestSq = float.MaxValue;
        var parts = c.refs.ragdoll.partList;
        for (int i = 0; i < parts.Count; i++)
        {
            float sq =
                parts[i] != null ? (parts[i].transform.position - at).sqrMagnitude : float.MaxValue;
            if (sq < bestSq)
            {
                bestSq = sq;
                nearest = parts[i];
            }
        }
        if (nearest == null)
            return false;
        return left
            ? nearest.partType is BodypartType.Arm_L or BodypartType.Elbow_L or BodypartType.Hand_L
            : nearest.partType is BodypartType.Arm_R or BodypartType.Elbow_R or BodypartType.Hand_R;
    }

    private static readonly Collider[] Touching = new Collider[16];

    /// <summary>
    /// A dead friend's body is gone (inactive); what is left is their skeleton (Character.SpawnSkeletonOnDeath,
    /// Character.cs:806). A bare grip on it does nothing in the game: only a held Book of Bones with uses revives
    /// (Skelleton.IsInteractible, Skelleton.cs:58-63; interact.items handles the book). Refused as CantUse, a buzz only.
    /// </summary>
    private static bool Skeleton(
        Character c,
        Vector3 pos,
        float radius,
        ref DenyReason refusal,
        ref Vector3 at
    )
    {
        int n = Physics.OverlapSphereNonAlloc(
            pos,
            radius,
            Touching,
            ~0,
            QueryTriggerInteraction.Ignore
        );
        for (int i = 0; i < n; i++)
        {
            var skeleton = Touching[i].GetComponentInParent<Skelleton>();
            if (skeleton == null || skeleton.IsInteractible(c))
                continue;
            refusal = DenyReason.CantUse;
            at = skeleton.Center();
            return true;
        }
        return false;
    }

    /// <summary>
    /// The private <c>RunSettings.GetValue(string, bool)</c> (RunSettings.cs:346), which the public enum overload
    /// calls with <c>setting.ToString()</c> (RunSettings.cs:377-380). Calling it with a constant name skips that
    /// per-call enum string; null falls back to the public overload.
    /// </summary>
    internal static System.Func<string, bool, int> RunSettingValue;

    /// <summary>Run setting HelpingHand = 1 (CharacterGrabbing.isKickMode, CharacterGrabbing.cs:33).</summary>
    private static bool KickMode =>
        (
            RunSettingValue != null
                ? RunSettingValue(nameof(RunSettings.SETTINGTYPE.HelpingHand), false)
                : RunSettings.GetValue(RunSettings.SETTINGTYPE.HelpingHand)
        ) == 1;

    /// <summary>
    /// A pack shows on their back: one in the backpack slot, not in hand (CharacterBackpackHandler.LateUpdate,
    /// :68-72). <c>activeBackpackVisuals</c> (:37-57) answers the plain backpack's visuals even with the slot empty,
    /// and that component stays enabled (only its view is hidden), so it alone says nothing (MP run 13: a grip behind
    /// a host with no pack held an invisible pack, and a carry grip at their back went to it instead of the lift).
    /// </summary>
    internal static bool WearsPack(Character ch)
    {
        var items = ch.refs.items;
        return ch.player != null
            && ch.player.backpackSlot.backpackType != BackpackSlot.BackpackType.None
            && !(
                items != null
                && items.currentSelectedSlot.IsSome
                && items.currentSelectedSlot.Value == 3
            );
    }

    /// <summary>The pack another character wears (CharacterBackpackHandler.activeBackpackVisuals), shown on this
    /// client, whose drawn box is nearest a hand within its margin (Core <see cref="WornPackPick.Margin"/>, a rocket
    /// pack only touching) and behind that character along the pack's facing, the game's gate's axis (Core
    /// <see cref="WornPackPick.Picks"/>), unless the hand means
    /// something else there (<see cref="WornPackPick.Yields"/>).</summary>
    private static BackpackOnBackVisuals NearestPack(
        Character self,
        Vector3 pos,
        float reach,
        PackYield yield,
        out Character wearer
    )
    {
        BackpackOnBackVisuals best = null;
        wearer = null;
        float bestGap = float.MaxValue;
        var all = Character.AllCharacters;
        for (int i = 0; i < all.Count; i++)
        {
            var ch = all[i];
            if (
                ch == null
                || ch == self
                || !ch.gameObject.activeInHierarchy
                || ch.refs.backpackHandler == null
                || (ch.Center - pos).sqrMagnitude > 4f
                || !WearsPack(ch)
                // A passed-out wearer nobody carries: a grip at their back is the lift (the body's Carry), not their
                // pack, or one hand of a two-hand carry opened the pack and nothing lifted.
                || (ch.data.fullyPassedOut && !ch.data.dead && ch.data.carrier == null)
                // A friend you carry: a grip on them puts them down (CharacterInteractible.Interact :116-119).
                || ch.data.carrier == self
            )
                continue;
            var pack = ch.refs.backpackHandler.activeBackpackVisuals;
            // Shown only: hidden while drawn in a modded friend's hand (PackPeerView) or on an owned body.
            if (
                pack == null
                || !pack.isActiveAndEnabled
                || pack.view == null
                || !pack.view.activeSelf
            )
                continue;
            float gap = PackGap(pack, pos);
            float margin = WornPackPick.Margin(
                reach,
                pack.backpackType == BackpackSlot.BackpackType.Rocketpack
            );
            if (
                gap < bestGap
                && !WornPackPick.Yields(yield.OwnSlot, yield.TargetAtHand, gap)
                && WornPackPick.Picks(
                    gap,
                    margin,
                    pos.N(),
                    ch.Center.N(),
                    pack.transform.forward.N()
                )
            )
            {
                bestGap = gap;
                best = pack;
                wearer = ch;
            }
        }
        return best;
    }

    /// <summary>The body of <paramref name="pack"/> as drawn, in its own frame, straps left out (Core
    /// <see cref="WornPackPick.BodyBox"/>).</summary>
    private static void DrawnBox(
        BackpackOnBackVisuals pack,
        out System.Numerics.Vector3 min,
        out System.Numerics.Vector3 max
    ) =>
        WornPackPick.BodyBox(
            pack.backpackType switch
            {
                BackpackSlot.BackpackType.Fannypack => WornPackKind.Fannypack,
                BackpackSlot.BackpackType.Jetpack => WornPackKind.Jetpack,
                BackpackSlot.BackpackType.Rocketpack => WornPackKind.Rocketpack,
                _ => WornPackKind.Backpack,
            },
            out min,
            out max
        );

    /// <summary>World distance (m) from <paramref name="pos"/> to <paramref name="pack"/> as drawn; 0 inside it.</summary>
    internal static float PackGap(BackpackOnBackVisuals pack, Vector3 pos)
    {
        DrawnBox(pack, out var min, out var max);
        var t = pack.transform;
        return WornPackPick.Gap(
            pos.N(),
            t.position.N(),
            t.rotation.N(),
            t.lossyScale.N(),
            min,
            max
        );
    }

    /// <summary>The middle of <paramref name="pack"/> as drawn (world), where a hand or a laser aims at it; the game's
    /// own <c>Center()</c> is its pivot at the lower rear edge (BackpackOnBackVisuals.cs:128-131).</summary>
    internal static Vector3 PackMiddle(BackpackOnBackVisuals pack)
    {
        DrawnBox(pack, out var min, out var max);
        return pack.transform.TransformPoint(((min + max) * 0.5f).U());
    }

    /// <summary>The margin (m) a hand has past a worn pack's drawn box (Core <see cref="WornPackPick.Margin"/>).</summary>
    internal static float PackMargin => WornPackPick.Margin(SocialConfig.Instance.Reach);

    /// <summary>Another player character with a bodypart within <paramref name="radius"/> of a world point.</summary>
    private static Character NearestBody(
        Character self,
        Vector3 pos,
        float radius,
        out Bodypart bestPart
    )
    {
        Character best = null;
        bestPart = null;
        float bestSq = radius * radius;
        var all = Character.AllCharacters;
        for (int i = 0; i < all.Count; i++)
        {
            var ch = all[i];
            if (
                ch == null
                || ch == self
                || !ch.gameObject.activeInHierarchy
                || ch.refs.ragdoll == null
                || (ch.Center - pos).sqrMagnitude > 4f
            )
                continue;
            var parts = ch.refs.ragdoll.partList;
            for (int p = 0; p < parts.Count; p++)
            {
                var part = parts[p];
                if (part == null)
                    continue;
                float d = (part.transform.position - pos).sqrMagnitude;
                if (d < bestSq)
                {
                    bestSq = d;
                    best = ch;
                    bestPart = part;
                }
            }
        }
        return best;
    }

    // ------------------------------------------------------------------ per frame

    /// <summary>First <c>CharacterInput.Sample</c> postfix: remembers the game's own interact before any hand adds to it.</summary>
    public void CaptureVanilla(CharacterInput input)
    {
        vanillaInteract = input.interactIsPressed;
        vanillaInteractPressed = input.interactWasPressed;
    }

    /// <summary>Per-frame injection, after <c>interact.physical</c>'s grip edges. <paramref name="inputActive"/>: the game
    /// takes player input this frame (no menu or wheel), as interact.physical's glow reads it.</summary>
    public void Tick(Character c, CharacterInput input, float dt, bool inputActive)
    {
        RaycastTarget = null;
        FeedTarget = null;
        FeedReady = false;
        var cfg = SocialConfig.Instance;
        Validate(0);
        Validate(1);
        UpdatePluck(0);
        UpdatePluck(1);
        UpdateSpot(c, 0, dt);
        UpdateSpot(c, 1, dt);
        spotFrame = Time.frameCount;

        int activeHand = 0;
        IInteractible active = ActiveInteract(cfg, 0);
        if (active == null)
        {
            activeHand = 1;
            active = ActiveInteract(cfg, 1);
        }
        // The nudge's wait is the player's, in real seconds (Speedy Mode, GameUtils.cs:84), held while input is blocked.
        float nudgeDt = inputActive ? Time.unscaledDeltaTime : 0f;
        NudgeCarry(cfg, 0, nudgeDt);
        NudgeCarry(cfg, 1, nudgeDt);
        bool reaching =
            c.data.currentItem == null
            && (kinds[0] == SocialKind.Reach || kinds[1] == SocialKind.Reach);

        bool feeding = false;
        // Nobody is fed through an open menu or wheel: the hand-over starts over once input is back.
        if (active == null && cfg.FeedAtMouth && inputActive)
            feeding = UpdateFeed(c);
        else
            ResetFeed();

        RaycastTarget = active ?? FeedTarget;
        FeedReady = feeding;

        interactEdge.Update(active != null, dt);
        input.interactWasPressed |= interactEdge.Pressed;
        input.interactIsPressed |= interactEdge.Held;
        input.interactWasReleased |= interactEdge.Released;
        if (active != null)
            HoldProgress(activeHand == 0, active);
        else if (feeding && c.data.currentItem != null && c.data.currentItem.isUsingSecondary)
            Affordance.Progress(LocalHold.ItemInLeftHand, c.data.currentItem.progress);

        UpdateShove(c, cfg, dt);
        secondaryEdge.Update(reaching || feeding || shoveHold > 0f, dt);
        input.useSecondaryWasPressed |= secondaryEdge.Pressed;
        input.useSecondaryIsPressed |= secondaryEdge.Held;
        input.useSecondaryWasReleased |= secondaryEdge.Released;

        UpdateStruggle(c, input, cfg, dt);
        UpdateStickyCue(c);
        UpdateReachLook(c, 0, inputActive);
        UpdateReachLook(c, 1, inputActive);
        UpdateGlow(c, cfg);
        UpdateReachOut(c, cfg, dt, inputActive);
        UpdatePalJump(c, cfg);
    }

    /// <summary>Seconds a reaching hand may hold a friend with the look outside the game's cone before the cue: the
    /// head is usually still turning as the grip lands.</summary>
    private const float ReachLookDwell = 0.4f;

    private readonly bool[] lookCued = new bool[2];
    private readonly float[] lookOff = new float[2];

    /// <summary>
    /// A hand holds a friend for the reach, but the look is past the game's cone (<see cref="SocialIntent.ReachSees"/>,
    /// CharacterGrabbing.cs:252-253): every client tests the synced look, so nobody is pulled up. Instead of a silent
    /// grip: WrongAngle at the hand once per grip, with a would-work ring on the friend to look at. Nothing once the
    /// look comes round or the game catches them (GUIManager.Grasp). Local only.
    /// </summary>
    private void UpdateReachLook(Character c, int h, bool active)
    {
        var who = characters[h];
        if (kinds[h] != SocialKind.Reach || grasped[h] || lookCued[h] || who == null)
            return;
        // The player's look, in real seconds (Speedy Mode, GameUtils.cs:84), so it waits out a blocked input (a solo
        // pause stops scaled time only).
        if (
            // A friend who needs no help now is not a look to correct (the reach holds, #451).
            !active
            || !CharacterGrabbing.TargetCanBeHelped(who, c)
            || SocialIntent.ReachSees(c.data.lookDirection.N(), (who.Center - c.Center).N())
        )
        {
            lookOff[h] = 0f;
            return;
        }
        lookOff[h] += Time.unscaledDeltaTime;
        if (lookOff[h] < ReachLookDwell)
            return;
        lookCued[h] = true;
        var rig = VRRig.Instance;
        var hand = rig != null ? rig.Hand(h == 0) : null;
        Affordance.Deny(
            h == 0,
            hand != null ? hand.position : who.Center,
            DenyReason.WrongAngle,
            DenyHint.At(who.Center)
        );
    }

    /// <summary>
    /// "Grab here": an open, empty hand within <see cref="GlowRadius"/> of the hand of a friend the game would let you
    /// pull up (CharacterGrabbing.TargetCanBeHelped, :293) gets a teal ring on that friend's hand. A hint, so only with
    /// <c>UI.ActionHints</c>; never in kick mode, where a grip does not reach.
    /// </summary>
    private void UpdateGlow(Character c, SocialConfig cfg)
    {
        glowed[0] = glowed[1] = false;
        var rig = VRRig.Instance;
        var cd = c.data;
        if (
            !Affordance.Hints
            || !cfg.HandInteract
            || rig == null
            || cd.currentItem != null
            || cd.isClimbing
            || cd.isRopeClimbing
            || cd.isVineClimbing
        )
            return;
        var all = Character.AllCharacters;
        for (int h = 0; h < 2; h++)
        {
            var hand = rig.Hand(h == 0);
            if (kinds[h] != SocialKind.None || hand == null)
                continue;
            float bestSq = GlowRadius * GlowRadius;
            Vector3 best = default;
            bool found = false;
            for (int i = 0; i < all.Count; i++)
            {
                var ch = all[i];
                if (
                    ch == null
                    || ch == c
                    || ch.refs.ragdoll == null
                    || !ch.gameObject.activeInHierarchy
                    || (ch.Center - hand.position).sqrMagnitude > 4f
                    || !CharacterGrabbing.TargetCanBeHelped(ch, c)
                )
                    continue;
                found |= Closer(ch, BodypartType.Hand_L, hand.position, ref bestSq, ref best);
                found |= Closer(ch, BodypartType.Hand_R, hand.position, ref bestSq, ref best);
            }
            if (found && !KickMode)
            {
                Affordance.Mark(h == 0, best, DenyHint.At(best));
                glowed[h] = true;
            }
        }
    }

    // ------------------------------------------------------------------ reach out (#70)

    /// <summary>interact.social's reach-out claim, registered after every other grip extension
    /// (<see cref="GripHooks.Register"/> with <c>last</c>): a body slot or anything else at the hand comes first.</summary>
    internal static readonly IGripExtension ReachOutExtension = new ReachOutGrip();

    private readonly ReachOutTracker[] reachPick = { new(), new() };

    /// <summary>One per hand: a learner fed by alternating hands would restart its span every frame.</summary>
    private readonly ReachLearner[] reachArm = { new(), new() };
    private readonly DenyReason[] reachOutWhy = new DenyReason[2];
    private readonly bool[] reachMiss = new bool[2];
    private readonly Vector3[] reachMissAt = new Vector3[2];
    private readonly Vector3[] reachShoulder = new Vector3[2];
    private readonly Character[] reachOutChar = new Character[2];
    private readonly bool[] glowed = new bool[2];
    private readonly bool[] shown = new bool[2];
    private readonly bool[] reachOutGrip = new bool[2];

    // #451 diagnostics, per hand: last frame's grip, the logged armed friend (grace included), ArmedNow last frame,
    // "something nearer took the grip" last frame, the last time the grip was open, the frame BeginReachOut wrote a line,
    // and the cause captured on the frame ArmedNow dropped (null: the press itself took it).
    private readonly bool[] reachGripWas = new bool[2];
    private readonly int[] reachArmedId = { -1, -1 };
    private readonly bool[] reachArmedNowWas = new bool[2];
    private readonly bool[] reachBusy = new bool[2];
    private readonly float[] reachOpenAt = new float[2];
    private readonly int[] reachNoteFrame = { -1, -1 };
    private readonly float[] reachLostAt = new float[2];
    private readonly float[] reachLostStretch = new float[2];
    private readonly string[] reachLostWhy = new string[2];

    /// <summary>The pick armed but its tick has not played: arming under a refusal ticks once it clears.</summary>
    private readonly bool[] tickDue = new bool[2];

    /// <summary>On a wall, rope, vine or hanging from a handle: the reach-out is off (the touch path still works).</summary>
    private static bool Climbing(Character c) =>
        c.data.isClimbing
        || c.data.isRopeClimbing
        || c.data.isVineClimbing
        || c.data.currentClimbHandle != null;

    /// <summary>The friend this hand's reach-out has armed, or else picked; null none.</summary>
    internal Character ReachOutFriend(bool left) => reachOutChar[left ? 0 : 1];

    /// <summary>This arm is stretched at a friend, ready to reach: the grip is meant for them, not for what it passes.</summary>
    internal bool ReachOutArmed(bool left) =>
        SocialConfig.Instance.ReachOut && !KickMode && reachPick[left ? 0 : 1].ArmedFriend >= 0;

    /// <summary><see cref="ReachOutArmed"/> without the lost pick's grace: the ring shows and a grip reaches (#79).</summary>
    internal bool ReachOutArmedNow(bool left) =>
        SocialConfig.Instance.ReachOut && !KickMode && reachPick[left ? 0 : 1].ArmedNow;

    /// <summary>Why the game's reach would not catch <see cref="ReachOutFriend"/>, or None.</summary>
    internal DenyReason ReachOutWhy(bool left) => reachOutWhy[left ? 0 : 1];

    /// <summary>This hand, open, points at a friend in trouble (within the hold cone) but its reach-out is not
    /// armed: not out far enough, not on them, or not open for the dwell. A grip that nothing takes then says so
    /// (PhysicalInteraction.OnGripPress, #451). <paramref name="at"/> is that friend's nearest part (world).</summary>
    internal bool ReachOutMiss(bool left, out Vector3 at)
    {
        int h = left ? 0 : 1;
        at = reachMissAt[h];
        return reachMiss[h];
    }

    /// <summary>The reach-out drew a ring or a refusal on this hand on its last tick.</summary>
    internal bool ReachOutShown(bool left) => shown[left ? 0 : 1];

    /// <summary>The estimated shoulder the arm line starts from (tracking space).</summary>
    internal Vector3 ReachOutShoulder(bool left) => reachShoulder[left ? 0 : 1];

    /// <summary>The arm length the stretch is judged by (m, tracking space).</summary>
    internal float ReachOutArm => ReachOut.Arm(Mathf.Max(reachArm[0].Reach, reachArm[1].Reach));

    private void ResetReachOut()
    {
        for (int h = 0; h < 2; h++)
        {
            if (reachArmedId[h] >= 0)
                Plugin.Log.LogInfo(
                    System.FormattableString.Invariant(
                        $"[interact.social] t{Time.unscaledTime:0.00} reach-out {(h == 0 ? "L" : "R")} lost: the reach-out is off (climbing, kick mode, passed out, input blocked or the setting)"
                    )
                );
            reachArmedId[h] = -1;
            reachArmedNowWas[h] = false;
            reachBusy[h] = false;
            reachGripWas[h] = PhysicalInteraction.GripClosed(h == 0); // a press made while off never logs later
            reachPick[h].Reset();
            // Restarts a held span; what was learned stays (same player, tracking space).
            reachArm[h].Sample(0f, 0f, ReachOut.NominalArm, false, 0f);
            shown[h] = false;
            reachOutGrip[h] = false;
            tickDue[h] = false;
            reachOutWhy[h] = DenyReason.None;
            reachMiss[h] = false;
            reachOutChar[h] = null;
        }
    }

    /// <summary>
    /// Reach out (#70): an open hand stretched toward a friend the game would let you help
    /// (CharacterGrabbing.TargetCanBeHelped, :293) arms the game's reach, which catches them up to 4 m along the look
    /// (CharacterGrabbing.Reach, :247-280). The arm line runs from a shoulder under the tracked head, turned with the
    /// head, or from the eyes (Core <see cref="ReachOut"/>), picked per hand with a dwell
    /// (<see cref="ReachOutTracker"/>). A hand hanging over a friend almost straight below arms too, on purpose (Core
    /// <see cref="ReachOut"/>, #451). An armed pick gets the teal ring (with hints) and a light tick; one the game
    /// would refuse gets the red ring and its reason. Never while climbing, in kick mode, passed out or with input
    /// blocked; nothing new goes on the wire.
    /// </summary>
    private void UpdateReachOut(Character c, SocialConfig cfg, float dt, bool active)
    {
        shown[0] = shown[1] = false;
        var rig = VRRig.Instance;
        var d = c.data;
        if (
            !cfg.ReachOut
            || !active
            || !Ready(c)
            || KickMode
            || d.passedOut
            || d.fullyPassedOut
            || d.dead
            || Climbing(c)
            || rig == null
            || rig.Origin == null
        )
        {
            ResetReachOut();
            return;
        }
        var headRot = VRInput.HeadRotation.N();
        // The shoulders turn with the head, as the emote's stretch reads them (GestureEmotes.Stretch). A body yaw
        // that holds while the head looks down stood up to 60 degrees stale over a ledge: 0.16 m of shoulder (#451).
        float yaw = BodySlotLayout.HeadYawDeg(headRot);
        var neck = HeadNeck.Point(VRInput.HeadPosition.N(), headRot, HeadNeck.Offset, 1f);
        float arm = ReachOutArm;
        float now = Time.unscaledTime; // the reach's dwells are the player's, in real seconds
        var item = d.currentItem;
        for (int h = 0; h < 2; h++)
        {
            bool left = h == 0;
            ref var state = ref VRInput.Hand(left);
            var pick = reachPick[h];
            pick.Begin();
            var shoulder = ReachOut.Shoulder(neck, yaw, left);
            reachShoulder[h] = shoulder.U();
            var hand = state.Position.N();
            bool holder = item != null && LocalHold.ItemInLeftHand == left;
            // Every frame, before the skips below, so a stale or untracked hand restarts its span.
            reachArm[h]
                .Sample(
                    System.Numerics.Vector3.Distance(hand, shoulder),
                    hand.Y - shoulder.Y,
                    ReachOut.NominalArm,
                    state.Tracked
                        && state.Grip < ReachOut.OpenGrip
                        && !holder
                        && kinds[h] == SocialKind.None
                        && d.isGrounded
                        && ReachOut.Learns(shoulder, hand, yaw),
                    dt
                );
            // The hand that owns a pointed pack's panel yields, and drops its grace too (#71, #79, #257), and so does
            // any other hand that holds the pack: the owner flips as a resting hand's pick lapses and comes back.
            bool packPoint =
                Inventory.PackPanel.Instance.PointHand == h
                || Inventory.PackPanel.Instance.HoldsPointed(h);
            bool skip =
                !state.Tracked || kinds[h] != SocialKind.None || glowed[h] || holder || packPoint;
            // #451: the press ran before this Tick (ReachOutGrip.ClaimPress); the pick and busy state read here are what it saw.
            bool gripClosed = PhysicalInteraction.GripClosed(left);
            if (gripClosed && !reachGripWas[h] && reachNoteFrame[h] != Time.frameCount)
                NotePress(
                    c,
                    rig,
                    h,
                    shoulder,
                    hand,
                    arm,
                    cfg.ReachOutStretch,
                    !state.Tracked ? "hand untracked"
                        : kinds[h] != SocialKind.None ? "the grip took " + kinds[h]
                        : holder ? "hand holds an item"
                        : packPoint ? "pack panel"
                        : glowed[h] ? "touch glow on a friend's hand"
                        : null
                );
            reachGripWas[h] = gripClosed;
            if (state.Grip < ReachOut.OpenGrip)
                reachOpenAt[h] = now;
            if (packPoint)
                pick.Reset();
            // Offers only before the press (AnalogButton(0.6f, 0.4f), PhysicalInteraction.Hand.Grip). Something nearer
            // taking this grip reads as a lost pick, so Grace and ReTick apply to a hand flickering at a rock edge.
            Vector3 nearestAt = default;
            bool offered =
                !skip && state.Grip < 0.6f && Offer(c, rig, pick, shoulder, hand, out nearestAt);
            bool busy = offered && PhysicalInteraction.HandBusy(c, left, out _);
            if (busy)
                pick.Begin();
            reachBusy[h] = busy;
            float stretch = ReachOut.Stretch(shoulder, hand, arm);
            pick.Step(stretch, cfg.ReachOutStretch, state.Grip < ReachOut.OpenGrip, now);
            // #451: this hand points at a friend in trouble and is not armed. A grip nothing takes is told so by
            // PhysicalInteraction.OnGripPress, which runs before this Tick and so reads the last open-hand frame.
            reachMiss[h] = offered && !busy && !pick.ArmedNow;
            reachMissAt[h] = nearestAt;
            // #451: the cause is taken on the frame ArmedNow drops (a later line would read gates that pass again); the edges
            // come from ArmedFriend, grace included, so a busy flicker shorter than ReachOut.Grace writes nothing.
            bool armedNow = pick.ArmedNow;
            if (reachArmedNowWas[h] && !armedNow)
            {
                reachLostAt[h] = now;
                reachLostStretch[h] = stretch;
                reachLostWhy[h] =
                    kinds[h] != SocialKind.None || state.Grip >= 0.6f ? null
                    : !state.Tracked ? "hand untracked"
                    : packPoint ? "pack panel took the hand"
                    : holder ? "hand holds an item"
                    : glowed[h] ? "touch glow on a friend's hand"
                    : busy ? "something nearer takes the grip"
                    : stretch < cfg.ReachOutStretch - ReachOut.StretchExit
                        ? "stretch under the hold"
                    : "aim past the hold, out of range or no longer helpable";
            }
            reachArmedNowWas[h] = armedNow;
            int armedId = pick.ArmedFriend;
            if (armedId != reachArmedId[h])
            {
                if (armedId >= 0)
                    NoteArmed(c, rig, h, armedId, shoulder, hand, arm, cfg.ReachOutStretch);
                else if (reachLostWhy[h] != null)
                    NoteLost(c, rig, h, shoulder, hand, arm, cfg.ReachOutStretch);
                reachArmedId[h] = armedId;
            }
            tickDue[h] = armedId >= 0 && (tickDue[h] || pick.Acquired);
            var friend = Resolve(armedId >= 0 ? armedId : pick.Friend);
            reachOutChar[h] = friend;
            reachOutWhy[h] =
                friend == null
                    ? DenyReason.None
                    : ReachOut.Verdict(
                        item != null,
                        d.lookDirection.N(),
                        (friend.Center - c.Center).N()
                    );
            // Ring only once armed, so a ring always means the grip reaches.
            if (friend != null && !holder && pick.ArmedNow)
                DrawReachOut(c, rig, h, friend, shoulder, hand);
            // The holding hand never draws; its regrip is asked of no extension, so it would be silent.
            bool down = state.Grip > 0.6f;
            if (
                holder
                && down
                && !reachOutGrip[h]
                && armedId >= 0
                && reachOutWhy[h] == DenyReason.HandsFull
            )
                Affordance.DenyAtHand(left, DenyReason.HandsFull, DenyHint.OtherHand(left));
            reachOutGrip[h] = down;
        }
    }

    /// <summary>Offers every helpable friend within <see cref="ReachOut.SearchRange"/> whose nearest part lies within
    /// the hold angle of the arm line; true when any was offered. <paramref name="nearestAt"/> is the best-aimed
    /// offered friend's nearest part (world).</summary>
    private static bool Offer(
        Character c,
        VRRig rig,
        ReachOutTracker pick,
        System.Numerics.Vector3 shoulder,
        System.Numerics.Vector3 hand,
        out Vector3 nearestAt
    )
    {
        nearestAt = default;
        float nearest = float.PositiveInfinity;
        bool offered = false;
        const float searchSq = ReachOut.SearchRange * ReachOut.SearchRange;
        var all = Character.AllCharacters;
        for (int i = 0; i < all.Count; i++)
        {
            var ch = all[i];
            if (
                ch == null
                || ch == c
                || !ch.gameObject.activeInHierarchy
                || ch.refs.ragdoll == null
                || ch.refs.view == null
            )
                continue;
            float sq = (ch.Center - c.Center).sqrMagnitude;
            if (sq > searchSq || !CharacterGrabbing.TargetCanBeHelped(ch, c))
                continue;
            float angle = AimedPart(ch, rig, shoulder, hand, out var at);
            if (angle > ReachOut.HoldDegrees)
                continue;
            if (angle < nearest)
            {
                nearest = angle;
                nearestAt = at;
            }
            pick.Offer(
                ch.refs.view.ViewID,
                angle,
                sq <= SocialIntent.ReachRange * SocialIntent.ReachRange
            );
            offered = true;
        }
        return offered;
    }

    /// <summary>The smallest angle between the arm line and the friend's hands or centre, and that point (world).</summary>
    private static float AimedPart(
        Character ch,
        VRRig rig,
        System.Numerics.Vector3 shoulder,
        System.Numerics.Vector3 hand,
        out Vector3 at
    )
    {
        at = ch.Center;
        float best = Aim(rig, shoulder, hand, at);
        var parts = ch.refs.ragdoll.partDict;
        if (parts.TryGetValue(BodypartType.Hand_L, out var l))
            Better(rig, shoulder, hand, l.transform.position, ref best, ref at);
        if (parts.TryGetValue(BodypartType.Hand_R, out var r))
            Better(rig, shoulder, hand, r.transform.position, ref best, ref at);
        return best;
    }

    private static void Better(
        VRRig rig,
        System.Numerics.Vector3 shoulder,
        System.Numerics.Vector3 hand,
        Vector3 world,
        ref float best,
        ref Vector3 at
    )
    {
        float a = Aim(rig, shoulder, hand, world);
        if (a >= best)
            return;
        best = a;
        at = world;
    }

    private static float Aim(
        VRRig rig,
        System.Numerics.Vector3 shoulder,
        System.Numerics.Vector3 hand,
        Vector3 world
    ) =>
        ReachOut.AimDegrees(
            shoulder,
            VRInput.HeadPosition.N(),
            hand,
            rig.Origin.InverseTransformPoint(world).N()
        );

    /// <summary>The armed pick on a free hand: the teal ring (with hints) and the tick once per friend, or the red
    /// ring and its reason (whatever the hints setting) where the game would not catch them.</summary>
    private void DrawReachOut(
        Character c,
        VRRig rig,
        int h,
        Character friend,
        System.Numerics.Vector3 shoulder,
        System.Numerics.Vector3 hand
    )
    {
        bool left = h == 0;
        AimedPart(friend, rig, shoulder, hand, out var spot);
        var why = reachOutWhy[h];
        if (why == DenyReason.None)
        {
            if (Affordance.Hints)
            {
                Affordance.Mark(left, spot, DenyHint.At(spot), "Grip to help up");
                shown[h] = true;
            }
            // With hints off the tick is the only sign the reach is armed.
            if (tickDue[h])
            {
                Haptics.Play(left, HapticVocabulary.Tick);
                tickDue[h] = false;
            }
            return;
        }
        var hint = why switch
        {
            DenyReason.WrongAngle => DenyHint.At(friend.Center),
            DenyReason.OutOfReach => DenyHint.Range(
                c.Center,
                friend.Center,
                SocialIntent.ReachRange
            ),
            _ => default,
        };
        Affordance.Hover(left, spot, why, hint);
        shown[h] = true;
    }

    /// <summary>The character with this PhotonView id, or null.</summary>
    private static Character Resolve(int viewId)
    {
        if (viewId < 0)
            return null;
        var all = Character.AllCharacters;
        for (int i = 0; i < all.Count; i++)
        {
            var ch = all[i];
            if (ch != null && ch.refs.view != null && ch.refs.view.ViewID == viewId)
                return ch;
        }
        return null;
    }

    private void NoteArmed(
        Character c,
        VRRig rig,
        int h,
        int id,
        System.Numerics.Vector3 shoulder,
        System.Numerics.Vector3 hand,
        float arm,
        float enter
    )
    {
        var who = Resolve(id);
        if (who != null)
            NoteReach("armed", c, rig, h, who, shoulder, hand, arm, enter, null, null);
    }

    private void NoteLost(
        Character c,
        VRRig rig,
        int h,
        System.Numerics.Vector3 shoulder,
        System.Numerics.Vector3 hand,
        float arm,
        float enter
    )
    {
        string at = System.FormattableString.Invariant(
            $"at the loss {Time.unscaledTime - reachLostAt[h]:0.00} s ago: {reachLostWhy[h]}, stretch {reachLostStretch[h]:0.00}"
        );
        var who = Resolve(reachArmedId[h]);
        if (who != null)
            NoteReach("lost", c, rig, h, who, shoulder, hand, arm, enter, null, at);
        else
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[interact.social] t{Time.unscaledTime:0.00} reach-out {(h == 0 ? "L" : "R")} lost: the friend is gone; {at}"
                )
            );
    }

    /// <summary>The press line (#451): picks the friend nearest the arm line among those within SearchRange that are
    /// helpable or climbing (a climbing friend the game will not help is itself the answer); none, no line, so solo
    /// play and friends standing around stay quiet.</summary>
    private void NotePress(
        Character c,
        VRRig rig,
        int h,
        System.Numerics.Vector3 shoulder,
        System.Numerics.Vector3 hand,
        float arm,
        float enter,
        string skip
    )
    {
        const float searchSq = ReachOut.SearchRange * ReachOut.SearchRange;
        Character best = null;
        float bestAngle = float.PositiveInfinity;
        var all = Character.AllCharacters;
        for (int i = 0; i < all.Count; i++)
        {
            var ch = all[i];
            if (
                ch == null
                || ch == c
                || !ch.gameObject.activeInHierarchy
                || ch.refs.ragdoll == null
                || ch.refs.view == null
                || (ch.Center - c.Center).sqrMagnitude > searchSq
                || !(ch.data.isClimbing || CharacterGrabbing.TargetCanBeHelped(ch, c))
            )
                continue;
            float a = AimedPart(ch, rig, shoulder, hand, out _);
            if (a < bestAngle)
            {
                bestAngle = a;
                best = ch;
            }
        }
        if (best != null)
            NoteReach("grip", c, rig, h, best, shoulder, hand, arm, enter, skip, null);
    }

    /// <summary>One reach-out line (#451): what happened on this hand and every gate against that friend, so a session
    /// log shows which one kept the reach from arming. Events only (a grip edge, arm, lose, commit, clear).</summary>
    private void NoteReach(
        string what,
        Character c,
        VRRig rig,
        int h,
        Character friend,
        System.Numerics.Vector3 shoulder,
        System.Numerics.Vector3 hand,
        float arm,
        float enter,
        string skip,
        string context
    )
    {
        if (
            rig == null
            || rig.Origin == null
            || friend.refs.ragdoll == null
            || friend.refs.view == null
        )
            return;
        var pick = reachPick[h];
        float now = Time.unscaledTime;
        bool picked = friend.refs.view.ViewID == pick.Friend;
        float angle = AimedPart(friend, rig, shoulder, hand, out _);
        float stretch = ReachOut.Stretch(shoulder, hand, arm);
        float angleLimit = picked ? ReachOut.HoldDegrees : ReachOut.AcquireDegrees;
        float stretchLimit = picked ? enter - ReachOut.StretchExit : enter;
        float openAge = now - reachOpenAt[h];
        bool helpable = CharacterGrabbing.TargetCanBeHelped(friend, c);
        var aff = friend.refs.afflictions;
        string failed =
            (skip != null ? " " + skip + "," : "")
            + (helpable ? "" : " helpable,")
            + (angle > angleLimit ? " aim," : "")
            + (stretch < stretchLimit ? " stretch," : "")
            + (!picked && openAge > ReachOut.Dwell + ReachOut.Grace ? " open hand," : "")
            + (reachBusy[h] ? " something nearer takes the grip," : "")
            + (picked && !pick.ArmedNow ? " dwell," : "");
        Plugin.Log.LogInfo(
            System.FormattableString.Invariant(
                $"[interact.social] t{now:0.00} reach-out {(h == 0 ? "L" : "R")} {what} player {friend.refs.view.OwnerActorNr}: failed{(failed.Length == 0 ? " none" : failed.TrimEnd(','))}; aim {angle:0} deg (limit {angleLimit:0}), stretch {stretch:0.00} (limit {stretchLimit:0.00}) of arm {arm:0.00} m (learned L {reachArm[0].Reach:0.00} R {reachArm[1].Reach:0.00}), grip {VRInput.Hand(h == 0).Grip:0.00}, grip under {ReachOut.OpenGrip:0.00} {openAge:0.00} s ago, picked {picked} armed {pick.ArmedNow}; friend {Vector3.Distance(friend.Center, c.Center):0.0} m away, climbing {friend.data.isClimbing}, centre {friend.Center.y - c.Center.y:0.00} m above yours (helpable below 1.00), stuck {friend.IsStuck()}, struggling {aff != null && aff.isStruggling}; the game's catch {ReachOut.Verdict(c.data.currentItem != null, c.data.lookDirection.N(), (friend.Center - c.Center).N())}{(context != null ? "; " + context : "")}"
            )
        );
    }

    /// <summary>A grip closed on an armed reach-out: hold the game's reach on that friend, as a grip on their hand
    /// does (the secondary edge in <see cref="Tick"/>). A look outside the cone still starts it: turning toward them
    /// then catches without a regrip, and <see cref="UpdateReachLook"/> cues WrongAngle as on the touch path.</summary>
    private void BeginReachOut(in GripHookContext ctx)
    {
        int h = ctx.Left ? 0 : 1;
        var c = ctx.Character;
        var friend = Resolve(reachPick[h].ArmedFriend);
        // #451: this press's line is written here; UpdateReachOut skips its press line on this frame.
        reachNoteFrame[h] = Time.frameCount;
        var rig = VRRig.Instance;
        var shoulder = reachShoulder[h].N();
        var hand = VRInput.Hand(ctx.Left).Position.N();
        float arm = ReachOutArm;
        float enter = SocialConfig.Instance.ReachOutStretch;
        if (
            friend == null
            || !friend.gameObject.activeInHierarchy
            || !CharacterGrabbing.TargetCanBeHelped(friend, c)
        )
        {
            if (friend != null && friend.gameObject.activeInHierarchy)
                NoteReach(
                    "commit cancelled: no longer helpable",
                    c,
                    rig,
                    h,
                    friend,
                    shoulder,
                    hand,
                    arm,
                    enter,
                    null,
                    null
                );
            else
                Plugin.Log.LogInfo(
                    System.FormattableString.Invariant(
                        $"[interact.social] t{Time.unscaledTime:0.00} reach-out {(h == 0 ? "L" : "R")} commit cancelled: the friend is gone"
                    )
                );
            // Freed or gone since the ring: not a refusal, but not silent either.
            Affordance.Cancel(ctx.Left);
            return;
        }
        var why = ReachOut.Verdict(
            c.data.currentItem != null,
            c.data.lookDirection.N(),
            (friend.Center - c.Center).N()
        );
        if (why is DenyReason.HandsFull or DenyReason.OutOfReach)
        {
            NoteReach(
                "commit refused " + why,
                c,
                rig,
                h,
                friend,
                shoulder,
                hand,
                arm,
                enter,
                null,
                null
            );
            // The game can never catch them from here; the grip stays owned and the friend is never tinted (D10).
            Affordance.Deny(
                ctx.Left,
                ctx.HandPosition,
                why,
                why == DenyReason.OutOfReach
                    ? DenyHint.Range(c.Center, friend.Center, SocialIntent.ReachRange)
                    : DenyHint.OtherHand(ctx.Left)
            );
            return;
        }
        grasped[h] = false;
        lookCued[h] = false;
        lookOff[h] = 0f;
        kinds[h] = SocialKind.Reach;
        characters[h] = friend;
        targets[h] = null;
        NoteReach("commit", c, rig, h, friend, shoulder, hand, arm, enter, null, null);
        Affordance.Contact(ctx.Left);
    }

    /// <summary>The reach-out as a fallback grip extension: claims only an armed pick on a free, idle hand.</summary>
    private sealed class ReachOutGrip : IGripExtension
    {
        public bool ClaimPress(in GripHookContext ctx)
        {
            var c = ctx.Character;
            return !ctx.Preview
                && !ctx.ThisHandHolds
                && !ctx.HandBusy
                && Ready(c)
                && SocialConfig.Instance.ReachOut
                && !KickMode
                // The press runs before this frame's Tick: repeat its gate.
                && !Climbing(c)
                // Armed now, not in the grace: no ring shows then, so the grip must not catch anyone (#79).
                && Instance.reachPick[ctx.Left ? 0 : 1].ArmedNow;
        }

        public void BeginPress(in GripHookContext ctx) => Instance.BeginReachOut(ctx);

        public bool EndPress(in GripHookContext ctx) => Instance.EndPress(ctx);

        public bool TryHeldRelease(in GripHookContext ctx) => false;
    }

    private static bool Closer(
        Character ch,
        BodypartType type,
        Vector3 from,
        ref float bestSq,
        ref Vector3 best
    )
    {
        if (!ch.refs.ragdoll.partDict.TryGetValue(type, out var part))
            return false;
        var p = part.transform.position;
        float sq = (p - from).sqrMagnitude;
        if (sq >= bestSq)
            return false;
        bestSq = sq;
        best = p;
        return true;
    }

    /// <summary>
    /// Pal jump: the boost (JumpRpc with isPalJump, CharacterMovement.cs:626-635, sincePalJump reset) is one thump on
    /// the off hand, the body channel, and a rising note. Standing on a friend plays nothing: it is not news. The
    /// thump is folded into <c>Interaction.HapticDetail</c> Full; the note follows <c>Social.PalJumpFeel</c> alone.
    /// </summary>
    private void UpdatePalJump(Character c, SocialConfig cfg)
    {
        if (!cfg.PalJumpFeel)
            return;
        if (palJump.Update(c, c.data.sincePalJump))
        {
            if (Haptics.Detailed)
            {
                bool off = VRInput.OffHandLeft;
                var thunk = HapticVocabulary.Thunk();
                bool sent = Haptics.Play(off, thunk);
                CueLog.Capture.Feel(
                    off,
                    CueFeel.Contact,
                    thunk.Amplitude,
                    sent,
                    Haptics.Muted,
                    Time.unscaledTime
                );
            }
            Affordance.Play(CueSound.WouldWork, c.Center);
        }
    }

    /// <summary>The game's hold on a hand-chosen constant interactible (Interaction.cs:119-138) fills: ramp on that hand.</summary>
    private static void HoldProgress(bool left, IInteractible active)
    {
        var interaction = Interaction.instance;
        if (
            interaction != null
            && interaction.currentHeldInteractible != null
            && ReferenceEquals(interaction.currentHeldInteractible, active)
        )
            Affordance.Progress(left, interaction.constantInteractableProgress);
    }

    /// <summary>A gripped thorn comes out as a pull: the removal hold starts once the hand has drawn back
    /// <see cref="PluckPull"/> from where it gripped.</summary>
    private void UpdatePluck(int h)
    {
        if (!plucking[h] || targets[h] is not ThornOnMe thorn)
            return;
        var rig = VRRig.Instance;
        if (
            rig != null
            && Vector3.Distance(HandAt(h == 0, thorn.Center()), thorn.Center())
                >= pluckFrom[h] + PluckPull
        )
            plucking[h] = false;
    }

    /// <summary>The rig hand's world position (the same point at grip and while pulling), or the fallback.</summary>
    private static Vector3 HandAt(bool left, Vector3 fallback)
    {
        var rig = VRRig.Instance;
        var hand = rig != null ? rig.Hand(left) : null;
        return hand != null ? hand.position : fallback;
    }

    /// <summary>Last <c>CharacterInput.Sample</c> postfix: while the item is at a friend's mouth or chest, its trigger
    /// is the hand-over's squeeze, or off their front the WrongAngle squeeze's (#119), so it must not also start the
    /// item's own use (eating it yourself, usePrimary).</summary>
    public void GuardHandOver(CharacterInput input)
    {
        if (!VRSession.Active || !HandOverOwnsTrigger)
            return;
        input.usePrimaryWasPressed = false;
        input.usePrimaryIsPressed = false;
    }

    /// <summary>Last <c>CharacterInput.Sample</c> postfix: while passed out a grip must not count as holding interact,
    /// which speeds up dying (Character.cs:1221). Both grips and both triggers, held through <see cref="GiveUpHold"/>'s
    /// arming second, give up on purpose (issue #80: two resting fists did at once); a single grip says so, and two
    /// fists without the triggers get "Pull both triggers" on both hands after a short dwell (#437). The ring on both
    /// hands fills while the chord arms, then follows the death timer.</summary>
    public void GuardGiveUp(Character c, CharacterInput input)
    {
        if (!VRSession.Active || !SocialConfig.Instance.GiveUpGuard || !c.data.fullyPassedOut)
        {
            gripDown[0] = gripDown[1] = false;
            giveUp.Reset();
            givingUp = false;
            toldOpen = false;
            toldTriggers[0] = toldTriggers[1] = false;
            passedOutFor = 0f;
            loggedPassOut = false;
            return;
        }
        bool chord =
            VRInput.Left.Grip > 0.6f
            && VRInput.Right.Grip > 0.6f
            && VRInput.Left.Trigger > 0.6f
            && VRInput.Right.Trigger > 0.6f;
        bool deliberate = giveUp.Update(chord, Time.unscaledDeltaTime); // a held chord, in real seconds
        bool bothGrips = VRInput.Left.Grip > 0.6f && VRInput.Right.Grip > 0.6f;
        bool askTriggers =
            giveUp.NeedsTriggers(bothGrips, chord, Time.unscaledDeltaTime) && !deliberate;
        input.interactIsPressed = vanillaInteract || deliberate;
        input.interactWasPressed = vanillaInteractPressed || (deliberate && !givingUp);
        givingUp = deliberate;
        // The arming and give-up ramps are a body countdown: on the off hand only.
        if (deliberate)
            Affordance.Progress(VRInput.OffHandLeft, Mathf.Clamp01(c.data.deathTimer));
        else if (chord && !giveUp.NeedsOpen)
            Affordance.Progress(VRInput.OffHandLeft, giveUp.Arming);
        for (int h = 0; h < 2; h++)
        {
            bool down = VRInput.Hand(h == 0).Grip > 0.6f;
            // Fists closed before passing out: the ring would sit at 0, so say once why the chord does not count.
            if (!deliberate && chord && giveUp.NeedsOpen)
            {
                if (!toldOpen)
                    Affordance.DenyKept(
                        h == 0,
                        HandAt(h == 0, c.Center),
                        DenyReason.NotNow,
                        default,
                        "Open your hands first"
                    );
            }
            else if (askTriggers)
            {
                // Both fists, no triggers (#437): the haptic-only NeedsTwoHands said nothing readable. Asked again each
                // frame until shown, as a refusal just felt on that hand holds a notice back.
                if (!toldTriggers[h])
                {
                    var at = HandAt(h == 0, c.Center);
                    toldTriggers[h] = Affordance.Inform(
                        h == 0,
                        at,
                        DenyReason.Coach,
                        DenyHint.At(at),
                        GiveUpHold.TriggersHint,
                        forceText: true
                    );
                }
            }
            else if (
                !deliberate
                && !chord
                && down
                && !gripDown[h]
                && VRInput.Hand(h != 0).Grip <= 0.6f
            )
                Affordance.DenyAtHand(h == 0, DenyReason.NeedsTwoHands);
            gripDown[h] = down;
        }
        toldOpen |= chord && giveUp.NeedsOpen;
        if (!askTriggers)
            toldTriggers[0] = toldTriggers[1] = false;
        passedOutFor += Time.unscaledDeltaTime;
        if (!loggedPassOut && passedOutFor >= 2f)
        {
            loggedPassOut = true;
            LogPassOutView();
        }
    }

    /// <summary>One line 2 s into a pass-out: the fade, where the dying bar sits and how big it is, and whom the
    /// camera watches, so a "large grey screen" report can be named from the log (#437). Allocates, once per
    /// pass-out.</summary>
    private static void LogPassOutView()
    {
        var gui = GUIManager.instance;
        var bar = gui != null ? gui.dyingBarObject : null;
        string barNote = "dying bar n/a";
        if (bar != null)
        {
            var head = VRRig.Instance != null ? VRRig.Instance.Head : null;
            var pos = bar.transform.position;
            string where =
                head != null
                    ? System.FormattableString.Invariant(
                        $"{Vector3.Angle(head.forward, pos - head.position):0} deg off the view {Vector3.Distance(head.position, pos):0.00} m"
                    )
                    : "no head";
            var parent = bar.transform.parent;
            barNote = System.FormattableString.Invariant(
                $"dying bar shown {bar.activeInHierarchy} at {where}, {WorldSize(bar.transform)}, its parent {(parent != null ? parent.name + " " + WorldSize(parent) : "n/a")}"
            );
        }
        var spec = MainCameraMovement.specCharacter;
        Plugin.Log.LogInfo(
            System.FormattableString.Invariant(
                $"[interact.social] passed out 2 s (#437): VR fade {VRFade.Target:0.00} by {VRFade.Holder}, {barNote}, watching {(spec != null ? spec.characterName : "none")}"
            )
        );
    }

    /// <summary>A RectTransform's world width x height (m), or "n/a" for a plain Transform.</summary>
    private static string WorldSize(Transform t)
    {
        if (t is not RectTransform rect)
            return "n/a";
        var s = rect.lossyScale;
        return System.FormattableString.Invariant(
            $"{rect.rect.width * s.x:0.00} x {rect.rect.height * s.y:0.00} m"
        );
    }

    /// <summary>
    /// One hand on a passed-out friend does nothing with <c>CarryBothHands</c> (<see cref="ActiveInteract"/>): after a
    /// moment, show once where the other hand goes, on their body at the free hand's side.
    /// </summary>
    private void NudgeCarry(SocialConfig cfg, int h, float dt)
    {
        var who = characters[h];
        bool alone =
            kinds[h] == SocialKind.Carry
            && cfg.CarryBothHands
            && who != null
            && !(kinds[1 - h] == SocialKind.Carry && characters[1 - h] == who);
        carryAlone[h] = alone ? carryAlone[h] + dt : 0f;
        var rig = VRRig.Instance;
        if (carryAlone[h] < 0.6f || rig == null || rig.Head == null)
            return;
        var spot = who.Center + rig.Head.right * (h == 0 ? 0.22f : -0.22f);
        // Once per grip, once shown: latched until this hand stops being the only one on them. A ring the cue budget
        // held back (another hand's refusal, a recent coach) is asked again next frame.
        if (Affordance.Inform(h != 0, spot, DenyReason.Coach, DenyHint.At(spot)))
            carryAlone[h] = float.NegativeInfinity;
    }

    private IInteractible ActiveInteract(SocialConfig cfg, int h)
    {
        switch (kinds[h])
        {
            case SocialKind.Interact:
                return plucking[h] ? null : targets[h];
            case SocialKind.Carry:
                if (!cfg.CarryBothHands)
                    return targets[h];
                return kinds[1 - h] == SocialKind.Carry && characters[1 - h] == characters[h]
                    ? targets[h]
                    : null;
            default:
                return null;
        }
    }

    private void Validate(int h)
    {
        if (kinds[h] == SocialKind.None)
            return;
        var who = characters[h];
        bool gone = who == null || !who.gameObject.activeInHierarchy;
        if (targets[h] is Object unityTarget && unityTarget == null)
            gone = true;
        // The thorn came out: a pop on the hand that pulled it.
        if (targets[h] is ThornOnMe thorn && !thorn.stuckIn)
        {
            Affordance.Contact(h == 0);
            gone = true;
        }
        // A reach holds while its grip does, as the game's held button (CharacterGrabbing.cs:117-128; Reach tests who
        // is helpable on every physics step, :142-148, :247-280), so a friend who stops climbing for a moment under
        // the pull is caught again with no new grip. Cleared on the first unhelpable frame, the reach ended 0.18 s
        // after the catch with the friend 0.25 m up a 3.8 m drop (#451).
        if (gone)
        {
            if (kinds[h] == SocialKind.Reach)
                Plugin.Log.LogInfo(
                    System.FormattableString.Invariant(
                        $"[interact.social] t{Time.unscaledTime:0.00} reach-out {(h == 0 ? "L" : "R")} cleared: the friend is gone (caught {grasped[h]})"
                    )
                );
            Clear(h);
        }
    }

    /// <summary>
    /// Kick mode (D6): both open palms pushed at a friend within the game's kick reach tap the reach button, which
    /// the game turns into its kick (CharacterGrabbing.cs:104, KickCast :190). What the game would refuse is cued
    /// on the dominant hand instead.
    /// </summary>
    private void UpdateShove(Character c, SocialConfig cfg, float dt)
    {
        shoveHold = Mathf.Max(0f, shoveHold - dt);
        var rig = VRRig.Instance;
        if (!cfg.ShoveKick || rig == null || rig.Origin == null)
        {
            shove.Reset();
            return;
        }
        var forward = VRInput.HeadRotation * Vector3.forward;
        forward.y = 0f;
        ref var l = ref VRInput.Left;
        ref var r = ref VRInput.Right;
        bool open = l.Grip < 0.3f && r.Grip < 0.3f;
        if (
            !l.Tracked
            || !r.Tracked
            || !shove.Update(
                l.Velocity.N(),
                r.Velocity.N(),
                open,
                forward.normalized.N(),
                out var dirTracking
            )
            || !KickMode
        )
            return;
        var grabbing = c.refs.grabbing;
        var friend = ShoveTarget(c, rig.Origin.TransformDirection(dirTracking.U()), grabbing);
        if (friend == null)
            return;
        bool left = VRInput.LeftHanded;
        var d = c.data;
        var why = SocialIntent.Shove(
            d.isClimbingAnything,
            d.isGrounded,
            !c.infiniteStam && d.currentStamina < 0.005f,
            d.isKicking
        );
        if (why == DenyReason.NoStamina)
            Affordance.DenyStamina(left, friend.Center);
        else if (why != DenyReason.None)
            Affordance.Deny(left, friend.Center, why);
        // The game kicks along the head's look, levelled only when it points up (CharacterGrabbing.cs:212-218): a
        // friend outside that cone is missed, so a look down at a friend on the level misses them.
        else if (
            Vector3.Angle(KickLook(d.lookDirection), friend.Center - c.Center) > grabbing.kickAngle
        )
            Affordance.Deny(left, friend.Center, DenyReason.WrongAngle);
        else
            shoveHold = ShoveTap;
    }

    /// <summary>The game's kick direction from the look (CharacterGrabbing.cs:212-217): flattened only when it points
    /// up.</summary>
    private static Vector3 KickLook(Vector3 look)
    {
        if (look.y > 0f)
        {
            look.y = 0f;
            look.Normalize();
        }
        return look;
    }

    /// <summary>The nearest other character within the game's kick distance roughly where the palms went.</summary>
    private static Character ShoveTarget(Character c, Vector3 direction, CharacterGrabbing grabbing)
    {
        Character best = null;
        float bestSq = grabbing.kickDistance * grabbing.kickDistance;
        var all = Character.AllCharacters;
        for (int i = 0; i < all.Count; i++)
        {
            var ch = all[i];
            if (ch == null || ch == c || !ch.gameObject.activeInHierarchy)
                continue;
            var to = ch.Center - c.Center;
            float sq = to.sqrMagnitude;
            if (sq < bestSq && Vector3.Angle(direction, to) <= 60f)
            {
                bestSq = sq;
                best = ch;
            }
        }
        return best;
    }

    /// <summary>A use on a friend kills them (<see cref="Interact.Physical.ItemGestures.Lethal"/> on a canUseOnFriend
    /// item; <c>GetFedItemRPC</c> runs its cast-finished actions on them, Character.cs:1686-1713): the hand-over waits
    /// for a squeeze (<see cref="HandOver.SqueezeOnly"/>).</summary>
    internal static bool KillsWhenFed(Item item) =>
        item.canUseOnFriend && Interact.Physical.ItemGestures.Lethal(item);

    /// <summary>The hand-over waits for a squeeze: the feed kills the friend (<see cref="KillsWhenFed"/>), or it would
    /// petrify the feeder to 100 (Action_HealingGem.FeederAction, Peak/Action_HealingGem.cs:34-39; #223).</summary>
    internal static bool FeedSqueezeOnly(Character feeder, Item item, Character friend) =>
        KillsWhenFed(item)
        || (item.canUseOnFriend && Interact.UseDenial.FeedWouldPetrify(feeder, item, friend));

    /// <summary>
    /// Feed or heal as a hand-over (<see cref="HandOver"/>): a canUseOnFriend item held at another player's mouth, or a
    /// healing item on their torso, for the zone's dwell (<see cref="HandOver.DwellAt"/>), or the holding hand's
    /// trigger squeezed there, holds the game's use-on-friend (Item.StartUseSecondary, Item.cs:977, its cast and ring)
    /// while it stays. Passing close never spends one (external review row 9): the item has to rest there and would be
    /// there at its controller-held place too (<see cref="FeedZone.PlaceGap"/>), food needs the player's look on the friend's
    /// face (<see cref="HandOver.DwellNeedsLook"/>, #372), the feeder, the friend and the feeder's
    /// hand must be nearly still for the dwell (#93: walking up with food at chest height fed them; #119: a friend's body
    /// held the food on them with the controller 0.63 m off; #147: a hand on its way to the belt healed whoever stood
    /// close), and your own slot or pack in reach wins over a use, unless the trigger says otherwise, though not over a
    /// refusal (<see cref="HandOver.YieldsToOwnSlot"/>). A friend's copy has a live velocity: their own client's <c>averageVelocity</c> arrives in every sync package
    /// (CharacterSyncer.cs:116-117) and their ragdoll simulates here between them (CharacterMovement.cs:295, :683-697). A
    /// teal ring marks the mouth or chest while in range and through the cast. An item they cannot take is refused at
    /// the mouth after the dwell or on the squeeze (CharacterInteractible.HasItemCanUseOnFriend, :90), and so is a bot (:128).
    /// Rested just short of the zone (<see cref="NearFriendRadius"/>), the ring comes too, or the refusal with the view on
    /// them (#112), and a refused item resting there or at the mouth keeps a silent red ring at the item, so it is never
    /// left with nothing, while a squeeze at the mouth refuses again in full. A
    /// friend's body holding the item off the spot its controller has reached counts as there. An item that kills the
    /// friend (the ritual dagger) never goes on the dwell: it rings and waits for the squeeze (<see cref="KillsWhenFed"/>).
    /// A feed that would petrify the feeder to 100 (the healing gem) also waits for the squeeze, with a WouldPetrify
    /// warning at the mouth (<see cref="FeedSqueezeOnly"/>).
    /// At the mouth it feeds only from the friend's front (#119, decision 2026-12-02): the food's drawn middle within
    /// <see cref="FeedZone.FrontDegrees"/> of their own look to enter the zone or the near band, within
    /// <see cref="FeedZone.FrontKeepDegrees"/> to stay, and in the body keep its controller-held place too or, with that
    /// inside their head, the feeder not behind them (<see cref="FeedZone.KeptFromFront"/>). A player who stands in that
    /// cone with the hand at their mouth feeds wherever the food hangs (<see cref="FeedZone.Offered"/>). Exempt, as the game is (<see cref="Gated"/>): an item they
    /// cannot take, a bot, the game's own feed window (overrideFeedAngle) and a friend fully passed out. Off their front
    /// at the mouth, a squeeze says WrongAngle at their mouth once per press and keeps the trigger from the item's own
    /// use (<see cref="FrontPress"/>), and so does food held to their mouth at rest with the look on them, once a visit, also
    /// from behind them, where only the squeeze feeds; a hand there on its way to their pack says nothing.
    /// </summary>
    private bool UpdateFeed(Character c)
    {
        var item = c.data.currentItem;
        if (item == null)
        {
            ResetFeed();
            return false;
        }
        var point = item.Center();
        // Healing items go on the body (interact.items PressToBody), food at the mouth.
        var part =
            Interact.Physical.ItemGestures.StatusItem
            && Interact.Physical.ItemGesturesConfig.Instance.PressToBody
                ? BodypartType.Torso
                : BodypartType.Head;
        float grow = part == BodypartType.Torso ? 0.08f : 0f;
        var box = ItemBounds(item);
        // Out to the near band's exit: a wobble over its edge is the same visit (HandOver.NearExitMargin).
        var near = NearestPart(
            c,
            part,
            box,
            NearFriendRadius + HandOver.NearExitMargin + grow,
            item,
            keep: lastNear
        );
        // A friend's body holding the item off counts at its place here too, as at the mouth (HandOver.NearGap, #112).
        var keepDriver = Avatar.AvatarPoseDriver.Of(c);
        var keeper = keepDriver != null ? keepDriver.HeldBackBody : null;
        if (
            near == null
            && keeper != null
            && PlaceGap(c, item, box, PartPosition(keeper, part, point)) - grow
                <= NearFriendRadius + HandOver.NearExitMargin
        )
            near = keeper;
        lastNear = near;
        var nearSpot = near != null ? PartPosition(near, part, point) : point;
        float nearGap =
            near != null
                ? HandOver.NearGap(
                    ReferenceEquals(near, keeper),
                    Gap(box, nearSpot),
                    PlaceGap(c, item, box, nearSpot)
                ) - grow
                : float.PositiveInfinity;
        nearFriendMouth = nearGap <= NearFriendRadius;
        nearFriendSpot = nearFriendMouth ? nearSpot : null;
        // The friend being fed stays the target through a short wobble out of the zone (HandOver.Grace).
        var friend = feedCandidate;
        if (
            friend != null
            && (
                !friend.gameObject.activeInHierarchy
                || (
                    !NearPart(friend, part, box, FeedExitRadius + grow, item)
                    && !HeldOffAtSpot(
                        c,
                        friend,
                        item,
                        box,
                        part,
                        point,
                        grow,
                        FeedZone.FrontKeepDegrees
                    )
                )
            )
        )
            feedCandidate = null;
        if (feedCandidate == null)
            feedCandidate = NearestPart(c, part, box, FeedRadius + grow, item, keep: null);
        // A friend whose body keeps it, the hand at their mouth, refused only for the side it comes from.
        Character keptOff = null;
        if (feedCandidate == null)
        {
            // The body keep does not let go here: it would snap the item inside them (#116, #119). It counts instead.
            var driver = Avatar.AvatarPoseDriver.Of(c);
            var body = driver != null ? driver.HeldBackBody : null;
            if (
                body != null
                && HeldOffAtSpot(c, body, item, box, part, point, grow, FeedZone.FrontDegrees)
            )
                feedCandidate = body;
            else
            {
                if (
                    // Any side at all: the front rule, however wide, still wants the player within 90 degrees (b66 f1: the
                    // player 101 round, 3 s at the mouth, no word). An ungated friend is the candidate already.
                    body != null
                    && part == BodypartType.Head
                    && HandOver.HeldOffAtSpot(
                        true,
                        PlaceGap(c, item, box, PartPosition(body, part, point)) - grow
                    )
                )
                    keptOff = body;
                LogKeepMiss(driver, body, item, box, part, point, grow);
            }
        }
        else
            keepMissWhy = -1;
        bool left = LocalHold.ItemInLeftHand;
        bool trigger = VRInput.Hand(left).Trigger > HandOverTrigger;
        // Off their front at the mouth (#119): no feed, and a squeeze says so at their mouth instead of eating it
        // yourself. Only a gated friend can be found here: any other would already be the candidate.
        var off =
            part == BodypartType.Head && feedCandidate == null
                ? NearestPart(c, part, box, FeedRadius + grow, item, null, anyAngle: true)
                : null;
        if (off == null)
            off = keptOff;
        // From behind them food at rest feeds nobody (behind, below), even in front of their face: that rest is refused
        // too, the squeeze still feeds (#119; rig 2 at 1.10, 114 deg round, 3 s at their mouth and no word).
        bool restBehind =
            part == BodypartType.Head
            && feedCandidate != null
            && Gated(item, feedCandidate)
            && FeedZone.FeederBehind(
                OffFront(feedCandidate, PartPosition(c, BodypartType.Head, c.Center))
            );
        if (restBehind)
            off = feedCandidate;
        bool handStill = feedHand.Update(Interact.Physical.HeldGestures.RestPoint(left));
        // Held to their mouth and left there, with the look on them: a try, not a hand on its way to their pack.
        bool tries = false;
        if (off != null)
        {
            var mouth = PartPosition(off, part, point);
            var panel = Inventory.PackPanel.Instance;
            int shut = FrontPress.Shut(
                handStill,
                HandOver.Still(LevelSpeed(c), LevelSpeed(off)),
                PlaceGap(c, item, box, mouth),
                LooksAt(off, part, mouth),
                panel.PointHand >= 0 || panel.WouldPut(left)
            );
            tries = shut == 0;
            offFrontGates[shut] += Time.unscaledDeltaTime;
        }
        if (offFrontPress.Update(off != null, trigger, tries, Time.unscaledDeltaTime, restBehind))
        {
            Affordance.DenyAtHand(
                left,
                DenyReason.WrongAngle,
                DenyHint.At(PartPosition(off, part, point)),
                item
            );
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[interact.social] {item.name} refused at a friend's mouth, WrongAngle on the {(trigger ? "squeeze" : restBehind ? "rest from behind" : "rest")}: off their front the item {OffFront(off, box.center):0} deg, the hand {OffFront(off, HoldingHand(point)):0}, the player {OffFront(off, PartPosition(c, BodypartType.Head, c.Center)):0} (#119)"
                )
            );
        }
        // The latch lets go only past the zone's exit radius, so jitter at the 0.22 m edge does not log every frame.
        if (off == null)
            offFrontLogged =
                offFrontLogged
                && part == BodypartType.Head
                && feedCandidate == null
                && NearestPart(c, part, box, FeedExitRadius + grow, item, null, anyAngle: true)
                    != null;
        else if (!offFrontLogged && !restBehind)
        {
            offFrontLogged = true;
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[interact.social] {item.name} at a friend's mouth {OffFront(off, box.center):0} deg off their front: no feed (#119)"
                )
            );
        }
        bool inZone = feedCandidate != null;
        var who = inZone ? feedCandidate : friend;
        // Rested just short of the zone it still says something (#112).
        if (who == null || !who.gameObject.activeInHierarchy)
            who = near;
        if (who == null)
        {
            EndFeedVisit();
            handOver.Reset();
            atFriendMouth = false;
            OffersFood = false;
            feedLogged = false;
            FeedState = HandOverState.None;
            return false;
        }
        // The game feeds no bot (CharacterInteractible.IsInteractible, CharacterInteractible.cs:128): refused, not silent.
        bool usable = item.canUseOnFriend && who.refs.interactible != null && !who.isBot;
        OffersFood = usable && nearFriendMouth;
        atFriendMouth = inZone && !usable;
        // Food held at their mouth feeds as at your own, a bandage on their chest as on your own body.
        handOver.Dwell = HandOver.DwellAt(chest: part == BodypartType.Torso);
        // Not on their chest: there the look goes to the hand or the wound, not to a face (#372).
        handOver.DwellNeedsLook = part == BodypartType.Head;
        bool kills = KillsWhenFed(item);
        bool petrifies = !kills && FeedSqueezeOnly(c, item, who);
        handOver.SqueezeOnly = kills || petrifies;
        var spot = PartPosition(who, part, point);
        float feederSpeed = LevelSpeed(c);
        float friendSpeed = LevelSpeed(who);
        float placeGap = PlaceGap(c, item, box, spot);
        bool onOwnSlot = Inventory.BodyInventory.Instance.TakesHeld(c, left);
        bool putAway = HandOver.YieldsToOwnSlot(
            usable,
            trigger,
            onOwnSlot,
            inZone,
            Inventory.PackPanel.Instance.WouldPut(left)
        );
        bool looking = LooksAt(who, part, spot);
        // Over their shoulder food comes to rest before their face as you walk into their back (b66, reaching for a pack):
        // from behind only the squeeze feeds (#119).
        bool behind =
            part == BodypartType.Head
            && Gated(item, who)
            && FeedZone.FeederBehind(OffFront(who, PartPosition(c, BodypartType.Head, c.Center)));
        // Your own slot ends a use on a friend now, not after the grace: the release there must not be refused as mid-use.
        if (putAway)
            handOver.EndZone();
        var state = handOver.Update(
            inZone && !putAway,
            trigger,
            usable,
            item.CanUsePrimary(),
            Time.unscaledDeltaTime, // the hand-over's dwells are the player's, in real seconds
            // Never on the walk up, as a friend walks into it, or with the hand on its way somewhere (#93, #119, #147). A
            // real nearGap, not an infinite one: that would end the near band's visit and repeat its refusal.
            handStill && !putAway && !behind && HandOver.Still(feederSpeed, friendSpeed),
            placeGap - grow,
            nearGap,
            looking
        );
        FeedState = state;
        if (!feedVisit.Open)
            feedVisitItem = item.name;
        feedVisit.Note(
            state,
            inZone,
            trigger,
            handStill,
            onOwnSlot,
            feederSpeed,
            friendSpeed,
            placeGap - grow,
            nearGap,
            looking,
            Time.unscaledDeltaTime, // the visit's times, on the hand-over's clock
            handOver.RefusedBy
        );
        if (handOver.RefusedBy != HandOverRefusal.None)
            feedRefusals[(int)handOver.RefusedBy]++;
        if (!inZone && state == HandOverState.Apply)
            feedCandidate = who;
        if (usable && (inZone || state == HandOverState.Apply))
            FeedTarget = who.refs.interactible;
        switch (state)
        {
            case HandOverState.Hint:
                // A squeeze-only item outside its feed window (the dagger from the front) warns before the squeeze:
                // without the dwell it never reaches FeedReady, where the Raycasts postfix would say so.
                if (
                    handOver.SqueezeOnly
                    && item.overrideFeedAngle
                    && FeedTarget != null
                    && !FeedTarget.IsInteractible(c)
                )
                {
                    ParityFeedback.Denied(left, spot, ParityFeedback.WrongAngle);
                    Affordance.Hover(left, spot, DenyReason.WrongAngle);
                    return false;
                }
                // A red warning, not the teal "would work" mark: it must show with UI.ActionHints off too.
                if (petrifies)
                {
                    Affordance.Hover(left, spot, DenyReason.WouldPetrify, DenyHint.At(spot));
                    return false;
                }
                Affordance.Mark(left, spot, DenyHint.At(spot));
                return false;
            case HandOverState.Refuse:
                Affordance.Deny(left, point, DenyReason.CantUse, default, item);
                return false;
            case HandOverState.Refused:
                return false;
            case HandOverState.Apply:
                // The friend stays marked while the game's feed cast fills its ring at the hand.
                Affordance.Mark(left, spot, DenyHint.At(spot));
                LogApplied(c, who, item, spot, left, placeGap, feederSpeed, friendSpeed);
                return FeedTarget != null;
            default:
                feedLogged = false;
                return false;
        }
    }

    private bool feedLogged;

    private readonly HandOverVisit feedVisit = new();
    private string feedVisitItem;

    private void EndFeedVisit()
    {
        if (feedVisit.Open)
            Plugin.Log.LogInfo(
                $"[interact.social] hand-over visit ended: {feedVisitItem}, {feedVisit.End()}"
            );
    }

    /// <summary>What the hand-over did this frame (self-test: the ring just short of the mouth, #112).</summary>
    internal HandOverState FeedState { get; private set; }

    /// <summary>The mouth or chest dwell finished this visit (self-test #224).</summary>
    internal bool FeedDwellReached => handOver.DwellReached;

    /// <summary>Refusals so far, by the rule that gave them (<see cref="HandOver.RefusedBy"/>). Never reset: the self-test compares two readings (#112).</summary>
    private readonly int[] feedRefusals = new int[4];

    internal int FeedRefusals(HandOverRefusal by) => feedRefusals[(int)by];

    /// <summary><paramref name="friend"/>'s body keeps the item in the hand with its controller at their mouth or chest
    /// (<see cref="HandOver.HeldOffAtSpot"/>), from within <paramref name="degrees"/> of their front at the mouth: the
    /// item, and its controller-held place (PlaceGap's shifted centre) or, with that inside their head, the feeder
    /// (<see cref="FeedZone.KeptFromFront"/>).</summary>
    private static bool HeldOffAtSpot(
        Character c,
        Character friend,
        Item item,
        Bounds box,
        BodypartType part,
        Vector3 point,
        float grow,
        float degrees
    )
    {
        var driver = Avatar.AvatarPoseDriver.Of(c);
        return driver != null
            && HandOver.HeldOffAtSpot(
                ReferenceEquals(driver.HeldBackBody, friend),
                PlaceGap(c, item, box, PartPosition(friend, part, point)) - grow
            )
            && KeptFromFront(c, friend, item, box, part, HeldPlace(driver, item, box), degrees);
    }

    /// <summary>Where the controller holds the drawn item's middle, whatever a body has pushed it off.</summary>
    private static Vector3 HeldPlace(Avatar.AvatarPoseDriver driver, Item item, Bounds box) =>
        box.center + (driver.HeldItemPlace - item.rig.position);

    /// <summary>The front rule for an item <paramref name="friend"/>'s body keeps: <see cref="FeedZone.KeptFromFront"/>
    /// where it applies (<see cref="Fronts"/> has the exemptions).</summary>
    private static bool KeptFromFront(
        Character c,
        Character friend,
        Item item,
        Bounds box,
        BodypartType part,
        Vector3 place,
        float degrees
    ) =>
        part != BodypartType.Head
        || !Gated(item, friend)
        || FeedZone.KeptFromFront(
            PartPosition(friend, BodypartType.Head, friend.Center).N(),
            friend.data.lookDirection_Flat.N(),
            box.center.N(),
            place.N(),
            HoldingHand(place).N(),
            PartPosition(c, BodypartType.Head, c.Center).N(),
            degrees
        );

    /// <summary>The gates the last <see cref="LogKeepMiss"/> line named (1 place off, 2 off their front); -1 when no
    /// friend's body keeps the item uncounted.</summary>
    private int keepMissWhy = -1;

    private float keepMissAt = float.NegativeInfinity;

    /// <summary>A friend's body keeps the item in the hand and the keep does not count as at their mouth
    /// (<see cref="HeldOffAtSpot"/>): which gate held it back, when that changes, at most every 0.5 s. #119: in
    /// feed-held-ahead's raise the host's body kept the food 0.42 m off its place for 10 s and no visit opened, so
    /// nothing said whether the place or the front rule refused it.</summary>
    private void LogKeepMiss(
        Avatar.AvatarPoseDriver driver,
        Character body,
        Item item,
        Bounds box,
        BodypartType part,
        Vector3 point,
        float grow
    )
    {
        if (body == null)
        {
            keepMissWhy = -1;
            return;
        }
        var spot = PartPosition(body, part, point);
        var c = Character.localCharacter;
        float placeGap = PlaceGap(c, item, box, spot) - grow;
        var place = HeldPlace(driver, item, box);
        bool front = KeptFromFront(c, body, item, box, part, place, FeedZone.FrontDegrees);
        int why = (placeGap <= HandOver.PlaceRadius ? 0 : 1) | (front ? 0 : 2);
        if (why == keepMissWhy || Time.unscaledTime - keepMissAt < 0.5f)
            return;
        keepMissWhy = why;
        keepMissAt = Time.unscaledTime;
        // The front rule skips the angles off the mouth and for exempt items or friends: none to read there.
        string frontNote =
            part == BodypartType.Head && Gated(item, body)
                ? System.FormattableString.Invariant(
                    $"off their front: the food {OffFront(body, box.center):0} deg, its place {OffFront(body, place):0} (limit {FeedZone.FrontDegrees:0}; inside their head the player's counts), the hand {OffFront(body, HoldingHand(place)):0}, the player {OffFront(body, PartPosition(c, BodypartType.Head, c.Center)):0} (limit {FeedZone.FrontDegrees:0} with the hand at their face, else {FeedZone.FeederDegrees:0})"
                )
                : "front rule n/a";
        Plugin.Log.LogInfo(
            System.FormattableString.Invariant(
                $"[interact.social] {item.name} kept by a friend's body, not counted at the spot (#119): item {Gap(box, spot) - grow:0.00} m from it, its place {placeGap:0.00} m (zone {HandOver.PlaceRadius:0.00}), {frontNote}, item {driver.HeldItemGap:0.00} m from its place"
            )
        );
    }

    private static float LevelSpeed(Character ch)
    {
        var v = ch.data.avarageVelocity;
        return new Vector2(v.x, v.z).magnitude;
    }

    /// <summary>The drawn item at its controller-held place from <paramref name="spot"/> (m,
    /// <see cref="FeedZone.PlaceGap"/>); with no hand-carried pose, infinite: nothing says the player holds it there.</summary>
    private static float PlaceGap(Character c, Item item, Bounds box, Vector3 spot)
    {
        var driver = Avatar.AvatarPoseDriver.Of(c);
        return driver != null && driver.HeldItemGap >= 0f
            ? FeedZone.PlaceGap(
                box.center.N(),
                box.extents.N(),
                item.rig.position.N(),
                driver.HeldItemPlace.N(),
                spot.N()
            )
            : float.PositiveInfinity;
    }

    /// <summary><see cref="PlaceGap"/> for the local player's held <paramref name="item"/>. For the MP test.</summary>
    internal static float FeedPlaceGap(Item item, Vector3 target) =>
        PlaceGap(Character.localCharacter, item, Instance.ItemBounds(item), target);

    /// <summary>Once per hand-over, as it applies: where the item is, how far it lags its controller, and the gates the
    /// dwell read, which tells food held to the mouth from food a friend's body held there (#119).</summary>
    private void LogApplied(
        Character c,
        Character friend,
        Item item,
        Vector3 spot,
        bool left,
        float placeGap,
        float feederSpeed,
        float friendSpeed
    )
    {
        if (feedLogged)
            return;
        feedLogged = true;
        var driver = Avatar.AvatarPoseDriver.Of(c);
        string sides = System.FormattableString.Invariant(
            $", off the friend's front: the item {OffFront(friend, item.Center()):0} deg, the hand {OffFront(friend, HoldingHand(spot)):0}, the player {OffFront(friend, PartPosition(c, BodypartType.Head, c.Center)):0}"
        );
        Plugin.Log.LogInfo(
            System.FormattableString.Invariant(
                $"[interact.social] hand-over applies: {item.name} {FeedGap(item, spot):0.00} m from the spot, {(driver != null ? driver.HeldItemGap : -1f):0.00} m from its place on the controller, drawn at that place {placeGap:0.00} m from the spot, trigger {VRInput.Hand(left).Trigger:0.00}, feeder {feederSpeed:0.00} m/s, friend {friendSpeed:0.00} m/s{sides}"
            )
        );
    }

    /// <summary>Trigger value that counts as the hand-over squeeze.</summary>
    private const float HandOverTrigger = 0.6f;

    private readonly HandOver handOver = new();
    private readonly HandStill feedHand = new();

    /// <summary>The hand-over owns the holding hand's trigger this frame (<see cref="HandOver.SuppressPrimary"/>), or
    /// a squeeze at a friend's mouth from off their front does (<see cref="FrontPress"/>, #119).</summary>
    public bool HandOverOwnsTrigger => handOver.SuppressPrimary || offFrontPress.OwnsTrigger;

    /// <summary>The off-front squeeze at a friend's mouth (#119) and whether this approach has logged it.</summary>
    private readonly FrontPress offFrontPress = new();

    /// <summary>Seconds food was at a friend's mouth from off their front, by what kept it from being a try
    /// (<see cref="FrontPress.Shut"/>), since the self-test last cleared it.</summary>
    internal readonly float[] offFrontGates = new float[FrontPress.ShutKinds];
    private bool offFrontLogged;

    /// <summary>The near band's friend last frame: they keep the wider front cone (<see cref="FeedZone.FrontKeepDegrees"/>).</summary>
    private Character lastNear;

    /// <summary>How far (degrees) <paramref name="point"/> is off <paramref name="ch"/>'s front, from their head on the
    /// level along their own look (<c>lookDirection_Flat</c>, synced from every client): <see cref="FeedZone.OffFront"/>.</summary>
    internal static float OffFront(Character ch, Vector3 point) =>
        FeedZone.OffFront(
            PartPosition(ch, BodypartType.Head, ch.Center).N(),
            ch.data.lookDirection_Flat.N(),
            point.N()
        );

    /// <summary>The front rule applies: an item the friend can take (as <c>usable</c> in <see cref="UpdateFeed"/>),
    /// without the game's own feed window (<c>overrideFeedAngle</c>, the ritual dagger) and not on a friend fully
    /// passed out, who has no angle rule (CharacterInteractible.cs:160-172).</summary>
    private static bool Gated(Item item, Character ch) =>
        item.canUseOnFriend
        && ch.refs.interactible != null
        && !ch.isBot
        && !item.overrideFeedAngle
        && !ch.data.fullyPassedOut;

    /// <summary>The item in <paramref name="box"/> may feed <paramref name="ch"/> at <paramref name="part"/>: anywhere but the
    /// mouth, an item exempt from the front rule (<see cref="Gated"/>), within <paramref name="degrees"/> of their
    /// front, or held out by a player who is (<see cref="Offered"/>).</summary>
    private static bool Fronts(
        Character ch,
        BodypartType part,
        Item item,
        Bounds box,
        float degrees
    ) =>
        part != BodypartType.Head
        || !Gated(item, ch)
        || OffFront(ch, box.center) <= degrees
        || Offered(ch, item, box, degrees);

    /// <summary>The local player stands within <paramref name="degrees"/> of <paramref name="ch"/>'s front and holds the
    /// item to their mouth, wherever it hangs (<see cref="FeedZone.Offered"/>).</summary>
    private static bool Offered(Character ch, Item item, Bounds box, float degrees)
    {
        var c = Character.localCharacter;
        var driver = Avatar.AvatarPoseDriver.Of(c);
        var head = PartPosition(ch, BodypartType.Head, ch.Center);
        // No hand-carried pose reads as infinite: nothing is offered then. One under way keeps to the zone's exit radius.
        float reach = degrees > FeedZone.FrontDegrees ? FeedExitRadius : HandOver.PlaceRadius;
        if (PlaceGap(c, item, box, head) > reach)
            return false;
        return FeedZone.Offered(
            head.N(),
            ch.data.lookDirection_Flat.N(),
            HoldingHand(HeldPlace(driver, item, box)).N(),
            PartPosition(c, BodypartType.Head, c.Center).N(),
            degrees
        );
    }

    /// <summary>The controller in the hand that holds the item.</summary>
    private static Vector3 HoldingHand(Vector3 fallback) =>
        VRRig.Instance != null ? VRRig.Instance.Hand(LocalHold.ItemInLeftHand).position : fallback;

    /// <summary>The view is on <paramref name="ch"/> (<see cref="HandOver.Watches"/>): on the spot the item goes to or, at
    /// the mouth, on their face.</summary>
    private static bool LooksAt(Character ch, BodypartType part, Vector3 spot)
    {
        var eye = VRRig.Instance != null ? VRRig.Instance.Head : null;
        return eye != null
            && HandOver.Watches(
                eye.position.N(),
                eye.forward.N(),
                spot.N(),
                (part == BodypartType.Head ? Face(ch, spot) : spot).N()
            );
    }

    private static Vector3 PartPosition(Character ch, BodypartType part, Vector3 fallback) =>
        ch.refs.ragdoll != null && ch.refs.ragdoll.partDict.TryGetValue(part, out var body)
            ? body.transform.position
            : fallback;

    /// <summary>The middle of a drawn head, along the head bone's own up: it leans with the neck and lies with the body.</summary>
    private static Vector3 Face(Character ch, Vector3 fallback) =>
        ch.refs.ragdoll != null
        && ch.refs.ragdoll.partDict.TryGetValue(BodypartType.Head, out var h)
            ? h.transform.position + h.transform.up * WitnessSight.HeadOver
            : fallback;

    /// <summary>A held item the friend cannot take sits at their mouth or chest this frame: any refusal of its own
    /// use at the holding hand is said as CantUse (<see cref="HandOver.ContextReason"/>, via
    /// <see cref="Affordance.ReasonContext"/>).</summary>
    private bool atFriendMouth;

    /// <summary>Installed as <see cref="Affordance.ReasonContext"/> by <see cref="SocialFeature"/>.</summary>
    internal static DenyReason RefusalContext(bool left, DenyReason reason, ref DenyHint hint)
    {
        if (left != LocalHold.ItemInLeftHand)
            return reason;
        var self = Instance;
        var r = HandOver.Context(
            reason,
            self.atFriendMouth,
            self.nearFriendMouth,
            out bool atFriend,
            Inventory.PackPanel.Instance.OnRow(left)
        );
        // "Closer", with the ring on the friend's mouth the item should go to.
        if (atFriend && self.nearFriendSpot is { } spot)
            hint = DenyHint.At(spot);
        return r;
    }

    /// <summary>The friend's mouth or chest the held item is near (<see cref="nearFriendMouth"/>), for the hint.</summary>
    private Vector3? nearFriendSpot;

    /// <summary>The held item is near a friend's mouth or chest (within <see cref="NearFriendRadius"/>, wider than the
    /// feed zone so a squeeze just off it still counts): the own-mouth eat refusal says "closer" at their mouth there.</summary>
    private bool nearFriendMouth;

    internal const float NearFriendRadius = HandOver.NearPlaceRadius;

    /// <summary>The held item is at, or just short of, the mouth or chest of a friend who can take it: food there is not
    /// yet a bite of your own (<see cref="HeadUseReach.ForYourself"/>, #359).</summary>
    internal bool OffersFood { get; private set; }

    private void ResetFeed()
    {
        EndFeedVisit();
        atFriendMouth = false;
        nearFriendMouth = false;
        OffersFood = false;
        nearFriendSpot = null;
        feedCandidate = null;
        lastNear = null;
        keepMissWhy = -1;
        handOver.Reset();
        offFrontPress.Reset();
        offFrontLogged = false;
        feedLogged = false;
        FeedState = HandOverState.None;
    }

    /// <summary>The current friend stays in the zone: within <paramref name="radius"/>, and from their front at the
    /// mouth (<see cref="FeedZone.FrontKeepDegrees"/>).</summary>
    private static bool NearPart(
        Character ch,
        BodypartType part,
        Bounds box,
        float radius,
        Item item
    )
    {
        if (ch.refs.ragdoll == null || !ch.refs.ragdoll.partDict.TryGetValue(part, out var body))
            return false;
        return Gap(box, body.transform.position) <= radius
            && Fronts(ch, part, item, box, FeedZone.FrontKeepDegrees);
    }

    private static float Gap(Bounds box, Vector3 target) =>
        FeedZone.Gap(box.center.N(), box.extents.N(), target.N());

    private Item boundsItem;
    private Collider[] boundsColliders;

    /// <summary>The held item's solid colliders' world bounds, the colliders looked up once per item; its centre alone
    /// without colliders.</summary>
    private Bounds ItemBounds(Item item)
    {
        if (!ReferenceEquals(item, boundsItem))
        {
            boundsItem = item;
            boundsColliders = item.GetComponentsInChildren<Collider>();
        }
        var box = new Bounds(item.Center(), Vector3.zero);
        bool any = false;
        for (int i = 0; i < boundsColliders.Length; i++)
        {
            var col = boundsColliders[i];
            if (col == null || !col.enabled || col.isTrigger)
                continue;
            if (any)
                box.Encapsulate(col.bounds);
            else
                box = col.bounds;
            any = true;
        }
        // As the item is drawn in the hand (avatar.local's HeldItemScale): the feed zone meets what the player sees.
        float f = Avatar.HeldItemScale.Factor(item);
        if (f < 1f)
            box = new Bounds(Avatar.HeldItemScale.ToVisual(item, box.center), box.size * f);
        return box;
    }

    /// <summary>How far <paramref name="item"/> is from <paramref name="target"/> the way the feed zone counts it: from
    /// the nearest point of its bounds (<see cref="FeedZone.Gap"/>). For the MP test.</summary>
    internal static float FeedGap(Item item, Vector3 target) =>
        Gap(Instance.ItemBounds(item), target);

    /// <summary>The nearest other character whose <paramref name="part"/> is within <paramref name="radius"/> of the
    /// item's box, and, unless <paramref name="anyAngle"/>, from their front (<see cref="Fronts"/>: the wider keep cone
    /// for <paramref name="keep"/>).</summary>
    private static Character NearestPart(
        Character self,
        BodypartType part,
        Bounds box,
        float radius,
        Item item,
        Character keep,
        bool anyAngle = false
    )
    {
        Character best = null;
        float bestGap = radius;
        var all = Character.AllCharacters;
        for (int i = 0; i < all.Count; i++)
        {
            var ch = all[i];
            if (
                ch == null
                || ch == self
                || ch.data.dead
                || !ch.gameObject.activeInHierarchy
                || ch.refs.ragdoll == null
                || !ch.refs.ragdoll.partDict.TryGetValue(part, out var body)
            )
                continue;
            float d = Gap(box, body.transform.position);
            if (
                d <= bestGap
                && (
                    anyAngle
                    || Fronts(
                        ch,
                        part,
                        item,
                        box,
                        ReferenceEquals(ch, keep)
                            ? FeedZone.FrontKeepDegrees
                            : FeedZone.FrontDegrees
                    )
                )
            )
            {
                bestGap = d;
                best = ch;
            }
        }
        return best;
    }

    /// <summary>Webs and fly traps (CharacterMovement.cs:657): each shake stroke is one jump press, felt as a ramp tick
    /// on the off hand (a body cue) that gets lighter as the web or trap lets go.</summary>
    private void UpdateStruggle(Character c, CharacterInput input, SocialConfig cfg, float dt)
    {
        var a = c.refs.afflictions;
        if (!cfg.Struggle || a == null || !a.isStruggling)
        {
            struggle.Reset();
            return;
        }
        int strokes = struggle.Update(
            VRInput.Left.Velocity.N(),
            VRInput.Left.Tracked,
            VRInput.Right.Velocity.N(),
            VRInput.Right.Tracked,
            dt
        );
        if (strokes <= 0)
            return;
        input.jumpWasPressed = true;
        float hold = Mathf.Clamp01(
            a.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Web)
                + a.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.FlyTrap)
        );
        Affordance.Progress(VRInput.OffHandLeft, hold);
    }

    /// <summary>A sticky item glued to the hand (CharacterData.cs:99) cannot be put away: say so once.</summary>
    private void UpdateStickyCue(Character c)
    {
        bool sticky = c.data.currentStickyItem != null;
        if (sticky && !wasSticky)
            Haptics.Play(LocalHold.ItemInLeftHand, HapticVocabulary.Rumble(0.35f, 0.2f));
        wasSticky = sticky;
    }

    /// <summary>GUIManager.Grasp (every physics step while a hold lasts, CharacterGrabbing.cs:247-288): the local reach
    /// caught a friend, or a ledge's helping hand caught us. One thump per hold (<see cref="graspOnset"/>), on the
    /// reaching hand, or the off hand when we are the one pulled. Folded into <c>Interaction.HapticDetail</c> Full.</summary>
    public void OnGrasp()
    {
        // Grasp also runs when someone else's reach pulls us (CharacterGrabbing.cs:271-276): a hand's reach counts as
        // caught only when our own reach takes its friend, by the game's test (:252-253).
        var c = Character.localCharacter;
        for (int h = 0; h < 2; h++)
        {
            var who = characters[h];
            if (
                kinds[h] == SocialKind.Reach
                && c != null
                && who != null
                && c.data.isReaching
                && SocialIntent.ReachSees(c.data.lookDirection.N(), (who.Center - c.Center).N())
                && CharacterGrabbing.TargetCanBeHelped(who, c)
            )
                grasped[h] = true;
        }
        // Fed every call, so a hold that started with the cue off is not felt later as a new one.
        bool onset = graspOnset.Hit(Time.time);
        if (!onset || !VRSession.Active || !SocialConfig.Instance.GraspHaptics || !Haptics.Detailed)
            return;
        bool left = HandPick.One(
            kinds[0] == SocialKind.Reach,
            kinds[1] == SocialKind.Reach,
            VRInput.OffHandLeft
        );
        Haptics.Play(left, HapticVocabulary.Thunk());
    }
}
