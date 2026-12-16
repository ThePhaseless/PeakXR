using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>vr.596: the main grip the player chooses (Core <see cref="GripAlong"/>), in each hand: a skewer choked up
/// where the hand closed, and a stick kept where the new hand took it at a hand change.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Most the join's second grip may sit off <c>ItemHoldInfo.SecondSpotHold</c> fed the join's own hand
    /// bone, metres: one rule (SecondSpotHold) places both the ring and the join.</summary>
    const float JoinSpotSlack = 0.01f;

    /// <summary>Most the ring may sit off where the hand joined, metres: the ring reads the controller, the join the
    /// hand bone, which differ by the wrist offset along the line.</summary>
    const float RingJoinSlack = 0.10f;

    /// <summary>How far the wire choice may be off the one the test measured, centimetres (rounding).</summary>
    const int ChoiceSlackCm = 1;

    /// <summary>The skewer also grabbed with the hand swaying (<see cref="ChokeUpPass"/>, moving).</summary>
    const string MovingChokeItem = "Glizzy_CattailVariant";

    /// <summary>Half the moving grab's sway along the stick, metres, and its angular rate: a 0.12 m sway peaking at
    /// 0.5 m/s.</summary>
    const float SwayAmplitude = 0.06f;
    const float SwayRate = 0.5f / SwayAmplitude;

    /// <summary>While true, <see cref="Sway"/> keeps the hand moving.</summary>
    bool swaying;

    /// <summary>The swaying hand bone each frame, in the grabbed item's frame.</summary>
    readonly List<(int Frame, Vector3 Bone)> swayBones = new();

    /// <summary>
    /// vr.596, with <c>UI.ActionHints</c> on (put back after) and no use reaching the game
    /// (<see cref="SelfTestInputPatch.BlockUse"/>). In the right hand, then the left:
    /// <list type="bullet">
    /// <item>each <see cref="GripAlong"/> skewer (<c>AtPickup</c>), held still in the air, grabbed with the controller on
    /// the main fist's point 60% of the way along its main line toward its farther end: within 3 s
    /// <see cref="LocalHold.GripChoice"/> is the centimetres the test measured from that bone on the held fit (±1), and the held hand passes <see cref="GripChoiceHold"/>;</item>
    /// <item><see cref="MovingChokeItem"/> grabbed the same way with the hand swaying along the stick through the grab
    /// and until the line lands: the choice is the bone where the grip took it (the frame
    /// <see cref="PhysicalInteraction.GrabFrame"/>, ±1 frame, ±1 cm), and the hand passes
    /// <see cref="GripChoiceHold"/>. Both kinds note the frames and seconds the choice took after the press, each with
    /// the fits forgotten first so the main line is walked after the pickup (ItemHoldInfo.MainWalk);</item>
    /// <item>each of the eight items given and held naturally, the free hand closing at the middle of its second-grip
    /// line and the main hand opening (the hand change, HoldHands): the choice is the joined grip's centimetres from
    /// the new hand's default (±1), and the new hand passes <see cref="GripChoiceHold"/>. The old hand then comes back
    /// to its own default grip: the ring is drawn there, closing on the ring joins, the join's grip equals
    /// <c>ItemHoldInfo.SecondSpotHold</c> fed the join's own hand bone within <see cref="JoinSpotSlack"/>, and the ring
    /// lay within <see cref="RingJoinSlack"/> of it.</item>
    /// </list>
    /// An item that takes no second hand (rightHandOnly) has no hand change: noted. Shot per item, hand and phase.
    /// </summary>
    IEnumerator GripChoiceStep()
    {
        var hints = AffordanceFeature.ActionHints;
        bool ring = Affordance.Enabled && hints != null;
        if (ring)
        {
            bool wasHints = hints.Value;
            OnRestore(() => hints.Value = wasHints);
            hints.Value = true;
        }
        OnRestore(() => swaying = false);
        bool wasBlock = SelfTestInputPatch.BlockUse;
        OnRestore(() => SelfTestInputPatch.BlockUse = wasBlock);
        SelfTestInputPatch.BlockUse = true;
        // With the parasol runner on, a grounded free hand on a held parasol is the runner's grip, never a join
        // (PhysicalInteraction.BothHandsInGame): off for the step, so the parasols' hand change can run.
        if (Plugin.Settings.TryGetEntry<bool>("Interaction", "ParasolRunner", out var runner))
        {
            bool wasRunner = runner.Value;
            OnRestore(() => runner.Value = wasRunner);
            runner.Value = false;
        }
        var all = new List<Item>(SandboxActions.Items);
        var notes = new List<string>();
        var failures = new List<string>();
        // Each pass's dropped copy is removed after it, so nothing but the next item sits at the hand spot.
        SnapshotItems();
        foreach (var itemName in GripAlong.Items)
        {
            // Exact: a missing Glizzy must not resolve to Glizzy_CattailVariant.
            var pick = FindItem(all, itemName);
            if (pick == null || !string.Equals(pick.name, itemName, StringComparison.Ordinal))
            {
                failures.Add(itemName + " not in the database");
                continue;
            }
            GripAlong.TryGet(itemName, out var line);
            for (int h = 0; h < 2; h++)
            {
                bool left = h == 1;
                if (line.AtPickup)
                {
                    yield return ChokeUpPass(pick, left, false, notes, failures);
                    SweepNewItems();
                    if (stepOk && itemName == MovingChokeItem)
                    {
                        yield return ChokeUpPass(pick, left, true, notes, failures);
                        SweepNewItems();
                    }
                    if (!stepOk)
                    {
                        AbortNote(failures);
                        yield break;
                    }
                }
                yield return GiveAndHold(pick);
                if (!stepOk)
                {
                    AbortNote(failures);
                    yield break;
                }
                LocalHold.ItemInLeftHand = left;
                LocalHold.TwoHand = false;
                yield return Wait(0.8f);
                yield return HandChangePass(itemName, left, ring, notes, failures);
                yield return ReleaseHeld();
                SweepNewItems();
                yield return GripTo(false, 0f, 0.05f);
                yield return GripTo(true, 0f, 0.05f);
            }
        }
        if (!ring)
            notes.Add("ui.affordance not installed: the ring not judged");
        if (failures.Count > 0)
            Fail(string.Join("; ", failures) + "; all: " + string.Join("; ", notes));
        else
            stepNote = string.Join("; ", notes);
    }

    /// <summary>The note for a hand whose main line is shorter than <see cref="TwoHandPose.LineMinLength"/>.</summary>
    static string NoMainLine(string item, bool left, float lo, float hi) =>
        F(
            $"{item}: no main line for the {(left ? "left" : "right")} hand ({lo:0.000} to {hi:0.000} m; a run under {TwoHandPose.LineMinLength:0.00} m is logged on its [avatar] main line)"
        );

    /// <summary>A skewer held still before the <paramref name="left"/> hand, grabbed choked up, the hand still or
    /// <paramref name="moving"/> along the stick.</summary>
    IEnumerator ChokeUpPass(
        Item prefab,
        bool left,
        bool moving,
        List<string> notes,
        List<string> failures
    )
    {
        string item =
            prefab.name + (left ? " left" : " right") + (moving ? " moving choke-up" : " choke-up");
        var world = SpawnTestItem(prefab.name, HandSpot(left));
        if (world == null)
            yield break;
        var info = new ItemHoldInfo();
        // The fit is in at once and its main line some frames later (ItemHoldInfo.MainWalk, about 1 ms a frame).
        yield return WaitFor(() => info.Bind(world) && info.FitReady && !info.MainLinePending, 3f);
        if (
            !info.MainLine(left, out var u, out float lo, out float hi)
            || hi - lo < TwoHandPose.LineMinLength
        )
        {
            // A measured line too short for this hand is the walk's answer, not a broken step (#221).
            if (info.FitReady && !info.MainLinePending)
                notes.Add(NoMainLine(item, left, lo, hi));
            else
                failures.Add(
                    item
                        + (
                            info.MainLinePending
                                ? ": main line still walking after 3 s"
                                : ": no main line on the item at rest"
                        )
                );
            Discard(world);
            yield break;
        }
        // 60% toward the end of the line nearer the eyes that leaves room: the far end of a long line can sit past the
        // arm's reach, where nothing glows (the Cattail's left line, 0.30 m out, left the arm 0.08 m short).
        var grip0 = info.HoldLocal(info.GripLocal, left, primaryGrip: true);
        var eyes = world.transform.InverseTransformPoint(VRRig.Instance.Head.position);
        float nearHi = (grip0 + hi * u - eyes).sqrMagnitude;
        float nearLo = (grip0 + lo * u - eyes).sqrMagnitude;
        float a =
            Mathf.Abs(hi) >= 0.05f && Mathf.Abs(lo) >= 0.05f
                ? 0.6f * (nearHi <= nearLo ? hi : lo)
                : 0.6f * (Mathf.Abs(hi) >= Mathf.Abs(lo) ? hi : lo);
        if (Mathf.Abs(a) < 0.03f)
        {
            failures.Add(
                F($"{item}: main line {lo:0.000} to {hi:0.000} m leaves no room to choke up")
            );
            Discard(world);
            yield break;
        }
        // The controller, not the bone, goes to the fist's point on the line: a bone on the line with the hand's turn
        // kept left the Cattail's left controller at the edge of the pickup's candidate sphere (no glow).
        if (!info.MainFist(left, out var fist0))
        {
            failures.Add(item + ": no main fist on the item at rest");
            Discard(world);
            yield break;
        }
        var target = world.transform.TransformPoint(fist0 + a * u);
        // The game destroys the ground instance when the pickup lands, which can be inside the grip's ramp: the item's
        // frame is read now (it is kinematic, so it stays put until then).
        var toItem = world.transform.worldToLocalMatrix;
        // The line is walked again after the pickup, as on a first pickup in play.
        ItemHoldInfo.ForgetFits();
        swayBones.Clear();
        int grabbed = PhysicalInteraction.GrabFrame;
        Coroutine sway = null;
        if (moving)
        {
            swaying = true;
            sway = StartCoroutine(
                Sway(
                    left,
                    target,
                    world.transform.TransformDirection(u).normalized,
                    toItem,
                    Now + CloseApproach + 0.05f
                )
            );
        }
        yield return CloseBoneOn(left, world, target, aimController: true);
        if (!stepOk || closeMiss != null)
        {
            StopSway(sway);
            if (closeMiss != null)
                failures.Add($"{item}: {closeMiss}");
            Discard(world);
            yield return GripTo(left, 0f, 0.05f);
            yield break;
        }
        // The bone where the grip closed, in the item's frame (read before the pickup lands): what the choice follows.
        var bone = toItem.MultiplyPoint3x4(BoneNow(left));
        float press = Now;
        int pressFrame = Time.frameCount;
        yield return WaitFor(() => Holding(prefab) && LocalHold.ItemInLeftHand == left, 1.5f);
        if (!Holding(prefab) || LocalHold.ItemInLeftHand != left)
        {
            StopSway(sway);
            failures.Add(
                item + ": not in that hand after the grab; " + PhysicalInteraction.LastGripNote
            );
            yield return ReleaseHeld();
            Discard(world);
            yield return GripTo(left, 0f, 0.05f);
            yield break;
        }
        // Landed: the walk is done and the choice is in (ItemHoldInfo.MainWalk, PhysicalInteraction.ApplyGrabChoice).
        var held = new ItemHoldInfo();
        yield return WaitFor(
            () =>
                LocalHold.GripChoice != 0
                && held.Bind(HeldItem())
                && held.FitReady
                && !held.MainLinePending,
            3f - (Now - press)
        );
        float landed = Now - press;
        int frames = Time.frameCount - pressFrame;
        StopSway(sway);
        // Measured on the held fit: held, the item is drawn smaller (its shift and forearm range are that size's own),
        // so the default grip and line are the held ones.
        if (!held.MainLine(left, out var uH, out float loH, out float hiH))
        {
            failures.Add(F($"{item}: no main line once held ({landed:0.00} s after the press)"));
            yield return ReleaseHeld();
            yield return GripTo(left, 0f, 0.05f);
            FreeTurn(left);
            yield break;
        }
        var gripH = held.HoldLocal(held.GripLocal, left, primaryGrip: true);
        sbyte expected = GripAlong.ToWire(GripAlong.Along(bone.N(), gripH.N(), uH.N(), loH, hiH));
        int lowest = expected,
            highest = expected;
        if (moving)
        {
            // The bone of the frame the grab took its point, a frame either side for the order of updates.
            lowest = sbyte.MaxValue;
            highest = sbyte.MinValue;
            foreach (var (frame, b) in swayBones)
            {
                if (
                    PhysicalInteraction.GrabFrame == grabbed
                    || Mathf.Abs(frame - PhysicalInteraction.GrabFrame) > 1
                )
                    continue;
                int c = GripAlong.ToWire(GripAlong.Along(b.N(), gripH.N(), uH.N(), loH, hiH));
                lowest = Mathf.Min(lowest, c);
                highest = Mathf.Max(highest, c);
            }
        }
        var line = F(
            $"{item}: aimed {a:0.000} m along, closed {GripAlong.FromWire(expected):0.00} m, choice {LocalHold.GripChoice} cm {landed:0.00} s, {frames} frames after the press"
        );
        if (moving && lowest > highest)
            failures.Add("no swaying bone read at the grab's frame: " + line);
        else if (!moving && expected == 0)
            failures.Add("hand not posed off the default grip: " + line);
        else if (
            LocalHold.GripChoice == 0
            || LocalHold.GripChoice < lowest - ChoiceSlackCm
            || LocalHold.GripChoice > highest + ChoiceSlackCm
        )
            failures.Add(
                moving
                    ? F($"{line}, expected {lowest} to {highest} cm (the grab's frame ±1)")
                    : F($"{line}, expected {expected} cm")
            );
        yield return GripChoiceHold(item, left, failures, s => line += s);
        yield return ShotAt(
            $"vr-596-{SweepFileName(prefab.name)}-{(left ? "L" : "R")}-{(moving ? "choke-moving" : "choke")}",
            HeldItem() != null ? HeldItem().Center() : target
        );
        Plugin.Log.LogInfo("[selftest] vr.596 " + line);
        notes.Add(line);
        yield return ReleaseHeld();
        yield return GripTo(left, 0f, 0.05f);
        FreeTurn(left);
        yield return Wait(0.4f);
    }

    /// <summary>The item in the <paramref name="left"/> hand handed to the other at the middle of its second-grip line,
    /// then joined again by the hand that let go.</summary>
    IEnumerator HandChangePass(
        string name,
        bool left,
        bool ring,
        List<string> notes,
        List<string> failures
    )
    {
        bool to = !left;
        var c = Character.localCharacter;
        var driver = AvatarPoseDriver.Of(c);
        var held = HeldItem();
        var info = new ItemHoldInfo();
        string item = name + (left ? " left" : " right") + " hand change";
        if (held == null || driver == null || !info.Bind(held))
        {
            failures.Add(item + ": not in hand");
            yield break;
        }
        var rest = Script(to).Position;
        yield return GripTo(to, 0f, 0.05f);
        yield return GripTo(left, 1f, 0.1f);
        yield return HoldNaturally(left);
        yield return WaitFor(() => info.FitReady && !info.MainLinePending, 3f);
        if (!info.MainLine(to, out var u, out float lo, out float hi))
        {
            if (info.FitReady && !info.MainLinePending)
                notes.Add(NoMainLine(item, to, lo, hi));
            else
                failures.Add(
                    item
                        + (
                            info.MainLinePending
                                ? ": main line still walking after 3 s"
                                : ": no main line"
                        )
                );
            yield break;
        }
        // The middle of the line the free hand takes; an item without one, half way out along the main line.
        var p = info.SecondLineHold(left, out var la, out var lb)
            ? (la + lb) * 0.5f
            : info.HoldLocal(info.GripLocal, left, primaryGrip: true)
                + 0.5f * (Mathf.Abs(hi) >= Mathf.Abs(lo) ? hi : lo) * u;
        Vector3 At(Vector3 local) =>
            HeldItemScale.ToVisual(held, held.transform.TransformPoint(local));
        LookAtPoint(At(p));
        yield return CloseBoneOn(to, null, At(p));
        yield return WaitFor(() => LocalHold.TwoHand, 2f);
        if (!LocalHold.TwoHand)
        {
            if (!ItemHoldTable.AcceptsSecondHand(info.Profile.Handedness, !held.rightHandOnly))
                notes.Add(item + ": takes no second hand (rightHandOnly), no hand change");
            else
                failures.Add(item + ": the free hand closing at the line's middle did not join");
            yield return GripTo(to, 0f, 0.05f);
            FreeTurn(to);
            yield break;
        }
        yield return Wait(0.3f);
        // The grip the new main hand keeps, read while still joined, as the hand change reads it.
        bool hadGrip = driver.SecondGripItemLocal(out var kept, out _);
        sbyte expected = hadGrip
            ? GripAlong.ToWire(
                GripAlong.Along(
                    kept.N(),
                    info.HoldLocal(info.GripLocal, to, primaryGrip: true).N(),
                    u.N(),
                    lo,
                    hi
                )
            )
            : (sbyte)0;
        yield return GripTo(left, 0f, 0.2f);
        yield return WaitFor(() => LocalHold.ItemInLeftHand == to, 1f);
        var line = F(
            $"{item}: closed {Vector3.Dot(p - info.HoldLocal(info.GripLocal, to, primaryGrip: true), u):0.000} m along, joined grip {(hadGrip ? "read" : "missing")}, choice {LocalHold.GripChoice} cm (expected {expected})"
        );
        if (LocalHold.ItemInLeftHand != to || !ReferenceEquals(HeldItem(), held))
        {
            failures.Add(item + ": the main hand opening did not hand the item over: " + line);
            FreeTurn(to);
            yield break;
        }
        FreeTurn(to);
        if (!hadGrip)
            failures.Add(
                item + ": no joined grip to keep (AvatarPoseDriver.SecondGripItemLocal): " + line
            );
        else if (Mathf.Abs(LocalHold.GripChoice - expected) > ChoiceSlackCm)
            failures.Add(line);
        else if (expected == 0)
            line += " (the middle lies on the new hand's default grip)";
        yield return GripChoiceHold(item, to, failures, s => line += s);
        yield return ShotAt(
            $"vr-596-{SweepFileName(name)}-{(left ? "L" : "R")}-changed",
            At(info.HoldPivot(to))
        );

        // The hand that let go comes back to its own default grip, open: the ring, then the join.
        var back = info.HoldLocal(info.GripLocal, left, primaryGrip: true);
        HoldTurn(left, Script(left).Rotation);
        yield return MoveTo(left, () => ControllerFor(left, At(back)), 0.4f);
        yield return Wait(0.5f);
        Vector3? ringLocal = null;
        if (ring)
        {
            if (AffordanceRuntime.GripRingDrawn(left, out var centre, out _))
            {
                ringLocal = held.transform.InverseTransformPoint(
                    HeldItemScale.FromVisual(held, centre)
                );
                yield return MoveTo(left, () => At(ringLocal.Value), 0.2f);
            }
            else
                failures.Add(item + ": no ring with the hand that let go back at its grip");
        }
        yield return GripTo(left, 1f, 0.1f);
        yield return WaitFor(() => LocalHold.TwoHand, 2f);
        // TwoHand flips in Update; the driver joins in a later FixedUpdate (CharacterItems.HoldItem), as at the first
        // join: read in the same frame it was always unjoined.
        yield return Wait(0.3f);
        if (!LocalHold.TwoHand || !driver.SecondGripItemLocal(out var grip, out var query))
            failures.Add(
                $"{item}: the hand that let go did not join again (TwoHand {LocalHold.TwoHand}, driver joined {driver.SecondGripItemLocal(out _, out _)}; {PhysicalInteraction.LastGripNote})"
            );
        else
        {
            info.SecondSpotHold(to, query, out var spot);
            float off = Vector3.Distance(spot, grip);
            line += F($"; rejoined, spot rule {off:0.000} m off the join");
            if (off > JoinSpotSlack)
                failures.Add(
                    F($"{item}: join {off:0.000} m off SecondSpotHold fed its own hand bone")
                );
            if (ringLocal.HasValue)
            {
                float ringOff = Vector3.Distance(At(ringLocal.Value), At(grip));
                line += F($", ring {ringOff:0.000} m off it");
                if (ringOff > RingJoinSlack)
                    failures.Add(F($"{item}: ring {ringOff:0.000} m off where the hand joined"));
            }
            yield return ShotAt(
                $"vr-596-{SweepFileName(name)}-{(left ? "L" : "R")}-rejoined",
                At(grip)
            );
        }
        // A parasol's free hand takes the shaft on either side of the main hand (GripAlong SecondAbove): a hand
        // 0.25 m along the shaft each way closes on its own side of the main fist where that side has room on the
        // second hand's stick (ItemHoldInfo.StickRoom), else on the other side. Checked at the chosen grip and at the
        // default, where the handle below has room.
        if (GripAlong.TryGet(name, out var along) && along.SecondAbove)
        {
            sbyte chosen = LocalHold.GripChoice;
            Sides(F($"at {chosen} cm"), false);
            info.SetPoseChoice(0);
            Sides("at the default grip", true);
        }
        yield return GripTo(left, 0f, 0.05f);
        FreeTurn(left);
        yield return MoveTrack(left, rest, 0.3f);
        yield return WaitFor(() => !LocalHold.TwoHand, 1f);
        Plugin.Log.LogInfo("[selftest] vr.596 " + line);
        notes.Add(line);

        // Where a hand 0.25 m up and down the shaft from the main fist closes, metres along u from that fist, against
        // the side the stick has room on.
        void Sides(string at, bool bothRooms)
        {
            var pivot = info.HoldPivot(to);
            info.SecondSpotHold(to, pivot + 0.25f * u, out var up);
            info.SecondSpotHold(to, pivot - 0.25f * u, out var down);
            float ta = Vector3.Dot(up - pivot, u);
            float tb = Vector3.Dot(down - pivot, u);
            if (!info.StickRoom(to, out bool roomBelow, out bool roomAbove))
            {
                failures.Add($"{item}: no second-hand stick on the shaft {at}");
                return;
            }
            line += F(
                $"; shaft spots {at} {ta:0.000} / {tb:0.000} m along from the main fist (room below {roomBelow}, above {roomAbove})"
            );
            // At the default grip the handle below and the shaft above both have room: a walk that lost one fails.
            if (bothRooms && !(roomBelow && roomAbove))
                failures.Add(
                    F(
                        $"{item}: {at} the second hand's stick has no room {(roomBelow ? "above" : "below")} the main hand"
                    )
                );
            // Each hand on its own side when that side has room, else on the other; with none either way the
            // walked line's point stands and nothing is asserted.
            bool upOk = roomAbove ? ta > 0f : !roomBelow || ta < 0f;
            bool downOk = roomBelow ? tb < 0f : !roomAbove || tb > 0f;
            if (!(upOk && downOk))
                failures.Add(
                    F(
                        $"{item}: {at} the free hand takes the wrong side of the main hand (spots {ta:0.000} / {tb:0.000} m along, room below {roomBelow}, above {roomAbove})"
                    )
                );
        }
    }

    /// <summary>
    /// The held item in the <paramref name="left"/> hand on its chosen grip, judged as vr.504 judges a hold: held all
    /// through 1.5 s (not thrown off); past a 0.5 s settle the ragdoll hand within <see cref="HoldSweep.MaxHandLag"/>
    /// of its controller (while the driver's weld holds it); within 2 s the drawn hand bone within
    /// <see cref="HoldSweep.MaxHandOff"/> of <c>ItemHoldInfo.HoldPivot</c>; and the fist on the item (vr.504's gap
    /// clause).
    /// </summary>
    static IEnumerator GripChoiceHold(
        string item,
        bool left,
        List<string> failures,
        Action<string> note
    )
    {
        var c = Character.localCharacter;
        var driver = AvatarPoseDriver.Of(c);
        var held = HeldItem();
        var info = new ItemHoldInfo();
        if (held == null || driver == null || !info.Bind(held))
        {
            failures.Add(item + ": not in hand to judge");
            yield break;
        }
        bool kept = true;
        float lag = 0f;
        for (float start = Now; Now - start < 1.5f; )
        {
            kept &= ReferenceEquals(HeldItem(), held) && LocalHold.ItemInLeftHand == left;
            if (Now - start > 0.5f && driver.HeldTarget(out _, out _))
                lag = Mathf.Max(lag, driver.HeldHandLag);
            yield return null;
        }
        if (!kept || held == null)
        {
            failures.Add(item + ": left the hand on its chosen grip");
            yield break;
        }
        float Off() =>
            Vector3.Distance(
                DrawnHandBone(c, left),
                held.transform.TransformPoint(info.HoldPivot(left))
            );
        yield return WaitFor(() => Off() <= HoldSweep.MaxHandOff, 2f);
        float off = Off();
        var read = SweepRead(c, driver, held, info, left, 0f, 0, 0, 0, null, out _, out _).R;
        // Like for like on a named line: the game's own fist slid along it by the choice, on the same surface.
        // vr.504's baseline (the game's fist at its own grip) holds along a stick only on a convex hull; on the drawn
        // cattail a twig sits beside the default grip (0.052 m there, 0.067-0.082 along the bare stick, #261). The
        // line is pinned by GripAlongTests.TryGet_NamedLines_AreTheDrawnStick, so this catches a lifted or turned hand.
        float gameGap = ChosenGameGap(held, info, driver.HandRigOf(false));
        if (float.IsNaN(gameGap))
            gameGap = read.GameGap;
        float limit = ArmPoseJudge.ItemGapLimit(
            (float.IsNaN(gameGap) ? 0f : gameGap) + HoldSweep.GapSlack
        );
        note(
            F(
                $"; hand {off:0.000} m off the chosen grip, lag {lag:0.000} m, fist gap {read.Gap:0.000} m (game's fist there {gameGap:0.000})"
            )
        );
        if (off > HoldSweep.MaxHandOff)
            failures.Add(
                F($"{item}: hand {off:0.000} m off its chosen grip > {HoldSweep.MaxHandOff:0.00}")
            );
        if (lag > HoldSweep.MaxHandLag)
            failures.Add(
                F(
                    $"{item}: ragdoll hand {lag:0.000} m off its controller > {HoldSweep.MaxHandLag:0.00}"
                )
            );
        if (!(read.Gap <= limit))
            failures.Add(F($"{item}: the fist {read.Gap:0.000} m off the item > {limit:0.000}"));
    }

    /// <summary>The game's own right fist (<c>Hand_R</c> on the hand bone) slid by the chosen grip's offset along the
    /// named line, off the drawn surface as drawn about the slid grip: the gap the choice keeps if the hand stays on
    /// its line. NaN on a book (its choice is the tray, not a slide), a walked line, without a choice, <c>Hand_R</c> or
    /// a rig.</summary>
    static float ChosenGameGap(Item item, ItemHoldInfo info, HandRig rightRig)
    {
        // A walked line has no pinned direction: its fist keeps vr.504's baseline, so a walk off the item still fails.
        if (
            info.IsBook
            || info.Choice == 0
            || info.GripRight == null
            || rightRig == null
            || !(GripAlong.TryGet(item.name, out var line) && line.Named)
        )
            return float.NaN;
        var t = item.transform;
        float s = HeldItemScale.Factor(item);
        var slide = info.HoldPivot(false) - info.GripLocal;
        var pivot = info.GripRight.localPosition + slide;
        var fist = FistOnGrip(t, info.GripRight, rightRig) + slide;
        return info.SurfaceGapWorld(t.TransformPoint(pivot + (fist - pivot) / s), out _, out _) * s;
    }

    /// <summary>A step cut short by a harness failure keeps the pass failures recorded before it in its note.</summary>
    void AbortNote(List<string> failures)
    {
        if (failures.Count > 0)
            failNote += "; before it: " + string.Join("; ", failures);
    }

    /// <summary>Why the last <see cref="CloseBoneOn"/> with an item did not close on it (it never glowed), or null.</summary>
    string closeMiss;

    /// <summary>A held-still test item a pass did not take: removed, so the next one spawned at the same hand spot
    /// glows alone (vr.596's Cattail glowed a leftover Glizzy).</summary>
    static void Discard(Item world)
    {
        if (world != null && world.itemState == ItemState.Ground)
            DespawnOne(world.gameObject);
    }

    /// <summary>Sways the <paramref name="left"/> controller along <paramref name="dir"/> about
    /// <paramref name="centre"/> (world) from <paramref name="begin"/> (once the close's approach has ended) while
    /// <see cref="swaying"/>, and keeps each frame's bone in the item frame <paramref name="toItem"/>.</summary>
    IEnumerator Sway(bool left, Vector3 centre, Vector3 dir, Matrix4x4 toItem, float begin)
    {
        while (swaying)
        {
            swayBones.Add((Time.frameCount, toItem.MultiplyPoint3x4(BoneNow(left))));
            if (Now >= begin)
            {
                var at = centre + dir * (SwayAmplitude * Mathf.Sin((Now - begin) * SwayRate));
                SetHand(left, VRRig.Instance.Origin.InverseTransformPoint(at));
            }
            yield return null;
        }
    }

    void StopSway(Coroutine sway)
    {
        swaying = false;
        if (sway != null)
            StopCoroutine(sway);
    }

    /// <summary>Seconds <see cref="CloseBoneOn"/> takes to bring the hand onto its point.</summary>
    const float CloseApproach = 0.4f;

    /// <summary>The <paramref name="left"/> hand, turned as it is, moved so its hand bone lands on
    /// <paramref name="bone"/>, then closed: with <paramref name="world"/> (an item at rest) once that item glows under
    /// it, a pickup; without, on the held item. When the item never glows it stays open and sets
    /// <see cref="closeMiss"/>. With <paramref name="aimController"/> the controller goes to the point instead.</summary>
    IEnumerator CloseBoneOn(bool left, Item world, Vector3 bone, bool aimController = false) =>
        CloseBoneOnCore(left, world, () => bone, aimController, follow: false);

    /// <summary><see cref="CloseBoneOn(bool, Item, Vector3, bool)"/> onto a point re-read every frame, through the
    /// press: a held item's point moves while the head turns to it and the body follows.</summary>
    IEnumerator CloseBoneOn(
        bool left,
        Item world,
        Func<Vector3> bone,
        bool aimController = false
    ) => CloseBoneOnCore(left, world, bone, aimController, follow: true);

    /// <summary>Both <see cref="CloseBoneOn(bool, Item, Vector3, bool)"/>s: with <paramref name="follow"/> the hand
    /// stays on the point through the close; without, the close leaves the hand alone (GripTo), so a coroutine that
    /// moves it (vr.596's sway) keeps it through the press.</summary>
    IEnumerator CloseBoneOnCore(
        bool left,
        Item world,
        Func<Vector3> bone,
        bool aimController,
        bool follow
    )
    {
        HoldTurn(left, Script(left).Rotation);
        LookAtPoint(bone());
        Vector3 Goal() => aimController ? bone() : ControllerFor(left, bone());
        yield return MoveTo(left, Goal, CloseApproach);
        closeMiss = null;
        if (world != null)
        {
            yield return WaitFor(
                () => ReferenceEquals(PhysicalInteraction.GripPreview(left), world),
                0.5f
            );
            if (!ReferenceEquals(PhysicalInteraction.GripPreview(left), world))
            {
                // The pass's failure: the step goes on to the other items and hands.
                var eye = VRRig.Instance.Head.position;
                closeMiss = F(
                    $"never glowed under the {(left ? "left" : "right")} hand, its bone {Vector3.Distance(BoneNow(left), bone()):0.000} m from the aim ({Vector3.Distance(eye, bone()):0.00} m from the eyes): glow on {Label(PhysicalInteraction.GripPreview(left))}; {PhysicalInteraction.PreviewNote(left)}"
                );
                yield break;
            }
        }
        if (!follow)
        {
            yield return GripTo(left, 1f, 0.1f);
            yield break;
        }
        // Closed as GripTo(left, 1f, 0.1f) does, still on the point.
        var rig = VRRig.Instance;
        float from = Script(left).Grip;
        for (float start = Now; ; )
        {
            float t = Mathf.Clamp01((Now - start) / 0.1f);
            Script(left).Grip = Mathf.Lerp(from, 1f, t);
            SetHand(left, rig.Origin.InverseTransformPoint(Goal()));
            if (t >= 1f)
                yield break;
            yield return null;
        }
    }

    /// <summary>Where the <paramref name="left"/> controller goes for its hand bone to sit on <paramref name="bone"/>,
    /// at its present turn.</summary>
    static Vector3 ControllerFor(bool left, Vector3 bone) =>
        bone - (BoneNow(left) - VRRig.Instance.Hand(left).position);

    /// <summary>The <paramref name="left"/> hand bone where its controller puts it now (HandRig.BoneFromController),
    /// as PhysicalInteraction reads a grab.</summary>
    static Vector3 BoneNow(bool left)
    {
        var t = VRRig.Instance.Hand(left);
        var rig = HandRig.Built(left);
        if (rig == null)
            return t.position;
        rig.BoneFromController(t.position, t.rotation, out var bone, out _);
        return bone;
    }
}
