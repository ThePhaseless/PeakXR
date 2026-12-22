using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.VR;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>vr.602: the pointed pickup (#270). An open hand's aim arms the nearest loose Apple, keeps it among close
/// neighbours, switches, holds it through a short glance away, and the grip takes exactly that one into that hand.
/// Pickups are judged by which world instance left the world, the held itemID and the hand side: a pickup replaces
/// the world item with a new held instance (GrabRelease.cs:397).</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Set by <see cref="PointMidSetup"/>: the Apple inside the game's cast is armed as takeable, the step
    /// may press.</summary>
    bool pointMidReady;

    IEnumerator PointPickupStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var ia = Interaction.instance;
        var cfg = InteractConfig.Instance;
        if (c == null || rig == null || ia == null)
        {
            SetupSkip("no local character, rig or Interaction");
            yield break;
        }
        try
        {
            yield return PointPickupBody(c, rig, ia, cfg);
        }
        finally
        {
            Script(true).TriggerTouch = true;
            Script(true).StickTouch = false;
            Script(false).StickTouch = false;
        }
    }

    IEnumerator PointPickupBody(Character c, VRRig rig, Interaction ia, InteractConfig cfg)
    {
        var notes = new List<string>();
        // 1. Setup: hands open, thumbs resting (no thumbs-up, no ping-aim pose), open ground ahead.
        yield return GripTo(false, 0f, 0.1f);
        yield return GripTo(true, 0f, 0.1f);
        Script(false).StickTouch = true;
        Script(true).StickTouch = true;
        if (!FaceOpenGround(c, rig))
        {
            WarpToSpawn(c);
            yield return Wait(0.5f);
            yield return WaitFor(() => !c.warping, 3f);
            yield return Wait(1.5f);
            if (!FaceOpenGround(c, rig))
            {
                SetupSkip("no open, level ground ahead in any direction, here or at the spawn");
                yield break;
            }
        }
        yield return Wait(0.6f);
        HandBesideHead(true);
        yield return Wait(0.2f);
        var aim = rig.Aim(true);
        if (aim == null)
        {
            SetupSkip("no left aim pose");
            yield break;
        }

        // 2. The pair, 0.3 m apart across the view: an Apple's solid bounds are about 0.42 m wide.
        var head = rig.Head;
        var spotA = GroundAhead(0.8f) - Flat(head.right) * 0.15f;
        var spotB = GroundAhead(0.8f) + Flat(head.right) * 0.15f;
        var a = SpawnTestItem(AppleFragment, spotA);
        var b = a != null ? SpawnTestItem(AppleFragment, spotB) : null;
        if (a == null || b == null)
            yield break;
        yield return RestWithinReach(a, spotA, 0.6f, 0.95f, 0.8f);
        yield return RestWithinReach(b, spotB, 0.6f, 0.95f, 0.8f);
        if (a == null || b == null)
        {
            Fail("a spawned Apple went before the step began");
            yield break;
        }
        ushort appleId = a.itemID;
        // Run 2026-12-01: 6.9 deg apart, the left aim line to B's centre met A first; on the ray, A scored 0 deg and
        // kept the pick. B moves out along the view until each aim line meets its own Apple.
        float gap = 0f;
        string lines = null;
        int tries = 0;
        for (; ; tries++)
        {
            gap = Vector3.Angle(CentreOf(a) - aim.position, CentreOf(b) - aim.position);
            yield return AimFor(rig, true, () => CentreOf(b), 0.1f, null);
            string lineB = AimLineMeets(rig, true, b, CentreOf(b));
            yield return AimFor(rig, true, () => CentreOf(a), 0.1f, null);
            string lineA = AimLineMeets(rig, true, a, CentreOf(a));
            lines =
                lineA == null && lineB == null
                    ? null
                    : F($"aim line to A meets {lineA ?? "A"}, to B meets {lineB ?? "B"}");
            if ((gap >= 5f && lines == null) || tries == 2 || b.rig == null)
                break;
            var moved = a.rig.position + Flat(head.right) * (0.4f + 0.1f * tries);
            b.rig.position = moved;
            b.transform.position = moved;
            yield return Wait(0.2f);
        }
        if (gap < 5f || lines != null)
        {
            SetupSkip(
                F(
                    $"the two Apples sit {gap:0.0} deg apart from the left aim (5 needed); {lines ?? "lines clear"}"
                )
            );
            yield break;
        }
        var eye = EyeNow();
        float eyeA = BoundsGap(a, eye),
            eyeB = BoundsGap(b, eye);
        float handA = Mathf.Min(
                BoundsGap(a, rig.Hand(true).position),
                BoundsGap(a, rig.Hand(false).position)
            ),
            handB = Mathf.Min(
                BoundsGap(b, rig.Hand(true).position),
                BoundsGap(b, rig.Hand(false).position)
            );
        string pairNote = F(
            $"A {eyeA:0.00} m / B {eyeB:0.00} m from the eye (reach {ia.distance:0.00}), {handA:0.00} / {handB:0.00} m from the hands (grab {cfg.GrabRadius:0.00}), {gap:0.0} deg apart, centres {Vector3.Distance(CentreOf(a), CentreOf(b)):0.00} m apart, Apple bounds {PhysicalInteraction.SolidBounds(a, a.Center()).size}, B moved {tries} times"
        );
        notes.Add(pairNote);
        if (
            eyeA > ia.distance - 0.1f
            || eyeB > ia.distance - 0.1f
            || handA <= cfg.GrabRadius
            || handB <= cfg.GrabRadius
        )
        {
            SetupSkip(
                "the pair is not inside the eye's reach and past the grab radius: " + pairNote
            );
            yield break;
        }

        // 3. Left aim arms A, and the glow shows it.
        yield return AimFor(rig, true, () => CentreOf(a), 0.3f, null);
        if (ArmedItem(true) != a || !ReferenceEquals(PhysicalInteraction.GripPreview(true), a))
        {
            Fail(
                F(
                    $"aimed at A, armed {Label(ArmedItem(true))}, preview {Label(PhysicalInteraction.GripPreview(true))}: "
                ) + pairNote
            );
            yield break;
        }
        notes.Add("aim at A armed " + ArmedId(true));
        yield return ShotAt("vr-602-aim-a", (CentreOf(a) + CentreOf(b)) * 0.5f, 0f, hideBody: true);

        // 4. Stability: 1 degree to either side of the midpoint never changes the pick.
        bool side = false;
        for (float until = Now + 0.6f; Now < until; )
        {
            var from = rig.Aim(true).position;
            var mid = (CentreOf(a) + CentreOf(b)) * 0.5f - from;
            AimHand(rig, true, from + Quaternion.AngleAxis(side ? 1f : -1f, Vector3.up) * mid);
            side = !side;
            yield return null;
            if (ArmedItem(true) != a)
            {
                Fail(
                    F(
                        $"the pick left A for {Label(ArmedItem(true))} with the aim 1 deg off the midpoint ({gap:0.0} deg apart)"
                    )
                );
                yield break;
            }
        }

        // 5. Switch: aimed at B, B arms.
        yield return AimFor(rig, true, () => CentreOf(b), 0.4f, () => ArmedItem(true) == b);
        if (ArmedItem(true) != b)
        {
            string probe = F(
                $"A: {PointPickup.Probe(true, a, rig)}; B: {PointPickup.Probe(true, b, rig)}"
            );
            yield return ShotAt(
                "vr-602-aim-b",
                (CentreOf(a) + CentreOf(b)) * 0.5f,
                0f,
                hideBody: true
            );
            Fail(
                F($"aimed at B for 0.4 s, still armed {Label(ArmedItem(true))}; {probe}; ")
                    + pairNote
            );
            yield break;
        }
        notes.Add("aim at B armed " + ArmedId(true));
        yield return ShotAt("vr-602-aim-b", (CentreOf(a) + CentreOf(b)) * 0.5f, 0f, hideBody: true);

        // 6. Grace: a glance up keeps B a moment, then clears it; back at B it arms again.
        for (int f = 0; f < 3; f++)
        {
            AimHand(rig, true, rig.Aim(true).position + Vector3.up * 3f);
            yield return null;
            if (ArmedItem(true) != b || !ReferenceEquals(PhysicalInteraction.GripPreview(true), b))
            {
                Fail(
                    F(
                        $"frame {f + 1} of a glance up dropped B at once: armed {Label(ArmedItem(true))}, preview {Label(PhysicalInteraction.GripPreview(true))}"
                    )
                );
                yield break;
            }
        }
        yield return AimFor(
            rig,
            true,
            () => rig.Aim(true).position + Vector3.up * 3f,
            0.4f,
            () => ArmedItem(true) == null && PhysicalInteraction.GripPreview(true) == null
        );
        if (ArmedItem(true) != null || PhysicalInteraction.GripPreview(true) != null)
        {
            Fail(
                F(
                    $"aimed up for 0.4 s, still armed {Label(ArmedItem(true))}, preview {Label(PhysicalInteraction.GripPreview(true))}"
                )
            );
            yield break;
        }
        yield return AimFor(rig, true, () => CentreOf(b), 0.4f, () => ArmedItem(true) == b);
        if (ArmedItem(true) != b)
        {
            Fail(F($"back at B for 0.4 s, armed {Label(ArmedItem(true))}"));
            yield break;
        }

        // 7. Grip: B, and only B, goes into the left hand, with no refusal.
        float mark = CueMark();
        yield return GripTo(true, 1f, 0.1f);
        yield return AimFor(
            rig,
            true,
            () => b != null ? CentreOf(b) : rig.Aim(true).position + rig.Aim(true).forward,
            2f,
            () => Gone(b) && HoldsId(appleId)
        );
        string grip7 = PhysicalInteraction.LastGripNote;
        notes.Add("grip: " + grip7);
        if (
            !Gone(b)
            || Gone(a)
            || !HoldsId(appleId)
            || !LocalHold.ItemInLeftHand
            || LocalHold.TwoHand
            || !grip7.Contains("grip GrabItem:", StringComparison.Ordinal)
            || !grip7.Contains("pointed item True", StringComparison.Ordinal)
        )
        {
            Fail(
                F(
                    $"the left grip on armed B: B gone {Gone(b)}, A gone {Gone(a)}, held {Label(HeldItem())}, left {LocalHold.ItemInLeftHand}, two-hand {LocalHold.TwoHand}; {grip7}"
                )
            );
            yield break;
        }
        yield return ExpectNoCue(true, mark);
        if (!stepOk)
            yield break;

        // 8. Mirrored: the right hand takes A.
        yield return ReleaseAndDespawn(true, appleId);
        if (!stepOk)
            yield break;
        HandBesideHead(false);
        yield return Wait(0.2f);
        yield return AimFor(rig, false, () => CentreOf(a), 0.4f, () => ArmedItem(false) == a);
        if (ArmedItem(false) != a)
        {
            Fail(F($"the right hand aimed at A for 0.4 s, armed {Label(ArmedItem(false))}"));
            yield break;
        }
        notes.Add("right aim at A armed " + ArmedId(false));
        yield return GripTo(false, 1f, 0.1f);
        yield return AimFor(
            rig,
            false,
            () => a != null ? CentreOf(a) : rig.Aim(false).position + rig.Aim(false).forward,
            2f,
            () => Gone(a) && HoldsId(appleId)
        );
        notes.Add("mirrored: " + PhysicalInteraction.LastGripNote);
        if (!Gone(a) || !HoldsId(appleId) || LocalHold.ItemInLeftHand || LocalHold.TwoHand)
        {
            Fail(
                F(
                    $"the right grip on armed A: A gone {Gone(a)}, held {Label(HeldItem())}, left {LocalHold.ItemInLeftHand}, two-hand {LocalHold.TwoHand}; {PhysicalInteraction.LastGripNote}"
                )
            );
            yield break;
        }
        yield return ReleaseAndDespawn(false, appleId);
        if (!stepOk)
            yield break;

        // 9. Hand reach wins: an Apple at the hand beats the armed one out on the ground.
        var spotD = GroundAhead(0.8f);
        var d = SpawnTestItem(AppleFragment, spotD);
        if (d == null)
            yield break;
        yield return RestWithinReach(d, spotD, 0.6f, 0.95f, 0.8f);
        yield return AimFor(rig, false, () => CentreOf(d), 0.1f, null);
        var aimR = rig.Aim(false);
        var cItem = SpawnTestItem(AppleFragment, aimR.position - aimR.forward * 0.04f);
        if (cItem == null)
            yield break;
        yield return AimFor(
            rig,
            false,
            () => CentreOf(d),
            0.4f,
            () => ReferenceEquals(PhysicalInteraction.GripPreview(false), cItem)
        );
        if (!ReferenceEquals(PhysicalInteraction.GripPreview(false), cItem))
        {
            SetupSkip(
                F(
                    $"the Apple at the right hand never glowed: {BoundsGap(cItem, rig.Hand(false).position):0.00} m from the hand, grab radius {cfg.GrabRadius:0.00}"
                )
            );
            yield break;
        }
        string dLine = AimLineMeets(rig, false, d, CentreOf(d));
        if (dLine != null)
        {
            SetupSkip("the right aim line misses the ground Apple: " + dLine);
            yield break;
        }
        yield return AimFor(rig, false, () => CentreOf(d), 0.4f, () => ArmedItem(false) == d);
        if (ArmedItem(false) != d)
        {
            Fail(F($"the right aim at D never armed it: armed {Label(ArmedItem(false))}"));
            yield break;
        }
        notes.Add("right aim at D armed " + ArmedId(false));
        yield return GripTo(false, 1f, 0.1f);
        yield return AimFor(
            rig,
            false,
            () => CentreOf(d),
            2f,
            () => Gone(cItem) && HoldsId(appleId)
        );
        notes.Add("hand reach: " + PhysicalInteraction.LastGripNote);
        if (!Gone(cItem) || Gone(d) || !HoldsId(appleId) || LocalHold.ItemInLeftHand)
        {
            Fail(
                F(
                    $"a grip with an Apple at the hand and another armed: hand Apple gone {Gone(cItem)}, armed Apple gone {Gone(d)}, held {Label(HeldItem())}, left {LocalHold.ItemInLeftHand}; {PhysicalInteraction.LastGripNote}"
                )
            );
            yield break;
        }
        yield return ReleaseAndDespawn(false, appleId);
        if (!stepOk)
            yield break;
        DespawnOne(d.gameObject);

        // 10. Refusal: an armed Apple past the pointed reach and the hand pick's says "Too far". The pointed reach is
        // the game's interact cast, distance + 1.5 area (PointPickup.Reach; 2.5 / 0.75 in the Interaction prefab, not
        // the 2 / 0.5 of Interaction.cs:7-9, so about 3.6 m), and the search runs 1.5 m past it. The head looks level,
        // away from E, so the game's own look never hovers it.
        float reach = PointPickup.Reach(ia);
        var spotE = GroundAhead(4.0f);
        var e = SpawnTestItem(AppleFragment, spotE);
        if (e == null)
            yield break;
        yield return RestWithinReach(e, spotE, 3.8f, 4.2f, 4.0f);
        LookAtPoint(EyeNow() + Flat(CentreOf(e) - EyeNow()) * 2f, exact: true);
        yield return Wait(0.3f);
        HandBesideHead(true);
        Script(true).TriggerTouch = true;
        yield return Wait(0.2f);
        yield return AimFor(rig, true, () => CentreOf(e), 0.1f, null);
        aim = rig.Aim(true);
        eye = EyeNow();
        float eyeE = BoundsGap(e, eye);
        float handPickE = ia.distance - Vector3.Distance(eye, aim.position) + 1.5f * ia.area;
        float handE = Vector3.Distance(aim.position, CentreOf(e));
        float centreE = Vector3.Distance(eye, CentreOf(e));
        bool seesE = PhysicalInteraction.Visible(eye, CentreOf(e), e);
        string refuseNote = F(
            $"E {eyeE:0.00} m from the eye (reach {reach:0.00}), centre {centreE:0.00} m (search {PointPick.Search(reach):0.0}), {handE:0.00} m from the hand (hand pick {handPickE:0.00}), seen {seesE}, hovered {Label(ia.currentHovered)}"
        );
        notes.Add(refuseNote);
        if (
            eyeE <= reach + 0.05f
            || ia.currentHovered != null
            || centreE > PointPick.Search(reach) - 0.2f
            || handE - 0.1f <= handPickE
            || !seesE
        )
        {
            SetupSkip("the far Apple is not only refusable: " + refuseNote);
            yield break;
        }
        yield return AimFor(rig, true, () => CentreOf(e), 1f, () => ArmedItem(true) == e);
        if (ArmedItem(true) != e || PhysicalInteraction.GripPreview(true) != null)
        {
            Fail(
                F(
                    $"the far Apple: armed {Label(ArmedItem(true))}, preview {Label(PhysicalInteraction.GripPreview(true))}; "
                ) + refuseNote
            );
            yield break;
        }
        notes.Add("aim at the far Apple armed " + ArmedId(true));
        mark = CueMark();
        float gripAt = Now;
        yield return GripTo(true, 1f, 0.1f);
        yield return ExpectCue(true, DenyReason.OutOfReach, mark);
        if (!stepOk)
            yield break;
        while (Now < gripAt + 1f)
            yield return null;
        string grip10 = PhysicalInteraction.LastGripNote;
        notes.Add("refusal: " + grip10);
        if (Gone(e) || !grip10.Contains("grip Interact:", StringComparison.Ordinal))
        {
            Fail(F($"the refused grip: far Apple gone {Gone(e)}; {grip10}"));
            yield break;
        }
        yield return GripTo(true, 0f, 0.1f);
        DespawnOne(e.gameObject);

        // 11. Inside the game's cast, past Interaction.distance: a grip with the finger on the trigger takes the armed
        // Apple through the pointed pick, with no "Too far" (#270: it used to refuse what a pointing grip took).
        var spotF = GroundAhead(2.7f);
        var fItem = SpawnTestItem(AppleFragment, spotF);
        if (fItem == null)
            yield break;
        yield return RestWithinReach(fItem, spotF, 2.5f, 2.9f, 2.7f);
        yield return PointMidSetup(rig, ia, fItem, "F", true, notes);
        if (!pointMidReady)
            yield break;
        mark = CueMark();
        yield return GripTo(true, 1f, 0.1f);
        yield return AimFor(
            rig,
            true,
            () => fItem != null ? CentreOf(fItem) : rig.Aim(true).position + rig.Aim(true).forward,
            2f,
            () => Gone(fItem) && HoldsId(appleId)
        );
        string grip11 = PhysicalInteraction.LastGripNote;
        notes.Add("finger on the trigger: " + grip11);
        if (
            !Gone(fItem)
            || !HoldsId(appleId)
            || !LocalHold.ItemInLeftHand
            || !grip11.Contains("grip GrabItem:", StringComparison.Ordinal)
            || !grip11.Contains("pointed item True", StringComparison.Ordinal)
        )
        {
            Fail(
                F(
                    $"a grip with the finger on the trigger on F inside the game's cast: F gone {Gone(fItem)}, held {Label(HeldItem())}, left {LocalHold.ItemInLeftHand}; {grip11}"
                )
            );
            yield break;
        }
        yield return ExpectNoCue(true, mark);
        if (!stepOk)
            yield break;
        yield return ReleaseAndDespawn(true, appleId);
        if (!stepOk)
            yield break;

        // 11b. The same with the index straight: either the pointed pick or the hand-aimed Interact takes it, quietly.
        var spotF2 = GroundAhead(2.7f);
        var f2 = SpawnTestItem(AppleFragment, spotF2);
        if (f2 == null)
            yield break;
        yield return RestWithinReach(f2, spotF2, 2.5f, 2.9f, 2.7f);
        yield return PointMidSetup(rig, ia, f2, "F2", false, notes);
        if (!pointMidReady)
            yield break;
        mark = CueMark();
        yield return GripTo(true, 1f, 0.1f);
        yield return AimFor(
            rig,
            true,
            () => f2 != null ? CentreOf(f2) : rig.Aim(true).position + rig.Aim(true).forward,
            2f,
            () => Gone(f2) && HoldsId(appleId)
        );
        string grip11b = PhysicalInteraction.LastGripNote;
        string path11b =
            grip11b.Contains("grip GrabItem:", StringComparison.Ordinal) ? "pointed pick"
            : grip11b.Contains("grip Interact:", StringComparison.Ordinal) ? "hand-aimed Interact"
            : "other";
        notes.Add(F($"index straight, taken by the {path11b}: {grip11b}"));
        if (!Gone(f2) || !HoldsId(appleId) || !LocalHold.ItemInLeftHand)
        {
            Fail(
                F(
                    $"a grip with the index straight on F2 inside the game's cast: F2 gone {Gone(f2)}, held {Label(HeldItem())}, left {LocalHold.ItemInLeftHand}; {grip11b}"
                )
            );
            yield break;
        }
        yield return ExpectNoCue(true, mark);
        if (!stepOk)
            yield break;
        yield return ReleaseAndDespawn(true, appleId);
        if (!stepOk)
            yield break;

        // 12. Note.
        Note(string.Join("; ", notes));
    }

    /// <summary>Steps 11 and 11b: the head looks level toward the Apple (neither its ray nor its sphere cast reaches
    /// the ground there), the left hand aims at it with the finger on the trigger (<paramref name="trigger"/>) or the
    /// index straight, and the walk has armed it as takeable: past <c>Interaction.distance</c> from the eye, inside the
    /// game's cast (<see cref="PointPickup.Reach"/>). Sets <see cref="pointMidReady"/>; a missing geometry window is a
    /// skip, an Apple not armed as takeable a fail.</summary>
    IEnumerator PointMidSetup(
        VRRig rig,
        Interaction ia,
        Item item,
        string label,
        bool trigger,
        List<string> notes
    )
    {
        pointMidReady = false;
        var level = EyeNow() + Flat(CentreOf(item) - EyeNow()) * 2f;
        LookAtPoint(level, exact: true);
        yield return Wait(0.3f);
        HandBesideHead(true);
        Script(true).TriggerTouch = trigger;
        Script(true).Trigger = 0f;
        // The head's own hover, before the hand's aim makes its item the hover (#429).
        yield return AimFor(rig, true, () => rig.Aim(true).position + Vector3.up * 3f, 0.3f, null);
        var hovered = ia.currentHovered;
        yield return AimFor(rig, true, () => CentreOf(item), 0.3f, null);
        var eye = EyeNow();
        float reach = PointPickup.Reach(ia);
        float eyeGap = BoundsGap(item, eye);
        string line = AimLineMeets(rig, true, item, CentreOf(item));
        bool thumb = Emotes.GestureEmotes.ThumbPosed(true);
        string note = F(
            $"{label} {eyeGap:0.00} m from the eye (game distance {ia.distance:0.00}, reach {reach:0.00}), finger on the trigger {trigger}, aim line {line ?? "meets it"}, hovered before the aim {Label(hovered)}, thumb posed {thumb}"
        );
        notes.Add(note);
        if (
            eyeGap <= ia.distance + 0.05f
            || eyeGap >= reach - 0.1f
            || line != null
            || hovered != null
            || thumb
        )
        {
            SetupSkip($"{label} is not between the game's distance and its cast's end: {note}");
            yield break;
        }
        bool armed = PointPickup.Armed(true, out var armedItem, out var why, out _);
        if (!armed || armedItem != item || why != DenyReason.None)
        {
            Fail(
                F(
                    $"the walk never armed {label} as takeable (armed {Label(armedItem)}, {why}): {note}"
                )
            );
            yield break;
        }
        notes.Add(F($"{label} armed as {why}: {ArmedId(true)}"));
        if (!ReferenceEquals(PhysicalInteraction.GripPreview(true), item))
        {
            Fail(
                F(
                    $"{label}, armed as takeable, did not glow: preview {Label(PhysicalInteraction.GripPreview(true))}"
                )
            );
            yield break;
        }
        if (!ReferenceEquals(ia.currentHovered, item))
        {
            Fail(
                F(
                    $"{label}, armed and glowing, is not the game's hover: hovered {Label(ia.currentHovered)}"
                )
            );
            yield break;
        }
        pointMidReady = true;
    }

    /// <summary>Drops the held Apple and removes its new ground copy. The snapshot shelters every item alive now from
    /// the step's sweep (A14), so a copy that never shows is a fail, not a leak to ignore.</summary>
    IEnumerator ReleaseAndDespawn(bool left, ushort itemId)
    {
        SnapshotItems();
        yield return GripTo(left, 0f, 0.1f);
        yield return DropHeld();
        Item copy = null;
        yield return WaitFor(() => (copy = NewItem(itemId)) != null, 1.5f);
        if (copy != null)
            DespawnOne(copy.gameObject);
        else
            Fail("the dropped Apple never showed as a new ground item");
    }

    /// <summary>Aims the hand at <paramref name="target"/> every frame for up to <paramref name="seconds"/>, ending
    /// early once <paramref name="done"/> holds.</summary>
    IEnumerator AimFor(VRRig rig, bool left, Func<Vector3> target, float seconds, Func<bool> done)
    {
        for (float until = Now + seconds; Now < until; )
        {
            AimHand(rig, left, target());
            yield return null;
            if (done != null && done())
                yield break;
        }
    }

    static Item ArmedItem(bool left) =>
        PointPickup.Armed(left, out var item, out _, out _) ? item : null;

    /// <summary>The armed item's name and PhotonView id, for the step note.</summary>
    static string ArmedId(bool left) =>
        ArmedItem(left) is { } item ? F($"{item.name} view {item.photonView.ViewID}") : "nothing";

    /// <summary>The held item is one of this kind (a pickup makes a new held instance, so ids, not objects).</summary>
    static bool HoldsId(ushort itemId)
    {
        var held = HeldItem();
        return held != null && held.itemID == itemId;
    }

    /// <summary>The world instance left the world: a pickup destroys or hides it.</summary>
    static bool Gone(Item item) => item == null || !item.gameObject.activeInHierarchy;

    /// <summary>From a point to the nearest point of the item's solid bounds, as the pointed pick measures reach.</summary>
    static float BoundsGap(Item item, Vector3 from) =>
        Vector3.Distance(
            from,
            PhysicalInteraction.SolidBounds(item, item.Center()).ClosestPoint(from)
        );
}
