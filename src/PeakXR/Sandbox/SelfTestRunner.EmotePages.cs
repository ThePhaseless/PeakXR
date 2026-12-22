using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.UI.Wheels;
using PeakXR.UI.World;
using PeakXR.VR;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>The emote wheel's pages, turned by the opening hand's stick (#439).</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Most the body may move level (m) and the rig may turn (degrees) while flicks turn pages.</summary>
    const float EmotePagesWalk = 0.1f;
    const float EmotePagesTurn = 1f;

    // Resolved by the step: a member the game renamed fails it, not the whole runner.
    AccessTools.FieldRef<EmoteWheel, EmoteWheelData> emotePagesChosen;
    AccessTools.FieldRef<CharacterAnimations, bool> emotePagesEmoting;

    /// <summary>What <see cref="EmotePagesWatch"/> saw at every end of frame since <see cref="Begin"/>.</summary>
    sealed class EmotePagesSeen
    {
        public bool On = true;

        /// <summary>Frames of the whole step a page button of the game showed on the open wheel, and all open frames.</summary>
        public int Buttons;
        public int Open;

        public int Turns;
        public float Walked;
        public float Turned;
        public bool Emoted;
        public bool Scrolled;

        int page;
        Vector3 from;
        float yaw;

        public void Begin(EmoteWheel wheel)
        {
            Turns = 0;
            Walked = Turned = 0f;
            Emoted = Scrolled = false;
            page = UIWheelsFeature.WheelPage(wheel);
            from = Character.localCharacter.Center;
            yaw = VRRig.Instance.Origin.eulerAngles.y;
        }

        public void Sample(EmoteWheel wheel, bool open, bool emoting)
        {
            var c = Character.localCharacter;
            if (open)
            {
                Open++;
                if (
                    wheel.nextButton.gameObject.activeSelf || wheel.prevButton.gameObject.activeSelf
                )
                    Buttons++;
            }
            int now = UIWheelsFeature.WheelPage(wheel);
            Turns += Mathf.Abs(now - page);
            page = now;
            Walked = Mathf.Max(Walked, FlatDistance(c.Center, from));
            Turned = Mathf.Max(
                Turned,
                Mathf.Abs(Mathf.DeltaAngle(yaw, VRRig.Instance.Origin.eulerAngles.y))
            );
            Emoted |= emoting;
            Scrolled |=
                c.input.scrollForwardWasPressed
                || c.input.scrollForwardIsPressed
                || c.input.scrollBackwardWasPressed
                || c.input.scrollBackwardIsPressed;
        }
    }

    IEnumerator EmotePagesWatch(EmoteWheel wheel, EmotePagesSeen seen)
    {
        var endOfFrame = new WaitForEndOfFrame();
        while (true)
        {
            yield return endOfFrame;
            // Asked after the wait: the step may have ended, or stopped VR, in the frame that just closed.
            if (!seen.On || wheel == null || Character.localCharacter == null)
                yield break;
            seen.Sample(
                wheel,
                GUIManager.instance.emoteWheel.activeInHierarchy,
                emotePagesEmoting(Character.localCharacter.refs.animations)
            );
        }
    }

    /// <summary>
    /// vr.674 (#439): the emote wheel's page turns on a sideways flick of the hand that opened it, each hand in turn. A
    /// stick already over as the wheel opens, a held one and one pushed straight across turn nothing; past the last page
    /// the hand gets an end stop. The other hand's stick up and down turns no page and switches no slot, the game's page
    /// buttons never show, and no flick walks, turns, scrolls or plays an emote. The hand and the laser pick from the page
    /// shown, also when it turns under them. A flick still held as the wheel closes does not walk. Then the same with a
    /// rope spool in hand, whose up and down is scroll, and as a Vive wand, where the other hand's pad turns the page.
    /// Last, the game's buttons are back once VR stops with the wheel open, and in flat play.
    /// </summary>
    IEnumerator EmotePagesStep()
    {
        var gui = GUIManager.instance;
        var pointer = UIWorldFeature.Settings?.PointerHand;
        var wheel =
            gui != null && gui.emoteWheel != null
                ? gui.emoteWheel.GetComponentInChildren<EmoteWheel>(true)
                : null;
        if (
            wheel == null
            || wheel.pages != 2
            || pointer == null
            || !Plugin.Settings.TryGetEntry<string>("Input", "DominantHand", out var dominant)
        )
        {
            Fail(
                $"needs the emote wheel with 2 pages (has {(wheel != null ? wheel.pages : 0)}) and the PointerHand and DominantHand settings"
            );
            yield break;
        }
        emotePagesChosen = GameMember.Field<EmoteWheel, EmoteWheelData>("chosenEmoteData");
        emotePagesEmoting = GameMember.Field<CharacterAnimations, bool>("emoting");
        EmotePlayPin();
        string handWas = dominant.Value;
        var pointerWas = pointer.Value;
        var seen = new EmotePagesSeen();
        OnRestore(() =>
        {
            seen.On = false;
            dominant.Value = handWas;
            pointer.Value = pointerWas;
            scriptLeft.WandPad = scriptRight.WandPad = false;
        });
        seen.Begin(wheel);
        StartCoroutine(EmotePagesWatch(wheel, seen));
        var notes = new List<string>();
        foreach (bool main in new[] { false, true })
        {
            dominant.Value = main ? "Left" : "Right";
            yield return Frames(3);
            if (VRInput.LeftHanded != main)
            {
                Fail($"Input.DominantHand {dominant.Value} did not make that the main hand");
                yield break;
            }
            pointer.Value = main ? PointerHandMode.Left : PointerHandMode.Right;
            yield return EmotePagesFlicks(!main, wheel, seen, notes);
            if (!stepOk)
                yield break;
            yield return EmotePagesPicks(!main, wheel, notes);
            if (!stepOk)
                yield break;
            yield return EmotePagesHeldClose(!main, wheel, seen, notes);
            if (!stepOk)
                yield break;
        }
        pointer.Value = pointerWas;
        yield return EmotePagesWand(!VRInput.LeftHanded, wheel, seen, notes);
        if (!stepOk)
            yield break;
        if (seen.Open == 0 || seen.Buttons > 0)
        {
            Fail($"the game's page buttons showed on {seen.Buttons} of {seen.Open} open frames");
            yield break;
        }
        notes.Add($"no page button on {seen.Open} open frames");
        // The game's buttons come back from here on.
        seen.On = false;
        yield return EmotePagesFlat(!VRInput.LeftHanded, wheel, notes);
        if (stepOk)
            stepNote = string.Join("; ", notes);
    }

    /// <summary>Pushes a stick and holds it there for <paramref name="seconds"/>.</summary>
    IEnumerator EmotePagesPush(bool hand, float x, float y = 0f, float seconds = 0.2f)
    {
        Script(hand).Stick = new Vector2(x, y);
        yield return Wait(seconds);
    }

    /// <summary>Holds the emote button until the wheel is up on page <paramref name="page"/> and has settled.</summary>
    IEnumerator EmotePagesOpen(bool hand, EmoteWheel wheel, int page)
    {
        UIWheelsFeature.WheelPage(wheel) = page;
        Script(hand).Secondary = true;
        yield return Until(
            () => GUIManager.instance.emoteWheel.activeInHierarchy,
            2f,
            "emote wheel did not open"
        );
        yield return Wait(0.3f);
    }

    IEnumerator EmotePagesClose(bool hand)
    {
        Script(hand).Secondary = false;
        yield return Until(
            () => !GUIManager.instance.emoteWheel.activeInHierarchy,
            1f,
            "emote wheel did not close"
        );
    }

    /// <summary>Fails the step unless the wheel shows <paramref name="page"/> (from 0).</summary>
    void EmotePagesExpect(EmoteWheel wheel, int page, string when)
    {
        int at = UIWheelsFeature.WheelPage(wheel);
        if (at != page)
            Fail($"{when}: page {at + 1}, not {page + 1}");
    }

    void EmotePagesExpect(EmoteWheel wheel, EmoteWheelData want, string when)
    {
        var got = emotePagesChosen(wheel);
        if (got != want)
            Fail(
                $"{when}: chosen '{(got != null ? got.anim : "nothing")}', not '{(want != null ? want.anim : "nothing")}'"
            );
    }

    /// <summary>The flicks themselves, on a wheel left open on page 2.</summary>
    IEnumerator EmotePagesFlicks(
        bool hand,
        EmoteWheel wheel,
        EmotePagesSeen seen,
        List<string> notes
    )
    {
        var c = Character.localCharacter;
        string side = Side(hand);
        // The stick goes over before the wheel is up: an old push, not a flick.
        UIWheelsFeature.WheelPage(wheel) = 0;
        Script(hand).Secondary = true;
        yield return Wait(0.35f);
        Script(hand).Stick = new Vector2(1f, 0f);
        yield return EmotePagesOpen(hand, wheel, 0);
        if (!stepOk)
            yield break;
        EmotePagesExpect(wheel, 0, $"{side}: stick already right as the wheel opened");
        // Long enough for the steps that push took to run out.
        yield return EmotePagesPush(hand, 0f, seconds: 0.8f);

        seen.Begin(wheel);
        yield return EmotePagesPush(hand, 1f, seconds: 0.5f);
        EmotePagesExpect(wheel, 1, $"{side}: flicked right and held");
        EmotePagesExpect(wheel, null, $"{side}: flicked right, hand still");
        if (seen.Turns != 1)
            Fail($"{side}: one held flick turned {seen.Turns} pages");
        var label = RadialWheels.PageLabel;
        string text = label != null ? label.text : "no label";
        if (!text.StartsWith("Page 2/2", StringComparison.Ordinal))
            Fail($"{side}: the page label reads '{text}'");
        if (!stepOk)
            yield break;
        float em = ReadableText.Degrees(
            label.fontSize * Mathf.Abs(label.rectTransform.lossyScale.y),
            Vector3.Distance(VRRig.Instance.Head.position, label.rectTransform.position)
        );
        if (em < ReadableText.MinDegrees)
            Fail(F($"{side}: the page label is {em:0.00} deg, under {ReadableText.MinDegrees}"));
        // White letters over sunlit sand read only on their plate, and only where it reaches.
        var plate = label.transform.parent.GetComponent<UnityEngine.UI.Image>();
        var letters = label.textBounds;
        var room = plate != null ? plate.rectTransform.rect.size : Vector2.zero;
        if (
            plate == null
            || !plate.isActiveAndEnabled
            || plate.color.a < 0.8f
            || letters.size.x > room.x
            || letters.size.y > room.y
        )
            Fail(
                F(
                    $"{side}: the page label's letters ({letters.size.x:0}x{letters.size.y:0}) have no dark plate behind them ({room.x:0}x{room.y:0})"
                )
            );
        yield return ShotAt($"vr-674-page2-{side}", WheelAim(wheel));

        yield return EmotePagesPush(hand, -1f);
        EmotePagesExpect(wheel, 1, $"{side}: straight across to the left");
        yield return EmotePagesPush(hand, 0f);
        float mark = CueMark();
        yield return EmotePagesPush(hand, 1f);
        EmotePagesExpect(wheel, 1, $"{side}: flicked right on the last page");
        yield return ExpectFeel(hand, CueFeel.EndStop, mark);
        yield return EmotePagesPush(hand, 0f);
        yield return EmotePagesPush(hand, -1f);
        EmotePagesExpect(wheel, 0, $"{side}: flicked left");
        yield return EmotePagesPush(hand, 0f);
        mark = CueMark();
        yield return EmotePagesPush(hand, -1f);
        EmotePagesExpect(wheel, 0, $"{side}: flicked left on the first page");
        yield return ExpectFeel(hand, CueFeel.EndStop, mark);
        yield return EmotePagesPush(hand, 0f);
        yield return EmotePagesPush(hand, 1f);
        EmotePagesExpect(wheel, 1, $"{side}: flicked right again");
        yield return EmotePagesPush(hand, 0f);

        var slot = c.refs.items.currentSelectedSlot;
        var last = c.refs.items.lastSelectedSlot;
        foreach (float y in new[] { 1f, -1f })
        {
            yield return EmotePagesPush(!hand, 0f, y);
            EmotePagesExpect(wheel, 1, $"{side}: the other stick {(y > 0f ? "up" : "down")}");
            yield return EmotePagesPush(!hand, 0f);
        }
        if (
            !slot.Equals(c.refs.items.currentSelectedSlot)
            || !last.Equals(c.refs.items.lastSelectedSlot)
        )
            Fail($"{side}: the other stick switched the hotbar slot with the wheel open");
        var moved = F($"walked {seen.Walked:0.00} m, turned {seen.Turned:0.0} deg");
        if (seen.Walked >= EmotePagesWalk || seen.Turned >= EmotePagesTurn || seen.Emoted)
            Fail($"{side}: the flicks {moved}, emote played {seen.Emoted}");
        notes.Add(F($"{side}: label {em:0.00} deg, flicks {moved}"));
    }

    /// <summary>On the wheel <see cref="EmotePagesFlicks"/> left on page 2: the hand and the laser pick its emotes, and the
    /// hand's pick plays on letting go.</summary>
    IEnumerator EmotePagesPicks(bool hand, EmoteWheel wheel, List<string> notes)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        string side = Side(hand);
        var slice = EmotePlaySlice(
            wheel,
            null,
            GameMember.Field<EmoteWheelSlice, EmoteWheelData>("emoteData")
        );
        if (slice == null)
        {
            Fail("no emote on page 2 to pick");
            yield break;
        }
        int at = Array.IndexOf(wheel.slices, slice);
        var first = wheel.data[at];
        var second = wheel.data[at + 8];
        var start = Script(hand).Position;
        var across =
            Quaternion.AngleAxis(EmotePlaySliceTurn, slice.transform.forward) * slice.transform.up;
        // As EmotePlayPick: most of the way across the drawn ring.
        var over =
            start
            + rig.Origin.InverseTransformVector(
                across * (UIWheelsFeature.Size.Value * 0.5f * 0.85f)
            );
        yield return MoveTrack(hand, over, 0.3f);
        yield return Wait(0.3f);
        EmotePagesExpect(wheel, second, $"{side}: hand on a slice of page 2");
        yield return MoveTrack(hand, start, 0.3f);
        yield return Wait(0.3f);
        EmotePagesExpect(wheel, null, $"{side}: hand back in the centre");
        if (!stepOk)
            yield break;

        // The other hand's laser from beside the eye, on the middle of the same slice's drawn wedge.
        var rest = Script(!hand).Position;
        HeadFrame(out var head, out var forward, out _);
        yield return MoveTrack(!hand, head + Vector3.down * 0.2f + forward * 0.1f, 0.3f);
        var rect = (RectTransform)slice.transform;
        float angle = WheelSegment.MidDegrees * Mathf.Deg2Rad;
        var middle = rect.TransformPoint(
            new Vector3(-Mathf.Sin(angle), Mathf.Cos(angle), 0f)
                * (WheelSegment.MidFraction * rect.rect.width)
        );
        HoldTurn(
            !hand,
            HandLook(rig.Origin.InverseTransformPoint(middle) - Script(!hand).Position, Vector3.up)
        );
        yield return Wait(0.3f);
        EmotePagesExpect(wheel, second, $"{side}: the other hand's laser on a slice of page 2");
        yield return EmotePagesPush(hand, -1f);
        EmotePagesExpect(wheel, 0, $"{side}: flicked left under the laser");
        EmotePagesExpect(wheel, first, $"{side}: page 1 under the resting laser");
        yield return EmotePagesPush(hand, 0f);
        yield return EmotePagesPush(hand, 1f);
        EmotePagesExpect(wheel, 1, $"{side}: flicked right under the laser");
        EmotePagesExpect(wheel, second, $"{side}: page 2 under the resting laser");
        yield return EmotePagesPush(hand, 0f);
        FreeTurn(!hand);
        yield return MoveTrack(!hand, rest, 0.3f);

        yield return MoveTrack(hand, over, 0.3f);
        yield return Wait(0.3f);
        EmotePagesExpect(wheel, second, $"{side}: hand on the slice before letting go");
        if (!stepOk)
            yield break;
        yield return EmotePagesClose(hand);
        yield return Until(
            () => emotePagesEmoting(c.refs.animations),
            1f,
            $"{side}: '{second.anim}' from page 2 did not start"
        );
        notes.Add($"{side}: played '{second.anim}' from page 2");
        yield return MoveTrack(hand, start, 0.3f);
        yield return Until(
            () => !emotePagesEmoting(c.refs.animations) && c.data.isGrounded,
            6f,
            $"{side}: '{second.anim}' did not end"
        );
    }

    /// <summary>A flick still held as the wheel closes: no walk until the stick was centred, then it walks again.</summary>
    IEnumerator EmotePagesHeldClose(
        bool hand,
        EmoteWheel wheel,
        EmotePagesSeen seen,
        List<string> notes
    )
    {
        string side = Side(hand);
        yield return EmotePagesOpen(hand, wheel, 0);
        if (!stepOk)
            yield break;
        yield return EmotePagesPush(hand, 1f);
        EmotePagesExpect(wheel, 1, $"{side}: flicked right before letting go");
        yield return EmotePagesClose(hand);
        seen.Begin(wheel);
        yield return Wait(1f);
        float held = seen.Walked;
        if (held >= EmotePagesWalk)
            Fail(F($"{side}: the flick still held as the wheel closed walked {held:0.00} m"));
        yield return EmotePagesPush(hand, 0f);
        seen.Begin(wheel);
        yield return EmotePagesPush(hand, 1f, seconds: 0.8f);
        float again = seen.Walked;
        if (again < 0.2f)
            Fail(F($"{side}: centred and pushed again, the stick walked only {again:0.00} m"));
        yield return EmotePagesPush(hand, 0f, seconds: 0.5f);
        notes.Add(F($"{side}: held through the close {held:0.00} m, pushed again {again:0.00} m"));
    }

    /// <summary>A rope spool in the main hand (its stick's up and down is scroll), first with sticks, then as a pair of
    /// Vive wands, whose other pad turns the page and also the player.</summary>
    IEnumerator EmotePagesWand(bool hand, EmoteWheel wheel, EmotePagesSeen seen, List<string> notes)
    {
        yield return GiveAndHold(FindItem(SandboxActions.Items, "RopeSpool"));
        if (!stepOk)
            yield break;
        yield return Wait(EquipWeldSettle);
        seen.Begin(wheel);
        yield return EmotePagesOpen(hand, wheel, 0);
        if (!stepOk)
            yield break;
        yield return EmotePagesPush(hand, 1f);
        EmotePagesExpect(wheel, 1, "spool in hand: flicked right");
        yield return EmotePagesPush(hand, 0f);
        yield return EmotePagesPush(hand, -1f);
        EmotePagesExpect(wheel, 0, "spool in hand: flicked left");
        yield return EmotePagesPush(hand, 0f);

        scriptLeft.WandPad = scriptRight.WandPad = true;
        yield return Wait(0.2f);
        yield return EmotePagesPush(hand, 1f);
        EmotePagesExpect(wheel, 0, "wand: the opening hand's own pad");
        yield return EmotePagesPush(hand, 0f);
        yield return EmotePagesPush(!hand, 1f);
        EmotePagesExpect(wheel, 1, "wand: the other pad clicked right");
        yield return EmotePagesPush(!hand, 0f);
        yield return EmotePagesPush(!hand, -1f);
        EmotePagesExpect(wheel, 0, "wand: the other pad clicked left");
        yield return EmotePagesPush(!hand, 0f);
        string text = RadialWheels.PageLabel != null ? RadialWheels.PageLabel.text : "no label";
        if (text != PageFlick.Label(0, 2, !hand, pad: true))
            Fail($"wand: the page label reads '{text}'");
        // A side click nearer the middle, which the pad still reports as one (WandPad.TurnSide). Held through the close.
        yield return EmotePagesPush(!hand, 0.6f);
        EmotePagesExpect(wheel, 1, "wand: the other pad clicked right at 0.6");
        // Fully over: past the snap turn's own threshold too.
        yield return EmotePagesPush(!hand, 1f);
        EmotePagesExpect(wheel, 1, "wand: the click slid out to the rim");
        yield return EmotePagesClose(hand);
        yield return Wait(0.5f);
        if (seen.Scrolled)
            Fail("a flick scrolled the rope spool");
        if (seen.Turned >= EmotePagesTurn)
            Fail(F($"wand: a pad click held through the close turned {seen.Turned:0.0} deg"));
        notes.Add(F($"spool and wand: no scroll, turned {seen.Turned:0.0} deg"));
        yield return EmotePagesPush(!hand, 0f);
        scriptLeft.WandPad = scriptRight.WandPad = false;
        yield return DropHeld();
    }

    /// <summary>VR stops with the wheel open: the game's page buttons are back before the next frame and PeakXR's label
    /// goes. Then a wheel opened flat shows them as in the vanilla game.</summary>
    IEnumerator EmotePagesFlat(bool hand, EmoteWheel wheel, List<string> notes)
    {
        var root = GUIManager.instance.emoteWheel;
        yield return EmotePagesOpen(hand, wheel, 0);
        if (!stepOk)
            yield break;
        string Buttons() =>
            $"next {wheel.nextButton.gameObject.activeSelf}, previous {wheel.prevButton.gameObject.activeSelf}";
        const string Vanilla = "next True, previous False";
        OnRestore(() => VRSession.SetActive(true));
        VRSession.SetActive(false);
        // Before any yield: the handlers ran inside the call, and the game shuts the wheel on its next Update.
        string stopped = Buttons();
        Script(hand).Secondary = false;
        // The label's Destroy lands at the end of the frame.
        yield return Frames(2);
        bool label = false;
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            label |= t.name.StartsWith("PeakXR", StringComparison.Ordinal);
        yield return Wait(0.5f);
        UIWheelsFeature.WheelPage(wheel) = 0;
        root.SetActive(true);
        string flat = Buttons();
        root.SetActive(false);
        VRSession.SetActive(true);
        yield return Wait(1.5f);
        if (stopped != Vanilla)
            Fail($"VR stopped with the wheel open: page buttons {stopped}, not {Vanilla}");
        if (label)
            Fail("VR stopped with the wheel open and left a PeakXR object under it");
        if (flat != Vanilla)
            Fail($"the wheel opened flat: page buttons {flat}, not {Vanilla}");
        notes.Add($"VR stop and flat play: {flat}");
    }
}
