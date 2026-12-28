using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Rig;
using PeakXR.UI.Affordances;
using PeakXR.UI.Lobby;
using PeakXR.UI.World;
using PeakXR.VR;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PeakXR.Sandbox;

/// <summary>
/// vr.623 and vr.624 (#275): the boarding pass rides in the free hand as a card (<see cref="PassCard"/>) and boards
/// when it goes onto the kiosk's card pad. The kiosk's start is stubbed (<see cref="SelfTestStartGamePatch"/>), so a
/// passing insert stays in the airport. The card moves are open loop, then corrected (the card pose lags the scripted
/// hand by two frames and re-faces the eye as it moves, see <see cref="MeasureTip"/>), and they never fail the step
/// themselves: they leave <see cref="cardMiss"/>, so the MP board can fall back to its laser shortcut.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Why the last card move fell short (no card, past arm's reach, not armed), null when it got there.</summary>
    string cardMiss;

    /// <summary>The player's <c>UI.Lobby.PassInHand</c> while the airport steps pin it, null when not pinned.</summary>
    bool? passInHandWas;

    /// <summary>Pins <c>PassInHand</c> for the airport steps (off for the docked kiosk steps, on for the card steps);
    /// hold mode skips <see cref="PinDefaults"/>, so a player's off would leave the card steps no card.</summary>
    void PinPassInHand(bool on)
    {
        var entry = UILobbyFeature.Settings?.PassInHand;
        if (entry == null)
            return;
        passInHandWas ??= entry.Value;
        entry.Value = on;
    }

    void UnpinPassInHand()
    {
        var entry = UILobbyFeature.Settings?.PassInHand;
        if (entry != null && passInHandWas is { } was)
            entry.Value = was;
        passInHandWas = null;
    }

    /// <summary>After each card step, whatever its verdict: no stub left for 04-beach's boarding, no fake load, the
    /// pass shut and the player's setting back.</summary>
    void EndCardStep()
    {
        SelfTestStartGamePatch.Stub = false;
        if (fakeLoading)
            LoadingFlag(false);
        MenuWindow.CloseAllWindows();
        UnpinPassInHand();
    }

    /// <summary>The hand <see cref="CardIn"/> stages the card in (left true), null outside it.</summary>
    bool? cardIn;

    /// <summary>
    /// vr.623, vr.624 (left) and their b steps (right): runs a card step with the card in the <paramref name="left"/> or
    /// the right hand, so each hand is read once a run. Without this the hand follows the run's history: the dominant
    /// hand opens the kiosk and takes the card unless it holds an item (#360). A held item goes to the other hand; with
    /// none, or a laser fixed to the card's hand, the laser is fixed to the other one (<see cref="BoardingCard.PickHand"/>).
    /// Both are put back whatever the verdict (the guard disposes a cut-off step, so the finally also runs on a timeout).
    /// </summary>
    IEnumerator CardIn(bool left, IEnumerator body)
    {
        var pointer = UIWorldFeature.Settings?.PointerHand;
        if (pointer == null)
        {
            stepSkip = "ui.world is not active: no laser on the card";
            yield break;
        }
        var itemWas = LocalHold.ItemInLeftHand;
        var pointerWas = pointer.Value;
        bool held = HeldItem() != null;
        cardIn = left;
        try
        {
            if (held)
                LocalHold.ItemInLeftHand = !left;
            if (
                pointerWas == (left ? PointerHandMode.Left : PointerHandMode.Right)
                || (!held && VRInput.LeftHanded != left)
            )
                pointer.Value = left ? PointerHandMode.Right : PointerHandMode.Left;
            yield return body;
        }
        finally
        {
            cardIn = null;
            LocalHold.ItemInLeftHand = itemWas;
            pointer.Value = pointerWas;
        }
    }

    /// <summary>Fails the step when the card opened in another hand than <see cref="CardIn"/> asked for.</summary>
    bool CardInWrongHand(PassCard card)
    {
        if (cardIn is not { } left || card.Hand == (left ? 0 : 1))
            return false;
        var held = HeldItem();
        Fail(
            $"staging: the card opened in hand {card.Hand}, not the {(left ? "left" : "right")} (item {(held != null ? held.GetItemName() : "none")}, ItemInLeftHand {LocalHold.ItemInLeftHand})"
        );
        return true;
    }

    /// <summary>
    /// vr.623: opened by hand, the pass is a card in the expected hand (the opener, else the other when the opener
    /// holds the item or is the fixed laser hand), near that hand, in view and readable, and with the free hand parked
    /// at its side no more hidden by the arms than the Guidebook cover (<see cref="MasterGuidebookCoverVisible"/>).
    /// The free hand has the laser by itself, though the card hand pulled last (#432). It steps the ascent on the card,
    /// the slot's plate shows only near it (<see cref="CardPlate"/>), the card on the pad reaches the kiosk's <c>StartGame</c> once with the
    /// pass's ascent (A/BoardingPass.cs:228-235), taken back out it does not arm again in the same open, and the card's
    /// Start still works by laser.
    /// </summary>
    IEnumerator PassCardStep()
    {
        // #432: the card hand pulled its trigger last, before it took the card and with no panel up. No use may come of
        // it: the other hand can hold an item.
        if (cardIn is bool puller)
        {
            SelfTestInputPatch.BlockUse = true;
            yield return LaserClick(puller);
            SelfTestInputPatch.BlockUse = false;
        }
        yield return OpenCard();
        var card = PassCard.Instance;
        var pass = GUIManager.instance != null ? GUIManager.instance.boardingPass : null;
        if (!stepOk || stepSkip != null || card == null || pass == null || CardInWrongHand(card))
            yield break;
        bool cardLeft = card.Hand == 0;
        bool free = !cardLeft;
        var rig = VRRig.Instance;

        // CardIn often fixes the laser to the free hand itself, which would hide a wrong one; it puts the setting back.
        UIWorldFeature.Settings.PointerHand.Value = PointerHandMode.LastUsed;
        yield return null;
        yield return null;
        if (!LaserPointer.Showing || LaserPointer.OverLeft != free)
        {
            Fail(
                $"with the card in the {(cardLeft ? "left" : "right")} hand and no pull since, the laser is {(LaserPointer.Showing ? "on the card's own hand" : "not up")} (#432)"
            );
            yield break;
        }

        // The kiosk grip can leave the chest turned toward the card hand (44 deg in card3-110-1, read at 38): the free
        // shoulder then comes forward under the line to the card's inner top corner (ShirtArm_R hid 3 samples) and the
        // card arm's forearm swings in under the card. Squared first, as a player faces what they read.
        yield return ChestToLook(Character.localCharacter, cardLeft, Flat(rig.Head.forward));
        // Otherwise the free hand rests where the kiosk open left it, in front of the card (run d1: 0.75 visible).
        yield return ParkFreeHand(cardLeft);
        yield return CardReadPose(cardLeft);
        var centre = CentreOf(card.CardRect);
        var eye = rig.Head.position;
        float fromHand = Vector3.Distance(centre, rig.Hand(cardLeft).position);
        float off = Vector3.Angle(rig.Head.forward, centre - eye);
        var desc = pass.ascentDesc;
        float descDeg = ReadableText.Degrees(
            desc.fontSize * Mathf.Abs(desc.transform.lossyScale.y),
            Vector3.Distance(eye, desc.transform.position)
        );
        string seen = F(
            $"card in the {(cardLeft ? "left" : "right")} hand, centre {fromHand:0.00} m from it and {Vector3.Distance(eye, centre):0.00} m from the eye, {off:0} deg off the view, ascent text {descDeg:0.00} deg"
        );
        yield return ShotAt("vr-623-pass-card", centre);
        card.CardRect.GetWorldCorners(pageCorners);
        // The arms may hide no more of the card than of the Guidebook cover (0.99): the eye must read all of it.
        var coverWhy = PageViewJudge(
            "boarding card",
            cardLeft,
            pageCorners,
            card.CardRect,
            float.NaN,
            MasterGuidebookCoverVisible,
            "the read pose (vr.623)",
            out var view,
            out _
        );
        seen += view;
        if (fromHand > 0.35f)
            Fail("the card is not at its hand: " + seen);
        else if (off > Legibility.MaxOffViewDegrees)
            Fail("the card is out of view: " + seen);
        else if (descDeg < ReadableText.MinMenuDegrees)
            Fail($"the card's text is under {ReadableText.MinMenuDegrees:0.0} deg: " + seen);
        else if (coverWhy != null)
            Fail("the arms hide part of the card from the eye: " + coverWhy);
        else if (CardHidden("the read pose", out var glove) is { } gloveWhy)
            Fail(gloveWhy + "; " + seen);
        else
            seen += glove;
        if (!stepOk)
            yield break;
        yield return PageFace("the read pose", CardCorners, card.CardRect);
        seen += faceNote;
        if (faceWhy != null)
        {
            Fail(faceWhy);
            yield break;
        }
        yield return WristBehindPage(free, CardCorners, card.CardRect, "vr-623-wrist-behind");
        if (!stepOk)
            yield break;
        seen += wristNote;
        yield return PageOverSlot(cardLeft, CardCorners, card.CardRect, "vr-623-over-slot");
        if (!stepOk)
            yield break;
        seen += faceNote;
        yield return CardReadPose(cardLeft);

        // The free hand's laser on the card: one ascent step (BoardingPass.cs:107-108).
        string ascentNote;
        var arrow =
            pass.incrementAscentButton != null && pass.incrementAscentButton.interactable
                ? pass.incrementAscentButton
            : pass.decrementAscentButton != null && pass.decrementAscentButton.interactable
                ? pass.decrementAscentButton
            : null;
        if (arrow == null)
            ascentNote = "both ascent arrows off (custom run): laser ascent not checked";
        else
        {
            int before = pass.ascentIndex;
            yield return CardLaserClick(free, arrow);
            yield return Wait(0.2f);
            if (!stepOk)
                yield break;
            if (pass.ascentIndex == before)
            {
                Fail(
                    $"the {(free ? "left" : "right")} laser on the card's '{arrow.name}' left the ascent at {before}; {seen}"
                );
                yield break;
            }
            ascentNote = $"laser stepped the ascent {before} to {pass.ascentIndex}";
        }

        SelfTestStartGamePatch.Calls = 0;
        SelfTestStartGamePatch.Stub = true;
        yield return CardPlate(cardLeft, pass);
        if (!stepOk)
            yield break;
        string plateNote = cardPlateNote;
        yield return ArmCard(cardLeft);
        if (cardMiss != null)
        {
            Fail("arming the card: " + cardMiss);
            yield break;
        }

        // Bending to the counter, as vr.653: from one of the kiosk's sides at world scale 1.10 the slot is 1.04-1.11 m
        // from a standing eye (b63, b64).
        yield return Sampled(InsertCard(cardLeft), StoopWithCard);
        if (cardMiss == null && headDrop > KioskStoopMost)
            cardMiss = F(
                $"the head {headDrop:0.00} m down, past a bend to a counter ({KioskStoopMost:0.00} m)"
            );
        if (cardMiss != null)
        {
            Fail("inserting the card: " + cardMiss);
            yield break;
        }
        string bent = F(
            $"bent {headLean.magnitude:0.00} m in and {headDrop:0.00} m down to the slot"
        );
        yield return Until(
            () => SelfTestStartGamePatch.Calls >= 1,
            2f,
            F(
                $"the card on the pad did not reach the kiosk's StartGame (card {card.NearestDistance:0.00} m from the slot, armed {card.Armed}, refusals {card.Refusals})"
            )
        );
        if (!stepOk)
            yield break;
        yield return Wait(0.3f);
        int expectAscent = RunSettings.IsCustomRun ? 0 : pass.ascentIndex;
        if (SelfTestStartGamePatch.Calls != 1)
            Fail($"one insert reached StartGame {SelfTestStartGamePatch.Calls} times");
        else if (SelfTestStartGamePatch.LastAscent != expectAscent)
            Fail(
                $"the insert started ascent {SelfTestStartGamePatch.LastAscent}, the pass shows {expectAscent}"
            );
        if (!stepOk)
            yield break;

        // One start per open (#275): taken back out after the start, the card must not arm again (CardInsert.Spend).
        yield return ArmCard(cardLeft);
        if (card.Armed)
        {
            Fail("the card re-armed after a start in the same open");
            yield break;
        }
        // A card that never got back past the arm distance would not arm unspent either: the check would prove nothing.
        if (
            card.Hand != (cardLeft ? 0 : 1)
            || card.CardRect == null
            || card.NearestDistance < RealScale.World(BoardingCard.ArmDistance)
        )
        {
            Fail(
                "the card did not get back past the arm distance for the re-arm check: " + cardMiss
            );
            yield break;
        }
        // The pad's plate, up at this distance before the start, must fade: it would invite an insert the spent latch
        // ignores.
        yield return WaitFor(() => !CoachPlate(cardLeft, out _), 0.8f);
        if (CoachPlate(cardLeft, out var stayed))
        {
            Fail($"the spent card still has a plate: '{stayed.Text.Replace('\n', '/')}'");
            yield break;
        }
        string spentNote = F(
            $"taken back {card.NearestDistance:0.00} m from the slot, the spent card stayed disarmed with no plate"
        );

        // Up from the counter first: the card is read and lasered standing, as before the insert.
        yield return StandUp(cardLeft);
        // The card's own Start, by the free hand's laser, still starts (Start's onClick, BoardingPass.cs:111).
        yield return CardReadPose(cardLeft);
        for (int i = 0; i < 2 && SelfTestStartGamePatch.Calls == 1 && stepOk; i++)
        {
            yield return CardLaserClick(free, pass.startGameButton);
            yield return Wait(0.3f);
        }
        if (!stepOk)
            yield break;
        if (SelfTestStartGamePatch.Calls != 2)
        {
            Fail(
                $"the laser on the card's Start reached StartGame {SelfTestStartGamePatch.Calls - 1} times, not once"
            );
            yield break;
        }
        stepNote =
            $"{seen}; {ascentNote}; {plateNote}; the card on the {(card.SlotValid ? "counter pad" : "top-centre fallback slot")} started ascent {expectAscent} once; {spentNote}; laser on Start started it again; {kioskNote}; {bent}";
    }

    /// <summary>What <see cref="CardPlate"/> saw.</summary>
    string cardPlateNote;

    /// <summary>Fix 8 of the hint audit: with the card 1 m from the slot nothing marks it; at 0.5 m a plate on the slot
    /// says what the pass's Start button says and where the card goes.</summary>
    IEnumerator CardPlate(bool left, BoardingPass pass)
    {
        var card = PassCard.Instance;
        var label = pass.startGameButton.GetComponentInChildren<TMP_Text>(true);
        if (label == null || string.IsNullOrWhiteSpace(label.text))
        {
            Fail("the pass's Start button has no text for the plate");
            yield break;
        }
        string want = label.text + "\n" + HintText.PushCard;

        yield return CardFrom(left, 1f);
        if (cardMiss != null)
        {
            Fail("staging: the card held away from the slot: " + cardMiss);
            yield break;
        }
        yield return Wait(PlateFadeOut);
        float far = RealScale.Real(card.NearestDistance);
        for (float end = Now + 0.3f; Now < end; )
        {
            yield return null;
            if (!CoachPlate(left, out var early))
                continue;
            Fail(F($"a plate {far:0.00} m from the slot: '{early.Text.Replace('\n', '/')}'"));
            yield break;
        }

        yield return CardFrom(left, 0.5f);
        if (cardMiss != null)
        {
            Fail("staging: the card brought near the slot: " + cardMiss);
            yield break;
        }
        HintView plate = default;
        yield return WaitFor(
            () => CoachPlate(left, out plate) && plate.Text == want && plate.Alpha > 0.5f,
            0.8f
        );
        float near = RealScale.Real(card.NearestDistance);
        string seen = F(
            $"{near:0.00} m from the slot the plate reads '{plate.Text?.Replace('\n', '/') ?? "nothing"}' (alpha {plate.Alpha:0.00})"
        );
        if (plate.Text != want || plate.Alpha <= 0.5f)
            Fail($"{seen}, not '{want.Replace('\n', '/')}'");
        else if (Vector3.Distance(plate.Anchor, card.Slot) > 0.01f)
            Fail(F($"{seen}, but it points at {plate.Anchor}, not the slot {card.Slot}"));
        else
            cardPlateNote = F($"no plate {far:0.00} m from the slot; ") + seen;
    }

    /// <summary>Holds the card so that its nearest point is <paramref name="metres"/> (real, to 0.1) from the slot, on
    /// the line from the slot to a spot above and beside the eye on the card hand's side: a standing eye is itself only
    /// about 1 m from the slot. Sets <see cref="cardMiss"/> when it does not get there.</summary>
    IEnumerator CardFrom(bool left, float metres)
    {
        var card = PassCard.Instance;
        var slot = card.Slot;
        LookAtPoint(slot);
        var eye = VRRig.Instance.Head.position;
        var aside = Vector3.Cross(Vector3.up, Flat(slot - eye)) * (left ? -1f : 1f);
        var spot = eye + aside * RealScale.World(0.35f) + Vector3.up * RealScale.World(0.25f);
        var line = (spot - slot).normalized;
        // The centre lies farther out than the nearest point, by how the card turns to the eye: measured, then corrected.
        float centre = metres + 0.1f;
        float off = 0f;
        for (int tries = 0; tries < 3; tries++)
        {
            yield return CardTo(left, slot + line * RealScale.World(centre), 0.4f);
            if (cardMiss != null)
                yield break;
            off = metres - RealScale.Real(card.NearestDistance);
            if (Mathf.Abs(off) <= 0.05f)
                yield break;
            centre += off;
        }
        if (Mathf.Abs(off) > 0.1f)
            cardMiss = F(
                $"its nearest point is {metres - off:0.00} m from the slot, not {metres:0.00} m"
            );
    }

    /// <summary>
    /// vr.624: the card on the pad while a load runs refuses at the card hand with a kept NotNow cue (plate in view,
    /// sound, haptic), never calls the kiosk's <c>StartGame</c> (so ui.menu's laser wait stays quiet), and the other
    /// hand gets nothing.
    /// </summary>
    IEnumerator PassCardDenyStep()
    {
        yield return OpenCard();
        var card = PassCard.Instance;
        if (!stepOk || stepSkip != null || card == null || CardInWrongHand(card))
            yield break;
        bool cardLeft = card.Hand == 0;
        // The other hand rests low and out of the way: its laser over the card would tick it.
        HeadFrame(out var head, out _, out var right);
        yield return MoveTrack(
            !cardLeft,
            head + Vector3.down * 0.6f + (cardLeft ? right : -right) * 0.25f,
            0.3f
        );
        SelfTestStartGamePatch.Calls = 0;
        SelfTestStartGamePatch.Stub = true;
        yield return ArmCard(cardLeft);
        if (cardMiss == null)
            yield return Sampled(CardOverSlot(cardLeft), StoopWithCard);
        if (cardMiss != null)
        {
            Fail("bringing the card to the slot: " + cardMiss);
            yield break;
        }
        // The fake flag goes up only for the final push.
        int refused = card.Refusals;
        LoadingFlag(true);
        float since = CueMark();
        // Bending to the counter, as vr.623: standing at world scale 1.10 the slot is 1.01 m from the eye (b66).
        yield return Sampled(PushCard(cardLeft), StoopWithCard);
        // The insert fired during the push (PassCard reads the flag then).
        LoadingFlag(false);
        if (cardMiss == null && headDrop > KioskStoopMost)
            cardMiss = F(
                $"the head {headDrop:0.00} m down, past a bend to a counter ({KioskStoopMost:0.00} m)"
            );
        if (cardMiss != null)
        {
            Fail("pushing the card onto the pad: " + cardMiss);
            yield break;
        }
        if (card.Refusals == refused)
        {
            Fail(
                F(
                    $"the card on the pad was never refused (card {card.NearestDistance:0.00} m from the slot, armed {card.Armed}, StartGame calls {SelfTestStartGamePatch.Calls})"
                )
            );
            yield break;
        }
        yield return ExpectCue(cardLeft, DenyReason.NotNow, since);
        if (stepOk)
            yield return PlateReads(RefusalSlot(cardLeft), HintText.CardLoading);
        if (!stepOk)
            yield break;
        string denied = cueNote;
        if (SelfTestStartGamePatch.Calls != 0)
        {
            Fail($"the refused card still reached StartGame {SelfTestStartGamePatch.Calls} times");
            yield break;
        }
        yield return ExpectNoCue(!cardLeft, since, 0f);
        if (stepOk)
            stepNote =
                $"{denied}; StartGame not called, the {(cardLeft ? "right" : "left")} hand quiet; shortcut: the load flag is set by the test (LoadingScreenHandler._loading), no real load runs";
    }

    /// <summary>Opens the kiosk by hand with the card on, and checks the card went where the hand rule says: skips
    /// when no hand may take it, fails when another hand did.</summary>
    IEnumerator OpenCard()
    {
        var kiosk = FindAnyObjectByType<AirportCheckInKiosk>();
        var pass = GUIManager.instance != null ? GUIManager.instance.boardingPass : null;
        if (kiosk == null || pass == null || Character.localCharacter == null)
        {
            stepSkip = "no kiosk or boarding pass here";
            yield break;
        }
        if (UILobbyFeature.Settings == null || PassCard.Instance == null)
        {
            stepSkip = "ui.lobby is not active: no boarding card";
            yield break;
        }
        // Crouched, the shoulder sits too low for the read pose: the arm ends 0.12-0.22 m short of its controller, and the
        // glove covered 6 of 525 card samples in the b65 full run (#360).
        if (Character.localCharacter.data.isCrouching)
        {
            Fail(
                "staging: the player is crouched (an earlier step left it on, or the headset is low)"
            );
            yield break;
        }
        // Before the open: the hand is picked on the pass's open edge.
        PinPassInHand(true);
        // From a fixed distance: nearer, an elbow stands in the kiosk and a turn pushed the body aside, or not (#378).
        yield return OpenKioskByHand(kiosk, pass, fixedStart: true);
        if (!stepOk)
            yield break;
        // BoardingPass.OnOpen fades it in over 0.5 s (BoardingPass.cs:147).
        yield return Wait(0.8f);
        // The hand rule written out (PassCard picks it with Core BoardingCard.PickHand): OpenKioskByHand grips with
        // the dominant hand, which takes the card unless it holds the item or is the fixed laser hand.
        var pointer = UIWorldFeature.Settings?.PointerHand.Value ?? PointerHandMode.LastUsed;
        var held = HeldItem();
        bool Busy(bool left) =>
            (held != null && LocalHold.ItemInLeftHand == left)
            || pointer == (left ? PointerHandMode.Left : PointerHandMode.Right);
        bool opener = VRInput.LeftHanded;
        int expect =
            !Busy(opener) ? (opener ? 0 : 1)
            : !Busy(!opener) ? (opener ? 1 : 0)
            : -1;
        string why = F(
            $"item {(held != null ? held.GetItemName() : "none")} in the {(LocalHold.ItemInLeftHand ? "left" : "right")} hand, laser {pointer}, opener {(opener ? "left" : "right")}"
        );
        int hand = PassCard.Instance.Hand;
        if (expect < 0 && hand < 0)
            stepSkip = "no hand free for the card (" + why + ")";
        else if (hand != expect)
            Fail($"the card went to hand {hand}, the hand rule gives {expect} ({why})");
        else if (PassCard.Instance.CardRect == null)
            Fail("the card has no pass rect: " + why);
    }

    /// <summary>The card hand held out to read, 0.35 m ahead of and below the eye, and the eyes on the card.</summary>
    IEnumerator CardReadPose(bool left)
    {
        HeadFrame(out var head, out var forward, out var right);
        yield return MoveTrack(
            left,
            head + forward * 0.35f + Vector3.down * 0.35f + (left ? -right : right) * 0.1f,
            0.4f
        );
        yield return Wait(0.2f);
        var card = PassCard.Instance;
        if (card != null && card.CardRect != null)
            LookAtPoint(CentreOf(card.CardRect));
        yield return Wait(0.4f);
        yield return GlanceSettled(0.5f);
    }

    static readonly Vector3[] cardCorners = new Vector3[4];

    /// <summary>The most card samples the drawn arms may hide from the worse eye: a left glove hid 2 to 6 of 525 at
    /// world scale 1.10 at the 0.10 gap both hands share, one launch in five past the old 1% (#360); the right hand hides
    /// none.</summary>
    const int MaxCardHidden = 2;

    /// <summary>Why the arms as drawn hide part of the card from an eye (the worse of the two), or null: at most
    /// <see cref="MaxCardHidden"/> samples, with no rim allowed, since START ends 9 mm short of the card's edge.
    /// <see cref="PageViewJudge"/>'s capsules are half as thick as the drawn wrist and passed a glove over half of
    /// START (#360).</summary>
    static string CardHidden(string where, out string note)
    {
        note = "";
        var card = PassCard.Instance != null ? PassCard.Instance.CardRect : null;
        var cam = VRRig.Instance != null ? VRRig.Instance.HeadCamera : null;
        var c = Character.localCharacter;
        if (card == null || cam == null || c == null)
            return "the card, the head camera or the character is gone";
        card.GetWorldCorners(cardCorners);
        var labels = new List<string>();
        var arms = DrawnArms(c, labels);
        if (arms.Length == 0)
            return "no drawn arm was found: the card's cover was not measured";
        int worst = HiddenByArms(cam, cardCorners, arms, out int samples);
        float visible = 1f - (float)worst / samples;
        note = F(
            $"; as drawn, the arms ({arms.Length / 3} triangles) hide {worst} of {samples} card samples from the worse eye at {where}"
        );
        Plugin.Log.LogInfo("[selftest] card-view" + note);
        LogCardPose(where, c, card);
        if (worst > 0)
            LogCardCover(where, cam, arms, labels);
        return worst <= MaxCardHidden
            ? null
            : F(
                $"the drawn glove or sleeve hides part of the card, {visible:0.000} visible (at most {MaxCardHidden} samples hidden)"
            ) + note;
    }

    /// <summary>Which drawn parts hide the card in <see cref="cardCorners"/> from each eye, and where on it (#360): per
    /// part (<see cref="DrawnArms"/>'s labels), the hidden samples and their box on the card, u from the barcode end (0)
    /// to the START end (1), v from the bottom (0) to the top (1). The left hand holds the barcode end, the right START.</summary>
    static void LogCardCover(
        string where,
        Camera cam,
        System.Numerics.Vector3[] arms,
        List<string> labels
    )
    {
        var hits = new List<MeshHit>();
        foreach (var which in new[] { Camera.StereoscopicEye.Left, Camera.StereoscopicEye.Right })
        {
            var view = cam.stereoEnabled ? cam.GetStereoViewMatrix(which) : cam.worldToCameraMatrix;
            hits.Clear();
            int hidden = PageCover.MeshHides(
                view.inverse.MultiplyPoint(Vector3.zero).N(),
                cardCorners[0].N(),
                cardCorners[1].N(),
                cardCorners[2].N(),
                cardCorners[3].N(),
                arms,
                out _,
                hits
            );
            if (hidden == 0)
                continue;
            var parts = new Dictionary<string, Vector4>(StringComparer.Ordinal);
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var h in hits)
            {
                var part = h.Triangle < labels.Count ? labels[h.Triangle] : "?";
                var box = parts.TryGetValue(part, out var b)
                    ? new Vector4(
                        Mathf.Min(b.x, h.U),
                        Mathf.Max(b.y, h.U),
                        Mathf.Min(b.z, h.V),
                        Mathf.Max(b.w, h.V)
                    )
                    : new Vector4(h.U, h.U, h.V, h.V);
                parts[part] = box;
                counts[part] = counts.TryGetValue(part, out int n) ? n + 1 : 1;
            }
            var line = new System.Text.StringBuilder(
                F($"[selftest] card-cover {where}, {which} eye: {hidden} hidden by")
            );
            foreach (var kv in parts)
                line.Append(
                    F(
                        $" {kv.Key} {counts[kv.Key]} at u {kv.Value.x:0.00}-{kv.Value.y:0.00} v {kv.Value.z:0.00}-{kv.Value.w:0.00};"
                    )
                );
            Plugin.Log.LogInfo(line.ToString());
        }
    }

    /// <summary>The card hand's chain and the card in the head's frame, centimetres, x mirrored for the left hand so the
    /// two hands' lines compare term by term (#360: only the left hand hides the card): the controller, the hold point
    /// the card is posed from, the drawn hand, elbow and shoulder, the controller's and drawn hand's axes, the card's
    /// centre, right axis and normal, and the torso's yaw from the head's.</summary>
    static void LogCardPose(string where, Character c, RectTransform card)
    {
        var rig = VRRig.Instance;
        var pass = PassCard.Instance;
        if (rig == null || pass == null || pass.Hand < 0)
            return;
        bool left = pass.Hand == 0;
        var head = rig.Head;
        var inv = Quaternion.Inverse(head.rotation);
        Vector3 Mirror(Vector3 l) => left ? new Vector3(-l.x, l.y, l.z) : l;
        string P(Vector3 p)
        {
            var l = Mirror(inv * (p - head.position)) * 100f;
            return F($"({l.x:0.0} {l.y:0.0} {l.z:0.0})");
        }
        string D(Vector3 d)
        {
            var l = Mirror(inv * d);
            return F($"({l.x:0.00} {l.y:0.00} {l.z:0.00})");
        }
        var parts = c.refs.ragdoll.partDict;
        string Part(BodypartType type) =>
            parts.TryGetValue(type, out var part)
                ? P(DrawnHands.DrawnBone(part.transform).position)
                : "none";
        var ctrl = rig.Hand(left);
        var hand = parts.TryGetValue(left ? BodypartType.Hand_L : BodypartType.Hand_R, out var hp)
            ? DrawnHands.DrawnBone(hp.transform)
            : null;
        card.GetWorldCorners(cardCorners);
        var centre = (cardCorners[0] + cardCorners[2]) * 0.5f;
        var across = (cardCorners[3] - cardCorners[0]).normalized;
        var normal = Vector3.Cross(cardCorners[1] - cardCorners[0], across).normalized;
        float torsoYaw = parts.TryGetValue(BodypartType.Torso, out var torso)
            ? Vector3.SignedAngle(
                Vector3.ProjectOnPlane(head.forward, Vector3.up),
                Vector3.ProjectOnPlane(torso.transform.forward, Vector3.up),
                Vector3.up
            )
            : float.NaN;
        Plugin.Log.LogInfo(
            F(
                $"[selftest] card-pose {where}, {(left ? "left" : "right")} hand, x mirrored for the left, cm from the eye in its frame: controller {P(ctrl.position)} fwd {D(ctrl.forward)} up {D(ctrl.up)}, hold point {P(UI.Passport.HandBook.HoldPoint(rig, left))}, drawn hand {(hand != null ? P(hand.position) + " fwd " + D(hand.forward) + " up " + D(hand.up) : "none")}, elbow {Part(left ? BodypartType.Elbow_L : BodypartType.Elbow_R)}, shoulder {Part(left ? BodypartType.Arm_L : BodypartType.Arm_R)}, card centre {P(centre)} right {D(left ? -across : across)} normal {D(normal)}, torso yaw {(left ? -torsoYaw : torsoYaw):0} deg, rig scale {rig.Scale:0.000}"
            )
        );
    }

    /// <summary>The card in <see cref="cardCorners"/> lies between the eye and <paramref name="point"/>, more than
    /// <paramref name="margin"/> metres nearer; <paramref name="on"/> is where, 0 to 1 along its width and height.</summary>
    static bool BehindCard(Vector3 eye, Vector3 point, float margin, out Vector2 on)
    {
        on = default;
        var across = cardCorners[3] - cardCorners[0];
        var up = cardCorners[1] - cardCorners[0];
        var plane = new Plane(cardCorners[0], cardCorners[1], cardCorners[2]);
        var ray = new Ray(eye, point - eye);
        if (!plane.Raycast(ray, out float at) || at > Vector3.Distance(eye, point) - margin)
            return false;
        var hit = ray.GetPoint(at) - cardCorners[0];
        on = new Vector2(
            Vector3.Dot(hit, across) / across.sqrMagnitude,
            Vector3.Dot(hit, up) / up.sqrMagnitude
        );
        return on.x is > 0f and < 1f && on.y is > 0f and < 1f;
    }

    /// <summary>Part of the wrist's stamina bar, read along its middle line, is behind the page in
    /// <see cref="cardCorners"/> as the eye sees it.</summary>
    static bool WristBarBehind(Vector3 eye)
    {
        var corners = new Vector3[4];
        HudSplit.WristPlate.rectTransform.GetWorldCorners(corners);
        var from = (corners[0] + corners[1]) * 0.5f;
        var to = (corners[3] + corners[2]) * 0.5f;
        for (int i = 0; i <= 10; i++)
            if (BehindCard(eye, Vector3.Lerp(from, to, i / 10f), 0.01f, out _))
                return true;
        return false;
    }

    static bool CardCorners(Vector3[] corners)
    {
        var card = PassCard.Instance != null ? PassCard.Instance.CardRect : null;
        if (card != null)
            card.GetWorldCorners(corners);
        return card != null;
    }

    /// <summary>What <see cref="WristBehindPage"/> judged.</summary>
    string wristNote;

    /// <summary>The free hand brings its wrist bar behind the middle of the page the other hand holds, where nothing of
    /// ours may lie over the page (<see cref="PageFace"/>, #374, #375), and parks again. Nothing to judge when the bar is
    /// on the page's hand (vr.623 for a right-handed player) or not on a wrist.</summary>
    IEnumerator WristBehindPage(
        bool free,
        Func<Vector3[], bool> corners,
        Transform page,
        string shot
    )
    {
        wristNote = "; no wrist bar on the free hand to put behind the page";
        if (!WristBarOn(free))
            yield break;
        yield return BringWristBehind(
            free,
            () =>
            {
                corners(cardCorners);
                return (cardCorners[0] + cardCorners[2]) * 0.5f;
            }
        );
        corners(cardCorners);
        bool behind = WristBarBehind(VRRig.Instance.HeadCamera.transform.position);
        // Before the shot: it turns the head, and the page turns with it.
        yield return PageFace("the free wrist behind it", corners, page);
        yield return ShotAt(shot, (cardCorners[0] + cardCorners[2]) * 0.5f);
        if (faceWhy != null)
            Fail(faceWhy);
        else if (!behind)
            Fail(F($"staging: the wrist bar at {HudSplit.WristPosition} is not behind the page"));
        else
            wristNote = faceNote;
        yield return ParkFreeHand(!free);
    }

    /// <summary>The <paramref name="left"/> wrist shows the stamina bar now.</summary>
    static bool WristBarOn(bool left) =>
        HudSplit.WristValid
        && UIWorldFeature.Settings.WristLeft == left
        && HudSplit.WristPlate != null
        && HudSplit.WristPlate.gameObject.activeInHierarchy;

    /// <summary>Moves the <paramref name="left"/> hand until its wrist bar is 0.1 m (real) behind a page's
    /// <paramref name="centre"/>, as the eye sees it.</summary>
    IEnumerator BringWristBehind(bool left, Func<Vector3> centre)
    {
        var rig = VRRig.Instance;
        // Twice: the hand turns as it moves, which carries the bar with it.
        for (int leg = 0; leg < 2; leg++)
        {
            var page = centre();
            var away = (page - rig.Head.position).normalized;
            var error = page + away * RealScale.World(0.1f) - HudSplit.WristPosition;
            var goal = rig.Origin.TransformPoint(Script(left).Position) + error;
            yield return MoveTo(left, () => goal, 0.4f);
            yield return Wait(0.2f);
        }
    }

    /// <summary>The local arms as drawn this frame, world triangles (three corners each): every drawn skin baked, with
    /// the triangles whose corners all lie nearest an arm's drawn bone (<see cref="DrawnHandSize"/>'s rule: the source
    /// mesh's weights are not readable). The bake is in the renderer's position and rotation, without its scale. With
    /// <paramref name="labels"/>, one entry a triangle: the skin and the real bone nearest its first corner.</summary>
    static System.Numerics.Vector3[] DrawnArms(Character c, List<string> labels = null)
    {
        var parts = c.refs.ragdoll.partDict;
        if (
            !parts.TryGetValue(BodypartType.Arm_L, out var armL)
            || !parts.TryGetValue(BodypartType.Arm_R, out var armR)
        )
            return Array.Empty<System.Numerics.Vector3>();
        var into = new List<System.Numerics.Vector3>();
        var baked = new Mesh();
        foreach (var skin in c.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            if (
                !skin.enabled
                || skin.forceRenderingOff
                || skin.sharedMesh == null
                || skin.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly
            )
                continue;
            var real = DrawnHands.Bones(skin);
            var drawn = skin.bones;
            var at = new Vector3[drawn.Length];
            var ofArm = new bool[drawn.Length];
            for (int i = 0; i < drawn.Length; i++)
            {
                at[i] = drawn[i] != null ? drawn[i].position : Vector3.positiveInfinity;
                var bone = i < real.Length ? real[i] : null;
                ofArm[i] =
                    bone != null
                    && (bone.IsChildOf(armL.transform) || bone.IsChildOf(armR.transform));
            }
            if (Array.IndexOf(ofArm, true) < 0)
                continue;
            skin.BakeMesh(baked, false);
            var verts = baked.vertices;
            var arm = new bool[verts.Length];
            var nearest = new int[verts.Length];
            var pose = Matrix4x4.TRS(skin.transform.position, skin.transform.rotation, Vector3.one);
            for (int v = 0; v < verts.Length; v++)
            {
                verts[v] = pose.MultiplyPoint3x4(verts[v]);
                int best = 0;
                for (int i = 1; i < at.Length; i++)
                {
                    if ((at[i] - verts[v]).sqrMagnitude < (at[best] - verts[v]).sqrMagnitude)
                        best = i;
                }
                arm[v] = ofArm[best];
                nearest[v] = best;
            }
            var triangles = baked.triangles;
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                if (!arm[triangles[t]] || !arm[triangles[t + 1]] || !arm[triangles[t + 2]])
                    continue;
                for (int k = 0; k < 3; k++)
                    into.Add(verts[triangles[t + k]].N());
                if (labels != null)
                {
                    int b = nearest[triangles[t]];
                    labels.Add(
                        skin.name + "/" + (b < real.Length && real[b] != null ? real[b].name : "?")
                    );
                }
            }
        }
        Destroy(baked);
        return into.ToArray();
    }

    /// <summary>One hand's laser (<paramref name="left"/>) on a button of the card (the card hand stays put), aimed
    /// from 0.15 m in front of the card, under its lower edge and past its free-side edge, so the laser arm stays
    /// outside the card as the eye sees it (run d1: aimed from beside the head, the hand hid Start, 0.61 visible). On
    /// the first aim the card's cover is judged as at the read pose. Re-aimed until it hovers the button (the look
    /// turns the head, which turns the card), then a pull.</summary>
    IEnumerator CardLaserClick(bool left, Button button)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var rect = PassCard.Instance != null ? PassCard.Instance.CardRect : null;
            if (rect == null)
                AimLaser(left, CentreOf(button.transform));
            else
            {
                rect.GetWorldCorners(cardCorners);
                var mid = (cardCorners[0] + cardCorners[2]) * 0.5f;
                var across = cardCorners[3] - cardCorners[0];
                var up = cardCorners[1] - cardCorners[0];
                var n = Vector3.Cross(across, up).normalized;
                if (Vector3.Dot(n, VRRig.Instance.Head.position - mid) < 0f)
                    n = -n;
                var from =
                    mid
                    + (left ? -across.normalized : across.normalized)
                        * (across.magnitude * 0.5f + 0.1f)
                    - up.normalized * (up.magnitude * 0.5f + 0.08f)
                    + n * 0.15f;
                AimLaserFrom(
                    left,
                    VRRig.Instance.Origin.InverseTransformPoint(from),
                    CentreOf(button.transform)
                );
            }
            yield return Wait(0.3f);
            if (attempt == 0 && rect != null)
            {
                rect.GetWorldCorners(cardCorners); // the look turned the head, and the card follows the eyes
                var aimWhy = PageViewJudge(
                    "boarding card (aiming)",
                    !left,
                    cardCorners,
                    rect,
                    float.NaN,
                    MasterGuidebookCoverVisible,
                    "the laser aim (vr.623)",
                    out _,
                    out _
                );
                // Read, not judged: where the laser arm hangs is this test's pose, not the product's.
                CardHidden("the laser aim", out _);
                if (aimWhy != null)
                {
                    Fail("the laser arm hides part of the card from the eye: " + aimWhy);
                    yield break;
                }
            }
            var over = LaserPointer.Over;
            if (
                LaserPointer.OverLeft == left
                && over != null
                && over.transform.IsChildOf(button.transform)
            )
                break;
        }
        yield return LaserClick(left);
    }

    /// <summary>Takes the card 0.45 m (real) from the slot toward the eye, which arms the insert, and looks at the
    /// slot as a player does before putting the card in.</summary>
    IEnumerator ArmCard(bool left)
    {
        cardMiss = null;
        var card = PassCard.Instance;
        if (card == null || card.Hand != (left ? 0 : 1) || card.CardRect == null)
        {
            cardMiss = "no card in that hand";
            yield break;
        }
        LookAtPoint(card.Slot);
        var slot = card.Slot;
        var toEye = (VRRig.Instance.Head.position - slot).normalized;
        yield return CardTo(left, slot + toEye * RealScale.World(0.45f), 0.5f);
        if (cardMiss == null && !card.Armed)
            cardMiss = F(
                $"the insert did not arm (card {card.NearestDistance:0.00} m from the slot, arms past {RealScale.World(BoardingCard.ArmDistance):0.00} m)"
            );
    }

    /// <summary><see cref="CardOverSlot"/> then <see cref="PushCard"/>: the whole insert after <see cref="ArmCard"/>.</summary>
    IEnumerator InsertCard(bool left)
    {
        yield return CardOverSlot(left);
        if (cardMiss == null)
            yield return PushCard(left);
    }

    /// <summary>The card centre 0.2 m (real) above the slot along its outward axis: close, not yet touching.</summary>
    IEnumerator CardOverSlot(bool left)
    {
        var card = PassCard.Instance;
        yield return CardTo(left, card.Slot + card.SlotOut * RealScale.World(0.2f), 0.4f);
    }

    /// <summary>The card centre onto the slot (5 cm out along its axis): inside the touch radius and on the cone's
    /// axis, whichever card point ends nearest.</summary>
    IEnumerator PushCard(bool left)
    {
        var card = PassCard.Instance;
        yield return CardTo(left, card.Slot + card.SlotOut * RealScale.World(0.05f), 0.4f);
        for (int i = 0; i < 3; i++)
            yield return null;
    }

    /// <summary>Moves the card hand so the card centre lands on <paramref name="target"/>: one eased move, then up to
    /// two short corrections from a fresh measure. Sets <see cref="cardMiss"/> past arm's reach.</summary>
    IEnumerator CardTo(bool left, Vector3 target, float seconds)
    {
        cardMiss = null;
        var rig = VRRig.Instance;
        for (int leg = 0; leg < 3; leg++)
        {
            var card = PassCard.Instance;
            if (card == null || card.CardRect == null)
            {
                cardMiss = "the card is gone";
                yield break;
            }
            var error = target - CentreOf(card.CardRect);
            if (leg > 0 && error.magnitude < RealScale.World(0.02f))
                break;
            var goal = rig.Origin.TransformPoint(Script(left).Position) + error;
            yield return MoveTo(left, () => goal, leg == 0 ? seconds : 0.15f);
            for (int i = 0; i < 3; i++)
                yield return null;
        }
        if (OverReach(left) is { } far)
            cardMiss = far;
    }
}
