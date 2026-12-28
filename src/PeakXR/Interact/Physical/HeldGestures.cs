using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Rig;
using PeakXR.UI.Affordances;
using PeakXR.UI.Spatial;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Interact.Physical;

/// <summary>
/// Held-item gestures that end in the item's own primary use (<c>CharacterItems.DoUsing</c>, CharacterItems.cs:197-215):
/// <list type="bullet">
/// <item>Bugle (G5): the holding hand at the mouth holds primary, so <c>BugleSFX.UpdateTooting</c> starts the toot
/// (BugleSFX.cs:43-61). Its pitch argument comes from the bell direction via <see cref="BeforeTooting"/>.</item>
/// <item>Body press (G8): an item applied to the body (<see cref="UseGesture.Apply"/>) rested against your own torso or
/// other forearm holds primary (<see cref="SelfUseDwell"/>: the belt sits in that zone, so a carry past it must not
/// count, #147). Feeding a friend's body is in <c>SocialHands</c>.</item>
/// <item>Face: the Book of Bones (<see cref="UseGesture.Read"/>, which turns its reader into a skeleton) held open at
/// eye level, or a lethal or warping item (<see cref="UseGesture.Commune"/>) held eye to eye, holds primary for the
/// game's own cast after a deliberate dwell, with a danger warning as it starts and the progress feel after. A bare
/// trigger on them is refused (interact.physical asks <see cref="ItemGestures.TriggerRefused"/>) with a warning ring
/// at the face, where it has to go. Near a skeleton the read is off: the book there revives (interact.world), and
/// the two never overlap (<see cref="ReadZone"/>).</item>
/// </list>
/// A held item whose use would petrify you to 100 is refused on every route, with the WouldPetrify cue at the hand
/// (<see cref="ItemGestures.BeforeUsing"/>, #223).
/// The holding hand's tracked grip is used, not the physics item: held items collide with the holder's own body.
/// </summary>
internal static class HeldGestures
{
    private static readonly MouthGesture Mouth = new()
    {
        Radius = 0.16f,
        ExitRadius = 0.22f,
        DwellTime = 0.1f,
    };
    private static readonly ContactDwell Body = new()
    {
        Enter = 0f,
        Exit = 0.05f,
        Dwell = 0f,
    };
    private static readonly SelfUseDwell BodyUse = new();

    /// <summary>Torso radius around the spine, with the hand's own thickness (tune on headset).</summary>
    private const float TorsoRadius = 0.22f;

    /// <summary>Forearm press distance, metres.</summary>
    private const float ForearmRadius = 0.12f;

    // Exit is set per use each check: ReadExit or CommuneExit.
    private static readonly ContactDwell Face = new() { Enter = 0f, Dwell = 0f };

    /// <summary>How far past <see cref="ReadZone.Radius"/> the read's contact holds, metres.</summary>
    private const float ReadExit = 0.06f;

    // Deliberate: both uses are dangerous, so a hand passing the face never starts one.
    private static readonly SelfUseDwell FaceUse = new() { Dwell = SelfUseDwell.FaceDwell };
    private static readonly ReachNudge FaceNudge = new() { Dwell = SelfUseDwell.FaceDwell };

    /// <summary>Eye to eye: the holding hand within this of a point just in front of the eyes, metres.</summary>
    private const float CommuneAhead = 0.12f;

    /// <summary>The commune contact enters within this and ends <see cref="CommuneExit"/> past it, 0.12 m, so a relaxed
    /// pull-back cancels the cast at every Auto world scale: the hand's rest read 0.178-0.194 m at rig x0.91 and
    /// 0.209-0.226 m at x1.031, 0.14-0.16 m extrapolated to rig x0.8 (Auto's end), against 0.001-0.047 m for a
    /// deliberate hold (vr.164, #198). The skull is measured as drawn, so at a lower rig scale (a taller player) it
    /// reaches farther in real metres.</summary>
    private const float CommuneRadius = 0.09f;

    /// <summary>The commune contact's hysteresis, metres: a held skull's tremor stays well inside it.</summary>
    private const float CommuneExit = 0.03f;

    private static bool tooting;

    // The holding hand or head lost tracking since the last tracked frame (see Tick).
    private static bool dropped;
    private static bool facing;

    /// <summary>The held item's own action with <see cref="HintText.HoldStill"/>, made once per item.</summary>
    private static string stillText;

    /// <summary>A coaching text: what the game calls the action, and how to do it. Builds a string: keep it while both
    /// read the same.</summary>
    internal static string Coaching(string action, string how) =>
        string.IsNullOrWhiteSpace(action) ? how : HintText.FromGame(action) + "\n" + how;

    public static void Reset()
    {
        Mouth.Reset();
        ResetBody();
        ResetFace();
        tooting = false;
    }

    private static void ResetBody()
    {
        Body.Reset();
        BodyUse.Reset();
        BodyGap = float.PositiveInfinity;
        HandAtBody = false;
    }

    private static void ResetFace()
    {
        Face.Reset();
        FaceUse.Reset();
        FaceNudge.Reset();
        facing = false;
        FaceDistance = float.PositiveInfinity;
        FacePutAway = false;
    }

    /// <summary>The held item is at your own body this frame, whether or not it counts yet: with
    /// <see cref="HandAtBody"/> it is yours, not a friend's beside you (interact.social, #415).</summary>
    public static bool AtBody => Body.Active;

    /// <summary>How far the held item is from your own torso or other forearm this frame, m (self-test vr.495).</summary>
    public static float BodyGap { get; private set; } = float.PositiveInfinity;

    /// <summary>The hand itself is at the body this frame, so an item there means it (<see cref="AtBody"/>).</summary>
    public static bool HandAtBody { get; private set; }

    /// <summary>The face gesture holds primary this frame (self-test reads it).</summary>
    public static bool AtFace => facing;

    /// <summary>The last face check's held item to face spot, real m (self-test vr.164's release trace, #198).</summary>
    internal static float FaceDistance { get; private set; } = float.PositiveInfinity;

    /// <summary>Where that check's contact ends: the spot's radius plus the contact exit, real m (#198).</summary>
    internal static float FaceReach { get; private set; }

    /// <summary>The face contact holds this frame, before the dwell (#198).</summary>
    internal static bool FaceContact => Face.Active;

    /// <summary>How far the face dwell has run, 0 to 1 (#198).</summary>
    internal static float FaceDwellFraction => FaceUse.Fraction;

    /// <summary>The last face check passed TakesHeld as put-away, which ends the face use (#198).</summary>
    internal static bool FacePutAway { get; private set; }

    /// <summary>Where a resting hand is measured (<see cref="HandStill.OnBody"/>).</summary>
    internal static System.Numerics.Vector3 RestPoint(bool left) =>
        HandStill.OnBody(
            VRInput.Hand(left).Position.N(),
            VRInput.HeadPosition.N(),
            VRInput.HeadRotation.N(),
            HeadNeck.Offset
        );

    /// <summary>Holding hand to eyes in tracking space, real metres at every world scale (<see cref="HeadUseReach"/>, #229).</summary>
    internal static float HandToEyes(bool left) =>
        System.Numerics.Vector3.Distance(VRInput.Hand(left).Position.N(), VRInput.HeadPosition.N());

    /// <summary>The eat's hand-to-eyes for <see cref="HeadUseReach"/>, real metres: the hand's, or for food too big for
    /// the hand rule (<see cref="HeadUseReach.ByEdge"/>) the eyes to its edge nearest <paramref name="mouth"/> (#258),
    /// which always passes at contact. The lead is from the rig hand, at the tracked grip.</summary>
    internal static float EatHandToEyes(
        VRRig rig,
        Transform hand,
        bool left,
        Item item,
        Vector3 mouth
    )
    {
        if (item == null || rig.Head == null || ItemGestures.UseOf(item) != UseGesture.Eat)
            return HandToEyes(left);
        // ItemMiddle falls back to the hand: a lead of 0, the hand rule.
        float lead = RealScale.Real(Vector3.Distance(ItemMiddle(item, hand, left), hand.position));
        return HeadUseReach.ByEdge(lead)
            ? RealScale.Real(
                Vector3.Distance(
                    ItemGestures.MouthContact(item, hand, left, mouth),
                    rig.Head.position
                )
            )
            : HandToEyes(left);
    }

    /// <summary>Real metres from the eyes for the hand ring: inside <see cref="HeadUseReach.Enter"/>, where the
    /// raised read's hand sits (0.32-0.39 m, <see cref="RaisedRead"/>).</summary>
    private const float HandRing = 0.35f;

    /// <summary>The would-work ring for an item already at the mouth or face from a low hand: on the line from the eyes
    /// to the hand, where the hand has to come up to (#229).</summary>
    internal static Vector3 HandSpot(Transform head, Transform hand) =>
        RealScale.World(
            head.position + (hand.position - head.position).normalized * HandRing,
            head.position
        );

    /// <summary>A rest with the item at the mouth or read spot from a hand just out of reach (<see cref="ReachNudge"/>):
    /// says so over the item, no haptic. With interact.items off nothing tracks the item: then where the hand goes.</summary>
    internal static void NudgeHand(VRRig rig, Transform hand, bool left)
    {
        var item = ItemGestures.Held;
        Affordance.Mark(
            left,
            hand.position,
            item != null ? DenyHint.On(item.transform) : DenyHint.At(HandSpot(rig.Head, hand)),
            HintText.RaiseHand
        );
    }

    /// <summary>An item arrived in this hand (drawn from a slot, picked up at the body): it did not come here to be used,
    /// so the hand has to move once first. The face too: the game's props are big, and a Cursed Skull that arrived in
    /// a hand resting 0.53 m from the eyes already stood in the commune spot and killed its holder (#221).</summary>
    internal static void Arrive(bool left)
    {
        var rest = RestPoint(left);
        BodyUse.Arrive(rest);
        FaceUse.Arrive(rest);
    }

    public static void Tick(VRRig rig, ItemGesturesConfig cfg, float dt)
    {
        var hand = ItemGestures.HoldingHand(rig);
        if (ItemGestures.ItemChanged)
        {
            stillText = null;
            Mouth.Reset();
            ResetBody();
            ResetFace();
            // Back from a menu with the item still in hand. A new item's hand may not be known yet: TrackHeldItem then
            // runs later this frame and calls this again for the right hand.
            Arrive(ItemGestures.HoldLeft);
            tooting = false;
        }
        if (hand == null || rig.Head == null || !VRInput.HeadTracked)
        {
            Mouth.Reset();
            ResetBody();
            ResetFace();
            tooting = false;
            dropped = true;
            // No face to hold it to: a trigger refused for a face-only item (TriggerRefused) says so at the hand.
            bool left = ItemGestures.HoldLeft;
            if (TriggerPressed(left) && ItemGestures.TriggerRefused(ItemGestures.Held))
                Affordance.DenyKeptAtHand(
                    left,
                    ItemGestures.WouldPetrify ? DenyReason.WouldPetrify : DenyReason.NotNow
                );
            return;
        }
        // The resets above also cleared an arrival's wait for a move, and no ItemChanged brings it back: a bandage
        // drawn at the hip whose controller blinked would start on the next rest. After a dropout the hand moves first.
        if (dropped)
        {
            dropped = false;
            Arrive(ItemGestures.HoldLeft);
        }
        UpdateBugle(rig, cfg, hand, dt);
        UpdateBody(rig, cfg, hand, dt);
        UpdateFace(rig, cfg, hand, dt);
    }

    private static void UpdateFace(VRRig rig, ItemGesturesConfig cfg, Transform hand, float dt)
    {
        var use = ItemGestures.Use;
        bool read = use == UseGesture.Read && cfg.ReadAtFace;
        bool commune = use == UseGesture.Commune && cfg.CommuneAtFace;
        bool left = ItemGestures.HoldLeft;
        if (!read && !commune)
        {
            ResetFace();
            // The trigger refused because the use would petrify you (TriggerRefused): once per press, at the hand.
            if (
                ItemGestures.WouldPetrify
                && TriggerPressed(left)
                && !Social.SocialHands.Instance.HandOverOwnsTrigger
            )
                Affordance.DenyAtHand(left, DenyReason.WouldPetrify, default, ItemGestures.Held);
            MouthHint(rig, hand, left, use);
            return;
        }
        var spot = FaceSpot(rig.Head, read);
        // The item, not the controller: the open book's middle at the read spot, the item itself eye to eye (the game's
        // props are big; a cursed skull held at the eyes by the hand sat beside the head). The item decides whether it
        // is at the face, the hand whether it is meant: a box that reaches the face from the chest does not count (#229).
        var item = ItemGestures.Held;
        var at = read
            ? ItemMiddle(item, hand, left)
            : HeldItemPoints.Nearest(item, hand, left, spot);
        float radius = read ? ReadZone.Radius : CommuneRadius;
        FaceDistance = RealScale.Real(Vector3.Distance(at, spot));
        Face.Exit = read ? ReadExit : CommuneExit;
        FaceReach = radius + Face.Exit;
        float distance = Mathf.Max(FaceDistance - radius, 0f);
        // The book over bones revives (interact.world); it must never read there.
        if (read && !ReadZone.Allowed(hand.position.N(), ItemGestures.NearHips))
            distance = float.PositiveInfinity;
        FacePutAway = Inventory.BodyInventory.Instance.TakesHeld(
            Character.localCharacter,
            left,
            starting: !FaceUse.Active
        );
        bool contact = Face.Update(distance, dt);
        float handEyes = read ? ReadHandToEyes(rig, left, item) : HandToEyes(left);
        bool reach = HeadUseReach.HandReaches(use, handEyes, FaceUse.Active);
        bool on = FaceUse.Update(RestPoint(left), contact && reach, FacePutAway, dt);
        // A read only: a cursed item is never invited closer.
        if (
            read
            && FaceNudge.Update(
                RestPoint(left),
                contact && !FacePutAway,
                use,
                handEyes,
                FaceUse.Active,
                dt
            )
        )
            NudgeHand(rig, hand, left);
        if (on && !facing)
        {
            // It starts: warn once that this harms (the warning's tick is the start tick), then the cast's progress.
            Affordance.Danger(left, spot, 0.5f);
        }
        facing = on;
        if (on)
        {
            GestureRequests.Primary();
            if (item != null)
                Affordance.Progress(left, item.castProgress);
        }
        else if (TriggerPressed(left))
        {
            // The trigger is refused for it: warn, and ring the face where it has to go. An item already there from a
            // low hand: it is the hand that has to come up (#229).
            bool lowHand = contact && !reach;
            Affordance.DenyAtHand(
                left,
                DenyReason.DangerSoon,
                DenyHint.At(lowHand ? HandSpot(rig.Head, hand) : spot),
                ItemGestures.Held,
                lowHand ? HintText.CursedRaiseHand : HintText.CursedToEyes
            );
        }
    }

    /// <summary>Where the face gesture holds the item: the read spot (<see cref="ReadZone"/>) or just in front of the
    /// eyes, placed in real metres around them (Camera.WorldScale) like the mouth and chest zones.</summary>
    internal static Vector3 FaceSpot(Transform head, bool read) =>
        RealScale.World(
            read
                ? ReadZone.Spot(head.position.N(), head.forward.N()).U()
                : head.position + head.forward * CommuneAhead,
            head.position
        );

    /// <summary>The holding hand's trigger made a use press: one squeezed with a closing fist or on the climber is
    /// muted (Core <see cref="UseTrigger"/>) and must not be refused either (#74). Read before this frame's use pass
    /// (CharacterInput.Sample runs this first), so it is last frame's press.</summary>
    private static bool TriggerPressed(bool left) => PhysicalInteraction.UsePressed(left);

    /// <summary>Clear of the mouth zone (interact.physical eats within its 0.12 m radius), metres: under it, with the
    /// hand in reach (<see cref="HeadUseReach"/>), a trigger on food is an eat try, never refused.</summary>
    internal const float AwayFromMouth = 0.2f;

    /// <summary>Your own mouth, in world space (the eat zone's point, placed in real metres around the eyes).</summary>
    internal static Vector3 OwnMouth(Transform head) =>
        RealScale.World(
            MouthGesture
                .MouthPoint(head.position.N(), head.rotation.N(), MouthGesture.DefaultOffset)
                .U(),
            head.position
        );

    /// <summary>Real metres from the held item, as the tracked hand carries it, to <paramref name="mouth"/>: under
    /// <see cref="AwayFromMouth"/> a trigger on food is an eat try at your own mouth when the hand reaches too
    /// (<see cref="HeadUseReach"/>), never refused.</summary>
    internal static float OwnMouthGap(Transform hand, bool left, Vector3 mouth) =>
        RealScale.Real(
            Vector3.Distance(ItemGestures.MouthContact(ItemGestures.Held, hand, left, mouth), mouth)
        );

    /// <summary>
    /// The trigger on food or drink held away from the mouth (Interaction.TriggerEats off): it is not eaten, so say
    /// where it goes instead of doing nothing: a tick, and the item's own plate once more (<see cref="HeldHints"/>). Food
    /// whose far end is at the mouth from a hand out of reach (#229) says over the item that the hand has to come up.
    /// </summary>
    private static void MouthHint(VRRig rig, Transform hand, bool left, UseGesture use)
    {
        // At a friend's mouth the trigger is the hand-over's squeeze (interact.social), not a try at eating here.
        if (
            Social.SocialHands.Instance.HandOverOwnsTrigger
            || ItemGestures.WouldPetrify
            || !TriggerPressed(left)
            || (use != UseGesture.Eat && use != UseGesture.Drink)
            || !ItemGestures.TriggerRefused(ItemGestures.Held)
        )
            return;
        var mouth = OwnMouth(rig.Head);
        float gap = OwnMouthGap(hand, left, mouth);
        bool atMouth = gap < AwayFromMouth;
        // The same hysteresis and measure as the mouth route it describes: an eat under way holds out to
        // HeadUseReach.FoodExit, and big food goes by its edge (#258).
        bool reach = HeadUseReach.HandReaches(
            use,
            EatHandToEyes(rig, hand, left, ItemGestures.Held, mouth),
            PhysicalInteraction.PrimaryAtMouth
        );
        // Beside a friend, food short of your own lips starts no bite, so it is told "closer" to them instead (#359).
        if (
            atMouth
            && reach
            && HeadUseReach.ForYourself(
                use,
                gap,
                Social.SocialHands.Instance.OffersFood,
                PhysicalInteraction.PrimaryAtMouth
            )
        )
        {
            // The wheel slice under the laser holds the bite back: the trigger gets why it refuses the food.
            if (!PhysicalInteraction.PrimaryAtMouth && Inventory.PackPanel.Instance.Refuses(left))
                Affordance.DenyAtHand(left, Inventory.PackPanel.Instance.HandVerdict(left));
            return;
        }
        // Coaching, not a refusal; the hand's context (a friend's mouth) may still turn it into one (#249).
        DenyHint hint = default;
        var r = Affordance.InContext(left, DenyReason.NotHere, ref hint);
        if (r == DenyReason.NotHere)
        {
            bool lowHand = atMouth && !reach;
            Affordance.Inform(
                left,
                ItemGestures.Held.Center(),
                DenyReason.Coach,
                default,
                lowHand && Affordance.Hints ? HintText.RaiseHand : null
            );
            if (!lowHand)
                HeldHints.Again();
        }
        else if (r != DenyReason.None)
            Affordance.DenyAtHand(
                left,
                r,
                hint,
                null,
                r == DenyReason.WrongAngle ? ParityFeedback.SideText(ItemGestures.Held) : null
            );
    }

    private static void UpdateBugle(VRRig rig, ItemGesturesConfig cfg, Transform hand, float dt)
    {
        if (!cfg.BugleAtMouth || ItemGestures.Bugle == null)
        {
            Mouth.Reset();
            tooting = false;
            return;
        }
        // The mouthpiece, not the hand: the game's bugle is held under its loop, its mouthpiece 0.2 m above the grip
        // (tester: "the trigger point should be where the mouthpiece is, not where the hand is").
        BuglePoint = Mouthpiece(ItemGestures.Held, hand, ItemGestures.HoldLeft);
        bool at = Mouth.Update(
            rig.Head.position.N(),
            rig.Head.rotation.N(),
            RealScale.Real(BuglePoint, rig.Head.position).N(),
            dt
        );
        if (at && !tooting)
            Haptics.Play(ItemGestures.HoldLeft, HapticVocabulary.Thunk());
        tooting = at;
        if (at)
            GestureRequests.Primary();
    }

    private static void UpdateBody(VRRig rig, ItemGesturesConfig cfg, Transform hand, float dt)
    {
        if (!cfg.PressToBody || !ItemGestures.StatusItem)
        {
            ResetBody();
            return;
        }
        var head = rig.Head;
        var flat = BodyZones.FlatForward(head.forward.N(), head.up.N());
        // The hand or the item it holds against the body, whichever is nearer: a bandage roll is pressed with the item.
        // Your own chest and forearm: judged in real metres around the eyes (Camera.WorldScale).
        var eye = head.position;
        // The torso hangs from the neck, not the eyes: a nod to watch the press must not move it under a still hand
        // (#147). Real metres about the eyes, which RealScale leaves where they are.
        var level = BodyZones.LevelEyes(eye.N(), head.rotation.N(), flat, HeadNeck.Offset);
        var point = RealScale.Real(hand.position, eye).N();
        var chest = RealScale.World(level.U() + Vector3.down * ChestBelowEyes, eye);
        var itemPoint = RealScale
            .Real(
                HeldItemPoints.Nearest(ItemGestures.Held, hand, ItemGestures.HoldLeft, chest),
                eye
            )
            .N();
        float torso = Mathf.Min(
            BodyZones.TorsoDistance(point, level, flat, TorsoRadius),
            BodyZones.TorsoDistance(itemPoint, level, flat, TorsoRadius)
        );

        // The other forearm, unless both hands are on the item, or that hand's laser is on a pack wheel: it is pointing at
        // a slice, not offering its arm (a ground wheel's slices sit 0.5-0.6 m out at the chest's middle, so the
        // pointing forearm passes the resting hand's item, vr.590, #257).
        float arm = float.PositiveInfinity;
        bool handAtArm = false;
        bool handNearArm = false;
        var other = rig.Hand(!ItemGestures.HoldLeft);
        if (
            !LocalHold.TwoHand
            && other != null
            && VRInput.Hand(!ItemGestures.HoldLeft).Tracked
            && Inventory.PackPanel.Instance.HandPanel(!ItemGestures.HoldLeft) < 0
        )
        {
            var onArm = RealScale
                .Real(
                    HeldItemPoints.Nearest(
                        ItemGestures.Held,
                        hand,
                        ItemGestures.HoldLeft,
                        other.position
                    ),
                    eye
                )
                .N();
            var otherReal = RealScale.Real(other.position, eye).N();
            arm =
                Mathf.Min(
                    BodyZones.ForearmDistance(point, otherReal, other.Fingers().N()),
                    BodyZones.ForearmDistance(onArm, otherReal, other.Fingers().N())
                ) - ForearmRadius;
            handAtArm = BodyZones.HandAtForearm(
                point,
                otherReal,
                other.Fingers().N(),
                ForearmRadius
            );
            handNearArm = BodyZones.HandNearForearm(
                point,
                otherReal,
                other.Fingers().N(),
                ForearmRadius
            );
        }
        float distance = BodyZones.Rest(
            torso,
            arm,
            BodyZones.HandAtTorso(point, level, flat, TorsoRadius),
            handAtArm,
            out bool handThere,
            out bool onForearm
        );
        BodyGap = distance;
        HandAtBody = handThere;

        // Rested against the body, not carried past it to a slot or swung across it in a throw.
        bool left = ItemGestures.HoldLeft;
        bool was = BodyUse.Active;
        bool on = BodyUse.Update(
            RestPoint(left),
            // The item's reach decides contact, the hand decides whether it means it; a use under way rides out a hand
            // that wanders a little farther, never one lowered to rest with a big item still touching.
            BodyZones.PressContact(
                Body.Update(distance, dt),
                was,
                handThere,
                handNearArm || BodyZones.HandNearTorso(point, level, flat, TorsoRadius)
            ),
            Inventory.BodyInventory.Instance.TakesHeld(
                Character.localCharacter,
                left,
                starting: !was
            ),
            dt
        );
        if (BodyUse.Settling || BodyUse.NeedsStill)
        {
            // Nothing is spent yet, and leaving is free: say what it takes before the cast's bar takes over.
            var item = ItemGestures.Held;
            stillText ??= Coaching(
                LocalizedText.GetText(item.UIData.mainInteractPrompt),
                HintText.HoldStill
            );
            Affordance.Mark(left, hand.position, DenyHint.On(item.transform), stillText);
            if (BodyUse.Settling)
                Affordance.Progress(left, BodyUse.Fraction);
        }
        else if (BodyUse.Parked)
            WheelCue(left);
        if (on && !was)
        {
            // A wrap: one thump in the holding hand (body cues stay on one hand).
            Haptics.Play(ItemGestures.HoldLeft, HapticVocabulary.Thunk());
            Plugin.Log.LogInfo(
                $"[interact.items] body use started: {(ItemGestures.Held != null ? ItemGestures.Held.name : "none")} on the {(onForearm ? "other forearm" : "torso")}, gap {distance:0.00} m (torso {torso:0.00}, forearm {arm:0.00})"
            );
        }
        if (on)
            GestureRequests.Primary();
    }

    /// <summary>A rest that started nothing, on purpose (<see cref="SelfUseDwell"/>): the wheel slice under the laser holds
    /// the use back, so say why it refuses the item. At a belt slot the lit cell says what a release does.</summary>
    private static void WheelCue(bool left)
    {
        if (
            Inventory.BodyInventory.Instance.HeldSlot(Character.localCharacter, left) < 0
            && Inventory.PackPanel.Instance.Refuses(left)
        )
            Affordance.Hover(
                left,
                ItemGestures.Held.Center(),
                Inventory.PackPanel.Instance.HandVerdict(left),
                say: true
            );
    }

    /// <summary>The chest the held item is pressed against: this far under the eyes, metres.</summary>
    private const float ChestBelowEyes = 0.4f;

    /// <summary>Where the held bugle's mouthpiece is drawn this frame (self-test vr.21 steers it to the mouth).</summary>
    public static Vector3 BuglePoint { get; private set; }

    private static Item mouthpieceItem;
    private static Vector3 mouthpieceLocal;

    /// <summary>The bugle's mouthpiece on the holding hand: the end of its longest side away from the bell (its
    /// play particles, BugleSFX.cs:22), else the end nearer the grip. The hand itself when unknown.</summary>
    private static Vector3 Mouthpiece(Item item, Transform hand, bool left)
    {
        var info = HeldItemPoints.Info(item);
        if (info == null)
            return hand.position;
        if (!ReferenceEquals(item, mouthpieceItem))
        {
            mouthpieceItem = item;
            var bugle = ItemGestures.Bugle;
            // No bell known: the mouthpiece is the end nearer the hand, so look away from the far end.
            var bell =
                bugle != null && bugle.particle1 != null
                    ? item.transform.InverseTransformPoint(bugle.particle1.transform.position)
                    : info.BoundsMin + info.BoundsMax - info.GripLocal;
            mouthpieceLocal = HeldItemShape
                .FarEnd(info.BoundsMin.N(), info.BoundsMax.N(), bell.N())
                .U();
        }
        return HeldItemPoints.World(item, hand, left, mouthpieceLocal, out var p)
            ? p
            : hand.position;
    }

    /// <summary>The held item's middle on the holding hand, as drawn (<see cref="ItemHoldInfo.Middle"/>: the bounds'
    /// middle, or a book's open spread centre rigid to the hand), the read point; self-test vr.165 steers it to the read
    /// spot.</summary>
    internal static Vector3 ItemMiddle(Item item, Transform hand, bool left)
    {
        var info = HeldItemPoints.Info(item);
        return info != null && HeldItemPoints.World(item, hand, left, info.Middle(left), out var p)
            ? p
            : hand.position;
    }

    /// <summary>
    /// The read's hand to eyes, tracking-space metres (<see cref="HeadUseReach"/>, #229): for a book held by its edge
    /// the eye-to-hand vector moved onto the open spread's middle by the hand's lead, less its part along the book's
    /// width axis (<see cref="HeadUseReach.Read"/>, plan assumption 10). Either hand sits beside the page, the left as
    /// the right's mirror, so both read at the same distance; else <see cref="HandToEyes"/>. The lead and
    /// the width axis are the drawn book's, taken into tracking space through the rig origin.
    /// </summary>
    internal static float ReadHandToEyes(VRRig rig, bool left, Item item)
    {
        var info = HeldItemPoints.Info(item);
        if (info == null || !info.IsBook || info.Choice != 0 || rig.Origin == null)
            return HandToEyes(left);
        // The entry is looked up once per held book: its name key allocates.
        if (!ReferenceEquals(item, readBook))
        {
            readBook = item;
            readAcross = BookGrip.TryGet(item.name, out var entry) ? entry.U.U() : Vector3.zero;
        }
        var hand = rig.Hand(left);
        var p = info.HoldPivot(left);
        if (
            !HeldItemPoints.World(item, hand, left, p, out var a)
            || !HeldItemPoints.World(item, hand, left, p + readAcross, out var b)
            || !HeldItemPoints.World(item, hand, left, info.Middle(left), out var m)
        )
            return HandToEyes(left);
        var across = Quaternion.Inverse(rig.Origin.rotation) * (b - a);
        return HeadUseReach.Read(
            (VRInput.Hand(left).Position - VRInput.HeadPosition).N(),
            rig.Origin.InverseTransformVector(m - a).N(),
            across.N()
        );
    }

    private static Item readBook;
    private static Vector3 readAcross;

    private static bool lookSwapped;
    private static Vector3 savedLook;

    /// <summary>
    /// <c>BugleSFX.UpdateTooting</c> prefix body (BugleSFX.cs:43): the game reads the pitch from the holder's
    /// <c>lookDirection</c> against up (BugleSFX.cs:59-60) and sends it as the <c>RPC_StartToot</c> pitch argument.
    /// For the local VR holder that direction becomes the bell's (the holding hand's aim) for this one call;
    /// <see cref="AfterTooting"/> restores it from the finalizer.
    /// </summary>
    public static void BeforeTooting(BugleSFX bugle)
    {
        lookSwapped = false;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (
            !VRSession.Active
            || !ItemGesturesConfig.Instance.BugleAtMouth
            || c == null
            || rig == null
            || !ReferenceEquals(bugle, ItemGestures.Bugle)
            || c.data.currentItem == null
            || !VRInput.Hand(ItemGestures.HoldLeft).Tracked
        )
            return;
        var aim = rig.Aim(ItemGestures.HoldLeft);
        if (aim == null)
            return;
        savedLook = c.data.lookDirection;
        c.data.lookDirection = aim.forward;
        lookSwapped = true;
    }

    public static void AfterTooting()
    {
        var c = Character.localCharacter;
        if (lookSwapped && c != null)
            c.data.lookDirection = savedLook;
        lookSwapped = false;
    }
}
