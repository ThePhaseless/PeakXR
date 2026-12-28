using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Interact;
using PeakXR.Inventory;
using PeakXR.Locomotion;
using PeakXR.UI.Common;
using PeakXR.UI.Wheels;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;
using Zorro.Core;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>
/// The <c>vr.1x</c>/<c>vr.20</c> steps: scripted controllers. Nobody can move the real controllers during the run, so
/// <see cref="VRInput.TestOverride"/> replaces both hands right after the sampler, and the rest of the mod (grab,
/// throw, climb, wheels, laser, body slots) sees ordinary tracked hands. Each step proves its effect from the
/// game's own state. Poses are written in tracking space; world targets go through <see cref="VRRig.Origin"/>.
/// </summary>
internal sealed partial class SelfTestRunner
{
    const string AppleFragment = "Apple";

    /// <summary>Items the two-hand step tries, in order; all are two-hand capable in <see cref="ItemHoldTable"/>.</summary>
    static readonly string[] TwoHandItems = { "RopeSpool", "Binoculars", "RopeShooter" };

    HandState scriptLeft;
    HandState scriptRight;
    Vector3 lastLeft;
    Vector3 lastRight;
    Action applyHands;
    readonly HashSet<int> itemsBefore = new();

    /// <summary>The hand steps, after vr.07 on the beach.</summary>
    IEnumerator HandSteps()
    {
        // First: a run filtered to them reaches them straight after the beach, with nothing held or worn yet.
        yield return HandStep("vr.500-arm-poses", 300f, ArmPosesStep("vr.500-arm-poses", null));
        yield return ItemStep(
            "vr.501-arm-poses-held",
            "Compass",
            150f,
            item => ArmPosesStep("vr.501-arm-poses-held", item)
        );
        yield return ItemStep("vr.502-arm-transitions", "Compass", 120f, ArmTransitionsStep);
        yield return HandStep("vr.503-wrist-skin", 90f, WristSkinStep());
        yield return HandStep("vr.654-own-hands-drawn", 40f, OwnHandsDrawnStep());
        yield return HandStep(
            "vr.504-hold-sweep",
            60f + SweepPerItem * SandboxActions.Items.Count,
            HoldSweepStep()
        );
        // Restoring: it holds the head, and turns the arm-swing sprint on and the gesture emotes off.
        yield return Restoring("vr.655-elbow-moves", 90f, ElbowMovesStep());
        // Restoring: the step builds a test prop, which must go after it.
        yield return Restoring("vr.509-free-item-prop", 120f, FreeItemPropStep());
        yield return Restoring("vr.509c-taken-item-caught", 90f, TakenItemCaughtStep());
        // Restoring: vr.610 fills the pockets and vr.613 starts a friend feed, which go after each step.
        yield return Restoring("vr.610-pockets-full-grab", 40f, PocketsFullGrabStep());
        yield return Restoring("vr.613-friend-feed", 25f, FriendFeedStep());
        yield return Restoring("vr.613b-friend-feed-left", 25f, FriendFeedLeftHandedStep());
        yield return HandStep("vr.10-grab-right", 25f, GrabStep(false));
        yield return HandStep("vr.11-grab-left", 25f, GrabStep(true));
        // The controllers through the real sampler, driven from outside (#213); skips with no driver.
        yield return HandStep("vr.650-live-bindings", 600f, LiveBindingsStep());
        yield return HandStep("vr.286-quick-release", 25f, QuickReleaseStep());
        yield return HandStep("vr.287-quick-release-fist", 20f, QuickReleaseFistStep());
        yield return HandStep("vr.288-glow-grab", 45f, HighlightGrabStep());
        yield return HandStep("vr.320-fist-grab-no-use", 25f, FistGrabNoUseStep());
        yield return HandStep("vr.440-fist-food-quiet", 20f, FistFoodQuietStep());
        yield return Restoring("vr.445-regrip-fist-tick", 20f, RegripFistTickStep());
        yield return HandStep("vr.451-slot-yields-to-item", 25f, SlotYieldsToItemStep(false));
        yield return HandStep("vr.451b-slot-yields-stooped", 25f, SlotYieldsToItemStep(true));
        yield return HandStep("vr.12-eat", 30f + EatReachBudget, EatStep());
        // Restoring: it changes Avatar.NeckBack and Avatar.NeckDrop, which go back after it.
        yield return Restoring("vr.626-set-neck", 15f, SetNeckStep());
        yield return HandStep("vr.13-throw", 25f, ThrowCheck());
        yield return HandStep("vr.249-button-throw-aim", 25f, ButtonThrowAimStep());
        yield return HandStep("vr.463-throw-pack", 25f, ThrowPackStep());
        yield return HandStep("vr.14-two-hand", 25f, TwoHandStep());
        yield return HandStep("vr.14b-two-hand-between", 45f, TwoHandBetweenStep());
        // Two hands, two closes each and a pass, each with its waits (#452).
        yield return HandStep("vr.14e-second-hand-surface", 60f, SecondHandSurfaceStep());
        // vr.14e's on-grip join over every item that takes a second hand, in each hand (#452).
        yield return HandStep(
            "vr.14f-second-hand-sweep",
            60f + SecondSweepPerItem * SandboxActions.Items.Count,
            SecondHandSweepStep()
        );
        yield return HandStep("vr.633-hand-lag", 60f, HandLagStep());
        // Restoring: it turns UI.ActionHints and Interaction.RequireTwoHands on, which go back after it.
        // About 140 s of checks; the shot holds that run when it is chosen by name add about 50 s.
        yield return Restoring(
            "vr.14c-second-grip-ring",
            RingHolds ? 240f : 190f,
            SecondGripRingStep()
        );
        yield return HandStep(
            "vr.14d-grip-ring-shots",
            60f,
            GripRingShotsStep("vr.14d-grip-ring-shots", "beach")
        );
        // Restoring: it turns UI.ActionHints on, which goes back after it. Its last part stands at the campfire.
        yield return Restoring("vr.14g-no-second-hand-hint", 110f, NoSecondHandHintStep());
        yield return WarpBack();
        // Restoring: it turns Interaction.RequireTwoHands and UI.ActionHints on, which go back after it.
        yield return Restoring("vr.597-fore-grip", 300f, ForeGripStep());
        // Restoring: it turns UI.HeldItemGauges and UI.ActionHints on, which go back after it (#447).
        yield return Restoring("vr.597b-launcher-rings", 120f, LauncherRingsStep());
        // Restoring: it turns the use block on, which goes back after it.
        yield return Restoring("vr.596-grip-choice", 450f, GripChoiceStep());
        // Restoring: it turns the use block on, which goes back after it, and closes any Book of Bones it opened.
        yield return Restoring("vr.598-book-grips", 420f, BookGripsStep());
        // Restoring: it turns the use block on and holds the body still, which go back after it, and releases the head.
        yield return Restoring("vr.628-step-hands", 240f, StepHandsStep());
        yield return HandStep("vr.15-climb", 40f, ClimbStep());
        yield return HandStep("vr.442-empty-trigger-no-climb", 10f, EmptyTriggerNoClimbStep());
        yield return HandStep("vr.16-snap-turn", 15f, SnapTurnStep());
        // Restoring: it switches Comfort.TurnMode and timeScale, which go back after it.
        yield return Restoring("vr.16b-smooth-turn", 25f, SmoothTurnStep());
        yield return HandStep("vr.17-move", 15f, MoveStep());
        yield return HandStep("vr.18-emote-wheel", 20f, EmoteStep());
        // Restoring: it switches the main hand, the pointer hand, the wheel's page and the gesture emotes, and stops VR,
        // which go back after it (#439).
        yield return Restoring("vr.674-emote-rings", 150f, EmoteRingsStep());
        yield return HandStep("vr.19-laser", Budget(10f), LaserStep());
        yield return HandStep("vr.265-hand-reticle", 85f, HandReticleStep());
        yield return HandStep("vr.265b-reticle-steady", 90f, ReticleSteadyStep());
        yield return HandStep("vr.20-holster", 30f, HolsterStep());
        yield return HandStep("vr.634-belt-hold-look", 40f, BeltLookStep());
        yield return HandStep("vr.450-throw-over-slot", 20f, ThrowOverSlotStep());
        // Restoring: its Chest repeat switches Inventory.SlotLayout, which goes back after it.
        yield return Restoring("vr.601-stow-ghost", 180f, StowGhostStep());
        // Restoring: it switches belt settings, Inventory.PackPanel and the run's id, which go back after it.
        yield return Restoring("vr.671-belt-order", 240f, BeltOrderStep());
        // The pack carry and its panels (#257), each hand in turn. Restoring: vr.29 and vr.32 turn
        // Interaction.ReleaseToDrop off and vr.29 GripMode to Toggle for a part; vr.588 stops VR; vr.590 changes an
        // item's canBackpack and may pass out. They go back after each step.
        yield return Restoring("vr.29-ground-backpack", 90f, GroundBackpackStep());
        yield return Restoring("vr.32-shoulder-stash", 70f, ShoulderStashStep());
        // Restoring: it scripts the head and wears a pack, which go back after it.
        yield return Restoring("vr.442-shoulder-body-ahead", Budget(30f), ShoulderBodyAheadStep());
        // Restoring: it scripts the head and switches Inventory.SlotLayout, which go back after it.
        yield return Restoring("vr.668-belt-body-ahead", Budget(15f), BeltBodyAheadStep());
        // Restoring: 32 releases at spots set from the eyes, with a scripted head and a snap turn (#443).
        yield return Restoring("vr.443-pack-wear-spots", Budget(300f), PackWearSpotsStep());
        yield return HandStep("vr.284-ground-pack-stash", 35f, GroundPackStashStep());
        yield return Restoring("vr.588-pack-carried-panel", 150f, CarriedPanelStep());
        // Restoring: it switches the main hand, the pack settings and an item's canBackpack, which go back after it.
        yield return Restoring("vr.672-belt-pack-slot", 480f, BeltPackSlotStep());
        // Restoring: it switches the main hand and Inventory.BackpackSlot, which go back after it.
        yield return Restoring("vr.670-belt-states", 240f, BeltStatesStep());
        // Restoring: its #253 part turns Inventory.PackPanel off, which goes back after it.
        yield return Restoring("vr.589-pack-ground-panel", 160f, GroundPanelStep());
        yield return Restoring("vr.589b-wheel-pack-far", 30f, WheelPackFarStep());
        yield return Restoring("vr.590-pack-panel-refusals", 260f, PanelRefusalsStep());
        yield return HandStep("vr.591-pack-swap", 50f, PackSwapStep());
        yield return HandStep("vr.594-pack-strap-hold", 120f, StrapHoldStep());
        yield return Restoring("vr.594b-pack-carry-fall", 150f, PackCarryFallStep());
        // Later steps expect no worn pack (the over-the-shoulder slot would claim grips); Player.EmptySlot(3) takes
        // it off (Player.cs:215, GetItemSlot :254).
        Safe(
            "hands.unwear",
            () =>
            {
                var p = Character.localCharacter != null ? Character.localCharacter.player : null;
                if (p != null && !p.backpackSlot.IsEmpty())
                    p.EmptySlot(Optionable<byte>.Some(3));
            }
        );
        yield return BodySteps();
        yield return ItemGestureSteps();
        yield return AffordanceSteps();
        // One slot per mechanics package; each owns its partial file (.Body, .Social, .World, .Comms).
        yield return MovementSteps();
        yield return SocialSteps();
        yield return WorldSteps();
        yield return CommsSteps();
    }

    /// <summary>One scripted-hands step: a clean start (empty hands and hotbar), the body, then a guarded teardown
    /// that lets go and clears the override whether the step passed, failed, threw or timed out.</summary>
    IEnumerator HandStep(string id, float timeout, IEnumerator body) =>
        ScriptedHandsStep(id, timeout, HandSetup(body));

    /// <summary>The shared wrapper of <see cref="HandStep"/> and <see cref="PeakHandStep"/>: <paramref name="setup"/>
    /// starts the hands and runs the body.</summary>
    IEnumerator ScriptedHandsStep(string id, float timeout, IEnumerator setup)
    {
        if (!VRStepRuns(id))
            yield break;
        yield return Run(id, timeout, setup);
        yield return Guard(
            HandsRelease(),
            Now + 5f,
            e =>
                Plugin.Log.LogWarning(
                    $"[selftest] {id} teardown: {(e == null ? "timeout" : e.Message)}"
                )
        );
        EndHands();
        // Nor does it inherit a belt order (#444).
        BodyInventory.Instance.ResetOrder();
        ClosePause();
        // Whatever is still in hand drops as a new world item, which the sweep then removes (the step is already
        // recorded, so DropHeld's own verdict no longer counts).
        yield return Guard(DropHeld(), Now + 4f, _ => { });
        yield return Wait(0.3f);
        Safe("hands.despawn", Despawn);
        Safe("hands.sweep", SweepNewItems);
        Recover();
        yield return Wait(0.5f);
    }

    IEnumerator HandSetup(IEnumerator body)
    {
        Recover();
        ClosePause();
        yield return DropHeld();
        if (!stepOk)
            yield break;
        // Every hand step starts from the same still, recentred stance (SelfTestRunner.Settle.cs).
        // The settle works off what the step before left: a step warning there is true and not this step's (vr.45b, I19).
        StanceJudges.Part = "settle";
        yield return Settle();
        StanceJudges.Part = null;
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (c == null || rig == null || rig.Origin == null || rig.Head == null)
        {
            Fail("no character or rig");
            yield break;
        }
        EmptyHotbar(c);
        SnapshotItems();
        BeginHands();
        // Let the grip and trigger edges see the scripted rest values before anything presses.
        yield return Wait(0.3f);
        yield return body;
    }

    // ---------------------------------------------------------------- steps

    /// <summary>Farthest out (m, level from the eye) a dropped prop may come to rest for a stooped reach.</summary>
    const float PropRestOut = 0.7f;

    /// <summary>Nearest (m, level from the eye) a prop may rest: closer, it lies under the toes, where the stooping
    /// body kicks it (run 49: the hand went to an Apple 5 cm ahead of the eye, and vr.32's was knocked 2.2 m off).</summary>
    const float PropRestIn = 0.35f;

    /// <summary>Where a prop is set down when it rests outside that band: in front of the feet, in a squat's reach.</summary>
    const float PropSetOut = 0.55f;

    /// <summary>Height (m) over the ground a prop is set at: clear of its own collider (8 cm started an Apple inside
    /// the terrain, which it then fell through, run 53), low enough that it drops without bouncing away.</summary>
    const float PropDrop = 0.25f;

    /// <summary>World height of the floor the tracked eye stands on: the head's world height less its tracked
    /// height over the tracking floor.</summary>
    static float TrackedFloorY() => VRRig.Instance.Head.position.y - VRInput.HeadPosition.y;

    /// <summary>
    /// Where a prop for a stooped grab is set down: on the ground <paramref name="outward"/> m ahead of the eye, a
    /// few centimetres up, so it neither falls nor starts inside the body. Run 50: spawned 0.45 m ahead at body
    /// height, the Apple dropped against the body's capsule (the eyes sit 0.2 m ahead of it) and was flung 2.35 m.
    /// </summary>
    static Vector3 GroundAhead(float outward)
    {
        var head = VRRig.Instance.Head;
        // Ground level with the feet, the view's heading first, then 45 degrees either side in turn: run 51's spot
        // ahead was a drop, the Apple came to rest 3 m under the eye and no squat could reach it. The feet are the
        // rig's floor (the eye less its tracked height), not a terrain ray down from the body: run 52 still put
        // every grab target 3.1 m under the eye with the body's terrain ray as the feet.
        float feet = TrackedFloorY();
        var start = Flat(head.forward);
        for (int i = 0; i < 8; i++)
        {
            float yaw = (i + 1) / 2 * 45f * (i % 2 == 0 ? 1f : -1f);
            var ahead = head.position + Quaternion.Euler(0f, yaw, 0f) * start * outward;
            if (
                Terrain(
                    new Vector3(ahead.x, feet + 0.6f, ahead.z),
                    Vector3.down,
                    1.2f,
                    out var ground
                )
                && Mathf.Abs(ground.point.y - feet) <= 0.3f
            )
                return ground.point + Vector3.up * PropDrop;
        }
        var fallback = head.position + start * outward;
        fallback.y = feet + PropDrop;
        return fallback;
    }

    /// <summary>
    /// Waits (up to 2 s) for a dropped prop to stop rolling. One that rests outside <see cref="PropRestIn"/> to
    /// <see cref="PropRestOut"/> out from the eye is set down on the ground <see cref="PropSetOut"/> ahead, as a player
    /// would step to it: the step is the grab, not a chase. Then it is held still (kinematic, named in the note) until
    /// the grab, so the stooping body cannot roll it on. Run 47-54: Apples that rolled 1.0-3.2 m away, under the toes
    /// or on during the stoop failed vr.10, vr.11, vr.32 and vr.47b. A step that wants the prop farther out passes its
    /// own band and set-down distance (vr.460, 1.2 m).
    /// </summary>
    IEnumerator RestWithinReach(
        Item world,
        Vector3 spot,
        float near = PropRestIn,
        float far = PropRestOut,
        float setOut = PropSetOut
    )
    {
        if (world == null || world.rig == null)
            yield break;
        // Past the PropDrop fall (0.23 s) first: just spawned, the prop is still at rest in the air.
        for (float start = Now, end = Now + 2f; Now < end && world != null && world.rig != null; )
        {
            if (Now - start > 0.3f && world.rig.linearVelocity.sqrMagnitude < 0.05f * 0.05f)
                break;
            yield return null;
        }
        if (world == null || world.rig == null)
            yield break;
        var head = VRRig.Instance.Head;
        var outward = world.Center() - head.position;
        outward.y = 0f;
        // Run 53: set 8 cm over the ground the Apple started inside it and fell through, to y -0.83, 2.4 m under the
        // floor; only its level distance was checked, so the hand was sent down after it.
        float under = TrackedFloorY() - world.Center().y;
        world.rig.linearVelocity = Vector3.zero;
        world.rig.angularVelocity = Vector3.zero;
        string how = F($"rested {outward.magnitude:0.00} m out, {-under:0.00} m over the floor");
        if (outward.magnitude < near || outward.magnitude > far || under > 0.3f)
        {
            var ahead = head.position + Flat(head.forward) * setOut;
            if (Terrain(ahead + Vector3.up * 0.5f, Vector3.down, 4f, out var ground))
                ahead = ground.point + Vector3.up * PropDrop;
            else
                ahead = spot;
            world.rig.position = ahead;
            world.transform.position = ahead;
            how += F($", set down {setOut:0.00} m ahead");
            yield return Wait(0.6f);
            if (world != null)
                how += F($", now at {world.Center()}");
        }
        if (world != null && world.rig != null)
        {
            // Run 54: accepted where it rested, the Apple rolled 1 m on during the stoop. Held still from here to
            // the grab; the pickup takes it out of the world anyway.
            world.rig.linearVelocity = Vector3.zero;
            world.rig.angularVelocity = Vector3.zero;
            world.rig.isKinematic = true;
            Note($"{world.name} {how}; shortcut: held still (kinematic) from here to the grab");
        }
        yield return Wait(0.2f);
    }

    /// <summary>vr.10 / vr.11: the player stoops (<see cref="ReachDown"/>), a hand reaches an Apple on the ground and
    /// grips; the game equips it in that hand (<c>CharacterData.currentItem</c>, CharacterData.cs:418). Standing up
    /// with it, a slow release keeps it unless <c>Interaction.ReleaseToDrop</c>.</summary>
    IEnumerator GrabStep(bool left)
    {
        var c = Character.localCharacter;
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        if (apple == null)
        {
            Fail("no Apple item");
            yield break;
        }
        var spot = GroundAhead(PropSetOut);
        if (!SandboxActions.SpawnItemAt(apple, spot))
        {
            Fail(SandboxActions.LastMessage);
            yield break;
        }
        var go = SandboxActions.LastSpawned;
        spawned.Add(go);
        var world = go != null ? go.GetComponent<Item>() : null;
        yield return Wait(0.4f);
        if (world == null)
        {
            Fail("spawned Apple has no Item");
            yield break;
        }
        yield return RestWithinReach(world, spot);
        var last = world.Center();
        yield return ReachDown(
            left,
            () =>
            {
                if (world != null)
                    last = world.Center();
                return last;
            },
            0.6f
        );
        if (OverReach(left) is { } far)
        {
            Fail(far);
            yield break;
        }
        bool crouched = c.data.isCrouching;
        yield return GripTo(left, 1f, 0.1f);
        yield return WaitFor(() => Holding(apple), 3f);
        if (!Holding(apple))
        {
            // Name the stage: where the hand is against the Apple, the eye's line to it, and the grip's own verdict.
            var hand = VRRig.Instance.Hand(left).position;
            var eye = VRRig.Instance.Head.position;
            var near = world != null ? world.Center() : last;
            bool sight = !Physics.Linecast(
                eye,
                Vector3.MoveTowards(near, eye, 0.05f),
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            );
            Fail(
                F(
                    $"not picked up within 3 s: hand {Vector3.Distance(hand, near):0.00} m from the Apple, eye {Vector3.Distance(eye, near):0.00} m (clear line {sight}), stooped {headDrop:0.00} m, crouched {crouched}; {PeakXR.Interact.PhysicalInteraction.LastGripNote}"
                )
            );
            yield break;
        }
        yield return null;
        yield return null;
        var pose = PoseOf(c);
        var notes = new List<string>
        {
            F(
                $"stooped {headDrop:0.00} m (crouched {crouched}), holding {HeldItem().name}, LocalHold left {LocalHold.ItemInLeftHand}, pose left {pose.ItemInLeftHand}"
            ),
        };
        var fails = new List<string>();
        if (LocalHold.ItemInLeftHand != left || pose.ItemInLeftHand != left)
            fails.Add($"item not in the {(left ? "left" : "right")} hand");
        yield return ShotAt(left ? "vr-11-grab-left" : "vr-10-grab-right", HeldItem().Center());

        yield return StandUp(left);
        if (!Holding(apple))
            fails.Add("standing up dropped it");
        yield return GripTo(left, 0f, 0.4f);
        yield return Wait(1f);
        bool dropExpected = InteractConfig.Instance.ReleaseToDrop;
        bool held = Holding(apple);
        notes.Add($"after a slow release held {held} (ReleaseToDrop {dropExpected})");
        if (held == dropExpected)
            fails.Add(dropExpected ? "slow release did not drop" : "slow release dropped it");
        Conclude(fails, notes);
    }

    /// <summary>vr.12: the hand holding an Apple, steered to the mouth point (<see cref="MouthGesture.MouthPoint"/>),
    /// eats it: the game's <c>Item.Consume</c> RPC stamps <c>CharacterData.lastConsumedItem</c> (Item.cs:1096,
    /// CharacterData.cs:170). The gesture reads the tracked grip; the note also gives the physics item's closest
    /// approach, which the holder's own head collider keeps away from the mouth. Eating must also move the status the
    /// item changes (<see cref="StatusEffect"/>) the right way, so the step sets that status first.</summary>
    IEnumerator EatStep()
    {
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        yield return GiveAndHold(apple);
        if (!stepOk)
            yield break;
        yield return EatHeld();
        yield return EatReach();
    }

    /// <summary>Foods vr.12's natural approach tries: the Apple and the big ones whose box reached the mouth from the
    /// chest-high hold (#229's sweep, gap 0.000).</summary>
    static readonly string[] EatReachFoods =
    {
        AppleFragment,
        "ScoutCookies",
        "Item_Coconut_half",
        "Item_Honeycomb",
        "Mandrake",
        "EggTurkey",
        "MedicinalRoot",
        "Clusterberry_UNUSED",
    };

    /// <summary>Seconds one food may take in <see cref="EatReach"/>, give to release: with the chest-high window and
    /// the by-edge rest, about 8 s when the give is quick.</summary>
    const float EatReachItemBudget = 11f;

    /// <summary>Seconds <see cref="EatReach"/> may take: every food at two item scales.</summary>
    const float EatReachBudget = 2f * 8 * EatReachItemBudget + LowHandBudget;

    /// <summary>Seconds <see cref="LowHandPull"/> adds to the one food that runs it.</summary>
    const float LowHandBudget = 5f;

    /// <summary>What <see cref="LowHandPull"/> saw, null until a food got into its state.</summary>
    string lowHandNote;

    /// <summary>
    /// vr.12's second half (#229 review, #258): each food brought up the natural way, by the food itself, from the vr.504
    /// chest-high hold, the use kept from the game as in vr.504 (<see cref="SelfTestInputPatch.BlockUse"/>). At the set
    /// <c>Interaction.HeldItemScale</c> and at game size, each food is classed by its grip-to-middle lead
    /// (<see cref="HeadUseReach.ByEdge"/>). Food the hand rule keeps fails if it eats from the chest-high hold (#229) or
    /// if its eat did not start with its middle at the mouth; a near-edge hold that leaves the hand outside the rule is
    /// flagged. Food measured by its edge passes when it eats with its near edge at the lips, from the chest-high hold or
    /// at the approach's first near-edge crossing, and fails otherwise. Logs the hand's distance from the eyes at each
    /// hold, and how far the middle and far end are from the mouth when the hand first comes inside
    /// <see cref="HeadUseReach.FoodEnter"/>.
    /// </summary>
    IEnumerator EatReach()
    {
        if (!stepOk || !InteractConfig.Instance.EatAtMouth || !VRInput.HeadTracked)
            yield break;
        var c = Character.localCharacter;
        if (HeldItem() != null)
            yield return Guard(SweepRelease(c), Now + 5f, _ => { });
        Plugin.Settings.TryGetEntry<float>("Interaction", "HeldItemScale", out var scale);
        float set = scale != null ? scale.Value : AvatarConfig.DefaultHeldItemScale;
        var fails = new List<string>();
        var nearShort = new List<string>();
        var byEdge = new List<string>();
        int tried = 0;
        lowHandNote = null;
        SelfTestInputPatch.BlockUse = true;
        // A vr.504 cut off by its time leaves this on: no vr.504 traces from these holds.
        sweepSampling = false;
        try
        {
            foreach (float s in set < 1f && scale != null ? new[] { set, 1f } : new[] { set })
            {
                if (scale != null)
                    scale.Value = s;
                foreach (var food in EatReachFoods)
                {
                    var prefab = FindItem(SandboxActions.Items, food);
                    if (prefab == null)
                    {
                        Plugin.Log.LogInfo($"[selftest] vr.12 reach {food}: not in the database");
                        continue;
                    }
                    tried++;
                    yield return Guard(
                        EatReachItem(prefab, s, fails, nearShort, byEdge),
                        Now + EatReachItemBudget + (lowHandNote == null ? LowHandBudget : 0f),
                        e =>
                            fails.Add(
                                F(
                                    $"{prefab.name} x{s:0.00}: {(e == null ? "over its time" : e.Message)}"
                                )
                            )
                    );
                    FreeTurn(true);
                    FreeTurn(false);
                    if (HeldItem() != null)
                        yield return Guard(SweepRelease(c), Now + 5f, _ => { });
                }
            }
        }
        finally
        {
            SelfTestInputPatch.BlockUse = false;
            if (scale != null)
                scale.Value = set;
        }
        string tally = F(
            $"reach: {tried - fails.Count} of {tried} food holds ate with the middle at the mouth, or by their edge at the lips for the {byEdge.Count} too big for the hand rule ({HeadUseReach.FoodEnter:0.00} m){(byEdge.Count > 0 ? ": " + string.Join(", ", byEdge) : "")}; per food on the 'vr.12 reach' lines"
        );
        if (lowHandNote != null)
            tally += "; " + lowHandNote;
        else if (!Setting("Interaction", "TriggerEats", false))
            fails.Add(
                "no food reached the mouth from a hand held too low, so 'Raise your hand' is unproven"
            );
        // Flagged, not failed: the pass pose is the upper bound, the near-edge hold the open question (#229).
        if (nearShort.Count > 0)
            tally += F($"; near edge at the lips refused for {string.Join(", ", nearShort)}");
        if (fails.Count > 0)
            Fail(tally + ": " + string.Join("; ", fails));
        else
            stepNote = (stepNote != null ? stepNote + "; " : "") + tally;
    }

    /// <summary>How far from the eyes <see cref="EatReachItem"/> backs the hand off at most, real metres: about a
    /// straight arm's reach from the eyes.</summary>
    const float EatReachArm = 0.7f;

    /// <summary>One food of <see cref="EatReach"/> at item scale <paramref name="scale"/>; a food measured by its edge
    /// is added to <paramref name="byEdgeFoods"/>.</summary>
    IEnumerator EatReachItem(
        Item prefab,
        float scale,
        List<string> fails,
        List<string> nearShort,
        List<string> byEdgeFoods
    )
    {
        string label = F($"{prefab.name} x{scale:0.00}");
        if (!SandboxActions.GiveItem(prefab))
        {
            fails.Add($"{label}: not given ({SandboxActions.LastMessage})");
            yield break;
        }
        yield return WaitFor(() => Holding(prefab), 5f);
        // LocalHold.ItemInLeftHand is current one Update after the give (GiveAndHold).
        yield return null;
        var item = HeldItem();
        var rig = VRRig.Instance;
        if (item == null || !Holding(prefab) || rig == null || rig.Head == null)
        {
            fails.Add($"{label}: not in hand");
            yield break;
        }
        spawned.Add(item.gameObject);
        bool left = LocalHold.ItemInLeftHand;
        yield return GripTo(left, 1f, 0.1f);
        // The product's class (HeldGestures.EatHandToEyes): the lead is hand-local, so any pose reads it.
        var grip = rig.Hand(left);
        float lead = Rig.RealScale.Real(
            Vector3.Distance(
                Interact.Physical.HeldGestures.ItemMiddle(item, grip, left),
                grip.position
            )
        );
        bool byEdge = HeadUseReach.ByEdge(lead);
        string cls = F($"lead {lead:0.000} m, by edge {byEdge}");
        if (byEdge)
            byEdgeFoods.Add(label);
        // vr.504's chest-high hold: fingers ahead, thumb up.
        HeadFrame(out var head, out var forward, out var right);
        HoldTurn(left, HandLook(forward, Vector3.up));
        yield return MoveTrack(
            left,
            head + forward * 0.35f + Vector3.down * 0.35f + right * (left ? -0.18f : 0.18f),
            0.4f
        );
        // A move then a rest long enough for the mouth dwell: a big food with its edge at the lips eats here (#258),
        // a smaller one must not (#229).
        bool ateChest = false;
        float chestHand = -1f;
        float chestEnd = Now + SelfUseDwell.MouthDwell + 0.3f;
        while (Now < chestEnd && HeldItem() == item)
        {
            if (PhysicalInteraction.PrimaryAtMouth)
            {
                ateChest = true;
                chestHand = Interact.Physical.HeldGestures.HandToEyes(left);
                break;
            }
            yield return null;
        }
        // Read after the window: the rig hand lags MoveTrack's last step by a frame.
        var chestGrip = rig.Hand(left);
        bool chestEdge = NearEdgeAtMouth(
            item,
            chestGrip,
            left,
            Interact.Physical.HeldGestures.ItemMiddle(item, chestGrip, left),
            Interact.Physical.HeldGestures.OwnMouth(rig.Head)
        );
        if (ateChest)
        {
            string chest = byEdge
                ? F(
                    $"{label}: eat started from the chest-high hold with the near edge at the lips {chestEdge}, hand {chestHand:0.000} m (by its edge); {cls}"
                )
                : F(
                    $"{label}: ate from the chest-high hold, hand {chestHand:0.000} m, near edge at the lips {chestEdge} (#229); {cls}"
                );
            Plugin.Log.LogInfo("[selftest] vr.12 reach " + chest);
            if (!byEdge)
                fails.Add(chest);
            yield break;
        }
        if (lowHandNote == null && !byEdge)
            yield return LowHandPull(item, left, label, fails);
        // The big foods' boxes are at the lips already from the chest (14 of 16 holds latched the start pose's
        // 0.527 m): back the hand off along the line from the mouth until the near edge leaves them, at most to
        // arm's length, so the approach crosses the natural hold.
        float backEnd = Now + 1.5f;
        bool nearClear = false;
        while (Now < backEnd && HeldItem() == item)
        {
            var hand = rig.Hand(left);
            var mouth = Interact.Physical.HeldGestures.OwnMouth(rig.Head);
            nearClear = !NearEdgeAtMouth(
                item,
                hand,
                left,
                Interact.Physical.HeldGestures.ItemMiddle(item, hand, left),
                mouth
            );
            if (nearClear || Interact.Physical.HeldGestures.HandToEyes(left) >= EatReachArm)
                break;
            ApproachHand(
                left,
                rig.Origin.InverseTransformPoint(
                    hand.position + (hand.position - mouth).normalized * 0.3f
                )
            );
            yield return null;
        }
        float startAt = Interact.Physical.HeldGestures.HandToEyes(left);
        float nearAt = -1f;
        float enterMid = -1f;
        float enterFar = -1f;
        bool ate = false;
        float end = Now + 4f;
        // A food by its edge never cleared of the lips rests where the back-off left it.
        while ((nearClear || !byEdge) && Now < end && HeldItem() == item)
        {
            var hand = rig.Hand(left);
            var middle = Interact.Physical.HeldGestures.ItemMiddle(item, hand, left);
            // Read before this frame's step, so hand, middle and mouth are of the same pose.
            float d = Interact.Physical.HeldGestures.HandToEyes(left);
            var mouth = Interact.Physical.HeldGestures.OwnMouth(rig.Head);
            // Only a crossing counts: a box at the lips from the start says nothing of where it got there.
            if (nearClear && nearAt < 0f && NearEdgeAtMouth(item, hand, left, middle, mouth))
                nearAt = d;
            if (enterMid < 0f && d <= HeadUseReach.FoodEnter)
            {
                enterMid = Rig.RealScale.Real(Vector3.Distance(middle, mouth));
                enterFar = Interact.Physical.HeldGestures.OwnMouthGap(hand, left, mouth);
            }
            if (PhysicalInteraction.PrimaryAtMouth)
            {
                ate = true;
                break;
            }
            // A food by its edge stops at its edge at the lips.
            if (byEdge && nearAt >= 0f)
                break;
            ApproachHand(left, MouthGoal(left, middle));
            yield return null;
        }
        if (byEdge)
        {
            float restEnd = Now + SelfUseDwell.MouthDwell + 1f;
            while (!ate && Now < restEnd && HeldItem() == item)
            {
                ate = PhysicalInteraction.PrimaryAtMouth;
                yield return null;
            }
            float at = Interact.Physical.HeldGestures.HandToEyes(left);
            // The product's contact: the box's nearest point within the mouth zone, which the crossing may not be.
            float gap = Interact.Physical.HeldGestures.OwnMouthGap(
                rig.Hand(left),
                left,
                Interact.Physical.HeldGestures.OwnMouth(rig.Head)
            );
            string edge = F(
                $"{label}: edge at the lips {(ate ? "ate" : "did not eat")}, hand {at:0.000} m (by its edge), nearest point {gap:0.000} m from the mouth, {(nearClear ? F($"crossed with the hand at {nearAt:0.000} m") : F($"never clear of the lips, backed off to {startAt:0.000} m"))}; {cls}"
            );
            Plugin.Log.LogInfo("[selftest] vr.12 reach " + edge);
            if (!ate)
                fails.Add(edge);
            yield break;
        }
        float rest = Interact.Physical.HeldGestures.HandToEyes(left);
        // Never clear of the lips: the natural hold is farther out than the start, itself past the hand rule.
        bool nearRefused = nearClear
            ? nearAt > HeadUseReach.FoodEnter
            : startAt > HeadUseReach.FoodEnter;
        string near = nearClear
            ? F($"with the hand at {nearAt:0.000} m")
            : F(
                $"already with the hand at {startAt:0.000} m, as far as the arm backed off (the drawn box is that big)"
            );
        string line = F(
            $"{label}: eat {(ate ? "started" : "did not start")}, hand from the eyes {rest:0.000} m with the middle at the mouth; near edge at the lips {near}{(nearRefused ? " (refused there)" : "")}; with the hand at {HeadUseReach.FoodEnter:0.00} m the middle is {enterMid:0.000} m and the far end {enterFar:0.000} m from the mouth (-1: never); {cls}"
        );
        Plugin.Log.LogInfo("[selftest] vr.12 reach " + line);
        if (!ate)
            fails.Add(line);
        else if (nearRefused)
            nearShort.Add(label);
    }

    /// <summary>
    /// The food at the mouth from a hand too low to eat (#229), told over the food that the hand has to come up. From the
    /// chest-high hold the hand comes in to just past the eat's reach, inside <see cref="ReachNudge.Band"/>, and rests: the
    /// plate comes on its own. Once that is gone, a trigger pull brings it back, and nothing is eaten, with the use let
    /// through to the game. Does nothing for a food that is not at the mouth there.
    /// </summary>
    IEnumerator LowHandPull(Item item, bool left, string label, List<string> fails)
    {
        var rig = VRRig.Instance;
        var chest = Script(left).Position;
        var eyes = VRInput.HeadPosition;
        const float Out = (HeadUseReach.FoodEnter + ReachNudge.Band) / 2f;
        yield return MoveTrack(left, eyes + (chest - eyes).normalized * Out, 0.2f);
        yield return null;
        float gap = Interact.Physical.HeldGestures.OwnMouthGap(
            rig.Hand(left),
            left,
            Interact.Physical.HeldGestures.OwnMouth(rig.Head)
        );
        float reach = Interact.Physical.HeldGestures.HandToEyes(left);
        if (
            gap > new MouthGesture().Radius
            || reach <= HeadUseReach.FoodEnter
            || reach >= ReachNudge.Band
            || !Interact.Physical.ItemGestures.TriggerRefused(item)
        )
        {
            yield return MoveTrack(left, chest, 0.2f);
            yield break;
        }
        bool Told() =>
            CoachPlate(left, out var plate)
            && plate.Text == HintText.RaiseHand
            && plate.Alpha > 0.5f
            && Mathf.Min(
                Vector3.Distance(plate.Anchor, item.transform.position),
                Vector3.Distance(plate.Anchor, item.Center())
            ) <= 0.1f;
        string Seen() =>
            CoachPlate(left, out var plate)
                ? F(
                    $"'{plate.Text.Replace('\n', '/')}' {Vector3.Distance(plate.Anchor, item.Center()):0.00} m from the food's middle"
                )
                : "no plate";
        string what = F(
            $"{label} {gap:0.00} m from the mouth, the hand {reach:0.000} m from the eyes"
        );
        yield return WaitFor(Told, SelfUseDwell.MouthDwell + 0.7f);
        if (!Told())
            fails.Add($"{what}: at rest, no 'Raise your hand' over the food ({Seen()})");
        yield return WaitFor(() => !CoachPlate(left, out _), ReachNudge.Show + 0.5f);
        yield return WaitFor(() => PhysicalInteraction.FistSettled(left), 1f);
        UI.Affordances.Affordance.ResetGate();
        bool told = false;
        bool ate = false;
        SelfTestInputPatch.BlockUse = false;
        try
        {
            Script(left).TriggerTouch = true;
            Script(left).Trigger = 1f;
            for (float end = Now + 0.4f; Now < end && HeldItem() == item; )
            {
                yield return null;
                told |= item != null && Told();
                ate |= item == null || item.isUsingPrimary || item.castProgress > 0f;
            }
            ate |= HeldItem() != item;
            if (!told || ate)
                fails.Add(
                    $"{what}: the trigger {(ate ? "ate it" : "brought no 'Raise your hand' over it")} ({Seen()})"
                );
        }
        finally
        {
            Script(left).Trigger = 0f;
            Script(left).TriggerTouch = false;
            SelfTestInputPatch.BlockUse = true;
        }
        lowHandNote = $"'Raise your hand' over {what}, at rest and on the trigger, nothing eaten";
        yield return MoveTrack(left, chest, 0.2f);
    }

    /// <summary>
    /// The natural hold of <see cref="EatReachItem"/>: the food's drawn box reaches the mouth along the line from its
    /// middle, so its near edge is at the lips with the rest of it between hand and mouth (#229 review).
    /// </summary>
    static bool NearEdgeAtMouth(Item item, Transform hand, bool left, Vector3 middle, Vector3 mouth)
    {
        var info = HeldItemPoints.Info(item);
        if (info == null)
            return false;
        var mid = (info.BoundsMin + info.BoundsMax) * 0.5f;
        var half = (info.BoundsMax - info.BoundsMin) * 0.5f;
        var toMouth = mouth - middle;
        var dir = toMouth.normalized;
        // The box's reach towards the mouth: each half axis as the hand carries it, projected on the line.
        float reach = 0f;
        for (int i = 0; i < 3; i++)
        {
            var axis = Vector3.zero;
            axis[i] = half[i];
            if (HeldItemPoints.World(item, hand, left, mid + axis, out var p))
                reach += Mathf.Abs(Vector3.Dot(p - middle, dir));
        }
        return toMouth.magnitude <= reach;
    }

    /// <summary>The eater's own status before and after the last <see cref="EatHeld"/> (x, z).</summary>
    Vector3 eatenHunger;

    /// <summary>The body of vr.12 for the item already in hand (also the mp test's <c>eat</c>).</summary>
    IEnumerator EatHeld()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var item = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        yield return GripTo(left, 1f, 0.1f);

        // God mode locks statuses (Character.statusesLocked blocks SubtractStatus, CharacterAfflictions.cs:886) and
        // clears statuses on its tick, so eating could not change anything: lift it and set the status the game's way
        // (SetStatus, CharacterAfflictions.cs:632). Run puts god mode back if the step ends early.
        var afflictions = c.refs.afflictions;
        bool measured = StatusEffect(item, out var status, out float change);
        bool god = SandboxActions.GodMode;
        string eaten = item.name;
        if (measured)
        {
            if (god)
                SandboxActions.SetGodMode(false);
            // Room to move: a restore from the middle, an added status from zero.
            afflictions.SetStatus(status, change < 0f ? 0.5f : 0f);
        }
        float before = afflictions.GetCurrentStatus(status);
        float consumedBefore = c.data.lastConsumedItem;
        int usesBefore = UsesLeft(item);
        // The item's own use time after up to 3 s bringing it to the mouth.
        float useTime = GameTiming.UseSeconds(item);
        float end = Now + GameTiming.Budget(useTime, 3f);
        float best = float.MaxValue;
        float bestItem = float.MaxValue;
        float handEyes = float.MaxValue;
        float progress = 0f;
        bool shot = false;
        var goal = MouthGesture
            .MouthPoint(
                VRInput.HeadPosition.N(),
                VRInput.HeadRotation.N(),
                MouthGesture.DefaultOffset
            )
            .U();
        while (!Bitten(c, item, consumedBefore, usesBefore) && Now < end)
        {
            if (item == null || c.data.currentItem != item)
                break;
            var mouth = MouthGesture
                .MouthPoint(
                    rig.Head.position.N(),
                    rig.Head.rotation.N(),
                    MouthGesture.DefaultOffset
                )
                .U();
            best = Mathf.Min(best, Vector3.Distance(mouth, rig.Hand(left).position));
            bestItem = Mathf.Min(bestItem, Vector3.Distance(mouth, item.Center()));
            handEyes = Mathf.Min(handEyes, Interact.Physical.HeldGestures.HandToEyes(left));
            var at = Script(left).Position;
            SetHand(left, HandScript.Approach(at.N(), goal.N(), 1.5f, Time.unscaledDeltaTime).U());
            progress = Mathf.Max(progress, item.castProgress);
            if (!shot && progress > 0.3f)
            {
                shot = true;
                // The item is at the mouth, under the eye: back off to frame the hand and the item.
                yield return ShotAt("vr-12-eat", item.Center(), 0.45f);
                continue;
            }
            yield return null;
        }
        yield return Wait(0.5f);
        float after = afflictions.GetCurrentStatus(status);
        eatenHunger = new Vector3(before, 0f, after);
        if (god)
            SandboxActions.SetGodMode(true);
        float moved = (after - before) * Mathf.Sign(change);
        // Room the status has in the change's direction (statuses stay within 0..1).
        float room = change < 0f ? before : 1f - before;
        var note =
            $"grip closest {best:0.00} m to the mouth (item {bestItem:0.00} m), hand {handEyes:0.00} m from the eyes, use progress {progress:0.00} of {useTime:0.0} s, "
            + $"{status} {before:0.00} -> {after:0.00} (item changes it by {change:+0.00;-0.00})"
            + (usesBefore > 0 ? $", uses {usesBefore} -> {UsesLeft(item)}" : "");
        if (!Bitten(c, item, consumedBefore, usesBefore))
            Fail("not eaten: " + note);
        else if (!measured)
            Fail(
                $"{eaten} carries no status action (Action_RestoreHunger, Action_ModifyStatus), nothing to measure: "
                    + note
            );
        // Half the amount: statuses creep between the reads, and the start value caps a large change.
        else if (moved < Mathf.Min(Mathf.Abs(change), room) * 0.5f)
            Fail($"eaten but {status} did not change: " + note);
        else
            stepNote = "eaten; " + note;
    }

    /// <summary>The status eating <paramref name="item"/> changes and by how much: Hunger first (food runs
    /// <c>Action_RestoreHunger</c>, Action_RestoreHunger.cs:7, or <c>Action_ModifyStatus</c> on Hunger, the game's
    /// default food script, Item.cs:1138-1141), else the largest <c>Action_ModifyStatus</c> (Action_ModifyStatus.cs:12).
    /// Skeleton-only changes are skipped. False when the item changes no status.</summary>
    static bool StatusEffect(
        Item item,
        out CharacterAfflictions.STATUSTYPE status,
        out float change
    )
    {
        status = CharacterAfflictions.STATUSTYPE.Hunger;
        change = 0f;
        foreach (var r in item.GetComponents<Action_RestoreHunger>())
            change -= r.restorationAmount;
        var modifies = item.GetComponents<Action_ModifyStatus>();
        foreach (var m in modifies)
            if (!m.ifSkeleton && m.statusType == CharacterAfflictions.STATUSTYPE.Hunger)
                change += m.changeAmount;
        if (change != 0f)
            return true;
        foreach (var m in modifies)
        {
            if (!m.ifSkeleton && Mathf.Abs(m.changeAmount) > Mathf.Abs(change))
            {
                status = m.statusType;
                change = m.changeAmount;
            }
        }
        return change != 0f;
    }

    /// <summary>Where the last <see cref="ThrowHeld"/> came to rest; null when it did not land.</summary>
    Vector3? lastLanding;

    /// <summary>vr.463 (#117): a hard swing throws a backpack. The game sends one with no velocity
    /// (CharacterItems.cs:268-272), so at the hand throw's charge 0 it only dropped at the feet.</summary>
    IEnumerator ThrowPackStep()
    {
        Item pack = null;
        foreach (var it in SandboxActions.Items)
        {
            if (it is Backpack b && b.backpackType == BackpackSlot.BackpackType.Backpack)
                pack = it;
        }
        var c = Character.localCharacter;
        if (pack == null)
        {
            Fail("no Backpack in the item database");
            yield break;
        }
        // Not GiveItem: GameUtils' give calls Item.Interact (GameUtils.cs:270), and a Backpack's opens its wheel
        // (Backpack.cs:32), leaving it on the ground. Wear is the plain pickup into Player.backpackSlot (Backpack.cs:51).
        if (c.player.backpackSlot.IsEmpty())
        {
            if (!SandboxActions.SpawnItemAt(pack, GroundAhead(PropSetOut)))
            {
                Fail(SandboxActions.LastMessage);
                yield break;
            }
            spawned.Add(SandboxActions.LastSpawned);
            yield return Wait(0.5f);
            SandboxActions.LastSpawned.GetComponent<Backpack>().Wear(c);
            yield return Until(
                () => !c.player.backpackSlot.IsEmpty(),
                3f,
                "the backpack was not worn"
            );
            if (!stepOk)
                yield break;
        }
        // The pack slot is what the game equips it from (Backpack.cs:114, CharacterItems.EquipSlot refuses it only on a
        // lit rocket pack, :484). A pack in the hand throws; on the back it does not.
        c.refs.items.EquipSlot(Optionable<byte>.Some(3));
        yield return Until(
            () => c.data.currentItem is Backpack,
            2f,
            "the worn pack did not come to the hand"
        );
        if (!stepOk)
            yield break;
        ushort id = HeldItem().itemID;
        yield return null;
        yield return ThrowHeld();
        var thrown = NewItem(id);
        if (thrown != null)
            spawned.Add(thrown.gameObject);
    }

    /// <summary>The MP throw for the item already in hand: vr.13's swing along the head's level forward.</summary>
    IEnumerator ThrowHeld()
    {
        var c = Character.localCharacter;
        lastLanding = null;
        var held = HeldItem();
        ushort heldId = held.itemID;
        bool left = LocalHold.ItemInLeftHand;
        float multiplier = held.throwForceMultiplier;
        yield return GripTo(left, 1f, 0.1f);

        // The same in-reach swing as vr.13 (beside the ear to 0.6 m ahead of the eyes); the old arc ended about 1 m
        // from the shoulder.
        ThrowArc(left, out var windup, out var release);
        yield return MoveTrack(left, windup, 0.4f);
        yield return Wait(0.3f);
        SnapshotItems();

        float hipSpeed = c.refs.hip != null ? c.refs.hip.Rig.linearVelocity.magnitude : 0f;
        float clamp = hipSpeed + 0.5f * c.refs.items.maxThrowForce * multiplier;
        var from = c.Center;
        int launches = InteractPatches.Dropping.Launches;
        // The swing, watching every frame for the thrown instance so the contact probe is on before it lands (vr.13).
        Item thrown = null;
        ThrowProbe probe = null;
        // Online A's copy is moved by the master's sync and need not raise a contact (#117), so the flight's end is
        // also read from its height over the ground.
        Vector3? touchdown = null;
        Vector3 flewFrom = default;
        float thrownAt = float.PositiveInfinity;
        // Past the release, which can start under the height; along the whole frame's travel, because 20 m/s skips it.
        void WatchTouchdown()
        {
            if (touchdown != null || thrown == null)
                return;
            var at = thrown.Center();
            var moved = at - flewFrom;
            if (
                Now - thrownAt >= TouchdownFrom
                && (
                    Terrain(at, Vector3.down, TouchdownHeight, out var under)
                    || Terrain(
                        flewFrom + Vector3.down * TouchdownHeight,
                        moved,
                        moved.magnitude,
                        out under
                    )
                )
            )
                touchdown = under.point;
            flewFrom = at;
        }
        var swing = SwingRelease(left, windup, release);
        float end = Now + 2.5f;
        bool swinging = true;
        while (Now < end && (swinging || thrown == null))
        {
            if (swinging)
                swinging = swing.MoveNext();
            if (thrown == null && (thrown = NewItem(heldId)) != null)
            {
                probe = (
                    thrown.rig != null ? thrown.rig.gameObject : thrown.gameObject
                ).AddComponent<ThrowProbe>();
                probe.Thrower = c;
                probe.Since = Now;
                thrownAt = Now;
                flewFrom = thrown.Center();
            }
            yield return null;
        }
        if (thrown == null)
        {
            Fail(
                HeldItem() != null
                    ? "item still in hand after the swing"
                    : "no thrown " + held.name + " in the world"
            );
            yield break;
        }
        float seen = 0f;
        for (int i = 0; i < 5 && thrown != null; i++)
        {
            if (thrown.rig != null)
                seen = Mathf.Max(seen, thrown.rig.linearVelocity.magnitude);
            WatchTouchdown();
            yield return null;
        }
        // The launch this client sent (#117): online, A's copy of the item is the master's, whose speed comes late.
        bool sent = InteractPatches.Dropping.Launches != launches;
        float launch = sent ? InteractPatches.Dropping.LastLaunch.magnitude : seen;
        for (float shotAt = Now + 0.25f; Now < shotAt; )
        {
            WatchTouchdown();
            yield return null;
        }
        // Follows the apple to the capture frame from 1 m: aimed where it was at the call, it had moved on by the capture.
        yield return ShotFollowing(
            "vr-13-throw",
            () => thrown != null ? thrown.Center() : HandsMid(),
            1f
        );
        float still = 0f;
        end = Now + 5f;
        while (thrown != null && Now < end && still < 0.3f)
        {
            float speed = thrown.rig != null ? thrown.rig.linearVelocity.magnitude : 0f;
            still = speed < 0.2f ? still + Time.unscaledDeltaTime : 0f;
            WatchTouchdown();
            yield return null;
        }
        if (thrown == null)
        {
            Fail($"thrown {held.name} vanished (launch {launch:0.0} m/s)");
            yield break;
        }
        var landed = thrown.Center();
        lastLanding = landed;
        float distance = Vector2.Distance(
            new Vector2(from.x, from.z),
            new Vector2(landed.x, landed.z)
        );
        // The clamp bounds the flight, which ends at the first contact; a roll down the slope after it is not the
        // throw's (#117: a flag touched down and slid on to 46.6 m), as in vr.13's ThrowReport.
        bool contact = probe != null && probe.Hit && !probe.OwnBody;
        var flightEnd =
            contact ? probe.Point
            : touchdown is { } down ? down
            : landed;
        float flight = Vector2.Distance(
            new Vector2(from.x, from.z),
            new Vector2(flightEnd.x, flightEnd.z)
        );
        float range = SelfTestChecks.MaxThrowRange(
            clamp,
            from.y - flightEnd.y + 1f,
            Physics.gravity.magnitude
        );
        string firstContact =
            contact ? F($"first contact {probe.Collider} {flight:0.0} m out")
            : touchdown != null
                ? F(
                    $"no contact on this copy, first {TouchdownHeight:0.0} m over the ground {flight:0.0} m out"
                )
            : "no contact seen";
        var note = F(
            $"landed {distance:0.0} m away, flew {flight:0.0} m ({firstContact}), launch {launch:0.0} m/s {(sent ? "sent" : "seen")} ({seen:0.0} m/s seen on this copy, clamp {clamp:0.0}), max range {range:0.0} m"
        );
        if (probe != null)
            Destroy(probe);
        if (distance < 2f)
            Fail("throw too short: " + note);
        else if (launch > clamp * 1.1f + 0.5f || flight > range + 1f)
            Fail("throw beyond the vanilla clamp: " + note);
        else
            stepNote = note;
    }

    /// <summary>A thrown item's centre this near the ground (m) has come down: its flight ends here when no contact
    /// shows, and a roll down the slope after it is not the throw's (#117).</summary>
    const float TouchdownHeight = 0.3f;

    /// <summary>Seconds after the release before a touchdown counts: a low release starts within the height.</summary>
    const float TouchdownFrom = 0.2f;

    /// <summary>Constant speed (no easing): 0.9 m in 0.15 s, the grip opening at 70 % while the hand still moves.</summary>
    IEnumerator SwingRelease(bool left, Vector3 windup, Vector3 release)
    {
        float start = Now;
        while (true)
        {
            float t = Mathf.Clamp01((Now - start) / 0.15f);
            SetHand(left, Vector3.Lerp(windup, release, t));
            if (t >= 0.7f)
                Script(left).Grip = 0f;
            if (t >= 1f)
                yield break;
            yield return null;
        }
    }

    /// <summary>vr.14: the free hand gripping a held two-hand item sets <see cref="AvatarPose.TwoHandHold"/>, and opening
    /// the primary while it grips hands the item over to it (HoldHands.HandOff); letting
    /// go clears it.</summary>
    IEnumerator TwoHandStep()
    {
        var all = new List<Item>(SandboxActions.Items);
        Item pick = null;
        foreach (var fragment in TwoHandItems)
        {
            pick = FindItem(all, fragment);
            if (pick != null)
                break;
        }
        if (pick == null)
        {
            Fail("no two-hand item (" + string.Join(", ", TwoHandItems) + ")");
            yield break;
        }
        yield return GiveAndHold(pick);
        if (!stepOk)
            yield break;
        yield return TwoHandHeld();
    }

    /// <summary>The body of vr.14 for the item already in hand.</summary>
    IEnumerator TwoHandHeld()
    {
        var c = Character.localCharacter;
        var held = HeldItem();
        var info = new ItemHoldInfo();
        info.Bind(held);
        if (info.Profile.Handedness == Handedness.OneHand)
        {
            Fail($"{held.name} is a one-hand item ({info.Profile})");
            yield break;
        }
        bool holdLeft = LocalHold.ItemInLeftHand;
        bool free = !holdLeft;
        yield return GripTo(holdLeft, 1f, 0.1f);
        var last = held.Center();
        yield return MoveTo(
            free,
            () =>
            {
                if (held != null)
                    last = held.Center();
                return last;
            },
            0.5f
        );
        yield return GripTo(free, 1f, 0.1f);
        yield return Until(() => LocalHold.TwoHand, 2f, "second hand did not join");
        if (!stepOk)
            yield break;
        yield return null;
        yield return null;
        bool posed = PoseOf(c).TwoHandHold;
        yield return ShotAt("vr-14-two-hand", held != null ? held.Center() : HandsMid());
        yield return GripTo(free, 0f, 0.2f);
        yield return WaitFor(() => !LocalHold.TwoHand, 2f);
        var note =
            $"{held.name} ({info.Profile}) in the {(holdLeft ? "left" : "right")} hand, pose TwoHandHold {posed}, after letting go {LocalHold.TwoHand}";
        if (!posed)
        {
            Fail("pose not two-handed: " + note);
            yield break;
        }
        if (LocalHold.TwoHand)
        {
            Fail("two-hand hold stuck after letting go: " + note);
            yield break;
        }
        // Handoff: the second hand grips again, the primary opens; the item passes to the second hand (HoldHands).
        yield return GripTo(free, 1f, 0.1f);
        yield return Until(
            () => LocalHold.TwoHand,
            2f,
            "second hand did not rejoin for the handoff"
        );
        if (!stepOk)
            yield break;
        yield return GripTo(holdLeft, 0f, 0.2f);
        yield return WaitFor(() => LocalHold.ItemInLeftHand == free, 1f);
        bool handed = c.data.currentItem == held && LocalHold.ItemInLeftHand == free;
        note +=
            $"; handoff: held {c.data.currentItem == held}, in the {(LocalHold.ItemInLeftHand ? "left" : "right")} hand";
        yield return GripTo(free, 0f, 0.2f);
        if (!handed)
            Fail("primary let go with the second hand on: " + note);
        else
            stepNote = note;
    }

    /// <summary>
    /// vr.15: at the nearest steep terrain face (rays on <c>HelperFunctions.terrainMapMask</c>, HelperFunctions.cs:27),
    /// a gripping hand on the surface starts the game's wall climb (<c>CharacterData.isClimbing</c>, CharacterData.cs:119),
    /// pulling it down lifts the body, and letting go ends the climb. Warps there with <c>Character.WarpPlayerRPC</c>
    /// (Character.cs:1867) and back to spawn after. Skips when no such face is within 40 m of the spawn or a ring of points around it.
    /// </summary>
    IEnumerator ClimbStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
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
        yield return ClimbWall(wall);
        yield return Back();

        IEnumerator Back()
        {
            Script(VRInput.LeftHanded).Grip = 0f;
            yield return Wait(0.5f);
            if (c.data.isClimbing)
                c.refs.climbing.StopClimbing();
            WarpToSpawn(c);
            yield return Wait(2f);
        }
    }

    /// <summary>vr.442 (issue #78, decision #31): with empty hands the dominant trigger held 0.6 s never reaches the
    /// game's head-aimed wall climb: <c>sincePressClimb</c> (Character.cs:1241) stays at or above 0.1 s and no climb
    /// starts.</summary>
    IEnumerator EmptyTriggerNoClimbStep()
    {
        var c = Character.localCharacter;
        yield return DropHeld();
        if (c.data.currentItem != null)
        {
            Fail("leftover: an item stayed in hand after the drop");
            yield break;
        }
        bool left = VRInput.LeftHanded;
        float least = float.PositiveInfinity;
        bool climbed = false;
        Script(left).Trigger = 1f;
        for (float until = Now + 0.6f; Now < until; )
        {
            least = Mathf.Min(least, c.data.sincePressClimb);
            climbed |= c.data.isClimbing;
            yield return null;
        }
        Script(left).Trigger = 0f;
        var note = F($"least sincePressClimb {least:0.00} s, climbing {climbed}");
        if (least < 0.1f || climbed)
            Fail("the empty dominant trigger pressed the game's climb: " + note);
        else
            Note(note);
        if (c.data.isClimbing)
            c.refs.climbing.StopClimbing();
        yield return Wait(0.3f);
    }

    /// <summary>The body of vr.15 once the character stands facing <paramref name="wall"/>; ends with the grip open.</summary>
    IEnumerator ClimbWall(RaycastHit wall)
    {
        var c = Character.localCharacter;
        if (!WallInFront(c, wall, 0.1f, out var hit))
        {
            Fail($"wall not in front (wall {wall.point}, body {c.Center})");
            yield break;
        }
        bool left = VRInput.LeftHanded;
        var rig = VRRig.Instance;
        // A player steps up to the face before reaching for it; the warp spot can leave it out of reach (run 50:
        // the hold 0.81 m out, 1.03 m from the eye).
        var gap = hit.point - rig.Head.position;
        gap.y = 0f;
        if (gap.magnitude > 0.65f)
        {
            rig.RotateYaw(
                Vector3.SignedAngle(Flat(rig.Head.forward), -Flat(hit.normal), Vector3.up)
            );
            if (PhotonNetwork.OfflineMode)
                yield return WarpTo(c.Center - Flat(hit.normal) * (gap.magnitude - 0.5f));
            else
            {
                // Online a warp is a teleport the other players see: walk up to the face with the move stick.
                for (float end = Now + 3f; Now < end; )
                {
                    var now = hit.point - rig.Head.position;
                    now.y = 0f;
                    if (now.magnitude <= 0.55f)
                        break;
                    Script(OffLeft).Stick = new Vector2(0f, 0.5f);
                    yield return null;
                }
                Script(OffLeft).Stick = Vector2.zero;
            }
            yield return Wait(0.6f);
            if (!WallInFront(c, wall, 0.1f, out hit))
            {
                Fail(
                    $"wall not in front after stepping up to it (wall {wall.point}, body {c.Center})"
                );
                yield break;
            }
        }
        // A climber reaches up for a hold about eye height and pulls it down to the chest: from a chest-height hold
        // the arm ran out after a 0.25 m pull, and the rise sat on the 0.1 m line (vr.15 passed and failed in turn,
        // runs 49-54). Grip at eye height where the face goes that high.
        // Its own level ray from just under the eye: WallInFront falls back to rays at the far point FindWall started
        // from, and run 57's "high" hold came from one of those, 0.97 m under the eye.
        if (
            Terrain(rig.Head.position + Vector3.down * 0.1f, -Flat(hit.normal), 0.9f, out var high)
            && ClimbRules.GrabAngleOk(Vector3.Angle(high.normal, Vector3.up))
        )
            hit = high;
        var hold = hit.point + hit.normal * 0.04f;
        // Both sticks centred, and seen centred by the game, before the hand grips: a stick still pushed forward
        // makes the game mantle and end the climb during the pull (MP run 16: "stick y 0.61, mantled True", the
        // body rose -0.46 m).
        Script(true).Stick = Vector2.zero;
        Script(false).Stick = Vector2.zero;
        yield return WaitFor(
            () =>
                VRInput.Left.Stick.sqrMagnitude < 1e-4f && VRInput.Right.Stick.sqrMagnitude < 1e-4f,
            1f
        );
        string sticks = F(
            $"sticks at the grip L {VRInput.Left.Stick.magnitude:0.00} R {VRInput.Right.Stick.magnitude:0.00}"
        );
        if (VRInput.Left.Stick.sqrMagnitude >= 1e-4f || VRInput.Right.Stick.sqrMagnitude >= 1e-4f)
        {
            Fail($"a move stick was still pushed at the grip ({sticks})");
            yield break;
        }
        Rig.RigDriver.TraceLeanUntil = Time.unscaledTime + 3.5f;
        yield return MoveTo(left, () => hold, 0.5f);
        if (OverReach(left) is { } far)
        {
            Fail(far);
            yield break;
        }
        yield return GripTo(left, 1f, 0.1f);
        yield return WaitFor(() => c.data.isClimbing, 2f);
        Rig.RigDriver.TraceLeanUntil = 0f;
        if (!c.data.isClimbing)
        {
            // Names the stage that refused: the grip's decision, the hand against the wall, the camera the game's
            // climb ray starts from (CharacterClimbing.cs:556) against the torso, and the view root.
            var handPos = rig.Hand(left).position;
            var cam =
                MainCamera.instance != null
                    ? MainCamera.instance.transform.position
                    : rig.Head.position;
            var torso = c.Center;
            var f = -Flat(hit.normal);
            var r = Vector3.Cross(Vector3.up, f);
            var root = Rig.RigDriver.ViewRoot(c);
            Fail(
                F(
                    $"climb did not start ({hit.distance:0.00} m to the wall); hand {Vector3.Distance(handPos, hold):0.00} m off the hold, {Vector3.Dot(hit.point - handPos, f):0.00} m before the wall; camera from torso f{Vector3.Dot(cam - torso, f):0.00} r{Vector3.Dot(cam - torso, r):0.00} u{cam.y - torso.y:0.00}; view root from torso f{Vector3.Dot(root - torso, f):0.00} r{Vector3.Dot(root - torso, r):0.00}; {PeakXR.Interact.PhysicalInteraction.LastGripNote}"
                )
            );
            yield break;
        }
        yield return Wait(0.3f);
        // The gripping hand stays drawn on the rock: the controller runs ahead of the body during the pull
        // (ClimbDebt), and a hand stretched to it would slide off the hold.
        if (Avatar.DrawnHands.Stretches(c, left))
        {
            Fail("the gripping hand is drawn stretched to its controller, off the hold");
            yield break;
        }
        float y0 = c.Center.y;
        int letGoBefore = PeakXR.Interact.PhysicalInteraction.GameLetGoCount;
        yield return Shot("vr-15-climb");
        // Which stage lost a short rise (#60, run 9): the game's climb point against the body, stamina (out of it the
        // up debt is dropped), the stick the game read, and the travel still owed.
        float climb0 = c.data.climbPos.y;
        float stamina0 = c.data.currentStamina;
        float lowStick = float.PositiveInfinity;
        var pull = PullDown(left, 0.4f, 0.6f);
        while (pull.MoveNext())
        {
            lowStick = Mathf.Min(lowStick, c.input.movementInput.y);
            yield return pull.Current;
        }
        yield return Wait(0.4f);
        float rise = c.Center.y - y0;
        bool stillClimbing = c.data.isClimbing;
        var owed = PeakXR.Interact.PhysicalInteraction.ClimbOwed;
        string stages = F(
            $"climb point rose {c.data.climbPos.y - climb0:0.00} m, stamina {stamina0:0.00} -> {c.data.currentStamina:0.00} (out for {c.data.outOfStaminaFor:0.00} s), lowest stick y {lowStick:0.00}, owed up {owed.y:0.00} m"
        );
        handOverNote = "not tried (the first pull ended the climb)";
        handOverFail = false;
        if (stillClimbing)
            yield return HandOverHand(!left, hit.normal);
        float released = CueMark();
        yield return GripTo(left, 0f, 0.1f);
        yield return WaitFor(() => !c.data.isClimbing, 2f);
        // The torn-off SLIP plays as the game ends a climb the hand still grips (PhysicalInteraction.TornOff): a
        // voluntary release must stay without it.
        yield return Wait(0.3f);
        bool torn = UI.Affordances.CueLog.Capture.Felt(left, CueFeel.Slip, released, out _);
        var note =
            $"wall {Vector3.Angle(hit.normal, Vector3.up):0} deg from up, body rose {rise:0.00} m ({stages}), climbing after the pull {stillClimbing}, hand over hand {handOverNote}, after letting go {c.data.isClimbing}, torn-off cue {torn}, {sticks}; wall {WallProfile}";
        climbLetGo =
            rise < MinPullRise && PeakXR.Interact.PhysicalInteraction.GameLetGoCount != letGoBefore;
        if (rise < MinPullRise)
            Fail("arm pull did not lift the body: " + note);
        else if (handOverFail)
            Fail("the hand-over-hand pull fell short: " + note);
        else if (c.data.isClimbing)
            Fail("climb did not stop: " + note);
        else if (torn)
            Fail("letting go felt like being torn off: " + note);
        else
            stepNote = note;
    }

    /// <summary>What <see cref="HandOverHand"/> saw, for vr.15's note, and whether it is a failure.</summary>
    string handOverNote = "";
    bool handOverFail;

    /// <summary>Body rise a 0.25 m hand-over-hand pull must reach: 0.1 m was the most it got with both grips
    /// averaged and the stick clipped at the game's full-stick wall speed.</summary>
    const float MinHandOverRise = 0.18f;

    /// <summary>
    /// vr.15's second pull, hand over hand: while the first hand still grips (lower, after its pull), the other takes
    /// a hold at eye height beside it and pulls 0.25 m in 0.2 s, past the game's full-stick wall speed. The newest
    /// grip leads (<c>ArmLocomotion</c>) and the climber catches up after the hand stops (<c>ClimbDebt</c>), so the
    /// body rises about as far. No steep hold at eye height for that hand is noted, not failed.
    /// </summary>
    IEnumerator HandOverHand(bool other, Vector3 wallNormal)
    {
        handOverFail = false;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var inward = -Flat(wallNormal);
        var right = Vector3.Cross(Vector3.up, inward).normalized;
        var from = rig.Head.position + Vector3.down * 0.1f + right * (other ? -0.15f : 0.15f);
        if (
            !Terrain(from, inward, 0.9f, out var high)
            || !ClimbRules.GrabAngleOk(Vector3.Angle(high.normal, Vector3.up))
        )
        {
            handOverNote = "not tried (no steep hold at eye height for the other hand)";
            yield break;
        }
        var hold = high.point + high.normal * 0.04f;
        yield return MoveTo(other, () => hold, 0.5f);
        if (OverReach(other) is { } far)
        {
            handOverNote = "not tried: " + far;
            yield break;
        }
        yield return GripTo(other, 1f, 0.1f);
        yield return Wait(0.3f);
        // Short of a thin trunk (b66 f2: a palm, the probe's "too far"): a player reaches on and grips again, once.
        if (!PeakXR.Interact.PhysicalInteraction.GripHolds(other))
        {
            yield return GripTo(other, 0f, 0.1f);
            hold += inward * 0.08f;
            yield return MoveTo(other, () => hold, 0.2f);
            yield return GripTo(other, 1f, 0.1f);
            yield return Wait(0.3f);
        }
        if (!PeakXR.Interact.PhysicalInteraction.GripHolds(other))
        {
            handOverFail = true;
            handOverNote =
                "the other hand did not take the wall: "
                + PeakXR.Interact.PhysicalInteraction.LastGripNote;
            yield return GripTo(other, 0f, 0.1f);
            yield break;
        }
        float y0 = c.Center.y;
        yield return PullDown(other, 0.25f, 0.2f);
        // The climber catches up after the hand stops: full stick moves about 1.1 m/s.
        yield return Wait(0.6f);
        float rise = c.Center.y - y0;
        bool climbing = c.data.isClimbing;
        yield return GripTo(other, 0f, 0.1f);
        handOverFail = rise < MinHandOverRise || !climbing;
        handOverNote = F(
            $"rose {rise:0.00} m for the other hand's 0.25 m pull in 0.2 s (needs {MinHandOverRise:0.00}), climbing after it {climbing}"
        );
    }

    /// <summary>vr.16: the turn stick snaps the rig by <c>Comfort.SnapTurnAngle</c> (smooth turning: just turns), and the eye
    /// slides less than 2 cm sideways while it does.</summary>
    IEnumerator SnapTurnStep()
    {
        var rig = VRRig.Instance;
        bool hand = VRInput.LeftHanded;
        float before = rig.Origin.eulerAngles.y;
        // A turn rotates the view about the head and the view's anchor carries no turn term: it must not slide sideways.
        // Per-frame trace of eye, rig and body yaw, torso and the eye model's offset, from a few frames before the turn.
        Rig.RigDriver.TraceTurnsUntil = Time.unscaledTime + 1f;
        yield return null;
        yield return null;
        var eye0 = rig.Head.position;
        float slide = 0f;
        Script(hand).Stick = new Vector2(1f, 0f);
        float end = Now + 0.6f;
        while (Now < end)
        {
            if (Now > end - 0.3f)
                Script(hand).Stick = Vector2.zero;
            var d = rig.Head.position - eye0;
            slide = Mathf.Max(slide, new Vector2(d.x, d.z).magnitude);
            yield return null;
        }
        Script(hand).Stick = Vector2.zero;
        yield return Shot("vr-16-snap-turn");
        float delta = SelfTestChecks.YawDelta(before, rig.Origin.eulerAngles.y);
        bool snap = ComfortConfig.Turn == TurnMode.Snap;
        float expected = ComfortConfig.SnapAngle;
        var note =
            $"turned {delta:0.0} deg ({ComfortConfig.Turn}, snap angle {expected:0}), eye slid {slide * 100f:0.0} cm";
        if (snap ? Mathf.Abs(delta - expected) > 1f : delta < 5f)
            Fail(note);
        else if (slide >= 0.02f)
            Fail("eye moved sideways in the turn: " + note);
        else
            stepNote = note;
    }

    /// <summary>vr.17: the move stick held forward for 1 s walks the character (<c>Character.Center</c>, Character.cs:274).</summary>
    IEnumerator MoveStep()
    {
        var c = Character.localCharacter;
        bool hand = !VRInput.LeftHanded;
        var from = c.Center;
        Script(hand).Stick = new Vector2(0f, 1f);
        yield return Wait(0.6f);
        yield return Shot("vr-17-move");
        // The comfort vignette shows at walking speed (vr-practices-review P0-1): its clear angle while walking.
        float clear = 90f,
            viewSpeed = 0f;
        float start = Now;
        var w0 = c.Center;
        while (Now - start < 0.4f)
        {
            clear = Mathf.Min(clear, VignetteShape.InnerAngle(LocomotionDriver.Intensity));
            viewSpeed = Mathf.Max(viewSpeed, LocomotionDriver.ViewSpeed);
            yield return null;
        }
        // The speed the bound is judged at comes from the body's own displacement, not the driver's reading: a
        // driver that under-reads its speed would otherwise excuse its own missing vignette.
        var w1 = c.Center;
        float speed =
            Vector2.Distance(new Vector2(w0.x, w0.z), new Vector2(w1.x, w1.z))
            / Mathf.Max(Now - start, 1e-3f);
        Script(hand).Stick = Vector2.zero;
        yield return Wait(0.3f);
        var to = c.Center;
        float moved = Vector2.Distance(new Vector2(from.x, from.z), new Vector2(to.x, to.z));
        // The bound holds for settings that close it at least that far at this speed (Moderate's do); weaker
        // choices only get the note.
        float expected = VignetteShape.InnerAngle(
            ComfortConfig.VignetteStrength
                * ComfortVignette.Drive(
                    speed,
                    ComfortConfig.VignetteStartSpeed,
                    ComfortConfig.VignetteFullSpeed
                )
        );
        bool bound = ComfortConfig.Vignette && expected <= MaxWalkClear;
        var note =
            $"walked {moved:0.00} m in 1 s; vignette clear to {clear:0} deg at {speed:0.0} m/s (driver read {viewSpeed:0.0} m/s)";
        if (moved < 0.5f)
            Fail(note);
        else if (bound && clear > MaxWalkClear)
            Fail($"vignette barely shows at walking speed (bound {MaxWalkClear:0} deg): {note}");
        else
            stepNote = note;
    }

    /// <summary>Clear-view half-angle (degrees) the walking vignette must reach: a typical headset shows 50-55
    /// to each side, Moderate clears about 38.</summary>
    const float MaxWalkClear = 45f;

    /// <summary>
    /// vr.18: holding the emote binding (off hand, upper button) opens the game's wheel (<c>GUIManager.emoteWheel</c>,
    /// GUIManager.cs:48), the hand moved up hovers a slice (<c>EmoteWheel.selectedEmoteName</c>) and releasing plays
    /// it (<c>CharacterAnimations.RPCA_PlayRemove</c> sets the private <c>emoting</c>, CharacterAnimations.cs:117/:432;
    /// Play Dead makes the character fall instead, :421).
    /// </summary>
    IEnumerator EmoteStep()
    {
        var c = Character.localCharacter;
        var gui = GUIManager.instance;
        if (gui == null || gui.emoteWheel == null)
        {
            Fail("no GUIManager emote wheel");
            yield break;
        }
        var emoting = GameMember.Field<CharacterAnimations, bool>("emoting");
        // The hovered slice's emote (private EmoteWheel.chosenEmoteData, EmoteWheel.cs:14, set by Hover :91-95).
        var chosenEmote = GameMember.Field<EmoteWheel, EmoteWheelData>("chosenEmoteData");
        bool hand = !VRInput.LeftHanded;
        Script(hand).Secondary = true;
        yield return Until(() => gui.emoteWheel.activeInHierarchy, 2f, "emote wheel did not open");
        if (!stepOk)
            yield break;
        yield return Wait(0.3f);
        // Most of the way across the drawn ring (WheelSize is the inner ring's outer diameter): past any PickDepth, inside the edge.
        float travel = UIWheelsFeature.Size.Value * 0.5f * 0.85f;
        yield return MoveTrack(hand, Script(hand).Position + Vector3.up * travel, 0.3f);
        yield return Wait(0.3f);
        var wheel = gui.emoteWheel.GetComponentInChildren<EmoteWheel>(true);
        string chosen =
            wheel != null && wheel.selectedEmoteName != null ? wheel.selectedEmoteName.text : "";
        // Play Dead falls instead of emoting (CharacterAnimations.cs:419-424); any other emote must set emoting.
        var chosenData = wheel != null ? chosenEmote(wheel) : null;
        bool playDead = chosenData != null && chosenData.anim == "A_Scout_Emote_PlayDead";
        var pointer = wheel != null ? ProbeEmoteWheel(wheel) : "no EmoteWheel";
        pointer ??= WheelCovered(wheel);
        yield return ShotAt(
            "vr-18-emote-wheel",
            wheel != null ? WheelAim(wheel) : CentreOf(gui.emoteWheel.transform)
        );
        Script(hand).Secondary = false;
        yield return Until(
            () => !gui.emoteWheel.activeInHierarchy,
            1f,
            "emote wheel did not close"
        );
        bool started = false;
        yield return WaitFor(
            () => started = emoting(c.refs.animations) || playDead && c.data.fallSeconds > 0f,
            1.5f
        );
        var note = $"hovered '{chosen}', emote started {started}, pointer {pointer ?? "ok"}";
        if (string.IsNullOrEmpty(chosen))
            Fail("no slice hovered by the hand: " + note);
        else if (pointer != null)
            Fail(note);
        else if (!started)
            Fail(note);
        else
            stepNote = note;
    }

    /// <summary>The open wheel's drawn centre (RadialWheels places it in front of the hand), for aimed shots.</summary>
    static Vector3 WheelAim(UIWheel wheel) =>
        RadialWheels.TryDrawnCentre(wheel, out var centre) ? centre : CentreOf(wheel.transform);

    /// <summary>
    /// Null when the open wheel's slices draw without the depth test (OnTop), so the hand, forearm and a
    /// backpack under the hand cannot cover it; else what is wrong.
    /// </summary>
    static string WheelCovered(UIWheel wheel)
    {
        var slice = wheel != null ? wheel.GetComponentInChildren<UIWheelSlice>() : null;
        var graphic = slice != null ? slice.GetComponentInChildren<UnityEngine.UI.Graphic>() : null;
        if (graphic == null)
            return "no wheel slice graphic";
        return OnTop.IsOnTop(graphic) ? null : "wheel slices are depth tested";
    }

    /// <summary>
    /// The open wheel as the pointer sees it: its dimmer ("BG") is off, and a ray from the head at the empty
    /// centre or past a corner hits no slice, while one at the middle of a slice's drawn wedge hits that slice
    /// (WheelRaycaster, WheelSegment). Only slice hits count: the name label in the centre is not a slice. Aims the laser's event camera, which LaserPointer re-poses
    /// in its own LateUpdate. Returns null when all hold, else what failed.
    /// </summary>
    static string ProbeEmoteWheel(EmoteWheel wheel)
    {
        var bg = wheel.transform.Find("BG");
        if (bg != null && bg.TryGetComponent<UnityEngine.UI.Graphic>(out var dim) && dim.enabled)
            return "backdrop BG still drawn";
        var slice = wheel.slices.Length > 0 ? wheel.slices[0] : null;
        var cam = PeakXR.UI.World.LaserPointer.EventCamera;
        var system = UnityEngine.EventSystems.EventSystem.current;
        var head = VRRig.Instance != null ? VRRig.Instance.Head : null;
        if (slice == null || cam == null || system == null || head == null)
            return "no slice, laser camera, event system or head";
        var rect = (RectTransform)slice.transform;
        float w = rect.rect.width;
        float a = WheelSegment.MidDegrees * Mathf.Deg2Rad;
        var mid = rect.TransformPoint(
            new Vector3(
                -Mathf.Sin(a) * WheelSegment.MidFraction * w,
                Mathf.Cos(a) * WheelSegment.MidFraction * w,
                0f
            )
        );
        // Past the outer edge on both in-plane axes: the empty corner of the slice rects.
        float far = WheelSegment.OuterFraction * w * 1.2f;
        var corner = rect.TransformPoint(new Vector3(far, far, 0f));

        var results = new List<UnityEngine.EventSystems.RaycastResult>();
        GameObject Hit(Vector3 point)
        {
            cam.transform.SetPositionAndRotation(
                head.position,
                Quaternion.LookRotation(point - head.position)
            );
            var data = new UnityEngine.EventSystems.PointerEventData(system)
            {
                pointerId = PeakXR.UI.World.LaserPointer.PointerId,
                position = new Vector2(cam.pixelWidth * 0.5f, cam.pixelHeight * 0.5f),
            };
            results.Clear();
            system.RaycastAll(data, results);
            foreach (var r in results)
                if (
                    r.gameObject != null
                    && r.gameObject.GetComponentInParent<UIWheelSlice>() != null
                )
                    return r.gameObject;
            return null;
        }

        var centreHit = Hit(rect.position);
        if (centreHit != null)
            return $"centre hit '{centreHit.name}'";
        var cornerHit = Hit(corner);
        if (cornerHit != null)
            return $"corner hit '{cornerHit.name}'";
        var midHit = Hit(mid);
        if (midHit == null || midHit.GetComponentInParent<UIWheelSlice>() != slice)
            return $"wedge middle hit '{(midHit != null ? midHit.name : "nothing")}', not {slice.name}";
        return null;
    }

    /// <summary>vr.19: each hand in turn, alone, aims at the pause menu's Resume button (a click the laser drops
    /// fails it, <see cref="UI.World.LaserPointer.DroppedClicks"/>)
    /// (<c>PauseMenuMainPage.resumeButton</c>, PauseMenuMainPage.cs:56) while the other points at the floor, and pulls
    /// its trigger. A hand that drives the laser (<c>UI.Pointer.PointerHand</c>; LastUsed: one pull moves the laser there and
    /// clicks, <see cref="PointerHands"/>) closes the menu (<c>GUIManager.InPauseMenu</c>, GUIManager.cs:304) with the
    /// press from that hand; a hand the setting leaves out must not. No controller model shows over the scout's hands
    /// meanwhile.</summary>
    IEnumerator LaserStep()
    {
        var mode = UI.World.UIWorldFeature.Settings?.PointerHand.Value ?? PointerHandMode.LastUsed;
        var notes = new List<string>();
        for (int i = 0; i < 2 && stepOk; i++)
        {
            bool left = i == 0;
            bool drives =
                mode == PointerHandMode.LastUsed || (mode == PointerHandMode.Left) == left;
            yield return LaserPull(left, drives, i == 0, notes);
            ClosePause();
            yield return Wait(0.5f);
        }
        if (stepOk)
            stepNote = $"pointer {mode}: " + string.Join("; ", notes);
    }

    /// <summary>One <see cref="LaserStep"/> pull: opens the pause menu, aims only the <paramref name="left"/> hand at
    /// Resume and pulls its trigger.</summary>
    IEnumerator LaserPull(bool left, bool drives, bool shot, List<string> notes)
    {
        var c = Character.localCharacter;
        var gui = GUIManager.instance;
        var rig = VRRig.Instance;
        c.input.pauseWasPressed = true;
        gui.UpdatePaused();
        yield return Until(
            () => GUIManager.InPauseMenu && FindAnyObjectByType<PauseMenuHandler>() != null,
            5f,
            "pause menu did not open"
        );
        if (!stepOk)
            yield break;
        var page = FindAnyObjectByType<PauseMenuMainPage>();
        if (page == null || !page.gameObject.activeInHierarchy)
            page = FindAnyObjectByType<PauseMenuHandler>().TransistionToPage<PauseMenuMainPage>();
        // ui.world places the panel; let it settle before aiming.
        yield return Wait(0.8f);
        var button = page != null ? page.resumeButton : null;
        if (button == null)
        {
            Fail("no PauseMenuMainPage.resumeButton");
            yield break;
        }
        var rect = (RectTransform)button.transform;
        var target = rect.TransformPoint(rect.rect.center);
        HeadFrame(out var head, out var forward, out var right);
        string side = left ? "left" : "right";
        for (int h = 0; h < 2; h++)
        {
            bool aimLeft = h == 0;
            var p =
                head + (aimLeft ? -right : right) * 0.15f + Vector3.down * 0.2f + forward * 0.2f;
            // The other hand points at the floor, off the panel: only this hand's laser can find Resume.
            Script(aimLeft).Position = p;
            Script(aimLeft).Rotation =
                aimLeft == left
                    ? HandLook(
                        rig.Origin.InverseTransformDirection(target - rig.Origin.TransformPoint(p)),
                        Vector3.up
                    )
                    : HandLook(Vector3.down + forward * 0.2f, forward);
        }
        yield return Wait(0.3f);
        if (shot)
            yield return Shot("vr-19-laser");
        // The scout's own hands are drawn here: a model needs a button hint (#338 changed that for the title only).
        // One left from a hint just before the menu opened fades out first.
        float model = 0f;
        yield return WaitFor(
            () =>
                !UI.Controllers.ControllerGhosts.TryState(left, out _, out model, out _)
                || model <= 0f
                || UI.Controllers.ControllerHints.Shown(left),
            1f
        );
        if (model > 0f && !UI.Controllers.ControllerHints.Shown(left))
        {
            Fail(
                F(
                    $"the {side} controller model shows over the scout's hand on the pause menu with no button hint (alpha {model:0.00})"
                )
            );
            yield break;
        }
        int dropped = PeakXR.UI.World.LaserPointer.DroppedClicks;
        Script(left).Trigger = 1f;
        yield return Wait(0.15f);
        Script(left).Trigger = 0f;
        float away = Vector3.Distance(rig.Head.position, target);
        // A menu that moved under the press (lazy follow, a wall test) loses the click: caught here even when a
        // later retry would pass.
        if (PeakXR.UI.World.LaserPointer.DroppedClicks != dropped)
        {
            Fail($"the {side} laser click on Resume was dropped (button {away:0.00} m away)");
            yield break;
        }
        if (!drives)
        {
            yield return Wait(1f);
            if (!GUIManager.InPauseMenu)
                Fail($"the {side} trigger clicked although the pointer is on the other hand");
            else
                notes.Add($"{side} pull ignored (not the pointer hand)");
            yield break;
        }
        yield return Until(
            () => !GUIManager.InPauseMenu,
            2f,
            F($"the {side} laser's Resume click did not close the menu (button {away:0.00} m away)")
        );
        if (!stepOk)
            yield break;
        if (PeakXR.UI.World.LaserPointer.PressLeft != left)
            Fail($"the {side} pull closed the menu, but the press came from the other hand");
        else
            notes.Add($"{side} laser clicked Resume");
    }

    /// <summary>
    /// vr.20: the holding hand opened over its belt slot holsters the item into that hotbar slot
    /// (<c>Player.GetItemSlot</c>, Player.cs:250, <c>ItemSlot.prefab</c>), and a grip there draws it back into the same hand.
    /// The game's 2D hotbar must be hidden meanwhile.
    /// </summary>
    IEnumerator HolsterStep()
    {
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        yield return GiveAndHold(apple);
        if (!stepOk)
            yield break;
        yield return HolsterAndDraw();
    }

    /// <summary>The body of vr.20 for the item already in hand.</summary>
    IEnumerator HolsterAndDraw()
    {
        var c = Character.localCharacter;
        var inv = BodyInventory.Instance;
        ushort id = HeldItem().itemID;
        bool HoldingIt() => HeldItem() != null && HeldItem().itemID == id;
        var selected = c.refs.items.currentSelectedSlot;
        if (!inv.Valid || selected.IsNone || selected.Value > 2)
        {
            Fail($"body slots off or no hotbar slot selected (valid {inv.Valid})");
            yield break;
        }
        if (!HotbarHider.Active)
        {
            Fail("the 2D hotbar is still on the HUD next to the body slots");
            yield break;
        }
        int slot = -1;
        for (int i = 0; i < inv.Count; i++)
        {
            if (inv.Slot(i).GameSlot == selected.Value)
                slot = i;
        }
        if (slot < 0)
        {
            Fail($"no body slot for hotbar slot {selected.Value}");
            yield break;
        }
        bool left = LocalHold.ItemInLeftHand;
        yield return GripTo(left, 1f, 0.1f);
        var rig = VRRig.Instance;
        yield return MoveTo(left, () => rig.Origin.TransformPoint(inv.Anchor(slot)), 0.6f);
        if (OverReach(left) is { } far)
        {
            Fail(far);
            yield break;
        }
        // The hand stays in the slot while it waits and opens, as a player's follows the ghost: the slots turn with the
        // body and move with the head (MP run 16, #109, when they rode a body still settling on a rock: the release came
        // after a 0.6 s pause and the item stayed in hand). How far the slot moved meanwhile goes in the note.
        var arrived = inv.Anchor(slot);
        for (float start = Now; Now - start < 0.6f; )
        {
            SetHand(left, inv.Anchor(slot));
            Script(left).Grip = Mathf.Clamp01((0.6f - (Now - start)) / 0.3f);
            yield return null;
        }
        Script(left).Grip = 0f;
        string at = F(
            $"hand {Vector3.Distance(VRInput.Hand(left).Position, inv.Anchor(slot)):0.00} m from body slot {slot} (radius {inv.Slot(slot).Radius:0.00}), the slot moved {Vector3.Distance(arrived, inv.Anchor(slot)):0.00} m since the hand arrived, laser on a pocket row {Inventory.PackPanel.Instance.OnRow(left)}, grip {PhysicalInteraction.HandAction(left)}"
        );
        yield return Until(() => HeldItem() == null, 2f, "not holstered on release: " + at);
        if (!stepOk)
            yield break;
        var itemSlot = c.player.GetItemSlot(selected.Value);
        bool inSlot = itemSlot != null && !itemSlot.IsEmpty() && itemSlot.prefab.itemID == id;
        yield return ShotAt("vr-20-holster", rig.Origin.TransformPoint(inv.Anchor(slot)));
        if (!inSlot)
        {
            Fail($"hotbar slot {selected.Value} does not hold the item");
            yield break;
        }
        yield return GripAtSlot(left, slot);
        yield return Until(HoldingIt, 2f, "grip at the slot did not draw it");
        if (!stepOk)
            yield break;
        stepNote =
            $"holstered into hotbar slot {selected.Value} (body slot {slot}; {at}), drawn into the {(LocalHold.ItemInLeftHand ? "left" : "right")} hand";
        if (LocalHold.ItemInLeftHand != left)
            Fail("drawn into the other hand");
    }

    /// <summary>vr.450 (issue #83): an Apple swung forward through its own belt slot and let go there at throw speed
    /// is thrown, not holstered: a holster is a slow, placed release.</summary>
    IEnumerator ThrowOverSlotStep()
    {
        var c = Character.localCharacter;
        var inv = BodyInventory.Instance;
        if (!inv.Valid || !InventoryConfig.Instance.HolsterOnRelease)
        {
            stepSkip = "body slots or HolsterOnRelease off";
            yield break;
        }
        yield return GiveAndHold(FindItem(SandboxActions.Items, AppleFragment));
        if (!stepOk)
            yield break;
        var selected = c.refs.items.currentSelectedSlot;
        int slot = -1;
        for (int i = 0; selected.IsSome && i < inv.Count; i++)
        {
            if (inv.Slot(i).GameSlot == selected.Value)
                slot = i;
        }
        if (slot < 0)
        {
            Fail("no body slot for the held Apple's hotbar slot");
            yield break;
        }
        bool left = LocalHold.ItemInLeftHand;
        HeadFrame(out _, out var forward, out _);
        // SwingRelease opens the grip 70 % along its 0.9 m path: right at the slot, at 6 m/s.
        var at = inv.Anchor(slot);
        var windup = at - forward * 0.63f;
        yield return GripTo(left, 1f, 0.1f);
        yield return MoveTo(left, () => VRRig.Instance.Origin.TransformPoint(windup), 0.4f);
        yield return Wait(0.2f);
        yield return SwingRelease(left, windup, windup + forward * 0.9f);
        yield return Until(() => HeldItem() == null, 1.5f, "the Apple stayed in hand");
        if (!stepOk)
            yield break;
        var itemSlot = c.player.GetItemSlot(selected.Value);
        bool holstered = itemSlot != null && !itemSlot.IsEmpty();
        var note = F(
            $"let go at body slot {slot} (hotbar {selected.Value}) at {InteractConfig.Instance.ThrowSpeed:0.0}+ m/s: holstered {holstered}"
        );
        if (holstered)
            Fail("a throw let go over its belt slot was holstered: " + note);
        else
            stepNote = note;
    }

    // ---------------------------------------------------------------- scripted hands

    ref HandState Script(bool left) => ref left ? ref scriptLeft : ref scriptRight;

    /// <summary>Farthest a scripted grip may sit from the tracked eye (m): an adult's eye-to-shoulder offset (about
    /// 0.27 m) plus a fully stretched arm (0.75 m). A pose past it is one no player can reach, so a step that passes
    /// with it proves nothing about play.</summary>
    const float MaxHandFromEye = 1f;

    /// <summary>How high the stooping eye stays over a low point the hand reaches (m): a squatting adult's eye over
    /// a hand on the ground in front of the feet.</summary>
    const float StoopReach = 0.75f;

    /// <summary>Deepest stoop (m the eye drops): a full squat. A point that needs more is out of reach and the
    /// reach guard says so.</summary>
    const float MaxStoop = 0.9f;

    /// <summary>Metres the scripted hands lower the tracked head (a stoop, <see cref="ReachDown"/>), from the
    /// real head height <see cref="stoopFrom"/>. 0 stands.</summary>
    float headDrop;
    float stoopFrom;

    /// <summary>Level metres (tracking space) the tracked head leans in with a stoop, as a bend to a counter takes it
    /// (<see cref="StoopWithCard"/>). Zero stands.</summary>
    Vector3 headLean;

    /// <summary>Null when the <paramref name="left"/> hand sits within <see cref="MaxHandFromEye"/> of the tracked
    /// eye (both in tracking space), else what is wrong.</summary>
    string OverReach(bool left)
    {
        var to = Script(left).Position - ScriptedEye();
        float d = to.magnitude;
        to.y = 0f;
        return d > MaxHandFromEye + ReachSlack
            ? F(
                $"scripted {(left ? "left" : "right")} hand {d:0.000} m from the eye ({to.magnitude:0.00} m out), past a player's {MaxHandFromEye:0.00} m reach{ReachSpaces(left)}"
            )
            : null;
    }

    /// <summary>The world positions behind a reach verdict, so a space mix-up shows in the note: the scripted eye and
    /// hand placed through the rig origin, the head, the origin, the tracked floor and the terrain under the body.</summary>
    string ReachSpaces(bool left)
    {
        var rig = VRRig.Instance;
        var c = Character.localCharacter;
        if (rig == null || rig.Origin == null || rig.Head == null)
            return "";
        var o = rig.Origin;
        // What the body stands on, any layer (issue #56: terrain 1.3 m under the body and the tracked floor).
        string standsOn =
            c != null
            && Physics.Raycast(
                c.Center,
                Vector3.down,
                out var under,
                3f,
                HelperFunctions.GetMask(HelperFunctions.LayerType.AllPhysicalExceptCharacter),
                QueryTriggerInteraction.Ignore
            )
                ? F($"{under.collider.name} at {under.point.y:0.00}")
                : "nothing";
        return F(
            $" [world: eye {o.TransformPoint(ScriptedEye())}, hand {o.TransformPoint(Script(left).Position)}, head {rig.Head.position}, origin {o.position}, tracked floor {TrackedFloorY():0.00}, terrain under the body {(c != null ? Feet(c).y : float.NaN):0.00}, body stands on {standsOn}, {StanceNote()}, stooped {headDrop:0.00} from {stoopFrom:0.00}]"
        );
    }

    /// <summary>The body's stance walk (RigDriver.StanceDebt, issue #10) for failure notes: a body still walking under
    /// the head moves against the scripted, head-placed hands (issues #53-#56).</summary>
    static string StanceNote() =>
        F(
            $"stance walking {Rig.RigDriver.StanceWalking}, debt {Rig.RigDriver.StanceDebt.magnitude:0.00} m"
        );

    /// <summary>Rounding and float slack on <see cref="MaxHandFromEye"/>, so a pose built to the limit passes.</summary>
    const float ReachSlack = 0.005f;

    /// <summary>The eye the scripted pose is built around: the tracked head, lowered by this step's stoop. Read
    /// from the script rather than from the last sampled frame, so a check right after a stoop or a re-placed rig
    /// does not judge a stale head.</summary>
    Vector3 ScriptedEye()
    {
        var eye = VRInput.HeadPosition;
        if (headDrop > 0f)
            eye.y = stoopFrom - headDrop;
        return eye;
    }

    /// <summary><paramref name="tracking"/> brought within a player's reach (just inside <see cref="MaxHandFromEye"/>)
    /// by shortening its height off the eye: the hand keeps its distance out, so a pull stays on its hold and only
    /// travels less, as a player's arm runs out. Pulling the hand in toward the chest instead took it 0.35 m off the
    /// wall, and run 48's vr.46 lost the climb before its lunge (rose -0.45 m).</summary>
    static Vector3 InReach(Vector3 tracking)
    {
        const float R = MaxHandFromEye * 0.97f;
        var eye = VRInput.HeadPosition;
        var d = tracking - eye;
        if (d.sqrMagnitude <= R * R)
            return tracking;
        var level = new Vector3(d.x, 0f, d.z);
        if (level.magnitude < R)
            return eye
                + level
                + Vector3.up * (Mathf.Sign(d.y) * Mathf.Sqrt(R * R - level.sqrMagnitude));
        return eye + d.normalized * R;
    }

    /// <summary>The <paramref name="left"/> hand pulls <paramref name="metres"/> down, ending inside a player's
    /// reach (<see cref="InReach"/>): a straight 0.4 m pull from a hold 0.55 m out ended 1.08 m from the eye.</summary>
    IEnumerator PullDown(bool left, float metres, float seconds) =>
        MoveTrack(left, InReach(Script(left).Position + Vector3.down * metres), seconds);

    /// <summary>
    /// The hand reaches a low world point the way a player does: the head stoops (which also crouches the
    /// character, <c>Locomotion.PhysicalCrouch</c>) until it is at most <see cref="StoopReach"/> above the point,
    /// while the hand moves onto it. A standing head with the hand on the ground is 1.5 m of arm. Rise again with
    /// <see cref="StandUp"/>.
    /// </summary>
    IEnumerator ReachDown(bool left, Func<Vector3> world, float seconds)
    {
        var rig = VRRig.Instance;
        if (headDrop <= 0f)
            stoopFrom = VRInput.HeadPosition.y;
        float from = headDrop;
        float start = Now;
        var hand = MoveTo(left, world, seconds);
        while (hand.MoveNext())
        {
            // Low enough that the point is in reach counting its distance out, not only its height: a pack 0.6 m
            // ahead with the eye 0.75 m above it is already 0.96 m away (run 47, vr.29).
            var p = rig.Origin.InverseTransformPoint(world());
            var outward = p - VRInput.HeadPosition;
            outward.y = 0f;
            const float R = MaxHandFromEye * 0.95f;
            float above = Mathf.Min(
                StoopReach,
                Mathf.Sqrt(Mathf.Max(0f, R * R - outward.sqrMagnitude))
            );
            float low = Mathf.Clamp(stoopFrom - p.y - above, 0f, MaxStoop);
            headDrop = Mathf.SmoothStep(from, low, (Now - start) / seconds);
            yield return hand.Current;
        }
    }

    /// <summary>
    /// One frame of a hand steered in a closed loop (a flame onto a fuse): when it heads past a player's reach of the
    /// eye, the head stoops deeper toward it, at a squat's pace, as a player crouches lower to follow their hand. Run
    /// 57's vr.88 carried the flame down onto the fuse from above with the head barely stooped, 1.17 m from the eye.
    /// </summary>
    void StoopToFollow(bool left)
    {
        const float R = MaxHandFromEye * 0.95f;
        var hand = Script(left).Position;
        var eye = ScriptedEye();
        var outward = hand - eye;
        outward.y = 0f;
        if ((hand - eye).magnitude <= R || outward.magnitude >= R)
            return;
        if (headDrop <= 0f)
            stoopFrom = VRInput.HeadPosition.y;
        float eyeY = hand.y + Mathf.Sqrt(R * R - outward.sqrMagnitude);
        float want = Mathf.Clamp(stoopFrom - eyeY, headDrop, MaxStoop);
        headDrop = Mathf.MoveTowards(headDrop, want, 1.5f * Time.unscaledDeltaTime);
    }

    /// <summary>Stands back up from <see cref="ReachDown"/>, bringing the <paramref name="left"/> hand (and what it
    /// grips) up to its rest pose.</summary>
    IEnumerator StandUp(bool left, float seconds = 0.5f)
    {
        HeadFrame(out var head, out var forward, out var right);
        if (headDrop > 0f)
            head.y = stoopFrom;
        head -= headLean;
        var rest = Rest(head, forward, left ? -right : right).Position;
        var from = Script(left).Position;
        float drop = headDrop;
        var lean = headLean;
        float start = Now;
        while (true)
        {
            float t = (Now - start) / seconds;
            SetHand(left, HandScript.Along(from.N(), rest.N(), t).U());
            headDrop = Mathf.SmoothStep(drop, 0f, t);
            headLean = lean * Mathf.SmoothStep(1f, 0f, t);
            if (t >= 1f)
                yield break;
            yield return null;
        }
    }

    /// <summary>The hand the scripted head looks toward (<see cref="LookAtHand"/>); null keeps the head as tracked.</summary>
    bool? glanceHand;

    /// <summary>Look along the hand's pointing ray (a point, an aimed item) rather than at the hand.</summary>
    bool glanceAlong;

    /// <summary>The scripted head's view direction now, easing toward <see cref="glanceWant"/>.</summary>
    Vector3 glanceDir,
        glanceWant;

    /// <summary>Waits (at most <paramref name="seconds"/>) for an active glance to finish turning, as a player's eyes
    /// land on the hand before they read what it shows.</summary>
    IEnumerator GlanceSettled(float seconds)
    {
        for (
            float end = Now + seconds;
            glanceHand != null && Vector3.Angle(glanceDir, glanceWant) > 3f && Now < end;

        )
            yield return null;
    }

    /// <summary>The level heading when the glance began. <see cref="HeadFrame"/> builds poses from it, so a turned
    /// head does not turn the step's hand targets with it.</summary>
    static Vector3? glanceHeading;

    /// <summary>
    /// From now until the step ends, the scripted head turns toward the <paramref name="left"/> hand as it moves (or,
    /// with <paramref name="along"/>, along its pointing ray), as a player watches the hand they grab, eat, use, place,
    /// cook or aim with: most of the way and within a comfortable neck (<see cref="HeadGlance"/>), easing in over
    /// about 0.3 s. Call it before acting. The cue's view check
    /// (<see cref="ExpectCue(bool, DenyReason, float, bool, float, bool)"/>) is then judged from a view a player has.
    /// </summary>
    void LookAtHand(bool left, bool along = false)
    {
        glanceHand = left;
        glanceAlong = along;
        glancePoint = null;
        if (glanceHeading == null)
        {
            glanceHeading = Flat(VRInput.HeadRotation * Vector3.forward);
            glanceDir = glanceWant = glanceHeading.Value;
        }
    }

    /// <summary>The world point the scripted head looks toward instead of a hand (<see cref="LookAtPoint"/>).</summary>
    Vector3? glancePoint;

    /// <summary>As <see cref="LookAtHand"/>, toward a world point: the control a laser presses, a kiosk walked up
    /// to. A player looks at the button they press (run 50: vr.130's ring 53 degrees off a level view).</summary>
    /// <param name="exact">The head points straight at it, none of the angle left to the eyes: for the game's head
    /// ray, which must land on the point (vr.589's fallback interact on a ground pack).</param>
    void LookAtPoint(Vector3 world, bool exact = false)
    {
        LookAtHand(false);
        glancePoint = world;
        glanceExact = exact;
    }

    /// <summary><see cref="LookAtPoint"/>'s exact aim.</summary>
    bool glanceExact;

    void EndGlance()
    {
        glanceHand = null;
        glancePoint = null;
        glanceHeading = null;
        glanceExact = false;
    }

    void BeginHands()
    {
        headDrop = 0f;
        headLean = Vector3.zero;
        flingHand = null;
        StopCircle();
        EndGlance();
        FreeTurn(true);
        FreeTurn(false);
        HeadFrame(out var head, out var forward, out var right);
        scriptLeft = Rest(head, forward, -right);
        scriptRight = Rest(head, forward, right);
        lastLeft = scriptLeft.Position;
        lastRight = scriptRight.Position;
        VRInput.TestOverride = applyHands ??= ApplyHands;
    }

    /// <summary>Hands the controllers back to the idle pose (or to nobody once the run has finished).</summary>
    void EndHands()
    {
        headDrop = 0f;
        headLean = Vector3.zero;
        flingHand = null;
        StopCircle();
        EndGlance();
        FreeTurn(true);
        FreeTurn(false);
        // No step inherits another's hand pose: buttons, touches (the thumb on the stick or a button), sticks and
        // skeletal curls back to the rest pose's, finger on the trigger and thumb lifted, as BeginHands starts.
        Neutral(ref scriptLeft);
        Neutral(ref scriptRight);
        VRInput.TestOverride = finished ? null : IdleHands;
    }

    /// <summary>
    /// Between hand steps of a VR run (never in hold mode): both hands rest in front of the face, so the desktop
    /// mirror and screenshots show them. Nothing is pressed and nothing moves, so the rest pose triggers nothing.
    /// </summary>
    internal static readonly Action IdleHands = ApplyIdle;

    static void ApplyIdle()
    {
        HeadFrame(out var head, out var forward, out var right);
        VRInput.Left = Idle(head, forward, -right, -30f);
        VRInput.Right = Idle(head, forward, right, 30f);
    }

    /// <summary>Head-relative rest in tracking space; <paramref name="roll"/> turns the palm (grip +X / -X) down.</summary>
    static HandState Idle(Vector3 head, Vector3 forward, Vector3 side, float roll) =>
        new()
        {
            Tracked = true,
            Position = head + side * 0.18f + Vector3.down * 0.25f + forward * 0.35f,
            // Fingers ahead, the wrist rolled about them, in the grip's frame.
            Rotation =
                Quaternion.LookRotation(forward, Vector3.up)
                * Quaternion.Euler(0f, 0f, roll)
                * HandToGrip,
        };

    /// <summary>Every input on a scripted hand back to the rest pose's, keeping where it is.</summary>
    static void Neutral(ref HandState s) =>
        s = new HandState
        {
            Tracked = s.Tracked,
            Position = s.Position,
            Rotation = s.Rotation,
            TriggerTouch = true,
        };

    static HandState Rest(Vector3 head, Vector3 forward, Vector3 side)
    {
        var p = head + side * 0.25f + Vector3.down * 0.35f + forward * 0.4f;
        return new HandState
        {
            Tracked = true,
            Position = p,
            Rotation = HandLook(p - head, Vector3.up),
            // A finger resting on the trigger: a closed grip is a fist, not a pointing hand.
            TriggerTouch = true,
        };
    }

    /// <summary>Called by the sampler every frame while a hand step runs; velocity comes from the scripted motion.</summary>
    void ApplyHands()
    {
        if (flingHand is bool fl)
            FlingStep(fl);
        if (circling)
            CircleStep();
        float dt = Time.unscaledDeltaTime;
        Emit(ref VRInput.Left, ref scriptLeft, ref lastLeft, dt);
        Emit(ref VRInput.Right, ref scriptRight, ref lastRight, dt);
        if (headDrop > 0f)
        {
            var p = VRInput.HeadPosition;
            p.y = stoopFrom - headDrop;
            VRInput.HeadPosition = p;
        }
        VRInput.HeadPosition += headLean;
        if (glanceHand is bool g && glanceHeading is { } heading)
        {
            ref var hand = ref Script(g);
            var origin = VRRig.Instance != null ? VRRig.Instance.Origin : null;
            var target =
                glancePoint is { } world && origin != null ? origin.InverseTransformPoint(world)
                : glanceAlong ? hand.Position + Rig.GripAxes.Fingers(hand.Rotation) * 3f
                : hand.Position;
            glanceWant =
                glanceExact && glancePoint != null
                    ? (target - VRInput.HeadPosition).normalized
                    : HeadGlance.Aim(heading.N(), (target - VRInput.HeadPosition).N()).U();
            glanceDir = Vector3.Slerp(glanceDir, glanceWant, 1f - Mathf.Exp(-10f * dt));
            VRInput.HeadRotation = Quaternion.LookRotation(glanceDir, Vector3.up);
        }
    }

    /// <summary><c>XRInputSampler.AfterSample</c> while the runner lives: under any override both hands aim along their
    /// fingers (<see cref="HandLook"/>), the aim pose a runtime would report with the grip. After the override, so
    /// overrides that edit a pose in place or write a fresh <see cref="HandState"/> (all-zero aim) are covered too.</summary>
    static void AimScriptedHands()
    {
        if (VRInput.TestOverride == null)
            return;
        AimAlongFingers(ref VRInput.Left);
        AimAlongFingers(ref VRInput.Right);
    }

    static void AimAlongFingers(ref HandState s)
    {
        s.AimPosition = s.Position;
        s.AimRotation = s.Rotation * GripFromHand;
    }

    static readonly Quaternion GripFromHand = Core.GripFrame.FromHand.U();

    static void Emit(ref HandState target, ref HandState script, ref Vector3 last, float dt)
    {
        script.Velocity = dt > 0f ? (script.Position - last) / dt : Vector3.zero;
        last = script.Position;
        target = script;
    }

    /// <summary>Back to rest, then the grips open and every button lets go, so nothing fires once the real
    /// controllers return.</summary>
    IEnumerator HandsRelease()
    {
        // A step timed out mid-fling leaves the fling driving its hand up; the rest pose takes over.
        flingHand = null;
        StopCircle();
        if (VRInput.TestOverride != applyHands || VRRig.Instance == null)
            yield break;
        // A step that ended stooped stands first, so the rest poses are the standing ones.
        if (headDrop > 0f || headLean != Vector3.zero)
        {
            headDrop = 0f;
            headLean = Vector3.zero;
            yield return null;
        }
        Calm(ref scriptLeft);
        Calm(ref scriptRight);
        HeadFrame(out var head, out var forward, out var right);
        var restLeft = Rest(head, forward, -right).Position;
        var restRight = Rest(head, forward, right).Position;
        yield return MoveTrack(true, restLeft, 0.3f);
        yield return MoveTrack(false, restRight, 0.3f);
        yield return Wait(0.2f);
        scriptLeft.Grip = scriptRight.Grip = 0f;
        yield return Wait(0.3f);
    }

    static void Calm(ref HandState s)
    {
        s.Trigger = 0f;
        s.Stick = Vector2.zero;
        s.Primary = s.Secondary = s.Menu = false;
    }

    void SetHand(bool left, Vector3 trackingPosition)
    {
        ref var s = ref Script(left);
        s.Position = trackingPosition;
        var away = trackingPosition - VRInput.HeadPosition;
        if (heldTurn[left ? 0 : 1] is { } turn)
            s.Rotation = turn;
        else if (away.sqrMagnitude > 1e-4f)
            s.Rotation = HandLook(away, Vector3.up);
    }

    /// <summary>Per hand, a turn the step chose (a palm laid flat, a torch tipped, a drink tipped to the lips) that
    /// <see cref="SetHand"/> keeps instead of re-aiming the hand from the head. Re-aimed every frame, the turn was
    /// lost on the way: vr.275's palm went edge-on to the statue (issue #4), vr.161's opening swung about the mouth
    /// (issue #16).</summary>
    readonly Quaternion?[] heldTurn = new Quaternion?[2];

    /// <summary>Turns the scripted hand to <paramref name="tracking"/> and keeps it there through moves until
    /// <see cref="FreeTurn"/> or the end of the step.</summary>
    void HoldTurn(bool left, Quaternion tracking)
    {
        heldTurn[left ? 0 : 1] = tracking;
        Script(left).Rotation = tracking;
    }

    void FreeTurn(bool left) => heldTurn[left ? 0 : 1] = null;

    static readonly Vector3 FingersLocal = new(
        Core.GripFrame.Fingers.X,
        Core.GripFrame.Fingers.Y,
        Core.GripFrame.Fingers.Z
    );

    static readonly Quaternion HandToGrip = Quaternion.Inverse(
        new Quaternion(
            Core.GripFrame.FromHand.X,
            Core.GripFrame.FromHand.Y,
            Core.GripFrame.FromHand.Z,
            Core.GripFrame.FromHand.W
        )
    );

    /// <summary>A scripted grip rotation for a hand whose fingers point along <paramref name="fingers"/> with the thumb
    /// side toward <paramref name="thumb"/> (GripFrame: the grip's own +Z runs along the handle, its -Y along the
    /// fingers). Every scripted rotation is written this way, and a scripted hand aims along its fingers
    /// (<see cref="AimScriptedHands"/>), so a pose that points the hand at a target also aims at it.</summary>
    static Quaternion HandLook(Vector3 fingers, Vector3 thumb) =>
        Quaternion.LookRotation(fingers, thumb) * HandToGrip;

    /// <summary>Eased move of one hand onto a world point, re-read every frame (it may move).</summary>
    IEnumerator MoveTo(bool left, Func<Vector3> world, float seconds)
    {
        var rig = VRRig.Instance;
        var from = Script(left).Position;
        float start = Now;
        while (true)
        {
            float t = (Now - start) / seconds;
            var goal = rig.Origin.InverseTransformPoint(world());
            SetHand(left, HandScript.Along(from.N(), goal.N(), t).U());
            if (t >= 1f)
                yield break;
            yield return null;
        }
    }

    /// <summary>Eased move of one hand to a tracking-space point.</summary>
    IEnumerator MoveTrack(bool left, Vector3 tracking, float seconds)
    {
        var from = Script(left).Position;
        float start = Now;
        while (true)
        {
            float t = (Now - start) / seconds;
            SetHand(left, HandScript.Along(from.N(), tracking.N(), t).U());
            if (t >= 1f)
                yield break;
            yield return null;
        }
    }

    IEnumerator GripTo(bool left, float value, float seconds)
    {
        float from = Script(left).Grip;
        float start = Now;
        while (true)
        {
            float t = Mathf.Clamp01((Now - start) / seconds);
            Script(left).Grip = Mathf.Lerp(from, value, t);
            if (t >= 1f)
                yield break;
            yield return null;
        }
    }

    /// <summary>Closes the grip on the held item and waits out the closing fist before a scripted trigger use: a
    /// trigger squeezed within <see cref="UseTrigger.SettleSeconds"/> of its grip is part of the fist and no use until
    /// it opens (<see cref="UseTrigger.InFist"/>, issue #48), which is not the deliberate squeeze these steps
    /// play. Waited out on the mod's clock: its window runs from the frame it saw the grip close, and a wait timed
    /// from this ramp ended inside it in 2 of 20 launches, so the torch never lit (vr.87, #63).</summary>
    IEnumerator GripForUse(bool left)
    {
        yield return GripTo(left, 1f, 0.1f);
        yield return WaitFor(() => PhysicalInteraction.FistSettled(left), 2f);
        if (!PhysicalInteraction.FistSettled(left))
            Plugin.Log.LogWarning(
                "[selftest] the grip never read as a settled fist in 2 s: a trigger use that follows may be muted"
            );
    }

    /// <summary>The head and its level forward and right in tracking space.</summary>
    static void HeadFrame(out Vector3 head, out Vector3 forward, out Vector3 right)
    {
        head = VRInput.HeadPosition;
        forward = glanceHeading ?? Flat(VRInput.HeadRotation * Vector3.forward);
        right = Vector3.Cross(Vector3.up, forward);
    }

    /// <summary>The level direction of <paramref name="v"/>, a unit vector; for a level distance, <see cref="FlatDistance"/>.</summary>
    static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward;
    }

    // ---------------------------------------------------------------- game state helpers

    /// <summary>Gives an item to the hand through the game (<c>GameUtils.InstantiateAndGrab</c>) and waits for it.
    /// <paramref name="judgeSlip"/> false logs the equip weld's slip instead of judging it, for a step that moves the hand
    /// against a held-back item inside the watch (<see cref="EquipWeldCheck"/>).</summary>
    IEnumerator GiveAndHold(Item item, bool? left = null, bool judgeSlip = true)
    {
        if (item == null)
        {
            Fail("item not in the database");
            yield break;
        }
        yield return SlotSettled();
        var driver = AvatarPoseDriver.Of(Character.localCharacter);
        int equipWelds = driver != null ? driver.EquipWelds : 0;
        if (
            left is { } hand ? !SandboxActions.GiveItem(item, hand) : !SandboxActions.GiveItem(item)
        )
        {
            Fail(SandboxActions.LastMessage);
            yield break;
        }
        yield return Until(() => Holding(item), 5f, "given item not in hand");
        if (!stepOk)
        {
            // Name the body's state and where the item went (#281: a thrown body never got the give).
            failNote += "; " + GiveMissState(item);
            yield break;
        }
        // As master the give equips synchronously, so Until can pass before CharacterInput.Sample's
        // PhysicalInteraction.TrackHeldItem picks the holding hand: wait one Update so LocalHold.ItemInLeftHand is current.
        yield return null;
        if (stepOk)
            spawned.Add(HeldItem().gameObject);
        // Judged beside the step, which goes on at once: vr.321 turns the hand to aim before the equip attaches.
        if (stepOk && driver != null)
            StartCoroutine(EquipWeldCheck(driver, equipWelds, item.name, stepSerial, judgeSlip));
    }

    /// <summary>An equip's weld moves and turns the hand's body by no more than float error in one write, so neither the
    /// locked joint nor the arm closes a gap in one solve: on a hand change a hand turned 145
    /// degrees off its new grip spun the RopeShooter about it and threw the body (#230), and the ClimbingSpike the
    /// equip had put short of a wall was pulled 0.38 m onto the hand with jolts of 82-191 m/s² (#393). The equip
    /// attaches three physics ticks after the give (CharacterItems.cs:600-637).</summary>
    IEnumerator EquipWeldCheck(
        AvatarPoseDriver driver,
        int before,
        string name,
        int step,
        bool judgeSlip = true
    )
    {
        yield return WaitFor(() => driver == null || driver.EquipWelds != before, 1f);
        if (driver == null || driver.EquipWelds == before || step != stepSerial)
            yield break;
        int welds = driver.EquipWelds;
        // How fast the item then slips against its hand: a joint closing a gap reads tens of m/s here (#230: the
        // RopeShooter at 127-473 about a hand at 40-177). The hand's own speed is no measure: catching up with a hand
        // change's item it read 6-10 m/s with the item carried rigidly (vr.393).
        yield return Wait(EquipWeldWatch);
        if (driver == null || driver.EquipWelds != welds || step != stepSerial)
            yield break;
        string kind = driver.EquipWeldPicked ? "hand change" : "equip";
        Plugin.Log.LogInfo(
            F(
                $"[selftest] {name} {kind} weld moved the hand's body {driver.EquipWeldGap:0.000} m and turned it {driver.EquipWeldTurn:0.0} deg in one write; then the hand at most {driver.EquipWeldPeakHand:0.00} m/s, the item slipping against it at most {driver.EquipWeldPeakSlip:0.00} m/s{(judgeSlip ? "" : " (logged, not judged: the step moves the hand inside the watch)")}"
            )
        );
        // The move is logged, not judged: an equip's weld rides its gap and moves no hand (#393).
        if (
            driver.EquipWeldTurn > EquipWeldTurnMax
            || (judgeSlip && driver.EquipWeldPeakSlip > EquipWeldSlipMax)
        )
            Fail(
                F(
                    $"{name}: the {kind} weld turned the hand's body {driver.EquipWeldTurn:0.0} deg in one write, then the item slipped against the hand at {driver.EquipWeldPeakSlip:0.00} m/s (limits {EquipWeldTurnMax} deg, {EquipWeldSlipMax} m/s)"
                )
            );
    }

    /// <summary>Seconds after an equip's weld its speeds are read over (AvatarPoseDriver.EquipWatch, 0.25 s), with a
    /// frame to spare.</summary>
    const float EquipWeldWatch = 0.3f;

    /// <summary>Seconds a step waits after <see cref="GiveAndHold"/> before it warps the body: the equip attaches up to
    /// three physics ticks after the give, then the <see cref="EquipWeldWatch"/>. A warp inside the watch moves the body
    /// and the item each its own way (Character.cs:1954-1972), and the item read 2-10 m/s against the hand with no gap
    /// to close (vr.215, vr.315); waited out, 0.01-0.02 m/s.</summary>
    const float EquipWeldSettle = 0.5f;

    /// <summary>Fastest a just-welded item may slip against its hand, m/s: the weld's anchor rides at most 0.6 m/s
    /// (Core AnchorRideOut.Step a tick), a joint closing a gap read 127-473 (#230).</summary>
    const float EquipWeldSlipMax = 2f;

    /// <summary>What a weld may move (vr.393, every weld of the step) and turn (every give's equip weld) the hand's body in
    /// one write: float error only.</summary>
    const float EquipWeldGapMax = 0.01f;
    const float EquipWeldTurnMax = 1f;

    /// <summary>
    /// Waits out the game's own pickup lockout (0.25 s after an equip, Item.cs:580), which
    /// <c>GameUtils.InstantiateAndGrabRPC</c> skips by zeroing its clock (GameUtils.cs:268). An eaten item that cannot be
    /// pocketed (a Mandrake, a Scorpion) empties its slot at once but equips it again only 0.15 s later
    /// (CharacterItems.EquipSlot, CharacterItems.cs:498-512). An item given in between took the emptied slot, and the late
    /// equip swapped it for a second copy of itself: "left the hand before any use", still holding it (#369).
    /// </summary>
    static IEnumerator SlotSettled() =>
        WaitFor(
            () =>
                Character.localCharacter == null
                || Character.localCharacter.refs.items.lastEquippedSlotTime + 0.25f <= Time.time,
            1f
        );

    /// <summary>Why a give may not have reached the hand: the body's state, what the game's interact hovers and
    /// where items with the given id are (a pocket slot, the ground).</summary>
    static string GiveMissState(Item item)
    {
        var c = Character.localCharacter;
        if (c == null)
            return "no local character";
        var slots = new List<string>();
        if (c.player != null)
            foreach (var slot in c.player.itemSlots)
                if (!slot.IsEmpty() && slot.prefab != null && slot.prefab.itemID == item.itemID)
                    slots.Add(F($"{slot.itemSlotID}"));
        int ground = 0;
        foreach (var it in FindObjectsByType<Item>(FindObjectsSortMode.None))
            if (it.itemID == item.itemID && it.itemState == ItemState.Ground)
                ground++;
        var hovered = Interaction.instance != null ? Interaction.instance.currentHovered : null;
        return F(
            $"give missed: in hand {Name(HeldItem())}, in pocket slot {(slots.Count > 0 ? string.Join(",", slots) : "none")}, on the ground {ground}; grounded {c.data.isGrounded}, fallen {c.data.fallSeconds:0.0} s, climbing {c.data.isClimbingAnything}, passed out {c.data.passedOut}; game hovers {(hovered is Component h && h != null ? h.name : hovered == null ? "nothing" : hovered.GetType().Name)}"
        );
    }

    static AvatarPose PoseOf(Character c)
    {
        var driver = AvatarPoseDriver.Of(c);
        return driver != null ? driver.Pose : default;
    }

    /// <summary>Empties hotbar slots 0-2 (<c>Player.EmptySlot</c>, Player.cs:216) so a given or grabbed item gets a
    /// real slot, not the overflow one. Only with empty hands.</summary>
    static void EmptyHotbar(Character c)
    {
        if (c.player == null || c.data.currentItem != null)
            return;
        for (byte i = 0; i < 3; i++)
        {
            var slot = c.player.GetItemSlot(i);
            if (slot != null && !slot.IsEmpty())
                c.player.EmptySlot(Optionable<byte>.Some(i));
        }
    }

    void SnapshotItems()
    {
        itemsBefore.Clear();
        foreach (var item in FindObjectsByType<Item>(FindObjectsSortMode.None))
            itemsBefore.Add(item.GetInstanceID());
    }

    /// <summary>A world item (<c>Item.itemState</c> Ground, Item.cs:286) that appeared since the snapshot.</summary>
    Item NewItem(ushort itemID)
    {
        foreach (var item in FindObjectsByType<Item>(FindObjectsSortMode.None))
        {
            if (
                item.itemID == itemID
                && item.itemState == ItemState.Ground
                && !itemsBefore.Contains(item.GetInstanceID())
            )
                return item;
        }
        return null;
    }

    /// <summary>Items dropped or thrown during a hand step are new world instances; remove them.</summary>
    void SweepNewItems()
    {
        foreach (var item in FindObjectsByType<Item>(FindObjectsSortMode.None))
        {
            if (item.itemState != ItemState.Ground || itemsBefore.Contains(item.GetInstanceID()))
                continue;
            var view = item.GetComponent<PhotonView>();
            if (view != null && (view.IsMine || PhotonNetwork.IsMasterClient))
                PhotonNetwork.Destroy(item.gameObject);
        }
    }

    /// <summary>
    /// The face <see cref="FindWall"/> picked, seen from the body after the warp: along -normal at
    /// <paramref name="upFromCenter"/> above the body centre, then at the height FindWall found the face, then straight
    /// at that point. FindWall only proves the face 0.3-1.6 m above the standing spot, so a low ledge can end below
    /// the body centre: vr13 cast at 2.96 m (vr.15) and 3.15 m (vr.44) over faces found at 2.71 m and 2.68 m.
    /// </summary>
    static bool WallInFront(Character c, RaycastHit wall, float upFromCenter, out RaycastHit hit)
    {
        var normal = Flat(wall.normal);
        var body = c.Center;
        var atFace = new Vector3(body.x, wall.point.y, body.z);
        return Terrain(body + Vector3.up * upFromCenter, -normal, 2f, out hit)
            || Terrain(atFace, -normal, 2f, out hit)
            || Terrain(atFace, (wall.point - atFace).normalized, 2f, out hit);
    }

    /// <summary>
    /// The nearest steep terrain face with a walkable spot 0.6 m in front of it and still there 1.2 m higher, so the
    /// climb has room to rise. The daily map varies, so the search casts from the character and two rings around it
    /// (15 m and 35 m); with nothing there, from every suitcase and campfire of the active segment, which the game
    /// scatters along its whole climb. A warp reaches whichever wins, the one nearest the character.
    /// </summary>
    const string NoWall =
        "no climbable wall with walkable ground in front near the player or any suitcase or campfire of this segment";

    /// <summary>No wall for a climb step. Offline the sandbox's test wall always stands one up (FindWall, LungeWall), so
    /// none there is a broken fixture and fails the step instead of skipping it with every climb step after it;
    /// online, where no test wall can be placed, the map may simply have none.</summary>
    void NoWallFound() =>
        SetupFailed(
            Photon.Pun.PhotonNetwork.OfflineMode
                ? "not even the sandbox test wall gave a climbable face: " + NoWall
                : NoWall
        );

    /// <summary>
    /// A step could not build its own fixture (a spawn, a hand emptied, a pose its script sets up). Offline the
    /// sandbox controls all of that, so it is a harness or product failure and FAILs as <c>setup failed: ...</c>
    /// rather than hiding as a SKIP; online, where the room and the other player decide, it SKIPs as
    /// <c>could not set up: ...</c> (<see cref="SetupSkip"/>).
    /// </summary>
    void SetupFailed(string what)
    {
        if (Photon.Pun.PhotonNetwork.OfflineMode)
            Fail("setup failed: " + what);
        else
            SetupSkip(what);
    }

    /// <summary>Least rise (m) of the body or its climb point for <see cref="PullDown"/>'s 0.4 m arm pull: about 60% of
    /// it. Runs measured 0.40 m (vr.15) and 0.41-0.42 m (vr.42); 0.1 m passed a pull that lost most of its motion.</summary>
    const float MinPullRise = 0.25f;

    /// <param name="headroom">Metres above the face that must still be climbable (vr.46's lunge rises past 1.2 m).</param>
    static bool FindWall(Character c, out RaycastHit wall, out Vector3 stand, float headroom = 1.2f)
    {
        wall = default;
        stand = default;
        float best = float.MaxValue;
        var home = c.Center;
        // Offline the sandbox's test wall comes first: the daily map can put the nearest face on a slab (PEAK 3.0.1,
        // 63-65 deg from up), where vanilla drops a climb that moves on any face flatter than 50 deg
        // (CharacterClimbing.cs:473-485) and the pull tops out and slides back.
        if (PhotonNetwork.OfflineMode && SandboxActions.PlaceWall() != null)
        {
            WallsFrom(home, home, headroom, ref best, ref wall, ref stand);
            if (best < float.MaxValue)
                return true;
        }
        WallsFrom(home, home, headroom, ref best, ref wall, ref stand);
        foreach (float radius in WallRings)
        {
            for (int o = 0; o < 8; o++)
            {
                var spot = home + Quaternion.Euler(0f, o * 45f, 0f) * Vector3.forward * radius;
                WallsFrom(spot, home, headroom, ref best, ref wall, ref stand);
            }
        }
        if (best < float.MaxValue)
            return true;
        foreach (var lug in FindObjectsByType<Luggage>(FindObjectsSortMode.None))
            WallsFrom(lug.transform.position, home, headroom, ref best, ref wall, ref stand);
        foreach (var fire in FindObjectsByType<Campfire>(FindObjectsSortMode.None))
            WallsFrom(fire.transform.position, home, headroom, ref best, ref wall, ref stand);
        // Nothing on today's map: the sandbox's test wall ahead of the player.
        if (best == float.MaxValue && SandboxActions.PlaceWall() != null)
            WallsFrom(home, home, headroom, ref best, ref wall, ref stand);
        return best < float.MaxValue;
    }

    /// <summary>Rings (m) around the player <see cref="FindWall"/> searches; online, where no test wall can be
    /// placed, it reaches further for a steep enough face.</summary>
    static readonly float[] WallRings = { 15f, 35f, 60f };

    /// <summary>Steepest-to-flattest bound (deg from up) a climb wall keeps from the hold up through the pull.</summary>
    const float MinWallAngle = 68f;

    /// <summary>Heights (m over the hold) the face must stay steep at: the pull lifts the body about this far.</summary>
    static readonly float[] WallProfileHeights = { 0.25f, 0.5f, 0.75f, 1f };

    /// <summary>The angle profile (deg from up at the hold and above it) of the last wall <see cref="FindWall"/> chose.</summary>
    internal static string WallProfile = "";

    /// <summary>One <see cref="FindWall"/> seed: 24 level rays at three heights within 40 m of
    /// <paramref name="spot"/>; keeps a face nearer <paramref name="home"/> than <paramref name="best"/> that
    /// <paramref name="also"/> takes.</summary>
    static void WallsFrom(
        Vector3 spot,
        Vector3 home,
        float headroom,
        ref float best,
        ref RaycastHit wall,
        ref Vector3 stand,
        Func<RaycastHit, bool> also = null
    )
    {
        const int Rays = 24;
        const float Range = 40f;
        foreach (float h in new[] { 0.2f, 2f, 5f })
        {
            var origin = spot + Vector3.up * h;
            for (int i = 0; i < Rays; i++)
            {
                var dir = Quaternion.Euler(0f, i * 360f / Rays, 0f) * Vector3.forward;
                if (!Terrain(origin, dir, Range, out var hit))
                    continue;
                float away = Vector3.Distance(home, hit.point);
                if (away >= best)
                    continue;
                float angle = Vector3.Angle(hit.normal, Vector3.up);
                if (angle < MinWallAngle || angle > 115f)
                    continue;
                // Steep all the way through the pull: a slab above the hold drops the moving climb.
                string profile = F($"{angle:0}");
                bool steep = true;
                foreach (float up in WallProfileHeights)
                {
                    if (!Terrain(origin + Vector3.up * up, dir, hit.distance + 1f, out var above))
                    {
                        steep = false;
                        break;
                    }
                    float a = Vector3.Angle(above.normal, Vector3.up);
                    profile += F($"/{a:0}");
                    if (a < MinWallAngle || a > 115f)
                    {
                        steep = false;
                        break;
                    }
                }
                if (!steep)
                    continue;
                if (
                    !Terrain(origin + Vector3.up * headroom, dir, hit.distance + 1.5f, out var high)
                    || !ClimbRules.GrabAngleOk(Vector3.Angle(high.normal, Vector3.up))
                )
                    continue;
                var front = hit.point + Flat(hit.normal) * 0.6f;
                if (
                    !Terrain(front + Vector3.up * 2f, Vector3.down, 6f, out var ground)
                    || Vector3.Angle(ground.normal, Vector3.up) > 40f
                )
                    continue;
                // Chest height over that ground still meets the wall: the face starts at the standing spot's level.
                float rise = hit.point.y - ground.point.y;
                if (rise < 0.3f || rise > 1.6f || (also != null && !also(hit)))
                    continue;
                best = away;
                wall = hit;
                stand = ground.point + Vector3.up * 0.1f;
                WallProfile = F(
                    $"{hit.collider.name}, deg from up at the hold and up to 1 m above: {profile}"
                );
            }
        }
    }
}
