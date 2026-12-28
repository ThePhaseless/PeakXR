using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Rig;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Social;

/// <summary>
/// Two-body interactions of the local VR player, driven by hand proximity instead of head aim. A grip on a
/// friend, a thorn, a tick or a worn pack selects that target for the game's own interaction (the
/// <c>Interaction.DoInteractableRaycasts</c> result) and holds the game's interact or reach input, so carrying,
/// dropping, eating, thorn removal, pack opening and helping up all run through vanilla code and RPCs; vanilla
/// peers see the normal result. An open palm held out toward a friend in trouble holds the reach with no grip (Core
/// <see cref="PalmReach"/>). Feeding holds the game's use-on-friend while a feedable item is held out to a
/// friend, or aimed at them with the trigger. In kick mode a two-palm shove taps the game's reach (its kick). A grip the game would ignore is refused
/// with a cue (<see cref="SocialIntent"/>). Grips arrive through <see cref="IGripExtension"/> from
/// <c>interact.physical</c>.
/// </summary>
internal sealed class SocialHands : IGripExtension
{
    public static readonly SocialHands Instance = new();

    /// <summary>How near a thorn, tick or stuck item must be, as a share of the reach for a body.</summary>
    private const float SmallShare = 0.5f;

    /// <summary>How far (m) the hand pulls away from a gripped thorn before the game's removal hold starts.</summary>
    private const float PluckPull = 0.08f;

    /// <summary>How long (s) a shove holds the reach button, so the game's FixedUpdate sees it (Character.cs:1243).</summary>
    private const float ShoveTap = 0.1f;

    private readonly SocialKind[] kinds = new SocialKind[2];
    private readonly FreshReset palJump = new();
    private readonly IInteractible[] targets = new IInteractible[2];
    private readonly Character[] characters = new Character[2];
    private readonly ButtonEdge interactEdge = new();
    private readonly ButtonEdge secondaryEdge = new();
    private readonly StruggleGesture struggle = new();
    private readonly ShoveGesture shove = new();

    /// <summary>The friend the held item was for last frame: held out to them, aimed at them or in use on them.</summary>
    private Character feedCandidate;
    private bool wasSticky;

    /// <summary>The game calls Grasp every physics step while a hold lasts: one thump per hold, re-armed after 0.5 s
    /// without one.</summary>
    private readonly OnsetGate graspOnset = new(0.5f);
    private readonly float[] carryAlone = new float[2];
    private readonly float[] pluckFrom = new float[2];
    private readonly bool[] plucking = new bool[2];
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

    /// <summary>The item was held out to <see cref="FeedTarget"/> for the dwell, or the trigger pressed: the player means to
    /// feed.</summary>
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
        palms[h].Release();
        cues[h].Reset();
        if (refusal != DenyReason.None)
        {
            // The grip stays owned (nothing falls through to a grab or the head's interact) and says why; HandsFull
            // points at the free hand. A friend's body is never tinted (D10).
            Affordance.Deny(
                ctx.Left,
                at,
                refusal,
                refusal == DenyReason.HandsFull ? DenyHint.OtherHand(ctx.Left) : default,
                null,
                // Only a worn pack has an angle here.
                refusal == DenyReason.WrongAngle
                    ? HintText.PackFromBehind
                    : null
            );
            return;
        }
        kinds[h] = kind;
        helpableAt[h] = Time.unscaledTime;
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
        // A reach the game never caught on (no GUIManager.Grasp) was called off, unless the open palm goes on with it.
        if (kinds[h] == SocialKind.Reach && !palms[h].Caught && !palms[h].On)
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
                    $"[interact.social] t{Time.unscaledTime:0.00} reach-out {(h == 0 ? "L" : "R")} let go by the grip from {from} (caught {palms[h].Caught})"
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
        for (int h = 0; h < 2; h++)
        {
            palms[h].Release();
            cues[h].Reset();
            caughtNow[h] = false;
        }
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
            // Grip edges, and per frame only while an arm held out at a friend could reach
            // (PhysicalInteraction.HandBusy), so one sphere check is fine: a grip by rock is meant for the wall.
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
        for (int h = 0; h < 2; h++)
        {
            if (caughtNow[h] && palms[h].Catch(Time.unscaledTime))
                cues[h].Reset();
            caughtNow[h] = false;
        }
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
        // The frame after feeding is a release, so the reach starts on the fresh press the game asks for after a feed
        // (reachBlockedUntilPress, Item.cs:1048, Character.cs:554-557).
        bool reaching = c.data.currentItem == null && !fed && (Reaches(0) || Reaches(1));

        bool feeding = false;
        // Nobody is fed through an open menu or wheel: the hand-over starts over once input is back.
        if (active == null && cfg.FeedAtMouth && inputActive)
            feeding = UpdateFeed(c);
        else
            ResetFeed();

        // The friend is the game's pick only while a use runs: at 2 m the ring alone would take every free-hand grip. A hold
        // already running (a lid, a pack) finishes first; a cast once started keeps its friend.
        var interaction = Interaction.instance;
        bool toFriend =
            feeding
            && interaction != null
            && (c.data.currentItem.isUsingSecondary || interaction.currentHeldInteractible == null);
        RaycastTarget = active ?? (toFriend ? FeedTarget : null);
        FeedReady = feeding;
        // A grip meanwhile is spent: on a passed-out friend it would start the carry (Interaction.cs:109-124).
        if (toFriend && input.interactIsPressed)
            interaction.readyToInteract = false;

        interactEdge.Update(active != null, dt);
        input.interactWasPressed |= interactEdge.Pressed;
        input.interactIsPressed |= interactEdge.Held;
        input.interactWasReleased |= interactEdge.Released;
        if (active != null)
            HoldProgress(activeHand == 0, active);
        else if (feeding && c.data.currentItem != null && c.data.currentItem.isUsingSecondary)
            Affordance.Progress(LocalHold.ItemInLeftHand, c.data.currentItem.progress);

        UpdateShove(c, cfg, dt);
        bool press = toFriend && HandOver.Presses(interaction.currentHovered, FeedTarget);
        secondaryEdge.Update(reaching || press || shoveHold > 0f, dt);
        fed = feeding;
        input.useSecondaryWasPressed |= secondaryEdge.Pressed;
        input.useSecondaryIsPressed |= secondaryEdge.Held;
        input.useSecondaryWasReleased |= secondaryEdge.Released;

        UpdateStruggle(c, input, cfg, dt);
        UpdateStickyCue(c);
        UpdateReachCue(c, 0, inputActive);
        UpdateReachCue(c, 1, inputActive);
        UpdateReachOut(c, cfg, inputActive);
        UpdatePalJump(c, cfg);
    }

    /// <summary>
    /// A hand reaches for a friend in trouble and the game cannot catch them (<see cref="ReachOut.Verdict"/>: hands full,
    /// too far, or the look past its cone, which every client tests, CharacterGrabbing.cs:252-253): the reason once at the
    /// hand, with what would work, when <see cref="ReachCue"/> says. Also after a catch, as a look that leaves the friend
    /// lets them go. In real seconds, held while input is blocked. Local only.
    /// </summary>
    private void UpdateReachCue(Character c, int h, bool active)
    {
        if (!Reaches(h))
            return;
        var who = ReachTarget(h);
        if (who == null || who.refs.view == null)
            return;
        var why =
            active && CharacterGrabbing.TargetCanBeHelped(who, c)
                ? ReachVerdict(c, who)
                : DenyReason.None;
        if (!cues[h].Step(who.refs.view.ViewID, why, Time.unscaledDeltaTime, Time.unscaledTime))
            return;
        bool left = h == 0;
        Affordance.Deny(
            left,
            HandAt(left, who.Center),
            why,
            why switch
            {
                DenyReason.HandsFull => DenyHint.OtherHand(left),
                DenyReason.OutOfReach => DenyHint.Range(
                    c.Center,
                    who.Center,
                    SocialIntent.ReachRange
                ),
                _ => DenyHint.At(who.Center),
            }
        );
    }

    private static DenyReason ReachVerdict(Character c, Character who) =>
        ReachOut.Verdict(
            c.data.currentItem != null,
            c.data.lookDirection.N(),
            (who.Center - c.Center).N()
        );

    // ------------------------------------------------------------------ reach out (#70, #451)

    private readonly PalmReach[] palms = { new(), new() };
    private readonly ReachCue[] cues = { new(), new() };
    private readonly DenyReason[] reachOutWhy = new DenyReason[2];
    private readonly Vector3[] reachShoulder = new Vector3[2];
    private readonly Character[] reachOutChar = new Character[2];
    private readonly float[] trackedAt = new float[2];

    /// <summary>A physics step since the last <see cref="Tick"/> caught this hand's friend (<see cref="OnGrasp"/>). Stamped
    /// there: Unity's physics clock can fall behind the frame clock the reach is timed by.</summary>
    private readonly bool[] caughtNow = new bool[2];

    /// <summary>When the friend of a closed hand's reach last needed help (<see cref="Validate"/>).</summary>
    private readonly float[] helpableAt = new float[2];

    /// <summary><see cref="Reaches"/> as last noted (<see cref="NoteReach"/>), and for whom.</summary>
    private readonly bool[] reachOn = new bool[2];
    private readonly Character[] reachOf = new Character[2];

    /// <summary>The last frame held the game's use-on-friend for a feed.</summary>
    private bool fed;

    /// <summary>On a wall, rope, vine or hanging from a handle: the open palm is off (the touch path still works).</summary>
    private static bool Climbing(Character c) =>
        c.data.isClimbing
        || c.data.isRopeClimbing
        || c.data.isVineClimbing
        || c.data.currentClimbHandle != null;

    /// <summary>The friend this hand's open palm is on, reaching or about to; null none.</summary>
    internal Character ReachOutFriend(bool left) => reachOutChar[left ? 0 : 1];

    /// <summary>Why the game's reach would not catch <see cref="ReachOutFriend"/>, or None.</summary>
    internal DenyReason ReachOutWhy(bool left) => reachOutWhy[left ? 0 : 1];

    /// <summary>The estimated shoulder the arm line starts from (tracking space).</summary>
    internal Vector3 ReachOutShoulder(bool left) => reachShoulder[left ? 0 : 1];

    /// <summary>This hand would reach for <paramref name="who"/> as it is now, were they in trouble: its palm
    /// (<see cref="PalmReach.WouldStart"/>), or its fist from a reach before, wherever the arm is (<see cref="Reaches"/>).</summary>
    internal bool HeldOutTo(Character who, bool left)
    {
        if (kinds[left ? 0 : 1] == SocialKind.Reach)
            return true;
        var shoulder = Shoulder(left);
        var hand = VRInput.Hand(left).Position.N();
        var palm = Palm(left);
        return PalmReach.WouldStart(
            shoulder,
            hand,
            palm,
            OffDegrees(who, VRRig.Instance, shoulder, hand, palm, caught: false)
        );
    }

    /// <summary>This hand's open palm is a reach now.</summary>
    internal bool ReachingOut(bool left) => palms[left ? 0 : 1].On;

    /// <summary>This hand holds the game's reach: its palm, or its fist until a second after that friend last needed
    /// help. The fist takes them back if they need help again while it is still closed.</summary>
    private bool Reaches(int h) =>
        palms[h].On
        || (kinds[h] == SocialKind.Reach && PalmReach.InTrouble(helpableAt[h], Time.unscaledTime));

    /// <summary>The friend this hand reaches for: its fist's, else its palm's.</summary>
    private Character ReachTarget(int h) =>
        kinds[h] == SocialKind.Reach ? characters[h] : reachOutChar[h];

    /// <summary>This hand reaches and the game caught that friend within the last second: nothing else takes the
    /// hand.</summary>
    internal bool HoldsFriend(bool left)
    {
        int h = left ? 0 : 1;
        return Reaches(h) && palms[h].Holds(Time.unscaledTime);
    }

    /// <summary>This arm reaches straight at the friend, past an item the other hand holds (#149,
    /// <see cref="PalmReach.PassDegrees"/>).</summary>
    internal bool ReachingPast(bool left)
    {
        int h = left ? 0 : 1;
        var who = reachOutChar[h];
        var rig = VRRig.Instance;
        return palms[h].On
            && who != null
            && rig != null
            && rig.Origin != null
            && ArmDegrees(who, rig, reachShoulder[h].N(), VRInput.Hand(left).Position.N())
                <= PalmReach.PassDegrees;
    }

    /// <summary>A fist closing now holds the friend this hand reaches for (<see cref="PalmReach.TakesClench"/>). The press
    /// runs before this frame's <see cref="Tick"/>, so the climb gate is asked again.</summary>
    internal bool TakesClench(Character c, bool left, bool gesture)
    {
        int h = left ? 0 : 1;
        return c.data.currentItem == null
            && kinds[h] == SocialKind.None
            && !Climbing(c)
            && PalmReach.TakesClench(
                palms[h].On,
                HoldsFriend(left),
                c.data.isGrounded,
                c.data.sinceGrounded,
                gesture
            );
    }

    /// <summary>The fist <see cref="TakesClench"/> answered for: the flat game's held button on that friend, until the hand
    /// opens (<see cref="EndPress"/>).</summary>
    internal void BeginClench(bool left)
    {
        int h = left ? 0 : 1;
        kinds[h] = SocialKind.Reach;
        characters[h] = reachOutChar[h];
        targets[h] = null;
        helpableAt[h] = Time.unscaledTime;
        cues[h].Reset();
    }

    /// <summary>A grip here only helps up the friend it touches: no rival to an open palm's reach for them.</summary>
    internal static bool TouchReach(in GripHookContext ctx) =>
        Find(
            ctx.Character,
            ctx.HandPosition,
            new PackYield(ctx),
            out var kind,
            out _,
            out _,
            out var refusal,
            out _
        )
        && kind == SocialKind.Reach
        && refusal == DenyReason.None;

    /// <summary>Both palms off. A closed hand's reach, the last catch and the cues' waits stay.</summary>
    private void ResetReachOut()
    {
        for (int h = 0; h < 2; h++)
        {
            palms[h].Reset();
            reachOutChar[h] = null;
            reachOutWhy[h] = DenyReason.None;
            NoteReach(h, "off (climbing, kick mode, passed out, input blocked or the setting)");
        }
    }

    /// <summary>
    /// An open palm held out toward a friend the game would let you help (CharacterGrabbing.TargetCanBeHelped, :293) is the
    /// game's own reach, which catches them up to 4 m along the look (CharacterGrabbing.Reach, :247-280). Core
    /// <see cref="PalmReach"/> holds the rules, from a shoulder under the tracked head, turned with the head. Never while
    /// climbing, in kick mode, passed out or with input blocked; nothing new goes on the wire.
    /// </summary>
    private void UpdateReachOut(Character c, SocialConfig cfg, bool active)
    {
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
        float now = Time.unscaledTime; // the reach's dwells are the player's, in real seconds
        for (int h = 0; h < 2; h++)
        {
            bool left = h == 0;
            ref var state = ref VRInput.Hand(left);
            var reach = palms[h];
            // With an item in hand the game has let go (CharacterGrabbing.CanGrab).
            if (d.currentItem != null)
                reach.Release();
            if (state.Tracked)
                trackedAt[h] = now;
            else if (reach.On && now - trackedAt[h] <= PalmReach.TrackingBlip)
                continue;
            var shoulder = ReachOut.Shoulder(neck, yaw, left);
            reachShoulder[h] = shoulder.U();
            // Any hand on a pointed pack's wheel yields (#71, #79, #257), but not one that holds a friend: the pull
            // brings the pack they wear within the wheel's reach.
            bool packPoint =
                !HoldsFriend(left)
                && (
                    Inventory.PackPanel.Instance.PointHand == h
                    || Inventory.PackPanel.Instance.HoldsPointed(h)
                );
            string yields =
                !state.Tracked ? "hand untracked"
                : packPoint ? "pack wheel"
                : d.currentItem != null && LocalHold.ItemInLeftHand == left ? "item in this hand"
                : kinds[h] is not (SocialKind.None or SocialKind.Reach) ? "the grip took something"
                : null;
            if (yields != null)
                reach.Reset();
            else if (StepReach(c, rig, h, shoulder, now))
                yields = "something at the hand";
            var friend = Resolve(reach.Friend);
            reachOutChar[h] = friend;
            reachOutWhy[h] = friend == null ? DenyReason.None : ReachVerdict(c, friend);
            NoteReach(h, yields);
        }
    }

    /// <summary>One hand's <see cref="PalmReach"/> frame over every friend within <see cref="ReachOut.SearchRange"/>; true
    /// when something nearer takes the hand.</summary>
    private bool StepReach(
        Character c,
        VRRig rig,
        int h,
        System.Numerics.Vector3 shoulder,
        float now
    )
    {
        bool left = h == 0;
        ref var state = ref VRInput.Hand(left);
        var reach = palms[h];
        var hand = state.Position.N();
        var palm = Palm(left);
        bool holds = HoldsFriend(left);
        bool near = false;
        const float searchSq = ReachOut.SearchRange * ReachOut.SearchRange;
        reach.Begin();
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
            if (sq > searchSq)
                continue;
            int id = ch.refs.view.ViewID;
            bool current = id == reach.Friend;
            bool helpable = CharacterGrabbing.TargetCanBeHelped(ch, c);
            if (!helpable && !current)
                continue;
            float off = OffDegrees(ch, rig, shoulder, hand, palm, caught: holds && current);
            near |= off <= PalmReach.HoldDegrees;
            reach.Offer(
                id,
                off,
                sq <= SocialIntent.ReachRange * SocialIntent.ReachRange,
                helpable,
                now
            );
        }
        // Last: it casts and walks the grip extensions.
        bool busy =
            near
            && !holds
            && kinds[h] != SocialKind.Reach
            && PalmReach.MayBeBusy(shoulder, hand, palm)
            && PhysicalInteraction.HandBusy(c, left, out _);
        reach.Step(
            shoulder,
            hand,
            palm,
            state.Grip < ReachOut.OpenGrip && state.Trigger < ReachOut.OpenGrip,
            state.Velocity.magnitude,
            busy,
            now
        );
        return busy;
    }

    /// <summary>Where the palm faces (tracking space, unit).</summary>
    private static System.Numerics.Vector3 Palm(bool left) =>
        UnityQuat.Rotate(VRInput.Hand(left).Rotation.N(), GripFrame.Palm(left));

    /// <summary>The smallest <see cref="PalmReach.FacingDegrees"/> over the friend's centre and hands.</summary>
    private static float OffDegrees(
        Character ch,
        VRRig rig,
        System.Numerics.Vector3 shoulder,
        System.Numerics.Vector3 hand,
        System.Numerics.Vector3 palm,
        bool caught
    )
    {
        float best = Off(ch.Center);
        var parts = ch.refs.ragdoll.partDict;
        if (parts.TryGetValue(BodypartType.Hand_L, out var l))
            best = Mathf.Min(best, Off(l.transform.position));
        if (parts.TryGetValue(BodypartType.Hand_R, out var r))
            best = Mathf.Min(best, Off(r.transform.position));
        return best;

        float Off(Vector3 world) =>
            PalmReach.FacingDegrees(
                shoulder,
                hand,
                palm,
                rig.Origin.InverseTransformPoint(world).N(),
                caught
            );
    }

    /// <summary>The arm line's angle alone: the arm's own direction stands in for the palm.</summary>
    private static float ArmDegrees(
        Character ch,
        VRRig rig,
        System.Numerics.Vector3 shoulder,
        System.Numerics.Vector3 hand
    ) =>
        OffDegrees(
            ch,
            rig,
            shoulder,
            hand,
            System.Numerics.Vector3.Normalize(hand - shoulder),
            caught: false
        );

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

    /// <summary>The edges of <see cref="Reaches"/>: one log line when a reach starts and one when it ends, with every
    /// measure, so a session log shows what ended it (#451), and a fresh <see cref="ReachCue"/> for an open palm.</summary>
    /// <param name="yields">What took the hand from the palm, or null.</param>
    private void NoteReach(int h, string yields)
    {
        bool on = Reaches(h);
        if (on == reachOn[h])
            return;
        reachOn[h] = on;
        if (on)
        {
            reachOf[h] = ReachTarget(h);
            if (kinds[h] == SocialKind.None)
                cues[h].Begin();
        }
        var who = reachOf[h];
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        string what = on ? "started" : "ended: " + (yields ?? "the friend is gone");
        string measures = "";
        if (
            who != null
            && who.refs.ragdoll != null
            && who.refs.view != null
            && c != null
            && rig != null
            && rig.Origin != null
        )
        {
            bool left = h == 0;
            var shoulder = reachShoulder[h].N();
            var hand = VRInput.Hand(left).Position.N();
            var palm = Palm(left);
            float stretch = ReachOut.Stretch(shoulder, hand, PalmReach.Arm);
            bool helpable = CharacterGrabbing.TargetCanBeHelped(who, c);
            if (!on)
                what =
                    "ended: "
                    + (
                        kinds[h] == SocialKind.Reach ? "the friend needs no help"
                        : yields != null ? yields
                        : stretch < PalmReach.MinStretch - ReachOut.StretchExit ? "hand drawn back"
                        : PalmReach.Hangs(shoulder, hand, palm) ? "the arm hangs"
                        : !helpable ? "the friend needs no help"
                        : "palm or arm turned away, or the friend too far"
                    );
            // The palm's own direction in place of the arm gives the palm's angle alone.
            measures = System.FormattableString.Invariant(
                $"; player {who.refs.view.OwnerActorNr}, palm {OffDegrees(who, rig, shoulder, shoulder + palm, palm, false):0} deg off, arm {ArmDegrees(who, rig, shoulder, hand):0} deg off, stretch {stretch:0.00}, {Vector3.Distance(who.Center, c.Center):0.0} m away, helpable {helpable}, caught {palms[h].Caught}, fist {kinds[h] == SocialKind.Reach}"
            );
        }
        Plugin.Log.LogInfo(
            System.FormattableString.Invariant(
                $"[interact.social] t{Time.unscaledTime:0.00} reach-out {(h == 0 ? "L" : "R")} {what}{measures}"
            )
        );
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

    /// <summary>Last <c>CharacterInput.Sample</c> postfix: while the item is held out to a friend, or aimed at them, its
    /// trigger is the hand-over's, so it must not also start the item's own use (eating it yourself, usePrimary).</summary>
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
                        HintText.GiveUpFistsClosed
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
                        GiveUpHold.TriggersHint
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
        if (carryText == null || carryTextFor != who)
        {
            carryTextFor = who;
            carryText =
                $"{LocalizedText.GetText("CARRY").Replace("#", who.characterName)}\n{HintText.TakeHold}";
        }
        // Once per grip, once shown: latched until this hand stops being the only one on them. A plate the cue budget
        // held back (another hand's refusal, a recent coach) is asked again next frame.
        if (
            Affordance.Inform(
                h != 0,
                spot,
                DenyReason.Coach,
                DenyHint.At(spot),
                Affordance.Hints ? carryText : null
            )
        )
            carryAlone[h] = float.NegativeInfinity;
    }

    private string carryText;
    private Character carryTextFor;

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
        // A reach holds with the grip, up to a second after the friend last needed help (PalmReach.InTrouble), and returns
        // with them: one who stops climbing for a moment under the pull is caught again with no new grip (#451).
        if (
            !gone
            && kinds[h] == SocialKind.Reach
            && CharacterGrabbing.TargetCanBeHelped(who, Character.localCharacter)
        )
            helpableAt[h] = Time.unscaledTime;
        if (gone)
        {
            if (kinds[h] == SocialKind.Reach)
                Plugin.Log.LogInfo(
                    System.FormattableString.Invariant(
                        $"[interact.social] t{Time.unscaledTime:0.00} reach-out {(h == 0 ? "L" : "R")} cleared: the friend is gone (caught {palms[h].Caught})"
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
    /// Feed or heal as a hand-over (<see cref="HandOver"/>, #415): the item held out to a friend's drawn mouth, or a healing
    /// item to their chest (<see cref="Spot"/>), for <see cref="HandOver.Dwell"/>, or the holding hand's trigger pressed
    /// there or with that hand aimed at them within the game's reach, holds the game's use-on-friend
    /// (Item.StartUseSecondary, Item.cs:977, its cast and ring). A plate over the spot says so and fills
    /// (<see cref="HintSlot.Friend"/>), whatever <c>UI.ActionHints</c> says, but only when the item is held out, its trigger
    /// would otherwise use it on the player, or the use has begun (<see cref="FriendHint"/>): food at rest beside a friend,
    /// or only pointed at them, says nothing.
    /// <list type="bullet">
    /// <item>The item is measured where the controller holds it, and the friend is the one the player looks at
    /// (<see cref="FriendChoice"/>), or the one the holding hand aims at.</item>
    /// <item>Passing close never spends one: the hold wants the hand raised or out (<see cref="HandOver.HeldOut"/>), and
    /// the hand, the feeder and the friend nearly still (#93, #119, #147). A friend's copy has a live velocity: their own
    /// client's <c>averageVelocity</c> arrives in every sync package (CharacterSyncer.cs:116-117).</item>
    /// <item>The player comes first: a use of their own, the item on their own body, and their own slot or pack in reach
    /// (<see cref="HandOver.YieldsToOwnSlot"/>) win. An item whose bare trigger does something of its own keeps that
    /// trigger at rest beside a friend.</item>
    /// <item>From behind them (<see cref="FeedZone.FeederBehind"/>) it says WrongAngle, and an item they cannot take, or a
    /// bot (CharacterInteractible.cs:90, :128), CantUse: once a visit and once a press (#112).</item>
    /// <item>An item that kills the friend, would petrify the feeder, or does something on the trigger waits for the
    /// trigger (<see cref="HandOver.SqueezeOnly"/>).</item>
    /// </list>
    /// </summary>
    private bool UpdateFeed(Character c)
    {
        var item = c.data.currentItem;
        var rig = VRRig.Instance;
        var interaction = Interaction.instance;
        if (item == null || rig == null || rig.Head == null || interaction == null)
        {
            handOver.Served(stillThere: false);
            ResetFeed();
            return false;
        }
        bool left = LocalHold.ItemInLeftHand;
        var hand = rig.Hand(left);
        bool handStill = feedHand.Update(Interact.Physical.HeldGestures.RestPoint(left));
        // Healing items go on the body (interact.items PressToBody), food at the mouth.
        bool chest =
            Interact.Physical.ItemGestures.StatusItem
            && Interact.Physical.ItemGesturesConfig.Instance.PressToBody;
        var last = feedCandidate;
        bool ours = FeedState == HandOverState.Apply;
        if (ours && item.isUsingSecondary && item.finishedCast)
        {
            // The game keeps a finished feed going until its button is let go (Item.FinishCastSecondary, Item.cs:1034-1058).
            handOver.Finish();
            servedItem = item;
            servedFriend = last;
        }
        // By distance alone: a glance off the chest ends the hand-over, and the look back must not spend a second use.
        handOver.Served(
            servedFriend != null
                && ReferenceEquals(item, servedItem)
                && FeedGap(item, Spot(servedFriend, chest)) <= HandOver.ExitRadius
        );
        bool applying =
            handOver.Applying
            && last != null
            && !last.data.dead
            && last.gameObject.activeInHierarchy;
        // Read next frame by the eat route, MouthHint and RefusalContext, so set whoever is the target (#359). A feed under
        // way, this hand's or the other's by look, keeps your own mouth from biting it off.
        OffersFood = item.canUseOnFriend && (applying || item.isUsingSecondary);
        shortSpot = null;
        bool wasOffered = offered;
        offered = false;
        // A use of your own, the item on your own body, or the off hand's feed by look, is left alone.
        if (
            !applying
            && (
                (item.isUsingSecondary && !ours)
                || item.isUsingPrimary
                || PhysicalInteraction.PrimaryAtMouth
                || Interact.Physical.GestureRequests.PrimaryHeld
                || (
                    Interact.Physical.HeldGestures.AtBody
                    && Interact.Physical.HeldGestures.HandAtBody
                )
            )
        )
        {
            EndHandOver();
            return false;
        }
        heldOut = HandOver.HeldOut(Shoulder(left), VRInput.Hand(left).Position.N(), heldOut);
        var ownMouth = Interact.Physical.HeldGestures.OwnMouth(rig.Head);
        // World units, like the friend's gap it is compared with; a bandage has no business at your mouth.
        float own = chest
            ? float.PositiveInfinity
            : Vector3.Distance(
                Interact.Physical.ItemGestures.MouthContact(item, hand, left, ownMouth),
                ownMouth
            );
        // The hand has to be up there too, as for a bite: an apple is so big that from the chest its edge is 0.17 m from
        // your lips, and the aim would then never find a friend.
        bool atOwnLips =
            !applying
            && own < RealScale.World(Interact.Physical.HeldGestures.AwayFromMouth)
            && Interact.Physical.HeldGestures.HandToEyes(left) <= HeadUseReach.FoodEnter;
        float reach = interaction.distance;
        Character held;
        if (!applying)
            held = HeldTo(c, item, rig.Head, chest, own, reach, wasOffered);
        else
            held = FeedGap(item, Spot(last, chest)) <= HandOver.ExitRadius ? last : null;
        var aimed =
            atOwnLips || !item.canUseOnFriend ? null : AimedFriend(c, rig, left, chest, reach);
        var ownHead = PartPosition(c, BodypartType.Head, c.Center);
        // The aim wins, unless the friend it finds could not take the item from here: that offer is not theirs.
        if (held != null && aimed != null && aimed != held && !Takes(item, aimed, ownHead))
            aimed = null;
        var who =
            applying ? last
            : aimed != null ? aimed
            : held;
        if (who == null)
        {
            EndHandOver();
            return false;
        }
        // A hold never carries over from one friend to the next.
        if (who != last)
            handOver.EndZone();
        if (who != servedFriend)
            handOver.Served(stillThere: false);
        feedCandidate = who;
        bool trigger = VRInput.Hand(left).Trigger > HandOverTrigger;
        bool canTake = CanTake(item, who);
        bool usable = applying ? canTake : Takes(item, who, ownHead);
        bool behind = canTake && !usable;
        friendRefusal =
            usable ? DenyReason.None
            : behind ? DenyReason.WrongAngle
            : DenyReason.CantUse;
        bool petrifies = !KillsWhenFed(item) && FeedSqueezeOnly(c, item, who);
        handOver.SqueezeOnly =
            petrifies
            || KillsWhenFed(item)
            || Interact.Physical.ItemGestures.UseOf(item)
                is UseGesture.Inflate
                    or UseGesture.Activate
                    or UseGesture.Commune;
        var panel = Inventory.PackPanel.Instance;
        bool onOwnSlot =
            Inventory.BodyInventory.Instance.TakesHeld(c, left) || panel.WouldPut(left);
        // From behind, an item on its way to their pack's wheel is no try at feeding them.
        bool onWheel = panel.PointHand >= 0 || panel.WouldPut(left);
        float feederSpeed = LevelSpeed(c);
        float friendSpeed = LevelSpeed(who);
        var state = HandOver.YieldsToOwnSlot(usable, trigger, onOwnSlot)
            ? handOver.Yield()
            : handOver.Update(
                held == who,
                trigger,
                usable,
                !canTake && item.CanUsePrimary(),
                Time.unscaledDeltaTime, // the hand-over's dwells are the player's, in real seconds
                held == who
                    && offered
                    && !(behind && onWheel)
                    && handStill
                    && HandOver.Still(feederSpeed, friendSpeed),
                canTake,
                aimed == who
            );
        FeedState = state;
        var spot = Spot(who, chest);
        float gap = FeedGap(item, spot);
        // Held out to them, not to another friend while the hand aims at this one.
        bool shown = FriendHint.Shows(state, held == who && offered, OwnTrigger(item));
        if (!feedVisit.Open)
            feedVisitItem = item.name;
        feedVisit.Note(
            state,
            held == who,
            aimed == who,
            offered || applying,
            shown,
            trigger,
            handStill,
            onOwnSlot,
            feederSpeed,
            friendSpeed,
            gap,
            Time.unscaledDeltaTime, // the visit's times, on the hand-over's clock
            handOver.RefusedBy
        );
        if (handOver.RefusedBy != HandOverRefusal.None)
            feedRefusals[(int)handOver.RefusedBy]++;
        if (usable && state is HandOverState.Hint or HandOverState.Apply)
            FeedTarget = who.refs.interactible;
        if (state != HandOverState.Apply)
            feedLogged = false;
        switch (state)
        {
            case HandOverState.Hint:
                if (!shown)
                    return false;
                // An item outside its own feed window (the dagger from the front) warns before the trigger: the Raycasts
                // postfix says so only once it is pressed.
                if (
                    handOver.SqueezeOnly
                    && item.overrideFeedAngle
                    && FeedTarget != null
                    && !FeedTarget.IsInteractible(c)
                )
                {
                    ParityFeedback.Denied(left, spot, ParityFeedback.WrongAngle);
                    Affordance.Hover(
                        left,
                        spot,
                        DenyReason.WrongAngle,
                        text: ParityFeedback.SideText(item),
                        say: true
                    );
                    return false;
                }
                // A red warning, not the navy plate.
                if (petrifies)
                {
                    Affordance.Hover(
                        left,
                        spot,
                        DenyReason.WouldPetrify,
                        DenyHint.At(spot),
                        HintText.FeedPetrifies,
                        say: true
                    );
                    return false;
                }
                FriendPlate(item, who, spot, 0f);
                return false;
            case HandOverState.Refuse:
                if (behind)
                    Affordance.DenyAtHand(
                        left,
                        DenyReason.WrongAngle,
                        DenyHint.At(spot),
                        item,
                        ParityFeedback.SideText(item)
                    );
                else
                    Affordance.Deny(left, item.Center(), DenyReason.CantUse, default, item);
                return false;
            case HandOverState.Apply:
                FriendPlate(item, who, spot, item.isUsingSecondary ? item.castProgress : 0f);
                LogApplied(who, item, left, gap, held == who, feederSpeed, friendSpeed);
                return FeedTarget != null;
            default:
                return false;
        }
    }

    /// <summary>The friend's plate this frame: the game's own words for the item on them, and how to give it. Once the hold
    /// or the cast fills, one bar runs over both.</summary>
    private void FriendPlate(Item item, Character who, Vector3 spot, float cast)
    {
        var key = (item, who, handOver.SqueezeOnly);
        if (friendText == null || key != friendTextFor)
        {
            friendTextFor = key;
            friendText =
                $"{who.refs.interactible.GetItemPrompt(item)}\n{(handOver.SqueezeOnly ? HintText.GiveTrigger : HintText.GiveHold)}";
        }
        float fill = handOver.Fill(cast, item.totalSecondaryUsingTime);
        HintPlates.Show(
            HintSlot.Friend,
            friendText,
            spot,
            HintPlates.SpotRadius,
            fill > 0f ? fill : -1f
        );
    }

    private string friendText;
    private (Item Item, Character Friend, bool SqueezeOnly) friendTextFor;

    /// <summary>The friend the item is held out to (<see cref="FriendChoice"/>): they are in view and the item is in their
    /// zone, nearer their mouth than your own. Sets <see cref="offered"/>, and <see cref="OffersFood"/> and
    /// <see cref="shortSpot"/> also when it returns nobody.</summary>
    /// <param name="own">The item from your own mouth (world units); infinite for the chest.</param>
    /// <param name="reach">How far a spot may be from the eye.</param>
    /// <param name="wasOffered">The item was held out last frame.</param>
    private Character HeldTo(
        Character self,
        Item item,
        Transform head,
        bool chest,
        float own,
        float reach,
        bool wasOffered
    )
    {
        var last = feedCandidate;
        var eye = head.position;
        var all = Character.AllCharacters;
        choice.Clear();
        for (int i = 0; i < all.Count; i++)
        {
            var ch = all[i];
            if (!Other(ch, self))
                continue;
            var at = Spot(ch, chest);
            if (Vector3.Distance(eye, at) > reach)
                continue;
            bool kept = ReferenceEquals(ch, last);
            // The face counts for the chest too: who you look at is a matter of faces, and a farther chest is nearer the view.
            float look = HandOver.OffView(eye.N(), head.forward.N(), at.N(), Face(ch, at).N());
            if (kept)
                look -= HandOver.ViewKeep;
            if (look > HandOver.ViewDegrees)
                continue;
            bool near = FeedGap(item, at) <= (kept ? HandOver.ExitRadius : HandOver.Radius);
            choice.Add(i, look, near);
            // Whoever is chosen, and however near your own mouth it is (#359).
            if (near && CanTake(item, ch))
                OffersFood = true;
        }
        if (choice.Friend < 0)
            return null;
        var who = all[choice.Friend];
        var spot = Spot(who, chest);
        // The chest, and a friend on the ground, are under your shoulder: there the look says what the hand's height cannot.
        offered =
            heldOut
            || (
                (chest || who.data.fullyPassedOut)
                && HandOver.OffView(
                    eye.N(),
                    head.forward.N(),
                    spot.N(),
                    (chest ? spot : Face(who, spot)).N()
                )
                    <= HandOver.OfferLook
                        + (wasOffered && ReferenceEquals(who, last) ? HandOver.ViewKeep : 0f)
            );
        // At rest beside them a bandage, compass or balloon keeps its own trigger, and an item they cannot take its own
        // refusal (a piton's NoWall).
        if (!offered && (OwnTrigger(item) || !CanTake(item, who)))
            return null;
        if (FeedGap(item, spot) < own)
            return who;
        if (CanTake(item, who))
            shortSpot = spot;
        return null;
    }

    /// <summary>The item's bare trigger does something of its own: a healing item, balloon, compass or amulet, and food
    /// while <c>TriggerEats</c> is on.</summary>
    private static bool OwnTrigger(Item item) =>
        item.CanUsePrimary()
        && ItemUse.Trigger(
            Interact.Physical.ItemGestures.UseOf(item),
            Interact.Physical.ItemGesturesConfig.Instance.TriggerEats
        ) == TriggerUse.Use;

    /// <summary>The game's pick is being asked for the holding hand's aim: the two looks need not face each other then
    /// (<see cref="SocialPatches.FeedAngle"/>); <see cref="UpdateFeed"/> judges the side itself.</summary>
    internal bool Picking { get; private set; }

    /// <summary>The game's own pick along the holding hand's aim, whichever way the two players look.</summary>
    internal IInteractible AimPick(VRRig rig, bool left)
    {
        Picking = true;
        try
        {
            return PhysicalInteraction.PickFrom(rig, left, out _);
        }
        finally
        {
            Picking = false;
        }
    }

    /// <summary>The friend the holding hand points at within <paramref name="reach"/> of the eye, by the game's own pick along
    /// that hand's aim (its line of sight, its tolerance). Sets <see cref="shortSpot"/> for one out of reach.</summary>
    private Character AimedFriend(Character self, VRRig rig, bool left, bool chest, float reach)
    {
        var aim = rig.Aim(left);
        if (aim == null || !VRInput.Hand(left).Tracked)
            return null;
        var eye = rig.Head.position;
        // The pick's sphere answers a little past the game's reach: nobody that near, no cast.
        bool any = false;
        var all = Character.AllCharacters;
        for (int i = 0; i < all.Count && !any; i++)
            any =
                Other(all[i], self)
                && Vector3.Distance(eye, Spot(all[i], chest)) <= reach + PickPast;
        if (!any)
            return null;
        var pick = AimPick(rig, left);
        // A worn pack, a thorn or a tick is its own target on a friend's body: aimed at, it is that friend.
        var at = pick is Object o && o != null ? pick.GetTransform() : null;
        var ch = at != null ? at.GetComponentInParent<Character>() : null;
        if (!Other(ch, self))
            return null;
        var spot = Spot(ch, chest);
        // That sphere starts around the hand and answers a friend well beside its aim (Interaction.cs:249): the aim must be
        // on them.
        if (!HandOver.AimedAt(aim.position.N(), aim.forward.N(), spot.N(), ch.Center.N()))
            return null;
        if (Vector3.Distance(eye, spot) <= reach)
            return ch;
        if (!chest)
            shortSpot = spot;
        return null;
    }

    /// <summary>How far (world units) past its reach the game's pick can still answer a friend (Interaction.cs:249).</summary>
    private const float PickPast = 1f;

    /// <summary>Another living character with a body here.</summary>
    private static bool Other(Character ch, Character self) =>
        ch != null
        && ch != self
        && !ch.data.dead
        && ch.gameObject.activeInHierarchy
        && ch.refs.ragdoll != null;

    /// <summary>The game lets <paramref name="ch"/> take the item. It feeds no bot (CharacterInteractible.IsInteractible,
    /// CharacterInteractible.cs:128).</summary>
    private static bool CanTake(Item item, Character ch) =>
        item.canUseOnFriend && ch.refs.interactible != null && !ch.isBot;

    /// <summary><see cref="CanTake"/>, from where the feeder's head is.</summary>
    private static bool Takes(Item item, Character ch, Vector3 ownHead) =>
        CanTake(item, ch) && !(Gated(item, ch) && FeedZone.FeederBehind(OffFront(ch, ownHead)));

    /// <summary>The holding hand's shoulder (tracking space, real metres), as reach-out has it, but on the fixed neck: the
    /// <c>Avatar.NeckDrop</c> setting must not move the held-out limits.</summary>
    internal static System.Numerics.Vector3 Shoulder(bool left)
    {
        var rot = VRInput.HeadRotation.N();
        return ReachOut.Shoulder(
            HeadNeck.Point(VRInput.HeadPosition.N(), rot, BodySlotLayout.NeckFromHead, 1f),
            BodySlotLayout.HeadYawDeg(rot),
            left
        );
    }

    private bool feedLogged;

    private readonly HandOverVisit feedVisit = new();
    private string feedVisitItem;

    /// <summary>What the hand-over did this frame (self-test).</summary>
    internal HandOverState FeedState { get; private set; }

    /// <summary>The hold's dwell finished this visit (self-test #224).</summary>
    internal bool FeedDwellReached => handOver.DwellReached;

    /// <summary>Refusals so far, by the rule that gave them (<see cref="HandOver.RefusedBy"/>). Never reset: the self-test compares two readings (#112).</summary>
    private readonly int[] feedRefusals = new int[3];

    internal int FeedRefusals(HandOverRefusal by) => feedRefusals[(int)by];

    private static float LevelSpeed(Character ch)
    {
        var v = ch.data.avarageVelocity;
        return new Vector2(v.x, v.z).magnitude;
    }

    /// <summary>Once per hand-over, as it applies: what started it, and where everyone was.</summary>
    private void LogApplied(
        Character friend,
        Item item,
        bool left,
        float gap,
        bool held,
        float feederSpeed,
        float friendSpeed
    )
    {
        if (feedLogged)
            return;
        feedLogged = true;
        var c = Character.localCharacter;
        Plugin.Log.LogInfo(
            System.FormattableString.Invariant(
                $"[interact.social] hand-over applies: {item.name} {gap:0.00} m from the spot, {(held ? "held out" : "aimed")}, trigger {VRInput.Hand(left).Trigger:0.00}, feeder {feederSpeed:0.00} m/s, friend {friendSpeed:0.00} m/s, the player {OffFront(friend, PartPosition(c, BodypartType.Head, c.Center)):0} deg off their front"
            )
        );
    }

    /// <summary>Trigger value that counts as the hand-over squeeze.</summary>
    private const float HandOverTrigger = 0.6f;

    private readonly HandOver handOver = new();
    private readonly FriendChoice choice = new();
    private readonly HandStill feedHand = new();

    /// <summary>The item and friend of the last finished cast (<see cref="HandOver.Served"/>).</summary>
    private Item servedItem;
    private Character servedFriend;

    /// <summary>The item is held out to <see cref="feedCandidate"/>, not at rest beside them: by the hand
    /// (<see cref="heldOut"/>) or, for the chest and a friend on the ground, by the look.</summary>
    private bool offered;

    /// <summary>The holding hand is raised or out (<see cref="HandOver.HeldOut"/>).</summary>
    private bool heldOut;

    /// <summary>The hand-over owns the holding hand's trigger this frame (<see cref="HandOver.SuppressPrimary"/>).</summary>
    public bool HandOverOwnsTrigger => handOver.SuppressPrimary;

    /// <summary>How far (degrees) <paramref name="point"/> is off <paramref name="ch"/>'s front, from their head on the
    /// level along their own look (<c>lookDirection_Flat</c>, synced from every client): <see cref="FeedZone.OffFront"/>.</summary>
    internal static float OffFront(Character ch, Vector3 point) =>
        FeedZone.OffFront(
            PartPosition(ch, BodypartType.Head, ch.Center).N(),
            ch.data.lookDirection_Flat.N(),
            point.N()
        );

    /// <summary>The front rule applies: an item the friend can take (<see cref="CanTake"/>), without the game's own feed
    /// window (<c>overrideFeedAngle</c>, the ritual dagger) and not on a friend fully passed out, who has no angle rule
    /// (CharacterInteractible.cs:160-172).</summary>
    private static bool Gated(Item item, Character ch) =>
        CanTake(item, ch) && !item.overrideFeedAngle && !ch.data.fullyPassedOut;

    /// <summary>Where on <paramref name="ch"/> an item goes: their drawn mouth, or their chest on the shirt
    /// (<see cref="FeedZone"/>), along the bone's own axes.</summary>
    internal static Vector3 Spot(Character ch, bool chest)
    {
        if (
            ch.refs.ragdoll == null
            || !ch.refs.ragdoll.partDict.TryGetValue(
                chest ? BodypartType.Torso : BodypartType.Head,
                out var part
            )
        )
            return ch.Center;
        var t = part.transform;
        return chest
            ? t.position + t.forward * FeedZone.ChestAhead
            : t.position + t.up * FeedZone.MouthUp + t.forward * FeedZone.MouthAhead;
    }

    /// <summary>How far the item in the local player's hand is from <paramref name="spot"/>, by its nearest point as drawn,
    /// where the controller holds it: a friend's body that keeps it off does not count (#119).</summary>
    internal static float FeedGap(Item item, Vector3 spot)
    {
        bool left = LocalHold.ItemInLeftHand;
        return Vector3.Distance(
            HeldItemPoints.Nearest(item, VRRig.Instance.Hand(left), left, spot),
            spot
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

    /// <summary>Why the friend the item is for cannot take it (CantUse, WrongAngle): said for any refusal of the item's own
    /// use at the holding hand (<see cref="HandOver.Context"/>, via <see cref="Affordance.ReasonContext"/>).</summary>
    private DenyReason friendRefusal;

    /// <summary>The spot of the friend the item is meant for but does not reach, for "too far" and its hint.</summary>
    private Vector3? shortSpot;

    /// <summary>Installed as <see cref="Affordance.ReasonContext"/> by <see cref="SocialFeature"/>.</summary>
    internal static DenyReason RefusalContext(bool left, DenyReason reason, ref DenyHint hint)
    {
        if (left != LocalHold.ItemInLeftHand)
            return reason;
        var self = Instance;
        var r = HandOver.Context(
            reason,
            self.friendRefusal,
            self.shortSpot != null,
            out bool atFriend,
            Inventory.PackPanel.Instance.OnRow(left)
        );
        if (atFriend && self.shortSpot is { } spot)
            hint = DenyHint.At(spot);
        return r;
    }

    /// <summary>The held item is in the zone of a friend in view who can take it, or is being fed to one: food there is not
    /// yet a bite of your own (<see cref="HeadUseReach.ForYourself"/>, #359).</summary>
    internal bool OffersFood { get; private set; }

    /// <summary>Nobody is the target this frame. <see cref="OffersFood"/> and <see cref="shortSpot"/> stay: they also speak
    /// of a friend the item does not reach.</summary>
    private void EndHandOver()
    {
        if (feedVisit.Open)
            Plugin.Log.LogInfo(
                $"[interact.social] hand-over visit ended: {feedVisitItem}, {feedVisit.End()}"
            );
        handOver.EndZone();
        feedCandidate = null;
        friendRefusal = DenyReason.None;
        feedLogged = false;
        FeedState = HandOverState.None;
    }

    /// <summary>No item, no feeding (the setting, a menu) or a grip at work.</summary>
    private void ResetFeed()
    {
        EndHandOver();
        OffersFood = offered = heldOut = false;
        shortSpot = null;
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
    /// caught a friend, or a ledge's helping hand caught us. Once per hold (<see cref="graspOnset"/>): a tick on the hand
    /// that caught them, or a thump on the off hand when we are the one pulled, the latter folded into
    /// <c>Interaction.HapticDetail</c> Full.</summary>
    public void OnGrasp()
    {
        // Grasp also runs when someone else's reach pulls us (CharacterGrabbing.cs:271-276): a hand's reach counts as
        // caught only when our own reach takes its friend, by the game's test (:252-253).
        var c = Character.localCharacter;
        bool left = Catches(c, 0);
        bool right = Catches(c, 1);
        // Fed every call, so a hold that started with the cue off is not felt later as a new one.
        bool onset = graspOnset.Hit(Time.time);
        if (!onset || !VRSession.Active || !SocialConfig.Instance.GraspHaptics)
            return;
        // The game catches every friend in its cone, not only the one a hand is on (:250-279).
        if (!left && !right && CatchesAnyone(c))
        {
            left = Reaches(0);
            right = Reaches(1);
        }
        if (left || right)
            Haptics.Play(HandPick.One(left, right, VRInput.OffHandLeft), HapticVocabulary.Tick);
        else if (Haptics.Detailed)
            Haptics.Play(VRInput.OffHandLeft, HapticVocabulary.Thunk());
    }

    /// <summary>This hand's reach is what the game's own catch took just now; noted on every one, as
    /// <see cref="HoldsFriend"/> reads the last.</summary>
    private bool Catches(Character c, int h)
    {
        var who = ReachTarget(h);
        if (!Reaches(h) || !GameCatches(c, who))
            return false;
        caughtNow[h] = true;
        return true;
    }

    /// <summary>The local reach catches some friend now, on a hand's pick or not.</summary>
    private static bool CatchesAnyone(Character c)
    {
        var all = Character.AllCharacters;
        for (int i = 0; i < all.Count; i++)
        {
            if (GameCatches(c, all[i]))
                return true;
        }
        return false;
    }

    /// <summary>The game's own test in <c>Reach()</c> (CharacterGrabbing.cs:252-253).</summary>
    private static bool GameCatches(Character c, Character who) =>
        c != null
        && who != null
        && c.data.isReaching
        && SocialIntent.ReachSees(c.data.lookDirection.N(), (who.Center - c.Center).N())
        && CharacterGrabbing.TargetCanBeHelped(who, c);
}
