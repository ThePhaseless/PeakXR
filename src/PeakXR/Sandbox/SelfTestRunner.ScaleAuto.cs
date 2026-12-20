using System.Collections;
using PeakXR.Core;
using PeakXR.Rig;
using PeakXR.UI.Common;
using PeakXR.VR;
using PeakXR.XR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>vr.616 (#220): <c>Camera.WorldScaleMode</c> Auto puts the real floor on the game floor.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Body speed (m/s) under which vr.616 counts the stance as still: RigDriver's own gate for the
    /// standing-eye measure (<c>StillSpeed</c>), so a stance this still lets the measure run.</summary>
    const float ScaleAutoStillSpeed = 0.2f;

    /// <summary>The world scale as <c>Camera.WorldScale</c> counts it; 0 outside VR.</summary>
    static float WorldScaleNow =>
        VRSession.Active && VRRig.Instance != null ? 1f / VRRig.Instance.Scale : 0f;

    /// <summary><see cref="WorldScaleNow"/> as the running step began, for its line.</summary>
    float stepScale;

    /// <summary>
    /// <see cref="SelfTestFeature.MeasuredScaleFlag"/>: the scale the product measures by itself, waited for. No launch
    /// measured at the airport's spawn, where the eyes read 1.52 m over the ground under them against 1.45 m on the hall's
    /// floor: that ground is not flat. The item room's steps stand still there between two warps for about as long as the
    /// measure takes, so it landed by chance, in 1 launch of 4 (#367). The scout stands on that floor until it lands, then
    /// goes back. About 6 s. The floor there is flat from 0.35 m in front of the item room's fixed place to 2.7 m behind
    /// it, 3 m to either side (raycasts, 0.1-0.2 m apart); in front it steps up 0.04 m, then 0.04 m again. Standing 0.35 m
    /// from that step, the settling body drifted up to 0.42 m toward or onto it: the ground under the eyes, its normal and
    /// the spine's bend flickered, and the steady stand the measure waits for did not come in 3 of 21 airport launches
    /// (#367). The first measure must not change the scout's eye the scale used: the default is the scout's usual stand,
    /// so a change means a wrong default or a scale changed behind a blink (#426).
    /// </summary>
    IEnumerator MeasuredScaleStart()
    {
        var rig = VRRig.Instance;
        var c = Character.localCharacter;
        bool measuredBefore = RigDriver.StandingEyeMeasured;
        float defaultEye = RigDriver.ScaleEyes.Avatar;
        // In the middle of that flat floor, behind the item room's fixed place: 1.6 m from the step in front of it.
        var stand = new Vector3(
            AirportRoom.OriginX,
            AirportRoom.FloorY + 0.1f,
            AirportRoom.OriginZ + 1f
        );
        warpedForProp = true;
        SandboxActions.Warp(c, CentreOver(c, stand));
        // The warp and its hold 1 s, the stand 1 s still and 1 s sampled (StandingEye).
        yield return WaitFor(() => RigDriver.StandingEyeMeasured, 8f);
        bool measured = RigDriver.StandingEyeMeasured;
        static float Want() =>
            WorldScale.RigScale(
                WorldScale.Auto(RigDriver.ScaleEyes.Real, RigDriver.ScaleEyes.Avatar)
            );
        // The new scale lands behind a blink.
        if (measured)
            yield return WaitFor(
                () => Mathf.Abs(rig.Scale - Want()) <= 0.002f && FadeView.Alpha < FadedAbove,
                3f
            );
        string note = F(
            $"world scale {WorldScaleNow:0.00}, the scout's standing eye {RigDriver.ScaleEyes.Avatar:0.000} ({(measured ? "measured" : "not measured")}), default {defaultEye:0.000}{(measuredBefore ? "; default not judged: measured before the step" : "")}"
        );
        if (!measured || Mathf.Abs(rig.Scale - Want()) > 0.002f)
            Fail(
                F(
                    $"{SelfTestFeature.MeasuredScaleFlag}: the measured scale did not land: {note}, eyes {RigDriver.EyeGate ?? "sampled"} (spine bent {RigDriver.EyeBend:0.00} deg); the scout stood {FlatDistance(c.Center, stand):0.00} m from its spot, {c.Center.y - c.data.groundPos.y:0.00} m over the ground (normal {c.data.groundNormal.y:0.000})"
                )
            );
        else if (!measuredBefore && Mathf.Abs(RigDriver.ScaleEyes.Avatar - defaultEye) > 1e-4f)
            Fail(
                F(
                    $"{SelfTestFeature.MeasuredScaleFlag}: the first measure moved the scout's eye the scale used from {defaultEye:0.000} to {RigDriver.ScaleEyes.Avatar:0.000}, so the scale changed behind a blink (#426): {note}"
                )
            );
        else
            stepNote = note;
        yield return WarpBack();
    }

    /// <summary>
    /// vr.616 (#220): Auto world scale on open, flat ground. Once the scout's standing eye is measured
    /// (<see cref="RigDriver.StandingEyeMeasured"/>) the scale is the real eye over the scout's, so the real floor
    /// under the head lands on the game floor within 0.05 m (vr.239's floor formulas). Before a measure Auto uses the
    /// scout's usual stand (<see cref="StandingEye.DefaultScoutEye"/>), so the floor is judged either way; the step still
    /// waits up to 4 s for a measure on a still stance, and for a re-land when one changes the scale. Skips seated,
    /// clamped or implausible-eye cases, each naming the gap.
    /// </summary>
    IEnumerator ScaleAutoStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (rig.SeatedMode)
        {
            stepSkip = "seated: Auto uses a standing adult's eye";
            yield break;
        }
        var entry = CameraFeature.WorldScaleModeEntry;
        if (entry == null)
        {
            Fail("Camera.WorldScaleMode not bound");
            yield break;
        }
        // At entry: in a solo run the measure can land during the settle below, and its new scale needs a re-land.
        bool measuredBefore = RigDriver.StandingEyeMeasured;
        bool switched = entry.Value != WorldScaleMode.Auto;
        if (switched)
        {
            var mode = entry.Value;
            OnRestore(() => entry.Value = mode);
            entry.Value = WorldScaleMode.Auto;
        }
        bool landed = false;
        // The scale held within 0.001 for 0.5 s with no blink drawn; a fresh window per call.
        IEnumerator ScaleAutoLanded(float timeout)
        {
            landed = false;
            float end = Now + timeout;
            float last = rig.Scale;
            float since = Now;
            while (Now <= end)
            {
                if (Mathf.Abs(rig.Scale - last) > 0.001f || FadeView.Alpha > FadedAbove)
                {
                    last = rig.Scale;
                    since = Now;
                }
                else if (Now - since >= 0.5f)
                {
                    landed = true;
                    yield break;
                }
                yield return null;
            }
        }
        yield return ScaleAutoLanded(5f);
        if (!landed)
        {
            Fail("setup: Auto scale did not land");
            yield break;
        }
        // Flat ground for the measure, as vr.460 finds it (Climb.cs:1765-1778).
        if (!FaceOpenGround(c, rig))
        {
            WarpToSpawn(c);
            yield return Wait(0.5f);
            yield return WaitFor(() => !c.warping, 3f);
            yield return Wait(1.5f);
            if (!FaceOpenGround(c, rig))
            {
                SetupSkip(
                    "no open, level ground 1.2 m ahead in any direction, here or at the spawn"
                );
                yield break;
            }
        }
        // Not Settled (Climb.cs:2439): its HoldPoseOn needs a held item, and HandSetup empties the hands.
        float stillEnd = Now + 4f;
        float stillSince = -1f;
        bool still = false;
        while (!still && Now <= stillEnd)
        {
            var d = c.data;
            if (
                d.isGrounded
                && d.fallSeconds <= 0f
                && d.avarageVelocity.magnitude < ScaleAutoStillSpeed
            )
            {
                if (stillSince < 0f)
                    stillSince = Now;
                still = Now - stillSince >= 0.5f;
            }
            else
                stillSince = -1f;
            if (!still)
                yield return null;
        }
        if (!still)
        {
            Fail("setup: no settled stance");
            yield break;
        }
        // Settle 1 s + sample 1 s over at least 30 frames (StandingEye.cs:16-18), with margin.
        if (!RigDriver.StandingEyeMeasured)
            yield return WaitFor(() => RigDriver.StandingEyeMeasured, 4f);
        bool measured = RigDriver.StandingEyeMeasured;
        if (measured && !measuredBefore)
        {
            // A measure past the deadband changes the scout's eye, so the scale changes behind a blink (RigDriver.cs:683-686).
            yield return ScaleAutoLanded(5f);
            if (!landed)
            {
                Fail("setup: Auto scale did not land after the standing-eye measure");
                yield break;
            }
        }
        // vr.239's formulas (Body.cs SeatedReachStep): the real floor under the head, in the world.
        float eye = RigMath.TrackedEyeHeight(rig.HeightOffset);
        float realFloor = XRRuntimeInfo.FloorTracking
            ? 0f
            : eye - HeightCalibration.DefaultStandingEyeHeight;
        HeadFrame(out var head, out _, out _);
        var world = rig.Origin.TransformPoint(new Vector3(head.x, realFloor, head.z));
        if (!Terrain(world + Vector3.up * 2f, Vector3.down, 5f, out var ground))
        {
            Fail("no ground under the head");
            yield break;
        }
        float gap = world.y - ground.point.y;
        // Auto's inputs (RigDriver.AutoRealEye): the tracked eye on a floor-level space, 1.65 otherwise.
        float realEye = XRRuntimeInfo.FloorTracking
            ? eye
            : HeightCalibration.DefaultStandingEyeHeight;
        float scale = 1f / rig.Scale;
        string note = F(
            $"world scale {scale:0.000}, real eye {realEye:0.00} m, tracked eye {eye:0.00} m, real floor {gap:0.000} m over the game floor, floor tracking {XRRuntimeInfo.FloorTracking}, {(switched ? "switched to Auto for the step" : "Auto already")}, standing eye {(measuredBefore ? "measured before the step" : measured ? "measured during the step" : $"not measured: the scout's default {RigDriver.ScaleEyes.Avatar:0.000}")}"
        );
        if (
            realEye < HeightCalibration.MinPlausibleEyeHeight
            || realEye > HeightCalibration.MaxPlausibleEyeHeight
        )
        {
            stepSkip = F(
                $"Auto real eye {realEye:0.00} m outside the plausible range: read as 1.65, floor match not expected (gap {gap:0.00} m)"
            );
            yield break;
        }
        if (
            Mathf.Abs(scale - WorldScale.AutoMin) <= 0.001f
            || Mathf.Abs(scale - WorldScale.AutoMax) <= 0.001f
        )
        {
            stepSkip = F(
                $"Auto clamped at {scale:0.00} (real eye {realEye:0.00} m): floor match not expected (gap {gap:0.00} m)"
            );
            yield break;
        }
        if (Mathf.Abs(gap) > 0.05f)
            Fail(
                F(
                    $"Auto world scale: the real floor lands {gap:0.00} m from the game floor (scale {scale:0.00}, real eye {realEye:0.00} m): "
                ) + note
            );
        else
            stepNote = note;
    }
}
