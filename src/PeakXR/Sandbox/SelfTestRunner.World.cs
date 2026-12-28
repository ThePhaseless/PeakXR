using System;
using System.Collections;
using System.Collections.Generic;
using Peak;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Interact;
using PeakXR.Interact.Lights;
using PeakXR.Interact.Physical;
using PeakXR.UI.Affordances;
using PeakXR.UI.Menu;
using PeakXR.UI.RunFlow;
using PeakXR.UI.Spatial;
using PeakXR.UI.World;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Zorro.Core;
using Object = UnityEngine.Object;

namespace PeakXR.Sandbox;

/// <summary>
/// Steps owned by WP5 (world objects and run flow): the campfire friends-far refusal, the revival statue touch, lid
/// progress, cook refusals, the Book of Bones over a skeleton, a flame on a lit fuse, the full altar and
/// the effigy with nobody down. Prop steps warp to the prop and back (<see cref="WarpBack"/>); a prop the loaded map
/// lacks skips the step with the reason.
/// </summary>
internal sealed partial class SelfTestRunner
{
    IEnumerator WorldSteps()
    {
        yield return SettleIn();
        yield return HandStep("vr.80-campfire-far", 30f, CampfireFarStep());
        yield return WarpBack();
        yield return HandStep("vr.275-revive-statue", 60f, StatueStep());
        yield return WarpBack();
        yield return HandStep("vr.82-lid-progress", 40f, LidProgressStep());
        yield return WarpBack();
        // Restoring: the step may stand on a test ledge (LedgeBeside), which must go after it.
        yield return Restoring("vr.82b-lid-lift-coach", 280f, LidLiftCoachStep());
        yield return WarpBack();
        yield return HandStep("vr.83-cook-cant-use", 40f, CookCantUseStep());
        yield return WarpBack();
        yield return ItemStep("vr.83b-cook-not-lit", AppleFragment, 40f, CookNotLitStep);
        yield return WarpBack();
        yield return ItemStep("vr.83c-cook-warmth", AppleFragment, 40f, CookWarmthStep);
        yield return WarpBack();
        yield return HandStep("vr.84-book-of-bones", 30f, BookStep(usedUp: false));
        yield return HandStep("vr.84b-book-used-up", 30f, BookStep(usedUp: true));
        yield return HandStep("vr.584-book-carried-past", 45f, HandCheckBookPastStep());
        // 55 s: FlameToFuse's stand check can step down up to four times, about 3.1 s per warp (#193).
        yield return ItemStep("vr.87-fuse-lit", "Torch", 55f, FuseLitStep);
        yield return WarpBack();
        yield return ItemStep("vr.88-scout-cannon", "Torch", 55f, CannonStep);
        yield return WarpBack();
        yield return HandStep("vr.92-checkpoint", 40f, CheckpointStep());
        yield return HandStep("vr.94-effigy-nobody-down", 20f, EffigyStep());
    }

    /// <summary>The steps before this package can leave the player passed out (vr.105 gives up); the revive warps,
    /// and a step whose settle starts during that warp fails it (vr33: "a new warp before the old one wrapped up").
    /// Revive first and wait for the warp and the body to finish.</summary>
    static IEnumerator SettleIn()
    {
        Recover();
        var c = Character.localCharacter;
        if (c == null)
            yield break;
        yield return WaitFor(
            () => !c.warping && !c.data.passedOut && !c.data.fullyPassedOut && !c.data.dead,
            10f
        );
        yield return Wait(2f);
    }

    /// <summary>
    /// vr.80: a bare-hand grip on an unlit campfire's logs with a scout outside <c>moraleBoostRadius</c>
    /// (Campfire.cs:327-338, EveryoneInRange :387-398) is refused with the FriendsFar buzz alone (no ring, no tint: the
    /// game's own prompt names who is away, Campfire.cs:273-280) and the fire stays unlit.
    /// Solo, the radius is shrunk for the step so the player counts as the one away (a named shortcut: the real case,
    /// another scout outside the radius, needs a second player and is the MP fire step's). The hand grips the near
    /// side of the log pile with the head stooped, as a player kneels at a fire (<see cref="GripLogs"/>).
    /// </summary>
    IEnumerator CampfireFarStep()
    {
        var fire = UnlitCampfire(_ => true, out var was);
        if (fire == null)
        {
            stepSkip = "no campfire loaded";
            yield break;
        }
        float radius = fire.moraleBoostRadius;
        try
        {
            yield return ApproachFire(ItemGestures.FireBase(fire));
            fire.moraleBoostRadius = 0.05f;
            bool left = !VRInput.LeftHanded;
            yield return GripLogs(left, fire);
            if (!stepOk)
                yield break;
            Affordance.ResetGate();
            LookAtHand(left);
            float mark = CueMark();
            yield return GripTo(left, 1f, 0.1f);
            float eyeHand = Vector3.Distance(
                VRRig.Instance.Head.position,
                VRRig.Instance.Hand(left).position
            );
            yield return ExpectBuzz(left, DenyReason.FriendsFar, mark, 2f);
            var cue = cueNote;
            yield return ShotAt("vr-80-campfire-far", VRRig.Instance.Hand(left).position);
            yield return ShotAt("vr-80-campfire-prompt", fire.Center());
            var small = new List<string>();
            string prompt = PromptPartsSize(small);
            yield return GripTo(left, 0f, 0.1f);
            if (!stepOk)
                yield break;
            if (fire.state != Campfire.FireState.Off)
                Fail($"{fire.name} changed to {fire.state} with a scout away");
            else if (small.Count > 0)
                Fail(string.Join("; ", small));
            else
                stepNote = F(
                    $"{fire.name}: {cue}; {prompt}; eye-hand {eyeHand:0.00} m, stooped {headDrop:0.00} m; shortcut: moraleBoostRadius shrunk to 0.05 m so the lone player counts as the scout away"
                );
        }
        finally
        {
            fire.moraleBoostRadius = radius;
            RestoreFire(fire, was);
        }
    }

    /// <summary>
    /// The nearest campfire a step can use unlit: an unlit one, else a lit one set back to unlit locally
    /// (<c>Campfire.state</c>, Campfire.cs:105-116; its flames stay drawn). vr.26 lights the beach's own fire and every
    /// segment jump lights the one behind it (<c>PreviousCampfire.LightWithoutReveal</c>, MapHandler.cs:927), so a
    /// run otherwise has no unlit fire left. Restore with <see cref="RestoreFire"/>.
    /// </summary>
    static Campfire UnlitCampfire(
        Func<Campfire, bool> ok,
        out (Campfire.FireState State, bool Forced) was
    )
    {
        var c = Character.localCharacter;
        var fire = Nearest<Campfire>(
            c.Center,
            f => !f.Lit && f.state == Campfire.FireState.Off && ok(f)
        );
        if (fire == null)
            fire = Nearest<Campfire>(c.Center, f => f.state != Campfire.FireState.Spent && ok(f));
        was = fire != null ? (fire.state, fire.forceLit) : (Campfire.FireState.Off, false);
        if (fire != null)
        {
            // Lit is state Lit or forceLit (Campfire.cs:120-130): clear both (vr40 still cooked on a reset fire).
            fire.state = Campfire.FireState.Off;
            fire.forceLit = false;
        }
        return fire;
    }

    /// <summary>
    /// The bare hand onto an unlit fire's logs the way a player reaches them: the near side of the log pile (its
    /// renderer, <c>Campfire.mainRenderer</c>, the first child renderer, Campfire.cs:143, whose bounds centre is
    /// <c>Center</c>, :268) toward the eyes, at the pile's mid-height and 8 cm in so the grip sphere takes a log, with
    /// the head stooped over it (<see cref="ReachDown"/>). The pile's centre from the stand distance was some 1.3 m from
    /// a standing eye (round 1 audit). Fails past a player's reach (<see cref="OverReach"/>).
    /// </summary>
    IEnumerator GripLogs(bool left, Campfire fire)
    {
        var logs = fire.GetComponentInChildren<Renderer>();
        var b = logs != null ? logs.bounds : new Bounds(fire.Center(), Vector3.zero);
        var eye = VRRig.Instance.Head.position;
        var near = b.ClosestPoint(new Vector3(eye.x, b.center.y, eye.z));
        var grip = Vector3.MoveTowards(near, b.center, 0.08f);
        yield return ReachDown(left, () => grip, 0.6f);
        if (OverReach(left) is { } far)
            Fail(
                F(
                    $"{far}: logs' near side {FlatDistance(Character.localCharacter.Center, grip):0.00} m from the body, stooped {headDrop:0.00} m"
                )
            );
    }

    /// <summary>Puts back what <see cref="UnlitCampfire"/> changed, unless the step lit the fire for real.</summary>
    static bool HasFireAhead(Segment from)
    {
        foreach (var f in FindObjectsByType<Campfire>(FindObjectsSortMode.None))
        {
            if (f != null && f.advanceToSegment > from && f.state != Campfire.FireState.Spent)
                return true;
        }
        return false;
    }

    static void RestoreFire(Campfire fire, (Campfire.FireState State, bool Forced) was)
    {
        if (fire == null || fire.state != Campfire.FireState.Off)
            return;
        fire.state = was.State;
        fire.forceLit = was.Forced;
    }

    /// <summary>
    /// vr.275: an open palm laid on the nearest closed revival statue (<c>RespawnChest</c>, RespawnChest.cs:6) runs
    /// the game's interact cast with the progress ramp on that hand; taken off, the cast cancels; laid back on, it
    /// finishes and the statue is spent (with nobody down it gives items, RespawnChest.cs:56-60). A palm laid on the
    /// spent statue then gets the UsedUp buzz at the hand (no ring, no tint).
    /// </summary>
    IEnumerator StatueStep()
    {
        var c = Character.localCharacter;
        var statue = Nearest<RespawnChest>(c.Center, r => !r.IsOpen);
        if (statue == null || !Setting("Interaction", "TouchStatue", true))
        {
            stepSkip =
                statue == null
                    ? "no closed revival statue in the active segment"
                    : "Interaction.TouchStatue is off";
            yield break;
        }
        var cols = statue.GetComponentsInChildren<Collider>();
        var bounds = new Bounds(statue.Center(), Vector3.zero);
        foreach (var col in cols)
        {
            if (col.enabled && !col.isTrigger)
                bounds.Encapsulate(col.bounds);
        }
        yield return WarpFacing(
            bounds.center,
            Mathf.Max(bounds.extents.x, bounds.extents.z) + 0.45f
        );
        bool left = VRInput.LeftHanded;
        var interaction = Interaction.instance;
        float mark = CueMark();
        yield return LayPalm(left, cols);
        float progress = 0f;
        // RespawnStatue looks the statue up once a second: up to that, the dwell, then the cast.
        for (float end = Now + 3f; Now < end && progress < 0.2f; )
        {
            if (interaction != null && ReferenceEquals(interaction.currentHeldInteractible, statue))
                progress = interaction.constantInteractableProgress;
            yield return null;
        }
        if (progress <= 0f)
        {
            Fail(
                $"a palm on {statue.name} did not start its cast; touched {RespawnStatue.Touched != null}, "
                    + PalmOnStatue(left, statue)
            );
            yield break;
        }
        yield return ExpectFeel(left, CueFeel.Progress, mark, within: 0f);
        if (!stepOk)
            yield break;
        var ramp = cueNote;
        yield return ShotAt("vr-275-statue-cast", statue.Center());
        // Collected and failed at the end, so the cancel and cast checks still run.
        var small = new List<string>();
        var touchSize = PromptPartsSize(small);
        LiftPalm(left);
        yield return Wait(0.3f);
        bool held =
            interaction != null
            && ReferenceEquals(interaction.currentHeldInteractible, statue)
            && interaction.constantInteractableProgress >= progress;
        if (held)
        {
            Fail($"the cast went on after the hand came off at {progress:0.00}");
            yield break;
        }
        yield return LayPalm(left, cols);
        yield return WaitFor(
            () => statue.IsSpent,
            GameTiming.Budget(GameTiming.InteractSeconds(statue, c), 2f)
        );
        LiftPalm(left);
        if (!statue.IsSpent)
        {
            Fail($"a palm held on {statue.name} did not finish its cast; ramp {ramp}");
            yield break;
        }
        yield return Wait(0.5f);
        Affordance.ResetGate();
        float spentMark = CueMark();
        yield return LayPalm(left, cols);
        yield return ExpectBuzz(left, DenyReason.UsedUp, spentMark, 2f);
        yield return ShotAt("vr-275-statue-spent", statue.Center());
        LiftPalm(left);
        if (stepOk && small.Count > 0)
            Fail(string.Join("; ", small) + $"; {touchSize}");
        else if (stepOk)
            stepNote =
                $"{statue.name}: cast to {progress:0.00}, cancelled off the hand, finished on it; ramp {ramp}; {touchSize}; spent: {cueNote}";
    }

    /// <summary>What RespawnStatue's touch test sees of the scripted palm: the statue it looked up, and the palm's
    /// distance to the statue's surface and facing toward it (RespawnStatue.On needs 0.06 m and 0.5).</summary>
    static string PalmOnStatue(bool left, RespawnChest statue)
    {
        var looked = RespawnStatue.Looked;
        var hand = VRRig.Instance.Hand(left);
        if (hand == null)
            return "no hand";
        var to = RespawnStatue.Surface(hand.position) - hand.position;
        var palm = left ? hand.right : -hand.right;
        float facing = to.sqrMagnitude > 1e-8f ? Vector3.Dot(palm, to.normalized) : 1f;
        return F(
            $"looked up {(looked == null ? "none" : looked == statue ? "this statue" : looked.name)}, palm {to.magnitude:0.000} m from its surface facing it {facing:0.00}, grip action {PhysicalInteraction.HandAction(left)}"
        );
    }

    /// <summary>One scripted hand open, palm flat on the nearest of <paramref name="cols"/> at chest height on its
    /// side of the head. <see cref="HeadFrame"/> is tracking space and the colliders world space, so the probe goes
    /// into the world first (issue #4: read as a world point it sat by the map's origin, met no surface within
    /// 100 m and sent the palm 203 m from the statue).</summary>
    IEnumerator LayPalm(bool left, Collider[] cols)
    {
        var rig = VRRig.Instance;
        HeadFrame(out var eye, out _, out var right);
        var head = rig.Origin.TransformPoint(eye);
        var probe = rig.Origin.TransformPoint(
            eye + Vector3.down * 0.35f + (left ? -right : right) * 0.15f
        );
        var surface = probe + Vector3.up * 100f;
        foreach (var col in cols)
        {
            if (col == null || !col.enabled || col.isTrigger)
                continue;
            var q = PhysicalInteraction.SurfacePoint(col, probe);
            if ((q - probe).sqrMagnitude < (surface - probe).sqrMagnitude)
                surface = q;
        }
        var into = surface - probe;
        into = into.sqrMagnitude > 1e-4f ? into.normalized : Flat(surface - head);
        // Palm normal: +X of the left grip pose, -X of the right (HandRig.cs:62).
        var x = left ? into : -into;
        var up = Mathf.Abs(Vector3.Dot(into, Vector3.up)) > 0.9f ? Vector3.forward : Vector3.up;
        Script(left).Grip = 0f;
        HoldTurn(
            left,
            Quaternion.Inverse(rig.Origin.rotation) * HandLook(Vector3.Cross(x, up), up)
        );
        yield return MoveTo(left, () => surface - into * 0.02f, 0.4f);
    }

    /// <summary>The scripted hand back down by the body, off whatever it lay on.</summary>
    void LiftPalm(bool left)
    {
        HeadFrame(out var head, out var forward, out _);
        FreeTurn(left);
        // HeadFrame is tracking space already.
        SetHand(left, head - forward * 0.1f + Vector3.down * 0.4f);
    }

    /// <summary>vr.82: lifting a suitcase lid (vr.24's motion, on the next closed case) is felt as the progress
    /// ramp, and the open as a contact tick (WS-W8).</summary>
    IEnumerator LidProgressStep()
    {
        var c = Character.localCharacter;
        var lug = Nearest<Luggage>(c.Center, l => !l.IsOpen && l is not RespawnChest);
        if (lug == null)
        {
            stepSkip = "no closed suitcase in the active segment";
            yield break;
        }
        if (!Setting("Interaction", "LiftLidToOpen", true))
        {
            stepSkip = "Interaction.LiftLidToOpen is off";
            yield break;
        }
        yield return WarpFacing(lug.Center(), 0.8f);
        bool left = VRInput.LeftHanded;
        if (lug.IsOpen)
        {
            Fail($"{lug.name} was already open at the start");
            yield break;
        }
        float mark = CueMark();
        int ringTicks = UI.HandWidgets.HandWidgetsRuntime.StepTicks;
        int ringYielded = UI.HandWidgets.HandWidgetsRuntime.StepsYielded;
        yield return LiftLid(lug);
        if (!stepOk)
            yield break;
        var opened = stepNote;
        // Open with no lift: the grip did not take the lid, so the plain hold ran (run 65).
        if (!CueLog.Capture.Felt(left, CueFeel.Progress, mark, out _))
        {
            Fail($"{opened}; no lift ramp: {LidGesture.LastGrab}");
            yield break;
        }
        yield return ExpectFeel(left, CueFeel.Progress, mark, within: 0f);
        var progress = cueNote;
        yield return ExpectFeel(left, CueFeel.Contact, mark, within: 0f);
        // One hold, one progress haptic: the ramp owns it, the ring sends no quarter ticks.
        int extra = UI.HandWidgets.HandWidgetsRuntime.StepTicks - ringTicks;
        int yielded = UI.HandWidgets.HandWidgetsRuntime.StepsYielded - ringYielded;
        if (stepOk && extra > 0)
            Fail($"the progress ring ticked {extra} quarter steps beside the lid's ramp");
        else if (stepOk)
            stepNote = $"{opened}; {progress}; {cueNote}; ring left {yielded} quarter steps to it";
    }

    /// <summary>vr.83: an item that cannot cook (<c>ItemCooking.canBeCooked</c> false) held in the heat column of a
    /// lit campfire is refused with the CantUse buzz alone, no ring (Campfire.cs:353-368). Lights the fire without the segment
    /// advance first when needed (<c>LightWithoutReveal</c>, Campfire.cs:468).</summary>
    IEnumerator CookCantUseStep()
    {
        var c = Character.localCharacter;
        var fire = Nearest<Campfire>(c.Center, f => f.state != Campfire.FireState.Spent);
        var raw = Uncookable();
        if (fire == null || raw == null)
        {
            stepSkip = fire == null ? "no campfire loaded" : "no item with cooking disabled";
            yield break;
        }
        var fireBase = ItemGestures.FireBase(fire);
        yield return ApproachFire(fireBase);
        if (!fire.Lit)
        {
            fire.LightWithoutReveal();
            yield return Until(() => fire.Lit, 3f, "campfire did not light");
            if (!stepOk)
                yield break;
        }
        yield return HoldInHeat(raw, fireBase, DenyReason.CantUse);
    }

    /// <summary>The first item prefab whose <c>ItemCooking.disableCooking</c> is set (<c>canBeCooked</c> false,
    /// ItemCooking.cs:48), leaving out held lights (over a fire they are the light gesture) and placeables.</summary>
    static Item Uncookable()
    {
        foreach (var item in SandboxActions.Items)
        {
            if (
                item != null
                && item.TryGetComponent(out ItemCooking cooking)
                && !cooking.canBeCooked
                && !item.TryGetComponent(out Flare _)
                && !item.TryGetComponent(out Candle _)
                && !item.TryGetComponent(out Lantern _)
                && item.GetComponentInChildren<Action_Torch>() == null
                && !item.TryGetComponent(out Constructable _)
            )
                return item;
        }
        return null;
    }

    /// <summary>vr.83b: food held where the heat column of an unlit campfire would be is refused with NotLit (its
    /// plate says to light the fire, not to pull the trigger; no tint), and does not cook.</summary>
    IEnumerator CookNotLitStep(Item food)
    {
        var fire = UnlitCampfire(_ => true, out var was);
        if (fire == null)
        {
            stepSkip = "no campfire loaded";
            yield break;
        }
        try
        {
            var fireBase = ItemGestures.FireBase(fire);
            yield return ApproachFire(fireBase);
            yield return HoldInHeat(food, fireBase, DenyReason.NotLit, HintText.FireNotLit);
            if (stepOk && fire.state != Campfire.FireState.Off)
                Fail($"{fire.name} changed to {fire.state}");
        }
        finally
        {
            RestoreFire(fire, was);
        }
    }

    /// <summary>Holds <paramref name="prefab"/> in the near side of the heat column over <paramref name="fireBase"/>
    /// and expects the <paramref name="reason"/> cue: its whole cue, or the buzz alone for a haptic-only reason
    /// (FireGestures raises both with a plain Deny, so the budget decides). The goal is 0.45 m out and 0.85 m up, inside
    /// FireGestures' column (0.6 m around the base, 0.2-1 m up): about waist height half an arm ahead, where a
    /// standing player holds food over a fire. The old 0.55 m-up goal was some 1.1 m from a standing shoulder.
    /// <paramref name="plate"/>: what the refusal's plate has to say.</summary>
    IEnumerator HoldInHeat(Item prefab, Vector3 fireBase, DenyReason reason, string plate = null)
    {
        if (!Setting("Interaction", "CookOverFire", true))
        {
            stepSkip = "Interaction.CookOverFire is off";
            yield break;
        }
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        var item = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        yield return GripTo(left, 1f, 0.1f);
        var c = Character.localCharacter;
        var goal = fireBase + Flat(c.Center - fireBase) * 0.45f + Vector3.up * 0.85f;
        Affordance.ResetGate();
        LookAtHand(left);
        float mark = CueMark();
        float end = Now + 4f;
        BeginCarry();
        bool buzz = CueBudget.HapticOnly(reason);
        while (
            Now < end
            && item != null
            && !(
                buzz
                    ? CueLog.Capture.Buzzed(left, reason, mark, out _)
                    : CueLog.Capture.Fired(left, reason, mark, out _)
            )
        )
        {
            CarryToward(left, item.Center(), goal);
            yield return null;
        }
        var trace = FireTrace("vr.83", item != null ? item.Center() : goal, fireBase, left);
        if (OverReach(left) is { } far)
        {
            Fail($"{far}: {trace}");
            yield break;
        }
        if (buzz)
            yield return ExpectBuzz(left, reason, mark, 0.5f);
        else
            yield return ExpectCue(left, reason, mark, within: 0.5f);
        var note = cueNote;
        if (stepOk && plate != null)
            yield return PlateReads(RefusalSlot(left), plate);
        yield return ShotAt("vr-83-heat-" + reason, item != null ? item.Center() : goal);
        if (stepOk)
            stepNote = $"{prefab.name}: {note}";
        else
            stepNote = trace;
    }

    /// <summary>
    /// vr.84 / vr.84b: the Book of Bones held open just above a skeleton's hips (a local <c>Resources/Skeleton</c>,
    /// as Character.cs:818 spawns one, with no owner so a finished hold revives nobody) starts the game's revive hold
    /// (<c>Skelleton.GetInteractTime</c>, Skelleton.cs:113) with the progress ramp on the book hand. Until it
    /// starts, a plate at the bones says to hold still; then the bones' own plate has the bar. With no uses left
    /// (Skelleton.cs:45-55) it is refused with the UsedUp buzz (no ring, no tint) and nothing asks for a still hand.
    /// </summary>
    IEnumerator BookStep(bool usedUp)
    {
        if (!Setting("Interaction", "BookOverBones", true))
        {
            stepSkip = "Interaction.BookOverBones is off";
            yield break;
        }
        Item book = null;
        foreach (var it in SandboxActions.Items)
        {
            if (it != null && it.CompareTag("BookOfBones"))
            {
                book = it;
                break;
            }
        }
        var prefab = Resources.Load("Skeleton") as GameObject;
        if (book == null || prefab == null)
        {
            stepSkip = book == null ? "no Book of Bones item" : "no Resources/Skeleton prefab";
            yield break;
        }
        // 0.55 m ahead: kneeling beside the bones with the book 0.4 m over the hips is in reach (0.7 m ahead with a
        // standing head was 1.0-1.1 m from the shoulder).
        var spot = SandboxActions.FrontPoint(0.55f);
        if (Terrain(spot + Vector3.up * 2f, Vector3.down, 5f, out var ground))
            spot = ground.point;
        var skeleton = Object
            .Instantiate(prefab, spot + Vector3.up * 0.3f, Quaternion.identity)
            .GetComponent<Skelleton>();
        var me = Character.localCharacter;
        bool wasSkeleton = me != null && me.data.isSkeleton;
        try
        {
            yield return Wait(1f);
            yield return GiveAndHold(book);
            if (!stepOk)
                yield break;
            var held = HeldItem();
            bool left = LocalHold.ItemInLeftHand;
            yield return GripTo(left, 1f, 0.1f);
            // A given item can have its ItemUses entry created empty (HasData false, Value 0) by a GetData call
            // before Item.Start fills it (Item.cs:458-468, GetData :1223 creates the entry), and Skelleton wants
            // Value > 0 (Skelleton.cs:45-55): vr33 refused a fresh book UsedUp. Fill it as Start would.
            var uses = held.GetData<OptionableIntItemData>(DataEntryKey.ItemUses);
            if (!uses.HasData && held.totalUses > 0)
            {
                uses.HasData = true;
                uses.Value = held.totalUses;
            }
            if (usedUp)
                uses.Value = 0;
            string usesNote = $"uses {(uses.HasData ? uses.Value : -1)} of {held.totalUses}";
            Affordance.ResetGate();
            LookAtHand(left);
            float mark = CueMark();
            var interaction = Interaction.instance;
            float progress = 0f;
            // From the game's hold on: the still dwell's own settling ramp comes first and proves nothing about the
            // revive's (#148).
            float holdMark = float.NaN;
            bool over = false;
            // The gesture reads the book hand, as a player holds the book over the body: the hand goes 0.4 m above
            // the hips and stays (the book itself moves when the revive opens it).
            var rig = VRRig.Instance;
            yield return ReachDown(left, () => skeleton.Center() + Vector3.up * 0.4f, 0.6f);
            if (OverReach(left) is { } far)
            {
                Fail(
                    F(
                        $"{far}: bones {FlatDistance(me.Center, skeleton.Center()):0.00} m from the body, stooped {headDrop:0.00} m"
                    )
                );
                yield break;
            }
            float end = Now + 4f;
            string asked = HeldGestures.Coaching(skeleton.GetInteractionText(), HintText.HoldStill);
            string told = null;
            bool atBones = false;
            float heldAt = float.NaN,
                quietAfter = float.NaN,
                barAfter = float.NaN;
            // The handover from the coaching plate to the bones' own has 0.3 s from the hold on.
            while (
                Now < end
                && held != null
                && (
                    usedUp
                    || progress < 0.1f
                    || (Now - heldAt <= 0.3f && (float.IsNaN(quietAfter) || float.IsNaN(barAfter)))
                )
            )
            {
                SetHand(
                    left,
                    rig.Origin.InverseTransformPoint(skeleton.Center() + Vector3.up * 0.4f)
                );
                over |= WorldHolds.BookTarget != null;
                bool coach = CoachPlate(left, out var plate);
                if (coach)
                {
                    told = plate.Text;
                    atBones |=
                        told == asked && Vector3.Distance(plate.Anchor, skeleton.Center()) <= 0.1f;
                }
                if (
                    interaction != null
                    && ReferenceEquals(interaction.currentHeldInteractible, skeleton)
                )
                {
                    if (float.IsNaN(holdMark))
                    {
                        holdMark = CueMark();
                        heldAt = Now;
                    }
                    if (!coach && float.IsNaN(quietAfter))
                        quietAfter = Now - heldAt;
                    if (
                        float.IsNaN(barAfter)
                        && TargetPlate(out var bones)
                        && bones.Bar >= 0f
                        && Vector3.Distance(bones.Anchor, skeleton.Center()) <= 0.1f
                    )
                        barAfter = Now - heldAt;
                    progress = Mathf.Max(progress, interaction.constantInteractableProgress);
                }
                if (usedUp && CueLog.Capture.Buzzed(left, DenyReason.UsedUp, mark, out _))
                    break;
                yield return null;
            }
            float above = (rig.Hand(left).position - skeleton.Center()).y;
            if (usedUp)
            {
                yield return ExpectBuzz(left, DenyReason.UsedUp, mark, 0.5f);
                if (stepOk && progress > 0f)
                    Fail($"a used-up book ran the revive hold to {progress:0.00}");
                if (stepOk && told != null)
                    Fail($"a used-up book over the bones still says '{told.Replace('\n', '/')}'");
                if (stepOk)
                    stepNote = cueNote;
                yield break;
            }
            if (progress <= 0f)
            {
                Fail(
                    $"book over the bones did not start the revive hold: book hand {above:0.00} m above the hips, "
                        + $"gesture over the skeleton {over}, hold on {Label(interaction != null ? interaction.currentHeldInteractible : null)}, {usesNote}, last cue {CueLog.Capture.Hand(left).Reason}"
                );
                yield break;
            }
            string plates = F(
                $"before the hold '{told?.Replace('\n', '/') ?? "no plate"}' at the bones {atBones}, gone {quietAfter:0.00} s into it, the bones' bar up after {barAfter:0.00} s"
            );
            if (!atBones || !(quietAfter <= 0.3f) || !(barAfter <= 0.3f))
            {
                Fail($"wanted '{asked.Replace('\n', '/')}' at the bones, then their bar: {plates}");
                yield break;
            }
            yield return ExpectFeel(left, CueFeel.Progress, holdMark, within: 0.5f);
            if (stepOk)
                stepNote = F(
                    $"{plates}; revive hold {progress:0.00}, book hand {above:0.00} m above, stooped {headDrop:0.00} m; {cueNote}"
                );
        }
        finally
        {
            if (skeleton != null)
                Object.Destroy(skeleton.gameObject);
            // Holding the book over bones must never turn the holder into a skeleton (a finished read does,
            // Action_BecomeSkeleton.cs:7; a finished revive does to the bones' owner, Skelleton.cs:118). Run 33 left
            // the body bone-white between vr.65 and vr.110, the window holding these book steps.
            if (me != null && !wasSkeleton && me.data.isSkeleton)
            {
                Fail("the book turned the local body into a skeleton: " + BodyState(me));
                me.data.SetSkeleton(false);
            }
        }
    }

    /// <summary>
    /// vr.87: a lit torch touched to a fuse or ghost fire that no longer takes a flame (a lit cannon fuse,
    /// ScoutCannonFuse.cs:104; a lit ghost fire, GhostFire.cs:139; a burning or held rocket pack, RocketFuse.cs:113-139)
    /// is refused with the UsedUp or Occupied buzz (no ring, no tint). Skips when the loaded map has none.
    /// </summary>
    IEnumerator FuseLitStep(Item torchPrefab)
    {
        var c = Character.localCharacter;
        Component fuse = Nearest<GhostFire>(c.Center, g => !g.IsConstantlyInteractable(c));
        if (fuse == null)
            fuse = Nearest<ScoutCannonFuse>(c.Center, f => !f.IsConstantlyInteractable(c));
        if (fuse == null)
            fuse = Nearest<RocketFuse>(c.Center, f => !f.IsConstantlyInteractable(c));
        GameObject placed = null;
        ScoutCannon burning = null;
        if (fuse == null)
        {
            // None in the level: place a cannon and mark its fuse burning (ScoutCannon.lit, read by
            // ScoutCannonFuse.IsConstantlyInteractable, ScoutCannonFuse.cs:104-107), as for the 3 s after a light.
            burning = SpawnCannon(out placed);
            fuse = burning != null ? burning.GetComponentInChildren<ScoutCannonFuse>() : null;
            if (fuse == null)
            {
                DestroySpawned(placed);
                stepSkip = "no lit fuse or ghost fire loaded, and no scout cannon to place";
                yield break;
            }
            burning.lit = true;
        }
        try
        {
            yield return FuseRefused(torchPrefab, fuse);
        }
        finally
        {
            if (burning != null)
                burning.lit = false;
            DestroySpawned(placed);
        }
    }

    /// <summary>Where a given item went when it left the hand: destroyed, or its state, place and holder.</summary>
    static string Whereabouts(Item item, Transform entry)
    {
        if (item == null)
            return "the given item was destroyed";
        var p = item.transform.position;
        var c = Character.localCharacter;
        return $"{item.name} {item.itemState} at {p}, {Vector3.Distance(p, c.Center):0.00} m from the body"
            + (
                entry != null
                    ? $", {Vector3.Distance(p, entry.position):0.00} m from the cannon entry"
                    : ""
            )
            + $", holder {(item.holderCharacter != null ? BugReportText.PlayerLabel(item.holderCharacter.photonView.OwnerActorNr) : "none")}";
    }

    /// <summary>The hand that held the torch in the last <see cref="FlameToFuse"/>, the cue mark taken just before its
    /// carry, and its pose for the note.</summary>
    bool torchLeft;
    float carryMark;
    string flameNote = "";

    /// <summary>Farthest a held torch's flame sits from the hand holding it (m): the torch's length and grip.</summary>
    const float TorchInHand = 0.45f;

    /// <summary>Seconds a carried flame may stop closing on the fuse before the hand gives up. Since 1899a19 the held
    /// torch rides the ragdoll hand, which follows the controller on a spring: the flame trails, and the items' 0.4 s
    /// (<see cref="CarryStallSeconds"/>) read that lag as blocked (run 58, vr.88: given up 0.49 m from the fuse).</summary>
    const float FlameStall = 1.2f;

    /// <summary>The level direction the fuse sticks out from its cannon's body; zero for a fuse with no cannon.</summary>
    Vector3 fuseOut;

    /// <summary>Within this of the fuse (m) the hand stops steering and holds the flame there: inside the light's
    /// 0.12 m touch (FireGestures.TouchEnter) with room for the ragdoll hand's sway.</summary>
    const float FuseHold = 0.08f;

    /// <summary>The fuse carry's waypoints and dwell, for the note.</summary>
    string fuseWay = "";

    /// <summary>Wrist pitches (deg down from level) tried to tip a held torch toward a low fuse.</summary>
    static readonly float[] TorchTips = { 30f, 60f, 90f };

    /// <summary>Farthest a held item may sit from its controller-held pose (m), standing or stooped.</summary>
    const float ItemOnHand = 0.15f;

    /// <summary>
    /// A lit torch's flame brought to a fuse the way a player lights one. The torch is given and lit where the player
    /// stands, as vr.26 lights it (vr41 lost it given and lit beside the placed cannon); the body warps 0.8 m beside the
    /// fuse, on the side away from a cannon's entry (it pulls in and launches whoever is within 1 m of it, dropping
    /// what they hold, ScoutCannon.cs:66-110); the head stoops until it is at most <see cref="StoopReach"/> over the
    /// hand's goal, as a player kneels at a fuse low on its prop (vr45 and vr46: a standing body's ragdoll arm stalled
    /// the flame 0.96 m short and the hand never moved). Before the stoop the stand is checked: a
    /// run had the warp leave the body on the prop, the hip 1.1-1.3 m over the ground and the
    /// fuse about 1 m below the feet (#193), so a stand too high over the fuse or out of stooped reach steps down to
    /// the fuse's other sides first; then the hand carries the flame onto the fuse's collider
    /// (FireGestures: within 0.12 m of it; vr43 aimed at its transform) until <paramref name="done"/> or
    /// <paramref name="seconds"/>. Fails when the torch is lost or the hand ends past a player's reach.
    /// </summary>
    IEnumerator FlameToFuse(Item torchPrefab, Component fuse, Func<bool> done, float seconds)
    {
        var c = Character.localCharacter;
        // Where the fuse is, by its collider: a scout cannon's fuse transform sits at the cannon's pivot, 0.6 m inside
        // its body, so the stand 0.8 m from it left the body 0.4 m from the fuse and the held torch pressed on the
        // cannon, where the weld kept it, 0.3-0.9 m off its place through the reach (#193).
        var fuseCol = fuse.GetComponentInChildren<Collider>();
        var at = fuseCol != null ? fuseCol.bounds.center : fuse.transform.position;
        var cannon = fuse.GetComponentInParent<ScoutCannon>();
        var entry =
            cannon != null ? GameMember.Field<ScoutCannon, Transform>("entry")(cannon) : null;
        yield return GiveAndHold(torchPrefab);
        if (!stepOk)
            yield break;
        var given = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        torchLeft = left;
        yield return GripForUse(left);
        float lightUse = GameTiming.Budget(GameTiming.UseSeconds(given));
        Script(left).Trigger = 1f;
        // The torch in hand each time: a given trackable item can be swapped for its reconnected copy, which left
        // the first reference destroyed (vr40 threw on it; vr38 lost a flare the same way).
        yield return WaitFor(() => HeldItem() != null && HandLights.IsLit(HeldItem()), lightUse);
        Script(left).Trigger = 0f;
        if (HeldItem() == null)
        {
            Fail("no torch in hand after lighting it: " + Whereabouts(given, entry));
            yield break;
        }
        // Said here: unlit it went on to the fuse and failed 15 s later as a missing cue (#63).
        if (!HandLights.IsLit(HeldItem()))
        {
            Fail(F($"{HeldItem().name} did not light on its use (trigger held {lightUse:0.0} s)"));
            yield break;
        }
        // The side the fuse sticks out on, away from the cannon's body: carried in from elsewhere the torch met the
        // body and stopped 0.29 m short (runs 56-61, vr.88). Stand there unless it brings the body within 1.2 m of
        // the cannon's entry, which pulls in and launches whoever comes near it (ScoutCannon.cs:66-110).
        fuseOut = Vector3.zero;
        if (cannon != null)
        {
            var body = new Bounds(cannon.transform.position, Vector3.zero);
            foreach (var r in cannon.GetComponentsInChildren<Renderer>())
                if (r.enabled && !r.transform.IsChildOf(fuse.transform))
                    body.Encapsulate(r.bounds);
            var outward = at - body.center;
            outward.y = 0f;
            if (outward.sqrMagnitude > 1e-4f)
                fuseOut = outward.normalized;
        }
        bool outSide =
            fuseOut != Vector3.zero
            && (entry == null || Vector3.Distance(at + fuseOut * 0.8f, entry.position) > 1.2f);
        var side =
            outSide ? fuseOut
            : entry != null ? at - entry.position
            : default;
        Vector3 Touch() => fuseCol != null ? fuseCol.bounds.center : at;
        // The side the first warp stands on, read before it moves the body (WarpFacing stands on the player's side).
        var standSide = side == default ? Flat(c.Center - at) : side;
        float standDist = 0.8f;
        if (side != default)
            yield return WarpBeside(at, 0.8f, side);
        else
            yield return WarpFacing(at, 0.8f);
        // A warp that leaves the body up on the fuse's prop stoops at a fuse out of reach (#193): step down beside it.
        bool High() => Feet(c).y > Touch().y + 0.3f || !InStoopReach(c, Touch());
        string standNote = "";
        if (HeldItem() != null && High())
        {
            float firstOver = Feet(c).y - Touch().y;
            var tries = new (Vector3 Dir, float Dist, string Label)[]
            {
                (Quaternion.AngleAxis(90f, Vector3.up) * standSide, 0.8f, "+90 degrees"),
                (Quaternion.AngleAxis(-90f, Vector3.up) * standSide, 0.8f, "-90 degrees"),
                (-standSide, 0.8f, "the far side"),
                (standSide, 1.2f, "the first side"),
            };
            var tried = new List<string>();
            bool stood = false;
            foreach (var (dir, dist, label) in tries)
            {
                if (
                    entry != null
                    && Vector3.Distance(at + Flat(dir) * dist, entry.position) <= 1.2f
                )
                    continue;
                yield return WarpBeside(at, dist, dir);
                standSide = dir;
                standDist = dist;
                tried.Add(F($"{dist:0.0} m at {label}: feet {Feet(c).y - Touch().y:0.00} m above"));
                if (HeldItem() == null)
                {
                    Fail(
                        "the lit torch left the hand on a step-down beside the fuse: "
                            + string.Join(", ", tried)
                            + "; "
                            + Whereabouts(given, entry)
                    );
                    yield break;
                }
                if (!High())
                {
                    stood = true;
                    standNote = F(
                        $"stood {dist:0.0} m at {label} after {tried.Count} step-down(s); feet {firstOver:0.00} m above the fuse at first ({string.Join(", ", tried)})"
                    );
                    break;
                }
            }
            if (!stood)
                standNote = F(
                    $"no stand beside the fuse off its prop after {tried.Count} tries; feet {firstOver:0.00} m above it at first ({string.Join(", ", tried)})"
                );
        }
        if (standNote.Length > 0)
            Note(standNote);
        var torch = HeldItem();
        if (torch == null)
        {
            Fail(
                "the lit torch left the hand on the warp to the fuse: " + Whereabouts(given, entry)
            );
            yield break;
        }
        // The copy in hand after the warp may sit in the other hand: carry with the hand that holds it now.
        left = LocalHold.ItemInLeftHand;
        torchLeft = left;
        var flame = FireGestures.FlamePoint(torch);
        if (flame == null)
            flame = torch.transform;
        var rig = VRRig.Instance;
        // The torch must ride the hand before the hand can carry it: run 48 carried a controller that ended 1.17 m
        // from the flame, so the flame never reached the fuse. Give the held copy up to 1.5 s to settle in the hand.
        // The measure is the item's own distance from its controller-held pose (avatar.local), not flame to hand,
        // which is the torch's length.
        var driver = AvatarPoseDriver.Of(c);
        float Gap() => driver != null ? driver.HeldItemGap : -1f;
        // Where the torch's held pose puts the flame: a tip swings the torch onto the cannon, which holds it 0.2-0.4 m
        // off that pose, and a tip and lead read off the lagging torch sent the hand 0.25 m under the fuse (b34 e1, #295).
        Vector3 HeldFlame()
        {
            if (driver == null || !driver.HeldTarget(out var p, out var r))
                return flame.position;
            var t = torch.transform;
            return p + r * (Quaternion.Inverse(t.rotation) * (flame.position - t.position));
        }
        // HeldTarget is set on physics ticks (FollowHeld), so each read waits one past the turn.
        var tick = new WaitForFixedUpdate();
        // Issue #193's watch runs from here, as a torch can come in free of the hand from the warp.
        Plugin.Log.LogInfo(
            F(
                $"[selftest] torch stand: {FlatDistance(c.Center, Touch()):0.00} m from the fuse at {Touch()} (its transform {fuse.transform.position}), side {standSide} at {standDist:0.0} m, feet {Feet(c)}, eye {VRRig.Instance.Head.position}, torch {Gap():0.00} m off its place"
            )
        );
        var weld = new WeldWatch(driver);
        weldTrace = "";
        StartCoroutine(WatchWeld(driver, weld));
        yield return WaitFor(() => flame != null && Gap() >= 0f && Gap() <= ItemOnHand, 1.5f);
        if (flame == null)
        {
            weld.Running = false;
            Fail("the torch left the hand after the warp to the fuse");
            yield break;
        }
        // A player tips the torch down toward a low fuse, so the flame leads the hand instead of standing 0.5 m over
        // it (run 53: a flame upright over the hand put the hand 0.27 m under the floor to reach a fuse at the feet).
        // Of the wrist turns a player can make, keep the one that brings the flame lowest under the hand.
        var keep = Script(left).Rotation;
        float lowest = HeldFlame().y - rig.Hand(left).position.y;
        HeadFrame(out _, out var level, out var across);
        foreach (float tip in TorchTips)
        {
            var turn = Quaternion.AngleAxis(tip, across) * HandLook(level, Vector3.up);
            Script(left).Rotation = turn;
            yield return null;
            yield return null;
            yield return tick;
            if (flame == null)
                break;
            float drop = HeldFlame().y - rig.Hand(left).position.y;
            if (drop < lowest)
            {
                lowest = drop;
                keep = turn;
            }
        }
        // Kept through the reach below, whose moves re-aimed the hand from the head and lost the tip.
        HoldTurn(left, keep);
        yield return null;
        yield return null;
        yield return tick;
        if (flame == null)
        {
            weld.Running = false;
            Fail("the torch left the hand while tipping it toward the fuse");
            yield break;
        }
        var heldFlame = HeldFlame();
        float inHand = Vector3.Distance(rig.Hand(left).position, heldFlame);
        // Where the hand puts the flame on the fuse, stooping on the way; the carry then closes what is left. A
        // flame not yet at the hand leads by nothing, so the goal stays at the fuse. A held torch measures 0.43-0.45 m
        // flame to hand and may sit ItemOnHand off its place: a gate at the bare length gave a 0.45 m torch no lead and
        // pushed its flame into the beach (fix5 full run, use.Rocketpack).
        var lead =
            inHand < TorchInHand + ItemOnHand ? rig.Hand(left).position - heldFlame : Vector3.zero;
        Plugin.Log.LogInfo(
            F(
                $"[selftest] torch before the reach: {Gap():0.00} m from its place, flame {inHand:0.00} m from the hand, lead {lead}, fuse touch {Touch()}, hand {rig.Hand(left).position}; {(driver != null ? driver.WeldWhy() : "no driver")}"
            )
        );
        // The cue window opens before the reach: the reach can already put the flame on the fuse, and FireGestures
        // refuses a touch once, as it begins, so a refusal during the reach would land before a later mark (vr57: flame
        // 0.00 m from the fuse, no UsedUp after the mark).
        Affordance.ResetGate();
        LookAtHand(torchLeft);
        carryMark = CueMark();
        yield return ReachDown(left, () => Touch() + lead, 0.6f);
        float reachEnd = Now;
        if (flame == null)
        {
            weld.Running = false;
            Fail("the torch left the hand while reaching for the fuse: " + weld.Trace(reachEnd));
            yield break;
        }
        // A held item must stay on its stooped hand (avatar.local FollowHeld lets it leave a ragdoll arm that cannot
        // reach): within ItemOnHand of its controller-held pose once the hand has settled. A welded torch leaves the
        // arm only after WeldGate.ReleaseHold (0.9 s since d2dc744; this wait was 0.5 s from when it was 0.2 s): runs
        // 20 and 21 came in already free of the hand from the warp, run 22 re-welded and was judged 0.5 s in.
        float inHandGap = Gap();
        LogWeld("at the reach end", driver, inHandGap);
        yield return WaitFor(
            () => flame == null || (Gap() >= 0f && Gap() <= ItemOnHand),
            new WeldGate().ReleaseHold + 0.5f
        );
        float stoopedGap = Gap();
        LogWeld(F($"judged {Now - reachEnd:0.00} s after the reach end"), driver, stoopedGap);
        weld.Running = false;
        weldTrace = weld.Trace(reachEnd);
        if (flame == null || stoopedGap < 0f || stoopedGap > ItemOnHand)
        {
            // A held item that does not follow its hand cannot be brought anywhere: say so instead of a fuse miss.
            Fail(
                F(
                    $"the held {torch.name} is {stoopedGap:0.00} m from its place in the {(left ? "left" : "right")} hand after the stoop ({inHandGap:0.00} m as the reach ended, stooped {headDrop:0.00} m, free of the ragdoll hand {driver != null && driver.HeldReleased}); the held item does not follow a stooped hand; {weldTrace}"
                )
            );
            yield break;
        }
        // Runs 61 and 69 ended up on the cannon's base, 1 m over the ground beside it: even fully stooped the fuse lay
        // past a player's reach (the hand 1.28 m from the eye). Step down beside it once and reach again.
        if (!InStoopReach(c, Touch()))
        {
            yield return StandUp(left);
            yield return WarpBeside(at, standDist, standSide);
            if (flame == null || HeldItem() != torch)
            {
                Fail("the torch left the hand on the step back beside the fuse");
                yield break;
            }
            yield return ReachDown(left, () => CapToReach(Touch() + lead), 0.6f);
            if (!InStoopReach(c, Touch()))
            {
                Fail(
                    F(
                        $"the fuse stays past a stooped reach after stepping beside it again: body {FlatDistance(c.Center, Touch()):0.00} m from it, standing {TrackedFloorY() - Feet(c).y:0.00} m over the ground; {standNote}"
                    )
                );
                yield break;
            }
        }
        float end = Now + seconds;
        BeginCarry();
        // Over the fuse first, then down onto it, as a player lowers a flame onto a fuse: carried in level, the torch
        // met the cannon's body and the flame stalled 0.25 m short (run 56, vr.88) of the 0.12 m touch the light needs
        // (FireGestures.TouchEnter; ScoutCannonFuse.Interact_CastFinished lights it, ScoutCannonFuse.cs:99-101).
        float above = Now + Mathf.Min(1.5f, seconds * 0.4f);
        // Over the fuse and out on its exposed side, then in and down onto it.
        Vector3 Approach() => Touch() + Vector3.up * 0.25f + fuseOut * 0.2f;
        while (
            Now < above
            && flame != null
            && !done()
            && Vector3.Distance(flame.position, Approach()) > 0.08f
        )
        {
            CarryToward(left, flame.position, Approach(), FlameStall);
            StoopToFollow(left);
            CapHandToReach(left);
            yield return null;
        }
        var approachAt = Approach();
        BeginCarry();
        // The last leg ends on the fuse's own touch point, and once the flame is inside the light's touch distance
        // (FireGestures.TouchEnter, 0.12 m) the hand holds still for the light's hold: run 63 got the flame within
        // 0.03 m and kept steering, and it ended 0.56 m off, unlit. Nor while the game holds the fuse, as a player holds
        // still while the ring fills: run 22 steered through three holds of 0.62-0.86 s of the 1.0 s it needs (#124).
        float heldAt = -1f;
        while (Now < end && flame != null && !done())
        {
            float off =
                fuseCol != null
                    ? Vector3.Distance(fuseCol.ClosestPointOnBounds(flame.position), flame.position)
                    : Vector3.Distance(Touch(), flame.position);
            bool gameHolds =
                Interaction.instance != null
                && ReferenceEquals(Interaction.instance.currentHeldInteractible, fuse);
            if (off <= FuseHold || gameHolds)
            {
                if (heldAt < 0f)
                    heldAt = Now;
            }
            else
            {
                heldAt = -1f;
                CarryToward(left, flame.position, Touch(), FlameStall);
            }
            StoopToFollow(left);
            CapHandToReach(left);
            yield return null;
        }
        fuseWay = F(
            $"waypoints: over and out at {approachAt}, then the fuse at {Touch()}; held at the fuse {(heldAt < 0f ? 0f : Now - heldAt):0.0} s"
        );
        if (flame == null)
        {
            Fail("the torch left the hand while carried to the fuse");
            yield break;
        }
        float gap =
            fuseCol != null
                ? Vector3.Distance(fuseCol.ClosestPointOnBounds(flame.position), flame.position)
                : Vector3.Distance(at, flame.position);
        flameNote = F(
            $"flame {gap:0.00} m from {(fuseCol != null ? fuseCol.name : fuse.name)} ({Touch().y - Feet(c).y:0.00} m over the feet), hand {Vector3.Distance(rig.Head.position, rig.Hand(left).position):0.00} m from the eye and {Vector3.Distance(rig.Hand(left).position, flame.position):0.00} m from the flame, stooped {headDrop:0.00} m, body {FlatDistance(c.Center, Touch()):0.00} m from the fuse standing {TrackedFloorY() - Feet(c).y:0.00} m over the ground, {CarryNote}; {fuseWay}; {weldTrace}; {standNote}"
        );
        if (OverReach(left) is { } far)
            Fail($"{far}: {flameNote}");
    }

    /// <summary>The held item's weld state and what its probes meet (#193), into the log.</summary>
    static void LogWeld(string when, AvatarPoseDriver driver, float gap) =>
        Plugin.Log.LogInfo(
            F(
                $"[selftest] weld {when}: item {gap:0.00} m from its place, {(driver != null ? driver.WeldWhy() : "no driver")}"
            )
        );

    /// <summary>The last <see cref="FlameToFuse"/>'s <see cref="WeldWatch.Trace"/>, for its notes.</summary>
    string weldTrace = "";

    /// <summary>
    /// Issue #193's trace from <see cref="FlameToFuse"/>'s warp beside the fuse to its stooped wait: whether a rigid
    /// turn or a pivot piece moved the body just before the held torch left the hand's weld (its first and last
    /// break, the weld closing and breaking again counted). Pieces and refused turns are
    /// <see cref="StanceCounters"/> deltas; applied rigid turns have no counter, so they are the frames where
    /// <c>Pivot.TurnShift</c> moved (it moves on every turn of a body holding an item, whose centre the turn keeps).
    /// </summary>
    sealed class WeldWatch
    {
        public bool Running = true;
        public readonly bool FreeAtStart;
        public bool Released;
        readonly int pieces0 = StanceCounters.Pieces;
        readonly int refused0 = StanceCounters.TurnRefusals;
        readonly float since = Time.time;
        public int Turns;
        public int Breaks;

        /// <summary>At the first and the last break: <c>Now</c>, and the seconds since the last piece or rigid turn
        /// (NaN with neither since the warp).</summary>
        public float FirstBrokeAt = float.NaN;
        public float FirstMoveGap = float.NaN;
        public float BrokeAt = float.NaN;
        public float LastMoveGap = float.NaN;

        /// <summary>The gap since <paramref name="moveAt"/> (<c>Time.time</c> of the last piece or rigid turn), NaN
        /// when it came before the warp.</summary>
        public float Gap(float moveAt) => moveAt >= since ? Time.time - moveAt : float.NaN;

        public WeldWatch(AvatarPoseDriver driver) =>
            Released = FreeAtStart = driver != null && driver.HeldReleased;

        public string Trace(float reachEnd)
        {
            string broke =
                Breaks == 0
                    ? FreeAtStart
                        ? "the torch free of the hand's weld from the warp on"
                        : "the weld held"
                    : F(
                        $"weld breaks {Breaks}{(FreeAtStart ? " (free at the warp)" : "")}, the first {Break(FirstBrokeAt, FirstMoveGap)}, the last {Break(BrokeAt, LastMoveGap)}"
                    );
            string Break(float at, float gap) =>
                F($"{at - reachEnd:0.00} s from the reach end, ")
                + (
                    float.IsNaN(gap)
                        ? "no turn or piece since the warp"
                        : F($"{gap:0.00} s after the last rigid turn or piece")
                );
            return F(
                $"weld trace: pieces +{StanceCounters.Pieces - pieces0}, rigid-turn frames {Turns}, turns refused +{StanceCounters.TurnRefusals - refused0}; {broke}"
            );
        }
    }

    /// <summary>Samples <paramref name="w"/> each frame while it runs (capped at 30 s): rigid turns, and each frame
    /// the held item leaves the hand's weld.</summary>
    static IEnumerator WatchWeld(AvatarPoseDriver driver, WeldWatch w)
    {
        int turns = AvatarPatches.Pivot.RigidTurns;
        float lastTurnAt = float.NegativeInfinity;
        float t0 = Now;
        while (w.Running && driver != null && Now - t0 < 30f)
        {
            yield return null;
            int now = AvatarPatches.Pivot.RigidTurns;
            if (now != turns)
            {
                w.Turns++;
                turns = now;
                lastTurnAt = Time.time;
            }
            bool released = driver.HeldReleased;
            if (released && !w.Released)
            {
                w.Breaks++;
                w.BrokeAt = Now;
                w.LastMoveGap = w.Gap(Mathf.Max(AvatarPatches.BodyFacing.LastPieceAt, lastTurnAt));
                if (w.Breaks == 1)
                {
                    w.FirstBrokeAt = w.BrokeAt;
                    w.FirstMoveGap = w.LastMoveGap;
                }
            }
            w.Released = released;
        }
    }

    /// <summary>A stooping head reaches <paramref name="target"/>: the body stands on the ground (not up on a prop)
    /// and the eye, lowered to the deepest stoop, is within a player's reach of it.</summary>
    bool InStoopReach(Character c, Vector3 target)
    {
        var eye = VRRig.Instance.Head.position;
        eye.y -= MaxStoop - headDrop;
        return TrackedFloorY() - Feet(c).y <= 0.5f
            && Vector3.Distance(eye, target) <= MaxHandFromEye * 0.95f;
    }

    /// <summary>The scripted hand held within a player's reach of the scripted eye (<see cref="OverReach"/>'s measure),
    /// keeping its turn: a carry heading past it stops at the edge.</summary>
    void CapHandToReach(bool left)
    {
        ref var hand = ref Script(left);
        hand.Position = TowardInReach(hand.Position);
    }

    /// <summary><paramref name="tracking"/>, or the point on the way to it from the scripted eye where a player's reach
    /// ends (<see cref="OverReach"/>'s measure).</summary>
    Vector3 TowardInReach(Vector3 tracking)
    {
        var eye = ScriptedEye();
        return eye + Vector3.ClampMagnitude(tracking - eye, MaxHandFromEye * 0.97f);
    }

    IEnumerator FuseRefused(Item torchPrefab, Component fuse)
    {
        var c = Character.localCharacter;
        var reason =
            fuse is GhostFire || ((IInteractible)fuse).IsInteractible(c)
                ? DenyReason.UsedUp
                : DenyReason.Occupied;
        yield return FlameToFuse(
            torchPrefab,
            fuse,
            () => CueLog.Capture.Buzzed(torchLeft, reason, carryMark, out _),
            6f
        );
        if (!stepOk)
            yield break;
        if (!CueLog.Capture.Buzzed(torchLeft, reason, carryMark, out var why))
        {
            var cannon = fuse.GetComponentInParent<ScoutCannon>();
            var held = HeldItem();
            Fail(
                $"no {reason} cue: {flameNote} ({why}); fuse takes a flame {((IInteractibleConstant)fuse).IsConstantlyInteractable(c)}, cannon lit {(cannon != null && cannon.lit)}, torch lit {(held != null && HandLights.IsLit(held))}"
            );
            yield break;
        }
        yield return ExpectBuzz(torchLeft, reason, carryMark, 0.5f);
        if (stepOk)
            stepNote = $"{fuse.name}: {cueNote}; {flameNote}";
    }

    /// <summary>
    /// vr.89: an amulet carried up to a socket of a full scout statue altar (every <c>hasAmulets</c> slot set,
    /// Peak/ScoutStatue.cs:10) is refused with the Occupied buzz (no ring, no tint); a vanilla hold finishing there
    /// (Interact_CastFinished, :302-310) is refused too, and the amulet stays in the hand instead of being consumed.
    /// The slots are filled locally for the step and restored. Peak segment only.
    /// </summary>
    IEnumerator AltarFullStep()
    {
        if (!Setting("Interaction", "GuardWastedItems", true))
        {
            stepSkip = "Interaction.GuardWastedItems is off";
            yield break;
        }
        var statue = Object.FindFirstObjectByType<ScoutStatue>();
        AmuletBase amulet = null;
        foreach (var it in SandboxActions.Items)
        {
            if (it != null && it.TryGetComponent(out AmuletBase a) && a.amuletIndex != 99)
            {
                amulet = a;
                break;
            }
        }
        if (statue == null || amulet == null || statue.amuletObjects is not { Length: > 0 })
        {
            stepSkip =
                statue == null ? "no scout statue loaded (Peak only)"
                : amulet == null ? "no amulet item"
                : "the scout statue has no sockets";
            yield break;
        }
        var slots = GameMember.Field<ScoutStatue, int[]>("hasAmulets")(statue);
        var saved = (int[])slots.Clone();
        try
        {
            for (int i = 0; i < slots.Length; i++)
                slots[i] = i;
            // The player's path first: the amulet carried up to a socket of the full altar (WorldHolds.Summit
            // AltarNear, 0.35 m). vr43 only called Interact_CastFinished, the guard behind a finished vanilla hold.
            int socket = Mathf.Clamp(amulet.amuletIndex, 0, statue.amuletObjects.Length - 1);
            var socketAt = WorldHolds.SocketCenter(statue.amuletObjects[socket]);
            yield return WarpBeside(socketAt, 0.7f, StatueFront(statue));
            yield return GiveAndHold(amulet.GetComponent<Item>());
            if (!stepOk)
                yield break;
            var held = HeldItem();
            bool left = LocalHold.ItemInLeftHand;
            yield return GripTo(left, 1f, 0.1f);
            Affordance.ResetGate();
            LookAtHand(left);
            float mark = CueMark();
            yield return MoveTo(left, () => AmuletOffer(socketAt), 0.6f);
            yield return ExpectBuzz(left, DenyReason.Occupied, mark, 2f);
            var cue = cueNote;
            if (!stepOk)
                yield break;
            // Then the guard a vanilla hold reaching its end meets (Interact_CastFinished, :302-310).
            Affordance.ResetGate();
            float guardMark = CueMark();
            statue.Interact_CastFinished(Character.localCharacter);
            yield return ExpectBuzz(left, DenyReason.Occupied, guardMark);
            yield return Wait(1f);
            if (stepOk && !ReferenceEquals(HeldItem(), held))
                Fail("the amulet left the hand at a full altar");
            else if (stepOk)
                stepNote = $"carried to socket {socket}: {cue}; finished hold guarded";
        }
        finally
        {
            Array.Copy(saved, slots, slots.Length);
        }
    }

    /// <summary>vr.94: a scout effigy held with nobody down (Character.PlayerIsDeadOrDown, Character.cs:2025) stays
    /// unusable (ScoutEffigy.cs:8-21, guarded against Constructable.Update's overwrite): the trigger gets the NotInTrouble
    /// buzz ("nobody is down", UseDenial.Other; no ring, no tint), and the effigy stays in the hand.</summary>
    IEnumerator EffigyStep()
    {
        if (!Setting("Interaction", "GuardWastedItems", true))
        {
            stepSkip = "Interaction.GuardWastedItems is off";
            yield break;
        }
        var effigy = FindItemComponent<ScoutEffigy>();
        if (effigy == null || Character.PlayerIsDeadOrDown())
        {
            stepSkip = effigy == null ? "no scout effigy item" : "someone is down";
            yield break;
        }
        yield return GiveAndHold(effigy.GetComponent<Item>());
        if (!stepOk)
            yield break;
        var held = HeldItem();
        yield return Wait(0.3f);
        if (held.CanUsePrimary())
        {
            Fail("effigy usable with nobody down");
            yield break;
        }
        yield return PressAndExpect(LocalHold.ItemInLeftHand, DenyReason.NotInTrouble, buzz: true);
        if (stepOk && !ReferenceEquals(HeldItem(), held))
            Fail("effigy left the hand");
    }

    /// <summary>
    /// Ground 0.45 m out from <paramref name="lug"/>'s solid bounds, on each of eight headings (from the body's side
    /// round) whose floor lies within 0.25 m of the case's base, at most 1.2 m under its centre, and is not the case
    /// itself, so a squat reaches low on it. Added to <paramref name="spots"/> in heading order.
    /// </summary>
    static void LevelSpotsBeside(Luggage lug, List<Vector3> spots)
    {
        var c = Character.localCharacter;
        var box = SolidBounds(lug);
        if (box.size == Vector3.zero || c == null)
            return;
        var from = Flat(c.Center - box.center);
        for (int i = 0; i < 8; i++)
        {
            var dir = Quaternion.Euler(0f, i * 45f, 0f) * from;
            float reach =
                Mathf.Abs(dir.x) * box.extents.x + Mathf.Abs(dir.z) * box.extents.z + 0.45f;
            var probe = new Vector3(box.center.x, box.max.y + 0.5f, box.center.z) + dir * reach;
            if (
                !Terrain(probe, Vector3.down, box.size.y + 1.5f, out var ground)
                || ground.collider.GetComponentInParent<Luggage>() != null
                || Mathf.Abs(ground.point.y - box.min.y) > 0.25f
            )
                continue;
            float underCentre = lug.Center().y - ground.point.y;
            Plugin.Log.LogDebug(
                F(
                    $"[selftest] {lug.name} spot on {ground.collider.name}: slope {Vector3.Angle(ground.normal, Vector3.up):0} deg, {underCentre:0.00} m under the centre (y {lug.Center().y:0.00}, solid top y {SolidTop(lug):0.00})"
                )
            );
            if (StandingRoom(ground.point))
                spots.Add(ground.point);
        }
    }

    /// <summary>
    /// A Map-layer test ledge beside <paramref name="lug"/> at about its base, as <see cref="VineLedge"/> stands a body
    /// under a vine, for a case with no ground to stand on at its own height. It takes the first of the eight headings
    /// with standing room where the body lands within 0.3 m, facing the case; with none the step fails as setup,
    /// listing the tries. A ledge that held goes to <paramref name="note"/> with the tries before it.
    /// </summary>
    IEnumerator LedgeBeside(Luggage lug, Action<string> note)
    {
        var c = Character.localCharacter;
        var box = SolidBounds(lug);
        // The base below the render centre, by the solid: a tilted case's bounds reach lower than its low corner stands.
        float floor = Mathf.Max(box.min.y, lug.Center().y - LedgeUnderCentre);
        var ledge = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ledge.name = "PeakXR_TestCaseLedge";
        ledge.layer = LayerMask.NameToLayer("Map");
        OnRestore(() =>
        {
            if (ledge != null)
                UnityEngine.Object.Destroy(ledge);
        });
        ledge.transform.localScale = new Vector3(2f, 0.2f, 2f);
        ledge.SetActive(false);
        var from = Flat(c.Center - box.center);
        string tried = "";
        for (int i = 0, warps = 0; i < 8 && warps < LedgeTries; i++)
        {
            var dir = Quaternion.Euler(0f, i * 45f, 0f) * from;
            float reach =
                Mathf.Abs(dir.x) * box.extents.x + Mathf.Abs(dir.z) * box.extents.z + 0.45f;
            var feet = new Vector3(box.center.x, floor, box.center.z) + dir * reach;
            if (!StandingRoom(feet))
            {
                tried += F($"heading {i + 1} of 8: no room; ");
                continue;
            }
            warps++;
            // Its near edge stays 0.25 m off the case's bounds: a hand low on the case must not read the ledge as rock.
            ledge.transform.SetPositionAndRotation(
                feet + dir * 0.8f + Vector3.down * 0.1f,
                Quaternion.LookRotation(dir, Vector3.up)
            );
            ledge.SetActive(true);
            Physics.SyncTransforms();
            warpedForProp = true;
            SandboxActions.Warp(c, CentreOver(c, feet + Vector3.up * 0.1f));
            yield return Wait(0.5f);
            yield return WaitFor(() => !c.warping, 3f);
            yield return Wait(1f);
            float rise = TrackedFloorY() - feet.y;
            if (Mathf.Abs(rise) <= 0.3f)
            {
                var r = VRRig.Instance;
                r.RotateYaw(
                    Vector3.SignedAngle(
                        Flat(r.Head.forward),
                        Flat(lug.Center() - c.Center),
                        Vector3.up
                    )
                );
                yield return Wait(0.6f);
                note(
                    tried
                        + F($"stood on a test ledge beside {lug.name}, its floor y {feet.y:0.00}; ")
                );
                yield break;
            }
            tried += F($"heading {i + 1} of 8: landed {rise:0.00} m over it; ");
            ledge.SetActive(false);
            Physics.SyncTransforms();
        }
        Fail(F($"setup: no test ledge held beside {lug.name} (floor y {floor:0.00}): {tried}"));
    }

    /// <summary><see cref="LedgeBeside"/>'s floor at most this far under the case's render centre: the prefabs' floors
    /// sit 0.5-0.75 m under it.</summary>
    const float LedgeUnderCentre = 0.75f;

    /// <summary><see cref="LedgeBeside"/> warps to at most this many headings.</summary>
    const int LedgeTries = 3;

    /// <summary>vr.82b tries at most this many level spots: each warp costs about 2.5 s.</summary>
    const int LevelSpotTries = 6;

    /// <summary>vr.82b tries the level spots of at most this many slow cases, nearest first.</summary>
    const int LidCaseTries = 3;

    /// <summary>The case vr.82b copies: a LuggageClown when it is loaded (the case #54 was found on), else the closed case
    /// the game has with a Lid collider and the longest open time. Any scene or prefab copy will do; the copy's open time
    /// is set to <see cref="SlowCaseOpen"/>.</summary>
    static Luggage SlowCaseSource()
    {
        Luggage best = null;
        float bestScore = float.NegativeInfinity;
        foreach (var l in Resources.FindObjectsOfTypeAll<Luggage>())
        {
            if (l == null || l is RespawnChest || l.IsOpen)
                continue;
            float score = l.timeToOpen;
            if (l.name.Contains("Clown", StringComparison.Ordinal))
                score += 1000f;
            foreach (var box in l.GetComponentsInChildren<BoxCollider>(true))
                if (box.name.StartsWith("Lid", StringComparison.Ordinal))
                {
                    score += 100f;
                    break;
                }
            if (score > bestScore)
            {
                bestScore = score;
                best = l;
            }
        }
        return best;
    }

    /// <summary>The slow case's open time: long past the time a still hand takes to be told to lift, and past the short
    /// grips of the sunk hand, so none of those opens it.</summary>
    const float SlowCaseOpen = 6f;

    /// <summary>What the last <see cref="SpawnSlowCase"/> stood up; destroyed by the step, or on restore.</summary>
    Luggage spawnedCase;

    GameObject caseFloor;

    /// <summary>
    /// A local copy of <paramref name="source"/> on a level test floor laid over open ground, turned 35 degrees about its up and its side
    /// toward the body tipped down by <paramref name="tilt"/> degrees, its solids' lowest corner on the ground.
    /// </summary>
    IEnumerator SpawnSlowCase(Luggage source, float tilt)
    {
        var c = Character.localCharacter;
        var forward = Flat(VRRig.Instance.Head.forward);
        Vector3? spot = null;
        foreach (float dist in new[] { 5f, 8f, 12f, 18f, 25f })
        {
            for (int i = 0; i < 12 && spot == null; i++)
            {
                var at = c.Center + Quaternion.Euler(0f, i * 30f, 0f) * forward * dist;
                if (SlabTop(at, out var top))
                    spot = top;
            }
        }
        if (spot is not { } floor)
        {
            Fail("setup: no open ground for the test case's floor within 25 m");
            yield break;
        }
        var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
        slab.name = "PeakXR_TestCaseFloor";
        slab.layer = LayerMask.NameToLayer("Map");
        slab.transform.localScale = new Vector3(SlabHalf * 2f, SlabThick, SlabHalf * 2f);
        slab.transform.position = floor + Vector3.down * (SlabThick * 0.5f);
        OnRestore(() =>
        {
            if (slab != null)
                UnityEngine.Object.Destroy(slab);
        });
        caseFloor = slab;
        var tip = Quaternion.AngleAxis(tilt, Vector3.Cross(Vector3.up, Flat(floor - c.Center)));
        var lug = CopyCase(
            source,
            floor,
            tip * Quaternion.LookRotation(forward) * Quaternion.Euler(0f, 35f, 0f)
        );
        var go = lug.gameObject;
        var box = SolidBounds(lug);
        go.transform.position += new Vector3(
            floor.x - box.center.x,
            floor.y - box.min.y,
            floor.z - box.center.z
        );
        Physics.SyncTransforms();
        yield return null;
        Plugin.Log.LogInfo(
            F(
                $"[selftest] test case from {source.name}: open {source.timeToOpen:0.0} -> {lug.timeToOpen:0.0} s, solids {SolidBounds(lug)}, up {go.transform.up}, centre y {lug.Center().y:0.00}"
            )
        );
    }

    /// <summary>
    /// A slow local copy of <paramref name="source"/>, as <see cref="spawnedCase"/>. Under an inactive parent so its
    /// <c>PhotonView.Awake</c> (which would register the source's scene view id and replace it) runs only after the id is
    /// cleared; it gets its own view id, so its RPCs stay its own. It opens empty: a case missing from
    /// <c>ALL_LUGGAGE</c> spawns no items and no trap (Luggage.cs, SpawnItemRoutine), and untagged it counts for no trap
    /// achievement (Interact_CastFinished).
    /// </summary>
    Luggage CopyCase(Luggage source, Vector3 at, Quaternion turn)
    {
        var hold = new GameObject("PeakXR_SlowCaseHold");
        hold.SetActive(false);
        var go = UnityEngine.Object.Instantiate(source.gameObject, hold.transform);
        go.name = "PeakXR_SlowCase_" + source.name;
        go.tag = "Untagged";
        go.transform.localScale = source.transform.lossyScale;
        go.transform.SetPositionAndRotation(at, turn);
        foreach (var view in go.GetComponentsInChildren<PhotonView>(true))
        {
            view.sceneViewId = 0;
            view.InstantiationId = 0;
        }
        var lug = go.GetComponent<Luggage>();
        lug.timeToOpen = Mathf.Max(lug.timeToOpen, SlowCaseOpen);
        go.transform.SetParent(null, true);
        go.SetActive(true);
        Luggage.ALL_LUGGAGE.Remove(lug);
        UnityEngine.Object.Destroy(hold);
        foreach (var view in go.GetComponentsInChildren<PhotonView>(true))
            PhotonNetwork.AllocateViewID(view);
        OnRestore(() =>
        {
            if (go != null)
                UnityEngine.Object.Destroy(go);
        });
        foreach (var body in go.GetComponentsInChildren<Rigidbody>())
            body.isKinematic = true;
        spawnedCase = lug;
        return lug;
    }

    /// <summary>Half the side and the thickness (m) of the level floor vr.82b lays: a 3 m case, a stance beside it and a
    /// step in all fit, whatever the beach's slope (a 14 degree stretch left the case 0.76 m under the body).</summary>
    const float SlabHalf = 3f;

    const float SlabThick = 2f;

    /// <summary>Where the top of a level floor round <paramref name="at"/> goes: just over the highest ground under it,
    /// with ground all under it, and no rock or tree on it from there to over a body's height. An item lying there is
    /// covered, and a run's scattered items left no spot at all otherwise.</summary>
    static bool SlabTop(Vector3 at, out Vector3 top)
    {
        top = default;
        float high = float.NegativeInfinity;
        float low = float.PositiveInfinity;
        for (int x = -2; x <= 2; x++)
        for (int z = -2; z <= 2; z++)
        {
            var probe = at + new Vector3(x * SlabHalf * 0.5f, 4f, z * SlabHalf * 0.5f);
            if (!Terrain(probe, Vector3.down, 8f, out var under))
                return false;
            high = Mathf.Max(high, under.point.y);
            low = Mathf.Min(low, under.point.y);
        }
        // The floor sits in the ground on its low side only as far as it is thick.
        if (high - low > SlabThick - 0.2f)
            return false;
        top = new Vector3(at.x, high + 0.05f, at.z);
        return !Physics.CheckBox(
            top + Vector3.up * 1.5f,
            new Vector3(SlabHalf, 1.4f, SlabHalf),
            Quaternion.identity,
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        );
    }

    /// <summary>Room for a standing body on <paramref name="feet"/>: nothing solid but characters within 0.3 m of the
    /// line from knee to eye height. Issue #54: a spot whose ray column was clear but had something solid beside it
    /// took the warp, and the body was pushed up out of it, about 1 m over the case's base, out of a squat's
    /// reach.</summary>
    static bool StandingRoom(Vector3 feet) =>
        !Physics.CheckCapsule(
            feet + Vector3.up * 0.45f,
            feet + Vector3.up * 1.6f,
            0.3f,
            HelperFunctions.AllPhysicalExceptCharacter,
            QueryTriggerInteraction.Ignore
        );

    /// <summary>vr.82b: who is told to lift. A grip low on a closed slow suitcase keeps the vanilla hold and its bar, opens
    /// it and is told nothing (<see cref="LidLowGrip"/>); a hand that stops on the lid is told "Lift" in place of the
    /// case's own plate, until it lifts (<see cref="LidLift"/>). A would-work hint: needs UI.ActionHints. The step brings
    /// its own case (<see cref="SpawnSlowCase"/>), since the level rolls by date and Level_90's beach has no slow one
    /// (#54): once on the level turned about its up, so its world box has corners past the walls, and once with its near
    /// side tipped down 21 degrees, as a LuggageClown lay on a rock (#127).</summary>
    IEnumerator LidLiftCoachStep()
    {
        if (
            !Affordance.Hints
            || !SpatialRuntime.TargetPlates
            || !Setting("Interaction", "LiftLidToOpen", true)
        )
        {
            stepSkip =
                !Affordance.Hints ? "UI.ActionHints is off"
                : !SpatialRuntime.TargetPlates ? "UI.TargetPrompt is off"
                : "Interaction.LiftLidToOpen is off";
            yield break;
        }
        var source = SlowCaseSource();
        if (source == null)
        {
            stepSkip = "the game has no Luggage to copy loaded";
            yield break;
        }
        string notes = "";
        foreach (float tilt in new[] { 0f, 21f })
        {
            string how = tilt > 0f ? "tilted" : "turned";
            yield return SpawnSlowCase(source, tilt);
            if (!stepOk || spawnedCase == null)
                yield break;
            yield return LidLowGrip(source, spawnedCase);
            if (stepOk)
                yield return LidLiftPasses(spawnedCase);
            if (!stepOk)
            {
                failNote += $"; on the {how} copy of {source.name}, after: {notes}";
                yield break;
            }
            notes += $"{how} copy of {source.name}: {stepNote}; ";
            stepNote = null;
            yield return GripTo(VRInput.LeftHanded, 0f, 0.05f);
            yield return StandUp(VRInput.LeftHanded);
            UnityEngine.Object.Destroy(spawnedCase.gameObject);
            UnityEngine.Object.Destroy(caseFloor);
            yield return null;
        }
        stepNote = notes;
    }

    /// <summary>
    /// "Lift" on the lid of the closed slow case (<see cref="LidLiftCoachStep"/>), both plates read every frame: for a
    /// still hand, for one that stops 2 cm up, and for that one with a hand's tremor (1 mm, 9 Hz), which it must not make
    /// flicker. 4 cm more bring the case's plate and bar back, and the lid raised all the way opens it.
    /// </summary>
    IEnumerator LidLiftPasses(Luggage lug)
    {
        bool left = VRInput.LeftHanded;
        var rig = VRRig.Instance;
        LookAtHand(left);
        // Twice: the view can still move under the stoop.
        for (int i = 0; i < 2; i++)
        {
            yield return ReachDown(left, () => LidEdge(lug, rig.Head.position), 0.4f);
            yield return Wait(0.4f);
        }
        if (OverReach(left) is { } far)
        {
            Fail($"setup: {lug.name}'s lid is out of reach: {far}");
            yield break;
        }
        var at = Script(left).Position;
        yield return LidPass(lug, left, at, 0f, 0f, "still");
        if (stepOk)
            yield return LidPass(lug, left, at, 0.02f, 0f, "2 cm up");
        if (stepOk)
            yield return LidPass(lug, left, at, 0.02f, 0.001f, "2 cm up, trembling");
        if (!stepOk)
            yield break;

        var interaction = Interaction.instance;
        bool Bar() => TargetPlate(out var view) && view.Bar >= 0f && !LiftPlate(left, out _);
        const float Up = 0.06f;
        float start = Now;
        while (Now < start + 0.6f && !(Now >= start + 0.1f && Bar()))
        {
            SetHand(
                left,
                at + Vector3.up * Mathf.Lerp(0.02f, Up, Mathf.Clamp01((Now - start) / 0.1f))
            );
            yield return null;
        }
        if (!Bar())
        {
            Fail(
                F(
                    $"4 cm more did not bring the case's bar back in {Now - start - 0.1f:0.00} s: \"Lift\" shown {LiftPlate(left, out _)}, plate {TargetPlate(out _)}"
                )
            );
            yield break;
        }
        stepNote += F($"; its bar back {Now - start:0.00} s into 4 cm more");

        start = Now;
        float end = start + GameTiming.Budget(lug.timeToOpen, 2f);
        float bar = 0f;
        int frames = 0,
            told = 0,
            bare = 0;
        while (!lug.IsOpen && Now < end)
        {
            SetHand(
                left,
                at
                    + Vector3.up
                        * Mathf.Min(LidGesture.LiftHeight + 0.05f, Up + 0.4f * (Now - start))
            );
            yield return null;
            if (lug.IsOpen)
                break;
            frames++;
            if (LiftPlate(left, out _))
                told++;
            if (TargetPlate(out var view) && view.Bar >= 0f)
                bar = Mathf.Max(bar, view.Bar);
            else
                bare++;
        }
        var lift = F(
            $"raised all the way: open {lug.IsOpen} after {Now - start:0.0} s, bar up to {bar:0.00}, {told} of {frames} frames with \"Lift\", {bare} without the bar; progress {interaction.constantInteractableProgress:0.00}"
        );
        yield return GripTo(left, 0f, 0.1f);
        if (!lug.IsOpen || told > 0 || bare > 0 || bar < 0.8f)
            Fail(lift);
        else
            stepNote += "; " + lift;
    }

    /// <summary>One fresh grip on the lid with the hand at <paramref name="at"/>, moved <paramref name="rise"/> metres up
    /// in 0.1 s and then still but for <paramref name="tremor"/> metres at 9 Hz: "Lift" must come 0.4 to 0.9 s after it
    /// stopped, on the lid, and stand for 2 s at full opacity without the case's own plate. Leaves the grip closed.</summary>
    IEnumerator LidPass(Luggage lug, bool left, Vector3 at, float rise, float tremor, string what)
    {
        var interaction = Interaction.instance;
        yield return GripTo(left, 0f, 0.1f);
        SetHand(left, at);
        yield return WaitFor(
            () => interaction.currentHeldInteractible == null && !LiftPlate(left, out _),
            1f
        );
        yield return Wait(0.3f);
        Script(left).Grip = 1f;
        yield return WaitFor(() => LidGesture.GripOnLid(left), 1f);
        if (!LidGesture.GripOnLid(left))
        {
            Fail(
                $"setup ({what}): the grip did not take {lug.name}'s lid: {PhysicalInteraction.HandAction(left)} on {Label(PhysicalInteraction.HandTarget(left))}, {LidGesture.LastGrab}; {PhysicalInteraction.LastGripNote}"
            );
            yield break;
        }
        float start = Now;
        float stopped = start + (rise > 0f ? 0.1f : 0f);
        float shown = float.NaN,
            full = float.NaN;
        float timer = 0f,
            least = 1f;
        int frames = 0,
            both = 0;
        var spot = default(Vector3);
        while (
            Now
            < (
                float.IsNaN(shown) ? stopped + 1.5f
                : float.IsNaN(full) ? shown + 0.5f
                : full + 2f
            )
        )
        {
            float t = Now - start;
            SetHand(
                left,
                at
                    + Vector3.up
                        * (
                            rise * Mathf.Clamp01(t / 0.1f)
                            + tremor * Mathf.Sin(t * 9f * 2f * Mathf.PI)
                        )
            );
            yield return null;
            bool lift = LiftPlate(left, out var view);
            if (lift && float.IsNaN(shown))
            {
                shown = Now;
                spot = view.Anchor;
                timer = interaction.constantInteractableProgress;
            }
            if (lift && float.IsNaN(full) && view.Alpha >= 0.99f)
                full = Now;
            if (float.IsNaN(full))
                continue;
            frames++;
            least = Mathf.Min(least, lift ? view.Alpha : 0f);
            // The two plates change over in one cross-fade, and the case's starts a frame later (HintPlates.Pose keeps a
            // slot for the frame after its last call): on the first full frame its last faint step is still there.
            if (TargetPlate(out var beside) && !(frames == 1 && beside.Alpha < 0.25f))
                both++;
        }
        if (rise <= 0f && !float.IsNaN(shown))
            yield return ShotAt(
                F($"vr-82b-lift-{Vector3.Angle(lug.transform.up, Vector3.up):0}deg"),
                spot
            );
        // Along the case's up and off the lid itself: over a tilted case's base it would hang in the air (#127).
        float above = Vector3.Dot(spot, lug.transform.up) - LidGesture.LidFace(lug, out _);
        float off = LidGap(lug, spot);
        float reach = InteractConfig.Instance.GrabRadius;
        var note = F(
            $"{what}: \"Lift\" {shown - stopped:0.00} s after the hand stopped with the timer at {timer:0.000}, {above:+0.00;-0.00} m from the lid's lower face and {off:0.00} m off the lid; over {frames} frames from full its least opacity {least:0.00}, the case's plate beside it on {both}"
        );
        if (float.IsNaN(shown))
            Fail(
                F(
                    $"{what}: no \"Lift\" within 1.5 s of the hand stopping on {lug.name}'s lid, timer {interaction.constantInteractableProgress:0.000}; {LidGesture.LastGrab}"
                )
            );
        else if (shown - stopped is < 0.4f or > 0.9f)
            Fail("told at the wrong time: " + note);
        else if (rise > 0f && timer <= 0f)
            Fail("setup: the lift never ran the timer: " + note);
        else if (above < -LidGesture.LidGive || above > LidGesture.LidEdgeUp + reach || off > reach)
            Fail("it does not stand on the lid: " + note);
        else if (float.IsNaN(full) || least < 0.99f)
            Fail("it did not stay up: " + note);
        else if (both > 0)
            Fail("two plates on one case: " + note);
        else
            stepNote += "; " + note;
    }

    /// <summary>The point of the case's closed lid (its solid boxes named Lid*, as <see cref="LidGap"/>) nearest
    /// <paramref name="eye"/>, 2 cm out; <see cref="LidPoint"/> with no such box.</summary>
    static Vector3 LidEdge(Luggage lug, Vector3 eye)
    {
        var best = LidPoint(lug);
        float bestSq = float.MaxValue;
        foreach (var box in lug.GetComponentsInChildren<BoxCollider>())
        {
            if (
                !box.enabled
                || box.isTrigger
                || !box.name.StartsWith("Lid", System.StringComparison.Ordinal)
            )
                continue;
            var p = box.ClosestPoint(eye);
            float sq = (p - eye).sqrMagnitude;
            if (sq >= bestSq)
                continue;
            bestSq = sq;
            best = p + (eye - p).normalized * 0.02f;
        }
        return best;
    }

    /// <summary>The low grip beside <paramref name="lug"/>, a copy of <paramref name="source"/>: held until it opens, with
    /// the bar and no "Lift". Then a fresh copy in its place for the hand sunk into it.</summary>
    IEnumerator LidLowGrip(Luggage source, Luggage lug)
    {
        var c = Character.localCharacter;
        var cases = new List<Luggage> { lug };
        // 0.6 m out and stooping, as a player crouches at a case on the ground: 8 cm under its centre is about knee
        // height, 1.4 m under a standing eye.
        // Run 48 warped onto higher ground (or the case) 0.25 m from it, so even a full squat left the hand 1.03 m
        // down: stand on ground level with the case's base, as a player walks round to its open side.
        // Issue #54 (runs 9-11): one spot passed every check, yet the body stood about 2.4 m over it once the warp
        // ended, at either warp height. Rays and overlap tests that start inside a concave mesh report nothing, so
        // the landing decides: off the spot's floor by more than 0.3 m, the next heading is tried.
        // Run 12: every spot beside the nearest LuggageAncient landed about 2 m over it, and the fallback warp put
        // the body over the case, so the grip took its lid half and no hint was due. The next nearest cases are tried.
        var spots = new List<Vector3>();
        bool placed = false;
        string landings = "";
        for (int k = 0, warps = 0; k < cases.Count && k < LidCaseTries && !placed; k++)
        {
            spots.Clear();
            LevelSpotsBeside(cases[k], spots);
            for (int i = 0; i < spots.Count && warps < LevelSpotTries && !placed; i++, warps++)
            {
                yield return WarpTo(spots[i]);
                float rise = TrackedFloorY() - spots[i].y;
                placed = Mathf.Abs(rise) <= 0.3f;
                if (placed)
                    lug = cases[k];
                else
                    landings += F(
                        $"{cases[k].name} spot {i + 1} of {spots.Count}: landed {rise:0.00} m over it; "
                    );
            }
        }
        if (placed)
        {
            var r = VRRig.Instance;
            r.RotateYaw(
                Vector3.SignedAngle(Flat(r.Head.forward), Flat(lug.Center() - c.Center), Vector3.up)
            );
            yield return Wait(0.6f);
        }
        else
        {
            // The gate before 0.3.1: LuggageClown on a rock, its only spots 1.6-1.8 m under it, and WarpFacing landed
            // on its lid, so the low grip lay at the feet (#54). The level has no stand here: the step brings one.
            landings += "no level spot held; ";
            yield return LedgeBeside(lug, note => landings += note);
            if (!stepOk)
                yield break;
        }
        bool left = VRInput.LeftHanded;
        // The side the eyes face it from: vr43 put the hand 0.9 m behind the head from the body's side.
        var rig = VRRig.Instance;
        if (!LowGripPoint(lug, rig.Head.position, out var low))
        {
            Fail(NoLowGrip(lug));
            yield break;
        }
        // The level spot sits 0.45 m off the case's bounds along its heading, which on a diagonal or a long case
        // left the low grip 1.25 m out (run 50): step in until it is 0.5 m ahead of the eye, as a player would.
        // Up to twice, onto the floor under the new spot (WarpTo's ray from 3 m up can land on the case or a ledge;
        // run 71's step left the low grip 1.30 m from the body), until the grip is 0.6 m out or less.
        string stepped = "";
        for (int step = 0; step < 2; step++)
        {
            var gap = low - rig.Head.position;
            gap.y = 0f;
            if (gap.magnitude <= 0.6f)
                break;
            var to =
                new Vector3(c.Center.x, TrackedFloorY() + 0.1f, c.Center.z)
                + gap.normalized * (gap.magnitude - 0.5f);
            if (!GroundAtStep(to))
            {
                stepped += F(
                    $"step-in skipped: no ground clear of the case within 0.5 m at {to}; "
                );
                break;
            }
            warpedForProp = true;
            SandboxActions.Warp(c, CentreOver(c, to));
            yield return Wait(0.5f);
            yield return WaitFor(() => !c.warping, 3f);
            yield return Wait(1f);
            rig.RotateYaw(
                Vector3.SignedAngle(
                    Flat(rig.Head.forward),
                    Flat(low - rig.Head.position),
                    Vector3.up
                )
            );
            yield return Wait(0.6f);
            if (!LowGripPoint(lug, rig.Head.position, out low))
            {
                Fail(NoLowGrip(lug));
                yield break;
            }
            stepped += F($"stepped in from {gap.magnitude:0.00} m; ");
        }
        yield return ReachDown(left, () => low, 0.5f);
        // A player whose arm runs out stops at full reach: the hand is capped there, and the grip then takes the case
        // or the step says it did not.
        string capped = "";
        if (OverReach(left) != null)
        {
            capped = F(
                $"hand capped at reach, {Vector3.Distance(Script(left).Position, ScriptedEye()):0.00} m from the eye before; "
            );
            SetHand(left, InReach(Script(left).Position));
        }
        // One note: Note replaces a passing step's note, which lost run 12's landings.
        if (landings.Length + stepped.Length + capped.Length > 0)
            Note(landings + stepped + capped);
        if (OverReach(left) is { } far)
        {
            Fail(
                F(
                    $"{far}: low grip {FlatDistance(c.Center, low):0.00} m from the body, stooped {headDrop:0.00} m"
                )
            );
            yield break;
        }
        Affordance.ResetGate();
        LookAtHand(left);
        yield return GripTo(left, 1f, 0.1f);
        var interaction0 = Interaction.instance;
        yield return WaitFor(
            () => ReferenceEquals(PhysicalInteraction.HandTarget(left), lug) || lug.IsOpen,
            1f
        );
        if (!ReferenceEquals(PhysicalInteraction.HandTarget(left), lug) && !lug.IsOpen)
        {
            Fail(
                $"the low grip did not take {lug.name}: grip {PhysicalInteraction.HandAction(left)} on "
                    + $"{Label(PhysicalInteraction.HandTarget(left))}, hand {Gap(rig.Hand(left).position, lug):0.00} m "
                    + $"from it, {Vector3.Distance(low, rig.Head.position):0.00} m from the eyes, the floor {F($"{TrackedFloorY() - low.y:0.00}")} m over it, hovered "
                    + $"{Label(interaction0 != null ? interaction0.currentHovered : null)}; grip query touched {GripTouch(lug, rig.Hand(left).position) ?? "nothing"}, "
                    + F($"centre y {lug.Center().y:0.00}, solid top y {SolidTop(lug):0.00}; ")
                    + PhysicalInteraction.LastGripNote
            );
            yield break;
        }
        // LidGesture.Track sorts the grab on its next tick.
        yield return Wait(0.1f);
        if (LidGesture.GripOnLid(left))
        {
            yield return GripTo(left, 0f, 0.1f);
            Fail(
                F(
                    $"setup: the grip took {lug.name}'s lid half, so this is no low grip ({LidGesture.LastGrab}); aimed {lug.Center().y - low.y:0.00} m under the centre, the hand {rig.Hand(left).position.y - low.y:+0.00;-0.00} m off that height, stooped {headDrop:0.00} m; the body stood {TrackedFloorY() - low.y:0.00} m over the low grip point"
                )
            );
            yield break;
        }
        float gripY = rig.Hand(left).position.y;
        // The plain hold to its end: the case's plate and bar all the way, nothing about the lid.
        float lowFrom = Now;
        float lowEnd = lowFrom + GameTiming.Budget(lug.timeToOpen, 1f);
        float bar = 0f;
        int read = 0,
            told = 0,
            bare = 0;
        while (!lug.IsOpen && Now < lowEnd)
        {
            yield return null;
            if (lug.IsOpen)
                break;
            if (LiftPlate(left, out _))
                told++;
            // The plate fades in.
            if (Now - lowFrom < 0.5f)
                continue;
            read++;
            if (TargetPlate(out var view) && view.Bar >= 0f)
                bar = Mathf.Max(bar, view.Bar);
            else
                bare++;
        }
        var cue = F(
            $"the low grip: open {lug.IsOpen} after {Now - lowFrom:0.0} s, bar up to {bar:0.00}, \"Lift\" on {told} frames, no bar on {bare} of {read}"
        );
        yield return GripTo(left, 0f, 0.1f);
        if (!lug.IsOpen || told > 0 || bare > 0 || bar < 0.8f)
        {
            Fail($"{cue}; {LidGesture.LastGrab}");
            yield break;
        }
        stepNote =
            landings
            + stepped
            + capped
            + F(
                $"{lug.name}: centre y {lug.Center().y:0.00}, solid top y {SolidTop(lug):0.00}, grip point y {low.y:0.00}, hand y {gripY:0.00}; {cue}; the case {Vector3.Angle(lug.transform.up, Vector3.up):0} deg over; stooped {headDrop:0.00} m; {LidGesture.LastGrab}"
            );
        // Open for good: a closed copy takes its place.
        var stood = lug.transform;
        var (place, turn) = (stood.position, stood.rotation);
        UnityEngine.Object.Destroy(lug.gameObject);
        yield return null;
        lug = CopyCase(source, place, turn);
        Physics.SyncTransforms();
        yield return Wait(0.3f);
        // A tracked hand sunk into the case, which nothing stops: the grip still takes it (VR run 75's vr.82b met no
        // triangle from inside a concave mesh and did "Interact on nothing").
        // The centre lies half the case further out than the low grip (run 76: past arm's reach), so step in and stoop
        // as for the low grip, until it is in reach or no closer stance is left.
        // 0.3 m in from the near wall: a 2.6 m case's centre is out of arm's reach from any stance beside it (#54), and
        // the hollow starts well before it.
        var inside = SunkPoint(lug, low);
        float closest = float.MaxValue;
        for (int step = 0; ; step++)
        {
            yield return ReachDown(left, () => inside, 0.3f);
            if (OverReach(left) == null)
                break;
            closest = Mathf.Min(closest, Vector3.Distance(Script(left).Position, ScriptedEye()));
            var gap = inside - rig.Head.position;
            gap.y = 0f;
            // 0.5 m out keeps the body clear of the case it stands at.
            if (step >= 2 || gap.magnitude <= 0.55f)
            {
                stepNote += F(
                    $"; sunk-in grip skipped: no stance reached it, closest {closest:0.00} m from the eye ({gap.magnitude:0.00} m out)"
                );
                yield break;
            }
            var to =
                new Vector3(c.Center.x, TrackedFloorY() + 0.1f, c.Center.z)
                + gap.normalized * (gap.magnitude - 0.5f);
            if (!GroundAtStep(to))
            {
                stepNote += F(
                    $"; sunk-in grip skipped: no ground clear of the case within 0.5 m at {to}"
                );
                yield break;
            }
            warpedForProp = true;
            SandboxActions.Warp(c, CentreOver(c, to));
            yield return Wait(0.5f);
            yield return WaitFor(() => !c.warping, 3f);
            yield return Wait(1f);
            rig.RotateYaw(
                Vector3.SignedAngle(
                    Flat(rig.Head.forward),
                    Flat(inside - rig.Head.position),
                    Vector3.up
                )
            );
            yield return Wait(0.6f);
            stepNote += F($"; stepped in to sink the hand from {gap.magnitude:0.00} m");
        }
        // Issue #54: where the rig and the hand were before the look and the grip, what the game hovered and what
        // glowed just before it, so a view that moved under the hand or a hover lost to a pointing hand shows.
        var originBefore = rig.Origin.position;
        LookAtHand(left);
        yield return Wait(0.2f);
        // The view can still move under the stoop: on the tilted copy the origin rose 0.6 m (origin-y 1.79 to 2.46
        // with the stoop's rise at -0.40 to -0.69, fix3 runs) and left the scripted hand, still at its tracking-space
        // pose, 0.35-0.58 m over the aimed point and on the lid. Wait for the origin to hold still (2 cm for 0.3 s, up
        // to 2 s), then reach again from there and pin the hand on the point in world space through the grip.
        var lastOrigin = rig.Origin.position;
        float stillSince = Now;
        float lowY = lastOrigin.y,
            highY = lastOrigin.y;
        for (float until = Now + 2f; Now < until && Now - stillSince < 0.3f; )
        {
            SetHand(left, rig.Origin.InverseTransformPoint(inside));
            yield return null;
            lowY = Mathf.Min(lowY, rig.Origin.position.y);
            highY = Mathf.Max(highY, rig.Origin.position.y);
            if (Vector3.Distance(rig.Origin.position, lastOrigin) > 0.02f)
            {
                lastOrigin = rig.Origin.position;
                stillSince = Now;
            }
        }
        if (Now - stillSince < 0.3f)
        {
            stepNote += F(
                $"; sunk-in grip skipped: the view never held still for 0.3 s in 2 s under the stoop (origin y {lowY:0.00} to {highY:0.00})"
            );
            yield break;
        }
        yield return ReachDown(left, () => inside, 0.2f);
        if (OverReach(left) is { } beyond)
        {
            stepNote += F(
                $"; sunk-in grip skipped: the view moved {Vector3.Distance(originBefore, rig.Origin.position):0.00} m under the stoop and the point left reach ({beyond})"
            );
            yield break;
        }
        yield return OtherHandOnApple(left, inside);
        if (!stepOk)
            yield break;
        var others = otherHandApple;
        var hoveredBefore =
            Interaction.instance != null ? Interaction.instance.currentHovered : null;
        var glowBefore = PhysicalInteraction.GripPreview(left);
        if (others != null && !ReferenceEquals(glowBefore, lug))
        {
            Fail(
                $"with the other hand on an Apple, the hand sunk into {lug.name} previews {Label(glowBefore)}, hovered {Label(hoveredBefore)}"
            );
            yield break;
        }
        // Only the case the head sees is taken from inside (SunkInto); without the other hand's Apple, that hand's aim may
        // hold the hover on the case instead.
        if (
            !ReferenceEquals(PhysicalInteraction.HeadPick, lug) && !ReferenceEquals(glowBefore, lug)
        )
        {
            stepNote +=
                $"; sunk-in grip skipped: the head sees {Label(PhysicalInteraction.HeadPick)}, not the case, and it does not glow";
            yield break;
        }
        float handIn = Gap(rig.Hand(left).position, lug);
        float originMoved = Vector3.Distance(originBefore, rig.Origin.position);
        // In reach of a wall, floor or lid the plain overlap takes the case and SunkInto never runs: no proof of it.
        if (GripTouch(lug, rig.Hand(left).position) is { } touched)
        {
            Fail(
                F(
                    $"setup: the sunk hand is within the grab radius of {lug.name}'s {touched}, so the grip would not need SunkInto: hand {rig.Hand(left).position}, aimed {inside} ({Vector3.Distance(rig.Hand(left).position, inside):0.00} m off), view moved {originMoved:0.00} m through the look"
                )
            );
            yield break;
        }
        // Pinned on the point while the grip closes and takes it; the touch is read every frame up to the take, so a
        // hand that drifted onto a wall or the lid meanwhile cannot pass by plain overlap.
        string touchedAtTake = null;
        for (float gripStart = Now; Now - gripStart < 1.1f; )
        {
            SetHand(left, rig.Origin.InverseTransformPoint(inside));
            if (others != null)
                AimHand(rig, !left, CentreOf(others));
            Script(left).Grip = Mathf.Clamp01((Now - gripStart) / 0.1f);
            yield return null;
            touchedAtTake ??= GripTouch(lug, rig.Hand(left).position);
            if (ReferenceEquals(PhysicalInteraction.HandTarget(left), lug) || lug.IsOpen)
                break;
        }
        if (touchedAtTake != null)
        {
            yield return GripTo(left, 0f, 0.1f);
            Fail(
                F(
                    $"setup: while the grip closed the sunk hand drifted within the grab radius of {lug.name}'s {touchedAtTake}: hand {rig.Hand(left).position}, aimed {inside}"
                )
            );
            yield break;
        }
        bool took = ReferenceEquals(PhysicalInteraction.HandTarget(left), lug) || lug.IsOpen;
        var sunkNote = F(
            $"before the grip: hovered {Label(hoveredBefore)}, glow on {Label(glowBefore)}, hand {handIn:0.00} m from the case, view moved {originMoved:0.00} m through the look, aim hand {PhysicalInteraction.AimHand}, {StanceNote()}; {PhysicalInteraction.LastGripNote}"
        );
        yield return GripTo(left, 0f, 0.1f);
        if (others != null && Gone(others))
            Fail($"the grip sunk into {lug.name} took the other hand's Apple; {sunkNote}");
        else if (!took)
            Fail(
                $"a hand sunk into {lug.name} took nothing: grip {PhysicalInteraction.HandAction(left)}, hovered "
                    + $"{Label(Interaction.instance != null ? Interaction.instance.currentHovered : null)}; {sunkNote}"
            );
        else
        {
            stepNote +=
                "; a hand sunk into it takes it too"
                + (others != null ? ", the other hand on an Apple" : "");
            if (others != null)
                DespawnOne(others.gameObject);
            SetHand(!left, otherHandFrom);
            Script(!left).Rotation = otherHandTurn;
            yield return PastTheWallsCheck(lug, left);
        }
    }

    /// <summary>The Apple <see cref="OtherHandOnApple"/> put on the other hand's aim, or null; and that hand's pose
    /// before it.</summary>
    Item otherHandApple;

    Vector3 otherHandFrom;
    Quaternion otherHandTurn;

    /// <summary>vr.82b, #429: the other hand's item is the game's hover while a hand is sunk into the case, which only the
    /// head's own pick then still names. Aims the other hand at an Apple on its side until it previews it, the sunk hand
    /// pinned at <paramref name="inside"/>. Without a spot that works the step says so and goes on.</summary>
    IEnumerator OtherHandOnApple(bool left, Vector3 inside)
    {
        otherHandApple = null;
        var rig = VRRig.Instance;
        otherHandFrom = Script(!left).Position;
        otherHandTurn = Script(!left).Rotation;
        HeadFrame(out _, out var forward, out var right);
        var side = Flat(rig.Origin.TransformDirection(left ? right : -right));
        var ahead = Flat(rig.Origin.TransformDirection(forward));
        Item apple = null;
        // Beside a head stooped over the case the hand is in the case itself, which it then takes: up and back as well.
        foreach (float back in new[] { 0f, 0.3f })
        {
            HandBesideHead(!left);
            Script(!left).Position += (Vector3.up - forward) * back;
            yield return null;
            yield return null;
            var from = rig.Hand(!left).position;
            if (apple == null)
                apple = SpawnTestItem(AppleFragment, from + side * 0.8f);
            if (apple == null)
                yield break;
            foreach (float turn in new[] { 0f, 0.5f, -0.5f })
            {
                GlowPlace(
                    apple,
                    from + (side + ahead * turn).normalized * 0.8f + Vector3.up * 0.1f
                );
                for (float until = Now + 0.5f; Now < until; )
                {
                    SetHand(left, rig.Origin.InverseTransformPoint(inside));
                    AimHand(rig, !left, CentreOf(apple));
                    yield return null;
                }
                if (ReferenceEquals(PhysicalInteraction.GripPreview(!left), apple))
                {
                    otherHandApple = apple;
                    yield break;
                }
            }
        }
        stepNote +=
            $"; the other hand's Apple NOT RUN: it previews {Label(PhysicalInteraction.GripPreview(!left))} from every spot";
        DespawnOne(apple.gameObject);
        SetHand(!left, otherHandFrom);
        Script(!left).Rotation = otherHandTurn;
    }

    /// <summary>
    /// vr.82b, #54: a hand outside the walls of the hovered case, by more than the grab radius, inside the world-axis box
    /// round it, takes nothing and lights nothing. A case lying square has no such point, and a hover lost to the pose
    /// proves nothing: each is a note reading `past-the-walls check skipped`.
    /// </summary>
    IEnumerator PastTheWallsCheck(Luggage lug, bool left)
    {
        var rig = VRRig.Instance;
        if (lug.IsOpen)
        {
            stepNote += "; past-the-walls check skipped: the sunk grip's hold opened the case";
            yield break;
        }
        if (!PastTheWalls(lug, rig.Head.position, out var past))
        {
            stepNote += "; past-the-walls check skipped: its world box adds no point in reach";
            yield break;
        }
        LookAtPoint(lug.Center());
        yield return ReachDown(left, () => past, 0.3f);
        if (OverReach(left) is { } far)
        {
            stepNote += "; past-the-walls check skipped: " + far;
            yield break;
        }
        for (float until = Now + 0.4f; Now < until; )
        {
            AimHand(rig, left, lug.Center());
            yield return null;
        }
        var hovered = Interaction.instance != null ? Interaction.instance.currentHovered : null;
        if (!ReferenceEquals(hovered, lug))
        {
            stepNote += $"; past-the-walls check skipped: hovered {Label(hovered)}, not the case";
            yield break;
        }
        // The hand aims at the case, which glows for that (#429): only a glow at the hand is judged.
        var glow = PhysicalInteraction.PreviewPointed(left)
            ? null
            : PhysicalInteraction.GripPreview(left);
        var at = rig.Hand(left).position;
        yield return GripTo(left, 1f, 0.1f);
        yield return WaitFor(
            () => ReferenceEquals(PhysicalInteraction.HandTarget(left), lug),
            0.4f
        );
        bool took = ReferenceEquals(PhysicalInteraction.HandTarget(left), lug);
        yield return GripTo(left, 0f, 0.1f);
        if (took || ReferenceEquals(glow, lug))
            Fail(
                F(
                    $"a hand {Gap(at, lug):0.00} m from {lug.name}'s solids, outside its walls, took {took} and lit {Label(glow)}: hand {at}, case up {lug.transform.up}"
                )
            );
        else
            stepNote += F(
                $"; a hand over {InteractConfig.Instance.GrabRadius + 0.1f:0.00} m off its walls, in its world box, does not"
            );
    }

    /// <summary>The nearest point to <paramref name="eye"/>, in reach and clear of the face, on a 0.1 m grid over the
    /// world-axis box round the case's solids, with the case's own box more than 0.1 m past the grab radius away.</summary>
    static bool PastTheWalls(Luggage lug, Vector3 eye, out Vector3 point)
    {
        var root = lug.transform;
        var box = default(CaseBox);
        var world = new Bounds(root.position, Vector3.zero);
        bool any = false;
        foreach (var col in lug.GetComponentsInChildren<Collider>())
        {
            if (!col.enabled || col.isTrigger)
                continue;
            PhysicalInteraction.AddToCase(ref box, root, col);
            if (any)
                world.Encapsulate(col.bounds);
            else
                world = col.bounds;
            any = true;
        }
        float clear = InteractConfig.Instance.GrabRadius + 0.1f;
        float best = MaxHandFromEye * 0.9f * (MaxHandFromEye * 0.9f);
        point = default;
        bool found = false;
        for (float x = world.min.x; x <= world.max.x; x += 0.1f)
        for (float y = world.min.y; y <= world.max.y; y += 0.1f)
        for (float z = world.min.z; z <= world.max.z; z += 0.1f)
        {
            var p = new Vector3(x, y, z);
            float sq = (p - eye).sqrMagnitude;
            if (
                sq < best
                && sq > 0.35f * 0.35f
                && !box.Within(root.InverseTransformPoint(p).N(), clear)
            )
            {
                best = sq;
                point = p;
                found = true;
            }
        }
        return found;
    }

    /// <summary>
    /// vr.82b's sunk hand: in the case's own frame, at <paramref name="low"/> moved to at least 0.3 m in from every wall,
    /// midway between the floor under it and the lid's lower face, so that neither is within the grab radius and only
    /// SunkInto can take the case. The floor is the highest solid base box under that spot; a concave base has none, so
    /// its bottom. The lid's colliders are left out (named Lid*, see <see cref="LidGesture.LidFace"/>), as they overhang
    /// the walls.
    /// </summary>
    static Vector3 SunkPoint(Luggage lug, Vector3 low)
    {
        const float In = 0.3f;
        var root = lug.transform;
        var colliders = lug.GetComponentsInChildren<Collider>();
        var whole = default(CaseBox);
        foreach (var col in colliders)
            if (IsBase(col))
                PhysicalInteraction.AddToCase(ref whole, root, col);
        var at = root.InverseTransformPoint(low);
        float x = Mathf.Clamp(at.x, whole.Min.X + In, whole.Max.X - In);
        float z = Mathf.Clamp(at.z, whole.Min.Z + In, whole.Max.Z - In);
        float floor = whole.Min.Y;
        foreach (var col in colliders)
        {
            if (col is not BoxCollider || !IsBase(col))
                continue;
            var one = default(CaseBox);
            PhysicalInteraction.AddToCase(ref one, root, col);
            if (one.Min.X <= x && x <= one.Max.X && one.Min.Z <= z && z <= one.Max.Z)
                floor = Mathf.Max(floor, one.Max.Y);
        }
        float face = LidGesture.LidFace(lug, out var up) - Vector3.Dot(root.position, up);
        return root.TransformPoint(x, (floor + face) * 0.5f, z);

        static bool IsBase(Collider col) =>
            col.enabled
            && !col.isTrigger
            && !col.name.StartsWith("Lid", System.StringComparison.Ordinal);
    }

    /// <summary>
    /// vr.82b's low grip: a point of the case's near side that <see cref="LidGesture.ReadsLow"/> by at least
    /// <see cref="LidLowMargin"/>, which the grip's own query touches. Run 14 (#54): the surface point came out inside
    /// the 0.05 m give and the grip took the lid half. Runs 22-23: on LuggageClown the first such point lay off the case,
    /// so the grip found nothing. Lower probes are tried down to <see cref="LidLowProbe"/>; false when none qualifies.
    /// </summary>
    static bool LowGripPoint(Luggage lug, Vector3 eye, out Vector3 point)
    {
        for (float up = -(LidGesture.LidGive + LidLowMargin); up >= -LidLowProbe; up -= 0.05f)
            if (
                NearSide(lug, eye, up, out point)
                && LidGesture.ReadsLow(lug, point, LidLowMargin)
                && GripTouch(lug, point) != null
            )
                return true;
        point = default;
        return false;
    }

    /// <summary>How far (m) under the lid's give vr.82b's low grip aims, clear of the lid/base split.</summary>
    const float LidLowMargin = 0.05f;

    /// <summary>How far (m) under its render centre vr.82b looks for that grip. A LuggageClown tilted over on a rock had
    /// its seam 0.55 m under the centre on the near side, and solid colliders reaching 1.1 m under it (#54, #127). Past
    /// the solids the grip's own query finds nothing, so the search can still fail.</summary>
    const float LidLowProbe = 1.2f;

    /// <summary>The point of <paramref name="lug"/>'s enabled solid colliders nearest a probe on the side toward
    /// <paramref name="from"/>, <paramref name="up"/> metres from its render centre, pulled 2 cm out. False when no
    /// collider gave one.</summary>
    static bool NearSide(Luggage lug, Vector3 from, float up, out Vector3 point)
    {
        var center = lug.Center();
        var probe = center + Flat(from - center) * 1f + Vector3.up * up;
        var best = probe;
        float bestSq = float.MaxValue;
        foreach (var col in lug.GetComponentsInChildren<Collider>())
        {
            if (col.isTrigger || !col.enabled)
                continue;
            // A concave mesh has no closest-point query, and its bounds can sit well off the real surface (run 60:
            // LuggageAncient's box put the hand where the 0.12 m grab sphere met no triangle, so the grip went to
            // interact and no low-grip hint came). Cast at it from the player's side instead to find the surface.
            Vector3 p;
            if (col is MeshCollider { convex: false })
            {
                var outward = Flat(from - center);
                var ray = new Ray(probe + outward * 1.5f, -outward);
                if (!col.Raycast(ray, out var hit, 3f))
                    continue;
                p = hit.point;
            }
            else
                p = col.ClosestPoint(probe);
            float d = (p - probe).sqrMagnitude;
            if (d < bestSq)
            {
                bestSq = d;
                best = p;
            }
        }
        point = best + Flat(from - center) * 0.02f;
        return bestSq < float.MaxValue;
    }

    /// <summary>How far (m) <paramref name="at"/> is from the case's closed lid (its solid boxes named Lid*, as
    /// <see cref="LidGesture.LidFace"/> reads it), 0 in it; from its render centre's height with no such box.</summary>
    static float LidGap(Luggage lug, Vector3 at)
    {
        float best = float.PositiveInfinity;
        foreach (var box in lug.GetComponentsInChildren<BoxCollider>())
            if (
                box.enabled
                && !box.isTrigger
                && box.name.StartsWith("Lid", System.StringComparison.Ordinal)
            )
                best = Mathf.Min(best, Vector3.Distance(box.ClosestPoint(at), at));
        return float.IsInfinity(best) ? Mathf.Abs(at.y - lug.Center().y) : best;
    }

    /// <summary>The bounds of the case's enabled solid colliders; empty with none.</summary>
    static Bounds SolidBounds(Luggage lug)
    {
        Bounds? solid = null;
        foreach (var col in lug.GetComponentsInChildren<Collider>())
        {
            if (col.isTrigger || !col.enabled)
                continue;
            if (solid is { } b)
            {
                b.Encapsulate(col.bounds);
                solid = b;
            }
            else
                solid = col.bounds;
        }
        return solid ?? default;
    }

    /// <summary>Top of the bounds of the case's enabled solid colliders: on a tilted case, its highest corner.</summary>
    static float SolidTop(Luggage lug)
    {
        float top = float.NegativeInfinity;
        foreach (var col in lug.GetComponentsInChildren<Collider>())
            if (col.enabled && !col.isTrigger)
                top = Mathf.Max(top, col.bounds.max.y);
        return top;
    }

    /// <summary>The collider of <paramref name="lug"/> the grip's own query touches at <paramref name="at"/>, or null:
    /// the same mask, trigger mode and radius as PhysicalInteraction.FindCandidate (PhysicalInteraction.cs:1737-1743).</summary>
    static string GripTouch(Luggage lug, Vector3 at)
    {
        foreach (
            var col in Physics.OverlapSphere(
                at,
                InteractConfig.Instance.GrabRadius,
                HelperFunctions.AllPhysicalExceptCharacter,
                QueryTriggerInteraction.Collide
            )
        )
            if (ReferenceEquals(col.GetComponentInParent<IInteractible>(), lug))
                return col.name;
        return null;
    }

    /// <summary>Why a step-in may warp: ground within 0.5 m of the floor it stands on, <paramref name="to"/> being 0.1 m
    /// over that floor. Run 23 vr3 stepped off a rock and fell 9.4 m beside the case (#54). The terrain mask can hit the
    /// case, and a step onto a long case would stand the body on it.</summary>
    static bool GroundAtStep(Vector3 to) =>
        Terrain(to + Vector3.up * 0.4f, Vector3.down, 1f, out var g)
        && g.collider.GetComponentInParent<Luggage>() == null;

    /// <summary>The setup failure when <see cref="LowGripPoint"/> finds nothing, with what the case is made of.</summary>
    static string NoLowGrip(Luggage lug)
    {
        var list = new System.Text.StringBuilder();
        foreach (var col in lug.GetComponentsInChildren<Collider>())
            list.Append(
                F(
                    $"{col.name} {col.GetType().Name} convex {col is MeshCollider { convex: true }} enabled {col.enabled} bounds {col.bounds}; "
                )
            );
        return F(
            $"setup: no low grip point on {lug.name}: centre y {lug.Center().y:0.00}, solid top y {SolidTop(lug):0.00}; {list}"
        );
    }

    /// <summary>vr.83c's food distance from the fire base: 0.25 m outside the cook column (FireGestures' 0.6 m), where
    /// the removed warmth ramp used to play.</summary>
    const float WarmthOut = 0.85f;

    /// <summary>vr.83c: the cook ramp starts only once the game holds the fire (FireGestures.UpdateCook; the warmth
    /// ramp outside the column went in the haptics audit, R6). Food held 0.25 m short of a lit fire's cook column gives
    /// no progress feel for 2 s, and the game neither holds the fire nor cooks; carried into the column, the progress
    /// feel comes once the campfire is the game's held interactable, not before.</summary>
    IEnumerator CookWarmthStep(Item foodPrefab)
    {
        var c = Character.localCharacter;
        var fire = Nearest<Campfire>(c.Center, f => f.state != Campfire.FireState.Spent);
        if (fire == null || !Setting("Interaction", "CookOverFire", true))
        {
            stepSkip = fire == null ? "no campfire loaded" : "Interaction.CookOverFire is off";
            yield break;
        }
        var fireBase = ItemGestures.FireBase(fire);
        if (!fire.Lit)
        {
            fire.LightWithoutReveal();
            yield return Until(() => fire.Lit, 3f, "campfire did not light");
            if (!stepOk)
                yield break;
        }
        // Take the food well clear of the column (an earlier fire step may have left the body at the fire).
        yield return WarpFacing(fireBase, 2.5f);
        yield return GiveAndHold(foodPrefab);
        if (!stepOk)
            yield break;
        var food = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        yield return GripTo(left, 1f, 0.1f);
        // Stand so the idle hold already puts the food 0.85 m out, measured from this hold: a fixed stand left it in
        // the cook column at 0.95 m (run 17: food 0.72 m ahead of the body, 0.28 m out) or far out at 2.01 m (run 18:
        // the carry then reached 1.10 m from the eye).
        var ahead = Flat(VRRig.Instance.Head.forward);
        var held = food != null ? food.Center() - c.Center : Vector3.zero;
        float lead = Vector3.Dot(new Vector3(held.x, 0f, held.z), ahead);
        yield return ApproachFire(fireBase, WarmthOut + lead);
        if (food == null)
            yield break;
        float idleOut = FlatDistance(food.Center(), fireBase);
        if (idleOut < WarmthOut - 0.2f || idleOut > WarmthOut + 0.2f)
        {
            Fail(
                F(
                    $"could not stand with the idle food just outside the column: food {lead:0.00} m ahead of the body, stand {WarmthOut + lead:0.00} m asked, body {FlatDistance(c.Center, fireBase):0.00} m out, food {idleOut:0.00} m out"
                )
            );
            yield break;
        }
        int before = Cooked(food);
        // FireGestures: the column is 0.6 m around the base, 0.2 to 1 m up. 0.85 m up is waist height, in reach of a
        // standing player (0.55 m up was knee height, past an arm).
        var goal = fireBase + Flat(c.Center - fireBase) * WarmthOut + Vector3.up * 0.85f;
        var interaction = Interaction.instance;
        bool heldFire = false;
        float mark = CueMark();
        float end = Now + 2f;
        BeginCarry();
        while (Now < end && food != null)
        {
            CarryToward(left, food.Center(), goal);
            heldFire |=
                interaction != null && ReferenceEquals(interaction.currentHeldInteractible, fire);
            yield return null;
        }
        var trace = FireTrace("vr.83c", food != null ? food.Center() : goal, fireBase, left);
        if (OverReach(left) is { } far)
        {
            Fail($"{far}: {trace}");
            yield break;
        }
        if (food == null)
        {
            Fail("the food left the hand outside the column: " + trace);
            yield break;
        }
        // Outside the column (FireGestures' 0.6 m, 0.2-1 m up), inside the old 0.5 m warmth margin.
        float outside = HeatZone.Distance(food.Center().N(), fireBase.N(), 0.6f, 0.2f, 1f);
        float progressAt = CueLog.Capture.Hand(left).FeelAt[(int)CueFeel.Progress];
        if (outside < 0.05f || outside > 0.5f)
        {
            Fail(
                F(
                    $"the food ended {outside:0.00} m from the cook column, not 0.05-0.5 m outside it: {trace}"
                )
            );
            yield break;
        }
        if (heldFire || Cooked(food) != before)
        {
            Fail("the food reached the heat column in the outside phase: " + trace);
            yield break;
        }
        if (progressAt >= mark)
        {
            Fail(
                F(
                    $"a Progress feel {progressAt - mark:0.00} s into 2 s outside the column, where none should play: {trace}"
                )
            );
            yield break;
        }
        var outsideNote = F($"no Progress for 2 s {outside:0.00} m outside the column");

        // Into the near side of the column, as vr.25 cooks: from the usual fire stand, stooped, the hand in reach.
        yield return ApproachFire(fireBase);
        if (food == null)
            yield break;
        var into = fireBase + Flat(c.Center - fireBase) * 0.35f + Vector3.up * 0.55f;
        yield return StoopOver(into, 0.6f);
        float heldAt = float.PositiveInfinity;
        mark = CueMark();
        end = Now + GameTiming.Budget(1f, 3f);
        BeginCarry();
        // The hold is read before the feel: the stoop can carry the food into the column, so the cook hold may already
        // run here, and a ramp tick on this frame or the hold's next would otherwise end the loop with the hold unseen.
        bool heldBefore =
            interaction != null && ReferenceEquals(interaction.currentHeldInteractible, fire);
        while (Now < end && food != null)
        {
            if (
                float.IsPositiveInfinity(heldAt)
                && interaction != null
                && ReferenceEquals(interaction.currentHeldInteractible, fire)
            )
                heldAt = CueMark();
            if (CueLog.Capture.Felt(left, CueFeel.Progress, mark, out _))
                break;
            CarryToward(left, food.Center(), into);
            HoldInReach(left);
            yield return null;
        }
        trace = FireTrace("vr.83c", food != null ? food.Center() : into, fireBase, left);
        yield return ExpectFeel(left, CueFeel.Progress, mark, within: 0f);
        if (!stepOk)
        {
            stepNote = $"{outsideNote}; {ReachNote()}; {trace}";
            yield break;
        }
        progressAt = CueLog.Capture.Hand(left).FeelAt[(int)CueFeel.Progress];
        if (float.IsPositiveInfinity(heldAt))
            Fail($"a Progress feel in the column, but the game never held the campfire: {trace}");
        else if (progressAt < heldAt)
            Fail(
                F(
                    $"a Progress feel {heldAt - progressAt:0.00} s before the game held the campfire: {trace}"
                )
            );
        else
            stepNote = F(
                $"{outsideNote}; in the column {cueNote} {progressAt - heldAt:0.00} s after the game held the fire{(heldBefore ? " (held once stooped)" : "")}; {ReachNote()}"
            );
    }

    /// <summary>
    /// vr.88: an unlit scout cannon's fuse lit by a held flame (<see cref="FlameToFuse"/>: the light gesture holds
    /// interact on the fuse, whose finished hold calls <c>ScoutCannon.Light</c>, ScoutCannonFuse.cs:48-51, :99-102).
    /// Standing beside the fuse, away from the entry's 1 m pull (ScoutCannon.cs:66-110), within interact.world's 4 m:
    /// the countdown is felt as a rising progress ramp on the off hand (the body channel). The shot itself is the game's
    /// to tell: no notice follows it (cue audit R53a).
    /// </summary>
    IEnumerator CannonStep(Item torchPrefab)
    {
        var c = Character.localCharacter;
        var cannon = Nearest<ScoutCannon>(c.Center, k => !k.lit);
        GameObject placed = null;
        if (cannon == null)
            cannon = SpawnCannon(out placed);
        var entry =
            cannon != null ? GameMember.Field<ScoutCannon, Transform>("entry")(cannon) : null;
        var fuse = cannon != null ? cannon.GetComponentInChildren<ScoutCannonFuse>() : null;
        if (entry == null || fuse == null)
        {
            DestroySpawned(placed);
            stepSkip =
                entry == null
                    ? "no scout cannon loaded or placeable"
                    : "the scout cannon has no fuse";
            yield break;
        }
        try
        {
            yield return CannonFires(torchPrefab, cannon, fuse, entry);
        }
        finally
        {
            DestroySpawned(placed);
        }
    }

    /// <summary>
    /// A scout cannon placed offline as the Scout Cannon item places one (<c>Constructable.FinishConstruction</c>,
    /// Constructable.cs:158-191: <c>PhotonNetwork.Instantiate</c> of its <c>constructedPrefab</c>), on the ground 3 m
    /// ahead, its barrel facing away. Null when no item builds one. Remove it with <see cref="DestroySpawned"/>.
    /// </summary>
    static ScoutCannon SpawnCannon(out GameObject placed)
    {
        placed = null;
        GameObject prefab = null;
        foreach (var it in SandboxActions.Items)
        {
            if (
                it != null
                && it.TryGetComponent(out Constructable build)
                && build.constructedPrefab != null
                && build.constructedPrefab.GetComponentInChildren<ScoutCannon>(true) != null
            )
            {
                prefab = build.constructedPrefab;
                break;
            }
        }
        var rig = VRRig.Instance;
        if (prefab == null || rig == null || rig.Head == null)
            return null;
        var forward = Flat(rig.Head.forward);
        var at = Character.localCharacter.Center + forward * 3f;
        if (Terrain(at + Vector3.up * 3f, Vector3.down, 8f, out var ground))
            at = ground.point;
        placed = Photon.Pun.PhotonNetwork.Instantiate(
            prefab.name,
            at,
            Quaternion.LookRotation(forward, Vector3.up),
            0
        );
        return placed != null ? placed.GetComponentInChildren<ScoutCannon>() : null;
    }

    static void DestroySpawned(GameObject placed)
    {
        if (placed != null)
            Photon.Pun.PhotonNetwork.Destroy(placed);
    }

    IEnumerator CannonFires(
        Item torchPrefab,
        ScoutCannon cannon,
        ScoutCannonFuse fuse,
        Transform entry
    )
    {
        var c = Character.localCharacter;
        yield return FlameToFuse(
            torchPrefab,
            fuse,
            () => cannon.lit,
            GameTiming.Budget(fuse.GetInteractTime(c), 3f)
        );
        if (!stepOk)
            yield break;
        if (!cannon.lit)
        {
            Fail(
                "the flame did not light the fuse: "
                    + flameNote
                    + F(
                        $"; body {Vector3.Distance(c.Center, entry.position):0.00} m from the entry"
                    )
            );
            yield break;
        }
        float mark = CueMark();
        bool off = VRInput.OffHandLeft;
        float fromEntry = Vector3.Distance(c.Center, entry.position);
        // Pull the torch back off the fuse, as a player steps back from a lit cannon.
        yield return StandUp(torchLeft);
        yield return ExpectFeel(off, CueFeel.Progress, mark, within: 1.5f);
        if (!stepOk)
            yield break;
        var ramp = cueNote;
        // The shot is the game's (ScoutCannon.cs:170-187): wait it out so it does not land in the next step.
        yield return WaitFor(
            () => !cannon.lit,
            GameTiming.Budget(cannon.fireTime + cannon.fallFor, 3f)
        );
        stepNote = F(
            $"{cannon.name} lit by the flame ({flameNote}), body {fromEntry:0.00} m from the entry: {ramp}; {(cannon.lit ? "still lit after its fire time" : "fired and reset")}"
        );
    }

    /// <summary>
    /// vr.92: a checkpoint flag planted by the hand-aimed use (CheckpointConstructable, CheckpointFlag.Initialize
    /// :25-41) and then used (<c>Character.TryCheckpoint</c>, Character.cs:643, the call a death makes at :599) is
    /// taken, and the warp keeps the own eyes; with Camera.DetachOnRagdoll on the step notes the chase view instead. The
    /// warp is the game's to tell: no notice follows it
    /// (cue audit R53a). The death itself is not staged: DeathSteps owns that.
    /// </summary>
    IEnumerator CheckpointStep()
    {
        var flagItem = FindItemComponent<CheckpointConstructable>();
        if (flagItem == null)
        {
            stepSkip = "no checkpoint flag item";
            yield break;
        }
        var c = Character.localCharacter;
        int flags = c.data.checkpointFlags.Count;
        yield return GiveAndHold(flagItem.GetComponent<Item>());
        if (!stepOk)
            yield break;
        var item = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        yield return GripTo(left, 1f, 0.1f);
        // The constructable aims from the hand (interact.aim): turn it until the game's own preview check passes
        // (Constructable.cs:62-69), as vr.163 does; a fixed aim at the ground was refused in vr33.
        var build = item.GetComponent<Constructable>();
        HeadFrame(out var head, out var forward, out _);
        SetHand(left, head + forward * 0.3f + Vector3.down * 0.2f);
        yield return AimHeld(
            c,
            left,
            BuildPitches,
            AllYaws,
            () => item != null && item.CanUsePrimary() && build.currentPreview != null
        );
        if (!aimFound)
        {
            Fail($"no ground within {build.maxConstructDistance:0.0} m that the flag would take");
            yield break;
        }
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        yield return WaitFor(
            () => c.data.checkpointFlags.Count > flags,
            GameTiming.Budget(GameTiming.UseSeconds(item), 3f)
        );
        Script(left).Trigger = 0f;
        Script(left).TriggerTouch = false;
        if (c.data.checkpointFlags.Count <= flags)
        {
            Fail("the flag was not planted");
            yield break;
        }
        var flag = c.data.checkpointFlags[c.data.checkpointFlags.Count - 1];
        var at = flag.transform.position;
        if (!c.TryCheckpoint())
        {
            Fail("TryCheckpoint did not use the flag");
            yield break;
        }
        float checkpointAt = Now;
        static bool FirstPerson() => Rig.RigDriver.ViewOnBody && !Rig.RigDriver.ViewDetached;
        bool chased = !FirstPerson();
        // The chase view can start a few frames after the call: watch for it through the warp's fade.
        yield return WaitFor(
            () =>
            {
                chased |= !FirstPerson();
                return chased;
            },
            1f
        );
        // TryCheckpoint drops ragdoll control to 0 (Character.cs:661), so with Camera.DetachOnRagdoll on the chase view
        // shows for a while: wait for first person so the end eye shot shows the head view (#180).
        chased |= !FirstPerson();
        yield return WaitFor(FirstPerson, 5f - (Now - checkpointAt));
        string viewNote =
            !FirstPerson() ? "; still in the chase view 5 s after TryCheckpoint"
            : chased
                ? F(
                    $"; ragdoll chase view for {Now - checkpointAt:0.0} s after TryCheckpoint (control 0, Character.cs:661; Camera.DetachOnRagdoll)"
                )
            : "; no chase view after TryCheckpoint";
        stepNote =
            F(
                $"flag at {at}, body {Vector3.Distance(c.Center, at):0.0} m from it; shortcut: Character.TryCheckpoint called directly, the death that calls it (Character.cs:599) is not staged"
            ) + viewNote;
        if (chased && !Rig.CameraFeature.DetachOnRagdoll.Value)
            Fail("the view left the own eyes after TryCheckpoint" + viewNote);
    }

    // ---------------------------------------------------------------- end of run

    /// <summary>99-save-untouched (last step of the self-test and the MP script): the player's quicksave is exactly
    /// as it was when the guard armed (<see cref="SelfTestProgressGuard"/>): same presence, size, last write and
    /// SHA-256, after a run that lit a real campfire and won; and every achievement and stat Steam serves reads as it
    /// did at the start (#329). The note says what the guards blocked, and that the save check had nothing to catch when
    /// the run never tried to write it (a flat run).</summary>
    IEnumerator SaveUntouched()
    {
        yield return null;
        if (!SelfTestProgressGuard.Active)
        {
            Fail("progress and save guard not armed");
            yield break;
        }
        var now = FileFingerprint.Of(SelfTestProgressGuard.SavePath);
        var note =
            $"{SelfTestProgressGuard.SavePath}: at start {SelfTestProgressGuard.SaveAtStart}, now {now}; {SelfTestProgressGuard.BlockedNote()}";
        if (SelfTestProgressGuard.SaveCallsBlocked == 0)
            note +=
                " (nothing tried to write the save in this run: its check had nothing to catch)";
        var start = SelfTestProgressGuard.ProfileAtStart;
        var end = SelfTestProgressGuard.ReadProfile();
        var changed = ProfileSnapshot.Changes(start, end);
        stepNote =
            note
            + "; "
            + (changed != null ? "profile changed: " + changed : ProfileSnapshot.Note(start, end));
        if (!SelfTestProgressGuard.SaveAtStart.Same(now))
            Fail("the player's quicksave changed");
        else if (changed != null)
            Fail("the player's achievements or stats changed");
    }

    /// <summary>Reads the player's profile once, as soon as Steam serves it (<see cref="SaveUntouched"/> compares it).
    /// </summary>
    static IEnumerator ReadProfileAtStart()
    {
        // Two minutes: Steam is up before the title, and a longer poll would cost frames the perf steps measure.
        for (int i = 0; i < 120 && SelfTestProgressGuard.ProfileAtStart == null; i++)
        {
            SelfTestProgressGuard.ProfileAtStart = SelfTestProgressGuard.ReadProfile();
            if (SelfTestProgressGuard.ProfileAtStart == null)
                yield return Wait(1f);
        }
        if (SelfTestProgressGuard.ProfileAtStart is { } profile)
            Plugin.Log.LogInfo(
                $"[progress-guard] read {profile.Read} achievements and stats, to compare at the end"
            );
        else
            Plugin.Log.LogWarning(
                "[progress-guard] Steam served no achievement or stat in 2 min (not initialised, or offline without them): the last step cannot compare the profile"
            );
    }

    /// <summary>Opt-in for the end-of-run slot when the progress guard is not in place.</summary>
    const string EndRunFlag = "-peakxr-selftest-endrun";

    static readonly string[] EndOfRunIds =
    {
        "vr.85-campfire-segment",
        "vr.89-to-peak",
        "vr.89-altar-full",
        "vr.89b-amulet-socket",
        "vr.585-amulet-raised",
        "vr.93-summit-flare",
        "vr.93b-summit-countdown",
        "vr.86-end-screen",
        "vr.86b-no-flat-screens",
    };

    /// <summary>The Nadir's steps (<see cref="NadirSteps"/>), apart: <c>vr.86b</c> needs the slot above, not these.</summary>
    static readonly string[] NadirIds = { "vr.90-soul-pillar", "vr.91-portal" };

    /// <summary>The level the Nadir's steps load when the end screen took the last one, and the airport after them.</summary>
    static readonly string[] NadirTripIds = { "08-nadir-level", "08-nadir-airport" };

    /// <summary>The end screen on the cinema screen (<see cref="CinemaEndScreen"/>), apart from the slot above:
    /// <c>vr.86b</c> judges that slot's screens, where the cinema showing would count as flat.</summary>
    const string CinemaEndId = "vr.86c-end-screen-cinema";

    /// <summary>The level <see cref="CinemaEndId"/> loads when the end screen took the last one.</summary>
    static readonly string[] CinemaTripIds = { "08b-cinema-level" };

    /// <summary>
    /// The end-of-run slot (<see cref="Script"/>, after every hand, segment and death step): steps that advance or
    /// end the run. A real campfire advances the segment; then the summit props on the Peak; last the end screen,
    /// which wins the run and returns to the airport. The Nadir's steps (<see cref="NadirSteps"/>) come after it, on a
    /// level of their own, and leave the run at the airport too, where the summary and quit run as after any test.
    /// </summary>
    IEnumerator EndOfRunSteps()
    {
        // A flat run lists no VR step (VRStepRuns).
        if (!VRRun)
            yield break;
        if (!Ready || Singleton<MapHandler>.Instance == null)
        {
            var why = SelfTestReport.CouldNotSetUp(
                !Ready
                    ? "the level is not ready (loading, no character or not offline)"
                    : "no MapHandler in this scene"
            );
            foreach (var id in EndOfRunIds)
                Skip(id, why);
            Skip(CinemaEndId, why);
            Skip(DefeatEndId, why);
            foreach (var id in NadirIds)
                Skip(id, why);
            yield break;
        }
        // These win the run, light a real campfire, summon the helicopter and visit the summit: never without the
        // self-test's progress guard, unless the user opts in to granting real progress.
        if (
            !SelfTestProgressGuard.Active
            && Array.IndexOf(Environment.GetCommandLineArgs(), EndRunFlag) < 0
        )
        {
            string why = $"needs {EndRunFlag} (grants real progress)";
            foreach (var id in EndOfRunIds)
                Skip(id, why);
            Skip(CinemaEndId, why);
            Skip(DefeatEndId, why);
            foreach (var id in NadirIds)
                Skip(id, why);
            yield break;
        }
        flatScreens.Clear();
        watchFlat = true;
        StartCoroutine(WatchFlatScreens());
        yield return HandStep("vr.85-campfire-segment", 240f, CampfireSegmentStep());
        yield return WarpBack();
        yield return Run("vr.89-to-peak", 150f, Jump(Segment.Peak, "vr-89-peak"));
        // The summit steps start from the Peak itself (PeakHandStep): the shared settle would warp them to TheKiln's
        // home spot, the base camp 375 m below, where the body crept 2 cm/s off the spot in vr46 (vr.90 "not settled",
        // net drift at the 3 cm limit after the warp; vr.91's settle there needed a second warp).
        yield return PeakHandStep("vr.89-altar-full", 40f, AltarFullStep());
        yield return PeakHandStep("vr.89b-amulet-socket", 120f, AmuletSocketStep());
        yield return PeakHandStep("vr.585-amulet-raised", 120f, HandCheckAmuletRaisedStep());
        yield return PeakHandStep("vr.93-summit-flare", 180f, FlareStep());
        yield return Run("vr.93b-summit-countdown", 40f, SummitCountdownStep());
        yield return PeakHandStep("vr.86-end-screen", 420f, EndScreenStep());
        watchFlat = false;
        yield return Run("vr.86b-no-flat-screens", 5f, FlatScreensVerdict());
        yield return CinemaEndScreen();
        yield return NadirSteps();
        yield return DefeatEndScreen();
    }

    /// <summary>
    /// The end screen again with <c>ComfortEvents.CutsceneView</c> Screen (#400 F52): every run pins it to Viewpoint,
    /// so <c>vr.86</c> judges the view in the scene and this step the cinema screen. On a level of its own when the end
    /// screen took the last one (as <see cref="NadirSteps"/>), and it leaves the run at the airport too.
    /// </summary>
    IEnumerator CinemaEndScreen()
    {
        if (Filtered(CinemaEndId))
            yield break;
        // Also when vr.86 failed on its way there: a run already won is no level to win again.
        if (InScene("Airport") || !Filtered("vr.86-end-screen"))
        {
            yield return Run("08b-cinema-level", 480f, TripLevel("08b-cinema-level"));
            // The win reads the scout report's last entry (CharacterStats.FixLastEntry, CharacterStats.cs:340-347), and
            // above 1200 units nothing is recorded (:238): the jump to the Peak must leave one from below (cs-110 threw).
            var stats =
                Character.localCharacter != null ? Character.localCharacter.refs.stats : null;
            float waitUntil = Now + 15f;
            while (stats != null && stats.timelineInfo.Count == 0 && Now < waitUntil)
                yield return null;
            Plugin.Log.LogInfo($"[selftest] 08b-cinema-level scout report: {StatsNote(stats)}");
        }
        if (!Ready || InScene("Airport") || Singleton<MapHandler>.Instance == null)
            Skip(CinemaEndId, SelfTestReport.CouldNotSetUp("no level to win on the cinema screen"));
        else
            yield return PeakHandStep("vr.86c-end-screen-cinema", 480f, CinemaEndScreenStep());
    }

    /// <summary>
    /// The two hand steps in the Nadir (#331), last of all: the jump there switches every other segment off and
    /// <c>VoidBiomeActive</c> stays set, so it ends the mountain run. After vr.86 the run stands at the airport: today's
    /// level is loaded from there as at the start of the run, and the airport after it, so the steps that follow the slot
    /// start where the end screen left them.
    /// </summary>
    IEnumerator NadirSteps()
    {
        if (Array.TrueForAll(NadirIds, Filtered))
            yield break;
        // Also when vr.86 failed on its way there: a run already won is no level to judge these on.
        bool trip = InScene("Airport") || !Filtered("vr.86-end-screen");
        if (trip)
        {
            yield return Run("08-nadir-level", 480f, NadirLevel());
            SandboxActions.SetGodMode(true);
        }
        yield return NadirStep("vr.90-soul-pillar", 90f, PillarStep());
        yield return NadirStep("vr.91-portal", 90f, PortalStep());
        if (trip && !InScene("Airport"))
            yield return Run("08-nadir-airport", 180f, BackToAirport());
    }

    IEnumerator NadirLevel() => TripLevel("08-nadir-level");

    /// <summary>A level of its own for a step after the end screen: from the airport, or back to it first.</summary>
    IEnumerator TripLevel(string shot)
    {
        if (!InScene("Airport"))
            yield return BackToAirport();
        else
            yield return Until(() => Ready, 30f, "airport not ready");
        if (!stepOk)
            yield break;
        yield return Wait(4f);
        yield return Level(shot);
    }

    /// <summary>
    /// A hand step in the Nadir (<see cref="NadirSteps"/>): both its objects sit under the Void segment's parent
    /// (<c>VoidBiome.segment</c>, off until then), so the jump that brings them up is the game's own
    /// (<c>MapHandler.GoToVoidRoutine</c>, MapHandler.cs:875).
    /// </summary>
    IEnumerator NadirStep(string id, float timeout, IEnumerator body)
    {
        if (!Ready || InScene("Airport") || Singleton<MapHandler>.Instance == null)
            Skip(id, SelfTestReport.CouldNotSetUp("no level to jump to the Nadir from"));
        else if (VoidBiome.instance == null)
            Skip(id, "this level has no Nadir (VoidBiome)");
        else
            yield return ScriptedHandsStep(id, timeout, PeakSetup(id, body, Segment.Void));
    }

    /// <summary>
    /// A scripted-hands step on the summit (<see cref="HandStep"/> without its settle): the Peak sits in TheKiln's
    /// segment slot, so the shared settle warps a body that strayed back to TheKiln's home spot, 375 m down (vr38:
    /// vr.93 and vr.86 ran there, the latter ungrounded). Jumps to the Peak instead, whose landing the jump itself
    /// checks, then runs <paramref name="body"/> with the usual teardown.
    /// </summary>
    IEnumerator PeakHandStep(string id, float timeout, IEnumerator body) =>
        ScriptedHandsStep(id, timeout, PeakSetup(id, body));

    IEnumerator PeakSetup(string id, IEnumerator body, Segment segment = Segment.Peak)
    {
        Recover();
        ClosePause();
        yield return DropHeld();
        if (!stepOk)
            yield break;
        yield return Jump(
            segment,
            id.Replace('.', '-') + "-" + segment.ToString().ToLowerInvariant()
        );
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        EmptyHotbar(c);
        SnapshotItems();
        BeginHands();
        yield return Wait(0.3f);
        yield return body;
    }

    readonly HashSet<string> flatScreens = new(StringComparer.Ordinal);
    bool watchFlat;

    /// <summary>
    /// Watches the end-of-run slot for screens that are not placed in the world: in VR every menu and screen is a
    /// world panel or the view is in the 3D scene. Twice a second, while <see cref="watchFlat"/>: the cinema screen
    /// showing a camera feed though comfort.events puts the view in the cutscene (the credits did, user report); a
    /// screen-space canvas ui.world should have placed (not its mirror-only Hidden or Fade kinds) visible for over
    /// 1 s; and a RawImage of a RenderTexture covering most of a screen-space canvas.
    /// </summary>
    IEnumerator WatchFlatScreens()
    {
        var since = new Dictionary<int, float>();
        while (watchFlat)
        {
            if (VRSession.Active)
                Safe("world.flat-scan", () => ScanFlat(since));
            yield return Wait(0.5f);
        }
    }

    void ScanFlat(Dictionary<int, float> since)
    {
        var where = SceneManager.GetActiveScene().name;
        if (
            RunFlowRuntime.CinemaShowing
            && PeakXR.Comfort.ComfortEventsConfig.Cutscene != PeakXR.Comfort.CutsceneView.Screen
        )
            flatScreens.Add($"cinema screen showing a camera feed ({where})");
        foreach (var canvas in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
        {
            int id = canvas.GetInstanceID();
            // A screen-space-camera canvas whose camera draws into a texture is not on screen: the texture is shown
            // elsewhere (Canvas_Hero draws the biome title through heroCamera into heroImage, GUIManager.cs:144-160,
            // which ui.spatial places as a world sign). That texture's RawImage is checked below where it is shown. A
            // disabled camera draws nothing of its own: the guidebook's Book/Camera renders only by hand
            // (Guidebook.cs:243), and once the hold sweep's pages destroyed its shared texture (Guidebook.cs:122) its
            // canvas read as flat with nothing drawing it (fix5 full run, flakes run 8).
            if (
                !canvas.isActiveAndEnabled
                || !canvas.isRootCanvas
                || canvas.renderMode == RenderMode.WorldSpace
                || (
                    canvas.renderMode == RenderMode.ScreenSpaceCamera
                    && canvas.worldCamera != null
                    && (canvas.worldCamera.targetTexture != null || !canvas.worldCamera.enabled)
                )
            )
            {
                since.Remove(id);
                continue;
            }
            var kind = CanvasRules.Classify(
                canvas,
                canvas.GetComponentInChildren<Selectable>() != null,
                false,
                out _
            );
            if (kind is CanvasKind.Hidden or CanvasKind.Fade || !Drawn(canvas))
            {
                since.Remove(id);
                continue;
            }
            if (!since.TryGetValue(id, out float first))
                since[id] = Now;
            else if (Now - first > 1f)
            {
                var cam = canvas.worldCamera;
                flatScreens.Add(
                    $"'{ScenePath(canvas.transform)}' {canvas.renderMode} ({kind}, camera {(cam != null ? $"{ScenePath(cam.transform)} enabled {cam.enabled}, target {(cam.targetTexture != null ? cam.targetTexture.name : "none")}" : "none")}) in {where}"
                );
            }
            foreach (var raw in canvas.GetComponentsInChildren<RawImage>())
            {
                if (!raw.isActiveAndEnabled || raw.texture is not RenderTexture)
                    continue;
                var canvasRect = ((RectTransform)canvas.transform).rect;
                var rect = raw.rectTransform.rect;
                if (rect.width * rect.height >= 0.6f * canvasRect.width * canvasRect.height)
                    flatScreens.Add($"camera feed '{raw.name}' on '{canvas.name}' in {where}");
            }
        }
    }

    /// <summary><paramref name="t"/>'s path from its scene root, so a fail line names whose canvas it is.</summary>
    static string ScenePath(Transform t)
    {
        var path = t.name;
        for (var p = t.parent; p != null; p = p.parent)
            path = p.name + "/" + path;
        return path;
    }

    /// <summary>Some graphic of <paramref name="canvas"/> actually draws (enabled, not faded out).</summary>
    static bool Drawn(Canvas canvas)
    {
        foreach (var g in canvas.GetComponentsInChildren<Graphic>())
        {
            if (
                g.isActiveAndEnabled
                && g.color.a > 0.01f
                && g.canvasRenderer.GetInheritedAlpha() > 0.01f
            )
                return true;
        }
        return false;
    }

    /// <summary>vr.86b: nothing in the end-of-run slot was a flat screen (see <see cref="WatchFlatScreens"/>).</summary>
    IEnumerator FlatScreensVerdict()
    {
        yield return null;
        if (flatScreens.Count > 0)
            Fail("flat screens in VR: " + string.Join("; ", flatScreens));
        else
            Note("no flat screen, overlay or camera feed during the end-of-run slot");
    }

    /// <summary>
    /// vr.85: a bare-hand grip on the next unlit campfire with everyone in range lights it for real
    /// (Campfire.cs:327-338 <c>Light_Rpc(true)</c>, :473-508): the segment advances (<c>MapHandler.GoToSegment</c>,
    /// MapHandler.cs:680) under ui.runflow's fade, and no refusal cue fires.
    /// </summary>
    IEnumerator CampfireSegmentStep()
    {
        var map = Singleton<MapHandler>.Instance;
        var c = Character.localCharacter;
        var from = map.GetCurrentSegment();
        // The end slot starts in TheKiln's slot, which has no fire ahead (vr40): go back to the Alpine, whose end
        // fire advances to the Caldera.
        if (!HasFireAhead(from))
        {
            yield return Jump(Segment.Alpine, "vr-85-alpine");
            if (!stepOk)
                yield break;
            from = map.GetCurrentSegment();
        }
        var ahead = from;
        // The fire that advances past this segment; the segment loop's jumps light every fire behind them, so it is
        // usually lit by now and gets set back to unlit locally first (UnlitCampfire). It is then lit for real.
        var fire = UnlitCampfire(f => f.advanceToSegment > ahead, out var was);
        if (fire == null)
        {
            SetupSkip("no campfire ahead of " + from);
            yield break;
        }
        stepNote = $"{fire.name} was {was}";
        yield return ApproachFire(ItemGestures.FireBase(fire));
        SelfTestCampfirePatch.Hold = false;
        bool left = !VRInput.LeftHanded;
        yield return GripLogs(left, fire);
        if (!stepOk)
        {
            RestoreFire(fire, was);
            yield break;
        }
        // An unlit fire is lit by holding interact on it (Campfire.cs:321-337: Off, everyone in range, Light_Rpc with
        // the segment advance; IsInteractible is true while Off, :353-357). With no log under the grip sphere the grip
        // is the head-aimed interact (run 62: candidate None, the fire not looked at), so look at the logs as a player
        // does when reaching for them.
        LookAtPoint(fire.Center());
        yield return Wait(0.3f);
        float mark = CueMark();
        yield return GripTo(left, 1f, 0.1f);
        float eyeHand = Vector3.Distance(
            VRRig.Instance.Head.position,
            VRRig.Instance.Hand(left).position
        );
        yield return Until(
            () => fire.Lit,
            GameTiming.Budget(GameTiming.InteractSeconds(fire, c), 3f),
            "the grip hold did not light " + fire.name + "; " + PhysicalInteraction.LastGripNote
        );
        yield return GripTo(left, 0f, 0.1f);
        // Not lit: put back what the local reset changed.
        RestoreFire(fire, was);
        if (!stepOk)
            yield break;
        // Any refusal on the lighting hand is wrong, FriendsFar most of all (notices are fine).
        var grip = CueLog.Capture.Hand(left);
        if (grip.ReasonAt >= mark && grip.Reason == DenyReason.FriendsFar)
        {
            Fail("FriendsFar fired with everyone in range");
            yield break;
        }
        if (grip.ReasonAt >= mark && !grip.Notice)
        {
            Fail($"{grip.Reason} refused the grip that lit {fire.name}");
            yield break;
        }
        // The segment index moves at the start of the game's swap coroutine, but the view swaps only after the fog
        // catches up plus 1 s (MapHandler.cs:705-714), and run flow fades for that moment: watch the fade through
        // its whole arm-and-hold (vr41 stopped looking when the index moved and saw no fade). The drawn fade
        // (FadeView.Alpha), not the requested target, and only once the swap armed, so a leftover warp fade from
        // the approach cannot pass for it.
        bool armed = false;
        for (float end = Now + 3f; Now < end && !armed; )
        {
            armed = RunFlowRuntime.SegmentPending;
            yield return null;
        }
        // #216: the whole fade frame by frame, from the arming until the view has been open 0.3 s, or 2.3 s (the
        // judge's OpenWithin plus 0.5) after the swap's busy window ends. The swap (MapHandler.ActivateCurrentSegment,
        // MapHandler.cs:675, called at :714) is the jump: the first sample after it must be black.
        bool fadeOn = Setting("UI.RunFlow", "FadeOnSegmentChange", true);
        var trace = new FadeTrace();
        var proof = new DarkProof();
        var fadeFails = new List<string>();
        var fadeNotes = new List<string>();
        var fadeHolders = new List<string>();
        if (armed)
        {
            int lastSwap = RunFlowRuntime.LastSegmentSwapFrame;
            bool Swapped()
            {
                int f = RunFlowRuntime.LastSegmentSwapFrame;
                bool j = f != lastSwap;
                lastSwap = f;
                return j;
            }
            float busyEnd = -1f;
            float clearSince = -1f;
            yield return SampleFade(
                trace,
                () => RunFlowRuntime.SegmentPending,
                Swapped,
                () =>
                {
                    if (fadeOn && !proof.Started && trace.BlackAt >= 0f)
                    {
                        proof.Started = true;
                        StartCoroutine(
                            Guard(
                                FadeDarkProof(proof, fadeFails, "vr-85-black"),
                                Now + EyeReadSeconds + 2f,
                                ProofFault(proof)
                            )
                        );
                    }
                    if (RunFlowRuntime.SegmentPending)
                    {
                        busyEnd = -1f;
                        clearSince = -1f;
                        return false;
                    }
                    if (busyEnd < 0f)
                        busyEnd = Now;
                    clearSince =
                        !FadeClear ? -1f
                        : clearSince < 0f ? Now
                        : clearSince;
                    return (clearSince >= 0f && Now - clearSince >= 0.3f) || Now - busyEnd >= 2.3f;
                },
                60f,
                fadeHolders
            );
            if (proof.Started)
                yield return AwaitDarkProof(proof, fadeNotes);
            fadeNotes.Add(HolderNote(fadeHolders));
        }
        if (!armed && fadeOn)
        {
            Fail($"run flow never armed its segment fade for {fire.name}");
            yield break;
        }
        float fade = trace.Peak;
        float target = trace.PeakTarget;
        var judged = FadeJudge.Judge(
            trace,
            trace.FirstRiseAt,
            new FadeLimits
            {
                Expected = true,
                CloseWithin = 0.8f,
                MinHold = 0.3f,
                OpenWithin = 1.8f,
                CoverJumps = true,
            },
            out var fadeNote
        );
        if (judged != null)
            fadeFails.Insert(0, judged);
        fadeNotes.Insert(0, fadeNote);
        var note =
            $"{fire.name} (was {was}): {from} -> {map.GetCurrentSegment()}, fade peak {fade:0.00} drawn ({target:0.00} asked), eye-hand {eyeHand:0.00} m at the grip, stooped {headDrop:0.00} m; "
            + string.Join("; ", fadeNotes);
        if (map.GetCurrentSegment() <= from)
            Fail("segment did not advance: " + note);
        else if (fadeOn && fade < 0.5f)
            Fail("no fade over the segment swap: " + note);
        else if (fadeOn && fadeFails.Count > 0)
            Fail("segment fade: " + string.Join("; ", fadeFails) + " | " + note);
        else
            stepNote = note;
    }

    /// <summary>
    /// vr.89b: with an amulet in one hand, the free hand pointed at the altar socket it would fill (<see
    /// cref="AltarSocket"/>, the slot order of RPC_InsertAmulet, Peak/ScoutStatue.cs:172-185) from within arm's reach
    /// (reach guard: 1 m from the eye) hovers the statue within vanilla's 2 m interact reach and its grip runs the
    /// statue's hold with the progress ramp until the amulet goes in. The altar is emptied locally and restored.
    /// Peak only.
    /// </summary>
    IEnumerator AmuletSocketStep()
    {
        if (!Setting("Interaction", "AmuletInSocket", true))
        {
            stepSkip = "Interaction.AmuletInSocket is off";
            yield break;
        }
        var statue = Object.FindFirstObjectByType<ScoutStatue>();
        var slots =
            statue != null ? GameMember.Field<ScoutStatue, int[]>("hasAmulets")(statue) : null;
        AmuletBase amulet = null;
        // An amulet the altar takes: the ScoutAmulet tag (ScoutStatue.cs:288-295) and a socket index
        // (RPC_InsertAmulet ignores any other, :172-175).
        foreach (var it in SandboxActions.Items)
        {
            if (
                slots != null
                && it != null
                && (it.itemTags & Item.ItemTags.ScoutAmulet) != 0
                && it.TryGetComponent(out AmuletBase a)
                && a.amuletIndex >= 0
                && a.amuletIndex < slots.Length
            )
            {
                amulet = a;
                break;
            }
        }
        if (statue == null || amulet == null || statue.amuletObjects == null)
        {
            stepSkip =
                statue == null
                    ? "no scout statue loaded (Peak only)"
                    : "no amulet with a socket index";
            yield break;
        }
        var saved = (int[])slots.Clone();
        try
        {
            // Two stands: 1.3 m back, clear of the statue's rock, and 0.7 m back against it, where a pointed grip must
            // still insert rather than climb (GripContext.PointedAtTaker; vr50's grip there pressed nothing).
            var notes = new List<string>();
            foreach (float back in new[] { 1.3f, 0.7f })
            {
                for (int i = 0; i < slots.Length; i++)
                    slots[i] = -1;
                yield return DropHeld();
                if (!stepOk)
                    yield break;
                yield return PointInsert(statue, amulet, back, notes);
                if (!stepOk)
                    yield break;
            }
            for (int i = 0; i < slots.Length; i++)
                slots[i] = -1;
            yield return DropHeld();
            if (!stepOk)
                yield break;
            yield return GlancePocket(statue, amulet, notes);
            if (!stepOk)
                yield break;
            stepNote = string.Join(" | ", notes);
        }
        finally
        {
            Array.Copy(saved, slots, slots.Length);
        }
    }

    /// <summary>The way the summit statue's sockets face, away from its body: the warps came from the Peak landing
    /// (-z), behind the statue, and stood the body on its base inside it (AmuletScoutStatue/Mesh spans z
    /// 2269.9-2272.3 with the sockets at 2271.4-2271.7, Peak run).</summary>
    static Vector3 StatueFront(ScoutStatue statue)
    {
        var body = new Bounds(statue.transform.position, Vector3.zero);
        foreach (var r in statue.GetComponentsInChildren<Renderer>())
            if (r.enabled)
                body.Encapsulate(r.bounds);
        var sockets = Vector3.zero;
        int n = 0;
        foreach (var socket in statue.amuletObjects)
        {
            if (socket == null)
                continue;
            sockets += WorldHolds.SocketCenter(socket);
            n++;
        }
        var outward = n > 0 ? sockets / n - body.center : Vector3.zero;
        outward.y = 0f;
        return outward.sqrMagnitude > 1e-4f ? outward.normalized : default;
    }

    /// <summary>A vr.89b stand: the amulet given and gripped 2.5 m out, then carried to <paramref name="back"/> metres
    /// from its socket's foot, the socket picked.</summary>
    IEnumerator CarryAmuletTo(ScoutStatue statue, AmuletBase amulet, float back)
    {
        // Stand beside the socket it will fill (an empty altar: its own type's, AltarSocket), not the statue's
        // root: vr34 stood by the root and ended 2.16 m short.
        var target = WorldHolds.SocketCenter(statue.amuletObjects[amulet.amuletIndex]);
        // The player draws the amulet with the grip already closed, never closing a hand fresh beside the statue, whose
        // body falls in that hand's grab sphere (vr72: the amulet hand's grip resolved to GrabInteractible). So the
        // amulet is given and gripped 2.5 m out, aimed at the ground with the head looking down (a scripted grip reads
        // as a point, GripIntent.IsPointing, vr69), and carried in.
        var front = StatueFront(statue);
        yield return WarpBeside(target, 2.5f, front);
        var me = Character.localCharacter;
        yield return Landed(me);
        yield return GiveAndHold(amulet.GetComponent<Item>());
        if (!stepOk)
            yield break;
        var held = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        HeadFrame(out _, out var level, out _);
        Script(left).Rotation = HandLook(Vector3.down, level);
        LookAtPoint(Feet(me));
        yield return Wait(0.3f);
        int holdsAtGive = WorldHolds.StatueHolds;
        yield return GripTo(left, 1f, 0.1f);
        yield return Wait(0.2f);
        yield return WarpBeside(target, back, front);
        // Landed and still before the point (vr69 failed with the torso still moving after the warp).
        yield return Landed(me);
        if (WorldHolds.StatueHolds > holdsAtGive || !ReferenceEquals(HeldItem(), held))
        {
            Fail(
                $"the amulet hand's own grip started the statue's hold before the point ({PhysicalInteraction.LastGripNote})"
            );
            yield break;
        }
        yield return Until(
            () => WorldHolds.SocketTarget >= 0,
            2f,
            $"no socket picked for {amulet.name} (index {amulet.amuletIndex}, statue enabled {statue.isActiveAndEnabled}, {statue.amuletObjects.Length} sockets)"
        );
    }

    /// <summary>One vr.89b stand: <paramref name="back"/> metres from the socket's foot, the amulet in one hand, the
    /// free hand pointed at the socket from within arm's reach, gripping until the statue's hold puts it in.</summary>
    IEnumerator PointInsert(ScoutStatue statue, AmuletBase amulet, float back, List<string> notes)
    {
        yield return CarryAmuletTo(statue, amulet, back);
        if (!stepOk)
            yield break;
        var me = Character.localCharacter;
        var held = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        var socketAt = WorldHolds.SocketCenter(statue.amuletObjects[WorldHolds.SocketTarget]);
        float socketUp = socketAt.y - Feet(Character.localCharacter).y;
        var rig = VRRig.Instance;
        var interaction = Interaction.instance;
        // The player path: the socket sits past a hand's reach (2.7 m up, vr36), so as vanilla's camera ray takes
        // the statue within Interaction.distance (field default 2 m, Interaction.cs:7, :203; 2.5 m in the scene),
        // the free hand points at it, held out at shoulder height clear of the body's slots, and grips
        // (interact.physical's hand-aimed interact). The hand never leaves arm's reach of the eye.
        bool free = !left;
        HeadFrame(out var head, out var forward, out var right);
        var handAt = head + forward * 0.45f + (free ? -right : right) * 0.1f + Vector3.down * 0.15f;
        // Aimed a little into the statue from the socket, so the ray rests on its body, not on the socket's edge,
        // where a ray grazing off it for one frame drops the game's hold (Interaction.cs:128-132).
        var into = Flat(statue.transform.position - socketAt);
        var aimAt = socketAt + (into.sqrMagnitude > 1e-4f ? into.normalized * 0.15f : Vector3.zero);
        // The game's Strange Gem rests on the statue's gemSpot at chest height (ScoutStatue.SpawnGem_Master,
        // Peak/ScoutStatue.cs:78-89): from a stand a few centimetres farther back the line from a chest-high hand to
        // the socket meets it first. It is a pickable item, so the game's pick stops there (Interaction.cs:225-241), and
        // the mod's one-held-item rule nulled that pick: the hold dropped at 0.00 (#247). The pick now looks past loose
        // items to the statue (#251), so the hand stays at chest height; the note says what the level line met.
        string blockedBy = "nothing";
        // handAt and head are tracking space (HeadFrame), the ray world space.
        var lineFrom = rig.Origin.TransformPoint(handAt);
        if (
            HandAim.FirstHit(
                me,
                lineFrom,
                (aimAt - lineFrom).normalized,
                Vector3.Distance(lineFrom, aimAt) + 0.3f,
                out var blocker
            )
        )
            blockedBy =
                blocker.collider.GetComponentInParent<ScoutStatue>() == statue
                    ? "the statue"
                    : F($"{ColliderWho(blocker.collider)} at {blocker.distance:0.00} m");
        // What the pick finds past loose items on that line (#251): the statue, or nothing when the line misses it.
        var pastTaker = PhysicalInteraction.TakerPast(
            me,
            lineFrom,
            (aimAt - lineFrom).normalized,
            Vector3.Distance(lineFrom, aimAt) + 0.3f
        );
        string past = ReferenceEquals(pastTaker, statue) ? "the statue" : Label(pastTaker);
        float headOff = Vector3.Angle(
            Flat(forward),
            Flat(rig.Origin.InverseTransformPoint(socketAt) - head)
        );
        void Aim()
        {
            var from = rig.Origin.TransformPoint(Script(free).Position);
            Script(free).Rotation = HandLook(
                rig.Origin.InverseTransformDirection(aimAt - from),
                Vector3.up
            );
        }
        // A deliberate point: index off the trigger, thumb resting on the stick.
        Script(free).TriggerTouch = false;
        Script(free).StickTouch = true;
        Script(free).Trigger = 0f;
        yield return MoveTrack(free, handAt, 0.4f);
        Aim();
        yield return Wait(0.4f);
        float fromEye = Vector3.Distance(rig.Hand(free).position, rig.Head.position);
        float camToSocket = Vector3.Distance(MainCamera.instance.transform.position, socketAt);
        var where =
            $"socket {socketUp:0.00} m over the feet, {camToSocket:0.00} m from the camera (vanilla reach "
            + $"{interaction.distance:0.0} m); pointing hand {fromEye:0.00} m from the eye, its line to the socket meets {blockedBy} (past loose items: {past}), head {headOff:0} deg off the socket";
        if (fromEye > 1f)
        {
            Fail("reach guard: the pointing hand is out of arm's reach: " + where);
            yield break;
        }
        // The pointing pose is the grip itself (middle and ring closed, index off the trigger: GripIntent.IsPointing),
        // so before the grip nothing aims from the hand and the hover is the head's: no gate here (vr57 failed one at
        // 2.1 m). The player looks where they point, then grips; the hover is checked once the hand aims.
        LookAtPoint(socketAt);
        // The socket's plate, once the statue has been the hover for longer than a plate takes to come up.
        string asked = HeldGestures.Coaching(statue.GetInteractionText(), HintText.BringHere);
        float hovered = 0f;
        bool told = false;
        void SeeSocket()
        {
            if (
                ReferenceEquals(interaction.currentHovered, statue)
                && !ReferenceEquals(interaction.currentHeldInteractible, statue)
            )
                hovered += Time.unscaledDeltaTime;
            told |=
                CoachPlate(left, out var plate)
                && plate.Text == asked
                && Vector3.Distance(plate.Anchor, socketAt) <= 0.05f;
        }
        for (float until = Now + 0.5f; Now < until; )
        {
            SeeSocket();
            yield return null;
        }
        float progress = 0f;
        float mark = CueMark();
        // Counted by the mod as each hold starts: the statue's own hold can be short enough to start and finish
        // inside the grip's ramp, before the loop below samples it (vr60: held at the grip, done 0.3 s on).
        int holdsBefore = WorldHolds.StatueHolds;
        yield return GripTo(free, 1f, 0.1f);
        yield return Wait(0.15f);
        var hoveredAtGrip = interaction.currentHovered;
        string rayAtGrip = HandRayNote(free, interaction, socketAt);
        float end =
            Now
            + GameTiming.Budget(GameTiming.InteractSeconds(statue, Character.localCharacter), 3f);
        // The first frame the game's pick is not the statue: what the aiming hand's own ray meets then (#247).
        string lost = null;
        while (Now < end && held != null && ReferenceEquals(HeldItem(), held))
        {
            Aim();
            SeeSocket();
            if (ReferenceEquals(interaction.currentHeldInteractible, statue))
                progress = Mathf.Max(progress, interaction.constantInteractableProgress);
            else if (lost == null && !ReferenceEquals(interaction.currentHovered, statue))
                lost = HandRayNote(free, interaction, socketAt);
            yield return null;
        }
        yield return GripTo(free, 0f, 0.1f);
        Script(free).TriggerTouch = true;
        Script(free).StickTouch = false;
        // The amulet going in is the outcome (ConsumeDelayed takes it from the hand, Peak/ScoutStatue.cs:308); a hold
        // that started but ended with the amulet still in hand was dropped, which is a failure too.
        bool inserted = !ReferenceEquals(HeldItem(), held);
        if (!inserted && WorldHolds.StatueHolds > holdsBefore)
        {
            Fail(
                $"the statue's hold started at {back:0.0} m back but ended without the amulet going in (hold {progress:0.00}; {PhysicalInteraction.LastGripNote}; at the grip {rayAtGrip}; first frame off the statue: {lost ?? "none"}): {where}"
            );
            yield break;
        }
        if (!inserted)
        {
            Fail(
                $"the pointed grip did not start the statue's hold at {back:0.0} m back ({PhysicalInteraction.LastGripNote}; hovered at the grip {Label(hoveredAtGrip)}, aim hand {PhysicalInteraction.AimHand}): {where}"
            );
            yield break;
        }
        if (!told && hovered > 0.3f)
        {
            Fail(
                F(
                    $"the statue was the hover for {hovered:0.00} s and the socket never said '{asked.Replace('\n', '/')}': "
                ) + where
            );
            yield break;
        }
        // The ramp belongs on the gripping (pointing) hand. Since the mark, so the whole hold counts; 1 s more for a
        // hold that ended as the loop did.
        if (
            !CueLog.Capture.Felt(free, CueFeel.Progress, mark, out _)
            && CueLog.Capture.Felt(!free, CueFeel.Progress, mark, out _)
        )
        {
            Fail(
                $"the hold's progress ramp went to the amulet hand, not the pointing one: {where}"
            );
            yield break;
        }
        // A hold over in a few frames may give the contact tick of its start and no ramp tick: either is the
        // press felt on the pointing hand.
        if (CueLog.Capture.Felt(free, CueFeel.Contact, mark, out var contact))
            cueNote = contact;
        else
            yield return ExpectFeel(free, CueFeel.Progress, mark, within: CueMark() - mark + 1f);
        if (stepOk)
            notes.Add(
                $"{back:0.0} m back, pointed at socket {WorldHolds.SocketTarget} (its plate {(told ? "read" : "not judged, no hover before the hold")}): hold {progress:0.00}, amulet {(ReferenceEquals(HeldItem(), held) ? "still held" : "inserted")}; {where}; at the grip {rayAtGrip}; {cueNote}"
            );
    }

    /// <summary>
    /// vr.89b's glance (#251): the head on the socket, so its ray is on the statue, while the free hand points at a
    /// loose item, which is the game's hover and glows (#429), whose line finds no taker behind it. The hand's own line decides what the grip aims at, so the press
    /// is not aimed at a taker: the grip pockets the item, starts no statue hold and gives no InTheWay. A stand where
    /// no such line or hover can be set up says "NOT RUN" in the note.
    /// </summary>
    IEnumerator GlancePocket(ScoutStatue statue, AmuletBase amulet, List<string> notes)
    {
        yield return CarryAmuletTo(statue, amulet, 1.3f);
        if (!stepOk)
            yield break;
        var me = Character.localCharacter;
        var held = HeldItem();
        bool free = !LocalHold.ItemInLeftHand;
        var rig = VRRig.Instance;
        var interaction = Interaction.instance;
        var cam = MainCamera.instance.transform;
        HeadFrame(out var head, out var forward, out var right);
        var side = free ? -right : right;
        var handAt = head + forward * 0.35f + side * 0.15f + Vector3.down * 0.2f;
        var from = rig.Origin.TransformPoint(handAt);
        float reach = interaction.distance - Vector3.Distance(cam.position, from);
        // Down and out to the free hand's side, away from the statue: past the item the line meets the ground.
        var itemAt =
            from
            + rig.Origin.TransformDirection(
                Flat(side + forward * 0.5f) - Vector3.up * 0.8f
            ).normalized * 0.7f;
        var apple = SpawnTestItem(AppleFragment, itemAt);
        if (apple == null)
            yield break;
        yield return null;
        var dir = (apple.Center() - from).normalized;
        if (
            reach <= Vector3.Distance(from, apple.Center())
            || !HandAim.FirstHit(me, from, dir, reach, out var first)
            || first.collider.GetComponentInParent<Item>() != apple
            || PhysicalInteraction.TakerPast(me, from, dir, reach) != null
        )
        {
            notes.Add(
                "glance: NOT RUN, no line from the hand to a loose item without a taker behind it"
            );
            yield break;
        }
        Script(free).TriggerTouch = false;
        Script(free).StickTouch = true;
        Script(free).Trigger = 0f;
        yield return MoveTrack(free, handAt, 0.4f);
        Script(free).Rotation = HandLook(rig.Origin.InverseTransformDirection(dir), Vector3.up);
        LookAtPoint(WorldHolds.SocketCenter(statue.amuletObjects[WorldHolds.SocketTarget]));
        yield return Wait(0.4f);
        if (HeadSees() is var seen && !ReferenceEquals(seen, statue))
        {
            notes.Add(F($"glance: NOT RUN, the head sees {Label(seen)}, not the statue"));
            Script(free).TriggerTouch = true;
            Script(free).StickTouch = false;
            yield break;
        }
        if (!ReferenceEquals(interaction.currentHovered, apple) || !Lit(apple))
        {
            Fail(
                $"glance: the free hand aims at the Apple, the hover is {Label(interaction.currentHovered)}, the Apple glows {Lit(apple)}"
            );
            Script(free).TriggerTouch = true;
            Script(free).StickTouch = false;
            yield break;
        }
        float mark = CueMark();
        int holdsBefore = WorldHolds.StatueHolds;
        yield return GripTo(free, 1f, 0.1f);
        yield return WaitFor(() => apple == null || apple.itemState != ItemState.Ground, 1.5f);
        string press = PhysicalInteraction.LastGripNote;
        bool refused = CueLog.Capture.Fired(free, DenyReason.InTheWay, mark, false, out _);
        yield return GripTo(free, 0f, 0.1f);
        Script(free).TriggerTouch = true;
        Script(free).StickTouch = false;
        bool pocketed = apple == null || apple.itemState != ItemState.Ground;
        if (
            refused
            || !pocketed
            || WorldHolds.StatueHolds > holdsBefore
            || !ReferenceEquals(HeldItem(), held)
        )
            Fail(
                F(
                    $"glance: the grip pointed at a loose item while the head hovered the statue: InTheWay {refused}, item pocketed {pocketed}, statue holds {WorldHolds.StatueHolds - holdsBefore}, amulet {(ReferenceEquals(HeldItem(), held) ? "held" : "gone")}; the press: {press}"
                )
            );
        else
            notes.Add("glance: the hand's line took the loose item past the statue's hover");
    }

    /// <summary>What the aiming hand's ray meets within vanilla's reach less the hand's offset (InteractPatches), and
    /// how far that ray passes from the socket: tells a ray blocked on the way from one aimed past the statue.</summary>
    static string HandRayNote(bool left, Interaction interaction, Vector3 socketAt)
    {
        var aim = VRRig.Instance != null ? VRRig.Instance.Aim(left) : null;
        var cam = MainCamera.instance;
        if (aim == null || cam == null)
            return "no aim";
        float reach = interaction.distance - Vector3.Distance(cam.transform.position, aim.position);
        var toSocket = socketAt - aim.position;
        float miss = Vector3.Cross(aim.forward, toSocket).magnitude;
        string hit = HandAim.FirstHit(
            Character.localCharacter,
            aim.position,
            aim.forward,
            Mathf.Max(0f, reach),
            out var first
        )
            ? F(
                $"{first.collider.name}{(first.collider.isTrigger ? " (trigger)" : "")} at {first.distance:0.00} m ({ColliderWho(first.collider)}), statue {first.collider.GetComponentInParent<ScoutStatue>() != null}"
            )
            : "nothing";
        return F(
            $"hovered {Label(interaction.currentHovered)}, aiming hand {(PhysicalInteraction.AimHand == 0 ? "L" : PhysicalInteraction.AimHand == 1 ? "R" : "none")}, its ray meets {hit} within {reach:0.00} m, passes {miss:0.00} m from the socket {toSocket.magnitude:0.00} m out"
        );
    }

    /// <summary>Where a collider sits in the scene and whether a player sees it: parents, layer, renderer, bounds.</summary>
    static string ColliderWho(Collider col)
    {
        var path = col.name;
        for (var t = col.transform.parent; t != null && path.Length < 120; t = t.parent)
            path = t.name + "/" + path;
        var r = col.GetComponent<Renderer>();
        return F(
            $"{path}, layer {LayerMask.LayerToName(col.gameObject.layer)}, renderer {(r == null ? "none" : r.enabled && r.gameObject.activeInHierarchy ? "shown" : "hidden")}, bounds {col.bounds.center} size {col.bounds.size}"
        );
    }

    static IEnumerator Landed(Character me) =>
        WaitFor(() => me.data.isGrounded && me.data.avarageVelocity.sqrMagnitude < 0.04f, 3f);

    /// <summary>Where a player holds an amulet up to <paramref name="socketAt"/>: at the socket when it is within
    /// reach, else raised over the head straight under it (AltarSocket.Reach); the gesture reads the tracked hand,
    /// so the scripted hand goes there.</summary>
    static Vector3 AmuletOffer(Vector3 socketAt)
    {
        float headY = VRRig.Instance.Head.position.y;
        return socketAt.y <= headY + AltarSocket.RaisedReach
            ? socketAt
            : new Vector3(socketAt.x, headY + 0.25f, socketAt.z);
    }

    /// <summary>vr.90: both open palms laid on the soul pillar (ScoutmasterSoulPillar.cs:51-106) start its 2 s hold
    /// with the progress ramp on both hands; taking them off cancels before it breaks. Nadir only
    /// (<see cref="NadirStep"/>). The game's collider is the orb 2.5 m over the floor, past any reach, so the palms go
    /// on the statue that carries it (<see cref="WorldHolds.PillarStone"/>, #348): at chest height, and as low as a
    /// seated player's hands come. First they face it from 0.15 m off, inside its bounds, where nothing may start.
    /// </summary>
    IEnumerator PillarStep()
    {
        if (!Setting("Interaction", "PalmsOnPillar", true))
        {
            stepSkip = "Interaction.PalmsOnPillar is off";
            yield break;
        }
        var pillar = InNadir<ScoutmasterSoulPillar>();
        if (pillar == null)
            yield break;
        var stone = WorldHolds.PillarStone(pillar);
        if (stone == null)
        {
            Fail("no statue collider beside the soul pillar's orb: a player can reach nothing");
            yield break;
        }
        float eyeHeight = VRRig.Instance.Head.position.y - Feet(Character.localCharacter).y;
        if (!StandAtStone(stone, eyeHeight, out var stand, out var face))
        {
            SetupFailed("no floor spot by the soul pillar with room and stone ahead of both palms");
            yield break;
        }
        // Both hands back first, as vr.91's: held ahead, the open palms can lie on the stone as the body lands, and 2 s
        // later the game's hold has broken the orb (b65).
        HeadFrame(out var eyes, out var ahead, out _);
        SetHand(true, eyes - ahead * 0.1f + Vector3.down * 0.4f);
        SetHand(false, eyes - ahead * 0.1f + Vector3.down * 0.4f);
        yield return WarpTo(stand);
        yield return TurnToward(face, "pillar");
        var holds = new float[2];
        yield return PressPalms(stone, pillar, PalmDrops[0], OffStone, null);
        for (int i = 0; i < PalmDrops.Length && stepOk; i++)
        {
            int at = i;
            yield return PressPalms(stone, pillar, PalmDrops[i], -0.02f, p => holds[at] = p);
        }
        if (stepOk)
            stepNote = F(
                $"on {stone.name}: hold {holds[0]:0.00} from palms {PalmDrops[0]:0.00} m under the eye, {holds[1]:0.00} from {PalmDrops[1]:0.00} m under it, none from {OffStone:0.00} m off it; {cueNote}"
            );
    }

    /// <summary>How far under the eye vr.90 lays its palms: a chest height, then about the height of a seated player's
    /// chest over the same floor.</summary>
    static readonly float[] PalmDrops = { 0.35f, 0.55f };

    /// <summary>How far off the stone vr.90 holds the palms that must start nothing.</summary>
    const float OffStone = 0.15f;

    /// <summary>Half the gap between vr.90's palms.</summary>
    const float PalmSide = 0.15f;

    /// <summary>The floor spot around <paramref name="stone"/> with room for the body whose farthest palm, over both
    /// hands and <see cref="PalmDrops"/>, is nearest the eye; <paramref name="face"/> is a point far
    /// ahead through it, to turn to.</summary>
    static bool StandAtStone(Collider stone, float eyeHeight, out Vector3 stand, out Vector3 face)
    {
        var bounds = stone.bounds;
        float range = bounds.size.magnitude;
        float best = float.MaxValue;
        stand = face = bounds.center;
        for (int yaw = 0; yaw < 360; yaw += 15)
        {
            var ahead = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            for (float d = 0.5f; d <= range; d += 0.1f)
            {
                if (
                    !Terrain(
                        new Vector3(bounds.center.x, bounds.max.y, bounds.center.z) - ahead * d,
                        Vector3.down,
                        bounds.size.y + 2f,
                        out var ground
                    )
                    || ground.normal.y < 0.9f
                    || !StandingRoom(ground.point)
                )
                    continue;
                var eye = ground.point + Vector3.up * eyeHeight;
                float far = 0f;
                foreach (float drop in PalmDrops)
                {
                    far = Mathf.Max(far, PalmSpotDistance(stone, eye, ahead, true, drop));
                    far = Mathf.Max(far, PalmSpotDistance(stone, eye, ahead, false, drop));
                }
                if (far >= best || !OffStoneInBounds(stone, eye, ahead))
                    continue;
                best = far;
                stand = ground.point;
                face = eye + ahead * 10f;
            }
        }
        return best < MaxHandFromEye - 0.1f;
    }

    /// <summary>The palms vr.90 holds off the stone are inside its bounds from here, so a contact read off the bounds
    /// would start the hold there.</summary>
    static bool OffStoneInBounds(Collider stone, Vector3 eye, Vector3 ahead) =>
        PalmSpot(stone, eye, ahead, true, PalmDrops[0], out var l)
        && PalmSpot(stone, eye, ahead, false, PalmDrops[0], out var r)
        && stone.bounds.Contains(l.point + l.normal * OffStone)
        && stone.bounds.Contains(r.point + r.normal * OffStone);

    static float PalmSpotDistance(
        Collider stone,
        Vector3 eye,
        Vector3 ahead,
        bool left,
        float drop
    ) =>
        PalmSpot(stone, eye, ahead, left, drop, out var spot)
            ? Vector3.Distance(eye, spot.point)
            : float.MaxValue;

    /// <summary>Where a palm reaching straight <paramref name="ahead"/> from beside the body meets
    /// <paramref name="stone"/>, its face within 45 degrees of level toward the player.</summary>
    static bool PalmSpot(
        Collider stone,
        Vector3 eye,
        Vector3 ahead,
        bool left,
        float drop,
        out RaycastHit spot
    )
    {
        var side = Vector3.Cross(Vector3.up, ahead) * (left ? -PalmSide : PalmSide);
        return stone.Raycast(
                new Ray(eye + Vector3.down * drop + side, ahead),
                out spot,
                MaxHandFromEye
            )
            && Vector3.Dot(-ahead, spot.normal) > 0.7f;
    }

    /// <summary>The active <typeparamref name="T"/> once the run is in the Nadir; null after a <see cref="SetupFailed"/>
    /// that names the object in its way: the jump switches on the segment both Nadir steps' targets sit in.</summary>
    T InNadir<T>()
        where T : Component
    {
        var found = Object.FindFirstObjectByType<T>(FindObjectsInactive.Include);
        if (found != null && found.gameObject.activeInHierarchy)
            return found;
        var off = found != null ? found.transform : null;
        while (off != null && off.gameObject.activeSelf)
            off = off.parent;
        SetupFailed(
            $"no active {typeof(T).Name} after the jump to the Nadir ({(found == null ? "none in the scene" : $"{found.name} is off through {(off != null ? off.name : "itself")}")})"
        );
        return null;
    }

    /// <summary>Both scripted hands open, palms square to <paramref name="stone"/> straight ahead,
    /// <paramref name="drop"/> metres under the eye and <paramref name="gap"/> off it (negative: pressed in), until the
    /// game's hold on <paramref name="target"/> passes 0.3; then they come off. A null <paramref name="held"/> expects
    /// no hold at all. Palms past a player's reach (<see cref="OverReach"/>) fail either way.</summary>
    IEnumerator PressPalms(
        Collider stone,
        IInteractible target,
        float drop,
        float gap,
        Action<float> held
    )
    {
        var rig = VRRig.Instance;
        // Tracking space, carried into the world for the collider (as LayPalm, issue #4).
        HeadFrame(out var track, out var trackAhead, out _);
        var eye = rig.Origin.TransformPoint(track);
        var ahead = rig.Origin.TransformDirection(trackAhead);
        var interaction = Interaction.instance;
        float mark = CueMark();
        for (int h = 0; h < 2; h++)
        {
            bool left = h == 0;
            if (!PalmSpot(stone, eye, ahead, left, drop, out var spot))
            {
                SetupFailed(
                    F(
                        $"no {stone.name} ahead of the {(left ? "left" : "right")} palm {drop:0.00} m under the eye after the warp"
                    )
                );
                yield break;
            }
            var into = -spot.normal;
            // Palm normal: +X of the left grip pose, -X of the right (GripFrame.Palm).
            var x = left ? into : -into;
            var fingers = Vector3.Cross(x, Vector3.up).normalized;
            Script(left).Grip = 0f;
            HoldTurn(
                left,
                Quaternion.Inverse(rig.Origin.rotation)
                    * HandLook(fingers, Vector3.Cross(fingers, x))
            );
            yield return MoveTo(left, () => spot.point - into * gap, 0.4f);
            if (OverReach(left) is { } far)
            {
                Fail(far);
                yield break;
            }
        }
        float progress = 0f;
        float end = Now + (held == null ? 1f : 2f);
        while (Now < end && progress < 0.3f)
        {
            if (interaction != null && ReferenceEquals(interaction.currentHeldInteractible, target))
                progress = interaction.constantInteractableProgress;
            yield return null;
        }
        HeadFrame(out var back, out var forward, out _);
        FreeTurn(true);
        FreeTurn(false);
        SetHand(true, back - forward * 0.1f + Vector3.down * 0.4f);
        SetHand(false, back - forward * 0.1f + Vector3.down * 0.4f);
        // The contact's exit and the game's cancel, before the next palms.
        yield return Wait(0.5f);
        if (held == null)
        {
            if (progress > 0f)
                Fail(
                    F($"the hold ran to {progress:0.00} from palms {gap:0.00} m off {stone.name}")
                );
            yield break;
        }
        if (progress <= 0f)
        {
            Fail(F($"palms on {stone.name} {drop:0.00} m under the eye did not start the hold"));
            yield break;
        }
        held(progress);
        yield return ExpectFeelBoth(CueFeel.Progress, mark, within: 0f);
    }

    /// <summary>vr.91: a hand pushed into the Nadir's summit portal (Peak/PeakGatePortal.cs:28-128) runs its hold with
    /// the progress ramp and ui.runflow's fade; pulled out at 0.3, the hold cancels and the run goes on. Nadir only
    /// (<see cref="NadirStep"/>). The gate is solid, 13 m tall from under the floor and 1.2 m thick, a convex mesh, so
    /// it is in reach at any hand height (#348): the body stands before its face, and the hand goes in at chest height,
    /// not at its middle 5 m up. From 0.55 m back the settled eye once left the hand 1.09 m to go (b60).</summary>
    IEnumerator PortalStep()
    {
        if (!Setting("Interaction", "HandIntoPortal", true))
        {
            stepSkip = "Interaction.HandIntoPortal is off";
            yield break;
        }
        var portal = InNadir<PeakGatePortal>();
        if (portal == null)
            yield break;
        var gate = portal.GetComponentInChildren<Collider>().bounds;
        var back = Flat(Character.localCharacter.Center - gate.center);
        var stand = gate.ClosestPoint(gate.center + back * gate.extents.magnitude) + back * 0.4f;
        stand.y = gate.min.y + 1f;
        // Both hands back first: held ahead, one is in the gate as the body lands, and 2 s later the run has ended (b62).
        HeadFrame(out var at, out var ahead, out _);
        SetHand(true, at - ahead * 0.1f + Vector3.down * 0.4f);
        SetHand(false, at - ahead * 0.1f + Vector3.down * 0.4f);
        // The turn comes before the warp, as vr.580's: it pivots about the eyes, and after the warp it left the eye 0.9 m
        // from the gate's face, the hand past a player's reach at world scale 1.10 (b64). The stand is on the line from
        // here to the gate, so the heading holds there; what is left to turn after the warp is small.
        yield return TurnToward(gate.center, "portal from afar");
        yield return WarpTo(stand);
        yield return TurnToward(gate.center, "portal");
        bool left = !VRInput.LeftHanded;
        var near = gate.ClosestPoint(VRRig.Instance.Head.position + Vector3.down * 0.35f);
        var into = near + Flat(gate.center - near) * 0.15f;
        var interaction = Interaction.instance;
        float mark = CueMark();
        float fade = 0f;
        yield return MoveTo(left, () => into, 0.4f);
        if (OverReach(left) is { } far)
        {
            Fail("in front of the portal: " + far);
            yield break;
        }
        float progress = 0f;
        float end = Now + 2f;
        // #216: with PortalFade on the fade follows the hold on every frame of it (RunFlowRuntime.PortalProgress).
        bool portalFade = Setting("UI.RunFlow", "PortalFade", true);
        float lag = 0f;
        float lagAt = 0f;
        while (Now < end && progress < 0.3f)
        {
            if (interaction != null && ReferenceEquals(interaction.currentHeldInteractible, portal))
            {
                progress = interaction.constantInteractableProgress;
                if (portalFade && progress - VRFade.Target > lag)
                {
                    lag = progress - VRFade.Target;
                    lagAt = progress;
                }
            }
            fade = Mathf.Max(fade, VRFade.Target);
            yield return null;
        }
        HeadFrame(out var head, out var forward, out _);
        SetHand(left, head - forward * 0.1f + Vector3.down * 0.4f);
        float outAt = Now;
        yield return WaitFor(() => VRFade.Target <= 0.01f, 0.5f);
        float clearAfter = Now - outAt;
        float leftFade = VRFade.Target;
        yield return Wait(Mathf.Max(0f, 0.5f - clearAfter));
        if (progress <= 0f)
        {
            Fail("a hand in the portal did not start the hold");
            yield break;
        }
        if (Character.localCharacter.data.dead || LoadingScreenHandler.loading)
        {
            Fail($"the run ended from a hold pulled out at {progress:0.00}");
            yield break;
        }
        if (portalFade && lag > 0.05f)
        {
            Fail(F($"the portal fade fell {lag:0.00} behind the hold at {lagAt:0.00}"));
            yield break;
        }
        if (portalFade && leftFade > 0.01f)
        {
            Fail(F($"the portal fade still {leftFade:0.00} 0.5 s after the hand came out"));
            yield break;
        }
        yield return ExpectFeel(left, CueFeel.Progress, mark, within: 0f);
        if (stepOk)
            stepNote = F(
                $"hold {progress:0.00}, fade peak {fade:0.00}, most behind the hold {lag:0.00}, clear {clearAfter:0.00} s after the hand came out; {cueNote}"
            );
    }

    /// <summary>
    /// vr.93: a lit flare held at the peak summons the helicopter by itself (Flare.Update, Flare.cs:36-39: holder
    /// <c>IsAtPeak</c>, MountainProgressHandler.cs:198-205, and no Nadir required, Ascents.cs:48), and its
    /// TriggerHelicopter (PeakHandler.SummonHelicopter :58-62) sets <c>summonedHelicopter</c>; the summon is the game's
    /// to tell, so no notice follows it (cue audit R53a). The body first stands on
    /// the summit just past the last progress point (<see cref="SummitSide"/>): the Peak jump lands short of it (vr43
    /// to vr46 "not at the peak"). Only when the flare's own call still does not come is it sent, as a named shortcut.
    /// Afterwards the body steps back off the peak, so the summit countdown cannot end the run before vr.86.
    /// </summary>
    IEnumerator FlareStep()
    {
        var flare = FindItemComponent<Flare>();
        var peak = Singleton<PeakHandler>.Instance;
        if (flare == null || peak == null || peak.summonedHelicopter)
        {
            stepSkip =
                flare == null ? "no flare item"
                : peak == null ? "no PeakHandler"
                : "helicopter already summoned";
            yield break;
        }
        yield return SummitSide(past: true);
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        var progress = Singleton<MountainProgressHandler>.Instance;
        yield return GiveAndHold(flare.GetComponent<Item>());
        if (!stepOk)
            yield break;
        var held = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        yield return GripForUse(left);
        Script(left).Trigger = 1f;
        yield return WaitFor(
            () => HandLights.IsLit(held),
            GameTiming.Budget(GameTiming.UseSeconds(held))
        );
        Script(left).Trigger = 0f;
        yield return WaitFor(() => peak.summonedHelicopter, 2f);
        string sent = null;
        // The flare in hand now: a given trackable item can be replaced by its reconnected copy (vr38: "Reconnected
        // to trackable object ... timed out. Destroying"), leaving the first reference dead.
        var flareNow = HeldItem() != null ? HeldItem().GetComponent<Flare>() : null;
        if (!peak.summonedHelicopter && flareNow != null)
        {
            sent = F(
                $"shortcut: the flare's TriggerHelicopter sent by the step (holder at the peak {progress.IsAtPeak(c.Center)}, Nadir required {Ascents.shouldRequireNadir}, lit {HandLights.IsLit(HeldItem())})"
            );
            flareNow.item.photonView.RPC("TriggerHelicopter", Photon.Pun.RpcTarget.AllBuffered);
        }
        yield return Until(
            () => peak.summonedHelicopter,
            3f,
            $"the helicopter was not summoned (flare in hand {(flareNow != null ? flareNow.name : "none")}, {sent ?? "lit at the peak"})"
        );
        if (!stepOk)
            yield break;
        yield return SummitSide(past: false);
        if (stepOk)
            stepNote = sent ?? "summoned by the flare held at the peak";
    }

    /// <summary>Metres past (or short of) the last progress point's z that <see cref="SummitSide"/> tries.</summary>
    static readonly float[] SummitSteps = { 2f, 4f, 7f };

    /// <summary>
    /// Warps onto summit ground just past (<paramref name="past"/>) or short of the last progress point in z, the line
    /// the game's <c>IsAtPeak</c> draws (MountainProgressHandler.cs:198-205), and checks the body is on that side.
    /// Ground more than 3 m off the height of the ground on the line is a ledge or the void and is not used. Probed
    /// along the body's x first, where the Peak landing stands on summit ground, then along the point's own x: 2-7 m
    /// past the point at its x 0 no ground lay within 3 m while the landing stood grounded at x 6.1 (vr.93, run17).
    /// </summary>
    IEnumerator SummitSide(bool past)
    {
        var progress = Singleton<MountainProgressHandler>.Instance;
        var points = progress != null ? progress.progressPoints : null;
        var c = Character.localCharacter;
        if (points == null || points.Length == 0 || points[points.Length - 1] == null)
        {
            Fail("no progress points: IsAtPeak cannot be met");
            yield break;
        }
        var last = points[points.Length - 1].transform.position;
        var tried = new List<string>();
        foreach (float x in new[] { c.Center.x, last.x })
        {
            if (!GroundUnder(new Vector3(x, last.y, last.z), out var summit))
            {
                tried.Add(F($"x {x:0.0}: no ground on the line"));
                continue;
            }
            foreach (float dz in SummitSteps)
            {
                var probe = new Vector3(x, last.y, last.z + (past ? dz : -dz));
                bool hit = GroundUnder(probe, out var ground);
                if (!hit || Mathf.Abs(ground.y - summit.y) > 3f)
                {
                    tried.Add(
                        hit
                            ? F($"x {x:0.0} z {probe.z:0.0}: {ground.y - summit.y:+0.0;-0.0} m")
                            : F($"x {x:0.0} z {probe.z:0.0}: no ground")
                    );
                    continue;
                }
                yield return WarpTo(ground);
                if (progress.IsAtPeak(c.Center) == past)
                    yield break;
                tried.Add(F($"x {x:0.0} z {probe.z:0.0}: settled at z {c.Center.z:0.00}"));
            }
        }
        Fail(
            F(
                $"no summit ground {(past ? "past" : "short of")} the last progress point {last} (body at {c.Center}, at the peak {progress.IsAtPeak(c.Center)}; tried {string.Join(", ", tried)})"
            )
        );
    }

    /// <summary>Terrain or map ground straight under <paramref name="p"/>, cast from 200 m above it.</summary>
    static bool GroundUnder(Vector3 p, out Vector3 ground)
    {
        bool hit = Terrain(p + Vector3.up * 200f, Vector3.down, 1000f, out var info);
        ground = hit ? info.point : p;
        return hit;
    }

    /// <summary>
    /// vr.93b: the summit countdown (<c>PeakSequence.RPCUpdateTimer</c>, PeakSequence.cs:166) shows its last ten seconds
    /// on the game's own counter, with no tick from the mod (cue audit R53a). Driven by the game itself: with the helicopter
    /// summoned (vr.93) and every player at the peak (<c>Character.CheckWinCondition</c>, Character.cs:986-1001) the
    /// countdown jumps to its last <c>totalWinningSeconds</c> and ticks once per <c>lengthOfASecond</c>
    /// (PeakSequence.cs:98-150). The counter must show a value of 10 or less; then the body steps off the peak before the count ends the run (EndGame at :144-148) and the counter must hide.
    /// </summary>
    IEnumerator SummitCountdownStep()
    {
        var peak = Singleton<PeakHandler>.Instance;
        var endgame = GUIManager.instance != null ? GUIManager.instance.endgame : null;
        var seq =
            peak != null && peak.peakSequence != null
                ? peak.peakSequence.GetComponent<PeakSequence>()
                : null;
        if (!VRSession.Active || peak == null || !peak.summonedHelicopter || endgame == null)
        {
            stepSkip =
                !VRSession.Active ? "VR not active"
                : peak == null || !peak.summonedHelicopter
                    ? SelfTestReport.CouldNotSetUp("the helicopter was not summoned (vr.93)")
                : "no endgame counter";
            yield break;
        }
        if (seq == null || !seq.isActiveAndEnabled)
        {
            Fail("the summit sequence is not running after the summon");
            yield break;
        }
        Recover();
        yield return SummitSide(past: true);
        if (!stepOk)
            yield break;
        int shown = -1;
        yield return WaitFor(
            () =>
                endgame.counterGroup.gameObject.activeSelf
                && int.TryParse(
                    endgame.counter.text,
                    System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out shown
                )
                && shown > 0,
            GameTiming.Budget(seq.timeToWait + 2f * seq.lengthOfASecond, 2f)
        );
        bool counting = endgame.counterGroup.gameObject.activeSelf && shown > 0;
        // Off the peak at once: the count would end the run by itself a few seconds on.
        yield return SummitSide(past: false);
        if (!stepOk)
            yield break;
        if (!counting)
        {
            Fail(
                F(
                    $"the summit countdown never showed (at the peak {Singleton<MountainProgressHandler>.Instance.IsAtPeak(Character.localCharacter.Center)}, waited {seq.timeToWait:0} s plus 2 counts)"
                )
            );
            yield break;
        }
        if (shown > 10)
        {
            Fail($"the countdown showed {shown}, not its last ten seconds");
            yield break;
        }
        yield return WaitFor(() => !endgame.counterGroup.gameObject.activeSelf, 3f);
        if (endgame.counterGroup.gameObject.activeSelf)
            Fail("the countdown kept running after the body left the peak");
        else
            stepNote = $"counter at {shown}; stopped off the peak";
    }

    /// <summary>
    /// vr.86: the run won (<c>RPCEndGame_ForceWin</c>, Character.cs:925) plays the end cutscene, then the end screen
    /// (EndScreen.cs:293-354). Next pressed by the laser (:286) starts the credits; a press in their first 20 s gets
    /// the TooSoon buzz, the moment skipping works the off hand gets one contact tick (the other none), and the next press returns to the airport
    /// (PeakHandler.cs:223-257). Last step of the run.
    /// </summary>
    IEnumerator EndScreenStep(string shots = "vr-86")
    {
        var c = Character.localCharacter;
        var end = GUIManager.instance != null ? GUIManager.instance.endScreen : null;
        if (end == null || end.nextButton == null)
        {
            Fail("no end screen");
            yield break;
        }
        // #216: the run-end fade (RunFlowRuntime.OnRunEnd from Character.RPCEndGame, Character.cs:933) sampled in the
        // background from the RPC until 2 s after the end screen opens (EndScreen's MenuWindow.isOpen,
        // MenuWindow.cs:27); the cut is the main camera switched off (PeakHandler.PrepareEndCutscene, PeakHandler.cs:77).
        var trace = new FadeTrace();
        var proof = new DarkProof();
        var fadeFails = new List<string>();
        var fadeNotes = new List<string>();
        var fadeHolders = new List<string>();
        bool sampleDone = false;
        float endOpenAt = -1f;
        float cutAt = -1f;
        bool fadeExpected =
            RunFlowFeature.Settings == null || RunFlowFeature.Settings.FadeOnRunEnd.Value;
        float triggerAt = Time.unscaledTime;
        c.photonView.RPC("RPCEndGame_ForceWin", Photon.Pun.RpcTarget.All);
        StartCoroutine(
            Guard(
                Flagged(
                    SampleFade(
                        trace,
                        () => false,
                        () => false,
                        () =>
                        {
                            if (fadeExpected && !proof.Started && trace.BlackAt >= 0f)
                            {
                                proof.Started = true;
                                StartCoroutine(
                                    Guard(
                                        FadeDarkProof(proof, fadeFails, shots + "-black"),
                                        Now + EyeReadSeconds + 2f,
                                        ProofFault(proof)
                                    )
                                );
                            }
                            if (
                                cutAt < 0f
                                && (
                                    MainCamera.instance == null
                                    || !MainCamera.instance.gameObject.activeSelf
                                )
                            )
                                cutAt = Time.unscaledTime;
                            if (endOpenAt < 0f && end.isOpen)
                                endOpenAt = Time.unscaledTime;
                            return endOpenAt >= 0f && Time.unscaledTime - endOpenAt >= 2f;
                        },
                        60f,
                        fadeHolders
                    ),
                    () => sampleDone = true
                ),
                Now + 62f,
                _ => { }
            )
        );
        // The report holds on each unlock popup (a cosmetic, new ascents, a promotion) until its own Next is pressed
        // (EndScreen.cs:598-641, PopupNext :573); a forced win unlocks some, and vr34 waited on one for 150 s.
        int popups = 0;
        float until = Now + 150f;
        while (Now < until && !Usable(end.nextButton))
        {
            var popup =
                Usable(end.cosmeticNextButton) ? end.cosmeticNextButton
                : Usable(end.ascentsNextButton) ? end.ascentsNextButton
                : Usable(end.promotionNextButton) ? end.promotionNextButton
                : null;
            if (popup == null)
            {
                yield return null;
                continue;
            }
            // Let the popup's panel settle before aiming at it.
            yield return Wait(0.8f);
            yield return LaserPress(popup);
            popups++;
            yield return Wait(0.6f);
        }
        if (!Usable(end.nextButton))
        {
            Fail($"the end screen's Next did not show ({popups} unlock popups pressed)");
            yield break;
        }
        yield return WaitFor(() => sampleDone, 62f);
        if (proof.Started)
            yield return AwaitDarkProof(proof, fadeNotes);
        fadeNotes.Add(
            F(
                $"camera cut at {(cutAt < 0f ? "never" : F($"{cutAt - triggerAt:0.00} s"))}, end screen open at {(endOpenAt < 0f ? "never" : F($"{endOpenAt - triggerAt:0.00} s"))}; {HolderNote(fadeHolders)}"
            )
        );
        bool inScene = Comfort.ComfortEventsConfig.Cutscene != Comfort.CutsceneView.Screen;
        // In the scene the hold opens within 2.4 s of black (2.4 - MinHold past the hold); on the cinema screen,
        // within 1.8 s of the end screen opening, judged below.
        var fadeFail = FadeJudge.Judge(
            trace,
            triggerAt,
            new FadeLimits
            {
                Expected = fadeExpected,
                CloseWithin = 0.1f,
                MinHold = 0.6f,
                OpenWithin = inScene ? 1.8f : 60f,
                // In the scene the trace runs on through the cutscene, where rig.camera blinks at each camera cut
                // (6.4 s in, 0.7 s long, in the first runs): the run-end fade is judged on its own opening.
                FirstOpen = inScene,
            },
            out var fadeNote
        );
        if (fadeFail != null)
            fadeFails.Insert(0, fadeFail);
        if (fadeExpected && !inScene)
        {
            if (endOpenAt < 0f)
                fadeFails.Add("the end screen never opened while sampling");
            else if (trace.OpenAt >= 0f && trace.OpenAt - endOpenAt > 1.8f)
                fadeFails.Add(
                    F($"opened {trace.OpenAt - endOpenAt:0.00} s after the end screen (limit 1.80)")
                );
        }
        fadeNotes.Insert(
            0,
            F(
                $"run-end fade (FadeOnRunEnd {fadeExpected}, cutscene {Comfort.ComfortEventsConfig.Cutscene}): {fadeNote}, cut {(cutAt < 0f ? "not seen" : trace.BlackAt >= 0f && cutAt >= trace.BlackAt && cutAt <= trace.BlackAt + (inScene ? trace.FirstBlack : trace.LongestBlack) ? "inside the hold" : "outside the hold")}"
            )
        );
        // Noted now and judged at the end, so a fade fault does not cut the credits checks short.
        stepExtras.Add(
            (fadeFails.Count > 0 ? "run-end fade FAIL: " + string.Join("; ", fadeFails) + "; " : "")
                + string.Join("; ", fadeNotes)
        );
        yield return Wait(1f);
        yield return Shot(shots + "-end-screen");
        // Up to three presses: the panel may still be settling into place on the first (ui.world placement).
        string pressed = "nothing";
        for (int attempt = 0; attempt < 3; attempt++)
        {
            yield return LaserPress(end.nextButton);
            pressed = LaserPointer.Over != null ? LaserPointer.Over.name : "nothing";
            yield return WaitFor(
                () => RunFlowRuntime.CreditsWaiting || LoadingScreenHandler.loading,
                6f
            );
            if (RunFlowRuntime.CreditsWaiting || LoadingScreenHandler.loading)
                break;
        }
        if (!RunFlowRuntime.CreditsWaiting && !LoadingScreenHandler.loading)
        {
            Fail(
                $"Next did not close the end screen after 3 laser presses (laser over {pressed} after the last press, "
                    + $"Next active {end.nextButton.gameObject.activeInHierarchy}, interactable {end.nextButton.interactable})"
            );
            yield break;
        }
        // A won run always rolls the credits (MapHandler.cs:638-643); loading straight away means the win did not
        // register, and the TooSoon and skip checks below would never run.
        if (!RunFlowRuntime.CreditsWaiting)
        {
            Fail(
                $"no credits after a forced win (won {c.refs.stats.won}): the end screen loaded the airport"
            );
            yield break;
        }
        yield return Wait(1f);
        Affordance.ResetGate();
        float early = CueMark();
        yield return Press(false);
        yield return ExpectBuzz(false, DenyReason.TooSoon, early);
        if (!stepOk)
            yield break;
        var tooSoon = cueNote;
        float ready = CueMark();
        yield return Until(
            () => RunFlowRuntime.CreditsAge >= CreditsSkip.Delay + 0.3f,
            CreditsSkip.Delay + 5f,
            "credits never became skippable"
        );
        if (!stepOk)
            yield break;
        bool off = VRInput.OffHandLeft;
        yield return ExpectFeel(off, CueFeel.Contact, ready, within: 0f);
        if (!stepOk)
            yield break;
        if (CueLog.Capture.Felt(!off, CueFeel.Contact, ready, out _))
        {
            Fail("the skip-ready tick also reached the main hand: " + cueNote);
            yield break;
        }
        if (CueLog.Capture.LastSound(CueSound.Notice).At < ready)
        {
            Fail("no notice sound as the credits became skippable");
            yield break;
        }
        var credits = $"early press {tooSoon}; skippable {cueNote}";
        yield return Wait(0.6f);
        float pressedAt = Now;
        yield return Press(false);
        // The credits end on their own 80 s in (PeakHandler.cs:230-257), so the airport alone does not prove the
        // skip: a press must start the load CreditsSkipHold after it (PeakHandler.cs:249).
        yield return WaitFor(
            () => LoadingScreenHandler.loading || !RunFlowRuntime.CreditsWaiting,
            GameTiming.Budget(CreditsSkipHold)
        );
        if (!LoadingScreenHandler.loading && RunFlowRuntime.CreditsWaiting)
        {
            Fail(
                F(
                    $"the press did not skip the credits: no load {Now - pressedAt:0.0} s after it (credits age {RunFlowRuntime.CreditsAge:0.0} s)"
                )
            );
            yield break;
        }
        yield return Until(
            () => SceneManager.GetActiveScene().name == "Airport" && !LoadingScreenHandler.loading,
            90f,
            "no return to the airport"
        );
        if (stepOk)
            stepNote = credits;
        if (fadeFails.Count > 0)
            Fail("run-end fade: " + string.Join("; ", fadeFails));
    }

    /// <summary>The scout report's state, for a win that needs an entry (CharacterStats.cs:116-124, :174-197).</summary>
    static string StatsNote(CharacterStats stats) =>
        stats == null
            ? "no stats"
            : F(
                $"{stats.timelineInfo.Count} entries, enabled {stats.enabled}, initialized {stats.IsInitialized}, won {stats.won}, lost {stats.lost}, height {stats.heightInUnits:0} units"
            );

    /// <summary>What <see cref="WatchCinema"/> saw from the win to the airport: whether the cinema screen showed, the
    /// loading room came up, and the screen still showed in it.</summary>
    sealed class CinemaWatch
    {
        public bool Done;
        public bool Shown;
        public bool RoomSeen;
        public bool ShownInRoom;
    }

    /// <summary>Every frame until <see cref="CinemaWatch.Done"/>: no allocation, the readings only.</summary>
    static IEnumerator WatchCinema(CinemaWatch w)
    {
        while (!w.Done)
        {
            bool room = LoadingSpace.RoomUp;
            w.RoomSeen |= room;
            if (RunFlowRuntime.CinemaShowing)
            {
                w.Shown = true;
                w.ShownInRoom |= room;
            }
            yield return null;
        }
    }

    /// <summary>
    /// vr.86c: <see cref="EndScreenStep"/> with <c>ComfortEvents.CutsceneView</c> Screen (put back by the step's restore,
    /// also on a failure), then the cinema screen judged (#400 F52): it must show the win cutscene, and while ui.menu's
    /// loading room is up for the airport load after the credits it must take over no camera, neither the room's
    /// LoadingCamera nor the new scene's (<see cref="CinemaScreen.RoomRedirects"/>); at the airport it is stopped.
    /// </summary>
    IEnumerator CinemaEndScreenStep()
    {
        var stats = Character.localCharacter.refs.stats;
        if (stats.timelineInfo.Count == 0)
        {
            SetupFailed("no scout report entry for the win to close: " + StatsNote(stats));
            yield break;
        }
        if (
            SetForStep("ComfortEvents", "CutsceneView", Comfort.CutsceneView.Screen) == null
            || RunFlowFeature.Settings == null
        )
        {
            SetupFailed("no ComfortEvents.CutsceneView or UI.RunFlow settings");
            yield break;
        }
        if (!RunFlowFeature.Settings.CutsceneScreen.Value)
            SetForStep("UI.RunFlow", "CutsceneScreen", true);
        int redirectsBefore = CinemaScreen.RoomRedirects;
        var watch = new CinemaWatch();
        StartCoroutine(Guard(WatchCinema(watch), Now + 470f, _ => { }));
        try
        {
            yield return EndScreenStep("vr-86c");
        }
        finally
        {
            watch.Done = true;
        }
        int taken = CinemaScreen.RoomRedirects - redirectsBefore;
        string seen = F(
            $"cinema: shown {watch.Shown}, loading room up {watch.RoomSeen}, the cutscene kept on the screen in it {watch.ShownInRoom}, cameras taken over in it {taken}{(taken > 0 ? $" (last {CinemaScreen.RoomCamera})" : "")}, showing at the airport {RunFlowRuntime.CinemaShowing}"
        );
        if (!stepOk)
        {
            failNote += "; " + seen;
            yield break;
        }
        if (!watch.Shown)
            Fail("the cinema screen never showed the win cutscene: " + seen);
        else if (taken > 0)
            Fail("the cinema screen took over a camera while the loading room was up: " + seen);
        else if (RunFlowRuntime.CinemaShowing)
            Fail("the cinema screen still showed at the airport: " + seen);
        else if (!watch.RoomSeen)
            SetupFailed(
                "the loading room never came up for the airport load, so the rescan freeze was not tried: "
                    + seen
            );
        else
            stepNote += "; " + seen;
    }

    /// <summary>A credits key press ends them once it has been held back this long (PeakHandler.cs:249).</summary>
    const float CreditsSkipHold = 0.5f;

    static bool Usable(Button b) => b != null && b.gameObject.activeInHierarchy && b.interactable;

    /// <summary>How far <see cref="WarpBeside"/> steps out per try, and at most, when the eye lands in rock.</summary>
    const float StepOut = 0.25f;
    const float StepOutMax = 1.5f;

    /// <summary>Warps onto the ground <paramref name="distance"/> from <paramref name="target"/> on the side the player
    /// came from (or <paramref name="side"/>), centre over the spot (<see cref="CentreOver"/>, the warp moves the
    /// body's centre, Character.cs:1954-1960), facing it, stepping further out while the eye lands in rock. Sets
    /// <see cref="warpedForProp"/>.</summary>
    IEnumerator WarpBeside(Vector3 target, float distance, Vector3 side = default)
    {
        var c = Character.localCharacter;
        var away = Flat(side == default ? c.Center - target : side);
        // A stand whose ground ray starts inside the prop lands on it with the eye in it: vr.89 stood on the summit
        // statue's base with the eye in its arms (AmuletScoutStatue/Mesh, a rendered Map-layer mesh), and the eye
        // guard held black 5 s (Peak run). Step out until the eye is clear.
        for (float outBy = distance; outBy <= distance + StepOutMax; outBy += StepOut)
        {
            var stand = target + away * outBy;
            // From just above the target, not far above: a ray from high up lands on top of the prop itself.
            float top = target.y + 0.5f;
            if (Terrain(new Vector3(stand.x, top, stand.z), Vector3.down, 8f, out var ground))
                stand = ground.point + Vector3.up * 0.1f;
            warpedForProp = true;
            SandboxActions.Warp(c, CentreOver(c, stand));
            yield return Wait(0.5f);
            yield return WaitFor(() => !c.warping, 3f);
            yield return Wait(1.5f);
            Plugin.Log.LogDebug(
                F(
                    $"[selftest] warp beside {target}: stand {stand}, {outBy:0.00} m out, body settled {FlatDistance(c.Center, stand):0.00} m away"
                )
            );
            var head = VRRig.Instance != null ? VRRig.Instance.Head : null;
            if (!VRSession.Active || head == null || !Rig.RigDriver.EyeInside(head.position))
                break;
            Note(F($"stand {outBy:0.00} m from {target} put the eye in rock; stepping out"));
        }
        var rig = VRRig.Instance;
        rig.RotateYaw(
            Vector3.SignedAngle(Flat(rig.Head.forward), Flat(target - c.Center), Vector3.up)
        );
        yield return Wait(0.6f);
    }

    /// <summary>One trigger click of the scripted hand.</summary>
    IEnumerator Press(bool left)
    {
        Script(left).Trigger = 1f;
        yield return Wait(0.15f);
        Script(left).Trigger = 0f;
        yield return Wait(0.1f);
    }

    /// <summary>Both aim rays on <paramref name="control"/> and a trigger pull on each (LastUsed pointer mode keeps
    /// whichever is active), as vr.19 does on the pause menu.</summary>
    IEnumerator LaserPress(Selectable control)
    {
        var rig = VRRig.Instance;
        var rect = (RectTransform)control.transform;
        // Re-aim until a ray hovers the button: a panel still moving after the first aim left all three of vr.86's
        // presses 2-3 cm off Next on its backdrop in one full run.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var target = rect.TransformPoint(rect.rect.center);
            HeadFrame(out var head, out var forward, out var right);
            for (int i = 0; i < 2; i++)
            {
                bool left = i == 0;
                var p =
                    head + (left ? -right : right) * 0.15f + Vector3.down * 0.2f + forward * 0.2f;
                var dir = rig.Origin.InverseTransformDirection(
                    target - rig.Origin.TransformPoint(p)
                );
                Script(left).Position = p;
                Script(left).Rotation = HandLook(dir, Vector3.up);
            }
            yield return Wait(0.3f);
            var over = UI.World.LaserPointer.Over;
            if (over != null && over.transform.IsChildOf(control.transform))
                break;
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] laser aim on '{control.name}' hovers '{(over != null ? over.name : "nothing")}' (target {target}, attempt {attempt + 1})"
                )
            );
        }
        Script(true).Trigger = Script(false).Trigger = 1f;
        yield return Wait(0.15f);
        Script(true).Trigger = Script(false).Trigger = 0f;
    }

    /// <summary>
    /// mp.scene-button (body only; the yield goes in SelfTestRunner.MpTest.cs): a scene button (TriggerOnInteract)
    /// whose PhotonView the host owns, gripped by this non-host client, does nothing in vanilla
    /// (TriggerEvent.cs:46-53) and gets the Blocked buzz (no ring, no tint).
    /// </summary>
    IEnumerator MpSceneButton()
    {
        var c = Character.localCharacter;
        var button = Nearest<TriggerOnInteract>(
            c.Center,
            b =>
                b.triggerEvent != null
                && b.triggerEvent.GetComponentInParent<Photon.Pun.PhotonView>() is { IsMine: false }
        );
        if (button == null)
        {
            stepSkip = "no host-owned scene button loaded";
            yield break;
        }
        yield return WalkTo(() => button.transform.position, 1f, false);
        bool left = !VRInput.LeftHanded;
        var at = button.Center();
        yield return MoveTo(left, () => at, 0.5f);
        Affordance.ResetGate();
        float mark = CueMark();
        yield return GripTo(left, 1f, 0.1f);
        yield return ExpectBuzz(left, DenyReason.Blocked, mark, 2f);
        yield return GripTo(left, 0f, 0.1f);
        if (stepOk)
            stepNote = $"{button.name}: {cueNote}";
    }
}
