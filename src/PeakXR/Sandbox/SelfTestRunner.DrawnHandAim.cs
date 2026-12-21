using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.VR;
using PeakXR.XRInput;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.505b-drawn-hand-aim</c> (#423): with the real sampler and the controllers held level by their aim ray, the
/// drawn hand's wrist-to-knuckle line must lie along that ray. The drawn hand follows the grip pose's finger axis
/// (GripFrame.Fingers, HandRig.ControllerToBone), and SteamVR's render models put the aim 35-47 degrees above it
/// (Index handgrip +15.4 vs tip -40, Steam Frame openxr_grip +2.8 vs openxr_aim -40), which the scripted hands hide
/// by aiming along the fingers (<see cref="AimAlongFingers"/>). Drives like vr.505: only with a rig driver.
/// </summary>
internal sealed partial class SelfTestRunner
{
    const string DrawnAimId = "vr.505b-drawn-hand-aim";

    /// <summary>A healthy drawn hand lies this close to the aim in its vertical plane, degrees.</summary>
    const float DrawnAimSlack = 20f;

    /// <summary>The levelled aim may still be this far off level, degrees.</summary>
    const float AimLevelSlack = 3f;

    IEnumerator DrawnHandAimCheck()
    {
        if (SelfTestFeature.Hold)
        {
            stepSkip = "hold mode: the hands are a person's";
            yield break;
        }
        if (!RigDriven(DrawnAimId))
        {
            stepSkip =
                "no rig driver: launch with -peakxr-rig-driver or name the step (docs/testing.md)";
            yield break;
        }
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var driver = c != null ? AvatarPoseDriver.Of(c) : null;
        if (c == null || rig == null || driver == null || !DrawnHands.Drawn)
        {
            SetupSkip("no local character, rig, pose driver or drawn hands");
            yield break;
        }
        var saved = VRInput.TestOverride;
        VRInput.TestOverride = null;
        var fails = new List<string>();
        var notes = new List<string>
        {
            $"{VRSession.Running}: {XRInputSampler.DeviceNames()}, Avatar.HandPitch {AvatarConfig.Instance.HandPitch:0.#}",
        };
        try
        {
            // 1. Both controllers level by their raw pose, side by side in front of the chest.
            EmitDrive(
                DrawnAimId,
                "1 set_controller_pose right [0.20,1.35,-0.35] and left [-0.20,1.35,-0.35], yaw 0, pitch 0",
                Released(
                    RigDrive.Pose(0.1f, false, 0.2f, 1.35f, -0.35f, 0f, false),
                    RigDrive.Pose(0.1f, true, -0.2f, 1.35f, -0.35f, 0f, false)
                )
            );
            int steady = 0;
            HandState lastL = VRInput.Left,
                lastR = VRInput.Right;
            yield return WaitFor(
                () =>
                {
                    var l = VRInput.Left;
                    var r = VRInput.Right;
                    var gap = r.Position - l.Position;
                    // The told pose: 0.40 m apart at one height (mirrored grip offsets leave a few cm).
                    bool placed =
                        l.Tracked
                        && r.Tracked
                        && Mathf.Abs(new Vector2(gap.x, gap.z).magnitude - 0.4f) < 0.05f
                        && Mathf.Abs(gap.y) < 0.03f;
                    steady = placed && Still(lastL, l) && Still(lastR, r) ? steady + 1 : 0;
                    lastL = l;
                    lastR = r;
                    return steady >= 10;
                },
                DriveWait
            );
            if (steady < 10)
            {
                SetupSkip(
                    $"the controllers never came to the told pose: {Sampled(true)}; {Sampled(false)}"
                );
                yield break;
            }
            // 2. Pitch each controller so its aim ray is level, once more if the first try lands off.
            float pitchL = 0f,
                pitchR = 0f;
            for (int k = 0; k < 2; k++)
            {
                float offL = AimPitch(VRInput.Left);
                float offR = AimPitch(VRInput.Right);
                if (Mathf.Abs(offL) <= AimLevelSlack && Mathf.Abs(offR) <= AimLevelSlack)
                    break;
                pitchL -= offL;
                pitchR -= offR;
                EmitDrive(
                    DrawnAimId,
                    F(
                        $"{k + 2} level the aim: right pitch {pitchR:0.0}, left pitch {pitchL:0.0} (aim read {offR:0.0} / {offL:0.0} deg)"
                    ),
                    Released(
                        RigDrive.Pose(0.1f, false, 0.2f, 1.35f, -0.35f, 0f, false, pitchR),
                        RigDrive.Pose(0.1f, true, -0.2f, 1.35f, -0.35f, 0f, false, pitchL)
                    )
                );
                var fromL = VRInput.Left.AimRotation;
                var fromR = VRInput.Right.AimRotation;
                float wantL = Mathf.Abs(offL),
                    wantR = Mathf.Abs(offR);
                steady = 0;
                yield return WaitFor(
                    () =>
                    {
                        var l = VRInput.Left;
                        var r = VRInput.Right;
                        // Turned by about what was asked (a pitch under a degree counts as there), then still.
                        bool turned =
                            Quaternion.Angle(l.AimRotation, fromL) >= 0.5f * wantL - 1f
                            && Quaternion.Angle(r.AimRotation, fromR) >= 0.5f * wantR - 1f;
                        steady = turned && Still(lastL, l) && Still(lastR, r) ? steady + 1 : 0;
                        lastL = l;
                        lastR = r;
                        return steady >= 10;
                    },
                    DriveWait
                );
                if (steady < 10)
                    break;
            }
            float levelL = AimPitch(VRInput.Left);
            float levelR = AimPitch(VRInput.Right);
            notes.Add(
                F(
                    $"aim level by pitch L {pitchL:0.0} R {pitchR:0.0}: aim reads L {levelL:0.0} R {levelR:0.0} deg"
                )
            );
            if (Mathf.Abs(levelL) > AimLevelSlack || Mathf.Abs(levelR) > AimLevelSlack)
            {
                SetupSkip(
                    F(
                        $"the aim never came level: L {levelL:0.0} R {levelR:0.0} deg after pitch L {pitchL:0.0} R {pitchR:0.0}"
                    )
                );
                yield break;
            }
            // 3. Read 8 frames once the arms are posed for the frame.
            var endOfFrame = new WaitForEndOfFrame();
            float[][] sum = [new float[4], new float[4]];
            var gaps = new float[2];
            int frames = 0;
            for (; frames < 8; frames++)
            {
                yield return endOfFrame;
                foreach (bool left in new[] { true, false })
                {
                    int i = left ? 0 : 1;
                    if (!HandAgainstAim(c, driver, rig, left, out var read, out gaps[i]))
                    {
                        SetupSkip(
                            $"{Side(left)} drawn arm, hand or Middle_2 bone not found, or the wrist-to-knuckle line under 3 cm"
                        );
                        yield break;
                    }
                    for (int m = 0; m < 4; m++)
                        sum[i][m] += read[m];
                }
            }
            foreach (bool left in new[] { true, false })
            {
                int i = left ? 0 : 1;
                float gripPitch = sum[i][0] / frames,
                    gripZ = sum[i][1] / frames,
                    drawn = sum[i][2] / frames,
                    bend = sum[i][3] / frames;
                string value = F(
                    $"{Side(left)} '{XRInputSampler.ControllerName(left)}': drawn wrist-to-Middle_2 line {drawn:0.0} deg off the level aim (grip fingers axis {gripPitch:0.0} deg, grip +Z {gripZ:0.0} deg from the aim), wrist bend off the forearm {bend:0.0} deg, drawn hand {gaps[i]:0.000} m off its controller"
                );
                bool ok = Mathf.Abs(drawn) <= DrawnAimSlack;
                Plugin.Log.LogInfo(
                    $"[selftest] judge {DrawnAimId} {(left ? "L" : "R")}.fingers-vs-aim {(ok ? "PASS" : "FAIL")} {value} limit {DrawnAimSlack}"
                );
                notes.Add(value);
                if (!ok)
                    fails.Add(
                        F(
                            $"{Side(left)} drawn hand points {drawn:0.0} deg off the aim (limit {DrawnAimSlack:0}): the hand follows the grip's finger axis, which sits {gripPitch:0.0} deg off the aim on this controller (#423, aim against grip fingers)"
                        )
                    );
            }
            yield return Witness("level-aim");
        }
        finally
        {
            // The MCP session outlives the game: the controllers end level, without the pitch.
            EmitDrive(
                DrawnAimId,
                "end set_controller_pose right [0.20,1.35,-0.35] and left [-0.20,1.35,-0.35], yaw 0, pitch 0",
                Released(
                    RigDrive.Pose(0.1f, false, 0.2f, 1.35f, -0.35f, 0f, false),
                    RigDrive.Pose(0.1f, true, -0.2f, 1.35f, -0.35f, 0f, false)
                )
            );
            VRInput.TestOverride = saved;
            Conclude(fails, notes);
        }
    }

    /// <summary>Degrees the hand's aim ray points above level, in tracking space.</summary>
    static float AimPitch(in HandState h) =>
        Mathf.Asin(Mathf.Clamp((h.AimRotation * Vector3.forward).y, -1f, 1f)) * Mathf.Rad2Deg;

    /// <summary>One frame's read of the <paramref name="left"/> hand against its aim, all in world space: the grip's
    /// finger axis and the drawn wrist-to-middle-knuckle line as pitch off the aim in its vertical plane, the grip's +Z
    /// angle from the aim, the drawn wrist bend, and the drawn hand's gap to its controller (as vr.08's judge).</summary>
    static bool HandAgainstAim(
        Character c,
        AvatarPoseDriver driver,
        VRRig rig,
        bool left,
        out float[] read,
        out float gap
    )
    {
        read = new float[4];
        gap = float.NaN;
        var handRig = driver.HandRigOf(left);
        if (handRig == null || !DrawnArm(c, left, out _, out var fore, out var hand))
            return false;
        // HandRig maps the line from the hand bone to Middle_2 (the end of Middle_1) onto the grip's fingers axis.
        Transform middle = null;
        foreach (var t in hand.transform.GetComponentsInChildren<Transform>())
            if (t.name.StartsWith("Middle_1", StringComparison.Ordinal) && t.childCount > 0)
            {
                middle = t.GetChild(0);
                break;
            }
        if (middle == null)
            return false;
        var aim = rig.Aim(left);
        var grip = rig.Hand(left);
        var wrist = DrawnHands.DrawnBone(hand.transform);
        var line = DrawnHands.DrawnBone(middle).position - wrist.position;
        if (line.magnitude < 0.03f)
            return false;
        var forearm = wrist.position - DrawnHands.DrawnBone(fore.transform).position;
        read[0] = ReproMeasures.PitchOffAim((-grip.up).N(), aim.forward.N(), aim.right.N());
        read[1] = Vector3.Angle(grip.forward, aim.forward);
        read[2] = ReproMeasures.PitchOffAim(line.N(), aim.forward.N(), aim.right.N());
        read[3] = Vector3.Angle(forearm, line);
        handRig.ControllerToBone(out var lp, out var lr);
        var toBone = Quaternion.Inverse(lr) * lp;
        var controller = left ? driver.Pose.LeftHandPosition : driver.Pose.RightHandPosition;
        gap = Vector3.Distance(
            wrist.position - wrist.rotation * toBone * DrawnHands.Factor,
            controller
        );
        return true;
    }
}
