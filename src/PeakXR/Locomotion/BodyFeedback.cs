using System.Reflection;
using HarmonyLib;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Interact;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Locomotion;

/// <summary>
/// What the body feels in VR where flat play shows a reticle or a bar out of view: the stamina limit on sprint and
/// jump (the wrist bar is on the arm, not in sight), a refused jump, an air jump or pal boost, the landing, fall danger
/// building before the game's fall damage, footing back after a ragdoll, a slope too steep to stand and the build-up to
/// passing out. Body cues go to the off hand (<see cref="FeelOff"/>), the body channel, so the dominant hand stays
/// the action channel; both hands (<see cref="FeelBoth"/>) only for a rare whole-body impact. Local only, through
/// ui.affordance; nothing goes over the network.
/// </summary>
internal static class BodyFeedback
{
    private static readonly StaminaOutCue StaminaOut = new();
    private static readonly FootingCue Footing = new();

    /// <summary>Head this close (m) to rock: the wall is felt before the view would fade (RigDriver).</summary>
    private const float WallNear = 0.3f;

    /// <summary>Seconds of the low-gravity end countdown (Affliction_LowGravity.cs:44 warns 1.5 s early).</summary>
    private const float FloatEndWarning = 1.5f;

    private static readonly Vector3[] WallProbes =
    {
        Vector3.forward,
        Vector3.back,
        Vector3.right,
        Vector3.left,
    };

    private static AccessTools.FieldRef<CharacterMovement, Character> owner;
    private static AccessTools.FieldRef<CharacterMovement, float> fallDamageTime;

    private static readonly SlideCue Slide = new();

    /// <summary>Seconds a hand's own refusal keeps priority over a body refusal (its ring is still up).</summary>
    private const float OwnCueSeconds = 1.5f;
    private static int jumps;
    private static float lastPassOut;
    private static int refusedFrame = -10;
    private static bool wallArmed = true;

    /// <summary>Jumps the local body took off (self-test).</summary>
    internal static int TakeOffs => jumps;

    /// <summary>Felt amplitude of the last landing's RUMBLE, 0 when it was too soft to feel (self-test).</summary>
    internal static float LastLanding { get; private set; }

    /// <summary>Which hands the last landing went to (self-test).</summary>
    internal static BodyHands LastLandingHands { get; private set; }

    /// <summary>Landings after half a second airborne, felt or not (self-test).</summary>
    internal static int Landings { get; private set; }

    /// <summary>Near-wall ticks sent, one per approach (self-test).</summary>
    internal static int WallTicks { get; private set; }

    /// <summary>The game's fall damage time (CharacterMovement.cs:128), 1.5 s in this build.</summary>
    internal static float FallDamageTime(Character c) =>
        fallDamageTime != null && c.refs.movement != null ? fallDamageTime(c.refs.movement) : 1.5f;

    /// <summary>Resolves the private members; called from <see cref="LocomotionFeature"/>'s Install.</summary>
    public static void Resolve()
    {
        owner = GameMember.Field<CharacterMovement, Character>("character");
        fallDamageTime = GameMember.Field<CharacterMovement, float>("fallDamageTime");
    }

    private static bool Mine(CharacterMovement m, out Character c)
    {
        c = VRSession.Active && owner != null ? owner(m) : null;
        return c != null && c.IsLocal;
    }

    private static bool DominantLeft => VRInput.LeftHanded;

    private static Vector3 Feet(Character c) =>
        c.data.isGrounded ? c.data.groundPos : c.Center + Vector3.down * 0.9f;

    /// <summary>A non-refusal feel (a <see cref="HapticVocabulary"/> pulse, felt units), recorded like
    /// ui.affordance's own.</summary>
    internal static void Feel(
        bool left,
        CueFeel feel,
        HapticPulse felt,
        HapticPriority priority = HapticPriority.Cue
    )
    {
        if (!Affordance.Enabled)
            return;
        bool delivered = Haptics.Play(left, felt, priority);
        CueLog.Capture.Feel(
            left,
            feel,
            felt.Amplitude,
            delivered,
            Haptics.Muted,
            Time.unscaledTime
        );
    }

    /// <summary>A body cue on the off hand, the body channel.</summary>
    internal static void FeelOff(
        CueFeel feel,
        HapticPulse felt,
        HapticPriority priority = HapticPriority.Cue
    ) => Feel(VRInput.OffHandLeft, feel, felt, priority);

    /// <summary>Both hands: only for a rare whole-body impact (a landing that hurt, a bridge giving way).</summary>
    internal static void FeelBoth(
        CueFeel feel,
        HapticPulse felt,
        HapticPriority priority = HapticPriority.Cue
    )
    {
        Feel(true, feel, felt, priority);
        Feel(false, feel, felt, priority);
    }

    /// <summary>Per frame from <see cref="LocomotionDriver"/>: the polled cues.</summary>
    public static void Tick(Character c)
    {
        if (!Affordance.Enabled || c == null || c.data.dead)
            return;
        var d = c.data;
        bool off = VRInput.OffHandLeft;

        // F1: control back after a ragdoll.
        if (Footing.Update(d.currentRagdollControll) && d.fullyConscious)
            FeelOff(CueFeel.Contact, HapticVocabulary.Tick);

        if (d.fullyPassedOut || d.passedOut)
            return;
        // A solo pause stops scaled time (PauseMenuHandler.cs:23): the body feels nothing new.
        bool stopped = !(Time.deltaTime > 0f);
        var feet = Feet(c);
        NearWall(c);

        // G9: low gravity about to end (Affliction_LowGravity.cs:42-46 warns 1.5 s early): a RAMP on the off hand
        // fills toward the moment gravity returns. Polled, not patched: nothing to miss if the warning call is inlined.
        if (
            !stopped
            && c.refs.afflictions.HasAfflictionType(
                Peak.Afflictions.Affliction.AfflictionType.LowGravity,
                out var low
            )
        )
        {
            float left = low.totalTime - low.timeElapsed;
            if (left > 0f && left < FloatEndWarning)
            {
                Affordance.Progress(
                    off,
                    BodyCues.CountdownUrgency(left, FloatEndWarning),
                    hold: false
                );
            }
        }

        // A7: a jump press the game turned down (see JumpTry), unless it became a climb grab.
        if (refusedFrame >= 0 && Time.frameCount > refusedFrame)
        {
            if (
                !d.isClimbingAnything
                && Time.frameCount - refusedFrame <= 3
                && BodyHand(DominantLeft, out bool hand)
            )
                Affordance.Deny(hand, feet, DenyReason.TooSoon);
            refusedFrame = -10;
        }

        // F3a: the status sum is over the top and passOutValue climbs to 1 over 5 s (Character.cs:1081-1103).
        bool rising = d.passOutValue > lastPassOut;
        lastPassOut = d.passOutValue;
        if (rising && d.passOutValue > 0.02f)
            Affordance.Danger(off, c.Center, d.passOutValue, hapticOnly: true);

        // A11: falling long enough to get hurt (CharacterMovement.cs:826-875): danger builds before the damage.
        if (!stopped && !d.isGrounded && !d.isClimbingAnything && c.refs.movement != null)
        {
            float u = BodyCues.FallUrgency(c.refs.movement.FallTime(), FallDamageTime(c));
            if (u > 0f)
                Affordance.Danger(off, feet, u, hapticOnly: true);
        }

        // A12: ground steeper than the game's max angle resets sinceFallSlide (CharacterMovement.cs:908-914), but
        // so does a steep edge under feet that stand (run 34: a beach lip during vr.63). Only a real slide (off the
        // ground, moving down, for 0.2 s) slips the feet, once.
        if (
            Slide.Update(
                d.sinceFallSlide < 0.1f && !d.isClimbingAnything,
                d.isGrounded,
                -d.avarageVelocity.y,
                Time.deltaTime
            ) && BodyHand(DominantLeft, out bool slipHand)
        )
            Affordance.Deny(slipHand, feet, DenyReason.TooSteep);
    }

    /// <summary>
    /// The hand that shows a body refusal (<see cref="BodyCueHand"/>): one that is not holding the item or
    /// gripping or pulling a trigger, and has no refusal of its own up, so a body cue never replaces the ring of what
    /// that hand is doing. False when both hands are busy and the preferred one's own cue is showing.
    /// </summary>
    internal static bool BodyHand(bool preferLeft, out bool left)
    {
        float now = Time.unscaledTime;
        return BodyCueHand.Pick(
            preferLeft,
            Busy(true),
            Busy(false),
            now - CueLog.Capture.Hand(true).ReasonAt < OwnCueSeconds,
            now - CueLog.Capture.Hand(false).ReasonAt < OwnCueSeconds,
            out left
        );
    }

    private static bool Busy(bool left)
    {
        var c = Character.localCharacter;
        ref var hand = ref VRInput.Hand(left);
        bool holds =
            c != null && c.data.currentItem != null && Avatar.LocalHold.ItemInLeftHand == left;
        return holds || hand.Grip > 0.5f || hand.Trigger > 0.5f;
    }

    /// <summary>
    /// A2: the real head coming within <see cref="WallNear"/> of rock, before RigDriver's fade would black the view:
    /// one TICK per approach, on the hand on that side, or the off hand for rock ahead or behind. It re-arms only once
    /// the head has left the zone. Only the hands react; the view never moves. Quiet while climbing, where the head is
    /// at the rock on purpose.
    /// </summary>
    private static void NearWall(Character c)
    {
        var head = VRRig.Instance != null ? VRRig.Instance.Head : null;
        if (
            head == null
            || !BodyGestures.WallTouchOn
            || c.data.isClimbingAnything
            || c.data.currentClimbHandle != null
        )
        {
            wallArmed = true;
            return;
        }
        var eye = head.position;
        var mask = HelperFunctions.terrainMapMask;
        if (!Physics.CheckSphere(eye, WallNear, mask, QueryTriggerInteraction.Ignore))
        {
            wallArmed = true;
            return;
        }
        if (!wallArmed)
            return;
        var yaw = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
        float best = float.PositiveInfinity;
        int side = 0;
        for (int i = 0; i < WallProbes.Length; i++)
        {
            if (
                Physics.Raycast(
                    eye,
                    yaw * WallProbes[i],
                    out var hit,
                    WallNear,
                    mask,
                    QueryTriggerInteraction.Ignore
                )
                && hit.distance < best
            )
            {
                best = hit.distance;
                side = i;
            }
        }
        // Rock only above or below the head (a deep stoop to the ground) is no wall: stay armed.
        if (float.IsPositiveInfinity(best))
            return;
        wallArmed = false;
        WallTicks++;
        bool left = side switch
        {
            2 => false,
            3 => true,
            _ => VRInput.OffHandLeft,
        };
        Feel(left, CueFeel.Contact, HapticVocabulary.Tick);
    }

    /// <summary>
    /// CharacterMovement.SetMovementState (CharacterMovement.cs:231, private): sets <c>isSprinting</c> and clears it
    /// with the toggle latch when regular stamina is out (:257-279). Running out mid-sprint or right after a jump, or
    /// asking to sprint with an empty bar (sprint held, or the latch PeakXR flipped before the game cleared it), gives
    /// the stamina refusal at the wrist hand: bar red, wrist raised.
    /// </summary>
    [HarmonyPatch]
    internal static class SprintState
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterMovement), "SetMovementState");

        private static void Prefix(
            CharacterMovement __instance,
            out (bool sprinting, bool latched) __state
        ) =>
            __state = Mine(__instance, out var c)
                ? (c.data.isSprinting, LocomotionPatches.SprintToggleEnabled(__instance))
                : (false, false);

        private static void Postfix(
            CharacterMovement __instance,
            (bool sprinting, bool latched) __state
        )
        {
            if (!Mine(__instance, out var c))
                return;
            NoteSprint(c, __instance, __state);
            if (!Affordance.Enabled)
                return;
            var (sprinting, latched) = __state;
            var d = c.data;
            var input = c.input;
            bool empty = !c.infiniteStam && d.currentStamina < 0.005f;
            bool body = !d.isClimbingAnything && d.fullyConscious;
            bool wanted =
                body
                && d.isGrounded
                && input.movementInput.y > 0.01f
                && (input.sprintIsPressed || latched);
            bool exerting = body && (sprinting || d.sinceJump < 0.5f);
            if (
                StaminaOut.Update(empty, exerting, wanted, Time.unscaledTime)
                && BodyHand(!DominantLeft, out bool hand)
            )
                Affordance.DenyStamina(hand);
        }

        /// <summary>Time of the last sprint line; changes without a click inside <see cref="QuietGap"/> of it are only
        /// counted, so held sprint or the arm swing on an empty bar (sprint flips on and off about once a second as the
        /// bar regens past the threshold and drains again) cannot bury the click lines.</summary>
        private static float lastLine = float.NegativeInfinity;
        private static int quietFlips;
        private const float QuietGap = 2f;

        /// <summary>One line per stick click, and per sprint change without one at most every <see cref="QuietGap"/>
        /// seconds (#450), with what asked for sprint: a click, the arm swing, the held button, or nothing (the game cleared
        /// the latch: stick back, stamina out). <c>before</c> is the previous frame's isSprinting and the latch after
        /// PeakXR's flip, before the game's clear. Allocation-free when nothing is logged.</summary>
        private static void NoteSprint(
            Character c,
            CharacterMovement m,
            (bool sprinting, bool latched) before
        )
        {
            // Deconstructed like Postfix: BUTR's Harmony003 misreads a member read on a patch-class tuple as a write.
            var (wasSprinting, latched) = before;
            int clicks = LocomotionInput.SprintClicks;
            LocomotionInput.SprintClicks = 0;
            var d = c.data;
            bool changed = d.isSprinting != wasSprinting;
            if (changed && clicks == 0)
                quietFlips++;
            // Without a click: wait out the gap, then one line with the settled state if anything changed meanwhile.
            if (clicks == 0 && (quietFlips == 0 || Time.unscaledTime - lastLine < QuietGap))
                return;
            int quiet = changed && clicks == 0 ? quietFlips - 1 : quietFlips;
            quietFlips = 0;
            lastLine = Time.unscaledTime;
            var input = c.input;
            string change = !changed
                ? d.isSprinting
                    ? "stays on"
                    : "stays off"
                : d.isSprinting
                    ? "on"
                    : "off";
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[player.locomotion] t{Time.unscaledTime:0.00} sprint {change}: {clicks} stick click(s), mode {(LocomotionConfig.SprintToggle ? "toggle" : "hold")}, latch {latched}->{LocomotionPatches.SprintToggleEnabled(m)}, held {input.sprintIsPressed} (arm swing {BodyGestures.Swinging}), stick forward {input.movementInput.y:0.00}, grounded {d.isGrounded}, stamina {d.currentStamina:0.00}{(c.infiniteStam ? " (infinite)" : "")}{(quiet > 0 ? ", hidden unclicked changes " + quiet.ToString(System.Globalization.CultureInfo.InvariantCulture) : "")}"
                )
            );
        }
    }

    /// <summary>
    /// CharacterMovement.TryToJump (CharacterMovement.cs:409, private): a press the game turns down (past the 0.2 s
    /// coyote time, within 0.3 s of the last jump) sends no JumpRpc. That refusal gets TooSoon at the feet (next
    /// frame, in <see cref="Tick"/>), so
    /// mashing jump in the air feels different from a jump. Climbing, a handle, struggling, passed out, a jetpack
    /// and a jump still charging are not refusals of a jump and stay quiet.
    /// </summary>
    [HarmonyPatch]
    internal static class JumpTry
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterMovement), "TryToJump");

        private static void Prefix(out int __state) => __state = jumps;

        private static void Postfix(CharacterMovement __instance, int __state)
        {
            if (jumps != __state || !Mine(__instance, out var c))
                return;
            var d = c.data;
            if (
                d.fullyPassedOut
                || !d.fullyConscious
                || d.isClimbingAnything
                || d.currentClimbHandle != null
                || d.chargingJump
                || c.refs.afflictions.isStruggling
                || (__instance.hasJetpack && !d.isGrounded)
            )
                return;
            // Judged next frame: the same press may start a jump-to-climb grab (CharacterClimbing.cs:69-79).
            refusedFrame = Time.frameCount;
        }
    }

    /// <summary>CharacterMovement.JumpRpc(bool) (CharacterMovement.cs:620, [PunRPC], runs at once on the sender):
    /// the local body takes off. A plain jump is not felt (the player pressed it); an air jump is a THUNK on the off
    /// hand. A pal jump boost is felt in SocialHands.UpdatePalJump, behind its own settings.</summary>
    [HarmonyPatch]
    internal static class TakeOff
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterMovement), "JumpRpc", new[] { typeof(bool) });

        // JumpRpc spends a ground jump first, then an amulet charge (CharacterMovement.cs:636-645).
        private static void Prefix(CharacterMovement __instance, out bool __state) =>
            __state =
                Mine(__instance, out var c) && c.data.jumpsRemaining <= 0 && c.data.extraJumps > 0;

        private static void Postfix(CharacterMovement __instance, bool __state)
        {
            if (!Mine(__instance, out _))
                return;
            jumps++;
            if (!__state)
                return;
            // A9: a spent amulet charge is felt, so it reads apart from a plain jump.
            FeelOff(CueFeel.Contact, HapticVocabulary.Thunk());
            Affordance.Play(CueSound.WouldWork, __instance.transform.position, 0.6f);
        }
    }

    /// <summary>CharacterMovement.Land (CharacterMovement.cs:812, private): after half a second in the air, a RUMBLE
    /// scaled by the impact speed (the same velocity fall damage reads, :856-858), nothing for a soft one. The off hand
    /// feels it, both hands when the landing hurt: CheckFallDamage (:826-851) needs FallTime past fallDamageTime and
    /// MaxVelDmg (:854-858) at 0.025 or more (about 10.9 m/s down). A landing that hurt plays at Alert, so the fall
    /// ALARM still on the off hand (Alert, Affordance.Danger) cannot drop it; an unhurt landing stays at Cue.</summary>
    [HarmonyPatch]
    internal static class Landing
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterMovement), "Land");

        private static void Prefix(CharacterMovement __instance)
        {
            if (!Mine(__instance, out var c) || !(c.data.sinceGrounded > 0.5f))
                return;
            var d = c.data;
            float speed = Mathf.Max(-d.avarageLastFrameVelocity.y, -d.avarageVelocity.y);
            // The game's own injury test: min(max(FallFactor, 0.05), MaxVelDmg) >= 0.025 reduces to MaxVelDmg's.
            bool hurt =
                __instance.FallTime() > FallDamageTime(c)
                && Mathf.Pow(Mathf.InverseLerp(10f, 20f, -d.avarageLastFrameVelocity.y), 1.5f)
                    >= 0.025f;
            Landings++;
            LastLandingHands = BodyCues.LandingHands(speed, hurt);
            LastLanding =
                LastLandingHands == BodyHands.None ? 0f : BodyCues.LandingAmplitude(speed);
            var rumble = HapticVocabulary.Rumble(LastLanding, BodyCues.LandingSeconds(speed));
            if (LastLandingHands == BodyHands.Both)
                FeelBoth(CueFeel.Contact, rumble, HapticPriority.Alert);
            else if (LastLandingHands == BodyHands.Off)
                FeelOff(CueFeel.Contact, rumble);
        }
    }
}
