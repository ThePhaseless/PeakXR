using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Interact.Physical;
using PeakXR.Rig;
using PeakXR.UI.Affordances;
using PeakXR.UI.Passport;
using PeakXR.VR;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>vr.598: the book grips (Core <see cref="BookGrip"/>, #221, #185): the Book of Bones and the Guidebook held
/// by their outer edges or on the tray, in each hand, live while the book opens. Every distance is measured from the
/// hand bone, against the point the hold puts that bone (<c>ItemHoldInfo.BookPoint</c>: the edge or tray plus the
/// seated fist; for the hand holding the book alone the driver's own grip, <see cref="HeldGripPoint"/>, which the front
/// turn about the fist moves off <c>HoldPivot</c>, with the drawn fist judged on the seat the hold gives it), never
/// against the bare edge, which the bone sits 0.08 m outside of (<see cref="BookGrip.EdgeInset"/>).</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Most a hand bone may sit off its live book point, metres.</summary>
    const float BookOnPoint = 0.03f;

    /// <summary>Most the hand bone may sit off the outer-edge hand point of a book or canvas posed at the hand
    /// (HandBook), metres.</summary>
    const float BookOnOpenEdge = 0.05f;

    /// <summary>Most the open Guidebook may sit off its pose after vr.587's move, and its travel off the pose's own,
    /// metres (medians read at each frame's end, where the pose and the book stand as rendered).</summary>
    const float GuidebookOnPose = 0.01f;

    /// <summary>The least vr.587's 0.3 m hand move must carry the pose itself, metres: under it a book frozen in place
    /// would pass, 0 against 0.</summary>
    const float GuidebookMinPoseTravel = 0.05f;

    /// <summary>How far (drawn) from its own edge the free hand closes in the far join on the Book of Bones, metres:
    /// inside the ring's 0.25 m reach (TwoHandPose.SecondGripReach).</summary>
    const float BookFarJoin = 0.22f;

    /// <summary>Most a join on the Guidebook may outlast its open, seconds: a few frames.</summary>
    const float BookJoinDropSeconds = 0.1f;

    /// <summary>Fastest the held point may move while the covers swing, m/s: 0.03 m in a 120 Hz frame. A frame-count
    /// bound would fail a slow frame: book-grips.md measures the left edge's largest 90 Hz step at 0.0318 m on the Book
    /// of Bones and 0.0345 m on the Guidebook, and a page-width jump is 0.4 m.</summary>
    const float BookStepRate = 0.03f * 120f;

    /// <summary>Most <c>ItemHoldInfo.Middle</c> may move against the hand while the book opens, metres.</summary>
    const float BookMiddleDrift = 0.02f;

    /// <summary>Most of one frame's pivot step taken off <c>Middle</c>'s drift, metres: the hold and this step's read
    /// can see the covers a frame apart, but the decided 0.02 m stays nearly whole.</summary>
    const float BookSlipCap = 0.005f;

    /// <summary>Most the open centre may sit off the two live edges' midpoint at the end of the open, metres.</summary>
    const float BookCentreSlack = 0.05f;

    /// <summary>Most the weld's <c>connectedAnchor</c> may end off its value before the open, once the book closed
    /// again, metres: the follow writes past 0.002 m only (ArmReach.AnchorStep).</summary>
    const float BookWeldBack = 0.003f;

    /// <summary>Most the main bone's offset from the two-hand hold's grip (AvatarPoseDriver.MainBookGrip) may change
    /// from the open's start once the covers settle, metres: a share re-measured after the open moved it 0.006-0.033 m
    /// (#221, round 5), and the share is now kept. Judged as a change, not a distance: the bone sat 0.016-0.021 m off
    /// that grip at rest in the round-5 rig runs, before any open.</summary>
    const float BookTwoHandSettled = 0.01f;

    /// <summary>Most one frame of the two-hand release may move the drawn book or the main bone in the still main hand
    /// past what the item's own 0.25 s release ease could carry in it (Core HoldHands.ReleaseJumped), metres: above the
    /// weld's 2 mm write step (ArmReach.AnchorStep), under the smallest carry round 5 measured (0.006 m), so a weld
    /// written in one step at the release's end reads as a pop.</summary>
    const float BookReleasePop = 0.005f;

    /// <summary>Most the drawn fist may sit off its live edge seat through a one-hand open and close, metres.</summary>
    const float BookFistSeat = 0.02f;

    /// <summary>How long an open is sampled, seconds: BookOfBonesOpen runs 1.98 s.</summary>
    const float BookOpenSeconds = 2.2f;

    /// <summary>Least the free edge must travel in the item frame over the open, metres (about 0.2 measured): less, and
    /// the clauses ran on a book that never opened or on static points.</summary>
    const float BookMinTravel = 0.1f;

    /// <summary>
    /// vr.598, with no use reaching the game (<see cref="SelfTestInputPatch.BlockUse"/>; lifted only for the
    /// Guidebook's trigger open and the natural hold's rest windows) and every Book of Bones it opened closed again. For each book in Core
    /// <see cref="BookGrip.Items"/>, in the right hand, then the left:
    /// <list type="bullet">
    /// <item>picked up off the air with the bone at its own edge: the choice is 0 (<see cref="LocalHold.GripChoice"/>)
    /// and the drawn bone lands within <see cref="BookOnPoint"/> of the driver's grip; the free hand is offered only
    /// its own edge or the tray (<c>SecondGrip</c>, <c>SecondLineHold</c>, <c>SecondSpotHold</c>), never the holding
    /// hand's edge;</item>
    /// <item>at vr.599's natural hold, closed and open, no nearer the eyes than master's in that hand less 0.05 m closed and 0.03 m open (the open Guidebook judged by its page samples instead), and
    /// with the use block off for 3 s no read starts and the player stays flesh (<see cref="BookNaturalRest"/>);</item>
    /// <item>the Book of Bones opened (<c>Action_BookOfBonesAnim.Open(usingOnSkeleton: true)</c>, so its own Update
    /// does not shut it, Action_BookOfBonesAnim.cs:14-27) and closed (<c>Close()</c>): the hand on its live edge, no
    /// step faster than <see cref="BookStepRate"/>, <c>Middle</c> rigid to the hand and at the open centre, the weld's
    /// <c>connectedAnchor</c> back after the close; the Guidebook opened and closed by its trigger as vr.587 does, the
    /// hand bone at its open outer edge;</item>
    /// <item>the free hand joining at its own edge, the book first carried before the chest within both shoulders'
    /// reach (<see cref="BookBeforeChest"/>; and on the Book of Bones from <see cref="BookFarJoin"/> off, and with the
    /// book opened while both hands hold it; the Guidebook opened then lets the join go), then at the tray, and the
    /// main hand opening: the book passes over on the tray (choice 1), the fist on the tray's seat;</item>
    /// <item>picked up again at the tray (choice 1), the fist on the tray's seat, where the free hand is refused (no
    /// TwoHand) at the taken tray and
    /// at the holding hand's edge (<see cref="DenyReason.Occupied"/>) and on the page beyond every offered point
    /// (<see cref="DenyReason.OutOfReach"/>).</item>
    /// </list>
    /// Shots <c>vr-598-book-&lt;item&gt;-&lt;L/R&gt;-&lt;hold&gt;</c>. Each pass logs <c>[selftest] vr.598</c>.
    /// </summary>
    IEnumerator BookGripsStep()
    {
        bool wasBlock = SelfTestInputPatch.BlockUse;
        OnRestore(() => SelfTestInputPatch.BlockUse = wasBlock);
        SelfTestInputPatch.BlockUse = true;
        // #269: no room-scale walk while the book is posed. The scripted looks swing the eyes up to 0.29 m off the
        // body, and a push past StanceWalk.Start (0.15 m, BodyStance.cs:319) stepped the body and squared it to the
        // head under the held book: the next look then turned it 115 degrees, the main bone left its tracked place
        // and the reach carries stopped short. Every such red followed a push; runs with none converged. With the body
        // held the lean still takes the head's offset (LocomotionInput.RoomScale) and no far warning fires under 0.8 m
        // (LocomotionInput.WarnFar).
        HoldBodyStill();
        var all = new List<Item>(SandboxActions.Items);
        var notes = new List<string>();
        var failures = new List<string>();
        SnapshotItems();
        foreach (var itemName in BookGrip.Items)
        {
            var pick = FindItem(all, itemName);
            if (pick == null || !string.Equals(pick.name, itemName, StringComparison.Ordinal))
            {
                failures.Add(itemName + " not in the database");
                continue;
            }
            for (int h = 0; h < 2; h++)
            {
                bool left = h == 1;
                yield return BookEdgePass(pick, left, notes, failures);
                yield return ReleaseHeld();
                SweepNewItems();
                yield return BookHandsOpen();
                if (stepOk)
                    yield return BookTrayPass(pick, left, notes, failures);
                yield return ReleaseHeld();
                SweepNewItems();
                yield return BookHandsOpen();
                if (!stepOk)
                {
                    AbortNote(failures);
                    yield break;
                }
            }
        }
        if (!Affordance.Enabled)
            notes.Add("ui.affordance not installed: the refusals' reasons not judged");
        Plugin.Log.LogInfo(
            "[selftest] vr.598 body at the end: " + BodyCarryOver(Character.localCharacter)
        );
        if (failures.Count > 0)
            Fail(string.Join("; ", failures) + "; all: " + string.Join("; ", notes));
        else
            stepNote = string.Join("; ", notes);
    }

    /// <summary>Both hands open and back at their rests.</summary>
    IEnumerator BookHandsOpen()
    {
        FreeTurn(false);
        FreeTurn(true);
        yield return GripTo(false, 0f, 0.05f);
        yield return GripTo(true, 0f, 0.05f);
        yield return WaitFor(() => !LocalHold.TwoHand, 1f);
    }

    /// <summary>The edge pickup, the free hand's offers, the opens, the joins and the hand change onto the tray.</summary>
    IEnumerator BookEdgePass(Item prefab, bool left, List<string> notes, List<string> failures)
    {
        string item = prefab.name + (left ? " left" : " right");
        var info = new ItemHoldInfo();
        yield return BookPickup(prefab, left, BookHold.Edge, info, failures, s => item += s);
        if (!stepOk || !bookPicked)
            yield break;
        var held = HeldItem();
        bool free = !left;
        BookOffers(info, held, left, item, failures);
        // At vr.599's natural hold, closed and open: no nearer the eyes than master's, and no read at rest (round 8).
        yield return BookNaturalRest(held, left, failures, s => item += s);
        if (!stepOk)
            yield break;
        if (held is Guidebook guidebook)
            yield return BookGuidebookOpen(guidebook, info, left, failures, s => item += s);
        else
            yield return BookOpenOneHand(held, info, left, failures, s => item += s);
        if (!stepOk)
            yield break;

        // The free hand at its own edge, near; then the Book of Bones opened with both hands on it.
        yield return BookJoin("vr.598", held, info, left, 0f, failures, s => item += s);
        if (bookJoined && held is Guidebook joinedGuidebook)
            yield return BookGuidebookJoinOpen(joinedGuidebook, left, failures, s => item += s);
        else if (bookJoined)
            yield return BookOpenTwoHands(held, info, left, failures, s => item += s);
        yield return BookLetGo(free);
        if (held is not Guidebook)
        {
            yield return BookJoin(
                "vr.598",
                held,
                info,
                left,
                BookFarJoin,
                failures,
                s => item += s
            );
            yield return BookLetGo(free);
        }

        // The free hand on the tray, then the main hand opens: the new main hand keeps the tray (choice 1).
        yield return BookTrayChange(held, info, left, failures, s => item += s);
        Plugin.Log.LogInfo("[selftest] vr.598 " + item);
        notes.Add(item);
    }

    /// <summary>The tray pickup and the free hand's three refusals.</summary>
    IEnumerator BookTrayPass(Item prefab, bool left, List<string> notes, List<string> failures)
    {
        string item = prefab.name + (left ? " left" : " right") + " tray";
        var info = new ItemHoldInfo();
        yield return BookPickup(prefab, left, BookHold.Tray, info, failures, s => item += s);
        if (!stepOk || !bookPicked)
            yield break;
        var held = HeldItem();
        if (!BookGrip.TryGet(held.name, out var entry))
            yield break;
        bool free = !left;
        float f = HeldItemScale.Factor(held);
        // The anchors under the bone points: the bare main point, mid-height, and the closed centre between the outer edges.
        var mainEdge = info.BookPoint(BookHold.Edge, left);
        var mainEdgeAnchor = mainEdge - entry.HandOffset(BookHold.Edge, left, f).U();
        var centre = info.BookCentre;
        // (a) the taken tray: the main fist itself.
        yield return BookRefused(
            held,
            free,
            info.HoldPivot(left),
            DenyReason.Occupied,
            "at the tray the main hand holds",
            failures,
            s => item += s
        );
        // (b) the holding hand's edge, the bone half way out to where that hand would sit on it along the width, at the
        // seat's height: half of the Guidebook's 0.2 m edge drop as well put the probe 0.108 m from the seat, past the
        // 0.10 m clear, and it read OutOfReach (runs 13-18).
        var seatOut = mainEdge - mainEdgeAnchor;
        yield return BookRefused(
            held,
            free,
            mainEdge - 0.5f * Vector3.Project(seatOut, entry.U.U()),
            DenyReason.Occupied,
            "at the holding hand's edge",
            failures,
            s => item += s
        );
        // (c) the page half way from the centre to the holding hand's edge: past the reach of the free hand's own edge
        // (0.38-0.41 m, game size), clear of the main fist and of the other edge's hand point.
        yield return BookRefused(
            held,
            free,
            (centre + mainEdgeAnchor) * 0.5f,
            DenyReason.OutOfReach,
            "on the page beyond every offered point",
            failures,
            s => item += s
        );
        Plugin.Log.LogInfo("[selftest] vr.598 " + item);
        notes.Add(item);
    }

    /// <summary>The last <see cref="BookPickup"/> left the book in the hand.</summary>
    bool bookPicked;

    /// <summary>The last <see cref="BookJoin"/> joined.</summary>
    bool bookJoined;

    /// <summary>
    /// A book held still before the <paramref name="left"/> hand, grabbed with the bone half way from the bare
    /// <paramref name="hold"/> point out to where that hold seats the bone: the grab notes its point
    /// (<see cref="PhysicalInteraction.GrabFrame"/>), the choice is the hold's, and the drawn bone lands within
    /// <see cref="BookOnPoint"/> of the driver's grip (<see cref="HeldGripPoint"/>), with the fist within it of the
    /// hold's seat (<see cref="BookFistOff"/>). <paramref name="info"/> is bound to
    /// the held book after. The choice starts at the other hold's, so a choice the grab never set fails.
    /// </summary>
    IEnumerator BookPickup(
        Item prefab,
        bool left,
        BookHold hold,
        ItemHoldInfo info,
        List<string> failures,
        Action<string> note
    )
    {
        bookPicked = false;
        var c = Character.localCharacter;
        string what = F($"{prefab.name} {(left ? "left" : "right")} {hold} pickup");
        var world = SpawnTestItem(prefab.name, HandSpot(left));
        if (world == null)
            yield break;
        var rest = new ItemHoldInfo();
        yield return WaitFor(() => rest.Bind(world), 1f);
        if (!rest.IsBook || !BookGrip.TryGet(world.name, out var entry))
        {
            failures.Add(what + ": no book grips on the item at rest");
            Discard(world);
            yield break;
        }
        var bonePoint = rest.BookPoint(hold, left);
        var anchor = bonePoint - entry.HandOffset(hold, left, HeldItemScale.Factor(world)).U();
        var aim = (anchor + bonePoint) * 0.5f;
        var target = world.transform.TransformPoint(aim);
        var toItem = world.transform.worldToLocalMatrix;
        sbyte expected = hold == BookHold.Tray ? (sbyte)1 : (sbyte)0;
        LocalHold.GripChoice = hold == BookHold.Tray ? (sbyte)0 : (sbyte)1;
        int grabbed = PhysicalInteraction.GrabFrame;
        yield return CloseBoneOn(left, world, target);
        if (!stepOk || closeMiss != null)
        {
            if (closeMiss != null)
                failures.Add($"{what}: {closeMiss}");
            Discard(world);
            yield return GripTo(left, 0f, 0.05f);
            yield break;
        }
        var bone = toItem.MultiplyPoint3x4(BoneNow(left));
        sbyte aimed = rest.ChoiceAt(bone, left);
        yield return WaitFor(() => Holding(prefab) && LocalHold.ItemInLeftHand == left, 1.5f);
        var held = HeldItem();
        if (!Holding(prefab) || LocalHold.ItemInLeftHand != left || !info.Bind(held))
        {
            failures.Add(
                what + ": not in that hand after the grab; " + PhysicalInteraction.LastGripNote
            );
            yield return ReleaseHeld();
            Discard(world);
            yield return GripTo(left, 0f, 0.05f);
            yield break;
        }
        // The choice lands once the pickup has: ApplyGrabChoice, with no main-line wait for a book.
        yield return WaitFor(() => LocalHold.GripChoice == expected, 1.5f);
        bool noted = PhysicalInteraction.GrabFrame != grabbed;
        float Off() => Vector3.Distance(DrawnHandBone(c, left), HeldGripPoint(c, held, info, left));
        // The drawn fist takes the ragdoll hand's turn, which the weld locks to the book's: judged once welded.
        var driver = AvatarPoseDriver.Of(c);
        yield return WaitFor(() => driver != null && driver.HandWelded(left, held), 2f);
        bool welded = driver != null && driver.HandWelded(left, held);
        yield return WaitFor(
            () =>
                Off() <= BookOnPoint
                && BookFistOff(c, driver, held, info, left, hold) <= BookOnPoint,
            2f
        );
        float off = Off();
        var line = F(
            $"; {hold} pickup: choice {LocalHold.GripChoice} (expected {expected}, the closed bone reads {aimed} at rest, point noted {noted}), welded {welded}, bone {off:0.000} m off the driver's grip{BookGripNote(c, held, info, left, hold, out float fist)}"
        );
        note(line);
        if (!noted)
            failures.Add(
                what + ": the grab took no choice point (PhysicalInteraction.NoteGrab)" + line
            );
        else if (LocalHold.GripChoice != expected)
            failures.Add(what + ": wrong choice" + line);
        if (off > BookOnPoint)
            failures.Add(
                F($"{what}: hand bone {off:0.000} m off its {hold} grip > {BookOnPoint:0.00}")
                    + line
            );
        if (!(fist <= BookOnPoint))
            failures.Add(what + F($": the fist is off its {hold} seat") + line);
        yield return ShotAt(
            $"vr-598-book-{SweepFileName(prefab.name)}-{(left ? "L" : "R")}-{(hold == BookHold.Tray ? "tray" : "edge")}",
            held.transform.TransformPoint(info.HoldPivot(left))
        );
        bookPicked = true;
    }

    /// <summary>The free hand of a book held by the <paramref name="left"/> hand's edge is offered its own edge and
    /// the tray, never the holding hand's edge: <c>SecondGrip</c> and <c>SecondLineHold</c> give its own edge, and
    /// <c>SecondSpotHold</c> fed the holding edge, its own edge, the tray and the centre gives one of the two
    /// offered points.</summary>
    static void BookOffers(
        ItemHoldInfo info,
        Item held,
        bool left,
        string item,
        List<string> failures
    )
    {
        bool free = !left;
        var own = info.BookPoint(BookHold.Edge, free);
        var tray = info.BookPoint(BookHold.Tray, free);
        var wrong = info.BookPoint(BookHold.Edge, left);
        Vector3 At(Vector3 local) =>
            HeldItemScale.ToVisual(held, held.transform.TransformPoint(local));
        if (!info.SecondGrip(left, out var g))
            failures.Add(item + ": no second grip offered to the free hand");
        else if (Vector3.Distance(g, At(own)) > 0.005f || Vector3.Distance(g, At(wrong)) < 0.1f)
            failures.Add(
                F(
                    $"{item}: SecondGrip {Vector3.Distance(g, At(own)):0.000} m off the free hand's own edge, {Vector3.Distance(g, At(wrong)):0.000} m from the holding hand's"
                )
            );
        if (
            !info.SecondLineHold(left, out var a, out var b)
            || Vector3.Distance(a, own) > 0.001f
            || Vector3.Distance(b, own) > 0.001f
        )
            failures.Add(item + ": SecondLineHold is not the free hand's own edge as one point");
        var centre = info.BookCentre;
        foreach (var probe in new[] { wrong, own, tray, centre })
        {
            if (!info.SecondSpotHold(left, probe, out var spot))
            {
                failures.Add(item + ": SecondSpotHold offers the free hand nothing");
                return;
            }
            bool offered =
                Vector3.Distance(spot, own) <= 0.001f || Vector3.Distance(spot, tray) <= 0.001f;
            if (!offered || Vector3.Distance(spot, wrong) < 0.05f)
                failures.Add(
                    F(
                        $"{item}: SecondSpotHold fed ({probe.x:0.000}, {probe.y:0.000}, {probe.z:0.000}) gives ({spot.x:0.000}, {spot.y:0.000}, {spot.z:0.000}), not the free hand's own edge or the tray"
                    )
                );
        }
    }

    /// <summary>The weld the driver holds the book by: the holding hand body's joint to the book.</summary>
    static ConfigurableJoint BookWeld(Character c, Item held, bool left)
    {
        var body = c.refs.ragdoll.partDict[left ? BodypartType.Hand_L : BodypartType.Hand_R].Rig;
        foreach (var joint in body.GetComponents<ConfigurableJoint>())
        {
            if (joint.connectedBody == held.rig)
                return joint;
        }
        return null;
    }

    /// <summary>The Book of Bones' open animation, closed again once the step ends whatever happened.</summary>
    Action_BookOfBonesAnim BookAnim(Item held)
    {
        var anim = held.GetComponentInChildren<Action_BookOfBonesAnim>(true);
        if (anim != null)
            OnRestore(() =>
            {
                if (anim != null)
                    anim.Close();
            });
        return anim;
    }

    /// <summary>
    /// The Book of Bones held by the <paramref name="left"/> hand's edge, opened through its 2 s clip and closed again,
    /// read at the end of each frame (outside the headset render's scaled window) through the open, its settle, the
    /// close and its settle: the drawn bone within <see cref="BookOnPoint"/> of the driver's grip this frame
    /// (<see cref="HeldGripPoint"/>) while the covers open, the drawn fist within <see cref="BookFistSeat"/> of the live
    /// edge's seat (<see cref="BookFistOff"/>) on every frame, no step of the live <c>HoldPivot</c> faster than
    /// <see cref="BookStepRate"/>, the front-turn share the one shown before the open on every frame (Core
    /// <see cref="ShareHold"/>: kept for the whole hold), <c>Middle</c> within <see cref="BookMiddleDrift"/> of where it
    /// started in the hand's frame while the hold reads the covers moving and, once open, within
    /// <see cref="BookCentreSlack"/> of the two edges' midpoint; the free edge travels at least
    /// <see cref="BookMinTravel"/>; after the close the weld's <c>connectedAnchor</c> is back within
    /// <see cref="BookWeldBack"/>. Noted: the drawn forearm's depth in the book (the guard's measure, #221) closed and
    /// open, against the depth the guard kept from the hold's start.
    /// </summary>
    IEnumerator BookOpenOneHand(
        Item held,
        ItemHoldInfo info,
        bool left,
        List<string> failures,
        Action<string> note
    )
    {
        var c = Character.localCharacter;
        var driver = AvatarPoseDriver.Of(c);
        var rig = VRRig.Instance;
        var anim = BookAnim(held);
        string what = F($"{held.name} {(left ? "left" : "right")} open");
        if (anim == null)
        {
            failures.Add(what + ": no Action_BookOfBonesAnim on the book");
            yield break;
        }
        var weld = BookWeld(c, held, left);
        var anchor0 = weld != null ? weld.connectedAnchor : Vector3.zero;
        var endOfFrame = new WaitForEndOfFrame();
        yield return endOfFrame;
        var hand = rig.Hand(left);
        var lastPivot = info.HoldPivot(left);
        var lastPivotRead = lastPivot;
        var freeEdge0 = info.BookPoint(BookHold.Edge, !left);
        var middle0 =
            Quaternion.Inverse(hand.rotation)
            * (HeldGestures.ItemMiddle(held, hand, left) - hand.position);
        float off = 0f,
            step = 0f,
            stepLimit = 0f,
            drift = 0f,
            rawDrift = 0f,
            gripOff = 0f,
            fist = 0f,
            fistClose = 0f,
            heldOff = 0f,
            share0 = Shown(driver, left),
            depthClosed = BookForearmDepth(driver, info, held, left),
            depthOpen = float.NaN;
        float keptDepth =
            driver != null && driver.HeldGuard(left, out _, out _, out float kept)
                ? kept
                : float.NaN;
        int movingFrames = 0;
        bool jumped = false;
        // One frame's read, shared by the open and the close: the fist on its live seat (this frame's or last frame's:
        // the drawn fist follows the driver's read, which can lag this info's by a frame), the share kept, the pivot's
        // step.
        float ReadFrame()
        {
            var pivot = info.HoldPivot(left);
            float seat = BookFistOff(c, driver, held, info, left, BookHold.Edge, pivot - lastPivot);
            float shareOff = Mathf.Abs(Shown(driver, left) - share0);
            heldOff = Mathf.Max(heldOff, float.IsNaN(shareOff) ? float.PositiveInfinity : shareOff);
            float s = Vector3.Distance(pivot, lastPivot);
            float limit = Mathf.Max(BookOnPoint, BookStepRate * Time.unscaledDeltaTime);
            if (s > step)
            {
                step = s;
                stepLimit = limit;
            }
            jumped |= s > limit;
            lastPivot = pivot;
            return seat;
        }
        anim.Open(usingOnSkeleton: true);
        // Through the open, then until the covers have stood still for 0.3 s.
        float still = Now;
        for (
            float start = Now;
            held != null
                && Now - start < BookOpenSeconds + 1.5f
                && (Now - start < BookOpenSeconds || Now - still < 0.3f);

        )
        {
            yield return endOfFrame;
            if (held == null)
                break;
            if (driver != null && driver.HeldBookMoving)
            {
                movingFrames++;
                still = Now;
            }
            var pivot = info.HoldPivot(left);
            // The bone against the driver's own grip this frame, which placed the drawn hand: this info's read of
            // the live covers can be a frame ahead of the driver's (BookAnchors caches per frame on first read).
            off = Mathf.Max(
                off,
                Vector3.Distance(DrawnHandBone(c, left), HeldGripPoint(c, held, info, left))
            );
            // Noted: the driver's grip itself rides the live edge (off it by the front turn about the fist only).
            gripOff = Mathf.Max(
                gripOff,
                Vector3.Distance(
                    HeldGripPoint(c, held, info, left),
                    held.transform.TransformPoint(pivot)
                )
            );
            fist = Mathf.Max(fist, ReadFrame());
            if (driver != null && driver.HeldBookMoving)
            {
                var middle =
                    Quaternion.Inverse(hand.rotation)
                    * (HeldGestures.ItemMiddle(held, hand, left) - hand.position);
                // ItemMiddle maps HeldItemPoints' Middle through the driver's hold, and either can read the covers a
                // frame apart (BookAnchors caches per frame on first read): a pivot step, not a turn, so this frame's
                // step either way is allowed, as the fist seat allows it, up to BookSlipCap (the raw drift noted).
                var slip = driver.HeldItemInController(left, out _, out var xRot)
                    ? Vector3.ClampMagnitude(xRot * (pivot - lastPivotRead), BookSlipCap)
                    : Vector3.zero;
                rawDrift = Mathf.Max(rawDrift, Vector3.Distance(middle, middle0));
                drift = Mathf.Max(
                    drift,
                    Mathf.Min(
                        Vector3.Distance(middle, middle0),
                        Mathf.Min(
                            Vector3.Distance(middle - slip, middle0),
                            Vector3.Distance(middle + slip, middle0)
                        )
                    )
                );
            }
            lastPivotRead = pivot;
        }
        float travel = 0f,
            centreOff = float.PositiveInfinity;
        if (held != null)
        {
            travel = Vector3.Distance(info.BookPoint(BookHold.Edge, !left), freeEdge0);
            var centre = info.BookCentre;
            centreOff = Vector3.Distance(info.Middle(left), centre);
            // The guard measured the closed book at the hold's start and keeps that share: how deep the drawn forearm
            // sits in the open one is noted, not judged, this round (#221).
            depthOpen = BookForearmDepth(driver, info, held, left);
            yield return ShotAt(
                $"vr-598-book-{SweepFileName(held.name)}-{(left ? "L" : "R")}-open",
                HeldGestures.ItemMiddle(held, hand, left)
            );
        }
        anim.Close();
        // The close runs its own clip: read each frame until the anchors stop moving for 0.3 s.
        still = Now;
        for (float end = Now + 3f; Now < end && held != null && Now - still < 0.3f; )
        {
            yield return endOfFrame;
            if (held == null)
                break;
            if (info.BookMoving)
                still = Now;
            fistClose = Mathf.Max(fistClose, ReadFrame());
        }
        var weldNow = held != null ? BookWeld(c, held, left) : null;
        float back =
            weld != null && ReferenceEquals(weldNow, weld)
                ? Vector3.Distance(weld.connectedAnchor, anchor0)
                : float.NaN;
        var line = F(
            $"; one-hand open: bone {off:0.000} m off the driver's grip at most (that grip {gripOff:0.000} m off the live HoldPivot at most), fist {fist:0.000} m off the live edge seat at most opening and {fistClose:0.000} closing (limit {BookFistSeat:0.000}), largest step {step:0.000} m (limit {stepLimit:0.000}), middle {drift:0.000} m off in the hand while the covers moved ({rawDrift:0.000} before this frame's step; {movingFrames} frames), turn share {share0:0.00} kept within {heldOff:0.000} through the open and the close, {centreOff:0.000} m off the open centre, free edge travel {travel:0.000} m, weld anchor {back:0.0000} m off after the close; forearm depth in the book {depthClosed:0.000} m closed, {depthOpen:0.000} m open (the guard kept {keptDepth:0.000} at the hold's start)"
        );
        note(line);
        if (held == null)
            failures.Add(what + ": the book left the hand" + line);
        else if (travel < BookMinTravel)
            failures.Add(what + ": the book did not open (or its anchors stayed static)" + line);
        else
        {
            if (off > BookOnPoint)
                failures.Add(what + ": the hand left its live edge" + line);
            if (!(fist <= BookFistSeat) || !(fistClose <= BookFistSeat))
                failures.Add(what + ": the fist left its live edge seat" + line);
            if (jumped)
                failures.Add(what + ": the held point jumped" + line);
            if (drift > BookMiddleDrift)
                failures.Add(what + ": Middle moved against the hand" + line);
            if (movingFrames == 0)
                failures.Add(what + ": the hold never read the covers moving" + line);
            if (float.IsNaN(share0))
                failures.Add(what + ": the guard never measured a turn share" + line);
            else if (heldOff > 0.001f)
                failures.Add(what + ": the turn share changed during the hold" + line);
            if (centreOff > BookCentreSlack)
                failures.Add(what + ": Middle not at the open spread's centre" + line);
            if (weld == null)
                failures.Add(what + ": no weld on the holding hand" + line);
            else if (float.IsNaN(back))
                failures.Add(what + ": the weld was rebuilt during the open" + line);
            else if (back > BookWeldBack)
                failures.Add(what + ": the weld anchor did not come back" + line);
        }
    }

    /// <summary>Scratch for <see cref="BookForearmDepth"/>: the drawn forearm's sample points, controller frame.</summary>
    static readonly System.Numerics.Vector3[] bookForearm = new System.Numerics.Vector3[
        HoldGuard.ForearmSamples
    ];

    /// <summary>How deep the drawn <paramref name="left"/> forearm sits in the held book as the hold poses it now
    /// (<c>ItemHoldInfo.DrawnDepth</c>, the forearm guard's own measure, against the book's colliders as they stand),
    /// metres; NaN without a pose.</summary>
    static float BookForearmDepth(AvatarPoseDriver driver, ItemHoldInfo info, Item held, bool left)
    {
        var rig = HandRig.Built(left);
        if (
            driver == null
            || rig == null
            || held == null
            || !driver.HeldItemInController(left, out var pos, out var rot)
        )
            return float.NaN;
        rig.ControllerToBone(out var lp, out var lr);
        HoldGuard.ForearmPoints(lp.N(), (lr * rig.ForearmInBone).N(), bookForearm);
        return info.DrawnDepth(
            pos,
            rot,
            bookForearm,
            info.HoldPivot(left),
            HeldItemScale.Factor(held)
        );
    }

    /// <summary>The Book of Bones held at both edges, opened and closed again (TwoHandPose's holdFirst): the main bone
    /// within <see cref="BookOnPoint"/> of its live point (its place on the book at the open's start, kept on the live
    /// <c>HoldPivot</c>; this frame's or last frame's, as the free bone, since the driver reads the covers up to a frame
    /// before this info) and of its place on its still tracked hand, both tracked bones' reach noted; the free bone off its own <c>BookPoint</c> by at
    /// most the spread's growth so far (that edge's move in the main hand's frame, item axes, drawn size) plus
    /// <see cref="BookOnPoint"/>, counted on the frames it shows no ghost (<see cref="BookGhostPeak"/>), with the
    /// join's grip (AvatarPoseDriver.SecondGripItemLocal) noted against it. The book was posed within reach (<see cref="BookBeforeChest"/>), so a ghost on any frame
    /// fails, and either tracked bone past <see cref="BookTwoHandReach"/> of its shoulder fails. Sampled on until the
    /// covers have stood still for 0.3 s: the main bone's offset from <c>MainBookGrip</c> changes by
    /// <see cref="BookTwoHandSettled"/> at most from the start, and the front-turn share is the join's (Core
    /// <see cref="ShareHold"/>). Then the free hand lets go
    /// with the book open (the weld's carry largest): no frame of the drawn book or the main bone steps past the release
    /// ease plus <see cref="BookReleasePop"/>, and the hold left two hands within the window (LocalHold.TwoHand and the
    /// pose's TwoHandHold false). The book is closed in one hand, neither flag set on any frame of the close.</summary>
    IEnumerator BookOpenTwoHands(
        Item held,
        ItemHoldInfo info,
        bool left,
        List<string> failures,
        Action<string> note
    )
    {
        var c = Character.localCharacter;
        var driver = AvatarPoseDriver.Of(c);
        var anim = BookAnim(held);
        string what = F($"{held.name} {(left ? "left" : "right")} two-hand open");
        if (anim == null || driver == null)
        {
            failures.Add(what + ": no Action_BookOfBonesAnim or driver");
            yield break;
        }
        bool free = !left;
        var endOfFrame = new WaitForEndOfFrame();
        var freeEdge0 = info.BookPoint(BookHold.Edge, free);
        var lastOwn = freeEdge0;
        var t = held.transform;
        var mainHand = VRRig.Instance.Hand(left);
        // The main bone's place on the book at the open's start (the join seated it there, front turn and all), kept
        // on the live pivot: its live point. And where it sits on its tracked hand, which it must not leave.
        var pivot0 = info.HoldPivot(left);
        var mainOff = t.InverseTransformPoint(DrawnHandBone(c, left)) - pivot0;
        var inHand0 =
            Quaternion.Inverse(mainHand.rotation) * (DrawnHandBone(c, left) - mainHand.position);
        // That place judged on its own: the drawn bone where the two-hand hold puts it (the live point it then follows).
        bool seated = driver.MainBookGrip(out var mainGrip0);
        float seat0 = seated
            ? Vector3.Distance(DrawnHandBone(c, left), mainGrip0)
            : float.PositiveInfinity;
        // The same offset in the still main hand's frame: once the covers settle it may change by BookTwoHandSettled
        // at most (the share is kept, so the weld's bone and the two-hand grip both ride the bare pivot).
        var seatIn0 = Quaternion.Inverse(mainHand.rotation) * (DrawnHandBone(c, left) - mainGrip0);
        float shareJoin = Shown(driver, left);
        var freeBone0 = DrawnHandBone(c, free);
        float f = HeldItemScale.Factor(held);
        // The free edge in the main hand's frame (item axes, drawn size), whose growth the free hand may lag by.
        Vector3 FreeFromMain() =>
            (info.BookPoint(BookHold.Edge, free) - info.HoldPivot(left)) * f - mainOff;
        var spread0 = FreeFromMain();
        var lastPivot = pivot0;
        float main = 0f,
            mainRaw = 0f,
            reachMain = 0f,
            reachFree = 0f,
            mainSlide = 0f,
            second = 0f,
            secondOver = float.NegativeInfinity,
            grow = 0f,
            grip = 0f;
        var ghost = default(BookGhostPeak);
        int judged = 0,
            movingFrames = 0,
            settledFrames = 0;
        bool joined = true;
        float settledAt = float.NaN,
            settledDrift = 0f,
            settledOff = 0f;
        anim.Open(usingOnSkeleton: true);
        // Through the open, then until the covers have stood still for 0.3 s, as the one-hand open samples.
        for (
            float start = Now;
            held != null
                && Now - start < BookOpenSeconds + 1.5f
                && (
                    Now - start < BookOpenSeconds
                    || float.IsNaN(settledAt)
                    || Now - settledAt < 0.3f
                );

        )
        {
            yield return endOfFrame;
            if (held == null)
                break;
            joined &= LocalHold.TwoHand;
            if (driver.HeldBookMoving)
            {
                movingFrames++;
                settledAt = float.NaN;
            }
            else if (movingFrames > 0 && float.IsNaN(settledAt))
                settledAt = Now;
            var own = info.BookPoint(BookHold.Edge, free);
            var mainBone = DrawnHandBone(c, left);
            // This frame's live point or last frame's, as the free bone below: the driver's hold reads the covers up to
            // a frame before this info does (BookAnchors caches per frame on first read).
            var pivot = info.HoldPivot(left);
            float mainNow = Vector3.Distance(mainBone, t.TransformPoint(pivot + mainOff));
            mainRaw = Mathf.Max(mainRaw, mainNow);
            main = Mathf.Max(
                main,
                Mathf.Min(
                    mainNow,
                    Vector3.Distance(mainBone, t.TransformPoint(lastPivot + mainOff))
                )
            );
            lastPivot = pivot;
            // Both tracked hand bones against their shoulders as the ghost judges reach, noted.
            reachMain = Mathf.Max(
                reachMain,
                Vector3.Distance(BoneNow(left), ReachShoulder(c, driver, left))
            );
            reachFree = Mathf.Max(
                reachFree,
                Vector3.Distance(BoneNow(free), ReachShoulder(c, driver, free))
            );
            mainSlide = Mathf.Max(
                mainSlide,
                Vector3.Distance(
                    Quaternion.Inverse(mainHand.rotation) * (mainBone - mainHand.position),
                    inHand0
                )
            );
            float growth = Vector3.Distance(FreeFromMain(), spread0);
            grow = Mathf.Max(grow, growth);
            // The free bone counts only on a frame with no ghost: past its reach it is not where the hold put it.
            if (ghost.Read(driver, free))
            {
                judged++;
                // This frame's edge or last frame's: the drawn hand follows the driver's read, up to a frame behind.
                var bone = DrawnHandBone(c, free);
                float off = Mathf.Min(
                    Vector3.Distance(bone, HeldItemScale.ToVisual(held, t.TransformPoint(own))),
                    Vector3.Distance(bone, HeldItemScale.ToVisual(held, t.TransformPoint(lastOwn)))
                );
                second = Mathf.Max(second, off);
                // The free hand takes the slide: it may lag its edge by the spread's growth so far.
                secondOver = Mathf.Max(secondOver, off - growth);
            }
            lastOwn = own;
            if (driver.SecondGripItemLocal(out var g, out _))
                grip = Mathf.Max(grip, Vector3.Distance(g, own));
            // Settled: the main bone against the grip the two-hand hold puts it on, as at the start.
            if (seated && !float.IsNaN(settledAt) && driver.MainBookGrip(out var mainGrip))
            {
                settledFrames++;
                var seatIn = Quaternion.Inverse(mainHand.rotation) * (mainBone - mainGrip);
                settledDrift = Mathf.Max(settledDrift, Vector3.Distance(seatIn, seatIn0));
                settledOff = Mathf.Max(settledOff, seatIn.magnitude);
            }
        }
        float shareOpen = Shown(driver, left);
        float travel =
            held != null ? Vector3.Distance(info.BookPoint(BookHold.Edge, free), freeEdge0) : 0f;
        // Noted: how far the free bone itself went, against the spread's growth (a hand that stayed put moves 0).
        float freeMoved = Vector3.Distance(DrawnHandBone(c, free), freeBone0);
        // The free hand lets go while the book is open: the item eases from the two-hand pose onto the one-hand pose,
        // whose share is the one kept since the hold's start, so the weld's bone is the one-hand bone and the drawn main
        // hand, off the ragdoll now, lands where the ragdoll hand is. Neither the drawn book nor the main bone, both read
        // in the still main hand, may step past the release ease's own rate plus BookReleasePop. The hold must have left
        // two hands within the window, or nothing was released.
        var release = new List<Vector4>();
        bool released = false;
        float releaseBookNet = 0f,
            releaseBoneNet = 0f;
        Vector3 InMain(Vector3 p) =>
            Quaternion.Inverse(mainHand.rotation) * (p - mainHand.position);
        Vector3 BookNow() => InMain(HeldItemScale.ToVisual(held, t.position));
        if (held != null && joined)
        {
            var book0 = BookNow();
            var bone0 = InMain(DrawnHandBone(c, left));
            var lastBook = book0;
            var lastBone = bone0;
            float from = Script(free).Grip;
            float opening = Now;
            float ticked = Time.fixedTime;
            for (float end = opening + 0.55f; Now < end && held != null; )
            {
                Script(free).Grip = Mathf.Lerp(from, 0f, Mathf.Clamp01((Now - opening) / 0.05f));
                yield return endOfFrame;
                if (held == null)
                    break;
                released |= !LocalHold.TwoHand && !PoseOf(c).TwoHandHold;
                var bookNow = BookNow();
                var boneNow = InMain(DrawnHandBone(c, left));
                release.Add(
                    new Vector4(
                        Vector3.Distance(bookNow, lastBook),
                        Vector3.Distance(boneNow, lastBone),
                        Time.deltaTime,
                        Mathf.Round((Time.fixedTime - ticked) / Time.fixedDeltaTime)
                    )
                );
                ticked = Time.fixedTime;
                lastBook = bookNow;
                lastBone = boneNow;
            }
            FreeTurn(free);
            releaseBookNet = Vector3.Distance(lastBook, book0);
            releaseBoneNet = Vector3.Distance(lastBone, bone0);
        }
        float bookPop = 0f,
            bonePop = 0f,
            popAt = 0f,
            popFrame = 0f,
            popTicks = 0f,
            sinceOpen = 0f;
        bool popped = false;
        foreach (var r in release)
        {
            // When the largest step came, from the grip opening: a drawn hand put on the one-hand bone at once lands on
            // the release frame, a weld written at the hand-off's end about 0.25 s later.
            sinceOpen += r.z;
            // Its frame's length too: the ease alone moves the book 0.10-0.17 mm a millisecond, 7 mm in a 45 ms frame (#269).
            if (Mathf.Max(r.x, r.y) > Mathf.Max(bookPop, bonePop))
                (popAt, popFrame, popTicks) = (sinceOpen, r.z, r.w);
            bookPop = Mathf.Max(bookPop, r.x);
            bonePop = Mathf.Max(bonePop, r.y);
            popped |=
                HoldHands.ReleaseJumped(r.x, r.z, releaseBookNet, BookReleasePop)
                || HoldHands.ReleaseJumped(r.y, r.z, releaseBoneNet, BookReleasePop);
        }
        // Whether the clause could see the old pop: the main bone's whole net in one frame of this run's mean length.
        bool catchesCarry =
            release.Count > 0
            && HoldHands.ReleaseJumped(
                releaseBoneNet,
                sinceOpen / release.Count,
                releaseBoneNet,
                BookReleasePop
            );
        anim.Close();
        bool closedOneHand = true;
        float still = Now;
        for (float end = Now + 3f; Now < end && held != null && Now - still < 0.3f; )
        {
            yield return null;
            closedOneHand &= !LocalHold.TwoHand && !PoseOf(c).TwoHandHold;
            if (info.BookMoving)
                still = Now;
        }
        var line = F(
            $"; two-hand open: main bone {seat0:0.000} m off the two-hand hold's grip at the start ({mainOff.magnitude:0.000} m off HoldPivot there), {main:0.000} m off its live point (this frame's or last frame's; {mainRaw:0.000} against this frame's alone) and {mainSlide:0.000} m off its place on the tracked hand at most, tracked bones {reachMain:0.00} m (main) and {reachFree:0.00} m (free) from their shoulders at most, free bone moved {freeMoved:0.000} m, free bone {second:0.000} m off its live point at most and {secondOver:0.000} m past the spread's growth (growth {grow:0.000} m; on {judged} frames with no ghost){BookGhostNote(ghost)}, join grip {grip:0.000} m off the free edge, free edge travel {travel:0.000} m, joined throughout {joined}; settled ({settledFrames} frames): main bone off the two-hand hold's grip {settledOff:0.000} m at most, changed {settledDrift:0.000} m from the start (limit {BookTwoHandSettled:0.000}), turn share {shareJoin:0.00} at the join, {shareOpen:0.00} open; the free hand let go open: largest step of the drawn book {bookPop:0.000} m of {releaseBookNet:0.000} net, of the main bone {bonePop:0.000} m of {releaseBoneNet:0.000} net, over {release.Count} frames, the largest {popAt:0.00} s after the grip opened in a frame of {popFrame * 1000f:0} ms with {popTicks:0} physics ticks (margin {BookReleasePop:0.000}; the main bone's net in one frame would read as a pop: {catchesCarry}), left two hands {released}, closed in one hand {closedOneHand}"
        );
        note(line);
        if (held == null || !joined)
            failures.Add(what + ": the book or the second hand let go during the open" + line);
        else if (travel < BookMinTravel)
            failures.Add(what + ": the book did not open (or its anchors stayed static)" + line);
        else
        {
            if (!(seat0 <= BookOnPoint))
                failures.Add(what + ": the main hand was not on its grip as the open began" + line);
            if (main > BookOnPoint || mainSlide > BookOnPoint)
                failures.Add(what + ": the main hand left its live point" + line);
            if (settledFrames == 0)
                failures.Add(
                    what
                        + ": the covers never settled, so the main bone's seat was not judged"
                        + line
                );
            else if (!(settledDrift <= BookTwoHandSettled))
                failures.Add(
                    what
                        + ": the main bone left the two-hand hold's grip once the covers settled"
                        + line
                );
            if (release.Count == 0)
                failures.Add(what + ": the release was not read" + line);
            else if (!released)
                failures.Add(what + ": the free hand let go but the hold stayed two-handed" + line);
            else if (popped)
                failures.Add(what + ": the book or the main bone popped at the release" + line);
            if (!closedOneHand)
                failures.Add(what + ": the book was not closed in one hand" + line);
            if (float.IsNaN(shareJoin) || float.IsNaN(shareOpen))
                failures.Add(what + ": the guard never measured a turn share" + line);
            else if (Mathf.Abs(shareOpen - shareJoin) > 0.001f)
                failures.Add(
                    what + ": the turn share changed while both hands held the book" + line
                );
            if (!(Mathf.Max(reachMain, reachFree) <= BookTwoHandReach))
                failures.Add(
                    what
                        + F(
                            $": a tracked hand went past {BookTwoHandReach:0.00} m from its shoulder"
                        )
                        + line
                );
            if (secondOver > BookOnPoint)
                failures.Add(
                    what + ": the free hand lagged its edge past the spread's growth" + line
                );
        }
        // BookBeforeChest posed the book within reach and the controller closed on the point: no ghost.
        if (ghost.Frames > 0)
            failures.Add(what + ": the free hand showed its ghost" + line);
    }

    /// <summary>
    /// The book carried before the chest (<see cref="BookBeforeChest"/>), the free hand of a book held in the
    /// <paramref name="left"/> hand closes <paramref name="away"/> metres (drawn) from its own edge's hand point,
    /// re-aimed every frame as the book moves: it joins (TwoHand, AvatarPose.TwoHandHold) and the join's grip is that
    /// point (AvatarPoseDriver.SecondGripItemLocal within <see cref="JoinSpotSlack"/>), with the drawn free bone within
    /// <see cref="BookOnPoint"/> of it unless that hand shows its ghost (<see cref="BookGhostPeak"/>, noted). On its
    /// edge the ghost fails, as the book was posed within reach; a far join's controller sits off the point by design,
    /// so its ghost is only noted. Off its edge,
    /// the bone goes the first way (kept in the book's frame) that keeps its edge the nearer offered
    /// point, clear of every refusal (<c>ItemHoldInfo.JoinRefusedAt</c>); <paramref name="away"/> stays within the ring's
    /// 0.25 m reach, measured from the hand bone as the ring measures a book. Its arm-chain lines carry
    /// <paramref name="step"/>, the step that runs the join.
    /// </summary>
    IEnumerator BookJoin(
        string step,
        Item held,
        ItemHoldInfo info,
        bool left,
        float away,
        List<string> failures,
        Action<string> note
    )
    {
        bookJoined = false;
        var c = Character.localCharacter;
        var driver = AvatarPoseDriver.Of(c);
        bool free = !left;
        string what = F($"{held.name} {(left ? "left" : "right")} join {away:0.00} m off");
        yield return BookBeforeChest(held, info, left, what, failures, note);
        Vector3 At() =>
            HeldItemScale.ToVisual(
                held,
                held.transform.TransformPoint(info.BookPoint(BookHold.Edge, free))
            );
        // The way off the edge, in the book's frame, so the aim rides the book.
        var way = Vector3.zero;
        if (away > 0f)
        {
            if (!BookAwaySpot(held, info, left, At(), away, out var spotAt))
            {
                failures.Add(
                    what + ": no side of the edge keeps it the nearer offered point, unrefused"
                );
                yield break;
            }
            way = held.transform.InverseTransformDirection(spotAt - At());
        }
        var rest = Script(free).Position;
        yield return GripTo(free, 0f, 0.05f);
        yield return BookHandsInReach(
            held,
            left,
            () => At() + held.transform.TransformDirection(way),
            opens: true,
            what,
            failures,
            note
        );
        // Main hand, then free, at the free hand's press and at its judged read: what holds an arm off its animated
        // pose when the join does not settle (#288, #289 D3).
        if (driver != null)
            armShapes = new BodyShapes(c);
        void Chain(string moment)
        {
            if (driver == null)
                return;
            armShapeCount = armShapes.Collect(
                armShapeBuf,
                RigDriver.TryEyeRenderers(c, out var eyeAt) ? eyeAt : null
            );
            _ = LogArmChain(step, what + " " + moment + " main", c, driver, left);
            _ = LogArmChain(step, what + " " + moment + " free", c, driver, free);
        }
        Chain("press");
        yield return CloseBoneOn(free, null, () => At() + held.transform.TransformDirection(way));
        yield return WaitFor(() => LocalHold.TwoHand, 2f);
        yield return Wait(0.3f);
        bool posed = PoseOf(c).TwoHandHold;
        var grip = Vector3.zero;
        bool gripped = driver != null && driver.SecondGripItemLocal(out grip, out _);
        var own = info.BookPoint(BookHold.Edge, free);
        float spot = gripped ? Vector3.Distance(grip, own) : float.NaN;
        float Bone() => Vector3.Distance(DrawnHandBone(c, free), At());
        yield return WaitFor(() => Bone() <= BookOnPoint, 1f);
        float bone = Bone();
        Chain("judged");
        var ghost = default(BookGhostPeak);
        bool clear = ghost.Read(driver, free);
        var line = F(
            $"; join {away:0.00} m off: TwoHand {LocalHold.TwoHand}, pose TwoHandHold {posed}, grip {spot:0.000} m off the own edge, free bone {bone:0.000} m off it{BookGhostNote(ghost)}{BookReachAfterClose(c, driver, left)}"
        );
        note(line);
        if (!LocalHold.TwoHand || !posed || !gripped)
        {
            failures.Add(
                what
                    + ": the free hand did not join at its own edge"
                    + line
                    + "; "
                    + PhysicalInteraction.LastGripNote
            );
            yield return BookLetGo(free, rest);
            yield break;
        }
        if (spot > JoinSpotSlack)
            failures.Add(what + ": the join's grip is not the free hand's own edge" + line);
        if (clear && bone > BookOnPoint)
            failures.Add(what + ": the free hand bone is off its own edge" + line);
        // On its point the controller sits within reach (BookBeforeChest); a far join's controller is meant to sit
        // away from it, so its ghost is only noted.
        if (away == 0f && !clear)
            failures.Add(what + ": the free hand showed its ghost" + line);
        if (away == 0f)
            yield return ShotAt(
                $"vr-598-book-{SweepFileName(held.name)}-{(left ? "L" : "R")}-joined",
                (At() + held.transform.TransformPoint(info.HoldPivot(left))) * 0.5f
            );
        bookJoined = true;
    }

    /// <summary>Where the free hand bone goes <paramref name="away"/> metres (drawn) from its own edge's drawn hand
    /// point <paramref name="at"/>: the first of six ways (away from its controller first, then the drawn book's axes)
    /// that keeps its edge the nearer offered point and no refusal. The ring measures a book from the hand bone, so
    /// <paramref name="away"/> alone keeps it in reach.</summary>
    static bool BookAwaySpot(
        Item held,
        ItemHoldInfo info,
        bool left,
        Vector3 at,
        float away,
        out Vector3 target
    )
    {
        bool free = !left;
        var t = held.transform;
        var toController = VRRig.Instance.Hand(free).position - BoneNow(free);
        Span<Vector3> ways = stackalloc Vector3[6];
        ways[0] = toController.sqrMagnitude > 1e-6f ? -toController.normalized : t.right;
        ways[1] = t.right;
        ways[2] = -t.right;
        ways[3] = t.up;
        ways[4] = -t.up;
        ways[5] = -t.forward;
        foreach (var way in ways)
        {
            target = at + way * away;
            var local = t.InverseTransformPoint(HeldItemScale.FromVisual(held, target));
            if (
                info.BookSecondHold(local, left) == BookHold.Edge
                && !info.JoinRefusedAt(local, left, out _)
            )
                return true;
        }
        target = at;
        return false;
    }

    /// <summary>The free hand opens and goes back to <paramref name="rest"/>, or where it is.</summary>
    IEnumerator BookLetGo(bool free, Vector3? rest = null)
    {
        yield return GripTo(free, 0f, 0.05f);
        FreeTurn(free);
        if (rest.HasValue)
            yield return MoveTrack(free, rest.Value, 0.3f);
        yield return WaitFor(() => !LocalHold.TwoHand, 1f);
        yield return Wait(0.3f);
    }

    /// <summary>The book carried before the chest, the free hand joins at the tray (offered: the main hand holds the
    /// edge, re-aimed every frame), then the main hand opens: the book passes to the free hand, which keeps the tray
    /// (choice 1), its drawn bone within <see cref="BookOnPoint"/> of the driver's grip and its fist within it of the
    /// tray's seat (<see cref="BookGripNote"/>).</summary>
    IEnumerator BookTrayChange(
        Item held,
        ItemHoldInfo info,
        bool left,
        List<string> failures,
        Action<string> note
    )
    {
        var c = Character.localCharacter;
        bool to = !left;
        string what = F($"{held.name} {(left ? "left" : "right")} hand change on the tray");
        yield return BookBeforeChest(held, info, left, what, failures, note);
        yield return GripTo(to, 0f, 0.05f);
        Vector3 Tray() =>
            HeldItemScale.ToVisual(
                held,
                held.transform.TransformPoint(info.BookPoint(BookHold.Tray, to))
            );
        yield return BookHandsInReach(held, left, Tray, opens: false, what, failures, note);
        yield return CloseBoneOn(to, null, Tray);
        yield return WaitFor(() => LocalHold.TwoHand, 2f);
        if (!LocalHold.TwoHand)
        {
            failures.Add(
                what
                    + ": the free hand did not join at the tray; "
                    + PhysicalInteraction.LastGripNote
            );
            yield break;
        }
        yield return Wait(0.3f);
        note("; at the tray join" + BookReachAfterClose(c, AvatarPoseDriver.Of(c), left));
        yield return GripTo(left, 0f, 0.2f);
        yield return WaitFor(() => LocalHold.ItemInLeftHand == to, 1f);
        FreeTurn(left);
        if (LocalHold.ItemInLeftHand != to || !ReferenceEquals(HeldItem(), held))
        {
            failures.Add(what + ": the main hand opening did not hand the book over");
            yield break;
        }
        yield return WaitFor(() => LocalHold.GripChoice == 1, 1f);
        float Off() => Vector3.Distance(DrawnHandBone(c, to), HeldGripPoint(c, held, info, to));
        // A hand change carries the book free and welds it once it arrives (AvatarPoseDriver.TrackHandoff): till then
        // the drawn fist turns with the loose ragdoll hand, not the book, so the seat is judged once welded.
        var driver = AvatarPoseDriver.Of(c);
        yield return WaitFor(() => driver != null && driver.HandWelded(to, held), 2f);
        bool welded = driver != null && driver.HandWelded(to, held);
        yield return WaitFor(
            () =>
                Off() <= BookOnPoint
                && BookFistOff(c, driver, held, info, to, BookHold.Tray) <= BookOnPoint,
            2f
        );
        float off = Off();
        var line = F(
            $"; hand change: choice {LocalHold.GripChoice}, welded {welded}, new main bone {off:0.000} m off the driver's grip on the tray{BookGripNote(c, held, info, to, BookHold.Tray, out float fist)}"
        );
        note(line);
        if (LocalHold.GripChoice != 1)
            failures.Add(what + ": the new main hand did not keep the tray" + line);
        else if (off > BookOnPoint)
            failures.Add(what + ": the new main hand bone is off the tray" + line);
        else if (!(fist <= BookOnPoint))
            failures.Add(what + ": the new main fist is off the tray's seat" + line);
        yield return ShotAt(
            $"vr-598-book-{SweepFileName(held.name)}-{(left ? "L" : "R")}-changed",
            held.transform.TransformPoint(info.HoldPivot(to))
        );
        FreeTurn(to);
    }

    /// <summary>The free hand closes with its bone at <paramref name="local"/> (item frame, game size) on a book held
    /// on the tray: no join (no TwoHand, no pose TwoHandHold) and, with ui.affordance, <paramref name="expected"/>
    /// reported on that hand (CueLog's reason record: both refusals are haptic only or gated, so the record is what
    /// every press leaves).</summary>
    IEnumerator BookRefused(
        Item held,
        bool free,
        Vector3 local,
        DenyReason expected,
        string where,
        List<string> failures,
        Action<string> note
    )
    {
        var c = Character.localCharacter;
        string what = F($"{held.name} {(free ? "left" : "right")} free hand {where}");
        var rest = Script(free).Position;
        yield return GripTo(free, 0f, 0.05f);
        float mark = CueMark();
        yield return CloseBoneOn(
            free,
            null,
            () => HeldItemScale.ToVisual(held, held.transform.TransformPoint(local))
        );
        bool Reported()
        {
            ref var h = ref CueLog.Capture.Hand(free);
            return h.ReasonAt >= mark && h.Reason == expected;
        }
        bool joined = false;
        for (float end = Now + 0.8f; Now < end; )
        {
            joined |= LocalHold.TwoHand || PoseOf(c).TwoHandHold;
            yield return null;
        }
        bool reported = !Affordance.Enabled || Reported();
        ref var rec = ref CueLog.Capture.Hand(free);
        var got = rec.ReasonAt >= mark ? rec.Reason.ToString() : "none";
        note(F($"; {where}: joined {joined}, reason {got}"));
        if (joined)
            failures.Add(what + ": joined, should be refused");
        else if (!reported)
            failures.Add(
                $"{what}: reason {got}, expected {expected}; {PhysicalInteraction.LastGripNote}"
            );
        yield return BookLetGo(free, rest);
    }

    /// <summary>
    /// The Guidebook held by the <paramref name="left"/> hand's edge, first closed at the natural hold: its front cover
    /// as the left eye sees it (<see cref="GuidebookClosedView"/>, logged <c>[selftest] page-view Guidebook-closed
    /// &lt;hand&gt;</c>) at least master's own hand's share of the view (<see cref="MasterGuidebookCoverAngleRight"/>,
    /// <see cref="MasterGuidebookCoverAngleLeft"/>) and <see cref="MasterGuidebookCoverVisible"/> uncovered. Then opened by its trigger as vr.587 does (the use
    /// block lifted for it) and closed again the same way: the median over <see cref="GuidebookFrames"/> frame ends
    /// (<see cref="GuidebookEdgeMedian"/>) of the hand bone within <see cref="BookOnOpenEdge"/> of its hold on
    /// the open book's outer edge (<see cref="OffEdge"/>), unless the hand sat too near the eyes for the edge on
    /// most of those frames (<see cref="EdgeHoldMoved"/>, the count noted). Then at the natural hold
    /// (<see cref="HoldNaturally"/>, the page comparison pose on both builds, the free hand parked by
    /// <see cref="ParkFreeHand"/>): the hand at that edge point, the open centre no nearer the eyes
    /// than <c>BookPose.OpenNearest</c>, and the page as the left eye sees it (<see cref="PageView"/>, logged
    /// <c>[selftest] page-view Guidebook &lt;hand&gt;</c>) at least <see cref="MasterGuidebookPageAngle"/> of the view
    /// and <see cref="MasterGuidebookPageVisible"/> uncovered. While open it offers no
    /// second grip and refuses the free hand's press <c>Occupied</c> (<see cref="ItemHoldInfo.BookPosedAway"/>). Closed,
    /// it grows back to its own size over <c>BookPose.CloseSeconds</c> with no frame's step past the ease's steepest.
    /// </summary>
    IEnumerator BookGuidebookOpen(
        Guidebook book,
        ItemHoldInfo info,
        bool left,
        List<string> failures,
        Action<string> note
    )
    {
        string what = F($"Guidebook {(left ? "left" : "right")} open");
        // Closed first, at the natural hold: its front cover at least as large and as uncovered as master's. Entered as
        // vr.599 enters it, with no glance left from the pickup: the head back level on the heading the close on the
        // edge began with (HeadFrame builds the hold from it), then the natural hold settled before the measure's own.
        if (glanceHeading is { } heading)
            VRInput.HeadRotation = Quaternion.LookRotation(heading, Vector3.up);
        EndGlance();
        yield return HoldNaturally(left);
        yield return Wait(0.6f);
        yield return GuidebookClosedView(
            book,
            left,
            "the natural hold, closed, looking at the cover (vr.598)"
        );
        var closedDriver = AvatarPoseDriver.Of(Character.localCharacter);
        note(
            guidebookClosedNote
                + F(
                    $", turn share {Shown(closedDriver, left):0.00}, fist {BookFistOff(Character.localCharacter, closedDriver, book, info, left, BookHold.Edge):0.000} m off its edge seat"
                )
        );
        if (guidebookClosedWhy != null)
            failures.Add(F($"Guidebook {(left ? "left" : "right")} closed: ") + guidebookClosedWhy);
        if (PassportFeature.Settings == null || !PassportFeature.Settings.GuidebookAtHand.Value)
        {
            note("; open not judged: UI.Passport GuidebookAtHand is off");
            yield break;
        }
        // Up before the eyes on its own side, far enough that the edge hold keeps the hand on the page's edge (a hand
        // nearer than about 0.33 m comes off it, BookPose.ComputeHeld).
        HeadFrame(out var head, out var forward, out var right);
        yield return MoveTrack(
            left,
            head + forward * 0.35f + (left ? -right : right) * 0.15f + Vector3.down * 0.15f,
            0.3f
        );
        SelfTestInputPatch.BlockUse = false;
        yield return GripForUse(left);
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        yield return WaitFor(
            () => HandBook.OpenGuidebook() != null,
            GameTiming.Budget(GameTiming.UseSeconds(book), 1f)
        );
        Script(left).Trigger = 0f;
        if (HandBook.OpenGuidebook() == null)
        {
            failures.Add(what + ": the trigger did not open the guidebook");
            Script(left).TriggerTouch = false;
            SelfTestInputPatch.BlockUse = true;
            yield break;
        }
        LookAtHand(left);
        yield return GlanceSettled(1f);
        yield return Wait(0.3f);
        yield return GuidebookEdgeMedian(book, left);
        float off = guidebookEdgeOff;
        string moved = guidebookMoved;
        var line = F(
            $"; trigger open: hand bone {off:0.000} m off the open outer edge's hand point (median of {GuidebookFrames} frames at their end, pose gap {guidebookPoseGap:0.000} m, the hand too near the eyes for the edge on {guidebookMovedFrames} of {GuidebookFrames} frames)"
        );
        if (moved != null)
            line += " (" + moved + ", not judged)";
        note(line);
        if (moved == null && off > BookOnOpenEdge)
            failures.Add(what + ": the hand is not at the open guidebook's outer edge" + line);
        // Posed at the hand, the open book offers the free hand nothing (ItemHoldInfo.BookPosedAway): no second grip,
        // and a press even at its own edge is refused Occupied.
        bool offered =
            info.SecondGrip(left, out _)
            || info.SecondSpotWorld(left, GuidebookEdgeWorld(book, info, !left), out _);
        bool refused =
            info.JoinRefusedAt(info.BookPoint(BookHold.Edge, !left), left, out var openWhy)
            && openWhy == DenyReason.Occupied;
        note(F($"; open: second grip offered {offered}, own-edge press refused {openWhy}"));
        if (offered || !refused)
            failures.Add(
                F(
                    $"{what}: the open guidebook still takes a second hand (offered {offered}, refusal {openWhy})"
                )
            );
        yield return ShotAt(
            $"vr-598-book-{SweepFileName(book.name)}-{(left ? "L" : "R")}-open",
            book.bookTransform.position
        );
        // At the natural hold (HoldNaturally, ItemFront.ViewDistance before the eyes, where master's page is measured): the page at least as
        // large in the left eye's view and as uncovered as master's page above the hand, the hand still at its edge
        // and the centre no nearer than BookPose.OpenNearest.
        yield return HoldNaturally(left);
        yield return ParkFreeHand(left);
        yield return LookAtGuidebookPage(book);
        yield return Wait(0.3f);
        yield return GuidebookEdgeMedian(book, left);
        float natural = guidebookEdgeOff;
        // The spread is still opening up to 2.6 s after its trigger, its centre 0.005-0.011 m nearer (b66): read it at rest.
        float near = GuidebookCentreFromEyes(book);
        for (float still = 0f, end = Now + 3f; still < 0.3f && Now < end; )
        {
            yield return null;
            float now = GuidebookCentreFromEyes(book);
            bool rests = Mathf.Abs(now - near) < 0.001f;
            still = rests ? still + Time.unscaledDeltaTime : 0f;
            if (!rests)
                near = now;
        }
        // At a glance first, as master's share was read: logged, since part of it is where the page hangs. Then its size,
        // judged with the head facing it.
        GuidebookPageViewJudge(
            book,
            left,
            float.NaN,
            float.NaN,
            "the natural hold, at a glance (vr.598)",
            out var glance
        );
        note(glance);
        yield return LookAtGuidebookPage(book, exact: true);
        yield return Wait(0.3f);
        var why = GuidebookPageViewJudge(
            book,
            left,
            MasterGuidebookPageAngle,
            MasterGuidebookPageVisible,
            "the natural hold, looking at the page (vr.598)",
            out var view
        );
        var held = F(
            $"; at the natural hold: hand bone {natural:0.000} m off the open outer edge's hand point, centre {near:0.000} real m from the eyes (rig x{VRRig.Instance.Scale:0.000}), drawn at {HandBook.GuidebookScale(book):0.00} of its size{(guidebookMoved != null ? " (" + guidebookMoved + ")" : "")}{view}"
        );
        note(held);
        if (!(natural <= BookOnOpenEdge))
            failures.Add(
                what + ": at the natural hold the hand is not at the open outer edge" + held
            );
        if (!(near >= BookPose.OpenNearest - OpenNearestSlack))
            failures.Add(
                what + ": the open page came nearer the eyes than BookPose.OpenNearest" + held
            );
        if (why != null)
            failures.Add(what + ": " + why);
        if (PagesHidden(book, "the natural hold (vr.598)", out var pages) is { } hiddenWhy)
            failures.Add(what + ": " + hiddenWhy);
        note(pages);
        yield return ShotAt(
            $"vr-598-book-{SweepFileName(book.name)}-{(left ? "L" : "R")}-open-natural",
            book.bookTransform.position
        );
        // Closed by the trigger, held for the use time as the open was; read at each frame's end until it has grown
        // home (BookPose.CloseSeconds) and a little after.
        float from = HandBook.GuidebookScale(book);
        float rest = book.bookTransform.localScale.x / from;
        float last = from;
        float closedAt = float.NaN;
        float worstStep = 0f,
            worstAllowed = 0f;
        int jumps = 0;
        var endOfFrame = new WaitForEndOfFrame();
        Script(left).Trigger = 1f;
        float budget = GameTiming.Budget(GameTiming.UseSeconds(book), 1f);
        for (float end = Now + budget; Now < end; )
        {
            yield return endOfFrame;
            if (book == null || book.bookTransform == null)
                break;
            if (float.IsNaN(closedAt) && HandBook.OpenGuidebook() == null)
            {
                closedAt = Now;
                end = Now + BookPose.CloseSeconds + 0.25f;
                Script(left).Trigger = 0f;
            }
            // The size eases home over the game's close tween: no frame's step past the curve's steepest for that
            // frame (twice the average rate), with 25% for frame timing.
            float now = book.bookTransform.localScale.x / rest;
            float step = Mathf.Abs(now - last);
            float allowed =
                2.5f * Mathf.Abs(1f - from) * Time.deltaTime / BookPose.CloseSeconds + 0.005f;
            if (step - allowed > worstStep - worstAllowed)
            {
                worstStep = step;
                worstAllowed = allowed;
            }
            if (step > allowed)
                jumps++;
            last = now;
        }
        Script(left).Trigger = 0f;
        Script(left).TriggerTouch = false;
        SelfTestInputPatch.BlockUse = true;
        if (HandBook.OpenGuidebook() != null)
        {
            failures.Add(what + ": the second squeeze did not close the guidebook");
            yield break;
        }
        var closing = F(
            $"; close: drawn at {from:0.00} of its size, then {last:0.00} after {BookPose.CloseSeconds:0.00} s, largest one-frame step {worstStep:0.000} (allowed {worstAllowed:0.000}), {jumps} jumps"
        );
        note(closing);
        if (jumps > 0)
            failures.Add(what + ": the closing guidebook jumped in size" + closing);
        else if (!(Mathf.Abs(last - 1f) <= 0.01f))
            failures.Add(what + ": the closed guidebook did not grow back to its size" + closing);
    }

    /// <summary>The Guidebook joined at the free hand's own edge is opened by the main hand's trigger: the join lets go
    /// within <see cref="BookJoinDropSeconds"/> (PhysicalInteraction.DropPosedBookJoin: no TwoHand, no pose
    /// TwoHandHold, neither hand's action SecondHand), since the open book is posed away from the item hold
    /// (<see cref="ItemHoldInfo.BookPosedAway"/>). Then it is closed again.</summary>
    IEnumerator BookGuidebookJoinOpen(
        Guidebook book,
        bool left,
        List<string> failures,
        Action<string> note
    )
    {
        string what = F($"Guidebook {(left ? "left" : "right")} joined open");
        var c = Character.localCharacter;
        float budget = GameTiming.Budget(GameTiming.UseSeconds(book), 1f);
        SelfTestInputPatch.BlockUse = false;
        yield return GripForUse(left);
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        yield return WaitFor(() => book.isOpen, budget);
        Script(left).Trigger = 0f;
        if (!book.isOpen)
            failures.Add(what + ": the trigger did not open the guidebook with both hands on it");
        else
        {
            bool Dropped() =>
                !LocalHold.TwoHand
                && !PoseOf(c).TwoHandHold
                && PhysicalInteraction.HandAction(true) != GripPressAction.SecondHand
                && PhysicalInteraction.HandAction(false) != GripPressAction.SecondHand;
            yield return WaitFor(Dropped, BookJoinDropSeconds);
            var line = F(
                $"; joined open: TwoHand {LocalHold.TwoHand}, pose TwoHandHold {PoseOf(c).TwoHandHold}, actions L {PhysicalInteraction.HandAction(true)} R {PhysicalInteraction.HandAction(false)}"
            );
            note(line);
            if (!Dropped())
                failures.Add(what + ": the join outlasted the open" + line);
            Script(left).Trigger = 1f;
            yield return WaitFor(() => !book.isOpen, budget);
            Script(left).Trigger = 0f;
            if (book.isOpen)
                failures.Add(what + ": the second squeeze did not close the guidebook");
        }
        Script(left).TriggerTouch = false;
        SelfTestInputPatch.BlockUse = true;
        yield return Wait(0.5f);
    }

    /// <summary>A ghost gap at or under this (m) is none: the drawn hand reaches its controller, so its bone is
    /// judged.</summary>
    const float BookGhostNone = 0.001f;

    /// <summary>How far the book point before the chest may sit from its hand's shoulder, metres: inside the
    /// drawn arm's 0.60 m reach, so the drawn free hand can land on its point instead of a ghost.</summary>
    const float BookChestReach = 0.5f;

    /// <summary>The drawn arm's reach in a two-hand hold, metres (ArmReach.DrawnOnRagdoll): a tracked hand bone past it
    /// from its shoulder shows the ghost instead of the drawn hand.</summary>
    const float BookTwoHandReach = 0.6f;

    /// <summary>The share of the way to the centred pose each reach carry of <see cref="BookHandsInReach"/> goes: the
    /// body follows the hands, so a full carry overshot (#269).</summary>
    const float BookCarryGain = 0.5f;

    /// <summary>The chest this near the look (degrees) counts as square to it.</summary>
    const float BookChestSquare = 10f;

    /// <summary>The chest this far off the look (degrees) is turned, and the book is carried again: the free hand's reach
    /// alone leaves it 5-20 off.</summary>
    const float BookChestTurned = 30f;

    /// <summary>Most carries <see cref="BookHandsInReach"/> makes: a part-way carry needs more of them.</summary>
    const int BookReachCarries = 5;

    /// <summary>Most seconds <see cref="BookHandsInReach"/> waits for the shoulders to stop before its read.</summary>
    const float BookShoulderSettle = 2f;

    /// <summary>How far before the shoulders' middle <see cref="BookBeforeChest"/> carries the book, metres: near enough
    /// that a Book of Bones opened at drawn size 1 keeps both edges within <see cref="BookChestReach"/>.</summary>
    const float BookChestAhead = 0.25f;

    /// <summary>Frames <see cref="GuidebookEdgeMedian"/> reads.</summary>
    const int GuidebookFrames = 10;

    /// <summary>The last <see cref="GuidebookEdgeMedian"/>: the hand bone off the open outer edge and
    /// <c>bookTransform</c> off <c>HandBook.GuidebookTarget</c> (medians, m), the frames the hand sat too near the eyes
    /// for the edge, moving the
    /// book on, and its move when that was most of them (or null).</summary>
    float guidebookEdgeOff,
        guidebookPoseGap;
    int guidebookMovedFrames;
    string guidebookMoved;

    /// <summary>The <see cref="GuidebookEdgeMedian"/> frames' <c>bookTransform</c> position and the pose
    /// (<c>HandBook.GuidebookTarget</c>) read in the same phase, world, each the per-axis median (vr.587's follow); NaN
    /// when no frame was read, or for the pose when no frame was posed, so a judge on them fails.</summary>
    Vector3 guidebookAt,
        guidebookWant;

    /// <summary>A hand's worst ghost gap over the frames read (AvatarPoseDriver.ReachGap: the arm's shortfall, with
    /// DrawnHands.Miss in it), with that frame's controller bone distance from the ghost's shoulder
    /// (<see cref="ReachShoulder"/>) and reach, and how many frames showed a ghost. A two-hand hold draws both hands on
    /// the ragdoll arm, which ends 0.60 m from the shoulder; past it the ghost shows the hand, and the drawn bone is not
    /// where the hold put it.</summary>
    struct BookGhostPeak
    {
        public float Gap;
        public float Far;
        public float Arm;
        public int Frames;

        /// <summary>Reads this frame; true when the hand shows no ghost (or it is unmeasured), so its bone is
        /// judged.</summary>
        public bool Read(AvatarPoseDriver driver, bool hand)
        {
            if (
                driver == null
                || !driver.ReachGap(
                    hand,
                    out float gap,
                    out var shoulder,
                    out var bone,
                    out float arm
                )
            )
                return true;
            if (gap > Gap)
            {
                Gap = gap;
                Far = Vector3.Distance(shoulder + driver.BodyToHead(), bone);
                Arm = arm;
            }
            if (gap <= BookGhostNone)
                return true;
            Frames++;
            return false;
        }
    }

    /// <summary>The worst ghost frame of <paramref name="ghost"/> for a note; empty when no frame showed one.</summary>
    static string BookGhostNote(BookGhostPeak ghost) =>
        ghost.Frames == 0
            ? ""
            : F(
                $" (ghost on {ghost.Frames} frames, worst gap {ghost.Gap:0.000} m with the controller bone {ghost.Far:0.00} m from the shoulder, reach {ghost.Arm:0.00} m: the drawn free hand out of reach)"
            );

    /// <summary>Waits until both shoulders, as the ghost judges reach (<see cref="ReachShoulder"/>), have stayed within
    /// 0.01 m for 0.3 s, at most <paramref name="seconds"/>; <paramref name="done"/> gets the seconds it took, or -1
    /// when they were still moving.</summary>
    static IEnumerator ShouldersStill(
        Character c,
        AvatarPoseDriver driver,
        float seconds,
        Action<float> done
    )
    {
        float start = Now,
            since = Now;
        var l = ReachShoulder(c, driver, true);
        var r = ReachShoulder(c, driver, false);
        while (Now - start < seconds)
        {
            yield return null;
            var nl = ReachShoulder(c, driver, true);
            var nr = ReachShoulder(c, driver, false);
            if (Vector3.Distance(nl, l) > 0.01f || Vector3.Distance(nr, r) > 0.01f)
            {
                l = nl;
                r = nr;
                since = Now;
            }
            else if (Now - since >= 0.3f)
            {
                done(Now - start);
                yield break;
            }
        }
        done(-1f);
    }

    /// <summary>A level direction's heading, degrees about world up from +z.</summary>
    static float Yaw(Vector3 dir) => Vector3.SignedAngle(Vector3.forward, Flat(dir), Vector3.up);

    /// <summary>What a step can leave in the body that the next step's settle does not reset, for a log line: vr.594
    /// failed only right after vr.598 (#269, #257), its stand-in 0.036-0.052 m off its held pose. Logged at vr.598's
    /// end and at vr.594's start, so a run that has both shows what differs.</summary>
    static string BodyCarryOver(Character c)
    {
        var driver = c != null ? AvatarPoseDriver.Of(c) : null;
        var rig = VRRig.Instance;
        if (c == null || driver == null || rig == null || rig.Head == null)
            return "no character, driver or rig";
        var head = rig.Head;
        var line = ReachShoulder(c, driver, false) - ReachShoulder(c, driver, true);
        line.y = 0f;
        var gap = driver.BodyToHead();
        var torso = c.refs.ragdoll.partDict.TryGetValue(BodypartType.Torso, out var t) ? t : null;
        return F(
            $"head yaw {Yaw(head.forward):0}, shoulder facing yaw {Yaw(Vector3.Cross(line, Vector3.up)):0}, torso yaw {(torso != null ? Yaw(torso.transform.forward) : float.NaN):0}, body to head {gap.magnitude:0.000} m ({gap.x:0.000}, {gap.y:0.000}, {gap.z:0.000}), shoulders from the head {Vector3.Distance(ReachShoulder(c, driver, true), head.position):0.000} / {Vector3.Distance(ReachShoulder(c, driver, false), head.position):0.000} m (L/R), held {(c.data.currentItem != null ? c.data.currentItem.name : "nothing")}, two-hand {LocalHold.TwoHand}, grip choice {LocalHold.GripChoice}, held released {driver.HeldReleased}, hips {Vector3.Distance(c.Center, head.position):0.000} m from the head"
        );
    }

    /// <summary>The <paramref name="hand"/>'s shoulder as the ghost judges reach (AvatarPoseDriver.ReachGap: the
    /// physics shoulder moved by the body-to-head gap), else the ragdoll's.</summary>
    static Vector3 ReachShoulder(Character c, AvatarPoseDriver driver, bool hand) =>
        driver != null && driver.ReachGap(hand, out _, out var shoulder, out _, out _)
            ? shoulder + driver.BodyToHead()
            : WornShoulder(c, hand);

    /// <summary>The clause note on what the bone was measured against: the driver's grip (HeldGripBone) off
    /// <c>HoldPivot</c>, which the front turn about the fist moves it off, and the turn's kept share; and
    /// <paramref name="fist"/>, the drawn fist off the <paramref name="hold"/>'s seat (<see cref="BookFistOff"/>).</summary>
    static string BookGripNote(
        Character c,
        Item held,
        ItemHoldInfo info,
        bool left,
        BookHold hold,
        out float fist
    )
    {
        var driver = AvatarPoseDriver.Of(c);
        var pivot = held.transform.TransformPoint(info.HoldPivot(left));
        string grip =
            driver != null && driver.HeldGripBone(left, out var bone)
                ? F($"HeldGripBone {Vector3.Distance(bone, pivot):0.000} m off HoldPivot")
                : "no HeldGripBone: against HoldPivot";
        float share =
            driver != null && driver.HeldGuard(left, out float kept, out _, out _)
                ? kept
                : float.NaN;
        fist = BookFistOff(c, driver, held, info, left, hold);
        return F($" ({grip}, turn share {share:0.00}, fist {fist:0.000} m off the {hold} seat)");
    }

    /// <summary>The front-turn share the driver's hold shows the <paramref name="left"/> hand now; NaN when the guard
    /// never measured one, which fails the share clauses.</summary>
    static float Shown(AvatarPoseDriver driver, bool left) =>
        driver != null && driver.HeldGuard(left, out float share, out _, out _) ? share : float.NaN;

    /// <summary>The drawn <paramref name="left"/> fist (the controller origin, the front turn's pivot) off the seat
    /// the book's live <paramref name="hold"/> gives it: FistOnGrip of <c>BookPoint</c> and <c>BookRotFor</c>, item
    /// frame. Infinite when unmeasured, so it fails.</summary>
    static float BookFistOff(
        Character c,
        AvatarPoseDriver driver,
        Item held,
        ItemHoldInfo info,
        bool left,
        BookHold hold,
        Vector3 step = default
    )
    {
        var rig = HandRig.Built(left);
        if (driver == null || rig == null)
            return float.PositiveInfinity;
        var want = held.transform.TransformPoint(
            FistOnGrip(info.BookPoint(hold, left), info.BookRotFor(hold, left), rig)
        );
        var fist = DrawnFist(c, driver, left);
        // FistOnGrip is linear in the grip point, so last frame's seat is this one less the point's step.
        return Mathf.Min(
            Vector3.Distance(fist, want),
            Vector3.Distance(fist, want - held.transform.TransformVector(step))
        );
    }

    /// <summary>
    /// The book held in the <paramref name="left"/> hand turned level so its two edge hand points run along the
    /// shoulder line, then carried so the main point and the free point fully opened (on the Book of Bones, opened in
    /// both hands, the free edge spreads <see cref="BookOpenGrowth"/> from the main hand, TwoHandPose's holdFirst) sit
    /// either side of the chest, <see cref="BookChestAhead"/> before it: the main point, the free point and the free point opened each within reach of its own hand's
    /// shoulder (<see cref="BookChestReach"/>, a failure past it), whichever way the hold lays the book. Posed again
    /// after looking at the free point, as the join's close does: the head turns to it and the body, whose shoulders
    /// the ghost judges reach from, follows (a free point 0.43 m from its shoulder here was 0.75 m at the join).
    /// </summary>
    IEnumerator BookBeforeChest(
        Item held,
        ItemHoldInfo info,
        bool left,
        string what,
        List<string> failures,
        Action<string> note
    )
    {
        var c = Character.localCharacter;
        var driver = AvatarPoseDriver.Of(c);
        var rig = VRRig.Instance;
        bool free = !left;
        Vector3 Point(bool hand) =>
            HeldItemScale.ToVisual(
                held,
                held.transform.TransformPoint(info.BookPoint(BookHold.Edge, hand))
            );
        Vector3 Shoulder(bool hand) => ReachShoulder(c, driver, hand);
        // Only the Book of Bones is opened in both hands; the joined Guidebook lets go as it opens.
        var growth =
            held.GetComponentInChildren<Action_BookOfBonesAnim>(true) != null
                ? BookOpenGrowth(held, left)
                : Vector3.zero;
        Vector3 Opened() =>
            Point(free) + held.transform.TransformVector(growth) * HeldItemScale.Factor(held);
        float main = 0f,
            other = 0f,
            opened = 0f;
        for (int pass = 0; pass < 3; pass++)
        {
            // Looking where the book goes first, then where the join will look: the body follows the head.
            var level = Shoulder(false) - Shoulder(true);
            level.y = 0f;
            var ahead =
                level.sqrMagnitude > 1e-4f
                    ? Vector3.Cross(level, Vector3.up).normalized
                    : Flat(rig.Head.forward);
            LookAtPoint(
                pass == 0
                    ? (Shoulder(true) + Shoulder(false)) * 0.5f + ahead * BookChestAhead
                    : Point(free)
            );
            yield return GlanceSettled(1f);
            yield return Wait(0.3f);
            yield return TurnBookAlong(
                left,
                Point(free) - Point(left),
                Shoulder(free) - Shoulder(left)
            );
            level = Shoulder(false) - Shoulder(true);
            level.y = 0f;
            if (level.sqrMagnitude > 1e-4f)
                ahead = Vector3.Cross(level, Vector3.up).normalized;
            var chest = (Shoulder(true) + Shoulder(false)) * 0.5f + ahead * BookChestAhead;
            // The main point and the opened free point about the chest, each as far out: the open spreads the free edge
            // on (at drawn size 1 by 0.34 m), and centring on the closed and open free points' mean left the opened
            // point 0.17 m farther out than the main one (0.51 m from its shoulder).
            var lift = (Point(left) + Opened()) * 0.5f - BoneNow(left);
            yield return MoveTo(left, () => ControllerFor(left, chest - lift), 0.4f);
            yield return Wait(0.3f);
            // The ghost judges the tracked bone, not the drawn book point.
            main = Vector3.Distance(BoneNow(left), Shoulder(left));
            other = Vector3.Distance(Point(free), Shoulder(free));
            opened = Vector3.Distance(Opened(), Shoulder(free));
            if (pass > 0 && Mathf.Max(main, Mathf.Max(other, opened)) <= BookChestReach)
                break;
        }
        var reach = F(
            $"; before the chest: main bone {main:0.00} m, free point {other:0.00} m ({opened:0.00} m opened) from their shoulders"
        );
        note(reach);
        if (!(Mathf.Max(main, Mathf.Max(other, opened)) <= BookChestReach))
            failures.Add(
                what + F($": a book point before the chest is over {BookChestReach:0.00} m") + reach
            );
    }

    /// <summary>The book in the <paramref name="left"/> hand turned about world up, with its controller, until the level
    /// line <paramref name="across"/> (from this hand's point to the other's) runs along <paramref name="line"/>.</summary>
    IEnumerator TurnBookAlong(bool left, Vector3 across, Vector3 line)
    {
        across.y = 0f;
        line.y = 0f;
        if (across.sqrMagnitude <= 1e-4f || line.sqrMagnitude <= 1e-4f)
            yield break;
        var yaw = Quaternion.AngleAxis(Vector3.SignedAngle(across, line, Vector3.up), Vector3.up);
        var o = VRRig.Instance.Origin.rotation;
        HoldTurn(left, Quaternion.Inverse(o) * yaw * o * Script(left).Rotation);
        yield return Wait(0.3f);
    }

    /// <summary>
    /// The free hand of a book held in the <paramref name="left"/> hand brought open onto <paramref name="aim"/> while
    /// looking down straight ahead (round 8: a look at the free point turned the body away from the main hand), the head and body settled, then both tracked bones judged from their shoulders as the ghost judges
    /// reach (<see cref="ReachShoulder"/>), the free one also where a Book of Bones' open carries it
    /// (<see cref="BookOpenGrowth"/>): each within <see cref="BookChestReach"/>, a failure past it. The body follows a
    /// turned head, so a book posed within reach before the chest sat 0.71-0.84 m from a shoulder once the free hand
    /// reached for its point (run 5): while over, the book is carried again so both bones and the opened point sit
    /// about the chest (<see cref="BookChestAhead"/> along the look), <see cref="BookCarryGain"/> of the way each time, up to <see cref="BookReachCarries"/> times, the free hand following its point. Each carry first brings a
    /// turned chest back to the look (<see cref="ChestToLook"/>) and turns the book square to it: where the body had turned a quarter round since the book was laid along them, one
    /// hand's point stayed 0.23 m or more farther out than the other's and the carries settled at 0.53-0.62 m (5 of 100
    /// joins at rig x0.911, none of 62 at x1.031; why the body turns so at that scale is open, #288). Only a
    /// step that <paramref name="opens"/> the book in both hands adds the open's growth: the tray hand change never
    /// opens it, and the growth on its tray left the opened point over reach on every pass (run 6: 0.53-0.61 m). The
    /// pass with the nearest worst hand is kept: a later carry that ended farther (run 6: a left bone 0.93-1.09 m after
    /// three) goes back to it, the main hand to its place and turn there, and the note says so. Each pass is logged.
    /// </summary>
    IEnumerator BookHandsInReach(
        Item held,
        bool left,
        Func<Vector3> aim,
        bool opens,
        string what,
        List<string> failures,
        Action<string> note
    )
    {
        var c = Character.localCharacter;
        var driver = AvatarPoseDriver.Of(c);
        bool free = !left;
        var growth =
            opens && held.GetComponentInChildren<Action_BookOfBonesAnim>(true) != null
                ? BookOpenGrowth(held, left)
                : Vector3.zero;
        Vector3 Shoulder(bool hand) => ReachShoulder(c, driver, hand);
        Vector3 Opened() =>
            BoneNow(free) + held.transform.TransformVector(growth) * HeldItemScale.Factor(held);
        float main = 0f,
            other = 0f,
            opened = 0f;
        float best = float.PositiveInfinity;
        var bestMain = Script(left).Position;
        var bestTurn = Script(left).Rotation;
        int bestPass = 0;
        int passes = 0;
        // The way the step faces, the same on every pass.
        var ahead =
            VRRig.Instance.Origin.rotation
            * (glanceHeading ?? Flat(VRInput.HeadRotation * Vector3.forward));
        // Any pass with the chest on the look is nearer than one with it turned.
        float Score() =>
            Mathf.Max(main, Mathf.Max(other, opened))
            + (ChestOff(c, ahead) > BookChestTurned ? 1f : 0f);
        IEnumerator Reach()
        {
            // Looking down straight ahead, at the hands' height: a look off to one side turned the body after it, and
            // each carry then went where the shoulders had been (run 7: a bone 0.24 m, then 1.13 m from its shoulder over
            // the passes). The hands' middle is no such side either: the scout's shoulders sit 0.37 m behind its eyes, so
            // a book before them is under or behind the head, and the look at it went from 70 degrees on one side to 70
            // on the other between passes, the chest after it (#269). The torso then settles on both hands.
            var eye = VRRig.Instance.Head.position;
            var below = eye + ahead * 0.5f;
            below.y = Mathf.Min(eye.y, (BoneNow(left).y + aim().y) * 0.5f);
            LookAtPoint(below);
            yield return GlanceSettled(1f);
            yield return MoveTo(free, () => ControllerFor(free, aim()), CloseApproach);
            yield return Wait(0.3f);
            // Read from the shoulders once they have stopped moving: the body turns and leans after the hands and the
            // head, and a read 0.6 s after the reach took shoulders still on their way (#269).
            float still = 0f;
            yield return ShouldersStill(c, driver, BookShoulderSettle, t => still = t);
            main = Vector3.Distance(BoneNow(left), Shoulder(left));
            other = Vector3.Distance(BoneNow(free), Shoulder(free));
            opened = Vector3.Distance(Opened(), Shoulder(free));
            var line = Shoulder(false) - Shoulder(true);
            line.y = 0f;
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] vr.598 reach {what} pass {passes}: main bone {main:0.00} m, free bone {other:0.00} m ({opened:0.00} m opened) from their shoulders; shoulders {(still >= 0f ? $"still after {still:0.00} s" : $"still moving after {BookShoulderSettle:0.0} s")}, facing yaw {Yaw(Vector3.Cross(line, Vector3.up)):0}, head yaw {Yaw(VRRig.Instance.Head.forward):0}, body to head {(driver != null ? driver.BodyToHead().magnitude : -1f):0.000} m"
                )
            );
        }
        for (; ; passes++)
        {
            yield return Reach();
            float worst = Mathf.Max(main, Mathf.Max(other, opened));
            if (Score() < best)
            {
                best = Score();
                bestMain = Script(left).Position;
                bestTurn = Script(left).Rotation;
                bestPass = passes;
            }
            // Within reach of a turned chest is no place to grip from: vr.628 stepped off one 75 degrees round, and the
            // main hand slid 0.121 m (limit 0.12).
            if (
                (worst <= BookChestReach && ChestOff(c, ahead) <= BookChestTurned)
                || passes == BookReachCarries
            )
                break;
            bool turned = ChestOff(c, ahead) > BookChestSquare;
            if (turned)
                yield return ChestToLook(c, left, ahead);
            yield return TurnBookAlong(
                left,
                aim() - BoneNow(left),
                // Square to the look, not along the shoulders: the chest follows the hands, so a book laid along a
                // turned chest kept it turned.
                Vector3.Cross(Vector3.up, ahead) * (left ? 1f : -1f)
            );
            var chest = (Shoulder(true) + Shoulder(false)) * 0.5f + ahead * BookChestAhead;
            // The free hand still waits where the book was before the turn: its point is read off the book.
            var lift = (aim() + Opened() - BoneNow(free) - BoneNow(left)) * 0.5f;
            // Part of the way only (#269): the body turns after the carried hands, so a full carry overshot and the
            // passes swung between the bones in reach with the opened point out and the opened point in reach with
            // the bones out (0.33/0.36/0.54 m, then 0.52/0.61/0.40 m, every Book of Bones join).
            var bone = BoneNow(left);
            // From a chest just squared, the hands ahead of it, the whole way.
            var to = bone + (chest - lift - bone) * (turned ? 1f : BookCarryGain);
            yield return MoveTo(left, () => ControllerFor(left, to), 0.4f);
        }
        string carried = F($"the book carried again {passes} time(s)");
        if (Score() > best + 0.01f)
        {
            // The carries went the wrong way: back to the nearest pass, the main hand at its place and turn there, the
            // free hand on its point again.
            HoldTurn(left, bestTurn);
            yield return MoveTrack(left, bestMain, 0.4f);
            yield return Reach();
            carried += F($", then back to pass {bestPass}");
        }
        var reach = F(
            $"; before the grip closes: main bone {main:0.00} m, free bone {other:0.00} m ({opened:0.00} m opened) from their shoulders, the chest {ChestOff(c, ahead):0} degrees off the look, {carried}"
        );
        note(reach);
        if (!(Mathf.Max(main, Mathf.Max(other, opened)) <= BookChestReach))
            failures.Add(
                what
                    + F(
                        $": a hand before the grip closes is over {BookChestReach:0.00} m from its shoulder"
                    )
                    + reach
            );
    }

    /// <summary>How far the chest faces off <paramref name="ahead"/>, degrees.</summary>
    static float ChestOff(Character c, Vector3 ahead) =>
        Mathf.Abs(Mathf.DeltaAngle(RigDriver.BodyHeading(c, 0f), Yaw(ahead)));

    /// <summary>Both hands held out ahead, the book in the <paramref name="left"/> one, until the chest faces
    /// <paramref name="ahead"/>: a chest follows extended hands only, so one left turned by the last grip stayed up to 75
    /// degrees off, and no carry before it brought both hands near their shoulders (#269).</summary>
    IEnumerator ChestToLook(Character c, bool left, Vector3 ahead)
    {
        var eye = VRRig.Instance.Head.position;
        Vector3 Before(bool hand) =>
            eye
            + ahead * 0.4f
            + Vector3.Cross(Vector3.up, ahead) * (hand ? -0.2f : 0.2f)
            + Vector3.down * 0.35f;
        yield return MoveTo(left, () => Before(left), 0.3f);
        yield return MoveTo(!left, () => Before(!left), 0.3f);
        yield return WaitFor(() => ChestOff(c, ahead) <= BookChestSquare, 1.5f);
    }

    /// <summary>Both tracked bones' distances from their shoulders once the grip has closed (the close looks at the
    /// free point, so the body may have turned since <see cref="BookHandsInReach"/> judged them): noted, not judged,
    /// round 8.</summary>
    static string BookReachAfterClose(Character c, AvatarPoseDriver driver, bool left) =>
        F(
            $", after the close main bone {Vector3.Distance(BoneNow(left), ReachShoulder(c, driver, left)):0.00} m and free bone {Vector3.Distance(BoneNow(!left), ReachShoulder(c, driver, !left)):0.00} m from their shoulders"
        );

    /// <summary>How far a full open moves the free edge of a book held in the <paramref name="left"/> hand's edge
    /// away from the main edge, item frame, game size (Core <see cref="BookGripEntry"/>'s open and closed edges); zero
    /// for no table entry.</summary>
    static Vector3 BookOpenGrowth(Item held, bool left)
    {
        if (!BookGrip.TryGet(held.name, out var entry))
            return Vector3.zero;
        // OpenRight and OpenLeft are the open centre less each edge: open right less open left is their difference.
        var growth = (entry.OpenRight - entry.OpenLeft) - (entry.ClosedLeft - entry.ClosedRight);
        return (left ? -growth : growth).U();
    }

    /// <summary>
    /// The open Guidebook in the <paramref name="left"/> hand read for <see cref="GuidebookFrames"/> frames, each at
    /// its end, when HandBook's before-render pose (PoseGuidebook) and the controller it read stand as rendered: the
    /// hand bone (<see cref="BoneNow"/>) off its hold on the open outer edge (<see cref="OffEdge"/>) and
    /// <c>bookTransform</c> off <c>HandBook.GuidebookTarget</c>, as medians, so one frame read in another phase
    /// decides nothing (vr.587, vr.598).
    /// </summary>
    IEnumerator GuidebookEdgeMedian(Guidebook book, bool left)
    {
        var rig = VRRig.Instance;
        var edges = new float[GuidebookFrames];
        var gaps = new float[GuidebookFrames];
        var ats = new Vector3[GuidebookFrames];
        var wants = new Vector3[GuidebookFrames];
        int posedFrames = 0;
        var endOfFrame = new WaitForEndOfFrame();
        string moved = null;
        int n = 0,
            movedFrames = 0;
        while (n < GuidebookFrames && book != null && book.bookTransform != null)
        {
            yield return endOfFrame;
            if (book == null || book.bookTransform == null)
                break;
            var at = book.bookTransform.position;
            ats[n] = at;
            bool posed = HandBook.GuidebookTarget(rig, left, book, out var want, out _);
            if (posed)
                wants[posedFrames++] = want;
            gaps[n] = posed ? Vector3.Distance(at, want) : float.PositiveInfinity;
            edges[n] = GuidebookPage(book, pageCorners)
                ? OffEdge(BoneNow(left), pageCorners, left)
                : float.PositiveInfinity;
            var why = EdgeHoldMoved(rig, left, false);
            if (why != null)
            {
                moved = why;
                movedFrames++;
            }
            n++;
        }
        guidebookAt = MedianPoint(ats, n);
        guidebookWant = MedianPoint(wants, posedFrames);
        guidebookEdgeOff = n > 0 ? ReadableText.Median(edges, n) : float.PositiveInfinity;
        guidebookPoseGap = n > 0 ? ReadableText.Median(gaps, n) : float.PositiveInfinity;
        guidebookMovedFrames = movedFrames;
        // Only a move on most frames waives the median: one frame's move cannot.
        guidebookMoved = movedFrames * 2 > n ? F($"{moved} on {movedFrames} of {n} frames") : null;
    }

    /// <summary>The per-axis median of the first <paramref name="count"/> <paramref name="points"/>; NaN for none.</summary>
    static Vector3 MedianPoint(Vector3[] points, int count)
    {
        if (count <= 0)
            return new Vector3(float.NaN, float.NaN, float.NaN);
        var axis = new float[count];
        var m = Vector3.zero;
        for (int a = 0; a < 3; a++)
        {
            for (int i = 0; i < count; i++)
                axis[i] = points[i][a];
            m[a] = ReadableText.Median(axis, count);
        }
        return m;
    }

    /// <summary>Where the <paramref name="left"/> hand would take the open Guidebook's edge as drawn: <c>BookPose.OpenEdgeGap</c> past its outer edge and <c>BookPose.OpenEdgeDrop</c> of
    /// the half height below its live open centre (<c>ItemHoldInfo.BookCentreInBook</c>), in <c>bookTransform</c>'s
    /// frame as HandBook posed and scaled it.</summary>
    static Vector3 GuidebookEdgeWorld(Guidebook book, ItemHoldInfo info, bool left)
    {
        var t = book.bookTransform;
        var centre = info.BookCentreInBook(out var c) ? c : GuidebookPageCentre;
        var half = BookGrip.TryGet(book.name, out var entry)
            ? new Vector2(entry.HalfSize.X, entry.HalfSize.Y)
            : GuidebookPageHalf;
        var scale = t.lossyScale;
        float w = half.x * scale.x + BookPose.OpenEdgeGap * VRRig.Instance.Scale;
        float v = BookPose.OpenEdgeDrop * half.y * scale.y;
        return t.TransformPoint(centre) + t.rotation * new Vector3(left ? -w : w, -v, 0f);
    }

    /// <summary>How far the <paramref name="bone"/> of the holding hand is from where it holds a page
    /// (<paramref name="corners"/> as <c>RectTransform.GetWorldCorners</c> gives them): its drawn wrist
    /// (<c>BookPose.DrawnWrist</c> thick) against the page's outer edge, neither over it (#377) nor off it.</summary>
    static float OffEdge(Vector3 bone, Vector3[] corners, bool left) =>
        Mathf.Abs(
            BodyZones.SegmentDistance(
                bone.N(),
                (left ? corners[0] : corners[3]).N(),
                (left ? corners[1] : corners[2]).N()
            ) - BookPose.DrawnWrist
        );

    /// <summary>The open Guidebook's page centre's distance from the eyes (<c>VRRig.Head</c>), real metres (world over
    /// <c>VRRig.Scale</c>): no nearer than <c>BookPose.OpenNearest</c>, a reading distance (HandBook draws a smaller book
    /// for a hand held in, #288). Of the page as the other reads take it (<see cref="GuidebookPage"/>): a centre from this
    /// step's own book anchors could be left over from the opening, and read 0.239 of a page 0.250 out.</summary>
    static float GuidebookCentreFromEyes(Guidebook book) =>
        GuidebookPage(book, pageCorners)
            ? Vector3.Distance(
                (pageCorners[0] + pageCorners[2]) * 0.5f,
                VRRig.Instance.Head.position
            ) / VRRig.Instance.Scale
            : float.NaN;

    /// <summary>Most the open page's centre may come nearer the eyes than <c>BookPose.OpenNearest</c>, metres: the
    /// head and the hand move between the pose and the read.</summary>
    const float OpenNearestSlack = 0.01f;

    /// <summary>
    /// Why the <c>HandBook.TryPose</c> pose does not put the hand (<c>HandBook.HoldPoint</c>) on its outer edge (Core
    /// <c>BookPose.ComputeHeld</c>, <see cref="OffEdge"/>), or null. Only a page posed at its smallest (<c>BookPose.MinOpenScale</c>) is excused: a hand
    /// nearer the eyes than that page needs (about 0.3 m) leaves the edge (documented, accepted); at any larger scale
    /// the pose puts the hand on the edge, so a miss there is judged.
    /// </summary>
    static string EdgeHoldMoved(VRRig rig, bool left, bool passport)
    {
        if (!HandBook.TryPose(rig, left, passport, out var pose, out var rot, out float scale))
            return "no pose";
        // Only the smallest page lets the hand leave its edge: anything else off the edge is judged, not excused.
        if (scale > BookPose.MinOpenScale + 1e-3f)
            return null;
        var drawn = HandBook.HalfExtents(passport);
        float now = passport
            ? HandBook.PassportScale
            : HandBook.GuidebookScale(HandBook.OpenGuidebook());
        var half = now > 1e-4f ? drawn / now : drawn;
        var across = rot * new Vector3(half.x * scale, 0f, 0f);
        var up = rot * new Vector3(0f, half.y * scale, 0f);
        float shift = OffEdge(
            HandBook.HoldPoint(rig, left),
            new[]
            {
                pose - across - up,
                pose - across + up,
                pose + across + up,
                pose + across - up,
            },
            left
        );
        return shift > 0.02f
            ? F($"the hand too near the eyes for the edge: the pose's edge {shift:0.000} m off it")
            : null;
    }
}
