using System;
using System.Reflection;
using HarmonyLib;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Interact;

/// <summary>Harmony patches of <see cref="PhysicalInteractionFeature"/>. All act on the local VR player only.</summary>
internal static class InteractPatches
{
    /// <summary>CharacterInput.Sample(bool) (CharacterInput.cs:212, internal): the game's once-per-frame input
    /// sampling for the local character. Runs late so it sees other features' injected values.</summary>
    [HarmonyPatch]
    internal static class Sample
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterInput), "Sample", new[] { typeof(bool) });

        [HarmonyPriority(Priority.Low)]
        private static void Postfix(CharacterInput __instance, bool playerMovementActive)
        {
            try
            {
                var c = Character.localCharacter;
                if (c != null && c.input == __instance)
                    PhysicalInteraction.Tick(c, __instance, playerMovementActive);
            }
            catch (Exception e)
            {
                PatchGuard.Fail<PhysicalInteractionFeature>(e);
            }
        }
    }

    /// <summary>
    /// Interaction.DoInteractableRaycasts (Interaction.cs:196): casts from MainCamera's transform. While a closed grip
    /// takes what its hand aims at (<see cref="PhysicalInteraction.PickHand"/>), the camera transform is moved to that
    /// hand's aim pose for the duration of the call and restored in a finalizer. Before a press the hover is what a free
    /// hand's grip would take (<see cref="PhysicalInteraction.GripPreview"/>, #429), else the head's pick. Except while
    /// the head is on a friend with food in hand: the game feeds whoever it hovers (Interaction.cs:91,
    /// Item.cs:1039-1050), so feeding goes by the look and a hand never makes a friend the hover then. A hand grab replaces the result with the grabbed interactible, so the game's own DoInteraction
    /// calls Interact on it (item pickup = Item.RequestPickup RPC to the master). Other callers
    /// (Action_CloneSelectedItem.cs:28) pass an override distance and are left alone. The ray from the hand is
    /// shortened by the hand's offset from the head, so nothing it picks lies farther from the head than vanilla's
    /// <c>Interaction.distance</c> (2 m, Interaction.cs:7, read at :204).
    /// </summary>
    [HarmonyPatch]
    internal static class Raycasts
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(Interaction), "DoInteractableRaycasts");

        private readonly struct State
        {
            public readonly CameraSwap Swap;
            public readonly float Distance;
            public readonly bool Left;

            public State(CameraSwap swap, float distance, bool left)
            {
                Swap = swap;
                Distance = distance;
                Left = left;
            }

            /// <summary>Finalizer body, static for the same reason as <see cref="CameraSwap.Restore"/>.</summary>
            public static Exception Restore(
                Interaction interaction,
                Exception exception,
                State state
            )
            {
                if (state.Distance > 0f)
                    interaction.distance = state.Distance;
                return CameraSwap.Restore(exception, state.Swap);
            }

            /// <summary>The pick this call makes is the aim of the hand whose grip runs the interact, the camera at its
            /// aim (Prefix); the other hand's ray is not this fist's aim (#281).</summary>
            public static bool HandAimed(State state) =>
                state.Swap.Active && PhysicalInteraction.AimRunsGripInteract;

            /// <summary>The pick is the head's own unless the camera was at a hand.</summary>
            public static void NoteHeadPick(IInteractible picked, State state) =>
                PhysicalInteraction.NoteHeadPick(state.Swap.Active ? null : picked);

            private static readonly HoldGrace PointedHold = new();

            /// <summary>
            /// A hand-aimed hold keeps its target through a brief ray dropout (<see cref="HoldGrace"/>): the game drops a
            /// held interact the frame its target leaves the ray and never restarts it while interact stays pressed
            /// (Interaction.cs:128-132), and a jittering hand grazes off edges. For the grace this frame's pick stays the
            /// held target, the same hold on the same object, so nothing changes on the wire; past it the game drops the
            /// hold as before and the aiming hand feels the cancel.
            /// </summary>
            public static void KeepPointedHold(
                Interaction interaction,
                Character c,
                ref IInteractible picked,
                State state
            )
            {
                var held = interaction.currentHeldInteractible;
                bool holding =
                    state.Swap.Active
                    && c.input.interactIsPressed
                    && held is UnityEngine.Object live
                    && live != null;
                switch (PointedHold.Update(holding, holding && picked == held, Time.time))
                {
                    case HoldGraceStep.Keep:
                        picked = held;
                        break;
                    case HoldGraceStep.Drop:
                        Affordance.Cancel(state.Left);
                        break;
                }
            }

            /// <summary>Interact pressed with nothing picked: if the full-length hand ray would have found an
            /// interactible beyond the shortened one, say "Too far" instead of failing silently, once per press. The
            /// pointing hand's ray, wherever the camera is: a hand that aims at nothing leaves it at the head. That can be
            /// the other hand, not the one that pressed, so a refusal on either is this press's one cue.</summary>
            public static void ReportTooFar(Interaction interaction, Character c, State state)
            {
                int hand = PhysicalInteraction.AimHand;
                var rig = VRRig.Instance;
                var t = hand >= 0 && rig != null ? rig.Aim(hand == 0) : null;
                if (
                    t == null
                    || rig.Head == null
                    || PhysicalInteraction.GripRefused(true)
                    || PhysicalInteraction.GripRefused(false)
                )
                    return;
                float full = state.Distance > 0f ? state.Distance : interaction.distance;
                float reach = Mathf.Max(0f, full - Vector3.Distance(rig.Head.position, t.position));
                if (
                    !HandAim.FirstHit(c, t.position, t.forward, full, out var hit)
                    || hit.distance <= reach
                )
                    return;
                var target = hit.collider.GetComponentInParent<IInteractible>();
                if (target != null && target.IsInteractible(c))
                    ParityFeedback.Denied(hand == 0, hit.point, ParityFeedback.TooFar);
            }
        }

        private static void Prefix(
            Interaction __instance,
            float overrideDistance,
            out State __state
        )
        {
            __state = default;
            int hand = PhysicalInteraction.PickHand;
            var rig = VRRig.Instance;
            var mc = MainCamera.instance;
            if (
                overrideDistance != -1f
                || hand < 0
                || !VRSession.Active
                || rig == null
                || mc == null
            )
                return;
            var aim = rig.Aim(hand == 0);
            if (aim == null)
                return;
            float reach = __instance.distance;
            float offset = Vector3.Distance(mc.transform.position, aim.position);
            __instance.distance = Mathf.Max(0f, reach - offset);
            __state = new State(CameraSwap.Begin(aim.position, aim.rotation), reach, hand == 0);
        }

        private static void Postfix(
            Interaction __instance,
            ref IInteractible interactableResult,
            float overrideDistance,
            State __state
        )
        {
            var c = Character.localCharacter;
            if (overrideDistance != -1f || c == null || !VRSession.Active)
                return;
            State.NoteHeadPick(interactableResult, __state);
            var target = PhysicalInteraction.GrabTarget;
            if (
                target is UnityEngine.Object unityObject
                && unityObject != null
                && target.IsInteractible(c)
            )
            {
                interactableResult = target;
                return;
            }
            var held = c.data.currentItem;
            bool feeds = held != null && held.canUseOnFriend;
            bool feedsByLook = feeds && PhysicalInteraction.HeadPick is CharacterInteractible;
            // Nor while a closed grip has its pick and only waits to press (a fist in a gesture pose).
            if (
                !feedsByLook
                && PhysicalInteraction.PickHand < 0
                && !PhysicalInteraction.HeadGripRuns
                && !c.input.interactIsPressed
                && !c.input.interactWasPressed
                && !c.input.interactWasReleased
                && __instance.currentHeldInteractible == null
                && HandHover(c, feeds) is { } hover
            )
            {
                interactableResult = hover;
                return;
            }
            // The closed fists take nothing from the head: its item did not glow for them.
            if (
                !feedsByLook
                && PhysicalInteraction.GripInteractActive
                && PhysicalInteraction.HeadPickBlocked
            )
                interactableResult = null;
            if (interactableResult == null && c.input.interactWasPressed)
                State.ReportTooFar(__instance, c, __state);
            // A grip's fallback interact on the head ray takes no rope, vine or handle while hands take them by reach:
            // the game keeps readyToInteract through a held interact that finds nothing (Interaction.cs:107-125), so a
            // closed fist grabbed whatever line the head crossed, 2.6 m off, and the climb pulled the body onto it
            // (RopeSegment.cs:41-48, #281). The gripping hand's own pointed pick (the camera at its aim) still takes it.
            if (
                c.input.interactIsPressed
                && __instance.readyToInteract
                && PhysicalInteraction.GripInteractActive
                && PhysicalInteraction.Climbable(interactableResult)
                && !GripIntent.FallbackTakesClimbable(
                    InteractConfig.Instance.PhysicalGrab,
                    State.HandAimed(__state)
                )
            )
                interactableResult = null;
            // One held item at a time: the free hand's fallback grip pockets a second item, as its grab would, the frame
            // DoInteraction acts on it (Interaction.cs:108-125), or nothing (a refusal cue when pockets are full, or
            // when the grip aimed at a taker). For a grip aimed at a taker an item taker behind the item comes first:
            // the game's pick stops at the nearest hit (Interaction.cs:225-241), and the Strange Gem on the scout
            // statue's gemSpot (Peak/ScoutStatue.cs:78-89, pickable by Item.IsInteractible, Item.cs:690-704) hid the
            // socket the hand pointed at, so the hold dropped a frame after it started, without a cue (#251). A plain
            // fallback grip at the item still pockets it, even with a full altar behind it. A Held pack carry is no
            // such item: the pick goes into the free hand (Inventory.PackHold, InteractPicking below).
            if (
                PhysicalInteraction.GripInteractActive
                && c.data.currentItem != null
                && !Inventory.PackHold.Instance.IsHeldCarry(c.data.currentItem)
                && interactableResult is Item other
                && other != c.data.currentItem
            )
            {
                var mc = MainCamera.instance; // still at the aiming hand, the ray already shortened (Prefix)
                var taker =
                    mc != null && PhysicalInteraction.InteractAimedAtTaker
                        ? PhysicalInteraction.TakerPast(
                            c,
                            mc.transform.position,
                            mc.transform.forward,
                            __instance.distance
                        )
                        : null;
                if (taker != null)
                    interactableResult = taker;
                else if (
                    !(
                        c.input.interactIsPressed
                        && __instance.readyToInteract
                        && PhysicalInteraction.InteractPocketing(other)
                    )
                )
                    interactableResult = null;
            }
            State.KeepPointedHold(__instance, c, ref interactableResult, __state);
            // A fallback grip's press that DoInteraction turns into Item.Interact this frame (Interaction.cs:108-125:
            // interact held and readyToInteract, not only its press edge, so a grip already holding interact counts):
            // the pickup belongs to that grip's hand. A ground pack refused there (the back full) is no target.
            if (
                c.input.interactIsPressed
                && __instance.readyToInteract
                && PhysicalInteraction.GripInteractActive
                && interactableResult is Item picked
                && !PhysicalInteraction.InteractPicking(picked)
            )
                interactableResult = null;
        }

        /// <summary>The target of the free hand the hover follows before a press, or null. A target at the hand must be
        /// interactible now; an aimed one passed that this frame, from the hand's camera, which the head's would refuse
        /// for a thorn or tick.</summary>
        private static IInteractible HandHover(Character c, bool feeds)
        {
            int hand = GripIntent.HoverHand(
                PhysicalInteraction.GripPreview(true) != null,
                PhysicalInteraction.GripPreview(false) != null,
                VRInput.LeftHanded
            );
            if (hand < 0)
                return null;
            var target = PhysicalInteraction.GripPreview(hand == 0);
            return
                !(feeds && target is CharacterInteractible)
                && (PhysicalInteraction.TakesHover(hand == 0) || target.IsInteractible(c))
                ? target
                : null;
        }

        private static Exception Finalizer(
            Interaction __instance,
            Exception __exception,
            State __state
        ) => State.Restore(__instance, __exception, __state);
    }

    /// <summary>CharacterItems.DoDropping (CharacterItems.cs:252, private): on a hand throw, give the held item the
    /// hand's velocity just before vanilla reads it into the DropItemRpc velocity argument (CharacterItems.cs:274),
    /// and send the charge a vanilla throw would need for that speed (<see cref="HandThrow"/>), never below a sticky
    /// item's <c>throwChargeRequirement</c> (:277-289, which otherwise aborts the drop). The master adds that charge's
    /// look-direction force (:391-395, :426), so the item's velocity is reduced by it first and leaves along the
    /// hand. A backpack leaves still whatever the item's velocity (:268-272), so it keeps its charge and flies along the
    /// look as a button throw does. No other hand throw carries spin: only the charge reaches the master's
    /// <c>angularVelocity</c> (:429-432), and a charge means its look force (#30, #117). All clients see the throw through
    /// that RPC. A gentle release of a sticky item stays refused, as in vanilla, with a ui.affordance cue.</summary>
    [HarmonyPatch]
    internal static class Dropping
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterItems), "DoDropping");

        /// <summary>The last hand throw's launch velocity as this client sent it. The self-test reads it: on a client
        /// that is not the master, the thrown item is the master's copy and its speed arrives late (#117).</summary>
        internal static Vector3 LastLaunch { get; private set; }

        /// <summary>Hand throws sent since start; tells a fresh <see cref="LastLaunch"/> from an old one.</summary>
        internal static int Launches { get; private set; }

        private static void Prefix(CharacterItems __instance)
        {
            // A throw here would skip the drop itself.
            try
            {
                Apply(__instance);
            }
            catch (Exception e)
            {
                PatchGuard.Fail<PhysicalInteractionFeature>(e);
            }
        }

        private static void Apply(CharacterItems __instance)
        {
            var c = Character.localCharacter;
            if (c == null || c.refs.items != __instance || !c.input.dropWasReleased)
                return;
            var sticky = c.data.currentStickyItem;
            // currentStickyItem follows the currentItem setter (CharacterData.cs:418-437); read the held item itself
            // too, so no path that equips a sticky item can miss the cue.
            var held = c.data.currentItem;
            if (sticky == null && held != null)
                held.TryGetComponent(out sticky);
            // One line per drop release (run 34's vr.63 had no sticky line: did the release reach DoDropping at all?).
            if (VRSession.Active)
                Plugin.Log.LogInfo(
                    $"[interact] drop release: {(held != null ? held.name : "nothing")}, sticky {sticky != null} (currentStickyItem {c.data.currentStickyItem != null}), charge {__instance.throwChargeLevel:0.00} of {(sticky != null ? sticky.throwChargeRequirement : 0f):0.00}, hand throw {PhysicalInteraction.ThrowPending}"
                );
            if (!PhysicalInteraction.ThrowPending)
            {
                if (
                    sticky != null
                    && VRSession.Active
                    && __instance.throwChargeLevel < sticky.throwChargeRequirement
                )
                    Affordance.DenyAtHand(LocalHold.ItemInLeftHand, DenyReason.StuckToHand);
                else if (VRSession.Active)
                    AimButtonThrow(c, __instance);
                return;
            }
            PhysicalInteraction.ConsumeThrow();
            var item = c.data.currentItem;
            if (item == null || item.rig == null)
                return;
            // The swing's speed mapped onto the vanilla throw range (HandThrow.LaunchSpeed): a hard swing throws as
            // hard as a full charge, so breakables (Breakable.cs:61-67, minBreakVelocity) and bonks fire, and never
            // harder (CharacterItems.cs:394, :428: half the max throw force times the item's multiplier), along the hand.
            var body = c.refs.hip != null ? c.refs.hip.Rig.linearVelocity : Vector3.zero;
            float mult = item.throwForceMultiplier;
            var cfg = InteractConfig.Instance;
            var hand = PhysicalInteraction.ThrowHandVelocity;
            float speed = HandThrow.LaunchSpeed(
                hand.magnitude,
                cfg.ThrowSpeed,
                cfg.ThrowFullSpeed,
                0.5f * __instance.maxThrowForce * mult
            );
            var velocity =
                body + (hand.sqrMagnitude > 1e-6f ? hand.normalized * speed : Vector3.zero);
            LastLaunch = velocity;
            Launches++;
            float minCharge = sticky != null ? sticky.throwChargeRequirement : 0f;
            float charge = HandThrow.Charge(
                speed,
                __instance.minThrowForce,
                __instance.maxThrowForce,
                mult,
                minCharge
            );
            Send(
                c,
                __instance,
                item,
                velocity.N(),
                charge,
                HandThrow.ChargeKept(item is Backpack, charge, minCharge)
            );
        }

        /// <summary>Leaves the throw on the held item and in the charge vanilla's DropItemRpc sends (CharacterItems.cs:295):
        /// no charge unless a sticky item needs one, so the master adds no force along its lagging copy of the look
        /// (<see cref="HandThrow.Release"/>, #30). The throw animation vanilla starts from the charge (:283-284) is
        /// started here instead.</summary>
        private static void Send(
            Character c,
            CharacterItems items,
            Item item,
            System.Numerics.Vector3 launch,
            float charge,
            float minCharge
        )
        {
            if (charge > 0.1f && c.refs.animations != null)
                c.refs.animations.throwTime = 0.125f;
            float lookSpeed = HandThrow.LookSpeed(
                charge,
                items.minThrowForce,
                items.maxThrowForce,
                item.throwForceMultiplier
            );
            float sent = charge;
            item.rig.linearVelocity = HandThrow
                .Release(launch, ThrowAimCue.LookDirection(c).N(), lookSpeed, ref sent, minCharge)
                .U();
            items.throwChargeLevel = sent;
        }

        /// <summary>A button throw (the drop button held to charge, CharacterItems.cs:299-306) flies along the
        /// holding hand's aim, as <see cref="ThrowAimCue"/> draws it, not along the head's look (:414): the charge's
        /// force goes along the aim on the held item's velocity, read into the RPC at :267 (<see cref="Send"/>). A
        /// backpack is sent still (:268-272), so it keeps the look.</summary>
        private static void AimButtonThrow(Character c, CharacterItems items)
        {
            var item = c.data.currentItem;
            float charge = items.throwChargeLevel;
            if (
                charge <= 0f
                || item == null
                || item.rig == null
                || item is Backpack
                || !ThrowAimCue.TryAim(out var aim)
            )
                return;
            float lookSpeed = HandThrow.LookSpeed(
                charge,
                items.minThrowForce,
                items.maxThrowForce,
                item.throwForceMultiplier
            );
            var sticky = c.data.currentStickyItem;
            Send(
                c,
                items,
                item,
                (item.rig.linearVelocity + aim.normalized * lookSpeed).N(),
                charge,
                sticky != null ? sticky.throwChargeRequirement : 0f
            );
            Plugin.Log.LogInfo(
                $"[interact] button throw along the hand: charge {charge:0.00} (sent {items.throwChargeLevel:0.00}), {Vector3.Angle(aim, ThrowAimCue.LookDirection(c)):0} deg off the look"
            );
        }
    }

    /// <summary>
    /// CharacterItems.OnPickupAccepted (CharacterItems.cs:440-465, the master's answer to a pickup): vanilla equips
    /// the new slot (:457), which would swap a VR player's held item out of the hand holding it when the other, free
    /// hand only pocketed something. While such a pocketing pickup is pending
    /// (<see cref="PhysicalInteraction.TakePocketing"/>) that equip is skipped: the item stays in the pocket slot
    /// <c>Player.AddItem</c> gave it (Item.cs:617) and the held item stays in hand. Never for the temporary slot
    /// (250, Player.cs:137-141): vanilla fills it only with the item it equips, so that equip runs. Into empty hands
    /// that is a pickup that worked (the success tick); over a held item it swaps what is in hand, so the hand that
    /// asked gets a notice that says so, not the tick. A climber's temporary-slot item is dropped behind the hip
    /// instead (CharacterItems.cs:445-452): that hand gets the pockets-full cue (the grip refuses both up front; this
    /// covers pockets filled while the answer was on its way). Core <see cref="GripIntent.PickupAnswer"/> picks the
    /// cue; the success tick is <see cref="PhysicalInteraction.PickupAccepted"/>. Local only: the equip is the
    /// owner's own call. For slot 3 (a pack) vanilla equips nothing and drops a carried friend (CharacterItems.cs:459-462);
    /// the hand that asked starts its carry there (Inventory.PackHold.PickedUp). Beside a Held pack carry the held
    /// pack counts as no item: the pickup goes into the hand.
    /// </summary>
    [HarmonyPatch]
    internal static class KeepHeldOnPocket
    {
        /// <summary>The pocketing pickup's answer is running: <see cref="SkipEquip"/> drops its equip.</summary>
        internal static bool Active;

        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterItems), "OnPickupAccepted");

        private static void Prefix(CharacterItems __instance, byte slotID)
        {
            var c = Character.localCharacter;
            if (c == null || __instance != c.refs.items)
                return;
            try
            {
                bool pocketing = PhysicalInteraction.TakePocketing();
                Active = pocketing && slotID != GripIntent.TempSlot;
                var cue = GripIntent.PickupAnswer(
                    slotID,
                    c.data.isClimbingAnything,
                    c.data.currentItem != null
                        && !Inventory.PackHold.Instance.IsHeldCarry(c.data.currentItem)
                );
                bool? asked = PhysicalInteraction.PickupAccepted(
                    slotID,
                    cue: cue == PickupCue.Success
                );
                bool left = asked ?? !LocalHold.ItemInLeftHand;
                if (slotID == 3)
                {
                    if (asked.HasValue)
                        Inventory.PackHold.Instance.PickedUp(asked.Value);
                    else if (PhysicalInteraction.PendingHand(out bool pending))
                        Inventory.PackHold.Instance.PickedUp(pending);
                }
                if (cue == PickupCue.Dropped)
                    Affordance.DenyAtHand(left, DenyReason.PocketsFull);
                else if (cue == PickupCue.Swapped)
                    PhysicalInteraction.PickupSwapped(left);
            }
            catch (Exception e)
            {
                // A throw here would skip the pickup's answer and lose the item: let vanilla equip it.
                Active = false;
                PatchGuard.Fail<PhysicalInteractionFeature>(e);
            }
        }

        private static Exception Finalizer(Exception __exception)
        {
            Active = false;
            return __exception;
        }
    }

    /// <summary>Item.DenyPickupRPC (Item.cs:599-603, sent only when AddItem fails, :627, :639): the master refused a
    /// pickup and the item is back in the world. The only DenyPickupRPC handler: the hand that asked gets one refusal
    /// cue (<see cref="PhysicalInteraction.PickupDenied"/>).</summary>
    [HarmonyPatch]
    internal static class PickupDenied
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(Item), "DenyPickupRPC");

        // An RPC: a throw here would reach Photon's dispatch.
        private static void Postfix(Item __instance)
        {
            try
            {
                PhysicalInteraction.PickupDenied(__instance);
            }
            catch (Exception e)
            {
                PatchGuard.Fail<PhysicalInteractionFeature>(e);
            }
        }
    }

    /// <summary>CharacterItems.EquipSlot (CharacterItems.cs:482): skipped only inside a pocketing pickup's answer
    /// (<see cref="KeepHeldOnPocket"/>).</summary>
    [HarmonyPatch]
    internal static class SkipEquip
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterItems), "EquipSlot");

        private static bool Prefix() => !KeepHeldOnPocket.Active;
    }

    /// <summary>CharacterClimbing.Update (CharacterClimbing.cs:101, private). Since 3.1.0 climbToggledOn (:49) is set
    /// from the game's Climb input setting (:585-588), not a gamepad scheme VR never had; a latched climb ends on a use
    /// press and sets lettingGo (:152-157), which blocks every TryToStartWallClimb (:552) until a use release
    /// (:109-113). A grip climb holds while the grip is closed, so in VR with Grab to climb on the latch stays off, as
    /// in 3.0.1. A stale lettingGo (:51) from flat play is cleared too: there a use press sets it and StopClimbingRpc
    /// clears the latch at once (:152-158, :657), so it is left alone and blocks the next grip climb until a use
    /// release. With the latch kept off before :152 the game never sets lettingGo here, so any one seen is stale.
    /// Trigger climbing (Grab to climb off) keeps the game's setting. Skipped on games without
    /// ClimbInputSetting.</summary>
    [HarmonyPatch]
    internal static class ClimbHold
    {
        private static bool Prepare() => AccessTools.TypeByName("ClimbInputSetting") != null;

        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterClimbing), "Update");

        private static void Prefix(
            CharacterClimbing __instance,
            ref bool ___climbToggledOn,
            ref bool ___lettingGo
        )
        {
            if (
                (___climbToggledOn || ___lettingGo)
                && VRSession.Active
                && InteractConfig.Instance.PhysicalClimb
                && Character.localCharacter != null
                && Character.localCharacter.refs.climbing == __instance
            )
            {
                ___climbToggledOn = false;
                ___lettingGo = false;
            }
        }
    }
}
