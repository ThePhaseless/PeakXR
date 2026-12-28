using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.UI.Affordances;
using PeakXR.UI.Spatial;
using PeakXR.VR;
using UnityEngine;
using Zorro.Core;

namespace PeakXR.Sandbox;

/// <summary>
/// The <c>vr.6x</c> steps: ui.affordance. Scripted hands try things the game refuses and each step proves the whole
/// cue (<see cref="ExpectCue(bool, DenyReason, float, bool, float, bool)"/>: reason, ring, sound, haptic; or the buzz alone),
/// not just that the action failed.
/// </summary>
internal sealed partial class SelfTestRunner
{
    IEnumerator AffordanceSteps()
    {
        yield return HandStep("vr.60-deny-piton-range", 20f, DenyPitonStep());
        yield return HandStep("vr.675-far-marks", 60f, FarMarksStep());
        yield return HandStep("vr.61-deny-two-hands", 20f, DenyTwoHandStep());
        yield return HandStep("vr.62-deny-unusable", 20f, DenyUnusableStep());
        yield return HandStep("vr.63-sticky-throw", 25f, StickyThrowStep());
        yield return VRStep("vr.64-cue-in-menu", 20f, CueInMenuStep());
        yield return HandStep("vr.65-hints-off", 25f, HintsOffStep());
        yield return VRStep("vr.66-refusal-over-ambient", 10f, RefusalOverAmbientStep());
        yield return HandStep("vr.67-edge-ring", 15f, EdgeRingStep());
        yield return VRStep("vr.220-refusal-plate", 26f, RefusalPlateStep());
        yield return VRStep("vr.232-deny-retry-haptic", 10f, DenyRetryHapticStep());
        yield return VRStep("vr.233-haptic-detail", 10f, HapticDetailStep());
        yield return VRStep("vr.234-cue-volume", 10f, CueVolumeStep());
    }

    /// <summary>vr.234: <c>UI.CueVolume</c> scales the cue sounds on both paths (the game's SFX player and the
    /// fallback sources): at 2 and at 0.5 a notice played at full call volume goes out at
    /// <see cref="CueTones.Volume"/> (0.6 and 0.15), through the path asked for. The setting goes back. At 2 the note must
    /// also stand out of the listener's own mix, what the player hears (#327): the cue record ends where a source starts,
    /// and a mixer fade or a muted listener after it keeps the note from the ears.</summary>
    IEnumerator CueVolumeStep()
    {
        var entry = AffordanceFeature.CueVolume;
        if (!Affordance.Enabled || entry == null)
        {
            stepSkip = "ui.affordance not installed";
            yield break;
        }
        float saved = entry.Value;
        string note = "";
        try
        {
            var at =
                VRRig.Instance != null && VRRig.Instance.Head != null
                    ? VRRig.Instance.Head.position + VRRig.Instance.Head.forward * 0.5f
                    : Vector3.zero;
            var mix = new float[4096];
            float heard = 0f;
            // The first read only starts the recording (Unity allocates the listener's history then).
            MixLevel(mix);
            yield return Wait(0.2f);
            for (float end = Now + 0.4f; Now < end; )
            {
                heard = Mathf.Max(heard, MixLevel(mix));
                yield return null;
            }
            float around = heard;
            // The note as its clip has it, for how much of it must be left at the ears.
            var clip = CueTones.Make(CueSound.Notice, AudioSettings.outputSampleRate);
            System.Array.Resize(ref clip, mix.Length);
            float sent = CueTones.Level(clip, CueTones.NoticeHz, AudioSettings.outputSampleRate);
            note = F($"{CueTones.NoticeHz:0} Hz in the mix {around:0.0000} before; ");
            for (int pass = 0; pass < 4 && stepOk; pass++)
            {
                bool fallback = pass >= 2;
                float level = pass % 2 == 0 ? 2f : 0.5f;
                entry.Value = level;
                CueAudio.ForceFallback = fallback;
                if (!CueAudio.Play(CueSound.Notice, at, 1f))
                    Fail("the cue sound could not play");
                else if (CueAudio.LastWasFallback != fallback)
                    Fail($"sound went through the {(fallback ? "game's SFX player" : "fallback")}");
                else if (Mathf.Abs(CueAudio.LastVolume - CueTones.Volume(1f, level)) > 1e-4f)
                    Fail(
                        F(
                            $"CueVolume {level:0.0}: source volume {CueAudio.LastVolume:0.000}, expected {CueTones.Volume(1f, level):0.000}"
                        )
                    );
                else
                    note += F(
                        $"{(fallback ? "fallback" : "SFX")} x{level:0.0}: {CueAudio.LastVolume:0.00}"
                    );
                heard = 0f;
                // Past the note (0.22 s) and the block that still holds its end, and the SFX instance's 0.12 s cooldown.
                for (float end = Now + 0.4f; Now < end; )
                {
                    heard = Mathf.Max(heard, MixLevel(mix));
                    yield return null;
                }
                note += F($" ({heard:0.0000} in the mix); ");
                if (!stepOk || level < 1f)
                    continue;
                if (heard == 0f && around == 0f)
                    SetupFailed("the listener's mix is empty: no audio output runs: " + note);
                else if (heard <= Mathf.Max(MixOver * around, MixLeft * sent * CueAudio.LastVolume))
                    Fail(
                        $"the {(fallback ? "fallback's" : "SFX player's")} note started and is not heard in the listener's mix (faded out, or the game's volume is down): {note}"
                    );
            }
        }
        finally
        {
            CueAudio.ForceFallback = false;
            entry.Value = saved;
        }
        if (stepOk)
            stepNote = note;
    }

    /// <summary>How many times over the sound around it the notice's note stands in the mix when it is heard.</summary>
    const float MixOver = 3f;

    /// <summary>The least of what its source put out that must reach the mix (-34 dB): a fade of the whole mix takes the
    /// sound around it down too, so <see cref="MixOver"/> alone would pass it.</summary>
    const float MixLeft = 0.02f;

    /// <summary>The notice's note in the last 85 ms of what the listener put out (<paramref name="block"/> long), the louder
    /// ear. Read inside the game, before the system's mixer.</summary>
    static float MixLevel(float[] block)
    {
        float best = 0f;
        for (int ear = 0; ear < 2; ear++)
        {
            AudioListener.GetOutputData(block, ear);
            best = Mathf.Max(
                best,
                CueTones.Level(block, CueTones.NoticeHz, AudioSettings.outputSampleRate)
            );
        }
        return best;
    }

    /// <summary>The ambient beat the haptic-mixer steps ask for every frame (a wind gust or texture, felt 0.15 × 50 ms).</summary>
    static readonly HapticPulse AmbientBeat = new(0f, 0.15f, 0.05f);

    /// <summary>vr.233: <c>Interaction.HapticDetail</c> Essential drops the ambient feel in the one haptic mixer
    /// (Interact.Haptics): at Full an Ambient beat goes out; at Essential the same beat asked for every frame for
    /// 0.5 s never does, while a Cue pulse and a refusal's triple still reach the hand. The setting goes back.</summary>
    IEnumerator HapticDetailStep()
    {
        var entry = Interact.InteractConfig.Instance.HapticDetailEntry;
        if (!Affordance.Enabled || Interact.Haptics.Muted || entry == null)
        {
            stepSkip =
                "ui.affordance not installed, Interaction.Haptics off or no HapticDetail setting";
            yield break;
        }
        const bool left = false;
        var saved = entry.Value;
        string note = null;
        try
        {
            entry.Value = HapticDetail.Full;
            float end = CueMark() + 0.3f;
            bool any = false;
            while (CueMark() < end)
            {
                any |= Interact.Haptics.Play(left, AmbientBeat, HapticPriority.Ambient);
                yield return null;
            }
            if (!any)
            {
                stepSkip = "no impulse-capable right controller";
                yield break;
            }
            entry.Value = HapticDetail.Essential;
            yield return Wait(0.1f);
            float mark = CueMark();
            end = mark + 0.5f;
            int sent = 0;
            while (CueMark() < end)
            {
                if (Interact.Haptics.Play(left, AmbientBeat, HapticPriority.Ambient))
                    sent++;
                yield return null;
            }
            bool cue = Interact.Haptics.Play(left, HapticVocabulary.Tick);
            yield return Wait(0.1f);
            Affordance.ResetGate();
            float denyMark = CueMark();
            Affordance.DenyKeptAtHand(left, DenyReason.NotNow);
            yield return ExpectCue(left, DenyReason.NotNow, denyMark, seen: false);
            note =
                $"Essential: {sent} ambient pulses sent in 0.5 s, cue pulse {(cue ? "sent" : "dropped")}; refusal: {cueNote}";
            if (!stepOk)
                yield break;
            if (sent > 0 || Interact.Haptics.LastSent(left, HapticPriority.Ambient) >= mark)
                Fail("ambient feel went out at Essential; " + note);
            else if (!cue)
                Fail("a Cue pulse was dropped at Essential; " + note);
        }
        finally
        {
            entry.Value = saved;
        }
        if (stepOk)
            stepNote = note;
    }

    /// <summary>vr.232: a refusal is felt once per attempt. A NotNow refusal reported at the right hand every frame
    /// for 1.5 s is one attempt: exactly one triple (its pulses counted, not timed), though its ring and sound repeat
    /// every <see cref="DenyGate.SameSeconds"/>. After a 0.3 s gap (past <see cref="DenyGate.AttemptGap"/>) the same
    /// refusal is a new attempt and buzzes again.</summary>
    IEnumerator DenyRetryHapticStep()
    {
        if (!Affordance.Enabled || Interact.Haptics.Muted)
        {
            stepSkip = "ui.affordance not installed or Interaction.Haptics off";
            yield break;
        }
        const bool left = false;
        Affordance.ResetGate();
        float mark = CueMark();
        // Every frame for 1.5 s: count the refusal pulses. The pattern player sends at most one step per frame, so
        // each pulse moves PulseAt. One attempt is exactly one DENY triple; timing a burst by its length does not work,
        // as a slow frame stretches the triple (20 fps: 0.23 s).
        int triple = DenyHaptics.For(DenyReason.NotNow).Length;
        int pulses = 0;
        float lastPulse = CueLog.Capture.Hand(left).PulseAt;
        float end = mark + 1.5f;
        while (CueMark() < end)
        {
            Affordance.DenyKeptAtHand(left, DenyReason.NotNow);
            float at = CueLog.Capture.Hand(left).PulseAt;
            if (at != lastPulse)
            {
                pulses++;
                lastPulse = at;
            }
            yield return null;
        }
        // The stream's ring and sound (its whole cue) must have shown, or the step proves nothing.
        yield return ExpectCue(left, DenyReason.NotNow, mark, seen: false);
        if (!stepOk)
            yield break;
        string streamNote = cueNote;
        // Then a gap past AttemptGap, and one retry.
        yield return Wait(0.3f);
        float retry = CueMark();
        Affordance.DenyKeptAtHand(left, DenyReason.NotNow);
        yield return Wait(0.25f);
        float felt = CueLog.Capture.Hand(left).PulseAt;
        string retried = felt >= retry ? F($"felt {felt - retry:0.00} s after it") : "not felt";
        string note =
            $"per-frame refusal for 1.5 s: {pulses} pulse(s), one triple is {triple}; retry after a 0.3 s gap {retried}; {streamNote}";
        if (pulses != triple)
            Fail("a refusal reported every frame must buzz exactly one triple; " + note);
        else if (felt < retry)
            Fail("no haptic for a retry after a 0.3 s gap; " + note);
        else
            stepNote = note;
    }

    /// <summary>vr.67: a refusal at a hand held behind the head. Over the hand its plate would be out of sight, so
    /// it stands at the view's edge (<see cref="CueEdge"/>) instead, wholly inside the headset's view, with its pointer
    /// toward the hand.</summary>
    IEnumerator EdgeRingStep()
    {
        if (!Affordance.Enabled)
        {
            stepSkip = "ui.affordance not installed";
            yield break;
        }
        const bool left = false;
        HeadFrame(out var head, out var forward, out var right);
        SetHand(left, head - forward * 0.3f + right * 0.1f + Vector3.up * 0.05f);
        yield return Wait(0.3f);
        Affordance.ResetGate();
        float mark = CueMark();
        Affordance.DenyKeptAtHand(left, DenyReason.NotNow);
        // The head stays put: the hand is behind it, and the plate must come to the view.
        yield return ExpectCue(left, DenyReason.NotNow, mark, within: 1f, seen: false);
        if (!stepOk)
            yield break;
        yield return Wait(0.2f);
        ref var h = ref CueLog.Capture.Hand(left);
        var rig = VRRig.Instance;
        float off =
            rig != null && rig.Head != null
                ? Vector3.Angle(rig.Head.forward, Affordance.LastPosition - rig.Head.position)
                : 0f;
        if (h.EdgeAt < mark)
            Fail(F($"no plate at the view's edge for a hand {off:0} deg off the view"));
        else if (RingOutOfView(left, out var view) is { } outside)
            Fail(outside);
        else if (off <= CueEdge.HalfAngle)
            Fail(F($"the hand was in view ({off:0} deg), so the step proved nothing"));
        else
            stepNote = cueNote + view;
    }

    /// <summary>vr.66: an ambient beat (wind, texture) asking for the right hand every frame must not cut a
    /// refusal there: the whole triple tick goes out, and no ambient pulse slips in until it ends and the duck tail
    /// passes (Interact.Haptics priority channel). The beat is played here, so the step needs no exertion or wind.</summary>
    IEnumerator RefusalOverAmbientStep()
    {
        if (!Affordance.Enabled || Interact.Haptics.Muted)
        {
            stepSkip = "ui.affordance not installed or Interaction.Haptics off";
            yield break;
        }
        const bool left = false;
        float end = CueMark() + 0.3f;
        bool any = false;
        while (CueMark() < end)
        {
            any |= Interact.Haptics.Play(left, AmbientBeat, HapticPriority.Ambient);
            yield return null;
        }
        if (!any)
        {
            stepSkip = "no impulse-capable right controller";
            yield break;
        }
        var pattern = DenyHaptics.For(DenyReason.NotNow);
        float length = pattern[pattern.Length - 1].At + pattern[pattern.Length - 1].Seconds;
        Affordance.ResetGate();
        float mark = CueMark();
        Affordance.DenyKeptAtHand(left, DenyReason.NotNow);
        int pulses = 0;
        float lastPulse = float.NegativeInfinity;
        string cut = null;
        end = mark + length + Core.HapticChannel.DuckTail + 0.2f;
        while (CueMark() < end)
        {
            Interact.Haptics.Play(left, AmbientBeat, HapticPriority.Ambient);
            ref var hand = ref CueLog.Capture.Hand(left);
            if (hand.PulseAt >= mark && hand.PulseAt != lastPulse)
            {
                lastPulse = hand.PulseAt;
                if (hand.Delivered || hand.Muted)
                    pulses++;
            }
            float ambientAt = Interact.Haptics.LastSent(left, HapticPriority.Ambient);
            if (
                cut == null
                && ambientAt >= mark
                && ambientAt < mark + length + Core.HapticChannel.DuckTail
            )
                cut =
                    $"ambient pulse at {ambientAt - mark:0.000} s inside the {length:0.00} s refusal or its duck tail";
            yield return null;
        }
        string note =
            $"{pulses} of {pattern.Length} refusal pulses delivered, {Interact.Haptics.Dropped} dropped (priority or same-frame merge) in all";
        if (cut != null)
            Fail(cut + "; " + note);
        else if (pulses != pattern.Length)
            Fail("refusal pattern not intact: " + note);
        else
            stepNote = note;
    }

    /// <summary>vr.64: a refusal while the pause menu is up still sounds, through the game's SFX player and through
    /// the fallback source used where the game has none (menus, loading). NotNow is the reason a paused action
    /// gets.</summary>
    IEnumerator CueInMenuStep()
    {
        if (!Affordance.Enabled)
        {
            stepSkip = "ui.affordance not installed";
            yield break;
        }
        var gui = GUIManager.instance;
        var c = Character.localCharacter;
        if (gui == null || c == null)
        {
            Fail("no GUIManager or character");
            yield break;
        }
        c.input.pauseWasPressed = true;
        gui.UpdatePaused();
        yield return Until(() => GUIManager.InPauseMenu, 5f, "pause menu did not open");
        string note = null;
        try
        {
            for (int pass = 0; pass < 2 && stepOk; pass++)
            {
                bool fallback = pass == 1;
                CueAudio.ForceFallback = fallback;
                Affordance.ResetGate();
                float mark = CueMark();
                if (!Affordance.DenyKeptAtHand(false, DenyReason.NotNow))
                {
                    Fail("NotNow refusal not accepted in the pause menu");
                    break;
                }
                yield return ExpectCue(false, DenyReason.NotNow, mark);
                if (stepOk && CueAudio.LastWasFallback != fallback)
                    Fail($"sound went through the {(fallback ? "game's SFX player" : "fallback")}");
                note += (fallback ? "; fallback: " : "SFX player: ") + cueNote;
            }
        }
        finally
        {
            CueAudio.ForceFallback = false;
            ClosePause();
        }
        if (stepOk)
            stepNote = note;
    }

    /// <summary>vr.65: with <c>UI.ActionHints</c> off a refusal still gets its cue (the two-handed item held in one
    /// hand: the NeedsTwoHands buzz on that hand, the other hand's tick) but nothing that teaches: no coaching or
    /// second-grip plate, no teal ring, no rising note, no reach ray. The plate over the held item is another setting's
    /// (<c>UI.ButtonLabels</c>) and is not judged.</summary>
    IEnumerator HintsOffStep()
    {
        var hook = FindItem(SandboxActions.Items, "RescueHook");
        if (hook == null)
        {
            stepSkip = "no RescueHook item";
            yield break;
        }
        bool hints = AffordanceFeature.ActionHints.Value;
        try
        {
            AffordanceFeature.ActionHints.Value = false;
            yield return GiveAndHold(hook);
            if (!stepOk)
                yield break;
            bool left = LocalHold.ItemInLeftHand;
            Affordance.ResetGate();
            LookAtHand(left);
            float mark = CueMark();
            Script(left).TriggerTouch = true;
            Script(left).Trigger = 1f;
            yield return ExpectBuzz(left, DenyReason.NeedsTwoHands, mark);
            string note = cueNote;
            if (stepOk)
                yield return ExpectFeel(!left, CueFeel.Contact, mark);
            note += "; other hand: " + cueNote;
            // Past the would-work delay: the rising note would have played by now.
            yield return Wait(0.4f);
            string extra =
                AffordanceRuntime.HintDrawn ? "teal would-work ring drawn"
                : CueLog.Capture.LastSound(CueSound.WouldWork).At >= mark ? "rising note played"
                : AffordanceRuntime.RayShown ? "reach ray drawn"
                : HintPlates.TryView(HintSlot.CoachLeft, out var plate)
                || HintPlates.TryView(HintSlot.CoachRight, out plate)
                || HintPlates.TryView(HintSlot.SecondGrip, out plate)
                    ? $"plate '{plate.Text}' shown"
                : null;
            yield return ShotAt("vr-65-hints-off", Affordance.LastPosition);
            Script(left).Trigger = 0f;
            Script(left).TriggerTouch = false;
            if (!stepOk)
                yield break;
            if (extra != null)
                Fail($"hints off, yet {extra}; {note}");
            else
                stepNote = note;
        }
        finally
        {
            AffordanceFeature.ActionHints.Value = hints;
        }
    }

    /// <summary>vr.220: a refusal's red plate says why, the first time and every time: its title at 2 degrees em and its how
    /// rows at 1.3, drawn in the eyes' own pixels, clear above the hand it is about, with even margins and an outline that is
    /// built once and then left alone. Refusals on both hands show both plates, cut differently.</summary>
    IEnumerator RefusalPlateStep()
    {
        if (!Affordance.Enabled)
        {
            stepSkip = "ui.affordance not installed";
            yield break;
        }
        const DenyReason reason = DenyReason.Locked;
        var notes = new List<string>();
        for (int pass = 0; pass < 2; pass++)
        {
            string what = pass == 0 ? "first" : "second";
            yield return WaitFor(() => !RefusalUp(), 6f);
            Affordance.ResetGate();
            LookAtHand(false);
            float mark = CueMark();
            if (!Affordance.DenyKeptAtHand(false, reason))
            {
                Fail($"the {what} Locked refusal was not accepted");
                yield break;
            }
            yield return ExpectCue(false, reason, mark);
            // The seeded run fails above, and still owes the plate's floor reading below (#364).
            if (!stepOk && !SelfTestFeature.Undrawn)
                yield break;
            notes.Add($"{what}: {cueNote}");
            yield return RefusalPlate(
                HintSlot.RefusalRight,
                what,
                DenyText.Compose(reason, 0f),
                notes
            );
            if (!stepOk && !SelfTestFeature.Undrawn)
                yield break;
            // The same refusal again holds the plate at full (DenyFade.Refresh), long enough for the reads.
            Affordance.ResetGate();
            if (!Affordance.DenyKeptAtHand(false, reason))
                continue;
            if (pass == 0)
            {
                yield return DrawnOrRecordOnly(
                    AffordanceRuntime.Label != null ? AffordanceRuntime.Label.rectTransform : null,
                    "vr-220-refusal-eye",
                    cue: true
                );
                yield return ShotAt("vr-220-refusal", Affordance.LastPosition);
            }
            else
                yield return PlateInEyes(false);
        }
        if (!stepOk)
            yield break;

        // Both hands at once, with how rows: one with a key, one without.
        const string rows = "Locked\n[Left trigger] try this\nor wait a moment";
        yield return WaitFor(() => !RefusalUp(), 6f);
        Affordance.ResetGate();
        if (
            !Affordance.DenyKeptAtHand(true, reason, default, rows)
            || !Affordance.DenyKeptAtHand(false, reason, default, rows)
        )
        {
            Fail("a Locked refusal on each hand was not accepted");
            yield break;
        }
        yield return RefusalPlate(HintSlot.RefusalLeft, "left", rows, notes);
        if (stepOk)
            yield return RefusalPlate(HintSlot.RefusalRight, "right", rows, notes);
        if (!stepOk)
            yield break;
        yield return ShotAt("vr-220-both-hands", HandsMid());
        bool left = HintPlates.TryView(HintSlot.RefusalLeft, out var one);
        bool right = HintPlates.TryView(HintSlot.RefusalRight, out var other);
        if (!left || !right)
            Fail("a refusal on each hand does not show two plates");
        else if (one.Seed == other.Seed)
            Fail("both hands' plates are cut alike");
        else
            stepNote = string.Join("; ", notes);
    }

    /// <summary>The plate in <paramref name="slot"/> says exactly <paramref name="want"/>, title and rows.</summary>
    IEnumerator PlateReads(HintSlot slot, string want)
    {
        yield return WaitFor(
            () => HintPlates.TryView(slot, out var up) && up.Text == want && up.Alpha > 0f,
            0.5f
        );
        string text = HintPlates.TryView(slot, out var view) ? view.Text : "no plate";
        if (text != want)
            Fail($"{slot} reads '{text.Replace('\n', '/')}', not '{want.Replace('\n', '/')}'");
    }

    static bool RefusalUp() =>
        HintPlates.TryView(HintSlot.RefusalLeft, out _)
        || HintPlates.TryView(HintSlot.RefusalRight, out _);

    static HintSlot RefusalSlot(bool left) => left ? HintSlot.RefusalLeft : HintSlot.RefusalRight;

    /// <summary>vr.220's look at one refusal plate, over 30 frames in which it must hold still.</summary>
    IEnumerator RefusalPlate(HintSlot slot, string what, string text, List<string> notes)
    {
        yield return WaitFor(() => HintPlates.TryView(slot, out var up) && up.Alpha >= 0.99f, 0.6f);
        if (!HintPlates.TryView(slot, out var view) || view.Alpha < 0.99f)
        {
            Fail(F($"{what}: no refusal plate at full strength (alpha {view.Alpha:0.00})"));
            yield break;
        }
        string look = PlateBad(view, what, out string seen);
        notes.Add(seen);
        int builds = view.Builds;
        for (int i = 0; i < 30; i++)
            yield return null;
        HintPlates.TryView(slot, out var after);
        string bad =
            !view.Refused ? "the plate is not the refusal's red"
            : !view.Text.StartsWith(text, System.StringComparison.Ordinal)
                ? $"the plate does not read '{text}'"
            : look != null ? look
            : after.Builds != builds ? $"the outline was built {after.Builds - builds} more times"
            : null;
        if (bad != null)
            Fail($"{bad} | {seen}");
    }

    /// <summary>What is wrong with a plate's look, or null: its letters, its margins, and whether it stands clear of the
    /// spot it is about.</summary>
    static string PlateBad(in HintView view, string what, out string seen)
    {
        float scale = SpatialRuntime.TextScale;
        var eye = VRRig.Instance.Head.position;
        float clear = Vector3.Angle(view.Centre - eye, view.Anchor - eye) - view.Degrees.y / 2f;
        seen = F(
            $"{what}: '{view.Text.Replace('\n', ' ')}' title {view.TitleDegrees:0.00} deg, rows {view.HowDegrees:0.00} deg, {clear:0.0} deg over its spot, margins left {view.Margins.Left:0.0} right {view.Margins.Right:0.0} top {view.Margins.Top:0.0} bottom {view.Margins.Bottom:0.0} px"
        );
        return view.TitleDegrees < ReadableText.PromptDegrees * scale - 0.05f
                ? "the title is under 2 degrees"
            : view.HowDegrees > 0f && view.HowDegrees < ReadableText.MinDegrees * scale - 0.05f
                ? "the how rows are under 1.3 degrees"
            : view.Margins.Least < HintLook.PadY - 0.1f ? "a margin is under 20 px"
            : view.Margins.Uneven > HintLook.Depth + 0.1f
                ? "opposite margins differ by more than 5.5 px"
            : !view.AtEdge && clear <= 0f ? "the plate lies on the spot it is about"
            : !view.KeysInked ? "a key cap has the thin letters"
            : view.Title.Length > 0 && char.IsLower(view.Title[0])
                ? $"the title '{view.Title}' starts with a small letter"
            : null;
    }

    /// <summary>vr.60: a held climbing spike aimed at the open sky, then level at a test wall just past the spike's
    /// grounded reach. The trigger press reaches <c>RaycastClimbingSpikeStart</c> (CharacterItems.cs:1072-1076),
    /// which finds no terrain within <c>climbingSpikeStartDistanceGrounded</c>, so no cast starts; SpikeCue denies both
    /// as <see cref="DenyReason.NoWall"/>, and for the wall puts the ring on the wall itself (its Closer hint), so
    /// the player sees how far off it is.</summary>
    IEnumerator DenyPitonStep()
    {
        var spike = FindItemComponent<ClimbingSpikeComponent>();
        if (spike == null)
        {
            stepSkip = "no climbing spike item";
            yield break;
        }
        yield return GiveAndHold(spike.GetComponent<Item>());
        if (!stepOk)
            yield break;
        bool left = LocalHold.ItemInLeftHand;
        var rig = VRRig.Instance;
        HeadFrame(out var head, out var forward, out var right);
        SetHand(left, head + forward * 0.25f + Vector3.up * 0.2f);
        // A direction proven empty: the hand's real aim ray finds no terrain within 60 m (far past any spike range).
        var tries = new[]
        {
            Vector3.up,
            Vector3.up + forward,
            Vector3.up - forward,
            Vector3.up + right,
            Vector3.up - right,
        };
        bool clear = false;
        foreach (var t in tries)
        {
            Script(left).Rotation = HandLook(t.normalized, -forward);
            yield return Wait(0.15f);
            // The spike's own aim (its blade, HandAim.TryBarrel), not the controller's.
            if (
                HeldRay(rig, left, out var from, out var dir)
                && !Physics.Raycast(
                    from,
                    dir,
                    60f,
                    HelperFunctions.GetMask(HelperFunctions.LayerType.TerrainMap)
                )
            )
            {
                clear = true;
                break;
            }
        }
        if (!clear)
        {
            SetupSkip("no aim direction free of terrain within 60 m");
            yield break;
        }
        // The player looks where the spike points, at the empty sky the refusal is about (run 48: 70 deg off).
        yield return PressAndExpect(left, DenyReason.NoWall, along: true, tint: true);
        if (!stepOk)
            yield break;
        string sky = "open sky: " + stepNote;
        var wall = SandboxActions.PlaceWall();
        if (wall == null)
        {
            Fail("no test wall for the out-of-range try: " + SandboxActions.LastMessage);
            yield break;
        }
        try
        {
            yield return PitonPastRange(spike, left, wall);
            if (stepOk)
                stepNote = sky + "; " + stepNote;
        }
        finally
        {
            UnityEngine.Object.Destroy(wall);
        }
    }

    /// <summary>
    /// vr.675 (#446): the marks at the end of a far aim do not grow with the distance. A ChainShooter in the right hand,
    /// then a RescueHook in the left, each aimed 20 degrees up at open sky. Its sight (<c>UI.HUD.Reticle</c> Hand, no
    /// finger on the trigger), at least 35 m out, is at most 0.6 m and at least 0.65 degrees wide. With the finger on, the
    /// refused aim's ring is within 10 % of 2.5 degrees times its far share (0.70 m at 40 m), and stays a ring without
    /// words. Then the trigger pulled there gets the red plate at the hand; a launcher that is refused for its missing second
    /// hand is only felt, so that one stops at the ring. The limits are written out here, so the
    /// step also runs on a build without the cap.
    /// </summary>
    IEnumerator FarMarksStep()
    {
        var cfg = UI.World.UIWorldFeature.Settings;
        if (cfg == null || !Affordance.Enabled)
        {
            Fail("setup did not hold: no ui.world settings or ui.affordance");
            yield break;
        }
        var wasReticle = cfg.Reticle.Value;
        var fails = new List<string>();
        var notes = new List<string>();
        try
        {
            cfg.Reticle.Value = UI.World.ReticleMode.Hand;
            for (int i = 0; i < LauncherRingItems.Length; i++)
            {
                yield return FarMarksOf(LauncherRingItems[i], left: i == 1, fails, notes);
                if (!stepOk)
                    yield break;
                yield return ReleaseHeld();
                SweepNewItems();
                EmptyHotbar(Character.localCharacter);
            }
            Conclude(fails, notes);
        }
        finally
        {
            cfg.Reticle.Value = wasReticle;
        }
    }

    /// <summary>vr.675 for one launcher in one hand.</summary>
    IEnumerator FarMarksOf(string launcher, bool left, List<string> fails, List<string> notes)
    {
        var rig = VRRig.Instance;
        var pick = FindItem(SandboxActions.Items, launcher);
        // Exact: a missing item must not resolve to its variant (RescueHook_Infinite).
        if (pick == null || !string.Equals(pick.name, launcher, System.StringComparison.Ordinal))
        {
            fails.Add("setup did not hold: " + launcher + " not in the database");
            yield break;
        }
        HeadFrame(out var head, out var forward, out var right);
        float side = left ? -0.15f : 0.15f;
        SetHand(left, head + forward * 0.35f + Vector3.down * 0.25f + right * side);
        // The free hand hangs aside: no second grip, whose own label would show.
        SetHand(!left, head - right * (side * 2f) - forward * 0.1f + Vector3.down * 0.7f);
        // A resting thumb, or the open hand is the ping-aim pose (vr.265b); no finger, or the aim line draws.
        Script(left).ThumbrestTouch = true;
        Script(left).TriggerTouch = false;
        yield return Wait(0.2f);
        yield return GiveAndHold(pick, left);
        if (!stepOk)
            yield break;
        yield return Wait(EquipWeldSettle);
        if (LocalHold.ItemInLeftHand != left)
        {
            fails.Add(
                $"setup did not hold: {launcher} not in the {(left ? "left" : "right")} hand"
            );
            yield break;
        }

        // 20 degrees up on the first heading with nothing in the way within 60 m.
        var c = Character.localCharacter;
        var level = Flat(rig.Head.forward);
        var aim = Vector3.zero;
        for (int i = 0; i < 12 && aim == Vector3.zero; i++)
        {
            var heading = Quaternion.Euler(0f, i * 30f, 0f) * level;
            var up =
                heading * Mathf.Cos(20f * Mathf.Deg2Rad)
                + Vector3.up * Mathf.Sin(20f * Mathf.Deg2Rad);
            if (Meets(rig.Head.position, up))
                continue;
            EndGlance();
            rig.RotateYaw(Vector3.SignedAngle(Flat(rig.Head.forward), heading, Vector3.up));
            LookAtPoint(rig.Head.position + up * 40f);
            yield return HoldAim(up, () => false, 0.6f);
            // The barrel starts beside the eye: its own line must be free too.
            if (HeldRay(rig, left, out var from, out var dir) && !Meets(from, dir))
                aim = up;
        }
        if (aim == Vector3.zero)
        {
            fails.Add(
                $"setup did not hold: {launcher}: no heading of 12 free for 60 m at 20 deg up"
            );
            yield break;
        }

        // The sight. Its depth eases out to the miss (ReticleDepth), then the variant's own pop settles.
        yield return HoldAim(aim, () => SightOut() >= 35f, 3f);
        yield return HoldAim(aim, () => false, 0.5f);
        float sightAt = SightOut();
        if (sightAt < 35f)
        {
            fails.Add(
                F(
                    $"setup did not hold: {launcher}: its sight {sightAt:0.0} m out, not 35 m or more"
                )
            );
        }
        else
        {
            var p = UI.World.HudSplit.ReticlePoint;
            float deg = ReticleDegrees(
                UI.World.HudSplit.ReticleRoot,
                rig.Head.position,
                p,
                out _,
                out _
            );
            float wide = SpatialMath.SpanMeters(sightAt, deg);
            string sight = F($"{launcher} sight {deg:0.00} deg, {wide:0.00} m at {sightAt:0.0} m");
            notes.Add(sight);
            if (wide > 0.6f || deg < 0.65f)
                fails.Add(sight + ": outside 0.65 deg to 0.6 m");
            yield return ShotAt($"vr-675-{launcher}-sight", p);
        }

        // The refused aim, before any press.
        Script(left).TriggerTouch = true;
        yield return HoldAim(aim, () => Interact.Aim.AimReticle.Red && Ring(out _, out _), 2f);
        yield return HoldAim(aim, () => false, 0.3f);
        if (!Interact.Aim.AimReticle.Red || !Ring(out var at, out float radius))
        {
            fails.Add(
                $"setup did not hold: {launcher}: no refused aim ring (aim line red {Interact.Aim.AimReticle.Red})"
            );
            yield break;
        }
        float ringAt = Vector3.Distance(rig.Head.position, at);
        float ringDeg = CueLayout.AngularDegrees(radius, ringAt);
        float want = 2.5f * Mathf.Clamp(8f / ringAt, 0.4f, 1f);
        string ring = F(
            $"{launcher} refused ring {ringDeg:0.00} deg, {radius * 2f:0.00} m at {ringAt:0.0} m"
        );
        notes.Add(ring);
        // 10 % at 40 m is 0.63 to 0.77 m, 0.9 to 1.1 degrees.
        if (Mathf.Abs(ringDeg - want) > want * 0.1f)
            fails.Add(ring + F($": not {want:0.00} deg within 10 %"));
        yield return ShotAt($"vr-675-{launcher}-refused", at);

        var slot = left ? HintSlot.RefusalLeft : HintSlot.RefusalRight;
        if (HintPlates.TryView(slot, out var early))
            fails.Add($"{launcher}: a plate '{early.Text}' before any pull");

        var hold = new ItemHoldInfo();
        if (
            hold.Bind(HeldItem())
            && !ItemHoldTable.CanUse(
                hold.Profile.Handedness,
                LocalHold.TwoHand,
                Interact.InteractConfig.Instance.RequireTwoHands
            )
        )
        {
            notes.Add(launcher + ": pull not judged, it needs both hands");
            yield break;
        }
        Affordance.ResetGate();
        Script(left).Trigger = 1f;
        yield return HoldAim(aim, () => AffordanceRuntime.DeniedPlate(left, out _, out _), 2f);
        bool said = HintPlates.TryView(slot, out var plate);
        string pull = F(
            $"{launcher} pulled: plate '{(said ? plate.Text.Replace('\n', ' ') : "none")}', title {plate.TitleDegrees:0.00} deg, {Vector3.Distance(plate.Anchor, rig.Hand(left).position):0.00} m from the hand"
        );
        notes.Add(pull);
        if (!said || !plate.Refused)
            fails.Add(pull + ": no red plate");
        else if (plate.TitleDegrees < ReadableText.PromptDegrees * SpatialRuntime.TextScale - 0.05f)
            fails.Add(pull + ": under 2 degrees");
        yield return ShotAt($"vr-675-{launcher}-pulled", rig.Hand(left).position);
        Script(left).Trigger = 0f;

        // Holds the barrel along a world direction until the condition holds or the time is up.
        IEnumerator HoldAim(Vector3 along, System.Func<bool> done, float seconds)
        {
            for (float end = Now + seconds; Now < end && !done(); )
            {
                if (HeldRay(rig, left, out var start, out _))
                    AimHeldAt(rig, left, start + along * 40f);
                yield return null;
            }
        }

        bool Meets(Vector3 from, Vector3 dir) =>
            Interact.HandAim.FirstHit(c, from, dir, 60f, out _, QueryTriggerInteraction.Ignore);

        float SightOut() =>
            UI.World.HudSplit.ReticleShown
                ? Vector3.Distance(rig.Head.position, UI.World.HudSplit.ReticlePoint)
                : 0f;

        bool Ring(out Vector3 centre, out float r) =>
            AffordanceRuntime.HoverDrawn(left, out _, out centre, out r);
    }

    /// <summary>The second half of vr.60: <paramref name="wall"/> moved so its face stands 1 m past the spike's
    /// grounded reach straight ahead of the hand, the hand aimed level at it, the press refused with the ring on the
    /// wall where the blade's aim met it in the refused frame (SpikeCue: the wall point, not the end of the reach).</summary>
    IEnumerator PitonPastRange(ClimbingSpikeComponent spike, bool left, GameObject wall)
    {
        var rig = VRRig.Instance;
        float range = spike.climbingSpikeStartDistanceGrounded;
        HeadFrame(out var head, out var forward, out _);
        SetHand(left, head + forward * 0.3f + Vector3.down * 0.2f);
        Script(left).Rotation = HandLook(forward, Vector3.up);
        yield return Wait(0.15f);
        var ahead = rig.Origin.TransformDirection(forward);
        // The spike's blade level ahead: interact.aim casts along it, not along the controller (HandAim.TryBarrel).
        for (float until = Now + 0.3f; Now < until; )
        {
            if (HeldRay(rig, left, out var start, out _))
                AimHeldAt(rig, left, start + ahead * 10f);
            yield return null;
        }
        HeldRay(rig, left, out var from, out var dir);
        // Centred on the aim ray itself (run 53: kept at its old height, the pitched aim passed it after the slide).
        var at = from + dir * (range + 1.25f);
        wall.transform.SetPositionAndRotation(at, Quaternion.LookRotation(ahead));
        Physics.SyncTransforms();
        int mask = HelperFunctions.GetMask(HelperFunctions.LayerType.TerrainMap);
        bool OnWall(RaycastHit h) =>
            h.collider != null && h.collider.transform.IsChildOf(wall.transform);
        // The wall is deeper than the 0.5 m assumed above (run 50: its "front half" collider faced the hand at
        // 2.69 m, not 3.5 m): measure where the aim meets it and slide it so that face sits 1 m past the reach.
        if (Physics.Raycast(from, dir, out var first, range + 6f, mask) && OnWall(first))
        {
            wall.transform.position += dir * (range + 1f - first.distance);
            Physics.SyncTransforms();
        }
        yield return Wait(0.15f);
        HeldRay(rig, left, out from, out dir);
        if (
            !Physics.Raycast(from, dir, out var face, range + 4f, mask)
            || !OnWall(face)
            || face.distance <= range
        )
        {
            Fail(
                F(
                    $"the aim does not meet the test wall past the {range:0.00} m reach (hit {(face.collider != null ? face.collider.name : "nothing")} at {face.distance:0.00} m)"
                )
            );
            yield break;
        }
        // The ring goes where the blade pointed as the press was refused: the game casts then (through interact.aim's
        // camera swap) and SpikeCue places the ring from that same swap. The piton rides a hand short of its
        // controller and still moves after the wall is measured (run 1: slid to 3.50 m, measured 3.42 m 0.15 s later,
        // ring 0.71 m off that earlier point), so the check takes the aim of the refused frame too.
        StartCoroutine(TrackPressAim(rig, left, Affordance.Count));
        yield return PressAndExpect(left, DenyReason.NoWall, tint: true);
        if (!stepOk)
            yield break;
        var moved = F(
            $"the blade turned {Vector3.Angle(dir, pressDir):0.0} deg and its start moved {Vector3.Distance(from, pressFrom):0.00} m since the wall was measured at {face.distance:0.00} m"
        );
        if (
            !Physics.Raycast(pressFrom, pressDir, out var pressed, range + 4f, mask)
            || !OnWall(pressed)
            || pressed.distance <= range
        )
        {
            Fail(
                F(
                    $"at the press the blade's aim does not meet the test wall past the {range:0.00} m reach (hit {(pressed.collider != null ? pressed.collider.name : "nothing")} at {pressed.distance:0.00} m; {moved}): {stepNote}"
                )
            );
            yield break;
        }
        float off = Vector3.Distance(Affordance.LastPosition, pressed.point);
        var note = F(
            $"wall {pressed.distance:0.00} m along the blade at the press, past the {range:0.00} m reach ({moved}), ring {off:0.00} m from where it met the wall: {stepNote}"
        );
        if (off > 0.3f)
            Fail("the out-of-range ring is not where the blade met the wall: " + note);
        else
            stepNote = note;
    }

    /// <summary>The held aim (<see cref="HeldRay"/>) in the frame vr.60's press was refused.</summary>
    Vector3 pressFrom;
    Vector3 pressDir;

    /// <summary>The hand itself in that frame, where a refusal with no spot in the world rings.</summary>
    Vector3 pressHand;

    /// <summary>What aimed the held spike in that frame: its hold, and the arms' weight behind it (#129).</summary>
    bool pressHoldPose;
    float pressArmWeight;

    /// <summary>Samples the held aim every frame after Update, where SpikeCue places a ring, until a denial past
    /// <paramref name="denials"/> lands (that frame's sample is the refused press's aim) or 3 s pass.</summary>
    IEnumerator TrackPressAim(VRRig rig, bool left, int denials)
    {
        for (float end = Now + 3f; Now < end; )
        {
            HeldRay(rig, left, out pressFrom, out pressDir);
            pressHand = rig.Hand(left).position;
            var c = Character.localCharacter;
            var driver = AvatarPoseDriver.Of(c);
            pressHoldPose = Interact.HandAim.HoldPoseOn(c);
            pressArmWeight = driver != null ? driver.ArmWeight : 0f;
            if (Affordance.Count != denials)
                yield break;
            yield return null;
        }
    }

    /// <summary>vr.61: a two-handed item (rescue hook, <see cref="ItemHoldTable"/>) held in one hand. interact.physical
    /// blocks its use with the <see cref="DenyReason.NeedsTwoHands"/> buzz on that hand (no refusal ring: the
    /// second-grip ring is its visible part) and one tick on the free hand.</summary>
    IEnumerator DenyTwoHandStep()
    {
        var hook = FindItem(SandboxActions.Items, "RescueHook");
        if (hook == null)
        {
            stepSkip = "no RescueHook item";
            yield break;
        }
        yield return GiveAndHold(hook);
        if (!stepOk)
            yield break;
        bool left = LocalHold.ItemInLeftHand;
        float mark = CueMark();
        yield return PressAndExpect(left, DenyReason.NeedsTwoHands, buzz: true);
        if (!stepOk || stepSkip != null)
            yield break;
        string note = stepNote;
        yield return ExpectFeel(!left, CueFeel.Contact, mark);
        if (stepOk)
            stepNote = note + "; free hand: " + cueNote;
    }

    /// <summary>vr.62: an Apple the game will not use (<c>Item.overrideUsability</c> false, read first by
    /// <c>CanUsePrimary</c>, Item.cs:797-802). The trigger press gets the <see cref="DenyReason.CantUse"/> buzz (no
    /// ring) instead of the success tick, and starts no use cast (<c>Item.StartUsePrimary</c>, counted by
    /// <see cref="SelfTestUseProbe.Starts"/>). Set directly, named as a shortcut: the game sets the same field on a
    /// spent biome warp (Action_WarpToBiome.cs:10), whose use would warp the run away, and every other unusable item
    /// has its own reason (UseDenial.Why), covered by vr.94 and the vr.16x steps.</summary>
    IEnumerator DenyUnusableStep()
    {
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        yield return GiveAndHold(apple);
        if (!stepOk)
            yield break;
        var usability = GameMember.Field<Item, Optionable<bool>>("overrideUsability");
        usability(HeldItem()) = Optionable<bool>.Some(false);
        int starts = SelfTestUseProbe.Starts;
        yield return PressAndExpect(LocalHold.ItemInLeftHand, DenyReason.CantUse, buzz: true);
        if (HeldItem() != null)
            usability(HeldItem()) = Optionable<bool>.None;
        if (!stepOk)
            yield break;
        if (SelfTestUseProbe.Starts != starts)
            Fail("the refused press still started a use cast (Item.StartUsePrimary): " + stepNote);
        else
            stepNote =
                "shortcut: unusable through Item.overrideUsability (as Action_WarpToBiome.cs:10 leaves a spent warp); no use cast started; "
                + stepNote;
    }

    /// <summary>vr.63: a sticky item (cactus ball, <c>StickyItemComponent</c>) thrown by a hand swing leaves the hand.
    /// DoDropping aborts any drop below its <c>throwChargeRequirement</c> (CharacterItems.cs:277-289), so this proves
    /// the hand throw sends a real charge.</summary>
    IEnumerator StickyThrowStep()
    {
        var sticky = FindItemComponent<StickyItemComponent>();
        if (sticky == null)
        {
            stepSkip = "no sticky item";
            yield break;
        }
        // Straight into a slot: the hip spawn of GiveAndHold let the cactus stick to the body first (run 35).
        yield return EquipDirect(sticky.GetComponent<Item>());
        if (!stepOk)
            yield break;
        bool left = LocalHold.ItemInLeftHand;
        yield return GripTo(left, 1f, 0.1f);
        // Run 37: the cactus stayed in hand 0.5 s after equipping, yet the drop tap found the hand empty. Say whether
        // closing the holding hand's grip lost it.
        yield return Wait(0.2f);
        if (HeldItem() == null)
        {
            Fail(
                $"the sticky item left the hand when its grip closed; {PeakXR.Interact.PhysicalInteraction.LastGripNote}"
            );
            yield break;
        }
        // A gentle drop stays stuck, as in vanilla (InteractPatches.Dropping): the StuckToHand cue (ring only).
        // A drop button tap is the gentle drop that reaches DoDropping by default. A slow grip open only does with
        // Interaction.ReleaseToDrop on; off (the default) it keeps any item, so it is no refusal (VR run 31).
        Affordance.ResetGate();
        LookAtHand(left);
        float mark = CueMark();
        yield return TapDrop();
        yield return ExpectCue(left, DenyReason.StuckToHand, mark, within: 1.5f);
        string gentle = cueNote;
        if (!stepOk)
            yield break;
        if (HeldItem() == null)
        {
            Fail("sticky item left the hand on a drop button tap");
            yield break;
        }
        ThrowArc(left, out var windup, out var release);
        yield return MoveTrack(left, windup, 0.4f);
        yield return Wait(0.3f);
        int throwsBefore = PeakXR.Interact.PhysicalInteraction.ThrowCount;
        yield return SwingRelease(left, windup, release);
        yield return Until(
            () => HeldItem() == null,
            1.5f,
            "sticky item still in hand after the swing"
        );
        // Thrown, not dropped: interact.physical counted the release as a throw.
        int throws = PeakXR.Interact.PhysicalInteraction.ThrowCount - throwsBefore;
        if (stepOk && throws < 1)
            Fail($"the sticky item left the hand without a throw (throws {throws})");
        if (stepOk)
            stepNote =
                $"thrown (charge requirement {sticky.throwChargeRequirement:0.00}); gentle release: {gentle}";
    }

    /// <summary>Presses the trigger of <paramref name="left"/> and waits up to 1 s for the cue of
    /// <paramref name="expected"/> on that hand on every channel
    /// (<see cref="ExpectCue(bool, DenyReason, float, bool, float, bool)"/>), with <paramref name="tint"/> the red
    /// placement ghost too; with <paramref name="buzz"/> a haptic-only refusal (<see cref="ExpectBuzz"/>: the pulse
    /// and no ring). Other denials meanwhile do not end the wait. The held item must also stay in the hand with its
    /// uses unspent: a cue over a use that went through is no refusal.</summary>
    IEnumerator PressAndExpect(
        bool left,
        DenyReason expected,
        bool along = false,
        bool tint = false,
        bool buzz = false
    )
    {
        if (!Affordance.Enabled)
        {
            stepSkip = "ui.affordance not installed";
            yield break;
        }
        Affordance.ResetGate();
        int before = Affordance.Count;
        // The refused item, to prove the refusal also held: it stays in the hand with every use left.
        var held = HeldItem();
        ushort heldId = held != null ? held.itemID : (ushort)0;
        int usesBefore = held != null ? UsesLeft(held) : -1;
        LookAtHand(left, along);
        float mark = CueMark();
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        bool Got() =>
            Affordance.Count > before
            && Affordance.LastReason == expected
            && Affordance.LastLeft == left;
        // Reason, readable ring, refused sound, a haptic pulse on that hand and, with tint, the red ghost; or the
        // buzz alone.
        if (buzz)
            yield return ExpectBuzz(left, expected, mark);
        else
            yield return ExpectCue(left, expected, mark, tint);
        // Keep holding past the one-shot fade: the cue must stay for as long as the attempt is held.
        if (Got())
            yield return Wait(DenyFade.Duration + 0.3f);
        string cue = buzz ? null : CueCheck();
        var tinted = DenyTint.Tinted.ToArray();
        if (tint)
            cue ??= TintCheck(tinted);
        // Shot while the trigger is still held, so the red preview and the reason label are up, aimed at the denial.
        var hand = VRRig.Instance != null ? VRRig.Instance.Hand(left) : null;
        yield return ShotAt(
            "vr-6x-deny-" + expected,
            Affordance.Count > before ? Affordance.LastPosition
                : hand != null ? hand.position
                : HandsMid()
        );
        Script(left).Trigger = 0f;
        Script(left).TriggerTouch = false;
        // Released: the cue fades and the red preview goes, every renderer back to what the game set.
        yield return Wait(DenyFade.Out + 0.3f);
        if (cue == null)
        {
            foreach (var r in tinted)
            {
                if (!DenyTint.IsClean(r))
                {
                    cue = $"red tint left on {r.name} after release";
                    break;
                }
            }
        }
        // By id: a given item can be swapped for its reconnected copy (see vr.87).
        var after = HeldItem();
        string spent =
            held == null ? null
            : after == null || after.itemID != heldId ? $"the refused {held.name} left the hand"
            : UsesLeft(after) != usesBefore
                ? $"the refused use spent a use of {held.name} ({usesBefore} -> {UsesLeft(after)})"
            : null;
        var note =
            $"denials {Affordance.Count - before}, last {Affordance.LastReason} "
            + $"({(Affordance.LastLeft ? "left" : "right")}) at {Affordance.LastPosition}"
            + (cueNote != null ? "; " + cueNote : "");
        if (spent != null)
            Fail($"{spent}: {note}");
        else if (Affordance.Count == before)
            Fail($"no denial for {expected}: {note}");
        else if (!Got())
            Fail($"expected {expected} on the {(left ? "left" : "right")} hand: {note}");
        else if (cue != null)
            Fail($"{note}; {cue}");
        else
            stepNote = note;
    }

    /// <summary>The item's uses left (<c>DataEntryKey.ItemUses</c>, read by <c>CanUsePrimary</c>, Item.cs:797-813),
    /// or -1 when it has no count (or is gone); for "a refused use spent nothing" and a multi-use bite. TryGetDataEntry:
    /// GetData registers a missing entry (Item.cs:1223-1239).</summary>
    static int UsesLeft(Item item) =>
        item != null
        && item.data != null
        && item.data.TryGetDataEntry<OptionableIntItemData>(DataEntryKey.ItemUses, out var uses)
        && uses.HasData
            ? uses.Value
            : -1;

    /// <summary>Eaten: the consume stamp moved (Item.Consume, Item.cs:1109), or a multi-use food spent a use, which
    /// leaves the stamp alone until its last one (Action_ReduceUses.cs:7-17; #102: a ScoutCookies bite).</summary>
    static bool Bitten(Character c, Item item, float consumedBefore, int usesBefore)
    {
        int left = UsesLeft(item);
        return c.data.lastConsumedItem != consumedBefore || (left >= 0 && left < usesBefore);
    }

    /// <summary>Null when the red preview is up on every renderer it covers (the held item or a placement
    /// ghost); else why not.</summary>
    static string TintCheck(Renderer[] tinted)
    {
        if (tinted.Length == 0)
            return "no red preview while the attempt is held";
        int drawn = 0;
        for (int i = 0; i < tinted.Length; i++)
        {
            var r = tinted[i];
            // Only a renderer that draws counts: a red block on a hidden ghost or a stowed mesh shows nothing.
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy)
                continue;
            if (!DenyTint.IsTinted(r, i))
                return $"red preview missing on {r.name}";
            drawn++;
        }
        return drawn > 0 ? null : $"red preview on {tinted.Length} renderer(s), none drawn";
    }

    /// <summary>Null when the live refusal's plate is drawn, near the refused spot and big enough to read
    /// (<see cref="CueLayout.Readable"/>); else why not.</summary>
    static string CueCheck()
    {
        var rig = VRRig.Instance;
        if (rig == null || rig.Head == null)
            return "no head";
        if (!AffordanceRuntime.DeniedPlate(Affordance.LastLeft, out var center, out float radius))
            return "deny cue not drawn while the attempt is held";
        return CueLayout.Readable(
            rig.Head.position.N(),
            Affordance.LastPosition.N(),
            center.N(),
            radius,
            out var why
        )
            ? null
            : why;
    }
}
