using System.Collections;
using System.Collections.Generic;
using System.Text;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Social;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>dummy.vr.451: the reach-out over a lip judged in a player's terms (#451). vr.420 places the hand on the
/// gates' own shoulder line at 0.95 of their arm, so it passes whatever the gates ask.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Thumb, index, middle, ring, pinky as the session's Steam Frame grips read: the index out (pointing),
    /// the rest closed.</summary>
    static readonly float[] CurlsPointGrip = { 0f, 0f, 1f, 1f, 1f };

    /// <summary>Eye-to-hand distances (m) and offsets off the eye-to-friend's-hand line (deg) the matrix sweeps.</summary>
    static readonly float[] RealArmReaches = { 0.5f, 0.55f, 0.6f, 0.65f };

    static readonly float[] RealArmOffsets = { 0f, 10f, 20f, 30f };

    /// <summary>
    /// dummy.vr.451-reach-out-real-arm's reach from vr.420's lip: (1) a flat forward open hand 0.82 m from the estimated
    /// shoulder for 0.4 s teaches the arm to its 0.80 m clamp, as a long session ends; (2) the head looks at the
    /// dummy's nearest hand and the open hand holds 0.4 s at each eye-to-hand distance and offset off the eye's line to
    /// that hand (yaw, then a row pitched up at 0.60 m), resting at the side between poses so each pick starts fresh;
    /// per pose whether it armed, its stretch and aim and the gates it failed; (3) the first armed pose presses with the
    /// session's grip curls and holds the grip 3 s. FAIL when a pose at 0.55-0.65 m and 0-10 degrees does not arm, or
    /// when the held reach clears with the dummy still under the lip.
    /// </summary>
    IEnumerator RealArmReach(Character c, Character host)
    {
        var social = SocialHands.Instance;
        var fails = new List<string>();
        string ledgeNote = stepNote;
        try
        {
            // The dummy's warp onto the face may still run (its registration wait): a step that ends first warps it
            // again over it (BringHostBack), which the game warns breaks things.
            yield return WaitFor(() => !host.warping, 3f);
            // (1) Taught the way a session teaches it: the longest flat open-hand span, clamped to ReachOut.MaxArm.
            // Along the reach-out's own body yaw, read off its two shoulders: ReachOut.Learns takes only a hand within
            // 45 degrees of it, and on the rig that yaw stood 52 degrees off the head after the lip's warp (learned R
            // stayed 0.57).
            Script(false).Grip = 0f;
            Script(false).SkeletalCurls = CurlsOpen;
            float yawOff = 0f;
            for (float end = Now + 0.6f; Now < end; )
            {
                var right = social.ReachOutShoulder(false);
                var ahead = Flat(Vector3.Cross(right - social.ReachOutShoulder(true), Vector3.up));
                HeadFrame(out _, out var look, out _);
                yawOff = Vector3.SignedAngle(look, ahead, Vector3.up);
                SetHand(false, right + ahead * 0.82f);
                yield return null;
            }
            float arm = social.ReachOutArm;
            if (arm < ReachOut.MaxArm - 0.005f)
            {
                SetupSkip(
                    F(
                        $"setup failed: the flat stretch taught the arm {arm:0.00} m, not {ReachOut.MaxArm:0.00} (the reach-out's body yaw {yawOff:+0;-0} deg off the head, dummy warping {host.warping})"
                    )
                );
                yield break;
            }

            // (2) The pose matrix in head terms.
            LookAtPoint(NearestPart(host, false));
            yield return Wait(0.3f);
            if (!host.data.isClimbing || !CharacterGrabbing.TargetCanBeHelped(host, c))
            {
                ledgeHostLeft = LedgeHostState(c, host);
                yield break;
            }
            var rows = new StringBuilder();
            var misses = new List<string>();
            int mustArm = 0;
            float armedReach = float.NaN,
                armedYaw = 0f;
            for (int row = 0; row < RealArmReaches.Length * RealArmOffsets.Length + 3; row++)
            {
                bool pitched = row >= RealArmReaches.Length * RealArmOffsets.Length;
                float d = pitched ? 0.6f : RealArmReaches[row / RealArmOffsets.Length];
                float yaw = pitched ? 0f : RealArmOffsets[row % RealArmOffsets.Length];
                float pitch = pitched
                    ? RealArmOffsets[row - RealArmReaches.Length * RealArmOffsets.Length + 1]
                    : 0f;
                // At the side first, so the pick lapses (Grace) and each pose acquires on its own.
                SetHand(false, SpotTracking(false, new Vector3(0.25f, 0.75f, 0f)));
                yield return Wait(ReachOut.Dwell + ReachOut.Grace);
                for (float end = Now + 0.4f; Now < end; )
                {
                    SetHand(false, RealArmPose(host, d, yaw, pitch));
                    yield return null;
                }
                bool armed = social.ReachOutArmedNow(false) && social.ReachOutFriend(false) == host;
                string gates = RealArmGates(c, host, out float stretch, out float aim);
                bool busy = PhysicalInteraction.HandBusy(c, false, out var probe);
                if (gates.Contains("helpable", System.StringComparison.Ordinal))
                {
                    // The dummy left the face: MpReachOutLedge stages it once more, or SKIPs.
                    ledgeHostLeft = LedgeHostState(c, host);
                    yield break;
                }
                bool must = !pitched && d >= 0.55f && yaw <= 10f;
                // An unarmed session pose presses as the session did, for what the grip fell to.
                string press = "";
                if (must && !armed)
                {
                    Script(false).SkeletalCurls = CurlsPointGrip;
                    yield return GripTo(false, 1f, 0.1f);
                    yield return Frames(2);
                    press = F(
                        $", press {PhysicalInteraction.HandAction(false)} reaching {c.data.isReaching}"
                    );
                    Script(false).SkeletalCurls = CurlsOpen;
                    yield return GripTo(false, 0f, 0.1f);
                    // A grip on the lip climbs; a climbing body has no reach-out.
                    if (c.data.isClimbingAnything)
                    {
                        press += ", climbed";
                        yield return WaitFor(() => !c.data.isClimbingAnything, 1f);
                    }
                }
                rows.Append(
                    F(
                        $" d{d:0.00} yaw{yaw:0} pitch{pitch:0}: {(armed ? "armed" : "not armed")}, stretch {stretch:0.00}, aim {aim:0} deg, failed {gates}{(busy ? F($", hand busy ({probe})") : "")}{press};"
                    )
                );
                if (armed && float.IsNaN(armedReach))
                {
                    armedReach = d;
                    armedYaw = yaw;
                }
                if (must)
                {
                    mustArm++;
                    // Only the aim and stretch gates are #451's; an unarmed pose they pass is noted in its row.
                    if (!armed && gates != "none")
                        misses.Add(F($"d{d:0.00} yaw{yaw:0} ({gates})"));
                }
            }
            float need = SocialConfig.Instance.ReachOutStretch;
            string matrix = F(
                $"arm {arm:0.00} m (taught {yawOff:+0;-0} deg off the head), stretch limit {need:0.00} ({need * arm:0.00} m from the estimated shoulder), aim limit {ReachOut.AcquireDegrees:0} deg;{rows}"
            );
            Plugin.Log.LogInfo("[selftest] reach-out-real-arm " + matrix);
            if (misses.Count > 0)
                fails.Add(
                    F(
                        $"#451 aim/stretch: {misses.Count} of {mustArm} poses at d 0.55-0.65 m, 0-10 deg did not arm: {string.Join(", ", misses)}"
                    )
                );

            // (3) Held: the first armed pose presses and keeps the grip closed.
            string held = "no pose armed, nothing held";
            if (!float.IsNaN(armedReach))
                yield return RealArmHold(c, host, armedReach, armedYaw, fails, r => held = r);
            stepNote = F($"{ledgeNote}; {matrix} held: {held}");
            if (fails.Count > 0)
                Fail(string.Join("; ", fails) + " | " + stepNote);
        }
        finally
        {
            EndGlance();
            Script(false).Grip = 0f;
            Script(false).SkeletalCurls = null;
        }
    }

    /// <summary>The right hand <paramref name="d"/> m from the eye, along the eye's line to the dummy's nearest hand
    /// turned <paramref name="yaw"/> degrees to the right and <paramref name="pitch"/> up, in tracking space.</summary>
    static Vector3 RealArmPose(Character host, float d, float yaw, float pitch)
    {
        var rig = VRRig.Instance;
        var eye = rig.Head.position;
        var dir = (NearestPart(host, false) - eye).normalized;
        var right = Vector3.Cross(Vector3.up, dir).normalized;
        dir = Quaternion.AngleAxis(yaw, Vector3.up) * (Quaternion.AngleAxis(-pitch, right) * dir);
        return rig.Origin.InverseTransformPoint(eye + dir * d);
    }

    /// <summary>The acquire gates for the right hand against the dummy's nearest hand, as the #451 line names them.</summary>
    static string RealArmGates(Character c, Character host, out float stretch, out float aim)
    {
        var social = SocialHands.Instance;
        var shoulder = social.ReachOutShoulder(false).N();
        var hand = VRInput.Hand(false).Position.N();
        var target = VRRig.Instance.Origin.InverseTransformPoint(NearestPart(host, false)).N();
        stretch = ReachOut.Stretch(shoulder, hand, social.ReachOutArm);
        aim = ReachOut.AimDegrees(shoulder, hand, target);
        string failed =
            (CharacterGrabbing.TargetCanBeHelped(host, c) ? "" : " helpable")
            + (aim > ReachOut.AcquireDegrees ? " aim" : "")
            + (stretch < SocialConfig.Instance.ReachOutStretch ? " stretch" : "");
        return failed.Length == 0 ? "none" : failed.TrimStart();
    }

    /// <summary>Phase 3 of dummy.vr.451: the armed pose again, the grip closed with the session's curls and held 3 s;
    /// the dummy's rise, its climbing and A's reach every 0.25 s. A reach that ends with the grip still closed and the
    /// dummy short of the lip (under its drop less 0.3 m) is #451's "the hand let go".</summary>
    IEnumerator RealArmHold(
        Character c,
        Character host,
        float d,
        float yaw,
        List<string> fails,
        System.Action<string> note
    )
    {
        var social = SocialHands.Instance;
        SetHand(false, SpotTracking(false, new Vector3(0.25f, 0.75f, 0f)));
        yield return Wait(ReachOut.Dwell + ReachOut.Grace);
        for (float end = Now + 0.4f; Now < end; )
        {
            SetHand(false, RealArmPose(host, d, yaw, 0f));
            yield return null;
        }
        if (!social.ReachOutArmedNow(false))
        {
            note(F($"d{d:0.00} yaw{yaw:0} did not arm a second time, nothing held"));
            yield break;
        }
        float y0 = host.Center.y;
        float drop = c.Center.y - y0;
        Script(false).SkeletalCurls = CurlsPointGrip;
        yield return GripTo(false, 1f, 0.1f);
        yield return WaitFor(() => c.data.isReaching, 0.5f);
        string action = PhysicalInteraction.HandAction(false).ToString();
        if (!c.data.isReaching)
        {
            fails.Add(
                F(
                    $"#451 armed press: no reach 0.5 s after the grip at d{d:0.00} yaw{yaw:0} ({action}): {ReachOutState(false)}"
                )
            );
            note("no reach");
            yield break;
        }
        var trace = new StringBuilder();
        float cleared = float.NaN;
        float rise = 0f;
        float next = 0f;
        for (float t0 = Now; Now - t0 < 3f; )
        {
            yield return null;
            float t = Now - t0;
            rise = host.Center.y - y0;
            if (t >= next)
            {
                trace.Append(
                    F(
                        $" {t:0.00}s rise {rise:0.00} climbing {host.data.isClimbing} reaching {c.data.isReaching};"
                    )
                );
                next += 0.25f;
            }
            if (!c.data.isReaching)
            {
                cleared = t;
                break;
            }
        }
        string read = F(
            $"d{d:0.00} yaw{yaw:0} pressed ({action}), drop {drop:0.00} m, {(float.IsNaN(cleared) ? "held 3 s" : F($"cleared at {cleared:0.00} s"))}, rise {rise:0.00} m, climbing {host.data.isClimbing}, helpable {CharacterGrabbing.TargetCanBeHelped(host, c)};{trace}"
        );
        note(read);
        if (!float.IsNaN(cleared) && rise < drop - 0.3f)
            fails.Add(
                F(
                    $"#451 let go: the reach ended {cleared:0.00} s into the closed grip with the dummy risen {rise:0.00} of {drop:0.00} m (climbing {host.data.isClimbing}, helpable {CharacterGrabbing.TargetCanBeHelped(host, c)})"
                )
            );
    }
}
