using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Locomotion;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// Smooth turning and hand-relative walking (#218): the two stick settings no other step switches on, since the run
/// pins snap turning's default and <c>Locomotion.MoveRelativeTo</c> to Head.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>
    /// <c>vr.16b-smooth-turn</c>: with <c>Comfort.TurnMode</c> Smooth, the turn stick held fully right for 1 s of real
    /// time turns the rig by <c>Comfort.SmoothTurnSpeed</c> times that time within 10 %, at timeScale 1 and 0.5 (turning
    /// runs on real seconds, LookPatches.Tick), the eye slides under 2 cm, and with the vignette on the turn closes it
    /// above 0.05 and it opens back to 0.05 within 0.5 s of the release. TurnMode is then put back and, one frame later,
    /// TurnMode and <c>Comfort.Preset</c> must read as they did at the start (the preset handler moves to Custom and back,
    /// ComfortConfig.OnValueChanged). The step never writes the preset.
    /// </summary>
    IEnumerator SmoothTurnStep()
    {
        var rig = VRRig.Instance;
        if (
            !Plugin.Settings.TryGetEntry<string>("Comfort", "TurnMode", out var turnMode)
            || !Plugin.Settings.TryGetEntry<string>("Comfort", "Preset", out var preset)
        )
        {
            stepSkip = "player.look not installed";
            yield break;
        }
        string turnWas = turnMode.Value;
        string presetWas = preset.Value;
        float scaleWas = Time.timeScale;
        float yaw0 = rig.Origin.eulerAngles.y;
        bool hand = VRInput.LeftHanded;
        // Safety net for a timed-out step, whose finally never runs: the stick, the scale, the setting and the heading
        // (two passes leave the rig about 120 degrees round, and vr.17 walks straight after).
        OnRestore(() =>
        {
            Script(hand).Stick = Vector2.zero;
            Time.timeScale = scaleWas;
            turnMode.Value = turnWas;
            if (rig != null && rig.Origin != null)
                rig.RotateYaw(SelfTestChecks.YawDelta(rig.Origin.eulerAngles.y, yaw0));
        });
        turnMode.Value = "Smooth";
        float speed = ComfortConfig.SmoothTurnSpeed;
        // The ring this speed should close (LocomotionDriver feeds the turn rate to a default ComfortVignette).
        var ring = new ComfortVignette();
        float ringWant =
            ComfortConfig.VignetteStrength
            * ComfortVignette.Drive(speed, ring.AngularMin, ring.AngularMax);
        var fails = new List<string>();
        var notes = new List<string>();
        foreach (float scale in new[] { 1f, 0.5f })
        {
            // Start from an open ring, so "on then off" is this turn's and not a leftover.
            yield return WaitFor(() => LocomotionDriver.Intensity <= 0.05f, 1.5f);
            float ring0 = LocomotionDriver.Intensity;
            Time.timeScale = scale;
            float turned = 0f,
                slide = 0f,
                peak = 0f,
                held = 0f,
                relaxed = float.NaN;
            try
            {
                yield return null;
                var eye0 = rig.Head.position;
                float last = rig.Origin.eulerAngles.y;
                Script(hand).Stick = new Vector2(1f, 0f);
                float t0 = Now;
                float released = float.NaN;
                // The stick is read on the next Update, so the turn lands a frame after each edge: sample past the release.
                while (float.IsNaN(released) || Now - released < 0.6f)
                {
                    if (float.IsNaN(released) && Now - t0 >= 1f)
                    {
                        Script(hand).Stick = Vector2.zero;
                        released = Now;
                        held = released - t0;
                    }
                    float yaw = rig.Origin.eulerAngles.y;
                    turned += SelfTestChecks.YawDelta(last, yaw);
                    last = yaw;
                    var d = rig.Head.position - eye0;
                    slide = Mathf.Max(slide, new Vector2(d.x, d.z).magnitude);
                    if (float.IsNaN(released))
                        peak = Mathf.Max(peak, LocomotionDriver.Intensity);
                    else if (float.IsNaN(relaxed) && LocomotionDriver.Intensity <= 0.05f)
                        relaxed = Now - released;
                    yield return null;
                }
            }
            finally
            {
                Script(hand).Stick = Vector2.zero;
                Time.timeScale = scaleWas;
            }
            float want = speed * held;
            string at = F($"timeScale {scale:0.0}");
            notes.Add(
                F(
                    $"{at}: turned {turned:0.0} deg in {held:0.00} s (want {want:0.0} at {speed:0} deg/s), eye slid {slide * 100f:0.0} cm"
                )
            );
            if (Mathf.Abs(turned - want) > 0.1f * want)
                fails.Add(F($"{at}: turned {turned:0.0} deg, want {want:0.0} within 10 %"));
            if (slide >= 0.02f)
                fails.Add(F($"{at}: eye slid {slide * 100f:0.0} cm in the turn"));
            if (!ComfortConfig.Vignette)
                notes.Add("vignette off");
            else if (ringWant <= 0.1f)
                notes.Add(
                    F(
                        $"{at}: vignette not checked: {speed:0} deg/s drives it only to {ringWant:0.00}"
                    )
                );
            else
            {
                notes.Add(
                    F(
                        $"{at}: vignette {ring0:0.00} before, peak {peak:0.00} (want about {ringWant:0.00}), open to 0.05 after {relaxed:0.00} s"
                    )
                );
                if (peak <= 0.05f)
                    fails.Add(F($"{at}: the turn did not close the vignette (peak {peak:0.00})"));
                if (!(relaxed <= 0.5f))
                    fails.Add(
                        F($"{at}: the vignette did not open to 0.05 within 0.5 s of the release")
                    );
            }
        }
        turnMode.Value = turnWas;
        yield return null;
        if (turnMode.Value != turnWas || preset.Value != presetWas)
            fails.Add(
                $"TurnMode round trip left TurnMode at {turnMode.Value} and the preset at {preset.Value} (were {turnWas}, {presetWas})"
            );
        yield return Shot("vr-16b-smooth");
        Conclude(fails, notes);
    }

    /// <summary>
    /// <c>vr.309e-stick-hand</c>: with <c>Locomotion.MoveRelativeTo</c> Hand and the head held level and still, the move
    /// hand aimed 90 degrees right, then left, of the head, and the move stick pushed forward for 1 s: the body walks at
    /// least 0.5 m within 20 degrees of the hand's level direction and at least 60 degrees off the head's forward
    /// (LocomotionInput.MoveStick, MoveInput.HandRelative). A hand the script cannot aim is a setup failure.
    /// </summary>
    IEnumerator StickHandStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (c == null || rig == null)
        {
            SetupFailed("no character or rig");
            yield break;
        }
        bool hand = !VRInput.LeftHanded;
        OnRestore(() =>
        {
            Script(hand).Stick = Vector2.zero;
            FreeTurn(hand);
        });
        if (SetForStep("Locomotion", "MoveRelativeTo", "Hand") == null)
        {
            stepSkip = "player.locomotion not installed";
            yield break;
        }
        if (!ClearHeading(c, rig, out float turn, out string obstacle, 2.5f))
        {
            SetupFailed("no clear 2.5 m to walk in in any heading: " + obstacle);
            yield break;
        }
        // The clear heading goes to the head's right: the +90 pass walks down it and the -90 pass walks back.
        rig.RotateYaw(turn - 90f);
        yield return Wait(0.8f);
        yield return RecenterHead(rig);
        OnRestore(ReleaseHead);
        var fails = new List<string>();
        var notes = new List<string>();
        foreach (float side in new[] { 90f, -90f })
        {
            ScriptHead(CaseHome(rig), LevelNow());
            yield return null;
            float headYaw = HeadYawNow();
            float target = headYaw + side;
            HoldTurn(
                hand,
                HandLook(Quaternion.Euler(0f, target, 0f) * Vector3.forward, Vector3.up)
            );
            float off = 180f;
            // Read what LocomotionInput.MoveStick reads, not the script.
            yield return WaitFor(
                () =>
                    (off = Mathf.Abs(Mathf.DeltaAngle(HeadYawNow() + side, HandYawNow(hand))))
                    <= 2f,
                0.5f
            );
            if (off > 2f || !VRInput.Hand(hand).Tracked || !VRInput.HeadTracked)
            {
                FreeTurn(hand);
                SetupFailed(
                    F(
                        $"the move hand could not be aimed {side:+0;-0} deg from the head: {off:0.0} deg off, hand tracked {VRInput.Hand(hand).Tracked}, head tracked {VRInput.HeadTracked}"
                    )
                );
                yield break;
            }
            // The directions asked for, carried to the world through the origin: not the product's own reading of
            // the hand (a mirrored walk would then pass), and not rig.Hand's transform here, which still holds the
            // pose from before the aim in the frame VRInput first reports it (122 and 180 deg off in the first runs,
            // 0 deg a second later).
            var handDir = Flat(
                rig.Origin.rotation * (Quaternion.Euler(0f, target, 0f) * Vector3.forward)
            );
            var headDir = Flat(
                rig.Origin.rotation * (Quaternion.Euler(0f, headYaw, 0f) * Vector3.forward)
            );
            float handAtAim = Vector3.Angle(handDir, Flat(rig.Hand(hand).rotation * FingersLocal));
            var from = c.Center;
            Script(hand).Stick = new Vector2(0f, 1f);
            yield return Wait(1f);
            float handSeen = Vector3.Angle(handDir, Flat(rig.Hand(hand).rotation * FingersLocal));
            Script(hand).Stick = Vector2.zero;
            yield return Wait(0.3f);
            var moved = Flat0(c.Center - from);
            float dist = moved.magnitude;
            float toHand = Vector3.Angle(moved, handDir);
            float toHead = Vector3.Angle(moved, headDir);
            // Signed, right of the head positive: an unsigned angle passes a walk mirrored to the other side.
            float turned = Vector3.SignedAngle(headDir, moved, Vector3.up);
            string at = F($"hand {side:+0;-0}");
            notes.Add(
                F(
                    $"{at}: walked {dist:0.00} m, {toHand:0} deg off the hand, {toHead:0} deg off the head, {turned:+0;-0} deg from the head (right is +); the rig's hand sat {handAtAim:0} deg off the aim in the frame it was set and {handSeen:0} deg after the walk"
                )
            );
            if (
                dist < 0.5f
                || toHand > 20f
                || toHead < 60f
                || Mathf.Abs(Mathf.DeltaAngle(turned, side)) > 20f
            )
                fails.Add(
                    F(
                        $"{at}: walked {dist:0.00} m {toHand:0} deg off the hand, {toHead:0} deg off the head and {turned:+0;-0} deg from it (want 0.5 m, 20 deg, 60 deg, {side:+0;-0} within 20)"
                    )
                );
            yield return Shot(side > 0f ? "vr-309e-hand-plus" : "vr-309e-hand-minus");
            FreeTurn(hand);
        }
        ReleaseHead();
        Conclude(fails, notes);
    }

    /// <summary>The headset's yaw as the move stick reads it (tracking space).</summary>
    static float HeadYawNow() => MoveInput.Yaw((VRInput.HeadRotation * Vector3.forward).N());

    /// <summary>The hand's pointing yaw as hand-relative walking reads it (tracking space).</summary>
    static float HandYawNow(bool left) =>
        MoveInput.Yaw(Rig.GripAxes.Fingers(VRInput.Hand(left).Rotation).N());
}
