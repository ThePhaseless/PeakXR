using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Interact.Physical;
using PeakXR.UI.Affordances;
using PeakXR.UI.Passport;
using PeakXR.VR;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>vr.598: the book grips (Core <see cref="BookGrip"/>, #221, #185): the Book of Bones and the Guidebook held
/// by their outer edges or on the tray, in each hand, live while the book opens. Every distance is measured from the
/// hand bone, against the point the hold puts that bone (<c>ItemHoldInfo.BookPoint</c>: the edge or tray plus the
/// seated fist), never against the bare edge, which the bone sits 0.08 m outside of (<see cref="BookGrip.EdgeInset"/>).</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Most a hand bone may sit off its live book point, metres.</summary>
    const float BookOnPoint = 0.03f;

    /// <summary>Most the hand bone may sit off the outer-edge hand point of a book or canvas posed at the hand
    /// (HandBook), metres.</summary>
    const float BookOnOpenEdge = 0.05f;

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

    /// <summary>Most the open centre may sit off the two live edges' midpoint at the end of the open, metres.</summary>
    const float BookCentreSlack = 0.05f;

    /// <summary>Most the weld's <c>connectedAnchor</c> may end off its value before the open, once the book closed
    /// again, metres: the follow writes past 0.002 m only (ArmReach.AnchorStep).</summary>
    const float BookWeldBack = 0.003f;

    /// <summary>How long an open is sampled, seconds: BookOfBonesOpen runs 1.98 s.</summary>
    const float BookOpenSeconds = 2.2f;

    /// <summary>Least the free edge must travel in the item frame over the open, metres (about 0.2 measured): less, and
    /// the clauses ran on a book that never opened or on static points.</summary>
    const float BookMinTravel = 0.1f;

    /// <summary>
    /// vr.598, with no use reaching the game (<see cref="SelfTestInputPatch.BlockUse"/>; lifted only for the
    /// Guidebook's trigger open) and every Book of Bones it opened closed again. For each book in Core
    /// <see cref="BookGrip.Items"/>, in the right hand, then the left:
    /// <list type="bullet">
    /// <item>picked up off the air with the bone at its own edge: the choice is 0 (<see cref="LocalHold.GripChoice"/>)
    /// and the drawn bone lands within <see cref="BookOnPoint"/> of <c>HoldPivot</c>; the free hand is offered only
    /// its own edge or the tray (<c>SecondGrip</c>, <c>SecondLineHold</c>, <c>SecondSpotHold</c>), never the holding
    /// hand's edge;</item>
    /// <item>the Book of Bones opened (<c>Action_BookOfBonesAnim.Open(usingOnSkeleton: true)</c>, so its own Update
    /// does not shut it, Action_BookOfBonesAnim.cs:14-27) and closed (<c>Close()</c>): the hand on its live edge, no
    /// step faster than <see cref="BookStepRate"/>, <c>Middle</c> rigid to the hand and at the open centre, the weld's
    /// <c>connectedAnchor</c> back after the close; the Guidebook opened and closed by its trigger as vr.587 does, the
    /// hand bone at its open outer edge;</item>
    /// <item>the free hand joining at its own edge (and on the Book of Bones from <see cref="BookFarJoin"/> off, and
    /// with the book opened while both hands hold it; the Guidebook opened then lets the join go), then at the tray, and the main hand opening: the book passes over
    /// on the tray (choice 1);</item>
    /// <item>picked up again at the tray (choice 1), where the free hand is refused (no TwoHand) at the taken tray and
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
        if (held is Guidebook guidebook)
            yield return BookGuidebookOpen(guidebook, info, left, failures, s => item += s);
        else
            yield return BookOpenOneHand(held, info, left, failures, s => item += s);
        if (!stepOk)
            yield break;

        // The free hand at its own edge, near; then the Book of Bones opened with both hands on it.
        yield return BookJoin(held, info, left, 0f, failures, s => item += s);
        if (bookJoined && held is Guidebook joinedGuidebook)
            yield return BookGuidebookJoinOpen(joinedGuidebook, left, failures, s => item += s);
        else if (bookJoined)
            yield return BookOpenTwoHands(held, info, left, failures, s => item += s);
        yield return BookLetGo(free);
        if (held is not Guidebook)
        {
            yield return BookJoin(held, info, left, BookFarJoin, failures, s => item += s);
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
        // The anchors under the bone points: the bare edges, mid-height, and the closed centre between them.
        var mainEdge = info.BookPoint(BookHold.Edge, left);
        var mainEdgeAnchor = mainEdge - entry.HandOffset(BookHold.Edge, left, f).U();
        var centre =
            (info.BookPoint(BookHold.Edge, true) + info.BookPoint(BookHold.Edge, false)) * 0.5f;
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
        // (b) the holding hand's edge, the bone half way out to where that hand would sit on it.
        yield return BookRefused(
            held,
            free,
            (mainEdgeAnchor + mainEdge) * 0.5f,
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
    /// (<see cref="PhysicalInteraction.GrabFrame"/>), the choice is the hold's, and on the edge the drawn bone lands
    /// within <see cref="BookOnPoint"/> of <c>HoldPivot</c> (the tray's is noted). <paramref name="info"/> is bound to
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
        float Off() =>
            Vector3.Distance(
                DrawnHandBone(c, left),
                held.transform.TransformPoint(info.HoldPivot(left))
            );
        yield return WaitFor(() => Off() <= BookOnPoint, 2f);
        float off = Off();
        var line = F(
            $"; {hold} pickup: choice {LocalHold.GripChoice} (expected {expected}, the closed bone reads {aimed} at rest, point noted {noted}), bone {off:0.000} m off HoldPivot"
        );
        note(line);
        if (!noted)
            failures.Add(
                what + ": the grab took no choice point (PhysicalInteraction.NoteGrab)" + line
            );
        else if (LocalHold.GripChoice != expected)
            failures.Add(what + ": wrong choice" + line);
        if (hold == BookHold.Edge && off > BookOnPoint)
            failures.Add(
                F($"{what}: hand bone {off:0.000} m off its own edge > {BookOnPoint:0.00}")
            );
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
        var centre =
            (info.BookPoint(BookHold.Edge, true) + info.BookPoint(BookHold.Edge, false)) * 0.5f;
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
    /// read at the end of each frame (outside the headset render's scaled window): the drawn bone within
    /// <see cref="BookOnPoint"/> of the live <c>HoldPivot</c>, no step of it faster than <see cref="BookStepRate"/>,
    /// <c>Middle</c> within <see cref="BookMiddleDrift"/> of where it started in the hand's frame and, at the end,
    /// within <see cref="BookCentreSlack"/> of the two edges' midpoint; the free edge travels at least
    /// <see cref="BookMinTravel"/>; after the close the weld's <c>connectedAnchor</c> is back within
    /// <see cref="BookWeldBack"/>.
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
        var freeEdge0 = info.BookPoint(BookHold.Edge, !left);
        var middle0 =
            Quaternion.Inverse(hand.rotation)
            * (HeldGestures.ItemMiddle(held, hand, left) - hand.position);
        float off = 0f,
            step = 0f,
            stepLimit = 0f,
            drift = 0f;
        bool jumped = false;
        anim.Open(usingOnSkeleton: true);
        for (float start = Now; Now - start < BookOpenSeconds && held != null; )
        {
            yield return endOfFrame;
            if (held == null)
                break;
            var pivot = info.HoldPivot(left);
            off = Mathf.Max(
                off,
                Vector3.Distance(DrawnHandBone(c, left), held.transform.TransformPoint(pivot))
            );
            float s = Vector3.Distance(pivot, lastPivot);
            float limit = Mathf.Max(BookOnPoint, BookStepRate * Time.unscaledDeltaTime);
            if (s > step)
            {
                step = s;
                stepLimit = limit;
            }
            jumped |= s > limit;
            lastPivot = pivot;
            var middle =
                Quaternion.Inverse(hand.rotation)
                * (HeldGestures.ItemMiddle(held, hand, left) - hand.position);
            drift = Mathf.Max(drift, Vector3.Distance(middle, middle0));
        }
        float travel = 0f,
            centreOff = float.PositiveInfinity;
        if (held != null)
        {
            travel = Vector3.Distance(info.BookPoint(BookHold.Edge, !left), freeEdge0);
            var centre =
                (info.BookPoint(BookHold.Edge, true) + info.BookPoint(BookHold.Edge, false)) * 0.5f;
            centreOff = Vector3.Distance(info.Middle(left), centre);
            yield return ShotAt(
                $"vr-598-book-{SweepFileName(held.name)}-{(left ? "L" : "R")}-open",
                HeldGestures.ItemMiddle(held, hand, left)
            );
        }
        anim.Close();
        // The close runs its own clip: settled once the anchors stop moving for 0.3 s.
        float still = Now;
        for (float end = Now + 3f; Now < end && held != null && Now - still < 0.3f; )
        {
            yield return null;
            if (info.BookMoving)
                still = Now;
        }
        var weldNow = held != null ? BookWeld(c, held, left) : null;
        float back =
            weld != null && ReferenceEquals(weldNow, weld)
                ? Vector3.Distance(weld.connectedAnchor, anchor0)
                : float.NaN;
        var line = F(
            $"; one-hand open: bone {off:0.000} m off its edge at most, largest step {step:0.000} m (limit {stepLimit:0.000}), middle {drift:0.000} m off in the hand, {centreOff:0.000} m off the open centre, free edge travel {travel:0.000} m, weld anchor {back:0.0000} m off after the close"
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
            if (jumped)
                failures.Add(what + ": the held point jumped" + line);
            if (drift > BookMiddleDrift)
                failures.Add(what + ": Middle moved against the hand" + line);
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

    /// <summary>The Book of Bones held at both edges, opened and closed again: each drawn bone within
    /// <see cref="BookOnPoint"/> of its live point all through the open (the main on <c>HoldPivot</c>, the free hand on
    /// its own <c>BookPoint</c>), with the join's grip (AvatarPoseDriver.SecondGripItemLocal) noted against it.</summary>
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
        float main = 0f,
            second = 0f,
            grip = 0f;
        bool joined = true;
        anim.Open(usingOnSkeleton: true);
        for (float start = Now; Now - start < BookOpenSeconds && held != null; )
        {
            yield return endOfFrame;
            if (held == null)
                break;
            joined &= LocalHold.TwoHand;
            var own = info.BookPoint(BookHold.Edge, free);
            main = Mathf.Max(
                main,
                Vector3.Distance(
                    DrawnHandBone(c, left),
                    held.transform.TransformPoint(info.HoldPivot(left))
                )
            );
            second = Mathf.Max(
                second,
                Vector3.Distance(
                    DrawnHandBone(c, free),
                    HeldItemScale.ToVisual(held, held.transform.TransformPoint(own))
                )
            );
            if (driver.SecondGripItemLocal(out var g, out _))
                grip = Mathf.Max(grip, Vector3.Distance(g, own));
        }
        float travel =
            held != null ? Vector3.Distance(info.BookPoint(BookHold.Edge, free), freeEdge0) : 0f;
        anim.Close();
        float still = Now;
        for (float end = Now + 3f; Now < end && held != null && Now - still < 0.3f; )
        {
            yield return null;
            if (info.BookMoving)
                still = Now;
        }
        var line = F(
            $"; two-hand open: main bone {main:0.000} m, free bone {second:0.000} m off their live points at most, join grip {grip:0.000} m off the free edge, free edge travel {travel:0.000} m, joined throughout {joined}"
        );
        note(line);
        if (held == null || !joined)
            failures.Add(what + ": the book or the second hand let go during the open" + line);
        else if (travel < BookMinTravel)
            failures.Add(what + ": the book did not open (or its anchors stayed static)" + line);
        else if (main > BookOnPoint || second > BookOnPoint)
            failures.Add(what + ": a hand left its live point" + line);
    }

    /// <summary>
    /// The free hand of a book held in the <paramref name="left"/> hand closes <paramref name="away"/> metres (drawn)
    /// from its own edge's hand point: it joins (TwoHand, AvatarPose.TwoHandHold) and the join's grip is that point
    /// (AvatarPoseDriver.SecondGripItemLocal within <see cref="JoinSpotSlack"/>), with the drawn free bone within
    /// <see cref="BookOnPoint"/> of it. Off its edge, the bone goes the first way that keeps its edge the nearer offered
    /// point, clear of every refusal (<c>ItemHoldInfo.JoinRefusedAt</c>); <paramref name="away"/> stays within the ring's
    /// 0.25 m reach, measured from the hand bone as the ring measures a book.
    /// </summary>
    IEnumerator BookJoin(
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
        var own = info.BookPoint(BookHold.Edge, free);
        var at = HeldItemScale.ToVisual(held, held.transform.TransformPoint(own));
        var target = at;
        if (away > 0f && !BookAwaySpot(held, info, left, at, away, out target))
        {
            failures.Add(
                what + ": no side of the edge keeps it the nearer offered point, unrefused"
            );
            yield break;
        }
        var rest = Script(free).Position;
        yield return GripTo(free, 0f, 0.05f);
        yield return CloseBoneOn(free, null, target);
        yield return WaitFor(() => LocalHold.TwoHand, 2f);
        yield return Wait(0.3f);
        bool posed = PoseOf(c).TwoHandHold;
        var grip = Vector3.zero;
        bool gripped = driver != null && driver.SecondGripItemLocal(out grip, out _);
        float spot = gripped ? Vector3.Distance(grip, own) : float.NaN;
        float Bone() =>
            Vector3.Distance(
                DrawnHandBone(c, free),
                HeldItemScale.ToVisual(held, held.transform.TransformPoint(own))
            );
        yield return WaitFor(() => Bone() <= BookOnPoint, 1f);
        float bone = Bone();
        var line = F(
            $"; join {away:0.00} m off: TwoHand {LocalHold.TwoHand}, pose TwoHandHold {posed}, grip {spot:0.000} m off the own edge, free bone {bone:0.000} m off it"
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
        if (bone > BookOnPoint)
            failures.Add(what + ": the free hand bone is off its own edge" + line);
        if (away == 0f)
            yield return ShotAt(
                $"vr-598-book-{SweepFileName(held.name)}-{(left ? "L" : "R")}-joined",
                (at + held.transform.TransformPoint(info.HoldPivot(left))) * 0.5f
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

    /// <summary>The free hand joins at the tray (offered: the main hand holds the edge), then the main hand opens: the
    /// book passes to the free hand, which keeps the tray (choice 1), its drawn bone within <see cref="BookOnPoint"/>
    /// of the new <c>HoldPivot</c>.</summary>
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
        var tray = HeldItemScale.ToVisual(
            held,
            held.transform.TransformPoint(info.BookPoint(BookHold.Tray, to))
        );
        yield return GripTo(to, 0f, 0.05f);
        yield return CloseBoneOn(to, null, tray);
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
        yield return GripTo(left, 0f, 0.2f);
        yield return WaitFor(() => LocalHold.ItemInLeftHand == to, 1f);
        FreeTurn(left);
        if (LocalHold.ItemInLeftHand != to || !ReferenceEquals(HeldItem(), held))
        {
            failures.Add(what + ": the main hand opening did not hand the book over");
            yield break;
        }
        yield return WaitFor(() => LocalHold.GripChoice == 1, 1f);
        float Off() =>
            Vector3.Distance(
                DrawnHandBone(c, to),
                held.transform.TransformPoint(info.HoldPivot(to))
            );
        yield return WaitFor(() => Off() <= BookOnPoint, 2f);
        float off = Off();
        var line = F(
            $"; hand change: choice {LocalHold.GripChoice}, new main bone {off:0.000} m off the tray"
        );
        note(line);
        if (LocalHold.GripChoice != 1)
            failures.Add(what + ": the new main hand did not keep the tray" + line);
        else if (off > BookOnPoint)
            failures.Add(what + ": the new main hand bone is off the tray" + line);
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
            HeldItemScale.ToVisual(held, held.transform.TransformPoint(local))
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
    /// The Guidebook held by the <paramref name="left"/> hand's edge, opened by its trigger as vr.587 does (the use
    /// block lifted for it) and closed again the same way: one frame after its pose, the hand bone within
    /// <see cref="BookOnOpenEdge"/> of the open book's outer-edge hand point (its live <c>BookPoint</c> carried by
    /// <c>bookTransform</c>), unless the pose's readable rule moved the book off the hand (<see cref="EdgeHoldMoved"/>,
    /// noted). While open it offers no second grip and refuses the free hand's press <c>Occupied</c>
    /// (<see cref="ItemHoldInfo.BookPosedAway"/>).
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
        if (PassportFeature.Settings == null || !PassportFeature.Settings.GuidebookAtHand.Value)
        {
            note("; open not judged: UI.Passport GuidebookAtHand is off");
            yield break;
        }
        // Up before the eyes on its own side, where the edge hold's open spread lies within the pose's readable rule
        // (BookPose.MinReach, MaxBelowDegrees): the pickup's low hand spot would have the rule lift it off the hand.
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
        var rig = VRRig.Instance;
        float off = float.PositiveInfinity;
        string moved = null;
        for (float end = Now + 0.5f; Now < end && off > BookOnOpenEdge; )
        {
            yield return null;
            off = Vector3.Distance(BoneNow(left), GuidebookEdgeWorld(book, info, left));
            moved = EdgeHoldMoved(rig, left, HandBook.HalfExtents(false), false);
        }
        var line = F($"; trigger open: hand bone {off:0.000} m off the open outer edge");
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
        // Closed by the trigger, held for the use time as the open was.
        Script(left).Trigger = 1f;
        yield return WaitFor(
            () => HandBook.OpenGuidebook() == null,
            GameTiming.Budget(GameTiming.UseSeconds(book), 1f)
        );
        Script(left).Trigger = 0f;
        Script(left).TriggerTouch = false;
        SelfTestInputPatch.BlockUse = true;
        if (HandBook.OpenGuidebook() != null)
            failures.Add(what + ": the second squeeze did not close the guidebook");
        yield return Wait(0.5f);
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

    /// <summary>Where the edge hold puts the <paramref name="left"/> hand bone on the open Guidebook as drawn: its live
    /// <c>BookPoint</c> (item frame) taken back to <c>bookTransform</c>'s frame through the rest matrix, then to the
    /// world through <c>bookTransform</c>, which HandBook moves.</summary>
    static Vector3 GuidebookEdgeWorld(Guidebook book, ItemHoldInfo info, bool left)
    {
        var p = info.BookPoint(BookHold.Edge, left).N();
        if (
            BookGrip.TryGet(book.name, out var entry)
            && System.Numerics.Matrix4x4.Invert(entry.BookRestInItem, out var inv)
        )
            p = System.Numerics.Vector3.Transform(p, inv);
        return book.bookTransform.TransformPoint(p.U());
    }

    /// <summary>
    /// Why the <c>HandBook.TryPose</c> centre is not the bare edge hold (Core <c>BookPose.ComputeHeld</c>: the hand bone,
    /// the centre beside it by the half width less <see cref="BookGrip.EdgeInset"/>, at its height), or null: its
    /// readable rule pushed the book out or up off a hand held very low or close (documented, accepted).
    /// </summary>
    static string EdgeHoldMoved(VRRig rig, bool left, Vector2 half, bool passport)
    {
        if (!HandBook.TryPose(rig, left, passport, out var pose, out _))
            return "no pose";
        var bone = BoneNow(left);
        var flat = bone - rig.Head.position;
        flat.y = 0f;
        if (flat.sqrMagnitude < 1e-4f)
            return "the hand under the eyes";
        var right = Vector3.Cross(Vector3.up, flat).normalized;
        float side = half.x - BookGrip.EdgeInset;
        var bare = bone + right * (left ? side : -side);
        float shift = Vector3.Distance(bare, pose);
        return shift > 0.01f
            ? F($"the readable rule moved the book {shift:0.000} m off the hand")
            : null;
    }
}
