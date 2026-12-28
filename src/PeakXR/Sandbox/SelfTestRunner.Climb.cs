using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact.Climb;
using PeakXR.Locomotion;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using PeakXR.XR;
using Photon.Pun;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// Body-gesture and climb-hand steps of the scripted-hands run. player.locomotion <see cref="BodyGestures"/>: a
/// scripted head dip must crouch the character, and alternating arm swings with the stick forward must sprint.
/// interact.physical <see cref="ClimbHands"/>: a rope shot into the air, a placed piton and (after the Tropics
/// jump) a jungle vine are gripped, pulled and let go with scripted hands. A step whose object cannot be set up is
/// SKIP with the reason.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Undoes what a body step changed (head dip, the user's ArmSwingSprint value). The step runner drops a
    /// timed-out or failed step without disposing it, so a finally block would not run; this does, after the step.</summary>
    Action bodyRestore;

    IEnumerator BodySteps()
    {
        yield return Restoring("vr.40-physical-crouch", 30f, CrouchStep());
        yield return Restoring("vr.41-arm-swing-sprint", 20f, ArmSwingStep());
        yield return Restoring("vr.257-arm-swing-jump", 20f, ArmSwingJumpStep());
        yield return Restoring("vr.475-stick-sprint-jump", 20f, StickSprintJumpStep());
        yield return Restoring("vr.45-lean", 180f, LeanStep());
        yield return Restoring("vr.45b-head-turn", 130f, HeadTurnStep());
        yield return Restoring("vr.45c-torso-cases", 320f, TorsoCasesStep());
        yield return Restoring("vr.45d-straight-again", 90f, StraightAgainStep());
        yield return Restoring("vr.45e-fast-spin", 120f, FastSpinStep());
        yield return Restoring("vr.273-look-down-step-back", 100f, LookDownStep());
        yield return Restoring("vr.300-snap-turn-step", 130f, SnapTurnStepStep());
        yield return Restoring("vr.301-room-step", 120f, RoomStepStep());
        yield return Restoring("vr.301b-rest-move-on", 120f, RestMoveOnStep());
        yield return Restoring("vr.302-glance-still", 70f, GlanceStillStep());
        yield return Restoring("vr.303-belt-look-down", 45f, BeltLookDownStep());
        yield return Restoring("vr.304-push-moves-view", 40f, PushMovesViewStep());
        yield return Restoring("vr.305-wind-through-glance", 200f, WindThroughGlanceStep());
        // Budgets include the up-to-3 s baseline wait and a recenter per restore.
        yield return Restoring("vr.307-ledge-lean", 220f, LedgeLeanStep());
        yield return Restoring("vr.308-recenter-turned", 80f, RecenterTurnedStep());
        yield return Restoring("vr.341c-run-recenter", 70f, RunRuntimeRecenterStep());
        yield return Restoring("vr.309-stick-snap", 45f, StickSnapStep());
        yield return Restoring("vr.309b-stick-forward", 30f, StickHeldStep(right: false));
        // 40 s: the no-debt control walk adds a recenter, its waits and a 1 s walk (about 4-5 s).
        yield return Restoring("vr.309c-stick-right", 40f, StickHeldStep(right: true));
        yield return Restoring("vr.309d-stick-wall", 30f, StickWallStep());
        yield return Restoring("vr.309e-stick-hand", 40f, StickHandStep());
        yield return Restoring("vr.310-body-held", 70f, BodyHeldStep());
        yield return Restoring("vr.310b-paused-recenter", 40f, PausedRecenterStep());
        yield return Restoring("vr.311-item-snap", 80f, ItemSnapStep());
        yield return Restoring("vr.312-glance-from-rest", 90f, GlanceFromRestStep());
        yield return Restoring("vr.317-step-warning", 240f, StepWarningStep());
        yield return Restoring("vr.318-view-hold-reach", 60f, ViewHoldReachStep());
        yield return Restoring("vr.319-two-arm-swing", 90f, TwoArmSwingStep());
        yield return Restoring("vr.321-drop-on-foot", 110f, DropOnFootStep());
        yield return Restoring("vr.314-idle-eyes", 100f, IdleEyesStep());
        yield return Restoring("vr.315-pivot-probe", 180f, PivotProbeStep());
        yield return Restoring("vr.395-walk-forward-stick", 55f, WalkForwardStep(room: false));
        yield return Restoring("vr.396-walk-forward-room", 55f, WalkForwardStep(room: true));
        yield return Restoring("vr.397-walk-arm-swing", 90f, WalkArmSwingStep());
        yield return HandStep("vr.42-rope-hand-over-hand", 50f, RopeStep());
        yield return WarpBack();
        yield return HandStep("vr.43d-rope-to-vine", 90f, RopeToVineStep());
        yield return WarpBack();
        yield return Restoring("vr.42f-rope-to-rock", 180f, LineToRockStep(chain: false));
        yield return WarpBack();
        yield return Restoring("vr.43f-chain-to-rock", 180f, LineToRockStep(chain: true));
        yield return WarpBack();
        yield return HandStep("vr.44-piton-hang", 30f, PitonStep());
        yield return Restoring("vr.46-lunge", 45f, LungeStep());
        yield return ClimbSteps();
    }

    /// <summary>One step per climb, rope, handle and grab mechanic (interact.physical). Each asserts the motion's
    /// outcome and its cue; the rope and prop steps return to the spawn after themselves.</summary>
    IEnumerator ClimbSteps()
    {
        yield return Restoring("vr.46b-lunge-too-soon", 30f, LungeTooSoonStep());
        yield return Restoring("vr.46c-reach-no-lunge", 30f, ReachNoLungeStep());
        yield return Restoring("vr.258-stick-lunge", 30f, StickLungeStep());
        yield return Restoring("vr.47-climb-deny-reach", 30f, ClimbDenyReachStep());
        yield return Restoring("vr.47b-free-hand-pocket", 25f, FreeHandPocketStep());
        yield return Restoring("vr.460-point-at-item", 45f, PointAtItemStep());
        yield return Restoring("vr.460b-seated-low-thin-item", 45f, SeatedLowThinStep());
        yield return Restoring("vr.602-point-pickup", 130f, PointPickupStep());
        yield return Restoring("vr.602b-glow-takes", 480f, GlowTakesStep());
        yield return WarpBack();
        yield return Restoring("vr.618-feed-front", 10f, FeedFrontStep());
        yield return Restoring("vr.652-spawned-dagger-grab", 45f, SpawnedDaggerGrabStep());
        // A lip within 60 m and a warp onto it; back to spawn after.
        yield return Restoring("vr.420b-ledge-spot", 30f, LedgeSpotStep());
        yield return WarpBack();
        yield return Restoring("vr.47e-arrive-in-closed-grip", 75f, ArriveInClosedGripStep());
        yield return Restoring("vr.238-grip-toggle-item", 25f, GripToggleItemStep());
        yield return Restoring(
            "vr.441-grip-toggle-unlatch-no-use",
            25f,
            GripToggleUnlatchNoUseStep()
        );
        yield return Restoring("vr.47f-grab-on-slope", 30f, GrabOnSlopeStep());
        yield return Restoring("vr.61b-two-hands-optional", 25f, TwoHandsOptionalStep());
        yield return Restoring("vr.251-hook-pull-first-person", 45f, HookPullStep());
        yield return WarpBack();
        yield return Restoring("vr.251b-hook-pull-let-go", 45f, HookPullStep(letGo: true));
        yield return WarpBack();
        yield return Restoring("vr.353-hook-hand-catch", 45f, HookPullStep(hookHand: true));
        yield return WarpBack();
        yield return Restoring("vr.48-climb-deny-steep", 30f, ClimbDenySteepStep());
        yield return Restoring("vr.48b-surface-texture", 30f, EasyHoldQuietStep());
        yield return Restoring("vr.49-condor", 30f, CondorStep());
        yield return Restoring("vr.50-climb-hover", 30f, ClimbHoverStep());
        yield return Restoring("vr.449-trigger-at-ring-hint", 30f, TriggerAtRingStep());
        yield return Restoring("vr.51-air-grip", 30f, AirGripStep());
        yield return Restoring("vr.51b-falling-catch", 30f, FallingCatchStep());
        yield return Restoring("vr.52-climb-empty", 40f, ClimbEmptyStep());
        yield return Restoring("vr.253-climb-fist-no-piton", 40f, ClimbFistNoPitonStep());
        yield return Restoring("vr.268-climb-hand-piton", 40f, ClimbHandPitonStep());
        yield return Restoring("vr.255-climb-grip-no-pickup", 35f, ClimbGripNoPickupStep());
        yield return Restoring("vr.398-belt-tick-climbing", 35f, BeltTickClimbingStep());
        yield return Restoring("vr.53-forced-detach", 30f, ForcedDetachStep());
        yield return Restoring("vr.237-grip-toggle-climb", 40f, GripToggleClimbStep());
        yield return Restoring("vr.177-climb-toggle-grip", 40f, ClimbToggleGripStep());
        yield return Restoring("vr.54-mantle", 60f, MantleStep());
        yield return Restoring("vr.44b-handle-rest", 30f, HandleRestStep());
        yield return Restoring("vr.44d-hammer-spike", 40f, HammerSpikeStep());
        yield return Restoring("vr.267-piton-close-wall", 40f, PitonCloseWallStep());
        yield return Restoring("vr.393-hand-change-at-wall", 40f, HandChangeAtWallStep());
        yield return Restoring("vr.393b-tracking-loss-weld", 30f, TrackingLossWeldStep());
        yield return Restoring("vr.44f-spike-second-slot", 40f, SpikeSecondSlotStep());
        yield return Restoring("vr.44e-item-hand-no-hang", 35f, ItemHandNoHangStep());
        yield return Restoring("vr.55-handle-occupied", 30f, HandleOccupiedStep());
        yield return Restoring("vr.56-fragile-piton", 40f, FragilePitonStep());
        yield return Restoring("vr.42b-rope-pump", 45f, RopePumpStep());
        yield return WarpBack();
        yield return Restoring("vr.42e-rope-lean-calm", 40f, RopeLeanCalmStep());
        yield return WarpBack();
        yield return Restoring("vr.42d-pump-not-mine", 40f, RopePumpNotMineStep());
        yield return WarpBack();
        yield return Restoring("vr.42c-rope-end-stop", 40f, RopeEndStep());
        yield return WarpBack();
        yield return Restoring("vr.57-rope-deny-stamina", 40f, RopeDenyStaminaStep());
        yield return WarpBack();
        yield return Restoring("vr.58-rope-deny-unanchored", 40f, RopeUnanchoredStep());
        yield return WarpBack();
        yield return HandStep("vr.629-far-rope-fist", 40f, FarRopeFistStep());
        yield return WarpBack();
        yield return Restoring("vr.58b-breakable-anchor", 45f, BreakableAnchorStep());
        yield return WarpBack();
        yield return Restoring("vr.261-vr-restart-mid-hang", 55f, VRRestartHangStep());
        yield return WarpBack();
    }

    /// <summary>
    /// Offline: <see cref="SandboxActions.PlaceWall"/> (7 m of face, far above <see cref="LungeHeadroom"/>) moved so
    /// its face stands 0.6 m ahead of the settled player, its face and the ground there. Removed after the step.
    /// Placed 3 m out, the warp to its front left the body 1.1 m short of the spot (run 32: warped to
    /// (24.70, 1.84, -372.05), next seen at (23.71, 2.65, -372.51)) and the grip 1.55 m from the eye, past the
    /// hand-cast grab's 1.25 m.
    /// </summary>
    bool LungeWall(Character c, out RaycastHit wall, out Vector3 stand)
    {
        wall = default;
        stand = default;
        var placed = SandboxActions.PlaceWall();
        if (placed == null)
            return false;
        OnRestore(() =>
        {
            if (placed != null)
                UnityEngine.Object.Destroy(placed);
        });
        // Half the wall's 0.5 m thickness behind the face.
        var ahead = Flat(placed.transform.forward);
        var at = c.Center + ahead * (0.6f + 0.25f);
        placed.transform.position = new Vector3(at.x, Feet(c).y + 3f, at.z);
        Physics.SyncTransforms();
        var mask = HelperFunctions.terrainMapMask;
        if (
            !Physics.Raycast(
                c.Center,
                Flat(placed.transform.position - c.Center),
                out wall,
                8f,
                mask,
                QueryTriggerInteraction.Ignore
            )
            || wall.collider.gameObject != placed
        )
            return false;
        var front = wall.point + Flat(wall.normal) * 0.6f;
        if (
            !Physics.Raycast(
                front + Vector3.up * 2f,
                Vector3.down,
                out var ground,
                6f,
                mask,
                QueryTriggerInteraction.Ignore
            )
        )
            return false;
        stand = ground.point + Vector3.up * 0.1f;
        return true;
    }

    /// <inheritdoc cref="SandboxActions.CentreOver"/>
    static Vector3 CentreOver(Character c, Vector3 stand) => SandboxActions.CentreOver(c, stand);

    /// <summary>Back to the spawn, standing on the ground under it. The game's own command (<c>Character.WarpToSpawn</c>,
    /// Character.cs:2338) puts the centre on the spawn point, 0.11 m over the beach's sand: 295 of 432 logged warps read
    /// the hip 0.8 m low, and 49 of them for about a second before physics threw the body out of the ground. vr.54 judged
    /// one of those throws as its own.</summary>
    static void WarpToSpawn(Character c)
    {
        if (c != null && SpawnPoint.allSpawnPoints.Count > 0)
            SandboxActions.Warp(
                c,
                CentreOver(c, StandUnder(SpawnPoint.allSpawnPoints[0].transform.position))
            );
    }

    /// <summary>Face above the grip vr.46 needs: the 0.4 m pull, the ~1.4 m jump and the catch above the body. Run 29's
    /// wall (1.2 m proven) ran out under the jump, the game ended the climb and there was nothing left to catch.</summary>
    const float LungeHeadroom = 2.8f;

    /// <summary>Least rise from the throw to the catch that proves the lunge moved the body (m), not only the jump
    /// clock: about half of what run 43 measured (0.66 m in 0.24 s).</summary>
    const float LungeMinRise = 0.3f;

    /// <summary>
    /// vr.46: the climb lunge (interact.physical <c>TryLunge</c>, <see cref="ClimbInput.Lunge"/>). Climbing on one hand,
    /// that hand thrown upward faster than <c>Interaction.LungeSpeed</c> as it lets go queues the sprint press the
    /// game's climb jump reads (CharacterClimbing.cs:128); <c>RPCA_ClimbJump</c> (:248-255) resets
    /// <c>sinceClimbJump</c>. The hand then catches the wall inside the lunge grace and the climb never ended. Out of
    /// stamina (god mode off; the game refuses the jump from <c>outOfStaminaFor</c> 0.5 s, :128) the same throw gets
    /// the NoStamina buzz (no ring) and no jump.
    /// </summary>
    IEnumerator LungeStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var cfg = Interact.InteractConfig.Instance;
        if (!cfg.ArmLunge)
        {
            stepSkip = "Interaction.ArmLunge off";
            yield break;
        }
        // The sandbox's 7 m test wall offline, so the catch is always tested; online, a tall enough map wall.
        if (
            !LungeWall(c, out var wall, out var stand)
            && !FindWall(c, out wall, out stand, LungeHeadroom)
        )
        {
            NoWallFound();
            yield break;
        }
        SandboxActions.Warp(c, CentreOver(c, stand));
        yield return Wait(0.5f);
        yield return WaitFor(() => !c.warping, 3f);
        yield return Wait(1.5f);
        rig.RotateYaw(Vector3.SignedAngle(Flat(rig.Head.forward), -Flat(wall.normal), Vector3.up));
        yield return Wait(0.6f);
        // I4's baseline standing before the climb (the hang is never a rest); I1 runs across the root switches.
        yield return StanceJudges.Baseline();
        bool left = VRInput.LeftHanded;
        // A lunge starts from a hold up by the head: the arm then flings up and lets go above the shoulder
        // (LungeIntent). Run 58 held at the chest, and the 0.25 s of rising grip before the release pushed the body
        // down the wall until the climb broke.
        if (!WallInFront(c, wall, LungeHoldUp, out var hit))
        {
            Fail($"wall not in front after the warp (wall {wall.point}, body {c.Center})");
            yield return LetGoAll(c);
            yield break;
        }
        yield return MoveTo(left, () => hit.point + hit.normal * 0.04f, 0.5f);
        if (OverReach(left) is { } far)
        {
            Fail(far);
            yield return LetGoAll(c);
            yield break;
        }
        yield return GripTo(left, 1f, 0.1f);
        yield return WaitFor(() => c.data.isClimbing, 2f);
        if (!c.data.isClimbing)
        {
            SetupFailed(
                $"the setup grab started no climb ({PeakXR.Interact.PhysicalInteraction.LastGripNote})"
            );
            yield return LetGoAll(c);
            yield break;
        }
        // Pull up first (as vr.15), so the throw's own pull-down cannot set the feet back on the ground.
        yield return PullDown(left, 0.4f, 0.6f);
        // The game takes a climb jump at most once a second (CharacterClimbing.cs:128).
        yield return WaitFor(() => c.data.sinceClimbJump > 1.1f, 2f);
        yield return Wait(0.3f);
        // The jump carries the body about 1.4 m up the wall (playerSlide 8 decays to 0 in ~0.4 s, CharacterClimbing.cs:257,
        // :358-359) and the catch reaches 0.3 m above the centre. FindWall only proves 1.2 m of face, so on a lower wall
        // the requested position leaves the face, the game ends the climb (:281-286) and the body tops out: nothing to catch.
        bool roomy =
            Terrain(c.Center + Vector3.up * 2f, -Flat(wall.normal), 2f, out var top)
            && ClimbRules.GrabAngleOk(Vector3.Angle(top.normal, Vector3.up));

        // A climb lost in the pull-up or the jump wait leaves nothing to throw from: the harness's miss, not the lunge's.
        if (!c.data.isClimbing)
        {
            SetupFailed(
                $"the climb ended before the fling ({PeakXR.Interact.PhysicalInteraction.LastGripNote})"
            );
            yield return LetGoAll(c);
            yield break;
        }
        // The throw: 0.15 s straight up, let go 70 % of the way at twice the lunge speed (at least 4 m/s).
        float speed = Mathf.Max(2f * cfg.LungeSpeed, 4f);
        var from = Script(left).Position;
        float jumpBefore = c.data.sinceClimbJump;
        float whooshMark = CueMark();
        PeakXR.Interact.PhysicalInteraction.LastLungeNote = "";
        yield return FlingRelease(left, from, speed);
        if (flingReleased == float.MaxValue)
        {
            SetupFailed("the fling never let go (the hand script stopped running)");
            yield return LetGoAll(c);
            yield break;
        }
        float released = Now;
        // The rise counts from the release: the gripped 0.25 s fling pushes the body down the wall first (run 57: from
        // the fling's start the same jump read 0.23 m against 0.58 m for run 56's shorter swing).
        float y0 = flingReleaseY;
        yield return WaitFor(() => c.data.sinceClimbJump < Mathf.Min(jumpBefore, 0.5f), 0.4f);
        bool jumped = c.data.sinceClimbJump < Mathf.Min(jumpBefore, 0.5f);
        // A local copy: the stamina block's second fling below overwrites the note.
        string lungeNote = PeakXR.Interact.PhysicalInteraction.LastLungeNote is { Length: > 0 } ln
            ? ln
            : "TryLunge not reached (release action not Climb); last grip: "
                + PeakXR.Interact.PhysicalInteraction.LastGripNote;
        float jumpAfter = Now - released;
        if (!roomy)
        {
            if (!jumped)
                Fail(
                    $"the throw did not make the game's climb jump ({speed:0.0} m/s throw, lunge from {cfg.LungeSpeed:0.0}); lunge: {lungeNote}"
                );
            else
                SetupFailed(
                    $"climb jump True {jumpAfter:0.00} s after the release, catch not tested: no climbable face 2 m above the body, the lunge tops out this wall"
                );
            yield return LetGoAll(c);
            yield break;
        }
        // Catch: the same hand back on the wall in front of the body, inside the grace.
        // The body rises with the jump: the catch point is the wall in front of it, read every frame.
        var catchAt = hit.point + hit.normal * 0.04f;
        yield return MoveTo(
            left,
            () =>
                catchAt = WallInFront(c, wall, 0.3f, out var again)
                    ? again.point + again.normal * 0.04f
                    : catchAt,
            0.15f
        );
        yield return GripTo(left, 1f, 0.05f);
        yield return WaitFor(
            () => PeakXR.Interact.PhysicalInteraction.HandAction(left) == GripPressAction.Climb,
            0.5f
        );
        float caughtAfter = Now - released;
        bool caught =
            PeakXR.Interact.PhysicalInteraction.HandAction(left) == GripPressAction.Climb
            && c.data.isClimbing;
        // A climb that ended and started again on the catch restarts the game's own clock (CharacterClimbing.cs:589);
        // that clock keeps running after a climb ends (:108), so an ended climb is read from isClimbing.
        var sinceStart = PeakXR.Interact.PhysicalInteraction.SinceLastClimbStarted;
        bool unbroken =
            c.data.isClimbing
            && (sinceStart == null || sinceStart(c.refs.climbing) > caughtAfter - 0.05f);
        string gripNote = PeakXR.Interact.PhysicalInteraction.LastGripNote;
        float rise = c.Center.y - y0;
        bool whoosh = ClimbCues.Since(ClimbCue.Whoosh, left, whooshMark, out _);
        yield return Shot("vr-46-lunge");

        // Out of stamina: the same throw is refused with the stamina cue, and the game takes no jump.
        string refusal = "refusal not checked (UI.ActionHints off)";
        if (UI.Affordances.Affordance.Enabled && caught)
        {
            // God mode off (Run turns it back on) and the bar empty; the loop holds it there against regeneration.
            SandboxActions.SetStamina(0f, 0f);
            float drainEnd = Now + 3f;
            while (
                Now < drainEnd && (c.data.outOfStaminaFor < 0.6f || c.data.sinceClimbJump < 1.1f)
            )
            {
                c.data.currentStamina = 0f;
                c.data.extraStamina = 0f;
                yield return null;
            }
            UI.Affordances.Affordance.ResetGate();
            int denials = UI.Affordances.Affordance.Count;
            float noJumpBefore = c.data.sinceClimbJump;
            bool climbingAtThrow = c.data.isClimbing;
            from = Script(left).Position;
            float mark = CueMark();
            yield return FlingRelease(left, from, speed);
            bool Denied() =>
                UI.Affordances.Affordance.Count > denials
                && UI.Affordances.Affordance.LastReason == DenyReason.NoStamina
                && UI.Affordances.Affordance.LastLeft == left;
            // The stamina refusal on the throwing hand: its buzz alone (the game's bar shows the rest).
            yield return ExpectBuzz(left, DenyReason.NoStamina, mark, 1.5f);
            bool denied = Denied();
            // ExpectCue has proven the ring drawn and readable. CueCheck asks whether it is still drawn now, but a
            // refusal on a release (the grip already open) is not held, so it may have faded (run 34).
            bool noJump = c.data.sinceClimbJump >= noJumpBefore;
            SandboxActions.SetGodMode(true);
            refusal =
                $"out of stamina {c.data.outOfStaminaFor:0.0} s (climbing {climbingAtThrow}): denied {denied}"
                + $" ({UI.Affordances.Affordance.LastReason}), no jump {noJump}; {cueNote}";
            if (!denied)
                Fail("no NoStamina refusal for a lunge without stamina: " + refusal);
            else if (!noJump)
                Fail("the game took the climb jump without stamina: " + refusal);
        }
        var note = F(
            $"climb jump {jumped} {jumpAfter:0.00} s after the release ({speed:0.0} m/s throw, lunge from {cfg.LungeSpeed:0.0}), whoosh {whoosh}, caught {caught} after {caughtAfter:0.00} s (grace 0.6 s), climb unbroken {unbroken}, rose {rise:0.00} m; {refusal}"
        );
        if (!jumped)
            Fail("the throw did not make the game's climb jump: " + note + "; lunge: " + lungeNote);
        else if (!whoosh)
            Fail("the lunge made no whoosh: " + note);
        else if (!caught)
            Fail($"the hand did not catch the wall after the lunge: {note}; last grip: {gripNote}");
        else if (!unbroken)
            Fail("the climb ended between the lunge and the catch: " + note);
        // The jump's slide lifts the body about 1.4 m (above); half of the 0.66 m run 43 rose by the catch.
        else if (rise < LungeMinRise)
            Fail("the climb jump did not carry the body up: " + note);
        Note(note);
        yield return LetGoAll(c);
    }

    IEnumerator Restoring(string id, float timeout, IEnumerator body)
    {
        // A filtered run skips the wrapper's setup and teardown too, not only the step.
        if (Filtered(id))
            yield break;
        try
        {
            yield return HandStep(id, timeout, body);
        }
        finally
        {
            var restore = bodyRestore;
            bodyRestore = null;
            restore?.Invoke();
        }
    }

    /// <summary>Run after the Tropics jump: the only biome with jungle vines.</summary>
    IEnumerator VineSteps()
    {
        // Restoring: each grabs the vine from the test ledge (VineLedge), which must go after the step.
        yield return Restoring("vr.43-vine", 45f, VineStep());
        yield return Restoring("vr.43b-vine-look-back", 45f, VineLookBackStep());
        yield return Restoring("vr.43c-vine-slide", 30f, VineSlideStep());
        yield return Restoring("vr.59-vine-deny-stamina", 40f, VineDenyStaminaStep());
    }

    /// <summary>vr.40: a 15 % bow (a look at the belt, a nod) must not crouch; the head held 40 % of standing height
    /// low sets <c>CharacterData.isCrouching</c> (CharacterMovement.cs:228); back up, it clears. The physical crouch
    /// enters at 20 % (<see cref="PhysicalCrouch.EnterFraction"/>). Its stance clauses: at the 40 % crouch the view's
    /// height over the step's own ray from the feet changes by the scripted head's drop times the rig scale, within
    /// 0.03 m (<c>vr.40-crouch</c>); and with <c>Locomotion.CrouchDepth</c> at 0.1, a 15 % bow with the head pitched 70
    /// degrees down on its neck does not crouch (<c>vr.40-pitched-bow</c>): most of that drop is the pitch.</summary>
    IEnumerator CrouchStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (!BodyGestures.CrouchOn || rig.SeatedMode)
        {
            stepSkip = "Locomotion.PhysicalCrouch off or seated mode";
            yield break;
        }
        float eye = RigMath.TrackedEyeHeight(rig.HeightOffset);
        float standing = XRRuntimeInfo.FloorTracking
            ? eye
            : HeightCalibration.DefaultStandingEyeHeight;
        float low = eye - standing * 0.4f;
        float bow = eye - standing * 0.15f;
        // Standing first: the drop the view must follow is the scripted head's own, from the calibrated eye height.
        float headY = eye;
        var hands = applyHands;
        Plugin.Settings.TryGetEntry<float>("Locomotion", "CrouchDepth", out var depth);
        float depthWas = depth != null ? depth.Value : 0f;
        bodyRestore = () =>
        {
            if (depth != null)
                depth.Value = depthWas;
            ReleaseHead();
            if (VRInput.TestOverride != hands && VRInput.TestOverride != IdleHands)
                VRInput.TestOverride = finished ? null : IdleHands;
        };
        VRInput.TestOverride = () =>
        {
            hands();
            var p = VRInput.HeadPosition;
            p.y = headY;
            VRInput.HeadPosition = p;
        };
        yield return Wait(0.5f);
        yield return StanceJudges.Baseline();
        float standView = ViewOverGround(c, rig);
        headY = bow;
        yield return Wait(1f);
        bool bowCrouched = c.data.isCrouching;
        headY = low;
        yield return WaitFor(() => c.data.isCrouching, 2f);
        bool crouched = c.data.isCrouching;
        yield return Wait(0.6f);
        float lift = rig.CrouchLift;
        float crouchView = ViewOverGround(c, rig);
        var fails = new List<string>();
        var notes = new List<string>();
        float want = (eye - low) * rig.Scale;
        float drop = standView - crouchView;
        StanceJudges.Judge(
            "vr.40-crouch",
            Mathf.Abs(drop - want) <= 0.03f,
            F(
                $"the view dropped {drop:0.000} m over the ground under the feet, the head {want:0.000} m"
            ),
            "0.03 m",
            fails,
            notes
        );
        yield return ShotNow("C21-crouch");
        yield return Witness("C21-crouch");
        VRInput.TestOverride = hands;
        yield return WaitFor(() => !c.data.isCrouching, 2f);
        bool stuck = c.data.isCrouching;

        // The pitched bow: the eyes 15 % low with the head pitched 70 degrees down, under a 0.1 depth. The pitch
        // carries the eyes down and forward of the neck, so the neck itself drops well under 10 %.
        if (depth != null)
            depth.Value = 0.1f;
        var head = VRInput.HeadPosition;
        var level = Quaternion.LookRotation(Flat(VRInput.HeadRotation * Vector3.forward));
        ScriptHead(new Vector3(head.x, bow, head.z), level * Quaternion.Euler(70f, 0f, 0f));
        yield return Wait(1f);
        bool pitchedCrouched = c.data.isCrouching;
        ReleaseHead();
        if (depth != null)
            depth.Value = depthWas;
        StanceJudges.Judge(
            "vr.40-pitched-bow",
            !pitchedCrouched,
            F(
                $"crouched {pitchedCrouched} with the eyes {eye - bow:0.00} m low, the head pitched 70 deg (depth {(depth != null ? "0.1" : "not found")})"
            ),
            "no crouch",
            fails,
            notes
        );
        yield return WaitFor(() => !c.data.isCrouching, 2f);
        notes.Insert(
            0,
            F(
                $"bow to {bow:0.00} m crouched {bowCrouched}; head to {low:0.00} m (eye {eye:0.00}), crouched {crouched}, view lift {lift:0.00} m, crouching after standing {stuck}"
            )
        );
        if (bowCrouched)
            fails.Add("a 15 % bow crouched");
        else if (!crouched || stuck)
            fails.Add("the 40 % crouch did not crouch, or did not clear");
        Conclude(fails, notes);
    }

    /// <summary>The view's height over the ground on the step's own ray down from the feet (NaN without ground).</summary>
    static float ViewOverGround(Character c, VRRig rig) =>
        rig.Head.position.y - GroundY(Rig.RigDriver.FeetMid(c));

    /// <summary>vr.41: with <c>Locomotion.ArmSwingSprint</c> on and the stick forward, alternating swings set
    /// <c>CharacterData.isSprinting</c> (CharacterMovement.cs:263); still hands with the same stick do not.</summary>
    IEnumerator ArmSwingStep()
    {
        var c = Character.localCharacter;
        var setting = BodyGestures.ArmSwingSetting;
        if (setting == null)
        {
            stepSkip = "player.locomotion not installed";
            yield break;
        }
        bool was = setting.Value;
        bodyRestore = () => setting.Value = was;
        setting.Value = true;
        bool moveLeft = !VRInput.LeftHanded;
        HeadFrame(out var head, out var forward, out var right);
        var restLeft = Rest(head, forward, -right).Position;
        var restRight = Rest(head, forward, right).Position;
        Script(moveLeft).Stick = new Vector2(0f, 1f);
        yield return Wait(0.8f);
        bool sprintStill = c.data.isSprinting;
        bool sprintSwing = false;
        float start = Now;
        while (Now - start < 2f)
        {
            float z = 0.25f * Mathf.Sin(2f * Mathf.PI * 1.6f * (Now - start));
            SetHand(true, restLeft + forward * z);
            SetHand(false, restRight - forward * z);
            sprintSwing |= c.data.isSprinting;
            yield return null;
        }
        Script(moveLeft).Stick = Vector2.zero;
        SetHand(true, restLeft);
        SetHand(false, restRight);
        setting.Value = was;
        yield return Wait(0.5f);
        var note = $"sprinting with still hands {sprintStill}, while swinging {sprintSwing}";
        if (sprintStill || !sprintSwing)
            Fail(note);
        else
            stepNote = note;
    }

    /// <summary>
    /// vr.257: a jump out of an arm-swing sprint stays a sprint jump. The hands swing until take-off and then hang
    /// still; the sprint holds while airborne, as a held sprint button does in vanilla (CharacterMovement.cs:275,
    /// air branch), so the jump keeps the sprint's speed and pays the sprint jump's cost (:670-671). Before the fix
    /// the swing reset the frame the body left the ground. Run 9 (#42): the run-up along the home heading met the test
    /// wall and the jump press started the game's jump-to-climb (CharacterClimbing.cs:73, :582), which ends any sprint
    /// (Character.cs:1542); the step now turns to a clear run-up first and names a caught wall.
    /// </summary>
    IEnumerator ArmSwingJumpStep() => SprintJump(swing: true);

    /// <summary>
    /// vr.475 (#42): the stick sprint jump. The arm swing off, the move stick forward and its click as the sprint
    /// (pressed once for <c>Locomotion.SprintMode</c> Toggle, held for Hold, as vr.142 does), then the jump press.
    /// Every airborne frame keeps <c>isSprinting</c> (CharacterMovement.cs:275), so the sprint's movement force
    /// (<c>sprintMultiplier</c>, :398-400) carries the jump forward as in vanilla, whose ground jump is only an upward
    /// impulse (<c>JumpRpc</c>, :620-681).
    /// </summary>
    IEnumerator StickSprintJumpStep() => SprintJump(swing: false);

    /// <summary>Clear run-up (m) the sprint jump steps turn toward: up to 3 s of running before the take-off.</summary>
    const float SprintRunUp = 12f;

    /// <summary>The body of vr.257 (<paramref name="swing"/>) and vr.475: a sprint, a jump press once sprinting, and
    /// every airborne frame (up to 1.5 s) still sprinting.</summary>
    IEnumerator SprintJump(bool swing)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var setting = BodyGestures.ArmSwingSetting;
        if (setting == null)
        {
            stepSkip = "player.locomotion not installed";
            yield break;
        }
        bool was = setting.Value;
        bool moveLeft = !VRInput.LeftHanded;
        bodyRestore = () =>
        {
            setting.Value = was;
            Script(moveLeft).Stick = Vector2.zero;
            Script(moveLeft).StickClick = false;
        };
        setting.Value = swing;
        // A run-up into a face ends in the game's jump-to-climb, not a sprint jump (run 9).
        float turn = RunwayTurn(c, rig, out float runway);
        if (turn != 0f)
        {
            rig.RotateYaw(turn);
            yield return Wait(0.6f);
        }
        SandboxActions.SetStamina(1f, 0f);
        HeadFrame(out var head, out var forward, out var right);
        var restLeft = Rest(head, forward, -right).Position;
        var restRight = Rest(head, forward, right).Position;
        Script(moveLeft).Stick = new Vector2(0f, 1f);
        if (!swing)
            Script(moveLeft).StickClick = true;
        float start = Now;
        bool pressed = false;
        // Run until the body is off the ground: 1.5 s to get the sprint going, then the jump press.
        while (Now - start < 3f && (!pressed || c.data.isGrounded))
        {
            if (swing)
            {
                float z = 0.25f * Mathf.Sin(2f * Mathf.PI * 1.6f * (Now - start));
                SetHand(true, restLeft + forward * z);
                SetHand(false, restRight - forward * z);
            }
            else if (LocomotionConfig.SprintToggle && Now - start > 0.15f)
                Script(moveLeft).StickClick = false;
            if (!pressed && Now - start > 1.5f && c.data.isSprinting)
            {
                pressed = true;
                Script(DomLeft).Primary = true;
            }
            else if (pressed)
                Script(DomLeft).Primary = false;
            yield return null;
        }
        Script(DomLeft).Primary = false;
        SetHand(true, restLeft);
        SetHand(false, restRight);
        bool airborne = !c.data.isGrounded;
        float takeOff = FlatSpeed(c.data.avarageVelocity);
        int airFrames = 0;
        int sprintFrames = 0;
        int climbFrames = 0;
        float airSpeed = 0f;
        float air = Now;
        while (Now - air < 1.5f && !c.data.isGrounded)
        {
            airFrames++;
            if (c.data.isSprinting)
                sprintFrames++;
            if (c.data.isClimbingAnything)
                climbFrames++;
            airSpeed += FlatSpeed(c.data.avarageVelocity);
            yield return null;
        }
        Script(moveLeft).Stick = Vector2.zero;
        Script(moveLeft).StickClick = false;
        setting.Value = was;
        if (c.data.isClimbing)
            c.refs.climbing.StopClimbing();
        yield return Wait(0.5f);
        var note = F(
            $"{(swing ? "arm swing" : $"stick click ({(LocomotionConfig.SprintToggle ? "Toggle" : "Hold")})")}: jump pressed {pressed}, airborne {airborne}, sprinting {sprintFrames} of {airFrames} airborne frames, flat speed {takeOff:0.0} m/s at take-off, {(airFrames > 0 ? airSpeed / airFrames : 0f):0.0} m/s in the air; run-up turned {turn:0} deg, {runway:0.0} m clear"
        );
        if (climbFrames > 0)
            Fail($"the jump caught a wall (climbing on {climbFrames} airborne frames): " + note);
        else if (!pressed || !airborne || airFrames == 0 || sprintFrames < airFrames)
            Fail(note);
        else
            stepNote = note;
    }

    static float FlatSpeed(Vector3 v) => new Vector2(v.x, v.z).magnitude;

    /// <summary>The yaw turn (degrees, smallest first, 16 headings) toward <see cref="SprintRunUp"/> m of open
    /// ground ahead, probed with 0.3 m spheres at the knees, the torso and the head; else the most open heading.
    /// <paramref name="clear"/> is that heading's free distance.</summary>
    static float RunwayTurn(Character c, VRRig rig, out float clear)
    {
        var facing = Flat(rig.Head.forward);
        float best = 0f;
        clear = -1f;
        for (int i = 0; i < 16 && clear < SprintRunUp; i++)
        {
            float turn = (i + 1) / 2 * 22.5f * (i % 2 == 0 ? 1f : -1f);
            var f = Quaternion.Euler(0f, turn, 0f) * facing;
            float free = Mathf.Min(
                Free(c.Center + Vector3.down * 0.5f, f),
                Mathf.Min(Free(c.Center, f), Free(c.Head, f))
            );
            if (free > clear)
            {
                clear = free;
                best = turn;
            }
        }
        return best;

        static float Free(Vector3 from, Vector3 dir) =>
            Physics.SphereCast(
                from,
                0.3f,
                dir,
                out var hit,
                SprintRunUp,
                HelperFunctions.AllPhysicalExceptCharacter,
                QueryTriggerInteraction.Ignore
            )
                ? hit.distance
                : SprintRunUp;
    }

    /// <summary>
    /// vr.42: a rope from the rope shooter's anchor prefab (RopeShooter.cs:104), shot in place through
    /// <c>RopeAnchorProjectile.GetShot</c> and <c>RopeAnchorWithRope.SpawnRope</c>, hangs in front. A grip on a
    /// segment grabs it (<c>GrabRopeRpc</c>, CharacterRopeHandling.cs:144); pulling that hand down moves the climb
    /// point up the rope; the other hand takes it too and both rest on it (<see cref="HoldTheLine"/>, #357), then it
    /// takes over and its pull climbs on; that hand opening and closing again
    /// inside <c>ClimbRegripGrace</c> keeps the rope; opening it for good lets go once the grace runs out.
    /// </summary>
    IEnumerator RopeStep()
    {
        var c = Character.localCharacter;
        if (!ClimbHands.RopeHands)
        {
            stepSkip = "Interaction.RopeHandOverHand off";
            yield break;
        }
        yield return HangRope();
        if (testRope == null)
            yield break;
        var rope = testRope;
        bool left = VRInput.LeftHanded;
        yield return GrabRope(left);
        if (!stepOk)
        {
            yield return LetGoAll(c);
            yield break;
        }
        yield return Wait(0.8f);
        var api = rope.climbingAPI;
        float y0 = api.GetPosition(c.data.ropePercent).y;
        yield return Shot("vr-42-rope");
        yield return PullDown(left, 0.4f, 0.6f);
        yield return Wait(0.3f);
        bool still = c.data.isRopeClimbing;
        float rise = still ? api.GetPosition(c.data.ropePercent).y - y0 : 0f;
        // Hand over hand: the other hand takes the rope at its own reach, the first lets go, and that pull climbs on.
        bool other = !left;
        float y1 = api.GetPosition(c.data.ropePercent).y;
        var next = RopeSegmentNear(other, out _, out _);
        yield return MoveTo(other, () => next.position, 0.5f);
        string far = OverReach(other);
        yield return GripTo(other, 1f, 0.1f);
        yield return HoldTheLine(
            () => c.data.isRopeClimbing,
            () => c.data.ropePercent,
            p => api.GetPosition(p),
            Vector3.up,
            c.refs.ropeHandling.staminaUsage
        );
        yield return GripTo(left, 0f, 0.1f);
        yield return PullDown(other, 0.4f, 0.6f);
        yield return Wait(0.3f);
        bool still2 = c.data.isRopeClimbing;
        float rise2 = still2 ? api.GetPosition(c.data.ropePercent).y - y1 : 0f;
        // A regrip inside Interaction.ClimbRegripGrace: the only gripping hand opens for 0.4 of the grace and closes
        // again where it is, and the rope stays held. The grip jumps with no ramp and the open time is measured,
        // because ClimbHands counts the grace in real frames: at 50-98 ms frames the ramps alone pushed a half-grace
        // open past the grace. An open at or past the grace is no posed regrip.
        float grace = Interact.InteractConfig.Instance.ClimbRegripGrace;
        bool kept = false;
        bool posed = false;
        string regrips = "";
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (attempt > 0)
            {
                // Dropped on a slow frame: the hand open and off the rope, take it again as the second hand did
                // (a fresh press), and regrip once more.
                Script(other).Grip = 0f;
                yield return WaitFor(() => !c.data.isRopeClimbing, 1f);
                yield return Wait(0.1f);
                var again = RopeSegmentNear(other, out _, out _);
                if (again == null)
                    break;
                yield return MoveTo(other, () => again.position, 0.5f);
                yield return GripTo(other, 1f, 0.1f);
                yield return WaitFor(() => c.data.isRopeClimbing, 2f);
                if (!c.data.isRopeClimbing)
                {
                    regrips += "; the rope not taken again";
                    break;
                }
                yield return Wait(0.5f);
            }
            yield return Regrip(c, other, grace * 0.4f);
            yield return Wait(grace * 2f);
            kept = !regripDropped && c.data.isRopeClimbing;
            posed = regripOpen < grace;
            regrips += F(
                $"{(attempt > 0 ? "; " : "")}open {regripOpen:0.000} s at worst frame {regripWorst * 1000f:0} ms, kept {kept}"
            );
            if (kept || posed)
                break;
        }
        yield return GripTo(other, 0f, 0.1f);
        yield return WaitFor(() => !c.data.isRopeClimbing, 1.5f);
        var note =
            $"climb point rose {rise:0.00} m for a 0.40 m pull, on the rope after the pull {still}, "
            + $"then {rise2:0.00} m for the other hand's pull (on the rope {still2}), "
            + F($"regrip (grace {grace:0.00} s): {regrips}, ")
            + $"after letting go {c.data.isRopeClimbing}; {lineHoldNote}";
        if (far != null)
            Fail(far + ": " + note);
        else if (rise < MinPullRise)
            Fail("arm pull did not climb the rope: " + note);
        else if (rise2 < MinPullRise)
            Fail("the second hand's pull did not climb on: " + note);
        else if (lineHoldFail != null)
            Fail(lineHoldFail + "; " + note);
        else if (!kept && posed)
            Fail("a regrip inside the grace dropped the rope: " + note);
        else if (!kept)
        {
            if (c.data.isRopeClimbing)
                Fail("letting go did not leave the rope: " + note);
            else
                stepNote = F(
                    $"regrip not posed: open {regripOpen:0.000} s at worst frame {regripWorst * 1000f:0} ms (grace {grace:0.00} s); {note}"
                );
        }
        else if (c.data.isRopeClimbing)
            Fail("letting go did not leave the rope: " + note);
        else
            stepNote = note;
        yield return LetGoAll(c);
    }

    /// <summary>The last <see cref="Regrip"/>'s open time and its longest frame (s), and whether the rope dropped
    /// while the hand was open.</summary>
    float regripOpen;
    float regripWorst;
    bool regripDropped;

    /// <summary>
    /// Opens the <paramref name="hand"/>'s grip at once, holds it open <paramref name="hold"/> s of real time and
    /// closes it at once. <see cref="regripOpen"/> is the time the hand stood unanchored as ClimbHands sees it, from
    /// the frame before it let go (that frame's time counts toward the grace) to the frame it anchored again or the
    /// rope dropped; <see cref="regripWorst"/> is the longest frame inside. After a drop the hand stays open: closed
    /// beside the rope it would take it again as a fresh grab and read as kept.
    /// </summary>
    IEnumerator Regrip(Character c, bool hand, float hold)
    {
        regripOpen = regripWorst = 0f;
        regripDropped = false;
        float from = float.NaN;
        Script(hand).Grip = 0f;
        float close = Time.unscaledTime + hold;
        bool closed = false;
        for (float end = Time.unscaledTime + hold + 1f; Time.unscaledTime < end; )
        {
            yield return null;
            bool anchored = ClimbHands.HandAnchored(hand);
            if (float.IsNaN(from))
            {
                if (!anchored)
                {
                    from = Time.unscaledTime - Time.unscaledDeltaTime;
                    regripWorst = Time.unscaledDeltaTime;
                }
            }
            else
            {
                regripWorst = Mathf.Max(regripWorst, Time.unscaledDeltaTime);
                regripOpen = Time.unscaledTime - from;
                if (!c.data.isRopeClimbing)
                {
                    regripDropped = true;
                    yield break;
                }
                if (anchored)
                    break;
            }
            if (!closed && Time.unscaledTime >= close)
            {
                Script(hand).Grip = 1f;
                closed = true;
            }
        }
        Script(hand).Grip = 1f;
    }

    /// <summary>
    /// A rope from the rope shooter's anchor prefab (RopeShooter.cs:104), shot in place through
    /// <c>RopeAnchorProjectile.GetShot</c> and <c>RopeAnchorWithRope.SpawnRope</c>, hanging 0.7 m in front from 2.6 m up;
    /// <see cref="testRope"/> once it has spooled out and settled, else null with the step skipped or failed. The
    /// local player owns it, so it simulates here (Rope.cs:155). A warp to open sky sets <see cref="WarpBack"/>.
    /// <paramref name="height"/> and <paramref name="segments"/> (0.25 m each, Rope.cs:291-294; 0 for the shooter's
    /// own length) hang a shorter rope higher, clear of the ground, so it can swing. <paramref name="ahead"/> hangs it
    /// farther out, past the hand's reach (vr.629).
    /// </summary>
    IEnumerator HangRope(float height = 2.6f, float segments = 0f, float ahead = 0.7f)
    {
        testRope = null;
        testAnchor = null;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var shooter = FindItemComponent<RopeShooter>();
        if (shooter == null || shooter.ropeAnchorWithRopePref == null)
        {
            stepSkip = "no RopeShooter item with a rope anchor prefab";
            yield break;
        }
        var forward = Flat(rig.Head.forward);
        if (!RopeRoom(c.Center, forward, ahead))
        {
            // The spawn is often under a wing or a palm: hang the rope under open sky nearby (WarpBack returns).
            if (!OpenSkyNear(c.Center, forward, ahead, out var ground))
            {
                SetupSkip("no clear space for a hanging rope within 15 m of the spawn");
                yield break;
            }
            yield return WarpTo(ground);
            if (!RopeRoom(c.Center, forward, ahead))
            {
                SetupSkip($"no clear space for a hanging rope after warping to {ground}");
                yield break;
            }
        }
        var top = c.Center + forward * ahead + Vector3.up * height;
        var go = PhotonNetwork.Instantiate(
            shooter.ropeAnchorWithRopePref.name,
            top,
            Quaternion.identity,
            0
        );
        spawned.Add(go);
        go.GetComponent<RopeAnchorProjectile>()
            .photonView.RPC(
                "GetShot",
                RpcTarget.AllBuffered,
                top,
                0.05f,
                segments > 0f ? segments : shooter.length,
                -forward
            );
        var anchor = go.GetComponent<RopeAnchorWithRope>();
        yield return WaitFor(() => anchor.rope != null, 3f);
        if (anchor.rope == null)
        {
            Fail("the anchor spawned no rope");
            yield break;
        }
        spawned.Add(anchor.ropeInstance);
        // Spool-out (RopeAnchorWithRope.spoolOutTime) and settling.
        yield return Wait(anchor.spoolOutTime + 1.5f);
        testRope = anchor.rope;
        testAnchor = go;
    }

    /// <summary>The <paramref name="left"/> hand grips the test rope's segment nearest its reach and the game grabs it
    /// (<c>GrabRopeRpc</c>, CharacterRopeHandling.cs:144); fails the step otherwise.</summary>
    IEnumerator GrabRope(bool left)
    {
        var c = Character.localCharacter;
        var segment = RopeSegmentNear(left, out var reach, out float best);
        if (segment == null)
        {
            Fail("rope has no segments");
            yield break;
        }
        yield return MoveTo(left, () => segment.position, 0.6f);
        // The rope swings as the hand comes in (run 69: 0.13 m off): take the segment nearest the hand now, and
        // re-aim once onto its live position when the hand is more than 0.08 m off it.
        var rig = VRRig.Instance;
        var live = NearestRopeSegment(rig.Hand(left).position, out float off);
        if (live != null && off > 0.08f)
        {
            segment = live;
            yield return MoveTo(left, () => segment.position, 0.2f);
        }
        if (OverReach(left) is { } far)
        {
            Fail(far);
            yield break;
        }
        // The hand stays on the segment's live position while the grip closes.
        float from = Script(left).Grip;
        for (float start = Now; ; )
        {
            float t = Mathf.Clamp01((Now - start) / 0.1f);
            SetHand(left, rig.Origin.InverseTransformPoint(segment.position));
            Script(left).Grip = Mathf.Lerp(from, 1f, t);
            if (t >= 1f)
                break;
            yield return null;
        }
        var nearest = NearestRopeSegment(rig.Hand(left).position, out float atGrip);
        // Issue #53: what the grip decided and what the game thought of the segment then, so a refused or pushed
        // rope, an extension's claim or a moving body shows in the failure.
        var seg = nearest != null ? nearest.GetComponent<RopeSegment>() : null;
        string state =
            seg != null
                ? F(
                    $"segment {seg.GetAngle():0} deg from vertical (game limit {c.refs.ropeHandling.maxRopeAngle * 0.6f:0}), interactible {seg.IsInteractible(c)}"
                )
                : "no segment";
        yield return Until(
            () => c.data.isRopeClimbing,
            2f,
            FormattableString.Invariant(
                $"grip on the rope did not grab it (first pick {Mathf.Sqrt(best):0.00} m from the reach point, {segment.position.y - reach.y:0.00} m above it; hand {off:0.00} m off the nearest segment after the reach, {atGrip:0.00} m at the grip; {state}; {StanceNote()}; {Interact.PhysicalInteraction.LastGripNote}; {TraversalGrips.LastNote})"
            )
        );
    }

    /// <summary>Until <see cref="testRope"/> hangs still: a warp beside it or a new wall behind it sets it swinging.</summary>
    IEnumerator RopeStill()
    {
        float Fastest() =>
            testRope
                .GetRopeSegments()
                .Max(segment => segment.GetComponent<Rigidbody>().linearVelocity.magnitude);
        float from = Now;
        yield return WaitFor(() => Fastest() < 0.3f, 10f);
        Plugin.Log.LogInfo(
            F(
                $"[selftest] the rope's fastest part at {Fastest():0.00} m/s after {Now - from:0.0} s"
            )
        );
    }

    /// <summary>The test rope's segment nearest <paramref name="world"/>, read now, and its distance.</summary>
    Transform NearestRopeSegment(Vector3 world, out float distance)
    {
        Transform nearest = null;
        float bestSq = float.MaxValue;
        foreach (var t in testRope.GetRopeSegments())
        {
            float d = t != null ? (t.position - world).sqrMagnitude : float.MaxValue;
            if (d < bestSq)
            {
                bestSq = d;
                nearest = t;
            }
        }
        distance = Mathf.Sqrt(bestSq);
        return nearest;
    }

    /// <summary>The test rope's segment nearest the <paramref name="left"/> hand's reach point (0.2 m above it).</summary>
    Transform RopeSegmentNear(bool left, out Vector3 reach, out float best)
    {
        reach = VRRig.Instance.Origin.TransformPoint(Script(left).Position) + Vector3.up * 0.2f;
        Transform segment = null;
        best = float.MaxValue;
        foreach (var t in testRope.GetRopeSegments())
        {
            float d = t != null ? (t.position - reach).sqrMagnitude : float.MaxValue;
            if (d < best)
            {
                best = d;
                segment = t;
            }
        }
        return segment;
    }

    /// <summary>Nothing solid between the body centre and the rope's anchor point, <paramref name="ahead"/> (0.7 m) ahead and 2.6 m up, nor
    /// along the line the rope hangs down from it to the body's height: run 26 hung it after vr.45 near the crashed
    /// plane, where it caught 2.7 m up and the reach found no segment within arm's length.</summary>
    static bool RopeRoom(Vector3 center, Vector3 forward, float ahead = 0.7f)
    {
        var top = center + forward * ahead + Vector3.up * 2.6f;
        return !Physics.Linecast(
                center,
                top,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            )
            && !Physics.SphereCast(
                top,
                0.2f,
                Vector3.down,
                out _,
                2.6f,
                HelperFunctions.AllPhysicalExceptCharacter,
                QueryTriggerInteraction.Ignore
            );
    }

    /// <summary>Flat open ground within 15 m (rings of 12 points every 3 m, nearest first) with room for a hanging
    /// rope over a body standing on it; <paramref name="ground"/> is the point to warp to.</summary>
    static bool OpenSkyNear(Vector3 center, Vector3 forward, float ahead, out Vector3 ground)
    {
        for (float r = 3f; r <= 15f; r += 3f)
        {
            for (int i = 0; i < 12; i++)
            {
                var p = center + Quaternion.AngleAxis(i * 30f, Vector3.up) * forward * r;
                // From 6 m up the first hit is the ground under open sky (an overhang would be hit first).
                if (
                    !Terrain(p + Vector3.up * 6f, Vector3.down, 12f, out var hit)
                    || hit.normal.y < 0.8f
                )
                    continue;
                var body = hit.point + Vector3.up;
                if (
                    Physics.CheckSphere(
                        body,
                        0.4f,
                        HelperFunctions.terrainMapMask,
                        QueryTriggerInteraction.Ignore
                    ) || !RopeRoom(body, forward, ahead)
                )
                    continue;
                ground = hit.point;
                return true;
            }
        }
        ground = default;
        return false;
    }

    /// <summary>
    /// vr.43: the nearest jungle vine of Capsule type (the only type <c>IsInteractible</c> accepts, JungleVine.cs:96).
    /// Standing on a test ledge under it (<see cref="VineLedge"/>), the hand reaches up and grips the drawn vine, and
    /// the grip grabs it the way a player's does (the hand-picked interact, then <c>GrabVineRpc</c>,
    /// CharacterVineClimbing.cs:155); a pull along it moves <c>vinePercent</c> (CharacterVineClimbing.cs:118); opening
    /// the hand lets go. Before the pull the other hand grips beside it and both rest there (<see cref="HoldTheLine"/>,
    /// #357).
    /// </summary>
    IEnumerator VineStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (!ClimbHands.RopeHands)
        {
            stepSkip = "Interaction.RopeHandOverHand off";
            yield break;
        }
        bool left = VRInput.LeftHanded;
        yield return GrabVine(left);
        if (vineSpot == null || !stepOk)
        {
            yield return LetGoAll(c);
            yield break;
        }
        var vine = testVine;
        float p0 = c.data.vinePercent;
        var along =
            vine.GetPosition(Mathf.Clamp01(p0 + 0.05f), 1, 1)
            - vine.GetPosition(Mathf.Clamp01(p0 - 0.05f), 1, 1);
        along = along.sqrMagnitude > 1e-6f ? along.normalized : Flat(rig.Head.forward);
        var start = vine.GetPosition(p0, 1, 1);
        yield return Shot("vr-43-vine");
        // The other hand takes the vine beside the first, on its own side, and both rest on it (#357).
        bool other = !left;
        float beside = Vector3.Dot(along, rig.Head.right) * (other ? -1f : 1f) >= 0f ? 0.2f : -0.2f;
        yield return MoveTo(
            other,
            () => vine.GetPosition(p0, 1, 1) + Vector3.down * vine.colliderOffset + along * beside,
            0.5f
        );
        yield return GripTo(other, 1f, 0.1f);
        // CharacterVineClimbing.idleStaminaCost (:36), private.
        yield return HoldTheLine(
            () => c.data.isVineClimbing,
            () => c.data.vinePercent,
            p => vine.GetPosition(p, 1, 1),
            along,
            0.005f
        );
        yield return GripTo(other, 0f, 0.1f);
        // Pulling the hand back along the vine moves the body forward along it.
        yield return MoveTrack(
            left,
            Script(left).Position + rig.Origin.InverseTransformVector(-along * 0.4f),
            0.6f
        );
        yield return Wait(0.3f);
        bool still = c.data.isVineClimbing;
        // Off the vine, vinePercent is stale: a fall must not read as a climb (as the rope step's rise).
        float moved = still
            ? Vector3.Dot(vine.GetPosition(c.data.vinePercent, 1, 1) - start, along)
            : 0f;
        yield return GripTo(left, 0f, 0.1f);
        yield return WaitFor(() => !c.data.isVineClimbing, 1.5f);
        var note =
            $"climb point moved {moved:0.00} m along the vine for a 0.40 m pull, on the vine after the pull "
            + $"{still}, after letting go {c.data.isVineClimbing}; {lineHoldNote}";
        if (moved < MinPullRise)
            Fail("arm pull did not move along the vine: " + note);
        else if (lineHoldFail != null)
            Fail(lineHoldFail + "; " + note);
        else if (c.data.isVineClimbing)
            Fail("letting go did not leave the vine: " + note);
        else
            stepNote = note;
        yield return LetGoAll(c);
    }

    /// <summary>
    /// The player's vine grab (vr.43): standing on <see cref="VineLedge"/>, the <paramref name="left"/> hand reaches up
    /// to the drawn vine and grips, the hand-picked interact grabs it (<c>GrabVineRpc</c>, CharacterVineClimbing.cs:155),
    /// and the grab's slide is waited out. Fails the step when the grip does not grab; leaves
    /// <see cref="vineSpot"/> null with the step skipped when there is no vine.
    /// </summary>
    IEnumerator GrabVine(bool left)
    {
        var c = Character.localCharacter;
        yield return VineLedge();
        if (vineSpot == null)
            yield break;
        var spot = vineSpot;
        yield return MoveTo(left, () => spot.position, 0.5f);
        if (OverReach(left) is { } far)
        {
            Fail(far);
            yield break;
        }
        yield return GripTo(left, 1f, 0.1f);
        yield return Until(
            () => c.data.isVineClimbing,
            2f,
            "the hand's grip on the vine did not grab it: "
                + TraversalGrips.LastNote
                + "; "
                + PeakXR.Interact.PhysicalInteraction.LastGripNote
        );
        if (!stepOk)
            yield break;
        // A grab carries the body's speed along the vine into a slide (CharacterVineClimbing.cs:166-167); input is
        // ignored until it ends.
        yield return WaitFor(() => !c.refs.vineClimbing.Sliding(), 4f);
        yield return Wait(0.5f);
    }

    /// <summary>The nearest jungle vine of Capsule type (the only type <c>IsInteractible</c> accepts, JungleVine.cs:96),
    /// with the character warped 1.2 m under its middle unless <paramref name="warp"/> is false;
    /// <see cref="testVine"/>, or null with the step skipped.</summary>
    IEnumerator ToVine(bool warp = true)
    {
        testVine = null;
        var c = Character.localCharacter;
        JungleVine vine = null;
        float best = float.MaxValue;
        // Once per step, never per frame.
        foreach (var v in FindObjectsByType<JungleVine>(FindObjectsSortMode.None))
        {
            if (
                v.colliderType != JungleVine.ColliderType.Capsule
                || v.colliderRoot == null
                || v.colliderRoot.childCount < 4
            )
                continue;
            float d = (v.GetPosition(0.5f, 1, 1) - c.Center).sqrMagnitude;
            if (d < best)
            {
                best = d;
                vine = v;
            }
        }
        if (vine == null)
        {
            stepSkip = "no climbable jungle vine in this level";
            yield break;
        }
        testVine = vine;
        if (!warp)
            yield break;
        SandboxActions.Warp(c, vine.GetPosition(0.5f, 1, 1) + Vector3.down * 1.2f);
        yield return Wait(0.2f);
        yield return WaitFor(() => !c.warping, 3f);
    }

    /// <summary>The point on <see cref="testVine"/>'s drawn middle a hand grips, set by <see cref="VineLedge"/>.</summary>
    Transform vineSpot;

    /// <summary>Points along the vine <see cref="VineLedge"/> may stand under, the middle first.</summary>
    static readonly float[] VineStands = { 0.5f, 0.4f, 0.6f, 0.3f, 0.7f };

    /// <summary>How many of <see cref="VineStands"/> <see cref="VineLedge"/> warps to: each costs about 1-4 s.</summary>
    const int VineStandTries = 3;

    /// <summary>How far (m) off its stand the body may settle: past it, rock pushed the body out (#142).</summary>
    const float VineStandSlack = 0.25f;

    /// <summary>
    /// <see cref="ToVine"/>'s vine with the player standing on a Map-layer test ledge 2 m under its drawn line, so the
    /// vine hangs 0.4 m over the eye, in an overhead reach. <see cref="vineSpot"/> marks that point; both go when the
    /// step's <see cref="Restoring"/> runs. Run 39 warped into the air under it: the body fell, and the hand, placed a
    /// frame behind the fall, closed 0.9 m off the vine. Run 43 warped the body's centre onto the ledge top (not
    /// <see cref="CentreOver"/>) and it sank under it: the grip sat 1.14 m above the eye (tracking y 2.74). The gate
    /// before 0.3.1: rock stood where the ledge went under the vine's middle and pushed the body about 1 m along it, so
    /// the hand landed past the reach guard by a varying amount (#142). The stand needs room and the body has to land
    /// on it, or the next point along the vine is tried; with none the step fails as setup. A retry after a fall
    /// lifted the centre by a near-zero read of the fallen body, so it sank into the ledge and slid off (#142): the
    /// warp now takes <see cref="SandboxActions.StandLift"/>, and each try names the lift it used. The game's wind blew the body off
    /// the ledge on every try of a step now and then (#142): <see cref="CalmWind"/> stills it for the step.
    /// </summary>
    IEnumerator VineLedge()
    {
        vineSpot = null;
        var c = Character.localCharacter;
        yield return ToVine(warp: false);
        if (testVine == null)
            yield break;
        string wind = "";
        var marker = new GameObject("PeakXR_TestVineSpot").transform;
        OnRestore(() => UnityEngine.Object.Destroy(marker.gameObject));
        var ledge = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ledge.name = "PeakXR_TestVineLedge";
        ledge.layer = LayerMask.NameToLayer("Map");
        OnRestore(() =>
        {
            if (ledge != null)
                UnityEngine.Object.Destroy(ledge);
        });
        ledge.transform.localScale = new Vector3(2f, 0.2f, 2f);
        string tried = "";
        int warps = 0;
        foreach (float along in VineStands)
        {
            if (warps >= VineStandTries)
                break;
            marker.position =
                testVine.GetPosition(along, 1, 1) + Vector3.down * testVine.colliderOffset;
            var feet = marker.position + Vector3.down * 2f;
            // Not the ledge of the last try: it may stand in this one's way.
            ledge.SetActive(false);
            Physics.SyncTransforms();
            if (!StandingRoom(feet))
            {
                tried += F($"{along:0.0} along it: no room at {feet}; ");
                continue;
            }
            // At the body's centre over the stand, where the game asks (WindChillZone.cs:135).
            wind += CalmWind(feet + Vector3.up, wind);
            ledge.transform.SetPositionAndRotation(feet + Vector3.down * 0.1f, Quaternion.identity);
            ledge.SetActive(true);
            Physics.SyncTransforms();
            warps++;
            SandboxActions.Warp(c, CentreOver(c, feet + Vector3.up * 0.1f));
            yield return WaitFor(() => !c.warping, 2f);
            yield return WaitFor(() => c.data.isGrounded, 2f);
            yield return Wait(0.5f);
            float off = FlatDistance(c.Center, feet);
            if (off <= VineStandSlack)
            {
                vineSpot = marker;
                Plugin.Log.LogInfo(
                    F(
                        $"[selftest] vine stand {along:0.0} along it on try {warps}, settled {off:0.00} m off, lift {SandboxActions.StandLift:0.00} m; {(wind.Length > 0 ? wind : "no wind zone over the stand")}"
                    )
                );
                yield break;
            }
            tried += F(
                $"{along:0.0} along it: the body settled {off:0.00} m off {feet}, lift {SandboxActions.StandLift:0.00} m; "
            );
        }
        Fail(
            "setup: no stand under the vine held: "
                + tried
                + (wind.Length > 0 ? wind : "no wind zone over the stands")
        );
    }

    /// <summary>
    /// Switches off, until the step's <see cref="Restoring"/>, each game wind zone (<c>WindChillZone</c>) over
    /// <paramref name="at"/> not already off or named in <paramref name="named"/>, and names them (empty with none). Its
    /// wind turns on and off at random (WindChillZone.cs:153-161) and pushed a body standing on the 2 m vine ledge off
    /// it within 0.6 s on all three tries, along (±0.97, 0, 0.24) as RandomWindDirection gives (WindChillZone.cs:259-262;
    /// #142, b58 and 2026-11-16). A disabled zone sends no push (FixedUpdate) and drops its wind (OnDisable, :148-151).
    /// Offline only: online the master's zone switches the wind for every player, so there it stays on and is named.
    /// </summary>
    string CalmWind(Vector3 at, string named)
    {
        string note = "";
        foreach (var zone in FindObjectsByType<WindChillZone>(FindObjectsSortMode.None))
        {
            if (
                !zone.enabled
                || !zone.windZoneBounds.Contains(at)
                || named.Contains(zone.name, StringComparison.Ordinal)
            )
                continue;
            if (!PhotonNetwork.OfflineMode)
            {
                note += F($"wind zone {zone.name} left on online (wind {zone.windActive}); ");
                continue;
            }
            note += F($"wind zone {zone.name} calmed (wind {zone.windActive}); ");
            zone.enabled = false;
            OnRestore(() =>
            {
                if (zone != null)
                    zone.enabled = true;
            });
        }
        return note;
    }

    /// <summary>
    /// vr.44: a hammered piton (the climbing spike item's <c>hammeredVersionPrefab</c>, placed like
    /// CharacterItems.cs:1080) on the wall vr.15 climbs. A grip on its handle hangs (<c>RPCA_Hang</c>,
    /// ClimbHandle.cs:54-64); opening the hand lets go (<c>CancelHandle</c>, CharacterClimbing.cs:208).
    /// </summary>
    IEnumerator PitonStep()
    {
        var c = Character.localCharacter;
        if (!ClimbHands.HandleHands)
        {
            stepSkip = "Interaction.PitonGripHang off";
            yield break;
        }
        yield return PlacePiton();
        if (testHandle == null)
        {
            yield return LetGoAll(c);
            yield break;
        }
        var handle = testHandle;
        yield return Wait(0.5f);
        bool left = VRInput.LeftHanded;
        yield return MoveTo(left, () => handle.transform.position, 0.5f);
        if (OverReach(left) is { } far)
        {
            Fail(far);
            yield break;
        }
        yield return GripTo(left, 1f, 0.1f);
        yield return Until(
            () => c.data.currentClimbHandle == handle,
            2f,
            "grip on the piton handle did not hang"
        );
        if (!stepOk)
        {
            yield return LetGoAll(c);
            yield break;
        }
        yield return Wait(1f);
        bool hanging = c.data.currentClimbHandle == handle;
        yield return Shot("vr-44-piton");
        yield return GripTo(left, 0f, 0.1f);
        yield return WaitFor(() => c.data.currentClimbHandle == null, 1.5f);
        var note =
            $"piton: hanging after 1 s {hanging}, hanging after letting go {c.data.currentClimbHandle != null}";
        if (!hanging)
            Fail("the hang did not hold while gripping: " + note);
        else if (c.data.currentClimbHandle != null)
            Fail("letting go did not leave the handle: " + note);
        else
            stepNote = note;
        yield return LetGoAll(c);
    }

    /// <summary>
    /// A hammered piton (the climbing spike item's <c>hammeredVersionPrefab</c>, placed like CharacterItems.cs:1080) on
    /// a wall in front of the warped player: <see cref="testHandle"/>, or null with the step skipped or failed.
    /// </summary>
    IEnumerator PlacePiton()
    {
        testHandle = null;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var spike = FindItemComponent<ClimbingSpikeComponent>();
        if (spike == null || spike.hammeredVersionPrefab == null)
        {
            stepSkip = "no climbing spike item with a hammered prefab";
            yield break;
        }
        if (!FindWall(c, out var wall, out var stand))
        {
            NoWallFound();
            yield break;
        }
        var normal = Flat(wall.normal);
        SandboxActions.Warp(c, stand);
        yield return Wait(0.5f);
        yield return WaitFor(() => !c.warping, 3f);
        yield return Wait(1.5f);
        rig.RotateYaw(Vector3.SignedAngle(Flat(rig.Head.forward), -normal, Vector3.up));
        yield return Wait(0.6f);
        if (!WallInFront(c, wall, 0.4f, out var hit))
        {
            Fail($"wall not in front after the warp (wall {wall.point}, body {c.Center})");
            yield break;
        }
        // A player steps up to the face before placing a piton; the stand spot can leave it up to 2 m off, and a
        // handle 1.18 m from the eye (run 47, vr.44) is out of any reach. Step to about 0.4 m from it (run 53, vr.56: 0.5 m left the handle 0.85 m out).
        // Toward the hit itself, and again if the face found after the step is still out: WallInFront can fall back
        // to a ray at the far point FindWall started from (run 55, vr.44b: the handle placed 1.37 m out after the step).
        var steps = new System.Text.StringBuilder();
        for (int step = 0; step < 2; step++)
        {
            var gap = hit.point - rig.Head.position;
            gap.y = 0f;
            // 0.65 m out is still a comfortable reach to a hold at chest height; nearer the face the ground is often
            // steeper (run 57, vr.44b: stepped 0.21 m in from 0.61 m, the body then slid 3 m down the slope).
            if (gap.magnitude <= 0.65f)
                break;
            var bodyBefore = c.Center;
            var standBefore = new Vector3(c.Center.x, TrackedFloorY() + 0.1f, c.Center.z);
            var hitBefore = hit;
            steps.Append(F($"step {step + 1}: face {gap.magnitude:0.00} m out"));
            SandboxActions.Warp(
                c,
                CentreOver(c, standBefore + gap.normalized * (gap.magnitude - 0.5f))
            );
            yield return Wait(0.5f);
            yield return WaitFor(() => !c.warping, 3f);
            yield return Wait(0.5f);
            // A spot the body will not stay on is no step: go back to where it stood.
            var landed = c.Center;
            yield return Wait(1f);
            if (FlatDistance(landed, c.Center) > 0.2f)
            {
                steps.Append(
                    F(
                        $", slid {FlatDistance(landed, c.Center):0.00} m off the stepped-to spot, stepped back; "
                    )
                );
                SandboxActions.Warp(c, CentreOver(c, standBefore));
                yield return Wait(0.5f);
                yield return WaitFor(() => !c.warping, 3f);
                yield return Wait(1f);
                hit = hitBefore;
                break;
            }
            if (!WallInFront(c, wall, 0.4f, out hit))
            {
                Fail(
                    $"wall not in front after stepping up to it (wall {wall.point}, body {c.Center})"
                );
                yield break;
            }
            rig.RotateYaw(
                Vector3.SignedAngle(
                    Flat(rig.Head.forward),
                    Flat(hit.point - rig.Head.position),
                    Vector3.up
                )
            );
            steps.Append(
                F(
                    $", body moved {FlatDistance(bodyBefore, c.Center):0.00} m of {gap.magnitude - 0.5f:0.00} asked; "
                )
            );
        }
        // Still out after the steps (run 56, vr.56: 1.00 m out, the step's effect unlogged): place on the face where
        // a player standing here would, straight ahead of the eyes at chest height, if there is one within reach.
        var outNow = hit.point - rig.Head.position;
        outNow.y = 0f;
        if (
            outNow.magnitude > 0.75f
            && Terrain(
                rig.Head.position + Vector3.down * 0.3f,
                Flat(rig.Head.forward),
                0.75f,
                out var near
            )
        )
        {
            steps.Append(
                F(
                    $"placed on the face ahead at {near.distance:0.00} m instead of {outNow.magnitude:0.00} m"
                )
            );
            hit = near;
        }
        if (steps.Length > 0)
            Note("piton step-in: " + steps);
        var go = PhotonNetwork.InstantiateItemRoom(
            spike.hammeredVersionPrefab.name,
            hit.point,
            Quaternion.LookRotation(-hit.normal, Vector3.up)
        );
        if (go == null)
        {
            Fail("placing the hammered piton failed");
            yield break;
        }
        spawned.Add(go);
        var handle = go.GetComponentInChildren<ClimbHandle>();
        if (handle == null)
        {
            Fail("the hammered piton has no ClimbHandle");
            yield break;
        }
        testHandle = handle;
    }

    /// <summary>The first item prefab in the database that carries <typeparamref name="T"/>.</summary>
    static T FindItemComponent<T>()
        where T : Component
    {
        foreach (var item in SandboxActions.Items)
        {
            var found = item != null ? item.GetComponent<T>() : null;
            if (found != null)
                return found;
        }
        return null;
    }

    // ---------------------------------------------------------------- WP2: climb, rope, vine, handle and grab steps

    /// <summary>The face in front of the body after <see cref="ToWall"/> (valid while <see cref="wallReady"/>), the
    /// wall FindWall found and the ground spot the player was warped to.</summary>
    RaycastHit wallFace;
    RaycastHit wallBase;
    Vector3 wallStand;
    bool wallReady;
    Rope testRope;
    GameObject testAnchor;
    JungleVine testVine;
    ClimbHandle testHandle;

    /// <summary>A stamina drain started by <see cref="StartEmpty"/> runs.</summary>
    bool keepEmpty;

    /// <summary>Adds an undo to what the step's <see cref="Restoring"/> runs after it, keeping earlier ones.</summary>
    void OnRestore(Action undo)
    {
        var before = bodyRestore;
        bodyRestore = () =>
        {
            before?.Invoke();
            undo();
        };
    }

    /// <summary>Holds the standing body where it is for the rest of the step (<see cref="LocomotionInput.BodyFollows"/>).</summary>
    void HoldBodyStill()
    {
        OnRestore(() => LocomotionInput.BodyFollows = true);
        LocomotionInput.BodyFollows = false;
    }

    /// <summary>Where the game's aim rays start: the camera (CharacterClimbing.cs:556), or the head before it exists.</summary>
    static Vector3 EyeNow() =>
        MainCamera.instance != null
            ? MainCamera.instance.transform.position
            : VRRig.Instance.Head.position;

    /// <summary>
    /// Offline the sandbox's 7 m test wall, online a map wall (<see cref="FindWall"/>); the player is warped 0.6 m
    /// in front of it, turned to face it, and <see cref="wallFace"/> is the face in front. Sets the skip or failure
    /// when it cannot. <paramref name="back"/> stands the player that much farther out.
    /// </summary>
    IEnumerator ToWall(float headroom = 1.2f, float back = 0f)
    {
        wallReady = false;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (
            !LungeWall(c, out wallBase, out wallStand)
            && !FindWall(c, out wallBase, out wallStand, headroom)
        )
        {
            NoWallFound();
            yield break;
        }
        SandboxActions.Warp(c, CentreOver(c, wallStand + Flat(wallBase.normal) * back));
        yield return Wait(0.5f);
        yield return WaitFor(() => !c.warping, 3f);
        yield return Wait(1.5f);
        rig.RotateYaw(
            Vector3.SignedAngle(Flat(rig.Head.forward), -Flat(wallBase.normal), Vector3.up)
        );
        yield return Wait(0.6f);
        if (!WallInFront(c, wallBase, 0.1f, out wallFace))
        {
            Fail($"wall not in front after the warp (wall {wallBase.point}, body {c.Center})");
            yield break;
        }
        wallReady = true;
    }

    Vector3 WallHold => wallFace.point + wallFace.normal * 0.04f;

    /// <summary>The hand closes on <see cref="wallFace"/> and the grip climb starts; fails the step otherwise.</summary>
    IEnumerator GripWall(bool left, float up = 0f)
    {
        var c = Character.localCharacter;
        var hold = WallHold;
        // A higher hold on the same face, <paramref name="up"/> above the body centre (a lunge's, by the head).
        if (up > 0f && WallInFront(c, wallBase, up, out var higher))
            hold = higher.point + higher.normal * 0.04f;
        yield return MoveTo(left, () => hold, 0.5f);
        if (OverReach(left) is { } far)
        {
            Fail(far);
            yield break;
        }
        yield return GripTo(left, 1f, 0.1f);
        yield return WaitFor(() => c.data.isClimbing, 2f);
        if (!c.data.isClimbing)
            Fail($"climb did not start ({PeakXR.Interact.PhysicalInteraction.LastGripNote})");
    }

    /// <summary>God mode off and both stamina bars held at zero for the rest of the step (the game regenerates
    /// them every frame); god mode returns after it. False offline-only refusals and the like.</summary>
    bool StartEmpty()
    {
        if (!SandboxActions.SetStamina(0f, 0f))
            return false;
        keepEmpty = true;
        OnRestore(() =>
        {
            keepEmpty = false;
            SandboxActions.SetGodMode(true);
        });
        StartCoroutine(KeepEmpty());
        return true;
    }

    IEnumerator KeepEmpty()
    {
        while (keepEmpty)
        {
            var c = Character.localCharacter;
            if (c != null)
            {
                c.data.currentStamina = 0f;
                c.data.extraStamina = 0f;
                // Regeneration waits 2 s after a use when empty (Character.cs:1328-1329); without this it refills
                // in FixedUpdate before the next input sample, and a grip sees stamina (run 33's vr.57 and vr.59).
                c.data.sinceUseStamina = 0f;
            }
            yield return null;
        }
    }

    /// <summary><see cref="ExpectFeel"/> with <see cref="cueNote"/> cleared first, so a failure's note never
    /// carries the previous step's cue (run 33's vr.50 quoted vr.49's Carried).</summary>
    /// <summary>
    /// Puts <paramref name="prefab"/> straight into a free slot and equips it (<c>Player.AddItem</c>, Player.cs:91;
    /// <c>CharacterItems.EquipSlot</c>, CharacterItems.cs:482), master only. <c>GameUtils.InstantiateAndGrab</c>
    /// spawns the item at the hip first (GameUtils.cs:263-271): run 35's cactus stuck to the body there ("Stuck to
    /// Character", StickyItemComponent.cs:69-80) and never reached the hand.
    /// </summary>
    IEnumerator EquipDirect(Item prefab)
    {
        var c = Character.localCharacter;
        if (prefab == null || c == null || c.player == null)
        {
            Fail("no item or player");
            yield break;
        }
        if (!PhotonNetwork.IsMasterClient)
        {
            stepSkip = "equipping straight into a slot needs the master client";
            yield break;
        }
        if (!c.player.AddItem(prefab.itemID, null, out var slot) || slot == null)
        {
            Fail("no free slot for " + prefab.name);
            yield break;
        }
        c.refs.items.EquipSlot(Zorro.Core.Optionable<byte>.Some(slot.itemSlotID));
        yield return Until(() => Holding(prefab), 5f, "equipped item not in hand");
        // One Update so PhysicalInteraction.TrackHeldItem has picked the holding hand.
        yield return null;
        if (!stepOk)
            yield break;
        var held = HeldItem();
        spawned.Add(held.gameObject);
        // Run 36's cactus was gone from the hand by the drop tap ("drop release: nothing") and a "Stuck to Character"
        // was logged: watch it stay in hand, and name its state if it does not.
        float start = Now;
        while (Now - start < 0.5f && c.data.currentItem == held)
            yield return null;
        if (c.data.currentItem != held)
        {
            string stuck =
                held != null
                && held.TryGetComponent<StickyItemComponent>(out var s)
                && s.stuckToCharacter != null
                    ? s.stuckToCharacter.name
                    : "nobody";
            Fail(
                F(
                    $"{prefab.name} left the hand {Now - start:0.00} s after equipping: state {(held != null ? held.itemState.ToString() : "destroyed")}, stuck to {stuck}; {PeakXR.Interact.PhysicalInteraction.LastGripNote}"
                )
            );
        }
    }

    /// <summary>vr.460's Apple, level metres out from the eye: past the grab radius, inside the pointed interact.</summary>
    const float PingAppleOut = 1.2f;

    /// <summary>
    /// vr.460: a pointing grip with the thumb lifted (the old finger-gun pose) closed while the hand points at an Apple
    /// on the ground, past the grab radius and inside the game's interact reach. Ping is a button now, so the pointed
    /// interact runs at once (no wait for a trigger squeeze, <c>GripIntent.DeferPointedInteract</c> is gone): the hand
    /// takes the Apple within 2 s and no ping goes out (<c>PointPinger._timeLastPinged</c>, PointPinger.cs:68-71).
    /// Then it drops that Apple and takes a second one seated, staged as vr.239 is (the head 0.45 m below standing, the
    /// seated height recalibrated), under the same rule (#128). The seated phase takes a pointed Apple on level ground
    /// (<see cref="FaceOpenGround"/> needs ground within 0.4 m of the feet); a thin item on lower ground stays a
    /// headset check on #128.
    /// </summary>
    IEnumerator PointAtItemStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var pinger = LocalPinger();
        if (pinger == null || Interact.Ping.PingInput.LastPinged == null)
        {
            stepSkip = "no PointPinger or interact.ping not installed";
            yield break;
        }
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        if (apple == null)
        {
            Fail("no Apple item");
            yield break;
        }
        // Independent of the step before (vr.47 leaves the body facing the test wall 0.6 m off, runs 65-66 put the
        // Apple against it): hands open, then face open ground, or warp to the spawn and look again.
        yield return GripTo(false, 0f, 0.1f);
        yield return GripTo(true, 0f, 0.1f);
        Script(false).StickTouch = false;
        if (!FaceOpenGround(c, rig))
        {
            WarpToSpawn(c);
            yield return Wait(0.5f);
            yield return WaitFor(() => !c.warping, 3f);
            yield return Wait(1.5f);
            if (!FaceOpenGround(c, rig))
            {
                SetupSkip(
                    "no open, level ground 1.2 m ahead in any direction, here or at the spawn"
                );
                yield break;
            }
        }
        yield return Wait(0.6f);
        // Written by PointedTake: its verdict (the failure or the note), the ground under the rested Apple and the
        // pointing hand in tracking space when the grip closed.
        bool ok = false;
        string verdict = null;
        float groundY = float.NaN;
        var handAt = Vector3.zero;
        yield return PointedTake();
        if (!ok)
        {
            Fail("standing: " + verdict);
            yield break;
        }
        string standing = verdict;
        // The standing Apple goes before the seated take, so that one has a single candidate: the sweep removes the
        // dropped Apple, which HandSetup's snapshot (Hands.cs:186) never saw.
        yield return DropHeld();
        if (!stepOk)
            yield break;
        Despawn();
        SweepNewItems();
        var setting = ComfortConfig.SeatedSetting;
        if (setting == null || rig.SeatedMode)
        {
            Note(
                "standing: "
                    + standing
                    + "; seated phase not run: "
                    + (setting == null ? "player.locomotion not installed" : "run already seated")
            );
            yield break;
        }
        // vr.239's staging (Body.cs SeatedReachStep): the head 0.45 m below standing, then seated mode recalibrates.
        float eye = RigMath.TrackedEyeHeight(rig.HeightOffset);
        HeadFrame(out var head, out _, out _);
        var rot = VRInput.HeadRotation;
        OnRestore(() =>
        {
            setting.Value = false;
            ReleaseHead();
        });
        ScriptHead(new Vector3(head.x, eye - 0.45f, head.z), rot);
        yield return null;
        float before = rig.HeightOffset;
        setting.Value = true;
        yield return WaitFor(() => rig.HeightOffset > before + 0.3f, 3f);
        if (rig.HeightOffset <= before + 0.3f)
        {
            // A take at standing height would pass as seated and prove nothing for #128.
            Fail(
                F(
                    $"seated: setup: seated height did not recalibrate in 3 s (offset {before:0.00} -> {rig.HeightOffset:0.00} m)"
                )
            );
            yield break;
        }
        float seatedEye = RigMath.TrackedEyeHeight(rig.HeightOffset);
        float virtualFloor = seatedEye - HeightCalibration.DefaultStandingEyeHeight;
        if (!FaceOpenGround(c, rig))
        {
            Fail("seated: no open, level ground 1.2 m ahead in any direction");
            yield break;
        }
        yield return Wait(0.6f);
        yield return PointedTake();
        // groundY and handAt are only set once the Apple rested and the grip closed: an early failure has no figure.
        string over = float.IsNaN(groundY)
            ? ""
            : F(
                $", the ground at the Apple {groundY - rig.Origin.TransformPoint(new Vector3(handAt.x, virtualFloor, handAt.z)).y:0.00} m over the virtual floor"
            );
        string seated = F($"seated eye {seatedEye:0.00} m{over}; {verdict}");
        if (!ok)
            Fail("seated: " + seated);
        else
            Note("standing: " + standing + "; seated: " + seated);

        // Spawns an Apple 1.2 m out, rests it, aims the right hand at it, checks the aim can reach it, then closes the
        // pointing grip. Sets ok and verdict (the failure, or the note) instead of failing the step itself.
        IEnumerator PointedTake()
        {
            ok = false;
            groundY = float.NaN;
            // Past the grab radius, inside the game's 2 m interact reach: only a pointed interact could take it. Set
            // on the ground, then held where it rests (issue #55: dropped from body height it rolled 1-3 m on before
            // the aim, which then met the ground or the player's own body).
            var spot = GroundAhead(PingAppleOut);
            if (!SandboxActions.SpawnItemAt(apple, spot))
            {
                verdict = SandboxActions.LastMessage;
                yield break;
            }
            var go = SandboxActions.LastSpawned;
            spawned.Add(go);
            var item = go != null ? go.GetComponent<Item>() : null;
            yield return RestWithinReach(
                item,
                spot,
                PingAppleOut - 0.3f,
                PingAppleOut + 0.3f,
                PingAppleOut
            );
            if (item == null)
            {
                verdict = "spawned Apple has no Item";
                yield break;
            }
            bool left = false;
            // Aim with the hand open first, then check the hand's own aim line meets the Apple before the grip
            // closes: a line that meets the ground first (run 58, runs 65-66 "meets Ground") makes the game's
            // interact and its sphere-cast fallback stop there (Interaction.cs:214-241). Once blocked, the hand rises
            // 0.25 m and aims at the upper half instead.
            var aim = CentreOf(item);
            var firstAim = aim;
            var originAtAim = rig.Origin.position;
            yield return PingCooldownOver(pinger);
            Script(left).TriggerTouch = false;
            Script(left).Trigger = 0f;
            // The standing take leaves this grip closed: open it, or the close below makes no press edge.
            yield return GripTo(left, 0f, 0.1f);
            yield return null;
            HandBesideHead(left);
            for (float until = Now + 0.5f; Now < until; )
            {
                AimHand(rig, left, aim);
                yield return null;
            }
            float raise = 0f;
            string lineMeets = AimLineMeets(rig, left, item, aim);
            if (lineMeets != null)
            {
                aim = TopOf(item);
                raise = 0.25f;
                Script(left).Position += Vector3.up * raise;
                for (float until = Now + 0.4f; Now < until; )
                {
                    AimHand(rig, left, aim);
                    yield return null;
                }
                string again = AimLineMeets(rig, left, item, aim);
                if (again != null)
                {
                    // Issue #55: an Apple that rolled after it was aimed at, or a view that moved, shows here.
                    verdict = F(
                        $"the pointing hand's aim line never met the Apple (centre: {lineMeets}; raised, at its top: {again}; the Apple moved {Vector3.Distance(CentreOf(item), firstAim):0.00} m since first aimed at, the view {Vector3.Distance(rig.Origin.position, originAtAim):0.00} m, the aim line {Vector3.Angle(rig.Aim(left).forward, aim - rig.Aim(left).position):0.0} deg off the aim point; {StanceNote()}): the step would prove nothing"
                    );
                    yield break;
                }
            }
            // The precondition that makes the step mean something: a pointed interact could reach the Apple. The
            // hand's ray is the game's distance less the hand's offset from the head (InteractPatches.Raycasts), and
            // the sphere cast behind it starts half its area out and reaches its area past the end
            // (Interaction.cs:241).
            var pointFrom = rig.Aim(left);
            var interaction = Interaction.instance;
            float rayReach =
                pointFrom != null && interaction != null
                    ? interaction.distance
                        - Vector3.Distance(EyeNow(), pointFrom.position)
                        + 1.5f * interaction.area
                    : 0f;
            float toApple =
                pointFrom != null ? Vector3.Distance(pointFrom.position, aim) : float.MaxValue;
            if (toApple >= rayReach)
            {
                verdict = F(
                    $"the Apple lies {toApple:0.00} m from the pointing hand, past the pointed interact's {rayReach:0.00} m: nothing could pick it up, the step would prove nothing"
                );
                yield break;
            }
            float pingBefore = Interact.Ping.PingInput.LastPinged(pinger);
            float closedAt = Now;
            groundY = SolidBottom(item);
            handAt = rig.Hand(left).localPosition;
            yield return GripTo(left, 1f, 0.1f);
            // Still pointing at it while the interact lands, as a player does.
            for (float until = Now + 2f; Now < until && !Holding(apple); )
            {
                AimHand(rig, left, aim);
                yield return null;
            }
            bool taken = Holding(apple);
            float tookFor = Now - closedAt;
            bool pinged = Interact.Ping.PingInput.LastPinged(pinger) != pingBefore;
            var hovered = Interaction.instance != null ? Interaction.instance.currentHovered : null;
            var note = F(
                $"Apple {toApple:0.00} m from the pointing hand (ray {rayReach:0.00} m): taken {taken} {tookFor:0.00} s after the grip closed, pinged {pinged}, hovered {(hovered is UnityEngine.Object o && o != null ? o.name : "nothing")}, aim hand {PeakXR.Interact.PhysicalInteraction.AimHand}, {PeakXR.Interact.PhysicalInteraction.LastGripNote}"
            );
            ok = taken && !pinged;
            verdict = ok
                ? note
                : "a pointed grip with the thumb lifted did not interact cleanly: " + note;
        }
    }

    /// <summary>
    /// vr.460b (#128): seated, a thin item on ground below the virtual floor lies out of the lowered hand's reach, and a
    /// fist closed while the head looks at it takes it through the fallback interact on the head's pick
    /// (GripIntent.cs:297-299, the game's ray from the camera, Interaction.cs:204-221). It all happens on a level test
    /// platform (<see cref="TestSlope"/> at 0 degrees) the step warps onto first, so the ground past the slab is level on
    /// any spawn, and the Frisbee's ground must be that platform. The player stands on a test slab
    /// sized from the measured ground bias and the live seated mapping, so the ground past it lies 0.34 m under where a
    /// controller on the real floor puts the hand (0.29 m under the virtual floor at eye 1.15 m), less the rig's drop on
    /// the slab: the 0.074 m Frisbee needs about 0.20 m before that hand misses it. Every geometry term is a
    /// "staging:" failure, so a miss names the term and is no product verdict.
    /// </summary>
    IEnumerator SeatedLowThinStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var setting = ComfortConfig.SeatedSetting;
        if (setting == null || rig.SeatedMode)
        {
            stepSkip = setting == null ? "player.locomotion not installed" : "run already seated";
            yield break;
        }
        // Level ground it builds itself, as LevelStand's slab (Stance.cs) but on every spawn: on the beach spawn the sand
        // rose 0.21 m from the feet to the Frisbee on the first open heading and on none was it level (#128, b54).
        // Downhill first, so the 3 by 6 m platform floats clear of the ground; it goes at the step's restore.
        var downhill = Flat(c.data.groundNormal);
        RaycastHit platformTop = default;
        bool built = false;
        for (int i = 0; i < 8 && !built; i++)
            built = TestSlope(
                Feet(c),
                Quaternion.Euler(0f, i * 45f, 0f) * downhill,
                0f,
                out platformTop
            );
        if (!built)
        {
            RemoveTestSlab();
            Fail("staging: no heading takes the level test platform");
            yield break;
        }
        yield return WarpStand(c, platformTop.point);
        // Both hands open from the start: the glow (GripPreview) is only read for an open, free hand.
        yield return GripTo(false, 0f, 0.1f);
        yield return GripTo(true, 0f, 0.1f);
        Script(false).StickTouch = false;
        // vr.460's seated staging (above), with vr.239's real floor (Body.cs SeatedReachStep) read while standing.
        float eye = RigMath.TrackedEyeHeight(rig.HeightOffset);
        float realFloor = XRRuntimeInfo.FloorTracking
            ? 0f
            : eye - HeightCalibration.DefaultStandingEyeHeight;
        HeadFrame(out var head, out _, out _);
        var seatedHead = new Vector3(head.x, eye - 0.45f, head.z);
        GameObject slab = null;
        OnRestore(() =>
        {
            setting.Value = false;
            ReleaseHead();
            if (slab != null)
                UnityEngine.Object.Destroy(slab);
        });
        ScriptHead(seatedHead, VRInput.HeadRotation);
        yield return null;
        float before = rig.HeightOffset;
        setting.Value = true;
        yield return WaitFor(() => rig.HeightOffset > before + 0.3f, 3f);
        if (rig.HeightOffset <= before + 0.3f)
        {
            Fail(
                F(
                    $"staging: seated height did not recalibrate in 3 s (offset {before:0.00} -> {rig.HeightOffset:0.00} m)"
                )
            );
            yield break;
        }
        float seatedEye = RigMath.TrackedEyeHeight(rig.HeightOffset);
        float virtualFloor = seatedEye - HeightCalibration.DefaultStandingEyeHeight;
        if (!FaceOpenGround(c, rig))
        {
            Fail("staging: no open, level ground ahead");
            yield break;
        }
        yield return Wait(0.6f);

        // The slab's frame, read once before it stands: Feet(c) meets the slab after (layer Map), and the rig is not
        // turned again, so the outward axis is never re-read from the head after the warp.
        var feet = Feet(c);
        float g0 = feet.y - VfWorld();
        var outward = Flat(rig.Head.forward);
        var slabCentre = feet;
        // How high a controller on the real floor puts the hand over the virtual floor: 0.05 m at eye 1.15, none from
        // 1.175 at gain 2 (runs read 1.15 and 1.20), so a fixed depth left the hand gap 3 mm over its bound at 1.20.
        float handOver =
            SeatedReach.Y(realFloor, seatedEye, virtualFloor, rig.SeatedReachGain, true)
            - virtualFloor;
        // 0.13 m deeper than the 0.27 the Frisbee needs: the virtual floor rides the rig, whose height over the ground
        // was 0.35 m on the platform, where g0 is read, but 0.23-0.34 m over the slab's top (b55; ViewHeight held it
        // up to 0.07 m under the body in one run), so g came out up to 0.07 m short of g0's forecast (#128), and 0.12 m
        // at a full run's rig x0.885 (b60, #350).
        float s = Mathf.Clamp(g0 + 0.40f - handOver, 0.15f, 0.50f);
        float slabTop = feet.y + s;
        // As vr.152's bounce pad (Body.cs BounceStep), axis-aligned to the outward facing, its bottom on the ground.
        slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
        slab.name = "PeakXR_TestSeatedSlab";
        slab.layer = LayerMask.NameToLayer("Map");
        slab.transform.SetPositionAndRotation(
            feet + Vector3.up * (s * 0.5f),
            Quaternion.LookRotation(outward)
        );
        slab.transform.localScale = new Vector3(0.6f, s, 0.6f);
        Physics.SyncTransforms();
        // The same frame: the slab stands around the legs until the warp lifts the body onto it.
        if (!SandboxActions.Warp(c, CentreOver(c, feet + Vector3.up * (s + 0.1f))))
        {
            Fail("staging: warp refused (not the master client)");
            yield break;
        }
        yield return Wait(0.5f);
        yield return WaitFor(() => !c.warping, 3f);
        yield return WaitFor(() => c.data.isGrounded, 3f);
        yield return Wait(0.5f);
        if (Mathf.Abs(Feet(c).y - slabTop) > 0.05f)
        {
            Fail(
                F(
                    $"staging: not standing on the slab (feet {Feet(c).y - slabTop:0.00} m off its top, grounded {c.data.isGrounded})"
                )
            );
            yield break;
        }
        // The virtual floor rides the rig, which kept sinking for a second after the feet landed (b55 h4: 0.10 m, 0.04 m
        // of it between g's reading and the hand's): wait until it holds within 5 mm for 0.5 s, at most 3 s.
        float settledY = rig.Origin.position.y;
        for (float calm = Now, until = Now + 3f; Now < until && Now - calm < 0.5f; )
        {
            yield return null;
            if (Mathf.Abs(rig.Origin.position.y - settledY) > 0.005f)
            {
                settledY = rig.Origin.position.y;
                calm = Now;
            }
        }

        // The Frisbee, placed by its live bounds and held still (SpawnTestItem makes it kinematic): its near edge 0.05 m
        // past the slab's face, lying flat on the ground there.
        if (
            !Terrain(
                slabCentre + outward * 0.75f + Vector3.up * (s + 0.5f),
                Vector3.down,
                4f,
                out var groundHit
            )
        )
        {
            Fail("staging: no ground past the slab");
            yield break;
        }
        float itemGround = groundHit.point.y;
        var item = SpawnTestItem("Frisbee", groundHit.point + Vector3.up * 0.25f);
        if (!stepOk)
            yield break;
        item.transform.rotation = Quaternion.identity;
        if (item.rig != null)
            item.rig.rotation = Quaternion.identity;
        yield return null;
        Physics.SyncTransforms();
        var col = FirstSolid(item);
        if (col == null)
        {
            Fail("staging: the Frisbee has no solid collider");
            yield break;
        }
        float halfW = Mathf.Max(col.bounds.extents.x, col.bounds.extents.z);
        var want = slabCentre + outward * (0.30f + 0.05f + halfW);
        item.transform.position += new Vector3(
            want.x - col.bounds.center.x,
            itemGround + 0.003f - SolidBottom(item),
            want.z - col.bounds.center.z
        );
        if (item.rig != null)
            item.rig.position = item.transform.position;
        Physics.SyncTransforms();
        yield return null;
        var b = col.bounds;
        float nearDist = Vector3.Dot(b.center - slabCentre, outward) - halfW;
        bool nearLevel = Terrain(
            slabCentre + outward * 0.40f + Vector3.up * (s + 0.5f),
            Vector3.down,
            4f,
            out var nearGround
        );
        bool midLevel = Terrain(
            new Vector3(b.center.x, slabTop + 0.5f, b.center.z),
            Vector3.down,
            4f,
            out var midGround
        );
        float g = itemGround - VfWorld();
        string geometry = F(
            $"g0 {g0:0.00} m, floor hand {handOver:0.00} m, slab {s:0.00} m, ground {g:0.00} m over the virtual floor, Frisbee {b.size.y:0.000} m thick, {SolidBottom(item) - itemGround:0.000} m over the ground, near edge {nearDist:0.00} m from the slab centre"
        );
        // Ground poking through the platform would pass the level check on its own top.
        var under =
            groundHit.collider.gameObject != testSlab ? groundHit.collider
            : nearLevel && nearGround.collider.gameObject != testSlab ? nearGround.collider
            : midLevel && midGround.collider.gameObject != testSlab ? midGround.collider
            : null;
        if (under != null)
        {
            Fail(
                "staging: the Frisbee's ground is "
                    + under.name
                    + ", not the test platform: "
                    + geometry
            );
            yield break;
        }
        if (!nearLevel || !midLevel || Mathf.Abs(nearGround.point.y - midGround.point.y) > 0.05f)
        {
            Fail(
                F(
                    $"staging: the ground under the Frisbee is not level (near edge {(nearLevel ? nearGround.point.y - itemGround : float.NaN):0.00} m, centre {(midLevel ? midGround.point.y - itemGround : float.NaN):0.00} m): {geometry}"
                )
            );
            yield break;
        }
        string staging =
            g > -0.10f ? "the ground is not 0.10 m under the virtual floor"
            : b.size.y > 0.08f ? "the Frisbee is not thin"
            : Mathf.Abs(SolidBottom(item) - itemGround) > 0.02f
                ? "the Frisbee does not rest on the ground"
            : nearDist < 0.33f ? "the Frisbee is not clear of the slab"
            : null;
        if (staging != null)
        {
            Fail("staging: " + staging + ": " + geometry);
            yield break;
        }

        // The lowest hand: the controller on the real floor over the Frisbee's near half, a resting fist that does not
        // point, so neither the hand's reach nor a pointed pick could take it. Aimed at the sky: the pointed pick walks
        // the aim whatever the fingers (PointPickup.Walk), and SetHand's aim from the head ran down onto the Frisbee
        // (b55 h2: a pointed glow on it).
        var over = slabCentre + outward * (nearDist + 0.10f);
        Script(false).TriggerTouch = true;
        Script(false).ThumbrestTouch = true;
        Script(false).Trigger = 0f;
        var low = rig.Origin.InverseTransformPoint(over);
        low.y = realFloor;
        SetHand(false, low);
        for (float until = Now + 0.3f; Now < until; )
        {
            yield return null;
            AimHand(rig, false, rig.RightHand.position + Vector3.up);
        }
        yield return null;
        float handGap = rig.RightHand.position.y - b.max.y;
        float grab = Interact.InteractConfig.Instance.GrabRadius;
        if (handGap <= grab + 0.02f)
        {
            Fail(
                F(
                    $"staging: the lowered hand is only {handGap:0.00} m over the Frisbee's top (grab radius {grab:0.00}): {geometry}"
                )
            );
            yield break;
        }
        if (Interact.PhysicalInteraction.GripPreview(false) is Item lit && lit == item)
        {
            Fail(
                "staging: the lowered hand can grab the Frisbee ("
                    + Interact.PhysicalInteraction.PreviewNote(false)
                    + ")"
            );
            yield break;
        }

        // The press: the hand back beside the head, aimed at the sky, and the head looking at the Frisbee's near half.
        // The scripted head wins over a glance (ScriptHead writes the rotation after the hands), so it is pitched here.
        var aimPoint = new Vector3(over.x, b.max.y - 0.005f, over.z);
        HandBesideHead(false);
        for (float until = Now + 0.5f; Now < until; )
        {
            Look(aimPoint);
            AimHand(rig, false, EyeNow() + Vector3.up);
            yield return null;
        }
        var cam = MainCamera.instance != null ? MainCamera.instance.transform : null;
        var interaction = Interaction.instance;
        if (cam == null || interaction == null)
        {
            Fail("staging: no game camera or Interaction");
            yield break;
        }
        float eyeToAim = Vector3.Distance(cam.position, aimPoint);
        if (!col.Raycast(new Ray(cam.position, cam.forward), out _, interaction.distance))
        {
            Fail(
                F(
                    $"staging: the head ray misses the Frisbee within {interaction.distance:0.00} m (eye-to-aim {eyeToAim:0.00} m, {Vector3.Angle(cam.forward, aimPoint - cam.position):0.0} deg off the aim point): {geometry}"
                )
            );
            yield break;
        }
        if (!(interaction.currentHovered is Item hovered && hovered == item))
        {
            Fail(
                "staging: the head hovers "
                    + (
                        interaction.currentHovered is UnityEngine.Object o && o != null
                            ? o.name
                            : "nothing"
                    )
                    + ", not the Frisbee"
            );
            yield break;
        }
        if (
            GripIntent.IsPointing(LocalAvatar.ControllerCurls(false))
            || Interact.PhysicalInteraction.PreviewPointed(false)
        )
        {
            Fail(
                "staging: the fist reads as pointing ("
                    + Interact.PhysicalInteraction.PreviewNote(false)
                    + ")"
            );
            yield break;
        }

        float closedAt = Now;
        yield return GripTo(false, 1f, 0.1f);
        yield return null;
        var action = GripPressAction.None;
        for (float until = Now + 0.3f; Now < until && action == GripPressAction.None; )
        {
            action = Interact.PhysicalInteraction.HandAction(false);
            Look(aimPoint);
            yield return null;
        }
        if (action == GripPressAction.Climb)
        {
            Fail(
                "staging: the hand was near a climbable: "
                    + Interact.PhysicalInteraction.LastGripNote
            );
            yield break;
        }
        if (action is not (GripPressAction.Interact or GripPressAction.GrabItem))
        {
            Fail(
                "the fist did nothing: "
                    + action
                    + " ("
                    + Interact.PhysicalInteraction.LastGripNote
                    + ")"
            );
            yield break;
        }
        // The world Frisbee goes on pickup (Item.cs:612) and a new one appears in the hand: matched by its item id.
        for (float until = Now + 2f; Now < until && !Holding(item); )
        {
            Look(aimPoint);
            yield return null;
        }
        string note = F(
            $"{geometry}, lowered hand {handGap:0.00} m over its top, eye-to-aim {eyeToAim:0.00} m, press {action}, taken {Holding(item)} {Now - closedAt:0.00} s after the grip closed"
        );
        if (!Holding(item))
            Fail("the fist's fallback interact did not take the Frisbee in 2 s: " + note);
        else
            stepNote = note;

        float VfWorld() => rig.Origin.TransformPoint(new Vector3(0f, virtualFloor, 0f)).y;

        // Points the scripted seated head straight at a world point from where the game camera is now.
        void Look(Vector3 world)
        {
            var dir = Quaternion.Inverse(rig.Origin.rotation) * (world - EyeNow());
            ScriptHead(seatedHead, Quaternion.LookRotation(dir, Vector3.up));
        }
    }

    /// <summary>An item's first enabled solid collider, as <see cref="CentreOf"/> picks it; null when it has none.</summary>
    static Collider FirstSolid(Item item)
    {
        foreach (var col in item.colliders)
            if (col != null && col.enabled && !col.isTrigger)
                return col;
        return null;
    }

    /// <summary>The centre of an item's first solid collider's bounds (its pivot when it has none).</summary>
    static Vector3 CentreOf(Item item)
    {
        foreach (var col in item.colliders)
            if (col != null && col.enabled && !col.isTrigger)
                return col.bounds.center;
        return item.Center();
    }

    /// <summary>Null when the hand's aim line toward <paramref name="target"/> meets <paramref name="item"/> first;
    /// otherwise what it meets (the line the game's pointed interact casts, InteractPatches.Raycasts).</summary>
    static string AimLineMeets(VRRig rig, bool left, Item item, Vector3 target)
    {
        var aim = rig.Aim(left);
        if (aim == null)
            return "no aim pose";
        float reach = Vector3.Distance(aim.position, target) + 0.5f;
        // Past the player's own body, as the game's interact ray is (Interaction.cs:224): a plain raycast stopped at a
        // RigCollider of the arm it starts in, 0.04-0.66 m out, and failed the step with the Apple on the line (#55).
        if (
            !Interact.HandAim.FirstHit(
                Character.localCharacter,
                aim.position,
                aim.forward,
                reach,
                out var hit
            )
        )
            return F($"nothing within {reach:0.00} m");
        return hit.collider.GetComponentInParent<Item>() == item
            ? null
            : F($"{hit.collider.name} at {hit.distance:0.00} m");
    }

    /// <summary>Turns the rig (0, 180, then 90 degrees either way) until the 2 m ahead at chest height is clear and the
    /// ground 1.2 m ahead lies within 0.4 m of the feet. False when no direction is.</summary>
    static bool FaceOpenGround(Character c, VRRig rig)
    {
        var feet = Feet(c);
        foreach (float yaw in OpenGroundYaws)
        {
            var dir = Quaternion.Euler(0f, yaw, 0f) * Flat(rig.Head.forward);
            var chest = c.Center + Vector3.up * 0.3f;
            if (
                Physics.Raycast(
                    chest,
                    dir,
                    2f,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                )
            )
                continue;
            if (
                !Terrain(chest + dir * 1.2f, Vector3.down, 3f, out var ground)
                || Mathf.Abs(ground.point.y - feet.y) > 0.4f
            )
                continue;
            if (yaw != 0f)
                rig.RotateYaw(yaw);
            return true;
        }
        return false;
    }

    static readonly float[] OpenGroundYaws = { 0f, 180f, 90f, -90f };

    /// <summary>A point in the upper half of an item's solid colliders: above a centre sunk in uneven ground, yet inside a
    /// small item's outline (run 65's aim at 70 % up passed over the Apple and met the ground behind it).</summary>
    static Vector3 TopOf(Item item)
    {
        foreach (var col in item.colliders)
        {
            if (col != null && col.enabled && !col.isTrigger)
            {
                var b = col.bounds;
                return b.center + Vector3.up * (0.4f * b.extents.y);
            }
        }
        return item.Center();
    }

    /// <summary>
    /// vr.47e: an item that arrives in a hand whose grip is already closed is not the grip's to throw
    /// (<see cref="ReleaseArming"/>). The right hand holds an Apple with its grip closed; a second item is given (the
    /// game equips it, CharacterItems.cs:457) and a fast release follows: the new item stays in hand. Closing the grip
    /// on it again and the same release throws it. Then with items of one kind (<see cref="SameKindStep"/>).
    /// </summary>
    IEnumerator ArriveInClosedGripStep()
    {
        var items = new List<Item>(SandboxActions.Items);
        var apple = FindItem(items, AppleFragment);
        var other = FindItem(items, "Airplane Food");
        if (other == null)
            other = FindItem(items, "Granola");
        if (apple == null || other == null)
        {
            stepSkip = "no Apple or second one-hand food item";
            yield break;
        }
        const bool left = false;
        if (!SandboxActions.GiveItem(apple, left))
        {
            SetupFailed(SandboxActions.LastMessage);
            yield break;
        }
        yield return Until(() => Holding(apple), 5f, "given Apple not in hand");
        if (!stepOk)
            yield break;
        spawned.Add(HeldItem().gameObject);
        yield return GripTo(left, 1f, 0.1f);
        yield return Wait(0.3f);
        // Arrives while the grip stays closed.
        SandboxActions.GiveItem(other, left);
        yield return Until(() => Holding(other), 5f, "second item not equipped");
        if (!stepOk)
            yield break;
        var arrived = HeldItem();
        // Read now: the thrown item is gone by the note (run 53 threw reading its name).
        string arrivedName = arrived.name;
        spawned.Add(arrived.gameObject);
        yield return null;
        // vr.13's in-reach swing; the old arc ended about 1 m from the shoulder.
        ThrowArc(left, out var windup, out var release);
        yield return MoveTrack(left, windup, 0.4f);
        yield return Wait(0.3f);
        yield return SwingRelease(left, windup, release);
        yield return Wait(0.6f);
        bool kept = HeldItem() == arrived;
        // A fresh close on it arms the release again.
        yield return MoveTrack(left, windup, 0.3f);
        yield return GripTo(left, 1f, 0.1f);
        yield return Wait(0.3f);
        yield return SwingRelease(left, windup, release);
        yield return WaitFor(() => HeldItem() == null, 1.5f);
        bool thrown = HeldItem() == null;
        var note =
            $"{arrivedName} arrived in the closed grip: kept on the release {kept}; thrown after a fresh close {thrown}";
        if (!kept)
            Fail("a release dropped an item that arrived in the closed grip: " + note);
        else if (!thrown)
            Fail("a fresh close and fast release did not throw: " + note);
        else
        {
            Note(note);
            yield return SameKindStep(apple, left);
        }
    }

    /// <summary>
    /// The grip on an Apple without data on the ground (as the game leaves one whose script it switched off before its
    /// start) lets go of that Apple as the hand opens. With another of the kind in its place meanwhile it lets go of nothing: one
    /// from a pocket, and one handed over after the first was eaten.
    /// </summary>
    IEnumerator SameKindStep(Item apple, bool left)
    {
        var c = Character.localCharacter;
        yield return HandsRelease();
        foreach (var other in new[] { "none", "from a pocket", "handed over" })
        {
            SandboxActions.EmptyPlayer(c);
            yield return Wait(0.5f);
            if (other == "from a pocket")
            {
                SandboxActions.GiveItem(apple, left);
                yield return Until(() => Holding(apple), 5f, "given Apple not in hand");
                c.refs.items.EquipSlot(Zorro.Core.Optionable<byte>.None);
                yield return Until(() => HeldItem() == null, 3f, "the first Apple is not pocketed");
            }
            if (!stepOk)
                yield break;
            // The game takes no pickup within 0.25 s of an equip (Item.cs:580).
            yield return Wait(0.5f);
            HeadFrame(out var head, out var forward, out _);
            var lies = SpawnTestItem(
                AppleFragment,
                VRRig.Instance.Origin.TransformPoint(head + forward * 0.45f + Vector3.down * 0.3f)
            );
            if (lies == null)
                yield break;
            yield return Wait(0.3f);
            lies.data = null;
            yield return MoveTo(left, () => lies != null ? lies.Center() : HandFront(left), 0.4f);
            yield return GripTo(left, 1f, 0.1f);
            yield return Until(
                () => Holding(apple),
                3f,
                "the grip does not take the Apple: "
                    + PeakXR.Interact.PhysicalInteraction.LastGripNote
            );
            if (!stepOk)
                yield break;
            var grabbed = HeldItem();
            yield return Wait(0.5f);
            if (other == "from a pocket")
                c.refs.items.EquipSlot(Zorro.Core.Optionable<byte>.Some(0));
            else if (other == "handed over")
            {
                SandboxActions.EmptyPlayer(c);
                yield return Until(() => HeldItem() == null, 2f, "the Apple is not gone");
                yield return Wait(0.3f);
                SandboxActions.GiveItem(apple, left);
            }
            if (other != "none")
                yield return Until(
                    () => HeldItem() != grabbed && Holding(apple),
                    5f,
                    $"no other Apple {other}"
                );
            if (!stepOk)
                yield break;
            yield return Wait(0.3f);
            bool armed = PeakXR.Interact.PhysicalInteraction.GripHolds(left);
            yield return GripTo(left, 0f, 0.4f);
            yield return Wait(0.8f);
            bool kept = Holding(apple);
            Note($"grip on an Apple, another {other}: armed {armed}, kept {kept}");
            if (kept != (other != "none"))
                Fail($"grip on an Apple, another {other}: the open hand keeps it {kept}");
            if (HeldItem() != null)
                spawned.Add(HeldItem().gameObject);
            if (!stepOk)
                yield break;
        }
        SandboxActions.EmptyPlayer(c);
    }

    /// <summary>
    /// vr.47f: an item resting on sloped ground, partly sunk into it as items settle on uneven terrain. A 25 degree
    /// Map-layer slab rises away 0.7 m ahead of the feet, clear of the body; an Apple is held still with its centre 2 cm below the slab's
    /// surface. A hand on it grabs it: the grab's line of sight takes the item's top when its centre and nearest point
    /// are under the surface (<see cref="GrabSelector.SightPoints"/>).
    /// </summary>
    IEnumerator GrabOnSlopeStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        if (apple == null)
        {
            Fail("no Apple item");
            yield break;
        }
        var forward = Flat(rig.Head.forward);
        var slope =
            Vector3.up * Mathf.Cos(25f * Mathf.Deg2Rad) - forward * Mathf.Sin(25f * Mathf.Deg2Rad);
        var onSlope = Feet(c) + forward * 0.7f + Vector3.up * 0.15f;
        var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
        slab.name = "PeakXR_TestSlope";
        slab.layer = LayerMask.NameToLayer("Map");
        OnRestore(() =>
        {
            if (slab != null)
                UnityEngine.Object.Destroy(slab);
        });
        PlaceSlab(slab, onSlope, slope);
        if (!SandboxActions.SpawnItemAt(apple, onSlope + slope * 0.2f))
        {
            Fail(SandboxActions.LastMessage);
            yield break;
        }
        var go = SandboxActions.LastSpawned;
        spawned.Add(go);
        var item = go != null ? go.GetComponent<Item>() : null;
        yield return null;
        if (item == null || item.rig == null)
        {
            Fail("spawned Apple has no Item or body");
            yield break;
        }
        // Held still, sunk 2 cm, so it neither rolls down the slope nor sits cleanly on top.
        item.rig.isKinematic = true;
        item.transform.position = onSlope - slope * 0.02f;
        Physics.SyncTransforms();
        yield return Wait(0.3f);
        bool left = false;
        var at = item.Center();
        // A player squats for an item on the ground; a standing reach to it was about 1.5 m from the eye.
        LookAtHand(left);
        yield return ReachDown(left, () => at, 0.6f);
        if (OverReach(left) is { } far)
        {
            Fail(far);
            yield break;
        }
        yield return GripTo(left, 1f, 0.1f);
        yield return WaitFor(() => Holding(apple), 3f);
        bool held = Holding(apple);
        var note = F(
            $"Apple sunk 0.02 m into a 25 deg slope, hand {Vector3.Distance(rig.Hand(left).position, at):0.00} m from it: held {held}; {PeakXR.Interact.PhysicalInteraction.LastGripNote}"
        );
        if (!held)
            Fail("a hand on an item resting on a slope did not grab it: " + note);
        else
            Note(note);
    }

    /// <summary>
    /// vr.44d (external review #7): hammering a climbing spike is faster than holding. Holding the use button with the
    /// spike aimed at the test wall starts the game's cast; the free hand strikes the preview <c>HammerStrikes</c>
    /// times. The spike goes in sooner than the item's hold time, but no sooner than the cap
    /// (<see cref="HammerCast.MaxSpeedup"/>). While the cast fills, the game's own cast ring shows over a hand
    /// (<see cref="UI.HandWidgets.HandWidgetsRuntime.RingHand"/> 0 or 1 with <c>climbingSpikeCastProgress</c> &gt; 0;
    /// not checked when <c>HandWidgets.ProgressRing</c> is not Hand), the striking hand draws no PeakXR hover cue
    /// (<see cref="AffordanceRuntime.HoverDrawn(bool, out DenyReason)"/>), and that hand stays quiet since the cast
    /// began: no refusal reason, ring or pulse.
    /// </summary>
    IEnumerator HammerSpikeStep()
    {
        var c = Character.localCharacter;
        var tools = Interact.Tools.ToolsConfig.Instance;
        if (!tools.HammerSpikes)
        {
            stepSkip = "Interaction.Tools.HammerSpikes off";
            yield break;
        }
        var spike = FindItemComponent<ClimbingSpikeComponent>();
        if (spike == null)
        {
            stepSkip = "no climbing spike item";
            yield break;
        }
        // Stood back so the blade, laid along the aim (Interaction.AimHoldAlignment), ends short of the face: the
        // spike's blade collider reaches 0.66 m past its grip along +Z (the ClimbingSpike prefab: Spike MeshCollider
        // z 0.08-0.70, Hand_R z 0.04). From 0.6 m the controller sat 0.5 m from the face, the held blade's place lay
        // inside the wall, and the wall turned the welded spike 39 deg off the aim with the hand 0.40 m back (run 4).
        // The game starts a spike up to 2.5 m away (climbingSpikeStartDistanceGrounded).
        yield return ToWall(back: 0.5f);
        if (!wallReady)
            yield break;
        // Only the first spike in the slots places with primary use (climbingSpikeSelected, CharacterItems.cs:102-112,
        // :935-946): a spike an earlier step left in a pocket would make the held one's press do nothing.
        EmptyHotbar(c);
        yield return GiveAndHold(spike.GetComponent<Item>());
        if (!stepOk)
            yield break;
        // Aimed only on the holding hand's own weld, as AimHeld does: the equip's two-hand weld gives way at 0.5 s.
        yield return WaitFor(() => c.data.sinceItemAttach > 0.6f, 1f);
        float castTime = spike.GetComponent<Item>().usingTimePrimary;
        bool holdLeft = LocalHold.ItemInLeftHand;
        bool free = !holdLeft;
        var rig = VRRig.Instance;
        // The spike hand aims at the wall's real face, read from its collider (run 63: the old wall estimate put the
        // preview 0.21 m off the sandbox wall's face). The preview must land on that face before any swing; if it
        // does not, let go and aim again once.
        var wallCollider = wallFace.collider;
        // Out 0.3 m toward the wall, but never closer than 0.3 m to its face: a controller inside the wall leaves the
        // arm 0.55 m short of it and aims from inside the collider (run 66).
        var toWall = -Flat(wallFace.normal);
        float gap = wallCollider.Raycast(new Ray(rig.Head.position, toWall), out var headHit, 3f)
            ? headHit.distance
            : 0.6f;
        var spikeAim = rig.Origin.InverseTransformPoint(
            rig.Head.position + toWall * Mathf.Clamp(gap - 0.3f, 0.1f, 0.3f) + Vector3.down * 0.15f
        );
        SetHand(holdLeft, spikeAim);
        Vector3 FacePoint(Vector3 from)
        {
            return
                Terrain(from, -wallFace.normal, 3f, out var onFace)
                && onFace.collider == wallCollider
                ? onFace.point
                : wallCollider.ClosestPoint(from);
        }
        float OffFace(Vector3 p) => Vector3.Distance(p, wallCollider.ClosestPoint(p));
        var handlesBefore = new HashSet<int>();
        foreach (var h in FindObjectsByType<ClimbHandle>(FindObjectsSortMode.None))
            handlesBefore.Add(h.GetInstanceID());
        int before = handlesBefore.Count;
        var face = FacePoint(rig.Origin.TransformPoint(spikeAim));
        var preview = Vector3.zero;
        string press = "";
        float offFace = float.MaxValue;
        for (int attempt = 0; attempt < 2 && offFace > 0.2f; attempt++)
        {
            Script(holdLeft).Trigger = 0f;
            yield return Wait(0.2f);
            // The second try aims straight at the face from the spike's own aim line.
            if (attempt == 1 && HeldRay(rig, holdLeft, out var from, out _))
                face = FacePoint(from);
            // Aim the spike's blade, not the grip or the controller: interact.aim casts the spike along it (TryBarrel).
            // At least 0.3 s and until the blade (its hold's, or with Interaction.AimHoldAlignment off the physics
            // item, which trails its hold) points at the face within 2 deg, at most 0.8 s, as AimHeldAlong waits.
            for (float settleFrom = Now; ; )
            {
                AimHeldAt(rig, holdLeft, face);
                yield return null;
                float t = Now - settleFrom;
                if (
                    t >= 0.8f
                    || (
                        t >= 0.3f
                        && HeldRay(rig, holdLeft, out var bladeFrom, out var blade)
                        && Vector3.Angle(blade, face - bladeFrom) < 2f
                    )
                )
                    break;
            }
            CheckBarrelOnAim(rig, holdLeft, F($"vr.44d press {attempt + 1}"));
            Script(holdLeft).Trigger = 1f;
            yield return null;
            yield return null;
            press += F($" press {attempt + 1}: ") + SpikePressState(c, rig, holdLeft, spike, face);
            yield return WaitFor(() => Interact.Tools.SpikeHammer.Casting, 2f);
            if (!Interact.Tools.SpikeHammer.Casting)
                continue;
            preview = Interact.Tools.SpikeHammer.Preview;
            offFace = OffFace(preview);
        }
        if (!Interact.Tools.SpikeHammer.Casting)
        {
            Script(holdLeft).Trigger = 0f;
            Fail("holding the use button at the wall started no spike cast;" + press);
            yield return LetGoAll(c);
            yield break;
        }
        float started = Now;
        float castMark = CueMark();
        if (offFace > 0.2f)
        {
            Script(holdLeft).Trigger = 0f;
            Fail(
                F(
                    $"the spike's preview is {offFace:0.00} m off the wall face after two aims, at {preview} (aimed at {face}): it aimed elsewhere;"
                ) + press
            );
            yield return LetGoAll(c);
            yield break;
        }
        // Until the spike goes in, the game's cast ring fills over a hand (HandWidgets moves it there) and the
        // striking hand draws no PeakXR hover cue of its own. Sampled from the cast's start: a spike that goes in
        // during the strikes leaves the wait below no frame. RingHand 2 (on the HUD) counts as missing: the ring
        // widget was not found or not moved, and the hand shows nothing.
        var ringSettings = UI.HandWidgets.HandWidgetsFeature.Settings;
        bool ringDue =
            ringSettings != null && ringSettings.Ring.Value == UI.HandWidgets.RingPlacement.Hand;
        bool sawCastRing = false;
        int ringSeen = -1;
        var hoverSeen = DenyReason.None;
        bool sawHover = false;
        void SampleCast()
        {
            int ring = UI.HandWidgets.HandWidgetsRuntime.RingHand;
            if (ring >= 0)
                ringSeen = ring;
            sawCastRing |= ring is 0 or 1 && c.refs.items.climbingSpikeCastProgress > 0f;
            if (!sawHover && AffordanceRuntime.HoverDrawn(free, out var hover))
            {
                sawHover = true;
                hoverSeen = hover;
            }
        }
        // The aim line should leave the drawn piton's blade and end on the ghost (tester: "not where I aim").
        yield return Shot("vr-44d-piton-blade");
        SampleCast();
        int needed = tools.HammerStrikes;
        for (int i = 0; i < needed && Interact.Tools.SpikeHammer.Casting; i++)
        {
            var point = Interact.Tools.SpikeHammer.Preview;
            // Back past the strike's re-arm radius (SpikeHammer: 0.35 m) so each blow counts; run 57's 0.3 m never
            // re-armed it and landed 0 of 3. Along the preview's own normal, the direction the strike is measured on.
            var back = point + Interact.Tools.SpikeHammer.PreviewNormal * 0.45f;
            yield return MoveTo(free, () => back, 0.12f);
            yield return Wait(0.05f);
            // 0.45 m in 0.12 s: a strike at about 3.7 m/s into the wall.
            yield return MoveTo(free, () => point, 0.12f);
            SampleCast();
            yield return null;
            SampleCast();
        }
        int strikes = Interact.Tools.SpikeHammer.Strikes;
        string swing = Interact.Tools.SpikeHammer.LastSwing;
        float earliest = castTime / HammerCast.MaxSpeedup;
        for (
            float until = Now + castTime + 1f;
            Now < until
                && FindObjectsByType<ClimbHandle>(FindObjectsSortMode.None).Length <= before;

        )
        {
            SampleCast();
            yield return null;
        }
        float took = Now - started;
        bool quiet = CueLog.Capture.Quiet(free, castMark, out string loud);
        // The game places the spike itself (InstantiateItemRoom, CharacterItems.cs:1080), so it is not in spawned:
        // left on the wall, every later step's grip at that stand took it as a handle (run 57: vr.21 on).
        bool placed = false;
        foreach (var h in FindObjectsByType<ClimbHandle>(FindObjectsSortMode.None))
        {
            if (handlesBefore.Contains(h.GetInstanceID()))
                continue;
            placed = true;
            var view = h.GetComponentInParent<PhotonView>();
            spawned.Add(view != null ? view.gameObject : h.gameObject);
        }
        Script(holdLeft).Trigger = 0f;
        var note =
            F(
                $"{strikes} of {needed} strikes: placed {placed} after {took:0.00} s (hold {castTime:0.00} s, cap {earliest:0.00} s); cast ring {(!ringDue ? "not on a hand by setting" : sawCastRing ? "shown" : "missing")} (RingHand {ringSeen}); hover cue {(sawHover ? hoverSeen.ToString() : "none")}; last {swing};"
            ) + press;
        if (!placed)
            Fail("the hammered spike was not placed: " + note);
        else if (took >= castTime - 0.05f)
            Fail("hammering was not faster than holding: " + note);
        else if (took < earliest - 0.15f)
            Fail("hammering beat the cap: " + note);
        else if (ringDue && !sawCastRing)
            Fail(
                "the game's cast ring did not show over a hand while the spike cast filled: " + note
            );
        else if (sawHover)
            Fail("the striking hand drew a PeakXR hover cue during the cast: " + note);
        else if (!quiet)
            Fail($"the striking hand got a refusal during the cast ({loud}): " + note);
        else
            Note(note);
        yield return LetGoAll(c);
    }

    /// <summary>
    /// vr.44f: spikes in two slots and the second one drawn. Vanilla places only from the first spike slot
    /// (climbingSpikeSelected, CharacterItems.cs:102-112, :935-946), so the press at a wall in range does nothing;
    /// SpikeCue refuses it as <see cref="DenyReason.CantUse"/> (a kept refusal, no tint) with the ring on the first spike's
    /// belt slot. No cast starts and both spikes stay. Then the slide (#129): one shove along the wall and one raw press
    /// once the body moves at 1 m/s. A NoWall with the hold pose on and the wall in reach, a silent press with the hold
    /// pose on, or a cast fails; a shove too weak or a body that fell notes "not run"/"not judged" and leaves #129 open.
    /// Last a fall drops the arms: one press then must be refused as <see cref="DenyReason.NotNow"/> at the hand.
    /// </summary>
    IEnumerator SpikeSecondSlotStep()
    {
        var c = Character.localCharacter;
        var spike = FindItemComponent<ClimbingSpikeComponent>();
        if (spike == null)
        {
            stepSkip = "no climbing spike item";
            yield break;
        }
        var spikeItem = spike.GetComponent<Item>();
        yield return ToWall();
        if (!wallReady)
            yield break;
        EmptyHotbar(c);
        OnRestore(() => EmptyHotbar(c));
        if (
            c.player == null
            || !c.player.AddItem(spikeItem.itemID, null, out var first)
            || first == null
        )
        {
            Fail("no slot for the first spike");
            yield break;
        }
        yield return EquipDirect(spikeItem);
        if (!stepOk)
            yield break;
        var selected = c.refs.items.currentSelectedSlot;
        if (!selected.IsSome || selected.Value <= first.itemSlotID)
        {
            Fail(
                F(
                    $"the drawn spike is not the later one: first spike in slot {first.itemSlotID}, selected {(selected.IsSome ? selected.Value : -1)}"
                )
            );
            yield break;
        }
        bool left = LocalHold.ItemInLeftHand;
        var rig = VRRig.Instance;
        var toWall = -Flat(wallFace.normal);
        var wallCollider = wallFace.collider;
        float gap = wallCollider.Raycast(new Ray(rig.Head.position, toWall), out var headHit, 3f)
            ? headHit.distance
            : 0.6f;
        SetHand(
            left,
            rig.Origin.InverseTransformPoint(
                rig.Head.position
                    + toWall * Mathf.Clamp(gap - 0.3f, 0.1f, 0.3f)
                    + Vector3.down * 0.15f
            )
        );
        yield return Wait(0.2f);
        var face = wallFace.point;
        if (
            HeldRay(rig, left, out var from, out _)
            && wallCollider.Raycast(new Ray(from, toWall), out var onFace, 3f)
        )
            face = onFace.point;
        for (float until = Now + 0.3f; Now < until; )
        {
            AimHeldAt(rig, left, face);
            yield return null;
        }
        // A settled stance (#129): the one NoWall came with the body sliding 2 m/s and the hand 0.78 m off its controller,
        // the ring straight down. A slide that drops the arms hands the aim to the physical piton (HandAim.HoldTarget),
        // and the step measured the wall before the press only.
        var driver = AvatarPoseDriver.Of(c);
        // Held, not one frame's read: the frame the slide let the body touch ground reads settled too.
        float settledSince = float.PositiveInfinity;
        for (float until = Now + 3f; Now < until && Now - settledSince < SettledFor; )
        {
            AimHeldAt(rig, left, face);
            yield return null;
            if (!Settled(c, driver))
                settledSince = float.PositiveInfinity;
            else if (float.IsPositiveInfinity(settledSince))
                settledSince = Now;
        }
        if (Now - settledSince < SettledFor)
        {
            Fail(
                F(
                    $"setup: no settled stance held {SettledFor:0.00} s to press from in 3 s: grounded {c.data.isGrounded}, falling {c.data.fallSeconds:0.00} s, speed {c.data.avarageVelocity.magnitude:0.00} m/s, hold pose {Interact.HandAim.HoldPoseOn(c)}, arm weight {(driver != null ? driver.ArmWeight : 0f):0.00}"
                )
            );
            yield break;
        }
        // The precondition: in range, so only the slot rule can refuse it.
        float range = spike.climbingSpikeStartDistanceGrounded;
        if (
            !HeldRay(rig, left, out var spikeFrom, out var spikeDir)
            || !Physics.Raycast(
                spikeFrom,
                spikeDir,
                out var hit,
                range,
                HelperFunctions.GetMask(HelperFunctions.LayerType.TerrainMap)
            )
        )
        {
            Fail(
                F(
                    $"the spike hand's aim line meets no terrain within the {range:0.00} m start reach"
                )
            );
            yield break;
        }
        int spikesBefore = c.data.climbingSpikeCount;
        // The aim of the refused frame too: the wall above was measured before the press (#129).
        StartCoroutine(TrackPressAim(rig, left, Affordance.Count));
        yield return PressAndExpect(left, DenyReason.CantUse);
        bool cast = Interact.Tools.SpikeHammer.Casting;
        int spikesAfter = c.data.climbingSpikeCount;
        string note =
            F(
                $"first spike slot {first.itemSlotID}, drawn {selected.Value}, wall {hit.distance:0.00} m (reach {range:0.00} m) along {spikeDir}, at the press from {pressFrom} along {pressDir}, hold pose {pressHoldPose}, arm weight {pressArmWeight:0.00}, spikes {spikesBefore} then {spikesAfter}, cast {cast}; "
            ) + stepNote;
        if (!stepOk)
            stepNote = note;
        else if (cast || spikesAfter != spikesBefore)
            Fail("the refused press still cast or spent a spike: " + note);
        else
        {
            Note(note);
            yield return Slide();
            if (stepOk)
                yield return FallPress();
        }
        yield return LetGoAll(c);

        // #129's suspected state: the arms dropped by a fall hand the aim to the physical piton (HandAim.HoldTarget
        // needs ItemFrameOverridden), so the press and the game's cast follow the piton on the limp hands, wherever that
        // points. The refusal must name the body's state, at the hand, and neither the wall nor the slot (SpikeCue).
        IEnumerator FallPress()
        {
            for (float until = Now + 0.4f; Now < until; )
            {
                AimHeldAt(rig, left, face);
                yield return null;
            }
            // The hand stays where it is from here: AimHeldAt reads TryHeld, which follows the dropped piton.
            OnRestore(() => c.photonView.RPC("RPCA_UnFall", RpcTarget.All));
            c.photonView.RPC("RPCA_Fall", RpcTarget.All, 2f, 0f);
            yield return WaitFor(
                () => driver.ArmWeight <= 0f && !Interact.HandAim.HoldPoseOn(c),
                1f
            );
            var drawn = c.refs.items.currentSelectedSlot;
            bool spikeDrawn =
                c.data.currentItem != null
                && c.data.currentItem.TryGetComponent<ClimbingSpikeComponent>(out _)
                && drawn.IsSome
                && drawn.Value == selected.Value;
            if (driver.ArmWeight > 0f || Interact.HandAim.HoldPoseOn(c) || !spikeDrawn)
            {
                Fail(
                    F(
                        $"fall: setup: 1 s into the fall arm weight {driver.ArmWeight:0.00}, hold pose {Interact.HandAim.HoldPoseOn(c)}, spike drawn {spikeDrawn} (slot {(drawn.IsSome ? drawn.Value : -1)}): "
                    ) + stepNote
                );
                yield break;
            }
            int spikes = c.data.climbingSpikeCount;
            int before = Affordance.Count;
            StartCoroutine(TrackPressAim(rig, left, before));
            Affordance.ResetGate();
            Script(left).TriggerTouch = true;
            Script(left).Trigger = 1f;
            yield return Wait(0.6f);
            Script(left).Trigger = 0f;
            Script(left).TriggerTouch = false;
            bool fallCast = Interact.Tools.SpikeHammer.Casting;
            bool refused = Affordance.Count > before && Affordance.LastLeft == left;
            var reason = Affordance.LastReason;
            bool meets = Physics.Raycast(
                pressFrom,
                pressDir,
                out var met,
                range + 4f,
                HelperFunctions.GetMask(HelperFunctions.LayerType.TerrainMap)
            );
            float off = Vector3.Distance(Affordance.LastPosition, pressHand);
            string detail = F(
                $"; fall: hold pose {pressHoldPose}, arm weight {pressArmWeight:0.00}, control {c.data.currentRagdollControll:0.00}, falling {c.data.fallSeconds:0.00} s, press from {pressFrom} along {pressDir}, piton ray meets terrain {(meets ? met.distance : -1f):0.00} m (reach {range:0.00} m), refusal {(refused ? reason.ToString() : "none")} {off:0.00} m from the hand, spikes {spikes} then {c.data.climbingSpikeCount}, cast {fallCast}"
            );
            // The slide's note (stepNote) goes on, as Note replaces it while the step passes.
            string all = stepNote + detail;
            if (pressHoldPose)
                Fail("fall: the press aimed with the hold pose on, the arms not dropped" + all);
            else if (fallCast || c.data.climbingSpikeCount != spikes)
                Fail("fall: the refused press still cast or spent a spike" + all);
            else if (!refused)
                Fail("fall: the press gave no cue" + all);
            else if (reason != DenyReason.NotNow)
                Fail("fall: the refusal does not name the fall (NotNow)" + all);
            // The hand stays still; the view may ease off the fallen body between the cue and this frame's sample.
            else if (off > 0.3f)
                Fail("fall: the refusal is not at the hand" + all);
            else
                Note(all);
            yield return WaitFor(() => driver.ArmWeight >= 1f, 6f);
            if (stepOk && driver.ArmWeight < 1f)
                Note(
                    stepNote
                        + F(
                            $"; arms not back 6 s after the fall (arm weight {driver.ArmWeight:0.00})"
                        )
                );
        }

        // #129's own stance: one shove along the wall, one raw press once the body slides at SlideSpeed or more.
        IEnumerator Slide()
        {
            for (float until = Now + 0.4f; Now < until; )
            {
                AimHeldAt(rig, left, face);
                yield return null;
            }
            int spikes = c.data.climbingSpikeCount;
            var along = Vector3.Cross(Vector3.up, wallFace.normal).normalized;
            c.RPCA_AddForceAtPosition(along * SlideShove, c.Center, 2f);
            float peak = 0f;
            bool pressed = false;
            for (float until = Now + 1f; Now < until && !pressed; )
            {
                AimHeldAt(rig, left, face);
                yield return null;
                peak = Mathf.Max(peak, c.data.avarageVelocity.magnitude);
                pressed = c.data.avarageVelocity.magnitude >= SlideSpeed;
            }
            int before = Affordance.Count;
            float speed = c.data.avarageVelocity.magnitude;
            float control = c.data.currentRagdollControll;
            bool grounded = c.data.isGrounded;
            float falling = c.data.fallSeconds;
            bool pose = Interact.HandAim.HoldPoseOn(c);
            var arms = AvatarPoseDriver.Of(c);
            float weight = arms != null ? arms.ArmWeight : 0f;
            HeldRay(rig, left, out var from, out var dir);
            bool slideCast = false;
            if (pressed)
            {
                StartCoroutine(TrackPressAim(rig, left, before));
                Affordance.ResetGate();
                Script(left).TriggerTouch = true;
                Script(left).Trigger = 1f;
                for (float until = Now + 0.6f; Now < until; )
                {
                    AimHeldAt(rig, left, face);
                    yield return null;
                    slideCast |= Interact.Tools.SpikeHammer.Casting;
                    peak = Mathf.Max(peak, c.data.avarageVelocity.magnitude);
                }
                Script(left).Trigger = 0f;
                Script(left).TriggerTouch = false;
            }
            bool refused = pressed && Affordance.Count > before && Affordance.LastLeft == left;
            var reason = Affordance.LastReason;
            if (refused)
            {
                // TrackPressAim's sample is the refused frame's.
                (pose, weight, from, dir) = (pressHoldPose, pressArmWeight, pressFrom, pressDir);
            }
            float wall = wallCollider.Raycast(new Ray(from, dir), out var wallHit, 3f)
                ? wallHit.distance
                : float.PositiveInfinity;
            yield return WaitFor(() => c.data.currentRagdollControll > 0.9f, 4f);
            yield return Wait(0.5f);
            slideCast |= Interact.Tools.SpikeHammer.Casting;
            int spikesLeft = c.data.climbingSpikeCount;
            string detail = F(
                $"shove {SlideShove:0} along {along}, peak {peak:0.00} m/s; at the press {speed:0.00} m/s, control {control:0.00}, grounded {grounded}, falling {falling:0.00} s, hold pose {pose}, arm weight {weight:0.00}, from {from} along {dir}, wall {wall:0.00} m (reach {range:0.00} m); refusal {(refused ? reason.ToString() : "none")}, spikes {spikes} then {spikesLeft}, cast {slideCast}"
            );
            if (slideCast || spikesLeft != spikes)
                Fail("slide: the press cast or spent a spike: " + detail);
            else if (!pressed)
                Note(
                    note
                        + F(
                            $"; slide phase not run: shove reached {peak:0.00} m/s (#129 still open)"
                        )
                );
            else if (control < 0.9f)
                Note(
                    note
                        + F(
                            $"; slide not judged: body fell (control {control:0.00}) (#129 still open)"
                        )
                );
            else if (refused && reason == DenyReason.NoWall && pose && wall <= range)
                Fail(
                    F(
                        $"slide: NoWall at a wall {wall:0.00} m away while sliding {speed:0.00} m/s, hold pose True (#129): "
                    ) + detail
                );
            else if (refused && reason == DenyReason.NoWall)
                Note(
                    note
                        + F(
                            $"; slide: NoWall with hold pose {pose} / wall {wall:0.00} m: the rule working; "
                        )
                        + detail
                );
            else if (refused && reason == DenyReason.CantUse)
                Note(
                    note
                        + F(
                            $"; slide: CantUse at {speed:0.00} m/s (hold pose {pose}, arms {weight:0.00}): the NoWall cue ruled out for a slide; "
                        )
                        + detail
                );
            else if (!refused && pose)
                Fail("slide: the press gave no cue: " + detail);
            else if (!refused)
                Note(note + "; slide: no cue, hold pose False; " + detail);
            else
                Note(
                    note + F($"; slide: {reason} at {speed:0.00} m/s (hold pose {pose}); ") + detail
                );
        }
    }

    /// <summary>vr.44f's slide shove: vr.149's heavy knock (Body.cs:1245).</summary>
    const float SlideShove = 450f;

    /// <summary>The body speed at which vr.44f's slide phase presses (#129's NoWall came at about 2 m/s).</summary>
    const float SlideSpeed = 1f;

    /// <summary>How long vr.44f's stance must stay <see cref="Settled"/> before the press.</summary>
    const float SettledFor = 0.25f;

    /// <summary>The body stands still and the hold, not the physical item, aims the held spike.</summary>
    static bool Settled(Character c, AvatarPoseDriver driver) =>
        c.data.isGrounded
        && c.data.fallSeconds <= 0f
        && c.data.avarageVelocity.magnitude < 0.3f
        && driver != null
        && driver.ArmWeight >= 1f
        && Interact.HandAim.HoldPoseOn(c);

    /// <summary>vr.393's left hand at chest height 0.15 m off the wall face, fingers into it, held there 0.6 s; then,
    /// once the slot lockout is out, its controller turned 145 degrees about up, which the give follows at once.</summary>
    IEnumerator WallFacingTurn(Character c, VRRig rig)
    {
        var origin = rig.Origin;
        var into = -Flat(wallFace.normal).normalized;
        var right = Vector3.Cross(Vector3.up, into);
        var at = wallFace.point + wallFace.normal * 0.15f - right * 0.15f;
        at.y = rig.Head.position.y - 0.35f;
        var up = origin.InverseTransformDirection(Vector3.up);
        SetHand(true, origin.InverseTransformPoint(at));
        HoldTurn(true, HandLook(origin.InverseTransformDirection(into), up));
        yield return Wait(0.6f);
        yield return SlotSettled();
        HoldTurn(
            true,
            HandLook(
                origin.InverseTransformDirection(Quaternion.AngleAxis(145f, Vector3.up) * into),
                up
            )
        );
        Plugin.Log.LogInfo(
            F(
                $"[selftest] vr.393 left hand {Vector3.Distance(c.refs.ragdoll.partDict[BodypartType.Hand_L].Rig.position, at):0.00} m from its spot 0.15 m off the wall, its controller turned 145 deg for the spike's give"
            )
        );
    }

    /// <summary>What vr.393 allows between a settled item's grip and its welded hand's turn, degrees: the weld's slop.</summary>
    const float HeldGripOffMax = 5f;

    /// <summary>
    /// <c>vr.393-hand-change-at-wall</c>: at vr.267's wall, an Apple into the right hand, then the ClimbingSpike into the
    /// left and the RopeShooter into the right, each a hand change the wall may keep off its hand. Every give's weld
    /// check (<see cref="EquipWeldCheck"/>) judges it: the weld turned the hand by the whole grip mismatch in one write
    /// when the map refused the move (#393 review), and the hand or item then went tens of m/s.
    /// </summary>
    IEnumerator HandChangeAtWallStep()
    {
        var c = Character.localCharacter;
        var spike = FindItemComponent<ClimbingSpikeComponent>();
        var apple = FindItem(SandboxActions.Items, ThrowItemName);
        var shooter = FindItem(SandboxActions.Items, "RopeShooter");
        if (spike == null || apple == null || shooter == null)
        {
            stepSkip = "no ClimbingSpike, Apple or RopeShooter item";
            yield break;
        }
        // The RopeShooter's place on the right hand's body, in that body's frame: a plain equip in the open puts it
        // there (AvatarPoseDriver.AttachAtEquip). At the wall a slab is built on the far end of that place, so the hand
        // change's place reads blocked by construction while the line to it stays clear: the wall alone gave the case
        // in about half the launches, by where the body stood (#393).
        var driver = AvatarPoseDriver.Of(c);
        EmptyHotbar(c);
        int weldsAtRead = driver != null ? driver.EquipWelds : 0;
        yield return GiveAndHold(shooter, false);
        if (!stepOk)
            yield break;
        yield return WaitFor(() => c.data.sinceItemAttach > 0.1f, 1f);
        var held = HeldItem();
        var handR = c.refs.ragdoll.partDict[BodypartType.Hand_R].Rig;
        if (
            held == null
            || driver == null
            // The equip's own weld, its move onto the hand not refused: the locked weld keeps it where it was put.
            || driver.EquipWelds == weldsAtRead
            || driver.EquipWeldMapRefused
            || !PeakXR.Interact.ItemGrabShape.ColliderBox(
                held,
                held.transform.worldToLocalMatrix,
                out var boxMin,
                out var boxMax
            )
        )
        {
            SetupFailed(
                F(
                    $"the RopeShooter was not put on the right hand's body in the open (welded {(driver != null && driver.EquipWelds != weldsAtRead)}, refused by the map {driver != null && driver.EquipWeldMapRefused})"
                )
            );
            yield break;
        }
        var inHand = Quaternion.Inverse(handR.rotation);
        var shooterAt = inHand * (held.transform.position - handR.position);
        var shooterTurn = inHand * held.transform.rotation;
        var shooterScale = held.transform.lossyScale;
        var shooterBox = new Bounds(((boxMin + boxMax) * 0.5f).U(), (boxMax - boxMin).U());
        // Its weld's slip watch ends before ToWall warps.
        yield return Wait(EquipWeldSettle);
        c.refs.items.EquipSlot(Zorro.Core.Optionable<byte>.None);
        yield return WaitFor(() => HeldItem() == null, 2f);
        GameObject placeSlab = null;
        OnRestore(() => Remove(placeSlab));
        yield return ToWall();
        if (!wallReady)
            yield break;
        // The left hand's turn is held from the wall's give to the step's end.
        OnRestore(() => FreeTurn(true));
        // The equip reads its place for each hand change, so a pick that skips the place check fails apart from a miss.
        AvatarPoseDriver.RecordEquipPlace = true;
        OnRestore(() => AvatarPoseDriver.RecordEquipPlace = false);
        EmptyHotbar(c);
        var rig = VRRig.Instance;
        if (driver != null)
            driver.ResetWeldMax();
        foreach (
            var (item, left) in new[]
            {
                (apple, false),
                (spike.GetComponent<Item>(), true),
                (shooter, false),
            }
        )
        {
            if (!stepOk)
                yield break;
            // The reviewer's case for the spike (#393): the left hand at the wall face, its fingers into the wall, then its
            // controller turned 145 degrees away in the frame the spike is given. The hand's body still faces the wall at
            // the attach, so the spike put on it would have its blade in the wall (the move is refused), and so would
            // the spike turned to it: the old weld turned the hand by the whole mismatch in one write.
            float shooterNearer = 0f;
            // The nearest offset that left the place open and the farthest the line check refused: the case lies between.
            float openAt = float.NaN;
            float lineAt = float.NaN;
            float shooterOff = float.NaN;
            float handBodyOff = float.NaN;
            for (int shooterTry = 0; ; shooterTry++)
            {
                if (left && rig != null)
                    yield return WallFacingTurn(c, rig);
                else if (!left)
                {
                    // Both hands give from their rest, as the runs that found the RopeShooter's case had them: there, at the
                    // wall, the place on the right hand's body lay in the wall while the lines to it were clear. With the left
                    // hand still aimed up at the chest the equip put the item elsewhere and the case never came (b66 g41d).
                    FreeTurn(true);
                    FreeTurn(false);
                    HeadFrame(out var head, out var forward, out var right);
                    SetHand(true, Rest(head, forward, -right).Position);
                    // A RopeShooter given again comes from nearer the wall (its place was open) or farther (the line refused).
                    // Tracking space, as SetHand takes it: the wall's world normal turned into the rig's frame.
                    var hand = Rest(head, forward, right).Position;
                    if (rig != null)
                    {
                        var into = rig.Origin.InverseTransformDirection(-wallFace.normal);
                        into.y = 0f;
                        hand += into.normalized * shooterNearer;
                        shooterOff = Vector3.Dot(
                            rig.Origin.TransformPoint(hand) - wallFace.point,
                            wallFace.normal
                        );
                    }
                    SetHand(false, hand);
                    yield return Wait(0.3f);
                    // The hand's body stops at the face while its controller goes past it: in a full run the controller
                    // went 0.1-0.3 m past and the place stayed open; the body's offset is what the place is read from.
                    handBodyOff = Vector3.Dot(
                        c.refs.ragdoll.partDict[BodypartType.Hand_R].Rig.position - wallFace.point,
                        wallFace.normal
                    );
                    if (ReferenceEquals(item, shooter))
                    {
                        Remove(placeSlab);
                        var handNow = c.refs.ragdoll.partDict[BodypartType.Hand_R].Rig;
                        placeSlab = PlaceEndSlab(
                            handNow.position + handNow.rotation * shooterAt,
                            handNow.rotation * shooterTurn,
                            shooterScale,
                            shooterBox,
                            c.refs.ragdoll.partDict[BodypartType.Hand_L].Rig.position
                        );
                        PassHolder(c, new List<GameObject> { placeSlab });
                        // What the place's box meets as built (the place check's broad phase): the slab, and the wall when
                        // the stand alone would have given the case.
                        var placeRot = handNow.rotation * shooterTurn;
                        var met = Physics.OverlapBox(
                            handNow.position
                                + handNow.rotation * shooterAt
                                + placeRot * Vector3.Scale(shooterBox.center, shooterScale),
                            Vector3.Scale(
                                shooterBox.extents,
                                new Vector3(
                                    Mathf.Abs(shooterScale.x),
                                    Mathf.Abs(shooterScale.y),
                                    Mathf.Abs(shooterScale.z)
                                )
                            ),
                            placeRot,
                            HelperFunctions.terrainMapMask,
                            QueryTriggerInteraction.Ignore
                        );
                        var names = new List<string>();
                        foreach (var m in met)
                            names.Add(m.name);
                        Plugin.Log.LogInfo(
                            "[selftest] vr.393 RopeShooter place box meets: "
                                + string.Join(", ", names)
                        );
                    }
                }
                int weldsBefore = driver != null ? driver.EquipWelds : 0;
                yield return GiveAndHold(item, left);
                if (placeSlab != null && driver != null)
                {
                    // Where the equip left the RopeShooter against its predicted place, in the hand body's frame: on the
                    // place when the move was not refused.
                    yield return WaitFor(() => driver.EquipWelds != weldsBefore, 0.5f);
                    var handNow = c.refs.ragdoll.partDict[BodypartType.Hand_R].Rig;
                    var gave = HeldItem();
                    if (gave != null)
                        Plugin.Log.LogInfo(
                            F(
                                $"[selftest] vr.393 RopeShooter at its weld {Vector3.Distance(Quaternion.Inverse(handNow.rotation) * (gave.transform.position - handNow.position), shooterAt):0.000} m and {Quaternion.Angle(Quaternion.Inverse(handNow.rotation) * gave.transform.rotation, shooterTurn):0} deg off its place read in the open; slab {placeSlab.transform.position} size {placeSlab.transform.localScale}, item at {gave.transform.position}"
                            )
                        );
                }
                // The holding hand goes to the chest, aimed up and back over the shoulder as vr.267 holds the spike clear,
                // so the item turned to it clears the wall: at the step's usual rest, 0.4 m ahead of the eyes, the controller
                // itself was past the wall face, and beside the hip with the fingers out the spike's blade still reached past
                // it; the RopeShooter's owed turn then never ran either (vr.393, b66 g41d).
                FreeTurn(left);
                if (rig != null)
                {
                    SetHand(
                        left,
                        rig.Origin.InverseTransformPoint(rig.Head.position + Vector3.down * 0.3f)
                    );
                    var away = rig.Head.position + (Vector3.up + Flat(wallFace.normal)) * 10f;
                    for (float until = Now + 0.6f; Now < until; )
                    {
                        AimHand(rig, left, away);
                        yield return null;
                    }
                }
                // Judged before the step can end on another failure: the equip's slip check fails a RopeShooter put in the
                // wall 0.3 s after its attach, and the step then stopped before saying why (b66 g41g).
                yield return WaitFor(() => c.data.sinceItemAttach > 0.6f, 1f);
                var seen = ReadShooterCase(driver, item, shooter, weldsBefore);
                Remove(placeSlab);
                placeSlab = null;
                // Where the body stands after the steps before it varies, so one rest misses the case now and then (the
                // place open at the wall, b66 g41i): the hand moves 0.1 m and the RopeShooter is given again.
                if (
                    stepOk
                    && shooterTry < ShooterTries - 1
                    && seen is { } missed
                    && HandChangeCases.Missed(missed)
                )
                {
                    if (seen == HandChangeCase.PlaceOpen)
                        openAt = shooterNearer;
                    else
                        lineAt = shooterNearer;
                    // The case's window can be under 0.1 m wide (open at 0.19 m past the face, the line refused at 0.29
                    // m, b66 rc): once both sides are seen, the next give goes halfway between them.
                    shooterNearer =
                        float.IsNaN(openAt) || float.IsNaN(lineAt)
                            ? shooterNearer + (seen == HandChangeCase.PlaceOpen ? 0.1f : -0.1f)
                            : (openAt + lineAt) * 0.5f;
                    Plugin.Log.LogInfo(
                        F(
                            $"[selftest] vr.393 RopeShooter case missed ({seen}): the right hand's controller {shooterOff:0.00} m off the wall face, its body {handBodyOff:0.00} m; given again with it {shooterNearer:+0.00;-0.00} m toward the wall"
                        )
                    );
                    yield return ReleaseHeld();
                    // The give was a hand change because the spike before it was in the left hand. With nothing held the
                    // next give would be no hand change and never reach the case (blind review of 57f967d6), and setting
                    // the hand flag is not enough: the item's arrival picks its hand again (g41k-miss-097). The Apple goes
                    // into the left hand first, so the RopeShooter is taken over from it as it was from the spike.
                    yield return GiveAndHold(apple, true);
                    if (!stepOk)
                        yield break;
                    continue;
                }
                bool shooterOk = JudgeShooterCase(seen, shooterTry + 1);
                if (!stepOk || !shooterOk)
                    yield break;
                break;
            }
            // An owed turn (the item welded as it lay about the hand, its turn meeting the wall) must run once the hand
            // is off the wall: kept owed, the game's hold torque fought the locked weld for the hold (#393 review).
            bool owedAtSettle = driver != null && driver.TurnStillOwed;
            float turnedBefore = driver != null ? driver.TurnOwedDone : -1f;
            if (owedAtSettle)
            {
                yield return WaitFor(() => driver == null || !driver.TurnStillOwed, OwedTurnWait);
                // The owed turn's weld is watched as the others are (AvatarPoseDriver.WatchOtherWeld).
                yield return Wait(EquipWeldWatch);
            }
            bool owed = driver != null && driver.TurnStillOwed;
            // The turn ran only if its weld was made: an owed turn also ends when our joint goes, and with no joint of
            // ours the grip reads -1 (#393 review).
            bool turnRan =
                driver != null && !owed && (!owedAtSettle || driver.TurnOwedDone != turnedBefore);
            float off = driver != null ? driver.HeldGripOff() : -1f;
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] vr.393 {item.name}: a turn owed at the settle {owedAtSettle}, still {owed}{(owedAtSettle && turnRan ? F($" (turned {driver.TurnOwedDone:0} deg)") : "")}; its grip {off:0.0} deg off the hand's turn"
                )
            );
            if (owedAtSettle && !turnRan)
            {
                // Where the item and its place stand, and what its turned box meets: the hand's rest was taken to be
                // off the wall (vr.393, b66 g41d).
                Plugin.Log.LogInfo(
                    F(
                        $"[selftest] vr.393 {item.name} owed turn: {driver.TurnOwedWhy()}; {driver.WeldWhy()}"
                    )
                );
                Fail(
                    F(
                        $"{item.name}: the owed turn to the hand never ran in {OwedTurnWait} s off the wall"
                    )
                );
            }
            // Off our weld is right while the wall keeps the item in the free carry: judged only when a weld is due.
            else if (off < 0f && (driver == null || !driver.CarriedFree))
                Fail(F($"{item.name}: not on our weld 0.6 s after its attach, nor carried free"));
            else if (off < 0f)
                Plugin.Log.LogInfo(
                    F(
                        $"[selftest] vr.393 {item.name}: carried free 0.6 s after its attach, its grip not judged"
                    )
                );
            else if (off > HeldGripOffMax)
                Fail(
                    F(
                        $"{item.name}: its grip {off:0.0} deg off the welded hand's turn (limit {HeldGripOffMax} deg)"
                    )
                );
        }
        // Every weld of the step, whoever made it (equip, rejoin, retry, a grip change, an owed turn).
        JudgeStepWelds("vr.393", driver);
    }

    /// <summary>vr.393: a slab over the outer half of the item's box (item frame) at the place (<paramref name="pos"/>,
    /// <paramref name="rot"/>), on its long axis's end away from <paramref name="away"/> (the hand the item comes from).
    /// The place check's box meets it (AvatarPoseDriver.PlaceBlocker); the line from the item to the place's centre, which
    /// the line check casts first (EquipMoveClear), does not.</summary>
    static GameObject PlaceEndSlab(
        Vector3 pos,
        Quaternion rot,
        Vector3 scale,
        Bounds box,
        Vector3 away
    )
    {
        var abs = new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
        var size = Vector3.Scale(box.size, abs);
        var centre = pos + rot * Vector3.Scale(box.center, scale);
        int axis =
            size.x >= size.y && size.x >= size.z ? 0
            : size.y >= size.z ? 1
            : 2;
        var along = Vector3.zero;
        along[axis] = 1f;
        var end = rot * along;
        if (Vector3.Dot(end, centre - away) < 0f)
            end = -end;
        float half = 0.5f * size[axis];
        var slab = size + Vector3.one * 0.1f;
        slab[axis] = 0.5f * half + 0.05f;
        return MakeSlab(centre + end * (0.75f * half + 0.025f), rot, slab);
    }

    /// <summary>Tries vr.393 gives the RopeShooter to come to its case: the right hand 0.1 m nearer the wall or farther
    /// each time, then halfway between the last open place and the last line refusal.</summary>
    const int ShooterTries = 4;

    /// <summary>vr.393's RopeShooter give, null for another item: the case is a hand change whose move onto the right
    /// hand's body the place check refuses (<see cref="AvatarPoseDriver.EquipWeldPlaceRefused"/>), since that place lies
    /// in the wall. The place's own reading (<see cref="AvatarPoseDriver.EquipWeldPlaceBlocked"/>) tells a pick that
    /// skipped the check (9ba557f1: the RopeShooter was pushed out through the hand) from a staging miss. Logged for
    /// every give.</summary>
    static HandChangeCase? ReadShooterCase(
        AvatarPoseDriver driver,
        Item item,
        Item shooter,
        int weldsBefore
    )
    {
        if (driver == null || !ReferenceEquals(item, shooter))
            return null;
        // Read only off this give's own weld: the spike's before it is a refused hand change too.
        bool welded = driver.EquipWelds != weldsBefore;
        bool picked = welded && driver.EquipWeldPicked;
        bool refused = welded && driver.EquipWeldPlaceRefused;
        bool placeBlocked = welded && driver.EquipWeldPlaceBlocked;
        Plugin.Log.LogInfo(
            F(
                $"[selftest] vr.393 {item.name} attach: our equip weld {welded}, a hand change {picked}, its place on the hand blocked {placeBlocked}, its move onto the hand refused by the place check {refused}"
            )
        );
        return HandChangeCases.Read(
            picked,
            refused,
            welded && driver.EquipWeldMapRefused,
            placeBlocked
        );
    }

    /// <summary>The RopeShooter's verdict once its tries are spent: false ends the step. A blocked place put on the hand
    /// fails; a case the staging never reached is a setup failure, never a pass.</summary>
    bool JudgeShooterCase(HandChangeCase? seen, int gives)
    {
        switch (seen)
        {
            case null:
            case HandChangeCase.Refused:
                return true;
            case HandChangeCase.NoPick:
                SetupFailed(
                    "the RopeShooter's give was no hand change on our equip weld: the case never came"
                );
                return false;
            case HandChangeCase.LineRefused:
                // The line check refused first, so the place check this step guards never ran.
                SetupFailed(
                    F(
                        $"the RopeShooter's hand change was refused by the line check on the last of {gives} gives: the place check never ran"
                    )
                );
                return false;
            case HandChangeCase.PlaceOpen:
                SetupFailed(
                    F(
                        $"the RopeShooter's place on the hand was open at the wall on the last of {gives} gives: the case never came"
                    )
                );
                return false;
            default:
            {
                // Added to an earlier failure's note, which Fail keeps: the equip's slip check fails such a RopeShooter
                // first.
                const string putOn =
                    "the RopeShooter's hand change was put onto the hand's body: its place there was blocked and the place check did not refuse it";
                if (stepOk)
                    Fail(putOn);
                else
                    failNote += "; " + putOn;
                return false;
            }
        }
    }

    /// <summary>Every weld since <see cref="AvatarPoseDriver.ResetWeldMax"/>, whoever made it (equip, rejoin, retry, a grip
    /// change, an owed turn): the hand moved at most 0.01 m and turned at most 1 degree in one write, which guards only
    /// against a revert (every path now rides its gap and turns the item, not the hand, so they read 0; the old rejoin
    /// moved the hand 0.41 m and turned it 79 degrees, #393), and the welds other than the equip's let the item slip
    /// against the hand at most 2 m/s, each read after the solver's first step on it (logged only with
    /// <paramref name="slip"/> false).</summary>
    void JudgeStepWelds(string step, AvatarPoseDriver driver, bool slip = true)
    {
        if (driver != null)
        {
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] {step} welds: the largest one-write move {driver.WeldMaxGap:0.000} m and turn {driver.WeldMaxTurn:0.0} deg, last raised by '{driver.WeldMaxCaller}'; the other welds' slip at most {driver.OtherWeldPeakSlip:0.00} m/s ('{driver.OtherWeldSlipCaller}')"
                )
            );
            if (driver.WeldMaxGap > EquipWeldGapMax || driver.WeldMaxTurn > EquipWeldTurnMax)
                Fail(
                    F(
                        $"a weld ('{driver.WeldMaxCaller}') moved the hand {driver.WeldMaxGap:0.000} m or turned it {driver.WeldMaxTurn:0.0} deg in one write (limits {EquipWeldGapMax} m, {EquipWeldTurnMax} deg)"
                    )
                );
            else if (slip && driver.OtherWeldPeakSlip > EquipWeldSlipMax)
                Fail(
                    F(
                        $"a weld ('{driver.OtherWeldSlipCaller}') let the item slip against the hand at {driver.OtherWeldPeakSlip:0.00} m/s (limit {EquipWeldSlipMax} m/s)"
                    )
                );
        }
    }

    /// <summary>
    /// <c>vr.393b-tracking-loss-weld</c>: the holding hand out of tracking. An Apple given to the right hand while it is
    /// untracked for 1 s, then the same Apple let go into the free carry (as vr.509 does) once the hand's tracking has
    /// gone, for 1 s. Our
    /// weld waits for a tracked hand (AvatarPoseDriver.WeldAllowed), so the game's two-hand weld holds the item meanwhile;
    /// once the hand is tracked again our single-hand weld must be back and no game joint left on either hand. With the
    /// swap latched before it was made, a declined swap was never tried again and both hands stayed on the game's
    /// joints for the hold (#393 review).
    /// </summary>
    IEnumerator TrackingLossWeldStep()
    {
        var c = Character.localCharacter;
        var apple = FindItem(SandboxActions.Items, ThrowItemName);
        var driver = AvatarPoseDriver.Of(c);
        if (apple == null || driver == null)
        {
            stepSkip = "no Apple item or no pose driver";
            yield break;
        }
        OnRestore(() => Script(false).Tracked = true);
        EmptyHotbar(c);
        yield return SlotSettled();
        Script(false).Tracked = false;
        if (!SandboxActions.GiveItem(apple, false))
        {
            SetupFailed(SandboxActions.LastMessage);
            yield break;
        }
        yield return WaitFor(() => Holding(apple), 5f);
        yield return Wait(TrackingLost);
        // The case: the game's weld holds the item while the hand is untracked, for ReconcileWeld to swap.
        if (!driver.GameWeldHolds())
        {
            SetupFailed("no game weld on the Apple given to the untracked hand");
            yield break;
        }
        Script(false).Tracked = true;
        yield return Wait(TrackingBack);
        JudgeWeldBack("an equip with the hand untracked", driver);
        if (!stepOk)
            yield break;

        // The free carry, then its way back with the hand untracked: the hand's tracking goes first, then the gate lets the
        // item go as vr.509 does. A 1.3 m reach freed nothing: the gate reads a hand past the arm's reach as shortfall
        // (vr.393b, b66 g41d).
        Script(false).Tracked = false;
        yield return WaitFor(() => !driver.Pose.HasRightHand, 1f);
        if (driver.Pose.HasRightHand)
        {
            SetupFailed("the right hand still tracked 1 s after its tracking went");
            yield break;
        }
        driver.LetGoForSelfTest();
        yield return new WaitForFixedUpdate();
        bool freed = driver.CarriedFree || driver.GameWeldHolds();
        yield return Wait(TrackingLost);
        if (!freed || !driver.GameWeldHolds())
        {
            SetupFailed(
                F(
                    $"no game weld after the hand-back from the free carry with the hand untracked (freed {freed})"
                )
            );
            yield break;
        }
        Script(false).Tracked = true;
        yield return Wait(TrackingBack);
        JudgeWeldBack("the hand-back from the free carry with the hand untracked", driver);
    }

    /// <summary>Seconds vr.393b keeps the hand untracked (past the 0.5 s equip settle the swap waits for), and lets it
    /// be tracked again before judging.</summary>
    const float TrackingLost = 1f;
    const float TrackingBack = 1.5f;

    void JudgeWeldBack(string what, AvatarPoseDriver driver)
    {
        bool ours = driver.OurWeldHolds;
        bool game = driver.GameWeldHolds();
        Plugin.Log.LogInfo(
            F(
                $"[selftest] vr.393b {what}: the game's weld while untracked; tracked again, ours {ours}, the game's {game}"
            )
        );
        if (!ours || game)
            Fail(
                F(
                    $"{what}: tracked again for {TrackingBack} s, our weld {ours} and the game's {game}: the hold stayed on the game's two-hand weld"
                )
            );
    }

    /// <summary>How long vr.393 waits for an owed turn once the hand is back off the wall, seconds.</summary>
    const float OwedTurnWait = 2f;

    /// <summary>
    /// vr.267: a held piton set from close to a wall. The hold lays the blade along the aim
    /// (<c>Interaction.AimHoldAlignment</c>) and its game-size collider reaches 0.66 m past the grip, so with the
    /// controller 0.3 m from the face the blade's place lies about 0.35 m inside the wall, which pushes the physical
    /// piton off it. The press must still go along the hold's blade (HandAim.HoldTarget), not the pushed one: the placed
    /// piton, or the refusal ring, within 0.1 m of the controller's aim ray carried to the blade, that is the held ray
    /// measured in the aim pose's frame with the blade pointing away from the wall.
    /// </summary>
    IEnumerator PitonCloseWallStep()
    {
        var c = Character.localCharacter;
        if (!AvatarConfig.Instance.AimHoldAlignment)
        {
            stepSkip = "Interaction.AimHoldAlignment off";
            yield break;
        }
        var spike = FindItemComponent<ClimbingSpikeComponent>();
        if (spike == null)
        {
            stepSkip = "no climbing spike item";
            yield break;
        }
        yield return ToWall();
        if (!wallReady)
            yield break;
        EmptyHotbar(c);
        // Its welds are judged at the end as vr.393's: this step's spike rejoins its hand once, which the old rejoin did
        // by moving the hand 0.05-0.06 m and turning it 21-29 degrees in one write (b66 g41d).
        var weldDriver = AvatarPoseDriver.Of(c);
        if (weldDriver != null)
            weldDriver.ResetWeldMax();
        var spikeItem = spike.GetComponent<Item>();
        yield return GiveAndHold(spikeItem);
        if (!stepOk)
            yield break;
        yield return WaitFor(() => c.data.sinceItemAttach > 0.6f, 1f);
        bool left = LocalHold.ItemInLeftHand;
        var rig = VRRig.Instance;
        var wallCollider = wallFace.collider;
        var toWall = -Flat(wallFace.normal);
        // Clear of the wall first: the hand at the chest, the blade up and back over the shoulder.
        SetHand(left, rig.Origin.InverseTransformPoint(rig.Head.position + Vector3.down * 0.3f));
        for (float until = Now + 0.6f; Now < until; )
        {
            AimHand(rig, left, rig.Head.position + (Vector3.up - toWall) * 10f);
            yield return null;
        }
        var aim = rig.Aim(left);
        var item = HeldItem();
        if (aim == null || item == null || !HeldRay(rig, left, out var clearFrom, out var clearDir))
        {
            Fail("no held piton or aim pose");
            yield break;
        }
        var inAim = Quaternion.Inverse(aim.rotation);
        var rayFrom = inAim * (clearFrom - aim.position);
        var rayDir = inAim * clearDir;
        float clearOff = Vector3.Angle(item.transform.forward, clearDir);
        // Then the controller 0.3 m from the face, aimed straight into it, long enough for the wall to push the piton.
        float gap = wallCollider.Raycast(new Ray(rig.Head.position, toWall), out var headHit, 3f)
            ? headHit.distance
            : 0.6f;
        var spot = rig.Head.position + toWall * Mathf.Max(gap - 0.3f, 0f) + Vector3.down * 0.15f;
        yield return MoveTo(left, () => spot, 0.3f);
        for (float until = Now + 0.6f; Now < until; )
        {
            AimHand(rig, left, spot + toWall * 10f);
            yield return null;
        }
        var hand = rig.Hand(left);
        float fromFace = wallCollider.Raycast(new Ray(hand.position, toWall), out var handHit, 3f)
            ? handHit.distance
            : -1f;
        float pushed = Vector3.Angle(item.transform.forward, aim.forward);
        var handlesBefore = new HashSet<int>();
        foreach (var h in FindObjectsByType<ClimbHandle>(FindObjectsSortMode.None))
            handlesBefore.Add(h.GetInstanceID());
        int denials = Affordance.Count;
        var from = aim.position + aim.rotation * rayFrom;
        var dir = (aim.rotation * rayDir).normalized;
        string press = SpikePressState(c, rig, left, spike, spot + toWall * 10f);
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        Transform placed = null;
        bool Done()
        {
            foreach (var h in FindObjectsByType<ClimbHandle>(FindObjectsSortMode.None))
            {
                if (handlesBefore.Contains(h.GetInstanceID()))
                    continue;
                var view = h.GetComponentInParent<PhotonView>();
                placed = view != null ? view.transform : h.transform;
                spawned.Add(placed.gameObject);
                return true;
            }
            return Affordance.Count != denials;
        }
        yield return WaitFor(Done, spikeItem.usingTimePrimary + 2f);
        Script(left).Trigger = 0f;
        Script(left).TriggerTouch = false;
        var setup = F(
            $"controller {fromFace:0.00} m from the face, the physical piton {pushed:0.0} deg off the aim there ({clearOff:0.0} deg off its ray clear of the wall), ray from {from} along {dir}; {press}"
        );
        Vector3 point;
        string what;
        if (placed != null)
        {
            point = placed.position;
            what = "placed piton";
        }
        else if (Affordance.Count != denials)
        {
            point = Affordance.LastPosition;
            what = F($"{Affordance.LastReason} ring");
        }
        else
        {
            Fail("the press neither placed the piton nor was refused: " + setup);
            yield return LetGoAll(c);
            yield break;
        }
        float off = Vector3.Cross(point - from, dir).magnitude;
        float ahead = Vector3.Dot(point - from, dir);
        var note = F($"{what} {off:0.00} m off the aim ray, {ahead:0.00} m along it; ") + setup;
        if (ahead < 0f || off > 0.1f)
            Fail("the piton did not go along the controller's aim: " + note);
        else
            Note(note);
        JudgeStepWelds("vr.267", weldDriver);
        yield return LetGoAll(c);
    }

    /// <summary>The ray interact.aim casts the held item's use along (<see cref="Interact.HandAim.TryHeld"/>: a
    /// piton's blade, a launcher's barrel, else the holding hand's aim pose); the hand's aim pose with nothing held.</summary>
    static bool HeldRay(VRRig rig, bool left, out Vector3 origin, out Vector3 dir)
    {
        if (Interact.HandAim.TryHeld(out origin, out var rotation))
        {
            dir = rotation * Vector3.forward;
            return true;
        }
        var aim = rig.Aim(left);
        origin = aim != null ? aim.position : default;
        dir = aim != null ? aim.forward : Vector3.forward;
        return aim != null;
    }

    /// <summary>Turns the holding hand so the held item's aim (<see cref="HeldRay"/>) looks at a world point. A piton's
    /// blade starts 0.3 m from the controller, so the start moves as the hand turns: call it every frame to settle.</summary>
    void AimHeldAt(VRRig rig, bool left, Vector3 world) => AimHeldAt(rig, left, world, Vector3.up);

    /// <summary>As above, the aim's roll from <paramref name="up"/> (straight up needs one that is not up). A barrel
    /// item turns by where its hold puts the barrel in the hand (<see cref="AvatarPoseDriver.BarrelInController"/>),
    /// not by the physics item: that lags the hand a frame or more, and turning by the lagging offset swung the barrel
    /// back and forth without settling (run 3: vr.44d's blade 38 deg off the face point it was aimed at; vr.251 and
    /// vr.168 pressed on a barrel that had swung off the wall since the aim check passed).</summary>
    void AimHeldAt(VRRig rig, bool left, Vector3 world, Vector3 up)
    {
        var hand = rig.Hand(left);
        if (hand == null || !Interact.HandAim.TryHeld(out var origin, out var rotation))
        {
            AimHand(rig, left, world);
            return;
        }
        var driver = AvatarPoseDriver.Of(Character.localCharacter);
        var offset =
            driver != null && driver.BarrelInController(left, out var held, out _)
                ? held
                : Quaternion.Inverse(hand.rotation) * rotation;
        var want = Quaternion.LookRotation(world - origin, up) * Quaternion.Inverse(offset);
        Script(left).Rotation = Quaternion.Inverse(rig.Origin.rotation) * want;
    }

    /// <summary>What decides a spike cast at a press (CharacterItems.UpdateClimbingSpikeUse, CharacterItems.cs:981-1027):
    /// the use input, the spike slots against the selected slot, climbing, the aim line's terrain hit against the
    /// start distance (RaycastClimbingSpikeStart, :1072-1076, along the held spike's blade under interact.aim), whether
    /// the aim starts inside terrain, and how far the ragdoll hand trails its controller.</summary>
    static string SpikePressState(
        Character c,
        VRRig rig,
        bool left,
        ClimbingSpikeComponent spike,
        Vector3 aimedAt
    )
    {
        var spikeSlots = new System.Text.StringBuilder();
        var slots = c.player != null ? c.player.itemSlots : null;
        for (int i = 0; slots != null && i < slots.Length; i++)
        {
            if (
                slots[i] != null
                && slots[i].prefab != null
                && slots[i].prefab.TryGetComponent<ClimbingSpikeComponent>(out _)
            )
                spikeSlots.Append(spikeSlots.Length > 0 ? "," : "").Append(i);
        }
        var selected = c.refs.items.currentSelectedSlot;
        string ray = "no aim";
        if (HeldRay(rig, left, out var from, out var dir))
        {
            ray = Physics.Raycast(
                from,
                dir,
                out var hit,
                10f,
                HelperFunctions.GetMask(HelperFunctions.LayerType.TerrainMap)
            )
                ? F(
                    $"meets {hit.collider.name} at {hit.distance:0.00} m (start reach {spike.climbingSpikeStartDistanceGrounded:0.00} m) at {hit.point}"
                )
                : "meets no terrain within 10 m";
            ray += F($", from {from}, {Vector3.Angle(dir, aimedAt - from):0} deg off {aimedAt}");
            // How far the spike's blade line is from the controller's aim pose: what the old controller aim missed by.
            if (rig.Aim(left) is { } pose)
                ray += F(
                    $", blade {Vector3.Angle(dir, pose.forward):0} deg and {Vector3.Distance(from, pose.position):0.00} m off the aim pose"
                );
            if (
                Physics.CheckSphere(
                    from,
                    0.01f,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                )
            )
                ray += ", inside terrain";
        }
        string trail =
            c.refs.ragdoll.partDict.TryGetValue(
                left ? BodypartType.Hand_L : BodypartType.Hand_R,
                out var hand
            ) && rig.Hand(left) is { } ctl
                ? F(
                    $", hand {Vector3.Distance(hand.transform.position, ctl.position):0.00} m from its controller"
                )
                : "";
        var held = c.data.currentItem;
        string sel = selected.IsSome ? F($"{selected.Value}") : "none";
        return F(
            $"use {c.input.usePrimaryIsPressed} (was pressed {c.input.usePrimaryWasPressed}), held {(held != null ? held.name : "nothing")}, spike slots [{spikeSlots}] selected {sel}, spikes {c.data.climbingSpikeCount}, climbing {c.data.isClimbingAnything}, casting {Interact.Tools.SpikeHammer.Casting}, out of range {Interact.Tools.SpikeCue.OutOfRange}; aim line {ray}{trail}"
        );
    }

    /// <summary>The body's centre height when <see cref="FlingRelease"/> let go.</summary>
    float flingReleaseY;

    /// <summary>
    /// A climb lunge's fling (<see cref="LungeIntent"/>): the hand goes straight up at <paramref name="speed"/>, lets go
    /// at or above the head, and keeps rising past the confirm delay, as a thrown arm does.
    /// </summary>
    IEnumerator FlingRelease(bool left, Vector3 from, float speed)
    {
        // A real fling lets go early: the grip opens as the hand passes the shoulder (or after 0.12 s at the latest),
        // so the rising grip barely pushes the body down, and the arm carries on up past the confirm delay.
        // Runs in ApplyHands (FlingStep) at the sampler's clock; see flingHand.
        flingFrom = from;
        flingSpeed = speed;
        flingStart = Time.unscaledTime;
        flingReleased = float.MaxValue;
        flingHand = left;
        float t;
        // The 1 s cap: if ApplyHands stops running (the hands handed back), the step must not hang.
        while ((t = Time.unscaledTime - flingStart) < flingReleased + 0.25f && t < 1f)
            yield return null;
        flingHand = null;
        if (flingReleased == float.MaxValue)
        {
            Script(left).Grip = 0f;
            Plugin.Log.LogInfo(
                F($"[selftest] fling never let go in {t:0.00} s: the hand script stopped running")
            );
        }
    }

    /// <summary>
    /// A running <see cref="FlingRelease"/> (#298), null while none runs (the value is its hand's <c>left</c>).
    /// <see cref="ApplyHands"/> moves that hand and opens its grip at the input sampler's own clock
    /// (<c>Time.unscaledTime</c>), so each pose matches the time <c>PhysicalInteraction</c> stamps it with, and the grip
    /// opens in the same frame as the pose it was decided on. Set by the coroutine and copied a frame later, a long
    /// frame read as a slow throw.
    /// </summary>
    bool? flingHand;

    /// <inheritdoc cref="flingHand"/>
    Vector3 flingFrom;

    /// <inheritdoc cref="flingHand"/>
    float flingSpeed;

    /// <inheritdoc cref="flingHand"/>
    float flingStart;

    /// <summary>The fling's time of its release (s after <see cref="flingStart"/>); float.MaxValue before it.</summary>
    float flingReleased;

    /// <summary>One frame of the running fling, called by <see cref="ApplyHands"/> before it emits the hands.</summary>
    void FlingStep(bool left)
    {
        float t = Time.unscaledTime - flingStart;
        SetHand(left, flingFrom + Vector3.up * (flingSpeed * t));
        if (flingReleased != float.MaxValue)
            return;
        bool atShoulder =
            VRInput.HeadPosition.y - Script(left).Position.y <= LungeIntent.ShoulderDrop - 0.05f;
        // At least 0.06 s of swing first, as a real fling has: a release one frame into the motion (run 59 started
        // the no-stamina fling at the shoulder) gives the hand tracker no speed to fit, so no lunge was seen.
        if ((atShoulder && t >= 0.06f) || t >= 0.12f)
        {
            Script(left).Grip = 0f;
            flingReleaseY = Character.localCharacter.Center.y;
            flingReleased = t;
        }
    }

    /// <summary>How far above the body centre a lunge's hold sits: about head height.</summary>
    const float LungeHoldUp = 0.5f;

    /// <summary>
    /// vr.46c (external review #16): a brisk reach never lunges. Climbing on one hand, that hand lets go at chest height
    /// moving up at the lunge speed and closes on the wall again 0.12 s later, as a hand-over-hand reach does: no climb
    /// jump, no refusal.
    /// </summary>
    IEnumerator ReachNoLungeStep()
    {
        var c = Character.localCharacter;
        var cfg = Interact.InteractConfig.Instance;
        if (!cfg.ArmLunge)
        {
            stepSkip = "Interaction.ArmLunge off";
            yield break;
        }
        yield return ToWall(headroom: LungeHeadroom);
        if (!wallReady)
            yield break;
        bool left = VRInput.LeftHanded;
        yield return GripWall(left);
        if (!stepOk)
        {
            yield return LetGoAll(c);
            yield break;
        }
        yield return MoveTrack(left, Script(left).Position + Vector3.down * 0.3f, 0.5f);
        yield return WaitFor(() => c.data.sinceClimbJump > 1.1f, 2f);
        UI.Affordances.Affordance.ResetGate();
        float jumpBefore = c.data.sinceClimbJump;
        float mark = CueMark();
        var from = Script(left).Position;
        float speed = Mathf.Max(1.2f * cfg.LungeSpeed, 3f);
        // Up through chest height, open, then close on the face again.
        float start = Now;
        while (Now - start < 0.2f)
        {
            float t = Now - start;
            SetHand(left, from + Vector3.up * (speed * t));
            if (t >= 0.08f)
                Script(left).Grip = 0f;
            yield return null;
        }
        Script(left).Grip = 1f;
        yield return Wait(0.5f);
        bool jumped = c.data.sinceClimbJump < jumpBefore;
        bool climbing = c.data.isClimbing;
        yield return ExpectNoCue(left, mark, 0f);
        var note = F(
            $"reach at {speed:0.0} m/s from chest height: climb jump {jumped}, still climbing {climbing}"
        );
        if (jumped)
            Fail("a brisk reach set off a climb lunge: " + note);
        else
            Note(note);
        yield return LetGoAll(c);
    }

    /// <summary>
    /// vr.258: the stick lunge. Climbing on one hand, the move stick pushed up and its click (sprint) held sets off
    /// the game's climb jump (CharacterClimbing.cs:124-130, <c>RPCA_ClimbJump</c> :248), as sprint and a direction do
    /// on a pad, in both <c>Locomotion.SprintMode</c>s: the click is held past the stick chord's window, so Hold reads
    /// it held and Toggle reads its press.
    /// </summary>
    IEnumerator StickLungeStep()
    {
        var c = Character.localCharacter;
        yield return ToWall(headroom: LungeHeadroom);
        if (!wallReady)
            yield break;
        bool left = VRInput.LeftHanded;
        bool move = !left;
        yield return GripWall(left);
        if (!stepOk)
        {
            yield return LetGoAll(c);
            yield break;
        }
        yield return WaitFor(() => c.data.sinceClimbJump > 1.1f, 2f);
        float jumpBefore = c.data.sinceClimbJump;
        Script(move).Stick = new Vector2(0f, 1f);
        yield return null;
        Script(move).StickClick = true;
        yield return WaitFor(() => c.data.sinceClimbJump < Mathf.Min(jumpBefore, 0.5f), 0.6f);
        bool jumped = c.data.sinceClimbJump < Mathf.Min(jumpBefore, 0.5f);
        Script(move).StickClick = false;
        Script(move).Stick = Vector2.zero;
        var note = F(
            $"stick up with sprint held ({(LocomotionConfig.SprintToggle ? "Toggle" : "Hold")}): climb jump {jumped}"
        );
        if (jumped)
            Note(note);
        else
            Fail("no climb jump: " + note);
        yield return LetGoAll(c);
    }

    /// <summary>
    /// vr.61b (external review #19): with <c>Interaction.RequireTwoHands</c> off, a two-handed tool held in one hand
    /// works as in the flat game: the use press reaches the game and no NeedsTwoHands refusal fires (vr.61 proves the
    /// refusal with the setting on).
    /// </summary>
    IEnumerator TwoHandsOptionalStep()
    {
        var c = Character.localCharacter;
        var entry = Interact.InteractConfig.Instance.RequireTwoHandsEntry;
        var hook = FindItem(SandboxActions.Items, "RescueHook");
        if (entry == null || hook == null)
        {
            stepSkip = "interact.physical not bound or no RescueHook";
            yield break;
        }
        bool was = entry.Value;
        OnRestore(() => entry.Value = was);
        entry.Value = false;
        yield return GiveAndHold(hook);
        if (!stepOk)
            yield break;
        bool left = LocalHold.ItemInLeftHand;
        Affordance.ResetGate();
        float mark = CueMark();
        bool reached = false;
        Script(left).Trigger = 1f;
        for (float end = Now + 0.4f; Now < end; )
        {
            reached |= c.input.usePrimaryIsPressed;
            yield return null;
        }
        Script(left).Trigger = 0f;
        yield return Wait(0.2f);
        entry.Value = was;
        // The game's own refusal may follow (a hook with nothing in range is OutOfReach, RescueHook.cs:108-116, run
        // 57): that is the press reaching the game. Only the two-hand refusal is wrong here.
        var h = CueLog.Capture.Hand(left);
        bool twoHandRefusal = h.Reason == DenyReason.NeedsTwoHands && h.ReasonAt >= mark;
        var note =
            $"{Name(HeldItem())} in one hand: use reached the game {reached}, last cue {h.Reason}";
        if (!reached)
            Fail("the use press of a two-handed tool held in one hand was blocked: " + note);
        else if (twoHandRefusal)
            Fail("NeedsTwoHands with Interaction.RequireTwoHands off: " + note);
        else
            Note(note);
    }

    /// <summary>
    /// vr.44e: the hand holding an item does not hang from a piton; the free hand does. Vanilla keeps the item while
    /// hanging (ClimbHandle.cs:54-67, CharacterClimbing.cs:660-667, no unequip). With an Apple in the right hand, that
    /// hand closing on the piton keeps the Apple, does not hang and gets HandsFull; the empty left hand then hangs,
    /// and the Apple stays in the right hand.
    /// </summary>
    IEnumerator ItemHandNoHangStep()
    {
        var c = Character.localCharacter;
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        if (apple == null || !ClimbHands.HandleHands)
        {
            stepSkip = apple == null ? "no Apple item" : "Interaction.PitonGripHang off";
            yield break;
        }
        yield return PlacePiton();
        if (testHandle == null)
        {
            yield return LetGoAll(c);
            yield break;
        }
        var handle = testHandle;
        const bool itemHand = false;
        if (!SandboxActions.GiveItem(apple, itemHand))
        {
            SetupFailed(SandboxActions.LastMessage);
            yield return LetGoAll(c);
            yield break;
        }
        yield return Until(() => Holding(apple), 5f, "given Apple not in hand");
        if (!stepOk)
        {
            yield return LetGoAll(c);
            yield break;
        }
        spawned.Add(HeldItem().gameObject);
        yield return null;
        Affordance.ResetGate();
        float mark = CueMark();
        yield return MoveTo(itemHand, () => handle.transform.position, 0.5f);
        yield return GripTo(itemHand, 1f, 0.1f);
        string gripNote = PeakXR.Interact.PhysicalInteraction.LastGripNote;
        yield return ExpectCue(itemHand, DenyReason.HandsFull, mark, 1f);
        string cue = $"{cueNote}; {gripNote}";
        if (!stepOk)
            Note("item hand grip: " + gripNote);
        yield return Wait(0.4f);
        bool hungByItemHand = c.data.currentClimbHandle != null;
        bool keptAfterItemHand = Holding(apple);
        // The item hand keeps its grip closed on the Apple and moves off the piton: opening it would drop the Apple
        // with Interaction.ReleaseToDrop on (run 61: "drop release: Apple" right there, before the hang).
        HeadFrame(out var head, out var forward, out var right);
        yield return MoveTrack(
            itemHand,
            head + right * 0.25f + Vector3.down * 0.35f + forward * 0.2f,
            0.3f
        );
        yield return MoveTo(!itemHand, () => handle.transform.position, 0.5f);
        yield return GripTo(!itemHand, 1f, 0.1f);
        yield return WaitFor(() => c.data.currentClimbHandle == handle, 2f);
        bool hungByFreeHand = c.data.currentClimbHandle == handle;
        bool keptWhileHanging = Holding(apple);
        var note =
            $"item hand on the piton: hung {hungByItemHand}, kept the Apple {keptAfterItemHand} ({cue}); "
            + $"free hand: hung {hungByFreeHand}, Apple still held {keptWhileHanging}";
        if (hungByItemHand || !keptAfterItemHand)
            Fail("the hand holding an item hung from the piton: " + note);
        else if (!hungByFreeHand)
            Fail("the free hand did not hang: " + note);
        else if (!keptWhileHanging)
            Fail("hanging with the free hand lost the held item: " + note);
        else
            Note(note);
        yield return LetGoAll(c);
    }

    /// <summary>Both hands' last cue records relative to <paramref name="since"/> (seconds after it; negative is
    /// before): which reason or notice fired and which ring was last captured, to tell a replaced cue from an undrawn
    /// one.</summary>
    static string CueState(float since)
    {
        string One(bool isLeft)
        {
            var h = UI.Affordances.CueLog.Capture.Hand(isLeft);
            return F(
                $"{(isLeft ? "L" : "R")} {(h.Notice ? "notice " : "")}{h.Reason} at {h.ReasonAt - since:+0.00;-0.00}, ring {h.RingReason} {h.RingDegrees:0.0} deg at {h.RingAt - since:+0.00;-0.00}"
            );
        }
        return One(true) + "; " + One(false);
    }

    IEnumerator Feel(bool left, CueFeel feel, float since, float within)
    {
        cueNote = null;
        yield return ExpectFeel(left, feel, since, within);
    }

    /// <summary>No <paramref name="feel"/> reached that hand since <paramref name="since"/>: none was recorded at all
    /// (a recorded but undelivered pulse still counts as a cue that played).</summary>
    static bool NoClimbFeel(bool left, CueFeel feel, float since, out string why) =>
        !CueLog.Capture.Felt(left, feel, since, out why)
        && why.StartsWith("no ", StringComparison.Ordinal);

    /// <summary>
    /// vr.46b: a lunge thrown while the game's climb jump cools down (<c>sinceClimbJump</c> at most 1 s,
    /// CharacterClimbing.cs:128) gets the TooSoon buzz (no ring) at the throwing hand, and no jump happens
    /// (<c>RPCA_ClimbJump</c> would reset the clock, :247-257).
    /// </summary>
    IEnumerator LungeTooSoonStep()
    {
        var c = Character.localCharacter;
        var cfg = Interact.InteractConfig.Instance;
        if (!cfg.ArmLunge)
        {
            stepSkip = "Interaction.ArmLunge off";
            yield break;
        }
        yield return ToWall(headroom: LungeHeadroom);
        if (!wallReady)
            yield break;
        bool left = VRInput.LeftHanded;
        yield return GripWall(left, LungeHoldUp);
        if (!stepOk)
        {
            yield return LetGoAll(c);
            yield break;
        }
        yield return PullDown(left, 0.3f, 0.5f);
        UI.Affordances.Affordance.ResetGate();
        // As if a jump had just happened: the game's clock counts on from here.
        c.data.sinceClimbJump = 0.2f;
        float poked = Time.time;
        float speed = Mathf.Max(2f * cfg.LungeSpeed, 4f);
        var from = Script(left).Position;
        float mark = CueMark();
        yield return FlingRelease(left, from, speed);
        yield return ExpectBuzz(left, DenyReason.TooSoon, mark, 1f);
        bool noJump = c.data.sinceClimbJump >= 0.2f + (Time.time - poked) - 0.1f;
        var note = F(
            $"fling 0.2 s after a jump: {cueNote}; no jump {noJump} (since jump {c.data.sinceClimbJump:0.00} s)"
        );
        if (!noJump)
            Fail("the game took a climb jump inside its cooldown: " + note);
        else
            Note(note);
        yield return LetGoAll(c);
    }

    /// <summary>
    /// vr.47: a grip that closes just short of a climbable wall gets OutOfReach (<see cref="HoldVerdict.Approach"/>),
    /// never silence. The player stands at the test wall and the hand reaches toward it, stopping 0.05 m past
    /// the grab reach (<c>ClimbGrabRadius</c> plus the full <c>ClimbReachAssist</c>); the grip gets the OutOfReach cue
    /// on that hand and does not climb.
    /// </summary>
    IEnumerator ClimbDenyReachStep()
    {
        var c = Character.localCharacter;
        var cfg = Interact.InteractConfig.Instance;
        if (!cfg.PhysicalClimb)
        {
            stepSkip = "Interaction.GrabToClimb off";
            yield break;
        }
        // Stood back so the hand stops about an arm's length (0.45-0.5 m) from the eye. Closer, the hand ended at the
        // mouth (run 5: 0.27 m), where a closed fist is the talk gesture (VoiceRuntime: MicAlwaysOn), and the probe's
        // eye-to-hand cast (PhysicalInteraction.CastHold) had no reach allowance, so the face at 0.45 m sat 0.05 m
        // inside its 0.5 m and any head drift took it out (runs 1 and 5: probe None, hit False).
        yield return ToWall(back: 0.5f);
        if (!wallReady)
            yield break;
        var rig = VRRig.Instance;
        bool left = VRInput.LeftHanded;
        // Along the reach from the eye to the face, the hand stops 0.05 m past the farthest grab reach (ClimbReach).
        // The grip closes while the hand is still 0.05-0.06 m back (the loop below, plus a frame of lag), so the face
        // is 0.40-0.41 m past it at the press: past any grab reach (radius + allowance, at most 0.3 m) and inside the
        // probe's band (that reach + TraversalRefusal.ReachProbe) even with no allowance (0.5 m). The old 0.15 m put
        // the face 0.50 m out at the press, right at the band's end with the allowance near 0, so about 1 cm of head
        // position decided pass or fail (baseline run: probe None, hit False, eye-hand 0.38 m).
        // Re-read from the live eye every frame, so the probe's cast runs along the same line as the scripted reach.
        float gap = cfg.ClimbRadius + cfg.ClimbReachAssist + 0.05f;
        Vector3 Dir() => (wallFace.point - EyeNow()).normalized;
        Vector3 ReachPoint(float back) => wallFace.point - Dir() * (gap + back);
        UI.Affordances.Affordance.ResetGate();
        // A reach for the wall: the hand still moving toward it (0.4 m/s over the last 0.12 m) as the grip closes, the
        // way a player reaches for a hold that turns out too far (TraversalRefusal.ReachAttempt).
        yield return MoveTo(left, () => ReachPoint(0.12f), 0.5f);
        if (OverReach(left) is { } far)
        {
            SetupFailed("the stance left the wall beyond a full arm's reach: " + far);
            yield return LetGoAll(c);
            yield break;
        }
        float mark = CueMark();
        for (float start = Now, t = 0f; t < 0.3f; t = Now - start)
        {
            SetHand(left, rig.Origin.InverseTransformPoint(ReachPoint(0.12f * (1f - t / 0.3f))));
            if (t >= 0.18f)
                Script(left).Grip = 1f;
            yield return null;
        }
        SetHand(left, rig.Origin.InverseTransformPoint(ReachPoint(0f)));
        Script(left).Grip = 1f;
        yield return ExpectCue(left, DenyReason.OutOfReach, mark, false, 1f);
        bool climbed = c.data.isClimbing;
        var note = F(
            $"hand {gap:0.00} m short of the face ({Vector3.Distance(rig.Hand(left).position, wallFace.point):0.00} m measured): {cueNote}; climbing {climbed}; {PeakXR.Interact.PhysicalInteraction.LastGripNote}"
        );
        if (climbed)
            Fail("a grip short of the wall climbed: " + note);
        else
            Note(note);
        yield return LetGoAll(c);
    }

    /// <summary>
    /// vr.47b: with an Apple in the right hand, the free left hand grips a second Apple on the ground. The game pockets
    /// an item picked up while another is held (Item.Interact, Item.cs:578-591): the second one leaves the world with
    /// no PeakXR cue at the left hand (the game's own pickup shows it), and the first stays in the right hand.
    /// </summary>
    IEnumerator FreeHandPocketStep()
    {
        var rig = VRRig.Instance;
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        if (apple == null)
        {
            Fail("no Apple item");
            yield break;
        }
        if (!SandboxActions.GiveItem(apple, false))
        {
            SetupFailed(SandboxActions.LastMessage);
            yield break;
        }
        yield return Until(() => Holding(apple), 5f, "given Apple not in hand");
        if (!stepOk)
            yield break;
        yield return null;
        var held = HeldItem();
        spawned.Add(held.gameObject);
        var spot = GroundAhead(PropSetOut);
        if (!SandboxActions.SpawnItemAt(apple, spot))
        {
            Fail(SandboxActions.LastMessage);
            yield break;
        }
        var go = SandboxActions.LastSpawned;
        spawned.Add(go);
        var second = go != null ? go.GetComponent<Item>() : null;
        yield return Wait(0.4f);
        if (second == null)
        {
            Fail("spawned Apple has no Item");
            yield break;
        }
        // Run 48: the dropped Apple rolled 0.98 m out, past a stooped reach.
        yield return RestWithinReach(second, spot);
        bool InWorld() => second != null && second.gameObject.activeInHierarchy;
        var last = second.Center();
        UI.Affordances.Affordance.ResetGate();
        LookAtHand(true);
        float mark = CueMark();
        // The player stoops for it: a standing head put this hand 1.36 m from the eye in run 43.
        yield return ReachDown(
            true,
            () =>
            {
                if (InWorld())
                    last = second.Center();
                return last;
            },
            0.6f
        );
        if (OverReach(true) is { } far)
        {
            Fail(far);
            yield break;
        }
        yield return GripTo(true, 1f, 0.1f);
        yield return WaitFor(() => !InWorld(), 2f);
        bool pocketed = !InWorld();
        // No pickup: say so (run 50 read the missing pickup as a missing pocket cue).
        if (!pocketed)
        {
            Fail(
                F(
                    $"the free hand did not pick up the second Apple (hand {Vector3.Distance(rig.Hand(true).position, last):0.00} m from it, stooped {headDrop:0.00} m), so nothing was pocketed; {PeakXR.Interact.PhysicalInteraction.LastGripNote}"
                )
            );
            yield break;
        }
        yield return ExpectNoCue(true, mark, 0.5f);
        bool kept = HeldItem() == held && !LocalHold.ItemInLeftHand;
        var note =
            $"second Apple pocketed {pocketed}, no cue; first still in the right hand {kept}; {PeakXR.Interact.PhysicalInteraction.LastGripNote}";
        if (!pocketed)
            Fail("the free hand did not take the second Apple: " + note);
        else if (!kept)
            Fail("the held Apple changed hands: " + note);
        else
            Note(note);
    }

    /// <summary>
    /// vr.48: a 40 degree slab at chest height (steeper than ground, flatter than the game's 50 degree minimum,
    /// <c>AcceptableGrabAngle</c>, CharacterClimbing.cs:526-547) and then a ceiling tilted 5 degrees (past its 170
    /// degree maximum). An open hand on the slope draws no chalk ring; a grip on each gets the TooFlat and then the
    /// Overhang cue, and no climb.
    /// </summary>
    IEnumerator ClimbDenySteepStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (!Interact.InteractConfig.Instance.PhysicalClimb)
        {
            stepSkip = "Interaction.GrabToClimb off";
            yield break;
        }
        bool left = VRInput.LeftHanded;
        var forward = Flat(rig.Head.forward);
        var eye = rig.Head.position;
        var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
        slab.name = "PeakXR_TestSlab";
        slab.layer = LayerMask.NameToLayer("Map");
        OnRestore(() =>
        {
            if (slab != null)
                UnityEngine.Object.Destroy(slab);
        });

        var slope =
            Vector3.up * Mathf.Cos(40f * Mathf.Deg2Rad) - forward * Mathf.Sin(40f * Mathf.Deg2Rad);
        var onSlope = eye + forward * 0.6f + Vector3.down * 0.4f;
        PlaceSlab(slab, onSlope, slope);
        UI.Affordances.Affordance.ResetGate();
        yield return MoveTo(left, () => onSlope + slope * 0.03f, 0.5f);
        yield return Wait(0.3f);
        bool ringOnSlope = ClimbHover.Drawn(left);
        // The clock starts at the grip: run 35's refusal came 0.96 s after a mark taken before the 0.8 s approach,
        // too late for its ring to show inside the 1 s window.
        LookAtHand(left);
        float mark = CueMark();
        yield return GripTo(left, 1f, 0.1f);
        yield return ExpectCue(left, DenyReason.TooFlat, mark, false, 1f);
        // Run 33 had the reason but no ring: name the refusal that held the ring last, in case another replaced it.
        string slopeCue =
            cueNote
            ?? F(
                $"last refusal {UI.Affordances.Affordance.LastReason} ({(UI.Affordances.Affordance.LastLeft ? "left" : "right")}), {UI.Affordances.Affordance.Count} accepted in the whole run; {CueState(mark)}; {PeakXR.Interact.PhysicalInteraction.LastGripNote}"
            );
        bool climbedSlope = c.data.isClimbing;
        yield return GripTo(left, 0f, 0.1f);
        yield return Wait(0.5f);

        var ceiling =
            -Vector3.up * Mathf.Cos(5f * Mathf.Deg2Rad) - forward * Mathf.Sin(5f * Mathf.Deg2Rad);
        var under = eye + forward * 0.35f + Vector3.up * 0.25f;
        PlaceSlab(slab, under, ceiling);
        UI.Affordances.Affordance.ResetGate();
        mark = CueMark();
        yield return MoveTo(left, () => under + ceiling * 0.03f, 0.5f);
        yield return GripTo(left, 1f, 0.1f);
        yield return ExpectCue(left, DenyReason.Overhang, mark, false, 1f);
        bool climbedCeiling = c.data.isClimbing;
        var note =
            $"slope: ring {ringOnSlope}, {slopeCue}, climbing {climbedSlope}; ceiling: {cueNote}, climbing {climbedCeiling}";
        if (ringOnSlope)
            Fail("the chalk ring marked a slope the game refuses: " + note);
        else if (climbedSlope || climbedCeiling)
            Fail("a refused surface was climbed: " + note);
        else
            Note(note);
        yield return LetGoAll(c);
    }

    /// <summary>A 0.8 m square, 0.2 m thick slab on the Map layer whose face at <paramref name="point"/> looks along
    /// <paramref name="normal"/>.</summary>
    static void PlaceSlab(GameObject slab, Vector3 point, Vector3 normal)
    {
        slab.transform.SetPositionAndRotation(
            point - normal * 0.1f,
            Quaternion.FromToRotation(Vector3.up, normal)
        );
        slab.transform.localScale = new Vector3(0.8f, 0.2f, 0.8f);
        Physics.SyncTransforms();
    }

    /// <summary>
    /// vr.49: carried by a condor (<c>CharacterData.carrierCondor</c>, set by <c>Condor.Carry</c>, Condor.cs:292-300) the
    /// game refuses every wall grab (CharacterClimbing.cs:577). A stand-in condor (inactive, so none of its own code
    /// runs) is poked in; a grip on the wall gets the Carried buzz (no ring) and no climb.
    /// </summary>
    IEnumerator CondorStep()
    {
        var c = Character.localCharacter;
        yield return ToWall();
        if (!wallReady)
            yield break;
        var fake = new GameObject("PeakXR_TestCondor");
        fake.SetActive(false);
        var condor = fake.AddComponent<Condor>();
        c.data.carrierCondor = condor;
        OnRestore(() =>
        {
            if (c != null && c.data.carrierCondor == condor)
                c.data.carrierCondor = null;
            UnityEngine.Object.Destroy(fake);
        });
        bool left = VRInput.LeftHanded;
        UI.Affordances.Affordance.ResetGate();
        float mark = CueMark();
        var hold = WallHold;
        yield return MoveTo(left, () => hold, 0.5f);
        if (OverReach(left) is { } far)
        {
            Fail(far);
            yield break;
        }
        yield return GripTo(left, 1f, 0.1f);
        yield return ExpectBuzz(left, DenyReason.Carried, mark, 1f);
        bool climbed = c.data.isClimbing;
        c.data.carrierCondor = null;
        var note =
            $"carried: {cueNote}; climbing {climbed}; shortcut: a stand-in Condor in carrierCondor (a real carry, Condor.cs:292-300, needs a scene condor with its nest)";
        if (climbed)
            Fail("climbed while carried: " + note);
        else
            Note(note);
        yield return LetGoAll(c);
    }

    /// <summary>
    /// vr.50: an open hand at the wall draws the chalk ring (<see cref="ClimbHover"/>) and one contact tick, with no
    /// refusal; closing it climbs, and the ring goes. Opening it again after 0.5 s, with the hand still on the rock,
    /// ticks nothing: letting go of a hold is not meeting one.
    /// </summary>
    IEnumerator ClimbHoverStep()
    {
        var c = Character.localCharacter;
        if (!Interact.InteractConfig.Instance.ClimbHoverRing)
        {
            stepSkip = "Interaction.ClimbHoverRing off";
            yield break;
        }
        yield return ToWall();
        if (!wallReady)
            yield break;
        bool left = VRInput.LeftHanded;
        var hold = WallHold;
        // The rest pose can already touch a wall this close: start 0.35 m off it, past the retouch time, so the
        // first touch is the one measured.
        var off = hold + wallFace.normal * 0.35f;
        yield return MoveTo(left, () => off, 0.3f);
        yield return Wait(0.5f);
        bool drawnBefore = ClimbHover.Drawn(left);
        float mark = CueMark();
        yield return MoveTo(left, () => hold, 0.5f);
        yield return WaitFor(() => ClimbHover.Drawn(left), 1f);
        bool drawn = ClimbHover.Drawn(left);
        // The ring is the game's own reticle sprite while a HUD exists (ClimbHover.GameLook).
        var gui = GUIManager.instance;
        var reticle =
            gui != null && gui.reticleDefaultImage != null && gui.reticleDefaultImage.sprite != null
                ? gui.reticleDefaultImage.sprite.texture
                : null;
        var ringTexture = ClimbHover.GameTexture(left);
        bool gameLook = reticle != null && ringTexture == reticle;
        // Height of the ring over the wall's plane: lifted clear of rough rock (ClimbHover.Lift).
        float lift = Vector3.Dot(ClimbHover.Position(left) - wallFace.point, wallFace.normal);
        yield return Feel(left, CueFeel.Contact, mark, 0.5f);
        string contact =
            $"{cueNote} (ring off the wall {drawnBefore}, lifted {lift * 100f:0.0} cm, texture {(ringTexture != null ? ringTexture.name : "none")} vs reticle {(reticle != null ? reticle.name : "none")})";
        yield return ExpectNoCue(left, mark, 0f);
        yield return GripTo(left, 1f, 0.1f);
        yield return WaitFor(() => c.data.isClimbing, 2f);
        bool climbed = c.data.isClimbing;
        bool gone = !ClimbHover.Drawn(left);
        yield return Wait(0.5f);
        float released = CueMark();
        yield return GripTo(left, 0f, 0.1f);
        // Past the regrip grace (0.25 s) and the game's 0.2 s before the ring can show again (CanClimb,
        // CharacterClimbing.cs:595-599): the old release tick came about 0.45 s after the release.
        yield return Wait(1f);
        bool releaseQuiet = NoClimbFeel(left, CueFeel.Contact, released, out string releaseWhy);
        var note =
            $"ring drawn {drawn}, {contact}; climbing on grip {climbed}, ring gone {gone}; release: {releaseWhy}";
        if (!drawn)
            Fail("no chalk ring under the open hand: " + note);
        else if (lift < ClimbHover.Lift - 0.005f)
            Fail("the chalk ring sits too close to the rock: " + note);
        else if (!gameLook)
            Fail("the climb ring is not drawn with the game reticle sprite: " + note);
        else if (!climbed)
            Fail($"grip did not climb: {note}; {PeakXR.Interact.PhysicalInteraction.LastGripNote}");
        else if (!gone)
            Fail("the ring stayed on the gripping hand: " + note);
        else if (!releaseQuiet)
            Fail("letting go of the rock ticked as if meeting it: " + note);
        else
            Note(note);
        yield return LetGoAll(c);
    }

    /// <summary>
    /// vr.449 (issue #78): with empty hands, the dominant hand open at the wall shows the climb ring; pulling its
    /// trigger climbs nothing (decision #31), and instead of silence the hold gets the light "Climb / [Grip]" coaching
    /// plate (Coach: one tick, no bell).
    /// </summary>
    IEnumerator TriggerAtRingStep()
    {
        var c = Character.localCharacter;
        if (!Interact.InteractConfig.Instance.ClimbHoverRing)
        {
            stepSkip = "Interaction.ClimbHoverRing off";
            yield break;
        }
        yield return DropHeld();
        if (c.data.currentItem != null)
        {
            Fail("leftover: an item stayed in hand after the drop");
            yield break;
        }
        yield return ToWall();
        if (!wallReady)
            yield break;
        bool left = VRInput.LeftHanded;
        var hold = WallHold;
        var off = hold + wallFace.normal * 0.35f;
        yield return MoveTo(left, () => off, 0.3f);
        yield return Wait(0.5f);
        yield return MoveTo(left, () => hold, 0.5f);
        yield return WaitFor(() => ClimbHover.Shown(left), 1f);
        if (!ClimbHover.Shown(left))
        {
            Fail("no climb ring under the open hand, so the step proves nothing");
            yield break;
        }
        Affordance.ResetGate();
        float mark = CueMark();
        bool climbed = false;
        Script(left).Trigger = 1f;
        for (float until = Now + 0.4f; Now < until; )
        {
            climbed |= c.data.isClimbing;
            yield return null;
        }
        Script(left).Trigger = 0f;
        if (climbed)
        {
            Fail("the empty trigger at the ring started a climb");
            yield return LetGoAll(c);
            yield break;
        }
        yield return ExpectCue(left, DenyReason.Coach, mark, within: 0.5f);
        var slot = left ? HintSlot.CoachLeft : HintSlot.CoachRight;
        if (stepOk)
            yield return PlateReads(slot, HintText.ClimbWithGrip);
        if (stepOk && HintPlates.TryView(slot, out var plate))
        {
            float gap = Vector3.Distance(plate.Anchor, hold);
            if (gap > 0.1f)
                Fail(F($"the plate is about a spot {gap:0.00} m from the hold"));
        }
        if (stepOk)
            Note("no climb; " + cueNote);
        yield return LetGoAll(c);
    }

    /// <summary>
    /// vr.51: jump and grab. The player is dropped from 2.5 m above the ground in front of the wall; the hand catches
    /// the face while airborne, and the grip climb starts mid-fall (forced attempt, CharacterClimbing.cs:582).
    /// </summary>
    IEnumerator AirGripStep()
    {
        var c = Character.localCharacter;
        yield return ToWall(headroom: LungeHeadroom);
        if (!wallReady)
            yield break;
        bool left = VRInput.LeftHanded;
        SandboxActions.Warp(c, wallStand + Vector3.up * 2.5f);
        yield return WaitFor(() => !c.warping, 2f);
        var hold = WallHold;
        yield return MoveTo(
            left,
            () =>
                hold = WallInFront(c, wallBase, 0.3f, out var face)
                    ? face.point + face.normal * 0.04f
                    : hold,
            0.12f
        );
        bool airborne = !c.data.isGrounded;
        float mark = CueMark();
        yield return GripTo(left, 1f, 0.05f);
        yield return WaitFor(() => c.data.isClimbing, 1.5f);
        bool climbed = c.data.isClimbing;
        yield return ExpectNoCue(left, mark, 0f);
        var note =
            $"airborne at the grip {airborne}, climbing {climbed}; {PeakXR.Interact.PhysicalInteraction.LastGripNote}";
        if (!airborne)
            SetupFailed("landed before the grip: " + note);
        else if (!climbed)
            Fail("the air grip did not catch the wall: " + note);
        else
            Note(note);
        yield return LetGoAll(c);
    }

    /// <summary>
    /// vr.52: climbing with both stamina bars empty, an upward arm pull is dropped by the game
    /// (CharacterClimbing.cs:312-325): the body does not rise, and the pulling hand gets the NoStamina buzz, no ring
    /// (the game's bar shows the rest).
    /// </summary>
    IEnumerator ClimbEmptyStep()
    {
        var c = Character.localCharacter;
        yield return ToWall();
        if (!wallReady)
            yield break;
        bool left = VRInput.LeftHanded;
        yield return GripWall(left);
        if (!stepOk)
        {
            yield return LetGoAll(c);
            yield break;
        }
        if (!StartEmpty())
        {
            SetupFailed(SandboxActions.LastMessage);
            yield return LetGoAll(c);
            yield break;
        }
        yield return WaitFor(() => c.data.outOfStaminaFor > 0.2f, 3f);
        UI.Affordances.Affordance.ResetGate();
        float mark = CueMark();
        float y0 = c.Center.y;
        yield return PullDown(left, 0.4f, 0.6f);
        yield return ExpectBuzz(left, DenyReason.NoStamina, mark, 1f);
        float rise = c.Center.y - y0;
        var note = F(
            $"out of stamina {c.data.outOfStaminaFor:0.0} s: rose {rise:0.00} m for a 0.40 m pull; {cueNote}"
        );
        if (rise >= 0.1f)
            Fail("climbed without stamina: " + note);
        else
            Note(note);
        yield return LetGoAll(c);
    }

    /// <summary>
    /// vr.53: the game ends a climb the hand still grips (<c>StopAnyClimbing</c>, CharacterClimbing.cs:617-639, as an
    /// overhang, a frog or a ragdoll would): the hand gets the SLIP ("lost hold"), never a grab's feel.
    /// </summary>
    IEnumerator ForcedDetachStep()
    {
        var c = Character.localCharacter;
        yield return ToWall();
        if (!wallReady)
            yield break;
        bool left = VRInput.LeftHanded;
        yield return GripWall(left);
        if (!stepOk)
        {
            yield return LetGoAll(c);
            yield break;
        }
        yield return Wait(0.3f);
        float mark = CueMark();
        c.refs.climbing.StopAnyClimbing();
        yield return Feel(left, CueFeel.Slip, mark, 1f);
        Note($"torn off while gripping: {cueNote}");
        yield return LetGoAll(c);
    }

    /// <summary>Hangs the <paramref name="left"/> hand on <see cref="testHandle"/>; fails the step otherwise.</summary>
    IEnumerator HangOnHandle(bool left)
    {
        var c = Character.localCharacter;
        var handle = testHandle;
        yield return Wait(0.5f);
        yield return MoveTo(left, () => handle.transform.position, 0.5f);
        if (OverReach(left) is { } far)
        {
            Fail(far);
            yield break;
        }
        yield return GripTo(left, 1f, 0.1f);
        yield return Until(
            () => c.data.currentClimbHandle == handle,
            2f,
            "grip on the piton handle did not hang"
        );
    }

    /// <summary>
    /// vr.44b: hanging from a piton rests the climber (stamina regenerates there, Character.cs:1320-1323); from 95%,
    /// the gripping hand feels one tick as the bar fills, not a buzz the whole rest.
    /// </summary>
    IEnumerator HandleRestStep()
    {
        var c = Character.localCharacter;
        if (!ClimbHands.HandleHands)
        {
            stepSkip = "Interaction.PitonGripHang off";
            yield break;
        }
        yield return PlacePiton();
        if (testHandle == null)
        {
            yield return LetGoAll(c);
            yield break;
        }
        bool left = VRInput.LeftHanded;
        yield return HangOnHandle(left);
        if (!stepOk)
        {
            yield return LetGoAll(c);
            yield break;
        }
        if (!SandboxActions.SetStamina(0.95f, 0f))
        {
            SetupFailed(SandboxActions.LastMessage);
            yield return LetGoAll(c);
            yield break;
        }
        OnRestore(() => SandboxActions.SetGodMode(true));
        var piton = testHandle.GetComponent<ShittyPiton>();
        float mark = CueMark();
        yield return Feel(left, CueFeel.Contact, mark, 3f);
        if (!stepOk && piton != null && piton.crack != null && piton.crack.activeSelf)
            stepSkip =
                "the piton began to crack before the rest was felt (vr.56 covers the warning)";
        else if (stepOk)
        {
            string full = cueNote;
            // One tick per rest: none more while the bar stays full. The tick that matched carries this frame's
            // time, which Felt counts (CueCapture.cs:209), so the mark starts on the next frame.
            yield return null;
            float after = CueMark();
            yield return Wait(1f);
            if (!NoClimbFeel(left, CueFeel.Contact, after, out string why))
                Fail($"the full bar ticked again while resting: {why}");
            else
                Note($"rested to {c.GetTotalStamina():0.00} stamina: {full}");
        }
        yield return LetGoAll(c);
    }

    /// <summary>
    /// vr.55: a piton someone else hangs from (<c>ClimbHandle.hanger</c>, ClimbHandle.cs:7, :99-102; poked with an
    /// inactive stand-in character) refuses the grab: the grip gets the Occupied buzz (no ring, no tint), and
    /// neither hangs nor climbs the wall behind it.
    /// </summary>
    IEnumerator HandleOccupiedStep()
    {
        var c = Character.localCharacter;
        yield return PlacePiton();
        if (testHandle == null)
        {
            yield return LetGoAll(c);
            yield break;
        }
        var handle = testHandle;
        var fake = new GameObject("PeakXR_TestHanger");
        fake.SetActive(false);
        var other = fake.AddComponent<Character>();
        handle.hanger = other;
        OnRestore(() =>
        {
            if (handle != null && handle.hanger == other)
                handle.hanger = null;
            UnityEngine.Object.Destroy(fake);
        });
        bool left = VRInput.LeftHanded;
        yield return Wait(0.5f);
        UI.Affordances.Affordance.ResetGate();
        float mark = CueMark();
        yield return MoveTo(left, () => handle.transform.position, 0.5f);
        if (OverReach(left) is { } far)
        {
            Fail(far);
            yield break;
        }
        yield return GripTo(left, 1f, 0.1f);
        yield return ExpectBuzz(left, DenyReason.Occupied, mark, 1f);
        yield return Wait(0.3f);
        bool hung = c.data.currentClimbHandle != null;
        bool climbed = c.data.isClimbing;
        handle.hanger = null;
        var note = $"taken handle: {cueNote}; hanging {hung}, climbing {climbed}";
        if (hung || climbed)
            Fail("a taken handle was used: " + note);
        else
            Note(note);
        yield return LetGoAll(c);
    }

    /// <summary>
    /// vr.56: a hammered piton gives way (<c>ShittyPiton</c>, ShittyPiton.cs:42-124: cracks every 1.5 s after 1-5 s of
    /// hanging, 4 cracks break it). The gripping hand feels the ALARM once it cracks, and the SLIP when it breaks.
    /// </summary>
    IEnumerator FragilePitonStep()
    {
        var c = Character.localCharacter;
        if (!ClimbHands.HandleHands)
        {
            stepSkip = "Interaction.PitonGripHang off";
            yield break;
        }
        yield return PlacePiton();
        if (testHandle == null)
        {
            yield return LetGoAll(c);
            yield break;
        }
        var piton = testHandle.GetComponent<ShittyPiton>();
        string source = "from the prefab";
        if (piton == null || piton.crack == null)
        {
            // The hammered piton is sturdy, and the fragile ones are scenery props with no prefab to spawn
            // (PSM_PitonNormal.cs). Fit the game's own ShittyPiton to it: its timer, cracks and break run unchanged;
            // only the crack and burst visuals are empty stand-ins. It must sit beside the handle's PhotonView.
            var host = testHandle.gameObject;
            if (!host.TryGetComponent<PhotonView>(out _))
            {
                Fail("the hammered piton's handle has no PhotonView beside it for a ShittyPiton");
                yield return LetGoAll(c);
                yield break;
            }
            var crack = new GameObject("PeakXR_TestCrack");
            var burst = new GameObject("PeakXR_TestBreak");
            crack.SetActive(false);
            burst.SetActive(false);
            crack.transform.SetParent(host.transform, false);
            burst.transform.SetParent(host.transform, false);
            OnRestore(() =>
            {
                UnityEngine.Object.Destroy(crack);
                UnityEngine.Object.Destroy(burst);
            });
            piton = host.AddComponent<ShittyPiton>();
            piton.crack = crack;
            piton.vfx = burst;
            piton.cracKSFX = Array.Empty<SFX_Instance>();
            piton.breakSFX = Array.Empty<SFX_Instance>();
            source = "fitted";
            // Start subscribes to the handle's hang events (ShittyPiton.cs:37-43) before the hang.
            yield return null;
        }
        bool left = VRInput.LeftHanded;
        yield return HangOnHandle(left);
        if (!stepOk)
        {
            yield return LetGoAll(c);
            yield break;
        }
        float mark = CueMark();
        // The crack starts 1-5 s into the hang (ShittyPiton.cs:42, :72-75).
        yield return WaitFor(() => piton == null || piton.crack.activeSelf, GameTiming.Budget(5f));
        // The window runs from the mark to 3 s after the crack showed (run 40 gave the warning only 1 s from the mark,
        // long gone by the first crack).
        yield return Feel(left, CueFeel.Danger, mark, CueMark() - mark + 3f);
        string warning = cueNote;
        float broke = CueMark();
        // Four cracks 1.5 s apart, the first at once, break it (ShittyPiton.cs:20, :22, :63-66, :89-91): 4.5 s.
        yield return WaitFor(() => c.data.currentClimbHandle == null, GameTiming.Budget(4.5f));
        bool fell = c.data.currentClimbHandle == null;
        if (fell)
            // The window runs to 1.5 s past the break (run 41 gave the torn-off cue only 1 s from the mark).
            yield return Feel(left, CueFeel.Slip, broke, CueMark() - broke + 1.5f);
        else
            Fail("the cracking piton never broke under the hang");
        Note(
            $"fragile piton {source}; cracking: {warning}; broke {fell}{(fell ? ": " + cueNote : "")}"
        );
        yield return LetGoAll(c);
    }

    /// <summary>Peak to peak (m) over a second under which a held rope counts as hanging calm (vr.42b).</summary>
    const float RopeCalm = 0.03f;

    /// <summary>
    /// vr.42b (D7): on a rope the player put out, the head swaying along the swing at its own rate pumps it: the climb
    /// point swings farther than with a still head, and nothing refuses.
    /// </summary>
    IEnumerator RopePumpStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (!ClimbHands.RopeHands || !ClimbHands.RopePumping)
        {
            stepSkip = "Interaction.RopeHandOverHand or Interaction.RopeSwingPump off";
            yield break;
        }
        // A 2.5 m rope from 4.2 m up hangs clear of the ground: run 34's full-length rope lay on it and could not swing.
        yield return HangRope(4.2f, 10f);
        if (testRope == null)
            yield break;
        bool left = VRInput.LeftHanded;
        yield return GrabRope(left);
        if (!stepOk)
        {
            yield return LetGoAll(c);
            yield break;
        }
        yield return Wait(1f);
        var api = testRope.climbingAPI;
        // The swing is the climb point's travel along the sway axis (peak to peak). Run 33 measured its distance from
        // GetPosition(0), which is not always the anchor (segment order varies), and read a constant 2.24 m.
        var along = Flat(VRInput.HeadRotation * Vector3.forward);
        var axis = Flat(rig.Origin.TransformDirection(along));
        float lo = float.MaxValue,
            hi = float.MinValue;
        void Track()
        {
            float x = Vector3.Dot(api.GetPosition(c.data.ropePercent), axis);
            lo = Mathf.Min(lo, x);
            hi = Mathf.Max(hi, x);
        }
        // Issue #53: the grab itself sets the rope swaying 0.15-0.25 m peak to peak (vr.42e's still sway, 1.1 m/s at
        // its fastest), which dies down within seconds. Pumping only adds once the rope hangs calm, as a player
        // pumps from a hang; started on the sway, the pumped swing read the same as the still one. Wait for a calm
        // second (under RopeCalm peak to peak), up to 8 s.
        float calmAfter = -1f;
        for (float start = Now; Now - start < 8f && c.data.isRopeClimbing; )
        {
            lo = float.MaxValue;
            hi = float.MinValue;
            for (float end1 = Now + 1f; Now < end1; )
            {
                Track();
                yield return null;
            }
            if (hi - lo < RopeCalm)
            {
                calmAfter = Now - start;
                break;
            }
        }
        lo = float.MaxValue;
        hi = float.MinValue;
        float end = Now + 3f;
        while (Now < end)
        {
            Track();
            yield return null;
        }
        float still = hi - lo;
        lo = float.MaxValue;
        hi = float.MinValue;
        // Pump as a person does: lean the head the way the swing is moving, up to 0.25 m each way at 1 m/s. Run 35's
        // fixed 0.35 Hz sway ran out of phase with this rope's own swing and damped it (0.23 m still, 0.07 m pumped).
        // A still rope gets leans back and forth at the head's own rate: only a rhythm pumps (PumpIntent).
        var hands = applyHands;
        OnRestore(() =>
        {
            if (VRInput.TestOverride != hands && VRInput.TestOverride != IdleHands)
                VRInput.TestOverride = finished ? null : IdleHands;
        });
        var baseHead = VRInput.HeadPosition;
        float offset = 0f;
        float target = 0.25f;
        VRInput.TestOverride = () =>
        {
            hands();
            VRInput.HeadPosition = baseHead + along * offset;
        };
        float mark = CueMark();
        float push = 0f;
        float lastX = Vector3.Dot(api.GetPosition(c.data.ropePercent), axis);
        float measureFrom = Now + 6f;
        bool measuring = false;
        end = Now + 9f;
        while (Now < end && c.data.isRopeClimbing)
        {
            float dt = Time.deltaTime;
            float x = Vector3.Dot(api.GetPosition(c.data.ropePercent), axis);
            float v = dt > 0f ? (x - lastX) / dt : 0f;
            lastX = x;
            if (Mathf.Abs(v) > 0.05f)
                target = 0.25f * Mathf.Sign(v);
            else if (Mathf.Approximately(offset, target))
                target = -target;
            offset = Mathf.MoveTowards(offset, target, dt);
            // The swing built up by pumping: its last 3 s.
            if (!measuring && Now >= measureFrom)
            {
                measuring = true;
                lo = float.MaxValue;
                hi = float.MinValue;
            }
            Track();
            push = Mathf.Max(push, ClimbHands.LastPump);
            yield return null;
        }
        float pumped = hi > lo ? hi - lo : 0f;
        VRInput.TestOverride = hands;
        yield return ExpectNoCue(left, mark, 0f);
        bool owned = testRope.photonView != null && testRope.photonView.IsMine;
        var note = F(
            $"calm after the grab {(calmAfter >= 0f ? F($"in {calmAfter:0} s") : "never in 8 s")}, swing peak to peak still {still:0.00} m, pumped {pumped:0.00} m (push up to {push:0.0} m/s²), rope owned {owned}"
        );
        if (push <= 0f)
            Fail("the head sway never pushed the rope: " + note);
        else if (pumped < still + 0.1f)
            Fail("pumping did not swing the rope farther: " + note);
        // 0.8 m end to end, plus room for the rope's bending past the pendulum estimate.
        else if (pumped > 2f * ClimbHands.PumpMaxAmplitude + 0.25f)
            Fail("pumping swung the rope past the comfort ceiling: " + note);
        else
            Note(note);
        yield return LetGoAll(c);
    }

    /// <summary>
    /// vr.42e: on the player's own rope, the head moves a player makes without meaning to pump never push it:
    /// ClimbHands.LastPump stays 0 and the climb point sways no more than with a still head. One 0.3 m lean in, as to
    /// catch the rope, held and brought back, makes exactly <see cref="PumpIntent.Strokes"/> - 1 strokes on a still rope
    /// (checked, so a lean too weak to count fails the step instead of passing it); a quick look round about the neck follows inside
    /// <see cref="PumpIntent.MaxGap"/>, swinging the eyes fast enough that the eyes' motion alone would complete the
    /// rhythm (checked with a PumpIntent of the step's own), so reading the eyes instead of the neck would push. Before the pump waited for a rhythm, that one lean
    /// added about 1 m/s to every segment; before it read the neck, a quick look round counted as strokes.
    /// </summary>
    IEnumerator RopeLeanCalmStep()
    {
        var c = Character.localCharacter;
        if (!ClimbHands.RopeHands || !ClimbHands.RopePumping)
        {
            stepSkip = "Interaction.RopeHandOverHand or Interaction.RopeSwingPump off";
            yield break;
        }
        yield return HangRope(4.2f, 10f);
        if (testRope == null)
            yield break;
        bool left = VRInput.LeftHanded;
        yield return GrabRope(left);
        if (!stepOk)
        {
            yield return LetGoAll(c);
            yield break;
        }
        yield return Wait(1f);
        var api = testRope.climbingAPI;
        var rig = VRRig.Instance;
        var along = Flat(VRInput.HeadRotation * Vector3.forward);
        float lo = float.MaxValue,
            hi = float.MinValue,
            peak = 0f,
            push = 0f;
        // The stimulus's own check: the raw eye motion read as PumpIntent reads it on a still rope.
        var eyes = new PumpIntent();
        bool eyesPump = false;
        var axis = Flat(rig.Origin.TransformDirection(along));
        var last = api.GetPosition(c.data.ropePercent);
        var lastEye = VRInput.HeadPosition;
        IEnumerator Measure(float seconds)
        {
            lo = float.MaxValue;
            hi = float.MinValue;
            peak = 0f;
            for (float end = Now + seconds; Now < end && c.data.isRopeClimbing; )
            {
                yield return null;
                var p = api.GetPosition(c.data.ropePercent);
                float dt = Time.deltaTime;
                // Flat() normalises, so take the level distance directly: dividing a unit vector by dt read the frame rate.
                var level = p - last;
                level.y = 0f;
                if (dt > 0f)
                    peak = Mathf.Max(peak, level.magnitude / dt);
                last = p;
                float x = Vector3.Dot(p, axis);
                lo = Mathf.Min(lo, x);
                hi = Mathf.Max(hi, x);
                push = Mathf.Max(push, ClimbHands.LastPump);
                if (dt > 0f)
                    eyesPump |= eyes.Update(
                        ((VRInput.HeadPosition - lastEye) / dt).N(),
                        System.Numerics.Vector3.Zero,
                        Now,
                        dt
                    );
                lastEye = VRInput.HeadPosition;
            }
        }
        yield return Measure(3f);
        float still = hi - lo;
        float stillPeak = peak;
        var hands = applyHands;
        OnRestore(() =>
        {
            if (VRInput.TestOverride != hands && VRInput.TestOverride != IdleHands)
                VRInput.TestOverride = finished ? null : IdleHands;
        });
        var baseHead = VRInput.HeadPosition;
        var baseTurn = VRInput.HeadRotation;
        // The eyes sit above and ahead of the neck's pivot; a little off ClimbHands' own neck model on purpose.
        var eyeOffset = new Vector3(0f, 0.09f, 0.1f);
        var neck = baseHead - baseTurn * eyeOffset;
        float start = Now;
        VRInput.TestOverride = () =>
        {
            hands();
            float t = Now - start;
            // 0-2.1 s: one lean in, 0.3 m (0.59 m/s at its fastest, above MinHeadSpeed for 0.4 s), held, and back:
            // two strokes. Then at once a quick look round, 70 degrees either way at up to 280 degrees/s.
            float lean =
                t < 0.8f ? 0.15f * (1f - Mathf.Cos(Mathf.PI * t / 0.8f))
                : t < 1.3f ? 0.3f
                : t < 2.1f ? 0.15f * (1f + Mathf.Cos(Mathf.PI * (t - 1.3f) / 0.8f))
                : 0f;
            float look = t < 2.1f ? 0f : t - 2.1f;
            var turn = Quaternion.AngleAxis(70f * Mathf.Sin(4f * look), Vector3.up) * baseTurn;
            VRInput.HeadRotation = turn;
            VRInput.HeadPosition = neck + along * lean + turn * eyeOffset;
        };
        eyes.Reset();
        eyesPump = false;
        yield return Measure(2.1f);
        int leanStrokes = eyes.Count;
        bool leanPumps = eyesPump;
        yield return Measure(4f);
        VRInput.TestOverride = hands;
        yield return Measure(2f);
        float moved = hi - lo;
        bool held = c.data.isRopeClimbing;
        var note = F(
            $"climb point sway peak to peak still {still:0.00} m (peak {stillPeak:0.00} m/s), after a lean in and a look round {moved:0.00} m (peak {peak:0.00} m/s), push {push:0.0} m/s², lean strokes {leanStrokes}/{PumpIntent.Strokes}, eyes alone would pump {eyesPump}, on the rope {held}"
        );
        if (!held)
            Fail("fell off the rope: " + note);
        else if (push > 0f)
            Fail("a lean or a look round pushed the rope: " + note);
        else if (leanPumps || leanStrokes != PumpIntent.Strokes - 1)
            Fail(
                "the lean did not make one stroke short of a pump, so the step proves nothing: "
                    + note
            );
        else if (!eyesPump)
            Fail(
                "the look round never moved the eyes like a stroke, so the step proves nothing: "
                    + note
            );
        else if (moved > still + 0.1f)
            Fail("the rope swung after a lean or a look round: " + note);
        else
            Note(note);
        yield return LetGoAll(c);
    }

    /// <summary>
    /// vr.42d: on a rope someone else owns (forced: offline every rope is the player's), only the owner simulates it
    /// (Rope.cs:155), so nothing is pushed. Looking around (head turns with a little drift) and one lean to grab get no
    /// refusal at all; a clear pump (a 0.25 m lean back and forth at 0.5 Hz, <see cref="PumpIntent"/>) gets exactly one
    /// NotHere for the hold.
    /// </summary>
    IEnumerator RopePumpNotMineStep()
    {
        var c = Character.localCharacter;
        if (!ClimbHands.RopeHands || !ClimbHands.RopePumping || !Affordance.Enabled)
        {
            stepSkip = !Affordance.Enabled
                ? "ui.affordance not installed"
                : "Interaction.RopeHandOverHand or Interaction.RopeSwingPump off";
            yield break;
        }
        yield return HangRope(4.2f, 10f);
        if (testRope == null)
            yield break;
        bool left = VRInput.LeftHanded;
        yield return GrabRope(left);
        if (!stepOk)
        {
            yield return LetGoAll(c);
            yield break;
        }
        yield return Wait(1f);
        var along = Flat(VRInput.HeadRotation * Vector3.forward);
        var hands = applyHands;
        OnRestore(() =>
        {
            ClimbHands.SelfTestNotMine = false;
            if (VRInput.TestOverride != hands && VRInput.TestOverride != IdleHands)
                VRInput.TestOverride = finished ? null : IdleHands;
        });
        ClimbHands.SelfTestNotMine = true;
        Affordance.ResetGate();
        var baseHead = VRInput.HeadPosition;
        var baseTurn = VRInput.HeadRotation;
        var side = Vector3.Cross(Vector3.up, along);
        float push = 0f;
        // Head pose by phase: 0 look around, 1 one lean to grab, 2 a clear pump.
        int phase = 0;
        float start = Now;
        VRInput.TestOverride = () =>
        {
            hands();
            float t = Now - start;
            switch (phase)
            {
                case 0:
                    // Turn to look 60 degrees either way; the tracked eye drifts a few cm about the neck.
                    VRInput.HeadRotation =
                        Quaternion.AngleAxis(60f * Mathf.Sin(1.2f * t), Vector3.up) * baseTurn;
                    VRInput.HeadPosition =
                        baseHead
                        + side * (0.04f * Mathf.Sin(1.2f * t))
                        + along * (0.03f * Mathf.Cos(1.7f * t));
                    break;
                case 1:
                    VRInput.HeadRotation = baseTurn;
                    VRInput.HeadPosition =
                        baseHead + along * (0.3f * Mathf.Sin(Mathf.PI * Mathf.Min(t, 2f) / 2f));
                    break;
                default:
                    VRInput.HeadRotation = baseTurn;
                    VRInput.HeadPosition =
                        baseHead + along * (0.25f * Mathf.Sin(2f * Mathf.PI * 0.5f * t));
                    break;
            }
        };
        IEnumerator Hold(float seconds)
        {
            for (float end = Now + seconds; Now < end && c.data.isRopeClimbing; )
            {
                push = Mathf.Max(push, ClimbHands.LastPump);
                yield return null;
            }
        }
        int denies = Affordance.Count;
        float quietMark = CueMark();
        yield return Hold(4f);
        phase = 1;
        start = Now;
        yield return Hold(3f);
        int quietDenies = Affordance.Count - denies;
        yield return ExpectNoCue(left, quietMark, 0f);
        phase = 2;
        start = Now;
        denies = Affordance.Count;
        float mark = CueMark();
        yield return Hold(6f);
        VRInput.TestOverride = hands;
        ClimbHands.SelfTestNotMine = false;
        yield return ExpectCue(
            left,
            DenyReason.NotHere,
            mark,
            tint: false,
            within: 0f,
            seen: false
        );
        var cue = cueNote;
        int count = Affordance.Count - denies;
        yield return LetGoAll(c);
        if (!stepOk)
            yield break;
        if (push > 0f)
            Fail($"pushed a rope someone else owns ({push:0.0} m/s²)");
        else if (quietDenies > 0)
            Fail($"looking around or one lean refused {quietDenies} times");
        else if (count > 1)
            Fail($"refused {count} times in one hold: {cue}");
        else
            Note(
                $"looking around and one lean: no refusal; clear pump: {cue}; shortcut: ownership forced by ClimbHands.SelfTestNotMine (offline a rope taken off the player reads RopeSyncer's remote segments, which never arrive, Rope.cs:186-193)"
            );
    }

    /// <summary>
    /// vr.42c: the climb point near the rope's top (<c>ropePercent</c> poked to 0.02), one more upward pull reaches the
    /// anchor, where the game clamps it with no event (CharacterRopeHandling.cs:64-65): the hand feels the end-stop knock.
    /// </summary>
    IEnumerator RopeEndStep()
    {
        var c = Character.localCharacter;
        if (!ClimbHands.RopeHands)
        {
            stepSkip = "Interaction.RopeHandOverHand off";
            yield break;
        }
        yield return HangRope();
        if (testRope == null)
            yield break;
        bool left = VRInput.LeftHanded;
        yield return GrabRope(left);
        if (!stepOk)
        {
            yield return LetGoAll(c);
            yield break;
        }
        // Near the anchor: the higher end. Percent follows segment order, which varies (RopeClimbingAPI.cs:20-25), and
        // run 33 poked 0.02 at the end lying on the ground, where the steep segment dropped the climber (:57-61).
        var api = testRope.climbingAPI;
        bool zeroIsTop = api.GetPosition(0f).y > api.GetPosition(1f).y;
        float topEnd = zeroIsTop ? 0f : 1f;
        c.data.ropePercent = zeroIsTop ? 0.02f : 0.98f;
        yield return Wait(0.6f);
        float mark = CueMark();
        yield return PullDown(left, 0.4f, 0.6f);
        yield return Feel(left, CueFeel.EndStop, mark, 1f);
        Note(
            F(
                $"rope percent {c.data.ropePercent:0.000} after the pull (top end {topEnd:0}), on the rope {c.data.isRopeClimbing}: {cueNote}"
            )
        );
        yield return LetGoAll(c);
    }

    /// <summary>
    /// vr.57: out of stamina, a grip on the rope is refused (<c>RopeSegment.IsInteractible</c>, RopeSegment.cs:49-58):
    /// the NoStamina buzz (no ring), no rope climb, and the grip does not fall through to anything else.
    /// </summary>
    IEnumerator RopeDenyStaminaStep()
    {
        var c = Character.localCharacter;
        yield return HangRope();
        if (testRope == null)
            yield break;
        if (!StartEmpty())
        {
            SetupFailed(SandboxActions.LastMessage);
            yield break;
        }
        yield return WaitFor(() => PeakXR.Interact.PhysicalInteraction.OutOfStamina(c), 2f);
        yield return GripRefusedLine(
            DenyReason.NoStamina,
            () => c.data.isRopeClimbing,
            RopeSegmentNear(VRInput.LeftHanded, out _, out _)
        );
    }

    /// <summary>
    /// vr.58: a rope that is not anchored (<c>Rope.attachmenState</c> poked to unattached, so <c>isClimbable</c> is
    /// false, Rope.cs:115-121) refuses the grip with the Unanchored buzz (no ring, no tint).
    /// </summary>
    IEnumerator RopeUnanchoredStep()
    {
        var c = Character.localCharacter;
        yield return HangRope();
        if (testRope == null)
            yield break;
        var rope = testRope;
        bool left = VRInput.LeftHanded;
        var segment = RopeSegmentNear(left, out _, out _);
        if (segment == null)
        {
            Fail("rope has no segments");
            yield break;
        }
        // The hand waits beside the rope first: unanchored, the owner's rope may start to sag.
        yield return MoveTo(
            left,
            () => segment.position + Flat(c.Center - segment.position) * 0.3f,
            0.5f
        );
        rope.attachmenState = Rope.ATTACHMENT.unattached;
        OnRestore(() =>
        {
            if (rope != null)
                rope.attachmenState = Rope.ATTACHMENT.anchored;
        });
        yield return null;
        yield return null;
        yield return GripRefusedLine(DenyReason.Unanchored, () => c.data.isRopeClimbing, segment);
        rope.attachmenState = Rope.ATTACHMENT.anchored;
    }

    /// <summary>The main hand grips <paramref name="at"/> on a line the game refuses: the haptic-only buzz for
    /// <paramref name="reason"/>, then neither <paramref name="onLine"/> nor a wall climb.</summary>
    IEnumerator GripRefusedLine(DenyReason reason, Func<bool> onLine, Transform at)
    {
        var c = Character.localCharacter;
        bool left = VRInput.LeftHanded;
        if (at == null)
        {
            Fail("nothing to grip");
            yield break;
        }
        UI.Affordances.Affordance.ResetGate();
        LookAtHand(left);
        float mark = CueMark();
        yield return MoveTo(left, () => at.position, 0.4f);
        if (OverReach(left) is { } far)
        {
            Fail(far);
            yield break;
        }
        // Close the grip while the hand keeps tracking the line: under a vine the body is falling, and a hand left
        // still in tracking space falls with it (run 36's vr.59: the vine was found but the hand had dropped off it).
        Script(left).Grip = 1f;
        yield return MoveTo(left, () => at.position, 0.15f);
        yield return ExpectBuzz(left, reason, mark, 1f);
        yield return Wait(0.3f);
        bool on = onLine();
        bool climbing = c.data.isClimbing;
        var note =
            $"{reason}: {cueNote}; on the line {on}, wall climbing {climbing}; {TraversalGrips.LastNote}; {PeakXR.Interact.PhysicalInteraction.LastGripNote}";
        if (on || climbing)
            Fail("the refused grip still took hold: " + note);
        else
            Note(note);
        yield return LetGoAll(c);
    }

    /// <summary>
    /// vr.43b: the game moves along a vine by stick Y times a sign from the look direction
    /// (CharacterVineClimbing.cs:67-68, <c>JungleVine.GetSign</c>, JungleVine.cs:426-435). Hanging from the hand's grab
    /// (<see cref="GrabVine"/>), the player turns 180 degrees with the hand kept on the vine; the same world-space hand
    /// pull still moves the body the way the hand pulls (ClimbHands re-signs it).
    /// </summary>
    IEnumerator VineLookBackStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (!ClimbHands.RopeHands)
        {
            stepSkip = "Interaction.RopeHandOverHand off";
            yield break;
        }
        bool left = VRInput.LeftHanded;
        yield return GrabVine(left);
        if (vineSpot == null || !stepOk)
        {
            yield return LetGoAll(c);
            yield break;
        }
        var vine = testVine;
        float p0 = c.data.vinePercent;
        var along =
            vine.GetPosition(Mathf.Clamp01(p0 + 0.05f), 1, 1)
            - vine.GetPosition(Mathf.Clamp01(p0 - 0.05f), 1, 1);
        along = along.sqrMagnitude > 1e-6f ? along.normalized : Flat(rig.Head.forward);
        float signBefore = vine.GetSign(c.data.lookDirection_Flat, p0);
        // The turn swings the tracking space round the eye; the gripping hand stays where it holds the vine.
        var held = rig.Origin.TransformPoint(Script(left).Position);
        rig.RotateYaw(180f);
        SetHand(left, rig.Origin.InverseTransformPoint(held));
        yield return Wait(0.6f);
        float signAfter = vine.GetSign(c.data.lookDirection_Flat, c.data.vinePercent);
        bool still = c.data.isVineClimbing;
        if (!still)
        {
            Fail("turning round let go of the vine");
            yield return LetGoAll(c);
            yield break;
        }
        var start = vine.GetPosition(c.data.vinePercent, 1, 1);
        float mark = CueMark();
        // Pulling the hand back along the vine moves the body forward along it, whichever way the head looks.
        yield return MoveTrack(
            left,
            Script(left).Position + rig.Origin.InverseTransformVector(-along * 0.4f),
            0.6f
        );
        yield return Wait(0.3f);
        float moved = Vector3.Dot(vine.GetPosition(c.data.vinePercent, 1, 1) - start, along);
        yield return ExpectNoCue(left, mark, 0f);
        var note = F(
            $"look sign {signBefore} then {signAfter}; moved {moved:0.00} m along the pull for a 0.40 m pull"
        );
        if (moved < 0.1f)
            Fail("travel did not follow the hands after looking back: " + note);
        else
            Note(note);
        yield return LetGoAll(c);
    }

    /// <summary>
    /// vr.59: out of stamina, a grip on a vine is refused (<c>JungleVine.IsInteractible</c>, JungleVine.cs:96-108): the
    /// NoStamina buzz (no ring), and no vine climb.
    /// </summary>
    IEnumerator VineDenyStaminaStep()
    {
        var c = Character.localCharacter;
        // Empty first, then warp and grip at once: the warp leaves the body in the air under the vine, and after
        // run 37's 2 s drain it had fallen 3 m and was falling too fast for the hand to stay on the vine.
        if (!StartEmpty())
        {
            SetupFailed(SandboxActions.LastMessage);
            yield break;
        }
        yield return WaitFor(() => PeakXR.Interact.PhysicalInteraction.OutOfStamina(c), 2f);
        // Standing under the vine (VineLedge), as vr.43 grabs it.
        yield return VineLedge();
        if (vineSpot == null)
            yield break;
        yield return GripRefusedLine(DenyReason.NoStamina, () => c.data.isVineClimbing, vineSpot);
    }

    /// <summary>
    /// vr.48b: an easy "ladder" hold (a <c>ClimbModifierSurface</c> with stamina use 0.3, the game's ladder reticle
    /// threshold, CharacterClimbing.cs:146-149) added to the wall: the grab ticks, and then the hand holding it stays
    /// quiet. The surface texture is gone (R7), so no Ambient pulse reaches that hand while it holds.
    /// </summary>
    IEnumerator EasyHoldQuietStep()
    {
        var c = Character.localCharacter;
        yield return ToWall();
        if (!wallReady)
            yield break;
        var surface = wallFace.collider.gameObject.AddComponent<ClimbModifierSurface>();
        surface.staminaUsageMultiplier = 0.3f;
        OnRestore(() =>
        {
            if (surface != null)
                UnityEngine.Object.Destroy(surface);
        });
        bool left = VRInput.LeftHanded;
        yield return GripWall(left);
        if (!stepOk)
        {
            yield return LetGoAll(c);
            yield break;
        }
        float mark = CueMark();
        yield return Wait(2f);
        float ambient = Interact.Haptics.LastSent(left, HapticPriority.Ambient);
        bool quiet = ambient < mark;
        bool easy = c.data.climbMod == surface;
        yield return ExpectNoCue(left, mark, 0f);
        var note = F(
            $"on the easy hold {easy}: Ambient pulse on the hand {(quiet ? "none" : $"{CueMark() - ambient:0.00} s ago")} over 2 s"
        );
        if (!easy)
            Fail("the climb did not read the easy hold, so the quiet is not its: " + note);
        else if (!quiet)
            Fail("a background pulse reached the hand on the easy hold: " + note);
        else
            Note(note);
        yield return LetGoAll(c);
    }

    /// <summary>
    /// vr.51b: a falling catch. Dropped from 2.5 m in front of the wall, the hand grabs once the body falls faster than
    /// 3 m/s; the game turns the fall into a slide (CharacterClimbing.cs:386-389) and the hand feels the hard ratchet
    /// (<see cref="ClimbFeel.Catch"/>), stronger than a clean grab's.
    /// </summary>
    IEnumerator FallingCatchStep()
    {
        var c = Character.localCharacter;
        // The catch is folded into HapticDetail (Full) and keeps its own hidden switch.
        if (!Interact.Haptics.Detailed || !Interact.InteractConfig.Instance.ClimbSurfaceFeel)
        {
            stepSkip = "Interaction.HapticDetail not Full or Interaction.ClimbSurfaceFeel off";
            yield break;
        }
        yield return ToWall(headroom: LungeHeadroom);
        if (!wallReady)
            yield break;
        bool left = VRInput.LeftHanded;
        SandboxActions.Warp(c, wallStand + Vector3.up * 2.5f);
        yield return WaitFor(() => !c.warping, 2f);
        yield return WaitFor(() => c.data.avarageVelocity.y < -3f, 1f);
        float fall = -c.data.avarageVelocity.y;
        var hold = WallHold;
        yield return MoveTo(
            left,
            () =>
                hold = WallInFront(c, wallBase, 0.3f, out var face)
                    ? face.point + face.normal * 0.04f
                    : hold,
            0.08f
        );
        float mark = CueMark();
        yield return GripTo(left, 1f, 0.03f);
        yield return WaitFor(() => c.data.isClimbing, 1.5f);
        bool climbed = c.data.isClimbing;
        bool felt = ClimbCues.Since(ClimbCue.Catch, left, mark, out float amplitude);
        var note = F(
            $"falling {fall:0.0} m/s at the grip: climbing {climbed}, catch felt {felt} at {amplitude:0.00}, the grab read a {PeakXR.Interact.PhysicalInteraction.LastCatchFall:0.0} m/s fall; {PeakXR.Interact.PhysicalInteraction.LastGripNote}"
        );
        if (!climbed)
            Fail("the falling grab did not catch: " + note);
        else if (!felt || amplitude < ClimbFeel.Catch(ClimbFeel.CleanCatch).Amplitude)
            Fail("the catch did not ratchet: " + note);
        else
            Note(note);
        yield return LetGoAll(c);
    }

    /// <summary>
    /// vr.54: a 1.7 m ledge (a Map-layer block, its top walkable) climbed hand over hand. The pull that tops out ends
    /// the game's climb on the flat top (CharacterClimbing.cs:280-286) and starts the mantle (<c>TryStartMantle</c>):
    /// the body walks onto the ledge until its hip is past the lip, read against the block's near face, and one gripping
    /// hand (the off hand if it grips) feels the settle tick, the other none. Its stance clauses: the outside marker off
    /// within 0.1 s of the top-out and the body hold's gate never "outside" after it (<c>vr.54-topout</c>); with the
    /// body standing on the ledge, the scripted head steps 0.3 m on and that debt past the walk's start walks after its
    /// delay, not before and not 3 s later, and no such debt fails (<c>vr.54-walk-after-delay</c>); I1 asserts across both root switches (whole step; the root latch holds the view still).
    /// </summary>
    IEnumerator MantleStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (!Interact.InteractConfig.Instance.PhysicalClimb)
        {
            stepSkip = "Interaction.GrabToClimb off";
            yield break;
        }
        // I4's baseline standing before the climb (the hang is never a rest).
        yield return StanceJudges.Baseline();
        var forward = Flat(rig.Head.forward);
        var feet = Feet(c);
        float top = feet.y + 1.7f;
        var block = GameObject.CreatePrimitive(PrimitiveType.Cube);
        block.name = "PeakXR_TestLedge";
        block.layer = LayerMask.NameToLayer("Map");
        OnRestore(() =>
        {
            if (block != null)
                UnityEngine.Object.Destroy(block);
        });
        var center = feet + forward * (0.55f + 0.75f);
        center.y = top - 1.5f;
        block.transform.SetPositionAndRotation(center, Quaternion.LookRotation(forward));
        block.transform.localScale = new Vector3(2f, 3f, 1.5f);
        Physics.SyncTransforms();
        // #278: two of the body's rig colliders reach 0.594 m ahead of the feet, so the face spawned 0.044 m into them
        // and their push-out kicked the view; a real ledge never appears inside the player.
        float overlap = LedgeOverlap(c, block);
        float shift = overlap > 0f ? overlap + 0.01f : 0f;
        block.transform.position += forward * shift;
        Physics.SyncTransforms();
        string placed = F(
            $"ledge spawned {overlap:0.000} m into the body, moved {shift:0.000} m on, {LedgeOverlap(c, block):0.000} m overlap left"
        );
        yield return Wait(0.3f);

        float mark = CueMark();
        var topOut = new TopOut { Ledge = forward, Pulling = true };
        bool watching = true;
        StartCoroutine(WatchTopOut(c, mark, topOut, () => watching));
        bool hand = VRInput.LeftHanded;
        bool started = false;
        string far = null;
        for (int i = 0; i < 6; i++)
        {
            if (
                !Terrain(c.Center + Vector3.up * 0.5f, forward, 1.5f, out var face)
                || face.collider.gameObject != block
            )
                break;
            var at = face.point + face.normal * 0.04f;
            yield return MoveTo(hand, () => at, 0.25f);
            far ??= OverReach(hand);
            yield return GripTo(hand, 1f, 0.08f);
            if (!started)
            {
                yield return WaitFor(() => c.data.isClimbing, 1.5f);
                started = c.data.isClimbing;
                if (!started)
                    break;
            }
            yield return GripTo(!hand, 0f, 0.05f);
            yield return PullDown(hand, 0.45f, 0.45f);
            if (!c.data.isClimbing)
                break;
            hand = !hand;
        }
        topOut.Pulling = false;
        // The highest the feet got over the top-out walk and its settle: a body that went up and slid back off the lip
        // reads differently from one the mantle never lifted (run 54: feet 1.67 m under the top after a mantle that fired).
        float peakFeet = Feet(c).y;
        // The pulls can end a few frames before the game's top-out starts the walk.
        yield return WaitFor(() => PeakXR.Interact.PhysicalInteraction.LastMantleAt >= mark, 0.5f);
        float walkEnd = Now + MantleWalk.Deadline + 0.5f;
        while (Now < walkEnd && PeakXR.Interact.PhysicalInteraction.Mantling)
        {
            peakFeet = Mathf.Max(peakFeet, Feet(c).y);
            yield return null;
        }
        // The body coasts on after the walk stops; the #192 traces settle about 0.5 s later.
        for (float end = Now + 0.6f; Now < end; )
        {
            peakFeet = Mathf.Max(peakFeet, Feet(c).y);
            yield return null;
        }
        float mantleAt = PeakXR.Interact.PhysicalInteraction.LastMantleAt;
        bool mantled = mantleAt >= mark;
        // The hip against the block's near face (centre 0.55 + 0.75 m along plus the shift, 1.5 m deep): the feet ray
        // misread a body bent over the lip, and the product's walk stops at MantleWalk.PastLip, so the hip can only
        // coast on from there.
        var lip = feet + forward * (0.55f + shift);
        var hipAt = c.refs.hip != null ? c.refs.hip.Rig.position : c.Center;
        float past = Vector3.Dot(hipAt - lip, forward);
        float above = hipAt.y - top;
        bool onTop = past >= LedgeHipMin && above >= LedgeHipAbove;
        bool overshot = past > LedgeHipMax;
        string peaked = F($"feet peaked {peakFeet - top:0.00} m from the top after the pulls");
        string settle = "no settle tick checked";
        if (mantled)
        {
            // The tick goes to the hand HandPick.One chose from the grips on the lip when the mantle began; the loop may
            // already have switched `hand` to the open one (run 35).
            bool gripping = PeakXR.Interact.PhysicalInteraction.LastMantleLeft;
            yield return Feel(gripping, CueFeel.Contact, mantleAt - 0.01f, 0.1f);
            settle = cueNote;
            if (
                stepOk
                && !NoClimbFeel(!gripping, CueFeel.Contact, mantleAt - 0.01f, out string other)
            )
                Fail($"the settle tick reached both hands ({other}): {settle}");
        }
        // Issue #192's trace: how far and how fast the mantle carried the body toward the ledge, the frame time over
        // the pulls (the failing run went at 66 ms against 38 ms) and the pivot's gate at the top-out.
        var frames = topOut.Frames.Summarize(0f);
        string trace = F(
            $"{peaked}; mantle travel {topOut.MantleTravel:0.00} m toward the ledge in {MantleWalk.Deadline:0.#} s, slowest {topOut.MantleSlowest:0.00} m/s; frame p50 {frames.P50:0} ms over {frames.Count} pull frames; pivot gate at the top-out {topOut.PivotGate ?? "not seen"}"
        );
        var note = F(
            $"{placed}; climb started {started}, mantle {mantled}, hip {past:0.00} m past the lip, {above:0.00} m above the top; top-out walk {(mantled ? PeakXR.Interact.PhysicalInteraction.LastMantleEnd : "no walk")}; {settle}; {trace}; {PeakXR.Interact.PhysicalInteraction.LastGripNote}"
        );
        if (onTop)
            yield return Witness("C22-on-ledge");
        if (LocomotionConfig.LeanRadiusSetting == null)
            topOut.Skip = "player.locomotion missing: the body does not walk by itself";
        else if (onTop && !float.IsNaN(topOut.ClimbEnd))
            yield return StepOnLedge(c, rig, topOut);
        // vr.54-topout reads the hold gate to 1.5 s after the top-out.
        yield return WaitFor(
            () => !float.IsNaN(topOut.ClimbEnd) && Now - topOut.ClimbEnd >= 1.5f,
            StanceDelay + 4f
        );
        watching = false;
        var fails = new List<string>();
        var notes = new List<string>();
        JudgeTopOut(topOut, fails, notes);
        if (far != null)
            Fail(far + ": " + note);
        else if (!started)
            Fail("the ledge face did not climb: " + note);
        else if (!mantled)
            Fail("topping out did not start the mantle: " + note);
        else if (!onTop)
            Fail("the mantle did not carry the body onto the ledge: " + note);
        else if (overshot)
            Fail(
                F(
                    $"the mantle walked the body {past:0.00} m past the lip, over {LedgeHipMax} m on a 1.5 m ledge: "
                ) + note
            );
        else
            notes.Insert(0, note);
        Conclude(fails, notes);
        // Back to the player's head before the warp, so its walk back runs through LetGoAll's waits.
        ReleaseHead();
        yield return LetGoAll(c);
    }

    /// <summary>Where the scripted head's step on over the ledge for <c>vr.54-walk-after-delay</c> leaves the debt along
    /// the head's forward (world m, like <c>Start</c> and <c>AtOnce</c>): past the walk's <c>Start</c> (0.15 m) and under
    /// <c>AtOnce</c> (0.35 m at scale 1). The step itself is this less the debt the top-out left along it (a push that
    /// overshot behind the head, #197, makes it longer; a leftover ahead of it never makes it shorter, so the debt moves
    /// the full step off that rest point and past <c>Start</c>); the scripted head moves it in tracking metres, divided by
    /// <c>rig.Scale</c>, in <see cref="LedgeStepSeconds"/> (linear), well inside the ledge's 1.5 m top.</summary>
    const float LedgeStep = 0.2f;

    const float LedgeStepSeconds = 0.4f;

    /// <summary>vr.54's ledge window for the hip (m): at least the product's stop distance past the block's near face
    /// (<see cref="MantleWalk.PastLip"/>) less 0.1 m for a hip that settles back when the walk stops, at most 0.9 m
    /// (beyond, it walked too far), and 0.2 m over the top, which parts standing (about 0.5 m) from falling off (#192).</summary>
    const float LedgeHipMin = MantleWalk.PastLip - 0.1f;

    const float LedgeHipMax = 0.9f;

    const float LedgeHipAbove = 0.2f;

    static readonly float StanceStart = new StanceWalk().Start;

    static readonly float StanceHoldBand = new StanceWalk().HoldBand;

    /// <summary>The deepest overlap (m) of the test ledge with the solid colliders of <paramref name="c"/> it collides
    /// with: physics pushes the body out of any of them on the next step.</summary>
    static float LedgeOverlap(Character c, GameObject block)
    {
        var box = block.GetComponent<Collider>();
        float deepest = 0f;
        foreach (var col in c.GetComponentsInChildren<Collider>())
        {
            if (
                col.enabled
                && !col.isTrigger
                && !Physics.GetIgnoreLayerCollision(block.layer, col.gameObject.layer)
                && Physics.ComputePenetration(
                    box,
                    box.transform.position,
                    box.transform.rotation,
                    col,
                    col.transform.position,
                    col.transform.rotation,
                    out _,
                    out float depth
                )
            )
                deepest = Mathf.Max(deepest, depth);
        }
        return deepest;
    }

    /// <summary>vr.54's walk clause: with the body standing on the ledge after the top-out, the grips open (a hand left
    /// on the lip could hold the body, and a held body owes no debt) and the scripted head steps on over it until the
    /// debt stands <see cref="LedgeStep"/> along it, past the walk's start. Records when the head set off and came to
    /// rest, and waits for the walk and its end.</summary>
    IEnumerator StepOnLedge(Character c, VRRig rig, TopOut t)
    {
        Script(true).Grip = 0f;
        Script(false).Grip = 0f;
        OnRestore(ReleaseHead);
        var home = VRInput.HeadPosition;
        var level = Quaternion.LookRotation(Flat(VRInput.HeadRotation * Vector3.forward));
        ScriptHead(home, level);
        yield return Wait(0.3f);
        // Standing with the top-out's and the leveled head's debts walked off, so the step's walk is timed from its own
        // rest. A debt an outside tail holds owes nothing (StanceOwed) and stays in: that walk is what the clause is after.
        yield return WaitFor(
            () => c.data.isGrounded && !c.data.isClimbing && StanceQuiet,
            StanceWaitMax
        );
        if (!(c.data.isGrounded && !c.data.isClimbing && StanceQuiet))
        {
            t.Skip = F(
                $"the stance never settled on the ledge (grounded {c.data.isGrounded}, walking {Rig.RigDriver.StanceWalking}, owed {LocomotionInput.StanceOwed}), so no step was timed"
            );
            yield break;
        }
        var ahead = Flat(rig.Origin.TransformDirection(level * Vector3.forward));
        float along = Vector3.Dot(Rig.RigDriver.StanceDebt, ahead);
        // A walk can rest up to HoldBand behind the head (before #197's fix a short follow-up overshot to
        // -0.06..-0.10 m), and a fixed step from there would land the debt on Start, not past it: step what is left to
        // LedgeStep, so the debt lands at LedgeStep. A leftover ahead of the head keeps the full step: the walk's Start
        // counts from that rest point (BodyStance.cs:680), and a 0.152 m step off a 0.047 m rest ended 0.142 m from
        // it, so the rest held and the walk waited for AtOnce (#197, run b).
        t.Step = LedgeStep - Mathf.Min(0f, along);
        t.Pushes0 = StanceCounters.Pushes;
        t.MoveAt = Now;
        yield return MoveHead(
            home,
            level,
            HandsNow(),
            Vector3.zero,
            level * Vector3.forward * (t.Step / rig.Scale),
            LedgeStepSeconds,
            linear: true
        );
        t.HeldAt = Now;
        var debt = Rig.RigDriver.StanceDebt;
        t.HeldDebt = new Vector2(debt.x, debt.z).magnitude;
        // The delay restarts each time the view moves HoldBand off its held spot, so the last restart can come up to the
        // time the head took over its last HoldBand before it stopped, over the step actually taken; a frame more for the
        // clock. Both in world metres.
        t.Slack = LedgeStepSeconds * Mathf.Min(1f, StanceHoldBand / t.Step) + 0.1f;
        yield return WaitFor(() => !float.IsNaN(t.WalkAt), StanceDelay + 3f);
        yield return WaitFor(() => StanceQuiet, StanceWaitMax);
    }

    /// <summary>What vr.54's stance clauses saw from the top-out on (the runner's clock).</summary>
    sealed class TopOut
    {
        public float ClimbEnd = float.NaN;
        public float OutsideOff = float.NaN;
        public float MoveAt = float.NaN;
        public float HeldAt = float.NaN;
        public float HeldDebt = float.NaN;
        public float Slack;

        /// <summary>The head step's length (world m), sized so the debt lands at least <see cref="LedgeStep"/> along.</summary>
        public float Step = LedgeStep;
        public int Pushes0;
        public float DebtPast = float.NaN;
        public float WalkAt = float.NaN;

        /// <summary>The walk's start debt and the <c>AtOnce</c> it was judged against, read as it started (world m).</summary>
        public float WalkDebt = float.NaN;
        public float AtOnce = float.NaN;
        public string Gate;
        public string Skip;

        /// <summary>vr.54's trace: the level direction onto the ledge; frame times (ms) while <see cref="Pulling"/>;
        /// the body's travel along <see cref="Ledge"/> and its slowest level speed along it in the
        /// <see cref="MantleWalk.Deadline"/> after the mantle began (NaN until seen); the pivot's gate at the top-out
        /// ("open" when none closes it).</summary>
        public Vector3 Ledge;
        public bool Pulling;
        public readonly FrameRing Frames = new();
        public Vector3 MantleFrom;
        public float MantleTravel = float.NaN;
        public float MantleSlowest = float.NaN;
        public string PivotGate;
    }

    /// <summary>The body hold's closed gate (<c>AvatarPoseDriver.holdGateWhy</c>, read by name: the self-test is its
    /// only outside reader).</summary>
    static AccessTools.FieldRef<AvatarPoseDriver, string> holdGateWhy;

    /// <summary>Watches vr.54's top-out while <paramref name="running"/>: the first frame the climb is over after the
    /// mantle, the first after it with no outside force marked, a "outside" hold gate from 0.1 s to 1.5 s after it,
    /// and, from the head's step on the ledge (<see cref="StepOnLedge"/>), when the debt first passes the walk's start
    /// and the first push.</summary>
    static IEnumerator WatchTopOut(Character c, float mark, TopOut t, Func<bool> running)
    {
        holdGateWhy ??= Framework.GameMember.Field<AvatarPoseDriver, string>("holdGateWhy");
        var driver = AvatarPoseDriver.Of(c);
        float t0 = Now;
        // Capped, so a vr.54 that timed out (its tail never clears running) does not leave it polling.
        while (running() && c != null && Now - t0 < 60f)
        {
            yield return null;
            if (t.Pulling)
                t.Frames.Add(Time.unscaledDeltaTime * 1000f);
            float mantleAt = PeakXR.Interact.PhysicalInteraction.LastMantleAt;
            // LastMantleAt runs on the cue clock (Time.unscaledTime), not Now.
            if (mantleAt >= mark && CueLog.Now - mantleAt <= MantleWalk.Deadline)
            {
                var at = c.Center;
                float along = Vector3.Dot(c.data.avarageVelocity, t.Ledge);
                if (float.IsNaN(t.MantleTravel))
                {
                    t.MantleFrom = at;
                    t.MantleSlowest = along;
                }
                t.MantleTravel = Vector3.Dot(at - t.MantleFrom, t.Ledge);
                t.MantleSlowest = Mathf.Min(t.MantleSlowest, along);
            }
            if (mantleAt < mark || c.data.isClimbing && float.IsNaN(t.ClimbEnd))
                continue;
            float now = Now;
            if (float.IsNaN(t.ClimbEnd))
            {
                t.ClimbEnd = now;
                t.PivotGate = AvatarPatches.Pivot.Gate(c) ?? "open";
            }
            if (float.IsNaN(t.OutsideOff) && !LocomotionInput.OutsideNow)
                t.OutsideOff = now;
            if (
                now - t.ClimbEnd is > 0.1f and < 1.5f
                && driver != null
                && holdGateWhy(driver) == "outside"
            )
                t.Gate = "outside";
            if (float.IsNaN(t.MoveAt))
                continue;
            var debt = Rig.RigDriver.StanceDebt;
            // StanceDebt and the walk's Start are both world metres.
            if (float.IsNaN(t.DebtPast) && new Vector2(debt.x, debt.z).magnitude > StanceStart)
                t.DebtPast = now;
            if (float.IsNaN(t.WalkAt) && StanceCounters.Pushes > t.Pushes0)
            {
                t.WalkAt = now;
                t.WalkDebt = LocomotionInput.StancePushFrom;
                t.AtOnce = LocomotionInput.StanceAtOnce;
            }
        }
    }

    static void JudgeTopOut(TopOut t, List<string> fails, List<string> notes)
    {
        if (float.IsNaN(t.ClimbEnd))
            notes.Add("vr.54 stance clauses: no top-out seen");
        else
        {
            float outside = t.OutsideOff - t.ClimbEnd;
            StanceJudges.Judge(
                "vr.54-topout",
                outside <= 0.1f && t.Gate == null,
                F(
                    $"outside marker off {outside:0.00} s after the top-out, hold gate {t.Gate ?? "never outside"}"
                ),
                "0.1 s, gate not outside",
                fails,
                notes
            );
        }
        if (t.Skip != null)
        {
            notes.Add("vr.54-walk-after-delay: " + t.Skip);
            return;
        }
        float walk = t.WalkAt - t.HeldAt;
        // A walk from past AtOnce starts at once, possibly before the head rests, so it has no delay to keep.
        if (!float.IsNaN(t.WalkAt) && t.WalkDebt > t.AtOnce)
        {
            StanceJudges.Judge(
                "vr.54-walk-after-delay",
                !float.IsNaN(t.DebtPast) && walk <= 0.2f,
                F(
                    $"a {t.HeldDebt:0.000} m debt walked at once ({t.WalkDebt:0.000} m past AtOnce {t.AtOnce:0.000} m), {walk:0.00} s after the head came to rest"
                ),
                "0.2 s (at once)",
                fails,
                notes
            );
            return;
        }
        // From the head's rest: not before the delay (less the slack the step's own travel gives), not 3 s late.
        float soonest = StanceDelay - t.Slack;
        StanceJudges.Judge(
            "vr.54-walk-after-delay",
            !float.IsNaN(t.DebtPast) && walk >= soonest && walk <= StanceDelay + 0.5f,
            float.IsNaN(t.MoveAt)
                    ? "no head step on the ledge: the body never stood on it after a top-out"
                : float.IsNaN(t.DebtPast)
                    ? F(
                        $"the head's {t.Step:0.00} m step on the ledge made no debt past the walk's start ({StanceStart:0.00} m): {t.HeldDebt:0.000} m at rest"
                    )
                : float.IsNaN(t.WalkAt)
                    ? F(
                        $"a {t.HeldDebt:0.000} m debt held from {t.HeldAt - t.ClimbEnd:0.00} s after the top-out, never walked"
                    )
                : F(
                    $"a {t.HeldDebt:0.000} m debt held from {t.HeldAt - t.ClimbEnd:0.00} s after the top-out, walked {walk:0.00} s later, walk from {t.WalkDebt:0.000} m"
                ),
            F($"{soonest:0.00}-{StanceDelay + 0.5f:0.00} s"),
            fails,
            notes
        );
    }

    /// <summary>
    /// vr.58b: a breakable rope anchor (<c>BreakableRopeAnchor</c>, BreakableRopeAnchor.cs:34-70, added to the test
    /// rope's anchor when its prefab has none) gives way 3-8 s into the climb. In its last seconds the gripping hand
    /// feels the danger warning at the anchor.
    /// </summary>
    IEnumerator BreakableAnchorStep()
    {
        var c = Character.localCharacter;
        if (!ClimbHands.RopeHands)
        {
            stepSkip = "Interaction.RopeHandOverHand off";
            yield break;
        }
        yield return HangRope();
        if (testRope == null || testAnchor == null)
            yield break;
        bool added = !testAnchor.TryGetComponent<BreakableRopeAnchor>(out var breakable);
        if (added)
            breakable = testAnchor.AddComponent<BreakableRopeAnchor>();
        yield return null;
        bool left = VRInput.LeftHanded;
        yield return GrabRope(left);
        if (!stepOk)
        {
            yield return LetGoAll(c);
            yield break;
        }
        float mark = CueMark();
        // Its timer runs only while someone climbs the rope, up to breakableTimeMinMax.y (BreakableRopeAnchor.cs:11,
        // :31, :49-52).
        yield return Feel(
            left,
            CueFeel.Danger,
            mark,
            GameTiming.Budget(breakable.breakableTimeMinMax.y)
        );
        Note($"anchor {(added ? "added" : "from the prefab")}: {cueNote}");
        yield return LetGoAll(c);
    }

    /// <summary>
    /// vr.43c: a fast grab slides along the vine with input ignored (<c>Sliding</c>, CharacterVineClimbing.cs:102-127).
    /// The hand grabs the vine as in vr.43 (<see cref="GrabVine"/>), then the slide speed <c>attachVel</c> is poked to
    /// 10. The one hand <see cref="HandPick.One"/> picks (the gripping one) feels the whirr; the other does not.
    /// </summary>
    IEnumerator VineSlideStep()
    {
        var c = Character.localCharacter;
        if (!ClimbHands.RopeHands)
        {
            stepSkip = "Interaction.RopeHandOverHand off";
            yield break;
        }
        // The whirr's haptic is folded into HapticDetail (Full) and keeps its own hidden switch.
        if (!Interact.Haptics.Detailed || !Interact.InteractConfig.Instance.ClimbSurfaceFeel)
        {
            stepSkip = "Interaction.HapticDetail not Full or Interaction.ClimbSurfaceFeel off";
            yield break;
        }
        bool left = VRInput.LeftHanded;
        yield return GrabVine(left);
        if (vineSpot == null || !stepOk)
        {
            yield return LetGoAll(c);
            yield break;
        }
        float mark = CueMark();
        // CharacterVineClimbing.attachVel (CharacterVineClimbing.cs:32, private): Sliding() is |attachVel| > 3.
        Framework.GameMember.Field<CharacterVineClimbing, float>("attachVel")(c.refs.vineClimbing) =
            10f;
        // Only the `left` hand grips the vine.
        bool pick = HandPick.One(left, !left, VRInput.OffHandLeft);
        yield return WaitFor(() => ClimbCues.Since(ClimbCue.Whirr, pick, mark, out _), 1f);
        bool felt = ClimbCues.Since(ClimbCue.Whirr, pick, mark, out float amplitude);
        bool other = ClimbCues.Since(ClimbCue.Whirr, !pick, mark, out _);
        var note = F(
            $"sliding: whirr felt {felt} at {amplitude:0.00} on the {(pick ? "left" : "right")} hand, on the other {other}; shortcut: attachVel poked (a grab moving fast along the vine sets it, CharacterVineClimbing.cs:166)"
        );
        if (!felt)
            Fail("a sliding vine made no whirr: " + note);
        else if (other)
            Fail("the whirr reached both hands: " + note);
        else
            Note(note);
        yield return LetGoAll(c);
    }

    /// <summary>Opens both hands, ends any rope, vine, handle or wall climb, and goes back to the spawn.</summary>
    IEnumerator LetGoAll(Character c)
    {
        Script(true).Grip = 0f;
        Script(false).Grip = 0f;
        yield return Wait(0.5f);
        var d = c.data;
        if (d.isRopeClimbing || d.isVineClimbing || d.currentClimbHandle != null || d.isClimbing)
            c.refs.climbing.StopAnyClimbing();
        WarpToSpawn(c);
        yield return Wait(2f);
        // A body still falling from a vine or rope warp fails the next step's settle (run 33's vr.43b).
        yield return WaitFor(() => c.data.isGrounded, 3f);
        // And the view done settling after the warp, or the next step's settle starts against it (run 40's vr.59).
        yield return WaitFor(() => !Rig.RigDriver.ViewSettling, 3f);
    }
}
