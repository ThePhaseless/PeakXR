using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.Locomotion;
using PeakXR.Rig;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.UI.Controllers;
using PeakXR.UI.Spatial;
using PeakXR.VR;
using PeakXR.XR;
using TMPro;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// vr.456 (#456, #426): the height check at each VR start (<c>Camera.CalibrateHeightOnStart</c>). Only <c>short</c>,
/// <c>off</c> and the rig-driven clause stop and start VR; the others arm the driver's own calibration in place
/// (<see cref="StartHeight.Arm"/>), so they cost seconds instead of a restart each. Each measuring clause but
/// <c>same</c> starts from an offset taken at another height, so an offset for the scripted head proves a measure.
/// </summary>
internal sealed partial class SelfTestRunner
{
    const string StartHeightId = "vr.456-start-height";

    /// <summary>The two scripted heads (m): both inside Auto's clamp for the scout (1.03 and 1.22).</summary>
    const float StartShort = 1.50f;
    const float StartTall = 1.78f;

    /// <summary>How far under their idle pose the scripted hands hang (m): by the sides, out of the look.</summary>
    const float StartHandsDown = 0.45f;

    static bool Starts(string text, string prefix) =>
        text != null && text.StartsWith(prefix, StringComparison.Ordinal);

    static bool StartSaid(string prefix) => Starts(RigDriver.StartHeightSaid, prefix);

    /// <summary>The smallest and largest em (points) among the glyphs <paramref name="label"/> draws, size tags
    /// included; infinity and 0 when it draws none.</summary>
    static void GlyphEms(TMP_Text label, out float least, out float most)
    {
        var info = label.textInfo;
        least = float.PositiveInfinity;
        most = 0f;
        for (int i = 0; i < info.characterCount; i++)
        {
            var ch = info.characterInfo[i];
            if (!ch.isVisible)
                continue;
            least = Mathf.Min(least, ch.pointSize);
            most = Mathf.Max(most, ch.pointSize);
        }
    }

    /// <summary>vr.456's prompt text as the eye sees it (#456): every drawn glyph's em at least
    /// <see cref="ReadableText.MinDegrees"/> and the largest at least <see cref="ReadableText.PromptDegrees"/>, both
    /// times <c>UI.TextScale</c> (less 0.1 for the eye moving between the pose and the read), its lowest glyph
    /// above the ring under it, clear of the ring's edge, and opaque on the full dark halo (an underlay at least
    /// 0.4 wide, else an outline) that backs it over sand and sky. Null when it reads; <paramref name="seen"/> says
    /// what was measured either way.</summary>
    static string PromptTextBad(TMP_Text label, Vector3 eye, Vector3 ring, out string seen)
    {
        GlyphEms(label, out float least, out float most);
        float perPoint = Mathf.Abs(label.transform.lossyScale.y);
        float distance = Vector3.Distance(eye, label.transform.position);
        float small = ReadableText.Degrees(least * perPoint, distance);
        float big = ReadableText.Degrees(most * perPoint, distance);
        var bounds = label.textBounds;
        var low = label.transform.TransformPoint(new Vector3(bounds.center.x, bounds.min.y, 0f));
        float clear =
            (low.y > ring.y ? 1f : -1f) * Vector3.Angle(low - eye, ring - eye)
            - CueLayout.HoverDegrees * 0.5f;
        float scale = SpatialRuntime.TextScale;
        var mat = label.fontSharedMaterial;
        bool backed =
            mat != null
            && (
                (
                    mat.IsKeywordEnabled(ShaderUtilities.Keyword_Underlay)
                    && mat.GetFloat(ShaderUtilities.ID_UnderlayDilate) >= 0.4f
                )
                || (
                    mat.HasProperty(ShaderUtilities.ID_OutlineWidth)
                    && mat.GetFloat(ShaderUtilities.ID_OutlineWidth) >= 0.1f
                )
            );
        seen = F(
            $"text em {small:0.00} to {big:0.00} deg at {distance:0.00} m, text scale {scale:0.00}, {clear:0.0} deg over the ring, alpha {label.color.a:0.00}, material {(mat != null ? mat.name : "none")}"
        );
        if (!(small >= ReadableText.MinDegrees * scale - 0.1f))
            return F(
                $"the prompt's smallest text is under {ReadableText.MinDegrees * scale:0.0} deg"
            );
        if (!(big >= ReadableText.PromptDegrees * scale - 0.1f))
            return F($"the prompt's text is under {ReadableText.PromptDegrees * scale:0.0} deg");
        if (!(label.color.a >= 0.99f))
            return "the prompt's text is not opaque";
        if (!backed)
            return "the prompt's text has no dark halo behind it";
        return clear > 0f ? null : "the prompt's text reaches into its ring";
    }

    IEnumerator StartHeightStep()
    {
        var rig = VRRig.Instance;
        if (rig != null && rig.SeatedMode)
        {
            stepSkip = "seated: the prompt asks a standing player";
            yield break;
        }
        var entry = CameraFeature.CalibrateHeightOnStart;
        var modeEntry = CameraFeature.WorldScaleModeEntry;
        var scaleEntry = CameraFeature.WorldScaleEntry;
        if (entry == null)
        {
            Fail("Camera.CalibrateHeightOnStart not bound");
            yield break;
        }
        if (modeEntry == null || scaleEntry == null)
        {
            Fail("Camera.WorldScale not bound");
            yield break;
        }
        Character c = null;
        yield return StanceSetup(x => c = x);
        if (c == null)
            yield break;
        // After StanceSetup, which sets the step's restore anew.
        bool overrideWas = rig.OriginOverride;
        var modeWas = modeEntry.Value;
        float scaleWas = scaleEntry.Value;
        OnRestore(() =>
        {
            // Off before VR comes back, so a step cut off mid-restart arms nothing for the next one.
            entry.Value = false;
            rig.OriginOverride = overrideWas;
            Script(true).Trigger = 0f;
            Script(false).Trigger = 0f;
            Script(true).Tracked = true;
            Script(false).Tracked = true;
            ReleaseHead();
            VRSession.SetActive(true);
            modeEntry.Value = modeWas;
            scaleEntry.Value = scaleWas;
            rig.Recenter();
        });
        modeEntry.Value = WorldScaleMode.Auto;
        var home = CaseHome(rig);
        var level = LevelNow();
        var hands = HandsNow();
        bool offLeft = VRInput.OffHandLeft;
        bool dom = !offLeft;
        var notes = new List<string>();
        float baseline = float.NaN;
        float offsetWas = 0f;
        int promptsWas = 0;
        bool freeBefore = false;
        // Watched on every frame of a measure and its landing (Track).
        float alphaAtChange = float.NaN;
        float saidAt = -1f;
        bool labelSaid = false;

        // The prompt's label size, and the result notice's after it: the notice is back at a hint's size.
        float promptPoints = float.NaN;
        float noticePoints = float.NaN;

        static StartHeight Sh() => RigDriver.StartCalibration;

        float HeadPitch()
        {
            var f = rig.Head.localRotation * Vector3.forward;
            return Mathf.Asin(Mathf.Clamp(f.y, -1f, 1f)) * Mathf.Rad2Deg;
        }

        float EyesOverGround() =>
            Terrain(rig.Head.position, Vector3.down, 4f, out var ground)
                ? rig.Head.position.y - ground.point.y
                : float.NaN;

        static float AutoScaleFor(float real) =>
            WorldScale.RigScale(WorldScale.Auto(real, RigDriver.ScaleEyes.Avatar));

        static float RealEye(float y) =>
            XRRuntimeInfo.FloorTracking ? y : HeightCalibration.DefaultStandingEyeHeight;

        bool OffsetMoved() => Mathf.Abs(rig.HeightOffset - offsetWas) > 1e-4f;

        // The scripted head at y with that pitch (deg, up), the hands hanging by the sides; a setup fault or null.
        string Place(float y, float pitch = 0f)
        {
            var eye = new Vector3(home.x, y, home.z);
            var turn = level * Quaternion.Euler(-pitch, 0f, 0f);
            ScriptHead(eye, turn);
            PlaceHands(
                hands,
                home,
                Quaternion.identity,
                Vector3.up * (y - home.y - StartHandsDown)
            );
            var look = turn * Vector3.forward;
            foreach (bool left in new[] { true, false })
                if (Vector3.Angle(look, Script(left).Position - eye) < 40f)
                    return $"setup: the {Side(left)} hand is within 40 deg of the look";
            return null;
        }

        // A VR stop resets what Arm() does not: the driver's pending result notice (private, held up to 5 s behind a
        // blink) and StartHeightSaid. So every clause ends by waiting for its own notice, and this clears the said
        // text, before the next arms.
        bool Rearm(float y, float pitch = 0f)
        {
            if (!entry.Value)
            {
                Fail(
                    "setup: Camera.CalibrateHeightOnStart is off, so an armed calibration ends on the next frame"
                );
                return false;
            }
            var bad = Place(y, pitch);
            if (bad != null)
            {
                Fail(bad);
                return false;
            }
            RigDriver.StartHeightSaid = null;
            offsetWas = rig.HeightOffset;
            promptsWas = RigDriver.StartHeightPrompts;
            Sh().Arm();
            return true;
        }

        // A real VR stop and start, as vr.261 makes one; with y null the real head stays.
        IEnumerator Restart(float? y, bool on)
        {
            if (y is float at && Place(at) is { } bad)
            {
                Fail(bad);
                yield break;
            }
            entry.Value = on;
            RigDriver.StartHeightSaid = null;
            offsetWas = rig.HeightOffset;
            promptsWas = RigDriver.StartHeightPrompts;
            VRSession.SetActive(false);
            yield return Wait(0.5f);
            VRSession.SetActive(true);
            // The scripted head may not survive the stop: put it back.
            if (y is float again)
                Place(again);
        }

        // The prompt goes up: on the first frame the triggers are taken its text is already shown (step 11's order).
        IEnumerator Asked(string what, float timeout = 8f, float cone = 10f)
        {
            var sh = Sh();
            freeBefore = false;
            yield return WaitFor(
                () =>
                {
                    freeBefore |= !RigDriver.TriggersTaken;
                    return RigDriver.TriggersTaken;
                },
                timeout
            );
            if (!RigDriver.TriggersTaken)
            {
                Fail(
                    F(
                        $"{what}: setup: no prompt: phase {sh.Phase}, gate {RigDriver.StartHeightGate ?? "open"}, head pitch {HeadPitch():0} deg, raw triggers {RigDriver.RawTrigger[0]:0.00} / {RigDriver.RawTrigger[1]:0.00}"
                    )
                );
                yield break;
            }
            string text = AffordanceRuntime.LabelText;
            if (
                sh.Phase != StartHeightPhase.Prompt
                || !AffordanceRuntime.LabelShown
                || !Starts(text, "Stand straight")
            )
            {
                AffordanceRuntime.HoverDrawn(offLeft, out var slot, out _);
                Fail(
                    $"{what}: triggers taken before the prompt's text: phase {sh.Phase}, label {(AffordanceRuntime.LabelShown ? "shown" : "hidden")} '{FirstLine(text)}', the off hand's cue {slot}"
                );
                yield break;
            }
            yield return WaitFor(
                () =>
                    AffordanceRuntime.HoverDrawn(offLeft, out var r, out _)
                    && r == DenyReason.Coach
                    && ControllerHints.Lit(dom, VRControl.Trigger),
                1f
            );
            bool drawn = AffordanceRuntime.HoverDrawn(offLeft, out var reason, out var ring);
            var label = AffordanceRuntime.Label;
            float off =
                label != null
                    ? Vector3.Angle(rig.Head.forward, label.transform.position - rig.Head.position)
                    : float.NaN;
            if (!drawn || reason != DenyReason.Coach)
                Fail($"{what}: the prompt's mark is not drawn at the off hand's cue ({reason})");
            else if (!ControllerHints.Lit(dom, VRControl.Trigger))
                Fail($"{what}: the confirming trigger is not lit on the controller");
            else if (!(off <= cone))
                Fail(
                    F($"{what}: the prompt stands {off:0} deg off the look, want {cone:0} at most")
                );
            else if (PromptTextBad(label, rig.Head.position, ring, out var seen) is { } bad)
                Fail($"{what}: {bad} ({seen})");
            else
            {
                promptPoints = label.fontSize;
                if (what == "short")
                    notes.Add("short: " + seen);
            }
        }

        // A scripted pull: taken from the game, seen by the prompt.
        IEnumerator Pull(bool left)
        {
            Script(left).Trigger = 1f;
            float end = Now + 0.2f;
            do yield return null;
            while (Now < end);
            float game = VRInput.Hand(left).Trigger;
            float raw = RigDriver.RawTrigger[left ? 0 : 1];
            Script(left).Trigger = 0f;
            if (game != 0f || raw != 1f)
                Fail(
                    F(
                        $"the {Side(left)} trigger's pull reached the game ({game:0.00}) or missed the prompt (raw {raw:0.00})"
                    )
                );
        }

        // The end of every clause that leaves a prompt up: the skip, its notice, the triggers back.
        IEnumerator Close(string what)
        {
            yield return Pull(offLeft);
            if (!stepOk)
                yield break;
            yield return WaitFor(() => StartSaid("Height kept") && !RigDriver.TriggersTaken, 3f);
            if (!StartSaid("Height kept"))
                Fail($"{what}: the skip notice was not shown");
            else if (RigDriver.TriggersTaken)
                Fail($"{what}: the triggers stayed taken after the skip");
        }

        bool Track()
        {
            if (float.IsNaN(alphaAtChange) && OffsetMoved())
                alphaAtChange = FadeView.Alpha;
            if (saidAt < 0f && StartSaid("Eye height set"))
                saidAt = Now;
            if (
                saidAt >= 0f
                && Now - saidAt <= 1f
                && Starts(AffordanceRuntime.LabelText, "Eye height set")
            )
            {
                labelSaid = true;
                noticePoints = AffordanceRuntime.Label.fontSize;
            }
            return true;
        }

        // As RecentersAtHeights waits: the fade clear, the Auto scale for y, the body standing.
        IEnumerator Landed(float y)
        {
            float want = AutoScaleFor(RealEye(y));
            yield return WaitFor(
                () =>
                    Track()
                    && FadeView.Alpha < FadedAbove
                    && Mathf.Abs(rig.Scale - want) <= 0.002f
                    && !c.data.isCrouching
                    && c.data.isGrounded,
                3f
            );
        }

        // A pull, then the 2 s stand measured at y. during(t) runs on every frame of the measure (t from the pull's end)
        // and returns a fault or null; measured runs once the measure is in, before the landing.
        IEnumerator Measure(
            string what,
            float y,
            IEnumerator pull,
            Func<float, string> during = null,
            Func<string> measured = null,
            bool changes = true
        )
        {
            var sh = Sh();
            alphaAtChange = float.NaN;
            saidAt = -1f;
            labelSaid = false;
            yield return pull;
            if (!stepOk)
                yield break;
            if (sh.Phase != StartHeightPhase.Measuring)
            {
                Fail($"{what}: the pull did not start the measure ({sh.Phase})");
                yield break;
            }
            float t0 = Now;
            int prompts = RigDriver.StartHeightPrompts;
            bool ring = false;
            string bad = null;
            bool Done() => sh.Last == StartHeightEvent.Measured && !sh.Pending;
            while (!Done() && Now - t0 <= 4f && bad == null)
            {
                Track();
                var cue = RigDriver.RecenterCue;
                if (sh.Phase != StartHeightPhase.Measuring)
                    bad =
                        $"{what}: the measure ended in {sh.Phase} (gate {RigDriver.StartHeightGate ?? "open"})";
                else if (RigDriver.StartHeightPrompts != prompts)
                    bad = $"{what}: the prompt went up again during the measure";
                else
                {
                    ring |=
                        Now - t0 <= 0.3f
                        && cue != null
                        && cue.Visible
                        && Vector3.Angle(rig.Head.forward, cue.Position - rig.Head.position) <= 15f;
                    bad = during?.Invoke(Now - t0);
                }
                if (bad == null)
                    yield return null;
            }
            if (bad != null)
            {
                Fail(bad);
                yield break;
            }
            if (!Done())
            {
                Fail(
                    F(
                        $"{what}: no measure within 4 s of the pull: phase {sh.Phase}, progress {sh.Progress:0.00}, gate {RigDriver.StartHeightGate ?? "open"}"
                    )
                );
                yield break;
            }
            float value = sh.Value;
            yield return WaitFor(() => !RigDriver.TriggersTaken, 0.2f);
            bool back = !RigDriver.TriggersTaken;
            if (measured?.Invoke() is { } after)
            {
                Fail($"{what}: {after}");
                yield break;
            }
            float maxFade = 0f;
            if (changes)
            {
                // The offset lands behind the blink that follows the measure.
                yield return WaitFor(() => Track() && OffsetMoved(), 3f);
                yield return Landed(y);
            }
            else
                for (float end = Now + 2f; Now < end; )
                {
                    Track();
                    maxFade = Mathf.Max(maxFade, FadeView.Alpha);
                    yield return null;
                }
            yield return WaitFor(() => Track() && labelSaid, 3f);
            float eye = RigMath.TrackedEyeHeight(rig.HeightOffset);
            float over = EyesOverGround();
            float want = AutoScaleFor(RealEye(y));
            string note = F(
                $"{what}: measured {value:0.000} m for a head at {y:0.000}, eye height {eye:0.000}, eyes {over:0.000} over the ground (baseline {baseline:0.000}), world scale {1f / rig.Scale:0.000}"
            );
            var fails = new List<string>();
            if (!(Mathf.Abs(value - y) <= 0.01f))
                fails.Add("the measure is not the head's height");
            if (changes)
            {
                if (!(Mathf.Abs(eye - y) <= 0.01f))
                    fails.Add("the offset is not for the measured head");
                if (!(alphaAtChange >= 0.95f))
                    fails.Add(
                        F($"the view was {alphaAtChange:0.00} black when the offset changed")
                    );
                if (!(Mathf.Abs(over - baseline) <= 0.05f))
                    fails.Add("the eyes left the avatar's eye height over the ground");
                if (Mathf.Abs(rig.Scale - want) > 0.002f)
                    fails.Add(F($"the Auto scale is not for {RealEye(y):0.00} m eyes"));
                if (c.data.isCrouching)
                    fails.Add("the body crouches after the measure");
            }
            else
            {
                if (OffsetMoved())
                    fails.Add("the same height changed the offset");
                if (maxFade > 0.5f)
                    fails.Add(F($"the same height blinked (fade {maxFade:0.00})"));
            }
            if (!ring)
                fails.Add("the ring did not fill ahead of the look");
            if (!back)
                fails.Add("the triggers stayed taken after the measure");
            if (!StartSaid("Eye height set"))
                fails.Add("the result notice was not shown");
            else if (!labelSaid)
                fails.Add(
                    $"the result notice did not keep the label ('{FirstLine(AffordanceRuntime.LabelText)}')"
                );
            else if (!(noticePoints < promptPoints))
                fails.Add(
                    F(
                        $"the result notice kept the prompt's text size ({noticePoints:0} pt, the prompt {promptPoints:0})"
                    )
                );
            if (fails.Count > 0)
                Fail(string.Join(", ", fails) + " | " + note);
            else
                notes.Add(note);
        }

        // ------------------------------------------------ the known start: an offset for 1.65 m, the setting off

        if (Place(HeightCalibration.DefaultStandingEyeHeight) is { } setup)
        {
            Fail(setup);
            yield break;
        }
        yield return Wait(0.1f);
        int recentered = 0;
        Action count = () => recentered++;
        rig.Recentered += count;
        try
        {
            rig.Recenter();
            yield return WaitFor(() => recentered > 0, 2f);
            yield return Landed(HeightCalibration.DefaultStandingEyeHeight);
            if (recentered == 0)
            {
                Fail("setup: no recenter for the known start");
                yield break;
            }
            baseline = EyesOverGround();
            if (float.IsNaN(baseline))
            {
                Fail("setup: no ground under the head");
                yield break;
            }

            // ------------------------------------------------ 1. short: a real VR start arms
            yield return Restart(StartShort, true);
            if (!stepOk)
                yield break;
            yield return Asked("short");
            if (!stepOk)
                yield break;
            if (!freeBefore)
            {
                Fail("short: the triggers were taken before the prompt went up");
                yield break;
            }
            yield return ShotNow("vr.456-prompt");
            yield return Measure("short", StartShort, Pull(dom));
            if (!stepOk)
                yield break;

            // ------------------------------------------------ 2. tall: the controllers lose tracking by the sides
            if (!Rearm(StartTall))
                yield break;
            yield return Asked("tall");
            if (!stepOk)
                yield break;
            bool untracked = false;
            yield return Measure(
                "tall, controllers untracked",
                StartTall,
                Pull(dom),
                during: t =>
                {
                    if (!untracked && t >= 0.1f)
                    {
                        Script(true).Tracked = false;
                        Script(false).Tracked = false;
                        untracked = true;
                    }
                    return null;
                },
                measured: () =>
                {
                    Script(true).Tracked = true;
                    Script(false).Tracked = true;
                    return untracked ? null : "setup: the controllers never lost tracking";
                }
            );
            Script(true).Tracked = true;
            Script(false).Tracked = true;
            if (!stepOk)
                yield break;

            // ------------------------------------------------ 3. same: no change, no blink
            if (!Rearm(StartTall))
                yield break;
            yield return Asked("same");
            if (!stepOk)
                yield break;
            yield return Measure("same", StartTall, Pull(dom), changes: false);
            if (!stepOk)
                yield break;

            // ------------------------------------------------ 4. skip: the off hand's trigger
            if (!Rearm(StartShort))
                yield break;
            yield return Asked("skip");
            if (!stepOk)
                yield break;
            yield return Pull(offLeft);
            if (!stepOk)
                yield break;
            yield return WaitFor(() => StartSaid("Height kept") && !RigDriver.TriggersTaken, 3f);
            if (Sh().Last != StartHeightEvent.Skipped || OffsetMoved())
            {
                Fail(F($"skip: {Sh().Last}, offset {offsetWas:0.000} -> {rig.HeightOffset:0.000}"));
                yield break;
            }
            if (!StartSaid("Height kept") || RigDriver.TriggersTaken)
            {
                Fail(
                    $"skip: notice '{FirstLine(RigDriver.StartHeightSaid)}', triggers taken {RigDriver.TriggersTaken}"
                );
                yield break;
            }
            yield return null;
            Script(dom).Trigger = 1f;
            yield return Wait(0.2f);
            float backPull = VRInput.Hand(dom).Trigger;
            Script(dom).Trigger = 0f;
            if (backPull != 1f)
            {
                Fail(F($"skip: the triggers did not come back to the game ({backPull:0.00})"));
                yield break;
            }
            notes.Add("skip: kept the offset, said so, the triggers came back");

            // ------------------------------------------------ 5. moving: the stick hides it, movement still works
            if (!Rearm(StartTall))
                yield break;
            yield return Asked("moving");
            if (!stepOk)
                yield break;
            var body = c.Center;
            LocomotionInput.TestPush(new Vector2(0f, 0.4f), 0.5f);
            float pushEnd = Now + 0.5f;
            yield return WaitFor(
                () => Sh().Phase == StartHeightPhase.Waiting && !RigDriver.TriggersTaken,
                0.5f
            );
            bool hidden = Sh().Phase == StartHeightPhase.Waiting && !RigDriver.TriggersTaken;
            yield return WaitFor(() => Now >= pushEnd, 1f);
            float moved = LevelOf(c.Center - body);
            if (!hidden || moved <= 0.05f)
            {
                Fail(
                    F(
                        $"moving: hidden {hidden} ({Sh().Phase}, gate {RigDriver.StartHeightGate ?? "open"}), the body moved {moved:0.00} m"
                    )
                );
                yield break;
            }
            yield return Asked("moving, after the push", 6f);
            if (!stepOk)
                yield break;
            yield return Close("moving");
            if (!stepOk)
                yield break;
            notes.Add(F($"moving: hid under the stick, the body walked {moved:0.00} m, came back"));

            // ------------------------------------------------ 6. turned: past the cone it hides
            if (!Rearm(StartTall))
                yield break;
            yield return Asked("turned");
            if (!stepOk)
                yield break;
            var eyeAt = new Vector3(home.x, StartTall, home.z);
            for (float s = Now; Now - s < 0.3f; )
            {
                ScriptHead(eyeAt, level * Quaternion.Euler(0f, 60f * (Now - s) / 0.3f, 0f));
                yield return null;
            }
            ScriptHead(eyeAt, level * Quaternion.Euler(0f, 60f, 0f));
            yield return WaitFor(
                () => Sh().Phase == StartHeightPhase.Waiting && !RigDriver.TriggersTaken,
                0.3f
            );
            if (Sh().Phase != StartHeightPhase.Waiting || RigDriver.TriggersTaken)
            {
                Fail($"turned: the prompt stayed up 60 deg off the look ({Sh().Phase})");
                yield break;
            }
            yield return Asked("turned, the new look", 6f, 25f);
            if (!stepOk)
                yield break;
            yield return Close("turned");
            if (!stepOk)
                yield break;
            for (float s = Now; Now - s < 0.3f; )
            {
                ScriptHead(eyeAt, level * Quaternion.Euler(0f, 60f * (1f - (Now - s) / 0.3f), 0f));
                yield return null;
            }
            Place(StartTall);
            notes.Add("turned: hid 60 deg off, came back ahead of the new look");

            // ------------------------------------------------ 7. lookup: off level it never goes up, and says so once
            if (!Rearm(StartTall, 40f))
                yield break;
            string upBad = null;
            for (float s = Now; Now - s < 4f && upBad == null; )
            {
                yield return null;
                if (RigDriver.StartHeightPrompts != promptsWas || RigDriver.TriggersTaken)
                    upBad = "lookup: the prompt went up with the head 40 deg up";
            }
            if (upBad == null && !StartSaid("Height check"))
                upBad =
                    $"lookup: no waiting notice ('{FirstLine(RigDriver.StartHeightSaid)}', gate {RigDriver.StartHeightGate ?? "open"})";
            if (upBad != null)
            {
                Fail(upBad);
                yield break;
            }
            Place(StartTall);
            yield return Asked("lookup, level");
            if (!stepOk)
                yield break;
            yield return Close("lookup");
            if (!stepOk)
                yield break;
            notes.Add(
                "lookup: no prompt 40 deg up, the waiting notice once, the prompt once level"
            );

            // ------------------------------------------------ 8. marked: another feature's cue in the off hand's slot
            if (!Rearm(StartTall))
                yield break;
            yield return Asked("marked");
            if (!stepOk)
                yield break;
            int marks = RigDriver.StartHeightPrompts;
            string markBad = null;
            int frames = 0;
            for (float s = Now; Now - s < 1.5f && markBad == null; frames++)
            {
                var p = rig.Hand(offLeft).position;
                Affordance.Mark(offLeft, p, DenyHint.At(p));
                yield return null;
                if (frames < 1)
                    continue;
                if (Sh().Phase != StartHeightPhase.Waiting || RigDriver.TriggersTaken)
                    markBad =
                        $"marked: still up {frames + 1} frames after another cue took the slot";
                else if (RigDriver.StartHeightPrompts != marks)
                    markBad = "marked: the prompt went up over another cue";
                else if (RigDriver.StartHeightGate != "the off hand's cue is in use")
                    markBad =
                        $"marked: gate {RigDriver.StartHeightGate ?? "open"}, want the off hand's cue in use";
            }
            if (markBad != null)
            {
                Fail(markBad);
                yield break;
            }
            yield return Asked("marked, the slot free again", StartHeight.ReadySeconds + 1f);
            if (!stepOk)
                yield break;
            yield return Close("marked");
            if (!stepOk)
                yield break;
            notes.Add("marked: hid while the off hand's cue was taken, came back once it was free");

            // ------------------------------------------------ 9. blink: a scale blink passes over the measure
            if (!Rearm(StartShort))
                yield break;
            yield return Asked("blink");
            if (!stepOk)
                yield break;
            bool forced = false;
            bool black = false;
            float scaleBefore = rig.Scale;
            yield return Measure(
                "blink",
                StartShort,
                Pull(dom),
                during: t =>
                {
                    if (!forced && t >= 0.3f)
                    {
                        scaleEntry.Value = 1f / rig.Scale < 1f ? WorldScale.Max : WorldScale.Min;
                        modeEntry.Value = WorldScaleMode.Manual;
                        forced = true;
                    }
                    black |= FadeView.Alpha >= 0.95f;
                    return null;
                },
                measured: () =>
                {
                    bool rescaled = Mathf.Abs(rig.Scale - scaleBefore) > 0.002f;
                    modeEntry.Value = WorldScaleMode.Auto;
                    scaleEntry.Value = scaleWas;
                    return !forced || !black ? "setup: no blink during the measure"
                        : !rescaled ? "setup: the forced scale did not land"
                        : null;
                }
            );
            if (!stepOk)
                yield break;

            // ------------------------------------------------ 10. groundblip: two dropped steps of the ground flag
            if (!Rearm(StartTall))
                yield break;
            yield return Asked("groundblip");
            if (!stepOk)
                yield break;
            int blips = 0;
            yield return Measure(
                "groundblip",
                StartTall,
                Pull(dom),
                during: t =>
                {
                    // A coroutine runs after the physics step and before RigDriver.LateUpdate: the gate reads this.
                    if (blips is 1 or 2 && !RigDriver.StartHeightOffGround)
                        return "setup: the ground flag write did not reach the gate";
                    if (blips < 2 && t >= 0.3f)
                    {
                        c.data.isGrounded = false;
                        blips++;
                    }
                    else if (blips == 2)
                        blips = 3;
                    return null;
                },
                measured: () => blips == 3 ? null : "setup: the ground flag was not dropped"
            );
            if (!stepOk)
                yield break;
            // The control: 0.3 s off the ground (short of the 0.5 s Land() needs) is past the grace.
            if (!Rearm(StartTall))
                yield break;
            yield return Asked("groundblip control");
            if (!stepOk)
                yield break;
            for (float s = Now; Now - s < 0.3f; )
            {
                c.data.isGrounded = false;
                yield return null;
            }
            for (int i = 0; i < 2; i++)
            {
                c.data.isGrounded = false;
                yield return null;
            }
            if (
                Sh().Phase != StartHeightPhase.Waiting
                || RigDriver.TriggersTaken
                || RigDriver.StartHeightGate != "not standing on the ground"
            )
            {
                Fail(
                    $"groundblip control: 0.3 s off the ground left {Sh().Phase}, triggers taken {RigDriver.TriggersTaken}, gate {RigDriver.StartHeightGate ?? "open"}"
                );
                yield break;
            }
            yield return Asked("groundblip control, back on the ground", 6f);
            if (!stepOk)
                yield break;
            yield return Close("groundblip control");
            if (!stepOk)
                yield break;
            notes.Add("groundblip control: 0.3 s off the ground hid the prompt");

            // ------------------------------------------------ 11. restless: no still stand, back to the prompt
            if (!Rearm(StartShort))
                yield break;
            yield return Asked("restless");
            if (!stepOk)
                yield break;
            yield return Pull(dom);
            if (!stepOk)
                yield break;
            for (float s = Now; Now - s < StartHeight.MeasureSeconds + 1f; )
            {
                float bob = 0.06f * Mathf.Sin(2f * Mathf.PI * 1.5f * (Now - s));
                ScriptHead(new Vector3(home.x, StartShort + bob, home.z), level);
                yield return null;
            }
            Place(StartShort);
            if (
                Sh().Phase != StartHeightPhase.Prompt
                || !Sh().Retrying
                || OffsetMoved()
                || !Starts(AffordanceRuntime.LabelText, "Could not measure")
            )
            {
                Fail(
                    $"restless: {Sh().Phase}, retrying {Sh().Retrying}, offset moved {OffsetMoved()}, label '{FirstLine(AffordanceRuntime.LabelText)}'"
                );
                yield break;
            }
            yield return Close("restless");
            if (!stepOk)
                yield break;
            notes.Add("restless: a bobbing head measured nothing and the prompt asked again");

            // ------------------------------------------------ 12. recenter: one on the body takes the height and ends it
            if (!Rearm(StartShort))
                yield break;
            yield return Asked("recenter");
            if (!stepOk)
                yield break;
            recentered = 0;
            rig.Recenter();
            for (int i = 0; i < 2 && RigDriver.StartHeightGate != "recenter on its way"; i++)
                yield return null;
            if (
                Sh().Phase != StartHeightPhase.Waiting
                || RigDriver.StartHeightGate != "recenter on its way"
            )
            {
                Fail(
                    $"recenter: {Sh().Phase}, gate {RigDriver.StartHeightGate ?? "open"} while the recenter was on its way"
                );
                yield break;
            }
            yield return WaitFor(() => recentered > 0, 2f);
            if (recentered == 0)
            {
                Fail("recenter: setup: no recenter");
                yield break;
            }
            yield return WaitFor(() => !Sh().Pending && !RigDriver.TriggersTaken, 0.2f);
            if (Sh().Pending || RigDriver.TriggersTaken)
            {
                Fail($"recenter: the calibration went on after it ({Sh().Phase})");
                yield break;
            }
            yield return Landed(StartShort);
            float recenteredEye = RigMath.TrackedEyeHeight(rig.HeightOffset);
            int promptsAfter = RigDriver.StartHeightPrompts;
            yield return WaitFor(
                () =>
                    RigDriver.StartHeightPrompts != promptsAfter
                    || RigDriver.StartHeightSaid != null,
                2f
            );
            if (!(Mathf.Abs(recenteredEye - StartShort) <= 0.01f))
            {
                Fail(
                    F(
                        $"recenter: the offset is for {recenteredEye:0.000} m, not the head's {StartShort:0.00}"
                    )
                );
                yield break;
            }
            if (RigDriver.StartHeightPrompts != promptsAfter || RigDriver.StartHeightSaid != null)
            {
                Fail(
                    $"recenter: a prompt or notice followed ('{FirstLine(RigDriver.StartHeightSaid)}')"
                );
                yield break;
            }
            notes.Add(F($"recenter: ended the calibration and took {recenteredEye:0.000} m"));

            // ------------------------------------------------ 13. stage: one under the title's override takes nothing
            bool was = rig.OriginOverride;
            if (!Rearm(StartTall))
                yield break;
            rig.OriginOverride = true;
            recentered = 0;
            rig.Recenter();
            string stageBad = null;
            int hold = 0;
            for (float s = Now; hold < 3 && stageBad == null && Now - s <= 1f; )
            {
                yield return null;
                if (Sh().Phase != StartHeightPhase.Waiting)
                    stageBad = $"stage: {Sh().Phase} under the override";
                else if (RigDriver.StartHeightPrompts != promptsWas)
                    stageBad = "stage: the prompt went up under the override";
                if (recentered > 0)
                    hold++;
            }
            rig.OriginOverride = was;
            if (stageBad == null && recentered == 0)
                stageBad = "stage: setup: no Recentered under the override";
            if (stageBad == null && (!Sh().Pending || OffsetMoved()))
                stageBad = F(
                    $"stage: the recenter under the override ended it ({Sh().Phase}) or took a height ({offsetWas:0.000} -> {rig.HeightOffset:0.000})"
                );
            if (stageBad != null)
            {
                Fail(stageBad);
                yield break;
            }
            yield return Asked("stage, after the override");
            if (!stepOk)
                yield break;
            yield return Close("stage");
            if (!stepOk)
                yield break;
            notes.Add(
                "stage: a recenter under the origin override left it armed and the prompt came"
            );

            // ------------------------------------------------ 14. off: a VR start with the setting off arms nothing
            yield return Restart(StartTall, false);
            if (!stepOk)
                yield break;
            yield return Wait(4f);
            if (Sh().Pending || RigDriver.StartHeightPrompts != promptsWas || OffsetMoved())
            {
                Fail(
                    F(
                        $"off: {Sh().Phase}, prompts {RigDriver.StartHeightPrompts - promptsWas}, offset {offsetWas:0.000} -> {rig.HeightOffset:0.000}"
                    )
                );
                yield break;
            }
            Script(dom).Trigger = 1f;
            yield return Wait(0.2f);
            float offPull = VRInput.Hand(dom).Trigger;
            Script(dom).Trigger = 0f;
            if (offPull != 1f)
            {
                Fail(F($"off: a trigger pull reads {offPull:0.00} in the game"));
                yield break;
            }
            notes.Add("off: no prompt, the offset kept, the trigger the game's");

            // ------------------------------------------------ 15. rig-driven: the real head and trigger
            if (RigDriven(StartHeightId))
                yield return StartHeightDriven();
            else
                notes.Add("rig-driven clause skipped: no rig driver");
            if (!stepOk)
                yield break;
        }
        finally
        {
            rig.Recentered -= count;
        }
        Script(true).Trigger = 0f;
        Script(false).Trigger = 0f;
        ReleaseHead();
        entry.Value = false;
        stepNote = string.Join("; ", notes);
        yield return RecenterHead(rig);

        // The scripted hands and head dropped as vr.505 drops them; the head lifted to StartTall by move_head.
        IEnumerator StartHeightDriven()
        {
            var saved = VRInput.TestOverride;
            VRInput.TestOverride = null;
            float lift = float.NaN;
            try
            {
                EmitDrive(StartHeightId, "rest", Released());
                yield return Wait(0.5f);
                lift = StartTall - VRInput.HeadPosition.y;
                EmitDrive(
                    StartHeightId,
                    F($"lift the head to {StartTall:0.00}"),
                    [RigDrive.LiftHead(0f, lift)]
                );
                yield return WaitFor(
                    () => Mathf.Abs(VRInput.HeadPosition.y - StartTall) <= 0.02f,
                    DriveWait
                );
                if (Mathf.Abs(VRInput.HeadPosition.y - StartTall) > 0.02f)
                {
                    Fail(
                        F(
                            $"driven: setup: the driver did not move the head (at {VRInput.HeadPosition.y:0.00} m)"
                        )
                    );
                    yield break;
                }
                yield return Restart(null, true);
                yield return Asked("driven");
                if (!stepOk)
                    yield break;
                yield return Measure("driven", VRInput.HeadPosition.y, DrivenPull());
            }
            finally
            {
                if (!float.IsNaN(lift))
                    EmitDrive(StartHeightId, "lower the head back", [RigDrive.LiftHead(0f, -lift)]);
                VRInput.TestOverride = saved;
            }
        }

        IEnumerator DrivenPull()
        {
            EmitDrive(
                StartHeightId,
                "pull the confirming trigger",
                Released(RigDrive.Trigger(0.1f, dom, 1f), RigDrive.Trigger(0.6f, dom, 0f))
            );
            yield return WaitFor(
                () => Sh().Phase == StartHeightPhase.Measuring || !Sh().Pending,
                DriveWait
            );
            if (Sh().Phase != StartHeightPhase.Measuring)
                Fail($"driven: setup: the driver's pull did not start the measure ({Sh().Phase})");
        }
    }
}
